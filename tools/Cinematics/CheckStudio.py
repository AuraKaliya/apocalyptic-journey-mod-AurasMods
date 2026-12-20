"""Offline regression checks for the H3 editor, five lab clips and two-pass human review."""
import copy
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parent))
from H3Assets import HOME, REPORT, ROOT, WORKFLOWS, acquire, digest, preserve, verified
from H3Studio import STUDIO, BENCH, TIERS, PACKS, action_plans, bench, follow_up, source_pair, read, camera_constraints, bridge_plan
from Acting import selection
from H3Workflows import FFMPEG, save, make
from TrackVideo import validate_source
from CheckH3 import check, media
from Quality import RULES, blank, assess


def reject(fn):
    try:
        fn()
    except ValueError:
        return
    raise AssertionError("Invalid case accepted")


def counterexamples():
    for items in [
        [["Take1","Amilia",[0]],["take1","Amilia",[0]]],
        [["Take1","Amilia",[[3,1]]]],
        [["Take1","Amilia",[1,0]]],
        [["Take1","Amilia",[0,362]]],
        [["Take1","Amilia",[0,True]]],
        [["Take1","Amilia",[0]]],
        [["Take1","Prayer",[1,2]]],
        [["../Take1","Amilia",[1,2]]],
    ]:
        reject(lambda:selection("Amilia",items,2))
    check(selection("Amilia",[["Take1","Amilia",[[0,1]]],["Take2","Amilia",[0]]],3)==
          [(("Take1","Amilia"),0),(("Take1","Amilia"),1),(("Take2","Amilia"),0)],"Invalid cut order")
    reject(lambda:bridge_plan({}, {}, {}, ["held.png","held.png"]))
    bridge=bridge_plan({"camera":"Stable","continuousHand":"left"},{"cue":"First."},{"cue":"Last."},
                       ["a.png","b.png"],"Extend slowly.")
    check(bridge["images"]==["a.png","b.png"] and "anatomical left hand" in bridge["prompt"] and
          "Extend slowly." in bridge["prompt"], "Lost motion constraints")
    reject(lambda:camera_constraints({"camera":"Stable", "continuousHand":"screen left"}))
    check(camera_constraints({"camera":"Stable"})=="Stable","Unexpected constraint on a two-handed shot")
    check("anatomical right hand" in camera_constraints({"camera":"Stable","continuousHand":"right"}),
          "Hand preference hard-coded")
    reject(lambda:validate_source(REPORT/"Regalia.mp4",22,"Eclipse"))
    reject(lambda:validate_source(REPORT/"Eclipse.mp4",56,"Eclipse"))
    reject(lambda:validate_source(HOME/"temp"/"Region.mp4",22,"Private"))
    reject(lambda:source_pair("../wrong"))
    for indices in [[-1],[22],[1,1],[11,2]]:
        reject(lambda:make("Invalid",length=22,plan=dict(route="reference",prompt="Review",
                    images=["x.png"],guides=[(i,"x.png") for i in indices])))
    with tempfile.TemporaryDirectory(dir=HOME/"scratch") as folder:
        target=Path(folder)/"draft"
        for job in ("Amilia-Watch-Heart","Amilia-Cast-Select"):
            reject(lambda:action_plans(folder=target,draft_jobs=[job]))
            check(not target.exists(),"Rejected take used up the label")
        target.mkdir()
        try:
            action_plans(folder=target,draft_jobs=["Amilia"])
        except FileExistsError:
            pass
        else:
            raise AssertionError("Existing take may be overwritten")
        first=Path(folder)/"Example.json"
        first.write_bytes(b"artist")
        second=preserve(first,b"{}\n")
        second.write_bytes(b"artist revision")
        third=preserve(first,b"{}\n")
        check(third==preserve(first,b"{}\n") and second.read_bytes()==b"artist revision"
              and first.read_bytes()==b"artist","Overwrote an artist edit")
    d=blank("proof")
    check(assess(d,"proof","raw","final")=="退回无特效动作","Empty assessment passed")
    for stage in ["raw","final"]:
        d[stage].update(reviewer="review",sha256=stage,blockers=dict.fromkeys(RULES["blockers"],False))
    d["raw"].update(readable=True,effectsOff=True)
    d["final"].update(scores=dict(RULES["scores"]),windows=dict.fromkeys(RULES["windows"],True),
                      audio="静音")
    check("reduced" not in d["final"],"A second asset must not be required")
    def eligible(record):
        return assess(record,"proof","raw","final")=="待开发者确认"
    check(eligible(d) and sum(RULES["scores"].values())==100,"Incorrect maximum score")
    check(assess(d,"changed","raw","final")=="重新审阅分镜","Stale review")
    check(assess(d,"proof","new","final")=="退回无特效动作","Unreviewed take")
    for stage in ["raw","final"]:
        for field in RULES["blockers"]:
            invalid=copy.deepcopy(d)
            invalid[stage]["blockers"][field]=True
            check(not eligible(invalid),"Blocker ignored")
    for points,ok in [(10,True),(9,False),(True,False),(21,False)]:
        d["final"]["scores"]["角色或主题一致性"]=points
        check(eligible(d)==ok,"Invalid rating threshold")
    for mode in ["repair","edges","prepared"]:
        _,api=follow_up("Eclipse","Review",mode)["Track-Eclipse"]
        inputs=api["37"]["inputs"]
        check(("mask" in inputs)==("source_video" in inputs)==(mode=="repair"),"Wrong repair wires")
        check(("control_video" in inputs)==(mode!="repair"),"Missing motion control")


