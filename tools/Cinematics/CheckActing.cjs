// Exercise actual paused frames, file:// playback and cross-shot navigation in installed Chrome.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {reports,output,fileHash}=require('./Plan.cjs')
const revised=process.argv.includes('--performance'),stage=revised?'Performance':'Acting'
const site=path.join(output,stage),dir=path.join(reports,stage)
const read=name=>JSON.parse(fs.readFileSync(path.join(dir,name+'.json'),'utf8'))
async function run(){
  const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless:true,args:['--disable-background-networking']})
  try{
    const page=await browser.newPage({offline:true}),samples=[],issues=[]
    const names=['Amilia','Crown','Prayer']
    if(revised)names.push('Amilia-Action','Crown-Action','Prayer-Action')
    const hashes=()=>({page:fileHash(path.join(site,'index.html')),list:fileHash(path.join(dir,'Shots.json')),
      videos:Object.fromEntries(names.map(id=>[id,fileHash(path.join(site,id+'.mp4'))]))})
    const inputs=hashes(),shots=read('Shots')
    assert.deepEqual(shots.map(s=>s.id),['Amilia','Crown','Prayer'])
    page.on('pageerror',err=>issues.push(err.message))
    page.on('requestfailed',req=>{if(!String(req.failure()?.errorText).includes('ERR_ABORTED'))issues.push(req.url())})
    await page.goto(pathToFileURL(path.join(site,'index.html')).href)
    assert.deepEqual(await page.evaluate(()=>shots),shots)
    const f=page.locator('#film')
    async function frame(i){
      await page.waitForFunction(i=>{
        const v=document.querySelector('#film')
        return v.paused && !v.seeking && v.readyState>=2 && Math.floor(v.currentTime*24)===i
      },i,{timeout:4000})
      assert.equal(await page.locator('#seek').inputValue(),String(i))
    }
    for(const [width,height] of [[1920,911],[1280,720],[1024,768],[390,844]]){
      await page.setViewportSize({width,height})
      for(const [i,s] of shots.entries()){
        await page.locator('#tabs button').nth(i).click()
        await frame(0)
        if(width===1280){
          await page.keyboard.press('Space')
          await page.waitForFunction(()=>!document.querySelector('#film').paused)
          await page.keyboard.press('Space')
          await page.waitForFunction(()=>document.querySelector('#film').paused)
        }
        assert.equal(s.sha256,fileHash(path.join(site,s.id+'.mp4')))
        const info=await f.evaluate(v=>[v.videoWidth,v.videoHeight,Math.round(v.duration*24),v.muted])
        assert.deepEqual(info,[s.width,s.height,s.frames,true])
        assert.equal(await page.locator('#file').getAttribute('href'),s.id+'.mp4')
        assert.equal(await page.locator('#rail button').count(),s.poses.length)
        if(revised){
          assert.equal(s.frames,48)
          await page.locator('#seek').fill('24')
          await frame(24)
          for(const key of ['Action','Final']){
            const tag=s.id+(key==='Final'?'':'-'+key)
            const button=page.locator('[data-mode="'+key+'"]')
            await button.click()
            await frame(24)
            assert.equal(s.variants[key].sha256,inputs.videos[tag])
            assert.equal(await f.getAttribute('src'),tag+'.mp4')
            assert.equal(await page.locator('#file').getAttribute('href'),tag+'.mp4')
            assert.equal(await page.locator('#versions [aria-pressed=true]').getAttribute('data-mode'),key)
            await page.evaluate(()=>Promise.all([...document.images].map(im=>im.decode())))
            for(const p of s.poses){
              assert.equal(fileHash(path.join(site,tag+'-'+p.id+'.jpg')),
                fileHash(path.join(dir,tag,String(p.time).padStart(3,'0')+'.jpg')))
            }
          }
        }
        for(const [j,p] of s.poses.entries()){
          const b=page.locator('#rail button').nth(j)
          await b.click()
          await frame(p.time)
          assert.equal(await b.getAttribute('aria-pressed'),'true')
          assert.equal(await page.locator('#source').getAttribute('src'),(revised?'':'../Direction/')+p.raw)
          await page.evaluate(()=>Promise.all([...document.images].map(im=>im.decode())))
          assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth &&
            [...document.querySelectorAll('button')].every(b=>b.scrollWidth<=b.clientWidth+1)))
          if(width===1920&&(revised?['Gaze','Break','Rise']:['Cast','Fracture','Lift']).includes(p.id))
            await page.screenshot({path:path.join(dir,s.id+'-page.png'),fullPage:true})
        }
        await page.keyboard.press('ArrowLeft')
        await frame(s.poses.at(-1).time-1)
        if(width===1280){
          await page.locator('#rail button').first().click()
          await page.keyboard.press('Space')
          await page.waitForFunction(()=>!document.querySelector('#film').paused)
          await page.keyboard.press('Space')
          await page.waitForFunction(()=>document.querySelector('#film').paused)
          await page.locator('#rail button').last().click()
          await page.keyboard.press('ArrowLeft')
          await frame(s.poses.at(-1).time-1)
        }
        await page.locator('#next').click()
        await frame(s.poses.at(-1).time)
        await page.locator('#seek').fill('1')
        await frame(1)
        await page.locator('#seek').fill(String(s.frames-1))
        await frame(s.frames-1)
        await page.locator('#speed').selectOption('.5')
        await page.locator('#play').click()
        await page.waitForFunction(()=>{const v=document.querySelector('#film')
          return !v.paused && v.currentTime>.05 && v.currentTime<1 && v.playbackRate===.5},null,{timeout:4000})
        await f.click()
        assert(await f.evaluate(v=>v.paused))
        await frame(await f.evaluate(v=>Math.floor(v.currentTime*24)))
        if(width===1280){
          await page.locator('#speed').selectOption('1')
          await page.locator('#play').click()
          await page.waitForFunction(()=>document.querySelector('#film').ended,null,{timeout:6000})
          assert.equal(await page.locator('#seek').inputValue(),String(s.frames-1))
        }
        samples.push({width,height,shot:s.id,poses:s.poses.length})
      }
    }
    assert.deepEqual(issues,[])
    assert.deepEqual(hashes(),inputs)
    fs.writeFileSync(path.join(dir,'Browser.json'),JSON.stringify({inputs,samples,issues},null,2))
    console.log(samples.length,'layouts,',samples.reduce((sum,r)=>sum+r.poses,0),'actual video seeks')
  }finally{await browser.close()}
}
run().catch(err=>{console.error(err);process.exitCode=1})
