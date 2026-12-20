"""An offline, frame-locked review. No browser clocks are used to sync independent files."""
import argparse
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import subprocess

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT=Path(__file__).resolve().parents[2]
STUDIO=ROOT/'build/Cinematics/CrownMotion'
GUI=ROOT/'build/gui/SkillCinematics/CrownMotion'
LOG=ROOT/'build/reports/SkillCinematics/CrownMotion'
ART=ROOT/'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown'
DIR=ART/'Motion'
OLD=ROOT/'Old/src/resource/Terrias/shared/CG/WuNa/BlazingCrownCollapse'
TOOLS=Path(__file__).parent
FF=os.environ.get('FFMPEG','ffmpeg')
FP=os.environ.get('FFPROBE','ffprobe')
def read(f):
    return json.loads(f.read_text('utf-8-sig'))
def digest(f):
    return sha256(f.read_bytes()).hexdigest()
def record(f,item):
    f.write_text(json.dumps(item,ensure_ascii=False,indent=2)+'\n','utf8')

PLAN=read(DIR/'Takes.json')
TAKES=PLAN['clips']
LEGACY=read(LOG.parent/'Impact/Legacy.json')
ORDER=['Original','A','B','C']
W,H,BAR=1152,648,48
FPS=48
TOTAL=119
# 19/48 is closest to the first flash sample of the 50fps legacy reference.
HIT=19
VIEWS={
    'Aligned':dict(title='触底对齐',sub='四路同帧对照',fps=FPS,count=TOTAL,contact=HIT,hero=27,beats=[11,19,23,27,41,69],
                   body='对齐原 MOD 的第一张闪光与三支新片的触底时刻。新片只在片头和片尾补静帧，未加速或拉伸动作。',
                   note='左上为原版材质近似，右上为原版增强。下排共用三维运动，左侧保留光照，右侧增加绘制冲击。'),
    'Start':dict(title='同时开始',sub='四路同帧对照',fps=FPS,count=TOTAL,contact=12,hero=12,beats=[5,12,16,20,38,67],
                 body='四支从各自的第一帧开始。原版保留 0.12 秒淡入、0.08 秒停留和 0.28 秒淡出，新片各 2 秒。',
                 note='以原时间轴观察出牌后的等待和动作密度。新片结束后停在末帧。'),
    'Pair':dict(title='三维与混合',sub='同一帧的两种处理',fps=FPS,count=96,contact=12,hero=21,beats=[5,12,16,21,34,63],
                body='两支片逐帧共用同一份三维运动。比较赤核的辨识度、负片的长短和白金爆发是否压住断口。',
                note='左侧 B 为三维表现，右侧 C 叠加冲击笔触。两支均以原速输出。')}
TITLES={'Original':'原 MOD    /    默认材质近似','A':'A    /    原版增强','B':'B    /    三维破碎','C':'C    /    三维与绘制冲击'}
def schedule(key,f,name):
    spec=TAKES[name]
    if key=='Aligned':
        index=spec['contact']+round((f-HIT)*spec['fps']/FPS)
    else:
        index=round(f*spec['fps']/FPS)
    return min(spec['count']-1,max(0,index))

def matches(f,sha):
    if digest(f)!=sha:raise ValueError('Outdated file '+str(f))

def receipt():
    matches(DIR/'Collapse.blend',PLAN['geometry'])
    matches(ART/'Impact/Artwork.json',PLAN['artwork'])
    assert not PLAN['released'] and not PLAN['audio'] and PLAN['state']=='neutral'
    assert PLAN['stage']=='D3' and PLAN['purpose']=='motionReview'
    for name in TAKES:
        info=read(LOG/(name+'.json'))
        matches(TOOLS/'CrownComposite.py',info['script'])
        matches(TOOLS/'CrownOptics.py',info['optics'])
        matches(DIR/'Takes.json',info['plan'])
        matches(LOG.parent/'Impact/Legacy.json',info['d1'])
        matches(GUI/(name+'.mp4'),info['movie'])
        for path,sha in info['images'].items():matches(GUI/path,sha)
        assert info['name']==name and info['scene']==PLAN['geometry']
    return {name:digest(GUI/(name+'.mp4')) for name in TAKES}

def decoder(name):
    return subprocess.Popen([FF,'-v','error','-nostdin','-threads','3','-i',str(GUI/(name+'.mp4')),
             '-vf',f'scale={W}:{H}:flags=lanczos','-f','rawvideo','-pix_fmt','rgb24','-'],stdout=subprocess.PIPE)
