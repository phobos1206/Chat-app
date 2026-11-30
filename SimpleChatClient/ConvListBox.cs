using System.Drawing.Drawing2D;

namespace SimpleChatClient;

/// <summary>
/// Sidebar list. Each row: avatar + online dot, username, last message,
/// timestamp and an unread badge.
/// </summary>
public sealed class ConvListBox : ListBox
{
    private static readonly Font NameFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    private static readonly Font SmallFont = new("Segoe UI", 9f);
    private static readonly Font BadgeFont = new("Segoe UI", 8f, FontStyle.Bold);

    public ConvListBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 70;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        DoubleBuffered = true;
        BackColor = Color.White;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not ConvItem c) return;

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle b = e.Bounds;
        bool selected = (e.State & DrawItemState.Selected) != 0;

        using (var bg = new SolidBrush(selected ? Theme.PrimaryLight : Color.White))
            g.FillRectangle(bg, b);

        Theme.DrawAvatar(g, new Rectangle(b.X + 12, b.Y + 13, 44, 44), c.Username, c.Online);

        int textX = b.X + 68;
        int right = b.Right - 12;

        // timestamp (top right)
        string time = Theme.FormatShort(c.LastTime);
        Size ts = TextRenderer.MeasureText(time, SmallFont);
        TextRenderer.DrawText(g, time, SmallFont, new Point(right - ts.Width, b.Y + 14), Theme.Muted);

        // username
        const TextFormatFlags ellipsis = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
        TextRenderer.DrawText(g, c.Username, NameFont,
            new Rectangle(textX, b.Y + 12, right - textX - ts.Width - 6, 22), Theme.Text, ellipsis);

        // unread badge (bottom right)
        int badgeWidth = 0;
        if (c.Unread > 0)
        {
            string t = c.Unread > 99 ? "99+" : c.Unread.ToString();
            badgeWidth = t.Length > 2 ? 32 : t.Length > 1 ? 26 : 22;
            var badge = new Rectangle(right - badgeWidth, b.Y + 38, badgeWidth, 22);
            using (var path = Theme.RoundedRect(badge, 11))
            using (var br = new SolidBrush(Theme.Primary))
                g.FillPath(br, path);
            TextRenderer.DrawText(g, t, BadgeFont, badge, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // last message
        string last = c.LastMessage.Length == 0 ? "No messages yet" : c.LastMessage;
        TextRenderer.DrawText(g, last, SmallFont,
            new Rectangle(textX, b.Y + 39, right - textX - badgeWidth - 6, 20),
            c.Unread > 0 ? Theme.Text : Theme.Muted, ellipsis);
    }
}
