// Exercise the real boot-page profile store without a network, a browser profile or a real Windows user.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { setImmediate as nextTick } from "node:timers/promises";
import { runInNewContext } from "node:vm";

const html=readFileSync(new URL("../Assets/WebGLTemplates/Practice/index.html",import.meta.url),"utf8");
const body=html.match(/function playerNameStore\(\)\s*\{[\s\S]+?return state;\s*\}/)?.[0];
assert.ok(body,"missing WebGL nickname bootstrap");
const primary="http://127.0.0.1:18788", secondary="http://127.0.0.1:18763";
const first="http://localhost:19710", second="http://127.0.0.1:19711";
const allowed=new Set([first,second,secondary]);
let nickname="",defer;

// Each caller gets its own JS realm, like independent Chrome and Edge windows.
async function client(href,platform="Win32"){
  const events={},requests=[];
  const listen=(name,handler)=>{events[name]=handler};
  const document={hidden:false,addEventListener:listen};
  const fetch=async (url,options)=>{
    const {origin,pathname,search,hash}=new URL(url);
    const op=options.headers["X-Holdem-Profile"];
    assert.equal(pathname,"/_holdem/nickname");
    assert.equal(search+hash,"","do not relay invitation information");
    assert.equal(options.method,"POST");
    assert.equal(options.credentials,"omit");
    assert.equal(options.cache,"no-store");
    assert.equal(options.redirect,"error");
    assert.equal(options.referrerPolicy,"no-referrer");
    requests.push({origin,op,body:options.body});
    if(!allowed.has(origin))return {ok:false};
    if(op==="read"){
      assert.equal(options.body,"");
      if(defer)return defer();
    }else{
      assert.ok(op==="save"||op==="seed");
      if(op==="save"||!nickname)nickname=options.body;
    }
    const snapshot=nickname;
    return {ok:true,json:async()=>({nickname:snapshot})};
  };
  const store=runInNewContext("("+body+")()",{
    location:{href},navigator:{platform},window:{addEventListener:listen},document,
    // The timer callback intentionally dispatches the read without awaiting it.
    URL,AbortController,fetch,setTimeout,clearTimeout,setInterval:fn=>{events.poll=()=>{fn();return nextTick()}}
  });
  await store.ready;
  return {store,events,document,requests};
}

const a=await client(first+"/?value=private#/room/123456/key");
assert.ok(a.store.active && !a.store.name);
await a.store.write("云A",false);
const b=await client(second+"/");
assert.equal(b.store.name,"云A");
await b.store.write("过期",true);
assert.equal(nickname,"云A","migration cannot replace an already confirmed name");
await b.store.write("新昵称",false);
a.document.hidden=true;
await a.events.poll();
assert.equal(a.store.name,"云A");
a.document.hidden=false;
await a.events.poll();
assert.equal(a.store.name,"新昵称");

// A read started before confirmation may finish after a successful save.
let release;
defer=()=>new Promise(resolve=>{release=()=>resolve({ok:true,json:async()=>({nickname:"过期"})})});
const stale=a.events.poll();
defer=null;
await a.store.write("Ace",false);
release();
await stale;
assert.equal(a.store.name,"Ace");
assert.equal(nickname,"Ace");

// Static IIS pages use the other local listener while the primary is offline.
const iis=await client("http://127.0.0.1/Holdem/index.html");
assert.deepEqual(iis.requests.map(r=>r.origin),[primary,secondary]);
assert.equal(iis.store.name,"Ace");
allowed.delete(secondary);
allowed.add(primary);
await iis.events.poll();
assert.equal(iis.requests.at(-1).origin,primary);
await iis.store.write("五月",false);
assert.equal(nickname,"五月");

// Unavailable local integration must never post an edited name to another origin.
allowed.clear();
const remote=await client("https://game.example.invalid/");
assert.ok(!remote.store.active&&!remote.store.name);
const reads=remote.requests.length;
await remote.store.write("Remote",false);
assert.equal(reads,remote.requests.length);
assert.ok(remote.requests.every(r=>r.op==="read"));
assert.equal(nickname,"五月");
const mobile=await client("https://game.example.invalid/","iPhone");
assert.equal(mobile.requests.length,1);
assert.equal(mobile.requests[0].origin,"https://game.example.invalid");
console.log("PASS nickname boot, cross-window refresh, stale read, migration, IIS failover and unavailable bridge fallback");
