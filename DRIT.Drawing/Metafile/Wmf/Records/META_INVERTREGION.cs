namespace DRIT.Drawing.Metafile.Wmf.Records
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;

    /// <summary>Inverts the colours of a region (MS-WMF 2.3.3.7): the object table index of the region.</summary>
    internal class META_INVERTREGION : Record
    {
        public ushort Region;

        public META_INVERTREGION()
        {
            Header.RecordFunction = RecordType.META_INVERTREGION;
        }

        public override void Read(BinaryReader reader)
        {
            Region = reader.ReadUInt16();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write(Region);
        }
    }
}
