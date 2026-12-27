'use strict'
const {createCanvas,loadImage,Path2D}=require('@napi-rs/canvas')
const {PI,sin,cos,pow,abs,max,min,exp,sqrt,floor,atan2,hypot}=Math
const tau=2*PI,clamp=x=>min(1,max(0,x)),mix=(a,b,k)=>a+(b-a)*k
function ease(a,b,x){let u=clamp((x-a)/(b-a));return u*u*(3-2*u)}
const envelope=(x,a,b,c,d)=>ease(a,b,x)*ease(d,c,x)
function rnd(n){let q=sin(n*23.478+35.881)*36776.139;return q-floor(q)}
function stops(g,cols){cols.forEach((c,i)=>Array.isArray(c)?g.addColorStop(...c):g.addColorStop(i/(cols.length-1),c));return g}
function grad(c,x,y,u,v,...cols){return stops(c.createLinearGradient(x,y,u,v),cols)}
function stroke(c,col,w=1){c.strokeStyle=col;c.lineWidth=w;c.stroke()}
function line(c,x,y,u,v,col,w=1){c.beginPath();c.moveTo(x,y);c.lineTo(u,v);stroke(c,col,w)}
function fill(c,color){c.fillStyle=color;c.fill()}
function path(c,d,col,edge,w=1){const p=new Path2D(d);if(col){c.fillStyle=col;c.fill(p)}if(edge){c.strokeStyle=edge;c.lineWidth=w;c.stroke(p)}}
function poly(c,pts,col,edge,w=1){c.beginPath();for(let i=0;i<pts.length;i+=2)i?c.lineTo(pts[i],pts[i+1]):c.moveTo(pts[i],pts[i+1]);c.closePath();if(col)fill(c,col);if(edge)stroke(c,edge,w)}
function ellipse(c,x,y,a,b,col,edge,w=1){c.beginPath();c.ellipse(x,y,a,b,0,0,tau);if(col)fill(c,col);if(edge)stroke(c,edge,w)}
function dot(c,x,y,r,col){c.beginPath();c.arc(x,y,r,0,tau);fill(c,col)}
function glow(c,x,y,w,h,color,amp=1){
    if(amp<=.002||w<.01||h<.01)return
    c.save();c.translate(x,y);c.scale(w,h);c.globalAlpha*=clamp(amp)
    const g=stops(c.createRadialGradient(0,0,0,0,0,1),[color,[.19,color+'ab'],[.43,color+'52'],[.71,color+'17'],color+'00'])
    c.fillStyle=g;c.fillRect(-1,-1,2,2);c.restore()
}
function star(c,x,y,w,h,col='#ffffd7',angle=0,ratio=.115){
    if(w<=0||h<=0)return
    c.save();c.translate(x,y);c.rotate(angle)
    c.beginPath();c.moveTo(0,-h)
    c.quadraticCurveTo(w*ratio,-h*ratio,w,0);c.quadraticCurveTo(w*ratio,h*ratio,0,h)
    c.quadraticCurveTo(-w*ratio,h*ratio,-w,0);c.quadraticCurveTo(-w*ratio,-h*ratio,0,-h)
    fill(c,col);c.restore()
}
function light(c,amp,fn){if(amp>.001){c.save();c.globalCompositeOperation='lighter';c.globalAlpha*=clamp(amp);fn();c.restore()}}
module.exports={createCanvas,loadImage,Path2D,PI,tau,sin,cos,pow,abs,max,min,sqrt,exp,floor,atan2,hypot,clamp,mix,ease,envelope,rnd,grad,stops,line,stroke,fill,path,poly,ellipse,dot,glow,star,light}
