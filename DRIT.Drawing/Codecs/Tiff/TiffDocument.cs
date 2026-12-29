using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// The pages of a TIFF or BigTIFF: the chain of image file directories. A page is decoded when it is selected, so a long fax costs
    /// the memory of one page plus the file. Each page is decoded under the limits that were in force when the file was
    /// opened.
    /// </summary>
    internal sealed class TiffDocument : IPagedImageSource
    {
        private readonly byte[] _file;
        private readonly bool _littleEndian;
        private readonly bool _bigTiff;
        private readonly long[] _directories;
        private readonly ImageDecodeLimits _limits;

        private TiffDocument(byte[] file, bool littleEndian, bool bigTiff, long[] directories)
        {
            _file = file;
            _littleEndian = littleEndian;
            _bigTiff = bigTiff;
            _directories = directories;
            _limits = CodecValidation.Limits;
        }

        /// <summary>
        /// Reads the header and walks the directory chain. The first directory must be readable; the chain ends at a next
        /// offset of 0, at a directory already seen (a loop), or at a next directory that cannot be read, as libtiff counts
        /// directories.
        /// </summary>
        public static TiffDocument Open(byte[] file)
        {
            if (file.Length < 8)
                throw new InvalidDataException("TIFF header is truncated.");
            bool littleEndian = file[0] == 0x49;
            bool bigTiff = (littleEndian ? file[2] : file[3]) == 43;
            long first;
            if (bigTiff)
            {
                // BigTIFF header: version 43, offset size 8, a zero constant, then the 8-byte offset of the first directory.
                if (file.Length < 16)
                    throw new InvalidDataException("BigTIFF header is truncated.");
                if (ReadU16(file, littleEndian, 4) != 8 || ReadU16(file, littleEndian, 6) != 0)
                    throw new InvalidDataException("BigTIFF header declares an offset size other than 8.");
                ulong header = 0;
                for (int i = 0; i < 8; i++)
                    header |= (ulong)file[littleEndian ? 8 + i : 15 - i] << (8 * i);
                first = header > long.MaxValue ? long.MaxValue : (long)header;
            }
            else
            {
                first = littleEndian
                    ? (uint)(file[4] | (file[5] << 8) | (file[6] << 16) | (file[7] << 24))
                    : (uint)((file[4] << 24) | (file[5] << 16) | (file[6] << 8) | file[7]);
            }

            var directories = new List<long>();
            var seen = new HashSet<long>();
            long offset = first;
            while (true)
            {
                long next;
                if (directories.Count == 0)
                {
                    _ = new TiffDirectory(file, littleEndian, bigTiff, offset, out next);
                }
                else
                {
                    try { _ = new TiffDirectory(file, littleEndian, bigTiff, offset, out next); }
                    catch (InvalidDataException) { break; }
                }

                if (directories.Count >= CodecValidation.MaxFrameCount)
                    throw new InvalidDataException($"TIFF has more pages than the configured limit of {CodecValidation.MaxFrameCount}.");
                directories.Add(offset);
                seen.Add(offset);
                if (next == 0 || next >= file.Length || seen.Contains(next))
                    break;
                offset = next;
            }
            return new TiffDocument(file, littleEndian, bigTiff, directories.ToArray());
        }

        private static int ReadU16(byte[] file, bool littleEndian, int offset)
            => littleEndian ? file[offset] | (file[offset + 1] << 8) : (file[offset] << 8) | file[offset + 1];

        public int PageCount => _directories.Length;

        public Bitmap DecodePage(int index)
        {
            if (index < 0 || index >= _directories.Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            using (CodecValidation.Scope(_limits))
            {
                var directory = new TiffDirectory(_file, _littleEndian, _bigTiff, _directories[index], out _);
                return TiffPageDecoder.Decode(_file, directory);
            }
        }
    }
}
