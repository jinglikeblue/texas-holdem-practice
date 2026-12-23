// Exercise the production Unity WebGL socket bridge with a throttled browser clock.
// Pass a disposable loopback server port for a real idle connection test as well.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";
import { setTimeout as delay } from "node:timers/promises";

const plugin = readFileSync(new URL("../Assets/Holdem/Plugins/WebGL/Room.jslib", import.meta.url), "utf8");

// Browser inputs survive redraws. A nickname field left behind by the
// home editor must never appear over a room form or capture its keystrokes.
function verifyRoomFields() {
  const api = {}, Module = {holdemFields:{}};
  runInNewContext(plugin, {Module, LibraryManager:{library:api}, mergeInto:Object.assign});
  const allowed = [[], ["pin"], ["address"], [], ["code","pin"], ["nick"], ["buy"]];
  for (const [mode, expected] of allowed.entries()) {
    for (const key of ["address","nick","code","pin","buy"]) Module.holdemFields[key] = {remove(){}};
    api.HoldemKeepFields(mode);
    assert.deepEqual([...Module.holdemAllowed], expected);
    assert.deepEqual(Object.keys(Module.holdemFields).sort(), [...expected].sort());
  }
  console.log("PASS exclusive lobby, create, directory, join, nickname and buy-in inputs");
}
verifyRoomFields();

