const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const assert=require('node:assert/strict')
const {execFileSync}=require('node:child_process')
const {compose,name,write}=require('./Compose.cjs')
const {movie}=require('./Reel.cjs')
const {actions,modelHash,psdHash}=require('./Wuna.json')
const [task,dir,encoder]=process.argv.slice(2)
const file=rel=>path.join(dir,rel)
const hash=p=>crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex')
const sources=['Studio.kt','PoseRig.kt','Timeline.kt','Frames.kt','Wuna.json','Effects.cjs','Compose.cjs','Review.html','Reel.cjs','Review.cjs','Build.ps1']
const expected=['index.html','Wuna.png','Board.png','Wuna.mp4','model/Wuna.psd2live','Meshes.csv','Bounds.csv','Anchors.csv']
function manifest(){
  return {reviewOnly:true,baseModel:modelHash,basePsd:psdHash,
    tools:Object.fromEntries(sources.map(k=>[k,hash(path.join(__dirname,k))])),
    files:Object.fromEntries(expected.map(k=>[k,hash(file(k))]))}
}
async function validate(){
  const all=[]
  for(const s of actions){
    const folder='sprites/'+s.state
    const config=folder+'/config.json'
    const data=JSON.parse(fs.readFileSync(file(config)))
    assert.equal(data.isLoop,s.state==='Idle')
    assert.equal(data.AnimationPerFrame,s.step/60)
    assert.equal(data.Direction,'Right')
    assert.equal(fs.readdirSync(file(folder)).length,s.frames+1)
    expected.push(config)
    if(s.state!=='Idle')expected.push('sheets/'+s.state+'.png')
    for(let i=0;i<s.frames;i++){
      const n=name(s,i)
      const raw='raw/'+s.state+'/'+i+'.png'
      const part='body/'+n,final='sprites/'+n
      const extra=(s.state==='Idle'?'compact/':'effects/')+n
      expected.push(raw,part,final,extra)
      const [a,b,f]=await Promise.all([part,extra,final].map(p=>loadImage(file(p))))
      assert(a.width===384&&a.height===384&&f.width===384&&f.height===384)
      const cn=createCanvas(384,384).getContext('2d')
      if(s.state==='Idle'){
        assert.equal(hash(file(part)),hash(file(final)))
        assert.equal(b.width,256);assert.equal(b.height,256)
        cn.drawImage(b,64,64)
      }else{
        assert.equal(b.width,384);assert.equal(b.height,384)
        cn.drawImage(a,0,0)
        const bare=cn.getImageData(0,0,384,384).data
        cn.drawImage(b,0,0)
        const lit=cn.getImageData(0,0,384,384).data
        let changed=0
        for(let j=0;j<lit.length;j+=4) {
          if(Math.abs(lit[j+3]-bare[j+3])>8 || lit[j+3]>48 && Math.abs(lit[j+1]-bare[j+1])>12)changed++
        }
        assert(changed>=10,'No visible effect '+n)
      }
      const actual=cn.getImageData(0,0,384,384).data
      cn.clearRect(0,0,384,384);cn.drawImage(f,0,0)
      const combined=cn.getImageData(0,0,384,384).data
      // An 8-bit straight-alpha PNG round trip can quantise nearly transparent RGB.
      for(let j=0;j<actual.length;j+=4){
        const alpha=combined[j+3],weight=actual[j+3]
        if(Math.abs(alpha-weight)>1||Math.abs(actual[j]*weight-combined[j]*alpha)>510||
           Math.abs(actual[j+1]*weight-combined[j+1]*alpha)>510||Math.abs(actual[j+2]*weight-combined[j+2]*alpha)>510)
            throw new Error('Layer mismatch '+n+' pixel '+j/4)
      }
      all.push(n)
    }
  }
  const probe=path.join(path.dirname(encoder),'ffprobe.exe')
  const media=JSON.parse(execFileSync(probe,['-v','error','-show_entries','stream=width,height,r_frame_rate,nb_frames','-of','json',file('Wuna.mp4')],{windowsHide:true}))
  const film=media.streams[0]
  assert.equal(film.nb_frames,'1200');assert.equal(film.r_frame_rate,'60/1')
  assert.equal(film.width,1536);assert.equal(film.height,864)
  const report=manifest()
  if(task==='Verify')assert.deepEqual(report,JSON.parse(fs.readFileSync(file('Review.json'))))
  else write(file('Review.json'),JSON.stringify(report,null,2)+'\n')
  console.log('Verified '+all.length+' sprite composites, '+expected.length+' files, 20 s / 60 FPS')
}
async function main(){
  assert(['Draft','Create','Render','Verify'].includes(task),'Unknown task')
  if(task!=='Verify'){
    await compose(dir)
    const data=actions.map(({state,step,frames,pose,cue})=>({state,step,frames,pose,cue}))
    write(file('index.html'),fs.readFileSync(path.join(__dirname,'Review.html'),'utf8').replace('/*PLAN*/',JSON.stringify(data)))
    await movie(dir,encoder)
  }
  await validate()
}
main().catch(e=>{console.error(e);process.exitCode=1})
