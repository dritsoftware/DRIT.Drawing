using System;
using System.IO;

namespace DRIT.Drawing.Codecs.Jpeg
{
    /// <summary>
    /// Which of the 64 coefficients of a block a progressive decode keeps. A full-size decode needs all of them; a reduced-size
    /// decode (the blocks decoded at 4, 2 or 1 sample a side) only needs the ones that reach the output.
    /// </summary>
    internal sealed class CoefficientLayout
    {
        private readonly int[] _slotOfNatural;

        private CoefficientLayout(int[] slotOfNatural, int slotCount, bool onlyDc)
        {
            _slotOfNatural = slotOfNatural;
            SlotCount = slotCount;
            OnlyDc = onlyDc;
        }

        /// <summary>All 64 coefficients: the layout of a full-size decode.</summary>
        public static CoefficientLayout Full { get; } = Create(Enumerable64(), onlyDc: false);

        /// <summary>
        /// The layout for a decode to blocks of <paramref name="blockSize"/> samples a side: 8 keeps everything, 1 keeps only the DC
        /// coefficient (the sample is DC / 8, whatever the other coefficients are), 2 and 4 keep the coefficients that
        /// <see cref="IdctTransform.UsesCoefficient"/> reports as reaching the output.
        /// </summary>
        public static CoefficientLayout For(int blockSize)
        {
            if (blockSize >= 8)
                return Full;
            if (blockSize == 1)
                return Create(new[] { 0 }, onlyDc: true);

            var kept = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 64; i++)
            {
                if (IdctTransform.UsesCoefficient(blockSize, i % 8) && IdctTransform.UsesCoefficient(blockSize, i / 8))
                    kept.Add(i);
            }
            return Create(kept.ToArray(), onlyDc: false);
        }

        private static int[] Enumerable64()
        {
            var all = new int[64];
            for (int i = 0; i < 64; i++)
                all[i] = i;
            return all;
        }

        private static CoefficientLayout Create(int[] kept, bool onlyDc)
        {
            var slots = new int[64];
            for (int i = 0; i < 64; i++)
                slots[i] = -1;
            for (int s = 0; s < kept.Length; s++)
                slots[kept[s]] = s;
            return new CoefficientLayout(slots, kept.Length, onlyDc);
        }

        /// <summary>Number of coefficients stored per block.</summary>
        public int SlotCount { get; }

        /// <summary>Only the DC coefficient is kept, so the scans that carry the others are not decoded at all.</summary>
        public bool OnlyDc { get; }

        /// <summary>
        /// Some coefficients are not stored. A refinement scan still has to know which of them are non-zero (the number of correction
        /// bits it reads depends on it), so a bit is kept for each.
        /// </summary>
        public bool NeedsNonZeroMask => SlotCount < 64 && !OnlyDc;

