"""Run only local H3 workflows. Starts a dedicated loopback ComfyUI process, never uses a cloud key."""
import argparse
import json
import os
from pathlib import Path
import shutil
import socket
import re
import subprocess
import sys
import time
import urllib.request
import urllib.error

import psutil
sys.path.insert(0,str(Path(__file__).resolve().parent))
from H3Workflows import SHOTS, make, model_config, prepare, save
from H3Assets import HOME, MODELS, REPORT, ROOT, SPEC, WORKFLOWS, acquire, verified

COMFY=Path("D:/ThirdLibrary/ComfyUI/v0.49.0")
parser=argparse.ArgumentParser()
parser.add_argument("jobs",nargs="*",help="Preset, lab clip or Studio draft shot / adjacent pair, e.g. Prayer-Lift-Matins")
parser.add_argument("--serve",action="store_true",help="Leave the interactive editor running until Ctrl+C")
parser.add_argument("--prepare",action="store_true",help="Rebuild supplied workflow files")
parser.add_argument("--open",action="store_true",help="Open the loopback editor in the default browser while serving")
parser.add_argument("--port",type=int,default=0)
parser.add_argument("--width",type=int,default=512)
parser.add_argument("--height",type=int,default=288)
parser.add_argument("--frames",type=int,default=56)
parser.add_argument("--seed",type=int,default=31779)
parser.add_argument("--label",default="",help="Optional trial subfolder in the review reports")
parser.add_argument("--browser",action="store_true",help="Read active graphs back through the installed ComfyUI frontend")
parser.add_argument("--studio", action="store_true", help="Open advanced graphs or run named lab clips.")
parser.add_argument("--draft",action="store_true",help="Render named Studio drafts from the current boards into a new --label.")
parser.add_argument("--from-candidate",help="Reviewed regular character edit to restore instead of the draft edit")
parser.add_argument("--candidate",action="store_true",help="Regular H3 comparison for approved character takes.")
parser.add_argument("--restore",action="store_true",help="Restore reviewed, clean skill actions into a new Studio take.")
parser.add_argument("--bench",action="store_true",help="Also install the five Eclipse lab graphs, without queuing jobs")
parser.add_argument("--track",help="Add studio presets for a TrackVideo label")
parser.add_argument("--description",help="Describe the desired visible shot or repair")
parser.add_argument("--control",choices=["repair","edges","prepared"],default="repair")
args=parser.parse_args()
if args.from_candidate is not None and (not args.restore or not re.fullmatch("[A-Za-z0-9_-]{1,40}",args.from_candidate)):
    parser.error("--from-candidate requires --studio --restore and a regular take label")
if args.bench and not args.studio:
    parser.error("--bench requires --studio")
if args.track and args.jobs:
    parser.error("Open tracked work separately from the Eclipse lab")
if args.track and (not args.studio or not args.description):
    parser.error("--track requires --studio and --description")
if args.draft and (not args.studio or not args.label or not args.jobs or args.track or args.bench
                   or args.serve or args.open or args.browser or len(args.jobs)!=len(set(args.jobs))):
    parser.error("Use --studio --draft --label <new take> Amilia Crown Prayer, without lab or editor options")
if args.draft and ((args.width,args.height) not in ((512,288),(1024,576)) or args.frames!=56):
    parser.error("Use 512x288 or 1024x576 drafts. The storyboard determines the frame count.")
if args.candidate and (not args.studio or not args.label or not args.jobs or args.draft or args.restore or args.track
                       or args.bench or args.serve or args.open or args.browser or args.description or args.prepare
                       or len(args.jobs)!=len(set(args.jobs))
                       or not set(args.jobs)<={"AmiliaEase","AmiliaGlance","PrayerUnfold","PrayerAscend"}):
    parser.error("Use --studio --candidate --label <new take> and named character takes")
if args.restore and (not args.studio or not args.label or not args.jobs or args.draft or args.track or args.bench
                     or args.serve or args.open or args.browser or args.description or args.prepare
                     or len(args.jobs)!=len(set(args.jobs)) or not set(args.jobs)<={"Amilia","Prayer"}):
    parser.error("Use --studio --restore --label <new take> Amilia Prayer")
if args.studio and not args.draft and ((args.label and not (args.restore or args.candidate)) or (args.seed,args.width,args.height,args.frames)!=(31779,512,288,56)):
    parser.error("Studio uses tracked clip sizes and fixed presets. Use the editor for variations.")
if args.studio:
    from H3Studio import PACKS, BENCH, prepare_studio
if args.label and not re.fullmatch("[A-Za-z0-9_-]{1,40}",args.label):
    parser.error("Invalid trial label")
if args.draft:
    short_takes=json.loads(Path(__file__).with_name("ShortTakes.json").read_text(encoding="utf8"))
    if not all(re.fullmatch(r"(Amilia|Prayer|Crown)(-[A-Za-z0-9]+-[A-Za-z0-9]+)?",j) or
               j in short_takes and re.fullmatch("[A-Za-z0-9]+",j) for j in args.jobs):
        parser.error("Choose a shot, adjacent pair or named short take")
