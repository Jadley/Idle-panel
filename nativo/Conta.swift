import AppKit
import WebKit

enum GameStatus: String {
    case loading, login, connected, offline, disconnected, attention, loadError, external

    var label: String {
        switch self {
        case .loading: "Carregando…"
        case .login: "Entre no jogo"
        case .connected: "Conectada"
        case .offline: "Sem internet"
        case .disconnected: "Conexão interrompida"
        case .attention: "Confira o aviso do jogo"
        case .loadError: "Falha ao carregar"
        case .external: "Página de acesso"
        }
    }

    var color: NSColor {
        switch self {
        case .connected: Identity.color(0x286242, 0xA5DDB5)
        case .offline, .disconnected, .loadError: Identity.color(0x913147, 0xFFA8B9)
        case .attention, .login: Identity.color(0x77521D, 0xEBC887)
        default: Identity.muted
        }
    }
}

@MainActor
final class AccountPane: NSView, WKNavigationDelegate {
    let webView: WKWebView
    private let title = NSTextField(labelWithString: "")
    var settings: SessionSettings {
        didSet {
            title.stringValue = settings.name
            if !settings.reload { retryAt = nil }
            render()
        }
    }
    private(set) var status = GameStatus.loading
    private let statusLabel = NSTextField(labelWithString: "")
    private let indicator = NSImageView()
    private let connection = ConnectionBadge()
    private let url: URL
    private let script: String
    private let retryDelays: [TimeInterval]
    private let notify: (GameStatus) -> Void
    private var online = true
    private var documentFailed = false
    private var wasPlaying = false
    private var reported = false
    private var attempts = 0
    private var retryAt: Date?
    private var generation = 0
    private var reading: Int?

    init(number: Int, settings: SessionSettings, configuration: WKWebViewConfiguration, url: URL, script: String,
         retryDelays: [TimeInterval] = [30, 60, 120, 180], notify: @escaping (GameStatus) -> Void) {
        self.settings = settings
        self.url = url
        self.script = script
        self.retryDelays = retryDelays
        self.notify = notify
        webView = WKWebView(frame: .zero, configuration: configuration)
        super.init(frame: .zero)

        wantsLayer = true
        layer?.cornerRadius = 9
        layer?.masksToBounds = true
        title.stringValue = settings.name
        title.lineBreakMode = .byTruncatingTail
        title.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        title.font = .systemFont(ofSize: 14, weight: .semibold)
        title.textColor = Identity.ink
        let icon = NSImageView(image: Identity.badge(number))
        indicator.image = NSImage(systemSymbolName: "circle.fill", accessibilityDescription: nil)
        indicator.symbolConfiguration = .init(pointSize: 7, weight: .regular)
        connection.spacing = 5
        connection.edgeInsets = .init(top: 0, left: 8, bottom: 0, right: 8)
        connection.addArrangedSubview(indicator)
        connection.addArrangedSubview(statusLabel)
        connection.heightAnchor.constraint(equalToConstant: 23).isActive = true
        statusLabel.lineBreakMode = .byTruncatingTail
        statusLabel.font = .systemFont(ofSize: 11, weight: .medium)
        statusLabel.textColor = Identity.muted
        let reloadButton = NSButton(image: NSImage(systemSymbolName: "arrow.clockwise",
                                                   accessibilityDescription: "Recarregar a conta \(number)")!,
                                    target: self, action: #selector(manualReload))
        reloadButton.bezelStyle = .accessoryBarAction
        reloadButton.toolTip = "Recarregar a conta \(number)"
        let header = NSStackView(views: [icon, title, NSView(), connection, reloadButton])
        let background = HeaderSurface()
        background.translatesAutoresizingMaskIntoConstraints = false
        addSubview(background)
        header.spacing = 8
        header.edgeInsets = .init(top: 0, left: 12, bottom: 0, right: 10)
        let line = NSBox()
        line.boxType = .separator
        for view in [header, line, webView] as [NSView] {
            view.translatesAutoresizingMaskIntoConstraints = false
            addSubview(view)
            view.leadingAnchor.constraint(equalTo: leadingAnchor).isActive = true
            view.trailingAnchor.constraint(equalTo: trailingAnchor).isActive = true
        }
        NSLayoutConstraint.activate([
            background.topAnchor.constraint(equalTo: topAnchor),
            background.leadingAnchor.constraint(equalTo: leadingAnchor),
            background.trailingAnchor.constraint(equalTo: trailingAnchor),
            background.bottomAnchor.constraint(equalTo: header.bottomAnchor),
            header.topAnchor.constraint(equalTo: topAnchor),
            header.heightAnchor.constraint(equalToConstant: 48),
            line.topAnchor.constraint(equalTo: header.bottomAnchor),
            line.heightAnchor.constraint(equalToConstant: 1),
            webView.topAnchor.constraint(equalTo: line.bottomAnchor),
            webView.bottomAnchor.constraint(equalTo: bottomAnchor),
        ])
        webView.navigationDelegate = self
        render()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    private func clearOutage() {
        reported = false
        retryAt = nil
        attempts = 0
    }

    @objc func manualReload() {
        clearOutage()
        load()
    }

    func load() {
        beginNavigation()
        webView.load(URLRequest(url: url))
    }

    private func beginNavigation() {
        generation += 1
        reading = nil
        documentFailed = false
        retryAt = nil
        status = .loading
        render()
    }

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        beginNavigation()
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) { poll() }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        navigationFailed(error)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!,
                 withError error: Error) {
        navigationFailed(error)
    }

