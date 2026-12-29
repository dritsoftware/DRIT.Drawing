using System;
using System.Collections.Generic;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>What a player is asked to do beyond the records: the width of a hairline and the limits.</summary>
    internal sealed class PlaybackOptions
    {
        /// <summary>The width, in pixels of the output, of a pen of no width (and the least a pen is drawn with). GDI draws one device pixel.</summary>
        public double HairlineOutputPixels = 1.0;

        /// <summary>
        /// The side, in pixels of the output, of the square that a pixel record (SETPIXEL, SETPIXELV) draws; 0 draws a pixel of the logical units, as GDI does.
        /// </summary>
        public double SetPixelOutputPixels;

        /// <summary>
        /// A pen of one logical unit or less, that is not a geometric pen, is a device pixel wide whatever the transformation does (GDI draws it cosmetic, and it dashes). Office draws such a pen
        /// as wide as its units are, with the least that <see cref="HairlineOutputPixels"/> gives.
        /// </summary>
        public bool UnitPensAreCosmetic = true;

        /// <summary>An EMF that has EMF+ records (the GDI+ path) draws a pen of no width one device pixel wide, whatever <see cref="HairlineOutputPixels"/> says.</summary>
        public bool EmfPlusHairlineIsDevicePixel;

        /// <summary>The least width, in pixels of the output, of a pen that EMF+ records draw (0: none; a pen of no width is one device pixel).</summary>
        public double EmfPlusMinPenOutputPixels;

        /// <summary>The most records played; a metafile with more is cut off and the log says so.</summary>
        public int MaxRecords = 5_000_000;

        /// <summary>The most nested SAVEDC levels.</summary>
        public int MaxSavedLevels = 1024;

        public PlaybackOptions Clone() => (PlaybackOptions)MemberwiseClone();
    }

    /// <summary>What a player did not play exactly: a count per code, in the order first seen.</summary>
    internal sealed class PlaybackLog
    {
        private readonly Dictionary<string, int> _counts = new Dictionary<string, int>();
        private readonly List<string> _order = new List<string>();

        public void Note(string code)
        {
            if (_counts.TryGetValue(code, out int n))
            {
                _counts[code] = n + 1;
            }
            else
            {
                _counts[code] = 1;
                _order.Add(code);
            }
        }

        public IReadOnlyList<string> Codes => _order;

        public int Count(string code) => _counts.TryGetValue(code, out int n) ? n : 0;
    }
}
