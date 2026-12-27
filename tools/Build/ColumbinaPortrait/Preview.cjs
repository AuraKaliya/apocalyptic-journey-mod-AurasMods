'use strict'
// Review the PNGs and transition stream as shipped. The timed sequence is
// scripted for review. Trace.ps1 samples the packaged playback and decoder.
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const {createCanvas,loadImage,ImageData,GlobalFonts}=require('@napi-rs/canvas')
const {spawn}=require('node:child_process')
const {once}=require('node:events')
const repo=path.resolve(__dirname,'../../..')
const dir=path.join(repo,'src/resource/Terrias/Resources/Characters/Columbina/Skins/MoonTide')
const project=path.join(repo,'相关资源工程/live2D制作/Columbina-Adventure')
const out=path.join(project,'preview')
fs.mkdirSync(out,{recursive:true})
GlobalFonts.registerFromPath('C:/Windows/Fonts/msyh.ttc','ReviewSans')
GlobalFonts.registerFromPath('C:/Windows/Fonts/simsun.ttc','ReviewSong')
const data=require('node:zlib').inflateRawSync(fs.readFileSync(path.join(dir,'Ripples/Idle.bytes')))
let p=0
function int(){const n=data.readUInt32LE(p);p+=4;return n}
assert.deepEqual([int(),int(),int(),int(),int()],[0x32414652,384,384,72,20])
const tiles=int(),cells=int(),atlas=p,pointers=atlas+cells*64,indices=pointers+tiles*64
assert.equal(indices+72*20*24*24*2,data.length)
function ripple(i,j,hash){
  const pixels=Buffer.alloc(384*384*4)
  let pos=indices+(i*20+j-1)*24*24*2
  for(let y=0;y<384;y+=16)for(let x=0;x<384;x+=16){
    const id=data.readUInt16LE(pos);pos+=2
    if(!id)continue
    assert.ok(id<=tiles)
    let pointer=pointers+(id-1)*64
    for(let dy=0;dy<16;dy+=4)for(let dx=0;dx<16;dx+=4){
      const cell=data.readUInt32LE(pointer);pointer+=4
      if(!cell)continue
      assert.ok(cell<=cells)
      let offset=atlas+(cell-1)*64
      for(let k=0;k<4;k++){
        pixels.set(data.subarray(offset,offset+16),4*((y+dy+k)*384+x+dx))
        offset+=16
      }
    }
  }
  if(hash)assert.equal(require('node:crypto').createHash('sha256').update(pixels).digest('hex'),hash)
  const frame=createCanvas(384,384),rgba=new Uint8ClampedArray(pixels.length)
  for(let y=0;y<384;y++)rgba.set(pixels.subarray((383-y)*1536,(384-y)*1536),y*1536)
  frame.getContext('2d').putImageData(new ImageData(rgba,384,384),0,0)
  return frame
}

function label(g,s,x,y,size,title=false){
  g.fillStyle=title?'#d6faff':'#e2e9ff'
  g.font=size+(title?'px ReviewSong':'px ReviewSans')
  g.textAlign='center'
  g.fillText(s,x,y)
}
function line(g,x,y,r){
  const glow=g.createLinearGradient(x-r,y,x+r,y)
  glow.addColorStop(0,'#cddaf300');glow.addColorStop(.5,'#98e8ffd6');glow.addColorStop(1,'#cddaf300')
  g.fillStyle=glow;g.fillRect(x-r,y,r*2,1)
  g.beginPath();g.moveTo(x,y-5);g.lineTo(x+4,y);g.lineTo(x,y+6)
  g.lineTo(x-4,y);g.closePath();g.fill()
}
function surface(width,height,centres,ground){
  const board=createCanvas(width,height),g=board.getContext('2d')
  const sky=g.createLinearGradient(0,0,0,height)
  sky.addColorStop(0,'#101530');sky.addColorStop(.6,'#233555')
  sky.addColorStop(ground/height,'#355477');sky.addColorStop(1,'#151b37')
  g.fillStyle=sky;g.fillRect(0,0,width,height)
  for(let i=0;i<155;i++){
    const x=(i*71177%32749)/32749*width,y=(i*1597%2269)/2269*ground
    g.fillStyle=i%2?'#96c2f873':'#c1d8fc4f'
    g.beginPath();g.arc(x,y,(i%6)/5+.35,0,2*Math.PI);g.fill()
  }
  for(const x of centres){
    g.save();g.translate(x,ground);g.scale(1,.097)
    const shadow=g.createRadialGradient(0,0,0,0,0,163)
    shadow.addColorStop(0,'#0b13249f');shadow.addColorStop(1,'#0b132400')
    g.fillStyle=shadow;g.fillRect(-165,-165,330,330);g.restore()
    line(g,x,ground+31,144)
  }
  return board
}
const number=i=>String(i).padStart(3,'0')
const read=file=>loadImage(fs.readFileSync(file))
function readPose(name){
  const image=fs.readFileSync(path.join(dir,name))
  const packaged=fs.readFileSync(path.join(repo,'dist',path.relative(path.join(repo,'src/resource'),dir),name))
  assert(image.equals(packaged),'Rebuild Terrias before previewing '+name)
  return loadImage(packaged)
}
const states=['待机','攻击','技能','防御','受击']
const layout=require('./Poses.json')
const poses=['Attack','Skill','Defend','Hit']

