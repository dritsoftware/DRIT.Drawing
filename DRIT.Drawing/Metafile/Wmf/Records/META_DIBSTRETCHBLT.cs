namespace DRIT.Drawing.Metafile.Wmf.Records
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using DRIT.Drawing.Metafile.Wmf.Objects;

    /// <summary>
    /// Copies a device-independent bitmap to a rectangle, stretching or compressing it, according to a raster operation (MS-WMF 2.3.1.3). Without a bitmap the record has a 16-bit word where the
    /// bitmap would be.
    /// </summary>
    internal class META_DIBSTRETCHBLT : Record
    {
        public TernaryRasterOperation RasterOperation { get; set; }

        public short SrcHeight { get; set; }

        public short SrcWidth { get; set; }

        public short YSrc { get; set; }

        public short XSrc { get; set; }

        public short DestHeight { get; set; }

        public short DestWidth { get; set; }

        public short YDest { get; set; }

        public short XDest { get; set; }

        /// <summary>The source, or <see langword="null"/> when the record has none.</summary>
        public DeviceIndependentBitmap? Target { get; set; }

        /// <summary>The word that stands where the bitmap would be, when there is none.</summary>
        public ushort Reserved { get; set; }

        public META_DIBSTRETCHBLT()
        {
            Header.RecordFunction = RecordType.META_DIBSTRETCHBLT;
        }

        public override void Read(BinaryReader reader)
        {
            long end = ParametersEnd(reader);
            RasterOperation = (TernaryRasterOperation)reader.ReadUInt32();
            SrcHeight = reader.ReadInt16();
            SrcWidth = reader.ReadInt16();
            YSrc = reader.ReadInt16();
            XSrc = reader.ReadInt16();
            DestHeight = reader.ReadInt16();
            DestWidth = reader.ReadInt16();
            YDest = reader.ReadInt16();
            XDest = reader.ReadInt16();
            if (end - reader.BaseStream.Position >= 12)
            {
                Target = new DeviceIndependentBitmap();
                Target.Read(reader);
            }
            else if (end - reader.BaseStream.Position >= 2)
            {
                Reserved = reader.ReadUInt16();
            }
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write((uint)RasterOperation);
            writer.Write(SrcHeight);
            writer.Write(SrcWidth);
            writer.Write(YSrc);
            writer.Write(XSrc);
            writer.Write(DestHeight);
            writer.Write(DestWidth);
            writer.Write(YDest);
            writer.Write(XDest);
            if (Target != null)
            {
                Target.Write(writer);
            }
            else
            {
                writer.Write(Reserved);
            }
        }
    }
}
