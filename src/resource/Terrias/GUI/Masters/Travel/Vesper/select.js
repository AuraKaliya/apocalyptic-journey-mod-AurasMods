"use strict";

// Neutral coordinates in a 350 × 700 panel. The portrait stays upright in the diagonal layout.
const characters = [
  { id:"Loneer", src:"assets/Loneer.png", name:"洛妮尔", sigil:"astra", accent:"#ccc1ff", ink:"#171333", tint:"#7a6fdd",
    width:686, x:124, y:71, anchor:60.5 },
  { id:"Wuna", src:"assets/Wuna.png", name:"乌娜", sigil:"sun", accent:"#ffcd84", ink:"#29141b", tint:"#d88439",
    width:788, x:183, y:-3, anchor:58 },
  { id:"Olimya", src:"assets/Olimya.png", name:"奥莉米娅", sigil:"prism", accent:"#febde6", ink:"#23112b", tint:"#b04b97",
    width:765, x:175, y:23, anchor:47.8 },
  { id:"Columbina", src:"assets/Columbina.png", name:"哥伦比娅", sigil:"luna", accent:"#a7daff", ink:"#0c1a38", tint:"#517ee9",
    width:748, x:157, y:37, anchor:41.5 }
];

// Keep CSS custom properties compact in the portable edition. Some engines
// discard properties with multi-megabyte image values before painting.
function localUrl(src) {
  if (!src.startsWith("data:")) return src;
  const raw=atob(src.slice(src.indexOf(",")+1));
  const bytes=new Uint8Array(raw.length);
  for(let n=0;n<bytes.length;n++) bytes[n]=raw.charCodeAt(n);
  return URL.createObjectURL(new Blob([bytes],{type:"image/png"}));
}
characters.forEach(c=>{c.src=localUrl(c.src)});

const $ = (query, node=document) => node.querySelector(query);
const $$ = (query, node=document) => [...node.querySelectorAll(query)];
const stage = $("#stage");
const main = $("main");
const roster = $(".roster");

const guide = $("#guide");

const confirmButton = $(".confirm");

const fullscreen = $(".fullscreen");
const notice = $(".notice");
const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)");
let current = 1;
let dialog = null;
let lastFocus;
let confirmed = false;
let tabNavigation = false;

function layout() {
  const {clientWidth,clientHeight} = document.documentElement;
  const tall = clientWidth / clientHeight < 1.04;
  stage.classList.toggle("portrait", tall);
  const scale = Math.min(clientWidth / stage.offsetWidth, clientHeight / stage.offsetHeight);
  stage.style.setProperty("--scale", scale);
}
layout();
addEventListener("resize", layout);
if (window.visualViewport) visualViewport.addEventListener("resize", layout);

function stars() {
  const cross = (x,y,size,delay,period) => `<g transform="translate(${x} ${y})">
    <g class="glimmer" style="--phase:-${delay}s;--period:${period}s">
      <use href="#spark" x="${-size/2}" y="${-size/2}" width="${size}" height="${size}"/>
    </g>
  </g>`;
  const points = [
    [115,211,13],[51,811,11],[234,179,12],[599,39,10],[785,30,8],[934,181,9],
    [1198,45,10],[1364,170,14],[1556,94,23],[1742,163,11],[1854,339,20],[1790,716,13],
    [125,920,11],[368,1054,12],[806,903,19],[777,1040,10],[1131,919,11],[1285,998,12],
    [1502,927,12],[1715,887,9],[1875,953,16],[66,1043,9]
  ];
  $("#firmament").innerHTML = `
    <svg viewBox="0 0 1920 1080" preserveAspectRatio="xMidYMid slice">
      <g class="skyline">
        <path d="M-208 539A1168 556 0 0 1 2128 539A1168 713 0 0 1-208 539Z"/>
        <path d="M-220 539A1180 566 0 0 1 2140 539A1180 725 0 0 1-220 539Z" stroke-dasharray="1 9" stroke-width="2.3"/>
        <path d="M-20 785Q316 986 797 1002M1940 785Q1604 986 1123 1002" opacity=".65"/>
        <path d="M-20 798Q316 999 797 1015M1940 798Q1604 999 1123 1015" stroke-dasharray="1 9" opacity=".84"/>
      </g>
      ${points.map(([x,y,d],i)=>cross(x,y,d,i*.73%4,2.3+i%5*.42)).join("")}
    </svg>`;
  $(".constellation").innerHTML = Array.from({length:12},(_,index) => `
    <g transform="rotate(${index*30})">
      <path d="M0-429 305-303 429 0" opacity=".24"/>
      <circle cy="-429" r="14" opacity=".65"/>
      <circle cy="-429" r="19" opacity=".4"/>
      <use href="#spark" x="-18" y="-447" width="36" height="36" stroke="none"/>
      <use href="#spark" x="-7" y="-359" width="14" height="14" stroke="none" transform="rotate(15)"/>
    </g>`).join("");
}
stars();

