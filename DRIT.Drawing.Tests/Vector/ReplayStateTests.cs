using System.Threading.Tasks;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Vector;

namespace DRIT.Drawing.Tests
{
    /// <summary>A scene can be replayed while it is being replayed (and on several threads): what a replay remembers between a save and its restore belongs to the replay.</summary>
    [TestClass]
    public class ReplayStateTests
    {
        private const int W = 60, H = 40;

        // clip to the left half, fill everything red, restore, fill a square at the right green: the green is only there if the restore restored the clip
        private static SvgImage Scene()
        {
            var svg = new SvgImage(W, H);
            using var g = svg.CreateGraphics();
            using var red = new SolidBrush(Color.Red);
            using var green = new SolidBrush(Color.Green);
            var state = g.Save();
            g.SetClip(new RectangleF(0, 0, 20, H));
            g.FillRectangle(red, 0, 0, W, H);
            g.Restore(state);
            g.FillRectangle(green, 40, 10, 10, 10);
            return svg;
        }

        private static void AssertRestored(Bitmap bitmap)
        {
            Assert.AreEqual(Color.Red.R, bitmap.GetPixel(10, 20).R, "the clipped fill");
            Assert.AreEqual(0, bitmap.GetPixel(30, 20).A, "outside the clip nothing was drawn");
            Assert.AreEqual(Color.Green.G, bitmap.GetPixel(45, 15).G, "after the restore the clip is gone");
        }

        [TestMethod]
        public void AReplayInsideAReplayOfTheSameScene_DoesNotDisturbIt()
        {
            using var svg = Scene();
            var commands = svg.Scene.Commands;
            using var outer = new Bitmap(W, H);
            using var inner = new Bitmap(W, H);
            using var outerG = Graphics.FromImage(outer);
            using var innerG = Graphics.FromImage(inner);

            var state = new ReplayState();
            for (int i = 0; i < commands.Count; i++)
            {
                commands[i].Replay(outerG, state);
                if (i == 1)
                {
                    VectorScenePlayer.Play(svg.Scene, innerG); // a whole replay between the save and its restore
                }
            }

            AssertRestored(outer);
            AssertRestored(inner);
        }

        [TestMethod]
        public void TheSameSceneOnSeveralThreads_IsDrawnAlike()
        {
            using var svg = Scene();
            Parallel.For(0, 32, _ =>
            {
                using var bitmap = new Bitmap(W, H);
                using var g = Graphics.FromImage(bitmap);
                VectorScenePlayer.Play(svg.Scene, g);
                AssertRestored(bitmap);
            });
        }
    }
}
