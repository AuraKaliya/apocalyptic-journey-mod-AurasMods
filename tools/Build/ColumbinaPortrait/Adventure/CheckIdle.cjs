'use strict'
// Check the 60 Hz native frames before downsampling. A torn wrap may be
// visible for only a few frames between two of the twelve-Hz sprites.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {PNG}=require('pngjs')
const root=path.resolve(__dirname,'../../../../相关资源工程/live2D制作/Columbina-Adventure')
const read=f=>PNG.sync.read(fs.readFileSync(path.join(root,f)))
const key=i=>String(i).padStart(3,'0')+'.png'
const levels=new Set()
let first,previous,largest=0
function travel(a,b){
  let sum=0
  for(let i=3;i<a.length;i+=4)sum+=Math.abs(a[i]-b[i])
  return sum
}
for(let i=0;i<360;i++){
  const {width,height,data}=read('build/Full/'+key(i))
  assert.equal(width,1024);assert.equal(height,1024)
  const opaque=(x,y)=>data[(y*width+x)*4+3]>198
  for(let y=748;y<=773;y++){
    const mid=Math.round(544+.78*(y-756))
    for(let x=mid-4;x<=mid+4;x++)assert(opaque(x,y),'front ankle '+i+' at '+x+','+y)
  }
  for(let y=723;y<=816;y++)assert(opaque(Math.round(482+.19*(y-723)),y),'rear leg '+i+' at '+y)
  for(let y=607;y<691;y++)assert(opaque(468,y),'knee overlap '+i+' at '+y)
  if(previous)largest=Math.max(largest,travel(data,previous))
  else first=data
  previous=data
  if(i%5===0){
    const sprite=read('输出/Idle/'+key(i/5+1))
    let j=sprite.data.length-1
    while(j>0&&sprite.data[j]<=25)j-=4
    levels.add(Math.floor(j/1536))
  }
}
assert(travel(first,previous)<largest*1.15,'silhouette jumps across loop')
assert(Math.min(...levels)>=300&&Math.max(...levels)<=316&&levels.size>=4,'hover range')
console.log('Checked 360 ankle wraps, overlapping knees and loop. Toe rows:',[...levels].sort().join(', '))
