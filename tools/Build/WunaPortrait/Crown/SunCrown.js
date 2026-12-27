'use strict';
// 1024 x 1024 P02 space. This pass is always behind the unmodified body.
const TurnedCrown=(()=>{
  const {PI,sin,cos,min,max}=Math;
  const clamp=x=>min(1,max(0,x)),lerp=(a,b,t)=>a+(b-a)*t;
  function ease(a,b,t){const x=clamp((t-a)/(b-a));return x*x*(3-2*x)}
  const peak=(x,c,r)=>Math.exp(-(((x-c)/r)**2));
  const edge='#442c27',ivory='#fff7d7';
  function path(c,d,fill,stroke,w=1){
    const p=typeof d==='string'?new Path2D(d):d;
    if(fill){c.fillStyle=fill;c.fill(p)}
    if(stroke){c.strokeStyle=stroke;c.lineWidth=w;c.stroke(p)}
  }
  function grad(c,x,y,u,v,...stops){
    const g=c.createLinearGradient(x,y,u,v);
    for(const [k,color] of stops)g.addColorStop(k,color);
    return g;
  }
  function shine(c,x,y,r,color,amount){
    if(amount<.005)return;
    c.save();c.globalAlpha*=clamp(amount);
    const g=c.createRadialGradient(x,y,0,x,y,r);
    g.addColorStop(0,color);g.addColorStop(.32,'rgba(255,192,77,.35)');g.addColorStop(1,'rgba(255,181,66,0)');
    c.fillStyle=g;c.fillRect(x-r,y-r,r*2,r*2);c.restore();
  }
  // P02's resting face looks to screen right (the lotus). Its live head
  // track adds roll. Eye motion intentionally has no influence on the crown.
  const DEG=PI/180,defaultYaw=10;
  const depth=88,rearDepth=32,pitch=.13,halfWidth=111;
  let last;
  function projection(yaw){
    const turn=yaw*DEG,ct=cos(turn),st=sin(turn);
    // Orthographic view of the curved front rail. Resolve x and y at the
    // actual depth of each vertex before applying the head rotation.
    function arc(side,x,y){
      const z=depth*(1-(x/halfWidth)**2);
      return [ct*x+side*z*st,y+pitch*((ct-1)*z-side*x*st)];
    }
    const plane=z=>[ct,-pitch*st,0,1,z*st,pitch*(ct-1)*z];
    // The two stationary profiles use absolute Bézier coordinate pairs.
    // Replace the two small caches when the review angle changes.
    const paths=[new Map(),new Map()];
    function rim(side,d){
      const cache=paths[side<0?0:1];
      if(!cache.has(d)){
        const profile=d.replace(/(-?[\d.]+) (-?[\d.]+)/g,(_,x,y)=>arc(side,+x,+y).join(' '));
        cache.set(d,new Path2D(profile));
      }
      return cache.get(d);
    }
    return {yaw,arc,rim,back:plane(rearDepth),gem:plane(depth)};
  }
  function pose(h,seconds,yaw=defaultYaw){
    if(!last||last.yaw!==yaw)last=projection(yaw);
    const [, , ,x,y,angle]=h,phase=seconds*PI/3;
    const ox=x+.5*sin(phase*2+.2),oy=y-49+1.4*sin(phase*2-.9);
    const oldTilt=angle*.40,tilt=4.25*DEG+angle*.80;
    const cx=ox+49*sin(tilt);
    // Keep the original breathing height of the V at (0,26) despite the
    // new depth and tilt. Both halves and the last shard share this socket.
    const [, , , ,sx,sy]=last.gem;
    const cy=oy+26*cos(oldTilt)-sx*sin(tilt)-(26+sy)*cos(tilt);
    return {ox,oy,oldTilt,cx,cy,tilt,...last};
  }
  function sweep(c,p,side,d,fill,stroke,w){
    path(c,p.rim(side,d),fill,stroke,w);
  }
  // Yellow gold on the lit side, champagne and cool silver on the reverse,
  // matching the two pieces of Wuna's broken sun wheel.
  const enamel='#392b31',milk='#fffbe5',blackGold='#64351f';
  function metal(c,side,profile){
    const l=side===-1;
    const xy=(x,y)=>profile?profile.arc(side,x,y):[x,y];
    return {
      under:l?'#624844':'#834626',recess:l?'#42383c':'#532d21',
      warm:l?'#af8458':'#c17836',tips:l?'#fce9bc':'#ffdc86',
      reflection:l?'#b4a69c':'#d79746',light:l?'#fffdf2':'#fff3b7',
      band:grad(c,...xy(9,1),...xy(105,-11),[0,'#ffecad'],[.17,l?'#e1bc87':'#ffca63'],
        [.27,l?'#918078':'#ae6331'],[.34,'#ffe8ad'],[.52,l?'#ddd2bb':'#ffd38b'],
        [.66,l?'#907567':'#c18440'],[.77,'#f4c875'],[.95,'#fff5d5'],[1,'#fefcf3']),
      rim:grad(c,...xy(3,0),...xy(107,-9),[0,milk],[.24,'#fff3b5'],[.31,l?'#b7a196':'#e9a544'],
        [.45,'#fff8db'],[.60,l?'#eee4cc':'#ffd792'],[.78,'#fff5c8'],[1,'#fffae9'])
    }
  }
  // Keep the inner edge of the ellipse behind both pierced side spires.
  function blade(c,side,lit,pose){
    c.save();c.scale(side,1);
    const rail=metal(c,side,pose);
    const back='M32 -20 Q71 -19 94 -9 L91 -2 Q69 -11 31 -11 Z';
    sweep(c,pose,side,back,rail.recess,edge,1.9);
    sweep(c,pose,side,'M33 -20 Q70 -19 94 -9 L90 -7 Q65 -14 32 -16 Z',rail.band);
    sweep(c,pose,side,'M32 -19 Q64 -19 91 -10',null,rail.light,1.15);
    sweep(c,pose,side,'M34 -13 Q71 -13 89 -4',null,rail.warm,1.4);
    c.restore();
    c.save();c.transform(...pose.back);c.scale(side,1);
    const m=metal(c,side);
    // A fluted two-faced point with a dark opening underneath.
    const spire='M25 -3 Q45 -24 54 -54 Q55 -31 61 -17 L73 -3 L60 1 Q53 -5 48 -16 Q43 -8 36 -1 Z';
    path(c,spire,m.band,edge,2.3);
    path(c,'M53 -51 L49 -27 L44 -17 L30 -6 Q44 -25 53 -51Z',m.light);
    path(c,'M54 -50 L55 -31 L60 -17 L69 -6 L56 -11 L51 -24Z',m.warm);
    path(c,'M53 -49 L53 -29 L56 -14 L51 -23 Z',m.tips);
    path(c,'M53 -45 L48 -17 L34 -5 L44 -18Z',m.reflection);
    path(c,'M52 -37 L49 -18 L42 -10 L47 -22Z',m.recess);
    path(c,'M52 -37 L54 -20 L63 -7 L56 -11 L49 -18 Z',m.under);
    path(c,'M51 -29 L50 -18 L47 -15 Z',m.light);
    path(c,'M50 -17 L59 -10 L69 -5 L60 -3 Z',m.rim);
    path(c,'M54 -44 L57 -24 L63 -14',null,m.light,1.2);
    path(c,'M49 -21 L50 -16 L44 -9 L39 -7 Z',m.tips);
    shine(c,52,-18,22,ivory,.42*lit);
    c.restore();
  }
  function circlet(c,side,lit,pose){
    c.save();c.scale(side,1);
    const m=metal(c,side,pose);
    const outline='M0 14 Q19 1 31 -35 L35 -15 Q38 -8 49 -5 C77 -1 94 -22 111 -39 L103 -12 C94 -4 85 5 63 9 L24 14 L16 15 L0 26';
    sweep(c,pose,side,outline,m.band,edge,2.35);
    // Shadow under the lip, and a continuous pale chamfer on top of it.
    sweep(c,pose,side,'M0 19 L18 9 Q80 7 101 -13 C92 1 62 9 23 13 L15 15 L0 25 Z',m.under);
    sweep(c,pose,side,'M0 18 Q25 4 51 5 Q88 1 102 -15 Q92 -1 65 5 L19 12 Z',m.rim);
    sweep(c,pose,side,'M54 9 L73 4 L91 -3 Q80 5 64 8 Z',m.reflection);
    // Lower sun rays. Sweep the bevel all the way out to the tip.
    sweep(c,pose,side,'M40 -7 C74 7 97 -26 110 -37 L98 -12 Q76 5 40 -3 Z',m.tips);
    sweep(c,pose,side,'M49 -4 Q77 1 108 -35 L93 -12 Q69 -1 49 -4Z',m.rim);
    sweep(c,pose,side,'M78 -10 L110 -37 L96 -15 L82 -8 L88 -14 L73 -6Z',m.light);
    sweep(c,pose,side,'M109 -35 L102 -13 L90 -6 L98 -16 Z',m.under);
    sweep(c,pose,side,'M108 -33 L101 -15 L94 -9Z',m.tips);
    sweep(c,pose,side,'M59 3 Q90 -7 100 -20 L94 -9 Q87 -4 59 3Z',m.warm);
    // Counter-curve below the detached centre. Use the same negative
    // space in both halves so the socket reads before the last shard arrives.
    sweep(c,pose,side,'M0 14 Q17 1 30 -31 L26 -9 L15 7 L0 19Z',m.light);
    sweep(c,pose,side,'M30 -32 Q33 -15 36 -11 L33 -7 L27 -6 Z',m.warm);
    sweep(c,pose,side,'M30 -30 L29 -9 L18 6 L25 -11 Z',m.reflection);
    sweep(c,pose,side,'M30 -22 L31 -9 L44 -4 L32 -4 L23 1 L29 -10Z',m.under);
    sweep(c,pose,side,'M31 -30 L36 -11 L47 -5 L34 -8 Z',m.tips);
    sweep(c,pose,side,'M7 13 L23 -3 L30 -6 L39 -3 Q23 1 7 13 Z',m.rim);
    sweep(c,pose,side,'M0 20 Q19 1 35 1 Q20 7 13 14 Z',m.band);
    sweep(c,pose,side,'M0 17 L14 11 L22 9 L12 16 L0 25 Z',side===1?m.warm:milk);
    sweep(c,pose,side,'M0 18 L10 14 L0 22 Z',side===1?m.tips:m.light);
    // Small inset rhombi aligned with the polished lip.
    sweep(c,pose,side,'M31 5 L49 -2 L68 1 L49 9 Z',m.under,m.recess,1.05);
    sweep(c,pose,side,'M31 5 L49 -2 L65 1 L49 2 Z',m.light);
    sweep(c,pose,side,'M40 4 L49 -1 L58 2 L49 8 Z',m.band,m.recess,1.3);
    sweep(c,pose,side,'M41 4 L49 0 L48 4 L49 7 Z',milk);
    sweep(c,pose,side,'M49 0 L56 2 L48 4Z',m.tips);
    sweep(c,pose,side,'M48 4 L56 2 L49 7Z',m.warm);
    shine(c,...pose.arc(side,8,11),23,'#ffe28d',lit*.62);c.restore();
  }
  function keystone(c,s){
    if(s<=0)return;
    const grow=ease(0,.95,s),turn=ease(.14,.9,s),fall=1-ease(.12,.96,s);
    const glint=peak(s,.30,.18),set=peak(s,.86,.13);
    c.save();c.translate(0,-25-10*fall+1.8*set);
    shine(c,0,0,38,'#ffe59b',.77*glint+.55*set+.09*grow);
    c.save();c.scale(.025+.975*turn,.07+.93*grow);
    c.globalAlpha*=ease(.02,.32,s);
    const tip=grad(c,-8,-32,8,-30,[0,'#b48956'],[.42,'#fff9cf'],[.5,'#fffef0'],[.51,'#ebbe72'],[1,'#ba7733']);
    path(c,'M0 -52 L10 -19 L10 -13 L22 1 L0 35 L-22 1 L-10 -13 L-10 -19Z',tip,edge,2.45);
    path(c,'M0 -50 L-1 -20 L-9 -14 L-9 -19 Z',milk);
    path(c,'M0 -49 L3 -24 L9 -14 L9 -19Z','#e79a3e');
    path(c,'M0 -43 L1 -19 L8 -14 L2 -23Z','#fff2b5');
    path(c,'M0 -37 L4 -18 L0 -15 L-4 -18Z','#ad6e33');
    path(c,'M0 -33 L0 -16 L-3 -18Z','#6e482d');
    path(c,'M0 -30 L2 -19 L0 -17Z',ivory);
    // The table of the amber stone and the open gold setting below it.
    for(const side of [-1,1]){
      c.save();c.scale(side,1);
      const m=metal(c,side);
      path(c,'M0 -18 L9 -13 L21 1 L0 33 L-.5 24 L15 1 L0 -12Z',side<0?m.light:'#f3c066');
      path(c,'M0 -18 L9 -13 L21 1 L15 0Z',side<0?m.tips:'#965126');
      path(c,'M0 -17 L14 -1 L20 1 L16 2Z',m.light);
      path(c,'M21 1 L15 2 L0 33Z',side<0?'#9e6030':milk);
      path(c,'M15 4 L0 29 L0 22Z',side<0?'#f0ba64':'#a7622e');
      path(c,'M6 19 L15 4 L10 14 Z',m.light);
      c.restore();
    }
    const stone=grad(c,0,-12,1,23,[0,'#774025'],[.27,'#d46a18'],[.47,'#ffbc37'],[.77,'#ff952a'],[1,'#a74816']);
    path(c,'M0 -14 L16 1 L0 25 L-16 1 Z',blackGold,enamel,1.45);
    path(c,'M0 -11 L13 2 L0 21 L-13 2 Z',stone,'#ffe095',1.25);
    path(c,'M0 -11 L-5 -1 L-12 2Z','#f6a736');
    path(c,'M0 -11 L12 2 L6 0Z','#ed8322');
    path(c,'M0 20 L-12 2 L-6 3 Z','#bd5717');
    path(c,'M0 20 L12 2 L6 3 Z','#ffe37a');
    path(c,'M0 -8 L2 -.5 L10 2 L2 4 L0 14 L-2 4 L-10 2 L-2 -.5Z','#fffbe1');
    path(c,'M-5 -3 L0 1 L5 -3 L2 2 L5 7 L0 4 L-5 7 L-2 2 Z','#fff7c3');
    path(c,'M0 -2 L4 2 L0 6 L-4 2Z','#fffef4');
    c.restore();
    shine(c,0,4,25,'#fffbe0',.80*glint+.93*set+.17);
    if(glint>.02){
      c.globalAlpha*=glint;
      path(c,'M0 -21 L1 -1 L9 0 L1 1 L0 22 L-1 1 L-9 0 L-1 -1 Z','#fffcde');
    }
    c.restore();
  }
  // The two blades in P02 have unequal widths. Route each split in the
  // unpainted space between its inner and outer rings, in Halo bone space.
  function contours(left){
    const high=left?[[138,-300],[142,-83],[164,-35],[164,-13],[151,9]]:
      [[138,-300],[136,-82],[137,-42],[146,-29],[150,-20],[148,-15],[134,-10],[130,9]];
    const low=left?[[149,49],[132,86],[89,139],[77,236]]:
      [[125,42],[130,71],[109,89],[82,140],[77,236]];
    const join=[[166,6],[177,12],[187,5],[198,14],[225,20],[380,25]];
    const mid=left?-2:2;
    const pathOf=p=>'M'+p.map(pair=>pair.join(' ')).join(' L')+'Z';
    return [pathOf([[mid,-300],...high,...low,[mid,236]]),
      pathOf([...high,...join,[380,-300]]),
      pathOf([high.at(-1),...join,[380,236],...low.reverse()])];
  }
  const masks=[contours(true),contours(false)];
  const sections=[[64,-74,66,-23,0,.15],[191,-29,97,-7,.098,.77],[173,80,59,19,.175,1.05]];
  function sector(c,ring,h,side,n,q,p){
    const [hx,hy,ha]=h;
    const [ax,ay,u,v,lag,spin]=sections[n];
    // Keep R11's initial break. Only guide the moving tips once the new
    // spires appear. The upper pair lands behind the other four sections.
    const join=ease(.335,.465+lag,q);
    const [tx,ty]=n===0?[p.back[0]*u+side*p.back[4],v+p.back[1]*side*u+p.back[5]]:p.arc(side,u,v);
    const ex=lerp(u,tx,join),ey=lerp(v,ty,join);
    const cx=lerp(p.ox,p.cx,join),cy=lerp(p.oy,p.cy,join),tilt=lerp(p.oldTilt,p.tilt,join);
    const mask=masks[side===-1?0:1][n];
    const a=ha*side,b=tilt*side;
    const travel=ease(.135+lag,.47+lag,q);
    const split=ease(.028,.19,q)*(1-ease(.19,.42+lag,q));
    const roll=ease(.126+lag,.47+lag,q);
    const fade=ease(.331+lag,.465+lag,q);
    if(fade>=1)return;
    const dx=ax*cos(a)-ay*sin(a),dy=ax*sin(a)+ay*cos(a);
    const x=lerp(hx+dx*side,cx+(ex*cos(b)-ey*sin(b))*side,travel)+side*(split*(n===0?8:6)+sin(PI*travel)*[4,25,17][n]);
    const y=lerp(hy+dy,cy+ex*sin(b)+ey*cos(b),travel)+split*[-4,-7,6][n];
    c.save();c.globalAlpha*=1-fade;
    c.translate(x,y);c.rotate(lerp(ha,tilt,travel)+side*spin*roll);
    c.scale(lerp(1,n? .54:.51,roll),lerp(1,.09,roll));
    c.translate(-side*ax,-ay);
    c.scale(side,1);c.clip(new Path2D(mask));c.scale(side,1);
    c.rotate(-ha);c.translate(-hx,-hy);c.drawImage(ring,192,0);
    c.restore();
  }
  function draw(c,ring,h,seconds,q,yaw){
    if(q<=.001){c.drawImage(ring,192,0);return}
    const p=pose(h,seconds,yaw);
    const {cx,cy,tilt}=p;
    c.save();c.lineJoin='round';c.lineCap='round';
    if(q<.65){
      for(const s of [-1,1])for(let i=2;i>=0;i--)sector(c,ring,h,s,i,q,p);
    }
    if(q>.005&&q<.635){
      c.save();c.translate(p.ox,p.oy);c.rotate(p.oldTilt);
      c.globalCompositeOperation='source-atop';
      c.fillStyle='#ffd68e';
      c.globalAlpha*=.23*peak(q,.13,.061)+.61*ease(.21,.51,q);
      c.fillRect(0,0,1024,420);c.restore();
    }
    c.translate(cx,cy);c.rotate(tilt);
    const bladeIn=ease(.335,.501,q),ringIn=ease(.521,.68,q);
    const pulse=peak(q,.65,.055),touch=peak(q,.945,.032);
    for(const side of [-1,1]){
      if(bladeIn>0){
        const a=1-bladeIn;
        c.save();c.globalAlpha*=bladeIn;
        c.translate(side*(a*10-1.15*pulse),a*18);c.rotate(side*a*.15);
        c.scale(1-.11*a,1-.5*a);blade(c,side,pulse,p);c.restore();
      }
      if(ringIn>0){
        const a=1-ringIn;
        c.save();c.globalAlpha*=ringIn;c.translate(side*36*a+p.gem[4],25*a+p.gem[5]);
        c.rotate(-side*a*.54);c.translate(-p.gem[4],-p.gem[5]);
        circlet(c,side,touch,p);c.restore();
      }
    }
    c.transform(...p.gem);
    if(ringIn>.98){
      c.save();c.globalAlpha*=ease(.98,1,ringIn);
      path(c,'M-9 9 L0 14 L9 9 L0 18Z',milk);
      path(c,'M0 14 L9 9 L0 18Z','#ffdc8d');
      path(c,'M-8 8 L0 14 L8 8',null,edge,1.65);
      c.restore();
    }
    keystone(c,clamp((q-.722)/.278));
    c.restore();
  }
  return {draw};
})();
if(typeof module==='object')module.exports=TurnedCrown;
