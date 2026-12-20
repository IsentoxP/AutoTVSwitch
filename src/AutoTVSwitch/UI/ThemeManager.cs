using System.Windows;
using System.Windows.Media;
using AutoTVSwitch.Core;

namespace AutoTVSwitch.UI
{
    /// <summary>
    /// Applies calm clearTV-inspired muted glass tints (Smoked Crystal default, plus Slate, Petrol, Warm Stone)
    /// dynamically to Application resources without breaking the monochrome frosted glass aesthetic.
    /// </summary>
    public static class ThemeManager
    {
        public static void Apply(AccentTint tint)
        {
            var app = Application.Current;
            if (app == null) return;
            var res = app.Resources;

            switch (tint)
            {
                case AccentTint.Slate:
                    res["WindowBackdropBg"] = MakeLinear("#0A0C10", "#11151C", "#0B0D12");
                    res["OrbTopLeft"] = MakeRadial("#2AD2E0F2", "#129EB2CC", "#000A0C10");
                    res["OrbTopRight"] = MakeRadial("#1EC8D4E4", "#0C96A5BA", "#000A0C10");
                    res["OrbBottomLeft"] = MakeRadial("#1EB0C0D8", "#0A7C8FA8", "#000A0C10");
                    res["OrbBottomRight"] = MakeRadial("#1ADCE4F0", "#0A9BA8BC", "#000A0C10");
                    res["HeroGradient"] = MakeLinear3("#2AE2ECFA", "#10DCE6F5", "#1AC4D4EA");
                    res["TileActiveBg"] = MakeLinear3("#32DCE8F8", "#16CFDDF0", "#24BFD0E8");
                    res["NavActiveBg"] = MakeLinear2("#2ADCE8F8", "#14C4D4EA");
                    res["GlassBorderActive"] = MakeLinear3("#DCE2ECFA", "#58C8D8EE", "#8ED4E2F5");
                    break;

                case AccentTint.Petrol:
                    res["WindowBackdropBg"] = MakeLinear("#090C0E", "#0F1619", "#0A0E10");
                    res["OrbTopLeft"] = MakeRadial("#28B8DDE0", "#1279A8AE", "#00090C0E");
                    res["OrbTopRight"] = MakeRadial("#1DC8DCD9", "#0C84A8A6", "#00090C0E");
                    res["OrbBottomLeft"] = MakeRadial("#1E9AC6CA", "#0A608F94", "#00090C0E");
                    res["OrbBottomRight"] = MakeRadial("#1AD6E8EA", "#0A86ACB0", "#00090C0E");
                    res["HeroGradient"] = MakeLinear3("#28D4ECED", "#10CBE6E8", "#1AB4D6D9");
                    res["TileActiveBg"] = MakeLinear3("#30CEEAEC", "#16BFE0E3", "#24AED4D8");
                    res["NavActiveBg"] = MakeLinear2("#28CEEAEC", "#14AED4D8");
                    res["GlassBorderActive"] = MakeLinear3("#DCD6EFF0", "#58A6CFD3", "#8EC4E4E6");
                    break;

                case AccentTint.WarmStone:
                    res["WindowBackdropBg"] = MakeLinear("#0D0C0A", "#161411", "#0E0D0B");
                    res["OrbTopLeft"] = MakeRadial("#2AF4EDE2", "#12C8BFB0", "#000D0C0A");
                    res["OrbTopRight"] = MakeRadial("#20EAE0D0", "#0CBFB4A2", "#000D0C0A");
                    res["OrbBottomLeft"] = MakeRadial("#1ED4C8B6", "#0AA29684", "#000D0C0A");
                    res["OrbBottomRight"] = MakeRadial("#1AF0E8DC", "#0ABEB4A4", "#000D0C0A");
                    res["HeroGradient"] = MakeLinear3("#28F6EFE4", "#10EBE3D6", "#1ADED4C4");
                    res["TileActiveBg"] = MakeLinear3("#30F4ECE0", "#16E8DFD0", "#24DBD0BE");
                    res["NavActiveBg"] = MakeLinear2("#28F4ECE0", "#14DBD0BE");
                    res["GlassBorderActive"] = MakeLinear3("#DCF6EFE4", "#58D8CEBE", "#8EEAE0D0");
                    break;

                default: // SmokedCrystal
                    res["WindowBackdropBg"] = MakeLinear("#0A0B0E", "#111317", "#0C0D10");
                    res["OrbTopLeft"] = MakeRadial("#2CFFFFFF", "#12D4D8E0", "#000B0C0F");
                    res["OrbTopRight"] = MakeRadial("#1EECEAE4", "#0CC8C5BE", "#000B0C0F");
                    res["OrbBottomLeft"] = MakeRadial("#1CCCD2DC", "#0A9AA2B0", "#000B0C0F");
                    res["OrbBottomRight"] = MakeRadial("#1AFFFFFF", "#0AB8BDC8", "#000B0C0F");
                    res["HeroGradient"] = MakeLinear3("#28FFFFFF", "#10FFFFFF", "#1AFFFFFF");
                    res["TileActiveBg"] = MakeLinear3("#30FFFFFF", "#16FFFFFF", "#24FFFFFF");
                    res["NavActiveBg"] = MakeLinear2("#2AFFFFFF", "#14FFFFFF");
                    res["GlassBorderActive"] = MakeLinear3("#DCFFFFFF", "#58FFFFFF", "#8EFFFFFF");
                    break;
            }
        }

        /// <summary>Returns a subtle DWM window border color in COLORREF (0x00BBGGRR) format.</summary>
        public static int GetDwmBorderColor(AccentTint tint) => tint switch
        {
            AccentTint.Slate => 0x00332B24,
            AccentTint.Petrol => 0x00302E22,
            AccentTint.WarmStone => 0x0024282E,
            _ => 0x00282624
        };

        private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static LinearGradientBrush MakeLinear(string c0, string c1, string c2)
        {
            var b = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Parse(c0), 0),
                    new(Parse(c1), 0.5),
                    new(Parse(c2), 1)
                },
                new Point(0, 0), new Point(1, 1));
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush MakeLinear3(string c0, string c1, string c2)
        {
            var b = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Parse(c0), 0),
                    new(Parse(c1), 0.48),
                    new(Parse(c2), 1)
                },
                new Point(0, 0), new Point(1, 1));
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush MakeLinear2(string c0, string c1)
        {
            var b = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Parse(c0), 0),
                    new(Parse(c1), 1)
                },
                new Point(0, 0), new Point(1, 1));
            b.Freeze();
            return b;
        }

        private static RadialGradientBrush MakeRadial(string c0, string c1, string c2)
        {
            var b = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new(Parse(c0), 0),
                    new(Parse(c1), 0.5),
                    new(Parse(c2), 1)
                })
            {
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            b.Freeze();
            return b;
        }
    }
}
