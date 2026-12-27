// Editable drawings for the grimoire and battle HUD. One unit = one pixel at 1080p.
// The exporter packs the drawings with transparent gutters. All labels are live game text.
const defs=`
<defs>
 <linearGradient id="foil" x2=".24" y2="1">
  <stop stop-color="#fff5c7"/><stop offset=".23" stop-color="#e4b771"/><stop offset=".45" stop-color="#ad6b2c"/>
  <stop offset=".53" stop-color="#ffe8a3"/><stop offset=".74" stop-color="#f4c67e"/><stop offset="1" stop-color="#976035"/>
 </linearGradient>
 <linearGradient id="edge"><stop stop-color="#bc7535"/><stop offset=".24" stop-color="#ffe3a3"/>
  <stop offset=".48" stop-color="#fffae1"/><stop offset=".73" stop-color="#dda156"/><stop offset="1" stop-color="#ffdc94"/>
 </linearGradient>
 <linearGradient id="velvet" x2=".12" y2="1">
  <stop stop-color="#454771"/><stop offset=".38" stop-color="#262b54"/><stop offset="1" stop-color="#10132d"/>
 </linearGradient>
 <linearGradient id="silk" x2=".08" y2="1">
  <stop stop-color="#323e74"/><stop offset=".43" stop-color="#182452"/><stop offset="1" stop-color="#0d112c"/>
 </linearGradient>
 <linearGradient id="parchment" x2=".14" y2="1">
  <stop stop-color="#fffbdb"/><stop offset=".4" stop-color="#ffeab4"/><stop offset="1" stop-color="#d99647"/>
 </linearGradient>
 <linearGradient id="bone" x2="0" y2="1">
  <stop stop-color="#fff9de"/><stop offset="1" stop-color="#f9dfa6"/>
 </linearGradient>
 <linearGradient id="mist"><stop stop-color="white" stop-opacity="0"/><stop offset=".49" stop-color="white"/>
  <stop offset="1" stop-color="white" stop-opacity="0"/>
 </linearGradient>
 <linearGradient id="dusk"><stop stop-color="#111027" stop-opacity=".25"/><stop offset=".14" stop-color="#121531" stop-opacity=".95"/>
  <stop offset=".76" stop-color="#131732" stop-opacity=".93"/><stop offset="1" stop-color="#101024" stop-opacity=".35"/>
 </linearGradient>
 <radialGradient id="glow"><stop stop-color="white"/><stop offset=".35" stop-color="white" stop-opacity=".55"/>
  <stop offset="1" stop-color="white" stop-opacity="0"/>
 </radialGradient>

 <pattern id="woven" width="5" height="5" patternUnits="userSpaceOnUse">
  <path stroke="#ffefff" stroke-opacity=".053" stroke-width=".8" d="M-1 1L1 -1M0 5L5 0M4 6L6 4"/>
 </pattern>
 <path id="gleam" d="M0 -12Q.9 -1.1 10 0Q1 1.2 0 12Q-1 1.1 -10 0Q-.9 -1.1 0 -12"/>
 <path id="kite" d="M0 -6L4 0L0 6L-4 0Z"/>
 <filter id="shadow" x="-35%" y="-35%" width="170%" height="180%">
  <feDropShadow dx="0" dy="2" stdDeviation="2.2" flood-color="#361524" flood-opacity=".39"/>
 </filter>
 <filter id="light" x="-100%" y="-100%" width="300%" height="300%">
  <feDropShadow dx="0" dy="0" stdDeviation="2" flood-color="#ffc257" flood-opacity=".82"/>
 </filter>
</defs>`;
const spark=(x,y,k=1,ink="#ffeeac")=>`<use href="#gleam" fill="${ink}" transform="translate(${x} ${y})scale(${k})"/>`;
const sides=(w,body)=>body+`<g transform="translate(${w} 0)scale(-1 1)">${body}</g>`;
function dust(w,h,n){
 let state=907;
 const rand=()=>((state=Math.imul(state,16807)>>>0)/4294967296);
 return Array.from({length:n},()=>`<circle cx="${(rand()*w).toFixed(1)}" cy="${(rand()*h).toFixed(1)}"
 r="${(rand()*.9+.32).toFixed(2)}" fill="#fff2c9" opacity="${(rand()*.52+.14).toFixed(2)}"/>`).join("");
}
function tab(active){
 const gold=active?"#965925":"#f9d692";
 const d="M6 80L11 27Q22 25 24 14H168Q170 25 181 27L186 80Z";
 return `<path d="${d}" fill="url(#${active?'parchment':'silk'})" filter="url(#shadow)" stroke="url(#foil)" stroke-width="3"/>
 <path d="${d}" fill="url(#woven)"/>
 <path d="M11 79L15 30Q23 28 27 18H165Q169 28 177 30L181 79" fill="none" stroke="${gold}" opacity=".7"/>
 <path d="M9 78H183" stroke="${active?'#ffdc95':'#7777a0'}" stroke-width="2"/>
 <g transform="translate(20 23)" opacity=".54">${dust(151,48,32)}</g>
 ${sides(192,`<g fill="none" stroke="${gold}">
  <path d="M18 75L21 47Q21 29 42 24H56M16 66Q24 66 24 57Q24 48 19 48Q17 48 17 51" opacity=".46"/>
  <path fill="${gold}" d="M14 26Q20 24 24 15L18 20Z"/>
  </g>${spark(20,38,.51,gold)}`)}
 ${active?`<g filter="url(#light)">${spark(96,14,1,"#fffcdb")}<path stroke="#fff6be" d="M59 14H133"/></g>
 <path d="M80 78L96 91L112 78" fill="url(#foil)" stroke="#a56528"/>
 <path d="M89 78L96 72L103 78L96 85Z" fill="#964224" stroke="#fff2be"/>${spark(96,78,.42) }`:''}`;
}
function plate(kind){
 const navy=kind==="silk",ink=navy?"#ffdb94":kind==="rose"?"#9b4932":"#9f6b2a";
 const d="M5 44Q28 32 33 12H343Q348 32 371 44Q348 56 343 76H33Q28 56 5 44Z";
 return `<path d="${d}" fill="url(#${navy?'silk':kind==='rose'?'bone':'parchment'})" stroke="${navy?'url(#foil)':ink}" stroke-width="${navy?3:1.7}" filter="url(#shadow)"/>
 <path d="${d}" fill="url(#woven)"/>
 <path d="M16 44Q30 35 36 17H340Q346 35 360 44Q346 53 340 71H36Q30 53 16 44Z" fill="none" stroke="${ink}" opacity=".81"/>
 ${sides(376,`<path d="M34 17Q43 18 56 24Q41 23 30 32M34 71Q43 70 56 64Q41 65 30 56" fill="${ink}" opacity=".65"/>
 <path d="M25 44H61" stroke="${ink}"/>${spark(39,44,.9,ink)}${spark(66,44,.35,ink)}`)}
 ${navy?`<g transform="translate(42 22)">${dust(290,44,52)}</g>`:""}`;
}
function tablet(selected){
 const ink=selected?"#865024":"#b18453";
 const d="M5 19Q16 17 18 7H238Q240 17 251 19V99Q240 101 238 111H18Q16 101 5 99Z";
 return `<path d="${d}" fill="url(#${selected?'parchment':'bone'})" fill-opacity="${selected?1:.54}" stroke="${ink}" stroke-width="${selected?2.3:1.3}"/>
 <path d="M9 22Q18 20 21 11H235Q238 20 247 22V96Q238 98 235 107H21Q18 98 9 96Z" fill="none" stroke="${ink}" opacity=".6"/>
 ${selected?`<g filter="url(#light)">${spark(172,8,.8)}</g>`:""}
 ${sides(256,`<path d="M8 25L25 10M8 93L25 108" stroke="${ink}" stroke-width="1.7"/>`)}`;
}

