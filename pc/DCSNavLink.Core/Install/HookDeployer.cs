using System.Runtime.InteropServices;

namespace DCSNavLink.Core.Install;

/// <summary>Finds DCS Saved Games profiles and installs/removes the Lua hook in them. Used by the tray app and Setup.</summary>
public static class HookDeployer
{
    /// <summary>The user's Saved Games folder (honours a relocated folder). DCSNAVLINK_SAVEDGAMES overrides it (tests).</summary>
    public static string SavedGamesRoot()
    {
        if (Environment.GetEnvironmentVariable("DCSNAVLINK_SAVEDGAMES") is { Length: > 0 } o) return o;
        if (OperatingSystem.IsWindows())
        {
            var id = new Guid("4C5C32FF-BB9D-43b0-B5B4-2D72E54EAAA4"); // FOLDERID_SavedGames
            if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) == 0)
            {
                try { return Marshal.PtrToStringUni(p)!; }
                finally { Marshal.FreeCoTaskMem(p); }
            }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");
    }

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Saved Games\DCS, DCS.openbeta, ... that look like real DCS profiles, plus <paramref name="extra"/>.</summary>
    public static List<string> FindSavedGames(IEnumerable<string>? extra = null)
    {
        var root = SavedGamesRoot();
        var dirs = new List<string>();
        if (Directory.Exists(root))
            dirs.AddRange(Directory.GetDirectories(root, "DCS*")
                .Where(d => Directory.Exists(Path.Combine(d, "Config")) || Directory.Exists(Path.Combine(d, "Scripts"))));
        if (extra != null) dirs.AddRange(extra.Where(Directory.Exists));
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string ExportPath(string savedGames) => Path.Combine(savedGames, "Scripts", "Export.lua");

    public const string GuiHookFile = "DCSNavLinkHook.lua";

    public static bool IsInstalled(string savedGames)
    {
        var export = ExportPath(savedGames);
        return File.Exists(Path.Combine(savedGames, "Scripts", "DCSNavLink", "DCSNavLink.lua"))
               && File.Exists(Path.Combine(savedGames, "Scripts", "Hooks", GuiHookFile))
               && File.Exists(export) && ExportLua.Contains(ExportLua.Read(export).Text);
    }

    /// <summary>State of one DCS profile compared with the hook files this version ships.</summary>
    public sealed record HookCheck(string Profile, bool HasTrace, IReadOnlyList<string> Issues)
    {
        public bool Ok => Issues.Count == 0;
    }

    /// <summary>
    /// Compares a profile with <paramref name="scriptsSourceDir"/> (mirrors Saved Games\DCS\Scripts: DCSNavLink\* and
    /// Hooks\DCSNavLinkHook.lua): every hook file byte-identical, Export.lua with our commented first/last lines.
    /// </summary>
    public static HookCheck Check(string scriptsSourceDir, string savedGames)
    {
        var issues = new List<string>();
        var exportSrc = Path.Combine(scriptsSourceDir, "DCSNavLink");
        var exportDst = Path.Combine(savedGames, "Scripts", "DCSNavLink");
        foreach (var f in Directory.Exists(exportSrc) ? Directory.GetFiles(exportSrc) : Array.Empty<string>())
        {
            string dst = Path.Combine(exportDst, Path.GetFileName(f));
            if (!File.Exists(dst)) issues.Add($"export script file missing: {Path.GetFileName(f)}");
            else if (!SameBytes(f, dst)) issues.Add($"export script file outdated: {Path.GetFileName(f)}");
        }
        var guiSrc = Path.Combine(scriptsSourceDir, "Hooks", GuiHookFile);
        var guiDst = Path.Combine(savedGames, "Scripts", "Hooks", GuiHookFile);
        if (File.Exists(guiSrc))
        {
            if (!File.Exists(guiDst)) issues.Add("GUI hook missing (kneeboard / flight detection)");
            else if (!SameBytes(guiSrc, guiDst)) issues.Add("GUI hook outdated");
        }
        var export = ExportPath(savedGames);
        bool marker = false;
        if (!File.Exists(export)) issues.Add("Export.lua missing");
        else
        {
            string text = ExportLua.Read(export).Text;
            marker = ExportLua.Contains(text);
            if (!marker) issues.Add("Export.lua has no DCSNavLink lines (another installer may have rewritten it)");
            else if (!ExportLua.IsCurrent(text)) issues.Add("Export.lua: DCSNavLink lines are an older layout or not first/last");
        }
        bool trace = Directory.Exists(exportDst) || File.Exists(guiDst) || marker;
        return new HookCheck(savedGames, trace, issues);
    }

    static bool SameBytes(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        return fa.Length == fb.Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }

    /// <summary>Fixes only what <see cref="Check"/> reports. Other tools' files and Export.lua lines are never touched.</summary>
    static void Repair(string scriptsSourceDir, string sg)
    {
        var exportSrc = Path.Combine(scriptsSourceDir, "DCSNavLink");
        var dest = Path.Combine(sg, "Scripts", "DCSNavLink");
        Directory.CreateDirectory(dest);
        foreach (var f in Directory.GetFiles(exportSrc))
        {
            string d = Path.Combine(dest, Path.GetFileName(f));
            if (!File.Exists(d) || !SameBytes(f, d)) File.Copy(f, d, true);
        }
        var guiSrc = Path.Combine(scriptsSourceDir, "Hooks", GuiHookFile);
        if (File.Exists(guiSrc))
        {
            var hooks = Path.Combine(sg, "Scripts", "Hooks");
            Directory.CreateDirectory(hooks);
            string d = Path.Combine(hooks, GuiHookFile);
            if (!File.Exists(d) || !SameBytes(guiSrc, d)) File.Copy(guiSrc, d, true); // our own file; other hooks untouched
        }
        ExportLua.AddTo(ExportPath(sg)); // no-op when already current; otherwise edits (never replaces) Export.lua
    }

    /// <summary>
    /// Install / update: checks each profile, repairs what is wrong, checks again and reports per profile
    /// "up to date", "fixed: ..." or "STILL WRONG: ...".
    /// </summary>
    public static List<string> Install(string scriptsSourceDir, IEnumerable<string> savedGames)
    {
        var report = new List<string>();
        if (!Directory.Exists(Path.Combine(scriptsSourceDir, "DCSNavLink"))) { report.Add("Hook files missing: " + scriptsSourceDir); return report; }
        foreach (var sg in savedGames)
            report.Add(CheckAndRepair(scriptsSourceDir, sg));
        return report;
    }

    /// <summary>Like <see cref="Install"/>, but only for profiles where DCSNavLink was installed before (start-up / update check).</summary>
    public static List<string> RepairInstalled(string scriptsSourceDir, IEnumerable<string> savedGames, out int fixedCount)
    {
        var report = new List<string>();
        fixedCount = 0;
        if (!Directory.Exists(Path.Combine(scriptsSourceDir, "DCSNavLink"))) return report;
        foreach (var sg in savedGames)
        {
            var before = Check(scriptsSourceDir, sg);
            if (!before.HasTrace) { report.Add($"{sg}: not installed (use Install / update DCS hook to add it)"); continue; }
            if (before.Ok) { report.Add($"{sg}: up to date"); continue; }
            fixedCount++;
            report.Add(CheckAndRepair(scriptsSourceDir, sg, before));
        }
        return report;
    }

    static string CheckAndRepair(string scriptsSourceDir, string sg, HookCheck? before = null)
    {
        try
        {
            before ??= Check(scriptsSourceDir, sg);
            if (before.Ok) return $"{sg}: up to date (Export.lua and hooks checked)";
            Repair(scriptsSourceDir, sg);
            var after = Check(scriptsSourceDir, sg);
            return after.Ok
                ? $"{sg}: fixed: {string.Join("; ", before.Issues)}"
                : $"{sg}: STILL WRONG after repair: {string.Join("; ", after.Issues)}";
        }
        catch (Exception ex) { return $"{sg}: FAILED: {ex.Message}"; }
    }

    /// <summary>Removes our Export.lua line and the Scripts\DCSNavLink folder.</summary>
    public static List<string> Uninstall(IEnumerable<string> savedGames)
    {
        var report = new List<string>();
        foreach (var sg in savedGames)
        {
            try
            {
                bool edited = ExportLua.RemoveFrom(ExportPath(sg));
                var dir = Path.Combine(sg, "Scripts", "DCSNavLink");
                bool had = Directory.Exists(dir);
                if (had) Directory.Delete(dir, true);
                var gui = Path.Combine(sg, "Scripts", "Hooks", GuiHookFile);
                if (File.Exists(gui)) { File.Delete(gui); had = true; }
                if (edited || had) report.Add("Removed: " + sg);
            }
            catch (Exception ex) { report.Add($"FAILED {sg}: {ex.Message}"); }
        }
        return report;
    }
}
