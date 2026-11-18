const { app } = require('electron');
const { startDesktop } = require('./desktop.cjs');

app.setName('Painel PokéIdle');

if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.whenReady().then(() => {
    const desktop = startDesktop();
    app.on('second-instance', () => desktop.show());
    app.on('activate', () => desktop.show());
  }).catch(error => {
    console.error(error);
    app.exit(1);
  });
  app.on('window-all-closed', () => app.quit());
}
