using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Vector
{
    /// <summary>
    /// What the SVG writer and reader do with clips, gradients and patterns: a clip keeps its geometry (a <c>clipPath</c> of the path, a chain of them for a clip inside a clip, the scan lines
    /// only for a region that is nothing else), a clip is not inherited by the children of the group it clips, a radial gradient keeps its stops, spread and focus, and a pattern with one image is
    /// a texture brush when it is read.
    /// </summary>
    [TestClass]
    public class SvgClipAndBrushTests
    {
        private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"100\" height=\"100\" viewBox=\"0 0 100 100\">";

        private static string Save(Action<Graphics> draw, int size = 100)
        {
            using var image = new SvgImage(size, size);
            using (var g = image.CreateGraphics())
            {
                draw(g);
            }

            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Svg);
            return Encoding.UTF8.GetString(stream.ToArray()).TrimStart('﻿');
        }

        private static Bitmap Draw(string svg, int size = 100)
        {
            using var image = new SvgImage(new MemoryStream(Encoding.UTF8.GetBytes(svg)));
            return image.RenderToBitmap(size, size);
        }

        private static GraphicsPath Triangle(float x, float y, float w, float h)
        {
            var path = new GraphicsPath(FillMode.Alternate);
            path.AddPolygon(new[] { new PointF(x + w / 2, y), new PointF(x + w, y + h), new PointF(x, y + h) });
            return path;
        }

        // ---- writing a clip -------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void AClipThatIsAPath_IsAClipPathWithThePath()
        {
            var svg = Save(g =>
            {
                using var path = Triangle(10, 10, 80, 80);
                g.SetClip(path, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var clip = XDocument.Parse(svg).Descendants().Single(e => e.Name.LocalName == "clipPath");
            var shape = clip.Elements().Single();
            Assert.AreEqual("path", shape.Name.LocalName);
            Assert.AreEqual("M50 10L90 90L10 90Z", (string?)shape.Attribute("d"));
            Assert.AreEqual("evenodd", (string?)shape.Attribute("clip-rule"));
        }

        [TestMethod]
        public void AClipInsideAClip_IsAChain_ThatSvgReadsAsTheirIntersection()
        {
            var svg = Save(g =>
            {
                g.SetClip(new RectangleF(10, 10, 80, 80), CombineMode.Replace);
                using var path = Triangle(0, 0, 100, 100);
                g.SetClip(path, CombineMode.Intersect);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var clips = XDocument.Parse(svg).Descendants().Where(e => e.Name.LocalName == "clipPath").ToList();
            Assert.AreEqual(2, clips.Count);
            var first = clips.Single(c => c.Attribute("clip-path") is not null);
            var second = clips.Single(c => c.Attribute("clip-path") is null);
            Assert.AreEqual("url(#" + (string?)second.Attribute("id") + ")", (string?)first.Attribute("clip-path"));
            Assert.IsTrue(clips.IndexOf(second) < clips.IndexOf(first), "what is referred to is defined first");
        }

        [TestMethod]
        public void AnInfiniteClipIsLeftOut_AndAnInfiniteRegionIntersectedWithAPathIsThePath()
        {
            var svg = Save(g =>
            {
                using var path = Triangle(10, 10, 80, 80);
                g.SetClip(path, CombineMode.Intersect);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var clips = XDocument.Parse(svg).Descendants().Where(e => e.Name.LocalName == "clipPath").ToList();
            Assert.AreEqual(1, clips.Count);
            Assert.IsNull(clips[0].Attribute("clip-path"));
        }

        [TestMethod]
        public void AUnionOfClips_IsOneClipPathWithAllShapes()
        {
            var svg = Save(g =>
            {
                using var region = new Region(new RectangleF(0, 0, 30, 30));
                using var other = Triangle(50, 50, 40, 40);
                region.Union(other);
                g.SetClip(region, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var clip = XDocument.Parse(svg).Descendants().Single(e => e.Name.LocalName == "clipPath");
            CollectionAssert.AreEquivalent(new[] { "rect", "path" }, clip.Elements().Select(e => e.Name.LocalName).ToArray(), string.Join(",", clip.Elements().Select(e => e.Name.LocalName)));
        }

        [TestMethod]
        public void ADifferenceOfRegions_IsItsScanLines()
        {
            var svg = Save(g =>
            {
                using var region = new Region(new RectangleF(0, 0, 100, 100));
                region.Exclude(new RectangleF(20, 20, 60, 60));
                g.SetClip(region, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var clip = XDocument.Parse(svg).Descendants().Single(e => e.Name.LocalName == "clipPath");
            Assert.IsTrue(clip.Elements().All(e => e.Name.LocalName == "rect") && clip.Elements().Count() > 1);
        }

        [TestMethod]
        public void TheSameClip_IsOneDefinition()
        {
            var svg = Save(g =>
            {
                using var path = Triangle(10, 10, 80, 80);
                g.SetClip(path, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
                g.FillRectangle(new SolidBrush(Color.Blue), 0, 0, 50, 50);
            });

            Assert.AreEqual(1, XDocument.Parse(svg).Descendants().Count(e => e.Name.LocalName == "clipPath"));
        }

        // ---- reading a clip -------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void AClipPathRead_ClipsTheGroup()
        {
            using var bitmap = Draw(Svg + "<defs><clipPath id=\"c\"><path d=\"M50 10L90 90L10 90Z\"/></clipPath></defs><g clip-path=\"url(#c)\"><path d=\"M0 0L100 0L100 100L0 100Z\" fill=\"rgb(255,0,0)\"/></g></svg>");

            Assert.AreEqual(255, bitmap.GetPixel(50, 60).R);
            Assert.AreEqual(0, bitmap.GetPixel(15, 30).A, "outside the triangle");
        }

        [TestMethod]
        public void AClipPathThatNamesAnother_IsTheIntersection()
        {
            using var bitmap = Draw(Svg + "<defs><clipPath id=\"a\" clip-path=\"url(#b)\"><path d=\"M0 0L60 0L60 100L0 100Z\"/></clipPath><clipPath id=\"b\"><path d=\"M40 0L100 0L100 100L40 100Z\"/></clipPath></defs>"
                + "<g clip-path=\"url(#a)\"><path d=\"M0 0L100 0L100 100L0 100Z\" fill=\"rgb(255,0,0)\"/></g></svg>");

            Assert.AreEqual(0, bitmap.GetPixel(20, 50).A, "only in the first");
            Assert.AreEqual(255, bitmap.GetPixel(50, 50).R, "in both");
            Assert.AreEqual(0, bitmap.GetPixel(80, 50).A, "only in the second");
        }

        [TestMethod]
        public void TheClipOfAGroup_IsNotAppliedAgainToItsChildrenUnderTheirOwnTransform()
        {
            // the child group moves by 40: if it inherited the clip it would apply it a second time, moved, and nothing would be left
            using var bitmap = Draw(Svg + "<defs><clipPath id=\"c\"><path d=\"M0 0L100 0L100 100L0 100Z\"/></clipPath></defs>"
                + "<g clip-path=\"url(#c)\"><g transform=\"matrix(1 0 0 1 40 0)\"><path d=\"M0 0L50 0L50 100L0 100Z\" fill=\"rgb(255,0,0)\"/></g></g></svg>");

            Assert.AreEqual(255, bitmap.GetPixel(60, 50).R);
        }

        [TestMethod]
        public void AClipInTheTransformOfItsGroup_IsInThatSpace()
        {
            using var bitmap = Draw(Svg + "<defs><clipPath id=\"c\"><path d=\"M0 0L20 0L20 20L0 20Z\"/></clipPath></defs>"
                + "<g transform=\"matrix(1 0 0 1 50 50)\" clip-path=\"url(#c)\"><path d=\"M-50 -50L50 -50L50 50L-50 50Z\" fill=\"rgb(255,0,0)\"/></g></svg>");

            Assert.AreEqual(255, bitmap.GetPixel(60, 60).R, "the clip moved with the group");
            Assert.AreEqual(0, bitmap.GetPixel(10, 10).A);
        }

        [TestMethod]
        public void ClipsInATransformedScene_DrawAgainAsTheyWereDrawn()
        {
            using var direct = new Bitmap(100, 100);
            using var image = new SvgImage(100, 100);
            void Scene(Graphics g)
            {
                g.Clear(Color.White);
                g.TranslateTransform(10, 10);
                using var path = Triangle(0, 0, 80, 80);
                using var clip = new Region(path);
                clip.Transform(g.Transform);
                g.SetClip(clip, CombineMode.Replace);
                g.RotateTransform(20);
                g.FillRectangle(new SolidBrush(Color.Red), -20, -20, 140, 140);
            }

            using (var g = Graphics.FromImage(direct)) Scene(g);
            using (var g = image.CreateGraphics()) Scene(g);
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Svg);
            using var again = Draw(Encoding.UTF8.GetString(stream.ToArray()));

            var differing = 0;
            for (var y = 0; y < 100; y++)
            {
                for (var x = 0; x < 100; x++)
                {
                    var a = direct.GetPixel(x, y);
                    var b = again.GetPixel(x, y);
                    if (b.A == 0) b = Color.White;
                    if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 120) differing++;
                }
            }

            Assert.IsTrue(differing < 150, differing + " pixels differ");
        }

        // ---- gradients ------------------------------------------------------------------------------------------------------------

        private static PathGradientBrush Radial(WrapMode wrap, PointF focus, params (float Position, Color Color)[] stops)
        {
            var brush = new PathGradientBrush(new[] { new PointF(1, 0), new PointF(0, 1), new PointF(-1, 0), new PointF(0, -1) }, wrap)
            {
                CenterPoint = new PointF(0, 0),
                CenterColor = stops[0].Color,
                SurroundColors = new[] { stops[stops.Length - 1].Color },
                FocusScales = focus,
            };
            var blend = new ColorBlend(stops.Length) { Colors = stops.Select(s => s.Color).ToArray(), Positions = stops.Select(s => s.Position).ToArray() };
            brush.InterpolationColors = blend;
            brush.Transform = new Matrix(40, 0, 0, 40, 50, 50);
            return brush;
        }

        [TestMethod]
        public void ARadialGradient_KeepsAllItsStops_ItsSpreadAndItsFocus()
        {
            var svg = Save(g =>
            {
                using var brush = Radial(WrapMode.TileFlipXY, new PointF(0.25f, 0), (0f, Color.Red), (0.4f, Color.Lime), (1f, Color.Blue));
                g.FillRectangle(brush, 0, 0, 100, 100);
            });

            var gradient = XDocument.Parse(svg).Descendants().Single(e => e.Name.LocalName == "radialGradient");
            Assert.AreEqual(3, gradient.Elements().Count());
            Assert.AreEqual("reflect", (string?)gradient.Attribute("spreadMethod"));
            Assert.AreEqual("0.25", (string?)gradient.Attribute("fx"), "the focus is an offset in units of the radius (here 1)");
            Assert.AreEqual("0.4", (string?)gradient.Elements().ElementAt(1).Attribute("offset"));
            StringAssert.Contains((string?)gradient.Attribute("gradientTransform") ?? string.Empty, "matrix(40 0 0 40 50 50)");
        }

        [TestMethod]
        public void AFlippedGradient_ReflectsAndARepeatedOneRepeats()
        {
            var svg = Save(g =>
            {
                using var flipped = new LinearGradientBrush(new PointF(0, 0), new PointF(20, 0), Color.Red, Color.Blue) { WrapMode = WrapMode.TileFlipX };
                using var repeated = new LinearGradientBrush(new PointF(0, 0), new PointF(20, 0), Color.Red, Color.Blue) { WrapMode = WrapMode.Tile };
                g.FillRectangle(flipped, 0, 0, 100, 50);
                g.FillRectangle(repeated, 0, 50, 100, 50);
            });

            var spreads = XDocument.Parse(svg).Descendants().Where(e => e.Name.LocalName == "linearGradient").Select(e => (string?)e.Attribute("spreadMethod")).ToList();
            CollectionAssert.AreEquivalent(new[] { "reflect", "repeat" }, spreads);
        }

        [TestMethod]
        public void RadialGradientRead_HasItsStopsSpreadAndFocus()
        {
            var svg = Svg + "<defs><radialGradient id=\"g\" cx=\"0\" cy=\"0\" r=\"1\" fx=\"0.5\" fy=\"0\" gradientUnits=\"userSpaceOnUse\" spreadMethod=\"repeat\" gradientTransform=\"matrix(40 0 0 40 50 50)\">"
                + "<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/><stop offset=\"0.5\" stop-color=\"rgb(0,255,0)\"/><stop offset=\"1\" stop-color=\"rgb(0,0,255)\"/></radialGradient></defs>"
                + "<path d=\"M0 0L100 0L100 100L0 100Z\" fill=\"url(#g)\"/></svg>";
            using var bitmap = Draw(svg);

            // at the centre of the ellipse (50, 50), which is left of the focus (70, 50): the colour is between the red of the focus and the green at half way
            var centre = bitmap.GetPixel(50, 50);
            Assert.IsTrue(centre.G > centre.R && centre.G > 100, "the colour at the centre was " + centre);
            // the focus itself is the first stop
            var focus = bitmap.GetPixel(70, 50);
            Assert.IsTrue(focus.R > 220 && focus.G < 40, "the colour at the focus was " + focus);
        }

        [TestMethod]
        public void RadialGradientRead_IsAnEllipseBrushWithAllItsStopsInTheirOwnPositions()
        {
            var def = new DRIT.Drawing.Vector.Svg.SvgGradientDef { IsRadial = true, Cx = 50, Cy = 40, R = 30, Fx = 55, Fy = 40 };
            def.Stops.Add((0f, Color.Red));
            def.Stops.Add((0.5f, Color.Lime));
            def.Stops.Add((0.25f, Color.Blue)); // SVG raises an offset that goes backwards to the one before it
            def.Stops.Add((1f, Color.White));
            def.GradientTransform = new Matrix(2, 0, 0, 1, 0, 0);

            using var brush = (RadialGradientBrush)DRIT.Drawing.Vector.Svg.SvgBrushReader.GradientToBrush(def)!;
            Assert.AreEqual(new PointF(50, 40), brush.Center);
            Assert.AreEqual(new PointF(55, 40), brush.GradientOrigin);
            Assert.AreEqual(30f, brush.RadiusX);
            Assert.AreEqual(30f, brush.RadiusY);
            CollectionAssert.AreEqual(new[] { 0f, 0.5f, 0.5f, 1f }, brush.InterpolationColors.Positions);
            Assert.AreEqual(2f, brush.Transform.Elements[0]);
        }

        [TestMethod]
        public void RadialGradientRead_WithOneStopIsThatColourEverywhere()
        {
            var def = new DRIT.Drawing.Vector.Svg.SvgGradientDef { IsRadial = true, Cx = 10, Cy = 10, R = 5, Fx = 10, Fy = 10 };
            def.Stops.Add((0.3f, Color.Lime));
            using var brush = (RadialGradientBrush)DRIT.Drawing.Vector.Svg.SvgBrushReader.GradientToBrush(def)!;
            Assert.AreEqual(2, brush.InterpolationColors.Colors.Length);
        }

        [TestMethod]
        public void ATransformList_AppliesItsLastFunctionToThePointFirst()
        {
            // SVG: transform="translate(50 0) scale(2)" is translate * scale, so a point is scaled and then moved
            var svg = Svg + "<g transform=\"translate(50 0) scale(2)\"><rect x=\"0\" y=\"0\" width=\"10\" height=\"10\" fill=\"rgb(255,0,0)\"/></g></svg>";
            using var bitmap = Draw(svg);
            Assert.IsTrue(bitmap.GetPixel(60, 10).R > 240, "inside the moved, doubled square: " + bitmap.GetPixel(60, 10));
            Assert.AreEqual(0, bitmap.GetPixel(10, 5).A, "the square must not stay where it was");
        }

        [TestMethod]
        public void AShapeWithItsOwnTransform_IsDrawnTransformed_AndTheGroupsAroundItStillApply()
        {
            var svg = Svg + "<g transform=\"translate(0 50)\"><rect x=\"0\" y=\"0\" width=\"10\" height=\"10\" fill=\"rgb(255,0,0)\" transform=\"translate(50 0) scale(2)\"/></g></svg>";
            using var bitmap = Draw(svg);
            Assert.IsTrue(bitmap.GetPixel(60, 60).R > 240, "moved by the shape and by the group: " + bitmap.GetPixel(60, 60));
            Assert.AreEqual(0, bitmap.GetPixel(5, 55).A, "not where it was");
            Assert.AreEqual(0, bitmap.GetPixel(60, 10).A, "not only moved by the shape");
        }

        [TestMethod]
        public void RadialGradientRead_StretchedByItsTransformIsAnEllipseOnTheCanvas()
        {
            var svg = Svg + "<defs><radialGradient id=\"g\" cx=\"50\" cy=\"50\" r=\"40\" gradientUnits=\"userSpaceOnUse\" gradientTransform=\"translate(0 25) scale(1 0.5)\">"
                + "<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/><stop offset=\"1\" stop-color=\"rgb(0,0,255)\"/></radialGradient></defs>"
                + "<path d=\"M0 0L100 0L100 100L0 100Z\" fill=\"url(#g)\"/></svg>";
            using var bitmap = Draw(svg);

            // the ellipse is 40 wide to each side and 20 high to each side around (50, 50)
            var centre = bitmap.GetPixel(50, 50);
            var rightEdge = bitmap.GetPixel(85, 50);   // 0.875 of the horizontal radius
            var topEdge = bitmap.GetPixel(50, 35);     // 0.75 of the vertical radius
            var farAbove = bitmap.GetPixel(50, 10);    // outside: the last stop
            Assert.IsTrue(centre.R > 235 && centre.B < 20, "centre " + centre);
            Assert.IsTrue(rightEdge.B > 200 && rightEdge.R < 55, "right " + rightEdge);
            Assert.IsTrue(topEdge.B > 150 && topEdge.B < 215, "top " + topEdge);
            Assert.IsTrue(farAbove.B > 240 && farAbove.R < 15, "outside " + farAbove);
        }

        [TestMethod]
        public void TheEvaluatorOfARadialGradient_FollowsTheFocusAndTheSpread()
        {
            using var bitmap = new Bitmap(100, 100);
            using (var g = Graphics.FromImage(bitmap))
            using (var brush = Radial(WrapMode.Clamp, new PointF(0.5f, 0), (0f, Color.Red), (1f, Color.Blue)))
            {
                g.FillRectangle(brush, 0, 0, 100, 100);
            }

            var atFocus = bitmap.GetPixel(70, 50);
            var oppositeEdge = bitmap.GetPixel(11, 50);
            Assert.IsTrue(atFocus.R > 240 && atFocus.B < 15, "the colour at the focus was " + atFocus);
            Assert.IsTrue(oppositeEdge.B > 235 && oppositeEdge.R < 20, "the colour at the far edge was " + oppositeEdge);

            using var repeated = new Bitmap(100, 100);
            using (var g = Graphics.FromImage(repeated))
            using (var brush = Radial(WrapMode.Tile, new PointF(0, 0), (0f, Color.Red), (1f, Color.Blue)))
            {
                brush.Transform = new Matrix(20, 0, 0, 20, 50, 50);
                g.FillRectangle(brush, 0, 0, 100, 100);
            }

            var firstRing = repeated.GetPixel(69, 50); // 0.95 radii from the centre: nearly blue
            var secondRing = repeated.GetPixel(71, 50); // 1.05: the colours begin again, nearly red
            Assert.IsTrue(firstRing.B > 200, "just inside the radius was " + firstRing);
            Assert.IsTrue(secondRing.R > 200, "just outside the radius was " + secondRing);
        }

        // ---- patterns -------------------------------------------------------------------------------------------------------------

        private static Bitmap TwoColours()
        {
            var bitmap = new Bitmap(10, 10);
            for (var y = 0; y < 10; y++)
            {
                for (var x = 0; x < 10; x++)
                {
                    bitmap.SetPixel(x, y, x < 5 ? Color.FromArgb(255, 255, 0, 0) : Color.FromArgb(255, 0, 0, 255));
                }
            }

            return bitmap;
        }

        [TestMethod]
        public void TwoTexturesOfTheSameImage_WithDifferentTransforms_AreTwoPatterns()
        {
            using var image = TwoColours();
            var svg = Save(g =>
            {
                using var small = new TextureBrush(image, WrapMode.Tile);
                using var large = new TextureBrush(image, WrapMode.Tile) { Transform = new Matrix(3, 0, 0, 3, 0, 0) };
                g.FillRectangle(small, 0, 0, 100, 50);
                g.FillRectangle(large, 0, 50, 100, 50);
            });

            var patterns = XDocument.Parse(svg).Descendants().Where(e => e.Name.LocalName == "pattern").ToList();
            Assert.AreEqual(2, patterns.Count);
            Assert.AreNotEqual((string?)patterns[0].Attribute("patternTransform"), (string?)patterns[1].Attribute("patternTransform"));
        }

        [TestMethod]
        public void APatternWithOneImage_IsReadAsATexture()
        {
            using var image = TwoColours();
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Png);
            var href = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
            var svg = Svg + "<defs><pattern id=\"p\" width=\"10\" height=\"10\" patternUnits=\"userSpaceOnUse\" patternTransform=\"matrix(2 0 0 2 0 0)\"><image x=\"0\" y=\"0\" width=\"10\" height=\"10\" xlink:href=\"" + href + "\"/></pattern></defs>"
                + "<path d=\"M0 0L100 0L100 100L0 100Z\" fill=\"url(#p)\"/></svg>";
            using var bitmap = Draw(svg);

            // the image is twice the size: 10 pixels of red, then 10 of blue, then red again
            Assert.IsTrue(bitmap.GetPixel(5, 50).R > 200 && bitmap.GetPixel(5, 50).B < 50);
            Assert.IsTrue(bitmap.GetPixel(15, 50).B > 200 && bitmap.GetPixel(15, 50).R < 50);
            Assert.IsTrue(bitmap.GetPixel(25, 50).R > 200 && bitmap.GetPixel(25, 50).B < 50);
        }

        [TestMethod]
        public void ATextureThatIsWritten_IsReadAndDrawnAgain()
        {
            using var image = TwoColours();
            var svg = Save(g =>
            {
                using var texture = new TextureBrush(image, WrapMode.Tile) { Transform = new Matrix(2, 0, 0, 2, 0, 0) };
                g.FillRectangle(texture, 0, 0, 100, 100);
            });
            using var bitmap = Draw(svg);

            Assert.IsTrue(bitmap.GetPixel(5, 50).R > 200 && bitmap.GetPixel(5, 50).B < 50);
            Assert.IsTrue(bitmap.GetPixel(15, 50).B > 200 && bitmap.GetPixel(15, 50).R < 50);
        }

        // ---- DrawImage under a transform ------------------------------------------------------------------------------------------

        [TestMethod]
        public void AnImageDrawnUnderATransform_IsTransformed()
        {
            using var red = new Bitmap(4, 4);
            using (var g = Graphics.FromImage(red)) g.Clear(Color.Red);

            using var moved = new Bitmap(100, 100);
            using (var g = Graphics.FromImage(moved))
            {
                g.TranslateTransform(50, 50);
                g.DrawImage(red, new RectangleF(0, 0, 20, 20));
            }

            Assert.AreEqual(255, moved.GetPixel(60, 60).R);
            Assert.AreEqual(0, moved.GetPixel(10, 10).A);

            using var scaled = new Bitmap(100, 100);
            using (var g = Graphics.FromImage(scaled))
            {
                g.ScaleTransform(2, 2);
                g.DrawImage(red, new RectangleF(10, 10, 20, 20));
            }

            Assert.AreEqual(255, scaled.GetPixel(40, 40).R, "20 .. 60");
            Assert.AreEqual(0, scaled.GetPixel(70, 70).A);

            using var turned = new Bitmap(100, 100);
            using (var g = Graphics.FromImage(turned))
            {
                g.TranslateTransform(50, 10);
                g.RotateTransform(90);
                g.DrawImage(red, new RectangleF(0, 0, 40, 20)); // turned a quarter: it is 20 wide and 40 high, to the left of x = 50
            }

            Assert.AreEqual(255, turned.GetPixel(40, 30).R);
            Assert.AreEqual(0, turned.GetPixel(60, 30).A, "right of the turned image");
        }
    }
}
