using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Graphics.DrawIcon, DrawIconUnstretched, DrawCachedBitmap, CachedBitmap and the small Icon members.
    /// Expected pixels were recorded from System.Drawing.Common 8.0 with an 8x8 icon whose top-left 4x4 block is blue and
    /// whose remaining pixels are red.
    /// </summary>
    [TestClass]
    public class IconDrawingTests
    {
        private static readonly int Red = Color.FromArgb(255, 255, 0, 0).ToArgb();
        private static readonly int Blue = Color.FromArgb(255, 0, 0, 255).ToArgb();
        private static readonly int White = Color.FromArgb(255, 255, 255, 255).ToArgb();

        private static Bitmap Square()
        {
            var bmp = new Bitmap(8, 8);
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    bmp.SetPixel(x, y, x < 4 && y < 4 ? Color.FromArgb(255, 0, 0, 255) : Color.FromArgb(255, 255, 0, 0));
            return bmp;
        }

        private static Icon CreateIcon()
        {
            using (var bmp = Square())
            using (var png = new MemoryStream())
            {
                bmp.Save(png, ImageFormat.Png);
                byte[] data = png.ToArray();
                var ico = new MemoryStream();
                void W(params int[] bytes) { foreach (var b in bytes) ico.WriteByte((byte)b); }
                W(0, 0, 1, 0, 1, 0);
                W(8, 8, 0, 0, 1, 0, 32, 0);
                W(data.Length & 0xFF, (data.Length >> 8) & 0xFF, 0, 0, 22, 0, 0, 0);
                ico.Write(data, 0, data.Length);
                ico.Position = 0;
                return new Icon(ico);
            }
        }

        private static Bitmap White40()
        {
            var bmp = new Bitmap(40, 40);
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.White);
            return bmp;
        }

        [TestMethod]
        public void DrawIcon_AtAPoint_DrawsItAtItsOwnSize()
        {
            using (var icon = CreateIcon())
            using (var target = White40())
            using (var g = Graphics.FromImage(target))
            {
                g.DrawIcon(icon, 3, 4);
                Assert.AreEqual(Blue, target.GetPixel(3, 4).ToArgb());
                Assert.AreEqual(Red, target.GetPixel(10, 11).ToArgb());
                Assert.AreEqual(White, target.GetPixel(11, 12).ToArgb());
                Assert.AreEqual(White, target.GetPixel(2, 3).ToArgb());
            }
        }

        [TestMethod]
        public void DrawIcon_FollowsTheWorldTransform()
        {
            using (var icon = CreateIcon())
            using (var target = White40())
            using (var g = Graphics.FromImage(target))
            {
                g.TranslateTransform(10, 10);
                g.DrawIcon(icon, new Rectangle(0, 0, 8, 8));
                Assert.AreEqual(Blue, target.GetPixel(10, 10).ToArgb());
                Assert.AreEqual(White, target.GetPixel(0, 0).ToArgb());
            }
        }

        [TestMethod]
        public void DrawIcon_IntoARectangle_StretchesIt()
        {
            using (var icon = CreateIcon())
            using (var target = White40())
            using (var g = Graphics.FromImage(target))
            {
                g.DrawIcon(icon, new Rectangle(10, 10, 16, 16));
                Assert.AreEqual(Blue, target.GetPixel(10, 10).ToArgb());
                Assert.AreEqual(White, target.GetPixel(9, 9).ToArgb());
                Assert.AreEqual(White, target.GetPixel(26, 26).ToArgb());
                Assert.AreEqual(Red, target.GetPixel(24, 24).ToArgb(), "the far corner is the red part of the icon");
            }
        }

        [TestMethod]
        public void DrawIconUnstretched_KeepsTheSize_AndStaysInsideTheRectangle()
        {
            using (var icon = CreateIcon())
            using (var target = White40())
            using (var g = Graphics.FromImage(target))
            {
                g.DrawIconUnstretched(icon, new Rectangle(5, 5, 20, 20));
                Assert.AreEqual(Blue, target.GetPixel(5, 5).ToArgb());
                Assert.AreEqual(Red, target.GetPixel(12, 12).ToArgb());
                Assert.AreEqual(White, target.GetPixel(13, 13).ToArgb());
                Assert.AreEqual(White, target.GetPixel(4, 4).ToArgb());

                g.Clear(Color.White);
                g.DrawIconUnstretched(icon, new Rectangle(5, 5, 4, 4));
                Assert.AreEqual(Blue, target.GetPixel(5, 5).ToArgb());
                Assert.AreEqual(Blue, target.GetPixel(8, 8).ToArgb());
                Assert.AreEqual(White, target.GetPixel(10, 10).ToArgb(), "the part of the icon outside the 4x4 rectangle is not drawn");
            }
        }

        [TestMethod]
        public void DrawCachedBitmap_DrawsItUnscaled_AndKeepsItsOwnCopy()
        {
            using (var source = Square())
            using (var target = White40())
            using (var g = Graphics.FromImage(target))
            using (var cached = new CachedBitmap(source, g))
            {
                source.SetPixel(0, 0, Color.White); // changing the bitmap afterwards does not change the cache
                g.DrawCachedBitmap(cached, 7, 9);
                Assert.AreEqual(Blue, target.GetPixel(7, 9).ToArgb());
                Assert.AreEqual(Red, target.GetPixel(14, 16).ToArgb());
                Assert.AreEqual(White, target.GetPixel(15, 17).ToArgb());
                Assert.AreEqual(White, target.GetPixel(6, 8).ToArgb());
            }
        }

        [TestMethod]
        public void NullArguments_AreRejected()
        {
            using (var source = Square())
            using (var target = White40())
            using (var g = Graphics.FromImage(target))
            {
                Assert.ThrowsException<ArgumentNullException>(() => new CachedBitmap(null!, g));
                Assert.ThrowsException<ArgumentNullException>(() => new CachedBitmap(source, null!));
                Assert.ThrowsException<ArgumentNullException>(() => g.DrawIcon(null!, 3, 4));
                Assert.ThrowsException<ArgumentNullException>(() => g.DrawIcon(null!, new Rectangle(0, 0, 4, 4)));
                Assert.ThrowsException<ArgumentNullException>(() => g.DrawIconUnstretched(null!, new Rectangle(0, 0, 4, 4)));
                Assert.ThrowsException<ArgumentNullException>(() => g.DrawCachedBitmap(null!, 3, 4));
            }
        }

        [TestMethod]
        public void Icon_CloneAndToString()
        {
            using (var icon = CreateIcon())
            {
                Assert.AreEqual("(Icon)", icon.ToString());
                var copy = icon.Clone();
                Assert.AreEqual(icon.Size, copy.Size);
                icon.Dispose();
                Assert.AreEqual(8, copy.Width, "the copy survives disposing the original");
                copy.Dispose();
            }
        }
    }
}
