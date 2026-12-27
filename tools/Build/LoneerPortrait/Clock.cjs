// Each source has its own occlusion and pocket watch. The three sections are
// movement at 1/3-stack stops, a refill burst and the battle opening.
const fs=require('node:fs'),path=require('node:path')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const out=path.resolve(__dirname,'../../../build/LoneerPortrait')
const skin=path.join(out,'publish/Skins/Starlake')
const art=path.join(out,'Clock')
fs.mkdirSync(art,{recursive:true})
const edge=384,px=edge*edge,stops=36,refill=12,opening=18,steps=stops+refill+opening
const tau=Math.PI*2, cx=141,cy=123
const angle=n=>-Math.PI/2-n*13*Math.PI/180
function ring(g,r,color,width){
  g.strokeStyle=color;g.lineWidth=width
  g.beginPath();g.arc(0,0,r,0,tau);g.stroke()
}
function diamond(g,x,y,r,fill){
  g.fillStyle=fill;g.beginPath()
  for(let i=0;i<8;i++){
    const n=i%2?r*.27:r,a=i*tau/8
    g.lineTo(x+n*Math.cos(a)*.75,y+n*Math.sin(a))
  }
  g.closePath();g.fill()
}
function spoke(g,a,r1,r2,width,color){
  g.strokeStyle=color;g.lineWidth=width
  g.beginPath();g.moveTo(Math.cos(a)*r1,Math.sin(a)*r1)
  g.lineTo(Math.cos(a)*r2,Math.sin(a)*r2);g.stroke()
}
function dial(step){
  const canvas=createCanvas(edge,edge),g=canvas.getContext('2d')
  g.translate(cx,cy)
  const level=step/3
  const glow=g.createRadialGradient(0,0,30,0,0,89)
  glow.addColorStop(0,'#4488cf09');glow.addColorStop(.8,'#b7ccfa29');glow.addColorStop(1,'#66c0ee00')
  g.fillStyle=glow;g.fillRect(-90,-90,180,180)
  ring(g,81,'#ba90659c',2.7);ring(g,81,'#ffedafde',1.2)
  ring(g,77,'#ffe1a68a',.8);ring(g,68,'#f4ce8ccd',.85);ring(g,65,'#fff5c85c',.65)
  ring(g,39,'#fbe1aa66',.7)
  ring(g,16,'#d7e0ffa3',.8)
  for(let k=0;k<8;k++){
    g.save();g.rotate(k*tau/8)
    g.strokeStyle='#f6cd816b';g.lineWidth=.68
    g.beginPath();g.moveTo(9,0);g.quadraticCurveTo(39,12,62,0)
    g.quadraticCurveTo(39,-12,9,0);g.stroke()
    diamond(g,39,0,3,'#fff5cbdb')
    g.restore()
  }
  for(const group of [[[-52,-26],[-39,-34],[-29,-49],[-11,-47]],
                      [[-45,16],[-34,31],[-31,48],[-14,43],[-7,53]]]){
    g.beginPath()
    for(const [x,y] of group)g.lineTo(x,y)
    g.strokeStyle='#abd9ffa8';g.lineWidth=.72;g.stroke()
    for(const [x,y] of group)diamond(g,x,y,2.7,'#e2f6ff')
  }
  for(let k=0;k<60;k++){
    const a=k*tau/60
    spoke(g,a,k%5?74:68,77,k%5?.7:1.5,k%5?'#ffffda99':'#fff3baee')
    if(k%5===0){
      g.save();g.rotate(a)
      diamond(g,81,0,k%15?3.8:7.2,'#fdd790')
      diamond(g,81,0,k%15?2.4:5,'#fffdea')
      g.restore()
    }
  }
  // Twelve visible stones on the outer arc clear the braids and the casting arm.
  for(let i=0;i<12;i++){
    const a=angle(11.5-i)
    g.save();g.rotate(a)
    diamond(g,92,0,5.6,'#aa966ea9')
    diamond(g,92,0,4.6,'#344865e8')
    const lit=Math.max(0,Math.min(1,level-i))
    if(lit){
      g.globalAlpha=lit
      const light=g.createRadialGradient(92,0,0,92,0,8)
      light.addColorStop(0,'#ffe394a8');light.addColorStop(1,'#ffcf7200')
      g.fillStyle=light;g.fillRect(84,-8,16,16)
      diamond(g,92,0,7.6,'#ffc75f')
      diamond(g,92,0,5.8,'#fffdd2')
    }
    g.restore()
  }
  spoke(g,-2.2,0,39,1.15,'#e5c79d91')
  if(step>0){
    // Index i sits at angle(11.5-i). Aim at the last lit star, not the gap.
    const a=angle(12.5-level)
    spoke(g,a,-10,76,2.7,'#b68043bf')
    spoke(g,a,-11,76,1.32,'#fff8d2')
    g.save();g.rotate(a)
    diamond(g,72,0,4.1,'#ffe5a2')
    diamond(g,72,0,2.5,'#fffee7')
    g.restore()
  }
  diamond(g,0,0,9,'#f8bf62')
  diamond(g,0,0,7,'#fff8d6')
  return canvas
}
const clamp=x=>Math.min(1,Math.max(0,x))
const smooth=x=>clamp(x)**2*(3-2*clamp(x))
const pulse=t=>Math.sin(Math.PI*clamp(t))
function spark(g,x,y,r){
  const light=g.createRadialGradient(x,y,0,x,y,2*r)
  light.addColorStop(0,'#fffbd9ff');light.addColorStop(.29,'#ffe1a799')
  light.addColorStop(.7,'#ffb86b37');light.addColorStop(1,'#ffc88200')
  g.fillStyle=light;g.fillRect(x-2*r,y-2*r,4*r,4*r)
  diamond(g,x,y,r,'#ffe39c');diamond(g,x,y,r*.75,'#fffef1')
}
// The burst leaves the twelve exterior markers unlit. Only real levels may
// light them. A wave of stardust first expands, then folds into the dial.
function renewal(g,t){
  const power=pulse(t)**.75, radius=22+65*power
  g.save();g.translate(cx,cy)
  g.globalAlpha=power
  for(let i=0;i<12;i++){
    const a=i*tau/12+t*.64
    const r=radius-(i%2)*13
    spoke(g,a,r-12,r,1,'#fff2bf')
    diamond(g,r*Math.cos(a),r*Math.sin(a),5+3*power,'#fff6cc')
  }
  ring(g,radius,'#ffe6a9',1.6)
  ring(g,20+65*smooth(t),'#d2eeff',1)
  g.rotate(t*Math.PI/2)
  spark(g,0,0,13+17*power);g.restore()
}
const dialBase=dial(0)
function layer(step){
  if(step<=stops)return dial(step)
  const canvas=createCanvas(edge,edge),g=canvas.getContext('2d')
  if(step<=stops+refill){
    g.drawImage(dialBase,0,0)
    renewal(g,(step-stops)/(refill+1))
  }else{
    // Two tips sweep from the pendulum toward the top of the dial.
    const t=(step-stops-refill)/opening, sweep=smooth((t-.24)/.73)
    if(sweep>0){
      g.save();g.translate(cx,cy)
      const a=Math.PI/2-Math.PI*sweep,b=Math.PI/2+Math.PI*sweep
      g.save()
      if(sweep<1){
        g.beginPath();g.moveTo(0,0);g.arc(0,0,111,a,b);g.closePath();g.clip()
      }
      g.drawImage(dialBase,-cx,-cy);g.restore()
      for(const tip of [a,b])spark(g,81*Math.cos(tip),81*Math.sin(tip),2+9*pulse(sweep))
      spark(g,0,0,6+13*pulse(sweep))
      g.restore()
    }
  }
  return canvas
}
const layers=Array.from({length:steps+1},(_,i)=>layer(i))
function compose(frame,step,watch){
  const canvas=createCanvas(edge,edge),g=canvas.getContext('2d')
  g.drawImage(layers[step],0,0);g.drawImage(frame,0,0)
  const [x,y,radius=13]=watch
  const light=g.createRadialGradient(x,y,0,x,y,10)
  light.addColorStop(0,'#ffffe299');light.addColorStop(1,'#fbcb8000')
  g.fillStyle=light;g.fillRect(x-10,y-10,20,20)
  diamond(g,x,y,3.3,'#fffede')
  if(step>stops+refill){
    const t=(step-stops-refill)/opening
    const point=u=>[x+(cx-x)*u, y+(cy+81-y)*u+9*Math.sin(u*Math.PI)]
    const progress=smooth((t-.07)/.31)
    g.save()
    for(let i=0;i<9;i++){
      const u=progress-i/14
      if(u<=0)continue
      const [sx,sy]=point(u)
      g.globalAlpha=(1-i/9)*(1-smooth((t-.32)/.18))
      if(!i)spark(g,sx,sy,6)
      else diamond(g,sx,sy,4-i*.32,'#fff2aa')
    }
    g.restore()
    spark(g,x,y,3+(radius-3)*pulse(t*1.7))
  }else if(step>stops){
    spark(g,x,y,4+(Math.min(11,radius)-4)*pulse((step-stops)/(refill+1)))
  }else if(step%3!==0){
    spark(g,x,y,step%3===2?5.4:4.6)
  }
  return canvas
}
function rgba(canvas){
  const data=canvas.getContext('2d').getImageData(0,0,edge,edge).data
  const row=4*edge,result=Buffer.alloc(px*4)
  for(let i=0;i<edge;i++)result.set(data.subarray(i*row,(i+1)*row),(edge-1-i)*row)
  return result
}
const atlas=require('./FrameTiles.cjs')(edge)
// Fit the moving gold rim at subpixel precision. The blue face changes
// brightness with the glass highlight, so its centre of colour is unstable.
function watchCentre(pixels){
  const rim=[]
  for(let y=188;y<=202;y++)for(let x=199;x<=217;x++){
    const i=4*(y*edge+x)
    const gold=clamp((pixels[i]-pixels[i+2]-14)/55)
    if(gold)rim.push([x+.5,y+.5,gold])
  }
  let best=0,centre
  for(let y=193;y<=198;y+=.25)for(let x=205;x<=212;x+=.25){
    let score=0
    for(const [u,v,w] of rim){
      const e=Math.hypot((u-x)/5.05,(v-y)/5.35)-1
      score+=w*Math.exp(-e*e*22)
    }
    if(score>best){centre=[x,y];best=score}
  }
  if(best<10)throw Error('Cannot locate the moving pocket watch')
  return centre
}
async function build(){
  const states=Array.from({length:72},(_,i)=>['Idle/'+String(i+1).padStart(3,'0')])
  // With the caster leaning forward the watch is just above the lower skirt.
  states.push(['Attack',[215,222,8]],['Skill',[223,187]],['Defend',[210,202]],['Hit',[208,190]])
  for(const [id,fixedWatch] of states){
    const image=await loadImage(fs.readFileSync(path.join(skin,id+'.png')))
    const probe=createCanvas(edge,edge).getContext('2d')
    probe.drawImage(image,0,0)
    const pixels=probe.getImageData(0,0,edge,edge).data
    const watch=fixedWatch||watchCentre(pixels)
    for(let i=0;i<12;i++){
      const a=angle(11.5-i),x=Math.round(cx+92*Math.cos(a)),y=Math.round(cy+92*Math.sin(a))
      for(let dx=-5;dx<=5;dx++)for(let dy=-5;dy<=5;dy++)
        if(dx*dx+dy*dy<=25&&pixels[4*((y+dy)*edge+x+dx)+3]>25)throw Error(id+' obscures marker '+i)
    }
    for(let step=1;step<=steps;step++){
      const c=compose(image,step,watch)
      atlas.intern(rgba(c))
      if(id==='Idle/001'||(step===36&&!id.startsWith('Idle/')))
        fs.writeFileSync(path.join(art,id.split('/').pop()+'-'+step+'.png'),c.toBuffer('image/png'))
    }
  }
  atlas.save(path.join(skin,'Clock.bytes'),states.length,steps)
}
build().catch(e=>{console.error(e);process.exitCode=1})
