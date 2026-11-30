namespace SimpleChatClient;

/// <summary>
/// Screen 3: Main Chat = Header + Sidebar (conversations) + Chat Window.
/// All server lines arrive through HandleLine on the UI thread (async/await),
/// so controls can be updated directly.
/// </summary>
public sealed class MainForm : Form
{
    private readonly ChatService _svc;
    private readonly Dictionary<int, ConvItem> _convs = new();
    private int _currentConv;          // 0 = none selected
    private bool _suppressSelect;

    // header
    private readonly TextBox _search = new() { PlaceholderText = "Search users...", Font = new Font("Segoe UI", 10.5f), BorderStyle = BorderStyle.FixedSingle };
    private readonly Label _lblUser = new() { AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Margin = new Padding(0, 8, 12, 0) };
    private readonly Button _btnLogout = Theme.MakeButton("Logout");
    private readonly Button _btnPing = Theme.MakeButton("Ping");
    private readonly Button _btnStats = Theme.MakeButton("Server info");
    private readonly MulticastListener _multicast = new();
    private readonly Label _notice = new()
    {
        Dock = DockStyle.Top, Height = 32, Visible = false, TextAlign = ContentAlignment.MiddleCenter,
        BackColor = Color.FromArgb(255, 243, 205), ForeColor = Color.FromArgb(102, 77, 3),
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
    };

    // sidebar
    private readonly Button _btnNewChat = Theme.MakeButton("+  New Chat");
    private readonly ConvListBox _convList = new();

