using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// AH-64D Apache (pilot or CPG seat). Adds waypoints (ident WP) on the right MPD TSD &gt; POINT page via the
/// keyboard unit, in MGRS with elevation. The jet assigns the next free waypoint number.
/// Sources: CoordinateConverter AH64.cs (sequence, MGRS, double-press timing, seat by SEAT param),
/// TheWay ah64.js (same device/key codes, seat devices).
/// Devices: PLT KU = 29, CPG KU = 30, PLT RMFD = 43, CPG RMFD = 45 (devices.lua).
/// Disagreements:
/// - TheWay enters L/L (DDM 2 decimals) and accepts the default ident with ENT; CC (followed here) types ident
///   "WP" and enters a 4-digit (10 m) MGRS. MGRS digits are truncated (standard MGRS) where CC rounds.
/// - CC skips points already in the aircraft and stops at 50 points by reading the TSD; we cannot read displays.
/// - No route entry: neither reference adds points to a TSD route.
/// </summary>
public sealed class AH64D : AircraftModuleBase
{
    const int PLT_KU = 29, CPG_KU = 30, PLT_RMFD = 43, CPG_RMFD = 45;
    // KU keys
    const int KU_CLR = 3001, KU_ENT = 3006;
    // MPD buttons
    const int MFD_B6_POINT = 3013, MFD_L1_IDENT = 3024, MFD_L2_ADD = 3023, MFD_L3_WPT = 3022, MFD_TSD = 3029;

    static readonly Dictionary<char, int> Keys = BuildKeys();

    static Dictionary<char, int> BuildKeys()
    {
        var d = new Dictionary<char, int>();
        for (char c = 'A'; c <= 'Z'; c++) d[c] = 3007 + (c - 'A');
        for (char c = '1'; c <= '9'; c++) d[c] = 3033 + (c - '1');
        d['0'] = 3043; d['.'] = 3042; d[','] = 3042; d['/'] = 3045; d['+'] = 3046; d['-'] = 3047; d[' '] = 3003;
        d['\n'] = KU_ENT;
        return d;
    }

    public override string Id => "ah64d";
    public override string DisplayName => "AH-64D Apache";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "AH-64D_BLK_II" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 50, SupportsStartIndex = false, DefaultStartIndex = 1,
        PointNameMaxLength = 3,
        Seats = new[] { "pilot", "cpg" },
        CoordinateFormat = "MGRS 4",
        Preconditions = new[]
        {
            "Right MPD of your seat powered (TSD > POINT is selected automatically)",
            "Points are added as new waypoints (ident WP) to the next free number; waypoints + hazards share 50 slots",
            "Points are not added to a route; build the route on TSD > RTE",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        bool cpg = string.Equals(seat, "cpg", StringComparison.OrdinalIgnoreCase);
        int ku = cpg ? CPG_KU : PLT_KU, mfd = cpg ? CPG_RMFD : PLT_RMFD;

        s.Press(mfd, MFD_TSD).Press(mfd, MFD_B6_POINT).Press(ku, KU_CLR);

        foreach (var p in plan.Points)
        {
            s.Press(mfd, MFD_L2_ADD).Press(mfd, MFD_L3_WPT).Press(mfd, MFD_L1_IDENT);
            KuText(s, ku, "WP\n", false);
            string free = (p.Name ?? "").Trim().ToUpperInvariant();
            KuText(s, ku, (free.Length <= 3 ? free : free[..3]) + "\n", false);
            KuText(s, ku, Mgrs.FromLatLon(p.Lat, p.Lon).Format(4, false) + "\n", true);
            KuText(s, ku, CoordFormat.FeetInt(p.ElevM) + "\n", true);
        }

        s.Press(mfd, MFD_TSD);
    }

    /// <summary>CC GetCommandsForKUText: optional CLR, then keys; a key followed by the same key waits 250 ms.</summary>
    static void KuText(Seq s, int ku, string text, bool clearFirst)
    {
        if (clearFirst) s.Press(ku, KU_CLR);
        var codes = text.ToUpperInvariant().Where(Keys.ContainsKey).Select(c => Keys[c]).ToList();
        for (int i = 0; i < codes.Count; i++)
            s.Press(ku, codes[i], i + 1 < codes.Count && codes[i + 1] == codes[i] ? 250 : 100);
    }
}
