using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PainelPokeIdle;

internal sealed class MainWindow : Form
{
    private readonly LocalStore store;
    private readonly ExtensionCatalog catalog;
    private readonly AccountPane[] accounts;
    private readonly ToolStrip toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, AutoSize = false, Height = 38, Padding = new Padding(8, 4, 8, 4) };
    private readonly ToolStripDropDownButton themeMenu = new ToolStripDropDownButton { Alignment = ToolStripItemAlignment.Right, ShowDropDownArrow = false,
        AutoToolTip = false, AutoSize = false, Size = new Size(34, 28), DisplayStyle = ToolStripItemDisplayStyle.Text,
        Font = Appearance.Symbols };
    private readonly TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(4) };
    private readonly Panel brand = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.Transparent };
    private Appearance palette;
    private readonly Panel sidebar = new Panel { Width = 220, Dock = DockStyle.Left, AutoScroll = true, Padding = new Padding(8) };
    private readonly FlowLayoutPanel items = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown };
    private readonly NotifyIcon notifier = new NotifyIcon { Icon = SystemIcons.Application, Text = "IdlePanel", Visible = true };
    private bool editing;
    private bool ready;

    public MainWindow(LocalStore store)
    {
        this.store = store;
        catalog = new ExtensionCatalog(store);
        Text = "IdlePanel";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        notifier.Icon = Icon;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1380, 800);
        MinimumSize = new Size(780, 440);
        WindowState = FormWindowState.Maximized;
        Font = SystemFonts.MessageBoxFont;
        foreach (var pair in new[] { ("system", "Sistema"), ("light", "Claro"), ("dark", "Escuro") })
        {
            var item = themeMenu.DropDownItems.Add(pair.Item2, null, (_, __) => SelectAppearance(pair.Item1));
            item.Tag = pair.Item1;
            item.Font = Font;
        }
        toolbar.Items.Add(themeMenu);
        toolbar.Items.Add("☰  Sessões e extensões", null, (_, __) =>
        {
            sidebar.Visible = !sidebar.Visible;
            store.Data.Sidebar = sidebar.Visible;
            SaveOrShowError();
        });

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        accounts = Enumerable.Range(0, 2).Select(i => new AccountPane(i, store, catalog, Notify, RefreshSidebar)).ToArray();
        for (int i = 0; i < accounts.Length; i++) grid.Controls.Add(accounts[i], i, 0);
        brand.Paint += (_, e) =>
        {
            var g = e.Graphics;
            var state = g.Save();
            float scale = brand.DeviceDpi / 96f;
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(3, 5);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var line = new Pen(brand.ForeColor, 1.6f) { LineJoin = LineJoin.Round };
            using var face = new SolidBrush(brand.ForeColor);
            g.DrawPolygon(line, new[] { new PointF(2.5f, 5), new PointF(10.5f, 7.5f), new PointF(10.5f, 20), new PointF(2.5f, 17.5f) });
            g.FillPolygon(face, new[] { new PointF(13, 7), new PointF(22, 4), new PointF(22, 17.5f), new PointF(13, 20.5f) });
            g.Restore(state);
        };
        brand.Controls.Add(new Label { Text = "IdlePanel", Font = Appearance.Wordmark, BackColor = Color.Transparent,
            AutoSize = true, Location = new Point(33, 6) });
        sidebar.Paint += (_, e) =>
        {
            if (palette == null || palette.HighContrast || sidebar.ClientSize.Width < 1) return;
            var area = new Rectangle(0, 0, sidebar.ClientSize.Width, 310 * sidebar.DeviceDpi / 96);
            using var glow = new LinearGradientBrush(area, palette.Wash, palette.Rail, LinearGradientMode.Vertical);
            e.Graphics.FillRectangle(glow, area);
        };
        items.BackColor = Color.Transparent;
        items.Padding = new Padding(0, 10, 0, 0);
        sidebar.Controls.Add(items);
        sidebar.Controls.Add(brand);
        Controls.Add(grid);
        Controls.Add(sidebar);
        Controls.Add(toolbar);
        sidebar.Visible = store.Data.Sidebar;
        ApplyAppearance();
        notifier.DoubleClick += (_, __) => { Show(); WindowState = FormWindowState.Normal; Activate(); };
        Shown += async (_, __) =>
        {
            try { catalog.InstallBundled(); }
            catch (Exception e) { MessageBox.Show(this, e.Message, "Extensão /hunt"); }
            await Task.WhenAll(accounts.Select(a => a.StartAsync()));
            if (!IsDisposed) { ready = true; RefreshSidebar(); }
        };
    }

    internal void SelectAppearance(string choice)
    {
        store.Data.Theme = choice;
        SaveOrShowError();
        ApplyAppearance();
    }

    private void ApplyAppearance()
    {
        if (accounts == null || IsDisposed) return;
        palette = new Appearance(store.Data.Theme);
        BackColor = sidebar.BackColor = grid.BackColor = toolbar.BackColor = palette.Rail;
        ForeColor = toolbar.ForeColor = brand.ForeColor = palette.Ink;
        sidebar.Invalidate(true);
        toolbar.Renderer = palette.Renderer();
        themeMenu.DropDown.BackColor = palette.Surface;
        themeMenu.DropDown.ForeColor = palette.Ink;
        var selected = themeMenu.DropDownItems.OfType<ToolStripMenuItem>()
            .FirstOrDefault(item => (string)item.Tag == store.Data.Theme) ?? (ToolStripMenuItem)themeMenu.DropDownItems[0];
        foreach (ToolStripMenuItem item in themeMenu.DropDownItems) item.Checked = item == selected;
        themeMenu.Text = (string)selected.Tag switch { "light" => "\uE706", "dark" => "\uE708", _ => "\uE7F4" };
        themeMenu.AccessibleName = themeMenu.ToolTipText = "Aparência do painel · " + selected.Text;
        palette.TitleBar(this);
        foreach (var pane in accounts) pane.ApplyAppearance(palette);
        RefreshSidebar();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        palette?.TitleBar(this);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if ((m.Msg == 0x001A || m.Msg == 0x031A || m.Msg == 0x0015) && palette != null && IsHandleCreated && !Disposing && !IsDisposed)
            BeginInvoke(new Action(() =>
            {
                var next = new Appearance(store.Data.Theme);
                if (next.Dark != palette.Dark || next.HighContrast != palette.HighContrast) ApplyAppearance();
            }));
    }

    private void Notify(string name, string message)
    {
        SystemSounds.Exclamation.Play();
        notifier.ShowBalloonTip(5000, "IdlePanel · " + name, message, ToolTipIcon.Warning);
    }

    private void SaveOrShowError()
    {
        try { store.Save(); }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Não foi possível salvar as preferências"); }
    }
    private void LabelRow(string text)
    {
        items.Controls.Add(new Label { Text = text, Font = Appearance.Heading, ForeColor = palette.HeadingInk, BackColor = Color.Transparent, Width = 185, AutoSize = false, Height = 26, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true });
    }
    private Button ButtonRow(string text, EventHandler click, bool enabled = true)
    {
        var button = new Button { Text = text, Width = 185, Height = 30, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Enabled = enabled };
        palette.StyleButton(button);
        button.Click += click;
        items.Controls.Add(button);
        return button;
    }
    private void RefreshSidebar()
    {
        if (IsDisposed || accounts == null) return;
        items.SuspendLayout();
        while (items.Controls.Count > 0) items.Controls[0].Dispose();
        LabelRow("Sessões");
        for (int i = 0; i < accounts.Length; i++)
        {
            var account = accounts[i];
            var button = new SessionButton(i, account.Options.Name, palette) { Width = 185, Height = 44 };
            button.Click += (_, __) => Configure(account);
            items.Controls.Add(button);
        }
        LabelRow("Extensões");
        foreach (var addon in store.Data.Addons.ToArray())
            ButtonRow((addon.Removing ? "Removendo · " : addon.Enabled ? "✓  " : "○  ") + addon.Name,
                (sender, _) => OpenExtensionMenu((Control)sender, addon), ready && !editing);
        ButtonRow("Adicionar extensão…", async (_, __) => await EditAsync(Import), ready && !editing);
        string errors = string.Join(Environment.NewLine, accounts.Where(a => a.ExtensionError.Length > 0)
            .Select(a => a.Options.Name + ": " + a.ExtensionError));
        if (errors.Length > 0)
            ButtonRow("Ver falha de extensão…", async (_, __) =>
            {
                if (MessageBox.Show(this, errors + "\n\nTentar novamente?", "Extensões", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    await EditAsync(() => { });
            }, ready && !editing);
        items.ResumeLayout(true);
    }
    private void Configure(AccountPane pane)
    {
        using var box = new Form { Text = "Configurar sessão", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(300, 166), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var name = new TextBox { Text = pane.Options.Name, MaxLength = 48, Bounds = new Rectangle(12, 34, 275, 24) };
        var alerts = new CheckBox { Text = "Alertas de queda", Checked = pane.Options.Alerts, Bounds = new Rectangle(12, 65, 275, 22) };
        var reload = new CheckBox { Text = "Recarregar após uma queda", Checked = pane.Options.AutoReload, Bounds = new Rectangle(12, 91, 275, 22) };
        var ok = new Button { Text = "Salvar", DialogResult = DialogResult.OK, Bounds = new Rectangle(207, 126, 80, 27) };
        box.Controls.AddRange(new Control[] { new Label { Text = "Nome no painel", Location = new Point(12, 12) }, name, alerts, reload, ok });
        box.BackColor = palette.Rail;
        box.ForeColor = palette.Ink;
        name.BackColor = palette.Surface;
        name.ForeColor = palette.Ink;
        palette.StyleButton(ok);
        box.HandleCreated += (_, __) => palette.TitleBar(box);
        box.AcceptButton = ok;
        if (box.ShowDialog(this) != DialogResult.OK) return;
        if (name.Text.Trim().Length > 0) pane.Options.Name = name.Text.Trim();
        pane.Options.Alerts = alerts.Checked;
        pane.Options.AutoReload = reload.Checked;
        SaveOrShowError();
        pane.ApplyOptions();
        RefreshSidebar();
    }
    private void OpenExtensionMenu(Control button, Addon addon)
    {
        var menu = new ContextMenuStrip { Renderer = palette.Renderer(), ForeColor = palette.Ink, BackColor = palette.Surface };
        if (!addon.Removing)
        {
            menu.Items.Add(addon.Enabled ? "Desativar nas duas contas" : "Ativar nas duas contas", null,
                async (_, __) => await EditAsync(() => { addon.Enabled = !addon.Enabled; store.Save(); }));
            menu.Items.Add("Remover do painel", null, async (_, __) =>
                await EditAsync(() => { addon.Removing = true; store.Save(); }));
        }
        else menu.Items.Add("Concluir remoção", null, async (_, __) => await EditAsync(() => { }));
        menu.Closed += (_, __) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(button, new Point(0, button.Height));
    }
    private void Import()
    {
        using var dialog = new OpenFileDialog { Title = "Adicionar extensão às duas contas", Filter = "ZIP ou manifesto da extensão|*.zip;manifest.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        catalog.ImportSelection(dialog.FileName, description => MessageBox.Show(this,
            "Ativar nas duas contas?\n\n" + description,
            "Adicionar extensão", MessageBoxButtons.YesNo) == DialogResult.Yes);
    }

    private async Task EditAsync(Action edit)
    {
        if (editing) return;
        editing = true;
        try
        {
            edit();
            RefreshSidebar();
            await Task.WhenAll(accounts.Select(a => a.SyncExtensionsAsync()));
        }
        catch (Exception e) { if (!IsDisposed) MessageBox.Show(this, e.Message, "Extensões"); }
        finally { editing = false; RefreshSidebar(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) notifier.Dispose();
        base.Dispose(disposing);
    }
}
