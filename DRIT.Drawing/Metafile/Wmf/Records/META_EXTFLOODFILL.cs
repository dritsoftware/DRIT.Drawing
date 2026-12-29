namespace DRIT.Drawing.Metafile.Wmf.Records
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using DRIT.Drawing.Metafile.Wmf.Objects;

    /// <summary>Fills an area with the current brush (MS-WMF 2.3.5.2).</summary>
    internal class META_EXTFLOODFILL : Record
    {
        public FloodFill Mode;

        public ColorRef ColorRef;

        public short Y;

        public short X;

        public META_EXTFLOODFILL()
        {
            Header.RecordFunction = RecordType.META_EXTFLOODFILL;
        }

        public override void Read(BinaryReader reader)
        {
            Mode = (FloodFill)reader.ReadUInt16();
            ColorRef.Read(reader);
            Y = reader.ReadInt16();
            X = reader.ReadInt16();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write((ushort)Mode);
            ColorRef.Write(writer);
            writer.Write(Y);
            writer.Write(X);
        }
    }
}
