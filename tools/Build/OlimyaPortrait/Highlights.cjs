'use strict'
// Emit only the light pass. Copy untouched pixels verbatim, including the
// quantised silhouette and transparent RGB outside the painted details.
const {createCanvas}=require('@napi-rs/canvas')
const tau=2*Math.PI
const halo=(g,x,y,r,c)=>{
  const grad=g.createRadialGradient(x,y,0,x,y,r)
  grad.addColorStop(0,c+'db');grad.addColorStop(.37,c+'51');grad.addColorStop(1,c+'00')
  g.fillStyle=grad;g.fillRect(x-r,y-r,2*r,2*r)
}
function glint(g,x,y,s,c='#ffdf84'){
  g.save();g.translate(x,y);halo(g,0,0,s*2.4,c)
  for(let a of [1,.53]){
    g.beginPath();g.fillStyle=a===1?c:'#fffde2'
    for(let j=0;j<8;j++){
      let r=j%2?s*a*.23:s*a
      g.lineTo(.73*r*Math.cos(j*tau/8),r*Math.sin(j*tau/8))
    }
    g.closePath();g.fill()
  }
  g.restore()
}

function over(out,light,i){
  const f=light[i+3]/255,b=(1-f)*out[i+3]/255
  for(let k=0;k<3;k++)out[i+k]=Math.round((light[i+k]*f+out[i+k]*b)/(f+b))
  out[i+3]=Math.round((f+b)*255)
}

// Half-open rectangles measured on the 384px poses. Solid pixels on the
// face, hands and shins must survive every stage of both the cast and the costume.
const solid=240
const protectedAreas={
  Idle:[[180,119,207,137],[168,165,210,174],[166,221,218,276]],
  Attack:[[196,126,223,148],[259,141,288,158],[160,181,197,196]],
  Skill:[[189,111,213,135],[251,99,269,115],[186,149,203,164]],
  Defend:[[205,129,232,152],[266,144,285,174],[193,165,210,188]],
  Hit:[[160,105,189,132],[189,91,211,114],[176,152,199,168]]
}
function checkLight(id,src,pixels){
  if(!src.subarray(276*384*4).equals(pixels.subarray(276*384*4)))throw Error(id+' boot pixels changed')
  for(const [x0,y0,x1,y1] of protectedAreas[id]){
    let tested=0
    for(let y=y0;y<y1;y++)for(let x=x0;x<x1;x++){
      const p=(y*384+x)*4
      // Many painted interiors in the attack and skill masters are 252–253.
      if(src[p+3]<solid)continue
      tested++
      if(src.readUInt32LE(p)!==pixels.readUInt32LE(p))throw Error(id+' light spill at '+x+','+y)
    }
    if(!tested)throw Error(id+' missing reference pixels at '+x0+','+y0)
  }
}

function accents(frame,id){
  const w=frame.width,h=frame.height
  const g=createCanvas(w,h).getContext('2d')
  const gold='#ffce63',ivory='#fff0b2',violet='#edbaff'
  function arc(a,b,c,size,colour){
    const ink=g.createLinearGradient(...a,...c)
    ink.addColorStop(0,colour+'00');ink.addColorStop(.72,colour+'c6');ink.addColorStop(1,colour+'35')
    g.beginPath();g.moveTo(...a);g.quadraticCurveTo(...b,...c)
    g.strokeStyle=ink;g.lineWidth=size;g.stroke()
  }
  if(id==='Attack'){
    // Three arcs leave the fingertips, each glint touching the rim of its coin.
    for(const [a,b,c] of [[[289,141],[303,132],[320,130]],[[291,148],[305,145],[324,144]],[[288,154],[301,153],[314,159]]]){
      arc(a,b,c,.94,gold)
    }
    glint(g,325,128.5,2.7,ivory);glint(g,329,142.5,3.7,ivory);glint(g,318,156.5,2.55,ivory)
    glint(g,304,140,1.42,gold);glint(g,296,151.5,1.28,ivory)
  }else if(id==='Skill'){
    // Bring out the four cardinal points of the engraved seal.
    glint(g,271.5,98.5,4.8,ivory)
    for(const [x,y,r] of [[271,83.5,2.5],[286,98,2.9],[271,112.5,1.9],[256.5,98,2.25]]){
      glint(g,x,y,r,gold)
    }
    arc([242,91],[250,65],[279,71],.82,violet)
    arc([301,101],[296,125],[277,130],.72,gold)
    glint(g,251,77,1.74,violet)
  }else if(id==='Defend'){
    // A shallow impact arc outside the umbrella. The hand and ribs stay legible.
    arc([303,115],[329,137],[328,175],1.1,ivory)
    arc([329,170],[328,210],[307,235],.96,gold)
    glint(g,326,169,5.3,ivory);glint(g,316,132,2.1,ivory);glint(g,320,203,2.65,ivory)
    glint(g,323,195,1.6,violet);glint(g,334,163,1.5,gold)
  }else if(id==='Hit'){
    // Small falling flecks break away from the two existing fragments.
    arc([221,132],[235,123],[240,112],.75,gold)
    arc([221,144],[230,147],[235,160],.72,violet)
    glint(g,238,116,3.25,ivory);glint(g,225,156,2.6,gold)
    glint(g,250,130,1.7,gold);glint(g,233,164,1.65,violet)
  }else throw Error('Unrecognised pose '+id)
  const light=g.getImageData(0,0,w,h).data
  const src=frame.data,out=Buffer.from(src)
  for(let i=0;i<light.length;i+=4){
    if(light[i+3]<3)continue
    const x=(i/4)%w,y=(i/4/w)|0
    if(src[i+3]>=solid && protectedAreas[id].some(([x0,y0,x1,y1])=>x>=x0&&x<x1&&y>=y0&&y<y1))continue
    over(out,light,i)
  }
  checkLight(id,src,out)
  frame.data=out
}

module.exports={halo,glint,over,accents,checkLight,solid}
