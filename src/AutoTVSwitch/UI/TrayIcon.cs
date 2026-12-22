using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using AutoTVSwitch.Core;
using AutoTVSwitch.Native;

namespace AutoTVSwitch.UI
{
    /// <summary>System tray icon with a dark-themed context menu.</summary>
    public sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu;
        private readonly App _app;
        private readonly Font _menuFont;
        private readonly Font _headerFont;
        private readonly Font _boldFont;
        private Icon? _desktopIcon, _tvIcon;
        private bool _disposed;

        public TrayIcon(App app)
        {
            _app = app;
            _desktopIcon = CreateIcon(false);
            _tvIcon = CreateIcon(true);
            _menuFont = new Font("Segoe UI", 9.5f);
            _headerFont = new Font("Segoe UI Semibold", 9f);
            _boldFont = new Font("Segoe UI Semibold", 9.5f);
            _menu = new ContextMenuStrip
            {
                Renderer = new DarkRenderer(),
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Font = _menuFont,
                Padding = new Padding(4)
            };
            _icon = new NotifyIcon
            {
                Icon = _desktopIcon,
                Text = "AutoTVSwitch",
                Visible = true,
                ContextMenuStrip = _menu
            };
            _menu.Opening += (_, _) => BuildMenu();
            _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _app.ShowMainWindow(); };
            BuildMenu();
        }

        public void UpdateState(OutputState state, string tooltip)
        {
            if (_disposed) return;
            _icon.Icon = state is OutputState.Tv or OutputState.Mixed ? _tvIcon : _desktopIcon;
            _icon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        }

        public void ShowNotification(string title, string text, bool error)
        {
            if (_disposed) return;
            _icon.ShowBalloonTip(3000, title, text, error ? ToolTipIcon.Warning : ToolTipIcon.None);
        }

        private static string EscapeMnemonic(string s) => s.Replace("&", "&&");

        private void ClearMenuItems()
        {
            while (_menu.Items.Count > 0)
            {
                var item = _menu.Items[0];
                _menu.Items.RemoveAt(0);
                item.Dispose();
            }
        }

        private void BuildMenu()
        {
            if (_disposed) return;
            ClearMenuItems();
            var m = _menu;
            var s = _app.Settings;
            var c = _app.Controller;

            var header = new ToolStripLabel("AutoTVSwitch") { ForeColor = Color.FromArgb(140, 150, 170), Font = _headerFont, Margin = new Padding(0, 2, 0, 2) };
            m.Items.Add(header);

            var desktop = new ToolStripMenuItem("Desktop (Monitors)")
            {
                Checked = c.State == OutputState.Desktop,
                Enabled = !c.Busy,
                ShortcutKeyDisplayString = s.HotkeysEnabled ? s.DesktopHotkey : null
            };
            desktop.Click += (_, _) => _app.SwitchToDesktop("tray");
            m.Items.Add(desktop);
            m.Items.Add(new ToolStripSeparator());

            foreach (var mode in s.TvModes)
            {
                var label = EscapeMnemonic($"{mode.Name}  ·  {mode.ResolutionLabel} {mode.RefreshRate} Hz");
                var item = new ToolStripMenuItem(label)
                {
                    Checked = c.State is OutputState.Tv or OutputState.Mixed && c.ActiveTvModeId == mode.Id,
                    Enabled = !c.Busy,
                    ShortcutKeyDisplayString = s.HotkeysEnabled && !string.IsNullOrEmpty(mode.Hotkey) ? mode.Hotkey : null
                };
                var captured = mode;
                item.Click += (_, _) => _app.SwitchToTv(captured, "tray");
                m.Items.Add(item);
            }
            m.Items.Add(new ToolStripSeparator());

            var audioMenu = new ToolStripMenuItem("Audio Output");
            if (audioMenu.DropDown is ToolStripDropDownMenu audioDropDown)
            {
                audioDropDown.ShowImageMargin = false;
                audioDropDown.ShowCheckMargin = true;
                audioDropDown.Font = _menuFont;
                audioDropDown.Padding = new Padding(4);
            }
            // Placeholder ensures Windows renders the submenu arrow before DropDownOpening enumerates Core Audio.
            audioMenu.DropDownItems.Add(new ToolStripMenuItem("Loading...") { Enabled = false, ForeColor = Color.FromArgb(140, 150, 170) });
            audioMenu.DropDownOpening += (_, _) => PopulateAudioSubmenu(audioMenu);
            m.Items.Add(audioMenu);
            m.Items.Add(new ToolStripSeparator());

            if (s.UseAdb)
            {
                var auto = new ToolStripMenuItem("Auto-switch on HDMI change") { Checked = s.AutoSwitch };
                auto.Click += (_, _) => _app.ViewModel.AutoSwitch = !s.AutoSwitch;
                m.Items.Add(auto);
            }
            var mon = new ToolStripMenuItem("Disable monitors in TV mode") { Checked = s.DisableMonitorsInTvMode };
            mon.Click += (_, _) => _app.ViewModel.DisableMonitorsInTvMode = !s.DisableMonitorsInTvMode;
            m.Items.Add(mon);
            var start = new ToolStripMenuItem("Start with Windows") { Checked = s.StartWithWindows };
            start.Click += (_, _) => _app.ViewModel.StartWithWindows = !s.StartWithWindows;
            m.Items.Add(start);
            m.Items.Add(new ToolStripSeparator());

            var open = new ToolStripMenuItem("Open...") { Font = _boldFont };
            open.Click += (_, _) => _app.ShowMainWindow();
            m.Items.Add(open);
            var exit = new ToolStripMenuItem("Exit");
            exit.Click += (_, _) => _app.ExitApp();
            m.Items.Add(exit);

            foreach (ToolStripItem i in m.Items) { i.ForeColor = i == header ? i.ForeColor : Color.FromArgb(235, 238, 245); i.Padding = new Padding(2, 4, 2, 4); }
        }

        private void PopulateAudioSubmenu(ToolStripMenuItem audioMenu)
        {
            while (audioMenu.DropDownItems.Count > 0)
            {
                var old = audioMenu.DropDownItems[0];
                audioMenu.DropDownItems.RemoveAt(0);
                old.Dispose();
            }

            var devices = AudioManager.GetPlaybackDevices(includeUnplugged: false);
            if (devices.Count == 0)
            {
                audioMenu.DropDownItems.Add(new ToolStripMenuItem("No active playback devices")
                {
                    Enabled = false,
                    ForeColor = Color.FromArgb(140, 150, 170),
                    Padding = new Padding(2, 4, 2, 4)
                });
                return;
            }

            foreach (var dev in devices)
            {
                var captured = dev;
                var item = new ToolStripMenuItem(EscapeMnemonic(dev.Name))
                {
                    Checked = dev.IsDefault,
                    ForeColor = Color.FromArgb(235, 238, 245),
                    Padding = new Padding(2, 4, 2, 4)
                };
                item.Click += (_, _) => Task.Run(() =>
                {
                    _app.Controller.ReleaseAudio();
                    var (ok, changed, msg) = AudioManager.SetDefaultPlaybackDevice(captured.Id, retryMs: 0);
                    if (ok && changed) Logger.Info(msg);
                    else if (!ok) Logger.Warn("Quick audio switch failed: " + msg);
                });
                audioMenu.DropDownItems.Add(item);
            }
        }

        private static Icon CreateIcon(bool tv)
        {
            const int s = 32;
            using var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var bg = RoundRect(1, 1, s - 3, s - 3, 7);
                using Brush fill = tv
                    ? new LinearGradientBrush(new Point(0, 0), new Point(s, s), Color.FromArgb(245, 247, 250), Color.FromArgb(204, 210, 220))
                    : new LinearGradientBrush(new Point(0, 0), new Point(s, s), Color.FromArgb(52, 56, 64), Color.FromArgb(22, 24, 29));
                g.FillPath(fill, bg);
                using var rim = new Pen(tv ? Color.FromArgb(255, 255, 255) : Color.FromArgb(130, 255, 255, 255), 1.1f);
                g.DrawPath(rim, bg);
                using var pen = new Pen(tv ? Color.FromArgb(18, 20, 24) : Color.FromArgb(246, 248, 250), 2.3f)
                {
                    LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round
                };
                using var screen = RoundRect(6.5f, 8f, 19f, 13f, 2.3f);
                g.DrawPath(pen, screen);
                g.DrawLine(pen, 11.5f, 24.5f, 20.5f, 24.5f);
                g.DrawLine(pen, 16f, 21f, 16f, 24.5f);
            }
            var h = bmp.GetHicon();
            try
            {
                using var tmp = Icon.FromHandle(h);
                return (Icon)tmp.Clone();
            }
            finally
            {
                NativeMethods.DestroyIcon(h);
            }
        }

        private static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _icon.Visible = false;
            ClearMenuItems();
            _icon.ContextMenuStrip = null;
            _menu.Dispose();
            _icon.Dispose();
            _desktopIcon?.Dispose();
            _tvIcon?.Dispose();
            _menuFont.Dispose();
            _headerFont.Dispose();
            _boldFont.Dispose();
        }

        private sealed class DarkRenderer : ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle;
                using var pen = new Pen(Color.FromArgb(242, 244, 248), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
                e.Graphics.DrawLines(pen, new[] { new PointF(cx - 5, cy), new PointF(cx - 1.5f, cy + 3.5f), new PointF(cx + 5, cy - 4) });
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Color.FromArgb(182, 188, 200);
                base.OnRenderArrow(e);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e.Item is ToolStripMenuItem && e.TextFormat.HasFlag(TextFormatFlags.Right))
                    e.TextColor = Color.FromArgb(120, 128, 145); // shortcut text
                base.OnRenderItemText(e);
            }
        }

        private sealed class DarkColors : ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(20, 21, 25);
            private static readonly Color Hover = Color.FromArgb(38, 40, 46);
            private static readonly Color Line = Color.FromArgb(50, 52, 60);
            public override Color ToolStripDropDownBackground => Bg;
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color MenuItemPressedGradientBegin => Hover;
            public override Color MenuItemPressedGradientEnd => Hover;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => Bg;
            public override Color CheckBackground => Bg;
            public override Color CheckSelectedBackground => Hover;
            public override Color CheckPressedBackground => Hover;
        }
    }
}
