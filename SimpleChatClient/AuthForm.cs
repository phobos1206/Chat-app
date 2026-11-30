using System.Text.RegularExpressions;

namespace SimpleChatClient;

/// <summary>Screen 1 (Login) and Screen 2 (Register) in one window.</summary>
public sealed class AuthForm : Form
{
    private static readonly Regex UsernameRx = new("^[A-Za-z0-9_]{3,20}$");
    private static readonly Regex EmailRx = new(@"^[^@\s|]+@[^@\s|]+\.[^@\s|]+$");

    private readonly ChatService _svc;
    private readonly Panel _loginPanel = new() { Left = 60, Top = 120, Width = 300, Height = 230 };
    private readonly Panel _registerPanel = new() { Left = 60, Top = 120, Width = 300, Height = 350, Visible = false };
    private readonly TextBox _lgUser, _lgPass, _rgUser, _rgEmail, _rgPass, _rgConfirm;
    private readonly Button _btnLogin = Theme.MakeButton("Login");
    private readonly Button _btnRegister = Theme.MakeButton("Create account");
    private readonly TextBox _server = new() { Text = "127.0.0.1:5000", Left = 120, Top = 528, Width = 150 };
    private readonly Button _btnFind = Theme.MakeButton("Find");
    private readonly Label _msg = new() { Left = 60, Top = 478, Width = 300, Height = 40, TextAlign = ContentAlignment.MiddleCenter };

    public AuthForm(ChatService svc)
    {
        _svc = svc;
        Text = "SimpleChat";
        ClientSize = new Size(420, 570);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        BackColor = Theme.Bg;

        Controls.Add(new Label
        {
            Text = "SimpleChat", Left = 0, Top = 24, Width = 420, Height = 56,
            Font = new Font("Segoe UI", 26f, FontStyle.Bold), ForeColor = Theme.Primary,
            TextAlign = ContentAlignment.MiddleCenter
        });
        Controls.Add(new Label
        {
            Text = "Simple online messaging", Left = 0, Top = 80, Width = 420, Height = 24,
            ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter
        });

        // --- login panel ---
        _lgUser = AddField(_loginPanel, "Username", 0, false);
        _lgPass = AddField(_loginPanel, "Password", 64, true);
        _btnLogin.SetBounds(0, 140, 300, 38);
        _loginPanel.Controls.Add(_btnLogin);
        _loginPanel.Controls.Add(MakeLink("Don't have an account? Register", 192, () => ShowPanel(true)));

        // --- register panel ---
        _rgUser = AddField(_registerPanel, "Username", 0, false);
        _rgEmail = AddField(_registerPanel, "Email", 64, false);
        _rgPass = AddField(_registerPanel, "Password (6+ chars, letter + digit)", 128, true);
        _rgConfirm = AddField(_registerPanel, "Confirm password", 192, true);
        _btnRegister.SetBounds(0, 262, 300, 38);
        _registerPanel.Controls.Add(_btnRegister);
        _registerPanel.Controls.Add(MakeLink("Already have an account? Login", 314, () => ShowPanel(false)));

        Controls.Add(_loginPanel);
        Controls.Add(_registerPanel);
        Controls.Add(_msg);
        Controls.Add(new Label { Text = "Server:", Left = 60, Top = 531, AutoSize = true, ForeColor = Theme.Muted });
        Controls.Add(_server);
        _btnFind.SetBounds(276, 525, 84, 28);
        Controls.Add(_btnFind);
        _btnFind.Click += OnFindServer;

        _btnLogin.Click += OnLogin;
        _btnRegister.Click += OnRegister;
        ShowPanel(false);
    }

    private static TextBox AddField(Panel parent, string label, int y, bool password)
    {
        parent.Controls.Add(new Label { Text = label, Left = 0, Top = y, AutoSize = true, ForeColor = Theme.Muted });
        var tb = new TextBox
        {
            Left = 0, Top = y + 22, Width = 300, UseSystemPasswordChar = password,
            Font = new Font("Segoe UI", 10.5f)
        };
        parent.Controls.Add(tb);
        return tb;
    }

