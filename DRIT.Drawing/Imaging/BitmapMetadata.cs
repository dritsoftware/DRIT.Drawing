using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DRIT.Drawing.Codecs;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// The metadata of an image, read and written by path as WPF's <c>BitmapMetadata</c> does: the Exif and TIFF tags, the GPS tags, the XMP
    /// properties, the IPTC datasets and the text of PNG and GIF files, each reachable with a query such as <c>/ifd/exif/{ushort=33434}</c>.
    /// The object of an image (<see cref="Image.Metadata"/>) is alive: <see cref="SetQuery"/> and <see cref="RemoveQuery"/> change the image, and
    /// <see cref="Image.SetPropertyItem"/> changes what the queries return; the next save writes the result. Make a new one for an image
    /// with <c>image.Metadata = new BitmapMetadata("jpg")</c>.
    /// </summary>
    /// <remarks>
    /// <para>Query paths (not case sensitive, spaces ignored; a leading <c>/app1</c> or <c>/app13/irb/8bimiptc</c> of a JPEG file is accepted and not required):</para>
    /// <list type="bullet">
    /// <item><description><c>/ifd/{ushort=271}</c>: tag 271 (Make) of the first directory; <c>/ifd/exif/{ushort=33434}</c>: tag 33434 (ExposureTime) of the Exif directory; <c>/ifd/gps/{ushort=2}</c>: a GPS tag. The number may also be given as <c>{uint=..}</c> or <c>{ulong=..}</c>.</description></item>
    /// <item><description><c>/xmp/dc:title</c>: a property of the XMP packet, with the prefix as the packet writes it; a list (<c>rdf:Seq</c>, <c>rdf:Bag</c>) is returned as <see cref="string"/>[], a language alternative as its first text.</description></item>
    /// <item><description><c>/iptc/{ushort=25}</c> or <c>/iptc/{str=Keywords}</c>: a dataset of record 2 of the IPTC block, by number or by one of the names <c>Object Name</c>, <c>Category</c>, <c>Supplemental Category</c>, <c>Special Instructions</c>, <c>Keywords</c>, <c>Date Created</c>, <c>By-line</c>, <c>City</c>, <c>Province/State</c>, <c>Country/Primary Location Name</c>, <c>Headline</c>, <c>Credit</c>, <c>Source</c>, <c>Copyright Notice</c>, <c>Caption</c>, <c>Writer/Editor</c>. A dataset that occurs more than once is a <see cref="string"/>[].</description></item>
    /// </list>
    /// <para>Written by <see cref="SetQuery"/> (and by <see cref="Image.SetPropertyItem"/>, which uses the tag number as its ID): <c>/ifd/{ushort=N}</c> for the tags of the first directory
    /// (camera, description, software, dates, ...), <c>/ifd/exif/{ushort=N}</c> and <c>/ifd/gps/{ushort=N}</c>; the tag decides the directory, so a tag of the wrong directory is refused;
    /// <c>/xmp/prefix:name</c> (a string, or a list of strings, which becomes an <c>rdf:Bag</c>, <c>rdf:Seq</c> or language alternative as the property's schema says);
    /// <c>/iptc/{ushort=N}</c> and <c>/iptc/{str=Keywords}</c> (a string or a list of strings); <c>/tEXt/{str=Title}</c>, <c>/zTXt/{str=Title}</c> and <c>/iTXt/{str=Title}</c> for the text chunks of PNG
    /// files; and <c>/commentext/TextEntry</c> for the comment of a GIF file. The tags that say how pixels are stored (width, compression, strips, ...) and the MakerNote cannot be written.</para>
    /// <para>Values of the TIFF types come back as <see cref="byte"/>, <see cref="string"/> (ASCII, without the terminating NUL), <see cref="ushort"/>, <see cref="uint"/>, <see cref="sbyte"/>, <see cref="short"/>, <see cref="int"/>, <see cref="float"/> and <see cref="double"/>, as an array when the tag has more than one value; a RATIONAL or SRATIONAL is the <see cref="double"/> numerator / denominator (WPF returns the two integers packed in a <see cref="ulong"/>). UNDEFINED is <see cref="byte"/>[].</para>
    /// </remarks>
    public sealed class BitmapMetadata
    {
        private readonly Dictionary<string, object> _values;
        private readonly List<string> _queries;
        private List<PropertyItem>? _ownItems;
        private Bitmap? _owner;

        internal BitmapMetadata(string format, List<KeyValuePair<string, object>> entries)
        {
            Format = format;
            _values = new Dictionary<string, object>(StringComparer.Ordinal);
            _queries = new List<string>(entries.Count);
            foreach (var entry in entries)
            {
                string key = Normalize(entry.Key);
                if (_values.ContainsKey(key)) continue;
                _values[key] = entry.Value;
                _queries.Add(entry.Key);
            }
        }

        /// <summary>Makes an empty metadata for an image of a format (<c>"jpg"</c>, <c>"png"</c>, <c>"tiff"</c> or <c>"gif"</c>); assign it to <see cref="Image.Metadata"/> and set queries.</summary>
        /// <param name="format">The file format name; kept as <see cref="Format"/>.</param>
        public BitmapMetadata(string format)
        {
            if (string.IsNullOrWhiteSpace(format))
                throw new ArgumentException("A format name is needed.", nameof(format));
            Format = format;
            _values = new Dictionary<string, object>(StringComparer.Ordinal);
            _queries = new List<string>();
        }

        /// <summary>The file format the metadata comes from: <c>"jpg"</c>, <c>"png"</c>, <c>"tiff"</c> or <c>"gif"</c>.</summary>
        public string Format { get; }

        /// <summary>Gets the number of values that can be queried.</summary>
        public int Count => _queries.Count;

        /// <summary>The queries that have a value, in the form this class prints them (<c>/ifd/exif/{ushort=33434}</c>), in the order of the file.</summary>
        public IReadOnlyList<string> Queries => _queries;

        /// <summary>Whether the query has a value.</summary>
        /// <param name="query">The query path.</param>
        /// <returns><c>true</c> when <see cref="GetQuery"/> would return a value.</returns>
        public bool ContainsQuery(string query) => TryGetQuery(query, out _);

        /// <summary>Gets the value of a query, or <c>null</c> when the file has none (a query that is not understood is also <c>null</c>).</summary>
        /// <param name="query">The query path; see the remarks of this class.</param>
        /// <returns>The value, typed as described in the remarks.</returns>
        public object? GetQuery(string query) => TryGetQuery(query, out object? value) ? value : null;

        /// <summary>Gets the value of a query.</summary>
        /// <param name="query">The query path.</param>
        /// <param name="value">The value.</param>
        /// <returns><c>true</c> when there is one.</returns>
        public bool TryGetQuery(string query, out object? value)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            return _values.TryGetValue(Normalize(query), out value);
        }

        /// <summary>Sets the value of a query, replacing the one it had. The image the metadata belongs to changes with it.</summary>
        /// <param name="query">The query path; see the remarks of this class for the paths that can be written.</param>
        /// <param name="value">A string, a number, an array of them, a <see cref="double"/> for a tag that is a RATIONAL, or a <see cref="byte"/>[].</param>
        /// <exception cref="ArgumentException">The query cannot be written, or the value does not suit it.</exception>
        public void SetQuery(string query, object value)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            if (value == null) throw new ArgumentNullException(nameof(value));
            MetadataEditor.Set(this, query, value);
        }

        /// <summary>Removes the value of a query; nothing happens when it has none.</summary>
        /// <param name="query">The query path.</param>
        /// <exception cref="ArgumentException">The query cannot be written.</exception>
        public void RemoveQuery(string query)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            MetadataEditor.Remove(this, query);
        }

        /// <summary>A copy of the queries that belongs to <paramref name="owner"/>, whose property items it changes.</summary>
        internal BitmapMetadata CloneFor(Bitmap owner)
        {
            var copy = new BitmapMetadata(Format);
            foreach (string query in _queries)
            {
                copy._queries.Add(query);
                copy._values[Normalize(query)] = _values[Normalize(query)];
            }

            copy._owner = owner;
            return copy;
        }

        /// <summary>Makes a copy that belongs to no image; assign it to <see cref="Image.Metadata"/> to give it to one.</summary>
        /// <returns>A new <see cref="BitmapMetadata"/> with the same values.</returns>
        public BitmapMetadata Clone()
        {
            var copy = new BitmapMetadata(Format);
            foreach (string query in _queries)
            {
                copy._queries.Add(query);
                copy._values[Normalize(query)] = _values[Normalize(query)];
            }

            copy._ownItems = new List<PropertyItem>();
            foreach (PropertyItem item in Items())
                copy._ownItems.Add(new PropertyItem { Id = item.Id, Len = item.Len, Type = item.Type, Value = (byte[])item.Value.Clone() });
            return copy;
        }

        // ── What the image holds ─────────────────────────────────────────────────

        /// <summary>The bitmap this metadata changes, or null for a free-standing one (which keeps its items itself).</summary>
        internal Bitmap? Owner
        {
            get => _owner;
            set => _owner = value;
        }

        /// <summary>Whether a property ID has queries: the Exif and GPS tags, the XMP packet and the IPTC block (not the ICC profile).</summary>
        internal static bool IsMetadataItem(int id)
            => id == ImageMetadata.Xmp || id == ImageMetadata.Iptc || ExifTags.IsWritableId(id, forTiff: false) && id != ImageMetadata.IccProfile;

        internal PropertyItem? GetItem(int id)
        {
            if (_owner != null)
                return _owner._properties?.Find(p => p.Id == id);
            return _ownItems?.Find(p => p.Id == id);
        }

        internal void PutItem(PropertyItem item)
        {
            if (_owner != null)
            {
                ImageMetadata.Add(_owner, item);
                return;
            }

            _ownItems ??= new List<PropertyItem>();
            int at = _ownItems.FindIndex(p => p.Id == item.Id);
            if (at >= 0) _ownItems[at] = item; else _ownItems.Add(item);
        }

        internal void DropItem(int id)
        {
            if (_owner != null)
            {
                _owner._properties?.RemoveAll(p => p.Id == id);
                if (_owner._properties != null && _owner._properties.Count == 0)
                    _owner._properties = null;
                return;
            }

            _ownItems?.RemoveAll(p => p.Id == id);
        }

        /// <summary>The items that have queries.</summary>
        internal List<PropertyItem> Items()
        {
            var items = new List<PropertyItem>();
            foreach (PropertyItem item in _owner != null ? (IEnumerable<PropertyItem>?)_owner._properties ?? Array.Empty<PropertyItem>() : (IEnumerable<PropertyItem>?)_ownItems ?? Array.Empty<PropertyItem>())
                if (IsMetadataItem(item.Id))
                    items.Add(item);
            return items;
        }

        // ── The entries ──────────────────────────────────────────────────────────

        internal void SetEntry(string query, object value)
        {
            string key = Normalize(query);
            int at = _queries.FindIndex(q => Normalize(q) == key);
            if (at >= 0) _queries[at] = query; else _queries.Add(query);
            _values[key] = value;
        }

        internal void RemoveEntry(string query)
        {
            string key = Normalize(query);
            _queries.RemoveAll(q => Normalize(q) == key);
            _values.Remove(key);
        }

        internal void RemoveEntriesStartingWith(string normalizedPrefix)
        {
            _queries.RemoveAll(q => Normalize(q).StartsWith(normalizedPrefix, StringComparison.Ordinal));
            foreach (string key in _values.Keys.Where(k => k.StartsWith(normalizedPrefix, StringComparison.Ordinal)).ToList())
                _values.Remove(key);
        }

        /// <summary>Replaces all entries of a family (<c>/xmp/</c>, <c>/iptc/</c>) with those of the item that holds them.</summary>
        internal void ReloadFamily(string normalizedPrefix, IEnumerable<KeyValuePair<string, object>> entries)
        {
            RemoveEntriesStartingWith(normalizedPrefix);
            foreach (var entry in entries)
                SetEntry(entry.Key, entry.Value);
        }

        /// <summary>The text entries of PNG (<c>tEXt</c>, <c>zTXt</c>, <c>iTXt</c> with their keywords) and GIF (<c>commentext</c>) files, in order.</summary>
        internal List<(string Chunk, string Keyword, string Text)> TextEntries()
        {
            var entries = new List<(string, string, string)>();
            foreach (string query in _queries)
            {
                Match m = TextQuery.Match(query);
                if (m.Success && _values.TryGetValue(Normalize(query), out object? value) && value is string text)
                {
                    bool comment = m.Groups[1].Value.Equals("commentext", StringComparison.OrdinalIgnoreCase);
                    entries.Add((comment ? "commentext" : CanonicalChunk(m.Groups[1].Value), comment ? m.Groups[3].Value : m.Groups[2].Value, text));
                }
            }

            return entries;
        }

        private static string CanonicalChunk(string chunk)
            => chunk.Equals("tEXt", StringComparison.OrdinalIgnoreCase) ? "tEXt" : chunk.Equals("zTXt", StringComparison.OrdinalIgnoreCase) ? "zTXt" : "iTXt";

        private static readonly Regex TextQuery = new Regex(@"^\s*/(tEXt|zTXt|iTXt|commentext)/(?:\{\s*str\s*=\s*(.*?)\s*\}|(TextEntry))\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex Number = new Regex(@"\{\s*(?:ushort|uint|ulong|short|int|long)\s*=\s*(\d+)\s*\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Name = new Regex(@"\{\s*str\s*=\s*([^}]*?)\s*\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The canonical text of a query: lower case, no file-format prefix, numbers as <c>{n}</c> and IPTC names as numbers.</summary>
        internal static string Normalize(string query)
        {
            string q = query.Trim();
            q = Number.Replace(q, m => "{" + m.Groups[1].Value.TrimStart('0').PadLeft(1, '0') + "}");
            if (q.StartsWith("/iptc/", StringComparison.OrdinalIgnoreCase) || q.StartsWith("/app13/", StringComparison.OrdinalIgnoreCase))
                q = Name.Replace(q, m => IptcNumber(m.Groups[1].Value) is int n ? "{" + n.ToString(CultureInfo.InvariantCulture) + "}" : m.Value);
            q = q.Replace(" ", string.Empty).ToLowerInvariant();
            if (q.StartsWith("/app13/irb/8bimiptc/iptc/", StringComparison.Ordinal)) q = "/iptc/" + q.Substring("/app13/irb/8bimiptc/iptc/".Length);
            if (q.StartsWith("/app1/", StringComparison.Ordinal)) q = q.Substring("/app1".Length);
            return q;
        }

        internal static readonly KeyValuePair<string, int>[] IptcNames =
        {
            new KeyValuePair<string, int>("Object Name", 5), new KeyValuePair<string, int>("Category", 15), new KeyValuePair<string, int>("Supplemental Category", 20),
            new KeyValuePair<string, int>("Keywords", 25), new KeyValuePair<string, int>("Special Instructions", 40), new KeyValuePair<string, int>("Date Created", 55),
            new KeyValuePair<string, int>("By-line", 80), new KeyValuePair<string, int>("City", 90), new KeyValuePair<string, int>("Province/State", 95),
            new KeyValuePair<string, int>("Country/Primary Location Name", 101), new KeyValuePair<string, int>("Headline", 105), new KeyValuePair<string, int>("Credit", 110),
            new KeyValuePair<string, int>("Source", 115), new KeyValuePair<string, int>("Copyright Notice", 116), new KeyValuePair<string, int>("Caption", 120),
            new KeyValuePair<string, int>("Writer/Editor", 122),
        };

        private static int? IptcNumber(string name)
        {
            foreach (var pair in IptcNames)
                if (string.Equals(pair.Key, name.Trim(), StringComparison.OrdinalIgnoreCase)) return pair.Value;
            return null;
        }

        /// <inheritdoc/>
        public override string ToString() => Format + " metadata, " + Count.ToString(CultureInfo.InvariantCulture) + " values";
    }
}
