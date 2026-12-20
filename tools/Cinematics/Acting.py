"""Cut H3 performances on their original pixel frames. No audio, overlays or synthetic in-betweens."""
import argparse
import json
import re
import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from CheckH3 import check, media, read
from H3Assets import ROOT, HOME, REPORT, acquire, digest
from H3Workflows import FFMPEG, save

SOURCE = REPORT / "Studio/Drafts"
REPORTS = REPORT.parent / "Acting"
GALLERY = ROOT / "build/gui/SkillCinematics/Acting"
SHOTS = ("Amilia", "Crown", "Prayer")
FF = [FFMPEG, "-nostdin", "-v", "error", "-xerror", "-y"]


def selection(name, parts, count, takes=None):
    order = []
    seen = {}
    for label, job, frames in parts:
        valid=(re.fullmatch(name + r"(-[A-Za-z0-9]+-[A-Za-z0-9]+)?", job) if takes is None else
               re.fullmatch("[A-Za-z0-9]+",job) and takes.get(job,{}).get("shot")==name)
        check(re.fullmatch(r"[A-Za-z0-9_-]{1,40}", label) and valid, "Invalid take")
        key = (label, job)
        source = (label.casefold(),job.casefold())
        for item in frames:
            if type(item) is int:
                indices = [item]
            else:
                check(isinstance(item,list) and len(item)==2, "Specify a frame or an inclusive range")
                start, end = item
                check(type(start) is type(end) is int and 0 <= start <= end < 362, "Invalid frame range")
                indices = range(start, end+1)
            for frame in indices:
                check(seen.get(source,-1) < frame < 362, "Out of bounds, reversed or repeated frame")
                seen[source] = frame
                order.append((key, frame))
    check(len(order)==count, f"{name} needs {count} frames, got {len(order)}")
    return order


