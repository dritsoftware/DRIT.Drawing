namespace DRIT.Drawing.Tests.Imaging;

/// <summary>
/// Expected sRGB values of colours of the profiles <see cref="IccProfileBuilder"/> makes, computed once with LittleCMS 2 (Pillow ImageCms, 8-bit, flag NOOPTIMIZE so that
/// the pipeline is evaluated as the profile describes it and not resampled onto a coarse grid). Colours outside the sRGB gamut are included: both clip.
/// Output profile: "v2" is a version 2 sRGB matrix/TRC profile (LittleCMS applies no black point compensation then), "v4" the built-in version 4 sRGB profile
/// (LittleCMS then compensates the black point of a version 4 perceptual or saturation rendering, which <see cref="ColorProfile"/> does for a version 4 source). A version 2
/// source rendered perceptually or saturated to a version 4 output is not listed: LittleCMS compensates there as well, <see cref="ColorProfile"/> does not.
/// Samples and results are 8-bit values, one colour after another, in hexadecimal.
/// </summary>
internal static class LittleCmsExpectations
{
    internal sealed record Case(string Profile, int Intent, string Output, byte[] Samples, byte[] Expected);

    private static byte[] Hex(string text) => Convert.FromHexString(text);

    public static readonly Case[] All =
    {
        new("rgblut16", 1, "v2", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000000ffffff808080e3641b072fcd0080c3010101b6b51b89308ffec9b435a160dddd008d8da24a6e30d0b5a0332266bb7763")),
        new("rgblut8", 1, "v2", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000000ffffff808080e3641b0330cc0080c4000000b6b51e89318ffec9b438a161dddd008d8ca14b6e30d0b6a0342367bc7864")),
        new("rgbatob", 1, "v2", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("00091ae8ffff647b8ad56129002fd4007acc00091aa2b12d722f9aebc8c1009b6acbdb006f88ac2d683bbab2ac002273a8746d")),
        new("rgbatob", 0, "v4", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000013e8ffff637a89d56025002cd4007acc000014a1b129712c99ebc8c1009a69cbdb006e88ac2a6738bab2ab001e72a8736c")),
        new("rgbmat", 1, "v2", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000000ffffff818181e3642a0039cd0081c4030303b5b52a893990fec9b535a160dddd008d8da24f6e42d1b6a1393965bb7963")),
        new("rgbmat", 0, "v4", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000000ffffff808080e363270037cd0080c3000000b5b52788378ffec9b432a15fdddd008d8da24e6e40d0b5a0373764bb7862")),
        new("cmyk16", 0, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff55565ac2c4c9e1fefffbe2fffdffe9bbbdc1dbc4ae8ee7ececeef3c0dda2cccdd2f3f5f964fdfff5524badaefbf0f1f6dee9f6f5e6d9d8dafc")),
        new("cmyk16", 1, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff4e5055c0c2c7ddfffffddffffdffe5b8babfdbc1a77be8eeebeef3badc98c9cbd0f2f4fa25ffffff363ca8abffeff1f6dbe8f7f7e5d5d6d9ff")),
        new("cmyk16", 2, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff4e5055bfc2c8d8ffffffdefffdffe1b8bac0dec1a265eaf1ebeef4b6de8fc9cbd1f2f4fb00ffffff0031a4aaffeef1f7dae8faf9e4d2d5d8ff")),
        new("cmyk16", 3, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("f9faf74d4e50bdbebcdafaf7fadaf7f9fad8b5b6b5d7bd9d7de3e1e8e8e6b6d88ec6c7c5efefec37f9f7f93637a8a7f7ebebe9d9e3eaf2e0c9d4d4f3")),
        new("cmyk8", 1, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff4e5055c0c2c7ddfffffedffffdffe5b8bac0dbc1a77ae8eeebeef3badc98c9cbd0f2f4fa29ffffff363ca8abffeff1f6dbe8f8f7e5d5d6d9ff")),
        new("cmykv4", 0, "v4", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff535559c2c4c9e1fefffbe2fffdffe9bbbcc1dbc4ad8ee7ececeef3bfdda2cbcdd1f3f4f963fdfff55149adaefbf0f1f6dee9f6f5e6d9d8dafc")),
        new("cmykv4", 1, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff4e5055c0c2c7ddfffffddffffdffe5b8babfdbc2a77be8eeebeef3badc98c9cbd0f2f4fa25ffffff363ca8abffeff1f6dbe8f7f7e5d5d6d9ff")),
        new("cmykv4", 2, "v4", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("fdffff4c4e54bfc2c8d8ffffffdefffdffe1b7bac0dec1a264eaf1ebeef4b5de8ec9cbd1f1f4fb00ffffff002ea4a9ffeef1f7dae8faf9e4d2d5d8ff")),
        new("cmykv4", 3, "v2", Hex("00000000000000ff000000804000000000400000000040008080800033669919c828280a141414145a14a03c646464000000001aff00000000ffff00969600001e1e1e003c28140a0a325a054646000a"), Hex("f9faf74d4e50bdbebcdafaf7fadaf7f9fad8b5b6b5d7bd9d7de3e1e8e8e6b6d88ec6c7c5efefec37f9f7f93637a8a7f7ebebe9d9e3eaf2e0c9d4d4f3")),
        new("graylut", 1, "v2", Hex("000f3c80c8ff"), Hex("000000131313383838777777c2c2c2ffffff")),
        new("scantint", 1, "v2", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000000ffffff818181e3642a0039cd0081c4030303b5b52a893990fec9b535a160dddd008d8da24f6e42d1b6a1393965bb7963")),
        new("scantint", 3, "v2", Hex("000000ffffff808080c864321e3cc84080c00a0a0ab4b43c783c8cf0c8b464a064dcdc288c8ca05a6e46c8b4a03c3c64aa7864"), Hex("000000f8fefb7d817fdf6529003aca0080c1020303b1b528863b8ef8c9b22ea15fd7dc00898da04c6e40cbb59e373964b77961")),
    };
}
