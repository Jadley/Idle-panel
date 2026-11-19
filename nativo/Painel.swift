import AppKit
import Network
import WebKit

@MainActor
final class GamePanel: NSObject, NSWindowDelegate {
    private static let sidebarWidth: CGFloat = 315
    let extensions: PanelExtensions?
    let sidebar: Sidebar
    private let modePicker = NSPopUpButton(frame: .zero, pullsDown: false)
    private let screenPicker = NSSegmentedControl()
    private let layoutButton = NSButton(title: "⊞ 2×2", target: nil, action: nil)
    private(set) var displayMode = DisplayMode.system
    private(set) var screenCount = 2
    private(set) var layoutMode = "grid"
    private let defaults: UserDefaults
    private var sidebarLeading: NSLayoutConstraint!
    private let gridContainer = NSView()
    private var gridConstraints: [NSLayoutConstraint] = []
    private var statusItem: NSStatusItem?
    private var allowTerminate = false
    private var backgroundActivity: NSObjectProtocol?
    let window: NSWindow
    let accounts: [AccountPane]
    private let monitor = NWPathMonitor()
    private var timer: Timer?

    init(url: URL, script: String, stores: [WKWebsiteDataStore],
         retryDelays: [TimeInterval] = [30, 60, 120, 180],
         extensionDirectory: URL? = nil, defaults: UserDefaults = .standard,
         notify: @escaping (Int, GameStatus) -> Void) {
        precondition(stores.count >= 2 && stores.count <= 4 && !retryDelays.isEmpty)
        self.defaults = defaults
        let savedCount = defaults.integer(forKey: "screenCount")
        screenCount = (savedCount >= 1 && savedCount <= stores.count) ? savedCount : min(2, stores.count)
        let savedLayout = defaults.string(forKey: "layoutMode") ?? "grid"
        layoutMode = (savedLayout == "cols" || savedLayout == "grid") ? savedLayout : "grid"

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
        sidebar.screenCount = screenCount
        sidebar.layoutMode = layoutMode

        let frame = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        let size = NSSize(width: min(1800, frame.width * 0.96), height: min(1080, frame.height * 0.9))
        window = NSWindow(contentRect: NSRect(origin: .zero, size: size),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable],
                          backing: .buffered, defer: false)
        super.init()
        window.delegate = self
        library?.attach(accounts)
        window.title = "IdlePanel"
        window.titlebarAppearsTransparent = true
        window.backgroundColor = Identity.rail
        window.isReleasedWhenClosed = false
        window.contentMinSize = NSSize(width: min(780, size.width), height: min(440, size.height))

        let content = PanelSurface()
        window.contentView = content

        sidebar.translatesAutoresizingMaskIntoConstraints = false
        gridContainer.translatesAutoresizingMaskIntoConstraints = false
        content.addSubview(sidebar)
        content.addSubview(gridContainer)

        for pane in accounts {
            pane.translatesAutoresizingMaskIntoConstraints = false
            gridContainer.addSubview(pane)
        }

