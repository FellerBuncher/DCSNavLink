using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace DCSNavLink.Core.Mission;

/// <summary>The player's unit inside a mission file.</summary>
public sealed record PlayerSlot(string Coalition, string Category, LuaTable Group, LuaTable Unit);

/// <summary>
/// A DCS mission: either read from a .miz (zip: mission table, dictionary, kneeboard images) or received from
/// DCS memory as JSON via the GUI hook (works for multiplayer clients and missions whose file is not readable);
/// in the latter case the .miz, when readable, still supplies the dictionary and kneeboard images.
/// </summary>
public sealed class MissionReader
{
    /// <summary>The .miz path; may not exist when the mission came from DCS memory.</summary>
    public string Path { get; }
    public LuaTable Mission { get; }
    /// <summary>True when the .miz could be opened (needed for embedded kneeboard images).</summary>
    public bool FileReadable { get; }
    readonly Dictionary<string, string> _dict = new(StringComparer.Ordinal);

    public MissionReader(string mizPath)
    {
        Path = mizPath;
        using var zip = ZipFile.OpenRead(mizPath);
        Mission = LuaParser.ParseTable(ReadEntry(zip, "mission") ?? throw new InvalidDataException("not a DCS mission (no 'mission' entry)"), "mission");
        ReadDictionary(zip);
        FileReadable = true;
    }

