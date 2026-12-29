using System;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>A decoded JPEG XR image as 8-bit BGRA pixels.</summary>
    internal sealed class JxrImage
    {
        public int Width, Height;
        public byte[] Bgra = null!;
        public float DpiX, DpiY;
        public JxrContainer Container = null!;
    }

    /// <summary>Decodes a JPEG XR (HD Photo, ITU-T T.832) file.</summary>
    internal static class JxrImageDecoder
    {
        public static JxrImage Decode(byte[] data, Func<int, int, byte[]?>? allocate = null)
        {
            JxrContainer container = JxrContainer.Parse(data);
            JxrDecodedStream stream = JxrCodestreamDecoder.Decode(data, container.ImageOffset, container.ImageOffset + container.ImageLength);
            JxrImageHeader h = stream.Header;

            JxrSamples color = JxrReconstructor.Reconstruct(h, stream.Primary);
            JxrSamples? alpha = null;
            JxrPlaneHeader? alphaHeader = null;
            int alphaDepth = h.OutputBitDepth;
            if (stream.Alpha != null)
            {
                alpha = JxrReconstructor.Reconstruct(h, stream.Alpha);
                alphaHeader = stream.Alpha.Header;
            }
            else if (container.AlphaLength > 0)
            {
                JxrDecodedStream a = JxrCodestreamDecoder.Decode(data, container.AlphaOffset, container.AlphaOffset + container.AlphaLength);
                if (a.Header.Width != h.Width || a.Header.Height != h.Height || a.Primary.Channels < 1)
                    throw new InvalidDataException("The JPEG XR alpha image does not match the colour image.");
                alpha = JxrReconstructor.Reconstruct(a.Header, a.Primary);
                alphaHeader = a.Primary.Header;
                alphaDepth = a.Header.OutputBitDepth;
                if (a.Header.MbWidth != h.MbWidth || a.Header.MbHeight != h.MbHeight)
                    throw new InvalidDataException("The JPEG XR alpha image does not match the colour image.");
            }

            byte[] bgra = JxrOutput.ToBgra(h, color, stream.Primary.Header, alpha, alphaHeader, alphaDepth, null, allocate);
            return new JxrImage { Width = h.Width, Height = h.Height, Bgra = bgra, DpiX = container.DpiX, DpiY = container.DpiY, Container = container };
        }
    }
}
