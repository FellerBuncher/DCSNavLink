using DCSNavLink.Core.Install;

namespace DCSNavLink.Setup;

/// <summary>
/// DCSNavLink-Setup.exe            interactive wizard
/// DCSNavLink-Setup.exe /S         silent install with defaults
///   /DIR="C:\path"   install folder (default %LOCALAPPDATA%\Programs\DCSNavLink)
///   /NOHOOK          don't touch DCS Saved Games
///   /NOAUTOSTART /DESKTOP /NOLAUNCH /NORUNTIME
///   /PORTABLE        files + hook only (no shortcuts, registry, autostart, launch)
/// Exit codes: 0 ok, 1 failed.
/// </summary>
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool Has(string flag) => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        var o = new InstallOptions();
        var dir = args.FirstOrDefault(a => a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase));
        if (dir != null) o.InstallDir = Path.GetFullPath(dir[5..].Trim('"'));
        if (Has("/NOHOOK")) o.DcsProfiles = new();
        if (Has("/NOAUTOSTART")) o.Autostart = false;
        if (Has("/DESKTOP")) o.DesktopShortcut = true;
        if (Has("/NOLAUNCH")) o.LaunchAfter = false;
        if (Has("/NORUNTIME")) o.InstallRuntimeIfMissing = false;
        if (Has("/PORTABLE")) { o.Portable = true; o.LaunchAfter = false; o.Autostart = false; }

        if (Has("/S"))
        {
            var logPath = Path.Combine(Path.GetTempPath(), "DCSNavLink-Setup.log");
            using var w = new StreamWriter(logPath, false) { AutoFlush = true };
            try
            {
                Installer.Run(o, l => w.WriteLine(l)).GetAwaiter().GetResult();
                w.WriteLine("OK");
                return 0;
            }
            catch (Exception ex) { w.WriteLine("FAILED: " + ex.Message); return 1; }
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new SetupForm(o));
        return 0;
    }
}
