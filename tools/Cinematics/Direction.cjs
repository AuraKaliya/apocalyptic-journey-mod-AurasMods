// Render proof sheets from key art. The spell uses the same decorative backs for everyone.
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const {root,output,reports,fileHash,hash}=require('./Plan.cjs')
const folder=path.join(output,'Direction')
const proof=path.join(reports,'Direction')
const read=file=>JSON.parse(fs.readFileSync(file,'utf8'))
const png=(file,c)=>fs.writeFileSync(path.join(folder,file),c.toBuffer('image/png'))
const seconds=ms=>(ms/1000).toFixed(2)
const number=n=>String(n).padStart(2,'0')
const font=(ctx,size,weight=400)=>{ctx.font=weight+' '+size+'px "Microsoft YaHei"'}
function write(ctx,caption,x,y,size,ink,weight=400,limit=Infinity){
  font(ctx,size,weight)
  ctx.fillStyle=ink
  assert(ctx.measureText(caption).width<=limit,'Caption too wide '+caption)
  ctx.fillText(caption,x,y)
}
function diamond(ctx,x,y,r,color){
  ctx.save()
  ctx.translate(x,y)
  ctx.rotate(Math.PI/4)
  ctx.fillStyle=color
  ctx.fillRect(-r,-r,r*2,r*2)
  ctx.restore()
}

function compose(plate,pose,back){
  const mode=pose.overlay, [x0,y0]=[pose.focus[0]*1672,pose.focus[1]*941]
  const c=createCanvas(plate.width,plate.height),g=c.getContext('2d')
  g.drawImage(plate,0,0)
  g.scale(plate.width/1672,plate.height/941)
  if(mode==='return'){
    g.save()
    g.translate(x0-450,y0-552)
    g.globalCompositeOperation='lighter'
    for(let i=0;i<3;i++){
      const tint=g.createLinearGradient(440,566,798,937)
      tint.addColorStop(0,'#eda4ff00');tint.addColorStop(.6,'#ffa7db99');tint.addColorStop(1,'#fff8b0')
      g.strokeStyle=tint
      g.lineWidth=i===0?4:1.6
      g.beginPath();g.moveTo(450,552)
      g.bezierCurveTo(546+i*20,550,486,880-i*40,791+15*i,940);g.stroke()
    }
    for(let i=0;i<24;i++)diamond(g,570+i*9+Math.sin(i*2)*16,810+i*5,1+i%4,'#ffd887')
    g.restore()
    return c
  }
  const spread=[[143,294,-.54,104],[278,199,-.28,118],[432,170,-.035,126],[589,208,.22,118],[724,295,.48,105]]
  function place(image,x,y,angle,width,fade,chosen){
    g.save()
    g.translate(x,y);g.rotate(angle)
    const h=width*image.height/image.width
    g.globalAlpha=fade
    g.shadowColor=chosen?'#ffb144ee':'#da7cff'
    g.shadowBlur=chosen?42:fade<1?0:14
    g.drawImage(image,-width/2,-h/2,width,h)
    g.shadowBlur=0
    g.lineWidth=chosen?5:2
    g.strokeStyle=chosen?'#ffe697':'#edd0ff'
    g.strokeRect(-width/2,-h/2,width,h)
    g.restore()
  }
  assert(mode==='fan'||mode==='reveal')
  const opening=mode==='fan'
  const resting=[[132,342,-.43,102],[211,214,-.24,112],[608,218,.20,110],[734,327,.4,105]]
  for(const [x,y,angle,w] of opening?spread:resting){
    if(opening){
      const tint=g.createLinearGradient(x0,y0,x,y)
      tint.addColorStop(0,'#ffebaccc');tint.addColorStop(.45,'#e4aaff88');tint.addColorStop(1,'#d990ff11')
      g.beginPath();g.moveTo(x0,y0);g.quadraticCurveTo((x+x0)/2,y0-94,x,y)
      g.strokeStyle=tint;g.lineWidth=2.8;g.stroke()
    }
    place(back,x,y,angle,w,opening?1:.68,false)
  }
  if(!opening)place(back,x0,y0,-.052,224,1,true)
  return c
}

