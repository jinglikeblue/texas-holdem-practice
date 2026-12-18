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
      assert.equal(data.Protocol, 2);
      if (data.Type!=="welcome") assert.ok(!("Pin" in data),"PIN must not be disclosed before admission");
      if (data.Type === "rooms") this.rooms = data.Rooms;
      else if (data.Type === "pending") {
        assert.ok(!data.Token && !data.Members && !data.Frame && !data.Qr && !data.Pin);
        this.pending=true;
      } else if (data.Type === "welcome") {
        assert.match(data.Pin,/^[0-9]{4}$/);
        this.pending=false;
        this.token = data.Token;
        assert.equal(this.token.length, 64);
        assert.equal(data.Invite, "http://127.0.0.1:" + port + "/#/room/" + data.Code);
        assert.ok(Number.isInteger(Math.sqrt(data.Qr.length)) && /^[01]+$/.test(data.Qr));
      } else if (data.Type === "state") {
        assert.ok(!data.Token && !e.data.includes('"Pin"') && !e.data.includes('"Secret"') && !e.data.includes('"Deck"'));
        this.state = data;
        if (data.HasHand) {
          const { Seats, Board, Showdown, Settled, AllInRevealed } = data.Frame;
          if (AllInRevealed && !Settled) {
            assert.equal(data.Frame.Actor,-1);
            assert.ok(Seats.filter(s=>!s.Folded && s.Chips>0).length<=1);
            assert.ok(Seats.every(s=>s.Round===0));
          }
          assert.ok(Seats[0].First >= 0 && Seats[0].Second >= 0);
          assert.equal(data.Names[0], data.Members.find(m => m.Id === data.You).Nick);
          for (const p of Seats.slice(1)) {
            const visible = (AllInRevealed || (Settled && Showdown)) && !p.Folded;
            assert.equal(p.First >= 0, visible);
            assert.equal(p.Second >= 0, visible);
          }
          assert.ok([0, 3, 4, 5].includes(Board.length));
        }
      } else if (data.Type === "error") this.error = data.Message;
    });
    await once(this.socket, "open");
    this.send(command);
    await wait(() => this.error || this.pending || this.rooms || this.state, "handshake");
    return this;
  }
  send(data) {
    this.error = null;
    this.socket.send(JSON.stringify({ Protocol: 2, Id: String(++seq), ...(data.Op==="create"?{Pin:"0427"}:{}), ...data }));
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
// A pending request is expected only when a game is already running.
async function apply(code,Nick,Pin="0427") {
  const guest=await new Client().open({Op:"join", Code:code, Nick, Pin});
  assert.ok(guest.pending && !guest.state && !guest.token,guest.error||"admission bypass");
  return guest;
}
async function decide(host,guest,Nick,accept=true) {
  await wait(()=>host.state.Applicant===Nick,"request from "+Nick);
  const request=host.state.RequestId;
  assert.ok(request && host.state.PendingCount>0);
  host.send({Op:accept?"approve":"reject",Id:request});
  await wait(()=>guest.error||guest.state,"approval response");
  if (accept) assert.ok(guest.state && guest.token,guest.error);
  else assert.ok(/拒绝/.test(guest.error) && !guest.token && !guest.state);
  await wait(()=>host.state.RequestId!==request,"host queue updated");
  return request;
}
async function join(code,Nick,Pin="0427") {
  const host=[...live].find(c=>c.state?.Code===code && c.state.You===c.state.Host);
  assert.ok(host);
  if (!host.state.Playing) {
    const guest=await connect({Op:"join",Code:code,Nick,Pin});
    assert.ok(!guest.pending && guest.token && !guest.state.Playing);
    assert.ok(guest.state.Members.find(m=>m.Id===guest.state.You).Ready, "new seat should be ready");
    await wait(()=>host.state.Members.some(m=>m.Id===guest.state.You),"idle admission");
    assert.ok(!host.state.RequestId && !host.state.PendingCount);
    return guest;
  }
  const guest=await apply(code,Nick,Pin);
  await decide(host,guest,Nick);
  assert.ok(guest.state.Members.find(m=>m.Id===guest.state.You).Ready,"late seat should be ready");
  return guest;
}
async function list() {
  const c=await new Client().open({Op:"list"});
  const rows=c.rooms;
  assert.ok(Array.isArray(rows) && !c.token && !c.state);
  for (const row of rows)
    assert.deepEqual(Object.keys(row).sort(),["Capacity","Code","Count","HostName","Playing"]);
  c.close(); return rows;
}

async function admissionChecks(){
  for (const Pin of ["","123","12345","十二三四","1a34"])
    await deny({Op:"create",Capacity:4,Pin},/口令/);
  const owner=await connect({Op:"create",Capacity:9,Nick:"小雨"});
  const code=owner.state.Code;
  assert.ok((await list()).some(r=>r.HostName==="小雨" && r.Code===code && r.Capacity===9 && r.Count===1));
  for(const Pin of ["","123","12345","123x","0000"])
    await deny({Op:"join",Code:code,Nick:"Jack",Pin},/口令/);
  const group=[owner,await join(code,"Rose")];
  assert.ok(owner.state.Members.every(m=>m.Ready) && !owner.state.Playing);
  await ready(group);
  await deny({Op:"join",Code:code,Nick:"Jack",Pin:"0000"},/口令/);
  assert.ok(!owner.state.RequestId && owner.state.Members.length===2);
  const denied=await apply(code,"小明");
  await denied.reject({Op:"start"},/等待房主/);
  denied.error=null;
  const rejectedId=await decide(owner,denied,"小明",false);
  denied.close();
  await owner.reject({Op:"approve",Id:rejectedId},/失效/);
  const withdrawn=await apply(code,"撤回");
  await wait(()=>owner.state.Applicant==="撤回","pending cancel");
  withdrawn.close(true);
  await wait(()=>!owner.state.RequestId,"cancelled application");
  const third=await apply(code,"林青");
  await wait(()=>owner.state.Applicant==="林青","host-only details");
  assert.ok(!group[1].state.RequestId && !group[1].state.Applicant);
  await group[1].reject({Op:"approve",Id:owner.state.RequestId},/房主/);
  await decide(owner,third,"林青");group.push(third);
  for(const n of ["Kai","Jo","豌豆","Tina","Sam"])group.push(await join(code,n));
  const [last,extra]=[await apply(code,"九号"),await apply(code,"补位")];
  await wait(()=>owner.state.PendingCount===2,"two competing applicants");
  await decide(owner,last,"九号");group.push(last);
  await wait(()=>extra.error,"full table second applicant refused");
  assert.ok(/满/.test(extra.error)&&!extra.token);extra.close();
  await delay(800);
  group[owner.state.Frame.Actor].act(3);
  await wait(()=>group.every(p=>p.state.Hand===2 && p.state.HasHand),"auto-ready next hand with nine seats",9500);
  const v=owner.state;
  assert.equal(v.Names.length,9);
  validate(group);
  const turn=group[v.Frame.Actor], other=group.find(c=>c!==turn&&c!==owner);
  const slot=other.state.You;
  await delay(1180);
  other.close(true);
  await wait(()=>owner.state.Revision>v.Revision && turn.state.Revision>v.Revision,"out-of-turn departure");
  assert.ok(turn.state.Frame.Actor===0 && owner.state.Frame.Seats[group.indexOf(other)].Folded);
  assert.equal(owner.state.Members.length,8);
  assert.ok((await list()).some(r=>r.Code===code && r.Count===8 && r.Playing));
  const departedRevision=owner.state.Revision;
  const late=await join(code,"替补");
  assert.equal(late.state.You,slot);
  assert.ok(!late.state.HasHand && !late.state.Frame && !late.state.Names && late.state.Members.find(m=>m.Id===slot).Ready);
  assert.equal(owner.state.Revision,departedRevision);
  await deny({Op:"resume",Code:code,Token:other.token},/保留时间/);
  await wait(()=>turn.state.Revision===departedRevision,"same actor");
  turn.act(3);
  await wait(()=>owner.state.Revision>departedRevision,"action while admission open");
  for (const c of group) if(live.has(c)) c.close(true);
  late.close(true);

  // A new host inherits outstanding applications. A free check is still a fold on voluntary exit.
  const h=await connect({Op:"create",Capacity:3,Nick:"王小明"});
  const g=await join(h.state.Code,"Grace");
  await ready([h,g]);
  const sub=await apply(h.state.Code,"李白");
  await wait(()=>h.state.Applicant==="李白","transferable request");
  h.close(true);
  await wait(()=>g.state.Host===g.state.You && g.state.Applicant==="李白","host transfer with queue");
  await decide(g,sub,"李白");
  await wait(()=>g.state.Hand===2 && sub.state.HasHand,"host transfer to next hand",9500);
  const carry=await apply(h.state.Code,"晚到");
  const [small,big]=g.state.Frame.Actor===0?[g,sub]:[sub,g];
  await delay(840);
  small.act(5);
  await wait(()=>big.state.Frame.Actor===0,"free check");
  assert.equal(big.state.Frame.Price,big.state.Frame.Seats[0].Round);
  big.close(true);
  await wait(()=>small.state.Frame.Seats[1].Folded,"immediate fold when checking is free");
  assert.match(small.state.Frame.Event,/离桌弃牌/);
  await wait(()=>small.state.Frame.Settled,"walk paid");
  assert.equal(small.state.Frame.Seats[0].Award,20);
  await wait(()=>carry.state && !carry.state.Playing,"pending join at end of game",8500);
  assert.ok(carry.state.Members.find(m=>m.Id===carry.state.You).Ready && !carry.state.HasHand);
  carry.close(true); small.close(true);
  console.log("PASS mandatory PIN, direct ready admission when idle, host review in play, end-of-table queue, 9 seats and transfers");
}

async function deny(cmd, expected) {
  const c = await new Client().open(cmd);
  assert.match(c.error, expected);
  assert.ok(!c.token && !c.pending);
  assert.equal(c.state, undefined);
  c.close();
}
async function ready(group) {
  await wait(()=>group.every(p=>p.state.Members.length===group.length && p.state.Members.every(m=>m.Ready)), "automatic ready");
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
  assert.equal(health.protocol,2);
  await deny({Op:"create",Capacity:1},/人数/);
  await deny({Op:"create",Capacity:10},/人数/);
  if(process.argv.includes("--lobby")) await admissionChecks();
  await deny({Op:"create",Capacity:3,Nick:"<x>"},/昵称/);
  await deny({Op:"create",Capacity:3,Protocol:99},/版本/);
  const a=await connect({Op:"create",Nick:"Jack",Capacity:3,Pin:"2940"});
  const code=a.state.Code;
  await deny({Op:"join",Code:code,Pin:"9999"},/口令/);
  await deny({Op:"join",Code:code,Pin:"2940",Nick:"jACK"},/昵称/);
  const b=await join(code,"Rose","2940");
  await b.reject({Op:"start"},/房主/);
  b.send({Op:"ready",Ready:false});
  await wait(()=>a.state.Members.some(m=>!m.Ready),"cancel automatic ready");
  await a.reject({Op:"start"},/准备/);
  b.send({Op:"ready",Ready:true});
  await ready([a,b]);
  const outsider=await join(code,"Mia","2940");
  assert.ok(outsider.state.Playing && !outsider.state.HasHand && !outsider.state.Frame);
  await deny({Op:"join",Code:code,Pin:"2940",Nick:"Ivy"},/满/);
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
    // A brief disconnect after going all in preserves eligibility. A third player
    // folds and must stay hidden, including in a mid-payout reconnect snapshot.
    const dealer=await connect({Op:"create",Capacity:3,Nick:"Ivy"});
    const trio=[dealer,await join(dealer.state.Code,"Al"),await join(dealer.state.Code,"Max")];
    await ready(trio);
    await delay(950);
    const i=dealer.state.Frame.Actor, [pusher,caller,folder]=[i,(i+1)%3,(i+2)%3].map(k=>trio[k]);
    const key=pusher.state.You, previous=dealer.state.Revision;
    pusher.act(7,1000);
    await wait(()=>trio.every(c=>c.state.Revision>previous),"all-in push");
    pusher.close();
    await wait(()=>caller.state.Members.some(m=>m.Id===key && !m.Connected),"reserved all-in");
    const returned=await connect({Op:"resume",Code:caller.state.Code,Token:pusher.token});
    await delay(420);
    caller.act(5);
    await wait(()=>folder.state.Frame.Actor===0,"action on last player");
    assert.ok(!folder.state.Frame.AllInRevealed && folder.state.Frame.Seats.slice(1).every(s=>s.First<0));
    await delay(420);
    folder.act(3);
    await wait(()=>caller.state.Frame.AllInRevealed && folder.state.Frame.AllInRevealed,"live exposure before flop");
    const reveal=caller.state.Frame;
    assert.ok(!reveal.Settled && !reveal.Board.length && reveal.Seats[2].First>=0 && reveal.Seats[1].First<0);
    assert.ok(folder.state.Frame.Seats.every(s=>s.First>=0));
    const exposedAt=Date.now();
    await wait(()=>caller.state.Frame.Board.length===3,"flop after exposed hands");
    assert.ok(Date.now()-exposedAt>=300 && caller.state.Frame.Seats[2].First===reveal.Seats[2].First);
    await wait(()=>caller.state.Frame.Settled,"all-in runout",10000);
    const end=caller.state.Frame;
    assert.ok(end.Showdown && end.Seats[1].Folded && !end.Seats[2].Folded);
    assert.equal(end.Seats[2].Paid,1000);
    assert.equal(end.Seats.reduce((s,p)=>s+p.Chips,0),3000);
    assert.equal(end.Seats[1].Award,0);
    assert.ok(end.Seats[1].First<0 && end.Seats[2].First>=0);
    await wait(()=>returned.state.Frame.Settled,"all-in recovery");
    returned.close(true);
    const backup=caller.token;
    caller.close();
    const back=await connect({Op:"resume",Code:dealer.state.Code,Token:backup});
    assert.ok(back.state.Frame.Settled && back.state.Earlier.length>=6);
    const frames=back.state.Earlier, firstShown=frames.findIndex(f=>f.AllInRevealed);
    assert.ok(firstShown>0 && frames.slice(0,firstShown).every(f=>f.Seats.slice(1).every(s=>s.First<0 && s.Second<0)));
    assert.deepEqual(frames.slice(firstShown).map(f=>f.Board.length),[0,3,4,5]);
    assert.ok(frames.slice(firstShown).every(f=>f.Seats[1].First<0 && f.Seats[1].Second<0 &&
      f.Seats[2].First===reveal.Seats[2].First && f.Seats[2].Second===reveal.Seats[2].Second));
    assert.deepEqual(back.state.Frame,end);
    await wait(()=>!back.state.Playing || back.state.Hand===2,"next hand or lobby",8500);
    assert.ok(!back.state.Members.some(m=>m.Id===key));
    if (back.state.HasHand) assert.equal(back.state.Frame.Seats[0].Chips+back.state.Frame.Seats[0].Paid,end.Seats[0].Chips);
    back.close(true); folder.close(true);
    console.log("PASS all-in reconnect, early reveal then 3/1/1, folded privacy, mid-payout recovery, remaining stacks");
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
