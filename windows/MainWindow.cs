using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PainelPokeIdle;

internal sealed class MainWindow : Form
{
    private readonly LocalStore store;
    private readonly ExtensionCatalog catalog;
    private readonly LivesManager lives;
    private readonly AutoUpdater updater;
    private readonly AccountPane[] accounts;
    private readonly ToolStrip toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, AutoSize = false, Height = 38, Padding = new Padding(8, 4, 8, 4) };
    private readonly ToolStripDropDownButton themeMenu = new ToolStripDropDownButton
    {
        Alignment = ToolStripItemAlignment.Right,
        ShowDropDownArrow = false,
        AutoToolTip = false,
        AutoSize = false,
        Size = new Size(34, 28),
        DisplayStyle = ToolStripItemDisplayStyle.Text,
        Font = Appearance.Symbols
    };
    private readonly ToolStripLabel ramLabel = new ToolStripLabel { Alignment = ToolStripItemAlignment.Right, Padding = new Padding(4, 0, 6, 0) };
    private readonly TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(4) };
    private readonly ToolStripButton[] countButtons = new ToolStripButton[Preferences.MaxAccounts];
    private readonly ToolStripButton accountsButton = new ToolStripButton("Contas") { AutoToolTip = false, ToolTipText = "Escolher quais contas aparecem nas telas" };
    private readonly ToolStripButton layoutButton = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0) };
    private readonly ToolStripButton zoomButton = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0) };
    private readonly ToolStripButton ultraButton = new ToolStripButton { Text = "⚡ ULTRA", DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0), ToolTipText = "Modo ULTRA Economia em todas as contas" };
    private readonly ToolStripButton motionButton = new ToolStripButton { Text = "🎬 Menos anim.", DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0), ToolTipText = "Cortar animações contínuas para economizar CPU/GPU" };
    private readonly ToolStripButton echoButton = new ToolStripButton { Text = "🪞 Eco", DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0), ToolTipText = "Repetir cliques reais de uma conta nas outras (bloqueado em áreas de Orbs/Carteira)" };
    private readonly ToolStripButton livesButton = new ToolStripButton { Text = "📺 Lives", DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0), ToolTipText = "Abrir Central de Lives Twitch & Kick" };
    private readonly ToolStripButton updateButton = new ToolStripButton { Alignment = ToolStripItemAlignment.Right, Text = "🔄 Update", DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 0, 4, 0), ToolTipText = "Verificar e instalar atualizações direto do GitHub" };

    private readonly Timer echoTimer = new Timer { Interval = 260 };
    private readonly Timer memoryTimer = new Timer { Interval = 5000 };
    private readonly Timer sidebarRefreshTimer = new Timer { Interval = 100 };
    private bool samplingMemory;
    private WebView2 sidebarView;
    private bool sidebarReady;
    private object wishlistData;
    private DateTime wishlistFetchedAt = DateTime.MinValue;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
    private Appearance palette;
    private readonly Panel sidebar = new Panel { Width = 330, Dock = DockStyle.Left, Padding = Padding.Empty };
    private readonly NotifyIcon notifier = new NotifyIcon { Icon = SystemIcons.Application, Text = "IdlePanel", Visible = true };
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private FormWindowState lastActiveWindowState = FormWindowState.Maximized;
    private bool allowExit;
    private bool trayHintShown;
    private bool echoEnabled;
    private bool echoBusy;
    private long memoryMb;
    private string requestedSidebarTab = "";
    private bool wishlistLoading;
    private bool editing;
    private bool ready;

    public MainWindow(LocalStore store)
    {
        this.store = store;
        catalog = new ExtensionCatalog(store);
        lives = new LivesManager(store, RefreshSidebar);
        updater = new AutoUpdater(() =>
        {
            if (IsDisposed) return;
            if (InvokeRequired) BeginInvoke(new Action(OnUpdaterStateChanged));
            else OnUpdaterStateChanged();
        }, ForceExit);
        Text = "IdlePanel";
        KeyPreview = true;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        notifier.Icon = Icon;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1420, 840);
        MinimumSize = new Size(780, 440);
        WindowState = FormWindowState.Maximized;
        Font = SystemFonts.MessageBoxFont;

        foreach (var pair in new[] { ("system", "Sistema"), ("light", "Claro"), ("dark", "Escuro") })
        {
            var item = themeMenu.DropDownItems.Add(pair.Item2, null, (_, __) => SelectAppearance(pair.Item1));
            item.Tag = pair.Item1;
            item.Font = Font;
        }
        updateButton.Click += async (_, __) => await updater.TriggerInteractiveAsync(this);
        toolbar.Items.Add(themeMenu);
        toolbar.Items.Add(updateButton);
        toolbar.Items.Add(ramLabel);

        toolbar.Items.Add("☰  Painel", null, (_, __) =>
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
        accountsButton.Click += (_, __) => OpenAccountMenu();
        toolbar.Items.Add(accountsButton);
        layoutButton.Click += (_, __) => CycleLayoutMode();
        toolbar.Items.Add(layoutButton);

        zoomButton.Click += (_, __) => OpenZoomMenu();
        toolbar.Items.Add(zoomButton);

        toolbar.Items.Add(new ToolStripSeparator());
        ultraButton.Click += async (_, __) => await SetUltraAsync(!store.Data.Ultra);
        motionButton.Click += async (_, __) => await SetReduceMotionAsync(!store.Data.ReduceMotion);
        echoButton.Click += async (_, __) => await SetEchoAsync(!echoEnabled);
        livesButton.Click += (_, __) =>
        {
            if (!sidebar.Visible)
            {
                sidebar.Visible = true;
                store.Data.Sidebar = true;
                SaveOrShowError();
            }
            requestedSidebarTab = "lives";
            RefreshSidebar();
        };
        toolbar.Items.Add(ultraButton);
        toolbar.Items.Add(motionButton);
        toolbar.Items.Add(echoButton);
        toolbar.Items.Add(livesButton);

        accounts = Enumerable.Range(0, Preferences.MaxAccounts)
            .Select(i => new AccountPane(i, store, catalog, Notify, RefreshSidebar, ToggleFocusAccount, lives.UpdateOfficialStreamers))
            .ToArray();
        RebuildGrid();
        ApplyCurrentZoomToPanes();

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
            if (WindowState != FormWindowState.Minimized)
            {
                lastActiveWindowState = WindowState;
                RefreshSidebar();
            }
        };
        sidebar.VisibleChanged += (_, __) => RefreshSidebar();

        echoTimer.Tick += async (_, __) => await PumpEchoClicksAsync();
        sidebarRefreshTimer.Tick += (_, __) =>
        {
            sidebarRefreshTimer.Stop();
            PublishSidebar();
        };
        memoryTimer.Tick += async (_, __) => await UpdateMemoryUsageAsync();
        memoryTimer.Start();

        Shown += async (_, __) =>
        {
            try { catalog.InstallBundled(); }
            catch (Exception e) { MessageBox.Show(this, e.Message, "Extensões embutidas"); }
            var sidebarLoading = StartSidebarAsync();
            await Task.WhenAll(ActiveAccounts().Select(a => a.StartAsync()));
            lives.Start();
            if (!IsDisposed) { ready = true; OnUpdaterStateChanged(); }
            await sidebarLoading;
            _ = UpdateMemoryUsageAsync();
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                if (!IsDisposed) BeginInvoke(new Action(() => _ = updater.CheckForUpdatesAsync(manual: false)));
            });
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11)
        {
            ToggleFullscreen();
            return true;
        }
        if ((keyData & Keys.Control) == Keys.Control)
        {
            Keys bare = keyData & ~Keys.Control & ~Keys.Shift;
            if (bare == Keys.Oemplus || bare == Keys.Add) { StepZoom(1); return true; }
            if (bare == Keys.OemMinus || bare == Keys.Subtract) { StepZoom(-1); return true; }
            if (bare == Keys.D0 || bare == Keys.NumPad0) { SetZoom(1.0); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ToggleFullscreen()
    {
        if (FormBorderStyle == FormBorderStyle.None)
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.FromControl(this).Bounds;
        }
    }

    private async Task UpdateMemoryUsageAsync()
    {
        if (samplingMemory || IsDisposed || !Visible || WindowState == FormWindowState.Minimized) return;
        samplingMemory = true;
        try
        {
            var environments = accounts.Select(pane => pane.BrowserEnvironment)
                .Concat(lives.BrowserEnvironments)
                .Append(sidebarView?.CoreWebView2?.Environment)
                .Where(env => env != null)
                .GroupBy(env => env.UserDataFolder, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First());
            var processIds = new HashSet<int>();
            foreach (var environment in environments)
            {
                try
                {
                    foreach (var process in environment.GetProcessInfos()) processIds.Add(process.ProcessId);
                }
                catch (InvalidOperationException) { }
                catch (System.Runtime.InteropServices.COMException) { }
            }
            long mb = await Task.Run(() =>
            {
                using var host = Process.GetCurrentProcess();
                long bytes = host.WorkingSet64;
                foreach (int id in processIds)
                {
                    try
                    {
                        using var process = Process.GetProcessById(id);
                        bytes += process.WorkingSet64;
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
                return Math.Max(1, bytes / (1024 * 1024));
            });
            if (IsDisposed || mb == memoryMb) return;
            memoryMb = mb;
            ramLabel.Text = $"RAM {mb} MB";
            RefreshSidebar();
        }
        catch (InvalidOperationException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        finally { samplingMemory = false; }
    }

    internal async Task SetScreenCountAsync(int count)
    {
        if (count < 1 || count > Preferences.MaxAccounts) return;
        store.Data.ScreenCount = count;
        if (store.Data.LayoutMode == "focus" && (count == 1 || !store.Data.ActiveAccountIndices().Contains(store.Data.FocusedIndex)))
        {
            store.Data.LayoutMode = store.Data.LayoutBeforeFocus;
            store.Data.FocusedIndex = -1;
            store.Data.Zoom = store.Data.ZoomOutsideFocus;
        }
        await UpdateVisibleAccountsAsync();
    }

    private IEnumerable<AccountPane> ActiveAccounts() => store.Data.ActiveAccountIndices().Select(i => accounts[i]);

    private void OpenAccountMenu()
    {
        var selected = store.Data.ActiveAccountIndices();
        if (selected.Length > 2) return;
        var menu = new ContextMenuStrip { Renderer = palette.Renderer(), BackColor = palette.Surface, ForeColor = palette.Ink };
        for (int screen = 0; screen < selected.Length; screen++)
        {
            int position = screen;
            int current = selected[screen];
            var options = menu.Items;
            if (selected.Length == 2)
            {
                var heading = new ToolStripMenuItem($"Tela {screen + 1} · {accounts[current].Options.Name}");
                menu.Items.Add(heading);
                options = heading.DropDownItems;
            }
            foreach (var pane in accounts)
            {
                int profile = pane.Options.ProfileSlot;
                var item = new ToolStripMenuItem($"{pane.DisplayIndex + 1} · {pane.Options.Name}") { Checked = pane.DisplayIndex == current };
                item.Click += async (_, __) => await SetVisibleAccountAsync(position, profile);
                options.Add(item);
            }
        }
        menu.Closed += (_, __) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(toolbar, new Point(accountsButton.Bounds.Left, accountsButton.Bounds.Bottom));
    }

    internal async Task SetVisibleAccountAsync(int screen, int profile)
    {
        if (store.Data.SetVisibleAccount(screen, profile)) await UpdateVisibleAccountsAsync();
    }

    private async Task UpdateVisibleAccountsAsync()
    {
        SaveOrShowError();
        RebuildGrid();
        ApplyCurrentZoomToPanes();
        RefreshSidebar();
        if (IsHandleCreated)
        {
            await Task.WhenAll(ActiveAccounts().Select(a => a.StartAsync()));
            await Task.WhenAll(ActiveAccounts().Select(a => a.SetEchoEnabledAsync(echoEnabled)));
            await lives.SyncAccountsAsync();
        }
        RefreshSidebar();
    }

    internal void ToggleFocusAccount(int accountIndex)
    {
        if (!store.Data.ActiveAccountIndices().Contains(accountIndex)) return;
        if (store.Data.LayoutMode == "focus" && store.Data.FocusedIndex == accountIndex)
        {
            store.Data.LayoutMode = store.Data.LayoutBeforeFocus == "cols" ? "cols" : "grid";
            store.Data.FocusedIndex = -1;
            store.Data.Zoom = store.Data.ZoomOutsideFocus;
        }
        else
        {
            if (store.Data.LayoutMode != "focus")
            {
                store.Data.LayoutBeforeFocus = store.Data.LayoutMode == "cols" ? "cols" : "grid";
                store.Data.ZoomOutsideFocus = store.Data.Zoom;
                store.Data.Zoom = 1.0;
            }
            store.Data.LayoutMode = "focus";
            store.Data.FocusedIndex = accountIndex;
        }
        SaveOrShowError();
        RebuildGrid();
        ApplyCurrentZoomToPanes();
        foreach (var p in accounts) p.ApplyOptions();
        RefreshSidebar();
    }

    internal void CycleLayoutMode()
    {
        int count = store.Data.ScreenCount;
        if (store.Data.LayoutMode == "focus")
        {
            store.Data.LayoutMode = store.Data.LayoutBeforeFocus == "cols" ? "cols" : "grid";
            store.Data.FocusedIndex = -1;
            store.Data.Zoom = store.Data.ZoomOutsideFocus;
        }
        else if (count == 2)
        {
            store.Data.StackedTwo = !store.Data.StackedTwo;
        }
        else
        {
            store.Data.LayoutMode = store.Data.LayoutMode == "cols" ? "grid" : "cols";
            store.Data.LayoutBeforeFocus = store.Data.LayoutMode;
        }
        SaveOrShowError();
        RebuildGrid();
        ApplyCurrentZoomToPanes();
        foreach (var p in accounts) p.ApplyOptions();
        RefreshSidebar();
    }

    private void SetZoom(double level)
    {
        store.Data.Zoom = Preferences.ClosestZoom(level);
        if (store.Data.LayoutMode != "focus") store.Data.ZoomOutsideFocus = store.Data.Zoom;
        SaveOrShowError();
        ApplyCurrentZoomToPanes();
        UpdateToolbarState();
        RefreshSidebar();
    }

    private void StepZoom(int dir)
    {
        double cur = store.Data.Zoom;
        double next = dir > 0
            ? Preferences.ZoomLevels.FirstOrDefault(z => z > cur + 0.001)
            : Preferences.ZoomLevels.Reverse().FirstOrDefault(z => z < cur - 0.001);
        if (next <= 0) next = dir > 0 ? Preferences.ZoomLevels.Last() : Preferences.ZoomLevels.First();
        SetZoom(next);
    }

    private void ApplyCurrentZoomToPanes()
    {
        double z = store.Data.Zoom;
        foreach (var pane in accounts) pane.ApplyZoom(z);
    }

    private void OpenZoomMenu()
    {
        var menu = new ContextMenuStrip { Renderer = palette.Renderer(), ForeColor = palette.Ink, BackColor = palette.Surface };
        foreach (double level in Preferences.ZoomLevels)
        {
            double captured = level;
            var item = new ToolStripMenuItem($"{Math.Round(level * 100)}%")
            {
                Checked = Math.Abs(level - store.Data.Zoom) < 0.005
            };
            item.Click += (_, __) => SetZoom(captured);
            menu.Items.Add(item);
        }
        menu.Closed += (_, __) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(toolbar, new Point(zoomButton.Bounds.Left, zoomButton.Bounds.Bottom));
    }

    private async Task SetUltraAsync(bool on)
    {
        store.Data.Ultra = on;
        SaveOrShowError();
        UpdateToolbarState();
        await Task.WhenAll(accounts.Where(a => a.IsStarted).Select(a => a.ApplyUltraAsync(on)));
        RefreshSidebar();
    }

    private async Task SetReduceMotionAsync(bool reduce)
    {
        store.Data.ReduceMotion = reduce;
        SaveOrShowError();
        UpdateToolbarState();
        await Task.WhenAll(accounts.Where(a => a.IsStarted).Select(a => a.ApplyReduceMotionAsync(reduce)));
        RefreshSidebar();
    }

    private async Task SetEchoAsync(bool on)
    {
        echoEnabled = on;
        if (on) echoTimer.Start();
        else echoTimer.Stop();
        UpdateToolbarState();
        await Task.WhenAll(accounts.Where(a => a.IsStarted).Select(a => a.SetEchoEnabledAsync(on)));
        RefreshSidebar();
    }

    private async Task PumpEchoClicksAsync()
    {
        if (!echoEnabled || echoBusy || IsDisposed) return;
        echoBusy = true;
        try
        {
            var visible = ActiveAccounts().ToArray();
            foreach (var source in visible.Where(pane => pane.ActiveInGrid && !pane.Options.Off))
            {
                var clicks = await source.DrainEchoClicksAsync();
                if (!source.ActiveInGrid || source.Options.Off || clicks.Length == 0) continue;
                foreach (var click in clicks)
                {
                    var targets = visible.Where(pane => pane != source && pane.ActiveInGrid && !pane.Options.Off)
                        .Select(pane => pane.ReplayEchoClickAsync(click));
                    await Task.WhenAll(targets);
                }
            }
        }
        catch { }
        finally { echoBusy = false; }
    }

    private async Task SwapAccountsAsync(int a, int b)
    {
        if (a < 0 || b < 0 || a >= accounts.Length || b >= accounts.Length || a == b) return;
        if (store.Data.ScreenCount == 2 && store.Data.DualViewProfiles?.Length > 0)
        {
            var selected = store.Data.ActiveAccountIndices();
            if (selected.Contains(a) && selected.Contains(b))
                await SetVisibleAccountAsync(Array.IndexOf(selected, a), accounts[b].Options.ProfileSlot);
            return;
        }
        (store.Data.Accounts[a], store.Data.Accounts[b]) = (store.Data.Accounts[b], store.Data.Accounts[a]);
        (accounts[a], accounts[b]) = (accounts[b], accounts[a]);
        if (store.Data.FocusedIndex == a) store.Data.FocusedIndex = b;
        else if (store.Data.FocusedIndex == b) store.Data.FocusedIndex = a;

        for (int i = 0; i < accounts.Length; i++) accounts[i].UpdateSlotIndex(i);
        await UpdateVisibleAccountsAsync();
    }

    private void UpdateToolbarState()
    {
        int count = store.Data.ScreenCount;
        accountsButton.Visible = count <= 2;
        for (int i = 0; i < countButtons.Length; i++)
            if (countButtons[i] != null) countButtons[i].Checked = (i + 1) == count;

        if (store.Data.LayoutMode == "focus")
        {
            layoutButton.Visible = true;
            layoutButton.Checked = true;
            layoutButton.Text = $"⛶ Foco 0{store.Data.FocusedIndex + 1} (Voltar)";
            layoutButton.ToolTipText = "Sair da conta ampliada e voltar ao layout anterior";
        }
        else if (count == 2)
        {
            layoutButton.Visible = true;
            layoutButton.Checked = store.Data.StackedTwo;
            layoutButton.Text = store.Data.StackedTwo ? "⊟ Empilhadas" : "▥ Lado a lado";
            layoutButton.ToolTipText = "Alternar entre lado a lado e duas contas empilhadas";
        }
        else
        {
            layoutButton.Visible = count > 2;
            layoutButton.Checked = false;
            bool cols = store.Data.LayoutMode == "cols";
            layoutButton.Text = cols ? "▥ Colunas" : "⊞ Grade 2×2";
            layoutButton.ToolTipText = cols ? "Alternar para grade 2×2" : "Alternar para colunas lado a lado";
        }

        zoomButton.Text = $"🔍 {Math.Round(store.Data.Zoom * 100)}%";
        zoomButton.ToolTipText = "Ajustar zoom das telas (Ctrl+ / Ctrl- / Ctrl+0)";
        ultraButton.Checked = store.Data.Ultra;
        motionButton.Checked = store.Data.ReduceMotion;
        echoButton.Checked = echoEnabled;
    }

    private void RebuildGrid()
    {
        var active = store.Data.ActiveAccountIndices();
        int count = active.Length;
        bool isFocus = store.Data.LayoutMode == "focus" && active.Contains(store.Data.FocusedIndex);
        bool isStackedTwo = !isFocus && count == 2 && store.Data.StackedTwo;
        bool useGrid = !isFocus && count >= 3 && store.Data.LayoutMode != "cols";

        int cols = isFocus ? 1 : isStackedTwo ? 1 : (count == 1 ? 1 : useGrid ? 2 : count);
        int rows = isFocus ? 1 : isStackedTwo ? 2 : (useGrid ? 2 : 1);

        grid.SuspendLayout();
        grid.Controls.Clear();
        grid.ColumnStyles.Clear();
        grid.RowStyles.Clear();
        grid.ColumnCount = cols;
        grid.RowCount = rows;
        for (int c = 0; c < cols; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
        for (int r = 0; r < rows; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

        for (int i = 0; i < accounts.Length; i++)
            accounts[i].ActiveInGrid = active.Contains(i);

        for (int position = 0; position < count; position++)
        {
            int i = active[position];
            var pane = accounts[i];

            if (isFocus)
            {
                if (i == store.Data.FocusedIndex)
                {
                    pane.Visible = true;
                    grid.Controls.Add(pane, 0, 0);
                    grid.SetColumnSpan(pane, 1);
                }
                else
                {
                    pane.Visible = false; // Continua rodando em background (ActiveInGrid == true)
                }
            }
            else if (isStackedTwo)
            {
                pane.Visible = true;
                grid.Controls.Add(pane, 0, position);
                grid.SetColumnSpan(pane, 1);
            }
            else
            {
                pane.Visible = true;
                int col = useGrid ? (position % 2) : position;
                int row = useGrid ? (position / 2) : 0;
                grid.Controls.Add(pane, col, row);
                grid.SetColumnSpan(pane, (useGrid && count == 3 && position == 2) ? 2 : 1);
            }
        }
        grid.ResumeLayout(true);
        UpdateToolbarState();
    }

    private void OnUpdaterStateChanged()
    {
        if (IsDisposed) return;
        if (updater.Downloading)
        {
            updateButton.Text = "⏳ Atualizando…";
            updateButton.Checked = true;
        }
        else if (updater.Checking)
        {
            updateButton.Text = "🔄 Checando…";
            updateButton.Checked = false;
        }
        else if (updater.UpdateAvailable)
        {
            updateButton.Text = $"⬆️ Update ({updater.LatestLabel})";
            updateButton.Checked = true;
        }
        else
        {
            updateButton.Text = $"🔄 v{updater.CurrentVersion}";
            updateButton.Checked = false;
        }
        updateButton.ToolTipText = updater.StatusText + " · Clique para verificar/atualizar pelo GitHub";
        RefreshSidebar();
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
        ramLabel.ForeColor = palette.Muted;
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
        lives.ApplyAppearance(palette);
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
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != "about:blank";
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                    e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    BeginInvoke(new Action(() => ShowSidebarRetry(view)));
            };
            core.WebMessageReceived += (_, e) =>
            {
                if (view != sidebarView || e.Source != "about:blank") return;
                SidebarAction message;
                try { message = json.Deserialize<SidebarAction>(e.WebMessageAsJson); }
                catch (ArgumentException) { return; }
                catch (InvalidOperationException) { return; }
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
        public int targetSide { get; set; }
        public double zoom { get; set; }
        public string kind { get; set; }
        public int itemId { get; set; }
        public int qty { get; set; }

        // Recompra Inteligente
        public bool autoBalls { get; set; }
        public int ballId { get; set; }
        public int minBalls { get; set; }
        public int keepBalls { get; set; }
        public bool autoPotions { get; set; }
        public int potionId { get; set; }
        public int minPotions { get; set; }
        public int keepPotions { get; set; }
        public bool potionFirst { get; set; }
        public bool autoRevives { get; set; }
        public int reviveId { get; set; }
        public int minRevives { get; set; }
        public int keepRevives { get; set; }
        public long goldFloor { get; set; }

        // Lives Twitch & Kick
        public bool enabled { get; set; }
        public bool claimChest { get; set; }
        public string site { get; set; }
        public string channel { get; set; }
        public string channelId { get; set; }
        public string rewardId { get; set; }
        public string title { get; set; }
        public string prompt { get; set; }
        public int cost { get; set; }
        public string autoRedeemTwitch { get; set; }
        public string autoRedeemKick { get; set; }
        public string[] twitchChoices { get; set; }
        public string[] kickChoices { get; set; }
        public string extraTwitch { get; set; }
        public string extraKick { get; set; }
    }

    private async Task EnsureWishlistAsync(bool force = false)
    {
        if (wishlistLoading || (!force && wishlistData != null && (DateTime.UtcNow - wishlistFetchedAt).TotalMinutes < 5)) return;
        wishlistLoading = true;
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
        finally { wishlistLoading = false; }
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

        switch (m.action)
        {
            case "focus":
                if (int.TryParse(m.id, out int fIdx)) ToggleFocusAccount(fIdx);
                return;
            case "stack":
                store.Data.StackedTwo = !store.Data.StackedTwo;
                SaveOrShowError();
                RebuildGrid();
                RefreshSidebar();
                return;
            case "zoom":
                if (m.zoom > 0) SetZoom(m.zoom);
                return;
            case "ultra":
                _ = SetUltraAsync(!store.Data.Ultra);
                return;
            case "motion":
                _ = SetReduceMotionAsync(!store.Data.ReduceMotion);
                return;
            case "echo":
                _ = SetEchoAsync(!echoEnabled);
                return;
            case "updateCheck":
                _ = updater.CheckForUpdatesAsync(manual: true);
                return;
            case "updateNow":
                BeginInvoke(new Action(async () => await updater.TriggerInteractiveAsync(this)));
                return;
            case "mute":
                if (m.side >= 0 && m.side < accounts.Length) accounts[m.side].ToggleMute();
                return;
            case "power":
                if (m.side >= 0 && m.side < accounts.Length)
                {
                    int pSide = m.side;
                    BeginInvoke(new Action(async () =>
                    {
                        await accounts[pSide].SetOffAsync(!accounts[pSide].Options.Off);
                        await lives.SyncAccountsAsync();
                    }));
                }
                return;
            case "swap":
                _ = SwapAccountsAsync(m.side, m.targetSide);
                return;
            case "reloadAccount":
                if (m.side >= 0 && m.side < accounts.Length) _ = accounts[m.side].ReloadAsync();
                return;
            case "buy":
                if (m.side >= 0 && m.side < accounts.Length)
                    _ = accounts[m.side].BuyFromShopAsync(m.kind, m.itemId, m.qty);
                return;
            case "autobuy":
                if (m.side >= 0 && m.side < accounts.Length)
                {
                    var o = accounts[m.side].Options;
                    o.AutoBuyBalls = m.autoBalls;
                    if (m.ballId > 0) o.BallId = m.ballId;
                    if (m.minBalls >= 0) o.MinBalls = m.minBalls;
                    if (m.keepBalls >= 0) o.KeepBalls = Math.Max(o.MinBalls, m.keepBalls);

                    o.AutoBuyPotions = m.autoPotions;
                    o.PotionId = m.potionId >= 0 ? m.potionId : 0;
                    if (m.minPotions >= 0) o.MinPotions = m.minPotions;
                    if (m.keepPotions >= 0) o.KeepPotions = Math.Max(o.MinPotions, m.keepPotions);
                    o.PotionFirst = m.potionFirst;

                    o.AutoBuyRevives = m.autoRevives;
                    if (m.reviveId > 0) o.ReviveId = m.reviveId;
                    if (m.minRevives >= 0) o.MinRevives = m.minRevives;
                    if (m.keepRevives >= 0) o.KeepRevives = Math.Max(o.MinRevives, m.keepRevives);

                    o.GoldFloor = Math.Max(0, m.goldFloor);
                    SaveOrShowError();
                    accounts[m.side].ApplyOptions();
                    RefreshSidebar();
                }
                return;
            case "refreshMarket":
                _ = EnsureWishlistAsync(true);
                foreach (var pane in ActiveAccounts()) _ = pane.RefreshMarketAsync();
                return;
            case "livesToggleAccount":
                if (m.side >= 0 && m.side < accounts.Length)
                {
                    accounts[m.side].Options.LivesEnabled = m.enabled;
                    SaveOrShowError();
                    accounts[m.side].ApplyOptions();
                    _ = lives.SyncAccountsAsync();
                }
                return;
            case "livesOpenWindow":
                if (m.side >= 0 && m.side < accounts.Length)
                    _ = lives.ShowLivesWindowAsync(m.side, m.id);
                return;
            case "livesSaveConfig":
                store.Data.ClaimTwitchChest = m.claimChest;
                if (!string.IsNullOrWhiteSpace(m.extraTwitch))
                    store.Data.TwitchChannels = ParseChannelList(m.extraTwitch);
                if (!string.IsNullOrWhiteSpace(m.extraKick))
                    store.Data.KickChannels = ParseChannelList(m.extraKick);
                if (m.side >= 0 && m.side < accounts.Length)
                {
                    var lo = accounts[m.side].Options;
                    lo.AutoRedeemTwitch = m.autoRedeemTwitch ?? "";
                    lo.AutoRedeemKick = m.autoRedeemKick ?? "";
                    if (m.twitchChoices != null && m.twitchChoices.Length > 0) lo.TwitchSlotChoices = m.twitchChoices;
                    if (m.kickChoices != null && m.kickChoices.Length > 0) lo.KickSlotChoices = m.kickChoices;
                }
                SaveOrShowError();
                _ = lives.SyncAccountsAsync();
                return;
            case "livesRefreshPoints":
                if (m.side >= 0 && m.side < accounts.Length)
                    _ = lives.RefreshAccountPointsAsync(m.side);
                return;
            case "livesRedeem":
                if (m.side >= 0 && m.side < accounts.Length)
                {
                    BeginInvoke(new Action(async () =>
                    {
                        string res = await lives.RedeemManualAsync(m.side, m.site, m.channel, m.rewardId, m.cost, m.title, m.channelId, m.prompt);
                        if (res != "ok" && !IsDisposed)
                            MessageBox.Show(this, res, "Resgate de Pontos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }));
                }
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
                CycleLayoutMode();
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

    private static string[] ParseChannelList(string text)
    {
        var list = new List<string>();
        foreach (var raw in (text ?? "").Split(new[] { '\r', '\n', ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string c = LivesManager.NormalizeChannel(raw);
            if (!string.IsNullOrEmpty(c) && !list.Contains(c)) list.Add(c);
        }
        return list.ToArray();
    }

    private string ExtensionErrors() => string.Join(Environment.NewLine, ActiveAccounts().Where(a => a.ExtensionError.Length > 0)
        .Select(a => a.Options.Name + ": " + a.ExtensionError));

    private void RefreshSidebar()
    {
        if (CanRefreshSidebar() && !sidebarRefreshTimer.Enabled) sidebarRefreshTimer.Start();
    }

    private bool CanRefreshSidebar() =>
        sidebarReady && !IsDisposed && Visible && WindowState != FormWindowState.Minimized &&
        sidebar.Visible && sidebarView != null && !sidebarView.IsDisposed;

    private void PublishSidebar()
    {
        if (!CanRefreshSidebar()) return;
        var view = sidebarView;
        var active = store.Data.ActiveAccountIndices();
        var state = new
        {
            theme = palette.Dark ? "dark" : "light",
            screenCount = active.Length,
            layoutMode = store.Data.LayoutMode,
            stackedTwo = store.Data.StackedTwo,
            focusedIndex = store.Data.FocusedIndex,
            zoom = store.Data.Zoom,
            ultra = store.Data.Ultra,
            reduceMotion = store.Data.ReduceMotion,
            echo = echoEnabled,
            memoryMb,
            switchTab = requestedSidebarTab,
            wishlist = wishlistData,
            update = updater.GetSidebarState(),
            lives = lives.GetStateForSidebar(),
            accounts = active.Select(idx =>
            {
                var a = accounts[idx];
                return new
                {
                    index = idx,
                    name = a.Options.Name,
                    off = a.Options.Off,
                    muted = a.Options.Muted,
                    focused = store.Data.LayoutMode == "focus" && store.Data.FocusedIndex == idx,
                    reload = a.Options.AutoReload,
                    options = a.Options,
                    telemetry = a.Telemetry
                };
            }).ToArray(),
            addons = store.Data.Addons.Select(a => new
            {
                id = a.Key.ToString(),
                name = a.Name,
                enabled = a.Enabled,
                disabled = !ready || editing,
                error = a.Removing,
                hint = a.Removing ? "Removendo" : a.Enabled
                    ? (ExtensionCatalog.IsHuntFamily(a) ? "Ativa em todas as sessões (alterna automaticamente com a outra /hunt)" : "Ativa em todas as sessões")
                    : "Desativada"
            }).ToArray(),
            available = true,
            canAdd = ready && !editing,
            note = "",
            errors = ready && !editing && ExtensionErrors().Length > 0
        };
        try
        {
            view.CoreWebView2.PostWebMessageAsJson(json.Serialize(state));
            requestedSidebarTab = "";
        }
        catch (InvalidOperationException) { ShowSidebarRetry(view); }
        catch (System.Runtime.InteropServices.COMException) { ShowSidebarRetry(view); }
    }

    private void Configure(AccountPane pane)
    {
        using var box = new Form
        {
            Text = "Configurar sessão",
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(300, 166),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };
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
                async (_, __) => await EditAsync(() => { catalog.SetEnabled(addon, !addon.Enabled); store.Save(); }));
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
            await Task.WhenAll(ActiveAccounts().Select(a => a.ReloadAsync()));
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
                "Suas contas e lives continuam rodando 100% na bandeja do Windows. Clique no ícone para voltar ou botão direito → Sair.",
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
        RefreshSidebar();
        _ = UpdateMemoryUsageAsync();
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
            echoTimer.Dispose();
            memoryTimer.Dispose();
            sidebarRefreshTimer.Dispose();
            updater.Dispose();
            lives.Dispose();
            trayMenu.Dispose();
            notifier.Dispose();
        }
        base.Dispose(disposing);
    }
}
