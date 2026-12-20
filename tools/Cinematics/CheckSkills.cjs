// Read the staged gallery through file://. No game, GPU generator or web service involved.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {output,reports,fileHash,targets}=require('./Plan.cjs')
const release=process.argv.includes('--release')
const stageName=release?'ReleaseSkills':'Skills',priorName=release?'Skills':'Performance'
const dir=path.join(reports,stageName),site=path.join(output,stageName)
const shots=JSON.parse(fs.readFileSync(path.join(dir,'Shots.json'),'utf8'))
const url=pathToFileURL(path.join(site,'index.html')).href
const report={page:fileHash(path.join(site,'index.html')),list:fileHash(path.join(dir,'Shots.json')),videos:{},views:[],issues:[]}
async function check(){
  const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless:true,args:['--disable-background-networking']})
  try{
    const page=await browser.newPage({offline:true,viewport:{width:1600,height:1010}})
    page.setDefaultTimeout(6000)
    page.on('pageerror',e=>report.issues.push(e.message))
    page.on('requestfailed',r=>{if(!r.failure()?.errorText.includes('ERR_ABORTED'))report.issues.push(r.url())})
    const loaded=async(target,frame)=>page.waitForFunction(([suffix,f])=>{
      const player=document.querySelector('video')
      return player.currentSrc.endsWith(suffix)&&player.paused&&!player.seeking&&player.readyState>=2&&
        Math.floor(player.currentTime*24)===f&&Number(document.querySelector('#time').value)===f
    },[target,frame])
    const seek=async(target,frame)=>{
      await page.locator('#time').evaluate((el,n)=>{el.value=n;el.dispatchEvent(new Event('input'))},frame)
      await loaded(target,frame)
    }
    await page.goto(url)
    assert.deepEqual(shots.map(s=>s.id),['Amilia','Prayer'])
    for(const {id,title,poses,variants} of shots){
      await page.getByRole('button',{name:title,exact:true}).click()
      const base=stageName+'/'+id+'.mp4'
      await loaded(base,0)
      for(const [index,p] of poses.entries()){
        await page.locator('#beats button').nth(index).click()
        await loaded(base,p.time)
      }
      await page.click('#prev');await loaded(base,46)
      await page.keyboard.press('ArrowRight');await loaded(base,47)
      const hold=id==='Amilia'?35:43
      await seek(base,hold)
      for(const [mode,postfix] of [['Action','-Action'],['Plate','-Action'],['Previous',''],['Soft','-Soft'],['Final','']]){
        const previous=['Plate','Previous'].includes(mode)
        const film=(previous?priorName:stageName)+'/'+id+postfix+'.mp4'
        await page.click('[data-mode='+mode+']');await loaded(film,hold)
        assert.deepEqual(await page.locator('video').evaluate(v=>[v.duration,v.videoWidth,v.videoHeight,v.muted]),
          previous&&!release?[2,1024,576,true]:[2,1536,864,true])
        report.videos[film]=fileHash(path.join(output,film))
        if(!previous)assert.equal(report.videos[film],variants[mode].sha256)
      }
      const ratios=[['16:9','standard'],['16:10','laptop'],['4:3','classic'],['21:9','wide']]
      for(const mode of ['Action','Soft','Final']){
        await page.click('[data-mode='+mode+']')
        const tag=id+(mode==='Final'?'':'-'+mode)
        await loaded(stageName+'/'+tag+'.mp4',hold)
        for(const [ratio,key] of ratios){
          const [w,h]=targets[key]
          await page.selectOption('#ratio',ratio)
          await page.waitForFunction(r=>{const b=document.querySelector('#stage').getBoundingClientRect()
            return Math.abs(b.width/b.height-r)<.005},w/h)
          const stage=page.locator('#stage'),bounds=await stage.boundingBox(),video=await page.locator('video').boundingBox()
          assert(Math.abs(video.width/video.height-16/9)<.003&&video.width<=bounds.width+.2&&video.height<=bounds.height+.2)
          const file=tag+'-'+key+'.png'
          await stage.screenshot({path:path.join(dir,file)})
          report.views.push({id,mode,ratio,frame:hold,file,sha256:fileHash(path.join(dir,file)),bounds,video})
        }
      }
      await page.selectOption('#ratio','16:9')
      await page.screenshot({path:path.join(dir,id+'-Review.jpg'),quality:92,fullPage:true})
      await page.click('#full')
      await page.waitForFunction(()=>Boolean(document.fullscreenElement))
      await page.evaluate(()=>document.exitFullscreen())
      await seek(base,0)
      await page.selectOption('#speed','.5')
      await page.click('#play')
      await page.waitForFunction(()=>document.querySelector('video').currentTime>.17)
      await page.click('#play')
      assert(await page.locator('video').evaluate(v=>v.paused&&v.playbackRate===.5))
      const paused=await page.locator('video').evaluate(v=>Math.floor(v.currentTime*24))
      await page.click('[data-mode=Soft]');await loaded(stageName+'/'+id+'-Soft.mp4',paused)
      await page.click('[data-mode=Final]');await loaded(base,paused)
      await page.selectOption('#speed','1')
      await seek(base,0)
      await page.click('#play')
      await page.waitForFunction(()=>document.querySelector('video').ended)
      assert.equal(await page.locator('#time').inputValue(),'47')
      await page.click('#loop');await page.click('#play')
      await page.waitForFunction(()=>{const v=document.querySelector('video');return v.loop&&v.currentTime>.17&&v.currentTime<1})
      await page.click('#play');await page.click('#loop')
      await seek(base,hold)
    }
    await page.emulateMedia({reducedMotion:'reduce'})
    await page.setViewportSize({width:390,height:845})
    await page.goto(url+'#Prayer')
    await page.reload()
    await loaded(stageName+'/Prayer-Soft.mp4',0)
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true)
    assert(await page.locator('img').evaluateAll(ims=>ims.every(i=>i.complete&&i.naturalWidth===1536)))
    assert.deepEqual(report.issues,[])
    fs.writeFileSync(path.join(dir,'Browser.json'),JSON.stringify(report,null,2))
    console.log('Verified 10 local videos, 24 framed views, playback, comparison, steps, fullscreen and reduced motion')
  }finally{await browser.close()}
}
check().catch(e=>{console.error(e,report.issues);process.exitCode=1})
