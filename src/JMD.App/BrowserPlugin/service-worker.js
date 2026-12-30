const HOST = "com.jmd.browser_audio";
const BROWSER = navigator.userAgent.includes("Edg/") ? "Edge" : "Chrome";
let nativePort;
let flushingQueue = false;
let pendingStateWrite = Promise.resolve();
const pendingAcks = new Map();

// Tab events, checkpoints and acknowledgements share one read/modify/write queue.
// Persist each segment together with its tab's checkpoint so a retry cannot
// create another segment for the same interval with a different requestId.
function updateState(transform) {
  const operation = pendingStateWrite.catch(() => {}).then(async () => {
    const stored = await chrome.storage.local.get(["activeTabs", "pendingAudioSegments"]);
    const state = { activeTabs: stored.activeTabs || {}, pendingAudioSegments: stored.pendingAudioSegments || [] };
    transform(state);
    await chrome.storage.local.set(state);
  });
  pendingStateWrite = operation;
  return operation;
}

function rejectPendingAcks() {
  for (const pending of pendingAcks.values()) {
    clearTimeout(pending.timeout);
    pending.reject(new Error("JMD native host desconectado"));
  }
  pendingAcks.clear();
}

function connect() {
  try {
    if (nativePort) return nativePort;
    const port = chrome.runtime.connectNative(HOST);
    nativePort = port;
    port.onDisconnect.addListener(() => {
      const error = chrome.runtime.lastError;
      if (nativePort === port) {
        nativePort = undefined;
        rejectPendingAcks();
      }
      void error;
    });
    port.onMessage.addListener(message => {
      if (!message || !message.requestId) return;
      const pending = pendingAcks.get(message.requestId);
      if (!pending) return;
      pendingAcks.delete(message.requestId);
      clearTimeout(pending.timeout);
      pending.resolve(message);
    });
    port.postMessage({ operation: "hello", browser: BROWSER });
    return port;
  } catch { nativePort = undefined; return undefined; }
}

function domainFromUrl(url) {
  try {
    const parsed = new URL(url);
    if (parsed.protocol !== "https:" && parsed.protocol !== "http:") return "";
    // Keep meaningful subdomains (music.youtube.com, meet.google.com, etc.).
    return parsed.hostname.toLowerCase().replace(/^www\./, "");
  } catch { return ""; }
}

function sendSegmentAndWait(port, segment) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      pendingAcks.delete(segment.requestId);
      reject(new Error("Tempo esgotado aguardando confirmação do JMD"));
    }, 20000);
    pendingAcks.set(segment.requestId, { resolve, reject, timeout });
    try { port.postMessage(segment); }
    catch (error) {
      clearTimeout(timeout);
      pendingAcks.delete(segment.requestId);
      reject(error);
    }
  });
}

async function flushPendingSegments() {
  if (flushingQueue) return;
  flushingQueue = true;
  try {
    while (true) {
      await pendingStateWrite.catch(() => {});
      const stored = await chrome.storage.local.get("pendingAudioSegments");
      const pending = stored.pendingAudioSegments || [];
      if (pending.length === 0) return;
      const port = connect();
      if (!port) return;
      let acknowledgement;
      try { acknowledgement = await sendSegmentAndWait(port, pending[0]); }
      catch { return; }
      if (!acknowledgement.ok) return;
      await updateState(state => {
        state.pendingAudioSegments = state.pendingAudioSegments.filter(item => item.requestId !== pending[0].requestId);
      });
    }
  } finally {
    flushingQueue = false;
  }
}

function checkpoint(state, tabId, endAt, remove) {
  const item = state.activeTabs[tabId];
  if (!item) return;
  const started = Date.parse(item.lastSentAt || item.startedAt);
  const ended = Date.parse(endAt);
  if (ended > started) {
    state.pendingAudioSegments.push({ requestId: crypto.randomUUID(), operation: "audioSegment", browser: BROWSER,
      site: item.site, startedAt: new Date(started).toISOString(), endedAt: new Date(ended).toISOString() });
    item.lastSentAt = endAt;
  }
  if (remove) delete state.activeTabs[tabId];
}

function updateTab(state, tab, now) {
  if (!tab || !Number.isInteger(tab.id)) return;
  const site = domainFromUrl(tab.url);
  const previous = state.activeTabs[tab.id];
  if (previous && (!tab.audible || !site || previous.site !== site)) checkpoint(state, tab.id, now, true);
  if (tab.audible && site && !state.activeTabs[tab.id]) {
    state.activeTabs[tab.id] = { site, startedAt: now, lastSentAt: now };
  }
}

async function syncTab(tab) {
  const now = new Date().toISOString();
  await updateState(state => updateTab(state, tab, now));
  void flushPendingSegments().catch(reportFailure);
}

async function removeTab(tabId) {
  const now = new Date().toISOString();
  await updateState(state => checkpoint(state, tabId, now, true));
  void flushPendingSegments().catch(reportFailure);
}

async function reconcile(checkpointActive = false, resetActive = false) {
  await chrome.alarms.create("jmd-audio-heartbeat", { periodInMinutes: 1 });
  const tabs = await chrome.tabs.query({});
  const now = new Date().toISOString();
  await updateState(state => {
    if (resetActive) state.activeTabs = {};
    const tabIds = new Set(tabs.map(tab => String(tab.id)));
    for (const id of Object.keys(state.activeTabs)) {
      // A tab can have disappeared while the worker was suspended.
      if (!tabIds.has(id)) {
        const item = state.activeTabs[id];
        checkpoint(state, id, item.lastSentAt || item.startedAt, true);
      }
    }
    for (const tab of tabs) {
      const previous = state.activeTabs[tab.id];
      if (previous && (!tab.audible || previous.site !== domainFromUrl(tab.url))) {
        // A missed event has no reliable stop time. Do not credit the period
        // while the worker/browser was unavailable to a stale site.
        checkpoint(state, tab.id, previous.lastSentAt || previous.startedAt, true);
      }
      updateTab(state, tab, now);
      if (checkpointActive && tab.audible) checkpoint(state, tab.id, now, false);
    }
  });
  void flushPendingSegments().catch(reportFailure);
}

function reportFailure(error) {
  console.warn("JMD: falha ao atualizar o histórico de áudio", error);
}

chrome.tabs.onUpdated.addListener((tabId, changeInfo, tab) => {
  if (Object.hasOwn(changeInfo, "audible") || changeInfo.url) void syncTab(tab).catch(reportFailure);
});
chrome.tabs.onRemoved.addListener(tabId => void removeTab(tabId).catch(reportFailure));
chrome.tabs.onCreated.addListener(tab => { if (tab.audible) void syncTab(tab).catch(reportFailure); });
chrome.alarms.onAlarm.addListener(alarm => {
  if (alarm.name !== "jmd-audio-heartbeat") return;
  const port = connect();
  try { if (port) port.postMessage({ operation: "heartbeat", browser: BROWSER }); }
  catch (error) { reportFailure(error); }
  void reconcile(true).catch(reportFailure);
});
chrome.runtime.onStartup.addListener(() => { void reconcile(false, true).catch(reportFailure); });
chrome.runtime.onInstalled.addListener(() => { void reconcile().catch(reportFailure); });

connect();
void reconcile().catch(reportFailure);
