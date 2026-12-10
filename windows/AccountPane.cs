using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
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
    public int heal { get; set; }
    public double? costPerHp { get; set; }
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

internal sealed class EchoClickPayload
{
    public string path { get; set; } = "";
    public string tag { get; set; } = "";
    public string text { get; set; } = "";
    public double fx { get; set; } = 0.5;
    public double fy { get; set; } = 0.5;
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
    public int pokemonMaxHp { get; set; }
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
    public string ultraState { get; set; } = "normal";
    public int chosenPotionId { get; set; }
    public bool restockPaused { get; set; }
    public int kills { get; set; }
    public int escapes { get; set; }
    public long xpGain { get; set; }
    public long goldGain { get; set; }
    public double elapsedMin { get; set; }
    public string lastLog { get; set; } = "";
    public string lastAutoBuy { get; set; } = "";
    public string[] restockLog { get; set; } = Array.Empty<string>();
    public StockEntry[] balls { get; set; } = Array.Empty<StockEntry>();
    public StockEntry[] potions { get; set; } = Array.Empty<StockEntry>();
    public StockEntry[] revives { get; set; } = Array.Empty<StockEntry>();
    public MarketItemOpportunity[] hotItems { get; set; } = Array.Empty<MarketItemOpportunity>();
    public MarketItemOpportunity[] dealItems { get; set; } = Array.Empty<MarketItemOpportunity>();
    public MarketShinyEntry[] shinyMarket { get; set; } = Array.Empty<MarketShinyEntry>();
    public MarketGlobalSale[] recentSales { get; set; } = Array.Empty<MarketGlobalSale>();
    public OfficialStreamerInfo[] officialTwitch { get; set; } = Array.Empty<OfficialStreamerInfo>();
    public OfficialStreamerInfo[] officialKick { get; set; } = Array.Empty<OfficialStreamerInfo>();
}

internal sealed class AccountPane : UserControl
{
    private const string GameUrl = "https://pokeidle.io/app";
    private const string OrrePolyfillMjs =
        "export const ORRE_MIN = 13000;\n" +
        "export const ORRE_MAX = 14000;\n" +
        "export const nacionalDeOrre = (pokeId) => (pokeId >= ORRE_MIN && pokeId < ORRE_MAX ? pokeId - ORRE_MIN : null);\n" +
        "export function herdarGolpesOrre(lista) {\n" +
        "  const porId = new Map((lista || []).map((c) => [c.pokeId, c]));\n" +
        "  for (const esp of (lista || [])) {\n" +
        "    const baseId = nacionalDeOrre(esp?.pokeId ?? -1);\n" +
        "    if (baseId == null) continue;\n" +
        "    const base = porId.get(baseId);\n" +
        "    if (Array.isArray(base?.attacks) && (!Array.isArray(esp.attacks) || !esp.attacks.length)) {\n" +
        "      esp.attacks = base.attacks.map((a) => ({ ...a }));\n" +
        "    }\n" +
        "  }\n" +
        "}\n";
    private static readonly string Probe = LoadProbe();
    private static readonly string TelemetryProbeBody = LoadTelemetryProbeBody();
    private static readonly string StartupHookJs = LoadStartupHookJs();

