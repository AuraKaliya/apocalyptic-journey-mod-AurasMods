"""Offline review compositor. No game registration, image warping or interpolation.
Old and A sample the same 37 source exposures. B and C use the same rendered solids.
"""
import argparse
from functools import lru_cache
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import sys
import subprocess

import numpy as np
from PIL import Image
import torch
from torch.nn import functional as F

ROOT=Path(__file__).resolve().parents[2]
STUDIO=ROOT/'build/Cinematics/CrownMotion'
GUI=ROOT/'build/gui/SkillCinematics/CrownMotion'
LOG=ROOT/'build/reports/SkillCinematics/CrownMotion'
ART=ROOT/'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown'
DIR=ART/'Motion'
OLD=ROOT/'Old/src/resource/Terrias/shared/CG/WuNa/BlazingCrownCollapse'
FF=os.environ.get('FFMPEG','ffmpeg')
def read(f):
    return json.loads(f.read_text('utf-8-sig'))
def digest(f):
    return sha256(f.read_bytes()).hexdigest()
def record(f,item):
    f.write_text(json.dumps(item,ensure_ascii=False,indent=2)+'\n','utf8')

motion=read(DIR/'Takes.json')
takes=motion['clips']
legacy=read(LOG.parent/'Impact/Legacy.json')
W,H=motion['size']
sys.path.insert(0,str(Path(__file__).resolve().parent))
from CrownOptics import optics
lens=optics(W,H)
T=lens.T
ink=lens.ink
black=lens.black
one=lens.one
warm=lens.warm
lemon=lens.lemon
oxide=lens.oxide
cold=lens.cold
luma=lens.luma
Y=lens.Y
X=lens.X
smooth=lens.smooth
ease=lens.ease
sat=lens.sat
brightness=lens.brightness
load_image=lens.load_image
fit=lens.fit
soft=lens.soft
star=lens.star
over=lens.over
stain=lens.stain
spark_noise=lens.spark_noise
rendered=lens.rendered
device=lens.device

def verify():
    assert motion['stage']=='D3' and motion['purpose']=='motionReview' and not motion['released']
    assert not motion['audio'] and motion['state']=='neutral'
    assert motion['geometry']==digest(DIR/'Collapse.blend')
    assert motion['artwork']==digest(ART/'Impact/Artwork.json')
    art=read(ART/'Impact/Artwork.json')
    assert motion['id']==art['card']['id'] and motion['slot']==art['slot']
    for key in ('Relic','Surfaces','Rift','Burst'):
        assert art['images'][key]['sha256']==digest(ART/'Impact'/(key+'.png'))
    assert len(legacy['frames'])==37 and abs(legacy['seconds']-2.48)<.0001
    assert [f['n'] for f in legacy['frames'] if f['screen']=='invert']==[6,8,10,12]
    for row in legacy['frames']:
        assert row['sha256']==digest(OLD/('matte_%05d.png'%row['n']))
    for name,settings in [('Original',(50,124,20)),('A',(48,96,13)),('B',(48,96,12)),('C',(48,96,12)),('Body',(48,96,12)),('Raw',(48,96,13))]:
        assert tuple(takes[name][k] for k in ('fps','count','contact'))==settings
    for d in (GUI,STUDIO,LOG,STUDIO/'ProofFX'):
        d.mkdir(parents=True,exist_ok=True)

@lru_cache(maxsize=2)
def source(n):
    row=legacy['frames'][n-1]
    raw=load_image(OLD/('matte_%05d.png'%n))[210:750]
    lum=(raw[:,:,:3]*T([.299,.587,.114])).sum(-1)
    a=smooth((lum-.02)/.10)*raw[:,:,3]
    key=over(ink,raw[:,:,:3],a)
    mask=a*row['mask']
    z=key+mask[...,None]*(1-2*key)
    mode=row['screen']
    pulse=row['pulse']
    if mode=='black':z=z*(1-.72*pulse)
    if mode=='white':z=z+(1-z)*(.86*pulse)
    if mode=='invert':z=z+pulse*(1-2*z)
    if row['prefix']:
        known=load_image(GUI.parent/'Impact'/(row['prefix']+'Mix.png'))[...,:3]
        assert (known-z).abs().max().item()<=2/255
    return fit(key),fit(z)

def old_time(t,original):
    delta=legacy['display']['fadeIn'] if original else 0
    return min(37,1+int(max(0,t-delta)/legacy['media']['frameSeconds']))

