// End-to-end WebSocket tests for a local disposable room service. Uses Node 22+ built-ins only.
import assert from "node:assert/strict";
import { once } from "node:events";
import { setTimeout as delay } from "node:timers/promises";

const port = Number(process.argv[2] || 18765);
const endpoint = "ws://127.0.0.1:" + port + "/ws";
const live = new Set();
let seq = 0;

class Client {
  pongs=[];
  reactions=[];
  cooldownReplies=[];
  previews=[];
  async open(command) {
    this.socket = new WebSocket(endpoint);
    live.add(this);
    this.socket.addEventListener("message", e => {
      const data = JSON.parse(e.data);
      assert.equal(data.Protocol, 6);
      if (data.Type!=="welcome") assert.ok(!("Pin" in data) && !("Invite" in data) && !("InviteKey" in data),
        "the PIN and invitation must not be disclosed before admission");
      if(data.Type==="reaction"){
        assert.ok(!data.Token&&!data.Frame&&!data.Names&&!data.Members&&!data.Earlier&&!data.Message);
        this.reactions.push(data);
      }
      else if(["reaction-error","reaction-status"].includes(data.Type)){
        assert.ok(data.HasReactionCooldown && data.ReactionCooldownMs>=0);
        assert.ok(!data.Token&&!data.Frame&&!data.Members&&!data.BuyIns&&!data.ReactionId);
        this.cooldownReplies.push(data);
        if(data.Type==="reaction-error")this.error=data.Message;
      }
      else if(["apply-error","denied"].includes(data.Type))this.error=data.Message;
      else if(data.Type==="preview"){
        assert.ok(!data.Frame&&!data.Names&&!data.Token&&data.Preview.Slot>=1&&data.Preview.Slot<=5);
        this.previews.push(data.Preview);
      }
      else if (data.Type === "pong") {
        assert.ok(!data.Frame && !data.Members && !data.Token && !data.Nick && !data.Code);
        this.probed = true; this.pongs.push(data.RequestId);
      }
      else if (data.Type === "leaders") {
        assert.equal(data.QuickRanks,true,"legacy friend scores must not masquerade as quick rankings");
        // The public list shares a game socket, but never carries a private room snapshot.
        assert.ok(Array.isArray(data.Leaders) && data.Leaders.length <= 100);
        assert.ok(data.Leaders.every(row => row.Nick && row.Profit > 0));
        assert.ok(!data.Token && !data.Frame && !data.BuyIns && !data.Members && !data.Earlier && !data.Preview);
        this.standings = data;
      }
      else if (data.Type === "rooms") this.rooms = data.Rooms;
      else if (data.Type === "pending") {
        assert.ok(!data.Token && !data.Members && !data.Frame && !data.Qr && !data.Pin);
        this.pending=true;
      } else if (data.Type === "welcome") {
        this.pending=false;
        this.token = data.Token;
        assert.equal(this.token.length, 64);
        if(!data.Invite){
          assert.ok(!data.Pin&&!data.Qr);
          this.inviteKey=null;
          return;
        }
        assert.match(data.Pin,/^[0-9]{4}$/);
        const base = "http://127.0.0.1:" + port + "/#/room/" + data.Code + "/";
        assert.ok(data.Invite.startsWith(base));
        this.inviteKey=data.Invite.slice(base.length);
        assert.match(this.inviteKey,/^[0-9A-F]{32}$/);
        assert.ok(Number.isInteger(Math.sqrt(data.Qr.length)) && /^[01]+$/.test(data.Qr));
      } else if (data.Type === "scores") {
        assert.ok(!data.Token && !data.Members && !data.Qr && !data.Names && !data.Frame && !data.Earlier);
        assert.ok(!/"(First|Second|Secret|Deck|Board|Pin|Invite|Token)"/.test(e.data),"private data in room report");
        this.parts.push(...data.BuyIns);
        if(!data.MoreScores)this.rows=this.parts;
      } else if (data.Type === "state") {
        assert.ok(!data.BuyIns&&!data.Preview,"history and preview replies are separate");
        assert.ok(!data.Token && !e.data.includes('"Pin"') && !e.data.includes('"Secret"') && !e.data.includes('"Deck"'));
        if (data.Host !== data.You || data.Watching)
          assert.ok(!data.Applications && !data.RequestId && !data.Applicant && !data.PendingCount, "private queue");
        if (data.Applications) {
          assert.equal(data.Applications.length, data.PendingCount);
          assert.equal(new Set(data.Applications.map(r=>r.Id)).size,data.PendingCount);
          assert.equal(data.RequestId,data.Applications[0].Id);
          assert.equal(data.Applicant,data.Applications[0].Nick);
          for (const r of data.Applications) assert.deepEqual(Object.keys(r).sort(),["Id","Nick"]);
        }
        this.state = data;
        if (data.HasHand) {
          const { Seats, Board, Showdown, Settled, AllInRevealed } = data.Frame;
          const ranked=Seats.slice().sort((a,b)=>b.Paid-a.Paid);
          const uncalled=AllInRevealed&&!Settled&&!ranked[0].Folded ? ranked[0].Paid-ranked[1].Paid : 0;
          assert.equal(data.Pools.reduce((a,p)=>a+p.Amount,0),data.Frame.Pot-uncalled-(Settled?0:Seats.reduce((a,p)=>a+p.Round,0)));
          for(const [n,pool] of data.Pools.entries()){
            assert.ok(pool.Amount>0&&pool.Eligible>0&&pool.Floor===(n?data.Pools[n-1].Ceiling:0));
            if(Settled)assert.equal(data.Frame.Pots[n].Amount,pool.Amount,"pool matches payout");
            for(let j=0;j<Seats.length;j++)if(pool.Eligible&(1<<j))assert.ok(!Seats[j].Folded);
          }
          if(Settled)assert.equal(data.Pools.length,data.Frame.Pots.length);
          assert.ok(!("PublicPools" in data.Frame),"single source of public amounts");
          if (AllInRevealed && !Settled) {
            assert.equal(data.Frame.Actor,-1);
            assert.ok(Seats.filter(s=>!s.Folded && s.Chips>0).length<=1);
            assert.ok(Seats.every(s=>s.Round===0));
          }
          if(data.Watching){
            assert.equal(data.You,0);assert.ok(data.Frame.Spectating && !data.Frame.CanRaise);
            assert.ok(!data.Earlier?.length);
          }else{
            assert.ok(Seats[0].First >= 0 && Seats[0].Second >= 0);
            assert.equal(data.Names[0], data.Members.find(m => m.Id === data.You).Nick);
          }
          for (const p of Seats.slice(data.Watching?0:1)) {
            const visible = (AllInRevealed || (Settled && Showdown)) && !p.Folded;
            assert.equal(p.First >= 0, visible);
            assert.equal(p.Second >= 0, visible);
          }
          assert.ok([0, 3, 4, 5].includes(Board.length));
        }
      } else if (data.Type === "error") this.error = data.Message;
      else if (data.Type === "removed") this.removed=data.Message;
    });
    await once(this.socket, "open");
    this.send(command);
    await wait(() => this.error || this.pending || this.rooms || this.state || this.probed, "handshake");
    return this;
  }
  send(data) {
    this.error = null;
    this.socket.send(JSON.stringify({ Protocol: 6, Id: String(++seq), ...(data.Op==="create"?{Pin:"0427"}:{}), ...data }));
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
  async scores() {
    this.parts=[];this.rows=null;
    this.send({Op:"scores"});
    await wait(()=>this.rows||this.error,"score snapshot");
    assert.ok(this.rows,this.error);
    assert.equal(this.rows.reduce((n,r)=>n+r.Balance+r.CashOut+r.Pending-r.Amount,0),0,"room chips conserved");
    return this.rows;
  }
  async leaders() {
    const Id = "table-" + (++seq);
    const turn = () => ["Hand", "Revision", "TurnId", "YouVisit", "CanScore"].map(k => this.state[k]);
    const before = turn();
    this.standings = null;
    this.send({Op:"leaders", Id});
    await wait(() => this.standings || this.error, "standings on an active room socket");
    assert.equal(this.standings?.RequestId, Id, this.error || "response for the current panel");
    assert.deepEqual(turn(), before, "reading the leaderboard must not change the turn or identity");
    return this.standings.Leaders;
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
    assert.ok(guest.state.Members.every(m=>!("Ready" in m)), "no ready flag in lobby");
    await wait(()=>host.state.Members.some(m=>m.Id===guest.state.You),"idle admission");
    assert.ok(!host.state.RequestId && !host.state.PendingCount);
    return guest;
  }
  const guest=await apply(code,Nick,Pin);
  await decide(host,guest,Nick);
  assert.ok(guest.state.Members.find(m=>m.Id===guest.state.You).Waiting,"approval reserves a seat");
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

// A timing reply belongs only to the caller, including during admission.
async function pingChecks(){
  const host=await connect({Op:"create",Nick:"PingHost",Capacity:5});
  const Code=host.state.Code, seated=await join(Code,"Guest");
  await startGroup([host,seated]);
  const pending=await apply(Code,"Queued");
  const watcher=await connect({Op:"join",Code,InviteKey:host.inviteKey,Nick:"Watcher"});
  await wait(()=>host.state.PendingCount===2,"ping test queue");
  const {Revision,TurnId,RequestId}=host.state;
  for(const c of [host,pending,watcher]){
    for(const Id of ["p1",null,"p2","x".repeat(65)])c.send({Op:"ping",Id});
    await wait(()=>c.pongs.length===4,"only the requesting socket gets pongs");
    assert.deepEqual(c.pongs,["p1",undefined,"p2",undefined]);
  }
  assert.deepEqual(seated.pongs,[]);assert.ok(!pending.state);
  assert.equal(host.state.Revision,Revision);assert.equal(host.state.TurnId,TurnId);
  assert.equal(host.state.RequestId,RequestId);assert.equal(host.state.PendingCount,2);
  for(const c of [host,pending,watcher,seated])c.close(true);
  console.log("PASS private ping ids in play, PIN queue, observer and old heartbeats, stable turn and admissions");
}

// Match the Windows client's probe and single create on the same socket. Use a
// disposable, loopback-only --embedded process so other tables never affect this test.
async function embeddedChecks(){
  const host=await new Client().open({Op:"ping"});
  assert.ok(host.probed && !host.state && !host.token);
  assert.deepEqual(await list(),[]);
  host.send({Op:"create",Capacity:4,Nick:"Lake"});
  await wait(()=>host.state,"create after probe");
  const code=host.state.Code, next=await join(code,"Rain");
  host.close(true);
  await wait(()=>next.state.Host===next.state.You,"inherited table survives original client");
  const token=next.token;
  next.close();
  // A single disconnected player has 30 seconds to return, longer than the idle limit.
  await delay(16500);
  const resumed=await connect({Op:"resume",Code:code,Token:token});
  assert.equal(resumed.state.Members.length,1);
  assert.equal(resumed.state.You,resumed.state.Host);
  resumed.close(true);
  console.log("PASS embedded probe, one create, host handoff and reconnect after 16.5s");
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
  assert.ok(owner.state.CanStart && !owner.state.Playing);
  await startGroup(group);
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
  await last.reject({Op:"ready",Ready:false},/未识别/);
  assert.ok(!last.state.HasHand && !last.state.Frame, "waiting screen cannot opt out or see the live hand");
  await delay(800);
  group[owner.state.Frame.Actor].act(3);
  await wait(()=>group.every(p=>p.state.Hand===2 && p.state.HasHand),"automatic next hand with nine seats",9500);
  const v=owner.state;
  assert.equal(v.Names.length,9);
  validate(group);
  const turn=group.find(c=>c.state.Frame.Actor===0), other=group.find(c=>c!==turn&&c!==owner);
  const slot=other.state.You;
  await delay(1180);
  other.close(true);
  await wait(()=>owner.state.Revision>v.Revision && turn.state.Revision>v.Revision,"out-of-turn departure");
  assert.ok(turn.state.Frame.Actor===0 && owner.state.Frame.Seats[owner.state.Visits.indexOf(other.state.YouVisit)].Folded);
  assert.equal(owner.state.Members.length,8);
  assert.ok((await list()).some(r=>r.Code===code && r.Count===8 && r.Playing));
  const departedRevision=owner.state.Revision;
  const late=await join(code,"替补");
  assert.equal(late.state.You,slot);
  assert.ok(!late.state.HasHand && !late.state.Frame && !late.state.Names && late.state.Members.find(m=>m.Id===slot).Waiting);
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
  await startGroup([h,g]);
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
  assert.ok(carry.state.Members.find(m=>m.Id===carry.state.You).Connected && !carry.state.HasHand);
  await wait(()=>!small.state.Playing && small.state.Host===small.state.You,"back to lobby with surviving host");
  small.send({Op:"start"});
  await wait(()=>small.state.HasHand && carry.state.HasHand,"host starts next table without ready");
  carry.close(true); small.close(true);
  console.log("PASS mandatory PIN, direct admission when idle, host review in play, end-of-table queue, 9 seats and transfers");
}

// Exercise a real room through multiple deals, replacements and a fresh table.
async function scoreChecks() {
  const host=await connect({Op:"create",Capacity:9,Nick:"庄家"});
  const code=host.state.Code;
  let b=await join(code,"Bob");
  await deny({Op:"scores",Code:code},/加入房间/);
  assert.deepEqual(await b.scores(),[],"waiting without cards has no buy-in");
  await startGroup([host,b]);
  const first=await host.scores();
  assert.equal(first.length,2);
  assert.equal(first.reduce((s,r)=>s+r.Pending,0),15);
  assert.ok(first.every(r=>r.Amount===1000&&r.Balance+r.Pending===1000&&r.Hands===0));
  const token=b.token;
  b.close();
  await wait(()=>host.state.Members.some(m=>!m.Connected),"offline B");
  assert.equal((await host.scores())[1].Status,1);
  b=await connect({Op:"resume",Code:code,Token:token});
  assert.deepEqual(await b.scores(),first,"reconnect must not rebuy");
  const late=await apply(code,"Rose");
  await late.reject({Op:"scores"},/等待房主/);
  late.error=null;
  await decide(host,late,"Rose");
  await late.reject({Op:"scores"},/下一手入座/);
  late.error=null;
  assert.equal((await host.scores()).length,2,"approved but not yet dealt");
  await delay(1000);
  [host,b][host.state.Frame.Actor].act(3);
  await wait(()=>host.state.Frame.Settled,"first payout");
  const result=await host.scores();
  assert.ok(result.every(r=>r.Hands===1&&!r.Pending));
  assert.deepEqual(result.map(r=>r.Balance-r.Amount).sort((x,y)=>x-y),[-5,5]);
  await wait(()=>late.state.HasHand&&host.state.Hand===2,"newcomer gets cards",9400);
  const second=await host.scores();
  assert.equal(second.length,3);
  assert.ok(second[2].Late && second[2].FirstHand===2 && second[2].Amount===1000);
  await delay(1100);
  const oldSeat=b.state.You;
  b.close(true);
  await wait(()=>host.state.Members.length===2,"B exited");
  const departed=(await host.scores())[1];
  assert.equal(departed.Status,2,"cash out awaits settlement");
  const replacement=await join(code,"May");
  // With seat 1 and 7 still occupied, seat 4 maximises both distances.
  assert.equal(oldSeat,5);
  assert.equal(replacement.state.You,4);
  assert.equal((await host.scores()).length,3);
  // The other two players finish the hand; do not charge the pending replacement.
  for(let n=0;n<12&&!host.state.Frame.Settled;n++){
    const actor=[host,late].find(p=>p.state.Frame.Actor===0);
    if(!actor){await delay(380);continue;}
    const v=actor.state.Frame;
    if(v.Price>v.Seats[0].Round)actor.act(3);
    else if(v.CanRaise)actor.act(v.Price?7:6,Math.max(30,v.Price+20));
    else actor.act(4);
    await delay(500);
  }
  await wait(()=>host.state.Frame.Settled,"settle after B exits");
  const paid=await host.scores();
  assert.ok(paid[1].ClosedAt>0 && paid[1].Balance===0 && paid[1].CashOut>0 && paid[1].Hands===2);
  await wait(()=>host.state.Hand===3&&replacement.state.HasHand,"replacement seated",9600);
  const swapped=await replacement.scores();
  assert.equal(swapped.length,4);
  assert.equal(swapped[1].Nick,"Bob");assert.equal(swapped[3].Nick,"May");
  assert.equal(swapped[1].Seat,oldSeat);
  assert.equal(swapped[3].Seat,replacement.state.You);
  assert.deepEqual(swapped[1],paid[1],"prior participant unchanged after replacement");
  late.close(true);replacement.close(true);
  await wait(()=>!host.state.Playing,"lobby after table closed",10000);
  const ended=await host.scores();
  assert.ok(ended.every(r=>r.ClosedAt>0&&!r.Pending&&!r.Balance));
  assert.equal(ended.reduce((n,r)=>n+r.CashOut,0),4000);
  const returning=await join(code,"Bob");
  await startGroup([host,returning]);
  const another=await host.scores();
  assert.equal(another.length,6);
  const bob=another.filter(r=>r.Nick==="Bob"), owner=another.filter(r=>r.Nick==="庄家");
  assert.equal(bob.length,2);assert.notEqual(bob[0].Visit,bob[1].Visit);
  assert.equal(owner.length,2);assert.equal(owner[0].Visit,owner[1].Visit);
  assert.ok(bob.every(r=>r.Amount===1000));
  assert.deepEqual(another.slice(0,4),ended);
  host.close(true);
  await wait(()=>returning.state.Host===returning.state.You,"new owner can read history");
  assert.equal((await returning.scores()).length,6);
  returning.close(true);
  console.log("PASS all-time room scores, blind neutrality, disconnect, late entry, replacement, payouts, rebuy and transfer");
}

// Returning to the lobby must expose the same final ledger to both people
// who played, including the one now watching. An invite alone grants no access.
async function finalScores() {
  const first=await connect({Op:"create",Capacity:2,Nick:"Hi_07"});
  const code=first.state.Code;
  const second=await join(code,"0007");
  const pair=[first,second];
  await startGroup(pair);
  const guest=await connect({Op:"join",Code:code,InviteKey:first.inviteKey,Nick:"观战_1"});
  for(let attempt=0;attempt<5;attempt++){
    const hand=first.state.Hand;
    const push=pair.find(p=>p.state.Frame.Actor===0);
    const call=pair.find(p=>p!==push);
    await delay(push.state.TurnDelayMs+250);
    push.act(7,1000);
    await wait(()=>call.state.Frame.Actor===0,"heads-up all-in");
    await delay(call.state.TurnDelayMs+200);
    call.act(5);
    await wait(()=>pair.every(p=>p.state.Frame?.Settled),"heads-up payout",13000);
    await wait(()=>pair.every(p=>!p.state.Playing||p.state.Hand>hand),"lobby or split hand",14000);
    if(!first.state.Playing)break;
  }
  await wait(()=>!guest.state.Playing,"spectator returned to lobby");
  const busted=pair.find(p=>p.state.Watching);
  const winner=pair.find(p=>!p.state.Watching);
  assert.ok(busted&&winner&&busted.state.CanApply);
  assert.ok(pair.every(p=>!p.state.HasHand && p.state.CanScore));
  assert.ok(guest.state.Watching&&!guest.state.CanScore);
  await guest.reject({Op:"scores"},/入座/);
  const final=await winner.scores();
  assert.deepEqual(await busted.scores(),final);
  assert.ok(final.every(r=>!r.Pending&&!r.Balance&&r.ClosedAt>0));
  assert.deepEqual(final.map(r=>r.CashOut).sort((a,b)=>a-b),[0,2000]);
  assert.deepEqual(new Set(final.map(r=>r.Nick)),new Set(["Hi_07","0007"]));
  for(const c of [guest,busted,winner])c.close(true);
  console.log("PASS table-end report available to winner and busted viewer, hidden from first-time spectator");
}

// Invitees can watch public play before approval. Only a deal creates a buy-in.
async function invitationChecks() {
  const owner=await connect({Op:"create",Capacity:3,Nick:"Tom",Pin:"0010"});
  const second=await connect({Op:"create",Capacity:2,Nick:"Bea",Pin:"0010"});
  const link={Op:"join",Code:owner.state.Code,InviteKey:owner.inviteKey};
  assert.notEqual(owner.inviteKey,second.inviteKey);
  await deny({...link,Code:second.state.Code,Nick:"Sean"},/失效/);
  await deny({...link,InviteKey:"invalid",Pin:"0010",Nick:"Sean"},/失效/);
  await deny({...link,InviteKey:"",Nick:"Sean"},/口令/);
  // A conflict must never silently change the identity that owns a score.
  await deny({...link,Nick:"Tom",AutoNick:true},/昵称已被使用/);
  const early=await connect({...link,Nick:"tom"});
  assert.ok(!early.pending && early.state.Members.every(m=>m.Connected));
  assert.equal(early.state.Members[1].Nick,"tom");
  assert.equal(early.state.You,5,"even a smaller room uses the nine physical positions");
  assert.equal(early.inviteKey,owner.inviteKey);
  await startGroup([owner,early]);
  const denied=await connect({...link,Nick:"Jo"});
  assert.ok(denied.state.Applying && denied.state.Watching && !denied.inviteKey && denied.token);
  await wait(()=>owner.state.Applicant==="Jo","guest application");
  owner.send({Op:"reject",Id:owner.state.RequestId});
  await wait(()=>/拒绝/.test(denied.error),"invited spectator rejected");
  denied.close();
  const late=await connect({...link,Nick:"Kara"});
  assert.ok(late.state.Applying && late.state.HasHand && !late.inviteKey);
  await late.reject({Op:"scores"},/入座/);
  await late.reject({Op:"apply",RosterVersion:late.state.RosterVersion},/不能/);
  const other=await connect({...link,Nick:"Jim"});
  await wait(()=>owner.state.Applicant==="Kara"&&owner.state.PendingCount===2,"two applications");
  owner.send({Op:"approve",Id:owner.state.RequestId});
  await wait(()=>late.state.Reserved&&!other.state.Applying&&!owner.state.RequestId,"only one vacancy");
  assert.ok(late.state.HasHand && late.state.Watching && late.state.Playing && !late.state.Earlier?.length);
  assert.ok(other.state.Watching && !other.state.CanApply && !late.state.CanScore && !late.inviteKey);
  assert.equal((await owner.scores()).length,2);
  const full=await connect({...link,Nick:"Sean"});
  assert.ok(full.state.Watching&&!full.state.Applying&&!full.state.CanApply&&!full.state.Reserved);
  // Old clients may still query the public quick ranking on a friend socket.
  // It must not contain friend hands or grant spectator access to scores.
  const [publicList, seatedList] = await Promise.all([full.leaders(), owner.leaders()]);
  assert.deepEqual(publicList, seatedList);
  assert.deepEqual(publicList, []);
  await full.reject({Op:"scores"}, /入座/);
  assert.equal((await owner.scores()).length, 2);
  assert.deepEqual(await owner.leaders(), seatedList);
  console.log("PASS seated and watching players share live rankings while only a participant can request scores");
  const oldHand=full.state.Hand, oldRevision=full.state.Revision;
  await full.reject({Op:"act",Hand:oldHand,Revision:oldRevision,Action:3},/观战/);
  await full.reject({Op:"reaction",TargetVisit:early.state.YouVisit,Hand:oldHand,Reaction:2},/无法/);
  const viewToken=full.token;full.close();
  const resumed=await connect({Op:"resume",Code:owner.state.Code,Token:viewToken});
  assert.ok(resumed.state.Watching&&!resumed.state.Applying&&!resumed.inviteKey);
  late.close();
  await wait(()=>owner.state.Members.some(m=>m.Waiting&&!m.Connected),"reserved seat offline");
  const held=await connect({Op:"resume",Code:owner.state.Code,Token:late.token});
  assert.ok(held.state.Reserved&&held.state.Watching&&!held.state.CanApply&&!held.inviteKey);
  await delay(850);
  [owner,early][owner.state.Frame.Actor].act(3);
  await wait(()=>owner.state.Frame.Settled,"early settlement");
  const peek=(c,BoardSlot)=>c.send({Op:"preview",Hand:owner.state.Hand,Revision:owner.state.Revision,BoardSlot});
  peek(owner,5);
  await delay(1100);
  assert.equal(owner.previews.length,0,"not before payout");
  peek(owner,5);peek(resumed,5);peek(held,4);peek(owner,0);peek(owner,6);
  await wait(()=>owner.previews.length===1,"only the requested river");
  peek(owner,4);peek(owner,5);
  await wait(()=>owner.previews.length===3,"turn and repeat");
  assert.equal(owner.previews[0].Card,owner.previews[2].Card);
  assert.notEqual(owner.previews[0].Card,owner.previews[1].Card);
  assert.ok([early,resumed,other,held].every(c=>!c.previews.length));
  owner.send({Op:"reaction",Hand:1,TargetVisit:early.state.YouVisit,Reaction:2});
  await wait(()=>[early,resumed,other,held].every(c=>c.reactions.length===1),"settled reactions to public guests");
  await wait(()=>held.state.HasHand && !held.state.Watching&&held.state.Hand===2,"invited player enters next deal",9700);
  assert.equal(held.state.Members.length,3);
  assert.ok(held.inviteKey && held.state.CanScore && !held.state.Reserved);
  assert.equal((await held.scores()).length,3);
  held.close(true);
  await wait(()=>resumed.state.CanApply&&other.state.CanApply,"vacancy offered to spectators");
  assert.ok(!owner.state.Applicant&&!resumed.state.Applying);
  resumed.send({Op:"apply",RosterVersion:resumed.state.RosterVersion});
  await wait(()=>resumed.state.Applying&&owner.state.Applicant==="Sean","manual application");
  await resumed.reject({Op:"apply",RosterVersion:resumed.state.RosterVersion},/不能/);
  assert.equal(owner.state.PendingCount,1);
  resumed.close();
  await wait(()=>!owner.state.Applicant,"pending disconnect withdraws");
  for(const c of [owner,early,other,second])c.close(true);
  await delay(160);
  await deny({...link,Nick:"Sean"},/不存在|关闭/);
  console.log("PASS private preview, public invite, approval, manual vacancy, competition, reconnect, rejection, next hand, full and closed rooms");
}

// A new host inherits authority immediately, without any readiness handshake.
async function hostChecks() {
  const owner=await connect({Op:"create", Capacity:9, Nick:"Will"});
  await owner.reject({Op:"start"},/至少.*两人/);
  await owner.reject({Op:"ready",Ready:false},/未识别/);
  const code=owner.state.Code;
  const next=await join(code,"Eve"), guest=await join(code,"Jay");
  await wait(()=>owner.state.CanStart && !next.state.CanStart,"host-only deal");
  owner.close(true);
  await wait(()=>next.state.Host===next.state.You,"transfer to online guest");
  next.send({Op:"start"});
  await wait(()=>next.state.HasHand&&guest.state.HasHand,"new host can deal without ready");
  const revision=next.state.Revision, token=next.token;
  next.send({Op:"sync"});
  await wait(()=>Array.isArray(next.state.Earlier),"targeted catchup");
  assert.equal(next.state.Revision,revision);
  assert.equal(next.token,token);
  assert.ok(!guest.state.Earlier && !guest.state.Frame.Seats[1].Visible);
  next.close(true); guest.close(true);
  console.log("PASS no readiness check, handoff and private socket catchup");
}

async function deny(cmd, expected) {
  const c = await new Client().open(cmd);
  assert.match(c.error, expected);
  assert.ok(!c.token && !c.pending);
  assert.equal(c.state, undefined);
  c.close();
}
async function startGroup(group) {
  await wait(()=>group.every(p=>p.state.Members.length===group.length && p.state.Members.every(m=>m.Connected)), "everyone in the lobby");
  group[0].send({Op:"start"});
  await wait(()=>group.every(p=>p.state.HasHand),"start");
}
function validate(group) {
  const first = group[0].state;
  group=first.Visits.map(visit=>group.find(c=>c.state.YouVisit===visit));
  const {Seats, Board, Pot, Actor, Button, Settled, Pots} = first.Frame;
  const n = Seats.length;
  assert.equal(new Set(group.flatMap(p => [p.state.Frame.Seats[0].First, p.state.Frame.Seats[0].Second]).concat(Board)).size,n*2+Board.length);
  for (let i=0;i<n;i++) {
    const packet=group[i].state, v=packet.Frame;
    assert.equal(v.Actor,Actor<0?-1:(Actor+n-i)%n);
    assert.equal(v.Button,(Button+n-i)%n);
    assert.equal(v.Pot,Pot);
    assert.deepEqual(v.Board,Board);
    for(let k=0;k<n;k++){
      assert.equal(packet.Slots[k],first.Slots[(i+k)%n]);
      assert.equal(packet.Visits[k],first.Visits[(i+k)%n]);
    }
    for(const [idx,pool] of packet.Pools.entries()){
      assert.equal(pool.Amount,first.Pools[idx].Amount);
      for(let k=0;k<n;k++)assert.equal((pool.Eligible>>k)&1,(first.Pools[idx].Eligible>>((i+k)%n))&1);
    }
    for (let j=0;j<n;j++) {
      assert.equal(packet.Names[j],first.Names[(i+j)%n]);
      for (const key of ["Chips","Paid","Round","Award","Refund","Folded"]) assert.equal(v.Seats[j][key],Seats[(i+j)%n][key]);
    }
    if (Settled) for (let j=0;j<Pots.length;j++)
      assert.deepEqual(v.Pots[j].Winners,Pots[j].Winners.map(s=>(s+n-i)%n));
  }
}
async function play(group, raise) {
  group=group[0].state.Visits.map(visit=>group.find(c=>c.state.YouVisit===visit));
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

// Test all four emotes on real sockets, including role gating and a recycled seat.
// Two entry paths share one host queue. Click the middle row first and then
// send a second decision after withdrawal or while the last seat is contested.
async function queueChecks(){
  const host=await connect({Op:"create",Nick:"Sam",Capacity:4});
  const Code=host.state.Code, first=await join(Code,"Lily");
  await startGroup([host,first]);
  const active=host.state.TurnId;
  const a=await apply(Code,"Owen");
  await wait(()=>host.state.PendingCount===1,"single request");
  const firstId=host.state.RequestId;
  for(let i=0;i<2;i++) a.send({Op:"join",Code,Nick:"Owen",Pin:"0427"});
  const link={Op:"join",Code,Nick:"Mia",InviteKey:host.inviteKey};
  const b=await connect(link);
  b.send(link);
  const c=await apply(Code,"Hi_007");
  await wait(()=>host.state.PendingCount===3,"deduplicated applications");
  const pending=host.state.Applications;
  assert.deepEqual(pending.map(r=>r.Nick),["Owen","Mia","Hi_007"]);
  assert.equal(pending[0].Id,firstId);assert.ok(!a.error&&!b.error);
  await first.reject({Op:"approve",Id:pending[1].Id},/房主/);
  host.send({Op:"approve",Id:pending[1].Id});
  await wait(()=>b.state.Reserved&&host.state.PendingCount===2,"middle approved");
  assert.ok(b.state.Watching && !b.state.Applying);
  assert.deepEqual(host.state.Applications,[pending[0],pending[2]]);
  await host.reject({Op:"reject",Id:pending[1].Id},/失效/);
  host.send({Op:"reject",Id:pending[2].Id});
  await wait(()=>c.error&&host.state.PendingCount===1,"reject third");
  assert.equal(host.state.RequestId,firstId);
  a.close(true);
  await wait(()=>!host.state.PendingCount,"withdraw last");
  await host.reject({Op:"approve",Id:firstId},/失效/);
  const d=await apply(Code,"Owen"), e=await apply(Code,"Hi_007");
  await wait(()=>host.state.PendingCount===2,"reuse nicknames after removal");
  const [left,right]=host.state.Applications;
  assert.notEqual(left.Id,firstId);
  host.send({Op:"approve",Id:right.Id});host.send({Op:"approve",Id:left.Id});
  await wait(()=>e.token&&d.error&&host.error&&!host.state.PendingCount,"last vacancy consumed once");
  assert.match(d.error,/满/);assert.match(host.error,/失效/);
  assert.equal(host.state.Members.length,4);assert.equal(host.state.TurnId,active);
  for (const p of [host,first,b,c,d,e])p.close(true);
  console.log("PASS host-only ordered queue, repeated connection, non-head decisions, withdrawal, last vacancy");
}

async function reactionChecks(){
  const host=await connect({Op:"create",Nick:"Sam",Capacity:5});
  const code=host.state.Code, leo=await join(code,"Leo"), eva=await join(code,"Eva");
  const send=(c,to,kind,hand=1)=>({Op:"reaction",Hand:hand,TargetVisit:to.state.YouVisit,Reaction:kind});
  const remaining=async c=>{
    const Id="status"+(++seq);
    c.send({Op:"reactionStatus",Id});
    await wait(()=>c.cooldownReplies.at(-1)?.RequestId===Id,"private cooldown reply");
    const result=c.cooldownReplies.at(-1);
    assert.equal(result.Type,"reaction-status");
    assert.equal(result.Code,code);
    assert.equal(result.YouVisit,c.state.YouVisit);
    return result.ReactionCooldownMs;
  };
  await host.reject(send(host,eva,1,0),/无法/);
  await startGroup([host,leo,eva]);
  const late=await join(code,"Owen");
  const orig=host.state, first=orig.Revision;
  await late.reject(send(late,eva,1),/无法/);
  await host.reject(send(host,late,1),/无法/);
  await host.reject(send(host,host,2),/无法/);
  assert.equal(host.state.SupportedReactions,8);
  assert.equal(host.state.HasReactionCooldown,true);
  await host.reject(send(host,eva,9),/无法/);
  await host.reject(send(host,eva,0),/无法/);
  await host.reject(send(host,eva,2,0),/无法/);
  assert.equal(await remaining(host),0,"failed sends do not create a cooldown");
  const actors=[host,leo,eva], flights=[undefined,300,530,420,1,800,410,401];
  for(let reaction=1;reaction<=8;reaction++){
    const sender=actors[(reaction-1)%3], target=sender===eva?leo:eva;
    const requested=flights[reaction-1], travel=Math.min(530,Math.max(300,requested??420));
    const still=reaction===4;
    // First packet is the old protocol-6 form. The others exercise both
    // accepted endpoints, out-of-range flight estimates and static playback.
    const packet={...send(sender,target,reaction),Id:"emote"+reaction,SenderVisit:999,Nick:"Bogus",
      ReactionTravelMs:requested, ReactionStill:still||undefined};
    if(sender.reactions.length)await delay(await remaining(sender)+55);
    sender.send(packet);sender.send(packet);
    await wait(()=>[host,leo,eva].every(c=>c.reactions.length>=reaction),"whole table saw the reaction");
    for(const c of [host,leo,eva]){
      const event=c.reactions.at(-1);
      assert.equal(event.SenderVisit,sender.state.YouVisit);
      assert.equal(event.TargetVisit,target.state.YouVisit);
      assert.equal(event.Reaction,reaction);
      assert.equal(event.ReactionId,reaction);
      assert.equal(event.Hand,1);
      assert.equal(event.RequestId,c===sender?packet.Id:undefined,"private acknowledgement");
      assert.equal(event.ReactionTravelMs,travel);
      assert.equal(event.ReactionCooldownMs,still?2800:travel+3010);
      assert.equal(c.reactions.length,reaction);
    }
    const before=await remaining(sender);
    assert.ok(before>0&&before<=sender.reactions.at(-1).ReactionCooldownMs);
    const rejected={...send(sender,actors.find(p=>p!==sender&&p!==target),1),Id:"early-"+reaction};
    await sender.reject(rejected,/播放中/);
    const fail=sender.cooldownReplies.at(-1);
    assert.equal(fail.RequestId,rejected.Id);
    assert.ok(fail.ReactionCooldownMs>0&&fail.ReactionCooldownMs<=before,"rejection never extends the deadline");
    sender.send(packet);
    assert.ok(await remaining(sender)<=fail.ReactionCooldownMs,"duplicate does not extend cooldown");
    assert.equal(late.reactions.length,0);
    if(reaction===1)assert.equal(await remaining(leo),0,"receiving an event does not lock sending");
  }
  host.send({Op:"sync"});
  await wait(()=>host.state!==orig,"catchup");
  assert.equal(host.reactions.length,8);assert.equal(host.state.Revision,first);
  assert.deepEqual(host.state.Frame,orig.Frame);assert.equal(host.state.TurnId,orig.TurnId);
  const oldVisit=eva.state.YouVisit, secret=eva.token;
  eva.close();
  await wait(()=>host.state.Members.some(m=>m.Visit===oldVisit&&!m.Connected),"target offline");
  await host.reject(send(host,eva,1),/无法/);
  const back=await connect({Op:"resume",Code:code,Token:secret});
  assert.equal(back.reactions.length,0);
  back.close(true);
  await wait(()=>!host.state.Members.some(m=>m.Visit===oldVisit),"target gone");
  const replacement=await join(code,"Eva");
  assert.equal(replacement.state.You,eva.state.You);assert.notEqual(replacement.state.YouVisit,oldVisit);
  await host.reject(send(host,eva,4),/无法/);
  assert.equal(replacement.reactions.length,0);
  assert.ok(await remaining(host)>0,"target exit and replacement preserve the sender cooldown");
  await delay(1000);
  [host,leo].find(c=>c.state.Frame.Actor===0).act(3);
  await wait(()=>host.state.Frame.Settled,"lock");
  const closedRevision=host.state.Revision;
  // Send late during the real five-second payout hold. A new hand must
  // carry the remaining time without replaying or rebroadcasting the emote.
  await delay(host.state.RunForMs+3980);
  host.send({...send(host,leo,8),ReactionTravelMs:420});
  await wait(()=>leo.reactions.length===9,"settlement reaction");
  assert.equal(host.state.Revision,closedRevision);
  await wait(()=>host.state.Hand===2&&leo.state.Hand===2,"cross hand cooldown");
  const left=host.state.ReactionCooldownMs;
  assert.ok(left>0&&left<3430);assert.equal(leo.state.ReactionCooldownMs,0);
  await host.reject(send(host,leo,3,1),/无法/);
  await host.reject(send(host,late,3,2),/播放中/);
  const saved=host.token;
  host.close();
  const resumed=await connect({Op:"resume",Code:code,Token:saved});
  assert.equal(resumed.reactions.length,0);
  const remainder=await remaining(resumed);
  assert.ok(remainder>0&&remainder<=resumed.state.ReactionCooldownMs&&remainder<=left);
  await resumed.reject(send(resumed,leo,8,2),/播放中/);
  await delay(remainder+80);
  assert.equal(await remaining(resumed),0);assert.equal(leo.reactions.length,9);
  resumed.send(send(resumed,leo,8,2));
  await wait(()=>leo.reactions.length===10&&resumed.reactions.length===1,"next explicit send");
  [resumed,leo,late,replacement].forEach(p=>p.close(true));
  console.log("PASS 8 reactions, identity, deduplication, offline, observers, late entry, slot reuse, untouched turn");
  console.log("PASS sender-only cooldown, dynamic/static duration, no queue, real rollover, resume and expiry");
}

// A separate room can run the one-minute decision check while shorter cases execute.
async function managerChecks() {
  const owner=await connect({Op:"create",Nick:"Sam",Capacity:9});
  const code=owner.state.Code;
  const members=[owner,await join(code,"Luke"),await join(code,"Eva")];
  await startGroup(members);
  await delay(1000);
  if(owner.state.Frame.Actor===0) {
    owner.act(5);
    await wait(()=>owner.state.Frame.Actor>0,"guest's turn");
    await delay(500);
  }
  const actor=members.find(c=>c.state.YouVisit===owner.state.ActingVisit);
  const other=members.find(c=>c!==actor&&c!==owner);
  const force={Op:"forceAway",Hand:1,TargetVisit:actor.state.YouVisit,TurnId:owner.state.TurnId};
  await other.reject(force,/房主/);
  await owner.reject(force,/1 分钟/);
  const rev=owner.state.Revision;
  await delay(61000);
  await wait(()=>owner.state.ActingVisit===actor.state.YouVisit,"never auto-timeout");
  assert.equal(owner.state.Revision,rev);
  await owner.reject({...force,TurnId:force.TurnId+1},/变化/);
  owner.send(force);
  await wait(()=>actor.state.Frame.Seats[0].Folded,"forced away immediately folds");
  assert.ok(actor.state.Members.find(m=>m.Visit===force.TargetVisit).Away);
  assert.notEqual(actor.state.ActingVisit,force.TargetVisit);
  await owner.reject(force,/变化/);
  actor.send({Op:"away",Away:false,TargetVisit:force.TargetVisit,Hand:1});
  await wait(()=>!actor.state.Members.find(m=>m.Visit===force.TargetVisit).Away,"player returns");
  assert.ok(actor.state.Frame.Seats[0].Folded);
  members.forEach(p=>p.close(true));
  console.log("PASS real 61s authority, stale turn, immediate fold, no timeout or unfolding");
}

// Return is a per-visit preference, not a betting action. The payout clock,
// the hand revision and a player's folded cards must survive every request.
async function returnChecks(){
  const host=await connect({Op:"create",Nick:"Sam",Capacity:3});
  const code=host.state.Code;
  let left=await join(code,"Leo"),right=await join(code,"Mia");
  const member=p=>p.state.Members.find(m=>m.Visit===p.state.YouVisit);
  const cmd=(p,value)=>({Op:"away",Hand:p.state.Hand,TargetVisit:p.state.YouVisit,Away:value});
  try{
    await startGroup([host,left,right]);
    let seats=[host,left,right];
    const first=seats.find(p=>p.state.Frame.Actor===0);
    first.send(cmd(first,true));
    await wait(()=>first.state.Frame.Seats[0].Folded,"first folded while away");
    const other=seats.find(p=>p!==first&&p.state.YouVisit===first.state.ActingVisit);
    await wait(()=>other.state.Frame.Actor===0,"second player deciding");
    await delay(380);
    other.send(cmd(other,true));
    await wait(()=>seats.every(p=>p.state.Frame.Settled),"payout for two away seats");
    const rev=first.state.Revision,initial=first.state.Hand;
    const same={...cmd(first,false),Id:"return-at-receipt"};
    first.send(same);
    await wait(()=>!member(first).Away,"return at payout");
    assert.equal(first.state.Revision,rev);
    assert.ok(first.state.Frame.Seats[0].Folded);
    await first.reject(same,/处理/);
    await first.reject(cmd(other,false),/变化/);
    assert.ok(member(other).Away);
    await delay(1800);
    const token=other.token;
    other.close(false);
    await wait(()=>first.state.Members.some(m=>!m.Connected),"dropped during hold");
    const resumed=await connect({Op:"resume",Code:code,Token:token});
    seats=seats.map(p=>p===other?resumed:p);
    assert.ok(resumed.state.Frame.Settled&&member(resumed).Away);
    const age=resumed.state.AgeMs;
    resumed.send(cmd(resumed,false));
    await wait(()=>!member(resumed).Away,"return after resume in result hold");
    assert.equal(resumed.state.Revision,rev);
    assert.ok(resumed.state.AgeMs>=age&&resumed.state.Frame.Seats[0].Folded);
    await delay(750);
    assert.ok(seats.every(p=>p.state.Hand===initial&&p.state.Frame.Settled));
    await wait(()=>seats.every(p=>p.state.Hand===initial+1),"normal next deal",9500);
    assert.ok(seats.every(p=>!member(p).Away&&!p.state.Frame.Seats[0].Folded));
    // Enter and cancel during the opening deal, before an auto-fold is possible.
    const opener=seats.find(p=>p.state.Frame.Actor===0);
    opener.send(cmd(opener,true));
    await wait(()=>member(opener).Away,"away during opening");
    opener.send(cmd(opener,false));
    await wait(()=>!member(opener).Away,"return during opening");
    await delay(1150);
    assert.equal(opener.state.Frame.Actor,0);
    assert.ok(!opener.state.Frame.Seats[0].Folded);
    resumed.close(true);
    console.log("PASS voluntary return at receipt, locked hold, reconnect, duplicate, opening and no undo");
  }finally{host.close(true);left.close(true);right.close(true);}
}

async function lifecycleChecks(){
  const h=await connect({Op:"create",Nick:"Host",Capacity:3}), code=h.state.Code;
  let b=await join(code,"B"), c=await join(code,"C");
  await wait(()=>h.state.Members.length===3,"three in lobby");
  const kick=(room,p)=>({Op:"kick",TargetVisit:p.state.YouVisit,Hand:room.state.Hand,RosterVersion:room.state.RosterVersion});
  const away=(p,flag)=>({Op:"away",TargetVisit:p.state.YouVisit,Hand:p.state.Hand,Away:flag});
  await b.reject(kick(h,c),/房主/);
  const oldKick=kick(h,c),token=c.token;
  c.close(false);
  await wait(()=>h.state.Members.some(p=>!p.Connected),"c offline");
  assert.ok(h.state.CanStart);
  h.send({Op:"start"});
  await wait(()=>h.state.HasHand&&b.state.HasHand,"deal without disconnected guest");
  assert.equal(h.state.Frame.Seats.length,2);
  assert.equal((await h.scores()).length,2);
  await h.reject(oldKick,/手次/);
  c=await connect({Op:"resume",Code:code,Token:token});
  assert.ok(!c.state.HasHand && c.state.Members.find(m=>m.Id===c.state.You).Waiting);
  await delay(800);
  const actor=h.state.Frame.Actor===0?h:b, big=actor===h?b:h;
  actor.act(5);
  await wait(()=>big.state.Frame.Actor===0,"big blind free action");
  await delay(480);
  big.send(away(big,true));
  await wait(()=>big.state.Frame.Seats[0].Folded,"auto-fold even with free check");
  await wait(()=>big.state.Frame.Settled,"quick fold payout");
  await delay(1500);
  const sync=async p=>{
    const last=p.state; p.send({Op:"sync"});
    await wait(()=>p.state!==last,"sync");
    return p.state;
  };
  const time=(await sync(h)).GameMs;
  await delay(1300);
  assert.equal((await sync(h)).GameMs,time);
  assert.ok(time>=1200 && time<5500);
  await wait(()=>c.state.Hand===2&&c.state.HasHand,"reservation admitted");
  assert.equal((await h.scores()).length,3);
  big.send(away(big,false));
  await wait(()=>big.state.Members.every(m=>!m.Away),"resume play");
  await delay(940);
  const leaving=kick(h,c);
  h.send(leaving);
  await wait(()=>c.state.Members.some(m=>m.KickPending),"deferred removal");
  while(!h.state.Frame.Settled){
    const rev=h.state.Revision;
    const player=[h,b,c].find(p=>p.state.YouVisit===h.state.ActingVisit);
    await delay(440);
    if(player)player.act(player.state.Frame.Price>player.state.Frame.Seats[0].Round?3:4);
    await wait(()=>h.state.Revision!==rev,"end hand");
  }
  await wait(()=>c.removed,"removed after hold",9500);
  await deny({Op:"resume",Code:code,Token:c.token},/保留时间/);
  const fresh=await join(code,"C");
  assert.notEqual(fresh.state.YouVisit,leaving.TargetVisit);
  await h.reject(leaving,/变化|选择/);
  h.send(kick(h,fresh));
  await wait(()=>fresh.removed,"remove waiting visitor");
  await wait(()=>h.state.Members.length===2,"freed reserved seat");
  const before=h.state.Hand;
  h.send(away(h,true));b.send(away(b,true));
  await wait(()=>h.state.AllAway,"everyone away",10500);
  assert.equal(h.state.Hand,before);
  const hold=h.state.GameMs;await delay(1300);
  assert.equal((await sync(h)).GameMs,hold);
  h.send(away(h,false));
  await wait(()=>h.state.Hand>before,"continue after return");
  const restore=h.token;
  h.close();
  await wait(()=>b.state.Host===b.state.You,"offline host hands off now");
  const re=await connect({Op:"resume",Code:code,Token:restore});
  assert.equal(re.state.Host,b.state.You);
  re.close(true);b.close(true);c.close();fresh.close();
  console.log("PASS offline launch, elapsed clock, away, pending kick, all away and handover");
}

async function viewerChecks() {
  for(let attempt=0;attempt<4;attempt++){
    const owner=await connect({Op:"create",Nick:"Fan",Capacity:3});
    const code=owner.state.Code;
    const all=[owner,await join(code,"Red"),await join(code,"Sun")];
    await startGroup(all);await delay(930);
    const i=owner.state.Frame.Actor;
    for(const [n,move] of [7,5,3].entries()){
      const user=all[(i+n)%3];
      await wait(()=>user.state.Frame.Actor===0,"shove, call, fold");
      await delay(430);user.act(move,1000);
    }
    await wait(()=>all.every(p=>p.state.Hand===2),"after first showdown",16000);
    const viewer=all.find(p=>p.state.Watching);
    if(!viewer){all.forEach(p=>p.close(true));continue;} // split pot
    const host=all.find(p=>p.state.Host===p.state.You);
    assert.equal(viewer.state.Members.length,2);
    assert.equal(viewer.state.Observers.length,1);
    assert.equal((await list()).find(room=>room.Code===code).Count,2);
    assert.ok(viewer.state.Frame.Seats.every(p=>p.First<0&&p.Second<0));
    const info=await viewer.scores();assert.equal(info.length,3);
    const other=all.find(c=>c!==host&&c!==viewer);
    await viewer.reject({Op:"reaction",TargetVisit:other.state.YouVisit,Hand:2,Reaction:1},/无法/);
    host.send({Op:"reaction",TargetVisit:other.state.YouVisit,Hand:2,Reaction:2});
    await wait(()=>viewer.reactions.length===1,"observer receives only");
    assert.equal(viewer.reactions[0].SenderVisit,host.state.YouVisit);
    await viewer.reject({Op:"away",Hand:2,TargetVisit:viewer.state.YouVisit,Away:true},/观战/);
    await viewer.reject({Op:"act",Hand:2,Revision:viewer.state.Revision,Action:3},/观战/);
    const secret=viewer.token;
    viewer.close();
    const watcher=await connect({Op:"resume",Code:code,Token:secret});
    assert.ok(watcher.state.Watching&&watcher.state.Earlier.length===0);
    assert.equal(watcher.state.YouVisit,viewer.state.YouVisit);
    // Rebuy under a fresh visit only on the actual deal. A busted
    // spectator still has read-only access to their completed buy-in.
    assert.ok(watcher.state.CanApply&&!watcher.state.Applying&&watcher.state.CanScore);
    watcher.send({Op:"apply",Hand:2,RosterVersion:watcher.state.RosterVersion});
    await wait(()=>watcher.state.Applying&&host.state.RequestId,"busted request");
    host.send({Op:"approve",Id:host.state.RequestId});
    await wait(()=>watcher.state.Reserved,"busted reservation");
    assert.notEqual(watcher.state.YouVisit,viewer.state.YouVisit);
    assert.ok(watcher.state.Watching&&watcher.state.CanScore);
    assert.equal((await watcher.scores()).length,3);
    await delay(840);
    [host,other].find(c=>c.state.Frame.Actor===0).act(3);
    await wait(()=>watcher.state.Hand===3&&!watcher.state.Watching,"rebuy dealt",9700);
    const updated=await watcher.scores();
    const old=info.find(r=>r.Visit===viewer.state.YouVisit);
    assert.deepEqual(updated.find(r=>r.Visit===viewer.state.YouVisit),old);
    assert.ok(updated.some(r=>r.Visit===watcher.state.YouVisit&&r.FirstHand===3&&r.Late&&r.Amount===1000));
    assert.equal(updated.length,4);
    watcher.close(true);
    await wait(()=>host.state.Members.length===2,"rebuy left");
    const newcomer=await join(code,"Fresh");
    assert.equal(newcomer.state.You,updated.find(x=>x.Visit===watcher.state.YouVisit).Seat);
    assert.notEqual(watcher.state.YouVisit,newcomer.state.YouVisit);
    const guest=await connect({Op:"join",Nick:"Jane",Code:code,InviteKey:host.inviteKey});
    await wait(()=>host.state.Observers.some(m=>m.Visit===guest.state.YouVisit),"guest appeared");
    host.send({Op:"kick",TargetVisit:guest.state.YouVisit,Hand:3,RosterVersion:host.state.RosterVersion});
    await wait(()=>guest.removed,"immediate observer exit");
    guest.close();
    assert.ok(newcomer.state.Members.some(m=>m.Nick==="Fresh"));
    for (const p of [...all.filter(p=>p!==viewer),watcher,newcomer])p.close(true);
    console.log("PASS elimination, private spectator, reconnect, manual rebuy with separate visit, kick and seat replacement");
    return;
  }
  throw Error("four split pots in succession");
}

// Use a dedicated run for nickname and leaderboard cases; do not exhaust
// the same per-address admission quota as the long lobby suite.
async function nameChecks(){
  const owner=await connect({Op:"create",Nick:"长安一夜听雨",Pin:"2940",Capacity:9});
  const code=owner.state.Code;
  for (const [Nick,msg] of [["","请输入昵称"],["七个汉字的昵称","超出 2 格"],["ABCDEFGHIJKLM","超出 1 格"],
      ["清风RiverAces","超出 1 格"],["清风River_012","超出 1 格"],["阿澈!","只能含"],["a-b","只能含"]])
    await deny({Op:"join",Code:code,Pin:"2940",Nick},new RegExp(msg));
  const names=["Alex","alex","小林A_01","小林a_01","清风River_01","007","7","WWWWWWWWWWWW"];
  const others=[];
  for(const nick of names)others.push(await join(code,nick,"2940"));
  await startGroup([owner,...others]);
  assert.deepEqual(new Set(owner.state.Names),new Set(["长安一夜听雨",...names]));
  assert.deepEqual(new Set((await owner.scores()).map(r=>r.Nick)), new Set(owner.state.Names));
  [owner,...others].forEach(c=>c.close(true));
  console.log("PASS mixed names, exact over-budget errors, case and complete strings in reports");
}

// Use actual server clocks so expiry and transfer are covered independently
// of client animation timing or the browser's handling of a sleeping tab.
async function guestTimeout(){
  const a=await connect({Op:"create",Nick:"Ann",Capacity:4});
  const b=await join(a.state.Code,"Bob");
  await startGroup([a,b]);
  const link={Op:"join",Code:a.state.Code,InviteKey:a.inviteKey};
  const c=await connect({...link,Nick:"Cara"});
  const started=Date.now();
  await wait(()=>a.state.RequestId,"timed application");
  const req=a.state.RequestId;
  const revision=a.state.Revision;
  const who=c.state.YouVisit;
  await wait(()=>c.error, "two-minute guest timeout",125000);
  assert.match(c.error,/超时/);
  assert.ok(Date.now()-started>=119000);
  await wait(()=>!a.state.RequestId&&!a.state.Observers.some(m=>m.Visit===who),"timeout releases viewer");
  await a.reject({Op:"approve",Id:req},/失效/);
  await deny({Op:"resume",Code:a.state.Code,Token:c.token},/保留|不存在/);
  assert.equal(a.state.Revision,revision);
  assert.ok(a.state.TurnMs>=117000,"same clock during application");
  a.close(true);b.close(true);c.close();
  console.log("PASS real 120s guest timeout, session invalidation and continuous decision clock");
}

async function dealBoundaries(){
  const a=await connect({Op:"create",Nick:"Anna",Capacity:9});
  const code=a.state.Code;
  const b=await join(code,"Ben");
  await startGroup([a,b]);
  const link={Op:"join",Code:code,InviteKey:a.inviteKey};
  const orig=a.state.Slots;
  assert.deepEqual(orig,[0,4]);
  await delay(910);
  const c=await connect({...link,Nick:"Cara"});
  await wait(()=>a.state.Applicant==="Cara","early automatic request");
  const req=a.state.RequestId;
  const key=a.token;
  a.close();
  await wait(()=>b.state.Host===b.state.You&&b.state.RequestId===req,"pending to replacement host");
  const a2=await connect({Op:"resume",Code:code,Token:key});
  assert.equal(a2.state.Host,b.state.You);
  assert.ok(!a2.state.RequestId);
  [a2,b].find(p=>p.state.Frame.Actor===0).act(3);
  await wait(()=>[a2,b,c].every(p=>p.state.Hand===2),"hand rolls with approval pending",9700);
  assert.ok(c.state.Applying&&c.state.Watching&&b.state.RequestId===req);
  assert.equal((await b.scores()).length,2);
  b.send({Op:"approve",Id:req});
  await wait(()=>c.state.Reserved&&a2.state.Members.length===3,"next seat held");
  assert.deepEqual(a2.state.Slots,orig);
  assert.ok(!c.state.CanScore&&!c.inviteKey);
  const held=c.token, id=c.state.YouVisit;
  c.close();
  await wait(()=>b.state.Members.some(m=>m.Visit===id&&!m.Connected&&m.Waiting),"offline reserved");
  await delay(1000);
  [a2,b].find(p=>p.state.Frame.Actor===0).act(3);
  await wait(()=>b.state.Hand===3,"offline misses deal",9100);
  assert.equal(b.state.Frame.Seats.length,2);
  const back=await connect({Op:"resume",Code:code,Token:held});
  assert.ok(back.state.Watching&&back.state.Reserved&&back.state.HasHand&&!back.state.CanScore);
  assert.equal((await a2.scores()).length,2);
  assert.deepEqual(a2.state.Slots,orig);
  await delay(920);
  [a2,b].find(p=>p.state.Frame.Actor===0).act(3);
  await wait(()=>[a2,b,back].every(p=>p.state.Hand===4),"reserved seat finally dealt",9200);
  assert.ok(!back.state.Watching&&!back.state.Reserved&&back.state.CanScore);
  assert.equal(back.state.You,7);
  assert.deepEqual(a2.state.Slots,[0,4,6]);
  assert.deepEqual(b.state.Slots,[4,6,0]);
  validate([a2,b,back]);
  const records=await back.scores();
  assert.equal(records.length,3);
  assert.equal(records.find(r=>r.Visit===id).FirstHand,4);
  const pending=await connect({...link,Nick:"Dan"});
  await wait(()=>b.state.Applicant==="Dan","reservation before closure");
  b.send({Op:"approve",Id:b.state.RequestId});
  await wait(()=>pending.state.Reserved,"public until first deal");
  const publicOnly=await connect({...link,Nick:"Gia"});
  assert.ok(publicOnly.state.Watching&&publicOnly.state.Applying);
  [a2,b,back].forEach(p=>p.close(true));
  await wait(()=>pending.removed&&publicOnly.removed,"all public sessions end with last player");
  await deny({Op:"resume",Code:code,Token:pending.token},/不存在|关闭/);
  await deny({...link,Nick:"Ula"},/不存在|关闭/);
  pending.close();publicOnly.close();
  console.log("PASS host handoff, pending across deal, offline reserved skip, restored public view and first actual buy-in");
}

try {
  const health=await (await fetch("http://127.0.0.1:"+port+"/health")).json();
  assert.equal(health.protocol,6);
  if (process.argv.includes("--names")) await nameChecks();
  if (process.argv.includes("--guest-timeout")) await guestTimeout();
  if (process.argv.includes("--seating")) await dealBoundaries();
  if (process.argv.includes("--return")) await returnChecks();
  if (process.argv.includes("--ping")) await pingChecks();
  if (process.argv.includes("--queue")) await queueChecks();
  if (process.argv.includes("--reactions")) await reactionChecks();
  if (process.argv.includes("--management")) await Promise.all([managerChecks(),lifecycleChecks(),viewerChecks()]);
  if(process.argv.includes("--scores")) { await scoreChecks(); await finalScores(); }
  if(process.argv.includes("--embedded")) await embeddedChecks();
  await deny({Op:"create",Capacity:1},/人数/);
  await deny({Op:"create",Capacity:10},/人数/);
  if(process.argv.includes("--links")) await invitationChecks();
  if(process.argv.includes("--lobby")) { await hostChecks(); await admissionChecks(); }
  await deny({Op:"create",Capacity:3,Nick:"<x>"},/昵称/);
  await deny({Op:"create",Capacity:3,Protocol:99},/版本/);
  const a=await connect({Op:"create",Nick:"Jack",Capacity:3,Pin:"2940"});
  const code=a.state.Code;
  await deny({Op:"join",Code:code,Pin:"9999"},/口令/);
  await deny({Op:"join",Code:code,Pin:"2940",Nick:"Jack"},/昵称/);
  const b=await join(code,"Rose","2940");
  await b.reject({Op:"start"},/房主/);
  assert.ok(!("Ready" in b.state.Members[0]));
  await startGroup([a,b]);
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
  await startGroup(six);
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
    await startGroup(trio);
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
    if (back.state.HasHand && !back.state.Watching) assert.equal(back.state.Frame.Seats[0].Chips+back.state.Frame.Seats[0].Paid,end.Seats[0].Chips);
    back.close(true); folder.close(true);
    console.log("PASS all-in reconnect, early reveal then 3/1/1, folded privacy, mid-payout recovery, remaining stacks");
  }
  if(process.argv.includes("--expiry")){
    // Exercise the real inactivity policy, without speeding up time in the server.
    const reserved=await connect({Op:"create",Capacity:2,Nick:"Ash"});
    const friend=await join(reserved.state.Code,"Bea");
    await startGroup([reserved,friend]);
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

if (process.argv.includes("--embedded")) {
  // All explicit leaves drain the table. The service should not require a manual stop.
  const url="http://127.0.0.1:"+port+"/health";
  await delay(5000);
  assert.equal((await fetch(url)).status,200);
  await delay(14000);
  await assert.rejects(fetch(url), e=>e.cause?.code==="ECONNREFUSED");
  console.log("PASS empty embedded service released its port after the idle interval");
}
