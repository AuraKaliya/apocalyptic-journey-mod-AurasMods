// Draw secondary effects on the actual performances. Frame numbers use the 24 fps delivery clock.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const {root}=require('./Plan.cjs')
const W=1024,H=576,N=48,TAU=2*Math.PI
const [shot,folder]=process.argv.slice(2)
const file=s=>path.join(folder,s)
const {sin,cos,exp,abs,pow}=Math
const clamp=n=>Math.max(0,Math.min(n,1)),mix=(a,b,f)=>a+(b-a)*f
function smooth(a,b,t){const x=clamp((t-a)/(b-a));return x*x*(3-2*x)}
function rand(i){const x=sin(429.55*i+361.5)*18732.68;return x-Math.floor(x)}
const bell=t=>exp(-t*t)
function surface(){
  return createCanvas(W,H).getContext('2d')
}
const raw=surface(),output=surface(),mist=surface(),trace=[]
function light(c,x,y,rx,ry,color,level){
  if(level<.002)return
  c.save()
  c.translate(x,y);c.scale(rx,ry)
  const g=c.createRadialGradient(0,0,0,0,0,1)
  g.addColorStop(0,color);g.addColorStop(.24,color+'94');g.addColorStop(.57,color+'2b');g.addColorStop(1,color+'00')
  c.fillStyle=g;c.globalAlpha=clamp(level);c.fillRect(-1,-1,2,2);c.restore()
}
function glint(c,x,y,r,ink,alpha,angle=0){
  if(alpha<.003||r<.2)return
  c.save();c.translate(x,y);c.rotate(angle);c.globalAlpha=clamp(alpha)
  c.beginPath()
  for(let i=0;i<8;i++){
    let a=i*TAU/8,s=i%2?r*.115:r
    c.lineTo(cos(a)*s*.81,sin(a)*s)
  }
  c.closePath();c.fillStyle=ink;c.fill();c.restore()
}
function add(c,fn){
  c.save();c.globalCompositeOperation='lighter';fn();c.restore()
}
function stroke(c,coords,color,alpha,width){
  c.save();c.globalAlpha=clamp(alpha);c.beginPath();c.moveTo(...coords[0])
  for(let p of coords.slice(1))c.lineTo(...p)
  c.strokeStyle=color;c.lineWidth=width;c.stroke();c.restore()
}
function anchor(track,f){
  for(let i=1;i<track.length;i++){
    const [b,x,y]=track[i],[a,u,v]=track[i-1]
    if(f<=b){const t=clamp((f-a)/(b-a));return [mix(u,x,t),mix(v,y,t)]}
  }
  return track.at(-1).slice(1)
}
function amilia(c,f,back){
  const [x,y]=anchor([[0,658,328],[7,590,314],[10,563,309],[12,545,309],[14,534,311],
                      [16,523,312],[18,511,314],[20,490,316],[22,470,325],[24,456,331],[26,443,334],
                      [29,440,336],[34,439,338],[39,437,348],[47,438,361]],f)
  const pulse=smooth(8,17,f)*smooth(39,21,f),chosen=smooth(27,35,f)
  add(c,()=>{
    light(c,x,y,69,69,'#ff78fb',pulse*.51);light(c,x,y,90,4,'#ffacf8',pulse*.7)
    glint(c,x,y,20,'#fff5c2',pulse,-.13)
  })
  const poses=[]
  // Far cards depart first. The chosen back stays visible throughout its movement toward the viewer.
  for(const i of [-2,-1,2,1,0]){
    const age=(f-(13+[0,1,3,4,2][i+2]))/13
    if(age<=0)continue
    const u=1-pow(1-clamp(age),2.25)
    const focus=i===0?chosen:0
    const tx=249+i*(74+chosen*2),ty=159+i*i*13+focus*16+3*sin(.18*f+i)
    const cx=mix(x,tx,u)-42*sin(u*Math.PI),cy=mix(y,ty,u)-52*sin(u*Math.PI)
    const a=mix(-.74,i*.168,u)+sin(.2*f+i)*u*.018
    const depth=mix(.1,1,u)+focus*.48,ww=70*depth,hh=ww*back.height/back.width
    const yaw=(1-u)*1.26-i*.096
    poses.push({i,cx,cy,ww,hh,a,yaw,focus,opacity:smooth(0,.22,age)})
    if(f<36)add(c,()=>{
      const fade=smooth(.1,.45,age)*smooth(1.37,.62,age)
      const points=[]
      for(let t=0;t<=20;t++){
        const s=t/20*u
        points.push([mix(x,tx,s)-42*sin(s*Math.PI),mix(y,ty,s)-52*sin(s*Math.PI)])
      }
      stroke(c,points,'#be70fe',fade*.72,1.3)
      for(let j=0;j<18;j++){
        const [px,py]=points[Math.floor(rand(35*i+j)*21)]
        glint(c,px+rand(j)*9-4,py+rand(5*j+2)*28-14,rand(3*i+j)*4,'#f7cdff',fade*rand(j+f)*.8)
      }
    })
  }
  for(const p of poses){
    const {i,cx,cy,ww,hh,a,yaw,focus,opacity}=p
    if(focus>0)add(c,()=>light(c,cx,cy,138,155,'#ffa949',focus*.39))
    c.save();c.translate(cx,cy);c.rotate(a);c.scale(cos(yaw),1)
    c.globalAlpha=opacity
    c.shadowColor=i===0&&focus>.1?'#ffae31':'#d68dffbb';c.shadowBlur=7+19*focus
    c.drawImage(back,-ww/2,-hh/2,ww,hh)
    c.shadowBlur=0
    if(i!==0){c.fillStyle='rgba(16,5,33,'+(.31*chosen)+')';c.fillRect(-ww/2,-hh/2,ww,hh)}
    c.lineWidth=1+focus*2.4;c.strokeStyle=focus>.12?'#ffe69c':'#e4baff'
    c.strokeRect(-ww/2,-hh/2,ww,hh)
    if(focus>0)add(c,()=>{
      c.strokeStyle='#ed9a3f';c.globalAlpha=focus;c.lineWidth=1
      c.strokeRect(-ww/2-4,-hh/2-4,ww+8,hh+8)
      for(let side of [-1,1]){
        glint(c,side*ww/2,-hh/2,11,'#ffdd7d',focus)
        glint(c,-side*ww/2,hh/2,8,'#ffda80',focus)
      }
      light(c,0,0,40,53,'#ffbb4d',.41*focus)
      const sweep=clamp((f-29)/11)
      light(c,(sweep-.5)*ww,-hh/2,29,6,'#ffde63',sin(Math.PI*sweep))
    })
    c.restore()
  }
  return {count:poses.length,highlighted:poses.filter(p=>p.focus>.12).length,origin:[x,y],
          cards:poses.map(({i,cx,cy,ww,hh,a,yaw})=>{
            const dx=(ww*cos(yaw)*abs(cos(a))+hh*abs(sin(a)))/2
            const dy=(hh*abs(cos(a))+ww*cos(yaw)*abs(sin(a)))/2
            return {i,bounds:[cx-dx,cy-dy,cx+dx,cy+dy].map(Math.round)}
          })}
}

