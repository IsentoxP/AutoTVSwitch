using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Input;
using AutoTVSwitch.Core;
using AutoTVSwitch.Display;
using AutoTVSwitch.Native;

namespace AutoTVSwitch.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        [STAThread]
        private static int Main()
        {
            Run("AppSettings: Clean defaults contain no personal hardware data", TestCleanDefaults);
            Run("AppSettings: Normalization clamps values and deduplicates mode IDs", TestAppSettingsNormalize);
            Run("AppSettings: SaveTo / LoadFrom round-trip", TestAppSettingsRoundTrip);
            Run("AppSettings: Corrupt JSON creates .bak and returns defaults", TestAppSettingsCorruptBackup);
            Run("AppSettings: IsAutoWatchEnabled & IsAdbOnDemand matrix", TestAdbModeMatrix);
            Run("TvMode: ResolutionLabel formatting", TestResolutionLabel);
            Run("TvRemote: ParseState valid and malformed inputs", TestParseState);
            Run("TvRemote: ParseActiveInputId extracts HDMI input suffix", TestParseActiveInputId);
            Run("TvRemote: ShouldSendHomeKey guards standby and streaming apps", TestShouldSendHomeKey);
            Run("TvRemote: ShellQuote escapes special characters", TestShellQuote);
            Run("DisplayManager: ParseShortId extracts EDID short id", TestParseShortId);
            Run("DisplayManager: AssignDisplayIds disambiguates identical monitors", TestAssignDisplayIds);
            Run("DisplayManager: SelectBestMode exact, near, progressive, and half-rate", TestSelectBestMode);
            Run("DisplayManager: SelectBestModeForOrientation handles portrait rotation", TestSelectBestModeForOrientation);
            Run("SwitchController: MatchTvMode handles exact, preferred, and 48->24 Hz fallback", TestMatchTvMode);
            Run("SwitchController: ParseLaunchTarget handles URIs, quoted paths, and args", TestParseLaunchTarget);
            Run("SwitchController: ParseDesktopReturnAction handles URI, close:, minimize:", TestParseDesktopReturnAction);
            Run("UpdateChecker: ParseVersion and ParseReleaseJson compare semver safely", TestUpdateChecker);
            Run("HotkeyManager: TryParse and Format round-trip", TestHotkeyParseAndFormat);

            Console.WriteLine();
            Console.WriteLine($"Tests completed: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine($"  [OK]   {name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.Error.WriteLine($"  [FAIL] {name}: {ex.Message}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string label = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{label}{(label.Length > 0 ? ": " : "")}expected <{expected}>, got <{actual}>");
        }

        private static string CreateTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "AutoTVSwitch_Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TestCleanDefaults()
        {
            var d = AppSettings.CreateDefault();
            AssertEqual("", d.TvAdbAddress, "Default TvAdbAddress should be empty");
            AssertEqual("", d.TvId, "Default TvId should be empty");
            AssertEqual(0, d.DesktopMonitors.Count, "Default DesktopMonitors should be empty");
            AssertEqual(false, d.UseAdb, "ADB should be disabled by default");
            AssertEqual(false, d.StartWithWindows, "Autostart should be disabled by default");
            AssertEqual(false, d.StartMinimized, "StartMinimized should be disabled by default");
            AssertEqual("", d.DesktopAudioDeviceId, "Default DesktopAudioDeviceId should be empty");
            AssertEqual("", d.TvAudioDeviceId, "Default TvAudioDeviceId should be empty");
            AssertEqual(true, d.WakeTvOnManualSwitch, "WakeTvOnManualSwitch should be true by default");
            AssertEqual(true, d.ReturnTvHomeOnManualSwitch, "ReturnTvHomeOnManualSwitch should be true by default");
            AssertEqual(HdrMode.Unchanged, d.DesktopHdr, "DesktopHdr should be Unchanged by default");
            AssertEqual("", d.DesktopReturnApp, "DesktopReturnApp should be empty by default");
            AssertEqual(AccentTint.SmokedCrystal, d.AccentTint, "AccentTint should default to SmokedCrystal");
            Assert(d.TvModes.Count == 4, "Should ship with 4 default TV modes");
            foreach (var m in d.TvModes)
            {
                AssertEqual(DlgMode.Unchanged, m.Dlg, $"Default DLG for {m.Name}");
                AssertEqual(HdrMode.Unchanged, m.Hdr, $"Default HDR for {m.Name}");
                AssertEqual("", m.LaunchApp, $"Default LaunchApp for {m.Name}");
            }
        }

        private static void TestAppSettingsNormalize()
        {
            var s = new AppSettings
            {
                TvHdmiPort = 99,
                TvMenuPictureIndex = -2,
                TvMenuDlgIndex = 500,
                TvName = "   ",
                TvHdmiInputId = "",
                DefaultTvModeId = "nonexistent",
                DesktopMonitors = new List<MonitorSetting>
                {
                    new() { Id = "  MON1 ", Name = "", Width = 50, Height = 50, RefreshRate = 0, Orientation = 9 },
                    new() { Id = "  ", Name = "Ignored" }
                },
                TvModes = new List<TvMode>
                {
                    new() { Id = "dup", Name = "  ", Width = 100, Height = 100, RefreshRate = 9999, Glyph = "" },
                    new() { Id = "dup", Name = "Second", Width = 3840, Height = 2160, RefreshRate = 60 }
                }
            };

            s.Normalize();

            AssertEqual(4, s.TvHdmiPort, "TvHdmiPort");
            AssertEqual(0, s.TvMenuPictureIndex, "TvMenuPictureIndex");
            AssertEqual(50, s.TvMenuDlgIndex, "TvMenuDlgIndex");
            AssertEqual("TV", s.TvName, "TvName");
            AssertEqual("HW2", s.TvHdmiInputId, "TvHdmiInputId");
            AssertEqual(1, s.DesktopMonitors.Count, "DesktopMonitors count");
            AssertEqual("MON1", s.DesktopMonitors[0].Id, "Monitor Id trimmed");
            AssertEqual(320, s.DesktopMonitors[0].Width, "Monitor Width clamped");
            AssertEqual(3, s.DesktopMonitors[0].Orientation, "Monitor Orientation clamped");
            AssertEqual(2, s.TvModes.Count, "TvModes count");
            Assert(s.TvModes[0].Id != s.TvModes[1].Id, "Duplicate TvMode IDs must be deduplicated");
            AssertEqual("New Mode", s.TvModes[0].Name, "Empty mode name fallback");
            AssertEqual(320, s.TvModes[0].Width, "Mode width clamped");
            AssertEqual(1000, s.TvModes[0].RefreshRate, "Mode Hz clamped");
            AssertEqual(s.TvModes[0].Id, s.DefaultTvModeId, "Invalid DefaultTvModeId reset to first mode");
        }

        private static void TestAppSettingsRoundTrip()
        {
            var dir = CreateTempDir();
            try
            {
                var path = Path.Combine(dir, "settings.json");
                var original = AppSettings.CreateDefault();
                original.TvName = "Living Room TV";
                original.UseAdb = true;
                original.AutoSwitch = false;
                original.TvHdmiPort = 3;
                original.DesktopAudioDeviceId = "dev-desk";
                original.DesktopAudioDeviceName = "Headphones";
                original.TvAudioDeviceId = "dev-tv";
                original.TvAudioDeviceName = "HDMI TV";
                original.TvModes[1].Hdr = HdrMode.On;
                original.TvModes[3].LaunchApp = "steam://open/bigpicture";
                original.ReturnTvHomeOnManualSwitch = false;
                original.DesktopHdr = HdrMode.Off;
                original.DesktopReturnApp = "steam://close/bigpicture";
                original.AccentTint = AccentTint.Petrol;
                original.DesktopMonitors.Add(new MonitorSetting
                {
                    Id = "MON2", Name = "Side Portrait", Width = 1080, Height = 1920, RefreshRate = 60, X = -1080, Y = 0, Orientation = 1
                });
                original.SaveTo(path);

                var loaded = AppSettings.LoadFrom(path);
                AssertEqual("Living Room TV", loaded.TvName);
                AssertEqual(true, loaded.UseAdb);
                AssertEqual(false, loaded.AutoSwitch);
                AssertEqual(3, loaded.TvHdmiPort);
                AssertEqual("dev-desk", loaded.DesktopAudioDeviceId);
                AssertEqual("dev-tv", loaded.TvAudioDeviceId);
                AssertEqual(HdrMode.On, loaded.TvModes[1].Hdr);
                AssertEqual("steam://open/bigpicture", loaded.TvModes[3].LaunchApp);
                AssertEqual(false, loaded.ReturnTvHomeOnManualSwitch);
                AssertEqual(HdrMode.Off, loaded.DesktopHdr);
                AssertEqual("steam://close/bigpicture", loaded.DesktopReturnApp);
                AssertEqual(AccentTint.Petrol, loaded.AccentTint);
                AssertEqual(1, loaded.DesktopMonitors.Count);
                AssertEqual(1, loaded.DesktopMonitors[0].Orientation);
                Assert(loaded.DesktopMonitors[0].Summary.Contains("Portrait (90°)"), "Portrait orientation in summary");
                AssertEqual(AppSettings.CurrentVersion, loaded.Version);
            }
            finally { Directory.Delete(dir, true); }
        }

        private static void TestAppSettingsCorruptBackup()
        {
            var dir = CreateTempDir();
            try
            {
                var path = Path.Combine(dir, "settings.json");
                File.WriteAllText(path, "{ invalid json !!!");

                var loaded = AppSettings.LoadFrom(path);
                Assert(File.Exists(path + ".bak"), "Corrupt settings should be backed up to .bak");
                AssertEqual(AppSettings.CurrentVersion, loaded.Version);
                Assert(loaded.TvModes.Count >= 1, "Fallback defaults should have modes");
            }
            finally { Directory.Delete(dir, true); }
        }

        private static void TestAdbModeMatrix()
        {
            var s = new AppSettings { UseAdb = false, AutoSwitch = true };
            AssertEqual(false, s.IsAutoWatchEnabled, "No ADB -> no auto watch");
            AssertEqual(false, s.IsAdbOnDemand, "No ADB -> not on demand");

            s.UseAdb = true; s.AutoSwitch = false;
            AssertEqual(false, s.IsAutoWatchEnabled, "ADB + AutoSwitch=false -> no auto watch");
            AssertEqual(true, s.IsAdbOnDemand, "ADB + AutoSwitch=false -> on demand");

            s.UseAdb = true; s.AutoSwitch = true;
            AssertEqual(true, s.IsAutoWatchEnabled, "ADB + AutoSwitch=true -> auto watch");
            AssertEqual(false, s.IsAdbOnDemand, "ADB + AutoSwitch=true -> not on demand");
        }

        private static void TestResolutionLabel()
        {
            AssertEqual("8K", new TvMode { Width = 7680, Height = 4320 }.ResolutionLabel);
            AssertEqual("4K", new TvMode { Width = 3840, Height = 2160 }.ResolutionLabel);
            AssertEqual("1440p", new TvMode { Width = 2560, Height = 1440 }.ResolutionLabel);
            AssertEqual("1080p", new TvMode { Width = 1920, Height = 1080 }.ResolutionLabel);
            AssertEqual("720p", new TvMode { Width = 1280, Height = 720 }.ResolutionLabel);
        }

        private static void TestParseState()
        {
            var on = TvRemote.ParseState("STATE Awake 1 com.android.tv.launcher/.Home");
            Assert(on != null && on.Awake && on.OnHdmi && on.Activity == "com.android.tv.launcher/.Home", "Awake + HDMI");

            var otherApp = TvRemote.ParseState("STATE Awake 0 home");
            Assert(otherApp != null && otherApp.Awake && !otherApp.OnHdmi && otherApp.Activity == "home", "Awake + Home");

            var asleep = TvRemote.ParseState("STATE Asleep 0");
            Assert(asleep != null && !asleep.Awake && !asleep.OnHdmi, "Asleep");

            // Empty wakefulness (busy TV) must never be misread as Standby.
            Assert(TvRemote.ParseState("STATE  0 ") == null, "Empty wakefulness must return null");
            Assert(TvRemote.ParseState("STATE Awake") == null, "Missing session count must return null");
            Assert(TvRemote.ParseState("HEARTBEAT") == null, "Non-STATE line must return null");
            Assert(TvRemote.ParseState(null) == null, "Null line must return null");
        }

        private static void TestParseActiveInputId()
        {
            var sample = """
                UserState 0:
                  sessionStateMap:
                    token: android.os.BinderProxy@123
                      inputId: com.mediatek.tvinput/.hdmi.HDMIInputService/HW2
                      client: com.amazon.tv.launcher
                """;
            AssertEqual("HW2", TvRemote.ParseActiveInputId(sample), "Standard MediaTek HDMI input");

            var multi = """
                  inputId: com.google.android.videos/.TvInputService/TUNER1
                  inputId: com.droidlogic.tvinput/.services.Hdmi1InputService/HW5
                """;
            AssertEqual("HW5", TvRemote.ParseActiveInputId(multi), "Prefers HDMI input over tuner");

            Assert(TvRemote.ParseActiveInputId("no sessions here") == null, "No inputId returns null");
            Assert(TvRemote.ParseActiveInputId("") == null, "Empty returns null");
        }

        private static void TestShouldSendHomeKey()
        {
            var onHdmi = new TvState { Awake = true, OnHdmi = true };
            var awakeOtherApp = new TvState { Awake = true, OnHdmi = false };
            var asleep = new TvState { Awake = false, OnHdmi = false };

            AssertEqual(true, TvRemote.ShouldSendHomeKey(onHdmi, false, false), "Awake on PC HDMI -> send Home");
            AssertEqual(false, TvRemote.ShouldSendHomeKey(awakeOtherApp, false, false), "Streaming app / Home -> do not interrupt");
            AssertEqual(true, TvRemote.ShouldSendHomeKey(awakeOtherApp, true, false), "Awake with active HDMI fallback -> send Home");
            AssertEqual(true, TvRemote.ShouldSendHomeKey(awakeOtherApp, false, true), "Just woken to HDMI by app -> send Home");
            AssertEqual(false, TvRemote.ShouldSendHomeKey(asleep, true, true), "Standby TV must never be woken");
            AssertEqual(false, TvRemote.ShouldSendHomeKey(null, true, true), "Null state must not send Home");
        }

        private static void TestShellQuote()
        {
            AssertEqual("'HW2'", TvRemote.ShellQuote("HW2"));
            AssertEqual("'DLG; rm -rf /'", TvRemote.ShellQuote("DLG; rm -rf /"));
            AssertEqual("'Picture'\\''s'", TvRemote.ShellQuote("Picture's"));
        }

        private static void TestParseShortId()
        {
            AssertEqual("MON0001", DisplayManager.ParseShortId(@"\\?\DISPLAY#MON0001#5&123456&0&UID4352#{e6f07b5f}"));
            AssertEqual("TV00001", DisplayManager.ParseShortId(@"\\?\DISPLAY#tv00001#1&2"));
            AssertEqual("", DisplayManager.ParseShortId("no-hashes"));
            AssertEqual("", DisplayManager.ParseShortId(""));
            AssertEqual("", DisplayManager.ParseShortId(null));
        }

        private static void TestAssignDisplayIds()
        {
            // Unique monitors keep plain short IDs (backwards compatible)
            var unique = DisplayManager.AssignDisplayIds(new[]
            {
                ("MON0001", @"\\?\DISPLAY#MON0001#5&111&0&UID4352#{e6f07b5f}"),
                ("TV00001", @"\\?\DISPLAY#TV00001#5&222&0&UID4356#{e6f07b5f}")
            });
            AssertEqual("MON0001", unique[0], "Unique monitor 1");
            AssertEqual("TV00001", unique[1], "Unique TV");

            // Two identical monitors get stable UID suffixes
            var dupes = DisplayManager.AssignDisplayIds(new[]
            {
                ("DELA123", @"\\?\DISPLAY#DELA123#5&111&0&UID4352#{e6f07b5f}"),
                ("DELA123", @"\\?\DISPLAY#DELA123#5&111&0&UID4356#{e6f07b5f}"),
                ("GSM5B7F", @"\\?\DISPLAY#GSM5B7F#5&111&0&UID4360#{e6f07b5f}")
            });
            AssertEqual("DELA123#UID4352", dupes[0], "Identical monitor 1 disambiguated");
            AssertEqual("DELA123#UID4356", dupes[1], "Identical monitor 2 disambiguated");
            AssertEqual("GSM5B7F", dupes[2], "Unique TV untouched");

            // MatchesId matches disambiguated saved ID even if only one monitor is currently connected
            var singleRemaining = new DisplayInfo
            {
                Id = "DELA123",
                DevicePath = @"\\?\DISPLAY#DELA123#5&111&0&UID4352#{e6f07b5f}"
            };
            Assert(DisplayManager.MatchesId(singleRemaining, "DELA123#UID4352"), "Matches disambiguated ID");
            Assert(!DisplayManager.MatchesId(singleRemaining, "DELA123#UID4356"), "Does not match other port UID");
            Assert(DisplayManager.MatchesId(singleRemaining, "DELA123"), "Matches plain ID");
        }

        private static DEVMODE MakeMode(int w, int h, int hz, uint flags = 0, uint fixedOutput = 0)
        {
            var dm = DEVMODE.Create();
            dm.dmPelsWidth = (uint)w;
            dm.dmPelsHeight = (uint)h;
            dm.dmDisplayFrequency = (uint)hz;
            dm.dmDisplayFlags = flags;
            dm.dmDisplayFixedOutput = fixedOutput;
            return dm;
        }

        private static void TestSelectBestMode()
        {
            var modes = new List<DEVMODE>
            {
                MakeMode(3840, 2160, 60, flags: NativeMethods.DM_INTERLACED),
                MakeMode(3840, 2160, 60, flags: 0, fixedOutput: 2),
                MakeMode(3840, 2160, 60, flags: 0, fixedOutput: 0),
                MakeMode(3840, 2160, 24),
                MakeMode(2560, 1440, 143),
                MakeMode(1920, 1080, 60)
            };

            // Progressive + default scaling preferred over interlaced
            var m60 = DisplayManager.SelectBestMode(modes, 3840, 2160, 60, out bool half);
            Assert(m60 != null && m60.Value.dmDisplayFlags == 0 && m60.Value.dmDisplayFixedOutput == 0 && !half, "Progressive default 4K60");

            // ±1 Hz rounding (144 -> 143)
            var m144 = DisplayManager.SelectBestMode(modes, 2560, 1440, 144, out half);
            Assert(m144 != null && m144.Value.dmDisplayFrequency == 143 && !half, "Near 144->143 Hz");

            // Film 48 Hz falls back to 24 Hz
            var m48 = DisplayManager.SelectBestMode(modes, 3840, 2160, 48, out half);
            Assert(m48 != null && m48.Value.dmDisplayFrequency == 24 && half, "Film 48->24 Hz fallback");

            // 120 Hz must NOT fall back to 60 Hz (waits for DLG)
            var m120 = DisplayManager.SelectBestMode(modes, 1920, 1080, 120, out half);
            Assert(m120 == null && !half, "120 Hz must not fall back to 60 Hz");

            // Unsupported resolution returns null
            var mMissing = DisplayManager.SelectBestMode(modes, 1280, 720, 60, out half);
            Assert(mMissing == null, "Unsupported resolution");
        }

        private static void TestSelectBestModeForOrientation()
        {
            // Windows enumerates native landscape 1920x1080 even when the monitor is mounted vertically.
            var nativeModes = new List<DEVMODE>
            {
                MakeMode(1920, 1080, 60),
                MakeMode(1920, 1080, 144)
            };

            // Portrait 90° (1080x1920) resolves via swapped native mode and sets oriented W/H + dmDisplayOrientation=1.
            var portrait = DisplayManager.SelectBestModeForOrientation(nativeModes, 1080, 1920, 60, (int)NativeMethods.DMDO_90, out bool half);
            Assert(portrait != null && !half, "Portrait mode should resolve");
            AssertEqual(1080u, portrait!.Value.dmPelsWidth, "Portrait width");
            AssertEqual(1920u, portrait.Value.dmPelsHeight, "Portrait height");
            AssertEqual(60u, portrait.Value.dmDisplayFrequency, "Portrait Hz");
            AssertEqual(NativeMethods.DMDO_90, portrait.Value.dmDisplayOrientation, "Portrait 90° orientation");

            // Portrait 270° at 144 Hz
            var portrait270 = DisplayManager.SelectBestModeForOrientation(nativeModes, 1080, 1920, 144, (int)NativeMethods.DMDO_270, out half);
            Assert(portrait270 != null && portrait270.Value.dmDisplayOrientation == NativeMethods.DMDO_270 && portrait270.Value.dmDisplayFrequency == 144, "Portrait 270° @ 144 Hz");

            // Landscape (orientation 0) must NOT match swapped portrait dimensions
            var badLandscape = DisplayManager.SelectBestModeForOrientation(nativeModes, 1080, 1920, 60, (int)NativeMethods.DMDO_DEFAULT, out _);
            Assert(badLandscape == null, "Landscape must not swap dimensions");

            // Flipped 180° keeps landscape dimensions and sets DMDO_180
            var flipped = DisplayManager.SelectBestModeForOrientation(nativeModes, 1920, 1080, 60, (int)NativeMethods.DMDO_180, out _);
            Assert(flipped != null && flipped.Value.dmDisplayOrientation == NativeMethods.DMDO_180, "Flipped 180°");
        }

        private static void TestMatchTvMode()
        {
            var modes = new List<TvMode>
            {
                new() { Id = "standard", Name = "Standard", Width = 3840, Height = 2160, RefreshRate = 60 },
                new() { Id = "movies", Name = "Movies", Width = 3840, Height = 2160, RefreshRate = 48 },
                new() { Id = "high-hz", Name = "High Refresh", Width = 1920, Height = 1080, RefreshRate = 120 },
                new() { Id = "standard2", Name = "Standard Alt", Width = 3840, Height = 2160, RefreshRate = 60 }
            };

            AssertEqual("standard", SwitchController.MatchTvMode(modes, 3840, 2160, 60)?.Id, "Exact 4K60");
            AssertEqual("standard", SwitchController.MatchTvMode(modes, 3840, 2160, 59)?.Id, "Near 59 Hz");
            AssertEqual("standard2", SwitchController.MatchTvMode(modes, 3840, 2160, 60, "standard2")?.Id, "Preferred mode");
            AssertEqual("movies", SwitchController.MatchTvMode(modes, 3840, 2160, 24)?.Id, "48 Hz mode running at 24 Hz");
            Assert(SwitchController.MatchTvMode(modes, 1920, 1080, 60) == null, "120 Hz mode must not match 60 Hz");
        }

        private static void TestParseLaunchTarget()
        {
            var u = SwitchController.ParseLaunchTarget("steam://open/bigpicture");
            AssertEqual("steam://open/bigpicture", u.file, "URI file");
            AssertEqual("", u.args, "URI args");
            AssertEqual(true, u.isUri, "URI flag");

            var q = SwitchController.ParseLaunchTarget("\"C:\\Program Files\\Playnite\\Playnite.FullscreenApp.exe\" --start");
            AssertEqual(@"C:\Program Files\Playnite\Playnite.FullscreenApp.exe", q.file, "Quoted path");
            AssertEqual("--start", q.args, "Quoted args");
            AssertEqual(false, q.isUri, "Not URI");

            var simple = SwitchController.ParseLaunchTarget("notepad.exe readme.txt");
            AssertEqual("notepad.exe", simple.file, "Simple exe");
            AssertEqual("readme.txt", simple.args, "Simple args");
            AssertEqual(false, simple.isUri, "Simple not URI");

            var empty = SwitchController.ParseLaunchTarget("   ");
            AssertEqual("", empty.file, "Empty");
        }

        private static void TestParseDesktopReturnAction()
        {
            var uri = SwitchController.ParseDesktopReturnAction("steam://close/bigpicture");
            AssertEqual(DesktopReturnKind.Launch, uri.kind, "URI kind");
            AssertEqual("steam://close/bigpicture", uri.target, "URI target");

            var close = SwitchController.ParseDesktopReturnAction("close:Playnite.FullscreenApp.exe");
            AssertEqual(DesktopReturnKind.CloseProcess, close.kind, "Close kind");
            AssertEqual("Playnite.FullscreenApp", close.target, "Close process name stripped");

            var closePath = SwitchController.ParseDesktopReturnAction("CLOSE:\"C:\\Apps\\Kodi\\kodi.exe\"");
            AssertEqual(DesktopReturnKind.CloseProcess, closePath.kind, "Close full path kind");
            AssertEqual("kodi", closePath.target, "Close full path stripped");

            var min = SwitchController.ParseDesktopReturnAction("minimize:Playnite.FullscreenApp");
            AssertEqual(DesktopReturnKind.MinimizeProcess, min.kind, "Minimize kind");
            AssertEqual("Playnite.FullscreenApp", min.target, "Minimize target");

            var none = SwitchController.ParseDesktopReturnAction("close:   ");
            AssertEqual(DesktopReturnKind.None, none.kind, "Empty close target");
        }

        private static void TestUpdateChecker()
        {
            AssertEqual(new Version(1, 2, 0), UpdateChecker.ParseVersion("v1.2.0"), "Standard tag");
            AssertEqual(new Version(2, 0, 1), UpdateChecker.ParseVersion("2.0.1-beta.1"), "Pre-release tag");
            Assert(UpdateChecker.ParseVersion("invalid") == null, "Invalid version");

            var newerJson = """{"tag_name":"v1.3.0","html_url":"https://github.com/IsentoxP/AutoTVSwitch/releases/tag/v1.3.0"}""";
            var newer = UpdateChecker.ParseReleaseJson(newerJson, new Version(1, 2, 0));
            AssertEqual(UpdateStatus.UpdateAvailable, newer.Status, "Update available");
            AssertEqual("1.3.0", newer.LatestVersion, "Latest version");
            AssertEqual("https://github.com/IsentoxP/AutoTVSwitch/releases/tag/v1.3.0", newer.ReleaseUrl, "Release URL");

            var same = UpdateChecker.ParseReleaseJson("""{"tag_name":"v1.2.0","html_url":"https://evil.example/phish"}""", new Version(1, 2, 0));
            AssertEqual(UpdateStatus.UpToDate, same.Status, "Up to date");
            Assert(UpdateChecker.IsSafeReleaseUrl(same.ReleaseUrl), "Unsafe release URL replaced with safe GitHub URL");
        }

        private static void TestHotkeyParseAndFormat()
        {
            Assert(HotkeyManager.TryParse("Ctrl+Alt+1", out uint m1, out uint vk1), "Ctrl+Alt+1");
            AssertEqual(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, m1);
            Assert(vk1 != 0, "vk non-zero");

            Assert(HotkeyManager.TryParse("Ctrl+Shift+0", out uint m2, out uint vk2), "Ctrl+Shift+0");
            AssertEqual(NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, m2);
            Assert(vk2 != 0, "vk2 non-zero");

            Assert(!HotkeyManager.TryParse("1", out _, out _), "No modifier must fail");
            Assert(!HotkeyManager.TryParse("", out _, out _), "Empty must fail");
            Assert(!HotkeyManager.TryParse("Foo+1", out _, out _), "Unknown modifier must fail");

            foreach (var key in new[] { Key.D0, Key.D4, Key.NumPad7, Key.A, Key.F5 })
            {
                var formatted = HotkeyManager.Format(ModifierKeys.Control | ModifierKeys.Alt, key);
                Assert(HotkeyManager.TryParse(formatted, out uint mods, out uint vk), $"Round-trip failed for {formatted}");
                AssertEqual(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, mods);
                Assert(vk != 0, $"VK non-zero for {formatted}");
            }
        }
    }
}