// Mount the real native-input bridge on a tiny in-memory document. Event handlers
// stay on detached fields so a late keyboard or IME event can be exercised too.
function verifyNativeFields() {
  const api={}, mounted=new Set(), messages=[], history=[];
  let rect={left:10,top:20,width:400,height:800};
  const Module={canvas:{getBoundingClientRect:()=>rect}};
  const document={activeElement:null, body:{appendChild:field=>mounted.add(field)}, createElement(tag){
    assert.equal(tag,"input");
    const listeners={};
    return {
      style:{}, value:"",
      setAttribute(name,value){this[name]=value;},
      addEventListener(type,fn){(listeners[type]??=[]).push(fn);},
      dispatch(type,params={}){
        const event={...params,stopPropagation(){this.stopped=true;},preventDefault(){this.prevented=true;}};
        for(const fn of listeners[type]??[])fn(event);
        return event;
      },
      edit(value){this.value=value;this.dispatch("input");},
      select(){this.selectionStart=0;this.selectionEnd=this.value.length;},
      focus(){document.activeElement=this;this.dispatch("focus");},
      blur(){if(document.activeElement===this)document.activeElement=null;},
      remove(){this.blur();mounted.delete(this);}
    };
  }};
  const window={holdemFriendBack:open=>history.push(open)};
  runInNewContext(plugin,{Module,document,window,LibraryManager:{library:api},mergeInto:Object.assign,
    UTF8ToString:s=>s,SendMessage(obj,method,data){
      assert.equal(obj,"Practice");assert.equal(method,"RoomFieldChanged");messages.push(data);
    }});
  function draw(key,value,max,masked=false){
    api.HoldemRoomField(key,key,value,max,.1,.125,.5,.06,.025,+masked);
    return Module.holdemFields?.[key];
  }
  function mode(id,back){
    api.HoldemKeepFields(id);
    assert.equal(history.at(-1),back);
    assert.deepEqual([...mounted],Object.values(Module.holdemFields??{}));
  }
  function key(field,key,params={}){
    const down=field.dispatch("keydown",{key,...params});
    assert.ok(down.stopped && field.dispatch("keyup",{key}).stopped);
    return down.prevented;
  }
  const expect=(...items)=>assert.deepEqual(messages.splice(0),items);
  mode(2,false);
  const address=draw("address","",320);
  assert.equal(address.inputMode,"url");
  address.focus();address.edit("https://example.invalid");assert.ok(key(address,"Enter"));
  expect("address|https://example.invalid");assert.equal(document.activeElement,null);

  mode(1,true);
  assert.equal(draw("address","stale",320),undefined);
  const create=draw("pin","0004",4);
  assert.equal(create.type,"text");assert.equal(create.maxLength,4);assert.equal(create.inputMode,"numeric");
  create.focus();assert.equal(create.selectionEnd,4);
  api.HoldemRoomValue("pin","0027");assert.equal(create.value,"0027");expect();
  create.edit("0030");assert.ok(key(create,"Enter"));assert.ok(key(create,"Enter",{repeat:true}));
  expect("pin|0030","submit|");assert.equal(document.activeElement,null);
  mode(2,false);assert.equal(mounted.size,0);

  mode(4,true);
  const code=draw("code","001234",6), pin=draw("pin","",4,true);
  assert.notEqual(create,pin);assert.equal(pin.type,"password");assert.equal(pin.value,"");
  assert.equal(code.inputMode,"numeric");assert.equal(code.maxLength,6);
  create.edit("9876");key(create,"Enter");address.edit("old");expect();
  pin.edit("0026");api.HoldemPinMask(0);assert.equal(pin.type,"text");
  api.HoldemPinMask(1);assert.equal(pin.type,"password");assert.equal(pin.value,"0026");
  code.edit("001234");assert.equal(pin.value,"0026");
  code.edit("00123");assert.equal(pin.value,"");code.focus();key(code,"Enter");
  assert.equal(document.activeElement,null);
  code.edit("001235");code.focus();assert.ok(key(code,"Enter"));assert.equal(document.activeElement,pin);
  expect("pin|0026","code|001234","code|00123","code|001235");

  // Rotation must move the native control without replacing it or its IME edit.
  pin.dispatch("compositionstart");pin.edit("00");
  rect={left:40,top:8,width:800,height:400};
  mode(4,true);assert.equal(draw("pin","",4,true),pin);
  assert.equal(pin.value,"00");assert.equal(document.activeElement,pin);
  assert.match(pin.style.cssText,/left:120px;top:58px;width:400px;height:24px;font-size:16px/);
  key(pin,"Enter");key(pin,"Escape");expect();
  pin.value="0008";pin.dispatch("compositionend");
  key(pin,"Enter",{isComposing:true});key(pin,"Enter",{keyCode:229});expect("pin|0008");
  assert.ok(key(pin,"Escape"));assert.ok(key(pin,"Escape",{repeat:true}));expect("back|");
  mode(3,true);assert.equal(mounted.size,0);assert.equal(document.activeElement,null);
  key(code,"Escape");pin.dispatch("compositionend");expect();
  api.HoldemRoomValue("pin","");api.HoldemPinMask(0);
  mode(4,true);draw("code","001235",6);
  const fresh=draw("pin","",4,true);
  assert.equal(fresh.value,"");fresh.edit("0123");key(fresh,"Enter");expect("pin|0123","submit|");
  mode(5,false);
  const nick=draw("nick","",0);
  nick.edit("小白");key(nick,"Enter");key(nick,"Escape");expect("nick|小白","confirm|","cancel|");
  mode(6,false);
  const buy=draw("buy","400",9);
  buy.edit("40.0");expect("buy|40.0");api.HoldemRoomValue("buy","");assert.equal(buy.value,"");
  mode(0,false);assert.equal(mounted.size,0);expect();
  console.log("PASS WebGL native fields, masking, resets, focus, IME, Enter/Escape and friend history");
}
verifyNativeFields();

// Exercise the actual WebGL download callback without touching a user's browser or disk.
async function verifyDownload() {
  let blob, name, cleanup, removed=false, revoked=false;
  const api={}, link={click(){name=this.download;},remove(){removed=true;}};
  const document={createElement:tag=>{assert.equal(tag,"a");return link;},body:{appendChild(){}}};
  const url={createObjectURL:data=>{blob=data;return "blob:test";},revokeObjectURL:()=>{revoked=true;}};
  runInNewContext(plugin,{document,Blob,URL:url,UTF8ToString:value=>value,LibraryManager:{library:api},
    mergeInto:Object.assign,setTimeout:fn=>{cleanup=fn;}});
  const text="入座序号,玩家,净盈亏\r\n1,小雨,15\r\n2,小雨,-15\r\n";
  assert.equal(api.HoldemDownloadScores("Holdem-123456.csv",text),1);
  assert.equal(name,"Holdem-123456.csv");
  assert.deepEqual(Buffer.from(await blob.arrayBuffer()),Buffer.from("\uFEFF"+text,"utf8"));
  assert.ok(removed&&!revoked);
  cleanup();
  assert.ok(revoked);
  console.log("PASS WebGL CSV, UTF-8 BOM, Chinese nicknames, download and cleanup");
}
await verifyDownload();

