using System;
using System.IO;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// The TIFF fixtures (TestAssets/Tiff/*.tif, *.rgba.gz and manifest.json) are not kept in the repository: they are written
/// by make_tiff_fixtures.py with libtiff and tifffile, so that the bytes and the expected pixels come from decoders
/// other than ours. A test that needs them calls <see cref="Require"/>; without them it is inconclusive, or a failure when
/// DRIT_TIFF_FIXTURES_REQUIRED is "true" (the pipelines set it).
/// </summary>
internal static class TiffFixtures
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "TestAssets", "Tiff");

    public static string File_(string name) => Path.Combine(Folder, name);

    public static bool Exist => File.Exists(Path.Combine(Folder, "manifest.json"));

    public static void Require()
    {
        if (Exist)
            return;
        const string how = "The TIFF fixtures have not been generated: run `python -I DRIT.Drawing.Tests/TestAssets/Tiff/make_tiff_fixtures.py` "
                         + "(needs numpy, pillow, tifffile and imagecodecs) and build the test project again.";
        if (string.Equals(Environment.GetEnvironmentVariable("DRIT_TIFF_FIXTURES_REQUIRED"), "true", StringComparison.OrdinalIgnoreCase))
            Assert.Fail(how);
        Assert.Inconclusive(how);
    }
}
