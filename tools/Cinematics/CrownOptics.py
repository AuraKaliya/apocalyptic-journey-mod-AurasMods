"""Resolution-aware offline lighting shared by the D3 reference and the D4 renders.
The optics know nothing about game data, pre-rendered films or the old mod.
"""
from functools import lru_cache
import math
from random import Random
from types import SimpleNamespace

import numpy as np
from PIL import Image
import torch
from torch.nn import functional as F


def optics(W,H):
    device='cuda' if torch.cuda.is_available() else 'cpu'
    T=lambda x: torch.as_tensor(x,device=device,dtype=torch.float32)
    ink=T([14,10,18])/255
    black=T([.012,.004,.009])
    one=T([1.,1.,1.])
    warm=T([1.,.45,.091])
    lemon=T([1.,.832,.448])
    oxide=T([1.,.027,.003])
    cold=T([.77,.94,1.])
    luma=T([.2126,.7152,.0722])
    Y,X=torch.meshgrid((torch.arange(H,device=device)+.5)/H,(torch.arange(W,device=device)+.5)/W-.5,indexing='ij')
    X=X*W/H
    def smooth(x):
        u=x.clamp(0,1)
        return u*u*(3-2*u)
    def ease(x):
        a=min(max(x,0),1)
        return a*a*(3-2*a)
    def sat(t):
        return t.clamp(0,1)
    def brightness(rgb):
        return (rgb*luma).sum(-1)
    def load_image(f):
        with Image.open(f) as im:
            return T(np.array(im.convert('RGBA')))/255
    def fit(x,h=H,w=W):
        return F.interpolate(x.permute(2,0,1)[None],size=(h,w),mode='bilinear',align_corners=False)[0].permute(1,2,0)
    def soft(x,span,ratio=1.):
        # A multiscale tent filter. Use the same kernel on both sides of the comparison.
        h=max(3,round(H/span))
        w=max(3,round(W/(span*ratio)))
        p=F.interpolate(x[None,None],size=(h,w),mode='area')
        p=F.avg_pool2d(p,3,1,padding=1,count_include_pad=False)
        return F.interpolate(p,size=(H,W),mode='bilinear',align_corners=False)[0,0]
    def star(cx,cy,scale=1.):
        x=(X-cx).abs()/scale
        y=(Y-cy).abs()/scale
        return ((x*x+y*y)*-540).exp()*.91+(-y*496-x*5).exp()*2.2+(-x*730-y*20).exp()*1.95+(-x*12-y*21).exp()*.48
    def over(bg,fg,alpha):
        return bg+(fg-bg)*alpha.unsqueeze(-1)
    def stain(value,color):
        return value.unsqueeze(-1)*color

    def spark_noise(t,origin,level):
        # Colonies of sparse, deterministic flecks projected out from a vanishing point.
        dx=X
        dy=Y-origin
        r=(dx*dx+dy*dy+.000001).sqrt()
        angle=torch.atan2(dy,dx)
        a=angle*53+1.27*(angle*19).sin()
        sliver=((a*3).cos()*.52+(a*7).sin()*.41+(a*11).sin()*.28)
        p=r*8+(angle*71).sin()*2+(angle*17).sin()*4-t*9
        return level*sat((sliver-.84)*4)*sat((p.sin()-.92)*16)*sat(r*5)

    @lru_cache(maxsize=1)
    def flare_maps():
        # Brushwork in polar coordinates. Each stroke has a chisel end, serrated sides,
        # an angular lean and a separate dry-brush interior. Geometry drives the origin.
        rng=Random(63481)
        count=32
        strokes=T([[rng.uniform(.05,.95),rng.uniform(.24,1.19),rng.uniform(-.39,.51),
                   rng.uniform(.19,.68),rng.uniform(.44,1.13)] for _ in range(count)])
        return count,strokes

    def cuts(center,progress,stretch=1.,turn=0):
        count,strokes=flare_maps()
        x=X/stretch
        y=Y-center
        r=(x*x+y*y+.000005).sqrt()
        a=torch.atan2(y,x)
        theta=(a/(2*math.pi)+.5+turn)*count
        # Three scales of ragged nib and a sweeping spine, locked to the moving
        # pressure front. Strong lateral flares, very little in the lower centre.
        weather=(a*157-9*r).sin()*.046+(a*452+23*r).sin()*.018
        weather+=(X*1333+Y*631).sin()*(X*126-Y*179).sin()*.018
        spine=(r*16+3.0*(a*3).sin()+1.16*(a*11).cos())
        bristle=(a*83+r*26).sin()*.031+(a*133-r*47).sin()*.028
        coord=theta+weather+.095*(a*19).sin()+.097*spine.sin()+.61*r*(a*5).cos()+bristle
        k=coord.floor().long()%count
        v=strokes[k]
        off=coord.frac()-v[...,0]+v[...,2]*r
        support=(.26+.61*torch.cos(a).abs()-.26*torch.sin(a)).clamp(.21,1.08)
        length=(v[...,1]*.64+.416+.135*(a*7).cos()+.039*(a*31).cos())*progress*support
        width=(1-r/(length+.001)).clamp_min(0)
        blade=(width+.017)*v[...,3]-.84*off.abs()
        bite=((coord*37+r*18).cos()*(coord*6-r*13).sin()*.076+weather*.48)
        body=smooth((blade+bite)*24)*sat(width*14)
        stroke=body*(.105+width**1.3*1.75)*v[...,4]*(1.+.18*(a*135-r*30).sin())
        veins=smooth((.019-(off-.02*(a*72).sin()).abs())*112)*sat(width*6)
        return stroke,veins,r

    def flying_ink(y,u):
        # Paired asymmetric torn flares diverge horizontally from the break.
        x=X.abs()
        k=X.sign()
        fly=x-u*.016
        top=y-.18*x-.14*x*x+.031*torch.sin(fly*16+k)+.07*k*x
        half=.01+.052*(.5+.5*(fly*21+5*k).sin())**2+.046*x
        dye=(.6*torch.sin(X*104+Y*69)+.36*torch.sin(X*255+Y*94)+.27*(Y*463+X*701).sin())
        h=Y-top+.029*dye
        pulse=sat((1.-x)*4)*sat(x*11)
        return (sat((half-h.abs())*28)*.75+(-h.abs()*48).exp())*pulse

    def ring(y,u,thin):
        # Concentric pressure field on the horizontal plane, widening toward the lens.
        xp=X*(1-.14*(Y-y))
        yp=(Y-y)*4.87
        a=torch.atan2(yp,xp)
        r=(xp*xp+yp*yp+.000001).sqrt()
        radius=.116+.777*(1-math.exp(-u*.46))
        torn=.014*(a*63+u*.63).sin()+.005*(a*211-u).sin()+.009*(a*136+u).cos()
        d=(r-radius+torn*sat(2*r)*(.21 if thin else 1)).abs()
        line=(-d*(195 if thin else 43)).exp()+.184*(-d*28).exp()
        sweep=sat(((a*111+u*.19).sin()+(a*245+u*.46).cos()-.58)*1.35)
        return line*(.36+.53*(a*4).cos().abs()+.28*sweep)+sweep*(-d*25).exp()*.3

    def descent(rgb,alpha,f):
        # Streaks rise only from the crest's silhouette. No decorative backdrop.
        speed=1-f/17
        y=brightness(rgb)
        col=(y*alpha).amax(dim=0)
        seeds=(X[0]*331).sin()**10*(X[0]*79).cos()**4
        glow=soft(y.pow(2),28)
        edge=(alpha.cumsum(0)<.1)*sat(1.24-Y*2.19)
        glare=(.063+seeds*.66)*col*edge
        return stain(glare*speed,lemon)+stain(glow*.197,warm)

    def cool(rgb,alpha,f):
        l=brightness(rgb)
        contour=(l-soft(l,2.6)).abs()
        ruby=smooth((rgb[...,0]-1.93*rgb[...,1]-.11)*3.2)*sat((.142-X.abs())*35)
        sharp=smooth((l-.678)*3.26)*.48+smooth((contour-.042)*5.27)*.62
        plane=stain(.023+.179*l+sharp,T([.69,.87,1.11]))
        plane=over(plane,rgb*T([1.17,.69,.81]),ruby)
        flame,vein,r=cuts(.752,1.21 if f==16 else 1.61,1.37)
        stroke=flame*1.41+vein*.64+(-r*9).exp()*1.12
        field=stain(stroke,cold)+stain(soft(stroke,12)*.08,cold)
        ys=Y-.753
        beam=ring(.756,2+f-16,False)*.47+star(0,.753,1.03)
        # Tapered fissure runs up the jewel, forks then fades before the crown tips.
        twist=X-.009*torch.sin(Y*46)-.005*torch.sin(82*Y)-.002*torch.sin(166*Y)
        split=(-twist.abs()*630).exp()*sat((.79-Y)*29)*sat((Y-.233)*12)
        beam+=split*1.32+(-ys.abs()*150).exp()*1.33+flying_ink(.77,f-16)*.61
        return over(field,plane,alpha)+stain(beam+soft(sharp,9)*.118,cold)

    def blast(rgb,alpha,f):
        u=f-18
        time=1-math.exp(-u*.415)
        pulse=(.75+.42*ease(u/2))*(1-ease((u-2)/10))
        cy=.63-.105*time
        brush,lines,r=cuts(cy,.49+1.18*time,1.18)
        core=(-r*6.28).exp()
        # Inner fissure remains very bright while the surrounding negative space
        # lets the band read as two curved masses behind the foreground flares.
        broad=(brush*1.43+lines*.58+core*1.66)*pulse
        lo,fil,_=cuts(cy,.72+1.18*time,1.28,.173)
        color=stain(broad*1.22,lemon)
        color+=stain((lo*1.31+fil*.71+core*.27)*pulse,T([1.,.11,.003]))
        color+=stain(soft(broad,18)*pulse*.31,warm)
        tear=flying_ink(.683,u)
        wave=ring(.739,1.34+u*.86,False)*pulse*(1-ease(u/5))
        color+=stain(wave*1.47+tear*1.12*pulse,lemon)
        color+=stain(soft(tear,22)*.626*pulse,oxide)
        fill=soft(broad+lo*.3,13)
        crystal=rgb*(1-.265*pulse)+stain((1-brightness(rgb)).clamp_min(0)*fill*pulse*.125,oxide)
        out=over(color,crystal,alpha)
        out+=stain((star(0,cy,.9)*pulse*.66+spark_noise(f/48,cy,pulse*.45))*(1-.88*alpha),lemon)
        out+=stain((lines*.095+brush*.028+.15*core+tear**3*.074)*pulse,warm)
        return out

    def rendered(f,which,geometry):
        image,note=geometry(f)
        rgb=image[...,:3]
        a=image[...,3]
        raw=rgb+stain(1-a,ink)
        if which=='Body':return raw,f
        tail=1-ease((f-71)/24)
        if which=='C' and f in (16,17):return cool(rgb,a,f),f
        # Geometry lighting is identical across the two cuts.
        y=brightness(rgb)
        high=sat((y-.52)*2.34)
        halo=soft(high,7)*.49+soft(high,23)*.62+soft(high,52)*.53
        out=rgb+stain(1-a,black)
        if f<=15:out+=descent(rgb,a,f)
        if 12<=f<18:
            tip=next(k['lowest'] for k in note['pieces'] if k['name']=='Heart • low')
            strength=.91 if which=='C' else .4
            out+=stain(star(0,tip[1],1.18)*strength,lemon)
            if which=='C':out+=stain(ring(tip[1],f-12+.44,True)*1.6,warm)
        if 18<=f<46:
            u=f-18
            scale=math.exp(-.129*u)
            fx=stain(star(.0,.574,2.5)*.97*scale+soft(1-a,11)*(-X.abs()*5-(Y-.57).abs()*8).exp()*1.4*scale,lemon)
            if which=='C':
                k=1-ease((f-20)/11)
                out=out*(1-k)+blast(rgb,a,f)*k
            else:out+=fx
        if f>=19:
            previous=geometry(f-1)[0]
            gap=sat((1-a)*1.48)
            out+=stain(brightness(previous[...,:3])*gap*(.105 if which=='B' else .18),warm)
        out+=stain(halo*(.58 if f<16 else (.31 if which=='C' and f<26 else .79)),warm)
        return ink+(out-ink)*tail,f

    return SimpleNamespace(
        T=T,
        ink=ink,
        black=black,
        one=one,
        warm=warm,
        lemon=lemon,
        oxide=oxide,
        cold=cold,
        luma=luma,
        Y=Y,
        X=X,
        smooth=smooth,
        ease=ease,
        sat=sat,
        brightness=brightness,
        load_image=load_image,
        fit=fit,
        soft=soft,
        star=star,
        over=over,
        stain=stain,
        spark_noise=spark_noise,
        cuts=cuts,
        ring=ring,
        descent=descent,
        cool=cool,
        blast=blast,
        rendered=rendered,
        device=device)
