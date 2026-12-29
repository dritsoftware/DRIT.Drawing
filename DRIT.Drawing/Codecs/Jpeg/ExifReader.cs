using System;

namespace DRIT.Drawing.Codecs.Jpeg
{
    /// <summary>
    /// Reads the Orientation tag from an Exif APP1 payload.
    /// All other IFD tags are ignored.
    /// </summary>
    internal static class ExifReader
    {
        private const ushort TagOrientation = 274;   // 0x0112

        /// <summary>
        /// Returns the Exif Orientation value (1–8), or 1 (no rotation) if the
        /// APP1 payload is not a valid Exif block or the tag is absent.
        /// </summary>
        public static int ReadOrientation(byte[] app1Data)
        {
            if (app1Data == null || app1Data.Length < 12) return 1;

            // APP1 starts with "Exif\0\0" (6 bytes)
            if (app1Data[0] != 0x45 || app1Data[1] != 0x78 || app1Data[2] != 0x69 ||
                app1Data[3] != 0x66 || app1Data[4] != 0x00 || app1Data[5] != 0x00)
                return 1;

            // TIFF header starts at offset 6
            int tiffBase = 6;
            if (app1Data.Length < tiffBase + 8) return 1;

            bool le = app1Data[tiffBase] == 0x49 && app1Data[tiffBase + 1] == 0x49;
            // Validate TIFF magic (42)
            int magic = ReadU16(app1Data, tiffBase + 2, le);
            if (magic != 42) return 1;

            // Offset to first IFD
            int ifd0Offset = (int)ReadU32(app1Data, tiffBase + 4, le);
            int ifd0Abs    = tiffBase + ifd0Offset;
            if (ifd0Abs + 2 > app1Data.Length) return 1;

            int entryCount = ReadU16(app1Data, ifd0Abs, le);
            for (int i = 0; i < entryCount; i++)
            {
                int entryAbs = ifd0Abs + 2 + i * 12;
                if (entryAbs + 12 > app1Data.Length) break;

                int tag   = ReadU16(app1Data, entryAbs,     le);
                int type  = ReadU16(app1Data, entryAbs + 2, le);
                long count = ReadU32(app1Data, entryAbs + 4, le);

                if (tag == TagOrientation && type == 3 /*SHORT*/ && count == 1)
                {
                    // Value is inline in the 4-byte value/offset field
                    int value = ReadU16(app1Data, entryAbs + 8, le);
                    return Math.Max(1, Math.Min(8, value));
                }
            }
            return 1;
        }

        /// <summary>
        /// The resolution in dots per inch from the XResolution, YResolution and ResolutionUnit tags of the first directory, or null when
        /// the block has no usable resolution or the unit says there is none (unit 1); an axis without a usable value is null. A missing unit means inches, as the Exif standard
        /// says; unit 3 is dots per centimetre.
        /// </summary>
        public static (float? X, float? Y)? ReadResolution(byte[] app1Data)
        {
            if (app1Data == null || app1Data.Length < 14) return null;
            if (app1Data[0] != 0x45 || app1Data[1] != 0x78 || app1Data[2] != 0x69 ||
                app1Data[3] != 0x66 || app1Data[4] != 0x00 || app1Data[5] != 0x00)
                return null;
            const int tiffBase = 6;
            bool le = app1Data[tiffBase] == 0x49 && app1Data[tiffBase + 1] == 0x49;
            if (!le && !(app1Data[tiffBase] == 0x4D && app1Data[tiffBase + 1] == 0x4D)) return null;
            if (ReadU16(app1Data, tiffBase + 2, le) != 42) return null;
            long ifd0Abs = tiffBase + ReadU32(app1Data, tiffBase + 4, le);
            if (ifd0Abs + 2 > app1Data.Length) return null;

            int entryCount = ReadU16(app1Data, (int)ifd0Abs, le);
            double? x = null, y = null;
            int unit = 2;
            for (int i = 0; i < entryCount; i++)
            {
                long entryAbs = ifd0Abs + 2 + i * 12L;
                if (entryAbs + 12 > app1Data.Length) break;
                int tag = ReadU16(app1Data, (int)entryAbs, le);
                int type = ReadU16(app1Data, (int)entryAbs + 2, le);
                long count = ReadU32(app1Data, (int)entryAbs + 4, le);
                if (tag == 0x011A || tag == 0x011B)
                {
                    if (type != 5 || count != 1) continue;
                    long at = tiffBase + ReadU32(app1Data, (int)entryAbs + 8, le);
                    if (at < tiffBase || at + 8 > app1Data.Length) continue;
                    long num = ReadU32(app1Data, (int)at, le), den = ReadU32(app1Data, (int)at + 4, le);
                    if (num == 0 || den == 0) continue;
                    if (tag == 0x011A) x = (double)num / den; else y = (double)num / den;
                }
                else if (tag == 0x0128 && type == 3 && count == 1)
                {
                    unit = ReadU16(app1Data, (int)entryAbs + 8, le);
                }
            }

            if (unit != 2 && unit != 3) return null;
            double scale = unit == 3 ? 2.54 : 1.0;
            float? fx = Dpi(x, scale), fy = Dpi(y, scale);
            return fx == null && fy == null ? null : (fx, fy);
        }

        private static float? Dpi(double? value, double scale)
        {
            if (value == null) return null;
            double dpi = value.Value * scale;
            return dpi < 1 || dpi > 65535 ? (float?)null : (float)dpi;
        }

        // ── Byte-order-aware helpers ──────────────────────────────────────────────

        private static int ReadU16(byte[] data, int offset, bool le)
        {
            if (offset + 2 > data.Length) return 0;
            return le
                ? data[offset] | (data[offset + 1] << 8)
                : (data[offset] << 8) | data[offset + 1];
        }

        private static long ReadU32(byte[] data, int offset, bool le)
        {
            if (offset + 4 > data.Length) return 0;
            return le
                ? (uint)(data[offset] | (data[offset+1] << 8) | (data[offset+2] << 16) | (data[offset+3] << 24))
                : (uint)((data[offset] << 24) | (data[offset+1] << 16) | (data[offset+2] << 8) | data[offset+3]);
        }
    }
}
