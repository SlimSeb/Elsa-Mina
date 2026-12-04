'use strict';

const DEFAULT_SETTINGS = { serverUrl: 'http://127.0.0.1:7685', enabled: true };
const ORIGINS = browser.runtime.getManifest().host_permissions;

const enabled = document.getElementById('enabled');
const serverUrl = document.getElementById('serverUrl');
const serverStatus = document.getElementById('server');
const permissions = document.getElementById('permissions');

function element(tag, className, text) {
  const node = document.createElement(tag);
  node.className = className;
  node.textContent = text ?? '';
  return node;
}

async function showStatus() {
  const status = await browser.runtime.sendMessage({ type: 'status' });
  if (status.error) {
    serverStatus.className = 'status error';
    serverStatus.textContent = status.error;
    return;
  }
  serverStatus.className = status.loaded ? 'status ok' : 'status error';
  const model = status.loaded ? `${status.model} ready.` : `${status.model} NOT loaded (see the server's log).`;
  const tabs = (status.strategies ?? []).map((strategy) => element('li', strategy.available ? '' : 'off',
    strategy.available ? strategy.label : `${strategy.label}: ${strategy.message}`));
  const list = element('ul', 'tabs');
  list.append(...tabs);
  serverStatus.replaceChildren(document.createTextNode(model), list);
}

async function showPermissions() {
  permissions.hidden = await browser.permissions.contains({ origins: ORIGINS });
}

async function load() {
  const settings = await browser.storage.local.get(DEFAULT_SETTINGS);
  enabled.checked = settings.enabled;
  serverUrl.value = settings.serverUrl;
  await Promise.all([showStatus(), showPermissions()]);
}

enabled.addEventListener('change', () => browser.storage.local.set({ enabled: enabled.checked }));
serverUrl.addEventListener('change', async () => {
  await browser.storage.local.set({ serverUrl: serverUrl.value.trim() || DEFAULT_SETTINGS.serverUrl });
  await showStatus();
});
document.getElementById('grant').addEventListener('click', async () => {
  await browser.permissions.request({ origins: ORIGINS });
  await showPermissions();
  await showStatus();
});

load();
