using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCSNavLink.Core;
using DCSNavLink.Core.Dcs;
using DCSNavLink.Core.Modules;
using DCSNavLink.Core.Protocol;

// Usage: dotnet run -- <path to DCSNavLink.exe>
string exe = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\DCSNavLink.Server\bin\Debug\net10.0-windows\DCSNavLink.exe"));
const string Password = "e2e-secret";
const int Port = 42190;
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); if (!ok) failures++; }

// ---- isolated settings with a known password (same format AppSettings writes)
string home = Path.Combine(Path.GetTempPath(), "dcsnavlink-e2e-" + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(home);
var salt = RandomNumberGenerator.GetBytes(16);
var key = SecureChannel.DeriveKey(Password, salt);
File.WriteAllText(Path.Combine(home, "settings.json"), JsonSerializer.Serialize(new
{
    TcpPort = Port, DiscoveryPort = 42191, ServerName = "E2E", SaltB64 = Convert.ToBase64String(salt),
    ProtectedKeyB64 = Convert.ToBase64String(ProtectedData.Protect(key, salt, DataProtectionScope.CurrentUser)),
    ExtraSavedGamesDirs = Array.Empty<string>(), CameraHz = 5, LoopbackOnly = true,
    DataDir = Path.Combine(home, "OneDrive", "DCS plans"),
}));

// ---- fake DCS: listens where the Lua hook listens, talks to the server's port
using var dcs = new UdpClient(new IPEndPoint(IPAddress.Loopback, 42111));
dcs.Client.IOControl(-1744830452 /* SIO_UDP_CONNRESET */, new byte[] { 0 }, null);
var toServer = new IPEndPoint(IPAddress.Loopback, 42112);
var fromServer = new List<string>();
var dcsCts = new CancellationTokenSource();
string status = "I|F-16C_50|0|1|0|1|0|";
_ = Task.Run(async () =>
{
    while (!dcsCts.IsCancellationRequested)
    {
        try
        {
            var r = await dcs.ReceiveAsync(dcsCts.Token);
            var msg = Encoding.UTF8.GetString(r.Buffer);
            lock (fromServer) fromServer.Add(msg);
            if (msg.StartsWith("E|"))
            {
                var f = msg.Split('|');
                var n = f[2].Split(';').Length;
                Send($"E|{f[1]}|{string.Join(";", Enumerable.Range(0, n).Select(i => (100 + i).ToString()))}");
            }
            if (msg.StartsWith("H|5")) Send("P|41.6086000|41.6000000|10.5|25000|1");
            if (msg.StartsWith("G|"))
            {
                // stand-in projection: lat = x/10000 + 70, lon = y/10000
                var f = msg.Split('|');
                Send($"G|{f[1]}|{string.Join(";", f[2].Split(';').Select(p => p.Split(',')).Select(p => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture) / 10000 + 70:F7},{double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) / 10000:F7}")))}");
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
    }
});
_ = Task.Run(async () => { while (!dcsCts.IsCancellationRequested) { Send(status); await Task.Delay(500); } });
void Send(string s) { var b = Encoding.UTF8.GetBytes(s); dcs.Send(b, b.Length, toServer); }
List<string> Seen(string prefix) { lock (fromServer) return fromServer.Where(m => m.StartsWith(prefix)).ToList(); }

