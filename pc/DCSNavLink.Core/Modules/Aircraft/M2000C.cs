using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// Mirage 2000C. Writes waypoints via the PCN (INS panel), each one after the currently selected waypoint.
/// Sources: TheWay m2000.js only (CoordinateConverter M2000.cs is an unimplemented stub).
/// Device 9 = PCN. The meaning of 3110 / 3570 is not labelled in TheWay; they are replayed exactly.
/// Negative elevations are entered as 0 (TheWay's keypad map has no minus key).
/// </summary>
public sealed class M2000C : AircraftModuleBase
{
    const int PCN = 9;
    const int PARAM_SELECTOR = 3574;            // rotary, absolute value, no release
    const double PARAM_LATLON = 0.4, PARAM_ALT = 0.3;
    const int PREP = 3110, WAYPOINT_STEP = 3570; // TheWay: pressed once / twice before each point
    const int INS_ENTER = 3596;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['1'] = 3584, ['2'] = 3585, ['3'] = 3586, ['4'] = 3587, ['5'] = 3588,
        ['6'] = 3589, ['7'] = 3590, ['8'] = 3591, ['9'] = 3592, ['0'] = 3593,
        ['N'] = 3585, ['S'] = 3591, ['E'] = 3589, ['W'] = 3587,
        ['\n'] = INS_ENTER,
    };

    public override string Id => "m2000c";
    public override string DisplayName => "Mirage 2000C";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "M-2000C" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        CoordinateFormat = "DDM 3",
        Preconditions = new[]
        {
            "INS aligned and PCN powered",
            "The selected waypoint must be the one BEFORE the first to write; points go to the following waypoints",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        foreach (var p in plan.Points)
        {
            s.Press(PCN, PARAM_SELECTOR, 100, PARAM_LATLON, false)
             .Press(PCN, PREP)
             .PressN(2, PCN, WAYPOINT_STEP)
             .Type(PCN, Keys, "1")                                    // select latitude field
             .Type(PCN, Keys, CoordFormat.LatHem(p.Lat) + CoordFormat.DdmDigits(p.Lat, true, 3) + "\n")
             .Type(PCN, Keys, "3")                                    // select longitude field
             .Type(PCN, Keys, CoordFormat.LonHem(p.Lon) + CoordFormat.DdmDigits(p.Lon, false, 3) + "\n")
             .Press(PCN, PARAM_SELECTOR, 100, PARAM_ALT, false)
             .Type(PCN, Keys, "11")                                   // as TheWay: key 1 twice before altitude
             .Type(PCN, Keys, Math.Max(0, CoordFormat.FeetInt(p.ElevM)) + "\n");
        }
    }
}
