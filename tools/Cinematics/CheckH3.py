"""Validate the artist-facing H3 graphs and actual local preview media, no live service required."""
import json
import subprocess
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from H3Assets import HOME, ROOT, REPORT, WORKFLOWS, acquire, digest, verified
from H3Workflows import FFMPEG, SHOTS, make, save

def read(path):
    return json.loads(path.read_text(encoding="utf-8"))

def check(test,reason):
    if not test:
        raise ValueError(reason)

def media(path,width,height,count,fps,stereo,isolated=False):
    probe=Path(FFMPEG).with_name('ffprobe.exe')
    info=json.loads(subprocess.check_output([probe,'-v','error','-count_frames','-of','json','-show_streams',str(path)]))
    video=next(s for s in info["streams"] if s["codec_type"]=="video")
    audio=[s for s in info["streams"] if s["codec_type"]=="audio"]
    check((video["width"],video["height"],int(video["nb_read_frames"]),video["avg_frame_rate"])==
          (width,height,count,f"{fps}/1"),"Wrong geometry/rate: "+str(path))
    if stereo:
        check(len(audio)==1 and audio[0]['channels']==2 and int(audio[0]['sample_rate'])==32000,
              "H3 stereo output missing")
        subprocess.run([FFMPEG,'-nostdin','-v','error','-xerror','-i',str(path),'-vn','-f','null','-'],check=True)
    else:
        check(not audio,"Review cut should be silent")
    raw=subprocess.check_output([FFMPEG,'-nostdin','-v','error','-xerror','-i',str(path),'-an','-vf',
        'scale=96:54,format=gray','-f','rawvideo','-'])
    n=96*54
    images=[raw[i:i+n] for i in range(0,len(raw),n)]
    # Foreground-only fragments disperse off a black canvas. Check individual glints there.
    if isolated:
        check(all(max(im)>88 for im in images) and sum(images[-1])<sum(images[0])/4,"Missing or stuck fragments")
    else:
        check(all(6<sum(im)/n<240 for im in images),"Blank composite")
    check(len(images)==count and len(set(images))>count/2,"Frozen or incomplete frames")
    change=sum(sum(abs(l-r) for l,r in zip(x,y)) for x,y in zip(images,images[1:]))/(len(images)-1)/n
    return dict(sha256=digest(path),frames=count,width=width,height=height,fps=fps,stereo=stereo,
                meanLumaChange=round(change,3))

def run():
    weights=verified()
    child="import sys;sys.path.insert(0,'tools/Cinematics');from H3Assets import acquire;guard=acquire()"
    retry=subprocess.run([sys.executable,'-I','-B','-c',child],cwd=ROOT,capture_output=True)
    check(retry.returncode and b"active H3 session" in retry.stderr,"Missing workspace lock")
    files=read(HOME/'Presets.json')
    check(set(files)==set(SHOTS),"Missing editor presets")
    check(len(read(REPORT/'Nodes.json'))==18,"Native nodes not verified")
    results={}
    for name in SHOTS:
        ui,api=make(name)
        check(ui==read(WORKFLOWS/files[name]),"Preset changed: "+name)
        check(api==read(HOME/(name+".api.json"))==read(REPORT/(name+".request.json")),"Recipe drift")
        actual=read(REPORT/(name+".frontend.json"))
        for k,node in api.items():
            check(actual[k]['class_type']==node['class_type'] and all(actual[k]['inputs'][field]==v
                  for field,v in node['inputs'].items()),"Lost editor field: "+k)
        results[name]=media(REPORT/(name+'.mp4'),512,288,56,24,True)
    detail=REPORT/"Detail"
    check(make("Amilia",1024,576,73)[1]==read(detail/"Amilia.request.json"),"Detail recipe drift")
    results["detail"]=media(detail/"Amilia.mp4",1024,576,73,24,True)
    check(results['detail']['sha256']==read(detail/'Track.json')['sha256'],"Check the changed prism motion")
    results["composite"]=media(ROOT/"build/gui/SkillCinematics/AmiliaH3.mp4",1280,720,72,30,False)
    results["motionReference"]=media(HOME/'input'/read(HOME/'Sources.json')['CrownMotion.mp4'],512,288,48,24,False,isolated=True)
    report={"weights":len(weights),"bytes":sum(r['bytes'] for r in weights.values()),"shots":results}
    save(REPORT/'Checks.json',report)
    print("Weights",len(weights),"bytes",report["bytes"],"workflows",len(files),"motion assets",len(results))
    print({k:v["meanLumaChange"] for k,v in results.items()})

if __name__=="__main__":
    with acquire():
        run()
