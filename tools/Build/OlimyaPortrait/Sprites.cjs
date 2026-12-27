// Assemble only the runtime sprites. Keep original PNGs and editable projects separate.
const fs = require('node:fs'), path = require('node:path')
const {PNG} = require('pngjs')
const {accents} = require('./Highlights.cjs')
const {createCanvas,loadImage} = require('@napi-rs/canvas')
const repo = path.resolve(__dirname,'../../..')
const home = path.join(repo,'src/resource/Terrias')
const masters = path.join(home,'GUI/Masters/Olimya/Invitation')
const source = path.join(repo,'相关资源工程/live2D制作/Olimya-Adventure/输出')
const out = path.join(repo,'build/OlimyaPortrait/publish/Skins/Invitation')
const read = file=>PNG.sync.read(fs.readFileSync(file))
const write = (file,image)=>fs.writeFileSync(path.join(out,file+'.png'),PNG.sync.write(image))

// Registered to the same basic 1:5 scale, front or rear weight-bearing toes on row 312.
// Masters have different transparent borders. Ignore noise under the native alpha cutoff.
function action(id,sole,anchor) {
  const master=read(path.join(masters,id+'.png'))
  if(master.width!==1254 || master.height!==1254) throw Error(id+' master changed')
  const frame=new PNG({width:384,height:384})
  const top=313*5-sole-1, left=960-anchor
  const sums=new Uint32Array(frame.data.length)
  for(let y=0;y<=sole;y++) for(let x=0;x<1254;x++) {
    const src=4*(y*1254+x),a=master.data[src+3]
    if(a<=3) continue
    const px=4*(Math.floor((y+top)/5)*384+Math.floor((x+left)/5))
    for(let c=0;c<3;c++) sums[px+c]+=master.data[src+c]*a
    sums[px+3]+=a
  }
  let bottom=0
  for(let i=0;i<sums.length;i+=4) {
    const a=sums[i+3]
    if(a<75) continue
    frame.data[i+3]=Math.round(a/25)
    if(frame.data[i+3]>25)bottom=Math.floor(i/1536)
    for(let c=0;c<3;c++)frame.data[i+c]=Math.round(sums[i+c]/a)
  }
  if(bottom!==312) throw Error(id+' support row '+bottom)
  accents(frame,id)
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
    const file=path.join(home,'ModResource/Images/Icon',choice?'Olimya.png':'Olimya2.png')
    const mask=read(file),n=mask.width
    const canvas=createCanvas(n,n),g=canvas.getContext('2d')
    g.fillStyle='#4f3856'
    g.fillRect(0,0,n,n)
    const side=choice?232:174
    g.imageSmoothingQuality='high'
    // Centre the eyes between the braids. Leave room for both earrings.
    g.drawImage(actor,423-side/2,286-side/2,side,side,0,0,n,n)
    const frame=PNG.sync.read(canvas.toBuffer('image/png'))
    for(let y=0;y<n;y++)for(let x=0;x<n;x++){
      const i=(y*n+x)*4,dx=Math.abs(x-(n-1)/2),dy=Math.abs(y-(n-1)/2)
      if(choice){
        const d=Math.max(dx,(dy+dx*.57735)*.866025)
        if(d>=73)frame.data.writeUInt32BE(d>=74?0xffe59bff:0xb78645ff,i)
      }
      frame.data[i+3]=mask.data[i+3]
    }
    write(name,frame)
  }
  for(let n=1;n<=72;n++){
    const file='Idle/'+String(n).padStart(3,'0')+'.png'
    fs.copyFileSync(path.join(source,file),path.join(out,file))
  }
  for(const [id,[sole,anchor]] of Object.entries({Attack:[1172,528],Skill:[1236,602],Defend:[1165,526],Hit:[1198,748]})) action(id,sole,anchor)
}
build().catch(e=>{console.error(e);process.exitCode=1})
