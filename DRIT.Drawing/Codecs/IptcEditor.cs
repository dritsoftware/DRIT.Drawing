using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DRIT.Drawing.Codecs
{
    /// <summary>Changes one dataset of record 2 in an IPTC-IIM block (<c>/iptc/{str=Keywords}</c>) and gives the block back, as UTF-8.</summary>
    internal static class IptcEditor
    {
        private sealed class Dataset
        {
            public byte Record;
            public byte Number;
            public byte[] Data = Array.Empty<byte>();
        }

        private const int MaxBlockLength = 1024 * 1024;

        /// <summary>The block with dataset <paramref name="number"/> of record 2 set to a text or a list of texts (a dataset that occurs once for each keyword).</summary>
        public static byte[] Set(byte[]? block, int number, object value)
        {
            List<Dataset> datasets = Parse(block);
            datasets.RemoveAll(d => d.Record == 2 && d.Number == number);
            var texts = new List<string>();
            if (value is string single)
            {
                texts.Add(single);
            }
            else if (value is IEnumerable sequence && !(value is IDictionary))
            {
                foreach (object? item in sequence)
                    texts.Add(Convert.ToString(item, CultureInfo.InvariantCulture) ?? throw new ArgumentException("A dataset value must not be null.", nameof(value)));
            }
            else
            {
                texts.Add(Convert.ToString(value, CultureInfo.InvariantCulture) ?? throw new ArgumentException("A dataset value must not be null.", nameof(value)));
            }

            if (texts.Count == 0)
                throw new ArgumentException("A dataset needs at least one value.", nameof(value));
            foreach (string text in texts)
            {
                byte[] data = Encoding.UTF8.GetBytes(text);
                if (data.Length > 32767)
                    throw new ArgumentException("An IPTC dataset holds at most 32,767 bytes.", nameof(value));
                datasets.Add(new Dataset { Record = 2, Number = (byte)number, Data = data });
            }

            return Build(datasets) ?? throw new ArgumentException("The IPTC datasets are too large.", nameof(value));
        }

        /// <summary>The block without dataset <paramref name="number"/> of record 2, or null when no dataset is left.</summary>
        public static byte[]? Remove(byte[] block, int number)
        {
            List<Dataset> datasets = Parse(block);
            datasets.RemoveAll(d => d.Record == 2 && d.Number == number);
            return Build(datasets);
        }

        // Datasets other than record 2 are kept as they are; the text of record 2 is decoded (UTF-8, or Latin-1 when it is not UTF-8) so that it can be written as UTF-8.
        private static List<Dataset> Parse(byte[]? block)
        {
            var datasets = new List<Dataset>();
            if (block == null)
                return datasets;
            int p = 0;
            while (p + 5 <= block.Length && block[p] == 0x1C)
            {
                int length = (block[p + 3] << 8) | block[p + 4];
                if ((length & 0x8000) != 0 || p + 5 + length > block.Length)
                    break;
                byte record = block[p + 1], number = block[p + 2];
                if (!(record == 1 && number == 90)) // the character set is written again
                {
                    byte[] data;
                    if (record == 2)
                        data = Encoding.UTF8.GetBytes(MetadataReader.IptcText(block, p + 5, length));
                    else
                    {
                        data = new byte[length];
                        Buffer.BlockCopy(block, p + 5, data, 0, length);
                    }

                    datasets.Add(new Dataset { Record = record, Number = number, Data = data });
                }

                p += 5 + length;
            }

            return datasets;
        }

        private static byte[]? Build(List<Dataset> datasets)
        {
            if (!datasets.Exists(d => d.Record == 2))
                return null;
            datasets = datasets.OrderBy(d => d.Record).ToList(); // record order; the order inside a record is kept
            using (var stream = new MemoryStream())
            {
                stream.Write(new byte[] { 0x1C, 0x01, 90, 0x00, 0x03, 0x1B, 0x25, 0x47 }, 0, 8);
                foreach (Dataset dataset in datasets)
                {
                    stream.Write(new byte[] { 0x1C, dataset.Record, dataset.Number, (byte)(dataset.Data.Length >> 8), (byte)dataset.Data.Length }, 0, 5);
                    stream.Write(dataset.Data, 0, dataset.Data.Length);
                }

                return stream.Length > MaxBlockLength ? null : stream.ToArray();
            }
        }
    }
}
