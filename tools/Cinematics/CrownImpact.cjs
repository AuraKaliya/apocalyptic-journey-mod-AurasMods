// Offline art review. Never registers an asset or renders a sequence.
const {root,output,reports,fileHash}=require('./Plan.cjs')
const {loadImage,createCanvas}=require('@napi-rs/canvas')
const assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path'),cp=require('node:child_process')
const master=path.join(root,'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown')
const source=path.join(master,'Impact')
const site=path.join(output,'Impact'),log=path.join(reports,'Impact')
const read=f=>JSON.parse(fs.readFileSync(f,'utf8').replace(/^\uFEFF/,''))
const pic=f=>path.join(site,f+'.png')
const write=(dir,name,obj)=>fs.writeFileSync(path.join(dir,name),JSON.stringify(obj,null,2)+'\n')
const ledger=path.join(source,'Artwork.json')
const template=path.join(__dirname,'CrownImpact.html')
const inputs=()=>({master:fileHash(ledger),renderer:fileHash(__filename),template:fileHash(template),
  shot:fileHash(path.join(master,'Shot.json')),materials:fileHash(path.join(__dirname,'CrownMaterials.py'))})
const plate=read(ledger)
const ref=read(path.join(master,'Shot.json'))
const ff=process.env.FFMPEG||'ffmpeg'
function checkPlan(book){
  assert.equal(book.released,false)
  assert.equal(book.purpose,'artReview')
  assert.equal(book.slot,'CardScene')
  assert.equal(book.card.id,ref.subject)
  assert.equal(book.card.file,ref.input.card)
  assert.equal(book.receipt,ref.input.receipt)
  assert.equal(book.definition,ref.definition)
  assert.equal(book.stage,'D2')
  assert.equal(book.geometry.file,'CrownStudy.blend')
  assert.equal(book.geometry.still.file,'Alloys.png')
  assert.equal(book.geometry.source,'tools/Cinematics/CrownMaterials.py')
  assert.equal(book.images.Relic.transparent,true)
  const d=book.direction
  assert.equal(d.status,'concept')
  assert.equal(d.state.composed,false) // Historical concept only.
  assert.equal(ref.branch,undefined)
  assert.deepEqual(ref.delivery,['film','skip'])
  const order=[...d.poses,...d.tail]
  assert.equal(d.durationMs,2000)
  assert.deepEqual(d.poses.map(p=>p.image),['Fall','Contact','Rift','Burst','Scatter'])
  order.forEach((p,i)=>{
    assert.equal(p.startMs,i?order[i-1].untilMs:0)
    assert(p.untilMs>p.startMs)
    if(i<d.poses.length)assert(p.anchor.length===2&&p.anchor.every(x=>x>0&&x<1))
  })
  assert.equal(order.at(-1).untilMs,d.durationMs)
  const seen=new Set(['card'])
  for(const [name,item] of Object.entries(book.images)){
    assert.match(name,/^[A-Z][a-z]+$/)
    assert.equal(item.file,name+'.png')
    assert(item.prompt.length>100&&item.references.length)
    assert(item.references.every(k=>seen.has(k)),'Missing or forward art reference')
    seen.add(name)
    assert.equal(fileHash(path.join(source,item.file)),item.sha256)
  }
  for(const key of [...d.poses.map(x=>x.image),...Object.values(d.alternatives)])assert(book.images[key])
  assert.equal(fileHash(path.join(root,book.card.file)),book.card.sha256)
  for(const x of [book.geometry,book.geometry.still])assert.equal(fileHash(path.join(source,x.file)),x.sha256)
  for(const mod of ['Terrias','AuraTools']){
    const product=read(path.join(root,'src/Mods',mod,'Package/Product.json'))
    for(const r of product.resources){
      const from=path.resolve(root,r.source).toLowerCase()+path.sep
      const art=master.toLowerCase()+path.sep
      assert(!from.includes(path.sep+'masters'+path.sep+'skillcinematics'+path.sep)&&!art.startsWith(from),'A study entered a package')
    }
  }
  assert(!fs.readdirSync(source).some(x=>/\.(mp4|webm|mov|gif|avi)$/i.test(x)))
}

