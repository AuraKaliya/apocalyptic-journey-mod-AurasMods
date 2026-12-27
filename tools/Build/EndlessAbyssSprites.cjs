// Bake editable SVG decoration layers for uGUI. No text, counters or interaction state is flattened into a page.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
const root=path.resolve(__dirname,'../..');
const source=path.join(root,'src/resource/Terrias/GUI/Masters/EndlessAbyss');
const review=path.join(root,'build/gui/EndlessAbyss');
const snapshot=process.env.AURA_GUI_REVIEW;
if(snapshot&&!/^[0-9a-f]{12}$/.test(snapshot))throw Error('Invalid GUI snapshot');
const unity=path.join(root,'src/resource',snapshot?'.GuiReview-'+snapshot:'UnityProject');
if(fs.lstatSync(unity).isSymbolicLink()||!fs.existsSync(path.join(unity,'Assets/Core/GUI')))throw Error('Expected a Unity project');
const output=path.join(unity,'Assets/Terrias/GUI/EndlessAbyss/Sprites');
const read=file=>fs.readFileSync(file,'utf8');
const png=file=>'data:image/png;base64,'+fs.readFileSync(file).toString('base64');
const hash=bytes=>crypto.createHash('sha256').update(bytes).digest('hex');
const sheet=JSON.parse(read(path.join(source,'ArtSheet.json')));
function write(file,bytes) {
  if(!fs.existsSync(file)||!fs.readFileSync(file).equals(bytes))fs.writeFileSync(file,bytes);
}
// Paths in the SVG definitions are local to the named layer. Keep the transparent bleed around the crest and glow.
const layers=[
  ['Crown','Map','MapCrown',-288,0,576,120],
  ['Task','Map','MapTask',-118,-38,220,80],
  ['Veil','Shock','Veil',0,0,1600,900,1],
  ['Wings','Shock','ShockHeading',-530,0,1060,100,1.5],
  ['FoldMark','Shock','FoldButton',21,11,28,24],
  ['Orbit','Shock','CardFace',-144,56,288,208],
  ['Halo','Shock','ChooseHalo',-238,-102,476,800,1],
  ['Selected','Shock','ChoiceMark',-180,20,360,564],
  ['Dividers','Shock','CardRules',-120,326,240,96],
  ['Refresh','Shock','RefreshControl',-100,-23,200,46],
  ['Spent','Shock','SpentControl',-100,-23,200,46],
  ['Forecast','Shock','ShockFooter',-544,-32,1088,64,1.5],
  ['Confirm','Shock','ConfirmShock',-200,-48,400,96],
  ['Sunset','Journey','Sunset',0,0,1600,900,1],
  ['North','Journey','North',-520,0,1040,104,1.5],
  ['Tablet','Journey','Tablet',0,0,144,144],
  ['Gilt','Journey','Gilt',0,0,144,144],
  ['Ribbon','Journey','Ribbon',0,0,58,72],
  ['Seal','Journey','Seal',-40,-40,80,80],
  ['Separator','Journey','Separator',-133,-12,266,24],
  ['ReadingShade','Journey','ReadingShade',0,0,460,184],
  ['Accord','Journey','Accord',-200,-48,400,96],
  ['Wash','Journey','Wash',0,0,1600,900,1]
];
async function run(){
  fs.mkdirSync(output,{recursive:true});
  const tmp=path.join(root,'build/.tmp');
  fs.mkdirSync(tmp,{recursive:true});
  process.env.TEMP=process.env.TMP=process.env.TMPDIR=tmp;
  const context=await chromium.launchPersistentContext('',{
    executablePath:process.env.CHROME_PATH||'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless:true,offline:true,viewport:{width:1600,height:900},
    args:['--noerrdialogs','--disable-gpu','--in-process-gpu','--disable-background-networking','--disable-component-update']});
  try{
    const page=context.pages()[0];
    await page.route('**/*',r=>r.request().url().startsWith('file:')?r.continue():r.abort());
    const masters={};
    for(const {id,path:file} of sheet.masters)masters[id]=read(path.join(source,file));
    const art=sheet.originals.images.map(a=>{
      const file=path.join(source,a.path);
      if(hash(fs.readFileSync(file))!==a.sha256)throw Error('Artwork differs from approved source '+a.id);
      return {id:a.id,img:png(file)};
    });
    const parts=await page.evaluate(async ({masters,art,layers})=>{
      const result=[];
      const raster=async (id,url,w,h)=>{
        const image=new Image();
        image.src=url;
        await image.decode();
        const canvas=document.createElement('canvas');
        canvas.width=w;canvas.height=h;
        const ctx=canvas.getContext('2d');
        ctx.imageSmoothingQuality='high';
        ctx.drawImage(image,0,0,w,h);
        const data=ctx.getImageData(0,0,w,h).data;
        if(!data.some((v,i)=>i%4===3&&v>70))throw Error('Empty layer '+id);
        result.push([id,w,h,canvas.toDataURL().split(',')[1]]);
      };
      for(const {id,img} of art){
        const i=new Image();i.src=img;await i.decode();
        // The eye and moth are also tiny HUD ornaments. Downsample the same original
        // separately so the 34px badge doesn't sample the fine edges of a 512px card.
        const badge={Gaze:104,Evolution:60}[id];
        const draw=(key,size)=>{
          const scale=Math.min(1,size/Math.max(i.width,i.height));
          return raster(key,img,Math.round(i.width*scale),Math.round(i.height*scale));
        };
        await draw(id,badge||(id.endsWith('Frame')?1200:id==='Pilgrimage'?1600:512));
        if(badge)await draw(id+'Illustration',512);
      }
      for(const [id,key,sub,x,y,w,h,m=2] of layers){
        const doc=new DOMParser().parseFromString(masters[key],'image/svg+xml');
        const svg=doc.documentElement,part=doc.getElementById(sub);
        if(!part)throw Error('Unknown group '+sub);
        // Detach the group from definitions before replacing the children. Preserve shared vector references.
        part.remove();
        part.removeAttribute('transform');
        if(id==='Forecast')part.querySelectorAll('#ConfirmShock').forEach(node=>node.remove());
        svg.replaceChildren(svg.querySelector('defs'),part);
        svg.querySelectorAll('image,text').forEach(n=>n.remove());
        svg.setAttribute('viewBox',[x,y,w,h].join(' '));
        svg.setAttribute('width',w*m);svg.setAttribute('height',h*m);
        await raster(id,'data:image/svg+xml;charset=utf-8,'+encodeURIComponent(new XMLSerializer().serializeToString(svg)),w*m,h*m);
      }
      return result;
    },{masters,art,layers});
    const files=[];
    for(const [id,width,height,base64] of parts) {
      const bytes=Buffer.from(base64,'base64');
      write(path.join(output,id+'.png'),bytes);
      files.push({id,width,height,sha256:hash(bytes)});
    }
    const layouts=sheet.masters.map(p=>({id:p.id,sha256:hash(Buffer.from(masters[p.id].replace(/\r\n/g,'\n')))}));
    write(path.join(source,'Sprites.json'),Buffer.from(JSON.stringify({owner:'Terrias',family:'EndlessAbyss',pixelsPerUnit:200,layouts,files},null,2)+'\n'));
    // A host image is local preview material only. Absence of a personal screenshot never blocks prefab creation.
    if(process.argv.includes('--stage')) {
      await page.goto(pathToFileURL(path.join(review,'Gallery.html')).href);
      await page.evaluate(()=>document.body.classList.add('export'));
      await page.locator('#HostStage').waitFor();
      await page.addStyleTag({content:'#AbyssMap, #AbyssShock, #mapHits, #shockHits { display:none!important }'});
      await page.screenshot({path:path.join(review,'Stage.png')});
    }
    console.log('EndlessAbyss sprites:',files.length,'in',output);
  }finally{await context.close()}
}
run().catch(error=>{console.error(error);process.exitCode=1});
