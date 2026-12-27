'use strict'
// All coordinates are in the final 384px game canvas. An articulated pair of
// forewings and hindwings folds in perspective around the butterfly's body.
const {createCanvas}=require('@napi-rs/canvas')
const edge=384,tau=Math.PI*2
const sat=n=>Math.max(0,Math.min(1,n))
const ease=n=>sat(n)**2*(3-2*sat(n))
const mix=(x,y,t)=>x+(y-x)*t
const {halo,glint,over,solid}=require('./Highlights.cjs')
const across=(p,r)=>ease((r-Math.abs(p))/3)
function butterfly(g,x,y,scale,theta,phase,amount){
  g.save();g.translate(x,y);g.rotate(theta);g.scale(scale,scale)
  g.globalAlpha*=amount
  halo(g,0,-1,13,'#f6b548')
  for(const side of [-1,1]){
    g.save()
    // At 12 Hz the narrowest silhouette still needs both wings to read.
    const flap=.62+.36*Math.sin(phase+side*.14)
    g.scale(side*(.125+.875*flap),1)
    g.rotate(.21*(1-flap))
    const grad=g.createLinearGradient(0,4,8,-9)
    grad.addColorStop(0,'#a45519');grad.addColorStop(.36,'#fcb439')
    grad.addColorStop(.66,'#fff8bc');grad.addColorStop(1,'#ffd05e')
    g.fillStyle=grad;g.strokeStyle='#ffe998';g.lineWidth=.82
    g.beginPath();g.moveTo(0,0);g.bezierCurveTo(1,-5,6,-9,10,-9)
    g.bezierCurveTo(10,-3,7,.3,3,.7)
    g.bezierCurveTo(9,-.4,7,5.3,4,5.5)
    g.quadraticCurveTo(.8,4,0,0);g.closePath();g.fill();g.stroke()
    g.strokeStyle='#fffde4';g.lineWidth=.82
    g.beginPath();g.moveTo(0,1);g.quadraticCurveTo(6,-3,9,-8)
    g.moveTo(1,1);g.lineTo(5,3);g.stroke()
    g.fillStyle='#ac631f'
    for(const [u,v,r] of [[7.5,-4.3,.76],[6,-2.4,.53],[5.5,1.8,.55]]){
      g.beginPath();g.arc(u,v,r,0,tau);g.fill()
    }
    g.restore()
  }
  g.strokeStyle='#fff3b4';g.lineWidth=.8
  g.beginPath();g.moveTo(-2,-4);g.lineTo(0,-2);g.lineTo(2,-4);g.moveTo(0,-2);g.lineTo(0,4);g.stroke()
  g.restore()
}
// The chest sways independently of the hat and elbows. Measure the violet
// pixels on each exported sprite instead of tying the pulse to a fixed anchor.
function brooch(src){
  let mx=0,my=0,sum=0
  for(let y=141;y<151;y++)for(let x=185;x<199;x++){
    const i=4*(y*edge+x),w=Math.max(0,src[i+2]-src[i+1]-28)*Math.max(0,src[i]-src[i+1]-4)
    mx+=w*(x+.5);my+=w*(y+.5);sum+=w
  }
  if(sum<100)throw Error('Lost the amethyst brooch')
  return [mx/sum,my/sum]
}
const paths=[
  [112,152,13,32,-.47,1.08,1,8],
  [260,133,16,25,.52,.95,2,9],
  [267,209,19,21,-.31,.86,1,10]
]
const poses={
  // Each wing group has its own trailing direction. The lower butterfly clears
  // the flying gold, the skill ring, the bright shield and the recoiling hands.
  Attack:{pin:[201,155.5],wings:[[265,111,.97,.83],[306,181,1.09,1.12],[107,201,.87,-.79]]},
  Skill:{pin:[198,145],wings:[[128,126,1.05,-.54],[276,152,.95,.43],[123,209,.83,-.83]]},
  Defend:{pin:[215,162],wings:[[131,122,.96,-.52],[316,102,1.12,.53],[332,222,.91,1.17]]},
  Hit:{pin:[181.5,144.5],wings:[[91,111,.96,-.95],[266,140,1.02,1.09],[246,210,.84,.51]]}
}
function swarm(g,a,q,id,src){
  const form=poses[id]
  for(const [k,[cx,cy,rx,ry,tilt,scale,speed,beats]] of paths.entries()){
    const t=a*speed+k*2.05+.14*Math.sin(3*a+.8*k)
    const w=ease((q-.24-k*.07)/.53)
    const [x,y,s,rot]=form?form.wings[k]:[
      mix([155,224,244][k],cx+rx*Math.sin(t),w),
      mix([191,185,238][k],cy+ry*Math.sin(t+.84)+3*Math.cos(t*2),w)-10*Math.sin(w*Math.PI),
      scale*(.67+.33*w)*(1+.09*Math.sin(t+.62)),tilt+.39*Math.cos(t)]
    if(!w)continue
    if(q===1)checkWingClearance(src,id,k,x,y,s)
    g.save();g.globalAlpha*=Math.min(1,w*1.6)
    const beat=form?1.7-k*.55:a*beats+2.11*k+w*.6+.32*Math.cos(2*t)
    for(let i=1;i<=6;i++){
      const u=i/6
      // Sample the past ellipse so that the tail banks with the butterfly.
      const prev=t-u*.93
      const dx=form ? -u*23*Math.sin(rot) : rx*(Math.sin(prev)-Math.sin(t))
      const dy=form ?  u*20*Math.cos(rot) : ry*(Math.sin(prev+.84)-Math.sin(t+.84))+3*(Math.cos(2*prev)-Math.cos(2*t))
      glint(g,x+dx+1.9*Math.sin(3*i),y+dy+1.9*Math.cos(i),(.4+1.01*(1-u))*(.87+.21*Math.sin(t+i)))
    }
    butterfly(g,x,y,s,rot,beat,w)
    g.restore()
    // Sparkle fragments bridge the silhouettes into and out of the costume.
    const spread=Math.sin(Math.PI*w)*.84
    if(spread>.01)for(let j=0;j<6;j++){
      const r=2+spread*(7+j*2.4),theta=j*tau/6+k+a
      glint(g,x+r*Math.cos(theta),y+r*Math.sin(theta),2*spread)
    }
  }
}
// At full extension leave room for the opaque wing and the costume. Flecks
// and the translucent halo may cross the outer edge of the sprite.
function checkWingClearance(src,id,k,x,y,s){
  const r=10*s
  for(let v=Math.floor(y-r);v<=y+r;v++)for(let u=Math.floor(x-r);u<=x+r;u++){
    if((u+.5-x)**2+(v+.5-y)**2<r*r && src[4*(v*edge+u)+3]>80)
      throw Error(id+' butterfly '+(k+1)+' overlaps the silhouette at '+u+','+v)
  }
}
// Select embroidery by garment edge first. Warm skin, shield facets and gold
// thread overlap in hue, especially at antialiased knees and wrists.
function hem(id,x,y){
  switch(id){
    case 'Attack':return y>=199 && x<188-(y-200)*.62
    case 'Skill':return y>=185 && (x<176-(y-185)*.41 || x>212+(y-185)*.61)
    case 'Defend':return y>=203 && x<178-(y-203)*.71
    case 'Hit':return y>=190 && x<168-(y-190)*.67
    case 'Idle':return y>=187 && (x<176-Math.max(0,y-190)*.34 || x>207+Math.max(0,y-190)*.38)
    default:throw new Error('Unknown pose '+id)
  }
}
function aureole(g,a,p){
  g.save();g.translate(192,166)
  g.globalAlpha=.81*ease(p/.24)
  for(let i=0;i<2;i++){
    const start=-2.92+i*Math.PI
    const arc=g.createLinearGradient(-84,0,84,0)
    arc.addColorStop(0,'#ffb65224');arc.addColorStop(.30,'#fff6b5d2')
    arc.addColorStop(.7,'#ffda75ae');arc.addColorStop(1,'#fca2393f')
    for(let j=0;j<2;j++){
      const r=84-j*4
      g.strokeStyle=arc;g.lineWidth=j?.59:.93
      g.beginPath();g.arc(0,0,r,start,start+p*(2.72-.25*j));g.stroke()
    }
    for(let k=0;k<13*p;k++){
      const u=start+k*.212,r=82+1.6*Math.sin(k*2.2)
      g.save()
      g.globalAlpha*=ease((13*p-k)*1.62)
      const x=r*Math.cos(u),y=r*Math.sin(u)
      glint(g,x,y,.86+.72*Math.cos(k*1.1+a)**2)
      if(k%4===2){
        // Tiny gold lozenges echo the facets of the amethyst.
        g.translate(x,y);g.rotate(u)
        g.strokeStyle='#ffe69a';g.lineWidth=.8
        g.beginPath();g.moveTo(-2,0);g.lineTo(0,3.4);g.lineTo(2,0);g.lineTo(0,-3.4);g.closePath();g.stroke()
      }
      g.restore()
    }
    const u=start+(1.44+.20*Math.sin(a+i))*p
    glint(g,84*Math.cos(u),84*Math.sin(u),3.45)
  }
  g.restore()
}
module.exports=function gild(base,id,index=0){
  const idle=id==='Idle'
  const a=index*tau/72,src=base.data
  const [x,y]=idle?brooch(src):poses[id].pin
  const layer=createCanvas(edge,edge),g=layer.getContext('2d')
  return q=>{
    const out=Buffer.from(src)
    g.clearRect(0,0,edge,edge)
    aureole(g,a,ease((q-.10)/.84))
    const back=g.getImageData(0,0,edge,edge).data
    for(let i=0;i<back.length;i+=4)if(back[i+3]>2 && src[i+3]<solid){
      const f=src[i+3]/255,b=(1-f)*back[i+3]/255
      for(let k=0;k<3;k++)out[i+k]=Math.round((src[i+k]*f+back[i+k]*b)/(f+b))
      out[i+3]=Math.round((f+b)*255)
    }
    g.clearRect(0,0,edge,edge)
    const spark=ease(q/.20)*(.61+.15*Math.sin(a*3))
    g.globalAlpha=spark;glint(g,x,y,3.7+3.2*Math.sin(Math.PI*sat(q*1.88)),'#ffadfa')
    glint(g,x+1,y-1,2.6,'#fff3d6')
    g.globalAlpha=1
    swarm(g,a,q,id,src)
    const top=g.getImageData(0,0,edge,edge).data
    for(let n=0;n<edge*276;n++){
      const i=4*n,row=n/edge|0,col=n%edge
      if(src[i+3]>60 && hem(id,col,row)){
        const red=src[i]-src[i+1],gold=src[i+1]-src[i+2]
        if(gold>15 && red+gold>35 && red<gold*1.27+4){
          const v=ease((q-.12-(row-185)/149)/.17)
          const run=Math.max(0,Math.cos(row*.108+Math.abs(col-192)*.046-a*2))
          const shine=v*(.15+.52*run**5)*ease((gold-13)/19)
          for(let k=0;k<3;k++)out[i+k]=Math.round(mix(out[i+k],[255,235,132][k],shine))
        }
      }
      if(top[i+3]<3)continue
      // Taper the stone's reflection before it reaches the chin or the
      // hand by the collar. The travelling dust stays outside the folded arms.
      if(Math.abs(col-x)<20 && Math.abs(row-y)<20){
        const dy=row+.5-y
        const v=id==='Skill' && dy>0 ? 4.6 : idle?8:7
        const palm=id==='Defend' && dy>0 ? ease((col+.5-x+5)/4) : 1
        top[i+3]=Math.round(top[i+3]*across(col+.5-x,11)*across(dy,v)*palm)
      }else if(idle && row>=159 && row<180 && src[i+3]>0){
        top[i+3]=Math.round(top[i+3]*ease((Math.abs(col-191)-20)/8))
      }
      if(top[i+3]>=3)over(out,top,i)
    }
    return out
  }
}
