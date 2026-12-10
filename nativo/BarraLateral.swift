import AppKit
import WebKit

struct SessionSettings: Codable, Equatable {
    var profileSlot: Int = 1
    var name: String
    var alerts: Bool = true
    var reload: Bool = true
    var off: Bool = false
    var muted: Bool = false
    var autoBuyBalls: Bool = false
    var ballId: Int = 3
    var minBalls: Int = 100
    var keepBalls: Int = 300
    var buyBallsQty: Int = 200
    var autoBuyPotions: Bool = false
    var potionId: Int = 0
    var minPotions: Int = 50
    var keepPotions: Int = 200
    var buyPotionsQty: Int = 100
    var potionFirst: Bool = true
    var autoBuyRevives: Bool = false
    var reviveId: Int = 205
    var minRevives: Int = 20
    var keepRevives: Int = 60
    var buyRevivesQty: Int = 50
    var goldFloor: Int = 5000
    var livesEnabled: Bool = false
    var twitchSlotChoices: [String] = ["auto", "auto"]
    var kickSlotChoices: [String] = ["auto", "auto"]
    var autoRedeemTwitch: String = ""
    var autoRedeemKick: String = ""

    init(name: String, alerts: Bool = true, reload: Bool = true, profileSlot: Int = 1) {
        self.profileSlot = profileSlot
        self.name = name
        self.alerts = alerts
        self.reload = reload
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        profileSlot = try c.decodeIfPresent(Int.self, forKey: .profileSlot) ?? 1
        name = try c.decodeIfPresent(String.self, forKey: .name) ?? "Conta"
        alerts = try c.decodeIfPresent(Bool.self, forKey: .alerts) ?? true
        reload = try c.decodeIfPresent(Bool.self, forKey: .reload) ?? true
        off = try c.decodeIfPresent(Bool.self, forKey: .off) ?? false
        muted = try c.decodeIfPresent(Bool.self, forKey: .muted) ?? false
        autoBuyBalls = try c.decodeIfPresent(Bool.self, forKey: .autoBuyBalls) ?? false
        ballId = try c.decodeIfPresent(Int.self, forKey: .ballId) ?? 3
        minBalls = try c.decodeIfPresent(Int.self, forKey: .minBalls) ?? 100
        keepBalls = try c.decodeIfPresent(Int.self, forKey: .keepBalls) ?? 300
        buyBallsQty = try c.decodeIfPresent(Int.self, forKey: .buyBallsQty) ?? 200
        autoBuyPotions = try c.decodeIfPresent(Bool.self, forKey: .autoBuyPotions) ?? false
        potionId = try c.decodeIfPresent(Int.self, forKey: .potionId) ?? 0
        minPotions = try c.decodeIfPresent(Int.self, forKey: .minPotions) ?? 50
        keepPotions = try c.decodeIfPresent(Int.self, forKey: .keepPotions) ?? 200
        buyPotionsQty = try c.decodeIfPresent(Int.self, forKey: .buyPotionsQty) ?? 100
        potionFirst = try c.decodeIfPresent(Bool.self, forKey: .potionFirst) ?? true
        autoBuyRevives = try c.decodeIfPresent(Bool.self, forKey: .autoBuyRevives) ?? false
        reviveId = try c.decodeIfPresent(Int.self, forKey: .reviveId) ?? 205
        minRevives = try c.decodeIfPresent(Int.self, forKey: .minRevives) ?? 20
        keepRevives = try c.decodeIfPresent(Int.self, forKey: .keepRevives) ?? 60
        buyRevivesQty = try c.decodeIfPresent(Int.self, forKey: .buyRevivesQty) ?? 50
        goldFloor = try c.decodeIfPresent(Int.self, forKey: .goldFloor) ?? 5000
        livesEnabled = try c.decodeIfPresent(Bool.self, forKey: .livesEnabled) ?? false
        twitchSlotChoices = try c.decodeIfPresent([String].self, forKey: .twitchSlotChoices) ?? ["auto", "auto"]
        kickSlotChoices = try c.decodeIfPresent([String].self, forKey: .kickSlotChoices) ?? ["auto", "auto"]
        autoRedeemTwitch = try c.decodeIfPresent(String.self, forKey: .autoRedeemTwitch) ?? ""
        autoRedeemKick = try c.decodeIfPresent(String.self, forKey: .autoRedeemKick) ?? ""
    }

