using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PainelPokeIdle;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 1) { Console.Error.WriteLine("Informe o ZIP verificado da /hunt."); return 2; }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string root = Path.Combine(Path.GetTempPath(), "pokeidle-teste-" + Guid.NewGuid().ToString("N"));
        try
        {
            VerifyLiveSlots();
            var store = new LocalStore(root);
            VerifyLiveView(store);
            new ExtensionCatalog(store).Import(Path.GetFullPath(args[0]), _ => true, true);
            TestWindow(store, true);
            TestWindow(new LocalStore(root), false);
            Console.WriteLine("WebView2: /hunt em duas contas, cookies e sessões persistentes e recarga individual OK.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            for (int i = 0; i < 25 && Directory.Exists(root); i++)
            {
                try { Directory.Delete(root, true); }
                catch (IOException) { System.Threading.Thread.Sleep(200); }
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(200); }
            }
        }
    }

    static void VerifyLiveSlots()
    {
        var channels = new List<string> { "dois", "um" };
        var current = new[] { "um", "dois" };
        var choices = new[] { "auto", "auto" };
        var reordered = LivesManager.SelectLiveSlots(channels, choices, current, _ => true);
        if (!reordered.Select(slot => slot.channel).SequenceEqual(current))
            throw new Exception("A ordem do catálogo trocou as lives em reprodução.");
        var ended = LivesManager.SelectLiveSlots(channels, choices, new[] { "", "dois" }, channel => channel == "dois");
        if (!string.IsNullOrEmpty(ended[0].channel) || ended[1].channel != "dois")
            throw new Exception("Encerrar uma live interrompeu outra vaga.");
        var fixedSlots = LivesManager.SelectLiveSlots(channels, new[] { "dois", "off" }, new[] { "", "um" }, _ => true);
        if (fixedSlots[0].channel != "dois" || !string.IsNullOrEmpty(fixedSlots[1].channel))
            throw new Exception("O canal fixado ou a vaga desligada foi ignorado.");

        var continuity = new LiveContinuity();
        string Pick(bool? status, bool playing, double now)
        {
            string keep = continuity.RetainedChannel("um", "um", status, playing, false, now);
            return LivesManager.SelectLiveSlots(channels, new[] { "um", "off" }, new[] { keep },
                channel => channel == "dois" || status == true)[0].channel;
        }
        if (Pick(true, false, 0) != "um" || Pick(false, false, 20) != "um" || Pick(true, false, 40) != "um")
            throw new Exception("Um sinal isolado trocou a live fixada.");
        if (Pick(false, false, 60) != "um" || Pick(false, true, 125) != "um")
            throw new Exception("O catálogo interrompeu um vídeo que avançava.");
        if (Pick(false, false, 150) != "um" || Pick(null, false, 215) != "um" ||
            Pick(false, false, 250) != "um" || Pick(false, false, 310) != "dois")
            throw new Exception("A vaga não distinguiu falha de consulta de fim confirmado.");
        var covered = LivesManager.SelectLiveSlots(channels, new[] { "um", "off" }, new[] { "dois" }, _ => true);
        if (covered[0].channel != "dois")
            throw new Exception("O retorno do fixado interrompeu o reserva.");
        if (continuity.RetainedChannel("um", "dois", true, true, true, 330) != "")
            throw new Exception("A troca manual não liberou a vaga.");
        var restored = LivesManager.SelectLiveSlots(new List<string> { "um", "dois", "tres" }, choices, Array.Empty<string>(),
            _ => true, new LiveViewerSelection.Player { Index = 1, Channel = "tres" });
        if (!restored.Select(slot => slot.channel).SequenceEqual(new[] { "um", "tres" }))
            throw new Exception("A vaga livre ignorou a última live aberta.");
    }

    static void VerifyLiveView(LocalStore store)
    {
        store.Data.Accounts[0].LiveView.Remember("twitch", 1, "um");
        store.Data.Accounts[0].LiveView.Remember("kick", 0, "dois");
        store.Data.Accounts[1].LiveView.Remember("twitch", 0, "tres");
        store.Save();
        var reloaded = new LocalStore(store.Root).Data.Accounts;
        var saved = reloaded[0].LiveView;
        if (saved.Site != "kick" || saved.ForSite("kick").Channel != "dois" ||
            saved.ForSite("twitch").ResolveIndex(new[] { "um", "novo" }) != 0 ||
            reloaded[1].LiveView.ForSite("twitch").Channel != "tres")
            throw new Exception("A última live por conta e provedor não foi restaurada.");
    }

    static void TestWindow(LocalStore store, bool seed)
    {
        using var fixture = Assembly.GetExecutingAssembly().GetManifestResourceStream("jogo.html");
        using var copy = new MemoryStream();
        fixture.CopyTo(copy);
        byte[] html = copy.ToArray();
        using var form = new MainWindow(store);
        var grid = form.Controls.OfType<TableLayoutPanel>().Single();
        var panes = grid.Controls.OfType<AccountPane>().OrderBy(a => a.DisplayIndex).ToArray();
        var observed = new HashSet<AccountPane>();
        void AttachFixture(AccountPane pane)
        {
            if (!observed.Add(pane)) return;
            pane.ControlAdded += (_, e) =>
            {
                if (!(e.Control is WebView2 browser)) return;
                browser.CoreWebView2InitializationCompleted += (s, evt) =>
                {
                    if (!evt.IsSuccess) return;
                    var core = browser.CoreWebView2;
                    core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += (o, request) =>
                    {
                        bool game = request.Request.Uri == "https://pokeidle.io/app";
                        request.Response = core.Environment.CreateWebResourceResponse(
                            new MemoryStream(game ? html : Array.Empty<byte>()), game ? 200 : 404,
                            game ? "OK" : "Not Found", "Content-Type: text/html; charset=utf-8");
                    };
                };
            };
        }
        foreach (var pane in panes) AttachFixture(pane);
        grid.ControlAdded += (_, e) =>
        {
            if (e.Control is AccountPane pane) AttachFixture(pane);
        };
        Exception failure = null;
        form.Shown += async (_, __) =>
        {
            try
            {
                for (int i = 0; i < panes.Length; i++)
                {
                    await Wait(panes[i], "!!document.querySelector('#p-ativo .pih-btn') && !!window.__pokeidleHunt?.hookInstalado");
                    var view = panes[i].Controls.OfType<WebView2>().Single();
                    if (seed)
                    {
                        await Wait(panes[i], "localStorage.getItem('conta') === null && document.cookie === ''");
                        await view.CoreWebView2.ExecuteScriptAsync($"localStorage.setItem('conta','{i}'); document.cookie='conta={i};max-age=3600;path=/'");
                    }
                    await Wait(panes[i], $"localStorage.conta === '{i}' && document.cookie === 'conta={i}'");
                }
                if (seed)
                {
                    await WaitSidebar(form, "document.querySelector('#hot-box')?.childElementCount > 0 && document.querySelector('#sessions').childElementCount === 0");
                    await WaitSidebar(form, "(() => { document.querySelector('[data-tab=\"config\"]').click(); return !document.querySelector('#pane-config').hidden; })()");
                    var picker = form.Controls.OfType<ToolStrip>().Single().Items.OfType<ToolStripDropDownButton>().Single();
                    var modes = picker.DropDownItems.OfType<ToolStripMenuItem>().ToArray();
                    foreach (var mode in new[] { "light", "system", "dark" })
                    {
                        var item = modes.Single(option => (string)option.Tag == mode);
                        item.PerformClick();
                        if (!item.Checked || picker.ShowDropDownArrow || picker.Text.Length != 1 ||
                            !picker.AccessibleName.Contains(item.Text)) throw new Exception("Ícone de aparência incorreto.");
                        if (mode != "system") await WaitSidebar(form, $"document.documentElement.dataset.theme === '{mode}' && document.querySelectorAll('#sessions .session').length === 2 && !!document.querySelector('.addon')");
                        foreach (var pane in panes) await Wait(pane, "sessionStorage.loads === '1'");
                    await VerifyAccountSelection(form, grid, store);
                    }
                }
                if (!seed)
                {
                    if (store.Data.Theme != "dark") throw new Exception("O tema não foi restaurado.");
                    foreach (var pane in panes)
                    {
                        var profile = pane.Controls.OfType<WebView2>().Single().CoreWebView2.Profile;
                        if (profile.PreferredColorScheme != CoreWebView2PreferredColorScheme.Dark)
                            throw new Exception("Tema incorreto na sessão.");
                    }
                    var left = panes[0].Controls.OfType<WebView2>().Single();
                    await left.CoreWebView2.ExecuteScriptAsync("document.querySelector('#hud-log div').textContent='conexão perdida — reconectando'");
                    await Wait(panes[0], "sessionStorage.loads === '2'", 50);
                    await Wait(panes[1], "sessionStorage.loads === '1'");
                }
            }
            catch (Exception e) { failure = e; }
            finally { form.ForceExit(); }
        };
        Application.Run(form);
        if (failure != null) throw failure;
    }

    static async Task VerifyAccountSelection(MainWindow form, TableLayoutPanel grid, LocalStore store)
    {
        await form.SetScreenCountAsync(1);
        await form.SetVisibleAccountAsync(0, 3);
        var third = grid.Controls.OfType<AccountPane>().Single();
        if (third.Options.ProfileSlot != 3) throw new Exception("A tela única ignorou a terceira conta.");
        await Wait(third, "sessionStorage.loads === '1'");

        await form.SetScreenCountAsync(2);
        await form.SetVisibleAccountAsync(0, 3);
        await form.SetVisibleAccountAsync(1, 4);
        await form.SetVisibleAccountAsync(0, 4);
        if (!store.Data.ActiveAccountIndices().SequenceEqual(new[] { 3, 2 }) || grid.GetColumn(third) != 1)
            throw new Exception("As duas contas visíveis não trocaram de posição.");
        await WaitSidebar(form, "lastState.accounts.map(a => a.index).join(',') === '3,2' && lastState.lives.accounts.map(a => a.side).join(',') === '3,2'");
        await Wait(third, "sessionStorage.loads === '1'");

        var saved = new LocalStore(store.Root).Data;
        if (!saved.SingleViewProfiles.SequenceEqual(new[] { 3 }) ||
            !saved.DualViewProfiles.SequenceEqual(new[] { 4, 3 }) ||
            !saved.Accounts.Select(a => a.ProfileSlot).SequenceEqual(new[] { 1, 2, 3, 4 }))
            throw new Exception("A seleção não foi salva sem alterar a ordem das contas.");
        await form.SetVisibleAccountAsync(0, 1);
        await form.SetVisibleAccountAsync(1, 2);
    }

    static async Task WaitSidebar(MainWindow form, string condition)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 30)
        {
            var sidebar = form.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<WebView2>()).FirstOrDefault();
            if (sidebar?.CoreWebView2 != null && await sidebar.CoreWebView2.ExecuteScriptAsync(condition) == "true") return;
            await Task.Delay(100);
        }
        throw new TimeoutException("Barra lateral: " + condition);
    }

    static async Task Wait(AccountPane pane, string condition, int seconds = 30)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            var view = pane.Controls.OfType<WebView2>().FirstOrDefault();
            if (view?.CoreWebView2 != null && await view.CoreWebView2.ExecuteScriptAsync(condition) == "true") return;
            await Task.Delay(250);
        }
        throw new TimeoutException(pane.Options.Name + ": " + condition + " " + pane.ExtensionError);
    }
}
