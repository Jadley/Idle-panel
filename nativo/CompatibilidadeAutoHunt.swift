import CryptoKit
import Foundation

enum CompatibilidadeAutoHunt {
    static let sha256Zip = "4c9e1d9601842ee20efcf7fa3bdaae0083eb425ca001bffe84c0eacb5362c98c"
    private static let sha256Script = "da1c479ba95af110e7f8a192fe84403ffe32ccbe245773012b30875d742c02b6"
    private static let sha256Corrigido = "ccef36004dbe204b47ef53f8c24c1634b88b77591ee16ca518fb42ecd5d6edfd"

    static func preparar(_ pacote: URL) throws {
        let infos = try pacote.resourceValues(forKeys: [.isDirectoryKey, .isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey])
        guard infos.isSymbolicLink == false else { return }
        if infos.isDirectory == true {
            _ = try corrigirPasta(pacote)
            return
        }

        guard infos.isRegularFile == true, infos.fileSize == 46_100 else { return }
        let original = try Data(contentsOf: pacote)
        guard sha256(original) == sha256Zip else { return }

        // Só extraímos o ZIP conhecido cujo conteúdo já foi verificado.
        let fm = FileManager.default
        let temporario = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: temporario, withIntermediateDirectories: false,
                               attributes: [.posixPermissions: 0o700])
        defer { try? fm.removeItem(at: temporario) }
        let fonte = temporario.appendingPathComponent("original.zip")
        let pasta = temporario.appendingPathComponent("extensao", isDirectory: true)
        let corrigido = temporario.appendingPathComponent("corrigido.zip")
        try original.write(to: fonte)
        try ditto(["-x", "-k", fonte.path, pasta.path])
        guard try corrigirPasta(pasta) else {
            throw CompatibilidadeFalhou()
        }
        try fm.removeItem(at: pasta.appendingPathComponent("_metadata", isDirectory: true))
        try ditto(["-c", "-k", "--norsrc", pasta.path, corrigido.path])
        try Data(contentsOf: corrigido).write(to: pacote, options: .atomic)
    }

    private static func corrigirPasta(_ pasta: URL) throws -> Bool {
        let fonte = pasta.appendingPathComponent("src", isDirectory: true)
        let script = fonte.appendingPathComponent("game.js")
        guard let pastaFonte = try? fonte.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey]),
              pastaFonte.isDirectory == true, pastaFonte.isSymbolicLink == false,
              let arquivo = try? script.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]),
              arquivo.isRegularFile == true, arquivo.isSymbolicLink == false, arquivo.fileSize == 6_921 else { return false }
        let original = try Data(contentsOf: script)
        guard sha256(original) == sha256Script else { return false }
        let manifesto = pasta.appendingPathComponent("manifest.json")
        guard let info = try? manifesto.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]),
              info.isRegularFile == true, info.isSymbolicLink == false, let tamanho = info.fileSize, tamanho <= 64 * 1024,
              let data = try? Data(contentsOf: manifesto),
              let campos = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              campos["name"] as? String == "Auto Hunt for PokeIdle",
              campos["version"] as? String == "1.1.1" else { return false }

        // O cliente atual do PokéIdle deixou de usar o módulo de Orre.
        let corrigido = Data(String(decoding: original, as: UTF8.self)
            .replacingOccurrences(of: "    golpesOrre: 'shared/herdar-golpes-orre.mjs',\n", with: "")
            .replacingOccurrences(of: "    mod.golpesOrre.herdarGolpesOrre(lista);\n", with: "").utf8)
        guard sha256(corrigido) == sha256Corrigido else {
            throw CompatibilidadeFalhou()
        }
        try corrigido.write(to: script, options: .atomic)
        return true
    }

    private static func sha256(_ data: Data) -> String {
        SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
    }

    private static func ditto(_ argumentos: [String]) throws {
        let processo = Process()
        processo.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        processo.arguments = argumentos
        processo.standardOutput = FileHandle.nullDevice
        processo.standardError = FileHandle.nullDevice
        try processo.run()
        processo.waitUntilExit()
        guard processo.terminationStatus == 0 else { throw CompatibilidadeFalhou() }
    }

    private struct CompatibilidadeFalhou: LocalizedError {
        var errorDescription: String? { "Não foi possível aplicar a compatibilidade do Auto Hunt." }
    }
}
