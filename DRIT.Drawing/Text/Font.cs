using DRIT.Drawing.Enums;
using System;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Defines a text font used for drawing text with <see cref="Graphics"/>.
    /// </summary>
    /// <remarks>
    /// A <see cref="Font"/> is created from a <see cref="FontFamily"/> and size,
    /// and can be styled with <see cref="FontStyle"/> flags. Fonts are used with
    /// <c>Graphics.DrawString</c> to render text.
    /// </remarks>
    public sealed class Font : IDisposable
    {
        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified family name and size.
        /// </summary>
        /// <param name="familyName">The name of the font family.</param>
        /// <param name="emSize">The em size of the font in the specified units.</param>
        public Font(string familyName, float emSize)
            : this(FamilyOrDefault(familyName), emSize, FontStyle.Regular, GraphicsUnit.Point, DefaultGdiCharSet, false, familyName)
        {
        }

        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified family name, size, and style.
        /// </summary>
        /// <param name="familyName">The name of the font family.</param>
        /// <param name="emSize">The em size of the font in the specified units.</param>
        /// <param name="style">The style of the font.</param>
        public Font(string familyName, float emSize, FontStyle style)
            : this(FamilyOrDefault(familyName), emSize, style, GraphicsUnit.Point, DefaultGdiCharSet, false, familyName)
        {
        }

        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified family name, size, style, and unit.
        /// </summary>
        /// <param name="familyName">The name of the font family.</param>
        /// <param name="emSize">The em size of the font.</param>
        /// <param name="style">The style of the font.</param>
        /// <param name="unit">The unit of measurement for the font size.</param>
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit)
            : this(FamilyOrDefault(familyName), emSize, style, unit, DefaultGdiCharSet, false, familyName)
        {
        }

        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified font family and size.
        /// </summary>
        /// <param name="family">The font family.</param>
        /// <param name="emSize">The em size of the font.</param>
        public Font(FontFamily family, float emSize)
            : this(family, emSize, FontStyle.Regular, GraphicsUnit.Point, DefaultGdiCharSet, false, GetFamilyName(family))
        {
        }

        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified font family, size, and style.
        /// </summary>
        /// <param name="family">The font family.</param>
        /// <param name="emSize">The em size of the font.</param>
        /// <param name="style">The style of the font.</param>
        public Font(FontFamily family, float emSize, FontStyle style)
            : this(family, emSize, style, GraphicsUnit.Point, DefaultGdiCharSet, false, GetFamilyName(family))
        {
        }

        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified font family, size, style, and unit.
        /// </summary>
        /// <param name="family">The font family.</param>
        /// <param name="emSize">The em size of the font.</param>
        /// <param name="style">The style of the font.</param>
        /// <param name="unit">The unit of measurement for the font size.</param>
        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit)
            : this(family, emSize, style, unit, DefaultGdiCharSet, false, GetFamilyName(family))
        {
        }

        /// <summary>
        /// Initializes a new <see cref="Font"/> with the specified font family, size, style, unit, and GDI character set.
        /// </summary>
        /// <param name="family">The font family.</param>
        /// <param name="emSize">The em size of the font.</param>
        /// <param name="style">The style of the font.</param>
        /// <param name="unit">The unit of measurement for the font size.</param>
        /// <param name="gdiCharSet">The GDI character set.</param>
        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet)
            : this(family, emSize, style, unit, gdiCharSet, false, GetFamilyName(family))
        {
        }

        /// <summary>The family System.Drawing falls back to when a font is created from a null or empty name.</summary>
        private const string DefaultFamilyName = "Microsoft Sans Serif";

        /// <summary>The GDI character set System.Drawing uses when none is passed (DEFAULT_CHARSET is 1).</summary>
        private const byte DefaultGdiCharSet = 1;

        private static string ResolveName(string? familyName)
            => string.IsNullOrWhiteSpace(familyName) ? DefaultFamilyName : familyName!;

        /// <summary>
        /// Resolves the family for the name-based constructors. A null or empty name selects
        /// "Microsoft Sans Serif", as in System.Drawing, instead of throwing.
        /// </summary>
        private static FontFamily FamilyOrDefault(string? familyName)
            => new FontFamily(ResolveName(familyName));

        private Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet, bool gdiVerticalFont, string? originalFontName)
        {
            FontFamily = family ?? throw new ArgumentNullException(nameof(family));
            if (!(emSize > 0f) || float.IsInfinity(emSize))
                throw new ArgumentOutOfRangeException(nameof(emSize), "Font size must be a positive, finite number.");

            Size = emSize;
            Style = style;
            Unit = unit;
            GdiCharSet = gdiCharSet;
            GdiVerticalFont = gdiVerticalFont;
            // System.Drawing reports the name exactly as it was passed in (an empty name stays empty even though
            // the family falls back to "Microsoft Sans Serif"); only a missing name takes the family's name.
            OriginalFontName = originalFontName ?? FontFamily.Name;
        }

        /// <summary>
        /// Gets the font family used by this font.
        /// </summary>
        public FontFamily FontFamily { get; }

        /// <summary>
        /// Gets the name of this font.
        /// </summary>
        public string Name => FontFamily.Name;

        /// <summary>
        /// Gets the size of this font in the specified units.
        /// </summary>
        public float Size { get; }

        /// <summary>
        /// Gets the unit of measurement for the font size.
        /// </summary>
        public GraphicsUnit Unit { get; }

        /// <summary>
        /// Gets the style of this font.
        /// </summary>
        public FontStyle Style { get; }

        /// <summary>
        /// Gets a value indicating whether this font is bold.
        /// </summary>
        public bool Bold => (Style & FontStyle.Bold) != 0;

        /// <summary>
        /// Gets a value indicating whether this font is italic.
        /// </summary>
        public bool Italic => (Style & FontStyle.Italic) != 0;

        /// <summary>
        /// Gets a value indicating whether this font has underlined text.
        /// </summary>
        public bool Underline => (Style & FontStyle.Underline) != 0;

        /// <summary>
        /// Gets a value indicating whether this font has strikethrough text.
        /// </summary>
        public bool Strikeout => (Style & FontStyle.Strikeout) != 0;

        /// <summary>
        /// Gets the line spacing of this font in pixels at 96 dpi, rounded up: <c>(int)Math.Ceiling(GetHeight())</c>.
        /// </summary>
        public int Height => (int)Math.Ceiling(GetHeight());

        /// <summary>
        /// The height of the font cell (ascent plus descent, without the line gap) in pixels at 96 dpi, rounded up.
        /// The vector renderers position text with it.
        /// </summary>
        internal int CellHeight
        {
            get
            {
                int emHeight = Math.Max(1, FontFamily.GetEmHeight(Style));
                float emInPixels = ToPixels(Size, Unit, 96f);
                float emScale = emInPixels / emHeight;
                return (int)Math.Ceiling((FontFamily.GetCellAscent(Style) + FontFamily.GetCellDescent(Style)) * emScale);
            }
        }

        /// <summary>
        /// Gets the line spacing of this font in pixels at 96 dpi.
        /// </summary>
        /// <returns>The distance between two lines of text, in pixels.</returns>
        public float GetHeight() => GetHeight(96f);

        /// <summary>
        /// Gets the line spacing of this font, in pixels, for a device with the specified vertical resolution.
        /// </summary>
        /// <param name="dpi">The vertical resolution, in dots per inch.</param>
        /// <returns>The distance between two lines of text, in pixels.</returns>
        public float GetHeight(float dpi)
        {
            int emHeight = Math.Max(1, FontFamily.GetEmHeight(Style));
            float emInPixels = ToPixels(Size, Unit, dpi);
            return FontFamily.GetLineSpacing(Style) * emInPixels / emHeight;
        }

        /// <summary>
        /// Gets the line spacing of this font in the page unit of <paramref name="graphics"/>, using its vertical
        /// resolution. The world transform does not change the result.
        /// </summary>
        /// <param name="graphics">The graphics the height is measured for.</param>
        /// <returns>The distance between two lines of text, in the page unit of <paramref name="graphics"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="graphics"/> is null.</exception>
        public float GetHeight(Graphics graphics)
        {
            if (graphics == null)
                throw new ArgumentNullException(nameof(graphics));

            float dpi = graphics.DpiY;
            float pixels = GetHeight(dpi);
            float inPageUnit;
            switch (graphics.PageUnit)
            {
                case GraphicsUnit.Point: inPageUnit = pixels * 72f / dpi; break;
                case GraphicsUnit.Inch: inPageUnit = pixels / dpi; break;
                case GraphicsUnit.Document: inPageUnit = pixels * 300f / dpi; break;
                case GraphicsUnit.Millimeter: inPageUnit = pixels * 25.4f / dpi; break;
                default: inPageUnit = pixels; break;
            }

            return graphics.PageScale > 0f ? inPageUnit / graphics.PageScale : inPageUnit;
        }

        /// <summary>
        /// Gets the size of this font in points.
        /// </summary>
        public float SizeInPoints => ToPoints(Size, Unit, 96f);

        /// <summary>
        /// Gets the GDI character set.
        /// </summary>
        public byte GdiCharSet { get; }

        /// <summary>
        /// Gets a value indicating whether this font uses vertical GDI font metrics.
        /// </summary>
        public bool GdiVerticalFont { get; }

        /// <summary>
        /// Gets the original font name passed to the constructor.
        /// </summary>
        public string OriginalFontName { get; }

        /// <summary>
        /// Gets a value indicating whether this font is a system font. DRIT.Drawing has no system font objects
        /// (such as the caption or menu font), so this is always <c>false</c>.
        /// </summary>
        public bool IsSystemFont => false;

        /// <summary>
        /// Gets the name of the system font if <see cref="IsSystemFont"/> is true; otherwise an empty string.
        /// </summary>
        public string SystemFontName => string.Empty;

        /// <summary>
        /// Determines whether another object is a <see cref="Font"/> with the same family, size, style, unit,
        /// character set and vertical flag.
        /// </summary>
        public override bool Equals(object? obj)
        {
            if (!(obj is Font other))
                return false;
            if (ReferenceEquals(other, this))
                return true;
            return other.FontFamily.Equals(FontFamily)
                && other.GdiCharSet == GdiCharSet
                && other.GdiVerticalFont == GdiVerticalFont
                && other.Style == Style
                && other.Size == Size
                && other.Unit == Unit;
        }

        /// <summary>Returns a hash code over the style, unit and size.</summary>
        public override int GetHashCode()
        {
            unchecked
            {
                uint style = (uint)Style;
                uint unit = (uint)Unit;
                uint size = (uint)BitConverter.ToInt32(BitConverter.GetBytes(Size), 0);
                return (int)(((style << 13) | (style >> 19)) ^ ((unit << 26) | (unit >> 6)) ^ ((size << 7) | (size >> 25)));
            }
        }

        /// <summary>Returns a text such as <c>[Font: Name=Arial, Size=12, Units=3, GdiCharSet=1, GdiVerticalFont=False]</c>.</summary>
        public override string ToString()
            => string.Format(System.Globalization.CultureInfo.CurrentCulture,
                "[{0}: Name={1}, Size={2}, Units={3}, GdiCharSet={4}, GdiVerticalFont={5}]",
                nameof(Font), FontFamily.Name, Size, (int)Unit, GdiCharSet, GdiVerticalFont);

        /// <summary>
        /// Gets the font file of the face that this font draws with (experimental: the shape of this member may change).
        /// </summary>
        /// <param name="fontFile">The font as a file (TrueType: the bytes of a <c>.ttf</c> file, OpenType with PostScript outlines: of an <c>.otf</c> file), or <c>null</c> when there is none.</param>
        /// <returns><c>true</c> when the face is a font file that can be written; <c>false</c> for a face that is only metrics (a family that no font file was found for).</returns>
        /// <remarks>
        /// The glyph indices of <see cref="GlyphRun"/> are those of this file. The file is written from the tables that were read, so it holds what the font has and is not byte for byte the
        /// file that was read. Whether a font may be embedded in a document is in its OS/2 table (<c>fsType</c>), which a caller has to respect.
        /// </remarks>
        public bool TryGetFontFile(out byte[]? fontFile)
        {
            fontFile = null;
            var face = FontFamily.GetFontFace(Style);
            if (face is null)
            {
                return false;
            }

            try
            {
                using var stream = new System.IO.MemoryStream();
                face.Save(stream);
                fontFile = stream.ToArray();
                return fontFile.Length > 0;
            }
            catch (Exception exception) when (exception is System.IO.IOException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                fontFile = null;
                return false;
            }
        }

        /// <summary>
        /// Creates an exact copy of this font.
        /// </summary>
        /// <returns>A new <see cref="Font"/> with the same family, size, style, and unit.</returns>
        public Font Clone()
            => new Font(FontFamily, Size, Style, Unit, GdiCharSet, GdiVerticalFont, OriginalFontName);

        /// <summary>
        /// Releases all resources used by this font.
        /// </summary>
        public void Dispose()
        {
        }

        /// <summary>
        /// Converts a value from the specified unit to pixels.
        /// </summary>
        private static float ToPixels(float value, GraphicsUnit unit, float dpi)
        {
            switch (unit)
            {
                case GraphicsUnit.Pixel:
                    return value;
                case GraphicsUnit.Point:
                    return value * dpi / 72f;
                case GraphicsUnit.Inch:
                    return value * dpi;
                case GraphicsUnit.Document:
                    return value * dpi / 300f;
                case GraphicsUnit.Millimeter:
                    return value * dpi / 25.4f;
                default:
                    return value;
            }
        }

        /// <summary>
        /// Converts a value from the specified unit to points.
        /// </summary>
        private static float ToPoints(float value, GraphicsUnit unit, float dpi)
        {
            switch (unit)
            {
                case GraphicsUnit.Pixel:
                    return value * 72f / dpi;
                case GraphicsUnit.Point:
                    return value;
                case GraphicsUnit.Inch:
                    return value * 72f;
                case GraphicsUnit.Document:
                    return value * 72f / 300f;
                case GraphicsUnit.Millimeter:
                    return value * 72f / 25.4f;
                default:
                    return value;
            }
        }

        private static string GetFamilyName(FontFamily family)
        {
            if (family == null)
                throw new ArgumentNullException(nameof(family));
            return family.Name;
        }
    }
}