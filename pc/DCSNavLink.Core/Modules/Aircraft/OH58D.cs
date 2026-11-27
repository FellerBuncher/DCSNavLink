using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// OH-58D Kiowa Warrior. Adds waypoints at the end of the waypoint list via MFD NAV SETUP and the MFK keyboard,
/// in 4-digit (10 m) MGRS.
/// Sources: CoordinateConverter OH58D.cs (sequence and MFK key codes), TheWay oh58d.js (seat-to-MFD devices).
/// Devices: right MFD = 11 (pilot, right seat), left MFD = 23 (left seat), MFK = 14.
/// DISAGREEMENTS (low confidence, verify in the cockpit):
/// - MFK key codes differ completely: CC 1..9 = 3006.., 0 = 3015, CLR = 3017, ENTER = 3023, A = 3025..;
///   TheWay 1..9 = 3053.., 0 = 3062, A = 3063.., ENTER = 3089, CLR = 3091. CC (newer) is used.
///   VERIFIED 2026-11-16 against DCS-BIOS OH-58D.lua (devices.MFK = 14, MFK_1 = 3006, MFK_CLR = 3017, MFK_ENTER = 3023, MFK_A = 3025): CC codes are correct.
/// - CC always uses the left MFD (23); TheWay picks the MFD by seat. We pick by seat as TheWay.
/// - CC accepts the default altitude (second ENTER); TheWay selects L4 and types the elevation. We follow CC,
///   so elevation is NOT entered.
/// - CC resets to HSD via COMM (B4) then HSD (B2) around each point; TheWay presses HSD/VSD (B2/B1). CC used.
/// </summary>
public sealed class OH58D : AircraftModuleBase
{
    const int RIGHT_MFD = 11, LEFT_MFD = 23, MFK = 14;
    // MFD buttons
    const int MFD_L2_POS = 3002, MFD_L4_WAYPOINT = 3004, MFD_B2_HSD = 3009, MFD_B4_COMM = 3011,
              MFD_R2_NAV_SETUP = 3014, MFD_R5_STORE = 3017;
    // MFK keys (CC)
    const int MFK_CLR = 3017, MFK_ENTER = 3023;

    static readonly Dictionary<char, int> Keys = BuildKeys();

    static Dictionary<char, int> BuildKeys()
    {
        var d = new Dictionary<char, int>();
        for (char c = '1'; c <= '9'; c++) d[c] = 3006 + (c - '1');
        d['0'] = 3015; d['.'] = 3016; d['-'] = 3024; d['\n'] = MFK_ENTER;
        for (char c = 'A'; c <= 'Z'; c++) d[c] = 3025 + (c - 'A');
        return d;
    }

    public override string Id => "oh58d";
    public override string DisplayName => "OH-58D Kiowa Warrior";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "OH58D" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        Seats = new[] { "right", "left" },
        CoordinateFormat = "MGRS 4",
        Preconditions = new[]
        {
            "MFD in front of your seat powered (it is reset to COMM then HSD automatically)",
            "Points are appended to the end of the waypoint list; elevation is left at the default",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        int mfd = string.Equals(seat, "left", StringComparison.OrdinalIgnoreCase) ? LEFT_MFD : RIGHT_MFD;
        ResetToHsd(s, mfd);
        foreach (var p in plan.Points)
        {
            s.Press(mfd, MFD_R2_NAV_SETUP).Press(mfd, MFD_L4_WAYPOINT).Press(mfd, MFD_L2_POS)
             .Press(MFK, MFK_CLR)
             .Type(MFK, Keys, Mgrs.FromLatLon(p.Lat, p.Lon).Format(4, false), strict: true)
             .Press(MFK, MFK_ENTER)   // accept position
             .Press(MFK, MFK_ENTER)   // accept altitude
             .Press(mfd, MFD_R5_STORE);
            ResetToHsd(s, mfd);
        }
    }

    /// <summary>COMM then HSD: pressing HSD while on HSD would toggle HSD+.</summary>
    static void ResetToHsd(Seq s, int mfd) => s.Press(mfd, MFD_B4_COMM).Press(mfd, MFD_B2_HSD);
}
