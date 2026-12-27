'use strict'
// Check the full-resolution rendered loop before sampling it down for the map.
// The reference rectangle is the overlap of the right lock, sleeve and bodice.
const fs=require('node:fs'),path=require('node:path')
const {PNG}=require('pngjs')
const assert=require('node:assert/strict')
const root=path.resolve(__dirname,'../../../../相关资源工程/live2D制作/Olimya-Adventure/build/Full')
const pixel=(x,y)=>4*(1024*y+x)
let first,previous,tears=0,stains=0
function change(a,b){
  let sum=0
  for(let p=pixel(0,80)+3;p<pixel(0,910);p+=4)sum+=Math.abs(a[p]-b[p])
  return sum
}
const deltas=[]
for(let frame=0;frame<360;frame++){
  const image=PNG.sync.read(fs.readFileSync(path.join(root,String(frame).padStart(3,'0')+'.png')))
  assert(image.width===1024&&image.height===1024,'Unexpected authoring canvas')
  const rgba=image.data
  if(frame===0)first=rgba
  else deltas.push(change(previous,rgba))
  previous=rgba
  for(let y=349;y<421;y++)for(let x=530;x<=564;x++){
    if(rgba[pixel(x,y)+3]<128)tears++
  }
  // The outer curl swings free of the elbow. Sleeve ink must not travel with it.
  for(let y=438;y<480;y++)for(let x=375;x<394;x++){
    const i=pixel(x,y)
    if(rgba[i+3]>150 && rgba[i]-rgba[i+2]>10)stains++
  }
  assert(first.subarray(pixel(0,950)).equals(rgba.subarray(pixel(0,950))),'Sole drift on frame '+frame)
}
assert.equal(tears,0,'Gap below the right lock or above the fingers')
assert.equal(stains,0,'Sleeve contour visible in the left curl')
const seam=change(previous,first)
assert(seam<=Math.max(...deltas),'Loop boundary has the largest silhouette jump')
console.log('360 poses checked for coverage, sleeve colour and fixed soles')
console.log('Silhouette alpha differences at frames 358/359, 359/0 and 0/1:',deltas.at(-1),seam,deltas[0])
