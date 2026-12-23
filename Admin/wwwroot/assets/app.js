'use strict';
// Live console for the paired RoomServer. No demo data or credentials are bundled.
const $ = selector => document.querySelector(selector);
const esc = text => String(text).replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const symbols = {
  plus:'M12 5v14M5 12h14',
  disk:'M5 4h14l3 10v6H2v-6L5 4Zm-3 10h20M6 17h.5M10 17h.5',
  memory:'M3 5h18a1 1 0 0 1 1 1v11H2V6a1 1 0 0 1 1-1Zm3 4h4v4H6Zm8 0h4v4h-4ZM5 17v3m4-3v3m6-3v3m4-3v3',
  download:'M12 3v12m-5-5 5 5 5-5M3 15v5h18v-5',
  lock:'M6 10h12a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2Zm1 0V7a5 5 0 0 1 10 0v3m-5 5v2',
  person:'M16 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0ZM4 21v-1a6 6 0 0 1 6-6h4a6 6 0 0 1 6 6v1',
  arrow:'M4 12h16m-7-7 7 7-7 7',
  dashboard:'M3 4a1 1 0 0 1 1-1h6v8H3ZM14 3h6a1 1 0 0 1 1 1v4h-7ZM3 15h7v6H4a1 1 0 0 1-1-1ZM14 12h7v8a1 1 0 0 1-1 1h-6Z',
  layers:'m12 3 10 5-10 5L2 8Zm-10 9 10 5 10-5M2 16l10 5 10-5',
  file:'M13 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9Zm0 0v7h7M8 13h8m-8 4h6',
  sliders:'M3 6h5m4 0h9M3 12h10m4 0h4M3 18h3m4 0h11M8 4v4h4V4Zm5 6v4h4v-4ZM6 16v4h4v-4Z',
  server:'M4 3h16a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1Zm0 11h16a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1ZM7 6.5h.2M7 17.5h.2',
  history:'M3 11a9 9 0 1 1 1.8 6.4M3 5v6h5m4-4v5l3 2',
  menu:'M3 5h18M3 12h18M3 19h18',
  book:'M12 6Q8 3 2 5v15q6-2 10 1 4-3 10-1V5q-6-2-10 1Zm0 0v15',
  flask:'M9 3h6m-5 0v7l-6 9q-.9 2 1.5 2h13q2.4 0 1.5-2l-6-9V3M7.5 14h9',
  down:'m6 9 6 6 6-6',right:'m9 6 6 6-6 6',x:'M6 6l12 12M6 18 18 6',
  check:'m5 12 4 4L19 6',ok:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0Zm-14 0 3 3 5-6',
  refresh:'M20 9a8.45 8.45 0 0 0-14.3-3L3 9m0-6v6h6m-5 6a8.45 8.45 0 0 0 14.3 3l2.7-3m0 6v-6h-6',
  power:'M12 2v10m-6-7a9 9 0 1 0 12 0',
  clock:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0Zm-10-6v6l4 2',
  users:'M15 20v-1a5 5 0 0 0-5-5H7a5 5 0 0 0-5 5v1M12 7.5a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0ZM16 4a3.5 3.5 0 0 1 0 7m1 3a5 5 0 0 1 5 5v1',
  pulse:'M2 12h5l3-9 4 18 3-9h5',
  cpu:'M6 5h12a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1Zm3 4h6v6H9ZM9 2v3m6-3v3m7 4h-3m3 6h-3M9 19v3m6-3v3M2 9h3m-3 6h3',
  shield:'m12 2 8 3v6q0 7-8 11-8-4-8-11V5Zm-4 9 3 3 5-5',
  out:'M10 3H5q-2 0-2 2v14q0 2 2 2h5m-1-9h12l-5-5m5 5-5 5',
  search:'M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 1 1 15 0ZM16 16l5 5',
  alert:'M10 4 2 18q-1 2 1.5 2h17q2.5 0 1.5-2L14 4q-2-3-4 0Zm2 5v4m0 3h.01',
  info:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0Zm-10-1v5m0-9v.1',
  eye:'M2 12q10-16 20 0-10 16-20 0ZM15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0Z',
  gear:'M9.5 4 10 2h4l.5 2 2.3 1.3 2-.6 2.1 3.6-1.6 1.6v4.2l1.6 1.6-2.1 3.6-2-.6-2.3 1.3-.5 2h-4l-.5-2-2.3-1.3-2 .6-2.1-3.6 1.6-1.6V9.9L3.1 8.3l2.1-3.6 2 .6ZM15.5 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0Z',
  network:'M6 10a6 6 0 0 0 0 4m12-4a6 6 0 0 1 0 4M3 6a11 11 0 0 0 0 12M21 6a11 11 0 0 1 0 12M14 12a2 2 0 1 1-4 0 2 2 0 1 1 4 0Z'
};
const icon=(name,cls='')=>`<svg class="ico ${cls}" viewBox="0 0 24 24" aria-hidden="true"><path d="${symbols[name]}"/></svg>`;
const logo=`<div class="brand"><svg viewBox="0 0 44 44" aria-hidden="true">
  <rect width="44" height="44" rx="12" fill="#3667f8"/><path d="M22 6C17 13 8 16 8 24a7 7 0 0 0 12 5l-3 7h10l-3-7a7 7 0 0 0 12-5C36 16 27 13 22 6Z" fill="white"/>
  <path d="M18 19h8m-10 5h12" stroke="#3362f1" stroke-width="2.6" stroke-linecap="round"/></svg>
  <span>RoomServer<small>服务器管理后台</small></span></div>`;
// 机架图采用同一层的等距投影，指示灯随服务状态变化。
function rack(){
  return `<svg viewBox="0 0 230 198" aria-hidden="true">
  <defs>
    <radialGradient id="halo"><stop stop-color="#215ad2" stop-opacity=".46"/><stop offset="1" stop-color="#123577" stop-opacity="0"/></radialGradient>
    <linearGradient id="top" x2=".9" y2="1"><stop stop-color="#395aaf"/><stop offset="1" stop-color="#192e63"/></linearGradient>
    <linearGradient id="front"><stop stop-color="#243f82"/><stop offset="1" stop-color="#132750"/></linearGradient>
    <linearGradient id="edge"><stop stop-color="#1c418d"/><stop offset="1" stop-color="#10234c"/></linearGradient>
    <g id="unit" stroke-linejoin="round">
      <path d="M63 67v20l52 26V93Z" fill="url(#front)" stroke="#4764ab"/>
      <path d="M115 93v20l52-26V67Z" fill="#11224c" stroke="#3056ab"/>
      <path d="M63 67l52-26 52 26-52 26Z" fill="url(#top)" stroke="#6384db"/>
      <path d="M69 77l39 19M122 96l38-19" stroke="#0b1936" stroke-width="6"/>
      <path d="M71 78l3 1.5m3 1.5 3 1.5" stroke="${running?'#4aefd0':'#8596b7'}" stroke-width="2.5"/>
      <path d="M88 86.5l18 9M124 95l34-17" stroke="#315197" stroke-width="2"/>
      <path d="M64 88l51 26 51-26" fill="none" stroke="#397bfa" stroke-width="2"/>
    </g>
    <g id="pin"><ellipse rx="5" ry="3" fill="#173f91" stroke="#3f73e9"/><ellipse rx="2" ry="1.3" fill="#7fbafc"/></g>
  </defs>
  <ellipse cx="115" cy="111" rx="144" ry="105" fill="url(#halo)"/>
  <g fill="none" stroke="#31549c" opacity=".72">
    <path d="M0 99l48 24-15 8H18L0 140m0 20 67-34M0 45l46 23v17l38 19M0 62l32 16v13l25 13M122 105l80-40V51l29-14m0 26-18 9v13l-59 29M231 96l-53 26 52 26m0 12-76-38M43 177l49-25m94 25-49-25"/>
    <path d="M33 120l82-41 82 41-82 41Z"/><path d="M51 144l64 32 64-32" stroke-dasharray="4 4"/>
  </g>
  <path d="M50 122v5l65 33 65-33v-5Z" stroke="#274287" fill="#0e2145"/>
  <path d="M50 122l65-33 65 33-65 33Z" stroke="#3777ec" fill="url(#edge)"/>
  <use href="#unit" y="36"/><use href="#unit" y="12"/><use href="#unit" y="-12"/>
  <path d="M115 43c-7 5-19 7-19 13 0 4 10 6 16 3l-5 6h16l-5-6c6 3 16 1 16-3 0-6-12-8-19-13Z" fill="#789bf1"/>
  <use href="#pin" x="32" y="91"/><use href="#pin" x="202" y="51"/><use href="#pin" x="27" y="146"/><use href="#pin" x="186" y="177"/><use href="#pin" x="43" y="177"/><use href="#pin" x="206" y="136"/>
  </svg>`;
}
const pages={
  home:['运行概览','dashboard'],rooms:['房间管理','layers'],logs:['运行日志','file'],
  settings:['服务器设置','gear'],service:['服务维护','server'],audit:['操作记录','history']
};
// 设计稿统一使用域名占位符，不向示例地址发请求。

