using System.Globalization;
using System.Text;
using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// C-130J-30 Super Hercules (official DCS module, not the community "Hercules" mod). Defines named
/// waypoints in the CNI-MU waypoint data page: identifier (max 6 chars) L1, 8-digit MGRS L2, elevation
/// (ft) L3, store R6. The LEGS route is not built; fly the defined waypoints via DIR INTC or LEGS.
/// Sources:
///  - Sequence (CLR held, INDX, NEXT PAGE, R2, then per point: name L1, MGRS-8 L2, elevation L3, R6):
///    DCS-DTC C130 uploader https://github.com/the-paid-actor/dcs-dtc/blob/master/dcs-dtc/New/Uploader/Aircrafts/C130/Systems/Waypoints.cs
///    and C130Uploader.json (device 25, base delay 150 ms, CLR held 6x).
///  - Key codes, pilot CNI-MU device 25 / copilot device 26, identical codes: DCS-BIOS C-130J.lua
///    https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/C-130J.lua
///    (both sources agree on device 25 and every code used here).
/// Points without a usable name get "WPnn" (nn = position in the plan). Elevation is clamped to 0..30000 ft.
/// </summary>
public sealed class C130J : AircraftModuleBase
{
    const int CNI_PILOT = 25, CNI_COPILOT = 26;
    const int L1 = 3001, L2 = 3002, L3 = 3003, R2 = 3008, R6 = 3012;
    const int INDX = 3016, CLR = 3029, NEXT_PAGE = 3026;
    const int Delay = 150;
    const int NameMax = 6;

    static readonly Dictionary<char, int> Keys = BuildKeys();

    static Dictionary<char, int> BuildKeys()
    {
        var d = new Dictionary<char, int>();
        for (int i = 0; i <= 9; i++) d[(char)('0' + i)] = 3030 + i;
        for (int i = 0; i < 26; i++) d[(char)('A' + i)] = 3042 + i;
        d['.'] = 3040; d['/'] = 3068;
        return d;
    }

    public override string Id => "c130j";
    public override string DisplayName => "C-130J-30 Super Hercules";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "C-130J-30" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 200, SupportsStartIndex = false,
        PointNameMaxLength = NameMax,
        Seats = new[] { "pilot", "copilot" },
        CoordinateFormat = "MGRS 8",
        Preconditions = new[]
        {
            "CNI-MU powered (the sequence starts with CLR and INDX)",
            "Waypoint names: A-Z and 0-9, max 6 characters, must be unique in the CNI database",
            "Defines waypoints only; the LEGS route is not changed",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        int cni = string.Equals(seat, "copilot", StringComparison.OrdinalIgnoreCase) ? CNI_COPILOT : CNI_PILOT;

        s.Press(cni, CLR, Delay * 6)
         .Press(cni, INDX, Delay)
         .Press(cni, NEXT_PAGE, Delay)
         .Press(cni, R2, Delay);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            string name = CleanName(p.Name);
            if (name.Length == 0) name = "WP" + (i + 1).ToString("00", CultureInfo.InvariantCulture);
            string mgrs = Mgrs.FromLatLon(p.Lat, p.Lon).Format(4, false);
            int feet = Math.Clamp(CoordFormat.FeetInt(p.ElevM), 0, 30000);

            s.Type(cni, Keys, name, Delay, strict: true)
             .Press(cni, L1, Delay)
             .Type(cni, Keys, mgrs, Delay, strict: true)
             .Press(cni, L2, Delay)
             .Type(cni, Keys, feet.ToString(CultureInfo.InvariantCulture), Delay, strict: true)
             .Press(cni, L3, Delay)
             .Press(cni, R6, Delay * 2);
        }
    }

    static string CleanName(string? raw)
    {
        var sb = new StringBuilder();
        foreach (char c in (raw ?? "").ToUpperInvariant())
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
            {
                sb.Append(c);
                if (sb.Length == NameMax) break;
            }
        return sb.ToString();
    }
}
