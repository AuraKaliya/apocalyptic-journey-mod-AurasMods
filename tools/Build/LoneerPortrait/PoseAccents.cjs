// Battle-size light accents in the same coordinates as the exported poses.
// Keep the unmodified high-resolution character cutouts in GUI/Masters.
const {createCanvas,ImageData}=require('@napi-rs/canvas')

module.exports=function accents(id,frame){
  const canvas=createCanvas(384,384),g=canvas.getContext('2d')
  g.putImageData(new ImageData(new Uint8ClampedArray(frame.data),384,384),0,0)
  g.lineCap='round'
  const gold='#ffdf90',blue='#93d9ff'
  function glint(x,y,r,colour){
    g.save();g.translate(x,y)
    const halo=g.createRadialGradient(0,0,0,0,0,r*1.9)
    halo.addColorStop(0,colour+'aa');halo.addColorStop(1,colour+'00')
    g.fillStyle=halo;g.fillRect(-r*2,-r*2,r*4,r*4)
    g.fillStyle=colour
    for(const k of [1,.61]){
      g.beginPath()
      for(let i=0;i<8;i++){
        const a=i*Math.PI/4,l=r*k*(i%2?.23:1)
        g.lineTo(l*Math.cos(a)*.75,l*Math.sin(a))
      }
      g.closePath();g.fill()
      g.fillStyle='#fffdea'
    }
    g.restore()
  }
  function trail(a,b,c,colour,width){
    const ink=g.createLinearGradient(...a,...c)
    ink.addColorStop(0,colour+'00');ink.addColorStop(.62,colour+'d5');ink.addColorStop(1,colour+'18')
    g.strokeStyle=ink;g.lineWidth=width;g.beginPath();g.moveTo(...a);g.quadraticCurveTo(...b,...c);g.stroke()
  }
  if(id==='Attack'){
    // Follow the cast from the fingertips, leaving the hand silhouette clear.
    trail([258,150],[283,135],[312,159],blue,.9)
    trail([265,179],[289,180],[307,163],gold,.8)
    glint(282,144,3.1,gold);glint(291,175,2.2,blue);glint(312,151,1.65,blue)
  }else if(id==='Skill'){
    const stars=[[239,99],[249,89],[268,84],[257,67],[239,70],[229,58]]
    g.beginPath();for(const point of stars)g.lineTo(...point)
    g.strokeStyle='#c7e5ffad';g.lineWidth=.72;g.stroke()
    trail([230,97],[273,100],[290,71],gold,.78)
    glint(257,67,4.5,gold);glint(239,70,2.6,blue);glint(229,58,3.4,blue)
    glint(280,93,2.2,gold);glint(244,86,1.85,gold)
  }else if(id==='Defend'){
    // Light catches the outward face, away from the supporting palm.
    trail([279,104],[314,154],[286,205],blue,.84)
    glint(294,147,3.8,blue);glint(286,192,3.0,gold);glint(284,110,2.0,gold)
  }else if(id==='Hit'){
    trail([277,135],[286,117],[299,116],blue,.64)
    glint(298,116,2.7,blue);glint(300,140,1.9,gold);glint(280,156,1.6,blue)
  }
  frame.data.set(g.getImageData(0,0,384,384).data)
  return frame
}