const adminEntry=esc(location.origin+'/admin/');
const names={autoAway:'超时自动暂离',create:'允许创建好友房',join:'允许加入好友房',quick:'允许入座即玩',notice:'维护公告',message:'公告内容',max:'房间数上限',lan:'局域网监听',port:'监听端口',url:'游戏公开地址',origin:'额外网页来源'};
const descriptions={create:'不影响管理员创建常驻桌',quick:'控制常驻桌新观战和入座，允许原玩家重连',join:'关闭后原玩家仍可重连',notice:'在游戏大厅显示维护提示'};
const bootKeys=['port','lan','url','origin'];
const liveKeys=['create','join','quick','notice','message','max'];
const sum=key=>rooms.reduce((total,r)=>total+r[key],0);
// 常驻桌与好友房共用开放数量上限。已归档、停服保留的牌桌不提供入座入口。
let group='quick',archive=[],savedTables=[],tableFault=false,tableForm=null,closeProof=null;
const num=n=>n.toLocaleString('en-US');
const signed=n=>(n>0?'+':'')+num(n);
const blindText=t=>num(t.sb)+' / '+num(t.sb*2);
// 40–100 大盲用于首次推荐。每一端都可以独立改为手填，实际带入以房间保存的值为准。
const recommendedBuy=sb=>({buyMin:sb*80,buyMax:sb*200,minManual:false,maxManual:false});
const buySettings=({buyMin,buyMax,minManual,maxManual})=>({buyMin,buyMax,minManual,maxManual});
const buyText=t=>t.buyMin===t.buyMax?'固定 '+num(t.buyMin):num(t.buyMin)+' – '+num(t.buyMax);
const changesEntry=(a,b)=>a.sb!==b.sb||a.buyMin!==b.buyMin||a.buyMax!==b.buyMax;
const activeTables=()=>rooms.filter(r=>r.quick);
const friendRooms=()=>rooms.filter(r=>!r.quick);
const liveTable=id=>rooms.find(r=>r.quick&&r.id===id);
const findTable=id=>liveTable(id)||archive.find(r=>r.id===id);
const occupied=()=>rooms.some(r=>!r.quick||r.playing||r.seats>0||r.watch>0);
const writeBlocked=()=>fault||tableFault;
const cannotManage=()=>isLocked()||!running||!!waiting||tableFault||busy;
const atLimit=()=>rooms.length>=config.max;
function createButton(compact=false){
  return `<button class="${compact?'link icon-text':'btn primary'}" data-action="newDesk" ${disabled(cannotManage()||atLimit())}>${icon('plus')}创建房间</button>`;
}
const pad=n=>String(n).padStart(2,'0');
const time=(date=new Date())=>[date.getHours(),date.getMinutes(),date.getSeconds()].map(pad).join(':');
const fmtDuration=(minutes,secs=0)=>[Math.floor(minutes/60),minutes%60,secs].map(pad).join(':');
const btn=(a,text,ic='',cls='')=>`<button class="btn ${cls}" data-action="${a}">${ic?icon(ic):''}${text}</button>`;
const link=(a,text,ic='')=>`<button class="link" data-action="${a}">${text}${ic?icon(ic):''}</button>`;
const disabled=locked=>locked?'disabled':'';
const segment=(opts,key,active)=>`<div class="segment">${opts.map(([v,t])=>`<button data-action="${key}:${v}" aria-pressed="${v===active}">${t}</button>`).join('')}</div>`;
const badge=(label,kind='good',dot=true)=>`<span class="badge ${kind} ${dot?'dot':''}">${label}</span>`;
const detailList=rows=>`<dl>${rows.map(([title,value])=>`<div class="row"><dt>${title}</dt><dd>${value}</dd></div>`).join('')}</dl>`;
const block=(title,body,extra='')=>`<section class="card"><div class="card-head row"><h2>${title}</h2>${extra}</div>${body}</section>`;
const status=()=>!connected?['连接中断','bad']:!running?['已停止','']:waiting?['等待空房','wait']:writeBlocked()?['写入异常','bad']:['运行中','good'];
let page='home',range='1',tab='rules',readonly=false,menu=null,toastId,updated,uptime;
let rooms,running,connected,fault,waiting,config,pending,draft,logs,audit;
let search='',filter='all';
const isLocked=()=>!currentUser||readonly||!connected||busy;
const bootConfig=()=>({...config,...pending});
const current=()=>({...(tab==='network'?bootConfig():config)});
const diffs=(a,b,keys)=>keys.filter(k=>a[k]!==b[k]);
const changed=()=>page==='settings'&&draft&&diffs(current(),draft,[...liveKeys,...bootKeys]).length>0;
function toast(message){
  clearTimeout(toastId);
  $('#toast').innerHTML=icon('ok')+esc(message);$('#toast').hidden=false;
  toastId=setTimeout(()=>$('#toast').hidden=true,3000);
}
function modal(title,body,actions='',cls=''){
  closeMenu();
  const d=$('#dialog');
  d.className=cls;
  d.innerHTML=`<div class="dialog-top row"><h2 id="dialog-title">${title}</h2><button class="icon-btn" aria-label="关闭" data-action="close">${icon('x')}</button></div>
    <div class="dialog-body">${body}</div>${actions?`<div class="actions">${actions}</div>`:''}`;
  if(!d.open)d.showModal();
  (d.querySelector('.actions [data-action="close"]')||d.querySelector('.icon-btn')).focus();
}
function confirmButtons(a,label,danger=false){
  return btn('close','取消')+btn(a,label,'',danger?'danger':'primary');
}
let approved;
function discard(fn){
  approved=fn;modal('放弃未保存的修改？','<p>当前表单中的修改还没有保存。继续操作将丢弃这份草稿。</p>',confirmButtons('discard','放弃修改',true));
}
function finish(message){
  $('#dialog').close();render();if(message)toast(message);
}
function closeMenu(){
  if(menu)menu.setAttribute('aria-expanded','false');
  $('#pop').hidden=true;menu=null;
}

let auth=null, currentUser='', busy=false, dashboard=null, trend=[], refreshed=0;
let machine='', platform='',adminPort=0, accessAt=Date.now(), lastActivity=0, sessionEpoch=0;
let selectedOperation=null,savedAction=null,draftEpoch=null,queryEpoch=0;
let authError='', sourceVersion='';
rooms=[];audit=[];logs=[];archive=[];config={max:128};pending={};connected=running=false;
const dateTime=t=>t?new Date(t).toLocaleString('zh-CN',{hour12:false}):'—';
const actionId=()=>crypto.randomUUID().replaceAll('-','');
const inputActive=()=>{accessAt=Date.now()};
for(const ev of ['pointerdown','keydown','wheel'])document.addEventListener(ev,inputActive,{passive:true});
const fail=(message,status)=>Object.assign(new Error(message),{status});
async function api(path,body=null){
  const sentActivity=accessAt>lastActivity;
  const headers={'X-Console-Active':sentActivity?'1':'0'};
  if(body!==null){headers['Content-Type']='application/json';headers['X-CSRF-Token']=auth?.csrf||''}
  let res;
  try{
    res=await fetch('/admin/api/'+path,{method:body===null?'GET':'POST',headers,credentials:'same-origin',
      cache:'no-store',redirect:'error',body:body===null?undefined:JSON.stringify(body),
      signal:AbortSignal.timeout(body?.op==='restart'||body?.op==='start'?65000:30000)});
  }catch{throw fail('无法连接管理服务，请检查网络后重试。',0)}
  if(sentActivity&&res.ok)lastActivity=accessAt;
  if(path.startsWith('export?')&&res.ok)return await res.blob();
  let data;
  try{data=await res.json()}catch{throw fail('管理服务暂不可用，请稍后重试。',503)}
  if(!res.ok)throw fail(data.error||'请求未完成，请刷新重试。',res.status);
  return data;
}

function clearSession(){
  sessionEpoch++;queryEpoch++;
  auth=null;currentUser='';readonly=false;
  dashboard=null;rooms=[];archive=[];config={max:128};pending={};draft=null;
  tableForm=null;closeProof=null;selectedOperation=null;logs=[];audit=[];trend=[];
  $('#app').hidden=true;$('#main').replaceChildren();$('#header').replaceChildren();$('#sidebar').replaceChildren();
  $('#dialog').close();$('#dialog').replaceChildren();closeMenu();$('#pop').replaceChildren();$('#toast').hidden=true;
  document.body.classList.remove('show-nav','mini');
}

function credentialInput(id,label,secret=false,preset=''){
  const complete=secret?(id==='password'?'current-password':'new-password'):'username';
  return `<div class="login-field"><label for="${id}">${label}</label><div class="login-input">
    ${icon(secret?'lock':'person')}<input required maxLength="${secret?256:40}" type="${secret?'password':'text'}"
    autocomplete="${complete}" id="${id}" value="${esc(preset)}" spellcheck="false" autocapitalize="none"
    placeholder="请输入${label}" aria-describedby="${id}-error">
    ${secret?`<button type="button" class="icon-btn reveal" data-reveal="${id}" aria-label="按住查看${label}" title="按住查看">${icon('eye')}</button>`:''}
    </div><span class="field-error" id="${id}-error"></span></div>`;
}
function showLogin(message=''){
  $('#login').hidden=false;
  const setup=auth?.role==='setup', first=auth?.initial, blocked=!auth||auth.allowed===false;
  const title=setup?'设置管理员账号':'登录管理后台';
  const hint=!auth?'暂时无法连接，请稍后重试。':blocked?'仅允许指定的运维来源完成首次设置。':
    setup?'设置新的用户名和密码后，初始账号将永久停用。':
    first?'首次使用需要验证初始账号，再设置新的管理员账号。':'请使用服务器上的管理账号登录。';
  $('#login').innerHTML=`<div class="login-art" aria-hidden="true">${logo}
    <div class="login-graphic">${rack()}<h2>德州扑克练习室</h2><div class="flex">${icon('server')}RoomServer<i class="vr"></i>管理控制台</div></div>
    <div class="row"><span>${sourceVersion?'v'+esc(sourceVersion):''}</span><span>虚拟筹码 · 联机练习</span></div></div>
    <div class="login-panel"><div class="login-tools">${logo}<span class="badge info">${icon('lock')}管理入口</span></div>
    <div class="login-body">${first&&!blocked?`<div class="login-steps"><span class="flex ${setup?'green':'blue'}"><b>1</b>验证初始账号</span><i></i><span class="flex ${setup?'blue':''}"><b>2</b>设置新账号</span></div>`:''}
    <h1>${title}</h1><p>${hint}</p>
    <div class="entry-link">${icon('lock')}<strong>${adminEntry}</strong></div>
    <form id="auth-form" class="login-fields" novalidate method="post">
    <div id="auth-error" class="note bad" role="alert">${esc(message)}</div>
    ${blocked?btn('retryLogin','重新连接','refresh','primary login-submit'):
      (setup?credentialInput('new-name','新用户名')+credentialInput('new-password','新密码',true)+credentialInput('confirm-password','确认新密码',true):
       credentialInput('username','用户名',false,first?'admin':'')+credentialInput('password','密码',true))+
      `<button type="submit" class="btn primary login-submit">${setup?'保存并进入后台':first?'验证并继续':'登录'}${icon('arrow')}</button>`+
      (setup?btn('logout','退出并返回登录','','link back'):'')}
    </form><div class="local-tip">${icon('shield')}<span>闲置 30 分钟后自动退出。忘记密码需在发布更高版本时明确申请重置。</span></div></div></div>`;
  if(!blocked&&matchMedia('(pointer:fine)').matches)$(setup?'#new-name':first?'#password':'#username').focus({preventScroll:true});
}
async function start(message=''){
  clearSession();
  try{auth=await api('session');sourceVersion=auth.version}
  catch(err){showLogin(err.message);return}
  if(['admin','observer'].includes(auth.role))await enter();
  else showLogin(message);
}
async function enter(){
  currentUser=auth.name;readonly=auth.role==='observer';page='home';group='quick';
  $('#login').hidden=true;$('#login').replaceChildren();$('#app').hidden=false;
  $('#main').innerHTML='<div class="empty">正在读取房间服务…</div>';
  await refresh(true);
}
async function logout(){
  try{await api('logout',{});await start()}catch(err){if(err.status===401)await start();else alertError(err.message)}
}
function alertError(message){
  const dialog=$('#dialog');
  if(dialog.open){
    let holder=dialog.querySelector('.inline-failure');
    if(!holder){holder=document.createElement('div');holder.className='note bad inline-failure';holder.setAttribute('role','alert');dialog.querySelector('.dialog-body').prepend(holder)}
    holder.textContent=message;holder.scrollIntoView({block:'nearest'});
  }else if(!currentUser&&$('#auth-error'))$('#auth-error').textContent=message;
  else toast(message);
}
async function authenticate(event){
  event.preventDefault();
  if(busy||!auth)return;
  const setup=auth.role==='setup',name=$(setup?'#new-name':'#username').value.trim();
  const password=$(setup?'#new-password':'#password').value;
  const confirm=setup?$('#confirm-password').value:null;
  if(!name||!password.trim())return alertError('请填写用户名和密码。');
  if(setup&&password!==confirm)return alertError('两次输入的密码不一致。');
  busy=true;
  const action=event.submitter;if(action)action.disabled=true;
  try{
    auth=await api(setup?'setup':'login',{name,password,confirm});
    if(auth.role==='setup')showLogin();
    else {busy=false;await enter()}
  }catch(e){
    if(setup&&(e.status===401||e.status===403))await start(e.message);
    else alertError(e.message);
  }finally{if(action)action.disabled=false;busy=false}
}
function maskPasswords(){
  document.querySelectorAll('[data-reveal]').forEach(btn=>$('#'+btn.dataset.reveal).type='password');
}
$('#login').addEventListener('submit',authenticate);
$('#login').addEventListener('input',event=>{
  const input=event.target;
  input.removeAttribute('aria-invalid');$('#'+input.id+'-error').textContent='';$('#auth-error').textContent='';
  if(input.id==='new-password'){$('#confirm-password-error').textContent='';$('#confirm-password').removeAttribute('aria-invalid')}
});
$('#login').addEventListener('pointerdown',event=>{
  const button=event.target.closest('[data-reveal]');
  if(!button||button.disabled||event.button!==0)return;
  event.preventDefault();button.setPointerCapture(event.pointerId);
  $('#'+button.dataset.reveal).type='text';
});
$('#login').addEventListener('keydown',event=>{
  if(event.target.dataset.reveal&&['Enter',' '].includes(event.key)){
    event.preventDefault();$('#'+event.target.dataset.reveal).type='text';
  }
});
for(const type of ['pointerup','pointercancel','lostpointercapture','keyup','focusout'])$('#login').addEventListener(type,maskPasswords);

