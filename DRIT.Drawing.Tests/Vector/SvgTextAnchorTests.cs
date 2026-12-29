using System.IO;
using System.Text;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Vector
{
    /// <summary>text-anchor puts the text on the x position of the element: it starts there, is centred on it, or ends there.</summary>
    [TestClass]
    public class SvgTextAnchorTests
    {
        /// <summary>The first and last column that has dark pixels after the SVG with one text at x = 150 is rendered.</summary>
        private static (int First, int Last) InkExtent(string anchorAttribute)
        {
            string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"60\">"
                       + "<rect width=\"300\" height=\"60\" fill=\"white\"/>"
                       + $"<text x=\"150\" y=\"40\" font-family=\"Arial\" font-size=\"24\" fill=\"black\" {anchorAttribute}>Anchor</text></svg>";
            using var image = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svg)));
            using Bitmap bitmap = image.RenderToBitmap();
            int first = -1, last = -1;
            for (int x = 0; x < bitmap.Width; x++)
            {
                for (int y = 0; y < bitmap.Height; y++)
                {
                    if (bitmap.GetPixel(x, y).R < 128)
                    {
                        if (first < 0) first = x;
                        last = x;
                        break;
                    }
                }
            }
            return (first, last);
        }

        [TestMethod]
        public void Svg_TextAnchorStart_TextBeginsAtX()
        {
            (int first, int last) = InkExtent("");
            Assert.IsTrue(first >= 148 && first <= 156, $"first ink column {first}");
            Assert.IsTrue(last > first + 40 && last < 300);
        }

        [TestMethod]
        public void Svg_TextAnchorMiddle_TextIsCentredOnX()
        {
            (int first, int last) = InkExtent("text-anchor=\"middle\"");
            Assert.IsTrue(first > 0 && last < 299, $"the text is on the canvas ({first}..{last})");
            Assert.AreEqual(150.0, (first + last) / 2.0, 6.0);
        }

        [TestMethod]
        public void Svg_TextAnchorEnd_TextEndsAtX()
        {
            (int first, int last) = InkExtent("text-anchor=\"end\"");
            Assert.IsTrue(first > 0, $"the text is on the canvas ({first}..{last})");
            Assert.AreEqual(150.0, last, 6.0);
        }

        [TestMethod]
        public void Svg_TextAnchorInheritedFromGroup_IsApplied()
        {
            string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"60\"><rect width=\"300\" height=\"60\" fill=\"white\"/>"
                       + "<g text-anchor=\"middle\"><text x=\"150\" y=\"40\" font-family=\"Arial\" font-size=\"24\" fill=\"black\">Anchor</text></g></svg>";
            using var image = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svg)));
            using Bitmap bitmap = image.RenderToBitmap();
            bool inkLeft = false, inkRight = false;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 100; x < 150; x++) if (bitmap.GetPixel(x, y).R < 128) inkLeft = true;
                for (int x = 150; x < 200; x++) if (bitmap.GetPixel(x, y).R < 128) inkRight = true;
            }
            Assert.IsTrue(inkLeft && inkRight, "the text straddles x = 150");
        }
    }
}
