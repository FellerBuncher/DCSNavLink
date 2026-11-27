using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace DCSNavLink.Core.Mission;

/// <summary>One kneeboard page. Kind: briefing | route | radios | image. Image bytes travel separately, keyed by Hash.</summary>
public sealed record KneeboardPage(string Id, string Kind, string Title, string Source, JsonObject? Data = null,
    string? Hash = null, string? Mime = null, long Size = 0);

public sealed class Kneeboard
{
    /// <summary>Identifies mission + slot; the tablet re-syncs when it changes.</summary>
    public string Key { get; init; } = "";
    public string Mission { get; init; } = "";
    public string Aircraft { get; init; } = "";
    public string Unit { get; init; } = "";
    public List<KneeboardPage> Pages { get; } = new();
    /// <summary>hash -> loader. Bytes are re-read on demand (from disk or the .miz) instead of being kept in memory.</summary>
    public Dictionary<string, Func<byte[]>> Images { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>Builds the pages DCS would show on the in-cockpit kneeboard, from the mission file and kneeboard folders.</summary>
public static class KneeboardBuilder
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Ft = 3.28083989501312, Kts = 1.9438444924;

    /// <param name="toGeo">Converts mission-editor x,y to lat/lon (asked from DCS; null = omit coordinates).</param>
    /// <param name="kneeboardDirs">Saved Games\DCS*\Kneeboard folders.</param>
    public static Task<Kneeboard> BuildAsync(string missionPath, string? unitId, string? unitName, string? groupName, string? unitType,
        Func<IReadOnlyList<(double X, double Y)>, Task<(double Lat, double Lon)[]>>? toGeo, IEnumerable<string> kneeboardDirs) =>
        BuildAsync(new MissionReader(missionPath), unitId, unitName, groupName, unitType, toGeo, kneeboardDirs);

    /// <summary>Builds from an already loaded mission (from the .miz or from DCS memory).</summary>
    public static async Task<Kneeboard> BuildAsync(MissionReader reader, string? unitId, string? unitName, string? groupName, string? unitType,
        Func<IReadOnlyList<(double X, double Y)>, Task<(double Lat, double Lon)[]>>? toGeo, IEnumerable<string> kneeboardDirs)
    {
        string missionPath = reader.Path;
        var slot = reader.FindPlayer(unitId, unitName, groupName, unitType);
        string type = slot?.Unit.Str("type") ?? unitType ?? "";
        var kb = new Kneeboard
        {
            Key = $"{missionPath}|{unitId}|{slot?.Unit.Num("unitId")}|{type}",
            Mission = missionPath.Length > 0 ? Path.GetFileNameWithoutExtension(missionPath) : reader.Text(reader.Mission["sortie"]),
            Aircraft = type,
            Unit = slot == null ? "" : reader.Text(slot.Unit["name"]),
        };
        if (slot == null) kb.Warnings.Add("Your unit was not found in the mission; route and radio pages are skipped.");

        // collect every map coordinate we need, convert in one round trip
        var xy = new List<(double, double)>();
        var routePts = slot?.Group.Table("route")?.Table("points")?.Tables().ToList() ?? new();
        foreach (var p in routePts) xy.Add((p.Num("x") ?? 0, p.Num("y") ?? 0));
        string side = slot?.Coalition ?? "blue";
        var bull = reader.Mission.Table("coalition")?.Table(side)?.Table("bullseye");
        if (bull != null) xy.Add((bull.Num("x") ?? 0, bull.Num("y") ?? 0));
        (double Lat, double Lon)[]? geo = null;
        if (toGeo != null && xy.Count > 0)
        {
            try { geo = await toGeo(xy); }
            catch (Exception ex) { kb.Warnings.Add("Coordinates unavailable: " + ex.Message); }
        }

        kb.Pages.Add(new KneeboardPage("briefing", "briefing", "Briefing", "Mission", Briefing(reader, slot, bull != null && geo != null ? geo[^1] : null)));
        if (slot != null && routePts.Count > 0)
            kb.Pages.Add(new KneeboardPage("route", "route", "Flight route", "Mission", Route(reader, slot, routePts, geo)));
        if (slot != null && Radios(slot) is { } radios)
            kb.Pages.Add(new KneeboardPage("radios", "radios", "Radio presets", "Mission", radios));

        // images: mission (type, then general), then Saved Games Kneeboard\<type>, then Kneeboard\
        if (reader.FileReadable)
        {
            try { AddImages(kb, reader.KneeboardImages(type)); }
            catch (Exception ex) { kb.Warnings.Add("Mission images unreadable: " + ex.Message); }
        }
        else if (missionPath.Length > 0)
            kb.Warnings.Add("Kneeboard images embedded in the mission are not available (mission file not accessible on this PC). Your own Saved Games kneeboard images are shown.");
        AddFolderImages(kb, kneeboardDirs, type);
        return kb;
    }

    /// <summary>
    /// Kneeboard folder names per module, used when a variant has no folder of its own. DCS names the folder after
    /// the unit type (taken from the modules' entry.lua make_flyable); the other entries are variants of the same
    /// module and short names people commonly give the folder. Windows ignores case.
    /// </summary>
    static readonly string[][] ModuleFamilies =
    {
        new[] { "A-10C_2", "A-10C", "A-10C II" },
        new[] { "AH-64D_BLK_II", "AH-64D" },
        new[] { "AJS37", "AJS-37" },
        new[] { "AV8BNA", "AV-8B" },
        new[] { "C-130J-30", "C-130J" },
        new[] { "CH-47Fbl1", "CH-47F" },
        new[] { "F-14B", "F-14BU", "F-14A-135-GR", "F-14A-135-GR-Early", "F-14A-95-GR", "F-14A", "F-14" },
        new[] { "F-15ESE", "F-15E" },
        new[] { "F-16C_50", "F-16C" },
        new[] { "F-5E-3", "F-5E-3_FC", "F-5E" },
        new[] { "F-86F Sabre", "F-86F_FC", "F-86F" },
        new[] { "F4U-1D", "F4U-1D_CW" },
        new[] { "FA-18C_hornet", "FA-18C", "F-18C" },
        new[] { "Ka-50_3", "Ka-50", "Ka-50 III" },
        new[] { "Mi-8MT", "Mi-8MTV2" },
        new[] { "Mirage-F1EE", "Mirage-F1CE", "Mirage-F1BE", "Mirage-F1" },
        new[] { "OH58D", "OH-58D" },
        new[] { "P-51D", "P-51D-30-NA" },
        new[] { "SA342M", "SA342L", "SA342Mistral", "SA342Minigun", "SA342" },
        new[] { "SpitfireLFMkIX", "SpitfireLFMkIXCW" },
    };

    /// <summary>The aircraft's own folder if it has images, otherwise the first sibling variant's folder that has.</summary>
    static (string Name, string[] Files)? ModuleFolder(string kneeboardDir, string type)
    {
        if (type.Length == 0) return null;
        var family = ModuleFamilies.FirstOrDefault(f => f.Contains(type, StringComparer.OrdinalIgnoreCase)) ?? Array.Empty<string>();
        foreach (var name in family.Prepend(type))
        {
            var folder = Path.Combine(kneeboardDir, name);
            if (!Directory.Exists(folder)) continue;
            var files = Directory.GetFiles(folder).Where(MissionReader.IsImage).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length > 0) return (name, files);
        }
        return null;
    }

