using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DCSNavLink.Core.Install;

/// <summary>Per-user (no admin) install plumbing: shortcuts, autostart, "Apps &amp; features" entry, cleanup.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsIntegration
{
    public const string AppName = "DCSNavLink";
    public const string ExeName = "DCSNavLink.exe";
    /// <summary>Written by Setup into the install folder; uninstall only deletes folders that contain it.</summary>
    public const string MarkerFile = ".dcsnavlink-install";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DCSNavLink";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

    public static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

    // ---- autostart
    public static bool IsAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(AppName) != null;
    }

    /// <summary>Removes the autostart entry only if it launches an exe inside <paramref name="installDir"/>.</summary>
    public static void RemoveAutostartFor(string installDir)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (k?.GetValue(AppName) is string cmd && cmd.Trim('"').StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
            k.DeleteValue(AppName, false);
    }

    public static void SetAutostart(string exePath, bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(AppName, $"\"{exePath}\"");
        else k.DeleteValue(AppName, false);
    }

    // ---- shortcuts (WScript.Shell COM, present on every Windows)
    public static void CreateShortcut(string lnkPath, string target, string description)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell unavailable");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = Path.GetDirectoryName(target);
            lnk.Description = description;
            lnk.IconLocation = target + ",0";
            lnk.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    // ---- Apps & features
    public static void RegisterUninstall(string installDir, string version)
    {
        string exe = Path.Combine(installDir, ExeName);
        long kb = Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / 1024;
        using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", AppName);
        k.SetValue("DisplayVersion", version);
        k.SetValue("Publisher", AppName);
        k.SetValue("DisplayIcon", exe);
        k.SetValue("InstallLocation", installDir);
        k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        k.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall /S");
        k.SetValue("EstimatedSize", (int)Math.Max(kb, 1), RegistryValueKind.DWord);
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static string? RegisteredInstallDir()
    {
        using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return k?.GetValue("InstallLocation") as string;
    }

    public static void UnregisterUninstall() => Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

    // ---- processes / runtime / cleanup
    /// <summary>Stops other running DCSNavLink.exe instances (tray app) so files can be replaced.</summary>
    public static void StopRunning()
    {
        int me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            using (p)
            {
                if (p.Id == me) continue;
                try { p.Kill(); p.WaitForExit(5000); } catch { /* already gone / not ours */ }
            }
        }
    }

    /// <summary>True when a .NET Desktop Runtime with this major version is installed (x64).</summary>
    public static bool DesktopRuntimeInstalled(int major)
    {
        var roots = new[]
        {
            Environment.GetEnvironmentVariable("DOTNET_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"),
        };
        return roots.Where(r => !string.IsNullOrEmpty(r))
            .Select(r => Path.Combine(r!, "shared", "Microsoft.WindowsDesktop.App"))
            .Where(Directory.Exists)
            .Any(d => Directory.GetDirectories(d, major + ".*").Length > 0);
    }

    /// <summary>Deletes a folder a few seconds after this process exits (an exe cannot delete itself while running).</summary>
    public static void ScheduleDelete(string dir)
    {
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{dir}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
    }
}
