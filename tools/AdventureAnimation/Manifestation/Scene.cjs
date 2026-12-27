'use strict'
const {createCanvas,loadImage,PI,sin,cos,ease,envelope}=require('./Paint.cjs')
const {wings}=require('./Wings.cjs')
const {world,backdrop,groundFire,ground}=require('./World.cjs')
const {before,after}=require('./Radiance.cjs')
const fs=require('node:fs')
const [task,repo,ffmpeg]=process.argv.slice(2)
const anchor=fs.readFileSync('Anchors.csv','utf-8').trim().split(/\r?\n/).slice(1).map(line=>line.split(',').map(Number))
function motion(n){
    const t=n/60,a=anchor[n],loop=PI*(t-3.5)/3
    if(!a||a[0]!=n||!a.every(Number.isFinite))throw Error('No anchors for '+n)
    const rise=envelope(t,2.12,3.05,9.82,10.81)
    const charge=envelope(t,1.45,2.36,2.59,2.86)
    const blast=envelope(t,2.6,2.767,2.8,3.4)
    const end=envelope(t,9.56,10.01,10.14,10.72)
    const gold=envelope(t,2.32,2.86,9.86,10.78)
    const wing=envelope(t,2.53,2.99,9.64,10.56)
    const lift=rise*(101+16*sin(2*loop+.35)+5*sin(loop-.45))+20*envelope(t,2.66,2.93,2.98,3.44)
    const s=.642,x=800-512*s,y=ground-990*s-lift
    const point=i=>({x:x+a[i]*s,y:y+a[i+1]*s})
    return {n,t,s,x,y,loop,charge,blast,end,gold,wing,rise,lift,lotus:point(1),palm:point(3),head:point(5),heart:point(7),
        right:point(9),left:point(11),open:a[13],warm:a[14],sun:a[15]}
}
async function render(c,n,bg,only=false){
    const q=motion(n),{s,x,y,t,rise}=q
    const actor=await loadImage('Body/'+n+'.png')
    c.save();c.scale(c.canvas.width/1600,c.canvas.height/900)
    const zoom=1+.091*envelope(t,1.12,2.62,2.65,3.12)+.024*envelope(t,3.5,6.3,7.12,9.5)
    const recoil=ease(2.69,2.75,t)*ease(3.08,2.72,t)
    c.translate(800+sin(t*120)*2.2*recoil,450+sin(t*74)*4*recoil)
    c.scale(zoom,zoom);c.translate(-800,-450)
    if(only){
        c.fillStyle='#181829';c.fillRect(0,0,1600,900)
        c.fillStyle='#504454';c.fillRect(0,ground,1600,1)
        c.drawImage(actor,x,y,s*1024,s*1024)
        c.restore();return
    }
    world(c,q,bg)
    wings(c,q)
    before(c,q)
    c.save()
    c.translate(800,ground);c.scale(1,-.52)
    c.globalAlpha=.15-.076*rise;c.drawImage(actor,x-800,y-ground,s*1024,s*1024)
    c.restore()
    c.drawImage(actor,x,y,s*1024,s*1024)
    after(c,q)
    groundFire(c,q,true)
    c.restore()
}
async function main(){
    if(task!=='Look'){
        return require('./Encode.cjs')({task,repo,ffmpeg,render,backdrop,anchor})
    }
    const bg=await backdrop(repo)
    const c=createCanvas(1600,900),ctx=c.getContext('2d')
    for(const n of [0,126,147,154,161,168,175,184,210,265,402,512,588,600,612,645,682]){
        await render(ctx,n,bg)
        fs.writeFileSync('Test'+n+'.png',c.toBuffer('image/png'))
    }
}
main().catch(e=>{console.error(e);process.exitCode=1})
