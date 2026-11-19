using System;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PainelPokeIdle;

internal sealed class StockEntry
{
    public int id { get; set; }
    public string name { get; set; } = "";
    public int qty { get; set; }
    public int price { get; set; }
}

internal sealed class MarketItemOpportunity
{
    public int id { get; set; }
    public string name { get; set; } = "";
    public string category { get; set; } = "";
    public long minGold { get; set; }
    public long avgGold { get; set; }
    public int anuncios { get; set; }
    public int unidades { get; set; }
    public int vendidos7d { get; set; }
    public int discountPct { get; set; }
}

internal sealed class MarketShinyEntry
{
    public string nome { get; set; } = "";
    public int level { get; set; }
    public long preco { get; set; }
    public string moeda { get; set; } = "gold";
    public string dono { get; set; } = "";
    public double nota { get; set; }
    public int iv { get; set; }
}

internal sealed class MarketGlobalSale
{
    public string item { get; set; } = "";
    public bool shiny { get; set; }
    public long valor { get; set; }
    public string moeda { get; set; } = "gold";
    public string vendedor { get; set; } = "";
    public string comprador { get; set; } = "";
    public string quando { get; set; } = "";
}

internal sealed class AccountTelemetry
{
    public string state { get; set; } = "loading";
    public string trainer { get; set; } = "";
    public int trainerLevel { get; set; }
    public long gold { get; set; }
    public long orbs { get; set; }
    public int diamonds { get; set; }
    public string pokemon { get; set; } = "";
    public int pokemonLevel { get; set; }
    public string hunt { get; set; } = "";
    public double xpPokemonH { get; set; }
    public double ouroH { get; set; }
    public double kph { get; set; }
    public double capturasH { get; set; }
    public double shinyH { get; set; }
    public double fragmentoH { get; set; }
    public double chanceShiny { get; set; }
    public string bola { get; set; } = "";
    public bool semParar { get; set; }
    public bool autoPotion { get; set; }
    public bool autoRevive { get; set; }
    public int kills { get; set; }
    public int escapes { get; set; }
    public long xpGain { get; set; }
    public long goldGain { get; set; }
    public double elapsedMin { get; set; }
    public string lastLog { get; set; } = "";
    public string lastAutoBuy { get; set; } = "";
    public StockEntry[] balls { get; set; } = Array.Empty<StockEntry>();
    public StockEntry[] potions { get; set; } = Array.Empty<StockEntry>();
    public StockEntry[] revives { get; set; } = Array.Empty<StockEntry>();
    public MarketItemOpportunity[] hotItems { get; set; } = Array.Empty<MarketItemOpportunity>();
    public MarketItemOpportunity[] dealItems { get; set; } = Array.Empty<MarketItemOpportunity>();
    public MarketShinyEntry[] shinyMarket { get; set; } = Array.Empty<MarketShinyEntry>();
    public MarketGlobalSale[] recentSales { get; set; } = Array.Empty<MarketGlobalSale>();
}

