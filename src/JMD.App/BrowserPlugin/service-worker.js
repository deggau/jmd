const HOST = "com.jmd.browser_audio";
const BROWSER = navigator.userAgent.includes("Edg/") ? "Edge" : "Chrome";
let nativePort;

function connect() {
  try {
    if (nativePort) return nativePort;
    nativePort = chrome.runtime.connectNative(HOST);
    const port = nativePort;
    port.onDisconnect.addListener(() => {
      const error = chrome.runtime.lastError;
      if (nativePort === port) nativePort = undefined;
      if (error) console.error(`JMD native host desconectado: ${error.message}`);
    });
    port.postMessage({ operation: "hello", browser: BROWSER });
    return nativePort;
  } catch { nativePort = undefined; return undefined; }
}

function domainFromUrl(url) {
  try {
    const host = new URL(url).hostname.toLowerCase().replace(/^www\./, "");
    const labels = host.split(".").filter(Boolean);
    if (labels.length < 3) return host;
    const twoLabelSuffixes = new Set(["co.uk", "org.uk", "com.br", "net.br", "com.au", "co.jp", "co.nz", "com.mx"]);
    const suffix = labels.slice(-2).join(".");
    return twoLabelSuffixes.has(suffix) ? labels.slice(-3).join(".") : suffix;
  } catch { return ""; }
}

async function readActive() {
  return (await chrome.storage.local.get("activeTabs")).activeTabs || {};
}

async function writeActive(active) {
  await chrome.storage.local.set({ activeTabs: active });
}

async function begin(tab) {
  if (!tab || !Number.isInteger(tab.id) || !tab.url) return;
  const site = domainFromUrl(tab.url);
  if (!site) return;
  const active = await readActive();
  if (!active[tab.id]) {
    active[tab.id] = { site, startedAt: new Date().toISOString(), lastSentAt: new Date().toISOString() };
    await writeActive(active);
  }
}

async function sendSegment(tabId, endAt, remove) {
  const active = await readActive();
  const item = active[tabId];
  if (!item) return;
  const started = Date.parse(item.lastSentAt || item.startedAt);
  const ended = Date.parse(endAt);
  if (ended > started) {
    const port = connect();
    if (port) port.postMessage({ operation: "audioSegment", browser: BROWSER, site: item.site,
      startedAt: new Date(started).toISOString(), endedAt: new Date(ended).toISOString() });
  }
  if (remove) delete active[tabId]; else item.lastSentAt = endAt;
  await writeActive(active);
}

async function syncTab(tab) {
  if (!tab || !Number.isInteger(tab.id)) return;
  if (tab.audible) await begin(tab);
  else await sendSegment(tab.id, new Date().toISOString(), true);
}

chrome.tabs.onUpdated.addListener((tabId, changeInfo, tab) => {
  if (Object.hasOwn(changeInfo, "audible")) void syncTab(tab);
  else if (changeInfo.url) void refreshSite(tabId, changeInfo.url);
});
chrome.tabs.onRemoved.addListener(tabId => void sendSegment(tabId, new Date().toISOString(), true));
chrome.tabs.onCreated.addListener(tab => { if (tab.audible) void begin(tab); });
chrome.alarms.onAlarm.addListener(async alarm => {
  if (alarm.name !== "jmd-audio-heartbeat") return;
  const port = connect();
  if (port) port.postMessage({ operation: "heartbeat", browser: BROWSER });
  const active = await readActive();
  for (const id of Object.keys(active)) await sendSegment(Number(id), new Date().toISOString(), false);
  const tabs = await chrome.tabs.query({ audible: true });
  for (const tab of tabs) await begin(tab);
});
chrome.runtime.onStartup.addListener(async () => { await chrome.storage.local.set({ activeTabs: {} }); await reconcile(); });
chrome.runtime.onInstalled.addListener(() => { chrome.alarms.create("jmd-audio-heartbeat", { periodInMinutes: 1 }); void reconcile(); });

async function refreshSite(tabId, url) {
  const site = domainFromUrl(url);
  const active = await readActive();
  if (active[tabId] && site && active[tabId].site !== site) {
    await sendSegment(tabId, new Date().toISOString(), false);
    const refreshed = await readActive();
    if (refreshed[tabId]) { refreshed[tabId].site = site; await writeActive(refreshed); }
  }
}

async function reconcile() {
  chrome.alarms.create("jmd-audio-heartbeat", { periodInMinutes: 1 });
  const tabs = await chrome.tabs.query({ audible: true });
  for (const tab of tabs) await begin(tab);
}

connect();
void reconcile();
