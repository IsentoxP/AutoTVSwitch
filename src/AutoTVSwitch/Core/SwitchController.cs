using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTVSwitch.Display;

namespace AutoTVSwitch.Core
{
    public enum OutputState { Unknown, Desktop, Tv, Mixed }

    /// <summary>Coordinates switching between desktop monitors and the configured TV.</summary>
    public sealed class SwitchController
    {
        private readonly Func<AppSettings> _settings;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private volatile bool _busy;

        public OutputState State { get; private set; } = OutputState.Unknown;
        /// <summary>ID of the TV mode currently active (null if unknown or on desktop).</summary>
        public string? ActiveTvModeId { get; private set; }
        public bool Busy { get => _busy; private set => _busy = value; }
        public IReadOnlyList<DisplayInfo> Displays { get; private set; } = Array.Empty<DisplayInfo>();

        public event Action? Changed;
        public event Action<string, string, bool>? Notify; // title, text, isError

        private readonly TvRemote _remote;
        /// <summary>True while the app is driving the TV menu and background detection should pause.</summary>
        public event Action<bool>? DetectionPause;

        public SwitchController(Func<AppSettings> settings, TvRemote remote)
        {
            _settings = settings;
            _remote = remote;
        }

        public void Refresh(bool force = false)
        {
            if (!force && Busy) return;
            try
            {
                var s = _settings();
                var displays = DisplayManager.GetDisplays();
                Displays = displays;
                bool tvActive = !string.IsNullOrWhiteSpace(s.TvId) && displays.Any(d => d.Active && DisplayManager.MatchesId(d, s.TvId));
                bool monActive = displays.Any(d => d.Active && s.DesktopMonitors.Any(m => DisplayManager.MatchesId(d, m.Id)));
                State = tvActive && !monActive ? OutputState.Tv
                      : !tvActive && monActive ? OutputState.Desktop
                      : tvActive && monActive ? OutputState.Mixed
                      : OutputState.Unknown;

                if (State == OutputState.Tv || State == OutputState.Mixed)
                {
                    var tv = displays.First(d => d.Active && DisplayManager.MatchesId(d, s.TvId));
                    // Match the active TV mode even if set externally (or running at half refresh rate, e.g. 48 -> 24 Hz).
                    var match = MatchTvMode(s.TvModes, tv.Width, tv.Height, tv.RefreshRate, ActiveTvModeId);
                    ActiveTvModeId = match?.Id;
                }
                else ActiveTvModeId = null;
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to query displays: " + ex.Message);
            }
            Changed?.Invoke();
        }

        internal static TvMode? MatchTvMode(IReadOnlyList<TvMode> modes, int width, int height, int refreshRate, string? preferredModeId = null)
        {
            var exact = modes.Where(m => m.Width == width && m.Height == height && Math.Abs(m.RefreshRate - refreshRate) <= 1).ToList();
            if (exact.Count > 0)
                return exact.FirstOrDefault(m => m.Id == preferredModeId) ?? exact[0];

            // Match half-rate film fallback (e.g. configured 48 Hz running at 24 Hz).
            var half = modes.Where(m => m.Width == width && m.Height == height && m.RefreshRate <= 60 && m.RefreshRate % 2 == 0 && Math.Abs(m.RefreshRate / 2 - refreshRate) <= 1).ToList();
            if (half.Count > 0)
                return half.FirstOrDefault(m => m.Id == preferredModeId) ?? half[0];

            return null;
        }