    private readonly TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Top, Height = 48, ColumnCount = 8, Padding = new Padding(8, 0, 7, 0) };
    private readonly Label badge = new Label { Width = 30, Height = 24, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleCenter, Font = Appearance.Digits };
    private readonly Label name = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Label metaChip = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font("Consolas", 8.5f, FontStyle.Regular) };
    private readonly StatusBadge status = new StatusBadge { Dock = DockStyle.Fill };
    private readonly Button muteBtn = new Button { Text = "🔊", Width = 28, Height = 27, Anchor = AnchorStyles.Right, AccessibleName = "Silenciar ou ativar som" };
    private readonly Button powerBtn = new Button { Text = "⏻", Width = 28, Height = 27, Anchor = AnchorStyles.Right, AccessibleName = "Ligar ou desligar conta" };
    private readonly Button focusBtn = new Button { Text = "⛶", Width = 28, Height = 27, Anchor = AnchorStyles.Right, AccessibleName = "Ampliar conta" };
    private readonly Button reload = new Button { Text = "↻", Width = 30, Height = 27, Anchor = AnchorStyles.Right, AccessibleName = "Recarregar esta conta" };
    private readonly ToolTip tip = new ToolTip();

    private Appearance palette;
    private string lastState = "loading";
    private readonly Timer timer = new Timer { Interval = 2000 };
    private readonly LocalStore store;
    private readonly ExtensionCatalog catalog;
    private int index;
    private readonly Action<string, string> notify;
    private readonly Action extensionsChanged;
    private readonly Action<int> requestFocusToggle;
    private readonly Action<OfficialStreamerInfo[], OfficialStreamerInfo[]> onOfficialStreamers;
    private readonly Recovery recovery = new Recovery();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
    private WebView2 view;
    private CoreWebView2Environment environment;
    internal CoreWebView2Environment BrowserEnvironment => IsDisposed || browserExited ? null : environment;
    private DateTime? connectedSince;
    private double appliedZoom = 1.0;
    private bool started, activeInGrid = true, initializing, reading, navigating, failed, browserExited, challenge, accessPage;
    private ulong navigationId;

    public string ExtensionError { get; private set; } = "";
    public int DisplayIndex => index;
    public SessionOptions Options => store.Data.Accounts[index];
    public AccountTelemetry Telemetry { get; private set; } = new AccountTelemetry();
    public bool ActiveInGrid
    {
        get => activeInGrid;
        set { activeInGrid = value; Visible = value; }
    }

    public AccountPane(int index, LocalStore store, ExtensionCatalog catalog,
        Action<string, string> notify, Action extensionsChanged,
        Action<int> requestFocusToggle = null,
        Action<OfficialStreamerInfo[], OfficialStreamerInfo[]> onOfficialStreamers = null)
    {
        this.index = index;
        this.store = store;
        this.catalog = catalog;
        this.notify = notify;
        this.extensionsChanged = extensionsChanged;
        this.requestFocusToggle = requestFocusToggle;
        this.onOfficialStreamers = onOfficialStreamers;
        Dock = DockStyle.Fill;
        header.Paint += (_, e) => palette?.PaintHeader(e.Graphics, header.ClientRectangle);
        name.BackColor = metaChip.BackColor = status.BackColor = Color.Transparent;
        name.Font = Appearance.Heading;

        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 0 badge
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 1 name
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 2 metaChip (gold + uptime)
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // 3 status
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 4 mute
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 5 power
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 6 focus
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // 7 reload

        name.MaximumSize = new Size(135, 0);
        muteBtn.Click += (_, __) => ToggleMute();
        powerBtn.Click += async (_, __) => await SetOffAsync(!Options.Off);
        focusBtn.Click += (_, __) => this.requestFocusToggle?.Invoke(this.index);
        reload.Click += async (_, __) => { if (!Options.Off) await LoadGameAsync(); };

        header.Controls.Add(badge, 0, 0);
        header.Controls.Add(name, 1, 0);
        header.Controls.Add(metaChip, 2, 0);
        header.Controls.Add(status, 3, 0);
        header.Controls.Add(muteBtn, 4, 0);
        header.Controls.Add(powerBtn, 5, 0);
        header.Controls.Add(focusBtn, 6, 0);
        header.Controls.Add(reload, 7, 0);
        Controls.Add(header);

        status.Text = Options.Off ? "Desligada" : "Carregando…";
        UpdateSlotIndex(index);
        ApplyOptions();
        ApplyAppearance(new Appearance(store.Data.Theme));
        timer.Tick += async (_, __) => await PollAsync();
    }

    public void UpdateSlotIndex(int newIndex)
    {
        index = newIndex;
        badge.Text = (index + 1).ToString("00");
        if (palette != null)
        {
            badge.ForeColor = palette.Accent(index);
            badge.BackColor = palette.Tint(index);
        }
        ApplyOptions();
    }

    private static string LoadProbe()
    {
        using var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("EstadoDoJogo.js");
        using var reader = new StreamReader(input);
        return "(() => { const origin='https://pokeidle.io', gamePath='/app';\n" + reader.ReadToEnd() + "\n})()";
    }

    private static string LoadStartupHookJs() => @"(() => {
  if (window.top !== window || window.__ipSocketHook) return;
  window.__ipSocketHook = true;

  // 0. Compatibilidade com extensões (ex.: Auto Hunt) após remoção de /shared/herdar-golpes-orre.mjs no servidor
  try {
    const orreSrc = 'export const ORRE_MIN=13000,ORRE_MAX=14000;export const nacionalDeOrre=id=>id>=13000&&id<14000?id-13000:null;export function herdarGolpesOrre(l){const m=new Map((l||[]).map(c=>[c.pokeId,c]));for(const e of(l||[])){const b=nacionalDeOrre(e?.pokeId??-1);if(b==null)continue;const o=m.get(b);if(Array.isArray(o?.attacks)&&(!Array.isArray(e.attacks)||!e.attacks.length))e.attacks=o.attacks.map(a=>({...a}));}}';
    const orreUrl = 'data:text/javascript;charset=utf-8,' + encodeURIComponent(orreSrc);
    const ensureOrreImportMap = () => {
      const host = document.head || document.documentElement;
      if (!host) return false;
      if (document.getElementById('__ip-orre-map') || document.querySelector('script[type=importmap]')) return true;
      const s = document.createElement('script');
      s.id = '__ip-orre-map';
      s.type = 'importmap';
      s.textContent = JSON.stringify({
        imports: {
          'https://pokeidle.io/shared/herdar-golpes-orre.mjs': orreUrl,
          '/shared/herdar-golpes-orre.mjs': orreUrl
        }
      });
      host.prepend(s);
      return true;
    };
    if (!ensureOrreImportMap()) {
      const mo = new MutationObserver(() => { if (ensureOrreImportMap()) mo.disconnect(); });
      mo.observe(document, { childList: true, subtree: true });
    }
  } catch {}

  // 1. Page Visibility sempre ativa em segundo plano + rAF fallback
  try {
    const proto = Document.prototype;
    const desc = Object.getOwnPropertyDescriptor(proto, 'visibilityState');
    const realState = desc && desc.get ? () => desc.get.call(document) : () => 'visible';
    Object.defineProperty(proto, 'visibilityState', { get: () => 'visible', configurable: true });
    Object.defineProperty(proto, 'hidden', { get: () => false, configurable: true });
    proto.hasFocus = () => true;
    for (const type of ['visibilitychange', 'webkitvisibilitychange', 'pagehide', 'blur']) {
      window.addEventListener(type, e => { if (e.target === window || e.target === document) e.stopImmediatePropagation(); }, true);
      document.addEventListener(type, e => e.stopImmediatePropagation(), true);
    }
    const raf = window.requestAnimationFrame.bind(window);
    const caf = window.cancelAnimationFrame.bind(window);
    window.requestAnimationFrame = cb => realState() !== 'visible' ? setTimeout(() => cb(performance.now()), 16) : raf(cb);
    window.cancelAnimationFrame = id => { clearTimeout(id); caf(id); };
  } catch {}

  // 2. Menos animações (prefers-reduced-motion emulado + reescrita CSS)
  try {
    const REDUCE = /prefers-reduced-motion\s*:\s*reduce/;
    const NO_PREF = /prefers-reduced-motion\s*:\s*no-preference/;
    let reduce = true;
    const origMedia = new WeakMap();
    const nativeMM = window.matchMedia.bind(window);
    window.matchMedia = function(q) {
      const list = nativeMM(q);
      const txt = String(q);
      const wantsRed = REDUCE.test(txt);
      if (!wantsRed && !NO_PREF.test(txt)) return list;
      return new Proxy(list, {
        get(target, prop) {
          if (prop === 'matches') return wantsRed ? (reduce || target.matches) : (!reduce && target.matches);
          const v = Reflect.get(target, prop, target);
          return typeof v === 'function' ? v.bind(target) : v;
        }
      });
    };
    const rewriteRules = rules => {
      for (const rule of rules) {
        if (typeof CSSMediaRule !== 'undefined' && rule instanceof CSSMediaRule) {
          const text = origMedia.has(rule) ? origMedia.get(rule) : rule.media.mediaText;
          if (REDUCE.test(text) || NO_PREF.test(text)) {
            origMedia.set(rule, text);
            const wanted = reduce ? (REDUCE.test(text) ? 'all' : 'not all') : text;
            if (rule.media.mediaText !== wanted) rule.media.mediaText = wanted;
          }
        }
        if (rule.cssRules) rewriteRules(rule.cssRules);
      }
    };
    const applyMotion = () => {
      for (const sheet of document.styleSheets) {
        try { if (sheet.cssRules) rewriteRules(sheet.cssRules); } catch {}
      }
    };
    document.addEventListener('load', e => {
      if (e.target instanceof HTMLLinkElement || e.target instanceof HTMLStyleElement) applyMotion();
    }, true);
    document.addEventListener('DOMContentLoaded', applyMotion);
    addEventListener('load', applyMotion);
    window.__ipMotion = { set(on) { reduce = !!on; applyMotion(); return reduce; }, get: () => reduce };
  } catch {}

  // 3. Eco de cliques com BLINDAGEM ANTI-CRYPTO / SAQUE / ORBS / MARKET / RMT / SENHA
  window.__ipEchoEnabled = false;
  window.__ipEchoQueue = [];
  const BLOCKED_ECHO_RE = /orb|sacar|saque|wallet|carteira|endereco|diamant|rmt|market|mercado|anunciar|vender|troca|trade|transfer|withdraw|deposit|excluir|delete|senha|password|pix|usdt|crypto|metamask|phantom|solana/i;
  const isSensitiveTarget = el => {
    const dlg = el.closest?.('dialog, [role=dialog], .modal, [class*=modal], [id*=modal]');
    if (dlg && BLOCKED_ECHO_RE.test((dlg.innerText || '').slice(0, 600))) return true;
    for (let cur = el; cur && cur !== document.body; cur = cur.parentElement) {
      const idCls = `${cur.id || ''} ${typeof cur.className === 'string' ? cur.className : ''} ${cur.getAttribute?.('data-acao') || ''}`;
      if (BLOCKED_ECHO_RE.test(idCls)) return true;
      if (cur.tagName === 'INPUT' && (cur.type === 'password' || cur.type === 'text' || cur.type === 'number' || cur.type === 'email')) return true;
      if (cur.tagName === 'TEXTAREA') return true;
    }
    return false;
  };
  const textOf = el => String(el.getAttribute?.('aria-label') || el.getAttribute?.('title') || el.innerText || el.value || '').trim().replace(/\s+/g, ' ').slice(0, 80);
  const clickableSel = 'button, a, input[type=checkbox], input[type=radio], select, label, summary, [role=button], [role=tab], [role=menuitem], [onclick]';
  const pathOf = el => {
    const parts = [];
    for (let cur = el; cur && cur !== document.body && cur.parentElement; cur = cur.parentElement) {
      const same = [...cur.parentElement.children].filter(c => c.tagName === cur.tagName);
      parts.unshift(cur.tagName.toLowerCase() + (same.length > 1 ? `:nth-of-type(${same.indexOf(cur) + 1})` : ''));
    }
    return parts.length ? 'body > ' + parts.join(' > ') : 'body';
  };
  addEventListener('click', e => {
    if (!window.__ipEchoEnabled || !e.isTrusted || !(e.target instanceof Element)) return;
    // Fichas abertas a partir de mensagens pertencem à sessão de origem.
    if (e.target.closest('#chat-msgs, #chat-fixada')) return;
    const el = e.target.closest(clickableSel) || e.target;
    if (isSensitiveTarget(el)) return;
    const txt = textOf(el);
    if (BLOCKED_ECHO_RE.test(txt)) return;
    const r = el.getBoundingClientRect();
    window.__ipEchoQueue.push({
      path: pathOf(el), tag: el.tagName.toLowerCase(), text: txt,
      fx: r.width ? (e.clientX - r.left) / r.width : 0.5,
      fy: r.height ? (e.clientY - r.top) / r.height : 0.5
    });
    if (window.__ipEchoQueue.length > 12) window.__ipEchoQueue.shift();
  }, true);

  // 4. Interceptador somente-leitura do WebSocket do próprio jogo (pokeidle.io)
  // NUNCA lê tokens de autenticação nem intercepta pacotes de orbs/carteira.
  window.__ipMarket = {
    items: null, medias: null, shinys: [], sales: [], lastPoll: 0,
    lastAutoBuy: '', restockLog: [], paid: {}, pending: null,
    failures: 0, pauseUntil: 0, nextBuyAt: 0, queueFixAt: 0,
    filling: { balls: false, potions: false, revives: false },
    mirror: null, mirrorAt: 0, maxHpMap: {}, accountSnap: null,
    ballCatalog: [], ours: []
  };

  const OrigWS = window.WebSocket;
  if (typeof OrigWS === 'function') {
    window.WebSocket = new Proxy(OrigWS, {
      construct(target, args, newTarget) {
        const ws = Reflect.construct(target, args, newTarget);
        try {
          const u = new URL(String(args[0]), location.href);
          if (u.host === location.host) {
            window.__ipWS = ws;
            ws.addEventListener('message', ev => {
              if (typeof ev.data !== 'string') return;
              const head = ev.data.slice(0, 80);
              if (!head.includes('""welcome""') && !head.includes('""estado""') && !head.includes('""market""') &&
                  !head.includes('""shiny.lista""') && !head.includes('""erro""') &&
                  !(head.includes('""batalha""') && ev.data.includes('""k"":""compra""'))) return;
              try {
                const m = JSON.parse(ev.data);
                const mk = window.__ipMarket;
                if (m.t === 'welcome') {
                  mk.ballCatalog = Array.isArray(m.catalogoBolas) ? m.catalogoBolas : [];
                  mk.ours = Array.isArray(m.itensNossos) ? m.itensNossos : [];
                  mk.accountSnap = {};
                  mk.maxHpMap = {};
                  if (m.estado) mergeSnap(m.estado, true);
                } else if (m.t === 'estado' && m.estado) {
                  mergeSnap(m.estado, false);
                } else if (m.t === 'batalha') {
                  for (const e of (m.ev || [])) {
                    if (e && e.k === 'compra' && mk.pending && Number(e.qtd) === mk.pending.qty) {
                      const spent = Number(e.gasto) || 0;
                      if (spent > 0) mk.paid[mk.pending.key] = spent / mk.pending.qty;
                      logRestock(`Comprou ${mk.pending.name} ×${mk.pending.qty.toLocaleString('pt-BR')}${spent > 0 ? ` (-${Math.round(spent).toLocaleString('pt-BR')} G)` : ''}`);
                      mk.lastAutoBuy = `+${mk.pending.qty} ${mk.pending.name}`;
                      mk.pending = null;
                      mk.failures = 0;
                    }
                  }
                } else if (m.t === 'erro' && mk.pending && Date.now() - mk.pending.at < 5000) {
                  logRestock(`${mk.pending.name}: recusado (${m.msg || m.chave || 'erro'})`);
                  mk.pending = null;
                  mk.nextBuyAt = Date.now() + 30000;
                  if (++mk.failures >= 3) {
                    mk.failures = 0;
                    mk.pauseUntil = Date.now() + 120000;
                    logRestock('3 falhas seguidas: recompra em pausa por 2 min');
                  }
                } else if (m.t === 'market') {
                  if (m.aba === 'itens') {
                    mk.items = m.resumo || {};
                    if (m.medias) mk.medias = m.medias;
                  } else if (m.aba === 'medias') {
                    mk.medias = m.medias || {};
                  } else if (m.aba === 'historicoGlobal' && Array.isArray(m.linhas)) {
                    mk.sales = m.linhas.slice(0, 12);
                  }
                } else if (m.t === 'shiny.lista' && Array.isArray(m.linhas)) {
                  mk.shinys = m.linhas.slice(0, 12);
                }
              } catch {}
            });
          }
        } catch {}
        return ws;
      }
    });
  }

  function logRestock(txt) {
    const mk = window.__ipMarket;
    mk.restockLog.push(`${new Date().toLocaleTimeString('pt-BR')} ${txt}`);
    if (mk.restockLog.length > 30) mk.restockLog.shift();
  }

  function mergeSnap(st, full) {
    const mk = window.__ipMarket;
    if (full || st.cheio || !mk.accountSnap) { mk.accountSnap = {}; mk.maxHpMap = {}; }
    for (const k of ['gold', 'orbs', 'diamonds', 'balls', 'items', 'automation', 'activeId', 'nick', 'level', 'huntSlug', 'twitch', 'kick']) {
      if (k in st) mk.accountSnap[k] = st[k];
    }
    if (Array.isArray(st.pokemons)) {
      mk.maxHpMap = {};
      for (const p of st.pokemons) mk.maxHpMap[p.id] = Number(p.maxHp) || 0;
    }
    for (const p of (st.pkMud || [])) mk.maxHpMap[p.id] = Number(p.maxHp) || 0;
    for (const id of (st.pkFora || [])) delete mk.maxHpMap[id];
  }
})();";

    private static string LoadTelemetryProbeBody() => @"(cfg) => {
  try {
    if (!window.__idlePanelObs) {
      const st = { startedAt: Date.now(), kills: 0, escapes: 0, xpGain: 0, goldGain: 0, lastLog: '', seen: new Set() };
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
    const mk = (window.__ipMarket ??= {
      items: null, medias: null, shinys: [], sales: [], lastPoll: 0,
      lastAutoBuy: '', restockLog: [], paid: {}, pending: null,
      failures: 0, pauseUntil: 0, nextBuyAt: 0, queueFixAt: 0,
      filling: { balls: false, potions: false, revives: false },
      mirror: null, mirrorAt: 0, maxHpMap: {}, accountSnap: null,
      ballCatalog: [], ours: []
    });

    if (!mk.mirror && Date.now() > mk.mirrorAt) {
      mk.mirrorAt = Date.now() + 30000;
      fetch('/assets/items.json', { cache: 'no-store' })
        .then(r => r.json())
        .then(j => { mk.mirror = (j.items || []).filter(i => i.category === 'heal' || i.category === 'revive'); })
        .catch(() => {});
    }

    const ultraState = document.documentElement.classList.contains('modo-ultra') ? 'ligado'
      : localStorage.getItem('cfg-ultra') === '1' ? 'escolhido' : 'normal';

    const out = {
      trainer: '', trainerLevel: 0, gold: 0, orbs: 0, diamonds: 0,
      pokemon: '', pokemonLevel: 0, pokemonMaxHp: 0, hunt: '',
      xpPokemonH: 0, ouroH: 0, kph: 0, capturasH: 0, shinyH: 0, fragmentoH: 0,
      chanceShiny: 1 / 24000, bola: '', semParar: false, autoPotion: false, autoRevive: false,
      ultraState, chosenPotionId: 0, restockPaused: mk.pauseUntil > Date.now(),
      kills: st.kills, escapes: st.escapes, xpGain: st.xpGain, goldGain: st.goldGain,
      elapsedMin: Math.max(0.1, (Date.now() - st.startedAt) / 60000),
      lastLog: st.lastLog, lastAutoBuy: mk.lastAutoBuy || '',
      restockLog: (mk.restockLog || []).slice(-15),
      balls: [], potions: [], revives: [],
      hotItems: [], dealItems: [], shinyMarket: [], recentSales: [],
      officialTwitch: [], officialKick: []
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
    }

    const eu = window.__ipEstado || mk.accountSnap;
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
        out.pokemonMaxHp = Number(pk.maxHp) || Number(mk.maxHpMap?.[pk.id]) || 0;
      } else if (eu.activeId && mk.maxHpMap?.[eu.activeId]) {
        out.pokemonMaxHp = Number(mk.maxHpMap[eu.activeId]) || 0;
      }

      const hSlug = typeof eu.huntSlug === 'string' ? eu.huntSlug : (typeof eu.hunt === 'string' ? eu.hunt : (eu.hunt?.slug || eu.huntAtual || ''));
      if (hSlug) out.hunt = String(hSlug);

      // Streamers oficiais do jogo (Twitch e Kick)
      const snap = mk.accountSnap || eu;
      if (Array.isArray(snap?.twitch?.oficiais)) {
        out.officialTwitch = snap.twitch.oficiais.map(o => ({
          channel: String(o?.login || ''), name: String(o?.nome || o?.login || ''),
          live: !!o?.aoVivo, active: !!o?.ativo, viewers: Number(o?.espectadores) || 0
        })).filter(x => x.channel);
      }
      if (Array.isArray(snap?.kick?.oficiais)) {
        out.officialKick = snap.kick.oficiais.map(o => ({
          channel: String(o?.slug || ''), name: String(o?.nome || o?.slug || ''),
          live: !!o?.aoVivo, active: !!o?.ativo, viewers: Number(o?.espectadores) || 0
        })).filter(x => x.channel);
      }

      // Catálogo de bolas, poções e revives
      const rawBalls = (w?.catalogoBolas?.length ? w.catalogoBolas : mk.ballCatalog?.length ? mk.ballCatalog : [
        { id: 1, nome: 'Poké Ball', priceGold: 50, compravel: true },
        { id: 2, nome: 'Great Ball', priceGold: 150, compravel: true },
        { id: 3, nome: 'Ultra Ball', priceGold: 400, compravel: true },
        { id: 4, nome: 'Premier Ball', priceGold: 1000, compravel: true }
      ]).filter(b => b.compravel !== false && Number(b.priceGold) > 0);

      out.balls = rawBalls.map(b => ({
        id: Number(b.id),
        name: b.nome || b.name || ('Ball #' + b.id),
        qty: Number(eu.balls?.[b.id]) || 0,
        price: Math.round(mk.paid['b' + b.id] || Number(b.priceGold) || 0)
      }));

      const GOLDEN_POTION = 70070;
      const basePots = mk.mirror && mk.mirror.length ? mk.mirror.filter(i => i.category === 'heal' && i.npcPrice > 0) : [
        { id: 200, name: 'Small Potion', npcPrice: 50, healAmount: 60 },
        { id: 201, name: 'Great Potion', npcPrice: 150, healAmount: 150 },
        { id: 202, name: 'Ultra Potion', npcPrice: 400, healAmount: 400 },
        { id: 203, name: 'Hyper Potion', npcPrice: 800, healAmount: 1000 },
        { id: 204, name: 'Ultimate Potion', npcPrice: 1500, healAmount: 3000 }
      ];
      const allOurs = w?.itensNossos?.length ? w.itensNossos : (mk.ours || []);
      const potMap = new Map();
      for (const i of [...basePots, ...allOurs.filter(x => x?.category === 'heal' && x.npcPrice > 0)]) {
        potMap.set(Number(i.id), {
          id: Number(i.id),
          name: i.name || i.nome || ('Potion #' + i.id),
          qty: Number(eu.items?.[i.id]) || 0,
          price: Math.round(mk.paid[i.id] || Number(i.npcPrice) || 0),
          heal: Number(i.healAmount) || 0,
          healPct: Number(i.healPct) || 0
        });
      }
      const threshold = Math.min(1, Math.max(0.1, Number(eu.automation?.hpLimiar) || 0.3));
      const room = out.pokemonMaxHp > 0 ? Math.max(1, (1 - threshold) * out.pokemonMaxHp) : 0;

      const sortedPots = [...potMap.values()].sort((a, b) => a.price - b.price);
      for (const p of sortedPots) {
        if (room > 0 && p.id !== GOLDEN_POTION) {
          const useful = Math.min(p.healPct > 0 ? p.healPct * out.pokemonMaxHp : p.heal, room);
          p.costPerHp = useful > 0 ? Number((p.price / useful).toFixed(3)) : null;
        } else {
          p.costPerHp = null;
        }
      }
      out.potions = sortedPots;

      const baseRevs = mk.mirror && mk.mirror.length ? mk.mirror.filter(i => i.category === 'revive' && i.npcPrice > 0) : [
        { id: 205, name: 'Revive', npcPrice: 600 },
        { id: 206, name: 'Max Revive', npcPrice: 2500 }
      ];
      out.revives = baseRevs.map(r => ({
        id: Number(r.id),
        name: r.name || ('Revive #' + r.id),
        qty: Number(eu.items?.[r.id]) || 0,
        price: Math.round(mk.paid[r.id] || Number(r.npcPrice) || 0)
      })).sort((a, b) => a.price - b.price);

      // Escolha inteligente de poção (0 = melhor custo-benefício pelo HP ativo)
      let chosenPot = null;
      if (cfg) {
        if (cfg.potionId === GOLDEN_POTION) chosenPot = sortedPots.find(p => p.id === GOLDEN_POTION) || null;
        else if (cfg.potionId > 0) chosenPot = sortedPots.find(p => p.id === cfg.potionId) || null;
        else {
          const candidates = sortedPots.filter(p => p.id !== GOLDEN_POTION && p.costPerHp != null && p.costPerHp > 0);
          chosenPot = candidates.sort((a, b) => a.costPerHp - b.costPerHp || b.heal - a.heal)[0]
                      || sortedPots.filter(p => p.id !== GOLDEN_POTION).slice(-1)[0] || null;
        }
      }
      out.chosenPotionId = chosenPot ? chosenPot.id : 0;

      // Motor de Recompra Inteligente (Histerese below -> keep + Piso de Ouro + Fila PotionFirst)
      const ws = window.__ipWS;
      const now = Date.now();
      if (ws && ws.readyState === 1 && cfg) {
        if (mk.pending) {
          const curQty = mk.pending.kind === 'ball'
            ? (Number(eu.balls?.[mk.pending.id]) || 0)
            : (Number(eu.items?.[mk.pending.id]) || 0);
          if (curQty - mk.pending.startQty >= Math.max(1, mk.pending.qty / 2)) {
            mk.lastAutoBuy = `+${mk.pending.qty} ${mk.pending.name}`;
            mk.restockLog.push(`${new Date().toLocaleTimeString('pt-BR')} Comprou ${mk.pending.name} ×${mk.pending.qty}`);
            mk.pending = null;
            mk.failures = 0;
          } else if (now - mk.pending.at > 15000) {
            mk.pending = null;
          }
        }

        // Fila 1º lugar 'Usar Poções'
        if (cfg.autoPotions && cfg.potionFirst && chosenPot && eu.automation && now >= mk.queueFixAt) {
          const q = Array.isArray(eu.automation.potionIds) ? eu.automation.potionIds : [];
          if (q[0] !== chosenPot.id) {
            mk.queueFixAt = now + 30000;
            const rest = q.length ? q.filter(id => id !== chosenPot.id)
              : sortedPots.filter(p => p.id !== chosenPot.id && p.id !== GOLDEN_POTION).sort((a, b) => b.price - a.price).map(p => p.id);
            ws.send(JSON.stringify({ t: 'auto.set', ...eu.automation, potionIds: [chosenPot.id, ...rest] }));
            mk.restockLog.push(`${new Date().toLocaleTimeString('pt-BR')} ${chosenPot.name} posta em 1º em Usar Poções`);
          }
        }

        if (!mk.pending && now >= mk.nextBuyAt && now >= mk.pauseUntil) {
          const floor = Math.max(0, Number(cfg.goldFloor) || 0);
          const planRule = (slotKey, on, below, keep, currentCount, item, kindStr, paidKey) => {
            if (!on || !item || !(item.price > 0)) { mk.filling[slotKey] = false; return null; }
            const target = Math.max(keep, below);
            if (currentCount >= target) { mk.filling[slotKey] = false; return null; }
            if (!mk.filling[slotKey] && currentCount >= below) return null;
            mk.filling[slotKey] = true;
            const availGold = out.gold - floor;
            const qty = Math.min(9999, target - currentCount, Math.floor(availGold / item.price));
            if (qty < 1) return null;
            return { kind: kindStr, id: item.id, name: item.name, qty, startQty: currentCount, key: paidKey, at: now };
          };

          const potTotal = cfg.potionId === GOLDEN_POTION
            ? (chosenPot ? chosenPot.qty : 0)
            : sortedPots.filter(p => p.id !== GOLDEN_POTION).reduce((s, p) => s + p.qty, 0);
          const revTotal = out.revives.reduce((s, r) => s + r.qty, 0);
          const revItem = out.revives.find(r => r.id === cfg.reviveId) || out.revives[0];
          const ballItem = out.balls.find(b => b.id === cfg.ballId) || out.balls[0];

          const todo = planRule('potions', cfg.autoPotions, cfg.minPotions, cfg.keepPotions, potTotal, chosenPot, 'item', chosenPot?.id)
                    || planRule('revives', cfg.autoRevives, cfg.minRevives, cfg.keepRevives, revTotal, revItem, 'item', revItem?.id)
                    || planRule('balls', cfg.autoBalls, cfg.minBalls, cfg.keepBalls, ballItem ? ballItem.qty : 0, ballItem, 'ball', 'b' + (ballItem?.id || 0));

          if (todo) {
            mk.pending = todo;
            mk.nextBuyAt = now + 4000;
            ws.send(JSON.stringify({ t: 'shop.buy', kind: todo.kind, id: todo.id, qty: todo.qty }));
          }
        }

        // Atualiza vitrine de mercado a cada 45s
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
        const catalog = w?.mercado?.catalogo;
        const ownItems = w?.itensNossos || mk.ours;
        let ranking = mk.marketRanking;
        if (ranking?.items !== mk.items || ranking.medias !== mk.medias ||
            ranking.catalog !== catalog || ranking.ownItems !== ownItems) {
          const nameMap = {};
          const catMap = {};
          for (const ci of (catalog || [])) { nameMap[ci.id] = ci.nome || ci.name; catMap[ci.id] = ci.categoria || ''; }
          for (const ni of (ownItems || [])) { if (!nameMap[ni.id]) nameMap[ni.id] = ni.nome || ni.name; }
          const allItems = [];
          for (const [idStr, info] of Object.entries(mk.items)) {
            const id = Number(idStr);
            if (!info || !info.anuncios) continue;
            const minG = Number(info.minGold) || 0;
            const medG = Number(mk.medias?.[id]?.gold?.media) || 0;
            const vend7d = Number(mk.medias?.[id]?.gold?.unidades) || 0;
            const disc = (minG > 0 && medG > minG) ? Math.round(((medG - minG) / medG) * 100) : 0;
            allItems.push({
              id, name: nameMap[id] || ('Item #' + id), category: catMap[id] || '',
              minGold: minG, avgGold: Math.round(medG),
              anuncios: Number(info.anuncios) || 0, unidades: Number(info.unidades) || 0,
              vendidos7d: vend7d, discountPct: disc
            });
          }
          ranking = mk.marketRanking = {
            items: mk.items, medias: mk.medias, catalog, ownItems,
            hotItems: [...allItems].sort((a, b) => (b.vendidos7d - a.vendidos7d) || (b.anuncios - a.anuncios)).slice(0, 8),
            dealItems: allItems.filter(x => x.discountPct >= 8 && x.minGold > 0).sort((a, b) => b.discountPct - a.discountPct).slice(0, 6)
          };
        }
        out.hotItems = ranking.hotItems;
        out.dealItems = ranking.dealItems;
      }

      if (Array.isArray(mk.shinys) && mk.shinys.length) {
        out.shinyMarket = mk.shinys.filter(s => s && s.anuncio).slice(0, 8).map(s => ({
          nome: s.nome || '—', level: Number(s.level) || 0,
          preco: Number(s.anuncio?.preco) || 0, moeda: s.anuncio?.moeda || 'gold',
          dono: s.dono || '', nota: Number(s.nota) || 0, iv: Number(s.ivTotal ?? s.iv) || 0
        }));
      }

      if (Array.isArray(mk.sales) && mk.sales.length) {
        out.recentSales = mk.sales.filter(l => l && l.tipo !== 'deposito' && l.tipo !== 'saque').slice(0, 8).map(l => ({
          item: l.descricao || '—', shiny: !!(l.ficha && l.ficha.shiny),
          valor: Number(l.bruto) || 0, moeda: l.moeda || 'gold',
          vendedor: l.vendedor || '', comprador: l.comprador || '',
          quando: l.em ? new Date(l.em).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : ''
        }));
      }

      const cat = window.__ipCatalog;
      if (cat && w && pk && pih?.engine?.analisar) {
        const cacheKey = `${pk.id}_${pk.level}_${hSlug}_${Math.floor(Date.now() / 15000)}`;
        if (window.__ipSimKey !== cacheKey) {
          window.__ipSimKey = cacheKey;
          try {
            const hunts = Array.isArray(w.hunts) ? w.hunts : [];
            const atual = hSlug ? hunts.filter(h => h.slug === hSlug || h.nome === hSlug) : [];
            const ctx = {
              mod: cat.mod, especies: cat.especies,
              hunts: atual.length ? atual : hunts, consts: w.consts || {}, eu,
              ritmo: pih.RITMO_DO_JOGO || null,
              mapaVisto: pih.geo?.mapaDaHunt
            };
            const options = { soLiberadas: false };
            const sim = pih.engine.analisar(pk, ctx, options);
            window.__ipSim = atual.length && !sim?.linhas?.length
              ? pih.engine.analisar(pk, { ...ctx, hunts }, options)
              : sim;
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

    public void ApplyOptions()
    {
        name.Text = Options.Name;
        muteBtn.Text = Options.Muted ? "🔇" : "🔊";
        tip.SetToolTip(muteBtn, Options.Muted ? "Ativar som desta conta" : "Silenciar som desta conta");
        tip.SetToolTip(powerBtn, Options.Off ? "Ligar esta conta" : "Desligar esta conta (libera RAM/CPU mantendo login)");
        tip.SetToolTip(focusBtn, store.Data.LayoutMode == "focus" && store.Data.FocusedIndex == index ? "Voltar ao layout anterior" : "Ampliar esta conta");
        tip.SetToolTip(reload, "Recarregar esta conta");
        UpdateMetaChip();
        if (view?.CoreWebView2 != null && !browserExited)
        {
            try { view.CoreWebView2.IsMuted = Options.Muted; } catch { }
        }
    }

    private void UpdateMetaChip()
    {
        if (Options.Off)
        {
            metaChip.Text = "";
            return;
        }
        var parts = new List<string>();
        if (Telemetry.gold > 0)
        {
            string g = Telemetry.gold >= 1_000_000
                ? (Telemetry.gold / 1_000_000.0).ToString("0.0") + "M"
                : Telemetry.gold >= 10_000
                    ? (Telemetry.gold / 1_000.0).ToString("0") + "k"
                    : Telemetry.gold.ToString();
            parts.Add(g + " G");
        }
        if (connectedSince.HasValue)
        {
            int mins = Math.Max(0, (int)(DateTime.UtcNow - connectedSince.Value).TotalMinutes);
            parts.Add(mins >= 60 ? $"{mins / 60}h{mins % 60:00}" : $"{mins}m");
        }
        if (Options.AutoBuyBalls || Options.AutoBuyPotions || Options.AutoBuyRevives)
            parts.Add(Telemetry.restockPaused ? "🛒⏸" : "🛒");
        if (Options.LivesEnabled)
            parts.Add("📺");

        metaChip.Text = parts.Count > 0 ? string.Join(" · ", parts) : "";
    }

    public void ToggleMute()
    {
        Options.Muted = !Options.Muted;
        try { store.Save(); } catch { }
        ApplyOptions();
        extensionsChanged();
    }

    public async Task SetOffAsync(bool off)
    {
        Options.Off = off;
        try { store.Save(); } catch { }
        ApplyOptions();
        if (off)
        {
            connectedSince = null;
            lastState = "off";
            Telemetry.state = "off";
            status.Text = "Desligada";
            PaintState();
            if (view?.CoreWebView2 != null && !browserExited)
            {
                try { view.CoreWebView2.Navigate("about:blank"); } catch { }
            }
        }
        else
        {
            started = true;
            timer.Start();
            await LoadGameAsync();
        }
        extensionsChanged();
    }

    public void ApplyZoom(double zoom)
    {
        appliedZoom = zoom;
        if (view != null && !browserExited && !IsDisposed)
        {
            try { view.ZoomFactor = zoom; } catch { }
        }
    }

    public async Task ApplyReduceMotionAsync(bool reduce)
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off) return;
        try
        {
            string flag = reduce ? "true" : "false";
            await view.CoreWebView2.ExecuteScriptAsync($"window.__ipMotion && window.__ipMotion.set({flag})");
        }
        catch { }
    }

    public async Task ApplyUltraAsync(bool on)
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off) return;
        string flag = on ? "true" : "false";
        string script = $@"(() => {{
          const on = {flag};
          const ultra = () => document.documentElement.classList.contains('modo-ultra');
          if (!on) {{ document.querySelector('#ultra-sair')?.click(); localStorage.setItem('cfg-ultra', '0'); return !ultra(); }}
          if (ultra()) return true;
          const app = document.querySelector('#app');
          if (!app || app.classList.contains('hidden') || localStorage.getItem('cfg-ultra') === '1') {{ localStorage.setItem('cfg-ultra', '1'); return true; }}
          document.querySelector('#btn-config')?.click();
          document.querySelector('#cfg-ultra')?.click();
          return ultra();
        }})()";
        try { await view.CoreWebView2.ExecuteScriptAsync(script); }
        catch { }
    }

    public async Task SetEchoEnabledAsync(bool enabled)
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off) return;
        try
        {
            string flag = enabled ? "true" : "false";
            await view.CoreWebView2.ExecuteScriptAsync($"window.__ipEchoEnabled = {flag}; window.__ipEchoQueue = [];");
        }
        catch { }
    }

    public async Task<EchoClickPayload[]> DrainEchoClicksAsync()
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off || lastState != "connected")
            return Array.Empty<EchoClickPayload>();
        try
        {
            string raw = await view.CoreWebView2.ExecuteScriptAsync(
                "(() => { const q = window.__ipEchoQueue; if (!q || !q.length) return ''; const out = JSON.stringify(q.splice(0)); return out; })()");
            string inner = json.Deserialize<string>(raw);
            if (string.IsNullOrEmpty(inner)) return Array.Empty<EchoClickPayload>();
            return json.Deserialize<EchoClickPayload[]>(inner) ?? Array.Empty<EchoClickPayload>();
        }
        catch { return Array.Empty<EchoClickPayload>(); }
    }

    public async Task ReplayEchoClickAsync(EchoClickPayload click)
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off || click == null) return;
        string clickJson = json.Serialize(click);
        string script = $@"(() => {{
          const m = {clickJson};
          const BLOCKED = /orb|sacar|saque|wallet|carteira|endereco|diamant|rmt|market|mercado|anunciar|vender|troca|trade|transfer|withdraw|deposit|excluir|delete|senha|password|pix|usdt|crypto|metamask|phantom|solana/i;
          if (BLOCKED.test(m.text || '') || BLOCKED.test(m.path || '')) return false;
          const textOf = el => String(el.getAttribute?.('aria-label') || el.getAttribute?.('title') || el.innerText || el.value || '').trim().replace(/\s+/g, ' ').slice(0, 80);
          let el = null;
          try {{ el = document.querySelector(m.path); }} catch {{}}
          if (el && m.text && textOf(el) !== m.text) el = null;
          if (!el && m.text && m.tag) {{
            try {{
              const same = [...document.querySelectorAll(m.tag)].filter(c => textOf(c) === m.text);
              if (same.length === 1) el = same[0];
            }} catch {{}}
          }}
          if (!el || el.closest('#chat-msgs, #chat-fixada')) return false;
          const dlg = el.closest?.('dialog, [role=dialog], .modal, [class*=modal], [id*=modal]');
          if (dlg && BLOCKED.test((dlg.innerText || '').slice(0, 600))) return false;
          for (let cur = el; cur && cur !== document.body; cur = cur.parentElement) {{
            if (BLOCKED.test(`${{cur.id || ''}} ${{typeof cur.className === 'string' ? cur.className : ''}}`)) return false;
          }}
          const r = el.getBoundingClientRect();
          const base = {{ bubbles: true, cancelable: true, composed: true, view: window, button: 0, clientX: r.left + r.width * m.fx, clientY: r.top + r.height * m.fy }};
          const ptr = {{ ...base, pointerId: 1, pointerType: 'mouse', isPrimary: true }};
          el.dispatchEvent(new PointerEvent('pointerdown', {{ ...ptr, buttons: 1 }}));
          el.dispatchEvent(new MouseEvent('mousedown', {{ ...base, buttons: 1 }}));
          el.dispatchEvent(new PointerEvent('pointerup', ptr));
          el.dispatchEvent(new MouseEvent('mouseup', base));
          el.click();
          return true;
        }})()";
        try { await view.CoreWebView2.ExecuteScriptAsync(script); }
        catch { }
    }

    public void ApplyAppearance(Appearance colors)
    {
        palette = colors;
        BackColor = header.BackColor = colors.Surface;
        header.Invalidate(true);
        name.ForeColor = colors.Ink;
        metaChip.ForeColor = colors.Muted;
        badge.ForeColor = colors.Accent(index);
        badge.BackColor = colors.Tint(index);
        colors.StyleButton(muteBtn);
        colors.StyleButton(powerBtn);
        colors.StyleButton(focusBtn);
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
            "connected" => palette.Green,
            "error" or "offline" or "disconnected" => palette.Red,
            "attention" or "login" => palette.Warning,
            _ => palette.Muted
        };
    }

    public bool IsStarted => started;

    public async Task StartAsync()
    {
        if (started) return;
        started = true;
        timer.Start();
        if (Options.Off)
        {
            lastState = "off";
            Telemetry.state = "off";
            status.Text = "Desligada";
            PaintState();
            return;
        }
        await LoadGameAsync();
    }

    private void OpenPopupWindow(CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) ||
            (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps) ||
            environment == null)
        {
            e.Handled = true;
            return;
        }
        var deferral = e.GetDeferral();
        BeginInvoke(new Action(async () =>
        {
            try
            {
                var popupForm = new Form
                {
                    Text = $"{Options.Name} · {target.Host}",
                    Size = new Size(980, 740),
                    StartPosition = FormStartPosition.CenterParent,
                    BackColor = palette?.Rail ?? SystemColors.Window
                };
                var popupView = new WebView2 { Dock = DockStyle.Fill };
                popupForm.Controls.Add(popupView);
                popupForm.Show(FindForm());
                await popupView.EnsureCoreWebView2Async(environment);
                popupView.CoreWebView2.Settings.AreHostObjectsAllowed = false;
                popupView.CoreWebView2.Settings.IsWebMessageEnabled = false;
                popupView.CoreWebView2.DocumentTitleChanged += (_, __) =>
                {
                    if (!popupForm.IsDisposed) popupForm.Text = $"{Options.Name} · {popupView.CoreWebView2.DocumentTitle}";
                };
                popupView.CoreWebView2.WindowCloseRequested += (_, __) =>
                {
                    if (!popupForm.IsDisposed) popupForm.Close();
                };
                e.NewWindow = popupView.CoreWebView2;
                e.Handled = true;
            }
            catch { e.Handled = true; }
            finally { deferral.Complete(); }
        }));
    }

    private async Task LoadGameAsync()
    {
        if (initializing || IsDisposed || Options.Off) return;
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
                    AdditionalBrowserArguments = LivesManager.BrowserArgs
                };
                int slot = Math.Max(1, Options.ProfileSlot);
                environment = await CoreWebView2Environment.CreateAsync(null,
                    Path.Combine(store.Root, "Perfis", "Conta-" + slot), options);
                if (IsDisposed) return;
                await browser.EnsureCoreWebView2Async(environment);
                if (IsDisposed) return;
                browserExited = false;
                browser.ZoomFactor = appliedZoom;
                var core = browser.CoreWebView2;
                core.IsMuted = Options.Muted;
                ApplyWebAppearance();
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(StartupHookJs);
                core.NewWindowRequested += (_, e) => OpenPopupWindow(e);
                core.AddWebResourceRequestedFilter("https://pokeidle.io/shared/herdar-golpes-orre.mjs*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (_, e) =>
                {
                    if (e.Request.Uri.StartsWith("https://pokeidle.io/shared/herdar-golpes-orre.mjs", StringComparison.OrdinalIgnoreCase) && environment != null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(OrrePolyfillMjs);
                        e.Response = environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                            "Content-Type: application/javascript; charset=utf-8\r\nAccess-Control-Allow-Origin: https://pokeidle.io");
                    }
                };

                bool gameNavigation = true;
                core.NavigationStarting += (_, e) =>
                {
                    if (browser != view || Options.Off) return;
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
                core.NavigationCompleted += async (_, e) =>
                {
                    if (browser != view || e.NavigationId != navigationId || Options.Off) return;
                    navigating = false;
                    if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    accessPage = !gameNavigation || challenge || (e.HttpStatusCode >= 400 && e.HttpStatusCode < 500);
                    failed = !accessPage && (!e.IsSuccess || e.HttpStatusCode >= 500);
                    if (!failed && !accessPage)
                    {
                        await ApplyReduceMotionAsync(store.Data.ReduceMotion);
                        if (store.Data.Ultra) await ApplyUltraAsync(true);
                    }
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
            if (IsDisposed || Options.Off) return;
            failed = false;
            connectedSince = null;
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
        int slotIdx = Math.Max(0, Math.Min(Preferences.MaxAccounts - 1, Options.ProfileSlot - 1));
        try { ExtensionError = await catalog.SyncAsync(slotIdx, view.CoreWebView2.Profile); }
        catch (Exception e) { ExtensionError = e.Message; }
        if (!IsDisposed) extensionsChanged();
    }

    public async Task BuyFromShopAsync(string kind, int id, int qty)
    {
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off || qty <= 0) return;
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
        if (view?.CoreWebView2 == null || browserExited || IsDisposed || Options.Off) return;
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

    public Task ReloadAsync() => Options.Off ? Task.CompletedTask : LoadGameAsync();

    private void ShowState(string state)
    {
        if (Options.Off)
        {
            status.Text = "Desligada";
            lastState = "off";
            Telemetry.state = "off";
            PaintState();
            return;
        }
        if (state == "connected" && !connectedSince.HasValue) connectedSince = DateTime.UtcNow;
        else if (state != "connected") connectedSince = null;

        recovery.Observe(state, DateTime.UtcNow, Options.AutoReload);
        status.Text = recovery.Text;
        lastState = state;
        Telemetry.state = state;
        UpdateMetaChip();
        PaintState();
        if (recovery.Alert && Options.Alerts) notify(Options.Name, recovery.Text);
    }

    private async Task PollAsync()
    {
        if (IsDisposed || !activeInGrid || Options.Off || reading || initializing || navigating) return;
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
                        string cfgJson = json.Serialize(new
                        {
                            autoBalls = o.AutoBuyBalls,
                            ballId = o.BallId,
                            minBalls = o.MinBalls,
                            keepBalls = Math.Max(o.MinBalls, o.KeepBalls),
                            autoPotions = o.AutoBuyPotions,
                            potionId = o.PotionId,
                            minPotions = o.MinPotions,
                            keepPotions = Math.Max(o.MinPotions, o.KeepPotions),
                            potionFirst = o.PotionFirst,
                            autoRevives = o.AutoBuyRevives,
                            reviveId = o.ReviveId,
                            minRevives = o.MinRevives,
                            keepRevives = Math.Max(o.MinRevives, o.KeepRevives),
                            goldFloor = o.GoldFloor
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
                                    if ((parsed.officialTwitch != null && parsed.officialTwitch.Length > 0) ||
                                        (parsed.officialKick != null && parsed.officialKick.Length > 0))
                                    {
                                        onOfficialStreamers?.Invoke(parsed.officialTwitch, parsed.officialKick);
                                    }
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
        if (disposing)
        {
            timer.Dispose();
            tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
