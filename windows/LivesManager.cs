using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PainelPokeIdle;

internal sealed class OfficialStreamerInfo
{
    public string channel { get; set; } = "";
    public string name { get; set; } = "";
    public bool live { get; set; }
    public bool active { get; set; }
    public int viewers { get; set; }
}

internal sealed class LiveRewardPackage
{
    public string id { get; set; } = "";
    public string kind { get; set; } = ""; // "xp", "capture", "lure"
    public string title { get; set; } = "";
    public string prompt { get; set; } = "";
    public int cost { get; set; }
    public string blocked { get; set; } = "";
    public bool affordable { get; set; }
}

internal sealed class LiveChannelPointsInfo
{
    public string site { get; set; } = ""; // "twitch" or "kick"
    public string channel { get; set; } = "";
    public string channelId { get; set; } = "";
    public int? points { get; set; }
    public bool live { get; set; }
    public int viewers { get; set; }
    public string slotStatus { get; set; } = "";
    public string error { get; set; } = "";
    public List<LiveRewardPackage> rewards { get; set; } = new List<LiveRewardPackage>();
}

internal sealed class LivesManager : IDisposable
{
    public const string BrowserArgs = "--disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection " +
        "--disable-background-timer-throttling --disable-backgrounding-occluded-windows " +
        "--disable-renderer-backgrounding --autoplay-policy=no-user-gesture-required";

    private const string TwitchClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko";

    private static readonly string[] BlockedAdDomains = {
        "googlesyndication.com", "doubleclick.net", "googleadservices.com", "adtrafficquality.google",
        "imasdk.googleapis.com", "openx.net", "openxcdn.net", "criteo.com", "criteo.net", "dnacdn.net",
        "creativecdn.com", "id5-sync.com", "amazon-adsystem.com", "googletagmanager.com",
        "google-analytics.com", "tiktok.com", "tiktokw.us", "facebook.net", "facebook.com",
        "analytics.yahoo.com", "quora.com", "litix.io", "datazoom.io", "datadoghq-browser-agent.com",
        "cloudflareinsights.com", "scorecardresearch.com", "onetrust.com", "stripe.com", "stripe.network"
    };

