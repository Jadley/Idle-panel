import AppKit
import WebKit

struct SessionSettings: Codable {
    var name: String
    var alerts = true
    var reload = true
    var autoBuyBalls = false
    var ballId = 3
    var minBalls = 100
    var buyBallsQty = 200
    var autoBuyPotions = false
    var potionId = 202
    var minPotions = 50
    var buyPotionsQty = 100
    var autoBuyRevives = false
    var reviveId = 205
    var minRevives = 20
    var buyRevivesQty = 50

    func toOptionsDict() -> [String: Any] {
        [
            "Name": name,
            "Alerts": alerts,
            "AutoReload": reload,
            "AutoBuyBalls": autoBuyBalls,
            "BallId": ballId,
            "MinBalls": minBalls,
            "BuyBallsQty": buyBallsQty,
            "AutoBuyPotions": autoBuyPotions,
            "PotionId": potionId,
            "MinPotions": minPotions,
            "BuyPotionsQty": buyPotionsQty,
            "AutoBuyRevives": autoBuyRevives,
            "ReviveId": reviveId,
            "MinRevives": minRevives,
            "BuyRevivesQty": buyRevivesQty
        ]
    }
}

extension SessionSettings {
    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        self.init(name: try values.decode(String.self, forKey: .name),
                  alerts: try values.decode(Bool.self, forKey: .alerts),
                  reload: try values.decode(Bool.self, forKey: .reload))
        autoBuyBalls = try values.decodeIfPresent(Bool.self, forKey: .autoBuyBalls) ?? autoBuyBalls
        ballId = try values.decodeIfPresent(Int.self, forKey: .ballId) ?? ballId
        minBalls = try values.decodeIfPresent(Int.self, forKey: .minBalls) ?? minBalls
        buyBallsQty = try values.decodeIfPresent(Int.self, forKey: .buyBallsQty) ?? buyBallsQty
        autoBuyPotions = try values.decodeIfPresent(Bool.self, forKey: .autoBuyPotions) ?? autoBuyPotions
        potionId = try values.decodeIfPresent(Int.self, forKey: .potionId) ?? potionId
        minPotions = try values.decodeIfPresent(Int.self, forKey: .minPotions) ?? minPotions
        buyPotionsQty = try values.decodeIfPresent(Int.self, forKey: .buyPotionsQty) ?? buyPotionsQty
        autoBuyRevives = try values.decodeIfPresent(Bool.self, forKey: .autoBuyRevives) ?? autoBuyRevives
        reviveId = try values.decodeIfPresent(Int.self, forKey: .reviveId) ?? reviveId
        minRevives = try values.decodeIfPresent(Int.self, forKey: .minRevives) ?? minRevives
        buyRevivesQty = try values.decodeIfPresent(Int.self, forKey: .buyRevivesQty) ?? buyRevivesQty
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
    private let accounts: [AccountPane]
    private let extensions: PanelExtensions?
    private let defaults: UserDefaults
    private var ready = false
    private var wishlistData: Any?
    private var wishlistFetchedAt = Date.distantPast
    var screenCount = 2 { didSet { refresh() } }
    var layoutMode = "grid" { didSet { refresh() } }
    var onScreenCountRequested: ((Int) -> Void)?
    var onLayoutToggleRequested: (() -> Void)?
    var mode = DisplayMode.system { didSet { refresh() } }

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
        if !force, wishlistData != nil, Date().timeIntervalSince(wishlistFetchedAt) < 300 { return }
        wishlistFetchedAt = Date()
        guard let url = URL(string: "https://pokeidleguide.io/api/wishlist") else { return }
        URLSession.shared.dataTask(with: url) { [weak self] data, _, _ in
            guard let data, let obj = try? JSONSerialization.jsonObject(with: data) else { return }
            DispatchQueue.main.async {
                self?.wishlistData = obj
                self?.refresh()
            }
        }.resume()
    }

    func refresh() {
        guard ready else { return }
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
        let activeAccounts: [[String: Any]] = accounts.prefix(activeCount).map { pane in
            [
                "name": pane.settings.name,
                "reload": pane.settings.reload,
                "options": pane.settings.toOptionsDict(),
                "telemetry": pane.telemetry
            ]
        }
        var state: [String: Any] = [
            "theme": mode.rawValue,
            "screenCount": activeCount,
            "layoutMode": layoutMode,
            "accounts": activeAccounts,
            "addons": addons,
            "available": extensions != nil,
            "canAdd": extensions?.busy == false,
            "note": note,
            "errors": false
        ]
        if let wishlistData { state["wishlist"] = wishlistData }
        callAsyncJavaScript("render(state)", arguments: ["state": state], in: nil, in: .page) { _ in }
    }

    private func intVal(_ any: Any?) -> Int? {
        if let i = any as? Int { return i }
        if let d = any as? Double { return Int(d) }
        if let s = any as? String { return Int(s) }
        return nil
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
            if let v = intVal(data["buyBallsQty"]), v > 0 { cfg.buyBallsQty = v }
            cfg.autoBuyPotions = (data["autoPotions"] as? Bool) ?? false
            if let v = intVal(data["potionId"]), v > 0 { cfg.potionId = v }
            if let v = intVal(data["minPotions"]), v >= 0 { cfg.minPotions = v }
            if let v = intVal(data["buyPotionsQty"]), v > 0 { cfg.buyPotionsQty = v }
            cfg.autoBuyRevives = (data["autoRevives"] as? Bool) ?? false
            if let v = intVal(data["reviveId"]), v > 0 { cfg.reviveId = v }
            if let v = intVal(data["minRevives"]), v >= 0 { cfg.minRevives = v }
            if let v = intVal(data["buyRevivesQty"]), v > 0 { cfg.buyRevivesQty = v }
            save(cfg, for: side)
        case "refreshMarket":
            ensureWishlist(force: true)
            let activeCount = max(1, min(accounts.count, screenCount))
            for pane in accounts.prefix(activeCount) { pane.refreshMarket() }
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

    func save(_ config: SessionSettings, for index: Int) {
        accounts[index].settings = config
        defaults.set(try? JSONEncoder().encode(config), forKey: "sessao.\(index)")
        refresh()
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
