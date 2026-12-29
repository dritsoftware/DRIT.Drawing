using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DRIT.Drawing.Codecs
{
    /// <summary>Changes one property of an XMP packet (<c>/xmp/dc:title</c>) and gives the packet back.</summary>
    internal static class XmpEditor
    {
        private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        private static readonly XNamespace Meta = "adobe:ns:meta/";

        // The prefixes that a packet written by this class may use without declaring them first.
        private static readonly Dictionary<string, string> KnownNamespaces = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["dc"] = "http://purl.org/dc/elements/1.1/",
            ["xmp"] = "http://ns.adobe.com/xap/1.0/",
            ["xmpRights"] = "http://ns.adobe.com/xap/1.0/rights/",
            ["xmpMM"] = "http://ns.adobe.com/xap/1.0/mm/",
            ["xmpBJ"] = "http://ns.adobe.com/xap/1.0/bj/",
            ["xmpTPg"] = "http://ns.adobe.com/xap/1.0/t/pg/",
            ["photoshop"] = "http://ns.adobe.com/photoshop/1.0/",
            ["tiff"] = "http://ns.adobe.com/tiff/1.0/",
            ["exif"] = "http://ns.adobe.com/exif/1.0/",
            ["aux"] = "http://ns.adobe.com/exif/1.0/aux/",
            ["pdf"] = "http://ns.adobe.com/pdf/1.3/",
            ["crs"] = "http://ns.adobe.com/camera-raw-settings/1.0/",
            ["Iptc4xmpCore"] = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/",
            ["Iptc4xmpExt"] = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/",
            ["plus"] = "http://ns.useplus.org/ldf/xmp/1.0/",
            ["lr"] = "http://ns.adobe.com/lightroom/1.0/",
            ["xmpNote"] = "http://ns.adobe.com/xmp/note/",
        };

        // Properties that the schemas define as a language alternative, an ordered list and an unordered list.
        private static readonly HashSet<string> Alternatives = new HashSet<string>(StringComparer.Ordinal)
            { "dc:title", "dc:description", "dc:rights", "xmpRights:UsageTerms", "exif:UserComment" };

        private static readonly HashSet<string> Sequences = new HashSet<string>(StringComparer.Ordinal)
            { "dc:creator", "dc:contributor", "dc:date" };

        private static readonly HashSet<string> Bags = new HashSet<string>(StringComparer.Ordinal)
            { "dc:subject", "dc:publisher", "dc:language", "dc:type", "dc:relation", "dc:coverage", "photoshop:SupplementalCategories" };

        /// <summary>The packet with the property set (replacing any value it had), as the bytes of a packet; <paramref name="packet"/> may be null for an empty one.</summary>
        /// <exception cref="ArgumentException">The prefix is not declared in the packet and is not a well-known one, or the value is not text.</exception>
        public static byte[] Set(byte[]? packet, string name, object value)
        {
            (string prefix, string local) = Split(name);
            XDocument document = Load(packet);
            XElement description = FirstDescription(document);
            string? uri = description.GetNamespaceOfPrefix(prefix)?.NamespaceName;
            if (uri == null && !KnownNamespaces.TryGetValue(prefix, out uri))
                throw new ArgumentException("The XMP prefix '" + prefix + "' is not declared in the packet; use a well-known one (dc, xmp, photoshop, tiff, exif, Iptc4xmpCore, ...).", nameof(name));
            XNamespace ns = uri;

            RemoveProperty(document, ns, local);
            if (description.GetPrefixOfNamespace(ns) == null)
                description.SetAttributeValue(XNamespace.Xmlns + prefix, ns.NamespaceName);
            description.Add(Property(ns + local, prefix + ":" + local, value));
            return Serialize(document);
        }

        /// <summary>The packet without the property (nothing happens when it has none).</summary>
        public static byte[]? Remove(byte[] packet, string name)
        {
            (string prefix, string local) = Split(name);
            XDocument document = Load(packet);
            XElement? description = document.Descendants(Rdf + "Description").FirstOrDefault();
            string? uri = description?.GetNamespaceOfPrefix(prefix)?.NamespaceName ?? (KnownNamespaces.TryGetValue(prefix, out string? known) ? known : null);
            if (uri == null)
                return null;
            RemoveProperty(document, uri, local);
            return Serialize(document);
        }

        private static (string Prefix, string Local) Split(string name)
        {
            int colon = name.IndexOf(':');
            if (colon <= 0 || colon == name.Length - 1)
                throw new ArgumentException("An XMP property is written prefix:name, for example dc:title.", nameof(name));
            string prefix = name.Substring(0, colon), local = name.Substring(colon + 1);
            try
            {
                XmlConvert.VerifyNCName(prefix);
                XmlConvert.VerifyNCName(local);
            }
            catch (XmlException)
            {
                throw new ArgumentException("'" + name + "' is not a valid XMP property name.", nameof(name));
            }

            return (prefix, local);
        }

        private static XDocument Load(byte[]? packet)
        {
            if (packet == null || packet.Length == 0)
                return Skeleton();
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16 * 1024 * 1024 };
                using (var reader = XmlReader.Create(new MemoryStream(packet), settings))
                {
                    XDocument document = XDocument.Load(reader);
                    return document.Descendants(Rdf + "RDF").Any() ? document : Skeleton();
                }
            }
            catch (XmlException)
            {
                return Skeleton();
            }
        }

        private static XDocument Skeleton()
            => new XDocument(new XElement(Meta + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", Meta.NamespaceName),
                new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName),
                    new XElement(Rdf + "Description", new XAttribute(Rdf + "about", "")))));

        private static XElement FirstDescription(XDocument document)
        {
            XElement? description = document.Descendants(Rdf + "Description").FirstOrDefault();
            if (description != null)
                return description;
            XElement root = document.Descendants(Rdf + "RDF").First();
            description = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""));
            root.Add(description);
            return description;
        }

        private static void RemoveProperty(XDocument document, XNamespace ns, string local)
        {
            foreach (XElement description in document.Descendants(Rdf + "Description").ToList())
            {
                description.Attribute(ns + local)?.Remove();
                description.Elements(ns + local).Remove();
            }
        }

        private static XElement Property(XName qualified, string name, object value)
        {
            if (value is string single)
            {
                if (Alternatives.Contains(name))
                    return new XElement(qualified, new XElement(Rdf + "Alt", LanguageItem(single)));
                if (Sequences.Contains(name) || Bags.Contains(name))
                    return new XElement(qualified, Container(name, new[] { single }));
                return new XElement(qualified, single);
            }

            if (value is IEnumerable sequence && !(value is IDictionary))
            {
                var items = new List<string>();
                foreach (object? item in sequence)
                    items.Add(Text(item));
                if (items.Count == 0)
                    throw new ArgumentException("A list needs at least one item.", nameof(value));
                if (Alternatives.Contains(name))
                    return new XElement(qualified, new XElement(Rdf + "Alt", LanguageItem(items[0])));
                return new XElement(qualified, Container(name, items));
            }

            return new XElement(qualified, Text(value));
        }

        private static XElement Container(string name, IEnumerable<string> items)
            => new XElement(Rdf + (Sequences.Contains(name) ? "Seq" : "Bag"), items.Select(i => new XElement(Rdf + "li", i)));

        private static XElement LanguageItem(string text) => new XElement(Rdf + "li", new XAttribute(XNamespace.Xml + "lang", "x-default"), text);

        private static string Text(object? value)
        {
            switch (value)
            {
                case null: throw new ArgumentException("A property value must not be null.", nameof(value));
                case string s: return s;
                case bool b: return b ? "True" : "False";
                case DateTime d: return d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return value.ToString() ?? string.Empty;
            }
        }

        private const int MaxPacketBytes = 16 * 1024 * 1024 - 256;

        private static byte[] Serialize(XDocument document)
        {
            string text = document.Root!.ToString(SaveOptions.DisableFormatting);
            if (text.Length > 16 * 1024 * 1024)
                throw new ArgumentException("The resulting XMP packet is longer than 16 Mi characters (16,777,216), the most this library reads or writes.");
            byte[]? packet = ImageMetadata.XmpPacket(text) ?? throw new ArgumentException("The resulting XMP is not well-formed.");
            // the packet as written must still be readable: the readers refuse 16 MiB, and a PNG chunk adds a few bytes of its own
            if (packet.Length > MaxPacketBytes)
                throw new ArgumentException("The resulting XMP packet is " + packet.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes; the most this library writes is " + MaxPacketBytes.ToString("N0", CultureInfo.InvariantCulture) + ".");
            return packet;
        }
    }
}
