namespace DRIT.Drawing.Metafile.Wmf.Records
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;

    /// <summary>Draws a line from the current position to a point (MS-WMF 2.3.3.10).</summary>
    internal class META_LINETO : Record
    {
        /// <summary>The y coordinate of the end point.</summary>
        public short Y;

        /// <summary>The x coordinate of the end point.</summary>
        public short X;

        public META_LINETO()
        {
            Header.RecordFunction = RecordType.META_LINETO;
        }

        public override void Read(BinaryReader reader)
        {
            Y = reader.ReadInt16();
            X = reader.ReadInt16();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write(Y);
            writer.Write(X);
        }
    }
}
