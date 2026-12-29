using System;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// A TIFF file being written page by page. Every page is complete when it is added: the directory chain is patched
    /// with the next page's offset as soon as there is one, so the stream holds a valid file after each call.
    /// </summary>
    internal sealed class TiffWriteSession
    {
        private readonly Stream _stream;
        private readonly long _origin;
        private long _end;
        private long _previousNextPointer = -1;

        /// <param name="stream">Where the file goes; it is not closed. A multi-page file needs a seekable stream.</param>
        /// <param name="multiPage">True when more pages are expected.</param>
        public TiffWriteSession(Stream stream, bool multiPage)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            if (multiPage && !(stream.CanSeek && stream.CanWrite))
                throw new NotSupportedException("A multi-page TIFF can only be written to a seekable stream, because each page's directory is linked to the next once that is known.");
            _origin = stream.CanSeek ? stream.Position : 0;
        }

        public int PageCount { get; private set; }

        public void AddPage(Bitmap bitmap, TiffEncodeOptions options)
        {
            // Build first: a page that cannot be written must leave the stream as it was.
            long ifdOffset = PageCount == 0 ? 8 : _end + (_end & 1); // directories start on a word boundary
            TiffEncoder.Page page = TiffEncoder.BuildPage(bitmap, options, ifdOffset);

            if (PageCount == 0)
            {
                _stream.Write(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 }, 0, 8);
                _end = 8;
            }
            else if ((_end & 1) != 0)
            {
                _stream.WriteByte(0);
                _end++;
            }

            if (PageCount > 0)
            {
                _stream.Position = _origin + _previousNextPointer;
                _stream.Write(BitConverter.GetBytes((uint)_end), 0, 4);
                _stream.Position = _origin + _end;
            }

            _stream.Write(page.Head, 0, page.Head.Length);
            foreach (byte[] strip in page.Strips)
                _stream.Write(strip, 0, strip.Length);
            _previousNextPointer = _end + page.NextPointer;
            _end += page.Length;
            PageCount++;
        }

        public void Finish() => _stream.Flush();
    }
}
