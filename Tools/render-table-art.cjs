// Offline UI asset build. Run with Node + sharp. The exported PNGs ship with
// Unity, so neither WebGL nor desktop depends on installed emoji fonts.
// The first three portraits use the vector designs supplied in the review page.
const fs = require('node:fs')
const path = require('node:path')
const sharp = require('sharp')
const target = path.resolve(__dirname, '../Assets/Holdem/Resources/TableArt')
const faces = [
  `<rect width="96" height="96" fill="#f6c768"/><circle cx="18" cy="21" r="41" fill="#ffe09b"/>
    <path d="M11 98Q17 72 48 72T85 98" fill="#1f475c"/><path d="M37 75L48 96 59 75" fill="#f9f2da"/>
    <rect x="39" y="61" width="18" height="20" rx="8" fill="#d98b57"/>
    <path d="M22 47Q10 22 32 17Q43 4 66 12L63 16Q84 19 72 48" fill="#412d2b"/>
    <g fill="#edab74"><circle cx="23" cy="49" r="7"/><circle cx="73" cy="49" r="7"/></g>
    <path d="M24 40Q26 22 46 22T72 39L69 58Q65 73 48 74Q31 73 27 58Z" fill="#ffc48a"/>
    <path d="M20 42Q13 20 34 16Q51 6 71 14L64 19Q79 20 72 43L63 28Q47 37 31 33L24 46Z" fill="#412d2b"/>
    <path d="M28 26Q39 16 56 17" fill="none" stroke="#7e4c34" stroke-width="4" stroke-linecap="round"/>
    <path d="M20 40H76V44L72 45Q71 57 60 56Q50 56 50 46H46Q46 56 36 56Q25 56 24 45L20 44Z" fill="#132c37"/>
    <path d="M30 48L34 44H41L33 52M55 48L59 44H66L58 52" fill="#608894"/>
    <path d="M41 61Q48 67 56 60" fill="none" stroke="#924831" stroke-width="2.8" stroke-linecap="round"/>`,
  `<rect width="96" height="96" fill="#c4abe9"/><circle cx="18" cy="18" r="46" fill="#e4cdf7"/>
    <path d="M14 71Q20 60 18 39C17 9 44 6 54 13C69 8 82 28 78 47Q75 61 83 71Q50 83 14 71" fill="#38253b"/>
    <path d="M10 99Q17 73 48 73T86 99" fill="#c74b65"/><path d="M32 76Q48 95 64 76" fill="#fff0df"/>
    <rect x="39" y="60" width="18" height="22" rx="8" fill="#e99c75"/>
    <circle cx="24" cy="50" r="7" fill="#ffc49e"/><circle cx="72" cy="50" r="7" fill="#ffc49e"/>
    <path d="M24 37Q32 20 50 23Q70 23 72 39L69 56Q64 72 48 73Q32 72 27 56Z" fill="#ffcfaa"/>
    <path d="M21 48Q12 17 50 14Q81 12 74 52Q65 48 59 28Q47 43 23 45Z" fill="#38253b"/>
    <path d="M27 33Q33 20 47 20" stroke="#694161" stroke-width="4" stroke-linecap="round" fill="none"/>
    <g fill="#352535"><ellipse cx="37" cy="49" rx="2.5" ry="3.3"/><ellipse cx="59" cy="49" rx="2.5" ry="3.3"/></g>
    <g fill="#ee9b86"><ellipse cx="34" cy="55" rx="5" ry="2.3"/><ellipse cx="62" cy="55" rx="5" ry="2.3"/></g>
    <path d="M41 59Q48 62 55 59Q48 71 41 59" fill="#bb3b58"/><g fill="#ffe693"><circle cx="22" cy="57" r="3.5"/><circle cx="74" cy="57" r="3.5"/></g>`,
  `<rect width="96" height="96" fill="#75cbbb"/><circle cx="20" cy="15" r="49" fill="#b2ead1"/>
    <path d="M8 98Q16 72 48 73T88 98" fill="#21495e"/><path d="M29 76Q48 98 67 76L61 73H35Z" fill="#e6ae4e"/>
    <rect x="38" y="61" width="20" height="21" rx="9" fill="#965437"/>
    <g fill="#b66a43"><circle cx="23" cy="48" r="7"/><circle cx="73" cy="48" r="7"/></g>
    <path d="M23 37Q23 18 47 18T73 37L69 59Q63 73 48 73Q33 73 27 59Z" fill="#c58053"/>
    <path d="M22 44Q13 36 20 29Q16 16 29 16Q31 6 43 10Q50 2 58 10Q70 7 72 18Q82 19 77 31Q80 37 72 45L68 30Q48 35 28 30L25 45Z" fill="#25242c"/>
    <path d="M26 53Q35 64 48 57Q62 64 70 53Q68 75 48 75T26 53" fill="#382a2b"/>
    <path d="M40 61H56Q49 70 40 61" fill="#fff7db"/>
    <g fill="none" stroke="#21303a" stroke-width="2.6"><circle cx="36" cy="47" r="9"/><circle cx="60" cy="47" r="9"/><path d="M45 46H51M27 45L21 43M69 45L75 43"/></g>
    <path d="M33 48Q36 44 39 48M57 48Q60 44 63 48" fill="none" stroke="#2e2424" stroke-width="2.5" stroke-linecap="round"/>`
]

