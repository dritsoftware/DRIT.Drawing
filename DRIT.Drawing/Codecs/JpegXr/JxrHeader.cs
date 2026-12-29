using System;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>Colour formats of the transform domain (INTERNAL_CLR_FMT) and of the output (OUTPUT_CLR_FMT).</summary>
    internal static class JxrColorFormat
    {
        public const int YOnly = 0, Yuv420 = 1, Yuv422 = 2, Yuv444 = 3, Cmyk = 4, NComponent = 6;
        public const int Rgb = 7, Rgbe = 8;
    }

    /// <summary>Output sample formats (OUTPUT_BITDEPTH).</summary>
    internal static class JxrBitDepth
    {
        public const int Bd1White = 0, Bd8 = 1, Bd16 = 2, Bd16S = 3, Bd16F = 4, Bd32 = 5, Bd32S = 6, Bd32F = 7;
        public const int Bd5 = 8, Bd10 = 9, Bd565 = 10, Bd1Black = 15;
    }

    /// <summary>Quantizer indices of one band (DC, LP or HP) as coded in a plane or tile header.</summary>
    internal sealed class JxrQuantizerSpec
    {
        public int ChannelMode;                 // 0 uniform, 1 luma + one for all chroma, 2 or 3 independent
        public readonly int[] Index = new int[16];
    }

    /// <summary>The image plane header (8.4): colour format, bands present, scaling, quantizers.</summary>
    internal sealed class JxrPlaneHeader
    {
        public int ColorFormat;
        public bool Scaled;
        public int Bands;                       // 0 all, 1 no flexbits, 2 no high pass, 3 DC only
        public int NumChannels;
        public int ChromaCenteringX, ChromaCenteringY;
        public int LenMantissaOrShift;
        public int ExpBias;
        public int QpMode;                      // bit 0/1/2: DC/LP/HP quantizers are sent per tile; 0x200/0x400: LP/HP do not reuse the lower band
        public readonly JxrQuantizerSpec Dc = new JxrQuantizerSpec();
        public readonly JxrQuantizerSpec Lp = new JxrQuantizerSpec();
        public readonly JxrQuantizerSpec Hp = new JxrQuantizerSpec();

        public const int BandsAll = 0, BandsNoFlexbits = 1, BandsNoHighPass = 2, BandsDcOnly = 3;

        public static JxrPlaneHeader Read(JxrBitReader r, int bitDepth)
        {
            var h = new JxrPlaneHeader();
            h.ColorFormat = (int)r.GetBits(3);
            h.Scaled = r.GetBit() != 0;
            h.Bands = (int)r.GetBits(4);
            if (h.Bands > 3) // 3 and above all mean "DC only" in the reference decoder
                h.Bands = BandsDcOnly;
            switch (h.ColorFormat)
            {
                case JxrColorFormat.YOnly:
                    h.NumChannels = 1;
                    break;
                case JxrColorFormat.Yuv420:
                    h.NumChannels = 3;
                    r.GetBits(1);
                    h.ChromaCenteringX = (int)r.GetBits(3);
                    r.GetBits(1);
                    h.ChromaCenteringY = (int)r.GetBits(3);
                    break;
                case JxrColorFormat.Yuv422:
                    h.NumChannels = 3;
                    r.GetBits(1);
                    h.ChromaCenteringX = (int)r.GetBits(3);
                    r.GetBits(4);
                    break;
                case JxrColorFormat.Yuv444:
                    h.NumChannels = 3;
                    r.GetBits(8);
                    break;
                case JxrColorFormat.NComponent:
                    h.NumChannels = (int)r.GetBits(4) + 1;
                    r.GetBits(4);
                    if (h.NumChannels == 16)
                        throw new NotSupportedException("JPEG XR images with more than 16 components are not supported.");
                    break;
                case JxrColorFormat.Cmyk:
                    h.NumChannels = 4;
                    break;
                default:
                    throw new InvalidDataException("The JPEG XR plane header has an unknown colour format.");
            }
            switch (bitDepth)
            {
                case JxrBitDepth.Bd16:
                case JxrBitDepth.Bd16S:
                case JxrBitDepth.Bd32:
                case JxrBitDepth.Bd32S:
                    h.LenMantissaOrShift = (int)r.GetBits(8);
                    break;
                case JxrBitDepth.Bd32F:
                    h.LenMantissaOrShift = (int)r.GetBits(8);
                    h.ExpBias = (sbyte)r.GetBits(8);
                    break;
            }

            h.QpMode = 0;
            if (r.GetBit() == 1)
                h.QpMode += ReadQuantizer(r, h.Dc, h.NumChannels) << 3;
            else
                h.QpMode++;
            if (h.Bands != BandsDcOnly)
            {
                if (r.GetBit() == 0)
                {
                    h.QpMode += 0x200;
                    if (r.GetBit() == 1)
                        h.QpMode += ReadQuantizer(r, h.Lp, h.NumChannels) << 5;
                    else
                        h.QpMode += 2;
                }
                else
                {
                    h.QpMode += ((h.QpMode & 1) << 1) + ((h.QpMode & 0x18) << 2);
                }
                if (h.Bands != BandsNoHighPass)
                {
                    if (r.GetBit() == 0)
                    {
                        h.QpMode += 0x400;
                        if (r.GetBit() == 1)
                            h.QpMode += ReadQuantizer(r, h.Hp, h.NumChannels) << 7;
                        else
                            h.QpMode += 4;
                    }
                    else
                    {
                        h.QpMode += ((h.QpMode & 2) << 1) + ((h.QpMode & 0x60) << 2);
                    }
                }
            }
            if (h.Bands == BandsDcOnly)
                h.QpMode |= 0x200;
            else if (h.Bands == BandsNoHighPass)
                h.QpMode |= 0x400;
            if ((h.QpMode & 0x600) == 0)
                throw new InvalidDataException("The JPEG XR plane header does not define its quantizers.");
            r.AlignToByte();
            return h;
        }

        /// <summary>Reads the quantizer indices of one band (8 bit each) and returns the channel mode.</summary>
        internal static int ReadQuantizer(JxrBitReader r, JxrQuantizerSpec q, int channels)
        {
            int mode = 0;
            if (channels > 1)
                mode = (int)r.GetBits(2);
            q.ChannelMode = mode;
            q.Index[0] = (int)r.GetBits(8);
            if (mode == 1)
                q.Index[1] = (int)r.GetBits(8);
            else if (mode > 0)
                for (int i = 1; i < channels; i++)
                    q.Index[i] = (int)r.GetBits(8);
            return mode;
        }
    }

    /// <summary>The image header (8.3) of a JPEG XR codestream together with its first plane header.</summary>
    internal sealed class JxrImageHeader
    {
        public bool HardTiles, Tiling, Frequency, IndexTable, ShortHeader, Windowing, TrimFlexbits;
        public bool RedBlueNotSwapped, Alpha;
        public int Orientation, Overlap;
        public int OutputColorFormat, OutputBitDepth;
        public int Width, Height;                   // the visible image
        public int MarginLeft, MarginTop, MarginRight, MarginBottom;
        public int MbWidth, MbHeight;
        public int[] TileX = new int[] { 0 };       // first macroblock column of each tile column, then MbWidth
        public int[] TileY = new int[] { 0 };
        public JxrPlaneHeader Primary = null!;
        public JxrPlaneHeader? AlphaPlane;

        public int TileColumns => TileX.Length - 1;
        public int TileRows => TileY.Length - 1;

        /// <summary>The offset (from the start of the codestream) of the first byte after the plane headers.</summary>
        public int HeaderEnd;

        /// <summary>Reads the headers of a codestream that starts at <paramref name="start"/>.</summary>
        public static JxrImageHeader Read(byte[] data, int start, int end)
        {
            var r = new JxrBitReader(data, start, end);
            if (end - start < 16 || data[start] != 'W' || data[start + 1] != 'M' || data[start + 2] != 'P'
                || data[start + 3] != 'H' || data[start + 4] != 'O' || data[start + 5] != 'T' || data[start + 6] != 'O')
                throw new InvalidDataException("The JPEG XR codestream does not start with the WMPHOTO signature.");
            r.Skip(64);

            var h = new JxrImageHeader();
            int version = (int)r.GetBits(4);
            int sub = (int)r.GetBits(4);
            if (version != 1)
                throw new NotSupportedException("This JPEG XR codec version is not supported.");
            if (sub == 0)
                throw new NotSupportedException("This JPEG XR file uses the pre-standard HD Photo operators (sub version 0), which are not supported.");
            if (sub != 1 && sub != 9)
                throw new NotSupportedException("This JPEG XR codec version is not supported.");
            h.HardTiles = sub == 9;
            h.Tiling = r.GetBit() != 0;
            h.Frequency = r.GetBit() != 0;
            h.Orientation = (int)r.GetBits(3);
            h.IndexTable = r.GetBit() != 0;
            h.Overlap = (int)r.GetBits(2);
            if (h.Overlap == 3)
                throw new InvalidDataException("The JPEG XR overlap mode is invalid.");
            h.ShortHeader = r.GetBit() != 0;
            r.GetBit(); // long word flag
            h.Windowing = r.GetBit() != 0;
            h.TrimFlexbits = r.GetBit() != 0;
            bool tileStretch = r.GetBit() != 0;
            h.RedBlueNotSwapped = r.GetBit() != 0;
            r.GetBit();
            h.Alpha = r.GetBit() != 0;
            h.OutputColorFormat = (int)r.GetBits(4);
            h.OutputBitDepth = (int)r.GetBits(4);
            if (h.OutputBitDepth == JxrBitDepth.Bd1Black)
                h.OutputBitDepth = JxrBitDepth.Bd1White;

            int sizeBits = h.ShortHeader ? 16 : 32;
            long width = (long)r.GetBits(sizeBits) + 1;
            long height = (long)r.GetBits(sizeBits) + 1;

            int tileCols = 1, tileRows = 1;
            if (h.Tiling)
            {
                tileCols = (int)r.GetBits(12) + 1;
                tileRows = (int)r.GetBits(12) + 1;
            }
            if (!h.IndexTable && (h.Frequency || tileCols + tileRows > 2))
                throw new NotSupportedException("A JPEG XR codestream with tiles or frequency order needs an index table.");
            int tileBits = h.ShortHeader ? 8 : 16;
            var tileXWidths = new int[tileCols - 1];
            var tileYHeights = new int[tileRows - 1];
            for (int i = 0; i < tileXWidths.Length; i++) tileXWidths[i] = (int)r.GetBits(tileBits);
            for (int i = 0; i < tileYHeights.Length; i++) tileYHeights[i] = (int)r.GetBits(tileBits);
            if (tileStretch)
                for (int i = 0; i < tileCols * tileRows; i++) r.GetBits(8);

            if (h.Windowing)
            {
                h.MarginTop = (int)r.GetBits(6);
                h.MarginLeft = (int)r.GetBits(6);
                h.MarginBottom = (int)r.GetBits(6);
                h.MarginRight = (int)r.GetBits(6);
            }
            else
            {
                if ((width & 15) != 0) h.MarginRight = 16 - (int)(width & 15);
                if ((height & 15) != 0) h.MarginBottom = 16 - (int)(height & 15);
            }
            long extW = width + h.MarginLeft + h.MarginRight;
            long extH = height + h.MarginTop + h.MarginBottom;
            if ((extW & 15) != 0 || (extH & 15) != 0)
                throw new InvalidDataException("The JPEG XR image size does not fit its macroblock grid.");
            if (extW > int.MaxValue / 2 || extH > int.MaxValue / 2)
                throw new InvalidDataException("The JPEG XR image is too large.");
            h.Width = (int)width;
            h.Height = (int)height;
            h.MbWidth = (int)(extW >> 4);
            h.MbHeight = (int)(extH >> 4);

            h.TileX = TileStarts(tileXWidths, h.MbWidth);
            h.TileY = TileStarts(tileYHeights, h.MbHeight);

            r.AlignToByte();
            h.Primary = JxrPlaneHeader.Read(r, h.OutputBitDepth);
            if (h.Alpha)
                h.AlphaPlane = JxrPlaneHeader.Read(r, h.OutputBitDepth);
            h.HeaderEnd = r.BytePosition - start;
            return h;
        }

        private static int[] TileStarts(int[] sizes, int total)
        {
            var starts = new int[sizes.Length + 2];
            long pos = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                pos += sizes[i];
                if (sizes[i] == 0 || pos >= total)
                    throw new InvalidDataException("The JPEG XR tile layout does not fit the image.");
                starts[i + 1] = (int)pos;
            }
            starts[sizes.Length + 1] = total;
            return starts;
        }
    }
}
