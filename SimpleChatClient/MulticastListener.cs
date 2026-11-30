using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SimpleChatClient;

/// <summary>
/// Chapter 5: joins the multicast group and raises Notice for every announcement.
/// Start() is called from the UI thread, so the await in the loop returns to the UI thread
/// and Notice can touch controls directly (Chapter 4).
/// </summary>
public sealed class MulticastListener : IDisposable
{
    private static readonly IPAddress Group = IPAddress.Parse("239.255.42.99");
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    public event Action<string>? Notice;

    public void Start(int port)
    {
        _udp = new UdpClient(AddressFamily.InterNetwork);
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); // several clients on one PC
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
        _udp.JoinMulticastGroup(Group);

        _cts = new CancellationTokenSource();
        _ = LoopAsync(_udp, _cts.Token);
    }

    private async Task LoopAsync(UdpClient udp, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult r = await udp.ReceiveAsync(ct);
                string s = Encoding.UTF8.GetString(r.Buffer);
                if (s.StartsWith("NOTICE|", StringComparison.Ordinal)) Notice?.Invoke(s[7..]);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _udp?.DropMulticastGroup(Group); } catch { }
        _udp?.Dispose();
        _cts?.Dispose();
    }
}
