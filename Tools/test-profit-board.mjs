// Use real deals across isolated room servers. Windows hosts have different
// instance folders and share a single throwaway board, never the live one.
import { strict as assert } from 'node:assert';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { existsSync, mkdirSync, mkdtempSync, readFileSync } from 'node:fs';
import { createServer } from 'node:net';
import { resolve, join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const binaries = process.argv.slice(2);
if (!binaries.length) binaries.push('Server/bin/Release/net10.0/Holdem.RoomServer.dll');
const shared = process.platform === 'win32';
if (shared && binaries.length === 1) binaries.push(binaries[0]);
if (!shared) assert.equal(binaries.length, 1, 'Independent journals are tested one at a time.');
const base = resolve('Library/HoldemChecks');
mkdirSync(base, {recursive:true});
const data = mkdtempSync(join(base,'profit-'));
const clients = new Set();
let sequence=0, problem;

// Reserve distinct ephemeral loopback ports before launching any test process.
const sites = [];
for (const file of binaries) {
  const server = resolve(file);
  assert.ok(existsSync(server), 'Pass the built room DLL or Windows executable.');
  const probe = createServer();
  probe.listen(0, '127.0.0.1');
  await once(probe,'listening');
  const port = probe.address().port;
  sites.push({server,probe,port,dir:shared?join(data,String(port)):data,service:null});
}
const [primary,secondary=primary] = sites;
for (const {probe} of sites) await new Promise(done=>probe.close(done));

async function waitFor(predicate, description, timeout=10000) {
  const start=Date.now();
  while (!await predicate()) {
    if (problem) throw Error(problem);
    if (sites.some(s=>s.service?.exitCode!=null) || Date.now()-start>timeout) throw Error('Timeout '+description);
    await delay(25);
  }
}
async function start(site) {
  const {port,server,dir}=site;
  const args=['--no-tray','--port',String(port),'--data-dir',dir,'--test-board',join(data,'test-board')];
  const child=site.service=server.endsWith('.dll') ?
    spawn('dotnet',[server,...args],{windowsHide:true}) : spawn(server,args,{windowsHide:true});
  child.stderr.on('data',b=>process.stderr.write(b));
  await waitFor(async()=>{
    try {
      const response=await fetch('http://127.0.0.1:'+port+'/health',{signal:AbortSignal.timeout(1200)});
      const result=await response.json();
      return result.service==='Holdem' && result.protocol===6 && result.boardScope===(shared?'machine':'local');
    } catch {return false;}
  },'service startup on '+port,20000);
}
async function stop(site) {
  for (const c of clients) if (c.site===site) { c.ws.close(); clients.delete(c); }
  const child=site.service;
  if (child && child.exitCode===null) {
    const done=once(child,'exit');child.kill();await done;
  }
  site.service=null;
}
async function open(command,site=primary) {
  const ws=new WebSocket('ws://127.0.0.1:'+site.port+'/ws');
  const c={ws,site,send:m=>ws.send(JSON.stringify({Protocol:6,Id:String(++sequence),...m}))};
  clients.add(c);
  ws.onmessage=({data})=>{
    const m=JSON.parse(data);
    if(m.Type==='state')c.s=m;
    if(m.Type==='leaders')c.board=m;
    if(m.Type==='error')problem=m.Message;
    if(m.Type==='welcome'){c.token=m.Token;c.invite=m.Invite;}
  };
  await once(ws,'open');c.send(command);
  await waitFor(()=>c.s||c.board,'connection');
  return c;
}
async function checkBoard(expected) {
  let stamp;
  for (const site of sites.filter(s=>s.service)) {
    const q=await open({Op:'leaders',Profit:999999,Nick:'Fake'},site);
    const board=q.board;
    assert.ok(!board.Frame&&!board.Token&&!board.BuyIns&&!board.Members);
    if(shared){
      assert.equal(board.BoardScope,'machine');
      assert.ok(board.BoardEpoch>0 && board.BoardVersion>=0);
      assert.ok(!board.Directory&&!board.Ports&&!board.Instance);
      const seen=[board.BoardEpoch,board.BoardVersion];
      if(stamp)assert.deepEqual(seen,stamp,'different board versions across ports');
      stamp=seen;
    }
    assert.deepEqual(board.Leaders,expected.map(([Nick,Profit])=>({Nick,Profit})), 'rankings on '+site.port);
    q.ws.close();clients.delete(q);
  }
}
async function table(first,second,site=primary) {
  const owner=await open({Op:'create',Capacity:9,Nick:first,Pin:'4305'},site);
  const other=await open({Op:'join',Code:owner.s.Code,Nick:second,Pin:'4305'},site);
  owner.send({Op:'start'});
  await waitFor(()=>owner.s.HasHand&&other.s.HasHand,'first deal');
  return [owner,other];
}
async function action(pair,move,amount=0) {
  const actor=pair.find(c=>c.s.Frame.Actor===0);
  assert.ok(actor);
  await delay(actor.s.TurnDelayMs+90);
  const {Hand,Revision}=actor.s;
  actor.send({Op:'act',Hand,Revision,Action:move,Target:amount});
  await waitFor(()=>pair.every(c=>c.s.Revision>Revision),'action');
}
async function earn(pair,winner,amount,previous) {
  const num=pair[0].s.Hand;
  await action(pair,7,amount);
  await checkBoard(previous); // Chips at risk are not a loss.
  await action(pair,5);
  await waitFor(()=>pair.every(c=>c.s.Frame.Board.length===3),'flop');
  if(pair[winner].s.Frame.Actor!==0) await action(pair,4);
  await action(pair,6,20);
  await action(pair,3);
  await waitFor(()=>pair.every(c=>c.s.Frame.Settled),'settlement');
  const me=pair[winner].s.Frame.Seats[0];
  assert.equal(me.Refund,20);
  assert.equal(me.Award+me.Refund-me.Paid,amount);
  for(const c of pair)c.send({Op:'sync'});
  await waitFor(()=>pair.every(c=>c.s.Hand===num&&c.s.Earlier?.length),'catch-up');
}
try {
  for (const site of sites) await start(site);
  await checkBoard([]);
  const a=await table('飞鱼','Alex');
  const guest=await open({Op:'join',Code:a[0].s.Code,Nick:'观众',InviteKey:a[0].invite.split('/').at(-1)});
  assert.ok(guest.s.Applying&&guest.s.Watching);
  await earn(a,0,150,[]);
  await checkBoard([['飞鱼',150]]);
  await waitFor(()=>a.every(c=>c.s.Hand===2),'second deal');
  await earn(a,1,60,[['飞鱼',150]]);
  await checkBoard([['飞鱼',90]]);
  await stop(primary);
  if(shared)await checkBoard([['飞鱼',90]]);
  await start(primary);await checkBoard([['飞鱼',90]]);
  const b=await table('飞鱼','alex',secondary);
  await earn(b,0,30,[['飞鱼',90]]);
  await checkBoard([['飞鱼',120]]);
  const c=await table('Alex','alex',sites.at(-1));
  await earn(c,0,150,[['飞鱼',120]]);
  let expected=[['飞鱼',120],['Alex',60]];
  await checkBoard(expected);
  if(shared){
    // Leading zeroes are part of the name. Exercise text identity across
    // separate writers and a restart, not only at the admission form.
    for(const [nick,amount,site] of [['007',90,primary],['7',70,secondary],['清风River_01',80,sites.at(-1)]]){
      const pair=await table(nick,'QA_2',site);
      await earn(pair,0,amount,expected);
      expected=[...expected,[nick,amount]].sort((a,b)=>b[1]-a[1]);
      await checkBoard(expected);
    }
  }
  for (const site of sites) await stop(site);
  for (const site of sites) await start(site);
  await checkBoard(expected);
  if(process.platform==='win32'){
    assert.ok(existsSync(join(data,'test-board','board.sqlite')));
    for(const site of sites)assert.ok(!existsSync(join(site.dir,'profits.jsonl')));
    const q=await open({Op:'leaders'});
    assert.equal(q.board.BoardVersion,7);
    console.log('PASS independent 007, 7 and mixed underscore names across servers and full restart');
    console.log('PASS',sites.length,'Windows listeners',sites.map(s=>s.port).join(', '),
      'same complete ordered leaderboard, epoch and version at each hand, single and full restart');
  }else{
    const lines=readFileSync(join(data,'profits.jsonl'),'utf8').trim().split('\n').map(JSON.parse);
    assert.equal(lines.length,4);
    assert.equal(new Set(lines.map(m=>m.Hand)).size,4);
    assert.ok(lines.every(m=>m.Players.length===2&&!m.Players.some(p=>p.Nick==='观众')));
    assert.equal(lines.at(-1).Players.find(p=>p.Nick==='alex').Profit,-180);
  }
  console.log('PASS real deals +150 -60 +30, two service restarts, repeated sync, case, refunds, non-players and losses');
} finally {for(const site of sites)await stop(site);}