// Keep a common crop across the take. Switching the crop per pose hides shoulder jumps.
async function armSheet(s){
  const [x,y,w,h]=s.armCrop
  assert([x,y,w,h].every(Number.isFinite) && x>=0 && y>=0 && w>0 && h>0 && x+w<=1 && y+h<=1)
  const width=842,height=Math.round(width*(h/w)*9/16)
  const c=createCanvas(width*2+78,100+Math.ceil(s.poses.length/2)*(height+65))
  const g=c.getContext('2d')
  g.fillStyle='#10101c';g.fillRect(0,0,c.width,c.height)
  write(g,s.name+'　/　手臂动作对照',28,49,32,'#fff3de',700)
  write(g,'按原画相同比例并排查看，沿上臂、袖口、手腕和拇指核对每次握持与放松。',28,85,21,'#c8c5dc')
  for(const [i,p] of s.poses.entries()){
    const raw=await loadImage(path.join(folder,p.raw))
    const left=28+(i%2)*(width+22),top=106+Math.floor(i/2)*(height+65)
    g.drawImage(raw,x*raw.width,y*raw.height,w*raw.width,h*raw.height,left,top,width,height)
    const reused=i>0 && p.raw===s.poses[i-1].raw
    write(g,number(i+1)+'　'+p.beat+(reused?'　·　保持上一格姿势':''),left,top+height+36,24,s.accent,700)
  }
  s.armSheet=s.id+'-Continuity.png'
  png(s.armSheet,c)
}

async function sheet(s){
  const frames=s.poses
  const rows=Math.ceil(frames.length/2)
  const c=createCanvas(1664,154+rows*534+72),g=c.getContext('2d')
  const bg=g.createLinearGradient(0,0,0,c.height)
  bg.addColorStop(0,'#191728'); bg.addColorStop(.47,'#0e101e');bg.addColorStop(1,'#131422')
  g.fillStyle=bg;g.fillRect(0,0,c.width,c.height)
  diamond(g,53,65,8,s.accent)
  write(g,s.name,80,85,55,'#fff3de',700)
  write(g,s.title,107+g.measureText(s.name).width,81,32,s.accent)
  g.textAlign='right'
  write(g,'动作分镜     /     '+seconds(s.duration)+' 秒',1621,75,28,'#eee1d8')
  g.textAlign='left'
  write(g,s.anchor,42,131,24,'#c8c5dc',400,1564)
  for(const [i,p] of frames.entries()){
    const x=42+(i%2)*800,y=156+Math.floor(i/2)*534
    const art=await loadImage(path.join(folder,p.view))
    g.drawImage(art,x,y,780,439)
    g.fillStyle=s.accent;g.fillRect(x,y+439,79,3)
    write(g,number(i+1),x,y+481,28,s.accent,700)
    write(g,p.beat,x+63,y+481,29,'#fff7ed',700,376)
    g.textAlign='right'
    write(g,seconds(p.start)+' – '+seconds(p.end)+' s',x+778,y+479,25,s.accent)
    g.textAlign='left'
    write(g,p.action,x+63,y+517,24,'#cecbde',400,716)
  }
  if(frames.length%2){
    const x=842,y=156+(rows-1)*534
    g.fillStyle='#191723';g.fillRect(x,y,780,439)
    write(g,'撞击与断裂',x+42,y+64,32,s.accent,700)
    const times=[.3,.61,.915,.95,1.08,1.35,1.75,2]
    const notes=['垂直下坠','停顿','传裂','碎块脱离','余烬']
    const line=[.30,.95,1.08,1.35,1.75,2]
    const loc=t=>x+48+((t-.3)/1.7)*685
    g.strokeStyle='#6b4d47';g.lineWidth=2
    g.beginPath();g.moveTo(loc(.3),y+264);g.lineTo(loc(2),y+264);g.stroke()
    for(const t of times){
      g.fillStyle='#ffc776'
      diamond(g,loc(t),y+264,3,s.accent)
    }
    g.beginPath()
    g.moveTo(loc(.30),y+98);g.quadraticCurveTo(loc(.61),y+98,loc(.95),y+264)
    g.lineTo(loc(1.08),y+264);g.strokeStyle=s.accent;g.lineWidth=4;g.stroke()
    for(const [j,t] of line.entries()){
      g.fillStyle='#ffca84';g.fillRect(loc(t)-1,y+243,2,44)
      write(g,t.toFixed(2),loc(t)-19,y+(j===2?326:308),18,'#eec6ad')
      if(notes[j])write(g,notes[j],loc(t)-10,y+(j===2?394:360),22,'#f9eee5')
    }
    write(g,'最低点接触后保持约 3 帧',x+398,y+166,25,'#fff4dc',700)
    write(g,'按每秒 24 帧标定，完整冠体不旋转',x+398,y+206,20,'#c8c5dc')
    write(g,'主体负片只用于起裂段，减弱动效关闭反相。',x+20,y+488,24,'#cecbde')
  }
  g.fillStyle='#454056';g.fillRect(42,c.height-59,1580,1)
  write(g,s.id==='Amilia'?s.notes:s.branch,42,c.height-20,23,'#e7dbcb',400,1580)
  png(s.id+'.png',c)
}

