using System.Globalization;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// F-14A / F-14B Tomcat (Heatblur), RIO Computer Address Panel (CAP), TAC DATA category.
/// The AWG-9/CSDC stores exactly three waypoints (WP1-3) plus single named points: FIX PT, IP, SURF TGT,
/// HOME BASE, DEF PT, HOST AREA. Route "WP" (default) writes WP1-3 from StartIndex; any other route
/// writes the one point of that name.
/// Not for the F-14B(U) ("F-14BU"): its CAP no longer takes nav entries, the CDNU does.
/// Sources:
///  - Key codes, device 24 (CAP): DCS-BIOS F-14.lua
///    https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/F-14.lua
///  - Sequence (category TAC DATA, hook button, CLEAR, LAT/LONG + N+E/S-W + digits + ENTER, ALT + feet + ENTER):
///    DCSWaypointEditor TomcatDriver https://github.com/Santi871/DCSWaypointEditor/blob/master/src/drivers.py
///    and its maintained fork (ALT key fix, CLEAR before entry) https://github.com/atcz/DCSWaypointEditor/blob/master/src/drivers.py
///  - TAC DATA button matrix (WAY PT 1-3, FIX PT, IP | HOME BASE, DEF PT, HOST AREA, SURF TGT, PT TO PT) and
///    "press LAT, LONG or ALT followed by the numbers, then ENTER": Heatblur F-14 manual, Navigation System
///    https://f14.manuals.heatblur.se/f14ab/systems/nav_com/nav_sys.html
/// Coordinate format follows both editor versions: degrees, minutes, tens of seconds (DDMMS / DDDMMS; DCSWaypointEditor
/// truncates seconds to tens, we round with carry). No other tool supports the legacy CAP (DCS-DTC and JAFDTC do not,
/// TheWay lists the F-14 types as unsupported) and the Heatblur manual (github Heatblur-Simulations/f-14-manual,
/// radar/interface.md + nav_com/nav_sys.md) gives the LAT/LONG/ALT prefix keys but not the digit layout, so the
/// "tens of seconds vs tenths of a minute" question stays open; the difference is at most ~4 arc seconds (~120 m).
/// Codes re-verified against DCS-BIOS F-14.lua (GPL-3): CAP = device 24, category 3530 (6 pos, step 0.2, TAC DATA = 0.6),
/// buttons 1-10 = 3518-3527, CLEAR 3531, S-W 3532, N+E 3533, ENTER 3534, digits 0-9 = 3535-3544.
/// Seat: the CAP is a RIO control. Export Lua performClickableAction is not tied to the seat the player sits in (DCS-BIOS
/// exposes RIO controls to every client; DCS-DTC triggers its F-14B(U) RIO CDNU upload from the pilot's HSD TEST
/// button), so single-player entry from the front seat with Jester is expected to work. No source confirms it for a
/// multiplayer jet with a human RIO, where inputs from the pilot's client may not be synchronised - let the RIO run it.
/// DCS types: F-14A-95-GR, F-14A-135-GR, F-14A-135-GR-Early, F-14B (DCS-BIOS AircraftList / F-14.lua, TheWay).
/// Delays: DCSWaypointEditor holds each key 200 ms and waits 200 ms (N+E / S-W held 500 ms); we hold 200-300 ms.
/// </summary>
public sealed class F14AB : AircraftModuleBase
{
    const int CAP = 24;
    const int CATEGORY = 3530;      // multiposition, 6 positions, step 0.2: BIT, SPL, NAV, TAC DATA, D/L, TGT DATA
    const double TAC_DATA = 0.6;
    const int CLEAR = 3531, SW = 3532, NE = 3533, ENTER = 3534;
    const int LAT = 3536, LONG = 3541, ALT = 3539;   // prefix keys share the digit keys 1, 6, 4
    const int KeyMs = 200;

    // MESSAGE buttons 1-10 (left column 1-5 top to bottom, right column 6-10)
    static readonly int[] MsgBtn = { 3518, 3519, 3520, 3521, 3522, 3523, 3524, 3525, 3526, 3527 };

