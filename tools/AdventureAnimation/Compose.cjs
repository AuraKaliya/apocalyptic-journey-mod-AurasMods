const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const {paint}=require('./Effects.cjs')
const {actions}=require('./Wuna.json')
const pad=n=>String(n+1).padStart(4,'0')
const name=(shot,i)=>shot.state+'/frame_'+pad(i)+'.png'
function write(file,data){
  fs.mkdirSync(path.dirname(file),{recursive:true})
  fs.writeFileSync(file,data)
}
function bounds(c,limit){
  const {width:w,height:h}=c.canvas
  const data=c.getImageData(0,0,w,h).data
  let l=w,r=0,t=h,b=0
  for(let y=0;y<h;y++)for(let x=0;x<w;x++){
    if(data[(y*w+x)*4+3]<=limit)continue
    l=Math.min(x,l);r=Math.max(x,r);t=Math.min(y,t);b=Math.max(y,b)
  }
  return [l,t,r,b]
}
function shade(c,w,h){
  const bg=c.createLinearGradient(0,0,0,h)
  bg.addColorStop(0,'#121624')
  bg.addColorStop(1,'#262233')
  c.fillStyle=bg;c.fillRect(0,0,w,h)
}
function title(c,text,x,y,size,colour='#eedcb7',face='Microsoft YaHei'){
  c.fillStyle=colour;c.font=size+'px "'+face+'"';c.fillText(text,x,y)
}
function row(stage,shot,frames){
  const board=createCanvas(4*384,Math.ceil(frames.length/4)*356+80)
  const c=board.getContext('2d')
  shade(c,board.width,board.height)
  title(c,'乌娜   /   '+shot.cue,36,51,27)
  title(c,shot.state.toUpperCase()+'      '+frames.length+' FRAMES',1060,51,20,'#e3bf80','Georgia')
  for(let n=0;n<frames.length;n++){
    const x=n%4*384,y=80+Math.floor(n/4)*356
    c.fillStyle='#ffedb41a';c.fillRect(x+15,y+287,354,1)
    c.drawImage(frames[n],x,y-26)
    title(c,pad(n)+'   /   '+Math.round(n*shot.step/60*1000)+' ms',x+123,y+328,18,'#cab594','Georgia')
  }
  write(path.join(stage,'sheets',shot.state+'.png'),board.toBuffer('image/png'))
}
async function compose(dir){
  const anchors=new Map(fs.readFileSync(path.join(dir,'Anchors.csv'),'utf8').trim().split(/\r?\n/).slice(1).map(line=>{
    const [state,i,...xy]=line.split(',')
    return [state+'/'+i,xy.map(Number)]
  }))
  const coverage=['state,frame,bodyLeft,bodyTop,bodyRight,bodyBottom,effectLeft,effectTop,effectRight,effectBottom']
  const picks=[]
  for(const shot of actions){
    const frames=[]
    for(let i=0;i<shot.frames;i++){
      const sprite=name(shot,i)
      const raw=await loadImage(path.join(dir,'body',sprite))
      assert.equal(raw.width,384);assert.equal(raw.height,384)
      const actor=createCanvas(384,384),c=actor.getContext('2d')
      c.drawImage(raw,0,0)
      const body=bounds(c,25)
      if(shot.state==='Idle'){
        const compact=createCanvas(256,256)
        compact.getContext('2d').drawImage(actor,-64,-64)
        write(path.join(dir,'compact',sprite),compact.toBuffer('image/png'))
      }else{
        const fx=createCanvas(384,384),g=fx.getContext('2d')
        g.translate(64,64);g.scale(.25,.25)
        paint(g,shot.state,i,anchors.get(shot.state+'/'+i))
        write(path.join(dir,'effects',sprite),fx.toBuffer('image/png'))
        c.drawImage(fx,0,0)
      }
      const full=bounds(c,0)
      coverage.push([shot.state,i+1,...body,...full].join(','))
      assert(Math.min(full[0],full[1],383-full[2],383-full[3])>=2,'Edge clipped '+sprite)
      assert.equal(body[3],312,'Unexpected ground for '+sprite)
      write(path.join(dir,'sprites',sprite),shot.state==='Idle'?fs.readFileSync(path.join(dir,'body',sprite)):actor.toBuffer('image/png'))
      if(i===shot.pose-1)picks.push(actor)
      if(shot.state!=='Idle'||i%9===0)frames.push(actor)
    }
    if(shot.state!=='Idle')row(dir,shot,frames)
    write(path.join(dir,'sprites',shot.state,'config.json'),JSON.stringify({AnimationPerFrame:shot.step/60,isLoop:shot.state==='Idle',Direction:'Right',YOffset:0},null,2)+'\n')
  }
  write(path.join(dir,'Bounds.csv'),coverage.join('\n')+'\n')
  const board=createCanvas(1600,512)
  const c=board.getContext('2d')
  shade(c,1600,512)
  title(c,'乌娜   /   冒险动作',44,56,32)
  title(c,'WUNA      /      THE SOLAR LOTUS                                    MOTION STUDY     01',838,54,16,'#dabe8e','Georgia')
  c.fillStyle='#b6915655';c.fillRect(44,85,1512,1)
  for(const [i,shot] of actions.entries()){
    c.save();c.translate(160+320*i,251)
    c.fillStyle='#ffdfb013';c.fillRect(-160,140,320,.8)
    c.fillStyle='#09091099';c.beginPath();c.ellipse(0,124,85,8,0,0,Math.PI*2);c.fill()
    c.drawImage(picks[i],-192,-189)
    c.textAlign='center'
    title(c,shot.cue,0,182,20)
    title(c,shot.state.toUpperCase()+'    /    '+String(shot.frames).padStart(2,'0'),0,215,14,'#bda897','Georgia')
    c.restore()
  }
  write(path.join(dir,'Wuna.png'),board.toBuffer('image/png'))
}
module.exports={compose,name,write,shade,title}
if(require.main===module)compose(process.argv[2]).catch(err=>{console.error(err);process.exitCode=1})
