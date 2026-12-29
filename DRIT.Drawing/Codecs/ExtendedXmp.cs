using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DRIT.Drawing.Codecs
{
    /// <summary>
    /// "Extended XMP" of a JPEG file: an XMP packet that does not fit one 64 KB APP1 segment is split into a main packet, which names the rest
    /// with <c>xmpNote:HasExtendedXMP</c> (the MD5 of the rest as 32 hexadecimal digits), and the rest, which follows in APP1 segments of
    /// its own, each with the digits, the total length, its own offset and a piece of data.
    /// </summary>
    internal static class ExtendedXmp
    {
        public const string StandardHeader = "http://ns.adobe.com/xap/1.0/\0";
        public const string ExtensionHeader = "http://ns.adobe.com/xmp/extension/\0";
        private const int GuidLength = 32;
        private const int MaxTotal = 32 * 1024 * 1024;

        /// <summary>The most data one extension segment carries: the segment holds 65 533 bytes after its length.</summary>
        public const int PieceLength = 65533 - 35 - GuidLength - 8;

        private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        private static readonly XNamespace Note = "http://ns.adobe.com/xmp/note/";

        /// <summary>One extension segment, read from a file.</summary>
        public sealed class Piece
        {
            public string Guid = "";
            public long Total;
            public long Offset;
            public byte[] Data = Array.Empty<byte>();
        }

        /// <summary>Reads the payload of an extension segment (after the identifier is checked), or null when it is damaged.</summary>
        public static Piece? ReadPiece(byte[] payload)
        {
            int at = ExtensionHeader.Length;
            if (payload.Length < at + GuidLength + 8)
                return null;
            long total = ((long)payload[at + GuidLength] << 24) | ((long)payload[at + GuidLength + 1] << 16) | ((long)payload[at + GuidLength + 2] << 8) | payload[at + GuidLength + 3];
            long offset = ((long)payload[at + GuidLength + 4] << 24) | ((long)payload[at + GuidLength + 5] << 16) | ((long)payload[at + GuidLength + 6] << 8) | payload[at + GuidLength + 7];
            int dataAt = at + GuidLength + 8;
            var data = new byte[payload.Length - dataAt];
            Buffer.BlockCopy(payload, dataAt, data, 0, data.Length);
            return new Piece { Guid = Encoding.ASCII.GetString(payload, at, GuidLength), Total = total, Offset = offset, Data = data };
        }

        /// <summary>
        /// The packet of the main segment with the properties of the extension merged in, or null when the packet names no extension or the extension is
        /// missing, incomplete or does not match its digits (the main packet is then used as it is).
        /// </summary>
        public static byte[]? Merge(byte[] main, List<Piece> pieces)
        {
            XDocument mainDocument;
            try
            {
                mainDocument = Load(main);
            }
            catch (XmlException)
            {
                return null;
            }

            XElement? mainDescription = mainDocument.Descendants(Rdf + "Description").FirstOrDefault();
            string? guid = mainDocument.Descendants(Rdf + "Description").Select(d => (string?)d.Attribute(Note + "HasExtendedXMP")).FirstOrDefault(g => g != null)
                ?? mainDocument.Descendants(Note + "HasExtendedXMP").Select(e => e.Value).FirstOrDefault();
            if (mainDescription == null || guid == null || guid.Length != GuidLength)
                return null;

            List<Piece> mine = pieces.Where(p => string.Equals(p.Guid, guid, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Offset).ToList();
            if (mine.Count == 0)
                return null;
            long total = mine[0].Total;
            if (total <= 0 || total > MaxTotal || mine.Any(p => p.Total != total))
                return null;

            // the pieces must tile the whole length without a gap or an overlap
            long next = 0;
            foreach (Piece piece in mine)
            {
                if (piece.Offset != next || piece.Data.Length == 0)
                    return null;
                next += piece.Data.Length;
            }

            if (next != total)
                return null;
            var full = new byte[total];
            foreach (Piece piece in mine)
                Buffer.BlockCopy(piece.Data, 0, full, (int)piece.Offset, piece.Data.Length);
            using (var md5 = MD5.Create())
                if (!string.Equals(BitConverter.ToString(md5.ComputeHash(full)).Replace("-", ""), guid, StringComparison.OrdinalIgnoreCase))
                    return null;

            XDocument extension;
            try
            {
                extension = Load(full);
            }
            catch (XmlException)
            {
                return null;
            }

            foreach (XAttribute attribute in mainDocument.Descendants(Rdf + "Description").SelectMany(d => d.Attributes(Note + "HasExtendedXMP")).ToList())
                attribute.Remove();
            foreach (XElement element in mainDocument.Descendants(Note + "HasExtendedXMP").ToList())
                element.Remove();
            foreach (XElement description in extension.Descendants(Rdf + "Description"))
            {
                foreach (XAttribute declaration in description.Attributes().Where(a => a.IsNamespaceDeclaration))
                    if (mainDescription.GetNamespaceOfPrefix(declaration.Name.LocalName) == null)
                        mainDescription.SetAttributeValue(declaration.Name, declaration.Value);
                foreach (XAttribute attribute in description.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name != Rdf + "about"))
                {
                    string? prefix = description.GetPrefixOfNamespace(attribute.Name.Namespace);
                    if (prefix != null && mainDescription.GetNamespaceOfPrefix(prefix) == null)
                        mainDescription.SetAttributeValue(XNamespace.Xmlns + prefix, attribute.Name.NamespaceName);
                    mainDescription.SetAttributeValue(attribute.Name, attribute.Value);
                }

                foreach (XElement element in description.Elements())
                {
                    string? prefix = element.GetPrefixOfNamespace(element.Name.Namespace);
                    if (prefix != null && mainDescription.GetNamespaceOfPrefix(prefix) == null)
                        mainDescription.SetAttributeValue(XNamespace.Xmlns + prefix, element.Name.NamespaceName);
                    mainDescription.Add(element);
                }
            }

            return ImageMetadata.XmpPacket(mainDocument.Root!.ToString(SaveOptions.DisableFormatting));
        }

        /// <summary>
        /// Splits a packet that is too large: the main packet (wrapped, at most <paramref name="limit"/> bytes) and the rest (the XML of a document without a wrapper),
        /// whose digits the main packet names. Null when the packet is not well-formed or has no property to move.
        /// </summary>
        public static (byte[] Main, byte[] Extension)? Split(byte[] packet, int limit)
        {
            XDocument document;
            try
            {
                document = Load(packet);
            }
            catch (XmlException)
            {
                return null;
            }

            List<XElement> descriptions = document.Descendants(Rdf + "Description").ToList();
            if (descriptions.Count == 0)
                return null;

            // every namespace declaration in scope, so that both halves keep the prefixes
            var declarations = new List<XAttribute>();
            foreach (XElement scope in descriptions.Concat(descriptions.SelectMany(d => d.Ancestors())))
                foreach (XAttribute declaration in scope.Attributes().Where(a => a.IsNamespaceDeclaration))
                    if (!declarations.Any(d => d.Name == declaration.Name))
                        declarations.Add(declaration);

            var properties = new List<object>(); // XAttribute or XElement
            foreach (XElement description in descriptions)
            {
                properties.AddRange(description.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name != Rdf + "about" && a.Name != Note + "HasExtendedXMP"));
                properties.AddRange(description.Elements());
            }

            for (int budget = limit - 1500; budget > 2000; budget = budget * 3 / 4)
            {
                var mainParts = new List<object>();
                var extensionParts = new List<object>();
                int used = 0;
                foreach (object property in properties)
                {
                    int size = Encoding.UTF8.GetByteCount(property is XElement e ? e.ToString(SaveOptions.DisableFormatting) : ((XAttribute)property).ToString());
                    if (used + size <= budget)
                    {
                        mainParts.Add(property);
                        used += size;
                    }
                    else
                    {
                        extensionParts.Add(property);
                    }
                }

                if (extensionParts.Count == 0)
                    return null; // it fits after all: nothing to split
                byte[] extension = Encoding.UTF8.GetBytes(Document(declarations, extensionParts, null).Root!.ToString(SaveOptions.DisableFormatting));
                string guid;
                using (var md5 = MD5.Create())
                    guid = BitConverter.ToString(md5.ComputeHash(extension)).Replace("-", "");
                byte[]? main = ImageMetadata.XmpPacket(Document(declarations, mainParts, guid).Root!.ToString(SaveOptions.DisableFormatting));
                if (main != null && main.Length <= limit)
                    return (main, extension);
            }

            return null;
        }

        private static XDocument Document(List<XAttribute> declarations, List<object> parts, string? guid)
        {
            XNamespace meta = "adobe:ns:meta/";
            var description = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""));
            foreach (XAttribute declaration in declarations)
                if (declaration.Name != XNamespace.Xmlns + "x" && declaration.Name != XNamespace.Xmlns + "rdf" && declaration.Name != "xmlns")
                    description.SetAttributeValue(declaration.Name, declaration.Value);
            if (guid != null)
            {
                description.SetAttributeValue(XNamespace.Xmlns + "xmpNote", Note.NamespaceName);
                description.SetAttributeValue(Note + "HasExtendedXMP", guid);
            }

            foreach (object part in parts)
            {
                if (part is XAttribute attribute)
                    description.SetAttributeValue(attribute.Name, attribute.Value);
                else
                    description.Add(new XElement((XElement)part));
            }

            return new XDocument(new XElement(meta + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", meta.NamespaceName),
                new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName), description)));
        }

        private static XDocument Load(byte[] packet)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxTotal };
            using (var reader = XmlReader.Create(new MemoryStream(packet), settings))
                return XDocument.Load(reader);
        }
    }
}
