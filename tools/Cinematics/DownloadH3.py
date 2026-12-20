"""Resume public MiniMax H3 safetensors from a pinned Comfy-Org snapshot with curl on Windows."""
import argparse
import msvcrt
import concurrent.futures
import hashlib
import json
from pathlib import Path
import subprocess
import time

repo = Path(__file__).resolve().parents[2]
config = json.loads(Path(__file__).with_name("H3.json").read_text(encoding="utf-8"))
destination = Path(config["folder"])
work = repo / "build/Cinematics"
work.mkdir(exist_ok=True, parents=True)
block = 64 * 1024**2

def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()

def fetch(spec, workers, direct=False):
    name, size, expected = spec["file"], spec["bytes"], spec["sha256"]
    assert name.endswith(".safetensors") and not Path(name).is_absolute() and ".." not in Path(name).parts
    path = destination / name
    url = "https://huggingface.co/{}/resolve/{}/{}".format(config["source"], config["revision"], name)
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.exists():
        if path.stat().st_size!=size or digest(path)!=expected:
            raise ValueError("Unexpected local file, kept unchanged: "+name)
        print("Verified existing",name,flush=True)
        return
    partial = work / (expected+".partial")
    journal = work / (expected+".ranges")
    done = set()
    if partial.exists() and journal.exists() and partial.stat().st_size==size:
        done = {int(x) for x in journal.read_text().splitlines() if x.isdigit()}
    else:
        with partial.open("wb") as f:
            f.truncate(size)
        journal.write_text("")
    def segment(begin):
        end = min(size, begin+block)
        for attempt in range(8):
            if attempt:
                time.sleep(min(10,attempt))
            received = 0
            cmd = ["curl.exe","-q","--silent","--show-error","--fail","--location","--proto","=https",
                   "--connect-timeout","10","--max-time","150","--speed-time","18","--speed-limit","256000",
                   "--range",f"{begin}-{end-1}",url]
            if direct:
                cmd[2:2] = ["--noproxy","*"]
            with subprocess.Popen(cmd,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL) as process:
                with partial.open("r+b") as stream:
                    stream.seek(begin)
                    while chunk:=process.stdout.read(262144):
                        received+=len(chunk)
                        if received>end-begin:
                            process.kill()
                            raise RuntimeError("Range ignored by remote for "+name)
                        stream.write(chunk)
                if process.wait()==0 and received==end-begin:
                    return begin,received
        raise RuntimeError(f"Retry limit for {name} offset {begin}")
    todo = [x for x in range(0,size,block) if x not in done]
    print("Fetch",name, "remaining ranges",len(todo),flush=True)
    start=time.monotonic()
    received=0
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool, journal.open("a") as log:
        for i,future in enumerate(concurrent.futures.as_completed([pool.submit(segment,x) for x in todo])):
            offset,n=future.result()
            print(offset,file=log,flush=True)
            received+=n
            if i%8==0 or i+1==len(todo):
                print(name.split("/")[-1][:24],i+1,"/",len(todo),round(received/1e6/(time.monotonic()-start),2),"MB/s",flush=True)
    if partial.stat().st_size!=size or digest(partial)!=expected:
        journal.write_text("")
        raise ValueError("Unverified model left unpublished: "+name)
    if path.exists():
        if digest(path)!=expected:
            raise ValueError("Another installer published a different model: "+name)
    else:
        partial.rename(path)
    print("Verified",name,size,flush=True)

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--workers",type=int,choices=range(1,13),default=8)
    parser.add_argument("--direct", action="store_true", help="Bypass explicit HTTP proxy settings for this transfer only")
    parser.add_argument("--pack",choices=("base","control","seed"),default="base")
    parser.add_argument("parts",nargs="*")
    opts=parser.parse_args()
    if opts.pack!="base":
        config=json.loads(Path(__file__).with_name("Finish.json").read_text(encoding="utf-8"))[opts.pack]
        destination=Path(config["folder"])
    for key in opts.parts or config["files"]:
        spec=config["files"][key]
        with (work/(spec["sha256"]+".lock")).open("a+b") as lock:
            if not lock.tell():
                lock.write(b"0")
                lock.flush()
            lock.seek(0)
            msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
            fetch(spec,opts.workers,opts.direct)
