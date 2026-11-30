using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace SimpleChatServer;

/// <summary>One TCP connection. UserId == 0 means "not logged in yet".</summary>
internal sealed class ClientSession : IDisposable
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public TcpClient Tcp { get; }
    private readonly NetworkStream _stream;
    public StreamReader Reader { get; private set; } = null!;
    public StreamWriter Writer { get; private set; } = null!;
    public string Endpoint { get; }
    public int UserId { get; set; }
    public string Username { get; set; } = "";
    public bool LoggedIn => UserId != 0;

    public ClientSession(TcpClient tcp)
    {
        Tcp = tcp;
        Endpoint = tcp.Client.RemoteEndPoint?.ToString() ?? "unknown";
        _stream = tcp.GetStream();
    }

    /// <summary>
    /// TLS handshake (Chapter 6). After this, Reader/Writer work on the encrypted stream.
    /// ReadLineAsync gathers bytes until '\n' -> handles TCP being a byte stream.
    /// </summary>
    public async Task StartAsync(X509Certificate2 cert, CancellationToken ct)
    {
        using var handshakeTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        handshakeTimeout.CancelAfter(TimeSpan.FromSeconds(10));

        var ssl = new SslStream(_stream, leaveInnerStreamOpen: false);
        await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = cert,
            ClientCertificateRequired = false,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
        }, handshakeTimeout.Token);

        Reader = new StreamReader(ssl, Utf8);
        Writer = new StreamWriter(ssl, Utf8) { AutoFlush = true, NewLine = "\n" };
    }

    /// <summary>One writer at a time, so two broadcasts can never interleave.</summary>
    public async Task SendAsync(string line)
    {
        await _sendLock.WaitAsync();
        try { await Writer.WriteLineAsync(line); }
        finally { _sendLock.Release(); }
    }

    public void Dispose()
    {
        try { Tcp.Close(); } catch { }
        _sendLock.Dispose();
    }
}
