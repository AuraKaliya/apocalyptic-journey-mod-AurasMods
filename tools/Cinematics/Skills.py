"""Render only the two reviewed character performances. Never registers or ships game media."""
import argparse
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parent))
from Acting import ROOT, HOME, REPORT, check, digest, acquire, media, read, save
from H3Studio import restore, reviewed_skill
from Performance import OUT as PRIOR, convert

SCRIPT=Path(__file__).resolve()
OUT=PRIOR.with_name("Skills")
LOG=REPORT.parent/"Skills"
CHARACTERS=("Amilia","Prayer")
W,H,N=1536,864,48


def inputs(name,label):
    check(re.fullmatch("[A-Za-z0-9_-]{1,40}",label) and name in CHARACTERS,"Invalid restoration choice")
    plate,previous=reviewed_skill(name)
    base=REPORT/"Studio/Restores"
    folder=(base/label).resolve(strict=True)
    check(folder.parent==base.resolve(),"Invalid take location")
    result=read(folder/(name+".json"))
    video=folder/(name+".mp4")
    request=read(folder/(name+".request.json"))
    history=read(folder/(name+".history.json"))
    copy=request["1"]["inputs"]["file"]
    original=history["outputs"]["18"]["images"][0]
    def local(root,filename):
        check(Path(filename).name==filename and filename.endswith(".mp4"),"Unexpected file name")
        path=(root/filename).resolve(strict=True)
        check(path.parent==root.resolve(),"Unexpected media folder")
        return path
    check(digest(local(HOME/"input",copy))==result["source"]==digest(plate),"Wrong clean source")
    canvas,job=restore(name+"-Skill",copy,chunked=True)
    check(history["status"]["status_str"]=="success" and history["prompt"][2]==request==job
          and read(folder/(name+".workflow.json"))==canvas and result["name"]==name
          and history["prompt"][3]["extra_pnginfo"]["workflow"]==canvas
          and result["route"]=="SeedVR2" and result["file"]==original["filename"] and original["subfolder"]=="Review"
          and original["type"]=="output" and video.resolve().parent==folder
          and digest(video)==result["sha256"]==digest(local(HOME/"output/Review",result["file"])),"Unverified restoration")
    return plate,video,previous


def export(name,label,work,gallery,reports):
    cue=read(SCRIPT.with_suffix(".json"))[name]
    plate,detail,previous=inputs(name,label)
    media(detail,W,H,N,24,False)
    save(work/"Cue.json",cue)
    for key,video in [("Plate",plate),("Detail",detail)]:
        target=work/(key+".rgba")
        convert(["-i",video,"-an","-vf",f"scale={W}:{H}:flags=lanczos,format=rgba","-f","rawvideo",target])
        check(target.stat().st_size==W*H*4*N,"Missing video frames")
    subprocess.run(["node",str(SCRIPT.with_suffix(".cjs")),name,str(work)],check=True,cwd=ROOT)
    track=read(work/"Track.json")
    check([item["frame"] for item in track]==list(range(N)),"Incorrect effect timing")
    variants={}
    for mode in ("Action","Final","Soft"):
        tag=name+("" if mode=="Final" else "-"+mode)
        stream=work/(mode+".rgba")
        check(stream.stat().st_size==W*H*4*N,"Incomplete composite")
        target=gallery/(tag+".mp4")
        convert(["-f","rawvideo","-pixel_format","rgba","-video_size",f"{W}x{H}","-framerate",24,"-i",stream,
                 "-an","-c:v","libx264","-pix_fmt","yuv420p","-preset","medium","-g",12,"-crf",12,
                 "-movflags","+faststart",target])
        variants[mode]=media(target,W,H,N,24,False)
        frames=reports/tag
        frames.mkdir()
        convert(["-i",target,"-start_number",0,"-q:v",1,frames/"%03d.jpg"])
        if mode=="Final":
            for beat in previous["poses"]:
                (gallery/(name+"-"+beat["id"]+".jpg")).write_bytes((frames/f'{beat["time"]:03d}.jpg').read_bytes())
    entry=dict(id=name,poses=previous["poses"],variants=variants,**{k:cue[k] for k in ("role","title","story","reduced")})
    save(reports/(name+".json"),dict(entry,artwork=previous["artwork"],plate=digest(plate),detail=digest(detail),
         previous=previous["sha256"],label=label,cue=cue,track=track,verso=previous["verso"],
         script=digest(SCRIPT),renderer=digest(SCRIPT.with_suffix(".cjs"))))
    print(name,variants["Final"],flush=True)
    return entry


def page_text(shots):
    template=SCRIPT.with_suffix(".html").read_text(encoding="utf8")
    return template.replace("/*SHOTS*/",json.dumps(shots,ensure_ascii=False).replace("<","\\u003c"))


def build(labels):
    with acquire(),tempfile.TemporaryDirectory(dir=HOME,prefix="Skills-") as stage:
        work=Path(stage)
        gallery,reports=work/"gallery",work/"reports"
        gallery.mkdir()
        reports.mkdir()
        shots=[]
        for name in CHARACTERS:
            folder=work/name
            folder.mkdir()
            shots.append(export(name,labels[name],folder,gallery,reports))
        save(reports/"Shots.json",shots)
        page=work/"index.html"
        page.write_text(page_text(shots),encoding="utf8")
        for src,dest in ((reports,LOG),(gallery,OUT)):
            for item in src.rglob("*"):
                if item.is_file():
                    target=dest/item.relative_to(src)
                    target.parent.mkdir(parents=True,exist_ok=True)
                    item.replace(target)
        page.replace(OUT/"index.html")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--label",required=True)
    for name in CHARACTERS:
        parser.add_argument("--"+name.lower(),help="Override the restoration label for "+name)
    args=parser.parse_args()
    build({name:getattr(args,name.lower()) or args.label for name in CHARACTERS})
