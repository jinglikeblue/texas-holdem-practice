// Voluntary reveals on a real loopback RoomServer. All accounts, tables and
// score data here live inside a new per-run Library folder. No live site is used.
import assert from 'node:assert/strict';
import { randomBytes, randomUUID } from 'node:crypto';
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { createServer } from 'node:net';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { setTimeout as delay } from 'node:timers/promises';

const dll=resolve(process.argv[2]||'');
assert(dll.endsWith('Holdem.RoomServer.dll'),'Pass the compiled RoomServer DLL');
const parent=resolve('Library/HoldemChecks');
mkdirSync(parent,{recursive:true});
const root=mkdtempSync(join(parent,'show-')),data=join(root,'profile');
const desks=join(data,'QuickTables');
mkdirSync(desks,{recursive:true});
writeFileSync(join(desks,'visitors.key'),randomBytes(32));
const Code='654321',Pin='0246',host='127.0.0.1',clients=new Set();
writeFileSync(join(desks,Code+'.json'),JSON.stringify({
  Name:'Test',Code,SmallBlind:5,Capacity:5,AutoAway:false,AwaySeconds:60,Rows:[],Owners:{}
}));
const reserve=createServer().listen(0,host);
await once(reserve,'listening');
const port=reserve.address().port;
await new Promise(ok=>reserve.close(ok));
const service=spawn('dotnet',[dll,'--no-tray','--port',String(port),'--data-dir',data,
  '--test-board',join(root,'board')],{cwd:root,windowsHide:true,stdio:'ignore'});
