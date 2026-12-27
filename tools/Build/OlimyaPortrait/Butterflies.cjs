'use strict'
const fs=require('node:fs'),path=require('node:path')
const {PNG}=require('pngjs')
const gild=require('./Gilding.cjs')
const root=path.resolve(__dirname,'../../../build/OlimyaPortrait/publish/Skins/Invitation')
const dir=path.join(root,'Butterflies')
fs.mkdirSync(dir,{recursive:true})
const read=id=>PNG.sync.read(fs.readFileSync(path.join(root,id+'.png')))
const steps=20,atlas=require('../LoneerPortrait/FrameTiles.cjs')(384)
const unity=Buffer.alloc(384*384*4)
const {checkLight}=require('./Highlights.cjs')
for(let i=0;i<72;i++){
  const sprite=read('Idle/'+String(i+1).padStart(3,'0')),draw=gild(sprite,'Idle',i)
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
  const pixels=gild(sprite,state)(1)
  checkLight(state,sprite.data,pixels)
  sprite.data=pixels
  fs.writeFileSync(path.join(dir,state+'.png'),PNG.sync.write(sprite))
}
console.log('Checked 1440 transition samples, 4 poses and 228 butterfly positions')