def load_source(board, label, job, take=None):
    name=board["id"]
    base=SOURCE/label
    action=read(base/"Action.json")[name]
    provider="AuraTools" if name=="Amilia" else "Terrias"
    src=ROOT/f"src/resource/{provider}/GUI/Masters/SkillCinematics/{name}/Direction/Board.json"
    source_board=read(src)
    check(action["board"]==digest(src) and action["durationMs"]==board["duration"] and
          all(source_board.get(k)==board.get(k) for k in ("duration","references","continuousHand","revision")) and
          source_board["poses"]==[
        {k:v for k,v in p.items() if k not in ("raw","view","end")} for p in board["poses"]
    ], "Rebuild the gallery and rerender changed poses")
    receipt=read(base/(job+".json"))
    api=read(base/(job+".request.json"))
    history=read(base/(job+".history.json"))
    check(history["status"]["status_str"]=="success" and history["prompt"][2]==api, "Unverified job")
    check(history["prompt"][3]["extra_pnginfo"]["workflow"]==read(base/(job+".workflow.json")),
          "Workflow differs from the one submitted")
    out=history["outputs"]["18"]["images"][0]
    video=base/(job+".mp4")
    check(out["filename"]==receipt["file"] and out["subfolder"]=="Review" and
          digest(HOME/"output/Review"/out["filename"])==digest(video), "Changed video")
    w,h,n=(receipt[k] for k in ("width","height","frames"))
    check((w,h) in ((512,288),(1024,576)) and n==(take["frames"] if take else action["frames"] if job==name else 39),
          "Unexpected source resolution or length")
    check(receipt["seed"]==api["13"]["inputs"]["noise_seed"],"Seed mismatch")
    graph=api["9"]["inputs"]
    def source(link):
        f=api[str(link[0])]["inputs"]["image"]
        return digest(HOME/"input"/f)
    def expected(p):
        file=src.parent/p["image"]
        value=digest(file)
        check(value==digest(GALLERY.parent/"Direction"/p["raw"]), "Stale gallery image")
        return value
    poses=board["poses"]
    if take:
        from H3Studio import crystal_frames, crystal_motion, short_plan
        check(take==action["takes"][job] and take["shot"]==name and
              receipt["name"]==job and graph["length"]==n, "Different short take")
        if take.get("motion")=="Crystal":
            geometry,record=crystal_frames()
            with tempfile.TemporaryDirectory(dir=HOME,prefix="CheckMotion-") as folder:
                clip=Path(folder)/"Gravity.mp4"
                crystal_motion(geometry,(w,h),clip)
                check(digest(clip)==action["crystal"]["motion"],"Different fragment trajectories")
            check(record["source"]==action["crystal"]["source"] and
                  digest(HOME/"input"/api["7"]["inputs"]["file"])==action["crystal"]["motion"] and
                  graph["prompt"]==take["cue"] and graph["ref_videos.ref_video_0"]==["8",0] and
                  api["8"]["inputs"]["video"]==["7",0] and
                  graph["ref_images.ref_image_0"]==api["201"]["inputs"]["image"],"Unexpected crown reference")
            def rgba(path):
                # PNG files can carry different Blender timestamps for identical pixels.
                return subprocess.check_output(FF+["-i",str(path),"-pix_fmt","rgba","-f","rawvideo","-"])
            for i,frame in enumerate(take["anchors"]):
                anchor=api[str(200+i)]["inputs"]
                file=HOME/"input"/api[anchor["image"][0]]["inputs"]["image"]
                check(anchor["frame_idx"]==frame and rgba(file)==rgba(geometry/f"Crystal{frame:04d}.png"),
                      "Crown motion and geometry are out of sync")
        else:
            keys=take["poses"]
            by_id={p["id"]:p for p in poses}
            links=[graph["first_frame"]]+([graph["last_frame"]] if graph.get("last_frame") else [])
            check([source(x) for x in links]==[expected(by_id[k]) for k in keys] and
                  graph["prompt"]==short_plan(board,take,keys)["prompt"],"Wrong short motion or pose")
    elif job==name:
        anchors=[api[str(200+i)]["inputs"] for i in range(len(poses))]
        for item,p in zip(anchors,poses):
            check(item["frame_idx"]==round(p["guide"]*.024) and source(item["image"])==expected(p),
                  "Wrong action guide or timing")
        for i,(path,*_) in enumerate(board["references"]):
            check(source(graph[f"ref_images.ref_image_{i}"])==digest(src.parent/path), "Wrong reference")
    else:
        _,first,last=job.split("-")
        a,b=[next(i for i,p in enumerate(poses) if p["id"]==p_id) for p_id in (first,last)]
        check(a+1==b and source(graph["first_frame"])==expected(poses[a]) and
              source(graph["last_frame"])==expected(poses[b]), "Wrong bridge endpoints")
    if board.get("continuousHand"):
        check(("anatomical "+board["continuousHand"]+" hand") in graph["prompt"], "Missing hand direction")
    stats=media(video,w,h,n,24,True,isolated=bool(take and take.get("motion")=="Crystal"))
    stats.update(take=label,job=job,seed=receipt["seed"],seconds=receipt["seconds"],
                 gpuUsedPeakMiB=receipt["gpuUsedPeakMiB"],request=digest(base/(job+".request.json")))
    data=subprocess.check_output(FF+["-i",str(video),"-an","-pix_fmt","yuv420p","-f","rawvideo","-"])
    return stats,np.frombuffer(data,np.uint8).reshape(n,h*w*3//2)


def source_frames(board,spec,n,takes=None):
    name=board["id"]
    order=selection(name,spec["cuts"],n,takes)
    sources={key:load_source(board,*key,take=takes[key[1]] if takes else None)
             for key in dict.fromkeys(k for k,i in order)}
    sizes={(d["width"],d["height"]) for d,_ in sources.values()}
    check(len(sizes)==1,"Do not mix source sizes")
    w,h=sizes.pop()
    check(all(i<len(sources[key][1]) for key,i in order),"Cut exceeds available frames")
    pixels=np.stack([sources[k][1][i] for k,i in order])
    return w,h,pixels,[d for d,_ in sources.values()]


def export(board,spec,gallery,reports):
    name=board["id"]
    n=(board["duration"]*24+999)//1000
    w,h,pixels,receipts=source_frames(board,spec,n)
    luma=pixels[:,:w*h].reshape(n,h,w)[:,::3,::3].astype(np.int16)
    differences=np.abs(np.diff(luma,axis=0)).mean(axis=(1,2))
    video=gallery/(name+".mp4")
    subprocess.run(FF+["-f","rawvideo","-pix_fmt","yuv420p","-video_size",f"{w}x{h}","-framerate","24",
        "-i","-","-an","-c:v","libx264","-preset","medium","-g","12","-crf","12","-movflags","+faststart",
        str(video)],input=pixels.tobytes(),check=True)
    result=media(video,w,h,n,24,False)
    beats=spec.get("beats",{})
    poses=[dict(id=p["id"],beat=beats.get(p["id"],p["beat"]),start=(p["start"]*24+999)//1000,
                time=round(.024*p["guide"]),raw=p["raw"]) for p in board["poses"]]
    check(all(0<=p["time"]<n for p in poses),"Missing guide frame")
    folder=reports/name
    folder.mkdir(exist_ok=True)
    subprocess.run(FF+["-i",str(video),"-start_number","0","-q:v","1",str(folder/"%03d.jpg")],check=True)
    for p in poses:
        (gallery/(name+"-"+p["id"]+".jpg")).write_bytes((folder/f'{p["time"]:03d}.jpg').read_bytes())
    result.update(id=name,name=board["name"],status="review",revision=board["revisionKey"],poses=poses,
                  durationMs=board["duration"],notes=spec["notes"],sources=receipts,
                  cuts=spec["cuts"],lumaSteps=differences.round(2).tolist())
    save(reports/(name+".json"),result)
    print(name,w,h,n,"frames. Largest motion / brightness changes end at",
          (differences.argsort()[-5:][::-1]+1).tolist(),flush=True)
    return {k:result[k] for k in ("id","name","poses","notes","width","height","frames","sha256")}


def publish(shots,gallery,reports,target_gallery,target_reports):
    template=Path(__file__).with_suffix(".html").read_text(encoding="utf-8")
    save(reports/"Shots.json",shots)
    page=gallery/"index.html"
    page.write_text(template.replace("/*SHOTS*/",json.dumps(shots,ensure_ascii=False)
                                     .replace("<","\\u003c")),encoding="utf-8")
    for source,target in [(gallery,target_gallery),(reports,target_reports)]:
        for item in sorted(source.rglob("*")):
            if item.is_file() and item!=page:
                dest=target/item.relative_to(source)
                dest.parent.mkdir(parents=True,exist_ok=True)
                item.replace(dest)
    page.replace(target_gallery/"index.html")


def build(path):
    specs=read(path)
    boards={b["id"]:b for b in read(REPORT.parent/"Direction/Boards.json")}
    check(set(SHOTS)==set(specs),"Incomplete selection")
    # Keep the last screening intact if a later source, receipt or encode fails.
    with acquire(), tempfile.TemporaryDirectory(dir=HOME,prefix="Acting-") as staging:
        gallery,reports=Path(staging)/"gallery",Path(staging)/"reports"
        gallery.mkdir()
        reports.mkdir()
        shots=[export(boards[name],specs[name],gallery,reports) for name in SHOTS]
        publish(shots,gallery,reports,GALLERY,REPORTS)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("selection",type=Path,nargs="?",default=Path(__file__).with_suffix(".json"))
    build(parser.parse_args().selection)
