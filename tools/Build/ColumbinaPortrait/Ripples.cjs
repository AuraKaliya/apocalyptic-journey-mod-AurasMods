'use strict'
const fs=require('node:fs'),path=require('node:path')
const {PNG}=require('pngjs')
const tide=require('./Tide.cjs')
const root=path.resolve(__dirname,'../../../build/ColumbinaPortrait/publish/Skins/MoonTide')
const dir=path.join(root,'Ripples')
fs.mkdirSync(dir,{recursive:true})
const read=id=>PNG.sync.read(fs.readFileSync(path.join(root,id+'.png')))
const steps=20,atlas=require('../LoneerPortrait/FrameTiles.cjs')(384)
const unity=Buffer.alloc(384*384*4)
// State may add light behind the figure but must never cut into her silhouette.
function checkLight(state,base,pixels){
  let added=0
  for(let i=3;i<base.length;i+=4){
    if(pixels[i]<base[i])throw Error('Lost silhouette '+state)
    if(pixels[i]>base[i])added++
  }
  let last=383
  while(last>=0&&!pixels.subarray(last*1536,(last+1)*1536).some((v,i)=>i%4===3&&v>25))last--
  if(last!==312||added===0)throw Error(state+' reflection edge '+last)
}
// The water and moon may shine through antialiased edges, but the open
// hands, crossed wrists and face should retain their original skin tones.
function checkGesture(state,base,pixels){
  let pin=0,left=0,right=0
  for(let y=75;y<215;y++)for(let x=75;x<=310;x++){
    const j=4*(384*y+x)
    if(base[j+3]<250)continue
    if(base[j]>base[j+2]+8&&base[j+1]>127){
      for(let c=0;c<3;c++)if(Math.abs(base[j+c]-pixels[j+c])>5)
        throw Error(state+' tinted skin at '+x+','+y)
    }
    if(pixels[j+1]<=base[j+1]+10)continue
    if(x<152)left++
    if(x>244)right++
    if(x>177&&x<220&&y>125&&y<155)pin++
  }
  if(pin<10||left<30||right<30)throw Error(state+' missing moonlight '+[left,pin,right])
}
for(let i=0;i<72;i++){
  const sprite=read('Idle/'+String(i+1).padStart(3,'0')),draw=tide(sprite,'Idle',i)
  for(let n=1;n<=steps;n++){
    const pixels=draw(n/steps)
    checkLight('Idle',sprite.data,pixels)
    for(let y=0;y<384;y++)pixels.copy(unity,(383-y)*1536,y*1536,(y+1)*1536)
    atlas.intern(unity)
  }
}
atlas.save(path.join(dir,'Idle.bytes'),72,steps)
for(const state of ['Attack','Skill','Defend','Hit']){
  const sprite=read(state)
  const pixels=tide(sprite,state)(1)
  checkLight(state,sprite.data,pixels)
  if(state!=='Hit')checkGesture(state,sprite.data,pixels)
  sprite.data=pixels
  fs.writeFileSync(path.join(dir,state+'.png'),PNG.sync.write(sprite))
}
console.log('Checked 1440 transition samples, 4 poses, brooch anchors and the 3 new gestures')
