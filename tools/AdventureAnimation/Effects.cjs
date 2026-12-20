// All positions are in the original painting. The studio adds a 256 px gutter
// to each side for the effects pass. Never move the feet to fit a wide flash.
const { Path2D } = require('@napi-rs/canvas')
const tau = Math.PI*2, sin=Math.sin, cos=Math.cos
const white='#fffee6', amber='#ffac32', gold='#ffe599', honey='#ffd05e'
function paint(c, state, i, [x,y,hx,hy,ex,ey,cx,cy]) {
  let seed=4517
  const random=()=>((seed=(Math.imul(1664525,seed)+1013904223)>>>0)/4294967296)
  function layer(x,y,angle,sx,sy,fade,draw){
    c.save()
    c.translate(x,y); c.rotate(angle); c.scale(sx,sy); c.globalAlpha*=fade
    draw()
    c.restore()
  }
  function glow(x,y,w,h,power,colour='#ff9026'){
    layer(x,y,0,w,h,power,()=>{
      const gr=c.createRadialGradient(0,0,0,0,0,1)
      gr.addColorStop(0,white);gr.addColorStop(.14,gold+'ea')
      gr.addColorStop(.38,colour+'9c');gr.addColorStop(1,colour+'00')
      c.fillStyle=gr;c.fillRect(-1,-1,2,2)
    })
  }
  function fill(path,colour){
    c.fillStyle=colour
    c.fill(typeof path==='string'?new Path2D(path):path)
  }
  function ink(path,colour,width){
    c.strokeStyle=colour;c.lineWidth=width
    c.stroke(typeof path==='string'?new Path2D(path):path)
  }
  function arc(x,y,w,h,start,end,colour,width){
    const p=new Path2D()
    p.ellipse(x,y,w,h,0,start,end)
    ink(p,colour,width)
  }
  function star(x,y,r,theta=0,colour=white){
    layer(x,y,theta,r,r,1,()=>{
      fill('M0 -1 Q.05 -.1 .7 0 Q.05 .1 0 1 Q-.05 .1 -.7 0 Q-.05 -.1 0 -1',colour)
    })
  }
  function motes(count,t,rx,ry,rise){
    for(let k=0;k<count;k++){
      const a=random()*tau, size=random()*7+3, phase=(random()+t)%1
      const u=cos(a)*rx*(.32+phase), v=sin(a)*ry*(.32+phase)-rise*phase
      const scale=Math.pow(sin(phase*Math.PI),.52)
      layer(u,v,a,size,size,scale,()=>{
        if(k%3===0)star(0,0,1.7,-a)
        else fill('M-1 0 L.2 -.42 L1.4 0 L.1 .45 Z',k%2?amber:gold)
      })
    }
  }
  // Narrow strokes and a second ochre edge keep the ornament readable on snow.
  function leaf(theta,r,length,width){
    layer(r*cos(theta),r*sin(theta),theta,length,width,1,()=>{
      fill('M0 0 Q.15 -1 1 0 Q.15 1 0 0','#ffb331b5')
      fill('M0 0 Q.18 -.63 .9 0 Q.18 .63 0 0',white)
      fill('M.06 0 Q.21 -.31 .64 0 Q.21 .31 .06 0','#e6862e')
    })
  }
  function filament(x0,y0,x1,y1,side,alpha){
    layer(0,0,0,1,1,alpha,()=>{
      const p=new Path2D()
      p.moveTo(x0,y0);p.bezierCurveTo(x0-24,y0-38,x1+side*58,y1+41,x1,y1)
      ink(p,'#f5831977',8);ink(p,gold,2)
    })
  }
  if(state==='Attack'){
    const amp=[.24,.57,.76,1,.94,.32][i]
    if(i>2)filament(hx+8,hy-12,x,y+20,-1,.92)
    layer(x+(i===5?115:0),y-(i===5?26:0),-.045,1,1,amp,()=>{
      glow(0,0,96,105,.49)
      motes(20,i*.088,76,96,24)
      if(i<3){
        for(let n=0;n<3;n++){
          const a=n*tau/3+i*.55
          arc(0,-7,80-7*i,73-7*i,a,a+1.25,honey,3)
          star((80-7*i)*cos(a),(73-7*i)*sin(a)-7,11)
        }
        return
      }
      // Three forward petals grow into a narrow spear of light.
      const reach=[0,0,0,222,321,305][i]
      glow(reach*.32,0,reach*.72,58,.86)
      layer(0,0,0,reach/330,1,1,()=>{
        fill('M-19 6 Q82 -18 329 0 Q127 1 25 21 L56 6 Z','#e3550fb7')
        fill('M-14 3 Q85 -12 330 0 Q104 4 34 15 L50 5 Z',honey)
        fill('M-8 3 Q98 -6 318 0 Q107 1 16 8 Z',white)
        for(const s of [-1,1])layer(0,0,0,1,s,1,()=>{
          fill('M-10 2 Q73 -65 227 -55 Q80 -54 40 -7 Q68 -42 174 -30 Q90 -33 18 -1 Z','#ffa235ed')
          ink('M8 -11 Q68 -65 195 -54 Q242 -48 286 -70',gold,2.5)
          ink('M32 -7 Q55 -33 154 -30',white,2)
          star(228,-55,10,.2)
          for(let k=0;k<7;k++){
            const u=45+random()*216,v=-18-random()*81
            layer(u,v,v*.0018,8+random()*23,3,1,()=>fill('M-1 0 L0 -1 L1 0 L0 1 Z',k%2?honey:white))
          }
        })
      })
      for(const side of [-1,1]){
        layer(19,0,0,1,side,1,()=>{
          ink('M-32 -12 Q-9 -43 3 -100 Q17 -69 11 -38 Q17 -57 40 -66 Q31 -25 -10 -3','#f59028',7)
          ink('M-32 -12 Q-9 -43 3 -100 Q17 -69 11 -38 Q17 -57 40 -66 Q31 -25 -10 -3',gold,3)
          arc(0,0,49,103,Math.PI+.19,tau-.14,white,2)
          star(4,-97,11)
        })
      }
      star(12,0,55)
    })
  }else if(state==='Skill'){
    const k=[.17,.13,.28,.54,.77,1,.85,.45][i]
    layer(x,y,0,1,1,k,()=>{
      const r=42+54*k
      glow(0,-14,120,132,.4)
      motes(36,i*.069,112,124,63)
      for(let n=0;n<9;n++){
        const a=-Math.PI/2+n*tau/9
        if(n!==4 && n!==5 && n!==6){
          leaf(a,r*.63,n===0?106:70,26)
          star(cos(a)*r*1.5,sin(a)*r*1.5,11,a)
        }
      }
      arc(0,0,r,r,Math.PI*.92,tau+.55,amber,5)
      arc(0,0,r,r,Math.PI*.92,tau+.55,white,2)
      arc(0,0,r+12,r+12,Math.PI*1.21,tau+.3,gold,1.8)
      star(0,-r-4,30)
    })
    // A crescent sweeps up from below the outstretched hand.
    if(i>=3)layer(x,y,0,1,1,k,()=>{
      ink('M-64 205 C141 132 227 -3 141 -114 C215 31 70 115 -64 144',amber,4)
      ink('M-34 194 C141 135 243 0 132 -118',gold,2.5)
      star(163,-26,27)
      star(105,113,11,.22)
    })
  }else if(state==='Defend'){
    const k=[.53,1,.91,.59][i]
    layer(hx+96,hy+62,.055,k,k,1,()=>{
      const pane=c.createLinearGradient(-104,0,124,0)
      pane.addColorStop(0,'#ff8e0b03');pane.addColorStop(.62,'#ffb22e44');pane.addColorStop(.93,'#ffec91bc');pane.addColorStop(1,'#fffdd5ff')
      c.beginPath();c.ellipse(0,0,105,192,0,0,tau);c.fillStyle=pane;c.fill()
      arc(0,0,106,194,0,tau,'#ac521c',9)
      arc(0,0,106,194,0,tau,gold,6)
      arc(0,0,96,182,0,tau,white,2)
      arc(0,0,115,209,-1.35,1.38,white,3)
      layer(15,0,0,.51,1,1,()=>{
        for(let n=0;n<12;n++)leaf(n*tau/12,52,n%3===0?116:82,31)
        arc(0,0,31,31,0,tau,gold,4)
        arc(0,0,46,46,0,tau,white,2.8)
        for(let n=0;n<12;n++){
          const a=n*tau/12
          star(151*cos(a),151*sin(a),11)
        }
        star(0,0,39)
      })
      for(const s of [-1,1])layer(0,0,0,1,s,1,()=>{
        fill('M-26 -174 L0 -234 L27 -172 L0 -193 Z',amber)
        fill('M-19 -180 L0 -225 L18 -180 L0 -195 Z',white)
        star(0,-217,19)
      })
      glow(113,-6,65,137,.78)
      star(117,-6,i===2?65:34)
      motes(27,i*.112,143,186,16)
    })
  }else if(state==='Hit'){
    layer(cx+133,cy+14,0,1,1,[1,.72,.29][i],()=>{
      // Fragments travel away from the shoulder. Keep the eyes and palm clear.
      glow(0,0,91,54,.83,'#ff5125')
      star(0,0,54,.8)
      for(let n=0;n<14;n++){
        const a=.54+random()*2.5
        layer(0,0,a,1,1,1,()=>{
          const f=13+random()*58+i*34
          const length=24+random()*77
          layer(f,0,0,length,6+random()*6,1,()=>{
            fill('M0 0 L.82 -.6 L1 .1 L.46 .35 Z',n%3?amber:'#ed5732')
            fill('M0 0 L.75 -.31 L.54 .2 Z',white)
          })
        })
      }
    })
  }
}
module.exports={paint}
