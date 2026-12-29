using System;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Specifies a range of character positions within a string.
    /// </summary>
    public struct CharacterRange : IEquatable<CharacterRange>
    {
        /// <summary>
        /// Initializes a new <see cref="CharacterRange"/> with the specified first character and length.
        /// </summary>
        /// <param name="first">The zero-based position of the first character.</param>
        /// <param name="length">The number of characters in the range.</param>
        public CharacterRange(int first, int length)
        {
            First = first;
            Length = length;
        }

        /// <summary>
        /// Gets or sets the zero-based position of the first character in the range.
        /// </summary>
        public int First { get; set; }

        /// <summary>
        /// Gets or sets the number of characters in the range.
        /// </summary>
        public int Length { get; set; }

        /// <summary>Determines whether another range has the same first character and length.</summary>
        public bool Equals(CharacterRange other) => First == other.First && Length == other.Length;

        /// <summary>Determines whether an object is a <see cref="CharacterRange"/> with the same first character and length.</summary>
        public override bool Equals(object? obj) => obj is CharacterRange other && Equals(other);

        /// <summary>Returns a hash code over <see cref="First"/> and <see cref="Length"/>.</summary>
        public override int GetHashCode() { unchecked { return (First * 397) ^ Length; } }

        /// <summary>Determines whether two ranges are equal.</summary>
        public static bool operator ==(CharacterRange cr1, CharacterRange cr2) => cr1.Equals(cr2);

        /// <summary>Determines whether two ranges are different.</summary>
        public static bool operator !=(CharacterRange cr1, CharacterRange cr2) => !cr1.Equals(cr2);
    }
}