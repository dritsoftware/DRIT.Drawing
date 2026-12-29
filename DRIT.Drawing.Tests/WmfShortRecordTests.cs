using DRIT.Drawing.Metafile.Wmf.Enumerations;
using DRIT.Drawing.Metafile.Wmf.Records;
using DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Records whose size differs from the usual form are written back as they were read: the reserved word of the state records that a
    /// writer left out, and the reserved word of a META_DIBBITBLT without a bitmap, which sits between XSrc and Height (MS-WMF 2.3.1.2).
    /// </summary>
    [TestClass]
    public class WmfShortRecordTests
    {
        private static byte[] Write(Record record)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream))
                record.Write(writer);
            return stream.ToArray();
        }

        private static T Read<T>(T record, uint sizeInWords, byte[] parameters) where T : Record
        {
            record.Header.RecordSize = sizeInWords;
            using var reader = new BinaryReader(new MemoryStream(parameters));
            record.Read(reader);
            return record;
        }

        [TestMethod]
        public void StateRecordOfFourWords_IsWrittenBackWithoutTheReservedWord()
        {
            var transparent = new byte[] { 1, 0 };
            Record[] records =
            {
                Read(new META_SETBKMODE(), 4, transparent),
                Read(new META_SETROP2(), 4, transparent),
                Read(new META_SETPOLYFILLMODE(), 4, transparent),
                Read(new META_SETSTRETCHBLTMODE(), 4, transparent),
                Read(new META_SETTEXTALIGN(), 4, transparent),
            };
            foreach (Record record in records)
                CollectionAssert.AreEqual(transparent, Write(record), record.GetType().Name);
        }

        [TestMethod]
        public void StateRecordOfFiveWords_KeepsItsReservedWord()
        {
            var parameters = new byte[] { 2, 0, 7, 0 };
            Record[] records =
            {
                Read(new META_SETBKMODE(), 5, parameters),
                Read(new META_SETROP2(), 5, parameters),
                Read(new META_SETPOLYFILLMODE(), 5, parameters),
                Read(new META_SETSTRETCHBLTMODE(), 5, parameters),
                Read(new META_SETTEXTALIGN(), 5, parameters),
            };
            foreach (Record record in records)
                CollectionAssert.AreEqual(parameters, Write(record), record.GetType().Name);
        }

        [TestMethod]
        public void DibBitBltWithoutABitmap_HasItsReservedWordBeforeTheHeight()
        {
            // RasterOperation PATCOPY (0x00F00021), YSrc 1, XSrc 2, Reserved 0, Height 30, Width 40, YDest 5, XDest 6
            var parameters = new byte[] { 0x21, 0x00, 0xF0, 0x00, 1, 0, 2, 0, 0, 0, 30, 0, 40, 0, 5, 0, 6, 0 };
            var record = new META_DIBBITBLT();
            record.Header.RecordFunction = RecordType.META_DIBBITBLT;
            Read(record, 12, parameters);

            Assert.IsNull(record.Target);
            Assert.AreEqual((short)1, record.YSrc);
            Assert.AreEqual((short)2, record.XSrc);
            Assert.AreEqual((short)30, record.Height);
            Assert.AreEqual((short)40, record.Width);
            Assert.AreEqual((short)5, record.YDest);
            Assert.AreEqual((short)6, record.XDest);
            CollectionAssert.AreEqual(parameters, Write(record));
        }
    }
}
