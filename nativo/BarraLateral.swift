import AppKit
import WebKit

struct SessionSettings: Codable {
    var name: String
    var alerts = true
    var reload = true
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

    func refresh() {
        guard ready else { return }
        let addons: [[String: Any]] = (extensions?.items ?? []).map { item in
            let error = extensions?.failures[item.id]
            return ["id": item.id.uuidString, "name": item.name, "enabled": item.enabled,
                    "disabled": extensions?.busy == true, "error": error != nil,
                    "hint": error ?? (item.enabled ? "Ativa nas duas sessões" : "Desativada")]
        }
        let note: String
        if extensions == nil { note = "Disponíveis a partir do macOS 15.4." }
        else if !addons.isEmpty { note = "Recarregue cada sessão para aplicar alterações." }
        else { note = "" }
        let state: [String: Any] = [
            "theme": mode.rawValue, "accounts": accounts.map { ["name": $0.settings.name, "reload": $0.settings.reload] as [String: Any] },
            "addons": addons, "available": extensions != nil, "canAdd": extensions?.busy == false, "note": note, "errors": false
        ]
        callAsyncJavaScript("render(state)", arguments: ["state": state], in: nil, in: .page) { _ in }
    }

    fileprivate func receive(_ data: [String: Any]) {
        let id = data["id"] as? String ?? ""
        switch data["action"] as? String {
        case "ready": ready = true; refresh()
        case "session":
            if let index = Int(id), accounts.indices.contains(index) { configure(index) }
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
            let config = SessionSettings(name: name.isEmpty ? "Conta \(index + 1)" : name,
                                         alerts: sound.state == .on, reload: reload.state == .on)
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
        entry(item.enabled ? "Desativar nas duas sessões" : "Ativar nas duas sessões",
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
