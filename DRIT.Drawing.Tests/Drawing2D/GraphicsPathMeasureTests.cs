using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Tests.Drawing2D;

[TestClass]
public class GraphicsPathMeasureTests
{
    private static GraphicsPath Star(FillMode mode, float radius = 50f)
    {
        var path = new GraphicsPath(mode);
        var pts = new PointF[5];
        for (int i = 0; i < 5; i++)
        {
            double a = -Math.PI / 2 + i * 4 * Math.PI / 5;
            pts[i] = new PointF(100f + radius * (float)Math.Cos(a), 100f + radius * (float)Math.Sin(a));
        }
        path.AddPolygon(pts);
        return path;
    }

    private static double Sampled(GraphicsPath path, float x0, float y0, float x1, float y1, int n)
    {
        int hits = 0;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                if (path.FillContains(new PointF(x0 + (i + 0.5f) * (x1 - x0) / n, y0 + (j + 0.5f) * (y1 - y0) / n), 0f)) hits++;
        return hits * (x1 - x0) * (y1 - y0) / ((double)n * n);
    }

    [TestMethod]
    public void Area_OfARectangleAndACircle()
    {
        using var rect = new GraphicsPath();
        rect.AddRectangle(new RectangleF(10, 20, 30, 15));
        Assert.AreEqual(450f, rect.GetArea(), 0.001f);
        Assert.AreEqual(90f, rect.GetLength(), 0.001f);

        using var circle = new GraphicsPath();
        circle.AddEllipse(new RectangleF(0, 0, 200, 200));
        // four Bezier arcs are within 0.03 percent of a circle in radius
        Assert.AreEqual(Math.PI * 100 * 100, circle.GetArea(), Math.PI * 100 * 100 * 0.0006);
        Assert.AreEqual(2 * Math.PI * 100, circle.GetLength(), 2 * Math.PI * 100 * 0.0003);
    }

    [TestMethod]
    public void Area_FollowsTheFillMode_AndAgreesWithTheHitTest()
    {
        using var alternate = Star(FillMode.Alternate);
        using var winding = Star(FillMode.Winding);
        float a = alternate.GetArea(), w = winding.GetArea();
        Assert.IsTrue(w > a * 1.3f, $"the middle pentagon is a hole only with the alternate rule: {a} and {w}");
        Assert.AreEqual(Sampled(alternate, 40, 40, 160, 160, 300), a, a * 0.01);
        Assert.AreEqual(Sampled(winding, 40, 40, 160, 160, 300), w, w * 0.01);
    }

    [TestMethod]
    public void Area_OfAFigureInsideAFigure_IsAHoleOnlyWhenTheRuleSaysSo()
    {
        foreach (var (mode, expected) in new[] { (FillMode.Alternate, 10000f - 2500f), (FillMode.Winding, 10000f) })
        {
            using var path = new GraphicsPath(mode);
            path.AddRectangle(new RectangleF(0, 0, 100, 100));
            path.AddRectangle(new RectangleF(25, 25, 50, 50)); // same direction as the first
            Assert.AreEqual(expected, path.GetArea(), 0.01f, mode.ToString());
        }
    }

    [TestMethod]
    public void Area_OfAnOpenFigureIsTheAreaOfItsClosing_AndAnEmptyPathIsZero()
    {
        using var open = new GraphicsPath();
        open.AddLines(new[] { new PointF(0, 0), new PointF(10, 0), new PointF(10, 10) });
        Assert.AreEqual(50f, open.GetArea(), 0.001f);
        Assert.AreEqual(20f, open.GetLength(), 0.001f, "the closing line is not part of the outline of an open figure");

        using var empty = new GraphicsPath();
        Assert.AreEqual(0f, empty.GetArea());
        Assert.AreEqual(0f, empty.GetLength());
        Assert.IsFalse(empty.GetPointAtFractionLength(0.5f, out _, out _));
    }

    [TestMethod]
    public void Length_OfABezier_MatchesAFineSampling()
    {
        PointF p0 = new(0, 0), p1 = new(30, 80), p2 = new(70, -40), p3 = new(100, 20);
        using var path = new GraphicsPath();
        path.AddBezier(p0, p1, p2, p3);

        double length = 0;
        PointF prev = p0;
        for (int i = 1; i <= 200000; i++)
        {
            double t = i / 200000.0, u = 1 - t;
            var q = new PointF((float)(u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X),
                               (float)(u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y));
            length += Math.Sqrt((q.X - prev.X) * (q.X - prev.X) + (q.Y - prev.Y) * (q.Y - prev.Y));
            prev = q;
        }
        Assert.AreEqual(length, path.GetLength(), length * 0.0005);
    }