    private const string VisibleAndMuteJs = @"(() => {
      try {
        const proto = Document.prototype;
        const desc = Object.getOwnPropertyDescriptor(proto, 'visibilityState');
        const realState = desc && desc.get ? () => desc.get.call(document) : () => 'visible';
        Object.defineProperty(proto, 'visibilityState', { get: () => 'visible', configurable: true });
        Object.defineProperty(proto, 'hidden', { get: () => false, configurable: true });
        proto.hasFocus = () => true;
        for (const type of ['visibilitychange', 'webkitvisibilitychange', 'pagehide', 'blur']) {
          window.addEventListener(type, e => { if (e.target === window || e.target === document) e.stopImmediatePropagation(); }, true);
          document.addEventListener(type, e => e.stopImmediatePropagation(), true);
        }
        const raf = window.requestAnimationFrame.bind(window);
        const caf = window.cancelAnimationFrame.bind(window);
        window.requestAnimationFrame = cb => realState() !== 'visible' ? setTimeout(() => cb(performance.now()), 16) : raf(cb);
        window.cancelAnimationFrame = id => { clearTimeout(id); caf(id); };
      } catch {}
      addEventListener('play', e => { if (e.target instanceof HTMLMediaElement) e.target.muted = true; }, true);
    })();";

    private const string PlayWatchdogJs = @"(() => {
      try {
        document.querySelector('[data-a-target=""player-overlay-mature-accept""], [data-a-target=""content-classification-gate-overlay-start-watching-button""]')?.click();
        const v = document.querySelector('video');
        if (!v) return 'none';
        v.muted = true;
        if (v.paused) v.play().catch(() => {});
        return [v.paused ? '1' : '0', v.readyState, Math.round(v.currentTime || 0)].join(':');
      } catch { return 'err'; }
    })()";

    private readonly LocalStore store;
    private readonly Action onStateChanged;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
    private readonly Dictionary<int, LiveAccountHost> hosts = new Dictionary<int, LiveAccountHost>();
    private readonly Dictionary<string, OfficialStreamerInfo> officialTwitch = new Dictionary<string, OfficialStreamerInfo>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OfficialStreamerInfo> officialKick = new Dictionary<string, OfficialStreamerInfo>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> probedTwitchLive = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> redeemLog = new List<string>();
    private readonly Timer assignTimer = new Timer { Interval = 35000 };
    private readonly Timer pointsTimer = new Timer { Interval = 75000 };
    private readonly string logFilePath;
    private Appearance palette;
    private bool checkingAssign, checkingPoints, disposed;

    public LivesManager(LocalStore store, Action onStateChanged)
    {
        this.store = store;
        this.onStateChanged = onStateChanged;
        palette = new Appearance(store.Data.Theme);
        logFilePath = Path.Combine(store.Root, "resgates.log");
        if (File.Exists(logFilePath))
        {
            try
            {
                var lines = File.ReadAllLines(logFilePath, Encoding.UTF8).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
                redeemLog.AddRange(lines.Skip(Math.Max(0, lines.Length - 150)));
            }
            catch { }
        }
        assignTimer.Tick += async (_, __) => await RunAssignAndWatchdogAsync();
        pointsTimer.Tick += async (_, __) => await RunPointsCycleAsync();
    }

    public void Start()
    {
        assignTimer.Start();
        pointsTimer.Start();
        _ = SyncAccountsAsync();
    }

    public void ApplyAppearance(Appearance next)
    {
        palette = next;
        foreach (var h in hosts.Values) h.ApplyAppearance(next);
    }

    public void UpdateOfficialStreamers(OfficialStreamerInfo[] twitch, OfficialStreamerInfo[] kick)
    {
        bool changed = false;
        if (twitch != null && twitch.Length > 0)
        {
            foreach (var s in twitch)
            {
                if (string.IsNullOrWhiteSpace(s?.channel)) continue;
                string key = s.channel.Trim().ToLowerInvariant();
                if (!officialTwitch.TryGetValue(key, out var old) || old.live != s.live || old.active != s.active)
                    changed = true;
                officialTwitch[key] = new OfficialStreamerInfo { channel = key, name = s.name ?? key, live = s.live, active = s.active, viewers = s.viewers };
            }
        }
        if (kick != null && kick.Length > 0)
        {
            foreach (var s in kick)
            {
                if (string.IsNullOrWhiteSpace(s?.channel)) continue;
                string key = s.channel.Trim().ToLowerInvariant();
                if (!officialKick.TryGetValue(key, out var old) || old.live != s.live || old.active != s.active)
                    changed = true;
                officialKick[key] = new OfficialStreamerInfo { channel = key, name = s.name ?? key, live = s.live, active = s.active, viewers = s.viewers };
            }
        }
        if (changed) _ = RunAssignAndWatchdogAsync();
    }

    public async Task SyncAccountsAsync()
    {
        if (disposed) return;
        int activeCount = Math.Max(1, Math.Min(Preferences.MaxAccounts, store.Data.ScreenCount));
        var activeLiveSlots = new HashSet<int>();

        for (int i = 0; i < activeCount; i++)
        {
            var opt = store.Data.Accounts[i];
            if (opt.LivesEnabled && !opt.Off)
            {
                activeLiveSlots.Add(opt.ProfileSlot);
                if (!hosts.TryGetValue(opt.ProfileSlot, out var host))
                {
                    host = new LiveAccountHost(opt.ProfileSlot, store, palette);
                    hosts[opt.ProfileSlot] = host;
                    await host.EnsureInitializedAsync();
                }
                host.UpdateTitle(opt.Name);
            }
        }

        foreach (var slot in hosts.Keys.Where(k => !activeLiveSlots.Contains(k)).ToArray())
        {
            hosts[slot].DisposeHost();
            hosts.Remove(slot);
        }

        await RunAssignAndWatchdogAsync();
        onStateChanged?.Invoke();
    }

    public async Task ShowLivesWindowAsync(int accountIndex, string initialTab = null)
    {
        if (accountIndex < 0 || accountIndex >= store.Data.Accounts.Length) return;
        var opt = store.Data.Accounts[accountIndex];
        if (!opt.LivesEnabled)
        {
            opt.LivesEnabled = true;
            store.Save();
        }
        await SyncAccountsAsync();
        if (hosts.TryGetValue(opt.ProfileSlot, out var host))
        {
            host.Reveal(initialTab);
            _ = RefreshAccountPointsAsync(accountIndex);
        }
    }

    private List<string> MergedChannels(string site)
    {
        var official = site == "twitch" ? officialTwitch : officialKick;
        var extras = site == "twitch" ? (store.Data.TwitchChannels ?? Array.Empty<string>()) : (store.Data.KickChannels ?? Array.Empty<string>());
        var list = new List<string>();
        foreach (var s in official.Values.Where(x => x.active))
            if (!list.Contains(s.channel)) list.Add(s.channel);
        foreach (var raw in extras)
        {
            string c = NormalizeChannel(raw);
            if (!string.IsNullOrEmpty(c) && !list.Contains(c)) list.Add(c);
        }
        return list;
    }

    public static string NormalizeChannel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim().TrimEnd('/');
        int slash = s.LastIndexOf('/');
        if (slash >= 0) s = s.Substring(slash + 1);
        return s.TrimStart('@').Trim().ToLowerInvariant();
    }

    private bool IsChannelLive(string site, string channel)
    {
        if (site == "twitch")
        {
            if (officialTwitch.TryGetValue(channel, out var o)) return o.live && o.active;
            if (probedTwitchLive.TryGetValue(channel, out bool live)) return live;
            return true; // Na dúvida, considera no ar para não perder pontos
        }
        if (officialKick.TryGetValue(channel, out var ko)) return ko.live && ko.active;
        return true;
    }

    private async Task ProbeTwitchLiveAsync(List<string> channels)
    {
        if (channels.Count == 0) return;
        await Task.Run(() =>
        {
            try
            {
                string body = json.Serialize(new
                {
                    query = "query($l:[String!]){users(logins:$l){login stream{id}}}",
                    variables = new { l = channels.ToArray() }
                });
                using var wc = new WebClient { Encoding = Encoding.UTF8 };
                wc.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
                wc.Headers["Client-Id"] = TwitchClientId;
                string resp = wc.UploadString("https://gql.twitch.tv/gql", body);
                var parsed = json.Deserialize<Dictionary<string, object>>(resp);
                if (parsed != null && parsed.TryGetValue("data", out var dObj) && dObj is Dictionary<string, object> data &&
                    data.TryGetValue("users", out var uObj) && uObj is System.Collections.IEnumerable users)
                {
                    var found = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in users)
                    {
                        if (item is Dictionary<string, object> u && u.TryGetValue("login", out var lObj) && lObj is string login)
                        {
                            bool live = u.TryGetValue("stream", out var st) && st != null;
                            found[login.ToLowerInvariant()] = live;
                        }
                    }
                    foreach (var c in channels)
                        probedTwitchLive[c] = found.TryGetValue(c, out bool lv) && lv;
                }
            }
            catch { }
        });
    }

    private async Task RunAssignAndWatchdogAsync()
    {
        if (checkingAssign || disposed || hosts.Count == 0) return;
        checkingAssign = true;
        try
        {
            var twitchChannels = MergedChannels("twitch");
            var kickChannels = MergedChannels("kick");
            if (officialTwitch.Count == 0) await ProbeTwitchLiveAsync(twitchChannels);

            int activeCount = Math.Max(1, Math.Min(Preferences.MaxAccounts, store.Data.ScreenCount));
            for (int i = 0; i < activeCount; i++)
            {
                var opt = store.Data.Accounts[i];
                if (!opt.LivesEnabled || opt.Off || !hosts.TryGetValue(opt.ProfileSlot, out var host)) continue;

                await host.EnsureInitializedAsync();
                await host.RefreshLoginStatusAsync();

                var twitchAssigned = AssignSlots(twitchChannels, opt.TwitchSlotChoices, store.Data.TwitchSlotCount, "twitch");
                var kickAssigned = AssignSlots(kickChannels, opt.KickSlotChoices, store.Data.KickSlotCount, "kick");

                await host.AssignPlayersAsync("twitch", twitchAssigned);
                await host.AssignPlayersAsync("kick", kickAssigned);
                await host.WatchdogStepAsync();
            }
            onStateChanged?.Invoke();
        }
        catch { }
        finally { checkingAssign = false; }
    }

    private List<(string channel, string reason)> AssignSlots(List<string> channels, string[] choices, int slotCount, string site)
    {
        int count = Math.Max(1, Math.Min(2, slotCount));
        var result = new List<(string channel, string reason)>(new (string, string)[count]);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int s = 0; s < count; s++)
        {
            string choice = (choices != null && s < choices.Length && !string.IsNullOrWhiteSpace(choices[s])) ? choices[s].Trim().ToLowerInvariant() : "auto";
            if (choice != "auto" && choice != "off" && IsChannelLive(site, choice) && used.Add(choice))
                result[s] = (choice, "fixado");
        }
        for (int s = 0; s < count; s++)
        {
            if (!string.IsNullOrEmpty(result[s].channel)) continue;
            string choice = (choices != null && s < choices.Length && !string.IsNullOrWhiteSpace(choices[s])) ? choices[s].Trim().ToLowerInvariant() : "auto";
            if (choice == "off") continue;
            string pick = channels.FirstOrDefault(c => IsChannelLive(site, c) && !used.Contains(c))
                          ?? channels.FirstOrDefault(c => !used.Contains(c));
            if (!string.IsNullOrEmpty(pick))
            {
                used.Add(pick);
                result[s] = (pick, choice == "auto" ? "auto" : ("cobrindo " + choice));
            }
        }
        return result;
    }

    public async Task RefreshAccountPointsAsync(int accountIndex)
    {
        if (accountIndex < 0 || accountIndex >= store.Data.Accounts.Length) return;
        var opt = store.Data.Accounts[accountIndex];
        if (!hosts.TryGetValue(opt.ProfileSlot, out var host)) return;
        await ScanHostPointsAsync(opt, host);
        onStateChanged?.Invoke();
    }

    private async Task RunPointsCycleAsync()
    {
        if (checkingPoints || disposed || hosts.Count == 0) return;
        checkingPoints = true;
        try
        {
            int activeCount = Math.Max(1, Math.Min(Preferences.MaxAccounts, store.Data.ScreenCount));
            for (int i = 0; i < activeCount; i++)
            {
                var opt = store.Data.Accounts[i];
                if (!opt.LivesEnabled || opt.Off || !hosts.TryGetValue(opt.ProfileSlot, out var host)) continue;
                await ScanHostPointsAsync(opt, host);
            }
            onStateChanged?.Invoke();
        }
        catch { }
        finally { checkingPoints = false; }
    }

    private async Task ScanHostPointsAsync(SessionOptions opt, LiveAccountHost host)
    {
        await host.RefreshLoginStatusAsync();
        var twitchCh = MergedChannels("twitch");
        var kickCh = MergedChannels("kick");

        // 1. Coleta de baú + Auto-Resgate nos canais que estão abertos nos players
        if (host.TwitchLogged)
        {
            foreach (var slot in host.TwitchSlots.Where(s => !string.IsNullOrEmpty(s.Channel)))
            {
                var res = await host.PollTwitchSlotPointsAsync(slot, store.Data.ClaimTwitchChest, opt.AutoRedeemTwitch);
                if (res != null)
                {
                    if (res.TryGetValue("claimed", out var cl) && cl is bool bCl && bCl)
                        AppendLog($"{opt.Name} · Twitch/{slot.Channel}: baú +50 pts coletado ({res["points"]} pts)");
                    if (res.TryGetValue("redeemed", out var rd) && rd is bool bRd && bRd)
                        AppendLog($"{opt.Name} · Twitch/{slot.Channel}: resgatou {res["title"]} (-{res["cost"]} pts)");
                }
            }
            // Lê saldo/pacotes dos principais canais oficiais (no ar + vagas)
            var toRead = twitchCh.Where(c => IsChannelLive("twitch", c) || host.TwitchSlots.Any(s => s.Channel == c)).Take(8).ToList();
            foreach (var ch in toRead)
            {
                var info = await host.ReadChannelRewardsAsync("twitch", ch);
                if (info != null)
                {
                    info.live = IsChannelLive("twitch", ch);
                    info.viewers = officialTwitch.TryGetValue(ch, out var o) ? o.viewers : 0;
                    var sl = host.TwitchSlots.FirstOrDefault(s => string.Equals(s.Channel, ch, StringComparison.OrdinalIgnoreCase));
                    info.slotStatus = sl != null ? $"▶ Vaga {sl.Index + 1} ({sl.Reason})" : (info.live ? "No ar" : "Offline");
                    host.PointsByChannel["twitch:" + ch] = info;
                }
            }
        }

        if (host.KickLogged)
        {
            foreach (var slot in host.KickSlots.Where(s => !string.IsNullOrEmpty(s.Channel)))
            {
                var res = await host.PollKickSlotPointsAsync(slot, opt.AutoRedeemKick);
                if (res != null && res.TryGetValue("redeemed", out var rd) && rd is bool bRd && bRd)
                    AppendLog($"{opt.Name} · Kick/{slot.Channel}: resgatou {res["title"]} (-{res["cost"]} pts)");
            }
            var toRead = kickCh.Take(6).ToList();
            foreach (var ch in toRead)
            {
                var info = await host.ReadChannelRewardsAsync("kick", ch);
                if (info != null)
                {
                    info.live = IsChannelLive("kick", ch);
                    info.viewers = officialKick.TryGetValue(ch, out var o) ? o.viewers : 0;
                    var sl = host.KickSlots.FirstOrDefault(s => string.Equals(s.Channel, ch, StringComparison.OrdinalIgnoreCase));
                    info.slotStatus = sl != null ? $"▶ Vaga {sl.Index + 1} ({sl.Reason})" : (info.live ? "No ar" : "Offline");
                    host.PointsByChannel["kick:" + ch] = info;
                }
            }
        }
    }

    public async Task<string> RedeemManualAsync(int accountIndex, string site, string channel, string rewardId, int cost, string title, string channelId, string prompt)
    {
        if (accountIndex < 0 || accountIndex >= store.Data.Accounts.Length) return "Conta inválida";
        var opt = store.Data.Accounts[accountIndex];
        if (!hosts.TryGetValue(opt.ProfileSlot, out var host)) return "Ative as lives nesta conta primeiro";

        string err = await host.RedeemPackageAsync(site, channel, rewardId, cost, title, channelId, prompt);
        if (string.IsNullOrEmpty(err))
        {
            AppendLog($"{opt.Name} · {site}/{channel}: resgatou {title} (-{cost} pts)");
            await ScanHostPointsAsync(opt, host);
            onStateChanged?.Invoke();
            return "ok";
        }
        AppendLog($"{opt.Name} · {site}/{channel}: falha ao resgatar {title} ({err})");
        onStateChanged?.Invoke();
        return err;
    }

    private void AppendLog(string message)
    {
        string line = $"{DateTime.Now:dd/MM HH:mm} {message}";
        redeemLog.Add(line);
        if (redeemLog.Count > 150) redeemLog.RemoveAt(0);
        try { File.AppendAllText(logFilePath, line + Environment.NewLine, Encoding.UTF8); }
        catch { }
    }

    public object GetStateForSidebar()
    {
        int activeCount = Math.Max(1, Math.Min(Preferences.MaxAccounts, store.Data.ScreenCount));
        var twitchList = MergedChannels("twitch");
        var kickList = MergedChannels("kick");

        var perAccount = new List<object>();
        int totalPlaying = 0, totalRedeemable = 0;

        for (int i = 0; i < activeCount; i++)
        {
            var opt = store.Data.Accounts[i];
            hosts.TryGetValue(opt.ProfileSlot, out var host);
            int playing = host != null ? host.PlayingCount : 0;
            int redeemable = host != null ? host.PointsByChannel.Values.Count(c => c.rewards.Any(r => r.affordable && string.IsNullOrEmpty(r.blocked))) : 0;
            totalPlaying += playing;
            totalRedeemable += redeemable;

            perAccount.Add(new
            {
                side = i,
                name = opt.Name,
                enabled = opt.LivesEnabled,
                off = opt.Off,
                twitchLogged = host?.TwitchLogged ?? false,
                kickLogged = host?.KickLogged ?? false,
                playing,
                redeemable,
                autoRedeemTwitch = opt.AutoRedeemTwitch ?? "",
                autoRedeemKick = opt.AutoRedeemKick ?? "",
                twitchChoices = opt.TwitchSlotChoices ?? new[] { "auto", "auto" },
                kickChoices = opt.KickSlotChoices ?? new[] { "auto", "auto" },
                twitchSlots = host?.TwitchSlots.Select(s => new { index = s.Index, channel = s.Channel, reason = s.Reason, playing = s.Playing }).ToArray() ?? Array.Empty<object>(),
                kickSlots = host?.KickSlots.Select(s => new { index = s.Index, channel = s.Channel, reason = s.Reason, playing = s.Playing }).ToArray() ?? Array.Empty<object>(),
                channels = host?.PointsByChannel.Values.OrderByDescending(c => c.rewards.Any(r => r.affordable)).ThenByDescending(c => c.points ?? -1).ToArray() ?? Array.Empty<LiveChannelPointsInfo>()
            });
        }

        return new
        {
            claimChest = store.Data.ClaimTwitchChest,
            twitchChannels = twitchList.ToArray(),
            kickChannels = kickList.ToArray(),
            totalPlaying,
            totalRedeemable,
            log = redeemLog.Skip(Math.Max(0, redeemLog.Count - 25)).Reverse().ToArray(),
            accounts = perAccount.ToArray()
        };
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        assignTimer.Dispose();
        pointsTimer.Dispose();
        foreach (var h in hosts.Values) h.DisposeHost();
        hosts.Clear();
    }

    // ---------- Janela Oculta de Players e Login por Conta ----------
    private sealed class PlayerSlot
    {
        public int Index;
        public string Site;
        public string Channel = "";
        public string Reason = "";
        public WebView2 View;
        public bool Playing;
        public int LastVideoTime = -1;
        public int Stalls;
    }

    private sealed class LiveAccountHost
    {
        private readonly int profileSlot;
        private readonly LocalStore store;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        private readonly Form window;
        private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        private WebView2 twitchLoginView;
        private WebView2 kickLoginView;
        private CoreWebView2Environment env;
        private bool initialized, allowClose;

        public readonly List<PlayerSlot> TwitchSlots = new List<PlayerSlot>();
        public readonly List<PlayerSlot> KickSlots = new List<PlayerSlot>();
        public readonly Dictionary<string, LiveChannelPointsInfo> PointsByChannel = new Dictionary<string, LiveChannelPointsInfo>(StringComparer.OrdinalIgnoreCase);
        public bool TwitchLogged { get; private set; }
        public bool KickLogged { get; private set; }
        public int PlayingCount => TwitchSlots.Count(s => !string.IsNullOrEmpty(s.Channel)) + KickSlots.Count(s => !string.IsNullOrEmpty(s.Channel));

        public LiveAccountHost(int profileSlot, LocalStore store, Appearance palette)
        {
            this.profileSlot = profileSlot;
            this.store = store;
            window = new Form
            {
                Text = $"Lives (Twitch & Kick) · Conta {profileSlot}",
                Size = new Size(1060, 720),
                StartPosition = FormStartPosition.CenterScreen,
                ShowInTaskbar = false
            };
            window.Controls.Add(tabs);
            window.FormClosing += (_, e) =>
            {
                if (!allowClose && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    window.ShowInTaskbar = false;
                    window.Hide();
                }
            };
            ApplyAppearance(palette);
        }

        public void UpdateTitle(string accountName) => window.Text = $"Lives (Twitch & Kick) · {accountName} (fecha no X para continuar oculto)";

        public void ApplyAppearance(Appearance palette)
        {
            window.BackColor = palette.Rail;
            window.ForeColor = palette.Ink;
            if (window.IsHandleCreated) palette.TitleBar(window);
        }

        public void Reveal(string tabKey = null)
        {
            window.ShowInTaskbar = true;
            if (!window.Visible) window.Show();
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
            window.BringToFront();

            if (tabKey == "twitch-login" && twitchLoginView?.CoreWebView2 != null)
            {
                tabs.SelectedIndex = 0;
                if (twitchLoginView.CoreWebView2.Source == "about:blank")
                    twitchLoginView.CoreWebView2.Navigate("https://www.twitch.tv/login");
            }
            else if (tabKey == "kick-login" && kickLoginView?.CoreWebView2 != null)
            {
                tabs.SelectedIndex = 1;
                if (kickLoginView.CoreWebView2.Source == "about:blank")
                    kickLoginView.CoreWebView2.Navigate("https://kick.com/");
            }
        }

        public async Task EnsureInitializedAsync()
        {
            if (initialized) return;
            initialized = true;

            if (!window.IsHandleCreated)
            {
                window.Opacity = 0;
                window.Show();
                window.Hide();
                window.Opacity = 1;
            }

            var options = new CoreWebView2EnvironmentOptions
            {
                AreBrowserExtensionsEnabled = true,
                AdditionalBrowserArguments = BrowserArgs
            };
            string folder = Path.Combine(store.Root, "Perfis", "Conta-" + profileSlot);
            env = await CoreWebView2Environment.CreateAsync(null, folder, options);

            twitchLoginView = await CreateTabWebViewAsync("Entrar na Twitch", isPlayer: false);
            kickLoginView = await CreateTabWebViewAsync("Entrar na Kick", isPlayer: false);

            for (int i = 0; i < 2; i++)
                TwitchSlots.Add(new PlayerSlot { Index = i, Site = "twitch", View = await CreateTabWebViewAsync($"Twitch Vaga {i + 1}", isPlayer: true) });
            for (int i = 0; i < 2; i++)
                KickSlots.Add(new PlayerSlot { Index = i, Site = "kick", View = await CreateTabWebViewAsync($"Kick Vaga {i + 1}", isPlayer: true) });
        }

        private async Task<WebView2> CreateTabWebViewAsync(string title, bool isPlayer)
        {
            var page = new TabPage(title);
            var view = new WebView2 { Dock = DockStyle.Fill };
            page.Controls.Add(view);
            tabs.TabPages.Add(page);
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            await HideWebViewBrandAsync(core);

            if (isPlayer)
            {
                core.IsMuted = true;
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.NavigationStarting += (_, e) =>
                {
                    if (e.Uri == "about:blank") return;
                    if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) ||
                        u.Scheme != Uri.UriSchemeHttps ||
                        (!MatchesDomain(u.Host, "twitch.tv") && !MatchesDomain(u.Host, "kick.com")))
                    {
                        e.Cancel = true;
                    }
                };
                await core.AddScriptToExecuteOnDocumentCreatedAsync(VisibleAndMuteJs);
                foreach (var domain in BlockedAdDomains)
                {
                    core.AddWebResourceRequestedFilter($"*://{domain}/*", CoreWebView2WebResourceContext.All);
                    core.AddWebResourceRequestedFilter($"*://*.{domain}/*", CoreWebView2WebResourceContext.All);
                }
                core.WebResourceRequested += (_, e) =>
                {
                    try { e.Response = env.CreateWebResourceResponse(Stream.Null, 403, "Blocked", ""); }
                    catch { }
                };
            }
            return view;
        }

        private static bool MatchesDomain(string host, string domain) =>
            host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

        private async Task HideWebViewBrandAsync(CoreWebView2 core)
        {
            try
            {
                string ua = core.Settings.UserAgent ?? "";
                string full = "130.0.0.0";
                int idx = ua.IndexOf("Chrome/", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    string rest = ua.Substring(idx + 7);
                    int sp = rest.IndexOf(' ');
                    full = sp > 0 ? rest.Substring(0, sp) : rest;
                }
                string major = full.Split('.')[0];
                string payload = json.Serialize(new
                {
                    userAgent = ua,
                    userAgentMetadata = new
                    {
                        brands = new[] {
                            new { brand = "Chromium", version = major },
                            new { brand = "Microsoft Edge", version = major },
                            new { brand = "Not-A.Brand", version = "99" }
                        },
                        fullVersionList = new[] {
                            new { brand = "Chromium", version = full },
                            new { brand = "Microsoft Edge", version = full },
                            new { brand = "Not-A.Brand", version = "99.0.0.0" }
                        },
                        platform = "Windows",
                        platformVersion = "15.0.0",
                        architecture = "x86",
                        bitness = "64",
                        model = "",
                        mobile = false
                    }
                });
                await core.CallDevToolsProtocolMethodAsync("Network.setUserAgentOverride", payload);
            }
            catch { }
        }

        private async Task<(string token, string device)> GetCredentialsAsync(string site)
        {
            var probeView = twitchLoginView;
            if (probeView?.CoreWebView2 == null) return (null, null);
            try
            {
                string uri = site == "twitch" ? "https://www.twitch.tv" : "https://kick.com";
                var cookies = await probeView.CoreWebView2.CookieManager.GetCookiesAsync(uri);
                if (site == "twitch")
                {
                    string auth = cookies.FirstOrDefault(c => c.Name == "auth-token" && !string.IsNullOrEmpty(c.Value))?.Value;
                    string dev = cookies.FirstOrDefault(c => c.Name == "unique_id" && !string.IsNullOrEmpty(c.Value))?.Value;
                    return (auth, dev);
                }
                else
                {
                    string sess = cookies.FirstOrDefault(c => c.Name == "session_token" && !string.IsNullOrEmpty(c.Value))?.Value;
                    if (!string.IsNullOrEmpty(sess)) sess = Uri.UnescapeDataString(sess);
                    return (sess, null);
                }
            }
            catch { return (null, null); }
        }

        public async Task RefreshLoginStatusAsync()
        {
            var tw = await GetCredentialsAsync("twitch");
            var kk = await GetCredentialsAsync("kick");
            TwitchLogged = !string.IsNullOrEmpty(tw.token);
            KickLogged = !string.IsNullOrEmpty(kk.token);
        }

        public async Task AssignPlayersAsync(string site, List<(string channel, string reason)> targets)
        {
            var slots = site == "twitch" ? TwitchSlots : KickSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                (string channel, string reason) target = i < targets.Count ? targets[i] : ("", "");
                slot.Reason = target.reason ?? "";
                if (string.Equals(slot.Channel, target.channel ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                slot.Channel = target.channel ?? "";
                slot.Stalls = 0;
                slot.LastVideoTime = -1;
                if (slot.View?.CoreWebView2 == null) continue;
                string url = string.IsNullOrEmpty(slot.Channel)
                    ? "about:blank"
                    : (site == "twitch"
                        ? $"https://player.twitch.tv/?channel={slot.Channel}&parent=twitch.tv&player=popout"
                        : $"https://player.kick.com/{slot.Channel}");
                slot.View.CoreWebView2.IsMuted = true;
                slot.View.CoreWebView2.Navigate(url);
            }
            await Task.CompletedTask;
        }

        public async Task WatchdogStepAsync()
        {
            foreach (var slot in TwitchSlots.Concat(KickSlots))
            {
                if (string.IsNullOrEmpty(slot.Channel) || slot.View?.CoreWebView2 == null)
                {
                    slot.Playing = false;
                    continue;
                }
                try
                {
                    slot.View.CoreWebView2.IsMuted = true;
                    string raw = await slot.View.CoreWebView2.ExecuteScriptAsync(PlayWatchdogJs);
                    string res = json.Deserialize<string>(raw) ?? "";
                    var parts = res.Split(':');
                    if (parts.Length == 3 && int.TryParse(parts[2], out int curTime))
                    {
                        bool paused = parts[0] == "1";
                        if (!paused && curTime != slot.LastVideoTime)
                        {
                            slot.Playing = true;
                            slot.Stalls = 0;
                        }
                        else if (++slot.Stalls >= 3)
                        {
                            slot.Playing = false;
                            slot.Stalls = 0;
                            slot.View.CoreWebView2.Reload();
                        }
                        slot.LastVideoTime = curTime;
                    }
                }
                catch { }
            }
        }

        private static string RewardWordRegex(string kind) => kind switch
        {
            "xp" => @"\bxp\b",
            "capture" => "captur",
            "lure" => "lure|shiny",
            _ => ""
        };

        private async Task<Dictionary<string, object>> EvalAsyncJsonInView(WebView2 view, string asyncExpression)
        {
            if (view?.CoreWebView2 == null) return null;
            try
            {
                string payload = json.Serialize(new
                {
                    expression = asyncExpression,
                    awaitPromise = true,
                    returnByValue = true
                });
                string cdpResp = await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", payload);
                var outer = json.Deserialize<Dictionary<string, object>>(cdpResp);
                if (outer != null && outer.TryGetValue("result", out var rObj) && rObj is Dictionary<string, object> res &&
                    res.TryGetValue("value", out var vObj) && vObj is string innerJson && !string.IsNullOrEmpty(innerJson))
                {
                    return json.Deserialize<Dictionary<string, object>>(innerJson);
                }
            }
            catch { }
            return null;
        }

        public async Task<Dictionary<string, object>> PollTwitchSlotPointsAsync(PlayerSlot slot, bool claimChest, string autoRedeemKind)
        {
            var (token, device) = await GetCredentialsAsync("twitch");
            if (string.IsNullOrEmpty(token) || slot.View?.CoreWebView2 == null) return null;

            string args = json.Serialize(new
            {
                api = "https://gql.twitch.tv",
                clientId = TwitchClientId,
                token,
                device = device ?? "",
                channel = slot.Channel,
                claim = claimChest,
                word = RewardWordRegex(autoRedeemKind),
                spend = !string.IsNullOrEmpty(autoRedeemKind)
            });

            string script = $@"(async a => {{
              const base = {{ 'Client-Id': a.clientId, Authorization: 'OAuth ' + a.token, 'Content-Type': 'text/plain;charset=UTF-8', ...(a.device ? {{ 'X-Device-Id': a.device }} : {{}}) }};
              let integrity = null;
              const gql = async (query, variables) => {{
                for (let i = 0; i < 2; i++) {{
                  const r = await fetch(a.api + '/gql', {{ method: 'POST', cache: 'no-cache', headers: integrity ? {{ ...base, 'Client-Integrity': integrity }} : base, body: JSON.stringify({{ query, variables }}) }});
                  if (!r.ok) return {{ failed: 'HTTP ' + r.status }};
                  const j = await r.json();
                  const ch = !!j?.extensions?.challenge || (j?.errors || []).some(e => e?.extensions?.code === 'IntegrityCheckFailed');
                  if (!ch) return j;
                  if (integrity) return {{ failed: 'integrity' }};
                  const t = await fetch(a.api + '/integrity', {{ method: 'POST', cache: 'no-cache', headers: base }});
                  const tj = t.ok ? await t.json() : null;
                  if (!tj?.token) return {{ failed: 'integrity ' + t.status }};
                  integrity = tj.token;
                }}
              }};
              try {{
                const j = await gql('query($login:String!){{user(login:$login){{id channel{{self{{communityPoints{{balance availableClaim{{id}}}}}} communityPointsSettings{{customRewards{{id title prompt cost isEnabled isPaused isInStock cooldownExpiresAt}}}}}}}}}}', {{ login: a.channel }});
                const user = j?.data?.user;
                const cp = user?.channel?.self?.communityPoints;
                if (typeof cp?.balance !== 'number') return JSON.stringify({{ error: 'sem saldo' }});
                let points = cp.balance; const out = {{ points }};
                if (a.claim && cp.availableClaim?.id) {{
                  const k = await gql('mutation($i:ClaimCommunityPointsInput!){{claimCommunityPoints(input:$i){{claim{{id}} currentPoints error{{code}}}}}}', {{ i: {{ channelID: user.id, claimID: cp.availableClaim.id }} }});
                  const p = k?.data?.claimCommunityPoints;
                  if (p && !p.error && !k.errors) {{ out.claimed = true; points = typeof p.currentPoints === 'number' ? p.currentPoints : points + 50; out.points = points; }}
                }}
                if (!a.word || !a.spend) return JSON.stringify(out);
                const rx = new RegExp(a.word, 'i');
                const all = (user.channel.communityPointsSettings?.customRewards || []).filter(x => x.isEnabled && rx.test(x.title || '') && /pokeidle/i.test((x.title || '') + ' ' + (x.prompt || ''))).sort((x, y) => x.cost - y.cost);
                const open = all.filter(x => !x.isPaused && x.isInStock !== false && !x.cooldownExpiresAt && x.cost <= points);
                const rw = open.pop();
                if (!rw) return JSON.stringify(out);
                const tx = [...crypto.getRandomValues(new Uint8Array(16))].map(b => b.toString(16).padStart(2, '0')).join('');
                const rr = await gql('mutation($i:RedeemCommunityPointsCustomRewardInput!){{redeemCommunityPointsCustomReward(input:$i){{redemption{{id}} error{{code}}}}}}', {{ i: {{ channelID: user.id, cost: rw.cost, prompt: rw.prompt ?? null, rewardID: rw.id, title: rw.title, transactionID: tx }} }});
                const pr = rr?.data?.redeemCommunityPointsCustomReward;
                if (pr && !pr.error && !rr.errors) return JSON.stringify({{ ...out, redeemed: true, title: rw.title, cost: rw.cost }});
                return JSON.stringify(out);
              }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
            }})({args})";

            return await EvalAsyncJsonInView(slot.View, script);
        }

        public async Task<Dictionary<string, object>> PollKickSlotPointsAsync(PlayerSlot slot, string autoRedeemKind)
        {
            var (token, _) = await GetCredentialsAsync("kick");
            if (string.IsNullOrEmpty(token) || slot.View?.CoreWebView2 == null) return null;

            string args = json.Serialize(new
            {
                api = "https://kick.com",
                token,
                channel = slot.Channel,
                word = RewardWordRegex(autoRedeemKind),
                spend = !string.IsNullOrEmpty(autoRedeemKind)
            });

            string script = $@"(async a => {{
              const call = (path, init) => fetch(a.api + '/api/v2/channels/' + encodeURIComponent(a.channel) + path, {{ cache: 'no-cache', credentials: 'include', ...init, headers: {{ Accept: 'application/json', 'x-app-platform': 'web', Authorization: 'Bearer ' + a.token, ...(init && init.body ? {{ 'Content-Type': 'application/json' }} : {{}}) }} }});
              try {{
                let r = await call('/points');
                if (!r.ok) return JSON.stringify({{ error: 'HTTP ' + r.status }});
                const points = (await r.json())?.data?.points;
                if (typeof points !== 'number') return JSON.stringify({{ error: 'sem saldo' }});
                if (!a.word || !a.spend) return JSON.stringify({{ points }});
                r = await call('/rewards');
                if (!r.ok) return JSON.stringify({{ points }});
                const rx = new RegExp(a.word, 'i');
                const open = ((await r.json())?.data || []).filter(x => x.is_enabled && !x.is_paused && rx.test(x.title || '') && /pokeidle/i.test((x.title || '') + ' ' + (x.description || '')) && x.cost <= points).sort((x, y) => x.cost - y.cost);
                const rw = open.pop();
                if (!rw) return JSON.stringify({{ points }});
                const abc = '0123456789ABCDEFGHJKMNPQRSTVWXYZ'; let t = Date.now(), id = '';
                for (let i = 0; i < 10; i++) {{ id = abc[t % 32] + id; t = Math.floor(t / 32); }}
                for (let i = 0; i < 16; i++) id += abc[Math.floor(Math.random() * 32)];
                r = await call('/rewards/' + rw.id + '/redeem', {{ method: 'POST', body: JSON.stringify({{ transaction_id: id, message: '' }}) }});
                return JSON.stringify({{ points, redeemed: r.ok, title: rw.title, cost: rw.cost }});
              }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
            }})({args})";

            return await EvalAsyncJsonInView(slot.View, script);
        }

        private WebView2 HostPageForSite(string site)
        {
            var slots = site == "twitch" ? TwitchSlots : KickSlots;
            return slots.FirstOrDefault(s => !string.IsNullOrEmpty(s.Channel))?.View ?? slots.FirstOrDefault()?.View;
        }

        public async Task<LiveChannelPointsInfo> ReadChannelRewardsAsync(string site, string channel)
        {
            var (token, device) = await GetCredentialsAsync(site);
            var hostView = HostPageForSite(site);
            if (string.IsNullOrEmpty(token) || hostView?.CoreWebView2 == null) return null;

            string args = json.Serialize(new
            {
                api = site == "twitch" ? "https://gql.twitch.tv" : "https://kick.com",
                clientId = TwitchClientId,
                token,
                device = device ?? "",
                channel,
                words = new[] { @"\bxp\b", "captur", "lure|shiny" }
            });

            string script = site == "twitch"
                ? $@"(async a => {{
                    const base = {{ 'Client-Id': a.clientId, Authorization: 'OAuth ' + a.token, 'Content-Type': 'text/plain;charset=UTF-8', ...(a.device ? {{ 'X-Device-Id': a.device }} : {{}}) }};
                    let integrity = null;
                    const gql = async (query, variables) => {{
                      for (let i = 0; i < 2; i++) {{
                        const r = await fetch(a.api + '/gql', {{ method: 'POST', cache: 'no-cache', headers: integrity ? {{ ...base, 'Client-Integrity': integrity }} : base, body: JSON.stringify({{ query, variables }}) }});
                        if (!r.ok) return {{ failed: 'HTTP ' + r.status }};
                        const j = await r.json();
                        const ch = !!j?.extensions?.challenge || (j?.errors || []).some(e => e?.extensions?.code === 'IntegrityCheckFailed');
                        if (!ch) return j;
                        if (integrity) return {{ failed: 'integrity' }};
                        const t = await fetch(a.api + '/integrity', {{ method: 'POST', cache: 'no-cache', headers: base }});
                        const tj = t.ok ? await t.json() : null;
                        if (!tj?.token) return {{ failed: 'integrity ' + t.status }};
                        integrity = tj.token;
                      }}
                    }};
                    const kinds = ['xp', 'capture', 'lure'];
                    const pick = all => a.words.flatMap((w, idx) => {{
                      const rx = new RegExp(w, 'i');
                      return all.filter(r => rx.test(r.title) && /pokeidle/i.test(r.title + ' ' + (r.prompt || ''))).sort((x, y) => x.cost - y.cost).map(r => ({{ ...r, kind: kinds[idx] }}));
                    }});
                    try {{
                      const j = await gql('query($login:String!){{user(login:$login){{id channel{{self{{communityPoints{{balance}}}} communityPointsSettings{{customRewards{{id title prompt cost isEnabled isPaused isInStock cooldownExpiresAt}}}}}}}}}}', {{ login: a.channel }});
                      const u = j?.data?.user;
                      if (!u?.channel) return JSON.stringify({{ error: 'canal não encontrado' }});
                      const pts = u.channel.self?.communityPoints?.balance;
                      const all = (u.channel.communityPointsSettings?.customRewards || []).filter(r => r.isEnabled).map(r => ({{
                        id: r.id, title: r.title || '', prompt: r.prompt || '', cost: r.cost,
                        blocked: r.isPaused ? 'pausado' : !r.isInStock ? 'esgotado' : r.cooldownExpiresAt ? 'cooldown' : ''
                      }}));
                      return JSON.stringify({{ channelId: u.id, points: typeof pts === 'number' ? pts : null, rewards: pick(all) }});
                    }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
                  }})({args})"
                : $@"(async a => {{
                    const head = {{ Accept: 'application/json', 'x-app-platform': 'web', Authorization: 'Bearer ' + a.token }};
                    const ch = a.api + '/api/v2/channels/' + encodeURIComponent(a.channel);
                    const get = async u => {{ try {{ const r = await fetch(u, {{ cache: 'no-cache', credentials: 'include', headers: head }}); return r.ok ? await r.json().catch(() => null) : null; }} catch {{ return null; }} }};
                    const kinds = ['xp', 'capture', 'lure'];
                    const pick = all => a.words.flatMap((w, idx) => {{
                      const rx = new RegExp(w, 'i');
                      return all.filter(r => rx.test(r.title) && /pokeidle/i.test(r.title + ' ' + (r.about || ''))).sort((x, y) => x.cost - y.cost).map(r => ({{ ...r, kind: kinds[idx] }}));
                    }});
                    try {{
                      const [pts, rws] = await Promise.all([get(ch + '/points'), get(ch + '/rewards')]);
                      const p = pts?.data?.points;
                      const all = (rws?.data || []).filter(r => r.is_enabled).map(r => ({{
                        id: String(r.id), title: r.title || '', prompt: '', about: r.description || '', cost: r.cost,
                        blocked: r.is_paused ? 'pausado' : ''
                      }}));
                      return JSON.stringify({{ channelId: a.channel, points: typeof p === 'number' ? p : null, rewards: pick(all) }});
                    }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
                  }})({args})";

            var res = await EvalAsyncJsonInView(hostView, script);
            if (res == null) return null;

            var info = new LiveChannelPointsInfo
            {
                site = site,
                channel = channel,
                channelId = res.TryGetValue("channelId", out var cid) ? Convert.ToString(cid) : "",
                error = res.TryGetValue("error", out var er) ? Convert.ToString(er) : ""
            };
            if (res.TryGetValue("points", out var pVal) && pVal != null)
                info.points = Convert.ToInt32(pVal);

            if (res.TryGetValue("rewards", out var rwObj) && rwObj is System.Collections.IEnumerable rwList)
            {
                foreach (var item in rwList)
                {
                    if (item is Dictionary<string, object> r)
                    {
                        int cost = r.TryGetValue("cost", out var cVal) && cVal != null ? Convert.ToInt32(cVal) : 0;
                        string blk = r.TryGetValue("blocked", out var bVal) && bVal != null ? Convert.ToString(bVal) : "";
                        info.rewards.Add(new LiveRewardPackage
                        {
                            id = r.TryGetValue("id", out var idVal) ? Convert.ToString(idVal) : "",
                            kind = r.TryGetValue("kind", out var kVal) ? Convert.ToString(kVal) : "",
                            title = r.TryGetValue("title", out var tVal) ? Convert.ToString(tVal) : "",
                            prompt = r.TryGetValue("prompt", out var prVal) ? Convert.ToString(prVal) : "",
                            cost = cost,
                            blocked = blk,
                            affordable = info.points.HasValue && info.points.Value >= cost && string.IsNullOrEmpty(blk)
                        });
                    }
                }
            }
            return info;
        }

        public async Task<string> RedeemPackageAsync(string site, string channel, string rewardId, int cost, string title, string channelId, string prompt)
        {
            var (token, device) = await GetCredentialsAsync(site);
            var hostView = HostPageForSite(site);
            if (string.IsNullOrEmpty(token) || hostView?.CoreWebView2 == null)
                return $"Faça login na {(site == "twitch" ? "Twitch" : "Kick")} nesta conta";

            string args = json.Serialize(new
            {
                api = site == "twitch" ? "https://gql.twitch.tv" : "https://kick.com",
                clientId = TwitchClientId,
                token,
                device = device ?? "",
                channel,
                channelId,
                rewardId,
                cost,
                title,
                prompt = string.IsNullOrEmpty(prompt) ? null : prompt
            });

            string script = site == "twitch"
                ? $@"(async a => {{
                    const base = {{ 'Client-Id': a.clientId, Authorization: 'OAuth ' + a.token, 'Content-Type': 'text/plain;charset=UTF-8', ...(a.device ? {{ 'X-Device-Id': a.device }} : {{}}) }};
                    let integrity = null;
                    const gql = async (query, variables) => {{
                      for (let i = 0; i < 2; i++) {{
                        const r = await fetch(a.api + '/gql', {{ method: 'POST', cache: 'no-cache', headers: integrity ? {{ ...base, 'Client-Integrity': integrity }} : base, body: JSON.stringify({{ query, variables }}) }});
                        if (!r.ok) return {{ failed: 'HTTP ' + r.status }};
                        const j = await r.json();
                        const ch = !!j?.extensions?.challenge || (j?.errors || []).some(e => e?.extensions?.code === 'IntegrityCheckFailed');
                        if (!ch) return j;
                        if (integrity) return {{ failed: 'integrity' }};
                        const t = await fetch(a.api + '/integrity', {{ method: 'POST', cache: 'no-cache', headers: base }});
                        const tj = t.ok ? await t.json() : null;
                        if (!tj?.token) return {{ failed: 'integrity ' + t.status }};
                        integrity = tj.token;
                      }}
                    }};
                    try {{
                      const tx = [...crypto.getRandomValues(new Uint8Array(16))].map(b => b.toString(16).padStart(2, '0')).join('');
                      const r = await gql('mutation($i:RedeemCommunityPointsCustomRewardInput!){{redeemCommunityPointsCustomReward(input:$i){{redemption{{id}} error{{code}}}}}}',
                        {{ i: {{ channelID: a.channelId, cost: a.cost, prompt: a.prompt, rewardID: a.rewardId, title: a.title, transactionID: tx }} }});
                      const p = r?.data?.redeemCommunityPointsCustomReward;
                      if (p && !p.error && !r.errors) return JSON.stringify({{ redeemed: true }});
                      return JSON.stringify({{ error: r?.failed || p?.error?.code || r?.errors?.[0]?.message || 'recusado' }});
                    }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
                  }})({args})"
                : $@"(async a => {{
                    const head = {{ Accept: 'application/json', 'x-app-platform': 'web', Authorization: 'Bearer ' + a.token, 'Content-Type': 'application/json' }};
                    const ch = a.api + '/api/v2/channels/' + encodeURIComponent(a.channel);
                    try {{
                      const abc = '0123456789ABCDEFGHJKMNPQRSTVWXYZ'; let t = Date.now(), id = '';
                      for (let i = 0; i < 10; i++) {{ id = abc[t % 32] + id; t = Math.floor(t / 32); }}
                      for (let i = 0; i < 16; i++) id += abc[Math.floor(Math.random() * 32)];
                      const r = await fetch(ch + '/rewards/' + encodeURIComponent(a.rewardId) + '/redeem', {{ method: 'POST', cache: 'no-cache', credentials: 'include', headers: head, body: JSON.stringify({{ transaction_id: id, message: '' }}) }});
                      if (r.ok) return JSON.stringify({{ redeemed: true }});
                      return JSON.stringify({{ error: 'HTTP ' + r.status }});
                    }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
                  }})({args})";

            var res = await EvalAsyncJsonInView(hostView, script);
            if (res != null && res.TryGetValue("redeemed", out var ok) && ok is bool b && b) return null;
            return res != null && res.TryGetValue("error", out var er) ? Convert.ToString(er) : "sem resposta do player";
        }

        public void DisposeHost()
        {
            allowClose = true;
            try
            {
                window.Close();
                window.Dispose();
            }
            catch { }
        }
    }
}
