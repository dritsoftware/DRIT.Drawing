using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.ImageTools;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// An ICC colour profile, read from the file an image came from (<see cref="Image.ColorProfile"/>), with just enough colour management to bring colours to
    /// sRGB: <see cref="ConvertToSrgb(Bitmap)"/> for the pixels of a bitmap and <see cref="ToSrgb(double[])"/> for the colours of any device space. This is not a
    /// colour-management system (no conversion between two arbitrary profiles, no output profiles, no gamut warnings). It converts <b>RGB matrix/TRC profiles</b>
    /// (sRGB, Adobe RGB, Display P3, ProPhoto RGB, the profiles of most cameras and monitors), <b>gray profiles with a tone curve</b> and <b>profiles built on lookup
    /// tables</b> (the <c>lut8</c>, <c>lut16</c> and <c>lutAToB</c> tags: CMYK and other printer profiles, scanner profiles, ICC v4 profiles) with any of the four
    /// <see cref="RenderingIntent">rendering intents</see>. A profile of another kind (device links, named colours, multi-process-element tags) can be read but not
    /// converted, and says so with <see cref="CanConvertToSrgb"/>. Colours outside the sRGB gamut are clipped.
    /// </summary>
    public sealed class ColorProfile
    {
        // The XYZ (D50) to linear sRGB matrix: the inverse of the D50-adapted sRGB colorants of ICC.
        private static readonly double[] XyzToSrgb =
        {
             3.1338561, -1.6168667, -0.4906146,
            -0.9787684,  1.9161415,  0.0334540,
             0.0719453, -0.2289914,  1.4052427,
        };

        private static readonly double[] D50 = { 0.9642, 1.0, 0.8249 };

        // The black of the ICC v4 perceptual reference medium (ICC.1:2010 section 6.3.1 / LittleCMS cmsPERCEPTUAL_BLACK).
        private static readonly double[] PerceptualBlack = { 0.00336, 0.0034731, 0.00287 };

        private readonly byte[] _data;
        private readonly Dictionary<string, (int Offset, int Size)> _tags = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        private readonly double[]? _matrix;     // device linear RGB to XYZ (D50), row-major; null for gray
        private readonly Func<double, double>[]? _curves;
        private readonly object _sync = new object();
        private readonly IccLut?[] _luts = new IccLut?[3];
        private readonly bool[] _lutRead = new bool[3];

        private ColorProfile(byte[] data)
        {
            _data = data;
            if (data.Length < 132 || data[36] != 'a' || data[37] != 'c' || data[38] != 's' || data[39] != 'p')
                throw new InvalidDataException("The data is not an ICC profile.");
            int declared = (int)IccBytes.U32(data, 0);
            if (declared < 132 || declared > data.Length)
                throw new InvalidDataException("The size in the ICC profile header is wrong.");

            MajorVersion = data[8];
            ProfileClass = IccBytes.Sig(data, 12);
            DataColorSpace = IccBytes.Sig(data, 16).TrimEnd();
            ConnectionSpace = IccBytes.Sig(data, 20).TrimEnd();

            long count = IccBytes.U32(data, 128);
            if (count > 1000 || 132 + count * 12 > data.Length)
                throw new InvalidDataException("The ICC tag table is damaged.");
            for (int i = 0; i < count; i++)
            {
                int e = 132 + i * 12;
                long offset = IccBytes.U32(data, e + 4), size = IccBytes.U32(data, e + 8);
                if (offset < 0 || size < 0 || offset + size > data.Length) continue;
                _tags[IccBytes.Sig(data, e)] = ((int)offset, (int)size);
            }

            Description = ReadDescription() ?? string.Empty;
            (_matrix, _curves) = ReadConversion();
        }

        /// <summary>Reads a profile from its bytes.</summary>
        /// <param name="data">The contents of an <c>.icc</c> / <c>.icm</c> file, or the profile embedded in an image.</param>
        /// <returns>The profile.</returns>
        /// <exception cref="InvalidDataException">The data is not an ICC profile.</exception>
        public static ColorProfile FromBytes(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            return new ColorProfile((byte[])data.Clone());
        }

        /// <summary>A copy of the bytes of the profile.</summary>
        /// <returns>The profile as it can be written to a file.</returns>
        public byte[] GetData() => (byte[])_data.Clone();

        /// <summary>The ICC major version of the profile (2 or 4).</summary>
        public int MajorVersion { get; }

        /// <summary>The class of the profile: <c>mntr</c> (display), <c>scnr</c> (input), <c>prtr</c> (output), <c>spac</c> (colour space), ...</summary>
        public string ProfileClass { get; }

        /// <summary>The colour space of the pixels: <c>RGB</c>, <c>GRAY</c>, <c>CMYK</c>, ...</summary>
        public string DataColorSpace { get; }

        /// <summary>The profile connection space: <c>XYZ</c> or <c>Lab</c>.</summary>
        public string ConnectionSpace { get; }

        /// <summary>The description of the profile as its author wrote it (for example <c>sRGB IEC61966-2.1</c>), or an empty string.</summary>
        public string Description { get; }

        /// <summary>
        /// The number of channels of a colour in the device space of the profile: 1 for <c>GRAY</c>, 3 for <c>RGB</c>, 4 for <c>CMYK</c> and so on; 0 for a colour space
        /// this class does not know.
        /// </summary>
        public int ChannelCount
        {
            get
            {
                switch (DataColorSpace)
                {
                    case "GRAY": return 1;
                    case "RGB": case "CMY": case "Lab": case "Luv": case "YCbCr": case "XYZ": case "Yxy": case "HSV": case "HLS": return 3;
                    case "CMYK": return 4;
                }

                if (DataColorSpace.Length == 4 && DataColorSpace.EndsWith("CLR", StringComparison.Ordinal))
                {
                    int n = Uri.IsHexDigit(DataColorSpace[0]) ? System.Convert.ToInt32(DataColorSpace.Substring(0, 1), 16) : 0;
                    return n >= 2 ? n : 0;
                }

                return 0;
            }
        }

        /// <summary>
        /// Whether the colours of the profile can be converted to sRGB (<see cref="ToSrgb(double[])"/>): an RGB matrix/TRC profile, a gray profile with a tone curve, or a
        /// profile with a lookup-table description (<c>A2B0</c>, <c>A2B1</c> or <c>A2B2</c>) of a kind this class reads. The pixels of a bitmap can be converted
        /// (<see cref="ConvertToSrgb(Bitmap)"/>) when that is so and the profile is an RGB or gray one.
        /// </summary>
        public bool CanConvertToSrgb => _curves != null || GetLut(0) != null || GetLut(1) != null || GetLut(2) != null;

        /// <summary>
        /// Whether the profile describes sRGB itself (the colorants and the tone curve are those of sRGB within the precision of a profile), so that converting does nothing.
        /// </summary>
        public bool IsSrgb
        {
            get
            {
                if (_matrix == null || _curves == null || _curves.Length != 3) return false;
                double[] srgb = { 0.4360747, 0.3850649, 0.1430804, 0.2225045, 0.7168786, 0.0606169, 0.0139322, 0.0971045, 0.7141733 };
                for (int i = 0; i < 9; i++)
                    if (Math.Abs(_matrix[i] - srgb[i]) > 0.004) return false;
                foreach (var curve in _curves)
                    foreach (double v in new[] { 0.05, 0.25, 0.5, 0.75, 0.95 })
                        if (Math.Abs(curve(v) - SrgbDecode(v)) > 0.006) return false;
                return true;
            }
        }

        /// <summary>
        /// Converts the pixels of a bitmap from this profile to sRGB (relative colorimetric intent, no black point compensation) and returns them as a new
        /// 32-bit bitmap without a profile; alpha is kept. Colours outside the sRGB gamut are clipped. A bitmap whose profile is sRGB already is copied unchanged.
        /// </summary>
        /// <param name="source">The bitmap whose pixel values are in this profile's colour space.</param>
        /// <returns>A new bitmap.</returns>
        /// <exception cref="NotSupportedException">The profile cannot be converted (see <see cref="CanConvertToSrgb"/>), or its colour space is not RGB or gray: the pixels of a bitmap are RGB, use <see cref="ToSrgb(double[])"/> for CMYK and other spaces.</exception>
        public Bitmap ConvertToSrgb(Bitmap source) => ConvertToSrgb(source, RenderingIntent.RelativeColorimetric);

        /// <summary>
        /// Converts the pixels of a bitmap from this profile to sRGB with the given rendering intent and returns them as a new 32-bit bitmap without a profile; alpha is
        /// kept. Colours outside the sRGB gamut are clipped. For a profile built on lookup tables the intent chooses the table (<c>A2B0</c>, <c>A2B1</c>, <c>A2B2</c>; the
        /// perceptual one when the profile has none for the intent) and an ICC v4 profile's perceptual and saturation renderings are taken to the black of sRGB; for
        /// <see cref="RenderingIntent.AbsoluteColorimetric"/> the white of the source medium (the <c>wtpt</c> tag) is kept.
        /// </summary>
        /// <param name="source">The bitmap whose pixel values are in this profile's colour space.</param>
        /// <param name="intent">The rendering intent.</param>
        /// <returns>A new bitmap.</returns>
        /// <exception cref="NotSupportedException">The profile cannot be converted (see <see cref="CanConvertToSrgb"/>), or its colour space is not RGB or gray: the pixels of a bitmap are RGB, use <see cref="ToSrgb(double[], RenderingIntent)"/> for CMYK and other spaces.</exception>
        public Bitmap ConvertToSrgb(Bitmap source, RenderingIntent intent)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            CheckIntent(intent);
            IccLut? lut = SelectLut(intent);
            if (lut == null && _curves == null)
                throw new NotSupportedException("This profile (" + DataColorSpace + ", " + ConnectionSpace + ") has no matrix/TRC description and no lookup table this class reads.");
            if (DataColorSpace != "RGB" && DataColorSpace != "GRAY")
                throw new NotSupportedException("The pixels of a bitmap are RGB, but this profile is for " + DataColorSpace + " colours; convert them with ToSrgb.");

            byte[] pixels = BitmapComparer.ReadArgb(source);
            if (lut != null)
                ConvertWithLut(pixels, lut, intent);
            else if (!IsSrgb)
                Convert(pixels, intent == RenderingIntent.AbsoluteColorimetric ? AbsoluteScale() : null);

            var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            BitmapComparer.WriteArgb(result, pixels);
            result.SetResolution(source.HorizontalResolution, source.VerticalResolution);
            return result;
        }

        /// <summary>One colour of this profile's device space as sRGB, with the relative colorimetric intent.</summary>
        /// <param name="components">The value of each channel, 0 to 1 (<see cref="ChannelCount"/> of them). For CMYK, 1 is full ink: 0.5 for 50 per cent. Values outside 0 to 1 are clamped.</param>
        /// <returns>The colour, opaque.</returns>
        /// <exception cref="NotSupportedException">The profile cannot be converted; see <see cref="CanConvertToSrgb"/>.</exception>
        /// <exception cref="ArgumentException">The number of components is not <see cref="ChannelCount"/>.</exception>
        public Color ToSrgb(double[] components) => ToSrgb(components, RenderingIntent.RelativeColorimetric);

        /// <summary>One colour of this profile's device space as sRGB, with the given rendering intent.</summary>
        /// <param name="components">The value of each channel, 0 to 1 (<see cref="ChannelCount"/> of them). For CMYK, 1 is full ink: 0.5 for 50 per cent. Values outside 0 to 1 are clamped.</param>
        /// <param name="intent">The rendering intent.</param>
        /// <returns>The colour, opaque.</returns>
        /// <exception cref="NotSupportedException">The profile cannot be converted; see <see cref="CanConvertToSrgb"/>.</exception>
        /// <exception cref="ArgumentException">The number of components is not <see cref="ChannelCount"/>.</exception>
        public Color ToSrgb(double[] components, RenderingIntent intent)
        {
            if (components == null) throw new ArgumentNullException(nameof(components));
            CheckIntent(intent);
            Converter converter = CreateConverter(intent);
            if (components.Length != converter.Channels)
                throw new ArgumentException("This profile has " + converter.Channels + " channels, not " + components.Length + ".", nameof(components));
            var rgb = new byte[3];
            converter.Convert(components, rgb, 0);
            return Color.FromArgb(255, rgb[0], rgb[1], rgb[2]);
        }

        /// <summary>Many colours of this profile's device space as sRGB, from 8-bit samples.</summary>
        /// <param name="samples">The channels of each colour one after another (<see cref="ChannelCount"/> bytes a colour); 255 is full value, for CMYK full ink.</param>
        /// <param name="intent">The rendering intent.</param>
        /// <returns>Three bytes (red, green, blue) for each colour.</returns>
        /// <exception cref="NotSupportedException">The profile cannot be converted; see <see cref="CanConvertToSrgb"/>.</exception>
        /// <exception cref="ArgumentException">The length of <paramref name="samples"/> is not a multiple of <see cref="ChannelCount"/>.</exception>
        public byte[] ConvertSamplesToSrgb(byte[] samples, RenderingIntent intent)
        {
            if (samples == null) throw new ArgumentNullException(nameof(samples));
            CheckIntent(intent);
            Converter converter = CreateConverter(intent);
            int channels = converter.Channels;
            if (samples.Length % channels != 0)
                throw new ArgumentException("The length of the samples is not a multiple of the " + channels + " channels of this profile.", nameof(samples));

            int count = samples.Length / channels;
            var result = new byte[count * 3];
            var device = new double[channels];
            var previous = new byte[channels];
            bool havePrevious = false;
            for (int i = 0; i < count; i++)
            {
                bool same = havePrevious;
                for (int c = 0; c < channels; c++)
                {
                    if (same && samples[i * channels + c] != previous[c]) same = false;
                }

                if (same)
                {
                    Buffer.BlockCopy(result, (i - 1) * 3, result, i * 3, 3);
                    continue;
                }

                for (int c = 0; c < channels; c++)
                {
                    previous[c] = samples[i * channels + c];
                    device[c] = previous[c] / 255.0;
                }
                havePrevious = true;
                converter.Convert(device, result, i * 3);
            }

            return result;
        }

        private static void CheckIntent(RenderingIntent intent)
        {
            if (intent < RenderingIntent.Perceptual || intent > RenderingIntent.AbsoluteColorimetric)
                throw new ArgumentOutOfRangeException(nameof(intent));
        }

        private const int EncodeSteps = 16384;
        private static readonly byte[] EncodeTable = BuildEncodeTable();

        private static byte[] BuildEncodeTable()
        {
            var table = new byte[EncodeSteps + 1];
            for (int i = 0; i <= EncodeSteps; i++)
                table[i] = (byte)Math.Round(Math.Max(0, Math.Min(1, SrgbEncode(i / (double)EncodeSteps))) * 255);
            return table;
        }

        private static byte Encode(double linear)
            => EncodeTable[linear <= 0 ? 0 : linear >= 1 ? EncodeSteps : (int)(linear * EncodeSteps + 0.5)];

        private static void XyzToRgb(double[] xyz, byte[] rgb, int offset)
        {
            rgb[offset] = Encode(XyzToSrgb[0] * xyz[0] + XyzToSrgb[1] * xyz[1] + XyzToSrgb[2] * xyz[2]);
            rgb[offset + 1] = Encode(XyzToSrgb[3] * xyz[0] + XyzToSrgb[4] * xyz[1] + XyzToSrgb[5] * xyz[2]);
            rgb[offset + 2] = Encode(XyzToSrgb[6] * xyz[0] + XyzToSrgb[7] * xyz[1] + XyzToSrgb[8] * xyz[2]);
        }

        // ── Conversion ───────────────────────────────────────────────────────────

        /// <summary>The matrix/TRC and gray profiles on a bitmap, with the tone curves tabulated over the 256 input levels.</summary>
        private void Convert(byte[] bgra, double[]? scale)
        {
            var lin = new double[_curves!.Length][];
            for (int c = 0; c < lin.Length; c++)
            {
                lin[c] = new double[256];
                for (int v = 0; v < 256; v++) lin[c][v] = Math.Max(0, Math.Min(1, _curves[c](v / 255.0)));
            }

            if (_matrix == null)
            {
                if (scale == null)
                {
                    // gray: the tone curve gives luminance Y of the D50 white, which is the same Y in sRGB
                    for (int i = 0; i < bgra.Length; i += 4)
                    {
                        byte g = Encode(lin[0][bgra[i + 2]]);
                        bgra[i] = bgra[i + 1] = bgra[i + 2] = g;
                    }
                    return;
                }

                var levels = new byte[256 * 3];
                var xyz = new double[3];
                for (int v = 0; v < 256; v++)
                {
                    for (int k = 0; k < 3; k++) xyz[k] = lin[0][v] * D50[k] * scale[k];
                    XyzToRgb(xyz, levels, v * 3);
                }
                for (int i = 0; i < bgra.Length; i += 4)
                {
                    int v = bgra[i + 2];
                    bgra[i + 2] = levels[v * 3];
                    bgra[i + 1] = levels[v * 3 + 1];
                    bgra[i] = levels[v * 3 + 2];
                }
                return;
            }

            // device linear RGB -> XYZ -> linear sRGB in one matrix
            var m = new double[9];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    double s0 = scale == null ? 1 : scale[0], s1 = scale == null ? 1 : scale[1], s2 = scale == null ? 1 : scale[2];
                    m[r * 3 + c] = XyzToSrgb[r * 3] * s0 * _matrix[c] + XyzToSrgb[r * 3 + 1] * s1 * _matrix[3 + c] + XyzToSrgb[r * 3 + 2] * s2 * _matrix[6 + c];
                }

            for (int i = 0; i < bgra.Length; i += 4)
            {
                double r = lin[0][bgra[i + 2]], g = lin[1][bgra[i + 1]], b = lin[2][bgra[i]];
                bgra[i + 2] = Encode(m[0] * r + m[1] * g + m[2] * b);
                bgra[i + 1] = Encode(m[3] * r + m[4] * g + m[5] * b);
                bgra[i] = Encode(m[6] * r + m[7] * g + m[8] * b);
            }
        }

        private void ConvertWithLut(byte[] bgra, IccLut lut, RenderingIntent intent)
        {
            Converter converter = new LutConverter(this, lut, intent);
            var device = new double[lut.InputChannels];
            var rgb = new byte[3];
            int previous = -1;
            byte lastR = 0, lastG = 0, lastB = 0;
            for (int i = 0; i < bgra.Length; i += 4)
            {
                int key = bgra[i + 2] << 16 | bgra[i + 1] << 8 | bgra[i];
                if (key != previous)
                {
                    if (device.Length == 1)
                    {
                        device[0] = bgra[i + 2] / 255.0;
                    }
                    else
                    {
                        device[0] = bgra[i + 2] / 255.0;
                        device[1] = bgra[i + 1] / 255.0;
                        device[2] = bgra[i] / 255.0;
                    }
                    converter.Convert(device, rgb, 0);
                    previous = key;
                    lastR = rgb[0]; lastG = rgb[1]; lastB = rgb[2];
                }

                bgra[i + 2] = lastR;
                bgra[i + 1] = lastG;
                bgra[i] = lastB;
            }
        }

        private abstract class Converter
        {
            public abstract int Channels { get; }

            /// <summary>Device values 0..1 to three sRGB bytes at <paramref name="offset"/>.</summary>
            public abstract void Convert(double[] device, byte[] rgb, int offset);
        }

        private Converter CreateConverter(RenderingIntent intent)
        {
            IccLut? lut = SelectLut(intent);
            if (lut != null) return new LutConverter(this, lut, intent);
            if (_curves != null) return new MatrixConverter(this, intent);
            throw new NotSupportedException("This profile (" + DataColorSpace + ", " + ConnectionSpace + ") has no matrix/TRC description and no lookup table this class reads.");
        }

        private sealed class MatrixConverter : Converter
        {
            private readonly ColorProfile _p;
            private readonly double[]? _scale;
            private readonly double[] _xyz = new double[3];

            public MatrixConverter(ColorProfile profile, RenderingIntent intent)
            {
                _p = profile;
                _scale = intent == RenderingIntent.AbsoluteColorimetric ? profile.AbsoluteScale() : null;
            }

            public override int Channels => _p._curves!.Length;

            public override void Convert(double[] device, byte[] rgb, int offset)
            {
                Func<double, double>[] curves = _p._curves!;
                if (_p._matrix == null)
                {
                    double y = Math.Max(0, Math.Min(1, curves[0](Math.Max(0, Math.Min(1, device[0])))));
                    for (int k = 0; k < 3; k++) _xyz[k] = y * D50[k];
                }
                else
                {
                    double r = Linear(curves[0], device[0]), g = Linear(curves[1], device[1]), b = Linear(curves[2], device[2]);
                    double[] m = _p._matrix;
                    _xyz[0] = m[0] * r + m[1] * g + m[2] * b;
                    _xyz[1] = m[3] * r + m[4] * g + m[5] * b;
                    _xyz[2] = m[6] * r + m[7] * g + m[8] * b;
                }

                if (_scale != null)
                    for (int k = 0; k < 3; k++) _xyz[k] *= _scale[k];
                XyzToRgb(_xyz, rgb, offset);
            }

            private static double Linear(Func<double, double> curve, double v) => Math.Max(0, Math.Min(1, curve(Math.Max(0, Math.Min(1, v)))));
        }

        private sealed class LutConverter : Converter
        {
            private readonly IccLut.Evaluator _evaluator;
            private readonly int _channels;
            private readonly bool _lab;
            private readonly bool _blackPointCompensation;
            private readonly double[]? _scale;
            private readonly double[] _pcs = new double[3];
            private readonly double[] _xyz = new double[3];

            public LutConverter(ColorProfile profile, IccLut lut, RenderingIntent intent)
            {
                _evaluator = lut.CreateEvaluator();
                _channels = lut.InputChannels;
                _lab = lut.IsLab;
                // an ICC v4 profile's perceptual and saturation renderings have the black of the reference medium, which is taken to the black of sRGB
                _blackPointCompensation = profile.MajorVersion >= 4 && (intent == RenderingIntent.Perceptual || intent == RenderingIntent.Saturation);
                _scale = intent == RenderingIntent.AbsoluteColorimetric ? profile.AbsoluteScale() : null;
            }

            public override int Channels => _channels;

            public override void Convert(double[] device, byte[] rgb, int offset)
            {
                _evaluator.Evaluate(device, _pcs);
                if (_lab) LabToXyz(_pcs, _xyz); else Array.Copy(_pcs, _xyz, 3);

                if (_blackPointCompensation)
                {
                    for (int k = 0; k < 3; k++)
                        _xyz[k] = D50[k] * (_xyz[k] - PerceptualBlack[k]) / (D50[k] - PerceptualBlack[k]);
                }
                else if (_scale != null)
                {
                    for (int k = 0; k < 3; k++) _xyz[k] *= _scale[k];
                }

                XyzToRgb(_xyz, rgb, offset);
            }
        }

        private static void LabToXyz(double[] lab, double[] xyz)
        {
            double fy = (lab[0] + 16) / 116, fx = fy + lab[1] / 500, fz = fy - lab[2] / 200;
            xyz[0] = D50[0] * FInverse(fx);
            xyz[1] = D50[1] * FInverse(fy);
            xyz[2] = D50[2] * FInverse(fz);
        }

        private static double FInverse(double t)
        {
            const double delta = 6.0 / 29;
            return t > delta ? t * t * t : 3 * delta * delta * (t - 4.0 / 29);
        }

        /// <summary>
        /// The factor, per XYZ component, that turns the PCS values of a profile (relative to the D50 white) into values relative to the white of its medium, for the
        /// absolute colorimetric intent; null when the white of the medium is D50. In an ICC v4 profile the <c>wtpt</c> tag is already relative to the D50 of the PCS (the
        /// <c>chad</c> tag only says how the colours were adapted), so it is used as it is; in a v2 profile it is the white of the medium and is adapted by the <c>chad</c>
        /// tag when there is one; a v2 display profile without one is taken to be adapted already, as LittleCMS does.
        /// </summary>
        private double[]? AbsoluteScale()
        {
            double[]? white = _tags.ContainsKey("wtpt") ? Xyz("wtpt") : null;
            if (white == null) return null;

            double[] adapted = white;
            if (MajorVersion >= 4)
            {
                // wtpt is in PCS terms already: a v4 sRGB profile (D50 white, chad from D65) keeps its white
            }
            else if (_tags.TryGetValue("chad", out var chad) && chad.Size >= 44 && IccBytes.Sig(_data, chad.Offset) == "sf32")
            {
                var m = new double[9];
                for (int i = 0; i < 9; i++) m[i] = IccBytes.S15(_data, chad.Offset + 8 + i * 4);
                adapted = new[]
                {
                    m[0] * white[0] + m[1] * white[1] + m[2] * white[2],
                    m[3] * white[0] + m[4] * white[1] + m[5] * white[2],
                    m[6] * white[0] + m[7] * white[1] + m[8] * white[2],
                };
            }
            else if (ProfileClass == "mntr")
            {
                return null;
            }

            var scale = new double[3];
            bool identity = true;
            for (int k = 0; k < 3; k++)
            {
                scale[k] = adapted[k] / D50[k];
                if (Math.Abs(scale[k] - 1) > 1e-6) identity = false;
            }
            return identity ? null : scale;
        }

        // ── sRGB transfer function ───────────────────────────────────────────────

        private static double SrgbDecode(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

        private static double SrgbEncode(double v) => v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;

        // ── Parsing ──────────────────────────────────────────────────────────────

        private static readonly string[] LutTags = { "A2B0", "A2B1", "A2B2" };

        /// <summary>The table for an intent: the profile's own for it, else the perceptual one (LittleCMS does the same). Null when the profile has no readable table.</summary>
        private IccLut? SelectLut(RenderingIntent intent)
        {
            int index = intent == RenderingIntent.Saturation ? 2 : intent == RenderingIntent.Perceptual ? 0 : 1;
            if (!_tags.ContainsKey(LutTags[index])) index = 0;
            return GetLut(index);
        }

        private IccLut? GetLut(int index)
        {
            lock (_sync)
            {
                if (!_lutRead[index])
                {
                    _lutRead[index] = true;
                    if (_tags.TryGetValue(LutTags[index], out var tag))
                    {
                        int channels = ChannelCount;
                        _luts[index] = channels == 0 ? null : IccLut.TryRead(_data, tag.Offset, tag.Size, ConnectionSpace, channels);
                    }
                }
                return _luts[index];
            }
        }

        private (double[]?, Func<double, double>[]?) ReadConversion()
        {
            if (ConnectionSpace != "XYZ") return (null, null);
            if (DataColorSpace == "RGB" && _tags.ContainsKey("rXYZ") && _tags.ContainsKey("gXYZ") && _tags.ContainsKey("bXYZ")
                && _tags.ContainsKey("rTRC") && _tags.ContainsKey("gTRC") && _tags.ContainsKey("bTRC"))
            {
                double[]? r = Xyz("rXYZ"), g = Xyz("gXYZ"), b = Xyz("bXYZ");
                Func<double, double>? cr = Curve("rTRC"), cg = Curve("gTRC"), cb = Curve("bTRC");
                if (r == null || g == null || b == null || cr == null || cg == null || cb == null) return (null, null);
                // the columns of the matrix are the colorants
                return (new[] { r[0], g[0], b[0], r[1], g[1], b[1], r[2], g[2], b[2] }, new[] { cr, cg, cb });
            }
            if (DataColorSpace == "GRAY" && _tags.ContainsKey("kTRC"))
            {
                Func<double, double>? k = Curve("kTRC");
                return k == null ? (null, null) : (null, new[] { k });
            }
            return (null, null);
        }

        private double[]? Xyz(string tag)
        {
            var (offset, size) = _tags[tag];
            if (size < 20 || IccBytes.Sig(_data, offset) != "XYZ ") return null;
            return new[] { IccBytes.S15(_data, offset + 8), IccBytes.S15(_data, offset + 12), IccBytes.S15(_data, offset + 16) };
        }

        private Func<double, double>? Curve(string tag)
        {
            var (offset, size) = _tags[tag];
            return IccCurves.Read(_data, offset, offset + size, out _);
        }

        private string? ReadDescription()
        {
            if (!_tags.TryGetValue("desc", out var tag) || tag.Size < 12) return null;
            string type = IccBytes.Sig(_data, tag.Offset);
            try
            {
                if (type == "desc")
                {
                    int length = (int)IccBytes.U32(_data, tag.Offset + 8);
                    if (length < 1 || 12 + length > tag.Size) return null;
                    return Encoding.ASCII.GetString(_data, tag.Offset + 12, length).TrimEnd('\0');
                }
                if (type == "mluc" && tag.Size >= 28)
                {
                    int length = (int)IccBytes.U32(_data, tag.Offset + 20), at = (int)IccBytes.U32(_data, tag.Offset + 24);
                    if (at + length > tag.Size) return null;
                    return Encoding.BigEndianUnicode.GetString(_data, tag.Offset + at, length).TrimEnd('\0');
                }
            }
            catch (ArgumentException) { }
            return null;
        }

        /// <inheritdoc/>
        public override string ToString() => string.IsNullOrEmpty(Description) ? DataColorSpace + " profile" : Description;
    }
}
