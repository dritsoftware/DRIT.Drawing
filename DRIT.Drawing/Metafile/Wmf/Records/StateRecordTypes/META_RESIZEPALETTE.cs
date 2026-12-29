namespace DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;

    /// <summary>Redefines the size of the logical palette that is selected (MS-WMF 2.3.5.9).</summary>
    internal class META_RESIZEPALETTE : Record
    {
        public ushort NumberOfEntries;

        public META_RESIZEPALETTE()
        {
            Header.RecordFunction = RecordType.META_RESIZEPALETTE;
        }

        public override void Read(BinaryReader reader)
        {
            NumberOfEntries = reader.ReadUInt16();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write(NumberOfEntries);
        }
    }
}
