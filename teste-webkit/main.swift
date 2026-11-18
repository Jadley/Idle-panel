import AppKit
import WebKit

@MainActor
final class LoginTest: NSObject, NSApplicationDelegate, WKNavigationDelegate {
    private let gameURL = URL(string: "https://pokeidle.io/app")!
    private let windowTitle = "PokéIdle · Teste de login WebKit"
    private var window: NSWindow!
    private var webView: WKWebView!

    func applicationDidFinishLaunching(_ notification: Notification) {
        let menu = NSMenu()
        let applicationItem = menu.addItem(withTitle: "Teste de login", action: nil, keyEquivalent: "")
        let applicationMenu = NSMenu()
        applicationMenu.addItem(withTitle: "Sair", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        applicationItem.submenu = applicationMenu

        let editItem = menu.addItem(withTitle: "Editar", action: nil, keyEquivalent: "")
        let editMenu = NSMenu(title: "Editar")
        editMenu.addItem(withTitle: "Recortar", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        editMenu.addItem(withTitle: "Copiar", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        editMenu.addItem(withTitle: "Colar", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        editMenu.addItem(withTitle: "Selecionar tudo", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editItem.submenu = editMenu
        NSApp.mainMenu = menu

        webView = WKWebView(frame: .zero, configuration: WKWebViewConfiguration())
        webView.navigationDelegate = self
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 960, height: 700),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable],
                          backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.title = windowTitle
        window.contentView = webView
        window.center()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        webView.load(URLRequest(url: gameURL))
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        if webView.url?.host == gameURL.host && webView.url?.path == gameURL.path {
            print("A página principal do PokéIdle terminou de carregar no WebKit.")
            fflush(stdout)
        }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!,
                 withError error: Error) {
        showLoadError(error)
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        showLoadError(error)
    }

    private func showLoadError(_ error: Error) {
        let failure = error as NSError
        guard !(failure.domain == NSURLErrorDomain && failure.code == NSURLErrorCancelled),
              window.attachedSheet == nil else { return }
        let alert = NSAlert()
        alert.messageText = "Não foi possível carregar o jogo."
        alert.informativeText = failure.localizedDescription
        alert.addButton(withTitle: "Tentar novamente")
        alert.addButton(withTitle: "Fechar")
        alert.beginSheetModal(for: window) { response in
            if response == .alertFirstButtonReturn {
                self.webView.load(URLRequest(url: self.gameURL))
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}

MainActor.assumeIsolated {
    let app = NSApplication.shared
    app.setActivationPolicy(.regular)
    let delegate = LoginTest()
    app.delegate = delegate
    withExtendedLifetime(delegate) { app.run() }
}
