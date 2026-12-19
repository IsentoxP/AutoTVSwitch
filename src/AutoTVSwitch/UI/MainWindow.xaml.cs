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
            SourceInitialized += (_, _) => ApplyDarkTitleBar();
            // Window is closed (not merely hidden) to free WPF memory while idling in the tray.
            Closed += (_, _) =>
            {
                vm.LayoutUpdated -= DrawLayout;
                DataContext = null;
            };
        }

        private void ApplyDarkTitleBar()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int on = 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));          // DWMWA_USE_IMMERSIVE_DARK_MODE
            int caption = 0x00110D0B;                                                    // COLORREF (BGR) of #0B0D11
            NativeMethods.DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));     // DWMWA_CAPTION_COLOR
            int round = 2;
            NativeMethods.DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));       // DWMWA_WINDOW_CORNER_PREFERENCE
        }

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
            if (NavSettings.IsChecked == true) _vm.Controller.Refresh();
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
            double pad = 24;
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
            bool isTv(DisplayInfo d) => d.Id.Equals(_vm.Settings.TvId, StringComparison.OrdinalIgnoreCase);

            foreach (var d in active)
            {
                double gap = 4;
                var rect = new Border
                {
                    Width = Math.Max(1, d.Width * scale - gap),
                    Height = Math.Max(1, d.Height * scale - gap),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(d.Primary ? 2 : 1),
                    BorderBrush = d.Primary ? (Brush)FindResource("Accent") : new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x52)),
                    Background = new LinearGradientBrush(Color.FromRgb(0x1D, 0x24, 0x38), Color.FromRgb(0x18, 0x1B, 0x26), 45),
                };
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                sp.Children.Add(new TextBlock
                {
                    Text = isTv(d) ? "\uE7F4" : "\uE7F8",
                    FontFamily = (FontFamily)FindResource("Icons"), FontSize = 18,
                    Foreground = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Center
                });
                sp.Children.Add(new TextBlock
                {
                    Text = isTv(d) ? _vm.Settings.TvName : (string.IsNullOrWhiteSpace(d.FriendlyName) ? d.Id : d.FriendlyName),
                    FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text"),
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
                });
                sp.Children.Add(new TextBlock
                {
                    Text = $"{d.Width}×{d.Height} · {d.RefreshRate} Hz" + (d.Primary ? " · Primary" : ""),
                    FontSize = 11, Foreground = (Brush)FindResource("TextDim"), HorizontalAlignment = HorizontalAlignment.Center
                });
                rect.Child = sp;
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
                _vm.SupportedTvModes.Add("TV is not currently active");
                return;
            }
            foreach (var (w, h, hz) in modes.Where(m => m.w >= 1280))
                _vm.SupportedTvModes.Add($"{w}×{h} @ {hz} Hz");
        }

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
