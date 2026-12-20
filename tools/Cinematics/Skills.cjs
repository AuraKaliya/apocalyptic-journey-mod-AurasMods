// Character composites, with times in frames and positions in the approved 1024 x 576 framing.
// The actor comes from two time-aligned video decodes. No pose interpolation or retiming.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const {root}=require('./Plan.cjs')
const [id,folder]=process.argv.slice(2)
const file=s=>path.join(folder,s)
const S=1.5,W=1536,H=864
const {sin,cos,PI,abs,exp}=Math
const clamp=x=>Math.max(0,Math.min(1,x)),mix=(x,y,t)=>x+(y-x)*t
function ease(a,b,x){const u=clamp((x-a)/(b-a));return u*u*(3-2*u)}
function at(track,f){
  const k=track.findIndex(t=>t[0]>=f)
  if(k<=0)return track[k<0?track.length-1:0].slice(1)
  const [a,x,y]=track[k-1],[b,u,v]=track[k]
  return [mix(x,u,(f-a)/(b-a)),mix(y,v,(f-a)/(b-a))]
}
const config=JSON.parse(fs.readFileSync(file('Cue.json'),'utf8'))
function noise(i){const t=sin((i+config.seed)*1.929)*13910.164;return t-Math.floor(t)}
// Limit SeedVR2's invention of high-frequency jewellery and stitching. Keep bright filaments
// from the H3 plate, especially while the light passes between the fingertips.
function restore(plate,detail,f){
  const a=plate.data,b=detail.data,prayer=id==='Prayer'
  const [nx,ny]=at(config.ornament,f)
  const spill=prayer?ease(9,14,f)*ease(24,17,f):0
  for(let j=0,p=0;j<H;j++){
    const y=j/S
    const chainY=((y-ny)/(prayer?88:55))**2
    for(let i=0;i<W;i++,p+=4){
      const x=i/S
      const d=((x-nx)/(prayer?122:56))**2+chainY
      let strength=.79-.52*ease(2.1,.32,d)
      const palm=prayer && x>496 && x<676 && y>260 && y<434
      if(palm)strength-=.27*ease(84,48,abs(x-585))*ease(86,38,abs(y-345))
      // Prevent a large change in tone or outline from being mistaken for real detail.
      const delta=Math.max(abs(a[p]-b[p]),abs(a[p+1]-b[p+1]),abs(a[p+2]-b[p+2]))
      strength*=1-.65*ease(36,108,delta)
      const dim=palm && spill ? spill*.45*exp(-(((x-585)/48)**2+((y-342)/44)**2))*ease(128,178,a[p+1]):0
      const mid=dim?(.22*a[p]+.69*a[p+1]+.09*a[p+2]):0
      const rolloff=dim*ease(228,176,mid)*ease(124,166,mid)*18
      for(let t=p;t<p+3;t++){
        const v=mix(a[t],b[t],strength)
        a[t]=dim?mix(v,v*(v/255)**1.8,dim)-rolloff:v
      }
    }
  }
}
function glow(c,x,y,w,h,color,a){
  if(a<.001)return
  c.save();c.translate(x,y);c.scale(w,h);c.globalAlpha=clamp(a)
  const g=c.createRadialGradient(0,0,0,0,0,1)
  for(const [t,o] of [[0,'ff'],[.21,'9b'],[.51,'32'],[1,'00']])g.addColorStop(t,color+o)
  c.fillStyle=g;c.fillRect(-1,-1,2,2);c.restore()
}
function sparkle(c,x,y,s,color,a,turn=0){
  if(a<=.002)return
  c.save();c.translate(x,y);c.rotate(turn);c.scale(.77*s,s)
  c.globalAlpha=clamp(a);c.fillStyle=color;c.beginPath();c.moveTo(0,-1)
  for(let i=0;i<4;i++){c.quadraticCurveTo(.045,-.045,1,0);c.rotate(PI/2)}
  c.fill();c.restore()
}
function additive(c,draw){c.save();c.globalCompositeOperation='lighter';draw();c.restore()}

