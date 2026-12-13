using System.Security.Cryptography;
using System.Text.Json;
using DCSNavLink.Core.Protocol;

namespace DCSNavLink.Server;

/// <summary>Persisted in %APPDATA%\DCSNavLink\settings.json. The password itself is never stored:
/// only the PBKDF2 key derived from it, encrypted with Windows DPAPI for the current user.</summary>
public sealed class AppSettings
{
    /// <summary>%APPDATA%\DCSNavLink, or DCSNAVLINK_HOME when set (portable installs, tests).</summary>
    public static string Dir { get; } = Environment.GetEnvironmentVariable("DCSNAVLINK_HOME") is { Length: > 0 } home
        ? home
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DCSNavLink");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public int TcpPort { get; set; } = 42100;
    public int DiscoveryPort { get; set; } = 42101;
    public string ServerName { get; set; } = Environment.MachineName;
    public string SaltB64 { get; set; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    public string? ProtectedKeyB64 { get; set; }
    /// <summary>Extra Saved Games folders to install the hook into (auto-detected ones are always used).</summary>
    public List<string> ExtraSavedGamesDirs { get; set; } = new();
    public int CameraHz { get; set; } = 5;
    /// <summary>Version that ran last; a different value at start-up means the app was updated.</summary>
    public string? LastRunVersion { get; set; }
    /// <summary>Install newer GitHub releases at start (when DCS is not running).</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Last version an automatic update was started for, so a failing one is not repeated at every start.</summary>
    public string? UpdateTried { get; set; }
    /// <summary>Only accept tablets from this PC (testing). Default false = listen on the LAN.</summary>
    public bool LoopbackOnly { get; set; }

    /// <summary>Where tablets save waypoint / flight-plan files. Pick a OneDrive / Synology Drive / Dropbox folder to sync them.</summary>
    public string DataDir { get; set; } = DefaultDataDir;
    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DCSNavLink");

    public bool HasPassword => ProtectedKeyB64 != null;
    public byte[] Salt => Convert.FromBase64String(SaltB64);

    public void SetPassword(string password)
    {
        // new salt each time the password changes
        SaltB64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var key = SecureChannel.DeriveKey(password, Salt);
        ProtectedKeyB64 = Convert.ToBase64String(ProtectedData.Protect(key, Salt, DataProtectionScope.CurrentUser));
    }

    public byte[]? GetKey() =>
        ProtectedKeyB64 == null ? null : ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKeyB64), Salt, DataProtectionScope.CurrentUser);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) { Log.Warn("settings unreadable, using defaults: " + ex.Message); }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}
