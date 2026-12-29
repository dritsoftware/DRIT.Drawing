using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Specifies colour-adjustment information applied to pixels during image rendering.
    /// Supports colour matrices (with an optional separate matrix for grays), gamma correction, thresholds,
    /// colour-key transparency, colour remapping, output channels and a wrap mode.
    /// </summary>
    /// <remarks>
    /// The settings are kept separately for each <see cref="ColorAdjustType"/>. When an image is drawn, the settings of
    /// <see cref="ColorAdjustType.Bitmap"/> are used if anything was ever set for that category, otherwise those of
    /// <see cref="ColorAdjustType.Default"/>; the two are never combined. The adjustments are applied in the order
    /// remap table, colour key, colour matrix, gamma, threshold, output channel.
    /// <see cref="SetOutputChannel(ColorChannelFlag)"/> and <see cref="SetOutputChannelColorProfile(string)"/> are stored but
    /// do not change pixels: System.Drawing converts through an ICC colour profile that is not part of this library.
    /// </remarks>
    public sealed class ImageAttributes : IDisposable
    {
        private const int SlotCount = 5; // Default, Bitmap, Brush, Pen, Text

        private sealed class Slot
        {
            public bool Active;       // anything was ever set; sticky, as in GDI+
            public bool NoOp;

            public ColorMatrix? Matrix;
            public ColorMatrix? GrayMatrix;
            public ColorMatrixFlag Flags;

            public bool HasGamma;
            public float Gamma = 1f;

            public bool HasThreshold;
            public float Threshold;

            public bool HasKey;
            public Color KeyLow;
            public Color KeyHigh;

            public ColorMap[]? Remap;

            public bool HasChannel;
            public ColorChannelFlag Channel;
            public string? ChannelProfile;

            public Slot Clone()
            {
                var s = (Slot)MemberwiseClone();
                s.Matrix = Matrix == null ? null : CloneMatrix(Matrix);
                s.GrayMatrix = GrayMatrix == null ? null : CloneMatrix(GrayMatrix);
                s.Remap = Remap == null ? null : CloneMap(Remap);
                return s;
            }
        }

        private readonly Slot[] _slots = new Slot[SlotCount];
        private bool _disposed;
        private WrapMode _wrapMode = WrapMode.Clamp;
        private Color _clampColor = Color.FromArgb(0, 0, 0, 0);
        private bool _clampArgbOnly;
        private bool _wrapModeSet;

        /// <summary>
        /// Initializes an empty <see cref="ImageAttributes"/> instance.
        /// </summary>
        public ImageAttributes()
        {
            for (int i = 0; i < SlotCount; i++) _slots[i] = new Slot();
        }

        // ── Argument helpers ─────────────────────────────────────────────────

        private Slot Writable(ColorAdjustType type)
        {
            if (_disposed) throw new ArgumentException("Parameter is not valid.");
            if (type < ColorAdjustType.Default || type > ColorAdjustType.Text)
                throw new ArgumentException("Parameter is not valid.");
            return _slots[(int)type];
        }

        // ── Colour matrix ────────────────────────────────────────────────────

        /// <summary>Sets the colour matrix for the default colour adjustment category.</summary>
        /// <param name="newColorMatrix">The colour matrix to apply.</param>
        public void SetColorMatrix(ColorMatrix newColorMatrix)
            => SetColorMatrices(newColorMatrix, null, ColorMatrixFlag.Default, ColorAdjustType.Default);

        /// <summary>Sets the colour matrix for the default colour adjustment category.</summary>
        /// <param name="newColorMatrix">The colour matrix to apply.</param>
        /// <param name="flags">How grays are treated.</param>
        public void SetColorMatrix(ColorMatrix newColorMatrix, ColorMatrixFlag flags)
            => SetColorMatrices(newColorMatrix, null, flags, ColorAdjustType.Default);

        /// <summary>Sets the colour matrix for the specified colour adjustment category.</summary>
        /// <param name="newColorMatrix">The colour matrix to apply.</param>
        /// <param name="mode">How grays are treated.</param>
        /// <param name="type">The colour adjustment category.</param>
        public void SetColorMatrix(ColorMatrix newColorMatrix, ColorMatrixFlag mode, ColorAdjustType type)
            => SetColorMatrices(newColorMatrix, null, mode, type);

        /// <summary>Sets a colour matrix and a gray-shade matrix for the default category.</summary>
        /// <param name="newColorMatrix">The matrix for colours.</param>
        /// <param name="grayMatrix">The matrix for gray shades, used with <see cref="ColorMatrixFlag.AltGrays"/>.</param>
        public void SetColorMatrices(ColorMatrix newColorMatrix, ColorMatrix? grayMatrix)
            => SetColorMatrices(newColorMatrix, grayMatrix, ColorMatrixFlag.Default, ColorAdjustType.Default);

        /// <summary>Sets a colour matrix and a gray-shade matrix for the default category.</summary>
        /// <param name="newColorMatrix">The matrix for colours.</param>
        /// <param name="grayMatrix">The matrix for gray shades, used with <see cref="ColorMatrixFlag.AltGrays"/>.</param>
        /// <param name="flags">How grays are treated.</param>
        public void SetColorMatrices(ColorMatrix newColorMatrix, ColorMatrix? grayMatrix, ColorMatrixFlag flags)
            => SetColorMatrices(newColorMatrix, grayMatrix, flags, ColorAdjustType.Default);

        /// <summary>Sets a colour matrix and a gray-shade matrix for the specified category.</summary>
        /// <param name="newColorMatrix">The matrix for colours.</param>
        /// <param name="grayMatrix">The matrix for gray shades, used with <see cref="ColorMatrixFlag.AltGrays"/>.</param>
        /// <param name="mode">How grays are treated.</param>
        /// <param name="type">The colour adjustment category.</param>
        /// <exception cref="ArgumentException">The matrix is null, the mode is not defined, the type is not one of the five categories, or <see cref="ColorMatrixFlag.AltGrays"/> is used without a gray matrix.</exception>
        public void SetColorMatrices(ColorMatrix newColorMatrix, ColorMatrix? grayMatrix, ColorMatrixFlag mode, ColorAdjustType type)
        {
            var slot = Writable(type);
            if (newColorMatrix == null) throw new ArgumentNullException(nameof(newColorMatrix), "Parameter is not valid.");
            if (mode < ColorMatrixFlag.Default || mode > ColorMatrixFlag.AltGrays) throw new ArgumentException("Parameter is not valid.");
            if (mode == ColorMatrixFlag.AltGrays && grayMatrix == null) throw new ArgumentException("Parameter is not valid.");
            slot.Active = true;
            slot.Matrix = CloneMatrix(newColorMatrix);
            slot.GrayMatrix = grayMatrix == null ? null : CloneMatrix(grayMatrix);
            slot.Flags = mode;
        }

        /// <summary>Clears the colour matrix for the default colour adjustment category.</summary>
        public void ClearColorMatrix() => ClearColorMatrix(ColorAdjustType.Default);

        /// <summary>Clears the colour matrix for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearColorMatrix(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.Matrix = null;
            slot.GrayMatrix = null;
            slot.Flags = ColorMatrixFlag.Default;
        }

        // ── Gamma ────────────────────────────────────────────────────────────

        /// <summary>Sets the gamma value for the default colour adjustment category.</summary>
        /// <param name="gamma">The gamma value; each channel becomes <c>value^gamma</c>.</param>
        public void SetGamma(float gamma) => SetGamma(gamma, ColorAdjustType.Default);

        /// <summary>Sets the gamma value for the specified colour adjustment category.</summary>
        /// <param name="gamma">The gamma value; each channel becomes <c>value^gamma</c>.</param>
        /// <param name="type">The colour adjustment category.</param>
        /// <exception cref="ArgumentException">The gamma is zero or negative, or the type is not one of the five categories.</exception>
        public void SetGamma(float gamma, ColorAdjustType type)
        {
            var slot = Writable(type);
            if (!(gamma > 0f)) throw new ArgumentException("Parameter is not valid.");
            slot.Active = true;
            slot.HasGamma = true;
            slot.Gamma = gamma;
        }

        /// <summary>Clears the gamma value for the default colour adjustment category.</summary>
        public void ClearGamma() => ClearGamma(ColorAdjustType.Default);

        /// <summary>Clears the gamma value for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearGamma(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.HasGamma = false;
            slot.Gamma = 1f;
        }

        // ── Threshold ────────────────────────────────────────────────────────

        /// <summary>Sets the threshold for the default colour adjustment category.</summary>
        /// <param name="threshold">A value from 0 to 1; red, green and blue channels at or above it become 255, the others 0.</param>
        public void SetThreshold(float threshold) => SetThreshold(threshold, ColorAdjustType.Default);

        /// <summary>Sets the threshold for the specified colour adjustment category.</summary>
        /// <param name="threshold">A value from 0 to 1; red, green and blue channels at or above it become 255, the others 0.</param>
        /// <param name="type">The colour adjustment category.</param>
        public void SetThreshold(float threshold, ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.Active = true;
            slot.HasThreshold = true;
            slot.Threshold = threshold;
        }

        /// <summary>Clears the threshold for the default colour adjustment category.</summary>
        public void ClearThreshold() => ClearThreshold(ColorAdjustType.Default);

        /// <summary>Clears the threshold for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearThreshold(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.HasThreshold = false;
        }

        // ── Output channel ───────────────────────────────────────────────────

        /// <summary>Sets the CMYK output channel for the default colour adjustment category.</summary>
        /// <param name="flags">The channel to output as a gray image.</param>
        public void SetOutputChannel(ColorChannelFlag flags) => SetOutputChannel(flags, ColorAdjustType.Default);

        /// <summary>Sets the CMYK output channel for the specified colour adjustment category.</summary>
        /// <param name="flags">The channel to output as a gray image.</param>
        /// <param name="type">The colour adjustment category.</param>
        /// <exception cref="ArgumentException">The channel is <see cref="ColorChannelFlag.ColorChannelLast"/> or undefined, or the type is not one of the five categories.</exception>
        /// <remarks>The setting is stored; it does not change pixels in this library.</remarks>
        public void SetOutputChannel(ColorChannelFlag flags, ColorAdjustType type)
        {
            var slot = Writable(type);
            if (flags < ColorChannelFlag.ColorChannelC || flags > ColorChannelFlag.ColorChannelK)
                throw new ArgumentException("Parameter is not valid.");
            slot.Active = true;
            slot.HasChannel = true;
            slot.Channel = flags;
        }

        /// <summary>Clears the output channel for the default colour adjustment category.</summary>
        public void ClearOutputChannel() => ClearOutputChannel(ColorAdjustType.Default);

        /// <summary>Clears the output channel for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearOutputChannel(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.HasChannel = false;
        }

        /// <summary>Sets the output channel colour profile for the default colour adjustment category.</summary>
        /// <param name="colorProfileFilename">The path of an ICC profile file.</param>
        public void SetOutputChannelColorProfile(string colorProfileFilename)
            => SetOutputChannelColorProfile(colorProfileFilename, ColorAdjustType.Default);

        /// <summary>Sets the output channel colour profile for the specified colour adjustment category.</summary>
        /// <param name="colorProfileFilename">The path of an ICC profile file.</param>
        /// <param name="type">The colour adjustment category.</param>
        /// <exception cref="ArgumentNullException">The path is null.</exception>
        /// <exception cref="FileNotFoundException">The file does not exist.</exception>
        /// <remarks>The path is stored; the profile is not applied to pixels in this library.</remarks>
        public void SetOutputChannelColorProfile(string colorProfileFilename, ColorAdjustType type)
        {
            var slot = Writable(type);
            if (colorProfileFilename == null) throw new ArgumentNullException(nameof(colorProfileFilename));
            if (!File.Exists(colorProfileFilename))
                throw new FileNotFoundException("The colour profile file was not found.", colorProfileFilename);
            slot.Active = true;
            slot.ChannelProfile = colorProfileFilename;
        }

        /// <summary>Clears the output channel colour profile for the default colour adjustment category.</summary>
        public void ClearOutputChannelColorProfile() => ClearOutputChannelColorProfile(ColorAdjustType.Default);

        /// <summary>Clears the output channel colour profile for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearOutputChannelColorProfile(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.ChannelProfile = null;
        }

        // ── Colour key ───────────────────────────────────────────────────────

        /// <summary>Sets the colour key (transparency range) for the default colour adjustment category.</summary>
        /// <param name="colorLow">The low colour key value.</param>
        /// <param name="colorHigh">The high colour key value.</param>
        public void SetColorKey(Color colorLow, Color colorHigh) => SetColorKey(colorLow, colorHigh, ColorAdjustType.Default);

        /// <summary>Sets the colour key (transparency range) for the specified colour adjustment category.</summary>
        /// <param name="colorLow">The low colour key value.</param>
        /// <param name="colorHigh">The high colour key value.</param>
        /// <param name="type">The colour adjustment category.</param>
        /// <remarks>Pixels whose red, green and blue values all lie between the two colours become fully transparent; alpha is not compared.</remarks>
        public void SetColorKey(Color colorLow, Color colorHigh, ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.Active = true;
            slot.HasKey = true;
            slot.KeyLow = colorLow;
            slot.KeyHigh = colorHigh;
        }

        /// <summary>Clears the colour key for the default colour adjustment category.</summary>
        public void ClearColorKey() => ClearColorKey(ColorAdjustType.Default);

        /// <summary>Clears the colour key for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearColorKey(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.HasKey = false;
        }

        // ── Remap table ──────────────────────────────────────────────────────

        /// <summary>Sets the colour remap table for the default colour adjustment category.</summary>
        /// <param name="map">The colour map entries.</param>
        public void SetRemapTable(ColorMap[] map) => SetRemapTable(map, ColorAdjustType.Default);

        /// <summary>Sets the colour remap table for the specified colour adjustment category.</summary>
        /// <param name="map">The colour map entries; a pixel equal to <see cref="ColorMap.OldColor"/> (alpha included) becomes <see cref="ColorMap.NewColor"/>.</param>
        /// <param name="type">The colour adjustment category.</param>
        /// <exception cref="ArgumentNullException"><paramref name="map"/> is null.</exception>
        /// <exception cref="ArgumentException">The map is empty or the type is not one of the five categories.</exception>
        public void SetRemapTable(ColorMap[] map, ColorAdjustType type)
        {
            var slot = Writable(type);
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (map.Length == 0) throw new ArgumentException("Parameter is not valid.");
            slot.Active = true;
            slot.Remap = CloneMap(map);
        }

        /// <summary>Clears the colour remap table for the default colour adjustment category.</summary>
        public void ClearRemapTable() => ClearRemapTable(ColorAdjustType.Default);

        /// <summary>Clears the colour remap table for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearRemapTable(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.Remap = null;
        }

        /// <summary>Sets the colour remap table used when drawing with brushes.</summary>
        /// <param name="map">The colour map entries.</param>
        public void SetBrushRemapTable(ColorMap[] map) => SetRemapTable(map, ColorAdjustType.Brush);

        /// <summary>Clears the colour remap table used when drawing with brushes.</summary>
        public void ClearBrushRemapTable() => ClearRemapTable(ColorAdjustType.Brush);

        // ── No-op ────────────────────────────────────────────────────────────

        /// <summary>Turns off colour adjustment for the default colour adjustment category.</summary>
        public void SetNoOp() => SetNoOp(ColorAdjustType.Default);

        /// <summary>Turns off colour adjustment for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void SetNoOp(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.Active = true;
            slot.NoOp = true;
        }

        /// <summary>Turns colour adjustment back on for the default colour adjustment category.</summary>
        public void ClearNoOp() => ClearNoOp(ColorAdjustType.Default);

        /// <summary>Turns colour adjustment back on for the specified colour adjustment category.</summary>
        /// <param name="type">The colour adjustment category.</param>
        public void ClearNoOp(ColorAdjustType type)
        {
            var slot = Writable(type);
            slot.NoOp = false;
        }

        // ── Wrap mode ────────────────────────────────────────────────────────

        /// <summary>Sets the wrap mode that decides how an image is tiled or clamped when sampling outside its bounds.</summary>
        /// <param name="mode">The wrap mode.</param>
        public void SetWrapMode(WrapMode mode) => SetWrapMode(mode, Color.FromArgb(0, 0, 0, 0), false);

        /// <summary>Sets the wrap mode and the colour used outside the image for <see cref="WrapMode.Clamp"/>.</summary>
        /// <param name="mode">The wrap mode.</param>
        /// <param name="color">The colour of the area outside the image when clamping.</param>
        public void SetWrapMode(WrapMode mode, Color color) => SetWrapMode(mode, color, false);

        /// <summary>Sets the wrap mode and the colour used outside the image for <see cref="WrapMode.Clamp"/>.</summary>
        /// <param name="mode">The wrap mode.</param>
        /// <param name="color">The colour of the area outside the image when clamping.</param>
        /// <param name="clamp"><c>true</c> to treat the colour as an ARGB value; stored for compatibility.</param>
        public void SetWrapMode(WrapMode mode, Color color, bool clamp)
        {
            if (_disposed) throw new ArgumentException("Parameter is not valid.");
            _wrapMode = mode;
            _wrapModeSet = true;
            _clampColor = color;
            _clampArgbOnly = clamp;
        }

        internal bool HasWrapMode => _wrapModeSet;

        internal WrapMode WrapModeValue => _wrapMode;

        internal Color ClampColor => _clampColor;

        // ── Palette ──────────────────────────────────────────────────────────

        /// <summary>Applies the colour adjustments of a category to every entry of a palette, in place.</summary>
        /// <param name="palette">The palette to adjust.</param>
        /// <param name="type">The category whose adjustments are used: <see cref="ColorAdjustType.Bitmap"/>, <see cref="ColorAdjustType.Brush"/>, <see cref="ColorAdjustType.Pen"/> or <see cref="ColorAdjustType.Text"/>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="palette"/> is null.</exception>
        /// <exception cref="ArgumentException">The type is <see cref="ColorAdjustType.Default"/>, <see cref="ColorAdjustType.Any"/> or <see cref="ColorAdjustType.Count"/>.</exception>
        /// <remarks>A category with no settings of its own uses the default category's settings.</remarks>
        public void GetAdjustedPalette(ColorPalette palette, ColorAdjustType type)
        {
            if (palette == null) throw new ArgumentNullException(nameof(palette));
            if (_disposed || type < ColorAdjustType.Bitmap || type > ColorAdjustType.Text)
                throw new ArgumentException("Parameter is not valid.");
            var slot = Effective(type);
            var entries = palette.Entries;
            for (int i = 0; i < entries.Length; i++)
                entries[i] = Apply(slot, entries[i]);
        }

        // ── Clone / Dispose ──────────────────────────────────────────────────

        /// <summary>
        /// Creates an exact copy of this <see cref="ImageAttributes"/> object.
        /// </summary>
        /// <returns>A new <see cref="ImageAttributes"/> object that is a copy of this instance.</returns>
        public ImageAttributes Clone()
        {
            if (_disposed) throw new ArgumentException("Parameter is not valid.");
            var copy = new ImageAttributes
            {
                _wrapMode = _wrapMode,
                _clampColor = _clampColor,
                _clampArgbOnly = _clampArgbOnly,
                _wrapModeSet = _wrapModeSet,
            };
            for (int i = 0; i < SlotCount; i++) copy._slots[i] = _slots[i].Clone();
            return copy;
        }

        /// <summary>
        /// Releases all resources used by this <see cref="ImageAttributes"/>.
        /// </summary>
        public void Dispose() => _disposed = true;

        // ── Internal per-pixel colour adjustment ─────────────────────────────

        private Slot Effective(ColorAdjustType type)
        {
            var own = _slots[(int)type];
            return own.Active || type == ColorAdjustType.Default ? own : _slots[(int)ColorAdjustType.Default];
        }

        /// <summary>Adjusts a pixel of an image that is being drawn.</summary>
        internal Color ApplyToColor(Color c) => Apply(Effective(ColorAdjustType.Bitmap), c);

        private static Color Apply(Slot s, Color c)
        {
            if (s.NoOp) return c;

            // 1. Remap table: exact ARGB match.
            if (s.Remap != null)
            {
                int argb = c.ToArgb();
                foreach (var entry in s.Remap)
                    if (entry.OldColor.ToArgb() == argb) { c = entry.NewColor; break; }
            }

            // 2. Colour key: red, green and blue within the range make the pixel fully transparent.
            if (s.HasKey &&
                c.R >= s.KeyLow.R && c.R <= s.KeyHigh.R &&
                c.G >= s.KeyLow.G && c.G <= s.KeyHigh.G &&
                c.B >= s.KeyLow.B && c.B <= s.KeyHigh.B)
                return Color.FromArgb(0, 0, 0, 0);

            // 3. Colour matrix.
            if (s.Matrix != null)
            {
                bool gray = c.R == c.G && c.G == c.B;
                ColorMatrix? m = s.Matrix;
                if (gray)
                {
                    if (s.Flags == ColorMatrixFlag.SkipGrays) m = null;
                    else if (s.Flags == ColorMatrixFlag.AltGrays) m = s.GrayMatrix;
                }
                if (m != null) c = Multiply(m, c);
            }

            // 4. Gamma.
            if (s.HasGamma && s.Gamma != 1f)
            {
                double g = s.Gamma;
                c = Color.FromArgb(c.A,
                    GammaByte(c.R, g), GammaByte(c.G, g), GammaByte(c.B, g));
            }

            // 5. Threshold.
            if (s.HasThreshold)
            {
                float t = s.Threshold;
                // GDI+ keeps the cut-off in a byte, so values outside 0..1 wrap around modulo 256.
                float cut = t * 255f;
                if (!(cut >= 0f && cut <= 255f)) cut -= 256f * (float)Math.Floor(cut / 256f);
                c = Color.FromArgb(c.A, c.R >= cut ? 255 : 0, c.G >= cut ? 255 : 0, c.B >= cut ? 255 : 0);
            }

            return c;
        }

        private static Color Multiply(ColorMatrix m, Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, a = c.A / 255.0;
            double nr = r * m[0, 0] + g * m[1, 0] + b * m[2, 0] + a * m[3, 0] + m[4, 0];
            double ng = r * m[0, 1] + g * m[1, 1] + b * m[2, 1] + a * m[3, 1] + m[4, 1];
            double nb = r * m[0, 2] + g * m[1, 2] + b * m[2, 2] + a * m[3, 2] + m[4, 2];
            double na = r * m[0, 3] + g * m[1, 3] + b * m[2, 3] + a * m[3, 3] + m[4, 3];
            return Color.FromArgb(ClampByte(na * 255.0), ClampByte(nr * 255.0), ClampByte(ng * 255.0), ClampByte(nb * 255.0));
        }

        private static int GammaByte(int v, double gamma)
            => ClampByte(255.0 * Math.Pow(v / 255.0, gamma));

        private static int ClampByte(double v)
        {
            if (!(v > 0.0)) return 0;
            if (v >= 255.0) return 255;
            return (int)(v + 0.5);
        }

        private static ColorMatrix CloneMatrix(ColorMatrix source)
        {
            var copy = new ColorMatrix();
            for (int i = 0; i < 5; i++)
                for (int j = 0; j < 5; j++)
                    copy[i, j] = source[i, j];
            return copy;
        }

        private static ColorMap[] CloneMap(ColorMap[] source)
        {
            var copy = new ColorMap[source.Length];
            for (int i = 0; i < source.Length; i++)
                copy[i] = new ColorMap { OldColor = source[i].OldColor, NewColor = source[i].NewColor };
            return copy;
        }
    }
}