def old_frame(f):
    t=f/takes['Original']['fps']
    n=old_time(t,True)
    x=source(n)[1]
    d=legacy['display']
    alpha=min(1.,t/d['fadeIn'],(legacy['seconds']-t)/d['fadeOut'])
    return ink+(x-ink)*alpha,n

@lru_cache(maxsize=3)
def full_key(n):
    raw=load_image(OLD/('matte_%05d.png'%n))
    lum=(raw[...,:3]*T([.299,.587,.114])).sum(-1)
    return over(ink,raw[...,:3],smooth((lum-.02)/.1)*raw[...,3])

def reframe(n,f):
    # Recompose the actual square sequence: follow the descending centre,
    # preserve its aspect, then open out to the original 16:9 shatter.
    z=ease((f-15)/17)
    if z==1:return source(n)[0]
    height=660-120*ease((f-15)/6)
    sx=X*height/480
    origin=210*z+(660-height-120*z)*(.738-.227*z)
    sy=(Y*height+origin)/480-1
    pos=torch.stack((sx,sy),dim=-1)
    x=F.grid_sample(full_key(n).permute(2,0,1)[None],pos[None],
                    padding_mode='border',align_corners=False)[0].permute(1,2,0)
    edge=smooth((sx.abs()-.85)/.144)*(1-ease((f-15)/6))
    field=soft(brightness(x),63)
    blurred=stain(field,T([1.08,.925,.83]))
    return over(x,blurred,edge)

# Endpoints of the original garnet and the adjacent shard on the right.
# Coordinates are measured on each reframed 320 x 180 exposure. A visible
# crease continues along this shard, then leaves the picture with the shard.
STONE=[
 (159,50,159,104,12),(159,57,159,113,12),(160,67,160,127,13),
 (160,75,160,131,13),(160,80,160,134,13),(160,80,160,134,13),
 (161,76,161,139,13),(162,72,161,138,14),(169,66,164,139,14),
 (175,61,172,132,11),(179,55,182,122,10),(183,50,181,117,10),
 (189,46,176,113,9),(197,40,169,114,10),(206,35,157,114,11),
 (218,35,149,120,10),(242,46,144,101,12),(250,51,142,96,13),
 (263,58,141,85,12),(274,73,141,72,14),(277,84,139,60,15),
 (285,106,150,39,16),(286,111,151,29,16),(282,117,161,11,16),
 (280,131,185,-9,17),(275,139,206,-19,18),(268,148,224,-32,18),
 (259,149,261,-42,20),(246,144,303,-50,20),(232,137,338,-58,20),
 (222,130,357,-68,21),(208,119,385,-51,23),(198,109,404,-27,24),
 (184,97,421,-11,26)]
