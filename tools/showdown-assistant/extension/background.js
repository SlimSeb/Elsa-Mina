// Talks to the local assistant server for content.js and the popup: the extension's host permissions let it
// reach 127.0.0.1, which a page's content script could not.
'use strict';

const DEFAULT_SETTINGS = { serverUrl: 'http://127.0.0.1:7685', enabled: true };
const FRAMES_TIMEOUT_MS = 10000;
// The searches give up on the server after the time their status gives (10 s by default, more with a longer
// --MctsMilliseconds): the extension waits a little longer for their answer
const ANALYSIS_TIMEOUT_MS = 15000;
const ANALYSIS_MARGIN_MS = 5000;
const STATUS_TIMEOUT_MS = 3000;

async function serverUrl() {
  const { serverUrl: url } = await browser.storage.local.get({ serverUrl: DEFAULT_SETTINGS.serverUrl });
  return url.replace(/\/+$/, '');
}

async function call(method, path, body, timeoutMs) {
  const url = `${await serverUrl()}${path}`;
  try {
    const response = await fetch(url, {
      method,
      headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(timeoutMs),
    });
    if (!response.ok) {
      return { error: `The server answered ${response.status} ${await response.text()}` };
    }
    return response.status === 204 ? {} : await response.json();
  } catch (error) {
    return { error: `No server at ${url.split('/').slice(0, 3).join('/')} (${error.name})`, offline: true };
  }
}

function analysisTimeout(timeoutSeconds) {
  return typeof timeoutSeconds === 'number'
    ? Math.max(ANALYSIS_TIMEOUT_MS, timeoutSeconds * 1000 + ANALYSIS_MARGIN_MS)
    : ANALYSIS_TIMEOUT_MS;
}

function battlePath(roomId) {
  return `/battles/${encodeURIComponent(roomId)}`;
}

browser.runtime.onMessage.addListener((message) => {
  switch (message?.type) {
    case 'frames':
      return call('POST', `${battlePath(message.roomId)}/frames`,
        { frames: message.frames, reset: message.reset }, FRAMES_TIMEOUT_MS);
    case 'analysis':
      return call('POST', `${battlePath(message.roomId)}/analysis`,
        { rqid: message.rqid, strategy: message.strategy }, analysisTimeout(message.timeoutSeconds));
    case 'status':
      return call('GET', '/status', undefined, STATUS_TIMEOUT_MS);
    default:
      return undefined;
  }
});

browser.runtime.onInstalled.addListener(async () => {
  const stored = await browser.storage.local.get(DEFAULT_SETTINGS);
  await browser.storage.local.set(stored);
});
