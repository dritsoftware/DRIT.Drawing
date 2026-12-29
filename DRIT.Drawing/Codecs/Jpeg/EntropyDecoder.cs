using System;
using System.Collections.Generic;
using System.IO;

namespace DRIT.Drawing.Codecs.Jpeg
{
    internal sealed class EntropyDecoder
    {
        private readonly FrameHeader _frame;
        private readonly ScanHeader _scan;
        private readonly QuantizationTable?[] _quantTables;
        private readonly HuffmanTable?[] _dcTables;
        private readonly HuffmanTable?[] _acTables;
        private readonly int _restartInterval;

        /// <summary>Edge of the decoded block in samples: 8 for the full size, 4, 2 or 1 for a reduced decode.</summary>
        public int BlockSize { get; set; } = 8;

        /// <summary>
        /// When true (the lenient default of the library), a scan that is cut short or damaged is decoded as far as it goes, as libjpeg
        /// and the browsers do: the blocks that could not be read stay mid-grey (all coefficients zero), the decoder resynchronises at the
        /// next restart marker, and <see cref="Warnings"/> says so. When false any such defect is an exception.
        /// </summary>
        public bool Lenient { get; set; }

        /// <summary>What was left out in lenient mode.</summary>
        public List<string> Warnings { get; } = new List<string>();

        /// <summary>The number of the restart marker that began each segment (-1 for the first), as <see cref="JpegReader.SegmentMarkers"/>; null when in sequence.</summary>
        public IReadOnlyList<int>? SegmentMarkers { get; set; }

        public EntropyDecoder(
            FrameHeader frame,
            ScanHeader scan,
            QuantizationTable?[] quantTables,
            HuffmanTable?[] dcTables,
            HuffmanTable?[] acTables,
            int restartInterval)
        {
            _frame = frame ?? throw new ArgumentNullException(nameof(frame));
            _scan = scan ?? throw new ArgumentNullException(nameof(scan));
            _quantTables = quantTables ?? throw new ArgumentNullException(nameof(quantTables));
            _dcTables = dcTables ?? throw new ArgumentNullException(nameof(dcTables));
            _acTables = acTables ?? throw new ArgumentNullException(nameof(acTables));
            _restartInterval = restartInterval;
        }

