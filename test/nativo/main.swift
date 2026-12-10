import AppKit
import WebKit

struct TestFailure: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

@MainActor
final class TestApp: NSObject, NSApplicationDelegate {
    var panel: GamePanel?
    var alerts: [(Int, GameStatus)] = []

    func applicationDidFinishLaunching(_ notification: Notification) {
        Task {
            do {
                try await run()
                panel?.stop()
                NSApp.terminate(nil)
            } catch {
                fputs("Teste falhou: \(error.localizedDescription)\n", stderr)
                exit(1)
            }
        }
    }

    func awaitState(_ pane: AccountPane, _ target: GameStatus, line: UInt = #line) async throws {
        let deadline = Date().addingTimeInterval(15)
        while Date() < deadline {
            pane.poll()
            if pane.status == target { return }
            try await Task.sleep(nanoseconds: 120_000_000)
        }
        throw TestFailure("Linha \(line), \(pane.settings.name): esperado \(target), observado \(pane.status)")
    }

    func js(_ pane: AccountPane, _ script: String) async throws -> String {
        let value = try await pane.webView.evaluateJavaScript(script)
        return value as? String ?? String(describing: value)
    }

    func expect(_ condition: Bool, _ detail: String) throws {
        if !condition { throw TestFailure(detail) }
    }

