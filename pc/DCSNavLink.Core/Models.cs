namespace DCSNavLink.Core;

/// <summary>A point as sent by the tablet. Elevation is ground/target elevation in metres MSL.</summary>
public sealed record NavPoint(string Name, double Lat, double Lon, double ElevM);

/// <summary>An ordered flight plan, already resolved to points by the tablet.</summary>
public sealed class FlightPlan
{
    public string Name { get; set; } = "";
    public List<NavPoint> Points { get; set; } = new();
    /// <summary>First waypoint/steerpoint number to write to (module specific; null = module default).</summary>
    public int? StartIndex { get; set; }
    /// <summary>Route / sequence / flight plan slot inside the jet, e.g. "A", "SEQ1" (module specific; null = default).</summary>
    public string? Route { get; set; }
}

/// <summary>What the tablet asks the PC to type into the cockpit.</summary>
public sealed class EntryRequest
{
    public List<FlightPlan> Plans { get; set; } = new();
    /// <summary>Optional override of the detected DCS type name.</summary>
    public string? ModuleOverride { get; set; }
    /// <summary>Seat for multi-crew aircraft ("pilot", "cpg", "wso", "left", "right"...). Null = auto/default.</summary>
    public string? Seat { get; set; }
    /// <summary>Extra milliseconds added to every key press (slow PCs / multiplayer).</summary>
    public int ExtraDelayMs { get; set; }
}

/// <summary>One cockpit action: performClickableAction(code, value) on device, released after DelayMs.</summary>
public readonly record struct KeyCmd(int Dev, int Code, int DelayMs, double Value = 1, bool Depress = true)
{
    /// <summary>Device 0 means "just wait DelayMs".</summary>
    public static KeyCmd Wait(int ms) => new(0, 0, ms, 0, false);
}
