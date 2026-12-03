using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DCSNavLink.Core;
using DCSNavLink.Core.Dcs;

namespace DCSNavLink.Server;

/// <summary>Localhost UDP link to DCSNavLink.lua inside DCS. Sends nothing unless a tablet is connected.</summary>
public sealed class DcsBridge : IDisposable
{
    const int ListenPort = 42112, DcsPort = 42111;
    static readonly IPEndPoint DcsEp = new(IPAddress.Loopback, DcsPort);

    readonly UdpClient _udp;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<string, TaskCompletionSource<double[]>> _elev = new();
    System.Threading.Timer? _heartbeat;
    int _cameraHz;
    bool _crosshair;
    DateTime _lastStatusUtc = DateTime.MinValue;
    string? _activeBatch;

    public DcsStatus? Status { get; private set; }
    public bool Online => Status != null && Status.Model != "none" && (DateTime.UtcNow - _lastStatusUtc).TotalSeconds < 7;
    public bool HookAlive => (DateTime.UtcNow - _lastStatusUtc).TotalSeconds < 12;

    public event Action<DcsStatus>? StatusReceived;
    public event Action<DcsCamera>? CameraReceived;
    public event Action<DcsBatchDone>? BatchDone;
    /// <summary>From the GUI hook: flight started / slot changed / flight ended.</summary>
    public event Action<DcsMission>? MissionChanged;
    /// <summary>Any message from the GUI hook (M, J, X): DCS is running even if the export script is silent.</summary>
    public event Action? GuiActivity;
    public DcsMission? Mission { get; private set; }
    /// <summary>Mission subset (briefing, weather, own group) sent from DCS memory by the GUI hook.</summary>
    public System.Text.Json.Nodes.JsonObject? MissionData { get; private set; }
    public event Action<System.Text.Json.Nodes.JsonObject>? MissionDataReceived;
    /// <summary>Last problem the GUI hook reported (e.g. a DCS API not available on this server).</summary>
    public string? LastDiagnostic { get; private set; }
    DateTime _lastGuiUtc = DateTime.MinValue;
    string? _chunkId;
    string?[]? _chunks;
    /// <summary>GUI hook (Scripts\Hooks) heard from recently; it repeats every 15 s during a flight.</summary>
    public bool GuiHookAlive => (DateTime.UtcNow - _lastGuiUtc).TotalSeconds < 40;
    readonly ConcurrentDictionary<string, TaskCompletionSource<(double Lat, double Lon)[]>> _geo = new();

