// Run against a RoomServer DLL with its matching wwwroot. Requires Playwright + Chromium.
// The temporary service, clipboard-free browser profile and all exports stay isolated.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { createServer } from 'node:net';
import { join, resolve } from 'node:path';
import { setTimeout as wait } from 'node:timers/promises';

const { chromium } = createRequire(import.meta.url)('playwright');
assert.ok(process.argv[2], 'Pass the room server DLL with a WebGL client in wwwroot.');
const root = resolve('Library/HoldemChecks');
mkdirSync(root, { recursive: true });
const out = mkdtempSync(join(root, 'scores-'));
const tables = join(out, 'instance', 'QuickTables');
mkdirSync(tables, { recursive: true });
writeFileSync(join(tables, 'visitors.key'), randomBytes(32));
const Code = '516577', Owners = {}, Rows = [];
// Two live players precede 15 former visitors. The final two share a nickname.
for (let Owner = 1; Owner <= 15; Owner++) {
  Owners['guest-' + Owner] = Owner;
  for (let n = 0; n < (Owner === 15 ? 12 : 1); n++) {
    const Visit = Rows.length + 1;
    Rows.push({ Owner, Visit, Nick: Owner >= 14 ? 'Ryan' : 'Player' + Owner,
      FirstHand: Visit, LastHand: Visit, Hands: 1, Amount: 1000, CashOut: 1000, Seat: 1,
      StartedAt: 1700000000 + Visit * 60, ClosedAt: 1700000040 + Visit * 60, Status: 3 });
  }
}
writeFileSync(join(tables, Code + '.json'), JSON.stringify({ Code, Name: '积分测试',
  SmallBlind: 5, Capacity: 4, Revision: 1, Created: Date.now(), AutoAway: false,
  Hand: Rows.length, LastVisit: Rows.length, Rows, Owners }));

const probe = createServer();
probe.listen(0, '127.0.0.1');
await once(probe, 'listening');
const port = probe.address().port;
await new Promise(done => probe.close(done));
const url = 'http://127.0.0.1:' + port;
const service = spawn('dotnet', [resolve(process.argv[2]), '--no-tray', '--port', String(port),
  '--data-dir', join(out, 'instance'), '--test-board', join(out, 'board')], { cwd: out, windowsHide: true });
