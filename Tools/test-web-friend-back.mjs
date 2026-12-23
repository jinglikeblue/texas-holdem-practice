// Exercise the actual WebGL back bridge with asynchronous, tab-local history.
// No profile, server, storage, room credentials or network connection is used.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

const html = readFileSync(new URL('../Assets/WebGLTemplates/Practice/index.html', import.meta.url), 'utf8');
const bridge = html.match(/function friendDialogBack\(back\)[\s\S]*?\n    \}\);/)?.[0];
assert(bridge && html.includes('holdemInstance = await createUnityInstance('));

// Build an isolated copy of the real bridge to catch field-mode mismatches.
const plugin = readFileSync(new URL('../Assets/Holdem/Plugins/WebGL/Room.jslib', import.meta.url), 'utf8');
const api = {}, calls = [];
runInNewContext(plugin, {
  window: {holdemFriendBack: open => calls.push(open)}, Module:{},
  LibraryManager:{library:api}, mergeInto:Object.assign
});
for (let mode = 0; mode <= 6; mode++) api.HoldemKeepFields(mode);
assert.deepEqual(calls, [false, true, false, true, true, false, false]);

function client(initial = null) {
  const window = new EventTarget(), location = { hash:'' };
  const entries = [initial];
  let index = 0, pending = false, calls = 0, denied = false;
  const history = {
    get state() { return entries[index]; },
    pushState(state, title, url) {
      if (denied) throw new Error('History disabled');
      assert.equal(url, undefined);
      assert.deepEqual(JSON.parse(JSON.stringify(state)), {holdemFriendDialog:true});
      entries.splice(++index, Infinity, state);
    },
    back() {
      if (denied) throw new Error('History disabled');
      assert(!pending && index > 0, 'Duplicate back or unexpected page exit');
      pending = true;
    }
  };
  const notify = () => window.dispatchEvent(new Event('popstate'));
  const player = {
    SendMessage(...args) {
      assert.deepEqual(args, ['Practice', 'RoomFieldChanged', 'back|']);
      calls++;
    }
  };
  const sync = runInNewContext(bridge + '\nholdemInstance = player; window.holdemFriendBack;',
    { window, history, location, player });
  return {
    sync, history,
    get calls() { return calls; },
    get depth() { return index; },
    get pending() { return pending; },
    deny(value) { denied = value; },
    complete() { assert(pending); pending = false; index--; notify(); },
    gesture() { history.back(); this.complete(); },
    forward() { assert(index + 1 < entries.length); index++; notify(); },
    invite(hash) {
      location.hash = hash;
      entries.splice(++index, Infinity, null);
      notify();
      assert.equal(location.hash, hash);
      location.hash = ''; // The invitation bridge consumes the fragment.
    }
  };
}

const app = client({other:true});
app.sync(false);
app.sync(true);
for (let i = 0; i < 30; i++) app.sync(1);
assert.equal(app.depth, 1, 'Redrawing must not add history');
app.gesture();
assert.equal(app.calls, 1);
app.sync(true); // Friend list returned to manual entry.
app.gesture();
app.sync(false);
assert.equal(app.calls, 2);
assert.equal(app.depth, 0);
assert.equal(app.history.state.other, true);
assert(!app.pending);

app.sync(true);
app.sync(false);
app.sync(false);
app.sync(true); // Rapid reopen before the programmatic pop arrives.
app.complete();
assert.equal(app.calls, 2);
assert.equal(app.depth, 1);
app.sync(false);
app.complete();
app.forward();
app.sync(false);
assert(!app.pending);
const reload = client(app.history.state);
reload.sync(false);
assert(!reload.pending);
reload.sync(true);
reload.gesture();
assert.equal(reload.calls, 1);
app.gesture();
assert.equal(app.calls, 2);
console.log('PASS friend dialog Back, two-stage list, redraw, rapid reopen, Forward and reload');

for (const hash of ['#/room/123456/example', '#/table/123456']) {
  const next = client();
  next.sync(true);
  next.invite(hash);
  next.sync(false);
  assert.equal(next.calls, 0);
  assert(!next.pending);
  next.gesture();
  assert.equal(next.calls, 0);
}
const restricted = client();
restricted.deny(true);
restricted.sync(true);
restricted.sync(false);
restricted.deny(false);
restricted.sync(true);
restricted.deny(true);
restricted.sync(false);
assert.equal(restricted.calls, 0);
console.log('PASS fragment navigation and history restrictions do not dispatch stray Back actions');

// Shrinking only the visual viewport (mobile Safari) must reveal a focused
// input. Browsers that already shrank the canvas need no second inset.
const viewportCode = html.match(/const formHost = document\.querySelector\('main'\);[\s\S]*?formHost\.addEventListener\('focusin', fitFriendViewport\);/)?.[0];
assert.ok(viewportCode);
const visualViewport = Object.assign(new EventTarget(), {height:844, offsetTop:0});
const browser = {visualViewport, innerHeight:844};
const input = {tagName:'INPUT', getBoundingClientRect:() => ({top:464, bottom:512})};
const props = new Map(), classes = new Set();
const host = Object.assign(new EventTarget(), {
  scrollTop:0,
  contains:field=>field===input,
  style:{setProperty:(key,value)=>props.set(key,value)},
  classList:{contains:k=>classes.has(k),toggle:(k,active)=>active?classes.add(k):classes.delete(k)},
  getBoundingClientRect:()=>({top:visualViewport.offsetTop, bottom:visualViewport.offsetTop+visualViewport.height})
});
const document = {querySelector:()=>host,activeElement:input};
runInNewContext(viewportCode,{window:browser,document});
assert.equal(browser.holdemFriendViewport(true),host);
assert.equal(host.scrollTop,0);
visualViewport.height=320;
visualViewport.offsetTop=50;
visualViewport.dispatchEvent(new Event('resize'));
assert.equal(props.get('--view-top'),'50px');
assert.equal(props.get('--view-bottom'),'474px');
assert.equal(host.scrollTop,278);
browser.innerHeight=320;
visualViewport.offsetTop=0;
document.activeElement=null;
visualViewport.dispatchEvent(new Event('scroll'));
assert.equal(props.get('--view-bottom'),'0px');
assert.equal(browser.holdemFriendViewport(false),null);
assert.equal(host.scrollTop,0);
assert.equal(classes.size,0);
console.log('PASS keyboard viewport, focused field, single inset and scroll reset');
