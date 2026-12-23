// End-to-end exercise of the published manager and RoomServer on loopback.
// A fresh isolated identity, database and HTTPS reverse proxy are used per run.
import fs from "node:fs";
import path from "node:path";
import { createRequire } from "node:module";
import { spawn,spawnSync } from "node:child_process";
import { randomBytes,pbkdf2Sync,randomUUID } from "node:crypto";
import { setTimeout as wait } from "node:timers/promises";
import { once } from "node:events";
import { createServer } from "node:net";
import http from "node:http";
import https from "node:https";
import assert from "node:assert/strict";

const require=createRequire(import.meta.url),{chromium}=require("playwright");
const [manager,game]=process.argv.slice(2).map(f=>path.resolve(f));
assert(manager.endsWith('Holdem.Admin.dll')&&game.endsWith('Holdem.RoomServer.dll'));
const parent=path.resolve('Library/HoldemChecks');
fs.mkdirSync(parent,{recursive:true});
const dir=fs.mkdtempSync(path.join(parent,'ops-'));
console.log('Fixture',path.basename(dir));
const file=f=>path.join(dir,f);
const children=new Set(),sockets=[],errors=[];
const id=()=>randomUUID().replaceAll('-','');
const host='127.0.0.1',listeners=[];
async function port(){
  const s=createServer().listen(0,host);await once(s,'listening');
  listeners.push(s);return s.address().port;
}
const proxyPort=await port(),webPort=await port(),gamePort=await port(),controlPort=await port();
for(const s of listeners)s.close();
const origin='https://'+host+':'+proxyPort;
const fresh=()=>randomBytes(20).toString('hex');
const key=fresh()+fresh().slice(0,24),init=fresh(),owner=fresh(),viewPass=fresh();
const temporary='Operator'+id().slice(0,7),viewer='Reader'+id().slice(0,6);
fs.mkdirSync(file('private'));
fs.writeFileSync(file('link.json'),JSON.stringify({port:controlPort,key,networkFile:file('network.json')}));
const initialSalt=randomBytes(16);
const options=['--site',origin,'--port',webPort,'--control-link',file('link.json'),'--state-dir',file('private')];
const seed=JSON.stringify({owner:{name:'admin',salt:initialSalt.toString('hex'),
  verifier:pbkdf2Sync(init,initialSalt,600000,32,'sha256').toString('hex')},setupSource:host});
const provision=()=>spawnSync('dotnet',[manager,...options,'--provision','first-release'],{
  windowsHide:true,input:seed+'\n',cwd:dir,stdio:['pipe','ignore','pipe']});
assert.equal(provision().status,0);
const openssl=process.env.OPENSSL||(process.platform==='win32'?'C:/Program Files/Git/usr/bin/openssl.exe':'openssl');
const cert=spawnSync(openssl,['req','-x509','-newkey','rsa:2048','-nodes','-keyout',file('key.pem'),
  '-out',file('cert.pem'),'-subj','/CN=localhost','-days','1'],{windowsHide:true});
