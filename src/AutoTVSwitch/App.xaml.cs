using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using AutoTVSwitch.Core;
using AutoTVSwitch.Display;
using AutoTVSwitch.Native;
using AutoTVSwitch.UI;

namespace AutoTVSwitch
{
    public partial class App : Application
    {
        private const string MutexName = "AutoTVSwitch.SingleInstance.v1";

        private Mutex? _mutex;
        private readonly CancellationTokenSource _commandCts = new();
        private TrayIcon? _tray;
        private TvWatcher? _watcher;
        private HotkeyManager? _hotkeys;
        private MainWindow? _window;
        private (bool, bool, string, string) _detectionKey;
        private bool _lastAutoStart;
        private AccentTint _lastAccentTint;
        private int _displayEventSeq;

        public AppSettings Settings { get; private set; } = null!;
        public SwitchController Controller { get; private set; } = null!;
        public TvRemote Remote { get; private set; } = null!;
        public MainViewModel ViewModel { get; private set; } = null!;
        public bool IsExiting { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, MutexName, out bool first);
            var command = RemoteCommand.Parse(e.Args);
            if (!first || command.Kind == CommandKind.Exit)
            {
                // Already running: hand the command to the active instance and leave.
                bool delivered = first || command.Kind == CommandKind.Tray || command.Send(RemoteCommand.PipeName);
                if (first) { try { _mutex.ReleaseMutex(); } catch { } }
                _mutex.Dispose();
                _mutex = null;
                Shutdown(delivered ? 0 : 1);
                return;
            }

            DispatcherUnhandledException += (_, ex) =>
            {
                Logger.Error("Unexpected error: " + ex.Exception.Message);
                ex.Handled = true;
            };

            base.OnStartup(e);
            Logger.Info("AutoTVSwitch started.");
            DisplayManager.Warning = Logger.Warn;

            Settings = AppSettings.Load();
            if (!System.IO.File.Exists(System.IO.Path.Combine(AppSettings.Folder, "settings.json")))
                Settings.Save();
            _lastAccentTint = Settings.AccentTint;
            ThemeManager.Apply(Settings.AccentTint);
            Remote = new TvRemote(() => Settings);
            Controller = new SwitchController(() => Settings, Remote);
            Controller.Changed += OnControllerChangedBackground;
            Controller.DetectionPause += p => { if (_watcher != null) _watcher.Paused = p; };
            ViewModel = new MainViewModel(Settings, Controller);
            ViewModel.SettingsChanged += OnSettingsChanged;
            Logger.Logged += entry =>
            {
                if (!IsExiting) Dispatcher.BeginInvoke(() => { if (!IsExiting) ViewModel.AddLog(entry); });
            };

            Controller.Notify += (title, text, error) => Dispatcher.BeginInvoke(() =>
            {
                if (!IsExiting && (Settings.Notifications || error)) _tray?.ShowNotification(title, text, error);
            });

            _tray = new TrayIcon(this);
            _hotkeys = new HotkeyManager();
            RegisterHotkeys();
            _lastAutoStart = Settings.StartWithWindows;
            AutoStart.Apply(Settings.StartWithWindows);

            _watcher = new TvWatcher(() => Settings, Remote);
            _detectionKey = BuildDetectionKey();
            _watcher.StatusChanged += (on, text) => Dispatcher.BeginInvoke(() =>
            {
                if (IsExiting) return;
                ViewModel.TvConnected = on;
                ViewModel.TvStatus = text;
            });
            _watcher.TvStateChanged += on => Dispatcher.BeginInvoke(() => { if (!IsExiting) OnTvStateChanged(on); });
            _watcher.Start();

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            ViewModel.RebuildTiles();
            Controller.Refresh();

            if (command.Kind == CommandKind.Show && !Settings.StartMinimized) ShowMainWindow();
            else TrimMemory();
            if (command.Kind is not (CommandKind.Show or CommandKind.Tray)) Execute(command);

            _ = Task.Run(() => RemoteCommand.ListenAsync(RemoteCommand.PipeName,
                c => Dispatcher.BeginInvoke(() => Execute(c)), _commandCts.Token));
        }

