using System.Net;
using System.Text;
using System.Text.Json;

namespace SimpleChatServer;

/// <summary>
/// Chapter 6: a small REST Web API (HTTP + JSON) next to the TCP chat.
///   GET /api/stats   -> {"online":2,"users":10,"messages":57}
///   GET /api/online  -> ["an","binh"]
/// Authentication: every request needs the header  X-Api-Key: &lt;key&gt;.
/// Status codes used: 200 OK, 401 Unauthorized, 404 Not Found, 405 Method Not Allowed.
/// </summary>
internal sealed class HttpApi
{
    private readonly int _port;
    private readonly ChatHub _hub;
    private readonly string _apiKey;
    private readonly Action<string> _log;
    private readonly HttpListener _listener = new();

    public HttpApi(int port, ChatHub hub, string apiKey, Action<string> log)
    {
        _port = port;
        _hub = hub;
        _apiKey = apiKey;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            _listener.Prefixes.Add($"http://+:{_port}/api/"); // LAN access needs admin rights on Windows
            _listener.Start();
            _log($"HTTP API listening on port {_port} (all interfaces)");
        }
        catch (HttpListenerException)
        {
            _listener.Prefixes.Clear();
            _listener.Prefixes.Add($"http://localhost:{_port}/api/");
            _listener.Start();
            _log($"HTTP API listening on http://localhost:{_port}/api/ (run as administrator to allow other PCs)");
        }

        using CancellationTokenRegistration reg = ct.Register(() => _listener.Stop());
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch (Exception) when (ct.IsCancellationRequested || !_listener.IsListening) { break; }
            _ = HandleAsync(ctx);
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            if (ctx.Request.Headers["X-Api-Key"] != _apiKey)
            {
                await WriteAsync(ctx, 401, new { error = "Invalid or missing API key." });
                return;
            }
            if (ctx.Request.HttpMethod != "GET")
            {
                await WriteAsync(ctx, 405, new { error = "Only GET is supported." });
                return;
            }

            switch (ctx.Request.Url!.AbsolutePath.TrimEnd('/'))
            {
                case "/api/stats":
                    await WriteAsync(ctx, 200, _hub.GetStats());
                    break;
                case "/api/online":
                    await WriteAsync(ctx, 200, _hub.OnlineUsernames());
                    break;
                default:
                    await WriteAsync(ctx, 404, new { error = "Unknown endpoint." });
                    break;
            }
        }
        catch (Exception ex) { _log("HTTP error: " + ex.Message); }
        finally { ctx.Response.Close(); }
    }

    private static async Task WriteAsync(HttpListenerContext ctx, int status, object body)
    {
        byte[] data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body));
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = data.Length;
        await ctx.Response.OutputStream.WriteAsync(data);
    }
}