// The mask is generated once. Watercolour-scale billows and fine grain displace
// the two fades. The centre remains fully opaque, including the face and hands.
function seeded(seed) {
  return () => {
    seed = (Math.imul(1664525, seed) + 1013904223) >>> 0;
    return seed / 4294967296;
  };
}

const smooth = n=>n*n*(3-2*n);
const unit = n=>Math.max(0,Math.min(1,n));
function noise(w,h,random){
  const field = new Float32Array(w*h);
  for (let step=160,weight=1; step>=2.5; step/=2,weight*=.665) {
    const cols = Math.ceil(w/step)+1;
    const grid = Float32Array.from({length:cols*(1+Math.ceil(h/step))},()=>random()-.5);
    for (let y=0; y<h; y++) {
      const row = Math.floor(y/step);
      const dy = smooth(y/step-row);
      for(let x=0;x<w;x++) {
        const col = Math.floor(x/step);
        const dx = smooth(x/step-col);
        const i = row*cols+col;
        const top = grid[i]*(1-dx) + grid[i+1]*dx;
        const bottom = grid[i+cols]*(1-dx) + grid[i+cols+1]*dx;
        field[y*w+x] += (top*(1-dy)+bottom*dy)*weight;
      }
    }
  }
  return field;
}

function makeDissolve() {
  const random = seeded(817);
  const w = 700, h = 1400;
  const sheet = document.createElement("canvas");
  sheet.width = w;
  sheet.height = h;
  const ctx = sheet.getContext("2d");
  const image = ctx.createImageData(w,h);
  const field=noise(w,h,random);
  for(let j=0;j<w*h;j++) {
    const x=j%w/(w-1)*2-1;
    const y=Math.floor(j/w)/(h-1);
    const t = Math.min((y-.047)/.247, (.862-y)/.294) - x*x*.16;
    const u = unit(t);
    const edge = 4*u*(1-u);
    const rough = field[j]*.47+(random()-.5)*.17;
    image.data[j*4+3] = 255*smooth(unit(u+rough*edge));
  }
  ctx.putImageData(image,0,0);
  stage.style.setProperty("--wash", "url("+localUrl(sheet.toDataURL())+")");
}
makeDissolve();

// Seed the dust to keep its arrangement stable across selections and exports.
function dust(index) {
  const rand = seeded(137+index*993);
  let points = "";
  for (let i=0;i<182;i++) {
    const x = Math.round(rand()*350);
    const y = Math.round(i<55 ? rand()*166 : 418+rand()*275);
    const r = Math.round(rand()**4*14+5)*.1;
    const behindText = (y>565 && y<658 && x>60 && x<290) || (y<83 && x>141 && x<209);
    const a = ((.13+rand()*.75)*(behindText ? .15 : 1)).toFixed(2);
    if (i%18===0) {
      const d = Math.round(6+rand()*11);
      points += `<use href="#spark" x="${x-d/2}" y="${y-d/2}" width="${d}" height="${d}" opacity="${a}"/>`;
    } else {
      points += `<circle cx="${x}" cy="${y}" r="${r.toFixed(1)}" opacity="${a}"/>`;
    }
  }
  return `<svg viewBox="0 0 350 700" class="dust" fill="currentColor">${points}</svg>`;
}

