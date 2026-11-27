using System.Diagnostics;
using DCSNavLink.Core.Install;

namespace DCSNavLink.Server;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
            return Uninstall(silent: args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase)));

        using var single = new Mutex(true, @"Local\DCSNavLink.Server", out bool first);
        if (!first) return 0; // already running in the tray

        // keep out of DCS's way: lower priority, no foreground boost
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Log.Error("UI: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Warn("Task: " + e.Exception.GetBaseException().Message); e.SetObserved(); };

        var settings = AppSettings.Load();
        settings.Save();
        Log.Info("DCSNavLink starting");
        try
        {
            Application.Run(new TrayApp(settings));
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            MessageBox.Show($"Could not open a network port ({ex.Message}). Is another copy or another tool using ports {settings.TcpPort}/{settings.DiscoveryPort}/42112?", "DCSNavLink");
        }
        return 0;
    }

    /// <summary>Started from "Apps &amp; features" (or Setup). Removes the DCS hook line, shortcuts, autostart and the install folder.
    /// Settings in %APPDATA%\DCSNavLink are kept unless the user agrees to remove them.</summary>
    static int Uninstall(bool silent)
    {
        ApplicationConfiguration.Initialize();
        if (!silent && MessageBox.Show("Remove DCSNavLink and its DCS hook?\n\nExport.lua keeps all other lines; only the DCSNavLink line is removed.",
                "Uninstall DCSNavLink", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;

        WindowsIntegration.StopRunning();
        var settings = AppSettings.Load();
        var report = HookDeployer.Uninstall(HookDeployer.FindSavedGames(settings.ExtraSavedGamesDirs));
        string dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        WindowsIntegration.RemoveAutostartFor(dir);
        bool installed = File.Exists(Path.Combine(dir, WindowsIntegration.MarkerFile));
        if (installed)
        {
            // only remove shortcuts/Apps entry that belong to this installed copy
            if (string.Equals(WindowsIntegration.RegisteredInstallDir()?.TrimEnd('\\'), dir, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var lnk in new[] { WindowsIntegration.StartMenuShortcut, WindowsIntegration.DesktopShortcut })
                    try { if (File.Exists(lnk)) File.Delete(lnk); } catch { }
            }
            if (string.Equals(WindowsIntegration.RegisteredInstallDir()?.TrimEnd('\\'), dir, StringComparison.OrdinalIgnoreCase))
                WindowsIntegration.UnregisterUninstall();
            WindowsIntegration.ScheduleDelete(dir);
        }

        if (!silent)
        {
            var removeSettings = MessageBox.Show("DCSNavLink was removed.\n" + string.Join("\n", report) +
                "\n\nAlso delete your settings (password key, log) in " + AppSettings.Dir + "?", "Uninstall DCSNavLink",
                MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (removeSettings == DialogResult.Yes) try { Directory.Delete(AppSettings.Dir, true); } catch { }
        }
        return 0;
    }
}
