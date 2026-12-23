// Run against a supplied RoomServer DLL using only fresh loopback ports, a
// disposable control link, synthetic profiles and a private test leaderboard.
import { strict as assert } from 'node:assert';
import { randomBytes, randomUUID } from 'node:crypto';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:net';
import { join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const dll = resolve(process.argv[2] || '');
assert(dll.endsWith('Holdem.RoomServer.dll'), 'Pass the RoomServer DLL built from this release');
const checks = resolve('Library/HoldemChecks');
mkdirSync(checks, {recursive:true});
const root = mkdtempSync(join(checks,'away-'));
const local = name => join(root,name);
const ip = '127.0.0.1';
const reserve = async () => {
  const socket = createServer().listen(0,ip);
  await once(socket, 'listening');
  return socket;
};
const a = await reserve(), b = await reserve();
const port = a.address().port, ctl = b.address().port;
const key = randomBytes(32).toString('hex');
writeFileSync(local('control.json'),JSON.stringify({port:ctl,key,networkFile:local('network.json')}));
mkdirSync(local('profiles/QuickTables'),{recursive:true});
writeFileSync(local('profiles/QuickTables/visitors.key'),randomBytes(32));
writeFileSync(local('profiles/QuickTables/654321.json'),JSON.stringify({
  Name:'Old',Code:'654321',SmallBlind:5,Capacity:9,Rows:[],Owners:{}
}));
a.close(); b.close();
let service, instance;
const sockets = new Set(), id = () => randomUUID().replaceAll('-','');
async function waitFor(fn,label,ms=9500) {
  const start = Date.now();
  while (!await fn()) {
    if (Date.now()-start>ms) throw Error('timeout '+label);
    await delay(12);
  }
}
async function control(op, table, invalid=false) {
  const response=await fetch('http://'+ip+':'+ctl+'/control',{method:'POST',
    headers:{'Content-Type':'application/json','X-Holdem-Control':key},
    body:JSON.stringify({op,id:id(),instance,table}),signal:AbortSignal.timeout(3500)});
  if (invalid) { assert([400,409].includes(response.status));return; }
  const ret=await response.json();
  assert.equal(response.status,200,ret.error);
  return ret;
}
async function start() {
  service=spawn('dotnet',[dll,'--no-tray','--port',String(port),'--control-link',local('control.json'),
    '--data-dir',local('profiles'),'--test-board',local('board')],{cwd:root,windowsHide:true,stdio:'ignore'});
  await waitFor(async()=>{
    assert.equal(service.exitCode,null,'isolated service exited');
    try {instance=(await control('sample')).game.instance;return !!instance} catch {return false}
  },'fixture startup');
}
async function stop() {
  for(const s of sockets) s.close();
  sockets.clear();
  if(service?.exitCode===null) {
    const closed=once(service,'exit');
    service.kill();await closed;
  }
}
async function open() {
  const socket=new WebSocket('ws://'+ip+':'+port+'/ws');
  sockets.add(socket);
  await once(socket,'open');
  const packets=[];
  socket.onmessage=e=>packets.push(JSON.parse(e.data));
  const client={
    send:(op,q={})=>socket.send(JSON.stringify({Op:op,Protocol:6,Id:id(),...q})),
    read:async(type,match=()=>true)=>{
      const ok=m=>m.Type===type&&match(m);
      await waitFor(()=>packets.some(ok),type);
      return packets.splice(packets.findIndex(ok),1)[0]
    },
    join:async(table,Nick)=>{
      const {Code,SmallBlind,Revision:TableRevision}=table;
      client.send('quickSit',{Code,SmallBlind,TableRevision,Nick,BuyIn:600,Guest:client.guest});
      client.token=(await client.read('welcome')).Token;
    }
  };
  client.send('quickList');
  const listing=await client.read('quickTables');
  client.guest=listing.Guest;
  client.tables=listing.Tables;
  return client;
}
try {
  await start();
  const before=(await open()).tables[0];
  assert.equal(before.AwaySeconds,60);assert(before.AutoAway&&before.SupportsAwayTimer);
  const create={capacity:6,smallBlind:5,tableName:'计时桌'};
  for(const awaySeconds of [0,-1,1.2,3601,null,'']) await control('quickCreate',{...create,awaySeconds},true);
  const desk=(await control('quickCreate',create)).desk;
  assert.equal(desk.awaySeconds,60); assert(desk.autoAway);
  const edit=(table,autoAway,awaySeconds)=>control('quickEdit',{...create,code:desk.id,
    tableRevision:table.revision,autoAway,awaySeconds}).then(resp=>resp.desk);
  await edit(desk,false,45);
  await stop();await start();
  const ca=await open(), cb=await open(), obs=await open();
  const table=ca.tables.find(t=>t.Code===desk.id);
  assert.equal(table.AwaySeconds,45);assert.equal(table.AutoAway,false);
  const active=await edit({revision:table.Revision},true,1);
  await ca.join(table,'Mia');await cb.join(table,'Ryan');
  const sa=await ca.read('state',m=>m.HasHand), sb=await cb.read('state',m=>m.HasHand);
  assert.equal(sa.Table.AwaySeconds,1);assert(sa.Table.AutoAway);
  const actor=sa.Frame.Actor===0 ? ca : cb, other=actor===ca?cb:ca;
  const first=actor===ca?sa:sb;
  assert(first.TurnDelayMs>0 && first.TurnMs===0);
  obs.send('quickWatch',{Code:table.Code,Guest:obs.guest,Nick:'Observer'});
  const watch=await obs.read('state');
  assert(watch.Watching&&watch.Table.AwaySeconds===1&&watch.TurnId===first.TurnId);
  const queued=await edit(active,false,90);
  assert(queued.autoAway&&!queued.next.autoAway&&queued.next.awaySeconds===90);
  const pending=await actor.read('state',m=>m.NextTable);
  assert(pending.Table.AutoAway&&!pending.NextTable.AutoAway && pending.NextTable.AwaySeconds===90);
  const timeout=await actor.read('state',m=>m.Frame?.AutoAwayFold);
  assert(timeout.Frame.Seats[0].Folded && timeout.Frame.ActionMs>=1000);
  assert(timeout.Frame.Event.includes('行动超时') && timeout.AwaySequence===1 && timeout.AwayRemainingMs===300000);
  assert((await obs.read('state',m=>m.Frame?.AutoAwayFold)).AwayRemainingMs===0);
  assert((await other.read('state',m=>m.Frame?.AutoAwayFold)).AwayRemainingMs===0);
  const held=await actor.read('state',m=>m.Frame?.Settled);
  actor.send('away',{Away:false,Hand:held.Hand,TargetVisit:held.YouVisit,AwaySequence:held.AwaySequence});
  const returned=await actor.read('state',m=>m.Frame?.Settled&&!m.Members.find(x=>x.Visit===m.YouVisit).Away);
  assert(returned.Frame.Seats[0].Folded&&returned.AwayRemainingMs===0);
  const next=await actor.read('state',m=>m.Hand===held.Hand+1);
  assert(!next.Table.AutoAway&&next.Table.AwaySeconds===90&&!next.Reserved&&!next.Watching);
  await delay(next.TurnDelayMs+1400);
  actor.send('sync');
  const same=await actor.read('state',m=>m.Hand===next.Hand&&m.TurnMs>=1100);
  assert(same.Revision===next.Revision&&!same.Members.some(m=>m.Away));
  console.log('PASS legacy defaults, strict 1..3600, persistence, deferred settings without rebuy, real timeout, public observer, private return, disabled timer');
} finally {await stop()}

// Optional deterministic boundary suite. This isolated executable passes
// virtual timestamps to Room.Tick/Execute; the released game has no test clock.
if(process.argv.includes('--clock')){
  const project=readFileSync('Server/Holdem.RoomServer.csproj','utf8');
  const packages=project.match(/<PackageReference\b[^>]*\/>/g);
  const test=local('Clock.csproj');
  writeFileSync(test,`<Project Sdk="Microsoft.NET.Sdk.Web">
    <PropertyGroup>
      <TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>
      <NuGetAudit>false</NuGetAudit><EnableDefaultItems>false</EnableDefaultItems>
    </PropertyGroup>
    <ItemGroup>
      <Compile Include="../../../Server/*.cs" Exclude="../../../Server/Program.cs" />
      <Compile Include="../../../Assets/Holdem/Core/*.cs" />
      <Compile Include="../../../Tools/AwayClockChecks.cs" />
      ${packages.join('\n')}
    </ItemGroup>
  </Project>`);
  const result=spawnSync('dotnet',['run','--project',test,'-c','Release'],{
    cwd:root,windowsHide:true,stdio:'inherit',timeout:120000});
  assert.equal(result.status,0,'clock boundary checks');
}
