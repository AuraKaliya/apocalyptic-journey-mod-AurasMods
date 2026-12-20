"""Assemble the two-second C3 screenings from verified local motion and separate compositing passes."""
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parent))
from Acting import FF, GALLERY, REPORTS, ROOT, SHOTS, HOME, acquire, check, digest, media, publish, read, save, source_frames
from H3Studio import crystal_frames

SCRIPT=Path(__file__).resolve()
OUT=GALLERY.with_name("Performance")
LOG=REPORTS.with_name("Performance")
W,H,N=1024,576,48
VERSO=ROOT/"src/resource/AuraTools/GUI/Masters/SkillCinematics/Amilia/Direction/Verso.png"


def convert(args):
    subprocess.run(FF+list(map(str,args)),check=True)


def raw(fmt,source):
    return ["-f","rawvideo","-pixel_format",fmt,"-video_size",f"{W}x{H}","-framerate","24","-i",source]


def film(args,video,isolated=False):
    convert(args+["-an","-c:v","libx264","-pix_fmt","yuv420p","-preset","medium","-g","12","-crf","12",
                  "-movflags","+faststart",video])
    return media(video,W,H,N,24,False,isolated)


def keyframes(name,spec):
    poses=[]
    for id_,beat,index,*timing in spec["beats"]:
        first=timing[0] if timing else index
        check(len(timing)<=1 and 0<=first<=index<N and (first>poses[-1]["time"] if poses else index==0)
              and id_.isascii() and id_.isalnum() and all(p["id"]!=id_ for p in poses),"Invalid screening cue")
        poses.append(dict(id=id_,beat=beat,time=index,start=first,raw=f"{name}-Action-{id_}.jpg"))
    check(poses and poses[-1]["time"]==47,"Missing last frame")
    return poses


def export(board,spec,takes,work,gallery,reports):
    name=board["id"]
    poses=keyframes(name,spec)
    source=work/"Base.rgba"
    w,h,pixels,sources=source_frames(board,spec,N,takes)
    check((w,h)==(W,H),"Unapproved size")
    cut=work/"Cut.yuv"
    cut.write_bytes(pixels.tobytes())
    convert(raw("yuv420p",cut)+["-pix_fmt","rgba","-f","rawvideo",source])
    if name=="Crown":
        check(len(spec["cuts"])==1 and spec["cuts"][0][1:]==["CrownRush",[[0,47]]],
              "The geometry and the crown must share a clock")
        base,record=crystal_frames()
        convert(["-framerate","24","-start_number","0","-i",base/"Crystal%04d.png","-frames:v",N,
                 "-vf",f"scale={W}:{H}:flags=lanczos","-pix_fmt","rgba","-f","rawvideo",work/"Facet.rgba"])
        sources.append(dict(job="Crystal",source=record["source"],frames=digest(base/"Crystal.json")))
    check(source.stat().st_size==W*H*4*N,"Incomplete raw cut")
    if name=="Amilia":
        check(board.get("continuousHand")=="left" and board["cardBack"]==VERSO.name and
              digest(VERSO)==digest(GALLERY.parent/"Direction/Amilia-Verso.png")==
              read(VERSO.with_name("Origins.json"))["images"]["Verso"]["sha256"],"Review the card back")
    renderer=SCRIPT.with_suffix(".cjs")
    subprocess.run(["node",str(renderer),name,str(work)],check=True,cwd=ROOT)
    track=read(work/"Track.json")
    check(len(track)==N and [p["frame"] for p in track]==list(range(N)),"Wrong overlay timeline")
    variants={}
    for label in ["Action","Final"]:
        suffix="" if label=="Final" else "-"+label
        video=gallery/(name+suffix+".mp4")
        stream=work/(label+".rgba")
        check(stream.stat().st_size==W*H*4*N,"Missing composite frames")
        variants[label]=film(raw("rgba",stream),video,isolated=name=="Crown")
        folder=reports/(name+suffix)
        folder.mkdir()
        convert(["-i",video,"-start_number",0,"-q:v",1,folder/"%03d.jpg"])
        for p in poses:
            image=name+suffix+"-"+p["id"]+".jpg"
            (gallery/image).write_bytes((folder/f'{p["time"]:03d}.jpg').read_bytes())
    record=dict(variants["Final"],id=name,name=board["name"],status="review",durationMs=2000,
                poses=poses,notes=spec["notes"],sources=sources,variants=variants,edit=spec,track=track,
                artwork=board["revisionKey"],script=digest(SCRIPT),effects=digest(renderer),
                verso=digest(VERSO) if name=="Amilia" else None)
    save(reports/(name+".json"),record)
    print(name,"48 frames",record["sha256"],flush=True)
    return {k:record[k] for k in ("id","name","poses","notes","width","height","frames","sha256","variants")}


def build():
    specs=read(SCRIPT.with_suffix(".json"))
    takes=read(SCRIPT.with_name("ShortTakes.json"))
    boards={b["id"]:b for b in read(REPORTS.parent/"Direction/Boards.json")}
    check(set(SHOTS)==set(specs),"Incomplete screening")
    with acquire(),tempfile.TemporaryDirectory(dir=HOME,prefix="Performance-") as stage:
        work=Path(stage)
        gallery,reports=work/"gallery",work/"reports"
        gallery.mkdir()
        reports.mkdir()
        shots=[]
        for name in SHOTS:
            cut=work/name
            cut.mkdir()
            shots.append(export(boards[name],specs[name],takes,cut,gallery,reports))
        publish(shots,gallery,reports,OUT,LOG)


if __name__=="__main__":
    build()