    /// <summary>Adds Saved Games\DCS*\Kneeboard\&lt;module&gt; then Kneeboard\ images.</summary>
    public static void AddFolderImages(Kneeboard kb, IEnumerable<string> kneeboardDirs, string type)
    {
        var images = new List<(string Name, byte[] Data, string Source, Func<byte[]> Load)>();
        static Func<byte[]> Loader(string file) => () => File.ReadAllBytes(file);
        foreach (var dir in kneeboardDirs.Where(Directory.Exists))
        {
            if (ModuleFolder(dir, type) is { } module)
                foreach (var f in module.Files)
                    images.Add((Path.GetFileName(f), File.ReadAllBytes(f), $"Kneeboard\\{module.Name}", Loader(f)));
            foreach (var f in Directory.GetFiles(dir).Where(MissionReader.IsImage).Order(StringComparer.OrdinalIgnoreCase))
                images.Add((Path.GetFileName(f), File.ReadAllBytes(f), "Kneeboard", Loader(f)));
        }
        AddImages(kb, images);
    }

    static void AddImages(Kneeboard kb, IEnumerable<(string Name, byte[] Data, string Source, Func<byte[]> Load)> images)
    {
        foreach (var (name, data, source, load) in images)
        {
            string hash = Convert.ToHexString(SHA256.HashData(data))[..32].ToLowerInvariant();
            if (kb.Images.ContainsKey(hash)) continue; // same picture in two places
            kb.Images[hash] = load;
            string mime = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            kb.Pages.Add(new KneeboardPage("img-" + hash[..12], "image", Path.GetFileNameWithoutExtension(name), source, null, hash, mime, data.Length));
        }
    }