def writer(name,width,height):
    return subprocess.Popen([FF,'-v','error','-nostdin','-y','-f','rawvideo','-pix_fmt','rgb24',
             '-s',f'{width}x{height}','-r',str(FPS),'-i','-','-an','-vf','scale=out_color_matrix=bt709',
             '-c:v','libx264','-crf','15','-threads','5','-preset','veryfast','-g','12',
             '-color_primaries','bt709','-colorspace','bt709','-color_trc','bt709',
             '-pix_fmt','yuv420p','-movflags','+faststart',str(STUDIO/(name+'.pending.mp4'))],stdin=subprocess.PIPE)
def nameplate(key):
    plate=Image.new('RGB',(W,BAR),'#190f12')
    draw=ImageDraw.Draw(plate)
    font=ImageFont.truetype(os.environ.get('CROWN_FONT','C:/Windows/Fonts/msyhbd.ttc'),23)
    draw.rectangle((2,0,8,BAR-1),fill='#f3a158')
    draw.text((26,22),TITLES[key],font=font,anchor='lm',fill='#ffe6be')
    draw.text((W-24,22),'2.48 s' if key=='Original' else '2.00 s',font=font,anchor='rm',fill='#d9b795')
    return np.asarray(plate)

def montage():
    inputs=receipt()
    # Share four decoders between both timebases. Keep a small causal buffer
    # to delay the three short films without modifying their frame spacing.
    feeds={name:decoder(name) for name in ORDER}
    headers={name:nameplate(name) for name in ORDER}
    output={key:writer(key,W*2,(H+BAR)*(1 if key=='Pair' else 2)) for key in VIEWS}
    cache={name:{} for name in ORDER}
    progress={name:-1 for name in ORDER}
    track={k:[] for k in VIEWS}
    try:
        for f in range(TOTAL):
            for key,view in VIEWS.items():
                if f>=view['count']:continue
                names=ORDER[2:] if key=='Pair' else ORDER
                canvas=np.empty(((H+BAR)*(len(names)//2),W*2,3),'uint8')
                ids={}
                for slot,name in enumerate(names):
                    idx=schedule(key,f,name)
                    while progress[name]<idx:
                        raw=feeds[name].stdout.read(W*H*3)
                        if len(raw)!=W*H*3:raise ValueError('Short video '+name)
                        n=progress[name]+1
                        cache[name][n]=np.frombuffer(raw,dtype='uint8').reshape(H,W,3)
                        cache[name].pop(n-11,None)
                        progress[name]=n
                    ids[name]=idx
                    y,x=slot//2*(H+BAR),slot%2*W
                    canvas[y:y+BAR,x:x+W]=headers[name]
                    canvas[y+BAR:y+BAR+H,x:x+W]=cache[name][idx]
                track[key].append(ids)
                if f in view['beats']:
                    Image.fromarray(canvas).save(GUI/(key+'-%03d.jpg'%f),quality=92,subsampling=0)
                if f==view['hero']:
                    Image.fromarray(canvas).save(GUI/(key+'.jpg'),quality=95,subsampling=0)
                output[key].stdin.write(canvas.tobytes())
        for name,stream in feeds.items():
            assert progress[name]==TAKES[name]['count']-1
            assert not stream.stdout.read(1) and stream.wait()==0
        for key,pipe in output.items():
            pipe.stdin.close()
            if pipe.wait():raise ValueError('Output failed '+key)
            (STUDIO/(key+'.pending.mp4')).replace(GUI/(key+'.mp4'))
    finally:
        for proc in [*feeds.values(),*output.values()]:
            if proc.poll() is None:proc.kill()
            proc.wait()
    record(LOG/'Montage.json',dict(inputs=inputs,track=track,script=digest(Path(__file__)),
            video={k:digest(GUI/(k+'.mp4')) for k in VIEWS},
            stills={p.name:digest(p) for k in VIEWS for p in GUI.glob(k+'*.jpg') if p.stem==k or p.stem.startswith(k+'-')}))
    print('Montages',[(k,len(v)) for k,v in track.items()])

def build_page():
    comp=read(LOG/'Montage.json')
    assert comp['inputs']==receipt()
    matches(Path(__file__),comp['script'])
    for name,sha in comp['video'].items():matches(GUI/(name+'.mp4'),sha)
    for name,sha in comp['stills'].items():matches(GUI/name,sha)
    model=dict(cuts={**VIEWS,**TAKES},links=comp['track'])
    html=TOOLS/'CrownMotion.html'
    target=GUI/'index.html'
    template=html.read_text('utf8')
    assert template.count('/*MODEL*/')==1
    target.write_text(template.replace('/*MODEL*/',json.dumps(model,ensure_ascii=False).replace('<','\\u003c')),'utf8')
    record(LOG/'Site.json',dict(template=digest(html),page=digest(target),montage=digest(LOG/'Montage.json'),
                               video={**comp['inputs'],**comp['video']}))
    print('Review',target)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--page',action='store_true')
    parser.add_argument('--movies',action='store_true')
    flags=parser.parse_args()
    if not flags.page:montage()
    if not flags.movies:build_page()