const now=()=>performance.now(),id=()=>randomUUID().replaceAll('-','');
let wireError;
const until=async(fn,label,ms=9500)=>{
  const start=now();
  while(!await fn()){
    if(wireError)throw wireError;
    assert.equal(service.exitCode,null,'isolated server stopped');
    if(now()-start>ms) throw Error('Timed out waiting for '+label);
    await delay(5);
  }
};
const distinct=cards=>(cards??[]).slice().sort((a,b)=>a.Visit-b.Visit||a.Slot-b.Slot);
function expectCards(cards,expected) {
  for(const item of cards??[]){
    assert.deepEqual(Object.keys(item).sort(),['Card','Slot','Visit']);
    assert([1,2].includes(item.Slot)&&item.Visit>0&&item.Card>=0&&item.Card<52);
  }
  assert.deepEqual(distinct(cards),distinct(expected));
}
function redacted(frame) {
  if(!frame) return;
  assert(!frame.Shown,'temporary disclosures cannot become part of a hand frame');
  for(const [i,seat] of frame.Seats.entries()){
    const visible=(i===0&&!frame.Spectating)||(!seat.Folded&&(frame.AllInRevealed||frame.Showdown));
    assert.equal(seat.First>=0,visible,'unexpected left card in snapshot');
    assert.equal(seat.Second>=0,visible,'unexpected right card in snapshot');
  }
}
function checkPacket(packet){
  assert.equal(packet.Protocol,6);
  if(packet.Type==='state'){
    if(packet.HasHand) assert(packet.SupportsShow);
    if(packet.Watching) assert(!packet.Earlier?.length);
    if(!packet.HasHand||!packet.Frame?.Settled) assert(!packet.Shown?.length);
    redacted(packet.Frame);
    for(const earlier of packet.Earlier??[])redacted(earlier);
  }
  if(['show','show-error'].includes(packet.Type)){
    assert(!packet.Token&&!packet.Pin&&!packet.Invite&&!packet.Members&&!packet.Names&&
      !packet.Frame&&!packet.Earlier&&!packet.BuyIns&&!packet.Preview&&!packet.HandKey);
    if(packet.Type==='show-error')assert(!packet.Shown&&packet.Message);
    else assert(packet.Shown?.length>0&&packet.Shown.every(c=>c.Visit===packet.SenderVisit));
  }
  if(packet.Type==='scores')assert(!packet.Shown&&!packet.Frame&&!packet.Preview);
}
class Seat {
  packets=[];
  shows=[];
  async connect(){
    this.ws=new WebSocket('ws://'+host+':'+port+'/ws');
    clients.add(this);
    this.ws.onmessage=event=>{
      let packet;
      // Re-throw on the awaiting test path so even a privacy regression
      // passes through the fixture's final cleanup.
      try {packet=JSON.parse(event.data);checkPacket(packet)}
      catch(e){wireError??=e;return}
      if(packet.Type==='state'){
        this.s=packet;this.arrived=now();
        if(packet.Frame?.Settled&&this.paidHand!==packet.Hand){
          this.paidHand=packet.Hand;
          this.paid=this.arrived+packet.RunForMs;
        }
      }
      if(packet.Type==='show')this.shows.push(packet);
      if(packet.Type==='welcome'){
        this.token=packet.Token;
        if(packet.Pin)this.key=packet.Invite.split('/').at(-1);
      }
      this.packets.push(packet);
    };
    await once(this.ws,'open');
    return this;
  }
  send(Op,params={}){
    const request={Protocol:6,Id:id(),Op,...params};
    this.ws.send(JSON.stringify(request));
    return request.Id;
  }
  async packet(type,predicate=()=>true){
    const accept=m=>m.Type===type&&predicate(m);
    await until(()=>this.packets.some(accept),type);
    return this.packets.splice(this.packets.findIndex(accept),1)[0];
  }
  async state(predicate=()=>true){
    await until(()=>this.s&&predicate(this.s),'current state');
    return this.s;
  }
  async sync(){
    const index=this.packets.length;
    this.send('sync');
    await until(()=>this.packets.slice(index).some(m=>m.Type==='state'&&m.Earlier),'synchronized state');
    return this.s;
  }
  async barrier(){
    const key=this.send('ping');
    await this.packet('pong',m=>m.RequestId===key);
  }
  get visit(){return this.s.YouVisit}
  get snapshot(){return {Code:this.s.Code,Hand:this.s.Hand,Revision:this.s.Revision,TargetVisit:this.visit}}
  faces(mask){
    const owner=this.s.Frame.Seats[0];
    return [1,2].filter(slot=>slot&mask).map(Slot=>({
      Slot,Visit:this.visit,Card:Slot===1?owner.First:owner.Second
    }));
  }
  async refuse(mask,params={}){
    const key=this.send('show',{...this.snapshot,ShowMask:mask,...params});
    const result=await this.packet('show-error');
    assert.equal(result.RequestId??null,key?.length&&key.length<=64?key:null);
    assert(!result.Shown);
  }
  async show(mask,effective=mask,params={}){
    const key=this.send('show',{...this.snapshot,ShowMask:mask,...params});
    const result=await this.packet('show',m=>m.RequestId===key);
    assert.equal(result.SenderVisit,this.visit);
    assert.equal(result.Code,this.s.Code);
    assert.equal(result.Hand,this.s.Hand);
    assert.equal(result.Revision,this.s.Revision);
    expectCards(result.Shown,this.faces(effective));
    return key;
  }
  async observed(sender,mask) {
    const result=await this.packet('show',m=>m.SenderVisit===sender.visit&&!m.RequestId);
    expectCards(result.Shown,sender.faces(mask));
  }
  async scores(){
    const key=this.send('scores');
    const packet=await this.packet('scores',m=>m.RequestId===key);
    return packet.BuyIns;
  }
  async ready(){
    await delay(Math.max(0,this.arrived+this.s.TurnDelayMs+55-now()));
  }
  async act(Action,Target=0){
    assert.equal(this.s.Frame.Actor,0);
    const revision=this.s.Revision;
    await this.ready();
    this.send('act',{...this.snapshot,Action,Target});
    await this.state(m=>m.Revision>revision);
  }
  async leave(){
    this.send('leave');
    await this.packet('left');
    this.ws.close();
  }
}
const open=()=>new Seat().connect();
async function friend(Nick,params){
  const client=await open();
  client.send(params?'join':'create',{Capacity:9,Pin,Nick,...params});
  await client.state();
  return client;
}
const at=(p,delta=100)=>delay(Math.max(0,p.paid+delta-now()));

