import AppKit
import CryptoKit
import UniformTypeIdentifiers
import WebKit

struct InstalledExtension: Codable {
    let id: UUID
    let name: String
    let archive: Bool
    var enabled: Bool
}

@MainActor
protocol PanelExtensions: AnyObject {
    var items: [InstalledExtension] { get }
    var failures: [UUID: String] { get }
    var busy: Bool { get }
    var changed: (() -> Void)? { get set }
    func configuration(for index: Int) -> WKWebViewConfiguration
    func attach(_ accounts: [AccountPane])
    func restore() async
    func choose(in window: NSWindow)
    func setEnabled(_ flag: Bool, id: UUID) async throws
    func remove(id: UUID) throws
    func canOpen(_ id: UUID, side: Int) -> Bool
    func open(_ id: UUID, side: Int)
}

@available(macOS 15.4, *)
@MainActor
private final class ExtensionSide: NSObject, WKWebExtensionControllerDelegate, WKWebExtensionTab, WKWebExtensionWindow {
    let controller: WKWebExtensionController
    weak var pane: AccountPane?
    init(store: WKWebsiteDataStore) {
        let configuration = store.identifier.map { WKWebExtensionController.Configuration(identifier: $0) } ?? .nonPersistent()
        configuration.defaultWebsiteDataStore = store
        controller = WKWebExtensionController(configuration: configuration)
        super.init()
        controller.delegate = self
    }
    func webExtensionController(_ controller: WKWebExtensionController, openWindowsFor context: WKWebExtensionContext) -> [any WKWebExtensionWindow] { [self] }
    func webExtensionController(_ controller: WKWebExtensionController, focusedWindowFor context: WKWebExtensionContext) -> (any WKWebExtensionWindow)? { self }
    func tabs(for context: WKWebExtensionContext) -> [any WKWebExtensionTab] { [self] }
    func activeTab(for context: WKWebExtensionContext) -> (any WKWebExtensionTab)? { self }
    func window(for context: WKWebExtensionContext) -> (any WKWebExtensionWindow)? { self }
    func webView(for context: WKWebExtensionContext) -> WKWebView? { pane?.webView }
    func webExtensionController(_ controller: WKWebExtensionController, presentActionPopup action: WKWebExtension.Action,
                                for context: WKWebExtensionContext, completionHandler: @escaping (Error?) -> Void) {
        guard let anchor = pane, let popup = action.popupPopover else {
            completionHandler(ExtensionFailure("A extensão não disponibilizou o popup."))
            return
        }
        popup.behavior = .transient
        popup.show(relativeTo: NSRect(x: anchor.bounds.midX, y: anchor.bounds.maxY - 30, width: 1, height: 1),
                   of: anchor, preferredEdge: .minY)
        completionHandler(nil)
    }
}

struct ExtensionFailure: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

@available(macOS 15.4, *)
@MainActor
final class ExtensionLibrary: PanelExtensions {
    private let sides: [ExtensionSide]
    private let root: URL
    private var contexts: [UUID: [WKWebExtensionContext]] = [:]
    private(set) var items: [InstalledExtension] = []
    private(set) var failures: [UUID: String] = [:]
    private(set) var busy = false { didSet { changed?() } }
    var changed: (() -> Void)?

    init(stores: [WKWebsiteDataStore], root: URL) {
        self.root = root
        sides = stores.map(ExtensionSide.init)
    }

    func configuration(for index: Int) -> WKWebViewConfiguration {
        let config = WKWebViewConfiguration()
        config.webExtensionController = sides[index].controller
        return config
    }

    func attach(_ accounts: [AccountPane]) {
        for (side, pane) in zip(sides, accounts) { side.pane = pane }
    }

    private var catalog: URL { root.appendingPathComponent("catalogo.json") }
    private func resource(_ item: InstalledExtension) -> URL {
        root.appendingPathComponent(item.id.uuidString + (item.archive ? ".zip" : ""))
    }
    private func save(_ updated: [InstalledExtension]) throws {
        try JSONEncoder().encode(updated).write(to: catalog, options: .atomic)
        items = updated
    }

    private static let bundledPackages: [(file: String, sha256: String, enableByDefault: Bool)] = [
        ("Hunt-for-PokeIdle-1.0.20.zip", "8425c5d25d0f2a31acb958be1719b8db53514fc9c69fb2a5ec81bd9a3ccf2150", false),
        ("Auto-Hunt-for-PokeIdle-1.1.1.zip", CompatibilidadeAutoHunt.sha256Zip, true)
    ]

