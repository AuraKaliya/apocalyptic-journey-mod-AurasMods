// Build a silent review reel and an optional battle still transition study, outside the packages.
const fs=require('node:fs'), path=require('node:path')
const {spawnSync}=require('node:child_process')
const {work,output,reports,fileHash}=require('./Plan.cjs')
const clips=['Amilia','Crown','Prayer']
function sources(){return clips.map(id=>fileHash(path.join(output,id+'.mp4')))}
const record={inputs:sources(),generator:fileHash(__filename)}
function produce(name,args) {
  const stage=path.join(work,name+'.partial.mp4')
  const p=spawnSync(process.env.FFMPEG||'ffmpeg',['-nostdin','-v','error','-y',...args,'-an','-r','30',
    '-c:v','libx264','-crf','14','-pix_fmt','yuv420p','-movflags','+faststart',stage],{stdio:'inherit'})
  if(p.status!==0)throw p.error||Error(name+' failed')
  if(JSON.stringify(record.inputs)!==JSON.stringify(sources()))throw Error('Clips changed during concatenation')
  record[name]=fileHash(stage)
  fs.renameSync(stage,path.join(output,name+'.mp4'))
}
const inputs=clips.flatMap(n=>['-i',path.join(output,n+'.mp4')])
produce('Reel',[...inputs,'-filter_complex','[0:v][1:v][2:v]concat=n=3:v=1:a=0'])
if(process.argv[2]){
  const shot=path.resolve(process.argv[2])
  record.background=fileHash(shot)
  const filters=[
    '[3:v]scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720,setsar=1,split=3[a][b][c]'
  ]
  const durations=[2.4,2,2.5]
  durations.forEach((d,i)=>{
    const n=['a','b','c'][i]
    filters.push('['+n+']trim=duration='+(d+1)+',setpts=PTS-STARTPTS[bg'+i+']')
    filters.push('['+i+':v]format=yuva420p,fade=in:st=0:d=0.133:alpha=1,fade=out:st='+(d-.1667)+
      ':d=0.1667:alpha=1,setpts=PTS-STARTPTS+0.5/TB[fg'+i+']')
    filters.push('[bg'+i+'][fg'+i+']overlay=eof_action=pass[scene'+i+']')
  })
  filters.push('[scene0][scene1][scene2]concat=n=3:v=1:a=0')
  produce('Battle',[...inputs,'-loop','1','-framerate','30','-t','3.6','-i',shot,'-filter_complex',filters.join(';')])
}
fs.writeFileSync(path.join(reports,'Review.json'),JSON.stringify(record,null,2))
let page=fs.readFileSync(path.join(__dirname,'Gallery.html'),'utf8')
if(!['AmiliaH3.mp4','AmiliaH3.png'].every(f=>fs.existsSync(path.join(output,f)))){
  page=page.replace(/(<nav id="variants"[^>]*>).*?<\/nav>/,'$1</nav>')
}
fs.writeFileSync(path.join(output,'index.html'),process.argv[2]?page:page.replace(/<button data-id="Battle".*?<\/button>/,''))
