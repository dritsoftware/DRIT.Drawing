using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    [TestClass]
    public class LinearGradientRelativeTests
    {
        private static Bitmap Fill(LinearGradientBrush brush, int size)
        {
            var bitmap = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bitmap))
                g.FillRectangle(brush, 0f, 0f, size, size);
            return bitmap;
        }

        [TestMethod]
        public void CreateRelative_ResolvesTheUnitPointsAgainstTheBox()
        {
            using var brush = LinearGradientBrush.CreateRelative(new PointF(0f, 0.5f), new PointF(1f, 0.5f), Color.Red, Color.Blue, new RectangleF(10f, 20f, 40f, 8f));

            Assert.AreEqual(WrapMode.Clamp, brush.WrapMode);
            Assert.AreEqual(new RectangleF(10f, 24f, 40f, 0f), brush.Rectangle);
        }

        [TestMethod]
        public void CreateRelative_ColorsRunFromTheStartToTheEndOfTheBox()
        {
            using var brush = LinearGradientBrush.CreateRelative(new PointF(0f, 0.5f), new PointF(1f, 0.5f), Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 0, 0, 255), new RectangleF(0f, 0f, 16f, 16f));
            using var bitmap = Fill(brush, 16);

            Assert.IsTrue(bitmap.GetPixel(0, 8).R > 240);
            Assert.IsTrue(bitmap.GetPixel(15, 8).B > 230);
            Assert.AreEqual(bitmap.GetPixel(3, 0), bitmap.GetPixel(3, 15), "the color depends on x only");
        }

        [TestMethod]
        public void CreateRelative_PadsOutsideThePoints()
        {
            using var brush = LinearGradientBrush.CreateRelative(new PointF(0.25f, 0.5f), new PointF(0.75f, 0.5f), Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 0, 0, 255), new RectangleF(0f, 0f, 16f, 16f));
            using var bitmap = Fill(brush, 16);

            Assert.AreEqual(bitmap.GetPixel(0, 4), bitmap.GetPixel(3, 4), "left of the start point is the start color");
            Assert.AreEqual(bitmap.GetPixel(12, 4), bitmap.GetPixel(15, 4), "right of the end point is the end color");
            Assert.AreNotEqual(bitmap.GetPixel(5, 4), bitmap.GetPixel(10, 4));
        }

        [TestMethod]
        public void CreateRelative_WithStops_KeepsThePositions()
        {
            var blend = new ColorBlend(3)
            {
                Colors = new[] { Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 0, 255, 0), Color.FromArgb(255, 0, 0, 255) },
                Positions = new[] { 0f, 0.5f, 1f }
            };
            using var brush = LinearGradientBrush.CreateRelative(new PointF(0f, 0f), new PointF(1f, 0f), blend, new RectangleF(0f, 0f, 16f, 16f));
            using var bitmap = Fill(brush, 16);

            Assert.IsTrue(bitmap.GetPixel(8, 8).G > 220, "green in the middle");
            Assert.AreEqual(3, brush.InterpolationColors.Colors.Length);
        }

        [TestMethod]
        public void CreateRelative_RejectsAnEmptyBoxEqualPointsAndNoStops()
        {
            Assert.ThrowsException<ArgumentException>(() => LinearGradientBrush.CreateRelative(new PointF(0f, 0f), new PointF(1f, 0f), Color.Red, Color.Blue, new RectangleF(0f, 0f, 0f, 5f)));
            Assert.ThrowsException<ArgumentException>(() => LinearGradientBrush.CreateRelative(new PointF(0.5f, 0.5f), new PointF(0.5f, 0.5f), Color.Red, Color.Blue, new RectangleF(0f, 0f, 5f, 5f)));
            Assert.ThrowsException<ArgumentNullException>(() => LinearGradientBrush.CreateRelative(new PointF(0f, 0f), new PointF(1f, 0f), (ColorBlend)null!, new RectangleF(0f, 0f, 5f, 5f)));
        }
    }
}
