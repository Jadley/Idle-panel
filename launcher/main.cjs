const { app, dialog, Menu, Notification, screen, shell } = require('electron');
const { existsSync } = require('node:fs');
const path = require('node:path');
const { GameWindow } = require('./watch.cjs');

const name = 'Painel PokéIdle';
const gameUrl = 'https://pokeidle.io/app';
const chromeBinary = 'Google Chrome.app/Contents/MacOS/Google Chrome';
const accounts = new Map();
const notifications = new Map();
let quitting = false;
let closeFinished = false;
let missingChrome = false;

app.setName(name);

function findChrome() {
  const locations = [
    path.join('/Applications', chromeBinary),
    path.join(app.getPath('home'), 'Applications', chromeBinary),
  ];
  return locations.find(existsSync);
}

function showAlert(index, reason) {
  const message = {
    login: 'Entre novamente no PokéIdle.',
    attention: 'O jogo exibiu um aviso. Confira a janela da conta.',
    disconnected: 'A conexão caiu. O Painel vai tentar recarregar a conta se o jogo não voltar.',
    'page-error': 'A página do PokéIdle não carregou. O Painel vai tentar novamente.',
    offline: 'O Chrome ficou sem conexão. A recarga aguarda a volta da rede.',
  }[reason];
  shell.beep();
  if (!Notification.isSupported()) return;

  const notification = new Notification({
    title: name + ' · Conta ' + (index + 1),
    body: message,
    silent: true,
  });
  notifications.get(index)?.close();
  notifications.set(index, notification);
  const release = () => {
    if (notifications.get(index) === notification) notifications.delete(index);
  };
  notification.on('close', release);
  notification.on('failed', release);
  notification.on('click', () => accounts.get(index)?.focus());
  notification.show();
}

function openAccounts() {
  if (quitting) return;
  const executable = findChrome();
  if (!executable) {
    if (missingChrome) return;
    missingChrome = true;
    dialog.showMessageBox({
      type: 'info',
      title: name,
      message: 'O Painel usa o Google Chrome.',
      detail: 'Instale o Chrome na pasta Aplicativos para abrir as duas contas.',
      buttons: ['OK'],
    }).finally(() => { missingChrome = false; });
    return;
  }

  const { x, y, width, height } = screen.getPrimaryDisplay().workArea;
  const half = Math.floor(width / 2);
  for (let index = 0; index < 2; index += 1) {
    const existing = accounts.get(index);
    if (existing) {
      existing.reopen().catch(() => {});
      continue;
    }
    const account = new GameWindow({
      executable,
      profile: path.join(app.getPath('userData'), 'Perfis do Chrome', 'Conta ' + (index + 1)),
      gameUrl,
      bounds: { left: x + (index ? half : 0), top: y, width: index ? width - half : half, height },
      notify: reason => showAlert(index, reason),
      onExit: error => {
        if (accounts.get(index) !== account) return;
        account.stop();
        accounts.delete(index);
        if (error && !quitting) {
          dialog.showErrorBox(name, 'Não foi possível abrir a conta ' + (index + 1) + ' no Chrome.');
        }
      },
    });
    accounts.set(index, account);
  }
}

if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.whenReady().then(() => {
    Menu.setApplicationMenu(Menu.buildFromTemplate([{
      label: name,
      submenu: [
        { label: 'Abrir as duas contas', click: openAccounts },
        { type: 'separator' },
        { role: 'quit', label: 'Sair do Painel' },
      ],
    }]));
    app.on('activate', openAccounts);
    app.on('second-instance', openAccounts);
    openAccounts();
  }).catch(error => {
    dialog.showErrorBox(name, error.message);
    app.exit(1);
  });

  app.on('before-quit', event => {
    if (closeFinished || !accounts.size) return;
    event.preventDefault();
    if (quitting) return;
    quitting = true;
    Promise.allSettled([...accounts.values()].map(account => account.close())).then(() => {
      closeFinished = true;
      app.quit();
    });
  });
}