function lightDust() {
  const rand = seeded(301);
  const flecks = Array.from({length:56},(_,i) => {
    const x = Math.round((rand()-.5)*289);
    const y = Math.round(138-rand()**1.8*124);
    const a = ((.34+rand()*.66)*Math.min(1,y/105)).toFixed(2);
    const r = Math.round(4+rand()**3*10)/10;
    return i%16===0 ?
      `<use href="#spark" x="${x-5}" y="${y-5}" width="10" height="10" opacity="${a}"/>` :
      `<circle cx="${x}" cy="${y}" r="${r}" opacity="${a}"/>`;
  });
  return `<svg class="flecks" viewBox="-165 0 330 150" fill="currentColor">
    <g>${flecks.slice(0,27).join("")}</g><g>${flecks.slice(27).join("")}</g></svg>`;
}
const motes = lightDust();

// Paint masks use each original illustration's 941 px coordinate system.
// The focus path protects skin, fabric, magic and other light details from the paper filter.
const poses = [
  {
    size:1.14, dx:-42, dy:17, glow:"#b8a6ff", base:"#5348cc", cx:564, cy:231,
    core:"M397 131 Q469 56 548 118 Q621 135 618 245 L602 311 L663 367 L702 466 Q839 473 813 616 L711 719 L818 977 L252 1052 L175 850 L387 702 L407 539 L461 435 L484 290 L390 257 Z M614 322 L670 234 L717 137 L816 147 L851 231 L845 321 L755 360 L688 537 L647 436 Z"
  },
  {
    size:1.055, dx:3, dy:9, glow:"#ffcd92", base:"#db6728", cx:543, cy:300,
    core:"M442 270 Q524 176 576 225 Q642 275 611 363 L672 445 L633 532 L666 595 Q773 632 844 764 L794 835 L661 808 L667 975 L490 1034 L105 984 L251 799 L383 682 L457 613 L473 515 L396 433 L329 392 L379 363 L471 369 Z M88 245 L141 140 L210 270 L377 361 L321 437 L179 454 L98 531 L178 301 Z"
  },
  {
    size:1.095, dx:-5, dy:8, glow:"#f2a7e1", base:"#973a99", cx:447, cy:279,
    core:"M232 120 L294 101 L420 151 L532 91 L606 194 L647 283 L702 334 L545 327 L618 390 L648 462 L687 512 L682 653 L581 722 L752 974 L292 1081 L155 934 L221 712 L211 535 L327 452 L408 383 L371 308 L352 230 Z M585 462 L706 470 L819 462 L752 532 L661 520 Z M744 400 L800 364 L852 416 L787 464 Z"
  },
  {
    size:1.13, dx:11, dy:-9, glow:"#9fceff", base:"#4c6dd1", cx:399, cy:256,
    core:"M336 271 Q348 166 477 196 L540 211 L582 151 L552 262 L493 309 L504 403 L541 487 L617 596 L677 661 L627 738 L555 705 L653 839 L592 1011 L241 1034 L165 817 L247 662 L176 628 L267 550 L301 472 L372 368 Z M78 637 L190 586 L207 631 L71 667 Z M606 625 L782 695 L750 725 L646 695 Z"
  }
];

function softPath(path) {
  const map = document.createElement("canvas");
  map.width=941;
  map.height=1100;
  const ctx = map.getContext("2d");
  const p = new Path2D(path);
  ctx.lineJoin="round";
  ctx.filter="blur(24px)";
  ctx.lineWidth=18;
  ctx.fill(p);
  ctx.stroke(p);
  ctx.filter="blur(9px)";
  ctx.fill(p);
  return "url("+localUrl(map.toDataURL())+")";
}

