using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace SimpleChatServer;

/// <summary>
/// SimpleChat server. One TCP connection per client, one Task per connection.
/// Text protocol, one message per line, '|' separates fields (UTF-8).
///
/// Client -> server                     Server -> client
///   REGISTER|user|email|password         OK|REGISTER            ERR|REGISTER|msg
///   LOGIN|user|password                  OK|LOGIN|id|user|email ERR|LOGIN|msg
///   LOGOUT
///   CONVS                                CONV|convId|user|online|unread|lastTime|lastMessage
///   SEARCH|text                          RESULTS|a:1,b:0
///   OPEN|user                            OPENED|convId|user
///   HISTORY|convId                       CLEAR|convId  then  HMSG|convId|msgId|sender|time|text
///   SEND|convId|text                     MSG|convId|msgId|sender|time|text
///   READ|convId
///   DELETE|msgId                         DELETED|convId|msgId
///                                        STATUS|user|0/1      ERR|CMD|msg
/// </summary>
public sealed class ChatHub
{
    private const int MaxMessageLength = 1000;
    private static readonly Regex UsernameRx = new("^[A-Za-z0-9_]{3,20}$");
    private static readonly Regex EmailRx = new(@"^[^@\s|]+@[^@\s|]+\.[^@\s|]+$");

    private readonly TcpListener _listener;
    private readonly Database _db;
    private readonly X509Certificate2 _cert;
    private readonly EmailService? _email;
    // userId -> session of every user who is currently logged in
    private readonly ConcurrentDictionary<int, ClientSession> _online = new();

    public event Action<string>? Log;