async function board(dir){
  const source=read(path.join(dir,'..','Shot.json')), s=read(path.join(dir,'Board.json'))
  Object.assign(s,{name:source.name,id:source.id})
  assert.equal(s.status,'storyboard')
  assert.equal(s.identity,source.subject)
  assert.equal(s.receipt,source.input.receipt)
  const history=read(path.join(dir,'Origins.json')).images
  const files={}
  function resolve(file){
    const full=fs.realpathSync(path.resolve(dir,file))
    assert(full.startsWith(path.join(root,'src/resource')+path.sep))
    files[file]=fileHash(full)
    return full
  }
  function copy(file){
    const href=s.id+'-'+path.basename(file)
    const source=resolve(file)
    assert(!source.startsWith(path.join(dir,'Studies')+path.sep),'Study in gallery: '+file)
    fs.copyFileSync(source,path.join(folder,href))
    return href
  }
  for(const [k,entry] of Object.entries(history)){
    assert(entry.prompt && entry.refs.length)
    resolve(k+'.png')
    assert.equal(files[k+'.png'],entry.sha256,'Recheck artwork '+k)
    for(const ref of entry.refs)resolve(path.join(root,ref))
  }
  s.library=s.library.map(([file,label])=>[copy(file),label])
  const back=s.cardBack?await loadImage(resolve(s.cardBack)):null
  assert.equal(s.poses[0].start,0)
  for(const [i,p] of s.poses.entries()){
    p.end=s.poses[i+1]?.start??s.duration
    assert(p.guide>=p.start && p.guide<p.end)
    assert.equal(p.focus.length,2)
    assert(p.focus.every(x=>x>=0 && x<=1))
    p.raw=copy(p.image)
    const art=await loadImage(resolve(p.image))
    assert(Math.abs(art.width/art.height-16/9)<.01 && art.width>=1500)
    p.view=p.raw
    if(p.overlay){
      p.view=s.id+'-'+p.overlay+'.png'
      assert(back,'Missing decorative card back')
      png(p.view,compose(art,p,back))
    }
  }
  if(s.continuousHand!==undefined){
    assert(['left','right'].includes(s.continuousHand))
    if(s.armCrop)await armSheet(s)
  }
  s.revisionKey=hash([source.subject,files,s,fileHash(__filename)])
  await sheet(s)
  return s
}

async function render(){
  fs.mkdirSync(folder,{recursive:true});fs.mkdirSync(proof,{recursive:true})
  const boards=[]
  for(const provider of ['AuraTools','Terrias']){
    const base=path.join(root,'src/resource',provider,'GUI/Masters/SkillCinematics')
    if(!fs.existsSync(base))continue
    for(const entry of fs.readdirSync(base)){
      const dir=path.join(base,entry,'Direction')
      if(fs.existsSync(path.join(dir,'Board.json')))boards.push(await board(dir))
    }
  }
  const tpl=fs.readFileSync(path.join(__dirname,'Direction.html'),'utf8')
  fs.writeFileSync(path.join(folder,'index.html'),tpl.replace('/*BOARDS*/',()=>JSON.stringify(boards).replaceAll('<','\\u003c')))
  fs.writeFileSync(path.join(proof,'Boards.json'),JSON.stringify(boards,null,2))
  for(const s of boards)console.log(s.name,s.poses.length,s.revisionKey.slice(0,12))
}
if(require.main===module)render().catch(e=>{console.error(e);process.exitCode=1})
