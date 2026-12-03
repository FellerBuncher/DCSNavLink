using System.Globalization;
using System.Text;

namespace DCSNavLink.Core.Dcs;

/// <summary>Status line from the Lua hook: I|model|seat|f10|busy|idx|count|batch|unitName|groupName</summary>
public sealed record DcsStatus(string Model, string Seat, bool F10, bool Busy, int CmdIndex, int CmdCount, string Batch,
    string UnitName = "", string GroupName = "");
/// <summary>From the GUI hook: M|unitId|unitType|missionPath (all empty = no flight).</summary>
public sealed record DcsMission(string UnitId, string UnitType, string MissionPath)
{
    // multiplayer servers can report no mission file path while the player is in a slot
    public bool InFlight => MissionPath.Length > 0 || UnitId.Length > 0;
}
/// <summary>From the GUI hook: one chunk of the mission subset JSON (J|id|i|n|data).</summary>
public sealed record DcsMissionChunk(string Id, int Index, int Count, string Data);
/// <summary>Diagnostics: chunk of the raw cockpit display texts (Y|req|i|n|data).</summary>
public sealed record DcsDumpChunk(string RequestId, int Index, int Count, string Data);
/// <summary>From the GUI hook: a diagnostic (X|what|message), e.g. a DCS API that is unavailable.</summary>
public sealed record DcsDiagnostic(string What, string Message);
/// <summary>Answer to a G request: mission-editor x,y converted to lat,lon.</summary>
public sealed record DcsGeo(string RequestId, (double Lat, double Lon)[] Points);
/// <summary>Camera line: P|lat|lon|elev|alt|f10</summary>
public sealed record DcsCamera(double Lat, double Lon, double ElevM, double CamAltM, bool F10);
public sealed record DcsElevations(string RequestId, double[] ElevM);
/// <summary>Answer to an A request: own-ship snapshot as JSON (A|req|json).</summary>
public sealed record DcsSnapshot(string RequestId, string Json);
public sealed record DcsBatchDone(string Batch, string State, string Message);

/// <summary>Encodes/decodes the tiny pipe-separated localhost protocol spoken with DCSNavLink.lua.</summary>
public static class DcsCodec
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const int MaxChunkChars = 8000;

    public static object? Parse(string line)
    {
        if (line.Length < 1) return null;
        var f = line.Split('|');
        try
        {
            switch (line[0])
            {
                case 'I' when f.Length >= 8:
                    return new DcsStatus(f[1], f[2], f[3] == "1", f[4] == "1", Int(f[5]), Int(f[6]), f[7],
                        f.Length > 8 ? f[8] : "", f.Length > 9 ? f[9] : "");
                case 'M':
                    // path is last and may itself contain '|' in theory -> split into at most 4 parts
                    var m = line.Split('|', 4);
                    return m.Length == 4 ? new DcsMission(m[1], m[2], m[3]) : null;
                case 'J':
                    var j = line.Split('|', 5); // JSON data may contain '|'
                    return j.Length == 5 ? new DcsMissionChunk(j[1], Int(j[2]), Int(j[3]), j[4]) : null;
                case 'A':
                    var a = line.Split('|', 3);
                    return a.Length == 3 ? new DcsSnapshot(a[1], a[2]) : null;
                case 'Y':
                    var y = line.Split('|', 5);
                    return y.Length == 5 ? new DcsDumpChunk(y[1], Int(y[2]), Int(y[3]), y[4]) : null;
                case 'X':
                    var x = line.Split('|', 3);
                    return x.Length == 3 ? new DcsDiagnostic(x[1], x[2]) : null;
                case 'G' when f.Length >= 3:
                    return new DcsGeo(f[1], f[2].Length == 0 ? Array.Empty<(double, double)>() : f[2].Split(';').Select(p =>
                    {
                        var ll = p.Split(',');
                        return (Dbl(ll[0]), Dbl(ll[1]));
                    }).ToArray());
                case 'P' when f.Length >= 6:
                    return new DcsCamera(Dbl(f[1]), Dbl(f[2]), Dbl(f[3]), Dbl(f[4]), f[5] == "1");
                case 'E' when f.Length >= 3:
                    return new DcsElevations(f[1], f[2].Length == 0 ? Array.Empty<double>() : f[2].Split(';').Select(Dbl).ToArray());
                case 'D' when f.Length >= 3:
                    return new DcsBatchDone(f[1], f[2], f.Length > 3 ? f[3] : "");
            }
        }
        catch (FormatException) { }
        return null;
    }

    public static string Heartbeat(int cameraHz) => "H|" + Math.Clamp(cameraHz, 0, 10).ToString(Inv);
    public static string Crosshair(bool on) => on ? "C|1" : "C|0";
    public const string Stop = "S";

    public static string GeoRequest(string req, IEnumerable<(double X, double Y)> pts) =>
        "G|" + req + "|" + string.Join(";", pts.Select(p => p.X.ToString("F1", Inv) + "," + p.Y.ToString("F1", Inv)));

    public static string ElevationRequest(string req, IEnumerable<(double Lat, double Lon)> pts) =>
        "E|" + req + "|" + string.Join(";", pts.Select(p => p.Lat.ToString("F7", Inv) + "," + p.Lon.ToString("F7", Inv)));

    /// <summary>Routine request (B datagrams, chunked like K): first line routine name, then its payload.</summary>
    public static List<string> ScriptBatch(string batchId, string routine, string payload)
    {
        string text = routine + "\n" + payload;
        var chunks = new List<string>();
        for (int i = 0; i < text.Length; i += MaxChunkChars) chunks.Add(text.Substring(i, Math.Min(MaxChunkChars, text.Length - i)));
        if (chunks.Count == 0) chunks.Add("");
        return chunks.Select((c, i) => $"B|{batchId}|{i + 1}|{chunks.Count}|{c}").ToList();
    }

    /// <summary>Splits a command list into K datagrams of at most MaxChunkChars payload each.</summary>
    public static List<string> KeyBatch(string batchId, IReadOnlyList<KeyCmd> cmds)
    {
        var items = cmds.Select(c => string.Create(Inv,
            $"{c.Dev},{c.Code},{c.Value:0.###},{c.DelayMs},{(c.Depress ? 1 : 0)};")).ToList();
        var chunks = new List<string>();
        var sb = new StringBuilder();
        foreach (var it in items)
        {
            if (sb.Length + it.Length > MaxChunkChars) { chunks.Add(sb.ToString()); sb.Clear(); }
            sb.Append(it);
        }
        if (sb.Length > 0 || chunks.Count == 0) chunks.Add(sb.ToString());
        return chunks.Select((c, i) => $"K|{batchId}|{i + 1}|{chunks.Count}|{c}").ToList();
    }

    static int Int(string s) => int.Parse(s, Inv);
    static double Dbl(string s) => double.Parse(s, Inv);
}