def measure():
    source,mask,w,h,n=source_pair("Eclipse")
    def video(file):
        raw=subprocess.check_output([FFMPEG,"-nostdin","-v","error","-xerror","-i",str(file),
                                     "-an","-pix_fmt","rgb24","-f","rawvideo","-"])
        return np.frombuffer(raw,dtype=np.uint8).reshape(n,h,w,3)
    region=video(HOME/"input"/mask)[:,:,:,0]>=128
    change=np.abs(video(STUDIO/"RepairBench.mp4").astype(np.int16)-video(HOME/"input"/source))
    areas=region.mean(axis=(1,2))
    inside,outside=float(change[region].mean()),float(change[~region].mean())
    check(.04<areas.min() and areas.max()<.21,"Incorrect disk mask")
    check(inside>outside*2 and outside<6,"Review masked repair and exterior drift")
    return dict(area=[float(areas.min()),float(areas.max())],rgbMeanAbsInside=inside,rgbMeanAbsOutside=outside)


def run():
    counterexamples()
    for key,pack in PACKS.items():
        verified(pack=pack,receipt_name=key+"-weights.json")
    index=read(HOME/"Studio.json")
    shots=action_plans()
    shots.update(bench())
    boards=read(REPORT.parent/"Direction"/"Boards.json")
    amilia=next(s for s in boards if s["id"]=="Amilia")
    gallery=ROOT/"build/gui/SkillCinematics/Direction"
    verified_nodes=read(STUDIO/"Nodes.json")
    results={}
    for name,(ui,api) in shots.items():
        check(read(WORKFLOWS/index[name])==ui and read(HOME/(name+".api.json"))==api,
              "Recipe changed, reload in editor: "+name)
        editor=read(STUDIO/(name+".frontend.json"))
        for k,node in api.items():
            check(node["class_type"] in verified_nodes and node["class_type"]==editor[k]["class_type"]
                  and all(editor[k]["inputs"][key]==val for key,val in node["inputs"].items()),
                  "Wrong editor node or wire "+name+"/"+k)
        if name in BENCH:
            check(read(STUDIO/(name+".request.json"))==api and
                  read(STUDIO/(name+".history.json"))["status"]["status_str"]=="success","Missing bench receipt")
            original=HOME/"output"/"Review"/read(STUDIO/(name+".json"))["file"]
            check(digest(original)==digest(STUDIO/(name+".mp4")),"Changed bench file")
            restore=name=="SeedBench"
            dimensions=(768,432) if restore else (512,288)
            results[name]=media(STUDIO/(name+".mp4"),*dimensions,22,24,not restore)
            if not restore:
                wav=STUDIO/(name+".review.wav")
                raw=subprocess.check_output([FFMPEG,"-nostdin","-v","error","-i",str(STUDIO/(name+".mp4")),
                                             "-vn","-f","s16le","-"])
                check(len(raw)>0 and subprocess.check_output([FFMPEG,"-nostdin","-v","error","-i",str(wav),
                      "-f","s16le","-"])==raw,"Mismatched review audio")
        else:
            shot,tier=name.split("-")
            w,h,steps,turbo=TIERS[tier]
            check(("2" in api)==turbo and api["11"]["inputs"]["steps"]==steps,"Unexpected sampler")
            check((api["9"]["inputs"]["width"],api["9"]["inputs"]["height"])==(w,h),"Wrong quality size")
            guides=[node["inputs"]["frame_idx"] for node in api.values() if node["class_type"]=="MiniMaxH3AddGuide"]
            expected={"Amilia":[0,19,30,45,54,66],"Crown":[0,15,22,23,30,36,47],"Prayer":[0,21,35,42,52,64]}
            check(guides==expected[shot] and api["9"]["inputs"]["length"]==(56 if shot=="Crown" else 73),
                  "Missing pose or timing error "+shot)
            if shot=="Amilia":
                check(amilia["continuousHand"]=="left" and "anatomical left hand" in api["9"]["inputs"]["prompt"],
                      "Check casting hand")
                def source_hash(link):
                    return digest(HOME/"input"/api[str(link[0])]["inputs"]["image"])
                for i,pose in enumerate(amilia["poses"]):
                    image=api[str(200+i)]["inputs"]["image"]
                    check(source_hash(image)==digest(gallery/pose["raw"]),
                          f"Studio / gallery pose mismatch at {i+1}")
                for i,(file,*_) in enumerate(amilia["references"]):
                    check(source_hash(api["9"]["inputs"][f"ref_images.ref_image_{i}"])==digest(gallery/("Amilia-"+Path(file).name)),
                          f"Studio / gallery reference mismatch at {i+1}")
            check(not any("fate_star" in str(node) or "Verso" in str(node) or ".psd2live" in str(node)
                          for node in api.values()),"Business overlay or portrait motion in H3")
    check(len(shots)==14,"Missing graph")
    data=dict(status="storyboard",workflows=list(shots),nodes=len(verified_nodes),bench=results,
              repair=measure(),release=False)
    save(STUDIO/"Checks.json",data)
    print(len(shots),"graphs",len(results),"lab clips",data["repair"])


if __name__=="__main__":
    with acquire():
        run()