    static readonly Dictionary<string, int> NamedPoints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["FP"] = 4, ["IP"] = 5, ["HB"] = 6, ["DP"] = 7, ["HA"] = 8, ["ST"] = 9,
    };

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3535, ['1'] = 3536, ['2'] = 3537, ['3'] = 3538, ['4'] = 3539,
        ['5'] = 3540, ['6'] = 3541, ['7'] = 3542, ['8'] = 3543, ['9'] = 3544,
    };

    public override string Id => "f14";
    public override string DisplayName => "F-14A/B Tomcat (RIO CAP)";
    public override IReadOnlyList<string> DcsTypes { get; } = new[]
    {
        "F-14B", "F-14A-135-GR", "F-14A-135-GR-Early", "F-14A-95-GR",
    };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 3, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 3, DefaultStartIndex = 1,
        Routes = new[] { "WP", "FP", "IP", "ST", "HB", "DP", "HA" },
        RouteMaxPoints = new Dictionary<string, int> { ["WP"] = 3, ["FP"] = 1, ["IP"] = 1, ["ST"] = 1, ["HB"] = 1, ["DP"] = 1, ["HA"] = 1 },
        CoordinateFormat = "DMS (tens of seconds)",
        Preconditions = new[]
        {
            "Single player: either seat should work (the RIO CAP is driven directly; front seat unverified). Multiplayer with a human RIO: let the RIO run the entry",
            "Route WP = waypoints 1-3; FP/IP/ST/HB/DP/HA = fix point, IP, surface target, home base, defended point, hostile area (one point each)",
            "CAP CATEGORY is turned to TAC DATA by the sequence; elevation is entered as ALT in feet",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        string route = string.IsNullOrWhiteSpace(plan.Route) ? "WP" : plan.Route.Trim();
        var buttons = new List<int>();
        if (route.Equals("WP", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < plan.Points.Count; i++) buttons.Add(MsgBtn[start - 1 + i]);
        }
        else if (NamedPoints.TryGetValue(route, out int btn))
        {
            if (plan.Points.Count != 1)
                throw new InvalidOperationException($"{DisplayName}: route {route} holds exactly one point, plan '{plan.Name}' has {plan.Points.Count}");
            buttons.Add(MsgBtn[btn - 1]);
        }
        else throw new InvalidOperationException($"{DisplayName}: unknown route '{route}'");

        s.Press(CAP, CATEGORY, 300, TAC_DATA, false);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            s.Press(CAP, buttons[i], 300)            // hook the point
             .Press(CAP, CLEAR, 200)
             .Press(CAP, LAT, 200)
             .Press(CAP, p.Lat >= 0 ? NE : SW, 500)
             .Type(CAP, Keys, TensOfSeconds(p.Lat, 2), KeyMs, strict: true)
             .Press(CAP, ENTER, 300)
             .Press(CAP, LONG, 200)
             .Press(CAP, p.Lon >= 0 ? NE : SW, 500)
             .Type(CAP, Keys, TensOfSeconds(p.Lon, 3), KeyMs, strict: true)
             .Press(CAP, ENTER, 300)
             .Press(CAP, ALT, 200)
             .Type(CAP, Keys, Math.Max(0, Geo.CoordFormat.FeetInt(p.ElevM)).ToString(CultureInfo.InvariantCulture), KeyMs, strict: true)
             .Press(CAP, ENTER, 300);
        }
        s.Press(CAP, CLEAR, 200);
    }

    /// <summary>Degrees, minutes, tens of seconds, rounded with carry: 41°12'47" -> "41125".</summary>
    static string TensOfSeconds(double value, int degDigits)
    {
        long units = (long)Math.Round(Math.Abs(value) * 360.0, MidpointRounding.AwayFromZero); // 10" units
        long deg = units / 360, min = units % 360 / 6, tens = units % 6;
        return deg.ToString(CultureInfo.InvariantCulture).PadLeft(degDigits, '0')
             + min.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0')
             + tens.ToString(CultureInfo.InvariantCulture);
    }
}
