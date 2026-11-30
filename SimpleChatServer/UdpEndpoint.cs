using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SimpleChatServer;

/// <summary>
/// Chapter 3: UDP server. One socket, no connections, one datagram = one message.
///   PING|token  -> PONG|token      (clients measure round-trip time)
///   DISCOVER    -> SERVER|tcpPort  (clients find the server with a UDP broadcast, Chapter 5)
/// </summary>
internal sealed class UdpEndpoint
{
    private readonly int _udpPort, _tcpPort;
    private readonly Action<string> _log;

    public UdpEndpoint(int udpPort, int tcpPort, Action<string> log)
    {
        _udpPort = udpPort;
        _tcpPort = tcpPort;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, _udpPort));
        _log($"UDP (ping + discovery) listening on port {_udpPort}");

        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; } // e.g. ICMP "port unreachable" from a client that vanished

            string msg = Encoding.UTF8.GetString(r.Buffer);
            string? reply =
                msg.StartsWith("PING|", StringComparison.Ordinal) ? "PONG|" + msg[5..] :
                msg == "DISCOVER" ? $"SERVER|{_tcpPort}" :
                null; // anything else is ignored: UDP gives no connection to close

            if (reply == null) continue;
            byte[] data = Encoding.UTF8.GetBytes(reply);
            try { await udp.SendAsync(data, data.Length, r.RemoteEndPoint); }
            catch (SocketException) { }
        }
    }
}