    func toOptionsDict() -> [String: Any] {
        [
            "ProfileSlot": profileSlot,
            "Name": name,
            "Alerts": alerts,
            "AutoReload": reload,
            "Off": off,
            "Muted": muted,
            "AutoBuyBalls": autoBuyBalls,
            "BallId": ballId,
            "MinBalls": minBalls,
            "KeepBalls": keepBalls,
            "BuyBallsQty": buyBallsQty,
            "AutoBuyPotions": autoBuyPotions,
            "PotionId": potionId,
            "MinPotions": minPotions,
            "KeepPotions": keepPotions,
            "BuyPotionsQty": buyPotionsQty,
            "PotionFirst": potionFirst,
            "AutoBuyRevives": autoBuyRevives,
            "ReviveId": reviveId,
            "MinRevives": minRevives,
            "KeepRevives": keepRevives,
            "BuyRevivesQty": buyRevivesQty,
            "GoldFloor": goldFloor,
            "LivesEnabled": livesEnabled,
            "TwitchSlotChoices": twitchSlotChoices,
            "KickSlotChoices": kickSlotChoices,
            "AutoRedeemTwitch": autoRedeemTwitch,
            "AutoRedeemKick": autoRedeemKick
        ]
    }
}

@MainActor
private final class SidebarMessages: NSObject, WKScriptMessageHandler {
    weak var sidebar: Sidebar?
    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.frameInfo.isMainFrame, message.webView === sidebar,
              let data = message.body as? [String: Any] else { return }
        sidebar?.receive(data)
    }
}

@MainActor
final class Sidebar: WKWebView, WKNavigationDelegate {
    var accounts: [AccountPane]
    private let extensions: PanelExtensions?
    private let defaults: UserDefaults
    private var ready = false
    private var sidebarRefresh: Task<Void, Never>?
    private var pendingSidebarTab: String?
    private var wishlistData: Any?
    private var wishlistLoading = false
    private var wishlistFetchedAt = Date.distantPast
    var lives: LivesManager?
    var updater: AutoUpdater?
    var screenCount = 2 { didSet { refresh() } }
    var layoutMode = "grid" { didSet { refresh() } }
    var stackedTwo = false { didSet { refresh() } }
    var focusedIndex = 0 { didSet { refresh() } }
    var zoomLevel = 1.0 { didSet { refresh() } }
    var ultraEnabled = false { didSet { refresh() } }
    var reduceMotionEnabled = true { didSet { refresh() } }
    var echoEnabled = false { didSet { refresh() } }
    var ramText = "" { didSet { refresh() } }
    var mode = DisplayMode.system { didSet { refresh() } }

    var onScreenCountRequested: ((Int) -> Void)?
    var onLayoutToggleRequested: (() -> Void)?
    var onStackedTwoToggleRequested: (() -> Void)?
    var onFocusRequested: ((Int) -> Void)?
    var onZoomRequested: ((Double) -> Void)?
    var onUltraToggleRequested: (() -> Void)?
    var onReduceMotionToggleRequested: (() -> Void)?
    var onEchoToggleRequested: (() -> Void)?
    var onSwapRequested: ((Int, Int) -> Void)?
    var onPowerToggled: ((Int) -> Void)?

