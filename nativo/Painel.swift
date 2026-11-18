import AppKit
import Network
import WebKit

@MainActor
final class GamePanel: NSObject {
    let extensions: PanelExtensions?
    let sidebar: Sidebar
    private let modePicker = NSPopUpButton(frame: .zero, pullsDown: false)
    private(set) var displayMode = DisplayMode.system
    private let defaults: UserDefaults
    private var sidebarLeading: NSLayoutConstraint!
    let window: NSWindow
    let accounts: [AccountPane]
    private let monitor = NWPathMonitor()
    private var timer: Timer?

    init(url: URL, script: String, stores: [WKWebsiteDataStore],
         retryDelays: [TimeInterval] = [30, 60, 120, 180],
         extensionDirectory: URL? = nil, defaults: UserDefaults = .standard,
         notify: @escaping (Int, GameStatus) -> Void) {
        precondition(stores.count == 2 && !retryDelays.isEmpty)
        self.defaults = defaults
        let library: PanelExtensions?
        if #available(macOS 15.4, *) {
            let root = extensionDirectory ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                .appendingPathComponent("com.jadlabs.painelpokeidle.webkit/Extensoes")
            library = ExtensionLibrary(stores: stores, root: root)
        } else { library = nil }
        extensions = library
        accounts = stores.enumerated().map { index, store in
            let config = library?.configuration(for: index) ?? WKWebViewConfiguration()
            config.websiteDataStore = store
            let settings = defaults.data(forKey: "sessao.\(index)").flatMap {
                try? JSONDecoder().decode(SessionSettings.self, from: $0)
            } ?? SessionSettings(name: "Conta \(index + 1)")
            return AccountPane(number: index + 1, settings: settings, configuration: config, url: url, script: script,
                        retryDelays: retryDelays) { notify(index + 1, $0) }
        }
        sidebar = Sidebar(accounts: accounts, extensions: library, defaults: defaults)
        let frame = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        let size = NSSize(width: min(1800, frame.width * 0.96), height: min(1080, frame.height * 0.9))
        window = NSWindow(contentRect: NSRect(origin: .zero, size: size),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable],
                          backing: .buffered, defer: false)
        super.init()
        library?.attach(accounts)
        window.title = "IdlePanel"
        window.titlebarAppearsTransparent = true
        window.backgroundColor = Identity.rail
        window.isReleasedWhenClosed = false
        window.contentMinSize = NSSize(width: min(740, size.width), height: min(400, size.height))
        let content = PanelSurface()
        window.contentView = content
        let divider = NSBox()
        divider.boxType = .separator
        let left = accounts[0], right = accounts[1]
        for view in [sidebar, left, divider, right] as [NSView] {
            view.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(view)
            view.topAnchor.constraint(equalTo: content.topAnchor, constant: view === sidebar ? 0 : 8).isActive = true
            view.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: view === sidebar ? 0 : -8).isActive = true
        }
        NSLayoutConstraint.activate([
            sidebar.widthAnchor.constraint(equalToConstant: 216),
            left.leadingAnchor.constraint(equalTo: sidebar.trailingAnchor, constant: 8),
            left.trailingAnchor.constraint(equalTo: divider.leadingAnchor, constant: -4),
            divider.widthAnchor.constraint(equalToConstant: 1),
            right.leadingAnchor.constraint(equalTo: divider.trailingAnchor, constant: 4),
            right.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -8),
            right.widthAnchor.constraint(equalTo: left.widthAnchor)
        ])
        sidebarLeading = sidebar.leadingAnchor.constraint(equalTo: content.leadingAnchor)
        sidebarLeading.isActive = true
        let toggle = NSButton(image: NSImage(systemSymbolName: "sidebar.left", accessibilityDescription: "Barra lateral")!,
                              target: self, action: #selector(toggleSidebar))
        toggle.bezelStyle = .accessoryBarAction
        toggle.frame.size = NSSize(width: 38, height: 24)
        toggle.toolTip = "Mostrar ou ocultar sessões e extensões"
        let accessory = NSTitlebarAccessoryViewController()
        accessory.view = toggle
        accessory.layoutAttribute = .left
        window.addTitlebarAccessoryViewController(accessory)
        modePicker.addItems(withTitles: DisplayMode.allCases.map(\.label))
        for (item, symbol) in zip(modePicker.itemArray, ["desktopcomputer", "sun.max", "moon"]) {
            item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
        }
        modePicker.controlSize = .small
        modePicker.bezelStyle = .accessoryBarAction
        modePicker.imagePosition = .imageOnly
        (modePicker.cell as? NSPopUpButtonCell)?.arrowPosition = .noArrow
        modePicker.setAccessibilityLabel("Aparência do painel")
        modePicker.target = self
        modePicker.action = #selector(selectAppearance)
        modePicker.frame.size = NSSize(width: 36, height: 24)
        let appearanceAccessory = NSTitlebarAccessoryViewController()
        appearanceAccessory.view = modePicker
        appearanceAccessory.layoutAttribute = .right
        window.addTitlebarAccessoryViewController(appearanceAccessory)
        setAppearance(DisplayMode(rawValue: defaults.string(forKey: "aparencia") ?? "") ?? .system)
        showSidebar(defaults.object(forKey: "mostrarBarraLateral") as? Bool ?? (size.width >= 1100))
        window.center()
        window.setFrameAutosaveName("PainelPrincipal")
    }

    @objc private func selectAppearance() {
        guard DisplayMode.allCases.indices.contains(modePicker.indexOfSelectedItem) else { return }
        setAppearance(DisplayMode.allCases[modePicker.indexOfSelectedItem])
    }

    func setAppearance(_ mode: DisplayMode) {
        displayMode = mode
        sidebar.mode = mode
        defaults.set(mode.rawValue, forKey: "aparencia")
        NSApp.appearance = mode.appearance
        modePicker.selectItem(withTitle: mode.label)
        modePicker.toolTip = "Aparência do painel · " + mode.label
        modePicker.setAccessibilityValue(mode.label)
    }

    private func showSidebar(_ show: Bool) {
        sidebarLeading.constant = show ? 0 : -216
        sidebar.isHidden = !show
    }
    @objc func toggleSidebar() {
        let show = sidebar.isHidden
        showSidebar(show)
        defaults.set(show, forKey: "mostrarBarraLateral")
    }

    func start() {
        window.makeKeyAndOrderFront(nil)
        Task {
            await extensions?.restore()
            accounts.forEach { $0.load() }
        }
        let timer = Timer(timeInterval: 2, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.accounts.forEach { $0.poll() } }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        monitor.pathUpdateHandler = { [weak self] path in
            let online = path.status == .satisfied
            DispatchQueue.main.async { self?.accounts.forEach { $0.setOnline(online) } }
        }
        monitor.start(queue: DispatchQueue(label: "com.jadlabs.painel.rede"))
    }

    func stop() {
        monitor.cancel()
        timer?.invalidate()
    }
}
