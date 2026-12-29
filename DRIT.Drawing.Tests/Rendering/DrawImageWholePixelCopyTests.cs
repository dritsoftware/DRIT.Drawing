using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Rendering;

namespace DRIT.Drawing.Tests.Rendering
{
    /// <summary>A picture drawn at its own size on whole pixels is blended pixel by pixel as it is: the same pixels as the general sampling loop gives.</summary>
    [TestClass]
    public class DrawImageWholePixelCopyTests
    {
        private static Bitmap RandomPicture(int width, int height, PixelFormat format, int seed)
        {
            var random = new Random(seed);
            var picture = new Bitmap(width, height, format);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int kind = random.Next(4);
                    int alpha = kind == 0 ? 0 : kind == 1 ? 255 : random.Next(1, 255);
                    picture.SetPixel(x, y, Color.FromArgb(alpha, random.Next(256), random.Next(256), random.Next(256)));
                }
            return picture;
        }

        // the general loop of the renderer: one sample and one blend for every pixel of the destination
        private static Bitmap Expected(Bitmap backdrop, Bitmap picture, int left, int top, InterpolationMode mode, Rectangle clip)
        {
            var result = new Bitmap(backdrop.Width, backdrop.Height);
            for (int y = 0; y < backdrop.Height; y++)
                for (int x = 0; x < backdrop.Width; x++)
                    result.SetPixel(x, y, backdrop.GetPixel(x, y));
            for (int y = Math.Max(top, clip.Top); y < Math.Min(top + picture.Height, clip.Bottom); y++)
                for (int x = Math.Max(left, clip.Left); x < Math.Min(left + picture.Width, clip.Right); x++)
                {
                    Color sample = ImageInterpolator.Sample(picture, x - left, y - top, mode);
                    PixelCompositor.BlendPixel(result, x, y, sample, CompositingMode.SourceOver);
                }
            return result;
        }

        [TestMethod]
        [DataRow(InterpolationMode.NearestNeighbor, PixelFormat.Format32bppArgb, 6, 4)]
        [DataRow(InterpolationMode.Bilinear, PixelFormat.Format32bppArgb, 6, 4)]
        [DataRow(InterpolationMode.Default, PixelFormat.Format32bppArgb, -5, -3)]
        [DataRow(InterpolationMode.Low, PixelFormat.Format32bppArgb, 40, 30)]
        [DataRow(InterpolationMode.Bilinear, PixelFormat.Format32bppRgb, 6, 4)]
        [DataRow(InterpolationMode.HighQualityBilinear, PixelFormat.Format32bppArgb, 6, 4)]
        [DataRow(InterpolationMode.Bicubic, PixelFormat.Format32bppArgb, 6, 4)]
        [DataRow(InterpolationMode.HighQualityBicubic, PixelFormat.Format32bppArgb, 6, 4)]
        public void Picture_OnWholePixels_BlendsLikeTheGeneralLoop(InterpolationMode mode, PixelFormat format, int left, int top)
        {
            using var picture = RandomPicture(37, 23, format, 5);
            using var backdrop = RandomPicture(60, 40, PixelFormat.Format32bppArgb, 9);
            using var target = new Bitmap(60, 40);
            CopyPixels(backdrop, target);
            using (var g = Graphics.FromImage(target))
            {
                g.InterpolationMode = mode;
                g.DrawImage(picture, left, top);
            }

            // at the size of the source a high-quality draw is a copy: the plain filter of the same family is what the general loop uses
            InterpolationMode reference = mode == InterpolationMode.HighQualityBilinear ? InterpolationMode.Bilinear
                : mode == InterpolationMode.HighQualityBicubic ? InterpolationMode.Bicubic : mode;
            using var expected = Expected(backdrop, picture, left, top, reference, new Rectangle(0, 0, 60, 40));
            AssertEqual(expected, target);
        }

        [TestMethod]
        public void Picture_OnWholePixels_FollowsTheClip()
        {
            using var picture = RandomPicture(37, 23, PixelFormat.Format32bppArgb, 5);
            using var backdrop = RandomPicture(60, 40, PixelFormat.Format32bppArgb, 9);
            using var target = new Bitmap(60, 40);
            CopyPixels(backdrop, target);
            var clip = new Rectangle(12, 8, 20, 10);
            using (var g = Graphics.FromImage(target))
            {
                g.SetClip(clip);
                g.DrawImage(picture, 6, 4);
            }

            using var expected = Expected(backdrop, picture, 6, 4, InterpolationMode.Default, clip);
            AssertEqual(expected, target);
        }

        private static void CopyPixels(Bitmap from, Bitmap to)
        {
            for (int y = 0; y < from.Height; y++)
                for (int x = 0; x < from.Width; x++)
                    to.SetPixel(x, y, from.GetPixel(x, y));
        }

        private static void AssertEqual(Bitmap expected, Bitmap actual)
        {
            for (int y = 0; y < expected.Height; y++)
                for (int x = 0; x < expected.Width; x++)
                    Assert.AreEqual(expected.GetPixel(x, y), actual.GetPixel(x, y), $"pixel {x},{y}");
        }
    }
}
