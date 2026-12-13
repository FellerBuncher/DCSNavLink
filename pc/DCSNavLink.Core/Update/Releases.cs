using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace DCSNavLink.Core.Update;

/// <summary>A newer release on GitHub and where its installer and checksum list are.</summary>
public sealed record Release(string Version, string FileUrl, string SumsUrl);

/// <summary>
/// Self-update from this project's public GitHub releases. A release carries the files under fixed names plus
/// SHA256SUMS.txt; a download is only used when its hash is listed there.
/// </summary>
public static class Releases
{
    public const string LatestUrl = "https://api.github.com/repos/FellerBuncher/DCSNavLink/releases/latest";
    public const string SetupAsset = "DCSNavLink-Setup.exe";
    public const string SumsAsset = "SHA256SUMS.txt";
    const string DownloadPrefix = "https://github.com/FellerBuncher/DCSNavLink/releases/download/";

    /// <summary>True when tag (v1.2.3) is a higher version than current (1.2.3); false for anything unreadable.</summary>
    public static bool IsNewer(string tag, string current) =>
        System.Version.TryParse(tag.TrimStart('v', 'V'), out var t) && System.Version.TryParse(current.Split('+')[0], out var c) && t > c;

    /// <summary>The release in a "latest release" API answer, if it is newer than current and complete.</summary>
    public static Release? Parse(string json, string current, string asset = SetupAsset)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!IsNewer(tag, current)) return null;
        string? Url(string name) => root.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == name)
            .Select(a => a.GetProperty("browser_download_url").GetString())
            .FirstOrDefault(u => u != null && u.StartsWith(DownloadPrefix, StringComparison.Ordinal));
        return Url(asset) is { } file && Url(SumsAsset) is { } sums ? new Release(tag.TrimStart('v', 'V'), file, sums) : null;
    }

    /// <summary>The hash listed for a file in SHA256SUMS.txt ("hash  name" per line).</summary>
    public static string? ChecksumFor(string sums, string name) => sums.Split('\n')
        .Select(l => l.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries))
        .Where(p => p.Length == 2 && p[1].Trim().TrimStart('*') == name && p[0].Length == 64)
        .Select(p => p[0].ToLowerInvariant()).FirstOrDefault();

    public static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DCSNavLink", "1.0")); // GitHub requires one
        return http;
    }

    public static async Task<Release?> CheckAsync(HttpClient http, string current, CancellationToken ct = default) =>
        Parse(await http.GetStringAsync(LatestUrl, ct), current);

    /// <summary>Downloads the installer into dir and returns its path; throws if the checksum does not match.</summary>
    public static async Task<string> DownloadAsync(HttpClient http, Release release, string dir, CancellationToken ct = default)
    {
        string expected = ChecksumFor(await http.GetStringAsync(release.SumsUrl, ct), SetupAsset)
                          ?? throw new InvalidDataException($"{SumsAsset} does not list {SetupAsset}");
        byte[] data = await http.GetByteArrayAsync(release.FileUrl, ct);
        if (Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() != expected)
            throw new InvalidDataException("the downloaded installer does not match its checksum");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, SetupAsset);
        await File.WriteAllBytesAsync(path, data, ct);
        return path;
    }
}
