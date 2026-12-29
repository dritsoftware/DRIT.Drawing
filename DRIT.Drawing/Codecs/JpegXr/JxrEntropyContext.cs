using System;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>The adaptive state of the entropy decoder of one plane of one tile (the coding context of the reference decoder).</summary>
    internal sealed class JxrEntropyContext
    {
        public const int ContextsPerBand = 8;   // CONTEXTX
        public const int DcContexts = 5;        // CTDC
        public const int VlcCount = DcContexts + 2 * ContextsPerBand;

        private static readonly int[] Alphabets = { 5, 4, 8, 7, 7, 12, 6, 6, 12, 6, 6, 7, 7, 12, 6, 6, 12, 6, 6, 7, 7 };
        private static readonly int[] LowpassScan = { 0, 1, 4, 5, 2, 8, 6, 9, 3, 12, 10, 7, 13, 11, 14, 15 };
        private static readonly int[] VerticalScan = { 0, 4, 8, 5, 1, 12, 9, 6, 2, 13, 3, 15, 7, 10, 14, 11 };

        public readonly JxrVlc[] Vlc = new JxrVlc[VlcCount];
        public readonly JxrVlc BlockCbp;        // NUM_BLKCBPHP
        public readonly JxrVlc CountCbp;        // NUM_CBPHP

        /// <summary>The adaptive coefficient normalisation of one band: number of refinement bits and its state.</summary>
        public sealed class Model
        {
            public readonly int[] FlcBits = new int[2];
            public readonly int[] FlcState = new int[2];
        }

        public readonly Model DcModel = new Model(), LpModel = new Model(), HpModel = new Model();

        public readonly int[] LowpassPos = new int[16], LowpassTotal = new int[16];
        public readonly int[] HorizontalPos = new int[16], HorizontalTotal = new int[16];
        public readonly int[] VerticalPos = new int[16], VerticalTotal = new int[16];

        public int LpCountMax, LpCountZero;
        public readonly int[] CbpCount0 = new int[2], CbpCount1 = new int[2], CbpState = new int[2];
        public int TrimFlexbits;

        public JxrEntropyContext(int cbpAlphabet)
        {
            for (int i = 0; i < VlcCount; i++)
                Vlc[i] = new JxrVlc(Alphabets[i]);
            BlockCbp = new JxrVlc(cbpAlphabet);
            CountCbp = new JxrVlc(5);
            Reset();
        }

        /// <summary>Starts the adaptation of a new tile: tables, scans, models.</summary>
        public void Reset()
        {
            BlockCbp.Reset();
            CountCbp.Reset();
            for (int i = 0; i < VlcCount; i++)
                Vlc[i].Reset();
            AdaptLowpass();
            AdaptHighpass();
            for (int i = 0; i < 16; i++)
            {
                LowpassPos[i] = LowpassScan[i];
                HorizontalPos[i] = LowpassScan[i];
                VerticalPos[i] = VerticalScan[i];
            }
            ResetModels();
        }

        private void ResetModels()
        {
            Array.Clear(DcModel.FlcState, 0, 2);
            Array.Clear(LpModel.FlcState, 0, 2);
            Array.Clear(HpModel.FlcState, 0, 2);
            DcModel.FlcBits[0] = DcModel.FlcBits[1] = 8;
            LpModel.FlcBits[0] = LpModel.FlcBits[1] = 4;
            HpModel.FlcBits[0] = HpModel.FlcBits[1] = 0;
            LpCountMax = LpCountZero = 1;
            CbpCount0[0] = CbpCount0[1] = -4;
            CbpCount1[0] = CbpCount1[1] = 4;
            CbpState[0] = CbpState[1] = 0;
        }

        /// <summary>Resets the scan totals every 16 macroblocks of a row (ResetTotalsAdaptiveScanLP).</summary>
        public void ResetLowpassTotals() => ResetTotals(LowpassTotal);

        public void ResetHighpassTotals()
        {
            ResetTotals(HorizontalTotal);
            ResetTotals(VerticalTotal);
        }

        private static void ResetTotals(int[] totals)
        {
            totals[0] = 32767;
            int w = 32;
            for (int k = 1; k < 16; k++)
            {
                totals[k] = w;
                w -= 2;
            }
        }

        public void AdaptDc()
        {
            for (int k = 2; k < 5; k++)
                Vlc[k].Adapt();
        }

        public void AdaptLowpass()
        {
            for (int k = 0; k < ContextsPerBand + DcContexts; k++)
                Vlc[k].Adapt();
        }

        public void AdaptHighpass()
        {
            BlockCbp.Adapt();
            CountCbp.Adapt();
            for (int k = 0; k < ContextsPerBand; k++)
                Vlc[k + ContextsPerBand + DcContexts].Adapt();
        }

        public static void SwapScan(int[] pos, int[] total, int i)
        {
            int t = total[i]; total[i] = total[i - 1]; total[i - 1] = t;
            t = pos[i]; pos[i] = pos[i - 1]; pos[i - 1] = t;
        }
    }
}
