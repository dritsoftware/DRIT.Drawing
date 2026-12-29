using DRIT.Drawing.Enums;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests
{
    [TestClass]
    public class FontFileAccessTests
    {
        [TestMethod]
        public void TryGetFontFile_OfAFontFromAFile_IsAFontThatCanBeLoadedAgain()
        {
            using var collection = new PrivateFontCollection();
            collection.AddFontFile(TestFont.Path);
            using var font = new DRIT.Drawing.Text.Font(collection.Families[0], 20, FontStyle.Regular, GraphicsUnit.Pixel);

            Assert.IsTrue(font.TryGetFontFile(out var file));

            Assert.IsNotNull(file);
            Assert.IsTrue(file!.Length > 1000);
            var version = (file[0] << 24) | (file[1] << 16) | (file[2] << 8) | file[3];
            Assert.IsTrue(version == 0x00010000 || version == 0x4F54544F, "a TrueType or OpenType file");
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "font-file-" + System.Guid.NewGuid().ToString("N") + ".ttf");
            System.IO.File.WriteAllBytes(path, file);
            try
            {
                using var again = new PrivateFontCollection();
                again.AddFontFile(path);
                Assert.AreEqual(collection.Families[0].Name, again.Families[0].Name);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [TestMethod]
        public void TryGetFontFile_GlyphIndicesOfAGlyphRun_AreThoseOfTheFile()
        {
            using var collection = new PrivateFontCollection();
            collection.AddFontFile(TestFont.Path);
            using var font = new DRIT.Drawing.Text.Font(collection.Families[0], 20, FontStyle.Regular, GraphicsUnit.Pixel);

            var run = GlyphRun.FromText("A", font, 20, new DRIT.Drawing.Geometry.PointF(0, 0));

            Assert.IsTrue(font.TryGetFontFile(out var file));
            Assert.IsTrue(run.GlyphIndices[0] > 0);
            // maxp.numGlyphs is above the glyph that the run names
            var count = ReadNumGlyphs(file!);
            Assert.IsTrue(run.GlyphIndices[0] < count);
        }

        private static int ReadNumGlyphs(byte[] file)
        {
            var tables = (file[4] << 8) | file[5];
            for (var i = 0; i < tables; i++)
            {
                var at = 12 + i * 16;
                if (System.Text.Encoding.ASCII.GetString(file, at, 4) == "maxp")
                {
                    var offset = (file[at + 8] << 24) | (file[at + 9] << 16) | (file[at + 10] << 8) | file[at + 11];
                    return (file[offset + 4] << 8) | file[offset + 5];
                }
            }

            return 0;
        }
    }
}
