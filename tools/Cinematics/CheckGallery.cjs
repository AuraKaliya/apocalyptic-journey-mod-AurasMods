// Optional local browser check, using H.264-capable Chromium. No server or HTTP requests.
const { chromium } = require('playwright')
const {pathToFileURL} = require('node:url')
const path = require('node:path'), assert=require('node:assert/strict')
const {output,reports}=require('./Plan.cjs')
async function run(){
  const browser=await chromium.launch({executablePath:process.argv[2],headless:true,args:['--disable-background-networking']})
  try{
    const page=await browser.newPage({viewport:{width:1366,height:900},offline:true})
    const issues=[]
    page.on('pageerror',err=>issues.push(err.message))
    page.setDefaultTimeout(7500)
    await page.goto(pathToFileURL(path.join(output,'index.html')).href)
    let videos=0, stills=0
    async function movie(name) {
      await page.waitForFunction(file=>{
        const v=document.getElementById('film')
        return !v.hidden && v.src.endsWith('/'+file+'.mp4') && v.readyState>=1
      },name)
      await page.evaluate(async()=>{
        const v=document.getElementById('film')
        v.muted=true
        await v.play()
      })
      await page.waitForFunction(()=>document.getElementById('film').currentTime>.08)
      await page.locator('video').evaluate(el=>el.pause())
      videos++
    }
    for(const item of await page.locator('#works button').all()){
      const id=await item.getAttribute('data-id')
      await item.click()
      await movie(id)
      if(id==='Crown')await page.screenshot({path:path.join(reports,'Gallery.png')})
      if(await page.locator('#shapes').isVisible()){
        for(const b of (await page.locator('#shapes button').all()).slice(1)){
          await b.click()
          await page.locator('#still').evaluate(img=>img.decode())
          assert(await page.locator('#still').isVisible())
          stills++
        }
      }
      if(id==='Amilia' && await page.locator('#variants').isVisible()){
        await page.locator('#variants [data-id="AmiliaH3"]').click()
        await movie('AmiliaH3')
        await page.locator('#variants [data-id="Amilia"]').click()
      }
      if(id==='Crown')for(const b of (await page.locator('#branches button').all()).slice(1)){
        await b.click()
        await movie(await b.getAttribute('data-id'))
      }
    }
    await page.setViewportSize({width:390,height:844})
    await page.locator('#works [data-id="Crown"]').click()
    assert(await page.evaluate(()=>document.body.scrollWidth<=window.innerWidth))
    assert.deepEqual(issues,[])
    console.log({videos,stills,issues})
  }finally{await browser.close()}
}
run().catch(err=>{console.error(err);process.exitCode=1})
