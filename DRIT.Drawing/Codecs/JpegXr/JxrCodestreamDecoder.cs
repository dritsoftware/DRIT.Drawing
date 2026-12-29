using System;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>The entropy-decoded content of a codestream: coefficients of the colour plane and, if interleaved, of the alpha plane.</summary>
    internal sealed class JxrDecodedStream
    {
        public JxrImageHeader Header = null!;
        public JxrCoefficients Primary = null!;
        public JxrCoefficients? Alpha;
    }

    /// <summary>Reads the index table, the tile packets and the macroblocks of a JPEG XR codestream (ITU-T T.832 8.5 to 8.7).</summary>
    internal static class JxrCodestreamDecoder
    {
        public static JxrDecodedStream Decode(byte[] data, int start, int end)
        {
            JxrImageHeader h = JxrImageHeader.Read(data, start, end);
            CodecValidation.ValidateDimensions(h.MbWidth * 16, h.MbHeight * 16, "JPEG XR");
            int cols = h.TileColumns, rows = h.TileRows;
            JxrPlaneHeader ph = h.Primary;
            JxrPlaneHeader? ah = h.AlphaPlane;
            if (ah != null && (ah.Bands != ph.Bands))
                throw new NotSupportedException("A JPEG XR alpha plane with other bands than the colour plane is not supported.");

            int bandCount = ph.Bands == JxrPlaneHeader.BandsDcOnly ? 1 : ph.Bands == JxrPlaneHeader.BandsNoHighPass ? 2 : ph.Bands == JxrPlaneHeader.BandsNoFlexbits ? 3 : 4;
            int streamsPerTile = h.Frequency ? bandCount : 1;

            var headerReader = new JxrBitReader(data, start + h.HeaderEnd, end);
            long[] table = Array.Empty<long>();
            if (h.IndexTable)
            {
                long entries = (long)cols * rows * streamsPerTile;
                if (entries > 4096L * 4096 * 4)
                    throw new InvalidDataException("The JPEG XR index table is too large.");
                if (headerReader.GetBits(16) != 1)
                    throw new InvalidDataException("The JPEG XR index table does not start with its start code.");
                table = new long[entries];
                for (long i = 0; i < entries; i++)
                    table[i] = ReadVlwEsc(headerReader);
            }
            long subsequent = Math.Max(0, ReadVlwEsc(headerReader));
            headerReader.AlignToByte();
            long dataBase = headerReader.BytePosition + subsequent;
            if (dataBase > end)
                throw new InvalidDataException("The JPEG XR header is larger than the codestream.");

            var result = new JxrDecodedStream { Header = h };
            result.Primary = new JxrCoefficients(ph, h.MbWidth, h.MbHeight);
            if (ah != null)
                result.Alpha = new JxrCoefficients(ah, h.MbWidth, h.MbHeight);

            var primary = new JxrMacroblockDecoder(result.Primary, h.Frequency);
            var alpha = result.Alpha != null ? new JxrMacroblockDecoder(result.Alpha, h.Frequency) : null;
            JxrEntropyContext primaryCtx = primary.CreateContext();
            JxrEntropyContext? alphaCtx = alpha?.CreateContext();

            for (int tr = 0; tr < rows; tr++)
            {
                for (int tc = 0; tc < cols; tc++)
                {
                    // the streams of this tile
                    var streams = new JxrBitReader[4];
                    var absent = new bool[4];
                    int firstStream = (tr * cols + tc) * streamsPerTile;
                    if (!h.IndexTable)
                    {
                        var single = new JxrBitReader(data, (int)dataBase, end);
                        streams[0] = streams[1] = streams[2] = streams[3] = single;
                    }
                    else
                    {
                        for (int b = 0; b < streamsPerTile; b++)
                        {
                            long offset = table[firstStream + b];
                            if (offset < 0)
                            {
                                absent[b] = true; // an empty packet (for example flexbits that are not needed) is not stored
                                streams[b] = new JxrBitReader(data, end, end);
                                continue;
                            }
                            long pos = dataBase + offset;
                            if (pos > end)
                                throw new InvalidDataException("A JPEG XR tile lies outside the codestream.");
                            streams[b] = new JxrBitReader(data, (int)pos, end);
                        }
                        if (!h.Frequency)
                            streams[1] = streams[2] = streams[3] = streams[0];
                        else
                        {
                            for (int b = streamsPerTile; b < 4; b++)
                                streams[b] = streams[0]; // bands that are absent are never read
                        }
                    }

                    int trim = 0;
                    if (!h.Frequency)
                    {
                        if (absent[0])
                            throw new InvalidDataException("A JPEG XR tile has no data.");
                        ReadPacketHeader(streams[0]);
                        if (h.TrimFlexbits)
                            trim = (int)streams[0].GetBits(4);
                    }
                    else
                    {
                        for (int b = 0; b < streamsPerTile; b++)
                        {
                            if (!absent[b])
                                ReadPacketHeader(streams[b]);
                        }
                        if (streamsPerTile > 3 && h.TrimFlexbits && !absent[3])
                            trim = (int)streams[3].GetBits(4);
                    }

                    int left = h.TileX[tc], right = h.TileX[tc + 1];
                    int top = h.TileY[tr], bottom = h.TileY[tr + 1];
                    JxrTileQuantizers pq = ReadTileQuantizers(ph, streams, null, out JxrTileQuantizers? aq, ah);

                    primaryCtx.TrimFlexbits = trim;
                    primary.BeginTile(primaryCtx, pq, left, right, streams[0], streams[1], streams[2], streams[3]);
                    if (alpha != null)
                    {
                        alphaCtx!.TrimFlexbits = trim;
                        alpha.BeginTile(alphaCtx, aq!, left, right, streams[0], streams[1], streams[2], streams[3]);
                    }

                    for (int y = top; y < bottom; y++)
                    {
                        for (int x = left; x < right; x++)
                        {
                            primary.DecodeMacroblock(x, y, y == top);
                            alpha?.DecodeMacroblock(x, y, y == top);
                        }
                        primary.EndRow();
                        alpha?.EndRow();
                    }
                }
            }
            return result;
        }

        private static void ReadPacketHeader(JxrBitReader r)
        {
            if (r.GetBits(8) != 0 || r.GetBits(8) != 0 || r.GetBits(8) != 1)
                throw new InvalidDataException("A JPEG XR tile does not start with its packet header.");
            r.GetBits(8);
        }

        /// <summary>Reads a variable-length word with escape codes (VLW_ESC); the escape values 0xFD to 0xFF mean "absent" (0).</summary>
        private static long ReadVlwEsc(JxrBitReader r)
        {
            int first = (int)r.GetBits(8);
            if (first >= 0xfd)
                return -1;
            if (first < 0xfb)
                return (first << 8) | (int)r.GetBits(8);
            if (first == 0xfb)
                return r.GetBits(32);
            long hi = r.GetBits(32);
            long lo = r.GetBits(32);
            long v = (hi << 32) | lo;
            if (v < 0 || v > int.MaxValue)
                throw new InvalidDataException("A JPEG XR offset is out of range.");
            return v;
        }

        // ── quantizers ──────────────────────────────────────────────────────────

        private static int RemapQp(int index, int shift, bool scaled)
        {
            if (index == 0)
                return 1;
            int man, exp;
            if (!scaled)
            {
                if (index < 32) { man = (index + 3) >> 2; exp = 0; }
                else if (index < 48) { man = (16 + (index & 15) + 1) >> 1; exp = (index >> 4) - 2; }
                else { man = 16 + (index & 15); exp = (index >> 4) - 3; }
            }
            else
            {
                if (index < 16) { man = index; exp = shift; }
                else { man = 16 + (index & 15); exp = (index >> 4) - 1 + shift; }
            }
            return man << exp;
        }

        private static int[] Format(JxrQuantizerSpec spec, int channels, bool shiftedUv, bool scaled)
        {
            var qp = new int[channels];
            for (int c = 0; c < channels; c++)
            {
                int index = spec.Index[0];
                if (c > 0)
                {
                    if (spec.ChannelMode == 1) index = spec.Index[1];
                    else if (spec.ChannelMode > 1) index = spec.Index[c];
                }
                qp[c] = RemapQp(index, c > 0 && shiftedUv ? 0 : 1, scaled);
            }
            return qp;
        }

        private static int QuantizerBits(int count) => count < 2 ? 0 : count < 4 ? 1 : count < 6 ? 2 : count < 10 ? 3 : 4;

        /// <summary>The quantizers that apply to the whole frame; tile headers override them.</summary>
        private static JxrTileQuantizers FrameQuantizers(JxrPlaneHeader p)
        {
            var q = new JxrTileQuantizers();
            int ch = p.NumChannels;
            if ((p.QpMode & 1) == 0)
                q.Dc = Format(p.Dc, ch, true, p.Scaled);
            if (p.Bands != JxrPlaneHeader.BandsDcOnly)
            {
                if ((p.QpMode & 2) == 0)
                {
                    q.Lp = new[] { (p.QpMode & 0x200) == 0 ? q.Dc : Format(p.Lp, ch, true, p.Scaled) };
                }
                if (p.Bands != JxrPlaneHeader.BandsNoHighPass && (p.QpMode & 4) == 0)
                {
                    q.Hp = new[] { (p.QpMode & 0x400) == 0 ? q.Lp[0] : Format(p.Hp, ch, false, p.Scaled) };
                }
            }
            return q;
        }

        private static void ReadTileHeaders(JxrPlaneHeader p, JxrTileQuantizers q, JxrBitReader dc, JxrBitReader lp, JxrBitReader hp, int part)
        {
            int ch = p.NumChannels;
            if (part == 0)
            {
                if ((p.QpMode & 1) != 0)
                {
                    var spec = new JxrQuantizerSpec();
                    JxrPlaneHeader.ReadQuantizer(dc, spec, ch);
                    q.Dc = Format(spec, ch, true, p.Scaled);
                }
            }
            else if (part == 1)
            {
                if (p.Bands != JxrPlaneHeader.BandsDcOnly && (p.QpMode & 2) != 0)
                {
                    bool useDc = lp.GetBit() == 1;
                    q.NumLp = 1;
                    q.BitsLp = 0;
                    if (useDc)
                        q.Lp = new[] { q.Dc };
                    else
                    {
                        int n = (int)lp.GetBits(4) + 1;
                        q.NumLp = n;
                        q.BitsLp = QuantizerBits(n);
                        q.Lp = new int[n][];
                        for (int i = 0; i < n; i++)
                        {
                            var spec = new JxrQuantizerSpec();
                            JxrPlaneHeader.ReadQuantizer(lp, spec, ch);
                            q.Lp[i] = Format(spec, ch, true, p.Scaled);
                        }
                    }
                }
            }
            else
            {
                if (p.Bands != JxrPlaneHeader.BandsDcOnly && p.Bands != JxrPlaneHeader.BandsNoHighPass && (p.QpMode & 4) != 0)
                {
                    bool useLp = hp.GetBit() == 1;
                    q.NumHp = 1;
                    q.BitsHp = 0;
                    if (useLp)
                    {
                        q.NumHp = q.NumLp;
                        q.Hp = new int[q.NumHp][];
                        for (int i = 0; i < q.NumHp; i++)
                            q.Hp[i] = q.Lp[i];
                    }
                    else
                    {
                        int n = (int)hp.GetBits(4) + 1;
                        q.NumHp = n;
                        q.BitsHp = QuantizerBits(n);
                        q.Hp = new int[n][];
                        for (int i = 0; i < n; i++)
                        {
                            var spec = new JxrQuantizerSpec();
                            JxrPlaneHeader.ReadQuantizer(hp, spec, ch);
                            q.Hp[i] = Format(spec, ch, false, p.Scaled);
                        }
                    }
                }
            }
        }

        /// <summary>Reads the tile headers of the colour plane and, interleaved with them, of the alpha plane.</summary>
        private static JxrTileQuantizers ReadTileQuantizers(JxrPlaneHeader p, JxrBitReader[] s, object? unused,
                                                            out JxrTileQuantizers? alpha, JxrPlaneHeader? alphaPlane)
        {
            JxrTileQuantizers q = FrameQuantizers(p);
            alpha = alphaPlane != null ? FrameQuantizers(alphaPlane) : null;
            for (int part = 0; part < 3; part++)
            {
                if (part == 1 && p.Bands == JxrPlaneHeader.BandsDcOnly)
                    break;
                if (part == 2 && (p.Bands == JxrPlaneHeader.BandsNoHighPass || p.Bands == JxrPlaneHeader.BandsDcOnly))
                    break;
                ReadTileHeaders(p, q, s[0], s[1], s[2], part);
                if (alpha != null)
                    ReadTileHeaders(alphaPlane!, alpha, s[0], s[1], s[2], part);
            }
            return q;
        }
    }
}
