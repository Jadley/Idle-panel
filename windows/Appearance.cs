using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PainelPokeIdle;

internal sealed class Appearance
{
    public readonly bool Dark;
    public readonly bool HighContrast = SystemInformation.HighContrast;
    public Color Rail => Choose(0xF6F7F3, 0x202026, SystemColors.Control);
    public Color Surface => Choose(0xFFFFFF, 0x2A2931, SystemColors.Window);
    public Color Border => Choose(0xD8DFD3, 0x48444F, SystemColors.WindowFrame);
    public Color Ink => Choose(0x20251F, 0xF5F2FB, SystemColors.WindowText);
    public Color Muted => Choose(0x545D51, 0xC4BDCF, SystemColors.WindowText);
    public Color Wash => Choose(0xE8EFDA, 0x373042, SystemColors.Control);
    public Color Edge => Choose(0xA8BD83, 0x8976A6, SystemColors.WindowFrame);
    public Color Hover => Choose(0xE6EFCE, 0x40364F, SystemColors.Highlight);
    public Color Green => Choose(0x326440, 0x9CD4AC, SystemColors.WindowText);
    public Color Red => Choose(0xA4323D, 0xFFA0A5, SystemColors.WindowText);
    public Color Warning => Choose(0x835500, 0xEDC772, SystemColors.WindowText);
    public Color Accent(int n) => (n % 4) switch {
        0 => Choose(0x5C438F, 0xCEBCFD, SystemColors.WindowText), // 01 Violeta
        1 => Choose(0x43601F, 0xD2ED99, SystemColors.WindowText), // 02 Verde-lima
        2 => Choose(0x165E7A, 0x8DE4FF, SystemColors.WindowText), // 03 Ciano
        _ => Choose(0x8A5210, 0xFFD280, SystemColors.WindowText)  // 04 Âmbar
    };
    public Color Tint(int n) => (n % 4) switch {
        0 => Choose(0xF0EAFA, 0x41364F, SystemColors.Window),
        1 => Choose(0xEAF1D9, 0x343E30, SystemColors.Window),
        2 => Choose(0xE3F4FA, 0x263B47, SystemColors.Window),
        _ => Choose(0xFBF0DE, 0x453827, SystemColors.Window)
    };
    public static readonly Font Symbols = new Font("Segoe MDL2 Assets", 12);
    public static readonly Font Heading = new Font("Segoe UI", 9, FontStyle.Bold);
    public static readonly Font Digits = new Font("Consolas", 10, FontStyle.Bold);

    public Appearance(string mode)
    {
        if (HighContrast) { Dark = SystemColors.Window.GetBrightness() < 0.5; return; }
        Dark = mode == "dark" || (mode != "light" && SystemDark());
    }
    private static bool SystemDark()
    {
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        try { return Registry.GetValue(key, "AppsUseLightTheme", 1) is int value && value == 0; }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    private Color Choose(int light, int dark, Color accessible) =>
        HighContrast ? accessible : Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light));

    public void PaintHeader(Graphics g, Rectangle area)
    {
        if (HighContrast || area.Width < 1 || area.Height < 1) return;
        using var background = new LinearGradientBrush(area, Surface, Wash, LinearGradientMode.Horizontal);
        g.FillRectangle(background, area);
        using var rim = new LinearGradientBrush(area, Edge, Border, LinearGradientMode.Horizontal);
        g.FillRectangle(rim, area.X, area.Y, area.Width, 1);
    }

    public void StyleButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.BackColor = Surface;
        button.ForeColor = Ink;
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.MouseOverBackColor = Hover;
        button.FlatAppearance.MouseDownBackColor = Border;
    }

    public ToolStripRenderer Renderer() => HighContrast ? (ToolStripRenderer)new ToolStripSystemRenderer() :
        new ToolStripProfessionalRenderer(new MenuColors(this)) { RoundedEdges = false };
    private sealed class MenuColors : ProfessionalColorTable
    {
        private readonly Appearance palette;
        public MenuColors(Appearance palette) { this.palette = palette; UseSystemColors = false; }
        public override Color ToolStripGradientBegin => palette.Surface;
        public override Color ToolStripGradientMiddle => palette.Rail;
        public override Color ToolStripGradientEnd => palette.Wash;
        public override Color ToolStripBorder => palette.Border;
        public override Color ToolStripDropDownBackground => palette.Surface;
        public override Color MenuBorder => palette.Border;
        public override Color MenuItemSelected => palette.Hover;
        public override Color MenuItemSelectedGradientBegin => palette.Hover;
        public override Color MenuItemSelectedGradientEnd => palette.Hover;
        public override Color MenuItemPressedGradientBegin => palette.Surface;
        public override Color MenuItemPressedGradientEnd => palette.Surface;
        public override Color ImageMarginGradientBegin => palette.Surface;
        public override Color ImageMarginGradientMiddle => palette.Surface;
        public override Color ImageMarginGradientEnd => palette.Surface;
        public override Color ButtonSelectedGradientBegin => palette.Hover;
        public override Color ButtonSelectedGradientMiddle => palette.Hover;
        public override Color ButtonSelectedGradientEnd => palette.Hover;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int key, ref int value, int size);
    public void TitleBar(Form window)
    {
        if (!window.IsHandleCreated) return;
        int value = Dark && !HighContrast ? 1 : 0;
        if (DwmSetWindowAttribute(window.Handle, 20, ref value, sizeof(int)) != 0)
            DwmSetWindowAttribute(window.Handle, 19, ref value, sizeof(int));
    }
}
