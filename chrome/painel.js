async function setup() {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  const request = (type, options = {}) => chrome.runtime.sendMessage({ type, tabId: tab?.id, ...options });
  const status = document.getElementById('status');
  const error = document.getElementById('error');

  function bind(id, action) {
    document.getElementById(id).addEventListener('click', async () => {
      error.hidden = true;
      try {
        const result = await action();
        if (result?.error) {
          error.textContent = result.error;
          error.hidden = false;
          return;
        }
        window.close();
      } catch {
        error.textContent = 'Não foi possível concluir a ação nesta janela.';
        error.hidden = false;
      }
    });
  }

  function position(right) {
    const half = Math.floor(screen.availWidth / 2);
    const left = screen.availLeft ?? 0;
    return request('position', { bounds: {
      x: Math.round(left + (right ? half : 0)),
      y: Math.round(screen.availTop ?? 0),
      width: right ? screen.availWidth - half : half,
      height: screen.availHeight,
    } });
  }

  const summary = await request('summary');
  status.textContent = summary.game ? summary.label : 'Abra o jogo neste perfil do Chrome.';
  document.getElementById('actions').hidden = !summary.game;
  document.getElementById('open').hidden = summary.game;
  bind('left', () => position(false));
  bind('right', () => position(true));
  bind('reload', () => request('reload'));
  bind('open', () => request('open'));
}

setup().catch(() => {
  document.getElementById('status').textContent = 'Não foi possível ler a aba atual.';
});
