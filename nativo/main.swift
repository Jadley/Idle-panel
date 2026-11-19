import AppKit
import UserNotifications
import WebKit

final class Banners: NSObject, UNUserNotificationCenterDelegate {
    func userNotificationCenter(_ center: UNUserNotificationCenter,
                                willPresent notification: UNNotification,
                                withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void) {
        completionHandler([.banner, .list])
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var panel: GamePanel?
    private let banners = Banners()
    private let profiles = [
        "5B356919-B46B-4B5F-8CD5-082656B1C522",
        "E41B491F-1770-43CE-A28C-CA1C92CE192B",
        "7C8A9D12-4F55-4E91-9A2B-1F3E5D7C9B01",
        "A1D3F5B7-8C9E-4B12-8D34-5E6F7A8B9C02"
    ]

    func applicationDidFinishLaunching(_ notification: Notification) {
        let menu = NSMenu()
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "Sair do IdlePanel", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menu.addItem(withTitle: "IdlePanel", action: nil, keyEquivalent: "").submenu = appMenu
        let edit = NSMenu(title: "Editar")
        edit.addItem(withTitle: "Recortar", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "Copiar", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "Colar", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "Selecionar tudo", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        menu.addItem(withTitle: "Editar", action: nil, keyEquivalent: "").submenu = edit
        let windowMenu = NSMenu(title: "Janela")
        windowMenu.addItem(withTitle: "Minimizar", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windowMenu.addItem(withTitle: "Fechar", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        menu.addItem(withTitle: "Janela", action: nil, keyEquivalent: "").submenu = windowMenu
        NSApp.mainMenu = menu
        guard let resource = Bundle.main.url(forResource: "EstadoDoJogo", withExtension: "js"),
              let script = try? String(contentsOf: resource, encoding: .utf8) else {
            let alert = NSAlert()
            alert.messageText = "O pacote do IdlePanel está incompleto."
            alert.informativeText = "Extraia o aplicativo novamente do ZIP."
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        let center = UNUserNotificationCenter.current()
        center.delegate = banners
        let panel = GamePanel(url: URL(string: "https://pokeidle.io/app")!, script: script,
                              stores: profiles.map { WKWebsiteDataStore(forIdentifier: UUID(uuidString: $0)!) }) { [weak self] number, state in
            NSSound.beep()
            let message = UNMutableNotificationContent()
            let name = self?.panel?.accounts[number - 1].settings.name ?? "Conta \(number)"
            message.title = "IdlePanel · " + name
            switch state {
            case .offline: message.body = "O Mac está sem conexão. O painel aguarda a rede voltar."
            case .login: message.body = "A sessão terminou. Entre novamente nesta conta."
            case .attention: message.body = "O jogo está aguardando uma ação sua."
            default: message.body = "A conexão caiu. Confira o estado desta sessão no painel."
            }
            center.add(UNNotificationRequest(identifier: "conta-\(number)", content: message, trigger: nil))
        }
        self.panel = panel
        panel.start()
        NSApp.activate(ignoringOtherApps: true)
        center.requestAuthorization(options: [.alert]) { _, _ in }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { panel?.restoreFromTray() }
        return true
    }
    func applicationWillTerminate(_ notification: Notification) { panel?.stop() }
}

MainActor.assumeIsolated {
    let app = NSApplication.shared
    app.setActivationPolicy(.regular)
    let delegate = AppDelegate()
    app.delegate = delegate
    withExtendedLifetime(delegate) { app.run() }
}
