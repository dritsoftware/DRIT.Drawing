using System;

namespace DRIT.Drawing.Codecs
{
    /// <summary>
    /// Separates the two kinds of validation the native decoders perform.
    /// <para>
    /// <b>Safety</b> rules (size, count, range and allocation limits; never index out of bounds)
    /// are always enforced and are not affected by this policy.
    /// </para>
    /// <para>
    /// <b>Conformance</b> rules (checksums of ancillary data, trailing bytes, metadata validity,
    /// missing end markers, reserved flags, declared sizes, …) reject files that other decoders
    /// (libpng, libjpeg, giflib, browsers) still display. They are enforced only in
    /// <see cref="Strict"/> mode, which the corpus probe enables so that the conformance corpus keeps
    /// proving that invalid files are detected. Library users get the lenient default.
    /// </para>
    /// </summary>
    internal static class DecodePolicy
    {
        /// <summary>AppContext switch that turns on strict conformance checking for this process.</summary>
        internal const string StrictSwitchName = "DRIT.Drawing.StrictConformance";

        /// <summary>
        /// Legacy switch from the progressive-JPEG compatibility work; it now implies
        /// <see cref="Strict"/> so that existing probes keep their meaning.
        /// </summary>
        internal const string LegacyStrictProgressiveSwitchName = "DRIT.Drawing.Jpeg.StrictProgressive";

        [ThreadStatic]
        private static int s_strictDepth;

        /// <summary>
        /// Makes decodes on this thread strict until the scope is disposed, when <paramref name="strict"/> is true
        /// (<see cref="Imaging.ImageLoadOptions.Strict"/>); otherwise the scope changes nothing.
        /// </summary>
        internal static StrictScope Enter(bool strict) => new StrictScope(strict);

        internal readonly struct StrictScope : IDisposable
        {
            private readonly bool _entered;

            public StrictScope(bool strict)
            {
                _entered = strict;
                if (strict) s_strictDepth++;
            }

            public void Dispose()
            {
                if (_entered) s_strictDepth--;
            }
        }

        /// <summary>True when conformance rules must reject non-conforming input.</summary>
        internal static bool Strict
        {
            get
            {
                if (s_strictDepth > 0)
                    return true;
                if (AppContext.TryGetSwitch(StrictSwitchName, out bool strict) && strict)
                    return true;
                return AppContext.TryGetSwitch(LegacyStrictProgressiveSwitchName, out bool legacy) && legacy;
            }
        }
    }
}
