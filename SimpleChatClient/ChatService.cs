namespace SimpleChatClient;

/// <summary>
/// Shared by all forms: owns the connection, raises LineReceived for every
/// server line, and knows who is logged in. Everything runs on the UI thread
/// because the receive loop is started from a UI event (async/await context).
/// </summary>
public sealed class ChatService : IDisposable
{
    private ChatConnection? _conn;
    private CancellationTokenSource? _cts;

    public event Action<string>? LineReceived;
    public event Action? Disconnected;

    public string Host { get; private set; } = "";
    public int Port { get; private set; }

    public int UserId { get; private set; }
    public string Username { get; private set; } = "";
    public string Email { get; private set; } = "";

    public async Task ConnectAsync(string host, int port)
    {
        if (_conn != null) return;
        var conn = new ChatConnection();
        conn.LineReceived += line => LineReceived?.Invoke(line);
        await conn.ConnectAsync(host, port);

        _conn = conn;
        Host = host;
        Port = port;
        _cts = new CancellationTokenSource();
        _ = ReceiveAsync(conn, _cts.Token);
    }

    private async Task ReceiveAsync(ChatConnection conn, CancellationToken ct)
    {
        try { await conn.ReceiveLoopAsync(ct); }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            if (_conn == conn)
            {
                _conn = null;
                Disconnected?.Invoke();
            }
        }
    }

    public Task SendAsync(string line)
    {
        ChatConnection conn = _conn ?? throw new InvalidOperationException("Not connected to the server.");
        return conn.SendAsync(line);
    }

    /// <summary>Sends a request and waits for "OK|kind..." or "ERR|kind|...".</summary>
    private async Task<string> RequestAsync(string line, string kind)
    {
        var tcs = new TaskCompletionSource<string>();
        void Handler(string l)
        {
            if (l.StartsWith("OK|" + kind, StringComparison.Ordinal) || l.StartsWith("ERR|" + kind, StringComparison.Ordinal))
                tcs.TrySetResult(l);
        }

        LineReceived += Handler;
        try
        {
            await SendAsync(line);
            Task done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(8)));
            if (done != tcs.Task) throw new TimeoutException("The server did not respond.");
            return tcs.Task.Result;
        }
        finally { LineReceived -= Handler; }
    }

    /// <summary>Returns an error message, or null on success.</summary>
    public async Task<string?> LoginAsync(string username, string password)
    {
        string reply = await RequestAsync($"LOGIN|{username}|{password}", "LOGIN");
        string[] f = reply.Split('|', 5);
        if (f[0] == "OK" && f.Length == 5 && int.TryParse(f[2], out int id))
        {
            UserId = id;
            Username = f[3];
            Email = f[4];
            return null;
        }
        return f.Length >= 3 ? f[2] : "Login failed.";
    }

    public async Task<string?> RegisterAsync(string username, string email, string password)
    {
        string reply = await RequestAsync($"REGISTER|{username}|{email}|{password}", "REGISTER");
        if (reply.StartsWith("OK|", StringComparison.Ordinal)) return null;
        string[] f = reply.Split('|', 3);
        return f.Length == 3 ? f[2] : "Registration failed.";
    }

    public void Dispose()
    {
        ChatConnection? conn = _conn;
        _conn = null; // so the receive loop does not raise Disconnected
        _cts?.Cancel();
        conn?.Dispose();
        _cts?.Dispose();
    }
}