    init(accounts: [AccountPane], extensions: PanelExtensions?, defaults: UserDefaults) {
        self.accounts = accounts
        self.extensions = extensions
        self.defaults = defaults
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = .nonPersistent()
        let messages = SidebarMessages()
        configuration.userContentController.add(messages, name: "idlePanel")
        super.init(frame: .zero, configuration: configuration)
        messages.sidebar = self
        navigationDelegate = self
        underPageBackgroundColor = Identity.rail
        extensions?.changed = { [weak self] in self?.refresh() }
        for pane in accounts {
            pane.onTelemetryChanged = { [weak self] in self?.refresh() }
            pane.onSettingsChanged = { [weak self, weak pane] in
                guard let self, let pane, let index = self.accounts.firstIndex(where: { $0 === pane }) else { return }
                self.persistSettings(pane.settings, at: index)
                self.refresh()
            }
        }
        loadSidebar()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    private func loadSidebar() {
        ready = false
        guard let url = Bundle.main.url(forResource: "sidebar", withExtension: "html"),
              let html = try? String(contentsOf: url, encoding: .utf8) else { return }
        loadHTMLString(html, baseURL: nil)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) { loadSidebar() }

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction,
                 decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        decisionHandler(action.targetFrame?.isMainFrame == true && action.request.url?.absoluteString == "about:blank" ? .allow : .cancel)
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        ready = true
        refresh()
        ensureWishlist()
    }

    private func ensureWishlist(force: Bool = false) {
        guard !wishlistLoading else { return }
        if !force, wishlistData != nil, Date().timeIntervalSince(wishlistFetchedAt) < 300 { return }
        wishlistLoading = true
        wishlistFetchedAt = Date()
        let urls = [
            "https://pokeidleguide.io/api/wishlist",
            "https://pokeidle-gg.pages.dev/api/wishlist"
        ].compactMap(URL.init(string:))
        Task {
            defer { wishlistLoading = false }
            for u in urls {
                if let (data, _) = try? await URLSession.shared.data(from: u),
                   let obj = try? JSONSerialization.jsonObject(with: data) {
                    self.wishlistData = obj
                    self.refresh()
                    return
                }
            }
        }
    }

