using DRIT.Drawing.Metafile.Wmf;

namespace DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes
{
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using System.IO;

    internal class META_SETBKMODE : Record
    {
        public MixMode BackgroundMode;

        /// <summary>The 16-bit word after the parameter, which GDI writes (zero).</summary>
        public ushort Reserved;

        public META_SETBKMODE()
        {
            Header.RecordFunction = RecordType.META_SETBKMODE;
        }

        public override void Read(BinaryReader reader)
        {
            long end = ParametersEnd(reader);
            BackgroundMode = (MixMode)reader.ReadUInt16();
            Reserved = reader.BaseStream.Position + 2 <= end ? reader.ReadUInt16() : (ushort)0;
        }

        public override void Write(BinaryWriter writer)
        {
            base.Write(writer);
            writer.Write((ushort)BackgroundMode);
            writer.Write(Reserved);
        }
    }
}
