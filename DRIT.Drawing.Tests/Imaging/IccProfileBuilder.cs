using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DRIT.Drawing.Tests.Imaging;

/// <summary>Builds small ICC v2 profiles in code: matrix/TRC RGB profiles and gray profiles.</summary>
internal static class IccProfileBuilder
{
    private static byte[] S15(double v) { int f = (int)Math.Round(v * 65536); return new[] { (byte)(f >> 24), (byte)(f >> 16), (byte)(f >> 8), (byte)f }; }
    private static byte[] U32(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

    public static byte[] Xyz(double x, double y, double z) => Encoding.ASCII.GetBytes("XYZ \0\0\0\0").Concat(S15(x)).Concat(S15(y)).Concat(S15(z)).ToArray();

    public static byte[] Gamma(double g)
    {
        int fixed88 = (int)Math.Round(g * 256);
        return Encoding.ASCII.GetBytes("curv\0\0\0\0").Concat(U32(1)).Concat(new[] { (byte)(fixed88 >> 8), (byte)fixed88, (byte)0, (byte)0 }).ToArray();
    }

    public static byte[] Table(Func<double, double> f, int n)
    {
        var bytes = Encoding.ASCII.GetBytes("curv\0\0\0\0").Concat(U32((uint)n)).ToList();
        for (int i = 0; i < n; i++) { int v = (int)Math.Round(Math.Max(0, Math.Min(1, f(i / (double)(n - 1)))) * 65535); bytes.Add((byte)(v >> 8)); bytes.Add((byte)v); }
        return bytes.ToArray();
    }

    /// <summary>The parametric curve of type 3 (the form of sRGB): Y = (aX+b)^g for X >= d, else cX.</summary>
    public static byte[] Parametric3(double g, double a, double b, double c, double d)
        => Encoding.ASCII.GetBytes("para").Concat(new byte[] { 0, 0, 0, 0, 0, 3, 0, 0 }).Concat(new[] { g, a, b, c, d }.SelectMany(S15)).ToArray();

    public static byte[] Text(string description)
    {
        byte[] ascii = Encoding.ASCII.GetBytes(description + "\0");
        return Encoding.ASCII.GetBytes("desc\0\0\0\0").Concat(U32((uint)ascii.Length)).Concat(ascii).Concat(new byte[4 + 4 + 2 + 1 + 67]).ToArray();
    }

    public static byte[] Build(string colorSpace, IEnumerable<(string Tag, byte[] Data)> tags, string profileClass = "mntr", string pcs = "XYZ", int major = 2)
    {
        var list = tags.ToList();
        int tableSize = 4 + 12 * list.Count;
        var body = new List<byte>();
        var table = new List<byte>(U32((uint)list.Count));
        int offset = 128 + tableSize;
        foreach (var (tag, data) in list)
        {
            table.AddRange(Encoding.ASCII.GetBytes(tag)); table.AddRange(U32((uint)(offset + body.Count))); table.AddRange(U32((uint)data.Length));
            body.AddRange(data); while (body.Count % 4 != 0) body.Add(0);
        }
        var header = new byte[128];
        Array.Copy(U32((uint)(128 + tableSize + body.Count)), header, 4);
        header[8] = (byte)major; header[9] = (byte)(major >= 4 ? 0x30 : 0x20);
        Array.Copy(Encoding.ASCII.GetBytes(profileClass), 0, header, 12, 4);
        Array.Copy(Encoding.ASCII.GetBytes(colorSpace.PadRight(4)), 0, header, 16, 4);
        Array.Copy(Encoding.ASCII.GetBytes(pcs.PadRight(4)), 0, header, 20, 4);
        Array.Copy(Encoding.ASCII.GetBytes("acsp"), 0, header, 36, 4);
        Array.Copy(S15(0.9642), 0, header, 68, 4); Array.Copy(S15(1.0), 0, header, 72, 4); Array.Copy(S15(0.8249), 0, header, 76, 4); // the D50 illuminant
        return header.Concat(table).Concat(body).ToArray();
    }

    private static readonly (string, byte[]) White = ("wtpt", Xyz(0.9642, 1.0, 0.8249));

    public static byte[] Matrix(string name, (double X, double Y, double Z) r, (double X, double Y, double Z) g, (double X, double Y, double Z) b, byte[] curve,
        string profileClass = "mntr", (double X, double Y, double Z)? white = null)
        => Build("RGB", new[]
        {
            ("desc", Text(name)), white == null ? White : ("wtpt", Xyz(white.Value.X, white.Value.Y, white.Value.Z)),
            ("rXYZ", Xyz(r.X, r.Y, r.Z)), ("gXYZ", Xyz(g.X, g.Y, g.Z)), ("bXYZ", Xyz(b.X, b.Y, b.Z)),
            ("rTRC", curve), ("gTRC", curve), ("bTRC", curve),
        }, profileClass);

    /// <summary>An input (scanner) matrix profile whose medium white is not D50, for the absolute colorimetric intent.</summary>
    public static byte[] ScannerMatrixTinted() => Matrix("Test scanner matrix, tinted white", (0.60974, 0.31111, 0.01947), (0.20528, 0.62567, 0.06087), (0.14919, 0.06322, 0.74457), Gamma(2.2),
        "scnr", (0.9300, 0.9800, 0.8000));

    /// <summary>
    /// A version 4 sRGB display profile as LittleCMS writes it: the white point tag is the D50 of the PCS and a <c>chad</c> tag adapts the D65 of the display to it.
    /// </summary>
    public static byte[] SrgbV4WithAdaptation()
    {
        double[] bradford = { 1.047886, 0.022919, -0.050216, 0.029582, 0.990484, -0.017079, -0.009252, 0.015073, 0.751678 };
        byte[] chad = Encoding.ASCII.GetBytes("sf32\0\0\0\0").Concat(bradford.SelectMany(S15)).ToArray();
        return Build("RGB", new[]
        {
            ("desc", Text("Test sRGB v4")), White,
            ("rXYZ", Xyz(0.4360747, 0.2225045, 0.0139322)), ("gXYZ", Xyz(0.3850649, 0.7168786, 0.0971045)), ("bXYZ", Xyz(0.1430804, 0.0606169, 0.7141733)),
            ("rTRC", Gamma(2.2)), ("gTRC", Gamma(2.2)), ("bTRC", Gamma(2.2)), ("chad", chad),
        }, "mntr", "XYZ", 4);
    }

    public static byte[] AdobeRgb() => Matrix("Test Adobe RGB (gamma 2.2)", (0.60974, 0.31111, 0.01947), (0.20528, 0.62567, 0.06087), (0.14919, 0.06322, 0.74457), Gamma(2.19921875));

    public static byte[] DisplayP3() => Matrix("Test Display P3", (0.51512, 0.24120, -0.00105), (0.29198, 0.69225, 0.04189), (0.1571, 0.06657, 0.78407),
        Parametric3(2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045));

    public static byte[] Srgb() => Matrix("Test sRGB", (0.4360747, 0.2225045, 0.0139322), (0.3850649, 0.7168786, 0.0971045), (0.1430804, 0.0606169, 0.7141733),
        Table(v => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4), 1024));

