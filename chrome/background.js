const gameUrl = 'https://pokeidle.io/app';
const gameAddress = new URL(gameUrl);
const gamePattern = gameAddress.protocol + '//' + gameAddress.hostname + '/app*';
const retryDelays = [30_000, 60_000, 120_000, 180_000];
const alarmPrefix = 'recarga:';
const tabTasks = new Map();
const statusInfo = {
  login: { label: 'Entre no jogo', badge: '', color: '#6a566e' },
  loading: { label: 'Carregando', badge: '', color: '#6a566e' },
  connected: { label: 'Conectada', badge: 'OK', color: '#267351' },
  offline: { label: 'Sem internet', badge: '!', color: '#a2463d' },
  disconnected: { label: 'Conexão interrompida', badge: '!', color: '#a2463d' },
  'page-error': { label: 'Falha de carregamento', badge: '!', color: '#a2463d' },
  retrying: { label: 'Recarregando', badge: '…', color: '#765790' },
  attention: { label: 'Confira o aviso do jogo', badge: '!', color: '#926126' },
};

function isGame(url) {
  try {
    const target = new URL(url);
    return target.origin === gameAddress.origin && ['/app', '/app/'].includes(target.pathname);
  } catch {
    return false;
  }
}

function inOrder(tabId, action) {
  const task = (tabTasks.get(tabId) ?? Promise.resolve()).catch(() => {}).then(action);
  tabTasks.set(tabId, task);
  return task.finally(() => {
    if (tabTasks.get(tabId) === task) tabTasks.delete(tabId);
  });
}

async function loadState(tabId) {
  const key = String(tabId);
  return (await chrome.storage.session.get(key))[key];
}

async function saveState(tabId, state) {
  await chrome.storage.session.set({ [tabId]: state });
  const info = statusInfo[state.status];
  await Promise.allSettled([
    chrome.action.setBadgeText({ tabId, text: info.badge }),
    chrome.action.setBadgeBackgroundColor({ tabId, color: info.color }),
  ]);
}

async function forget(tabId) {
  await chrome.alarms.clear(alarmPrefix + tabId);
  await chrome.storage.session.remove(String(tabId));
}

async function schedule(tabId, attempts) {
  const name = alarmPrefix + tabId;
  if (!await chrome.alarms.get(name)) {
    const delay = retryDelays[Math.min(attempts, retryDelays.length - 1)];
    await chrome.alarms.create(name, { when: Date.now() + delay });
  }
}

function notify(tabId, message) {
  return chrome.notifications.create('pokeidle:' + tabId, {
    type: 'basic',
    iconUrl: chrome.runtime.getURL('icone.png'),
    title: 'Painel PokéIdle',
    message,
  }).catch(() => {});
}

async function record(tabId, status) {
  const previous = await loadState(tabId);
  if (status === 'loading' && previous?.attempts) return;

  if (status === 'disconnected' || status === 'offline' || status === 'page-error') {
    const attempts = previous?.attempts ?? 0;
    await saveState(tabId, { status, attempts, notified: true });
    if (!previous?.notified) {
      await notify(tabId, status === 'offline' ? 'O Chrome ficou sem conexão.' :
        'O jogo perdeu a conexão. A aba será recarregada se a queda persistir.');
    }
    if (status === 'offline') await chrome.alarms.clear(alarmPrefix + tabId);
    else await schedule(tabId, attempts);
    return;
  }

  await chrome.alarms.clear(alarmPrefix + tabId);
  await saveState(tabId, { status, attempts: 0, notified: false });
  if ((status === 'login' || status === 'attention') &&
      (previous?.status === 'connected' || previous?.notified)) {
    await notify(tabId, status === 'login' ? 'Entre novamente na sua conta do PokéIdle.' :
      'O PokéIdle exibiu um aviso que precisa da sua atenção.');
  }
}

