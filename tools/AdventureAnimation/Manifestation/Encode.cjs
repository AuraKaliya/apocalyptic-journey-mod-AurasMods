'use strict'
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {spawn,execFileSync}=require('node:child_process')
const {once}=require('node:events')
const {createCanvas}=require('./Paint.cjs')
const total=720,fps=60,size=90
const names=['Manifestation','Motion']
function run(file,args,pipe=false){
    const proc=spawn(file,args,{windowsHide:true,stdio:[pipe?'pipe':'ignore','inherit','inherit']})
    const done=once(proc,'close').then(([code])=>{
        if(code!==0)throw new Error(path.basename(file)+' failed: '+code)
    })
    return {proc,done}
}
const nameOf=(n,i)=>names[n]+'-'+i+'.mp4'
const probeOf=ff=>path.join(path.dirname(ff),'ffprobe.exe')
async function chunk(ctx,part,only){
    const {ffmpeg,render,backdrop,repo}=ctx
    const bg=only?null:await backdrop(repo)
    const w=1600,h=900,stage=createCanvas(w,h),c=stage.getContext('2d')
    const {proc,done}=run(ffmpeg,['-nostdin','-y','-loglevel','error','-f','rawvideo','-pix_fmt','rgba',
        '-video_size',w+'x'+h,'-framerate',String(fps),'-i','pipe:0','-an','-vf','scale=out_color_matrix=bt709:out_range=tv,format=yuv420p',
        '-colorspace','bt709','-color_trc','bt709','-color_primaries','bt709','-c:v','libx264','-threads','3','-preset','fast',
        '-crf',only?'15':'16','-g','30','-keyint_min','15',nameOf(only,part)],true)
    try {
        for(let frame=part*size;frame<(part+1)*size;frame++){
            await render(c,frame,bg,only)
            if(!only&&frame===264)fs.writeFileSync('Manifestation.png',stage.toBuffer('image/png'))
            if(!proc.stdin.write(Buffer.from(stage.data())))await once(proc.stdin,'drain')
            if(frame%12===0)global.gc?.()
        }
    }finally{proc.stdin.end();await done}
    console.log('Finished '+nameOf(only,part))
}
function check(ffmpeg){
    for(const name of [...names,'CrownedIdle']){
        const count=name==='CrownedIdle'?360:720
        const f=name+'.mp4'
        const meta=JSON.parse(execFileSync(probeOf(ffmpeg),['-loglevel','error','-show_streams','-of','json',f],{windowsHide:true}))
        assert.equal(meta.streams.length,1)
        const s=meta.streams[0]
        assert.deepEqual([s.codec_name,s.width,s.height,s.r_frame_rate,+s.nb_frames,+s.duration,s.color_space],['h264',1600,900,'60/1',count,count/fps,'bt709'])
        const pts=execFileSync(probeOf(ffmpeg),['-loglevel','error','-select_streams','v','-show_entries','packet=pts_time','-of','csv=p=0',f],{windowsHide:true}).toString().trim().split(/\r?\n/).map(Number).sort((a,b)=>a-b)
        assert.equal(pts.length,count)
        assert(pts.every((t,i)=>Math.abs(t-i/fps)<.000002))
        execFileSync(ffmpeg,['-nostdin','-v','error','-xerror','-i',f,'-f','null','-'],{windowsHide:true})
        console.log(f, s.width+'×'+s.height, s.nb_frames+' frames, 60 fps, BT.709, all PTS correct, decoded.')
    }
}
module.exports=async function encode(ctx){
    const {task,repo,ffmpeg,anchor}=ctx
    assert.equal(anchor.length,total)
    if(task==='Chunk')return chunk(ctx,Number(process.argv[5]),Number(process.argv[6]))
    if(task!=='Check'){
        const pending=[]
        for(let k=0;k<2;k++)for(let j=0;j<total/size;j++)pending.push([j,k])
        async function next(){
            while(pending.length){
                const [i,k]=pending.shift()
                await run(process.execPath,['--expose-gc',path.join(__dirname,'Scene.cjs'),'Chunk',repo,ffmpeg,String(i),String(k)]).done
            }
        }
        await Promise.all([next(),next(),next(),next()])
        for(let k=0;k<2;k++){
            const list=names[k]+'.ffconcat'
            fs.writeFileSync(list,Array.from({length:total/size},(_,i)=>'file '+nameOf(k,i)).join('\n')+'\n')
            execFileSync(ffmpeg,['-nostdin','-loglevel','error','-y','-f','concat','-i',list,'-c','copy','-an','-movflags','+faststart',names[k]+'.mp4'],{windowsHide:true})
        }
        // 3.5 s is a closed GOP. Keep its original pixels for the loop.
        execFileSync(ffmpeg,['-nostdin','-loglevel','error','-y','-ss','3.5','-i','Manifestation.mp4','-frames:v','360','-c','copy','-an','-movflags','+faststart','CrownedIdle.mp4'],{windowsHide:true})
        fs.copyFileSync(path.join(__dirname,'Stage.html'),'index.html')
    }
    check(ffmpeg)
}
