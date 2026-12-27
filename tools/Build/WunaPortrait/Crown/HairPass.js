'use strict'
// P02 source rectangles, aligned with the 4 x 4 adventure exporter.
// Blend only the two occluded locks at the same motion sample.
const HairPass=(()=>{
  const regions=[[296,184,176,200],[568,264,124,144]]
  function amount(q){
    const t=Math.min(1,Math.max(0,(q-.014)/.117))
    return t*t*(3-2*t)
  }
  function mix(ctx,x,y,w,h,img,sx,sy,f){
    if(f<=0)return
    if(f===1){
      ctx.clearRect(x,y,w,h)
      ctx.drawImage(img,sx,sy,w,h,x,y,w,h)
      return
    }
    // Premultiplied dissolve in the same pose.
    ctx.save()
    ctx.globalAlpha=f
    ctx.globalCompositeOperation='destination-out'
    ctx.fillStyle='#000'
    ctx.fillRect(x,y,w,h)
    ctx.globalCompositeOperation='lighter'
    ctx.drawImage(img,sx,sy,w,h,x,y,w,h)
    ctx.restore()
  }
  return {regions,amount,mix}
})()
if(typeof module==='object')module.exports=HairPass
