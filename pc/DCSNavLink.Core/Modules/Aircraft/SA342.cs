using System.Globalization;
using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// SA342 Gazelle (all variants). Writes "Buts" (waypoints 1-9) into the NADIR Doppler navigation computer
/// in GEO (lat/long) format, degrees + minutes + tenths of a minute. No elevation or names.
/// Per point: waypoint digit, ENT, EFF xN (erase line 1), hemisphere key (2 = N, 8 = S), lat digits,
/// down arrow, EFF xN (erase line 2), hemisphere key (6 = E, 4 = W), long digits, ENT.
/// Sources:
///  - Key codes, device 22 (NADIR keypad 0-9 = 3009-3018, ENT 3004, down arrow 3008, EFF 3023):
///    DCS-BIOS SA342.lua https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/SA342.lua
///  - Sequence: Chuck's Guides SA-342 Gazelle, Part 16 "2.4 Navigation Tutorial 2: How to Create &amp; Track a
///    But" (e.g. 41°55.9'N -> N/2 then "41559", 41°52.5'E -> E/6 then "41525") https://chucksguides.com/aircraft/dcs/sa-342
/// Longitude degrees are typed without leading zeros exactly like the guide's example. Confidence: medium
/// (one guide; no open-source tool automates the NADIR). The erase count is generous (extra EFF on an
/// empty line is assumed harmless).
/// </summary>
public sealed class SA342 : AircraftModuleBase
{
    const int NADIR = 22;
    const int ENT = 3004, DOWN = 3008, EFF = 3023;
    const int ErasePresses = 10;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3009, ['1'] = 3010, ['2'] = 3011, ['3'] = 3012, ['4'] = 3013,
        ['5'] = 3014, ['6'] = 3015, ['7'] = 3016, ['8'] = 3017, ['9'] = 3018,
        // hemispheres share the digit keys
        ['N'] = 3011, ['S'] = 3017, ['E'] = 3015, ['W'] = 3013,
    };

    public override string Id => "sa342";
    public override string DisplayName => "SA342 Gazelle (NADIR)";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "SA342M", "SA342L", "SA342Mistral", "SA342Minigun" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 9, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 9, DefaultStartIndex = 1,
        CoordinateFormat = "DDM 1",
        Preconditions = new[]
        {
            "NADIR aligned and mode on TERRE (or MER)",
            "NADIR parameter knob on BUT, display in GEO (not UTM)",
            "Pilot seat",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            var lat = CoordFormat.ToDdm(p.Lat, true, 1);
            var lon = CoordFormat.ToDdm(p.Lon, false, 1);
            string latDigits = lat.Deg.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0') + Min(lat);
            string lonDigits = lon.Deg.ToString(CultureInfo.InvariantCulture) + Min(lon);

            s.Type(NADIR, Keys, (start + i).ToString(CultureInfo.InvariantCulture), 150, strict: true)
             .Press(NADIR, ENT, 300)
             .PressN(ErasePresses, NADIR, EFF, 80)
             .Type(NADIR, Keys, lat.Hem + latDigits, 120, strict: true)
             .Press(NADIR, DOWN, 200)
             .PressN(ErasePresses, NADIR, EFF, 80)
             .Type(NADIR, Keys, lon.Hem + lonDigits, 120, strict: true)
             .Press(NADIR, ENT, 300);
        }
    }

    static string Min(Ddm d) => d.MinWhole.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0') + d.MinFrac;
}
