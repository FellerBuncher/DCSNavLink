using System.Text.Json.Nodes;

namespace DCSNavLink.Core.Storage;

public sealed record NavFileInfo(string Name, long Size, DateTime ModifiedUtc);

public enum SaveResult { Saved, Exists }

/// <summary>
/// Waypoint / flight-plan files the tablets save through the PC, in a user-chosen folder
/// (typically inside OneDrive, Synology Drive, Dropbox... so they sync between PCs and squadron mates).
///  * only "*.dcsnav.json" files directly in that folder are listed / read / written
///  * names are sanitised; a name can never escape the folder
///  * content must be a DCSNavLink document (format "dcsnavlink-1") and at most 3 MB
///  * writes are atomic (temp file + rename in the same folder) so a sync client never uploads half a file,
///    and retried briefly when a sync client holds a lock
///  * an existing file is only replaced when the caller explicitly asks for it
/// </summary>
public sealed class NavFileStore(string folder)
{
    public const string Extension = ".dcsnav.json";
    public const string Format = "dcsnavlink-1";
    public const int MaxBytes = 3 * 1024 * 1024;
    public string Folder { get; } = Path.GetFullPath(folder);

    public static string SafeName(string? name)
    {
        string n = (name ?? "").Trim();
        if (n.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) n = n[..^Extension.Length];
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        n = new string(n.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (n.Length > 80) n = n[..80].TrimEnd(' ', '.');
        // reserved device names on Windows
        string upper = n.ToUpperInvariant();
        if (upper is "CON" or "PRN" or "AUX" or "NUL" || (upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && char.IsDigit(upper[3])))
            n = "_" + n;
        return n.Length == 0 ? "untitled" : n;
    }

    string PathFor(string name)
    {
        var p = Path.GetFullPath(Path.Combine(Folder, SafeName(name) + Extension));
        if (!string.Equals(Path.GetDirectoryName(p), Folder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("file name escapes the data folder");
        return p;
    }

    public List<NavFileInfo> List()
    {
        if (!Directory.Exists(Folder)) return new();
        return new DirectoryInfo(Folder).EnumerateFiles("*" + Extension, SearchOption.TopDirectoryOnly)
            .Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden))
            .Select(f => new NavFileInfo(f.Name[..^Extension.Length], f.Length, f.LastWriteTimeUtc))
            .OrderByDescending(f => f.ModifiedUtc)
            .ToList();
    }

    /// <summary>Validates and writes. Returns Exists (and writes nothing) when the file exists and overwrite is false.</summary>
    public SaveResult Save(string name, JsonObject content, bool overwrite)
    {
        if ((string?)content["format"] != Format) throw new InvalidDataException($"not a DCSNavLink file (format must be '{Format}')");
        if (content["waypoints"] is not JsonArray && content["plans"] is not JsonArray) throw new InvalidDataException("file has no waypoints or plans");
        string json = content.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException("file too large (max 3 MB)");

        Directory.CreateDirectory(Folder);
        string path = PathFor(name);
        if (File.Exists(path) && !overwrite) return SaveResult.Exists;
        string tmp = Path.Combine(Folder, "~" + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp");
        try
        {
            File.WriteAllText(tmp, json, new System.Text.UTF8Encoding(false));
            File.SetAttributes(tmp, File.GetAttributes(tmp) | FileAttributes.Hidden); // keep the temp out of listings
            Retry(() => File.Move(tmp, path, overwrite: true));
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        return SaveResult.Saved;
    }

    public JsonObject Load(string name)
    {
        string path = PathFor(name);
        if (!File.Exists(path)) throw new FileNotFoundException($"'{SafeName(name)}' not found in the data folder");
        if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("file too large (max 3 MB)");
        string text = Retry(() => File.ReadAllText(path));
        var o = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("not a JSON object");
        if ((string?)o["format"] != Format) throw new InvalidDataException("not a DCSNavLink file");
        return o;
    }

    /// <summary>Sync clients (OneDrive, Synology Drive) briefly lock files they upload: retry for ~2 s.</summary>
    static void Retry(Action a) => Retry(() => { a(); return 0; });

    static T Retry<T>(Func<T> f)
    {
        for (int i = 0; ; i++)
        {
            try { return f(); }
            catch (IOException) when (i < 8) { Thread.Sleep(250); }
            catch (UnauthorizedAccessException) when (i < 8) { Thread.Sleep(250); }
        }
    }

    /// <summary>Checks the folder exists (creates it) and is writable. Returns an error message or null.</summary>
    public static string? CheckWritable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".dcsnavlink-write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
