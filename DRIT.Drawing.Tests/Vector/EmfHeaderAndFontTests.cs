using System.IO;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Metafile;
using DRIT.Drawing.Metafile.Emf.Records.ObjectRecordTypes;
using DRIT.Drawing.Metafile.Emf.Records.StateRecordTypes;
using DRIT.Drawing.Metafile.Emf.Records.StateRecordTypes;
using DRIT.Drawing.Text;
using DrawingFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Tests.Vector
{
    /// <summary>What an EMF written from a recorded scene says about its size and its fonts, which a reader takes literally.</summary>
    [TestClass]
    public class EmfHeaderAndFontTests
    {
        private static MetafileDocument Written(SvgImage image)
        {
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Emf);
            return new MetafileReader().Read(stream.ToArray());
        }

        [TestMethod]
        public void EmfHeader_GivesThePictureItsOwnSize_OnBothAxes()
        {
            // 28.95 x 31.67 mm: in whole millimeters the reference device would be 29 x 32 and a reader would stretch the picture by 1 % vertically
            using var image = new SvgImage(1200, 1313, 1053f, 1053f);
            using (var graphics = image.CreateGraphics())
            {
                graphics.Clear(Color.White);
            }

            var header = Written(image).EmfRecords.OfType<EMR_HEADER>().Single().HeaderObject;

            var width = (header.Frame.Right - header.Frame.Left) / 100.0 * header.Device.cx / header.Millimeters.cx;
            var height = (header.Frame.Bottom - header.Frame.Top) / 100.0 * header.Device.cy / header.Millimeters.cy;
            Assert.AreEqual(1200.0, width, 1.5);
            Assert.AreEqual(1313.0, height, 1.5);
        }

        [TestMethod]
        public void EmfFont_HasTheHeightOfItsSizeInItsOwnUnit()
        {
            using var image = new SvgImage(400, 100, 96f, 96f);
            using (var graphics = image.CreateGraphics())
            using (var font = new DrawingFont(new FontFamily(GenericFontFamilies.SansSerif), 20f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Black))
            {
                graphics.ScaleTransform(2f, 2f);
                graphics.DrawString("Text", font, brush, new DRIT.Drawing.Geometry.RectangleF(5, 5, 300, 40));
            }

            var heights = Written(image).EmfRecords.OfType<EMR_EXTCREATEFONTINDIRECTW>().Select(r => r.Font.Height).ToList();

            Assert.AreEqual(1, heights.Count);
            Assert.AreEqual(-20, heights[0], "20 pixels of the world (the world transform makes them 40 on the page), not 20 points");
        }

        [TestMethod]
        public void EmfFont_IsSelectedAgain_AfterTheDeviceContextWasRestored()
        {
            // RestoreDC brings back the font that was selected when the DC was saved: text drawn after it must select its font again
            using var image = new SvgImage(400, 100, 96f, 96f);
            using (var graphics = image.CreateGraphics())
            using (var font = new DrawingFont(new FontFamily(GenericFontFamilies.SansSerif), 20f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Black))
            {
                for (var i = 0; i < 3; i++)
                {
                    var state = graphics.Save();
                    graphics.DrawString("Word" + i, font, brush, new DRIT.Drawing.Geometry.RectangleF(5 + i * 100, 5, 90, 40));
                    graphics.Restore(state);
                }
            }

            var records = Written(image).EmfRecords;
            var font1 = records.OfType<EMR_EXTCREATEFONTINDIRECTW>().Single().IhFont;
            var selections = 0;
            foreach (var record in records)
            {
                if (record is EMR_SELECTOBJECT select && select.ObjectIndex == font1) selections++;
            }

            Assert.AreEqual(3, selections, "the font is selected before each of the three texts");
        }

        [TestMethod]
        public void EmfFont_InPoints_IsScaledToTheResolution()
        {
            using var image = new SvgImage(400, 100, 192f, 192f);
            using (var graphics = image.CreateGraphics())
            using (var font = new DrawingFont(new FontFamily(GenericFontFamilies.SansSerif), 12f, FontStyle.Regular, GraphicsUnit.Point))
            using (var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Black))
            {
                graphics.DrawString("Text", font, brush, new DRIT.Drawing.Geometry.RectangleF(5, 5, 300, 40));
            }

            var heights = Written(image).EmfRecords.OfType<EMR_EXTCREATEFONTINDIRECTW>().Select(r => r.Font.Height).ToList();

            Assert.AreEqual(-32, heights.Single(), "12 points at 192 dpi");
        }

        [TestMethod]
        public void EmfFont_OfA_PlainLogFont_IsReadWith32BitFieldsAndItsFaceName()
        {
            // the record of a metafile that holds a LOGFONTW (92 bytes) and not the extended form (332 bytes)
            using var image = new SvgImage(400, 100, 96f, 96f);
            using (var graphics = image.CreateGraphics())
            using (var font = new DrawingFont("Courier New", 20f, FontStyle.Italic, GraphicsUnit.Pixel))
            using (var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Black))
            {
                graphics.DrawString("Text", font, brush, new DRIT.Drawing.Geometry.RectangleF(5, 5, 300, 40));
            }

            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Emf);
            var emf = stream.ToArray();
            var position = 0;
            while (System.BitConverter.ToUInt32(emf, position) != 82)
            {
                position += (int)System.BitConverter.ToUInt32(emf, position + 4);
            }

            var size = (int)System.BitConverter.ToUInt32(emf, position + 4);
            Assert.IsTrue(size >= 332);
            var plain = emf.Take(position + 104).Concat(emf.Skip(position + size)).ToArray();
            System.BitConverter.GetBytes(104u).CopyTo(plain, position + 4);
            System.BitConverter.GetBytes((uint)plain.Length).CopyTo(plain, 48);

            var fonts = new MetafileReader().Read(plain).EmfRecords.OfType<EMR_EXTCREATEFONTINDIRECTW>().Select(r => r.Font).ToList();

            Assert.AreEqual(1, fonts.Count);
            Assert.AreEqual("Courier New", fonts[0].Facename.TrimEnd('\0'));
            Assert.AreEqual(-20, fonts[0].Height);
            Assert.AreEqual(1, fonts[0].Italic);
        }
    }
}
