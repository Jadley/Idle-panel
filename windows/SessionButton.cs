using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PainelPokeIdle;

internal sealed class SessionButton : Button
{
    private readonly int side;
    private readonly string sessionName;
    private readonly Appearance colors;
    private bool hover;

    public SessionButton(int side, string sessionName, Appearance colors)
    {
        this.side = side;
        this.sessionName = sessionName;
        this.colors = colors;
        Text = (side + 1).ToString("00") + "  " + sessionName;
        AccessibleName = "Configurar " + sessionName;
        Font = Appearance.Heading;
        DoubleBuffered = true;
        FlatStyle = colors.HighContrast ? FlatStyle.System : FlatStyle.Flat;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = colors.HighContrast ? SystemColors.Control : Color.Transparent;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

    private static GraphicsPath Rounded(RectangleF box, float radius)
    {
        var path = new GraphicsPath();
        float d = 2 * radius;
        path.AddArc(box.Left, box.Top, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (colors.HighContrast) { base.OnPaint(e); return; }
        var g = e.Graphics;
        float scale = DeviceDpi / 96f;
        var box = new RectangleF(scale, 2 * scale, Width - 2 * scale, Height - 5 * scale);
        if (box.Width < 20 * scale || box.Height < 20 * scale) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool down = Capture && MouseButtons == MouseButtons.Left;
        var shadow = box;
        shadow.Offset(0, 1.5f * scale);
        using var shadowPath = Rounded(shadow, 9 * scale);
        using var depth = new SolidBrush(Color.FromArgb(120, colors.Border));
        if (!down) g.FillPath(depth, shadowPath);
        using var path = Rounded(box, 9 * scale);
        using var face = new LinearGradientBrush(box, hover ? colors.Wash : colors.Surface,
            down ? colors.Border : (hover ? colors.Hover : colors.Surface), LinearGradientMode.Horizontal);
        using var rim = new Pen(hover || Focused ? colors.Edge : colors.Border, scale);
        g.FillPath(face, path);
        g.DrawPath(rim, path);
        var badge = new RectangleF(9 * scale, (Height - 25 * scale) / 2, 31 * scale, 25 * scale);
        using var badgePath = Rounded(badge, 6 * scale);
        using var tint = new SolidBrush(colors.Tint(side));
        g.FillPath(tint, badgePath);
        var centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, (side + 1).ToString("00"), Appearance.Digits, Rectangle.Round(badge), colors.Accent(side), centered);
        var title = Rectangle.FromLTRB((int)(46 * scale), 0, Width - (int)(24 * scale), Height);
        TextRenderer.DrawText(g, sessionName, Font, title, colors.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        var arrow = Rectangle.FromLTRB(Width - (int)(21 * scale), 0, Width - (int)(7 * scale), Height);
        TextRenderer.DrawText(g, "›", Font, arrow, colors.Muted, centered);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(Rectangle.Round(box), -3, -3), colors.Ink, colors.Surface);
    }
}
