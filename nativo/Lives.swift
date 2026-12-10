import AppKit
import CryptoKit
import WebKit

struct OfficialStreamerInfo {
    var channel: String
    var name: String
    var live: Bool
    var active: Bool
    var viewers: Int

    func toDict() -> [String: Any] {
        ["channel": channel, "name": name, "live": live, "active": active, "viewers": viewers]
    }
}

@MainActor
final class LivesManager: NSObject, NSWindowDelegate, WKNavigationDelegate {
    private static let twitchWebClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko"

    private static let adBlockRulesJson = """
    [
      {"trigger":{"url-filter":".*","if-domain":["*googlesyndication.com","*doubleclick.net","*googleadservices.com","*googletagmanager.com","*google-analytics.com","*amazon-adsystem.com","*scorecardresearch.com","*imrworldwide.com","*krxd.net","*Edgecast.com","*cedexis.com","*sprig.com","*cookielaw.org","*onetrust.com","*intercom.io","*intercomcdn.com","*tiktok.com","*byteoversea.com","*ttwstatic.com","*facebook.net","*connect.facebook.net","*cloudflareinsights.com","*datadoghq.com","*browser-intake-datadoghq.com","*sentry.io","*Mux.com","*litix.io"]},"action":{"type":"block"}}
    ]
    """

    static let visibleAndMuteJs = """
    (() => {
      if (window.__ipLiveHook) return;
      window.__ipLiveHook = true;
      window.__ipChestClaims = 0;
      try {
        Object.defineProperty(Document.prototype, 'visibilityState', { get: () => 'visible', configurable: true });
        Object.defineProperty(Document.prototype, 'hidden', { get: () => false, configurable: true });
        Document.prototype.hasFocus = () => true;
        for (const t of ['visibilitychange', 'webkitvisibilitychange', 'blur', 'pagehide']) {
          window.addEventListener(t, e => { if (e.target === window || e.target === document) e.stopImmediatePropagation(); }, true);
          document.addEventListener(t, e => e.stopImmediatePropagation(), true);
        }
      } catch {}

      const media = HTMLMediaElement.prototype;
      for (const [name, value] of [['muted', true], ['volume', 0]]) {
        const property = Object.getOwnPropertyDescriptor(media, name);
        if (property?.configurable && property.set) {
          Object.defineProperty(media, name, { ...property, set() { property.set.call(this, value); } });
        }
      }
      const silence = m => {
        if (!m.muted) m.muted = true;
        if (m.volume !== 0) m.volume = 0;
      };
      const play = media.play;
      media.play = function (...args) {
        silence(this);
        return play.apply(this, args);
      };
      for (const type of ['loadstart', 'play', 'volumechange']) {
        addEventListener(type, e => {
          if (e.target instanceof HTMLMediaElement) silence(e.target);
        }, true);
      }

      window.__ipLiveVideo = () => {
        const videos = Array.from(document.querySelectorAll('video'));
        return videos.find(v => !v.paused && !v.ended && v.readyState >= 2)
            || videos.find(v => !v.ended && v.readyState >= 2);
      };
      const enforceVideo = () => {
        const video = window.__ipLiveVideo();
        if (video?.paused) video.play().catch(() => {});
        for (const b of document.querySelectorAll('button')) {
          const txt = ((b.textContent || '') + ' ' + (b.getAttribute('aria-label') || '')).toLowerCase();
          if (txt.includes('start watching') || txt.includes('começar a assistir') || txt.includes('assistir transmissão')) {
            try { b.click(); } catch {}
          }
        }
      };
      setInterval(enforceVideo, 3500);

      if (location.hostname.endsWith('twitch.tv')) {
        const BONUS_SEL = [
          'button[aria-label="Claim Bonus"]',
          'button[aria-label="Resgatar bônus"]',
          'button[aria-label*="Claim Bonus"]',
          'button[aria-label*="Resgatar bônus"]',
          '.claimable-bonus__icon'
        ].join(',');
        setInterval(() => {
          if (window.__ipClaimChest === false) return;
          const el = document.querySelector(BONUS_SEL);
          if (el) {
            const btn = el.closest('button') || el;
            try { btn.click(); window.__ipChestClaims = (window.__ipChestClaims || 0) + 1; } catch {}
          }
        }, 4500);
      }
    })();
    """

    static let playbackProbeJs = """
    window.__ipClaimChest = claim;
    const video = window.__ipLiveVideo?.();
    const playing = !!video && !video.paused;
    return { t: playing ? Number(video.currentTime) : -1, ready: playing,
             claims: Number(window.__ipChestClaims || 0) };
    """

    final class LiveSlot {
        let site: String
        let slotIndex: Int
        var channel = ""
        var reason = ""
        var playing = false
        var checked = false
        var generation = 0
        var lastChestClicks = 0
        var lastVideoTime: Double = -1
        var stalledSince: TimeInterval?
        var continuity = LiveContinuity()
        var webView: WKWebView?

        init(site: String, slotIndex: Int) {
            self.site = site
            self.slotIndex = slotIndex
        }

        func toDict() -> [String: Any] {
            ["site": site, "index": slotIndex, "channel": channel, "reason": reason,
             "playing": playing, "checked": checked]
        }

        func resetPlayback() {
            generation += 1
            playing = false
            checked = false
            lastVideoTime = -1
            lastChestClicks = 0
            stalledSince = nil
        }
    }

    final class ChannelPointsStatus {
        var site = ""
        var channel = ""
        var channelId = ""
        var points: Int?
        var confirmedAt: Int64?
        var error = ""
        var rewards: [[String: Any]] = []

        func toDict() -> [String: Any] {
            var d: [String: Any] = [
                "site": site, "channel": channel, "channelId": channelId,
                "error": error, "rewards": rewards
            ]
            if let points { d["points"] = points }
            if let confirmedAt { d["confirmedAt"] = confirmedAt }
            return d
        }
    }

    @MainActor
    private final class AccountRuntime {
        weak var pane: AccountPane?
        var window: NSWindow?
        var providerTabs: NSSegmentedControl?
        var playerTabs: NSSegmentedControl?
        var contentHost: NSView?
        var selection: LiveViewerSelection
        var twitchLoginView: WKWebView?
        var kickLoginView: WKWebView?
        var audibleLogin: Int?
        let twitchSlots = [LiveSlot(site: "twitch", slotIndex: 0), LiveSlot(site: "twitch", slotIndex: 1)]
        let kickSlots = [LiveSlot(site: "kick", slotIndex: 0), LiveSlot(site: "kick", slotIndex: 1)]
        var twitchLogged = false
        var kickLogged = false
        var pointSessions: [String: SHA256.Digest] = [:]
        var refreshingPoints = false
        var refreshAfterRedeem = false
        var points: [ChannelPointsStatus] = []
        var initialized = false

