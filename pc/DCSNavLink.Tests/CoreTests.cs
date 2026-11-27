using System.Net;
using System.Net.Sockets;
using DCSNavLink.Core;
using DCSNavLink.Core.Dcs;
using DCSNavLink.Core.Geo;
using DCSNavLink.Core.Modules;
using DCSNavLink.Core.Protocol;
using Xunit;

namespace DCSNavLink.Tests;

public class CoordTests
{
    [Fact]
    public void Ddm_carries_rounding_into_degrees()
    {
        // 41.9999999° = 41°59.999994' -> rounds to 42°00.000'
        Assert.Equal("4200000", CoordFormat.DdmDigits(41.9999999, true, 3));
        var d = CoordFormat.ToDdm(-41.5, true, 3);
        Assert.Equal('S', d.Hem);
        Assert.Equal((41, 30, "000"), (d.Deg, d.MinWhole, d.MinFrac));
    }

    [Fact]
    public void Ddm_longitude_has_three_degree_digits()
    {
        Assert.Equal("0414712", CoordFormat.DdmDigits(41.7853, false, 2)); // 41°47.118'
    }

    [Fact]
    public void Dms_carries()
    {
        Assert.Equal("420000", CoordFormat.DmsDigits(41.99999, true));
        var d = CoordFormat.ToDms(41.2058, true);
        Assert.Equal((41, 12, 21), (d.Deg, d.Min, d.Sec)); // 41.2058 = 41°12'20.88" rounds to 21"
    }

    [Theory]
    [InlineData(0.0, 0.0, "31N AA 66021 00000")]
    [InlineData(0.0, 3.0, "31N EA 00000 00000")]
    public void Mgrs_known_points(double lat, double lon, string expected)
    {
        Assert.Equal(expected, Mgrs.FromLatLon(lat, lon).Format());
    }

    [Fact]
    public void Mgrs_truncates_precision()
    {
        Assert.Equal("31N AA 660 000", Mgrs.FromLatLon(0, 0).Format(3));
    }
}

public class CodecTests
{
    [Fact]
    public void Parses_status_and_camera()
    {
        var s = Assert.IsType<DcsStatus>(DcsCodec.Parse("I|F-16C_50|0|1|0|1|0|"));
        Assert.Equal("F-16C_50", s.Model);
        Assert.True(s.F10);
        var c = Assert.IsType<DcsCamera>(DcsCodec.Parse("P|41.6000000|41.6000000|12.5|30000|1"));
        Assert.Equal(12.5, c.ElevM);
    }

    [Fact]
    public void Splits_large_batches_into_chunks()
    {
        var cmds = Enumerable.Range(0, 2000).Select(i => new KeyCmd(17, 3000 + i % 50, 100, -1)).ToList();
        var dgrams = DcsCodec.KeyBatch("b1", cmds);
        Assert.True(dgrams.Count > 1);
        Assert.All(dgrams, d => Assert.True(d.Length < DcsCodec.MaxChunkChars + 40));
        var joined = string.Concat(dgrams.Select(d => d.Split('|')[4]));
        Assert.Equal(2000, joined.Split(';', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.StartsWith("17,3000,-1,100,1;", joined);
    }
}

public class SecureChannelTests
{
    static async Task<(string? serverError, string? clientError, string? echoed)> Run(string serverPw, string clientPw, bool tamper = false)
    {
        var salt = new byte[16];
        var key = SecureChannel.DeriveKey(serverPw, salt);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string? se = null, ce = null, echoed = null;
        var server = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            try
            {
                using var sess = await SecureChannel.ServerHandshakeAsync(tcp.GetStream(), key, salt, CancellationToken.None);
                var msg = await sess.ReceiveAsync(CancellationToken.None);
                await sess.SendAsync("echo:" + msg, CancellationToken.None);
            }
            catch (Exception ex) { se = ex.GetType().Name; }
        });
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, port);
            try
            {
                var stream = client.GetStream();
                using var sess = await SecureChannel.ClientHandshakeAsync(stream, clientPw, CancellationToken.None);
                if (tamper) await SecureChannel.WriteFrameAsync(stream, new byte[40], CancellationToken.None);
                else
                {
                    await sess.SendAsync("{\"t\":\"ping\"}", CancellationToken.None);
                    echoed = await sess.ReceiveAsync(CancellationToken.None);
                }
            }
            catch (Exception ex) { ce = ex.GetType().Name; }
        }
        await server;
        listener.Stop();
        return (se, ce, echoed);
    }

    [Fact]
    public async Task Correct_password_round_trips()
    {
        var r = await Run("hunter22", "hunter22");
        Assert.Null(r.serverError);
        Assert.Equal("echo:{\"t\":\"ping\"}", r.echoed);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var r = await Run("hunter22", "hunter23");
        Assert.Equal(nameof(AuthenticationFailedException), r.serverError);
        Assert.NotNull(r.clientError);
    }

    [Fact]
    public async Task Forged_frame_is_rejected()
    {
        var r = await Run("hunter22", "hunter22", tamper: true);
        Assert.NotNull(r.serverError); // AuthenticationTagMismatchException
        Assert.NotEqual(nameof(AuthenticationFailedException), r.serverError);
    }
}