    private static func isHuntFamily(_ name: String) -> Bool {
        let low = name.lowercased()
        return low == "/hunt for pokeidle" || low == "auto hunt for pokeidle"
    }

    func restore() async {
        busy = true
        defer { busy = false }
        let fm = FileManager.default
        if fm.fileExists(atPath: catalog.path) {
            do {
                items = try JSONDecoder().decode([InstalledExtension].self, from: Data(contentsOf: catalog))
            } catch {
                let alert = NSAlert(error: error)
                alert.messageText = "Não foi possível ler o catálogo de extensões."
                alert.runModal()
                return
            }
        }
        await installBundledIfNeeded()
        for item in items where item.enabled {
            do { try await activate(item) }
            catch { failures[item.id] = error.localizedDescription }
        }
    }

    private func installBundledIfNeeded() async {
        guard let bundledDir = Bundle.main.resourceURL?.appendingPathComponent("Extensoes", isDirectory: true),
              FileManager.default.fileExists(atPath: bundledDir.path) else { return }
        let fm = FileManager.default
        try? fm.createDirectory(at: root, withIntermediateDirectories: true)
        var updated = items
        var changedAny = false
        for pkg in Self.bundledPackages {
            let key = "bundled.\(pkg.file)"
            if UserDefaults.standard.bool(forKey: key) { continue }
            let src = bundledDir.appendingPathComponent(pkg.file)
            guard let data = try? Data(contentsOf: src) else { continue }
            let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
            guard digest == pkg.sha256 else { continue }
            let id = UUID()
            let dest = root.appendingPathComponent(id.uuidString + ".zip")
            do {
                try data.write(to: dest, options: .atomic)
                let ext = try await carregarPacote(dest)
                guard let name = ext.displayName, !updated.contains(where: { $0.name == name }) else {
                    try? fm.removeItem(at: dest)
                    UserDefaults.standard.set(true, forKey: key)
                    continue
                }
                if pkg.enableByDefault && Self.isHuntFamily(name) {
                    for i in updated.indices where Self.isHuntFamily(updated[i].name) {
                        updated[i].enabled = false
                    }
                }
                updated.append(InstalledExtension(id: id, name: name, archive: true, enabled: pkg.enableByDefault))
                UserDefaults.standard.set(true, forKey: key)
                changedAny = true
            } catch {
                try? fm.removeItem(at: dest)
            }
        }
        if changedAny {
            try? save(updated)
        }
    }

    private func carregarPacote(_ url: URL) async throws -> WKWebExtension {
        try CompatibilidadeAutoHunt.preparar(url)
        return try await WKWebExtension(resourceBaseURL: url)
    }

    private func activate(_ item: InstalledExtension, package: WKWebExtension? = nil) async throws {
        let ext: WKWebExtension
        if let package { ext = package } else { ext = try await carregarPacote(resource(item)) }
        var loaded: [WKWebExtensionContext] = []
        do {
            for side in sides {
                let context = WKWebExtensionContext(for: ext)
                context.uniqueIdentifier = item.id.uuidString
                context.baseURL = URL(string: "webkit-extension://" + item.id.uuidString.lowercased() + "/")!
                for permission in ext.requestedPermissions { context.setPermissionStatus(.grantedExplicitly, for: permission) }
                for host in ext.allRequestedMatchPatterns.union(ext.requestedPermissionMatchPatterns) {
                    context.setPermissionStatus(.grantedExplicitly, for: host)
                }
                try side.controller.load(context)
                loaded.append(context)
            }
        } catch {
            for (side, context) in zip(sides, loaded) { try? side.controller.unload(context) }
            throw error
        }
        contexts[item.id] = loaded
        failures[item.id] = nil
    }

    private func deactivate(_ id: UUID) throws {
        guard let pair = contexts[id] else { return }
        var unloaded = 0
        do {
            for (side, context) in zip(sides, pair) {
                try side.controller.unload(context)
                unloaded += 1
            }
        } catch {
            for index in 0..<unloaded { try? sides[index].controller.load(pair[index]) }
            throw error
        }
        contexts[id] = nil
    }

