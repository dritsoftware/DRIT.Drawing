using DRIT.Drawing.Metafile.Wmf;

namespace DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes
{
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using DRIT.Drawing.Metafile.Wmf.Records;
    using System.IO;

    internal class META_SETROP2 : Record
    {
        public BinaryRasterOperation DrawMode;

        /// <summary>The 16-bit word after the parameter, which GDI writes (zero).</summary>
        public ushort Reserved;

        public META_SETROP2()
        {
            Header.RecordFunction = RecordType.META_SETROP2;
        }

        public override void Read(BinaryReader reader)
        {
            long end = ParametersEnd(reader);
            DrawMode = (BinaryRasterOperation)reader.ReadUInt16();
            Reserved = reader.BaseStream.Position + 2 <= end ? reader.ReadUInt16() : (ushort)0;
        }

        public override void Write(BinaryWriter writer)
        {
            base.Write(writer);
            writer.Write((ushort)DrawMode);
            writer.Write(Reserved);
        }
    }
}