window.addEventListener('blur',maskPasswords);


// Each response is one server snapshot. Keep the last real values when
// offline, and never replace a form being edited on a five-second refresh.
function mapDesk(t){
  return {...t,host:t.host||'—',rev:t.revision,closedAt:dateTime(t.closedAt*1000)};
}
function useSnapshot(data){
  machine=data.host;platform=data.platform;adminPort=data.port;
  dashboard=data.snapshot;trend=data.history;
  const g=dashboard.game||{};
  running=dashboard.running;connected=dashboard.connected;
  fault=!!g.fault;tableFault=!!g.tableFault;waiting=running&&g.waiting;
  const all=dashboard.rooms.map((r,index)=>({...mapDesk(r),index}));
  archive=all.filter(r=>r.closed);savedTables=all.filter(r=>!r.closed&&r.quick);
  rooms=running?all.filter(r=>!r.closed):[];
  config={max:128,message:'',port:'',url:'',origin:'',...(g.policy||{}),...(g.boot||{})};
  pending=dashboard.config?Object.fromEntries(diffs(config,dashboard.config,bootKeys).map(k=>[k,dashboard.config[k]])):{};
  updated=new Date(dashboard.updated);
  const elapsed=Math.max(0,Math.floor((dashboard.updated-g.started)/1000));
  uptime=g.started?fmtDuration(Math.floor(elapsed/60),elapsed%60):'—';
}
async function refresh(force=false){
  if(!currentUser||busy&&!force)return;
  const id=++queryEpoch,epoch=sessionEpoch;
  const active=document.activeElement, preserve=active?.closest('#main')&&active.matches('input,textarea,select');
  const previous=connected, oldRunning=running, oldWaiting=waiting;
  try{
    const data=await api('snapshot?hours='+range+(force?'&refresh=1':''));
    if(id!==queryEpoch||epoch!==sessionEpoch)return;
    useSnapshot(data);
    if(!readonly&&['logs','audit'].includes(page)){
      const rows=await api(page==='logs'?'events':'audit');
      if(id!==queryEpoch||epoch!==sessionEpoch)return;
      if(page==='logs')logs=rows.map(e=>[dateTime(e.at),['警告','错误'].includes(e.kind)?e.kind:'信息',e.kind,e.message]);
      else audit=rows.map(e=>[dateTime(e.at),e.ok?'成功':'失败',e.who,e.kind+' · '+e.message]);
    }
    if(!force&&previous===connected&&oldRunning===running&&oldWaiting===waiting&&
      (menu||preserve||changed()||$('#dialog').open))return;
    render();
  }catch(e){
    if(epoch!==sessionEpoch||id!==queryEpoch)return;
    if(e.status===401||e.status===403)return await start('登录已过期，请重新登录。');
    connected=false;
    if(dashboard){render();if($('#dialog').open)alertError('连接已断开，操作暂停。')}
    else $('#main').innerHTML='<div class="empty">'+esc(e.message)+btn('refresh','重试','refresh')+'</div>';
  }
}
function layout(){
 const nav=k=>`<button title="${pages[k][0]}" aria-label="${pages[k][0]}" data-action="page:${k}" class="nav ${page===k?'active':''}" ${page===k?'aria-current="page"':''}>${icon(pages[k][1])}<span>${pages[k][0]}</span>${k==='rooms'?`<span class="nav-count">${rooms.length}</span>`:''}</button>`;
 const g=dashboard.game||{};
 $('#sidebar').innerHTML=logo+`<nav><div class="section-label">运行监控</div>${(readonly?['home','rooms']:['home','rooms','logs']).map(nav).join('')}
 ${readonly?'':`<hr><div class="section-label">管理与配置</div>${['settings','service','audit'].map(nav).join('')}`}</nav>
 <div class="side-end">${rack()}<b>RoomServer v${esc(g.version||sourceVersion)}</b>房间协议 ${g.protocol||'—'} &nbsp;·&nbsp; systemd</div>`;
 $('#header').innerHTML=`<div class="flex"><button class="icon-btn" data-action="nav" aria-label="切换导航">${icon('menu')}</button>
 <i class="vr"></i><div class="host">${icon('server')}<b>${esc(machine)}</b><span class="badge">${esc(platform.split(' ')[0])}</span></div></div>
 <div class="flex"><button class="plain guide" data-action="guide" aria-label="使用说明">${icon('book')}<span>使用说明</span></button><i class="vr"></i>
 <button class="plain account" data-action="menu:user" aria-label="账户与权限"><span class="avatar">${esc([...currentUser][0].toUpperCase())}</span>
 <span class="user-name">${esc(currentUser)}</span>${icon('down','arrow')}</button></div>`;
}
function banners(){
 const strip=(kind,text,action='',title='')=>`<div class="strip ${kind}">${icon(kind==='info'?'info':'alert')}<div class="grow">${text}</div>${action?link(action,title):''}</div>`;
 return (!connected?strip('bad','管理连接中断，保留上次快照。恢复连接前无法提交操作。','reconnect','重新连接'):'')+
 (readonly?strip('info','观察员可查看运行概览和房间摘要。'):'')+
 (connected&&dashboard.problem?strip('bad',esc(dashboard.problem)):'')+
 (fault?strip('bad','入座即玩盈利榜存储异常，待入账 '+(dashboard.game?.pending||0)+' 条。暂停常驻桌发牌和停服，好友房可正常开局。',isLocked()?'':'retry','重试写入'):'')+
 (tableFault?strip('bad','常驻桌存储异常，暂停受影响牌桌的入座及下一手发牌，暂不能停服。',isLocked()?'':'retry','重试写入'):'')+
 (waiting?strip('wait','等待好友房结束、常驻桌清空后'+(waiting==='restart'?'重启':'停服')+'，原玩家仍可重连。',readonly||page==='service'?'':'page:service','查看进度'):'')+
 (Object.keys(pending).length?strip('info','有 '+Object.keys(pending).length+' 项启动参数待生效。','pending','查看变更'):'');
}
function render(){
  if(!currentUser)return;
  closeMenu(); layout();
  const [label,color]=status();
  const mainAction=running?btn('menu:power','服务操作'+icon('down','arrow'),'power','primary'):btn('op:start','启动服务','power','primary');
  const ops=`<div class="act"><span class="sub updated">更新于 ${time(updated)}</span>
    <button class="btn" id="refresh" data-action="refresh" title="刷新数据" aria-label="刷新数据">${icon('refresh')}</button>
    ${readonly?'':['home','service'].includes(page)?mainAction:page==='rooms'?createButton():''}</div>`;
  const title=`<div class="page-head row"><div class="flex"><h1>${pages[page][0]}</h1>
    ${['home','service'].includes(page)?badge(label,color+' status')+(running?`<span class="sub">已运行 ${uptime}</span>`:''):''}</div>${ops}</div>`;
  $('#main').innerHTML=title+banners()+({home:homeView,rooms:roomView,settings:settingsView,service:serviceView,logs:logView,audit:logView})[page]();
  plotObserver.disconnect();
  if(page==='home'){drawChart();plotObserver.observe($('#plot'))}
  if(page==='settings')syncForm();
  if(isLocked())document.querySelectorAll('#main [data-action^="op:"], #main [data-action="menu:power"], #main [data-action="cancelWait"], #main [data-action="drain"]').forEach(el=>el.disabled=true);
}
function go(next){
  document.body.classList.remove('show-nav');
  if(next===page)return;
  if(changed())return discard(()=>{draft=null;go(next)});
  if(next==='rooms')group='quick';
  if(readonly&&!['home','rooms'].includes(next))return;
  page=next;draft=null;tab='rules';filter='all';search='';render();window.scrollTo(0,0);refresh(true);
}

function amount(n){return Number.isFinite(n)?(n/1073741824).toLocaleString('zh-CN',{maximumFractionDigits:2})+' GiB':'—'}
function percent(m){return m?.total>0?Number((m.used*100/m.total).toFixed(1)):null}
function meterDetails(k){
 const ram=k==='ram',value=dashboard.reading?.[k];
 const rows=[['统计范围',ram?'整机物理内存':'游戏数据所在文件系统'],['占用比例',value?percent(value)+'%':'—'],
 ['已用容量',amount(value?.used)],['总容量',amount(value?.total)],['可用容量',amount(value?.free)]];
 if(ram)rows.push(['RoomServer 进程驻留内存',running&&dashboard.game?.rss?num(Math.round(dashboard.game.rss/1048576))+' MiB':'—']);
 modal(ram?'服务器内存占用':'数据盘占用',`<div class="row">${badge(connected?'实时采样':'上次快照','info',false)}<span class="sub">${dateTime(updated)}</span></div>`+
 detailList(rows)+'<div class="note info">'+(ram?'整机已用量为内存总量减去可用内存。':'包含同一分区内其他文件的占用。')+'</div>',btn('close','关闭'));
}
function curve(pts){
  const slope=pts.map((p,i)=>{
    const before=p[1]-(pts[i-1]||p)[1],after=(pts[i+1]||p)[1]-p[1];
    return before*after>0?2*before*after/(before+after):0;
  });
  return 'M'+pts[0]+pts.slice(1).map(([x,y],i)=>{
    const [a,b]=pts[i],d=(x-a)/3;
    return `C${a+d},${b+slope[i]/3} ${x-d},${y-slope[i+1]/3} ${x},${y}`;
  }).join('');
}
function spark(data,color,id){
  const pts=data.map((n,i)=>[i*100/(data.length-1),38-n]);
  const line=curve(pts);
  return `<svg class="spark" viewBox="0 0 100 42" preserveAspectRatio="none" aria-hidden="true">
    <defs><linearGradient id="s${id}" x2="0" y2="1"><stop stop-color="${color}" stop-opacity=".23"/><stop offset="1" stop-color="${color}" stop-opacity="0"/></linearGradient></defs>
    <path d="${line}V42H0Z" fill="url(#s${id})"/><path d="${line}" fill="none" stroke="${color}" stroke-width="2" vector-effect="non-scaling-stroke"/></svg>`;
}
// 只有在线人数与三个资源指标提供小趋势图。房间与连接直接显示计数及上下文。

