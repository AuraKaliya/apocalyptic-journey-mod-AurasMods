"""Verify the single decoded film and the physical causes of its visible action."""
from pathlib import Path
from argparse import ArgumentParser
from fractions import Fraction
import json
import os
import subprocess
import sys
import numpy as np
from scipy.spatial.transform import Rotation

sys.path.insert(0,str(Path(__file__).resolve().parent))
from CrownFinishReview import P,ROOT,GUI,LAB,TOOLS,SRC,LOG,FF,verify,read,record,match

def geometry(take):
    tips=[]
    crest=[]
    angles=[]
    limits=[]
    for f,sha in enumerate(take['frames']):
        file=LAB/'Geometry'/('%03d.png'%f)
        n=read(file.with_suffix('.json'))
        assert n['source']==P['sha256'] and n['sha256']==sha and n['frame']==f
        match(file,sha)
        assert n['samples']==12 and n['fps']==48
        body={o['name']:o for o in n['pieces'] if o['section']!='flyby'}
        assert len(body)==23
        if f<=25:
            assert n['grains']==0
            limits.extend([o['bounds'] for o in body.values()])
        if f==31:assert n['grains']==283
        high,low=[body['Heart • '+part] for part in ('high','low')]
        tips.append(low['lowest'][1])
        crest.append(body['Crest • sun spear']['apex'])
        # Blender applies local Euler XYZ as Rz @ Ry @ Rx for column vectors.
        q,r=[Rotation.from_euler('xyz',o['angle']) for o in (high,low)]
        angles.append(float(np.degrees((q.inv()*r).magnitude())))
    assert len(tips)==96 and min(angles)>=0
    # The tip stops, the crest falls in projection while advancing in depth.
    assert .46<tips[0]<.52 and .75<tips[13]<.80
    assert max(tips[13:26])-min(tips[13:26])<.035
    assert crest[25][1]-crest[13][1]>.23 and crest[13][2]-crest[25][2]>370
    assert np.min(limits)>0 and np.max(limits)<1
    assert max(angles[:53])<.01 and 5<angles[67]<11
    return dict(tipAtContact=tips[13],tipRange=[min(tips[13:26]),max(tips[13:26])],
                crestAtContact=crest[13],crestAtFracture=crest[25],relativeDegrees=angles[67])

def decode(file,*args):
    return subprocess.check_output([FF,'-v','error','-xerror','-nostdin','-threads','4','-i',str(file),*args,'-'])

def media(take):
    file=GUI/P['film']
    match(file,take['movie'])
    data=json.loads(subprocess.check_output([os.environ.get('FFPROBE','ffprobe'),'-v','error',
         '-show_streams','-show_packets','-show_entries','packet=stream_index,pts_time,size:stream','-of','json',str(file)]))
    v,=data['streams']
    assert v['codec_type']=='video' and float(v['duration'])==2 and float(v['start_time'])==0
    assert (v['codec_name'],v['color_space'],v['pix_fmt'])==('h264','bt709','yuv420p')
    assert v['color_primaries']==v['color_transfer']=='bt709'
    assert (v['width'],v['height'],Fraction(v['avg_frame_rate']),int(v['nb_frames']))==(1920,1080,48,96)
    packets=sorted((float(x['pts_time']),int(x['size'])) for x in data['packets'] if x['stream_index']==v['index'])
    assert len(packets)==96 and all(abs(n/48-pts)<1.e-6 for n,(pts,_) in enumerate(packets))
    peak=max(sum(size for _,size in packets[i:i+24]) for i in range(73))*16/1.e6
    image=np.frombuffer(decode(file,'-map','0:v','-vf','scale=480:270:flags=area','-pix_fmt','rgb24','-f','rawvideo'),
                        'uint8').reshape(96,270,480,3)
    rgb=image.astype('int16')
    red,green,blue=[rgb[...,i] for i in range(3)]
    cold=(blue-red>35).mean((1,2))
    assert np.flatnonzero(cold>.03).tolist()==[23,24]
    assert np.all(((red[36:61]>150)&(red[36:61]-green[36:61]>85)).mean((1,2))>.003)
    y=.2126*red+.7152*green+.0722*blue
    # A short peak at the contact is permitted. The outline must not disappear.
    # Measure limited-range Y' directly at native resolution. Code 230 is
    # close to reference white (235). RGB code 230 has different semantics.
    landing=np.frombuffer(decode(file,'-map','0:v','-vf','crop=480:360:720:600,extractplanes=y',
                                 '-f','rawvideo'),'uint8').reshape(96,360,480)
    area=(landing>=230).mean((1,2))
    assert .05<area[27]<.28 and max(area[[25,26,28,29,30]])<.1
    assert area[27]>2*max(area[26],area[28])
    assert y[-1].mean()<12 and y[27].mean()>y[14].mean()
    return dict(bytes=file.stat().st_size,averageMbps=int(v['bit_rate'])/1.e6,halfSecondMbps=peak,
       audioTracks=0,frames=len(image),
       contactLimitedY230={f:float(area[f]) for f in range(25,31)})

def packages(movie):
    relative='Resources/Media/Scenes/BlazingCrown.mp4'
    match(ROOT/'src/resource/Terrias'/relative,movie)
    versions={}
    cores=set()
    for name in ('Terrias','AuraTools'):
        folder=ROOT/'dist'/name
        package=read(folder/'CorePackage.json')
        assert package['productId']==name
        versions[name]=package['productVersion']
        core,=[item for item in package['files'] if item['path']=='Runtime/Aura.Core.dll']
        match(folder/core['path'],core['sha256'])
        cores.add((package['coreVersion'],core['sha256']))
        expected=[relative] if name=='Terrias' else []
        entries=[item for item in package['files'] if item['path'].lower().startswith(relative[:-4].lower())
                 or item['sha256']==movie]
        assert [item['path'] for item in entries]==expected,entries
        found=[p.relative_to(folder).as_posix() for p in folder.rglob('BlazingCrown*') if p.is_file()]
        assert found==expected,found
        if expected:
            assert entries[0]['sha256']==movie and entries[0]['role']=='resource'
            match(folder/relative,movie)
    (version,core),=cores
    return dict(versions=versions,coreVersion=version,coreSha256=core,resource=relative,sha256=movie)

def main():
    if not __debug__:raise SystemExit('Enable assertions')
    parser=ArgumentParser()
    parser.add_argument('--package',action='store_true',help='Also verify both local release directories')
    args=parser.parse_args()
    verify()
    assert set(p.name for p in GUI.iterdir())=={P['film'],'index.html'}
    take=read(LOG/'Film.json')
    site=read(LOG/'Site.json')
    for tool,sha in take['tools'].items():match(TOOLS/tool,sha)
    match(TOOLS/'CrownFinish.html',site['template'])
    match(TOOLS/'CrownFinishReview.py',site['builder'])
    match(GUI/'index.html',site['page'])
    match(SRC/'Performance.json',take['plan'])
    assert site['movie']==take['movie'] and site['plan']==take['plan']
    assert 'branch' not in read(SRC.parent/'Shot.json')
    report=dict(movie=take['movie'],page=site['page'],geometry=geometry(take),media=media(take))
    if args.package:
        report['packages']=packages(take['movie'])
        print('Verified packages',report['packages'])
    record(LOG/'Checks.json',report)
    print('Single film verified',report['media'])
if __name__=='__main__':main()
