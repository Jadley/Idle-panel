import AppKit
import CryptoKit

@MainActor
final class AutoUpdater {
    private static let releasesListURL = URL(string: "https://api.github.com/repos/Jadley/Idle-panel/releases?per_page=5")!
    private static let allowedPrefix = "https://github.com/Jadley/Idle-panel/releases/download/"

    private let onStateChanged: () -> Void
    private let requestAppExit: () -> Void
    private var pollTimer: Timer?

    let currentVersion: String
    private(set) var checking = false
    private(set) var downloading = false
    private(set) var updateAvailable = false
    private(set) var latestLabel = ""
    private(set) var statusText = ""
    private(set) var releaseNotes = ""

    private var assetURLString = ""
    private var assetName = ""
    private var sha256SumsURLString = ""

    init(onStateChanged: @escaping () -> Void, requestAppExit: @escaping () -> Void) {
        self.onStateChanged = onStateChanged
        self.requestAppExit = requestAppExit
        self.currentVersion = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "0.8.0"
        self.statusText = "v\(currentVersion)"
    }

    func start() {
        let t = Timer(timeInterval: 1800, repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.checkForUpdates(manual: false) }
        }
        RunLoop.main.add(t, forMode: .common)
        pollTimer = t
        Task {
            try? await Task.sleep(nanoseconds: 5_000_000_000)
            await checkForUpdates(manual: false)
        }
    }

    func stop() {
        pollTimer?.invalidate()
        pollTimer = nil
    }

    func toSidebarState() -> [String: Any] {
        [
            "currentVersion": currentVersion,
            "checking": checking,
            "downloading": downloading,
            "available": updateAvailable,
            "mode": updateAvailable ? "release" : "",
            "latest": latestLabel,
            "status": statusText
        ]
    }

    private static func parseSemVer(_ raw: String) -> (Int, Int, Int) {
        var clean = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if clean.hasPrefix("v") || clean.hasPrefix("V") { clean.removeFirst() }
        if let dash = clean.firstIndex(of: "-") { clean = String(clean[..<dash]) }
        let parts = clean.split(separator: ".").map { Int($0) ?? 0 }
        let a = parts.count > 0 ? parts[0] : 0
        let b = parts.count > 1 ? parts[1] : 0
        let c = parts.count > 2 ? parts[2] : 0
        return (a, b, c)
    }

    func checkForUpdates(manual: Bool) async {
        guard !checking, !downloading else { return }
        checking = true
        statusText = "Verificando GitHub…"
        onStateChanged()
        defer {
            checking = false
            onStateChanged()
        }

        var req = URLRequest(url: Self.releasesListURL)
        req.setValue("IdlePanel/\(currentVersion) (Jadley/Idle-panel)", forHTTPHeaderField: "User-Agent")
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        req.timeoutInterval = 12

        do {
            let (data, _) = try await URLSession.shared.data(for: req)
            guard let releases = try JSONSerialization.jsonObject(with: data) as? [[String: Any]] else {
                statusText = "Atualizado (v\(currentVersion))"
                return
            }
            let local = Self.parseSemVer(currentVersion)
            var bestVer = local
            var chosenRelease: [String: Any]?
            for rel in releases {
                if (rel["draft"] as? Bool) == true { continue }
                let t = (rel["tag_name"] as? String) ?? ""
                let v = Self.parseSemVer(t)
                if v > bestVer {
                    bestVer = v
                    chosenRelease = rel
                }
            }
            guard let json = chosenRelease, let tag = json["tag_name"] as? String else {
                updateAvailable = false
                latestLabel = ""
                statusText = "Atualizado (v\(currentVersion))"
                return
            }

            var zipUrl = "", zipName = "", dmgUrl = "", dmgName = "", sumsUrl = ""
            if let assets = json["assets"] as? [[String: Any]] {
                for a in assets {
                    let name = (a["name"] as? String) ?? ""
                    let url = (a["browser_download_url"] as? String) ?? ""
                    guard url.lowercased().hasPrefix(Self.allowedPrefix.lowercased()) else { continue }
                    if name.lowercased().hasSuffix("macos-apple-silicon.zip") {
                        zipUrl = url; zipName = name
                    } else if name.lowercased().hasSuffix("macos-apple-silicon.dmg") {
                        dmgUrl = url; dmgName = name
                    } else if name.caseInsensitiveCompare("SHA256SUMS.txt") == .orderedSame {
                        sumsUrl = url
                    }
                }
            }

            let chosenUrl = !zipUrl.isEmpty ? zipUrl : dmgUrl
            let chosenName = !zipUrl.isEmpty ? zipName : dmgName
            guard !chosenUrl.isEmpty else {
                statusText = "v\(currentVersion)"
                return
            }

            assetURLString = chosenUrl
            assetName = chosenName
            sha256SumsURLString = sumsUrl
            releaseNotes = (json["body"] as? String) ?? ""
            updateAvailable = true
            latestLabel = tag
            statusText = "Nova versão \(tag) disponível!"
        } catch {
            statusText = manual ? "Falha ao verificar GitHub" : "v\(currentVersion)"
        }
    }

    func triggerInteractive(in window: NSWindow?) async {
        guard !checking, !downloading else { return }
        if !updateAvailable {
            await checkForUpdates(manual: true)
            if !updateAvailable {
                let alert = NSAlert()
                alert.messageText = "IdlePanel atualizado"
                alert.informativeText = "Você já está na versão mais recente do GitHub (v\(currentVersion))."
                if let window { _ = await alert.beginSheetModal(for: window) } else { alert.runModal() }
                return
            }
        }

        let confirm = NSAlert()
        confirm.messageText = "Atualizar IdlePanel para \(latestLabel)?"
        let notes = releaseNotes.trimmingCharacters(in: .whitespacesAndNewlines)
        let summary = notes.isEmpty ? "" : "\n\nNovidades:\n" + String(notes.prefix(350))
        confirm.informativeText = "Suas contas, sessões e configurações serão preservadas e o aplicativo reabrirá sozinho." + summary
        confirm.addButton(withTitle: "Atualizar agora")
        confirm.addButton(withTitle: "Cancelar")
        guard confirm.runModal() == .alertFirstButtonReturn else { return }

        await downloadAndApply(in: window)
    }

    private static func expectedSha256(in content: String, for fileName: String) -> String? {
        for rawLine in content.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.lowercased().hasSuffix(fileName.lowercased()) {
                let token = line.components(separatedBy: CharacterSet(charactersIn: " \t*")).first ?? ""
                if token.count == 64 { return token.lowercased() }
            }
        }
        return nil
    }

    private func downloadAndApply(in window: NSWindow?) async {
        guard assetURLString.lowercased().hasPrefix(Self.allowedPrefix.lowercased()),
              let assetURL = URL(string: assetURLString) else { return }

        downloading = true
        statusText = "Baixando \(latestLabel)…"
        onStateChanged()

        do {
            let staging = FileManager.default.temporaryDirectory.appendingPathComponent("IdlePanel-Update-\(UUID().uuidString.prefix(8))", isDirectory: true)
            try FileManager.default.createDirectory(at: staging, withIntermediateDirectories: true)
            let downloadedFile = staging.appendingPathComponent(assetName)

            let (fileData, _) = try await URLSession.shared.data(from: assetURL)
            if !sha256SumsURLString.isEmpty,
               sha256SumsURLString.lowercased().hasPrefix(Self.allowedPrefix.lowercased()),
               let sumsURL = URL(string: sha256SumsURLString),
               let (sumsData, _) = try? await URLSession.shared.data(from: sumsURL),
               let sumsText = String(data: sumsData, encoding: .utf8),
               let expected = Self.expectedSha256(in: sumsText, for: assetName) {
                let actual = SHA256.hash(data: fileData).map { String(format: "%02x", $0) }.joined()
                guard actual == expected else {
                    throw NSError(domain: "IdlePanelUpdater", code: 2, userInfo: [NSLocalizedDescriptionKey: "Assinatura SHA-256 divergente."])
                }
            }
            try fileData.write(to: downloadedFile, options: .atomic)

            if assetName.lowercased().hasSuffix(".zip") {
                let unpackDir = staging.appendingPathComponent("unpacked", isDirectory: true)
                try FileManager.default.createDirectory(at: unpackDir, withIntermediateDirectories: true)
                let ditto = Process()
                ditto.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
                ditto.arguments = ["-x", "-k", downloadedFile.path, unpackDir.path]
                try ditto.run()
                ditto.waitUntilExit()

                let newApp = unpackDir.appendingPathComponent("IdlePanel.app")
                guard FileManager.default.fileExists(atPath: newApp.path) else {
                    throw NSError(domain: "IdlePanelUpdater", code: 3, userInfo: [NSLocalizedDescriptionKey: "IdlePanel.app não encontrado no pacote."])
                }

                let targetBundle = Bundle.main.bundleURL
                let shPath = staging.appendingPathComponent("apply-update.sh")
                let script = """
                #!/bin/sh
                sleep 2
                rm -rf "\(targetBundle.path)"
                mv "\(newApp.path)" "\(targetBundle.path)"
                open -n "\(targetBundle.path)"
                """
                try script.write(to: shPath, atomically: true, encoding: .utf8)
                let helper = Process()
                helper.executableURL = URL(fileURLWithPath: "/bin/sh")
                helper.arguments = [shPath.path]
                try helper.run()
                requestAppExit()
            } else {
                NSWorkspace.shared.open(downloadedFile)
                downloading = false
                statusText = "Instalador aberto"
                onStateChanged()
            }
        } catch {
            downloading = false
            statusText = "Erro ao atualizar"
            onStateChanged()
            let alert = NSAlert()
            alert.messageText = "Falha na atualização"
            alert.informativeText = error.localizedDescription
            if let window { _ = await alert.beginSheetModal(for: window) } else { alert.runModal() }
        }
    }
}