    static readonly System.Text.Json.JsonSerializerOptions ManifestJson = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The "kb" message exactly as tablets receive it (images travel separately by hash).</summary>
    public static string ToManifestJson(Kneeboard kb)
    {
        var o = new JsonObject
        {
            ["t"] = "kb",
            ["key"] = kb.Key,
            ["mission"] = kb.Mission,
            ["aircraft"] = kb.Aircraft,
            ["unit"] = kb.Unit,
            ["warnings"] = new JsonArray(kb.Warnings.Select(w => (JsonNode)JsonValue.Create(w)!).ToArray()),
            ["pages"] = System.Text.Json.JsonSerializer.SerializeToNode(kb.Pages, ManifestJson),
        };
        return o.ToJsonString();
    }

    static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(((seconds % 86400) + 86400) % 86400);
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    static JsonObject Briefing(MissionReader r, PlayerSlot? slot, (double Lat, double Lon)? bull)
    {
        var m = r.Mission;
        string side = slot?.Coalition ?? "blue";
        string taskKey = side switch { "red" => "descriptionRedTask", "neutrals" => "descriptionNeutralsTask", _ => "descriptionBlueTask" };
        var date = m.Table("date");
        var o = new JsonObject
        {
            ["mission"] = r.Text(m["sortie"]) is { Length: > 0 } s ? s : Path.GetFileNameWithoutExtension(r.Path),
            ["theatre"] = m.Str("theatre") ?? "",
            ["coalition"] = side,
            ["date"] = date == null ? "" : $"{date.Num("Year"):0000}-{date.Num("Month"):00}-{date.Num("Day"):00}",
            ["startTime"] = Clock(m.Num("start_time") ?? 0),
            ["description"] = r.Text(m["descriptionText"]),
            ["task"] = r.Text(m[taskKey]),
        };
        if (bull is { } b) o["bullseye"] = new JsonObject { ["lat"] = b.Lat, ["lon"] = b.Lon };

        if (m.Table("weather") is { } w)
        {
            var wo = new JsonObject();
            if (w.Table("season")?.Num("temperature") is { } tc) wo["temperatureC"] = tc;
            if (w.Num("qnh") is { } qnh) { wo["qnhInHg"] = Math.Round(qnh / 25.4, 2); wo["qnhHpa"] = Math.Round(qnh * 1.333224); }
            if (w.Table("wind") is { } wind)
            {
                var winds = new JsonArray();
                foreach (var (key, label) in new[] { ("atGround", "Ground"), ("at2000", "6,600 ft"), ("at8000", "26,000 ft") })
                    if (wind.Table(key) is { } wl)
                        // mission files store the direction the wind blows TO; pilots want FROM
                        winds.Add(new JsonObject
                        {
                            ["level"] = label,
                            ["fromDeg"] = Math.Round(((wl.Num("dir") ?? 0) + 180) % 360),
                            ["kts"] = Math.Round((wl.Num("speed") ?? 0) * Kts),
                        });
                wo["winds"] = winds;
            }
            if (w.Table("clouds") is { } c)
                wo["clouds"] = new JsonObject
                {
                    ["baseFt"] = Math.Round((c.Num("base") ?? 0) * Ft / 100) * 100,
                    ["preset"] = c.Str("preset") ?? "",
                    ["density"] = c.Num("density") ?? 0,
                    ["precipitation"] = (c.Num("iprecptns") ?? 0) switch { 1 => "rain", 2 => "thunderstorm", 3 => "snow", 4 => "snowstorm", _ => "" },
                };
            if (w.Table("visibility")?.Num("distance") is { } vis) wo["visibilityKm"] = Math.Round(vis / 1000.0, 1);
            if (w.Bool("enable_fog") == true && w.Table("fog") is { } fog) wo["fogVisibilityM"] = fog.Num("visibility") ?? 0;
            o["weather"] = wo;
        }

        if (slot != null)
        {
            var flight = new JsonArray();
            foreach (var u in slot.Group.Table("units")?.Tables() ?? Enumerable.Empty<LuaTable>())
            {
                string callsign = u["callsign"] is LuaTable cs ? r.Text(cs["name"]) : r.Text(u["callsign"]);
                flight.Add(new JsonObject
                {
                    ["name"] = r.Text(u["name"]),
                    ["callsign"] = callsign,
                    ["type"] = u.Str("type") ?? "",
                    ["onboard"] = r.Text(u["onboard_num"]),
                    ["you"] = ReferenceEquals(u, slot.Unit),
                });
            }
            o["flight"] = new JsonObject
            {
                ["group"] = r.Text(slot.Group["name"]),
                ["frequencyMHz"] = slot.Group.Num("frequency") ?? 0,
                ["modulation"] = (slot.Group.Num("modulation") ?? 0) == 1 ? "FM" : "AM",
                ["members"] = flight,
            };
        }
        return o;
    }