function metrics(){
 const r=dashboard.reading||{};
 function series(k){
   const data=trend.slice(-28).map(d=>['ram','disk'].includes(k)?percent(d[k]):d[k]).filter(Number.isFinite);
   if(data.length<2)return null;
   const base=Math.min(...data),delta=Math.max(...data)-base;
   return data.map(x=>delta?5+29*(x-base)/delta:14);
 }
 const cards=[
   ['在线玩家','users',r.online??'—','人','#416ff8','#eaf0ff',`含 ${sum('watch')} 人观战`,series('online')],
   ['当前房间','layers',r.rooms??'—',readonly?'间':'/ '+config.max,'#8a61f5','#f1edff',`常驻桌 ${activeTables().length} · 好友房 ${friendRooms().length}`],
   ['<span>WebSocket<span class="hide-xs"> 连接</span></span>','pulse',r.sockets??'—','个','#0cb28e','#e1f8f1','连接上限 900 个'],
   ['CPU 使用率','cpu',r.cpu??'—',r.cpu==null?'':'%','#f29532','#fff3e2',running?'RoomServer 进程':'进程已停止',series('cpu')],
   ['内存使用率','memory',percent(r.ram)??'—',r.ram?'%':'','#159aca','#e4f6fc',amount(r.ram?.used)+' / '+amount(r.ram?.total),series('ram'),'ram'],
   ['磁盘使用率','disk',percent(r.disk)??'—',r.disk?'%':'','#eb6584','#ffedf2',amount(r.disk?.used)+' / '+amount(r.disk?.total),series('disk'),'disk']
 ];
  return `<div class="metric-wrap"><div class="grid metrics">${cards.map(([name,ic,n,unit,color,tint,caption,data,key],i)=>{
    const tag=key?'button':'div';
    const action=key?` data-action="meter:${key}" title="已用 / 总容量，点击查看详情"`:'';
    return `<${tag} class="card stat" style="--hue:${color};--tint:${tint}"${action}>
      <span class="stat-name"><span class="mark">${icon(ic)}</span>${name}</span>
      <span class="stat-readout"><span class="stat-value"><strong>${n}</strong><span>${unit}</span></span>
      ${data?spark(data,color,i):''}</span>
      <span class="stat-caption">${caption}${key?icon('right'):''}</span></${tag}>`;
  }).join('')}</div></div>`;
}
function chartCard(){
  return `<section class="card chart-card"><div class="card-head row"><h2>在线趋势</h2>${segment([['1','1 小时'],['6','6 小时'],['24','24 小时']],'range',range)}</div>
    <div class="flex legend"><span class="dot-label" style="--color:#416ff8">在线玩家</span></div>
    <div class="plot" id="plot"></div></section>`;
}
function drawChart(){
  const el=$('#plot');if(!el)return;
  const w=el.clientWidth,h=el.clientHeight;if(!w||!h)return;
  const x0=30,y0=h-27,ww=w-x0-17,hh=y0-14;

  const values=trend.filter(v=>Number.isFinite(v.online));
  if(!values.length){el.innerHTML='<div class="empty">尚无有效在线数据</div>';return}
  const data=values.map(d=>d.online),count=data.length-1;
  const step=Math.max(1,Math.ceil(Math.max(...data)/5));
  const start=+updated-Number(range)*3600000,span=Number(range)*3600000;
  const pos=i=>x0+Math.min(1,Math.max(0,(values[i].at-start)/span))*ww;
  const y=n=>y0-n*hh/(5*step);
  const label=i=>time(new Date(values[i].at));
  const color='#416ff8';
  let svg='';
  for(let i=0;i<=5;i++){
    const py=y(i*step);
    svg+=`<text x="19" y="${py+4}" text-anchor="end">${i*step}</text><path d="M${x0} ${py}h${ww}" stroke="#e5eaf2" stroke-dasharray="${i?'4 4':'0'}"/>`;
  }
  const labels=w<400?3:5;
  for(let i=0;i<=labels;i++)svg+='<text x="'+(x0+ww*i/labels)+'" y="'+(h-4)+'" text-anchor="middle">'+time(new Date(start+span*i/labels)).slice(0,5)+'</text>';
  const point=i=>`<circle cx="${pos(i)}" cy="${y(data[i])}" r="4.2" fill="${color}" stroke="white" stroke-width="2"/>`;
  // Use actual timestamps, leaving periods before the first sample empty.
  const line=data.map((n,i)=> (i?'L':'M')+pos(i)+','+y(n)).join(' ');
  svg+=`<defs><linearGradient id="online-fill" x2="0" y2="1"><stop stop-color="${color}" stop-opacity=".18"/><stop offset="1" stop-color="${color}" stop-opacity=".015"/></linearGradient></defs>
    <path d="${line}V${y0}H${pos(0)}Z" fill="url(#online-fill)"/><path d="${line}" fill="none" stroke="${color}" stroke-width="2.8" stroke-linecap="round"/>${point(count)}`;
  el.innerHTML=`<svg tabindex="0" role="img" aria-label="近 ${range} 小时在线人数，按左右方向键查看数据">${svg}<g id="cursor"></g></svg><div class="tip" hidden></div>`;
  const tip=el.querySelector('.tip'),cursor=$('#cursor');let index=count;
  function show(i){
    index=Math.max(0,Math.min(count,i));
    const px=pos(index);
    cursor.innerHTML=`<path d="M${px} 13V${y0}" stroke="#94a5c4" stroke-dasharray="4 3"/>${point(index)}`;
    tip.innerHTML=label(index)+`<div class="row"><span class="dot-label" style="--color:#81aaff">在线玩家</span><b>${data[index]}</b></div>`;
    tip.hidden=false;tip.style.left=Math.max(0,px+155>w?px-150:px+10)+'px';tip.style.top='7px';
  }
  const hide=()=>{tip.hidden=true;cursor.innerHTML=''};
  el.onpointermove=el.onpointerdown=e=>show(data.reduce((a,_,i)=>Math.abs(pos(i)-(e.clientX-el.getBoundingClientRect().left))<Math.abs(pos(a)-(e.clientX-el.getBoundingClientRect().left))?i:a,0));
  el.onpointerleave=el.onfocusout=hide;
  el.onkeydown=e=>{
    if(e.key==='ArrowLeft'||e.key==='ArrowRight'){e.preventDefault();show(index+(e.key==='ArrowLeft'?-1:1))}
    if(e.key==='Escape')hide();
  };
}
const plotObserver=new ResizeObserver(drawChart);
function toggle(k,value,source,locked=false){
  return `<button class="track-btn" role="switch" aria-checked="${value}" aria-label="${names[k]}" data-action="${source}:${k}" ${disabled(isLocked()||locked)}><span>${value?'开':'关'}</span><i class="track"></i></button>`;
}
function setting(k,quick=false){
  const c=quick?config:draft,blocked=(waiting&&k!=='notice')||(fault&&k==='create')||(tableFault&&k==='quick');
  const hint=blocked?(!waiting?'写入恢复后按原策略开放':'等待空房期间暂停'):descriptions[k];
  return `<div class="setting row"><div><b>${names[k]}</b><p class="sub">${hint}</p></div>${toggle(k,blocked?false:c[k],quick?'quick':'edit',blocked||!running)}</div>`;
}

function homeView(){
 const control=readonly?block('连接信息',detailList([['服务状态',status()[0]],['房间协议',dashboard.game?.protocol||'—'],['最后采样',time(updated)],['权限','观察员 · 只读']])):
 `<section class="card quick"><div class="card-head row"><h2>快捷设置</h2>${link('page:settings','全部设置','right')}</div>
 <div class="quick-body">${['create','join','notice'].map(k=>setting(k,true)).join('')}</div></section>`;
 return `<div class="grid">${metrics()}<div class="grid columns">${chartCard()}${control}</div>
 ${block('当前房间 <span class="chip">'+rooms.length+'</span>',roomTable(rooms.slice(0,5)),
 `<div class="flex">${readonly?'':createButton(true)+'<i class="vr"></i>'}${link('page:rooms','查看全部','right')}</div>`)}</div>`;
}