function prayer(c,f){
  // The H3 plate already contains the star. Only reflect its existing light, no second emitter.
  const [x,y]=anchor([[0,585,377],[14,584,368],[20,585,351],[28,585,340],[36,585,332],[47,585,299]],f)
  // Compress the warm spill around the opening fingers, protecting the white star itself.
  const spill=smooth(9,14,f)*smooth(23,17,f)
  if(spill>0){
    const patch=c.getImageData(506,280,158,138),data=patch.data
    for(let j=0;j<138;j++)for(let i=0;i<158;i++){
      const p=4*(158*j+i)
      const falloff=bell((i-79)/43)*bell((j-67)/44)
      const strength=falloff*spill*smooth(129,187,data[p+1])*.30
      for(let k=0;k<3;k++)data[p+k]=mix(data[p+k],255*pow(data[p+k]/255,2.55),strength)
    }
    c.putImageData(patch,506,280)
  }
  const lit=smooth(19,29,f)
  add(c,()=>{
    light(c,x,y-14,136,134,'#ffad6b',.118*lit)
    light(c,x,241,95,60,'#ff986f',.062*lit)
    for(let i=1;i<=17;i++){
      const t=f-14-rand(i)*19
      if(t<0)continue
      const age=clamp(t/28)
      glint(c,x+(i%2?1:-1)*(45+rand(i+32)*64)+sin(i+t*.04)*5,372-125*age,
            1+3*rand(i+154),'#ffdc9c',sin(Math.PI*age)*.64*lit,.1)
    }
  })
  return {reflection:lit}
}