async function pixels(file){
  const img=await loadImage(file)
  const w=img.width,h=img.height
  const ctx=createCanvas(w,h).getContext('2d')
  ctx.drawImage(img,0,0)
  return {w,h,ctx,data:ctx.getImageData(0,0,w,h).data}
}
const pct=(n,d)=>Math.round(n*1000/d)/10
function stats(data){
  let lit=0,opaque=0,empty=0,red=0
  for(let i=0;i<data.length;i+=4){
    const [r,g,b,a]=[data[i],data[i+1],data[i+2],data[i+3]]
    lit+=(.2126*r+.7152*g+.0722*b)*a/255>170
    red+=r>145&&g<75&&r>1.5*b&&a>200
    opaque+=a>=248;empty+=a===0
  }
  const n=data.length/4
  return {bright:pct(lit,n),red:pct(red,n),opaque:pct(opaque,n),clear:pct(empty,n)}
}
function decode(file,frame){
  const buf=cp.execFileSync(ff,['-v','error','-nostdin','-i',file,'-vf','select=eq(n\\,'+frame+')','-frames:v','1','-c:v','png','-f','image2pipe','-'],{maxBuffer:10000000})
  assert(buf.length>1024)
  return buf
}
// A single manual sample from the old default GPU path. Use a constant dark backplate
// so both passes can be studied without claiming a match to the game's color space.
function blend(dst,src){return dst+src-2*dst*src}
function weight(n,media){
  const k=n-media.flashStartFrame
  if(k<0||n>media.flashEndFrame)return {mask:0,pulse:0,screen:'off'}
  const pulse=([1,.82,.68,.48,.34,.24,.16][k]??.08)*media.flashStrength
  return {mask:k%media.flashPulseEveryFrames===0?media.flashStrength:0,
    pulse,screen:k%2?'black':k<=6?'invert':'white'}
}
function oldLayers(input,w,h,m,weight,save){
  const target=createCanvas(w,h),ctx=target.getContext('2d')
  const stages=Array.from({length:3},()=>ctx.createImageData(w,h))
  const bg=[14/255,10/255,18/255]
  for(let p=0;p<input.length;p+=4){
    const lum=(.299*input[p]+.587*input[p+1]+.114*input[p+2])/255
    const t=Math.min(1,Math.max(0,(lum-m.keyThreshold)/m.keySoftness))
    const alpha=t*t*(3-2*t)*input[p+3]/255
    const {mask,screen,pulse}=weight
    for(let c=0;c<3;c++){
      const a=bg[c]*(1-alpha)+input[p+c]/255*alpha
      const b=blend(a,mask*alpha)
      let out=b
      if(screen==='invert')out=blend(b,pulse)
      if(screen==='black')out=b*(1-.72*pulse)
      if(screen==='white')out=b+(1-b)*.86*pulse
      stages[0].data[p+c]=a*255;stages[1].data[p+c]=b*255;stages[2].data[p+c]=out*255
    }
    stages[0].data[p+3]=stages[1].data[p+3]=stages[2].data[p+3]=255
  }
  if(save)for(const [i,label] of ['Key','Mask','Mix'].entries()){
    ctx.putImageData(stages[i],0,0)
    fs.writeFileSync(pic(save+label),target.toBuffer('image/png'))
  }
  return stats(stages[2].data).bright
}
async function reference(){
  const repo=path.join(root,'Old/src/resource/Terrias/shared')
  const reg=read(path.join(repo,'cg.registry.json')).entries.find(e=>e.cgId==='terrias.blazing-crown-collapse')
  const pathSpec=read(path.join(repo,'aura.registration.json'))
  const media=reg.media,display=reg.defaultPresentation
  const directory='CG/WuNa/BlazingCrownCollapse'
  const records=pathSpec.resources.filter(r=>r.resourceId===reg.cgId&&r.scopeId===plate.card.id&&r.kind==='Directory'&&r.featureId==='CardUse'&&!r.archived&&r.defaultEnabled)
  assert.equal(records.length,1)
  assert.equal(records[0].source,directory)
  assert(reg.subjectIds.includes(plate.card.id))
  assert.deepEqual([media.type,media.alphaMode,media.flashMode,display.fit,display.focusX,display.focusY,display.safeScale],
    ['sequence','blackKey','hybridBwPulse','cover',.5,.5,1])
  assert.deepEqual([media.flashStartFrame,media.flashEndFrame,media.flashPulseEveryFrames,media.flashStrength,media.keyThreshold,media.keySoftness],[6,20,1,.88,.02,.1])
  assert.equal(fs.readdirSync(path.join(repo,directory)).filter(x=>/^matte_\d{5}\.png$/.test(x)).length,37)
  const result={route:'Default GPU approximation on dark background in display RGB',media,display,frames:[]}
  const w=960,h=540,top=210
  for(let n=1;n<=37;n++){
    const raw=path.join(repo,directory,'matte_'+String(n).padStart(5,'0')+'.png')
    const input=await pixels(raw)
    assert(input.w===960&&input.h===960)
    const crop=input.ctx.getImageData(0,top,w,h).data
    const params=weight(n,media), save=[5,6,7,8,10,12,15,20,21,28].includes(n)
    const prefix=save?'Ref'+n:null
    if(save){
      const rawView=createCanvas(w,h)
      rawView.getContext('2d').drawImage(input.ctx.canvas,0,-top)
      fs.writeFileSync(pic(prefix+'Raw'),rawView.toBuffer('image/png'))
    }
    const mixed=oldLayers(crop,w,h,media,params,prefix)
    const ms=(n-1)*media.frameSeconds*1000
    result.frames.push({n,sha256:fileHash(raw),ms:Math.round(ms),totalMs:Math.round(ms+1000*display.fadeIn),
      ...params,source:stats(crop).bright,mixed,prefix})
  }
  result.seconds=37*media.frameSeconds+display.fadeIn+display.hold+display.fadeOut
  assert.deepEqual(result.frames.filter(x=>x.screen==='invert').map(x=>x.n),[6,8,10,12])
  assert.equal(result.frames.filter(x=>x.mask).length,15)
  assert(Math.abs(result.seconds-2.48)<.001)
  const pkg=path.join(root,ref.input.movie)
  fs.writeFileSync(pic('Square'),decode(pkg,7))
  result.square=fileHash(pkg)
  const prev=path.join(output,'Performance/Crown.mp4')
  if(fs.existsSync(prev)&&fileHash(prev)==='a794f1689a48c2637146a58a9c91dbe5fb15915910305524fa2d2e0a4718ac8f'){
    const f=decode(prev,9)
    fs.writeFileSync(pic('Trial'),f)
    result.trial={frame:9,bright:stats((await pixels(f)).data).bright}
  }
  write(log,'Legacy.json',result)
  return result
}

