import AppKit
import Darwin
import Network
import WebKit

@MainActor
final class GamePanel: NSObject, NSWindowDelegate {
    private static let sidebarWidth: CGFloat = 330
    let extensions: PanelExtensions?
    let sidebar: Sidebar
    private var lives: LivesManager!
    private var updater: AutoUpdater!
    private let modePicker = NSPopUpButton(frame: .zero, pullsDown: false)
    private let screenPicker = NSSegmentedControl()
    private let accountsButton = NSButton(title: "Contas", target: nil, action: nil)
    private let layoutButton = NSButton(title: "⊞ 2×2", target: nil, action: nil)
    private let ultraButton = NSButton(title: "⚡ ULTRA", target: nil, action: nil)
    private let echoButton = NSButton(title: "🎯 Eco", target: nil, action: nil)
    private let zoomButton = NSButton(title: "🔍 100%", target: nil, action: nil)
    private let updateButton = NSButton(title: "🔄 Update", target: nil, action: nil)
    private let ramLabel = NSTextField(labelWithString: "")

    private(set) var displayMode = DisplayMode.system
    private(set) var screenCount = 2
    private(set) var layoutMode = "grid"
    private var layoutBeforeFocus = "grid"
    private(set) var focusedIndex = 0
    private(set) var stackedTwo = false
    private(set) var zoomLevel = 1.0
    private(set) var ultraEnabled = false
    private(set) var reduceMotionEnabled = true
    private(set) var echoEnabled = false

    private let defaults: UserDefaults
    private var viewProfiles: [Int: [Int]]
    private var sidebarLeading: NSLayoutConstraint!
    private let gridContainer = NSView()
    private var gridConstraints: [NSLayoutConstraint] = []
    private var statusItem: NSStatusItem?
    private var allowTerminate = false
    private var backgroundActivity: NSObjectProtocol?
    private var keyMonitor: Any?
    let window: NSWindow
    private(set) var accounts: [AccountPane]
    var activeAccountIndices: [Int] {
        let preferred = (viewProfiles[screenCount] ?? []).prefix(screenCount).compactMap { profile in
            accounts.firstIndex { $0.settings.profileSlot == profile }
        }
        var seen = Set<Int>()
        return Array((preferred + accounts.indices).filter { seen.insert($0).inserted }.prefix(screenCount))
    }
    private var activeAccounts: [AccountPane] { activeAccountIndices.map { accounts[$0] } }
    private let monitor = NWPathMonitor()
    private var timer: Timer?
    private var echoTimer: Timer?
    private var echoBusy = false
    private var pollTicks = 0

    init(url: URL, script: String, stores: [WKWebsiteDataStore],
         retryDelays: [TimeInterval] = [30, 60, 120, 180],
         extensionDirectory: URL? = nil, defaults: UserDefaults = .standard,
         notify: @escaping (Int, GameStatus) -> Void) {
        precondition(stores.count >= 2 && stores.count <= 4 && !retryDelays.isEmpty)
        self.defaults = defaults
        viewProfiles = [
            1: defaults.array(forKey: "viewProfiles.1") as? [Int] ?? [],
            2: defaults.array(forKey: "viewProfiles.2") as? [Int] ?? []
        ]
        let savedCount = defaults.integer(forKey: "screenCount")
        screenCount = (savedCount >= 1 && savedCount <= stores.count) ? savedCount : min(2, stores.count)
        let savedLayout = defaults.string(forKey: "layoutMode") ?? "grid"
        layoutMode = ["cols", "grid", "focus"].contains(savedLayout) ? savedLayout : "grid"
        layoutBeforeFocus = defaults.string(forKey: "layoutBeforeFocus") ?? "grid"
        if !["cols", "grid"].contains(layoutBeforeFocus) { layoutBeforeFocus = "grid" }
        focusedIndex = max(0, min(stores.count - 1, defaults.integer(forKey: "focusedIndex")))
        stackedTwo = defaults.bool(forKey: "stackedTwo")
        let savedZoom = defaults.object(forKey: "zoomLevel") as? Double ?? 1.0
        zoomLevel = max(0.5, min(1.5, savedZoom))
        ultraEnabled = defaults.bool(forKey: "ultraEnabled")
        reduceMotionEnabled = defaults.object(forKey: "reduceMotion") as? Bool ?? true

        let library: PanelExtensions?
        if #available(macOS 15.4, *) {
            let root = extensionDirectory ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                .appendingPathComponent("com.jadlabs.painelpokeidle.webkit/Extensoes")
            library = ExtensionLibrary(stores: stores, root: root)
        } else { library = nil }
        extensions = library

