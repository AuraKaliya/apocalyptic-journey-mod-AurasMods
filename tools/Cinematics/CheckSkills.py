"""Offline verification for character restoration, decoded composites, framing and independent reviews."""
import argparse
import itertools
from pathlib import Path
import subprocess
import sys

import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parent))
from Skills import CHARACTERS, OUT, LOG, PRIOR, SCRIPT, H, W, N, acquire, check, digest, inputs, media, page_text, read, save
from Acting import FF
from Quality import RULES, assess, blank


def luma(path):
    # Measure each decoded frame in the cue sheet's coordinates, independently of the renderer.
    raw=subprocess.check_output(FF+["-i",str(path),"-an","-vf","scale=1024:576:flags=area,format=gray","-f","rawvideo","-"])
    return np.frombuffer(raw,np.uint8).reshape(N,576,1024)


def difference(a,b):
    return np.abs(a.astype(np.int16)-b)


def alignment(name,source,frames):
    clean=frames["Action"]
    error=difference(clean,source).mean(axis=(1,2))
    check(error.max()<10,"Drift between the accepted plate and the restored shot")
    # These areas include fabric and hair motion, outside any light or cards.
    safe=np.s_[:,45:535,780:980] if name=="Amilia" else np.s_[:,72:516,126:362]
    deviations={}
    for mode in ("Final","Soft"):
        peak=difference(frames[mode][safe],clean[safe]).mean(axis=(1,2)).max()
        check(peak<2,"The effect pass moved or rescaled the action")
        deviations[mode]=round(float(peak),3)
    return dict(peakPlateDifference=round(float(error.max()),3),peakUnlitDifference=deviations)


def fan(track,frames):
    for mode,cut in [("Final","full"),("Soft","soft")]:
        change=difference(frames[mode],frames["Action"])
        for f,entry in enumerate(track):
            cards=entry[cut]["cards"]
            check(len(cards)==min(5,max(0,f-13)) and len({c["i"] for c in cards})==len(cards)
                  and [c["i"] for c in cards if c["selected"]]==([0] if f>=29 else []),"Wrong selection or timing")
            if f>=28:
                check(all(38<=c["bounds"][0] and c["bounds"][3]<285 for c in cards),"Wrist or edge collision")
                check(change[f,98:245,190:309].mean()>18,"Missing selected back")
            if mode=="Final" and 14<=f<=23:
                x,y=map(round,entry[cut]["origin"])
                check(change[f,y-8:y+9,x-8:x+9].mean()>12,"Missing prism emission")
        if mode=="Soft":
            check(change[14,181:240,72:126].mean()<6,"Shadow visible before card texture")
    return dict(firstBack=14,selection=29,holdFrames=N-29,
                leftMargin=round(min(c["bounds"][0] for row in track[28:] for c in row["full"]["cards"])*W/1024,1))


def star(track,frames):
    errors=[]
    for f,row in enumerate(track):
        full,soft=row["full"],row["soft"]
        check(full["origin"]==soft["origin"] and soft["power"]<=full["power"],"Unmatched reflected light")
        if f<18:
            continue
        x,y=map(round,full["origin"])
        # The horizontal ray is brighter than its surroundings, even though the core changes width.
        ridge=frames["Action"][f,y-11:y+12,x-12:x+13].mean(axis=1)
        errors.append(abs(int(ridge.argmax())-11))
        check(ridge.max()>195,"Missing star")
    check(max(errors)<=4,"Reflection drifted from the photographed star")
    delta=difference(frames["Final"],frames["Action"])[30:,219:393,492:678]
    reduced=difference(frames["Soft"],frames["Action"])[30:,219:393,492:678]
    check(delta.mean()>reduced.mean()+.5,"Missing distinction between light passes")
    return dict(starFrames=len(errors),maxVerticalError=max(errors),endY=track[-1]["full"]["origin"][1])


def run(review):
    shots=read(LOG/"Shots.json")
    browser=read(LOG/"Browser.json")
    expected=set(itertools.product(CHARACTERS,("Action","Soft","Final"),RULES["windows"]))
    check(not browser["issues"] and browser["list"]==digest(LOG/"Shots.json") and browser["page"]==digest(OUT/"index.html")
          and len(browser["views"])==len(expected) and {(v["id"],v["mode"],v["ratio"]) for v in browser["views"]}==expected
          and all(digest(LOG/v["file"])==v["sha256"] for v in browser["views"]),"Recheck all player sizes")
    check([s["id"] for s in shots]==list(CHARACTERS) and (OUT/"index.html").read_text(encoding="utf8")==page_text(shots),
          "Wrong gallery or template")
    results={}
    for shot in shots:
        name=shot["id"]
        entry=read(LOG/(name+".json"))
        plate,detail,previous=inputs(name,entry["label"])
        check(entry["plate"]==digest(plate) and entry["detail"]==digest(detail)
              and all(entry[key]==previous[key] for key in ("verso","artwork","poses"))
              and entry["previous"]==previous["sha256"] and entry["cue"]==read(SCRIPT.with_suffix(".json"))[name]
              and entry["script"]==digest(SCRIPT) and entry["renderer"]==digest(SCRIPT.with_suffix(".cjs"))
              and all(entry[k]==v for k,v in shot.items()),"Stale composition "+name)
        for path in (plate,PRIOR/(name+".mp4")):
            check(browser["videos"]["Performance/"+path.name]==digest(path),"Old video changed")
        frames={}
        for mode in ("Action","Soft","Final"):
            tag=name+("" if mode=="Final" else "-"+mode)
            path=OUT/(tag+".mp4")
            result=media(path,W,H,N,24,False)
            check(result==entry["variants"][mode] and result["sha256"]==browser["videos"]["Skills/"+path.name],
                  "Video differs from screening "+tag)
            frames[mode]=luma(path)
        track=entry["track"]
        check([v["frame"] for v in track]==list(range(N)),"Timing mismatch")
        for p in entry["poses"]:
            check(digest(OUT/(name+"-"+p["id"]+".jpg"))==digest(LOG/name/f'{p["time"]:03d}.jpg'),"Stale thumbnail")
        stats=alignment(name,luma(plate),frames)
        stats.update((fan if name=="Amilia" else star)(track,frames))
        hashes={k:v["sha256"] for k,v in entry["variants"].items()}
        stats["videos"]=hashes
        record=blank(entry["artwork"])
        record["raw"]["sha256"]=hashes["Action"]
        record["final"]["sha256"]=hashes["Final"]
        record.update(soft=hashes["Soft"],page=browser["page"],edit=digest(LOG/(name+".json")))
        save(LOG/(name+".blank.json"),record)
        if review:
            actual=read(LOG/(name+".review.json"))
            status=assess(actual,entry["artwork"],hashes["Action"],hashes["Final"])
            check(status=="待开发者确认" and all(actual[k]==record[k] for k in ("soft","page","edit")),
                  "Missing or stale independent review for "+name+" / "+status)
            stats.update(status=status,score=sum(actual["final"]["scores"].values()))
        print(name,stats,flush=True)
        results[name]=stats
    save(LOG/"Checks.json",dict(release=False,game=False,reviewed=review,frames=6*N,windows=len(expected),shots=results))


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--review",action="store_true")
    args=parser.parse_args()
    with acquire():
        run(args.review)
