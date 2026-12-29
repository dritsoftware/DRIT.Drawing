using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.ImageTools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.ImageTools
{
    [TestClass]
    public class AutoOrientTests
    {
        private const int W = 5, H = 3;

        // Every pixel has its own colour, so any wrong mapping shows.
        private static Bitmap Stored(int orientation)
        {
            var b = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    b.SetPixel(x, y, Color.FromArgb(255, 20 + 40 * x, 20 + 60 * y, 200));
            if (orientation != 0)
                b.SetPropertyItem(Item(orientation));
            return b;
        }

        private static PropertyItem Item(int orientation)
            => new PropertyItem { Id = 0x0112, Type = 3, Len = 2, Value = new[] { (byte)orientation, (byte)0 } };

        // The Exif definition: where the first row and the first column of the stored image are when it is shown upright. The mapping is
        // from a position (u, v) of the upright image to the stored pixel (c, r).
        private static (int c, int r) StoredFor(int orientation, int u, int v)
        {
            switch (orientation)
            {
                case 1: return (u, v);
                case 2: return (W - 1 - u, v);
                case 3: return (W - 1 - u, H - 1 - v);
                case 4: return (u, H - 1 - v);
                case 5: return (v, u);
                case 6: return (v, H - 1 - u);
                case 7: return (W - 1 - v, H - 1 - u);
                case 8: return (W - 1 - v, u);
                default: throw new ArgumentOutOfRangeException(nameof(orientation));
            }
        }

        [TestMethod]
        public void AutoOrient_EveryOrientation_ShowsTheStoredPixelsWhereTheExifDefinitionPutsThem()
        {
            for (int o = 1; o <= 8; o++)
            {
                using var stored = Stored(o);
                using var upright = ImageOps.AutoOrient(stored);
                bool turned = o >= 5;
                Assert.AreEqual(turned ? H : W, upright.Width, "width for " + o);
                Assert.AreEqual(turned ? W : H, upright.Height, "height for " + o);
                for (int v = 0; v < upright.Height; v++)
                    for (int u = 0; u < upright.Width; u++)
                    {
                        var (c, r) = StoredFor(o, u, v);
                        Assert.AreEqual(stored.GetPixel(c, r).ToArgb(), upright.GetPixel(u, v).ToArgb(), $"orientation {o} at {u},{v}");
                    }
            }
        }

        [TestMethod]
        public void AutoOrient_ResetsTheOrientationAndLeavesTheSourceAlone()
        {
            using var stored = Stored(6);
            using var upright = ImageOps.AutoOrient(stored);
            Assert.AreEqual(1, upright.GetPropertyItem(0x0112)!.Value[0]);
            Assert.AreEqual(6, stored.GetPropertyItem(0x0112)!.Value[0]);
            Assert.AreEqual(W, stored.Width);
        }

        [TestMethod]
        public void AutoOrient_WithoutAnOrientation_IsACopy()
        {
            foreach (int o in new[] { 0, 1 })
            {
                using var stored = Stored(o);
                using var copy = ImageOps.AutoOrient(stored);
                Assert.AreNotSame(stored, copy);
                Assert.AreEqual(W, copy.Width);
                Assert.AreEqual(stored.GetPixel(4, 2).ToArgb(), copy.GetPixel(4, 2).ToArgb());
            }
        }

        [TestMethod]
        public void AutoOrient_AnInvalidOrientationValue_IsIgnored()
        {
            using var stored = Stored(9);
            using var copy = ImageOps.AutoOrient(stored);
            Assert.AreEqual(W, copy.Width);
            Assert.AreEqual(stored.GetPixel(1, 1).ToArgb(), copy.GetPixel(1, 1).ToArgb());
        }

        [TestMethod]
        public void AutoOrient_AQuarterTurn_SwapsTheResolutionAndKeepsOtherItems()
        {
            using var stored = Stored(8);
            stored.SetResolution(300, 150);
            stored.SetPropertyItem(new PropertyItem { Id = 0x010F, Type = 2, Len = 5, Value = new byte[] { (byte)'A', (byte)'c', (byte)'m', (byte)'e', 0 } });
            using var upright = ImageOps.AutoOrient(stored);
            Assert.AreEqual(150f, upright.HorizontalResolution);
            Assert.AreEqual(300f, upright.VerticalResolution);
            Assert.IsNotNull(upright.GetPropertyItem(0x010F));
        }

        [TestMethod]
        public void AutoOrient_ASavedJpeg_IsNotTurnedAgainWhenItIsLoaded()
        {
            using var stored = Stored(6);
            using var upright = ImageOps.AutoOrient(stored);
            using var ms = new MemoryStream();
            upright.Save(ms, ImageFormat.Jpeg);
            ms.Position = 0;
            using var loaded = new Bitmap(ms);
            Assert.AreEqual(H, loaded.Width);
            Assert.AreEqual(W, loaded.Height);
            var item = loaded.GetPropertyItem(0x0112);
            Assert.IsTrue(item == null || item.Value[0] == 1);
        }

        [TestMethod]
        public void AutoOrient_ANullSource_Throws()
            => Assert.ThrowsException<ArgumentNullException>(() => ImageOps.AutoOrient(null!));
    }
}
