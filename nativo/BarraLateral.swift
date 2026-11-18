import AppKit

private final class SidebarContent: NSView {
    override var isFlipped: Bool { true }
    override func draw(_ dirtyRect: NSRect) {
        Identity.rail.setFill()
        dirtyRect.fill()
        let wash = NSRect(x: 0, y: 0, width: bounds.width, height: min(310, bounds.height))
        NSGradient(starting: Identity.wash, ending: Identity.rail)?.draw(in: wash, angle: 90)
    }
}

struct SessionSettings: Codable {
    var name: String
    var alerts = true
    var reload = true
}

@MainActor
final class Sidebar: NSScrollView {
    private let stack = NSStackView()
    private let accounts: [AccountPane]
    private let extensions: PanelExtensions?
    private let defaults: UserDefaults

    init(accounts: [AccountPane], extensions: PanelExtensions?, defaults: UserDefaults) {
        self.accounts = accounts
        self.extensions = extensions
        self.defaults = defaults
        super.init(frame: .zero)
        let body = SidebarContent()
        documentView = body
        drawsBackground = true
        backgroundColor = Identity.rail
        hasVerticalScroller = true
        autohidesScrollers = true
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 8
        stack.translatesAutoresizingMaskIntoConstraints = false
        body.translatesAutoresizingMaskIntoConstraints = false
        body.addSubview(stack)
        let fitViewport = body.heightAnchor.constraint(equalTo: contentView.heightAnchor)
        fitViewport.priority = .defaultLow
        NSLayoutConstraint.activate([
            fitViewport,
            body.widthAnchor.constraint(equalTo: contentView.widthAnchor),
            body.topAnchor.constraint(equalTo: contentView.topAnchor),
            body.leadingAnchor.constraint(equalTo: contentView.leadingAnchor),
            stack.leadingAnchor.constraint(equalTo: body.leadingAnchor, constant: 12),
            stack.trailingAnchor.constraint(equalTo: body.trailingAnchor, constant: -12),
            stack.topAnchor.constraint(equalTo: body.topAnchor, constant: 12),
            stack.bottomAnchor.constraint(lessThanOrEqualTo: body.bottomAnchor, constant: -16)
        ])
        extensions?.changed = { [weak self] in self?.refresh() }
        refresh()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    private func heading(_ text: String) {
        let label = NSTextField(labelWithString: text)
        label.font = .systemFont(ofSize: 11, weight: .bold)
        label.textColor = Identity.heading
        stack.addArrangedSubview(label)
    }

    func refresh() {
        for view in stack.arrangedSubviews { stack.removeArrangedSubview(view); view.removeFromSuperview() }
        let mark = NSImageView()
        mark.image = Bundle.main.url(forResource: "simbolo", withExtension: "png").flatMap(NSImage.init(contentsOf:))
        mark.imageScaling = .scaleProportionallyUpOrDown
        mark.widthAnchor.constraint(equalToConstant: 38).isActive = true
        mark.heightAnchor.constraint(equalToConstant: 38).isActive = true
        let wordmark = NSTextField(labelWithString: "IdlePanel")
        wordmark.font = .systemFont(ofSize: 21, weight: .bold)
        wordmark.textColor = Identity.ink
        let brand = NSStackView(views: [mark, wordmark])
        brand.spacing = 6
        let plate = BrandPlate()
        brand.translatesAutoresizingMaskIntoConstraints = false
        plate.addSubview(brand)
        addWide(plate)
        NSLayoutConstraint.activate([
            plate.heightAnchor.constraint(equalToConstant: 68),
            brand.leadingAnchor.constraint(equalTo: plate.leadingAnchor, constant: 10),
            brand.centerYAnchor.constraint(equalTo: plate.centerYAnchor)
        ])
        stack.setCustomSpacing(16, after: plate)
        heading("Sessões")
        for (index, account) in accounts.enumerated() {
            let button = SessionButton(name: account.settings.name, number: index + 1,
                                       target: self, action: #selector(configure(_:)))
            button.tag = index
            button.toolTip = "Configurar " + account.settings.name
            addWide(button)
        }

        let line = NSBox()
        line.boxType = .separator
        addWide(line)
        stack.setCustomSpacing(14, after: line)
        heading("Extensões")
        guard let extensions else {
            addNote("Disponíveis a partir do macOS 15.4.")
            return
        }
        for (i, item) in extensions.items.enumerated() {
            let button = NSButton(title: item.name, target: self, action: #selector(extensionMenu(_:)))
            button.tag = i
            let failed = extensions.failures[item.id]
            let symbol = failed != nil ? "exclamationmark.triangle" : (item.enabled ? "checkmark.circle.fill" : "circle")
            button.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
            button.imagePosition = .imageLeading
            button.contentTintColor = failed != nil ? .systemOrange : (item.enabled ? .controlAccentColor : .secondaryLabelColor)
            button.alignment = .left
            button.bezelStyle = .accessoryBarAction
            button.isEnabled = !extensions.busy
            button.toolTip = failed ?? (item.enabled ? "Ativa nas duas sessões" : "Desativada")
            addWide(button)
        }
        let add = NSButton(title: "Adicionar extensão…", target: self, action: #selector(addExtension))
        add.isEnabled = !extensions.busy
        add.image = NSImage(systemSymbolName: "plus", accessibilityDescription: nil)
        add.imagePosition = .imageLeading
        add.bezelStyle = .rounded
        addWide(add)
        if !extensions.items.isEmpty { addNote("Alterações entram em vigor nas páginas ao recarregar cada sessão.") }
    }

    private func addWide(_ view: NSView) {
        stack.addArrangedSubview(view)
        view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
    }
    private func addNote(_ text: String) {
        let label = NSTextField(wrappingLabelWithString: text)
        label.font = .systemFont(ofSize: 11)
        label.textColor = Identity.muted
        addWide(label)
    }

    @objc private func configure(_ sender: NSButton) {
        guard let window else { return }
        let pane = accounts[sender.tag]
        let alert = NSAlert()
        alert.messageText = "Configurar sessão"
        alert.addButton(withTitle: "Salvar")
        alert.addButton(withTitle: "Cancelar")
        let field = NSTextField(string: pane.settings.name)
        field.placeholderString = "Conta \(sender.tag + 1)"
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
        let index = sender.tag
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
    @objc private func addExtension() {
        if let window { extensions?.choose(in: window) }
    }
    @objc private func extensionMenu(_ sender: NSButton) {
        guard let extensions, extensions.items.indices.contains(sender.tag) else { return }
        let item = extensions.items[sender.tag]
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
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: sender.bounds.minY), in: sender)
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
