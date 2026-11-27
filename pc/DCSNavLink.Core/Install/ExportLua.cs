using System.Text;

namespace DCSNavLink.Core.Install;

/// <summary>
/// Edits Saved Games\DCS*\Scripts\Export.lua - never replaces what other tools put there.
///
/// DCSNavLink uses two lines:
///  * <see cref="TopLine"/> as the FIRST line: loads the hook before anything else, so an error in another tool's
///    line (DCS stops executing Export.lua at the first error) cannot prevent DCSNavLink from loading;
///  * <see cref="BottomLine"/> as the LAST line: re-attaches DCSNavLink if a tool loaded in between replaced the
///    export callbacks without passing calls on.
/// Every other line is kept exactly (text, order, line endings, encoding incl. BOM). Uninstall removes only lines
/// containing <see cref="Marker"/>. Older versions appended a single line at the end; it is migrated.
/// </summary>
public static class ExportLua
{
    public const string Marker = "DCSNavLink.lua";

    /// <summary>Comment lines written above <see cref="TopLine"/>. Each contains <see cref="Marker"/> so uninstall removes them.</summary>
    public static readonly string[] TopComment =
    {
        "-- ===== DCSNavLink.lua (start) - added by the DCSNavLink installer =====",
        "-- DCSNavLink.lua: lets the DCSNavLink tablet app read the F10 map / your position and type waypoints into the cockpit.",
        "-- DCSNavLink.lua: keep the next line FIRST in this file: then an error in another tool below cannot stop DCSNavLink.",
        "-- DCSNavLink.lua: all other lines in this file are left exactly as they were. To remove: uninstall DCSNavLink",
        "-- DCSNavLink.lua: (Windows Settings > Apps) or tray menu > Settings > Remove hook. Backup: Export.lua.dcsnavlink.bak",
    };

    /// <summary>Comment lines written above <see cref="BottomLine"/>.</summary>
    public static readonly string[] BottomComment =
    {
        "-- ===== DCSNavLink.lua (end) - added by the DCSNavLink installer =====",
        "-- DCSNavLink.lua: keep the next line LAST in this file: it reconnects DCSNavLink if a tool above replaced the",
        "-- DCSNavLink.lua: export functions without passing calls on. It does nothing otherwise.",
    };

    public const string TopLine =
        "local dcsNavLinkOk, dcsNavLinkErr = pcall(function() dofile(lfs.writedir()..[[Scripts\\DCSNavLink\\DCSNavLink.lua]]) end) " +
        "if not dcsNavLinkOk then log.write(\"DCSNAVLINK\", log.ERROR, tostring(dcsNavLinkErr)) end -- DCSNavLink: keep this line first";

    public const string BottomLine =
        "pcall(function() if DCSNavLink_ensure then DCSNavLink_ensure() end end) -- DCSNavLink.lua: keep this line last";

    public static bool Contains(string text) => text.Contains(Marker, StringComparison.Ordinal);

    static string NewLineOf(string text) => text.Contains("\r\n", StringComparison.Ordinal) || !text.Contains('\n') ? "\r\n" : "\n";

    static List<string> SplitKeepingEndings(string text)
    {
        var lines = new List<string>();
        int pos = 0;
        while (pos < text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            int end = nl < 0 ? text.Length : nl + 1;
            lines.Add(text[pos..end]);
            pos = end;
        }
        return lines;
    }

    static string[] TopBlock => TopComment.Append(TopLine).ToArray();
    static string[] BottomBlock => BottomComment.Append(BottomLine).ToArray();

    /// <summary>True when our commented blocks are exactly first and last and there are no other DCSNavLink lines.</summary>
    public static bool IsCurrent(string text)
    {
        var lines = SplitKeepingEndings(text).Select(l => l.TrimEnd('\r', '\n')).Where(l => l.Trim().Length > 0).ToList();
        int top = TopBlock.Length, bottom = BottomBlock.Length;
        return lines.Count >= top + bottom
               && lines.Take(top).SequenceEqual(TopBlock)
               && lines.Skip(lines.Count - bottom).SequenceEqual(BottomBlock)
               && lines.Count(l => l.Contains(Marker, StringComparison.Ordinal)) == top + bottom;
    }

    /// <summary>Existing text with all DCSNavLink lines removed; every other character unchanged.</summary>
    public static string Remove(string existing) =>
        string.Concat(SplitKeepingEndings(existing).Where(l => !l.Contains(Marker, StringComparison.Ordinal)));

    /// <summary>The edited text: our first line + the other tools' lines as they were + our last line.</summary>
    public static string Apply(string existing)
    {
        if (IsCurrent(existing)) return existing;
        string nl = NewLineOf(existing);
        string rest = Remove(existing);
        if (rest.Length > 0 && !rest.EndsWith('\n')) rest += nl;
        return Block(TopBlock, nl) + rest + Block(BottomBlock, nl);
    }

    static string Block(IEnumerable<string> lines, string nl) => string.Concat(lines.Select(l => l + nl));

    /// <summary>Exact text DCSNavLink writes around the other tools' lines (for tests and diagnostics).</summary>
    public static string Expected(string otherLines, string nl = "\r\n") => Block(TopBlock, nl) + otherLines + Block(BottomBlock, nl);

    /// <summary>Reads a file and reports its encoding (BOM detection, default UTF-8 without BOM).</summary>
    public static (string Text, Encoding Encoding) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Encoding enc = new UTF8Encoding(false);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) enc = new UTF8Encoding(true);
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) enc = new UnicodeEncoding(false, true);
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) enc = new UnicodeEncoding(true, true);
        int bom = enc.GetPreamble().Length;
        return (enc.GetString(bytes, bom, bytes.Length - bom), enc);
    }

    static void WriteKeepingEncoding(string path, string text, Encoding enc)
    {
        string tmp = path + ".dcsnavlink.tmp";
        File.WriteAllText(tmp, text, enc); // writes the same BOM (or none) as before
        File.Move(tmp, path, true);
    }

    /// <summary>Installs or migrates our two lines. Creates the file if missing. Returns true if it changed.</summary>
    public static bool AddTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, Apply(""), new UTF8Encoding(false));
            return true;
        }
        var (text, enc) = Read(path);
        string updated = Apply(text);
        if (updated == text) return false;
        File.Copy(path, path + ".dcsnavlink.bak", true); // pre-edit copy, just in case
        WriteKeepingEncoding(path, updated, enc);
        return true;
    }

    /// <summary>Removes our line(s), keeping the file's encoding and line endings. Returns true if it changed.</summary>
    public static bool RemoveFrom(string path)
    {
        if (!File.Exists(path)) return false;
        var (text, enc) = Read(path);
        string cleaned = Remove(text);
        if (cleaned == text) return false;
        WriteKeepingEncoding(path, cleaned, enc);
        return true;
    }
}
