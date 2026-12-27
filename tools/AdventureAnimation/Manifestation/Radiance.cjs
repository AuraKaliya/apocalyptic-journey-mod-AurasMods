'use strict'
const {PI,tau,sin,cos,pow,abs,max,min,sqrt,exp,floor,atan2,hypot,clamp,mix,ease,envelope,rnd,grad,stops,line,stroke,fill,path,poly,ellipse,dot,glow,star,light}=require('./Paint.cjs')
const {tongue}=require('./Wings.cjs')
const {ground}=require('./World.cjs')
const frac=x=>x-floor(x)
const band=(t,a,l)=>envelope(t,a,a+l*.16,a+l*.21,a+l)
function flare(c,x,y,size,energy,stretch=1){
    light(c,energy,()=>{
        glow(c,x,y,94*size,94*size,'#ff7424',.92)
        glow(c,x,y,128*size*stretch,5*size,'#ffc250',.75)
        glow(c,x,y,24*size,22*size,'#fff5bd',.9)
        star(c,x,y,76*size*stretch,37*size,'#fffec9',0,.047)
        star(c,x,y,14*size,17*size,'#ffc15b',.78,.08)
    })
}
// Each of the five flukes is a separate concave piece with a central facet.
// They come in from the sides, following the actual animated forehead.
function crown(c,q){
    const {t,head,blast,gold,loop,end}=q
    const show=envelope(t,2.23,2.65,9.92,10.38)
    if(show<.002)return
    const settle=ease(2.23,2.76,t),exit=ease(9.8,10.48,t)
    const x=head.x+4,y=head.y-18-4.5*sin(2*loop+.49)-39*(1-settle)-18*exit
    c.save();c.translate(x,y);c.rotate(.035*sin(loop+.4))
    c.globalAlpha*=show
    glow(c,0,-22,118,83,'#461023',.78)
    light(c,.66+.24*cos(2*loop),()=>glow(c,0,-24,111,79,'#ff942b',.64))
    const base=grad(c,0,-24,0,1,'#fff8af','#ffbe4a','#62202a','#ef8027','#ffe6a1')
    path(c,'M -55 -25 Q -26 -12 0 -16 Q 31 -12 55 -25 L 45 -6 Q 26 1 0 -1 Q -25 1 -45 -6 Z',base,'#ffecac',1.2)
    for(let i=-2;i<=2;i++){
        const a=abs(i),u=envelope(t,2.24+.067*(2-a),2.61+.046*(2-a),9.79+.064*(2-a),10.32+.074*(2-a))
        if(u<.001)continue
        const h=[65,47,37][a],w=[15,12,10][a],v=1-u,dx=i*22
        c.save();c.globalAlpha*=u
        c.translate(dx+v*i*49,-7-a*1.7-v*(45+13*abs(i)))
        c.rotate(i*.396+v*i*.38)
        const gold=grad(c,0,-h,0,0,'#fffbd7','#ffda5f','#efa12d','#ffed9d','#8b391e')
        const bevel=grad(c,0,-h,0,0,'#ffed7c','#bc4d1a','#783029','#c45716')
        poly(c,[0,-h,w*.33,-h*.68,w,-h*.41,w*.54,-h*.26,w*.85,-4,0,5,-w*.86,-3,-w*.54,-h*.26,-w,-h*.41,-w*.33,-h*.68],gold,'#6e261c',2.2)
        poly(c,[0,-h,w,-h*.41,w*.45,-h*.23,w,-5,0,5,0,-h*.32,w*.39,-h*.44],bevel)
        line(c,0,-h,-w,-h*.41,'#fff9d0',1.8)
        const gy=-h*.32
        poly(c,[0,gy-11,w*.59,gy,0,gy+13,-w*.59,gy],'#540c21','#ffed92',1.1)
        const gleam=envelope(t,2.66+.042*(i+2),2.86+.04*(i+2),9.71,10.14)
        poly(c,[0,gy-8,w*.36,gy,0,gy+9,-w*.36,gy],grad(c,0,gy-8,0,gy+8,'#a81b13','#ff3d0f','#ffb828'))
        glow(c,-1,gy,15,15,'#ff4617',gleam*.62)
        star(c,-.7,gy,2.8,6,'#fff3a1')
        const sweep=band(t,2.56+.039*(i+2),.23)+band(t,5.98+.063*(i+2),.32)
        flare(c,0,gy,.29+.11*(i==0),.54*sweep)
        if(i===0)flare(c,0,-h,.24,.57+.37*cos(2*loop))
        c.restore()
    }
    for(const s of [-1,1]){
        c.save();c.scale(s,1)
        path(c,'M 0 -11 Q 24 -9 50 -23 L 45 -12 Q 32 -4 0 -3 Z',base,'#ffe887',1)
        for(let i=1;i<=4;i++){dot(c,i*10,-7-i*i*.47,1.6,'#ffffc6')}
        c.restore()
    }
    poly(c,[0,-22,10,-10,0,7,-10,-10],'#771924','#ffe29b',2)
    poly(c,[0,-17,6,-10,0,3,-6,-10],'#f6480f')
    star(c,0,-10,4.5,8,'#fff69a')
    c.restore()
    flare(c,x,y-18,.74,.7*band(t,2.55,.22),1.75)
}
function aureole(c,q){
    const {t,sun,head,blast,loop}=q
    if(sun<=0)return
    c.save();c.translate(head.x,head.y+48);c.globalAlpha*=sun
    const radius=142+8*sin(2*loop-.6)+blast*23
    glow(c,0,0,182,204,'#371126',.56)
    light(c,.55,()=>glow(c,0,0,217,237,'#ffa028',.5))
    c.rotate(.1*sin(loop))
    for(let i=0;i<24;i++){
        c.rotate(tau/24)
        if(i===23||i===11||i===0||i===22)continue
        let r=radius*(i%3==2?1:.84)
        c.save();c.translate(0,-r)
        const d=(i%3==2?41:17)*(1+.17*sin(4*loop-i))
        poly(c,[0,-d,4,-5,0,16,-4,-5],'#ffc552bb','#ffdf9a',.65)
        poly(c,[0,-d,0,10,-3,-5],'#fffce5')
        c.restore()
    }
    for(const s of [-1,1]){
        c.save();c.scale(s,1)
        for(let i=0;i<3;i++){
            c.beginPath();c.arc(0,0,radius-22+i*6,-1.07+.05*i,.81-.12*i)
            stroke(c,['#ffa829','#ffda6f','#ffb233'][i],i==0?2.4:.8)
        }
        for(let j=0;j<11;j++){
            const a=-1.1+j*.17+.033*sin(2*loop)
            dot(c,(radius-16)*cos(a),(radius-16)*sin(a),j%2?1.6:2.7,'#fff4c9')
        }
        c.restore()
    }
    c.restore()
}
function comet(c,q){
    const {t,lotus,heart,head,charge}=q
    if(t<1.43||t>2.9)return
    const a=ease(1.54,2.28,t),b=ease(2.21,2.68,t)
    function pt(u,j){
        const v=clamp(u)
        const f=sin(v*PI)
        return [mix(lotus.x,heart.x,v)+7*f*sin(v*8+j),mix(lotus.y,heart.y,v)+f*(29+j*8)]
    }
    for(let j=-1;j<=1;j++){
        for(let k=0;k<36;k++){
            let u=a-k*.018
            if(u<=0||u<=b)continue
            const p=pt(u,j),f=pt(u-.019,j)
            const w=1-k/36
            line(c,...p,...f,'#ffc65b',w*(j==0?4:1.25))
            if(k%3==0)dot(c,p[0]+10*(rnd(k)-.5),p[1]+8*sin(k+t*9),2*w,'#ffe8a1')
        }
    }
    const [x,y]=pt(a,0)
    flare(c,x,y,.48,charge*.75)
    flare(c,heart.x,heart.y,.68,band(t,2.09,.55))
    for(const side of [-1,1]){
        for(let i=0;i<16;i++){
            const u=clamp(b-.025*i)
            const f=sin(u*PI)
            const px=mix(heart.x,head.x,u)+side*f*93
            const py=mix(heart.y,head.y-40,u)
            if(u>0&&u<1)star(c,px,py,(1-i/16)*4,(1-i/16)*6,'#ffea89')
        }
    }
}
function sunCore(c,q){
    const {t,gold,lotus,palm,loop,open,heart,blast}=q
    if(gold<.002)return
    const pulse=band(t,6.17,.73)
    const x=lotus.x,y=lotus.y-6,r=17+2.1*sin(4*loop)+4*pulse
    light(c,gold,()=>{
        glow(c,palm.x,palm.y-13,70,43,'#ff791d',.29)
        glow(c,x,y,97,94,'#ff8210',.31)
        glow(c,heart.x,heart.y,43,37,'#ff8c15',.23+.09*sin(2*loop))
        for(const p of [q.right,q.left]){
            glow(c,p.x,p.y,12,8,'#ff9331',open*.31)
            if(open>.61)star(c,p.x,p.y,1.7,1.8,'#fff4ae')
        }
    })
    c.save();c.translate(x,y);c.globalAlpha*=gold
    for(let j=0;j<14;j++){
        c.save();c.rotate(j*tau/14+t*PI/3)
        const d=17+4*sin(j+loop*8)+4*cos(j+loop*5)
        tongue(c,0,-r*.79,3,-d,6,t,j,true)
        c.restore()
    }
    dot(c,0,0,r,stops(c.createRadialGradient(-3,-5,0,0,0,r),['#fffdcb','#ffcd30','#ff6714','#ffe472']))
    star(c,0,0,1.5*r,1.73*r,'#fffbd7',.32*sin(3*loop))
    for(const side of [-1,1]){
        c.beginPath();const a=t*PI*2/3+side*PI/2;c.arc(0,0,r+7,a,a+2.25);stroke(c,'#fff7aa',1.4)
    }
    c.restore()
    flare(c,x,y,.52,gold*(.18+.12*sin(loop*6)))
    flare(c,heart.x,heart.y,.24,gold*(.21+.12*cos(loop*4)))
    flare(c,x,y,1.24,pulse*.87)
}
// The luminous filaments run along two helices. The camera sees the near side
// in front of the fabric, and the far side behind the back and shoulder joints.
function veil(c,q,front){
    const {t}=q
    for(const pass of [0,1]){
        const progress=pass?(t-9.5)/1.17:(t-1.54)/1.21
        if(progress<0||progress>1.32)continue
        const alpha=envelope(progress,0,.26,.82,1.3)
        const pos=(u,j)=>{
            const f=u*.87
            const a=u*tau*2.12+j*PI*2/3+.79
            const radius=sin(PI*clamp(f))**.68*102+118-70*f
            const y=pass?144+f*707:793-f*762
            return [800+cos(a)*radius,y+sin(a)*(.2*radius),sin(a)>0]
        }
        for(let j=0;j<3;j++){
            for(let i=0;i<64;i++){
                const u=progress-i*.0066,v=1-i/64
                if(u<0)continue
                const p=pos(u,j),p2=pos(u-.007,j)
                if(front!=p[2]||(front&&p[1]<330&&abs(p[0]-q.head.x)<48))continue
                c.save();c.globalAlpha*=alpha*v
                const w=sin(PI*v)**.8
                line(c,...p.slice(0,2),...p2.slice(0,2),'#ff5c1832',w*19+.8)
                line(c,...p.slice(0,2),...p2.slice(0,2),'#ff9c2d',w*6+.8)
                line(c,p[0],p[1]-1,p2[0],p2[1]-1,'#fffbb5',w*2+.5)
                if(i%5===0)star(c,p[0]+sin(i+j)*12,p[1]+cos(i)*12,2,5,'#ffc262',.25*i)
                c.restore()
                if(i===0)flare(c,p[0],p[1],.38,alpha*.8)
            }
        }
    }
}
function pillar(c,q){
    const {t,blast,end,charge}=q
    const lightUp=envelope(t,2.03,2.62,2.67,3.15)
    light(c,lightUp*.74,()=>{
        glow(c,800,380,173,778,'#ff9c32',.89)
        glow(c,800,0,370,248,'#ffe6a2',.66)
        for(let k=-7;k<=7;k++){
            const dx=k*19+sin(k*3+t*7)*6
            const h=90+340*rnd(15+k)
            const w=2+24*rnd(33+k)
            poly(c,[800+dx*.7-w,0,800+dx*.7+w,0,800+dx*1.35,786],grad(c,0,0,0,h,'#fff4bb76','#ff9f1900'))
        }
    })
    light(c,blast,()=>{
        for(let j=0;j<69;j++){
            const a=j*2.3999,dx=cos(a),dy=sin(a)
            const start=110+rnd(j+2)*228+(t-2.6)*422
            const d=start+45+430*rnd(j+80.5)
            const x=800+dx*start,y=q.heart.y+dy*start
            const w=.7+rnd(j)*7
            poly(c,[x-46*dx,y-46*dy,x-dy*w,y+dx*w,800+dx*d,q.heart.y+dy*d,x+dy*w,y-dx*w],grad(c,x,y,800+dx*d,q.heart.y+dy*d,'#ffefa778','#ff8f1700'))
        }
        glow(c,800,q.heart.y,797,433,'#ff8627',.54)
    })
    const h=envelope(t,1.66,2.6,2.84,3.49)+end*.74
    if(h<=0)return
    for(let j=0;j<38;j++){
        const a=j*2.3999,m=(.74+.26*sin(6*t+j))
        const s=150+73*sin(6*a),x=800+s*cos(a),y=781+sin(a)*16
        const len=h*m*(74+211*rnd(66+j))
        c.save();c.globalAlpha*=clamp(h*.69)
        tongue(c,x,y,cos(a)*len*.31,-len,18+7*sin(3*a),t,j,j%3==0)
        c.restore()
    }
}
// Accelerated bursts, falling strips of gold and smaller buoyant embers have
// independent trajectories. No fresh random sample is taken between frames.
function debris(c,q,front){
    const {t,gold,rise}=q
    for(let j=0;j<258;j++){
        if((j%3===0)!=front)continue
        let seed=51+j
        const u=frac(rnd(seed+.4)+t*(1+j%4)/6)
        const dx=(rnd(seed)-.5)*2
        const s=sin(PI*u)*(.46+1.9*rnd(seed+65))*(front?1.55:1)
        const x=800+dx*(343+u*311)+sin(u*4.1+j)*39
        const y=793-u*(412+550*rnd(seed+17))
        const alpha=(.24*q.charge+gold*.74+q.end*.29)*sin(u*PI)
        if(alpha<.01||front&&abs(x-800)<95&&y<405)continue
        c.save();c.translate(x,y);c.rotate(.5*dx+.32*sin(t*PI+j));c.globalAlpha*=clamp(alpha)
        const h=s*(1+j%5)
        poly(c,[-s,0,s*.5,-h,s,h*.13,0,h],j%4?'#ffbb60':'#fffbc4')
        if(j%8==3)glow(c,0,0,18,23,'#ff7125',.59)
        c.restore()
    }
    for(const at of [2.68,6.25,9.78]){
        const age=t-at
        if(age<0||age>1.96)continue
        for(let j=0;j<178;j++){
            if((j%5===0)!=front)continue
            const i=j+35*at
            const life=.46+1.36*rnd(i+971)
            const a=age-.18*rnd(i),u=a/life
            if(u<=0||u>=1)continue
            const v=rnd(i+5),side=(j%2)*2-1
            let x,y
            if(at<3){
                const d=(1-exp(-4.6*a))*(211+674*rnd(i+.5))
                const angle=(v-.54)*2.1
                x=800+side*d*cos(angle);y=282+d*sin(angle)+189*a*a
            }else if(at<7){
                const r=160*(1-exp(-4*a))*(.4+v),angle=j*2.3999
                x=985+r*cos(angle)+93*a;y=208+r*sin(angle)+203*a*a
            }else{
                x=800+side*(131+380*rnd(i+8)+174*a)+29*sin(a*4+i)
                y=159+v*301-87*a+262*a*a
            }
            if(front&&abs(x-800)<112&&y<439)continue
            const amp=envelope(u,0,.044,.44,1)*(at<3?ease(3.49,3.09,t):1)
            const size=(j%9===0?5:1.7)*(at>9?2.5:1)*(.46+.7*rnd(i+28))*(1-u*.5)
            c.save();c.translate(x,y);c.rotate(side*(v*5+a*(5+rnd(i+11)*9)))
            c.scale(size*max(.15,abs(cos(a*5+j))),size)
            c.globalAlpha*=amp*(at>6&&at<7?.6:.93)
            const color=j%4===0?'#ff7f30':j%4===1?'#fff5c6':'#ffc458'
            if(j%9==0){
                path(c,'M 0 -4 Q 1.7 -1 .7 .3 L .18 -.2 L .7 1 L 0 2.9 Q -1.52 .6 0 -4 Z',color)
                line(c,0,2.9,0,-2,'#fff9c7',.14)
            }else poly(c,[-1,-.6,0,-3,1,.2,0,1.8],color)
            c.restore()
        }
    }
}
function before(c,q){
    pillar(c,q);debris(c,q,false);aureole(c,q);veil(c,q,false)
    glow(c,q.lotus.x,q.lotus.y,111,108,'#431b2e',q.wing*.84)
    glow(c,q.palm.x,q.palm.y,100,69,'#2c1426',q.wing*.7)
    glow(c,q.head.x,q.head.y-51,98,65,'#5d1b28',q.blast*.81)
}
function after(c,q){veil(c,q,true);comet(c,q);sunCore(c,q);crown(c,q);debris(c,q,true)}
module.exports={before,after}
