using System;
using System.Collections.Generic;
using System.Globalization;

namespace DRIT.Drawing.Colors
{
    /// <summary>
    /// Translates colors to and from HTML, OLE and Win32 color values, like <c>System.Drawing.ColorTranslator</c>.
    /// </summary>
    /// <remarks>
    /// System colors keep their identity through the OLE and Win32 forms (an OLE system color is
    /// <c>0x80000000 | index</c>). The RGB value of a system color is the fixed default of
    /// <see cref="SystemColors"/>, not the current Windows theme.
    /// </remarks>
    public static class ColorTranslator
    {
        // Win32 COLOR_xxx index <-> system color (GetSysColor). Indexes 25 and above 30 are not system colors.
        private static readonly KnownColor[] s_oleSystemColors =
        {
            KnownColor.ScrollBar,                // 0
            KnownColor.Desktop,                  // 1
            KnownColor.ActiveCaption,            // 2
            KnownColor.InactiveCaption,          // 3
            KnownColor.Menu,                     // 4
            KnownColor.Window,                   // 5
            KnownColor.WindowFrame,              // 6
            KnownColor.MenuText,                 // 7
            KnownColor.WindowText,               // 8
            KnownColor.ActiveCaptionText,        // 9
            KnownColor.ActiveBorder,             // 10
            KnownColor.InactiveBorder,           // 11
            KnownColor.AppWorkspace,             // 12
            KnownColor.Highlight,                // 13
            KnownColor.HighlightText,            // 14
            KnownColor.Control,                  // 15
            KnownColor.ControlDark,              // 16
            KnownColor.GrayText,                 // 17
            KnownColor.ControlText,              // 18
            KnownColor.InactiveCaptionText,      // 19
            KnownColor.ControlLightLight,        // 20
            KnownColor.ControlDarkDark,          // 21
            KnownColor.ControlLight,             // 22
            KnownColor.InfoText,                 // 23
            KnownColor.Info,                     // 24
            0,                                   // 25 (not a system color)
            KnownColor.HotTrack,                 // 26
            KnownColor.GradientActiveCaption,    // 27
            KnownColor.GradientInactiveCaption,  // 28
            KnownColor.MenuHighlight,            // 29
            KnownColor.MenuBar,                  // 30
        };

        // HTML (CSS2 system color) names, lower case.
        private static readonly Dictionary<string, KnownColor> s_htmlSystemNames = new Dictionary<string, KnownColor>(StringComparer.OrdinalIgnoreCase)
        {
            ["activeborder"] = KnownColor.ActiveBorder,
            ["activecaption"] = KnownColor.ActiveCaption,
            ["appworkspace"] = KnownColor.AppWorkspace,
            ["background"] = KnownColor.Desktop,
            ["buttonface"] = KnownColor.Control,
            ["buttonhighlight"] = KnownColor.ControlLightLight,
            ["buttonshadow"] = KnownColor.ControlDark,
            ["buttontext"] = KnownColor.ControlText,
            ["captiontext"] = KnownColor.ActiveCaptionText,
            ["graytext"] = KnownColor.GrayText,
            ["highlight"] = KnownColor.Highlight,
            ["highlighttext"] = KnownColor.HighlightText,
            ["inactiveborder"] = KnownColor.InactiveBorder,
            ["inactivecaption"] = KnownColor.InactiveCaption,
            ["inactivecaptiontext"] = KnownColor.InactiveCaptionText,
            ["infobackground"] = KnownColor.Info,
            ["infotext"] = KnownColor.InfoText,
            ["menu"] = KnownColor.Menu,
            ["menutext"] = KnownColor.MenuText,
            ["scrollbar"] = KnownColor.ScrollBar,
            ["threeddarkshadow"] = KnownColor.ControlDarkDark,
            ["threedface"] = KnownColor.Control,
            ["threedhighlight"] = KnownColor.ControlLight,
            ["threedlightshadow"] = KnownColor.ControlLightLight,
            ["window"] = KnownColor.Window,
            ["windowframe"] = KnownColor.WindowFrame,
            ["windowtext"] = KnownColor.WindowText,
        };

