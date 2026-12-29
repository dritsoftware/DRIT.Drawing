using DRIT.Drawing.Metafile.Wmf;

namespace DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes
{
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using DRIT.Drawing.Metafile.Wmf.Flags;
    using DRIT.Drawing.Metafile.Wmf.Records;
    using System.IO;

    internal class META_SETTEXTALIGN : Record
    {
        public TextAlignmentMode TextAlignmentMode;

        /// <summary>The 16-bit word after the parameter, which GDI writes (zero).</summary>
        public ushort Reserved;

        /// <summary>False for a record of four words that a writer made without the reserved word; it is then written back the same way.</summary>
        public bool HasReserved = true;

        public META_SETTEXTALIGN()
        {
            Header.RecordFunction = RecordType.META_SETTEXTALIGN;
        }

        public override void Read(BinaryReader reader)
        {
            long end = ParametersEnd(reader);
            TextAlignmentMode = (TextAlignmentMode)reader.ReadUInt16();
            HasReserved = reader.BaseStream.Position + 2 <= end;
            Reserved = HasReserved ? reader.ReadUInt16() : (ushort)0;
        }

        public override void Write(BinaryWriter writer)
        {
            base.Write(writer);
            writer.Write((ushort)TextAlignmentMode);
            if (HasReserved)
                writer.Write(Reserved);
        }
    }
}
