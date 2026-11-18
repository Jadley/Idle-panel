const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const http = require('node:http');
const { app } = require('electron');
const { startDesktop } = require('../app/desktop.cjs');

const [profile, portString, phase] = process.argv.slice(2);
const port = Number(portString);
const origin = `http://127.0.0.1:${port}`;
app.setPath('userData', profile);
const alerts = [];
const connections = new Map();
const page = `<!doctype html><meta charset="utf-8"><title>PokéIdle de teste</title>
<div id="login" hidden>Login</div>
<div id="app" hidden>Jogo</div>
<div id="sessao-tomada" hidden>Aviso do jogo</div>
<script>
const id = localStorage.getItem('fixture-account');
if (!id) {
  document.querySelector('#login').hidden = false;
} else {
  document.querySelector('#app').hidden = false;
  new WebSocket('ws://' + location.host);
}
</script>`;

const server = http.createServer((_request, response) => {
  response.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
  response.end(page);
});
server.on('upgrade', (request, socket) => {
  const key = request.headers['sec-websocket-key'];
  const accept = createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
  socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + accept + '\r\n\r\n');
  const account = request.headers.cookie?.split('=')[1];
  const list = connections.get(account) ?? [];
  list.push(socket);
  connections.set(account, list);
  const send = () => socket.write(Buffer.from([0x81, 0x01, 0x30]));
  send();
  const pulse = setInterval(send, 500);
  socket.on('close', () => clearInterval(pulse));
  socket.on('error', () => socket.destroy());
});

async function until(predicate, label, timeout = 12_000) {
  const started = Date.now();
  while (Date.now() - started < timeout) {
    if (await predicate()) return;
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error('Tempo esgotado: ' + label);
}

async function run() {
  await app.whenReady();
  await new Promise((resolve, reject) => server.once('error', reject).listen(port, '127.0.0.1', resolve));
  const { window, accounts } = startDesktop({
    gameUrl: new URL('/app', origin),
    show: false,
    onAlert: (index, reason) => alerts.push([index, reason]),
    timings: { alertAfter: 400, retryDelays: [2_800], retryStagger: 0 },
  });
  const [left, right] = accounts;
  const contents = account => account.view.webContents;
  const both = state => accounts.every(account => account.status === state);

  await until(() => accounts.every(account => account.view.getBounds().width > 300), 'dois painéis posicionados');
  assert.ok(left.view.getBounds().x + left.view.getBounds().width < right.view.getBounds().x);
  assert.notEqual(contents(left).session, contents(right).session);

  if (phase === 'seed') {
    await until(() => both('login'), 'duas sessões sem login');
    await contents(left).executeJavaScript("localStorage.setItem('fixture-account','left'); document.cookie = 'fixture=left; max-age=86400; Path=/'");
    assert.equal(await contents(right).executeJavaScript("localStorage.getItem('fixture-account')"), null);
    assert.equal(await contents(right).executeJavaScript('document.cookie'), '');
    await contents(right).executeJavaScript("localStorage.setItem('fixture-account','right'); document.cookie = 'fixture=right; max-age=86400; Path=/'");
    await Promise.all(accounts.map(account => contents(account).session.cookies.flushStore()));
    for (const account of accounts) contents(account).session.flushStorageData();
    console.log('Isolamento de cookies e armazenamento validado.');
  } else {
    await until(() => both('connected'), 'conexões após reiniciar o app');
    assert.deepEqual(await Promise.all(accounts.map(account =>
      contents(account).executeJavaScript("[localStorage.getItem('fixture-account'), document.cookie]")
    )), [['left', 'fixture=left'], ['right', 'fixture=right']]);

    connections.get('left')[0].destroy();
    await until(() => left.status === 'disconnected', 'queda detectada');
    await until(() => connections.get('left').length === 2 && both('connected'), 'recarga e retorno');
    assert.deepEqual(alerts, [[0, 'disconnected']]);
    assert.equal(connections.get('right').length, 1);

    connections.get('left')[1].end(Buffer.from([0x88, 0x02, 0x0f, 0xa1]));
    const blockTime = Date.now();
    await until(() => left.status === 'attention', 'sessão tomada tratada como aviso');
    await until(() => Date.now() - blockTime > 3_500, 'janela maior que o intervalo de retry');
    assert.equal(connections.get('left').length, 2);
    assert.deepEqual(alerts, [[0, 'disconnected'], [0, 'attention']]);

    await window.webContents.executeJavaScript("document.querySelectorAll('button')[0].click()");
    await until(() => both('connected') && connections.get('left').length === 3, 'recarga manual isolada');
    assert.equal(connections.get('right').length, 1);
    console.log('Persistência, queda, alerta, recarga automática e manual e aviso de sessão validados.');
  }

  window.close();
  for (const sockets of connections.values()) for (const socket of sockets) socket.destroy();
  server.close();
  app.quit();
}

run().catch(error => {
  console.error(error);
  app.exit(1);
});
