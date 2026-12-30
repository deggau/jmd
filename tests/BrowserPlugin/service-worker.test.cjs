const { test } = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { randomUUID } = require("node:crypto");
const vm = require("node:vm");
const source = readFileSync(join(__dirname, "../../src/JMD.App/BrowserPlugin/service-worker.js"), "utf8");

function event() {
  const listeners = [];
  return { addListener: callback => listeners.push(callback), emit: (...args) => listeners.forEach(callback => callback(...args)) };
}

async function createWorker(initialState = {}, browser = "Chrome") {
  const state = structuredClone(initialState);
  const writes = [], messages = [], ports = [], timers = new Map(), warnings = [];
  let tabs = [], acknowledgement = true, now = Date.parse("2026-12-30T12:00:00Z");
  const chrome = {
    storage: { local: {
      async get(keys) {
        const result = {};
        for (const key of typeof keys === "string" ? [keys] : keys) result[key] = state[key];
        return structuredClone(result);
      },
      async set(values) { writes.push(structuredClone(values)); Object.assign(state, structuredClone(values)); }
    } },
    runtime: {
      onStartup: event(), onInstalled: event(),
      connectNative(host) {
        assert.equal(host, "com.jmd.browser_audio");
        const port = {
          onDisconnect: event(), onMessage: event(),
          postMessage(message) {
            messages.push(structuredClone(message));
            if (message.operation !== "audioSegment") return;
            queueMicrotask(() => {
              if (acknowledgement === "disconnect") port.onDisconnect.emit();
              else port.onMessage.emit({ requestId: message.requestId, ok: acknowledgement });
            });
          }
        };
        ports.push(port);
        return port;
      }
    },
    tabs: { onUpdated: event(), onRemoved: event(), onCreated: event(), async query() { return structuredClone(tabs); } },
    alarms: { onAlarm: event(), async create() {} }
  };
  class Clock extends Date {
    constructor(...args) { super(...(args.length ? args : [now])); }
    static now() { return now; }
  }
  const context = vm.createContext({ chrome, navigator: { userAgent: browser === "Edge" ? "Edg/123" : "Chrome/123" },
    Date: Clock, URL, crypto: { randomUUID },
    console: { warn: (...args) => warnings.push(args) },
    setTimeout(callback) { const id = randomUUID(); timers.set(id, callback); return id; },
    clearTimeout(id) { timers.delete(id); }
  });
  vm.runInContext(source + "\nglobalThis.api = { syncTab, removeTab, reconcile, flushPendingSegments, domainFromUrl };", context);
  async function settle() { for (let i = 0; i < 25; i++) await new Promise(resolve => setImmediate(resolve)); }
  await settle();
  return { state, writes, messages, ports, timers, warnings, chrome, api: context.api, settle,
    advance(seconds) { now += seconds * 1000; },
    setTabs(values) { tabs = structuredClone(values); },
    acknowledge(value) { acknowledgement = value; },
    segments() { return messages.filter(message => message.operation === "audioSegment"); }
  };
}

const audibleTab = (id, url) => ({ id, url, audible: true });

test("simultaneous tabs retain their own sites and persist checkpoints with the queued segments", async () => {
  const worker = await createWorker();
  const tabs = [audibleTab(1, "https://music.youtube.com/watch?v=private"), audibleTab(2, "https://meet.google.com/room")];
  await Promise.all(tabs.map(tab => worker.api.syncTab(tab)));
  worker.setTabs(tabs);
  worker.advance(60);
  worker.chrome.alarms.onAlarm.emit({ name: "jmd-audio-heartbeat" });
  await worker.settle();
  assert.deepEqual(worker.segments().map(segment => segment.site).sort(), ["meet.google.com", "music.youtube.com"]);
  assert.equal(worker.state.pendingAudioSegments.length, 0);
  assert.equal(Object.keys(worker.state.activeTabs).length, 2);
  for (const snapshot of worker.writes) {
    for (const segment of snapshot.pendingAudioSegments || []) {
      const active = Object.values(snapshot.activeTabs).find(tab => tab.site === segment.site);
      if (active) assert.equal(active.lastSentAt, segment.endedAt);
      assert.ok(!segment.site.includes("private"));
    }
  }
  assert.equal(worker.timers.size, 0);
});

test("audible navigation closes the old site and a pause closes the new site", async () => {
  const worker = await createWorker();
  await worker.api.syncTab(audibleTab(1, "https://music.youtube.com/first"));
  worker.advance(12);
  worker.chrome.tabs.onUpdated.emit(1, { url: "https://meet.google.com/next" }, audibleTab(1, "https://meet.google.com/next"));
  await worker.settle();
  worker.advance(8);
  worker.chrome.tabs.onUpdated.emit(1, { audible: false }, { id: 1, url: "https://meet.google.com/next", audible: false });
  await worker.settle();
  const segments = worker.segments();
  assert.deepEqual(segments.map(segment => segment.site), ["music.youtube.com", "meet.google.com"]);
  assert.equal(segments[0].endedAt, segments[1].startedAt);
  assert.equal(Date.parse(segments[1].endedAt) - Date.parse(segments[1].startedAt), 8000);
  assert.deepEqual(worker.state.activeTabs, {});
});

