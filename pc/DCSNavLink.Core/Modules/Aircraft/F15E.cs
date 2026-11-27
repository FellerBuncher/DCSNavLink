using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// F-15E Strike Eagle (pilot or WSO UFC). Writes steerpoints "nA"/"nB" on the UFC steerpoint page, numbered
/// consecutively from StartIndex, into route A or B, then reselects the first one.
/// Sources: TheWay f15e.js only (CoordinateConverter F15E.cs is an unimplemented stub).
/// Devices: pilot UFC = 56, WSO UFC = 57.
/// TheWay always starts at steerpoint 1; StartIndex uses the same mechanism (the number is typed into the
/// scratchpad before "shift + route letter"). Route C is not supported by either reference.
/// Negative elevations are entered as 0 (TheWay's keypad map has no minus key).
/// </summary>
public sealed class F15E : AircraftModuleBase
{
    const int PILOT_UFC = 56, WSO_UFC = 57;
    const int PB1 = 3001, PB2 = 3002, PB3 = 3003, PB7 = 3007, PB10 = 3010;
    const int SHIFT = 3033, CLR = 3035, MENU = 3038;
    // shifted letters on the digit keys
    const int KEY_A = 3020, KEY_B = 3022, KEY_N = 3021, KEY_S = 3031, KEY_E = 3027, KEY_W = 3025;

    static readonly Dictionary<char, int> Digits = new()
    {
        ['0'] = 3036, ['1'] = 3020, ['2'] = 3021, ['3'] = 3022, ['4'] = 3025,
        ['5'] = 3026, ['6'] = 3027, ['7'] = 3030, ['8'] = 3031, ['9'] = 3032,
    };

    public override string Id => "f15e";
    public override string DisplayName => "F-15E Strike Eagle";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "F-15ESE" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 0, DefaultStartIndex = 1,
        Routes = new[] { "A", "B" },
        Seats = new[] { "pilot", "wso" },
        CoordinateFormat = "DDM 3",
        Preconditions = new[]
        {
            "UFC of your seat powered and not in a data-entry sub-menu (it is cleared and set to MENU automatically)",
            "Existing steerpoints with the same number in the chosen route are overwritten",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        int ufc = string.Equals(seat, "wso", StringComparison.OrdinalIgnoreCase) ? WSO_UFC : PILOT_UFC;
        string route = string.IsNullOrWhiteSpace(plan.Route) ? "A" : plan.Route.Trim().ToUpperInvariant();
        int routeKey = route switch
        {
            "A" => KEY_A,
            "B" => KEY_B,
            _ => throw new InvalidOperationException($"F-15E: route '{plan.Route}' not supported (A or B)"),
        };

        // clear scratchpad, MENU, shift+B, PB10 twice (TheWay setup)
        s.PressN(3, ufc, CLR).Press(ufc, MENU).Press(ufc, SHIFT).Press(ufc, KEY_B).PressN(2, ufc, PB10);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            // steerpoint number + route letter -> PB1
            s.Type(ufc, Digits, (start + i).ToString()).Press(ufc, SHIFT).Press(ufc, routeKey).Press(ufc, PB1);
            // latitude -> PB2
            s.Press(ufc, SHIFT).Press(ufc, p.Lat >= 0 ? KEY_N : KEY_S)
             .Type(ufc, Digits, CoordFormat.DdmDigits(p.Lat, true, 3)).Press(ufc, PB2);
            // longitude -> PB3
            s.Press(ufc, SHIFT).Press(ufc, p.Lon >= 0 ? KEY_E : KEY_W)
             .Type(ufc, Digits, CoordFormat.DdmDigits(p.Lon, false, 3)).Press(ufc, PB3);
            // elevation -> PB7
            s.Type(ufc, Digits, Math.Max(0, CoordFormat.FeetInt(p.ElevM)).ToString()).Press(ufc, PB7);
        }

        // MENU, reselect the first steerpoint of the plan
        s.Press(ufc, MENU).Type(ufc, Digits, start.ToString()).Press(ufc, SHIFT).Press(ufc, routeKey).Press(ufc, PB10);
    }
}
