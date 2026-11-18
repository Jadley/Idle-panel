using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PainelPokeIdle;

internal sealed class StatusBadge : Label
{
    public StatusBadge() { DoubleBuffered = true; AutoEllipsis = true; TextAlign = ContentAlignment.MiddleRight; }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        float scale = DeviceDpi / 96f;
        int gap = (int)Math.Ceiling(8 * scale);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        int width = Math.Min(Width - 2, TextRenderer.MeasureText(e.Graphics, Text, Font, Size.Empty, flags).Width + gap * 4);
        int height = Math.Min(Height - 2, (int)Math.Ceiling(23 * scale));
        if (height <= 0 || width < height) { base.OnPaint(e); return; }
        var box = new Rectangle(Width - width - 1, (Height - height) / 2, width, height);
        using var path = new GraphicsPath();
        path.AddArc(box.Left, box.Top, height, height, 90, 180);
        path.AddArc(box.Right - height, box.Top, height, height, 270, 180);
        path.CloseFigure();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var tint = new SolidBrush(Color.FromArgb(26, ForeColor));
        using var rim = new Pen(Color.FromArgb(76, ForeColor), scale);
        using var dot = new SolidBrush(ForeColor);
        g.FillPath(tint, path);
        g.DrawPath(rim, path);
        g.FillEllipse(dot, box.X + gap, (Height - 5 * scale) / 2, 5 * scale, 5 * scale);
        var label = Rectangle.FromLTRB(box.X + gap * 3, box.Top, box.Right - gap, box.Bottom);
        TextRenderer.DrawText(g, Text, Font, label, ForeColor, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
