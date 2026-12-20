// Static card art review, run after CrownImpact.cjs. No game or network required.
const {checkPlan,plate,weight,blend,site,log,inputs}=require('./CrownImpact.cjs')
const assert=require('node:assert/strict')
const path=require('node:path'),fs=require('node:fs')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {fileHash,root}=require('./Plan.cjs')
const read=name=>JSON.parse(fs.readFileSync(path.join(log,name+'.json'),'utf8'))
const book=read('Review'),old=read('Legacy')
const url=pathToFileURL(path.join(site,'index.html')).href
const output={images:Object.keys(book.images).length,rejections:0,frames:[],legacy:0,comparisons:0,views:[],page:book.page}
function published(index){
  for(const [key,value] of Object.entries(inputs()))assert.equal(index[key],value,'Stale review: '+key)
  for(const [name,sha] of Object.entries(index.reference))assert.equal(fileHash(path.join(site,name+'.png')),sha,'Changed preview: '+name)
  assert.equal(index.reference.Card,plate.card.sha256)
  assert.equal(Object.keys(index.reference).length,old.trial?43:42)
  if(process.argv.includes('--require-reopen'))assert(index.reopen,'Render the saved Blender scene first')
  if(index.reopen)assert.equal(index.reopen.sha256,fileHash(path.join(site,'Reopened.png')))
}
function offline(){
  published(book)
  for(const key of ['master','template','renderer','materials']){
    assert.throws(()=>published({...book,[key]:'stale'}),{code:'ERR_ASSERTION'})
    output.rejections++
  }
  assert.throws(()=>published({...book,reference:{...book.reference,Ref8Mask:'wrong'}}),{code:'ERR_ASSERTION'})
  output.rejections++
  for(const f of old.frames){
    const file='matte_'+String(f.n).padStart(5,'0')+'.png'
    assert.equal(f.sha256,fileHash(path.join(root,'Old/src/resource/Terrias/shared/CG/WuNa/BlazingCrownCollapse',file)))
  }
  assert.equal(old.square,fileHash(path.join(root,'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Reference/Original.webm')))
  assert.equal(fileHash(path.join(site,'index.html')),book.page)
  assert.equal(fileHash(path.join(log,'Legacy.json')),book.legacy)
  checkPlan(plate)
  for(const change of [
    c=>c.released=true,c=>c.receipt='Paid',c=>c.card.id='unknown',
    c=>c.direction.state.composed=true,c=>c.direction.durationMs=1000,
    c=>c.direction.poses[1].startMs--,c=>c.images.Burst.sha256='bad',
    c=>c.images.Fall.references=['missing'],c=>c.images.Burst.references=['Burst'],c=>c.geometry.still.sha256='bad'
  ]){
    const test=structuredClone(plate)
    change(test)
    assert.throws(()=>checkPlan(test),{code:'ERR_ASSERTION'})
    output.rejections++
  }
  for(const [name,p] of Object.entries(book.images))assert.equal(fileHash(path.join(site,name+'.png')),p.sha256)
  const sample=n=>weight(n,old.media)
  for(const n of [5,21])assert.deepEqual(sample(n),{mask:0,pulse:0,screen:'off'})
  assert.deepEqual(sample(6),{mask:.88,pulse:.88,screen:'invert'})
  assert.deepEqual(sample(7),{mask:.88,pulse:.82*.88,screen:'black'})
  assert.deepEqual(sample(20),{mask:.88,pulse:.08*.88,screen:'white'})
  assert(Math.abs(blend(.1,1)-.9)<1e-8&&blend(.1,0)===.1)
  assert.equal(old.frames.length,37)
  assert.equal(old.frames.filter(f=>f.prefix).length,10)
}
async function inspect(browser){
  const page=await browser.newPage({viewport:{width:1600,height:900}})
  const errors=[]
  page.on('pageerror',e=>errors.push(e.message))
  page.on('request',r=>{if(!r.url().startsWith('file:'))errors.push(r.url())})
  const click=(sel,i=0)=>page.locator(sel).nth(i).click({timeout:4000})
  const tab=i=>click('#nav button',i)
  const pick=i=>click('#strip button',i)
  const extra=i=>click('#extra button',i)
  const mark=async (expected,top)=>{
    const info=await page.evaluate(async()=>{
      await Promise.all([...document.querySelectorAll('img[src]')].map(i=>i.decode()))
      const el=document.getElementById('bottom'),front=document.getElementById('top')
      const rect=document.getElementById('stage').getBoundingClientRect()
      const css=getComputedStyle(el)
      const scale=Math.max(rect.width/el.naturalWidth,rect.height/el.naturalHeight)
      const y=parseFloat(css.objectPosition.split(' ')[1])/100
      const total=el.naturalHeight*scale
      const y0=(total-rect.height)*y/total
      return {img:el.getAttribute('src'),top:front.hidden?'':front.getAttribute('src'),
        link:document.getElementById('file').getAttribute('href'),
        wide:document.documentElement.scrollWidth-window.innerWidth,
        inactive:document.querySelectorAll('video,audio,canvas').length,
        w:rect.width,h:rect.height,y0,y1:y0+rect.height/total,x0:(1-rect.width/(el.naturalWidth*scale))/2}
    })
    assert.equal(info.img,expected+'.png')
    assert.equal(info.link,info.img)
    assert.equal(info.top,top?top+'.png':'')
    assert.equal(info.wide,0)
    assert.equal(info.inactive,0)
    assert(info.w>=300&&info.h>=135)
    return info
  }
  const capture=(id,stage=false)=>stage
    ?page.locator('#stage').screenshot({path:path.join(log,id+'.png')})
    :page.screenshot({path:path.join(log,id+'.png'),fullPage:true})
  await page.goto(url)
  await mark('Fall')
  await page.keyboard.press('ArrowRight')
  await mark('Contact')
  await page.keyboard.press('ArrowLeft')
  const pr=['16x9','4x3','16x10','21x9'],ratios=[16/9,4/3,1.6,21/9]
  for(const [i,action] of plate.direction.poses.entries()){
    await pick(i)
    for(const [j,ratio] of ratios.entries()){
      await page.selectOption('#ratio',{index:j})
      const {w,h,y0,y1,x0}=await mark(action.image)
      assert(Math.abs(w/h-ratio)<.005)
      const [x,y]=action.anchor
      assert(x>x0&&x<1-x0&&y>y0&&y<y1)
      if(action.image==='Burst')assert(y1>.957,'Detached tip cut off')
      if(action.image==='Fall')assert(y0<.06,'Top of falling crown cut off')
      const name=action.image+'-'+pr[j]
      await capture(name,true)
      output.frames.push({name,w,h,x0,y0,y1})
    }
  }
  await page.selectOption('#ratio',{index:0})
  await pick(3)
  await mark('Burst')
  await capture('Desktop')
  async function full(name,ratio,cls='stage'){
    await click('#full')
    await page.waitForFunction(()=>document.fullscreenElement?.id==='viewport',null,{timeout:3000})
    const {w,h,y1}=await mark(name)
    assert(Math.abs(w/h-ratio)<.005)
    assert.equal(await page.locator('#stage').getAttribute('class'),cls)
    if(name==='Burst')assert(y1>.957)
    await page.evaluate(()=>document.exitFullscreen())
  }
  await page.selectOption('#ratio',{index:3})
  await full('Burst',21/9)
  await page.selectOption('#ratio',{index:0})
  await extra(0)
  await mark('Burst','Fracture')
  for(const [i,[left,right]] of [['Fracture','Burst'],['Contact','Rift'],['Afterlight','Burst']].entries()){
    await pick(i)
    await mark(right,left)
    const box=await page.locator('#stage').boundingBox()
    await page.mouse.move(box.x+box.width*.5,box.y+box.height*.3)
    await page.mouse.down()
    await page.mouse.move(box.x+box.width*.31,box.y+box.height*.3)
    await page.mouse.up()
    assert.equal(await page.inputValue('#track'),'31')
    await page.locator('#track').focus()
    await page.keyboard.press('ArrowRight')
    assert.equal(await page.inputValue('#track'),'32')
    if(!i)await capture('Comparison')
    await extra(0);await mark(left)
    await extra(2);await mark(right)
    await extra(1);await mark(right,left)
    output.comparisons++
  }
  await tab(1)
  for(const [i,file] of ['Descent','Relic','Surfaces','Alloys'].entries()){
    await pick(i);await mark(file)
    if(i===1)for(const [j,cls] of ['stage','stage check','stage light'].entries()){
      await extra(j);assert.equal(await page.locator('#stage').getAttribute('class'),cls)
      if(j===2)await full(file,16/9,cls)
    }
  }
  await tab(3)
  for(const f of old.frames.filter(x=>x.prefix)){
    await page.selectOption('#extra select',String(f.n))
    for(const [i,layer] of ['Raw','Key','Mask','Mix'].entries()){
      await extra(i);await mark(f.prefix+layer)
      output.legacy++
    }
  }
  await extra(4);await mark('Square')
  if(old.trial){await extra(5);await mark('Trial')}
  await page.goto(url+'#legacy')
  await mark('Ref8Mix')
  await capture('Reference')
  for(const [width,height] of [[390,844],[960,540],[1280,720],[1920,1080]]){
    await page.setViewportSize({width,height})
    for(const [id,target,top] of [['art','Descent'],['metal','Surfaces'],['burst','Burst'],['compare','Burst','Fracture'],['legacy','Ref8Mix']]){
      await page.goto(url+'#'+id)
      await page.waitForFunction(name=>document.getElementById('bottom').getAttribute('src')===name+'.png',target,{timeout:2500})
      await mark(target,top)
      if(width===390&&['burst','compare'].includes(id))await capture('Mobile-'+id)
    }
    output.views.push([width,height])
  }
  assert.deepEqual(errors,[])
}
async function run(){
  offline()
  const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true})
  try{
    await inspect(browser)
    output.browser=browser.version()
    fs.writeFileSync(path.join(log,'Browser.json'),JSON.stringify(output,null,2)+'\n')
    console.log('Verified',output.frames.length,'crops,',output.comparisons,'wipes,',output.legacy,'reference layers and',output.rejections,'negative cases.')
  }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1})
