// Renders the real app window with sample data to PNG files for the README and banner.
// Never touches displays, audio, the TV, or the settings of an installed copy.
// Usage: dotnet run --project tools/Screenshots -- <output folder>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoTVSwitch.Core;
using AutoTVSwitch.Display;
using AutoTVSwitch.UI;

internal static class Program
{
    private const double Scale = 2;

    [STAThread]
    private static void Main(string[] args)
    {
        var output = Path.GetFullPath(args.Length > 0 ? args[0] : "screenshots");
        Directory.CreateDirectory(output);
        var temp = Directory.CreateTempSubdirectory("AutoTVSwitch_Screenshots_").FullName;
        typeof(AppSettings).GetProperty(nameof(AppSettings.Folder))!.GetSetMethod(true)!.Invoke(null, new object[] { temp });

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AutoTVSwitch;component/Themes/Theme.xaml")
        });

        var settings = SampleSettings();
        ThemeManager.Apply(settings.AccentTint);
        var controller = new SwitchController(() => settings, new TvRemote(() => settings));
        var vm = new MainViewModel(settings, controller) { TvStatus = "TV in standby" };

        Show(controller, OutputState.Desktop, null, Desktop());
        vm.RebuildTiles();
        Capture(vm, "NavOverview", 1100, 800, Path.Combine(output, "overview.png"));
        Capture(vm, "NavModes", 1100, 800, Path.Combine(output, "modes.png"));

        Show(controller, OutputState.Tv, "high-hz", Tv());
        vm.TvConnected = true;
        vm.TvStatus = "TV on · HDMI 1 active";
        vm.RebuildTiles();
        Capture(vm, "NavOverview", 1100, 800, Path.Combine(output, "overview-tv.png"));

        Directory.Delete(temp, true);
        Console.WriteLine("Saved to " + output);
    }

    private static AppSettings SampleSettings()
    {
        var s = AppSettings.CreateDefault();
        s.UseAdb = true;
        s.TvId = "TV00001";
        s.TvName = "Living Room TV";
        s.DesktopMonitors = new List<MonitorSetting>
        {
            new() { Id = "MON0001", Name = "Primary Monitor", Width = 2560, Height = 1440, RefreshRate = 165, Primary = true },
            new() { Id = "MON0002", Name = "Side Monitor", Width = 2560, Height = 1440, RefreshRate = 144, X = -2560 }
        };
        s.TvModes[1].Hdr = HdrMode.On;
        s.TvModes[3].Hdr = HdrMode.On;
        s.TvModes[3].LaunchApp = "steam://open/bigpicture";
        return s;
    }

    private static DisplayInfo[] Desktop() => new[]
    {
        new DisplayInfo { Id = "MON0001", FriendlyName = "Primary Monitor", Connected = true, Active = true, GdiName = @"\\.\DISPLAY1", Width = 2560, Height = 1440, RefreshRate = 165 },
        new DisplayInfo { Id = "MON0002", FriendlyName = "Side Monitor", Connected = true, Active = true, GdiName = @"\\.\DISPLAY2", Width = 2560, Height = 1440, RefreshRate = 144, X = -2560 },
        new DisplayInfo { Id = "TV00001", FriendlyName = "Living Room TV", Connected = true }
    };

    private static DisplayInfo[] Tv() => new[]
    {
        new DisplayInfo { Id = "TV00001", FriendlyName = "Living Room TV", Connected = true, Active = true, GdiName = @"\\.\DISPLAY3", Width = 1920, Height = 1080, RefreshRate = 120 },
        new DisplayInfo { Id = "MON0001", FriendlyName = "Primary Monitor", Connected = true },
        new DisplayInfo { Id = "MON0002", FriendlyName = "Side Monitor", Connected = true }
    };

    private static void Show(SwitchController controller, OutputState state, string? modeId, DisplayInfo[] displays)
    {
        void Set(string name, object? value) =>
            typeof(SwitchController).GetProperty(name)!.GetSetMethod(true)!.Invoke(controller, new[] { value });
        Set(nameof(SwitchController.State), state);
        Set(nameof(SwitchController.ActiveTvModeId), modeId);
        Set(nameof(SwitchController.Displays), displays);
    }

    private static void Capture(MainViewModel vm, string page, double width, double height, string file)
    {
        var window = new MainWindow(vm)
        {
            Width = width, Height = height, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000
        };
        window.Show();
        // Switch pages directly: the navigation handler would query the real displays and audio devices.
        foreach (var name in new[] { "Overview", "Modes", "Settings", "Log" })
        {
            ((UIElement)window.FindName("Page" + name)).Visibility = page == "Nav" + name ? Visibility.Visible : Visibility.Collapsed;
            var nav = (RadioButton)window.FindName("Nav" + name);
            nav.Checked -= Handler(window);
            nav.IsChecked = page == "Nav" + name;
        }
        var root = (FrameworkElement)window.FindName("RootGrid");
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        // Rounded corners like the real window on Windows 11.
        var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var rounded = new DrawingVisual();
        using (var dc = rounded.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(area, 10, 10));
            dc.DrawRectangle(window.Background, null, area);
            dc.DrawRectangle(new VisualBrush(root) { Viewbox = area, ViewboxUnits = BrushMappingMode.Absolute }, null, area);
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1), Rect.Inflate(area, -0.5, -0.5), 9.5, 9.5);
        }
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * Scale), (int)(root.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(rounded);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(file)) encoder.Save(stream);
        window.Close();
    }

    private static RoutedEventHandler Handler(MainWindow window) =>
        (RoutedEventHandler)Delegate.CreateDelegate(typeof(RoutedEventHandler), window,
            typeof(MainWindow).GetMethod("Nav_Checked", BindingFlags.Instance | BindingFlags.NonPublic)!);
}