        sidebarLeading = sidebar.leadingAnchor.constraint(equalTo: content.leadingAnchor)
        NSLayoutConstraint.activate([
            sidebar.topAnchor.constraint(equalTo: content.topAnchor),
            sidebar.bottomAnchor.constraint(equalTo: content.bottomAnchor),
            sidebar.widthAnchor.constraint(equalToConstant: Self.sidebarWidth),
            sidebarLeading,
            gridContainer.topAnchor.constraint(equalTo: content.topAnchor, constant: 8),
            gridContainer.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -8),
            gridContainer.leadingAnchor.constraint(equalTo: sidebar.trailingAnchor, constant: 8),
            gridContainer.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -8)
        ])

        sidebar.onScreenCountRequested = { [weak self] count in self?.setScreenCount(count) }
        sidebar.onLayoutToggleRequested = { [weak self] in self?.toggleLayoutMode() }

        setupTitlebarAccessories()
        setupStatusBarItem()
        rebuildGrid()
        setAppearance(DisplayMode(rawValue: defaults.string(forKey: "aparencia") ?? "") ?? .system)
        showSidebar(defaults.object(forKey: "mostrarBarraLateral") as? Bool ?? (size.width >= 1100))
        window.center()
        window.setFrameAutosaveName("PainelPrincipal")
    }

    private func setupTitlebarAccessories() {
        let leftBar = NSStackView()
        leftBar.orientation = .horizontal
        leftBar.spacing = 6
        leftBar.edgeInsets = .init(top: 0, left: 4, bottom: 0, right: 4)

        let toggle = NSButton(image: NSImage(systemSymbolName: "sidebar.left", accessibilityDescription: "Barra lateral")!,
                              target: self, action: #selector(toggleSidebar))
        toggle.bezelStyle = .accessoryBarAction
        toggle.toolTip = "Mostrar ou ocultar sessões e monitor"
        leftBar.addArrangedSubview(toggle)

        screenPicker.segmentCount = accounts.count
        for i in 0..<accounts.count {
            screenPicker.setLabel("\(i + 1)T", forSegment: i)
            screenPicker.setWidth(32, forSegment: i)
        }
        screenPicker.segmentStyle = .rounded
        screenPicker.controlSize = .small
        screenPicker.target = self
        screenPicker.action = #selector(screenPickerChanged)
        leftBar.addArrangedSubview(screenPicker)

        layoutButton.bezelStyle = .accessoryBarAction
        layoutButton.controlSize = .small
        layoutButton.target = self
        layoutButton.action = #selector(toggleLayoutMode)
        leftBar.addArrangedSubview(layoutButton)

        leftBar.frame.size = NSSize(width: 240, height: 26)
        let leftAccessory = NSTitlebarAccessoryViewController()
        leftAccessory.view = leftBar
        leftAccessory.layoutAttribute = .left
        window.addTitlebarAccessoryViewController(leftAccessory)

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
    }

    private func setupStatusBarItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let btn = item.button {
            if let img = NSImage(systemSymbolName: "rectangle.split.2x2", accessibilityDescription: "IdlePanel") {
                btn.image = img
            } else {
                btn.title = "IdlePanel"
            }
            btn.toolTip = "IdlePanel (rodando em segundo plano)"
        }
        let menu = NSMenu()
        let openItem = NSMenuItem(title: "Abrir IdlePanel", action: #selector(restoreFromTray), keyEquivalent: "")
        openItem.target = self
        menu.addItem(openItem)

        let reloadItem = NSMenuItem(title: "Recarregar todas as telas", action: #selector(reloadAllActive), keyEquivalent: "")
        reloadItem.target = self
        menu.addItem(reloadItem)

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: "Sair completamente", action: #selector(forceQuit), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)

        item.menu = menu
        statusItem = item
    }

    @objc func restoreFromTray() {
        NSApp.setActivationPolicy(.regular)
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc private func reloadAllActive() {
        for pane in accounts.prefix(screenCount) {
            pane.manualReload()
        }
    }

    @objc func forceQuit() {
        allowTerminate = true
        NSApp.terminate(nil)
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if allowTerminate { return true }
        window.orderOut(nil)
        return false
    }

    @objc private func screenPickerChanged() {
        let idx = screenPicker.selectedSegment
        guard idx >= 0 else { return }
        setScreenCount(idx + 1)
    }

    func setScreenCount(_ count: Int) {
        let clamped = max(1, min(accounts.count, count))
        screenCount = clamped
        defaults.set(clamped, forKey: "screenCount")
        sidebar.screenCount = clamped
        rebuildGrid()
        if timer != nil {
            for pane in accounts.prefix(clamped) { pane.startIfNeeded() }
        }
    }

    @objc func toggleLayoutMode() {
        layoutMode = (layoutMode == "cols") ? "grid" : "cols"
        defaults.set(layoutMode, forKey: "layoutMode")
        sidebar.layoutMode = layoutMode
        rebuildGrid()
    }

    private func rebuildGrid() {
        NSLayoutConstraint.deactivate(gridConstraints)
        gridConstraints.removeAll()

        let count = max(1, min(accounts.count, screenCount))
        let useGrid = count >= 3 && layoutMode != "cols"
        let gap: CGFloat = 8

        for (i, pane) in accounts.enumerated() {
            let active = i < count
            pane.activeInGrid = active
            pane.isHidden = !active
        }

        if count == 1 {
            let p0 = accounts[0]
            gridConstraints.append(contentsOf: [
                p0.topAnchor.constraint(equalTo: gridContainer.topAnchor),
                p0.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor),
                p0.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                p0.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor)
            ])
        } else if !useGrid {
            for i in 0..<count {
                let p = accounts[i]
                gridConstraints.append(p.topAnchor.constraint(equalTo: gridContainer.topAnchor))
                gridConstraints.append(p.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor))
                if i == 0 {
                    gridConstraints.append(p.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor))
                } else {
                    let prev = accounts[i - 1]
                    gridConstraints.append(p.leadingAnchor.constraint(equalTo: prev.trailingAnchor, constant: gap))
                    gridConstraints.append(p.widthAnchor.constraint(equalTo: prev.widthAnchor))
                }
                if i == count - 1 {
                    gridConstraints.append(p.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor))
                }
            }
        } else {
            let p0 = accounts[0], p1 = accounts[1], p2 = accounts[2]
            gridConstraints.append(contentsOf: [
                p0.topAnchor.constraint(equalTo: gridContainer.topAnchor),
                p0.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                p1.topAnchor.constraint(equalTo: gridContainer.topAnchor),
                p1.leadingAnchor.constraint(equalTo: p0.trailingAnchor, constant: gap),
                p1.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor),
                p1.widthAnchor.constraint(equalTo: p0.widthAnchor),
                p1.heightAnchor.constraint(equalTo: p0.heightAnchor),
                p2.topAnchor.constraint(equalTo: p0.bottomAnchor, constant: gap),
                p2.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                p2.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor),
                p2.heightAnchor.constraint(equalTo: p0.heightAnchor)
            ])
            if count == 3 {
                gridConstraints.append(p2.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor))
            } else {
                let p3 = accounts[3]
                gridConstraints.append(contentsOf: [
                    p3.topAnchor.constraint(equalTo: p1.bottomAnchor, constant: gap),
                    p3.leadingAnchor.constraint(equalTo: p2.trailingAnchor, constant: gap),
                    p3.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor),
                    p3.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor),
                    p3.widthAnchor.constraint(equalTo: p2.widthAnchor),
                    p3.heightAnchor.constraint(equalTo: p2.heightAnchor)
                ])
            }
        }

        NSLayoutConstraint.activate(gridConstraints)
        if screenPicker.segmentCount >= count {
            screenPicker.selectedSegment = count - 1
        }
        layoutButton.isHidden = count <= 2
        layoutButton.title = (layoutMode == "cols") ? "▥ Colunas" : "⊞ 2×2"
        layoutButton.toolTip = (layoutMode == "cols") ? "Alternar para grade 2×2" : "Alternar para colunas lado a lado"
        gridContainer.layoutSubtreeIfNeeded()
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
        sidebarLeading.constant = show ? 0 : -Self.sidebarWidth
        sidebar.isHidden = !show
    }

    @objc func toggleSidebar() {
        let show = sidebar.isHidden
        showSidebar(show)
        defaults.set(show, forKey: "mostrarBarraLateral")
    }

    func start() {
        backgroundActivity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiatedAllowingIdleSystemSleep],
            reason: "Monitoramento e reconexão contínua das sessões do PokéIdle em segundo plano"
        )
        window.makeKeyAndOrderFront(nil)
        Task {
            await extensions?.restore()
            for pane in accounts.prefix(screenCount) { pane.startIfNeeded() }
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
        if let backgroundActivity {
            ProcessInfo.processInfo.endActivity(backgroundActivity)
            self.backgroundActivity = nil
        }
        if let statusItem {
            NSStatusBar.system.removeStatusItem(statusItem)
            self.statusItem = nil
        }
        monitor.cancel()
        timer?.invalidate()
    }
}
