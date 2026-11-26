using System.Text;

namespace ChatClient;

/// <summary>
/// WinForms chat window. Every await resumes on the UI thread, so controls
/// can be updated directly (syllabus Ch.4: "Updating the UI safely").
/// </summary>
public sealed class MainForm : Form
{
    private const long MaxFileBytes = 3 * 1024 * 1024; // 3 MB, same limit as the server

    private sealed record ReceivedFile(string From, string Name, byte[] Data);

    private readonly TextBox _host = new() { Text = "127.0.0.1", Width = 110 };
    private readonly TextBox _port = new() { Text = "5000", Width = 50 };
    private readonly TextBox _name = new() { Width = 100, PlaceholderText = "Your name" };
    private readonly Button _btnConnect = new() { Text = "Connect", AutoSize = true };
    private readonly Button _btnSaveHistory = new() { Text = "Save history...", AutoSize = true };

    private readonly RichTextBox _chat = new() { ReadOnly = true, Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly ListBox _users = new() { Dock = DockStyle.Fill };
    private readonly ListBox _files = new() { Dock = DockStyle.Fill };
    private readonly PictureBox _preview = new()
    {
        Dock = DockStyle.Fill,
        SizeMode = PictureBoxSizeMode.Zoom,
        BorderStyle = BorderStyle.FixedSingle
    };

    private readonly TextBox _message = new() { Dock = DockStyle.Fill, Enabled = false };
    private readonly Button _btnSend = new() { Text = "Send", Width = 80, Height = 26, Enabled = false, Margin = new Padding(3, 0, 0, 0) };
    private readonly Button _btnFile = new() { Text = "Send file", Width = 80, Height = 26, Enabled = false, Margin = new Padding(3, 0, 0, 0) };

    private readonly List<ReceivedFile> _receivedFiles = new();

    private ChatConnection? _conn;
    private CancellationTokenSource? _cts;
    private string _myName = "";
    private string? _logPath; // automatic history file of this client

    public MainForm()
    {
        Text = "Chat App";
        Width = 860;
        Height = 560;
        MinimumSize = new Size(640, 420);

        // --- top bar ---
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[]
        {
            new Label { Text = "Host:", AutoSize = true, Margin = new Padding(3, 7, 0, 0) }, _host,
            new Label { Text = "Port:", AutoSize = true, Margin = new Padding(3, 7, 0, 0) }, _port,
            new Label { Text = "Name:", AutoSize = true, Margin = new Padding(3, 7, 0, 0) }, _name,
            _btnConnect, _btnSaveHistory
        });

        // --- bottom bar: message box + buttons ---
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = Padding.Empty
        };
        buttons.Controls.Add(_btnFile);
        buttons.Controls.Add(_btnSend);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(6, 4, 6, 4) };
        bottom.Controls.Add(_message);   // Fill first,
        bottom.Controls.Add(buttons);    // then edge-docked control

        // --- right side: users / files / preview ---
        var side = new TableLayoutPanel { Dock = DockStyle.Right, Width = 220, ColumnCount = 1, RowCount = 6 };
        side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        side.Controls.Add(Header("Online"), 0, 0);
        side.Controls.Add(_users, 0, 1);
        side.Controls.Add(Header("Files (double-click to save)"), 0, 2);
        side.Controls.Add(_files, 0, 3);
        side.Controls.Add(Header("Image preview"), 0, 4);
        side.Controls.Add(_preview, 0, 5);

        var center = new Panel { Dock = DockStyle.Fill };
        center.Controls.Add(_chat);      // Fill first,
        center.Controls.Add(side);       // then edge-docked control

        Controls.Add(center);
        Controls.Add(bottom);
        Controls.Add(top);

        // --- events ---
        _btnConnect.Click += OnConnectClick;
        _btnSend.Click += async (_, _) => await SendCurrentAsync();
        _btnFile.Click += async (_, _) => await SendFileAsync();
        _btnSaveHistory.Click += (_, _) => SaveHistoryAs();
        _files.SelectedIndexChanged += (_, _) => PreviewSelectedFile();
        _files.DoubleClick += async (_, _) => await SaveSelectedFileAsync();
        _message.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await SendCurrentAsync();
            }
        };
        FormClosing += async (_, _) => await DisconnectAsync();
    }

    private static Label Header(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
        Margin = new Padding(3, 6, 3, 2)
    };

    // ---------- connect / disconnect ----------

    private async void OnConnectClick(object? sender, EventArgs e)
    {
        if (_conn != null) { await DisconnectAsync(); return; }

        string name = _name.Text.Trim();
        if (name.Length == 0) { AppendLine("Please enter a name.", Color.Firebrick); return; }
        if (!int.TryParse(_port.Text, out int port) || port is < 1 or > 65535)
        {
            AppendLine("Invalid port.", Color.Firebrick);
            return;
        }

        _btnConnect.Enabled = false;
        var conn = new ChatConnection();
        conn.LineReceived += HandleLine;
        try
        {
            AppendLine($"Connecting to {_host.Text}:{port} ...", Color.Gray);
            await conn.ConnectAsync(_host.Text.Trim(), port, name);

            _conn = conn;
            _myName = name;
            _cts = new CancellationTokenSource();

            // fresh file list + automatic history file for this session
            _receivedFiles.Clear();
            _files.Items.Clear();
            ShowPreview(null);
            PrepareLogFile(name);

            SetConnected(true);
            _ = RunReceiveLoopAsync(conn, _cts.Token);
        }
        catch (Exception ex)
        {
            AppendLine($"Cannot connect: {ex.Message}", Color.Firebrick);
            conn.Dispose();
        }
        finally
        {
            _btnConnect.Enabled = true;
        }
    }

    private async Task RunReceiveLoopAsync(ChatConnection conn, CancellationToken ct)
    {
        try { await conn.ReceiveLoopAsync(ct); }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (IOException ex) { AppendLine($"Connection error: {ex.Message}", Color.Firebrick); }
        finally
        {
            if (_conn == conn)
            {
                await DisconnectAsync();
                AppendLine("Disconnected from server.", Color.Gray);
            }
        }
    }

    private async Task DisconnectAsync()
    {
        ChatConnection? conn = _conn;
        if (conn == null) return;
        _conn = null;

        _cts?.Cancel();
        try { await conn.SendAsync("QUIT"); } catch { }
        conn.Dispose();
        _cts?.Dispose();
        _cts = null;

        if (!IsDisposed) SetConnected(false);
    }

    private void SetConnected(bool connected)
    {
        _btnConnect.Text = connected ? "Disconnect" : "Connect";
        _host.Enabled = _port.Enabled = _name.Enabled = !connected;
        _message.Enabled = _btnSend.Enabled = _btnFile.Enabled = connected;
        if (connected) _message.Focus(); else _users.Items.Clear();
    }

    // ---------- sending text ----------

    private async Task SendCurrentAsync()
    {
        string text = _message.Text.Trim();
        if (text.Length == 0 || _conn == null) return;
        _message.Clear();
        try { await _conn.SendAsync("MSG|" + text); }
        catch (Exception ex) { AppendLine($"Send failed: {ex.Message}", Color.Firebrick); }
    }

    // ---------- sending files / images ----------

    private async Task SendFileAsync()
    {
        if (_conn == null) return;

        using var dlg = new OpenFileDialog { Title = "Choose a file or image (max 3 MB)" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var info = new FileInfo(dlg.FileName);
        if (info.Length > MaxFileBytes)
        {
            AppendLine($"File too large ({FormatSize(info.Length)}). Maximum is 3 MB.", Color.Firebrick);
            return;
        }

        _btnFile.Enabled = false;
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(dlg.FileName);
            string base64 = Convert.ToBase64String(bytes);
            string safeName = info.Name.Replace('|', '_');
            await _conn.SendAsync($"FILE|{safeName}|{base64}");
        }
        catch (Exception ex)
        {
            AppendLine($"Could not send file: {ex.Message}", Color.Firebrick);
        }
        finally
        {
            _btnFile.Enabled = _conn != null;
        }
    }

    // ---------- receiving ----------

    private void HandleLine(string line)
    {
        int i = line.IndexOf('|');
        string kind = i < 0 ? line : line[..i];
        string rest = i < 0 ? "" : line[(i + 1)..];

        switch (kind)
        {
            case "MSG":
                int j = rest.IndexOf('|');
                if (j > 0)
                {
                    string from = rest[..j];
                    string text = rest[(j + 1)..];
                    bool mine = string.Equals(from, _myName, StringComparison.OrdinalIgnoreCase);
                    AppendLine($"[{DateTime.Now:HH:mm}] {from}: {text}", mine ? Color.DarkGreen : Color.Black);
                }
                break;

            case "HIST": // old messages sent by the server when we join
                AppendLine(rest, Color.Gray, log: false);
                break;

            case "FILE":
                HandleIncomingFile(rest);
                break;

            case "SYS":
                AppendLine("* " + rest, Color.Gray);
                break;

            case "ERR":
                AppendLine("Error: " + rest, Color.Firebrick);
                break;

            case "USERS":
                _users.BeginUpdate();
                _users.Items.Clear();
                foreach (string u in rest.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    _users.Items.Add(u);
                _users.EndUpdate();
                break;
        }
    }

    private void HandleIncomingFile(string rest)
    {
        string[] p = rest.Split('|', 3); // sender | filename | base64
        if (p.Length != 3) return;

        byte[] data;
        try { data = Convert.FromBase64String(p[2]); }
        catch (FormatException)
        {
            AppendLine($"Received a corrupted file from {p[0]}.", Color.Firebrick);
            return;
        }

        var file = new ReceivedFile(p[0], p[1], data);
        _receivedFiles.Add(file);
        _files.Items.Add($"{file.From}: {file.Name} ({FormatSize(data.Length)})");
        _files.SelectedIndex = _files.Items.Count - 1; // also shows the preview if it is an image

        AppendLine($"[{DateTime.Now:HH:mm}] {file.From} sent a {(IsImage(file.Name) ? "picture" : "file")}: " +
                   $"{file.Name} ({FormatSize(data.Length)})", Color.DarkBlue);
    }

    // ---------- files list: preview + save ----------

    private void PreviewSelectedFile()
    {
        int idx = _files.SelectedIndex;
        if (idx < 0 || idx >= _receivedFiles.Count) { ShowPreview(null); return; }

        ReceivedFile f = _receivedFiles[idx];
        ShowPreview(IsImage(f.Name) ? f.Data : null);
    }

    private void ShowPreview(byte[]? data)
    {
        _preview.Image?.Dispose();
        _preview.Image = null;
        if (data == null) return;

        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms);
            _preview.Image = new Bitmap(img); // copy, so the stream can be closed
        }
        catch (ArgumentException) { /* not a valid image */ }
    }

    private async Task SaveSelectedFileAsync()
    {
        int idx = _files.SelectedIndex;
        if (idx < 0 || idx >= _receivedFiles.Count) return;
        ReceivedFile f = _receivedFiles[idx];

        using var dlg = new SaveFileDialog { FileName = f.Name, Title = "Save received file" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            await File.WriteAllBytesAsync(dlg.FileName, f.Data);
            AppendLine($"Saved {f.Name} to {dlg.FileName}", Color.Gray);
        }
        catch (Exception ex)
        {
            AppendLine($"Could not save file: {ex.Message}", Color.Firebrick);
        }
    }

    private static bool IsImage(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp";

    private static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B"
        : bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB"
        : $"{bytes / (1024.0 * 1024.0):F2} MB";

    // ---------- chat history ----------

    /// <summary>Every line shown in the chat is also appended to ChatHistory/chat_name_date.txt.</summary>
    private void PrepareLogFile(string name)
    {
        try
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "ChatHistory");
            Directory.CreateDirectory(dir);
            _logPath = Path.Combine(dir, $"chat_{name}_{DateTime.Now:yyyyMMdd}.txt");
            AppendLine($"History is saved automatically to: {_logPath}", Color.Gray);
        }
        catch (Exception ex)
        {
            _logPath = null;
            AppendLine($"History file disabled: {ex.Message}", Color.Firebrick);
        }
    }

    private void SaveHistoryAs()
    {
        using var dlg = new SaveFileDialog
        {
            Title = "Save chat history",
            Filter = "Text file (*.txt)|*.txt",
            FileName = $"chat_{DateTime.Now:yyyyMMdd_HHmm}.txt"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            File.WriteAllText(dlg.FileName, _chat.Text, new UTF8Encoding(false));
            AppendLine($"History saved to {dlg.FileName}", Color.Gray, log: false);
        }
        catch (Exception ex)
        {
            AppendLine($"Could not save history: {ex.Message}", Color.Firebrick, log: false);
        }
    }

    private void AppendLine(string text, Color color, bool log = true)
    {
        _chat.SelectionStart = _chat.TextLength;
        _chat.SelectionLength = 0;
        _chat.SelectionColor = color;
        _chat.AppendText(text + Environment.NewLine);
        _chat.ScrollToCaret();

        if (log && _logPath != null)
        {
            try { File.AppendAllText(_logPath, text + Environment.NewLine, new UTF8Encoding(false)); }
            catch (IOException) { /* ignore, chat keeps working */ }
        }
    }
}
