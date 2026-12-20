using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using AutoTVSwitch.Core;
using AutoTVSwitch.Display;
using AutoTVSwitch.Native;

namespace AutoTVSwitch.UI
{
    public sealed class InverseBool : IValueConverter
    {
        public static readonly InverseBool Instance = new();
        public object Convert(object value, Type t, object p, CultureInfo c) => !(value is bool b && b);
        public object ConvertBack(object value, Type t, object p, CultureInfo c) => !(value is bool b && b);
    }

    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;
        private App App => (App)Application.Current;

        public MainWindow(MainViewModel vm)
        {
            InitializeComponent();
            _vm = vm;
            DataContext = vm;
            vm.LayoutUpdated += DrawLayout;
            SourceInitialized += (_, _) => ApplyWindowStyle();
            StateChanged += (_, _) => UpdateWindowChromeState();
            // Window is closed (not merely hidden) to free WPF memory while idling in the tray.
            Closed += (_, _) =>
            {
                vm.LayoutUpdated -= DrawLayout;
                DataContext = null;
            };
        }

        private void ApplyWindowStyle()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int on = 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));          // DWMWA_USE_IMMERSIVE_DARK_MODE
            int round = 2;
            NativeMethods.DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));       // DWMWA_WINDOW_CORNER_PREFERENCE
            int border = ThemeManager.GetDwmBorderColor(_vm.Settings.AccentTint);        // subtle smoked-glass border (BGR)
            NativeMethods.DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));      // DWMWA_BORDER_COLOR
        }

        public void RefreshWindowStyle()
        {
            ApplyWindowStyle();
            DrawLayout();
        }

        private void UpdateWindowChromeState()
        {
            if (RootGrid == null || MaxRestoreBtn == null) return;
            bool max = WindowState == WindowState.Maximized;
            RootGrid.Margin = max ? new Thickness(7) : new Thickness(0);
            MaxRestoreBtn.Content = max ? "\uE923" : "\uE922";
            MaxRestoreBtn.ToolTip = max ? "Restore" : "Maximize";
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void MaxRestore_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
        }

        public void ShowAndActivate()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true; Topmost = false;
            Focus();
        }

        // ---------- navigation ----------
        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PageOverview == null) return;
            PageOverview.Visibility = NavOverview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageModes.Visibility = NavModes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageLog.Visibility = NavLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (NavSettings.IsChecked == true)
            {
                _vm.Controller.Refresh();
                _vm.RefreshAudioDevices();
            }
        }

        private void GoSettings_Click(object sender, RoutedEventArgs e)
        {
            NavSettings.IsChecked = true;
        }

        // ---------- overview ----------
        private void Tile_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not ModeTileVm tile) return;
            if (tile.IsDesktop) App.SwitchToDesktop("manual");
            else App.SwitchToTv(tile.Mode!, "manual");
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => _vm.Controller.Refresh();

        private void LayoutCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawLayout();

        internal void DrawLayout()
        {
            if (LayoutCanvas == null) return;
            LayoutCanvas.Children.Clear();
            var active = _vm.Displays.Where(d => d.Active && d.Width > 0 && d.Height > 0).ToList();
            double cw = LayoutCanvas.ActualWidth, ch = LayoutCanvas.ActualHeight;
            double pad = 26;
            if (active.Count == 0 || cw <= 2 * pad + 10 || ch <= 2 * pad + 10)
            {
                if (active.Count == 0)
                {
                    var t = new TextBlock { Text = "No active displays detected", Foreground = (Brush)FindResource("TextFaint") };
                    Canvas.SetLeft(t, 20); Canvas.SetTop(t, 20);
                    LayoutCanvas.Children.Add(t);
                }
                return;
            }
            int minX = active.Min(d => d.X), minY = active.Min(d => d.Y);
            int maxX = active.Max(d => d.X + d.Width), maxY = active.Max(d => d.Y + d.Height);
            int spanX = maxX - minX, spanY = maxY - minY;
            if (spanX <= 0 || spanY <= 0) return;
            double scale = Math.Min((cw - 2 * pad) / spanX, (ch - 2 * pad) / spanY);
            if (scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale)) return;
            double offX = (cw - spanX * scale) / 2, offY = (ch - spanY * scale) / 2;
            bool isTv(DisplayInfo d) => DisplayManager.MatchesId(d, _vm.Settings.TvId);

            foreach (var d in active)
            {
                double gap = 6;
                var glassBg = d.Primary
                    ? new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF), 0),
                            new(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF), 0.55),
                            new(Color.FromArgb(0x24, 0xE6, 0xEA, 0xF0), 1)
                        },
                        new Point(0, 0), new Point(1, 1))
                    : new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), 0),
                            new(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF), 0.55),
                            new(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 1)
                        },
                        new Point(0, 0), new Point(1, 1));

                var rect = new Border
                {
                    Width = Math.Max(1, d.Width * scale - gap),
                    Height = Math.Max(1, d.Height * scale - gap),
                    CornerRadius = new CornerRadius(14),
                    BorderThickness = new Thickness(d.Primary ? 1.4 : 1),
                    BorderBrush = d.Primary ? (Brush)FindResource("GlassBorderActive") : (Brush)FindResource("GlassBorder"),
                    Background = glassBg,
                    ClipToBounds = true
                };
                if (d.Primary)
                {
                    rect.Effect = new DropShadowEffect
                    {
                        Color = Colors.White,
                        BlurRadius = 18,
                        ShadowDepth = 0,
                        Opacity = 0.12
                    };
                }

                var inner = new Grid();
                // Top specular glass sheen
                inner.Children.Add(new Border
                {
                    VerticalAlignment = VerticalAlignment.Top,
                    Height = 1,
                    Margin = new Thickness(12, 0, 12, 0),
                    Background = (Brush)FindResource("GlassTopHighlight")
                });

                var sp = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(8)
                };
                sp.Children.Add(new TextBlock
                {
                    Text = isTv(d) ? "\uE7F4" : "\uE7F8",
                    FontFamily = (FontFamily)FindResource("Icons"), FontSize = 18,
                    Foreground = d.Primary ? (Brush)FindResource("Text") : new SolidColorBrush(Color.FromRgb(0xB8, 0xBC, 0xC6)),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                sp.Children.Add(new TextBlock
                {
                    Text = isTv(d) ? _vm.Settings.TvName : (string.IsNullOrWhiteSpace(d.FriendlyName) ? d.Id : d.FriendlyName),
                    FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text"),
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
                });
                sp.Children.Add(new TextBlock
                {
                    Text = $"{d.Width}×{d.Height} · {d.RefreshRate} Hz" + (d.Primary ? " · Primary" : ""),
                    FontSize = 11, Foreground = (Brush)FindResource("TextDim"), HorizontalAlignment = HorizontalAlignment.Center
                });
                inner.Children.Add(sp);
                rect.Child = inner;

                Canvas.SetLeft(rect, offX + (d.X - minX) * scale + gap / 2);
                Canvas.SetTop(rect, offY + (d.Y - minY) * scale + gap / 2);
                LayoutCanvas.Children.Add(rect);
            }
        }

        // ---------- modes ----------
        private void AddMode_Click(object sender, RoutedEventArgs e) => _vm.AddMode();

        private void RemoveMode_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not ModeEditVm vm) return;
            if (_vm.Modes.Count <= 1) return;
            if (MessageBox.Show(this, $"Delete mode \"{vm.Name}\"?", "AutoTVSwitch", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                _vm.RemoveMode(vm);
        }

        private void ModeUp_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ModeEditVm vm) _vm.MoveMode(vm, -1);
        }

        private void ModeDown_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ModeEditVm vm) _vm.MoveMode(vm, 1);
        }

        private void TestMode_Click(object sender, RoutedEventArgs e)
        {
            Keyboard.ClearFocus(); // commit pending edits
            if ((sender as FrameworkElement)?.DataContext is ModeEditVm vm) App.SwitchToTv(vm.Model, "test");
        }

        private void ReadTvModes_Click(object sender, RoutedEventArgs e)
        {
            _vm.SupportedTvModes.Clear();
            var modes = DisplayManager.GetSupportedModes(_vm.Settings.TvId);
            if (modes.Count == 0)
            {
                _vm.SupportedTvModes.Add(new SupportedModeItem { Label = "TV is not currently active" });
                return;
            }
            foreach (var (w, h, hz) in modes.Where(m => m.w >= 1280))
                _vm.SupportedTvModes.Add(new SupportedModeItem { Width = w, Height = h, RefreshRate = hz, Label = $"{w}×{h} @ {hz} Hz" });
        }

        private void AddSupportedMode_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is SupportedModeItem item && item.IsSelectable)
                _vm.AddModeFromPreset(item.Width, item.Height, item.RefreshRate);
        }

        private void BrowseLaunchApp_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not ModeEditVm vm) return;
            var dlg = new OpenFileDialog
            {
                Title = "Select application to launch",
                Filter = "Applications (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) == true)
                vm.LaunchApp = dlg.FileName;
        }

        private void BrowseDesktopReturn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select application or script to run on desktop return",
                Filter = "Applications & Scripts (*.exe;*.lnk;*.bat;*.cmd;*.ps1)|*.exe;*.lnk;*.bat;*.cmd;*.ps1|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) == true)
                _vm.DesktopReturnApp = dlg.FileName;
        }

        private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.IsCheckingUpdates) return;
            _vm.IsCheckingUpdates = true;
            _vm.UpdateStatusText = "Checking GitHub Releases...";
            try
            {
                var result = await UpdateChecker.CheckAsync();
                _vm.UpdateStatusText = result.Message;
                _vm.UpdateReleaseUrl = result.Status == UpdateStatus.UpdateAvailable ? result.ReleaseUrl : "";
            }
            finally
            {
                _vm.IsCheckingUpdates = false;
            }
        }

        private void OpenRelease_Click(object sender, RoutedEventArgs e)
        {
            var url = _vm.UpdateReleaseUrl;
            if (!UpdateChecker.IsSafeReleaseUrl(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Logger.Warn("Could not open release page: " + ex.Message); }
        }

        private void RefreshAudio_Click(object sender, RoutedEventArgs e) => _vm.RefreshAudioDevices();

        private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox tb) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Delete or Key.Back or Key.Escape)
            {
                SetHotkey(tb, "");
                return;
            }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin or Key.Tab) return;
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.None || mods == ModifierKeys.Shift) return; // require Ctrl, Alt, or Win
            SetHotkey(tb, HotkeyManager.Format(mods, key));
        }

        private static void SetHotkey(TextBox tb, string value)
        {
            tb.Text = value;
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        private void Numeric_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(char.IsDigit);
        }

        private void Numeric_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text) ||
                e.DataObject.GetData(DataFormats.Text) is not string text ||
                string.IsNullOrEmpty(text) || !text.Trim().All(char.IsDigit))
            {
                e.CancelCommand();
            }
        }

        // ---------- settings ----------
        private void CaptureDesktop_Click(object sender, RoutedEventArgs e)
        {
            int n = _vm.Controller.CaptureDesktopArrangement();
            if (n == 0)
            {
                MessageBox.Show(this, "No active desktop monitors found (excluding the selected TV).", "AutoTVSwitch", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _vm.ReloadDesktopMonitors();
            _vm.RebuildTiles();
        }

        private void BrowseAdb_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select adb.exe",
                Filter = "ADB Executable (adb.exe)|adb.exe|Executable files (*.exe)|*.exe",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) == true)
                _vm.AdbPath = dlg.FileName;
        }

        private async void DetectInputId_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.IsTestingAdb) return;
            Keyboard.ClearFocus();
            _vm.IsTestingAdb = true;
            _vm.AdbTestResult = "Detecting active HDMI input via ADB...";
            try
            {
                var remote = App.Remote;
                var adb = remote.FindAdb();
                if (adb == null)
                {
                    _vm.AdbTestResult = "adb.exe not found. Install Android Platform-Tools or browse to adb.exe above.";
                    return;
                }
                var detected = await System.Threading.Tasks.Task.Run(remote.DetectActiveInputId);
                remote.ReleaseIfOnDemand();
                if (string.IsNullOrEmpty(detected))
                {
                    _vm.AdbTestResult = "✗ " + remote.LastError;
                }
                else
                {
                    _vm.TvHdmiInputId = detected;
                    _vm.AdbTestResult = $"✓ Detected active HDMI Input ID: {detected} (saved automatically).";
                }
            }
            catch (Exception ex)
            {
                _vm.AdbTestResult = "✗ Detection failed: " + ex.Message;
            }
            finally
            {
                _vm.IsTestingAdb = false;
            }
        }

        private async void TestAdb_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.IsTestingAdb) return;
            Keyboard.ClearFocus();
            _vm.IsTestingAdb = true;
            _vm.AdbTestResult = "Testing...";
            try
            {
                var remote = App.Remote;
                var adb = remote.FindAdb();
                if (adb == null)
                {
                    _vm.AdbTestResult = "adb.exe not found. Install Android Platform-Tools (e.g. via winget or to C:\\platform-tools).";
                    return;
                }
                var st = await System.Threading.Tasks.Task.Run(() => remote.Poll(true));
                remote.ReleaseIfOnDemand();
                if (st == null)
                {
                    _vm.AdbTestResult = $"✗ Could not connect to {_vm.TvAdbAddress}. {remote.LastError}";
                }
                else if (!st.Awake)
                {
                    _vm.AdbTestResult = $"✓ Connected ({adb}). TV is in standby.";
                }
                else if (st.OnHdmi)
                {
                    _vm.AdbTestResult = $"✓ Connected ({adb}). TV is on and HDMI {_vm.TvHdmiPort} is active.";
                }
                else
                {
                    var activeApp = string.IsNullOrWhiteSpace(st.Activity) ? "" : $" (active: {st.Activity})";
                    _vm.AdbTestResult = $"✓ Connected ({adb}). TV is on; HDMI {_vm.TvHdmiPort} is not selected{activeApp}.";
                }
            }
            catch (Exception ex)
            {
                _vm.AdbTestResult = "✗ Test failed: " + ex.Message;
            }
            finally
            {
                _vm.IsTestingAdb = false;
            }
        }

        private void CopyLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var text = Logger.FormatEntries();
                if (!string.IsNullOrEmpty(text)) Clipboard.SetText(text);
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not copy log to clipboard: " + ex.Message);
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppSettings.Folder}\"") { UseShellExecute = true }); }
            catch { }
        }
    }
}
