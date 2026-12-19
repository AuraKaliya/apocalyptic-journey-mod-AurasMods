// An optional tracked motion plate. Never replaces the main shot or its publication record.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {once}=require('node:events')
const {spawn,spawnSync}=require('node:child_process')
const {createCanvas}=require('@napi-rs/canvas')
const {load,take,work,reports,output,fileHash}=require('./Plan.cjs')
const {draw}=require('./Render.cjs')
const dir=path.join(reports,'H3/Detail')
const file=path.join(dir,'Amilia.mp4')
const track=JSON.parse(fs.readFileSync(path.join(dir,'Track.json'),'utf8'))
assert.equal(fileHash(file),track.sha256,'Recheck prism anchors for this new take.')
const ff=process.env.FFMPEG||'ffmpeg'
const [w,h]=track.size
const bytes=w*h*4
const frames=spawnSync(ff,['-v','error','-i',file,'-an','-pix_fmt','rgba','-f','rawvideo','-'],{maxBuffer:bytes*74})
assert.equal(frames.status,0)
assert.equal(frames.stdout.length,bytes*73)
function focus(frame){
  const j=track.curve.findIndex(row=>row[0]>=frame)
  assert(j>=0)
  const [e,x,y]=track.curve[j]
  if(j===0)return [x/w,y/h]
  const [b,x0,y0]=track.curve[j-1]
  const u=(frame-b)/(e-b)
  return [(x0+(x-x0)*u)/w,(y0+(y-y0)*u)/h]
}
async function main(){
  const shot=load().find(s=>s.id==='Amilia')
  const cut=take(shot,{subject:shot.subject,confirmed:true,actor:'take',beneficiary:'take',
    operation:'one',completedOperation:'one',evidence:shot.input.receipt,origin:shot.slot})
  const canvas=createCanvas(1280,720),background=createCanvas(w,h)
  const ctx=background.getContext('2d'), data=ctx.createImageData(w,h)
  const temp=path.join(work,'AmiliaH3.partial.mp4')
  const pipe=spawn(ff,['-v','error','-y','-f','rawvideo','-pix_fmt','rgba','-s','1280x720',
    '-framerate','30','-i','-','-an','-c:v','libx264','-crf','14','-pix_fmt','yuv420p','-movflags','+faststart',temp],
    {stdio:['pipe','ignore','inherit']})
  const done=once(pipe,'close')
  let poster
  try{
    for(let i=0;i<72;i++){
      const j=Math.round(i*72/71)
      data.data.set(frames.stdout.subarray(bytes*j,bytes*(j+1)))
      ctx.putImageData(data,0,0)
      shot.focus[0]=focus(j)
      draw(canvas,shot,i/30,{background},cut)
      if(i===shot.poster)poster=canvas.toBuffer('image/png')
      if(!pipe.stdin.write(Buffer.from(canvas.data())))await once(pipe.stdin,'drain')
    }
  }finally{pipe.stdin.end()}
  assert.equal((await done)[0],0)
  fs.renameSync(temp,path.join(output,'AmiliaH3.mp4'))
  fs.writeFileSync(path.join(output,'AmiliaH3.png'),poster)
  console.log('AmiliaH3',fileHash(path.join(output,'AmiliaH3.mp4')))
}
main().catch(err=>{console.error(err);process.exitCode=1})
