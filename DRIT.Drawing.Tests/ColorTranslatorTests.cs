using System;
using DRIT.Drawing.Colors;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Expected values were recorded from System.Drawing.Common 8.0 (<c>ColorTranslator</c>) on Windows.
    /// The RGB values of system colors are theme dependent in System.Drawing, so only identity is compared for them.
    /// </summary>
    [TestClass]
    public class ColorTranslatorTests
    {
        // input, ARGB (hex) or "EX", known color name or "-" (or the exception type name for "EX")
        private static readonly string[][] FromHtmlCases =
        {
            new[] { "", "00000000", "-" },
            new[] { "#FF0000", "FFFF0000", "-" },
            new[] { "#f00", "FFFF0000", "-" },
            new[] { "#abc", "FFAABBCC", "-" },
            new[] { "#AABBCCDD", "AABBCCDD", "-" },
            new[] { "#12345", "00012345", "-" },
            new[] { "red", "FFFF0000", "Red" },
            new[] { "RED", "FFFF0000", "Red" },
            new[] { "LightGrey", "FFD3D3D3", "LightGray" },
            new[] { "lightgrey", "FFD3D3D3", "LightGray" },
            new[] { "LightGray", "FFD3D3D3", "LightGray" },
            new[] { "window", "FFFFFFFF", "Window" },
            new[] { "ButtonFace", "FFF0F0F0", "Control" },
            new[] { "activeborder", "FFB4B4B4", "ActiveBorder" },
            new[] { "infobackground", "FFFFFFE1", "Info" },
            new[] { "threedface", "FFF0F0F0", "Control" },
            new[] { "background", "FF000000", "Desktop" },
            new[] { "captiontext", "FF000000", "ActiveCaptionText" },
            new[] { "0xFF0000", "FFFF0000", "Red" },
            new[] { "0xff336699", "FF336699", "-" },
            new[] { "255, 0, 0", "FFFF0000", "Red" },
            new[] { "255,128,0,64", "FF800040", "-" },
            new[] { "16711680", "00FF0000", "-" },
            new[] { "#GGGGGG", "EX", "FormatException" },
            new[] { "notacolor", "EX", "ArgumentException" },
            new[] { "transparent", "00FFFFFF", "Transparent" },
            new[] { "  red ", "FFFF0000", "Red" },
            new[] { "#ff0000 ", "FFFF0000", "Red" },
            new[] { "rgb(1,2,3)", "EX", "ArgumentException" },
            new[] { "Menu", "FFF0F0F0", "Menu" },
            new[] { "menutext", "FF000000", "MenuText" },
            new[] { "highlight", "FF0078D7", "Highlight" },
            new[] { "highlighttext", "FFFFFFFF", "HighlightText" },
            new[] { "buttonshadow", "FFA0A0A0", "ControlDark" },
            new[] { "threedhighlight", "FFE3E3E3", "ControlLight" },
            new[] { "threedlightshadow", "FFFFFFFF", "ControlLightLight" },
            new[] { "Control", "FFF0F0F0", "Control" },
            new[] { "Info", "FFFFFFE1", "Info" },
            new[] { "0,255,255", "FF00FFFF", "Aqua" },
            new[] { "255,0,255", "FFFF00FF", "Fuchsia" },
            new[] { "255,255,255", "FFFFFFFF", "White" },
            new[] { "0, 0, 0", "FF000000", "Black" },
            new[] { "128,128,128", "FF808080", "Gray" },
            new[] { "0xF", "0000000F", "-" },
            new[] { "0xFFFFF", "000FFFFF", "-" },
            new[] { "0xFFFFFF", "FFFFFFFF", "White" },
            new[] { "0xFFFFFFF", "0FFFFFFF", "-" },
            new[] { "0xFFFFFFFF", "FFFFFFFF", "White" },
            new[] { "0x100000000", "EX", "ArgumentException" },
            new[] { "&hFF0000", "FFFF0000", "Red" },
            new[] { "&HFF0000", "FFFF0000", "Red" },
            new[] { "#F", "0000000F", "-" },
            new[] { "#FFFF", "0000FFFF", "-" },
            new[] { "#FFFFFFF", "0FFFFFFF", "-" },
            new[] { "#FFFFFFFFF", "EX", "ArgumentException" },
            new[] { "#FFFFFFF0", "FFFFFFF0", "Ivory" },
            new[] { "1", "00000001", "-" },
            new[] { "255", "000000FF", "-" },
            new[] { "16777215", "00FFFFFF", "Transparent" },
            new[] { "16777216", "01000000", "-" },
            new[] { "4294967295", "EX", "ArgumentException" },
            new[] { "-1", "FFFFFFFF", "White" },
            new[] { "-16777216", "FF000000", "Black" },
            new[] { "2147483648", "EX", "ArgumentException" },
            new[] { "255,0", "EX", "ArgumentException" },
            new[] { "255,0,0,0,0", "EX", "ArgumentException" },
            new[] { "256,0,0", "EX", "ArgumentException" },
            new[] { "-1,0,0", "EX", "ArgumentException" },
            new[] { "1,2,3,4", "01020304", "-" },
            new[] { "300,0,0,0", "EX", "ArgumentException" },
            new[] { "1.5,0,0", "EX", "ArgumentException" },
            new[] { " 1 , 2 , 3 ", "FF010203", "-" },
            new[] { "1;2;3", "EX", "ArgumentException" },
            new[] { "a,b,c", "EX", "ArgumentException" },
            new[] { "0x00FF00", "FF00FF00", "Lime" },
            new[] { "Lime", "FF00FF00", "Lime" },
            new[] { "darkgrey", "EX", "ArgumentException" },
            new[] { "Grey", "EX", "ArgumentException" },
            new[] { "LightGrey ", "EX", "ArgumentException" },
            new[] { "#1234", "00001234", "-" },
            new[] { "#12", "00000012", "-" },
            new[] { "#123", "FF112233", "-" },
            new[] { "   ", "00000000", "-" },
            new[] { "0x", "EX", "ArgumentException" },
            new[] { "#", "EX", "ArgumentException" },
            new[] { "5", "00000005", "-" },
            new[] { "-5", "FFFFFFFB", "-" },
        };

        [TestMethod]
        public void FromHtml_MatchesSystemDrawing()
        {
            foreach (var c in FromHtmlCases)
            {
                string input = c[0].Replace("\\t", "\t");
                if (c[1] == "EX")
                {
                    try
                    {
                        ColorTranslator.FromHtml(input);
                        Assert.Fail($"'{input}' should throw {c[2]}");
                    }
                    catch (Exception ex) when (!(ex is AssertFailedException))
                    {
                        Assert.AreEqual(c[2], ex.GetType().Name, $"'{input}'");
                    }
                    continue;
                }

                Color color = ColorTranslator.FromHtml(input);
                if (color.IsSystemColor)
                {
                    Assert.AreEqual(c[2], color.ToKnownColor().ToString(), $"'{input}' system color");
                    continue;
                }
                Assert.AreEqual(c[1], color.ToArgb().ToString("X8"), $"'{input}' ARGB");
                Assert.AreEqual(c[2], color.IsKnownColor ? color.ToKnownColor().ToString() : "-", $"'{input}' known color");
            }
        }

        // value, FromOle(value) ARGB + known name, FromWin32(value) ARGB + known name
        private static readonly string[][] OleCases =
        {
            new[] { "0", "FF000000", "Black", "FF000000", "Black" },
            new[] { "255", "FFFF0000", "Red", "FFFF0000", "Red" },
            new[] { "65280", "FF00FF00", "Lime", "FF00FF00", "Lime" },
            new[] { "16711680", "FF0000FF", "Blue", "FF0000FF", "Blue" },
            new[] { "3368601", "FF996633", "-", "FF996633", "-" },
            new[] { "16777215", "FFFFFFFF", "White", "FFFFFFFF", "White" },
            new[] { "-13408615", "FF996633", "-", "FF996633", "-" },
            new[] { "-2147483643", "FFFFFFFF", "Window", "FFFFFFFF", "Window" },
            new[] { "-2147483648", "FFC8C8C8", "ScrollBar", "FFC8C8C8", "ScrollBar" },
            new[] { "-2147483624", "FFFFFFE1", "Info", "FFFFFFE1", "Info" },
            new[] { "-2147483623", "FF190000", "-", "FF190000", "-" },
            new[] { "-2147483622", "FF0066CC", "HotTrack", "FF0066CC", "HotTrack" },
            new[] { "-2147483618", "FFF0F0F0", "MenuBar", "FFF0F0F0", "MenuBar" },
            new[] { "-2147483617", "FF1F0000", "-", "FF1F0000", "-" },
            new[] { "-2130706433", "FFFFFFFF", "White", "FFFFFFFF", "White" },
            new[] { "16777216", "FF000000", "Black", "FF000000", "Black" },
            new[] { "-2130706422", "FF0A0000", "-", "FF0A0000", "-" },
            new[] { "-1", "FFFFFFFF", "White", "FFFFFFFF", "White" },
        };

        [TestMethod]
        public void FromOleAndFromWin32_MatchSystemDrawing()
        {
            foreach (var c in OleCases)
            {
                int value = int.Parse(c[0]);
                foreach (var (color, argb, known) in new[] { (ColorTranslator.FromOle(value), c[1], c[2]), (ColorTranslator.FromWin32(value), c[3], c[4]) })
                {
                    if (known != "-" && color.IsSystemColor)
                        Assert.AreEqual(known, color.ToKnownColor().ToString(), $"0x{value:X8} system color");
                    else
                    {
                        Assert.AreEqual(argb, color.ToArgb().ToString("X8"), $"0x{value:X8} ARGB");
                        Assert.AreEqual(known, color.IsKnownColor ? color.ToKnownColor().ToString() : "-", $"0x{value:X8} known color");
                    }
                }
            }
        }

        // known color, ToHtml, ToOle
        private static readonly string[][] ToCases =
        {
            new[] { "ActiveBorder", "activeborder", "-2147483638" },
            new[] { "ActiveCaption", "activecaption", "-2147483646" },
            new[] { "ActiveCaptionText", "captiontext", "-2147483639" },
            new[] { "AppWorkspace", "appworkspace", "-2147483636" },
            new[] { "Control", "buttonface", "-2147483633" },
            new[] { "ControlDark", "buttonshadow", "-2147483632" },
            new[] { "ControlDarkDark", "threeddarkshadow", "-2147483627" },
            new[] { "ControlLight", "buttonface", "-2147483626" },
            new[] { "ControlLightLight", "buttonhighlight", "-2147483628" },
            new[] { "ControlText", "buttontext", "-2147483630" },
            new[] { "Desktop", "background", "-2147483647" },
            new[] { "GrayText", "graytext", "-2147483631" },
            new[] { "Highlight", "highlight", "-2147483635" },
            new[] { "HighlightText", "highlighttext", "-2147483634" },
            new[] { "HotTrack", "highlight", "-2147483622" },
            new[] { "InactiveBorder", "inactiveborder", "-2147483637" },
            new[] { "InactiveCaption", "inactivecaption", "-2147483645" },
            new[] { "InactiveCaptionText", "inactivecaptiontext", "-2147483629" },
            new[] { "Info", "infobackground", "-2147483624" },
            new[] { "InfoText", "infotext", "-2147483625" },
            new[] { "Menu", "menu", "-2147483644" },
            new[] { "MenuText", "menutext", "-2147483641" },
            new[] { "ScrollBar", "scrollbar", "-2147483648" },
            new[] { "Window", "window", "-2147483643" },
            new[] { "WindowFrame", "windowframe", "-2147483642" },
            new[] { "WindowText", "windowtext", "-2147483640" },
            new[] { "Transparent", "Transparent", "16777215" },
            new[] { "AliceBlue", "AliceBlue", "16775408" },
            new[] { "AntiqueWhite", "AntiqueWhite", "14150650" },
            new[] { "Aqua", "Aqua", "16776960" },
            new[] { "Aquamarine", "Aquamarine", "13959039" },
            new[] { "Azure", "Azure", "16777200" },
            new[] { "Beige", "Beige", "14480885" },
            new[] { "Bisque", "Bisque", "12903679" },
            new[] { "Black", "Black", "0" },
            new[] { "BlanchedAlmond", "BlanchedAlmond", "13495295" },
            new[] { "Blue", "Blue", "16711680" },
            new[] { "BlueViolet", "BlueViolet", "14822282" },
            new[] { "Brown", "Brown", "2763429" },
            new[] { "BurlyWood", "BurlyWood", "8894686" },
            new[] { "CadetBlue", "CadetBlue", "10526303" },
            new[] { "Chartreuse", "Chartreuse", "65407" },
            new[] { "Chocolate", "Chocolate", "1993170" },
            new[] { "Coral", "Coral", "5275647" },
            new[] { "CornflowerBlue", "CornflowerBlue", "15570276" },
            new[] { "Cornsilk", "Cornsilk", "14481663" },
            new[] { "Crimson", "Crimson", "3937500" },
            new[] { "Cyan", "Cyan", "16776960" },
            new[] { "DarkBlue", "DarkBlue", "9109504" },
            new[] { "DarkCyan", "DarkCyan", "9145088" },
            new[] { "DarkGoldenrod", "DarkGoldenrod", "755384" },
            new[] { "DarkGray", "DarkGray", "11119017" },
            new[] { "DarkGreen", "DarkGreen", "25600" },
            new[] { "DarkKhaki", "DarkKhaki", "7059389" },
            new[] { "DarkMagenta", "DarkMagenta", "9109643" },
            new[] { "DarkOliveGreen", "DarkOliveGreen", "3107669" },
            new[] { "DarkOrange", "DarkOrange", "36095" },
            new[] { "DarkOrchid", "DarkOrchid", "13382297" },
            new[] { "DarkRed", "DarkRed", "139" },
            new[] { "DarkSalmon", "DarkSalmon", "8034025" },
            new[] { "DarkSeaGreen", "DarkSeaGreen", "9419919" },
            new[] { "DarkSlateBlue", "DarkSlateBlue", "9125192" },
            new[] { "DarkSlateGray", "DarkSlateGray", "5197615" },
            new[] { "DarkTurquoise", "DarkTurquoise", "13749760" },
            new[] { "DarkViolet", "DarkViolet", "13828244" },
            new[] { "DeepPink", "DeepPink", "9639167" },
            new[] { "DeepSkyBlue", "DeepSkyBlue", "16760576" },
            new[] { "DimGray", "DimGray", "6908265" },
            new[] { "DodgerBlue", "DodgerBlue", "16748574" },
            new[] { "Firebrick", "Firebrick", "2237106" },
            new[] { "FloralWhite", "FloralWhite", "15792895" },
            new[] { "ForestGreen", "ForestGreen", "2263842" },
            new[] { "Fuchsia", "Fuchsia", "16711935" },
            new[] { "Gainsboro", "Gainsboro", "14474460" },
            new[] { "GhostWhite", "GhostWhite", "16775416" },
            new[] { "Gold", "Gold", "55295" },
            new[] { "Goldenrod", "Goldenrod", "2139610" },
            new[] { "Gray", "Gray", "8421504" },
            new[] { "Green", "Green", "32768" },
            new[] { "GreenYellow", "GreenYellow", "3145645" },
            new[] { "Honeydew", "Honeydew", "15794160" },
            new[] { "HotPink", "HotPink", "11823615" },
            new[] { "IndianRed", "IndianRed", "6053069" },
            new[] { "Indigo", "Indigo", "8519755" },
            new[] { "Ivory", "Ivory", "15794175" },
            new[] { "Khaki", "Khaki", "9234160" },
            new[] { "Lavender", "Lavender", "16443110" },
            new[] { "LavenderBlush", "LavenderBlush", "16118015" },
            new[] { "LawnGreen", "LawnGreen", "64636" },
            new[] { "LemonChiffon", "LemonChiffon", "13499135" },
            new[] { "LightBlue", "LightBlue", "15128749" },
            new[] { "LightCoral", "LightCoral", "8421616" },
            new[] { "LightCyan", "LightCyan", "16777184" },
            new[] { "LightGoldenrodYellow", "LightGoldenrodYellow", "13826810" },
            new[] { "LightGray", "LightGrey", "13882323" },
            new[] { "LightGreen", "LightGreen", "9498256" },
            new[] { "LightPink", "LightPink", "12695295" },
            new[] { "LightSalmon", "LightSalmon", "8036607" },
            new[] { "LightSeaGreen", "LightSeaGreen", "11186720" },
            new[] { "LightSkyBlue", "LightSkyBlue", "16436871" },
            new[] { "LightSlateGray", "LightSlateGray", "10061943" },
            new[] { "LightSteelBlue", "LightSteelBlue", "14599344" },
            new[] { "LightYellow", "LightYellow", "14745599" },
            new[] { "Lime", "Lime", "65280" },
            new[] { "LimeGreen", "LimeGreen", "3329330" },
            new[] { "Linen", "Linen", "15134970" },
            new[] { "Magenta", "Magenta", "16711935" },
            new[] { "Maroon", "Maroon", "128" },
            new[] { "MediumAquamarine", "MediumAquamarine", "11193702" },
            new[] { "MediumBlue", "MediumBlue", "13434880" },
            new[] { "MediumOrchid", "MediumOrchid", "13850042" },
            new[] { "MediumPurple", "MediumPurple", "14381203" },
            new[] { "MediumSeaGreen", "MediumSeaGreen", "7451452" },
            new[] { "MediumSlateBlue", "MediumSlateBlue", "15624315" },
            new[] { "MediumSpringGreen", "MediumSpringGreen", "10156544" },
            new[] { "MediumTurquoise", "MediumTurquoise", "13422920" },
            new[] { "MediumVioletRed", "MediumVioletRed", "8721863" },
            new[] { "MidnightBlue", "MidnightBlue", "7346457" },
            new[] { "MintCream", "MintCream", "16449525" },
            new[] { "MistyRose", "MistyRose", "14804223" },
            new[] { "Moccasin", "Moccasin", "11920639" },
            new[] { "NavajoWhite", "NavajoWhite", "11394815" },
            new[] { "Navy", "Navy", "8388608" },
            new[] { "OldLace", "OldLace", "15136253" },
            new[] { "Olive", "Olive", "32896" },
            new[] { "OliveDrab", "OliveDrab", "2330219" },
            new[] { "Orange", "Orange", "42495" },
            new[] { "OrangeRed", "OrangeRed", "17919" },
            new[] { "Orchid", "Orchid", "14053594" },
            new[] { "PaleGoldenrod", "PaleGoldenrod", "11200750" },
            new[] { "PaleGreen", "PaleGreen", "10025880" },
            new[] { "PaleTurquoise", "PaleTurquoise", "15658671" },
            new[] { "PaleVioletRed", "PaleVioletRed", "9662683" },
            new[] { "PapayaWhip", "PapayaWhip", "14020607" },
            new[] { "PeachPuff", "PeachPuff", "12180223" },
            new[] { "Peru", "Peru", "4163021" },
            new[] { "Pink", "Pink", "13353215" },
            new[] { "Plum", "Plum", "14524637" },
            new[] { "PowderBlue", "PowderBlue", "15130800" },
            new[] { "Purple", "Purple", "8388736" },
            new[] { "Red", "Red", "255" },
            new[] { "RosyBrown", "RosyBrown", "9408444" },
            new[] { "RoyalBlue", "RoyalBlue", "14772545" },
            new[] { "SaddleBrown", "SaddleBrown", "1262987" },
            new[] { "Salmon", "Salmon", "7504122" },
            new[] { "SandyBrown", "SandyBrown", "6333684" },
            new[] { "SeaGreen", "SeaGreen", "5737262" },
            new[] { "SeaShell", "SeaShell", "15660543" },
            new[] { "Sienna", "Sienna", "2970272" },
            new[] { "Silver", "Silver", "12632256" },
            new[] { "SkyBlue", "SkyBlue", "15453831" },
            new[] { "SlateBlue", "SlateBlue", "13458026" },
            new[] { "SlateGray", "SlateGray", "9470064" },
            new[] { "Snow", "Snow", "16448255" },
            new[] { "SpringGreen", "SpringGreen", "8388352" },
            new[] { "SteelBlue", "SteelBlue", "11829830" },
            new[] { "Tan", "Tan", "9221330" },
            new[] { "Teal", "Teal", "8421376" },
            new[] { "Thistle", "Thistle", "14204888" },
            new[] { "Tomato", "Tomato", "4678655" },
            new[] { "Turquoise", "Turquoise", "13688896" },
            new[] { "Violet", "Violet", "15631086" },
            new[] { "Wheat", "Wheat", "11788021" },
            new[] { "White", "White", "16777215" },
            new[] { "WhiteSmoke", "WhiteSmoke", "16119285" },
            new[] { "Yellow", "Yellow", "65535" },
            new[] { "YellowGreen", "YellowGreen", "3329434" },
            new[] { "ButtonFace", "", "-2147483633" },
            new[] { "ButtonHighlight", "", "-2147483628" },
            new[] { "ButtonShadow", "", "-2147483632" },
            new[] { "GradientActiveCaption", "activecaption", "-2147483621" },
            new[] { "GradientInactiveCaption", "inactivecaption", "-2147483620" },
            new[] { "MenuBar", "menu", "-2147483618" },
            new[] { "MenuHighlight", "highlighttext", "-2147483619" },
            new[] { "RebeccaPurple", "RebeccaPurple", "10040166" },
        };

        [TestMethod]
        public void ToHtmlAndToOle_MatchSystemDrawing_ForEveryKnownColor()
        {
            foreach (var c in ToCases)
            {
                var color = Color.FromKnownColor((KnownColor)Enum.Parse(typeof(KnownColor), c[0]));
                Assert.AreEqual(c[1], ColorTranslator.ToHtml(color), $"ToHtml({c[0]})");
                if (color.IsSystemColor)
                    Assert.AreEqual(int.Parse(c[2]), ColorTranslator.ToOle(color), $"ToOle({c[0]})");
            }
        }

        [TestMethod]
        public void ToHtmlAndToOle_PlainColors()
        {
            Assert.AreEqual("", ColorTranslator.ToHtml(Color.Empty));
            Assert.AreEqual(0, ColorTranslator.ToOle(Color.Empty));
            Assert.AreEqual(0, ColorTranslator.ToWin32(Color.Empty));
            Assert.AreEqual("#0A141E", ColorTranslator.ToHtml(Color.FromArgb(unchecked((int)0xFF0A141E))));
            Assert.AreEqual(1971210, ColorTranslator.ToOle(Color.FromArgb(unchecked((int)0xFF0A141E))));
            Assert.AreEqual(1971210, ColorTranslator.ToWin32(Color.FromArgb(unchecked((int)0xFF0A141E))));
            Assert.AreEqual("#0A141E", ColorTranslator.ToHtml(Color.FromArgb(unchecked((int)0x800A141E))));
            Assert.AreEqual(1971210, ColorTranslator.ToOle(Color.FromArgb(unchecked((int)0x800A141E))));
            Assert.AreEqual(1971210, ColorTranslator.ToWin32(Color.FromArgb(unchecked((int)0x800A141E))));
        }

        [TestMethod]
        public void ToHtml_Empty_IsEmptyString() => Assert.AreEqual(string.Empty, ColorTranslator.ToHtml(Color.Empty));

        [TestMethod]
        public void RoundTrip_HtmlOfNamedColors()
        {
            foreach (var color in new[] { Color.Red, Color.LightGray, Color.RebeccaPurple, Color.CornflowerBlue })
                Assert.AreEqual(color, ColorTranslator.FromHtml(ColorTranslator.ToHtml(color)), color.Name);
        }
    }
}