const palette=[['#e6efff','#305ac7'],['#f3eaff','#7949b5'],['#dff6f1','#037e70'],['#fff0e1','#ae6012'],['#ffe8ee','#ab4567']];
function player(r){
  const [bg,fg]=palette[r.index%palette.length];
  return `<div class="flex player"><span class="avatar" style="background:${bg};color:${fg}">${esc(r.host[0])}</span>${esc(r.host)}</div>`;
}
const roomState=r=>r.closed?badge('已归档',''):r.playing?badge('进行中'):r.quick?(r.seats?badge('等人中','wait'):badge('空桌','info')):badge('待开局','wait');
function roomTable(list){
  const home=page==='home';
  return `<table><thead><tr><th>房间号</th><th class="hide-sm">${home?'桌名 / 房主':'房主'}</th><th>座位占用</th><th class="hide-md">在线人数</th>
    <th>房间状态</th><th class="hide-sm">${home?'模式':'已开房时长'}</th><th>操作</th></tr></thead><tbody>${list.map(r=>`<tr>
    <td class="code">${r.id}</td><td class="hide-sm">${r.quick?`<div class="room-name">${seatMap(r)}<b>${esc(r.name)}</b></div>`:player(r)}</td>
    <td><div class="flex seat"><span class="seat-bars">${Array.from({length:r.capacity},(_,i)=>`<i class="${i<r.seats?'filled':''}"></i>`).join('')}</span>${r.seats} / ${r.capacity}</div></td>
    <td class="hide-md">${r.online} 人</td><td>${roomState(r)}</td><td class="hide-sm">${home?(r.quick?'入座即玩':'好友房'):fmtDuration(r.minutes)}</td>
    <td class="room-link">${link('room:'+r.id,'<span>查看</span>详情','right')}</td></tr>`).join('')||
    `<tr><td colspan="7" class="empty">${icon('layers')}${!running?'服务已停止':!rooms.length?'当前没有房间':'未找到匹配的房间'}</td></tr>`}</tbody></table>`;
}
// 仅显示占座数量，不推测玩家所在的物理座次。蓝点为已占座，空心为可用座位。
function seatMap(t){
  const seats=Array.from({length:t.capacity},(_,i)=>{
    const angle=i*Math.PI*2/t.capacity;
    const x=52+43*Math.cos(angle),y=31+23*Math.sin(angle);
    return `<circle cx="${x}" cy="${y}" r="5.7" fill="${(t.positions?.length?!!t.positions[i]:i<t.seats)?'#6197ff':'#fff'}" stroke="${(t.positions?.length?!!t.positions[i]:i<t.seats)?'#d9ebff':'#a8bfd4'}" stroke-width="2"/>`;
  });
  return `<svg viewBox="0 0 104 62" class="room-mini" aria-hidden="true">
    <ellipse cx="52" cy="31" rx="45" ry="24" fill="${t.closed?'#75859c':'#0c635b'}" stroke="#183453" stroke-width="4"/>
    <ellipse cx="52" cy="31" rx="37" ry="17" fill="none" stroke="#c1e9cf" opacity=".58"/>
    <path d="M52 21c-4 6-10 7-10 12 0 4 5 6 9 2l-2 6h6l-2-6c4 4 9 2 9-2 0-5-6-6-10-12" fill="#ddf5e3" opacity=".65"/>${seats.join('')}</svg>`;
}
function filteredRooms(){
  const list=group==='archive'?archive:group==='quick'?activeTables():friendRooms();
  return list.filter(r=>(r.id+' '+(r.name||r.host)).toLowerCase().includes(search.trim().toLowerCase())&&
    (filter==='all'||(filter==='playing'&&r.playing)||(filter==='ready'&&!r.playing)||(filter==='empty'&&!r.seats)||
      (filter==='full'&&r.seats===r.capacity)||(filter==='next'&&r.next)));
}
function filters(placeholder,opts){
  return `<div class="act"><label class="search">${icon('search')}<input id="search" type="search" placeholder="${placeholder}" aria-label="${placeholder}" value="${esc(search)}"></label>
    ${opts?`<select id="filter" aria-label="筛选">${Object.entries(opts).map(([v,label])=>`<option value="${v}" ${v===filter?'selected':''}>${label}</option>`).join('')}</select>`:''}</div>`;
}
function roomResults(list){
  if(group==='friend')return roomTable(list);
  if(!list.length){
    const msg=search||filter!=='all'?'未找到匹配的房间':group==='archive'?'尚无已关闭的常驻桌':!running?'服务已停止，重启后恢复未关闭的常驻桌':'暂时没有常驻桌，可点击「创建房间」上架第一张牌桌。';
    return `<div class="empty">${icon('layers')}${msg}</div>`;
  }
  const labels=group==='archive'?['房间名称','末次盲注','玩家人数','手数','关闭时间','操作']:['常驻牌桌','盲注 / 带入范围','占座 / 容量','观战','状态','操作'];
  return `<div class="quick-list"><div class="quick-row quick-labels">${labels.map(l=>`<span>${l}</span>`).join('')}</div>
    ${list.map(r=>{
      const action=(op,label,danger=false)=>`<button class="link ${danger?'red':''}" data-action="${op}:${r.id}" ${disabled(op==='report'?readonly||!connected||!running:op!=='room'&&cannotManage())}>${label}</button>`;
      const cell=(i,value,sub='')=>`<div class="quick-cell"><span class="mobile-key">${labels[i]}</span>${value}${sub?`<p class="sub">${sub}</p>`:''}</div>`;
      return `<div class="quick-row"><button class="room-name" data-action="room:${r.id}">${seatMap(r)}
        <span><b>${esc(r.name)}</b><small>#${r.id}</small></span></button>
        ${cell(1,blindText(r),r.closed?'':buyText(r))}
        ${cell(2,r.closed?r.owners+' 人':`<b>${r.seats} / ${r.capacity}</b>`,r.closed?'':r.seats===r.capacity?'已满座':'余 '+(r.capacity-r.seats)+' 席')}
        ${cell(3,r.closed?r.hand+' 手':r.watch+' 人')}
        <div class="quick-cell">${r.closed?`<span class="small">${r.closedAt}</span>`:roomState(r)}
          ${r.next?'<p class="sub"><span class="blue">本手后调整</span></p>':''}</div>
        <div class="quick-actions">${action('room','详情')}${r.closed?'':action('editDesk','调整参数')}${action('report','房间统计')}${r.closed?'':action('closeDesk','关闭房间',true)}</div>
        ${r.next?`<div class="next-line"><b>本手结束后</b>${esc(r.next.name)} · ${r.next.capacity} 人桌 · 盲注 ${blindText(r.next)} · 带入 ${buyText(r.next)} · ${clockText(r.next)}</div>`:''}
      </div>`;
    }).join('')}</div>`;
}
function roomView(){
  const list=filteredRooms(),quick=group==='quick',friend=group==='friend';
  const tabs=[['quick','入座即玩',activeTables().length],['friend','好友房',friendRooms().length],['archive','已归档',archive.length]];
  const hint=quick?'常驻桌无需口令，满两人自动开局，空桌保留。':friend?'好友房由玩家创建，入房审批和牌局操作由房主处理。':'已关闭的常驻桌只供查询，重启后不会重新上架。';
  const status=friend?{all:'全部状态',playing:'进行中',ready:'待开局'}:quick?{all:'全部状态',playing:'进行中',empty:'空桌',full:'已满座',next:'待调整'}:null;
  const problem=!running?'服务已停止，启动后可创建房间。':atLimit()?'已达到房间上限。关闭闲置常驻桌或在服务器设置中调整上限。':!readonly&&!config.quick?'已暂停新的观战和入座，可在服务器设置中恢复。':'';
  return `<div class="grid">${problem&&quick?`<div class="note wait">${problem}</div>`:''}
    <section class="card"><div class="bar room-tabs">${tabs.map(([k,title,n])=>`<button data-action="group:${k}" aria-pressed="${group===k}">${title}<span class="chip">${n}</span></button>`).join('')}</div>
    <div class="row card-head rooms-top"><div class="room-hint">${hint}</div>${filters(friend?'搜索房间号或房主':'搜索房间号或桌名',status)}</div>
    <div id="results" class="line">${roomResults(list)}</div>
    <div class="actions"><span class="sub">共 <b id="count">${list.length}</b> 间　${group==='archive'?'归档不占房间名额。':'占座包含等候和离线保座，观战单独计数。'}</span>
    <span class="sub" style="margin-right:0">开放房间 ${rooms.length}${readonly?'':' / '+config.max}</span></div></section></div>`;
}
function roomDetails(id){
  const r=rooms.find(r=>r.id===id)||archive.find(r=>r.id===id);if(!r)return;
  if(r.quick)return deskDetails(r);
  modal('好友房 #'+id,`<div class="row">${player(r)}${roomState(r)}</div>
    <div class="impact"><div><strong>${r.online}</strong>在线人数</div><div><strong>${r.watch}</strong>未占座观战</div><div><strong>${r.offline}</strong>离线保座</div></div>
    ${detailList([['房主',esc(r.host)],['已占座位',r.seats+' / '+r.capacity],['在线占座',r.seats-r.offline+' 人'],['已开房时长',fmtDuration(r.minutes)],['断线保座时间','30 秒']])}
    <div class="note info">好友房由房主审批加入和管理牌局。后台不提供底牌、口令、邀请或重连凭据。</div>`,'','sheet');
}
function tablePreview(t){
  return `<div class="table-preview">${seatMap(t)}<div class="grow"><div class="mini-label"><b>${esc(t.name||'新建常驻牌桌')}</b>${t.id?`<span class="small">#${t.id}</span>`:''}</div>
    <p>入座即玩 · ${t.capacity} 人桌 · ${t.sb?'盲注 '+blindText(t):'待设置盲注'}</p></div></div>`;
}
const summaryBox=items=>`<div class="num-summary">${items.map(([name,value])=>`<div><strong>${value}</strong>${name}</div>`).join('')}</div>`;
function deskDetails(r){
  const next=r.next;
  const stats=r.closed?[['关闭时间',r.closedAt],['累计手数',r.hand+' 手'],['房间状态','已关闭 · 统计已归档']]:
    [['房间状态',roomState(r)],['在线人数',r.online+' 人（含观战）'],['占用座位',r.seats+' / '+r.capacity],['剩余空位',r.capacity-r.seats+' 席'],['牌局进度',r.hand?'第 '+r.hand+' 手':'尚未发牌']];
  if(r.closure)stats.push(['关房清退',r.closure.count+' 人'],['退回本手投入',num(r.closure.refund)+' 筹码'],['本次结清带出',num(r.closure.payout)+' 筹码']);
  const notice=next?`<div class="note info table-pending"><b>已通知全桌，本手结束后调整</b><p>${esc(next.name)} · ${next.capacity} 人桌 · 盲注 ${blindText(next)} · 可带入 ${buyText(next)} · ${clockText(next)}</p>
    </div>`:'';
  const buttons=(r.closed||cannotManage()?'':btn('closeDesk:'+r.id,'关闭房间','','red'))+
    (readonly?'':btn('report:'+r.id,'房间统计','file'))+(r.closed||cannotManage()?'':btn('editDesk:'+r.id,'调整参数','sliders','primary'));
  modal('常驻桌详情',tablePreview(r)+(r.closed?'':summaryBox([['在线在座',r.seats-r.queued-r.offline],['等候发牌',r.queued],['离线保座',r.offline],['观战',r.watch]]))+
    notice+detailList([...stats,['带入范围',buyText(r)+' 筹码'],['默认带入',num(r.buyMax)+' 筹码'],['行动规则',clockText(r)],['暂离规则','单次超过 5 分钟离座转观战']])+
    `<p class="table-note">${r.closed?'已移出大厅。用相同名称创建新房间时，将分配新编号和独立统计。':'等候发牌和断线保座均占座。新玩家首次发到牌才记录带入，纯观战不会产生积分。空桌在服务重启后仍然保留。'}</p>`,buttons,'sheet');
}
// 沿用 QuickTable 的整数筹码预算，为九人同时带入留出空间。
const maxBuyIn=Math.floor(2147483647/9),maxSmallBlind=Math.floor(maxBuyIn/200);
// The desk clock limits a decision. The five-minute absence rule is independent.
function clockText(t){
  return t.autoAway===false?'自动暂离已关闭':'行动限时 '+(t.awaySeconds||60)+' 秒 · 超时自动暂离';
}
function openTableForm(r){
  if(cannotManage()||r?.closed||(!r&&atLimit()))return;
  const data=r?.next||r,sb=data?.sb||5;
  tableForm={instance:dashboard.game.instance,id:r?.id||'',name:data?.name||'',capacity:data?.capacity||6,sb,rev:r?.rev,
    autoAway:data?.autoAway??true,awaySeconds:data?.awaySeconds||60,...(data?buySettings(data):recommendedBuy(sb))};
  drawTableForm();
}
function drawTableForm(){
  const f=tableForm,r=liveTable(f.id);
  const explain=!r?'发布到「入座即玩」大厅。无需房主或口令，服务重启后仍保留。':r.playing?'进行中的手牌沿用当前参数。新参数在本手结算后、下一手发牌前生效。':'当前未在发牌，保存后立即生效。';
  modal(r?'调整房间参数':'创建房间',`<div id="desk-preview">${tablePreview(f)}</div>
    <div class="quick-inputs">
      <label class="field"><span class="row"><b>房间名称</b><small id="title-length" class="sub"></small></span>
        <input id="desk-name" value="${esc(f.name)}" placeholder="请输入 1–10 字的房间名称" autocomplete="off"></label>
      <div><b>最大人数</b><div class="cap-group" role="group" aria-label="最大人数">${[2,3,4,5,6,7,8,9].map(n=>`<button aria-pressed="${f.capacity===n}" data-action="capacity:${n}">${n}</button>`).join('')}</div></div>
      <div class="blinds-input"><label class="field"><b>小盲</b><input id="desk-sb" inputmode="numeric" value="${f.sb}" autocomplete="off"></label>
        <div class="field"><b>大盲（×2）</b><output class="read-value" id="desk-bb"></output></div></div>
      <div class="buy-preview" role="group" aria-label="带入范围">
        <div class="row range-head"><b>带入范围（筹码）</b>${link('resetBuy','恢复推荐','refresh')}</div>
        <div class="blinds-input">
          <label class="field"><span class="row">最小带入<small id="min-source"></small></span>
            <input id="desk-min" inputmode="numeric" autocomplete="off" aria-label="最小带入" aria-describedby="table-error" value="${f.buyMin}"></label>
          <label class="field"><span class="row">最大带入<small id="max-source"></small></span>
            <input id="desk-max" inputmode="numeric" autocomplete="off" aria-label="最大带入" aria-describedby="table-error" value="${f.buyMax}"></label>
        </div>
        <div class="row range-hint" aria-live="polite"><span>推荐 <output id="desk-bounds"></output>（40–100 BB）</span><span id="desk-default"></span></div>
      </div>
      <div class="away-form">
        <div class="row"><b>超时自动暂离</b>${toggle('autoAway',f.autoAway,'deskTimer')}</div>
        <label class="row" id="desk-time-field" ${f.autoAway?'':'hidden'}>每次行动限时
          <span class="flex"><input id="desk-seconds" aria-label="每次行动限时（秒）" inputmode="numeric" autocomplete="off" aria-describedby="table-error" value="${f.awaySeconds}">秒</span></label>
        <small class="sub">开启后从可行动时开始倒计时。单次暂离超过 5 分钟转为观战，回来后重新计时。</small>
      </div>
      <div id="table-error" role="alert"></div>
    </div><p class="table-note">${explain}</p>`,confirmButtons('saveDesk',r?'保存调整':'创建并上架'),'quick-form');
  updateTableForm();$('#desk-name').focus({preventScroll:true});
}
function updateTableForm(changedInput=''){
  const f=tableForm,r=liveTable(f.id);
  const title=$('#desk-name').value.trim(),raw=$('#desk-sb').value;
  const value=/^\d{1,10}$/.test(raw)?Number(raw):0;
  const valid=value>=1&&value<=maxSmallBlind;
  f.name=title;f.sb=valid?value:0;
  $('#desk-preview').innerHTML=tablePreview({...f,name:title.length>10?'名称过长':title,seats:r?.seats||0});
  $('#title-length').textContent=title.length+' / 10';
  $('#desk-bb').textContent=valid?num(2*value):'—';
  // 编辑中的空值、错误值也保留给用户修正。只有未手填的一端会随盲注联动。
  const recommended=recommendedBuy(value);
  for(const [key,inputId,flag,sourceId] of [['buyMin','desk-min','minManual','min-source'],['buyMax','desk-max','maxManual','max-source']]){
    const input=$('#'+inputId),source=$('#'+sourceId);
    if(changedInput===inputId)f[flag]=true;
    if(!f[flag])input.value=valid?recommended[key]:'';
    f[key]=/^\d{1,10}$/.test(input.value)?Number(input.value):0;
    source.textContent=f[flag]?'手动':'跟随盲注';
    source.classList.toggle('manual',f[flag]);
    input.setAttribute('aria-invalid',String((valid||f[flag])&&(!f[key]||f[key]>maxBuyIn)));
  }
  const seconds=$('#desk-seconds'), validSeconds=/^[0-9]{1,4}$/.test(seconds.value)&&Number(seconds.value)>0&&Number(seconds.value)<=3600;
  if(validSeconds)f.awaySeconds=Number(seconds.value);
  seconds.setAttribute('aria-invalid',String(f.autoAway&&!validSeconds));
  const reversed=f.buyMin>0&&f.buyMax>0&&f.buyMin>f.buyMax;
  if(reversed)for(const id of ['#desk-min','#desk-max'])$(id).setAttribute('aria-invalid','true');
  $('#desk-bounds').textContent=valid?buyText(recommended):'—';
  $('#desk-default').textContent=valid&&f.buyMin&&f.buyMax&&!reversed&&f.buyMax<=maxBuyIn?
    (f.buyMin===f.buyMax?'固定带入 ':'玩家默认 ')+num(f.buyMax):'';
  $('#dialog [data-action="resetBuy"]').disabled=!valid||(!f.minManual&&!f.maxManual);
  let error='';
  if(title.length>10||/[\x00-\x1f\x7f-\x9f\ud800-\udfff<>]/.test(title))error='名称限 1–10 字，不能包含尖括号、表情或控制字符。';
  else if(!valid)error='小盲必须是 1–'+num(maxSmallBlind)+' 之间的正整数。';
  else if(!f.buyMin||!f.buyMax)error='最小和最大带入都必须填写正整数。';
  else if(f.buyMin>maxBuyIn||f.buyMax>maxBuyIn)error='每次带入不能超过 '+num(maxBuyIn)+' 筹码。';
  else if(reversed)error='最小带入不能高于最大带入。';
  else if(f.autoAway&&!validSeconds)error='每次行动限时须为 1 至 3600 之间的整数秒数。';
  else if(f.capacity<2||f.capacity>9||!Number.isInteger(f.capacity))error='最大人数必须为 2–9 人。';
  else if(r&&r.seats>f.capacity)error=`已有 ${r.seats} 人占座（含等候和保座），不能缩至 ${f.capacity} 人。`;
  else if(f.instance!==dashboard.game?.instance||f.id&&(!r||r.rev!==f.rev))error='牌桌已关闭或参数已更新，请重新打开。';
  else if(!r&&atLimit())error='已达到房间上限。';
  else if(!title&&($('#desk-name').value||r))error='房间名称不能为空。';
  $('#table-error').textContent=error;
  const unchanged=r&&!diffs(f,r.next||r,['name','sb','capacity','buyMin','buyMax','minManual','maxManual','autoAway','awaySeconds']).length;
  const save=$('#dialog [data-action="saveDesk"]');
  save.disabled=!!error||!title||!!unchanged||!!cannotManage();
  return !save.disabled;
}
function saveDesk(){
  if(!updateTableForm())return;
  const {id}=tableForm;
  if(!id)return applyDesk();
  const r=liveTable(id);
  const summary=t=>`${esc(t.name)} · ${t.capacity} 人桌 · 盲注 ${blindText(t)} · 带入 ${buyText(t)}${t.minManual||t.maxManual?'（自定义）':'（推荐）'} · ${clockText(t)}`;
  modal('确认调整房间参数',`<div class="change"><b>当前 · #${id}</b><p>${summary(r)}</p></div>
    <div class="change"><b class="blue">${r.playing?'本手结束后':'立即生效'}</b><p>${summary(tableForm)}</p></div>
    <p class="sub">${r.next?'本次修改将替换此前尚未生效的调整。':''}在桌筹码保持原值，缩桌不会强制移出玩家。</p>
    ${changesEntry(r,tableForm)&&r.queued?`<div class="note wait">变更盲注或带入范围后，${r.queued} 名尚未发牌的等候者将转为观战，需按新范围重新确认带入。</div>`:''}`,
    btn('backToForm','返回修改')+confirmButtons('applyDesk','确认调整'));
}

async function applyDesk(){
  const f=tableForm;
  await submit(f.id?'quickEdit':'quickCreate',{
    instance:f.instance,table:{code:f.id,tableName:f.name,capacity:f.capacity,smallBlind:f.sb,
      buyMin:f.buyMin,buyMax:f.buyMax,minManual:f.minManual,maxManual:f.maxManual,autoAway:f.autoAway,awaySeconds:f.awaySeconds,tableRevision:f.rev||0}
  },!f.id);
}
async function ledger(id){
  const {desk,rows,participants=[]}=await api('report?code='+encodeURIComponent(id));
  const reason=['在座','离线保座','离桌待结算','已离桌','已出局','本桌结束','弃牌退出','断线超时','关房带出','服务重启','暂离超时'];
  return {...mapDesk(desk),rows:rows.map(r=>{
    const peer=participants.find(x=>x.owner===r.owner);
    return {...r,bet:r.pending,out:r.cashOut,reason:reason[r.status]||'—',
      current:peer?(peer.spectating?'观战':!peer.connected?'离线保座':peer.waiting?'等待发牌':'在座'):null,
      start:dateTime(r.startedAt*1000),end:r.closedAt?dateTime(r.closedAt*1000):''};
  })};
}
function closeEstimate(r){
  const sum=totalRows(r.rows);
  return {count:r.seats+r.watch,refund:sum.bet,payout:sum.balance+sum.bet};
}
function closeDesk(r,changed=false){
  if(!r||cannotManage())return;
  closeProof={id:r.id,stamp:r.stamp,rev:r.rev,instance:dashboard.game?.instance};
  const estimate=closeEstimate(r);
  modal('关闭房间并清退成员？',tablePreview(r)+
    (changed?'<div class="note wait">房间成员已变化，上次确认已失效。请重新核对清退人数。</div>':'')+
    summaryBox([['在座',r.seats-r.queued-r.offline],['等候',r.queued],['离线保座',r.offline],['观战',r.watch]])+
    (estimate.payout?`<div class="close-accounting"><div class="row"><span class="sub">退回本手未结算投入</span><b>${num(estimate.refund)} 筹码</b></div>
      <div class="row"><b>本次预计带出（含退回）</b><strong>${num(estimate.payout)} 筹码</strong></div></div>`:'')+
    `<div class="note bad">将清退 <b>${estimate.count} 人</b>，立即下架并取消重连。${r.playing?'未结算手牌作废。':''}已完成的派彩保留，房间统计进入只读归档。</div>
    <div class="row"><span class="sub">其他房间不受影响</span></div>`,confirmButtons('confirmClose','关闭并清退',true));
}
// 按房间内身份汇总。昵称只用来展示；历史入座不因改名、换座、重连而拆成两名玩家。
const net=x=>x.out+x.balance+x.bet-x.amount;
function totalRows(rows){
  const result={amount:0,out:0,balance:0,bet:0};
  for(const x of rows)for(const k of Object.keys(result))result[k]+=x[k];
  return result;
}
function byOwner(r){
  const people=new Map();
  for(const x of r.rows){
    if(!people.has(x.owner))people.set(x.owner,[]);
    people.get(x.owner).push(x);
  }
  return [...people.values()].map(rows=>({...totalRows(rows),rows,last:rows.at(-1)}));
}
function report(r){
  if(!r||readonly)return;
  const people=byOwner(r),sum=totalRows(r.rows);
  const labels=['玩家','状态','次数','累计带入','累计带出','在桌余额','待结算','净盈亏'];
  const amount=n=>`<b class="${n>0?'green':n<0?'red':''}">${signed(n)}</b>`;
  const items=people.map(p=>{
    const last=p.last;
    const parts=[`<b>${esc(last.nick)}</b> #${last.owner}`,last.current||last.reason,p.rows.length,num(p.amount),num(p.out),num(p.balance),num(p.bet),amount(net(p))];
    return `<details><summary class="book-line">${parts.map((v,i)=>`<span>${i>=2?'<small>'+labels[i]+'</small>':''}${v}</span>`).join('')}${icon('down')}</summary>
      ${p.rows.map((x,i)=>`<div class="visit"><div><b>第 ${i+1} 次 · 流水 ${x.visit}</b>${esc(x.nick)} · ${x.reason}</div>
        <div><b>带入 ${num(x.amount)}</b>${x.start} 入座</div><div><b>${x.end?'带出 '+num(x.out):'余额 '+num(x.balance)}</b>${x.end?x.end+' 退出':'待结算 '+num(x.bet)}</div>
        <div><b>单次净变化</b>${amount(net(x))}</div></div>`).join('')}</details>`;
  }).join('');
  modal('房间统计 · '+esc(r.name)+' #'+r.id,
    `<div class="row"><div class="flex">${roomState(r)}<span class="sub">截至第 ${r.hand} 手</span></div><span class="sub">按本房玩家编号汇总，点击玩家查看带入明细</span></div>
    ${summaryBox([['累计玩家',people.length+' 人'],['实际入座',r.rows.length+' 次'],['累计带入',num(sum.amount)],['累计带出',num(sum.out)]])}
    ${items?`<div class="book"><div class="book-line book-head">${labels.map(x=>'<span>'+x+'</span>').join('')}</div>${items}</div>`:
      '<div class="empty">暂无筹码记录。首次发牌才记带入，等候和纯观战不计入。</div>'}
    <div class="row totals"><span class="small">净盈亏 ＝ 累计带出 ＋ 在桌余额 ＋ 待结算 − 累计带入</span><b>全房净额　${signed(net(sum))}</b></div>
    <p class="sub">本桌按玩家编号统计，同名玩家分别汇总。入座即玩盈利榜另按完整昵称累计各桌已结算净额。</p>`,
    btn('room:'+r.id,'返回详情')+(items?btn('exportDesk:'+r.id,'导出 CSV','download','primary'):''),'report');
}
function entries(){
  const rows=(page==='logs'?logs:audit).filter(e=>e.join(' ').toLowerCase().includes(search.trim().toLowerCase())&&(filter==='all'||filter===e[1]||filter===e[2]));
  return rows.map(([at,level,origin,msg])=>`<div class="log-line"><time class="mono">${at}</time>${badge(level,({信息:'info',错误:'bad',警告:'wait'})[level]||'good',false)}
    <span>${esc(origin)}</span><div class="msg">${esc(msg)}</div></div>`).join('')||'<div class="empty">没有匹配记录</div>';
}
function logView(){
  const service=page==='logs';
  return `<div class="card"><div class="row card-head room-head"><h2>${service?'服务事件':'管理操作'}</h2>
    ${filters('搜索时间、来源或内容',service?{all:'全部级别',信息:'信息',警告:'警告',错误:'错误'}:{all:'全部结果',成功:'成功',失败:'失败'})}</div>
    <div class="line" id="results">${entries()}</div><div class="actions"><span class="sub">按最新时间排序，使用浏览器本地时区。</span></div></div>`;
}
// 运行策略与启动参数分开提交。pending 仅保存相对当前运行配置有差异的键。
function field(k,hint,number=false){
  return `<label class="field">${names[k]}<input data-field="${k}" value="${esc(draft[k])}" ${number?'inputmode="numeric"':'spellcheck="false"'} autocomplete="off" ${disabled(isLocked())}>
    <span class="sub">${hint}</span><span class="field-error" id="err-${k}"></span></label>`;
}
const announcement=(text,locked=false)=>`<label class="field">公告内容<textarea data-field="message" maxlength="100" rows="2" placeholder="请输入维护提示" ${disabled(locked)}>${esc(text)}</textarea>
    <span class="sub">最多 100 字，玩家可在游戏大厅看到这条提示。</span><span id="err-message" class="field-error"></span></label>`;
