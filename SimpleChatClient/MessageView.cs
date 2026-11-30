namespace SimpleChatClient;

/// <summary>
/// Message Area: draws chat bubbles itself (mine = right/violet, theirs = left/gray)
/// with a scrollbar. Right-click one of your own bubbles to delete it.
/// </summary>
public sealed class MessageView : Panel
{
    private static readonly Font BodyFont = new("Segoe UI", 10f);
    private static readonly Font TimeFont = new("Segoe UI", 7.5f);
    private const TextFormatFlags BodyFlags =
        TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.NoPrefix;
    private const TextFormatFlags TimeFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly List<MsgItem> _items = new();
    private readonly ContextMenuStrip _menu = new();
    private MsgItem? _menuTarget;
    private int _lastWidth;

    public event Action<MsgItem>? DeleteRequested;

    public MessageView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoScroll = true;
        BackColor = Theme.Bg;
        _menu.Items.Add("Delete message", null, (_, _) =>
        {
            if (_menuTarget != null) DeleteRequested?.Invoke(_menuTarget);
        });
    }

    public void Clear()
    {
        _items.Clear();
        AutoScrollMinSize = new Size(0, 0);
        AutoScrollPosition = new Point(0, 0);
        Invalidate();
    }

    public void Add(MsgItem item, bool scrollToBottom = true)
    {
        _items.Add(item);
        LayoutAll();
        if (scrollToBottom) ScrollToBottom();
        Invalidate();
    }

    public void RemoveById(int id)
    {
        if (_items.RemoveAll(i => i.Id == id) > 0)
        {
            LayoutAll();
            Invalidate();
        }
    }

    public void ScrollToBottom()
    {
        int max = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
        AutoScrollPosition = new Point(0, max);
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width != _lastWidth)
        {
            _lastWidth = Width;
            LayoutAll();
        }
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    /// <summary>Measures every message and stores its bubble rectangle.</summary>
    private void LayoutAll()
    {
        int width = Math.Max(240, Width - SystemInformation.VerticalScrollBarWidth - 4);
        int maxText = (int)(width * 0.62) - 24;
        int y = 12;

        foreach (MsgItem it in _items)
        {
            Size ts = TextRenderer.MeasureText(it.Content, BodyFont, new Size(maxText, int.MaxValue), BodyFlags);
            Size tm = TextRenderer.MeasureText(it.Time, TimeFont, new Size(1000, 100), TimeFlags);
            int bw = Math.Max(ts.Width, tm.Width) + 24;
            int bh = ts.Height + tm.Height + 18;
            int x = it.Mine ? width - 12 - bw : 12;

            it.TextSize = ts;
            it.Bubble = new Rectangle(x, y, bw, bh);
            y += bh + 8;
        }
        AutoScrollMinSize = new Size(0, y + 8);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int dy = AutoScrollPosition.Y;

        foreach (MsgItem it in _items)
        {
            var r = new Rectangle(it.Bubble.X, it.Bubble.Y + dy, it.Bubble.Width, it.Bubble.Height);
            if (!r.IntersectsWith(ClientRectangle)) continue;

            using (var path = Theme.RoundedRect(r, 14))
            using (var br = new SolidBrush(it.Mine ? Theme.PrimaryLight : Theme.Gray))
                g.FillPath(br, path);

            TextRenderer.DrawText(g, it.Content, BodyFont,
                new Rectangle(r.X + 12, r.Y + 7, r.Width - 24, it.TextSize.Height), Theme.Text, BodyFlags);
            TextRenderer.DrawText(g, it.Time, TimeFont,
                new Point(r.X + 12, r.Y + 7 + it.TextSize.Height + 3), Theme.Muted, TimeFlags);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Right) return;

        int dy = AutoScrollPosition.Y;
        foreach (MsgItem it in _items)
        {
            var r = new Rectangle(it.Bubble.X, it.Bubble.Y + dy, it.Bubble.Width, it.Bubble.Height);
            if (it.Mine && r.Contains(e.Location))
            {
                _menuTarget = it;
                _menu.Show(this, e.Location);
                return;
            }
        }
    }
}
