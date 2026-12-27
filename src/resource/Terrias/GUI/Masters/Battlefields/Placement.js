// 图 5 上的原生界面按实机像素位置取景。原始截图、游戏字体与敌人仅用于本机看稿。
const reference = {
  shot:'shot.png', witch:'witch.png', crystal:'crystal.png', gold:'gold.png'
};
function contacts(g) {
  for(const [x,w] of [[586,79],[1107,58],[1313,57]]){
    halo(g,x,555,w,.14,'#070415d2');
    halo(g,x,555,w*.85,.06,'#050309f3');
  }
  g.drawImage(art.witch,488.5,358.5,211,211);
  g.imageSmoothingEnabled=false;
  g.drawImage(art.crystal,899,136,421,421);
  g.drawImage(art.gold,1105,136,421,421);
  g.imageSmoothingEnabled=true;
}
function retain(g,d){
  g.save();g.clip(new Path2D(d));
  g.drawImage(art.shot,0,0);g.restore();
}
function box(g,x,y,w,h){g.drawImage(art.shot,x,y,w,h,x,y,w,h);}
function controls(g){
  // 头像、生命、遗物、金币与真理
  retain(g,'M9 76L19 40 51 11 83 1 148 6 166 18 223 16 477 16 495 20 498 32 526 36 495 41 492 59 214 59 194 65 176 78 159 108 151 132 118 155 88 165 57 158 23 134Z');
  box(g,171,62,262,18);
  box(g,169,83,43,44);
  for(let i=1;i<6;i++)box(g,170+45*i,85,42,40);
  box(g,71,172,80,30);box(g,72,208,81,29);
  box(g,7,534,67,67);
  // 右上菜单与四枚意图
  retain(g,'M1183 38H1204V14H1234V9H1588V14H1600V71H1588V76H1234V71H1205V44H1183Z');
  for(const [x,y] of [[1070,295.5],[1142.5,298.5],[1273.5,296.5],[1347.5,299.5]]){
    retain(g,'M'+x+' '+(y-36)+'l31 18v36l-31 18 -31 -18v-36Z');
  }
  retain(g,'M1062 340l3 -4h8l3 4v13l-4 4h-7l-3 -4v-3l5 -1v-5h-5Z M1134 340l2 -4h9l2 4v13l-3 4h-7l-3 -4Z M1265 345l8 -8h6v16h2v2h-2v3h-6v-4h-8Z M1338 341l6 -5h7v14h3v8h-16v-8h4v-4h-4Z');
  // 血条、状态及名字
  for(const [x,name] of [[492,'乌娜'],[1007,'活性晶簇'],[1212,'吞金兽']]){
    retain(g,'M'+x+' 556l6 13 12 -4v29l-18 22 -18 -22v-29l12 4Z');
    box(g,x+18,584,160,21);
    if(x===492)retain(g,'M532 574L550 570 560 564 619 564 631 570 648 574 625 579 620 582 560 582 552 579Z');
    else{
      g.save();g.shadowColor='#100b26';g.shadowBlur=4;
      txt(g,name,x+100,575,15,'#fcfcff','center',true);g.restore();
    }
  }
  for(const [x,w,digits] of [[510,132,[529,556,582,609,635]],[1025,53,[1043,1070]],[1230,80,[1248,1275,1302]]]) {
    box(g,x,609,w,26);
    for(let u of digits)box(g,u,632,10,12);
  }
  // 手牌、牌堆、能量与回合按钮
  for(const x of [418,691,964])box(g,x,742,173,158);
  retain(g,'M0 612Q-1 651 37 661Q80 663 90 708L97 721 62 753H0Z');
  retain(g,'M0 684L41 685 73 720 92 737 169 771 187 785 211 802Q249 812 260 846Q276 883 314 900H0Z');
  for(const [x,y,r] of [[125,773,62],[222,858,36],[1470,769,63],[1558,713,36],[1411,859,37]]){
    g.save();g.beginPath();g.arc(x,y,r,0,2*Math.PI);g.clip();g.drawImage(art.shot,0,0);g.restore();
  }
  retain(g,'M1390 900V854L1408 807 1452 732 1458 708Q1527 680 1557 676L1600 689V900Z M1368 667L1404 697 1415 702 1417 712 1438 730 1436 734 1410 715 1402 714 1398 704Z');
}
// 图标母版只含主体。数字、聚焦标记与说明单独排版。
function glyph(k){
  const g=sheet(64,64);
  g.drawImage(art.icons,k*724,0,724,724,0,0,64,64);
  return g.canvas;
}
function bevel(g,x,y,w,h,bright,background='#0a0926f7'){
  const p=(a,t)=>'M'+(x+a+t)+' '+(y+a)+'h'+(w-2*a-2*t)+'l'+t+' '+t+'v'+(h-2*a-2*t)+'l-'+t+' '+t+'h-'+(w-2*a-2*t)+'l-'+t+' -'+t+'v-'+(h-2*a-2*t)+'Z';
  fill(g,p(0,7),'#1b1422');
  fill(g,p(1,6),bright);fill(g,p(2.5,5),'#6e5140');
  fill(g,p(4,4),background);line(g,p(5.5,3),'#423348',1);
  for(let ix of [x+6,x+w-6])for(let iy of [y+6,y+h-6]){
    fill(g,'M'+ix+' '+(iy-2.5)+'l2.5 2.5 -2.5 2.5 -2.5 -2.5Z','#fbe7a1');
  }
}
function badge(g,k,level,x=537,y=17,focus=false) {
  const f=fields[k], max=level===f.limit;
  g.save();g.translate(x,y);
  if(focus||max)halo(g,32,32,61,1,f.color+'4d');
  bevel(g,0,0,64,64,max?f.color:'#efd69a');
  halo(g,32,32,30,1,f.color+'48');
  g.drawImage(glyph(k),6,6,52,52);
  if(k!==2){
    fill(g,'M7 59H57V79L52 84H12L7 79Z','#21172a');
    fill(g,'M8 60H56V78L51 83H13L8 78Z',max?f.color:'#dac083');
    fill(g,'M9 61H55V78L51 81H13L9 78Z','#0c0924');
    txt(g,String(level),21,70.2,17,max?f.color:'#fff','center',true);
    txt(g,'/',32,70,13,'#c7ad7e','center');
    txt(g,String(f.limit),43,70,15,'#ffeab0','center');
  }
  if(focus)for(const [x,y,i,j] of [[-4,-4,1,1],[68,-4,-1,1],[-4,68,1,-1],[68,68,-1,-1]]){
    line(g,'M'+(x+i*10)+' '+y+'H'+x+'v'+j*10,'#fff3ca',2);
  }
  g.restore();
}
function hint(g,k,n,x=610,y=18) {
  const f=fields[k],detail=[
    ['每轮回合开始时，所有存活单位','获得 '+n+' 层灼烧。','超出灼烧上限的部分转化为等量焚身。'],
    ['每轮回合开始时，所有存活单位','恢复最大生命的 '+(5*n)+'%。',n===5?'每次结算额外获得 30 层重生。':'达到 5 层后，每次结算额外获得 30 层重生。'],
    ['感电、绽放和结晶保留原反应效果，','并额外触发对应的月反应。','离开领域时计数暂停，再次进入时接续。']
  ][k];
  g.save();g.translate(x,y);
  bevel(g,0,0,392,144,'#edd097');
  txt(g,f.title,18,24,20,'#ffe6a4','left',true);
  txt(g,k===2?'场地':'场地   '+n+' / '+f.limit,373,24,16,f.color,'right');
  rect(g,17,43,357,1,'#78634e');
  for(let [i,s] of detail.entries())txt(g,s,18,64+i*28,i===2?16:18,i===1?f.color:i===2?'#dad5ea':'#f4effb');
  g.restore();
}
// 下列均为纸上状态，不读取战斗数据。保留单层透明导出供原画检查。
function layout(k,n,view='battle',hints=false) {
  const g=sheet();
  if(view==='original')g.drawImage(art.shot,0,0);
  else if(view==='emblems')return emblemBoard();
  else if(view==='proof')return proof();
  else if(view==='art')return picture(k,n);
  else if(['far','mid','near'].includes(view))return picture(0,n,view);
  else if(view==='battle'){
    if(k===0){ g.drawImage(picture(k,n,'far'),0,0);g.drawImage(picture(k,n,'mid'),0,0); }
    else g.drawImage(picture(k,n),0,0);
    contacts(g);
    if(k===0)g.drawImage(picture(k,n,'near'),0,0);
    controls(g);
    badge(g,k,n,537,17,hints===true);
    if(hints===true)hint(g,k,n);
    if(hints==='entry'){
      bevel(g,607,24,126,40,'#d1ad71');
      txt(g,fields[k].title,670,44,19,'#fff0c2','center');
    }
  }
  return g.canvas;
}
function heading(g,label,caption){
  rect(g,0,0,W,H,'#10111c');
  txt(g,label,58,62,35,'#ffedce');
  txt(g,caption,1540,65,20,'#b8b6cc','right');
  rect(g,60,112,1480,1,'#5d4d44');
}
function emblemBoard(){
  const g=sheet();
  heading(g,'场地徽章','图标原件与战斗中的显示尺寸    /    1600 × 900');
  for(const [i,x] of [54,558,1062].entries()){
    const f=fields[i],n=[3,4,1][i];
    rect(g,x,150,484,675,'#191927');
    rect(g,x,150,484,3,f.color);
    g.drawImage(picture(i,n),0,64,W,810,x,153,484,245);
    rect(g,x,153,484,245,'#0909179e');
    halo(g,x+242,275,125,1,'#050516c0');
    g.drawImage(art.icons,i*724,0,724,724,x+153,183,178,178);
    txt(g,f.title,x+242,436,27,'#fff3de','center');
    rect(g,x+32,470,420,1,'#464358');
    const pos=[x+78,x+188,x+298,x+408];
    g.drawImage(glyph(i),pos[0]-32,498);
    g.drawImage(glyph(i),pos[1]-16,514,32,32);
    badge(g,i,n,pos[2]-32,498);
    badge(g,i,f.limit,pos[3]-32,498,i===2);
    for(const [j,label] of ['64 px','32 px','常驻',i===2?'聚焦':'满层'].entries()){
      txt(g,label,pos[j],608,17,'#c6c1d5','center');
    }
    hint(g,i,n,x+46,650);
  }
  return g.canvas;
}
function grid(g,x,y,w,h){
  rect(g,x,y,w,h,'#1d1e2b');
  for(let b=0;b<h;b+=16)for(let a=0;a<w;a+=16)
    if((a+b)%32===0)rect(g,x+a,y+b,Math.min(16,w-a),Math.min(16,h-b),'#262837');
}
function proof(){
  const g=sheet();
  heading(g,'灼热天幕   ·   景层分解','赤日与焦城   /   黑曜桥   /   炭柱与灰烬');
  for(let [i,key] of ['far','mid','near'].entries()){
    const y=141+245*i;
    grid(g,54,y,368,207);
    g.drawImage(picture(0,9,key),54,y,368,207);
    txt(g,['后景','中景','前景'][i],448,y+87,24,'#ffedce');
    txt(g,['赤日','桥面','断柱'][i],448,y+126,18,'#c6bfd0');
  }
  g.drawImage(picture(0,9),544,150,1008,567);
  txt(g,'天幕 9 层 · 三景合成',544,759,26,'#ffedce');
  txt(g,'中景沿角色脚底定位。前景保留中央视野，桥洞透出后方熔岩。',544,810,20,'#c6bfd0');
  return g.canvas;
}
