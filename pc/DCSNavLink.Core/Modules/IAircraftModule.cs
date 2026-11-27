namespace DCSNavLink.Core.Modules;

/// <summary>What the tablet needs to know to build valid flight plans for an aircraft.</summary>
public sealed class ModuleCapabilities
{
    /// <summary>Max points one flight plan can hold in this jet (0 = unknown / no hard limit).</summary>
    public int MaxPoints { get; init; }
    /// <summary>The user can choose which waypoint number to start writing at.</summary>
    public bool SupportsStartIndex { get; init; }
    public int MinIndex { get; init; } = 1;
    public int MaxIndex { get; init; }
    public int DefaultStartIndex { get; init; } = 1;
    /// <summary>Named routes / sequences / flight-plan slots the jet offers (empty = none).</summary>
    public IReadOnlyList<string> Routes { get; init; } = Array.Empty<string>();
    /// <summary>Routes that hold fewer points than MaxPoints (e.g. F-14 "FP" = 1). Missing routes use MaxPoints.
    /// A plan without a route uses the first entry of Routes.</summary>
    public IReadOnlyDictionary<string, int> RouteMaxPoints { get; init; } = new Dictionary<string, int>();
    /// <summary>Area the jet's keypad can express (null = whole world).</summary>
    public GeoBounds? PointBounds { get; init; }
    /// <summary>Plan name is typed into the jet (e.g. A-10C CDU flight plan name).</summary>
    public bool NamedPlans { get; init; }
    /// <summary>Waypoint names are typed into the jet; max characters (0 = names not entered).</summary>
    public int PointNameMaxLength { get; init; }
    /// <summary>Selectable seats for multi-crew aircraft (empty = single seat / auto).</summary>
    public IReadOnlyList<string> Seats { get; init; } = Array.Empty<string>();
    /// <summary>Things the pilot must set up before pressing "enter", shown on the tablet.</summary>
    public IReadOnlyList<string> Preconditions { get; init; } = Array.Empty<string>();
    /// <summary>Coordinate format the jet uses, for display (e.g. "DDM 3", "DMS", "MGRS").</summary>
    public string CoordinateFormat { get; init; } = "DDM";
}

/// <summary>Lat/lon box (inclusive min, exclusive max) with a reason shown to the user.</summary>
public sealed record GeoBounds(double MinLat, double MaxLat, double MinLon, double MaxLon, string Reason)
{
    public bool Contains(double lat, double lon) => lat >= MinLat && lat < MaxLat && lon >= MinLon && lon < MaxLon;
}

/// <summary>Turns flight plans into cockpit key presses for one DCS aircraft (or a family of variants).</summary>
public interface IAircraftModule
{
    /// <summary>Stable id used by the tablet, e.g. "f16c".</summary>
    string Id { get; }
    string DisplayName { get; }
    /// <summary>DCS LoGetSelfData().Name values handled by this module.</summary>
    IReadOnlyList<string> DcsTypes { get; }
    ModuleCapabilities Capabilities { get; }

    /// <summary>Builds the complete key sequence for all plans in the request.</summary>
    /// <param name="seat">Resolved seat (from request, DCS SEAT param or default); null for single seat.</param>
    List<KeyCmd> Build(EntryRequest request, string? seat);
}

/// <summary>
/// A cockpit that cannot be programmed with a fixed key list (it must read its display between presses).
/// The PC sends the data; a routine inside DCSNavLink.lua does the entry (e.g. F-14B(U) CDNU).
/// </summary>
public interface IScriptedModule
{
    /// <summary>Routine name known to DCSNavLink.lua.</summary>
    string Routine { get; }
    /// <summary>Payload for the routine (validated); throws InvalidOperationException with a readable reason.</summary>
    string BuildPayload(EntryRequest request, string? seat);
    /// <summary>Rough duration for the tablet's progress text.</summary>
    int EstimateMs(string payload);
}

/// <summary>Convenience base: implements Build by iterating plans and points.</summary>
public abstract class AircraftModuleBase : IAircraftModule
{
    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public abstract IReadOnlyList<string> DcsTypes { get; }
    public abstract ModuleCapabilities Capabilities { get; }

    public virtual List<KeyCmd> Build(EntryRequest request, string? seat)
    {
        var s = new Seq(request.ExtraDelayMs);
        foreach (var plan in request.Plans)
        {
            if (plan.Points.Count == 0) continue;
            var caps = Capabilities;
            if (caps.MaxPoints > 0 && plan.Points.Count > caps.MaxPoints)
                throw new InvalidOperationException($"{DisplayName}: plan '{plan.Name}' has {plan.Points.Count} points, max is {caps.MaxPoints}");
            string? route = string.IsNullOrWhiteSpace(plan.Route) ? caps.Routes.FirstOrDefault() : plan.Route.Trim();
            if (route != null && caps.Routes.Count > 0 && !caps.Routes.Contains(route, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{DisplayName}: unknown route '{route}' (use {string.Join(", ", caps.Routes)})");
            foreach (var rm in caps.RouteMaxPoints)
                if (route != null && rm.Key.Equals(route, StringComparison.OrdinalIgnoreCase) && plan.Points.Count > rm.Value)
                    throw new InvalidOperationException($"{DisplayName}: route {rm.Key} holds {rm.Value} point(s), plan '{plan.Name}' has {plan.Points.Count}");
            if (caps.PointBounds is { } b && plan.Points.FirstOrDefault(p => !b.Contains(p.Lat, p.Lon)) is { } outside)
                throw new InvalidOperationException($"{DisplayName}: point '{outside.Name}' is outside the area the jet accepts ({b.Reason})");
            int start = plan.StartIndex ?? caps.DefaultStartIndex;
            if (caps.SupportsStartIndex && caps.MaxIndex > 0 && start + plan.Points.Count - 1 > caps.MaxIndex)
                throw new InvalidOperationException($"{DisplayName}: plan '{plan.Name}' would run past waypoint {caps.MaxIndex}");
            BuildPlan(s, plan, start, seat);
        }
        return s.ToList();
    }

    /// <summary>Append key presses for one plan.</summary>
    protected abstract void BuildPlan(Seq s, FlightPlan plan, int startIndex, string? seat);
}