    func refresh(switchTab: String? = nil) {
        if let switchTab { pendingSidebarTab = switchTab }
        guard canRefresh, sidebarRefresh == nil else { return }
        sidebarRefresh = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 100_000_000)
            guard let self else { return }
            self.sidebarRefresh = nil
            self.publishSidebar()
        }
    }

    private var canRefresh: Bool {
        ready && !isHidden && window?.isVisible == true && window?.isMiniaturized == false
    }

    private func publishSidebar() {
        guard canRefresh else { return }
        let addons: [[String: Any]] = (extensions?.items ?? []).map { item in
            let error = extensions?.failures[item.id]
            return ["id": item.id.uuidString, "name": item.name, "enabled": item.enabled,
                    "disabled": extensions?.busy == true, "error": error != nil,
                    "hint": error ?? (item.enabled ? "Ativa em todas as sessões" : "Desativada")]
        }
        let note: String
        if extensions == nil { note = "Disponíveis a partir do macOS 15.4." }
        else if !addons.isEmpty { note = "Recarregue cada sessão para aplicar alterações." }
        else { note = "" }
        let activeCount = max(1, min(accounts.count, screenCount))
        let activeAccounts: [[String: Any]] = accounts.prefix(activeCount).enumerated().map { idx, pane in
            [
                "index": idx,
                "name": pane.settings.name,
                "reload": pane.settings.reload,
                "off": pane.settings.off,
                "muted": pane.settings.muted,
                "focused": layoutMode == "focus" && focusedIndex == idx,
                "options": pane.settings.toOptionsDict(),
                "telemetry": pane.telemetry
            ]
        }
        var state: [String: Any] = [
            "theme": mode.rawValue,
            "screenCount": activeCount,
            "layoutMode": layoutMode,
            "stackedTwo": stackedTwo,
            "focusedIndex": focusedIndex,
            "zoom": zoomLevel,
            "ultra": ultraEnabled,
            "reduceMotion": reduceMotionEnabled,
            "echo": echoEnabled,
            "ramText": ramText,
            "accounts": activeAccounts,
            "addons": addons,
            "available": extensions != nil,
            "canAdd": extensions?.busy == false,
            "note": note,
            "errors": false
        ]
        if let pendingSidebarTab {
            state["switchTab"] = pendingSidebarTab
            self.pendingSidebarTab = nil
        }
        if let updater { state["update"] = updater.toSidebarState() }
        if let lives { state["lives"] = lives.toSidebarState(activeCount: activeCount) }
        if let wishlistData { state["wishlist"] = wishlistData }
        callAsyncJavaScript("render(state)", arguments: ["state": state], in: nil, in: .page) { _ in }
    }

    private func intVal(_ any: Any?) -> Int? {
        if let i = any as? Int { return i }
        if let d = any as? Double { return Int(d) }
        if let s = any as? String { return Int(s) }
        return nil
    }

    private func doubleVal(_ any: Any?) -> Double? {
        if let d = any as? Double { return d }
        if let i = any as? Int { return Double(i) }
        if let s = any as? String { return Double(s) }
        return nil
    }

    private func parseChannelList(_ raw: String) -> [String] {
        var out: [String] = []
        var seen = Set<String>()
        for p in raw.components(separatedBy: CharacterSet(charactersIn: ",;\n\r ")) {
            let clean = p.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            if !clean.isEmpty, !seen.contains(clean) {
                seen.insert(clean)
                out.append(clean)
            }
        }
        return out
    }

    fileprivate func receive(_ data: [String: Any]) {
        let id = data["id"] as? String ?? ""
        switch data["action"] as? String {
        case "ready":
            ready = true
            refresh()
            ensureWishlist()
        case "session":
            if let index = Int(id), accounts.indices.contains(index) { configure(index) }
        case "screens":
            if let count = Int(id) { onScreenCountRequested?(count) }
        case "layout":
            onLayoutToggleRequested?()
        case "stack":
            onStackedTwoToggleRequested?()
        case "focus":
            if let idx = Int(id) { onFocusRequested?(idx) }
        case "zoom":
            if let z = doubleVal(data["zoom"]) ?? Double(id) { onZoomRequested?(z) }
        case "ultra":
            onUltraToggleRequested?()
        case "motion":
            onReduceMotionToggleRequested?()
        case "echo":
            onEchoToggleRequested?()
        case "updateCheck":
            Task { await updater?.checkForUpdates(manual: true) }
        case "updateNow":
            Task { await updater?.triggerInteractive(in: self.window) }
        case "mute":
            if let side = intVal(data["side"]), accounts.indices.contains(side) {
                var cfg = accounts[side].settings
                cfg.muted.toggle()
                save(cfg, for: side)
            }
        case "power":
            if let side = intVal(data["side"]), accounts.indices.contains(side) {
                onPowerToggled?(side)
            }
        case "swap":
            if let a = intVal(data["side"]), let b = intVal(data["targetSide"]) {
                onSwapRequested?(a, b)
            }
        case "reloadAccount":
            if let side = intVal(data["side"]), accounts.indices.contains(side) {
                accounts[side].manualReload()
            }
        case "buy":
            guard let side = intVal(data["side"]), accounts.indices.contains(side),
                  let kind = data["kind"] as? String,
                  let itemId = intVal(data["itemId"]),
                  let qty = intVal(data["qty"]) else { return }
            accounts[side].buyFromShop(kind: kind, itemId: itemId, qty: qty)
        case "autobuy":
            guard let side = intVal(data["side"]), accounts.indices.contains(side) else { return }
            var cfg = accounts[side].settings
            cfg.autoBuyBalls = (data["autoBalls"] as? Bool) ?? false
            if let v = intVal(data["ballId"]), v > 0 { cfg.ballId = v }
            if let v = intVal(data["minBalls"]), v >= 0 { cfg.minBalls = v }
            if let v = intVal(data["keepBalls"]), v >= 0 { cfg.keepBalls = max(cfg.minBalls, v) }
            else if let v = intVal(data["buyBallsQty"]), v > 0 { cfg.buyBallsQty = v }

            cfg.autoBuyPotions = (data["autoPotions"] as? Bool) ?? false
            if let v = intVal(data["potionId"]), v >= 0 { cfg.potionId = v }
            if let v = intVal(data["minPotions"]), v >= 0 { cfg.minPotions = v }
            if let v = intVal(data["keepPotions"]), v >= 0 { cfg.keepPotions = max(cfg.minPotions, v) }
            else if let v = intVal(data["buyPotionsQty"]), v > 0 { cfg.buyPotionsQty = v }
            if let pf = data["potionFirst"] as? Bool { cfg.potionFirst = pf }

            cfg.autoBuyRevives = (data["autoRevives"] as? Bool) ?? false
            if let v = intVal(data["reviveId"]), v > 0 { cfg.reviveId = v }
            if let v = intVal(data["minRevives"]), v >= 0 { cfg.minRevives = v }
            if let v = intVal(data["keepRevives"]), v >= 0 { cfg.keepRevives = max(cfg.minRevives, v) }
            else if let v = intVal(data["buyRevivesQty"]), v > 0 { cfg.buyRevivesQty = v }

            if let gf = intVal(data["goldFloor"]) { cfg.goldFloor = max(0, gf) }
            save(cfg, for: side)
        case "refreshMarket":
            ensureWishlist(force: true)
            let activeCount = max(1, min(accounts.count, screenCount))
            for pane in accounts.prefix(activeCount) { pane.refreshMarket() }
        case "livesToggleAccount":
            guard let side = intVal(data["side"]), accounts.indices.contains(side) else { return }
            var cfg = accounts[side].settings
            cfg.livesEnabled = (data["enabled"] as? Bool) ?? false
            save(cfg, for: side)
            Task { await lives?.syncAccounts() }
        case "livesOpenWindow":
            guard let side = intVal(data["side"]), accounts.indices.contains(side) else { return }
            lives?.showLivesWindow(side: side, mode: id)
        case "livesSaveConfig":
            if let claim = data["claimChest"] as? Bool { lives?.claimTwitchChest = claim }
            if let et = data["extraTwitch"] as? String, !et.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                lives?.extraTwitchChannels = parseChannelList(et)
            }
            if let ek = data["extraKick"] as? String, !ek.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                lives?.extraKickChannels = parseChannelList(ek)
            }
            if let side = intVal(data["side"]), accounts.indices.contains(side) {
                var cfg = accounts[side].settings
                cfg.autoRedeemTwitch = (data["autoRedeemTwitch"] as? String) ?? ""
                cfg.autoRedeemKick = (data["autoRedeemKick"] as? String) ?? ""
                if let twC = data["twitchChoices"] as? [String], !twC.isEmpty { cfg.twitchSlotChoices = twC }
                if let kkC = data["kickChoices"] as? [String], !kkC.isEmpty { cfg.kickSlotChoices = kkC }
                save(cfg, for: side)
            }
            Task { await lives?.syncAccounts() }
        case "livesRefreshPoints":
            if let side = intVal(data["side"]), accounts.indices.contains(side) {
                Task { await lives?.refreshAccountPoints(side: side, allowAutoRedeem: false) }
            }
        case "livesRedeem":
            guard let side = intVal(data["side"]), accounts.indices.contains(side),
                  let site = data["site"] as? String,
                  let channel = data["channel"] as? String,
                  let rewardId = data["rewardId"] as? String else { return }
            let cost = intVal(data["cost"]) ?? 0
            let title = (data["title"] as? String) ?? ""
            let channelId = (data["channelId"] as? String) ?? ""
            let prompt = (data["prompt"] as? String) ?? ""
            Task {
                let res = await lives?.redeemManual(
                    side: side, site: site, channel: channel, rewardId: rewardId,
                    cost: cost, title: title, channelId: channelId, prompt: prompt
                ) ?? "Indisponível"
                if res != "ok", let window = self.window {
                    let alert = NSAlert()
                    alert.messageText = "Resgate de Pontos"
                    alert.informativeText = res
                    _ = await alert.beginSheetModal(for: window)
                }
            }
        case "import":
            if let window, let extensions, !extensions.busy { extensions.choose(in: window) }
        case "extension":
            guard let extensions, !extensions.busy, let uuid = UUID(uuidString: id),
                  let item = extensions.items.first(where: { $0.id == uuid }) else { return }
            let y = min(max(0, data["y"] as? Double ?? 0), bounds.height)
            extensionMenu(item, y: y)
        default: break
        }
    }

    private func configure(_ index: Int) {
        guard let window else { return }
        let pane = accounts[index]
        let alert = NSAlert()
        alert.messageText = "Configurar sessão"
        alert.addButton(withTitle: "Salvar")
        alert.addButton(withTitle: "Cancelar")
        let field = NSTextField(string: pane.settings.name)
        field.placeholderString = "Conta \(index + 1)"
        let sound = NSButton(checkboxWithTitle: "Alertas de queda", target: nil, action: nil)
        let reload = NSButton(checkboxWithTitle: "Recarregar após uma queda", target: nil, action: nil)
        sound.state = pane.settings.alerts ? .on : .off
        reload.state = pane.settings.reload ? .on : .off
        let controls = NSStackView(views: [NSTextField(labelWithString: "Nome no painel"), field, sound, reload])
        controls.orientation = .vertical
        controls.alignment = .leading
        controls.spacing = 8
        controls.frame = NSRect(x: 0, y: 0, width: 280, height: 100)
        field.widthAnchor.constraint(equalToConstant: 280).isActive = true
        alert.accessoryView = controls
        alert.window.initialFirstResponder = field
        alert.beginSheetModal(for: window) { result in
            guard result == .alertFirstButtonReturn else { return }
            let name = String(field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines).prefix(48))
            var config = pane.settings
            config.name = name.isEmpty ? "Conta \(index + 1)" : name
            config.alerts = sound.state == .on
            config.reload = reload.state == .on
            self.save(config, for: index)
        }
    }

    func persistAllSettings() {
        for (i, pane) in accounts.enumerated() {
            persistSettings(pane.settings, at: i)
        }
    }

    private func persistSettings(_ settings: SessionSettings, at index: Int) {
        guard let data = try? JSONEncoder().encode(settings) else { return }
        defaults.set(data, forKey: "sessao.\(index)")
    }

    func save(_ config: SessionSettings, for index: Int) {
        var updated = config
        updated.profileSlot = accounts[index].settings.profileSlot
        accounts[index].settings = updated
    }

    private func extensionMenu(_ item: InstalledExtension, y: CGFloat) {
        guard let extensions else { return }
        let menu = NSMenu()
        func entry(_ title: String, _ action: Selector, _ side: Int = 0) {
            let entry = menu.addItem(withTitle: title, action: action, keyEquivalent: "")
            entry.target = self
            entry.representedObject = item.id.uuidString
            entry.tag = side
        }
        if let failure = extensions.failures[item.id] {
            menu.addItem(withTitle: failure, action: nil, keyEquivalent: "")
            entry("Tentar ativar novamente", #selector(enable(_:)))
        }
        for i in accounts.indices where extensions.canOpen(item.id, side: i) {
            entry("Abrir em " + accounts[i].settings.name, #selector(openAction(_:)), i)
        }
        entry(item.enabled ? "Desativar nas sessões" : "Ativar nas sessões",
              item.enabled ? #selector(disable(_:)) : #selector(enable(_:)))
        entry("Remover do painel", #selector(removeItem(_:)))
        menu.popUp(positioning: nil, at: NSPoint(x: 12, y: isFlipped ? y : bounds.height - y), in: self)
    }

    private func id(_ item: NSMenuItem) -> UUID? { (item.representedObject as? String).flatMap(UUID.init(uuidString:)) }
    @objc private func openAction(_ item: NSMenuItem) {
        if let id = id(item) { extensions?.open(id, side: item.tag) }
    }
    private func toggle(_ item: NSMenuItem, _ enabled: Bool) {
        guard let id = id(item) else { return }
        Task {
            do { try await extensions?.setEnabled(enabled, id: id) }
            catch { self.window?.presentError(error) }
        }
    }
    @objc private func enable(_ item: NSMenuItem) { toggle(item, true) }
    @objc private func disable(_ item: NSMenuItem) { toggle(item, false) }
    @objc private func removeItem(_ item: NSMenuItem) {
        guard let id = id(item) else { return }
        do { try extensions?.remove(id: id) } catch { window?.presentError(error) }
    }
}
