using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// UH-60L Black Hawk (community mod). Writes named waypoints on the ASN-128 doppler/GPS nav set in L/L mode,
/// each one after the currently selected waypoint, then steps back with DEC.
/// Sources: TheWay uh60l.js only (CoordinateConverter has no UH-60L).
/// Device 23 = ASN-128. Letters are two presses: left/mid/right letter selector, then the digit key.
/// Hemispheres use only the digit key of the letter, exactly as TheWay (N = 5, S = 7, E = 2, W = 8).
/// No elevation entry. Delay 50 ms as TheWay.
/// MH-60R Seahawk (community mod), added 2026-11-18: DCS-BIOS defines one module for both types
/// (MH-60R.lua: Module:new("MH-60R", ..., { "MH-60R", "UH-60L" })) with the AN/ASN-128B on device 23,
/// display 3236, mode 3235, KYBD 3237, LTR 3238-3240, digits 3242-3255, INC 3249, DEC 3253, ENT 3256 - identical
/// to the codes below, so the TheWay sequence applies unchanged. Medium-low confidence for the MH-60R: no tool
/// automates it and the MH-60R mod source is not public; test in DCS.
/// https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/MH-60R.lua
/// Open question (not applied): the TheWay fork jonsky752/DCSTheWay (v2.5.19, March 2026) changed the UH-60L
/// device from 23 to 26 and also maps a "UH-60L_DAP" type, presumably for a newer mod release. The public mod
/// source (github.com/Kinkkujuustovoileipa/uh-60l, devices.lua, v1.4) and DCS-BIOS still give 23. If waypoint entry
/// does nothing in the current mod, try device 26. "UH-60L_DAP" is not mapped until that is settled.
/// </summary>
public sealed class UH60L : AircraftModuleBase
{
    const int ASN128 = 23;
    const int MODE_KNOB = 3235, DISPLAY_KNOB = 3236;
    const double MODE_LATLON = 0.04, DISPLAY_WP = 0.05; // TheWay values (its comment says 0.03 for mode, code uses 0.04)
    const int KBD = 3237, LEFT = 3238, MID = 3239, RIGHT = 3240, INC = 3249, DEC = 3253, ENT = 3256;
    const int HEM_N = 3247, HEM_S = 3250, HEM_E = 3243, HEM_W = 3251;
    const int Delay = 50;

    static readonly Dictionary<char, int[]> Keys = BuildKeys();

    static Dictionary<char, int[]> BuildKeys()
    {
        var d = new Dictionary<char, int[]>
        {
            ['1'] = new[] { 3242 }, ['2'] = new[] { 3243 }, ['3'] = new[] { 3244 },
            ['4'] = new[] { 3246 }, ['5'] = new[] { 3247 }, ['6'] = new[] { 3248 },
            ['7'] = new[] { 3250 }, ['8'] = new[] { 3251 }, ['9'] = new[] { 3252 }, ['0'] = new[] { 3255 },
            ['*'] = new[] { RIGHT, 3252 }, [' '] = new[] { MID, 3255 },
        };
        int[] digitKeys = { 3242, 3243, 3244, 3246, 3247, 3248, 3250, 3251, 3252 }; // 1..9
        int[] selectors = { LEFT, MID, RIGHT };
        for (char c = 'A'; c <= 'Z'; c++)
        {
            int n = c - 'A';
            d[c] = new[] { selectors[n % 3], digitKeys[n / 3] };
        }
        return d;
    }

    public override string Id => "uh60l";
    public override string DisplayName => "UH-60L / MH-60R (mod)";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "UH-60L", "MH-60R" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 0, SupportsStartIndex = false, DefaultStartIndex = 1,
        PointNameMaxLength = 13,
        CoordinateFormat = "DDM 2",
        Preconditions = new[]
        {
            "This may overwrite waypoints: points are written to the waypoints after the selected one (WP/TGT on 00 -> 01 onwards)",
            "ASN-128 powered (mode LAT/LONG and display WP/TGT are selected automatically)",
        },
    };

    protected override void BuildPlan(Seq s, FlightPlan plan, int start, string? seat)
    {
        s.Press(ASN128, MODE_KNOB, Delay, MODE_LATLON, false)
         .Press(ASN128, DISPLAY_KNOB, Delay, DISPLAY_WP, false);

        foreach (var p in plan.Points)
        {
            s.Press(ASN128, INC, Delay).Press(ASN128, KBD, Delay);
            string name = p.Name ?? "";
            TypeText(s, name.Length <= 13 ? name : name[..13]);
            s.Press(ASN128, KBD, Delay)
             .Press(ASN128, p.Lat >= 0 ? HEM_N : HEM_S, Delay);
            TypeText(s, CoordFormat.DdmDigits(p.Lat, true, 2));
            s.Press(ASN128, KBD, Delay)
             .Press(ASN128, p.Lon >= 0 ? HEM_E : HEM_W, Delay);
            TypeText(s, CoordFormat.DdmDigits(p.Lon, false, 2));
            s.Press(ASN128, ENT, Delay);
        }

        // DEC back to where we started
        s.PressN(plan.Points.Count, ASN128, DEC, Delay);
    }

    static void TypeText(Seq s, string text)
    {
        foreach (char c in text.ToUpperInvariant())
            if (Keys.TryGetValue(c, out var codes))
                foreach (int code in codes) s.Press(ASN128, code, Delay);
    }
}
