const { contextBridge, ipcRenderer } = require('electron');

const socketEvent = 'painel-pokeidle:socket';

if (window.top === window && ['https:', 'http:'].includes(location.protocol)) {
  monitorGame();
}

function monitorGame() {
  let socketState = 'initial';
  let lastActivity = 0;

  function visible(id) {
    const element = document.getElementById(id);
    return Boolean(element && element.getClientRects().length &&
      getComputedStyle(element).visibility !== 'hidden');
  }

  function observe() {
    if (socketState === 'blocked' || visible('sessao-tomada') ||
        visible('alerta-conta') || visible('termos-aceite')) {
      return 'attention';
    }
    if (visible('login')) return 'login';
    if (!navigator.onLine) return 'offline';
    if (!visible('app')) {
      return socketState === 'closed' ? 'disconnected' : 'starting';
    }
    if (socketState === 'active' && Date.now() - lastActivity < 60_000) {
      return 'connected';
    }
    return 'disconnected';
  }

  function report() {
    ipcRenderer.send('game:observation', observe());
  }

  window.addEventListener(socketEvent, event => {
    socketState = event.detail;
    if (socketState === 'active') lastActivity = Date.now();
    // Let the game's own handlers update its screen before inspecting it.
    setTimeout(report, 0);
  });
  window.addEventListener('online', report);
  window.addEventListener('offline', report);
  window.addEventListener('DOMContentLoaded', report, { once: true });
  setInterval(report, 2_000);

  // Observe only the lifecycle of the game's same-origin socket. No frames,
  // credentials or game state are read or sent by the desktop app.
  contextBridge.executeInMainWorld({
    func: eventName => {
      let currentSocket;
      function announce(state) {
        window.dispatchEvent(new CustomEvent(eventName, { detail: state }));
      }
      window.WebSocket = new Proxy(window.WebSocket, {
        construct(target, args, newTarget) {
          const socket = Reflect.construct(target, args, newTarget);
          const url = new URL(socket.url);
          const protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
          if (url.protocol !== protocol || url.host !== location.host || url.pathname !== '/') {
            return socket;
          }

          currentSocket = socket;
          let lastAnnouncement = 0;
          announce('opening');
          socket.addEventListener('message', () => {
            const now = Date.now();
            if (socket === currentSocket && now - lastAnnouncement >= 2_000) {
              lastAnnouncement = now;
              announce('active');
            }
          });
          socket.addEventListener('close', event => {
            if (socket === currentSocket) {
              const refused = event.code === 4001 || event.code === 4003;
              announce(refused ? 'blocked' : 'closed');
            }
          });
          return socket;
        },
      });
    },
    args: [socketEvent],
  });
}
