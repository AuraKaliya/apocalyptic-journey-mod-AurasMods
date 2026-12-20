// Compare all five actions on the same ground line. Place each selected pose
// on frame zero so viewers without animation support still show the silhouette.
const fs=require('node:fs'),path=require('node:path')
const {spawn}=require('node:child_process')
const {once}=require('node:events')
const {createCanvas,loadImage}=require('@napi-rs/canvas')
const {actions}=require('./Wuna.json')
const {name,shade,title}=require('./Compose.cjs')
async function preview(dir,dest,encoder){
  const width=1500,height=436
  const screen=createCanvas(width,height),c=screen.getContext('2d')
  const bg=createCanvas(width,height),g=bg.getContext('2d')
  shade(g,width,height)
  title(g,'乌娜    /    冒险动作',38,50,27)
  g.textAlign='right'
  title(g,'待机原速     ·     战斗动作四分之一速',width-38,48,18,'#dcc6a2')
  g.fillStyle='#aa875d77';g.fillRect(38,73,width-76,1)
  g.fillStyle='#ffedb421';g.fillRect(38,342,width-76,1)
  g.textAlign='center'
  const sets=[]
  for(const [j,s] of actions.entries()){
    const x=150+j*300
    g.fillStyle='#10101a';g.beginPath();g.ellipse(x,342,74,7,0,0,Math.PI*2);g.fill()
    title(g,s.cue,x,397,21)
    const frames=[]
    for(let n=0;n<s.frames;n++)frames.push(await loadImage(path.join(dir,'sprites',name(s,n))))
    sets.push(frames)
  }
  if(fs.existsSync(dest))throw Error('保留已有预览，请另选文件名。')
  const ff=spawn(encoder,['-hide_banner','-loglevel','error','-n','-nostdin','-f','rawvideo',
    '-pixel_format','rgba','-video_size',width+'x'+height,'-framerate','20','-i','pipe:0',
    '-filter_complex','split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse=dither=bayer:bayer_scale=3:diff_mode=rectangle',
    '-loop','0',dest],{windowsHide:true,stdio:['pipe','ignore','inherit']})
  const done=once(ff,'close')
  try{
    for(let t=0;t<120;t++){
      c.drawImage(bg,0,0)
      for(const [j,s] of actions.entries()){
        const tick=(t+30)%60-30+(s.pose-1)*4
        const idle=Math.floor(t*12/20)
        const image=j===0?sets[0][(idle+s.pose-1)%s.frames]:
          tick<0||tick>=s.frames*4+4?sets[0][idle]:sets[j][Math.min(s.frames-1,Math.floor(tick/4))]
        c.drawImage(image,150+j*300-192,342-313)
      }
      if(!ff.stdin.write(Buffer.from(screen.data())))await once(ff.stdin,'drain')
    }
  }finally{ff.stdin.end()}
  const [code]=await done
  if(code!==0)throw Error('FFmpeg '+code)
}
preview(...process.argv.slice(2)).catch(e=>{console.error(e);process.exitCode=1})
