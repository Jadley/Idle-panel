// Executado no documento principal, no contexto isolado do WebKit.
if (location.origin !== origin || location.pathname.replace(/\/$/, '') !== gamePath) return 'external';

const visible = id => {
  const element = document.getElementById(id);
  return Boolean(element?.getClientRects().length && getComputedStyle(element).visibility !== 'hidden');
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
