// Browser evidence is separate from the geometry and movie checks.
const assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {root,output,reports,fileHash}=require('./Plan.cjs')
const log=path.join(reports,'CrownMotion'),web=path.join(output,'CrownMotion')
const read=p=>JSON.parse(fs.readFileSync(p,'utf8'))
const meta=read(path.join(log,'Site.json'))
const shots=read(path.join(root,'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Motion/Takes.json')).clips
const frames=read(path.join(log,'Montage.json')).track
const site=path.join(web,'index.html')
const local=pathToFileURL(site).href
const record={page:fileHash(site),files:{},viewports:[],plays:0}
async function run(){
 assert.equal(record.page,meta.page)
 assert.equal(fileHash(path.join(__dirname,'CrownMotion.html')),meta.template)
 const checks=read(path.join(log,'Checks.json'))
 for(const [name,sha] of Object.entries(meta.video)){
   assert.equal(sha,fileHash(path.join(web,name+'.mp4')))
   assert.equal(sha,checks.clips[name].sha256)
 }
 const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true})
 try{
   const page=await browser.newPage({viewport:{width:1600,height:900}})
   page.setDefaultTimeout(6500)
   const issues=[]
   page.on('pageerror',e=>issues.push(e.message))
   page.on('request',req=>{if(!req.url().startsWith('file:'))issues.push(req.url())})
   const click=sel=>page.locator(sel).click()
   const choose=name=>click('[data-key="'+name+'"]')
   const capture=(name,player=false)=>player?page.locator('#display').screenshot({path:path.join(log,name+'.png')}):
     page.screenshot({path:path.join(log,name+'.png'),fullPage:true})
   const ready=async name=>{
     await page.waitForFunction(name=>{
       const v=document.querySelector('video')
       return v.src.endsWith('/'+name+'.mp4')&&v.readyState>=2&&!v.seeking&&v.paused
     },name)
     return await page.evaluate(async()=>{
       await Promise.all([...document.images].map(n=>n.decode()))
       const v=document.querySelector('video'),r=v.getBoundingClientRect()
       return {frame:+document.getElementById('seek').value,sec:v.currentTime,file:document.getElementById('file').getAttribute('href'),
         w:v.videoWidth,h:v.videoHeight,duration:v.duration,loop:v.loop,auto:v.autoplay,muted:v.muted,
         overflow:document.documentElement.scrollWidth-innerWidth,box:[r.width,r.height],
         error:v.error?.message||!document.getElementById('msg').hidden,fit:getComputedStyle(v).objectFit}
     })
   }
   const awaitFrame=async (name,n)=>{
     const a=await ready(name)
     const spec=checks.clips[name]
     assert.equal(a.frame,n)
     assert.equal(Math.floor(a.sec*spec.fps+.00001),n)
     assert.equal(a.overflow,0)
     assert.equal(a.error,false)
     assert.equal(a.fit,'contain')
     return a
   }
   await page.goto(local)
   await ready('Aligned')
   await capture('Desktop')
   for(const name of ['Aligned','Start','Pair','B','C','A','Original','Raw','Body']){
     await choose(name)
     const a=await ready(name)
     const spec=checks.clips[name]
     assert.equal(a.file,name+'.mp4')
     assert.equal(a.loop||a.auto||!a.muted,false)
     assert.equal(a.w,spec.size[0]);assert.equal(a.h,spec.size[1])
     assert(Math.abs(a.duration-spec.seconds)<.001)
     assert.equal(await page.locator('#beats button').count(),6)
     const n=shots[name]?.contact??(name==='Aligned'?19:12)
     await click('#hit');await awaitFrame(name,n)
     if(name==='Aligned')for(const [k,f] of Object.entries(frames.Aligned[n]))assert.equal(f,shots[k].contact)
     await click('#prev');await awaitFrame(name,n-1)
     await page.keyboard.press('ArrowRight');await awaitFrame(name,n)
     await click('#next');await awaitFrame(name,n+1)
     await click('#beats button:nth-child(4)')
     await awaitFrame(name,shots[name]?.beats[3]??(name==='Pair'?21:name==='Aligned'?27:20))
     await choose(name);await ready(name)
     await click('#play')
     await page.waitForFunction(()=>{const v=document.querySelector('video');return v.currentTime>.09&&!v.paused})
     await page.waitForFunction(()=>document.querySelector('video').ended)
     assert.equal(await page.locator('#play').textContent(),'重播')
     record.plays++
     record.files[name]=a
   }
   await page.goto(local+'#C');await ready('C')
   await page.selectOption('#speed','.25')
   await click('#play')
   await page.waitForFunction(()=>{const v=document.querySelector('video');return v.playbackRate===.25&&v.currentTime>.06&&!v.paused})
   await click('#play')
   assert(await page.locator('video').evaluate(el=>el.paused))
   await page.selectOption('#speed','.5')
   await click('#play')
   await page.waitForFunction(()=>{const v=document.querySelector('video');return v.playbackRate===.5&&v.currentTime>.13&&!v.paused})
   await choose('Original')
   await ready('Original')
   await page.selectOption('#speed','1')
   await choose('C')
   await ready('C')
   await page.locator('#seek').evaluate(s=>{s.value='16';s.dispatchEvent(new Event('input'))})
   await awaitFrame('C',16)
   await capture('Cold',true)
   await click('#full')
   await page.waitForFunction(()=>document.fullscreenElement?.id==='player')
   await awaitFrame('C',16)
   await click('#full')
   await page.waitForFunction(()=>!document.fullscreenElement)
   for(const [width,height] of [[960,720],[1440,900],[1600,900],[1680,720],[390,844]]){
      await page.setViewportSize({width,height})
      for(const name of ['A','B','C','Original','Aligned','Pair']){
        await choose(name);await ready(name)
        await click('#hit')
        const a=await awaitFrame(name,shots[name]?.contact??(name==='Aligned'?19:12))
        assert(a.box[0]>300&&a.box[1]>70)
        if(name==='C'){
          await click('#beats button:nth-child(4)')
          await awaitFrame(name,shots[name].beats[3])
          await capture('Window-'+width+'x'+height)
        }
      }
      record.viewports.push([width,height])
   }
   assert.deepEqual(issues,[])
   record.chromium=browser.version()
   fs.writeFileSync(path.join(log,'Browser.json'),JSON.stringify(record,null,2)+'\n')
   console.log(record.plays,'movies, 5 sizes, speed, frame controls, fullscreen and contact checked.')
 }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1})