// Make the nine physical seats visually distinct, including when two people
// share a name. Variants change hair, eyewear and clothing, not just the tint.
function colors(base, palette) {
  return faces[base].replace(/#[a-fA-F0-9]{6}/g, value => palette[value] || value)
}
faces.push(
  colors(1,{'#c4abe9':'#84bfe1','#e4cdf7':'#b6e4fd','#38253b':'#953d24','#694161':'#ed8a4f','#c74b65':'#214f82'})
    + '<path d="M20 28Q49 1 74 29" fill="none" stroke="#ffdd86" stroke-width="4"/><circle cx="68" cy="22" r="6" fill="#fff5d3"/>',
  colors(0,{'#f6c768':'#e39273','#ffe09b':'#ffbea4','#412d2b':'#322830','#1f475c':'#286745'})
    .replace(/<path d="M20 40H76[\s\S]*?(?=<path d="M41 61)/,'<g fill="#342b2b"><circle cx="37" cy="47" r="3.5"/><circle cx="59" cy="47" r="3.5"/></g>')
    + '<path d="M18 34Q17 7 47 6Q74 6 78 32Q47 22 18 34" fill="#186b61"/><path d="M17 33Q38 25 79 29L89 37Q54 34 17 39Z" fill="#24877d"/>',
  colors(2,{'#75cbbb':'#8d91df','#b2ead1':'#dad7ff','#c58053':'#eca475','#b66a43':'#e7946d','#382a2b':'#884a32','#25242c':'#99503c','#21495e':'#502f51'})
    + '<path d="M19 29Q18 8 45 7Q75 4 78 28Q42 17 19 29" fill="#784570"/><path d="M18 29Q48 20 78 28" stroke="#ffc575" stroke-width="6" fill="none" stroke-linecap="round"/>',
  colors(1,{'#c4abe9':'#78c0a0','#e4cdf7':'#c9ecd6','#38253b':'#1c3546','#694161':'#3a7181','#c74b65':'#4b3566','#ffcfaa':'#ca805d','#ffc49e':'#b56747','#ee9b86':'#a14f41'})
    + '<g fill="none" stroke="#fff0c2" stroke-width="2.7"><circle cx="36" cy="48" r="9.5"/><circle cx="60" cy="48" r="9.5"/><path d="M46 47H50M26 47L21 44M70 47L75 44"/></g>',
  colors(0,{'#f6c768':'#7badcf','#ffe09b':'#a8e1da','#412d2b':'#ddd2bb','#7e4c34':'#fffbe3','#1f475c':'#8a463b','#132c37':'#523641','#608894':'#b06979'})
    + '<path d="M23 44Q13 38 21 29M72 28Q85 40 74 47" fill="none" stroke="#206779" stroke-width="7"/><rect x="14" y="40" width="10" height="19" rx="5" fill="#164c57"/><rect x="72" y="40" width="10" height="19" rx="5" fill="#164c57"/>',
  colors(2,{'#75cbbb':'#edb86c','#b2ead1':'#ffeab0','#25242c':'#49302d','#21495e':'#18665b'})
    .replace(/<path d="M26 53Q[\s\S]*?(?=<g fill="none" stroke="#21303a")/,'<path d="M39 61Q49 70 58 60" stroke="#61312c" stroke-width="3" fill="none" stroke-linecap="round"/>')
    + '<path d="M15 43Q13 14 36 11Q47 6 67 13Q81 21 80 43" stroke="#166050" stroke-width="5" fill="none"/><g fill="#169883" stroke="#105846" stroke-width="2"><rect x="12" y="38" width="13" height="20" rx="6"/><rect x="72" y="38" width="13" height="20" rx="6"/></g>'
)
const effects = [
  // Sand timer, with a glass neck and two distinctly coloured reservoirs.
  `<g stroke="#382929" stroke-linecap="round" stroke-linejoin="round">
    <path d="M22 13H74V24Q72 36 54 48Q72 60 74 73V83H22V73Q22 60 42 48Q23 36 22 24Z" fill="#c7edf1" stroke-width="5"/>
    <path d="M29 26H67Q65 34 48 44Q31 34 29 26M28 76Q48 50 68 76" fill="url(#honey)" stroke="none"/>
    <path d="M30 18Q29 30 37 34" stroke="white" stroke-width="4" fill="none"/>
    <path d="M48 43V62" stroke="#ed9322" stroke-width="3" stroke-dasharray="3 5"/>
    <g fill="#d67521" stroke-width="4"><rect x="13" y="5" width="70" height="12" rx="6"/><rect x="13" y="79" width="70" height="12" rx="6"/></g>
    <path d="M20 9H75M20 83H75" stroke="#ffde71" stroke-width="3"/></g>`,
  // Two overlapping open hands and three short clap marks.
  `<g stroke-linecap="round" stroke-linejoin="round">
    <path d="M24 22L14 14M35 15L32 5M48 14L53 6" stroke="#e28924" stroke-width="5"/>
    <g stroke="#a55319" stroke-width="3.2">
     <path d="M21 74Q12 69 12 58L13 41Q14 34 19 37L21 45L36 24Q41 19 44 25L50 20Q57 16 58 23L65 22Q71 22 70 29L59 49L47 73L32 83Z" fill="#ee9827"/>
     <path d="M33 79Q23 73 23 62L24 42Q25 36 30 37Q35 38 34 46L35 51L56 26Q60 20 65 24Q68 27 65 31L53 46L71 26Q77 20 81 25Q84 29 80 34L64 53L80 36Q85 32 89 37Q91 41 87 45L70 64L82 54Q87 51 90 56Q92 59 88 64L67 83Q61 88 51 88L43 92Z" fill="url(#honey)"/>
    </g>
    <path d="M53 46L47 53M64 53L56 61M70 64L64 69M35 51Q45 57 40 68" stroke="#df8317" stroke-width="3.2" fill="none"/>
    <path d="M26 60L27 44M41 49L58 29" stroke="#fff0ab" stroke-width="3" fill="none"/>
   </g>`,
  // An isolated thumb reads well even on the smallest mobile badge.
  `<path d="M26 43Q33 38 39 31L49 8Q53 3 59 7Q67 14 62 29L59 36H80Q89 36 89 45Q89 51 85 54Q91 63 82 69Q84 77 75 80Q75 88 66 89H44Q36 88 26 83Z" fill="url(#honey)" stroke="#9b4d14" stroke-width="4" stroke-linejoin="round"/>
   <path d="M72 54H85M68 68H82M65 80H75M59 36L53 48" fill="none" stroke="#d27b13" stroke-width="3.8" stroke-linecap="round"/>
   <path d="M35 46Q45 37 52 15" stroke="#fff5b1" stroke-width="5" stroke-linecap="round" fill="none"/>
   <rect x="7" y="42" width="22" height="47" rx="6" fill="#207e84" stroke="#174852" stroke-width="4"/>
   <circle cx="18" cy="78" r="3.7" fill="#fff3bf"/>`,
  // Winking face.
  `<circle cx="48" cy="48" r="43" fill="url(#honey)" stroke="#ae5c13" stroke-width="3"/>
   <path d="M18 40Q28 25 38 40" fill="none" stroke="#4c2a24" stroke-width="6" stroke-linecap="round"/>
   <ellipse cx="64" cy="34" rx="15" ry="18" fill="#fffaf4"/><ellipse cx="61" cy="37" rx="7.5" ry="10" fill="#442d29"/>
   <circle cx="59" cy="33" r="2.5" fill="white"/>
   <path d="M19 52Q48 66 78 49Q75 78 50 78Q28 77 19 52" fill="#592722" stroke="#592722" stroke-width="3.4" stroke-linejoin="round"/>
   <path d="M45 65Q57 60 71 61L73 73Q72 91 58 90Q45 89 45 65" fill="#f45c72" stroke="#b33e46" stroke-width="2"/>
   <path d="M57 65L59 73" fill="none" stroke="#bc374b" stroke-linecap="round" stroke-width="3"/>`
]

async function raster(label, body, portrait) {
  const clip=portrait?'<clipPath id="round"><circle cx="48" cy="48" r="48"/></clipPath>':''
  const svg='<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 96 96"><defs>'+clip+
    '<linearGradient id="honey" x2="0" y2="1"><stop stop-color="#fff28a"/><stop offset=".6" stop-color="#ffcb36"/><stop offset="1" stop-color="#f4a01d"/></linearGradient></defs>'+
    (portrait?'<g clip-path="url(#round)">':'<g>')+body+'</g></svg>'
  await sharp(Buffer.from(svg)).png().toFile(path.join(target,label+'.png'))
}
fs.mkdirSync(target,{recursive:true})
Promise.all([
  ...faces.map((face,i)=>raster('Seat'+(i+1),face,true)),
  ...effects.map((svg,i)=>raster('Reaction'+(i+1),svg,false))
]).catch(error=>{ console.error(error); process.exitCode=1 })