service.stderr.pipe(process.stderr);
let browser, page, bot, problem, state, reports = 0;
const rankings = [];
async function until(check, label) {
  const start = Date.now();
  while (!await check()) {
    if (problem) throw Error(problem);
    if (service.exitCode != null || Date.now() - start > 15000) throw Error('Timeout ' + label);
    await wait(50);
  }
}
async function tap(x, y) {
  await page.touchscreen.tap(x, y);
  await wait(420);
}
// Pausing before release isolates drag distance from inertial scrolling.
async function drag(x, start, end, back = false, steps = 14) {
  await page.mouse.move(x, start);
  await page.mouse.down();
  await wait(65);
  await page.mouse.move(x, end, { steps });
  if (back) await page.mouse.move(x, start, { steps: 14 });
  await wait(160);
  await page.mouse.up();
  await wait(400);
}
async function csv(players, entries, owner, x = 177, y = 780) {
  const download = page.waitForEvent('download', { timeout: 4500 });
  await tap(x, y);
  const result = await download;
  const file = join(out, result.suggestedFilename());
  await result.saveAs(file);
  const lines = readFileSync(file, 'utf8').trim().split(/\r?\n/).slice(1);
  assert.equal(lines.filter(l => l.startsWith('玩家汇总,')).length, players);
  assert.equal(lines.filter(l => l.startsWith('带入明细,')).length, entries);
  if (owner) assert.ok(lines.every(line => Number(line.split(',')[3]) === owner));
}
async function png(rows) {
  await tap(290, 780);
  const img = page.getByAltText('完整积分长图');
  await img.waitFor({ timeout: 14000 });
  const [w, h] = await img.evaluate(async image => {
    await image.decode();
    return [image.naturalWidth, image.naturalHeight];
  });
  const scale = w / 1080;
  assert.equal(h, Math.round(scale * 374) + Math.round(scale * 112) * rows + Math.round(scale * 126));
  await page.getByRole('button', { name: '关闭', exact: true }).click();
  await wait(450);
}
try {
  await until(async () => {
    try { return (await (await fetch(url + '/health')).json()).quickRanks; } catch { return false; }
  }, 'service start');
  bot = new WebSocket('ws://127.0.0.1:' + port + '/ws');
  await once(bot, 'open');
  const command = m => bot.send(JSON.stringify({ Protocol: 6, ...m }));
  bot.onmessage = ({ data }) => {
    const m = JSON.parse(data);
    if (m.Type === 'quickTables') command({ Op: 'quickSit', Id: 'seat', Nick: 'Bot', Guest: m.Guest,
      Code, TableRevision: 1, SmallBlind: 5, BuyIn: 1000 });
    if (m.Type === 'state') state = m;
    if (m.Type.endsWith('error')) problem = m.Message;
  };
  command({ Op: 'quickList', Id: 'list' });
  await until(() => state, 'first seat');
  browser = await chromium.launch({ executablePath: process.env.CHROME_BIN, headless: true,
    args: ['--enable-webgl', '--ignore-gpu-blocklist', '--use-gl=angle',
      process.platform === 'win32' ? '--use-angle=d3d11' : '--use-angle=swiftshader'] });
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
  await context.route('**/*', r => r.request().url().startsWith(url + '/') &&
    !r.request().url().endsWith('/_holdem/nickname') ? r.continue() : r.abort());
  await context.addInitScript(() => Object.defineProperty(navigator, 'clipboard', { value: undefined }));
  page = await context.newPage();
  page.on('pageerror', e => problem = e.message);
  page.on('websocket', ws => ws.on('framereceived', ({ payload }) => {
    const message = JSON.parse(String(payload));
    if (message.Type === 'scores' && !message.MoreScores) reports++;
    if (message.Type === 'leaders') rankings.push(message.Leaders);
    if (message.Type.endsWith('error')) problem = message.Message;
  }));
  await page.goto(url + '/#/table/' + Code);
  await page.locator('#loading').waitFor({ state: 'hidden', timeout: 60000 });
  await page.locator('#field-nick').fill('Guest');
  await wait(550);
  await tap(255, 529);
  await until(() => state.Observers?.length, 'observer');
  await tap(97, 757);
  await page.locator('#field-buy').fill('1000');
  await wait(550);
  await tap(271, 608);
  await until(() => state.HasHand, 'deal');
  await wait(1600);
  await tap(30, 93);
  await until(() => reports > 0, 'open scores');

  // Start on a player, then swipe beyond the old page boundary to the last row.
  const input = await context.newCDPSession(page);
  async function swipe(x, start, end, steps) {
    for (let n = 0; n <= steps; n++) {
      await input.send('Input.dispatchTouchEvent', { type: n ? 'touchMove' : 'touchStart',
        touchPoints: [{ x, y: start + (end - start) * n / steps }] });
      await wait(steps === 1 ? 160 : 28);
    }
    await input.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    await wait(550);
  }
  await swipe(92, 633, 288, 15);
  await swipe(92, 633, 288, 15);
  await page.screenshot({ path: join(out, 'bottom.png') });
  await csv(17, 28);
  await png(17);
  await tap(92, 640);
  await csv(1, 12, 15);
  const detailArea = { clip: { x: 32, y: 230, width: 300, height: 415 } };
  const firstDetail = await page.screenshot(detailArea);
  // The first move can go straight past the header on a fast swipe.
  await drag(170, 217, 123, false, 1);
  const shifted = await page.screenshot(detailArea);
  assert(!firstDetail.equals(shifted), 'a drag starting on plain text survives leaving the list');
  await swipe(170, 217, 123, 1);
  const afterTouch = await page.screenshot(detailArea);
  assert(!shifted.equals(afterTouch), 'touch also follows the first move outside the detail rows');
  await drag(170, 620, 265);
  assert(!afterTouch.equals(await page.screenshot(detailArea)), 'mouse scrolls non-button detail rows');
  await page.screenshot({ path: join(out, 'detail-drag.png') });
  await png(12);
  await tap(65, 780);
  const previous = reports;
  await tap(65, 780);
  await until(() => reports > previous, 'refresh after returning');
  await tap(92, 640);
  await csv(1, 12, 15);

  // Rotate while scrolled to the bottom, then drag the scrollbar to the top.
  // The first two people are seated, so the third row is former visitor #1.
  await tap(65, 780);
  await page.setViewportSize({ width: 1280, height: 720 });
  await wait(850);
  await page.screenshot({ path: join(out, 'landscape.png') });
  await page.mouse.move(1124, 475);
  await page.mouse.down();
  await page.mouse.move(1124, 270, { steps: 20 });
  await page.mouse.up();
  await wait(460);
  // A drag that ends on its original button must not open the player.
  await drag(204, 334, 285, true);
  await csv(17, 28, null, 889, 654);
  // Drag twice from inside amount cells. Open the last row to verify the
  // end position and that an ordinary click still picks the right player.
  await drag(807, 541, 267);
  await drag(807, 541, 267);
  await page.screenshot({ path: join(out, 'mouse-bottom.png') });
  await page.mouse.click(204, 564);
  await wait(450);
  await csv(1, 12, 15, 889, 654);
  await tap(230, 654);
  await drag(204, 260, 553);
  await drag(204, 260, 553);
  // Two pixels of normal hand movement should still count as a click.
  await drag(204, 334, 336);
  await csv(1, 1, 1, 889, 654);
  await page.setViewportSize({ width: 390, height: 844 });
  await wait(850);

  // Keep the trophy open while the opponent folds. A fresh poll just before
  // the fold makes an event-driven update distinguishable from the 5 s timer.
  await tap(345, 56);
  if (state.Frame.Actor !== 0) {
    await tap(310, 794);
    await tap(250, 814);
    await until(() => state.Frame.Actor === 0, 'raise');
    await wait(state.TurnDelayMs + 100);
  }
  assert.equal(rankings.length, 0);
  await tap(30, 142);
  await until(() => rankings.length === 1, 'initial leaderboard');
  assert.deepEqual(rankings[0], []);
  command({ Op: 'act', Id: 'fold', Hand: state.Hand, Revision: state.Revision, Action: 3 });
  await until(() => state.Frame.Settled, 'settlement');
  await wait(1150);
  const loser = state.Frame.Seats[0];
  assert.deepEqual(rankings[1], [{ Nick: 'Guest', Profit: loser.Paid - loser.Refund - loser.Award }]);
  assert.equal(rankings.length, 2, 'one new query for the settled hand');
  await page.screenshot({ path: join(out, 'ranking.png') });
  assert.ok(!problem, problem);
  console.log('PASS touch, scrollbar, mouse drag in both directions, click guard, same-name player, position, CSV and PNG, settlement refresh', out);
} catch (error) {
  if (page) await page.screenshot({ path: join(out, 'error.png') }).catch(() => {});
  console.error(out);
  throw error;
} finally {
  try { bot?.close(); await browser?.close(); }
  finally { if (service.exitCode === null) service.kill(); }
}