    public static byte[] ProPhotoTable() => Matrix("Test ProPhoto (table)", (0.7977, 0.2880, 0.0), (0.1352, 0.7119, 0.0), (0.0313, 0.0001, 0.8249), Table(v => Math.Pow(v, 1.8), 256));

    public static byte[] Gray22() => Build("GRAY", new[] { ("desc", Text("Test gray 2.2")), White, ("kTRC", Gamma(2.2)) });

    public static byte[] Cmyk() => Build("CMYK", new[] { ("desc", Text("Test CMYK")), White }, "prtr");

    // ── Lookup-table profiles ────────────────────────────────────────────────

    private static byte[] U16(int v) => new[] { (byte)(v >> 8), (byte)v };

    /// <summary>L*a*b* in the legacy 16-bit encoding of lut16Type: L 0..100 is 0..0xFF00, a and b -128..127.996 are 0..0xFFFF.</summary>
    public static int[] LabLegacy16(double l, double a, double b)
        => new[] { Clamp16(l / 100 * 65280), Clamp16((a + 128) * 256), Clamp16((b + 128) * 256) };

    private static int Clamp16(double v) => (int)Math.Max(0, Math.Min(65535, Math.Round(v)));

    private static int Clamp8(double v) => (int)Math.Max(0, Math.Min(255, Math.Round(v)));