    private func navigationFailed(_ error: Error) {
        let failure = error as NSError
        guard !(failure.domain == NSURLErrorDomain && failure.code == NSURLErrorCancelled) else { return }
        if let failedURL = failure.userInfo[NSURLErrorFailingURLErrorKey] as? URL,
           failedURL.host != url.host {
            apply(.attention)
            return
        }
        markFailed()
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) { markFailed() }

    func webView(_ webView: WKWebView, decidePolicyFor response: WKNavigationResponse,
                 decisionHandler: @escaping (WKNavigationResponsePolicy) -> Void) {
        if response.isForMainFrame, let http = response.response as? HTTPURLResponse,
           http.url?.host == url.host, http.url?.path == url.path,
           http.value(forHTTPHeaderField: "cf-mitigated")?.lowercased() != "challenge",
           [500, 502, 503, 504].contains(http.statusCode) {
            markFailed()
        }
        decisionHandler(.allow)
    }

    private func markFailed() {
        generation += 1
        reading = nil
        documentFailed = true
        apply(online ? .loadError : .offline)
    }

    func setOnline(_ newValue: Bool) {
        guard online != newValue else { return }
        online = newValue
        poll()
    }

    func poll() {
        if documentFailed {
            apply(online ? .loadError : .offline)
            return
        }
        guard !webView.isLoading, let currentURL = webView.url else { return }
        guard currentURL.host == url.host, currentURL.scheme == url.scheme,
              currentURL.port == url.port, [url.path, url.path + "/"].contains(currentURL.path) else {
            apply(.external)
            return
        }
        guard reading == nil else { return }
        let version = generation
        reading = version
        let port = url.port.map { ":\($0)" } ?? ""
        let origin = "\(url.scheme!)://\(url.host!)\(port)"
        webView.callAsyncJavaScript(script, arguments: ["origin": origin, "gamePath": url.path],
                                    in: nil, in: .defaultClient) { [weak self] result in
            guard let self, self.generation == version else { return }
            self.reading = nil
            guard case let .success(value) = result, let word = value as? String,
                  let observed = GameStatus(rawValue: word) else { return }
            self.apply(!self.online && [.connected, .disconnected].contains(observed) ? .offline : observed)
        }
    }

    private func apply(_ next: GameStatus) {
        status = next
        switch next {
        case .connected:
            wasPlaying = true
            clearOutage()
        case .attention, .login:
            if wasPlaying && settings.alerts { notify(next) }
            wasPlaying = false
            clearOutage()
        case .external, .loading:
            retryAt = nil
        case .offline, .loadError, .disconnected:
            if !reported {
                reported = true
                if settings.alerts { notify(next) }
            }
            if next == .offline || !settings.reload {
                retryAt = nil
            } else {
                let now = Date()
                let delay = retryDelays[min(attempts, retryDelays.count - 1)]
                let deadline = retryAt ?? now.addingTimeInterval(delay)
                retryAt = deadline
                if now >= deadline {
                    attempts += 1
                    load()
                    return
                }
            }
        }
        render()
    }

    private func render() {
        connection.tone = status.color
        statusLabel.textColor = connection.tone
        indicator.contentTintColor = connection.tone
        let seconds = retryAt.map { max(0, Int(ceil($0.timeIntervalSinceNow))) }
        statusLabel.stringValue = status.label + (seconds.map { " · recarga em \($0)s" } ?? "")
        connection.toolTip = statusLabel.stringValue
    }
}
