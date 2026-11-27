using System.Reflection;

namespace DCSNavLink.Core.Modules;

/// <summary>Finds the module for a DCS aircraft type. All non-abstract IAircraftModule classes in this assembly are registered.</summary>
public static class ModuleRegistry
{
    static readonly Lazy<IReadOnlyList<IAircraftModule>> _all = new(() =>
        typeof(ModuleRegistry).Assembly.GetTypes()
            .Where(t => typeof(IAircraftModule).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface
                        && t.GetConstructor(Type.EmptyTypes) != null)
            .Select(t => (IAircraftModule)Activator.CreateInstance(t)!)
            .OrderBy(m => m.DisplayName)
            .ToList());

    static readonly Lazy<Dictionary<string, IAircraftModule>> _byType = new(() =>
    {
        var d = new Dictionary<string, IAircraftModule>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in _all.Value)
            foreach (var t in m.DcsTypes)
                d[t] = m; // later duplicates win; unit tests assert there are none
        return d;
    });

    public static IReadOnlyList<IAircraftModule> All => _all.Value;

    public static IAircraftModule? ForDcsType(string? dcsType) =>
        dcsType != null && _byType.Value.TryGetValue(dcsType, out var m) ? m : null;

    public static IAircraftModule? ForId(string? id) =>
        id == null ? null : All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Picks the seat: explicit request wins, then DCS "SEAT" param (0 = front/pilot, 1 = rear/CPG/WSO), then first listed seat.</summary>
    public static string? ResolveSeat(IAircraftModule module, string? requested, string? dcsSeatParam)
    {
        var seats = module.Capabilities.Seats;
        if (seats.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(requested) && !requested.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return seats.FirstOrDefault(s => s.Equals(requested, StringComparison.OrdinalIgnoreCase)) ?? seats[0];
        if (int.TryParse(dcsSeatParam, out int idx) && idx >= 0 && idx < seats.Count) return seats[idx];
        return seats[0];
    }
}