function cast(){
 const base="M21 18L33 7H237L257 26V88L237 107H33L21 96Z";
 return `<path d="${base}" fill="url(#velvet)" stroke="url(#foil)" stroke-width="2.6" filter="url(#shadow)"/>
 <path d="${base}" fill="url(#woven)"/>
 <path d="M105 19Q150 56 255 24V89L236 106H92Z" fill="#070c23" opacity=".45"/>
 <path d="M73 12H234L251 28V86L234 102H73" fill="none" stroke="url(#foil)" stroke-width="1.15"/>
 <path d="M203 10Q244 16 254 46M204 104Q245 98 254 68" fill="none" stroke="#ffd890" stroke-width="1.35"/>
 <g transform="translate(88 14)">${dust(153,85,58)}</g>${spark(241,23,.65)}${spark(241,91,.5)}
 <path d="M51 54L57 49L65 54L57 60M249 46L254 57L249 68L245 57" fill="url(#foil)"/>`;
}
function frame(){
 const rays=Array.from({length:36},(_,i)=>`<path d="M0 -49V-${i%3===0?44:46}" stroke="#ffde93" stroke-width="1.2" transform="rotate(${i*10})"/>`).join("");
 return `<g transform="translate(60 60)">
 <circle r="53" fill="none" stroke="#251a35" stroke-width="8"/>
 <circle r="53" fill="none" stroke="url(#foil)" stroke-width="3"/>
 <circle r="47" fill="none" stroke="#1a0e26" stroke-width="8"/>
 ${rays}<circle r="44" fill="none" stroke="url(#edge)" stroke-width="1.75"/>
 <path d="M-52 0A52 52 0 0 1 0 -52M52 0A52 52 0 0 1 0 52" stroke="#fff2c5" stroke-width="1.6" fill="none"/>
 ${[0,90,180,270].map(a=>`<g transform="rotate(${a})">
 <path d="M-11 -51L0 -59L11 -51L0 -45Z" fill="url(#foil)" stroke="#5c3527"/>
 <path d="M-4 -52L0 -56L4 -52L0 -48Z" fill="#34162f" stroke="#fff4ce"/>${spark(0,-52,.25)}</g>`).join("")}
 ${spark(-36,-36,1,"#fff8df")}${spark(39,34,.6)}
 </g>`;
}
const squad=`<path d="M3 38L27 5H229L257 38L229 71H27Z" fill="url(#dusk)"/>
 <g opacity=".66" fill="none" stroke="url(#foil)">
 <path d="M4 38L28 5H233L249 27M4 38L27 71H226L246 55"/>
 <path d="M15 38L36 11H69M15 38L36 65H69" opacity=".57"/>
 </g><path fill="#fbdbaa" d="M229 5L235 2L240 5L235 8Z"/>`;