        public Task SwitchToDesktopAsync(string reason) => RunAsync(() =>
        {
            var s = _settings();
            if (s.DesktopMonitors.Count == 0)
                throw new DisplayException("No desktop monitors saved. Open Settings and capture your desktop layout first.");
            Logger.Info($"Switching to desktop ({reason})...");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool oneStep = DisplayManager.RestoreSavedConfig("desktop");
            if (!oneStep)
            {
                DisplayManager.SetActiveDisplays(s.DesktopMonitors.OrderByDescending(m => m.Primary).Select(m => m.Id).ToList());
                Thread.Sleep(150);
            }
            long tTopo = sw.ElapsedMilliseconds;
            bool modes = DisplayManager.ApplyModes(s.DesktopMonitors.Select(m => new DisplayModeRequest
            {
                Id = m.Id, Width = m.Width, Height = m.Height, RefreshRate = m.RefreshRate, X = m.X, Y = m.Y, Primary = m.Primary
            }).ToList());
            if (!string.IsNullOrWhiteSpace(s.DesktopAudioDeviceId))
            {
                var (aok, achanged, amsg) = AudioManager.SetDefaultPlaybackDevice(s.DesktopAudioDeviceId, retryMs: 2500);
                if (aok && achanged) Logger.Info(amsg);
                else if (!aok) Logger.Warn("Audio switch skipped: " + amsg);
            }
            Logger.Success($"Desktop monitors active ({sw.ElapsedMilliseconds / 1000.0:0.0} s; displays {tTopo / 1000.0:0.0} s{(oneStep ? ", single step" : "")}{(modes ? ", modes adjusted" : "")}).");
            return ("Desktop", "Desktop monitors are active.");
        });

