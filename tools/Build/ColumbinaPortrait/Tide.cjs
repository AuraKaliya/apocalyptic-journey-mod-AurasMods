'use strict'
// Native size coordinates. Each casting pose has its own brooch, lower
// contact point and two outer arcs. Never recolour skin or the eye veil.
const {createCanvas}=require('@napi-rs/canvas')
const assert=require('node:assert/strict')
const anchors={
  Idle:  [182,144,193,191,172,84,86],
  Attack:[209,137,188,184,150,79,87],
  Skill: [195,136,190,192,164,90,89],
  Defend:[198,146,185,193,157,79,86],
  Hit:   [183,143,176,185,172,99,95]
}
const tau=Math.PI*2, clamp=x=>Math.max(0,Math.min(1,x))
const ease=x=>clamp(x)**2*(3-2*clamp(x))
const size=384, pi=Math.PI
function phaseSprite(sprite,state,i=0){
  assert.deepEqual([sprite.width,sprite.height],[size,size])
  const src=sprite.data,t=tau*i/72
  let [gx,gy,foot,cx,cy,rx,ry]=anchors[state]
  // Track the ice-blue crescent independently of the veil, wings and moon.
  let sx=0,sy=0,n=0
  for(let y=gy-7;y<=gy+7;y++)for(let x=gx-6;x<=gx+6;x++){
    const j=(y*size+x)*4
    if(src[j+3]>210&&src[j+2]>src[j]+42&&src[j+1]>src[j]+20&&src[j+1]>145&&src[j+2]>204){
      sx+=x+.5;sy+=y+.5;n++
    }
  }
  assert(n>=6,state+' brooch '+i+' '+n)
  gx=sx/n;gy=sy/n-.9
  if(state==='Idle')cy+=gy-144
  const under=createCanvas(size,size),g=under.getContext('2d')
  const ring=[],spark=[]
  for(let y=65;y<268;y++)for(let x=57;x<=303;x++){
    const j=(y*size+x)*4
    if(src[j+3]<10||src[j+2]<159||src[j+1]<124||src[j+2]<src[j]+3||src[j+1]<src[j]-3)continue
    const a=(x-cx)/rx,b=(y-cy)/ry,r=Math.hypot(a,b)
    if(r<.72||r>1.14||Math.abs(a)<.68&&b<0)continue
    const along=Math.atan2(Math.abs(a),b)/pi
    const crest=.5+.5*Math.cos(13*along-2*t+(a<0?0:1.75))
    // Feather the lower sectors behind the two silvery trains. Similar
    // colours meet at the skirt, but only the unobstructed rim should glow.
    const hem=ease((b-.37)/.36)
    // The open wings cross the upper rim. The turning skirt covers
    // the lower left horn and the tide thread passes the right wrist.
    let visible=1
    if(state==='Skill')visible=ease((y-143)/11)
    if(state==='Attack')visible=a<0?ease((177-y)/12):ease((268-x)/6)
    const w=visible*(1-hem)*ease((r-.72)/.21)*(.34+.49*crest**2)
    if(w>.05)ring.push([j,w,Math.round(6*along)])
  }
  for(let y=Math.floor(gy-10);y<=gy+10;y++)for(let x=Math.floor(gx-10);x<=gx+10;x++){
    const j=(y*size+x)*4,dx=x+.5-gx,dy=y+.5-gy,r=Math.hypot(dx,dy)
    // Preserve the warm skin under the collar and the crossed wrists.
    if(state!=='Hit'&&state!=='Idle'&&src[j]>src[j+2]+4)continue
    if(state==='Defend'&&y<143)continue
    const w=clamp(Math.exp(-r*r/28)*.72+.76*clamp(1-Math.abs(dx*dy)*.73)*clamp(1-r/10))
    if(src[j+3]&&w>.01)spark.push([j,w])
  }
  function arc(x,y,w,h,a,b,width,color){
    g.beginPath();g.ellipse(x,y,w,h,0,a,b);g.lineWidth=width;g.strokeStyle=color;g.stroke()
  }
  function glint(x,y,r,strength){
    g.save();g.translate(x,y);g.globalAlpha=clamp(strength)
    const halo=g.createRadialGradient(0,0,0,0,0,r*2.1)
    halo.addColorStop(0,'#f2ffff');halo.addColorStop(.33,'#6feaffb0');halo.addColorStop(1,'#52a0ff00')
    g.fillStyle=halo;g.fillRect(-3*r,-3*r,6*r,6*r)
    g.fillStyle='#e6ffff';g.beginPath();g.moveTo(0,-r*1.55)
    for(const [x,y] of [[.22,-.22],[1,0],[.22,.22],[0,1.55],[-.22,.22],[-1,0],[-.22,-.22]])g.lineTo(x*r,y*r)
    g.closePath();g.fill();g.restore()
  }
  // Build quiet, broken elliptical waves with travelling highlights. Their
  // centre is fixed in world space, below the lowest point of the toes.
  // The host caches the first alpha > 0.1 row per texture for reflections.
  // A shallow leading wave has the same lower tangent in every buff phase.
  const floorY=303.5
  function pool(amount){
    g.globalAlpha=.20+.52*amount
    const span=.13+.99*amount
    arc(foot,floorY,56,9,pi/2-span,pi/2+span,1,'#b5f7ff')
    g.globalAlpha=1
    if(!amount)return
    g.save();g.translate(foot,floorY);g.scale(amount**.44,amount**.44*.128)
    const gradient=g.createRadialGradient(0,0,0,0,0,70)
    for(const [s,c] of [[0,'#82fbffad'],[.28,'#52cfff78'],[.66,'#397ee939'],[1,'#518bea00']])gradient.addColorStop(s,c)
    g.globalAlpha=amount;g.fillStyle=gradient;g.fillRect(-70,-70,140,140);g.restore()
    for(let k=0;k<3;k++){
      const f=(i/36+k/3+.03)%1,w=(12+62*f)*amount**.61
      const strength=Math.sin(f*pi)**.62*amount
      const offset=t+k*1.73
      g.globalAlpha=strength
      arc(foot,floorY,w,.108*w,0,tau,2.6,'#4cbbfb80')
      arc(foot,floorY,w,.108*w,0,tau,.72,'#a6edffd9')
      for(let j=0;j<3;j++){
        const a=offset+tau*j/3
        arc(foot,floorY,w,.108*w,a,a+.81,1.15,'#edffff')
      }
    }
    for(let k=0;k<4;k++){
      const a=t+k*1.78,w=amount*(26+k*10)
      glint(foot+w*Math.cos(a),floorY+.108*w*Math.sin(a),1.45+k*.35,amount*(.72+.28*Math.cos(t*4+k)))
    }
    g.globalAlpha=1
  }
  function sky(amount){
    if(!amount)return
    for(const sign of [-1,1]){
      for(let k=0;k<2;k++){
        const start=-.83+.1*k,end=.85-.1*k,active=.12+.88*amount
        g.save();g.translate(cx,cy);g.scale(sign,1)
        g.globalAlpha=amount
        const offset=4+7*k
        arc(0,0,rx+offset,ry+offset,end-(end-start)*active,end,2.7,'#479aff3f')
        arc(0,0,rx+offset,ry+offset,end-(end-start)*active,end,k?.64:1.09,k?'#94c8ffaa':'#b9fbffcc')
        g.restore()
      }
      for(let k=0;k<4;k++){
        const f=(i/72+k/4+(sign>0?.14:0))%1,a=.98-1.99*f
        const d=6+9*(k%2)+3*Math.sin(t*2+k),x=cx+sign*(rx+d)*Math.cos(a),y=cy+(ry+d)*Math.sin(a)
        const strength=amount*Math.sin(pi*f)**.8
        if(k%2===0)glint(x,y,3.35+.85*Math.cos(3*t+k),strength)
        else{
          g.globalAlpha=strength;arc(x,y,1.78,2.28,0,tau,.95,'#bffbff')
          glint(x-.5,y-.64,1.28,strength);g.globalAlpha=1
        }
      }
    }
  }
  // Quantize independent passes before tiling. The pin leads, the rim climbs
  // from the waterline, and the wake finishes last. Loss reverses this order.
  const snap=(value,levels)=>Math.round(ease(value)*levels)/levels
  return value=>{
    if(value===0)return Buffer.from(src)
    g.clearRect(0,0,size,size)
    sky(snap((value-.22)/.67,5));pool(snap((value-.38)/.62,10))
    const pixels=Buffer.from(g.getImageData(0,0,size,size).data.buffer)
    pixels.fill(0,313*size*4)
    for(let j=0;j<pixels.length;j+=4){
      const a=src[j+3]
      if(!a)continue
      const b=pixels[j+3]*(1-a/255)
      if(!b){pixels.writeUInt32LE(src.readUInt32LE(j),j);continue}
      for(let c=0;c<3;c++)pixels[j+c]=Math.round((src[j+c]*a+pixels[j+c]*b)/(a+b))
      pixels[j+3]=Math.round(a+b)
    }
    function light(j,w,r,g,b){
      pixels[j]=Math.round(pixels[j]*(1-w)+r*w)
      pixels[j+1]=Math.round(pixels[j+1]*(1-w)+g*w)
      pixels[j+2]=Math.round(pixels[j+2]*(1-w)+b*w)
    }
    const pulse=.86+.14*Math.cos(t*2-.8)
    const wave=Array.from({length:7},(_,i)=>snap((value-.08-.078*i)/.36,3))
    for(const [j,w,phase] of ring)light(j,w*wave[phase],76,229,255)
    for(const [j,w] of spark)light(j,w*pulse*ease(value*2.1),w>.9?238:61,254,255)
    return pixels
  }
}
module.exports=phaseSprite
