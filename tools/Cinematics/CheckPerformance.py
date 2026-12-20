"""Check the exported short screenings and their source receipts. Art review remains independent."""
from pathlib import Path
import subprocess
import sys

import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parent))
from Performance import LOG, OUT, SCRIPT, N, W, H, FF, VERSO, read, digest, media, check, save, keyframes
from Acting import SHOTS, acquire, selection, source_frames


def pixels(tag):
    data=subprocess.check_output(FF+["-i",str(OUT/(tag+".mp4")),"-an","-pix_fmt","rgb24","-f","rawvideo","-"])
    return np.frombuffer(data,np.uint8).reshape(N,H,W,3)


def crown(record):
    rows=record["track"]
    check([row["frame"] for row in rows if row["invert"]]==[11,12],"Unexpected inversion timing")
    check([row["frame"] for row in rows if row["contact"]]==[8],"Unexpected contact")
    action=pixels("Crown-Action")
    offsets=[float(np.abs(action[i].astype(np.int16)-action[8]).mean()) for i in range(8,16)]
    check(max(offsets[:3])<2 and max(offsets[4:6])<9 and offsets[6]>12,
          "Check contact hold, core and band separation")
    full=pixels("Crown")
    def cool(a):
        return int((a[11,:,:,2].astype(np.int16)-a[11,:,:,0]>40).sum())
    count=cool(full)
    check(W*H*.06<count<W*H*.2 and cool(action)<150,"Missing, full-screen or persistent inverse")
    check(full[9,488:525,50:467].mean()>action[9,488:525,50:467].mean()+12,"Missing shock wave")
    check(full[16].mean()>action[16].mean()+8 and full[47].mean()<full[0].mean()*.18,
          "Check peak and release")
    return dict(inverseFraction=round(count/(W*H),4),deltaFromContact=[round(n,2) for n in offsets])


def fan(record):
    check(record["verso"]==digest(VERSO),"Different decorative tile")
    data=record["track"]
    check(all(r["count"]==0 for r in data[:14]) and
          all(r["count"]==5 and r["highlighted"]==1 for r in data[29:]),"Selection is unclear")
    settled=[p for r in data[28:] for p in r["cards"]]
    left=min(p["bounds"][0] for p in settled)
    lower=max(p["bounds"][3] for p in settled if p["i"]==2)
    check(left>=38 and lower<285,"Keep cards clear of the wrist and viewport edges")
    original=pixels("Amilia-Action")
    clip=pixels("Amilia")
    check(np.abs(clip[38,94:254,178:319].astype(np.int16)-original[38,94:254,178:319]).mean()>24,
          "Missing central card")
    return dict(minLeft=left,maxRightCardBottom=lower)


def run():
    specs=read(SCRIPT.with_suffix(".json"))
    takes=read(SCRIPT.with_name("ShortTakes.json"))
    boards={b["id"]:b for b in read(LOG.parent/"Direction/Boards.json")}
    browser=read(LOG/"Browser.json")
    jobs=browser["samples"]
    check(not browser["issues"] and len(jobs)==12 and browser["inputs"]["page"]==digest(OUT/"index.html")
          and browser["inputs"]["list"]==digest(LOG/"Shots.json"),"Recheck the current gallery")
    shots=read(LOG/"Shots.json")
    check([s["id"] for s in shots]==list(SHOTS),"Unexpected films")
    for invalid in [["Trial","PrayerBloom",[[0,47]]],["Trial","AmiliaEase",[[0,45],45,46]]]:
        try:
            selection("Amilia",[invalid],48,takes)
        except ValueError:
            continue
        raise AssertionError("Accepted a different subject or repeated time")
    results={}
    for shot in shots:
        name=shot["id"]
        entry=read(LOG/(name+".json"))
        check(entry["edit"]==specs[name] and entry["poses"]==keyframes(name,specs[name])
              and entry["script"]==digest(SCRIPT) and entry["effects"]==digest(SCRIPT.with_suffix(".cjs"))
              and entry["artwork"]==boards[name]["revisionKey"] and entry["status"]=="review"
              and entry["durationMs"]==2000 and all(shot[k]==entry[k] for k in shot),"Stale screening")
        _,_,_,receipts=source_frames(boards[name],specs[name],N,takes)
        check(receipts==entry["sources"][:len(receipts)],"Motion source changed")
        check(set(shot["variants"])=={"Final","Action"},
              "Missing or unapproved pass")
        for label,meta in shot["variants"].items():
            tag=name+("" if label=="Final" else "-"+label)
            data=media(OUT/(tag+".mp4"),W,H,N,24,False,isolated=name=="Crown")
            check(data==meta and data["sha256"]==browser["inputs"]["videos"][tag],"Changed video "+tag)
        results[name]=dict(sources=len(receipts),frames=N,sha256=entry["sha256"])
        if name=="Crown":
            results[name].update(crown(entry))
        if name=="Amilia":
            results[name].update(fan(entry))
    save(LOG/"Checks.json",dict(status="review",release=False,screens=results))
    print("3 screens, 6 streams, 144 performance frames, local review only")


if __name__=="__main__":
    with acquire():
        run()