// Verify the browser bridge copies the WASM bytes before rendering another band,
// offers a phone preview, and releases each temporary object URL exactly once.
async function verifyPng(coarse, mode = "download") {
  const api={},Module={canvas:{focus(){}}},links=[],images=[],buttons=[],revoked=[];
  const heap=new Uint8Array(128).map((_,i)=>i);
  let blob,cleanup,status,copied,writes=0;
  // A controlled clipboard sink exercises both a promise scheduled on the
  // original tap and the explicit retry, without accessing a real clipboard.
  class ClipboardItem { constructor(items){this.image=items["image/png"];} }
  const clipboard={async write([item]){
    writes++;
    if(mode==="denied" && writes===1)throw new Error("denied");
    copied=await item.image;
  }};
  const document={body:{appendChild(){}},createElement(tag){
    const node={style:{},appendChild(){},remove(){this.gone=true;},click(){this.clicked=true;}};
    if(tag==="a")links.push(node);
    if(tag==="img")images.push(node);
    if(tag==="button")buttons.push(node);
    if(tag==="span")status=node;
    return node;
  }};
  const url={createObjectURL:data=>{blob=data;return "blob:fixture";},revokeObjectURL:s=>revoked.push(s)};
  runInNewContext(plugin,{document,Module,Blob,ClipboardItem,URL:url,HEAPU8:heap,navigator:{userAgent:"test",clipboard},
    window:{isSecureContext:mode!=="http",matchMedia:()=>({matches:coarse})},UTF8ToString:s=>s,LibraryManager:{library:api},
    mergeInto:Object.assign,setTimeout:fn=>{cleanup=fn;return 1;},clearTimeout:()=>{cleanup=null;}});
  const sample=heap.slice(8,110);
  if(mode!=="download"){
    api.HoldemBeginScoreCopy();
    assert.equal(writes,mode==="http"?0:1,"request image access during the gesture");
    assert.equal(copied,undefined,"image is still rendering");
    if(mode==="cancel"){
      api.HoldemCancelScoreCopy();await delay(0);
      assert.ok(!copied&&!links.length&&!Module.holdemScoreJob);
      return;
    }
  }
  assert.equal(api.HoldemDownloadPng("scores.png",8,sample.length),1);
  heap.fill(0);
  assert.equal(blob.type,"image/png");assert.equal(links[0].download,"scores.png");
  assert.deepEqual(new Uint8Array(await blob.arrayBuffer()),sample);
  if(mode!=="download"){
    await delay(0);
    assert.equal(images[0].src,links[0].href);
    if(mode==="http"){
      assert.equal(writes,0);
      assert.equal(!!links[0].clicked,!coarse,"download automatically only on unsupported desktops");
      assert.match(status.textContent,/未复制|无法复制/);
    }else{
      if(mode==="denied"){
        assert.match(status.textContent,/未复制/);
        const retry=buttons.find(b=>b.textContent==="复制图片");
        assert.ok(!retry.hidden&&!copied);
        retry.onclick();await delay(0);
        assert.equal(writes,2);
      }
      assert.equal(copied,blob,"the clipboard and the download share the finished PNG");
      assert.match(status.textContent,/已复制/);
      assert.ok(!links[0].clicked,"successful copy does not also trigger a download");
    }
    buttons.find(b=>b.textContent==="关闭").onclick();
    assert.equal(Module.closeHoldemPreview,null);
  }else if(coarse){
    assert.equal(images[0].src,links[0].href);
    assert.equal(images[0].alt,"完整积分长图");
    assert.ok(!links[0].clicked && !revoked.length);
    buttons[0].onclick();assert.equal(Module.closeHoldemPreview,null);
  }else{
    assert.ok(links[0].clicked&&links[0].gone&&!images.length);cleanup();
  }
  assert.deepEqual(revoked,["blob:fixture"]);
}
await verifyPng(false);
await verifyPng(true);
for(const mode of ["copy","denied","http","cancel"])for(const touch of [false,true])await verifyPng(touch,mode);
console.log("PASS WebGL PNG, direct clipboard, denied and retry, HTTP fallback, cancellation and cleanup");