const queue=`<path d="M27 6H154Q157 22 170 35Q157 48 154 64H27Z" fill="url(#velvet)" stroke="url(#foil)" stroke-width="1.8"/>
 <path d="M33 11H151L165 35L151 59H33" stroke="#fcdb89" stroke-opacity=".49" fill="none"/>
 <g transform="translate(57 13)" opacity=".78">${dust(94,44,30)}</g>${spark(155,35,.55)}`;
const echo=`<path d="M5 24L21 4H149L165 24L149 44H21Z" fill="url(#silk)" stroke="#0e0e26" stroke-width="2"/>
 <path d="M6 24L21 5H149L164 24L149 43H21Z" fill="#050d23" fill-opacity=".68" stroke="currentColor" stroke-width="1.4"/>
 ${sides(170,`<path d="M47 9H24L12 24L24 39H47" fill="none" stroke="currentColor" opacity=".56"/>${spark(10,24,.49,"white")}`)}`;
const gem=`<path d="M24 2L43 24L24 46L5 24Z" stroke="#94653c" stroke-width="2" fill="url(#foil)"/>
 <path d="M24 6L39 24L24 42L9 24Z" fill="#1b1832" stroke="#fff2b8" stroke-width="1.4"/>
 <path d="M24 8L10 24H24L38 24L24 40Z" fill="#545070"/>`;
const key=`<circle cx="24" cy="24" r="20" fill="#111024" stroke="url(#foil)" stroke-width="2.4"/>
 <circle cx="24" cy="24" r="17" fill="url(#velvet)" stroke="#e9b76a" stroke-width="1"/>
 ${spark(24,5,.4)}`;
const heading=`${sides(480,`<path d="M2 22H206M57 25H164" stroke="url(#foil)" stroke-width="1.4"/>
 <path d="M206 22Q172 22 163 12T146 14Q142 23 156 18Q161 15 156 13M207 22Q169 22 163 35Q160 38 156 35" stroke="#ac732d" fill="none" stroke-width="1.5"/>
 <path d="M132 22Q110 21 89 8Q108 14 132 22" fill="#c88a38"/>${spark(196,22,.6,"#a4632e")}`)}
 <path d="M240 7L253 22L240 37L227 22Z" stroke="#b67b32" stroke-width="1.5" fill="none"/>${spark(240,22,1.02,"#94491c")}`;
