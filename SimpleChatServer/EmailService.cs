using System.Net;
using System.Net.Mail;

namespace SimpleChatServer;

/// <summary>
/// Chapter 6: email with SMTP. A welcome mail is sent after registration.
/// It is switched on only when these environment variables exist (otherwise it does nothing):
///   SIMPLECHAT_SMTP_HOST, SIMPLECHAT_SMTP_PORT (default 587), SIMPLECHAT_SMTP_USER, SIMPLECHAT_SMTP_PASS
/// Credentials come from the environment, never from the source code (secure credential handling).
/// </summary>
internal sealed class EmailService
{
    private readonly string _host, _user, _pass;
    private readonly int _port;
    private readonly Action<string> _log;

    private EmailService(string host, int port, string user, string pass, Action<string> log)
    {
        _host = host; _port = port; _user = user; _pass = pass; _log = log;
    }

    public static EmailService? FromEnvironment(Action<string> log)
    {
        string? host = Environment.GetEnvironmentVariable("SIMPLECHAT_SMTP_HOST");
        string? user = Environment.GetEnvironmentVariable("SIMPLECHAT_SMTP_USER");
        string? pass = Environment.GetEnvironmentVariable("SIMPLECHAT_SMTP_PASS");
        if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)) return null;
        int port = int.TryParse(Environment.GetEnvironmentVariable("SIMPLECHAT_SMTP_PORT"), out int p) ? p : 587;
        return new EmailService(host, port, user, pass, log);
    }

    public async Task SendWelcomeAsync(string username, string toAddress)
    {
        try
        {
            using var client = new SmtpClient(_host, _port)
            {
                EnableSsl = true, // STARTTLS: credentials are never sent in clear text
                Credentials = new NetworkCredential(_user, _pass),
                Timeout = 10_000
            };
            using var mail = new MailMessage(_user, toAddress)
            {
                Subject = "Welcome to SimpleChat",
                Body = $"Hi {username},\n\nYour SimpleChat account has been created. Have fun chatting!"
            };
            await client.SendMailAsync(mail);
            _log($"Welcome email sent to {username}");
        }
        catch (Exception ex) { _log("Email failed: " + ex.Message); } // never break registration because of email
    }
}
