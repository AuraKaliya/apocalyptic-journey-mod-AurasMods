// Offline shot declarations. All paths are relative to the repository or their own master.
const fs = require('node:fs')
const path = require('node:path')
const { createHash } = require('node:crypto')
const assert = require('node:assert/strict')
const root = path.resolve(__dirname,'../..')
const output = path.join(root,'build/gui/SkillCinematics')
const reports = path.join(root,'build/reports/SkillCinematics')
const work = path.join(root,'build/Cinematics')
const targets = {standard:[1280,720], classic:[960,720], laptop:[1152,720], wide:[1680,720]}
const hash = data => createHash('sha256').update(Buffer.isBuffer(data) ? data : JSON.stringify(data)).digest('hex')
function fileHash(name) {
  const fd=fs.openSync(name,'r'), buf=Buffer.allocUnsafe(1024*1024), h=createHash('sha256')
  try {
    for(let n; (n=fs.readSync(fd,buf))>0;) h.update(buf.subarray(0,n))
    return h.digest('hex')
  } finally { fs.closeSync(fd) }
}
function actionInputs(s) {
  if (s.strategies.action==='fan')return []
  const scripts=s.strategies.action==='shatter'?['Crown.py']:['Prayer.kt','Prayer.ps1','../Build/WunaPortrait/Export.kt']
  return [fileHash(path.join(s.base,s.art.animation)),...scripts.map(f=>fileHash(path.resolve(__dirname,f)))]
}
const profiles = {
  fan:['SkillScene','newPortrait','manual','reservedSpace','painted','prism'],
  shatter:['CardScene','newSetting','manual','separatePasses','eclipse','negative'],
  oneShot:['SkillScene','reuseRig','rig','artMeshes','starLake','ripples']
}
function load() {
  const shots = []
  for (const provider of ['AuraTools','Terrias']) {
    const dir = path.join(root,'src/resource',provider,'GUI/Masters/SkillCinematics')
    for (const leaf of fs.readdirSync(dir,{withFileTypes:true})) {
      const base = path.join(dir,leaf.name)
      if (!leaf.isDirectory() || !fs.existsSync(path.join(base,'Shot.json'))) continue
      const shot = JSON.parse(fs.readFileSync(path.join(base,'Shot.json'),'utf8'))
      assert(shot.id===leaf.name && shot.provider===provider)
      shots.push({...shot,base})
    }
  }
  validate(shots)
  return shots
}
function validate(shots) {
  assert(shots.length)
  const ids = new Set(), bindings = new Set()
  for (const s of shots) {
    const {id,provider,definition,subject,slot,strategies:p,input,art,delivery} = s
    assert(/^[A-Za-z][A-Za-z0-9]+$/.test(id) && !ids.has(id), 'Duplicate or invalid shot')
    ids.add(id)
    const key = [provider,slot,subject].join('/')
    assert(definition && subject && !bindings.has(key),'Duplicate or missing binding')
    bindings.add(key)
    assert(s.status==='review' && Number.isInteger(s.revision) && s.revision>0,'Review-only declaration')
    assert.deepEqual([slot,p.paint,p.focus,p.layers,p.sky,p.vfx],profiles[p.action],'Unsupported strategy combination')
    assert(input.description && input.receipt && input.motifs.length>=2 && s.name)
    if (slot==='SkillScene') assert(input.portrait && input.actor && !s.branch)
    else {
      assert(input.pack && input.card && input.movie && input.actionReference)
      assert.deepEqual(s.branch,{key:'hadCrown',yes:'outward',no:'recoil',missing:'neutral'})
    }
    assert(s.references.length && s.references.every(([url,study])=>/^https:\/\//.test(url) && study))
    assert(s.focus.length>=(p.action==='oneShot'?3:2) && s.focus.every(a=>a.length===2 && a.every(n=>Number.isFinite(n)&&n>0&&n<1)))
    assert(p.action==='oneShot' ? art.motion && art.animation : art.plate && art.prompt)
    if (p.action==='shatter') assert(id==='Crown' && art.animation==='Regalia.blend' && s.duration===2 && s.poster<16)
    if (p.action==='oneShot') assert(id==='Prayer' && art.animation==='Prayer.psd2live' && art.motion==='DawnAnswer' && s.duration===2.5)
    assert(!['CrownQuiet','CrownNeutral','CrownRecoil','Reel','Battle'].includes(id),'Reserved output')
    assert(s.references.every(pair=>pair.length===2))
    assert.deepEqual(delivery,[p.action==='oneShot'?'motion':'layers','film','still','skip'])
    assert(s.duration>0 && Number.isInteger(s.duration*30) && s.poster>=0 && s.poster<s.duration*30 && Number.isInteger(s.poster))
    assert(s.timeline.length===(p.action==='fan'?4:5) && s.timeline[0][0]===0 && s.timeline.every(([t,v],i)=>
      Number.isFinite(t) && t<s.duration && (!i || t>s.timeline[i-1][0]) && v), 'Invalid cue sequence')
  }
}
// A review can simulate public, confirmed facts only. The player never runs this code.
function take(s,receipt,lessMotion=false) {
  if (receipt?.confirmed!==true || receipt.subject!==s.subject || receipt.evidence!==s.input.receipt ||
      !receipt.operation || receipt.operation!==receipt.completedOperation ||
      !receipt.actor || receipt.actor!==receipt.beneficiary || receipt.origin!==s.slot) return null
  const fact = s.branch && receipt[s.branch.key]
  return {shot:s.id, variation:!s.branch?'main':typeof fact!=='boolean'?s.branch.missing:fact?s.branch.yes:s.branch.no,
    lessMotion}
}
function choose(s,eligible,visible=false) {
  return visible?'end':s.delivery.find(item=>item==='skip'||eligible.includes(item))
}
function plan(s) {
  const {id,definition,subject,slot,input,art,strategies:p,base} = s
  const info = {}
  function node(name,strategy,dependencies,payload) {
    const digest = hash([strategy,payload,dependencies.map(d=>info[d].digest)])
    info[name] = {strategy,dependencies,digest}
  }
  const media = key=>art[key] && fileHash(path.join(base,art[key]))
  const source = key=>input[key] && fileHash(path.join(root,input[key]))
  node('input',slot,[],[s.provider,definition,subject,s.name,input.description,input.receipt])
  node('brief',input.actor?'character':'theme',['input'],[input.actor,input.pack,input.motifs])
  node('study','storyboard',['brief'],[s.references,input.actionReference])
  node('art',p.paint,['study'],[source('portrait'),source('card'),p.action==='fan'&&[media('prompt'),media('plate')]])
  node('focus',p.focus,['art'],s.focus)
  node('layers',p.layers,['focus'],source('movie'))
  node('background',p.sky,['focus'],[media('plate'),media('prompt')])
  node('action',p.action,['layers'],[actionInputs(s),art.motion])
  node('effects',p.vfx,['layers'],s.branch)
  node('timeline','oneShot',['effects','action'],[s.duration,s.timeline])
  node('compose','fullWindow',['background','timeline'],[s.delivery,s.poster,fileHash(path.join(__dirname,'Render.cjs')),fileHash(__filename)])
  node('adapt','protectedFocus',['compose'],targets)
  node('review','human',['adapt'],[s.poster,s.revision])
  node('register','blocked',['review'],s.status)
  return {id,definition,subject,slot,revision:s.revision,release:false,nodes:info}
}
if(require.main===module){
  const entries=load().map(plan)
  fs.mkdirSync(reports,{recursive:true})
  fs.writeFileSync(path.join(reports,'Plan.json'), JSON.stringify(entries,null,2))
  for(const s of entries) console.log(s.id,Object.keys(s.nodes).length,s.nodes.register.digest,'review')
}
module.exports={actionInputs,root,work,output,reports,targets,load,validate,plan,take,choose,hash,fileHash}
