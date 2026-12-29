using System;
using System.Linq;
using System.Threading.Tasks;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using Pen = DRIT.Drawing.Pens.Pen;

namespace DRIT.Drawing.Tests.Brushes;

[TestClass]
public class ReadOnlyPaintTests
{
    [TestMethod]
    public void TheBrushesOfTheStaticClasses_CannotBeModifiedOrDisposed()
    {
        SolidBrush red = DRIT.Drawing.Brushes.Brushes.Red;
        Assert.IsTrue(red.IsReadOnly);
        Assert.ThrowsException<ArgumentException>(() => red.Color = Color.Blue);
        red.Dispose();
        Assert.AreEqual(Color.Red.ToArgb(), DRIT.Drawing.Brushes.Brushes.Red.Color.ToArgb(), "disposing a shared brush must not break it for everybody else");
        Assert.AreSame(red, DRIT.Drawing.Brushes.Brushes.Red);
        Assert.IsTrue(SystemBrushes.Control.IsReadOnlyBrush());
    }

    [TestMethod]
    public void TheClonesOfAReadOnlyPaintCanBeModified()
    {
        var brush = (SolidBrush)DRIT.Drawing.Brushes.Brushes.Red.Clone();
        Assert.IsFalse(brush.IsReadOnly);
        brush.Color = Color.Lime;
        Assert.AreEqual(Color.Lime.ToArgb(), brush.Color.ToArgb());

        Pen pen = DRIT.Drawing.Pens.Pens.Red.Clone();
        Assert.IsFalse(pen.IsReadOnly);
        pen.Width = 4f;
        Assert.AreEqual(4f, pen.Width);
    }

    [TestMethod]
    public void ThePensOfTheStaticClasses_RefuseEveryChange()
    {
        Pen pen = DRIT.Drawing.Pens.Pens.Blue;
        Assert.IsTrue(pen.IsReadOnly);
        Assert.ThrowsException<ArgumentException>(() => pen.Width = 3f);
        Assert.ThrowsException<ArgumentException>(() => pen.Color = Color.Red);
        Assert.ThrowsException<ArgumentException>(() => pen.DashStyle = DashStyle.Dash);
        Assert.ThrowsException<ArgumentException>(() => pen.Alignment = PenAlignment.Inset);
        Assert.ThrowsException<ArgumentException>(() => pen.Brush = new SolidBrush(Color.Red));
        Assert.ThrowsException<ArgumentException>(() => pen.RotateTransform(10f));
        Assert.ThrowsException<ArgumentException>(() => pen.ScaleTransform(2f, 2f));
        Assert.ThrowsException<ArgumentException>(() => pen.SetLineCap(LineCap.Round, LineCap.Round, DashCap.Round));
        pen.Transform.Translate(5f, 5f); // the matrix that is handed out is a copy
        Assert.IsTrue(pen.Transform.IsIdentity);
        pen.Brush.Dispose();             // so is the brush
        Assert.AreEqual(Color.Blue.ToArgb(), pen.Color.ToArgb());
        pen.Dispose();
        Assert.AreEqual(1f, pen.Width);
        Assert.IsTrue(SystemPens.ControlText.IsReadOnly);
    }

    [TestMethod]
    public void AsReadOnly_CopiesOnce_AndLeavesTheOriginalAlone()
    {
        using var pen = new Pen(Color.Red, 2f) { DashStyle = DashStyle.Dash };
        Pen shared = pen.AsReadOnly();
        Assert.IsTrue(shared.IsReadOnly);
        Assert.AreNotSame(pen, shared);
        Assert.AreSame(shared, shared.AsReadOnly());
        Assert.AreEqual(DashStyle.Dash, shared.DashStyle);
        pen.Width = 7f;
        Assert.AreEqual(2f, shared.Width, "a change of the original does not reach the read-only copy");

        using var brush = new SolidBrush(Color.Lime);
        SolidBrush frozen = brush.AsReadOnly();
        Assert.IsTrue(frozen.IsReadOnly);
        brush.Color = Color.Blue;
        Assert.AreEqual(Color.Lime.ToArgb(), frozen.Color.ToArgb());
    }

    [TestMethod]
    public void SharedReadOnlyPaints_CanBeUsedFromManyThreadsAtOnce()
    {
        Pen shared = new Pen(Color.Blue, 3f).AsReadOnly();
        SolidBrush sharedBrush = new SolidBrush(Color.Red).AsReadOnly();
        var results = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            using var bitmap = new Bitmap(40, 40);
            using var g = Graphics.FromImage(bitmap);
            for (int round = 0; round < 50; round++)
            {
                g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Red, 0, 0, 20, 40);
                g.FillRectangle(sharedBrush, 20, 0, 20, 40);
                g.DrawLine(shared, 0, 20, 40, 20);
                g.DrawLine(DRIT.Drawing.Pens.Pens.Blue, 0, 5, 40, 5);
            }
            return (bitmap.GetPixel(5, 30).ToArgb(), bitmap.GetPixel(30, 30).ToArgb(), bitmap.GetPixel(10, 20).B);
        })).ToArray();
        Task.WaitAll(results);
        foreach (var r in results)
        {
            Assert.AreEqual(Color.Red.ToArgb(), r.Result.Item1);
            Assert.AreEqual(Color.Red.ToArgb(), r.Result.Item2);
            Assert.IsTrue(r.Result.Item3 > 200);
        }
    }

    [TestMethod]
    public void TheStaticPaletteIsOneInstanceEvenWhenManyThreadsAskFirst()
    {
        var all = Enumerable.Range(0, 16).Select(_ => Task.Run(() => DRIT.Drawing.Brushes.Brushes.Gold)).ToArray();
        Task.WaitAll(all);
        Assert.IsTrue(all.All(t => ReferenceEquals(t.Result, all[0].Result)));
    }
}

internal static class BrushExtensions
{
    public static bool IsReadOnlyBrush(this Brush brush) => brush is SolidBrush s && s.IsReadOnly;
}

[TestClass]
public class SharedObjectsAcrossThreadsTests
{
    [TestMethod]
    public void AFontAndAFontFamily_CanBeUsedByManyThreadsEachDrawingOnItsOwnBitmap()
    {
        var family = new DRIT.Drawing.Text.FontFamily("Arial");
        var font = new DRIT.Drawing.Text.Font(family, 14f);
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            using var bitmap = new Bitmap(200, 60);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            float width = 0;
            for (int round = 0; round < 30; round++)
            {
                g.DrawString("Shared font " + round, font, DRIT.Drawing.Brushes.Brushes.Black, 2, 2);
                width = g.MeasureString("Shared font", font).Width;
                g.MeasureText("Shared font", font);
            }
            return width;
        })).ToArray();
        Task.WaitAll(tasks);
        Assert.IsTrue(tasks.All(t => t.Result == tasks[0].Result), "every thread measures the same");
    }
}
