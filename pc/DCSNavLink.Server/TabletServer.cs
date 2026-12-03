using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCSNavLink.Core;
using DCSNavLink.Core.Dcs;
using DCSNavLink.Core.Modules;
using DCSNavLink.Core.Protocol;

namespace DCSNavLink.Server;

/// <summary>Accepts tablets on TCP, authenticates them with the shared password and relays between tablet and DCS.</summary>
public sealed class TabletServer : IDisposable
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly AppSettings _settings;
    readonly DcsBridge _dcs;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<Client, byte> _clients = new();
    readonly ConcurrentDictionary<IPAddress, (int Fails, DateTime Until)> _penalty = new();
    readonly string _modulesJson;

    public int ClientCount => _clients.Count;
    public event Action? ClientsChanged;

    sealed class Client(TcpClient tcp, SecureChannel.Session session, string name)
    {
        public TcpClient Tcp { get; } = tcp;
        public SecureChannel.Session Session { get; } = session;
        public string Name { get; } = name;
        public bool Capturing { get; set; }
        public bool Crosshair { get; set; }
        public int CameraHz { get; set; } = 5;
    }

    readonly KneeboardService _kneeboard;

    public TabletServer(AppSettings settings, DcsBridge dcs, KneeboardService kneeboard)
    {
        _settings = settings;
        _dcs = dcs;
        _kneeboard = kneeboard;
        _kneeboard.Updated += manifest => Broadcast(manifest, _ => true);
        _modulesJson = JsonSerializer.Serialize(ModuleRegistry.All.Select(ModuleInfo.From), Json);
        _listener = new TcpListener(settings.LoopbackOnly ? IPAddress.Loopback : IPAddress.Any, settings.TcpPort);
        _dcs.StatusReceived += s => Broadcast(StatusJson(), _ => true);
        // the GUI hook also proves DCS is running, even when the export script is not (tablet must not keep "waiting")
        _dcs.GuiActivity += () => Broadcast(StatusJson(), _ => true);
        _dcs.CameraReceived += c => Broadcast(JsonSerializer.Serialize(new { t = "cam", lat = c.Lat, lon = c.Lon, elev = c.ElevM, alt = c.CamAltM, f10 = c.F10 }, Json), cl => cl.Capturing);
        _dcs.BatchDone += d => Broadcast(JsonSerializer.Serialize(new { t = "entry", state = d.State, msg = d.Message }, Json), _ => true);
    }

    public void Start()
    {
        _listener.Start();
        Log.Info($"Listening for tablets on TCP {_settings.TcpPort}");
        _ = AcceptLoop();
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Warn("accept: " + ex.Message); continue; }
            _ = Handle(tcp);
        }
    }

    async Task Handle(TcpClient tcp)
    {
        var ep = (IPEndPoint)tcp.Client.RemoteEndPoint!;
        tcp.NoDelay = true;
        Client? client = null;
        try
        {
            if (_penalty.TryGetValue(ep.Address, out var p) && p.Until > DateTime.UtcNow)
            {
                tcp.Dispose();
                return;
            }
            var key = _settings.GetKey() ?? throw new AuthenticationFailedException("no password configured on the PC");
            var stream = tcp.GetStream();
            SecureChannel.Session session;
            using (var hs = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
            {
                hs.CancelAfter(TimeSpan.FromSeconds(10));
                session = await SecureChannel.ServerHandshakeAsync(stream, key, _settings.Salt, hs.Token);
            }
            _penalty.TryRemove(ep.Address, out _);
            client = new Client(tcp, session, ep.Address.ToString());
            _clients[client] = 0;
            Log.Info($"Tablet connected: {client.Name}");
            UpdateDcsActivity();
            ClientsChanged?.Invoke();

            await session.SendAsync($"{{\"t\":\"hello\",\"server\":{JsonSerializer.Serialize(_settings.ServerName)},\"version\":1,\"modules\":{_modulesJson}}}", _cts.Token);
            await session.SendAsync(StatusJson(), _cts.Token);
            if (_kneeboard.ManifestJson is { } kb) await session.SendAsync(kb, _cts.Token);

            while (!_cts.IsCancellationRequested)
            {
                string msg = await session.ReceiveAsync(_cts.Token);
                await Dispatch(client, msg);
            }
        }
        catch (AuthenticationFailedException ex)
        {
            var f = _penalty.GetValueOrDefault(ep.Address);
            int fails = f.Fails + 1;
            // after 5 wrong passwords lock the address out for a minute
            _penalty[ep.Address] = (fails, fails >= 5 ? DateTime.UtcNow.AddMinutes(1) : DateTime.MinValue);
            Log.Warn($"Rejected {ep.Address}: {ex.Message}");
            await Task.Delay(1000);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // disconnect
        }
        catch (Exception ex)
        {
            Log.Error($"Tablet {ep.Address}: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (client != null)
            {
                _clients.TryRemove(client, out _);
                client.Session.Dispose();
                Log.Info($"Tablet disconnected: {client.Name}");
                UpdateDcsActivity();
                ClientsChanged?.Invoke();
            }
            tcp.Dispose();
        }
    }

    async Task Dispatch(Client c, string msg)
    {
        var node = JsonNode.Parse(msg)?.AsObject();
        string type = node?["t"]?.GetValue<string>() ?? "";
        switch (type)
        {
            case "hello": // client introduction; server hello + status were already sent
                break;
            case "dump": // diagnostics: cockpit display texts, also saved next to the log for sharing
                var dreply = new JsonObject { ["t"] = "dumpReply", ["req"] = node!["req"]?.GetValue<string>() ?? "" };
                try
                {
                    string text = await _dcs.DumpDisplaysAsync(_cts.Token);
                    string file = Path.Combine(AppSettings.Dir, "display-dump.txt");
                    File.WriteAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{text}");
                    Log.Info($"Cockpit display dump ({text.Length} chars) saved to {file}");
                    dreply["text"] = text;
                }
                catch (Exception ex) when (ex is TimeoutException or IOException) { dreply["error"] = ex.Message; }
                await c.Session.SendAsync(dreply.ToJsonString(), _cts.Token);
                break;
            case "state": // calculator "Fill from DCS": one snapshot of the own aircraft
                var sreply = new JsonObject { ["t"] = "stateReply", ["req"] = node!["req"]?.GetValue<string>() ?? "" };
                try
                {
                    var snap = JsonNode.Parse(await _dcs.SnapshotAsync(_cts.Token))!.AsObject();
                    if (snap["error"]?.GetValue<string>() is { } why) { sreply["ok"] = false; sreply["error"] = why; }
                    else { sreply["ok"] = true; sreply["state"] = snap; }
                }
                catch (Exception ex) when (ex is TimeoutException or JsonException) { sreply["ok"] = false; sreply["error"] = ex.Message; }
                await c.Session.SendAsync(sreply.ToJsonString(), _cts.Token);
                break;
            case "crash": // tablet app crashed in its previous run: keep the report in the PC log for diagnosis
                string report = node!["text"]?.GetValue<string>() ?? "";
                Log.Error($"Tablet {c.Name} crash report:{Environment.NewLine}{(report.Length > 20000 ? report[..20000] : report)}");
                break;
            case "ping":
                await c.Session.SendAsync("{\"t\":\"pong\"}", _cts.Token);
                break;
            case "capture":
                c.Capturing = node!["on"]?.GetValue<bool>() ?? false;
                c.Crosshair = c.Capturing && (node["crosshair"]?.GetValue<bool>() ?? true);
                c.CameraHz = Math.Clamp(node["hz"]?.GetValue<int>() ?? _settings.CameraHz, 1, 10);
                UpdateDcsActivity();
                break;
            case "stop":
                _dcs.Stop();
                break;
            case "files":
            case "fileSave":
            case "fileLoad":
                await HandleFile(c, type, node!);
                break;
            case "kbSync": // "sync now" on the tablet
                await _kneeboard.RebuildAsync();
                if (_kneeboard.ManifestJson is { } m) await c.Session.SendAsync(m, _cts.Token);
                else await SendError(c, "No kneeboard yet: start a flight in DCS");
                break;
            case "kbGet": // tablet asks for images it does not have cached
                foreach (var h in node!["hashes"]?.AsArray().Select(x => x?.GetValue<string>()).OfType<string>() ?? Enumerable.Empty<string>())
                    foreach (var part in _kneeboard.ImageMessages(h))
                        await c.Session.SendAsync(part, _cts.Token);
                KneeboardService.ReleaseMemorySoon();
                break;
            case "elev":
                await HandleElevation(c, node!);
                break;
            case "enter":
                await HandleEnter(c, node!);
                break;
            default:
                await SendError(c, $"unknown message '{type}'");
                break;
        }
    }

    async Task HandleEnter(Client c, JsonObject node)
    {
        try
        {
            var req = node.Deserialize<EntryRequest>(Json) ?? throw new InvalidOperationException("empty request");
            string? moduleId = node["moduleId"]?.GetValue<string>();
            var module = (moduleId != null ? ModuleRegistry.ForId(moduleId) : null)
                         ?? ModuleRegistry.ForDcsType(req.ModuleOverride ?? _dcs.Status?.Model)
                         ?? throw new InvalidOperationException($"Aircraft '{_dcs.Status?.Model ?? "none"}' is not supported for waypoint entry");
            if (!_dcs.Online) throw new InvalidOperationException("DCS is not running a mission (or the hook is not installed)");
            string? seat = ModuleRegistry.ResolveSeat(module, req.Seat, _dcs.Status?.Seat);
            int ms, total;
            if (module is IScriptedModule scripted)
            {
                // cockpit that must be read while typing (F-14B(U) CDNU): the routine runs inside DCSNavLink.lua
                string payload = scripted.BuildPayload(req, seat);
                _dcs.SendScript(scripted.Routine, payload);
                ms = scripted.EstimateMs(payload);
                total = payload.Split(';').Length;
            }
            else
            {
                var cmds = module.Build(req, seat);
                if (cmds.Count == 0) throw new InvalidOperationException("nothing to enter");
                _dcs.SendKeys(cmds);
                ms = cmds.Sum(k => k.DelayMs) + cmds.Count * 20;
                total = cmds.Count;
            }
            Log.Info($"{c.Name}: entering {req.Plans.Sum(p => p.Points.Count)} points into {module.DisplayName} (seat {seat ?? "-"})");
            await c.Session.SendAsync(JsonSerializer.Serialize(new { t = "entry", state = "started", total, etaMs = ms, module = module.DisplayName }, Json), _cts.Token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            await SendError(c, ex.Message);
        }
    }

    /// <summary>Waypoint / plan files in the user's chosen data folder. Replies {t:"fileReply", req, ok, ...}.</summary>
    async Task HandleFile(Client c, string type, JsonObject node)
    {
        var reply = new JsonObject { ["t"] = "fileReply", ["req"] = node["req"]?.GetValue<string>() ?? "" };
        var store = new Core.Storage.NavFileStore(_settings.DataDir);
        try
        {
            switch (type)
            {
                case "files":
                    reply["folder"] = store.Folder;
                    reply["items"] = new JsonArray(store.List().Select(f => (JsonNode)new JsonObject
                    {
                        ["name"] = f.Name, ["size"] = f.Size, ["modified"] = new DateTimeOffset(f.ModifiedUtc).ToUnixTimeMilliseconds(),
                    }).ToArray());
                    break;
                case "fileSave":
                    string name = Core.Storage.NavFileStore.SafeName(node["name"]?.GetValue<string>());
                    var content = node["content"] as JsonObject ?? throw new InvalidDataException("no content");
                    content["savedAt"] = DateTimeOffset.UtcNow.ToString("o");
                    var result = store.Save(name, (JsonObject)content.DeepClone(), node["overwrite"]?.GetValue<bool>() ?? false);
                    reply["name"] = name;
                    if (result == Core.Storage.SaveResult.Exists) reply["exists"] = true;
                    else Log.Info($"{c.Name}: saved '{name}' to {store.Folder}");
                    break;
                case "fileLoad":
                    reply["name"] = node["name"]?.GetValue<string>();
                    reply["content"] = store.Load(node["name"]?.GetValue<string>() ?? "");
                    break;
            }
            reply["ok"] = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            reply["ok"] = false;
            reply["error"] = ex.Message;
            Log.Warn($"{c.Name}: {type} failed: {ex.Message}");
        }
        await c.Session.SendAsync(reply.ToJsonString(), _cts.Token);
    }

    async Task HandleElevation(Client c, JsonObject node)
    {
        string req = node["req"]?.GetValue<string>() ?? "";
        try
        {
            var pts = node["points"]!.AsArray().Select(a => (a![0]!.GetValue<double>(), a[1]!.GetValue<double>())).ToList();
            var values = await _dcs.GetElevationsAsync(pts, _cts.Token);
            await c.Session.SendAsync(JsonSerializer.Serialize(new { t = "elev", req, values }, Json), _cts.Token);
        }
        catch (OperationCanceledException)
        {
            await c.Session.SendAsync(JsonSerializer.Serialize(new { t = "elev", req, error = "DCS did not answer (no mission running?)" }, Json), _cts.Token);
        }
    }

    Task SendError(Client c, string message) =>
        c.Session.SendAsync(JsonSerializer.Serialize(new { t = "error", msg = message }, Json), _cts.Token);

    string StatusJson()
    {
        var s = _dcs.Status;
        bool online = _dcs.Online;
        var module = online ? ModuleRegistry.ForDcsType(s!.Model) : null;
        return JsonSerializer.Serialize(new
        {
            t = "status",
            hook = _dcs.HookAlive,
            gui = _dcs.GuiHookAlive,
            inFlight = _dcs.Mission?.InFlight == true,
            diag = _dcs.LastDiagnostic,
            dcs = online,
            type = online ? s!.Model : null,
            seat = s?.Seat,
            moduleId = module?.Id,
            f10 = online && s!.F10,
            busy = s?.Busy ?? false,
            done = s?.CmdIndex ?? 0,
            total = s?.CmdCount ?? 0,
        }, Json);
    }

    void UpdateDcsActivity()
    {
        var capturing = _clients.Keys.Where(k => k.Capturing).ToList();
        _dcs.SetActive(!_clients.IsEmpty, capturing.Count == 0 ? 0 : capturing.Max(k => k.CameraHz), capturing.Any(k => k.Crosshair));
    }

    void Broadcast(string json, Func<Client, bool> filter)
    {
        foreach (var c in _clients.Keys.Where(filter))
            _ = c.Session.SendAsync(json, _cts.Token).ContinueWith(t => { if (t.IsFaulted) c.Tcp.Dispose(); }, TaskScheduler.Default);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        foreach (var c in _clients.Keys) c.Tcp.Dispose();
    }
}
