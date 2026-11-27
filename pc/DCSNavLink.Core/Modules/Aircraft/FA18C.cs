using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// F/A-18C Hornet (and the FA-18E/F, EA-18G mod type names TheWay maps to the same code).
/// Writes waypoints via AMPCD HSI &gt; DATA &gt; UFC POSN / ELEV, one waypoint after the currently shown one.
/// Sources (logic described, no code copied): CoordinateConverter F18C.cs (MIT; sequence, delays, UFC entry helper),
/// TheWay fa18.js (same device/key codes), DCS-DTC FA18 Waypoints.cs + f18Functions.lua (GPL-3), JAFDTC WYPTBuilder.cs (GPL-3).
/// Devices: UFC = 25, AMPCD = 37. Keys: AMPCD_PB_01 = 3011.., UFC_OS1 = 3010, UFC_0 = 3018, CLR 3028, ENT 3029 - all
/// verified against DCS-BIOS FA-18C_hornet.lua.
/// Display reads (why there is no StartIndex and PRECISE is a precondition):
/// - Every tool that selects a start waypoint reads the display: CC reads AMPCD (list_indication 4) "WYPT_Page_Number",
///   DCS-DTC reads the right DDI (list_indication 3) "WYPT_Page_Number" and steps PB12/PB13 until it matches,
///   JAFDTC loops PB12 until "IsAtWYPTn". The waypoint list wraps (0-59 + MK1-9), so no blind key count reaches a
///   known number. TheWay just increments from the shown waypoint, as we do.
/// - PRECISE (PB19 on HSI DATA WYPT) and the A/C LL format (PB15 on DATA A/C) are toggles; CC and DCS-DTC read
///   "PRECISE_1_box__id:26" / the A/C "_1__id:17" text before pressing them. Blind presses could switch them OFF.
/// - JAFDTC instead types 2-decimal DDM in one step with PRECISE off. We keep the 4-decimal two-step form
///   (CC, DCS-DTC, TheWay), which needs PRECISE boxed.
/// Disagreements:
/// - CC types the 4 decimal-minute digits as an integer (drops leading zeros, e.g. ".0123" -&gt; "123");
///   TheWay types them zero-padded. We use TheWay's zero-padded form, which is correct either way.
/// - CC pads longitude degrees to 2 digits, TheWay to 3; we follow CC (UFC minutes are the last 2 digits either way).
/// - CC waits 500 ms after ENT, TheWay 1000 ms, DCS-DTC ~710 ms (ENT 110 + 3 x 200); we use CC's timing.
/// - DCS-DTC and JAFDTC press WYPT (PB07) after DATA so PB12 (next waypoint) acts on the WYPT sub-page even when
///   DATA reopens on A/C; CC/TheWay do not. We press it (harmless when WYPT is already shown).
/// - DCS-DTC, CC and TheWay press UFC (PB05) again for every waypoint after stepping; we do the same.
/// </summary>
public sealed class FA18C : AircraftModuleBase
{
    const int UFC = 25, AMPCD = 37;
    // AMPCD push buttons (MDI_PB01 = 3011)
    const int PB02 = 3012, PB05 = 3015, PB07 = 3017, PB10 = 3020, PB12 = 3022, PB18 = 3028, PB20 = 3030;
    // UFC option select buttons and keypad (UFC_AP = 3001)
    const int UFC_PB1 = 3010, UFC_PB3 = 3012, KB_CLR = 3028, KB_ENT = 3029;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3018, ['1'] = 3019, ['2'] = 3020, ['3'] = 3021, ['4'] = 3022,
        ['5'] = 3023, ['6'] = 3024, ['7'] = 3025, ['8'] = 3026, ['9'] = 3027,
        ['-'] = 3018, ['N'] = 3020, ['W'] = 3022, ['E'] = 3024, ['S'] = 3026,
    };

    public override string Id => "fa18c";
    public override string DisplayName => "F/A-18C Hornet";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "FA-18C_hornet", "FA-18E", "FA-18F", "EA-18G" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        // 0-59 exist; CC refuses to go past 58 so 59 (bullseye) and markpoints are never overwritten.
        MaxPoints = 58, SupportsStartIndex = false, MinIndex = 1, MaxIndex = 58, DefaultStartIndex = 1,
        CoordinateFormat = "DDM 4",
        Preconditions = new[]
        {
            "AMPCD (centre display) on the TAC or SUPT menu, not inside a sub-page",
            "HSI > DATA > WYPT: PRECISE boxed",
            "HSI > DATA > A/C: LL format set to decimal minutes (00°00.0000')",
            "Waypoint sequence (SEQ) not boxed",
            "HSI DATA must show the waypoint BEFORE the first one to write (e.g. WYPT 0 to write from 1); points go to the following waypoints",
            "Do not touch the AMPCD or UFC while the entry runs",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        // TAC/SUPT -> SUPT, HSI, DATA (CC GetPreActions)
        s.Press(AMPCD, PB18, 300).Press(AMPCD, PB20, 300).Press(AMPCD, PB18, 300).Press(AMPCD, PB18, 300)
         .Press(AMPCD, PB02, 300).Press(AMPCD, PB10, 300)
         .Press(AMPCD, PB07, 300); // WYPT sub-page (DCS-DTC, JAFDTC)

        foreach (var p in plan.Points)
        {
            s.Press(AMPCD, PB12, 500)  // next waypoint (TheWay 500, DCS-DTC 440)
             .Press(AMPCD, PB05, 500)  // UFC (TheWay 800, DCS-DTC 440)
             .Press(UFC, UFC_PB1, 300); // POSN

            var lat = CoordFormat.ToDdm(p.Lat, true, 4);
            Enter(s, $"{lat.Hem}{lat.Deg:00}{lat.MinWhole:00}\n");
            Enter(s, lat.MinFrac + "\n");

            var lon = CoordFormat.ToDdm(p.Lon, false, 4);
            Enter(s, $"{lon.Hem}{lon.Deg:00}{lon.MinWhole:00}\n");
            Enter(s, lon.MinFrac + "\n");

            s.Press(UFC, UFC_PB3, 300)  // ELEV
             .Press(UFC, UFC_PB1, 300); // FEET
            Enter(s, CoordFormat.FeetInt(p.ElevM) + "\n");
        }

        s.Press(UFC, KB_CLR, 300)   // clear UFC
         .Press(AMPCD, PB10, 200);  // back to HSI
    }

    /// <summary>CC UFCEnterString: settle wait, keys, ENT + release wait.</summary>
    static void Enter(Seq s, string text)
    {
        if (text == "0\n") text = "00\n";
        s.Press(UFC, KB_ENT, 600, 0); // value 0 = no press, just a long wait (as CC)
        foreach (char c in text)
        {
            if (c == '\n') s.Press(UFC, KB_ENT, 500).Press(UFC, KB_ENT, 500, 0);
            else if (Keys.TryGetValue(c, out int code)) s.Press(UFC, code, 100);
            else throw new InvalidOperationException($"F/A-18C UFC cannot type '{c}'");
        }
    }
}
