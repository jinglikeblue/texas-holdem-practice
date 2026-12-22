// Package the supplied design document's PNG and vector symbols without
// depending on the Unity website. Run with Node and sharp when the art changes.
const fs = require("node:fs");
const path = require("node:path");
const sharp = require("sharp");
const root = path.resolve(__dirname, "..");
const doc = fs.readFileSync(path.join(root, "Documents/RoomServer 托盘启动与图标设计方案.html"), "utf8");
const app = Buffer.from(doc.match(/<img src="data:image\/png;base64,([^"]+)"/)[1], "base64");
const definitions = doc.slice(doc.indexOf('<linearGradient id="enamel"'), doc.indexOf('<!-- 文档中的线性符号'));

function icon(images) {
  const header = Buffer.alloc(6 + images.length * 16);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(images.length, 4);
  let offset = header.length;
  images.forEach(({size, data}, i) => {
    const index = 6 + i * 16;
    header[index] = header[index + 1] = size % 256;
    header.writeUInt16LE(1, index + 4);
    header.writeUInt16LE(32, index + 6);
    header.writeUInt32LE(data.length, index + 8);
    header.writeUInt32LE(offset, index + 12);
    offset += data.length;
  });
  return Buffer.concat([header, ...images.map(i => i.data)]);
}

async function pack(name, state) {
  const sizes = state === "app" ? [16, 20, 24, 32, 40, 48, 64, 128, 256] : [16, 20, 24, 28, 32, 40, 48, 64];
  const defs = definitions.replace(/display:var\(--(live|off|warn),\w+\)/g,
    (_, mode) => mode === state ? "display:inline" : "display:none");
  const images = [];
  for (const size of sizes) {
    const tiny = size < 24;
    const symbol = state === "neutral" ? (tiny ? "micro" : "server") : tiny ? "tiny" : "current";
    const side = tiny ? 16 : 32;
    const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="'+size+'" height="'+size+'" viewBox="0 0 '+side+" "+side+'">'+
      '<defs>'+defs+'</defs><use href="#'+symbol+'" width="'+side+'" height="'+side+'"/></svg>';
    const data = state === "app" ? await sharp(app).resize(size, size).png().toBuffer() : await sharp(Buffer.from(svg)).png().toBuffer();
    const {channels} = await sharp(data).stats();
    if (channels.length !== 4 || channels[3].max < 250 || channels[3].min > 0) throw Error("Unexpected alpha in "+name);
    images.push({size,data});
  }
  fs.writeFileSync(path.join(root, "Server", name + ".ico"), icon(images));
}

(async () => {
  for (const [name,state] of Object.entries({RoomServer:"app", TrayNeutral:"neutral", TrayRunning:"live", TrayStopped:"off", TrayError:"warn"}))
    await pack(name, state);
})().catch(e => {console.error(e);process.exitCode=1});