function mistEdge() {
  const random=seeded(31982);
  const map=document.createElement("canvas");
  const w=map.width=941, h=map.height=1100;
  const ctx=map.getContext("2d");
  const pixels=ctx.createImageData(w,h);
  const f=noise(w,h,random);
  for(let j=0;j<f.length;j++) {
    const x=j%w, y=Math.floor(j/w);
    const edge=Math.min(x/142,(w-x)/144, y/132, (989-y)/318);
    const oval=1-Math.hypot((x-466)/592,(y-456)/608);
    const k=unit(Math.min(edge,oval*3.45));
    const dispersion=f[j]*.36+(random()-.5)*.132;
    const alpha=unit(k+4*k*(1-k)*dispersion);
    pixels.data[j*4+3]=Math.round(255*smooth(alpha));
  }
  ctx.putImageData(pixels,0,0);
  stage.style.setProperty("--mist-edge","url("+localUrl(map.toDataURL())+")");
}
mistEdge();

const portraits = characters.map((character,i)=>{
  const pose = poses[i];
  const figure=document.createElement("div");
  figure.className="portrait-art";
  figure.style.cssText=`--picture:url("${character.src}");--factor:${pose.size};--dx:${pose.dx}px;--dy:${pose.dy}px;--aura:${pose.glow};--base:${pose.base};--cx:${pose.cx}px;--cy:${pose.cy}px`;
  figure.style.setProperty("--core",softPath(pose.core));
  figure.innerHTML=`<span class="halo"></span><div class="painting">
    <div class="falloff"><div class="bloom"></div><div class="fringe"></div><div class="pigments"></div><div class="focus"></div></div>
    <div class="haze"></div>
  </div>`;
  $(".portraits").append(figure);
  return figure;
});

function showPortrait(index) {
  portraits.forEach((p,i)=>p.classList.toggle("present",i===index));
  stage.style.setProperty("--aura",poses[index].glow);
  stage.style.setProperty("--base",poses[index].base);
  const {name,id,sigil}=characters[index];
  $(".signature h2").textContent=name;
  $(".signature p").textContent=id;
  $(".signature .symbol use").setAttribute("href","#"+sigil);
  if(!reduceMotion.matches && ready)
    $(".signature").animate([{opacity:0,translate:"0 12px"},{opacity:1,translate:"0 0"}],
      {duration:520,delay:130,fill:"backwards",easing:"cubic-bezier(.15,.8,.22,1)"});
}