        var loadedSettings: [SessionSettings] = (0..<stores.count).map { index in
            if let data = defaults.data(forKey: "sessao.\(index)"),
               let decoded = try? JSONDecoder().decode(SessionSettings.self, from: data) {
                return decoded
            }
            return SessionSettings(name: "Conta \(index + 1)", profileSlot: index + 1)
        }
        var usedSlots = Set<Int>()
        var repairedProfiles = false
        for i in loadedSettings.indices {
            let s = loadedSettings[i].profileSlot
            if s < 1 || s > stores.count || usedSlots.contains(s) {
                let free = (1...stores.count).first(where: { !usedSlots.contains($0) }) ?? (i + 1)
                loadedSettings[i].profileSlot = free
                repairedProfiles = true
            }
            usedSlots.insert(loadedSettings[i].profileSlot)
        }

        var panesByStore = Array<AccountPane?>(repeating: nil, count: stores.count)
        var builtAccounts: [AccountPane] = []
        for (index, settings) in loadedSettings.enumerated() {
            let storeIdx = max(0, min(stores.count - 1, settings.profileSlot - 1))
            let config = library?.configuration(for: storeIdx) ?? WKWebViewConfiguration()
            config.websiteDataStore = stores[storeIdx]
            let pane = AccountPane(number: index + 1, settings: settings, configuration: config, url: url, script: script,
                                   retryDelays: retryDelays) { notify(index + 1, $0) }
            pane.reduceMotionPreference = reduceMotionEnabled
            pane.ultraPreference = ultraEnabled
            builtAccounts.append(pane)
            panesByStore[storeIdx] = pane
        }
        accounts = builtAccounts
        sidebar = Sidebar(accounts: builtAccounts, extensions: library, defaults: defaults)
        if repairedProfiles { sidebar.persistAllSettings() }
        sidebar.layoutMode = layoutMode
        sidebar.stackedTwo = stackedTwo
        sidebar.focusedIndex = focusedIndex
        sidebar.zoomLevel = zoomLevel
        sidebar.ultraEnabled = ultraEnabled
        sidebar.reduceMotionEnabled = reduceMotionEnabled