function shatterPlate(plate,facet){
  // The rendered facets retain the exact silhouette. Only corresponding surfaces take H3 colour.
  const a=plate.data,b=facet.data
  for(let p=0;p<a.length;p+=4){
    const coverage=b[p+3]/255
    const blend=coverage*.64*smooth(190,34,abs(b[p]-a[p])+abs(b[p+1]-a[p+1]))
    for(let k=0;k<3;k++)a[p+k]=coverage*mix(b[p+k],a[p+k],blend)
    a[p+3]=255
  }
}
function ring(c,x,y,progress,radius,aspect,strength){
  if(progress<=0||progress>=1)return
  const r=radius*(1-pow(1-progress,2)),level=strength*pow(1-progress,1.39)
  c.save();c.translate(x,y);c.scale(1,aspect)
  for(const [width,opacity,rgb,offset] of [[55,.23,'#ff661c',0],[17,.56,'#ffaa3a',0],
                                         [4,1,'#fff5bc',0],[2,.73,'#ffcc69',-11],[1.4,.73,'#ffbe6a',8]]){
    c.globalAlpha=clamp(opacity*level)
    c.strokeStyle=rgb;c.lineWidth=width;c.beginPath();c.arc(0,0,Math.max(1,r+offset),0,TAU);c.stroke()
  }
  for(let i=0;i<225;i++){
    const angle=TAU*rand(i),s=rand(i+203)
    const tip=r+12+s*52,start=r-5-rand(i+439)*15
    stroke(c,[[start*cos(angle),start*sin(angle)],[tip*cos(angle),tip*sin(angle)]],
           '#ffcb70',level*rand(421+i)*.7,.7+1.6*s)
  }
  c.restore()
}
function rays(c,n){
  const t=(n-13)/24
  if(t<=0)return
  const drift=.38*t+.28*(1-exp(-7*t))
  const center=351
  for(let i=1;i<=530;i++){
    const a=rand(i+123)*TAU
    const rate=rand(i+321),s=rand(i+1554)
    const distance=22+drift*(80+rate*1110)
    const qx=cos(a),qy=sin(a)*.74
    const x=512+distance*qx, y=center+distance*qy+57*t*t-100*t
    if(x<-90||y<-70||x>W+90||y>H+80)continue
    const fade=smooth(0,.15,t)*smooth(1.7,.62,t)*(.4+.6*pow(sin(s*25+t*9),4))
    const len=pow(rate,3)*146*exp(-t*4.6)+3
    if(i%3===0||n<23)stroke(c,[[x-len*qx,y-len*qy],[x,y]],'#ff963a',fade*.53,.42+s*1.2)
    if(i%6===0)light(c,x,y,11,11,'#ff8b18',fade*.38)
    if(i%9===0)glint(c,x,y,3+6*s,'#ffdf8a',fade*1.12,a)
    else {
      c.globalAlpha=clamp(fade*1.7);c.fillStyle=s>.48?'#ffefb7':'#feaa59'
      c.fillRect(x,y,.66+s*1.45,.66+s*1.45)
    }
  }
}
function crown(c,n){
  const inv=(n===11?.93:n===12?.12:0)
  const hit=bell((n-9)/1.68),burst=bell((n-15.7)/2.25),strength=1
  const x=512,y=504
  const dust=smooth(66,38,n)
  const plate=raw.getImageData(0,0,W,H),a=plate.data
  for(let p=0;p<a.length;p+=4){
    const alpha=smooth(4,64,Math.max(a[p],a[p+1],a[p+2]))
    // Black is untouched. Only the visible surface switches polarity, once.
    for(let k=0;k<3;k++){
      const base=a[p+k],negative=255-base
      const intense=k===0?base*1.01:k===1?base*.92:base*.87
      a[p+k]=mix(intense,negative,alpha*inv)*dust
    }
  }
  c.putImageData(plate,0,0)
  add(c,()=>{
    // Light scattering follows actual shard pixels, including those crossing the frame boundary.
    mist.clearRect(0,0,W,H);mist.save()
    mist.filter='blur(8px)';mist.drawImage(c.canvas,0,0);mist.restore()
    c.globalAlpha=(.18+.16*hit*strength+.26*burst*strength)
    c.drawImage(mist.canvas,0,0);c.globalAlpha=1
    if(n<=12){
      const yy=372-102*(1-.36*Math.min(n,8)/8-.64*(Math.min(n,8)/8)**2)
      light(c,512,yy,92,124,'#f93a0f',.37+hit*.33)
      if(n<11)glint(c,512,yy-22,19,'#ffdeb0',.66)
      if(n<=8){
        const f=smooth(0,8,n)
        for(const [sx,sy] of [[512,116],[678,161],[346,161],[838,179],[186,179]]){
          const tip=sy-(372-yy)
          light(c,sx,tip-54,6,110,'#ffb946',.3*f)
          glint(c,sx,tip,9,'#fff4b4',.77,.24)
        }
      }
    }
    if(n>=8){
      const impact=hit*strength
      light(c,x,y,300,81,'#ff8d18',impact*.79)
      light(c,x,y,560,5,'#ffd664',impact*.89)
      glint(c,x,y,78,'#ffffda',impact)
      ring(c,x,y,(n-7.8)/10,755,.17,1.08)
    }
    if(n===11){
      const line=[[462,367],[485,371],[501,356],[518,368],[542,361],[560,368]]
      stroke(c,line,'#ff6724',.72*strength,6)
      stroke(c,line,'#fff2bd',strength,2.1)
    }
    if(n>=12){
      light(c,x,363,246,252,'#ff8e29',burst*.71*strength)
      light(c,x,352,73,286,'#ffde85',burst*.63*strength)
      light(c,x,351,470,7,'#ffd669',burst*.48*strength)
      ring(c,x,358,(n-13)/10,699,.72,.62)
      rays(c,n)
    }
  })
  return {invert:inv,contact:n===8,impact:Math.max(hit,burst)*strength}
}

