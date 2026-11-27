using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DCSNavLink.Server;

/// <summary>Answers LAN discovery probes ("DCSNAVLINK?") with "DCSNAVLINK!|name|tcpPort". Costs nothing while idle.</summary>
public sealed class Discovery : IDisposable
{
    readonly UdpClient _udp;
    readonly CancellationTokenSource _cts = new();
    readonly byte[] _reply;

    public Discovery(AppSettings s)
    {
        _udp = new UdpClient(new IPEndPoint(s.LoopbackOnly ? IPAddress.Loopback : IPAddress.Any, s.DiscoveryPort));
        _reply = Encoding.UTF8.GetBytes($"DCSNAVLINK!|{s.ServerName.Replace("|", "")}|{s.TcpPort}");
        _ = Loop();
    }

    async Task Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var r = await _udp.ReceiveAsync(_cts.Token);
                if (r.Buffer.Length == 11 && Encoding.ASCII.GetString(r.Buffer) == "DCSNAVLINK?")
                    await _udp.SendAsync(_reply, r.RemoteEndPoint, _cts.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _udp.Dispose();
    }
}