    // chat window
    private readonly Panel _chatPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted,
        Font = new Font("Segoe UI", 11f), Text = "Select a conversation, or click \"New Chat\" to start one."
    };
    private readonly Panel _chatAvatar = new() { Width = 42, Height = 42, Left = 14, Top = 10 };
    private readonly Label _chatTitle = new() { AutoSize = true, Left = 66, Top = 9, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), ForeColor = Theme.Text };
    private readonly Label _chatStatus = new() { AutoSize = true, Left = 66, Top = 34, Font = new Font("Segoe UI", 9f) };
    private readonly Button _btnInfo = new() { Text = "Info", Width = 60, Height = 30, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    private readonly MessageView _messages = new() { Dock = DockStyle.Fill };
    private readonly TextBox _input = new() { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f), PlaceholderText = "Type a message..." };
    private readonly Button _btnSend = Theme.MakeButton("Send");

    /// <summary>True when the user clicked Logout (go back to the login screen).</summary>
    public bool LoggedOut { get; private set; }

    public MainForm(ChatService svc)
    {
        _svc = svc;
        Text = $"SimpleChat - {_svc.Username}";
        ClientSize = new Size(1020, 650);
        MinimumSize = new Size(780, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;

        // ===== Header =====
        var header = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Primary };
        var logo = new Label
        {
            Text = "SimpleChat", Dock = DockStyle.Left, Width = 190, ForeColor = Color.White,
            Font = new Font("Segoe UI", 15f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(16, 0, 0, 0)
        };
        var searchHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 12), BackColor = Theme.Primary };
        _search.Dock = DockStyle.Fill;
        searchHost.Controls.Add(_search);

        var myAvatar = new Panel { Width = 34, Height = 34, Margin = new Padding(0, 0, 8, 0), BackColor = Theme.Primary };
        myAvatar.Paint += (_, e) => Theme.DrawAvatar(e.Graphics, new Rectangle(1, 1, 32, 32), _svc.Username, null);
        _lblUser.Text = _svc.Username;
        _btnLogout.BackColor = Theme.PrimaryDark;
        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Padding = new Padding(0, 10, 12, 0), BackColor = Theme.Primary
        };
        right.Controls.Add(myAvatar);
        right.Controls.Add(_lblUser);
        _btnPing.BackColor = _btnStats.BackColor = Theme.PrimaryDark;
        _btnPing.Width = 60;
        _btnStats.Width = 100;
        right.Controls.Add(_btnPing);
        right.Controls.Add(_btnStats);
        right.Controls.Add(_btnLogout);

        header.Controls.Add(searchHost);   // Fill first,
        header.Controls.Add(logo);         // then edge-docked controls
        header.Controls.Add(right);

        // ===== Sidebar =====
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 290, BackColor = Color.White };
        _btnNewChat.Dock = DockStyle.Top;
        _btnNewChat.Height = 46;
        _convList.Dock = DockStyle.Fill;
        sidebar.Controls.Add(_convList);
        sidebar.Controls.Add(_btnNewChat);

        // ===== Chat window =====
        var chatHeader = new Panel { Dock = DockStyle.Top, Height = 62, BackColor = Color.White };
        _chatAvatar.BackColor = Color.White;
        _chatAvatar.Paint += (_, e) =>
        {
            if (_convs.TryGetValue(_currentConv, out ConvItem? c))
                Theme.DrawAvatar(e.Graphics, new Rectangle(0, 0, 42, 42), c.Username, c.Online);
        };
        _btnInfo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnInfo.Location = new Point(chatHeader.Width - 76, 16);
        chatHeader.Controls.AddRange(new Control[] { _chatAvatar, _chatTitle, _chatStatus, _btnInfo });

        var inputBar = new Panel { Dock = DockStyle.Bottom, Height = 58, BackColor = Color.White, Padding = new Padding(12, 12, 12, 10) };
        _btnSend.Dock = DockStyle.Right;
        _btnSend.Width = 90;
        inputBar.Controls.Add(_input);     // Fill first,
        inputBar.Controls.Add(_btnSend);   // then edge-docked control

        _chatPanel.Controls.Add(_messages);
        _chatPanel.Controls.Add(chatHeader);
        _chatPanel.Controls.Add(inputBar);

        var center = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        center.Controls.Add(_chatPanel);
        center.Controls.Add(_empty);
        center.Controls.Add(_notice);   // edge-docked after the Fill controls

        Controls.Add(center);
        Controls.Add(sidebar);
        Controls.Add(header);

        // ===== Events =====
        _svc.LineReceived += HandleLine;
        _svc.Disconnected += OnServerDisconnected;

        Shown += async (_, _) => await SendSafeAsync("CONVS"); // load the conversation list
        _btnLogout.Click += async (_, _) => await LogoutAsync();
        _btnPing.Click += async (_, _) => await PingServerAsync();
        _btnStats.Click += async (_, _) => await ShowServerInfoAsync();
        Shown += (_, _) => StartMulticast();
        _btnNewChat.Click += (_, _) => ShowSearch("");
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            string q = _search.Text.Trim();
            _search.Clear();
            ShowSearch(q);
        };
        _convList.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressSelect) return;
            if (_convList.SelectedItem is ConvItem c) OpenConversation(c.Id);
        };
        _btnSend.Click += async (_, _) => await SendMessageAsync();
        _input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await SendMessageAsync();
        };
        _btnInfo.Click += (_, _) =>
        {
            if (!_convs.TryGetValue(_currentConv, out ConvItem? c)) return;
            MessageBox.Show(this, $"Username: {c.Username}\nStatus: {(c.Online ? "Online" : "Offline")}",
                "User info", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        _messages.DeleteRequested += OnDeleteRequested;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _svc.LineReceived -= HandleLine;
        _svc.Disconnected -= OnServerDisconnected;
        _multicast.Dispose();
        base.OnFormClosed(e);
    }

    // ================= actions =================

    private async Task SendSafeAsync(string line)
    {
        try { await _svc.SendAsync(line); }
        catch (Exception ex)
        {
            if (!IsDisposed) MessageBox.Show(this, "Send failed: " + ex.Message, "SimpleChat");
        }
    }

    private async Task SendMessageAsync()
    {
        string text = _input.Text.Trim();
        if (text.Length == 0 || _currentConv == 0) return; // empty messages are not allowed
        try
        {
            await _svc.SendAsync($"SEND|{_currentConv}|{text}");
            _input.Clear();                                  // cleared after a successful send
        }
        catch (Exception ex) { MessageBox.Show(this, "Send failed: " + ex.Message, "SimpleChat"); }
    }

    /// <summary>Chapter 3: UDP round trip with timeout + retries.</summary>
    private async Task PingServerAsync()
    {
        try
        {
            long? ms = await UdpTools.PingAsync(_svc.Host, _svc.Port + 1);
            string text = ms == null ? "No reply: the UDP datagrams were lost or blocked." : $"UDP ping: {ms} ms";
            MessageBox.Show(this, text, "Ping", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Ping"); }
    }

    /// <summary>Chapter 6: asks the server's REST API (HttpClient + JSON).</summary>
    private async Task ShowServerInfoAsync()
    {
        try
        {
            ServerStats st = await ApiClient.GetStatsAsync(_svc.Host, _svc.Port + 3);
            MessageBox.Show(this, $"Online now: {st.Online}\nRegistered users: {st.Users}\nMessages stored: {st.Messages}",
                "Server info (HTTP API)", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, "HTTP API error: " + ex.Message, "Server info"); }
    }

    /// <summary>Chapter 5: join the multicast group; the server can notify everybody with one datagram.</summary>
    private void StartMulticast()
    {
        try
        {
            _multicast.Notice += async text =>
            {
                _notice.Text = "Server notice: " + text;
                _notice.Visible = true;
                await Task.Delay(15_000);
                if (!IsDisposed) _notice.Visible = false;
            };
            _multicast.Start(_svc.Port + 2);
        }
        catch (Exception) { /* port busy or blocked by a firewall: chat still works without notices */ }
    }

    private async Task LogoutAsync()
    {
        LoggedOut = true;
        try { await _svc.SendAsync("LOGOUT"); } catch { }
        Close();
    }

    private void ShowSearch(string initial)
    {
        using var dlg = new UserSearchForm(_svc, initial);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.SelectedUser != null)
            _ = SendSafeAsync("OPEN|" + dlg.SelectedUser);
    }

    private void OnDeleteRequested(MsgItem item)
    {
        var answer = MessageBox.Show(this, "Delete this message?", "SimpleChat",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes) _ = SendSafeAsync($"DELETE|{item.Id}");
    }

    private void OnServerDisconnected()
    {
        if (IsDisposed) return;
        LoggedOut = true; // go back to the login screen
        MessageBox.Show(this, "Lost connection to the server.", "SimpleChat");
        Close();
    }

    private void OpenConversation(int id)
    {
        if (!_convs.ContainsKey(id)) return;
        _currentConv = id;
        _chatPanel.Visible = true;
        _empty.Visible = false;
        UpdateChatHeader();
        _messages.Clear();
        _input.Focus();
        _ = SendSafeAsync($"HISTORY|{id}"); // server replies CLEAR + HMSG lines, and marks them read
    }

    private void UpdateChatHeader()
    {
        if (!_convs.TryGetValue(_currentConv, out ConvItem? c)) return;
        _chatTitle.Text = c.Username;
        _chatStatus.Text = c.Online ? "Online" : "Offline";
        _chatStatus.ForeColor = c.Online ? Theme.Online : Theme.Muted;
        _chatAvatar.Invalidate();
    }

    // ================= server lines =================

    private void HandleLine(string line)
    {
        int i = line.IndexOf('|');
        string cmd = i < 0 ? line : line[..i];
        string rest = i < 0 ? "" : line[(i + 1)..];

        switch (cmd)
        {
            case "CONV":
            {
                string[] f = rest.Split('|', 6); // id|user|online|unread|time|lastMessage
                if (f.Length == 6 && int.TryParse(f[0], out int id) && int.TryParse(f[3], out int unread))
                    UpsertConv(id, f[1], f[2] == "1", unread, f[4], f[5]);
                break;
            }
            case "OPENED":
            {
                string[] f = rest.Split('|', 2);
                if (f.Length == 2 && int.TryParse(f[0], out int id)) SelectConversation(id);
                break;
            }
            case "CLEAR":
                if (rest == _currentConv.ToString()) _messages.Clear();
                break;
            case "HMSG": AddMessageLine(rest, live: false); break; // history
            case "MSG": AddMessageLine(rest, live: true); break;   // new message
            case "DELETED":
            {
                string[] f = rest.Split('|');
                if (f.Length == 2 && int.TryParse(f[0], out int conv) && int.TryParse(f[1], out int msgId) && conv == _currentConv)
                    _messages.RemoveById(msgId);
                break;
            }
            case "STATUS":
            {
                string[] f = rest.Split('|');
                if (f.Length != 2) break;
                bool online = f[1] == "1";
                foreach (ConvItem c in _convs.Values.Where(c => c.Username == f[0])) c.Online = online;
                RefreshConvList();
                UpdateChatHeader();
                break;
            }
            case "ERR":
            {
                string[] f = rest.Split('|', 2);
                // login/register errors are handled by AuthForm
                if (f.Length == 2 && f[0] != "LOGIN" && f[0] != "REGISTER")
                    MessageBox.Show(this, f[1], "SimpleChat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                break;
            }
        }
    }

    private void AddMessageLine(string rest, bool live)
    {
        string[] f = rest.Split('|', 5); // convId|msgId|sender|time|text
        if (f.Length != 5 || !int.TryParse(f[0], out int conv) || !int.TryParse(f[1], out int msgId)) return;
        if (conv != _currentConv) return; // other conversations only get an unread badge (CONV line)

        bool mine = string.Equals(f[2], _svc.Username, StringComparison.OrdinalIgnoreCase);
        _messages.Add(new MsgItem { Id = msgId, Sender = f[2], Time = Theme.FormatTime(f[3]), Content = f[4], Mine = mine });

        if (live && !mine) _ = SendSafeAsync($"READ|{conv}"); // I am looking at it: mark as read
    }

    // ================= sidebar =================

    private void UpsertConv(int id, string username, bool online, int unread, string lastTime, string lastMessage)
    {
        if (!_convs.TryGetValue(id, out ConvItem? c))
        {
            c = new ConvItem { Id = id };
            _convs[id] = c;
        }
        c.Username = username;
        c.Online = online;
        c.Unread = id == _currentConv ? 0 : unread; // the open conversation is always "read"
        c.LastTime = lastTime;
        c.LastMessage = lastMessage;

        RefreshConvList();
        if (id == _currentConv) UpdateChatHeader();
    }

    /// <summary>Newest conversation first.</summary>
    private void RefreshConvList()
    {
        _suppressSelect = true;
        try
        {
            int top = _convList.TopIndex;
            _convList.BeginUpdate();
            _convList.Items.Clear();
            int selected = -1;
            foreach (ConvItem c in _convs.Values.OrderByDescending(x => x.LastTime, StringComparer.Ordinal))
            {
                int idx = _convList.Items.Add(c);
                if (c.Id == _currentConv) selected = idx;
            }
            _convList.SelectedIndex = selected;
            if (top >= 0 && top < _convList.Items.Count) _convList.TopIndex = top;
            _convList.EndUpdate();
        }
        finally { _suppressSelect = false; }
    }

    private void SelectConversation(int id)
    {
        if (!_convs.ContainsKey(id)) return;
        OpenConversation(id);
        RefreshConvList(); // highlight it in the sidebar
    }
}
