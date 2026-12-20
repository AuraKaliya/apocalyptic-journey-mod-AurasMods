"""Verify independent evidence, every encoded frame and the actual timing of the contact cuts."""
from pathlib import Path
import json
import subprocess
from fractions import Fraction
import sys
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parent))
import CrownReview as stage

read,record,digest,matches=stage.read,stage.record,stage.digest,stage.matches
LOG,STUDIO,GUI=stage.LOG,stage.STUDIO,stage.GUI
TAKES,VIEWS=stage.TAKES,stage.VIEWS
def verify_contract(contract):
    assert contract['purpose']=='motionReview' and contract['stage']=='D3'
    assert contract['released'] is False and contract['audio'] is False
    assert contract['state']=='neutral' and contract['slot']=='CardScene'
    assert contract['id']==read(stage.ART/'Shot.json')['subject']
    assert set(contract['clips'])==set(['A','Raw','B','Body','C','Original'])
    for key,spec in contract['clips'].items():
        settings=(spec['fps'],spec['count'],spec['contact'])
        expected=(50,124,20) if key=='Original' else (48,96,13 if key in ('Raw','A') else 12)
        assert settings==expected and all(0<=p<spec['count'] for p in spec['beats'])
        assert spec['beats']==sorted(set(spec['beats']))

def verify_events(frames):
    assert len(frames)==96
    starts=[]
    for f,row in enumerate(frames):
        assert f==row['frame'] and row['fps']==48 and row['samples']==10
        assert row['source']==stage.PLAN['geometry']
        assert len(row['pieces'])==23
        assert len(set(x['name'] for x in row['pieces']))==23
        moving=[]
        for p in row['pieces']:
            assert 16<=p['release']<=19
            if f<=p['release']:
                assert p['travel']<.001 and np.max(np.abs(p['angle']))<1e-6
            else:
                assert p['travel']>.1
                moving.append(p['section'])
        if f==17:assert moving==['jewel','jewel']
        if f>=20:assert len(moving)==23
        if f<18:assert row['grains']==0
        if f>=22:assert row['grains']==283
        if f<=17:assert row['pieces'][0]['highest']>.02
        tip=next(x for x in row['pieces'] if x['name']=='Heart • low')['lowest']
        starts.append(tip)
    assert .31<starts[0][1]<.38 and .71<starts[12][1]<.73
    assert .75<starts[16][1]<.77 and .922<starts[21][1]<.963
    assert all(b[1]>a[1] for a,b in zip(starts[:12],starts[1:13]))
    return {f:starts[f] for f in [0,12,16,18,20,21,22]}

def check_sources(rows):
    for name in ('Original','A','Raw'):
        frames=rows[name]
        prior=[r['source'] for r in frames]
        assert set(prior)==set(range(1,38)) and prior==sorted(prior)
        delta=.12 if name=='Original' else 0
        for i,n in enumerate(prior):
            assert n==min(37,1+int(max(0,i/TAKES[name]['fps']-delta)/.054054))
        assert prior.index(6)==TAKES[name]['contact']
    for name in ['B','C','Body']:
        assert [r['source'] for r in rows[name]]==list(range(96))

