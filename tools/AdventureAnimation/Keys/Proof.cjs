// Draw an exposure sheet from complete cels. Originals are always read-only.
// Scale the whole drawing uniformly, then place its rear contact on the guide.
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const {spawnSync}=require('node:child_process')
const root=path.resolve(process.argv[2])
const ff=process.argv[3]||'ffmpeg'
const file=(...p)=>path.join(root,...p)
const plan=JSON.parse(fs.readFileSync(file('Plan.json'),'utf8'))
const {poses,anchor,size,title,revision}=plan
const ink='#fff1d0', gold='#eec57e', iron='#9f9bac'
const write=(p,v)=>fs.writeFileSync(file(p),v)
function label(c,str,x,y,sz,colour=ink,face='Microsoft YaHei',align='left'){
  c.fillStyle=colour;c.textAlign=align;c.font=sz+'px "'+face+'"';c.fillText(str,x,y)
}
function line(c,x,y,w,v=1,col='#af905955'){
  c.fillStyle=col;c.fillRect(x,y,w,v)
}
function stage(w,h){
  const box=createCanvas(w,h), c=box.getContext('2d')
  const bg=c.createLinearGradient(0,0,0,h)
  bg.addColorStop(0,'#101525');bg.addColorStop(.74,'#2d293f');bg.addColorStop(1,'#1b192b')
  c.fillStyle=bg;c.fillRect(0,0,w,h);c.imageSmoothingQuality='high'
  return c
}
function render(c,slot,x,y,m){
  const {raw,dx,dy,scale}=slot
  c.drawImage(raw,x+dx*m,y+dy*m,raw.width*scale*m,raw.height*scale*m)
}
function rect(ctx){
  const pixels=ctx.getImageData(0,0,size,size).data
  let l=size,r=0,t=size,b=0
  for(let y=0;y<size;y++)for(let x=0;x<size;x++){
    if(pixels[(y*size+x)*4+3]<128)continue
    l=Math.min(l,x);t=Math.min(t,y);r=Math.max(r,x);b=Math.max(b,y)
  }
  return [l,t,r,b]
}
function sheet(slots){
  const W=1760,H=487, c=stage(W,H)
  label(c,title+'   /   攻击关键姿势',42,54,29)
  label(c,revision+'      •      破晓     /     原画五张    ·    无附加特效',W-42,51,19,gold,'Microsoft YaHei','right')
  line(c,42,82,W-84)
  const floor=366
  line(c,32,floor,W-64,1,'#b3a6886c')
  for(const [i,s] of slots.entries()){
    const x=(i+.5)*W/slots.length
    const mid=(s.box[0]+s.box[2]+1)/2
    if(i)line(c,x-W/slots.length/2,112,1,322,'#f0dec810')
    render(c,s,x-mid,floor-anchor[1],1)
    line(c,x-13,floor,26,1,'#efbd76')
    label(c,s.id+'     /     '+s.label,x,412,21,ink,'Microsoft YaHei','center')
    label(c,s.action,x,448,16,'#c2bfcf','Microsoft YaHei','center')
  }
  write('Poses.png',c.canvas.toBuffer('image/png'))
}
function compare(slots,prev){
  const W=1100,H=560,images=[]
  // Start on impact for viewers displaying only frame 1. No morphing.
  for(const idx of [2,3,4,0,1]){
    const s=slots[idx], c=stage(W,H)
    label(c,title+'    /    攻击',37,50,27)
    label(c,'同尺寸对照     ·     逐张查看',W-38,48,17,gold,'Microsoft YaHei','right')
    line(c,36,73,W-72)
    line(c,W/2,90,1,418,'#b3a68842')
    label(c,'R01     /     攻击定姿',593,116,18,'#bfbacc')
    label(c,revision+'     /     '+s.id+'    '+s.label,46,116,18,gold)
    const floor=450, m=1.28, x=574
    line(c,32,floor,W-64,1,'#e2c89855')
    c.drawImage(prev,x+64*m,floor-(anchor[1]-64)*m,256*m,256*m)
    render(c,s,12,floor-anchor[1]*m,m)
    for(let i=0;i<slots.length;i++){
      const sel=i===idx,u=60+i*201
      line(c,u,483,174,sel?3:1,sel?gold:'#716b80')
      label(c,slots[i].label,u+87,522,18,sel?ink:iron,'Microsoft YaHei','center')
    }
    images.push(Buffer.from(c.canvas.data()))
  }
  const ffargs=['-hide_banner','-loglevel','error','-y','-nostdin','-f','rawvideo','-pixel_format','rgba','-video_size',W+'x'+H,
   '-framerate','2','-i','pipe:0','-filter_complex','split[a][b];[a]palettegen[p];[b][p]paletteuse=dither=bayer:bayer_scale=3:diff_mode=rectangle',
   '-loop','0',file('Compare.gif')]
  const run=spawnSync(ff,ffargs,{input:Buffer.concat(images),windowsHide:true})
  if(run.error)throw run.error
  assert.equal(run.status,0,run.stderr.toString())
}
async function main(){
  assert.equal(poses.length,5)
  assert.equal(size,384)
  const slots=[]
  fs.mkdirSync(file('pose'),{recursive:true})
  for(const k of poses){
    assert(/^K0[1-5]$/.test(k.id)&&k.ticks>0&&k.scale>0)
    const raw=await loadImage(file('original',k.id+'.png'))
    const dx=anchor[0]-k.scale*k.rear[0],dy=anchor[1]-k.scale*k.rear[1]
    assert(dx>=0 && dy>=0 && dx+k.scale*raw.width<=size && dy+k.scale*raw.height<=size,'Source cropped '+k.id)
    const slot={...k,raw,dx,dy}
    const c=createCanvas(size,size).getContext('2d')
    c.imageSmoothingQuality='high'
    render(c,slot,0,0,1)
    slot.box=rect(c)
    assert(slot.box[0]>3 && slot.box[2]<size-4 && Math.abs(slot.box[3]+1-anchor[1])<=1,'Bounds '+k.id)
    write('pose/'+k.id+'.png',c.canvas.toBuffer('image/png'))
    console.log(k.id,k.label,slot.box)
    slots.push(slot)
  }
  sheet(slots)
  await compare(slots,await loadImage(file('reference','R01.png')))
  const html=fs.readFileSync(path.join(__dirname,'Viewer.html'),'utf8')
  write('index.html',html.replace('/*PLAN*/',()=>JSON.stringify(plan).replaceAll('<','\\u003c')))
}
main().catch(e=>{console.error(e);process.exitCode=1})
