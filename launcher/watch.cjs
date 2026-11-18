const { Chrome } = require('./chrome.cjs');
const { mkdirSync } = require('node:fs');

const reloadDelays = [30_000, 60_000, 120_000, 180_000];

// Reads visible game state from the top-level page. The Cloudflare frame,
// cookies and form values are outside this observer.
function observeGame(origin) {
  if (location.protocol === 'chrome-error:') return 'page-error';
  if (location.origin !== origin || !['/app', '/app/'].includes(location.pathname)) return 'outside';
  const visible = id => {
    const element = document.getElementById(id);
    return Boolean(element?.getClientRects().length);
  };
  if (['sessao-tomada', 'alerta-conta', 'termos-aceite'].some(visible)) return 'attention';
  if (visible('login')) return 'login';
  if (!visible('app')) return 'loading';
  if (!navigator.onLine) return 'offline';

  for (const line of document.getElementById('hud-log')?.children ?? []) {
    const text = line.textContent.trim().toLowerCase();
    if (/^(conexão perdida|connection lost|conexión perdida)\s*—\s*(reconectando|reconnecting)/.test(text)) {
      return 'disconnected';
    }
    if (/^(bem-vindo|welcome|bienvenido),\s/.test(text)) break;
  }
  return 'connected';
}

class GameWindow {
  constructor({ executable, profile, gameUrl, bounds, notify, onExit, now = Date.now }) {
    this.game = new URL(gameUrl);
    this.bounds = bounds;
    this.notify = notify;
    this.now = now;
    this.resetOutage();
    mkdirSync(profile, { recursive: true, mode: 0o700 });
    this.chrome = new Chrome(executable, profile, this.game.href, bounds);
    this.chrome.child.once('error', onExit);
    this.chrome.child.once('exit', (code, signal) => {
      onExit(code && !signal ? new Error('O Chrome fechou ao abrir a janela.') : undefined);
    });
    this.timer = setInterval(() => this.update(), 2_500);
  }

  resetOutage() {
    this.attempts = 0;
    this.retryAt = null;
    this.alerted = false;
  }

  isGame(url) {
    try {
      const target = new URL(url);
      return target.origin === this.game.origin && ['/app', '/app/'].includes(target.pathname);
    } catch {
      return false;
    }
  }

  async findPage() {
    const { targetInfos } = await this.chrome.send('Target.getTargets');
    const target = targetInfos.find(item => item.type === 'page' && item.targetId === this.targetId);
    return target ?? targetInfos.find(item => item.type === 'page' && this.isGame(item.url));
  }

  async connect(target) {
    if (target.targetId === this.targetId && this.sessionId) return;
    if (this.sessionId) {
      await this.chrome.send('Target.detachFromTarget', { sessionId: this.sessionId }).catch(() => {});
    }
    this.targetId = target.targetId;
    this.sessionId = null;
    const { sessionId } = await this.chrome.send('Target.attachToTarget', { targetId: this.targetId, flatten: true });
    this.sessionId = sessionId;
    this.hasPlayed = false;
    this.resetOutage();

    const { windowId, bounds } = await this.chrome.send('Browser.getWindowForTarget', {
      targetId: this.targetId,
    });
    if (bounds.windowState !== 'normal') {
      await this.chrome.send('Browser.setWindowBounds', { windowId, bounds: { windowState: 'normal' } });
    }
    if (this.bounds.width >= 500) {
      await this.chrome.send('Browser.setWindowBounds', { windowId, bounds: this.bounds });
    }
  }

  async observe() {
    const { result } = await this.chrome.send('Runtime.evaluate', {
      expression: '(' + observeGame.toString() + ')(' + JSON.stringify(this.game.origin) + ')',
      returnByValue: true,
    }, this.sessionId);
    return result?.value;
  }

  async update() {
    if (this.updating || this.chrome.ended || this.closing) return;
    this.updating = true;
    try {
      const target = await this.findPage();
      if (!target || this.closing) return;
      await this.connect(target);
      if (!this.isGame(target.url) || this.closing) return;
      const status = await this.observe();
      if (!this.closing) await this.record(status);
    } catch {
      // Navigation and closing a Chrome tab can invalidate the current CDP session.
      // The next pass starts from the target list again.
    } finally {
      this.updating = false;
    }
  }

  async record(status) {
    if (status === 'connected') {
      this.hasPlayed = true;
      this.resetOutage();
      return;
    }
    if (!this.hasPlayed) return;
    if (status === 'login' || status === 'attention') {
      this.notify(status);
      this.hasPlayed = false;
      this.resetOutage();
      return;
    }
    if (!['offline', 'disconnected', 'page-error'].includes(status)) return;
    if (!this.alerted) {
      this.notify(status);
      this.alerted = true;
    }
    if (status === 'offline') {
      this.retryAt = null;
      return;
    }
    const now = this.now();
    const delay = reloadDelays[Math.min(this.attempts, reloadDelays.length - 1)];
    this.retryAt ??= now + delay;
    if (now < this.retryAt || this.closing) return;
    const latest = await this.observe();
    if (['disconnected', 'page-error'].includes(latest) && !this.closing) {
      this.retryAt = null;
      this.attempts += 1;
      await this.chrome.send('Page.reload', {}, this.sessionId);
    }
  }

  focus() {
    if (this.targetId) return this.chrome.send('Target.activateTarget', { targetId: this.targetId }).catch(() => {});
  }

  async reopen() {
    if (this.reopening || !this.targetId || this.closing) return;
    this.reopening = true;
    try {
      const target = await this.findPage();
      if (target) {
        await this.chrome.send('Target.activateTarget', { targetId: target.targetId });
      } else {
        await this.chrome.send('Target.createTarget', { url: this.game.href, newWindow: true });
      }
    } finally {
      this.reopening = false;
    }
  }

  close() {
    this.stop();
    return this.chrome.close();
  }

  stop() {
    this.closing = true;
    clearInterval(this.timer);
  }
}

module.exports = { GameWindow };
