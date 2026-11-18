using System;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PainelPokeIdle;

internal sealed class AccountPane : UserControl
{
    private const string GameUrl = "https://pokeidle.io/app";
    private static readonly string Probe = LoadProbe();
    private readonly TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Top, Height = 48, ColumnCount = 4, Padding = new Padding(8, 0, 7, 0) };
    private readonly Label badge = new Label { Width = 30, Height = 24, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleCenter, Font = Appearance.Digits };
    private readonly Button reload = new Button { Text = "↻", Width = 32, Height = 27, Anchor = AnchorStyles.Right, AccessibleName = "Recarregar esta conta" };
    private Appearance palette;
    private string lastState = "loading";
    private readonly Label status = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label name = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Timer timer = new Timer { Interval = 2000 };
    private readonly LocalStore store;
    private readonly ExtensionCatalog catalog;
    private readonly int index;
    private readonly Action<string, string> notify;
    private readonly Action extensionsChanged;
    private readonly Recovery recovery = new Recovery();
    private WebView2 view;
    private bool initializing, reading, navigating, failed, browserExited, challenge, accessPage;
    private ulong navigationId;

    public string ExtensionError { get; private set; } = "";
    public SessionOptions Options => store.Data.Accounts[index];

    public AccountPane(int index, LocalStore store, ExtensionCatalog catalog,
        Action<string, string> notify, Action extensionsChanged)
    {
        this.index = index;
        this.store = store;
        this.catalog = catalog;
        this.notify = notify;
        this.extensionsChanged = extensionsChanged;
        Dock = DockStyle.Fill;
        header.Paint += (_, e) => palette?.PaintHeader(e.Graphics, header.ClientRectangle);
        name.BackColor = status.BackColor = Color.Transparent;
        badge.Text = (index + 1).ToString("00");
        name.Font = Appearance.Heading;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        name.MaximumSize = new Size(150, 0);
        reload.Click += async (_, __) => await LoadGameAsync();
        header.Controls.Add(badge, 0, 0);
        header.Controls.Add(name, 1, 0);
        header.Controls.Add(status, 2, 0);
        header.Controls.Add(reload, 3, 0);
        Controls.Add(header);
        status.Text = "Carregando…";
        ApplyOptions();
        ApplyAppearance(new Appearance(store.Data.Theme));
        timer.Tick += async (_, __) => await PollAsync();
    }

    private static string LoadProbe()
    {
        using var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("EstadoDoJogo.js");
        using var reader = new StreamReader(input);
        return "(() => { const origin='https://pokeidle.io', gamePath='/app';\n" + reader.ReadToEnd() + "\n})()";
    }

    public void ApplyOptions() { name.Text = Options.Name; }

    public void ApplyAppearance(Appearance colors)
    {
        palette = colors;
        BackColor = header.BackColor = colors.Surface;
        header.Invalidate(true);
        name.ForeColor = colors.Ink;
        badge.ForeColor = colors.Accent(index);
        badge.BackColor = colors.Tint(index);
        colors.StyleButton(reload);
        PaintState();
        if (view != null && !browserExited)
        {
            view.DefaultBackgroundColor = colors.Surface;
            if (view.CoreWebView2 != null) ApplyWebAppearance();
        }
    }

    private void ApplyWebAppearance()
    {
        view.CoreWebView2.Profile.PreferredColorScheme = store.Data.Theme switch {
            "light" => CoreWebView2PreferredColorScheme.Light,
            "dark" => CoreWebView2PreferredColorScheme.Dark,
            _ => CoreWebView2PreferredColorScheme.Auto
        };
    }
    private void PaintState()
    {
        status.ForeColor = lastState switch {
            "connected" => palette.Green, "error" or "offline" or "disconnected" => palette.Red,
            "attention" or "login" => palette.Warning, _ => palette.Muted
        };
    }

    public async Task StartAsync()
    {
        timer.Start();
        await LoadGameAsync();
    }

    private async Task LoadGameAsync()
    {
        if (initializing || IsDisposed) return;
        initializing = true;
        try
        {
            if (browserExited || view?.CoreWebView2 == null)
            {
                view?.Dispose();
                var browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = palette.Surface };
                view = browser;
                Controls.Add(browser);
                browser.BringToFront();
                var options = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true };
                var environment = await CoreWebView2Environment.CreateAsync(null,
                    Path.Combine(store.Root, "Perfis", "Conta-" + (index + 1)), options);
                if (IsDisposed) return;
                await browser.EnsureCoreWebView2Async(environment);
                if (IsDisposed) return;
                browserExited = false;
                var core = browser.CoreWebView2;
                ApplyWebAppearance();
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                bool gameNavigation = true;
                core.NavigationStarting += (_, e) =>
                {
                    if (browser != view) return;
                    navigationId = e.NavigationId;
                    gameNavigation = Uri.TryCreate(e.Uri, UriKind.Absolute, out var next) &&
                        next.GetLeftPart(UriPartial.Path).TrimEnd('/') == GameUrl;
                    navigating = true;
                    failed = challenge = accessPage = false;
                    ShowState("loading");
                };
                core.WebResourceResponseReceived += (_, e) =>
                {
                    if (e.Request.Uri.TrimEnd('/') == GameUrl && e.Response.Headers.Contains("cf-mitigated") &&
                        string.Equals(e.Response.Headers.GetHeader("cf-mitigated"), "challenge", StringComparison.OrdinalIgnoreCase))
                    {
                        challenge = accessPage = true;
                        failed = false;
                    }
                };
                core.NavigationCompleted += (_, e) =>
                {
                    if (browser != view || e.NavigationId != navigationId) return;
                    navigating = false;
                    if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    accessPage = !gameNavigation || challenge || (e.HttpStatusCode >= 400 && e.HttpStatusCode < 500);
                    failed = !accessPage && (!e.IsSuccess || e.HttpStatusCode >= 500);
                };
                core.ProcessFailed += (_, e) =>
                {
                    if (browser != view) return;
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) browserExited = true;
                    if (browserExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    { failed = true; navigating = false; }
                };
                await SyncExtensionsAsync();
            }
            if (IsDisposed) return;
            failed = false;
            view.CoreWebView2.Navigate(GameUrl);
        }
        catch (Exception e) when (!IsDisposed)
        {
            failed = browserExited = true;
            navigating = false;
            status.Text = "Falha ao abrir · " + e.Message;
        }
        catch (Exception) when (IsDisposed) { }
        finally { initializing = false; }
    }

    public async Task SyncExtensionsAsync()
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed) return;
        try { ExtensionError = await catalog.SyncAsync(index, view.CoreWebView2.Profile); }
        catch (Exception e) { ExtensionError = e.Message; }
        if (!IsDisposed) extensionsChanged();
    }

    private void ShowState(string state)
    {
        recovery.Observe(state, DateTime.UtcNow, Options.AutoReload);
        status.Text = recovery.Text;
        lastState = state;
        PaintState();
        if (recovery.Alert && Options.Alerts) notify(Options.Name, recovery.Text);
    }

    private async Task PollAsync()
    {
        if (IsDisposed || reading || initializing || navigating) return;
        reading = true;
        try
        {
            string state;
            if (failed || browserExited) state = NetworkInterface.GetIsNetworkAvailable() ? "error" : "offline";
            else if (accessPage) state = "external";
            else
            {
                var browser = view;
                if (browser?.CoreWebView2 == null) return;
                ulong generation = navigationId;
                string result = await browser.CoreWebView2.ExecuteScriptAsync(Probe);
                if (generation != navigationId || browser != view || IsDisposed || failed) return;
                state = new JavaScriptSerializer().Deserialize<string>(result) ?? "loading";
            }
            ShowState(state);
            if (recovery.Reload) await LoadGameAsync();
        }
        catch (Exception) when (IsDisposed || navigating || browserExited) { }
        catch (Exception) { if (view?.CoreWebView2 == null) failed = true; }
        finally { reading = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
