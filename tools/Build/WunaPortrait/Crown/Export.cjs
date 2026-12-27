'use strict'
const fs=require('node:fs'),path=require('node:path'),zlib=require('node:zlib'),assert=require('node:assert/strict')
const {createCanvas,loadImage,Path2D}=require('@napi-rs/canvas'),{PNG}=require('pngjs')
global.Path2D=Path2D
const crown=require('./SunCrown.js'),hair=require('./HairPass.js'),poses=require('./Poses.cjs')
const root=path.resolve(__dirname,'../../../..')
const master=path.join(root,'src/resource/Terrias/GUI/Masters/Wuna/WhiteSun')
const skin=path.join(root,'src/resource/Terrias/Resources/Characters/Wuna/Skins/WhiteSun')
const work=path.join(root,'build/WunaPortrait/Crown/Samples')
const out=path.join(root,'build/WunaPortrait/Crown')
fs.mkdirSync(out,{recursive:true})
const canvas=n=>createCanvas(n,n)
const save=(name,img)=>fs.writeFileSync(path.join(out,name+'.png'),img.toBuffer('image/png'))
// Same footprint, premultiplied resolve and supporting foot as WhiteSun.kt.
function resolve(image,sole,upper=false,source=null){
  const n=image.width,step=sole?5:4,x0=(384*step-n)/2,y0=sole?313*step-sole-1:64*step
  const px=source||image.getContext('2d').getImageData(0,0,n,upper?464:n).data
  const result=new PNG({width:384,height:384,fill:true}),dst=result.data
  for(let y=Math.floor(y0/step);y<(upper?180:Math.ceil((y0+n)/step));y++){
    for(let x=Math.floor(x0/step);x<Math.ceil((x0+n)/step);x++){
      const sx=x*step-x0,sy=y*step-y0
      let a=0,r=0,g=0,b=0
      for(let j=Math.max(0,sy);j<Math.min(n,sy+step);j++)for(let i=Math.max(0,sx);i<Math.min(n,sx+step);i++){
        const k=4*(j*n+i),t=px[k+3]
        a+=t;r+=t*px[k];g+=t*px[k+1];b+=t*px[k+2]
      }
      const k=(y*384+x)*4,alpha=Math.round(a/(step*step))
      if(alpha<(sole?3:1))continue
      dst[k]=Math.round(r/a);dst[k+1]=Math.round(g/a);dst[k+2]=Math.round(b/a);dst[k+3]=alpha
    }
  }
  return result
}
async function actions(){
  const contact=createCanvas(1280,668),view=contact.getContext('2d')
  view.fillStyle='#404456';view.fillRect(0,0,1280,668)
  for(const [i,[state,spec]] of Object.entries(poses).entries()){
    const image=await loadImage(path.join(master,state+'.png'))
    assert.equal(image.width,1254);assert.equal(image.height,1254)
    const cv=canvas(1254),c=cv.getContext('2d')
    c.drawImage(image,0,0)
    c.save();c.globalCompositeOperation='destination-out'
    for(const d of spec.masks)c.fill(new Path2D(d))
    c.restore()
    // Continue the soft inner rim where the removed right ray met the shield.
    if(state==='Defend'){
      const glow=c.getImageData(840,180,100,160),samples=glow.data,source=samples.slice()
      for(const [start,end,dx,dy] of [[200,243,10,35],[279,324,-7,-35]]){
        for(let y=start;y<end;y++)for(let x=855;x<=906;x++){
          const i=4*((y-180)*100+x-840),j=i+4*(dy*100+dx)
          if(samples[i+3]>=source[j+3])continue
          const weight=Math.min(1,(x-855)/16,(y-start)/6,(end-y)/5)
          for(let k=0;k<4;k++)samples[i+k]+=weight*(source[j+k]-samples[i+k])
        }
      }
      c.putImageData(glow,840,180)
    }
    const [x,y]=spec.head
    c.save();c.translate(x,y);c.scale(spec.scale,spec.scale)
    crown.draw(c,null,[0,0,0,0,0,(spec.roll-4.25)*Math.PI/144,0],0,1,spec.yaw)
    c.restore()
    save(state+'Master',cv)
    const result=resolve(cv,spec.sole),base=PNG.sync.read(fs.readFileSync(path.join(skin,state+'.png')))
    // Preserve native samples outside of the component masks pixel for pixel.
    const rest=canvas(1254);rest.getContext('2d').drawImage(image,0,0)
    const raw=resolve(rest,spec.sole)
    for(let j=0;j<result.data.length;j+=4){
      if(raw.data.readUInt32LE(j)===result.data.readUInt32LE(j))result.data.writeUInt32LE(base.data.readUInt32LE(j),j)
    }
    fs.writeFileSync(path.join(out,state+'.png'),PNG.sync.write(result))
    for(const [row,pic] of [image,cv].entries())view.drawImage(pic,320*i+4,row*334+9,312,312)
  }
  save('Actions',contact)
}
// RFA1 stores one transparent base per native idle frame and independent
// replacement spans for each transition step. Random access works in both
// directions and does not depend on the last pose shown by the game.
function spans(pixels,base,rows){
  const result=Buffer.allocUnsafe(384*rows*8+16)
  const p=new Uint32Array(pixels.buffer,pixels.byteOffset,pixels.length/4)
  const b=new Uint32Array(base.buffer,base.byteOffset,p.length)
  let n=4
  for(let y=rows-1;y>=0;y--){
    let x=y*384,end=x+384
    while(x<end){
      if(p[x]===b[x]){x++;continue}
      const a=x++
      while(x<end&&p[x]!==b[x])x++
      result.writeUInt32LE(((383-y)*384+a%384)*4,n)
      result.writeUInt32LE((x-a)*4,n+4)
      n+=8
      pixels.copy(result,n,a*4,x*4);n+=(x-a)*4
    }
  }
  result.writeUInt32LE(n-4,0)
  return Buffer.from(result.subarray(0,n))
}
async function idle(){
  const anchors=JSON.parse(fs.readFileSync(path.join(work,'Anchors.json'),'utf8'))
  const steps=32,head=Buffer.alloc(20)
  head.write('RFA1')
  ;[384,384,72,steps].forEach((v,i)=>head.writeUInt32LE(v,4+i*4))
  const parts=[head],empty=Buffer.alloc(384*384*4)
  const comp=canvas(1024),c=comp.getContext('2d'),blend=canvas(1024),mix=blend.getContext('2d')
  for(let i=0;i<72;i++){
    const tick=i*5
    const [clean,body,ring]=await Promise.all(['Clean','Body','Ring'].map(dir=>loadImage(path.join(work,dir,tick+'.png'))))
    c.clearRect(0,0,1024,1024);c.drawImage(clean,0,0)
    // Keep unmodified pixels in the exact source color space. The canvas
    // round trip alone can otherwise shift antialiased edges by one level.
    const base=resolve(comp).data
    const raw=PNG.sync.read(fs.readFileSync(path.join(work,'Clean',tick+'.png')))
    const exact=resolve(comp,null,false,raw.data).data
    const original=PNG.sync.read(fs.readFileSync(path.join(skin,'Idle',String(i+1).padStart(3,'0')+'.png')))
    assert.deepEqual(exact.subarray(180*384*4),original.data.subarray(180*384*4))
    parts.push(spans(exact,empty,384))
    for(let j=1;j<=steps;j++){
      const q=j/steps,alpha=hair.amount(q)
      c.clearRect(0,0,1024,1024)
      crown.draw(c,ring,anchors[i],tick/60,q)
      if(alpha===1)c.drawImage(clean,0,0)
      else{
        mix.clearRect(0,0,1024,1024);mix.drawImage(body,0,0)
        for(const [x,y,w,h] of hair.regions)hair.mix(mix,x,y,w,h,clean,x,y,alpha)
        c.drawImage(blend,0,0)
      }
      const rgba=resolve(comp,null,true).data
      parts.push(spans(rgba,base,180))
    }
    if(i%6===5)global.gc?.()
  }
  const raw=Buffer.concat(parts),data=zlib.deflateRawSync(raw,{level:9})
  fs.writeFileSync(path.join(out,'Idle.bytes'),data)
  console.log('72 x '+steps+' frames, '+raw.length+' bytes, '+data.length+' compressed')
}
actions().then(()=>process.argv[2]==='Poses'?null:idle()).catch(e=>{console.error(e);process.exitCode=1})