    private static LinkLabel MakeLink(string text, int y, Action onClick)
    {
        var link = new LinkLabel { Text = text, Left = 0, Top = y, AutoSize = true, LinkColor = Theme.Primary };
        link.LinkClicked += (_, _) => onClick();
        return link;
    }

    private void ShowPanel(bool register)
    {
        _registerPanel.Visible = register;
        _loginPanel.Visible = !register;
        AcceptButton = register ? _btnRegister : _btnLogin;
        _msg.Text = "";
    }

    private void ShowError(string text) { _msg.ForeColor = Theme.Error; _msg.Text = text; }
    private void ShowInfo(string text) { _msg.ForeColor = Theme.Online; _msg.Text = text; }

    private void SetBusy(bool busy)
    {
        _btnLogin.Enabled = _btnRegister.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private async Task<bool> EnsureConnectedAsync()
    {
        string text = _server.Text.Trim();
        int idx = text.LastIndexOf(':');
        string host = idx > 0 ? text[..idx] : text;
        if (idx <= 0 || !int.TryParse(text[(idx + 1)..], out int port)) port = 5000;

        try
        {
            await _svc.ConnectAsync(host, port);
            return true;
        }
        catch (OperationCanceledException) { ShowError("Connection timed out."); }
        catch (Exception ex) { ShowError("Cannot connect to server: " + ex.Message); }
        return false;
    }

    /// <summary>Chapter 5: finds the server on the LAN with a UDP broadcast (no need to type the IP).</summary>
    private async void OnFindServer(object? sender, EventArgs e)
    {
        string text = _server.Text.Trim();
        int idx = text.LastIndexOf(':');
        int tcpPort = idx > 0 && int.TryParse(text[(idx + 1)..], out int p) ? p : 5000;

        SetBusy(true);
        ShowInfo("Searching the local network...");
        try
        {
            var found = await UdpTools.DiscoverAsync(tcpPort + 1);
            if (found == null) ShowError("No server answered. Is it running on this network?");
            else
            {
                _server.Text = $"{found.Value.Host}:{found.Value.TcpPort}";
                ShowInfo($"Server found at {_server.Text}");
            }
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { SetBusy(false); }
    }

    private async void OnLogin(object? sender, EventArgs e)
    {
        string user = _lgUser.Text.Trim();
        if (user.Length == 0 || _lgPass.Text.Length == 0) { ShowError("Please enter username and password."); return; }

        SetBusy(true);
        try
        {
            if (!await EnsureConnectedAsync()) return;
            string? error = await _svc.LoginAsync(user, _lgPass.Text);
            if (error == null) DialogResult = DialogResult.OK;
            else ShowError(error);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { SetBusy(false); }
    }

    private async void OnRegister(object? sender, EventArgs e)
    {
        string user = _rgUser.Text.Trim(), email = _rgEmail.Text.Trim(), pass = _rgPass.Text;

        if (!UsernameRx.IsMatch(user)) { ShowError("Username: 3-20 characters, letters, digits or _ only."); return; }
        if (!EmailRx.IsMatch(email)) { ShowError("Invalid email format."); return; }
        if (pass.Length < 6 || !pass.Any(char.IsLetter) || !pass.Any(char.IsDigit))
        { ShowError("Password needs 6+ characters with a letter and a digit."); return; }
        if (pass != _rgConfirm.Text) { ShowError("Confirm password does not match."); return; }

        SetBusy(true);
        try
        {
            if (!await EnsureConnectedAsync()) return;
            string? error = await _svc.RegisterAsync(user, email, pass);
            if (error != null) { ShowError(error); return; }

            _lgUser.Text = user;
            _lgPass.Clear();
            _rgPass.Clear();
            _rgConfirm.Clear();
            ShowPanel(false);
            ShowInfo("Account created. Please log in.");
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { SetBusy(false); }
    }
}
