using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoTVSwitch.Core
{
    public enum DlgMode { Unchanged, On, Off }
    public enum HdrMode { Unchanged, On, Off }
    public enum AccentTint { SmokedCrystal, Slate, Petrol, WarmStone }

    public sealed class MonitorSetting
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public int RefreshRate { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public bool Primary { get; set; }
        public int Orientation { get; set; }

        [JsonIgnore]
        public string OrientationLabel => Orientation switch
        {
            1 => "Portrait (90°)",
            2 => "Flipped (180°)",
            3 => "Portrait (270°)",
            _ => ""
        };

        [JsonIgnore]
        public string Summary => $"{Width} × {Height} · {RefreshRate} Hz · Position {X}, {Y}" +
                                 (string.IsNullOrEmpty(OrientationLabel) ? "" : $" · {OrientationLabel}") +
                                 (Primary ? " · Primary" : "");
    }

    public sealed class TvMode
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New Mode";
        public string Glyph { get; set; } = "\uE7F4";
        public int Width { get; set; } = 3840;
        public int Height { get; set; } = 2160;
        public int RefreshRate { get; set; } = 60;
        public string Hotkey { get; set; } = "";
        public DlgMode Dlg { get; set; } = DlgMode.Unchanged;
        public HdrMode Hdr { get; set; } = HdrMode.Unchanged;
        public string LaunchApp { get; set; } = "";

        [JsonIgnore] public string Summary => $"{Width} × {Height} · {RefreshRate} Hz";
        [JsonIgnore] public string ResolutionLabel => Width >= 7680 ? "8K" : Width >= 3840 ? "4K" : Width >= 2560 ? "1440p" : Width >= 1920 ? "1080p" : $"{Height}p";
    }

    public sealed class AppSettings
    {
        public const int CurrentVersion = 1;
        public int Version { get; set; } = CurrentVersion;

        // Optional Android TV / Fire OS control via ADB
        public bool UseAdb { get; set; } = false;
        public bool AutoSwitch { get; set; } = true;
        public string TvAdbAddress { get; set; } = "";
        public string AdbPath { get; set; } = "";
        public string TvHdmiInputId { get; set; } = "HW2";
        public int TvHdmiPort { get; set; } = 1;
        public string TvMacAddress { get; set; } = "";   // optional Wake-on-LAN target; works without ADB
        public bool WakeTvOnManualSwitch { get; set; } = true;
        public bool ReturnTvHomeOnManualSwitch { get; set; } = true;
        public int TvMenuPictureIndex { get; set; } = 2;   // "Picture" entry in quick settings (0-based)
        public int TvMenuDlgIndex { get; set; } = 9;       // "DLG" entry in the picture menu (0-based)

        // Displays & modes
        public string TvId { get; set; } = "";
        public string TvName { get; set; } = "TV";
        public List<MonitorSetting> DesktopMonitors { get; set; } = new();
        public List<TvMode> TvModes { get; set; } = new();
        public string DefaultTvModeId { get; set; } = "";
        public bool DisableMonitorsInTvMode { get; set; } = true;
        public HdrMode DesktopHdr { get; set; } = HdrMode.Unchanged;
        public string DesktopReturnApp { get; set; } = "";

        // Optional audio output switching
        public string DesktopAudioDeviceId { get; set; } = "";
        public string DesktopAudioDeviceName { get; set; } = "";
        public string TvAudioDeviceId { get; set; } = "";
        public string TvAudioDeviceName { get; set; } = "";

        // General & appearance
        public bool StartWithWindows { get; set; } = false;
        public bool StartMinimized { get; set; } = false;
        public bool Notifications { get; set; } = true;
        public bool HotkeysEnabled { get; set; } = true;
        public string DesktopHotkey { get; set; } = "Ctrl+Alt+0";
        public AccentTint AccentTint { get; set; } = AccentTint.SmokedCrystal;

        [JsonIgnore] public TvMode? DefaultTvMode => TvModes.FirstOrDefault(m => m.Id == DefaultTvModeId) ?? TvModes.FirstOrDefault();
        /// <summary>True when background ADB monitoring and automatic switching are active.</summary>
        [JsonIgnore] public bool IsAutoWatchEnabled => UseAdb && AutoSwitch;
        /// <summary>True when ADB is enabled for manual switches only (no background watcher; disconnects afterwards).</summary>
        [JsonIgnore] public bool IsAdbOnDemand => UseAdb && !AutoSwitch;

        public static string Folder { get; internal set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoTVSwitch");
        private static string FilePath => Path.Combine(Folder, "settings.json");
        private static readonly object SaveSync = new();

        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static AppSettings Load() => LoadFrom(FilePath);

        internal static AppSettings LoadFrom(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
                    if (s != null)
                    {
                        s.Version = CurrentVersion;
                        s.Normalize();
                        return s;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Failed to load settings: " + ex.Message);
                TryBackupCorruptFile(path);
            }
            return CreateDefault();
        }

        private static void TryBackupCorruptFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Copy(path, path + ".bak", overwrite: true);
            }
            catch { }
        }

        public void Normalize()
        {
            TvAdbAddress = (TvAdbAddress ?? "").Trim();
            AdbPath = (AdbPath ?? "").Trim();
            TvHdmiInputId = string.IsNullOrWhiteSpace(TvHdmiInputId) ? "HW2" : TvHdmiInputId.Trim();
            TvHdmiPort = Math.Clamp(TvHdmiPort, 1, 4);
            TvMenuPictureIndex = Math.Clamp(TvMenuPictureIndex, 0, 50);
            TvMenuDlgIndex = Math.Clamp(TvMenuDlgIndex, 0, 50);
            TvMacAddress = WakeOnLan.ParseMac(TvMacAddress) is { } mac ? WakeOnLan.Format(mac) : "";
            TvId = (TvId ?? "").Trim();
            TvName = string.IsNullOrWhiteSpace(TvName) ? "TV" : TvName.Trim();
            DesktopHotkey = (DesktopHotkey ?? "").Trim();
            DefaultTvModeId = (DefaultTvModeId ?? "").Trim();
            DesktopReturnApp = (DesktopReturnApp ?? "").Trim();
            if (!Enum.IsDefined(DesktopHdr)) DesktopHdr = HdrMode.Unchanged;
            if (!Enum.IsDefined(AccentTint)) AccentTint = AccentTint.SmokedCrystal;
            DesktopAudioDeviceId = (DesktopAudioDeviceId ?? "").Trim();
            DesktopAudioDeviceName = (DesktopAudioDeviceName ?? "").Trim();
            TvAudioDeviceId = (TvAudioDeviceId ?? "").Trim();
            TvAudioDeviceName = (TvAudioDeviceName ?? "").Trim();

            DesktopMonitors = (DesktopMonitors ?? new List<MonitorSetting>())
                .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Id))
                .ToList();
            foreach (var m in DesktopMonitors)
            {
                m.Id = m.Id.Trim();
                m.Name = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name.Trim();
                m.Width = Math.Clamp(m.Width, 320, 16384);
                m.Height = Math.Clamp(m.Height, 200, 16384);
                m.RefreshRate = Math.Clamp(m.RefreshRate, 1, 1000);
                m.Orientation = Math.Clamp(m.Orientation, 0, 3);
            }

            TvModes = (TvModes ?? new List<TvMode>()).Where(m => m != null).ToList();
            if (TvModes.Count == 0) TvModes = CreateDefaultModes();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in TvModes)
            {
                if (string.IsNullOrWhiteSpace(m.Id) || !seenIds.Add(m.Id))
                {
                    m.Id = Guid.NewGuid().ToString("N");
                    seenIds.Add(m.Id);
                }
                m.Name = string.IsNullOrWhiteSpace(m.Name) ? "New Mode" : m.Name.Trim();
                m.Glyph = string.IsNullOrWhiteSpace(m.Glyph) ? "\uE7F4" : m.Glyph;
                m.Width = Math.Clamp(m.Width, 320, 16384);
                m.Height = Math.Clamp(m.Height, 200, 16384);
                m.RefreshRate = Math.Clamp(m.RefreshRate, 1, 1000);
                m.Hotkey = (m.Hotkey ?? "").Trim();
                m.LaunchApp = (m.LaunchApp ?? "").Trim();
            }

            if (TvModes.All(m => m.Id != DefaultTvModeId))
                DefaultTvModeId = TvModes[0].Id;
        }

        public void Save() => SaveTo(FilePath);

        internal void SaveTo(string path)
        {
            lock (SaveSync)
            {
                try
                {
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    var tmp = path + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                    File.Move(tmp, path, true);
                }
                catch (Exception ex)
                {
                    Logger.Error("Failed to save settings: " + ex.Message);
                }
            }
        }

        private static List<TvMode> CreateDefaultModes() => new()
        {
            new TvMode { Id = "standard", Name = "Standard", Glyph = "\uE7FC", Width = 3840, Height = 2160, RefreshRate = 60, Hotkey = "Ctrl+Alt+1", Dlg = DlgMode.Unchanged },
            new TvMode { Id = "movies", Name = "Movies", Glyph = "\uE714", Width = 3840, Height = 2160, RefreshRate = 24, Hotkey = "Ctrl+Alt+2", Dlg = DlgMode.Unchanged },
            new TvMode { Id = "broadcast", Name = "Sports / TV", Glyph = "\uE909", Width = 3840, Height = 2160, RefreshRate = 50, Hotkey = "Ctrl+Alt+3", Dlg = DlgMode.Unchanged },
            new TvMode { Id = "high-hz", Name = "120 Hz Gaming", Glyph = "\uE945", Width = 1920, Height = 1080, RefreshRate = 120, Hotkey = "Ctrl+Alt+4", Dlg = DlgMode.Unchanged },
        };

        public static AppSettings CreateDefault()
        {
            return new AppSettings
            {
                Version = CurrentVersion,
                TvModes = CreateDefaultModes(),
                DefaultTvModeId = "standard"
            };
        }
    }
}
