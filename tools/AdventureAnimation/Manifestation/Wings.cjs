'use strict'
const {PI,tau,sin,cos,pow,abs,max,min,sqrt,floor,hypot,atan2,clamp,mix,ease,envelope,rnd,grad,stops,line,stroke,fill,path,poly,ellipse,dot,glow,star,light}=require('./Paint.cjs')

// Shoulder, wrist and outer vanes move at different rates. Tips are swept
// curves in wing space. Upper and lower coverts overlap the base of each vane.
const primaries=[
    [513,-212,45,85],[633,-172,47,71],[622,-79,48,64],[700,-20,43,73],
    [642,44,40,66],[595,92,44,52],[661,168,33,76],[546,173,45,54],
    [564,265,31,40],[468,238,44,49],[498,355,27,48],[376,304,44,29],
    [283,362,29,43],[255,279,31,32],[205,262,25,44]
]
function vane(c,pts,width,k,layer,time){
    const [ax,ay,bx,by,cx,cy,dx,dy]=pts
    const nx=-(dy-ay)/hypot(dx-ax,dy-ay),ny=(dx-ax)/hypot(dx-ax,dy-ay)
    function point(s,weight){
        const r=1-s,r2=r*r,s2=s*s
        const z=width*weight*(.21+.79*sin(PI*pow(s,1.07))**.72)*min(1,r*10)
        return [ax*r2*r+3*bx*r2*s+3*cx*r*s2+dx*s2*s+nx*z,ay*r2*r+3*by*r2*s+3*cy*r*s2+dy*s2*s+ny*z]
    }
    const high=layer==0,root=layer===2
    const white=grad(c,ax,ay,dx,dy,'#271526',[.27,root?'#662235':'#702a24'],[.49,'#c44d1b'],[.77,'#ffcd5b'],'#fffede')
    const shade=grad(c,ax,ay,dx,dy,'#26142e',[.36,'#631f28'],[.61,high?'#ab3619':'#d6581a'],[.86,'#ffa32d'],'#fff7b7')
    const sun=grad(c,ax,ay,dx,dy,'#80321f',[.32,'#e47725'],[.61,'#ffce66'],[.85,'#ffffeb'],'#fff5ac')
    const edge=grad(c,ax,ay,dx,dy,'#622931','#974529','#fcad49','#fff3a6')
    const u=.51+.19*rnd(k+12),v=.77+.12*rnd(k+26)
    function side(d){
        return [...point(.16,d*.78),...point(.32,d),...point(.47,d*1.05),
            ...point(u,d),...point(u-.055,d*.55),...point(u+.04,d*.92),
            ...point(v,d*.87),...point(v-.064,d*.54),...point(v+.033,d*.71),
            ...point(.945,d*.49),...point(1,0)]
    }
    const up=side(-1),down=side(1)
    const pairReverse=a=>{let rev=[];for(let j=a.length-2;j>=0;j-=2)rev.push(a[j],a[j+1]);return rev}
    poly(c,[ax,ay,...up,...pairReverse(down)],shade,edge,1.65)
    poly(c,[ax,ay,...up,...point(.8,.02),...point(.53,-.08),...point(.25,.08)],white)
    // Warm inner facets with irregular cuts, taper to an almost white rim.
    poly(c,[...point(.12,-.32),...point(.3,-.85),...point(.49,-.88),...point(u,-.83),...point(u-.12,-.22),...point(u+.047,-.77),...point(v,-.64),...point(v-.04,-.3),...point(.93,-.44),...point(1,0),...point(.78,-.10),...point(.4,-.05)],sun)
    const split=.38+.13*sin(k+1)
    poly(c,[...point(split,.07),...point(.67,.27),...point(.74,.46),...point(.65,.35),...point(.88,.43),...point(1,0),...point(.76,.52),...point(.57,.56)],white)
    c.beginPath();c.moveTo(...point(.16,0));c.quadraticCurveTo(...point(.61,-.07),...point(.97,-.04));stroke(c,'#fff5afaa',high?1.6:1)
    if(root||k%2==0){
        const m=(time*.5+rnd(k+21.41))%1
        light(c,sin(m*PI)**2,()=>{
            const p=point(.14+.78*m,-.4)
            dot(c,...p,1+rnd(k)*1.7,'#ffda8a')
        })
    }
}
function tip(q,k,side,layer){
    const [a,b,w,bow]=primaries[k],ratio=k/(primaries.length-1)
    const {t}=q
    const f=t+(side==1?.07:0)
    const release=ease(2.53+.16*ratio,2.92+.2*ratio,t)
    const fold=ease(9.59+.22*(1-ratio),10.4+.18*(1-ratio),t)
    const g=release*(1-fold)
    const sway=sin(PI*2/3*(f-3.46-.44*ratio))+.23*sin(PI/3*(f-.51*ratio))
    const crest=envelope(t,2.64,2.93,2.99,3.49)
    const rotation=.114*sway+.025*sin(4*PI/3*f-k*.31)-.06*crest+1.05*(1-g)+.114
    const scale=(.12+.88*g)*(.755+.081*crest+.042*cos(PI*2/3*f-.7+ratio))
    const a0=(a+10*sin(PI*f+k))*(layer===0?1:layer===1?.714:.483)
    const b0=b*(layer===0?1:layer===1?.68:.43)+(layer===1?-16:layer===2?-21:0)
    const x=scale*(a0*cos(rotation)-b0*sin(rotation))
    const y=scale*(a0*sin(rotation)+b0*cos(rotation))
    const ax=(92+118*sin(PI*(.20+.89*ratio)))*scale,ay=(-68+201*ratio-15*sway)*scale
    const factor=layer===0?1:layer===1?.5:.27
    const px=ax*factor,py=ay*factor+14
    const dx=x-px,dy=y-py,len=hypot(dx,dy)
    const bend=scale*(bow+sin(PI*f*2/3-k*.6)*12+15)*factor
    const nx=-dy/len*bend,ny=dx/len*bend
    const curve=[px,py,px+.41*dx-nx*.71,py+.41*dy-ny*.71,
        px+.8*dx+nx,py+.8*dy+ny,x,y]
    return {curve,x,y,w:w*scale*(layer==0?1.12:layer==1?.98:.73),g}
}
function tongue(c,x,y,dx,dy,breadth,time,seed,inner){
    const l=hypot(dx,dy),nx=-dy/l,ny=dx/l
    const q=sin(time*PI*3+seed),r=cos(time*PI*4+seed*.4)
    function p(u,v){return [x+u*dx+v*nx*breadth,y+u*dy+v*ny*breadth]}
    c.beginPath();c.moveTo(...p(0,0))
    c.bezierCurveTo(...p(.4,-.33),...p(.42,.42*q),...p(.65,.08+.57*q))
    c.quadraticCurveTo(...p(.53,.17+.52*q),...p(.51,.36))
    c.bezierCurveTo(...p(.71,.45+.33*q),...p(.84,.49*r),...p(1,.45*q+.4*r))
    c.bezierCurveTo(...p(.79,.99+.62*r),...p(.52,1.5+.2*q),...p(0,0))
    c.closePath();fill(c,grad(c,x,y,x+dx,y+dy,inner?'#ffe989a0':'#aa291594',inner?'#fff39f':'#ff982a','#ffdf7c22'))
}
function wingSide(c,q,side){
    const {t,wing}=q,time=t+(side==1?.14:0)
    c.save();c.scale(side,1)
    const tips=primaries.map((_,i)=>tip(q,i,side,0))
    const g=wing
    light(c,.7,()=>{
        glow(c,263*g,18*g,360*g,224*g,'#e96816',.71)
        for(let i=0;i<tips.length;i++){
            const {x,y}=tips[i]
            glow(c,x*.89,y*.86,145*g,75*g,'#f37013',.57)
        }
    })
    for(let k=0;k<tips.length;k++){
        const a=tips[k],x=a.x,y=a.y
        for(let j=0;j<3;j++){
            const s=j+k*3+.13
            const d=g*(.75+.24*sin(time*PI*3+s))
            tongue(c,x*.914,y*.897+g*(12*j-12),d*(99+46*rnd(s)),d*(-39-52*rnd(s+5)),(11+21*rnd(s+8))*d,time,s,j==1)
        }
    }
    for(let row=0;row<3;row++){
        for(let k=14;k>=0;k--){
            const a=row?tip(q,k,side,row):tips[k]
            if(a.g>.004)vane(c,a.curve,a.w,k+row*16,row,time)
        }
    }
    c.save();c.scale(g*.87,g*.88)
    c.rotate(.048*sin(2*PI/3*time))
    // The raised carpal ridge, with gilded dark inlays and sun-shaped bosses.
    path(c,'M 14 70 Q 86 -31 181 -68 Q 291 -104 343 -115 Q 253 -30 193 11 Q 102 60 30 161 Z',grad(c,0,0,281,-98,'#140d21','#60212a','#c06b26','#fff7a2'),'#fed776',1.6)
    for(let j=0;j<5;j++){
        const x=34+j*25,y=80-j*20
        c.beginPath();c.moveTo(x,y+36);c.quadraticCurveTo(x+18,y-14,x+104,y-45)
        c.quadraticCurveTo(x+59,y-12,x+43,y+6);c.quadraticCurveTo(x+30,y+8,x,y+36)
        fill(c,grad(c,x,y+24,x+98,y-52,'#402334','#aa6128','#ffe487','#fff9c5'));stroke(c,'#eb8425',1.1)
    }
    path(c,'M 45 44 Q 119 -47 203 -67 Q 328 -96 420 -163 Q 333 -76 224 -51 Q 131 -32 45 44 Z',grad(c,40,0,388,-112,'#8a3922','#f98b26','#fffbc1','#fffcd8'),'#fee993',1.8)
    for(const j of [0,1,2,3,4]){
        const x=104+j*27,y=-11-j*12-j**.9
        poly(c,[x-10,y+3,x+3,y-9,x+16,y-5,x-2,y+6],'#ffe498')
    }
    c.restore()
    light(c,.86,()=>{
        for(let k=0;k<tips.length;k++){
            const a=tips[k],s=(time/1.5+k*.172)%1
            const r=(.55+.45*sin(k+time*PI))*g
            glow(c,a.x,a.y,54,49,'#ff8821',.3*r)
            if(k%3==0)star(c,a.x,a.y,9*r,17*r,'#ffe7a7',.28)
            for(let j=0;j<4;j++){
                const u=(s+j*.27)%1,x=a.x+(24+58*rnd(2.2+k+j))*u,y=a.y-(30+151*rnd(2+k+j))*u
                const h=(1-u)*g*(1.4+4*rnd(k+j+4))
                poly(c,[x-h,y,x+h*.61,y-h*2.2,x+h*.4,y,x-1,y+h*.8],'#ffbc56')
            }
        }
    })
    c.restore()
}
function wings(c,q){
    if(q.wing<.003)return
    c.save();c.translate(q.heart.x,q.heart.y+29)
    c.globalAlpha*=ease(.004,.32,q.wing)*(.92+.08*q.blast)
    wingSide(c,q,-1);wingSide(c,q,1)
    glow(c,5,6,385,265,'#361a33',.76)
    glow(c,0,0,202,193,'#2d1928',.82)
    glow(c,q.lotus.x-q.heart.x,q.lotus.y-q.heart.y-20,116,89,'#3c1c22',.84)
    c.restore()
}
module.exports={wings,tongue}