function createCard(character, index) {
  const {id,name,sigil,accent,ink,tint,width,x,y,anchor} = character;
  const card = document.createElement("button");
  card.id = id;
  card.className = "card";
  card.setAttribute("role","radio");
  card.setAttribute("aria-label",name + " · " + id);
  card.setAttribute("aria-posinset",index+1);
  card.setAttribute("aria-setsize",characters.length);
  card.style.cssText = `--accent:${accent};--ink:${ink};--tint:${tint};--width:${width}px;--x:${x}px;--y:${y}px;--anchor:-${anchor}%`;
  card.innerHTML = `
    <span class="spot" aria-hidden="true"><span class="rays"></span><span class="mist"></span>${motes}</span>
    <span class="paper" aria-hidden="true">
      <span class="art"><img src="${character.src}" draggable="false" alt=""></span>
      <span class="vignette"></span>
      <span class="key-light"></span>
      ${dust(index)}
      <svg class="outline"><use href="#frame"/></svg>
      <span class="flag">
        <svg class="nimbus"><use href="#nimbus"/></svg>
        <svg class="badge"><use href="#${sigil}"/></svg>
      </span>
      <span class="foil"></span>
      <span class="shine"></span>
    </span>
    <span class="identity">
      <svg class="divider" aria-hidden="true"><use href="#divider"/></svg>
      <span class="name">${name}</span>
      <span class="roman" lang="en">${id}</span>
    </span>
    <span class="focus-trim" aria-hidden="true">
      <svg class="edge"><use href="#lit-frame"/></svg>
      <span class="hotspot"></span>
      <svg class="tick"><use href="#tick"/></svg>
      <svg class="glint a"><use href="#polar"/></svg>
      <svg class="glint b"><use href="#spark"/></svg>
      <svg class="glint c"><use href="#spark"/></svg>
    </span>`;
  card.addEventListener("click", () => { if (!confirmed) choose(index); });
  card.addEventListener("pointermove", e => {
    if (reduceMotion.matches || e.pointerType !== "mouse" || confirmed || dialog) return;
    const b = card.getBoundingClientRect();
    const rx = (e.clientX-b.left)/b.width, ry = (e.clientY-b.top)/b.height;
    card.classList.add("tilt");
    card.style.setProperty("--pitch", (0.5-ry)*5+"deg");
    card.style.setProperty("--yaw", (rx-0.5)*8+"deg");
    card.style.setProperty("--mx", rx*100+"%");
    card.style.setProperty("--my", ry*100+"%");
  });
  card.addEventListener("pointerleave", () => straighten(card));
  const lane = document.createElement("div");
  lane.className="lane";
  lane.append(card);
  roster.append(lane);
  return card;
}
const cards = characters.map(createCard);

function straighten(card) {
  card.classList.remove("tilt");
  for (const prop of ["--pitch","--yaw","--mx","--my"]) card.style.removeProperty(prop);
}

const cycle = $(".cycle");
const timer = $(".progress");
const modulo = n=>(n+cards.length)%cards.length;
const lanes=cards.map(card=>card.parentElement);
const markers = characters.map((c,i)=>{
  const m=document.createElement("button");
  m.className="mark";
  m.setAttribute("aria-label","选取"+c.name);
  m.addEventListener("click",()=>choose(i));
  $(".marks").append(m);
  return m;
});
const locations = [-242,-35,171,410,649,857,1065,1273];
const at = slot=>"translateX("+locations[slot+2]+"px)";
const curve = {duration:760, easing:"cubic-bezier(.18,.72,.18,1)"};
let ready=false;
let elapsed=0;
const interval=6200;
let playing=!reduceMotion.matches;
let holding=false;

function setPlaying(value) {
  playing=value;
  elapsed=0;
  timer.style.strokeDashoffset="1";
  cycle.title=playing?"暂停轮播":"继续轮播";
  cycle.setAttribute("aria-label",cycle.title);
  $("use",cycle).setAttribute("href",playing?"#pause":"#play");
}
setPlaying(playing);

// A lane that wraps travels out beyond the mask. Its visual twin enters at
// the opposite edge. Only the four original buttons ever receive input.
function positionDeck(old, next, direction) {
  const animated=ready && !reduceMotion.matches && old!==next;
  $$(".echo",roster).forEach(node=>node.remove());
  lanes.forEach((lane,i)=>{
    const from=modulo(i-old+1);
    const to=modulo(i-next+1);
    const wraps=from-direction!==to;
    const origin=getComputedStyle(lane).transform;
    lane.getAnimations().forEach(a=>a.cancel());
    if (animated && wraps) {
      const echo=lane.cloneNode(true);
      echo.classList.add("echo");
      echo.setAttribute("aria-hidden","true");
      echo.inert=true;
      const copied=$(".card",echo);
      copied.removeAttribute("id");
      copied.classList.remove("tilt");
      copied.tabIndex=-1;
      if(copied.getAttribute("aria-checked")==="true") copied.setAttribute("aria-checked","false");
      roster.append(echo);
      const leaving=echo.animate([
        {transform:origin, opacity:1},
        {transform:at(from-direction), opacity:.1}
      ],curve);
      leaving.onfinish=()=>echo.remove();
    }
    lane.dataset.slot=to;
    lane.style.transform=at(to);
    if(animated) {
      lane.animate([
        {transform:wraps?at(to+direction):origin, opacity:wraps ? .16 : 1},
        {transform:at(to), opacity:1}
      ],curve);
    }
    cards[i].setAttribute("aria-checked", String(i===next));
    cards[i].tabIndex = i===next ? 0 : -1;
    markers[i].setAttribute("aria-current",String(i===next));
  });
}

