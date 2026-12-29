using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Builds an animated GIF or animated PNG (APNG) from separate bitmaps. System.Drawing has no way to do this; the
    /// decoders return an animation as one <see cref="Bitmap"/> with many frames, and this class makes such a bitmap from
    /// pictures you already have.
    /// <para>
    /// Every frame is a complete picture of the same size, which replaces the one before it: a transparent pixel of a
    /// frame shows nothing, not the frame underneath. The files carry what a viewer needs to show exactly that, so a
    /// sprite that moves across a transparent background leaves no trail. The frames are copied when they are added, so
    /// the bitmaps can be changed or disposed afterwards.
    /// </para>
    /// </summary>
    /// <example>
    /// <code>
    /// var animation = new AnimationBuilder(64, 64) { LoopCount = 0 };
    /// foreach (Bitmap frame in frames)
    ///     animation.AddFrame(frame, 80);
    /// animation.Save("spinner.gif");
    /// </code>
    /// </example>
    public sealed class AnimationBuilder
    {
        private readonly List<AnimationFrame> _frames = new List<AnimationFrame>();
        private int _loopCount;

        /// <summary>Starts an animation whose frames are <paramref name="width"/> by <paramref name="height"/> pixels.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The width or the height is not positive, or is more than 65535 (the limit of a GIF).</exception>
        public AnimationBuilder(int width, int height)
        {
            if (width <= 0 || width > 65535) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0 || height > 65535) throw new ArgumentOutOfRangeException(nameof(height));
            Width = width;
            Height = height;
        }

        /// <summary>The width of every frame in pixels.</summary>
        public int Width { get; }

        /// <summary>The height of every frame in pixels.</summary>
        public int Height { get; }

        /// <summary>The number of frames added so far.</summary>
        public int FrameCount => _frames.Count;

        /// <summary>
        /// How many times the animation plays: 0 (the default) for ever, 1 for once, and so on. A GIF that plays once is
        /// written without the loop extension, which is how every viewer shows it once.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
        public int LoopCount
        {
            get => _loopCount;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                _loopCount = value;
            }
        }

        /// <summary>Adds a frame that is shown for <paramref name="delayMilliseconds"/> milliseconds.</summary>
        /// <param name="frame">A bitmap of the size of the animation, in any pixel format.</param>
        /// <param name="delayMilliseconds">
        /// The time the frame is shown. A GIF keeps hundredths of a second (rounded) and an APNG milliseconds up to 65535.
        /// Browsers show a delay of 10 ms or less as 100 ms.
        /// </param>
        /// <returns>This builder, so that calls can be chained.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="frame"/> is null.</exception>
        /// <exception cref="ArgumentException">The frame is not the size of the animation.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The delay is negative.</exception>
        public AnimationBuilder AddFrame(Bitmap frame, int delayMilliseconds)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (delayMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(delayMilliseconds));
            if (frame.Width != Width || frame.Height != Height)
                throw new ArgumentException($"The frame is {frame.Width} x {frame.Height} pixels and the animation {Width} x {Height}.", nameof(frame));

            _frames.Add(new AnimationFrame(new Rectangle(0, 0, Width, Height), PixelExport.ToStraightBgra(frame))
            {
                DelayMilliseconds = delayMilliseconds,
                DisposeMethod = FrameDisposeMethod.None,
                BlendMethod = FrameBlendMethod.Source,
            });
            return this;
        }

        /// <summary>Adds a frame that is shown for <paramref name="delay"/>; see <see cref="AddFrame(Bitmap, int)"/>.</summary>
        public AnimationBuilder AddFrame(Bitmap frame, TimeSpan delay)
            => AddFrame(frame, (int)Math.Min(int.MaxValue, Math.Round(delay.TotalMilliseconds)));

        /// <summary>
        /// Returns the animation as one bitmap with a frame for each one added: <c>GetFrameCount(FrameDimension.Time)</c> says
        /// how many, <c>SelectActiveFrame</c> picks one, and <see cref="ImageAnimator"/> plays it. The caller disposes it.
        /// </summary>
        /// <exception cref="InvalidOperationException">No frame has been added.</exception>
        public Bitmap ToBitmap()
        {
            if (_frames.Count == 0)
                throw new InvalidOperationException("The animation has no frames.");

            var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            Buffer.BlockCopy(_frames[0].Pixels, 0, bitmap._pixels, 0, Width * Height * 4);
            bitmap.SetAnimationFrames(new List<AnimationFrame>(_frames), _loopCount);
            return bitmap;
        }

        /// <summary>
        /// Writes the animation to <paramref name="stream"/>. <see cref="ImageFormat.Gif"/> and <see cref="ImageFormat.Png"/>
        /// (an APNG, which old viewers show as its first frame) can hold an animation.
        /// </summary>
        /// <exception cref="InvalidOperationException">No frame has been added.</exception>
        /// <exception cref="NotSupportedException">The format cannot hold an animation.</exception>
        public void Save(Stream stream, ImageFormat format)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (format == null) throw new ArgumentNullException(nameof(format));
            if (!format.Equals(ImageFormat.Gif) && !format.Equals(ImageFormat.Png))
                throw new NotSupportedException($"{format} cannot hold an animation; use ImageFormat.Gif or ImageFormat.Png.");

            using Bitmap bitmap = ToBitmap();
            bitmap.Save(stream, format);
        }

        /// <summary>Writes the animation to a file, as a GIF for <c>.gif</c> and as an APNG for <c>.png</c> or <c>.apng</c>.</summary>
        /// <exception cref="NotSupportedException">The extension is not one of those.</exception>
        public void Save(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            string extension = Path.GetExtension(path).ToLowerInvariant();
            ImageFormat format = extension == ".gif" ? ImageFormat.Gif
                : extension == ".png" || extension == ".apng" ? ImageFormat.Png
                : throw new NotSupportedException($"Cannot tell the format from the extension '{extension}'; use .gif, .png or .apng.");
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
            Save(stream, format);
        }
    }
}
