using System.Text;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing.Tests
{
    /// <summary>Aliased edges (<c>SmoothingMode.None</c>, set explicitly) are <c>shape-rendering="crispEdges"</c> in SVG; a scene that never set the smoothing mode is written as before.</summary>
    [TestClass]
    public class SvgShapeRenderingTests
    {
        private static string Svg(Action<Graphics> draw)
        {
            using var svg = new SvgImage(50, 50);
            using (var g = svg.CreateGraphics())
            {
                draw(g);
            }

            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static int Count(string text, string part)
        {
            int n = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        private static void Triangle(Graphics g, float x)
        {
            using var brush = new SolidBrush(Color.Black);
            using var path = new GraphicsPath();
            path.AddPolygon(new[] { new PointF(x, 5), new PointF(x + 10, 5), new PointF(x + 10, 15) });
            g.FillPath(brush, path);
        }

        [TestMethod]
        public void ASceneThatNeverSetTheSmoothingMode_HasNoShapeRendering()
        {
            Assert.AreEqual(0, Count(Svg(g => Triangle(g, 5)), "shape-rendering"));
        }

        [TestMethod]
        public void AntiAliasedElements_HaveNone_AndAliasedOnesAreCrisp_AndTheModeComesBackWithRestore()
        {
            var text = Svg(g =>
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Triangle(g, 5);
                var state = g.Save();
                g.SmoothingMode = SmoothingMode.None;
                Triangle(g, 20);
                using (var pen = new Pen(Color.Black, 2f))
                using (var line = new GraphicsPath())
                {
                    line.AddLine(new PointF(5, 30), new PointF(40, 30));
                    g.DrawPath(pen, line);
                }

                g.Restore(state);
                Triangle(g, 35);
            });

            Assert.AreEqual(2, Count(text, "shape-rendering=\"crispEdges\""), "the aliased fill and the aliased stroke, not the two anti-aliased fills");
        }

        private static string RoundTrip(string svgText)
        {
            using var svg = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svgText)));
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        [TestMethod]
        public void TheReader_ReadsShapeRendering_OnTheElement_TheGroup_AndInTheStyleAttribute()
        {
            var text = RoundTrip(
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"50\" height=\"50\">"
                + "<path d=\"M5 5L15 5L15 15Z\" fill=\"black\" shape-rendering=\"crispEdges\"/>"
                + "<path d=\"M20 5L30 5L30 15Z\" fill=\"black\"/>"
                + "<g shape-rendering=\"optimizeSpeed\"><path d=\"M5 20L15 20L15 30Z\" fill=\"black\"/><rect x=\"20\" y=\"20\" width=\"10\" height=\"10\"/></g>"
                + "<path d=\"M35 5L45 5L45 15Z\" fill=\"black\" style=\"shape-rendering:crispEdges\"/>"
                + "<path d=\"M35 20L45 20L45 30Z\" fill=\"black\" shape-rendering=\"geometricPrecision\"/>"
                + "</svg>");

            Assert.AreEqual(4, Count(text, "shape-rendering=\"crispEdges\""), "the element, the two shapes of the group, the one with the style attribute; not the plain one and not geometricPrecision");
        }

        [TestMethod]
        public void ACrispShape_IsDrawnWithoutSmoothing_AndTheModeComesBackForTheNext()
        {
            using var svg = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"20\"><path d=\"M0 0L20 0L20 20Z\" fill=\"black\" shape-rendering=\"crispEdges\"/></svg>")));
            var hints = svg.Scene.Commands.OfType<DRIT.Drawing.Vector.Commands.SetHintCommand>().Select(c => c.Value).OfType<SmoothingMode>().ToList();

            CollectionAssert.AreEqual(new[] { SmoothingMode.None }, hints, "one change of the mode, and the restore (a command of its own) brings it back");
            Assert.IsTrue(svg.Scene.Commands.Last() is DRIT.Drawing.Vector.Commands.RestoreStateCommand);
        }
    }
}