// ---- start the real server
var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
psi.Environment["DCSNAVLINK_HOME"] = home;
// isolated Saved Games with one DCS profile holding a personal kneeboard image
string savedGames = Path.Combine(home, "SavedGames");
Directory.CreateDirectory(Path.Combine(savedGames, "DCS", "Config"));
Directory.CreateDirectory(Path.Combine(savedGames, "DCS", "Kneeboard"));
byte[] personalCard = Enumerable.Range(0, 900_000).Select(i => (byte)(i * 7)).ToArray(); // > 1 chunk
File.WriteAllBytes(Path.Combine(savedGames, "DCS", "Kneeboard", "my_card.png"), personalCard);
psi.Environment["DCSNAVLINK_SAVEDGAMES"] = savedGames;
string miz = DCSNavLink.Tests.MizFactory.Write(home);
using var server = Process.Start(psi)!;
try
{
    // wait until the server listens (cold starts right after a build can take several seconds)
    var up = Stopwatch.StartNew();
    while (up.ElapsedMilliseconds < 15000 && !server.HasExited)
    {
        try { using var probe = new TcpClient(); await probe.ConnectAsync(IPAddress.Loopback, Port); break; }
        catch (SocketException) { await Task.Delay(250); }
    }
    await Task.Delay(1500); // let the rejected probe's 1 s penalty pass and a DCS status arrive
    Check(!server.HasExited, $"server process starts ({up.ElapsedMilliseconds} ms)");

    // wrong password is rejected
    using (var bad = new TcpClient())
    {
        try { await bad.ConnectAsync(IPAddress.Loopback, Port); }
        catch (SocketException) { failures++; Console.WriteLine("FAIL  server not listening on " + Port); throw; }
        bool rejected = false;
        try { await SecureChannel.ClientHandshakeAsync(bad.GetStream(), "wrong", CancellationToken.None); }
        catch (Exception) { rejected = true; }
        Check(rejected, "wrong password rejected");
    }

    using var tcp = new TcpClient();
    await tcp.ConnectAsync(IPAddress.Loopback, Port);
    using var s = await SecureChannel.ClientHandshakeAsync(tcp.GetStream(), Password, CancellationToken.None);
    var inbox = new List<JsonObject>();
    _ = Task.Run(async () =>
    {
        try { while (true) { var m = JsonNode.Parse(await s.ReceiveAsync(CancellationToken.None))!.AsObject(); lock (inbox) inbox.Add(m); } }
        catch { }
    });
    async Task<JsonObject?> Wait(Func<JsonObject, bool> pred, int ms = 4000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            lock (inbox) { var m = inbox.FirstOrDefault(pred); if (m != null) { inbox.Remove(m); return m; } }
            await Task.Delay(50);
        }
        return null;
    }
    await s.SendAsync("{\"t\":\"hello\"}", default);

    var hello = await Wait(m => (string?)m["t"] == "hello");
    Check(hello?["modules"]?.AsArray().Count == ModuleRegistry.All.Count, $"hello lists {ModuleRegistry.All.Count} modules");
    var st = await Wait(m => (string?)m["t"] == "status" && (bool?)m["dcs"] == true);
    Check((string?)st?["moduleId"] == "f16c" && (bool?)st?["f10"] == true, "status: F-16 detected, F10 map active");

    // capture mode -> heartbeat with camera rate + crosshair, camera stream relayed
    await s.SendAsync("{\"t\":\"capture\",\"on\":true,\"hz\":5,\"crosshair\":true}", default);
    var cam = await Wait(m => (string?)m["t"] == "cam");
    Check(cam != null && Math.Abs((double)cam["lat"]! - 41.6086) < 1e-6 && (bool)cam["f10"]!, "camera position relayed to tablet");
    Check(Seen("C|1").Count > 0 && Seen("H|5").Count > 0, "DCS got crosshair on + 5 Hz subscription");

    // elevation lookup round trip
    await s.SendAsync("{\"t\":\"elev\",\"req\":\"r1\",\"points\":[[41.1,41.2],[42.0,42.0]]}", default);
    var ev = await Wait(m => (string?)m["t"] == "elev");
    Check(ev?["values"]?.AsArray().Select(v => (double)v!).SequenceEqual(new[] { 100.0, 101.0 }) == true, "elevation lookup through DCS");

    // flight plan entry -> key batch reaches DCS, matches the module's sequence
    var plan = new { name = "P1", startIndex = 3, points = new[] { new { name = "A", lat = 41.6, lon = 41.6, elevM = 10.0 }, new { name = "B", lat = 42.1, lon = 42.3, elevM = 300.0 } } };
    await s.SendAsync(JsonSerializer.Serialize(new { t = "enter", plans = new[] { plan } }), default);
    var started = await Wait(m => (string?)m["t"] == "entry");
    var expected = ModuleRegistry.ForId("f16c")!.Build(new EntryRequest
    {
        Plans = { new FlightPlan { Name = "P1", StartIndex = 3, Points = { new("A", 41.6, 41.6, 10), new("B", 42.1, 42.3, 300) } } },
    }, null);
    await Task.Delay(300);
    var k = Seen("K|");
    int got = k.Sum(d => d.Split('|')[4].Split(';', StringSplitOptions.RemoveEmptyEntries).Length);
    Check((string?)started?["state"] == "started" && got == expected.Count, $"entry: {got}/{expected.Count} key commands delivered to DCS");
    var batch = k.FirstOrDefault()?.Split('|')[1];
    Send($"D|{batch}|done|");
    Check(await Wait(m => (string?)m["t"] == "entry" && (string?)m["state"] == "done") != null, "entry completion relayed to tablet");

    // kneeboard: flight starts (GUI hook message) -> PC builds pages and pushes them; tablet pulls an image by hash
    status = "I|F-16C_50|0|1|0|1|0||Enfield-1|Enfield";
    Send($"M|12|F-16C_50|{miz}");
    var kb = await Wait(m => (string?)m["t"] == "kb" && (string?)m["mission"] == "test-mission", 10000);
    var kinds = kb?["pages"]?.AsArray().Select(p => (string)p!["kind"]!).ToList() ?? new();
    Check(kinds.Take(3).SequenceEqual(new[] { "briefing", "route", "radios" }) && kinds.Count(k => k == "image") == 3,
        $"kneeboard pushed on flight start: {string.Join(",", kinds)}");
    var routeLat = kb?["pages"]?[1]?["data"]?["points"]?[0]?["lat"];
    Check(routeLat != null && Math.Abs((double)routeLat - (70 - 28.4)) < 1e-6, "route coordinates converted through DCS");
    var personal = kb?["pages"]?.AsArray().FirstOrDefault(p => (string?)p!["title"] == "my_card");
    Check(personal != null, "personal Saved Games kneeboard image listed");
    if (personal != null)
    {
        string hash = (string)personal["hash"]!;
        await s.SendAsync(JsonSerializer.Serialize(new { t = "kbGet", hashes = new[] { hash } }), default);
        var parts = new SortedDictionary<int, byte[]>();
        int total = 1;
        while (parts.Count < total)
        {
            var part = await Wait(m => (string?)m["t"] == "kbImg" && (string?)m["hash"] == hash);
            if (part == null) break;
            total = (int)part["parts"]!;
            parts[(int)part["part"]!] = Convert.FromBase64String((string)part["data"]!);
        }
        Check(parts.Values.SelectMany(b => b).SequenceEqual(personalCard), $"image delivered byte-exact in {total} chunks");
    }

    // plan files: the tablet saves / lists / opens files that the PC writes into the chosen (synced) folder
    string dataDir = Path.Combine(home, "OneDrive", "DCS plans");
    int reqN = 0;
    async Task<JsonObject?> FileReq(object msg)
    {
        var node = JsonSerializer.SerializeToNode(msg)!.AsObject();
        string req = "f" + (++reqN);
        node["req"] = req;
        await s.SendAsync(node.ToJsonString(), default);
        return await Wait(m => (string?)m["t"] == "fileReply" && (string?)m["req"] == req);
    }
    var doc = new
    {
        format = "dcsnavlink-1",
        waypoints = new[] { new { id = "a1", name = "ALPHA", lat = 41.6, lon = 41.6, elevM = 10.0 } },
        plans = new[] { new { id = "p1", name = "Strike", pointIds = new[] { "a1" }, moduleId = "f16c" } },
    };
    var empty = await FileReq(new { t = "files" });
    Check((bool?)empty?["ok"] == true && empty?["items"]?.AsArray().Count == 0, "plan files: empty folder listed");
    var saved = await FileReq(new { t = "fileSave", name = "Gori strike", overwrite = false, content = doc });
    Check((bool?)saved?["ok"] == true && saved?["exists"] == null && File.Exists(Path.Combine(dataDir, "Gori strike.dcsnav.json")),
        "plan files: saved by the PC into the chosen folder");
    var again = await FileReq(new { t = "fileSave", name = "Gori strike", overwrite = false, content = doc });
    Check((bool?)again?["exists"] == true, "plan files: existing file not overwritten without confirmation");
    var over = await FileReq(new { t = "fileSave", name = "Gori strike", overwrite = true, content = doc });
    Check((bool?)over?["ok"] == true && over?["exists"] == null, "plan files: overwrite after confirmation");
    var escape = await FileReq(new { t = "fileSave", name = @"..\..\escape", overwrite = true, content = doc });
    Check((bool?)escape?["ok"] == true && !File.Exists(Path.Combine(home, "escape.dcsnav.json")) && File.Exists(Path.Combine(dataDir, "_.._escape.dcsnav.json")),
        "plan files: name cannot escape the folder");
    var listed = await FileReq(new { t = "files" });
    Check(listed?["items"]?.AsArray().Count == 2, "plan files: listed for the tablet");
    var opened = await FileReq(new { t = "fileLoad", name = "Gori strike" });
    Check((string?)opened?["content"]?["plans"]?[0]?["moduleId"] == "f16c" && opened?["content"]?["savedAt"] != null, "plan files: opened with content");
    var badFile = await FileReq(new { t = "fileSave", name = "x", overwrite = true, content = new { format = "nope" } });
    Check((bool?)badFile?["ok"] == false && badFile?["error"] != null, "plan files: invalid content refused: " + badFile?["error"]);

    // multiplayer-style flight: the mission file is NOT accessible to the PC; the GUI hook sends the mission from
    // DCS memory as JSON chunks -> full briefing / route / radios anyway
    string missionJson = DCSNavLink.Tests.MizFactory.MissionAsHookJson().ToJsonString();
    Send(@"M|12|F-16C_50|C:\Users\x\AppData\Local\Temp\DCS\Mission\server_mission.miz");
    const int chunk = 700;
    int nChunks = (missionJson.Length + chunk - 1) / chunk;
    for (int i = 0; i < nChunks; i++)
        Send($"J|srv1|{i + 1}|{nChunks}|{missionJson.Substring(i * chunk, Math.Min(chunk, missionJson.Length - i * chunk))}");
    var kbSrv = await Wait(m => (string?)m["t"] == "kb" && (string?)m["mission"] == "server_mission", 10000);
    var srvKinds = kbSrv?["pages"]?.AsArray().Select(p => (string)p!["kind"]!).ToList() ?? new();
    Check(srvKinds.Take(3).SequenceEqual(new[] { "briefing", "route", "radios" }),
        $"server flight (mission file not accessible): kneeboard from DCS memory in {nChunks} chunks: {string.Join(",", srvKinds)}");
    Check((string?)kbSrv?["unit"] == "Enfield-1", "server flight: own slot (unit 12) found in the mission data");
    Check(kbSrv?["warnings"]?.AsArray().Any(w => ((string)w!).Contains("embedded in the mission")) == true,
        "server flight: honest note that embedded mission images need the file");
    var st2 = await Wait(m => (string?)m["t"] == "status" && (bool?)m["gui"] == true && (bool?)m["inFlight"] == true);
    Check(st2 != null, "status tells the tablet the GUI hook is alive and a flight is running");

    // F-14B(U): no key list - the PC sends the CDNU routine request (B datagrams) that DCSNavLink.lua executes
    status = "I|F-14BU|0|0|0|1|0||Rio-1|Rio";
    await Task.Delay(1200);
    var bu = new { name = "BU", startIndex = 51, points = new[] { new { name = "IP", lat = 42.0, lon = 42.0, elevM = 100.0 }, new { name = "TGT", lat = 42.2, lon = 42.4, elevM = 0.0 } } };
    await s.SendAsync(JsonSerializer.Serialize(new { t = "enter", plans = new[] { bu } }), default);
    var buStarted = await Wait(m => (string?)m["t"] == "entry" && (string?)m["state"] == "started");
    await Task.Delay(300);
    var bMsgs = Seen("B|");
    string bText = string.Concat(bMsgs.Select(b => b.Split('|', 5)[4]));
    Check(buStarted != null && (int?)buStarted["total"] == 2 && bText.StartsWith("F14BU\n51,IP,") && bText.Contains(";52,TGT,"),
        "F-14B(U): CDNU routine request delivered to DCS: " + bText.Replace("\n", "\\n"));

    // unsupported aircraft is refused with a clear error
    status = "I|P-51D|0|0|0|1|0|";
    await Task.Delay(800);
    await s.SendAsync(JsonSerializer.Serialize(new { t = "enter", plans = new[] { plan } }), default);
    var err = await Wait(m => (string?)m["t"] == "error");
    Check(err != null && ((string)err["msg"]!).Contains("not supported"), "unsupported aircraft refused: " + err?["msg"]);

    // capture off -> no more camera data requested
    await s.SendAsync("{\"t\":\"capture\",\"on\":false}", default);
    await Task.Delay(1500);
    Check(Seen("C|0").Count > 0 && Seen("H|0").Count > 0, "capture off: crosshair hidden, camera stream stopped");

    // footprint
    server.Refresh();
    var cpu0 = server.TotalProcessorTime;
    await Task.Delay(5000);
    server.Refresh();
    double cpuPct = (server.TotalProcessorTime - cpu0).TotalMilliseconds / 5000.0 / Environment.ProcessorCount * 100;
    Console.WriteLine($"INFO  server working set {server.WorkingSet64 / 1024 / 1024} MB, private {server.PrivateMemorySize64 / 1024 / 1024} MB, CPU while connected {cpuPct:F3}% of machine");
}
finally
{
    dcsCts.Cancel();
    if (!server.HasExited) server.Kill();
    await Task.Delay(300);
    if (failures > 0 && File.Exists(Path.Combine(home, "log.txt"))) Console.WriteLine("--- server log ---\n" + File.ReadAllText(Path.Combine(home, "log.txt")));
    try { Directory.Delete(home, true); } catch { }
}
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