async function run(){
  const back=shot==='Amilia'?await loadImage(path.join(root,'src/resource/AuraTools/GUI/Masters/SkillCinematics/Amilia/Direction/Verso.png')):null
  const base=fs.openSync(file('Base.rgba'),'r')
  const facet=shot==='Crown'?fs.openSync(file('Facet.rgba'),'r'):null
  const modes=['Action','Final']
  const handles=Object.fromEntries(modes.map(key=>[key,fs.openSync(file(key+'.rgba'),'wx')]))
  const sample=raw.createImageData(W,H),facetFrame=raw.createImageData(W,H)
  try{
    for(let f=0;f<N;f++){
      for(const [fd,img] of [[base,sample],[facet,facetFrame]]){
        if(fd!==null)assert.equal(fs.readSync(fd,img.data,0,img.data.length,null),img.data.length)
      }
      if(facet!==null)shatterPlate(sample,facetFrame)
      raw.putImageData(sample,0,0)
      fs.writeSync(handles.Action,sample.data)
      output.putImageData(sample,0,0)
      const cue=shot==='Amilia'?amilia(output,f,back):shot==='Crown'?crown(output,f):prayer(output,f)
      fs.writeSync(handles.Final,output.getImageData(0,0,W,H).data)
      trace.push({frame:f,...cue})
    }
  }finally{
    for(const fd of [base,facet,...Object.values(handles)])if(fd!==null)fs.closeSync(fd)
  }
  fs.writeFileSync(file('Track.json'),JSON.stringify(trace))
}
run().catch(err=>{console.error(err);process.exitCode=1})