    /// <summary>Mission subset sent by the GUI hook (net.lua2json of DCS.getCurrentMission()).</summary>
    public MissionReader(System.Text.Json.Nodes.JsonObject missionJson, string? mizPath)
    {
        Path = mizPath ?? "";
        Mission = FromJson(missionJson) as LuaTable ?? new LuaTable();
        if (Mission.Table("dictionary") is { } d)
            foreach (var kv in d.Map)
                if (kv.Key is string k && kv.Value is string v) _dict[k] = v;
        if (!string.IsNullOrEmpty(mizPath) && File.Exists(mizPath))
        {
            try
            {
                using var zip = ZipFile.OpenRead(mizPath);
                ReadDictionary(zip);
                FileReadable = true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
    }

    void ReadDictionary(ZipArchive zip)
    {
        var dictSrc = ReadEntry(zip, "l10n/DEFAULT/dictionary");
        if (dictSrc != null && LuaParser.ParseAssignments(dictSrc).GetValueOrDefault("dictionary") is LuaTable d)
            foreach (var kv in d.Map)
                if (kv.Key is string k && kv.Value is string v) _dict.TryAdd(k, v);
    }

    /// <summary>JSON -> the same shape the Lua parser produces (arrays become 1-based tables, numeric keys numbers).</summary>
    static object? FromJson(System.Text.Json.Nodes.JsonNode? n)
    {
        switch (n)
        {
            case null: return null;
            case System.Text.Json.Nodes.JsonObject o:
                var t = new LuaTable();
                foreach (var kv in o)
                {
                    object key = double.TryParse(kv.Key, NumberStyles.Float, CultureInfo.InvariantCulture, out double dk) && dk == Math.Floor(dk)
                        ? dk : kv.Key;
                    t.Map[key] = FromJson(kv.Value);
                }
                return t;
            case System.Text.Json.Nodes.JsonArray a:
                var arr = new LuaTable();
                for (int i = 0; i < a.Count; i++) arr.Map[(double)(i + 1)] = FromJson(a[i]);
                return arr;
            case System.Text.Json.Nodes.JsonValue v:
                if (v.TryGetValue<bool>(out bool b)) return b;
                if (v.TryGetValue<double>(out double num)) return num;
                if (v.TryGetValue<string>(out string? s)) return s;
                return v.ToString();
        }
        return null;
    }

    static string? ReadEntry(ZipArchive zip, string name)
    {
        var e = zip.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(name, StringComparison.OrdinalIgnoreCase));
        if (e == null) return null;
        using var r = new StreamReader(e.Open(), Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>Resolves "DictKey_..." references through the localisation dictionary.</summary>
    public string Text(object? v) => v switch
    {
        string s when s.StartsWith("DictKey_", StringComparison.Ordinal) => _dict.GetValueOrDefault(s, ""),
        string s => s,
        double d => d.ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    public IEnumerable<PlayerSlot> AllUnits()
    {
        var coalitions = Mission.Table("coalition");
        if (coalitions == null) yield break;
        foreach (var side in new[] { "blue", "red", "neutrals" })
        {
            var countries = coalitions.Table(side)?.Table("country");
            if (countries == null) continue;
            foreach (var country in countries.Tables())
                foreach (var cat in new[] { "plane", "helicopter" })
                {
                    var groups = country.Table(cat)?.Table("group");
                    if (groups == null) continue;
                    foreach (var g in groups.Tables())
                        foreach (var u in g.Table("units")?.Tables() ?? Enumerable.Empty<LuaTable>())
                            yield return new PlayerSlot(side, cat, g, u);
                }
        }
    }

    /// <summary>Finds the player's unit: mission unitId (GUI hook) > unit name > group name > single Player/Client of that type.</summary>
    public PlayerSlot? FindPlayer(string? unitId, string? unitName, string? groupName, string? unitType)
    {
        var all = AllUnits().ToList();
        if (double.TryParse(unitId, NumberStyles.Float, CultureInfo.InvariantCulture, out double id))
            if (all.FirstOrDefault(s => s.Unit.Num("unitId") == id) is { } byId) return byId;
        if (!string.IsNullOrEmpty(unitName) && all.FirstOrDefault(s => Text(s.Unit["name"]) == unitName) is { } byName) return byName;
        if (!string.IsNullOrEmpty(groupName))
        {
            var inGroup = all.Where(s => Text(s.Group["name"]) == groupName).ToList();
            if (inGroup.FirstOrDefault(s => s.Unit.Str("skill") is "Player" or "Client") is { } g) return g;
            if (inGroup.Count > 0) return inGroup[0];
        }
        var players = all.Where(s => s.Unit.Str("skill") == "Player").ToList();
        if (players.Count == 1) return players[0];
        var clients = all.Where(s => s.Unit.Str("skill") is "Client" or "Player"
                                     && (unitType == null || string.Equals(s.Unit.Str("type"), unitType, StringComparison.OrdinalIgnoreCase))).ToList();
        return clients.Count == 1 ? clients[0] : null;
    }

    /// <summary>Kneeboard images embedded in the mission: KNEEBOARD/&lt;type&gt;/IMAGES first, then KNEEBOARD/IMAGES.</summary>
    /// <summary>Returns bytes (for hashing) and a loader that re-reads the entry from the .miz later.</summary>
    public List<(string Name, byte[] Data, string Source, Func<byte[]> Load)> KneeboardImages(string? unitType)
    {
        var list = new List<(string, byte[], string, Func<byte[]>)>();
        string miz = Path;
        Func<byte[]> Loader(string entry) => () =>
        {
            using var z = ZipFile.OpenRead(miz);
            return Read(z.Entries.First(e => e.FullName == entry));
        };
        using var zip = ZipFile.OpenRead(Path);
        IEnumerable<ZipArchiveEntry> Under(string prefix) => zip.Entries
            .Where(e => e.FullName.Replace('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsImage(e.Name))
            .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(unitType))
            foreach (var e in Under($"KNEEBOARD/{unitType}/IMAGES/")) list.Add((e.Name, Read(e), $"Mission ({unitType})", Loader(e.FullName)));
        foreach (var e in Under("KNEEBOARD/IMAGES/")) list.Add((e.Name, Read(e), "Mission", Loader(e.FullName)));
        return list;

        static byte[] Read(ZipArchiveEntry e)
        {
            using var ms = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(ms);
            return ms.ToArray();
        }
    }

    public static bool IsImage(string name) =>
        name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
}