function fan(f,soft,aspect){
  const origin=at(config.light,f),chosen=ease(27,35,f)
  const cards=[]
  for(const i of [-2,-1,2,1,0]){
    const age=(f-13-[0,1,3,4,2][i+2])/13
    if(age<=0)continue
    const u=1-(1-clamp(age))**2.25, gold=i===0?chosen:0
    const endX=249+i*(74+chosen*2),endY=159+i*i*13+gold*16+3*sin(.18*f+i)
    const point=t=>[mix(origin[0],endX,t)-42*sin(t*PI),mix(origin[1],endY,t)-52*sin(t*PI)]
    const [x,y]=soft?[endX,endY]:point(u)
    const rotation=soft?i*.168:mix(-.74,i*.168,u)+sin(.2*f+i)*u*.018
    const yaw=soft?0:(1-u)*1.26-i*.096
    const height=70*aspect*((soft?1:mix(.1,1,u))+gold*(soft?.19:.48))
    const width=height*cos(yaw)/aspect
    const dx=(width*abs(cos(rotation))+height*abs(sin(rotation)))/2
    const dy=(height*abs(cos(rotation))+width*abs(sin(rotation)))/2
    cards.push({i,age,u,gold,point,x,y,rotation,width,height,bounds:[x-dx,y-dy,x+dx,y+dy]})
  }
  return {origin,chosen,cards}
}
function ribbon(c,card){
  const {age,point,u,i}=card,alpha=ease(.05,.39,age)*ease(1.31,.53,age)
  if(!alpha)return
  const start=ease(.43,1.34,age)*u
  const points=Array.from({length:33},(_,n)=>point(mix(start,u,n/32)))
  c.save();c.beginPath();c.moveTo(...points[0])
  for(const p of points.slice(1))c.lineTo(...p)
  for(const [w,ink,o] of [[6,'#9134fa',.11],[1,'#f2b3ff',.43]]){
    c.lineWidth=w;c.strokeStyle=ink;c.globalAlpha=alpha*o;c.stroke()
  }
  c.restore()
  for(let k=0;k<23;k++){
    const n=23*i+k
    const [x,y]=points[Math.floor(noise(n)*32)]
    sparkle(c,x+noise(n+56)*11-6,y+noise(n+97)*32-18-8*age,1+3*noise(n+84),
      k%3?'#d7aaff':'#ffcf80',alpha*(.42+.26*sin(8*age+n)),.19)
  }
}
function drawBack(c,card,f,chosen,soft,back){
  const {x,y,width:w,height:h,rotation,gold,age,i}=card
  const alpha=ease(0,soft?.64:.24,age)
  c.save();c.translate(x,y);c.rotate(rotation)
  const rect=[-w/2,-h/2,w,h]
  c.globalAlpha=alpha
  // Skia draws image shadows independently of globalAlpha. The fade must include the shadow.
  c.shadowColor=gold>.12?'#ffb03b':soft?'rgba(214,131,255,'+(.38*alpha*alpha)+')':'#d683ffaf'
  c.shadowBlur=S*(6+gold*(soft?5:12))
  c.drawImage(back,...rect);c.shadowBlur=0
  if(i!==0){c.fillStyle='rgba(23,9,43,'+(.28*chosen)+')';c.fillRect(...rect)}
  const edge=c.createLinearGradient(0,-h/2,0,h/2)
  const colors=gold>.12?['#fff4bb','#cf782a','#ffefb0','#e28b27','#fff6c9']:['#efd4fc','#b980be','#ffedff','#b093ca','#e6c4ea']
  colors.forEach((color,n)=>edge.addColorStop(n/4,color))
  c.strokeStyle=edge;c.lineWidth=1+gold*1.7;c.strokeRect(...rect)
  if(gold>0)additive(c,()=>{
    c.globalAlpha=gold*.83;c.lineWidth=.85;c.strokeStyle='#ffc666'
    c.strokeRect(-w/2-3.6,-h/2-3.6,w+7.2,h+7.2)
    for(const side of [-1,1]){
      sparkle(c,side*w/2,-h/2,9,'#ffce70',gold*.92)
      sparkle(c,-side*w/2,h/2,7,'#ffdc7c',gold*.87)
    }
    glow(c,0,0,41,55,'#ffb652',gold*(soft?.19:.31))
    if(soft)return
    const t=clamp((f-28)/12)
    c.beginPath();c.rect(...rect);c.clip()
    const sweep=c.createLinearGradient(-.56*w,-.46*h,.56*w,.46*h)
    const mid=mix(-.23,1.23,t)
    for(const [d,a] of [[-.22,'00'],[-.08,'26'],[-.05,'0b'],[0,'83'],[.09,'25'],[.22,'00']]){
      sweep.addColorStop(clamp(mid+d),'#ffd579'+a)
    }
    c.fillStyle=sweep;c.globalAlpha=.58*sin(PI*t);c.fillRect(...rect)
  })
  c.restore()
}
function selection(c,f,soft,back){
  const {origin,chosen,cards}=fan(f,soft,back.height/back.width)
  const [x,y]=origin
  const pulse=ease(8,17,f)*ease(37,21,f)*(soft?.27:1)
  additive(c,()=>{
    glow(c,x,y,72,72,'#ef60fb',.44*pulse)
    glow(c,x,y,84,3,'#ff9df6',.67*pulse)
    sparkle(c,x,y,19,'#ffefd3',pulse,-.12)
    if(!soft){
      for(const card of cards)ribbon(c,card)
      glow(c,249,175,148,157,'#ff922d',.30*chosen)
      // Conserve the dusk palette. Only a small reflection reaches the fingers and cheek.
      glow(c,x+4,y-4,65,74,'#ff974c',.095*chosen)
      glow(c,614,246,68,46,'#ff9953',.061*chosen)
    }
  })
  for(const card of cards)drawBack(c,card,f,chosen,soft,back)
  return {origin,cards:cards.map(({i,bounds,gold})=>({i,bounds,selected:gold>.12}))}
}
function prayer(c,f,soft){
  const [x,y]=at(config.light,f)
  const power=ease(17,29,f)*(soft?.26:1)
  // A single warm reflection follows the photographed star. Leave a gap inside the fingertips.
  additive(c,()=>{
    // Screen the small core to avoid clipping a white disc over the star's eight points.
    c.save();c.globalCompositeOperation='screen'
    glow(c,x,y,55,48,'#ffb962',.17*power)
    glow(c,x,y,126,121,'#ff8b54',.13*power)
    c.restore()
    const rise=ease(28,46,f)
    for(const side of [-1,1]){
      glow(c,x+side*44,y+8,24,58,'#ff9557',.096*power)
      glow(c,x+side*36,235-18*rise,58,49,'#ff9057',(.035+.066*rise)*power)
    }
    if(soft)return
    glow(c,x,y+26,3,34,'#ffbb72',.19*rise)
    // Dust catches light at different depths. No added centre star, clock or sky transition.
    for(let i=0;i<52;i++){
      const t=clamp((f-13-24*noise(i))/(22+12*noise(i+79)))
      if(!t||t===1)continue
      const r=noise(i+119)
      const px=x+(i%2?-1:1)*(49+r*131)+sin(5*t+i)*8,py=392+31*noise(i+83)-166*t
      const alpha=sin(PI*t)*power*(.25+.44*noise(i+63))
      if(i%4===0)glow(c,px,py,8,8,'#ffbd65',.36*alpha)
      sparkle(c,px,py,.8+noise(i+99)*3.1,'#ffcd86',alpha,.15)
    }
  })
  return {origin:[x,y],power}
}
async function render(){
  assert(['Amilia','Prayer'].includes(id))
  const back=id==='Amilia'?await loadImage(path.join(root,'src/resource/AuraTools/GUI/Masters/SkillCinematics/Amilia/Direction/Verso.png')):null
  const c=createCanvas(W,H).getContext('2d'),trace=[]
  c.imageSmoothingQuality='high'
  const a=c.createImageData(W,H),b=c.createImageData(W,H)
  const src=['Plate','Detail'].map(n=>fs.openSync(file(n+'.rgba'),'r'))
  const out=['Action','Final','Soft'].map(n=>fs.openSync(file(n+'.rgba'),'wx'))
  try{
    for(let frame=0;frame<48;frame++){
      for(const [fd,im] of [[src[0],a],[src[1],b]])assert.equal(fs.readSync(fd,im.data),im.data.length)
      restore(a,b,frame)
      fs.writeSync(out[0],a.data)
      const row={frame}
      for(const soft of [false,true]){
        // The plate is already in device pixels. Transform only the vector overlay.
        c.resetTransform()
        c.putImageData(a,0,0)
        c.save();c.scale(S,S)
        row[soft?'soft':'full']=back?selection(c,frame,soft,back):prayer(c,frame,soft)
        c.restore()
        fs.writeSync(out[soft?2:1],c.getImageData(0,0,W,H).data)
      }
      trace.push(row)
    }
  }finally{for(const fd of [...src,...out])fs.closeSync(fd)}
  fs.writeFileSync(file('Track.json'),JSON.stringify(trace))
}
render().catch(err=>{console.error(err);process.exitCode=1})