if args.draft and args.description and (len(args.jobs)!=1 or "-" not in args.jobs[0]):
    parser.error("Direct a single adjacent pair with --description")
if not args.draft and not args.restore and not args.candidate and not set(args.jobs)<=set(BENCH if args.studio else SHOTS):
    parser.error("Select an existing shot")
if args.width%32 or args.height%32 or min(args.width,args.height)<256 or args.frames%17!=5 or not 5<=args.frames<=362:
    parser.error("Use 32-pixel increments and 17*n+5 frames")
REPORT=REPORT/("Studio/Candidates" if args.candidate else "Studio/Restores" if args.restore else "Studio/Drafts" if args.draft else "Studio" if args.studio else "")/args.label
if not (args.draft or args.restore or args.candidate):
    REPORT.mkdir(parents=True,exist_ok=True)
port=args.port
if not port:
    if args.serve:
        port=8188
    else:
        with socket.socket() as s:
            s.bind(("127.0.0.1",0))
            port=s.getsockname()[1]
with socket.socket() as check:
    check.bind(("127.0.0.1",port))
session=acquire()
if not args.restore:
    verified()
if args.restore:
    from H3Studio import restoration_plans
    studio=restoration_plans(REPORT,args.jobs,args.from_candidate)
elif args.candidate:
    from H3Studio import candidate_plans
    studio=candidate_plans(REPORT,args.jobs)
elif args.draft:
    from H3Studio import action_plans
    studio=action_plans(args.seed,REPORT,args.jobs,(args.width,args.height),args.description)
elif args.studio:
    studio=prepare_studio(args.track,args.description,args.control,args.bench or bool(args.jobs))
    if not set(args.jobs)<=set(studio):
        parser.error("Run TrackVideo.py --frames 22 on the reference clip to enable bench tests")
else:
    if args.prepare or not (HOME/"Presets.json").exists() or not (HOME/"Sources.json").exists():
        prepare()
    for key,folder in [("Presets",WORKFLOWS),("Sources",HOME/"input")]:
        current=json.loads((HOME/(key+".json")).read_text(encoding="utf-8"))
        if len(current)!=len(SHOTS) or any(not (folder/file).is_file() for file in current.values()):
            prepare()
            break
paths=model_config(PACKS if args.studio else None)
base=f"http://127.0.0.1:{port}"
request=urllib.request.build_opener(urllib.request.ProxyHandler({}))
def http(endpoint,body=None):
    req=urllib.request.Request(base+endpoint,data=None if body is None else json.dumps(body).encode(),
                               headers={"Content-Type":"application/json"})
    try:
        with request.open(req,timeout=45) as reply:
            return json.load(reply)
    except urllib.error.HTTPError as e:
        raise RuntimeError(f"ComfyUI HTTP {e.code}: {e.read().decode()[:2400]}") from e

def launch():
    env=os.environ.copy()
    env.pop("PYTHONPATH",None)
    env.update(TEMP=str(HOME/"scratch"),TMP=str(HOME/"scratch"),PYTHONUTF8="1",HF_HUB_OFFLINE="1",
               PYTHONNOUSERSITE="1",PYTHONDONTWRITEBYTECODE="1",TORCH_HOME=str(HOME/"torch"),
               HF_HOME=str(HOME/"hf"),CUDA_CACHE_PATH=str(HOME/"cuda"),TORCHINDUCTOR_CACHE_DIR=str(HOME/"inductor"),
               NO_PROXY="127.0.0.1,localhost",DO_NOT_TRACK="1")
    (HOME/"scratch").mkdir(exist_ok=True)
    cmd=[sys.executable,"-u","-B",str(COMFY/"main.py"),"--base-directory",str(HOME),
         "--extra-model-paths-config",str(paths),"--listen","127.0.0.1","--port",str(port),
         "--offline","--disable-all-custom-nodes","--disable-auto-launch","--preview-method","none",
         "--fast-disk","--cache-none","--reserve-vram","1.4"]
    with (REPORT/("Comfy-"+("-".join(args.jobs) or str(port))+".log")).open("wb") as log:
        return subprocess.Popen(cmd,cwd=COMFY,env=env,stdout=log,stderr=subprocess.STDOUT,
            creationflags=0 if args.serve else getattr(subprocess,"CREATE_NO_WINDOW",0))

def prepare_job(name):
    if args.studio:
        if not (args.draft or args.restore or args.candidate):
            from H3Studio import source_pair
            source_pair("Eclipse")
        ui,job=studio[name+"-draft" if args.draft else name]
        if args.draft or args.restore or args.candidate:
            save(REPORT/(name+".workflow.json"),ui)
        return {"prompt":job,"extra_data":{"extra_pnginfo":{"workflow":ui}}}
    route=SHOTS[name][0]
    for k in ["encoder","audio","video",route,route+"Turbo"]:
        meta=SPEC["files"][k]
        path=MODELS/meta["file"]
        if not path.is_file() or path.stat().st_size!=meta["bytes"]:
            raise ValueError("Missing or incomplete weight "+str(path))
    ui,job=make(name,args.width,args.height,args.frames,args.seed)
    return {"prompt":job,"extra_data":{"extra_pnginfo":{"workflow":ui}}}

