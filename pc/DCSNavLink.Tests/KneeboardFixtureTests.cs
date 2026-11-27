using DCSNavLink.Core.Mission;
using Xunit;

namespace DCSNavLink.Tests;

/// <summary>
/// Writes the kneeboard manifests exactly as tablets receive them into android/app/src/test/resources, so the
/// Android UI tests render real PC output (tools\build.ps1 runs these C# tests before the Android tests).
/// </summary>
public class KneeboardFixtureTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "nl-fix-" + Guid.NewGuid().ToString("N")[..8]);
    public KneeboardFixtureTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static string AndroidResources()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "android"))) d = d.Parent;
        return d == null ? "" : Path.Combine(d.FullName, "android", "app", "src", "test", "resources");
    }

    static Task<(double Lat, double Lon)[]> Geo(IReadOnlyList<(double X, double Y)> pts) =>
        Task.FromResult(pts.Select(p => (41.0 + p.X / 1e6, 41.0 + p.Y / 1e6)).ToArray());

    [Fact]
    public async Task Writes_real_manifests_for_the_android_ui_tests()
    {
        string res = AndroidResources();
        Assert.True(res.Length > 0, "android folder not found");
        Directory.CreateDirectory(res);

        // 1. single player, mission file readable, export script running (positions converted)
        var kb1 = await KneeboardBuilder.BuildAsync(MizFactory.Write(_dir), "12", null, null, "F-16C_50", Geo, Array.Empty<string>());
        // 2. server flight: mission from DCS memory, file not accessible, export script NOT running (no positions)
        var kb2 = await KneeboardBuilder.BuildAsync(new MissionReader(MizFactory.MissionAsHookJson(), @"C:\no\such\server.miz"),
            "12", null, null, "F-16C_50", null, Array.Empty<string>());

        foreach (var (name, kb) in new[] { ("kb-single-player.json", kb1), ("kb-server-no-export.json", kb2) })
        {
            string json = KneeboardBuilder.ToManifestJson(kb);
            // the fixtures are committed: keep this machine's temp path (it holds the Windows user name) out of them
            json = json.Replace(_dir.Replace("\\", "\\\\"), @"C:\\test");
            Assert.Contains("\"kind\":\"radios\"", json);
            File.WriteAllText(Path.Combine(res, name), json);
        }
    }
}
