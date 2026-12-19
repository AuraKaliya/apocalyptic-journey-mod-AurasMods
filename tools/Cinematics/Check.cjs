// Failure paths, source traceability, isolation and decoded review proof.
const assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path'),{spawnSync}=require('node:child_process')
const {root,reports,output,load,plan,validate,hash,take,choose,fileHash,targets}=require('./Plan.cjs')
const {verifySource}=require('./Render.cjs')
const read=file=>JSON.parse(fs.readFileSync(file,'utf8'))
const shots=load(), recorded=read(path.join(reports,'Plan.json'))
const {Amilia:a,Crown:c,Prayer:p}=Object.fromEntries(shots.map(s=>[s.id,s]))
const bad=[
  [a,a],[a,{...a,id:'AmiliaOther'}],[{...a,status:'released'}],
  [{...c,branch:{}}],[{...c,timeline:c.timeline.slice(0,-1)}],[{...c,poster:17}],
  [{...a,strategies:{...a.strategies,action:'unknown'}}],[{...p,focus:p.focus.slice(0,2)}],
  [{...p,art:{...p.art,motion:'Idle'}}],[{...a,input:{...a.input,portrait:null}}]
]
for(const sample of bad)assert.throws(()=>validate(sample))
for(const s of [c,p])assert.throws(()=>verifySource({...s,art:{...s.art,animation:'Shot.json'}}),/Re-render/)
function diff(s,changes) {
  const old=plan(s).nodes, updated=plan({...s,...changes}).nodes
  return Object.keys(old).filter(k=>old[k].digest!==updated[k].digest)
}
for(const key of ['prompt','plate'])assert.deepEqual(diff(c,{art:{...c.art,[key]:'Shot.json'}}),
  ['background','compose','adapt','review','register'])
assert(diff(a,{art:{...a.art,plate:'Shot.json'}}).includes('focus'))
assert.deepEqual(diff(c,{poster:8}),['compose','adapt','review','register'])
assert.deepEqual(diff(p,{timeline:p.timeline.map(([t,v],i)=>[t+(i===2?.04:0),v])}),
  ['timeline','compose','adapt','review','register'])
const evidence=s=>({confirmed:true,subject:s.subject,evidence:s.input.receipt,origin:s.slot,
  actor:'A',beneficiary:'A',operation:'2',completedOperation:'2'})
for(const s of shots){
  for(const reject of [{confirmed:false},{subject:'other'},{actor:'B'},{origin:'WhiteStone'},
    {completedOperation:'1'},{evidence:'CooldownIncreased'}])assert.equal(take(s,{...evidence(s),...reject}),null)
  assert.equal(choose(s,[]),'skip')
  assert.equal(choose(s,['still','film']),'film')
  assert.equal(choose(s,['film','still'],true),'end')
  assert.equal(choose(s,[s.delivery[0],'film']),s.delivery[0])
}
for(const [value,wanted] of [[true,'outward'],[false,'recoil'],[undefined,'neutral'],['false','neutral'],[null,'neutral']])
  assert.equal(take(c,{...evidence(c),hadCrown:value}).variation,wanted)
const packs={}
for(const product of ['Terrias','AuraTools']){
  const pack=read(path.join(root,'src/Mods',product,'Package/Product.json'))
  assert(!/SkillCinematics|psd2live|\.blend|safetensors|build\/gui/i.test(JSON.stringify(pack.resources)))
  packs[product]={version:pack.productVersion,resources:pack.resources.length}
}
function video(name,total){
  const film=path.join(output,name+'.mp4')
  const probe=spawnSync(process.env.FFPROBE||'ffprobe',['-v','error','-count_frames','-show_streams','-of','json',film],{encoding:'utf8'})
  assert.equal(probe.status,0)
  const {streams}=JSON.parse(probe.stdout)
  assert.equal(streams.length,1)
  const v=streams[0]
  assert.deepEqual([v.codec_name,v.width,v.height,v.pix_fmt,v.avg_frame_rate,Number(v.nb_read_frames)],
    ['h264',1280,720,'yuv420p','30/1',total])
  const frames=spawnSync(process.env.FFMPEG||'ffmpeg',['-v','error','-i',film,'-vf','scale=96:54,format=gray',
    '-f','rawvideo','-'],{maxBuffer:4*1024*1024})
  assert.equal(frames.status,0)
  const per=96*54
  assert.equal(frames.stdout.length,per*total)
  const seen=new Set(), means=[]
  for(let i=0;i<total;i++){
    const frame=frames.stdout.subarray(i*per,(i+1)*per)
    const avg=frame.reduce((a,b)=>a+b,0)/per
    assert(avg>8&&avg<240,'Blank frame '+name+' '+i)
    means.push(avg);seen.add(hash(frame))
  }
  assert(seen.size>total*.42,'Static sample '+name)
  const step=Math.max(...means.slice(1).map((v,i)=>Math.abs(v-means[i])))
  return {name,frames:total,distinctThumbnails:seen.size,maxMeanLumaDelta:Number(step.toFixed(2)),sha256:fileHash(film)}
}
const videos=[]
let stills=0
for(const s of shots){
  const current=plan(s), source=verifySource(s)
  assert.deepEqual(current,recorded.find(x=>x.id===s.id))
  assert.equal(Object.keys(current.nodes).length,14)
  assert.equal(current.release,false)
  for(const name of s===c?['Crown','CrownRecoil','CrownNeutral','CrownQuiet']:[s.id]){
    const record=read(path.join(reports,name+'.json'))
    const expected=take(s,{...evidence(s),hadCrown:name==='Crown'?true:name==='CrownRecoil'?false:undefined},name==='CrownQuiet')
    assert.deepEqual(record.cut,expected)
    assert.equal(record.source,source)
    assert.equal(record.digest,current.nodes.compose.digest)
    assert.equal(record.take,hash([record.digest,source,expected]))
    const result=video(name,s.duration*30)
    assert.equal(result.sha256,record.video)
    assert.equal(result.frames,record.frames)
    videos.push(result)
    const sizes=name===s.id?targets:{standard:targets.standard}
    for(const [key,size] of Object.entries(sizes)){
      const leaf=name+(key==='standard'?'':'-'+key)+'.png'
      const image=fs.readFileSync(path.join(output,leaf))
      assert.equal(hash(image),record.posters[leaf])
      assert.deepEqual([image.readUInt32BE(16),image.readUInt32BE(20)],size)
      stills++
    }
  }
}
assert.equal(new Set(videos.map(v=>v.sha256)).size,videos.length)
const review=read(path.join(reports,'Review.json'))
assert.equal(review.generator,fileHash(path.join(__dirname,'Review.cjs')))
assert.deepEqual(review.inputs,[a,c,p].map(s=>fileHash(path.join(output,s.id+'.mp4'))),'Rebuild the review reel')
videos.push(video('Reel',207))
if(process.argv.includes('--battle')) videos.push(video('Battle',297))
for(const film of videos.filter(v=>['Reel','Battle'].includes(v.name)))assert.equal(film.sha256,review[film.name])
const report={shots:shots.length,nodes:14,invalidDeclarations:bad.length,stills,packs,videos}
fs.writeFileSync(path.join(reports,'Checks.json'),JSON.stringify(report,null,2))
console.table(videos.map(({sha256,...v})=>v))
console.log(stills,'stills',packs)
