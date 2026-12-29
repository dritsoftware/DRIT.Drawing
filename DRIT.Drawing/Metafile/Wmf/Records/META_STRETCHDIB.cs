using DRIT.Drawing.Metafile.Wmf;

namespace DRIT.Drawing.Metafile.Wmf.Records
{
    using System.IO;
    using DRIT.Drawing.Metafile.Wmf.Enumerations;
    using DRIT.Drawing.Metafile.Wmf.Objects;

    /// <summary>
    ///     Specifies the transfer of color data from a block of pixels in device-independent format according to a raster operation, with possible expansion or contraction.
    /// </summary>
    /// <remarks>
    ///     2.3.1.6 META_STRETCHDIB Record
    /// </remarks>
    internal class META_STRETCHDIB : Record
    {
        /// <summary>
        ///     Defines how the source pixels, the current brush in the playback device context, and the destination pixels are to be combined to form the new image.
        /// </summary>
        public TernaryRasterOperation RasterOperation { get; set; }

        /// <summary>
        ///     Defines whether the colours of the bitmap are RGB values or indexes into a palette (a 16-bit field after the raster operation, which GDI writes and the record needs to be read at all).
        /// </summary>
        public ColorUsage ColorUsage { get; set; }

        /// <summary>
        ///     Defines the height, in logical units, of the source rectangle.
        /// </summary>
        public short SrcHeight { get; set; }

        /// <summary>
        ///     Defines the width, in logical units, of the source rectangle.
        /// </summary>
        public short SrcWidth { get; set; }

        /// <summary>
        ///     Defines the y-coordinate, in logical units, of the upper-left corner of the source rectangle.
        /// </summary>
        public short YSrc { get; set; }

        /// <summary>
        ///     Defines the x-coordinate, in logical units, of the upper-left corner of the source rectangle.
        /// </summary>
        public short XSrc { get; set; }

        /// <summary>
        ///     Defines the height, in logical units, of the destination rectangle.
        /// </summary>
        public short DestHeight { get; set; }

        /// <summary>
        ///     Defines the width, in logical units, of the destination rectangle.
        /// </summary>
        public short DestWidth { get; set; }

        /// <summary>
        ///     Defines the y-coordinate, in logical units, of the upper-left corner of the destination rectangle.
        /// </summary>
        public short YDest { get; set; }

        /// <summary>
        ///     Defines the x-coordinate, in logical units, of the upper-left corner of the destination rectangle.
        /// </summary>
        public short XDest { get; set; }

        /// <summary>
        ///     Defines source image content. This object MUST be specified, even if the raster operation does not require a source.
        /// </summary>
        public DeviceIndependentBitmap Target { get; set; }

        public META_STRETCHDIB()
        {
            Header.RecordFunction = RecordType.META_STRETCHDIB;
            Target = new DeviceIndependentBitmap();
        }

        public override void Read(BinaryReader reader)
        {
            long endPosition = reader.BaseStream.Position + (Header.RecordSize * 2) - 6;

            RasterOperation = (TernaryRasterOperation)reader.ReadUInt32();
            ColorUsage = (ColorUsage)reader.ReadUInt16();
            SrcHeight = reader.ReadInt16();
            SrcWidth = reader.ReadInt16();
            YSrc = reader.ReadInt16();
            XSrc = reader.ReadInt16();
            DestHeight = reader.ReadInt16();
            DestWidth = reader.ReadInt16();
            YDest = reader.ReadInt16();
            XDest = reader.ReadInt16();

            if (reader.BaseStream.Position < endPosition)
            {
                Target.Read(reader);
            }
        }

        // the parameters only: like every other record, the header is written by the metafile writer (this one used to write it as well, so a file had it twice)
        public override void Write(BinaryWriter writer)
        {
            writer.Write((uint)RasterOperation);
            writer.Write((ushort)ColorUsage);
            writer.Write(SrcHeight);
            writer.Write(SrcWidth);
            writer.Write(YSrc);
            writer.Write(XSrc);
            writer.Write(DestHeight);
            writer.Write(DestWidth);
            writer.Write(YDest);
            writer.Write(XDest);
            Target.Write(writer);
        }
    }
}
