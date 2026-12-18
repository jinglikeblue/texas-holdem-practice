// End-to-end WebSocket tests for a local disposable room service. Uses Node 22+ built-ins only.
import assert from "node:assert/strict";
import { once } from "node:events";
import { setTimeout as delay } from "node:timers/promises";

const port = Number(process.argv[2] || 18765);
const endpoint = "ws://127.0.0.1:" + port + "/ws";
const live = new Set();
let seq = 0;

class Client {
  async open(command) {
    this.socket = new WebSocket(endpoint);
    live.add(this);
    this.socket.addEventListener("message", e => {
      const data = JSON.parse(e.data);
      assert.equal(data.Protocol, 1);
      if (data.Type === "welcome") {
        this.token = data.Token;
        assert.equal(this.token.length, 64);
        assert.equal(data.Invite, "http://127.0.0.1:" + port + "/#/room/" + data.Code);
        assert.ok(Number.isInteger(Math.sqrt(data.Qr.length)) && /^[01]+$/.test(data.Qr));
      } else if (data.Type === "state") {
        assert.ok(!data.Token && !e.data.includes('"Pin"') && !e.data.includes('"Secret"') && !e.data.includes('"Deck"'));
        this.state = data;
        if (data.HasHand) {
          const { Seats, Board, Showdown, Settled } = data.Frame;
          assert.ok(Seats[0].First >= 0 && Seats[0].Second >= 0);
          assert.equal(data.Names[0], data.Members.find(m => m.Id === data.You).Nick);
          for (const p of Seats.slice(1)) {
            const visible = Settled && Showdown && !p.Folded;
            assert.equal(p.First >= 0, visible);
            assert.equal(p.Second >= 0, visible);
          }
          assert.ok([0, 3, 4, 5].includes(Board.length));
        }
      } else if (data.Type === "error") this.error = data.Message;
    });
    await once(this.socket, "open");
    this.send(command);
    await wait(() => this.error || this.state, "handshake");
    return this;
  }
  send(data) {
    this.error = null;
    this.socket.send(JSON.stringify({ Protocol: 1, Id: String(++seq), ...data }));
  }
  act(Action,Target=0) {
    const {Hand,Revision} = this.state;
    const cmd = { Op:"act", Hand, Revision, Action, Target };
    this.send(cmd);
    return cmd;
  }
  async reject(data, expected) {
    this.send(data);
    await wait(() => this.error, "rejection");
    assert.match(this.error, expected);
  }
  close(leave=false) {
    if (leave && this.socket.readyState === WebSocket.OPEN) this.send({Op:"leave"});
    this.socket.close();
    live.delete(this);
  }
}
async function wait(predicate, what, ms=6000) {
  const start = Date.now();
  while (!predicate()) {
    if (Date.now()-start>ms) throw new Error("timeout: "+what+" "+JSON.stringify([...live].map(c=>[c.error,c.state?.Revision,c.state?.Frame?.Actor])));
    await delay(15);
  }
}
async function connect(cmd) {
  const c = await new Client().open(cmd);
  assert.ok(c.state, c.error || "expected state");
  return c;
}
async function join(code, Nick, Pin="") {
  return connect({Op:"join", Code:code, Nick, Pin});
}
async function deny(cmd, expected) {
  const c = await new Client().open(cmd);
  assert.match(c.error, expected);
  assert.equal(c.state, undefined);
  c.close();
}
async function ready(group) {
  for (const p of group) p.send({Op:"ready",Ready:true});
  await wait(()=>group.every(p=>p.state.Members.every(m=>m.Ready)), "ready");
  group[0].send({Op:"start"});
  await wait(()=>group.every(p=>p.state.HasHand),"start");
}
function validate(group) {
  const first = group[0].state;
  const {Seats, Board, Pot, Actor, Button, Settled, Pots} = first.Frame;
  const n = Seats.length;
  assert.equal(new Set(group.flatMap(p => [p.state.Frame.Seats[0].First, p.state.Frame.Seats[0].Second]).concat(Board)).size,n*2+Board.length);
  for (let i=0;i<n;i++) {
    const packet=group[i].state, v=packet.Frame;
    assert.equal(v.Actor,Actor<0?-1:(Actor+n-i)%n);
    assert.equal(v.Button,(Button+n-i)%n);
    assert.equal(v.Pot,Pot);
    assert.deepEqual(v.Board,Board);
    for (let j=0;j<n;j++) {
      assert.equal(packet.Names[j],first.Names[(i+j)%n]);
      for (const key of ["Chips","Paid","Round","Award","Refund","Folded"]) assert.equal(v.Seats[j][key],Seats[(i+j)%n][key]);
    }
    if (Settled) for (let j=0;j<Pots.length;j++)
      assert.deepEqual(v.Pots[j].Winners,Pots[j].Winners.map(s=>(s+n-i)%n));
  }
}
async function play(group, raise) {
  const num=group[0].state.Hand;
  for(let step=0;step<80;step++) {
    const s=group[0].state, v=s.Frame;
    assert.equal(s.Hand,num);
    validate(group);
    if (v.Settled) {
      assert.equal(v.Seats.reduce((n,x)=>n+x.Award+x.Refund-x.Paid,0),0);
      return;
    }
    if (v.Actor >= 0) {
      await delay(step===0 ? 920 : v.Event.startsWith("发出翻牌") ? 670 : 400);
      const p=group[v.Actor];
      const owe=v.Price-v.Seats[v.Actor].Round;
      if (raise && !step) {
        const other=group[(v.Actor+1)%group.length];
        await other.reject({Op:"act",Hand:num,Revision:s.Revision,Action:4},/等待/);
        await p.reject({Op:"act",Hand:num,Revision:s.Revision,Action:7,Target:11},/无效/);
        const repeat=p.act(7,30);
        await wait(()=>p.state.Revision>s.Revision, "raise");
        await p.reject(repeat,/更新/);
      } else p.act(owe>0?5:4);
    }
    await wait(()=>group.every(c=>c.state.Revision>s.Revision), "action/advance");
  }
  throw Error("hand loop");
}

