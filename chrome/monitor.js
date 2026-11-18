(() => {
  if (!['/app', '/app/'].includes(location.pathname)) return;

  const game = document.getElementById('app');
  const login = document.getElementById('login');
  const log = document.getElementById('hud-log');
  const notices = ['sessao-tomada', 'alerta-conta', 'termos-aceite']
    .map(id => document.getElementById(id)).filter(Boolean);

  function visible(element) {
    return Boolean(element && !element.hidden && !element.classList.contains('hidden') &&
      element.getClientRects().length);
  }

  function readStatus() {
    if (notices.some(visible)) return 'attention';
    if (visible(login)) return 'login';
    if (!visible(game)) return 'loading';
    if (!navigator.onLine) return 'offline';

    // The game prepends both connection-loss and welcome messages to this log.
    // Inspect only those signals, in newest-first order.
    for (const line of log?.children ?? []) {
      const text = line.textContent.trim().toLowerCase();
      if (/^(conexão perdida|connection lost|conexión perdida)\s*—\s*(reconectando|reconnecting)/.test(text)) {
        return 'disconnected';
      }
      if (/^(bem-vindo|welcome|bienvenido),\s/.test(text)) break;
    }
    return 'connected';
  }

  let lastStatus;
  function report() {
    const status = readStatus();
    if (status === lastStatus) return;
    lastStatus = status;
    chrome.runtime.sendMessage({ type: 'status', status }).catch(() => {});
  }

  const observer = new MutationObserver(report);
  for (const element of [game, login, ...notices].filter(Boolean)) {
    observer.observe(element, { attributes: true, attributeFilter: ['class', 'hidden'] });
  }
  if (log) observer.observe(log, { childList: true });
  window.addEventListener('online', report);
  window.addEventListener('offline', report);
  chrome.runtime.onMessage.addListener((message, _sender, respond) => {
    if (message.type === 'read-status') respond(readStatus());
  });
  report();
})();