function settingsView(){
  if(!draft){draft=current();draftEpoch={instance:dashboard.game?.instance,rev:config.revision,boot:dashboard.bootRevision}}
  const rules=tab==='rules';
  const form=rules?`${['create','join','quick','notice'].map(k=>setting(k)).join('')}
    ${draft.notice?announcement(draft.message,isLocked()||!running):''}
    <div class="line" style="margin:16px 0"></div>
    ${field('max',`好友房和常驻桌合计 1–128 间，不能低于已开放数量（${rooms.length}）。`,true)}`:
    `<div class="note info">保存为下次启动配置。修改监听端口前，请同步规划反向代理上游的切换。</div>
    <div class="row setting"><div><b>局域网监听</b><p class="sub">关闭时只监听 127.0.0.1，开启后监听 0.0.0.0。</p></div>${toggle('lan',draft.lan,'edit')}</div>
    <div class="form-grid">${field('port','游戏服务端口，范围 1–65535。',true)}
    <div class="field"><b>下次监听地址</b><div class="mono" style="padding-top:12px" id="listen"></div></div>
    <div class="full">${field('url','对应 --public-url。填写游戏站点根地址，不含 /admin/。留空时按访问地址生成。')}</div>
    <div class="full">${field('origin','对应 --origin，选填一个额外的 HTTP(S) 站点根地址，可带端口。')}</div></div>`;
  const side=rules?block('好友房固定规则',detailList([
    ['单桌人数','2–9 人'],['房间口令','4 位数字 · 必填'],['断线保座','30 秒'],['加入申请超时','120 秒'],['强制暂离门槛','超过 60 秒'],['WebSocket 连接上限','900']
  ]),badge('只读','',false)):block('当前运行配置',detailList([
    ['游戏监听',(config.lan?'0.0.0.0:':'127.0.0.1:')+config.port],['游戏公开地址',esc(config.url)||'随请求生成'],['后台入口',adminEntry],['额外来源',esc(config.origin)||'未配置'],['网页目录',esc(dashboard.game?.web||'—')],['数据目录',esc(dashboard.game?.data||'—')]
  ]),badge('只读','',false));
  return `<div class="grid columns" style="align-items:start"><section class="card">
    <div class="bar"><button data-action="tab:rules" aria-pressed="${rules}">房间策略</button><button data-action="tab:network" aria-pressed="${!rules}">网络与启动</button></div>
    <div class="pad"><div class="row"><h2>${rules?'房间与公告':'网络参数'}</h2>${badge(rules?'保存即生效':'重启生效',rules?'good':'wait',false)}</div>
    <div style="margin-top:12px">${rules&&!running?'<div class="note wait">请先启动房间服务，再调整运行策略。</div>':''}${form}</div></div>
    <div class="actions"><span class="sub" id="form-state"></span>${btn('undo','撤销修改')+btn('save',rules?'保存设置':'保存启动配置','','primary')}</div></section>
    <div class="grid">${side}${block('配置说明',`<div class="pad" style="padding-top:0"><p class="sub">${rules?'好友房开关只影响玩家创建和加入好友房，不影响后台建常驻桌。暂停入座即玩会拦截新观战与入座，已有牌局和重连不受影响。':'后台与游戏共用 HTTPS 域名，入口固定为 /admin/。Nginx 将后台请求转发给独立管理服务。修改游戏端口只需同步游戏上游，域名变更时需核对证书和登录来源。'}</p>
      <div style="margin-top:13px">${link('guide','查看使用说明','right')}</div></div>`)}</div></div>`;
}
function syncForm(){
  const count=diffs(current(),draft,tab==='rules'?liveKeys:bootKeys).length;
  $('#form-state').textContent=count?'已修改 '+count+' 项，尚未保存':'暂无未保存的修改';
  $('#main [data-action="save"]').disabled=!count||isLocked()||(tab==='rules'&&!running);
  $('#main [data-action="undo"]').disabled=!count;
  if($('#listen'))$('#listen').textContent=(draft.lan?'0.0.0.0:':'127.0.0.1:')+(draft.port||'—');
  if(!running&&tab==='rules')$('#main [data-field="max"]').disabled=true;
}
function validSite(raw){
  if(!raw)return true;
  if(raw.length>200||!/^https?:\/\/[^/?#@\s\\]+\/?$/i.test(raw))return false;
  try{const u=new URL(raw);return !!u.hostname&&!u.username&&!u.password&&u.pathname==='/'&&!u.search&&!u.hash}
  catch{return false}
}
function validate(){
  const errors={};
  if(tab==='rules'){
    if(!Number.isInteger(draft.max)||draft.max<Math.max(1,rooms.length)||draft.max>128)errors.max='请输入 '+Math.max(1,rooms.length)+'–128 之间的整数。';
    if(draft.notice&&!draft.message.trim())errors.message='开启公告前请填写内容。';
  }else{
    if(!Number.isInteger(draft.port)||draft.port<1||draft.port>65535)errors.port='端口必须是 1–65535 的整数。';
    if([adminPort,80,443].includes(draft.port))errors.port='此端口已由管理服务占用，请选择其他端口。';
    for(const key of ['url','origin']){
      draft[key]=draft[key].trim();
      if(!validSite(draft[key]))errors[key]='请填写不含路径、查询、账号或片段的 HTTP(S) 根地址，最长 200 字符。';
    }
  }
  for(const k in errors){
    $('#err-'+k).textContent=errors[k];$('#main [data-field="'+k+'"]').setAttribute('aria-invalid','true');
  }
  if(Object.keys(errors).length){$('#main [aria-invalid=true]').focus();return false}
  return true;
}
const valueText=v=>typeof v==='boolean'?(v?'开':'关'):v===''?'未设置':esc(v);
function changes(a,b,keys){
  return `<div class="diff">${keys.map(k=>`<div class="change"><b>${names[k]}</b>
    <p><del>${valueText(a[k])}</del> &nbsp; → &nbsp; <strong class="blue">${valueText(b[k])}</strong></p></div>`).join('')}</div>`;
}
function reviewSave(){
  if(isLocked()||!validate())return;
  const rules=tab==='rules',keys=diffs(current(),draft,rules?liveKeys:bootKeys);
  if(!keys.length){draft=null;render();return}
  const hint=rules?'确认后立即应用，现有牌局和断线重连不受影响。':'变更将暂存，现有连接不受影响。下次启动或重启后生效。';
  const warning=!rules&&draft.lan?'<div class="note wait">开启后游戏服务将监听所有 IPv4 接口，请核对主机的访问限制。</div>':'';
  modal('确认保存设置',changes(current(),draft,keys)+warning+`<p class="sub">${hint}</p>`,confirmButtons('apply','确认保存'));
}

const selectKeys=(source,keys)=>Object.fromEntries(keys.map(key=>[key,source[key]]));
function saveConfig(){
  if(!draft||!draftEpoch)return;
  if(tab==='rules')return submit('policy',{instance:draftEpoch.instance,
    policy:{...selectKeys(draft,liveKeys),revision:draftEpoch.rev}});
  return submit('boot',{instance:draftEpoch.instance,boot:selectKeys(draft,bootKeys),bootRevision:draftEpoch.boot});
}
function quickChange(k){
  if(isLocked()||!running)return;
  if(k==='notice'&&!config.notice){
    selectedOperation={instance:dashboard.game.instance,policy:{...selectKeys(config,liveKeys),revision:config.revision}};
    modal('发布维护公告',announcement(config.message),confirmButtons('publish','发布公告'));return;
  }
  return submit('policy',{policy:{...selectKeys(config,liveKeys),[k]:!config[k],revision:config.revision}});
}
function showPending(){
  modal('下次启动时生效',changes(config,bootConfig(),Object.keys(pending))+
    '<p class="sub">重启前可继续修改或撤销全部暂存参数。房间策略不受影响。</p>',
    (isLocked()||waiting?'':btn('cancelPending','撤销暂存','','red'))+btn('close','关闭')+
    (isLocked()||waiting||writeBlocked()?'':btn('op:'+(running?'restart':'start'),running?'安排重启':'启动服务','','primary')));
}
// 停服不等于关房。等候条件是好友房已结束、常驻桌无人且没有未决手牌或待写积分。
function impact(){
  return `<div class="impact"><div><strong>${friendRooms().length} / ${activeTables().length}</strong>好友房 / 常驻桌</div><div><strong>${sum('online')}</strong>在线玩家</div><div><strong>${sum('offline')}</strong>离线保座</div></div>`;
}
function serviceView(){
  const active=running&&occupied();
  const checks=[
    ['好友房',friendRooms().length+' 间'],
    ['常驻桌',running?activeTables().length+' 间 · '+activeTables().filter(r=>r.seats||r.watch||r.playing).length+' 间未空':savedTables.length+' 间待恢复'],
    ['待入账结算',fault?badge(''+(dashboard.game?.pending||0)+' 条待写入','bad'):badge('0 条','good',false)],
    ['常驻桌积分',tableFault?badge('待保存','bad'):running?badge('已保存'):'—'],
    ['入座即玩盈利榜',fault?badge('写入异常','bad'):running?badge('可写'):'—'],
    ['启动配置',Object.keys(pending).length?link('pending','查看待生效参数','right'):'没有待生效的变更']];
  const controls=waiting?
    `<div class="note wait">正在等待好友房结束和常驻桌清空，之后将${waiting==='restart'?'重启':'停服'}。未结束的牌局可继续，原玩家可重连。</div>
    ${impact()}<div class="act">${btn('cancelWait','取消计划')}</div>`:
    `<div class="note info">${running?'暂停新开房、入座和新观战，等好友房结束、常驻桌无人并完成写入。空的常驻桌不会阻止维护，重启后保留原编号、参数和积分。':'房间服务已停止。启动后恢复未关闭的常驻桌，已归档房间不会重新开放。'}</div>
    <div class="act">${running?btn('op:restart',active?'空房后重启':'重启服务','refresh','primary')+btn('op:stop',active?'空房后停服':'停止服务','power'):btn('op:start','启动服务','power','primary')}</div>`;
  return `<div class="grid columns" style="align-items:start"><div class="grid">
    ${block('维护计划',`<div class="pad grid" style="padding-top:0">${controls}</div>`)}
    ${block('操作前检查',detailList(checks))}
    ${active&&!waiting?block('强制停止',`<div class="pad" style="padding-top:0"><p class="sub">解散好友房，清除好友房积分明细。常驻桌清退成员并退回未结算投入，保留牌桌配置与统计。两种模式均释放离线保座。</p>
      <div style="margin-top:16px">${btn('op:force','强制停止服务','alert','red')}</div></div>`):''}</div>
    ${block('实例信息',detailList([['实例名称',esc(machine)],['操作系统',esc(platform)],['服务单元','holdem.service'],['版本 / 协议',esc((dashboard.game?.version||sourceVersion)+' / '+(dashboard.game?.protocol||'—'))],['后台入口',adminEntry],['游戏监听',(config.lan?'0.0.0.0:':'127.0.0.1:')+config.port],['管理服务内部监听','127.0.0.1:'+adminPort],['数据目录',esc(dashboard.game?.data||'—')],['常驻桌目录','QuickTables/'],['好友房榜单',esc(dashboard.game?.scope||'—')]]),link('guide','使用说明','right'))}</div>`;
}
const opNames={start:'启动服务',stop:'停止服务',restart:'重启服务',force:'强制停止服务'};
let proposed='';
function operation(op){
  if(isLocked()||waiting)return;
  if(running&&tableFault)return modal('暂时无法操作','<div class="note bad">常驻桌有积分未保存。请先恢复写入，再重新核对状态。</div>',confirmButtons('retry','重试写入'));
  if(running&&fault)return modal('暂时无法操作','<div class="note bad">仍有结算未写入。请先恢复盈利榜写入，再重新核对服务状态。</div>',confirmButtons('retry','重试写入'));
  proposed=op;selectedOperation={instance:dashboard.game?.instance,version:dashboard.game?.generation};
  const force=op==='force',defer=occupied()&&!force;
  const description=force?'立即通知并清退玩家，释放全部保座。好友房解散且积分明细丢失。常驻桌退回未结算投入并结清带出，保留牌桌和已有统计。':
    defer?'确认后暂停创建、加入、入座和新观战，允许重连。好友房结束、常驻桌清空并完成写入后，自动'+opNames[op]+'。可随时取消等待。':
    op==='stop'?'当前没有需要等待的牌局或待写记录。常驻桌将在下次启动时恢复。':'管理服务将'+opNames[op]+'并恢复未关闭的常驻桌，检查版本、连接和存储状态。';
  modal(opNames[op],(running?impact():'')+`<div class="note ${force?'bad':'info'}">${description}</div>`+
    (['start','restart'].includes(op)&&Object.keys(pending).length?changes(config,bootConfig(),Object.keys(pending)):'')+
    (force?'<label class="field">输入「强制停服」确认<input id="force-confirm" autocomplete="off" placeholder="强制停服"></label>':''),
    confirmButtons('execute',force?'确认强制停服':defer?'开始等待':'确认'+opNames[op],force));
  if(force)$('#dialog [data-action="execute"]').disabled=true;
}
function openMenu(type,target){
  if(menu===target){closeMenu();return}
  closeMenu();menu=target;
  target.setAttribute('aria-expanded','true');
  const item=(a,ic,t,cls='',on=false)=>`<button class="flex ${cls}" data-action="${a}">${icon(ic)}${t}${on?icon('check'):''}</button>`;
  const options={

    user:`<p class="who">${esc(currentUser)}</p><p>${readonly?'观察员 · 只读权限':'管理员 · 读写权限'}</p>`+
      (readonly?'':item('observer','eye','观察员账号'))+'<hr>'+item('logout','out','退出登录','red'),
    power:waiting?item('page:service','clock','查看维护计划')+item('cancelWait','x','取消计划'):
      item('op:restart','refresh','重启服务')+item('op:stop','power','停止服务','red')+'<hr>'+item('page:service','server','服务维护')
  };
  const pop=$('#pop'),r=target.getBoundingClientRect();
  pop.innerHTML=options[type];pop.hidden=false;
  pop.style.left=Math.max(6,Math.min(innerWidth-pop.offsetWidth-6,r.right-pop.offsetWidth))+'px';
  pop.style.top=Math.max(6,Math.min(innerHeight-pop.offsetHeight-6,r.bottom+7))+'px';
  if(target.matches(':focus-visible'))pop.querySelector('button')?.focus();
}


// The server is authoritative. Never change the displayed policy, balances
// or participants optimistically, even for a single quick switch.
async function submit(op,args={},jump=false){
  if(isLocked())throw fail('当前连接或权限不允许操作',403);
  busy=true;
  document.body.classList.add('saving');
  const button=document.activeElement;
  if(button?.tagName==='BUTTON')button.disabled=true;
  try{
    const message=await api('execute',{op,instance:dashboard.game?.instance,...args,id:actionId()});
    if(jump){page='rooms';group='quick';filter='all';search=''}
    if(['stop','restart','start','force','cancel'].includes(op))page='service';
    if(op==='policy'||op==='boot')draft=null;
    $('#dialog').close();
    busy=false;
    await refresh(true);
    toast(message.message);
  }catch(err){
    busy=false;
    if(err.status===401)return await start('会话已失效，请重新登录');
    if(err.status===409&&op==='quickClose'){
      await refresh(true);
      const t=liveTable(closeProof.id);
      if(t)return closeDesk(await ledger(t.id),true);
      $('#dialog').close();
    }
    if(err.status===409&&op==='force')$('#dialog').close();
    if(!err.status)connected=false;
    if(!$('#dialog').open)await refresh(true);
    alertError(err.message);
  }finally{busy=false;document.body.classList.remove('saving');if(button?.isConnected)button.disabled=false}
}
function guide(){
  modal('管理后台使用说明',`<div class="note info">数据每 5 秒采样。断线时保留上次画面，暂停写操作。</div>
  <section class="doc"><h3>房间与带入</h3><p>好友房只读。常驻桌可设置 2–9 人和正整数小盲。手动填写的最小或最大带入不会随盲注变化，点击「恢复推荐」可恢复两端联动。两端相等表示固定带入。</p>
  <p>本手进行中调整参数，在结算后应用。更改带入范围时，新等候玩家需要重新确认。关闭房间会退还未结算投入，统计归档。</p></section>
  <section class="doc"><h3>维护与账号</h3><p>维护期间暂停新开房、加入和入座，原玩家仍可重连。重启后保留常驻桌，好友房积分请提前导出。</p>
  <p>服务启停只控制指定的游戏服务。修改端口前请安排同步更新反向代理。忘记密码需发布更高版本并在发布时明确要求重置，普通升级不会改变账号。</p></section>`,btn('close','关闭'));
}
function observerPanel(){
  if(auth.observer)return modal('观察员账号',detailList([['用户名',esc(auth.observer)],['权限','仅运行概览和房间摘要']]),btn('close','关闭'));
  modal('添加观察员',`<div class="note info">独立账号，仅可查看概览和房间摘要。无法修改设置、打开玩家流水或导出。请妥善保管密码。</div>
  <div class="login-fields"><label class="field">用户名<input id="viewer-name" autocomplete="off"></label>
  <label class="field">密码<input id="viewer-password" type="password" autocomplete="new-password"></label>
  <label class="field">确认密码<input id="viewer-confirm" type="password" autocomplete="new-password"></label></div>`,confirmButtons('addObserver','确认添加'));
}
async function act(action,arg,target){
  if(busy)return;
  if(action==='close'){$('#dialog').close();return}
  if(action==='logout'){
    if(changed())discard(()=>logout());else await logout();return;
  }
  if(action==='retryLogin'){await start();return}
  if(!currentUser)return;
  if(action==='menu'){openMenu(arg,target);return}
  closeMenu();
  if(action==='nav'){document.body.classList.toggle(innerWidth<=980?'show-nav':'mini');return}
  if(action==='guide'){guide();return}
  if(action==='page'){go(arg);return}
  if(action==='room'){roomDetails(arg);return}
  if(action==='meter'){meterDetails(arg);return}
  if(action==='group'){group=arg;search='';filter='all';render();return}
  if(action==='range'){range=arg;await refresh(true);return}
  if(action==='refresh'||action==='reconnect'){await refresh(true);if(connected)toast('已刷新');return}
  if(action==='discard'){$('#dialog').close();draft=null;approved();return}
  if(action==='pending'){if(changed())discard(()=>{render();showPending()});else showPending();return}
  if(action==='tab'){
    if(arg===tab)return;
    const next=()=>{tab=arg;draft=null;render()};
    if(changed())discard(next);else next();return;
  }
  if(isLocked())throw fail('当前连接或账号仅可查看',403);
  switch(action){
    case 'observer':observerPanel();break;
    case 'addObserver':
      auth=await api('observer',{name:$('#viewer-name').value,password:$('#viewer-password').value,confirm:$('#viewer-confirm').value});
      finish('已创建只读观察员');break;
    case 'report':report(await ledger(arg));break;
    case 'exportDesk':{
      const blob=await api('export?code='+encodeURIComponent(arg));
      const a=document.createElement('a');
      a.href=URL.createObjectURL(blob);a.download='Holdem-'+arg+'.csv';a.click();
      setTimeout(()=>URL.revokeObjectURL(a.href),5000);break;
    }
    case 'newDesk':openTableForm();break;
    case 'editDesk':openTableForm(liveTable(arg));break;
    case 'deskTimer':{
      tableForm.autoAway=!tableForm.autoAway;
      const button=$('.away-form [role="switch"]');
      button.setAttribute('aria-checked',String(tableForm.autoAway));
      button.querySelector('span').textContent=tableForm.autoAway?'开':'关';
      $('#desk-time-field').hidden=!tableForm.autoAway;
      $('#desk-seconds').value=tableForm.awaySeconds;
      updateTableForm();break;
    }
    case 'resetBuy':tableForm.minManual=tableForm.maxManual=false;updateTableForm();break;
    case 'capacity':
      tableForm.capacity=Number(arg);
      document.querySelectorAll('.cap-group button').forEach(b=>b.setAttribute('aria-pressed',String(b===target)));
      updateTableForm();break;
    case 'saveDesk':return saveDesk();
    case 'backToForm':drawTableForm();break;
    case 'applyDesk':return applyDesk();
    case 'closeDesk':closeDesk(await ledger(arg));break;
    case 'confirmClose':return submit('quickClose',{instance:closeProof.instance,table:{code:closeProof.id,
      tableStamp:closeProof.stamp,tableRevision:closeProof.rev,confirmation:'关闭并清退'}});
    case 'quick':return quickChange(arg);
    case 'publish':{
      const value=$('#dialog textarea').value.trim();
      if(!value){$('#dialog .field-error').textContent='公告内容不能为空。';return}
      return submit('policy',{instance:selectedOperation.instance,policy:{...selectedOperation.policy,notice:true,message:value}});
    }
    case 'edit':
      draft[arg]=!draft[arg];render();$('#main [data-action="edit:'+arg+'"]').focus({preventScroll:true});break;
    case 'undo':draft=null;render();break;
    case 'save':reviewSave();break;
    case 'apply':return saveConfig();
    case 'cancelPending':selectedOperation={bootRevision:dashboard.bootRevision,instance:dashboard.game?.instance,boot:selectKeys(config,bootKeys)};
      modal('撤销暂存参数？','<p>下次启动将继续使用当前运行配置。</p>',confirmButtons('revert','确认撤销'));break;
    case 'revert':return submit('boot',selectedOperation);
    case 'retry':return submit('retry');
    case 'op':operation(arg);break;
    case 'execute':return submit(proposed,{...selectedOperation,confirmation:$('#force-confirm')?.value});
    case 'cancelWait':return submit('cancel');
  }
}
document.addEventListener('click',e=>{
 const target=e.target.closest('[data-action]');
 if(!target){if(!e.target.closest('#pop'))closeMenu();return}
 e.preventDefault();
 const [a,v]=target.dataset.action.split(':');
 act(a,v,target).catch(error=>{if(error.status===401)start('登录已过期');else alertError(error.message)});
});
document.addEventListener('input',e=>{
  const t=e.target,k=t.dataset.field;
  if(['desk-name','desk-sb','desk-min','desk-max','desk-seconds'].includes(t.id)){updateTableForm(t.id);return}
  if(t.id==='search'||t.id==='filter'){
    search=$('#search').value;filter=$('#filter')?.value||'all';
    if(page==='rooms'){
      const list=filteredRooms();$('#results').innerHTML=roomResults(list);$('#count').textContent=list.length;
    }else $('#results').innerHTML=entries();
  }
  if(t.id==='force-confirm')$('#dialog [data-action="execute"]').disabled=t.value!=='强制停服';
  if(k&&t.closest('main')){
    draft[k]=['max','port'].includes(k)&&/^\d+$/.test(t.value)?Number(t.value):t.value;
    t.removeAttribute('aria-invalid');$('#err-'+k).textContent='';syncForm();
  }
});
document.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&!$('#dialog').open){menu?.focus();closeMenu();document.body.classList.remove('show-nav')}
});
$('#dialog').addEventListener('click',e=>{
  if(e.target!==$('#dialog'))return;
  const r=e.target.getBoundingClientRect();
  if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)$('#dialog').close();
});
window.addEventListener('resize',()=>{closeMenu();if(innerWidth>980)document.body.classList.remove('show-nav')});

document.addEventListener('visibilitychange',()=>{if(!document.hidden&&currentUser)refresh()});
setInterval(()=>{if(currentUser&&!document.hidden)refresh()},5000);
start();