    [TestMethod]
    public void PointAtFraction_WalksTheFiguresOneAfterTheOther()
    {
        using var path = new GraphicsPath();
        path.AddLine(0, 0, 10, 0);          // length 10
        path.StartFigure();
        path.AddLine(0, 10, 0, 40);         // length 30, upwards in y
        Assert.AreEqual(40f, path.GetLength(), 0.001f);

        Assert.IsTrue(path.GetPointAtFractionLength(0.125f, out var p, out var t));
        Assert.AreEqual(5f, p.X, 0.001f); Assert.AreEqual(0f, p.Y, 0.001f);
        Assert.AreEqual(1f, t.X, 0.001f); Assert.AreEqual(0f, t.Y, 0.001f);

        Assert.IsTrue(path.GetPointAtFractionLength(0.5f, out p, out t));
        Assert.AreEqual(0f, p.X, 0.001f); Assert.AreEqual(20f, p.Y, 0.001f);
        Assert.AreEqual(0f, t.X, 0.001f); Assert.AreEqual(1f, t.Y, 0.001f);

        path.GetPointAtFractionLength(1f, out p, out _);
        Assert.AreEqual(40f, p.Y, 0.001f);
        path.GetPointAtFractionLength(7f, out p, out _);
        Assert.AreEqual(40f, p.Y, 0.001f, "clamped");
        path.GetPointAtFractionLength(-1f, out p, out _);
        Assert.AreEqual(0f, p.X, 0.001f);
        Assert.IsTrue(path.GetPointAtLength(12f, out p, out _));
        Assert.AreEqual(12f, p.Y, 0.001f);
    }

    [TestMethod]
    public void PointAtFraction_OnACircle_IsOnTheCircleWithATangentNormalToTheRadius()
    {
        using var path = new GraphicsPath();
        path.AddEllipse(new RectangleF(0, 0, 100, 100));
        for (float f = 0.05f; f < 1f; f += 0.1f)
        {
            Assert.IsTrue(path.GetPointAtFractionLength(f, out var p, out var t));
            double radius = Math.Sqrt((p.X - 50) * (p.X - 50) + (p.Y - 50) * (p.Y - 50));
            Assert.AreEqual(50.0, radius, 0.05);
            Assert.AreEqual(0.0, ((p.X - 50) * t.X + (p.Y - 50) * t.Y) / 50.0, 0.02, "the tangent is at a right angle to the radius");
            Assert.AreEqual(1.0, Math.Sqrt(t.X * t.X + t.Y * t.Y), 1e-4);
        }
    }

    [TestMethod]
    public void TheMeasuredPathIsNotChanged()
    {
        using var path = new GraphicsPath();
        path.AddEllipse(new RectangleF(0, 0, 10, 10));
        int count = path.PointCount;
        path.GetLength(); path.GetArea(); path.GetPointAtFractionLength(0.3f, out _, out _);
        Assert.AreEqual(count, path.PointCount);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => path.GetPointAtFractionLength(float.NaN, out _, out _));
    }

    [TestMethod]
    public void AtACorner_TheTangentIsThatOfTheSegmentThatEndsThere()
    {
        // WPF gives the incoming direction at a vertex (probe scenario geometry-point-at-fraction-0-50); the start has only an outgoing one
        using var path = new GraphicsPath();
        path.AddLines(new[] { new PointF(0, 0), new PointF(10, 0), new PointF(10, 10) });
        Assert.IsTrue(path.GetPointAtLength(10f, out var p, out var t));
        Assert.AreEqual(10f, p.X, 1e-4); Assert.AreEqual(0f, p.Y, 1e-4);
        Assert.AreEqual(1f, t.X, 1e-4); Assert.AreEqual(0f, t.Y, 1e-4);
        Assert.IsTrue(path.GetPointAtLength(0f, out _, out t));
        Assert.AreEqual(1f, t.X, 1e-4);
        Assert.IsTrue(path.GetPointAtLength(10.5f, out _, out t));
        Assert.AreEqual(1f, t.Y, 1e-4);
    }
}
