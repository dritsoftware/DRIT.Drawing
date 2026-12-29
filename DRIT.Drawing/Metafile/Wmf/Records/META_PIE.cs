namespace DRIT.Drawing.Metafile.Wmf.Records
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;

    /// <summary>Draws a pie-shaped wedge of an ellipse (MS-WMF 2.3.3.13).</summary>
    internal class META_PIE : Record
    {
        public short YRadial2;

        public short XRadial2;

        public short YRadial1;

        public short XRadial1;

        public short BottomRect;

        public short RightRect;

        public short TopRect;

        public short LeftRect;

        public META_PIE()
        {
            Header.RecordFunction = RecordType.META_PIE;
        }

        public override void Read(BinaryReader reader)
        {
            YRadial2 = reader.ReadInt16();
            XRadial2 = reader.ReadInt16();
            YRadial1 = reader.ReadInt16();
            XRadial1 = reader.ReadInt16();
            BottomRect = reader.ReadInt16();
            RightRect = reader.ReadInt16();
            TopRect = reader.ReadInt16();
            LeftRect = reader.ReadInt16();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write(YRadial2);
            writer.Write(XRadial2);
            writer.Write(YRadial1);
            writer.Write(XRadial1);
            writer.Write(BottomRect);
            writer.Write(RightRect);
            writer.Write(TopRect);
            writer.Write(LeftRect);
        }
    }
}
