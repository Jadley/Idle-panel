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
    private static let startupHookScript = """
    (() => {
      if (window.__ipSocketHook) return;
      window.__ipSocketHook = true;
      try {
        Object.defineProperty(document, 'hidden', { get: () => false, configurable: true });
        Object.defineProperty(document, 'visibilityState', { get: () => 'visible', configurable: true });
        document.addEventListener('visibilitychange', e => e.stopImmediatePropagation(), true);
      } catch {}
      window.__ipMarket = { items: null, medias: null, shinys: [], sales: [], lastPoll: 0, lastAutoBuy: '' };
      const OrigWS = window.WebSocket;
      function HookedWS(...args) {
        const ws = new OrigWS(...args);
        try {
          const u = new URL(String(args[0]), location.href);
          if (u.host === location.host) {
            window.__ipWS = ws;
            ws.addEventListener('message', ev => {
              if (typeof ev.data !== 'string') return;
              const head = ev.data.slice(0, 64);
              if (!head.includes('"market"') && !head.includes('"shiny.lista"')) return;
              try {
                const m = JSON.parse(ev.data);
                if (m.t === 'market') {
                  if (m.aba === 'itens') {
                    window.__ipMarket.items = m.resumo || {};
                    if (m.medias) window.__ipMarket.medias = m.medias;
                  } else if (m.aba === 'medias') {
                    window.__ipMarket.medias = m.medias || {};
                  } else if (m.aba === 'historicoGlobal' && Array.isArray(m.linhas)) {
                    window.__ipMarket.sales = m.linhas.slice(0, 12);
                  }
                } else if (m.t === 'shiny.lista' && Array.isArray(m.linhas)) {
                  window.__ipMarket.shinys = m.linhas.slice(0, 12);
                }
              } catch {}
            });
          }
        } catch {}
        return ws;
      }
      HookedWS.prototype = OrigWS.prototype;
      for (const k of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) HookedWS[k] = OrigWS[k];
      window.WebSocket = HookedWS;
    })();
    """

    private static let telemetryProbeScript = """
    return ((cfg) => {
      try {
        if (!window.__idlePanelObs) {
          const st = { startedAt: Date.now(), kills: 0, escapes: 0, xpGain: 0, goldGain: 0, lastLog: '', seen: new Set(), lastBuyAt: 0 };
          window.__idlePanelObs = st;
          const parseNum = s => Number(String(s || '').replace(/\\./g, '').replace(/,/g, '')) || 0;
          const scanLine = text => {
            if (!text) return;
            const clean = text.trim();
            if (!clean || st.seen.has(clean + '_' + st.kills + '_' + st.escapes)) return;
            st.lastLog = clean;
            const low = clean.toLowerCase();
            if (low.includes('derrotado!')) {
              st.kills++;
              const mxp = clean.match(/\\+([\\d\\.]+)\\s*xp\\s*pokemon/i) || clean.match(/\\+([\\d\\.]+)\\s*xp/i);
              if (mxp) st.xpGain += parseNum(mxp[1]);
              const mg = clean.match(/\\+([\\d\\.]+)\\s*ouro/i) || clean.match(/\\+([\\d\\.]+)\\s*gold/i);
              if (mg) st.goldGain += parseNum(mg[1]);
            } else if (low.includes('escapou e sumiu') || low.includes('escaped')) {
              st.escapes++;
            }
          };
          const attach = () => {
            const log = document.getElementById('hud-log');
            if (!log || log.__ipWatched) return;
            log.__ipWatched = true;
            for (const ch of log.children) scanLine(ch.textContent);
            new MutationObserver(muts => {
              for (const m of muts) {
                for (const n of m.addedNodes) {
                  if (n.nodeType === 1) scanLine(n.textContent);
                }
              }
            }).observe(log, { childList: true });
          };
          attach();
          setInterval(attach, 2500);
        }
        const st = window.__idlePanelObs;
        const mk = (window.__ipMarket ??= { items: null, medias: null, shinys: [], sales: [], lastPoll: 0, lastAutoBuy: '' });
        const out = {
          trainer: '', trainerLevel: 0, gold: 0, orbs: 0, diamonds: 0,
          pokemon: '', pokemonLevel: 0, hunt: '',
          xpPokemonH: 0, ouroH: 0, kph: 0, capturasH: 0, shinyH: 0, fragmentoH: 0,
          chanceShiny: 1 / 24000, bola: '', semParar: false, autoPotion: false, autoRevive: false,
          kills: st.kills, escapes: st.escapes, xpGain: st.xpGain, goldGain: st.goldGain,
          elapsedMin: Math.max(0.1, (Date.now() - st.startedAt) / 60000),
          lastLog: st.lastLog, lastAutoBuy: mk.lastAutoBuy || '',
          balls: [], potions: [], revives: [],
          hotItems: [], dealItems: [], shinyMarket: [], recentSales: []
        };
        const nomeAtivo = document.querySelector('#ativo-card .ativo-nome')?.textContent?.trim();
        if (nomeAtivo) out.pokemon = nomeAtivo;

        const pih = window.__pokeidleHunt;
        if (pih && pih.on) {
          if (!window.__ipPihHooked) {
            window.__ipPihHooked = true;
            pih.on('welcome', w => { window.__ipWelcome = w; });
            pih.on('estado', e => { window.__ipEstado = e; });
          }
          if (!window.__ipCatalogPromise && typeof pih.carregarJogo === 'function') {
            window.__ipCatalogPromise = pih.carregarJogo().then(c => { window.__ipCatalog = c; }).catch(() => {});
          }
          const eu = window.__ipEstado;
          const w = window.__ipWelcome;
          if (eu) {
            out.trainer = eu.nick || eu.name || eu.nome || eu.username || '';
            out.trainerLevel = Number(eu.level) || 0;
            out.gold = Number(eu.gold) || 0;
            out.orbs = Number(eu.orbs) || 0;
            out.diamonds = Number(eu.diamonds) || 0;
            out.autoPotion = !!eu.automation?.autoPotion;
            out.autoRevive = !!eu.automation?.autoRevive;

            const pk = (eu.pokemons || []).find(p => p.id === eu.activeId) || (eu.pokemons || [])[0];
            if (pk) {
              out.pokemon = pk.name || pk.nome || out.pokemon || '';
              out.pokemonLevel = Number(pk.level) || 0;
            }
            const hSlug = typeof eu.huntSlug === 'string' ? eu.huntSlug : (typeof eu.hunt === 'string' ? eu.hunt : (eu.hunt?.slug || eu.huntAtual || ''));
            if (hSlug) out.hunt = String(hSlug);

            const catBolas = (w?.catalogoBolas || [
              { id: 1, nome: 'Poké Ball', priceGold: 50, compravel: true },
              { id: 2, nome: 'Great Ball', priceGold: 150, compravel: true },
              { id: 3, nome: 'Ultra Ball', priceGold: 400, compravel: true },
              { id: 4, nome: 'Premier Ball', priceGold: 1000, compravel: true }
            ]).filter(b => b.compravel !== false);
            out.balls = catBolas.map(b => ({
              id: Number(b.id),
              name: b.nome || b.name || ('Ball #' + b.id),
              qty: Number(eu.balls?.[b.id]) || 0,
              price: Number(b.priceGold) || 0
            }));

            const potDefs = [
              { id: 200, name: 'Small Potion', price: 50 },
              { id: 201, name: 'Great Potion', price: 150 },
              { id: 202, name: 'Ultra Potion', price: 400 },
              { id: 203, name: 'Hyper Potion', price: 800 },
              { id: 204, name: 'Ultimate Potion', price: 1500 }
            ];
            out.potions = potDefs.map(p => ({ id: p.id, name: p.name, qty: Number(eu.items?.[p.id]) || 0, price: p.price }));

            const revDefs = [
              { id: 205, name: 'Revive', price: 600 },
              { id: 206, name: 'Max Revive', price: 2500 }
            ];
            out.revives = revDefs.map(r => ({ id: r.id, name: r.name, qty: Number(eu.items?.[r.id]) || 0, price: r.price }));

            const ws = window.__ipWS;
            const now = Date.now();
            if (ws && ws.readyState === 1) {
              if (now - st.lastBuyAt > 6000 && cfg) {
                if (cfg.autoBalls) {
                  const bEntry = out.balls.find(b => b.id === cfg.ballId) || out.balls[0];
                  if (bEntry && bEntry.qty < cfg.minBalls && bEntry.price > 0 && out.gold >= bEntry.price * cfg.buyBallsQty) {
                    ws.send(JSON.stringify({ t: 'shop.buy', kind: 'ball', id: bEntry.id, qty: cfg.buyBallsQty }));
                    st.lastBuyAt = now;
                    mk.lastAutoBuy = `+${cfg.buyBallsQty} ${bEntry.name}`;
                  }
                }
                if (cfg.autoPotions && now - st.lastBuyAt > 6000) {
                  const pEntry = out.potions.find(p => p.id === cfg.potionId) || out.potions[2];
                  if (pEntry && pEntry.qty < cfg.minPotions && pEntry.price > 0 && out.gold >= pEntry.price * cfg.buyPotionsQty) {
                    ws.send(JSON.stringify({ t: 'shop.buy', kind: 'item', id: pEntry.id, qty: cfg.buyPotionsQty }));
                    st.lastBuyAt = now;
                    mk.lastAutoBuy = `+${cfg.buyPotionsQty} ${pEntry.name}`;
                  }
                }
                if (cfg.autoRevives && now - st.lastBuyAt > 6000) {
                  const rEntry = out.revives.find(r => r.id === cfg.reviveId) || out.revives[0];
                  if (rEntry && rEntry.qty < cfg.minRevives && rEntry.price > 0 && out.gold >= rEntry.price * cfg.buyRevivesQty) {
                    ws.send(JSON.stringify({ t: 'shop.buy', kind: 'item', id: rEntry.id, qty: cfg.buyRevivesQty }));
                    st.lastBuyAt = now;
                    mk.lastAutoBuy = `+${cfg.buyRevivesQty} ${rEntry.name}`;
                  }
                }
              }
              if (now - mk.lastPoll > 45000) {
                mk.lastPoll = now;
                try {
                  ws.send(JSON.stringify({ t: 'market.itens' }));
                  ws.send(JSON.stringify({ t: 'market.medias' }));
                  ws.send(JSON.stringify({ t: 'shiny.listar', busca: '', tipos: [], soAVenda: true, ordem: 'recentes', pagina: 0 }));
                  ws.send(JSON.stringify({ t: 'market.historicoGlobal', pagina: 0, seq: 999 }));
                } catch {}
              }
            }

            if (mk.items) {
              const catMk = w?.mercado?.catalogo || [];
              const nameMap = {};
              const catMap = {};
              for (const ci of catMk) { nameMap[ci.id] = ci.nome || ci.name; catMap[ci.id] = ci.categoria || ''; }
              for (const ni of (w?.itensNossos || [])) { if (!nameMap[ni.id]) nameMap[ni.id] = ni.nome || ni.name; }
              const allItems = [];
              for (const [idStr, info] of Object.entries(mk.items)) {
                const id = Number(idStr);
                if (!info || !info.anuncios) continue;
                const minG = Number(info.minGold) || 0;
                const medG = Number(mk.medias?.[id]?.gold?.media) || 0;
                const vend7d = Number(mk.medias?.[id]?.gold?.unidades) || 0;
                const disc = (minG > 0 && medG > minG) ? Math.round(((medG - minG) / medG) * 100) : 0;
                allItems.push({
                  id,
                  name: nameMap[id] || ('Item #' + id),
                  category: catMap[id] || '',
                  minGold: minG,
                  avgGold: Math.round(medG),
                  anuncios: Number(info.anuncios) || 0,
                  unidades: Number(info.unidades) || 0,
                  vendidos7d: vend7d,
                  discountPct: disc
                });
              }
              out.hotItems = [...allItems].sort((a, b) => (b.vendidos7d - a.vendidos7d) || (b.anuncios - a.anuncios)).slice(0, 8);
              out.dealItems = [...allItems].filter(x => x.discountPct >= 8 && x.minGold > 0).sort((a, b) => b.discountPct - a.discountPct).slice(0, 6);
            }

            if (Array.isArray(mk.shinys) && mk.shinys.length) {
              out.shinyMarket = mk.shinys.filter(s => s && s.anuncio).slice(0, 8).map(s => ({
                nome: s.nome || '—',
                level: Number(s.level) || 0,
                preco: Number(s.anuncio?.preco) || 0,
                moeda: s.anuncio?.moeda || 'gold',
                dono: s.dono || '',
                nota: Number(s.nota) || 0,
                iv: Number(s.ivTotal ?? s.iv) || 0
              }));
            }

            if (Array.isArray(mk.sales) && mk.sales.length) {
              out.recentSales = mk.sales.filter(l => l && l.tipo !== 'deposito' && l.tipo !== 'saque').slice(0, 8).map(l => ({
                item: l.descricao || '—',
                shiny: !!(l.ficha && l.ficha.shiny),
                valor: Number(l.bruto) || 0,
                moeda: l.moeda || 'gold',
                vendedor: l.vendedor || '',
                comprador: l.comprador || '',
                quando: l.em ? new Date(l.em).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : ''
              }));
            }

            const cat = window.__ipCatalog;
            if (cat && w && pk && pih.engine?.analisar) {
              const cacheKey = `${pk.id}_${pk.level}_${hSlug}_${Math.floor(Date.now() / 15000)}`;
              if (window.__ipSimKey !== cacheKey) {
                window.__ipSimKey = cacheKey;
                try {
                  const ctx = {
                    mod: cat.mod, especies: cat.especies,
                    hunts: w.hunts || [], consts: w.consts || {}, eu,
                    ritmo: pih.RITMO_DO_JOGO || null,
                    mapaVisto: pih.geo?.mapaDaHunt
                  };
                  window.__ipSim = pih.engine.analisar(pk, ctx, { soLiberadas: false });
                } catch {}
              }
              const sim = window.__ipSim;
              if (sim) {
                if (sim.captura) {
                  out.chanceShiny = (Number(sim.captura.chanceShiny) || (1 / 24000)) * (Number(sim.captura.multShiny) || 1);
                  out.bola = sim.captura.bola?.name || sim.captura.bola?.nome || '';
                  out.semParar = !!sim.captura.semParar;
                }
                const row = (sim.linhas || []).find(l => l.slug === hSlug || l.nome === hSlug) || (sim.linhas || [])[0];
                if (row) {
                  if (!out.hunt || out.hunt === row.slug) out.hunt = `${row.nome} (Nv.${row.nivel})`;
                  out.xpPokemonH = Math.round(row.xpPokemonH || 0);
                  out.ouroH = Math.round(row.ouroH || 0);
                  out.kph = Math.round(row.kph || 0);
                  out.capturasH = Number((row.capturasH || 0).toFixed(1));
                  out.shinyH = Number(row.shinyH || 0);
                  out.fragmentoH = Number(row.fragmentoH || 0);
                }
              }
            }
          }
        }
        if (!out.hunt) {
          const hEl = document.querySelector('[class*="hunt"] h3, [class*="campo"] header, #campo-topo');
          if (hEl) out.hunt = hEl.textContent.trim().slice(0, 48);
        }
        const hrs = out.elapsedMin / 60;
        if (hrs > 0 && st.kills > 0) {
          if (!out.kph) out.kph = Math.round(st.kills / hrs);
          if (!out.xpPokemonH) out.xpPokemonH = Math.round(st.xpGain / hrs);
          if (!out.ouroH) out.ouroH = Math.round(st.goldGain / hrs);
          if (!out.shinyH) out.shinyH = out.kph * 0.05 * out.chanceShiny;
        }
        return out;
      } catch (e) {
        return {};
      }
    })(cfg);
    """

    let webView: WKWebView
    private let title = NSTextField(labelWithString: "")
    var settings: SessionSettings {
        didSet {
            title.stringValue = settings.name
            if !settings.reload { retryAt = nil }
            render()
        }
    }
    var telemetry: [String: Any] = ["state": "loading"]
    var onTelemetryChanged: (() -> Void)?
    var activeInGrid = true
    private(set) var started = false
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
        configuration.userContentController.addUserScript(
            WKUserScript(source: Self.startupHookScript, injectionTime: .atDocumentStart, forMainFrameOnly: true, in: .page)
        )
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

    func startIfNeeded() {
        guard !started else { return }
        started = true
        load()
    }

    func load() {
        started = true
        beginNavigation()
        webView.load(URLRequest(url: url))
    }

    func buyFromShop(kind: String, itemId: Int, qty: Int) {
        guard qty > 0 else { return }
        let safeKind = kind == "ball" ? "ball" : "item"
        let js = "(() => { const ws = window.__ipWS; if (ws && ws.readyState === 1) { ws.send(JSON.stringify({ t: 'shop.buy', kind: '\(safeKind)', id: \(itemId), qty: \(qty) })); return true; } return false; })()"
        webView.callAsyncJavaScript(js, arguments: [:], in: nil, in: .page) { [weak self] _ in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { self?.poll() }
        }
    }

    func refreshMarket() {
        let js = """
        const ws = window.__ipWS;
        if (ws && ws.readyState === 1) {
            if (window.__ipMarket) window.__ipMarket.lastPoll = Date.now();
            ws.send(JSON.stringify({ t: 'market.itens' }));
            ws.send(JSON.stringify({ t: 'market.medias' }));
            ws.send(JSON.stringify({ t: 'shiny.listar', busca: '', tipos: [], soAVenda: true, ordem: 'recentes', pagina: 0 }));
            ws.send(JSON.stringify({ t: 'market.historicoGlobal', pagina: 0, seq: 999 }));
            return true;
        }
        return false;
        """
        webView.callAsyncJavaScript(js, arguments: [:], in: nil, in: .page) { [weak self] _ in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self?.poll() }
        }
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
        guard activeInGrid, started else { return }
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
            let finalStatus: GameStatus = !self.online && [.connected, .disconnected].contains(observed) ? .offline : observed
            self.apply(finalStatus)
            if finalStatus == .connected {
                let s = self.settings
                let cfg: [String: Any] = [
                    "autoBalls": s.autoBuyBalls, "ballId": s.ballId, "minBalls": s.minBalls, "buyBallsQty": s.buyBallsQty,
                    "autoPotions": s.autoBuyPotions, "potionId": s.potionId, "minPotions": s.minPotions, "buyPotionsQty": s.buyPotionsQty,
                    "autoRevives": s.autoBuyRevives, "reviveId": s.reviveId, "minRevives": s.minRevives, "buyRevivesQty": s.buyRevivesQty
                ]
                self.webView.callAsyncJavaScript(Self.telemetryProbeScript, arguments: ["cfg": cfg], in: nil, in: .page) { [weak self] teleResult in
                    guard let self, self.generation == version,
                          case let .success(teleVal) = teleResult,
                          var dict = teleVal as? [String: Any] else { return }
                    dict["state"] = finalStatus.rawValue
                    self.telemetry = dict
                    self.onTelemetryChanged?()
                }
            }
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
