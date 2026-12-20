// Verify the review gallery using its real offline file URL and browser-decoded art.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {pathToFileURL}=require('node:url')
const {chromium}=require('playwright')
const {root,output,reports,fileHash}=require('./Plan.cjs')
const folder=path.join(output,'Direction'),proof=path.join(reports,'Direction')
const expected=JSON.parse(fs.readFileSync(path.join(proof,'Boards.json'),'utf8'))
async function run(){
  const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless:true,args:['--disable-background-networking']})
  try{
    const page=await browser.newPage({offline:true})
    page.setDefaultTimeout(9000)
    const issues=[],sizes=[[1920,911],[1280,960],[1440,900],[1600,900],[2100,900],[390,844]],samples=[]
    page.on('pageerror',e=>issues.push(e.message))
    page.on('requestfailed',r=>issues.push(r.url()))
    await page.goto(pathToFileURL(path.join(folder,'index.html')).href)
    const frame=page.locator('#plate'),rail=page.locator('#rail button')
    assert.deepEqual(expected.map(s=>s.id),['Amilia','Crown','Prayer'])
    for(const [width,height] of sizes){
      await page.setViewportSize({width,height})
      for(const [i,s] of expected.entries()){
        await page.locator('#tabs button').nth(i).click()
        assert.equal(await rail.count(),s.poses.length)
        const modes=page.locator('#modes button')
        assert.equal(await page.locator('#modes').isVisible(),s.id==='Amilia')
        assert.deepEqual(await modes.allTextContents(),['分镜效果','无牌阵原画'])
        assert(!('sample' in s))
        const arms=page.locator('#arms')
        assert.equal(await arms.isVisible(),!!s.armSheet)
        assert.equal(await arms.getAttribute('href'),s.armSheet??null)
        if(s.id==='Amilia'){
          assert.equal(s.cardBack,'Verso.png')
          assert.equal(s.continuousHand,'left')
          assert.equal(s.armSheet,'Amilia-Continuity.png')
          assert.equal(s.poses.length,6)
          assert.equal(s.poses[3].raw,s.poses[4].raw)
          assert.notEqual(s.poses[3].view,s.poses[4].view)
        }
        if(s.id==='Prayer'){
          assert.equal(s.poses.length,6)
          assert(!s.library.some(([file])=>file.includes('Loneermorningstarprayer')))
        }
        const images=[s.id+'.png',...s.library.map(([url])=>url)]
        assert.equal(await page.locator('#sheet').getAttribute('href'),images[0])
        assert.deepEqual(await page.locator('#refs a').evaluateAll(items=>items.map(el=>el.getAttribute('href'))),images.slice(1))
        if(s.armSheet)images.push(s.armSheet)
        await page.evaluate(urls=>Promise.all(urls.map(url=>{const img=new Image();img.src=url;return img.decode()})),images)
        await rail.first().click()
        await page.keyboard.press('ArrowRight')
        assert.equal(await page.locator('#rail button:focus').getAttribute('aria-pressed'),'true')
        await page.keyboard.press('ArrowLeft')
        assert.equal(await page.locator('#rail button:focus').getAttribute('aria-pressed'),'true')
        for(const p of s.poses){
          await frame.evaluate(el=>el.decode())
          assert.equal(await frame.getAttribute('src'),p.view)
          assert.equal(await page.locator('#beat').textContent(),p.beat)
          const valid=await page.evaluate(()=>{
            const el=document.getElementById('plate'),box=el.getBoundingClientRect()
            return document.documentElement.scrollWidth<=innerWidth && box.width<=innerWidth
              && Math.abs(box.width/box.height-16/9)<.01 && el.naturalWidth>=1500
              && [...document.querySelectorAll('#rail button')].every(btn=>btn.scrollWidth<=btn.clientWidth+1)
          })
          assert(valid,s.id+' '+p.id+' '+width)
          assert(!('remote' in p))
          if(p.overlay){
            for(const [m,mode] of [[1,'raw'],[0,'view']]){
              await modes.nth(m).click()
              await frame.evaluate(el=>el.decode())
              assert.equal(await frame.getAttribute('src'),p[mode])
              assert.equal(await page.locator('#open').getAttribute('href'),p[mode])
              assert.deepEqual(await rail.locator('img').evaluateAll(list=>list.map(img=>img.getAttribute('src'))),
                               s.poses.map(item=>item[mode]))
              assert.equal(await page.locator('#sheet').isVisible(),m===0)
            }
          }
          if(width===1920 && ['Grasp','Heart','Cast','Select','Settle','Whisper'].includes(p.id)){
            await page.screenshot({path:path.join(proof,p.id+'-page.png')})
          }
          if(width===1600 && (p.overlay==='reveal'||(!s.cardBack&&p.image===s.hero+'.png'))){
            await page.screenshot({path:path.join(proof,s.id+'-page.png'),fullPage:true})
          }
          await page.keyboard.press('ArrowRight')
        }
        assert.equal(await frame.getAttribute('src'),s.poses[0].view)
        await page.keyboard.press('ArrowLeft')
        assert.equal(await frame.getAttribute('src'),s.poses.at(-1).view)
        samples.push({width,height,shot:s.id,poses:s.poses.length})
      }
    }
    assert.deepEqual(issues,[])
    for(const id of ['Terrias','AuraTools']){
      const spec=fs.readFileSync(path.join(root,'src/Mods',id,'Package/Product.json'),'utf8')
      assert(!spec.includes('SkillCinematics')&&!spec.includes('/Direction/'),'Draft in release list')
    }
    fs.writeFileSync(path.join(proof,'Browser.json'),JSON.stringify({samples,issues,
      sheets:expected.map(s=>[s.id,fileHash(path.join(folder,s.id+'.png'))])},null,2))
    console.log('Offline gallery',samples.length,'layouts',samples.reduce((n,s)=>n+s.poses,0),'poses with and without overlays')
  }finally{await browser.close()}
}
run().catch(err=>{console.error(err);process.exitCode=1})
