const fs=require('node:fs'),path=require('node:path')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const {spawn}=require('node:child_process')
const {once}=require('node:events')
const {name,title}=require('./Compose.cjs')
const {paint}=require('./Effects.cjs')
const {actions}=require('./Wuna.json')
const W=1536,H=864
function stage(){
  const bg=createCanvas(W,H), c=bg.getContext('2d')
  const colours=['#0b0d1e','#232a48','#61415a','#e48b51','#5c3e4d','#292238','#110f19']
  const sky=c.createLinearGradient(0,0,0,H)
  colours.forEach((v,i)=>sky.addColorStop([0,.34,.57,.72,.77,.85,1][i],v))
  c.fillStyle=sky;c.fillRect(0,0,W,H)
  let seed=92345
  const random=()=>((seed=(Math.imul(1664525,seed)+1013904223)>>>0)/4294967296)
  for(let i=0;i<360;i++){
    const x=random()*1024,y=random()*480,r=random()*1.6
    c.fillStyle='rgba(255,231,182,'+(.15+random()*.6)+')'
    c.fillRect(x,y,r,r)
  }
  for(let z=0;z<3;z++){
    c.fillStyle=['#795467','#47364d','#292337'][z]
    c.beginPath();c.moveTo(0,690)
    for(let x=0;x<=1100;x+=15)c.lineTo(x,544+z*39+54*Math.sin(x*.006-1.5)+28*Math.sin(x*.016+z)+random()*18)
    c.lineTo(1100,690);c.fill()
  }
  c.fillStyle='#171427'
  for(const x of [52,93,184,205,828,919,963]){
    const w=13+random()*21,y=413+random()*158
    c.fillRect(x-w/2,y,w,280)
    c.beginPath();c.moveTo(x-w*.68,y);c.lineTo(x,y-68-random()*79);c.lineTo(x+w*.68,y);c.fill()
    for(let j=0;j<3;j++){
      c.fillStyle='#ffbe6159';c.fillRect(x-2,y+16+25*j,4,10);c.fillStyle='#171427'
    }
  }
  c.fillRect(0,656,1050,9)
  for(let x=0;x<1024;x+=34)c.fillRect(x,664,5,36)
  c.fillStyle='#191524';c.fillRect(0,694,1030,170)
  const centre=c.createRadialGradient(470,698,4,470,698,440)
  centre.addColorStop(0,'#ea9e693b');centre.addColorStop(1,'#e5955900')
  c.save();c.translate(0,698);c.scale(1,.086);c.translate(0,-698)
  c.fillStyle=centre;c.fillRect(0,258,990,880)
  for(let i=0;i<3;i++){
    c.strokeStyle='#ecb97555';c.lineWidth=i===1?5:2
    c.beginPath();c.arc(470,698,295+i*18,0,Math.PI*2);c.stroke()
  }
  c.restore()
  c.fillStyle='#07081488';c.beginPath();c.ellipse(470,700,168,11,0,0,Math.PI*2);c.fill()
  const fade=c.createLinearGradient(0,0,1000,0)
  fade.addColorStop(0,'#070714ae');fade.addColorStop(.2,'#07071400');fade.addColorStop(.72,'#07071400');fade.addColorStop(1,'#110f1c')
  c.fillStyle=fade;c.fillRect(0,0,1000,H)
  c.fillStyle='#110f1c';c.fillRect(1000,0,536,H)
  c.fillStyle='#232231';c.fillRect(1066,215,384,384)
  c.strokeStyle='#816547';c.lineWidth=1;c.strokeRect(1065.5,214.5,385,385)
  c.fillStyle='#ffcc822d';c.fillRect(1066,528,384,1)
  c.fillStyle='#aa875d66';c.fillRect(1000,48,1,756)
  title(c,'W U N A     /     A D V E N T U R E',56,63,20,'#eed9b3','Georgia')
  title(c,'乌娜',52,126,50,'#ffebc7','KaiTi')
  title(c,'冒险动作   /   离线审片',1064,82,25)
  title(c,'透明帧    384 × 384   ·   原尺寸',1066,631,18,'#cbbca8')
  return bg
}
async function movie(dir,encoder){
  const stageImage=stage(),screen=createCanvas(W,H),ctx=screen.getContext('2d')
  const frames=new Map()
  for(const s of actions){
    const list=[]
    for(let n=0;n<s.frames;n++){
      const small=await loadImage(path.join(dir,'sprites',name(s,n)))
      const big=await loadImage(path.join(dir,'raw',s.state,n+'.png'))
      list.push({small,big})
    }
    frames.set(s,list)
  }
  const anchors=new Map(fs.readFileSync(path.join(dir,'Anchors.csv'),'utf8').trim().split(/\r?\n/).slice(1).map(line=>{
    const [state,i,...xy]=line.split(',')
    return [state+'/'+i,xy.map(Number)]
  }))
  const ff=spawn(encoder,['-hide_banner','-loglevel','error','-y','-nostdin','-f','rawvideo','-pixel_format','rgba','-video_size',W+'x'+H,
    '-framerate','60','-i','pipe:0','-an','-c:v','libx264','-threads','6','-crf','15','-preset','veryfast','-pix_fmt','yuv420p','-movflags','+faststart',path.join(dir,'Wuna.mp4')],
    {windowsHide:true,stdio:['pipe','ignore','inherit']})
  const done=once(ff,'close')
  const idle=actions[0]
  try{
    for(const [idx,s] of actions.entries()){
      const length=idx===0?s.frames*s.step:210
      for(let t=0;t<length;t++){
        const slow=idx>0&&t>=87
        const elapsed=idx===0?t:slow?(t-99)/4:t-18
        const hold=idx===0?0:slow?2:13
        const active=elapsed>=0&&elapsed<s.frames*s.step+hold
        const current=active?s:idle
        const n=active?Math.min(s.frames-1,Math.floor(elapsed/s.step)):Math.floor((elapsed<0?elapsed:elapsed-s.frames*s.step-hold)/idle.step+idle.frames)%idle.frames
        const {small,big}=frames.get(current)[n]
        ctx.drawImage(stageImage,0,0)
        ctx.save()
        ctx.translate(470-512*.59,700-996*.59);ctx.scale(.59,.59)
        ctx.drawImage(big,0,0)
        if(current!==idle)paint(ctx,s.state,n,anchors.get(s.state+'/'+n))
        ctx.restore()
        ctx.drawImage(small,1066,215)
        title(ctx,'0'+(idx+1)+'   /   '+s.cue,1064,166,36,'#ffdda4','KaiTi')
        title(ctx,(active&&elapsed>=s.frames*s.step?'末帧定格':slow?'四分之一速':'原速')+(active?'   ·   '+(n+1)+' / '+s.frames:'   ·   衔接待机'),1066,701,24)
        title(ctx,s.frames+' 帧      '+(60/s.step)+' FPS      '+(s.frames*s.step/60).toFixed(2)+' 秒',1066,757,20,'#d8be94','Microsoft YaHei')
        for(let i=0;i<actions.length;i++){
          ctx.fillStyle=i===idx?'#ffd490':'#76657d'
          ctx.fillRect(54+182*i,784,165,2)
          title(ctx,actions[i].cue.split(' · ')[1],54+182*i,769,21,i===idx?'#ffdeae':'#c8b6c2')
        }
        ctx.fillStyle='#645375';ctx.fillRect(1066,784,384,2)
        ctx.fillStyle='#ffdc90';ctx.fillRect(1066,784,384*(t+1)/length,2)
        if(!ff.stdin.write(Buffer.from(screen.data())))await once(ff.stdin,'drain')
      }
    }
  }finally{ff.stdin.end()}
  const [status]=await done
  if(status!==0)throw new Error('FFmpeg '+status)
}
module.exports={movie}
if(require.main===module)movie(process.argv[2],process.argv[3]).catch(e=>{console.error(e);process.exitCode=1})
