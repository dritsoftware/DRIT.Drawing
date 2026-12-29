using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    [TestClass]
    public class GraphicsPathParseTests
    {
        [TestMethod]
        public void Parse_LinesAndClose_MakeAClosedFigure()
        {
            using var path = GraphicsPath.Parse("M 1,1 L 5,1 5,4 Z");

            CollectionAssert.AreEqual(new[] { new PointF(1f, 1f), new PointF(5f, 1f), new PointF(5f, 4f) }, path.PathPoints);
            Assert.AreNotEqual(0, path.PathTypes[2] & (byte)PathPointType.CloseSubpath);
            Assert.AreEqual(FillMode.Alternate, path.FillMode);
        }

        [TestMethod]
        public void Parse_RelativeAndAxisCommands_ResolveFromTheCurrentPoint()
        {
            using var path = GraphicsPath.Parse("m 2,3 h 4 v 5 l -4,0 z");

            CollectionAssert.AreEqual(new[] { new PointF(2f, 3f), new PointF(6f, 3f), new PointF(6f, 8f), new PointF(2f, 8f) }, path.PathPoints);
        }

        [TestMethod]
        public void Parse_FillRulePrefix_SetsTheFillMode()
        {
            using var winding = GraphicsPath.Parse("F1 M 0,0 L 4,0 4,4 Z");
            using var alternate = GraphicsPath.Parse("F0 M 0,0 L 4,0 4,4 Z");
            Assert.AreEqual(FillMode.Winding, winding.FillMode);
            Assert.AreEqual(FillMode.Alternate, alternate.FillMode);
        }

        [TestMethod]
        public void Parse_StarWithWindingRule_HasNoHole()
        {
            const string star = "M 8,1 L 12.5,14 1.5,6 14.5,6 3.5,14 Z";
            using var alternate = GraphicsPath.Parse("F0 " + star);
            using var winding = GraphicsPath.Parse("F1 " + star);

            Assert.IsFalse(alternate.FillContains(new PointF(8f, 7.5f), 0f));
            Assert.IsTrue(winding.FillContains(new PointF(8f, 7.5f), 0f));
        }

        [TestMethod]
        public void Parse_MoveWithMoreCoordinates_DrawsLines()
        {
            using var path = GraphicsPath.Parse("M 0,0 4,0 4,4");
            Assert.AreEqual(3, path.PathPoints.Length);
            Assert.AreEqual((byte)PathPointType.Line, path.PathTypes[1]);
        }

        [TestMethod]
        public void Parse_SeveralFigures_StartEachAtItsMove()
        {
            using var path = GraphicsPath.Parse("M 0,0 L 2,0 Z M 10,10 L 12,10 Z L 10,14");
            int starts = 0;
            foreach (byte t in path.PathTypes) if ((t & 0x07) == 0) starts++;
            Assert.AreEqual(3, starts, "the line after the second close starts a figure at its start point");
            Assert.AreEqual(new PointF(10f, 10f), path.PathPoints[path.PathPoints.Length - 2]);
        }

        [TestMethod]
        public void Parse_Curves_MatchTheBuilderCalls()
        {
            using var parsed = GraphicsPath.Parse("M 0,0 C 1,2 3,4 5,6 S 9,9 10,10 Q 12,14 14,10 T 18,10");
            using var built = new GraphicsPath();
            built.AddBezier(new PointF(0f, 0f), new PointF(1f, 2f), new PointF(3f, 4f), new PointF(5f, 6f));
            built.AddBezier(new PointF(5f, 6f), new PointF(7f, 8f), new PointF(9f, 9f), new PointF(10f, 10f));
            built.AddQuadraticBezier(new PointF(10f, 10f), new PointF(12f, 14f), new PointF(14f, 10f));
            built.AddQuadraticBezier(new PointF(14f, 10f), new PointF(16f, 6f), new PointF(18f, 10f));

            CollectionAssert.AreEqual(built.PathPoints, parsed.PathPoints);
            CollectionAssert.AreEqual(built.PathTypes, parsed.PathTypes);
        }

        [TestMethod]
        public void Parse_SmoothCurveWithoutAPredecessor_UsesTheCurrentPointAsControl()
        {
            using var path = GraphicsPath.Parse("M 0,0 S 4,4 8,0");
            Assert.AreEqual(new PointF(0f, 0f), path.PathPoints[1]);
        }

        [TestMethod]
        public void Parse_Arc_MatchesTheEndpointArcCall()
        {
            using var parsed = GraphicsPath.Parse("M 0,0 A 5,5 0 0 1 10,0");
            using var built = new GraphicsPath();
            built.AddArc(new PointF(0f, 0f), new PointF(10f, 0f), new SizeF(5f, 5f), 0f, false, true);
            CollectionAssert.AreEqual(built.PathPoints, parsed.PathPoints);
        }

        [TestMethod]
        public void Parse_NumbersMayRunTogether()
        {
            using var path = GraphicsPath.Parse("M1-2L.5.25 1e1,-1.5E+0A1 1 0 1010 5");
            Assert.AreEqual(new PointF(1f, -2f), path.PathPoints[0]);
            Assert.AreEqual(new PointF(0.5f, 0.25f), path.PathPoints[1]);
            Assert.AreEqual(new PointF(10f, -1.5f), path.PathPoints[2]);
            Assert.AreEqual(new PointF(10f, 5f), path.PathPoints[path.PathPoints.Length - 1], "flags 1 and 0 follow each other, then the end point 10 5");
        }

        [TestMethod]
        public void Parse_EmptyData_IsAnEmptyPath()
        {
            using var path = GraphicsPath.Parse("  ");
            Assert.AreEqual(0, path.PathPoints.Length);
        }

        [TestMethod]
        public void Parse_InvalidData_ThrowsFormatException()
        {
            foreach (string bad in new[] { "L 1,1", "M 1", "M 1,1 X 2,2", "M 1,1 L 2", "M 1,1 Z 3", "F2 M 0,0", "M 0,0 A 1 1 0 2 0 5 5", "M 0,0 L a,b" })
                Assert.ThrowsException<FormatException>(() => GraphicsPath.Parse(bad), bad);
            Assert.ThrowsException<ArgumentNullException>(() => GraphicsPath.Parse(null!));
        }
    }
}
