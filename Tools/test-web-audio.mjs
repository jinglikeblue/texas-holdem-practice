// Exercise the shipping WebGL bridge without changing device volume or
// requiring a test page to own the machine's real audio session.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';

const script = readFileSync(new URL('../Assets/Holdem/Plugins/WebGL/Practice.jslib', import.meta.url), 'utf8');
function player(platform, session, points = 1) {
  const library = {}, Module = {}, window = new EventTarget(), document = new EventTarget();
  const navigator = {platform, userAgent: platform, maxTouchPoints: points, audioSession: session};
  let resumed = 0, synchronized = 0;
  const audioContext = {
    state: 'running',
    resume() { resumed++; return Promise.reject(new Error('gesture required')); },
    onstatechange() { synchronized++; WEBAudio.contextIsRunning = true; }
  };
  const WEBAudio = {audioContext, contextIsRunning: true};
  vm.runInNewContext(script, {LibraryManager: {library}, mergeInto: Object.assign,
    Module, WEBAudio, navigator, document, window});
  return {
    enable: library.HoldemGameAudio, ctx: audioContext, engine: WEBAudio,
    wake(name) { window.dispatchEvent(new Event(name)); },
    hidden(value) { document.hidden = value; document.dispatchEvent(new Event('visibilitychange')); },
    counts() { return [resumed, synchronized]; }
  };
}

for (const [platform, touches, ios] of [['iPhone', 5, true], ['iPad', 5, true], ['MacIntel', 5, true],
  ['MacIntel', 0, false], ['Win32', 10, false], ['Android', 5, false]]) {
  const session = {type: 'auto'};
  const p = player(platform, session, touches);
  p.enable(0);
  assert.equal(session.type, 'auto');
  p.enable(1);
  p.enable(1);
  assert.equal(session.type, ios ? 'playback' : 'auto');
  p.ctx.state = 'interrupted';
  p.wake('touchend');
  assert.deepEqual(p.counts(), [ios ? 1 : 0, 0]);
  p.enable(0);
  assert.equal(session.type, 'auto');
  p.wake('click');
  assert.deepEqual(p.counts(), [ios ? 1 : 0, 0]);
}
console.log('PASS iPhone and iPad media route, duplicate setup, mute, cleanup and other platforms');

// A browser may reject the first resume or miss the running event. Unity
// must keep its own handler, and subsequent gestures must remain usable.
const session = {type: 'ambient'};
const p = player('iPhone', session);
p.enable(1);
p.hidden(true);
assert.equal(session.type, 'ambient');
p.ctx.state = 'suspended';
p.wake('focus');
assert.deepEqual(p.counts(), [0, 0]);
p.hidden(false);
assert.equal(session.type, 'playback');
p.wake('touchend');
assert.deepEqual(p.counts(), [2, 0]);
p.ctx.state = 'running';
p.engine.contextIsRunning = false;
p.wake('pageshow');
p.wake('click');
assert.deepEqual(p.counts(), [2, 1]);
p.ctx.state = 'closed';
p.wake('touchend');
assert.deepEqual(p.counts(), [2, 1]);
p.enable(0);
assert.equal(session.type, 'ambient');
for (const missing of [undefined, Object.freeze({type: 'auto'}), {get type() { throw Error('unavailable'); }}]) {
  const legacy = player('iPhone', missing);
  legacy.enable(1);
  legacy.ctx.state = 'interrupted';
  legacy.wake('touchend');
  assert.deepEqual(legacy.counts(), [1, 0]);
  legacy.enable(0);
}
console.log('PASS hidden page, wake, interrupted context, rejected resume, missed state event and older Safari fallback');