function save(board,id){fs.writeFileSync(path.join(out,id+'.png'),board.toBuffer('image/png'))}
function heading(g,text,x,y,size){
  label(g,text,x,y,size,true)
  line(g,x-401,y-13,160);line(g,x+401,y-13,160)
}
async function main(){
  const idle=await Promise.all(Array.from({length:72},(_,i)=>read(path.join(dir,'Idle',number(i+1)+'.png'))))
  const stills=await Promise.all(poses.map(s=>readPose(s+'.png')))
  const active=await Promise.all(poses.map(s=>readPose('Ripples/'+s+'.png')))
  const centres=[200,585,1010,1400,1800],scale=1.50,foot=505
  const comparison=createCanvas(2000,1232)
  for(const on of [false,true]){
    const sheet=surface(2000,616,centres,foot),g=sheet.getContext('2d')
    heading(g,on?'月归花海 · 引力涟漪':'哥伦比娅 · 月归花海',1000,52,38)
    for(const [i,x] of centres.entries()){
      const img=i?(on?active:stills)[i-1]:(on?ripple(0,20):idle[0])
      g.drawImage(img,x-192*scale,foot-313*scale,384*scale,384*scale)
      label(g,states[i],x,586,26)
    }
    save(sheet,on?'Resonance':'Actions')
    comparison.getContext('2d').drawImage(sheet,0,on?616:0)
  }
  save(comparison,'Comparison')
  const gestureCentres=[268,804,1340],gestures=createCanvas(1608,1320)
  for(const [row,images] of [stills,active].entries()){
    const board=surface(1608,660,gestureCentres,565),g=board.getContext('2d')
    heading(g,row?'月归花海 · 引力涟漪':'月归花海 · 常态',804,53,36)
    for(const [k,x] of gestureCentres.entries()){
      g.drawImage(images[k],x-384,565-626,768,768)
      label(g,layout[poses[k]].title,x,627,28)
    }
    gestures.getContext('2d').drawImage(board,0,row*660)
  }
  save(gestures,'Gestures')
  const originals=path.join(repo,'src/resource/Terrias/GUI/Masters/Columbina/MoonTide')
  const master=surface(2448,843,[298,916,1530,2160],726),mg=master.getContext('2d')
  heading(mg,'哥伦比娅 · 月归花海',1224,49,39)
  for(const [k,key] of poses.entries()){
    const png=require('pngjs').PNG.sync.read(fs.readFileSync(path.join(originals,key+'.png')))
    const sprite=createCanvas(png.width,png.height)
    sprite.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(png.data),png.width,png.height),0,0)
    const x=[298,916,1530,2160][k],{sole}=layout[key]
    mg.drawImage(sprite,x-627*.493,726-(sole+1)*.493,1254*.493,1254*.493)
    label(mg,layout[key].title,x,813,30)
  }
  save(master,'Poses')
  const {spawnSync}=require('node:child_process')
  const sampled=spawnSync('pwsh',['-NoProfile','-File',path.join(__dirname,'Trace.ps1')],{
    encoding:'utf8',windowsHide:true
  })
  if(sampled.status!==0)throw Error(sampled.stderr||sampled.error)
  const trace=JSON.parse(sampled.stdout)
  assert.equal(trace[0].frame,0)
  for(const {pose,step,hash} of trace)if(hash)ripple(pose,step,hash)
  console.log(trace.filter(t=>t.hash).length,'RGBA checks matched the packaged Core')
  const resolve=({pose,step})=>pose>=72?(step?active:stills)[pose-72]:step?ripple(pose,step):idle[pose]
  const keyframes=surface(1810,610,[187,546,905,1264,1623],502)
  const ctx=keyframes.getContext('2d')
  heading(ctx,'月归花海 · 引力涟漪',905,50,35)
  for(const [i,[time,text]] of [[0,'常态'],[48,'月饰亮起'],[69,'弯月泛光'],[122,'水纹展开'],[576,'涟漪消退']].entries()){
    const sample=trace.findLast(row=>row.frame<=time)
    ctx.drawImage(resolve(sample),187+i*359-192*1.51,502-313*1.51,384*1.51,384*1.51)
    label(ctx,text,187+i*359,582,23)
  }
  save(keyframes,'Tide')
  if(process.argv.includes('--stills'))return
  const video=(size,file)=>{
    const ff=spawn(process.argv[2]||'D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe',[
      '-v','error','-y','-f','rawvideo','-pix_fmt','rgba','-s',size,'-r','60','-i','-',
      '-an','-c:v','libx264','-threads','4','-preset','veryfast','-crf','15','-pix_fmt','yuv420p',
      '-movflags','+faststart',path.join(out,file)],{stdio:['pipe','ignore','inherit'],windowsHide:true})
    return {pipe:ff.stdin,exit:once(ff,'close')}
  }
  const pair=video('1440x900','Columbina-Adventure.mp4'),solo=video('960x960','Ripples.mp4')
  const board=surface(1440,900,[360,1080],782),title=board.getContext('2d')
  label(title,'哥伦比娅 · 月归花海',720,61,38,true)
  line(title,336,48,221);line(title,1104,48,221)
  label(title,'冒险待机   ·   每秒 60 帧原稿',360,864,23)
  const stage=createCanvas(1440,900),c=stage.getContext('2d')
  const sky=surface(960,960,[480],846),cover=sky.getContext('2d')
  label(cover,'月归花海 · 引力涟漪',480,58,36,true)
  line(cover,138,44,115);line(cover,822,44,115)
  const close=createCanvas(960,960),detail=close.getContext('2d')
  let index=0,source,caption
  try{
    for(let f=0;f<1080;f++){
      const full=await read(path.join(project,'build/Full',number(f%360)+'.png'))
      if(f<360){
        source=idle[Math.floor(f/5)]
        caption='地图待机   ·   每秒 12 帧'
      }else{
        if(trace[index]?.frame===f-360){
          const row=trace[index++],{pose,step,amount}=row
          source=resolve(row)
          const action=states[pose<72?0:pose-71]
          caption=action+'   ·   '+(step===20?'引力涟漪  ×  '+amount:amount?'涟漪升起':step?'涟漪消退':'常态')
        }
        detail.drawImage(sky,0,0)
        detail.drawImage(source,480-192*2.55,846-313*2.55,384*2.55,384*2.55)
        label(detail,caption,480,926,26)
        if(!solo.pipe.write(close.data()))await once(solo.pipe,'drain')
      }
      c.drawImage(board,0,0)
      c.drawImage(full,360-358.4,782-999*.70,716.8,716.8)
      c.drawImage(source,1080-432,782-313*2.25,864,864)
      label(c,caption,1080,864,23)
      if(!pair.pipe.write(stage.data()))await once(pair.pipe,'drain')
    }
    assert.equal(index,trace.length)
    console.log(index,'scripted pose and transition samples')
  }finally{
    for(const item of [pair,solo])item.pipe.end()
    for(const item of [pair,solo])assert.equal((await item.exit)[0],0)
  }
}
main().catch(e=>{console.error(e);process.exitCode=1})
