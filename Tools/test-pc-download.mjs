// Exercise the production WebGL bridge with a deterministic DOM and clock.
// These checks never contact a download server or write to a browser profile.
import assert from "node:assert/strict";
import vm from "node:vm";
import {readFileSync} from "node:fs";

const library = {};
let time = 0, clicks = [], anchors = 0, fail = false;
const context = {
  LibraryManager: {library}, mergeInto: Object.assign, Module: {}, URL,
  UTF8ToString: value => value, navigator: {}, performance: {now: () => time},
  document: {
    body: {appendChild(a){ anchors++; a.parentNode=this; }, removeChild(a){ anchors--; a.parentNode=null; }},
    createElement(tag) {
      assert.equal(tag,"a");
      return {style:{}, click(){
        if (fail) throw new Error("test failure");
        assert.equal(this.referrerPolicy,"no-referrer");
        clicks.push([this.download,this.href]);
      }};
    }
  }
};
vm.runInNewContext(readFileSync(new URL("../Assets/Holdem/Plugins/WebGL/Practice.jslib",import.meta.url),"utf8"),context);
for(const [platform,agent,touch,expected,mobile=false] of [
  ["Win32","Windows",10,1],["MacIntel","Macintosh",0,1],["Linux x86_64","X11",0,1],
  ["MacIntel","Macintosh",5,0],["Linux armv8l","Android",10,0],
  ["iPhone","iOS",5,0],["iPad","iOS",5,0],["Linux","X11",1,0,true]
]) {
  context.navigator={platform,userAgent:agent,maxTouchPoints:touch,userAgentData:{mobile}};
  assert.equal(library.HoldemCanDownloadPC(),expected,platform+" "+agent);
}
for(const pathname of ["/", "/Holdem/", "/games/holdem/index.html"]) {
  context.location=new URL("https://example.test"+pathname+"?source=ignored#/room/123456/demo");
  const first=clicks.length, name="HoldemPractice-0.9.14-Windows-x64.zip";
  assert.equal(library.HoldemDownloadPC("0.9.14"),1);
  assert.equal(library.HoldemDownloadPC("0.9.14"),-1);
  time+=1999;
  assert.equal(library.HoldemDownloadPC("0.9.14"),-1);
  assert.equal(clicks.length,first+1);
  assert.deepEqual(clicks.at(-1),[name,"https://example.test"+pathname.replace("index.html","")+"downloads/"+name]);
  time++;
  assert.equal(library.HoldemDownloadPC(""),0);
  assert.equal(library.HoldemDownloadPC("../wrong"),0);
  fail=true;
  assert.equal(library.HoldemDownloadPC("0.9.14"),0);
  fail=false;
  assert.equal(anchors,0);
  assert.equal(library.HoldemDownloadPC("0.9.14"),1);
  time+=2000;
}
context.location=new URL("file:///tmp/index.html");
assert.equal(library.HoldemDownloadPC("0.9.14"),0);
assert.equal(anchors,0);
console.log("PASS desktop/mobile visibility, root/subfolder, version, invite stripping, double click, cleanup and retry");

// Exercise the exact device classifier imported by the WebGL player. A narrow
// desktop and an iPad in desktop mode both retain covered cards by default.
for (const [agent,platform,mobile,touches,phone] of [
  ["Mozilla iPhone Mobile Safari","iPhone",false,5,1],
  ["Linux Android 15 Mobile","Linux armv8l",true,5,1],
  ["Linux Android 14","Linux armv8l",false,5,0],
  ["iPad Mobile","iPad",false,5,0],
  ["Macintosh Safari","MacIntel",false,5,0],
  ["Windows NT 10","Win32",false,10,0]
]) {
  context.navigator={userAgent:agent,platform,userAgentData:{mobile},maxTouchPoints:touches};
  for(const width of [320,844,1920]){
    context.innerWidth=width;
    assert.equal(library.HoldemPhone(),phone,agent+" width "+width);
  }
}
console.log("PASS phone-only defaults, iOS, Android, tablets, touch desktops and rotation");
