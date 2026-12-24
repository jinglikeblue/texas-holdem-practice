// Playwright runs the built Unity client. Only the iOS session, silent switch
// and media volume are simulated. A final zero-gain node keeps the test quiet.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {existsSync} from 'node:fs';
import {join, resolve} from 'node:path';

const {chromium, devices} = createRequire(import.meta.url)('playwright');
const root = resolve(process.argv[2] || 'Builds/WebGL');
assert(existsSync(join(root, 'index.html')), 'Pass a built WebGL directory');
const browser = await chromium.launch({
  executablePath: process.env.CHROME_BIN, headless: true,
  args: ['--mute-audio', '--enable-webgl', '--ignore-gpu-blocklist', '--use-gl=angle',
    process.platform === 'win32' ? '--use-angle=d3d11' : '--use-angle=swiftshader']
});

function silentPhone() {
  let type = 'auto', volume = 0, gate;
  const audit = window.audioAudit = {peak: 0, starts: 0};
  function update() {
    if (gate) gate.gain.value = type === 'playback' ? volume : 0;
  }
  Object.defineProperty(navigator, 'audioSession', {value: {
    get type() { return type; }, set type(next) { type = next; update(); }
  }});
  window.mediaLevel = value => { volume = value; update(); };

  // Measure actual clip samples after the simulated volume control. Count
  // starts separately to distinguish a silent output from a disabled button.
  const connect = AudioNode.prototype.connect;
  AudioNode.prototype.connect = function (destination, ...args) {
    const context = this.context;
    if (destination !== context.destination || !(context instanceof AudioContext))
      return connect.call(this, destination, ...args);
    if (!gate) {
      window.gameContext = context;
      gate = context.createGain();
      update();
      const meter = context.createAnalyser(), sink = context.createGain();
      sink.gain.value = 0;
      connect.call(gate, meter);
      connect.call(meter, sink);
      connect.call(sink, destination);
      const data = new Float32Array(meter.fftSize);
      setInterval(() => {
        meter.getFloatTimeDomainData(data);
        for (const sample of data) audit.peak = Math.max(audit.peak, Math.abs(sample));
      }, 12);
    }
    return connect.call(this, gate, ...args);
  };
  const start = AudioBufferSourceNode.prototype.start;
  AudioBufferSourceNode.prototype.start = function (...args) {
    if (this.buffer) audit.starts++;
    return start.apply(this, args);
  };
}

try {
  const page = await browser.newPage({...devices['iPhone 13'],
    viewport: {width: 390, height: 844}, deviceScaleFactor: 1});
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  // Serve a private origin from disk. No sockets, remote profiles or live rooms.
  const origin = 'http://127.0.0.1';
  await page.route('**/*', route => {
    const url = new URL(route.request().url());
    const name = url.pathname === '/' ? 'index.html' : url.pathname.slice(1);
    if (url.origin !== origin || !/^(index\.html|Build\/[\w.-]+)$/.test(name)) return route.abort();
    return route.fulfill({path: join(root, name)});
  });
  await page.addInitScript(silentPhone);
  const tap = async (x, y, wait = 530) => {
    await page.touchscreen.tap(x, y);
    await page.waitForTimeout(wait);
  };
  async function sample(label, volume, enabled, allIn = false) {
    await page.evaluate(level => {
      window.mediaLevel(level);
      window.audioAudit.peak = window.audioAudit.starts = 0;
    }, volume);
    await tap(allIn ? 268 : 110, 578, 1400);
    const state = await page.evaluate(() => ({...window.audioAudit,
      type: navigator.audioSession.type, state: window.gameContext.state}));
    assert.equal(state.type, enabled ? 'playback' : 'auto', label);
    assert.equal(state.starts > 0, enabled, label);
    if (enabled && volume > 0) {
      assert.equal(state.state, 'running', label);
      assert(state.peak > .0001, label);
    } else assert.equal(state.peak, 0, label);
    console.log('PASS', label, state);
  }
  await page.goto(origin);
  await page.locator('#loading').waitFor({state: 'hidden', timeout: 60000});
  await page.locator('#field-nick').fill('SoundTest');
  await page.waitForTimeout(450);
  await tap(252, 529);
  // Solo practice, start, pause, then the two audio previews.
  await tap(180, 468);
  await tap(180, 732, 1700);
  await tap(300, 30);
  await tap(157, 428, 950);
  await sample('silent startup', 0, true);
  await sample('raised media volume', .7, true, true);
  await tap(315, 329);
  await sample('game muted', .7, false);
  await tap(315, 329);
  await page.evaluate(() => window.gameContext.suspend());
  await sample('resume on touch', .7, true);
  await sample('volume back to zero', 0, true, true);
  for (let i = 0; i < 9; i++) await tap(219, 381, 180);
  await sample('effects only', .7, true);
  for (let i = 0; i < 8; i++) await tap(219, 450, 180);
  await sample('both channels off', .7, false);
  await tap(338, 381);
  await sample('voice only', .7, true);
  assert.deepEqual(errors, []);
} finally {
  await browser.close();
}