        let frame = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        let size = NSSize(width: min(1840, frame.width * 0.96), height: min(1080, frame.height * 0.9))
        window = NSWindow(contentRect: NSRect(origin: .zero, size: size),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable],
                          backing: .buffered, defer: false)
        super.init()
        if layoutMode == "focus" && !activeAccountIndices.contains(focusedIndex) {
            layoutMode = layoutBeforeFocus
            sidebar.layoutMode = layoutMode
        }
        window.delegate = self
        library?.attach(panesByStore.compactMap { $0 })

        lives = LivesManager(
            defaults: defaults,
            getAccounts: { [weak self] in self?.accounts ?? [] },
            onStateChanged: { [weak self] in self?.sidebar.refresh() }
        )
        sidebar.lives = lives

        updater = AutoUpdater(
            onStateChanged: { [weak self] in
                self?.syncToolbarButtons()
                self?.sidebar.refresh()
            }
        )
        sidebar.updater = updater

        for pane in accounts {
            pane.onFocusToggleRequested = { [weak self, weak pane] in
                guard let self, let pane, let idx = self.accounts.firstIndex(where: { $0 === pane }) else { return }
                self.toggleFocus(idx)
            }
            pane.onOfficialStreamers = { [weak self] tw, kk in
                self?.lives.updateOfficialStreamers(twitch: tw, kick: kk)
            }
        }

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
        sidebar.onStackedTwoToggleRequested = { [weak self] in self?.toggleStackedTwo() }
        sidebar.onFocusRequested = { [weak self] idx in self?.toggleFocus(idx) }
        sidebar.onZoomRequested = { [weak self] z in self?.setZoom(z) }
        sidebar.onUltraToggleRequested = { [weak self] in self?.setUltra(!(self?.ultraEnabled ?? false)) }
        sidebar.onReduceMotionToggleRequested = { [weak self] in self?.setReduceMotion(!(self?.reduceMotionEnabled ?? true)) }
        sidebar.onEchoToggleRequested = { [weak self] in self?.setEcho(!(self?.echoEnabled ?? false)) }
        sidebar.onSwapRequested = { [weak self] a, b in self?.swapAccounts(a, b) }
        sidebar.onPowerToggled = { [weak self] side in self?.toggleAccountPower(side) }

        setupTitlebarAccessories()
        setupStatusBarItem()
        rebuildGrid()
        applyZoomToAllPanes()
        updateRamBadge()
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
            screenPicker.setWidth(30, forSegment: i)
        }
        screenPicker.segmentStyle = .rounded
        screenPicker.controlSize = .small
        screenPicker.target = self
        screenPicker.action = #selector(screenPickerChanged)
        leftBar.addArrangedSubview(screenPicker)

        accountsButton.toolTip = "Escolher quais contas aparecem nas telas"
        for (btn, sel) in [
            (accountsButton, #selector(openAccountMenu(_:))),
            (layoutButton, #selector(layoutToolbarClicked)),
            (ultraButton, #selector(ultraToolbarClicked)),
            (echoButton, #selector(echoToolbarClicked)),
            (zoomButton, #selector(zoomToolbarClicked(_:))),
            (updateButton, #selector(updateToolbarClicked))
        ] {
            btn.bezelStyle = .accessoryBarAction
            btn.controlSize = .small
            btn.target = self
            btn.action = sel
            leftBar.addArrangedSubview(btn)
        }

        ramLabel.font = .monospacedDigitSystemFont(ofSize: 11, weight: .medium)
        ramLabel.textColor = Identity.muted
        leftBar.addArrangedSubview(ramLabel)

        leftBar.frame.size = NSSize(width: 560, height: 26)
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
        syncToolbarButtons()
    }

    private func syncToolbarButtons() {
        ultraButton.title = ultraEnabled ? "⚡ ULTRA ✓" : "⚡ ULTRA"
        echoButton.title = echoEnabled ? "🎯 Eco ✓" : "🎯 Eco"
        zoomButton.title = "🔍 \(Int(round(zoomLevel * 100)))%"
        if let updater {
            if updater.downloading { updateButton.title = "⏳ Atualizando…" }
            else if updater.checking { updateButton.title = "🔄 Checando…" }
            else if updater.updateAvailable { updateButton.title = "⬆️ Update (\(updater.latestLabel))" }
            else { updateButton.title = "🔄 v\(updater.currentVersion)" }
            updateButton.toolTip = updater.statusText + " · Clique para verificar/atualizar pelo GitHub"
        }
    }

    @objc private func updateToolbarClicked() {
        Task { await updater?.triggerInteractive(in: window) }
    }

    @objc private func layoutToolbarClicked() {
        if layoutMode == "focus" { exitFocus() }
        else if screenCount == 2 { toggleStackedTwo() }
        else { toggleLayoutMode() }
    }

    @objc private func ultraToolbarClicked() { setUltra(!ultraEnabled) }
    @objc private func echoToolbarClicked() { setEcho(!echoEnabled) }

    @objc private func zoomToolbarClicked(_ sender: NSButton) {
        let menu = NSMenu()
        for pct in [50, 67, 75, 80, 90, 100, 110, 125, 150] {
            let z = Double(pct) / 100.0
            let item = menu.addItem(withTitle: "\(pct)%", action: #selector(selectZoomMenuItem(_:)), keyEquivalent: "")
            item.target = self
            item.tag = pct
            item.state = abs(zoomLevel - z) < 0.02 ? .on : .off
        }
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: sender.bounds.height), in: sender)
    }

    @objc private func selectZoomMenuItem(_ item: NSMenuItem) {
        setZoom(Double(item.tag) / 100.0)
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

        let ultraItem = NSMenuItem(title: "Alternar Modo ULTRA", action: #selector(ultraToolbarClicked), keyEquivalent: "")
        ultraItem.target = self
        menu.addItem(ultraItem)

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
        sidebar.refresh()
    }

    func windowDidDeminiaturize(_ notification: Notification) {
        sidebar.refresh()
    }

    @objc private func reloadAllActive() {
        for pane in activeAccounts where !pane.settings.off {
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

    @objc private func openAccountMenu(_ sender: NSButton) {
        let selected = activeAccountIndices
        guard selected.count <= 2 else { return }
        let menu = NSMenu()
        for (screen, index) in selected.enumerated() {
            let options = selected.count == 1 ? menu : NSMenu()
            if options !== menu {
                let item = menu.addItem(withTitle: "Tela \(screen + 1) · \(accounts[index].settings.name)", action: nil, keyEquivalent: "")
                item.submenu = options
            }
            for (candidate, pane) in accounts.enumerated() {
                let item = options.addItem(withTitle: "\(candidate + 1) · \(pane.settings.name)",
                    action: #selector(selectAccountMenuItem(_:)), keyEquivalent: "")
                item.target = self
                item.representedObject = [screen, pane.settings.profileSlot]
                item.state = candidate == index ? .on : .off
            }
        }
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: sender.bounds.height), in: sender)
    }

    @objc private func selectAccountMenuItem(_ item: NSMenuItem) {
        guard let selection = item.representedObject as? [Int], selection.count == 2 else { return }
        setVisibleAccount(screen: selection[0], profile: selection[1])
    }

    func setVisibleAccount(screen: Int, profile: Int) {
        var selected = activeAccountIndices
        guard screenCount <= 2, selected.indices.contains(screen),
              let index = accounts.firstIndex(where: { $0.settings.profileSlot == profile }),
              selected[screen] != index else { return }
        let previous = selected[screen]
        if let other = selected.firstIndex(of: index) { selected.swapAt(screen, other) }
        else { selected[screen] = index }
        let profiles = selected.map { accounts[$0].settings.profileSlot }
        viewProfiles[screenCount] = profiles
        defaults.set(profiles, forKey: "viewProfiles.\(screenCount)")
        if focusedIndex == previous && !selected.contains(previous) {
            focusedIndex = index
            defaults.set(index, forKey: "focusedIndex")
        }
        updateVisibleAccounts()
    }

    func setScreenCount(_ count: Int) {
        let clamped = max(1, min(accounts.count, count))
        screenCount = clamped
        if layoutMode == "focus" {
            layoutMode = layoutBeforeFocus
            defaults.set(layoutMode, forKey: "layoutMode")
        }
        if !activeAccountIndices.contains(focusedIndex) {
            focusedIndex = activeAccountIndices[0]
            defaults.set(focusedIndex, forKey: "focusedIndex")
        }
        defaults.set(clamped, forKey: "screenCount")
        updateVisibleAccounts()
    }

    private func updateVisibleAccounts() {
        sidebar.layoutMode = layoutMode
        sidebar.focusedIndex = focusedIndex
        rebuildGrid()
        applyZoomToAllPanes()
        if timer != nil {
            for pane in activeAccounts { pane.startIfNeeded() }
            Task { await lives.syncAccounts() }
        }
    }

    @objc func toggleLayoutMode() {
        if layoutMode == "focus" {
            exitFocus()
            return
        }
        layoutMode = (layoutMode == "cols") ? "grid" : "cols"
        layoutBeforeFocus = layoutMode
        defaults.set(layoutMode, forKey: "layoutMode")
        defaults.set(layoutBeforeFocus, forKey: "layoutBeforeFocus")
        sidebar.layoutMode = layoutMode
        rebuildGrid()
    }

    func toggleStackedTwo() {
        if layoutMode == "focus" { exitFocus() }
        stackedTwo.toggle()
        defaults.set(stackedTwo, forKey: "stackedTwo")
        sidebar.stackedTwo = stackedTwo
        rebuildGrid()
    }

    func toggleFocus(_ index: Int) {
        guard activeAccountIndices.contains(index) else { return }
        if layoutMode == "focus" {
            if focusedIndex == index {
                exitFocus()
                return
            }
            focusedIndex = index
        } else {
            layoutBeforeFocus = layoutMode
            layoutMode = "focus"
            focusedIndex = index
        }
        defaults.set(layoutMode, forKey: "layoutMode")
        defaults.set(layoutBeforeFocus, forKey: "layoutBeforeFocus")
        defaults.set(focusedIndex, forKey: "focusedIndex")
        sidebar.layoutMode = layoutMode
        sidebar.focusedIndex = focusedIndex
        rebuildGrid()
        applyZoomToAllPanes()
    }

    func exitFocus() {
        guard layoutMode == "focus" else { return }
        layoutMode = ["cols", "grid"].contains(layoutBeforeFocus) ? layoutBeforeFocus : "grid"
        defaults.set(layoutMode, forKey: "layoutMode")
        sidebar.layoutMode = layoutMode
        rebuildGrid()
        applyZoomToAllPanes()
    }

    func setZoom(_ zoom: Double) {
        let clamped = round(max(0.5, min(1.5, zoom)) * 100) / 100
        zoomLevel = clamped
        defaults.set(clamped, forKey: "zoomLevel")
        applyZoomToAllPanes()
        syncToolbarButtons()
        sidebar.zoomLevel = clamped
    }

    private func applyZoomToAllPanes() {
        let focused = layoutMode == "focus"
        for (i, pane) in accounts.enumerated() {
            let z = (focused && i == focusedIndex) ? 1.0 : zoomLevel
            pane.applyZoom(z)
        }
    }

    func setUltra(_ on: Bool) {
        ultraEnabled = on
        defaults.set(on, forKey: "ultraEnabled")
        for pane in accounts { pane.applyUltra(on) }
        syncToolbarButtons()
        sidebar.ultraEnabled = on
    }

    func setReduceMotion(_ on: Bool) {
        reduceMotionEnabled = on
        defaults.set(on, forKey: "reduceMotion")
        for pane in accounts { pane.applyReduceMotion(on) }
        sidebar.reduceMotionEnabled = on
    }

    func setEcho(_ on: Bool) {
        echoEnabled = on
        echoTimer?.invalidate()
        echoTimer = nil
        if on {
            let t = Timer(timeInterval: 0.26, repeats: true) { [weak self] _ in
                Task { @MainActor in await self?.pumpEcho() }
            }
            RunLoop.main.add(t, forMode: .common)
            echoTimer = t
        }
        for pane in accounts { pane.setEchoEnabled(on) }
        syncToolbarButtons()
        sidebar.echoEnabled = on
    }

    private func pumpEcho() async {
        guard echoEnabled, !echoBusy else { return }
        echoBusy = true
        defer { echoBusy = false }
        let panes = activeAccounts
        for src in panes where src.activeInGrid && !src.settings.off {
            let clicks = await src.drainEchoClicks()
            guard src.activeInGrid, !src.settings.off, !clicks.isEmpty else { continue }
            for click in clicks {
                for pane in panes where pane !== src && pane.activeInGrid && !pane.settings.off {
                    pane.replayEchoClick(click)
                }
            }
        }
    }

    func toggleAccountPower(_ side: Int) {
        guard accounts.indices.contains(side) else { return }
        accounts[side].setOff(!accounts[side].settings.off)
        Task { await lives.syncAccounts() }
    }

    func swapAccounts(_ a: Int, _ b: Int) {
        guard accounts.indices.contains(a), accounts.indices.contains(b), a != b else { return }
        if screenCount == 2, viewProfiles[2]?.isEmpty == false {
            guard let screen = activeAccountIndices.firstIndex(of: a), activeAccountIndices.contains(b) else { return }
            setVisibleAccount(screen: screen, profile: accounts[b].settings.profileSlot)
            return
        }
        accounts.swapAt(a, b)
        for (i, pane) in accounts.enumerated() {
            pane.updateSlotNumber(i + 1)
        }
        if focusedIndex == a { focusedIndex = b }
        else if focusedIndex == b { focusedIndex = a }
        defaults.set(focusedIndex, forKey: "focusedIndex")
        sidebar.accounts = accounts
        sidebar.focusedIndex = focusedIndex
        sidebar.persistAllSettings()
        updateVisibleAccounts()
    }

    private static func currentRamText() -> String {
        var ri = rusage_info_v4()
        let rc = withUnsafeMutablePointer(to: &ri) {
            $0.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) {
                proc_pid_rusage(getpid(), RUSAGE_INFO_V4, $0)
            }
        }
        guard rc == 0 else { return "" }
        let mb = Double(ri.ri_phys_footprint) / (1024.0 * 1024.0)
        return mb >= 1024 ? String(format: "%.1f GB RAM", mb / 1024.0) : String(format: "%.0f MB RAM", mb)
    }

    private func updateRamBadge() {
        let txt = Self.currentRamText()
        ramLabel.stringValue = txt
        sidebar.ramText = txt
    }

    private func rebuildGrid() {
        NSLayoutConstraint.deactivate(gridConstraints)
        gridConstraints.removeAll()

        let active = activeAccountIndices
        let panes = active.map { accounts[$0] }
        let count = panes.count
        let isFocus = layoutMode == "focus" && count > 1
        let fIdx = active.contains(focusedIndex) ? focusedIndex : active[0]
        let useGrid = !isFocus && count >= 3 && layoutMode != "cols"
        let gap: CGFloat = 8

        for (i, pane) in accounts.enumerated() {
            pane.activeInGrid = active.contains(i)
            pane.isHidden = !pane.activeInGrid || (isFocus && i != fIdx)
        }

        if isFocus {
            let pf = accounts[fIdx]
            gridConstraints.append(contentsOf: [
                pf.topAnchor.constraint(equalTo: gridContainer.topAnchor),
                pf.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor),
                pf.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                pf.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor)
            ])
        } else if count == 1 {
            let p0 = panes[0]
            gridConstraints.append(contentsOf: [
                p0.topAnchor.constraint(equalTo: gridContainer.topAnchor),
                p0.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor),
                p0.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                p0.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor)
            ])
        } else if count == 2 && stackedTwo {
            let p0 = panes[0], p1 = panes[1]
            gridConstraints.append(contentsOf: [
                p0.topAnchor.constraint(equalTo: gridContainer.topAnchor),
                p0.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                p0.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor),
                p1.topAnchor.constraint(equalTo: p0.bottomAnchor, constant: gap),
                p1.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor),
                p1.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor),
                p1.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor),
                p1.heightAnchor.constraint(equalTo: p0.heightAnchor)
            ])
        } else if !useGrid {
            for i in 0..<count {
                let p = panes[i]
                gridConstraints.append(p.topAnchor.constraint(equalTo: gridContainer.topAnchor))
                gridConstraints.append(p.bottomAnchor.constraint(equalTo: gridContainer.bottomAnchor))
                if i == 0 {
                    gridConstraints.append(p.leadingAnchor.constraint(equalTo: gridContainer.leadingAnchor))
                } else {
                    let prev = panes[i - 1]
                    gridConstraints.append(p.leadingAnchor.constraint(equalTo: prev.trailingAnchor, constant: gap))
                    gridConstraints.append(p.widthAnchor.constraint(equalTo: prev.widthAnchor))
                }
                if i == count - 1 {
                    gridConstraints.append(p.trailingAnchor.constraint(equalTo: gridContainer.trailingAnchor))
                }
            }
        } else {
            let p0 = panes[0], p1 = panes[1], p2 = panes[2]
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
                let p3 = panes[3]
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
        accountsButton.isHidden = count > 2
        sidebar.activeAccountIndices = active
        layoutButton.isHidden = count == 1 && !isFocus
        if isFocus {
            layoutButton.title = "⛶ Sair do Foco"
            layoutButton.toolTip = "Voltar para a visão multitela"
        } else if count == 2 {
            layoutButton.title = stackedTwo ? "⊟ Empilhadas" : "▥ Colunas"
            layoutButton.toolTip = stackedTwo ? "Alternar para colunas lado a lado" : "Alternar para 2 telas empilhadas"
        } else {
            layoutButton.title = (layoutMode == "cols") ? "▥ Colunas" : "⊞ 2×2"
            layoutButton.toolTip = (layoutMode == "cols") ? "Alternar para grade 2×2" : "Alternar para colunas lado a lado"
        }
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
        if show { sidebar.refresh() }
    }

    @objc func toggleSidebar() {
        let show = sidebar.isHidden
        showSidebar(show)
        defaults.set(show, forKey: "mostrarBarraLateral")
    }

    func start() {
        backgroundActivity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiatedAllowingIdleSystemSleep],
            reason: "Monitoramento, recompra e lives do PokéIdle em segundo plano"
        )
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self else { return event }
            if event.keyCode == 103 { // F11
                self.window.toggleFullScreen(nil)
                return nil
            }
            if event.modifierFlags.intersection(.deviceIndependentFlagsMask) == .command,
               let chars = event.charactersIgnoringModifiers {
                if chars == "=" || chars == "+" { self.setZoom(self.zoomLevel + 0.1); return nil }
                if chars == "-" { self.setZoom(self.zoomLevel - 0.1); return nil }
                if chars == "0" { self.setZoom(1.0); return nil }
            }
            return event
        }
        window.makeKeyAndOrderFront(nil)
        sidebar.refresh()
        Task {
            await extensions?.restore()
            for pane in activeAccounts { pane.startIfNeeded() }
        }
        lives.start()
        updater.start()
        let timer = Timer(timeInterval: 2, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.accounts.forEach { $0.poll() }
                self.pollTicks += 1
                if self.pollTicks % 5 == 0 { self.updateRamBadge() }
            }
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
        if let keyMonitor {
            NSEvent.removeMonitor(keyMonitor)
            self.keyMonitor = nil
        }
        if let backgroundActivity {
            ProcessInfo.processInfo.endActivity(backgroundActivity)
            self.backgroundActivity = nil
        }
        if let statusItem {
            NSStatusBar.system.removeStatusItem(statusItem)
            self.statusItem = nil
        }
        echoTimer?.invalidate()
        updater.stop()
        lives.stop()
        monitor.cancel()
        timer?.invalidate()
    }
}
