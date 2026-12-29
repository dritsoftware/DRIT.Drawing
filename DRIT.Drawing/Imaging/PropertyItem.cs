using System;
using System.Collections.Generic;
using System.Text;
using DRIT.Drawing.Codecs;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Represents a metadata property item for an image.
    /// </summary>
    public sealed class PropertyItem
    {
        /// <summary>
        /// Initializes a empty <see cref="PropertyItem"/> instance.
        /// </summary>
        public PropertyItem()
        {
        }

        /// <summary>
        /// Gets or sets the property identifier.
        /// </summary>
        public int    Id    { get; set; }

        /// <summary>
        /// Gets or sets the length of the property value in bytes.
        /// </summary>
        public int    Len   { get; set; }

        /// <summary>
        /// Gets or sets the property type.
        /// </summary>
        public short  Type  { get; set; }

        /// <summary>
        /// Gets or sets the property value as a byte array.
        /// </summary>
        public byte[] Value { get; set; } = System.Array.Empty<byte>();

        /// <summary>
        /// Creates a text item for one of the descriptive tags that a JPEG, PNG or TIFF file stores: 0x010E (image description), 0x010F
        /// (make), 0x0110 (model), 0x0131 (software), 0x0132 (date and time, <c>yyyy:MM:dd HH:mm:ss</c>), 0x013B (artist) or 0x8298 (copyright).
        /// The text is stored as UTF-8 with the terminating NUL that Exif asks for.
        /// </summary>
        /// <param name="id">The tag number.</param>
        /// <param name="text">The text; at most 64 KiB.</param>
        /// <returns>An item of type 2 (ASCII) for <see cref="Image.SetPropertyItem"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not one of the text tags.</exception>
        /// <exception cref="ArgumentException"><paramref name="text"/> is empty or too long.</exception>
        public static PropertyItem FromText(int id, string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (!ImageMetadata.IsText(id))
                throw new ArgumentOutOfRangeException(nameof(id), "Only the descriptive text tags (0x010E, 0x010F, 0x0110, 0x0131, 0x0132, 0x013B and 0x8298) are written.");
            byte[]? value = text.Length == 0 ? null : ImageMetadata.TextValue(Encoding.UTF8.GetBytes(text));
            if (value == null)
                throw new ArgumentException("The text must not be empty and must be shorter than 64 KiB.", nameof(text));
            return ImageMetadata.Item(id, ImageMetadata.TypeAscii, value);
        }

        /// <summary>
        /// Creates the item (ID 0x02BC) that holds an XMP packet. JPEG, PNG and TIFF files write it; JPEG places it in an APP1 segment, so
        /// that a packet longer than about 64 KB is left out. The text is either a packet (<c>&lt;?xpacket begin ... ?&gt;</c>) or the XML of
        /// the document (<c>&lt;x:xmpmeta&gt;</c>), which is wrapped in a packet.
        /// </summary>
        /// <param name="xmp">The XMP document or packet.</param>
        /// <returns>An item of type 1 (BYTE) for <see cref="Image.SetPropertyItem"/>.</returns>
        /// <exception cref="ArgumentException"><paramref name="xmp"/> is not well-formed XML (a document type declaration is refused).</exception>
        public static PropertyItem FromXmp(string xmp)
        {
            if (xmp == null)
                throw new ArgumentNullException(nameof(xmp));
            byte[]? packet = ImageMetadata.XmpPacket(xmp);
            if (packet == null)
                throw new ArgumentException("The XMP text is not well-formed XML.", nameof(xmp));
            return ImageMetadata.Item(ImageMetadata.Xmp, ImageMetadata.TypeByte, packet);
        }

        /// <summary>
        /// Creates the item (ID 0x83BB) that holds an IPTC-IIM block of datasets of record 2: <c>5</c> object name, <c>25</c> keyword (once
        /// for each keyword), <c>55</c> date created, <c>80</c> by-line, <c>90</c> city, <c>101</c> country, <c>105</c> headline,
        /// <c>110</c> credit, <c>116</c> copyright notice, <c>120</c> caption and the others of the IIM specification. The text is UTF-8,
        /// and the block says so. JPEG (in a Photoshop resource of an APP13 segment), TIFF and PNG (a <c>zTXt</c> raw profile, as ImageMagick writes it) write the item.
        /// </summary>
        /// <param name="datasets">The dataset numbers (0 to 255) and their text, in the order they are written.</param>
        /// <returns>An item of type 7 (UNDEFINED) for <see cref="Image.SetPropertyItem"/>.</returns>
        /// <exception cref="ArgumentException">There is no dataset, a value is longer than 32,767 bytes or a number is out of range.</exception>
        public static PropertyItem FromIptc(IEnumerable<KeyValuePair<int, string>> datasets)
            => ImageMetadata.Item(ImageMetadata.Iptc, ImageMetadata.TypeUndefined, ImageMetadata.BuildIptc(datasets));
    }
}
