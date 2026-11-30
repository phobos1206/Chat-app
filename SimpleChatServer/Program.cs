using SimpleChatServer;

// Ports: TCP chat = N, UDP ping/discovery = N+1, UDP multicast = N+2, HTTP API = N+3
int port = args.Length > 0 && int.TryParse(args[0], out int p) ? p : 5000;
string dbPath = Path.Combine(AppContext.BaseDirectory, "simplechat.db");
string pfxPath = Path.Combine(AppContext.BaseDirectory, "server.pfx");
string apiKey = Environment.GetEnvironmentVariable("SIMPLECHAT_API_KEY") ?? "simplechat-demo";

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

void Log(string msg) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");

var db = new Database(dbPath);
var cert = CertHelper.LoadOrCreate(pfxPath);
var email = EmailService.FromEnvironment(Log);
var hub = new ChatHub(port, db, cert, email);
hub.Log += Log;

var udp = new UdpEndpoint(port + 1, port, Log);
using var announcer = new MulticastAnnouncer(port + 2);
var api = new HttpApi(port + 3, hub, apiKey, Log);

Console.WriteLine($"Database: {dbPath}");
Console.WriteLine($"TLS certificate: {pfxPath} (SHA-256 {cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256)})");
Console.WriteLine(email == null ? "Email: off (set SIMPLECHAT_SMTP_HOST/USER/PASS to enable)" : "Email: on");
Console.WriteLine("Type  /announce <text>  to multicast a notice to every client. Press Ctrl+C to stop.");

// Console commands run in their own task so the server keeps serving.
_ = Task.Run(async () =>
{
    while (!cts.IsCancellationRequested)
    {
        string? line = await Console.In.ReadLineAsync();
        if (line == null) break;
        if (line.StartsWith("/announce ", StringComparison.OrdinalIgnoreCase) && line.Length > 10)
        {
            await announcer.AnnounceAsync(line[10..].Trim());
            Log("Multicast notice sent.");
        }
    }
});

await Task.WhenAll(
    hub.RunAsync(cts.Token),
    udp.RunAsync(cts.Token),
    api.RunAsync(cts.Token));
Console.WriteLine("Server stopped.");
