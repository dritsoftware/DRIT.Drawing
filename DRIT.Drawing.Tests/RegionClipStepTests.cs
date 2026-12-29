using System.Collections.Generic;
using System.Linq;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>A region that is made of rectangles and paths by intersection and exclusion can be described as clip steps; any other region cannot.</summary>
    [TestClass]
    public class RegionClipStepTests
    {
        private static GraphicsPath Triangle(FillMode mode)
        {
            var path = new GraphicsPath(mode);
            path.AddPolygon(new[] { new PointF(0, 0), new PointF(10, 0), new PointF(0, 10) });
            return path;
        }

        [TestMethod]
        public void InfiniteRegion_HasNoSteps()
        {
            using var region = new Region();
            region.MakeInfinite();

            Assert.IsTrue(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(0, steps.Count);
        }

        [TestMethod]
        public void RectangleRegion_IsOneIntersectionOfAClosedRectanglePath()
        {
            using var region = new Region(new RectangleF(2, 3, 20, 10));

            Assert.IsTrue(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(1, steps.Count);
            Assert.AreEqual(RegionClipOperation.Intersect, steps[0].Operation);
            var bounds = steps[0].Shape.GetBounds();
            Assert.AreEqual(2f, bounds.X, 1e-4);
            Assert.AreEqual(3f, bounds.Y, 1e-4);
            Assert.AreEqual(20f, bounds.Width, 1e-4);
            Assert.AreEqual(10f, bounds.Height, 1e-4);
        }

        [TestMethod]
        public void PathRegion_KeepsItsFillMode()
        {
            using var path = Triangle(FillMode.Winding);
            using var region = new Region(path);

            Assert.IsTrue(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(FillMode.Winding, steps[0].Shape.FillMode);
        }

        [TestMethod]
        public void IntersectionsAndExclusions_AreSteps()
        {
            using var region = new Region(new RectangleF(0, 0, 100, 100));
            using var triangle = Triangle(FillMode.Alternate);
            region.Intersect(triangle);
            region.Exclude(new RectangleF(50, 50, 10, 10));

            Assert.IsTrue(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(3, steps.Count);
            Assert.AreEqual(2, steps.Count(s => s.Operation == RegionClipOperation.Intersect));
            Assert.AreEqual(1, steps.Count(s => s.Operation == RegionClipOperation.Exclude));
        }

        [TestMethod]
        public void ExcludedRectangleWithoutArea_ChangesNothing_AndIntersectedOneEmptiesTheClip()
        {
            using var excluded = new Region(new RectangleF(0, 0, 100, 100));
            excluded.Exclude(new RectangleF(5, 5, 0, 10));
            Assert.IsTrue(excluded.TryGetClipSteps(out IReadOnlyList<RegionClipStep> excludedSteps));
            Assert.AreEqual(1, excludedSteps.Count);

            using var intersected = new Region(new RectangleF(0, 0, 100, 100));
            intersected.Intersect(new RectangleF(5, 5, 0, 10));
            Assert.IsTrue(intersected.TryGetClipSteps(out IReadOnlyList<RegionClipStep> intersectedSteps));
            Assert.IsTrue(intersectedSteps.Any(s => s.Operation == RegionClipOperation.Intersect && s.Shape.PointCount == 0));
        }

        [TestMethod]
        public void EmptyRegion_IsAnIntersectionWithNothing()
        {
            using var region = new Region();
            region.MakeEmpty();

            Assert.IsTrue(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(1, steps.Count);
            Assert.AreEqual(0, steps[0].Shape.PointCount);
        }

        [TestMethod]
        public void UnionOfTwoShapes_IsNotAnArrayOfSteps()
        {
            using var region = new Region(new RectangleF(0, 0, 10, 10));
            region.Union(new RectangleF(20, 20, 10, 10));

            Assert.IsFalse(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(0, steps.Count);
        }

        [TestMethod]
        public void ExcludingAnIntersection_IsNotAnArrayOfSteps()
        {
            using var region = new Region(new RectangleF(0, 0, 100, 100));
            using var circle = new GraphicsPath();
            circle.AddEllipse(10, 10, 50, 50);
            using var hole = new Region(circle);
            hole.Intersect(new Region(new RectangleF(20, 20, 50, 50)));
            hole.Intersect(new Region(circle));
            region.Exclude(hole);

            Assert.IsFalse(region.TryGetClipSteps(out _));
        }

        [TestMethod]
        public void ExcludingTheIntersectionOfTwoRectangles_IsTheExclusionOfOneRectangle()
        {
            using var region = new Region(new RectangleF(0, 0, 100, 100));
            using var hole = new Region(new RectangleF(10, 10, 50, 50));
            hole.Intersect(new RectangleF(20, 20, 50, 50));
            region.Exclude(hole);

            Assert.IsTrue(region.TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps));
            Assert.AreEqual(2, steps.Count);
            Assert.AreEqual(RegionClipOperation.Exclude, steps[1].Operation);
            var bounds = steps[1].Shape.GetBounds();
            Assert.AreEqual(20f, bounds.X);
            Assert.AreEqual(40f, bounds.Width);
        }
    }
}
