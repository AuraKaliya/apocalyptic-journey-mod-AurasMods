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
parser.add_argument("jobs",nargs="*",help="Eclipse, Amilia or Regalia")
parser.add_argument("--serve",action="store_true",help="Leave the interactive editor running until Ctrl+C")
parser.add_argument("--prepare",action="store_true",help="Rebuild supplied workflow files")
parser.add_argument("--open",action="store_true",help="Open the loopback editor in the default browser while serving")
parser.add_argument("--port",type=int,default=0)
parser.add_argument("--width",type=int,default=512)
parser.add_argument("--height",type=int,default=288)
parser.add_argument("--frames",type=int,default=56)
parser.add_argument("--seed",type=int,default=31779)
parser.add_argument("--label",default="",help="Optional trial subfolder in the review reports")
parser.add_argument("--browser",action="store_true",help="Check the three local graphs using Playwright")
args=parser.parse_args()
if args.label and not re.fullmatch("[A-Za-z0-9_-]{1,40}",args.label):
    parser.error("Invalid trial label")
if not set(args.jobs)<=set(SHOTS):
    parser.error("Select an existing shot")
if args.width%32 or args.height%32 or min(args.width,args.height)<256 or args.frames%17!=5 or not 5<=args.frames<=362:
    parser.error("Use 32-pixel increments and 17*n+5 frames")
REPORT=REPORT/args.label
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
verified()
if args.prepare or not (HOME/"Presets.json").exists() or not (HOME/"Sources.json").exists():
    prepare()
for key,folder in [("Presets",WORKFLOWS),("Sources",HOME/"input")]:
    current=json.loads((HOME/(key+".json")).read_text(encoding="utf-8"))
    if len(current)!=len(SHOTS) or any(not (folder/file).is_file() for file in current.values()):
        prepare()
        break
paths=model_config()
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
    print("Queue",name,args.width,args.height,args.frames,flush=True)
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
            report=dict(name=name,route=SHOTS[name][0],width=args.width,height=args.height,frames=args.frames,
                        seed=args.seed,seconds=round(elapsed,2),gpuBeforeMiB=before,gpuUsedPeakMiB=high,
                        processRssPeakMiB=round(peak/2**20),file=path.name)
            save(REPORT/(name+".json"),report)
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
        unique={node["class_type"] for name in SHOTS for node in make(name)[1].values()}
        registered={key:http("/object_info/"+key)[key] for key in sorted(unique)}
        save(REPORT/"Nodes.json",registered)
        print("Verified node types",len(registered),flush=True)
        if args.browser:
            subprocess.run(["node",str(Path(__file__).with_name("H3Browser.cjs")),base],cwd=ROOT,check=True)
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