        init(pane: AccountPane, selection: LiveViewerSelection) {
            self.pane = pane
            self.selection = selection
        }

        var selectedSite: String { providerTabs?.selectedSegment == 1 ? "kick" : "twitch" }
        func slots(for site: String) -> [LiveSlot] { site == "kick" ? kickSlots : twitchSlots }
    }

    private let defaults: UserDefaults
    private let onStateChanged: () -> Void
    private var runtimes: [ObjectIdentifier: AccountRuntime] = [:]
    private var getAccounts: () -> [AccountPane]
    private var getScreenCount: () -> Int
    private var ruleList: WKContentRuleList?
    private var officialTwitch: [OfficialStreamerInfo] = []
    private var officialKick: [OfficialStreamerInfo] = []
    private var liveCache: [String: (live: Bool?, at: Date)] = [:]
    private var redeemLog: [String] = []
    private var watchdogTimer: Timer?
    private var pointsTimer: Timer?
    private var busyWatchdog = false
    private var busyPoints = false
    private var syncingAccounts = false
    private var syncRequested = false
    private let logFileURL: URL
    private let pointsHistory: HistoricoPontosLives

    var claimTwitchChest: Bool {
        get { defaults.object(forKey: "lives.claimChest") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "lives.claimChest") }
    }

    var extraTwitchChannels: [String] {
        get { defaults.stringArray(forKey: "lives.twitchChannels") ?? ["pokeidle"] }
        set { defaults.set(newValue, forKey: "lives.twitchChannels") }
    }

    var extraKickChannels: [String] {
        get { defaults.stringArray(forKey: "lives.kickChannels") ?? ["pokeidle"] }
        set { defaults.set(newValue, forKey: "lives.kickChannels") }
    }

    init(defaults: UserDefaults,
         getAccounts: @escaping () -> [AccountPane],
         getScreenCount: @escaping () -> Int,
         onStateChanged: @escaping () -> Void) {
        self.defaults = defaults
        self.getAccounts = getAccounts
        self.getScreenCount = getScreenCount
        self.onStateChanged = onStateChanged
        let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("com.jadlabs.painelpokeidle.webkit", isDirectory: true)
        try? FileManager.default.createDirectory(at: appSupport, withIntermediateDirectories: true)
        self.logFileURL = appSupport.appendingPathComponent("resgates.log")
        self.pointsHistory = HistoricoPontosLives(arquivo: appSupport.appendingPathComponent("variacoes-lives.json"))
        super.init()
        NotificationCenter.default.addObserver(self, selector: #selector(refreshLoginPlaybackVisibility),
                                               name: NSApplication.didHideNotification, object: nil)
        NotificationCenter.default.addObserver(self, selector: #selector(refreshLoginPlaybackVisibility),
                                               name: NSApplication.didUnhideNotification, object: nil)
        loadRedeemLog()
        compileAdBlockRules()
    }

    private func loadRedeemLog() {
        guard let text = try? String(contentsOf: logFileURL, encoding: .utf8) else { return }
        let lines = text.components(separatedBy: .newlines).filter { !$0.trimmingCharacters(in: .whitespaces).isEmpty }
        redeemLog = Array(lines.suffix(40))
    }

    private func appendLog(_ message: String) {
        let fmt = DateFormatter()
        fmt.dateFormat = "dd/MM HH:mm:ss"
        let line = "[\(fmt.string(from: Date()))] \(message)"
        redeemLog.append(line)
        if redeemLog.count > 50 { redeemLog.removeFirst(redeemLog.count - 50) }
        if let data = (line + "\n").data(using: .utf8) {
            if FileManager.default.fileExists(atPath: logFileURL.path),
               let handle = try? FileHandle(forWritingTo: logFileURL) {
                _ = try? handle.seekToEnd()
                try? handle.write(contentsOf: data)
                try? handle.close()
            } else {
                try? data.write(to: logFileURL)
            }
        }
        onStateChanged()
    }

    private func compileAdBlockRules() {
        WKContentRuleListStore.default()?.compileContentRuleList(
            forIdentifier: "IdlePanelLivesAdBlock",
            encodedContentRuleList: Self.adBlockRulesJson
        ) { [weak self] list, _ in
            Task { @MainActor in
                self?.ruleList = list
            }
        }
    }

    func start() {
        let wd = Timer(timeInterval: 20, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                if !self.syncingAccounts { Task { await self.syncAccounts() } }
                await self.runWatchdogCycle()
            }
        }
        RunLoop.main.add(wd, forMode: .common)
        watchdogTimer = wd

        let pt = Timer(timeInterval: 300, repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.runPointsCycle() }
        }
        RunLoop.main.add(pt, forMode: .common)
        pointsTimer = pt

        Task {
            try? await Task.sleep(nanoseconds: 4_000_000_000)
            await syncAccounts()
        }
    }

    func stop() {
        watchdogTimer?.invalidate()
        pointsTimer?.invalidate()
        for rt in runtimes.values {
            rt.window?.close()
        }
        runtimes.removeAll()
    }

    private func runtime(for pane: AccountPane) -> AccountRuntime {
        let key = ObjectIdentifier(pane)
        if let existing = runtimes[key] { return existing }
        let selection = LiveViewerSelection.load(from: defaults, profile: pane.settings.profileSlot)
        let created = AccountRuntime(pane: pane, selection: selection)
        runtimes[key] = created
        return created
    }

    func updateOfficialStreamers(twitch: [[String: Any]], kick: [[String: Any]]) {
        let twitchChanged = Self.updateStreamerList(twitch, current: &officialTwitch)
        let kickChanged = Self.updateStreamerList(kick, current: &officialKick)
        if twitchChanged || kickChanged {
            Task { await syncAccounts() }
        }
    }

    private static func updateStreamerList(_ data: [[String: Any]], current: inout [OfficialStreamerInfo]) -> Bool {
        guard !data.isEmpty else { return false }
        let next = data.compactMap { entry -> OfficialStreamerInfo? in
            guard let channel = (entry["channel"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased(),
                  !channel.isEmpty else { return nil }
            return OfficialStreamerInfo(channel: channel, name: (entry["name"] as? String) ?? channel,
                                       live: (entry["live"] as? Bool) ?? false,
                                       active: (entry["active"] as? Bool) ?? true,
                                       viewers: (entry["viewers"] as? Int) ?? 0)
        }
        // A contagem de espectadores fica disponível para o próximo ciclo do monitor.
        let changed = !current.elementsEqual(next) { a, b in
            a.channel == b.channel && a.live == b.live && a.active == b.active
        }
        current = next
        return changed
    }

    private func makeLiveWebView(store: WKWebsiteDataStore, mutedPlayer: Bool) -> WKWebView {
        let cfg = WKWebViewConfiguration()
        cfg.websiteDataStore = store
        cfg.mediaTypesRequiringUserActionForPlayback = mutedPlayer ? [] : .all
        if mutedPlayer {
            cfg.userContentController.addUserScript(
                WKUserScript(source: Self.visibleAndMuteJs, injectionTime: .atDocumentStart, forMainFrameOnly: false)
            )
            if let ruleList {
                cfg.userContentController.add(ruleList)
            }
        }
        let wv = WKWebView(frame: .zero, configuration: cfg)
        if mutedPlayer {
            wv.navigationDelegate = self
        } else {
            wv.setAllMediaPlaybackSuspended(true, completionHandler: nil)
        }
        wv.customUserAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 Safari/605.1.15"
        return wv
    }

    private static func matchesDomain(_ host: String, _ domain: String) -> Bool {
        let normalized = host.lowercased()
        return normalized == domain || normalized.hasSuffix("." + domain)
    }

    func webView(_ webView: WKWebView, decidePolicyFor navigationAction: WKNavigationAction,
                 decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        guard navigationAction.targetFrame?.isMainFrame == true else {
            decisionHandler(.allow)
            return
        }
        guard let url = navigationAction.request.url else {
            decisionHandler(.cancel)
            return
        }
        if url.absoluteString == "about:blank" {
            decisionHandler(.allow)
            return
        }
        let host = url.host ?? ""
        let allowed = url.scheme == "https" &&
            (Self.matchesDomain(host, "twitch.tv") || Self.matchesDomain(host, "kick.com"))
        decisionHandler(allowed ? .allow : .cancel)
    }

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        for rt in runtimes.values {
            if let slot = (rt.twitchSlots + rt.kickSlots).first(where: { $0.webView === webView }) {
                slot.resetPlayback()
                onStateChanged()
                break
            }
        }
    }

    private func ensureRuntimeInitialized(_ rt: AccountRuntime, pane: AccountPane) {
        guard !rt.initialized else { return }
        rt.initialized = true
        let store = pane.webView.configuration.websiteDataStore

        let win = NSWindow(
            contentRect: NSRect(x: 120, y: 120, width: 880, height: 640),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        win.title = "Central de Lives · \(pane.settings.name)"
        win.isReleasedWhenClosed = false
        win.delegate = self

        let root = NSView()
        win.contentView = root

        let providers = NSSegmentedControl(labels: ["Twitch", "Kick"], trackingMode: .selectOne,
            target: self, action: #selector(liveProviderChanged(_:)))
        providers.setAccessibilityLabel("Provedor da live")
        providers.translatesAutoresizingMaskIntoConstraints = false
        let players = NSSegmentedControl(labels: ["Vaga 1", "Vaga 2", "Entrar"], trackingMode: .selectOne,
            target: self, action: #selector(livePlayerChanged(_:)))
        players.setAccessibilityLabel("Player da live")
        players.translatesAutoresizingMaskIntoConstraints = false

        let host = NSView()
        host.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(providers)
        root.addSubview(players)
        root.addSubview(host)

        NSLayoutConstraint.activate([
            providers.topAnchor.constraint(equalTo: root.topAnchor, constant: 8),
            providers.centerXAnchor.constraint(equalTo: root.centerXAnchor),
            players.topAnchor.constraint(equalTo: providers.bottomAnchor, constant: 6),
            players.centerXAnchor.constraint(equalTo: root.centerXAnchor),
            host.topAnchor.constraint(equalTo: players.bottomAnchor, constant: 8),
            host.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            host.trailingAnchor.constraint(equalTo: root.trailingAnchor),
            host.bottomAnchor.constraint(equalTo: root.bottomAnchor)
        ])

        let twLogin = makeLiveWebView(store: store, mutedPlayer: false)
        let kkLogin = makeLiveWebView(store: store, mutedPlayer: false)
        rt.twitchLoginView = twLogin
        rt.kickLoginView = kkLogin

        var allViews: [WKWebView] = [twLogin, kkLogin]
        for slot in rt.twitchSlots + rt.kickSlots {
            let pv = makeLiveWebView(store: store, mutedPlayer: true)
            slot.webView = pv
            allViews.append(pv)
        }

        for wv in allViews {
            wv.translatesAutoresizingMaskIntoConstraints = false
            wv.isHidden = true
            host.addSubview(wv)
            NSLayoutConstraint.activate([
                wv.topAnchor.constraint(equalTo: host.topAnchor),
                wv.bottomAnchor.constraint(equalTo: host.bottomAnchor),
                wv.leadingAnchor.constraint(equalTo: host.leadingAnchor),
                wv.trailingAnchor.constraint(equalTo: host.trailingAnchor)
            ])
        }

        rt.window = win
        rt.providerTabs = providers
        rt.playerTabs = players
        rt.contentHost = host
    }

    @objc private func liveProviderChanged(_ sender: NSSegmentedControl) {
        guard let rt = runtimes.values.first(where: { $0.providerTabs === sender }) else { return }
        selectLiveView(rt, site: rt.selectedSite)
    }

    @objc private func livePlayerChanged(_ sender: NSSegmentedControl) {
        guard let rt = runtimes.values.first(where: { $0.playerTabs === sender }) else { return }
        selectLiveView(rt, site: rt.selectedSite, index: sender.selectedSegment)
    }

    private func updatePlayerTitles(_ rt: AccountRuntime) {
        for slot in rt.slots(for: rt.selectedSite) {
            let label = slot.channel.isEmpty ? "Vaga \(slot.slotIndex + 1)" : slot.channel
            if rt.playerTabs?.label(forSegment: slot.slotIndex) != label {
                rt.playerTabs?.setLabel(label, forSegment: slot.slotIndex)
            }
        }
    }

    private func rememberLiveView(_ rt: AccountRuntime, site: String, slot: LiveSlot) {
        guard let profile = rt.pane?.settings.profileSlot else { return }
        let old = rt.selection
        rt.selection.remember(site: site, index: slot.slotIndex, channel: slot.channel)
        if rt.selection != old { rt.selection.save(to: defaults, profile: profile) }
    }

    private func selectLiveView(_ rt: AccountRuntime, site: String, index: Int? = nil) {
        let slots = rt.slots(for: site)
        let selected = index ?? rt.selection.player(for: site).index(in: slots.map(\.channel))
        rt.providerTabs?.selectedSegment = site == "kick" ? 1 : 0
        rt.playerTabs?.selectedSegment = selected
        let view: WKWebView?
        if selected == 2 {
            view = site == "kick" ? rt.kickLoginView : rt.twitchLoginView
            let loginURL = site == "kick" ? "https://kick.com" : "https://www.twitch.tv/login"
            if let view, view.url == nil, !view.isLoading, let url = URL(string: loginURL) {
                view.load(URLRequest(url: url))
            }
        } else if slots.indices.contains(selected) {
            view = slots[selected].webView
            rememberLiveView(rt, site: site, slot: slots[selected])
        } else {
            return
        }
        for sub in rt.contentHost?.subviews ?? [] {
            sub.isHidden = sub !== view
        }
        updatePlayerTitles(rt)
        updateLoginPlayback(rt)
    }

    private func updateLoginPlayback(_ rt: AccountRuntime) {
        let visible = !NSApp.isHidden && rt.window?.isVisible == true && rt.window?.isMiniaturized == false
        let next = visible && rt.playerTabs?.selectedSegment == 2 ? rt.providerTabs?.selectedSegment : nil
        guard rt.audibleLogin != next else { return }
        func loginView(_ index: Int) -> WKWebView? {
            index == 0 ? rt.twitchLoginView : rt.kickLoginView
        }
        if let previous = rt.audibleLogin {
            loginView(previous)?.setAllMediaPlaybackSuspended(true, completionHandler: nil)
        }
        if let next {
            loginView(next)?.setAllMediaPlaybackSuspended(false, completionHandler: nil)
        }
        rt.audibleLogin = next
    }

    @objc private func refreshLoginPlaybackVisibility(_ notification: Notification) {
        for rt in runtimes.values { updateLoginPlayback(rt) }
    }

    func windowDidMiniaturize(_ notification: Notification) {
        guard let win = notification.object as? NSWindow,
              let rt = runtimes.values.first(where: { $0.window === win }) else { return }
        updateLoginPlayback(rt)
    }

    func windowDidDeminiaturize(_ notification: Notification) {
        windowDidMiniaturize(notification)
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        sender.orderOut(nil)
        if let rt = runtimes.values.first(where: { $0.window === sender }) {
            updateLoginPlayback(rt)
        }
        Task {
            await syncAccounts()
        }
        return false
    }

    func showLivesWindow(side: Int, mode: String) {
        let panes = getAccounts()
        guard panes.indices.contains(side) else { return }
        let pane = panes[side]
        let rt = runtime(for: pane)
        ensureRuntimeInitialized(rt, pane: pane)
        rt.window?.title = "Central de Lives · \(pane.settings.name)"
        switch mode {
        case "twitch-login": selectLiveView(rt, site: "twitch", index: 2)
        case "kick-login": selectLiveView(rt, site: "kick", index: 2)
        case "twitch-slot-1": selectLiveView(rt, site: "twitch", index: 0)
        case "twitch-slot-2": selectLiveView(rt, site: "twitch", index: 1)
        case "kick-slot-1": selectLiveView(rt, site: "kick", index: 0)
        case "kick-slot-2": selectLiveView(rt, site: "kick", index: 1)
        default: selectLiveView(rt, site: rt.selection.site)
        }
        rt.window?.makeKeyAndOrderFront(nil)
        updateLoginPlayback(rt)
        NSApp.activate(ignoringOtherApps: true)
    }

    private func credentials(for pane: AccountPane, site: String) async -> (token: String?, deviceId: String?) {
        let cookies = await pane.webView.configuration.websiteDataStore.httpCookieStore.allCookies()
        if site == "twitch" {
            let auth = cookies.first(where: { Self.matchesDomain($0.domain, "twitch.tv") && $0.name == "auth-token" })?.value
            let uniq = cookies.first(where: { Self.matchesDomain($0.domain, "twitch.tv") && $0.name == "unique_id" })?.value
            return (auth, uniq)
        } else {
            let raw = cookies.first(where: { Self.matchesDomain($0.domain, "kick.com") && $0.name == "session_token" })?.value
            return (raw?.removingPercentEncoding ?? raw, nil)
        }
    }

    private func refreshLoginStatus(_ rt: AccountRuntime, pane: AccountPane) async {
        let tw = await credentials(for: pane, site: "twitch")
        let kk = await credentials(for: pane, site: "kick")
        updatePointSession(rt, profile: pane.settings.profileSlot, site: "twitch", token: tw.token)
        updatePointSession(rt, profile: pane.settings.profileSlot, site: "kick", token: kk.token)
    }

    private func updatePointSession(_ rt: AccountRuntime, profile: Int, site: String, token: String?) {
        let session = token.flatMap { $0.isEmpty ? nil : SHA256.hash(data: Data($0.utf8)) }
        if rt.pointSessions[site] != session {
            pointsHistory.reiniciarSessao(perfil: profile, site: site)
            rt.pointSessions[site] = session
            rt.points.removeAll { $0.site == site }
        }
        if site == "twitch" { rt.twitchLogged = session != nil } else { rt.kickLogged = session != nil }
    }

    private func candidateChannels(site: String) -> [String] {
        var list: [String] = []
        var seen = Set<String>()
        func add(_ raw: String?) {
            guard let c = raw?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased(), !c.isEmpty, !seen.contains(c) else { return }
            seen.insert(c)
            list.append(c)
        }
        let officials = site == "twitch" ? officialTwitch : officialKick
        for o in officials.filter({ $0.active && $0.live }).sorted(by: { $0.viewers > $1.viewers }) { add(o.channel) }
        for o in officials.filter({ $0.active && !$0.live }) { add(o.channel) }
        for c in (site == "twitch" ? extraTwitchChannels : extraKickChannels) { add(c) }
        return list
    }

    private func channelLiveStatus(site: String, channel: String) async -> Bool? {
        let officials = site == "twitch" ? officialTwitch : officialKick
        if let known = officials.first(where: { $0.channel.caseInsensitiveCompare(channel) == .orderedSame }) {
            return known.live
        }
        let key = "\(site):\(channel.lowercased())"
        if let cached = liveCache[key], Date().timeIntervalSince(cached.at) < 55 {
            return cached.live
        }
        var request: URLRequest
        if site == "twitch", let url = URL(string: "https://gql.twitch.tv/gql") {
            request = URLRequest(url: url, timeoutInterval: 6)
            request.httpMethod = "POST"
            request.setValue(Self.twitchWebClientId, forHTTPHeaderField: "Client-Id")
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            let body: [String: Any] = ["query": "query($l:String!){user(login:$l){stream{id}}}", "variables": ["l": channel.lowercased()]]
            request.httpBody = try? JSONSerialization.data(withJSONObject: body)
        } else if site == "kick", let url = URL(string: "https://kick.com/api/v2/channels/\(channel.lowercased())") {
            request = URLRequest(url: url, timeoutInterval: 6)
        } else {
            return nil
        }
        var live: Bool?
        if let (data, response) = try? await URLSession.shared.data(for: request),
           let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) {
            live = Self.decodeLiveStatus(site: site, data: data)
        }
        liveCache[key] = (live, Date())
        return live
    }

    static func decodeLiveStatus(site: String, data: Data) -> Bool? {
        guard let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return nil }
        if site == "twitch" {
            guard (json["errors"] as? [Any])?.isEmpty != false,
                  let payload = json["data"] as? [String: Any] else { return nil }
            if payload["user"] is NSNull { return false }
            guard let user = payload["user"] as? [String: Any], let stream = user["stream"] else { return nil }
            if stream is NSNull { return false }
            return (stream as? [String: Any])?["id"] is String ? true : nil
        }
        if json["livestream"] is NSNull { return false }
        let stream = json["livestream"] as? [String: Any]
        return (stream?["is_live"] as? Bool) ?? (json["is_live"] as? Bool)
    }

    private func pickSlotTargets(_ rt: AccountRuntime, site: String, choices: [String]) async -> [(channel: String, reason: String)] {
        let slots = rt.slots(for: site)
        let candidates = candidateChannels(site: site)
        var statuses: [String: Bool] = [:]
        for channel in candidates { statuses[channel] = await channelLiveStatus(site: site, channel: channel) }
        for slot in slots where !slot.channel.isEmpty && !candidates.contains(slot.channel) {
            statuses[slot.channel] = await channelLiveStatus(site: site, channel: slot.channel)
        }
        let liveSet = Set(candidates.filter { statuses[$0] == true })
        let choices = Self.normalizedChoices(choices)
        let now = ProcessInfo.processInfo.systemUptime
        let retained = slots.enumerated().map { index, slot in
            let choice = choices[index]
            let manualTargetAvailable = liveSet.contains(choice) && !slots.contains { $0.channel == choice }
            return slot.continuity.retainedChannel(slot.channel, choice: choice, status: statuses[slot.channel],
                playing: slot.playing, manualTargetAvailable: manualTargetAvailable, now: now)
        }
        return Self.selectLiveSlots(candidates: candidates, liveSet: liveSet, choices: choices,
            retained: retained, preferred: rt.selection.player(for: site))
    }

    private static func normalizedChoices(_ choices: [String]) -> [String] {
        (0..<2).map { index in
            guard choices.indices.contains(index) else { return "auto" }
            let value = choices[index].trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            return value.isEmpty ? "auto" : value
        }
    }

    static func selectLiveSlots(candidates: [String], liveSet: Set<String>, choices: [String],
                                retained: [String], preferred: LiveViewerSelection.Player? = nil) -> [(channel: String, reason: String)] {
        let choices = normalizedChoices(choices)
        var channels = ["", ""]
        var used: Set<String> = []
        func reserve(_ channel: String, at index: Int) {
            if choices[index] != "off", channels[index].isEmpty, !channel.isEmpty, used.insert(channel).inserted {
                channels[index] = channel
            }
        }
        for i in 0..<2 where retained.indices.contains(i) { reserve(retained[i], at: i) }
        for i in 0..<2 where liveSet.contains(choices[i]) { reserve(choices[i], at: i) }
        if let preferred, channels.indices.contains(preferred.index), liveSet.contains(preferred.channel) {
            reserve(preferred.channel, at: preferred.index)
        }
        for i in 0..<2 where choices[i] != "off" && channels[i].isEmpty {
            if let next = candidates.first(where: { liveSet.contains($0) && !used.contains($0) }) { reserve(next, at: i) }
        }
        return zip(choices, channels).map { choice, channel in
            if choice == "off" { return ("", "desligada") }
            if channel.isEmpty { return ("", "nenhum ao vivo") }
            if channel == choice { return (channel, "fixado") }
            return (channel, choice == "auto" ? "auto" : "cobrindo \(choice)")
        }
    }

    private func assignPlayers(_ rt: AccountRuntime, site: String, targets: [(channel: String, reason: String)]) {
        let slots = site == "twitch" ? rt.twitchSlots : rt.kickSlots
        for (i, slot) in slots.enumerated() {
            let target: (channel: String, reason: String) = targets.indices.contains(i) ? targets[i] : ("", "")
            slot.reason = target.reason
            if slot.channel.caseInsensitiveCompare(target.channel) == .orderedSame { continue }
            slot.channel = target.channel
            slot.continuity.channelChanged()
            slot.resetPlayback()
            guard let wv = slot.webView else { continue }
            if slot.channel.isEmpty {
                wv.load(URLRequest(url: URL(string: "about:blank")!))
            } else if site == "twitch" {
                let u = "https://player.twitch.tv/?channel=\(slot.channel)&parent=twitch.tv&player=popout"
                if let url = URL(string: u) { wv.load(URLRequest(url: url)) }
            } else {
                let u = "https://player.kick.com/\(slot.channel)"
                if let url = URL(string: u) { wv.load(URLRequest(url: url)) }
            }
        }
        if rt.selectedSite == site {
            updatePlayerTitles(rt)
            if rt.window?.isVisible == true, let selected = rt.playerTabs?.selectedSegment,
               slots.indices.contains(selected), !slots[selected].channel.isEmpty {
                rememberLiveView(rt, site: site, slot: slots[selected])
            }
        }
    }

    func syncAccounts() async {
        if syncingAccounts {
            syncRequested = true
            return
        }
        syncingAccounts = true
        defer { syncingAccounts = false }
        repeat {
            syncRequested = false
            await reconcileAccounts()
        } while syncRequested
        onStateChanged()
    }

    private func reconcileAccounts() async {
        let panes = getAccounts()
        let activeCount = max(1, min(panes.count, getScreenCount()))
        for (i, pane) in panes.enumerated() {
            let active = i < activeCount && !pane.settings.off && pane.settings.livesEnabled
            let key = ObjectIdentifier(pane)
            if !active {
                if let existing = runtimes[key] {
                    assignPlayers(existing, site: "twitch", targets: [("", "pausado"), ("", "pausado")])
                    assignPlayers(existing, site: "kick", targets: [("", "pausado"), ("", "pausado")])
                }
                continue
            }
            let rt = runtime(for: pane)
            ensureRuntimeInitialized(rt, pane: pane)
            await refreshLoginStatus(rt, pane: pane)
            let twTargets = await pickSlotTargets(rt, site: "twitch", choices: pane.settings.twitchSlotChoices)
            let kkTargets = await pickSlotTargets(rt, site: "kick", choices: pane.settings.kickSlotChoices)
            guard !pane.settings.off && pane.settings.livesEnabled, i < getScreenCount() else { continue }
            assignPlayers(rt, site: "twitch", targets: twTargets)
            assignPlayers(rt, site: "kick", targets: kkTargets)
        }
    }

    private func runWatchdogCycle() async {
        guard !busyWatchdog else { return }
        busyWatchdog = true
        defer { busyWatchdog = false }
        let panes = getAccounts()
        let activeCount = max(1, min(panes.count, getScreenCount()))
        for pane in panes.prefix(activeCount) where !pane.settings.off && pane.settings.livesEnabled {
            let rt = runtime(for: pane)
            for slot in rt.twitchSlots + rt.kickSlots {
                guard !slot.channel.isEmpty, let wv = slot.webView, !wv.isLoading else {
                    slot.playing = false
                    continue
                }
                let generation = slot.generation
                let res = (try? await wv.callAsyncJavaScript(Self.playbackProbeJs,
                    arguments: ["claim": claimTwitchChest], in: nil, contentWorld: .page)) as? [String: Any]
                guard generation == slot.generation, !wv.isLoading else { continue }
                let time = (res?["t"] as? Double) ?? -1
                let ready = res?["ready"] as? Bool == true && time.isFinite && time >= 0
                slot.checked = slot.lastVideoTime >= 0 || !ready
                slot.playing = ready && slot.lastVideoTime >= 0 && time != slot.lastVideoTime
                slot.lastVideoTime = ready ? time : -1
                let now = ProcessInfo.processInfo.systemUptime
                slot.stalledSince = slot.playing ? nil : (slot.stalledSince ?? now)
                if slot.site == "twitch", let clicks = res?["claims"] as? Int, clicks > slot.lastChestClicks {
                    slot.lastChestClicks = clicks
                    appendLog("\(pane.settings.name) [Twitch/\(slot.channel)]: tentativa de coletar baú")
                }
                if let stalledSince = slot.stalledSince, now - stalledSince >= 80 {
                    slot.resetPlayback()
                    wv.reload()
                }
            }
        }
        onStateChanged()
    }

    private func runPointsCycle() async {
        guard !busyPoints else { return }
        busyPoints = true
        defer { busyPoints = false }
        let panes = getAccounts()
        let activeCount = max(1, min(panes.count, getScreenCount()))
        for (i, pane) in panes.prefix(activeCount).enumerated() where !pane.settings.off && pane.settings.livesEnabled {
            await refreshAccountPoints(side: i)
        }
    }

    private static func classifyKind(_ title: String) -> String {
        let low = title.lowercased()
        if low.contains("shiny") || low.contains("lure") { return "lure" }
        if low.contains("captur") || low.contains("catch") { return "capture" }
        if low.contains("xp") || low.contains("exp") { return "xp" }
        return ""
    }

    func refreshAccountPoints(side: Int, allowAutoRedeem: Bool = true) async {
        let panes = getAccounts()
        guard panes.indices.contains(side) else { return }
        let pane = panes[side]
        let rt = runtime(for: pane)
        if rt.refreshingPoints {
            rt.refreshAfterRedeem = rt.refreshAfterRedeem || !allowAutoRedeem
            return
        }

        rt.refreshingPoints = true
        defer { rt.refreshingPoints = false }
        ensureRuntimeInitialized(rt, pane: pane)
        var canRedeem = allowAutoRedeem
        repeat {
            rt.refreshAfterRedeem = false
            for site in ["twitch", "kick"] {
                await scanPoints(pane: pane, rt: rt, side: side, site: site, allowAutoRedeem: canRedeem)
            }
            pointsHistory.salvar()
            onStateChanged()
            canRedeem = false
        } while rt.refreshAfterRedeem
    }

    private func pointView(_ rt: AccountRuntime, site: String) async -> WKWebView? {
        let twitch = site == "twitch"
        let login = twitch ? rt.twitchLoginView : rt.kickLoginView
        let slots = twitch ? rt.twitchSlots : rt.kickSlots
        let hosts = twitch
            ? ["twitch.tv", "www.twitch.tv", "player.twitch.tv"]
            : ["kick.com", "www.kick.com", "player.kick.com"]
        func ready(_ view: WKWebView) -> Bool {
            guard !view.isLoading, let url = view.url, url.scheme == "https",
                  let host = url.host else { return false }
            return hosts.contains(host)
        }
        if let login, ready(login) { return login }

        if let login, !login.isLoading, login.url == nil || login.url?.absoluteString == "about:blank" {
            let address = twitch ? "https://www.twitch.tv/login" : "https://kick.com/"
            login.load(URLRequest(url: URL(string: address)!))
        }
        for _ in 0..<20 {
            if Task.isCancelled { return nil }
            try? await Task.sleep(nanoseconds: 200_000_000)
            if let login, ready(login) { return login }
        }
        return slots.filter { !$0.channel.isEmpty }.compactMap(\.webView).first(where: ready)
    }

    private func scanPoints(pane: AccountPane, rt: AccountRuntime, side: Int, site: String,
                            allowAutoRedeem: Bool) async {
        let twitch = site == "twitch"
        let creds = await credentials(for: pane, site: site)
        let profile = pane.settings.profileSlot
        let token = creds.token ?? ""
        updatePointSession(rt, profile: profile, site: site, token: token)
        guard !token.isEmpty else { return }

        let slots = twitch ? rt.twitchSlots : rt.kickSlots
        var seen = Set<String>()
        let channels = (slots.map(\.channel) + candidateChannels(site: site))
            .filter { !$0.isEmpty && seen.insert($0).inserted }.prefix(6)
        guard !channels.isEmpty else { return }

        let view = await pointView(rt, site: site)
        var statuses: [ChannelPointsStatus] = []
        for channel in channels {
            let status: ChannelPointsStatus
            if let view, twitch {
                status = await queryTwitchChannelPoints(webView: view, token: token,
                                                        deviceId: creds.deviceId ?? "", channel: channel)
            } else if let view {
                status = await queryKickChannelPoints(webView: view, token: token, channel: channel)
            } else {
                status = ChannelPointsStatus()
                status.site = site
                status.channel = channel
                status.error = "Página da plataforma indisponível"
            }
            statuses.append(status)
        }

        let currentToken = await credentials(for: pane, site: site).token
        guard currentToken == creds.token else {
            updatePointSession(rt, profile: profile, site: site, token: currentToken)
            return
        }
        for status in statuses {
            let saldo = pointsHistory.registrar(perfil: profile, site: site, canal: status.channel,
                                               confirmado: status.error.isEmpty ? status.points : nil)
            status.points = saldo?.valor
            status.confirmedAt = saldo?.timestamp
        }
        rt.points.removeAll { $0.site == site }
        rt.points.append(contentsOf: statuses)

        let target = twitch ? pane.settings.autoRedeemTwitch : pane.settings.autoRedeemKick
        guard allowAutoRedeem, !target.isEmpty else { return }
        for status in statuses where status.error.isEmpty {
            guard let reward = status.rewards.last(where: {
                ($0["kind"] as? String) == target && ($0["affordable"] as? Bool) == true
            }) else { continue }
            let result = await redeemManual(side: side, site: site, channel: status.channel,
                rewardId: (reward["id"] as? String) ?? "", cost: (reward["cost"] as? Int) ?? 0,
                title: (reward["title"] as? String) ?? "", channelId: status.channelId,
                prompt: (reward["prompt"] as? String) ?? "", isAuto: true)
            if result == "ok" { rt.refreshAfterRedeem = true }
        }
    }

    private func queryTwitchChannelPoints(webView: WKWebView, token: String, deviceId: String, channel: String) async -> ChannelPointsStatus {
        let st = ChannelPointsStatus()
        st.site = "twitch"
        st.channel = channel
        let js = """
        if (location.protocol !== 'https:' || !['www.twitch.tv', 'twitch.tv', 'player.twitch.tv'].includes(location.hostname)) return {};
        const headers = { 'Client-Id': clientId, 'Authorization': 'OAuth ' + token, 'Content-Type': 'application/json' };
        if (deviceId) headers['X-Device-Id'] = deviceId;
        const q = `query($login:String!){
          user(login:$login){
            id
            channel{
              self{ communityPoints{ balance } }
              communityPointsSettings{
                customRewards{ id title prompt cost isEnabled isPaused isInStock cooldownExpiresAt }
              }
            }
          }
        }`;
        const r = await fetch('https://gql.twitch.tv/gql', { method: 'POST', headers, cache: 'no-store',
          signal: AbortSignal.timeout(8000), body: JSON.stringify({ query: q, variables: { login } }) });
        return r.ok ? await r.json() : {};
        """
        guard let root = (try? await webView.callAsyncJavaScript(
            js,
            arguments: ["clientId": Self.twitchWebClientId, "token": token, "deviceId": deviceId, "login": channel.lowercased()],
            in: nil, contentWorld: .page
        )) as? [String: Any],
        let data = root["data"] as? [String: Any],
        let user = data["user"] as? [String: Any] else {
            st.error = "indisponível"
            return st
        }
        st.channelId = (user["id"] as? String) ?? ""
        if let chObj = user["channel"] as? [String: Any] {
            if let selfObj = chObj["self"] as? [String: Any],
               let cp = selfObj["communityPoints"] as? [String: Any],
               let bal = cp["balance"] as? Int, bal >= 0 {
                st.points = bal
            }
            if let cps = chObj["communityPointsSettings"] as? [String: Any],
               let rewards = cps["customRewards"] as? [[String: Any]] {
                let bal = st.points ?? -1
                st.rewards = rewards.compactMap { rw in
                    guard (rw["isEnabled"] as? Bool) == true else { return nil }
                    let title = (rw["title"] as? String) ?? ""
                    let prompt = (rw["prompt"] as? String) ?? ""
                    let kind = Self.classifyKind(title)
                    guard !kind.isEmpty, (title + " " + prompt).lowercased().contains("pokeidle") else { return nil }
                    guard let cost = rw["cost"] as? Int, cost >= 0 else { return nil }
                    let paused = (rw["isPaused"] as? Bool) ?? false
                    let inStock = (rw["isInStock"] as? Bool) ?? true
                    let cooldown = rw["cooldownExpiresAt"] as? String
                    let blocked = paused ? "pausado" : (!inStock ? "esgotado" : ((cooldown != nil && !cooldown!.isEmpty) ? "cooldown" : ""))
                    return [
                        "id": (rw["id"] as? String) ?? "",
                        "kind": kind,
                        "title": title,
                        "prompt": prompt,
                        "cost": cost,
                        "blocked": blocked,
                        "affordable": bal >= cost && blocked.isEmpty
                    ]
                }.sorted { (($0["cost"] as? Int) ?? 0) < (($1["cost"] as? Int) ?? 0) }
            }
        }
        if st.points == nil { st.error = "A Twitch não retornou um saldo" }
        return st
    }

    private func queryKickChannelPoints(webView: WKWebView, token: String, channel: String) async -> ChannelPointsStatus {
        let st = ChannelPointsStatus()
        st.site = "kick"
        st.channel = channel
        let js = """
        if (location.protocol !== 'https:' || !['kick.com', 'www.kick.com', 'player.kick.com'].includes(location.hostname)) return {};
        const headers = { 'Accept': 'application/json', 'x-app-platform': 'web', 'Authorization': 'Bearer ' + token };
        const base = 'https://kick.com/api/v2/channels/' + encodeURIComponent(slug);
        const get = async url => {
          try {
            const r = await fetch(url, { headers, cache: 'no-store', credentials: 'include', signal: AbortSignal.timeout(8000) });
            return r.ok ? await r.json() : null;
          } catch { return null; }
        };
        const [rw, me] = await Promise.all([get(base + '/rewards'), get(base + '/points')]);
        const raw = me?.data?.points ?? me?.points;
        const pts = typeof raw === 'string' && /^[0-9]+$/.test(raw) ? Number(raw) : raw;
        return { pts: Number.isSafeInteger(pts) && pts >= 0 ? pts : -1,
                 rewards: rw?.data || rw || [] };
        """
        guard let root = (try? await webView.callAsyncJavaScript(
            js, arguments: ["token": token, "slug": channel.lowercased()], in: nil, contentWorld: .page
        )) as? [String: Any] else {
            st.error = "indisponível"
            return st
        }
        st.channelId = channel
        if let p = root["pts"] as? Int, p >= 0 { st.points = p }
        if st.points == nil { st.error = "A Kick não retornou um saldo" }
        if let rewards = root["rewards"] as? [[String: Any]] {
            let bal = st.points ?? -1
            st.rewards = rewards.compactMap { rw in
                guard ((rw["is_enabled"] as? Bool) ?? true) else { return nil }
                let title = (rw["title"] as? String) ?? ""
                let desc = (rw["description"] as? String) ?? ""
                let kind = Self.classifyKind(title)
                guard !kind.isEmpty, (title + " " + desc).lowercased().contains("pokeidle") else { return nil }
                let idVal = rw["id"].map { String(describing: $0) } ?? ""
                guard let cost = rw["cost"] as? Int, cost >= 0 else { return nil }
                let paused = (rw["is_paused"] as? Bool) ?? false
                let blocked = paused ? "pausado" : ""
                return [
                    "id": idVal,
                    "kind": kind,
                    "title": title,
                    "prompt": "",
                    "cost": cost,
                    "blocked": blocked,
                    "affordable": bal >= cost && blocked.isEmpty
                ]
            }.sorted { (($0["cost"] as? Int) ?? 0) < (($1["cost"] as? Int) ?? 0) }
        }
        return st
    }

    func redeemManual(side: Int, site: String, channel: String, rewardId: String, cost: Int, title: String,
                      channelId: String, prompt: String, isAuto: Bool = false) async -> String {
        let panes = getAccounts()
        guard panes.indices.contains(side) else { return "Conta inválida." }
        let pane = panes[side]
        let rt = runtime(for: pane)
        let creds = await credentials(for: pane, site: site)
        guard let token = creds.token, !token.isEmpty else {
            return "Conta não autenticada em \(site)."
        }

        if site == "twitch" {
            guard let wv = rt.twitchSlots.first(where: { $0.webView != nil })?.webView ?? rt.twitchLoginView else {
                return "Player Twitch não iniciado."
            }
            let txId = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
            let js = """
            const headers = { 'Client-Id': clientId, 'Authorization': 'OAuth ' + token, 'Content-Type': 'application/json' };
            if (deviceId) headers['X-Device-Id'] = deviceId;
            const input = { channelID: channelId, cost: cost, prompt: promptText || null, rewardID: rewardId, title: title, transactionID: txId };
            const q = 'mutation($i:RedeemCommunityPointsCustomRewardInput!){redeemCommunityPointsCustomReward(input:$i){redemption{id} error{code}}}';
            const r = await fetch('https://gql.twitch.tv/gql', { method: 'POST', headers, body: JSON.stringify({ query: q, variables: { i: input } }) });
            const j = await r.json();
            const p = j?.data?.redeemCommunityPointsCustomReward;
            if (p && !p.error && !j.errors) return 'ok';
            return String(p?.error?.code || j?.errors?.[0]?.message || 'recusado');
            """
            let res = ((try? await wv.callAsyncJavaScript(
                js,
                arguments: [
                    "clientId": Self.twitchWebClientId, "token": token, "deviceId": creds.deviceId ?? "",
                    "channelId": channelId, "cost": cost, "title": title, "rewardId": rewardId,
                    "txId": txId, "promptText": prompt
                ],
                in: nil, contentWorld: .page
            )) as? String) ?? "falha"
            if res == "ok" {
                appendLog("\(pane.settings.name) [Twitch/\(channel)]\(isAuto ? " (AUTO)" : ""): Resgatou '\(title)' (-\(cost) pts)")
                if !isAuto { await refreshAccountPoints(side: side, allowAutoRedeem: false) }
            } else {
                appendLog("\(pane.settings.name) [Twitch/\(channel)]: Falha '\(title)' -> \(res)")
            }
            return res
        } else {
            guard let wv = rt.kickSlots.first(where: { $0.webView != nil })?.webView ?? rt.kickLoginView else {
                return "Player Kick não iniciado."
            }
            let js = """
            const headers = { 'Accept': 'application/json', 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + token };
            const abc = '0123456789ABCDEFGHJKMNPQRSTVWXYZ'; let t = Date.now(), id = '';
            for (let i = 0; i < 10; i++) { id = abc[t % 32] + id; t = Math.floor(t / 32); }
            for (let i = 0; i < 16; i++) id += abc[Math.floor(Math.random() * 32)];
            const r = await fetch('https://kick.com/api/v2/channels/' + slug + '/rewards/' + rewardId + '/redeem', {
              method: 'POST', headers, body: JSON.stringify({ transaction_id: id, message: '' })
            });
            return r.ok ? 'ok' : ('HTTP ' + r.status);
            """
            let res = ((try? await wv.callAsyncJavaScript(
                js,
                arguments: ["token": token, "slug": channel.lowercased(), "rewardId": rewardId],
                in: nil, contentWorld: .page
            )) as? String) ?? "falha"
            if res == "ok" {
                appendLog("\(pane.settings.name) [Kick/\(channel)]\(isAuto ? " (AUTO)" : ""): Resgatou '\(title)' (-\(cost) pts)")
                if !isAuto { await refreshAccountPoints(side: side, allowAutoRedeem: false) }
            } else {
                appendLog("\(pane.settings.name) [Kick/\(channel)]: Falha '\(title)' -> \(res)")
            }
            return res
        }
    }

    func toSidebarState(activeCount: Int) -> [String: Any] {
        let panes = getAccounts()
        let count = max(1, min(panes.count, activeCount))
        var totalPlaying = 0
        var totalRedeemable = 0
        let accList: [[String: Any]] = panes.prefix(count).enumerated().map { idx, pane in
            let rt = runtimes[ObjectIdentifier(pane)]
            let opts = pane.settings
            let playing = (opts.livesEnabled && !opts.off)
                ? ((rt?.twitchSlots ?? []) + (rt?.kickSlots ?? [])).filter(\.playing).count : 0
            let redeemable = rt?.points.reduce(0) { sum, ch in
                sum + (ch.error.isEmpty && ch.rewards.contains(where: { ($0["affordable"] as? Bool) == true }) ? 1 : 0)
            } ?? 0
            if opts.livesEnabled && !opts.off {
                totalPlaying += playing
                totalRedeemable += redeemable
            }
            return [
                "side": idx,
                "name": opts.name,
                "enabled": opts.livesEnabled,
                "off": opts.off,
                "playing": playing,
                "twitchLogged": rt?.twitchLogged ?? false,
                "kickLogged": rt?.kickLogged ?? false,
                "autoRedeemTwitch": opts.autoRedeemTwitch,
                "autoRedeemKick": opts.autoRedeemKick,
                "twitchChoices": opts.twitchSlotChoices,
                "kickChoices": opts.kickSlotChoices,
                "twitchSlots": (rt?.twitchSlots ?? []).map { $0.toDict() },
                "kickSlots": (rt?.kickSlots ?? []).map { $0.toDict() },
                "channels": (rt?.points ?? []).map { $0.toDict() },
                "pointHistory": pointsHistory.eventos(perfil: opts.profileSlot)
            ]
        }
        return [
            "claimChest": claimTwitchChest,
            "twitchChannels": candidateChannels(site: "twitch"),
            "kickChannels": candidateChannels(site: "kick"),
            "totalPlaying": totalPlaying,
            "totalRedeemable": totalRedeemable,
            "pointHistoryError": pointsHistory.falhaAoSalvar,
            "log": Array(redeemLog.suffix(25).reversed()),
            "accounts": accList
        ]
    }
}
