using MysticLite.Models;

namespace MysticLite.Hid;

/// <summary>
/// What differs between the supported MSI boards (pure data). They share the 761-byte Feature Report 0x52 and its record offsets.
/// Only add a board after its 0x52 readback has been checked against the record table.
/// </summary>
/// <param name="PreserveBoardFlags">Keep the LED counts and the 0x4A flag bytes the board reports instead of writing the Z790 values.</param>
/// <param name="HasRamLighting">False: no RAM zone and no SMBus access at all.</param>
public sealed record MsiBoard(
    int ProductId,
    string ShortName,
    string DisplayName,
    bool PreserveBoardFlags,
    bool HasRamLighting,
    IReadOnlyList<(ZoneId Id, string Label)> Zones)
{
    public static readonly MsiBoard Z790Edge = new(0x7D91, "MS-7D91", "MSI MPG Z790 EDGE WIFI DDR4", false, true,
    [
        (ZoneId.Onboard, "Onboard"), (ZoneId.JArgb1, "JARGB 1"), (ZoneId.JArgb2, "JARGB 2"),
        (ZoneId.JArgb3, "JARGB 3"), (ZoneId.Jrgb1, "JRGB 1"), (ZoneId.Ram, "RAM")
    ]);

    public static readonly MsiBoard B760GamingPlus = new(0x7D98, "MS-7D98", "MSI B760 GAMING PLUS WIFI DDR4", true, false,
    [
        (ZoneId.Onboard, "Onboard"), (ZoneId.JArgb1, "JARGB 1"), (ZoneId.JArgb2, "JARGB 2"), (ZoneId.Jrgb1, "JRGB 1")
    ]);

    public static readonly IReadOnlyList<MsiBoard> All = [Z790Edge, B760GamingPlus];

    public static MsiBoard? Find(int productId) => All.FirstOrDefault(b => b.ProductId == productId);
}
