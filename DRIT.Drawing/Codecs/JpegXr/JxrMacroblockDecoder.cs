using System;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>The quantizers of one tile of one plane, as dequantisation factors per channel.</summary>
    internal sealed class JxrTileQuantizers
    {
        public int[] Dc = Array.Empty<int>();                       // [channel]
        public int[][] Lp = { Array.Empty<int>() };                 // [index][channel]
        public int[][] Hp = { Array.Empty<int>() };
        public int NumLp = 1, NumHp = 1, BitsLp, BitsHp;
    }

    /// <summary>
    /// Decodes the macroblocks of one plane: entropy decoding of DC, low-pass and high-pass data (8.7), coefficient prediction
    /// (9.6) and dequantisation (9.8). The structure and the numbering of coefficients follow the reference decoder
    /// (jxrlib, BSD-2-Clause, Copyright Microsoft Corp.).
    /// </summary>
    internal sealed class JxrMacroblockDecoder
    {
        private static readonly int[] BlockSlot = { 0, 4, 1, 5, 8, 12, 9, 13, 2, 6, 3, 7, 10, 14, 11, 15 };
        private static readonly int[] BlockSlotUv420 = { 0, 2, 1, 3 };
        private static readonly int[] BlockSlotUv422 = { 0, 4, 1, 5 };

        // The coefficients that are predicted between blocks: 4, 8, 12 (from above) and 1, 2, 3 (from the left).
        private static readonly int[] TopFreq = { 8, 4, 12 };
        private static readonly int[] LeftFreq = { 2, 1, 3 };

        private static readonly int[] RunBin = { -1, -1, -1, -1, 2, 2, 2, 1, 1, 1, 1, 0, 0, 0, 0 };
        private static readonly int[] RunRemap = { 1, 2, 3, 5, 7, 1, 2, 3, 5, 7, 1, 2, 3, 4, 5 };
        private static readonly int[] RunFixed = { 0, 0, 1, 1, 3, 0, 0, 1, 1, 2, 0, 0, 0, 0, 1 };
        private static readonly int[] LevelRemap = { 2, 3, 4, 6, 10, 14 };
        private static readonly int[] LevelFixed = { 0, 0, 1, 2, 2, 2 };
        private static readonly int[] ChromaLowpassRemap = { 4, 1, 2, 3, 5, 6, 7 };

        private static readonly int[] CbpPairs = { 6, 9, 10, 12 };
        private static readonly int[] CbpFixed = { 0, 2, 1, 2, 2, 0 };
        private static readonly int[] CbpOffset = { 0, 4, 2, 8, 12, 1 };
        private static readonly int[] CbpOut = { 0, 15, 3, 12, 1, 2, 4, 8, 5, 6, 9, 10, 7, 11, 13, 14 };
        private static readonly int[] Shift422 = { 0, 1, 4, 5 };
        private static readonly int[] OnesTable = { 0, 1, 1, 2, 1, 2, 2, 3, 1, 2, 2, 3, 2, 3, 3, 4 };
        private static readonly int[] TopSlots = { 1, 2, 3, 5, 6, 7, 9, 10, 11, 13, 14, 15 };

        private static readonly int[] Weight0 = { 240, 12, 1 };
        private static readonly int[][] Weight1 =
        {
            new[] { 0, 240, 120, 80, 60, 48, 40, 34, 30, 27, 24, 22, 20, 18, 17, 16 },
            new[] { 0, 12, 6, 4, 3, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1 },
            new[] { 0, 16, 8, 5, 4, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1, 1 },
        };
        private static readonly int[] Weight2 = { 120, 37, 2, 120, 18, 1 };

        private readonly JxrCoefficients _plane;
        private readonly JxrPlaneHeader _header;
        private readonly int _cf, _channels, _mbW;
        private readonly bool _frequency;

        // the macroblock being decoded
        private readonly int[][] _blockDc;      // [channel][16], levels (then predicted), reference numbering
        private int _qIndexLp, _qIndexHp, _orientation;
        private readonly int[] _diffCbp = new int[16], _cbp = new int[16];
        private readonly int[] _rl = new int[40];
        private readonly int[] _lm = new int[2];

        // prediction memory of the macroblock row above and of the current row
        private int[][] _predDc, _prevDc, _predQp, _prevQp, _predCbp, _prevCbp, _predAd, _prevAd;

        private JxrEntropyContext _ctx = null!;
        private JxrTileQuantizers _quant = null!;
        private bool _ctxLeft, _ctxTop;
        private int _tileLeft, _tileRight;      // macroblock columns of the current tile (right is exclusive)
        private bool _resetContext, _resetTotals;
        private JxrBitReader _ioDc = null!, _ioLp = null!, _ioHp = null!, _ioFlex = null!;

        public JxrMacroblockDecoder(JxrCoefficients plane, bool frequency)
        {
            _plane = plane;
            _header = plane.Header;
            _cf = plane.ColorFormat;
            _channels = plane.Channels;
            _mbW = plane.MbWidth;
            _frequency = frequency;
            _blockDc = new int[_channels][];
            _predDc = new int[_channels][]; _prevDc = new int[_channels][];
            _predQp = new int[_channels][]; _prevQp = new int[_channels][];
            _predCbp = new int[_channels][]; _prevCbp = new int[_channels][];
            _predAd = new int[_channels][]; _prevAd = new int[_channels][];
            for (int i = 0; i < _channels; i++)
            {
                _blockDc[i] = new int[16];
                _predDc[i] = new int[_mbW]; _prevDc[i] = new int[_mbW];
                _predQp[i] = new int[_mbW]; _prevQp[i] = new int[_mbW];
                _predCbp[i] = new int[_mbW]; _prevCbp[i] = new int[_mbW];
                _predAd[i] = new int[_mbW * 6]; _prevAd[i] = new int[_mbW * 6];
            }
        }

        public JxrEntropyContext CreateContext()
        {
            int cbpAlphabet = (_cf == JxrColorFormat.YOnly || _cf == JxrColorFormat.NComponent || _cf == JxrColorFormat.Cmyk) ? 5 : 9;
            return new JxrEntropyContext(cbpAlphabet);
        }

        /// <summary>Selects the tile that the following macroblocks belong to.</summary>
        public void BeginTile(JxrEntropyContext ctx, JxrTileQuantizers quant, int tileLeft, int tileRight,
                              JxrBitReader dc, JxrBitReader lp, JxrBitReader hp, JxrBitReader flex)
        {
            _ctx = ctx;
            _quant = quant;
            _tileLeft = tileLeft;
            _tileRight = tileRight;
            _ioDc = dc; _ioLp = lp; _ioHp = hp; _ioFlex = flex;
            ctx.Reset();
        }

        /// <summary>Called when a macroblock row of the tile is complete.</summary>
        public void EndRow()
        {
            Swap(ref _predDc, ref _prevDc);
            Swap(ref _predQp, ref _prevQp);
            Swap(ref _predCbp, ref _prevCbp);
            Swap(ref _predAd, ref _prevAd);
        }

        private static void Swap(ref int[][] a, ref int[][] b)
        {
            int[][] t = a; a = b; b = t;
        }

        public void DecodeMacroblock(int mbX, int mbY, bool firstRowOfTile)
        {
            _ctxLeft = mbX == _tileLeft;
            _ctxTop = firstRowOfTile;
            _resetTotals = ((mbX - _tileLeft) & 15) == 0;
            _resetContext = _resetTotals || mbX + 1 == _tileRight;
            int mb = mbY * _mbW + mbX;
            int bands = _header.Bands;
            bool hasHp = bands == JxrPlaneHeader.BandsAll || bands == JxrPlaneHeader.BandsNoFlexbits;

            DecodeDc();
            if (bands != JxrPlaneHeader.BandsDcOnly)
                DecodeLowpass();
            PredictDcAc(mbX);
            Dequantize(mb);
            if (hasHp)
            {
                DecodeHighpass(mbX, mb);
                PredictAc(mb);
            }
            UpdatePredictionInfo(mbX);

            if (_resetContext)
            {
                if (bands == JxrPlaneHeader.BandsDcOnly)
                    _ctx.AdaptDc();
                else
                    _ctx.AdaptLowpass();
                if (hasHp)
                    _ctx.AdaptHighpass();
            }
        }

        // ── bit-level helpers ───────────────────────────────────────────────────

        private static int DecodeQpIndex(JxrBitReader r, int bits)
        {
            if (r.GetBit() == 0)
                return 0;
            return (int)r.GetBits(bits) + 1;
        }

        private static int AbsLevel(JxrVlc vlc, JxrBitReader r)
        {
            int index = vlc.Decode(r);
            if (index < 2)
                return index + 2;
            if (index < 6)
                return LevelRemap[index] + (int)r.GetBits(LevelFixed[index]);
            int fixedBits = (int)r.GetBits(4) + 4;
            if (fixedBits == 19)
            {
                fixedBits += (int)r.GetBits(2);
                if (fixedBits == 22)
                    fixedBits += (int)r.GetBits(3);
            }
            return 2 + (1 << fixedBits) + (int)r.GetBits(fixedBits);
        }

        private static int DecodeRun(int maxRun, JxrVlc vlc, JxrBitReader r)
        {
            if (maxRun < 1)
                throw new InvalidDataException("The JPEG XR run length is invalid.");
            if (maxRun < 5)
            {
                if (maxRun == 1) return 1;
                if (r.GetBit() != 0) return 1;
                if (maxRun == 2 || r.GetBit() != 0) return 2;
                if (maxRun == 3 || r.GetBit() != 0) return 3;
                return 4;
            }
            int index = vlc.DecodeRaw(r) + RunBin[maxRun] * 5;
            int run = RunRemap[index];
            int fixedBits = RunFixed[index];
            if (fixedBits != 0)
                run += (int)r.GetBits(fixedBits);
            return run;
        }

        private static int DecodeIndex(int location, JxrVlc vlc, JxrBitReader r)
        {
            if (location < 15)
                return vlc.DecodeBoth(r);
            if (location == 15)
            {
                if (r.GetBit() == 0) return 0;
                if (r.GetBit() == 0) return 2;
                return 1 + 2 * r.GetBit();
            }
            return r.GetBit();
        }

        // ── DC ──────────────────────────────────────────────────────────────────

        private int DecodeDcValue(JxrVlc vlc, int modelBits, JxrBitReader io, bool present, ref int lm)
        {
            int q = 0;
            if (present)
            {
                q = AbsLevel(vlc, io) - 1;
                lm += 1;
            }
            if (modelBits != 0)
                q = (q << modelBits) | (int)io.GetBits(modelBits);
            if (q != 0 && io.GetBit() != 0)
                q = -q;
            return q;
        }

        private void DecodeDc()
        {
            JxrBitReader io = _ioDc;
            var ctx = _ctx;
            for (int i = 0; i < _channels; i++)
                Array.Clear(_blockDc[i], 0, 16);

            _qIndexLp = _qIndexHp = 0;
            if (!_frequency && _header.Bands != JxrPlaneHeader.BandsDcOnly)
            {
                if (_quant.BitsLp > 0)
                    _qIndexLp = DecodeQpIndex(io, _quant.BitsLp);
                if (_header.Bands != JxrPlaneHeader.BandsNoHighPass && _quant.BitsHp > 0)
                    _qIndexHp = DecodeQpIndex(io, _quant.BitsHp);
            }
            if (_quant.BitsHp == 0 && _quant.NumHp > 1)
                _qIndexHp = _qIndexLp;
            if (_qIndexLp >= _quant.NumLp || _qIndexHp >= _quant.NumHp)
                throw new InvalidDataException("The JPEG XR quantizer index is out of range.");

            int lm0 = 0, lm1 = 0;
            if (_cf == JxrColorFormat.YOnly || _cf == JxrColorFormat.Cmyk || _cf == JxrColorFormat.NComponent)
            {
                for (int i = 0; i < _channels; i++)
                {
                    bool present = io.GetBit() != 0;
                    if (i == 0)
                        _blockDc[i][0] = DecodeDcValue(ctx.Vlc[3], ctx.DcModel.FlcBits[0], io, present, ref lm0);
                    else
                        _blockDc[i][0] = DecodeDcValue(ctx.Vlc[3], ctx.DcModel.FlcBits[1], io, present, ref lm1);
                }
            }
            else
            {
                int index = ctx.Vlc[2].DecodeRaw(io);
                bool py = (index >> 2) != 0, pu = ((index >> 1) & 1) != 0, pv = (index & 1) != 0;
                _blockDc[0][0] = DecodeDcValue(ctx.Vlc[3], ctx.DcModel.FlcBits[0], io, py, ref lm0);
                _blockDc[1][0] = DecodeDcValue(ctx.Vlc[4], ctx.DcModel.FlcBits[1], io, pu, ref lm1);
                _blockDc[2][0] = DecodeDcValue(ctx.Vlc[4], ctx.DcModel.FlcBits[1], io, pv, ref lm1);
            }
            _lm[0] = lm0;
            _lm[1] = lm1;
            UpdateModel(_lm, ctx.DcModel, 0);
        }

        private void UpdateModel(int[] lm, JxrEntropyContext.Model model, int band)
        {
            lm[0] *= Weight0[band];
            if (_cf == JxrColorFormat.Yuv420)
                lm[1] *= Weight2[band];
            else if (_cf == JxrColorFormat.Yuv422)
                lm[1] *= Weight2[3 + band];
            else
            {
                lm[1] *= Weight1[band][_channels - 1];
                if (band == 2)
                    lm[1] >>= 4;
            }
            for (int j = 0; j < 2; j++)
            {
                int state = model.FlcState[j];
                int delta = (lm[j] - 70) >> 2;
                if (delta <= -8)
                {
                    delta += 4;
                    if (delta < -16) delta = -16;
                    state += delta;
                    if (state < -8)
                    {
                        if (model.FlcBits[j] == 0)
                            state = -8;
                        else
                        {
                            state = 0;
                            model.FlcBits[j]--;
                        }
                    }
                }
                else if (delta >= 8)
                {
                    delta -= 4;
                    if (delta > 15) delta = 15;
                    state += delta;
                    if (state > 8)
                    {
                        if (model.FlcBits[j] >= 15)
                        {
                            model.FlcBits[j] = 15;
                            state = 8;
                        }
                        else
                        {
                            state = 0;
                            model.FlcBits[j]++;
                        }
                    }
                }
                model.FlcState[j] = state;
                if (_cf == JxrColorFormat.YOnly)
                    break;
            }
        }

        // ── low pass ────────────────────────────────────────────────────────────

        private int DecodeBlock(bool chroma, int contextOffset, JxrBitReader io, int location)
        {
            var vlc = _ctx.Vlc;
            int b = contextOffset + (chroma ? 3 : 0);
            int[] a = _rl;
            int index = vlc[b].DecodeBoth(io);
            int sr = index & 1;
            int srn = index >> 2;
            int cont = sr & srn;
            int sign = io.GetBit() != 0 ? -1 : 0;
            if ((index & 2) != 0)
                a[1] = (AbsLevel(vlc[6 + contextOffset + cont], io) ^ sign) - sign;
            else
                a[1] = 1 | sign;
            a[0] = 0;
            if (sr == 0)
                a[0] = DecodeRun(15 - location, vlc[0], io);
            location += a[0] + 1;
            int n = 1;
            while (srn != 0)
            {
                if (n >= 16)
                    throw new InvalidDataException("The JPEG XR block has too many coefficients.");
                sr = srn & 1;
                a[n * 2] = 0;
                if (sr == 0)
                    a[n * 2] = DecodeRun(15 - location, vlc[0], io);
                location += a[n * 2] + 1;
                index = DecodeIndex(location, vlc[b + cont + 1], io);
                srn = index >> 1;
                cont &= srn;
                sign = io.GetBit() != 0 ? -1 : 0;
                if ((index & 1) != 0)
                    a[n * 2 + 1] = (AbsLevel(vlc[6 + contextOffset + cont], io) ^ sign) - sign;
                else
                    a[n * 2 + 1] = 1 | sign;
                n++;
            }
            return n;
        }

        private void DecodeLowpass()
        {
            JxrBitReader io = _ioLp;
            var ctx = _ctx;
            bool subsampled = _cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv422;
            int fullPlanes = subsampled ? 2 : _channels;
            int[] scanPos = ctx.LowpassPos, scanTotal = ctx.LowpassTotal;
            int modelBits = ctx.LpModel.FlcBits[0];
            int lm0 = 0, lm1 = 0;

            if (_frequency && _quant.BitsLp > 0)
                _qIndexLp = DecodeQpIndex(io, _quant.BitsLp);
            if (_resetTotals)
                ctx.ResetLowpassTotals();

            int cbp = 0;
            if (_cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv422 || _cf == JxrColorFormat.Yuv444)
            {
                int countM = ctx.LpCountMax, countZ = ctx.LpCountZero;
                int max = fullPlanes * 4 - 5;
                if (countZ <= 0 || countM < 0)
                {
                    cbp = 0;
                    if (io.GetBit() != 0)
                    {
                        cbp = 1;
                        int k = (int)io.GetBits(fullPlanes - 1);
                        if (k != 0)
                            cbp = k * 2 + io.GetBit();
                    }
                    if (countM < countZ)
                        cbp = max - cbp;
                }
                else
                {
                    cbp = (int)io.GetBits(fullPlanes);
                }
                countM += 1 - 4 * (cbp == max ? 1 : 0);
                countZ += 1 - 4 * (cbp == 0 ? 1 : 0);
                ctx.LpCountMax = Math.Max(-8, Math.Min(7, countM));
                ctx.LpCountZero = Math.Max(-8, Math.Min(7, countZ));
            }
            else
            {
                for (int c = 0; c < _channels; c++)
                    cbp |= io.GetBit() << c;
            }

            for (int c = 0; c < fullPlanes; c++)
            {
                int[] coeffs = _blockDc[c];
                if ((cbp & 1) != 0)
                {
                    int location = 1;
                    if (_cf == JxrColorFormat.Yuv420 && c == 1) location = 10;
                    else if (_cf == JxrColorFormat.Yuv422 && c == 1) location = 2;
                    int n = DecodeBlock(c > 0, JxrEntropyContext.DcContexts, io, location);
                    if (c == 0) lm0 += n; else lm1 += n;
                    if (subsampled && c != 0)
                    {
                        var temp = new int[16];
                        int index = 0;
                        for (int k = 0; k < n; k++)
                        {
                            index += _rl[k * 2];
                            if (index > 15)
                                throw new InvalidDataException("The JPEG XR low-pass block is invalid.");
                            temp[index] = _rl[k * 2 + 1];
                            index++;
                        }
                        int skip = _cf == JxrColorFormat.Yuv420 ? 1 : 0;
                        int count = _cf == JxrColorFormat.Yuv420 ? 6 : 14;
                        for (int k = 0; k < count; k++)
                            _blockDc[(k & 1) + 1][ChromaLowpassRemap[skip + (k >> 1)]] = temp[k];
                    }
                    else
                    {
                        int index = 1;
                        for (int k = 0; k < n; k++)
                        {
                            index += _rl[k * 2];
                            if (index > 15)
                                throw new InvalidDataException("The JPEG XR low-pass block is invalid.");
                            coeffs[scanPos[index]] = _rl[k * 2 + 1];
                            scanTotal[index]++;
                            if (scanTotal[index] > scanTotal[index - 1])
                                JxrEntropyContext.SwapScan(scanPos, scanTotal, index);
                            index++;
                        }
                    }
                }
                if (modelBits != 0)
                {
                    if (subsampled && c != 0)
                    {
                        int top = _cf == JxrColorFormat.Yuv420 ? 4 : 8;
                        for (int k = 1; k < top; k++)
                        {
                            Refine(_blockDc[1], k, modelBits, io);
                            Refine(_blockDc[2], k, modelBits, io);
                        }
                    }
                    else
                    {
                        for (int k = 1; k < 16; k++)
                            Refine(coeffs, k, modelBits, io);
                    }
                }
                modelBits = ctx.LpModel.FlcBits[1];
                cbp >>= 1;
            }
            _lm[0] = lm0;
            _lm[1] = lm1;
            UpdateModel(_lm, ctx.LpModel, 1);
        }

        private static void Refine(int[] coeffs, int k, int bits, JxrBitReader io)
        {
            int v = coeffs[k];
            if (v > 0)
                coeffs[k] = (v << bits) + (int)io.GetBits(bits);
            else if (v < 0)
                coeffs[k] = (v << bits) - (int)io.GetBits(bits);
            else
                coeffs[k] = io.GetSignedMagnitude(bits);
        }

        // ── prediction of DC and the low-pass coefficients ───────────────────────

        private int AcPredictionMode()
        {
            int[] c = _blockDc[0];
            int strH = Math.Abs(c[1]) + Math.Abs(c[2]) + Math.Abs(c[3]);
            int strV = Math.Abs(c[4]) + Math.Abs(c[8]) + Math.Abs(c[12]);
            if (_cf != JxrColorFormat.YOnly && _cf != JxrColorFormat.NComponent)
            {
                int[] u = _blockDc[1], v = _blockDc[2];
                strH += Math.Abs(u[1]) + Math.Abs(v[1]);
                if (_cf == JxrColorFormat.Yuv420)
                    strV += Math.Abs(u[2]) + Math.Abs(v[2]);
                else if (_cf == JxrColorFormat.Yuv422)
                {
                    strV += Math.Abs(u[2]) + Math.Abs(v[2]) + Math.Abs(u[6]) + Math.Abs(v[6]);
                    strH += Math.Abs(u[5]) + Math.Abs(v[5]);
                }
                else
                    strV += Math.Abs(u[4]) + Math.Abs(v[4]);
            }
            return strH * 4 < strV ? 1 : (strV * 4 < strH ? 0 : 2);
        }

        private int DcAcPredictionMode(int mbX)
        {
            int dcMode, adMode = 2;
            if (_ctxLeft && _ctxTop)
                dcMode = 3;
            else if (_ctxLeft)
                dcMode = 1;
            else if (_ctxTop)
                dcMode = 0;
            else
            {
                int l = _predDc[0][mbX - 1], t = _prevDc[0][mbX], tl = _prevDc[0][mbX - 1];
                int strH, strV;
                if (_cf == JxrColorFormat.YOnly || _cf == JxrColorFormat.NComponent)
                {
                    strH = Math.Abs(tl - l);
                    strV = Math.Abs(tl - t);
                }
                else
                {
                    int scale = _cf == JxrColorFormat.Yuv420 ? 8 : (_cf == JxrColorFormat.Yuv422 ? 4 : 2);
                    strH = Math.Abs(tl - l) * scale + Math.Abs(_prevDc[1][mbX - 1] - _predDc[1][mbX - 1]) + Math.Abs(_prevDc[2][mbX - 1] - _predDc[2][mbX - 1]);
                    strV = Math.Abs(tl - t) * scale + Math.Abs(_prevDc[1][mbX - 1] - _prevDc[1][mbX]) + Math.Abs(_prevDc[2][mbX - 1] - _prevDc[2][mbX]);
                }
                dcMode = strH * 4 < strV ? 1 : (strV * 4 < strH ? 0 : 2);
            }
            if (dcMode == 1 && _qIndexLp == _prevQp[0][mbX])
                adMode = 1;
            if (dcMode == 0 && _qIndexLp == _predQp[0][mbX - 1])
                adMode = 0;
            return dcMode + (adMode << 2);
        }

        private void PredictDcAc(int mbX)
        {
            int mode = DcAcPredictionMode(mbX);
            int dcMode = mode & 3, adMode = mode & 0xC;
            int planes = (_cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv422) ? 1 : _channels;
            for (int c = 0; c < planes; c++)
            {
                int[] o = _blockDc[c];
                if (dcMode == 1) o[0] += _prevDc[c][mbX];
                else if (dcMode == 0) o[0] += _predDc[c][mbX - 1];
                else if (dcMode == 2) o[0] += (_predDc[c][mbX - 1] + _prevDc[c][mbX]) >> 1;
                if (adMode == 4)
                {
                    int[] r = _prevAd[c];
                    int b = mbX * 6;
                    o[4] += r[b + 3]; o[8] += r[b + 4]; o[12] += r[b + 5];
                }
                else if (adMode == 0)
                {
                    int[] r = _predAd[c];
                    int b = (mbX - 1) * 6;
                    o[1] += r[b]; o[2] += r[b + 1]; o[3] += r[b + 2];
                }
            }
            if (_cf == JxrColorFormat.Yuv420)
            {
                for (int c = 1; c < 3; c++)
                {
                    int[] o = _blockDc[c];
                    if (dcMode == 1) o[0] += _prevDc[c][mbX];
                    else if (dcMode == 0) o[0] += _predDc[c][mbX - 1];
                    else if (dcMode == 2) o[0] += (_predDc[c][mbX - 1] + _prevDc[c][mbX] + 1) >> 1;
                    if (adMode == 4) o[2] += _prevAd[c][mbX * 6 + 1];
                    else if (adMode == 0) o[1] += _predAd[c][(mbX - 1) * 6];
                }
            }
            else if (_cf == JxrColorFormat.Yuv422)
            {
                for (int c = 1; c < 3; c++)
                {
                    int[] o = _blockDc[c];
                    if (dcMode == 1) o[0] += _prevDc[c][mbX];
                    else if (dcMode == 0) o[0] += _predDc[c][mbX - 1];
                    else if (dcMode == 2) o[0] += (_predDc[c][mbX - 1] + _prevDc[c][mbX] + 1) >> 1;
                    if (adMode == 4)
                    {
                        o[4] += _prevAd[c][mbX * 6 + 4];
                        o[2] += _prevAd[c][mbX * 6 + 3];
                        o[6] += o[2];
                    }
                    else if (adMode == 0)
                    {
                        int b = (mbX - 1) * 6;
                        o[4] += _predAd[c][b + 4];
                        o[1] += _predAd[c][b];
                        o[5] += _predAd[c][b + 2];
                    }
                    else if (dcMode == 1)
                    {
                        o[6] += o[2];
                    }
                }
            }
            _orientation = 2 - AcPredictionMode();
        }

        private void UpdatePredictionInfo(int mbX)
        {
            int planes = (_cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv422) ? 1 : _channels;
            for (int c = 0; c < planes; c++)
            {
                int[] p = _blockDc[c];
                _predDc[c][mbX] = p[0];
                _predQp[c][mbX] = _qIndexLp;
                int b = mbX * 6;
                int[] ad = _predAd[c];
                ad[b] = p[1]; ad[b + 1] = p[2]; ad[b + 2] = p[3];
                ad[b + 3] = p[4]; ad[b + 4] = p[8]; ad[b + 5] = p[12];
            }
            if (_cf == JxrColorFormat.Yuv420)
            {
                for (int c = 1; c < 3; c++)
                {
                    int[] p = _blockDc[c];
                    _predDc[c][mbX] = p[0];
                    _predQp[c][mbX] = _qIndexLp;
                    _predAd[c][mbX * 6] = p[1];
                    _predAd[c][mbX * 6 + 1] = p[2];
                }
            }
            else if (_cf == JxrColorFormat.Yuv422)
            {
                for (int c = 1; c < 3; c++)
                {
                    int[] p = _blockDc[c];
                    _predQp[c][mbX] = _qIndexLp;
                    _predDc[c][mbX] = p[0];
                    int b = mbX * 6;
                    _predAd[c][b] = p[1];
                    _predAd[c][b + 1] = p[2];
                    _predAd[c][b + 2] = p[5];
                    _predAd[c][b + 3] = p[6];
                    _predAd[c][b + 4] = p[4];
                }
            }
        }

        private void Dequantize(int mb)
        {
            for (int c = 0; c < _channels; c++)
            {
                int[] dst = _plane.DcLp[c];
                int o = mb * 16;
                dst[o] = _blockDc[c][0] * _quant.Dc[c];
                if (_header.Bands == JxrPlaneHeader.BandsDcOnly)
                    continue;
                int qp = _quant.Lp[_qIndexLp][c];
                int count = 16;
                if (c > 0 && _cf == JxrColorFormat.Yuv420) count = 4;
                else if (c > 0 && _cf == JxrColorFormat.Yuv422) count = 8;
                for (int f = 1; f < count; f++)
                    dst[o + f] = _blockDc[c][f] * qp;
            }
        }

        // ── high pass ───────────────────────────────────────────────────────────

        private static int ReadCbpCode(int symbol, JxrBitReader io)
        {
            switch (symbol)
            {
                case 2:
                {
                    int v = (int)io.GetBits(2);
                    if (v == 0) return 3;
                    if (v == 1) return 5;
                    return CbpPairs[v * 2 + io.GetBit() - 4];
                }
                case 1: return 1 << (int)io.GetBits(2);
                case 3: return 0xf ^ (1 << (int)io.GetBits(2));
                case 4: return 0xf;
                default: return symbol;
            }
        }

        private void DecodeCbp()
        {
            JxrBitReader io = _ioHp;
            var ctx = _ctx;
            int channels = (_cf == JxrColorFormat.NComponent || _cf == JxrColorFormat.Cmyk) ? _channels : 1;
            for (int i = 0; i < channels; i++)
            {
                int cbpY = 0, cbpU = 0, cbpV = 0;
                int num = ReadCbpCode(ctx.CountCbp.Decode(io), io);
                for (int block = 0; block < 4; block++)
                {
                    if ((num & (1 << block)) == 0)
                        continue;
                    int val = ctx.BlockCbp.Decode(io) + 1;
                    int blockCbp = 0;
                    if (val >= 6)
                    {
                        if (io.GetBit() != 0) blockCbp = 0x10;
                        else if (io.GetBit() != 0) blockCbp = 0x20;
                        else blockCbp = 0x30;
                        if (val == 9)
                        {
                            if (io.GetBit() != 0) { }
                            else if (io.GetBit() != 0) val = 10;
                            else val = 11;
                        }
                        val -= 6;
                    }
                    int code = CbpOffset[val];
                    if (CbpFixed[val] != 0)
                        code += (int)io.GetBits(CbpFixed[val]);
                    blockCbp += CbpOut[code];
                    switch (_cf)
                    {
                        case JxrColorFormat.Yuv444:
                            cbpY |= (blockCbp & 0xf) << (block * 4);
                            for (int k = 0; k < 2; k++)
                            {
                                if (((blockCbp >> (k + 4)) & 1) == 0)
                                    continue;
                                int c = ctx.Vlc[1].DecodeRaw(io);
                                // symbol 0..3 of the four-symbol code map to the codes 1, 2, 3, 4 of the luma pattern code
                                c = ReadCbpCode(c == 0 ? 1 : c == 1 ? 2 : c == 2 ? 3 : 4, io);
                                if (k == 0) cbpU |= c << (block * 4);
                                else cbpV |= c << (block * 4);
                            }
                            break;
                        case JxrColorFormat.Yuv420:
                            cbpY |= (blockCbp & 0xf) << (block * 4);
                            cbpU |= ((blockCbp >> 4) & 1) << block;
                            cbpV |= ((blockCbp >> 5) & 1) << block;
                            break;
                        case JxrColorFormat.Yuv422:
                            cbpY |= (blockCbp & 0xf) << (block * 4);
                            for (int k = 0; k < 2; k++)
                            {
                                if (((blockCbp >> (k + 4)) & 1) == 0)
                                    continue;
                                int c = 5;
                                if (io.GetBit() != 0) c = 1;
                                else if (io.GetBit() != 0) c = 4;
                                c <<= Shift422[block];
                                if (k == 0) cbpU |= c;
                                else cbpV |= c;
                            }
                            break;
                        default:
                            cbpY |= blockCbp << (block * 4);
                            break;
                    }
                }
                _diffCbp[i] = cbpY;
                if (_cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv444 || _cf == JxrColorFormat.Yuv422)
                {
                    _diffCbp[1] = cbpU;
                    _diffCbp[2] = cbpV;
                }
            }
        }

        private static int NumOnes(int v)
        {
            int n = 0;
            v &= 0xffff;
            while (v != 0)
            {
                n += OnesTable[v & 0xf];
                v >>= 4;
            }
            return n;
        }

        private static int Saturate(int x)
        {
            if ((uint)(x + 16) >= 32)
                x = x < 0 ? -16 : 15;
            return x;
        }

        private void UpdateCbpModel(int c1, int ones)
        {
            var ctx = _ctx;
            ctx.CbpCount0[c1] = Saturate(ctx.CbpCount0[c1] + ones - 3);
            ctx.CbpCount1[c1] = Saturate(ctx.CbpCount1[c1] + 16 - ones - 3);
            if (ctx.CbpCount0[c1] < 0)
                ctx.CbpState[c1] = ctx.CbpCount0[c1] < ctx.CbpCount1[c1] ? 1 : 2;
            else if (ctx.CbpCount1[c1] < 0)
                ctx.CbpState[c1] = 2;
            else
                ctx.CbpState[c1] = 0;
        }

        private int PredictCbp(int cbp, int mbX, int c)
        {
            int c1 = c != 0 ? 1 : 0;
            if (_ctx.CbpState[c1] == 0)
            {
                if (_ctxLeft)
                {
                    if (_ctxTop) cbp ^= 1;
                    else cbp ^= (_prevCbp[c][mbX] >> 10) & 1;
                }
                else
                    cbp ^= (_predCbp[c][mbX - 1] >> 5) & 1;
                cbp ^= 0x02 & (cbp << 1);
                cbp ^= 0x10 & (cbp << 3);
                cbp ^= 0x20 & (cbp << 1);
                cbp ^= (cbp & 0x33) << 2;
                cbp ^= (cbp & 0xcc) << 6;
                cbp ^= (cbp & 0x3300) << 2;
            }
            else if (_ctx.CbpState[c1] == 2)
                cbp ^= 0xffff;
            UpdateCbpModel(c1, NumOnes(cbp));
            return cbp;
        }

        private int PredictCbp420(int cbp, int mbX, int c)
        {
            if (_ctx.CbpState[1] == 0)
            {
                if (_ctxLeft)
                {
                    if (_ctxTop) cbp ^= 1;
                    else cbp ^= (_prevCbp[c][mbX] >> 2) & 1;
                }
                else
                    cbp ^= (_predCbp[c][mbX - 1] >> 1) & 1;
                cbp ^= 0x02 & (cbp << 1);
                cbp ^= (cbp & 0x3) << 2;
            }
            else if (_ctx.CbpState[1] == 2)
                cbp ^= 0xf;
            UpdateCbpModel(1, NumOnes(cbp) * 4);
            return cbp;
        }

        private int PredictCbp422(int cbp, int mbX, int c)
        {
            if (_ctx.CbpState[1] == 0)
            {
                if (_ctxLeft)
                {
                    if (_ctxTop) cbp ^= 1;
                    else cbp ^= (_prevCbp[c][mbX] >> 6) & 1;
                }
                else
                    cbp ^= (_predCbp[c][mbX - 1] >> 1) & 1;
                cbp ^= (cbp & 0x1) << 1;
                cbp ^= (cbp & 0x3) << 2;
                cbp ^= (cbp & 0xc) << 2;
                cbp ^= (cbp & 0x30) << 2;
            }
            else if (_ctx.CbpState[1] == 2)
                cbp ^= 0xff;
            UpdateCbpModel(1, NumOnes(cbp) * 2);
            return cbp;
        }

        private void PredictCbpAll(int mbX)
        {
            int channels = (_cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv422) ? 1 : _channels;
            for (int i = 0; i < channels; i++)
                _predCbp[i][mbX] = _cbp[i] = PredictCbp(_diffCbp[i], mbX, i);
            if (_cf == JxrColorFormat.Yuv422)
            {
                _predCbp[1][mbX] = _cbp[1] = PredictCbp422(_diffCbp[1], mbX, 1);
                _predCbp[2][mbX] = _cbp[2] = PredictCbp422(_diffCbp[2], mbX, 2);
            }
            else if (_cf == JxrColorFormat.Yuv420)
            {
                _predCbp[1][mbX] = _cbp[1] = PredictCbp420(_diffCbp[1], mbX, 1);
                _predCbp[2][mbX] = _cbp[2] = PredictCbp420(_diffCbp[2], mbX, 2);
            }
        }

        private void DecodeHighpass(int mbX, int mb)
        {
            var ctx = _ctx;
            if (_resetTotals)
                ctx.ResetHighpassTotals();
            if (_frequency && _quant.BitsHp > 0)
            {
                _qIndexHp = DecodeQpIndex(_ioHp, _quant.BitsHp);
                if (_qIndexHp >= _quant.NumHp)
                    throw new InvalidDataException("The JPEG XR quantizer index is out of range.");
            }
            else if (_quant.BitsHp == 0 && _quant.NumHp > 1)
                _qIndexHp = _qIndexLp;

            DecodeCbp();
            PredictCbpAll(mbX);
            DecodeCoefficients(mb);
        }

        private void DecodeCoefficients(int mb)
        {
            var ctx = _ctx;
            int cf = _cf;
            int planes = (cf == JxrColorFormat.Yuv420 || cf == JxrColorFormat.Yuv422) ? 1 : _channels;
            int blocksPerPlane = 4;
            int cbpY = _cbp[0];
            if (cf == JxrColorFormat.Yuv420)
            {
                blocksPerPlane = 6;
                cbpY += (_cbp[1] << 16) + (_cbp[2] << 20);
            }
            else if (cf == JxrColorFormat.Yuv422)
            {
                blocksPerPlane = 8;
                cbpY += (_cbp[1] << 16) + (_cbp[2] << 24);
            }
            int modelBits = ctx.HpModel.FlcBits[0];
            int lm0 = 0, lm1 = 0;
            bool second = false;
            bool chroma = false;
            int[] scanPos = _orientation == 1 ? ctx.VerticalPos : ctx.HorizontalPos;
            int[] scanTotal = _orientation == 1 ? ctx.VerticalTotal : ctx.HorizontalTotal;
            bool skipFlex = _header.Bands == JxrPlaneHeader.BandsNoFlexbits;

            for (int i = 0; i < planes; i++)
            {
                int index = 0;
                for (int block = 0; block < blocksPerPlane; block++)
                {
                    int qp;
                    if (planes > 1) qp = _quant.Hp[_qIndexHp][i];
                    else if (block > 3) qp = _quant.Hp[_qIndexHp][cf == JxrColorFormat.Yuv420 ? block - 3 : block / 2 - 1];
                    else qp = _quant.Hp[_qIndexHp][0];
                    for (int sub = 0; sub < 4; sub++, index++, cbpY >>= 1)
                    {
                        int ch = i, slot;
                        if (block < 4)
                            slot = BlockSlot[index & 15];
                        else if (cf == JxrColorFormat.Yuv420)
                        {
                            ch = block - 3;
                            slot = BlockSlotUv420[sub];
                        }
                        else
                        {
                            ch = 1 + (1 & (block >> 1));
                            slot = (block & 1) * 2 + BlockSlotUv422[sub];
                        }
                        int[] hp = _plane.Hp[ch];
                        int origin = mb * _plane.HpStride[ch] + slot * 16;
                        int n = DecodeHighpassBlock((cbpY & 1) != 0, chroma, hp, origin, modelBits, qp, scanPos, scanTotal, skipFlex);
                        if (second) lm1 += n; else lm0 += n;
                    }
                    if (block == 3)
                    {
                        modelBits = ctx.HpModel.FlcBits[1];
                        second = true;
                        chroma = true;
                    }
                }
                cbpY = _cbp[(i + 1) & 15];
            }
            _lm[0] = lm0;
            _lm[1] = lm1;
            UpdateModel(_lm, ctx.HpModel, 2);
        }

        private int DecodeHighpassBlock(bool coded, bool chroma, int[] hp, int origin, int modelBits, int qp,
                                        int[] scanPos, int[] scanTotal, bool skipFlex)
        {
            var ctx = _ctx;
            int trim = ctx.TrimFlexbits;
            int flex = modelBits - trim;
            if (flex < 0 || skipFlex)
                flex = 0;
            int nonZero = 0;
            if (coded)
                nonZero = DecodeHighpassCoefficients(chroma, hp, origin, qp << modelBits, scanPos, scanTotal);
            if (flex != 0)
            {
                JxrBitReader fl = _ioFlex;
                if (qp + trim == 1)
                {
                    for (int k = 1; k < 16; k++)
                    {
                        int v = hp[origin + k];
                        if (v < 0) hp[origin + k] = v - (int)fl.GetBits(flex);
                        else if (v > 0) hp[origin + k] = v + (int)fl.GetBits(flex);
                        else hp[origin + k] = fl.GetSignedMagnitude(flex);
                    }
                }
                else
                {
                    int q1 = qp << trim;
                    for (int k = 1; k < 16; k++)
                    {
                        int v = hp[origin + k];
                        if (v < 0) hp[origin + k] = v - q1 * (int)fl.GetBits(flex);
                        else if (v > 0) hp[origin + k] = v + q1 * (int)fl.GetBits(flex);
                        else hp[origin + k] = q1 * fl.GetSignedMagnitude(flex);
                    }
                }
            }
            return nonZero;
        }

        private int DecodeHighpassCoefficients(bool chroma, int[] coef, int origin, int qp, int[] scanPos, int[] scanTotal)
        {
            JxrBitReader io = _ioHp;
            var vlc = _ctx.Vlc;
            const int offset = JxrEntropyContext.DcContexts + JxrEntropyContext.ContextsPerBand;
            int b = offset + (chroma ? 3 : 0);
            int loc = 1;
            int index = vlc[b].DecodeBoth(io);
            int sr = index & 1;
            int srn = index >> 2;
            int cont = sr & srn;
            int sign = io.GetBit() != 0 ? -1 : 0;
            int level = (qp ^ sign) - sign;
            if ((index & 2) != 0)
                level *= AbsLevel(vlc[6 + offset + cont], io);
            if (sr == 0)
                loc += DecodeRun(15 - loc, vlc[0], io);
            loc &= 15;
            coef[origin + scanPos[loc]] = level;
            scanTotal[loc]++;
            if (loc != 0 && scanTotal[loc] > scanTotal[loc - 1])
                JxrEntropyContext.SwapScan(scanPos, scanTotal, loc);
            loc = (loc + 1) & 15;
            int n = 1;
            while (srn != 0)
            {
                sr = srn & 1;
                if (sr == 0)
                {
                    loc += DecodeRun(15 - loc, vlc[0], io);
                    if (loc >= 16)
                        return 16;
                }
                index = DecodeIndex(loc + 1, vlc[b + cont + 1], io);
                srn = index >> 1;
                cont &= srn;
                sign = io.GetBit() != 0 ? -1 : 0;
                level = (qp ^ sign) - sign;
                if ((index & 1) != 0)
                    level *= AbsLevel(vlc[6 + offset + cont], io);
                coef[origin + scanPos[loc]] = level;
                scanTotal[loc]++;
                if (loc != 0 && scanTotal[loc] > scanTotal[loc - 1])
                    JxrEntropyContext.SwapScan(scanPos, scanTotal, loc);
                loc = (loc + 1) & 15;
                n++;
                if (n > 16)
                    throw new InvalidDataException("The JPEG XR block has too many coefficients.");
            }
            return n;
        }

        // ── prediction of the high-pass coefficients (inside the macroblock) ─────

        private void PredictAc(int mb)
        {
            int mode = 2 - _orientation;
            if (mode == 2)
                return;
            int planes = (_cf == JxrColorFormat.Yuv420 || _cf == JxrColorFormat.Yuv422) ? 1 : _channels;
            for (int c = 0; c < planes; c++)
            {
                int[] hp = _plane.Hp[c];
                int baseIndex = mb * _plane.HpStride[c];
                if (mode == 1)
                {
                    foreach (int slot in TopSlots)
                        AddFrom(hp, baseIndex + slot * 16, baseIndex + (slot - 1) * 16, TopFreq);
                }
                else
                {
                    for (int slot = 4; slot < 16; slot++)
                        AddFrom(hp, baseIndex + slot * 16, baseIndex + (slot - 4) * 16, LeftFreq);
                }
            }
            if (_cf == JxrColorFormat.Yuv420)
            {
                for (int c = 1; c < 3; c++)
                {
                    int[] hp = _plane.Hp[c];
                    int baseIndex = mb * _plane.HpStride[c];
                    if (mode == 1)
                    {
                        AddFrom(hp, baseIndex + 16, baseIndex, TopFreq);
                        AddFrom(hp, baseIndex + 48, baseIndex + 32, TopFreq);
                    }
                    else
                    {
                        AddFrom(hp, baseIndex + 32, baseIndex, LeftFreq);
                        AddFrom(hp, baseIndex + 48, baseIndex + 16, LeftFreq);
                    }
                }
            }
            else if (_cf == JxrColorFormat.Yuv422)
            {
                for (int c = 1; c < 3; c++)
                {
                    int[] hp = _plane.Hp[c];
                    int baseIndex = mb * _plane.HpStride[c];
                    if (mode == 1)
                    {
                        for (int slot = 0; slot < 8; slot++)
                            if ((slot & 3) != 0)
                                AddFrom(hp, baseIndex + slot * 16, baseIndex + (slot - 1) * 16, TopFreq);
                    }
                    else
                    {
                        for (int slot = 4; slot < 8; slot++)
                            AddFrom(hp, baseIndex + slot * 16, baseIndex + (slot - 4) * 16, LeftFreq);
                    }
                }
            }
        }

        private static void AddFrom(int[] hp, int dst, int src, int[] freqs)
        {
            for (int i = 0; i < freqs.Length; i++)
                hp[dst + freqs[i]] += hp[src + freqs[i]];
        }
    }
}