async function friendHands(){
  const owner=await friend('Grace'),code=owner.s.Code;
  const second=await friend('Max',{Code:code});
  await owner.state(s=>s.Members.length===2);
  owner.send('start');
  await Promise.all([owner,second].map(c=>c.state(s=>s.HasHand)));
  const spectator=await friend('Watcher',{Code:code,InviteKey:owner.key});
  assert(spectator.s.Watching&&spectator.s.Applying);
  const waiting=await open();
  waiting.send('join',{Nick:'Waiting',Pin,Code:code});
  await waiting.packet('pending');
  await owner.state(m=>m.Applications?.some(a=>a.Nick==='Waiting'));
  owner.send('approve',{Id:owner.s.Applications.find(a=>a.Nick==='Waiting').Id});
  await waiting.state(m=>!m.HasHand);
  const outside=await open();
  outside.send('join',{Nick:'Outside',Pin,Code:code});
  await outside.packet('pending');
  let folder=owner.s.Frame.Actor===0?owner:second;
  const winner=folder===owner?second:owner;
  await winner.refuse(1);
  await folder.ready();
  folder.send('away',{...folder.snapshot,Away:true});
  await Promise.all([folder,winner,spectator].map(p=>p.state(s=>s.Frame?.Settled)));
  assert(!winner.s.Frame.Showdown&&folder.s.Frame.Seats[0].Folded);
  await winner.refuse(3); // The payout has not landed yet.
  await at(winner);
  const stale=winner.snapshot,original=structuredClone(winner.s.Frame),scores=await winner.scores();
  await folder.refuse(1);
  folder.send('away',{...folder.snapshot,Away:false,AwaySequence:folder.s.AwaySequence});
  await folder.state(m=>!m.Members.find(x=>x.Visit===m.YouVisit).Away);
  await spectator.refuse(1);
  await waiting.refuse(2);
  for(const p of [{Id:''},{Id:'a'.repeat(65)},{Hand:0},{Revision:0},{Code:'000000'},{TargetVisit:folder.visit}])
    await winner.refuse(1,p);
  for(const mask of [0,4,-1])await winner.refuse(mask);
  assert([winner,folder,spectator,waiting,outside].every(p=>!p.shows.length));

  // Two players disclose opposite slots simultaneously. A bogus client card
  // value is ignored, since all card identities belong to the room.
  const [firstId]=await Promise.all([
    winner.show(1,1,{Card:-5}),folder.show(2)
  ]);
  await Promise.all([winner.observed(folder,2),folder.observed(winner,1),
    spectator.observed(winner,1),spectator.observed(folder,2)]);
  assert.equal(spectator.shows.length,2);
  const single=[...winner.faces(1),...folder.faces(2)];
  await winner.show(1,1,{Id:firstId});
  await winner.show(1);
  await winner.refuse(2,{Id:firstId});
  await spectator.barrier();
  assert.equal(spectator.shows.length,2,'duplicate re-broadcast');
  expectCards((await spectator.sync()).Shown,single);
  const late=await friend('Late',{Code:code,InviteKey:owner.key});
  expectCards(late.s.Shown,single);assert(!late.shows.length);
  const token=folder.token,visit=folder.visit;
  folder.ws.close();
  folder=await open();
  folder.send('resume',{Code:code,Token:token});
  await folder.state(s=>s.Frame?.Settled);
  assert.equal(folder.visit,visit);assert(folder.s.Earlier.length>0);
  expectCards(folder.s.Shown,single);
  assert(!folder.shows.length,'resume only needs the static faces');
  await folder.show(1,3);
  await late.observed(folder,3);
  expectCards((await winner.sync()).Shown,[...winner.faces(1),...folder.faces(3)]);
  winner.send('preview',{...winner.snapshot,BoardSlot:1});
  const preview=await winner.packet('preview');assert.equal(preview.Preview.Slot,1);
  assert(!spectator.packets.some(p=>p.Type==='preview'));
  assert.deepEqual(await winner.scores(),scores,'a show must not change balances');
  assert.deepEqual(winner.s.Frame,original,'same hand snapshot after disclosure');
  assert.equal(winner.s.Revision,stale.Revision);
  assert(!waiting.shows.length&&!outside.shows.length);
  assert(!waiting.s.Shown&&!outside.s);
  console.log('PASS pre-payout and invalid requests, left and right only, simultaneous reveals, duplicates, spectator, private waiting, preview, scores, reconnect and complement');

  await at(winner,4700); // Accept a late show inside the 5s window.
  await winner.show(2,3);
  await late.observed(winner,3);
  await at(winner,5080); // Still in cleanup, but no longer allowed.
  await winner.refuse(1);
  assert(!(await spectator.sync()).Shown?.length);
  await winner.state(s=>s.Hand===2&&s.HasHand);
  await winner.refuse(1,stale);
  assert(!winner.s.Shown?.length&&!winner.s.Frame.Settled);
  console.log('PASS final 300ms allowed, post-window denial, no bleed to subsequent hand');
}

async function quickPlayer(Nick,watch=false){
  const c=await open();c.send('quickList');
  const listing=await c.packet('quickTables'),table=listing.Tables[0];
  c.send(watch?'quickWatch':'quickSit',{Nick,Code,Guest:listing.Guest,TableRevision:table.Revision,
    SmallBlind:table.SmallBlind,BuyIn:600});
  await c.state();return c;
}

