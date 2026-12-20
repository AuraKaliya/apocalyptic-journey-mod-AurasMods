"""Grade one physical shot. The focal light follows the actual gem and its contact."""
import argparse
import math
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image
import torch
from torch.nn import functional as F

sys.path.insert(0,str(Path(__file__).resolve().parent))
from CrownFinishReview import GUI,LOG,LAB,SRC,TOOLS,FF,P,read,record,digest,match,verify
from CrownOptics import optics

W,H=P['width'],P['height']
FX=optics(W,H)
X,Y,T,stain,sat,ease=FX.X,FX.Y,FX.T,FX.stain,FX.sat,FX.ease
bright,star,over=FX.brightness,FX.star,FX.over
white=T([1,.895,.663])
straw=T([1,.588,.207])
amber=T([1,.285,.073])
ruby=T([1,.043,.006])
smoke=T([.018,.011,.016])
blue=T([.35,.64,1.])
def falloff(v):return (-v*v).exp()
def pulse(f,t,life):return math.exp(-((f-t)/life)**2)
def grain(w,h,key):
    rng=np.random.default_rng(key)
    field=T(rng.normal(size=(1,1,h,w)))
    return F.interpolate(field,size=(H,W),mode='bicubic',align_corners=False)[0,0]

# Fine striations from the descending prongs, submerged outside the crown.
silk=grain(520,6,6694)
fine=grain(1295,25,911)
veil=grain(40,6,343)
dust=grain(1050,538,901)
matte=grain(314,145,688)
gloom=grain(46,22,283)
def haze(src,width,ratio=1.):
    # Use a small Gaussian kernel at the scale of the actual highlight, so
    # the contact remains a point even when a very wide glow surrounds it.
    w,h=max(12,round(2.6*W/(width*ratio))),max(10,round(2.6*H/width))
    a=F.interpolate(src[None,None],size=(h,w),mode='area')
    for _ in range(2):a=F.avg_pool2d(a,5,1,2,count_include_pad=False)
    return F.interpolate(a,size=(H,W),mode='bilinear',align_corners=False)[0,0]

def find(meta,label):return next(o for o in meta['pieces'] if o['name']==label)
def position(meta):
    top,lower=[find(meta,'Heart • '+n) for n in ('high','low')]
    tip=lower['lowest']
    a,b=[o['projected'] for o in (top,lower)]
    gx=(a[0]*.58+b[0]*.42-.5)*W/H
    gy=a[1]*.58+b[1]*.42
    return tip[1],gx,gy