    static JsonObject Route(MissionReader r, PlayerSlot slot, List<LuaTable> pts, (double Lat, double Lon)[]? geo)
    {
        double start = r.Mission.Num("start_time") ?? 0;
        var arr = new JsonArray();
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var o = new JsonObject
            {
                ["n"] = i,
                ["name"] = r.Text(p["name"]),
                ["type"] = p.Str("type") ?? "",
                ["altFt"] = Math.Round((p.Num("alt") ?? 0) * Ft),
                ["altType"] = p.Str("alt_type") ?? "BARO",
                ["speedKts"] = Math.Round((p.Num("speed") ?? 0) * Kts),
                ["eta"] = Clock(start + (p.Num("ETA") ?? 0)),
            };
            if (geo != null && i < geo.Length) { o["lat"] = geo[i].Lat; o["lon"] = geo[i].Lon; }
            arr.Add(o);
        }
        return new JsonObject { ["group"] = r.Text(slot.Group["name"]), ["points"] = arr };
    }

    static JsonObject? Radios(PlayerSlot slot)
    {
        if (slot.Unit.Table("Radio") is not { } radio) return null;
        var radios = new JsonArray();
        int idx = 0;
        foreach (var rt in radio.Array())
        {
            idx++;
            if (rt is not LuaTable t || t.Table("channels") is not { } ch) continue;
            var mods = t.Table("modulations");
            var chans = new JsonArray();
            foreach (var kv in ch.Map.Where(k => k.Key is double).OrderBy(k => (double)k.Key))
                if (kv.Value is double mhz)
                    chans.Add(new JsonObject
                    {
                        ["ch"] = (int)(double)kv.Key,
                        ["mhz"] = Math.Round(mhz, 3),
                        ["mod"] = (mods?[(int)(double)kv.Key] as double?) == 1 ? "FM" : "AM",
                    });
            if (chans.Count > 0) radios.Add(new JsonObject { ["name"] = $"Radio {idx}", ["channels"] = chans });
        }
        return radios.Count == 0 ? null : new JsonObject { ["radios"] = radios };
    }
}
