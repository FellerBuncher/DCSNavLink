using System.Diagnostics;
using System.Reflection;
using DCSNavLink.Core.Install;

namespace DCSNavLink.Setup;

public sealed class InstallOptions
{
    public string InstallDir { get; set; } = WindowsIntegration.DefaultInstallDir;
    /// <summary>Auto-detected Saved Games\DCS* profiles plus extra folders the user added in the tray app's settings.</summary>
    public List<string> DcsProfiles { get; set; } = HookDeployer.FindSavedGames(TrayExtraProfiles());

    static IEnumerable<string> TrayExtraProfiles()
    {
        try
        {
            string dir = Environment.GetEnvironmentVariable("DCSNAVLINK_HOME") is { Length: > 0 } h
                ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DCSNavLink");
            var file = Path.Combine(dir, "settings.json");
            if (!File.Exists(file)) return Array.Empty<string>();
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file));
            return node?["ExtraSavedGamesDirs"]?.AsArray().Select(x => x?.GetValue<string>()).OfType<string>().ToList()
                   ?? (IEnumerable<string>)Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }
    public bool InstallRuntimeIfMissing { get; set; } = true;
    public bool StartMenuShortcut { get; set; } = true;
    public bool DesktopShortcut { get; set; }
    public bool Autostart { get; set; } = true;
    public bool LaunchAfter { get; set; } = true;
    /// <summary>Files + hook only: no shortcuts, registry entries, autostart or launch (used by tests / USB installs).</summary>
    public bool Portable { get; set; }
}

/// <summary>Does the actual install. All steps are per-user; nothing needs admin except Microsoft's runtime installer.</summary>
public static class Installer
{
    public const int RuntimeMajor = 10;
    const string RuntimeUrl = "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";

    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    static IEnumerable<string> PayloadNames() =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("payload/", StringComparison.Ordinal));

    public static bool HasPayload => PayloadNames().Any(n => n.EndsWith(WindowsIntegration.ExeName, StringComparison.OrdinalIgnoreCase));

    public static async Task Run(InstallOptions o, Action<string> log, CancellationToken ct = default)
    {
        if (!HasPayload) throw new InvalidOperationException("This Setup was built without the app files (PayloadDir not set).");

        // 1. runtime
        if (!WindowsIntegration.DesktopRuntimeInstalled(RuntimeMajor))
        {
            if (!o.InstallRuntimeIfMissing)
                throw new InvalidOperationException($".NET {RuntimeMajor} Desktop Runtime is missing. Re-run Setup and allow it to be installed, or get it from https://dotnet.microsoft.com/download.");
            await InstallRuntime(log, ct);
        }
        else log($".NET {RuntimeMajor} Desktop Runtime: present");

        // 2. stop the running tray app, copy files
        log("Stopping running DCSNavLink (if any)…");
        WindowsIntegration.StopRunning();
        Directory.CreateDirectory(o.InstallDir);
        var asm = Assembly.GetExecutingAssembly();
        int n = 0;
        foreach (var name in PayloadNames())
        {
            string rel = name["payload/".Length..].Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string dest = Path.GetFullPath(Path.Combine(o.InstallDir, rel));
            if (!dest.StartsWith(Path.GetFullPath(o.InstallDir), StringComparison.OrdinalIgnoreCase)) continue; // defensive
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var src = asm.GetManifestResourceStream(name)!;
            using var dst = File.Create(dest);
            await src.CopyToAsync(dst, ct);
            n++;
        }
        File.WriteAllText(Path.Combine(o.InstallDir, WindowsIntegration.MarkerFile), Version);
        log($"Copied {n} files to {o.InstallDir}");
        string exe = Path.Combine(o.InstallDir, WindowsIntegration.ExeName);

        // 3. DCS hook: append one line to Export.lua (never overwrite)
        if (o.DcsProfiles.Count == 0) log("No DCS Saved Games profile selected: hook not installed (you can do it later from the tray menu).");
        else
        {
            // check every profile (hook files byte-identical to this version, Export.lua layout), repair, re-check
            log($"Checking Export.lua and DCS hooks in {o.DcsProfiles.Count} DCS profile(s)…");
            foreach (var line in HookDeployer.Install(Path.Combine(o.InstallDir, "dcs", "Scripts"), o.DcsProfiles)) log("  " + line);
        }

        if (o.Portable) { log("Portable install: no shortcuts, autostart or Apps entry."); return; }

        // 4. Windows integration
        if (o.StartMenuShortcut) { WindowsIntegration.CreateShortcut(WindowsIntegration.StartMenuShortcut, exe, "DCSNavLink tray app"); log("Start Menu shortcut created"); }
        if (o.DesktopShortcut) { WindowsIntegration.CreateShortcut(WindowsIntegration.DesktopShortcut, exe, "DCSNavLink tray app"); log("Desktop shortcut created"); }
        WindowsIntegration.SetAutostart(exe, o.Autostart);
        log(o.Autostart ? "Starts with Windows" : "Autostart off");
        WindowsIntegration.RegisterUninstall(o.InstallDir, Version);
        log("Registered in Settings > Apps (uninstall from there)");

        if (o.LaunchAfter)
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = o.InstallDir });
            log("DCSNavLink started — set the tablet password in the window that opens");
        }
    }

    static async Task InstallRuntime(Action<string> log, CancellationToken ct)
    {
        string file = Path.Combine(Path.GetTempPath(), "windowsdesktop-runtime-10-win-x64.exe");
        log("Downloading .NET 10 Desktop Runtime from Microsoft (~60 MB)…");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        using (var resp = await http.GetAsync(RuntimeUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(file);
            await resp.Content.CopyToAsync(fs, ct);
        }
        log("Installing runtime (Windows will ask for permission)…");
        var p = Process.Start(new ProcessStartInfo(file, "/install /quiet /norestart") { UseShellExecute = true, Verb = "runas" })!;
        await p.WaitForExitAsync(ct);
        try { File.Delete(file); } catch { }
        // 3010 = success, reboot recommended
        if (p.ExitCode != 0 && p.ExitCode != 3010) throw new InvalidOperationException($"Runtime installer failed (exit code {p.ExitCode}).");
        if (!WindowsIntegration.DesktopRuntimeInstalled(RuntimeMajor)) throw new InvalidOperationException("Runtime still not found after installing.");
        log(".NET 10 Desktop Runtime installed");
    }
}