def illumination(frame,rgb,mask,meta):
    f=frame
    tip,gx,gy=position(meta)
    # Drop, fixed fulcrum, tilt, fracture and a forward exit. The hot point
    # migrates up the crack, then follows the centre of the escaping garnet.
    track=ease((f-27)/17)
    x=X-(.93 if f>=72 else min(.93,gx))*track
    cy=.775 if f>=13 else tip
    source=(1-track)*(.775-.128*ease((f-18)/10))+(.72 if f>=72 else min(.72,gy))*track
    y=Y-source
    radius=(x*x+y*y+.00001).sqrt()
    touch=pulse(f,13.4,1.36) if f>=13 else 0.
    blast=pulse(f,27,.98)
    plume=pulse(f,29.8,4.12)
    pull=ease((f-13)/12)
    after=ease((f-27)/13)
    leaving=ease((f-56)/19)
    step=Y-tip if f<13 else Y-.773
    # In flight the light is broad at the top and falls away at the ruby.
    trail=1-ease((f-13)/9)
    current=sat((cy-Y)*4)
    band=falloff((X+.012*veil)/.224)*current
    rays=(.127+.142*silk+.048*fine+.094*veil).clamp(min=0)
    rays*=.75+.25*(17*Y-.7*f+veil).cos()
    shafts=band*(rays+.037)*trail
    background=smoke+stain(shafts*1.42,straw)+stain(band*trail*.213,amber)
    background+=stain(falloff(X/.54)*falloff((Y-.4)/.46)*(.086+.052*veil).clamp(min=0)*(1-after),straw)
    # Restrict edge light to the striking surfaces, subdue the far walls.
    central=falloff(radius/(.54-.207*after))
    local=falloff((X-gx)/.315)*falloff((Y-gy)/.28)
    tint=sat((rgb[...,0]-rgb[...,1]*1.64-.18)*3.8)*sat((rgb[...,0]-rgb[...,2])*2.8)
    garnet=tint*local
    facet=sat((rgb[...,2]-rgb[...,1]*.56+.025)*8)*sat((rgb[...,0]-rgb[...,1]-.048)*7)*local
    local_gold=(1-after)*falloff((Y-.474)/.465)*falloff(X/.61)
    focus=sat(central*.83+local_gold*.65+garnet*.93)
    value=bright(rgb)
    gold=sat(value*1.77-.25)*(1.-garnet)
    lit=rgb*(.72+focus*.36-.148*after)[...,None]
    lit+=stain(gold.pow(2)*(.26+.31*focus+.21*plume),white)
    lit+=stain(garnet*(.46+.68*after),ruby)
    # Reflections follow the angular facets instead of a uniform orange wash.
    sharp=(value-haze(value,5)).abs()
    lit+=stain(sharp*focus*.32,white)
    lit+=stain(garnet*sharp*2.12,straw)
    # Keep the landing and the propagation legible: bounce light cannot
    # flatten the individual facets into the highlight on the floor.
    breaker=pulse(f,27.4,3.91)
    lit*=mask[...,None]*(1-.184*breaker)
    emphasis=(.43+.58*central+.21*local_gold-.1*after)
    emitter=bright(lit).pow(2)*emphasis
    halo=haze(emitter,15)*.275+haze(emitter,46)*.213+haze(emitter,119)*.154
    light=stain(halo,straw)+stain(haze(emitter,5)*.17,white)
    light+=stain(haze(garnet*mask,35)*.89,ruby)
    if 28<=f<=78:
        # Only a few ivory reflections near the departing stone carry full
        # brightness. Leave the silhouettes of the outer fragments in shadow.
        ridge=haze((value**4)*mask,11)
        light+=stain((ridge*.86+haze(ridge,42)*.64)*after,straw)
        light+=stain(falloff(radius/.28)*.16*after*(1-leaving),amber)
        ions=sat((dust-2.05)*2.3)*sat((matte-.32)*1.6)
        ember=ions*sat(.43+.43*(radius*39-f*.56+2.1*gloom).sin())*falloff(radius/.44)
        light+=stain((ember+haze(ember,4)*2.2)*.68*after*(1-leaving),white)
    # Geometry casts real gaps into the short volumetric rays.
    if 12<=f<49:
        density=F.interpolate(emitter[None,None],size=(270,480),mode='area')
        origin=T([0.,(source-.5)*2])
        coords=F.interpolate(torch.stack((X*2*H/W,Y*2-1))[None],size=(270,480),mode='bilinear',align_corners=False)[0].permute(1,2,0)
        shafts=0
        for i in range(1,19):
            s=i/19
            uv=origin+(coords-origin)*(1-s*.72)
            shafts+=F.grid_sample(density,uv[None],align_corners=False)[0,0]*(1-s*.73)
        out=F.interpolate(shafts[None,None],size=(H,W),mode='bilinear',align_corners=False)[0,0]
        light+=stain(out*(.005*pull+.047*plume)*falloff(radius/.64),straw)
    # Wake on the contact plane. One textured expanding front, never a
    # circular overlay on top of the red gem.
    if 13<=f<=40:
        t=(f-13)/48
        radius_floor=(X**2+((Y-.778+matte*.0019)/.282)**2+.000001).sqrt()
        r=.016+.57*t+3.86*t*t
        wave=radius_floor-r
        ring=falloff(wave/(.003+t*.044))*(1+.47*matte+.16*dust).clamp(min=0)
        rim=falloff(wave/(.015+t*.123))
        stage=(1-ease((f-27)/12))
        background+=stain((ring*1.12+rim*.32)*(1-.43*pull)*stage,white)
        background+=stain((-.63*radius_floor).exp()*sat(-wave*32)*(.12+.62*blast)*stage,amber)
        light+=stain((ring*.31+rim*.24)*stage*(1.-mask),straw)
    impact=(touch*.79+.11*pull*(1-after)+blast*.83)
    core=falloff(X/(.036+.043*blast))*falloff(step/(.023+.117*blast))*impact
    light+=stain(core*1.8,white)
    light+=stain(star(0,.778,.94+.88*blast)*impact,white)
    light+=stain(falloff(X/.26)*falloff(step/.104)*impact*.54,straw)
    # Burst flares along the centre line, leaving the two moving wings legible.
    column=falloff((X+.010*veil)/.122)*sat((.835-Y)*8)
    flare=falloff(radius/.35)*blast
    light+=stain((column*(1.1+.37*silk+.18*veil).clamp(min=.1)*plume+flare)*.51,straw)
    light+=stain(falloff(X/.024)*plume*sat((.86-Y)*6)*.84,white)
    light+=stain((.72+gloom*.19).clamp(min=0)*falloff(radius/.46)*(.17*plume+blast*.34),amber)
    # Crossing highlights ride the ruby, with the light occluded by the actual surface.
    if 31<=f<=76:
        u=(X-gx)+.51*(Y-gy)
        edge=falloff((u+.164-.012*(f-40))/.006)
        gleam=garnet*mask*edge
        light+=stain(gleam*1.72+haze(gleam,8)*1.14,white)
        light+=stain(garnet*mask*sharp*1.24,white)
    # Cold contact inversion retains the gem colour. Avoid clearing the entire frame.
    if f in (23,24):
        negative=(1-sat(value*1.08))*mask
        reflected=(negative*.78+sharp)*mask
        cold=stain((.093+.26*central)*(1-mask)+reflected,blue)
        cold+=stain(sharp*.84*mask+haze(sharp*mask,12)*.59,FX.one)
        cold+=stain(core+star(0,.778,1.3)+column*.17,FX.one)
        cold=over(cold,stain(rgb[...,0]*1.15,ruby)+stain(sharp*.33,white),sat(facet*1.6)*mask)
        return cold
    # Darken distant shrapnel to avoid competing with the red axis. Soft
    # roll-off preserves the gold texture on all but the hottest thin facets.
    vignette=.54+.46*falloff(X/.72)
    distant=(1-.21*after*(1-local))*(1-.27*leaving)
    # Let the garnet cut a dark red silhouette even against the flash.
    cover=sat((facet*2.85+garnet*.74))*mask
    light*=((1.-cover*(.91-.48*after-.06*blast))*(1-.32*mask*(1-after))
            *(1.-.65*mask*breaker)*(1.-.095*breaker))[...,None]
    scene=background*(1.-mask[...,None])+light+lit
    gem=rgb*T([1.25,.48,.52])+stain(sharp*.56,white)+stain(value*.38,ruby)
    scene=over(scene,gem,cover*.93*(1-after)*(1-.38*blast))
    scene*=((vignette*distant)[...,None])
    if f>28:
        bokeh=after*sat((radius-.34)*2.6)*.87
        blurred=torch.stack([haze(scene[...,i],5.7) for i in range(3)],dim=-1)
        scene=over(scene,blurred,bokeh)
        scene+=stain(FX.spark_noise(f/48,.612,1.)*falloff(radius/.51)*plume*.54,white)
    return scene

