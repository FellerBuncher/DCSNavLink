using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// JF-17 Thunder. Writes waypoints 1-29 on the UFCP DST page (DMS with 0.1"), numbered from StartIndex, then
/// reselects the first one.
/// Sources: CoordinateConverter JF17.cs only (TheWay has no JF-17).
/// Device 46 = UFCP. Keys from command_defs.lua: KEY_1_PFL = 3202 .. KEY_R4 = 3227 (see consts).
/// CC does not type the hemisphere (marked TODO there): the N/S and E/W already shown are kept.
/// 30-35 missile RPs, 36-39 pre-planned, 41-49 markpoints are not exposed.
/// </summary>
public sealed class JF17 : AircraftModuleBase
{
    const int UFCP = 46;
    const int KEY_R1 = 3206, KEY_DST = 3209, KEY_L2 = 3212, KEY_L3 = 3219, KEY_RTN = 3223, KEY_L4 = 3226, KEY_R4 = 3227;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['1'] = 3202, ['2'] = 3203, ['3'] = 3204, ['4'] = 3209, ['5'] = 3210,
        ['6'] = 3211, ['7'] = 3216, ['8'] = 3217, ['9'] = 3218, ['0'] = 3224,
    };

    public override string Id => "jf17";
    public override string DisplayName => "JF-17 Thunder";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "JF-17" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 29, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 29, DefaultStartIndex = 1,
        CoordinateFormat = "DMS 1",
        Preconditions = new[]
        {
            "UFCP powered (RTN twice + DST page is selected automatically)",
            "Hemisphere is not entered: points must be in the same N/S and E/W hemisphere the DST page already shows",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        // RTN twice (first may only leave data entry), DST page
        s.PressN(2, UFCP, KEY_RTN).Press(UFCP, KEY_DST);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            SelectPoint(s, start + i);
            s.Press(UFCP, KEY_L2).Type(UFCP, Keys, CoordFormat.DmsDigits(p.Lat, true, 1)).Press(UFCP, KEY_L2);
            s.Press(UFCP, KEY_L3).Type(UFCP, Keys, CoordFormat.DmsDigits(p.Lon, false, 1)).Press(UFCP, KEY_L3);
            int alt = (int)Math.Round(Math.Min(CoordFormat.MToFt(p.ElevM), 99999), MidpointRounding.AwayFromZero);
            s.Press(UFCP, KEY_R4).Type(UFCP, Keys, Math.Abs(alt).ToString().PadLeft(5, '0')).Press(UFCP, KEY_R4);
            if (alt < 0) s.Press(UFCP, KEY_L4); // toggles negative altitude
        }

        SelectPoint(s, start);
        s.Press(UFCP, KEY_RTN);
    }

    static void SelectPoint(Seq s, int id) =>
        s.Press(UFCP, KEY_R1).Type(UFCP, Keys, id.ToString().PadLeft(2, '0')).Press(UFCP, KEY_R1);
}