function choose(index,auto=false) {
  if(confirmed || dialog) return;
  if(ready && !auto) setPlaying(false);
  const old=current;
  current=modulo(index);
  if(ready && old===current) return;
  const diff=modulo(current-old);
  const direction=diff===3?-1:diff===2 && index<old?-2:diff;
  positionDeck(old,current,direction);
  showPortrait(current);
  if(roster.contains(document.activeElement)) cards[current].focus({preventScroll:true});
  if (!auto) notice.textContent = "当前选中"+characters[current].name;
  if(ready && !reduceMotion.matches) {
    $(".shine",cards[current]).animate([
      {opacity:0,transform:"translateX(-100%)"},
      {opacity:.8,offset:.47},
      {opacity:0,transform:"translateX(100%)"}
    ],{duration:820,easing:"ease-out"});
  }
}

try {
  const saved=localStorage.getItem("astral-select.choice");
  const index=characters.findIndex(c=>c.id===saved);
  if(index>=0) current=index;
} catch {}
choose(current,true);
ready=true;

function setConfirmed(value) {
  if (value===confirmed) return;
  confirmed=value;
  setPlaying(false);
  const choice=characters[current];
  if(value) {
    cards.forEach(straighten);
    $$(".echo",roster).forEach(node=>node.remove());
    lanes.forEach(lane=>lane.getAnimations().forEach(a=>a.cancel()));
    try { localStorage.setItem("astral-select.choice",choice.id); } catch {}
    window.dispatchEvent(new CustomEvent("character-confirmed",{
      detail:{id:choice.id,name:choice.name,image:choice.src}
    }));
  }
  stage.classList.toggle("confirmed",value);
  $("#heading").textContent=value?"选取完成":"角色选取";
  $(".title p").textContent=value?"Character Selected":"Character Select";
  $("span",confirmButton).textContent=value?"重新选择":"确认选择";
  roster.inert=value;
  (value?confirmButton:cards[current]).focus({preventScroll:true});
  notice.textContent=(value?"已选定":"当前选中")+choice.name;
}

function openDialog(){
  if(dialog || confirmed) return;
  lastFocus=document.activeElement;
  dialog=guide;
  main.inert=true;
  guide.hidden=false;
  $(".close",guide).focus({preventScroll:true});
}
function closeDialog(){
  if(!dialog) return;
  guide.hidden=true;
  dialog=null;
  main.inert=false;
  if(!lastFocus || lastFocus===document.body || roster.contains(lastFocus)) lastFocus=cards[current];
  lastFocus.focus({preventScroll:true});
}

cycle.addEventListener("click",()=>setPlaying(!playing));
$(".help").addEventListener("click",openDialog);
$(".previous").addEventListener("click",()=>choose(current-1));
$(".next").addEventListener("click",()=>choose(current+1));
$(".close").addEventListener("click",closeDialog);
guide.addEventListener("click",e=>{if(e.target===guide)closeDialog()});
confirmButton.addEventListener("pointerenter",()=>{holding=true});
confirmButton.addEventListener("pointerleave",()=>{holding=false});
confirmButton.addEventListener("click",()=>setConfirmed(!confirmed));
reduceMotion.addEventListener("change",()=>{if(reduceMotion.matches)setPlaying(false);});