    func setEnabled(_ flag: Bool, id: UUID) async throws {
        guard !busy, let index = items.firstIndex(where: { $0.id == id }) else { return }
        busy = true
        defer { busy = false }
        var updated = items
        updated[index].enabled = flag
        if flag {
            if Self.isHuntFamily(updated[index].name) {
                for i in updated.indices where i != index && Self.isHuntFamily(updated[i].name) && updated[i].enabled {
                    try? deactivate(updated[i].id)
                    updated[i].enabled = false
                    failures[updated[i].id] = nil
                }
            }
            if contexts[id] == nil {
                do {
                    try await activate(updated[index])
                    do { try save(updated) } catch { try deactivate(id); throw error }
                } catch { failures[id] = error.localizedDescription; throw error }
            } else {
                try save(updated)
            }
        } else {
            try save(updated)
            do { try deactivate(id) } catch { updated[index].enabled = true; try save(updated); throw error }
            failures[id] = nil
        }
    }

    func remove(id: UUID) throws {
        guard !busy, let item = items.first(where: { $0.id == id }) else { return }
        let before = items
        try save(items.filter { $0.id != id })
        do { try deactivate(id) } catch { try save(before); throw error }
        failures[id] = nil
        defer { changed?() }
        let url = resource(item)
        if FileManager.default.fileExists(atPath: url.path) { try FileManager.default.removeItem(at: url) }
    }

    func choose(in window: NSWindow) {
        guard !busy else { return }
        let picker = NSOpenPanel()
        picker.canChooseDirectories = true
        picker.canChooseFiles = true
        picker.allowedContentTypes = [.folder, .zip]
        picker.prompt = "Importar"
        picker.message = "Escolha a pasta que contém manifest.json ou um ZIP com o manifesto na raiz."
        picker.beginSheetModal(for: window) { result in
            guard result == .OK, let url = picker.url else { return }
            Task { @MainActor in
                do {
                    try await self.install(url) { ext in
                        let hosts = ext.allRequestedMatchPatterns.union(ext.requestedPermissionMatchPatterns).map(\.string).sorted()
                        let perms = ext.requestedPermissions.map(\.rawValue).sorted()
                        let alert = NSAlert()
                        alert.messageText = "Ativar \(ext.displayName ?? "extensão") em todas as contas?"
                        var lines = ["O Painel usará uma cópia local da extensão."]
                        if !hosts.isEmpty { lines.append("Acesso às páginas: " + hosts.joined(separator: ", ")) }
                        if !perms.isEmpty { lines.append("Permissões: " + perms.joined(separator: ", ")) }
                        if let issue = ext.errors.first { lines.append("Aviso do WebKit: " + issue.localizedDescription) }
                        alert.informativeText = lines.joined(separator: "\n\n")
                        alert.addButton(withTitle: "Ativar em todas")
                        alert.addButton(withTitle: "Cancelar")
                        return alert.runModal() == .alertFirstButtonReturn
                    }
                } catch { window.presentError(error) }
            }
        }
    }

    func install(_ url: URL, approve: (WKWebExtension) -> Bool) async throws {
        guard !busy else { throw ExtensionFailure("Outra alteração está em andamento.") }
        busy = true
        defer { busy = false }
        let fm = FileManager.default
        let dir = try url.resourceValues(forKeys: [.isDirectoryKey]).isDirectory == true
        if dir {
            guard fm.fileExists(atPath: url.appendingPathComponent("manifest.json").path),
                  !root.resolvingSymlinksInPath().path.hasPrefix(url.resolvingSymlinksInPath().path + "/"),
                  root.resolvingSymlinksInPath() != url.resolvingSymlinksInPath() else {
                throw ExtensionFailure("Selecione a pasta da extensão que contém manifest.json.")
            }
        }
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let id = UUID()
        let dest = root.appendingPathComponent(id.uuidString + (dir ? "" : ".zip"))
        do {
            try fm.copyItem(at: url, to: dest)
            let ext = try await carregarPacote(dest)
            guard ext.supportsManifestVersion(ext.manifestVersion), let name = ext.displayName else {
                throw ExtensionFailure("O WebKit não reconheceu o manifesto dessa extensão.")
            }
            guard approve(ext) else { try fm.removeItem(at: dest); return }
            let item = InstalledExtension(id: id, name: name, archive: !dir, enabled: true)
            try await activate(item, package: ext)
            do { try save(items + [item]) } catch { try deactivate(id); throw error }
        } catch {
            try? fm.removeItem(at: dest)
            throw error
        }
    }

    func canOpen(_ id: UUID, side: Int) -> Bool {
        guard let context = contexts[id]?[side] else { return false }
        return context.action(for: sides[side]) != nil
    }
    func open(_ id: UUID, side: Int) {
        guard let context = contexts[id]?[side] else { return }
        context.userGesturePerformed(in: sides[side])
        context.performAction(for: sides[side])
    }
}
