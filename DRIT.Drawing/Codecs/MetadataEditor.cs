using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>Writes the queries of a <see cref="BitmapMetadata"/> to the property items (or text entries) that the encoders write, and keeps both in step.</summary>
    internal static class MetadataEditor
    {
        private enum Kind { Ifd, Xmp, Iptc, Text }

        private sealed class Target
        {
            public Kind Kind;
            public IfdKind Ifd;
            public int Tag;
            public string Name = "";
            public string Chunk = "";
            public string Canonical = "";
        }

        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

        private static readonly Regex IfdQuery = new Regex(@"^/ifd(?<dir>/exif|/gps)?/\{(?:ushort|uint|ulong|short|int|long)=(?<n>\d+)\}$", Options);
        private static readonly Regex XmpQuery = new Regex(@"^/xmp/(?<name>[^/:\s]+:[^/:\s]+)$", Options);
        private static readonly Regex IptcQuery = new Regex(@"^/iptc/\{(?:(?:ushort|uint|ulong|short|int|long)=(?<n>\d+)|str=(?<s>[^}]+))\}$", Options);
        private static readonly Regex TextQuery = new Regex(@"^/(?<chunk>tEXt|zTXt|iTXt)/\{str=(?<k>[^}]+)\}$", Options);
        private static readonly Regex CommentQuery = new Regex(@"^/commentext/TextEntry$", Options);

        private static Target Parse(string query)
        {
            string q = Regex.Replace(query.Trim(), @"\s*([={}])\s*", "$1");
            q = Regex.Replace(q, @"^/app13/irb/8bimiptc", string.Empty, Options);
            q = Regex.Replace(q, @"^/app1(?=/)", string.Empty, Options);

            Match m = IfdQuery.Match(q);
            if (m.Success)
            {
                IfdKind kind = m.Groups["dir"].Success ? (m.Groups["dir"].Value.Equals("/exif", StringComparison.OrdinalIgnoreCase) ? IfdKind.Exif : IfdKind.Gps) : IfdKind.Ifd0;
                int tag = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
                if (tag > 0xFFFF)
                    throw new ArgumentException("A tag number is 16 bits: " + query, nameof(query));
                string dir = kind == IfdKind.Ifd0 ? "" : kind == IfdKind.Exif ? "/exif" : "/gps";
                return new Target { Kind = Kind.Ifd, Ifd = kind, Tag = tag, Canonical = "/ifd" + dir + "/{ushort=" + tag.ToString(CultureInfo.InvariantCulture) + "}" };
            }

            m = XmpQuery.Match(q);
            if (m.Success)
            {
                string name = query.Trim().Substring(query.Trim().IndexOf("/xmp/", StringComparison.OrdinalIgnoreCase) + 5);
                return new Target { Kind = Kind.Xmp, Name = name, Canonical = "/xmp/" + name };
            }

            m = IptcQuery.Match(q);
            if (m.Success)
            {
                int number;
                if (m.Groups["n"].Success)
                {
                    number = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
                }
                else
                {
                    int? named = null;
                    foreach (var pair in BitmapMetadata.IptcNames)
                        if (string.Equals(pair.Key, m.Groups["s"].Value.Trim(), StringComparison.OrdinalIgnoreCase))
                            named = pair.Value;
                    number = named ?? throw new ArgumentException("'" + m.Groups["s"].Value + "' is not the name of an IPTC dataset: " + query, nameof(query));
                }

                if (number < 0 || number > 255)
                    throw new ArgumentException("An IPTC dataset number is 0 to 255: " + query, nameof(query));
                return new Target { Kind = Kind.Iptc, Tag = number, Canonical = "/iptc/{ushort=" + number.ToString(CultureInfo.InvariantCulture) + "}" };
            }

            m = TextQuery.Match(q);
            if (m.Success)
            {
                string chunk = m.Groups["chunk"].Value;
                chunk = chunk.Equals("tEXt", StringComparison.OrdinalIgnoreCase) ? "tEXt" : chunk.Equals("zTXt", StringComparison.OrdinalIgnoreCase) ? "zTXt" : "iTXt";
                string keyword = KeywordOf(query);
                return new Target { Kind = Kind.Text, Chunk = chunk, Name = keyword, Canonical = "/" + chunk + "/{str=" + keyword + "}" };
            }

            if (CommentQuery.IsMatch(q))
                return new Target { Kind = Kind.Text, Chunk = "commentext", Name = "TextEntry", Canonical = "/commentext/TextEntry" };

            throw new ArgumentException("The query cannot be written: " + query + ". Writable are /ifd/{ushort=N}, /ifd/exif/{ushort=N}, /ifd/gps/{ushort=N}, /xmp/prefix:name, /iptc/{ushort=N}, /iptc/{str=Name}, /tEXt/{str=Keyword} (also zTXt and iTXt) and /commentext/TextEntry.", nameof(query));
        }

        // the keyword keeps its case and its spaces
        private static string KeywordOf(string query)
        {
            Match m = Regex.Match(query, @"\{\s*str\s*=\s*(?<k>.*?)\s*\}\s*$", Options);
            string keyword = m.Groups["k"].Value;
            if (keyword.Length < 1 || keyword.Length > 79 || keyword != keyword.Trim())
                throw new ArgumentException("A text keyword has 1 to 79 characters, without spaces at either end.", nameof(query));
            foreach (char c in keyword)
                if (c < 32 || (c > 126 && c < 161) || c > 255)
                    throw new ArgumentException("A text keyword is Latin-1 text without control characters.", nameof(query));
            return keyword;
        }

        public static void Set(BitmapMetadata md, string query, object value)
        {
            Target t = Parse(query);
            switch (t.Kind)
            {
                case Kind.Ifd:
                {
                    if (ExifTags.KindOf(t.Tag) != t.Ifd)
                        throw new ArgumentException("Tag " + t.Tag + " does not belong to the directory " + DirectoryName(t.Ifd) + "; it is a tag of " + DirectoryName(ExifTags.KindOf(t.Tag)) + ".", nameof(query));
                    if (!ExifTags.IsWritableId(t.Tag, forTiff: false))
                        throw new ArgumentException("Tag " + t.Tag + " says how pixels are stored, or points to another block, and cannot be written.", nameof(query));
                    PropertyItem item = ExifTags.FromValue(t.Tag, value);
                    PropertyItem valid = ExifTags.Validate(item) ?? throw new ArgumentException("The value is not usable for tag " + t.Tag + ".", nameof(value));
                    md.PutItem(valid);
                    md.SetEntry(t.Canonical, ExifTags.ToValue(valid)!);
                    break;
                }

                case Kind.Xmp:
                {
                    byte[] packet = XmpEditor.Set(md.GetItem(ImageMetadata.Xmp)?.Value, t.Name, value);
                    md.PutItem(ImageMetadata.Item(ImageMetadata.Xmp, ImageMetadata.TypeByte, packet));
                    ReloadXmp(md);
                    break;
                }

                case Kind.Iptc:
                {
                    byte[] block = IptcEditor.Set(md.GetItem(ImageMetadata.Iptc)?.Value, t.Tag, value);
                    md.PutItem(ImageMetadata.Item(ImageMetadata.Iptc, ImageMetadata.TypeUndefined, block));
                    ReloadIptc(md);
                    break;
                }

                default:
                {
                    if (!(value is string text))
                        throw new ArgumentException("A text entry is a string.", nameof(value));
                    if (t.Chunk != "iTXt" && t.Chunk != "commentext")
                        CheckLatin1(text);
                    md.SetEntry(t.Canonical, text);
                    break;
                }
            }
        }

        public static void Remove(BitmapMetadata md, string query)
        {
            Target t = Parse(query);
            switch (t.Kind)
            {
                case Kind.Ifd:
                    if (ExifTags.KindOf(t.Tag) == t.Ifd && ExifTags.IsWritableId(t.Tag, forTiff: false))
                        md.DropItem(t.Tag);
                    md.RemoveEntry(t.Canonical);
                    break;

                case Kind.Xmp:
                {
                    PropertyItem? item = md.GetItem(ImageMetadata.Xmp);
                    if (item != null)
                    {
                        byte[]? packet = XmpEditor.Remove(item.Value, t.Name);
                        if (packet != null)
                            md.PutItem(ImageMetadata.Item(ImageMetadata.Xmp, ImageMetadata.TypeByte, packet));
                    }

                    ReloadXmp(md);
                    break;
                }

                case Kind.Iptc:
                {
                    PropertyItem? item = md.GetItem(ImageMetadata.Iptc);
                    if (item != null)
                    {
                        byte[]? block = IptcEditor.Remove(item.Value, t.Tag);
                        if (block == null)
                            md.DropItem(ImageMetadata.Iptc);
                        else
                            md.PutItem(ImageMetadata.Item(ImageMetadata.Iptc, ImageMetadata.TypeUndefined, block));
                    }

                    ReloadIptc(md);
                    break;
                }

                default:
                    md.RemoveEntry(t.Canonical);
                    break;
            }
        }

        /// <summary>Brings the queries in step with the item with this ID after it was set or removed through <see cref="Image.SetPropertyItem"/>.</summary>
        public static void Sync(BitmapMetadata md, int id)
        {
            if (id == ImageMetadata.Xmp)
            {
                ReloadXmp(md);
            }
            else if (id == ImageMetadata.Iptc)
            {
                ReloadIptc(md);
            }
            else if (BitmapMetadata.IsMetadataItem(id))
            {
                string canonical = Canonical(id);
                md.RemoveEntry(canonical);
                PropertyItem? item = md.GetItem(id);
                PropertyItem? valid = item == null ? null : ExifTags.Validate(item);
                object? value = valid == null ? null : ExifTags.ToValue(valid);
                if (value != null)
                    md.SetEntry(canonical, value);
            }
        }

        /// <summary>Fills a metadata with the queries of all the items it holds.</summary>
        public static void Populate(BitmapMetadata md)
        {
            foreach (PropertyItem item in md.Items())
                Sync(md, item.Id);
        }

        private static string Canonical(int id)
        {
            IfdKind kind = ExifTags.KindOf(id);
            return "/ifd" + (kind == IfdKind.Ifd0 ? "" : kind == IfdKind.Exif ? "/exif" : "/gps") + "/{ushort=" + id.ToString(CultureInfo.InvariantCulture) + "}";
        }

        private static string DirectoryName(IfdKind kind) => kind == IfdKind.Ifd0 ? "/ifd" : kind == IfdKind.Exif ? "/ifd/exif" : "/ifd/gps";

        private static void ReloadXmp(BitmapMetadata md)
        {
            PropertyItem? item = md.GetItem(ImageMetadata.Xmp);
            md.ReloadFamily("/xmp/", item == null ? new List<KeyValuePair<string, object>>() : MetadataReader.XmpEntries(item.Value));
        }

        private static void ReloadIptc(BitmapMetadata md)
        {
            PropertyItem? item = md.GetItem(ImageMetadata.Iptc);
            md.ReloadFamily("/iptc/", item == null ? new List<KeyValuePair<string, object>>() : MetadataReader.IptcEntries(item.Value));
        }

        private static void CheckLatin1(string text)
        {
            foreach (char c in text)
                if (c > 255 || c == 0)
                    throw new ArgumentException("A tEXt or zTXt value is Latin-1 text without NUL; use /iTXt/ for other characters.", nameof(text));
        }
    }
}
