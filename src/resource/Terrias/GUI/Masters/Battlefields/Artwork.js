// 场地静态设计稿，画布统一采用图 5 左上角坐标。只供离线画册排版。
const W = 1600, H = 900, ground = 555;
const fields = [
  {id:'ScorchingCanopy', title:'灼热天幕', limit:9, color:'#ffae68'},
  {id:'SamsaraGarden', title:'轮回花庭', limit:5, color:'#9fe6b7'},
  {id:'MoonDomain', title:'月之领域', limit:1, color:'#c7c6ff'}
];
const sources = {
  far:'ScorchingCanopy/Distance.png', mid:'ScorchingCanopy/Viaduct.png', near:'ScorchingCanopy/Ruins.png',
  grove:'SamsaraGarden/Courtyard.png', bloom:'SamsaraGarden/Lotus.png',
  lake:'MoonDomain/MirrorLake.png', icons:'Badges/Emblems.png'
};
const art = {};
function sheet(w=W,h=H) {
  const c=document.createElement('canvas');
  c.width=w; c.height=h;
  const g=c.getContext('2d',{willReadFrequently:true});
  g.imageSmoothingQuality='high';
  return g;
}
async function loadArt() {
  await Promise.all(Object.entries(sources).map(async ([k,s])=>{
    let im=new Image(); im.src=s;
    await im.decode();
    art[k]=im;
  }));
  await document.fonts.ready;
}
function rect(g,x,y,w,h,c) { g.fillStyle=c; g.fillRect(x,y,w,h); }
function line(g,d,c,w=1) { g.lineWidth=w; g.strokeStyle=c; g.stroke(new Path2D(d)); }
function fill(g,d,c) { g.fillStyle=c; g.fill(new Path2D(d)); }
function txt(g,s,x,y,px,color='#fff1ca',align='left',bold=false) {
  g.fillStyle=color;
  g.font=(bold?'bold ':'')+px+'px Host,"Microsoft YaHei",sans-serif';
  g.textAlign=align; g.textBaseline='middle'; g.fillText(s,x,y);
}
function halo(g,x,y,r,sy,c) {
  g.save();g.translate(x,y);g.scale(1,sy);
  let l=g.createRadialGradient(0,0,0,0,0,r);
  l.addColorStop(0,c);l.addColorStop(1,'transparent');
  rect(g,-r,-r,2*r,2*r,l);g.restore();
}
function star(g,x,y,r,c) {
  g.save();g.translate(x,y);g.scale(r,r);
  fill(g,'M0 -1 L.13 -.16 .72 0 .13 .16 0 1 -.13 .16 -.72 0 -.13 -.16Z',c);
  g.restore();
}
// 每条裂隙起于同一桥面，各自沿砌块分叉。顺序由中央向两翼展开。
const seams=[
  [868,'M0 0l-5 7 2 5 -7 8 3 7 -13 9 -4 10 -10 4 M-10 20l-13 3 -6 7 -11 1 M-20 36l8 4 3 8'],
  [735,'M0 0l4 9 -3 4 10 6 -4 10 4 3 -5 10 -15 5 -7 10 M11 19l10 1 6 4 M7 29l-14 -3 -11 6'],
  [951,'M0 0l-7 4 2 10 -8 10 2 8 -12 7 4 12 -4 18 8 8 -7 21 M-13 24l9 -1 11 4 7 8 M-23 69l-6 3 -4 14'],
  [687,'M0 0l-5 10 7 7 -11 10 4 9 -7 8 2 13 -5 11 4 10 -8 15 -3 22 M-5 36l8 2 10 16 M-10 57l-14 8 -3 9'],
  [367,'M0 0l5 11 -6 6 8 10 -4 9 15 7 -1 7 M7 27l13 -4 12 2 M3 36l-14 8 -10 -1 -7 7'],
  [447,'M0 0l10 7 -3 7 3 10 -12 10 -7 1 -4 7 -14 5 M10 24l13 2 4 8 6 5 -5 8 5 5 0 14 -8 10 2 25 -12 12 2 33 M33 66l-12 4 -13 13'],
  [1405,'M0 0l-1 6 8 8 -5 10 6 9 -15 9 -6 1 -3 9 M2 24l-10 3 -6 10 M8 33l13 1 5 5 10 0 5 6'],
  [286,'M0 0l-9 9 4 9 -11 9 -1 10 -16 4 -7 8 3 9 -8 11 M-5 18l11 5 4 5 8 0 M-17 37l10 11 -2 8'],
  [1168,'M0 0l3 5 -8 10 7 9 -3 11 -14 5 -4 11 -9 4 -3 10 -13 8 2 13 -7 18 1 16 -11 18 M2 24l10 1 3 3 9 1 M-42 86l9 2 4 10 5 5']
];
function fracture(level,first=0) {
  const g=sheet();
  for(const [x,d] of seams.slice(first,level)){
    g.save(); g.translate(x,550); g.lineJoin='bevel';
    halo(g,0,24,87,.77,'#fb51104c');
    const light=g.createLinearGradient(0,0,0,98);
    light.addColorStop(0,'#fff9af');light.addColorStop(.34,'#ffb32d');
    light.addColorStop(.79,'#f83f0e');light.addColorStop(1,'#8a13152c');
    line(g,d,'#4b0b17a5',6.3);
    g.shadowColor='#ff3c06';g.shadowBlur=9;
    line(g,d,'#eb3505ac',3.1);line(g,d,light,1.6);
    fill(g,'M-2 1l5 -1 -2 3h-2Z','#ffe599');
    g.shadowBlur=0;
    g.restore();
  }
  g.globalCompositeOperation='destination-in';
  bridge(g); return g.canvas;
}
function bridge(g) { g.drawImage(art.mid,-25,384,1650,550); }
function sun(g,level,layer) {
  if(layer==='far'){
    g.drawImage(art.far,0,0,1600,900);
    if(level>3){
      g.globalCompositeOperation='screen';
      halo(g,866,238,level>6?294:190,.9,level>6?'#ff500b6b':'#fe601120');
      if(level===9)halo(g,866,238,97,1,'#fff7a9ee');
      g.globalCompositeOperation='source-over';
    }
  }
  if(layer==='mid'){
    bridge(g);
    g.drawImage(fracture(level),0,0);
    halo(g,801,589,61,.8,level>6?'#ff5b1399':'#f9441c55');
    star(g,801,589,level>6?12:6,'#ffe3a0');
  }
  if(layer==='near'){
    g.drawImage(art.near,-68,4,1692,952);
    for(let j=0;j<21+level*6;j++){
      const x=(j*541+79)%1590, y=(j*j*31+j*43+137)%494+198;
      if((x>443&&x<681||x>978&&x<1420)&&y<648)continue;
      halo(g,x,y,10,.88,'#fa481266');
      rect(g,x,y,1+j%3,2+j%4,j%2?'#ff9752':'#ee5026');
    }
  }
}
function garden(g,level) {
  g.drawImage(art.grove,0,0,W,H);
  const buds=[[274,654,102],[1312,693,98],[378,704,88],[1430,620,78],[823,683,118]];
  for(let [i,[x,y,d]] of buds.entries()){
    let b=(level>i?(i===4?2:1):0);
    if(b)halo(g,x,y-9,d*.84,.57,i===4?'#ffe9a2a6':'#ff976155');
    for(let r of [1,.76]){
      g.strokeStyle=b?'#ffc189be':'#85e6d383'; g.lineWidth=1.25;
      g.beginPath();g.ellipse(x,y,d*.58*r,7*r,0,0,Math.PI*2);g.stroke();
    }
    g.drawImage(art.bloom,b*724,0,724,724,x-d*.5,y-d*.72,d,d);
    if(i===4&&level===5) for(let n of [-1,1]){
      g.save();g.translate(x,y);g.scale(n,1);
      line(g,'M25 1q42 -11 57 1t29 3q20 -5 43 1M52 9q27 4 44 0','#ffd785b0',1.6);
      star(g,115,2,8,'#ffef9e');g.restore();
    }
  }
}
function lake(g) {
  g.drawImage(art.lake,-12,-14,1624,914);
  for(let [x,y,r] of [[174,431,5],[463,260,4],[1024,183,4],[877,485,5],[711,667,5],[845,732,8],[955,616,4],[407,696,4],[1440,437,6],[1356,721,5],[186,619,4]]){
    halo(g,x,y,15,1,'#c1deff5e');
    star(g,x,y,r,'#f1fbff');
  }
}
function picture(k,level,layer='all') {
  const g=sheet();
  if(k===0){
    if(layer==='all'){
      for(const part of ['far','mid','near'])g.drawImage(picture(k,level,part),0,0);
    }else sun(g,level,layer);
  } else if(k===1)garden(g,level); else lake(g);
  return g.canvas;
}