test("failed acknowledgement retains the request and retry uses the same id", async () => {
  const worker = await createWorker();
  worker.acknowledge(false);
  await worker.api.syncTab(audibleTab(1, "https://example.com"));
  worker.advance(10);
  await worker.api.removeTab(1);
  await worker.settle();
  const pending = worker.state.pendingAudioSegments[0];
  assert.equal(worker.state.pendingAudioSegments.length, 1);
  worker.acknowledge(true);
  await worker.api.flushPendingSegments();
  assert.deepEqual(worker.segments().map(segment => segment.requestId), [pending.requestId, pending.requestId]);
  assert.equal(worker.state.pendingAudioSegments.length, 0);
});

test("disconnect preserves the queue and reconnect resends without losing tab state", async () => {
  const worker = await createWorker();
  worker.acknowledge("disconnect");
  await worker.api.syncTab(audibleTab(1, "https://example.com"));
  worker.advance(10);
  worker.setTabs([audibleTab(1, "https://example.com")]);
  await worker.api.reconcile(true);
  await worker.settle();
  const requestId = worker.state.pendingAudioSegments[0].requestId;
  worker.acknowledge(true);
  await worker.api.flushPendingSegments();
  assert.equal(worker.ports.length, 2);
  assert.equal(worker.segments().at(-1).requestId, requestId);
  assert.equal(worker.state.activeTabs[1].lastSentAt, worker.segments().at(-1).endedAt);
  assert.equal(worker.state.pendingAudioSegments.length, 0);
});

test("worker restart replays durable segments with their existing identifiers", async () => {
  const pending = { requestId: "durable-request", operation: "audioSegment", browser: "Chrome", site: "example.com",
    startedAt: "2026-12-30T11:59:00Z", endedAt: "2026-12-30T12:00:00Z" };
  const worker = await createWorker({ pendingAudioSegments: [pending] });
  assert.deepEqual(worker.segments(), [pending]);
  assert.equal(worker.state.pendingAudioSegments.length, 0);
});

test("concurrent pause events do not overwrite another tab's queued segment", async () => {
  const worker = await createWorker();
  worker.acknowledge(false);
  await Promise.all([worker.api.syncTab(audibleTab(1, "https://first.example.com")), worker.api.syncTab(audibleTab(2, "https://second.example.com"))]);
  worker.advance(15);
  await Promise.all([worker.api.removeTab(1), worker.api.removeTab(2)]);
  await worker.settle();
  assert.equal(worker.state.pendingAudioSegments.length, 2);
  assert.deepEqual(worker.state.activeTabs, {});
  assert.deepEqual(worker.state.pendingAudioSegments.map(segment => segment.site).sort(), ["first.example.com", "second.example.com"]);
});

test("domain identification preserves subdomains and excludes non-web URLs", async () => {
  const worker = await createWorker({}, "Edge");
  assert.equal(worker.api.domainFromUrl("https://www.example.com/path?q=secret"), "example.com");
  assert.equal(worker.api.domainFromUrl("https://chat.google.com/"), "chat.google.com");
  assert.equal(worker.api.domainFromUrl("file:///private/local.html"), "");
  assert.equal(worker.api.domainFromUrl("chrome://extensions"), "");
  assert.equal(worker.api.domainFromUrl("not a url"), "");
  await worker.api.syncTab(audibleTab(1, "https://chat.google.com/"));
  worker.advance(5);
  await worker.api.removeTab(1);
  await worker.settle();
  assert.equal(worker.segments()[0].browser, "Edge");
});

test("a stale closed tab after worker restart does not credit browser downtime", async () => {
  const worker = await createWorker({ activeTabs: { 1: { site: "example.com", startedAt: "2026-12-29T12:00:00Z", lastSentAt: "2026-12-29T12:01:00Z" } } });
  assert.deepEqual(worker.state.activeTabs, {});
  assert.equal(worker.segments().length, 0);
});

test("browser startup resets active checkpoints but preserves undelivered segments", async () => {
  const worker = await createWorker();
  worker.acknowledge(false);
  await worker.api.syncTab(audibleTab(1, "https://example.com"));
  worker.advance(20);
  await worker.api.removeTab(1);
  await worker.settle();
  const requestId = worker.state.pendingAudioSegments[0].requestId;
  worker.advance(3600);
  worker.setTabs([audibleTab(2, "https://meet.google.com")]);
  worker.chrome.runtime.onStartup.emit();
  await worker.settle();
  assert.equal(worker.state.pendingAudioSegments.length, 1);
  assert.equal(worker.state.pendingAudioSegments[0].requestId, requestId);
  assert.equal(worker.state.activeTabs[2].site, "meet.google.com");
  assert.equal(worker.state.activeTabs[2].lastSentAt, "2026-12-30T13:00:20.000Z");
});
