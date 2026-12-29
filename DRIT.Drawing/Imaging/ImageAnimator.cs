using System;
using System.Collections.Generic;
using System.Threading;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Animates images that have time-based frames (animated GIF, APNG, animated WebP): a timer raises the frame-changed
    /// handler when a frame has been displayed long enough, and <see cref="UpdateFrames()"/> then moves the image to the
    /// current frame.
    /// </summary>
    /// <remarks>
    /// The handlers are called on a thread-pool thread. A frame delay below 10 ms is treated as 10 ms. A loop count stored in the file
    /// is honoured; the animation stops on its last frame after the last loop.
    /// </remarks>
    public static class ImageAnimator
    {
        private sealed class AnimatedImage
        {
            public Image Image = null!;
            public Bitmap Bitmap = null!;
            public int FrameCount;
            public int Current;        // the frame that is due to be shown
            public int Loops;          // completed loops
            public int LoopLimit;      // 0 = forever
            public bool Changed;
            public bool Finished;
            public Timer? Timer;
            public EventHandler? Handlers;
        }

        private static readonly object Lock = new object();
        private static readonly List<AnimatedImage> Images = new List<AnimatedImage>();

        /// <summary>Gets a value indicating whether the image has more than one time-based frame.</summary>
        /// <param name="image">The image to test; null gives <c>false</c>.</param>
        public static bool CanAnimate(Image? image)
        {
            if (image == null) return false;
            foreach (var dimension in image.FrameDimensionsList)
                if (dimension == FrameDimension.Time.Guid)
                    return image.GetFrameCount(FrameDimension.Time) > 1;
            return false;
        }

        /// <summary>Starts animating an image and raises the handler whenever the next frame is due.</summary>
        /// <param name="image">The image; an image that cannot animate is ignored.</param>
        /// <param name="onFrameChangedHandler">Called when a new frame is due; call <see cref="UpdateFrames(Image)"/> to display it.</param>
        public static void Animate(Image? image, EventHandler? onFrameChangedHandler)
        {
            if (!(image is Bitmap bitmap) || !CanAnimate(image)) return;
            lock (Lock)
            {
                var entry = Find(image);
                if (entry == null)
                {
                    entry = new AnimatedImage
                    {
                        Image = image,
                        Bitmap = bitmap,
                        FrameCount = image.GetFrameCount(FrameDimension.Time),
                        LoopLimit = bitmap.GetAnimationLoopCount(),
                    };
                    Images.Add(entry);
                    entry.Timer = new Timer(OnTimer, entry, Timeout.Infinite, Timeout.Infinite);
                    Schedule(entry);
                }
                if (onFrameChangedHandler != null)
                    entry.Handlers += onFrameChangedHandler;
            }
        }

        /// <summary>Stops calling a handler; when no handler is left the image stops animating.</summary>
        /// <param name="image">The image that was animated.</param>
        /// <param name="onFrameChangedHandler">The handler to remove.</param>
        public static void StopAnimate(Image? image, EventHandler? onFrameChangedHandler)
        {
            if (image == null) return;
            lock (Lock)
            {
                var entry = Find(image);
                if (entry == null) return;
                if (onFrameChangedHandler != null)
                    entry.Handlers -= onFrameChangedHandler;
                if (entry.Handlers == null)
                {
                    entry.Timer?.Dispose();
                    entry.Timer = null;
                    Images.Remove(entry);
                }
            }
        }

        /// <summary>Moves every animated image to the frame that is currently due.</summary>
        public static void UpdateFrames()
        {
            AnimatedImage[] snapshot;
            lock (Lock) snapshot = Images.ToArray();
            foreach (var entry in snapshot) Update(entry);
        }

        /// <summary>Moves an animated image to the frame that is currently due.</summary>
        /// <param name="image">The image to update.</param>
        public static void UpdateFrames(Image? image)
        {
            if (image == null) return;
            AnimatedImage? entry;
            lock (Lock) entry = Find(image);
            if (entry != null) Update(entry);
        }

        private static AnimatedImage? Find(Image image)
        {
            foreach (var entry in Images)
                if (ReferenceEquals(entry.Image, image)) return entry;
            return null;
        }

        private static void Update(AnimatedImage entry)
        {
            int frame;
            lock (Lock)
            {
                if (!entry.Changed) return;
                entry.Changed = false;
                frame = entry.Current;
            }
            entry.Image.SelectActiveFrame(FrameDimension.Time, frame);
        }

        private static void Schedule(AnimatedImage entry)
        {
            int delay = Math.Max(10, entry.Bitmap.GetAnimationFrameDelay(entry.Current));
            entry.Timer?.Change(delay, Timeout.Infinite);
        }

        private static void OnTimer(object? state)
        {
            var entry = (AnimatedImage)state!;
            EventHandler? handlers;
            lock (Lock)
            {
                if (entry.Timer == null || entry.Finished) return;
                int next = entry.Current + 1;
                if (next >= entry.FrameCount)
                {
                    entry.Loops++;
                    if (entry.LoopLimit > 0 && entry.Loops >= entry.LoopLimit)
                    {
                        entry.Finished = true;
                        return;
                    }
                    next = 0;
                }
                entry.Current = next;
                entry.Changed = true;
                handlers = entry.Handlers;
                Schedule(entry);
            }
            handlers?.Invoke(entry.Image, EventArgs.Empty);
        }
    }
}