// Buttons in the three-slot picker and the HUD use their own short edges, never squeezed filigree.
function compact(bg,ink){
 const d="M6 19Q17 17 20 7H184Q187 17 198 19V57Q187 59 184 69H20Q17 59 6 57Z";
 return `<path d="${d}" stroke="${ink}" stroke-width="2" fill="url(#${bg})" filter="url(#shadow)"/>
 <path d="M11 22Q20 20 23 12H181Q184 20 193 22V54Q184 56 181 64H23Q20 56 11 54Z" stroke="${ink}" fill="none" stroke-width="1.35" opacity=".68"/>
 ${sides(204,spark(22,38,.67,ink))}`;
}
const icons={
 Hourglass:`<path d="M-14 -17H14M-14 17H14M-11 17Q-11 5 0 0Q11 5 11 17M-11 -17Q-11 -5 0 0Q11 -5 11 -17"/><path d="M-6 13L0 8L6 13Z" fill="white"/>`,
 Journey:`<circle r="16"/><path d="M0 -21V-14M0 21V14M-21 0H-14M21 0H14"/><path d="M11 -11L4 4L-11 11L-4 -4Z"/><path d="M11 -11L4 4L-4 -4Z" fill="white"/>`,
 Spells:`<circle r="15"/><path d="M0 -21L5 -5L20 0L5 5L0 21L-5 5L-20 0L-5 -5Z"/>${spark(0,0,.7,"white")}<path d="M-15 -15L-10 -10M10 10L15 15M15 -15L10 -10M-10 10L-15 15"/>`,
 Pages:`<path d="M0 -10Q-8 -15 -18 -14V11Q-10 10 0 16Q10 10 18 11V-14Q10 -15 0 -10V16M-13 -6L-6 -4M-13 1L-6 3M6 3L13 1M6 -4L13 -6"/>${spark(0,-16,.48,"white")}`,
 Party:`<circle cy="-7" r="7"/><path d="M-11 14Q-10 1 0 1Q10 1 11 14Z M11 -12C18 -14 21 -3 13 -1M12 3Q20 3 20 12H16M-11 -12C-18 -14 -21 -3 -13 -1M-12 3Q-20 3 -20 12H-16"/>`,
 Bag:`<path d="M-7 -10Q-7 -20 0 -20Q7 -20 7 -10 M-15 -10H15L18 15Q1 19 -18 15Z M-15 -6Q-1 9 15 -6M-4 1L0 6L4 1L0 -4Z"/>`,
 Return:`<path d="M-18 -6H4Q18 -6 18 4Q18 14 6 14H-6M-8 -16L-19 -6L-8 4"/>`,
 Invite:`<path d="M-18 -11H16V13H-18Z M-18 -10L-1 3L16 -10 M-17 12L-7 0M15 12L5 0"/>${spark(14,-12,.78,"white")}`,
 Leave:`<path d="M4 -9V-16H-15V16H4V10M-3 0H19M12 -7L19 0L12 7M-15 -16L-8 -12V12L-15 16"/>`,
 Retreat:`<path d="M8 -14L-6 0L8 14M-6 -14L-20 0L-6 14M18 -16V16"/>`,
 Echo:`<path d="M-12 -13Q-24 0 -12 13M12 -13Q24 0 12 13M-7 -7Q-13 0 -7 7M7 -7Q13 0 7 7"/>${spark(0,0,.68,"white")}`,
 Taken:`<path d="M-12 -4H12V15H-12Z M-8 -4V-9A8 8 0 0 1 8 -9V-4 M0 3V8"/>`,
 Mine:`<path d="M-15 0L-5 10L16 -12" stroke-width="5"/>`,
};
const parts=[
 ["Cast",264,116,cast()],["Socket",120,120,frame()],["BookCard",256,118,tablet(false)],["ChosenCard",256,118,tablet(true)],
 ["Tab",192,96,tab(false)],["ChosenTab",192,96,tab(true)],["Indigo",376,88,plate("silk")],["Sequence",176,70,queue],
 ["Paper",376,88,plate("paper")],["Rose",376,88,plate("rose")],["Member",260,76,squad],
 ["Small",204,76,compact("bone","#ad7635")],["Short",204,76,compact("velvet","#f0c987")],
 ["Folio",480,44,heading],["Resonance",170,48,echo],["Jewel",48,48,gem],["Number",48,48,key],
 ["Gleam",48,48,`<circle cx="24" cy="24" r="24" fill="url(#glow)"/>${spark(24,24,1.6,"white")}`],
 ["Aura",120,120,`<circle cx="60" cy="60" r="59" fill="url(#glow)"/>`],
 ["Stroke",256,6,`<path d="M0 3L128 1.8L256 3L128 4.2Z" fill="url(#mist)"/>`],
 ...Object.entries(icons).map(([name,body])=>[name,48,48,`<g transform="translate(24 24)" fill="none" stroke="white" stroke-linejoin="round" stroke-linecap="round" stroke-width="2.65">${body}</g>`])
];
module.exports={defs,parts};
