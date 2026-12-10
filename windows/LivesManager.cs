using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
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
    public long? confirmedAt { get; set; }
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
        const videos = Array.from(document.querySelectorAll('video'));
        const v = videos.find(video => !video.paused && !video.ended && video.readyState >= 2)
               || videos.find(video => !video.ended && video.readyState >= 2);
        if (!v) return -1;
        v.muted = true;
        if (v.paused) v.play().catch(() => {});
        return !v.paused && !v.ended ? v.currentTime : -1;
      } catch { return -1; }
    })()";

    private readonly LocalStore store;
    private readonly Action onStateChanged;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
    private readonly Dictionary<int, LiveAccountHost> hosts = new Dictionary<int, LiveAccountHost>();
    private readonly Dictionary<string, OfficialStreamerInfo> officialTwitch = new Dictionary<string, OfficialStreamerInfo>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OfficialStreamerInfo> officialKick = new Dictionary<string, OfficialStreamerInfo>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (bool? live, DateTime at)> liveCache =
        new Dictionary<string, (bool?, DateTime)>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> redeemLog = new List<string>();
    private readonly Timer assignTimer = new Timer { Interval = 35000 };
    private readonly System.Threading.SemaphoreSlim syncGate = new System.Threading.SemaphoreSlim(1, 1);
    private readonly Timer pointsTimer = new Timer { Interval = 75000 };
    private readonly string logFilePath;
    private readonly LivePointsHistory pointsHistory;
    private Appearance palette;
    private bool checkingAssign, checkingPlayback, checkingPoints, disposed;
    internal IEnumerable<CoreWebView2Environment> BrowserEnvironments => hosts.Values.Select(host => host.Environment);

    public LivesManager(LocalStore store, Action onStateChanged)
    {
        this.store = store;
        this.onStateChanged = onStateChanged;
        palette = new Appearance(store.Data.Theme);
        logFilePath = Path.Combine(store.Root, "resgates.log");
        pointsHistory = new LivePointsHistory(Path.Combine(store.Root, "variacoes-lives.json"));
        if (File.Exists(logFilePath))
        {
            try
            {
                var lines = File.ReadAllLines(logFilePath, Encoding.UTF8).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
                redeemLog.AddRange(lines.Skip(Math.Max(0, lines.Length - 150)));
            }
            catch { }
        }
        assignTimer.Tick += async (_, __) => await Task.WhenAll(RunWatchdogAsync(), RunAssignmentAsync());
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
        if (changed) _ = RunAssignmentAsync();
    }

    public async Task SyncAccountsAsync()
    {
        await syncGate.WaitAsync();
        try
        {
            if (disposed) return;
            var active = ActiveLiveAccounts().ToArray();
            var activeLiveSlots = new HashSet<int>(active.Select(opt => opt.ProfileSlot));
            foreach (var slot in hosts.Keys.Where(k => !activeLiveSlots.Contains(k)).ToArray())
            {
                hosts[slot].DisposeHost();
                hosts.Remove(slot);
            }
            foreach (var opt in active)
            {
                if (!hosts.TryGetValue(opt.ProfileSlot, out var host))
                {
                    host = new LiveAccountHost(opt, store, palette);
                    hosts[opt.ProfileSlot] = host;
                    await host.EnsureInitializedAsync();
                }
                if (disposed) return;
                host.UpdateTitle(opt.Name);
            }
            await RunAssignmentAsync();
            onStateChanged?.Invoke();
        }
        finally { syncGate.Release(); }
    }

    private IEnumerable<SessionOptions> ActiveLiveAccounts() =>
        store.Data.ActiveAccountIndices().Select(i => store.Data.Accounts[i]).Where(opt => opt.LivesEnabled && !opt.Off);

    public async Task ShowLivesWindowAsync(int accountIndex, string initialTab = null)
    {
        if (!store.Data.ActiveAccountIndices().Contains(accountIndex)) return;
        var opt = store.Data.Accounts[accountIndex];
        if (!opt.LivesEnabled)
        {
            opt.LivesEnabled = true;
            store.Save();
        }
        await SyncAccountsAsync();
        if (hosts.TryGetValue(opt.ProfileSlot, out var host) && IsCurrentHost(opt, host))
        {
            host.Reveal(initialTab);
            _ = ScanHostPointsAsync(opt, host, allowAutomatic: false);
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

    private bool? ChannelLiveStatus(string site, string channel)
    {
        var official = site == "twitch" ? officialTwitch : officialKick;
        if (official.TryGetValue(channel, out var status)) return status.live;
        return liveCache.TryGetValue(site + ":" + channel, out var cached) && DateTime.UtcNow - cached.at < TimeSpan.FromSeconds(55)
            ? cached.live : null;
    }

    private bool IsChannelLive(string site, string channel) => ChannelLiveStatus(site, channel) != false;

    private string[] ChannelsDueForProbe(string site, List<string> channels)
    {
        var official = site == "twitch" ? officialTwitch : officialKick;
        var cutoff = DateTime.UtcNow.AddSeconds(-55);
        return channels.Where(channel => !official.ContainsKey(channel) &&
            (!liveCache.TryGetValue(site + ":" + channel, out var cached) || cached.at <= cutoff)).ToArray();
    }

    private async Task ProbeTwitchLiveAsync(List<string> candidates)
    {
        var channels = ChannelsDueForProbe("twitch", candidates);
        if (channels.Length == 0) return;
        var found = await Task.Run(() =>
        {
            var statuses = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var serializer = new JavaScriptSerializer();
                string body = serializer.Serialize(new
                {
                    query = "query($l:[String!]){users(logins:$l){login stream{id}}}",
                    variables = new { l = channels.ToArray() }
                });
                var request = WebRequest.CreateHttp("https://gql.twitch.tv/gql");
                request.Timeout = 6000;
                request.ReadWriteTimeout = 6000;
                request.Method = "POST";
                request.ContentType = "application/json; charset=utf-8";
                request.Headers["Client-Id"] = TwitchClientId;
                byte[] payload = Encoding.UTF8.GetBytes(body);
                using (var stream = request.GetRequestStream()) stream.Write(payload, 0, payload.Length);
                using var response = request.GetResponse();
                using var reader = new StreamReader(response.GetResponseStream());
                var parsed = serializer.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                if (parsed != null && parsed.TryGetValue("data", out var dObj) && dObj is Dictionary<string, object> data &&
                    data.TryGetValue("users", out var uObj) && uObj is System.Collections.IEnumerable users)
                {
                    foreach (var item in users)
                    {
                        if (item is Dictionary<string, object> user && user.TryGetValue("login", out var value) &&
                            value is string login && user.TryGetValue("stream", out var stream))
                            statuses[login] = stream != null;
                    }
                }
            }
            catch { }
            return statuses;
        });
        foreach (string channel in channels)
            liveCache["twitch:" + channel] = (found.TryGetValue(channel, out bool live) ? (bool?)live : null, DateTime.UtcNow);
    }

    private async Task ProbeKickLiveAsync(List<string> candidates)
    {
        var channels = ChannelsDueForProbe("kick", candidates);
        var results = await Task.WhenAll(channels.Select(channel => Task.Run(() =>
        {
            bool? live = null;
            try
            {
                var request = WebRequest.CreateHttp("https://kick.com/api/v2/channels/" + Uri.EscapeDataString(channel));
                request.Timeout = 6000;
                request.ReadWriteTimeout = 6000;
                using var response = request.GetResponse();
                using var reader = new StreamReader(response.GetResponseStream());
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                if (data != null && data.TryGetValue("livestream", out var stream))
                {
                    if (stream == null) live = false;
                    else if (stream is Dictionary<string, object> metadata &&
                        metadata.TryGetValue("is_live", out var value) && value is bool active) live = active;
                }
                if (!live.HasValue && data != null && data.TryGetValue("is_live", out var flag) && flag is bool status)
                    live = status;
            }
            catch { }
            return (channel, live);
        })));
        foreach (var result in results)
            liveCache["kick:" + result.channel] = (result.live, DateTime.UtcNow);
    }

    private async Task RunAssignmentAsync()
    {
        if (checkingAssign || disposed || hosts.Count == 0) return;
        checkingAssign = true;
        try
        {
            var twitchChannels = MergedChannels("twitch");
            var kickChannels = MergedChannels("kick");
            await Task.WhenAll(ProbeTwitchLiveAsync(twitchChannels), ProbeKickLiveAsync(kickChannels));

            foreach (var opt in ActiveLiveAccounts().ToArray())
            {
                if (!hosts.TryGetValue(opt.ProfileSlot, out var host) || !IsCurrentHost(opt, host)) continue;

                await host.EnsureInitializedAsync();
                foreach (var site in new[] { "twitch", "kick" })
                {
                    var credentials = await host.GetCredentialsAsync(site);
                    if (!IsCurrentHost(opt, host)) break;
                    UpdatePointSession(opt.ProfileSlot, host, site, credentials.token);
                }
                if (!IsCurrentHost(opt, host)) continue;

                var twitchAssigned = PickSlotTargets(host, "twitch", twitchChannels, opt.TwitchSlotChoices, store.Data.TwitchSlotCount);
                var kickAssigned = PickSlotTargets(host, "kick", kickChannels, opt.KickSlotChoices, store.Data.KickSlotCount);

                host.AssignPlayers("twitch", twitchAssigned);
                host.AssignPlayers("kick", kickAssigned);
            }
            onStateChanged?.Invoke();
        }
        catch { }
        finally { checkingAssign = false; }
    }

    private async Task RunWatchdogAsync()
    {
        if (checkingPlayback || disposed || hosts.Count == 0) return;
        checkingPlayback = true;
        try
        {
            await Task.WhenAll(ActiveLiveAccounts().Where(opt => hosts.ContainsKey(opt.ProfileSlot))
                .Select(opt => hosts[opt.ProfileSlot].WatchdogStepAsync()).ToArray());
            if (!disposed) onStateChanged?.Invoke();
        }
        finally { checkingPlayback = false; }
    }

    private List<(string channel, string reason)> PickSlotTargets(LiveAccountHost host, string site, List<string> channels,
        string[] settings, int slotCount)
    {
        int count = Math.Max(1, Math.Min(2, slotCount));
        var choices = Enumerable.Range(0, count).Select(i => ChoiceAt(settings, i)).ToArray();
        var slots = site == "kick" ? host.KickSlots : host.TwitchSlots;
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var retained = slots.Take(count).Select((slot, index) =>
        {
            string choice = choices[index];
            bool manualTargetAvailable = channels.Contains(choice) && ChannelLiveStatus(site, choice) == true &&
                !slots.Any(existing => existing.Channel == choice);
            return slot.Continuity.RetainedChannel(slot.Channel, choice, ChannelLiveStatus(site, slot.Channel),
                slot.Playing, manualTargetAvailable, now);
        }).ToArray();
        return SelectLiveSlots(channels, choices, retained, channel => IsChannelLive(site, channel), host.RememberedPlayer(site));
    }

    private static string ChoiceAt(string[] choices, int slot) =>
        choices != null && slot < choices.Length && !string.IsNullOrWhiteSpace(choices[slot])
            ? choices[slot].Trim().ToLowerInvariant() : "auto";

    internal static List<(string channel, string reason)> SelectLiveSlots(List<string> channels, string[] choices,
        string[] retained, Func<string, bool> isLive, LiveViewerSelection.Player preferred = null)
    {
        int count = choices.Length;
        var assigned = new string[count];
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Reserve(string channel, int slot)
        {
            if (choices[slot] != "off" && string.IsNullOrEmpty(assigned[slot]) &&
                !string.IsNullOrEmpty(channel) && used.Add(channel)) assigned[slot] = channel;
        }
        for (int s = 0; s < count && s < retained.Length; s++) Reserve(retained[s], s);
        for (int s = 0; s < count; s++)
        {
            string choice = choices[s];
            if (choice != "auto" && choice != "off" && isLive(choice)) Reserve(choice, s);
        }
        if (preferred != null && preferred.Index >= 0 && preferred.Index < count &&
            channels.Contains(preferred.Channel) && isLive(preferred.Channel))
            Reserve(preferred.Channel, preferred.Index);
        for (int s = 0; s < count; s++)
            if (choices[s] != "off" && string.IsNullOrEmpty(assigned[s]))
                Reserve(channels.FirstOrDefault(c => isLive(c) && !used.Contains(c)), s);

        return assigned.Select((channel, slot) =>
        {
            string choice = choices[slot];
            if (choice == "off") return ("", "desligada");
            if (string.IsNullOrEmpty(channel)) return ("", "nenhum ao vivo");
            if (choice == channel) return (channel, "fixado");
            return (channel, choice == "auto" ? "auto" : "cobrindo " + choice);
        }).ToList();
    }

    public async Task RefreshAccountPointsAsync(int accountIndex)
    {
        if (accountIndex < 0 || accountIndex >= store.Data.Accounts.Length) return;
        var opt = store.Data.Accounts[accountIndex];
        if (!hosts.TryGetValue(opt.ProfileSlot, out var host)) return;
        await ScanHostPointsAsync(opt, host, allowAutomatic: false);
        onStateChanged?.Invoke();
    }

    private async Task RunPointsCycleAsync()
    {
        if (checkingPoints || disposed || hosts.Count == 0) return;
        checkingPoints = true;
        try
        {
            foreach (var opt in ActiveLiveAccounts().ToArray())
            {
                if (!hosts.TryGetValue(opt.ProfileSlot, out var host) || !IsCurrentHost(opt, host)) continue;
                await ScanHostPointsAsync(opt, host);
            }
            onStateChanged?.Invoke();
        }
        catch { }
        finally { checkingPoints = false; }
    }

    private async Task ScanHostPointsAsync(SessionOptions opt, LiveAccountHost host, bool allowAutomatic = true)
    {
        if (host.RefreshingPoints)
        {
            host.RefreshAfterRedeem |= !allowAutomatic;
            return;
        }

        host.RefreshingPoints = true;
        try
        {
            do
            {
                host.RefreshAfterRedeem = false;
                await ScanSitePointsAsync(opt, host, "twitch", allowAutomatic);
                await ScanSitePointsAsync(opt, host, "kick", allowAutomatic);
                pointsHistory.Save();
                allowAutomatic = false;
            }
            while (host.RefreshAfterRedeem && IsCurrentHost(opt, host));
        }
        finally { host.RefreshingPoints = false; }
    }

    private bool IsCurrentHost(SessionOptions opt, LiveAccountHost host) =>
        !disposed && hosts.TryGetValue(opt.ProfileSlot, out var current) && current == host && ActiveLiveAccounts().Contains(opt);

    private void UpdatePointSession(int profile, LiveAccountHost host, string site, string token)
    {
        string session = null;
        if (!string.IsNullOrEmpty(token))
        {
            using var sha = SHA256.Create();
            session = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(token)));
        }
        host.PointSessions.TryGetValue(site, out var previousSession);
        if (previousSession != session)
        {
            pointsHistory.ResetSession(profile, site);
            if (session == null) host.PointSessions.Remove(site);
            else host.PointSessions[site] = session;
            ClearChannelPoints(host, site);
        }
        if (site == "twitch") host.TwitchLogged = session != null;
        else host.KickLogged = session != null;
    }

    private async Task ScanSitePointsAsync(SessionOptions opt, LiveAccountHost host, string site, bool allowAutomatic)
    {
        if (!IsCurrentHost(opt, host)) return;
        bool twitch = site == "twitch";
        var credentials = await host.GetCredentialsAsync(site);
        if (!IsCurrentHost(opt, host)) return;
        UpdatePointSession(opt.ProfileSlot, host, site, credentials.token);
        if (string.IsNullOrEmpty(credentials.token)) return;

        var slots = (twitch ? host.TwitchSlots : host.KickSlots).Where(s => !string.IsNullOrEmpty(s.Channel)).ToArray();
        if (allowAutomatic)
            await RunAutomaticActionsAsync(opt, host, site, slots);

        var channels = slots.Select(s => s.Channel)
            .Concat(MergedChannels(site).Where(c => !twitch || IsChannelLive(site, c)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(twitch ? 8 : 6).ToArray();
        if (channels.Length == 0 || !IsCurrentHost(opt, host)) return;

        var view = await host.PointViewAsync(site);
        var results = new List<LiveChannelPointsInfo>();
        foreach (var channel in channels)
        {
            if (!IsCurrentHost(opt, host)) return;
            results.Add(await host.ReadChannelRewardsAsync(view, site, channel, credentials));
        }
        var currentCredentials = await host.GetCredentialsAsync(site);
        if (!IsCurrentHost(opt, host)) return;
        if (currentCredentials.token != credentials.token)
        {
            UpdatePointSession(opt.ProfileSlot, host, site, currentCredentials.token);
            return;
        }

        ClearChannelPoints(host, site);
        foreach (var info in results)
        {
            var balance = pointsHistory.Observe(opt.ProfileSlot, site, info.channel,
                string.IsNullOrEmpty(info.error) ? info.points : null);
            info.points = balance?.value;
            info.confirmedAt = balance?.timestamp;
            host.PointsByChannel[site + ":" + info.channel] = info;
        }
    }

    private static void ClearChannelPoints(LiveAccountHost host, string site)
    {
        foreach (var key in host.PointsByChannel.Keys.Where(k => k.StartsWith(site + ":", StringComparison.Ordinal)).ToArray())
            host.PointsByChannel.Remove(key);
    }

    private async Task RunAutomaticActionsAsync(SessionOptions opt, LiveAccountHost host, string site, PlayerSlot[] slots)
    {
        foreach (var slot in slots)
        {
            if (!IsCurrentHost(opt, host) || opt.Off || !opt.LivesEnabled) return;
            var channel = slot.Channel;
            var result = site == "twitch"
                ? await host.PollTwitchSlotPointsAsync(slot, store.Data.ClaimTwitchChest, opt.AutoRedeemTwitch)
                : await host.PollKickSlotPointsAsync(slot, opt.AutoRedeemKick);
            if (result == null) continue;
            if (result.TryGetValue("claimed", out var claimed) && claimed is true)
                AppendLog($"{opt.Name} · Twitch/{channel}: coleta de baú confirmada pela Twitch");
            if (result.TryGetValue("redeemed", out var redeemed) && redeemed is true)
                AppendLog($"{opt.Name} · {site}/{channel}: resgatou {result["title"]} (-{result["cost"]} pts)");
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
            await ScanHostPointsAsync(opt, host, allowAutomatic: false);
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
        var twitchList = MergedChannels("twitch");
        var kickList = MergedChannels("kick");

        var perAccount = new List<object>();
        int totalPlaying = 0, totalRedeemable = 0;

        foreach (int i in store.Data.ActiveAccountIndices())
        {
            var opt = store.Data.Accounts[i];
            hosts.TryGetValue(opt.ProfileSlot, out var host);
            int playing = host != null && opt.LivesEnabled && !opt.Off ? host.PlayingCount : 0;
            int redeemable = host != null ? host.PointsByChannel.Values.Count(c =>
                string.IsNullOrEmpty(c.error) && c.rewards.Any(r => r.affordable && string.IsNullOrEmpty(r.blocked))) : 0;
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
                twitchSlots = host?.TwitchSlots.Select(s => s.SidebarState()).ToArray() ?? Array.Empty<object>(),
                kickSlots = host?.KickSlots.Select(s => s.SidebarState()).ToArray() ?? Array.Empty<object>(),
                channels = host?.PointsByChannel.Values.OrderByDescending(c => c.rewards.Any(r => r.affordable)).ThenByDescending(c => c.points ?? -1).ToArray() ?? Array.Empty<LiveChannelPointsInfo>(),
                pointHistory = pointsHistory.ForProfile(opt.ProfileSlot)
            });
        }

        return new
        {
            claimChest = store.Data.ClaimTwitchChest,
            twitchChannels = twitchList.ToArray(),
            kickChannels = kickList.ToArray(),
            totalPlaying,
            totalRedeemable,
            pointHistoryError = pointsHistory.SaveFailed,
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
        public bool Checked;
        public ulong? NavigationId;
        public bool Navigating => NavigationId.HasValue;
        public int Generation;
        public double LastVideoTime = -1;
        public long? StalledSince;
        public readonly LiveContinuity Continuity = new LiveContinuity();

        public object SidebarState() => new { index = Index, channel = Channel, reason = Reason, playing = Playing, @checked = Checked };

        public void ResetPlayback()
        {
            Generation++;
            Playing = false;
            Checked = false;
            LastVideoTime = -1;
            StalledSince = null;
        }
    }

    private sealed class LiveAccountHost
    {
        private readonly int profileSlot;
        private readonly LocalStore store;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        private readonly Form window;
        private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TabControl twitchTabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TabControl kickTabs = new TabControl { Dock = DockStyle.Fill };
        private readonly LiveViewerSelection selection;
        private WebView2 twitchLoginView;
        private WebView2 kickLoginView;
        private CoreWebView2Environment env;
        public CoreWebView2Environment Environment => env;
        private Task initializing;
        private bool viewsReady, updatingTabs, allowClose;

        public readonly List<PlayerSlot> TwitchSlots = new List<PlayerSlot>();
        public readonly List<PlayerSlot> KickSlots = new List<PlayerSlot>();
        public readonly Dictionary<string, LiveChannelPointsInfo> PointsByChannel = new Dictionary<string, LiveChannelPointsInfo>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> PointSessions = new Dictionary<string, string>();
        public bool RefreshingPoints;
        public bool RefreshAfterRedeem;
        public bool TwitchLogged { get; set; }
        public bool KickLogged { get; set; }
        public int PlayingCount => TwitchSlots.Concat(KickSlots).Count(s => s.Playing);

        public LiveAccountHost(SessionOptions options, LocalStore store, Appearance palette)
        {
            profileSlot = options.ProfileSlot;
            selection = options.LiveView ??= new LiveViewerSelection();
            this.store = store;
            window = new Form
            {
                Text = $"Lives (Twitch & Kick) · Conta {profileSlot}",
                Size = new Size(1060, 720),
                StartPosition = FormStartPosition.CenterScreen,
                ShowInTaskbar = false
            };
            window.Controls.Add(tabs);
            var twitchPage = new TabPage("Twitch");
            twitchPage.Controls.Add(twitchTabs);
            var kickPage = new TabPage("Kick");
            kickPage.Controls.Add(kickTabs);
            tabs.TabPages.AddRange(new[] { twitchPage, kickPage });
            tabs.AccessibleName = "Provedor da live";
            twitchTabs.AccessibleName = "Players da Twitch";
            kickTabs.AccessibleName = "Players da Kick";
            tabs.SelectedIndexChanged += (_, __) =>
            {
                if (viewsReady && !updatingTabs) SelectLiveView(SelectedSite);
            };
            twitchTabs.SelectedIndexChanged += (_, __) => PlayerTabChanged("twitch");
            kickTabs.SelectedIndexChanged += (_, __) => PlayerTabChanged("kick");
            window.VisibleChanged += (_, __) => UpdateLoginMuted();
            window.Resize += (_, __) => UpdateLoginMuted();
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

        private void UpdateLoginMuted()
        {
            bool visible = window.Visible && window.WindowState != FormWindowState.Minimized;
            SetLoginMuted(twitchLoginView, !visible || SelectedSite != "twitch" || twitchTabs.SelectedIndex != 0);
            SetLoginMuted(kickLoginView, !visible || SelectedSite != "kick" || kickTabs.SelectedIndex != 0);
        }

        private static void SetLoginMuted(WebView2 view, bool muted)
        {
            if (view == null || view.IsDisposed || view.CoreWebView2 == null) return;
            if (view.CoreWebView2.IsMuted != muted) view.CoreWebView2.IsMuted = muted;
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
            switch (tabKey)
            {
                case "twitch-login": SelectLiveView("twitch", 0); break;
                case "kick-login": SelectLiveView("kick", 0); break;
                case "twitch-slot-1": SelectLiveView("twitch", 1); break;
                case "twitch-slot-2": SelectLiveView("twitch", 2); break;
                case "kick-slot-1": SelectLiveView("kick", 1); break;
                case "kick-slot-2": SelectLiveView("kick", 2); break;
                default: SelectLiveView(selection.Site == "kick" ? "kick" : "twitch"); break;
            }
            window.ShowInTaskbar = true;
            if (!window.Visible) window.Show();
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
            window.BringToFront();
        }

        private string SelectedSite => tabs.SelectedIndex == 1 ? "kick" : "twitch";
        private TabControl SiteTabs(string site) => site == "kick" ? kickTabs : twitchTabs;
        private List<PlayerSlot> SiteSlots(string site) => site == "kick" ? KickSlots : TwitchSlots;
        public LiveViewerSelection.Player RememberedPlayer(string site) => selection.ForSite(site);

        private void SelectLiveView(string site, int? page = null)
        {
            var playerTabs = SiteTabs(site);
            int index = page ?? (RememberedPlayer(site).ResolveIndex(SiteSlots(site).Select(slot => slot.Channel).ToArray()) + 1);
            if (index < 0 || index >= playerTabs.TabPages.Count) return;
            updatingTabs = true;
            try
            {
                tabs.SelectedIndex = site == "kick" ? 1 : 0;
                playerTabs.SelectedIndex = index;
            }
            finally { updatingTabs = false; }
            PlayerTabChanged(site);
        }

        private void PlayerTabChanged(string site)
        {
            if (!viewsReady || updatingTabs || SelectedSite != site) return;
            int index = SiteTabs(site).SelectedIndex - 1;
            var slots = SiteSlots(site);
            if (index >= 0 && index < slots.Count) RememberLiveView(site, slots[index]);
            if (index == -1)
            {
                var core = (site == "kick" ? kickLoginView : twitchLoginView)?.CoreWebView2;
                if (core != null && (string.IsNullOrEmpty(core.Source) || core.Source == "about:blank"))
                    core.Navigate(site == "kick" ? "https://kick.com/" : "https://www.twitch.tv/login");
            }
            UpdateLoginMuted();
        }

        private void RememberLiveView(string site, PlayerSlot slot)
        {
            if (!selection.Remember(site, slot.Index, slot.Channel)) return;
            try { store.Save(); }
            catch (IOException) { Trace.TraceWarning("Não foi possível salvar a aba de lives."); }
            catch (UnauthorizedAccessException) { Trace.TraceWarning("Não foi possível salvar a aba de lives."); }
        }

        public Task EnsureInitializedAsync() => initializing ??= InitializeViewsAsync();

        private async Task InitializeViewsAsync()
        {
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

            twitchLoginView = await CreateTabWebViewAsync("twitch", "Entrar", isPlayer: false);
            kickLoginView = await CreateTabWebViewAsync("kick", "Entrar", isPlayer: false);

            for (int i = 0; i < 2; i++)
                TwitchSlots.Add(await CreatePlayerAsync("twitch", i));
            for (int i = 0; i < 2; i++)
                KickSlots.Add(await CreatePlayerAsync("kick", i));
            viewsReady = true;
            UpdateLoginMuted();
        }

        private async Task<PlayerSlot> CreatePlayerAsync(string site, int index)
        {
            var view = await CreateTabWebViewAsync(site, $"Vaga {index + 1}", isPlayer: true);
            var slot = new PlayerSlot { Index = index, Site = site, View = view };
            view.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (e.Cancel) return;
                slot.NavigationId = e.NavigationId;
                slot.ResetPlayback();
            };
            view.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (slot.NavigationId == e.NavigationId) slot.NavigationId = null;
            };
            return slot;
        }

        private async Task<WebView2> CreateTabWebViewAsync(string site, string title, bool isPlayer)
        {
            var page = new TabPage(title);
            var view = new WebView2 { Dock = DockStyle.Fill };
            page.Controls.Add(view);
            SiteTabs(site).TabPages.Add(page);
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            core.IsMuted = true;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            await HideWebViewBrandAsync(core);

            if (isPlayer)
            {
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

        public async Task<(string token, string device)> GetCredentialsAsync(string site)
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

        public void AssignPlayers(string site, List<(string channel, string reason)> targets)
        {
            var slots = SiteSlots(site);
            var playerTabs = SiteTabs(site);
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                (string channel, string reason) target = i < targets.Count ? targets[i] : ("", "");
                slot.Reason = target.reason ?? "";
                if (string.Equals(slot.Channel, target.channel ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                slot.Channel = target.channel ?? "";
                slot.Continuity.ChannelChanged();
                slot.ResetPlayback();
                playerTabs.TabPages[i + 1].Text = string.IsNullOrEmpty(slot.Channel) ? $"Vaga {i + 1}" : slot.Channel;
                if (slot.View?.CoreWebView2 == null) continue;
                string url = string.IsNullOrEmpty(slot.Channel)
                    ? "about:blank"
                    : (site == "twitch"
                        ? $"https://player.twitch.tv/?channel={slot.Channel}&parent=twitch.tv&player=popout"
                        : $"https://player.kick.com/{slot.Channel}");
                slot.View.CoreWebView2.IsMuted = true;
                slot.View.CoreWebView2.Navigate(url);
            }
            int selected = playerTabs.SelectedIndex - 1;
            if (window.Visible && window.WindowState != FormWindowState.Minimized && SelectedSite == site &&
                selected >= 0 && selected < slots.Count && !string.IsNullOrEmpty(slots[selected].Channel))
                RememberLiveView(site, slots[selected]);
        }

        public async Task WatchdogStepAsync()
        {
            foreach (var slot in TwitchSlots.Concat(KickSlots))
            {
                if (string.IsNullOrEmpty(slot.Channel) || slot.View == null || slot.View.IsDisposed ||
                    slot.View.CoreWebView2 == null || slot.Navigating)
                {
                    slot.Playing = false;
                    continue;
                }
                int generation = slot.Generation;
                double currentTime = -1;
                try
                {
                    slot.View.CoreWebView2.IsMuted = true;
                    string raw = await slot.View.CoreWebView2.ExecuteScriptAsync(PlayWatchdogJs);
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                        parsed >= 0 && !double.IsInfinity(parsed)) currentTime = parsed;
                }
                catch { }
                if (generation != slot.Generation || slot.Navigating || slot.View.IsDisposed) continue;
                slot.Checked = slot.LastVideoTime >= 0 || currentTime < 0;
                slot.Playing = currentTime >= 0 && slot.LastVideoTime >= 0 && currentTime != slot.LastVideoTime;
                slot.LastVideoTime = currentTime;
                long now = Stopwatch.GetTimestamp();
                slot.StalledSince = slot.Playing ? (long?)null : slot.StalledSince ?? now;
                if (slot.StalledSince.HasValue && (now - slot.StalledSince.Value) / (double)Stopwatch.Frequency >= 90)
                {
                    slot.ResetPlayback();
                    try { slot.View.CoreWebView2?.Reload(); }
                    catch (InvalidOperationException) { }
                }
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

        public async Task<WebView2> PointViewAsync(string site)
        {
            bool twitch = site == "twitch";
            var login = twitch ? twitchLoginView : kickLoginView;
            var slots = twitch ? TwitchSlots : KickSlots;
            var hosts = twitch
                ? new[] { "twitch.tv", "www.twitch.tv", "player.twitch.tv" }
                : new[] { "kick.com", "www.kick.com", "player.kick.com" };
            bool Ready(WebView2 view) => view != null && !view.IsDisposed &&
                Uri.TryCreate(view.CoreWebView2?.Source, UriKind.Absolute, out var url) &&
                url.Scheme == Uri.UriSchemeHttps && hosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase);

            if (login != null && !login.IsDisposed && login.CoreWebView2 != null)
            {
                if (Ready(login)) return login;
                if (login.CoreWebView2.Source == "about:blank")
                    login.CoreWebView2.Navigate(twitch ? "https://www.twitch.tv/login" : "https://kick.com/");
                for (int i = 0; i < 20 && !login.IsDisposed; i++)
                {
                    await Task.Delay(200);
                    if (Ready(login)) return login;
                }
            }
            return slots.FirstOrDefault(s => !s.Navigating && !string.IsNullOrEmpty(s.Channel) && Ready(s.View))?.View;
        }

        public async Task<LiveChannelPointsInfo> ReadChannelRewardsAsync(WebView2 view, string site, string channel,
            (string token, string device) credentials)
        {
            var (token, device) = credentials;
            var info = new LiveChannelPointsInfo { site = site, channel = channel };
            if (view?.CoreWebView2 == null)
            {
                info.error = "Página da plataforma indisponível";
                return info;
            }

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
                    if (location.protocol !== 'https:' || !['www.twitch.tv', 'twitch.tv', 'player.twitch.tv'].includes(location.hostname)) return '';
                    const base = {{ 'Client-Id': a.clientId, Authorization: 'OAuth ' + a.token, 'Content-Type': 'text/plain;charset=UTF-8', ...(a.device ? {{ 'X-Device-Id': a.device }} : {{}}) }};
                    let integrity = null;
                    const gql = async (query, variables) => {{
                      for (let i = 0; i < 2; i++) {{
                        const r = await fetch(a.api + '/gql', {{ method: 'POST', cache: 'no-store', signal: AbortSignal.timeout(8000), headers: integrity ? {{ ...base, 'Client-Integrity': integrity }} : base, body: JSON.stringify({{ query, variables }}) }});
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
                      return JSON.stringify({{ channelId: u.id, points: Number.isSafeInteger(pts) && pts >= 0 ? pts : null, rewards: pick(all) }});
                    }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
                  }})({args})"
                : $@"(async a => {{
                    if (location.protocol !== 'https:' || !['kick.com', 'www.kick.com', 'player.kick.com'].includes(location.hostname)) return '';
                    const head = {{ Accept: 'application/json', 'x-app-platform': 'web', Authorization: 'Bearer ' + a.token }};
                    const ch = a.api + '/api/v2/channels/' + encodeURIComponent(a.channel);
                    const get = async u => {{ try {{ const r = await fetch(u, {{ cache: 'no-store', credentials: 'include', headers: head, signal: AbortSignal.timeout(8000) }}); return r.ok ? await r.json().catch(() => null) : null; }} catch {{ return null; }} }};
                    const kinds = ['xp', 'capture', 'lure'];
                    const pick = all => a.words.flatMap((w, idx) => {{
                      const rx = new RegExp(w, 'i');
                      return all.filter(r => rx.test(r.title) && /pokeidle/i.test(r.title + ' ' + (r.about || ''))).sort((x, y) => x.cost - y.cost).map(r => ({{ ...r, kind: kinds[idx] }}));
                    }});
                    try {{
                      const [pts, rws] = await Promise.all([get(ch + '/points'), get(ch + '/rewards')]);
                      const raw = pts?.data?.points ?? pts?.points;
                      const p = typeof raw === 'string' && /^[0-9]+$/.test(raw) ? Number(raw) : raw;
                      const rewards = rws?.data ?? rws;
                      const all = (Array.isArray(rewards) ? rewards : []).filter(r => r.is_enabled !== false).map(r => ({{
                        id: String(r.id), title: r.title || '', prompt: '', about: r.description || '', cost: r.cost,
                        blocked: r.is_paused ? 'pausado' : ''
                      }}));
                      return JSON.stringify({{ channelId: a.channel, points: Number.isSafeInteger(p) && p >= 0 ? p : null, rewards: pick(all) }});
                    }} catch (e) {{ return JSON.stringify({{ error: String(e) }}); }}
                  }})({args})";

            var res = await EvalAsyncJsonInView(view, script);
            if (res == null)
            {
                info.error = "Consulta de saldo indisponível";
                return info;
            }
            info.channelId = res.TryGetValue("channelId", out var cid) ? Convert.ToString(cid) : "";
            if (res.TryGetValue("points", out var pVal) && pVal is int amount && amount >= 0)
                info.points = amount;
            else
                info.error = site == "twitch" ? "A Twitch não retornou um saldo" : "A Kick não retornou um saldo";

            if (res.TryGetValue("rewards", out var rwObj) && rwObj is System.Collections.IEnumerable rwList)
            {
                foreach (var item in rwList)
                {
                    if (item is Dictionary<string, object> r)
                    {
                        if (!r.TryGetValue("cost", out var cVal) || !int.TryParse(Convert.ToString(cVal), out int cost) || cost < 0)
                            continue;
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
