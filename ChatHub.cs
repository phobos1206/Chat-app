using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace ChatServer;

/// <summary>
/// Multi-client chat server (syllabus Ch.2 + Ch.5).
/// Protocol (UTF-8, one message per line, '|' separates fields):
///   client -> server : JOIN|name   MSG|text   FILE|filename|base64   QUIT
///   server -> client : SYS|text    MSG|name|text   FILE|name|filename|base64
///                      HIST|old line   USERS|a,b,c   ERR|text
/// Files/images are sent as Base64 text so the line-based protocol stays simple.
/// </summary>
public sealed class ChatHub
{
    private const int MaxNameLength = 20;
    private const int MaxMessageLength = 1000;
    private const int MaxFileBase64Length = 4_200_000; // ~3 MB file
    private const int HistoryOnJoin = 50;              // old messages sent to a new user

    private readonly TcpListener _listener;
    private readonly ConcurrentDictionary<string, ClientSession> _clients =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly List<string> _history = new();
    private readonly object _historyLock = new();
    private readonly string _historyPath = Path.Combine(AppContext.BaseDirectory, "history.log");

    public event Action<string>? Log;

    public ChatHub(int port)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        LoadHistory();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _listener.Start();
        Log?.Invoke($"Server listening on port {((IPEndPoint)_listener.LocalEndpoint).Port}");
        Log?.Invoke($"Chat history file: {_historyPath}");
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient tcp = await _listener.AcceptTcpClientAsync(ct);
                _ = HandleClientAsync(tcp, ct); // one task per client
            }
        }
        catch (OperationCanceledException) { /* normal shutdown */ }
        finally
        {
            _listener.Stop();
            foreach (var c in _clients.Values) c.Dispose();
        }
    }

    private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
    {
        var session = new ClientSession(tcp);
        Log?.Invoke($"Connection from {session.Endpoint}");
        bool joined = false;

        try
        {
            // 1) The first line must be JOIN|name
            string? first = await session.Reader.ReadLineAsync(ct);
            string? name = ParseJoin(first);
            if (name == null)
            {
                await session.SendAsync($"ERR|Invalid name (1-{MaxNameLength} chars, no '|' or ',').");
                return;
            }
            if (!_clients.TryAdd(name, session))
            {
                await session.SendAsync("ERR|That name is already in use.");
                return;
            }

            session.Name = name;
            joined = true;
            Log?.Invoke($"{name} joined ({session.Endpoint})");
            await session.SendAsync($"SYS|Welcome, {name}!");

            // Replay the last messages so the new user sees the conversation so far.
            foreach (string old in GetRecentHistory())
                await session.SendAsync("HIST|" + old);

            await BroadcastAsync($"SYS|{name} joined the chat");
            await BroadcastUsersAsync();

            // 2) Main loop
            while (!ct.IsCancellationRequested)
            {
                string? line = await session.Reader.ReadLineAsync(ct);
                if (line == null || line == "QUIT") break;

                if (line.StartsWith("MSG|", StringComparison.Ordinal))
                {
                    string text = line[4..].Trim();
                    if (text.Length == 0) continue;
                    if (text.Length > MaxMessageLength) text = text[..MaxMessageLength];
                    AddHistory($"[{DateTime.Now:yyyy-MM-dd HH:mm}] {name}: {text}");
                    await BroadcastAsync($"MSG|{name}|{text}");
                }
                else if (line.StartsWith("FILE|", StringComparison.Ordinal))
                {
                    await HandleFileAsync(session, name, line[5..]);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            if (joined)
            {
                _clients.TryRemove(new KeyValuePair<string, ClientSession>(session.Name, session));
                Log?.Invoke($"{session.Name} left");
                await BroadcastAsync($"SYS|{session.Name} left the chat");
                await BroadcastUsersAsync();
            }
            session.Dispose();
        }
    }

    // ---------- file / image transfer ----------

    private async Task HandleFileAsync(ClientSession session, string sender, string rest)
    {
        int k = rest.IndexOf('|');
        if (k <= 0) { await session.SendAsync("ERR|Bad file message."); return; }

        string fileName = SanitizeFileName(rest[..k]);
        string base64 = rest[(k + 1)..];

        if (base64.Length == 0)
        {
            await session.SendAsync("ERR|Empty file.");
            return;
        }
        if (base64.Length > MaxFileBase64Length)
        {
            await session.SendAsync("ERR|File too large (max 3 MB).");
            return;
        }

        long approxBytes = base64.Length * 3L / 4;
        Log?.Invoke($"{sender} sent file {fileName} (~{approxBytes / 1024} KB)");
        AddHistory($"[{DateTime.Now:yyyy-MM-dd HH:mm}] {sender} sent a file: {fileName} (~{approxBytes / 1024} KB)");
        await BroadcastAsync($"FILE|{sender}|{fileName}|{base64}");
    }

    private static string SanitizeFileName(string raw)
    {
        string name = Path.GetFileName(raw.Trim()).Replace('|', '_');
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (name.Length == 0) name = "file";
        return name.Length > 100 ? name[^100..] : name;
    }

    // ---------- chat history ----------

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyPath)) return;
            lock (_historyLock)
                _history.AddRange(File.ReadLines(_historyPath).TakeLast(200));
        }
        catch { /* no history yet, or file unreadable */ }
    }

    private void AddHistory(string line)
    {
        lock (_historyLock)
        {
            _history.Add(line);
            if (_history.Count > 200) _history.RemoveAt(0);
            try { File.AppendAllText(_historyPath, line + Environment.NewLine); }
            catch (IOException) { /* ignore, chat keeps working */ }
        }
    }

    private List<string> GetRecentHistory()
    {
        lock (_historyLock) return _history.TakeLast(HistoryOnJoin).ToList();
    }

    // ---------- helpers ----------

    private static string? ParseJoin(string? line)
    {
        if (line == null || !line.StartsWith("JOIN|", StringComparison.Ordinal)) return null;
        string name = line[5..].Trim();
        if (name.Length is 0 or > MaxNameLength) return null;
        if (name.Contains('|') || name.Contains(',')) return null;
        return name;
    }

    private Task BroadcastUsersAsync() =>
        BroadcastAsync("USERS|" + string.Join(",", _clients.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));

    private async Task BroadcastAsync(string line)
    {
        var sends = _clients.Values.Select(async c =>
        {
            try { await c.SendAsync(line); }
            catch { /* that client is gone; its own loop will clean it up */ }
        });
        await Task.WhenAll(sends);
    }
}
