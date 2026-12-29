using MysticLite.Models;

namespace MysticLite.Hid;

/// <summary>Abstraction for a motherboard RGB/ARGB controller backend.</summary>
public interface IBoardController
{
    string Name { get; }
    IReadOnlyList<(ZoneId Id, string Label)> Zones { get; }
    bool Apply(AppConfig config, out string? error);
}