    /// <summary>Converts mission-editor x,y to lat/lon using the running map's projection (needs a mission running).</summary>
    public async Task<(double Lat, double Lon)[]> ToGeoAsync(IReadOnlyList<(double X, double Y)> pts, CancellationToken ct = default)
    {
        var result = new List<(double, double)>(pts.Count);
        for (int i = 0; i < pts.Count; i += 200)
        {
            var chunk = pts.Skip(i).Take(200).ToList();
            string id = Guid.NewGuid().ToString("N")[..8];
            var tcs = new TaskCompletionSource<(double, double)[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _geo[id] = tcs;
            Send(DcsCodec.GeoRequest(id, chunk));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(3000);
            try { result.AddRange(await tcs.Task.WaitAsync(timeout.Token)); }
            catch (OperationCanceledException) { throw new TimeoutException("DCS did not convert coordinates (export hook not running?)"); }
            finally { _geo.TryRemove(id, out _); }
        }
        return result.ToArray();
    }

    public DcsBridge()
    {
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, ListenPort));
        // Windows reports ICMP "port unreachable" (DCS not running) as an exception on the next receive; disable that.
        const int SIO_UDP_CONNRESET = -1744830452;
        try { _udp.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null); } catch { }
        _ = ReceiveLoop();
    }

    async Task ReceiveLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await _udp.ReceiveAsync(_cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }

            switch (DcsCodec.Parse(Encoding.UTF8.GetString(r.Buffer)))
            {
                case DcsStatus s:
                    if (Status?.Model != s.Model) Log.Info($"DCS aircraft: {s.Model} (seat '{s.Seat}')");
                    Status = s;
                    _lastStatusUtc = DateTime.UtcNow;
                    StatusReceived?.Invoke(s);
                    break;
                case DcsCamera c:
                    CameraReceived?.Invoke(c);
                    break;
                case DcsMission m:
                    _lastGuiUtc = DateTime.UtcNow;
                    GuiActivity?.Invoke();
                    if (!m.InFlight) MissionData = null;
                    if (m != Mission)
                    {
                        Mission = m;
                        Log.Info(m.InFlight ? $"Flight started: unit {m.UnitId} ({m.UnitType}) in {Path.GetFileName(m.MissionPath)}" : "Flight ended");
                        MissionChanged?.Invoke(m);
                    }
                    break;
                case DcsMissionChunk mc:
                    _lastGuiUtc = DateTime.UtcNow;
                    if (mc.Count < 1 || mc.Count > 2000 || mc.Index < 1 || mc.Index > mc.Count) break;
                    if (_chunkId != mc.Id) { _chunkId = mc.Id; _chunks = new string?[mc.Count]; }
                    if (_chunks!.Length != mc.Count) break;
                    _chunks[mc.Index - 1] = mc.Data;
                    if (_chunks.All(c => c != null))
                    {
                        string json = string.Concat(_chunks);
                        _chunkId = null;
                        try
                        {
                            if (System.Text.Json.Nodes.JsonNode.Parse(json) is System.Text.Json.Nodes.JsonObject o)
                            {
                                MissionData = o;
                                MissionDataReceived?.Invoke(o);
                            }
                        }
                        catch (System.Text.Json.JsonException ex) { Log.Warn("Mission data from DCS unreadable: " + ex.Message); }
                    }
                    break;
                case DcsDumpChunk dc:
                    if (_dumps.TryGetValue(dc.RequestId, out var dump) && dc.Count is > 0 and < 500 && dc.Index >= 1 && dc.Index <= dc.Count)
                    {
                        dump.Parts ??= new string?[dc.Count];
                        if (dump.Parts.Length == dc.Count) dump.Parts[dc.Index - 1] = dc.Data;
                        if (dump.Parts.All(p => p != null)) dump.Done.TrySetResult(string.Concat(dump.Parts));
                    }
                    break;
                case DcsDiagnostic dg:
                    _lastGuiUtc = DateTime.UtcNow;
                    LastDiagnostic = $"{dg.What}: {dg.Message}";
                    GuiActivity?.Invoke();
                    Log.Warn("DCS hook reports " + LastDiagnostic);
                    break;
                case DcsSnapshot sn:
                    if (_snapshots.TryRemove(sn.RequestId, out var st)) st.TrySetResult(sn.Json);
                    break;
                case DcsGeo g:
                    if (_geo.TryRemove(g.RequestId, out var gt)) gt.TrySetResult(g.Points);
                    break;
                case DcsElevations e:
                    if (_elev.TryRemove(e.RequestId, out var tcs)) tcs.TrySetResult(e.ElevM);
                    break;
                case DcsBatchDone d:
                    if (d.Batch == _activeBatch) _activeBatch = null;
                    Log.Info($"Entry {d.Batch}: {d.State} {d.Message}");
                    BatchDone?.Invoke(d);
                    break;
            }
        }
    }

    void Send(string msg)
    {
        try
        {
            var b = Encoding.UTF8.GetBytes(msg);
            _udp.Send(b, b.Length, DcsEp);
        }
        catch (SocketException) { }
    }

    /// <summary>Starts/stops the 1 Hz heartbeat. Without it the Lua hook drops to a 5 s status ping and no camera data.</summary>
    public void SetActive(bool anyTablet, int cameraHz, bool crosshair)
    {
        _cameraHz = cameraHz;
        if (crosshair != _crosshair) { _crosshair = crosshair; Send(DcsCodec.Crosshair(crosshair)); }
        if (anyTablet && _heartbeat == null)
            _heartbeat = new System.Threading.Timer(_ => Send(DcsCodec.Heartbeat(_cameraHz)), null, 0, 1000);
        else if (!anyTablet && _heartbeat != null)
        {
            _heartbeat.Dispose();
            _heartbeat = null;
        }
        if (anyTablet) Send(DcsCodec.Heartbeat(_cameraHz)); // apply immediately
    }

    sealed class PendingDump
    {
        public string?[]? Parts;
        public TaskCompletionSource<string> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    readonly ConcurrentDictionary<string, PendingDump> _dumps = new();

    /// <summary>Diagnostics: raw text of every cockpit display (list_indication 0..60) from the export script.</summary>
    public async Task<string> DumpDisplaysAsync(CancellationToken ct)
    {
        string id = Guid.NewGuid().ToString("N")[..8];
        var p = new PendingDump();
        _dumps[id] = p;
        Send("Y|" + id);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(5000);
        try { return await p.Done.Task.WaitAsync(timeout.Token); }
        catch (OperationCanceledException) { throw new TimeoutException("DCS did not answer (is the export script running?)"); }
        finally { _dumps.TryRemove(id, out _); }
    }

    readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _snapshots = new();

    /// <summary>One-off read of the own aircraft (position, fuel, loadout, ...) as JSON, for the tablet's calculator.</summary>
    public async Task<string> SnapshotAsync(CancellationToken ct)
    {
        string id = Guid.NewGuid().ToString("N")[..8];
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _snapshots[id] = tcs;
        Send("A|" + id);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(3000);
        try { return await tcs.Task.WaitAsync(timeout.Token); }
        catch (OperationCanceledException) { throw new TimeoutException("DCS did not answer (in a cockpit, with the export script running? Restart DCS after an update)"); }
        finally { _snapshots.TryRemove(id, out _); }
    }

    /// <summary>Starts a display-reading routine in DCSNavLink.lua (e.g. F-14B(U) CDNU entry).</summary>
    public string SendScript(string routine, string payload)
    {
        if (_activeBatch != null && Status?.Busy == true) throw new InvalidOperationException("DCS is still entering the previous batch");
        string id = DateTime.UtcNow.Ticks.ToString("x");
        _activeBatch = id;
        foreach (var dgram in DcsCodec.ScriptBatch(id, routine, payload)) Send(dgram);
        Log.Info($"Entry {id}: routine {routine}, {payload.Split(';').Length} points");
        return id;
    }

    public string SendKeys(IReadOnlyList<KeyCmd> cmds)
    {
        if (_activeBatch != null && Status?.Busy == true) throw new InvalidOperationException("DCS is still entering the previous batch");
        string id = DateTime.UtcNow.Ticks.ToString("x");
        _activeBatch = id;
        foreach (var dgram in DcsCodec.KeyBatch(id, cmds)) Send(dgram);
        Log.Info($"Entry {id}: sent {cmds.Count} commands");
        return id;
    }

    public void Stop() => Send(DcsCodec.Stop);

    /// <summary>Asks DCS for ground elevation (m) of each point. Batches of 200.</summary>
    public async Task<double[]> GetElevationsAsync(IReadOnlyList<(double Lat, double Lon)> pts, CancellationToken ct)
    {
        var result = new List<double>(pts.Count);
        for (int i = 0; i < pts.Count; i += 200)
        {
            var chunk = pts.Skip(i).Take(200).ToList();
            string id = Guid.NewGuid().ToString("N")[..8];
            var tcs = new TaskCompletionSource<double[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _elev[id] = tcs;
            Send(DcsCodec.ElevationRequest(id, chunk));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(3000);
            try { result.AddRange(await tcs.Task.WaitAsync(timeout.Token)); }
            finally { _elev.TryRemove(id, out _); }
        }
        return result.ToArray();
    }

    public void Dispose()
    {
        _heartbeat?.Dispose();
        if (_crosshair) Send(DcsCodec.Crosshair(false));
        _cts.Cancel();
        _udp.Dispose();
    }
}
