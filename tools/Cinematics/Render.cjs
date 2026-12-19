// Offline, deterministic review compositor. Painting, geometry and effects have separate clocks.
const {createCanvas,loadImage} = require('@napi-rs/canvas')
const fs = require('node:fs'), path = require('node:path')
const {once} = require('node:events')
const {spawn,spawnSync} = require('node:child_process')
const assert = require('node:assert/strict')
const {actionInputs,root,work,output,reports,targets,load,plan,take,hash,fileHash} = require('./Plan.cjs')
const ffmpeg = process.env.FFMPEG || 'ffmpeg'
const tau = 2*Math.PI, {sin,cos,abs,exp,pow,sqrt} = Math
const bound = n=>Math.min(1,Math.max(n,0))
const ease = n=>bound(n)**2*(3-2*bound(n))
const smooth = (a,b,t)=>ease((t-a)/(b-a))
const bump = x=>exp(-x*x)
const frac = x=>x-Math.floor(x)
const random = i=>frac(sin(3729.45*i+1)*8756.201)
const num = (n,size=3)=>String(n).padStart(size,'0')
const cues = (s,i)=>s.timeline[i][0]
const alpha = n=>Math.round(bound(n)*255).toString(16).padStart(2,'0')
function paint(ctx,x,y,r,color,a,stretch=1) {
  if(a<.006 || r<=0) return
  ctx.save()
  ctx.translate(x,y)
  ctx.scale(1,stretch)
  const glow=ctx.createRadialGradient(0,0,0,0,0,r)
  for(const [stop,k] of [[0,1],[.15,.65],[.4,.24],[1,0]]) glow.addColorStop(stop,color+alpha(k*a))
  ctx.fillStyle=glow
  ctx.fillRect(-r,-r,r*2,r*2)
  ctx.restore()
}
function star(ctx,x,y,r,color,strength=1,turn=0) {
  if(strength<.008 || r<=0) return
  ctx.save()
  ctx.translate(x,y)
  ctx.rotate(turn)
  ctx.globalAlpha*=bound(strength)
  ctx.fillStyle=color
  ctx.beginPath()
  for(let i=0;i<8;i++) {
    const a=i*tau/8, d=i%2?.115:1
    ctx.lineTo(cos(a)*r*d*.72,sin(a)*r*d)
  }
  ctx.closePath()
  ctx.fill()
  ctx.restore()
}
function oval(c,x,y,rx,ry,angle,color,w=1,a=0,b=tau){
  if(rx<=0 || ry<=0) return
  c.beginPath()
  c.ellipse(x,y,rx,ry,angle,a,b)
  c.strokeStyle=color
  c.lineWidth=w
  c.stroke()
}
function gradient(c,x,y,u,v,...colors) {
  const g=c.createLinearGradient(x,y,u,v)
  colors.forEach((v,i)=>g.addColorStop(i/(colors.length-1),v))
  return g
}
function dust(c,t,w,colors,count,velocity){
  for(let i=1;i<=count;i++){
    const z=random(i+300)
    const x=w*(random(i)-.5)+sin(t*1.6+i)*13*z
    const y=frac(random(i*343)-velocity*(.13+.9*z)*t/720)*720
    const r=.6+z**5*2.7, color=colors[i%colors.length]
    const k=(.14+.81*sqsin(1.6*t+2.88*i))*(.4+.6*z)
    if(z>.88) paint(c,x,y,r*5,color,.35*k)
    star(c,x,y,r*(z>.9?2.3:1),color,k,i+t*.32)
  }
}
function sqsin(x){return sin(x)**2}
function plate(c,img,width,bias=.5) {
  const scale=Math.max(width/img.width,720/img.height)
  const w=img.width*scale,h=img.height*scale
  const x=-width/2-(w-width)*bias, y=(720-h)*.48
  c.drawImage(img,x,y,w,h)
  return {x,y,w,h}
}
function cardBack(gilt) {
  const card=createCanvas(300,476), c=card.getContext('2d')
  c.translate(150,238)
  const metal=gradient(c,-128,-210,135,218,...(gilt?['#ffffcc','#e69a36','#ffffda','#f0b04a','#ffefbc']:['#fff5ff','#b974d7','#ffdfd4','#a07ad0','#ffedfc']))
  const hue=gilt?'#fabe51':'#e4a7ff'
  function rim(d,r,w) {
    c.beginPath()
    c.roundRect(-143+d,-231+d,286-2*d,462-2*d,r)
    c.strokeStyle=metal
    c.lineWidth=w
    c.stroke()
  }
  c.beginPath()
  c.roundRect(-143,-231,286,462,13)
  c.fillStyle=gradient(c,-110,-220,112,228,'#13092b',gilt?'#521734':'#2c0d54','#0c0b29')
  c.fill()
  rim(0,14,7);rim(9,10,2);rim(17,6,2)
  c.save()
  c.clip()
  for(let i=1;i<280;i++) {
    star(c,random(31*i)*270-135,random(17*i)*446-223,1+random(i)**6*6,'#fbe9ff',random(i))
  }
  c.restore()
  for(let k=0;k<4;k++){
    c.save()
    c.scale(k%2?-1:1,k<2?-1:1)
    c.strokeStyle=metal
    c.lineWidth=2.6
    for(let d of [0,7]){
      c.beginPath()
      c.moveTo(0,212-d)
      c.bezierCurveTo(72,166-d,55,82,128-d,66)
      c.bezierCurveTo(103,130,50,151,0,207-d)
      c.stroke()
    }
    oval(c,111,199,41,57,-.3,metal,2,3.04,4.97)
    star(c,99,184,20,hue)
    star(c,56,153,7,hue)
    c.restore()
  }
  paint(c,0,0,157,gilt?'#cc471c':'#8624de',.92)
  for(let k=0;k<8;k++) oval(c,0,0,55,125,k*tau/8,metal,k%2?1.4:2.5)
  for(let r of [83,91,103]) oval(c,0,0,r,r,0,metal,r===91?4:1.5)
  for(let i=0;i<36;i++)star(c,cos(i*tau/36)*97,sin(i*tau/36)*97,i%3?2.4:6,'#ffefc8')
  for(let sign of [-1,1]){
    star(c,0,sign*146,27,hue)
    oval(c,0,sign*146,17,25,0,metal,2)
  }
  star(c,0,0,103,'#ffd674',1,.7854)
  star(c,0,0,132,gilt?'#fff5be':'#fbdaff')
  star(c,0,0,81,'#321346')
  paint(c,0,0,57,hue,.92)
  star(c,0,0,50,'#ffffff')
  return card
}
const cards=[cardBack(false),cardBack(true)]
function fan(c,s,t,w,art,variant,quiet) {
  const {x,y,h,w:iw}=plate(c,art.background,w,.39)
  const px=x+iw*s.focus[0][0], py=y+h*s.focus[0][1]
  const spread=cues(s,1),choice=cues(s,2),exit=cues(s,3)
  const show=smooth(-.09,spread+.24,t), cue=smooth(choice-.27,choice+.24,t), fly=smooth(exit,s.duration-.04,t)
  const flare=bump((t-choice)/.21),fade=smooth(choice+.2,exit+.07,t)
  const scale=quiet?.18:1
  dust(c,t*scale,w,['#e2d5ff','#ffbff4','#ffebaf'],147,55)
  c.save()
  c.translate(px,py)
  c.globalCompositeOperation='screen'
  for(let j=0;j<3;j++){
    const a=-.3+.07*j+.05*sin(t*1.8*scale)
    oval(c,0,0,(295+63*j)*show,47+39*j,a,'#efb1ff'+alpha((1-fly)*show*.25),1,2.53,4.68)
  }
  paint(c,0,0,142,'#ff9ce2',.36+flare*.55)
  c.restore()
  const cx=Math.max(px-255,176-w/2),cy=337
  const chosen=2
  for(let i of [0,4,1,3,2]){
    const j=i-2, selected=i===chosen
    const f=quiet?1:smooth(-.15+.063*i,spread+.14+.063*i,t)
    const vanish=selected?fly:fade
    const cxCard=(px-17)*(1-f)+(cx+j*30+abs(j)*14)*f+sin(t*2.2+j*2)*8*scale+
      (selected?cue*46+fly*163:-fade*119)*scale
    const cyCard=py*(1-f)+(cy+86*j+j*j*6)*f+cos(t*1.7+j)*11*scale+
      (selected?cue*3+fly*350:fade*j*52)*scale
    const z=(.15+.85*f)*(selected?1.13+cue*.60+fly*.17:1-.075*abs(j))*(1-vanish*.08)
    const a=(1-vanish)*(quiet?.97:smooth(.045,.43,f))
    if(a<.01)continue
    c.save()
    c.globalAlpha=a*(selected?.94:.73)
    const ray=gradient(c,cxCard,cyCard,px,py,'#d07bff22',selected?'#ffe8b3':'#d992fb9a','#ffffff70')
    for(let k of [-1,1]){
      c.beginPath()
      c.moveTo(px,py)
      c.bezierCurveTo(px-57,py+18*k,cxCard+84,cyCard+71*k,cxCard,cyCard)
      c.strokeStyle=ray;c.lineWidth=selected?1.7:1;c.stroke()
    }
    if(selected){
      paint(c,cxCard,cyCard,189*z,'#ba6995',.59)
      paint(c,cxCard,cyCard,128*z,'#ffb71d',cue*.79)
    }
    c.translate(cxCard,cyCard)
    c.rotate(-.36+j*.28+(selected?.17*cue:.1*sin(t+j))*scale+.31*(1-f))
    const angle=selected?cue*Math.PI:.23*j+.34*sin(i+t*1.9)*scale
    c.transform(cos(angle),sin(angle)*.12,0,1,0,0)
    const size=100*z
    paint(c,0,0,size*.83,selected&&cue>.5?'#ffc751':'#a765ff',.37,1.31)
    c.drawImage(cards[Number(selected && cue>.5)],-size/2,-size*.79333,size,size*1.58666)
    c.restore()
    if(selected){
      c.save()
      c.globalCompositeOperation='screen'
      paint(c,cxCard,cyCard,225,'#ffe0a1',flare)
      paint(c,cxCard,cyCard,285,'#ffca91',flare,.038)
      star(c,cxCard,cyCard,78,'#fffddf',flare,-.21)
      for(let j=0;j<54;j++){
        const delta=t-choice, r=(delta*178+33)*(.33+random(j))
        if(delta<=0)continue
        star(c,cxCard+cos(j*6.58)*r,cyCard+sin(j*6.58)*r,1+random(j*19)**4*12,'#fff2ba',a*(1-bound(delta*.83)))
      }
      c.restore()
    }
  }
  paint(c,px,py,34,'#fcfaff',.33+flare*.36)
  star(c,px,py,24+19*flare,'#fff6ff',.83,-t*.46)
}
function streaks(c,x,y,t,amount,velocity,inward){
  for(let i=1;i<=amount;i++){
    const a=random(i*12)*tau, v=random(i*73), start=random(i*5)*.31
    const life=(t-start)/(1.3-.45*v)
    if(life<0 || life>1)continue
    const d=inward?(1-life)**1.8:1-(1-life)**1.6
    const r=51+d*(91+velocity*v)
    const k=smooth(0,.11,life)*(1-smooth(.54,1,life))
    const tone=inward?'#ff3f28':i%2?'#ffb356':'#ffefb4'
    c.save()
    c.translate(x+cos(a)*r,y+sin(a)*r+life**2*64)
    c.rotate(a)
    c.fillStyle=gradient(c,-76*v,0,13,0,tone+'00',tone+alpha(k*.32),tone+alpha(k*.95))
    c.beginPath();c.moveTo(-76*v,0);c.lineTo(4,-v*2.8);c.lineTo(13,0);c.lineTo(0,v*2.1);c.fill()
    if(i%4===0)paint(c,5,0,22,tone,k*.7,.32)
    c.restore()
  }
}
function shatter(c,s,t,w,art,variant,quiet) {
  const size=plate(c,art.background,w)
  const y=size.y+size.h*s.focus[0][1]
  const strike=cues(s,2),wave=cues(s,3),out=cues(s,4)
  const light=bump((t-cues(s,1))/.22)
  const motion=quiet?.12:1
  const hit=t-strike
  const returnLight=variant==='recoil' && !quiet ? bump((t-1.49)/.28):0
  const ring=hit<0?0:1-(1-bound(hit/.94))**2
  c.save()
  c.globalCompositeOperation='screen'
  paint(c,0,y,490,'#dd2b05',(.06+.13*light)*motion)
  for(let i=0;i<20;i++){
    c.save()
    c.translate(0,-120)
    c.rotate((random(i*3)-.5)*.52+.013*sin(t+i))
    const x=(random(i)-.5)*119
    const d=3+random(i*7)**4*21
    c.fillStyle=gradient(c,x,0,x,627,'#ffda88'+alpha((.09+.29*light)*random(i)*motion),'#ffca6000')
    c.beginPath();c.moveTo(x-d,0);c.lineTo(x+d,0);c.lineTo(x*1.52,627);c.fill()
    c.restore()
  }
  if(!quiet && hit>0){
    for(let i=0;i<3;i++){
      const r=(62+ring*693)*(1-i*.03)
      oval(c,0,y,r,r*.8,.03,'#ffc552'+alpha((1-ring)**2*(.56-i*.15)),2+i)
    }
  }
  c.restore()
  const negative=quiet?0:Math.min(1,.91*bump(hit/.071)+.61*bump((t-wave)/.072))
  const face=art.pass.getContext('2d')
  face.resetTransform()
  face.globalCompositeOperation='source-over'
  face.clearRect(0,0,1280,720)
  face.drawImage(art.mesh,0,0)
  if (negative>.004) {
    // Invert the gold highlights only. Keep local shading, darker planes and alpha.
    const image=face.getImageData(0,0,1280,720), pixels=image.data
    for(let i=0;i<pixels.length;i+=4){
      if(!pixels[i+3]) continue
      const r=pixels[i], g=pixels[i+1], b=pixels[i+2]
      const lum=(2*r+5*g+b)/8
      const amount=negative*.79*smooth(68,187,lum)
      pixels[i]+=amount*(255-r+.18*lum-r)
      pixels[i+1]+=amount*(255-g+.55*lum-g)
      pixels[i+2]+=amount*(255-b+.88*lum-b)
    }
    face.putImageData(image,0,0)
  }
  if (w>1280) {
    face.globalCompositeOperation='destination-in'
    face.fillStyle=gradient(face,0,0,1280,0,'#ffffff00','#fff','#fff','#fff','#fff','#fff','#ffffff00')
    face.fillRect(0,0,1280,720)
  }
  const glints=art.glints.getContext('2d')
  glints.globalCompositeOperation='source-over'
  glints.clearRect(0,0,720,720)
  glints.drawImage(art.original,0,0)
  glints.globalCompositeOperation='destination-in'
  const edge=glints.createRadialGradient(360,343,145,360,343,357)
  edge.addColorStop(0,'#fff');edge.addColorStop(1,'#ffffff00')
  glints.fillStyle=edge;glints.fillRect(0,0,720,720)
  c.save()
  c.globalAlpha=1-.69*smooth(out-.1,s.duration,t)
  c.drawImage(art.pass,-640,0)
  c.globalCompositeOperation='screen'
  c.globalAlpha=quiet?0:(.065+.76*smooth(.22,.73,t))*(1-smooth(out,2,t))
  c.drawImage(art.glints,-360,0)
  c.globalAlpha=1
  const flash=motion*bump(hit/.161)
  paint(c,0,409,316,'#ff9917',flash*.84)
  paint(c,0,417,420,'#ffe9a6',flash,.044)
  paint(c,0,408,143,'#fffcdc',flash*.92)
  if(!quiet){
    const x=-68+68*smooth(0,.58,t)
    star(c,x,459,57,'#fffac2',light,-.2)
    paint(c,x,465,88,'#ff9135',light*.69)
    streaks(c,0,y,hit,167,773,false)
    if(variant==='outward'){
      const r=74+785*smooth(.82,1.73,t), crest=bump((t-1.31)/.264)
      paint(c,0,y+51,668,'#ffc33d',.88*crest,.047)
      for (const [d,line,fade] of [[1,16,.17],[1,4,.94],[.94,1,.77],[1.05,2,.47]]) {
        oval(c,0,y,r*d,r*.48*d,-.084,'#ffde7c'+alpha(fade*crest),line)
      }
      for(let j=0;j<24;j++){
        const a=j*tau/24-.084
        star(c,cos(a)*r,sin(a)*r*.48-.08*cos(a)*r,15,'#fff0b2',crest)
      }
    }
    if(variant==='recoil'){
      streaks(c,0,y,t-wave+.15,142,598,true)
      const turn=bump((t-1.30)/.26)
      const r=(1-smooth(wave,1.65,t))*513+12
      oval(c,0,y,r,r,.1,'#ff5639'+alpha(turn*.84),4)
      oval(c,0,y,r,r,.1,'#fa1b14'+alpha(turn*.22),22)
      for(let arm=0;arm<5;arm++) {
        c.save()
        c.translate(0,y)
        c.rotate(arm*tau/5-t*3.14)
        c.beginPath()
        for(let j=0;j<42;j++){
          const u=j/41, d=r+u*u*221, theta=u*1.52
          c.lineTo(cos(theta)*d,sin(theta)*d)
        }
        c.lineWidth=3.8
        c.strokeStyle=gradient(c,r,0,r,212,'#fff2af'+alpha(turn),'#fa240d'+alpha(turn),'#f2110900')
        c.stroke()
        c.restore()
      }
      paint(c,0,y+15,438,'#ff0a1a',returnLight*.86)
      paint(c,0,y,547,'#ff3910',returnLight,.037)
      paint(c,0,y,108,'#ff6121',returnLight)
      star(c,0,y,61,'#ffdf9f',returnLight,-t*2.4)
    }
  }
  dust(c,t*motion,w,['#ffa455','#ffe09a','#ff6534'],239,-90)
  c.restore()
}
function oneShot(c,s,t,w,art,variant,quiet){
  const k=Math.min(1.045,(w-8)/1164), f=quiet?.14:1
  const light=bump((t-cues(s,2))/.27), answer=bump((t-cues(s,4)-.11)/.16)
  c.fillStyle=gradient(c,0,0,0,720,'#020313','#0f2351','#436ca3','#0b2043','#030617')
  c.fillRect(-w/2,0,w,720)
  c.save()
  c.globalCompositeOperation='screen'
  for(let i=1;i<470;i++){
    const x=(random(i*5)-.5)*w,y=random(i*91)*720
    const brightness=.3+sqsin(i*1.9+t*1.1*f)*.51
    star(c,x,y,.4+random(i)**5*4,'#e0eaff',brightness)
  }
  for(let i=0;i<62;i++) {
    const x=(random(i*31)-.5)*w
    paint(c,x,323+121*sin(x*.0052)+41*cos(i*19+t*.4*f),83,'#4b98cc',.102)
  }
  c.restore()
  c.save()
  c.translate(0,360)
  c.scale(k,k)
  c.translate(-640,-360)
  c.drawImage(art.rig,0,0)
  c.globalCompositeOperation='screen'
  const px=s.focus[0][0]*1280,py=s.focus[0][1]*720-6*light
  const y=s.focus[2][1]*720
  paint(c,px,py,216,'#ffd877',.07+light*f*.48)
  paint(c,px,py,180,'#fff3c2',.85*light*f,.035)
  star(c,px,py,66,'#fffcde',light*f,(t-1)*.69)
  // The travelling filament remains to the left of the actor's eyes.
  const fall=smooth(cues(s,2),cues(s,4)-.08,t)
  if(!quiet && fall>0 && fall<1){
    for(let i=0;i<94;i++){
      const u=fall-i*.0035
      if(u<0)continue
      const x=px+(640-px)*u-221*sin(u*Math.PI),h=py+(y-py)*u
      const a=(1-i/94)**2
      paint(c,x,h,13,'#a0dcff',a*.26)
      star(c,x,h,i?3:23,'#fff4d6',a)
    }
  }
  paint(c,640,y,314,'#56bfff',(.09+answer*.79)*f,.265)
  paint(c,640,y,255,'#ffe4b6',answer*f,.035)
  for(let i=0;i<5;i++) {
    const u=t-cues(s,4)+.08-.084*i
    if(u<=0)continue
    const r=14+(1-(1-bound(u/.91))**2)*288
    oval(c,640,y,r,r*.094,0,'#cdfaff'+alpha(.88*bump((u-.21)/.25)*f),2.1)
  }
  c.restore()
  dust(c,t*f,w,['#a2d3ff','#fffbe8','#ffd38e'],119,15)
}
const renderers={fan,shatter,oneShot}
async function prepare(s) {
  const art={}
  if(s.art.plate) art.background=await loadImage(path.join(s.base,s.art.plate))
  if(s.strategies.action==='shatter'){
    art.pass=createCanvas(1280,720)
    art.glints=createCanvas(720,720)
  }
  return art
}
async function layers(s,art,frame){
  if(s.strategies.action==='shatter'){
    art.mesh=await loadImage(path.join(work,'Crown',num(frame+1,4)+'.png'))
    art.original=await loadImage(path.join(work,'Original',num(frame)+'.png'))
  }
  if(s.strategies.action==='oneShot') art.rig=await loadImage(path.join(work,'Frames',num(frame)+'.png'))
}
function draw(canvas,s,t,art,cut){
  const w=canvas.width,c=canvas.getContext('2d')
  c.save()
  c.translate(w/2,0)
  renderers[s.strategies.action](c,s,t,w,art,cut.variation,cut.lessMotion)
  const fade=c.createRadialGradient(0,348,287,0,339,Math.hypot(w/2,385))
  fade.addColorStop(0,'#05031a00')
  fade.addColorStop(.68,'#0301131a')
  fade.addColorStop(1,'#030012a6')
  c.fillStyle=fade
  c.fillRect(-w/2,0,w,canvas.height)
  c.restore()
}
function readReport(file) { return JSON.parse(fs.readFileSync(file,'utf8')) }
function verifySource(s){
  const inputs=actionInputs(s)
  if(s.strategies.action==='shatter'){
    const dir=path.join(work,'Crown')
    const stamp=readReport(path.join(dir,'Source.json'))
    assert.deepEqual(inputs,[stamp.source,stamp.generator],'Re-render the changed crown scene')
    assert.equal(stamp.frames.length,60)
    stamp.frames.forEach((digest,i)=>assert.equal(fileHash(path.join(dir,num(i+1,4)+'.png')),digest,'Invalid crown frame '+(i+1)))
    return hash(stamp)
  }
  if(s.strategies.action==='oneShot'){
    const stamp=readReport(path.join(work,'PrayerSource.json'))
    assert.deepEqual(inputs,stamp.sources,'Re-render the changed motion')
    assert.equal(fileHash(path.join(work,'Prayer.mov')),stamp.movie,'Invalid motion film')
    return hash(stamp)
  }
  return hash(inputs)
}
function extract(movie,directory,size,count){
  const dir=path.join(work,directory)
  fs.mkdirSync(dir,{recursive:true})
  const proc=spawnSync(ffmpeg,['-nostdin','-y','-v','error','-progress','pipe:1','-i',movie,'-vf','fps=30,scale='+size+':flags=lanczos',
    '-start_number','0',path.join(dir,'%03d.png')],{encoding:'utf8',stdio:['ignore','pipe','inherit']})
  if(proc.status!==0)throw proc.error||Error('Layer extraction failed')
  const produced=[...proc.stdout.matchAll(/^frame=(\d+)/gm)].at(-1)
  assert.equal(Number(produced?.[1]),count,'Unexpected number of decoded layers')
}
async function compose(s,name,cut,preview,source) {
  const digest=plan(s).nodes.compose.digest
  const posters=new Map()
  const dest=preview?path.join(output,'probe'):output
  fs.mkdirSync(dest,{recursive:true})
  const art=await prepare(s), canvas=createCanvas(...targets.standard)
  const file=path.join(work,name+'.partial.mp4')
  const total=Math.round(30*s.duration)
  assert(cut && cut.shot===s.id)
  let pipe,done
  if(!preview){
    pipe=spawn(ffmpeg,['-nostdin','-y','-loglevel','error','-f','rawvideo','-pixel_format','rgba','-video_size','1280x720','-framerate','30',
      '-i','pipe:0','-an','-c:v','libx264','-preset','fast','-crf','14','-pix_fmt','yuv420p','-movflags','+faststart',file],
      {stdio:['pipe','ignore','inherit']})
    done=once(pipe,'close')
  }
  const key=name==='CrownRecoil'?44:s.poster
  try {
    for(let i=0;i<total;i++) {
      if(preview && i!==key)continue
      // Quiet cuts hold an intact pose and replace flash or rapid motion with a soft light.
      const n=cut.lessMotion?s.poster:i
      if(!cut.lessMotion||!i||preview)await layers(s,art,n)
      const time=i/30
      draw(canvas,s,time,art,cut)
      if(i===key){
        posters.set(name+'.png',canvas.toBuffer('image/png'))
        if(name===s.id){
          for(const [shape,size] of Object.entries(targets)){
            if(shape==='standard')continue
            const other=createCanvas(...size)
            draw(other,s,time,art,cut)
            posters.set(name+'-'+shape+'.png',other.toBuffer('image/png'))
          }
        }
      }
      if(pipe && !pipe.stdin.write(Buffer.from(canvas.data())))await once(pipe.stdin,'drain')
    }
  } finally {
    if(pipe)pipe.stdin.end()
  }
  const finalFile=path.join(dest,name+'.mp4')
  if(!preview){
    if((await done)[0]!==0)throw Error('Encoding failed')
    const probe=spawnSync(process.env.FFPROBE||path.join(path.dirname(ffmpeg),'ffprobe'),[
      '-v','error','-count_frames','-show_entries','stream=nb_read_frames','-of','csv=p=0',file],{encoding:'utf8'})
    assert.equal(Number(probe.stdout),total,'Incomplete encoded clip')
    const current=load().find(x=>x.id===s.id)
    assert.equal(plan(current).nodes.compose.digest,digest,'Inputs changed during composition')
    assert.equal(verifySource(s),source,'Source changed during composition')
    const record={name,cut,digest,source,take:hash([digest,source,cut]),video:fileHash(file),frames:total,
      posters:Object.fromEntries([...posters].map(([name,bytes])=>[name,hash(bytes)]))}
    fs.renameSync(file,finalFile)
    fs.writeFileSync(path.join(reports,name+'.json'),JSON.stringify(record,null,2))
  }
  for(const [name,bytes] of posters)fs.writeFileSync(path.join(dest,name),bytes)
  console.log(name,preview?'poster':finalFile)
}
async function main(){
  const args=process.argv.slice(2)
  fs.mkdirSync(output,{recursive:true});fs.mkdirSync(reports,{recursive:true})
  const selected=args.filter(s=>!s.startsWith('--'))
  const shots=load().filter(s=>!selected.length||selected.includes(s.id))
  if(!shots.length)throw Error('No matching shot')
  for (const s of shots){
    const crown=s.strategies.action==='shatter'
    const source=verifySource(s)
    if(crown)extract(path.join(root,s.input.movie),'Original','720:720',60)
    if(s.strategies.action==='oneShot')extract(path.join(work,'Prayer.mov'),'Frames','1280:720',75)
    const receipt={confirmed:true,subject:s.subject,evidence:s.input.receipt,origin:s.slot,
      actor:'sample',beneficiary:'sample',operation:'take1',completedOperation:'take1'}
    const preview=args.includes('--posters')
    await compose(s,s.id,take(s,{...receipt,hadCrown:true}),preview,source)
    if(crown) {
      await compose(s,'CrownRecoil',take(s,{...receipt,hadCrown:false}),preview,source)
      await compose(s,'CrownNeutral',take(s,receipt),preview,source)
      await compose(s,'CrownQuiet',take(s,receipt,true),preview,source)
    }
  }
}
module.exports={verifySource,draw}
if(require.main===module) main().catch(err=>{console.error(err);process.exitCode=1})