fullscreen.hidden = !document.fullscreenEnabled;
fullscreen.addEventListener("click", async () => {
  try {
    if (document.fullscreenElement) await document.exitFullscreen();
    else await document.documentElement.requestFullscreen();
  } catch { notice.textContent = "当前浏览器无法进入全屏"; }
});
document.addEventListener("fullscreenchange", () => {
  const full = !!document.fullscreenElement;
  $("use",fullscreen).setAttribute("href", full ? "#shrink" : "#expand");
  fullscreen.title = full ? "退出全屏" : "全屏";
  fullscreen.setAttribute("aria-label",fullscreen.title);
});

document.addEventListener("keydown", e => {
  if (e.altKey || e.ctrlKey || e.metaKey || e.isComposing) return;
  const key = e.key.toLowerCase();
  if (key === "tab") { tabNavigation=true; if(!dialog) setPlaying(false); }
  if (e.repeat && (key === " " || key === "enter")) { e.preventDefault(); return; }
  if (key === "tab" && dialog) {
    const list = $$("button",dialog);
    let index = list.indexOf(document.activeElement) + (e.shiftKey ? -1 : 1);
    list[(index+list.length)%list.length].focus();
    e.preventDefault();
    return;
  }
  if (key === "escape") {
    if (dialog) closeDialog();
    else if (confirmed) setConfirmed(false);
    return;
  }
  if (dialog === guide || confirmed) return;
  if (tabNavigation && (key === " " || key === "enter") && e.target.closest("button:not(.card)")) return;
  if (["arrowleft","arrowup","a"].includes(key)) choose(current-1);
  else if (["arrowright","arrowdown","d"].includes(key)) choose(current+1);
  else if (/^[1-4]$/.test(key)) choose(+key-1);
  else if (e.repeat) return;
  else if (key===" ") setPlaying(!playing);
  else if (key==="?") openDialog();
  else if (key==="enter") setConfirmed(true);
  else return;
  tabNavigation = false;
  e.preventDefault();
});

let start = null;
let swiped = false;
stage.addEventListener("pointerdown", e => {
  swiped = false;
  tabNavigation = false;
  if (confirmed || dialog) return;
  if (e.target.closest(".rail, .confirm")) setPlaying(false);
  if (e.pointerType === "mouse" && !e.target.closest(".rail")) return;
  start = {x:e.clientX,y:e.clientY, id:e.pointerId};
});
stage.addEventListener("pointercancel", () => { start = null; });
stage.addEventListener("pointerup", e => {
  if (!start || e.pointerId !== start.id) return;
  const dx = e.clientX - start.x, dy = e.clientY - start.y;
  start = null;
  if (Math.abs(dx) < 46 || Math.abs(dx) < Math.abs(dy)*1.4) return;

  swiped = true;
  choose(current + (dx > 0 ? -1 : 1));
});
stage.addEventListener("click", e => {
  if (swiped && e.detail) {
    e.stopPropagation();
    e.preventDefault();
    swiped = false;
  }
}, true);

// Moving fields share the same clock as the carousel. The image itself is stationary.
const stream=$(".stream");
const sky=stream.getContext("2d",{alpha:true});
const twoPi=Math.PI*2;
const rng=seeded(48291);
const starsInMotion=Array.from({length:198},(_,i)=>({
  x:rng(), y:rng(), r:.55+rng()**3*1.7,
  phase:rng()*twoPi, speed:1+Math.floor(3*rng()), layer:i%3
}));

