// Run only against an empty disposable --embedded server with a bundled WebGL client.
// Example: node Tools/test-web-share.mjs 18796 0.9.13
import assert from "node:assert/strict";
import { once } from "node:events";
import { setTimeout as delay } from "node:timers/promises";

const port=Number(process.argv[2]||18796);
const base="http://127.0.0.1:"+port+"/";
const addresses=new Set();

async function open(operation) {
  const conn=new WebSocket(base.replace("http:","ws:")+"ws");
  addresses.add(conn);
  await once(conn,"open");
  const ready=once(conn,"message",{signal:AbortSignal.timeout(5000)});
  conn.send(JSON.stringify({Protocol:6,Op:operation}));
  const packet=JSON.parse((await ready)[0].data);
  assert.equal(packet.Protocol,6);
  return [conn,packet];
}
async function link() {
  const [socket,data]=await open("web");
  assert.equal(data.Type,"web");
  assert.equal(data.WebVersion,process.argv[3]||(await (await fetch(base+"health")).json()).version);
  const url=new URL(data.Invite);
  assert.equal(url.href,url.origin+"/");
  assert.equal(url.port,String(port));
  for(const field of ["Pin","Token","Code","Members","HandKey","Frame","RequestId"])
    assert.ok(!(field in data),"unexpected private data "+field);
  assert.ok(Number.isInteger(Math.sqrt(data.Qr.length)) && /^[01]+$/.test(data.Qr));
  const response=await fetch(url);
  assert.equal(response.status,200);
  assert.ok((await response.text()).includes('productVersion: "'+data.WebVersion+'"'));
  return [socket,data.Invite];
}
try {
  const [first,home]=await link();
  const [second,again]=await link();
  assert.equal(again,home);
  first.close();
  await delay(17500);
  const [directory,rooms]=await open("list");
  assert.equal(rooms.Type,"rooms");
  assert.deepEqual(rooms.Rooms,[]);
  assert.equal(second.readyState,WebSocket.OPEN);
  directory.close();
  console.log("PASS independent PC links share one service, homepage works, no room, no PIN, no idle shutdown");
  second.close();
  await delay(18500);
  await assert.rejects(fetch(base+"health"),e=>e.cause?.code==="ECONNREFUSED");
  console.log("PASS last desktop released, empty embedded server shut down");
} finally {
  for(const socket of addresses)socket.close();
}
