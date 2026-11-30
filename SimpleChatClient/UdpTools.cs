using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SimpleChatClient;

/// <summary>
/// Chapter 3 + 5: UDP client code.
/// UDP can lose, duplicate or reorder datagrams, so we use a timeout and retries,
/// and we only accept the reply that carries OUR token.
/// </summary>
public static class UdpTools
{
    /// <summary>Round-trip time in ms, or null if all attempts were lost.</summary>
    public static async Task<long?> PingAsync(string host, int udpPort, int attempts = 3, int timeoutMs = 800)
    {
        using var udp = new UdpClient();
        udp.Connect(host, udpPort);

        for (int i = 0; i < attempts; i++)
        {
            string token = Guid.NewGuid().ToString("N");
            byte[] data = Encoding.UTF8.GetBytes("PING|" + token);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(data, data.Length);

            using var timeout = new CancellationTokenSource(timeoutMs);
            try
            {
                while (true) // skip old/duplicate replies until ours arrives
                {
                    UdpReceiveResult r = await udp.ReceiveAsync(timeout.Token);
                    if (Encoding.UTF8.GetString(r.Buffer) == "PONG|" + token) return sw.ElapsedMilliseconds;
                }
            }
            catch (OperationCanceledException) { /* datagram lost: try again */ }
            catch (SocketException) { /* ICMP port unreachable: try again */ }
        }
        return null;
    }

    /// <summary>UDP broadcast: shout "DISCOVER" to the whole LAN; the server answers with its TCP port.</summary>
    public static async Task<(string Host, int TcpPort)?> DiscoverAsync(int udpPort, int timeoutMs = 1500)
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        byte[] data = Encoding.UTF8.GetBytes("DISCOVER");
        await udp.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Broadcast, udpPort));

        using var timeout = new CancellationTokenSource(timeoutMs);
        try
        {
            while (true)
            {
                UdpReceiveResult r = await udp.ReceiveAsync(timeout.Token);
                string s = Encoding.UTF8.GetString(r.Buffer);
                if (s.StartsWith("SERVER|", StringComparison.Ordinal) && int.TryParse(s[7..], out int tcpPort))
                    return (r.RemoteEndPoint.Address.ToString(), tcpPort);
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (SocketException) { return null; }
    }
}
