using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// A-10C / A-10C II. Creates CDU mission points labelled "Mnn/NAME" in MGRS, with elevation, then makes the
/// first one the active steerpoint.
/// Sources: CoordinateConverter A10C.cs (sequence, MGRS entry, labels), TheWay a10.js (same CDU key codes).
/// Devices: CDU = 9, AAP = 22 (devices.lua). CDU keys: LSK L1 = 3001.. (Button_n = 3000 + n), AAP knobs 3001/3004.
/// Disagreements:
/// - TheWay creates new waypoints in L/L (DDM 3, no elevation) with the plain name; CC (followed here) enters
///   mission points in MGRS with elevation and a unique "Mnn/" label prefix (a label starting with a digit gets
///   mangled by the jet).
/// - CC reads the CDU to see whether L/L or MGRS entry is active and toggles it; we cannot read displays, so MGRS
///   entry mode is a precondition.
/// - Named CDU flight plans (FPM) are not entered: neither reference shows the key sequence.
/// </summary>
public sealed class A10C : AircraftModuleBase
{
    const int CDU = 9, AAP = 22;
    // CDU line select keys and function keys
    const int LSK_L2 = 3002, LSK_L3 = 3003, LSK_L4 = 3004, LSK_R1 = 3005, LSK_R3 = 3007, WP = 3011, CLR = 3058;
    // AAP rotaries (absolute position values = position / 10)
    const int AAP_STEERPT_KNOB = 3001, AAP_PAGE_KNOB = 3004;
    const double STEERPT_MISSION = 0.2, PAGE_OTHER = 0.0, PAGE_STEER = 0.2;
    const int LabelMax = 12;

    static readonly Dictionary<char, int> Keys = BuildKeys();

    static Dictionary<char, int> BuildKeys()
    {
        var d = new Dictionary<char, int>();
        for (char c = '1'; c <= '9'; c++) d[c] = 3015 + (c - '1');
        d['0'] = 3024; d['.'] = 3025; d[','] = 3025; d['/'] = 3026; d[' '] = 3057;
        for (char c = 'A'; c <= 'Z'; c++) d[c] = 3027 + (c - 'A');
        return d;
    }

    public override string Id => "a10c";
    public override string DisplayName => "A-10C Warthog";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "A-10C", "A-10C_2" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        PointNameMaxLength = 8, // 12-char CDU label minus the "Mnn/" prefix
        CoordinateFormat = "MGRS",
        Preconditions = new[]
        {
            "CDU powered and aligned; CDU waypoint coordinate entry set to MGRS (WAYPT page R4 toggles L/L / UTM)",
            "Points are created as mission points labelled Mnn/NAME (nn = order in the transfer); existing mission points with the same label are overwritten",
            "Waypoint numbers are assigned by the jet; the first point becomes the active steerpoint (STEER PT knob is set to MISSION)",
        },
    };

    public override List<KeyCmd> Build(EntryRequest request, string? seat)
    {
        var s = new Seq(request.ExtraDelayMs);
        int seq = 1;
        foreach (var plan in request.Plans)
        {
            if (plan.Points.Count == 0) continue;
            var labels = plan.Points.Select(p => Label(p.Name, seq++)).ToList();
            BuildPlan(s, plan, labels);
        }
        return s.ToList();
    }

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat) =>
        BuildPlan(s, plan, plan.Points.Select((p, i) => Label(p.Name, i + 1)).ToList());

    void BuildPlan(Seq s, FlightPlan plan, List<string> labels)
    {
        // CC readIsMGRSFromAircraft: clear scratchpad, page OTHER, steer pt MISSION, WP > WAYPOINT
        s.Press(CDU, CLR)
         .Press(AAP, AAP_PAGE_KNOB, 100, PAGE_OTHER, false)
         .Press(AAP, AAP_STEERPT_KNOB, 100, STEERPT_MISSION, false)
         .Press(CDU, WP)
         .Press(CDU, LSK_R1);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            var m = Mgrs.FromLatLon(p.Lat, p.Lon);
            // label -> R3 creates (or selects) the mission point with that label
            s.Type(CDU, Keys, labels[i]).Press(CDU, LSK_R3);
            // grid zone -> L3
            s.Type(CDU, Keys, $"{m.Zone:00}{m.Band}").Press(CDU, LSK_L3);
            // square + 5-digit easting/northing -> L4
            s.Type(CDU, Keys, m.Square + m.Easting.ToString("00000") + m.Northing.ToString("00000")).Press(CDU, LSK_L4);
            // elevation (feet) -> L2, pressed again for a negative value
            int ft = CoordFormat.FeetInt(p.ElevM);
            s.Type(CDU, Keys, Math.Abs(ft).ToString()).Press(CDU, LSK_L2);
            if (ft < 0) s.Press(CDU, LSK_L2);
        }

        // page STEER, select the first entered point as the steerpoint
        s.Press(AAP, AAP_PAGE_KNOB, 100, PAGE_STEER, false)
         .Type(CDU, Keys, labels[0])
         .Press(CDU, LSK_R1);
    }

    /// <summary>CC GetLabelForPoint: "M" + 2-digit id + "/" + name, max 12 typable characters.</summary>
    static string Label(string name, int id)
    {
        string prefix = "M" + id.ToString("00") + "/";
        string clean = new string((name ?? "").Trim().ToUpperInvariant().Where(Keys.ContainsKey).ToArray()).Trim();
        if (clean.Length == 0) return prefix[..^1];
        return prefix + (clean.Length <= LabelMax - prefix.Length ? clean : clean[..(LabelMax - prefix.Length)]);
    }
}
