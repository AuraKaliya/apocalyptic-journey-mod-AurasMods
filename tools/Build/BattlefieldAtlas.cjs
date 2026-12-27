// Offline export from the approved battlefield master. Run from the repository root with Playwright on NODE_PATH.
const fs=require('node:fs'),path=require('node:path'),{pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
const base=path.resolve('src/resource/Terrias/GUI/Masters/Battlefields');
const dest=path.resolve('src/resource/Terrias/Resources/Media/Scenery');
const review=path.resolve('build/gui/Battlefields');
async function exportSheet() {
  fs.mkdirSync(review,{recursive:true});
  const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_PATH||'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args:['--allow-file-access-from-files','--disable-background-networking']});
  try {
    const p=await browser.newPage();
    await p.goto(pathToFileURL(path.join(base,'Gallery.html')).href);
    await p.waitForFunction(()=>document.getElementById('loading').hidden);
    const data=await p.evaluate(async()=>{
      const encode=c=>c.toDataURL('image/png').split(',')[1];
      // 1600x1440, top-left origin. Keep 4px between the platform and the nine 176px stack cells.
      const atlas=sheet(1600,1440);
      atlas.drawImage(art.near,-68,4,1692,952); // Clip the overscan before packing the bridge.
      atlas.clearRect(0,900,1600,540);
      atlas.drawImage(picture(0,0,'mid'),0,540,1600,360,0,900,1600,360);
      seams.forEach(([x],i)=>atlas.drawImage(fracture(i+1,i),x-88,540,176,176,i*176,1264,176,176));
      const result={sky:encode(picture(0,1,'far')),layers:encode(atlas.canvas),badge:encode(glyph(0)),garden:encode(glyph(1)),moon:encode(glyph(2)),centers:seams.map(x=>x[0])};
      // Water scenes share their native contact line with the independent pool below it.
      async function extra(file){
        const im=new Image();im.src=file;await im.decode();return im;
      }
      const foliage=await extra('SamsaraGarden/Boughs.png'),masonry=await extra('MoonDomain/Spolia.png');
      function water(source,contact,isGarden){
        const distance=sheet(1600,557),layout=sheet(1600,1440);
        distance.drawImage(source,0,0,source.width,contact*557/555,0,0,1600,557);
        const start=contact-contact*15/555;
        layout.drawImage(source,0,start,source.width,source.height-start,0,900,1600,360);
        if(isGarden){
          layout.save();layout.beginPath();layout.rect(0,0,1600,900);layout.clip();
          layout.drawImage(foliage,-10,-5,1620,916);layout.restore();
          for(let i=0;i<3;i++)layout.drawImage(art.bloom,724*i,0,724,724,i*176,1264,176,176);
        }else{
          const side=masonry.width/2;
          if(masonry.height!==masonry.width)throw Error('Square stone sheet expected');
          for(let i=0;i<4;i++)layout.drawImage(masonry,i%2*side,Math.floor(i/2)*side,side,side,400*i+2,2,396,396);
        }
        return [encode(distance.canvas),encode(layout.canvas)];
      }
      [result.gate,result.pool]=water(art.grove,580,true);
      [result.night,result.mirror]=water(art.lake,590,false);
      result.sources=[foliage.width,foliage.height,masonry.width,masonry.height];
      if(haveShot){
        const hud=sheet();controls(hud);
        result.hud=encode(hud.canvas);
        hud.clearRect(0,0,527,239);
        result.team=encode(hud.canvas);
      }
      return result;
    });
    const save=(folder,name,key)=>fs.writeFileSync(path.join(folder,name+'.png'),Buffer.from(data[key],'base64'));
    if(!process.argv.includes('--review-only')){
      save(dest,'scorching_canopy','sky');save(dest,'CanopyLayers','layers');save(dest,'CanopyEmblem','badge');
      save(dest,'GardenEmblem','garden');save(dest,'MoonEmblem','moon');
      console.log('Transparent sources',data.sources);
      save(dest,'samsara_garden','gate');save(dest,'GardenLayers','pool');
      save(dest,'moon_domain','night');save(dest,'MoonLayers','mirror');
      console.log('Ground row 555. Mark centers',data.centers);
    }
    if(data.hud){save(review,'BattleHud','hud');save(review,'TeamHud','team');}
    else console.log('No local player capture, skipping the optional HUD overlay.');
  }finally{await browser.close();}
}
exportSheet().catch(error=>{console.error(error);process.exitCode=1});