        /// <summary>Translates an HTML color representation to a <see cref="Color"/>.</summary>
        /// <param name="htmlColor">A color name (including the CSS system color names), <c>#RGB</c>, <c>#RRGGBB</c>,
        /// <c>#AARRGGBB</c> or <c>0x</c>/<c>&amp;h</c> hexadecimal text, a decimal number, or
        /// <c>R, G, B</c> / <c>A, R, G, B</c>.</param>
        /// <returns>The color; <see cref="Color.Empty"/> for a null or empty string.</returns>
        /// <exception cref="FormatException">A <c>#RRGGBB</c> or <c>#RGB</c> string with a character that is not a hexadecimal digit.</exception>
        /// <exception cref="ArgumentException">The text is not a color.</exception>
        public static Color FromHtml(string htmlColor)
        {
            if (string.IsNullOrEmpty(htmlColor))
                return Color.Empty;

            if (htmlColor[0] == '#' && (htmlColor.Length == 7 || htmlColor.Length == 4))
            {
                if (htmlColor.Length == 7)
                {
                    return Color.FromArgb(
                        Convert.ToInt32(htmlColor.Substring(1, 2), 16),
                        Convert.ToInt32(htmlColor.Substring(3, 2), 16),
                        Convert.ToInt32(htmlColor.Substring(5, 2), 16));
                }

                string r = htmlColor[1].ToString();
                string g = htmlColor[2].ToString();
                string b = htmlColor[3].ToString();
                return Color.FromArgb(
                    Convert.ToInt32(r + r, 16),
                    Convert.ToInt32(g + g, 16),
                    Convert.ToInt32(b + b, 16));
            }

            if (string.Equals(htmlColor, "LightGrey", StringComparison.OrdinalIgnoreCase))
                return Color.LightGray;

            if (s_htmlSystemNames.TryGetValue(htmlColor, out KnownColor system))
                return Color.FromKnownColor(system);

            return ParseColor(htmlColor);
        }

