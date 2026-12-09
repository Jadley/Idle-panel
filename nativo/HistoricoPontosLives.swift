import Foundation

final class HistoricoPontosLives {
    struct Saldo {
        let valor: Int
        let timestamp: Int64
    }

    private struct Variacao: Codable {
        let profile: Int
        let site: String
        let channel: String
        let previous: Int
        let balance: Int
        let timestamp: Int64

        var sidebar: [String: Any] {
            ["site": site, "channel": channel, "previous": previous,
             "balance": balance, "timestamp": timestamp]
        }
    }

    private let arquivo: URL
    private var variacoes: [Variacao] = []
    private var saldos: [Int: [String: [String: Saldo]]] = [:]
    private var alterado = false
    private var leituraFalhou = false
    private(set) var falhaAoSalvar = false

    init(arquivo: URL) {
        self.arquivo = arquivo
        guard FileManager.default.fileExists(atPath: arquivo.path) else { return }
        do {
            variacoes = try JSONDecoder().decode([Variacao].self, from: Data(contentsOf: arquivo))
        } catch {
            leituraFalhou = true
            falhaAoSalvar = true
        }
    }

    func reiniciarSessao(perfil: Int, site: String) {
        saldos[perfil]?[site] = nil
    }

    func registrar(perfil: Int, site: String, canal: String, confirmado: Int?) -> Saldo? {
        let canal = canal.lowercased()
        let anterior = saldos[perfil]?[site]?[canal]
        guard let confirmado, confirmado >= 0 else { return anterior }
        let saldo = Saldo(valor: confirmado, timestamp: Int64(Date().timeIntervalSince1970 * 1000))
        saldos[perfil, default: [:]][site, default: [:]][canal] = saldo
        if let anterior, anterior.valor != confirmado {
            variacoes.append(Variacao(profile: perfil, site: site, channel: canal, previous: anterior.valor,
                                      balance: confirmado, timestamp: saldo.timestamp))
            let indices = variacoes.indices.filter { variacoes[$0].profile == perfil }
            if indices.count > 500, let primeiro = indices.first { variacoes.remove(at: primeiro) }
            alterado = true
        }
        return saldo
    }

    func salvar() {
        guard alterado, !leituraFalhou else { return }
        do {
            try JSONEncoder().encode(variacoes).write(to: arquivo, options: .atomic)
            alterado = false
            falhaAoSalvar = false
        } catch {
            falhaAoSalvar = true
        }
    }

    func eventos(perfil: Int) -> [[String: Any]] {
        variacoes.reversed().filter { $0.profile == perfil }.map(\.sidebar)
    }
}
