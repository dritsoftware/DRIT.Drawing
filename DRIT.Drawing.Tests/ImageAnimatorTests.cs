using System;
using System.IO;
using System.Threading;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>ImageAnimator on a two-frame GIF that is built from bytes in the test.</summary>
    [TestClass]
    public class ImageAnimatorTests
    {
        /// <summary>A 1x1 GIF that shows red and then blue, each for 20 ms, repeating <paramref name="loops"/> times (0 = forever).</summary>
        private static byte[] TwoFrameGif(int loops)
        {
            var bytes = new MemoryStream();
            void B(params int[] values) { foreach (var v in values) bytes.WriteByte((byte)v); }
            B('G', 'I', 'F', '8', '9', 'a');
            B(1, 0, 1, 0, 0x80, 0, 0);                  // 1x1, global colour table with two entries
            B(255, 0, 0, 0, 0, 255);                    // red, blue
            B(0x21, 0xFF, 11);
            foreach (char c in "NETSCAPE2.0") B(c);
            B(3, 1, loops & 0xFF, loops >> 8, 0);       // loop count
            for (int frame = 0; frame < 2; frame++)
            {
                B(0x21, 0xF9, 4, 0, 2, 0, 0, 0);        // 20 ms, no transparency
                B(0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0);     // image descriptor
                B(2, 2, frame == 0 ? 0x44 : 0x4C, 0x01, 0);
            }
            B(0x3B);
            return bytes.ToArray();
        }

        private static Bitmap Load(int loops) => new Bitmap(new MemoryStream(TwoFrameGif(loops)));

        [TestMethod]
        public void CanAnimate_IsTrueOnlyForImagesWithSeveralTimeFrames()
        {
            Assert.IsFalse(ImageAnimator.CanAnimate(null));
            using (var plain = new Bitmap(2, 2)) Assert.IsFalse(ImageAnimator.CanAnimate(plain));
            using (var gif = Load(0)) Assert.IsTrue(ImageAnimator.CanAnimate(gif));
        }

        [TestMethod]
        public void Animate_RaisesTheHandler_AndUpdateFramesMovesTheImageToTheDueFrame()
        {
            using (var gif = Load(0))
            using (var changed = new ManualResetEventSlim())
            {
                Assert.AreEqual(Color.FromArgb(255, 255, 0, 0).ToArgb(), gif.GetPixel(0, 0).ToArgb(), "starts on the first frame");
                EventHandler handler = (s, e) => changed.Set();
                ImageAnimator.Animate(gif, handler);
                try
                {
                    Assert.IsTrue(changed.Wait(5000), "the frame changed handler is called");
                    Assert.AreEqual(Color.FromArgb(255, 255, 0, 0).ToArgb(), gif.GetPixel(0, 0).ToArgb(), "the image does not move before UpdateFrames");
                    ImageAnimator.UpdateFrames(gif);
                    int argb = gif.GetPixel(0, 0).ToArgb();
                    Assert.IsTrue(argb == Color.FromArgb(255, 0, 0, 255).ToArgb() || argb == Color.FromArgb(255, 255, 0, 0).ToArgb(),
                        "the image shows one of its frames after the update");
                }
                finally { ImageAnimator.StopAnimate(gif, handler); }
            }
        }

        [TestMethod]
        public void StopAnimate_EndsTheCalls()
        {
            using (var gif = Load(0))
            {
                int calls = 0;
                EventHandler handler = (s, e) => Interlocked.Increment(ref calls);
                ImageAnimator.Animate(gif, handler);
                SpinWait.SpinUntil(() => Volatile.Read(ref calls) >= 2, 5000);
                ImageAnimator.StopAnimate(gif, handler);
                Thread.Sleep(100);
                int after = Volatile.Read(ref calls);
                Assert.IsTrue(after >= 2);
                Thread.Sleep(200);
                Assert.AreEqual(after, Volatile.Read(ref calls), "no calls after StopAnimate");
            }
        }

        [TestMethod]
        public void Animate_StopsAfterTheLoopCountStoredInTheFile()
        {
            using (var gif = Load(1))
            {
                int calls = 0;
                EventHandler handler = (s, e) => Interlocked.Increment(ref calls);
                ImageAnimator.Animate(gif, handler);
                try
                {
                    Thread.Sleep(500);
                    ImageAnimator.UpdateFrames(gif);
                    Assert.IsTrue(calls <= 2, "one loop of two frames raises at most two changes, got " + calls);
                    Assert.AreEqual(Color.FromArgb(255, 0, 0, 255).ToArgb(), gif.GetPixel(0, 0).ToArgb(), "the animation ends on its last frame");
                }
                finally { ImageAnimator.StopAnimate(gif, handler); }
            }
        }

        [TestMethod]
        public void Animate_IgnoresImagesThatCannotAnimate()
        {
            using (var plain = new Bitmap(2, 2))
            {
                int calls = 0;
                ImageAnimator.Animate(plain, (s, e) => calls++);
                ImageAnimator.Animate(null, (s, e) => calls++);
                Thread.Sleep(50);
                ImageAnimator.UpdateFrames(plain);
                ImageAnimator.UpdateFrames();
                Assert.AreEqual(0, calls);
            }
        }
    }
}
