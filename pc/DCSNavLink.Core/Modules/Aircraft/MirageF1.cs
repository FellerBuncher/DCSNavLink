using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// Mirage F1EE (INS variant). Writes waypoints on the INS panel in POS parameter, each one after the currently
/// selected waypoint, then switches the parameter selector to PP.
/// Sources: TheWay miragef1.js only (CoordinateConverter has no Mirage F1). TheWay knows only "Mirage-F1EE";
/// other F1 variants (CE/BE/M...) are not listed by either reference and are not mapped.
/// Device 1 = INS panel. No elevation entry.
/// </summary>
public sealed class MirageF1 : AircraftModuleBase
{
    const int INS = 1;
    const int PARAM = 3690, MODE = 3692, WAYPOINT = 3694, INSERT = 3711;
    const double MODE_NAV = 0.1, PARAM_POS = 0.0, PARAM_PP = 0.2, WAYPOINT_STEP = 0.111;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3697, ['1'] = 3698, ['2'] = 3699, ['3'] = 3700, ['4'] = 3701,
        ['5'] = 3702, ['6'] = 3703, ['7'] = 3704, ['8'] = 3705, ['9'] = 3706,
        ['N'] = 3699, ['W'] = 3701, ['E'] = 3703, ['S'] = 3705,
        ['\n'] = INSERT,
    };

    public override string Id => "miragef1";
    public override string DisplayName => "Mirage F1";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "Mirage-F1EE" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        CoordinateFormat = "DDM 1",
        Preconditions = new[]
        {
            "INS aligned (mode NAV and parameter POS are selected automatically)",
            "The selected waypoint must be the one BEFORE the first to write; points go to the following waypoints",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        s.Press(INS, MODE, 100, MODE_NAV, false).Press(INS, PARAM, 100, PARAM_POS, false);
        foreach (var p in plan.Points)
        {
            s.Press(INS, WAYPOINT, 100, WAYPOINT_STEP, false) // next waypoint
             .Type(INS, Keys, CoordFormat.LatHem(p.Lat) + CoordFormat.DdmDigits(p.Lat, true, 1) + "\n")
             .Type(INS, Keys, CoordFormat.LonHem(p.Lon) + CoordFormat.DdmDigits(p.Lon, false, 1) + "\n");
        }
        s.Press(INS, PARAM, 100, PARAM_PP, false);
    }
}