        public Task SwitchToTvAsync(TvMode mode, string reason, bool wakeTv = false) => RunAsync(() =>
        {
            var s = _settings();
            if (string.IsNullOrWhiteSpace(s.TvId))
                throw new DisplayException("No TV display selected in Settings.");
            Logger.Info($"Switching to TV: {mode.Name} – {mode.Summary} ({reason})...");
            bool useRemote = _remote.IsConfigured && s.UseAdb;

            if (wakeTv && useRemote && s.WakeTvOnManualSwitch)
            {
                Logger.Info($"Waking TV and selecting HDMI {s.TvHdmiPort}...");
                if (!_remote.WakeAndSelectInput()) Logger.Warn("Could not wake TV via ADB: " + _remote.LastError);
            }

            // Capture the current desktop configuration so returning to desktop is a single SetDisplayConfig call.
            var now = DisplayManager.GetDisplays();
            var activeDisplays = now.Where(d => d.Active).ToList();
            bool tvActiveNow = activeDisplays.Any(d => DisplayManager.MatchesId(d, s.TvId));
            bool monActiveNow = s.DesktopMonitors.Any(m => activeDisplays.Any(d => DisplayManager.MatchesId(d, m.Id)));
            if (!tvActiveNow && monActiveNow)
                DisplayManager.SaveActiveConfig("desktop");

            var desiredIds = new List<string> { s.TvId };
            if (!s.DisableMonitorsInTvMode)
                desiredIds.AddRange(s.DesktopMonitors.OrderByDescending(m => m.Primary).Select(m => m.Id));
            bool topologyAlreadyMatches = activeDisplays.Count == desiredIds.Count &&
                desiredIds.All(id => activeDisplays.Any(d => DisplayManager.MatchesId(d, id)));

            var sw = System.Diagnostics.Stopwatch.StartNew();
            string tvKey = $"tv:{mode.Id}:{mode.Width}x{mode.Height}@{mode.RefreshRate}:{(s.DisableMonitorsInTvMode ? "tv" : "mix")}:{s.TvId}";
            // Restore saved TV config in one step (skipped for DLG-On modes since high refresh rates appear after DLG toggles).
            bool oneStep = !topologyAlreadyMatches && mode.Dlg != DlgMode.On && DisplayManager.RestoreSavedConfig(tvKey);
            long tPicture = 0;
            if (!topologyAlreadyMatches && !oneStep)
            {
                DisplayManager.SetActiveDisplays(desiredIds);
                Thread.Sleep(150);
            }

            var requests = new List<DisplayModeRequest>
            {
                new() { Id = s.TvId, Width = mode.Width, Height = mode.Height, RefreshRate = mode.RefreshRate, X = 0, Y = 0, Primary = true }
            };
            if (!s.DisableMonitorsInTvMode)
            {
                // TV becomes primary; desktop monitors preserve their relative layout to the left of it.
                int offset = s.DesktopMonitors.Count == 0 ? 0 : s.DesktopMonitors.Max(m => m.X + m.Width);
                requests.AddRange(s.DesktopMonitors.Select(m => new DisplayModeRequest
                {
                    Id = m.Id, Width = m.Width, Height = m.Height, RefreshRate = m.RefreshRate, X = m.X - offset, Y = m.Y
                }));
            }

            void ApplyTvModes(bool afterDlgChange)
            {
                // After toggling DLG, Windows may need a moment for the new refresh rates to enumerate.
                for (int attempt = 1; ; attempt++)
                {
                    try { DisplayManager.ApplyModes(requests); tPicture = sw.ElapsedMilliseconds; break; }
                    catch (DisplayException) when (attempt < (afterDlgChange ? 10 : 2)) { Thread.Sleep(afterDlgChange ? 700 : 1000); }
                }
            }

            bool SetDlg(bool on)
            {
                Logger.Info($"Checking DLG (target: {(on ? "on" : "off")})...");
                DetectionPause?.Invoke(true);
                try
                {
                    var (ok, changed, msg) = _remote.SetDlg(on);
                    if (ok) Logger.Success(changed ? $"DLG switched {(on ? "on" : "off")}." : $"DLG is already {(on ? "on" : "off")}.");
                    else Logger.Warn("Could not set DLG: " + msg);
                    return changed;
                }
                finally { DetectionPause?.Invoke(false); }
            }

            if (mode.Dlg != DlgMode.Unchanged && !useRemote && s.UseAdb)
                Logger.Warn("DLG requires a configured ADB connection (TV IP address and adb.exe).");

            if (mode.Dlg == DlgMode.On && useRemote)
            {
                // Enable DLG first so >60 Hz refresh rates become available and the TV only re-syncs once.
                bool changed = SetDlg(true);
                if (changed) Thread.Sleep(800);
                ApplyTvModes(changed);
            }
            else
            {
                // Apply display mode first for instant output, then disable DLG if requested.
                // If the mode is only available with DLG off, disable DLG first and retry.
                var previous = s.TvModes.FirstOrDefault(m => m.Id == ActiveTvModeId);
                bool fromDlgMode = previous != null && previous.Dlg == DlgMode.On;
                bool applied = false;
                try { DisplayManager.ApplyModes(requests); applied = true; tPicture = sw.ElapsedMilliseconds; }
                catch (DisplayException ex) when (mode.Dlg == DlgMode.Off && useRemote)
                {
                    Logger.Info("Mode requires DLG off first (" + ex.Message + ").");
                }
                if (mode.Dlg == DlgMode.Off && useRemote)
                {
                    // Wait for the TV to settle after leaving a 120 Hz DLG mode before driving its menu.
                    if (applied && fromDlgMode) Thread.Sleep(2500);
                    bool changed = SetDlg(false);
                    if (!applied) { if (changed) Thread.Sleep(800); ApplyTvModes(true); }
                }
                else if (!applied) ApplyTvModes(false);
            }

            ActiveTvModeId = mode.Id;
            DisplayManager.SaveActiveConfig(tvKey);

            if (mode.Hdr != HdrMode.Unchanged)
            {
                if (!topologyAlreadyMatches) Thread.Sleep(250);
                var (hok, hchanged, hmsg) = DisplayManager.SetHdrState(s.TvId, mode.Hdr == HdrMode.On);
                if (hok && hchanged) Logger.Info(hmsg);
                else if (!hok) Logger.Warn("HDR toggle skipped: " + hmsg);
            }

            if (!string.IsNullOrWhiteSpace(s.TvAudioDeviceId))
            {
                var (aok, achanged, amsg) = AudioManager.SetDefaultPlaybackDevice(s.TvAudioDeviceId, retryMs: 3500);
                if (aok && achanged) Logger.Info(amsg);
                else if (!aok) Logger.Warn("Audio switch skipped: " + amsg);
            }

            if (!string.IsNullOrWhiteSpace(mode.LaunchApp))
                TryLaunchApp(mode.LaunchApp);

            Logger.Success($"TV active: {mode.Name} ({mode.Summary}; picture in {tPicture / 1000.0:0.0} s{(oneStep ? ", single step" : "")}).");
            return (s.TvName, $"{mode.Name} · {mode.Summary}");
        });

