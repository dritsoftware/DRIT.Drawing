using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>The pattern brush of a metafile without smoothing gives every pixel the texel under it.</summary>
    [TestClass]
    public class TextureSamplingTests
    {
        [TestMethod]
        public void CheckerTile_IsACheckerOnThePage()
        {
            using var tile = new Bitmap(8, 8);
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    tile.SetPixel(x, y, (x + y) % 2 == 0 ? Color.Black : Color.White);

            using var page = new Bitmap(40, 24);
            using (var g = Graphics.FromImage(page))
            using (var brush = new TextureBrush(tile, WrapMode.Tile) { ExactTexels = true })
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.None;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.FillRectangle(brush, 0, 0, 40, 24);
            }

            for (int y = 0; y < 24; y++)
                for (int x = 0; x < 40; x++)
                    Assert.AreEqual((x + y) % 2 == 0 ? 0 : 255, page.GetPixel(x, y).R, $"pixel ({x},{y})");
        }
    }
}