def heat(f,n,rgb,y):
    if n>len(STONE):return rgb
    x0,y0,x1,y1,width=STONE[n-1]
    dx,dy=x1-x0,y1-y0
    length=math.hypot(dx,dy)
    x=X*180+160-x0
    z=Y*180-y0
    along=(x*dx+z*dy)/(length*length)
    across=(z*dx-x*dy)/(length*width)
    waist=.535 if n<10 else .44
    diamond=torch.minimum(along/waist,(1-along)/(1-waist))
    edge=diamond-across.abs()
    coverage=smooth((edge+.122)*6.6)
    # Stay bound to the original luminous facets. The new colour never
    # supplies a free-standing jewel when the original is obscured.
    if n>=8:coverage*=smooth((y-.154)*4.05)
    weight=.94 if n<=6 else (.305 if n<=10 else .734*(1-ease((f-61)/26)))
    if 11<=n<=13:weight*=.55+.45*ease((f-25)/6)
    strength=coverage*weight
    notch=(y-soft(y,3.1)).abs()
    turn=(.5+along*1.32-across*.32-f*.078)
    glint=(-turn.abs()*17).exp() if f<15 else (-((turn+.67)%1-.45).abs()*19).exp()
    body=stain(.31+y.pow(2)*.62+notch*.41,T([1.,.014,.012]))
    body+=stain(notch*1.19+glint*.63+(-across.abs()*11).exp()*.44,T([1.,.36,.034]))
    body+=stain(((-edge.abs()*12).exp()*.59+glint*notch*.47),lemon)
    body+=stain(sat((y-.79)*4.78)*.19,oxide)
    if n<=12:
        # Vary the red-channel reflectance across the original brilliant cut.
        # Preserve light on the contact edge as the central image saturates.
        d=across.abs()
        crest=across/(.014+sat(diamond))
        shoulder=(along-.515)/(.012+sat(1.-d))
        main=(across<0).float()
        ridge=((-d*18).exp()*.69+(-shoulder.abs()*49).exp()*.41)
        side=sat(.77-d*.53+shoulder*.74)
        face=(.18+.42*main+.19*(along>.52).float())*side
        face+=.36*((shoulder>.24)&(crest<.36)).float()+.38*((shoulder<-.15)&(crest>.46)).float()
        grain=(.49*sat(.34+2.3*(y-soft(y,8)))+.19)
        gem=stain(.138+face*grain+.32*(glint+.3*y),T([1.,.004,.031]))
        gem+=stain(ridge+notch*1.54+glint*.48,T([1.,.28,.035]))
        gem+=stain(((-edge.abs()*19).exp()*.68+glint*notch*.68),lemon)
        body=body*.21+gem*.79
        if n>=7:strength*=smooth((.99-y)*5)+.18
    out=over(rgb,body,sat(strength))
    out+=stain(soft(strength,13)*.21,oxide)
    if 11<=n<=32:
        # Animate a short rim streak along the rotating crystal, never
        # dissolve between two separate positions of the source image.
        phase=(f/48/legacy['media']['frameSeconds'])%1
        l=1.16-.83*phase
        shine=(-((along-l)*16).abs()).exp()*(-((edge-.042)*9).abs()).exp()*coverage
        out+=stain(shine*1.61+soft(shine,5),lemon)
        if n<len(STONE):
            # Traverse the current facet. The next contact must never lead the
            # held source pose, even when it is a long distance from this one.
            drift=.044+(.162-.044)*phase
            tx=(x0+dx*drift-160)/180
            ty=(y0+dy*drift)/180
            focus=smooth((y-.17)*4)
            out+=stain(star(tx,ty,.259)*focus*(.21+.38*math.sin(math.pi*phase))*(1-ease((f-69)/15)),lemon)
    return out

def enhanced(f):
    # Original choreography. Rebuild the contrast curve, rim, dark echo and halo
    # without synthesizing intermediate exposures or repeating the old strobe.
    t=f/48
    n=old_time(t,False)
    original=reframe(n,f)
    y=brightness(original)
    pressure=ease((f-12)/3)*(1-ease((f-20)/11))
    light=soft(y,17)
    detail=(y-light)*1.48+(y-soft(y,3.5))*.64
    dark=sat((y-.046)*1.087+detail*(.23+.43*pressure)-pressure*light*.213)
    glint=smooth((dark-.27)/.76)
    gold=stain(dark**1.05,T([.85,.369,.047]))+stain(glint**2,T([.15,.478,.71]))
    gold+=original*T([.094,.101,.079])
    shine=soft(sat((y-.52)*2),9)
    back=soft(y.pow(2),39)
    mid=.738-.227*ease((f-15)/17)
    power=math.exp(-((f-18)/5.4)**2)
    hot=math.exp(-((f-13.65)/1.15)**2)
    dec=1-ease((f-76)/19)
    result=gold+stain((back*.21+shine*.119)*(1-pressure*.53),T([1.,.31,.045]))
    if 12<=f<=16:
        highlight=soft((y-soft(y,3)).abs(),1.6)
        dark_hit=stain(1-smooth((y-.18)/.74),T([.54,.73,.90]))+stain(highlight*2.63,cold)+stain(y*.067,cold)
        if f in (13,14):
            # The original exposure blooms abruptly. Carry only the outline of
            # the preceding tooth into the two-frame cool contact pass.
            last=brightness(reframe(5,f))
            edge=(last-soft(last,4)).abs()
            dark_hit+=stain(edge*2.24+last*.23+star(0,.736,.65)*.72,cold)
        result=over(result,dark_hit,sat((y-.055)*5.8)*min(1,hot*1.32))
    if 13<=f<44:
        wave=((X*X+((Y-mid)*2.91)**2).sqrt()-(.16+(f-13)*.086)).abs()
        result+=stain(((-wave*190).exp()+.44*(-wave*50).exp())*power*(1-ease((f-15)/3)),lemon)
        result+=stain(spark_noise(t,mid,.58*power),warm)
    if 14<=f<28:
        result+=stain(star(0,mid,1.7)*power*.21,lemon)
    if 21<=f<80:
        # A short warm rim from the preceding exposure, with clear space at center.
        last=brightness(reframe(max(n-1,1),f))
        fade=(f/48/legacy['media']['frameSeconds'])%1
        result+=stain((last-y).clamp_min(0)*.12*(1-fade)**2,oxide)
    result=heat(f,n,result,y)
    falloff=smooth((X.abs()-.54)/.43)*(1-ease((f-16)/14))
    result*=1-.73*falloff.unsqueeze(-1)
    return ink+(result-ink)*dec,n

