'use strict'
// Offline review of the *published* files including independent reverse and
// seek. This never renders from the authoring model or the crown vector paths.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {createCanvas,loadImage,ImageData}=require('@napi-rs/canvas')
const {spawn}=require('node:child_process')
const {once}=require('node:events')
const root=path.resolve(__dirname,'../../../..')
const dir=path.join(root,'src/resource/Terrias/Resources/Characters/Wuna/Skins/WhiteSun')
const out=path.join(root,'build/WunaPortrait/Crown')
fs.mkdirSync(out,{recursive:true})
const data=require('node:zlib').inflateRawSync(fs.readFileSync(path.join(dir,'Crown/Idle.bytes')))
assert.equal(data.toString('ascii',0,4),'RFA1')
let pos=4
function next(){pos+=4;return data.readUInt32LE(pos-4)}
const w=next(),h=next(),count=next(),steps=next()
assert.deepEqual([w,h,count,steps],[384,384,72,32])
const states=['Attack','Skill','Defend','Hit']
const frames=Array.from({length:count},()=>Array.from({length:steps+1},()=>{
  const length=next(),start=pos;pos+=length;return data.subarray(start,pos)
}))
assert.equal(pos,data.length)
function read(i,j){
  const pixels=Buffer.alloc(w*h*4)
  for(const patch of [frames[i][0],frames[i][j]]){
    for(let k=0;k<patch.length;){
      const p=patch.readUInt32LE(k),size=patch.readUInt32LE(k+4)
      patch.copy(pixels,p,k+8,k+8+size);k+=size+8
    }
  }
  return pixels
}
const sprite=createCanvas(w,h)
function image(i,j){
  const bytes=read(i,j),rgba=new Uint8ClampedArray(bytes.length)
  for(let y=0;y<h;y++)rgba.set(bytes.subarray((h-1-y)*w*4,(h-y)*w*4),y*w*4)
  sprite.getContext('2d').putImageData(new ImageData(rgba,w,h),0,0)
  return sprite
}
function surface(width,height){
  const screen=createCanvas(width,height),c=screen.getContext('2d')
  const back=c.createRadialGradient(width*.5,height*.42,0,width*.5,height*.42,Math.max(height,width)*.72)
  back.addColorStop(0,'#585664');back.addColorStop(1,'#2c3141')
  c.fillStyle=back;c.fillRect(0,0,width,height)
  return screen
}
async function main(){
  const idle=await Promise.all(frames.map((_,i)=>loadImage(path.join(dir,'Idle',String(i+1).padStart(3,'0')+'.png'))))
  const poses=await Promise.all(states.map(s=>loadImage(path.join(dir,'Crown',s+'.png'))))
  const sheet=surface(1280,668),ctx=sheet.getContext('2d')
  for(let i=0;i<4;i++){
    ctx.drawImage(await loadImage(path.join(dir,states[i]+'.png')),320*i-80,-69,480,480)
    ctx.drawImage(poses[i],320*i-80,265,480,480)
  }
  fs.writeFileSync(path.join(out,'Comparison.png'),sheet.toBuffer('image/png'))
  const story=surface(1440,780),show=story.getContext('2d')
  for(const [i,j] of [0,6,14,22,27,32,32,0].entries()){
    const k=i*3
    show.drawImage(j?image(k,j):idle[k],360*(i%4)-108,390*Math.floor(i/4)-90,576,576)
  }
  fs.writeFileSync(path.join(out,'Transition.png'),story.toBuffer('image/png'))
  console.log('Idle 48, step 32',require('node:crypto').createHash('sha256').update(read(47,32)).digest('hex'))
  const ff=spawn(process.argv[2]||'D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe',[
    '-v','error','-y','-f','rawvideo','-pix_fmt','rgba','-s','840x864','-r','60','-i','-',
    '-an','-c:v','libx264','-threads','4','-preset','veryfast','-crf','15','-pix_fmt','yuv420p',
    '-movflags','+faststart',path.join(out,'WhiteSun.mp4')],{stdio:['pipe','ignore','inherit'],windowsHide:true})
  const exit=once(ff,'close')
  const stage=createCanvas(840,864),c=stage.getContext('2d'),background=surface(840,864)
  for(let i=0;i<15*60;i++){
    const t=i/60,k=Math.floor(i/5)%count,pose=states.findIndex((_,n)=>t>=8.45+n*1.1&&t<9.25+n*1.1)
    const j=Math.round(steps*Math.min(1,Math.max(0,Math.min((t-1)/1.32,(13.83-t)/.83))))
    c.drawImage(background,0,0)
    c.drawImage(pose>=0?poses[pose]:j?image(k,j):idle[k],-156,-135,1152,1152)
    if(!ff.stdin.write(stage.data()))await once(ff.stdin,'drain')
  }
  ff.stdin.end()
  assert.equal((await exit)[0],0)
}
main().catch(e=>{console.error(e);process.exitCode=1})
