using DRIT.Drawing.Metafile.Wmf;

namespace DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes
{
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using DRIT.Drawing.Metafile.Wmf.Records;
    using System.IO;

    internal class META_SCALEVIEWPORTEXT : Record
    {
        public short YNumerator;

        public short YDenominator;

        public short XNumerator;

        public short XDenominator;

        public META_SCALEVIEWPORTEXT()
        {
            Header.RecordFunction = RecordType.META_SCALEVIEWPORTEXT;
        }

        public override void Read(BinaryReader reader)
        {
            // the parameters are stored in the reverse order of the call: the denominator comes before the numerator
            YDenominator = reader.ReadInt16();
            YNumerator = reader.ReadInt16();
            XDenominator = reader.ReadInt16();
            XNumerator = reader.ReadInt16();
        }

        public override void Write(BinaryWriter writer)
        {
            base.Write(writer);
            writer.Write(YDenominator);
            writer.Write(YNumerator);
            writer.Write(XDenominator);
            writer.Write(XNumerator);
        }
    }
}
