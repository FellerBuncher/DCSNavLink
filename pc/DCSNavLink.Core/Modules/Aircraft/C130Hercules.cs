using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// C-130 Hercules (community mod) with the TheWay Hercules patch. Writes named waypoints on the CNI waypoint
/// page from the currently shown waypoint onwards, then steps back to it.
/// Sources: TheWay Hercules.js only (CoordinateConverter has no Hercules). Needs
/// https://github.com/Summit60/DCS-Hercules-TheWay-patch (TheWay warns about this before every transfer).
/// Device 20. TheWay sends every key with addDepress = false (press only, no release); replayed exactly.
/// No elevation entry. Delay 50 ms as TheWay.
/// </summary>
public sealed class C130Hercules : AircraftModuleBase
{
    const int CNI = 20;
    const int NAV_CTRL = 3213, L2 = 3202, L5 = 3205, L6 = 3206, R1 = 3207, R2 = 3208;
    const int Delay = 50;

    static readonly Dictionary<char, int> Keys = BuildKeys();

    static Dictionary<char, int> BuildKeys()
    {
        var d = new Dictionary<char, int>();
        for (char c = '1'; c <= '9'; c++) d[c] = 3214 + (c - '1');
        d['0'] = 3223;
        for (char c = 'A'; c <= 'Z'; c++) d[c] = 3224 + (c - 'A');
        d[' '] = 3250;
        return d;
    }

    public override string Id => "c130";
    public override string DisplayName => "C-130 Hercules (mod)";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "Hercules" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        PointNameMaxLength = 8,
        CoordinateFormat = "DDM 3",
        Preconditions = new[]
        {
            "Requires the Hercules TheWay patch: github.com/Summit60/DCS-Hercules-TheWay-patch",
            "Points are written from the currently shown waypoint onwards (NAV CTRL waypoint page); existing waypoints are overwritten",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        Key(s, NAV_CTRL);
        foreach (var p in plan.Points)
        {
            string name = (p.Name ?? "").ToUpperInvariant();
            TypeText(s, name.Length <= 8 ? name : name[..8]);
            Key(s, L2); // store name
            Key(s, Keys[CoordFormat.LatHem(p.Lat)]);
            TypeText(s, CoordFormat.DdmDigits(p.Lat, true, 3));
            Key(s, L5); // store latitude
            Key(s, Keys[CoordFormat.LonHem(p.Lon)]);
            TypeText(s, CoordFormat.DdmDigits(p.Lon, false, 3));
            Key(s, L6); // store longitude
            Key(s, R1); // next waypoint
        }
        for (int i = 0; i < plan.Points.Count; i++) Key(s, R2); // back to the first one
    }

    static void Key(Seq s, int code) => s.Press(CNI, code, Delay, 1, depress: false);

    static void TypeText(Seq s, string text)
    {
        foreach (char c in text.ToUpperInvariant())
            if (Keys.TryGetValue(c, out int code)) Key(s, code);
    }
}