def gpu():
    result=subprocess.run(["nvidia-smi","--query-gpu=memory.used","--format=csv,noheader,nounits"],
        capture_output=True,creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
    return int(result.stdout.splitlines()[0]) if not result.returncode else 0

def run(name,server):
    payload=prepare_job(name)
    save(REPORT/(name+".request.json"),payload["prompt"])
    before=gpu()
    high=before
    peak=0
    start=time.monotonic()
    print("Queue",name,flush=True)
    response=http("/prompt",payload)
    key=response["prompt_id"]
    process=psutil.Process(server.pid)
    checkpoint=-30
    while True:
        if server.poll() is not None:
            raise RuntimeError("Local server stopped")
        item=http("/history/"+key).get(key)
        elapsed=time.monotonic()-start
        high=max(high,gpu())
        rss=0
        for child in [process,*process.children(recursive=True)]:
            try:
                rss+=child.memory_info().rss
            except psutil.NoSuchProcess:
                pass
        peak=max(peak,rss)
        if item:
            save(REPORT/(name+".history.json"),item)
            if item["status"]["status_str"]!="success":
                raise ValueError(str(item["status"]["messages"][-1])[:1500])
            files=[o for v in item["outputs"]["18"].values() if isinstance(v,list)
                   for o in v if isinstance(o,dict) and str(o.get("filename","")).endswith(".mp4")]
            if len(files)!=1:
                raise ValueError(str(item["outputs"])[:500])
            path=(HOME/"output"/files[0]["subfolder"]/files[0]["filename"]).resolve(strict=True)
            if not path.is_relative_to(HOME/"output"):
                raise ValueError("Unexpected output directory")
            dest=REPORT/(name+".mp4")
            shutil.copyfile(path,dest)
            from TrackVideo import inspect_video
            w,h,frames=inspect_video(dest)
            report=dict(name=name,route=name if args.studio else SHOTS[name][0],width=w,height=h,frames=frames,
                        seed=args.seed,seconds=round(elapsed,2),gpuBeforeMiB=before,gpuUsedPeakMiB=high,
                        processRssPeakMiB=round(peak/2**20),file=path.name)
            if args.candidate:
                from H3Assets import digest
                report.update(route="keyframes",steps=24,turbo=False,sha256=digest(dest),
                              seed=payload["prompt"]["13"]["inputs"]["noise_seed"])
            if args.restore:
                from H3Assets import digest
                if (w,h,frames)!=(1536,864,48):
                    raise ValueError("Unexpected skill restoration size or duration")
                report.update(route="SeedVR2",sha256=digest(dest),source=digest(HOME/"input"/payload["prompt"]["1"]["inputs"]["file"]))
            save(REPORT/(name+".json"),report)
            if args.studio and not args.restore and name!="SeedBench":
                from H3Workflows import FFMPEG
                subprocess.run([FFMPEG,"-nostdin","-v","error","-y","-i",str(dest),"-vn","-c:a","pcm_s16le",
                                str(REPORT/(name+".review.wav"))],check=True)
            print(report,flush=True)
            return
        if elapsed>3600:
            raise TimeoutError(name)
        if elapsed-checkpoint>=30:
            print(name,round(elapsed),"s",high,"MiB GPU",round(peak/2**20),"MiB RSS",flush=True)
            checkpoint=elapsed
        time.sleep(2)

if __name__=="__main__":
    for name in args.jobs:
        prepare_job(name)
    server=launch()
    try:
        for tries in range(110):
            if server.poll() is not None: raise RuntimeError("Startup failed, see local Comfy log")
            try:
                system=http("/system_stats")
                if server.poll() is not None: raise RuntimeError("Server port already in use")
                break
            except (urllib.error.URLError,ConnectionError):
                time.sleep(1)
        else:
            raise TimeoutError("Local server")
        print(base,system["system"].get("comfyui_version"),flush=True)
        workflows=studio.values() if args.studio else (make(name) for name in SHOTS)
        unique={node["class_type"] for _,api in workflows for node in api.values()}
        registered={key:http("/object_info/"+key)[key] for key in sorted(unique)}
        save(REPORT/"Nodes.json",registered)
        print("Verified node types",len(registered),flush=True)
        if args.browser:
            subprocess.run(["node",str(Path(__file__).with_name("H3Browser.cjs")),base,"Studio" if args.studio else "Presets"],cwd=ROOT,check=True)
        for name in args.jobs: run(name,server)
        if args.serve:
            if args.open:
                import webbrowser
                webbrowser.open(base)
            server.wait()
    finally:
        if server.poll() is None:
            # Windows virtual environments can use a small launcher plus the actual worker.
            # Stop only this invocation's descendants, never another editor session.
            try:
                workers=psutil.Process(server.pid).children(recursive=True)
                for child in reversed(workers):
                    try:
                        child.terminate()
                    except psutil.NoSuchProcess:
                        pass
                psutil.wait_procs(workers,timeout=8)
            except psutil.NoSuchProcess:
                pass
            if server.poll() is None:
                server.terminate()
            server.wait(timeout=30)
