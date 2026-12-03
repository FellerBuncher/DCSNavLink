using System.Text.Json;
using System.Text.Json.Nodes;
using DCSNavLink.Core.Dcs;
using DCSNavLink.Core.Install;
using DCSNavLink.Core.Mission;

namespace DCSNavLink.Server;

/// <summary>
/// Builds the kneeboard for the current flight (mission file + slot from the GUI hook, Saved Games Kneeboard folders)
/// and notifies tablets. Work happens once per flight start / slot change, never per frame.
/// </summary>
public sealed class KneeboardService : IDisposable
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    readonly DcsBridge _dcs;
    readonly AppSettings _settings;
    readonly SemaphoreSlim _buildLock = new(1, 1);
    CancellationTokenSource? _debounce;
    string _scheduledIdentity = "";
    string? _lastMissionJson;
    int _geoRetries;
    // the last build had a route but the export script was silent (DCS paused, in a menu or still loading)
    volatile bool _awaitingExport;

    public Kneeboard? Current { get; private set; }
    public string? ManifestJson { get; private set; }
    /// <summary>Raised with the new manifest JSON after every (re)build.</summary>
    public event Action<string>? Updated;

    public KneeboardService(DcsBridge dcs, AppSettings settings)
    {
        _dcs = dcs;
        _settings = settings;
        _dcs.MissionChanged += _ => { _scheduledIdentity = Identity(); Schedule(); };
        _dcs.MissionDataReceived += o =>
        {
            // repeated every 60 s by the hook: only rebuild when the content changed
            string json = o.ToJsonString();
            if (json == _lastMissionJson) return;
            _lastMissionJson = json;
            Schedule(800);
        };
        _dcs.StatusReceived += s =>
        {
            // slot changes in multiplayer, or a PC app started mid-flight without GUI-hook info yet.
            // Status arrives ~1 Hz: only (re)schedule when the identity changes, or the debounce never expires.
            if (_awaitingExport) { _awaitingExport = false; _geoRetries = 0; Schedule(); } // it is running again: add the positions
            string id = Identity();
            if (id != _scheduledIdentity && (s.Model != "none" || _dcs.Mission?.InFlight == true))
            {
                _scheduledIdentity = id;
                _geoRetries = 0;
                // without GUI-hook mission info wait longer: the flight-start message usually follows within seconds
                Schedule(_dcs.Mission?.InFlight == true ? 1500 : 8000);
            }
        };
    }

    string Identity()
    {
        var m = _dcs.Mission;
        var s = _dcs.Status;
        return $"{m?.MissionPath}|{m?.UnitId}|{(s?.Model == "none" ? "" : s?.Model)}|{s?.UnitName}";
    }

    void Schedule(int delayMs = 1500)
    {
        _debounce?.Cancel();
        var cts = _debounce = new CancellationTokenSource();
        _ = Task.Delay(delayMs, cts.Token).ContinueWith(t => { if (!t.IsCanceled) _ = RebuildAsync(); }, TaskScheduler.Default);
    }

    // every DCS, DCS.openbeta, ... profile: one that only holds a Kneeboard folder counts too
    public IEnumerable<string> KneeboardDirs()
    {
        var root = HookDeployer.SavedGamesRoot();
        var profiles = Directory.Exists(root) ? Directory.GetDirectories(root, "DCS*") : Array.Empty<string>();
        return HookDeployer.FindSavedGames(_settings.ExtraSavedGamesDirs).Concat(profiles)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(sg => Path.Combine(sg, "Kneeboard"));
    }

    /// <summary>Builds now. Without mission info (GUI hook missing) it still serves the Saved Games kneeboard images.</summary>
    public async Task RebuildAsync()
    {
        await _buildLock.WaitAsync();
        try
        {
            var m = _dcs.Mission;
            var s = _dcs.Status;
            string type = m?.UnitType is { Length: > 0 } t ? t : (s?.Model is { } md && md != "none" ? md : "");
            if (m?.InFlight != true && type.Length == 0) return; // nothing flying: keep the last kneeboard on the tablets

            // route / bullseye positions are converted by the export script; without it they are left out
            Func<IReadOnlyList<(double X, double Y)>, Task<(double Lat, double Lon)[]>>? toGeo =
                _dcs.HookAlive ? pts => _dcs.ToGeoAsync(pts) : null;

            Kneeboard kb;
            if (m?.InFlight == true && _dcs.MissionData is { } data)
            {
                // preferred: mission data straight from DCS memory (works on servers and for any mission);
                // the .miz is only used for its embedded kneeboard images when it is accessible
                var reader = new MissionReader(data, m.MissionPath);
                kb = await KneeboardBuilder.BuildAsync(reader, m.UnitId, s?.UnitName, s?.GroupName, type, toGeo, KneeboardDirs());
            }
            else if (m?.InFlight == true && File.Exists(m.MissionPath))
            {
                kb = await KneeboardBuilder.BuildAsync(m.MissionPath, m.UnitId, s?.UnitName, s?.GroupName, type, toGeo, KneeboardDirs());
            }
            else
            {
                kb = ImagesOnly(type);
                kb.Warnings.Add(m?.InFlight == true
                    ? "DCS did not send the mission data" + (_dcs.LastDiagnostic is { } d ? $" ({d})" : "") + ": briefing, route and radio pages are missing."
                    : "No flight info from DCS: run DCSNavLink Setup again to install the DCS hooks, then restart the mission.");
            }
            // DCS is often still loading when the flight starts: if route positions could not be converted yet,
            // build again a little later (3 tries) instead of leaving the route without positions
            if (kb.Warnings.Any(w => w.StartsWith("Coordinates unavailable", StringComparison.Ordinal)) && _geoRetries < 3)
            {
                _geoRetries++;
                Log.Info($"Route positions not available yet, retry {_geoRetries}/3 in 10 s");
                Schedule(10000);
            }
            _awaitingExport = toGeo == null && kb.Pages.Any(p => p.Kind == "route");
            if (_awaitingExport)
                kb.Warnings.Add("Route positions need DCSNavLink's export script, which is not running (see the Link screen).");
            Current = kb;
            ManifestJson = Manifest(kb);
            Log.Info($"Kneeboard: {kb.Pages.Count} pages ({kb.Images.Count} images) for {kb.Aircraft} in {kb.Mission}" +
                     (kb.Warnings.Count > 0 ? " - " + string.Join(" / ", kb.Warnings) : ""));
            Updated?.Invoke(ManifestJson);
            ReleaseMemorySoon();
        }
        catch (Exception ex) { Log.Warn("Kneeboard build failed: " + ex.Message); }
        finally { _buildLock.Release(); }
    }

    Kneeboard ImagesOnly(string type)
    {
        var kb = new Kneeboard { Key = "saved-games|" + type, Mission = "", Aircraft = type };
        KneeboardBuilder.AddFolderImages(kb, KneeboardDirs(), type);
        return kb;
    }

    static string Manifest(Kneeboard kb) => KneeboardBuilder.ToManifestJson(kb);

    /// <summary>Image chunks for the tablet: {t:"kbImg", hash, part, parts, data(base64)}.</summary>
    public IEnumerable<string> ImageMessages(string hash)
    {
        if (Current?.Images.TryGetValue(hash, out var load) != true) yield break;
        byte[] data;
        try { data = load!(); }
        catch (Exception ex) { Log.Warn($"Kneeboard image {hash} unavailable: {ex.Message}"); yield break; }
        const int chunk = 384 * 1024;
        int parts = Math.Max(1, (data!.Length + chunk - 1) / chunk);
        for (int i = 0; i < parts; i++)
        {
            int len = Math.Min(chunk, data.Length - i * chunk);
            yield return JsonSerializer.Serialize(new { t = "kbImg", hash, part = i, parts, data = Convert.ToBase64String(data, i * chunk, len) });
        }
    }

    static CancellationTokenSource? _gcDebounce;

    /// <summary>
    /// Kneeboard builds/transfers allocate large one-off buffers (images, base64). A few seconds after the burst,
    /// compact and give that memory back to Windows so the tray app stays small for the rest of the flight.
    /// Rare event (flight start / image download), never on a timer.
    /// </summary>
    public static void ReleaseMemorySoon()
    {
        _gcDebounce?.Cancel();
        var cts = _gcDebounce = new CancellationTokenSource();
        _ = Task.Delay(3000, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }, TaskScheduler.Default);
    }

    public void Dispose() => _debounce?.Cancel();
}
