using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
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
    private readonly ToolStripButton[] countButtons = new ToolStripButton[Preferences.MaxAccounts];
    private readonly ToolStripButton layoutButton = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0) };
    private WebView2 sidebarView;
    private bool sidebarReady;
    private object wishlistData;
    private DateTime wishlistFetchedAt = DateTime.MinValue;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private Appearance palette;
    private readonly Panel sidebar = new Panel { Width = 315, Dock = DockStyle.Left, Padding = Padding.Empty };
    private readonly NotifyIcon notifier = new NotifyIcon { Icon = SystemIcons.Application, Text = "IdlePanel", Visible = true };
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private FormWindowState lastActiveWindowState = FormWindowState.Maximized;
    private bool allowExit;
    private bool trayHintShown;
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
        toolbar.Items.Add("☰  Sessões e monitor", null, (_, __) =>
        {
            sidebar.Visible = !sidebar.Visible;
            store.Data.Sidebar = sidebar.Visible;
            SaveOrShowError();
        });
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripLabel("Telas:"));
        for (int i = 0; i < Preferences.MaxAccounts; i++)
        {
            int count = i + 1;
            var btn = new ToolStripButton($"{count}T") { AutoToolTip = false, ToolTipText = $"Exibir {count} {(count == 1 ? "tela" : "telas")}", Padding = new Padding(3, 0, 3, 0) };
            btn.Click += async (_, __) => await SetScreenCountAsync(count);
            countButtons[i] = btn;
            toolbar.Items.Add(btn);
        }
        layoutButton.Click += (_, __) => ToggleLayoutMode();
        toolbar.Items.Add(layoutButton);

        accounts = Enumerable.Range(0, Preferences.MaxAccounts)
            .Select(i => new AccountPane(i, store, catalog, Notify, RefreshSidebar)).ToArray();
        RebuildGrid();
        Controls.Add(grid);
        Controls.Add(sidebar);
        Controls.Add(toolbar);
        sidebar.Visible = store.Data.Sidebar;
        SetupTrayMenu();
        ApplyAppearance();
        notifier.DoubleClick += (_, __) => RestoreFromTray();
        notifier.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
        Resize += (_, __) =>
        {
            if (WindowState != FormWindowState.Minimized) lastActiveWindowState = WindowState;
        };
        Shown += async (_, __) =>
        {
            try { catalog.InstallBundled(); }
            catch (Exception e) { MessageBox.Show(this, e.Message, "Extensão /hunt"); }
            var sidebarLoading = StartSidebarAsync();
            await Task.WhenAll(accounts.Take(store.Data.ScreenCount).Select(a => a.StartAsync()));
            if (!IsDisposed) { ready = true; RefreshSidebar(); }
            await sidebarLoading;
        };
    }

    internal async Task SetScreenCountAsync(int count)
    {
        if (count < 1 || count > Preferences.MaxAccounts) return;
        store.Data.ScreenCount = count;
        SaveOrShowError();
        RebuildGrid();
        UpdateToolbarState();
        if (IsHandleCreated)
            await Task.WhenAll(accounts.Take(count).Select(a => a.StartAsync()));
        RefreshSidebar();
    }

    internal void ToggleLayoutMode()
    {
        store.Data.LayoutMode = store.Data.LayoutMode == "cols" ? "grid" : "cols";
        SaveOrShowError();
        RebuildGrid();
        UpdateToolbarState();
        RefreshSidebar();
    }

    private void UpdateToolbarState()
    {
        int count = store.Data.ScreenCount;
        for (int i = 0; i < countButtons.Length; i++)
            if (countButtons[i] != null) countButtons[i].Checked = (i + 1) == count;
        layoutButton.Visible = count > 2;
        bool cols = store.Data.LayoutMode == "cols";
        layoutButton.Text = cols ? "▥ Colunas" : "⊞ Grade 2×2";
        layoutButton.ToolTipText = cols ? "Alternar para grade 2×2" : "Alternar para colunas lado a lado";
    }

    private void RebuildGrid()
    {
        int count = Math.Max(1, Math.Min(Preferences.MaxAccounts, store.Data.ScreenCount));
        bool useGrid = count >= 3 && store.Data.LayoutMode != "cols";
        int cols = count == 1 ? 1 : useGrid ? 2 : count;
        int rows = useGrid ? 2 : 1;

        grid.SuspendLayout();
        grid.Controls.Clear();
        grid.ColumnStyles.Clear();
        grid.RowStyles.Clear();
        grid.ColumnCount = cols;
        grid.RowCount = rows;
        for (int c = 0; c < cols; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
        for (int r = 0; r < rows; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

        for (int i = 0; i < accounts.Length; i++)
        {
            var pane = accounts[i];
            if (i < count)
            {
                pane.ActiveInGrid = true;
                int col = useGrid ? (i % 2) : i;
                int row = useGrid ? (i / 2) : 0;
                grid.Controls.Add(pane, col, row);
                grid.SetColumnSpan(pane, (useGrid && count == 3 && i == 2) ? 2 : 1);
            }
            else
            {
                pane.ActiveInGrid = false;
            }
        }
        grid.ResumeLayout(true);
        UpdateToolbarState();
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
        trayMenu.Renderer = palette.Renderer();
        trayMenu.BackColor = palette.Surface;
        trayMenu.ForeColor = palette.Ink;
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
        var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = palette.Rail };
        sidebarView = view;
        sidebar.Controls.Add(view);
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(store.Root, "Interface"));
            if (IsDisposed || view != sidebarView) return;
            await view.EnsureCoreWebView2Async(env);
            if (IsDisposed || view != sidebarView) return;
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                    e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    BeginInvoke(new Action(() => ShowSidebarRetry(view)));
            };
            core.WebMessageReceived += (_, e) =>
            {
                if (view != sidebarView) return;
                var message = json.Deserialize<SidebarAction>(e.WebMessageAsJson);
                if (message == null) return;
                BeginInvoke(new Action(() => { if (!IsDisposed && view == sidebarView) HandleSidebarAction(message); }));
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess && !IsDisposed && view == sidebarView)
                {
                    sidebarReady = true;
                    RefreshSidebar();
                    _ = EnsureWishlistAsync();
                }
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
        public int side { get; set; }
        public string kind { get; set; }
        public int itemId { get; set; }
        public int qty { get; set; }
        public bool autoBalls { get; set; }
        public int ballId { get; set; }
        public int minBalls { get; set; }
        public int buyBallsQty { get; set; }
        public bool autoPotions { get; set; }
        public int potionId { get; set; }
        public int minPotions { get; set; }
        public int buyPotionsQty { get; set; }
        public bool autoRevives { get; set; }
        public int reviveId { get; set; }
        public int minRevives { get; set; }
        public int buyRevivesQty { get; set; }
    }

    private async Task EnsureWishlistAsync(bool force = false)
    {
        if (!force && wishlistData != null && (DateTime.UtcNow - wishlistFetchedAt).TotalMinutes < 5) return;
        wishlistFetchedAt = DateTime.UtcNow;
        try
        {
            await Task.Run(() =>
            {
                using var wc = new WebClient { Encoding = Encoding.UTF8 };
                string raw = wc.DownloadString("https://pokeidleguide.io/api/wishlist");
                wishlistData = json.DeserializeObject(raw);
            });
            if (!IsDisposed) RefreshSidebar();
        }
        catch { }
    }

    private void HandleSidebarAction(SidebarAction m)
    {
        if (m.action == "ready")
        {
            sidebarReady = true;
            RefreshSidebar();
            _ = EnsureWishlistAsync();
            return;
        }
        if (m.action == "session" && int.TryParse(m.id, out int side) && side >= 0 && side < accounts.Length)
        { Configure(accounts[side]); return; }
        if (m.action == "buy" && m.side >= 0 && m.side < accounts.Length)
        { _ = accounts[m.side].BuyFromShopAsync(m.kind, m.itemId, m.qty); return; }
        if (m.action == "autobuy" && m.side >= 0 && m.side < accounts.Length)
        {
            var o = accounts[m.side].Options;
            o.AutoBuyBalls = m.autoBalls;
            if (m.ballId > 0) o.BallId = m.ballId;
            if (m.minBalls >= 0) o.MinBalls = m.minBalls;
            if (m.buyBallsQty > 0) o.BuyBallsQty = m.buyBallsQty;
            o.AutoBuyPotions = m.autoPotions;
            if (m.potionId > 0) o.PotionId = m.potionId;
            if (m.minPotions >= 0) o.MinPotions = m.minPotions;
            if (m.buyPotionsQty > 0) o.BuyPotionsQty = m.buyPotionsQty;
            o.AutoBuyRevives = m.autoRevives;
            if (m.reviveId > 0) o.ReviveId = m.reviveId;
            if (m.minRevives >= 0) o.MinRevives = m.minRevives;
            if (m.buyRevivesQty > 0) o.BuyRevivesQty = m.buyRevivesQty;
            SaveOrShowError();
            RefreshSidebar();
            return;
        }
        if (m.action == "refreshMarket")
        {
            _ = EnsureWishlistAsync(true);
            foreach (var pane in accounts.Take(store.Data.ScreenCount)) _ = pane.RefreshMarketAsync();
            return;
        }
        if (!ready || editing) return;
        switch (m.action)
        {
            case "import": _ = EditAsync(Import); break;
            case "screens":
                if (int.TryParse(m.id, out int sc)) _ = SetScreenCountAsync(sc);
                break;
            case "layout":
                ToggleLayoutMode();
                break;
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

    private string ExtensionErrors() => string.Join(Environment.NewLine, accounts.Take(store.Data.ScreenCount).Where(a => a.ExtensionError.Length > 0)
        .Select(a => a.Options.Name + ": " + a.ExtensionError));

    private void RefreshSidebar()
    {
        var view = sidebarView;
        if (!sidebarReady || IsDisposed || view == null || view.IsDisposed) return;
        int activeCount = Math.Max(1, Math.Min(Preferences.MaxAccounts, store.Data.ScreenCount));
        var state = new {
            theme = palette.Dark ? "dark" : "light",
            screenCount = activeCount,
            layoutMode = store.Data.LayoutMode,
            wishlist = wishlistData,
            accounts = accounts.Take(activeCount).Select(a => new {
                name = a.Options.Name,
                reload = a.Options.AutoReload,
                options = a.Options,
                telemetry = a.Telemetry
            }).ToArray(),
            addons = store.Data.Addons.Select(a => new { id = a.Key.ToString(), name = a.Name, enabled = a.Enabled,
                disabled = !ready || editing, error = a.Removing,
                hint = a.Removing ? "Removendo" : a.Enabled ? "Ativa em todas as sessões" : "Desativada" }).ToArray(),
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
            menu.Items.Add(addon.Enabled ? "Desativar nas contas" : "Ativar nas contas", null,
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
        using var dialog = new OpenFileDialog { Title = "Adicionar extensão às contas", Filter = "ZIP ou manifesto da extensão|*.zip;manifest.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        catalog.ImportSelection(dialog.FileName, description => MessageBox.Show(this,
            "Ativar em todas as contas?\n\n" + description,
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

    private void SetupTrayMenu()
    {
        var openItem = new ToolStripMenuItem("Abrir IdlePanel", null, (_, __) => RestoreFromTray())
        {
            Font = new Font(Font, FontStyle.Bold)
        };
        var reloadAllItem = new ToolStripMenuItem("Recarregar todas as telas", null, async (_, __) =>
        {
            await Task.WhenAll(accounts.Take(store.Data.ScreenCount).Select(a => a.ReloadAsync()));
        });
        var exitItem = new ToolStripMenuItem("Sair completamente", null, (_, __) => ExitApplication());
        trayMenu.Items.AddRange(new ToolStripItem[] { openItem, reloadAllItem, new ToolStripSeparator(), exitItem });
        notifier.ContextMenuStrip = trayMenu;
    }

    private void MinimizeToTray()
    {
        if (WindowState != FormWindowState.Minimized) lastActiveWindowState = WindowState;
        ShowInTaskbar = false;
        Hide();
        if (!trayHintShown)
        {
            trayHintShown = true;
            notifier.ShowBalloonTip(3500, "IdlePanel em segundo plano",
                "Suas contas continuam rodando 100% na bandeja do Windows. Clique no ícone para voltar ou botão direito → Sair.",
                ToolTipIcon.Info);
        }
    }

    internal void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = lastActiveWindowState == FormWindowState.Minimized ? FormWindowState.Maximized : lastActiveWindowState;
        Activate();
        BringToFront();
    }

    internal void ForceExit()
    {
        allowExit = true;
        notifier.Visible = false;
        Close();
    }

    private void ExitApplication() => ForceExit();

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!allowExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            MinimizeToTray();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            trayMenu.Dispose();
            notifier.Dispose();
        }
        base.Dispose(disposing);
    }
}
