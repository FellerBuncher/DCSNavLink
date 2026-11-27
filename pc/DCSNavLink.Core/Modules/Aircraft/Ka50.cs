using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// Ka-50 Black Shark 2/3. Writes navigation waypoints 1-6 on the PVI-800 in ENT mode, numbered from StartIndex.
/// Sources: CoordinateConverter KA50.cs (sequence), TheWay ka50.js (same device/key codes and DDM 1 format).
/// Device 20 = PVI-800. Keys: 0/+ = 3001 .. 9 = 3010, WPT = 3011, ENT = 3018, mode knob = 3026.
/// Disagreement: TheWay presses WPT once before all points; CC (followed here) presses WPT before and after
/// each point. Neither enters elevation (the PVI has none). Fix points / airfields / NAV targets not exposed.
/// </summary>
public sealed class Ka50 : AircraftModuleBase
{
    const int PVI = 20;
    const int WPT = 3011, ENT = 3018, MODE_KNOB = 3026;
    const double MODE_ENT = 0.2, MODE_OPER = 0.3;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3001, ['1'] = 3002, ['2'] = 3003, ['3'] = 3004, ['4'] = 3005,
        ['5'] = 3006, ['6'] = 3007, ['7'] = 3008, ['8'] = 3009, ['9'] = 3010,
        // + for north/east, - for south/west
        ['N'] = 3001, ['E'] = 3001, ['S'] = 3002, ['W'] = 3002,
        ['\n'] = ENT,
    };

    public override string Id => "ka50";
    public override string DisplayName => "Ka-50 Black Shark";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "Ka-50", "Ka-50_3" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 6, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 6, DefaultStartIndex = 1,
        CoordinateFormat = "DDM 1",
        Preconditions = new[] { "PVI-800 powered (mode knob is set to ENT and back to OPER automatically)" },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        s.Press(PVI, MODE_KNOB, 100, MODE_ENT, false);
        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            string data = (start + i).ToString()
                + CoordFormat.LatHem(p.Lat) + CoordFormat.DdmDigits(p.Lat, true, 1)
                + CoordFormat.LonHem(p.Lon) + CoordFormat.DdmDigits(p.Lon, false, 1) + "\n";
            s.Press(PVI, WPT).Type(PVI, Keys, data, strict: true).Press(PVI, WPT);
        }
        s.Press(PVI, MODE_KNOB, 100, MODE_OPER, false);
    }
}