async function quickHands(){
  const a=await quickPlayer('Alex'), b=await quickPlayer('Rose');
  const reserve=await quickPlayer('Mia'), obs=await quickPlayer('Observer',true);
  await a.state(s=>s.HasHand);assert(b.s.HasHand&&reserve.s.Reserved&&obs.s.Watching);
  const folder=a.s.Frame.Actor===0?a:b, winner=a===folder?b:a;
  await folder.act(3);
  await Promise.all([folder,winner,obs,reserve].map(c=>c.state(s=>s.Frame?.Settled)));
  await at(folder);
  await reserve.refuse(1);
  await obs.refuse(2);
  await winner.show(3);
  await Promise.all([obs,reserve,folder].map(c=>c.observed(winner,3)));
  assert.equal(obs.shows.length,1,'both cards in one event');
  await folder.show(1);
  await obs.observed(folder,1);
  const former=winner.visit, name=winner.s.Members.find(m=>m.Visit===former).Nick;
  await winner.leave();
  await obs.state(m=>!m.Members.some(x=>x.Visit===former));
  expectCards(obs.s.Shown,folder.faces(1));
  const replacement=await quickPlayer(name);
  assert(replacement.s.Reserved&&replacement.visit!==former);
  expectCards(replacement.s.Shown,folder.faces(1));
  assert(!replacement.s.Earlier?.length&&!replacement.shows.length);
  await replacement.refuse(3,{TargetVisit:former});
  console.log('PASS one-click double reveal, public queued seat, seat vacated immediately, no transfer to same-name replacement');

  const group=[folder,reserve,replacement];
  await Promise.all(group.map(c=>c.state(m=>m.Hand===2&&m.HasHand&&!m.Watching)));
  assert(group.every(c=>!c.s.Shown?.length));
  const gone=group.find(c=>c.s.Frame.Actor===0);
  await gone.act(3);
  await Promise.all(group.map(c=>c.state(s=>s.Revision===gone.s.Revision)));
  const shove=group.find(c=>c.s.Frame.Actor===0), caller=group.find(c=>c!==shove&&c!==gone);
  await shove.act(7,shove.s.Frame.Seats[0].Chips+shove.s.Frame.Seats[0].Round);
  await caller.state(m=>m.Frame.Actor===0);
  await gone.refuse(2);
  await caller.act(5);
  await obs.state(s=>s.Hand===2&&s.Frame?.AllInRevealed);
  await gone.refuse(2);
  await Promise.all([...group,obs].map(c=>c.state(m=>m.Hand===2&&m.Frame?.Settled)));
  await at(gone);
  assert(gone.s.Frame.Showdown&&gone.s.Frame.Board.length===5);
  await shove.refuse(3);await caller.refuse(3);
  await gone.show(2);
  await obs.observed(gone,2);
  expectCards((await obs.sync()).Shown,gone.faces(2));
  console.log('PASS all-in auto-exposed hands rejected, folded player can show after a complete board and public showdown');
}

async function ordinaryShowdown(){
  const a=await friend('Table'),b=await friend('Check',{Code:a.s.Code});
  await a.state(m=>m.Members.length===2);a.send('start');
  await Promise.all([a,b].map(c=>c.state(m=>m.HasHand)));
  for(let n=0;n<12&&!a.s.Frame.Settled;n++){
    await a.state(s=>s.Frame.Settled||s.Frame.Actor>=0);
    if(a.s.Frame.Settled)break;
    const prev=a.s.Revision;
    await b.state(s=>s.Revision===prev);
    const actor=a.s.Frame.Actor===0?a:b;
    await actor.act(actor.s.Frame.Price===actor.s.Frame.Seats[0].Round?4:5);
    await a.state(s=>s.Revision>prev);
  }
  await Promise.all([a,b].map(c=>c.state(m=>m.Frame.Settled)));
  assert(a.s.Frame.Showdown&&!a.s.Frame.AllInRevealed);
  await at(a);await a.refuse(1);await b.refuse(2);
  assert(!a.shows.length&&!b.shows.length);
  console.log('PASS ordinary showdown respects existing visibility');
}

try{
  await until(async()=>{try{
    const health=await (await fetch('http://'+host+':'+port+'/health')).json();
    return health.protocol===6;
  }catch{return false}},'loopback startup');
  await Promise.all([friendHands(),quickHands(),ordinaryShowdown()]);
  if(wireError)throw wireError;
  for(const client of clients){
    const bad=client.packets.find(m=>['error','seat-error','denied','show-error'].includes(m.Type));
    assert(!bad,'unexpected response: '+bad?.Message);
  }
}finally{
  for(const c of clients)if(c.ws.readyState===WebSocket.OPEN)c.ws.close();
  if(service.exitCode===null){const closed=once(service,'exit');service.kill();await closed}
}