public class ModuleTests
{
    static readonly List<NavPoint> Pts = new()
    {
        new("ALPHA", 41.6086, 41.6000, 10),
        new("BRAVO", -33.9, -70.5, 520.4),
        new("CHARLIE", 42.17999, 42.48001, 152),
    };

    [Fact]
    public void Registry_has_modules_and_no_duplicate_types()
    {
        Assert.NotEmpty(ModuleRegistry.All);
        var dupes = ModuleRegistry.All.SelectMany(m => m.DcsTypes.Select(t => (t, m.Id))).GroupBy(x => x.t, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(",", g.Select(x => x.Id))}").ToList();
        Assert.Empty(dupes);
        Assert.Equal(ModuleRegistry.All.Count, ModuleRegistry.All.Select(m => m.Id).Distinct().Count());
    }

    public static IEnumerable<object?[]> Cases()
    {
        foreach (var m in ModuleRegistry.All)
        {
            var seats = m.Capabilities.Seats.Count > 0 ? m.Capabilities.Seats.Cast<string?>() : new string?[] { null };
            var routes = m.Capabilities.Routes.Count > 0 ? m.Capabilities.Routes.Cast<string?>() : new string?[] { null };
            foreach (var s in seats)
                foreach (var r in routes)
                    yield return new object?[] { m.Id, s, r };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_module_builds_a_sane_sequence(string id, string? seat, string? route)
    {
        var m = ModuleRegistry.ForId(id)!;
        var caps = m.Capabilities;
        // southern/western hemisphere point may be invalid for some jets' keypads; we still expect a sequence
        var pts = caps.MaxPoints is > 0 and < 3 ? Pts.Take(caps.MaxPoints).ToList() : Pts;
        var req = new EntryRequest
        {
            Plans = { new FlightPlan { Name = "TEST", Points = pts, Route = route, StartIndex = caps.SupportsStartIndex ? caps.DefaultStartIndex : null } },
        };
        if (m is IScriptedModule scripted)
        {
            // display-reading routine: the PC only validates and builds the data
            Assert.False(string.IsNullOrWhiteSpace(scripted.BuildPayload(req, seat)));
            return;
        }
        List<KeyCmd> cmds;
        try { cmds = m.Build(req, seat); }
        catch (InvalidOperationException ex)
        {
            // modules may refuse what the jet cannot hold (one-point slots, hemispheres) - with a readable reason,
            // but a single ordinary northern/eastern point must always work
            Assert.Contains(m.DisplayName.Split(' ')[0], ex.Message);
            req.Plans[0].Points = Pts.Take(1).ToList();
            cmds = m.Build(req, seat);
        }
        Assert.NotEmpty(cmds);
        Assert.All(cmds, c =>
        {
            Assert.True(c.Dev >= 0 && c.Code >= 0, $"{id}: negative device/code");
            Assert.True(c.DelayMs is >= 0 and <= 10000, $"{id}: odd delay {c.DelayMs}");
            Assert.False(double.IsNaN(c.Value));
            if (c.Dev > 0) Assert.True(c.Code >= 3000 || c.Code > 0, $"{id}: code {c.Code}");
        });
    }

    [Fact]
    public void F16_writes_start_steerpoint_and_three_fields_per_point()
    {
        var m = ModuleRegistry.ForDcsType("F-16C_50")!;
        var cmds = m.Build(new EntryRequest { Plans = { new FlightPlan { Points = Pts.Take(1).ToList(), StartIndex = 7 } } }, null);
        // RTN, RTN, LIST, 1 (DEST page), SEQ, then steerpoint "7" + ENTR
        Assert.Equal(new[] { 3032, 3032, 3015, 3003, 3033, 3009, 3016 }, cmds.Take(7).Select(c => c.Code).ToArray());
        // ENTR: steerpoint number, lat, lon, elev, final "show first steerpoint"
        Assert.Equal(5, cmds.Count(c => c.Code == 3016));
    }

    [Fact]
    public void Route_limits_and_bounds_are_enforced_and_serialised_for_the_tablet()
    {
        var f14 = ModuleRegistry.ForId("f14")!;
        var ex = Assert.Throws<InvalidOperationException>(() =>
            f14.Build(new EntryRequest { Plans = { new FlightPlan { Name = "x", Route = "FP", Points = Pts.Take(2).ToList() } } }, null));
        Assert.Contains("route FP holds 1", ex.Message);
        Assert.NotEmpty(f14.Build(new EntryRequest { Plans = { new FlightPlan { Name = "x", Points = Pts.Take(1).ToList() } } }, null));

        var viggen = ModuleRegistry.ForId("ajs37")!;
        Assert.Throws<InvalidOperationException>(() =>
            viggen.Build(new EntryRequest { Plans = { new FlightPlan { Name = "v", Points = Pts.Skip(1).Take(1).ToList() } } }, null));

        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        string j14 = System.Text.Json.JsonSerializer.Serialize(ModuleInfo.From(f14), web);
        Assert.Contains("\"routeMaxPoints\":{\"WP\":3,\"FP\":1", j14);
        Assert.Contains("\"pointBounds\":null", j14);
        Assert.Contains("\"pointBounds\":{\"minLat\":0,\"maxLat\":90,\"minLon\":0,\"maxLon\":100,\"reason\":", System.Text.Json.JsonSerializer.Serialize(ModuleInfo.From(viggen), web));
    }

    [Fact]
    public void F14BU_payload_is_number_name_mgrs8_feet()
    {
        var m = (IScriptedModule)ModuleRegistry.ForDcsType("F-14BU")!;
        string payload = m.BuildPayload(new EntryRequest { Plans = { new FlightPlan { Points = {
            new NavPoint("ip-1 alpha!", 0.0, 0.0, 30.48),     // name cleaned to 5 chars [A-Z0-9]
            new NavPoint("Dead Sea", 31.5, 35.5, -400),       // below sea level -> 0 ('-' deletes the field)
        } } } }, null);
        Assert.Equal("51,IP1AL,31NAA66020000,100;52,DEADS," + Mgrs.FromLatLon(31.5, 35.5).Format(4, false) + ",0", payload);
        Assert.Equal("F14BU", m.Routine);
        Assert.Throws<InvalidOperationException>(() => m.BuildPayload(new EntryRequest { Plans = { new FlightPlan { StartIndex = 98, Points = Pts.ToList() } } }, null));
        Assert.Throws<InvalidOperationException>(() => m.BuildPayload(new EntryRequest { Plans = { new FlightPlan { StartIndex = 10, Points = Pts.Take(1).ToList() } } }, null));
    }

    [Fact]
    public void Too_many_points_is_an_error()
    {
        var m = ModuleRegistry.ForDcsType("F-16C_50")!;
        var many = Enumerable.Range(0, 120).Select(i => new NavPoint($"P{i}", 41, 41, 0)).ToList();
        Assert.Throws<InvalidOperationException>(() => m.Build(new EntryRequest { Plans = { new FlightPlan { Points = many } } }, null));
    }

    [Fact]
    public void Seat_resolution_uses_dcs_param()
    {
        var fake = ModuleRegistry.All.FirstOrDefault(x => x.Capabilities.Seats.Count >= 2);
        if (fake == null) return;
        Assert.Equal(fake.Capabilities.Seats[1], ModuleRegistry.ResolveSeat(fake, null, "1"));
        Assert.Equal(fake.Capabilities.Seats[0], ModuleRegistry.ResolveSeat(fake, "auto", null));
    }
}