        internal static (string file, string args, bool isUri) ParseLaunchTarget(string raw)
        {
            var s = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return ("", "", false);
            if (s.Contains("://", StringComparison.Ordinal)) return (s, "", true);
            if (s.StartsWith('"'))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return (s[1..end].Trim(), s[(end + 1)..].Trim(), false);
            }
            if (File.Exists(s)) return (s, "", false);
            int sp = s.IndexOf(' ');
            if (sp > 0) return (s[..sp].Trim(), s[(sp + 1)..].Trim(), false);
            return (s, "", false);
        }

        private static void TryLaunchApp(string target)
        {
            try
            {
                var (file, args, isUri) = ParseLaunchTarget(target);
                if (string.IsNullOrEmpty(file)) return;

                if (!isUri && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    var procName = Path.GetFileNameWithoutExtension(file);
                    if (!string.IsNullOrEmpty(procName) && Process.GetProcessesByName(procName).Length > 0)
                    {
                        Logger.Info($"App already running: {procName}.");
                        return;
                    }
                }

                var psi = new ProcessStartInfo(file) { UseShellExecute = true };
                if (!string.IsNullOrEmpty(args)) psi.Arguments = args;
                Process.Start(psi);
                Logger.Info($"Launched app: {target}");
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not launch \"{target}\": {ex.Message}");
            }
        }

        private async Task RunAsync(Func<(string title, string text)> action)
        {
            if (!await _gate.WaitAsync(0))
            {
                Logger.Warn("A display switch is already in progress.");
                return;
            }
            Busy = true;
            Changed?.Invoke();
            try
            {
                var (title, text) = await Task.Run(action);
                Notify?.Invoke(title, text, false);
            }
            catch (Exception ex)
            {
                Logger.Error(ex.Message);
                Notify?.Invoke("Switch failed", ex.Message, true);
            }
            finally
            {
                _remote.ReleaseIfOnDemand();
                await Task.Delay(300);
                Busy = false;
                _gate.Release();
                Refresh(force: true);
            }
        }

        /// <summary>Captures the currently active non-TV displays as the saved desktop layout.</summary>
        public int CaptureDesktopArrangement()
        {
            var s = _settings();
            var active = DisplayManager.GetDisplays().Where(d => d.Active && !DisplayManager.MatchesId(d, s.TvId)).ToList();
            if (active.Count == 0) return 0;
            s.DesktopMonitors = active.Select(d => new MonitorSetting
            {
                Id = d.Id,
                Name = string.IsNullOrWhiteSpace(d.FriendlyName) ? (d.Primary ? "Primary Monitor" : "Monitor") : d.FriendlyName,
                Width = d.Width, Height = d.Height, RefreshRate = d.RefreshRate, X = d.X, Y = d.Y, Primary = d.Primary
            }).OrderByDescending(m => m.Primary).ToList();
            DisplayManager.ClearSavedConfig("desktop");
            Logger.Success("Saved desktop layout: " + string.Join(", ", s.DesktopMonitors.Select(m => $"{m.Name} {m.Width}×{m.Height}@{m.RefreshRate}")));
            return active.Count;
        }
    }
}