    public ChatHub(int port, Database db, X509Certificate2 cert, EmailService? email = null)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _db = db;
        _cert = cert;
        _email = email;
    }

    /// <summary>Numbers for the HTTP API (GET /api/stats).</summary>
    public object GetStats() => new { online = _online.Count, users = _db.CountUsers(), messages = _db.CountMessages() };

    public string[] OnlineUsernames() => _online.Values.Select(s => s.Username).ToArray();

    public async Task RunAsync(CancellationToken ct)
    {
        _listener.Start();
        Log?.Invoke($"Server listening on port {((IPEndPoint)_listener.LocalEndpoint).Port}");
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient tcp = await _listener.AcceptTcpClientAsync(ct);
                _ = HandleClientAsync(tcp, ct); // one Task per client
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _listener.Stop();
            foreach (ClientSession s in _online.Values) s.Dispose();
        }
    }

    private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
    {
        var session = new ClientSession(tcp);
        Log?.Invoke($"Connection from {session.Endpoint}");
        try
        {
            await session.StartAsync(_cert, ct); // TLS handshake first
            while (!ct.IsCancellationRequested)
            {
                string? line = await session.Reader.ReadLineAsync(ct);
                if (line == null) break; // client closed
                await ProcessAsync(session, line);
            }
        }
        catch (OperationCanceledException) { }
        catch (AuthenticationException ex) { Log?.Invoke($"TLS handshake failed for {session.Endpoint}: {ex.Message}"); }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            await LogoutAsync(session);
            session.Dispose();
        }
    }

    // ---------------- command dispatch ----------------

    private async Task ProcessAsync(ClientSession s, string line)
    {
        int i = line.IndexOf('|');
        string cmd = i < 0 ? line : line[..i];
        string rest = i < 0 ? "" : line[(i + 1)..];

        if (!s.LoggedIn)
        {
            switch (cmd)
            {
                case "REGISTER": await RegisterAsync(s, rest); break;
                case "LOGIN": await LoginAsync(s, rest); break;
                default: await s.SendAsync("ERR|AUTH|Please log in first."); break;
            }
            return;
        }

        switch (cmd)
        {
            case "LOGOUT": await LogoutAsync(s); break;
            case "CONVS": await SendAllConvsAsync(s); break;
            case "SEARCH": await SearchAsync(s, rest); break;
            case "OPEN": await OpenAsync(s, rest); break;
            case "HISTORY": await HistoryAsync(s, rest); break;
            case "SEND": await SendMessageAsync(s, rest); break;
            case "READ": await ReadAsync(s, rest); break;
            case "DELETE": await DeleteAsync(s, rest); break;
            default: await s.SendAsync("ERR|CMD|Unknown command."); break;
        }
    }

    // ---------------- account ----------------

    private async Task RegisterAsync(ClientSession s, string rest)
    {
        string[] f = rest.Split('|', 3);
        if (f.Length != 3) { await s.SendAsync("ERR|REGISTER|Bad request."); return; }

        string username = f[0].Trim(), email = f[1].Trim(), password = f[2];
        string? error =
            !UsernameRx.IsMatch(username) ? "Username must be 3-20 characters: letters, digits or underscore." :
            !EmailRx.IsMatch(email) ? "Invalid email format." :
            !PasswordOk(password) ? "Password needs at least 6 characters, with a letter and a digit." :
            _db.Register(username, email, password);

        if (error != null)
        {
            await s.SendAsync("ERR|REGISTER|" + error);
            return;
        }
        Log?.Invoke($"Registered new user {username}");
        _ = _email?.SendWelcomeAsync(username, email); // fire and forget: registration does not wait for SMTP
        await s.SendAsync("OK|REGISTER");
    }

    private static bool PasswordOk(string p) =>
        p.Length >= 6 && p.Any(char.IsLetter) && p.Any(char.IsDigit);

    private async Task LoginAsync(ClientSession s, string rest)
    {
        string[] f = rest.Split('|', 2);
        if (f.Length != 2) { await s.SendAsync("ERR|LOGIN|Bad request."); return; }

        UserInfo? user = _db.Login(f[0].Trim(), f[1]);
        if (user == null) { await s.SendAsync("ERR|LOGIN|Wrong username or password."); return; }

        if (!_online.TryAdd(user.Id, s))
        {
            await s.SendAsync("ERR|LOGIN|This account is already logged in elsewhere.");
            return;
        }
        s.UserId = user.Id;
        s.Username = user.Username;
        _db.SetStatus(user.Id, true);
        Log?.Invoke($"{user.Username} logged in ({s.Endpoint})");

        await s.SendAsync($"OK|LOGIN|{user.Id}|{user.Username}|{user.Email}");
        await BroadcastExceptAsync(s, $"STATUS|{user.Username}|1");
    }

    private async Task LogoutAsync(ClientSession s)
    {
        if (!s.LoggedIn) return; // safe to call twice
        int id = s.UserId;
        string name = s.Username;
        s.UserId = 0;
        s.Username = "";

        _online.TryRemove(new KeyValuePair<int, ClientSession>(id, s));
        _db.SetStatus(id, false);
        Log?.Invoke($"{name} logged out");
        await BroadcastExceptAsync(s, $"STATUS|{name}|0");
    }

    // ---------------- search / conversations ----------------

    private async Task SearchAsync(ClientSession s, string rest)
    {
        string q = new string(rest.Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
        List<UserInfo> users = _db.SearchUsers(q, s.UserId);
        string items = string.Join(",", users.Select(u => $"{u.Username}:{(_online.ContainsKey(u.Id) ? 1 : 0)}"));
        await s.SendAsync("RESULTS|" + items);
    }

    private async Task OpenAsync(ClientSession s, string rest)
    {
        UserInfo? other = _db.FindUser(rest.Trim());
        if (other == null || other.Id == s.UserId)
        {
            await s.SendAsync("ERR|OPEN|User not found.");
            return;
        }
        int convId = _db.GetOrCreateConversation(s.UserId, other.Id);
        await SendConvAsync(s, convId);
        await s.SendAsync($"OPENED|{convId}|{other.Username}");
    }

    private async Task SendAllConvsAsync(ClientSession s)
    {
        foreach (ConvInfo c in _db.GetConversations(s.UserId))
            await s.SendAsync(ConvLine(c));
    }

    private async Task SendConvAsync(ClientSession s, int convId)
    {
        ConvInfo? c = _db.GetConversations(s.UserId, convId).FirstOrDefault();
        if (c != null) await SafeSendAsync(s, ConvLine(c));
    }

    private string ConvLine(ConvInfo c) =>
        $"CONV|{c.Id}|{c.OtherUsername}|{(_online.ContainsKey(c.OtherUserId) ? 1 : 0)}|{c.Unread}|{c.LastTime}|{c.LastMessage}";

    // ---------------- messages ----------------

    private async Task HistoryAsync(ClientSession s, string rest)
    {
        if (!int.TryParse(rest, out int convId) || !_db.IsMember(convId, s.UserId))
        {
            await s.SendAsync("ERR|HISTORY|Conversation not found.");
            return;
        }
        _db.MarkRead(convId, s.UserId);
        await s.SendAsync($"CLEAR|{convId}");
        foreach (MessageInfo m in _db.GetMessages(convId))
            await s.SendAsync($"HMSG|{convId}|{m.Id}|{m.Sender}|{m.SentAt}|{m.Content}");
        await SendConvAsync(s, convId);
    }

    private async Task SendMessageAsync(ClientSession s, string rest)
    {
        string[] f = rest.Split('|', 2);
        if (f.Length != 2 || !int.TryParse(f[0], out int convId) || !_db.IsMember(convId, s.UserId))
        {
            await s.SendAsync("ERR|SEND|Conversation not found.");
            return;
        }

        string text = f[1].Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0) return; // empty messages are ignored
        if (text.Length > MaxMessageLength) text = text[..MaxMessageLength];

        MessageInfo m = _db.AddMessage(convId, s.UserId, s.Username, text);
        string line = $"MSG|{convId}|{m.Id}|{m.Sender}|{m.SentAt}|{m.Content}";

        foreach (int memberId in _db.GetMemberIds(convId))
        {
            if (!_online.TryGetValue(memberId, out ClientSession? target)) continue; // offline: sees it later
            await SafeSendAsync(target, line);
            await SendConvAsync(target, convId); // refreshes last message + unread badge
        }
    }

    private async Task ReadAsync(ClientSession s, string rest)
    {
        if (!int.TryParse(rest, out int convId) || !_db.IsMember(convId, s.UserId)) return;
        _db.MarkRead(convId, s.UserId);
        await SendConvAsync(s, convId);
    }

    private async Task DeleteAsync(ClientSession s, string rest)
    {
        if (!int.TryParse(rest, out int msgId)) return;
        int? convId = _db.DeleteMessage(msgId, s.UserId); // only the sender can delete
        if (convId == null)
        {
            await s.SendAsync("ERR|DELETE|You can only delete your own messages.");
            return;
        }
        foreach (int memberId in _db.GetMemberIds(convId.Value))
        {
            if (!_online.TryGetValue(memberId, out ClientSession? target)) continue;
            await SafeSendAsync(target, $"DELETED|{convId}|{msgId}");
            await SendConvAsync(target, convId.Value);
        }
    }

    // ---------------- sending helpers ----------------

    private static async Task SafeSendAsync(ClientSession s, string line)
    {
        try { await s.SendAsync(line); }
        catch { /* that client is gone; its own Task cleans up */ }
    }

    private async Task BroadcastExceptAsync(ClientSession except, string line)
    {
        IEnumerable<Task> sends = _online.Values
            .Where(c => c != except)
            .Select(c => SafeSendAsync(c, line));
        await Task.WhenAll(sends);
    }
}
