// Assemble only the runtime sprites. Keep original PNGs and editable projects separate.
const fs = require('node:fs'), path = require('node:path')
const {PNG} = require('pngjs')
const {createCanvas,loadImage} = require('@napi-rs/canvas')
const repo = path.resolve(__dirname,'../../..')
const home = path.join(repo,'src/resource/Terrias')
const masters = path.join(home,'GUI/Masters/Columbina/MoonTide')
const source = path.join(repo,'相关资源工程/live2D制作/Columbina-Adventure/输出')
const poses = require('./Poses.json')
const out = path.join(repo,'build/ColumbinaPortrait/publish/Skins/MoonTide')
const read = file=>PNG.sync.read(fs.readFileSync(file))
const write = (file,image)=>fs.writeFileSync(path.join(out,file+'.png'),PNG.sync.write(image))

// Register the four poses at the middle of the idle toe range (306..311).
// Area-average premultiplied colour. Fractional footprints keep the longer
// airborne gestures at idle height without cropping the wings or trailing water.
function action(id,{sole,anchor,scale}) {
  const master=read(path.join(masters,id+'.png'))
  if(master.width!==1254 || master.height!==1254) throw Error(id+' master changed')
  const frame=new PNG({width:384,height:384})
  const side=master.width, area=scale*scale
  let bottom=0
  for(let y=0;y<309;y++) {
    const top=sole+1+(y-309)*scale
    if(top+scale<=0)continue
    for(let x=0;x<384;x++){
      const left=anchor+(x-192)*scale
      if(left+scale<=0||left>=side)continue
      let r=0,g=0,b=0,alpha=0
      for(let sy=Math.max(0,Math.floor(top));sy<top+scale;sy++){
        const h=Math.min(top+scale,sy+1)-Math.max(top,sy)
        for(let sx=Math.max(0,Math.floor(left));sx<Math.min(left+scale,side);sx++){
          const j=(sy*side+sx)*4
          if(master.data[j+3]<=3)continue
          const w=Math.min(left+scale,sx+1)-Math.max(left,sx)
          const a=w*h*master.data[j+3]
          alpha+=a
          r+=master.data[j]*a;g+=master.data[j+1]*a;b+=master.data[j+2]*a
        }
      }
      if(alpha<3*area)continue
      const i=(y*384+x)*4
      frame.data[i]=Math.round(r/alpha)
      frame.data[i+1]=Math.round(g/alpha)
      frame.data[i+2]=Math.round(b/alpha)
      frame.data[i+3]=Math.round(alpha/area)
      if(frame.data[i+3]>25)bottom=y
    }
  }
  if(bottom!==308)throw Error(id+' toe row '+bottom)
  write(id,frame)
}

async function build(){
  fs.mkdirSync(path.join(out,'Idle'),{recursive:true})
  const actor=await loadImage(path.join(source,'Actor.png'))
  if(actor.width!==832||actor.height!==1248)throw Error('Expected the full size actor')
  const status=createCanvas(1024,924)
  status.getContext('2d').drawImage(actor,96,12)
  fs.writeFileSync(path.join(out,'Status.png'),status.toBuffer('image/png'))
  for(const name of ['Avatar','ChoiceIcon']){
    const choice=name==='ChoiceIcon'
    const file=path.join(home,'ModResource/Images/Icon',choice?'Columbina.png':'Columbina2.png')
    const mask=read(file),n=mask.width
    const canvas=createCanvas(n,n),g=canvas.getContext('2d')
    if(choice){
      g.fillStyle='#253560'
      g.fillRect(0,0,n,n)
    }
    const side=choice?260:274
    g.imageSmoothingQuality='high'
    // Leave room above the veil for the wing roots.
    g.drawImage(actor,(choice?427:397)-side/2,(choice?253:233)-side/2,side,side,0,0,n,n)
    const frame=PNG.sync.read(canvas.toBuffer('image/png'))
    for(let y=0;y<n;y++)for(let x=0;x<n;x++){
      const i=(y*n+x)*4,dx=Math.abs(x-(n-1)/2),dy=Math.abs(y-(n-1)/2)
      if(choice){
        const d=Math.max(dx,(dy+dx*.57735)*.866025)
        if(d>=73)frame.data.writeUInt32BE(d>=74?0xccfaffff:0x6383c4ff,i)
      }
      // The original 84px avatar has a different hair silhouette. Keep
      // this actor's own alpha above the shoulders and taper at the base.
      if(choice)frame.data[i+3]=mask.data[i+3]
      else if(y>n*.57)frame.data[i+3]=Math.round(frame.data[i+3]*Math.min(1,Math.max(0,n/2-Math.hypot(dx,dy))))
    }
    write(name,frame)
  }
  for(let n=1;n<=72;n++){
    const file='Idle/'+String(n).padStart(3,'0')+'.png'
    fs.copyFileSync(path.join(source,file),path.join(out,file))
  }
  for(const [id,pose] of Object.entries(poses)) action(id,pose)
}
build().catch(e=>{console.error(e);process.exitCode=1})