try {
  const health=await (await fetch("http://127.0.0.1:"+port+"/health")).json();
  assert.equal(health.protocol,1);
  await deny({Op:"create",Capacity:1},/人数/);
  await deny({Op:"create",Capacity:7},/人数/);
  await deny({Op:"create",Capacity:3,Nick:"<x>"},/昵称/);
  await deny({Op:"create",Capacity:3,Protocol:99},/版本/);
  const a=await connect({Op:"create",Nick:"Jack",Capacity:3,Pin:"2940"});
  const code=a.state.Code;
  await deny({Op:"join",Code:code,Pin:"9999"},/口令/);
  await deny({Op:"join",Code:code,Pin:"2940",Nick:"jACK"},/昵称/);
  const b=await join(code,"Rose","2940");
  await b.reject({Op:"start"},/房主/);
  await a.reject({Op:"start"},/准备/);
  await ready([a,b]);
  const outsider=await join(code,"Mia","2940");
  assert.ok(outsider.state.Playing && !outsider.state.HasHand && !outsider.state.Frame);
  await deny({Op:"join",Code:code,Pin:"2940",Nick:"Ivy"},/满/);
  outsider.send({Op:"ready",Ready:true});
  await play([a,b],true);
  const settled=Date.now();
  await wait(()=>outsider.state.HasHand&&a.state.Hand===2&&b.state.Hand===2,"next deal",8500);
  assert.ok(Date.now()-settled>=5000);
  validate([a,b,outsider]);
  console.log("PASS invite, PIN, permissions, legal turns, duplicate rejection, privacy, showdown, hold, late seating");
  const own=b.state.Frame.Seats[0].First;
  const token=b.token;
  b.close();
  await wait(()=>a.state.Members.some(m=>!m.Connected),"disconnected");
  const resumed=await connect({Op:"resume",Code:code,Token:token});
  assert.equal(resumed.state.Frame.Seats[0].First,own);
  assert.equal(resumed.state.Revision,a.state.Revision);
  assert.notEqual(resumed.token,token);
  await deny({Op:"resume",Code:code,Token:token},/保留时间/);
  await play([a,resumed,outsider],false);
  a.close(true);
  await wait(()=>resumed.state.Host===resumed.state.You,"host transfer");
  console.log("PASS three seats, resume, rotated board and pot indices, host transfer");
  const six=[await connect({Op:"create",Capacity:6,Nick:"Kai"})];
  for (const nick of ["Jo","Sue","Mark","Ben","Paul"]) six.push(await join(six[0].state.Code,nick));
  await ready(six);
  await play(six,true);
  console.log("PASS six independent views, isolated rooms, live deal through payout");
  if (process.argv.includes("--long")) {
    for (let n=2;n<=10;n++) {
      const stacks=six.map(p=>p.state.Frame.Seats[0].Chips);
      const dealer=six[0].state.Frame.Button;
      await wait(()=>six.every(c=>c.state.Hand===n),"next six-seat hand",8500);
      assert.equal(six[0].state.Frame.Button,(dealer+1)%6);
      for (const [i,p] of six.entries()) {
        const mine=p.state.Frame.Seats[0];
        assert.equal(mine.Chips+mine.Paid,stacks[i]);
      }
      await play(six,false);
      assert.equal(six[0].state.Frame.Seats.reduce((s,p)=>s+p.Chips,0),6000);
      console.log("PASS uninterrupted six-seat hand",n);
    }
  }
  if (process.argv.includes("--all-in")) {
    // The player who leaves after going all in remains eligible. A third player
    // folds and must stay hidden, including in a mid-payout reconnect snapshot.
    const dealer=await connect({Op:"create",Capacity:3,Nick:"Ivy"});
    const trio=[dealer,await join(dealer.state.Code,"Al"),await join(dealer.state.Code,"Max")];
    await ready(trio);
    await delay(950);
    const i=dealer.state.Frame.Actor, [pusher,caller,folder]=[i,(i+1)%3,(i+2)%3].map(k=>trio[k]);
    const key=pusher.state.You, previous=dealer.state.Revision;
    pusher.act(7,1000);
    await wait(()=>trio.every(c=>c.state.Revision>previous),"all-in push");
    pusher.close(true);
    await wait(()=>caller.state.Members.some(m=>m.Id===key && m.Left),"retired all-in");
    await delay(420);
    caller.act(5);
    await wait(()=>folder.state.Frame.Actor===0,"action on last player");
    await delay(420);
    folder.act(3);
    await wait(()=>caller.state.Frame.Settled,"all-in runout",10000);
    const end=caller.state.Frame;
    assert.ok(end.Showdown && end.Seats[1].Folded && !end.Seats[2].Folded);
    assert.equal(end.Seats[2].Paid,1000);
    assert.equal(end.Seats.reduce((s,p)=>s+p.Chips,0),3000);
    assert.equal(end.Seats[1].Award,0);
    assert.ok(end.Seats[1].First<0 && end.Seats[2].First>=0);
    const backup=caller.token;
    caller.close();
    const back=await connect({Op:"resume",Code:dealer.state.Code,Token:backup});
    assert.ok(back.state.Frame.Settled && back.state.Earlier.length>=6);
    assert.ok(back.state.Earlier.every(frame=>frame.Seats.slice(1).every(s=>s.First<0 && s.Second<0)));
    assert.deepEqual(back.state.Frame,end);
    await wait(()=>!back.state.Playing || back.state.Hand===2,"next hand or lobby",8500);
    assert.ok(!back.state.Members.some(m=>m.Id===key));
    if (back.state.HasHand) assert.equal(back.state.Frame.Seats[0].Chips+back.state.Frame.Seats[0].Paid,end.Seats[0].Chips);
    back.close(true); folder.close(true);
    console.log("PASS all-in exit, folded privacy, mid-payout recovery, remaining stacks");
  }
  if(process.argv.includes("--expiry")){
    // Exercise the real inactivity policy, without speeding up time in the server.
    const reserved=await connect({Op:"create",Capacity:2,Nick:"Ash"});
    const friend=await join(reserved.state.Code,"Bea");
    await ready([reserved,friend]);
    const actors=[reserved,friend], gone=actors[reserved.state.Frame.Actor], kept=actors[1-reserved.state.Frame.Actor];
    const expected=six[0].state.Hand+(six[0].state.Frame.Settled ? 1 : 0);
    const id=kept.state.Revision;
    gone.close();
    await wait(()=>kept.state.Members.some(m=>!m.Connected),"reserved seat");
    await delay(29000);
    assert.equal(kept.state.Revision,id);
    await wait(()=>kept.state.Frame.Settled,"expired player folds",6000);
    assert.ok(!kept.state.Frame.Showdown && kept.state.Frame.Seats[1].Folded && kept.state.Frame.Seats[0].Award>0);
    await deny({Op:"resume",Code:kept.state.Code,Token:gone.token},/保留时间/);
    await wait(()=>!kept.state.Playing,"lobby after grace",8500);
    assert.equal(kept.state.Host,kept.state.You);
    assert.equal(six[0].state.Hand,expected);
    assert.equal(six[0].state.Frame.Board.length,0);
    console.log("PASS 30-second reconnect grace, automatic fold, host succession, no live-player timeout");
  }
} finally {
  for (const c of live) c.close(true);
}