        /// <summary>Translates a <see cref="Color"/> to an HTML color representation.</summary>
        /// <returns>A system color gives its CSS name, a named color its name (<see cref="Color.LightGray"/> is
        /// "LightGrey"), any other color <c>#RRGGBB</c> without the alpha value. <see cref="Color.Empty"/> gives an empty string.</returns>
        public static string ToHtml(Color c)
        {
            if (c.IsEmpty)
                return string.Empty;

            if (c.IsSystemColor)
            {
                switch (c.ToKnownColor())
                {
                    case KnownColor.ActiveBorder: return "activeborder";
                    case KnownColor.GradientActiveCaption:
                    case KnownColor.ActiveCaption: return "activecaption";
                    case KnownColor.AppWorkspace: return "appworkspace";
                    case KnownColor.Desktop: return "background";
                    case KnownColor.Control:
                    case KnownColor.ControlLight: return "buttonface";
                    case KnownColor.ControlDark: return "buttonshadow";
                    case KnownColor.ControlText: return "buttontext";
                    case KnownColor.ActiveCaptionText: return "captiontext";
                    case KnownColor.GrayText: return "graytext";
                    case KnownColor.HotTrack:
                    case KnownColor.Highlight: return "highlight";
                    case KnownColor.MenuHighlight:
                    case KnownColor.HighlightText: return "highlighttext";
                    case KnownColor.InactiveBorder: return "inactiveborder";
                    case KnownColor.GradientInactiveCaption:
                    case KnownColor.InactiveCaption: return "inactivecaption";
                    case KnownColor.InactiveCaptionText: return "inactivecaptiontext";
                    case KnownColor.Info: return "infobackground";
                    case KnownColor.InfoText: return "infotext";
                    case KnownColor.MenuBar:
                    case KnownColor.Menu: return "menu";
                    case KnownColor.MenuText: return "menutext";
                    case KnownColor.ScrollBar: return "scrollbar";
                    case KnownColor.ControlDarkDark: return "threeddarkshadow";
                    case KnownColor.ControlLightLight: return "buttonhighlight";
                    case KnownColor.Window: return "window";
                    case KnownColor.WindowFrame: return "windowframe";
                    case KnownColor.WindowText: return "windowtext";
                    default: return string.Empty;
                }
            }

            if (c.IsNamedColor)
                return c == Color.LightGray ? "LightGrey" : c.Name;

            return "#" + c.R.ToString("X2", CultureInfo.InvariantCulture)
                       + c.G.ToString("X2", CultureInfo.InvariantCulture)
                       + c.B.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Translates an OLE color value to a <see cref="Color"/>.</summary>
        /// <remarks>A value of the form <c>0x80000000 | index</c> with a Win32 COLOR_xxx index of a system color gives
        /// that system color; every other value is read as <c>0x00BBGGRR</c> (the high byte is ignored).</remarks>
        public static Color FromOle(int oleColor)
        {
            if (((uint)oleColor & 0xFF000000u) == 0x80000000u)
            {
                int index = oleColor & 0xFFFFFF;
                if (index < s_oleSystemColors.Length && s_oleSystemColors[index] != 0)
                    return Color.FromKnownColor(s_oleSystemColors[index]);
            }

            return FromColorRef(oleColor);
        }

        /// <summary>Translates a Win32 color value (<c>0x00BBGGRR</c>) to a <see cref="Color"/>. Same rules as <see cref="FromOle(int)"/>.</summary>
        public static Color FromWin32(int win32Color) => FromOle(win32Color);

        /// <summary>Translates a <see cref="Color"/> to an OLE color value.</summary>
        /// <returns>For a system color <c>0x80000000 | index</c>; otherwise <c>0x00BBGGRR</c>, without alpha.</returns>
        public static int ToOle(Color c)
        {
            if (c.IsSystemColor)
            {
                KnownColor known = c.ToKnownColor();
                if (known == KnownColor.ButtonFace) known = KnownColor.Control;
                else if (known == KnownColor.ButtonHighlight) known = KnownColor.ControlLightLight;
                else if (known == KnownColor.ButtonShadow) known = KnownColor.ControlDark;
                int index = Array.IndexOf(s_oleSystemColors, known);
                if (index >= 0)
                    return unchecked((int)0x80000000) | index;
            }

            return ToWin32(c);
        }

        /// <summary>Translates a <see cref="Color"/> to a Win32 color value (<c>0x00BBGGRR</c>).</summary>
        public static int ToWin32(Color c) => c.R | (c.G << 8) | (c.B << 16);

        private static Color FromColorRef(int value)
            => PossibleKnownColor(Color.FromArgb(0xFF, value & 0xFF, (value >> 8) & 0xFF, (value >> 16) & 0xFF));

        // Same lookup as System.Drawing's converter: the first non-system known color with the same ARGB value.
        private static Color PossibleKnownColor(Color color)
        {
            int argb = color.ToArgb();
            for (int k = (int)KnownColor.Transparent; k <= (int)KnownColor.RebeccaPurple; k++)
            {
                if (k >= 168 && k <= 174)
                    continue;
                if ((int)KnownColorTable.ArgbFromKnownColor((KnownColor)k) == argb)
                    return Color.FromKnownColor((KnownColor)k);
            }
            return color;
        }

        private static Color ParseColor(string text)
        {
            string s = text.Trim();
            if (s.Length == 0)
                return Color.Empty;

            if (char.IsLetter(s[0]) && Enum.TryParse(s, ignoreCase: true, out KnownColor named) && named != 0 && Enum.IsDefined(typeof(KnownColor), named))
                return Color.FromKnownColor(named);

            if (s.IndexOf(',') < 0)
            {
                if (TryParseInteger(s, out long value, out int hexDigits))
                {
                    int argb = unchecked((int)value);
                    if (hexDigits == 6)
                        argb = unchecked((int)(0xFF000000u | (uint)value));
                    return PossibleKnownColor(Color.FromArgb(argb));
                }
            }
            else
            {
                string[] parts = s.Split(',');
                if (parts.Length == 3 || parts.Length == 4)
                {
                    var v = new int[parts.Length];
                    bool ok = true;
                    for (int i = 0; i < parts.Length && ok; i++)
                        ok = int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i]) && v[i] >= 0 && v[i] <= 255;
                    if (ok)
                    {
                        return PossibleKnownColor(parts.Length == 3
                            ? Color.FromArgb(255, v[0], v[1], v[2])
                            : Color.FromArgb(v[0], v[1], v[2], v[3]));
                    }
                }
            }

            throw new ArgumentException($"{text} is not a valid value for Color.", nameof(text));
        }

        // "#hex", "0xhex", "&hhex" (up to 32 bits) or a decimal number in the range of an int.
        private static bool TryParseInteger(string s, out long value, out int hexDigits)
        {
            value = 0; hexDigits = 0;
            string digits = null;
            if (s[0] == '#') digits = s.Substring(1);
            else if (s.Length > 2 && s[0] == '0' && (s[1] == 'x' || s[1] == 'X')) digits = s.Substring(2);
            else if (s.Length > 2 && s[0] == '&' && (s[1] == 'h' || s[1] == 'H')) digits = s.Substring(2);

            if (digits != null)
            {
                if (digits.Length == 0 || digits.Length > 8)
                    return false;
                if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint u))
                    return false;
                value = u;
                hexDigits = digits.Length;
                return true;
            }

            if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int d))
                return false;
            value = d;
            return true;
        }
    }
}
