using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTVSwitch.Display;
using AutoTVSwitch.Native;

namespace AutoTVSwitch.Core
{
    public enum OutputState { Unknown, Desktop, Tv, Mixed }
    internal enum DesktopReturnKind { None, Launch, CloseProcess, MinimizeProcess }

    /// <summary>Coordinates switching between desktop monitors and the configured TV.</summary>
    public sealed class SwitchController
    {
        private readonly Func<AppSettings> _settings;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private volatile bool _busy;
        private volatile bool _tvWokenByApp;
        private long _lastTvWakeTicks;
        private string? _queuedDesktopReason;
        private CancellationTokenSource? _audioHold;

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

        /// <summary>Clears the manual TV-wake flag when the TV leaves HDMI or enters standby externally.</summary>
        public void NotifyTvLeftHdmi()
        {
            _tvWokenByApp = false;
            Interlocked.Exchange(ref _lastTvWakeTicks, 0);
        }

        /// <summary>
        /// Plans the desktop restore for the monitors that are connected right now. A monitor that is switched off or
        /// unplugged must never block the way back to the desktop, so the layout is re-anchored on the first remaining one.
        /// </summary>
        internal static List<DisplayModeRequest> PlanDesktop(IReadOnlyList<MonitorSetting> saved, Func<string, bool> isConnected)
        {
            var available = saved.Where(m => isConnected(m.Id)).OrderByDescending(m => m.Primary).ToList();
            if (available.Count == 0) return new();
            var primary = available[0];
            return available.Select(m => new DisplayModeRequest
            {
                Id = m.Id, Width = m.Width, Height = m.Height, RefreshRate = m.RefreshRate,
                X = m.X - primary.X, Y = m.Y - primary.Y, Orientation = m.Orientation, Primary = m == primary
            }).ToList();
        }

        public Task SwitchToDesktopAsync(string reason, bool returnTvHome = false)
        {
            // Never drop a manual "back to desktop": it is the way out when a running TV switch leaves no picture.
            if (Busy && returnTvHome)
            {
                Logger.Info("Desktop switch queued until the current switch has finished.");
                _queuedDesktopReason = reason;
                return Task.CompletedTask;
            }
            return RunDesktopSwitch(reason, returnTvHome);
        }

