using DCSNavLink.Core.Install;

namespace DCSNavLink.Server;

/// <summary>Tray-app wrapper around <see cref="HookDeployer"/>: Export.lua is edited (one line appended), never overwritten.</summary>
public static class HookInstaller
{
    static string SourceDir => Path.Combine(AppContext.BaseDirectory, "dcs", "Scripts");

    public static List<string> FindSavedGames(AppSettings s) => HookDeployer.FindSavedGames(s.ExtraSavedGamesDirs);

    public static bool IsInstalled(string savedGames) => HookDeployer.IsInstalled(savedGames);

    public static string Install(AppSettings s)
    {
        var targets = FindSavedGames(s);
        if (targets.Count == 0) return "No DCS Saved Games folder found. Start DCS once, or add the folder in Settings.";
        var report = HookDeployer.Install(SourceDir, targets);
        Log.Info("Hook install: " + string.Join("; ", report));
        return string.Join(Environment.NewLine, report) + Environment.NewLine + "Restart the mission for DCS to load the hook.";
    }

    /// <summary>
    /// Start-up / update check: repairs Export.lua and the hook files in every profile where DCSNavLink was installed
    /// before (other profiles are left alone). Returns how many profiles were fixed.
    /// </summary>
    public static int RepairInstalled(AppSettings s, out List<string> report)
    {
        report = HookDeployer.RepairInstalled(SourceDir, FindSavedGames(s), out int fixedCount);
        Log.Info("DCS hook check: " + string.Join("; ", report));
        return fixedCount;
    }

    /// <summary>Read-only check of every profile, for the tray menu.</summary>
    public static List<HookDeployer.HookCheck> Check(AppSettings s) =>
        FindSavedGames(s).Select(sg => HookDeployer.Check(SourceDir, sg)).ToList();

    public static string Uninstall(AppSettings s)
    {
        var report = HookDeployer.Uninstall(FindSavedGames(s));
        Log.Info("Hook removal: " + string.Join("; ", report));
        return report.Count == 0 ? "Nothing to remove." : string.Join(Environment.NewLine, report);
    }
}
