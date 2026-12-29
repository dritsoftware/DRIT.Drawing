using System;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Encapsulates text layout information such as alignment, format flags, and tab stops.
    /// </summary>
    /// <remarks>
    /// A <see cref="StringFormat"/> is used with <c>Graphics.DrawString</c> to control
    /// text alignment, line spacing, trimming, and other formatting options.
    /// </remarks>
    public sealed class StringFormat : IDisposable
    {
        /// <summary>
        /// Gets or sets the horizontal text alignment.
        /// </summary>
        public StringAlignment Alignment         { get; set; } = StringAlignment.Near;

        /// <summary>
        /// Gets or sets the vertical text alignment.
        /// </summary>
        public StringAlignment LineAlignment     { get; set; } = StringAlignment.Near;

        /// <summary>
        /// Gets or sets the additional horizontal indentation of the first visual line.
        /// </summary>
        public float FirstLineIndent             { get; set; }

        /// <summary>
        /// Gets or sets the trimming behavior for text that overflows the layout rectangle. The default is <see cref="StringTrimming.Character"/>, as in System.Drawing.
        /// </summary>
        public StringTrimming Trimming           { get; set; } = StringTrimming.Character;

        /// <summary>
        /// Gets or sets the format flags that control text layout.
        /// </summary>
        public StringFormatFlags FormatFlags     { get; set; }

        /// <summary>
        /// Gets or sets the hotkey prefix handling for text.
        /// </summary>
        public HotkeyPrefix HotkeyPrefix         { get; set; } = HotkeyPrefix.None;

        private int _digitSubstitutionLanguage;
        private StringDigitSubstitute _digitSubstitutionMethod = StringDigitSubstitute.User;
        private float _firstTabOffset;
        private float[] _tabStops = Array.Empty<float>();
        private const int MaxMeasurableCharacterRangeCount = 32;
        private CharacterRange[] _measurableCharacterRanges = Array.Empty<CharacterRange>();

        /// <summary>
        /// Initializes a new <see cref="StringFormat"/> with default settings.
        /// </summary>
        public StringFormat() { }

        /// <summary>
        /// Initializes a new <see cref="StringFormat"/> with the specified format flags.
        /// </summary>
        /// <param name="options">The format flags to apply.</param>
        public StringFormat(StringFormatFlags options) { FormatFlags = options; }

        /// <summary>
        /// Initializes a new <see cref="StringFormat"/> as a copy of an existing format.
        /// </summary>
        /// <param name="format">The format to copy.</param>
        public StringFormat(StringFormat format)
        {
            if (format == null) throw new ArgumentNullException(nameof(format));

            Alignment = format.Alignment;
            LineAlignment = format.LineAlignment;
            FirstLineIndent = format.FirstLineIndent;
            Trimming = format.Trimming;
            FormatFlags = format.FormatFlags;
            HotkeyPrefix = format.HotkeyPrefix;
            _digitSubstitutionLanguage = format._digitSubstitutionLanguage;
            _digitSubstitutionMethod = format._digitSubstitutionMethod;
            _firstTabOffset = format._firstTabOffset;
            _tabStops = (float[])format._tabStops.Clone();
            _measurableCharacterRanges = (CharacterRange[])format._measurableCharacterRanges.Clone();
            IsTypographic = format.IsTypographic;
        }

        /// <summary>
        /// True for <see cref="GenericTypographic"/> and its copies: measurement then uses the plain design advances
        /// without the side padding and the 3 % advance growth of the default format (GDI+ keeps this mode outside <see cref="FormatFlags"/>).
        /// </summary>
        internal bool IsTypographic { get; private set; }

        /// <summary>
        /// Gets a <see cref="StringFormat"/> with default settings.
        /// </summary>
        public static StringFormat GenericDefault => new StringFormat();

        /// <summary>
        /// Gets a <see cref="StringFormat"/> with typographic settings.
        /// </summary>
        public static StringFormat GenericTypographic
            => new StringFormat(StringFormatFlags.FitBlackBox | StringFormatFlags.LineLimit | StringFormatFlags.NoClip) { IsTypographic = true, Trimming = StringTrimming.None };

        /// <summary>
        /// Sets the tab stops for this format.
        /// </summary>
        /// <param name="firstTabOffset">The offset of the first tab stop.</param>
        /// <param name="tabStops">The array of tab stop positions.</param>
        public void SetTabStops(float firstTabOffset, float[] tabStops)
        {
            if (tabStops == null) throw new ArgumentNullException(nameof(tabStops));
            if (firstTabOffset < 0f)
                throw new ArgumentException("The first tab offset must not be negative.", nameof(firstTabOffset));
            _firstTabOffset = firstTabOffset;
            _tabStops = (float[])tabStops.Clone();
        }

        /// <summary>
        /// Gets the tab stops for this format.
        /// </summary>
        /// <param name="firstTabOffset">The offset of the first tab stop.</param>
        /// <returns>An array of tab stop positions.</returns>
        public float[] GetTabStops(out float firstTabOffset)
        {
            firstTabOffset = _firstTabOffset;
            return (float[])_tabStops.Clone();
        }

        /// <summary>
        /// Sets the character ranges that can be measured.
        /// </summary>
        /// <param name="ranges">The array of character ranges.</param>
        public void SetMeasurableCharacterRanges(CharacterRange[] ranges)
        {
            if (ranges == null) throw new ArgumentNullException(nameof(ranges));
            if (ranges.Length > MaxMeasurableCharacterRangeCount) throw new OverflowException("At most " + MaxMeasurableCharacterRangeCount + " character ranges can be measured.");
            _measurableCharacterRanges = (CharacterRange[])ranges.Clone();
        }

        /// <summary>
        /// Gets the character ranges that can be measured.
        /// </summary>
        /// <returns>An array of character ranges.</returns>
        public CharacterRange[] GetMeasurableCharacterRanges()
            => (CharacterRange[])_measurableCharacterRanges.Clone();

        /// <summary>
        /// Gets the language of the digit substitution, a Windows language identifier (0 until set). It is stored only:
        /// DRIT.Drawing draws digits as they are in the text.
        /// </summary>
        public int DigitSubstitutionLanguage => _digitSubstitutionLanguage;

        /// <summary>
        /// Gets the method of the digit substitution (<see cref="StringDigitSubstitute.User"/> until set). It is stored only:
        /// DRIT.Drawing draws digits as they are in the text.
        /// </summary>
        public StringDigitSubstitute DigitSubstitutionMethod => _digitSubstitutionMethod;

        /// <summary>
        /// Sets the digit substitution method and language. The values are stored and returned by
        /// <see cref="DigitSubstitutionMethod"/> and <see cref="DigitSubstitutionLanguage"/>; they do not change how text is drawn.
        /// </summary>
        /// <param name="language">A Windows language identifier; only its low 16 bits are kept.</param>
        /// <param name="substitute">The substitution method.</param>
        public void SetDigitSubstitution(int language, StringDigitSubstitute substitute)
        {
            _digitSubstitutionLanguage = (ushort)language;
            _digitSubstitutionMethod = substitute;
        }

        /// <summary>
        /// Returns a text such as <c>[StringFormat, FormatFlags=DirectionRightToLeft, NoWrap]</c>.
        /// </summary>
        public override string ToString() => "[StringFormat, FormatFlags=" + FormatFlags.ToString() + "]";

        /// <summary>
        /// Creates an exact copy of this <see cref="StringFormat"/>.
        /// </summary>
        /// <returns>A new <see cref="StringFormat"/> with the same settings.</returns>
        public StringFormat Clone() => new StringFormat(this);

        /// <summary>
        /// Releases all resources used by this format.
        /// </summary>
        public void Dispose() { }
    }
}