internal sealed class AccountPane : UserControl
{
    private const string GameUrl = "https://pokeidle.io/app";
    private static readonly string Probe = LoadProbe();
    private static readonly string TelemetryProbeBody = LoadTelemetryProbeBody();
    private readonly TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Top, Height = 48, ColumnCount = 4, Padding = new Padding(8, 0, 7, 0) };
    private readonly Label badge = new Label { Width = 30, Height = 24, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleCenter, Font = Appearance.Digits };
    private readonly Button reload = new Button { Text = "↻", Width = 32, Height = 27, Anchor = AnchorStyles.Right, AccessibleName = "Recarregar esta conta" };
    private Appearance palette;
    private string lastState = "loading";
    private readonly StatusBadge status = new StatusBadge { Dock = DockStyle.Fill };
    private readonly Label name = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Timer timer = new Timer { Interval = 2000 };
    private readonly LocalStore store;
    private readonly ExtensionCatalog catalog;
    private readonly int index;
    private readonly Action<string, string> notify;
    private readonly Action extensionsChanged;
    private readonly Recovery recovery = new Recovery();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private WebView2 view;
    private bool started, activeInGrid = true, initializing, reading, navigating, failed, browserExited, challenge, accessPage;
    private ulong navigationId;

    public string ExtensionError { get; private set; } = "";
    public SessionOptions Options => store.Data.Accounts[index];
    public AccountTelemetry Telemetry { get; private set; } = new AccountTelemetry();
    public bool ActiveInGrid
    {
        get => activeInGrid;
        set { activeInGrid = value; Visible = value; }
    }

    public AccountPane(int index, LocalStore store, ExtensionCatalog catalog,
        Action<string, string> notify, Action extensionsChanged)
    {
        this.index = index;
        this.store = store;
        this.catalog = catalog;
        this.notify = notify;
        this.extensionsChanged = extensionsChanged;
        Dock = DockStyle.Fill;
        header.Paint += (_, e) => palette?.PaintHeader(e.Graphics, header.ClientRectangle);
        name.BackColor = status.BackColor = Color.Transparent;
        badge.Text = (index + 1).ToString("00");
        name.Font = Appearance.Heading;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        name.MaximumSize = new Size(150, 0);
        reload.Click += async (_, __) => await LoadGameAsync();
        header.Controls.Add(badge, 0, 0);
        header.Controls.Add(name, 1, 0);
        header.Controls.Add(status, 2, 0);
        header.Controls.Add(reload, 3, 0);
        Controls.Add(header);
        status.Text = "Carregando…";
        ApplyOptions();
        ApplyAppearance(new Appearance(store.Data.Theme));
        timer.Tick += async (_, __) => await PollAsync();
    }

    private static string LoadProbe()
    {
        using var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("EstadoDoJogo.js");
        using var reader = new StreamReader(input);
        return "(() => { const origin='https://pokeidle.io', gamePath='/app';\n" + reader.ReadToEnd() + "\n})()";
    }

    private static string LoadTelemetryProbeBody() => @"(cfg) => {
  try {
    if (!window.__idlePanelObs) {
      const st = { startedAt: Date.now(), kills: 0, escapes: 0, xpGain: 0, goldGain: 0, lastLog: '', seen: new Set(), lastBuyAt: 0 };
      window.__idlePanelObs = st;
      const parseNum = s => Number(String(s || '').replace(/\./g, '').replace(/,/g, '')) || 0;
      const scanLine = text => {
        if (!text) return;
        const clean = text.trim();
        if (!clean || st.seen.has(clean + '_' + st.kills + '_' + st.escapes)) return;
        st.lastLog = clean;
        const low = clean.toLowerCase();
        if (low.includes('derrotado!')) {
          st.kills++;
          const mxp = clean.match(/\+([\d\.]+)\s*xp\s*pokemon/i) || clean.match(/\+([\d\.]+)\s*xp/i);
          if (mxp) st.xpGain += parseNum(mxp[1]);
          const mg = clean.match(/\+([\d\.]+)\s*ouro/i) || clean.match(/\+([\d\.]+)\s*gold/i);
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

        // Estoque de Pokébolas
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

        // Estoque de Poções e Revives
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

        // Auto-Compra via WebSocket e Consulta de Mercado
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
          // Atualiza vitrine de mercado a cada 45s na conta ativa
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

        // Processa dados do Mercado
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
      const hEl = document.querySelector('[class*=""hunt""] h3, [class*=""campo""] header, #campo-topo');
      if (hEl) out.hunt = hEl.textContent.trim().slice(0, 48);
    }
    const hrs = out.elapsedMin / 60;
    if (hrs > 0 && st.kills > 0) {
      if (!out.kph) out.kph = Math.round(st.kills / hrs);
      if (!out.xpPokemonH) out.xpPokemonH = Math.round(st.xpGain / hrs);
      if (!out.ouroH) out.ouroH = Math.round(st.goldGain / hrs);
      if (!out.shinyH) out.shinyH = out.kph * 0.05 * out.chanceShiny;
    }
    return JSON.stringify(out);
  } catch (e) {
    return JSON.stringify({});
  }
}";

    public void ApplyOptions() { name.Text = Options.Name; }

    public void ApplyAppearance(Appearance colors)
    {
        palette = colors;
        BackColor = header.BackColor = colors.Surface;
        header.Invalidate(true);
        name.ForeColor = colors.Ink;
        badge.ForeColor = colors.Accent(index);
        badge.BackColor = colors.Tint(index);
        colors.StyleButton(reload);
        PaintState();
        if (view != null && !browserExited)
        {
            view.DefaultBackgroundColor = colors.Surface;
            if (view.CoreWebView2 != null) ApplyWebAppearance();
        }
    }

    private void ApplyWebAppearance()
    {
        view.CoreWebView2.Profile.PreferredColorScheme = store.Data.Theme switch {
            "light" => CoreWebView2PreferredColorScheme.Light,
            "dark" => CoreWebView2PreferredColorScheme.Dark,
            _ => CoreWebView2PreferredColorScheme.Auto
        };
    }
    private void PaintState()
    {
        status.ForeColor = lastState switch {
            "connected" => palette.Green, "error" or "offline" or "disconnected" => palette.Red,
            "attention" or "login" => palette.Warning, _ => palette.Muted
        };
    }

    public bool IsStarted => started;

    public async Task StartAsync()
    {
        if (started) return;
        started = true;
        timer.Start();
        await LoadGameAsync();
    }

    private async Task LoadGameAsync()
    {
        if (initializing || IsDisposed) return;
        initializing = true;
        try
        {
            if (browserExited || view?.CoreWebView2 == null)
            {
                view?.Dispose();
                var browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = palette.Surface };
                view = browser;
                Controls.Add(browser);
                browser.BringToFront();
                var options = new CoreWebView2EnvironmentOptions
                {
                    AreBrowserExtensionsEnabled = true,
                    AdditionalBrowserArguments = "--disable-background-timer-throttling --disable-backgrounding-occluded-windows --disable-renderer-backgrounding"
                };
                var environment = await CoreWebView2Environment.CreateAsync(null,
                    Path.Combine(store.Root, "Perfis", "Conta-" + (index + 1)), options);
                if (IsDisposed) return;
                await browser.EnsureCoreWebView2Async(environment);
                if (IsDisposed) return;
                browserExited = false;
                var core = browser.CoreWebView2;
                ApplyWebAppearance();
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(@"(() => {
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
          if (!head.includes('""market""') && !head.includes('""shiny.lista""')) return;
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
})();");
                bool gameNavigation = true;
                core.NavigationStarting += (_, e) =>
                {
                    if (browser != view) return;
                    navigationId = e.NavigationId;
                    gameNavigation = Uri.TryCreate(e.Uri, UriKind.Absolute, out var next) &&
                        next.GetLeftPart(UriPartial.Path).TrimEnd('/') == GameUrl;
                    navigating = true;
                    failed = challenge = accessPage = false;
                    ShowState("loading");
                };
                core.WebResourceResponseReceived += (_, e) =>
                {
                    if (e.Request.Uri.TrimEnd('/') == GameUrl && e.Response.Headers.Contains("cf-mitigated") &&
                        string.Equals(e.Response.Headers.GetHeader("cf-mitigated"), "challenge", StringComparison.OrdinalIgnoreCase))
                    {
                        challenge = accessPage = true;
                        failed = false;
                    }
                };
                core.NavigationCompleted += (_, e) =>
                {
                    if (browser != view || e.NavigationId != navigationId) return;
                    navigating = false;
                    if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    accessPage = !gameNavigation || challenge || (e.HttpStatusCode >= 400 && e.HttpStatusCode < 500);
                    failed = !accessPage && (!e.IsSuccess || e.HttpStatusCode >= 500);
                };
                core.ProcessFailed += (_, e) =>
                {
                    if (browser != view) return;
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) browserExited = true;
                    if (browserExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    { failed = true; navigating = false; }
                };
                await SyncExtensionsAsync();
            }
            if (IsDisposed) return;
            failed = false;
            view.CoreWebView2.Navigate(GameUrl);
        }
        catch (Exception e) when (!IsDisposed)
        {
            failed = browserExited = true;
            navigating = false;
            status.Text = "Falha ao abrir · " + e.Message;
        }
        catch (Exception) when (IsDisposed) { }
        finally { initializing = false; }
    }

    public async Task SyncExtensionsAsync()
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed) return;
        try { ExtensionError = await catalog.SyncAsync(index, view.CoreWebView2.Profile); }
        catch (Exception e) { ExtensionError = e.Message; }
        if (!IsDisposed) extensionsChanged();
    }

    public async Task BuyFromShopAsync(string kind, int id, int qty)
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || qty <= 0) return;
        string safeKind = kind == "ball" ? "ball" : "item";
        string script = $"(() => {{ const ws = window.__ipWS; if (ws && ws.readyState === 1) {{ ws.send(JSON.stringify({{ t: 'shop.buy', kind: '{safeKind}', id: {id}, qty: {qty} }})); return true; }} return false; }})()";
        try
        {
            await view.CoreWebView2.ExecuteScriptAsync(script);
            await Task.Delay(350);
            await PollAsync();
        }
        catch { }
    }

    public async Task RefreshMarketAsync()
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed) return;
        const string script = @"(() => {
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
        })()";
        try
        {
            await view.CoreWebView2.ExecuteScriptAsync(script);
            await Task.Delay(500);
            await PollAsync();
        }
        catch { }
    }

    public Task ReloadAsync() => LoadGameAsync();

    private void ShowState(string state)
    {
        recovery.Observe(state, DateTime.UtcNow, Options.AutoReload);
        status.Text = recovery.Text;
        lastState = state;
        Telemetry.state = state;
        PaintState();
        if (recovery.Alert && Options.Alerts) notify(Options.Name, recovery.Text);
    }

    private async Task PollAsync()
    {
        if (IsDisposed || !activeInGrid || reading || initializing || navigating) return;
        reading = true;
        try
        {
            string state;
            if (failed || browserExited) state = NetworkInterface.GetIsNetworkAvailable() ? "error" : "offline";
            else if (accessPage) state = "external";
            else
            {
                var browser = view;
                if (browser?.CoreWebView2 == null) return;
                ulong generation = navigationId;
                string result = await browser.CoreWebView2.ExecuteScriptAsync(Probe);
                if (generation != navigationId || browser != view || IsDisposed || failed) return;
                state = json.Deserialize<string>(result) ?? "loading";
                if (state == "connected")
                {
                    try
                    {
                        var o = Options;
                        string cfgJson = json.Serialize(new {
                            autoBalls = o.AutoBuyBalls, ballId = o.BallId, minBalls = o.MinBalls, buyBallsQty = o.BuyBallsQty,
                            autoPotions = o.AutoBuyPotions, potionId = o.PotionId, minPotions = o.MinPotions, buyPotionsQty = o.BuyPotionsQty,
                            autoRevives = o.AutoBuyRevives, reviveId = o.ReviveId, minRevives = o.MinRevives, buyRevivesQty = o.BuyRevivesQty
                        });
                        string tJson = await browser.CoreWebView2.ExecuteScriptAsync($"({TelemetryProbeBody})({cfgJson})");
                        if (generation == navigationId && browser == view && !IsDisposed)
                        {
                            var raw = json.Deserialize<string>(tJson);
                            if (!string.IsNullOrEmpty(raw))
                            {
                                var parsed = json.Deserialize<AccountTelemetry>(raw);
                                if (parsed != null)
                                {
                                    parsed.state = state;
                                    Telemetry = parsed;
                                    extensionsChanged();
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            ShowState(state);
            if (recovery.Reload) await LoadGameAsync();
        }
        catch (Exception) when (IsDisposed || navigating || browserExited) { }
        catch (Exception) { if (view?.CoreWebView2 == null) failed = true; }
        finally { reading = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
