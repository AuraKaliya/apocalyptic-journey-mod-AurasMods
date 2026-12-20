"""Compare regular H3 samples on the approved clock. Keep inputs and receipts outside the product."""
import argparse
from pathlib import Path
import re
import subprocess
import sys

import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parent))
from Acting import HOME, ROOT, FF, acquire, check, digest, media, read, save, selection
from H3Studio import STUDIO, candidate_plans
from Quality import action_cleared, blank

SCRIPT=Path(__file__).resolve()
N=48
W,H=1024,576
NAMES=("Amilia","Prayer")


def folder(label):
    check(re.fullmatch("[A-Za-z0-9_-]{1,40}",label),"Unexpected take label")
    base=STUDIO/"Candidates"
    path=(base/label).resolve(strict=True)
    check(path.parent==base.resolve(),"Expected the candidate folder")
    return path


def selected(name,label):
    check(name in NAMES,"Expected a skill")
    base=folder(label)
    clip=base/(name+"-Action.mp4")
    record=read(base/(name+".cut.json"))
    assessment=read(base/(name+".review.json"))
    check(record["sha256"]==digest(clip) and record["edit"]==read(SCRIPT.with_name("Performance.json"))[name]
          and assessment["board"]==record["board"] and assessment["cut"]==digest(base/(name+".cut.json"))
          and action_cleared(assessment["raw"],record["sha256"]),"Review the clean cut before restoring it")
    check(all(digest(base/(key+".mp4"))==sha for key,sha in record["inputs"].items()),"Changed source")
    return clip


def cut(name,label):
    base=folder(label)
    spec=read(SCRIPT.with_name("Performance.json"))[name]
    takes=read(SCRIPT.with_name("ShortTakes.json"))
    order=selection(name,spec["cuts"],N,takes)
    frames,hashes={},{}
    for job,(canvas,graph) in candidate_plans(None,list(dict.fromkeys(k[1] for k,i in order))).items():
        video=base/(job+".mp4")
        receipt=read(base/(job+".json"))
        history=read(base/(job+".history.json"))
        original=history["outputs"]["18"]["images"][0]
        check(history["status"]["status_str"]=="success" and history["prompt"][2]==graph==read(base/(job+".request.json"))
              and history["prompt"][3]["extra_pnginfo"]["workflow"]==canvas==read(base/(job+".workflow.json"))
              and original["subfolder"]=="Review" and original["filename"]==receipt["file"]==Path(receipt["file"]).name
              and receipt["sha256"]==digest(video)==digest(HOME/"output/Review"/receipt["file"])
              and graph["11"]["inputs"]["steps"]==24 and "2" not in graph,"Check the regular sample "+job)
        hashes[job]=digest(video)
        data=subprocess.check_output(FF+["-i",str(video),"-an","-pix_fmt","yuv420p","-f","rawvideo","-"])
        frames[job]=np.frombuffer(data,np.uint8).reshape(takes[job]["frames"],W*H*3//2)
    target=base/(name+"-Action.mp4")
    check(not target.exists(),"Use a fresh candidate label")
    subprocess.run(FF+["-f","rawvideo","-pix_fmt","yuv420p","-video_size","1024x576","-framerate","24",
                       "-i","-","-an","-c:v","libx264","-g","12","-crf","12","-movflags","+faststart",str(target)],
                   input=np.stack([frames[k[1]][f] for k,f in order]).tobytes(),check=True)
    result=media(target,W,H,N,24,False)
    board=read(STUDIO.parent.parent/f"Performance/{name}.json")["artwork"]
    record=base/(name+".cut.json")
    save(record,dict(result,inputs=hashes,edit=spec,board=board))
    template=blank(board)
    template["raw"]["sha256"]=result["sha256"]
    template["cut"]=digest(record)
    save(base/(name+".blank.json"),template)
    print(name,result,flush=True)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--label",required=True)
    args=parser.parse_args()
    with acquire():
        for name in NAMES:
            cut(name,args.label)
