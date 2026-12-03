using DCSNavLink.Core.Dcs;
using DCSNavLink.Core.Mission;
using Xunit;

namespace DCSNavLink.Tests;

public class LuaParserTests
{
    [Fact]
    public void Parses_dcs_serialisation_details()
    {
        var t = LuaParser.ParseTable("""
            x = {
                ["s"] = "a \"q\" \\ b\
            c", -- trailing comment
                [1] = -1.5e2, [2] = 0x10, plain = true, ["n"] = nil,
                ["long"] = [==[raw ]] text]==],
                ["utf"] = "\226\128\148",
                nested = { 1, 2, { ["k"] = "v" } },
            } -- end of x
            """, "x");
        Assert.Equal("a \"q\" \\ b\nc", t.Str("s"));
        Assert.Equal(-150.0, t[1]);
        Assert.Equal(16.0, t[2]);
        Assert.True(t.Bool("plain"));
        Assert.Equal("raw ]] text", t.Str("long"));
        Assert.Equal(3, t.Table("nested")!.Array().Count());
        Assert.Equal("v", t.Table("nested")!.Tables().Single().Str("k"));
        Assert.Equal("—", t.Str("utf")); // \ddd escapes are UTF-8 bytes
    }
}

public class KneeboardTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "nl-kb-" + Guid.NewGuid().ToString("N")[..8]);
    public KneeboardTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static Task<(double Lat, double Lon)[]> FakeGeo(IReadOnlyList<(double X, double Y)> pts) =>
        Task.FromResult(pts.Select(p => (p.X / 10000.0 + 70, p.Y / 10000.0)).ToArray()); // deterministic stand-in

    [Fact]
    public void Finds_player_by_unit_id_name_or_group()
    {
        var r = new MissionReader(MizFactory.Write(_dir));
        Assert.Equal("Enfield-2", r.Text(r.FindPlayer("13", null, null, null)!.Unit["name"]));
        Assert.Equal("Enfield-1", r.Text(r.FindPlayer(null, "Enfield-1", null, null)!.Unit["name"]));
        Assert.Equal("Uzi-1", r.Text(r.FindPlayer(null, null, null, "AH-64D_BLK_II")!.Unit["name"]));
        Assert.Equal("Operation Test Bridge", r.Text(r.Mission["sortie"]));
    }

    [Fact]
    public void Uses_a_sibling_variant_folder_only_when_the_module_has_none()
    {
        var kbDir = Path.Combine(_dir, "Kneeboard");
        Directory.CreateDirectory(Path.Combine(kbDir, "Ka-50"));
        File.WriteAllBytes(Path.Combine(kbDir, "Ka-50", "startup.png"), new byte[] { 1 });

        var fallback = new Kneeboard();
        KneeboardBuilder.AddFolderImages(fallback, new[] { kbDir }, "Ka-50_3");
        Assert.Equal("Kneeboard\\Ka-50", Assert.Single(fallback.Pages).Source);

        Directory.CreateDirectory(Path.Combine(kbDir, "Ka-50_3"));
        File.WriteAllBytes(Path.Combine(kbDir, "Ka-50_3", "own.png"), new byte[] { 2 });
        var own = new Kneeboard();
        KneeboardBuilder.AddFolderImages(own, new[] { kbDir }, "Ka-50_3");
        Assert.Equal("own", Assert.Single(own.Pages).Title);
    }

    [Theory]
    [InlineData("FA-18C_hornet", "FA-18C")]
    [InlineData("F-15ESE", "F-15E")]
    [InlineData("CH-47Fbl1", "CH-47F")]
    [InlineData("F-14A-95-GR", "F-14B")]
    public void Finds_commonly_used_folder_names(string type, string folder)
    {
        var kbDir = Path.Combine(_dir, "Kneeboard");
        Directory.CreateDirectory(Path.Combine(kbDir, folder));
        File.WriteAllBytes(Path.Combine(kbDir, folder, "card.png"), new byte[] { 3 });

        var kb = new Kneeboard();
        KneeboardBuilder.AddFolderImages(kb, new[] { kbDir }, type);
        Assert.Equal("Kneeboard\\" + folder, Assert.Single(kb.Pages).Source);
    }

    [Fact]
    public async Task Builds_briefing_route_radios_and_images_for_the_slot()
    {
        var miz = MizFactory.Write(_dir);
        var kbDir = Path.Combine(_dir, "Kneeboard");
        Directory.CreateDirectory(Path.Combine(kbDir, "F-16C_50"));
        await File.WriteAllBytesAsync(Path.Combine(kbDir, "F-16C_50", "my_viper_checklist.png"), new byte[] { 9, 9, 9 });
        await File.WriteAllBytesAsync(Path.Combine(kbDir, "global_card.jpg"), new byte[] { 8, 8, 8 });
        await File.WriteAllBytesAsync(Path.Combine(kbDir, "02_target_copy.png"), MizFactory.GeneralImage); // duplicate content

        var kb = await KneeboardBuilder.BuildAsync(miz, "12", null, null, "F-16C_50", FakeGeo, new[] { kbDir });

        Assert.Empty(kb.Warnings);
        Assert.Equal("F-16C_50", kb.Aircraft);
        Assert.Equal(new[] { "briefing", "route", "radios", "image", "image", "image", "image" }, kb.Pages.Select(p => p.Kind));
        Assert.Equal(new[] { "01_viper_card", "02_target", "my_viper_checklist", "global_card" },
            kb.Pages.Where(p => p.Kind == "image").Select(p => p.Title)); // mission type, mission general, SG type, SG global; dup removed; no Apache page
        Assert.Equal(4, kb.Images.Count);

        var b = kb.Pages[0].Data!;
        Assert.Equal("Operation Test Bridge", (string)b["mission"]!);
        Assert.Equal("2016-06-21", (string)b["date"]!);
        Assert.Equal("08:00:00", (string)b["startTime"]!);
        Assert.Contains("SA-8", (string)b["description"]!);
        Assert.Equal("Strike the \"bridge\" at Gori.\nReturn to Kutaisi.", (string)b["task"]!);
        Assert.Equal(29.92, (double)b["weather"]!["qnhInHg"]!);
        Assert.Equal(270.0, (double)b["weather"]!["winds"]![0]!["fromDeg"]!); // stored "to" 90 -> from 270
        Assert.Equal(20.0, (double)b["weather"]!["winds"]![1]!["kts"]!);
        Assert.Equal(5000.0, (double)b["weather"]!["clouds"]!["baseFt"]!);
        Assert.True((bool)b["flight"]!["members"]![0]!["you"]!);
        Assert.Equal("Enfield11", (string)b["flight"]!["members"]![0]!["callsign"]!);
        Assert.NotNull(b["bullseye"]);

        var route = kb.Pages[1].Data!["points"]!.AsArray();
        Assert.Equal(3, route.Count);
        Assert.Equal("IP — PUSH", (string)route[1]!["name"]!);
        Assert.Equal(20000.0, (double)route[1]!["altFt"]!);
        Assert.Equal("08:05:30", (string)route[1]!["eta"]!);
        Assert.Equal("RADIO", (string)route[2]!["altType"]!);
        Assert.Equal(70 - 28.4, (double)route[0]!["lat"]!, 6);

        var radios = kb.Pages[2].Data!["radios"]!.AsArray();
        Assert.Equal(265.5, (double)radios[0]!["channels"]![2]!["mhz"]!);
        Assert.Equal("FM", (string)radios[1]!["channels"]![1]!["mod"]!);
    }

    [Fact]
    public async Task Missing_slot_still_gives_briefing_and_images_with_a_warning()
    {
        var kb = await KneeboardBuilder.BuildAsync(MizFactory.Write(_dir), "999", "nobody", "nogroup", "F-16C_50", null, Array.Empty<string>());
        Assert.Single(kb.Warnings);
        Assert.Equal("briefing", kb.Pages[0].Kind);
        Assert.DoesNotContain(kb.Pages, p => p.Kind is "route" or "radios");
    }

    [Fact]
    public async Task Builds_from_dcs_memory_when_the_mission_file_is_not_accessible()
    {
        // e.g. multiplayer client or a path the PC cannot open: everything except embedded images still works
        var reader = new MissionReader(MizFactory.MissionAsHookJson(), @"C:\does\not\exist\server-mission.miz");
        Assert.False(reader.FileReadable);
        var kb = await KneeboardBuilder.BuildAsync(reader, "12", null, null, "F-16C_50", FakeGeo, Array.Empty<string>());
        Assert.Equal(new[] { "briefing", "route", "radios" }, kb.Pages.Select(p => p.Kind));
        Assert.Equal(3, kb.Pages[1].Data!["points"]!.AsArray().Count);
        Assert.Equal(265.5, (double)kb.Pages[2].Data!["radios"]![0]!["channels"]![2]!["mhz"]!);
        Assert.Contains(kb.Warnings, w => w.Contains("embedded in the mission are not available"));
        // DictKey strings cannot be resolved without the file: blank rather than "DictKey_..."
        Assert.Equal("server-mission", kb.Mission);
        Assert.Equal("", (string)kb.Pages[1].Data!["points"]![1]!["name"]!);
    }

    [Fact]
    public async Task Memory_data_plus_readable_file_gives_dictionary_and_images()
    {
        var reader = new MissionReader(MizFactory.MissionAsHookJson(), MizFactory.Write(_dir));
        Assert.True(reader.FileReadable);
        var kb = await KneeboardBuilder.BuildAsync(reader, "12", null, null, "F-16C_50", FakeGeo, Array.Empty<string>());
        Assert.Empty(kb.Warnings);
        Assert.Equal("Operation Test Bridge", (string)kb.Pages[0].Data!["mission"]!);
        Assert.Equal("IP — PUSH", (string)kb.Pages[1].Data!["points"]![1]!["name"]!);
        Assert.Equal(2, kb.Pages.Count(p => p.Kind == "image"));
    }

    [Fact]
    public void Codec_reads_mission_and_geo_messages()
    {
        var m = Assert.IsType<DcsMission>(DcsCodec.Parse(@"M|12|F-16C_50|C:\Users\x\Saved Games\DCS\Missions\a|b.miz"));
        Assert.Equal(@"C:\Users\x\Saved Games\DCS\Missions\a|b.miz", m.MissionPath);
        Assert.False(Assert.IsType<DcsMission>(DcsCodec.Parse("M|||")).InFlight);
        // multiplayer servers: no mission file path, but the player is in a slot
        Assert.True(Assert.IsType<DcsMission>(DcsCodec.Parse("M|441|Ka-50_3|")).InFlight);
        var g = Assert.IsType<DcsGeo>(DcsCodec.Parse("G|r1|41.5,42.25;-1,2"));
        Assert.Equal((-1.0, 2.0), g.Points[1]);
        var s = Assert.IsType<DcsStatus>(DcsCodec.Parse("I|F-16C_50|0|0|0|1|0||Enfield-1|Enfield"));
        Assert.Equal(("Enfield-1", "Enfield"), (s.UnitName, s.GroupName));
        Assert.Equal("G|q|-284000.0,683000.0", DcsCodec.GeoRequest("q", new[] { (-284000.0, 683000.0) }));
        var j = Assert.IsType<DcsMissionChunk>(DcsCodec.Parse("J|77|2|3|{\"a\":\"x|y\"}"));
        Assert.Equal(("77", 2, 3, "{\"a\":\"x|y\"}"), (j.Id, j.Index, j.Count, j.Data));
        var snap = Assert.IsType<DcsSnapshot>(DcsCodec.Parse("A|s1|{\"clsid\":\"a|b\"}"));
        Assert.Equal(("s1", "{\"clsid\":\"a|b\"}"), (snap.RequestId, snap.Json));
        var x = Assert.IsType<DcsDiagnostic>(DcsCodec.Parse("X|mission|DCS.getCurrentMission() not available"));
        Assert.Equal("mission", x.What);
    }
}