def draw(frame):
    file=LAB/'Geometry'/('%03d.png'%frame)
    entry=read(file.with_suffix('.json'))
    assert entry['source']==P['sha256'] and entry['frame']==frame
    match(file,entry['sha256'])
    pixels=FX.load_image(file)
    assert tuple(pixels.shape)==(H,W,4)
    rgb=illumination(frame,pixels[...,:3],pixels[...,3],entry)
    roll=.68+(.32*(1-(-((rgb-.68).clamp_min(0))*3.125).exp()))
    rgb=torch.where(rgb>.68,roll,rgb)
    fade=ease((frame-71)/24)
    out=rgb+(smoke-rgb)*fade
    return (sat(out)*255+.5).byte().cpu().numpy(),entry['sha256']

def render():
    take=dict(tools={name:digest(TOOLS/name) for name in ['CrownFlight.py','CrownOptics.py','CrownFinish.py']},
              plan=digest(SRC/'Performance.json'),frames=[])
    GUI.mkdir(parents=True,exist_ok=True)
    LOG.mkdir(parents=True,exist_ok=True)
    out=LAB/'Rendering.mp4'
    encoder=subprocess.Popen([FF,'-nostdin','-v','error','-y','-f','rawvideo','-pix_fmt','rgb24',
        '-s',f'{W}x{H}','-r','48','-i','-',
        '-map','0:v:0','-an','-vf','scale=out_color_matrix=bt709','-pix_fmt','yuv420p',
        '-c:v','libx264','-preset','medium','-threads','5','-crf','15','-maxrate','32M','-bufsize','16M',
        '-g','12','-colorspace','bt709','-color_primaries','bt709','-color_trc','bt709',
        '-movflags','+faststart+write_colr',str(out)],stdin=subprocess.PIPE)
    try:
        for f in range(P['frames']):
            x,source=draw(f)
            take['frames'].append(source)
            encoder.stdin.write(x.tobytes())
            if f%12==0:print(f,flush=True)
    finally:
        encoder.stdin.close()
        code=encoder.wait()
        if code:raise RuntimeError(code)
    # Write the container colour tags explicitly. Some Windows decoders substitute
    # the display primaries if the muxer inherited unknown tags from raw RGB.
    final=LAB/'Picture.mp4'
    subprocess.run([FF,'-nostdin','-v','error','-y','-i',str(out),'-map','0:v:0','-an','-c:v','copy',
                    '-bsf:v','h264_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients=1',
                    '-color_primaries','bt709','-color_trc','bt709','-colorspace','bt709',
                    '-movflags','+faststart+write_colr',str(final)],check=True)
    final.replace(GUI/P['film'])
    out.unlink()
    take['movie']=digest(GUI/P['film'])
    record(LOG/'Film.json',take)

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--proof',type=int,nargs='+')
    args=parser.parse_args()
    verify()
    if not args.proof:return render()
    dest=LAB/'Light'
    dest.mkdir(exist_ok=True)
    for f in args.proof:
        assert 0<=f<P['frames']
        img,_=draw(f)
        Image.fromarray(img).save(dest/('%03d.png'%f),compress_level=1)

if __name__=='__main__':
    with torch.inference_mode():main()
