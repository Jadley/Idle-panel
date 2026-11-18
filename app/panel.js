const labels = {
  starting: 'Carregando…',
  connected: 'Conectada',
  login: 'Entre no jogo',
  attention: 'Confira o aviso do jogo',
  offline: 'Sem internet',
  disconnected: 'Conexão interrompida',
  'page-error': 'A página não carregou',
  unresponsive: 'Página sem resposta',
  'external-login': 'Use o login do jogo com e-mail e senha',
};

const cards = [...document.querySelectorAll('.account')].map((element, index) => {
  element.querySelector('button').addEventListener('click', () => window.panel.reload(index));
  return {
    game: element.querySelector('.game'),
    connection: element.querySelector('.connection'),
    status: element.querySelector('.status'),
    retry: element.querySelector('.retry'),
  };
});

window.panel.onState(states => {
  for (const [index, { status, seconds }] of states.entries()) {
    const card = cards[index];
    card.connection.dataset.status = status;
    if (card.status.textContent !== labels[status]) card.status.textContent = labels[status];
    card.retry.textContent = seconds === null ? '' : `· recarga em ${seconds}s`;
  }
});

function resize() {
  const bounds = cards.map(({ game }) => {
    const rect = game.getBoundingClientRect();
    const x = Math.round(rect.left);
    const y = Math.round(rect.top);
    return {
      x, y,
      width: Math.round(rect.right) - x,
      height: Math.round(rect.bottom) - y,
    };
  });
  window.panel.layout(bounds);
}

new ResizeObserver(resize).observe(document.querySelector('main'));
resize();
