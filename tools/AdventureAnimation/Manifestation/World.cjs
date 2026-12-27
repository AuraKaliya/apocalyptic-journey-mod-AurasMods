'use strict'
const {createCanvas,loadImage,PI,tau,sin,cos,pow,abs,max,min,sqrt,exp,floor,clamp,mix,ease,envelope,rnd,grad,stops,line,stroke,fill,path,poly,ellipse,dot,glow,star,light}=require('./Paint.cjs')
const pathLib=require('node:path')
const ground=786
async function backdrop(repo){
    const art=name=>loadImage(pathLib.join(repo,'src/resource/Terrias/Resources/Media/Scenery/'+name+'.png'))
    const [clouds,ruins,moon]=await Promise.all([art('scorching_canopy'),art('CanopyLayers'),art('moon_domain')])
    const plate=createCanvas(1600,900),c=plate.getContext('2d')
    c.fillStyle='#0b1023';c.fillRect(0,0,1600,900)
    c.drawImage(clouds,0,0,1600,760)
    c.globalAlpha=.21;c.drawImage(moon,0,0,1600,557,0,62,1600,582)
    c.globalAlpha=1
    // Keep recognizable ruins, compress the sun and shift the distant values to dusk.
    const data=c.getImageData(0,0,1600,900),p=data.data
    for(let j=0;j<760;j++)for(let i=0;i<1600;i++){
        const k=(j*1600+i)*4,r=p[k],g=p[k+1],b=p[k+2],z=ease(680,340,j)
        const center=exp(-(((i-800)/375)**2+((j-283)/280)**2)),u=1-.54*center
        const v=(r*.46+g*.36+b*.18)*u
        p[k]=6+v*.39+r*.114*(1-z)+center*21
        p[k+1]=11+v*.29+g*.07+center*24
        p[k+2]=26+v*.47+b*.12+center*35
    }
    c.putImageData(data,0,0)
    glow(c,830,554,830,208,'#df6e58',.15)
    // The terrace is a reflective dark stone plane. Distance between pavers
    // is projected in depth, so the ring and foot shadow occupy the same plane.
    c.fillStyle=grad(c,0,657,0,900,'#222139','#14172c','#131528','#0f1225')
    c.fillRect(0,657,1600,243)
    glow(c,800,708,880,222,'#9e7890',.27)
    c.save();c.beginPath();c.rect(0,657,1600,243);c.clip()
    for(let k=-16;k<=16;k++){
        const x=800+119*k
        line(c,800,497,x*2-800,1018,'#080d2090',2)
        line(c,800,498,x*2-799,1020,'#8c849c3c',1)
    }
    for(let y=655;y<930;y+=(y-485)*.204){
        line(c,0,y,1600,y,'#080a1ade',1.7)
        line(c,0,y+1.6,1600,y+1.6,'#72658259',1)
    }
    for(let k=0;k<5600;k++){
        const x=1600*rnd(1.6+k),y=657+243*rnd(44+k)
        c.fillStyle=k%3?'#06091719':'#ffdeba0c'
        c.fillRect(x,y,1+48*rnd(28+k)**2,rnd(k+65)*1.6)
    }
    for(const r of [275,310,463,473,492,557,572,717]){
        ellipse(c,800,ground,r,.165*r,null,'#100e1e',4)
        ellipse(c,800,ground,r,.165*r,null,'#d3ac8360',r==492?2:1)
    }
    for(let k=0;k<96;k++){
        const a=k*tau/96
        line(c,800+cos(a)*476,ground+sin(a)*78.5,800+cos(a)*(k%4?488:507),ground+sin(a)*(k%4?80.4:83.7),'#c291692d',2)
    }
    c.restore()
    c.drawImage(ruins,0,0,1600,906,-70,-295,1740,957)
    c.fillStyle=grad(c,0,559,0,702,'#090c1800',[.62,'#0c102254'],[.68,'#161124ad'],'#19162b00');c.fillRect(0,559,1600,143)
    line(c,0,657,1600,657,'#d6a1745e',1)
    const sh=stops(c.createRadialGradient(800,395,170,800,412,932),['#06091a00',[.66,'#08081133'],'#030512cd'])
    c.fillStyle=sh;c.fillRect(0,0,1600,900)
    return plate
}
function groundFire(c,q,front){
    const {t,gold,rise,charge,blast,end,wing}=q
    const bright=.36*charge+.86*blast+.42*gold+.24*end
    if(bright<.001)return
    light(c,bright,()=>{
        glow(c,800,ground,530,46,'#ff7333',.64)
        glow(c,800,ground,185,17,'#ffd88a',.56)
        c.save();c.translate(800,ground);c.scale(1,.169)
        c.beginPath();c.rect(-1200,front?0:-960,2400,960);c.clip()
        for(const r of [182,192,265,273]){
            ellipse(c,0,0,r,r,null,'#ffad4d',r==273?4:1.8)
        }
        c.rotate(t*PI/12)
        for(let i=0;i<24;i++){
            c.rotate(PI/12)
            const h=i%6==0?82:i%2?17:33
            poly(c,[220,-11,220+h,0,220,11,199,0],i%2?'#ff972689':'#ffb12e3f','#ffd47a',1.7)
            if(i%3==0)line(c,137,0,203,0,'#ffba45',2.6)
        }
        c.restore()
    })
    for(const at of [2.64,2.83,10.68]){
        const u=(t-at)/.78
        if(u<0||u>=1)continue
        const radius=80+832*(1-(1-u)**2.5)
        light(c,.84*(1-u)**2,()=>{
            c.save();c.translate(800,ground);c.scale(1,.161);c.beginPath();c.rect(-1100,front?0:-960,2200,960);c.clip()
            ellipse(c,0,0,radius,radius,null,'#fa763a',13)
            ellipse(c,0,0,radius+5,radius+5,null,'#ffe5bb',6)
            c.restore()
        })
    }
}
function world(c,q,plate){
    c.drawImage(plate,0,0,1600,900)
    const {t,gold,charge,blast,wing,rise,end}=q
    c.fillStyle='rgba(8,4,18,'+(.5*charge+.26*gold+.22*end)+')'
    c.fillRect(0,0,1600,900)
    light(c,.17+.33*gold+.22*charge,()=>{
        glow(c,800,402,630,608,'#713933')
        glow(c,800,240,518,474,'#ff732b',.51)
        glow(c,800,745,520,145,'#d76428',.55)
    })
    light(c,.12+.53*gold+.47*blast,()=>{
        for(let j=0;j<22;j++){
            const u=rnd(j+42.5),x=800+(u-.5)*950+24*sin(t*PI/3+j),dx=(x-800)*.55,y=490+rnd(j+55.3)*270
            const w=7+46*rnd(j*11)
            poly(c,[x-dx-w,-5,x-dx+w,-5,x+w*2,y,x-w*.7,y],grad(c,0,0,0,y,j%3?'#eb975815':'#ffd98024','#b5693e00'))
        }
    })
    for(let k=0;k<166;k++){
        const z=(rnd(k+.8)+t/6)%1
        const i=1600*rnd(k+39.2)+19*sin(t*PI/3+k),j=725-z*735
        const a=(.6+.4*cos(k+t*PI*2/3))*sin(z*PI)
        c.globalAlpha=a*.84;dot(c,i,j,.6+1.1*rnd(k+100),k%4?'#ffc799':'#c1caff')
        if((k%14)==0)star(c,i,j,4,6,'#fff2d2',.1)
    }
    c.globalAlpha=1
    groundFire(c,q,false)
    glow(c,800,ground,192+67*rise,23+6*rise,'#03020a',.85-.3*rise)
    glow(c,800,ground,90,12,'#03010a',.98-.67*rise)
}
module.exports={backdrop,world,groundFire,ground}