        private Task RunDesktopSwitch(string reason, bool returnTvHome) => RunAsync(() =>
        {
            var s = _settings();
            if (s.DesktopMonitors.Count == 0)
                throw new DisplayException("No desktop monitors saved. Open Settings and capture your desktop layout first.");
            bool wasOnTv = State is OutputState.Tv or OutputState.Mixed;
            // Checked before anything is sent to the TV: without a monitor to return to, the TV must keep showing the PC.
            var connected = DisplayManager.WaitForConnected(s.DesktopMonitors.Select(m => m.Id).ToList(), 2000);
            var plan = PlanDesktop(s.DesktopMonitors, connected.Contains);
            if (plan.Count == 0)
                throw new DisplayException("None of the saved desktop monitors is connected.");
            bool allConnected = plan.Count == s.DesktopMonitors.Count;
            if (!allConnected)
                Logger.Warn("Not connected, skipped: " + string.Join(", ", s.DesktopMonitors.Where(m => !connected.Contains(m.Id)).Select(m => m.Name)) + ".");

            bool useRemote = _remote.IsConfigured && s.UseAdb;
            bool wasWokenByApp = _tvWokenByApp;
            long wakeTicks = Interlocked.Read(ref _lastTvWakeTicks);
            bool wasRecentlyWoken = wakeTicks > 0 && (DateTime.UtcNow.Ticks - wakeTicks) < TimeSpan.FromSeconds(15).Ticks;
            NotifyTvLeftHdmi();

            Logger.Info($"Switching to desktop ({reason})...");
            Task<(bool ok, bool sent, string message)>? homeTask = null;
            if (returnTvHome && useRemote && s.ReturnTvHomeOnManualSwitch)
            {
                // Run in parallel with the Windows display switch so the TV jumps straight to Home
                // without lingering on a "No signal" screen, and an unreachable TV never delays PC monitors.
                homeTask = Task.Run(() => _remote.ReturnToHome(wasWokenByApp, wasRecentlyWoken));
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool oneStep = allConnected && DisplayManager.RestoreSavedConfig("desktop");
            if (!oneStep)
            {
                DisplayManager.SetActiveDisplays(plan.Select(m => m.Id).ToList());
                Thread.Sleep(150);
            }
            long tTopo = sw.ElapsedMilliseconds;
            bool modes = DisplayManager.ApplyModes(plan);

            if (s.DesktopHdr != HdrMode.Unchanged)
            {
                Thread.Sleep(250);
                bool enableHdr = s.DesktopHdr == HdrMode.On;
                int changedCount = 0;
                int okCount = 0;
                string? lastErr = null;
                foreach (var m in plan)
                {
                    var (hok, hchanged, hmsg) = DisplayManager.SetHdrState(m.Id, enableHdr);
                    if (hok)
                    {
                        okCount++;
                        if (hchanged) changedCount++;
                    }
                    else lastErr = hmsg;
                }
                if (changedCount > 0)
                    Logger.Info($"Desktop HDR switched {(enableHdr ? "on" : "off")} ({changedCount} monitor{(changedCount == 1 ? "" : "s")}).");
                else if (okCount == 0 && !string.IsNullOrEmpty(lastErr))
                    Logger.Warn("Desktop HDR toggle skipped: " + lastErr);
            }

            if (!string.IsNullOrWhiteSpace(s.DesktopAudioDeviceId))
            {
                SwitchAudio(s.DesktopAudioDeviceId, retryMs: 2500);
            }

            if (wasOnTv && !string.IsNullOrWhiteSpace(s.DesktopReturnApp))
                TryHandleDesktopReturn(s.DesktopReturnApp);

            if (homeTask != null)
            {
                if (homeTask.Wait(2500))
                {
                    var (hok, hsent, hmsg) = homeTask.Result;
                    if (hok && hsent) Logger.Info(hmsg);
                    else if (!hok) Logger.Warn("Could not return TV to Home screen via ADB: " + hmsg);
                }
                else
                {
                    Logger.Warn("TV Home screen request is still finishing in the background.");
                }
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

            bool wolSent = wakeTv && !string.IsNullOrEmpty(s.TvMacAddress) && WakeOnLan.Send(s.TvMacAddress);
            if (wolSent) Logger.Info("Sent Wake-on-LAN packet to the TV.");

            if (wakeTv && useRemote && s.WakeTvOnManualSwitch)
            {
                Logger.Info($"Waking TV and selecting HDMI {s.TvHdmiPort}...");
                bool selected = _remote.WakeAndSelectInput();
                if (!selected && wolSent)
                {
                    // The network stack of a TV in deep standby needs a few seconds after the magic packet.
                    Thread.Sleep(4000);
                    selected = _remote.WakeAndSelectInput(forceReconnect: true);
                }
                if (selected)
                {
                    _tvWokenByApp = true;
                    Interlocked.Exchange(ref _lastTvWakeTicks, DateTime.UtcNow.Ticks);
                }
                else Logger.Warn("Could not wake TV via ADB: " + _remote.LastError);
            }

            // A TV that is just waking up needs a moment before Windows sees it on the HDMI port.
            if (DisplayManager.WaitForConnected(new[] { s.TvId }, wakeTv ? 8000 : 3000).Count == 0)
                throw new DisplayException($"{s.TvName} is not connected. Check that it is switched on and the HDMI cable is plugged in.");

            // Capture the current desktop configuration so returning to desktop is a single SetDisplayConfig call.
            var now = DisplayManager.GetDisplays();
            var activeDisplays = now.Where(d => d.Active).ToList();
            bool tvActiveNow = activeDisplays.Any(d => DisplayManager.MatchesId(d, s.TvId));
            var companions = s.DisableMonitorsInTvMode
                ? new List<MonitorSetting>()
                : s.DesktopMonitors.Where(m => now.Any(d => d.Connected && DisplayManager.MatchesId(d, m.Id))).ToList();
            bool monActiveNow = s.DesktopMonitors.Any(m => activeDisplays.Any(d => DisplayManager.MatchesId(d, m.Id)));
            if (!tvActiveNow && monActiveNow)
                DisplayManager.SaveActiveConfig("desktop");

            var desiredIds = new List<string> { s.TvId };
            desiredIds.AddRange(companions.OrderByDescending(m => m.Primary).Select(m => m.Id));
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
            if (companions.Count > 0)
            {
                // TV becomes primary; desktop monitors preserve their relative layout to the left of it.
                int offset = companions.Max(m => m.X + m.Width);
                requests.AddRange(companions.Select(m => new DisplayModeRequest
                {
                    Id = m.Id, Width = m.Width, Height = m.Height, RefreshRate = m.RefreshRate,
                    X = m.X - offset, Y = m.Y, Orientation = m.Orientation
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
                SwitchAudio(s.TvAudioDeviceId, retryMs: 3500);
            }

            if (!string.IsNullOrWhiteSpace(mode.LaunchApp))
                TryLaunchApp(mode.LaunchApp);

            Logger.Success($"TV active: {mode.Name} ({mode.Summary}; picture in {tPicture / 1000.0:0.0} s{(oneStep ? ", single step" : "")}).");
            return (s.TvName, $"{mode.Name} · {mode.Summary}");
        });

        private void SwitchAudio(string deviceId, int retryMs)
        {
            var (ok, changed, message) = AudioManager.SetDefaultPlaybackDevice(deviceId, retryMs);
            if (!ok) { Logger.Warn("Audio switch skipped: " + message); return; }
            if (changed) Logger.Info(message);
            var hold = new CancellationTokenSource();
            _audioHold = hold;
            Task.Run(() => AudioManager.HoldDefaultPlaybackDevice(deviceId, 4000, hold.Token));
        }

        /// <summary>Stops guarding the audio output, e.g. because the user picked another device.</summary>
        public void ReleaseAudio() => Interlocked.Exchange(ref _audioHold, null)?.Cancel();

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
            if (Path.IsPathRooted(s))
            {
                // Unquoted path with spaces and arguments: C:\Program Files\Kodi\kodi.exe -fs
                foreach (var ext in new[] { ".exe ", ".bat ", ".cmd ", ".lnk " })
                {
                    int at = s.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
                    if (at > 0) return (s[..(at + 4)], s[(at + 5)..].Trim(), false);
                }
                return (s, "", false);
            }
            int sp = s.IndexOf(' ');
            if (sp > 0) return (s[..sp].Trim(), s[(sp + 1)..].Trim(), false);
            return (s, "", false);
        }

        internal static (DesktopReturnKind kind, string target) ParseDesktopReturnAction(string raw)
        {
            var s = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return (DesktopReturnKind.None, "");
            if (s.StartsWith("close:", StringComparison.OrdinalIgnoreCase))
            {
                var proc = NormalizeProcessName(s[6..]);
                return string.IsNullOrEmpty(proc) ? (DesktopReturnKind.None, "") : (DesktopReturnKind.CloseProcess, proc);
            }
            if (s.StartsWith("minimize:", StringComparison.OrdinalIgnoreCase))
            {
                var proc = NormalizeProcessName(s[9..]);
                return string.IsNullOrEmpty(proc) ? (DesktopReturnKind.None, "") : (DesktopReturnKind.MinimizeProcess, proc);
            }
            return (DesktopReturnKind.Launch, s);
        }

        private static string NormalizeProcessName(string raw)
        {
            var trimmed = (raw ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(trimmed)) return "";
            if (trimmed.Contains('\\') || trimmed.Contains('/'))
                trimmed = Path.GetFileName(trimmed);
            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed[..^4];
            return trimmed.Trim();
        }

        private static void TryHandleDesktopReturn(string raw)
        {
            var (kind, target) = ParseDesktopReturnAction(raw);
            switch (kind)
            {
                case DesktopReturnKind.Launch:
                    TryLaunchApp(target);
                    break;
                case DesktopReturnKind.CloseProcess:
                    try
                    {
                        var procs = Process.GetProcessesByName(target);
                        int closed = 0;
                        foreach (var p in procs)
                        {
                            try
                            {
                                if (p.CloseMainWindow()) closed++;
                            }
                            finally { p.Dispose(); }
                        }
                        if (closed > 0) Logger.Info($"Requested graceful close for {target} ({closed} window{(closed == 1 ? "" : "s")}).");
                    }
                    catch (Exception ex) { Logger.Warn($"Could not close \"{target}\": {ex.Message}"); }
                    break;
                case DesktopReturnKind.MinimizeProcess:
                    try
                    {
                        var procs = Process.GetProcessesByName(target);
                        int minimized = 0;
                        foreach (var p in procs)
                        {
                            try
                            {
                                if (p.MainWindowHandle != IntPtr.Zero && NativeMethods.ShowWindow(p.MainWindowHandle, NativeMethods.SW_MINIMIZE))
                                    minimized++;
                            }
                            finally { p.Dispose(); }
                        }
                        if (minimized > 0) Logger.Info($"Minimized {target} ({minimized} window{(minimized == 1 ? "" : "s")}).");
                    }
                    catch (Exception ex) { Logger.Warn($"Could not minimize \"{target}\": {ex.Message}"); }
                    break;
            }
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
            ReleaseAudio();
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
                var queued = Interlocked.Exchange(ref _queuedDesktopReason, null);
                if (queued != null) _ = RunDesktopSwitch(queued, returnTvHome: true);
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
                Width = d.Width, Height = d.Height, RefreshRate = d.RefreshRate,
                X = d.X, Y = d.Y, Orientation = d.Orientation, Primary = d.Primary
            }).OrderByDescending(m => m.Primary).ToList();
            DisplayManager.ClearSavedConfig("desktop");
            Logger.Success("Saved desktop layout: " + string.Join(", ", s.DesktopMonitors.Select(m => $"{m.Name} {m.Width}×{m.Height}@{m.RefreshRate}")));
            return active.Count;
        }
    }
}
