// Exercise the real WebGL template with a monotonic clock and the loader's
// cumulative counters. No server, duplicate transfer, or browser profile involved.
import assert from 'node:assert/strict';
import { readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { runInNewContext } from 'node:vm';

const source = readFileSync(new URL('../Assets/WebGLTemplates/Practice/index.html', import.meta.url), 'utf8');
const factory = source.slice(source.indexOf('function downloadMeter('), source.indexOf('function failed('));
const paths = { dataUrl:'Build/data', frameworkUrl:'Build/framework', codeUrl:'Build/wasm' };
function fixture(serviceWorker=false) {
  let now=100, callback, current='—', samples=0;
  const entries = new Map();
  const window = new EventTarget(), document = new EventTarget();
  document.baseURI='http://test.invalid/Holdem/';
  const environment={ document, window, URL, navigator:{ serviceWorker:{controller:serviceWorker} },
    performance:{ now:()=>now, getEntriesByName:name=>entries.get(name)||[] },
    setInterval(fn,period){assert.equal(period,500);callback=fn;return 71},
    clearInterval(id){assert.equal(id,71);callback=null}
  };
  const begin=runInNewContext(factory+'\ndownloadMeter',environment);
  const meter=begin(paths,value=>{current=value;samples++});
  return {
    set(name,loaded,finished=false){
      meter.progress[name]={started:true,loaded,finished,lengthComputable:false};
      meter.observe();
    },
    timing(name,values){
      entries.set(new URL(paths[name],document.baseURI).href,[{startTime:100,encodedBodySize:50000,...values}]);
    },
    tick(ms,expected){ now+=ms;callback?.();assert.equal(current,expected,'time '+now) },
    hide(hidden){document.hidden=hidden;document.dispatchEvent(new Event('visibilitychange'))},
    stop:meter.stop,exit(){window.dispatchEvent(new Event('pagehide'))},
    get done(){return !callback},get samples(){return samples},get value(){return current},
    performance:environment.performance
  };
}

// A loaded value repeated by another file's callback must not count twice.
const live=fixture();
live.tick(100,'—');
live.set('dataUrl',40000);live.set('codeUrl',13500);live.set('codeUrl',13500);
live.tick(399,'—');live.tick(1,'856');
live.set('dataUrl',80000);live.set('codeUrl',27000);live.tick(500,'856');
live.tick(350,'856');live.tick(150,'856');live.tick(999,'856');live.tick(1,'0');
live.set('dataUrl',81000);live.tick(500,'8');
live.hide(true);live.set('dataUrl',7000000);live.tick(20000,'—');
live.hide(false);live.tick(200,'—');live.set('dataUrl',7001000);live.tick(300,'16');
live.set('frameworkUrl',30000,true);live.set('codeUrl',4500000,true);live.set('dataUrl',7550000,true);
assert.ok(live.done);assert.equal(live.value,null);
const count=live.samples;live.hide(true);live.stop();live.exit();assert.equal(live.samples,count);
console.log('PASS 107,000 B/s = 856 kb/s, first half-second, overlapping files, stall, wake, completion and cleanup');

for (const hit of [{transferSize:0},{transferSize:300},{transferSize:400,responseStatus:304},{transferSize:500,deliveryType:'cache'}]) {
  const mixed=fixture();
  mixed.timing('dataUrl',hit);mixed.set('dataUrl',3400000);mixed.set('dataUrl',7400000,true);
  mixed.set('codeUrl',53500);mixed.tick(500,'856');
  mixed.timing('codeUrl',{transferSize:80000});mixed.set('codeUrl',80000,true);
  mixed.timing('frameworkUrl',{transferSize:300});mixed.set('frameworkUrl',60000,true);
  assert.ok(mixed.done);assert.equal(mixed.value,null);
}
const unmeasurable=fixture();
unmeasurable.set('dataUrl',0);unmeasurable.set('dataUrl',5099987,true);unmeasurable.tick(500,'—');
unmeasurable.exit();assert(unmeasurable.done);
const unavailable=fixture();
unavailable.performance.getEntriesByName=undefined;
unavailable.set('dataUrl',2000000);unavailable.tick(1000,'—');unavailable.stop();
const buffered=fixture(true);buffered.set('dataUrl',12000);buffered.tick(700,'—');buffered.stop();
const cached=fixture();for(const name in paths){cached.timing(name,{transferSize:0});cached.set(name,40000,true)}
assert(cached.done);assert.equal(cached.value,null);
const fast=fixture();fast.set('dataUrl',5350000);fast.tick(500,'85,600');fast.stop();
const slow=fixture();slow.set('codeUrl',9);slow.tick(500,'<1');slow.stop();
console.log('PASS cold and mixed cache, 304, missing timing or stream, sub-kilobit and long values');

// Optionally check the shipped HTML, including builds served from a subfolder.
// Only count the three payloads loaded during progress, never the boot script or icon.
const root = process.argv[2];
if (root) {
  const html = readFileSync(join(root, 'index.html'), 'utf8');
  const files = [...html.matchAll(/['"](Build\/[^'"]+\.unityweb)['"]/g)].map(match => match[1]);
  assert.equal(files.length, 3);
  const bytes = files.reduce((sum, file) => sum + statSync(join(root, file)).size, 0);
  const label = html.match(/id="download-size">([\d.]+)<\/span> MB/);
  assert.equal(label?.[1], (bytes / 1e6).toFixed(2), 'total size of the built WebGL resources');
  const speed = html.indexOf('id="transfer-rate"');
  assert(speed >= 0 && speed < label.index);
  console.log('PASS', bytes, 'bytes shown as', label[1], 'MB after the rate');
}
