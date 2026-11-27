using System.Globalization;
using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// F-16C/D and Israeli variants. Writes steerpoints via the ICP/DED DEST page (LIST 1), which edits any steerpoint
/// by number without changing the active steerpoint.
/// Flight plan = block of consecutive steerpoints starting at StartIndex.
/// Sources (logic described, no code copied):
///  - Device 17 = UFC/ICP and all key codes: DCS-BIOS F-16C_50.lua (GPL-3); identical in CoordinateConverter F16C.cs
///    (MIT), TheWay f16.js, DCS-DTC F16Uploader.json (GPL-3), JAFDTC F16CDeviceManager.cs (GPL-3).
///    DCS-BIOS ICP_DATA_RTN_SEQ_SW = 3032 (value -1) / 3033 (+1), ICP_DATA_UP_DN_SW = 3035 (-1) / 3034 (+1).
///  - Sequence: DCS-DTC F16 Waypoints.cs and JAFDTC STPTBuilder.cs (both current) agree:
///    RTN, RTN, LIST, 1, SEQ, then per steerpoint: number ENTR DOWN, lat ENTR DOWN, lon ENTR DOWN, elev ENTR DOWN,
///    (TOS) DOWN - five DOWNs bring the cursor back to the steerpoint number. Both end with "1 ENTR RTN".
///  - Hemisphere keys 2=N 8=S 6=E 4=W; DDM with 3 decimals, lat 2 / lon 3 degree digits (all tools agree).
///  - Negative elevation: DCS-DTC types 0 first, then the digits (CoordinateConverter does the same).
///  - Delays: DCS-DTC base 220 ms (digit 0, ENTR 110, dobber 220); JAFDTC base 200 ms (digit 20, ENTR 100, dobber 200).
/// Replaced: the STPT-page method (CoordinateConverter: STPT n ENTR, DOWN x2 to LAT, UP x2 + INC per point). TheWay's
/// field counting on the same page (UP x4 to LAT, DOWN x2 back) contradicts it, and it changed the active steerpoint.
/// </summary>
public sealed class F16C : AircraftModuleBase
{
    const int UFC = 17;
    // ICP keys (DCS-BIOS F-16C_50.lua / command_defs.lua, UFC_SW = 3001)
    const int D0 = 3002, D1 = 3003, LIST = 3015, ENTR = 3016, RTN = 3032, SEQ = 3033, DOWN = 3035;

    static readonly Dictionary<char, int> Keys = new()
    {
        ['0'] = 3002, ['1'] = 3003, ['2'] = 3004, ['3'] = 3005, ['4'] = 3006,
        ['5'] = 3007, ['6'] = 3008, ['7'] = 3009, ['8'] = 3010, ['9'] = 3011,
        // hemispheres are typed with the digit keys that carry the letter
        ['N'] = 3004, ['S'] = 3010, ['E'] = 3008, ['W'] = 3006,
    };

    const int KeyMs = 80, EntrMs = 200, DobberMs = 250, RtnMs = 300;

    public override string Id => "f16c";
    public override string DisplayName => "F-16C Viper";
    public override IReadOnlyList<string> DcsTypes { get; } = new[]
    {
        "F-16C_50", "F-16D_50", "F-16D_50_NS", "F-16D_52", "F-16D_52_NS", "F-16D_Barak_30", "F-16D_Barak_40", "F-16I",
    };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 99, SupportsStartIndex = true, MinIndex = 1, MaxIndex = 99, DefaultStartIndex = 1,
        CoordinateFormat = "DDM 3",
        Preconditions = new[]
        {
            "DED on a normal page, no unfinished scratchpad entry (the sequence presses RTN twice, then LIST 1 = DEST)",
            "Steerpoints 1-24 are flight plan, 26-30 markpoints, 31-99 free",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        // back to CNI, LIST, 1 (DEST), SEQ -> cursor on the steerpoint number
        s.Press(UFC, RTN, RtnMs, -1).Press(UFC, RTN, RtnMs, -1)
         .Press(UFC, LIST, EntrMs)
         .Press(UFC, D1, EntrMs)
         .Press(UFC, SEQ, DobberMs);

        for (int i = 0; i < plan.Points.Count; i++)
        {
            var p = plan.Points[i];
            Field(s, (start + i).ToString(CultureInfo.InvariantCulture));
            Field(s, CoordFormat.LatHem(p.Lat) + CoordFormat.DdmDigits(p.Lat, true, 3));
            Field(s, CoordFormat.LonHem(p.Lon) + CoordFormat.DdmDigits(p.Lon, false, 3));
            int ft = CoordFormat.FeetInt(p.ElevM);
            if (ft < 0) s.Press(UFC, D0, KeyMs);          // leading 0 = minus sign (DCS-DTC)
            Field(s, Math.Abs(ft).ToString(CultureInfo.InvariantCulture));
            s.Press(UFC, DOWN, DobberMs, -1);              // skip TOS -> back on the steerpoint number
        }
        // show the first written steerpoint on DEST again, back to CNI
        s.Type(UFC, Keys, start.ToString(CultureInfo.InvariantCulture), KeyMs, strict: true)
         .Press(UFC, ENTR, EntrMs)
         .Press(UFC, RTN, RtnMs, -1).Press(UFC, RTN, RtnMs, -1);
    }

    /// <summary>Type a value, ENTR, dobber down to the next field.</summary>
    static void Field(Seq s, string text) =>
        s.Type(UFC, Keys, text, KeyMs, strict: true).Press(UFC, ENTR, EntrMs).Press(UFC, DOWN, DobberMs, -1);
}
