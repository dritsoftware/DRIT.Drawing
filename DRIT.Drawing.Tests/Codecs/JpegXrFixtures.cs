using System;
using System.IO;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// The JPEG XR fixtures (TestAssets/JpegXr/*.wdp, *.bgra, *.native and manifest.json) are not kept in the repository: the
/// Windows imaging encoder writes the files and the Windows decoder writes the pixels they decode to (internal/Tools/JxrFixtures,
/// dotnet run --project internal/Tools/JxrFixtures -c Release -- DRIT.Drawing.Tests/TestAssets/JpegXr). A test that needs them
/// calls <see cref="Require"/>; without them it is inconclusive, or a failure when DRIT_JXR_FIXTURES_REQUIRED is "true" (the
/// integration pipeline sets it).
/// </summary>
internal static class JpegXrFixtures
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "TestAssets", "JpegXr");

    public static bool Exist => File.Exists(Path.Combine(Folder, "manifest.json"));

    public static void Require()
    {
        if (Exist)
            return;
        const string how = "The JPEG XR fixtures have not been generated: run `dotnet run --project internal/Tools/JxrFixtures -c Release -- DRIT.Drawing.Tests/TestAssets/JpegXr` "
                         + "(Windows only) and build the test project again.";
        if (string.Equals(Environment.GetEnvironmentVariable("DRIT_JXR_FIXTURES_REQUIRED"), "true", StringComparison.OrdinalIgnoreCase))
            Assert.Fail(how);
        Assert.Inconclusive(how);
    }

    public static byte[] Read(string name, string extension) => File.ReadAllBytes(Path.Combine(Folder, name + extension));
}
