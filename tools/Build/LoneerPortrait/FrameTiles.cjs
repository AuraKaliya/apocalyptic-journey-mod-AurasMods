'use strict'
const fs=require('node:fs'),zlib=require('node:zlib')
module.exports=function frameTiles(edge){
  // RFA2 indexes fully composited tiles. A byte-for-byte key keeps the source
  // coverage, translucent fabric and occlusion identical after deduplication.
  const side=16,line=side*4,stride=edge*4
  const lookup=new Map(),tiles=[],tile=Buffer.alloc(side*line),tables=[]
  lookup.set(tile.toString('latin1'),0)
  function intern(rgba){
    const table=Buffer.alloc((edge/side)**2*2)
    let pos=0
    for(let y=0;y<edge;y+=side)for(let x=0;x<edge;x+=side){
      for(let k=0;k<side;k++){
        const start=(y+k)*stride+x*4
        rgba.copy(tile,k*line,start,start+line)
      }
      // The runtime reserves cell zero for fully transparent pixels,
      // even when a source PNG kept colour bytes beneath alpha zero.
      for(let i=3;i<tile.length;i+=4)if(!tile[i])tile[i-1]=tile[i-2]=tile[i-3]=0
      const key=tile.toString('latin1')
      let id=lookup.get(key)
      if(id===undefined){
        id=tiles.push(Buffer.from(tile))
        if(id>65535)throw Error('Too many RGBA tiles')
        lookup.set(key,id)
      }
      table.writeUInt16LE(id,pos)
      pos+=2
    }
    tables.push(table)
  }
  // Neighbours at the same screen location usually differ by only a few pixels.
  // Keep them inside Deflate's window without making playback depend on order.
  function byLocation(){
    const remap=new Uint16Array(tiles.length+1),ordered=[]
    for(let pos=0;pos<tables[0].length;pos+=2){
      for(const table of tables){
        const id=table.readUInt16LE(pos)
        if(!id)continue
        if(!remap[id])remap[id]=ordered.push(tiles[id-1])
        table.writeUInt16LE(remap[id],pos)
      }
    }
    return ordered
  }
  // Frames that differ by one moving ray can still share the rest of a tile.
  // Store a 4x4 grid of subtiles, with zero reserved for transparent pixels.
  function encodeAtlas(ordered){
    const cells=[],data=Buffer.alloc(64),ids=new Map([[data.toString('latin1'),0]])
    const pointers=Buffer.alloc(ordered.length*16*4)
    let pos=0
    for(const block of ordered)for(let y=0;y<16;y+=4)for(let x=0;x<16;x+=4){
      for(let row=0;row<4;row++){
        const i=(y+row)*line+x*4
        block.copy(data,row*16,i,i+16)
      }
      const key=data.toString('latin1')
      let id=ids.get(key)
      if(id===undefined){
        id=cells.push(Buffer.from(data))
        ids.set(key,id)
      }
      pointers.writeUInt32LE(id,pos)
      pos+=4
    }
    return {cells,pointers}
  }
  function save(file,count,steps){
    if(tables.length!==count*steps)throw Error('Unexpected number of transition samples')
    const {cells,pointers}=encodeAtlas(byLocation())
    const header=Buffer.alloc(28),fields=[0x32414652,edge,edge,count,steps,tiles.length,cells.length]
    fields.forEach((n,i)=>header.writeUInt32LE(n,i*4))
    const raw=Buffer.concat([header,...cells,pointers,...tables])
    console.log('RFA2',count,steps,tiles.length,'tiles',cells.length,'cells',raw.length,'bytes')
    if(raw.length>64*1024*1024)throw Error('Transition exceeds decoder limit')
    const packed=zlib.deflateRawSync(raw,{level:8})
    fs.writeFileSync(file,packed)
    console.log('Packed',packed.length)
  }
  return {intern,save}
}