async function main(){
  fs.mkdirSync(site,{recursive:true});fs.mkdirSync(log,{recursive:true})
  checkPlan(plate)
  const legacy=await reference()
  const {direction,images,geometry,card}=plate
  const works={...images,Alloys:geometry.still}
  const index={images:{},duration:direction.durationMs,...inputs(),legacy:fileHash(path.join(log,'Legacy.json'))}
  for(const [name,art] of Object.entries(works)){
    const file=path.join(source,art.file)
    const {w,h,data}=await pixels(file)
    assert(w>=1600&&Math.abs(w/h-16/9)<.004)
    const metrics=stats(data)
    if(art.transparent)assert(metrics.clear>35&&metrics.opaque>15,'Check foreground alpha')
    else assert(metrics.clear===0)
    fs.copyFileSync(file,pic(name))
    index.images[name]={w,h,...metrics,sha256:art.sha256}
  }
  const {Contact,Fracture,Burst,Rift,Afterlight,Scatter}=index.images
  assert(Rift.bright>Contact.bright&&Burst.bright>Fracture.bright&&Afterlight.bright<Burst.bright)
  assert(Scatter.bright<Burst.bright&&Rift.red>0&&Burst.red>0)
  const reopened=path.join(site,'Reopened.png')
  if(fs.existsSync(reopened)){
    const a=await pixels(pic('Alloys')),b=await pixels(reopened)
    assert(a.w===b.w&&a.h===b.h)
    let total=0,max=0
    for(let i=0;i<a.data.length;i++){
      const d=Math.abs(a.data[i]-b.data[i])
      total+=d;max=Math.max(d,max)
    }
    index.reopen={max,mean:total/a.data.length,sha256:fileHash(reopened)}
    assert(index.reopen.mean<1,'Review reopened scene against its recorded still')
  }
  fs.copyFileSync(path.join(root,card.file),pic('Card'))
  const extras=['Card','Square',...(legacy.trial?['Trial']:[])]
  for(const row of legacy.frames.filter(x=>x.prefix))for(const layer of ['Raw','Key','Mask','Mix'])extras.push(row.prefix+layer)
  index.reference=Object.fromEntries(extras.map(key=>[key,fileHash(pic(key))]))
  if(!fs.existsSync(template))throw Error('Review page is missing')
  const data={index,direction:{...direction,state:undefined,tail:[{startMs:850,untilMs:2000,event:'碎晶掠过，余光收束。'}]},legacy:legacy.frames.filter(f=>f.prefix),trial:legacy.trial}
  const html=fs.readFileSync(template,'utf8').replace('/*PLATES*/',()=>JSON.stringify(data).replace(/</g,'\\u003c'))
  fs.writeFileSync(path.join(site,'index.html'),html)
  index.page=fileHash(path.join(site,'index.html'))
  write(log,'Review.json',index)
  console.log('Verified',Object.keys(works).length,'plates, 37 legacy frames, 10 static comparisons.',index.reopen)
}
if(require.main===module)main().catch(e=>{console.error(e);process.exitCode=1})
module.exports={checkPlan,plate,weight,blend,site,log,inputs}
