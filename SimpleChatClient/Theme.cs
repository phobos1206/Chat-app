using System.Drawing.Drawing2D;
using System.Globalization;

namespace SimpleChatClient;

/// <summary>Colors (soft blue-violet + white + light gray) and small drawing helpers.</summary>
internal static class Theme
{
    public static readonly Color Primary = Color.FromArgb(108, 117, 232);
    public static readonly Color PrimaryDark = Color.FromArgb(88, 97, 212);
    public static readonly Color PrimaryLight = Color.FromArgb(222, 225, 253); // my bubbles
    public static readonly Color Gray = Color.FromArgb(234, 235, 241);         // their bubbles
    public static readonly Color Bg = Color.FromArgb(246, 247, 252);
    public static readonly Color Text = Color.FromArgb(30, 32, 48);
    public static readonly Color Muted = Color.FromArgb(120, 124, 140);
    public static readonly Color Online = Color.FromArgb(46, 190, 110);
    public static readonly Color Error = Color.FromArgb(200, 50, 60);

    private static readonly Color[] Palette =
    {
        Color.FromArgb(108, 117, 232), Color.FromArgb(155, 120, 220), Color.FromArgb(86, 160, 230),
        Color.FromArgb(220, 120, 160), Color.FromArgb(70, 180, 170), Color.FromArgb(230, 150, 80)
    };

    public static Color AvatarColor(string name)
    {
        int sum = 0;
        foreach (char ch in name) sum += ch;
        return Palette[sum % Palette.Length];
    }

    /// <summary>Round avatar with the first letter; online = null hides the status dot.</summary>
    public static void DrawAvatar(Graphics g, Rectangle r, string name, bool? online)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var br = new SolidBrush(AvatarColor(name))) g.FillEllipse(br, r);

        string initial = name.Length > 0 ? name[..1].ToUpperInvariant() : "?";
        using var font = new Font("Segoe UI", r.Height * 0.4f, FontStyle.Bold, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, initial, font, r, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        if (online is bool isOn)
        {
            int d = Math.Max(10, r.Width / 4);
            var dot = new Rectangle(r.Right - d, r.Bottom - d, d, d);
            using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, Rectangle.Inflate(dot, 2, 2));
            using (var b = new SolidBrush(isOn ? Online : Color.FromArgb(180, 182, 195))) g.FillEllipse(b, dot);
        }
    }

    public static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Button MakeButton(string text)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Primary,
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            Height = 32,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = PrimaryDark;
        return b;
    }

    private static bool TryParse(string s, out DateTime t) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t);

    /// <summary>Time inside bubbles: "14:05" today, otherwise "26/11 14:05".</summary>
    public static string FormatTime(string sentAt) =>
        !TryParse(sentAt, out DateTime t) ? sentAt
        : t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("dd/MM HH:mm");

    /// <summary>Timestamp in the sidebar: "14:05" today, "Yesterday", or "26/11".</summary>
    public static string FormatShort(string sentAt) =>
        !TryParse(sentAt, out DateTime t) ? ""
        : t.Date == DateTime.Today ? t.ToString("HH:mm")
        : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
        : t.ToString("dd/MM");
}