        public EntropyDecodeResult Decode(IReadOnlyList<byte[]> entropySegments)
        {
            if (entropySegments == null) throw new ArgumentNullException(nameof(entropySegments));

            int componentCount = _frame.Components.Length;
            if (componentCount == 0)
                throw new InvalidDataException("Frame has no components.");

            int maxH = 1;
            int maxV = 1;
            for (int i = 0; i < componentCount; i++)
            {
                maxH = Math.Max(maxH, _frame.Components[i].HSampling);
                maxV = Math.Max(maxV, _frame.Components[i].VSampling);
            }

            int mcuWidth = 8 * maxH;
            int mcuHeight = 8 * maxV;
            int mcuCountX = (_frame.Width + mcuWidth - 1) / mcuWidth;
            int mcuCountY = (_frame.Height + mcuHeight - 1) / mcuHeight;

            var planes = new byte[componentCount][];
            var planeWidths = new int[componentCount];
            var planeHeights = new int[componentCount];

            for (int i = 0; i < componentCount; i++)
            {
                int h = _frame.Components[i].HSampling;
                int v = _frame.Components[i].VSampling;
                int width = mcuCountX * h * BlockSize;
                int height = mcuCountY * v * BlockSize;
                planeWidths[i] = width;
                planeHeights[i] = height;
                int planeLength = CodecValidation.CheckedBufferLength(checked((long)width * height), "JPEG component plane");
                planes[i] = new byte[planeLength];
                if (Lenient)
                    { byte[] grey = planes[i]; for (int g = 0; g < grey.Length; g++) grey[g] = 128; } // a block that is never decoded is the grey of zero coefficients
            }

            var scanToFrame = new int[_scan.Components.Length];
            for (int i = 0; i < _scan.Components.Length; i++)
            {
                byte id = _scan.Components[i].ComponentId;
                int found = -1;
                for (int j = 0; j < componentCount; j++)
                {
                    if (_frame.Components[j].Id == id)
                    {
                        found = j;
                        break;
                    }
                }

                if (found < 0)
                    throw new InvalidDataException($"SOS references unknown component id {id}.");
                scanToFrame[i] = found;
            }

            var dcPredictors = new int[componentCount];
            var coeffs = new int[64];
            var blockPixels = new byte[64];
            int n = BlockSize;
            int decodedMcus = 0;
            int decodedGood = 0;

            // A scan with a single component is non-interleaved: its MCU is one block, in raster order, over the
            // component's own ceil(width/8) x ceil(height/8) grid, whatever sampling factors the frame declares.
            bool nonInterleaved = _scan.Components.Length == 1;
            int scanMcuCountX = mcuCountX, scanMcuCountY = mcuCountY;
            if (nonInterleaved)
            {
                var only = _frame.Components[scanToFrame[0]];
                scanMcuCountX = (((_frame.Width * only.HSampling + maxH - 1) / maxH) + 7) / 8;
                scanMcuCountY = (((_frame.Height * only.VSampling + maxV - 1) / maxV) + 7) / 8;
            }
            int totalMcus = scanMcuCountX * scanMcuCountY;

            int interval = -1;          // the restart interval that the segment being decoded holds
            int segmentIndex = -1;
            int firstFailure = -1;      // the first MCU that could not be decoded in lenient mode
            Exception? failure = null;
            foreach (byte[] entropySegment in entropySegments)
            {
                segmentIndex++;
                if (Lenient && _restartInterval > 0 && SegmentMarkers != null && segmentIndex > 0 && segmentIndex < SegmentMarkers.Count)
                {
                    // libjpeg's resynchronisation: a marker one or two ahead of the expected one means the data of that many
                    // intervals is lost; one or two behind is a stale marker whose data is dropped; anything else is taken as it is.
                    int distance = (SegmentMarkers[segmentIndex] - (interval & 7) + 8) & 7;
                    if (distance == 6 || distance == 7)
                        continue;
                    interval += 1 + (distance == 1 || distance == 2 ? distance : 0);
                }
                else
                    interval++;

                int segmentFirst = _restartInterval > 0 ? interval * _restartInterval : 0;
                if (Lenient)
                {
                    if (segmentFirst >= totalMcus)
                        break;
                    decodedMcus = segmentFirst;
                }

                var reader = new BitReader(entropySegment);
                int segmentMcuCount = _restartInterval > 0
                    ? Math.Min(_restartInterval, totalMcus - decodedMcus)
                    : totalMcus - decodedMcus;

                for (int segmentMcu = 0; segmentMcu < segmentMcuCount; segmentMcu++)
                {
                    int mcuX = decodedMcus % scanMcuCountX;
                    int mcuY = decodedMcus / scanMcuCountX;
                    try
                    {
                    for (int scanIndex = 0; scanIndex < _scan.Components.Length; scanIndex++)
                    {
                        int frameIndex = scanToFrame[scanIndex];
                        var frameComponent = _frame.Components[frameIndex];
                        var scanComponent = _scan.Components[scanIndex];

                        var quant = _quantTables[frameComponent.QuantizationTableId]
                            ?? throw new InvalidDataException($"Missing quantization table {frameComponent.QuantizationTableId}.");
                        var dcTable = _dcTables[scanComponent.DcTableId]
                            ?? throw new InvalidDataException($"Missing DC Huffman table {scanComponent.DcTableId}.");
                        var acTable = _acTables[scanComponent.AcTableId]
                            ?? throw new InvalidDataException($"Missing AC Huffman table {scanComponent.AcTableId}.");

                        int hSamples = nonInterleaved ? 1 : frameComponent.HSampling;
                        int vSamples = nonInterleaved ? 1 : frameComponent.VSampling;

                        for (int v = 0; v < vSamples; v++)
                        {
                            for (int h = 0; h < hSamples; h++)
                            {
                                DecodeBlock(reader, dcTable, acTable, ref dcPredictors[frameIndex], coeffs);
                                Dequantize(coeffs, quant.Coefficients);
                                IdctTransform.TransformReducedBlock(coeffs, n, blockPixels);

                                int dstX = (mcuX * hSamples + h) * n;
                                int dstY = (mcuY * vSamples + v) * n;
                                WriteBlock(
                                    planes[frameIndex],
                                    planeWidths[frameIndex],
                                    planeHeights[frameIndex],
                                    blockPixels,
                                    dstX,
                                    dstY,
                                    n);
                            }
                        }
                    }
                    }
                    catch (Exception ex) when (Lenient && (ex is InvalidDataException || ex is EndOfStreamException))
                    {
                        // The rest of this interval cannot be trusted; it stays grey and the next restart marker resynchronises.
                        if (firstFailure < 0)
                        {
                            firstFailure = decodedMcus;
                            failure = ex;
                        }
                        decodedMcus = Math.Min(totalMcus, decodedMcus + (segmentMcuCount - segmentMcu));
                        decodedGood += segmentMcu;
                        goto NextSegment;
                    }

                    decodedMcus++;
                }

                decodedGood += segmentMcuCount;
            NextSegment:
                if (_restartInterval > 0 && decodedMcus < totalMcus)
                    Array.Clear(dcPredictors, 0, dcPredictors.Length);

            }

            if (Lenient)
            {
                // A file that ends before the first block (only headers) is a grey picture, as in libjpeg; damaged data in the
                // first block, with nothing before it, is not a picture.
                if (decodedGood == 0 && totalMcus > 0 && !(failure == null || failure is EndOfStreamException || failure.InnerException is EndOfStreamException || failure.Message.Contains("Unexpected end")))
                    throw failure != null
                        ? new InvalidDataException("The JPEG scan holds no readable data: " + failure.Message, failure)
                        : new InvalidDataException("JPEG entropy data ended before all MCUs were decoded.");
                if (decodedGood < totalMcus)
                    Warnings.Add($"The JPEG scan is cut short or damaged{(failure != null ? " (" + failure.Message.TrimEnd('.') + ")" : "")}: {decodedGood} of {totalMcus}  blocks (MCUs) were read and the rest of the picture is grey.");
            }
            else if (decodedMcus != totalMcus)
                throw new InvalidDataException("JPEG entropy data ended before all MCUs were decoded.");

            return new EntropyDecodeResult(
                planes,
                planeWidths,
                planeHeights,
                maxH,
                maxV,
                mcuCountX,
                mcuCountY);
        }