        private (bool, bool, string, string) BuildDetectionKey() =>
            (Settings.UseAdb, Settings.AutoSwitch, Settings.TvId,
             $"{Settings.TvAdbAddress}|{Settings.TvHdmiInputId}|{Settings.AdbPath}");

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs pe)
        {
            if (IsExiting) return;
            if (pe.Mode == PowerModes.Resume)
            {
                Logger.Info("Resumed from sleep.");
                _watcher?.Reset();
                Dispatcher.BeginInvoke(() => { if (!IsExiting) Controller.Refresh(); });
            }
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            if (IsExiting) return;
            int seq = Interlocked.Increment(ref _displayEventSeq);
            Task.Delay(250).ContinueWith(_ =>
            {
                if (IsExiting || Volatile.Read(ref _displayEventSeq) != seq) return;
                Dispatcher.BeginInvoke(() => { if (!IsExiting && !Controller.Busy) Controller.Refresh(); });
            });
        }

        private void OnControllerChangedBackground()
        {
            if (IsExiting) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (IsExiting) return;
                OnControllerChanged();
                if (_pendingAuto is bool q && !Controller.Busy) ApplyAutoSwitch(q);
            });
        }

        private void OnControllerChanged()
        {
            ViewModel.UpdateFromController();
            var tip = Controller.State switch
            {
                OutputState.Tv or OutputState.Mixed => $"AutoTVSwitch – {ViewModel.StateTitle}",
                OutputState.Desktop => "AutoTVSwitch – Desktop",
                _ => "AutoTVSwitch"
            };
            _tray?.UpdateState(Controller.State, tip);
        }

        private void OnTvStateChanged(bool on)
        {
            Logger.Info(on
                ? $"TV switched to HDMI {Settings.TvHdmiPort}."
                : "TV entered standby or left PC HDMI input.");
            if (!on) Controller.NotifyTvLeftHdmi();
            ApplyAutoSwitch(on);
        }

        // Transitions arriving while a switch is already running are queued so the latest state always wins.
        private bool? _pendingAuto;

        private void ApplyAutoSwitch(bool on)
        {
            if (IsExiting || !Settings.IsAutoWatchEnabled) return;
            if (Controller.Busy) { _pendingAuto = on; return; }
            _pendingAuto = null;

            Controller.Refresh();
            if (on && Controller.State != OutputState.Tv && Controller.State != OutputState.Mixed)
            {
                if (string.IsNullOrWhiteSpace(Settings.TvId))
                {
                    Logger.Warn("Skipping automatic TV switch: no TV display selected in Settings yet.");
                    return;
                }
                var mode = Settings.DefaultTvMode;
                if (mode != null) _ = Controller.SwitchToTvAsync(mode, "automatic");
            }
            else if (!on && Controller.State != OutputState.Desktop)
            {
                if (Settings.DesktopMonitors.Count == 0)
                {
                    Logger.Warn("Skipping automatic desktop switch: no desktop layout captured in Settings yet.");
                    return;
                }
                _ = Controller.SwitchToDesktopAsync("automatic");
            }
        }

        private void OnSettingsChanged()
        {
            RegisterHotkeys();
            if (_lastAutoStart != Settings.StartWithWindows)
            {
                _lastAutoStart = Settings.StartWithWindows;
                AutoStart.Apply(Settings.StartWithWindows);
            }
            if (_lastAccentTint != Settings.AccentTint)
            {
                _lastAccentTint = Settings.AccentTint;
                ThemeManager.Apply(Settings.AccentTint);
                _window?.RefreshWindowStyle();
            }
            ViewModel.RebuildTiles();
            var key = BuildDetectionKey();
            // Shut down background ADB watcher and adb server when ADB or Auto-Switch is turned off.
            if (!Settings.UseAdb || !Settings.AutoSwitch)
                Task.Run(() => Remote.Shutdown(force: false));
            if (key != _detectionKey)
            {
                _detectionKey = key;
                _pendingAuto = null;
                _watcher?.Reset();
                Controller.Refresh();
            }
            OnControllerChanged();
        }

        private void RegisterHotkeys()
        {
            if (_hotkeys == null) return;
            _hotkeys.Clear();
            if (!Settings.HotkeysEnabled) return;
            _hotkeys.Register(Settings.DesktopHotkey, () => SwitchToDesktop("hotkey"));
            foreach (var m in Settings.TvModes.Where(m => !string.IsNullOrWhiteSpace(m.Hotkey)))
            {
                var mode = m;
                _hotkeys.Register(m.Hotkey, () => SwitchToTv(mode, "hotkey"));
            }
        }

        // ---------- actions used by UI / tray ----------
        public void SwitchToDesktop(string reason) => _ = Controller.SwitchToDesktopAsync(reason, returnTvHome: true);
        public void SwitchToTv(TvMode mode, string reason) => _ = Controller.SwitchToTvAsync(mode, reason, wakeTv: true);

        /// <summary>Runs a command received from the command line (see <see cref="RemoteCommand"/>).</summary>
        private void Execute(RemoteCommand command)
        {
            if (IsExiting) return;
            switch (command.Kind)
            {
                case CommandKind.Show: ShowMainWindow(); break;
                case CommandKind.Exit: ExitApp(); break;
                case CommandKind.Desktop: SwitchToDesktop("command line"); break;
                case CommandKind.Tv: SwitchToNamedTvMode(command.Argument); break;
                case CommandKind.Toggle:
                    Controller.Refresh();
                    if (Controller.State is OutputState.Tv or OutputState.Mixed) SwitchToDesktop("command line");
                    else SwitchToNamedTvMode("");
                    break;
            }
        }

        private void SwitchToNamedTvMode(string name)
        {
            var mode = RemoteCommand.FindMode(Settings, name);
            if (mode != null) { SwitchToTv(mode, "command line"); return; }
            Logger.Warn($"Unknown TV mode \"{name}\". Available: {string.Join(", ", Settings.TvModes.Select(m => m.Name))}.");
            _tray?.ShowNotification("Unknown TV mode", name, true);
        }

        public void ShowMainWindow()
        {
            if (IsExiting) return;
            if (_window == null)
            {
                _window = new MainWindow(ViewModel);
                _window.Closed += (_, _) => { _window = null; if (!IsExiting) TrimMemory(); };
            }
            Controller.Refresh();
            _window.ShowAndActivate();
        }

        /// <summary>Reclaims memory of the closed window while the app idles in the tray.</summary>
        private void TrimMemory()
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (IsExiting) return;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect();
                NativeMethods.EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        public void ExitApp()
        {
            if (IsExiting) return;
            IsExiting = true;
            Logger.Info("AutoTVSwitch exited.");
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _watcher?.Dispose();
            try { Remote.Shutdown(force: true); } catch { }
            _hotkeys?.Dispose();
            _tray?.Dispose();
            _window?.Close();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            if (!IsExiting)
            {
                IsExiting = true;
                _watcher?.Dispose();
                if (Remote != null) { try { Remote.Shutdown(force: true); } catch { } }
                _hotkeys?.Dispose();
            }
            _tray?.Dispose();
            _commandCts.Cancel();
            try { _mutex?.ReleaseMutex(); } catch { }
            try { _mutex?.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