    /// <summary>
    /// A lut16Type (mft2) tag: input tables, a table of <paramref name="grid"/> points a side with the PCS value of every grid point, output tables. <paramref name="inputCurve"/>
    /// is applied to each device channel before the table (so the table is sampled in its own coordinates); <paramref name="model"/> gives the PCS value (L*a*b* or XYZ) of the
    /// coordinates of a grid point.
    /// </summary>
    public static byte[] Lut16(int inputs, int grid, Func<double[], double[]> model, bool labPcs, Func<double, double>? inputCurve = null)
    {
        inputCurve ??= v => v;
        var tag = new List<byte>(Encoding.ASCII.GetBytes("mft2\0\0\0\0"));
        tag.AddRange(new byte[] { (byte)inputs, 3, (byte)grid, 0 });
        foreach (double m in new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) tag.AddRange(S15(m));
        const int entries = 256;
        tag.AddRange(U16(entries)); tag.AddRange(U16(entries));
        for (int c = 0; c < inputs; c++)
            for (int i = 0; i < entries; i++) tag.AddRange(U16(Clamp16(inputCurve(i / (double)(entries - 1)) * 65535)));
        foreach (double[] point in GridPoints(inputs, grid))
        {
            double[] pcs = model(point);
            int[] encoded = labPcs ? LabLegacy16(pcs[0], pcs[1], pcs[2]) : new[] { Clamp16(pcs[0] * 32768), Clamp16(pcs[1] * 32768), Clamp16(pcs[2] * 32768) };
            foreach (int v in encoded) tag.AddRange(U16(v));
        }
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < entries; i++) tag.AddRange(U16(Clamp16(i / (double)(entries - 1) * 65535)));
        return tag.ToArray();
    }

    /// <summary>A lut8Type (mft1) tag with L*a*b* output (8-bit legacy encoding: L 0..100 is 0..255, a and b are offset by 128).</summary>
    public static byte[] Lut8(int inputs, int grid, Func<double[], double[]> model, Func<double, double>? inputCurve = null)
    {
        inputCurve ??= v => v;
        var tag = new List<byte>(Encoding.ASCII.GetBytes("mft1\0\0\0\0"));
        tag.AddRange(new byte[] { (byte)inputs, 3, (byte)grid, 0 });
        foreach (double m in new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) tag.AddRange(S15(m));
        for (int c = 0; c < inputs; c++)
            for (int i = 0; i < 256; i++) tag.Add((byte)Clamp8(inputCurve(i / 255.0) * 255));
        foreach (double[] point in GridPoints(inputs, grid))
        {
            double[] lab = model(point);
            tag.Add((byte)Clamp8(lab[0] / 100 * 255)); tag.Add((byte)Clamp8(lab[1] + 128)); tag.Add((byte)Clamp8(lab[2] + 128));
        }
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < 256; i++) tag.Add((byte)i);
        return tag.ToArray();
    }

    /// <summary>The coordinates (0..1 each) of the points of a grid, the first channel varying slowest as in a profile.</summary>
    private static IEnumerable<double[]> GridPoints(int inputs, int grid)
    {
        long total = 1;
        for (int i = 0; i < inputs; i++) total *= grid;
        for (long n = 0; n < total; n++)
        {
            var point = new double[inputs];
            long rest = n;
            for (int d = inputs - 1; d >= 0; d--)
            {
                point[d] = rest % grid / (double)(grid - 1);
                rest /= grid;
            }
            yield return point;
        }
    }

    private static byte[] Padded(byte[] data)
    {
        var list = data.ToList();
        while (list.Count % 4 != 0) list.Add(0);
        return list.ToArray();
    }

    /// <summary>
    /// A lutAToBType (mAB) tag. Curve sets are given as the bytes of curv/para elements (one per channel); <paramref name="clutModel"/> gives the three PCS values, already
    /// in the 0..1 encoding of the tag, for the coordinates of a grid point (null: no table, the three channels pass straight through).
    /// </summary>
    public static byte[] LutAToB(int inputs, int grid, Func<double[], double[]>? clutModel, byte[][]? aCurves, byte[][]? mCurves, double[]? matrix, byte[][]? bCurves, bool eightBitClut = false)
    {
        byte[] Curves(byte[][] set) => set.SelectMany(Padded).ToArray();
        var parts = new List<byte[]>();
        int position = 32;
        int Place(byte[]? data)
        {
            if (data == null) return 0;
            int at = position;
            parts.Add(data);
            position += data.Length;
            return at;
        }

        int offsetB = Place(bCurves == null ? null : Curves(bCurves));
        byte[]? matrixBytes = matrix == null ? null : matrix.SelectMany(S15).ToArray();
        int offsetMatrix = Place(matrixBytes);
        int offsetM = Place(mCurves == null ? null : Curves(mCurves));
        byte[]? clutBytes = null;
        if (clutModel != null)
        {
            var clut = new List<byte>();
            for (int i = 0; i < 16; i++) clut.Add(i < inputs ? (byte)grid : (byte)0);
            clut.Add((byte)(eightBitClut ? 1 : 2)); clut.AddRange(new byte[3]);
            foreach (double[] point in GridPoints(inputs, grid))
                foreach (double v in clutModel(point))
                {
                    if (eightBitClut) clut.Add((byte)Clamp8(v * 255)); else clut.AddRange(U16(Clamp16(v * 65535)));
                }
            clutBytes = Padded(clut.ToArray());
        }
        int offsetClut = Place(clutBytes);
        int offsetA = Place(aCurves == null ? null : Curves(aCurves));

        var tag = new List<byte>(Encoding.ASCII.GetBytes("mAB \0\0\0\0"));
        tag.AddRange(new byte[] { (byte)inputs, 3, 0, 0 });
        foreach (int o in new[] { offsetB, offsetMatrix, offsetM, offsetClut, offsetA }) tag.AddRange(U32((uint)o));
        foreach (byte[] part in parts) tag.AddRange(part);
        return tag.ToArray();
    }

    // Colour models used to fill the tables.

    private static readonly double[][] AdobeColorants = { new[] { 0.60974, 0.20528, 0.14919 }, new[] { 0.31111, 0.62567, 0.06322 }, new[] { 0.01947, 0.06087, 0.74457 } };
    private static readonly double[][] SrgbColorants = { new[] { 0.4360747, 0.3850649, 0.1430804 }, new[] { 0.2225045, 0.7168786, 0.0606169 }, new[] { 0.0139322, 0.0971045, 0.7141733 } };

    public static double[] Multiply(double[][] m, double[] v) => new[]
    {
        m[0][0] * v[0] + m[0][1] * v[1] + m[0][2] * v[2], m[1][0] * v[0] + m[1][1] * v[1] + m[1][2] * v[2], m[2][0] * v[0] + m[2][1] * v[1] + m[2][2] * v[2],
    };

    /// <summary>D50 XYZ to L*a*b*.</summary>
    public static double[] XyzToLab(double[] xyz)
    {
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        double fx = F(xyz[0] / 0.9642), fy = F(xyz[1]), fz = F(xyz[2] / 0.8249);
        return new[] { 116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz) };
    }

    /// <summary>The L*a*b* of linear RGB with the colorants of Adobe RGB (a stand-in for a scanner).</summary>
    public static double[] AdobeLinearToLab(double[] rgb) => XyzToLab(Multiply(AdobeColorants, rgb));

    /// <summary>A stand-in for a printer: ink coverage c, m, y, k (0..1) as sRGB-like reflectance, in L*a*b*.</summary>
    public static double[] InkToLab(double[] cmyk, double paperTint = 0)
    {
        double[] rgb = new double[3];
        for (int i = 0; i < 3; i++) rgb[i] = Math.Pow(1 - Math.Min(1, cmyk[i] * 0.95), 1.1) * (1 - 0.92 * cmyk[3]);
        double[] lab = XyzToLab(Multiply(SrgbColorants, rgb));
        lab[2] -= paperTint;
        return lab;
    }

    /// <summary>The perceptual rendering of the stand-in printer: black lifted, chroma compressed. The saturation rendering stretches the chroma.</summary>
    public static double[] Variant(double[] lab, string kind) => kind switch
    {
        "perceptual" => new[] { 4 + lab[0] * 0.96, lab[1] * 0.85, lab[2] * 0.85 },
        "saturation" => new[] { lab[0], lab[1] * 1.15, lab[2] * 1.15 },
        _ => lab,
    };

    private static byte[] WhitePoint(double x, double y, double z) => Xyz(x, y, z);

    /// <summary>An RGB scanner-style profile of ICC v2 with a lut16 (or lut8) tag: A2B0 only.</summary>
    public static byte[] RgbLut(bool eightBit = false, int grid = 9)
    {
        Func<double, double> toLinear = v => Math.Pow(v, 2.2);
        Func<double[], double[]> model = lin => AdobeLinearToLab(lin);
        byte[] tag = eightBit ? Lut8(3, grid, model, toLinear) : Lut16(3, grid, model, true, toLinear);
        return Build("RGB", new[] { ("desc", Text("Test RGB lut")), White, ("A2B0", tag) }, "scnr", "Lab");
    }

    /// <summary>A profile whose table is affine in XYZ (a matrix on the device values as they are), so it must convert like a matrix profile with colorants of Adobe RGB and a straight tone curve.</summary>
    public static byte[] AffineXyzLut()
        => Build("RGB", new[] { ("desc", Text("Test affine XYZ lut")), White, ("A2B0", Lut16(3, 2, rgb => Multiply(AdobeColorants, rgb), false)) }, "scnr", "XYZ");

    /// <summary>The matrix/TRC profile that <see cref="AffineXyzLut"/> must agree with.</summary>
    public static byte[] AffineXyzMatrix() => Matrix("Test affine XYZ matrix", (0.60974, 0.31111, 0.01947), (0.20528, 0.62567, 0.06087), (0.14919, 0.06322, 0.74457), Gamma(1.0));

    /// <summary>A CMYK printer profile of ICC v2 with separate tables for the three intents and a tinted paper.</summary>
    public static byte[] CmykLut(bool eightBit = false, int grid = 7, bool threeTables = true, int major = 2)
    {
        var tags = new List<(string, byte[])> { ("desc", Text("Test CMYK lut")), ("wtpt", Xyz(0.9142, 0.9505, 0.7349)) };
        foreach (var (name, kind) in new[] { ("A2B0", "perceptual"), ("A2B1", "relative"), ("A2B2", "saturation") })
        {
            if (!threeTables && name != "A2B0") continue;
            Func<double[], double[]> model = cmyk => Variant(InkToLab(cmyk, 3), kind);
            tags.Add((name, major >= 4 ? LutAToB(4, grid, point => EncodeLabV4(model(point)), null, null, null, null) : eightBit ? Lut8(4, grid, model) : Lut16(4, grid, model, true)));
        }
        return Build("CMYK", tags, "prtr", "Lab", major);
    }

    public static double[] EncodeLabV4(double[] lab) => new[] { lab[0] / 100, (lab[1] + 128) / 255, (lab[2] + 128) / 255 };

    /// <summary>An ICC v4 RGB profile with a full lutAToB pipeline: A curves, table, M curves, matrix, B curves.</summary>
    public static byte[] RgbAToB(int major = 4)
    {
        // The pipeline is arranged so that every stage does real work and the whole is the Adobe RGB stand-in: A curves linearise (gamma 2.2), the table maps linear RGB
        // to a PCS-like triple, the M curves and the matrix are a gentle correction, and the B curves are the identity on the Lab encoding.
        byte[][] a = { Gamma(2.2), Gamma(2.2), Gamma(2.2) };
        byte[][] m = { Parametric3(1.1, 1, 0, 0.5, 0.0), Parametric3(1.1, 1, 0, 0.5, 0.0), Parametric3(1.1, 1, 0, 0.5, 0.0) };
        double[] matrix = { 0.98, 0.01, 0.01, 0.0, 1.0, 0.0, 0.01, 0.0, 0.99, 0.0, 0.01, -0.01 };
        byte[][] b = { Table(v => v, 64), Table(v => v, 64), Table(v => v, 64) };
        Func<double[], double[]> clut = lin => EncodeLabV4(AdobeLinearToLab(lin));
        return Build("RGB", new[] { ("desc", Text("Test RGB mAB")), White, ("A2B0", LutAToB(3, 9, clut, a, m, matrix, b)), ("A2B1", LutAToB(3, 9, clut, a, m, matrix, b)) }, "scnr", "Lab", major);
    }

    /// <summary>An ICC v4 RGB profile with only B curves, a matrix and M curves (no table), into XYZ.</summary>
    public static byte[] RgbMatrixAToB()
    {
        double k = 32768.0 / 65535; // PCS XYZ in a lutAToB is encoded as value * 65535/32768
        double[] matrix =
        {
            0.60974 * k, 0.20528 * k, 0.14919 * k,
            0.31111 * k, 0.62567 * k, 0.06322 * k,
            0.01947 * k, 0.06087 * k, 0.74457 * k, 0, 0, 0,
        };
        byte[][] m = { Gamma(2.2), Gamma(2.2), Gamma(2.2) };
        byte[][] b = { Gamma(1.0), Gamma(1.0), Gamma(1.0) };
        return Build("RGB", new[] { ("desc", Text("Test RGB matrix mAB")), White, ("A2B0", LutAToB(3, 0, null, null, m, matrix, b)) }, "scnr", "XYZ", 4);
    }

    /// <summary>A gray profile with a one-channel lut16 table into L*a*b*.</summary>
    public static byte[] GrayLut()
        => Build("GRAY", new[] { ("desc", Text("Test gray lut")), White, ("A2B0", Lut16(1, 17, g => new[] { 100 * Math.Pow(g[0], 1.0 / 1.0), 0.0, 0.0 }, true, v => v)) }, "mntr", "Lab");
}
