using System.Text;
using DRIT.Drawing.Metafile;
using DRIT.Drawing.Metafile.Wmf.Records;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Every record of a WMF that GDI wrote (<c>gdi-all-records.wmf</c>: about eighty records, nearly every kind GDI puts in a WMF; <c>tools/rendering/ProbeGdi --recordwmfall</c> in the XPS repository makes it)
    /// is read by its record class and written again: the parameters must come back byte for byte, and the class must know the record (an unknown one is kept as a header only, which cannot be written).
    /// </summary>
    [TestClass]
    public class WmfRecordRoundTripTests
    {
        private static byte[] File() => System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestAssets", "Wmf", "gdi-all-records.wmf"));

        // the parameters (after the 6 bytes of header) of each record in the file, and its function
        private static List<(ushort Function, byte[] Parameters)> Raw(byte[] file)
        {
            var list = new List<(ushort, byte[])>();
            for (int pos = 22 + 18; pos + 6 <= file.Length;)
            {
                uint words = BitConverter.ToUInt32(file, pos);
                ushort function = BitConverter.ToUInt16(file, pos + 4);
                var parameters = new byte[words * 2 - 6];
                Array.Copy(file, pos + 6, parameters, 0, parameters.Length);
                list.Add((function, parameters));
                if (function == 0) break;
                pos += (int)words * 2;
            }

            return list;
        }

        [TestMethod]
        public void TheWholeFileThatGdiWrote_IsWrittenBackByteForByte()
        {
            var file = File();
            var written = new MetafileWriter().WriteToBytes(new MetafileReader().Read(file));

            Assert.AreEqual(file.Length, written.Length, "the length");
            int first = Enumerable.Range(0, file.Length).FirstOrDefault(i => file[i] != written[i], -1);
            Assert.AreEqual(-1, first, "the first byte that differs");
        }

        [TestMethod]
        public void EveryRecordThatGdiWrote_IsReadAndWrittenBackByteForByte()
        {
            var file = File();
            var raw = Raw(file);
            var document = new MetafileReader().Read(file);
            var records = document.WmfRecords;
            Assert.AreEqual(raw.Count, records.Count, "one record for each record of the file");

            var problems = new StringBuilder();
            for (int i = 0; i < raw.Count; i++)
            {
                var record = records[i];
                string name = "#" + i + " 0x" + raw[i].Function.ToString("X4") + " (" + record.GetType().Name + ")";
                if (record.GetType() == typeof(Record))
                {
                    problems.AppendLine(name + ": no class reads this record");
                    continue;
                }

                using var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream))
                {
                    record.Write(writer);
                }

                var written = stream.ToArray();
                var expected = raw[i].Parameters;
                // a record is padded to a whole number of words: compare what the class wrote with the start of the parameters, and what is left must be padding
                bool same = written.Length <= expected.Length && written.Length >= expected.Length - 1 && expected.Take(written.Length).SequenceEqual(written);
                if (!same)
                {
                    problems.AppendLine(name + ": wrote " + written.Length + " bytes, the file has " + expected.Length + (written.Length == expected.Length ? " (different)" : string.Empty));
                }
            }

            Assert.AreEqual(string.Empty, problems.ToString(), "records that do not round trip");
        }
    }
}
