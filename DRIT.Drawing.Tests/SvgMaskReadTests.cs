using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests
{
    /// <summary>What an SVG mask does to the group that uses it: the luminance (or the alpha) of what it draws, and nothing outside what it draws.</summary>
    [TestClass]
    public class SvgMaskReadTests
    {
        private static Bitmap Render(string maskAttributes, string maskContent, bool inDefs)
        {
            string mask = "<mask id=\"m\" " + maskAttributes + ">" + maskContent + "</mask>";
            string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"50\" viewBox=\"0 0 100 50\">"
                + (inDefs ? "<defs>" + mask + "</defs>" : "")
                + "<rect width=\"100\" height=\"50\" fill=\"#ffffff\"/>"
                + (inDefs ? "" : mask)
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g></svg>";
            using var read = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svg)));
            return read.RenderToBitmap();
        }

        [TestMethod]
        public void Svg_ReadMaskInDefs_MasksTheGroup()
        {
            using var bitmap = Render("maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"", "<rect x=\"0\" y=\"0\" width=\"50\" height=\"50\" fill=\"#ffffff\"/>", inDefs: true);

            Assert.AreEqual(0, bitmap.GetPixel(25, 25).R, 3, "inside the white part of the mask the group shows");
            Assert.AreEqual(255, bitmap.GetPixel(75, 25).R, 3, "outside what the mask draws the group is hidden");
        }

        [TestMethod]
        public void Svg_ReadMask_UsesTheLuminanceOfWhatItDraws()
        {
            using var bitmap = Render("maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"",
                "<rect x=\"0\" y=\"0\" width=\"50\" height=\"50\" fill=\"#000000\"/><rect x=\"50\" y=\"0\" width=\"50\" height=\"50\" fill=\"#808080\"/>", inDefs: false);

            Assert.AreEqual(255, bitmap.GetPixel(25, 25).R, 3, "black in a mask hides the group");
            Assert.AreEqual(255 - 128, bitmap.GetPixel(75, 25).R, 4, "mid grey in a mask shows the group by about half");
        }

        [TestMethod]
        public void Svg_ReadMaskOfTypeAlpha_UsesOnlyTheAlphaOfWhatItDraws()
        {
            using var bitmap = Render("mask-type=\"alpha\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"",
                "<rect x=\"0\" y=\"0\" width=\"50\" height=\"50\" fill=\"#000000\"/>", inDefs: false);

            Assert.AreEqual(0, bitmap.GetPixel(25, 25).R, 3, "an opaque black shape is a full mask by alpha");
            Assert.AreEqual(255, bitmap.GetPixel(75, 25).R, 3, "no shape, no mask: the group is hidden");
        }

        [TestMethod]
        public void Svg_ReadMaskOfTypeAlphaInTheStyle_UsesOnlyTheAlphaOfWhatItDraws()
        {
            using var bitmap = Render("style=\"mask-type:alpha\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"",
                "<rect x=\"0\" y=\"0\" width=\"10\" height=\"10\" fill=\"#000000\"/>", inDefs: false);

            Assert.AreEqual(0, bitmap.GetPixel(5, 5).R, 3);
            Assert.AreEqual(255, bitmap.GetPixel(50, 25).R, 3, "the shape covers 10 by 10: the rest of the group is hidden");
        }

        [TestMethod]
        public void Svg_ReadMask_OfSeveralShapesAndAGroup_CoversAllOfThem()
        {
            using var bitmap = Render("maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"",
                "<g transform=\"translate(60 0)\"><rect width=\"20\" height=\"50\" fill=\"#ffffff\"/></g><rect x=\"0\" y=\"0\" width=\"20\" height=\"50\" fill=\"#ffffff\"/>", inDefs: false);

            Assert.AreEqual(0, bitmap.GetPixel(10, 25).R, 3);
            Assert.AreEqual(0, bitmap.GetPixel(70, 25).R, 3, "the shape in the group is in the mask, moved by the group");
            Assert.AreEqual(255, bitmap.GetPixel(40, 25).R, 3);
        }

        [TestMethod]
        public void Svg_ReadMask_InATransformedGroup_IsInTheCoordinatesOfThatGroup()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"50\" viewBox=\"0 0 100 50\">"
                + "<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"20\" height=\"20\"><rect width=\"20\" height=\"20\" fill=\"#ffffff\"/></mask>"
                + "<rect width=\"100\" height=\"50\" fill=\"#ffffff\"/>"
                + "<g transform=\"translate(40 10)\" mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g></svg>";
            using var read = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svg)));
            using var bitmap = read.RenderToBitmap();

            Assert.AreEqual(0, bitmap.GetPixel(50, 20).R, 3, "the 20 by 20 mask is moved with the group");
            Assert.AreEqual(255, bitmap.GetPixel(10, 20).R, 3);
            Assert.AreEqual(255, bitmap.GetPixel(70, 20).R, 3);
        }

        private static Bitmap RenderSvg(string body)
        {
            string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"50\" viewBox=\"0 0 100 50\">"
                + "<rect width=\"100\" height=\"50\" fill=\"#ffffff\"/>" + body + "</svg>";
            using var read = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svg)));
            return read.RenderToBitmap();
        }

        [TestMethod]
        public void Svg_ReadMask_ThatUsesItself_IsReadAndHidesWhatItMasksInside()
        {
            using var bitmap = RenderSvg("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\">"
                + "<rect width=\"50\" height=\"50\" fill=\"#ffffff\"/><g mask=\"url(#m)\"><rect x=\"50\" width=\"50\" height=\"50\" fill=\"#ffffff\"/></g></mask>"
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g>");

            Assert.AreEqual(0, bitmap.GetPixel(25, 25).R, 3, "the part that does not use the mask is in it");
            Assert.AreEqual(255, bitmap.GetPixel(75, 25).R, 3, "the part inside the cycle is masked by nothing, so it is hidden");
        }

        [TestMethod]
        public void Svg_ReadMask_WithLengthsThatHaveUnits_HasTheirArea()
        {
            using var bitmap = RenderSvg("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0px\" y=\"0px\" width=\"50px\" height=\"100%\"><rect width=\"100\" height=\"50\" fill=\"#ffffff\"/></mask>"
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g>");

            Assert.AreEqual(0, bitmap.GetPixel(25, 25).R, 3, "inside the 50px wide area");
            Assert.AreEqual(255, bitmap.GetPixel(75, 25).R, 3, "outside it");
        }

        [TestMethod]
        public void Svg_ReadMask_WithAPercentageArea_IsRelativeToTheViewport()
        {
            using var bitmap = RenderSvg("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"50%\" height=\"100%\"><rect width=\"100\" height=\"50\" fill=\"#ffffff\"/></mask>"
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g>");

            Assert.AreEqual(0, bitmap.GetPixel(25, 25).R, 3);
            Assert.AreEqual(255, bitmap.GetPixel(75, 25).R, 3);
        }

        [TestMethod]
        public void Svg_ReadMask_ClipsWhatItDrawsToItsArea()
        {
            using var bitmap = RenderSvg("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"50\" height=\"50\"><rect width=\"100\" height=\"50\" fill=\"#ffffff\"/></mask>"
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g>");

            Assert.AreEqual(0, bitmap.GetPixel(25, 25).R, 3);
            Assert.AreEqual(255, bitmap.GetPixel(60, 25).R, 3, "the rectangle is 100 wide, the area 50: the rest is not in the mask");
            Assert.AreEqual(255, bitmap.GetPixel(95, 25).R, 3);
        }

        [TestMethod]
        public void Svg_ReadMask_InheritsTheStyleOfItsElementAndItsPlace()
        {
            using var own = RenderSvg("<mask id=\"m\" fill=\"#ffffff\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"><rect width=\"100\" height=\"50\"/></mask>"
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g>");
            Assert.AreEqual(0, own.GetPixel(50, 25).R, 3, "the fill of the mask element is the fill of its rectangle");

            using var place = RenderSvg("<g fill=\"#ffffff\"><mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"><rect width=\"100\" height=\"50\"/></mask></g>"
                + "<g mask=\"url(#m)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g>");
            Assert.AreEqual(0, place.GetPixel(50, 25).R, 3, "the fill of the group around the mask is inherited");
        }

        [TestMethod]
        public void Svg_ReadMask_UnderAScaledGroup_HasTheCoverageOfTheScaledGroup()
        {
            // the mask is 20 by 20 in the units of the group, which are 2 pixels
            using var bitmap = RenderSvg("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"20\" height=\"20\"><rect width=\"20\" height=\"20\" fill=\"#ffffff\"/></mask>"
                + "<g transform=\"scale(2)\" mask=\"url(#m)\"><rect width=\"50\" height=\"25\" fill=\"#000000\"/></g>");

            Assert.AreEqual(0, bitmap.GetPixel(30, 30).R, 3, "inside 40 by 40 pixels");
            Assert.AreEqual(255, bitmap.GetPixel(60, 20).R, 3, "outside it: the mask was not shrunk or stretched");
            Assert.AreEqual(255, bitmap.GetPixel(20, 45).R, 3);
        }

        [TestMethod]
        public void Svg_ReadMask_WithAreaAtNegativeCoordinates_IsDrawn()
        {
            using var bitmap = RenderSvg("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"-30\" y=\"-30\" width=\"60\" height=\"60\"><rect x=\"-30\" y=\"-30\" width=\"60\" height=\"60\" fill=\"#ffffff\"/></mask>"
                + "<g transform=\"translate(50 25)\" mask=\"url(#m)\"><rect x=\"-50\" y=\"-25\" width=\"100\" height=\"50\" fill=\"#000000\"/></g>");

            Assert.AreEqual(0, bitmap.GetPixel(40, 20).R, 3, "left of and above the origin of the group");
            Assert.AreEqual(0, bitmap.GetPixel(60, 30).R, 3);
            Assert.AreEqual(255, bitmap.GetPixel(10, 25).R, 3);
        }

        [TestMethod]
        public void Svg_WriteMasks_GivesEveryMaskAnIdOfItsOwn_AlsoInsideAPattern()
        {
            // a layer with a mask inside the scene of a pattern, and another one outside it: the pattern is written by a drawing context of its own
            using var inner = new SvgImage(20, 20);
            using (var g = inner.CreateGraphics())
            {
                using var mask = new SolidBrush(Color.FromArgb(128, 255, 255, 255));
                using var fill = new SolidBrush(Color.FromArgb(255, 0, 0, 200));
                g.BeginLayer(new LayerOptions { OpacityMask = mask });
                g.FillRectangle(fill, 0, 0, 20, 20);
                g.EndLayer();
            }

            using var page = new SvgImage(60, 40);
            using (var g = page.CreateGraphics())
            {
                using var tile = TextureBrush.FromScene(inner, new RectangleF(0, 0, 20, 20), WrapMode.Tile);
                g.FillRectangle(tile, 0, 0, 60, 20);
                using var mask = new SolidBrush(Color.FromArgb(128, 255, 255, 255));
                using var fill = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.BeginLayer(new LayerOptions { OpacityMask = mask });
                g.FillRectangle(fill, 0, 20, 60, 20);
                g.EndLayer();
            }

            using var stream = new MemoryStream();
            page.Save(stream, ImageFormat.Svg);
            stream.Position = 0;
            var document = XDocument.Load(stream);
            var ids = document.Descendants().Where(e => e.Name.LocalName == "mask").Select(e => (string?)e.Attribute("id")).ToList();

            Assert.AreEqual(2, ids.Count, "both masks are written");
            Assert.AreEqual(ids.Count, ids.Distinct().Count(), "an id is used by one mask only: " + string.Join(",", ids));
        }
    }
}
