using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Metafile.Emf.Records.StateRecordTypes;
using DRIT.Drawing.Rendering.Gdi;

namespace DRIT.Drawing.Rendering.EmfPlus
{
    /// <summary>One EMF+ record: its type, flags and data, and the object it defines (decoded once).</summary>
    internal sealed class PlusOp
    {
        public ushort Type;
        public ushort Flags;
        public byte[] Data = Array.Empty<byte>();

        /// <summary>The decoded object of an object record, when it could be decoded.</summary>
        public object? Object;

        /// <summary>An object record whose data is damaged.</summary>
        public bool Damaged;
    }

    /// <summary>
    /// The EMF+ records of a metafile in the order of the file, grouped by the EMF comment record that carries them (the EMF records between two comments matter
    /// only after a GetDC record), with the objects decoded. The player plays them when <see cref="Usable"/> says the picture can be drawn from them.
    /// </summary>
    internal sealed class EmfPlusScript
    {
        public const ushort Header = 0x4001, EndOfFile = 0x4002, Comment = 0x4003, GetDC = 0x4004, MultiFormatStart = 0x4005, MultiFormatSection = 0x4006, MultiFormatEnd = 0x4007,
            Object = 0x4008, Clear = 0x4009, FillRects = 0x400A, DrawRects = 0x400B, FillPolygon = 0x400C, DrawLines = 0x400D, FillEllipse = 0x400E, DrawEllipse = 0x400F,
            FillPie = 0x4010, DrawPie = 0x4011, DrawArc = 0x4012, FillRegion = 0x4013, FillPath = 0x4014, DrawPath = 0x4015, FillClosedCurve = 0x4016, DrawClosedCurve = 0x4017,
            DrawCurve = 0x4018, DrawBeziers = 0x4019, DrawImage = 0x401A, DrawImagePoints = 0x401B, DrawString = 0x401C, SetRenderingOrigin = 0x401D, SetAntiAliasMode = 0x401E,
            SetTextRenderingHint = 0x401F, SetTextContrast = 0x4020, SetInterpolationMode = 0x4021, SetPixelOffsetMode = 0x4022, SetCompositingMode = 0x4023,
            SetCompositingQuality = 0x4024, Save = 0x4025, Restore = 0x4026, BeginContainer = 0x4027, BeginContainerNoParams = 0x4028, EndContainer = 0x4029,
            SetWorldTransform = 0x402A, ResetWorldTransform = 0x402B, MultiplyWorldTransform = 0x402C, TranslateWorldTransform = 0x402D, ScaleWorldTransform = 0x402E,
            RotateWorldTransform = 0x402F, SetPageTransform = 0x4030, ResetClip = 0x4031, SetClipRect = 0x4032, SetClipPath = 0x4033, SetClipRegion = 0x4034, OffsetClip = 0x4035,
            DrawDriverString = 0x4036, StrokeFillPath = 0x4037, SerializableObject = 0x4038, SetTSGraphics = 0x4039, SetTSClip = 0x403A;

        private const uint EmfPlusId = 0x2B464D45;
        private const int MaxOps = 5_000_000;

        /// <summary>The records of each EMF comment that carries EMF+ records, in the order of the comments.</summary>
        public List<List<PlusOp>> Comments { get; } = new();

        /// <summary>The metafile is EMF+ Dual: it also has the EMF records of the same picture.</summary>
        public bool Dual { get; private set; }

        /// <summary>The file has an EMF+ header.</summary>
        public bool HasHeader { get; private set; }

        public float DpiX { get; private set; } = 96;

        public float DpiY { get; private set; } = 96;

        /// <summary>The reference device is a video display (the display unit is a pixel).</summary>
        public bool VideoDisplay { get; private set; }

        /// <summary>Every record can be played and every object is decoded: a dual file is then drawn from the EMF+ records, as GDI+ does.</summary>
        public bool Usable { get; private set; } = true;

        /// <summary>The first reason the picture cannot be drawn from the EMF+ records alone (a diagnostic code), or null.</summary>
        public string? Reason { get; private set; }

        public int OpCount { get; private set; }

        /// <summary>Collects the EMF+ records of a document: the EMF comments of an EMF file, or the stream of a file that has only EMF+ records.</summary>
        public static EmfPlusScript? Build(Metafile.MetafileDocument document, PlaybackLog log)
        {
            var script = new EmfPlusScript();
            var pending = new Dictionary<int, PendingObject>();
            bool any = false;

            if (document.Format == Metafile.MetafileFormat.EmfPlus && document.RawEmfPlus is { Length: > 8 } raw)
            {
                // DataSize, the identifier, then the records
                script.Add(raw, 8, pending, log);
                any = true;
            }
            else
            {
                foreach (var record in document.EmfRecords)
                {
                    if (record is not EMR_COMMENT comment) continue;
                    var data = comment.CommentData;
                    if (data == null || data.Length < 4 || BitConverter.ToUInt32(data, 0) != EmfPlusId) continue;
                    script.Add(data, 4, pending, log);
                    any = true;
                }
            }

            return any && script.HasHeader ? script : null;
        }

