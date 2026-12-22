// Offline authoring tool. Sample the approved vector poses, never the table
// screenshot. Unity needs only the atlas and the independent fallback PNGs.
const { chromium } = require('playwright')
const sharp = require('sharp')
const path = require('node:path')
const { pathToFileURL } = require('node:url')
const assert = require('node:assert/strict')

const source = path.resolve(__dirname, '../Documents/牌桌交互与房间申请设计方案.html')
const output = path.resolve(__dirname, '../Assets/Holdem/Resources/TableArt')
const frames = 16, kinds = 8, size = 96

async function render() {
  const browser = await chromium.launch({ executablePath: process.env.CHROME_BIN || undefined, headless: true })
  let shot
  try {
    const page = await browser.newPage({
      viewport: { width: frames * size, height: (kinds + 1) * size },
      deviceScaleFactor: 2, reducedMotion: 'no-preference'
    })
    await page.route(/^https?:/, route => route.abort())
    await page.goto(pathToFileURL(source).href)
    const durations = await page.evaluate(({ frames, kinds, size }) => {
      const graphics = [...document.querySelectorAll('.fx-card .motion')]
      const staticArt = [...document.querySelectorAll('.fx-cell .still')]
      if (graphics.length !== kinds || staticArt.length !== kinds) throw Error('Unexpected reaction count')
      // The first row contains the representative stills. All subsequent rows
      // use the same time-normalised frame index, regardless of action length.
      const sheet = document.createElement('div')
      sheet.style.cssText = 'position:fixed;inset:0;display:grid;grid-template-columns:repeat(' + frames + ',' + size + 'px);grid-auto-rows:' + size + 'px;place-items:center'
      document.documentElement.style.background = 'transparent'
      document.body.replaceChildren(document.querySelector('svg.defs'), sheet)
      const cell = art => {
        const icon = art.cloneNode(true)
        icon.style.width = icon.style.height = (size - 6) + 'px'
        icon.style.overflow = 'visible'
        sheet.append(icon)
        return icon
      }
      // Derive a common crop for each reaction from every pose. Rotating glass
      // corners and fingertips may extend beyond the design's nominal viewBox.
      const stills = staticArt.map(cell)
      for (let i = kinds; i < frames; i++) sheet.append(document.createElement('div'))
      return graphics.map((art, row) => {
        const poses = [stills[row]]
        const ms = parseInt(art.style.getPropertyValue('--speed'), 10)
        for (let i = 0; i < frames; i++) {
          const icon = cell(art)
          poses.push(icon)
          for (const part of icon.querySelectorAll('[class^=fx-]')) {
            part.style.animation = 'var(--once) ' + ms + 'ms ease-in-out 1 both paused'
          }
          const clips = icon.getAnimations({subtree:true})
          if (!clips.length) throw Error('Missing animation')
          clips.forEach(clip => { clip.currentTime = ms * i / (frames - 1) })
        }
        let left = 0, right = 100, top = 0, bottom = 100
        for (const pose of poses) {
          const rect = pose.getBoundingClientRect(), units = 100 / rect.width
          for (const part of pose.querySelectorAll('use,path,circle,ellipse,rect')) {
            const b = part.getBoundingClientRect()
            left = Math.min(left, (b.left - rect.left) * units)
            top = Math.min(top, (b.top - rect.top) * units)
            right = Math.max(right, (b.right - rect.left) * units)
            bottom = Math.max(bottom, (b.bottom - rect.top) * units)
          }
        }
        const span = Math.max(right - left, bottom - top) + 5
        const box = [(left + right - span) / 2, (top + bottom - span) / 2, span, span].join(' ')
        for (const pose of poses) pose.setAttribute('viewBox', box)
        return ms
      })
    }, { frames, kinds, size })
    console.log('Durations in ms:', durations.join(', '))
    shot = await page.screenshot({ omitBackground: true })
  } finally {
    await browser.close()
  }

  const sheet = await sharp(shot).resize(frames * size, (kinds + 1) * size).png().toBuffer()
  // Sampling the mipmapped texture must never pull in neighbouring artwork.
  const raw = await sharp(sheet).ensureAlpha().raw().toBuffer()
  for (let i = 3; i < raw.length; i += 4) {
    if (raw[i] < 10) continue
    const x = (i >> 2) % size, y = Math.floor((i >> 2) / (frames*size)) % size
    assert(x > 0 && x < size - 1 && y > 0 && y < size - 1, 'Pose outside its cell at '+i)
  }
  const atlas = sharp(sheet).extract({left:0,top:size,width:frames*size,height:kinds*size})
  for (let row = 0; row < kinds; row++) {
    const tile = (i,y) => sharp(sheet).extract({left:i*size,top:y*size,width:size,height:size})
    const pose = await tile(row,0).raw().toBuffer({resolveWithObject:true})
    assert.equal(pose.info.channels,4)
    assert.equal(pose.data[3],0,'Transparent corner')
    const images = new Set()
    for(let i=0;i<frames;i++) images.add((await tile(i,row+1).png().toBuffer()).toString('base64'))
    assert(images.size >= 8, 'Static row '+row)
    await tile(row,0).png().toFile(path.join(output,'Reaction'+(row+1)+'.png'))
  }
  await atlas.png().toFile(path.join(output,'ReactionAtlas.png'))
}
render().catch(error=>{console.error(error);process.exitCode=1})
