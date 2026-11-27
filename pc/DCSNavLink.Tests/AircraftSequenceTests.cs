using DCSNavLink.Core;
using DCSNavLink.Core.Modules;
using Xunit;

namespace DCSNavLink.Tests;

/// <summary>Exact key sequences for the F-16C, F/A-18C and F-14A/B (source-verified, see the module headers).</summary>
public class AircraftSequenceTests
{
    static List<KeyCmd> Build(string dcsType, FlightPlan plan) =>
        ModuleRegistry.ForDcsType(dcsType)!.Build(new EntryRequest { Plans = { plan } }, null);

    static readonly NavPoint Kutaisi = new("A", 42.17999, 42.48001, 45); // N4210.799 E04228.801, 148 ft

    [Fact]
    public void F16_uses_dest_page_and_types_steerpoint_number_per_point()
    {
        var cmds = Build("F-16C_50", new FlightPlan { Points = { Kutaisi, Kutaisi }, StartIndex = 7 });
        // RTN, RTN, LIST, 1 (DEST), SEQ, then "7" ENTR DOWN, "N" 4210799 ENTR DOWN
        int[] expected = { 3032, 3032, 3015, 3003, 3033, 3009, 3016, 3035, 3004, 3006, 3004, 3003, 3002, 3009, 3011, 3011, 3016, 3035 };
        Assert.Equal(expected, cmds.Take(expected.Length).Select(c => c.Code).ToArray());
        Assert.All(cmds, c => Assert.Equal(17, c.Dev));
        // dobber down and RTN are pressed with -1 (DCS-BIOS ICP_DATA_*_SW)
        Assert.All(cmds.Where(c => c.Code is 3032 or 3035), c => Assert.Equal(-1, c.Value));
        Assert.Equal(1, cmds.First(c => c.Code == 3033).Value);
        // five DOWNs per steerpoint (number, lat, lon, elev, TOS) - no INC, no UP
        Assert.Equal(10, cmds.Count(c => c.Code == 3035));
        Assert.DoesNotContain(cmds, c => c.Code is 3030 or 3034);
        // second steerpoint number "8" typed after the first block; last: start "7" ENTR, RTN, RTN
        Assert.Contains(cmds, c => c.Code == 3010);
        Assert.Equal(new[] { 3009, 3016, 3032, 3032 }, cmds.TakeLast(4).Select(c => c.Code).ToArray());
    }

    [Fact]
    public void F16_negative_elevation_is_typed_with_leading_zero()
    {
        var dead = new NavPoint("D", 31.5, 35.5, -100); // -328 ft
        var cmds = Build("F-16C_50", new FlightPlan { Points = { dead }, StartIndex = 40 });
        var codes = cmds.Select(c => c.Code).ToList();
        // ... lon ENTR DOWN, then 0 3 2 8 ENTR DOWN DOWN
        int i = codes.LastIndexOf(3005) - 1; // the '3' of 328 is the last 3005 in the list
        Assert.Equal(new[] { 3002, 3005, 3004, 3010, 3016, 3035, 3035 }, codes.Skip(i).Take(7).ToArray());
    }

    [Fact]
    public void FA18_selects_wypt_subpage_before_stepping_waypoints()
    {
        var cmds = Build("FA-18C_hornet", new FlightPlan { Points = { Kutaisi } });
        // AMPCD: PB18 PB20 PB18 PB18 (SUPT), PB02 (HSI), PB10 (DATA), PB07 (WYPT), PB12 (next), PB05 (UFC); UFC OS1 (POSN)
        var first = cmds.Take(10).Select(c => (c.Dev, c.Code)).ToArray();
        Assert.Equal(new[]
        {
            (37, 3028), (37, 3030), (37, 3028), (37, 3028), (37, 3012), (37, 3020), (37, 3017), (37, 3022), (37, 3015), (25, 3010),
        }, first);
        // lat: settle wait, N 4 2 1 0, ENT; then 7 9 9 4 (zero padded 4 decimals) ENT
        var ufcKeys = cmds.Where(c => c.Dev == 25 && c.Value == 1 && c.Code is >= 3018 and <= 3027).Take(9).Select(c => c.Code).ToArray();
        Assert.Equal(new[] { 3020, 3022, 3020, 3019, 3018, 3025, 3027, 3027, 3022 }, ufcKeys);
        Assert.Equal(500, cmds.First(c => c.Dev == 37 && c.Code == 3022).DelayMs);
    }

    [Fact]
    public void F14_turns_category_to_tac_data_and_hooks_waypoint()
    {
        var cmds = Build("F-14A-135-GR", new FlightPlan { Points = { Kutaisi }, StartIndex = 2 });
        var cat = cmds[0];
        Assert.Equal((24, 3530, 0.6, false), (cat.Dev, cat.Code, cat.Value, cat.Depress));
        // WAY PT 2 (button 2), CLEAR, LAT, N+E, 4 2 1 0 5 (42°10'48" -> tens of seconds 4), ENTER, LONG, N+E, 0 4 2 2 8 5
        int[] expected = { 3519, 3531, 3536, 3533, 3539, 3537, 3536, 3535, 3540, 3534, 3541, 3533, 3535, 3539, 3537, 3537, 3543, 3540, 3534 };
        Assert.Equal(expected, cmds.Skip(1).Take(expected.Length).Select(c => c.Code).ToArray());
        Assert.All(cmds.Where(c => c.Code is >= 3535 and <= 3544), c => Assert.True(c.DelayMs >= 200));
        Assert.Equal(new[] { "F-14A-135-GR", "F-14A-135-GR-Early", "F-14A-95-GR", "F-14B" },
            ModuleRegistry.ForId("f14")!.DcsTypes.OrderBy(t => t, StringComparer.Ordinal).ToArray());
        Assert.IsAssignableFrom<IScriptedModule>(ModuleRegistry.ForDcsType("F-14BU")); // CDNU: display-reading routine, not the CAP key list
    }
}