const hello = JSON.stringify({Protocol:6,Op:"create",Nick:"Test",Capacity:9,Pin:"0007"});
function bridge(WebSocket,simulated,Notification) {
  const callbacks = new Set(), window = new EventTarget(), document = new EventTarget();
  // Match the per-page credentials provided by the WebGL loader on welcome.
  const Module = {holdemTab:{guests:{},resume:""}}, api = {}, timers = new Map(), replies = [];
  let now = 30, focused = true, timerId = 0;
  Object.assign(document,{title:"德州扑克练习室 v1.2.3 · 测试",hidden:false,hasFocus:()=>focused});
  Object.assign(window,{Notification,isSecureContext:true});
  runInNewContext(plugin, {
    Module, window, document, WebSocket, Notification, UTF8ToString: value => value,
    navigator:{userAgent:"Desktop"}, SendMessage:(...args)=>replies.push(args),
    LibraryManager: {library:api}, mergeInto:Object.assign,
    performance: simulated ? {now:()=>now} : performance,
    setTimeout: simulated ? (fn,ms)=>{timers.set(++timerId,{fn,due:now+ms});return timerId;} : setTimeout,
    clearTimeout: simulated ? id=>timers.delete(id) : clearTimeout,
    setInterval: simulated ? fn=>{ callbacks.add(fn); return fn; } : setInterval,
    clearInterval: simulated ? fn=>callbacks.delete(fn) : clearInterval
  });
  return {
    api, callbacks, document, window, replies, link:()=>Module.pokerLink,
    focus(value) { focused=value;window.dispatchEvent(new Event(value?"focus":"blur")); },
    hide(hidden) { document.hidden=hidden;document.dispatchEvent(new Event("visibilitychange")); },
    advance(ms) { now+=ms; }, // network delay without invoking an interval early
    tick(ms) {
      now+=ms;
      for(const [id,timer] of timers) if(timer.due<=now) {timers.delete(id);timer.fn();}
      for(const fn of callbacks)fn();
    }
  };
}

class FakeSocket {
  readyState=0;
  written=[];
  send(raw) { assert.equal(this.readyState,1); this.written.push(JSON.parse(raw)); }
  receive(message) {this.onmessage({data:JSON.stringify({Protocol:6,...message})});}
  open() { this.readyState=1;this.onopen(); }
  close() { this.readyState=3;this.onclose(); }
}