        private sealed class PendingObject
        {
            public int Type;
            public uint Total;
            public MemoryStream Bytes = new();
        }

        private void Add(byte[] data, int start, Dictionary<int, PendingObject> pending, PlaybackLog log)
        {
            var ops = new List<PlusOp>();
            Comments.Add(ops);
            int pos = start;
            while (pos + 12 <= data.Length)
            {
                ushort type = BitConverter.ToUInt16(data, pos);
                ushort flags = BitConverter.ToUInt16(data, pos + 2);
                uint size = BitConverter.ToUInt32(data, pos + 4);
                uint dataSize = BitConverter.ToUInt32(data, pos + 8);
                if (type < Header || type > SetTSClip || size < 12 || dataSize > size - 12 || pos + (long)size > data.Length)
                {
                    log.Note("EmfPlusRecordInvalid");
                    Usable = false;
                    Reason ??= "EmfPlusRecordInvalid";
                    break;
                }

                if (++OpCount > MaxOps) { log.Note("RecordLimitReached"); break; }
                var payload = new byte[dataSize];
                Buffer.BlockCopy(data, pos + 12, payload, 0, (int)dataSize);
                pos += (int)size;

                var op = new PlusOp { Type = type, Flags = flags, Data = payload };
                if (type == Object && !AssembleObject(op, pending)) continue;
                if (type == Object) DecodeObject(op, log);
                ops.Add(op);
                Inspect(op);
            }
        }

        // an object longer than a record is split: every record of the chain carries the total size in front of its part of the data
        private static bool AssembleObject(PlusOp op, Dictionary<int, PendingObject> pending)
        {
            bool continued = (op.Flags & 0x8000) != 0;
            int id = op.Flags & 0xFF;
            int type = (op.Flags >> 8) & 0x7F;
            if (!pending.TryGetValue(id, out var chain))
            {
                if (!continued) return true;
                if (op.Data.Length < 4) { op.Damaged = true; return true; }
                chain = new PendingObject { Type = type, Total = BitConverter.ToUInt32(op.Data, 0) };
                chain.Bytes.Write(op.Data, 4, op.Data.Length - 4);
                pending[id] = chain;
                return false;
            }

            int skip = continued && op.Data.Length >= 4 ? 4 : 0;
            chain.Bytes.Write(op.Data, skip, op.Data.Length - skip);
            if (chain.Bytes.Length >= chain.Total || !continued)
            {
                pending.Remove(id);
                op.Data = chain.Bytes.ToArray();
                if (chain.Total > 0 && op.Data.Length > chain.Total) Array.Resize(ref op.Data, (int)chain.Total);
                op.Flags = (ushort)((op.Flags & 0x7F00) | id);
                return true;
            }

            return false;
        }

        private void DecodeObject(PlusOp op, PlaybackLog log)
        {
            if (op.Damaged) { Fail("EmfPlusObjectDamaged", log); return; }
            int type = (op.Flags >> 8) & 0x7F;
            try
            {
                op.Object = PlusObjects.Read(type, op.Data, new PlusObjects.PlaybackLimits());
                if (op.Object is PlusUnsupportedObject unsupported)
                {
                    Usable = false;
                    Reason ??= unsupported.Code;
                }
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or InvalidOperationException or OverflowException or NotSupportedException)
            {
                op.Damaged = true;
                Fail("EmfPlusObjectDamaged", log);
            }
        }

        private void Fail(string code, PlaybackLog log)
        {
            log.Note(code);
            Usable = false;
            Reason ??= code;
        }

        private void Inspect(PlusOp op)
        {
            switch (op.Type)
            {
                case Header:
                    if (op.Data.Length >= 16)
                    {
                        HasHeader = true;
                        Dual = (op.Flags & 1) != 0;
                        VideoDisplay = (BitConverter.ToUInt32(op.Data, 4) & 1) != 0;
                        uint dx = BitConverter.ToUInt32(op.Data, 8), dy = BitConverter.ToUInt32(op.Data, 12);
                        if (dx is > 0 and < 100_000) DpiX = dx;
                        if (dy is > 0 and < 100_000) DpiY = dy;
                    }
                    break;
                case MultiFormatStart:
                case MultiFormatSection:
                case MultiFormatEnd:
                case SerializableObject:
                case SetTSGraphics:
                case SetTSClip:
                case StrokeFillPath:
                    Usable = false;
                    Reason ??= "EmfPlusRecordNotPlayed";
                    break;
            }
        }
    }
}
