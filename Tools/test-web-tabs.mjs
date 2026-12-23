// Run the WebGL template and Unity bridge in separate JS realms without a browser profile.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const source = path => readFileSync(new URL("../Assets/" + path, import.meta.url), "utf8");
const plugin = source("Holdem/Plugins/WebGL/Room.jslib");
const html = source("WebGLTemplates/Practice/index.html");
const boot = html.match(/function roomTabSession\(\)\s*\{[\s\S]+?return tab;\s*\}/)?.[0];
assert.ok(boot, "missing WebGL tab bootstrap");

const primary = "ws://example.invalid:80/ws", other = "ws://example.invalid:18763/ws";
const alice = "A".repeat(96), bob = "B".repeat(96), elsewhere = "C".repeat(96);
const seat = token => primary + "|123456|" + token.repeat(64);

class Socket {
  constructor(url) { this.url = new URL(url).href; }
  readyState = 1;
  send() {}
  close() { this.readyState = 3; }
  welcome(digit, fields = {}) {
    const packet = {Protocol:6, Type:"welcome", Code:"123456", Token:digit.repeat(64), ...fields};
    this.onmessage({data:JSON.stringify(packet)});
  }
}

// A reload keeps the same session storage. Duplicating a tab copies its contents
// once, and window.open can additionally supply a reference to the original page.
function page(storage = new Map(), type = "navigate", opener = null) {
  const window = new EventTarget(), document = new EventTarget(), api = {}, Module = {};
  const sessionStorage = {
    getItem: key => storage.get(key) ?? null,
    setItem: (key, value) => storage.set(key, String(value)),
    removeItem: key => storage.delete(key)
  };
  const performance = { now: () => 1, getEntriesByType: name => name === "navigation" ? [{type}] : [] };
  Object.assign(window, {sessionStorage, performance, opener});
  const context = {
    window, document, sessionStorage, performance, Module,
    WebSocket: Socket, setInterval: () => 1, clearInterval: () => {},
    LibraryManager: {library:api}, mergeInto: Object.assign,
    // Return the converted string through a stand-in for the Unity output buffer.
    UTF8ToString: text => text, lengthBytesUTF8: Buffer.byteLength, _malloc: () => ({}),
    stringToUTF8: (text, ptr) => { ptr.value = text; }
  };
  Module.holdemTab = runInNewContext("(" + boot + ")()", context);
  runInNewContext(plugin, context);
  return {
    window, document, api,
    guest: (url = primary) => api.HoldemQuickGuest(url)?.value ?? "",
    resume: () => api.HoldemRestoreRoom()?.value ?? "",
    connect(op) {
      api.HoldemConnect(primary, JSON.stringify({Protocol:6, Op:op, Code:"123456"}));
      const ws = Module.pokerLink.ws;
      ws.onopen();
      return ws;
    },
    copy: (withOpener = false) => page(new Map(storage), "navigate", withOpener ? window : null),
    reload() {
      window.dispatchEvent(new Event("pagehide"));
      return page(storage, "reload");
    }
  };
}

function empty(tab) {
  assert.equal(tab.guest(), "");
  assert.equal(tab.guest(other), "");
  assert.equal(tab.resume(), "");
}

let a = page();
empty(a);
a.api.HoldemStoreQuickGuest(primary, alice);
a.api.HoldemStoreQuickGuest(other, elsewhere);
// Both welcomes can arrive before Unity drains a single message. The second
// token belongs to the actual seat, and must retain the original URL spelling.
const watch = a.connect("quickWatch");
watch.welcome("0");
assert.equal(a.resume(), seat("0"));
a.api.HoldemSend(JSON.stringify({Protocol:6, Op:"quickSit", BuyIn:600}));
watch.welcome("1");
watch.welcome("5", {Protocol:5});
watch.welcome("5", {Code:"1234567"});
watch.welcome("5", {Token:"bad"});
assert.equal(a.resume(), seat("1"));
// Switching tabs or cancelling a reload must leave the original seat private.
a.document.hidden = true;
a.document.dispatchEvent(new Event("visibilitychange"));
a.window.dispatchEvent(new Event("beforeunload", {cancelable:true}));
empty(page());
empty(a.copy());
let b = a.copy(true);
empty(b);
b.api.HoldemStoreQuickGuest(primary, bob);
b.connect("quickSit").welcome("2");

for (const [first, second, nextA, nextB] of [["1", "2", "3", "4"], ["3", "4", "5", "6"]]) {
  a = a.reload();
  b = b.reload();
  assert.equal(a.guest(), alice);
  assert.equal(a.guest(other), elsewhere);
  assert.equal(a.resume(), seat(first));
  assert.equal(b.guest(), bob);
  assert.equal(b.guest(other), "");
  assert.equal(b.resume(), seat(second));
  empty(a.copy());
  a.connect("resume").welcome(nextA);
  b.connect("resume").welcome(nextB);
}
a.api.HoldemDisconnect(1, 6);
a.api.HoldemForgetRoom();
a = a.reload();
assert.equal(a.resume(), "");
assert.equal(a.guest(), alice);
assert.equal(b.resume(), seat("6"));
// A cached page resuming without a new JS realm must consume the handoff too.
b.window.dispatchEvent(new Event("pagehide"));
b.window.dispatchEvent(Object.assign(new Event("pageshow"), {persisted:true}));
empty(b.copy());
assert.equal(b.reload().resume(), seat("6"));
console.log("PASS independent tab guests, copies, repeated reloads, token rotation and explicit leave");

// Only refreshing an existing pre-upgrade page may consume its old seat token.
const old = new Map([["holdem.resume.v2", seat("4")]]);
empty(page(new Map(old)));
const upgraded = page(old, "reload");
assert.equal(upgraded.resume(), seat("4"));
assert.equal(upgraded.guest(), "");
empty(upgraded.copy());
assert.equal(upgraded.reload().resume(), seat("4"));

// A blocked storage API must not prevent the directory and seat request sharing a guest.
const blocked = page(null);
blocked.api.HoldemStoreQuickGuest(primary, bob);
assert.equal(blocked.guest(), bob);
assert.equal(blocked.guest(other), "");
empty(blocked.reload());
console.log("PASS pre-upgrade reload and in-memory guest with unavailable session storage");
