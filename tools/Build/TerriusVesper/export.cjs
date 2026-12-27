// Export the original editable Vesper design as independent, text-free Unity layers.
// Run from the repository root. No network access or changes to the source artwork.
const fs=require("node:fs"), path=require("node:path"), {pathToFileURL}=require("node:url");
const {chromium}=require("playwright");
const root=path.resolve("src/resource/Terrias/GUI");
const source=path.join(root,"Masters/Travel/Vesper"), out=path.join(root,"World/Vesper");
const work=path.resolve("build/TerriusVesper");
for (const dir of [work,out]) fs.mkdirSync(dir,{recursive:true});
process.env.TMP=process.env.TEMP=work;
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CHROME_PATH,headless:true});
 try {
 const page=await browser.newPage({viewport:{width:1920,height:1080},locale:"zh-CN",reducedMotion:"reduce",offline:true});
 page.on("pageerror",e=>{throw e});
 await page.addInitScript(()=>{
    const raf=requestAnimationFrame.bind(window);
    window.requestAnimationFrame=cb=>cb.name==="tick"?0:raf(cb);
 });
 await page.goto(pathToFileURL(path.join(source,"index.html")).href);
 await page.evaluate(async()=>{await document.fonts.ready; await Promise.all([...document.images].map(i=>i.decode()));flowingSky(0)});
 await page.addStyleTag({content:`
    html,body{background:transparent!important;color-scheme:light}
    *,*::before,*::after{transition:none!important;animation:none!important}
    .round,.pager,.notice,.overlay,.name,.roman,.signature h2,.signature p,.title h1,.title p,.confirm span{visibility:hidden!important}
    .rail{mask-image:none}.stream{mix-blend-mode:normal}
    .portrait-art:not(.present){display:none!important}
 `});
 const layer=async(name,css="",x=0,y=0,width=1920,height=1080)=>{
    const style=await page.addStyleTag({content:css});
    await page.screenshot({path:path.join(out,name+".png"),clip:{x,y,width,height},omitBackground:true});
    await style.evaluate(s=>s.remove());
    console.log(name,width,height);
 };
 const empty=".sky,#firmament,.stream{display:none!important}";
 await layer("Sky","main,.stream{display:none!important}");
 await layer("Rays","main,.sky,#firmament{display:none!important}");
 await layer("Orbit",empty+".deck,.portraits,.signature{display:none}.exhibit{left:480px}.exhibit::before{display:none}.orbits{mask:none}",450,0,1020,1020);
 const frame=empty+".exhibit{display:none}";
 await layer("Heading",frame+".rail,.confirm{display:none}",100,32,810,112);
 await layer("Choose",frame+".rail,.title{display:none}",214,909,582,142);
 await layer("Signature",empty+".deck,.orbits,.portraits,.exhibit::before,.signature::before,.symbol{display:none}",1180,817,520,80);
 for(const [index,id] of ["Loneer","Wuna","Olimya","Columbina"].entries()){
    await page.evaluate(n=>choose(n,true),index);
    await layer("Focus"+id,empty+".deck,.orbits,.insignia{visibility:hidden}",640,0,1280,1080);
    const deck=frame+".title,.confirm,.lane:not([data-slot='1']){display:none}.spot,.focus-trim{display:none}";
    await layer("Card"+id,deck,198,142,424,706);
    if(index===1)await layer("Crest",frame+".title,.confirm,.lane:not([data-slot='1']),.paper,.identity,.spot,.card::before{display:none}",198,142,424,706);
 }
 } finally {await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
