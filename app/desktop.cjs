const {
  BrowserWindow, Notification, ipcMain, net, powerMonitor, shell,
} = require('electron');
const path = require('node:path');
const { Account } = require('./account.cjs');

const gameAddress = 'https://pokeidle.io/app';

function startDesktop({
  gameUrl = new URL(gameAddress), show = true, onAlert, timings,
} = {}) {
  const window = new BrowserWindow({
    title: 'Painel PokéIdle',
    width: 1400,
    height: 900,
    minWidth: 740,
    minHeight: 520,
    backgroundColor: '#15131c',
    show: false,
    webPreferences: {
      preload: path.join(__dirname, 'panel-preload.cjs'),
      nodeIntegration: false,
      contextIsolation: true,
      sandbox: true,
    },
  });

  let panelReady = false;
  let lastSnapshot;
  const accounts = [];
  const notifications = new Map();

  function publish(force = false) {
    if (!panelReady || window.isDestroyed()) return;
    const now = Date.now();
    const online = net.isOnline();
    const snapshot = accounts.map(account => account.state(now, online));
    const serialized = JSON.stringify(snapshot);
    if (force || lastSnapshot !== serialized) {
      lastSnapshot = serialized;
      window.webContents.send('panel:state', snapshot);
    }
  }

  function showWindow() {
    window.show();
    window.focus();
  }

  function notify(index, reason) {
    if (onAlert) {
      onAlert(index, reason);
      return;
    }

    shell.beep();
    if (!Notification.isSupported()) return;
    const body = {
      login: 'A sessão foi encerrada. Entre novamente no jogo.',
      attention: 'O jogo exibiu um aviso. Confira a conta no painel.',
      offline: 'Sem conexão. O painel vai tentar voltar quando a rede estiver disponível.',
    }[reason] ?? 'A conexão com o jogo caiu. O painel vai tentar recuperá-la.';

    const notification = new Notification({
      title: `PokéIdle · Conta ${index + 1}`,
      body,
      silent: true,
    });
    notifications.get(index)?.close();
    notifications.set(index, notification);
    const release = () => {
      if (notifications.get(index) === notification) notifications.delete(index);
    };
    notification.on('click', showWindow);
    notification.on('close', release);
    notification.on('failed', release);
    notification.show();
  }

  for (let index = 0; index < 2; index += 1) {
    const account = new Account({
      index,
      gameUrl,
      publish,
      alert: reason => notify(index, reason),
      openTerms: () => shell.openExternal('https://pokeidle.io/terms').catch(() => {}),
      overrides: timings,
    });
    accounts.push(account);
    window.contentView.addChildView(account.view);
    account.view.setVisible(false);
  }

  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', event => event.preventDefault());

  function isPanel(event) {
    return event.sender === window.webContents && event.senderFrame === event.sender.mainFrame;
  }

  function panelLayout(event, bounds) {
    if (!isPanel(event) || !Array.isArray(bounds) || bounds.length !== accounts.length) return;
    const [maxWidth, maxHeight] = window.getContentSize();
    for (const [index, rectangle] of bounds.entries()) {
      if (!rectangle) continue;
      const { x, y, width, height } = rectangle;
      if (![x, y, width, height].every(Number.isInteger)) continue;
      if (x < 0 || y < 0 || width <= 0 || height <= 0 ||
          x + width > maxWidth + 1 || y + height > maxHeight + 1) continue;
      accounts[index].view.setBounds(rectangle);
      accounts[index].view.setVisible(true);
    }
    panelReady = true;
    publish(true);
  }

  function reloadAccount(event, index) {
    if (isPanel(event) && Number.isInteger(index)) accounts[index]?.load({ manual: true });
  }

  function observeAccount(event, state) {
    const account = accounts.find(item => item.view.webContents === event.sender);
    if (account && event.senderFrame === event.sender.mainFrame &&
        event.senderFrame?.url.startsWith(gameUrl.origin + '/')) {
      account.observe(state);
    }
  }

  ipcMain.on('panel:layout', panelLayout);
  ipcMain.on('panel:reload', reloadAccount);
  ipcMain.on('game:observation', observeAccount);

  const ticker = setInterval(() => {
    const now = Date.now();
    const online = net.isOnline();
    for (const account of accounts) account.tick(now, online);
    publish();
  }, 1_000);

  const resume = () => {
    for (const account of accounts) account.resume(Date.now());
  };
  powerMonitor.on('resume', resume);

  window.on('closed', () => {
    clearInterval(ticker);
    powerMonitor.off('resume', resume);
    ipcMain.off('panel:layout', panelLayout);
    ipcMain.off('panel:reload', reloadAccount);
    ipcMain.off('game:observation', observeAccount);
    for (const notification of notifications.values()) notification.close();
    for (const account of accounts) {
      const contents = account.view.webContents;
      if (!contents.isDestroyed()) contents.close();
    }
  });

  window.loadFile(path.join(__dirname, 'panel.html')).catch(console.error);
  if (show) window.once('ready-to-show', () => window.show());
  for (const account of accounts) account.load();

  return { window, accounts, show: showWindow };
}

module.exports = { startDesktop };