def decoded(key,spec):
    file=GUI/(key+'.mp4')
    meta=json.loads(subprocess.check_output([stage.FP,'-v','error','-show_streams','-of','json',str(file)]))
    assert len(meta['streams'])==1
    v=meta['streams'][0]
    w,h=(2304,696 if key=='Pair' else 1392) if key in VIEWS else (1600,900)
    assert v['codec_name']=='h264' and v['pix_fmt']=='yuv420p'
    assert (v['width'],v['height'])==(w,h) and int(v['nb_frames'])==spec['count']
    assert Fraction(v['avg_frame_rate'])==spec['fps'] and v['color_space']=='bt709'
    duration=spec['count']/spec['fps']
    assert abs(float(v['duration'])-duration)<.00002
    ww,hh=(w//4,h//4) if key in VIEWS else (288,162)
    data=subprocess.check_output([stage.FF,'-v','error','-xerror','-nostdin','-threads','4','-i',str(file),
                 '-vf',f'scale={ww}:{hh}:flags=area','-pix_fmt','gray','-f','rawvideo','-'])
    a=np.frombuffer(data,dtype=np.uint8).reshape(spec['count'],hh,ww)
    return a,dict(size=[w,h],frames=len(a),fps=spec['fps'],seconds=round(duration,5),sha256=digest(file))

def check_schedule(track):
    for key,spec in VIEWS.items():
        items=track[key]
        assert len(items)==spec['count']
        for i,group in enumerate(items):
            assert list(group)==(stage.ORDER[2:] if key=='Pair' else stage.ORDER)
            for name,sample in group.items():
                single=TAKES[name]
                if key=='Aligned':
                    if i==19:assert sample==single['contact']
                    t=(i-19)/48+single['contact']/single['fps']
                else:t=i/48
                expected=min(single['count']-1,max(t*single['fps'],0))
                assert abs(sample-expected)<=.500001
                if i:assert sample>=items[i-1][name]
        for name in items[0]:
            assert items[0][name]==0 and items[-1][name]==TAKES[name]['count']-1

def check_clips(book,results):
    arrays={}
    count=0
    for key,spec in {**TAKES,**VIEWS}.items():
        a,results['clips'][key]=decoded(key,spec)
        count+=len(a)
        if key in TAKES:
            y=a.mean((1,2))
            lit=(a>170).mean((1,2))
            results['clips'][key].update(peakFrame=int(lit.argmax()),peakArea=round(float(lit.max())*100,3),
                                         meanLast=round(float(y[-1]),3),brightestFrame=int(y.argmax()))
            arrays[key]=a
            if key in ('B','C','Body'):
                # The small distant crown occupies little of the initial dark frame.
                # Check its luminous silhouette, not the mean of the background.
                assert np.min(lit[:57])>.0025 and np.min(np.ptp(a[:57],axis=(1,2)))>140
                diff=np.abs(np.diff(a[:67].astype('float32'),axis=0)).mean((1,2))
                assert np.min(diff)>.06
            if key in ('Original','A','B','C'):assert y[-1]<15
        else:
            err=[]
            for f,ids in enumerate(book[key]):
                for i,(name,index) in enumerate(ids.items()):
                    y=(i//2)*174+12
                    x=i%2*288
                    region=a[f,y:y+162,x:x+288]
                    err.append(np.abs(region.astype('int16')-arrays[name][index]).mean())
            assert max(err)<5,(key,max(err))
            results['clips'][key].update(panels=len(err),maxPanelError=round(float(max(err)),4))
    assert count==938
    results['decoded']=count
    delta=np.abs(arrays['C'].astype('float32')-arrays['B']).mean((1,2))
    assert np.max(delta[:12])<1.5 and np.min(delta[16:18])>22 and np.max(delta[18:27])>28
    results['difference']={'before':float(delta[:12].max()),'cold':float(delta[16:18].min()),'burst':float(delta[18:27].max())}

def negative(thing,func,changes):
    from copy import deepcopy
    for change in changes:
        copy=deepcopy(thing)
        change(copy)
        try:func(copy)
        except (AssertionError,ValueError):continue
        raise AssertionError('Accepted corrupt input')
    return len(changes)

def main():
    stage.receipt()
    verify_contract(stage.PLAN)
    for mod in ('AuraTools','Terrias'):
        for row in read(stage.ROOT/('src/Mods/'+mod+'/Package/Product.json'))['resources']:
            src=(stage.ROOT/row['source']).resolve()
            assert not src.is_relative_to(stage.ART) and not stage.ART.is_relative_to(src)
            assert not src.is_relative_to(GUI) and not src.is_relative_to(STUDIO)
    frames=[]
    for f in range(96):
        path=STUDIO/'Geometry'/('%03d.png'%f)
        meta=read(path.with_suffix('.json'))
        matches(path,meta['sha256'])
        frames.append(meta)
    result=dict(tip=verify_events(frames),clips={},source=stage.PLAN['geometry'])
    rows={name:read(LOG/(name+'.json'))['frames'] for name in TAKES}
    check_sources(rows)
    book=read(LOG/'Montage.json')
    assert book['inputs']==stage.receipt()
    matches(stage.TOOLS/'CrownReview.py',book['script'])
    check_schedule(book['track'])
    site=read(LOG/'Site.json')
    matches(LOG/'Montage.json',site['montage'])
    for name,sha in site['video'].items():matches(GUI/(name+'.mp4'),sha)
    for name,sha in book['stills'].items():matches(GUI/name,sha)
    matches(GUI/'index.html',site['page'])
    matches(stage.TOOLS/'CrownMotion.html',site['template'])
    check_clips(book['track'],result)
    bad=negative(stage.PLAN,verify_contract,[lambda p:p.update(released=True),lambda p:p.update(state='recoil'),
        lambda p:p.update(audio=True),lambda p:p['clips']['A'].update(fps=96,count=192),
        lambda p:p['clips']['B'].update(contact=11),lambda p:p.update(slot='SkillScene')])
    bad+=negative(frames,verify_events,[lambda f:f[5]['pieces'][1].update(travel=1),lambda f:f[16].update(grains=1),
        lambda f:f[11]['pieces'][0].update(highest=-.1),lambda f:f[2].update(source='old')])
    bad+=negative(rows,check_sources,[lambda r:r['A'][13].update(source=5),lambda r:r['Original'][20].update(source=4),
        lambda r:r['C'][17].update(source=18)])
    bad+=negative(book['track'],check_schedule,[lambda r:r['Aligned'][19].update(A=12),lambda r:r['Pair'][54].update(B=53),
        lambda r:r['Start'][0].update(Original=4)])
    result['rejections']=bad
    record(LOG/'Checks.json',result)
    print('Validated',len(frames),'geometry renders,',result['decoded'],'decoded frames and',bad,'invalid inputs.')

if __name__=='__main__':main()