// A tab can lose focus without being hidden. Ordinary turns must never request permission.
async function verifyTurnAlerts() {
  const notifications=[];
  let requests=0;
  class Notification {
    static permission="default";
    static async requestPermission() { requests++;return this.permission="granted"; }
    constructor() { notifications.push(this); }
    close() { this.closed=true; }
  }
  const tab=bridge(FakeSocket,true,Notification), {api,document}=tab;
  const original=document.title;
  const quiet=()=>assert.equal(document.title,original);
  const alerted=()=>{assert.match(document.title,/轮到你行动/);assert.ok(document.title.endsWith(original));};
  api.HoldemTurnAlerts(1,0);
  api.HoldemTurnAlerts(1,1);
  quiet();
  tab.focus(false);alerted();
  tab.focus(true);quiet();
  tab.hide(true);alerted();
  api.HoldemTurnAlerts(0,1);quiet();
  api.HoldemTurnAlerts(1,0);quiet();
  assert.equal(requests,0);
  assert.equal(notifications.length,0);
  tab.window.isSecureContext=false;
  assert.equal(api.HoldemCanAskNotifications(),0);
  tab.window.isSecureContext=true;
  assert.equal(api.HoldemCanAskNotifications(),1);
  api.HoldemAskNotifications();
  await delay(0);
  assert.deepEqual(tab.replies,[["Practice","NotificationPermission","granted"]]);
  assert.equal(api.HoldemCanAskNotifications(),0);

  // No Unity frames or HoldemRead calls while the tab is hidden. The websocket owns the latest turn.
  api.HoldemConnect("local",hello);
  const socket=tab.link().ws;
  socket.open();
  const me={Id:2,Visit:7,Seated:true,Connected:true,Away:false};
  const other={Id:1,Visit:3,Seated:true,Connected:true,Away:false};
  const turn={Type:"state",Code:"123456",Hand:5,HandKey:"hand5-7",Revision:20,TurnId:12,TurnDelayMs:0,Playing:true,
    HasHand:true,Watching:false,You:2,YouVisit:7,ActingVisit:7,Members:[other,me],
    Frame:{Actor:0,Settled:false,Spectating:false}};
  socket.receive({...turn,TurnDelayMs:310});
  tab.tick(309);quiet();
  tab.tick(1);alerted();
  const firstTitle=document.title;
  socket.receive(turn);
  socket.receive({...turn,Revision:21});
  assert.equal(document.title,firstTitle);
  assert.equal(notifications.length,1);
  tab.hide(false);quiet();
  assert.ok(notifications[0].closed);
  socket.receive({...turn,Revision:22,TurnId:13,ActingVisit:3,Frame:{Actor:1}});
  tab.hide(true);quiet();
  socket.receive({...turn,Revision:23,TurnId:14,Members:[other,{...me,Away:true}]});quiet();
  socket.receive({...turn,Revision:24,TurnId:15,TurnDelayMs:235});
  socket.receive({...turn,Revision:25,TurnId:15,ActingVisit:0,Frame:{Actor:-1,Settled:true}});
  tab.tick(500);quiet();
  assert.equal(notifications.length,1);
  const next={...turn,Revision:26,Hand:6,HandKey:"hand6-7",TurnId:16};
  socket.receive(next);alerted();
  assert.equal(notifications.length,2);
  socket.close();quiet();
  assert.ok(notifications.at(-1).closed);
  api.HoldemConnect("local",hello);
  tab.link().ws.open();
  tab.link().ws.receive({...next,Earlier:[]});alerted();
  assert.equal(notifications.length,2,"resuming the same decision must not send a second notification");
  api.HoldemSend(JSON.stringify({Op:"act",Protocol:6}));quiet();
  tab.link().ws.receive({...next,Revision:27});quiet();
  tab.link().ws.receive({Type:"error",Message:"请重新行动"});alerted();
  tab.link().ws.receive({Type:"removed"});quiet();
  tab.link().ws.receive({...turn,Watching:true,You:0,YouVisit:8,Frame:{Actor:0,Spectating:true}});quiet();
  tab.link().ws.receive({...turn,TurnDelayMs:310});
  api.HoldemConnect("local",hello);
  tab.link().ws.open();
  tab.tick(500);quiet();
  api.HoldemTurnAlerts(0,0);
  tab.link().ws.receive(turn);quiet();
  api.HoldemDisconnect(1,6);
  assert.equal(notifications.length,2);
  assert.equal(requests,1);
  api.HoldemTurnAlerts(1,1);alerted();
  api.HoldemTurnAlerts(-1,0);quiet();
  tab.focus(false);quiet();
  assert.ok(notifications.at(-1).closed);
  console.log("PASS WebGL solo and online turn alerts, focus, permissions, timing, deduplication and cleanup");
}
await verifyTurnAlerts();

// Read RTT without pumping Unity frames. Pongs never enter the gameplay queue.
function verifyPing() {
  const tab=bridge(FakeSocket,true), api=tab.api;
  const value=()=>api.HoldemRoomRtt();
  api.HoldemConnect("room",hello);
  const ws=tab.link().ws;ws.open();
  assert.equal(value(),-1);assert.equal(ws.written.length,1);
  ws.receive({Type:"pending"});
  const send=()=>ws.written.at(-1).Id;
  const reply=id=>ws.receive({Type:"pong",RequestId:id});
  assert.equal(ws.written.at(-1).Op,"ping");
  const first=send();assert.ok(first);
  tab.advance(.4);reply(first);
  assert(Math.abs(value()-.4)<.001);
  ws.receive({Type:"state",Hand:1,Revision:1,HasHand:false});
  assert.equal(ws.written.length,2,"admission does not create a second timer");
  tab.tick(6000);const lost=send();
  tab.advance(3000);assert.equal(value(),-1);
  tab.tick(3000);const latest=send();
  assert.notEqual(lost,latest);assert.equal(value(),-1);
  tab.advance(14);reply(lost);assert.equal(value(),-1);
  tab.advance(28);reply(latest);assert.equal(Math.round(value()),42);
  tab.advance(2);reply(latest);assert.equal(Math.round(value()),42);
  assert.equal(tab.link().messages.length,2);
  tab.hide(true);assert.equal(value(),-1);
  tab.hide(false);const wake=send();assert.equal(value(),-1);
  reply(latest);assert.equal(value(),-1);
  tab.advance(151);reply(wake);assert.equal(Math.round(value()),151);
  tab.advance(15001);assert.equal(value(),-1);
  api.HoldemConnect("other",hello);
  const old=tab.link().ws;old.open();old.receive({Type:"state"});
  reply(wake);assert.equal(value(),-1,"replaced connection ignored");
  tab.advance(80);old.receive({Type:"pong"});assert.equal(Math.round(value()),80);
  tab.tick(6000);tab.tick(6000);old.receive({Type:"pong"});old.receive({Type:"pong"});
  assert.equal(value(),-1,"cannot attribute overlapping old-server responses");
  tab.tick(6000);tab.advance(12);old.receive({Type:"pong"});assert.equal(Math.round(value()),12);
  api.HoldemDisconnect(0,6);assert.equal(value(),-1);assert.equal(tab.callbacks.size,0);
  console.log("PASS RTT on first pending, exact arrival, ignored late pong, sleep, wake, switch, old-server fallback");
}
verifyPing();

