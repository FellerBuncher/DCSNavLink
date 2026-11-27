using System.IO.Compression;
using System.Text;

namespace DCSNavLink.Tests;

/// <summary>Writes a small but realistic .miz (same Lua serialisation style as the DCS mission editor). Shared with the E2E check.</summary>
public static class MizFactory
{
    public static readonly byte[] TypeImage = Png(0x11);
    public static readonly byte[] GeneralImage = Png(0x22);

    /// <summary>Minimal valid-looking PNG bytes (content only matters for hashing).</summary>
    static byte[] Png(byte marker) => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, marker, marker, 1, 2, 3 };

    public const string Mission = """
mission =
{
    ["sortie"] = "DictKey_sortie_5",
    ["theatre"] = "Caucasus",
    ["start_time"] = 28800,
    ["date"] =
    {
        ["Day"] = 21,
        ["Year"] = 2016,
        ["Month"] = 6,
    }, -- end of ["date"]
    ["descriptionText"] = "DictKey_descriptionText_1",
    ["descriptionBlueTask"] = "Strike the \"bridge\" at Gori.\
Return to Kutaisi.",
    ["descriptionRedTask"] = "",
    ["weather"] =
    {
        ["qnh"] = 760,
        ["season"] = { ["temperature"] = 20, },
        ["wind"] =
        {
            ["atGround"] = { ["speed"] = 5, ["dir"] = 90, },
            ["at2000"] = { ["speed"] = 10.288, ["dir"] = 180, },
            ["at8000"] = { ["speed"] = 20, ["dir"] = 270, },
        }, -- end of ["wind"]
        ["clouds"] = { ["base"] = 1524, ["density"] = 0, ["preset"] = "Preset3", ["iprecptns"] = 0, },
        ["visibility"] = { ["distance"] = 80000, },
        ["enable_fog"] = false,
    }, -- end of ["weather"]
    ["coalition"] =
    {
        ["blue"] =
        {
            ["bullseye"] = { ["y"] = 617414, ["x"] = -291014, },
            ["country"] =
            {
                [1] =
                {
                    ["name"] = "USA",
                    ["plane"] =
                    {
                        ["group"] =
                        {
                            [1] =
                            {
                                ["name"] = "Enfield",
                                ["frequency"] = 251,
                                ["modulation"] = 0,
                                ["route"] =
                                {
                                    ["points"] =
                                    {
                                        [1] = { ["x"] = -284000, ["y"] = 683000, ["alt"] = 45, ["alt_type"] = "BARO", ["speed"] = 138.88, ["ETA"] = 0, ["type"] = "TakeOffParking", ["name"] = "", },
                                        [2] = { ["x"] = -270000, ["y"] = 700000, ["alt"] = 6096, ["alt_type"] = "BARO", ["speed"] = 231.5, ["ETA"] = 330.5, ["type"] = "Turning Point", ["name"] = "DictKey_WptName_7", },
                                        [3] = { ["x"] = -275000, ["y"] = 760000, ["alt"] = 152.4, ["alt_type"] = "RADIO", ["speed"] = 231.5, ["ETA"] = 600, ["type"] = "Turning Point", ["name"] = "TGT", },
                                    }, -- end of ["points"]
                                }, -- end of ["route"]
                                ["units"] =
                                {
                                    [1] =
                                    {
                                        ["unitId"] = 12,
                                        ["name"] = "Enfield-1",
                                        ["type"] = "F-16C_50",
                                        ["skill"] = "Client",
                                        ["onboard_num"] = "010",
                                        ["callsign"] = { [1] = 1, [2] = 1, [3] = 1, ["name"] = "Enfield11", },
                                        ["Radio"] =
                                        {
                                            [1] = { ["channels"] = { [1] = 305, [2] = 264, [3] = 265.5, }, ["modulations"] = { [1] = 0, [2] = 0, [3] = 0, }, },
                                            [2] = { ["channels"] = { [1] = 127.5, [2] = 30.5, }, ["modulations"] = { [1] = 0, [2] = 1, }, },
                                        }, -- end of ["Radio"]
                                    },
                                    [2] = { ["unitId"] = 13, ["name"] = "Enfield-2", ["type"] = "F-16C_50", ["skill"] = "Client", ["onboard_num"] = "011", ["callsign"] = { ["name"] = "Enfield12", }, },
                                }, -- end of ["units"]
                            },
                        }, -- end of ["group"]
                    }, -- end of ["plane"]
                    ["helicopter"] =
                    {
                        ["group"] =
                        {
                            [1] = { ["name"] = "Uzi", ["route"] = { ["points"] = { [1] = { ["x"] = 1, ["y"] = 2, ["alt"] = 0, ["ETA"] = 0, }, }, },
                                    ["units"] = { [1] = { ["unitId"] = 40, ["name"] = "Uzi-1", ["type"] = "AH-64D_BLK_II", ["skill"] = "Client", }, }, },
                        },
                    },
                },
            }, -- end of ["country"]
        }, -- end of ["blue"]
        ["red"] = { ["bullseye"] = { ["y"] = 0, ["x"] = 0, }, ["country"] = {}, },
    }, -- end of ["coalition"]
} -- end of mission
""";

    public const string Dictionary = """
dictionary =
{
    ["DictKey_sortie_5"] = "Operation Test Bridge",
    ["DictKey_descriptionText_1"] = "Red armour is crossing the river.\
Intel: SA-8 near Gori.",
    ["DictKey_WptName_7"] = "IP \226\128\148 PUSH",
} -- end of dictionary
""";

    public static string Write(string dir)
    {
        string path = Path.Combine(dir, "test-mission.miz");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Text(string name, string content)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(content);
        }
        void Bytes(string name, byte[] data)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(data);
        }
        Text("mission", Mission);
        Text("l10n/DEFAULT/dictionary", Dictionary);
        Bytes("KNEEBOARD/F-16C_50/IMAGES/01_viper_card.png", TypeImage);
        Bytes("KNEEBOARD/IMAGES/02_target.png", GeneralImage);
        Bytes("KNEEBOARD/AH-64D_BLK_II/IMAGES/apache_only.png", Png(0x33));
        return path;
    }

    /// <summary>What the GUI hook sends: net.lua2json of the mission subset (Lua arrays become JSON arrays).</summary>
    public static System.Text.Json.Nodes.JsonObject MissionAsHookJson()
    {
        static System.Text.Json.Nodes.JsonNode? ToJson(object? v) => v switch
        {
            DCSNavLink.Core.Mission.LuaTable t when t.Map.Count > 0 && t.Map.Keys.All(k => k is double) &&
                            t.Map.Keys.Cast<double>().OrderBy(d => d).SequenceEqual(Enumerable.Range(1, t.Map.Count).Select(i => (double)i))
                => new System.Text.Json.Nodes.JsonArray(t.Array().Select(ToJson).ToArray()),
            DCSNavLink.Core.Mission.LuaTable t => new System.Text.Json.Nodes.JsonObject(t.Map.Select(kv =>
                new KeyValuePair<string, System.Text.Json.Nodes.JsonNode?>(Convert.ToString(kv.Key, System.Globalization.CultureInfo.InvariantCulture)!, ToJson(kv.Value)))),
            string s => System.Text.Json.Nodes.JsonValue.Create(s),
            double d => System.Text.Json.Nodes.JsonValue.Create(d),
            bool b => System.Text.Json.Nodes.JsonValue.Create(b),
            _ => null,
        };
        return (System.Text.Json.Nodes.JsonObject)ToJson(DCSNavLink.Core.Mission.LuaParser.ParseTable(MizFactory.Mission, "mission"))!;
    }

}
