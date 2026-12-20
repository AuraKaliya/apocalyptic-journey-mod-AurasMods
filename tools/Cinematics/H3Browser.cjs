// Exercise the installed frontend's real graph loader and serialize the resulting API wires.
const {chromium}=require('playwright')
const path=require('node:path'),fs=require('node:fs')
const assert=require('node:assert/strict')
const repo=path.resolve(__dirname,'../..'),base=new URL(process.argv[2])
assert.equal(base.hostname,'127.0.0.1')
const home=path.join(repo,'build/Cinematics/H3')
const studio=process.argv[3]==='Studio'
const report=path.join(repo,'build/reports/SkillCinematics/H3',studio?'Studio':'')
const read=p=>JSON.parse(fs.readFileSync(p,'utf8'))
async function run(){
  const browser=await chromium.launch({executablePath:process.env.CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless:true,args:['--disable-background-networking','--disable-default-apps']})
  try{
    const page=await browser.newPage({viewport:{width:1680,height:960}})
    await page.route('**/*',route=>{
      const url=new URL(route.request().url())
      return url.origin===base.origin||['data:','blob:'].includes(url.protocol)?route.continue():route.abort()
    })
    page.on('pageerror',err=>console.log('Frontend issue',String(err).slice(0,200)))
    await page.goto(base.href,{waitUntil:'domcontentloaded'})
    await page.waitForFunction(()=>window.app?.graph && window.app?.canvas && window.LiteGraph?.registered_node_types?.MiniMaxH3ImageToVideo,null,{timeout:40000})
    await page.waitForTimeout(1150)
    await page.keyboard.press('Escape')
    await page.waitForTimeout(300)
    const close=page.locator('[role="dialog"] button[aria-label="Close"],[role="dialog"] button[aria-label="关闭"]').first()
    if(await close.isVisible())await close.click()
    const problems=[]
    const presets=read(path.join(home,studio?'Studio.json':'Presets.json'))
    for(const name of Object.keys(presets)){
      const file=path.join(home,'user/default/workflows',presets[name])
      assert(fs.existsSync(file),'Missing editor graph '+name)
      const data=read(file)
      const result=await page.evaluate(async graph=>{
        const app=window.app
        await app.loadGraphData(graph,true,true)
        await new Promise(resolve=>setTimeout(resolve,530))
        const {output}=await app.graphToPrompt()
        return output
      },data)
      fs.writeFileSync(path.join(report,name+'.frontend.json'),JSON.stringify(result,null,2))
      const expected=read(path.join(home,name+'.api.json'))
      console.log(name,Object.keys(result).length,'nodes')
      for(const [id,node] of Object.entries(expected)){
        if(result[id]?.class_type!==node.class_type)problems.push([name,id,'wrong node'])
        for(const [input,value] of Object.entries(node.inputs)){
          const got=result[id]?.inputs[input]
          if(JSON.stringify(got)!==JSON.stringify(value))problems.push([name,id,input,got,value])
        }
      }
      await page.screenshot({path:path.join(report,name+'.editor.png')})
    }
    if(problems.length)throw new Error(JSON.stringify(problems).slice(0,1700))
    console.log('All required fields and wires survived the editor round trip.')
  }finally{await browser.close()}
}
run().catch(err=>{console.error(err);process.exitCode=1})
