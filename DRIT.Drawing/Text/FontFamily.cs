using System;
using System.Collections.Generic;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Core;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Represents a font family used for drawing text.
    /// </summary>
    /// <remarks>
    /// A <see cref="FontFamily"/> defines a set of fonts that share the same family name
    /// but differ in style (bold, italic, etc.). Use <see cref="GenericSerif"/>,
    /// <see cref="GenericSansSerif"/>, or <see cref="GenericMonospace"/> for generic families.
    /// </remarks>
    public sealed class FontFamily : IDisposable
    {
        private readonly FontFamilyData _data;

        /// <summary>
        /// Initializes a new <see cref="FontFamily"/> with the specified font family name.
        /// </summary>
        /// <param name="name">The name of the font family.</param>
        /// <remarks>
        /// The name is first looked up in the process-wide
        /// <see cref="InstalledFontCollection"/>. When a matching installed family is
        /// found it is used (with real metrics and glyph outlines). When no installed
        /// family matches, a fallback with guessed metrics is created so that the
        /// instance is still usable for measurement.
        /// </remarks>
        public FontFamily(string name)
            : this(ResolveFamilyData(name))
        {
        }

        /// <summary>
        /// Resolves a family name to <see cref="FontFamilyData"/> by consulting the
        /// installed system font collection first and falling back to guessed metrics.
        /// </summary>
        private static FontFamilyData ResolveFamilyData(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Font family name must not be empty.", nameof(name));

            FontFamily? installed = InstalledFontCollection.Default.FindFamily(name);
            if (installed != null)
                return installed.CloneData();

            return FontFamilyData.CreateFallback(name);
        }

        /// <summary>
        /// Initializes a new <see cref="FontFamily"/> with the specified generic font family.
        /// </summary>
        /// <param name="genericFamily">The generic font family.</param>
        public FontFamily(GenericFontFamilies genericFamily)
            : this(FontFamilyData.CreateGeneric(genericFamily))
        {
        }

        internal FontFamily(FontFamilyData data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>
        /// Gets a <see cref="FontFamily"/> representing the serif font family.
        /// </summary>
        public static FontFamily GenericSerif => new FontFamily(GenericFontFamilies.Serif);

        /// <summary>
        /// Gets a <see cref="FontFamily"/> representing the sans-serif font family.
        /// </summary>
        public static FontFamily GenericSansSerif => new FontFamily(GenericFontFamilies.SansSerif);

        /// <summary>
        /// Gets a <see cref="FontFamily"/> representing the monospace font family.
        /// </summary>
        public static FontFamily GenericMonospace => new FontFamily(GenericFontFamilies.Monospace);

        /// <summary>
        /// Gets the name of this font family.
        /// </summary>
        public string Name => _data.Name;

        /// <summary>
        /// Gets the em height of the font in design units.
        /// </summary>
        /// <param name="style">The font style.</param>
        /// <returns>The em height in design units.</returns>
        public int GetEmHeight(Enums.FontStyle style) => RoundMetric(_data.GetMetrics(style).UnitsPerEm, 2048);

        /// <summary>
        /// Gets the cell ascent of the font in design units.
        /// </summary>
        /// <param name="style">The font style.</param>
        /// <returns>The cell ascent in design units.</returns>
        public int GetCellAscent(Enums.FontStyle style) => RoundMetric(_data.GetMetrics(style).CellAscent, 1854);

        /// <summary>
        /// Gets the cell descent of the font in design units.
        /// </summary>
        /// <param name="style">The font style.</param>
        /// <returns>The cell descent in design units.</returns>
        public int GetCellDescent(Enums.FontStyle style)
        {
            return RoundMetric(_data.GetMetrics(style).CellDescent, 434);
        }

        /// <summary>
        /// Gets the line spacing of the font in design units.
        /// </summary>
        /// <param name="style">The font style.</param>
        /// <returns>The line spacing in design units.</returns>
        public int GetLineSpacing(Enums.FontStyle style)
        {
            return RoundMetric(_data.GetMetrics(style).LineSpacing, 2048);
        }

        /// <summary>
        /// Gets the distance between two lines of text as a multiple of the font size (WPF's <c>FontFamily.LineSpacing</c>): the cell height plus the line gap, divided
        /// by the em height. For Arial it is about 1.149.
        /// </summary>
        /// <param name="style">The font style.</param>
        /// <returns>The line spacing in ems.</returns>
        public double GetLineSpacingInEm(Enums.FontStyle style)
            => (double)GetLineSpacing(style) / Math.Max(1, GetEmHeight(style));

        /// <summary>
        /// Gets the distance from the top of a line to its baseline as a multiple of the font size (WPF's <c>FontFamily.Baseline</c>). The line gap is shared
        /// equally above and below the text, so it is the cell ascent plus half the gap, divided by the em height: about 0.922 for Arial, where
        /// <see cref="GetCellAscent"/> alone gives 0.905.
        /// </summary>
        /// <param name="style">The font style.</param>
        /// <returns>The baseline position in ems.</returns>
        public double GetBaselineInEm(Enums.FontStyle style)
        {
            int ascent = GetCellAscent(style);
            int gap = Math.Max(0, GetLineSpacing(style) - ascent - GetCellDescent(style));
            return (ascent + gap / 2.0) / Math.Max(1, GetEmHeight(style));
        }

        /// <summary>
        /// Gets a value indicating whether the specified font style is available.
        /// </summary>
        /// <param name="style">The font style to check.</param>
        /// <returns><c>true</c> if the style is available; otherwise, <c>false</c>.</returns>
        public bool IsStyleAvailable(Enums.FontStyle style) => _data.IsStyleAvailable(style);

        /// <summary>
        /// Releases all resources used by this font family.
        /// </summary>
        public void Dispose()
        {
        }

        /// <summary>Gets the font families that are installed on this system.</summary>
        public static FontFamily[] Families => InstalledFontCollection.Default.Families;

        /// <summary>Gets the font families that are installed, as <see cref="Families"/>; the graphics does not matter.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="graphics"/> is null.</exception>
        public static FontFamily[] GetFamilies(Graphics graphics)
        {
            if (graphics == null)
                throw new ArgumentNullException(nameof(graphics));
            return Families;
        }

        /// <summary>
        /// Gets the name of this family. The family has one name, so <paramref name="language"/> is not used.
        /// </summary>
        /// <param name="language">A language identifier.</param>
        public string GetName(int language) => Name;

        /// <summary>Determines whether another object is a family with the same name (ignoring case).</summary>
        public override bool Equals(object? obj)
            => obj is FontFamily other && (ReferenceEquals(other, this) || string.Equals(other.Name, Name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Returns a hash code over the family name, ignoring case.</summary>
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

        /// <summary>Returns <c>[FontFamily: Name=Arial]</c>.</summary>
        public override string ToString() => "[" + nameof(FontFamily) + ": Name=" + Name + "]";

        internal FontMetricsData GetMetricsData(Enums.FontStyle style) => _data.GetMetrics(style);

        internal FontFamilyData CloneData() => _data.Clone();

        internal void MergeFrom(FontFamilyData other) => _data.MergeFrom(other);

        internal IFont? GetFontFace(Enums.FontStyle style) => _data.GetFontFace(style);

        private static int RoundMetric(double value, int fallback)
        {
            if (value <= 0)
                return fallback;
            return (int)Math.Ceiling(value);
        }
    }

    internal sealed class FontFamilyData
    {
        private readonly Dictionary<Enums.FontStyle, FontMetricsData> _metricsByStyle;
        private readonly Dictionary<Enums.FontStyle, IFont>           _fontsByStyle = new Dictionary<Enums.FontStyle, IFont>();
        private GenericFontFamilies? _generic;

        public FontFamilyData(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Font family name must not be empty.", nameof(name));

            Name = name;
            _metricsByStyle = new Dictionary<Enums.FontStyle, FontMetricsData>();
        }

        public string Name { get; }

        public static FontFamilyData CreateGeneric(GenericFontFamilies genericFamily)
        {
            string name;
            FontMetricsData metrics;

            switch (genericFamily)
            {
                case GenericFontFamilies.Serif:
                    name = "Serif";
                    metrics = FontMetricsData.GenericSerif;
                    break;
                case GenericFontFamilies.Monospace:
                    name = "Monospace";
                    metrics = FontMetricsData.GenericMonospace;
                    break;
                default:
                    name = "Sans Serif";
                    metrics = FontMetricsData.GenericSansSerif;
                    break;
            }

            var data = new FontFamilyData(name);
            data._generic = genericFamily;
            data.AddDefaultStyles(metrics);
            return data;
        }

        public static FontFamilyData CreateFallback(string name)
        {
            var data = new FontFamilyData(name);

            // GDI+ draws and measures a family that is not installed with the generic sans-serif family (Microsoft Sans Serif on Windows), and so does this
            // library; only without any installed font the metrics are guessed from the name.
            FontFamily? standIn = GenericFontResolver.Resolve(GenericFontFamilies.SansSerif);
            if (standIn != null)
            {
                data.MergeFrom(standIn.CloneData());
                return data;
            }

            data.AddDefaultStyles(GuessGenericMetrics(name));
            return data;
        }

        public FontFamilyData Clone()
        {
            var clone = new FontFamilyData(Name);
            clone._generic = _generic;
            foreach (var pair in _metricsByStyle)
                clone._metricsByStyle[pair.Key] = pair.Value;
            foreach (var pair in _fontsByStyle)
                clone._fontsByStyle[pair.Key] = pair.Value;
            return clone;
        }

        public void MergeFrom(FontFamilyData other)
        {
            if (other == null)
                throw new ArgumentNullException(nameof(other));

            foreach (var pair in other._metricsByStyle)
                _metricsByStyle[pair.Key] = pair.Value;
            foreach (var pair in other._fontsByStyle)
                _fontsByStyle[pair.Key] = pair.Value;
        }

        public bool IsStyleAvailable(Enums.FontStyle style) => _metricsByStyle.ContainsKey(NormalizeStyle(style));

        public void AddStyle(Enums.FontStyle style, FontMetricsData metrics) => _metricsByStyle[NormalizeStyle(style)] = metrics;

        public void AddFontFace(Enums.FontStyle style, IFont font) => _fontsByStyle[NormalizeStyle(style)] = font;

        public IFont? GetFontFace(Enums.FontStyle style)
        {
            if (_fontsByStyle.TryGetValue(NormalizeStyle(style), out var face))
                return face;
            if (_fontsByStyle.TryGetValue(Enums.FontStyle.Regular, out face))
                return face;
            foreach (var pair in _fontsByStyle)
                return pair.Value;

            // A generic family has no font file of its own: borrow the outlines of the
            // installed family that stands in for it on this platform.
            return GenericTarget()?.GetFontFace(style);
        }

        public FontMetricsData GetMetrics(Enums.FontStyle style)
        {
            // Outlines come from the stand-in family, so its metrics must be used with them.
            FontFamily? target = GenericTarget();
            if (target != null)
                return target.GetMetricsData(style);

            if (_metricsByStyle.TryGetValue(NormalizeStyle(style), out var metrics))
                return metrics;

            if (_metricsByStyle.TryGetValue(Enums.FontStyle.Regular, out metrics))
                return metrics;

            foreach (var pair in _metricsByStyle)
                return pair.Value;

            return GuessGenericMetrics(Name);
        }

        private FontFamily? GenericTarget()
            => _generic.HasValue && _fontsByStyle.Count == 0
                ? GenericFontResolver.Resolve(_generic.Value)
                : null;

        private void AddDefaultStyles(FontMetricsData metrics)
        {
            _metricsByStyle[Enums.FontStyle.Regular] = metrics;
            _metricsByStyle[Enums.FontStyle.Bold] = metrics;
            _metricsByStyle[Enums.FontStyle.Italic] = metrics;
            _metricsByStyle[Enums.FontStyle.Bold | Enums.FontStyle.Italic] = metrics;
        }

        private static FontMetricsData GuessGenericMetrics(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return FontMetricsData.GenericSansSerif;

            string normalized = name.Trim();
            if (normalized.IndexOf("mono", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("courier", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("console", StringComparison.OrdinalIgnoreCase) >= 0)
                return FontMetricsData.GenericMonospace;

            if (normalized.IndexOf("serif", StringComparison.OrdinalIgnoreCase) >= 0
                && normalized.IndexOf("sans", StringComparison.OrdinalIgnoreCase) < 0)
                return FontMetricsData.GenericSerif;

            return FontMetricsData.GenericSansSerif;
        }

        private static Enums.FontStyle NormalizeStyle(Enums.FontStyle style)
        {
            Enums.FontStyle normalized = style & (Enums.FontStyle.Bold | Enums.FontStyle.Italic);
            return normalized == 0 ? Enums.FontStyle.Regular : normalized;
        }
    }

    internal readonly struct FontMetricsData
    {
        public static readonly FontMetricsData GenericSansSerif = new FontMetricsData(2048, 1854, -434, 67, -100, 50, 512, 50);
        public static readonly FontMetricsData GenericSerif = new FontMetricsData(2048, 1825, -443, 90, -100, 50, 512, 50);
        public static readonly FontMetricsData GenericMonospace = new FontMetricsData(2048, 1705, -443, 0, -100, 50, 512, 50);

        public FontMetricsData(double unitsPerEm, double ascender, double descender, double lineGap,
            double underlinePosition, double underlineThickness, double strikeoutPosition, double strikeoutSize,
            double winAscent = 0, double winDescent = 0)
        {
            WinAscent = winAscent;
            WinDescent = winDescent;
            UnitsPerEm = unitsPerEm;
            Ascender = ascender;
            Descender = descender;
            LineGap = lineGap;
            UnderlinePosition = underlinePosition;
            UnderlineThickness = underlineThickness;
            StrikeoutPosition = strikeoutPosition;
            StrikeoutSize = strikeoutSize;
        }

        public double UnitsPerEm { get; }
        public double Ascender { get; }
        public double Descender { get; }
        public double LineGap { get; }
        /// <summary>OS/2 usWinAscent in design units; 0 when the font has no OS/2 table.</summary>
        public double WinAscent { get; }
        /// <summary>OS/2 usWinDescent in design units (positive); 0 when the font has no OS/2 table.</summary>
        public double WinDescent { get; }
        public bool HasWinMetrics => WinAscent > 0 || WinDescent > 0;

        /// <summary>|hhea descender|, whatever the sign convention of the source.</summary>
        public double HheaDescent => Descender <= 0 ? -Descender : Descender;

        /// <summary>Cell ascent as GDI+ reports it: the OS/2 win ascent, or the hhea ascender without an OS/2 table.</summary>
        public double CellAscent => HasWinMetrics ? WinAscent : Ascender;

        /// <summary>Cell descent as GDI+ reports it: the OS/2 win descent, or |hhea descender| without an OS/2 table.</summary>
        public double CellDescent => HasWinMetrics ? WinDescent : HheaDescent;

        /// <summary>Line spacing as GDI+ reports it: the larger of the hhea sum (with line gap) and the win sum.</summary>
        public double LineSpacing
        {
            get
            {
                double hhea = Ascender + HheaDescent + LineGap;
                return HasWinMetrics ? Math.Max(hhea, WinAscent + WinDescent) : hhea;
            }
        }
        public double UnderlinePosition { get; }
        public double UnderlineThickness { get; }
        public double StrikeoutPosition { get; }
        public double StrikeoutSize { get; }

        public static FontMetricsData FromMetrics(IFontMetrics metrics)
        {
            if (metrics == null)
                throw new ArgumentNullException(nameof(metrics));

            var full = metrics as DRIT.Drawing.Font.Core.FontMetrics;
            return new FontMetricsData(
                metrics.UnitsPerEM,
                metrics.Ascender,
                metrics.Descender,
                metrics.LineGap,
                metrics.UnderlinePosition,
                metrics.UnderlineThickness,
                metrics.StrikeoutPosition,
                metrics.StrikeoutSize,
                full?.WinAscent ?? 0,
                full?.WinDescent ?? 0);
        }
    }
}
