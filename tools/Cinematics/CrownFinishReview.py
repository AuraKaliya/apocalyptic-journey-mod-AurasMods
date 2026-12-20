"""Index one film, using the same silent picture for playback and seeking."""
import hashlib
import json
import os
from pathlib import Path


ROOT=Path(__file__).resolve().parents[2]
TOOLS=Path(__file__).resolve().parent
SRC=ROOT/'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Finish'
LOG=ROOT/'build/reports/SkillCinematics/CrownFinish'
LAB=ROOT/'build/Cinematics/CrownFinish'
GUI=ROOT/'build/gui/SkillCinematics/CrownFinish'

FF=os.environ.get('FFMPEG','ffmpeg')

def read(p):return json.loads(p.read_text('utf-8-sig'))
def digest(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def record(f,data):f.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n','utf8')
def match(p,sha):
    if digest(p)!=sha:raise ValueError('Stale '+str(p))
P=read(SRC/'Performance.json')

def verify():
    assert P['phase']=='D4' and P['purpose']=='singleFilmReview' and P['released'] is False
    assert (P['film'],P['scene'])==('Crown.mp4','Crown.blend')
    assert sorted(p.name for p in SRC.iterdir())==sorted([P['scene'],'Performance.json'])
    assert not set(P)&{'branch','modes','variants','stems','poster','fallbacks'}
    assert (P['width'],P['height'],P['fps'],P['frames'])==(1920,1080,48,96)
    assert (P['contact'],P['release'],P['burst'])==(13,25,27)
    assert sorted(set(P['beats']))==P['beats'] and len(P['titles'])==len(P['beats'])
    assert all(0<=f<P['frames'] for f in P['beats'])
    shot=read(SRC.parent/'Shot.json')
    assert all(P[k]==shot[k] for k in ('slot','definition','subject'))
    assert P['receipt']==shot['input']['receipt']=='PlayId+EffectCompleted'
    match(SRC/P['scene'],P['sha256'])
    match(SRC.parent/'Motion/Collapse.blend',P['source'])

def main():
    verify()
    take=read(LOG/'Film.json')
    for file,sha in take['tools'].items():match(TOOLS/file,sha)
    match(SRC/'Performance.json',take['plan'])
    match(GUI/P['film'],take['movie'])
    template=TOOLS/'CrownFinish.html'
    content=template.read_text('utf8')
    model={k:P[k] for k in ('film','beats','titles','frames','fps','contact')}
    assert content.count('/*MODEL*/')==1
    (GUI/'index.html').write_text(content.replace('/*MODEL*/',json.dumps(model,ensure_ascii=False).replace('<','\\u003c')),'utf8')
    record(LOG/'Site.json',dict(builder=digest(Path(__file__)),template=digest(template),page=digest(GUI/'index.html'),
           plan=take['plan'],movie=take['movie']))
    print(GUI/'index.html')
if __name__=='__main__':main()
