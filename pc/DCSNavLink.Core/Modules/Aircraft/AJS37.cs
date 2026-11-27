using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// AJS-37 Viggen (Heatblur). Writes waypoints into the CK37 computer through the data panel keypad in
/// REF/LOLA input mode: twelve digits (longitude DDMMSS first, then latitude DDMMSS), then the waypoint
/// button. Route "B" (default) = B1-B9 from StartIndex; route "BX" = markpoints BX1-BX9 (BX button, then
/// the digit). No elevation or names. The CK37 takes no hemisphere and only two longitude degree digits,
/// so only N latitude / 0-99° E longitude is accepted (Caucasus, Syria, Persian Gulf, Kola, Sinai...).
/// Sources:
///  - Key codes, device 12 (keypad 0-9 = 3020-3029, B1-B9 = 3011-3019, BX = 3010): DCS-BIOS AJS37.lua
///    https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/AJS37.lua
///  - Sequence: Chuck's Guides AJS-37 (Part 10 CK37 REF/LOLA INPUT "DDMMSS B1 to B9", "DDMMSS BX + Y";
///    Part 16 4.2.1 manual flight plan creation, e.g. 42°51'08"N 41°08'35"E -> 410835425108, press B1)
///    https://chucksguides.com/aircraft/dcs/ajs-37
///  - REF/LOLA, longitude-before-latitude order: https://wiki.hoggitworld.com/view/AJS-37
/// The data selector and IN/UT switch are left to the pilot (their positions are not documented as values).
/// </summary>
public sealed class AJS37 : AircraftModuleBase
{
    const int NAV = 12;
    const int BX = 3010;
    static readonly int[] B = { 3011, 3012, 3013, 3014, 3015, 3016, 3017, 3018, 3019 };

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3020, ['1'] = 3021, ['2'] = 3022, ['3'] = 3023, ['4'] = 3024,
        ['5'] = 3025, ['6'] = 3026, ['7'] = 3027, ['8'] = 3028, ['9'] = 3029,
    };

    public override string Id => "ajs37";
    public override string DisplayName => "AJS-37 Viggen";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "AJS37" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 9, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 9, DefaultStartIndex = 1,
        Routes = new[] { "B", "BX" },
        PointBounds = new GeoBounds(0, 90, 0, 100, "CK37 has no hemisphere entry: northern hemisphere, 0-99° East only"),
        CoordinateFormat = "DMS (LO then LA)",
        Preconditions = new[]
        {
            "Data selector (DATA) on REF/LOLA and IN/UT switch on IN; set them back to AKT POS / UT afterwards",
            "Route B = waypoints B1-B9, route BX = markpoints BX1-BX9",
            "Northern hemisphere and 0-99° East only (the CK37 has no hemisphere entry)",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        string route = string.IsNullOrWhiteSpace(plan.Route) ? "B" : plan.Route.Trim().ToUpperInvariant();
        if (route != "B" && route != "BX") throw new InvalidOperationException($"{DisplayName}: unknown route '{plan.Route}' (use B or BX)");

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            if (p.Lat < 0 || p.Lon < 0 || p.Lon >= 100)
                throw new InvalidOperationException($"{DisplayName}: point '{p.Name}' is outside N / 0-99°E, which the CK37 cannot take");
            int n = start + i;
            string digits = CoordFormat.DmsDigits(p.Lon, false, 0, 2) + CoordFormat.DmsDigits(p.Lat, true, 0, 2);
            if (digits.Length != 12) throw new InvalidOperationException($"{DisplayName}: point '{p.Name}' does not fit 12 digits");

            s.Type(NAV, Keys, digits, 120, strict: true);
            if (route == "B") s.Press(NAV, B[n - 1], 250);
            else s.Press(NAV, BX, 200).Press(NAV, Keys[(char)('0' + n)], 250);
        }
    }
}
