// Browser evidence is separate from the geometry and movie checks.
const assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {root,output,reports,fileHash}=require('./Plan.cjs')
const log=path.join(reports,'CrownFinish'),web=path.join(output,'CrownFinish')
const read=p=>JSON.parse(fs.readFileSync(p,'utf8'))
const meta=read(path.join(log,'Site.json'))
const plan=read(path.join(root,'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Finish/Performance.json'))
const site=path.join(web,'index.html')
const local=pathToFileURL(site).href
const record={page:fileHash(site),files:{},viewports:[],plays:0}
async function run(){
 assert.equal(record.page,meta.page)
 assert.equal(fileHash(path.join(__dirname,'CrownFinish.html')),meta.template)
 const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true})
 try{
   const page=await browser.newPage({viewport:{width:1600,height:900}})
   page.setDefaultTimeout(9000)
   const issues=[]
   page.on('pageerror',e=>issues.push(e.message))
   page.on('request',req=>{if(!req.url().startsWith('file:'))issues.push(req.url())})
   const click=sel=>page.locator(sel).click()
   const capture=name=>page.screenshot({path:path.join(log,name+'.png'),fullPage:true})
   const ready=async(frame)=>{
     await page.waitForFunction(({file,frame})=>{
       const v=document.querySelector('video')
       return v.currentSrc.endsWith('/'+file)&&v.readyState>=2&&v.paused&&!v.seeking&&v.muted&&
         Math.abs(v.currentTime*48-frame)<.4&&Math.abs(v.duration-2)<.001&&
         document.getElementById('file').href===v.currentSrc&&document.getElementById('msg').hidden
     },{file:plan.film,frame})
   }
   const playback=async()=>{
     await click('#play')
     await page.waitForFunction(()=>!document.querySelector('video').paused&&document.querySelector('video').currentTime>.06)
     await page.waitForFunction(()=>document.querySelector('video').ended)
     record.plays++
   }
   await page.goto(local)
   const files=fs.readdirSync(web).sort()
   assert.deepEqual(files,[plan.film,'index.html'])
   assert.equal(meta.movie,fileHash(path.join(web,plan.film)))
   assert.equal(await page.locator('video').count(),1)
   assert.equal(await page.locator('nav,[data-mode],[data-state],source').count(),0)
   record.files[plan.film]=meta.movie
   await ready(plan.contact)
   for(const [width,height] of [[1600,900],[1440,900],[1680,720],[960,720],[390,844]]){
     await page.setViewportSize({width,height})
     const size=await page.evaluate(()=>({
       overflow:document.documentElement.scrollWidth-window.innerWidth,
       image:document.querySelector('video').clientHeight,
       clipped:[...document.querySelectorAll('button,select')].filter(e=>e.clientWidth&&e.scrollWidth>e.clientWidth+2).map(e=>e.innerText)
     }))
     assert.ok(size.overflow<=0&&size.image>160,JSON.stringify(size))
     assert.deepEqual(size.clipped,[])
     record.viewports.push({width,height,...size})
     if(width===1600||width===390)await capture(width===1600?'Desktop':'Mobile')
   }
   await page.setViewportSize({width:1600,height:900})
   await playback()
   await click('#full')
   await page.waitForFunction(()=>document.fullscreenElement?.id==='player')
   await click('#full')
   await page.waitForFunction(()=>!document.fullscreenElement)
   await page.selectOption('#speed','.5')
   for(const f of plan.beats){
     await click('[data-frame="'+f+'"]')
     await ready(f)
   }
   await page.keyboard.press('ArrowRight')
   await ready(plan.beats.at(-1)+1)
   await click('#prev')
   await ready(plan.beats.at(-1))
   assert.equal(await page.locator('#sound,audio').count(),0)
   await click('[data-frame="24"]')
   await ready(24)
   await click('#next')
   await ready(25)
   await click('[data-frame="27"]')
   await ready(27)
   await capture('Impact')
   await click('[data-frame="54"]')
   await ready(54)
   await capture('Jewel')
   await page.selectOption('#speed','1')
   await playback()
   await click('#play')
   await page.waitForFunction(()=>!document.querySelector('video').paused)
   await click('#play')
   await page.waitForFunction(()=>document.querySelector('video').paused)
   assert.deepEqual(issues,[])
   fs.writeFileSync(path.join(log,'Viewer.json'),JSON.stringify(record,null,2)+'\n')
   console.log('Verified one media file, 5 sizes, 8 cues, silent player, fullscreen and frame navigation.')
 }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1})