async function retry(tabId) {
  const previous = await loadState(tabId);
  if (!previous) return;
  const tab = await chrome.tabs.get(tabId).catch(() => null);
  if (!tab || !isGame(tab.url)) return forget(tabId);

  const latest = await chrome.tabs.sendMessage(tabId, { type: 'read-status' }).catch(() => null);
  if (latest && latest !== 'disconnected') {
    await record(tabId, latest);
    return;
  }
  if (!latest && previous.status !== 'page-error') return;
  if (!navigator.onLine) return schedule(tabId, previous.attempts);

  await saveState(tabId, { status: 'retrying', attempts: previous.attempts + 1, notified: true });
  try {
    await chrome.tabs.reload(tabId);
  } catch {
    await forget(tabId);
  }
}

chrome.alarms.onAlarm.addListener(alarm => {
  if (!alarm.name.startsWith(alarmPrefix)) return;
  const tabId = Number(alarm.name.slice(alarmPrefix.length));
  inOrder(tabId, () => retry(tabId)).catch(console.error);
});

chrome.webRequest.onErrorOccurred.addListener(details => {
  if (details.tabId < 0 || !isGame(details.url) || details.error === 'net::ERR_ABORTED') return;
  inOrder(details.tabId, async () => {
    const previous = await loadState(details.tabId);
    if (previous?.attempts) await record(details.tabId, 'page-error');
  }).catch(console.error);
}, { urls: [gamePattern], types: ['main_frame'] });

chrome.tabs.onRemoved.addListener(tabId => {
  inOrder(tabId, () => forget(tabId)).catch(console.error);
});

chrome.tabs.onUpdated.addListener((tabId, change) => {
  if (!change.url || isGame(change.url)) return;
  inOrder(tabId, async () => {
    if (!(await loadState(tabId))) return;
    await forget(tabId);
    await chrome.action.setBadgeText({ tabId, text: '' });
  }).catch(console.error);
});

chrome.notifications.onClicked.addListener(id => {
  if (!id.startsWith('pokeidle:')) return;
  const tabId = Number(id.split(':')[1]);
  chrome.tabs.get(tabId).then(async tab => {
    if (!isGame(tab.url)) return;
    await chrome.windows.update(tab.windowId, { focused: true });
    await chrome.tabs.update(tabId, { active: true });
  }).catch(() => {});
});

async function popupAction(message) {
  const tab = await chrome.tabs.get(message.tabId).catch(() => null);
  if (message.type === 'open') {
    const tabs = await chrome.tabs.query({ url: gamePattern });
    const existing = tabs.find(item => isGame(item.url) && item.windowId === tab?.windowId);
    if (existing) await chrome.tabs.update(existing.id, { active: true });
    else await chrome.tabs.create({ url: gameUrl, windowId: tab?.windowId });
    return {};
  }
  if (!isGame(tab?.url)) return { game: false };

  if (message.type === 'position') {
    const { x, y, width, height } = message.bounds;
    if (![x, y, width, height].every(Number.isInteger) || width < 500 || height < 300) {
      return { error: 'A tela precisa ter espaço para duas janelas de pelo menos 500 px.' };
    }
    const window = await chrome.windows.get(tab.windowId);
    if (window.state !== 'normal') await chrome.windows.update(window.id, { state: 'normal' });
    await chrome.windows.update(window.id, { left: x, top: y, width, height });
    return { game: true };
  }
  if (message.type === 'reload') {
    await inOrder(tab.id, async () => {
      await forget(tab.id);
      await chrome.tabs.reload(tab.id);
    });
    return { game: true };
  }

  const saved = await loadState(tab.id);
  const current = await chrome.tabs.sendMessage(tab.id, { type: 'read-status' }).catch(() => null);
  return { game: true, label: statusInfo[saved?.status ?? current]?.label ?? 'Atualize a aba para monitorar' };
}

chrome.runtime.onMessage.addListener((message, sender, respond) => {
  if (message.type === 'status' && sender.frameId === 0 && isGame(sender.url) &&
      Number.isInteger(sender.tab?.id) && Object.hasOwn(statusInfo, message.status)) {
    inOrder(sender.tab.id, () => record(sender.tab.id, message.status)).catch(console.error);
    return;
  }
  if (sender.url !== chrome.runtime.getURL('painel.html')) return;
  popupAction(message).then(respond, error => respond({ error: error.message }));
  return true;
});
