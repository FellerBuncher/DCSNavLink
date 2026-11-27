using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// A-29B Super Tucano (community mod). Writes waypoints on the UFCP WPT page (GEO subformat):
/// per point JOY LEFT (main format), key 4 (WPT page: cursor on FYT/WPT number, FYT mode), JOY RIGHT (switch to
/// WP mode so the active fly-to waypoint is not changed), 2-digit waypoint number, JOY DOWN (cursor to LAT),
/// latitude DDMMmm, longitude DDDMMmm, elevation in feet (+ ENTR when shorter than 5 characters).
/// Plan = block of consecutive waypoints starting at StartIndex (0-99).
/// Confidence: medium (mod source, not tested in DCS).
/// Sources (all from the public mod source, release 0.8.0, https://github.com/luizrenault/a-29b-community/tree/0.8.0):
///  - Device ids: Cockpit/Scripts/devices.lua (counter order: UFCP is the 22nd device).
///  - Command codes: Cockpit/Scripts/command_defs.lua (device_commands start at 3000, counter order:
///    UFCP_1..9 = 3305-3313, UFCP_0 = 3314, UFCP_ENTR = 3318, UFCP_JOY_RIGHT/LEFT/UP/DOWN = 3331-3334);
///    Cockpit/Scripts/clickabledata.lua binds them to the UFCP device as default buttons.
///  - Sequence: Cockpit/Scripts/Systems/UFCP/main.lua (main format: key 4 -> WPT, sel 0, FYT mode),
///    Systems/ufcp.lua (JOY LEFT -> main format from any format, clears the edit),
///    Systems/UFCP/wpt.lua (field order NUM/LAT/LON/ELEV/TOFT, auto-advance after LAT, LON and ELEV,
///    LAT/LON 11-character fields filled by 6/7 digits with hemisphere AUTO, ELEV first "0" = minus sign,
///    a new waypoint is stored only once LAT, LON and ELEV are all valid),
///    Systems/UFCP/nav.lua (hemisphere zone AUTO with N/E is the default),
///    Systems/CMFD/nav.lua (waypoint store, 100 slots 0-99).
/// DCS-BIOS discrepancy: DCS-BIOS A-29B.lua (https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/A-29B.lua)
/// puts the UFCP on device 20 with every code one higher (UFCP_1 = 3306, JOY_L = 3333). That matches no released
/// devices.lua/command_defs.lua (0.5.3b has UFCP = 23, 0.6.0b and 0.8.0 have 22, all with UFCP_1 = 3305), so the
/// mod source is used.
/// Code-derived detail: after the 2-digit number the WPT page calls its own JOY DOWN while the edit cursor is still
/// non-zero, which wpt.lua ignores, so the cursor stays on the number and one explicit JOY DOWN reaches LAT.
/// TOFT is never touched (an ENTR on an empty TOFT field would write 00:00:00).
/// </summary>
public sealed class A29B : AircraftModuleBase
{
    const int UFCP = 22;
    const int ENTR = 3318, JOY_RIGHT = 3331, JOY_LEFT = 3332, JOY_DOWN = 3334;
    const int KEY_WPT = 3308; // UFCP 4 on the main format
    const int MaxElevFt = 40000, MinElevFt = -1500; // wpt.lua ufcp_wpt_elev_validate limits
    const int ElevField = 5; // ELEV field length (wpt.lua GEO_FIELD_INFO)

    static readonly Dictionary<char, int> Keys = new()
    {
        ['1'] = 3305, ['2'] = 3306, ['3'] = 3307, ['4'] = 3308, ['5'] = 3309,
        ['6'] = 3310, ['7'] = 3311, ['8'] = 3312, ['9'] = 3313, ['0'] = 3314,
        ['\n'] = ENTR,
    };

    public override string Id => "a29b";
    public override string DisplayName => "A-29B Super Tucano (mod)";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "A-29B" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 100, SupportsStartIndex = true, MinIndex = 0, MaxIndex = 99, DefaultStartIndex = 1,
        PointBounds = new GeoBounds(0, 90, 0, 180, "UFCP hemisphere zone AUTO (default N/E): northern and eastern hemisphere only"),
        CoordinateFormat = "DDM 2",
        Preconditions = new[]
        {
            "UFCP powered (avionics on, UFC BRT knob not at OFF); front cockpit",
            "WPT page in GEO subformat (default; switch back from UTM if you used it)",
            "NAV MISC hemisphere zone on AUTO with N and E (default)",
            "Overwrites waypoints StartIndex onwards; the active fly-to waypoint is not changed",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            int wp = start + i;
            // main format -> WPT page (cursor on number, FYT mode) -> WP mode -> waypoint number
            s.Press(UFCP, JOY_LEFT, 200)
             .Press(UFCP, KEY_WPT, 200)
             .Press(UFCP, JOY_RIGHT, 200)
             .Type(UFCP, Keys, wp.ToString("00"), 100, strict: true)
             .Wait(500) // the page loads the stored waypoint from the CMFD over a few frames
             .Press(UFCP, JOY_DOWN, 200);

            // LAT and LON complete themselves at 11 characters and move the cursor on
            s.Type(UFCP, Keys, CoordFormat.DdmDigits(p.Lat, true, 2), 100, strict: true)
             .Type(UFCP, Keys, CoordFormat.DdmDigits(p.Lon, false, 2), 100, strict: true);

            int ft = Math.Clamp(CoordFormat.FeetInt(p.ElevM), MinElevFt, MaxElevFt);
            string elev = ft > 0 ? ft.ToString() : "0" + Math.Abs(ft); // a leading "0" is the minus sign
            if (elev.Length < ElevField) elev += "\n";
            s.Type(UFCP, Keys, elev, 100, strict: true)
             .Wait(300);
        }
        s.Press(UFCP, JOY_LEFT, 200);
    }
}