        private static void DecodeBlock(
            BitReader reader,
            HuffmanTable dcTable,
            HuffmanTable acTable,
            ref int dcPredictor,
            int[] coeffs)
        {
            Array.Clear(coeffs, 0, 64);

            int dcLength = dcTable.Decode(reader);
            if (dcLength > 16)
                throw new InvalidDataException("JPEG DC coefficient size is invalid.");
            int dcDiff = ReceiveAndExtend(reader, dcLength);
            dcPredictor = checked(dcPredictor + dcDiff);
            if (dcPredictor < short.MinValue || dcPredictor > short.MaxValue)
                throw new InvalidDataException("JPEG DC predictor exceeds the supported coefficient range.");
            coeffs[0] = dcPredictor;

            int k = 1;
            while (k < 64)
            {
                int rs = acTable.Decode(reader);
                int run = (rs >> 4) & 0xF;
                int size = rs & 0xF;

                if (size > 15)
                    throw new InvalidDataException("JPEG AC coefficient size is invalid.");

                if (size == 0)
                {
                    if (run == 15)
                    {
                        if (k + 16 > 64)
                            throw new InvalidDataException("JPEG AC zero run exceeds the coefficient block.");
                        k += 16;
                        continue;
                    }

                    break;
                }

                k += run;
                if (k >= 64)
                    throw new InvalidDataException("JPEG AC run exceeds the coefficient block.");

                int value = ReceiveAndExtend(reader, size);
                coeffs[QuantizationTable.ZigZagOrder[k]] = value;
                k++;
            }
        }

        private static int ReceiveAndExtend(BitReader reader, int bitCount)
        {
            if (bitCount == 0)
                return 0;
            if (bitCount > 16)
                throw new InvalidDataException("JPEG coefficient bit count is invalid.");

            int value = reader.ReadBits(bitCount);
            int threshold = 1 << (bitCount - 1);
            if (value < threshold)
                value -= (1 << bitCount) - 1;
            return value;
        }

        private static void Dequantize(int[] coeffs, int[] quant)
        {
            for (int i = 0; i < 64; i++)
            {
                long value = (long)coeffs[i] * quant[i];
                if (value < int.MinValue || value > int.MaxValue)
                    throw new InvalidDataException("JPEG dequantized coefficient exceeds the supported range.");
                coeffs[i] = (int)value;
            }
        }

        private static void WriteBlock(
            byte[] plane,
            int planeWidth,
            int planeHeight,
            byte[] block,
            int dstX,
            int dstY,
            int n)
        {
            for (int y = 0; y < n; y++)
            {
                int py = dstY + y;
                if ((uint)py >= (uint)planeHeight)
                    continue;

                int srcRow = y * n;
                int dstRow = py * planeWidth;
                for (int x = 0; x < n; x++)
                {
                    int px = dstX + x;
                    if ((uint)px >= (uint)planeWidth)
                        continue;

                    plane[dstRow + px] = block[srcRow + x];
                }
            }
        }
    }

    internal sealed class EntropyDecodeResult
    {
        public EntropyDecodeResult(
            byte[][] planes,
            int[] planeWidths,
            int[] planeHeights,
            int maxHorizontalSampling,
            int maxVerticalSampling,
            int mcuCountX,
            int mcuCountY)
        {
            Planes = planes;
            PlaneWidths = planeWidths;
            PlaneHeights = planeHeights;
            MaxHorizontalSampling = maxHorizontalSampling;
            MaxVerticalSampling = maxVerticalSampling;
            McuCountX = mcuCountX;
            McuCountY = mcuCountY;
        }

        public byte[][] Planes { get; }
        public int[] PlaneWidths { get; }
        public int[] PlaneHeights { get; }
        public int MaxHorizontalSampling { get; }
        public int MaxVerticalSampling { get; }
        public int McuCountX { get; }
        public int McuCountY { get; }
    }
}
