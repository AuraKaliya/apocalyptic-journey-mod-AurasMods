'use strict'
// Review the PNGs and transition stream as shipped. The timed sequence is a
// scripted for review. Trace.ps1 samples the packaged playback and decoder.
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const {createCanvas,loadImage,ImageData,GlobalFonts}=require('@napi-rs/canvas')
const {spawn}=require('node:child_process')
const {once}=require('node:events')
const repo=path.resolve(__dirname,'../../..')
const dir=path.join(repo,'src/resource/Terrias/Resources/Characters/Loneer/Skins/Starlake')
const project=path.join(repo,'相关资源工程/live2D制作/Loneer-Adventure')
const out=path.join(project,'preview')
fs.mkdirSync(out,{recursive:true})
GlobalFonts.registerFromPath('C:/Windows/Fonts/msyh.ttc','ReviewSans')
GlobalFonts.registerFromPath('C:/Windows/Fonts/simsun.ttc','ReviewSong')
const data=require('node:zlib').inflateRawSync(fs.readFileSync(path.join(dir,'Clock.bytes')))
let p=0
function int(){const n=data.readUInt32LE(p);p+=4;return n}
assert.deepEqual([int(),int(),int(),int(),int()],[0x32414652,384,384,76,66])
const tiles=int(),cells=int(),atlas=p,pointers=atlas+cells*64,indices=pointers+tiles*64
assert.equal(indices+76*66*24*24*2,data.length)
function clock(i,j,hash){
  const pixels=Buffer.alloc(384*384*4)
  let pos=indices+(i*66+j-1)*24*24*2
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
  g.fillStyle=title?'#ffedc2':'#e4eaff'
  g.font=size+(title?'px ReviewSong':'px ReviewSans')
  g.textAlign='center'
  g.fillText(s,x,y)
}
function line(g,x,y,r){
  const glow=g.createLinearGradient(x-r,y,x+r,y)
  glow.addColorStop(0,'#cddaf300');glow.addColorStop(.5,'#f9d38bd6');glow.addColorStop(1,'#cddaf300')
  g.fillStyle=glow;g.fillRect(x-r,y,r*2,1)
  g.beginPath();g.moveTo(x,y-5);g.lineTo(x+4,y);g.lineTo(x,y+6)
  g.lineTo(x-4,y);g.closePath();g.fill()
}
function surface(width,height,centres,ground){
  const board=createCanvas(width,height),g=board.getContext('2d')
  const sky=g.createLinearGradient(0,0,0,height)
  sky.addColorStop(0,'#101a30');sky.addColorStop(.6,'#263650')
  sky.addColorStop(ground/height,'#354665');sky.addColorStop(1,'#131d33')
  g.fillStyle=sky;g.fillRect(0,0,width,height)
  for(let i=0;i<155;i++){
    const x=(i*71177%32749)/32749*width,y=(i*1597%2269)/2269*ground
    g.fillStyle=i%2?'#efd59273':'#c1d8fc4f'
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
const states=['待机','攻击','技能','防御','受击']
const poses=['Attack','Skill','Defend','Hit']
function clockSequence(trace){
  const board=createCanvas(1760,1092),g=board.getContext('2d')
  const samples=[[9,'怀表亮起'],[25,'星弧展开'],[42,'钟盘合拢'],[60,'开场 · 12 层'],
    [346,'倒数 · 1 层'],[369,'受击 · 归零绽放'],[402,'重置 · 11 层'],[460,'攻击 · 10 层']]
  const centres=[220,660,1100,1540]
  for(let row=0;row<2;row++){
    const sky=surface(1760,546,centres,448)
    g.drawImage(sky,0,546*row)
    for(let col=0;col<4;col++){
      const [time,title]=samples[row*4+col],x=centres[col],y=546*row
      const {pose,step,hash}=trace.findLast(s=>s.frame<=time)
      const ratio=1.27
      g.drawImage(clock(pose,step,hash),x-173*ratio,y+448-313*ratio,384*ratio,384*ratio)
      label(g,title,x,y+519,23)
    }
  }
  line(g,525,36,178);line(g,1235,36,178)
  label(g,'湖中晨星 · 奇迹时钟',880,50,33,true)
  fs.writeFileSync(path.join(out,'ClockMotion.png'),board.toBuffer('image/png'))
}
async function main(){
  const idle=await Promise.all(Array.from({length:72},(_,i)=>read(path.join(dir,'Idle',number(i+1)+'.png'))))
  const stills=await Promise.all(poses.map(s=>read(path.join(dir,s+'.png'))))
  const centres=[204,600,995,1390,1786],scale=1.65,foot=516
  const sheet=surface(1990,626,centres,foot),g=sheet.getContext('2d')
  label(g,'洛奈尔 · 湖中晨星',995,62,39,true)
  line(g,595,47,202);line(g,1395,47,202)
  for(const [i,x] of centres.entries()){
    g.drawImage(i?stills[i-1]:idle[0],x-192*scale,foot-313*scale,384*scale,384*scale)
    label(g,states[i],x,595,27)
  }
  fs.writeFileSync(path.join(out,'Actions.png'),sheet.toBuffer('image/png'))
  const wheel=surface(1990,626,centres,foot),b=wheel.getContext('2d')
  label(b,'湖中晨星 · 奇迹时钟',995,57,37,true)
  line(b,595,43,202);line(b,1395,43,202)
  const levels=[36,27,18,3,40],ratio=1.29
  for(const [i,x] of centres.entries()){
    b.drawImage(clock(i?71+i:0,levels[i]),x-173*ratio,foot-313*ratio,384*ratio,384*ratio)
    label(b,states[i]+'  ·  '+(i===4?'回填':levels[i]/3+' 层'),x,595,25)
  }
  fs.writeFileSync(path.join(out,'Clock.png'),wheel.toBuffer('image/png'))
  const focus=[383,1134,1885],draw=surface(2268,990,focus,863),d=draw.getContext('2d')
  label(d,'洛奈尔 · 湖中晨星',1134,70,44,true)
  line(d,548,55,278);line(d,1720,55,278)
  const originals=path.join(repo,'src/resource/Terrias/GUI/Masters/Loneer/Starlake')
  for(const [i,[name,sole,text]] of [['Attack',1080,'攻击'],['Defend',1195,'防御'],['Hit',1163,'受击']].entries()){
    const x=focus[i],master=createCanvas(1254,1254)
    const png=require('pngjs').PNG.sync.read(fs.readFileSync(path.join(originals,name+'.png')))
    master.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(png.data),png.width,png.height),0,0)
    d.drawImage(master,x-627*.625,863-(sole+1)*.625,1254*.625,1254*.625)
    label(d,text,x,952,35)
  }
  fs.writeFileSync(path.join(out,'Poses.png'),draw.toBuffer('image/png'))
  const {spawnSync}=require('node:child_process')
  const sampled=spawnSync('pwsh',['-NoProfile','-File',path.join(__dirname,'Trace.ps1')],{
    encoding:'utf8',windowsHide:true
  })
  if(sampled.status!==0)throw Error(sampled.stderr||sampled.error)
  const trace=JSON.parse(sampled.stdout)
  assert.equal(trace[0].frame,0)
  clockSequence(trace)
  if(process.argv.includes('--stills'))return
  const video=(size,file)=>{
    const ff=spawn(process.argv[2]||'D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe',[
      '-v','error','-y','-f','rawvideo','-pix_fmt','rgba','-s',size,'-r','60','-i','-',
      '-an','-c:v','libx264','-threads','4','-preset','veryfast','-crf','15','-pix_fmt','yuv420p',
      '-movflags','+faststart',path.join(out,file)],{stdio:['pipe','ignore','inherit'],windowsHide:true})
    return {pipe:ff.stdin,exit:once(ff,'close')}
  }
  const pair=video('1440x900','Loneer-Adventure.mp4'),solo=video('960x960','MiracleClock.mp4')
  const board=surface(1440,900,[360,1080],782),title=board.getContext('2d')
  label(title,'洛奈尔 · 湖中晨星',720,61,38,true)
  line(title,336,48,221);line(title,1104,48,221)
  label(title,'冒险待机   ·   60 帧原稿',360,864,23)
  const stage=createCanvas(1440,900),c=stage.getContext('2d')
  const sky=surface(960,960,[480],846),cover=sky.getContext('2d')
  label(cover,'湖中晨星 · 奇迹时钟',480,58,36,true)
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
          const {pose,step,level,hash}=trace[index++]
          source=clock(pose,step,hash)
          const action=states[pose<72?0:pose-71]
          caption=action+'   ·   '+(step>48?'星钟显现':step>36?'奇迹时钟重置':'奇迹时钟  '+level+' 层')
        }
        detail.drawImage(sky,0,0)
        detail.drawImage(source,480-173*2.55,846-313*2.55,384*2.55,384*2.55)
        label(detail,caption,480,926,26)
        if(!solo.pipe.write(close.data()))await once(solo.pipe,'drain')
      }
      c.drawImage(board,0,0)
      c.drawImage(full,360-384,782-988*.75,768,768)
      c.drawImage(source,1080-456,782-313*2.375,912,912)
      label(c,caption,1080,864,23)
      if(!pair.pipe.write(stage.data()))await once(pair.pipe,'drain')
    }
    assert.equal(index,trace.length)
    console.log(index,'pose and level samples match the packaged Core')
  }finally{
    for(const item of [pair,solo])item.pipe.end()
    for(const item of [pair,solo])assert.equal((await item.exit)[0],0)
  }
}
main().catch(e=>{console.error(e);process.exitCode=1})