function fitStream(){
  stream.width=Math.min(1680,Math.round(innerWidth*devicePixelRatio));
  stream.height=Math.min(1540,Math.round(innerHeight*devicePixelRatio));
  sky.setTransform(stream.width/1920,0,0,stream.height/1080,0,0);
}
fitStream();
addEventListener("resize",fitStream);
const sets=[
  {base:725, swing:118, gap:1.7, shade:"#557de5", glint:"#aacbff"},
  {base:706, swing:132, gap:2.86, shade:"#8666db", glint:"#ffdfa6"},
  {base:319, swing:152, gap:-1.3, shade:"#5464db", glint:"#aacaff"}
];
function track(x,time,i) {
  const w=sets[i];
  const a=x*twoPi;
  const p=time*(i===1?-1:1);
  return w.base+w.swing*Math.sin(a*.85+w.gap+p)+
    62*Math.sin(a*1.45-p*2+w.gap)+34*Math.sin(a*2.4+p*3.0+w.gap*3);
}
function flowingSky(ms) {
  const t=ms/24800*twoPi;
  sky.clearRect(0,0,1920,1080);
  sky.globalCompositeOperation="lighter";
  // Each band widens, twists and narrows according to the same current.
  sets.forEach((r,i)=>{
    const count=112;
    const nodes=[];
    for(let n=0;n<=count;n++){
      const x=n/count;
      const a=x*twoPi;
      nodes.push([1920*x,track(x,t,i),
        (46+20*Math.cos(t*2+a*1.3))*Math.sin(a*1.2+t*2+r.gap),
        10*Math.sin(a*1.73-r.gap+t)]);
    }
    for (let j=0;j<32;j++) {
      const u=(j/31-.5)*2;
      const line=j===4 || j===25 || j===11;
      sky.beginPath();
      nodes.forEach(([x,y,amp,s],idx)=>{
        const offset = u*amp + s*u*u + (line ? 16*u : 0);
        if(idx===0) sky.moveTo(x,y+offset);
        else sky.lineTo(x,y+offset);
      });
      sky.strokeStyle=line?r.glint:r.shade;
      sky.lineWidth=line ? (j===11?1.25:.7) : 5.1+5*Math.abs(u);
      sky.globalAlpha=(i===2 ? .48 : 1)*(line ? .25 : .041*(1-u*u));
      sky.stroke();
    }
  });
  const ratio=(innerWidth/innerHeight)/(1920/1080);
  for(const s of starsInMotion) {
    const x=(s.x+ms/24800*s.speed*.12)%1;
    const y=s.y<.45 ? track(x,t,s.layer)+Math.sin(s.phase+t*3)*46 : s.y*1770-781+17*Math.cos(t*s.speed+s.phase);
    const pulse=.52+.45*Math.sin(t*(s.speed+3)+s.phase);
    sky.fillStyle=s.layer===1?"#ffd372":"#cedfff";
    sky.globalAlpha=pulse*Math.min(1,x*24,(1-x)*24)*(y<157 && x<.44 ? .28 : 1);
    sky.beginPath();
    sky.ellipse(1920*x,y,s.r,s.r*ratio,0,0,twoPi);
    sky.fill();
    if(s.r>1.5) {
      sky.globalAlpha*=.14;
      sky.beginPath();
      sky.ellipse(1920*x,y,s.r*3.5,s.r*ratio*3.5,0,0,twoPi);
      sky.fill();
    }
  }
  sky.globalAlpha=1;
  sky.globalCompositeOperation="source-over";
}
let prior=0;
let skyTime=0;
let painted=-1;
function tick(now) {
  const dt=prior ? Math.min(now-prior,160) : 0;
  prior=now;
  if(!document.hidden) {
    if(!reduceMotion.matches) skyTime+=dt;
    if(painted<0 || skyTime-painted>=1000/32) {
      flowingSky(skyTime);
      painted=skyTime;
    }
    if(playing && !holding && !confirmed && !dialog) {
      elapsed+=dt;
      if(elapsed>=interval) {
        elapsed%=interval;
        choose(current+1,true);
      }
      timer.style.strokeDashoffset=String(1-elapsed/interval);
    }
  }
  requestAnimationFrame(tick);
}
document.addEventListener("visibilitychange",()=>{prior=0});
addEventListener("resize",()=>{painted=-1});
reduceMotion.addEventListener("change",()=>{painted=-1});
requestAnimationFrame(tick);