@lru_cache(maxsize=2)
def geometry(f):
    file=STUDIO/'Geometry'/('%03d.png'%f)
    note=read(file.with_suffix('.json'))
    assert note['frame']==f and note['fps']==48
    assert note['source']==motion['geometry'] and digest(file)==note['sha256']
    data=load_image(file)
    assert data.shape==(H,W,4)
    data[...,:3]*=data[...,3:]
    return data,note

def pipe(dest,fps):
    return subprocess.Popen([FF,'-hide_banner','-loglevel','error','-nostdin','-y',
        '-f','rawvideo','-pix_fmt','rgb24','-s',f'{W}x{H}','-r',str(fps),'-i','-','-an',
        '-vf','scale=out_color_matrix=bt709','-c:v','libx264','-threads','6','-crf','14',
        '-preset','fast','-g','12','-keyint_min','1','-bf','2','-pix_fmt','yuv420p',
        '-color_primaries','bt709','-colorspace','bt709','-color_trc','bt709',
        '-movflags','+faststart',str(dest)],stdin=subprocess.PIPE)

def pixels(key,n):
    if key=='Original':rgb,i=old_frame(n)
    elif key=='Raw':
        i=old_time(n/48,False)
        rgb=reframe(i,n)
    elif key=='A':rgb,i=enhanced(n)
    else:rgb,i=rendered(n,key,geometry)
    return (sat(rgb)*255+.5).byte().cpu().numpy(),i

def metadata():
    return dict(script=digest(Path(__file__)),optics=digest(Path(__file__).with_name('CrownOptics.py')),
                plan=digest(DIR/'Takes.json'),
                scene=motion['geometry'],d1=digest(LOG.parent/'Impact/Legacy.json'))

def video(key):
    spec=takes[key]
    movie=GUI/(key+'.mp4')
    tmp=STUDIO/(key+'.pending.mp4')
    out=pipe(tmp,spec['fps'])
    frames=[]
    try:
        for n in range(spec['count']):
            data,i=pixels(key,n)
            if n==spec['hero']:
                Image.fromarray(data).save(GUI/(key+'.jpg'),quality=96,subsampling=0)
            if n in spec['beats']:
                Image.fromarray(data).save(GUI/(key+'-%03d.jpg'%n),quality=94,subsampling=0)
            out.stdin.write(data.tobytes())
            y=data[::4,::4].astype('float32')@np.array([.2126,.7152,.0722],dtype='float32')
            frames.append(dict(frame=n,source=i,ms=round(1000*n/spec['fps'],2),
                               bright=round(float((y>170).mean())*100,2),luma=round(float(y.mean()),2)))
    finally:
        out.stdin.close()
        if out.wait():raise RuntimeError('ffmpeg failed')
    if len(frames)!=spec['count']:raise RuntimeError('Incomplete '+key)
    tmp.replace(movie)
    proof={**metadata(), 'name':key, 'device':device, 'movie':digest(movie), 'frames':frames,
           'images':{p.name:digest(p) for p in GUI.glob(key+'*.jpg') if p.stem==key or p.stem.startswith(key+'-')}}
    record(LOG/(key+'.json'),proof)
    print(key,proof['movie'],'peak',max(frames,key=lambda x:x['bright']),flush=True)

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--proof',nargs='+',type=int)
    parser.add_argument('--takes',choices=list(takes),nargs='+',default=list(takes))
    args=parser.parse_args()
    verify()
    for key in args.takes:
        if args.proof:
            for n in args.proof:
                data,_=pixels(key,n)
                Image.fromarray(data).save(STUDIO/'ProofFX'/(key+'-%03d.png'%n))
            print(key,'proof',flush=True)
        else:
            video(key)

if __name__=='__main__':
    with torch.inference_mode():
        main()
