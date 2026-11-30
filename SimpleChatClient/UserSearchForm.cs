namespace SimpleChatClient;

/// <summary>Screen 4: User Search popup (search box, results, Start Chat).</summary>
public sealed class UserSearchForm : Form
{
    private sealed class Hit
    {
        public string Name = "";
        public bool Online;
        public override string ToString() => (Online ? "●  " : "○  ") + Name + (Online ? "    online" : "    offline");
    }

    private readonly ChatService _svc;
    private readonly TextBox _query = new() { Left = 14, Top = 14, Width = 250, Font = new Font("Segoe UI", 10.5f) };
    private readonly Button _btnSearch = Theme.MakeButton("Search");
    private readonly ListBox _results = new() { Left = 14, Top = 54, Width = 338, Height = 270, Font = new Font("Segoe UI", 11f), BorderStyle = BorderStyle.FixedSingle };
    private readonly Label _status = new() { Left = 14, Top = 330, Width = 338, Height = 20, ForeColor = Theme.Muted };
    private readonly Button _btnStart = Theme.MakeButton("Start Chat");
    private readonly Button _btnCancel = new() { Text = "Cancel" };

    /// <summary>Username chosen by the user (set when "Start Chat" is clicked).</summary>
    public string? SelectedUser { get; private set; }

    public UserSearchForm(ChatService svc, string initialQuery)
    {
        _svc = svc;
        Text = "Find people";
        ClientSize = new Size(366, 410);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        BackColor = Theme.Bg;

        _query.Text = initialQuery;
        _btnSearch.SetBounds(272, 13, 80, 30);
        _btnStart.SetBounds(14, 358, 200, 38);
        _btnCancel.SetBounds(222, 358, 130, 38);
        Controls.AddRange(new Control[] { _query, _btnSearch, _results, _status, _btnStart, _btnCancel });

        AcceptButton = _btnSearch;
        CancelButton = _btnCancel;

        _btnSearch.Click += async (_, _) => await SearchAsync();
        _btnStart.Click += (_, _) => StartChat();
        _results.DoubleClick += (_, _) => StartChat();
        Shown += async (_, _) => await SearchAsync(); // empty query = list people

        _svc.LineReceived += OnLine;
        FormClosed += (_, _) => _svc.LineReceived -= OnLine;
    }

    private async Task SearchAsync()
    {
        try
        {
            _status.Text = "Searching...";
            await _svc.SendAsync("SEARCH|" + _query.Text.Trim());
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private void OnLine(string line)
    {
        if (!line.StartsWith("RESULTS|", StringComparison.Ordinal)) return;

        _results.Items.Clear();
        foreach (string part in line[8..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int i = part.LastIndexOf(':');
            if (i <= 0) continue;
            _results.Items.Add(new Hit { Name = part[..i], Online = part[(i + 1)..] == "1" });
        }
        _status.Text = _results.Items.Count == 0 ? "No users found." : _results.Items.Count + " user(s) found.";
    }

    private void StartChat()
    {
        if (_results.SelectedItem is not Hit hit) { _status.Text = "Select a user first."; return; }
        SelectedUser = hit.Name;
        DialogResult = DialogResult.OK;
    }
}
