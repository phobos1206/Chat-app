using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace SimpleChatClient;

/// <summary>Raw TCP connection: connect, send a line, receive lines.</summary>
public sealed class ChatConnection : IDisposable
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _tcp;
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public event Action<string>? LineReceived;

    public async Task ConnectAsync(string host, int port)
    {
        _tcp = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await _tcp.ConnectAsync(host, port, timeout.Token);

        // Chapter 6: wrap the TCP stream in TLS so passwords and messages are encrypted.
        NetworkStream raw = _tcp.GetStream();
        var ssl = new SslStream(raw, leaveInnerStreamOpen: false, (_, cert, _, _) => TrustServer(host, cert));
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
        }, timeout.Token);

        _reader = new StreamReader(ssl, Utf8);
        _writer = new StreamWriter(ssl, Utf8) { AutoFlush = true, NewLine = "\n" };
    }

    /// <summary>
    /// The server uses a self-signed certificate, so there is no CA to check.
    /// Instead we remember the certificate fingerprint the first time we see a host
    /// (like SSH known_hosts) and reject the connection if it changes later.
    /// </summary>
    private static bool TrustServer(string host, X509Certificate? cert)
    {
        if (cert == null) return false;
        using var c2 = new X509Certificate2(cert);
        string thumb = c2.GetCertHashString(HashAlgorithmName.SHA256);

        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleChat");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "known_servers.txt");
        string key = host.ToLowerInvariant();

        if (File.Exists(file))
        {
            foreach (string line in File.ReadAllLines(file))
            {
                string[] p = line.Split('=', 2);
                if (p.Length == 2 && p[0] == key) return p[1] == thumb; // known host: fingerprint must match
            }
        }
        File.AppendAllText(file, $"{key}={thumb}{Environment.NewLine}"); // first contact: trust and remember
        return true;
    }

    public async Task ReceiveLoopAsync(CancellationToken ct)
    {
        if (_reader == null) throw new InvalidOperationException("Not connected.");
        while (true)
        {
            string? line = await _reader.ReadLineAsync(ct);
            if (line == null) break; // server closed
            LineReceived?.Invoke(line);
        }
    }

    public async Task SendAsync(string line)
    {
        if (_writer == null) throw new InvalidOperationException("Not connected.");
        await _sendLock.WaitAsync();
        try { await _writer.WriteLineAsync(line); }
        finally { _sendLock.Release(); }
    }

    public void Dispose()
    {
        try { _tcp?.Close(); } catch { }
        _sendLock.Dispose();
    }
}
