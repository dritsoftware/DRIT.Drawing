using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Imaging
{
    [TestClass]
    public class AnimationPropertyItemTests
    {
        private const int FrameDelay = 0x5100;
        private const int LoopCount = 0x5101;

        private static Bitmap Animation(int loops, params int[] delays)
        {
            var builder = new AnimationBuilder(6, 4) { LoopCount = loops };
            for (int i = 0; i < delays.Length; i++)
            {
                using var frame = new Bitmap(6, 4, PixelFormat.Format32bppArgb);
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 6; x++)
                        frame.SetPixel(x, y, Color.FromArgb(255, i * 60, x * 40, y * 60));
                builder.AddFrame(frame, delays[i]);
            }
            return builder.ToBitmap();
        }

        private static Bitmap ThroughGif(Bitmap animation)
        {
            using var stream = new MemoryStream();
            animation.Save(stream, ImageFormat.Gif);
            return new Bitmap(new MemoryStream(stream.ToArray()));
        }

        private static int[] Delays(PropertyItem item)
            => Enumerable.Range(0, item.Len / 4).Select(i => BitConverter.ToInt32(item.Value!, i * 4)).ToArray();

        [TestMethod]
        public void Animation_FrameDelays_AreLongsInHundredthsOfASecond()
        {
            using Bitmap animation = Animation(0, 50, 120, 330, 1000);
            PropertyItem item = animation.GetPropertyItem(FrameDelay)!;
            Assert.AreEqual(4, item.Type);
            Assert.AreEqual(16, item.Len);
            CollectionAssert.AreEqual(new[] { 5, 12, 33, 100 }, Delays(item));
        }

        [TestMethod]
        public void Animation_FrameDelays_AreRoundedToHundredths()
        {
            using Bitmap animation = Animation(0, 14, 15, 16, 0);
            CollectionAssert.AreEqual(new[] { 1, 2, 2, 0 }, Delays(animation.GetPropertyItem(FrameDelay)!));
        }

        [DataTestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(3)]
        [DataRow(70000)]
        public void Animation_LoopCount_IsAShort(int loops)
        {
            using Bitmap animation = Animation(loops, 100, 100);
            PropertyItem item = animation.GetPropertyItem(LoopCount)!;
            Assert.AreEqual(3, item.Type);
            Assert.AreEqual(2, item.Len);
            Assert.AreEqual(Math.Min(loops, 65535), BitConverter.ToUInt16(item.Value!, 0));
        }

        [TestMethod]
        public void Animation_PropertyItems_ListTheTwoItemsAmongTheIds()
        {
            using Bitmap animation = Animation(0, 100, 200);
            CollectionAssert.IsSubsetOf(new[] { FrameDelay, LoopCount }, animation.PropertyIdList);
            Assert.AreEqual(1, animation.PropertyItems.Count(p => p.Id == FrameDelay));
            Assert.AreEqual(1, animation.PropertyItems.Count(p => p.Id == LoopCount));
        }

        [DataTestMethod]
        [DataRow(0, 0)]
        [DataRow(1, 1)]
        [DataRow(3, 3)]
        public void Gif_ReadBack_KeepsDelaysAndLoopCount(int loops, int expected)
        {
            using Bitmap written = Animation(loops, 50, 120, 330);
            using Bitmap read = ThroughGif(written);
            CollectionAssert.AreEqual(new[] { 5, 12, 33 }, Delays(read.GetPropertyItem(FrameDelay)!));
            Assert.AreEqual(expected, BitConverter.ToUInt16(read.GetPropertyItem(LoopCount)!.Value!, 0));
        }

        [TestMethod]
        public void Gif_WithoutLoopExtension_PlaysOnce()
        {
            using Bitmap written = Animation(1, 100, 100);
            using Bitmap read = ThroughGif(written);
            Assert.AreEqual(1, BitConverter.ToUInt16(read.GetPropertyItem(LoopCount)!.Value!, 0));
        }

        [TestMethod]
        public void Picture_WithoutAnimation_HasNeitherItem()
        {
            using var bitmap = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            Assert.IsNull(bitmap.GetPropertyItem(FrameDelay));
            Assert.IsNull(bitmap.GetPropertyItem(LoopCount));
            Assert.IsFalse(bitmap.PropertyIdList.Contains(FrameDelay));
        }

        [TestMethod]
        public void Copy_OfAnAnimation_HasNeitherItem()
        {
            using Bitmap animation = Animation(0, 100, 100);
            using var copy = new Bitmap(animation);
            Assert.IsNull(copy.GetPropertyItem(FrameDelay));
        }

        [TestMethod]
        public void Animation_ItemsSetByHand_DoNotReplaceTheOnesOfTheFrames()
        {
            using Bitmap animation = Animation(0, 100, 200);
            animation.SetPropertyItem(new PropertyItem { Id = FrameDelay, Type = 4, Len = 4, Value = new byte[] { 99, 0, 0, 0 } });
            CollectionAssert.AreEqual(new[] { 10, 20 }, Delays(animation.GetPropertyItem(FrameDelay)!));
            Assert.AreEqual(1, animation.PropertyItems.Count(p => p.Id == FrameDelay));
            Assert.AreEqual(1, animation.PropertyIdList.Count(id => id == FrameDelay));
        }

        [TestMethod]
        public void Animation_ItemsReturned_AreCopies()
        {
            using Bitmap animation = Animation(0, 100, 200);
            animation.GetPropertyItem(FrameDelay)!.Value![0] = 77;
            CollectionAssert.AreEqual(new[] { 10, 20 }, Delays(animation.GetPropertyItem(FrameDelay)!));
        }
    }
}