    func extMarker(_ pane: AccountPane) async throws -> String {
        for _ in 0..<80 {
            let marker = try await js(pane, "document.documentElement.dataset.extensao || ''")
            if !marker.isEmpty { return marker }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        throw TestFailure("O script da extensão não rodou nesta conta")
    }

    func sidebarShows(_ panel: GamePanel, _ condition: String) async throws {
        for _ in 0..<80 {
            if (try? await panel.sidebar.evaluateJavaScript(condition)) as? Bool == true { return }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        throw TestFailure("Barra lateral: \(condition)")
    }

    func verifyLives() async throws {
        let current = ["um", "dois"]
        let live: Set<String> = ["um", "dois"]
        let unchanged = LivesManager.selectLiveSlots(candidates: ["dois", "um"], liveSet: live,
            choices: ["auto", "auto"], retained: current)
        try expect(unchanged.map(\.channel) == current, "A ordem do catálogo trocou as lives em reprodução")
        var continuity = LiveContinuity()
        func pick(status: Bool?, playing: Bool = false, now: TimeInterval) -> String {
            let keep = continuity.retainedChannel("um", choice: "um", status: status, playing: playing,
                manualTargetAvailable: false, now: now)
            return LivesManager.selectLiveSlots(candidates: current, liveSet: status == true ? live : ["dois"],
                choices: ["um", "off"], retained: [keep])[0].channel
        }
        try expect(pick(status: true, now: 0) == "um" &&
                   pick(status: false, now: 20) == "um" &&
                   pick(status: true, now: 40) == "um", "Um sinal isolado trocou a live fixada")
        try expect(pick(status: false, now: 60) == "um" &&
                   pick(status: false, playing: true, now: 125) == "um",
                   "O catálogo interrompeu um vídeo que avançava")
        try expect(pick(status: false, now: 150) == "um" &&
                   pick(status: nil, now: 215) == "um" &&
                   pick(status: false, now: 250) == "um" &&
                   pick(status: false, now: 310) == "dois", "A vaga não distinguiu falha de consulta de fim confirmado")
        let covered = LivesManager.selectLiveSlots(candidates: current, liveSet: live,
            choices: ["um", "off"], retained: ["dois"])
        try expect(covered.map(\.channel) == ["dois", ""], "O retorno do fixado interrompeu o reserva")
        try expect(continuity.retainedChannel("um", choice: "dois", status: true, playing: true,
            manualTargetAvailable: true, now: 330).isEmpty, "A troca manual não liberou a vaga")
        let fixed = LivesManager.selectLiveSlots(candidates: current, liveSet: live,
            choices: ["dois", "off"], retained: ["", "um"])
        try expect(fixed.map(\.channel) == ["dois", ""], "O canal fixado ou a vaga desligada foi ignorado")
        let ended = LivesManager.selectLiveSlots(candidates: current, liveSet: ["dois"],
            choices: ["auto", "auto"], retained: ["", "dois"])
        try expect(ended.map(\.channel) == ["", "dois"], "Encerrar uma live interrompeu outra vaga")
        let restored = LivesManager.selectLiveSlots(candidates: ["um", "dois", "tres"], liveSet: ["um", "dois", "tres"],
            choices: ["auto", "auto"], retained: [], preferred: .init(index: 1, channel: "tres"))
        try expect(restored.map(\.channel) == ["um", "tres"], "A vaga livre ignorou a última live aberta")
        try expect(LivesManager.decodeLiveStatus(site: "twitch", data: Data(#"{"data":{"user":{"stream":null}}}"#.utf8)) == false &&
                   LivesManager.decodeLiveStatus(site: "twitch", data: Data(#"{"errors":[{"message":"unavailable"}]}"#.utf8)) == nil,
                   "Uma resposta inválida da Twitch foi confundida com canal offline")

        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.userContentController.addUserScript(WKUserScript(source: LivesManager.visibleAndMuteJs,
            injectionTime: .atDocumentStart, forMainFrameOnly: false))
        let player = WKWebView(frame: .zero, configuration: config)
        player.loadHTMLString("""
            <video></video><video id="live"></video>
            <script>
              const video = document.getElementById('live');
              video.muted = false;
              video.volume = 1;
              Object.defineProperties(video, {
                paused: {value: false}, readyState: {value: 4}, currentTime: {value: 42}
              });
            </script>
            """, baseURL: nil)
        let deadline = Date().addingTimeInterval(5)
        while player.isLoading && Date() < deadline { try await Task.sleep(nanoseconds: 50_000_000) }
        let muted = try await player.evaluateJavaScript("video.muted && video.volume === 0") as? Bool
        try expect(muted == true, "O player restaurou o áudio ao mudar o volume")
        let probe = try await player.callAsyncJavaScript(LivesManager.playbackProbeJs,
            arguments: ["claim": false], in: nil, contentWorld: .page) as? [String: Any]
        try expect(probe?["t"] as? Double == 42 && probe?["ready"] as? Bool == true,
                   "O monitor confundiu o vídeo auxiliar com a transmissão")
    }

    func verifyLiveTabs(_ game: GamePanel, seed: Bool) throws {
        guard let lives = game.sidebar.lives else { throw TestFailure("Central de Lives ausente") }
        if seed {
            lives.showLivesWindow(side: 0, mode: "twitch-slot-2")
            lives.showLivesWindow(side: 0, mode: "kick-slot-2")
            lives.showLivesWindow(side: 1, mode: "twitch-slot-1")
        }
        func controls(side: Int) throws -> (NSWindow, NSSegmentedControl, NSSegmentedControl) {
            lives.showLivesWindow(side: side, mode: "players")
            let title = "Central de Lives · \(game.accounts[side].settings.name)"
            guard let win = NSApp.windows.first(where: { $0.title == title }),
                  let controls = win.contentView?.subviews.compactMap({ $0 as? NSSegmentedControl }),
                  controls.count == 2 else { throw TestFailure("Abas da Central de Lives ausentes") }
            return (win, controls[0], controls[1])
        }
        let (first, providers, firstPlayers) = try controls(side: 0)
        defer { first.orderOut(nil) }
        try expect(providers.segmentCount == 2 && providers.label(forSegment: 0) == "Twitch" &&
                   providers.label(forSegment: 1) == "Kick", "A Central não agrupou as lives por provedor")
        try expect(providers.selectedSegment == 1 && firstPlayers.selectedSegment == 1, "O perfil perdeu a última live")
        providers.selectedSegment = 0
        if let action = providers.action { NSApp.sendAction(action, to: providers.target, from: providers) }
        try expect(firstPlayers.selectedSegment == 1, "A Twitch perdeu a vaga selecionada")
        providers.selectedSegment = 1
        if let action = providers.action { NSApp.sendAction(action, to: providers.target, from: providers) }
        let (second, secondProviders, secondPlayers) = try controls(side: 1)
        defer { second.orderOut(nil) }
        try expect(secondProviders.selectedSegment == 0 && secondPlayers.selectedSegment == 0, "A seleção atravessou perfis")
    }

    func run() async throws {
        let args = CommandLine.arguments
        let ids = args[3..<7].map { UUID(uuidString: $0)! }
        let suite = "com.jadlabs.teste." + args[3]
        let defaults = UserDefaults(suiteName: suite)!
        if args[1] == "limpar" {
            defaults.removePersistentDomain(forName: suite)
            let config = WKWebViewConfiguration()
            config.websiteDataStore = .nonPersistent()
            let bootstrap = WKWebView(frame: .zero, configuration: config)
            bootstrap.loadHTMLString("<title>Teste</title>", baseURL: nil)
            while bootstrap.isLoading { try await Task.sleep(nanoseconds: 50_000_000) }
            _ = try await bootstrap.evaluateJavaScript("document.title")
            for id in ids { try await WKWebsiteDataStore.remove(forIdentifier: id) }
            withExtendedLifetime(bootstrap) {}
            return
        }
        defaults.set(true, forKey: "mostrarBarraLateral")
        let temp = URL(fileURLWithPath: args[7], isDirectory: true)
        let scriptURL = Bundle.main.url(forResource: "EstadoDoJogo", withExtension: "js")!
        if args[1] == "gravar" {
            try await verifyLives()
            let installer = "IdlePanel-macOS-Apple-Silicon.dmg"
            let checksum = String(repeating: "a", count: 64)
            try expect(AutoUpdater.expectedSha256(in: checksum + "  " + installer, for: installer) == checksum,
                       "Formato SHA256SUMS.txt da release")
            try expect(AutoUpdater.expectedSha256(in: checksum + "  outro-" + installer, for: installer) == nil,
                       "Checksum de um arquivo diferente foi aceito")
            let oldSettings = Data(#"{"name":"Conta anterior","alerts":false,"reload":true}"#.utf8)
            defaults.set(oldSettings, forKey: "sessao.0")
        }
        let game = GamePanel(url: URL(string: args[2])!, script: try String(contentsOf: scriptURL, encoding: .utf8),
                             stores: ids.map { WKWebsiteDataStore(forIdentifier: $0) },
                             retryDelays: [2, 4], extensionDirectory: temp.appendingPathComponent("Extensoes"), defaults: defaults) { self.alerts.append(($0, $1)) }
        panel = game
        game.start()
        try verifyLiveTabs(game, seed: args[1] == "gravar")
        let left = game.accounts[0], right = game.accounts[1]
        if args[1] == "validar" {
            try expect(game.activeAccountIndices == [3, 2], "A seleção de duas telas não foi restaurada")
            game.setScreenCount(1)
            try expect(game.activeAccountIndices == [2], "A seleção de tela única não foi restaurada")
            game.setScreenCount(2)
            game.setVisibleAccount(screen: 0, profile: left.settings.profileSlot)
            game.setVisibleAccount(screen: 1, profile: right.settings.profileSlot)
        }
        game.window.contentView?.layoutSubtreeIfNeeded()
        try expect(left.window === right.window && left.window === game.window &&
                   left.frame.width > 0 && abs(left.frame.width - right.frame.width) <= 1 &&
                   left.frame.maxX <= right.frame.minX, "Geometria da janela")
        if args[1] == "gravar" {
            try expect(left.settings.name == "Conta anterior" && !left.settings.alerts &&
                       left.settings.reload && !left.settings.autoBuyBalls, "Preferências da versão 0.6.2 perdidas")
            try await awaitState(left, .login)
            try await awaitState(right, .login)
            if #available(macOS 15.4, *), let library = game.extensions as? ExtensionLibrary {
                try await library.install(temp.appendingPathComponent("extensao.zip")) { _ in true }
                left.manualReload()
                right.manualReload()
                try await awaitState(left, .login)
                try await awaitState(right, .login)
                let a = try await extMarker(left), b = try await extMarker(right)
                try expect(a != b, "A extensão compartilhou o armazenamento entre contas")
                try JSONEncoder().encode([a, b]).write(to: temp.appendingPathComponent("marcas.json"))
            }
            try await sidebarShows(game, "document.querySelector('#hot-box').childElementCount > 0 && document.querySelector('#sessions').childElementCount === 0")
            let preserved = try await game.sidebar.evaluateJavaScript("""
                (() => {
                    const node = document.querySelector('#hot-box').firstElementChild;
                    render(JSON.parse(JSON.stringify(lastState)));
                    return !!node && node === document.querySelector('#hot-box').firstElementChild;
                })()
                """) as? Bool
            try expect(preserved == true, "O Market recriou a lista com dados iguais")
            _ = try await game.sidebar.evaluateJavaScript("document.querySelector('[data-tab=\"config\"]').click()")
            try await sidebarShows(game, "document.querySelectorAll('#sessions .session').length === 2")
            _ = try await game.sidebar.evaluateJavaScript("document.querySelector('#sessions .session').click()")
            for _ in 0..<50 where game.window.attachedSheet == nil { try await Task.sleep(nanoseconds: 50_000_000) }
            guard let sheet = game.window.attachedSheet else { throw TestFailure("O cartão não abriu as configurações") }
            game.window.endSheet(sheet, returnCode: .alertSecondButtonReturn)
            _ = try await js(left, "enter('esquerda')")
            try expect(try await js(right, "identity()") == "|", "A segunda conta herdou a primeira sessão")
            _ = try await js(right, "enter('direita')")
            try await awaitState(left, .connected)
            try await awaitState(right, .connected)
            try expect(try await js(left, "identity()") == "esquerda|conta=esquerda", "Sessão esquerda incorreta")
            game.toggleSidebar()
            try expect(game.sidebar.isHidden, "A barra lateral deveria estar fechada")
            game.sidebar.save(SessionSettings(name: "Principal"), for: 0)
            game.sidebar.save(SessionSettings(name: "Reserva", alerts: false, reload: false), for: 1)
            game.toggleSidebar()
            try await sidebarShows(game, "document.querySelectorAll('#sessions .name')[1].textContent === 'Reserva' && document.querySelectorAll('#sessions .sub')[1].textContent.includes('Recarga manual')")
            let leftLoads = try await js(left, "sessionStorage.loads")
            let rightLoads = try await js(right, "sessionStorage.loads")
            guard let picker = game.window.titlebarAccessoryViewControllers.compactMap({ $0.view as? NSPopUpButton }).first,
                  let action = picker.action else { throw TestFailure("Seletor de aparência ausente") }
            try expect(picker.itemTitles == DisplayMode.allCases.map(\.label), "Nomes no menu de aparência")
            for mode in [DisplayMode.light, .system, .dark] {
                picker.selectItem(withTitle: mode.label)
                picker.sendAction(action, to: picker.target)
                if mode != .system { try await sidebarShows(game, "document.documentElement.dataset.theme === '\(mode.rawValue)'") }
                try expect(picker.selectedItem?.image != nil && picker.imagePosition == .imageOnly, "Ícone do seletor")
                try expect(game.displayMode == mode && NSApp.appearance?.name == mode.appearance?.name, "Tema aplicado")
            }
            try expect(try await js(left, "sessionStorage.loads") == leftLoads, "Recarga à esquerda ao trocar de tema")
            try expect(try await js(right, "sessionStorage.loads") == rightLoads, "Recarga à direita ao trocar de tema")
            _ = try await game.sidebar.evaluateJavaScript("document.querySelectorAll('#screen-bar .pill')[3].click()")
            try await sidebarShows(game, "document.querySelectorAll('#sessions .session').length === 4")
            game.window.contentView?.layoutSubtreeIfNeeded()
            let third = game.accounts[2], fourth = game.accounts[3]
            try expect(!third.isHidden && !fourth.isHidden && abs(left.frame.minX - third.frame.minX) <= 1 &&
                       abs(left.frame.minY - third.frame.minY) > 1, "Grade de quatro telas")
            for (pane, name) in [(third, "terceira"), (fourth, "quarta")] {
                try await awaitState(pane, .login)
                try expect(try await js(pane, "identity()") == "|", "Perfil adicional herdou outra conta")
                _ = try await js(pane, "enter('\(name)')")
            }
            try expect(try await js(third, "identity()") == "terceira|conta=terceira", "Perfis adicionais misturados")
            game.toggleLayoutMode()
            game.window.contentView?.layoutSubtreeIfNeeded()
            try expect(game.layoutMode == "cols" && right.frame.maxX <= third.frame.minX &&
                       third.frame.maxX <= fourth.frame.minX, "Quatro colunas")
            game.toggleLayoutMode()
            game.setScreenCount(2)
            try expect(third.isHidden && fourth.isHidden, "Retorno a duas telas")
            game.setScreenCount(1)
            let loadsThird = try await js(third, "sessionStorage.loads")
            game.setVisibleAccount(screen: 0, profile: third.settings.profileSlot)
            try expect(game.activeAccountIndices == [2] && !third.isHidden && left.isHidden && right.isHidden,
                       "A tela única não exibiu somente a conta escolhida")
            try await sidebarShows(game, "lastState.accounts[0].index === 2 && lastState.lives.accounts[0].side === 2 && document.querySelector('#sessions .session').dataset.side === '2'")
            let previousMute = third.settings.muted
            _ = try await game.sidebar.evaluateJavaScript("document.querySelector('#sessions .ctrl-row').children[1].click()")
            try await sidebarShows(game, "lastState.accounts[0].muted === \(!previousMute)")
            try expect(third.settings.muted != previousMute && !left.settings.muted, "O som foi alterado na conta errada")
            game.setScreenCount(2)
            game.setVisibleAccount(screen: 0, profile: third.settings.profileSlot)
            game.setVisibleAccount(screen: 1, profile: fourth.settings.profileSlot)
            game.setVisibleAccount(screen: 0, profile: fourth.settings.profileSlot)
            try expect(game.activeAccountIndices == [3, 2] && fourth.frame.maxX < third.frame.minX,
                       "A escolha de uma conta já visível não trocou a posição das duas telas")
            game.toggleFocus(2)
            try expect(!third.isHidden && fourth.isHidden && fourth.activeInGrid, "O foco ignorou a conta escolhida em 2T")
            game.exitFocus()
            game.setScreenCount(4)
            try expect(game.activeAccountIndices == [0, 1, 2, 3], "A seleção mudou a ordem da grade")
            game.setScreenCount(2)
            try await sidebarShows(game, "lastState.accounts.map(a => a.index).join(',') === '3,2' && lastState.lives.accounts.map(a => a.side).join(',') === '3,2'")
            try expect(try await js(third, "sessionStorage.loads") == loadsThird, "A troca recarregou a sessão")
            print("Seleção de tela, foco, ações da barra lateral e sessões preservadas.")
            print("Migração da 0.6.2, quatro perfis, grade e colunas confirmados.")
            let initialVisibility = game.sidebar.isHidden
            game.toggleSidebar()
            try expect(initialVisibility != game.sidebar.isHidden, "Visibilidade da barra")
            try await Task.sleep(nanoseconds: 1_500_000_000)
            print("Janela única e perfis isolados confirmados.")
            return
        }
        try await awaitState(left, .connected)
        try await awaitState(right, .connected)
        try expect(try await js(left, "identity()") == "esquerda|conta=esquerda", "Sessão esquerda perdida")
        try expect(try await js(right, "identity()") == "direita|conta=direita", "Sessão direita perdida")
        if #available(macOS 15.4, *) {
            let ids = try JSONDecoder().decode([String].self, from: Data(contentsOf: temp.appendingPathComponent("marcas.json")))
            try expect(try await extMarker(left) == ids[0], "Persistência da extensão esquerda")
            try expect(try await extMarker(right) == ids[1], "Persistência da extensão direita")
        }
        try expect(game.displayMode == .dark && NSApp.appearance?.name == .darkAqua, "Tema perdido ao reabrir")
        try expect(left.settings.name == "Principal" && right.settings.name == "Reserva", "Nomes das sessões perdidos")
        try expect(!right.settings.alerts && !right.settings.reload, "Configurações da sessão perdidas")
        _ = try await js(right, "drop()")
        try await awaitState(right, .disconnected)
        let manualLoads = try await js(right, "sessionStorage.loads")
        try await Task.sleep(nanoseconds: 3_500_000_000)
        try expect(try await js(right, "sessionStorage.loads") == manualLoads && alerts.isEmpty, "Opções de alerta/recarga ignoradas")
        _ = try await js(right, "welcome()")
        try await awaitState(right, .connected)
        game.sidebar.save(SessionSettings(name: "Reserva"), for: 1)
        let startLeft = Int(try await js(left, "sessionStorage.loads"))!
        let startRight = try await js(right, "sessionStorage.loads")
        _ = try await js(left, "drop()")
        try await awaitState(left, .disconnected)
        try await awaitState(left, .connected)
        try expect(Int(try await js(left, "sessionStorage.loads")) == startLeft + 1, "Recarga automática da esquerda")
        try expect(try await js(right, "sessionStorage.loads") == startRight, "A direita recarregou junto")
        try expect(alerts.count == 1 && alerts[0].0 == 1 && alerts[0].1 == .disconnected, "Alerta da queda")

        _ = try await js(right, "drop()")
        try await awaitState(right, .disconnected)
        _ = try await js(right, "welcome()")
        try await awaitState(right, .connected)
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try expect(try await js(right, "sessionStorage.loads") == startRight, "Recarga após reconexão do jogo")

        _ = try await js(right, "drop()")
        try await awaitState(right, .disconnected)
        _ = try await js(right, "document.getElementById('sessao-tomada').hidden=false; 'ok'")
        try await awaitState(right, .attention)
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try expect(try await js(right, "sessionStorage.loads") == startRight, "Recarga durante aviso da conta")
        _ = try await js(right, "document.getElementById('sessao-tomada').hidden=true; logout()")
        try await awaitState(right, .login)
        left.setOnline(false)
        try await awaitState(left, .offline)
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try expect(Int(try await js(left, "sessionStorage.loads")) == startLeft + 1, "Recarga sem rede")
        left.setOnline(true)
        try await awaitState(left, .connected)
        try expect(try await js(right, "sessionStorage.loads") == startRight, "Recarga no login")
        if #available(macOS 15.4, *), let ext = game.extensions, let item = ext.items.first {
            game.setScreenCount(4)
            for (pane, name) in zip(game.accounts.suffix(2), ["terceira", "quarta"]) {
                try await awaitState(pane, .connected)
                try expect(try await js(pane, "identity()") == "\(name)|conta=\(name)", "Sessão adicional perdida")
            }
            try await ext.setEnabled(false, id: item.id)
            for pane in game.accounts {
                pane.manualReload()
                try await awaitState(pane, .connected)
                try expect(try await js(pane, "document.documentElement.dataset.extensao || ''") == "", "Extensão desativada ainda em execução")
            }
            try await ext.setEnabled(true, id: item.id)
            for pane in game.accounts {
                pane.manualReload()
                try await awaitState(pane, .connected)
                _ = try await extMarker(pane)
            }
            try ext.remove(id: item.id)
            try expect(ext.items.isEmpty, "Remoção da extensão")
            print("Extensão MV3 importada de ZIP, ativa nas quatro contas, com dados separados, restaurada e desativada.")
        }
        print("Sessões preservadas após reinício, alertas, recarga individual, reconexão e pausas confirmados.")
    }
}

MainActor.assumeIsolated {
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    let delegate = TestApp()
    app.delegate = delegate
    withExtendedLifetime(delegate) { app.run() }
}
