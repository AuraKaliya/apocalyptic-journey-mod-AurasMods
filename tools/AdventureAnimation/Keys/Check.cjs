const path=require('node:path'),fs=require('node:fs')
const assert=require('node:assert/strict')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {loadImage,createCanvas}=require('@napi-rs/canvas')
const dir=path.resolve(process.argv[2]),work=path.resolve(process.argv[3])
const plan=JSON.parse(fs.readFileSync(path.join(dir,'Plan.json'),'utf8'))
async function test(){
  fs.mkdirSync(work,{recursive:true})
  const c=createCanvas(plan.size,plan.size).getContext('2d')
  for(const s of plan.poses){
    const img=await loadImage(path.join(dir,'pose',s.id+'.png'))
    assert([img.width,img.height].every(v=>v===plan.size))
    c.clearRect(0,0,plan.size,plan.size);c.drawImage(img,0,0)
    const data=c.getImageData(0,0,plan.size,plan.size).data
    const [x,y]=plan.anchor
    let contact=false
    for(let j=0;j<data.length;j+=4){
      const i=j/4,col=i%plan.size,row=Math.floor(i/plan.size),alpha=data[j+3]
      if(col===0||row===0||col===plan.size-1||row===plan.size-1)assert.equal(alpha,0)
      if(Math.abs(x-col)<4&&Math.abs(y-row-1)<2&&alpha>=128)contact=true
    }
    assert(contact,'Missing rear support '+s.id)
  }
  const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',args:['--disable-background-networking']})
  try{
    const p=await browser.newPage({offline:true,viewport:{width:1440,height:900}})
    const errors=[]
    p.on('pageerror',e=>errors.push(e.message));p.on('requestfailed',r=>errors.push(r.url()))
    await p.goto(pathToFileURL(path.join(dir,'index.html')).href)
    await p.waitForSelector('body[data-ready="true"]',{timeout:7000})
    const photo=name=>p.screenshot({path:path.join(work,'R02-'+name+'.png'),fullPage:true})
    await photo('Desktop')
    const key=()=>p.locator('#strip [aria-pressed=true] span').innerText()
    const click=k=>p.locator('#'+k).click()
    assert.equal(await key(),'K03')
    for(const [n,pose] of plan.poses.entries()){
      await p.keyboard.press(String(n+1))
      assert.equal(await key(),pose.id)
      assert.equal(await p.locator('#raw').getAttribute('href'),'original/'+pose.id+'.png')
    }
    await click('next');assert.equal(await key(),'K01')
    await click('prev');assert.equal(await key(),'K05')
    await p.selectOption('#compare','prev')
    assert((await p.locator('#against').innerText()).includes('K04'))
    await click('mask');await click('light');await click('flip');await click('guides')
    assert.equal(await p.locator('#pair.light.mask.flip:not(.guides)').count(),1)
    await photo('Silhouette')
    await click('mask');await click('flip');await click('guides')
    await p.selectOption('#compare','small')
    assert.equal(await p.locator('#ref').evaluate(el=>el.clientWidth),384)
    assert.equal(await p.locator('#ref').evaluate(el=>el.width),384)
    const ground=await p.locator('canvas').evaluateAll(list=>list.map(c=>{
      const r=c.getBoundingClientRect()
      return r.top+r.height*313/384
    }))
    assert(Math.abs(ground[0]-ground[1])<1)
    await p.locator('#strip button').nth(2).click()
    await photo('Output')
    await p.selectOption('#mode','test')
    await click('play')
    await p.waitForFunction(()=>document.querySelector('#play').textContent==='试播一次',{},{timeout:2500})
    assert.equal(await key(),'K05')
    await p.selectOption('#mode','slow');await click('play')
    await p.waitForFunction(()=>document.querySelector('#tag').textContent.includes('K02'))
    await click('play')
    await p.selectOption('#mode','read')
    await p.selectOption('#compare','idle')
    assert.equal(await p.locator('#ref').evaluate(el=>el.width),1152)
    await p.locator('#strip button').nth(3).click()
    await p.setViewportSize({width:390,height:844})
    await p.waitForTimeout(120)
    await photo('Compact')
    for(const [width,height] of [[320,600],[768,900],[960,640],[1440,900]]){
      await p.setViewportSize({width,height})
      await p.waitForTimeout(100)
      assert(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth &&
        Array.from(document.querySelectorAll('canvas')).every(el=>el.clientWidth===el.clientHeight) &&
        Array.from(document.images).every(img=>img.naturalWidth>0)),String(width))
    }
    assert.deepEqual(errors,[])
    console.log('Five transparent cels and rear foot registration verified. Offline playback, comparison, keyboard, silhouette and five viewport widths passed.')
  }finally{await browser.close()}
}
test().catch(e=>{console.error(e);process.exitCode=1})
