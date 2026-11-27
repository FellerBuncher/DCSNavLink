using System.Globalization;
using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// CH-47F Chinook (block 1). Writes waypoints into the CDU waypoint database (IDX page) by number:
/// number + L1 selects the waypoint, "N4112.345E04112.345" + L1 sets the position, feet + L3 the elevation.
/// The flight plan (FPLN) itself is not built; use DIR or FPLN in the jet to fly the stored waypoints.
/// Sources:
///  - Sequence (CLR held, IDX, L6, L6, then per point: number L1, coordinates L1, elevation L3):
///    DCS-DTC CH47F uploader https://github.com/the-paid-actor/dcs-dtc/blob/master/dcs-dtc/New/Uploader/Aircrafts/CH47F/Systems/Waypoints.cs
///    (DDM with thousandths, default format of DCS-DTC; waypoint numbers 1-200, elevation up to 30000 ft).
///  - Key codes and devices: DCS-BIOS CH-47F.lua, pilot CDU = device 3 (CDU_RIGHT), copilot CDU = device 2
///    (CDU_LEFT), same codes on both. https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/CH-47F.lua
///    NOTE: DCS-DTC sends the same keys as device 37 with codes +100 (e.g. IDX 3164 vs 3064). The codes here
///    follow DCS-BIOS; if a DCS update breaks this, the DCS-DTC numbering is the alternative to try.
/// CLR is held 6x the base delay as DCS-DTC does (clears the whole scratchpad). Names are not entered.
/// </summary>
public sealed class CH47F : AircraftModuleBase
{
    const int CDU_PILOT = 3, CDU_COPILOT = 2;
    const int CLR = 3008, IDX = 3064, L1 = 3050, L3 = 3052, L6 = 3055;
    const int Delay = 150;

    static readonly Dictionary<char, int> Keys = BuildKeys();

    static Dictionary<char, int> BuildKeys()
    {
        var d = new Dictionary<char, int>();
        for (int i = 0; i <= 9; i++) d[(char)('0' + i)] = 3010 + i;
        for (int i = 0; i < 26; i++) d[(char)('A' + i)] = 3023 + i;
        d['.'] = 3020; d['/'] = 3021;
        return d;
    }

    public override string Id => "ch47f";
    public override string DisplayName => "CH-47F Chinook";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "CH-47Fbl1" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 200, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 200, DefaultStartIndex = 1,
        Seats = new[] { "pilot", "copilot" },
        CoordinateFormat = "DDM 3",
        Preconditions = new[]
        {
            "CDU powered and showing any page (the sequence starts with CLR and IDX)",
            "Uses the CDU of the selected seat (pilot = right CDU, copilot = left CDU)",
            "Existing waypoints with the same numbers are overwritten; the FPLN route is not changed",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        int cdu = string.Equals(seat, "copilot", StringComparison.OrdinalIgnoreCase) ? CDU_COPILOT : CDU_PILOT;

        s.Press(cdu, CLR, Delay * 6)
         .Press(cdu, IDX, Delay + Delay / 2)
         .Press(cdu, L6, Delay)
         .Press(cdu, L6, Delay);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            string coords = Ddm(p.Lat, true) + Ddm(p.Lon, false);
            int feet = Math.Clamp(CoordFormat.FeetInt(p.ElevM), 0, 30000);

            s.Type(cdu, Keys, (start + i).ToString(CultureInfo.InvariantCulture), Delay, strict: true)
             .Press(cdu, L1, Delay)
             .Type(cdu, Keys, coords, Delay, strict: true)
             .Press(cdu, L1, Delay)
             .Type(cdu, Keys, feet.ToString(CultureInfo.InvariantCulture), Delay, strict: true)
             .Press(cdu, L3, Delay);
        }
    }

    /// <summary>"N4112.345" / "E04112.345".</summary>
    static string Ddm(double v, bool isLat)
    {
        var d = CoordFormat.ToDdm(v, isLat, 3);
        return d.Hem + d.Deg.ToString(CultureInfo.InvariantCulture).PadLeft(isLat ? 2 : 3, '0')
             + d.MinWhole.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0') + "." + d.MinFrac;
    }
}
