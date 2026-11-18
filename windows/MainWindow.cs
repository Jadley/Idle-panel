using System;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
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
    private WebView2 sidebarView;
    private bool sidebarReady;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private Appearance palette;
    private readonly Panel sidebar = new Panel { Width = 220, Dock = DockStyle.Left, Padding = Padding.Empty };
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
            var sidebarLoading = StartSidebarAsync();
            await Task.WhenAll(accounts.Select(a => a.StartAsync()));
            if (!IsDisposed) { ready = true; RefreshSidebar(); }
            await sidebarLoading;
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
        ForeColor = toolbar.ForeColor = palette.Ink;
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
    private async Task StartSidebarAsync()
    {
        sidebarReady = false;
        while (sidebar.Controls.Count > 0) sidebar.Controls[0].Dispose();
        var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = palette.Rail,
            CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = Path.Combine(store.Root, "Interface") } };
        sidebarView = view;
        sidebar.Controls.Add(view);
        try
        {
            await view.EnsureCoreWebView2Async();
            if (IsDisposed || view != sidebarView) return;
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != "about:blank";
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                    e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    BeginInvoke(new Action(() => ShowSidebarRetry(view)));
            };
            core.WebMessageReceived += (_, e) =>
            {
                if (e.Source != "about:blank" || view != sidebarView) return;
                var message = json.Deserialize<SidebarAction>(e.WebMessageAsJson);
                if (message == null) return;
                BeginInvoke(new Action(() => { if (!IsDisposed && view == sidebarView) HandleSidebarAction(message); }));
            };
            using var asset = typeof(MainWindow).Assembly.GetManifestResourceStream("sidebar.html");
            using var reader = new StreamReader(asset);
            core.NavigateToString(reader.ReadToEnd());
        }
        catch (Exception) { ShowSidebarRetry(view); }
    }

    private void ShowSidebarRetry(WebView2 view)
    {
        if (IsDisposed || view != sidebarView) return;
        sidebarReady = false;
        sidebarView = null;
        view.Dispose();
        var retry = new Button { Text = "Reabrir barra lateral", Dock = DockStyle.Top, Height = 38 };
        palette.StyleButton(retry);
        retry.Click += async (_, __) => await StartSidebarAsync();
        sidebar.Controls.Add(retry);
    }

    private sealed class SidebarAction
    {
        public string action { get; set; }
        public string id { get; set; }
        public int y { get; set; }
    }

    private void HandleSidebarAction(SidebarAction m)
    {
        if (m.action == "ready") { sidebarReady = true; RefreshSidebar(); return; }
        if (m.action == "session" && int.TryParse(m.id, out int side) && side >= 0 && side < accounts.Length)
        { Configure(accounts[side]); return; }
        if (!ready || editing) return;
        switch (m.action)
        {
            case "import": _ = EditAsync(Import); break;
            case "extension":
                if (Guid.TryParse(m.id, out var key) && store.Data.Addons.FirstOrDefault(a => a.Key == key) is Addon addon)
                    OpenExtensionMenu(addon, m.y);
                break;
            case "retry":
                string errors = ExtensionErrors();
                if (errors.Length > 0 && MessageBox.Show(this, errors + "\n\nTentar novamente?", "Extensões", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    _ = EditAsync(() => { });
                break;
        }
    }

    private string ExtensionErrors() => string.Join(Environment.NewLine, accounts.Where(a => a.ExtensionError.Length > 0)
        .Select(a => a.Options.Name + ": " + a.ExtensionError));

    private void RefreshSidebar()
    {
        var view = sidebarView;
        if (!sidebarReady || IsDisposed || view == null || view.IsDisposed) return;
        var state = new {
            theme = palette.Dark ? "dark" : "light",
            accounts = accounts.Select(a => new { name = a.Options.Name, reload = a.Options.AutoReload }).ToArray(),
            addons = store.Data.Addons.Select(a => new { id = a.Key.ToString(), name = a.Name, enabled = a.Enabled,
                disabled = !ready || editing, error = a.Removing,
                hint = a.Removing ? "Removendo" : a.Enabled ? "Ativa nas duas sessões" : "Desativada" }).ToArray(),
            available = true, canAdd = ready && !editing, note = "", errors = ready && !editing && ExtensionErrors().Length > 0
        };
        try { view.CoreWebView2.PostWebMessageAsJson(json.Serialize(state)); }
        catch (InvalidOperationException) { ShowSidebarRetry(view); }
        catch (System.Runtime.InteropServices.COMException) { ShowSidebarRetry(view); }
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
    private void OpenExtensionMenu(Addon addon, int y)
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
        menu.Show(sidebar, new Point(12, Math.Min(sidebar.Height, Math.Max(0, y) * sidebar.DeviceDpi / 96)));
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
