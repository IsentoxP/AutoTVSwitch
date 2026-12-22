using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using AutoTVSwitch.Core;
using AutoTVSwitch.Display;

namespace AutoTVSwitch.UI
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string? n = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(n);
            return true;
        }
    }

    public sealed class ModeTileVm : Observable
    {
        public TvMode? Mode { get; init; }
        public bool IsDesktop => Mode == null;
        public string Name { get; init; } = "";
        public string Glyph { get; init; } = "";
        public string Summary { get; init; } = "";
        public string Badge { get; init; } = "";
        public string Hotkey { get; init; } = "";
        public bool HasHotkey => !string.IsNullOrEmpty(Hotkey);
        public bool IsDefault { get; init; }
        private bool _isActive;
        public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    }

    public sealed class ModeEditVm : Observable
    {
        private readonly MainViewModel _owner;
        public TvMode Model { get; }
        public ModeEditVm(TvMode m, MainViewModel owner) { Model = m; _owner = owner; }

        public string Name
        {
            get => Model.Name;
            set
            {
                var trimmed = string.IsNullOrWhiteSpace(value) ? "Custom Mode" : value.Trim();
                if (Model.Name == trimmed) return;
                Model.Name = trimmed;
                Raise();
                _owner.OnModesEdited();
            }
        }
        public string Glyph { get => Model.Glyph; set { Model.Glyph = value; Raise(); _owner.OnModesEdited(); } }
        public int Width { get => Model.Width; set { Model.Width = Math.Clamp(value, 320, 16384); Raise(); _owner.OnModesEdited(); } }
        public int Height { get => Model.Height; set { Model.Height = Math.Clamp(value, 200, 16384); Raise(); _owner.OnModesEdited(); } }
        public int RefreshRate { get => Model.RefreshRate; set { Model.RefreshRate = Math.Clamp(value, 1, 1000); Raise(); _owner.OnModesEdited(); } }
        public string Hotkey { get => Model.Hotkey; set { Model.Hotkey = value; Raise(); _owner.OnModesEdited(); } }
        public DlgOption Dlg
        {
            get => MainViewModel.DlgOptions.First(o => o.Mode == Model.Dlg);
            set { if (value == null) return; Model.Dlg = value.Mode; Raise(); _owner.OnModesEdited(); }
        }
        public HdrOption Hdr
        {
            get => MainViewModel.HdrOptions.First(o => o.Mode == Model.Hdr);
            set { if (value == null) return; Model.Hdr = value.Mode; Raise(); _owner.OnModesEdited(); }
        }
        public string LaunchApp
        {
            get => Model.LaunchApp;
            set
            {
                var v = (value ?? "").Trim();
                if (Model.LaunchApp == v) return;
                Model.LaunchApp = v;
                Raise();
                _owner.OnModesEdited();
            }
        }
        public bool IsDefault
        {
            get => _owner.Settings.DefaultTvModeId == Model.Id;
            set { if (value) { _owner.Settings.DefaultTvModeId = Model.Id; _owner.OnModesEdited(); _owner.RaiseDefaults(); } }
        }
        internal void RaiseDefault() => Raise(nameof(IsDefault));
    }

    public sealed class GlyphOption
    {
        public string Glyph { get; init; } = "";
        public string Name { get; init; } = "";
    }

    public sealed class DlgOption
    {
        public DlgMode Mode { get; init; }
        public string Name { get; init; } = "";
    }

    public sealed class HdrOption
    {
        public HdrMode Mode { get; init; }
        public string Name { get; init; } = "";
    }

    public sealed class AccentTintOption
    {
        public AccentTint Tint { get; init; }
        public string Name { get; init; } = "";
        public string SwatchHex { get; init; } = "#E6E8EC";
    }

    public sealed class SupportedModeItem
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public int RefreshRate { get; init; }
        public string Label { get; init; } = "";
        public bool IsSelectable => Width > 0 && Height > 0 && RefreshRate > 0;
    }

    public sealed class MainViewModel : Observable
    {
        public AppSettings Settings { get; }
        public SwitchController Controller { get; }

        /// <summary>Raised whenever a setting changed (already saved).</summary>
        public event Action? SettingsChanged;
        /// <summary>Raised once per controller refresh so the display layout preview redraws cleanly.</summary>
        public event Action? LayoutUpdated;

        public ObservableCollection<ModeTileVm> Tiles { get; } = new();
        public ObservableCollection<ModeEditVm> Modes { get; } = new();
        public ObservableCollection<DisplayInfo> Displays { get; } = new();
        public ObservableCollection<MonitorSetting> DesktopMonitors { get; } = new();
        public ObservableCollection<LogEntry> Log { get; } = new();
        public ObservableCollection<SupportedModeItem> SupportedTvModes { get; } = new();
        public ObservableCollection<AudioDeviceInfo> AudioDevices { get; } = new();

        public GlyphOption[] GlyphOptions { get; } =
        {
            new() { Glyph = "\uE7F4", Name = "Display" },
            new() { Glyph = "\uE7FC", Name = "Gaming" },
            new() { Glyph = "\uE945", Name = "High Refresh" },
            new() { Glyph = "\uE714", Name = "Movies" },
            new() { Glyph = "\uE909", Name = "TV / Broadcast" },
            new() { Glyph = "\uE8D6", Name = "Music" },
            new() { Glyph = "\uE768", Name = "Playback" },
            new() { Glyph = "\uE706", Name = "Day" },
            new() { Glyph = "\uE708", Name = "Night" },
            new() { Glyph = "\uE734", Name = "Favorite" },
        };

        public static DlgOption[] DlgOptions { get; } =
        {
            new() { Mode = DlgMode.Unchanged, Name = "DLG: Unchanged" },
            new() { Mode = DlgMode.On, Name = "DLG: On" },
            new() { Mode = DlgMode.Off, Name = "DLG: Off" },
        };
        public DlgOption[] DlgChoices => DlgOptions;

        public static HdrOption[] HdrOptions { get; } =
        {
            new() { Mode = HdrMode.Unchanged, Name = "HDR: Unchanged" },
            new() { Mode = HdrMode.On, Name = "HDR: On" },
            new() { Mode = HdrMode.Off, Name = "HDR: Off" },
        };
        public HdrOption[] HdrChoices => HdrOptions;

        public static HdrOption[] DesktopHdrOptions { get; } =
        {
            new() { Mode = HdrMode.Unchanged, Name = "Leave unchanged" },
            new() { Mode = HdrMode.Off, Name = "Off (SDR)" },
            new() { Mode = HdrMode.On, Name = "On (HDR)" },
        };
        public HdrOption[] DesktopHdrChoices => DesktopHdrOptions;

        public static AccentTintOption[] AccentTintOptions { get; } =
        {
            new() { Tint = AccentTint.SmokedCrystal, Name = "Smoked Crystal (Default)", SwatchHex = "#E6E8EC" },
            new() { Tint = AccentTint.Slate, Name = "Slate", SwatchHex = "#8FA4C2" },
            new() { Tint = AccentTint.Petrol, Name = "Petrol", SwatchHex = "#6BA3A8" },
            new() { Tint = AccentTint.WarmStone, Name = "Warm Stone", SwatchHex = "#C8BCA8" },
        };
        public AccentTintOption[] AccentTintChoices => AccentTintOptions;

        public string VersionText => $"v{UpdateChecker.CurrentVersionText}";

        public MainViewModel(AppSettings settings, SwitchController controller)
        {
            Settings = settings;
            Controller = controller;
            foreach (var m in settings.TvModes) Modes.Add(new ModeEditVm(m, this));
            foreach (var m in settings.DesktopMonitors) DesktopMonitors.Add(m);
            foreach (var e in Logger.Entries.Reverse()) Log.Add(e);
        }

        // ---------- live state ----------
        private string _stateTitle = "Checking...";
        public string StateTitle { get => _stateTitle; set => Set(ref _stateTitle, value); }
        private string _stateSubtitle = "";
        public string StateSubtitle { get => _stateSubtitle; set => Set(ref _stateSubtitle, value); }
        private string _stateGlyph = "\uE7F4";
        public string StateGlyph { get => _stateGlyph; set => Set(ref _stateGlyph, value); }
        private bool _busy;
        public bool Busy { get => _busy; set => Set(ref _busy, value); }
        private bool _tvConnected;
        public bool TvConnected { get => _tvConnected; set => Set(ref _tvConnected, value); }
        private string _tvStatus = "Checking...";
        public string TvStatus { get => _tvStatus; set => Set(ref _tvStatus, value); }
        private bool _canCaptureDesktop;
        public bool CanCaptureDesktop { get => _canCaptureDesktop; set => Set(ref _canCaptureDesktop, value); }
        public bool HasNoDesktopMonitors => DesktopMonitors.Count == 0;
        public bool NeedsSetup => DesktopMonitors.Count == 0 || string.IsNullOrWhiteSpace(Settings.TvId);

        public void UpdateFromController()
        {
            var s = Settings;
            Busy = Controller.Busy;
            var state = Controller.State;
            CanCaptureDesktop = Controller.Displays.Any(d => d.Active && !DisplayManager.MatchesId(d, s.TvId));
            var tv = Controller.Displays.FirstOrDefault(d => d.Active && DisplayManager.MatchesId(d, s.TvId));
            var activeMode = s.TvModes.FirstOrDefault(m => m.Id == Controller.ActiveTvModeId);
            Raise(nameof(NeedsSetup));
            switch (state)
            {
                case OutputState.Desktop:
                    StateTitle = "Desktop";
                    StateGlyph = "\uE7F4";
                    var mons = Controller.Displays.Where(d => d.Active).ToList();
                    StateSubtitle = $"{mons.Count} monitor{(mons.Count == 1 ? "" : "s")} active · " +
                                    string.Join("  |  ", mons.OrderByDescending(m => m.Primary).Select(m => $"{m.Width}×{m.Height} @ {m.RefreshRate} Hz"));
                    break;
                case OutputState.Tv:
                case OutputState.Mixed:
                    StateTitle = activeMode != null ? $"{s.TvName} · {activeMode.Name}" : s.TvName;
                    StateGlyph = activeMode?.Glyph ?? "\uE7F4";
                    StateSubtitle = (tv != null ? $"{tv.Width}×{tv.Height} @ {tv.RefreshRate} Hz" : "") +
                                    (state == OutputState.Mixed ? " · monitors also active" : " · monitors off");
                    break;
                default:
                    StateTitle = s.DesktopMonitors.Count == 0 || string.IsNullOrWhiteSpace(s.TvId)
                        ? "Setup required"
                        : "Unknown layout";
                    StateGlyph = "\uE9CE";
                    StateSubtitle = s.DesktopMonitors.Count == 0 || string.IsNullOrWhiteSpace(s.TvId)
                        ? "Open Settings to select your TV and capture your desktop monitor layout."
                        : "Neither the saved desktop monitors nor the configured TV are currently active.";
                    break;
            }

            foreach (var t in Tiles)
                t.IsActive = t.IsDesktop ? state == OutputState.Desktop
                                         : (state is OutputState.Tv or OutputState.Mixed) && t.Mode!.Id == Controller.ActiveTvModeId;

            if (!DisplaysEqual(Displays, Controller.Displays))
            {
                Displays.Clear();
                foreach (var d in Controller.Displays) Displays.Add(d);
            }
            Raise(nameof(SelectedTv));
            LayoutUpdated?.Invoke();
        }

        private static bool DisplaysEqual(ObservableCollection<DisplayInfo> a, IReadOnlyList<DisplayInfo> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                var x = a[i]; var y = b[i];
                if (x.Id != y.Id || x.FriendlyName != y.FriendlyName || x.Connected != y.Connected ||
                    x.Active != y.Active || x.Width != y.Width || x.Height != y.Height ||
                    x.RefreshRate != y.RefreshRate || x.X != y.X || x.Y != y.Y ||
                    x.Orientation != y.Orientation || x.GdiName != y.GdiName)
                    return false;
            }
            return true;
        }

        public void RebuildTiles()
        {
            Tiles.Clear();
            var primary = Settings.DesktopMonitors.FirstOrDefault(m => m.Primary) ?? Settings.DesktopMonitors.FirstOrDefault();
            int monCount = Settings.DesktopMonitors.Count;
            Tiles.Add(new ModeTileVm
            {
                Name = "Desktop",
                Glyph = "\uE7F4",
                Summary = monCount == 0 ? "No monitors saved"
                        : $"{monCount} monitor{(monCount == 1 ? "" : "s")} · {primary?.RefreshRate} Hz",
                Badge = "PC",
                Hotkey = Settings.HotkeysEnabled ? Settings.DesktopHotkey : ""
            });
            foreach (var m in Settings.TvModes)
            {
                Tiles.Add(new ModeTileVm
                {
                    Mode = m, Name = m.Name, Glyph = m.Glyph, Summary = m.Summary, Badge = m.ResolutionLabel,
                    Hotkey = Settings.HotkeysEnabled ? m.Hotkey : "", IsDefault = m.Id == Settings.DefaultTvModeId
                });
            }
            UpdateFromController();
        }

        public void AddLog(LogEntry e)
        {
            Log.Insert(0, e);
            while (Log.Count > 300) Log.RemoveAt(Log.Count - 1);
        }

        // ---------- settings ----------
        private void Changed()
        {
            Settings.Save();
            SettingsChanged?.Invoke();
        }

        internal void OnModesEdited()
        {
            Settings.TvModes = Modes.Select(m => m.Model).ToList();
            Changed();
        }

        internal void RaiseDefaults()
        {
            foreach (var m in Modes) m.RaiseDefault();
        }

        public void AddMode()
        {
            var m = new TvMode { Name = "Custom Mode", Width = 3840, Height = 2160, RefreshRate = 60 };
            Modes.Add(new ModeEditVm(m, this));
            OnModesEdited();
        }

        public void AddModeFromPreset(int width, int height, int refreshRate)
        {
            string res = width >= 7680 ? "8K" : width >= 3840 ? "4K" : width >= 2560 ? "1440p" : width >= 1920 ? "1080p" : $"{height}p";
            string glyph = refreshRate >= 100 ? "\uE945" : refreshRate <= 25 ? "\uE714" : "\uE7F4";
            var m = new TvMode
            {
                Name = $"{res} {refreshRate} Hz",
                Glyph = glyph,
                Width = width,
                Height = height,
                RefreshRate = refreshRate
            };
            Modes.Add(new ModeEditVm(m, this));
            OnModesEdited();
            Logger.Info($"Added TV mode preset: {m.Name} ({m.Summary}).");
        }

        public void RemoveMode(ModeEditVm vm)
        {
            if (Modes.Count <= 1) return;
            Modes.Remove(vm);
            if (Settings.DefaultTvModeId == vm.Model.Id) Settings.DefaultTvModeId = Modes[0].Model.Id;
            OnModesEdited();
            RaiseDefaults();
        }

        public void MoveMode(ModeEditVm vm, int delta)
        {
            int i = Modes.IndexOf(vm), j = i + delta;
            if (i < 0 || j < 0 || j >= Modes.Count) return;
            Modes.Move(i, j);
            OnModesEdited();
        }

        public void ReloadDesktopMonitors()
        {
            DesktopMonitors.Clear();
            foreach (var m in Settings.DesktopMonitors) DesktopMonitors.Add(m);
            Raise(nameof(HasNoDesktopMonitors));
            Raise(nameof(NeedsSetup));
            Changed();
        }

        public bool UseAdb
        {
            get => Settings.UseAdb;
            set
            {
                if (Settings.UseAdb == value) return;
                Settings.UseAdb = value;
                Raise();
                Raise(nameof(AutomationText));
                Raise(nameof(AutomationSubtitle));
                Changed();
            }
        }

        public bool AutoSwitch
        {
            get => Settings.AutoSwitch;
            set
            {
                if (Settings.AutoSwitch == value) return;
                Settings.AutoSwitch = value;
                Raise();
                Raise(nameof(AutomationText));
                Raise(nameof(AutomationSubtitle));
                Changed();
            }
        }

        public bool DisableMonitorsInTvMode { get => Settings.DisableMonitorsInTvMode; set { Settings.DisableMonitorsInTvMode = value; Raise(); Changed(); } }
        public bool StartWithWindows { get => Settings.StartWithWindows; set { Settings.StartWithWindows = value; Raise(); Changed(); } }
        public bool StartMinimized { get => Settings.StartMinimized; set { Settings.StartMinimized = value; Raise(); Changed(); } }
        public bool Notifications { get => Settings.Notifications; set { Settings.Notifications = value; Raise(); Changed(); } }
        public bool HotkeysEnabled { get => Settings.HotkeysEnabled; set { Settings.HotkeysEnabled = value; Raise(); Changed(); } }
        public string DesktopHotkey { get => Settings.DesktopHotkey; set { Settings.DesktopHotkey = value; Raise(); Changed(); } }
        public string TvName { get => Settings.TvName; set { Settings.TvName = string.IsNullOrWhiteSpace(value) ? "TV" : value.Trim(); Raise(); Changed(); } }

        public string AutomationText => !Settings.UseAdb ? "Manual" : Settings.AutoSwitch ? "Auto-switch on" : "Auto-switch off";
        public string AutomationSubtitle => Settings.AutoSwitch ? "Detects HDMI automatically" : "ADB on demand only";

        public string TvAdbAddress { get => Settings.TvAdbAddress; set { Settings.TvAdbAddress = value.Trim(); Raise(); Changed(); } }
        public string TvHdmiInputId { get => Settings.TvHdmiInputId; set { Settings.TvHdmiInputId = value.Trim(); Raise(); Changed(); } }
        public int TvHdmiPort { get => Settings.TvHdmiPort; set { Settings.TvHdmiPort = Math.Clamp(value, 1, 4); Raise(); Changed(); } }
        public string TvMacAddress
        {
            get => Settings.TvMacAddress;
            set
            {
                var mac = WakeOnLan.ParseMac(value);
                // Keep the previous address when the input is not a MAC; clearing the box turns the feature off.
                if (mac != null) Settings.TvMacAddress = WakeOnLan.Format(mac);
                else if (string.IsNullOrWhiteSpace(value)) Settings.TvMacAddress = "";
                Raise();
                Changed();
            }
        }
        public bool WakeTvOnManualSwitch { get => Settings.WakeTvOnManualSwitch; set { Settings.WakeTvOnManualSwitch = value; Raise(); Changed(); } }
        public bool ReturnTvHomeOnManualSwitch { get => Settings.ReturnTvHomeOnManualSwitch; set { Settings.ReturnTvHomeOnManualSwitch = value; Raise(); Changed(); } }
        public string AdbPath { get => Settings.AdbPath; set { Settings.AdbPath = value.Trim(); Raise(); Changed(); } }
        public HdrOption DesktopHdr
        {
            get => DesktopHdrOptions.First(o => o.Mode == Settings.DesktopHdr);
            set
            {
                if (value == null || Settings.DesktopHdr == value.Mode) return;
                Settings.DesktopHdr = value.Mode;
                Raise();
                Changed();
            }
        }
        public string DesktopReturnApp
        {
            get => Settings.DesktopReturnApp;
            set
            {
                var v = (value ?? "").Trim();
                if (Settings.DesktopReturnApp == v) return;
                Settings.DesktopReturnApp = v;
                Raise();
                Changed();
            }
        }
        public AccentTintOption SelectedAccentTint
        {
            get => AccentTintOptions.First(o => o.Tint == Settings.AccentTint);
            set
            {
                if (value == null || Settings.AccentTint == value.Tint) return;
                Settings.AccentTint = value.Tint;
                Raise();
                Changed();
            }
        }
        private string _adbTestResult = "";
        public string AdbTestResult { get => _adbTestResult; set => Set(ref _adbTestResult, value); }
        private bool _isTestingAdb;
        public bool IsTestingAdb { get => _isTestingAdb; set => Set(ref _isTestingAdb, value); }
        private string _updateStatusText = "No background checks · queries GitHub Releases only on click";
        public string UpdateStatusText { get => _updateStatusText; set => Set(ref _updateStatusText, value); }
        private string _updateReleaseUrl = "";
        public string UpdateReleaseUrl
        {
            get => _updateReleaseUrl;
            set
            {
                if (Set(ref _updateReleaseUrl, value))
                    Raise(nameof(HasUpdateAvailable));
            }
        }
        public bool HasUpdateAvailable => !string.IsNullOrEmpty(UpdateReleaseUrl);
        private bool _isCheckingUpdates;
        public bool IsCheckingUpdates { get => _isCheckingUpdates; set => Set(ref _isCheckingUpdates, value); }

        public DisplayInfo? SelectedTv
        {
            get => Displays.FirstOrDefault(d => DisplayManager.MatchesId(d, Settings.TvId));
            set
            {
                if (value == null || DisplayManager.MatchesId(value, Settings.TvId)) return;
                Settings.TvId = value.Id;
                Logger.Info($"Selected TV display: {value.DisplayName}");
                // If the newly selected TV was previously captured as a desktop monitor, remove it automatically.
                int removed = Settings.DesktopMonitors.RemoveAll(m => DisplayManager.MatchesId(value, m.Id));
                if (removed > 0)
                {
                    DisplayManager.ClearSavedConfig("desktop");
                    DesktopMonitors.Clear();
                    foreach (var m in Settings.DesktopMonitors) DesktopMonitors.Add(m);
                    Raise(nameof(HasNoDesktopMonitors));
                    Logger.Info($"Removed selected TV ({value.Id}) from saved desktop monitor list.");
                }
                CanCaptureDesktop = Controller.Displays.Any(d => d.Active && !DisplayManager.MatchesId(d, Settings.TvId));
                Raise();
                Raise(nameof(TvIdText));
                Raise(nameof(NeedsSetup));
                Changed();
            }
        }
        public string TvIdText => string.IsNullOrWhiteSpace(Settings.TvId) ? "Not selected" : Settings.TvId;

        public void RefreshAudioDevices()
        {
            var found = AudioManager.GetPlaybackDevices(includeUnplugged: true);
            AudioDevices.Clear();
            AudioDevices.Add(new AudioDeviceInfo { Id = "", Name = "Leave unchanged", IsActive = true });
            foreach (var d in found) AudioDevices.Add(d);

            void EnsureSaved(string id, string name)
            {
                if (string.IsNullOrWhiteSpace(id)) return;
                if (AudioDevices.Any(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) return;
                AudioDevices.Add(new AudioDeviceInfo
                {
                    Id = id,
                    Name = string.IsNullOrWhiteSpace(name) ? id : name,
                    IsActive = false
                });
            }
            EnsureSaved(Settings.DesktopAudioDeviceId, Settings.DesktopAudioDeviceName);
            EnsureSaved(Settings.TvAudioDeviceId, Settings.TvAudioDeviceName);

            Raise(nameof(SelectedDesktopAudio));
            Raise(nameof(SelectedTvAudio));
        }

        public AudioDeviceInfo? SelectedDesktopAudio
        {
            get => AudioDevices.FirstOrDefault(d => d.Id.Equals(Settings.DesktopAudioDeviceId ?? "", StringComparison.OrdinalIgnoreCase))
                   ?? AudioDevices.FirstOrDefault();
            set
            {
                if (value == null) return;
                if (string.Equals(Settings.DesktopAudioDeviceId, value.Id, StringComparison.OrdinalIgnoreCase)) return;
                Settings.DesktopAudioDeviceId = value.Id;
                Settings.DesktopAudioDeviceName = string.IsNullOrEmpty(value.Id) ? "" : value.Name;
                Raise();
                Changed();
            }
        }

        public AudioDeviceInfo? SelectedTvAudio
        {
            get => AudioDevices.FirstOrDefault(d => d.Id.Equals(Settings.TvAudioDeviceId ?? "", StringComparison.OrdinalIgnoreCase))
                   ?? AudioDevices.FirstOrDefault();
            set
            {
                if (value == null) return;
                if (string.Equals(Settings.TvAudioDeviceId, value.Id, StringComparison.OrdinalIgnoreCase)) return;
                Settings.TvAudioDeviceId = value.Id;
                Settings.TvAudioDeviceName = string.IsNullOrEmpty(value.Id) ? "" : value.Name;
                Raise();
                Changed();
            }
        }
    }
}
