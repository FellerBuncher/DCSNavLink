using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// AV-8B Harrier II N/A. Writes waypoints via left MFCD EHSD &gt; DATA, UFC keypad and ODU, each one after the
/// currently selected waypoint.
/// Sources: TheWay av8b.js only (CoordinateConverter AV8B.cs is an unimplemented stub).
/// Devices (as TheWay): 12 = nav master mode button, 23 = UFC, 24 = ODU, 26 = left MFCD.
/// Notes: TheWay's "increment waypoint" step presses UFC 3312 twice then ENT; 3312 is also its digit-9 key.
/// Negative elevations are entered as 0 (TheWay's keypad map has no minus key).
/// </summary>
public sealed class AV8B : AircraftModuleBase
{
    const int NAV_MODE_DEV = 12, UFC = 23, ODU = 24, MFCD_L = 26;
    const int NAV_MODE = 3282;
    const int MFCD_MENU = 3217, MFCD_EHSD_DATA = 3201; // same OSB selects EHSD from menu, then DATA, then deselects DATA
    const int UFC_INCREMENT = 3312, UFC_ENT = 3314;
    const int ODU_SELECT_MODE = 3250, ODU_2 = 3251, ODU_3 = 3252;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['1'] = 3302, ['2'] = 3303, ['3'] = 3304, ['4'] = 3306, ['5'] = 3307,
        ['6'] = 3308, ['7'] = 3310, ['8'] = 3311, ['9'] = 3312, ['0'] = 3315,
        // hemispheres on the digit keys that carry the letter
        ['N'] = 3303, ['S'] = 3311, ['E'] = 3308, ['W'] = 3306,
        ['\n'] = UFC_ENT,
    };

    public override string Id => "av8b";
    public override string DisplayName => "AV-8B Harrier";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "AV8BNA" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        CoordinateFormat = "DMS",
        Preconditions = new[]
        {
            "Left MFCD on its main menu page (EHSD > DATA is selected automatically)",
            "The selected waypoint must be the one BEFORE the first to write (e.g. WP 0 to write from 1); points go to the following waypoints",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        s.Press(NAV_MODE_DEV, NAV_MODE)
         .Press(MFCD_L, MFCD_MENU)
         .Press(MFCD_L, MFCD_EHSD_DATA)   // EHSD
         .Press(MFCD_L, MFCD_EHSD_DATA);  // DATA

        foreach (var p in plan.Points)
        {
            s.PressN(2, UFC, UFC_INCREMENT).Press(UFC, UFC_ENT) // next waypoint
             .Press(ODU, ODU_2)                                  // position
             .Type(UFC, Keys, CoordFormat.LatHem(p.Lat) + CoordFormat.DmsDigits(p.Lat, true) + "\n")
             .Type(UFC, Keys, CoordFormat.LonHem(p.Lon) + CoordFormat.DmsDigits(p.Lon, false) + "\n")
             .Press(ODU, ODU_3)                                  // elevation
             .Type(UFC, Keys, Math.Max(0, CoordFormat.FeetInt(p.ElevM)) + "\n")
             .Press(ODU, ODU_SELECT_MODE);                       // back to selection mode
        }

        s.Press(MFCD_L, MFCD_EHSD_DATA); // deselect DATA
    }
}