// Simulate a suspended render loop without pausing socket delivery.
{
  const tab=bridge(FakeSocket,true);
  tab.api.HoldemConnect("local",hello);
  const link=tab.link(), ws=link.ws;ws.open();
  const message={Type:"state",Protocol:6,HasHand:true,Revision:4,Hand:7,ActingVisit:2,TurnDelayMs:250,TurnMs:0};
  ws.receive(message);tab.advance(100);ws.receive({...message,TurnDelayMs:150,AwayRemainingMs:300000});
  tab.advance(3250);
  const timed=JSON.parse(link.take());
  assert.equal(timed.TurnDelayMs,0);assert.equal(timed.TurnMs,3100);
  assert.equal(timed.AgeMs,3250);assert.equal(timed.AwayRemainingMs,296750);
  ws.receive({...message,AwayExpired:true});ws.receive(message);
  assert(JSON.parse(link.take()).AwayExpired);assert.equal(link.messages.length,1);
  tab.api.HoldemDisconnect(0,6);
  console.log("PASS pending WebGL states preserve elapsed time and away expiry across wake");
}

const fake=bridge(FakeSocket,true);
fake.api.HoldemConnect("local",hello);
const socket=fake.link().ws;
socket.open();
assert.equal(socket.written[0].Op,"create");
fake.hide(true);
socket.receive({Type:"reaction",SenderVisit:2,TargetVisit:1,Reaction:3});
assert.equal(fake.link().messages.length,0,"no stale animations on returning to the tab");
// No calls from Unity for 30 minutes. A background timer may tick only once a minute.
for(let n=0;n<30;n++) {
  fake.tick(60000);
  socket.receive({Type:"pong"});
  for(let k=0;k<15;k++) socket.receive({Type:"state",Revision:2,Hand:2,HasHand:false,PendingCount:k});
}
assert.equal(fake.link().messages.length,1);
assert.equal(JSON.parse(fake.link().messages[0]).PendingCount,14);
fake.tick(100000);
fake.hide(false);
assert.equal(socket.readyState,1);
assert.equal(socket.written.at(-1).Op,"ping");
assert.ok(socket.written.at(-1).Id && socket.written.at(-1).Protocol===6);
socket.receive({Type:"pong"});
for(let n=3;n<150;n++) socket.receive({Type:"state",Revision:n,Hand:3,HasHand:true});
assert.equal(socket.written.filter(m=>m.Op==="sync").length,1);
socket.receive({Type:"state",Revision:151,Hand:3,HasHand:true,Earlier:[1,2]});
socket.receive({Type:"state",Revision:151,Hand:3,HasHand:true});
assert.ok(fake.link().messages.some(s=>JSON.parse(s).Earlier));
assert.equal(fake.api.HoldemClosed(),0);
fake.api.HoldemDisconnect(1,6);
assert.deepEqual(socket.written.at(-1),{Protocol:6,Op:"leave"});
assert.equal(fake.callbacks.size,0);
fake.api.HoldemConnect("local",hello);
const silent=fake.link().ws;
silent.open();
for(let n=0;n<5;n++)fake.tick(6000);
assert.equal(fake.api.HoldemClosed(),1);
assert.equal(fake.callbacks.size,0);
fake.api.HoldemConnect("local",JSON.stringify({Op:"list",Protocol:6}));
fake.link().ws.open();
assert.equal(fake.callbacks.size,0);
fake.api.HoldemDisconnect(0,6);
console.log("PASS WebGL long sleep, pending lobby snapshots, socket catchup, wake probes, real timeout and cleanup");
for (const Op of ["quickList","quickSit","quickWatch"]) {
  const tab=bridge(FakeSocket,true);
  tab.api.HoldemConnect("local",JSON.stringify({Op,Protocol:6}));
  const ws=tab.link().ws;
  ws.open();
  if (Op==="quickList") assert.equal(tab.callbacks.size,0);
  else {
    ws.receive({Type:"state",HasHand:false,Watching:true});
    const ping=ws.written.at(-1);
    assert.equal(ping.Op,"ping");
    assert.ok(ping.Id);
    tab.advance(42);ws.receive({Type:"pong",RequestId:ping.Id});
    assert.equal(tab.api.HoldemRoomRtt(),42);
  }
  tab.api.HoldemDisconnect(0,6);
}
console.log("PASS persistent table directory, initial watch and initial seat RTT");

