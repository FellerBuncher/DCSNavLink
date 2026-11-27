using DCSNavLink.Core.Modules;

namespace DCSNavLink.Core.Protocol;

/// <summary>Module description sent to the tablet (JSON, camelCase).</summary>
public sealed record ModuleInfo(
    string Id, string Name, IReadOnlyList<string> Types,
    int MaxPoints, bool SupportsStartIndex, int MinIndex, int MaxIndex, int DefaultStartIndex,
    IReadOnlyList<string> Routes, IReadOnlyDictionary<string, int> RouteMaxPoints, GeoBounds? PointBounds,
    bool NamedPlans, int PointNameMaxLength,
    IReadOnlyList<string> Seats, IReadOnlyList<string> Preconditions, string CoordinateFormat)
{
    public static ModuleInfo From(IAircraftModule m)
    {
        var c = m.Capabilities;
        return new ModuleInfo(m.Id, m.DisplayName, m.DcsTypes, c.MaxPoints, c.SupportsStartIndex, c.MinIndex, c.MaxIndex,
            c.DefaultStartIndex, c.Routes, c.RouteMaxPoints, c.PointBounds, c.NamedPlans, c.PointNameMaxLength,
            c.Seats, c.Preconditions, c.CoordinateFormat);
    }
}