        public int SlotOf(int naturalIndex) => _slotOfNatural[naturalIndex];
    }

    internal sealed class CoefficientBuffer
    {
        private readonly short[]?[] _componentData;
        private readonly ulong[]?[]? _nonZeroMasks;
        private readonly int[] _blocksX;
        private readonly int[] _blocksY;
        private readonly CoefficientLayout _layout;

        public CoefficientBuffer(FrameHeader frame, CoefficientLayout? layout = null)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));

            _layout = layout ?? CoefficientLayout.Full;
            Frame = frame;
            ComponentCount = frame.Components.Length;

            int maxH = 1;
            int maxV = 1;
            for (int i = 0; i < ComponentCount; i++)
            {
                maxH = Math.Max(maxH, frame.Components[i].HSampling);
                maxV = Math.Max(maxV, frame.Components[i].VSampling);
            }

            MaxHorizontalSampling = maxH;
            MaxVerticalSampling = maxV;
            McuCountX = (frame.Width + (8 * maxH) - 1) / (8 * maxH);
            McuCountY = (frame.Height + (8 * maxV) - 1) / (8 * maxV);

            _componentData = new short[ComponentCount][];
            if (_layout.NeedsNonZeroMask)
                _nonZeroMasks = new ulong[ComponentCount][];
            _blocksX = new int[ComponentCount];
            _blocksY = new int[ComponentCount];

            for (int i = 0; i < ComponentCount; i++)
            {
                int bx = McuCountX * frame.Components[i].HSampling;
                int by = McuCountY * frame.Components[i].VSampling;
                long blockCount = (long)bx * by;
                long coefficientCount = blockCount * _layout.SlotCount;
                CodecValidation.CheckedBufferLength(checked(coefficientCount * sizeof(short)), "JPEG coefficient buffer");
                _blocksX[i] = bx;
                _blocksY[i] = by;
                _componentData[i] = new short[checked((int)coefficientCount)];
                if (_nonZeroMasks != null)
                {
                    CodecValidation.CheckedBufferLength(checked(blockCount * sizeof(ulong)), "JPEG coefficient mask");
                    _nonZeroMasks[i] = new ulong[checked((int)blockCount)];
                }
            }
        }

        public FrameHeader Frame { get; }
        public int ComponentCount { get; }
        public int MaxHorizontalSampling { get; }
        public int MaxVerticalSampling { get; }
        public int McuCountX { get; }
        public int McuCountY { get; }

        /// <summary>The coefficients of the blocks that are kept; the scans of the others need not be decoded.</summary>
        public CoefficientLayout Layout => _layout;

        public int GetBlocksX(int componentIndex) => _blocksX[componentIndex];
        public int GetBlocksY(int componentIndex) => _blocksY[componentIndex];

        public short GetCoefficient(int componentIndex, int blockX, int blockY, int naturalIndex)
        {
            int slot = _layout.SlotOf(naturalIndex);
            if (slot >= 0)
                return _componentData[componentIndex]![(((blockY * _blocksX[componentIndex]) + blockX) * _layout.SlotCount) + slot];

            // A coefficient that is not kept reads as 1 when it is non-zero: only whether it is zero matters to the scan.
            if (_nonZeroMasks == null)
                return 0;
            ulong mask = _nonZeroMasks[componentIndex]![(blockY * _blocksX[componentIndex]) + blockX];
            return ((mask >> naturalIndex) & 1UL) != 0 ? (short)1 : (short)0;
        }

        public void SetCoefficient(int componentIndex, int blockX, int blockY, int naturalIndex, short value)
        {
            int slot = _layout.SlotOf(naturalIndex);
            if (slot >= 0)
            {
                _componentData[componentIndex]![(((blockY * _blocksX[componentIndex]) + blockX) * _layout.SlotCount) + slot] = value;
                return;
            }

            if (_nonZeroMasks == null)
                return;
            ref ulong mask = ref _nonZeroMasks[componentIndex]![(blockY * _blocksX[componentIndex]) + blockX];
            if (value != 0)
                mask |= 1UL << naturalIndex;
            else
                mask &= ~(1UL << naturalIndex);
        }

        public void AddCoefficient(int componentIndex, int blockX, int blockY, int naturalIndex, short delta)
        {
            int slot = _layout.SlotOf(naturalIndex);
            if (slot < 0)
                return; // a coefficient that is not kept is already known to be non-zero, and its value is of no use

            int offset = (((blockY * _blocksX[componentIndex]) + blockX) * _layout.SlotCount) + slot;
            short[] data = _componentData[componentIndex]!;
            data[offset] = (short)(data[offset] + delta);
        }

        /// <summary>The block multiplied by the quantisation table into <paramref name="destination"/> (natural order); coefficients that are not kept are zero.</summary>
        public void Dequantize(int componentIndex, int blockX, int blockY, int[] quantization, int[] destination)
        {
            short[] data = _componentData[componentIndex]
                ?? throw new InvalidOperationException("The coefficients of this component have been released.");
            int offset = ((blockY * _blocksX[componentIndex]) + blockX) * _layout.SlotCount;

            if (_layout.SlotCount == 64)
            {
                for (int i = 0; i < 64; i++)
                    destination[i] = data[offset + i] * quantization[i];
                return;
            }

            Array.Clear(destination, 0, 64);
            for (int i = 0; i < 64; i++)
            {
                int slot = _layout.SlotOf(i);
                if (slot >= 0)
                    destination[i] = data[offset + slot] * quantization[i];
            }
        }

        /// <summary>Frees the coefficients of a component once its samples have been built, so the peak of a large decode is lower.</summary>
        public void Release(int componentIndex)
        {
            _componentData[componentIndex] = null;
            if (_nonZeroMasks != null)
                _nonZeroMasks[componentIndex] = null;
        }
    }
}