if(process.argv[2]) {
  const port=Number(process.argv[2]);
  const browser=bridge(WebSocket,false);
  browser.api.HoldemConnect("ws://127.0.0.1:"+port+"/ws",hello);
  const link=browser.link();
  try {
    for(let n=0;n<100 && link.messages.length<2;n++)await delay(50);
    assert.equal(JSON.parse(link.messages[0]).Type,"welcome");
    const state=JSON.parse(link.messages[1]);
    assert.ok(state.You===state.Host && state.Capacity===9);
    link.messages.length=0;
    browser.hide(true);
    await delay(35000);
    browser.hide(false);
    assert.equal(browser.api.HoldemClosed(),0);
    assert.equal(link.messages.length,0);
    browser.api.HoldemSend(JSON.stringify({Op:"sync",Protocol:6}));
    for(let n=0;n<100 && !link.messages.length;n++)await delay(50);
    assert.equal(JSON.parse(link.messages[0]).Code,state.Code);
    assert.equal(JSON.parse(link.messages[0]).You,state.You);
    console.log("PASS 35s minimized without a Unity frame, same live socket, same room and host");
    // Check both perspectives against real server fields, without pumping Unity's read loop.
    const peer=bridge(WebSocket,false), tabs=[browser,peer];
    const latest=tab=>tab.link().messages.map(raw=>JSON.parse(raw)).findLast(m=>m.Type==="state");
    const title=browser.document.title;
    for(const tab of tabs) {tab.api.HoldemTurnAlerts(1,0);tab.hide(true);}
    peer.api.HoldemConnect("ws://127.0.0.1:"+port+"/ws",JSON.stringify({
      Protocol:6,Op:"join",Code:state.Code,Pin:"0007",Nick:"Guest"
    }));
    try {
      for(let n=0;n<100 && latest(browser)?.Members.length!==2;n++) await delay(50);
      assert.equal(latest(browser)?.Members.length,2);
      browser.api.HoldemSend(JSON.stringify({Op:"start",Protocol:6}));
      for(let n=0;n<100 && tabs.every(t=>t.document.title===title);n++) await delay(50);
      const actor=tabs.find(t=>latest(t)?.Frame?.Actor===0);
      assert.ok(actor,"expected a heads-up decision");
      assert.match(actor.document.title,/轮到你行动/);
      assert.equal(tabs.find(t=>t!==actor).document.title,title);
      const {Hand,Revision}=latest(actor);
      actor.api.HoldemSend(JSON.stringify({Protocol:6,Op:"act",Id:"qa-fold",Hand,Revision,Action:3}));
      for(let n=0;n<100 && !latest(actor)?.Frame?.Settled;n++) await delay(50);
      assert.ok(latest(actor).Frame.Settled);
      assert.ok(tabs.every(t=>t.document.title===title));
      console.log("PASS two hidden tabs, only the acting player alerted, cleared after fold");
    } finally {peer.api.HoldemDisconnect(1,6);}
  }finally{browser.api.HoldemDisconnect(1,6);}
}
