const { session, WebContentsView } = require('electron');
const path = require('node:path');

const observations = new Set([
  'starting', 'connected', 'disconnected', 'login', 'attention', 'offline',
]);

const timings = {
  alertAfter: 8_000,
  loadTimeout: 120_000,
  heartbeatTimeout: 18_000,
  retryDelays: [30_000, 60_000, 120_000, 180_000],
  retryStagger: 3_000,
};

class Account {
  constructor({ index, gameUrl, publish, alert, openTerms, overrides }) {
    this.index = index;
    this.gameUrl = gameUrl;
    this.publish = publish;
    this.alert = alert;
    this.timing = { ...timings, ...overrides };

    const browserSession = session.fromPartition(`persist:pokeidle-conta-${index + 1}`);
    browserSession.setPermissionCheckHandler(() => false);
    browserSession.setPermissionRequestHandler((_contents, _permission, callback) => callback(false));
    browserSession.on('will-download', event => event.preventDefault());

    this.view = new WebContentsView({
      webPreferences: {
        session: browserSession,
        preload: path.join(__dirname, 'game-preload.cjs'),
        backgroundThrottling: false,
        nodeIntegration: false,
        contextIsolation: true,
        sandbox: true,
      },
    });
    this.view.setBackgroundColor('#111521');

    const contents = this.view.webContents;
    contents.setWindowOpenHandler(({ url }) => {
      if (url === 'https://pokeidle.io/terms') openTerms();
      return { action: 'deny' };
    });
    const restrictNavigation = event => {
      try {
        if (new URL(event.url).origin === this.gameUrl.origin) return;
      } catch {
        // Reject invalid URLs as well.
      }
      event.preventDefault();
      this.record('external-login');
    };
    contents.on('will-navigate', restrictNavigation);
    contents.on('will-redirect', event => {
      if (event.isMainFrame) restrictNavigation(event);
    });
    contents.on('did-start-navigation', event => {
      if (event.isMainFrame && !event.isSameDocument) this.beginLoad();
    });
    contents.on('did-fail-load', (_event, errorCode, _description, _url, isMainFrame) => {
      if (isMainFrame && errorCode !== -3 && this.status !== 'external-login') {
        this.record('page-error');
      }
    });
    contents.on('did-navigate', (_event, _url, httpStatus) => {
      if (httpStatus >= 400) this.record('page-error');
    });
    contents.on('render-process-gone', () => this.record('page-error'));
    contents.on('unresponsive', () => this.record('unresponsive'));

    this.attempt = 0;
    this.outageSince = null;
    this.alerted = false;
    this.hasConnected = false;
    this.beginLoad();
  }

  beginLoad() {
    this.status = 'starting';
    this.loadStarted = Date.now();
    this.lastHeartbeat = null;
    this.retryAt = null;
    this.publish();
  }

  load({ manual = false } = {}) {
    if (manual) this.resetRecovery();
    this.beginLoad();
    // Navigate to the game entry point even after a failed redirect or a crash.
    this.view.webContents.loadURL(this.gameUrl.href).catch(() => {});
  }

  resetRecovery() {
    this.attempt = 0;
    this.outageSince = null;
    this.alerted = false;
    this.retryAt = null;
  }

  observe(state) {
    if (!observations.has(state) || this.status === 'external-login') return;
    this.lastHeartbeat = Date.now();
    this.record(state);
  }

  record(state) {
    if (state === 'starting' && this.status === 'page-error') return;
    if (state === 'connected') {
      this.hasConnected = true;
      this.resetRecovery();
    } else if (state === 'login' || state === 'attention' || state === 'external-login') {
      if (this.hasConnected && this.status !== state && state !== 'external-login' && !this.alerted) {
        this.alert(state);
      }
      this.hasConnected = false;
      this.resetRecovery();
    }
    if (this.status !== state) {
      this.status = state;
      this.publish();
    }
  }

  tick(now, online) {
    if (['login', 'attention', 'external-login'].includes(this.status)) return;
    if (this.status === 'starting' && now - this.loadStarted >= this.timing.loadTimeout) {
      this.record('page-error');
    } else if (this.lastHeartbeat !== null && ['starting', 'connected'].includes(this.status) &&
        now - this.lastHeartbeat >= this.timing.heartbeatTimeout) {
      this.record('unresponsive');
    }
    if (online && ['starting', 'connected'].includes(this.status)) return;

    this.outageSince ??= now;
    if (!this.alerted && now - this.outageSince >= this.timing.alertAfter) {
      this.alert(online ? this.status : 'offline');
      this.alerted = true;
    }

    const delayIndex = Math.min(this.attempt, this.timing.retryDelays.length - 1);
    this.retryAt ??= now + this.timing.retryDelays[delayIndex] + this.index * this.timing.retryStagger;
    if (online && now >= this.retryAt) {
      this.attempt += 1;
      this.load();
    }
  }

  resume(now) {
    if (this.lastHeartbeat !== null) this.lastHeartbeat = now;
    if (this.status === 'starting') this.loadStarted = now;
  }

  state(now, online) {
    const recoverable = ['starting', 'connected', 'disconnected', 'offline', 'page-error', 'unresponsive'];
    const status = !online && recoverable.includes(this.status) ? 'offline' : this.status;
    return {
      status,
      seconds: online && this.retryAt !== null
        ? Math.max(0, Math.ceil((this.retryAt - now) / 1_000))
        : null,
    };
  }
}

module.exports = { Account };