assert.equal(cert.status,0,'ephemeral localhost certificate');
const gateway=https.createServer({key:fs.readFileSync(file('key.pem')),cert:fs.readFileSync(file('cert.pem'))},(req,res)=>{
  const local=http.request({hostname:host,port:webPort,path:req.url,method:req.method,headers:{
    ...req.headers,'x-forwarded-for':host,'x-forwarded-proto':'https',host:host+':'+proxyPort
  }},upstream=>{res.writeHead(upstream.statusCode,upstream.headers);upstream.pipe(res)});
  local.on('error',()=>{res.writeHead(502);res.end()});
  req.pipe(local);
});
function launch(exe,args,log){
  const fd=fs.openSync(file(log),'a');
  const p=spawn('dotnet',[exe,...args],{cwd:dir,windowsHide:true,stdio:['ignore',fd,fd]});
  fs.closeSync(fd);children.add(p);p.on('exit',()=>children.delete(p));return p;
}
async function stop(p){
  if(!p||p.exitCode!==null||p.signalCode!==null)return;
  const end=once(p,'exit');p.kill();await end;
}
async function until(check,label,timeout=13000){
  const end=Date.now()+timeout;
  while(!await check()){
    if(Date.now()>end)throw new Error('waiting for '+label+' '+errors.join('; '));
    await wait(90);
  }
}
async function peer(){
  const ws=new WebSocket('ws://'+host+':'+gamePort+'/ws');sockets.push(ws);
  const messages=[];ws.onmessage=e=>messages.push(JSON.parse(e.data));
  await once(ws,'open');
  return {ws,send:(op,opts={})=>ws.send(JSON.stringify({Protocol:6,Op:op,Id:id(),...opts})),
    async read(type,accept=()=>true){
      await until(()=>messages.some(m=>m.Type===type&&accept(m)),'socket '+type);
      return messages.splice(messages.findIndex(m=>m.Type===type&&accept(m)),1)[0];
    }};
}
let browser,live,admin,page;
const startGame=async()=>{
  live=launch(game,['--no-tray','--port',gamePort,'--data-dir',file('data'),'--test-board',file('board'),
    '--control-link',file('link.json')],'game.log');
  await until(async()=>{try{return (await fetch('http://'+host+':'+gamePort+'/health')).ok}catch{return false}},'game ready');
};
const startManager=async()=>{
  admin=launch(manager,options,'admin.log');
  await until(async()=>{try{return (await fetch('http://'+host+':'+webPort+'/admin/')).status===403}catch{return false}},'manager ready');
};
const shot=async name=>page.screenshot({path:file(name+'.png'),fullPage:true,animations:'disabled'});
const click=action=>page.locator('[data-action="'+action+'"]:visible').first().click();
const status=async (p,route)=> (await p.request.get(origin+'/admin/api/'+route)).status();
const call=async(p,route,payload,csrf,source=origin)=>{
  const r=await p.request.post(origin+'/admin/api/'+route,{headers:{Origin:source,'X-CSRF-Token':csrf},data:payload});
  return {status:r.status(),value:await r.json()};
};
const get=async (p,route)=> (await p.request.get(origin+'/admin/api/'+route)).json();
const session=p=>get(p,'session');
const snapshot=async(p=page)=>(await get(p,'snapshot?refresh=1')).snapshot;
const connectPage=async (width=1392,height=865)=>{
  const c=await browser.newContext({ignoreHTTPSErrors:true,viewport:{width,height},acceptDownloads:true});
  const p=await c.newPage();p.setDefaultTimeout(6500);
  p.on('pageerror',e=>errors.push(e.message.slice(0,140)));
  await p.goto(origin+'/admin/');return p;
};
async function test(){
  await startGame();await startManager();
  gateway.listen(proxyPort,host);await once(gateway,'listening');
  browser=await chromium.launch({headless:true,executablePath:process.env.TEST_CHROME||undefined,args:['--enable-webgl','--ignore-gpu-blocklist','--use-gl=angle','--use-angle=d3d11','--disable-background-timer-throttling']});
  page=await connectPage();
  let r=await page.request.get(origin+'/admin',{maxRedirects:0});assert.equal(r.status(),308);
  for(const name of ['','assets/app.js','assets/app.css','api/session']){
    r=await page.request.get(origin+'/admin/'+name);
    assert.equal(r.status(),200);assert.match(r.headers()['cache-control'],/no-store/);
  }
  assert.equal(await status(page,'snapshot'),401);
  assert.equal((await fetch('http://'+host+':'+controlPort+'/control',{method:'POST',body:'{}'})).status,404);
  assert.notEqual((await fetch('http://'+host+':'+gamePort+'/control',{method:'POST',body:'{}'})).status,200);
  await page.locator('#password').waitFor();await shot('login');
  const initial=await session(page);
  assert.equal((await call(page,'login',{},'invalid')).status,403);
  assert.equal((await call(page,'login',{},initial.csrf,'https://example.invalid')).status,403);
  const c=(await page.context().cookies()).find(x=>x.name.includes('console'));
  assert(c.secure&&c.httpOnly&&c.sameSite==='Strict'&&c.path==='/admin/');
  await page.fill('#password',init);await page.locator('#auth-form button[type=submit]').click();
  await page.locator('#new-name').waitFor();await shot('setup');
  assert.equal(await status(page,'snapshot'),403);
  const other=await connectPage(390,844);
  const saved=await call(other,'login',{name:'admin',password:init},(await session(other)).csrf);
  assert.equal(saved.value.role,'setup');
  for(const [name,password]of[['aDmIN',owner],[temporary,init]]){
    assert.equal((await call(page,'setup',{name,password,confirm:password},(await session(page)).csrf)).status,400);
  }
  await page.fill('#new-name',temporary);await page.fill('#new-password',owner);await page.fill('#confirm-password',owner);
  await page.locator('#auth-form button[type=submit]').click();
  await page.waitForSelector('.metrics');
  assert.equal((await session(page)).role,'admin');
  assert.equal((await call(other,'setup',{name:'ShouldFail',password:viewPass,confirm:viewPass},saved.value.csrf)).status,401);
  assert.equal((await call(other,'login',{name:'admin',password:init},(await session(other)).csrf)).status,401);
  console.log('PASS same origin, restricted initialization, disabled bootstrap and no parallel overwrite');
  const adminState=await session(page);
  const action=async op=>call(page,'execute',{id:id(),instance:(await snapshot()).game.instance,...op},adminState.csrf);
  const stats=await snapshot();assert(stats.connected&&stats.running&&stats.game.protocol===6);
  assert(stats.reading.ram.total>stats.reading.ram.used&&stats.reading.disk.total>0&&stats.reading.online===0);
  await shot('overview');await click('meter:ram');await shot('ram');await click('close');
  await page.click('[data-action="page:rooms"]');await click('newDesk');
  await page.fill('#desk-name','松月桌');await page.fill('#desk-min','300');await page.fill('#desk-sb','10');
  assert.equal(await page.inputValue('#desk-min'),'300');assert.equal(await page.inputValue('#desk-max'),'2000');
  await click('resetBuy');assert.equal(await page.inputValue('#desk-min'),'800');
  await page.fill('#desk-sb','5');await page.fill('#desk-max','1500');
  for(const text of ['','0','401.2','1501','238609295']){
    await page.fill('#desk-min',text);assert(await page.locator('[data-action="saveDesk"]').isDisabled());
  }
  await page.fill('#desk-min','300');
  // Each desk owns an integer turn limit independent of its buy-in range.
  const timer=page.locator('.away-form [role="switch"]'),seconds=page.locator('#desk-seconds');
  assert.equal(await timer.getAttribute('aria-checked'),'true');assert.equal(await seconds.inputValue(),'60');
  for(const bad of ['0','-1','1.25','','3601']) {
    await seconds.fill(bad);
    assert(await page.locator('[data-action="saveDesk"]').isDisabled());
  }
  await seconds.fill('45');await timer.click();
  assert.equal(await timer.getAttribute('aria-checked'),'false');assert(!await seconds.isVisible());
  await timer.click();assert.equal(await seconds.inputValue(),'45');
  await shot('new');await click('saveDesk');
  await page.waitForSelector('.quick-actions');await shot('rooms');
  let desk=(await snapshot()).rooms.find(d=>d.name==='松月桌');
  assert.equal(desk.buyMin,300);assert.equal(desk.buyMax,1500);assert(desk.minManual&&desk.maxManual);
  assert.equal(desk.autoAway,true);assert.equal(desk.awaySeconds,45);
  console.log('PASS desk limit default, invalid values, switch, custom seconds and server readback');
  // Reserve the snapshot's temporary name in this isolated store to emulate
  // a failed replacement without changing file permissions on any user's data.
  const failPath=file('data/QuickTables/'+desk.id+'.json.new');
  fs.mkdirSync(failPath);
  const edit={op:'quickEdit',table:{tableName:'松月桌',capacity:6,smallBlind:5,code:desk.id,tableRevision:desk.revision,
    buyMin:637,buyMax:637,minManual:true,maxManual:true}};
  assert.equal((await action(edit)).status,409);
  await wait(860);
  const failedStore=await snapshot();
  assert(failedStore.game.tableFault&&failedStore.rooms[0].buyMax===1500);
  assert.equal((await action({op:'restart'})).status,409);
  assert.equal((await action({op:'retry'})).status,503);
  fs.rmdirSync(failPath);
  assert.equal((await action({op:'retry'})).status,200);
  console.log("PASS failed table write keeps prior bounds, blocks maintenance, then recovers");
  const idem=id();
  for(let i=0;i<2;i++)assert.equal((await action({...edit,id:idem})).status,200);
  assert.equal((await action(edit)).status,409);
  // A portable release also embeds WebGL. Verify a real fixed buy-in with
  // the anonymous spectator flow before the first hand is dealt.
  if(fs.existsSync(path.join(path.dirname(game),'wwwroot','index.html'))){
    const p=await browser.newPage({viewport:{width:390,height:844},isMobile:true,hasTouch:true});
    await p.route('**/_holdem/nickname',r=>r.fulfill({status:404}));
    const sent=[],frames=[];
    p.on('pageerror',e=>errors.push(e.message.slice(0,120)));
    p.on('websocket',ws=>{
      ws.on('framesent',m=>sent.push(JSON.parse(m.payload)));
      ws.on('framereceived',m=>frames.push(JSON.parse(m.payload)));
    });
    await p.goto('http://'+host+':'+gamePort+'/#/table/'+desk.id);
    await p.locator('#field-nick').waitFor({timeout:60000});await p.fill('#field-nick','First_1');
    await wait(520);await p.touchscreen.tap(258,525);
    await until(()=>frames.some(m=>m.Type==='state'&&m.Watching&&m.Table?.BuyMin===637),'invited fixed view');
    await wait(760);await p.touchscreen.tap(91,746);await wait(650);
    assert.equal(await p.locator('#field-buy').count(),0);
    await p.screenshot({path:file('fixed-web.png')});
    await p.touchscreen.tap(275,548);
    await until(()=>frames.some(m=>m.Type==='state'&&m.Reserved),'fixed amount accepted');
    assert.equal(sent.find(m=>m.Op==='quickSit').BuyIn,637);
    await wait(750);await p.touchscreen.tap(190,751);
    await until(()=>sent.some(m=>m.Op==='leave'),'leave before first deal');await p.close();
    console.log('PASS extracted admin and WebGL direct link to fixed 637, confirmation and early release');
  }
  const [a,b,w]=await Promise.all([peer(),peer(),peer()]);
  for(const p of [a,b,w]){
    p.send('quickList');let listing=await p.read('quickTables');desk=listing.Tables[0];p.guest=listing.Guest;
    assert.equal(desk.BuyMin,637);assert.equal(desk.BuyMax,637);
  }
  const sit=(p,amount,nick)=>p.send('quickSit',{Nick:nick,Code:desk.Code,SmallBlind:5,BuyIn:amount,TableRevision:desk.Revision,Guest:p.guest});
  sit(a,638,'PlayerA');await a.read('seat-error');sit(a,637,'PlayerA');await a.read('state',s=>s.Reserved);
  sit(b,637,'PlayerB');let first=await b.read('state',s=>s.HasHand&&!s.Watching);
  assert.equal(first.Frame.Seats[0].Paid+first.Frame.Seats[0].Chips,637);
  w.send('quickWatch',{Code:desk.Code,Guest:w.guest,Nick:'View'});let entry=await w.read('welcome');
  assert.equal(new URL(entry.Invite).hash,'#/table/'+desk.Code);assert(entry.Qr&&!entry.Pin&&!entry.InviteKey);
  let spectator=await w.read('state',s=>s.Watching);assert(!spectator.CanScore&&spectator.Frame.Seats.every(s=>s.First<0));
  const friend=await peer();
  friend.send('create',{Nick:'Jack',Pin:'5432',Capacity:4});const hosted=await friend.read('welcome');
  await wait(850);let data=await snapshot();
  assert.equal(data.rooms.length,2);assert.equal(data.reading.online,4);assert(data.reading.sockets>=4);
  assert(!JSON.stringify(data).includes(hosted.Token)&&!JSON.stringify(data).includes(hosted.Invite)&&!JSON.stringify(data).includes(a.guest));
  const review=await get(page,'report?code='+desk.Code);
  assert.equal(review.rows.length,2);assert.equal(review.rows.reduce((sum,n)=>sum+n.pending,0),15);
  const csv=await page.request.get(origin+'/admin/api/export?code='+desk.Code);
  assert.equal(csv.status(),200);assert.match(await csv.text(),/流水号/);
  console.log('PASS real counts, custom and fixed buys, idle watcher, room list, redacted report and CSV');
  await click('refresh');await wait(600);await click('report:'+desk.Code);await page.waitForSelector('.book');
  await page.locator('summary').first().click();await shot('report');await click('close');
  for(const [width,height]of [[320,680],[390,844],[1024,768],[1366,850],[1920,1080]]){
    await page.setViewportSize({width,height});await wait(180);
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true,'room fit '+width);
    if(width===390)await shot('mobile');
  }
  await page.setViewportSize({width:1366,height:900});
  for(const nav of ['home','settings','service','audit','logs','rooms']){
    await click('page:'+nav);await wait(440);await shot(nav);
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true,nav);
    if(nav==='settings'){await click('tab:network');await shot('network');await click('tab:rules')}
  }
  const addViewer=await call(page,'observer',{name:viewer,password:viewPass,confirm:viewPass},adminState.csrf);
  assert.equal(addViewer.status,200);
  const readOnly=(await call(other,'login',{name:viewer,password:viewPass},(await session(other)).csrf)).value;
  assert.equal(readOnly.role,'observer');
  assert.equal((await call(other,'execute',{id:id(),op:'quickCreate'},readOnly.csrf)).status,403);
  assert.equal(await status(other,'export?code='+desk.Code),403);
  assert.equal(await status(other,'report?code='+desk.Code),403);
  assert.equal(await status(other,'audit'),403);
  assert(!(await snapshot(other)).game.boot);
  await other.reload();await other.waitForSelector('.metrics');
  await other.screenshot({path:file('read-only.png'),fullPage:true});
  await call(other,'logout',{},readOnly.csrf);assert.equal(await status(other,'snapshot'),401);
  console.log('PASS observer cannot write, access player history, export, or inspect administrative data');
  const nextPolicy={...data.game.policy,notice:true,message:'本次测试维护公告',quick:false,join:false,create:false,max:2};
  assert.equal((await action({op:'policy',policy:{...nextPolicy,max:1}})).status,400);
  assert.equal((await action({op:'policy',policy:nextPolicy})).status,200);
  assert.equal(await (await fetch('http://'+host+':'+gamePort+'/announcement')).text(),nextPolicy.message);
  for(const op of ['create','quickWatch','quickSit','join']){
    const p=await peer();p.send(op,{Code:desk.Code,Pin:'5432',Nick:'Later',Capacity:3});await p.read('error');p.ws.close();
  }
  const old=await snapshot();
  const force=await action({op:'force',confirmation:'强制停服',version:old.game.generation-1});assert.equal(force.status,409);
  assert.equal((await action({op:'restart'})).status,200);assert.equal((await snapshot()).game.waiting,'restart');
  const resume=await peer();resume.send('resume',{Code:hosted.Code,Token:hosted.Token});await resume.read('welcome');
  assert.equal((await action({op:'cancel'})).status,200);
  assert.equal((await snapshot()).game.policy.create,false);
  const net={...data.game.boot,origin:'https://example.test'};
  assert.equal((await action({op:'boot',bootRevision:data.bootRevision,boot:{...net,port:webPort}})).status,400);
  assert.equal((await action({op:'boot',bootRevision:data.bootRevision,boot:net})).status,200);
  assert(fs.existsSync(file('network.json.previous')));
  console.log('PASS announcement, live controls, stale force, reconnect during maintenance, cancel, pending config and backup');
  const close=(t)=>action({op:'quickClose',table:{code:t.id,tableRevision:t.revision,tableStamp:t.stamp,confirmation:'关闭并清退'}});
  let target=data.rooms.find(t=>t.quick);
  w.send('leave');await w.read('left');
  assert.equal((await close(target)).status,409);
  await wait(900);target=(await snapshot()).rooms.find(t=>t.quick);
  assert.equal((await close(target)).status,200);
  const archived=await get(page,'report?code='+desk.Code);
  assert(archived.desk.closed&&archived.rows.every(row=>row.cashOut===637));
  assert.equal(archived.desk.closure.refund,15);
  await stop(admin);assert.equal((await fetch('http://'+host+':'+gamePort+'/health')).status,200);
  assert.notEqual(provision().status,0,'ordinary release cannot reset account');
  await startManager();
  const freshSession=await session(page);assert(!freshSession.initial);
  const logged=await call(page,'login',{name:temporary,password:owner},freshSession.csrf);
  assert.equal(logged.value.role,'admin');
  assert.equal((await call(page,'logout',{},logged.value.csrf)).status,200);
  assert.equal(await status(page,'snapshot'),401);
  await stop(live);assert.equal((await page.request.get(origin+'/admin/')).status(),200);
  const audit=fs.readFileSync(file('private/audit.jsonl'),'utf8');
  for(const forbidden of [init,owner,viewPass,key,hosted.Token,a.guest,hosted.Invite])assert(!audit.includes(forbidden));
  assert.deepEqual(errors,[]);
  console.log('PASS stale close, refunds, independent restart, no credential reset, session revocation and audit isolation');
}
try{await test()}catch(e){
  if(page&&!page.isClosed())await shot('diagnose').catch(()=>{});
  console.error(e.message.slice(0,440),e.stack.split('\n').filter(l=>l.includes('test-admin')).at(0),errors);
  process.exitCode=1;
}finally{
 for(const s of sockets)s.close();if(browser)await browser.close();
 gateway.closeAllConnections();gateway.close();
 for(const child of children)await stop(child);
}
