"""Rebuild reviewed role films, check decoded motion, and stage runtime inputs only on request."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parent))
from Skills import OUT as PREVIOUS, LOG as ACCEPTED, H, W, N, SCRIPT as COMPOSITOR, page_text
from SkillCandidates import NAMES, selected, folder
from CheckSkills import alignment, fan, star, luma
from H3Studio import STUDIO, restore, reviewed_skill
from Acting import FF, HOME, ROOT, acquire, check, digest, media, read, save
from Quality import assess, blank, RULES

SCRIPT=Path(__file__).resolve()
CONFIG=read(SCRIPT.with_suffix(".json"))
OUT=PREVIOUS.with_name("ReleaseSkills")
LOG=ACCEPTED.with_name("ReleaseSkills")
MODES={"Action":"-Action","Soft":"-Soft","Final":""}


def convert(*args):
    subprocess.run(FF+list(map(str,args)),check=True)


def sources(name):
    plate=selected(name,CONFIG["regular"])
    previous=read(ACCEPTED/(name+".json"))
    original,confirmed=reviewed_skill(name)
    check(previous["plate"]==digest(original) and previous["artwork"]==confirmed["artwork"] and
          previous["artwork"]==read(plate.with_name(name+".cut.json"))["board"],"Changed pose")
    review=read(ACCEPTED/(name+".review.json"))
    for mode,suffix in MODES.items():
        check(previous["variants"][mode]["sha256"]==digest(PREVIOUS/(name+suffix+".mp4")),"Changed prior film")
    check(assess(review,previous["artwork"],previous["variants"]["Action"]["sha256"],previous["variants"]["Final"]["sha256"])=="待开发者确认"
          and review["soft"]==previous["variants"]["Soft"]["sha256"] and review["edit"]==digest(ACCEPTED/(name+".json")),"Unreviewed prior edit")
    folder_=STUDIO/"Restores"/CONFIG["restore"]
    detail=folder_/(name+".mp4")
    result=read(folder_/(name+".json"))
    history=read(folder_/(name+".history.json"))
    output=history["outputs"]["18"]["images"][0]
    copy=history["prompt"][2]["1"]["inputs"]["file"]
    ui,api=restore(name+"-Skill",copy,chunked=True)
    check(Path(copy).name==copy and result["source"]==digest(plate)==digest(HOME/"input"/copy)
          and history["status"]["status_str"]=="success" and api==history["prompt"][2]==read(folder_/(name+".request.json"))
          and ui==history["prompt"][3]["extra_pnginfo"]["workflow"]==read(folder_/(name+".workflow.json"))
          and output["subfolder"]=="Review" and output["filename"]==result["file"]==Path(result["file"]).name
          and digest(detail)==result["sha256"]==digest(HOME/"output/Review"/result["file"]),"Unverified regular restoration")
    return previous,original,plate,detail


def render(name,work,site,logs):
    previous,original,plate,detail=sources(name)
    cue=read(COMPOSITOR.with_suffix(".json"))[name]
    choice=CONFIG[name]
    check(choice["source"] in ("Regular","Skills"),"Choose a reviewed performance")
    if choice["source"]=="Regular":
        cue["light"]=choice["light"]
        save(work/"Cue.json",cue)
        for key,source in [("Plate",plate),("Detail",detail)]:
            # Local highlight roll-off, in luma only. The hands and moving star stay outside this band.
            grade=f"scale={W}:{H}:flags=lanczos"
            if name=="Prayer":
                grade+=",geq=lum='lum(X,Y)*(1-0.22*clip((N-31)/10,0,1)*exp(-((X-878)/64)^2-((Y-646)/34)^2))':cb='cb(X,Y)':cr='cr(X,Y)'"
            convert("-i",source,"-vf",grade+",format=rgba","-an","-f","rawvideo",work/(key+".rgba"))
        subprocess.run(["node",str(COMPOSITOR.with_suffix(".cjs")),name,str(work)],check=True,cwd=ROOT)
        track=read(work/"Track.json")
    else:
        track=previous["track"]
    variants={}
    for mode,suffix in MODES.items():
        tag=name+suffix
        target=site/(tag+".mp4")
        if choice["source"]=="Regular":
            stream=work/(mode+".rgba")
            check(stream.stat().st_size==W*H*4*N,"Missing frames")
            convert("-f","rawvideo","-pixel_format","rgba","-video_size",f"{W}x{H}","-framerate",24,"-i",stream,
                    "-an","-c:v","libx264","-pix_fmt","yuv420p","-preset","medium","-g",12,"-crf",12,"-movflags","+faststart",target)
        else:
            shutil.copyfile(PREVIOUS/target.name,target)
        variants[mode]=media(target,W,H,N,24,False)
        frames=logs/tag
        frames.mkdir()
        convert("-i",target,"-start_number",0,"-q:v",1,frames/"%03d.jpg")
    still=site/(name+"-Still.png")
    convert("-i",site/(name+".mp4"),"-vf","select=eq(n\\,"+str(choice["still"])+")","-frames:v",1,still)
    for beat in previous["poses"]:
        shutil.copyfile(logs/name/f'{beat["time"]:03d}.jpg',site/(name+"-"+beat["id"]+".jpg"))
    shot=dict(id=name,poses=previous["poses"],variants=variants,**{k:cue[k] for k in ("role","title","story","reduced")})
    save(logs/(name+".json"),dict(shot,board=previous["artwork"],source=choice,inputs=[digest(p) for p in (original,plate,detail)],
         track=track,still=digest(still),renderer=digest(COMPOSITOR.with_suffix(".cjs")),script=digest(SCRIPT)))
    return shot


def page(shots):
    return (page_text(shots).replace("../Performance/","../Skills/").replace("1024 × 576","1536 × 864")
            .replace("角色技能 · 演出审片","角色技能 · 正式候选").replace("精修前动作","上版动作")
            .replace("精修前的 H3 动作底片","上次确认的精修动作底片"))


def build():
    with tempfile.TemporaryDirectory(dir=HOME,prefix="RoleFilms-") as temp:
        root=Path(temp)
        site,logs=root/"site",root/"log"
        site.mkdir()
        logs.mkdir()
        shots=[]
        for name in NAMES:
            work=root/name
            work.mkdir()
            shots.append(render(name,work,site,logs))
        save(logs/"Shots.json",shots)
        for src,dest in ((logs,LOG),(site,OUT)):
            for item in src.rglob("*"):
                if item.is_file():
                    target=dest/item.relative_to(src)
                    target.parent.mkdir(exist_ok=True,parents=True)
                    item.replace(target)
        (OUT/"index.html").write_text(page(shots),encoding="utf8")


def verify(review=False):
    browser=read(LOG/"Browser.json")
    shots=read(LOG/"Shots.json")
    check(not browser["issues"] and browser["list"]==digest(LOG/"Shots.json") and browser["page"]==digest(OUT/"index.html")
          and page(shots)==(OUT/"index.html").read_text(encoding="utf8") and [s["id"] for s in shots]==list(NAMES),"Recheck browser")
    check({(v["id"],v["mode"],v["ratio"]) for v in browser["views"]}=={(n,m,r) for n in NAMES for m in MODES for r in RULES["windows"]}
          and all(digest(LOG/v["file"])==v["sha256"] for v in browser["views"]),"Recheck windows")
    results={}
    for shot in shots:
        name=shot["id"]
        entry=read(LOG/(name+".json"))
        previous,original,plate,detail=sources(name)
        check(entry["source"]==CONFIG[name] and entry["board"]==previous["artwork"] and entry["script"]==digest(SCRIPT)
              and entry["renderer"]==digest(COMPOSITOR.with_suffix(".cjs")) and entry["inputs"]==[digest(p) for p in (original,plate,detail)]
              and all(entry[k]==v for k,v in shot.items()),"Stale edit")
        frames={}
        for mode,suffix in MODES.items():
            video=OUT/(name+suffix+".mp4")
            check(entry["variants"][mode]==media(video,W,H,N,24,False) and browser["videos"]["ReleaseSkills/"+video.name]==digest(video),"Stale film")
            if entry["source"]["source"]=="Skills":
                check(digest(video)==digest(PREVIOUS/video.name),"Unapproved change to accepted cut")
            frames[mode]=luma(video)
        still=OUT/(name+"-Still.png")
        check(digest(still)==entry["still"],"Different fallback")
        stats=alignment(name,luma(plate if CONFIG[name]["source"]=="Regular" else original),frames)
        stats.update((fan if name=="Amilia" else star)(entry["track"],frames))
        record=blank(entry["board"])
        record["raw"]["sha256"]=entry["variants"]["Action"]["sha256"]
        record["final"]["sha256"]=entry["variants"]["Final"]["sha256"]
        record.update(page=browser["page"],edit=digest(LOG/(name+".json")),soft=entry["variants"]["Soft"]["sha256"],still=entry["still"])
        save(LOG/(name+".blank.json"),record)
        if review:
            actual=read(LOG/(name+".review.json"))
            check(assess(actual,entry["board"],record["raw"]["sha256"],record["final"]["sha256"])=="待开发者确认"
                  and all(actual[k]==record[k] for k in ("page","edit","soft","still")),"Review the current films")
            stats["score"]=sum(actual["final"]["scores"].values())
        stats["variants"]=entry["variants"]
        stats["still"]=entry["still"]
        results[name]=stats
        print(name,entry["source"]["source"],record["final"]["sha256"])
    save(LOG/"Checks.json",dict(reviewed=review,windows=len(browser["views"]),frames=len(NAMES)*N*len(MODES),shots=results))


def stage():
    # Avoid replacing hand-edited or already released assets.
    for name in NAMES:
        spec=CONFIG[name]
        target=ROOT/"src/resource"/spec["provider"]/"Resources/Media/Scenes"
        for suffix in (".mp4","-Soft.mp4","-Still.png"):
            src=OUT/(name+suffix)
            dest=target/(spec["file"]+suffix)
            if not dest.exists():
                with dest.open("xb") as f:
                    f.write(src.read_bytes())
            check(digest(src)==digest(dest),"Existing production asset differs: "+str(dest))


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("mode",choices=["render","verify","review","stage"])
    args=parser.parse_args()
    with acquire():
        if args.mode=="render":
            build()
        else:
            verify(args.mode in ("review","stage"))
            if args.mode=="stage":
                stage()
