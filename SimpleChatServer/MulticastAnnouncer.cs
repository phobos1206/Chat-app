using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SimpleChatServer;

/// <summary>
/// Chapter 5: UDP multicast. The server sends ONE datagram to the group address
/// and every client that joined the group receives it (type "/announce text" in the server console).
/// </summary>
internal sealed class MulticastAnnouncer : IDisposable
{
    public static readonly IPAddress Group = IPAddress.Parse("239.255.42.99"); // administratively scoped range
    private readonly UdpClient _udp = new();
    private readonly IPEndPoint _dest;

    public MulticastAnnouncer(int port)
    {
        _dest = new IPEndPoint(Group, port);
        _udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1); // stay on the LAN
        _udp.MulticastLoopback = true; // clients on the same PC also receive it
    }

    public async Task AnnounceAsync(string text)
    {
        byte[] data = Encoding.UTF8.GetBytes("NOTICE|" + text.Replace('\n', ' ').Replace('\r', ' '));
        await _udp.SendAsync(data, data.Length, _dest);
    }

    public void Dispose() => _udp.Dispose();
}
