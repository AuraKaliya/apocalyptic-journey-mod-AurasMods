"""Protect user-edited local files and check the exact Comfy weight revision before use."""
import hashlib
import json
import msvcrt
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = json.loads(Path(__file__).with_name("H3.json").read_text(encoding="utf-8"))
MODELS = Path(SPEC["folder"])
HOME = ROOT/"build/Cinematics/H3"
REPORT = ROOT/"build/reports/SkillCinematics/H3"
WORKFLOWS = HOME/"user/default/workflows"

def acquire():
    HOME.mkdir(exist_ok=True,parents=True)
    handle=(HOME/"session.lock").open("a+b")
    if not handle.tell():
        handle.write(b"0")
        handle.flush()
    handle.seek(0)
    try:
        msvcrt.locking(handle.fileno(),msvcrt.LK_NBLCK,1)
    except OSError:
        handle.close()
        raise RuntimeError("This workspace already has an active H3 session. Close it before running another.")
    return handle

def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()

def verified(keys=None,force=False):
    REPORT.mkdir(parents=True,exist_ok=True)
    receipt=REPORT/"Weights.json"
    previous=json.loads(receipt.read_text(encoding="utf-8")) if receipt.is_file() else {}
    result={}
    for key in keys or SPEC["files"]:
        spec=SPEC["files"][key]
        path=(MODELS/spec["file"]).resolve(strict=True)
        if not path.is_relative_to(MODELS.resolve(strict=True)):
            raise ValueError("Unexpected model location: "+str(path))
        def identity():
            stat=path.stat()
            return dict(id=stat.st_ino,bytes=stat.st_size,mtime=stat.st_mtime_ns,path=str(path),
                        revision=SPEC["revision"],sha256=spec["sha256"])
        info=identity()
        if info["bytes"]!=spec["bytes"]:
            raise ValueError("Incomplete model: "+key)
        if force or previous.get(key)!=info:
            if digest(path)!=spec["sha256"] or identity()!=info:
                raise ValueError("Model checksum mismatch: "+key)
            print("Verified SHA-256",key,flush=True)
        result[key]=info
    previous.update(result)
    stage=receipt.with_suffix(".tmp")
    stage.write_text(json.dumps(previous,indent=2),encoding="utf-8")
    stage.replace(receipt)
    return result

def preserve(file,data):
    """Keep an edited preset or import. Install changed generated content beside it."""
    if file.exists():
        old=file.read_bytes()
        if old==data or (file.suffix in {".json",".yaml"} and old.replace(b"\r\n",b"\n")==data):
            return file
        file=file.with_stem(file.stem+"-"+hashlib.sha256(data).hexdigest()[:12])
        if file.is_file() and file.read_bytes()==data:
            return file
    with file.open("xb") as dest:
        dest.write(data)
    return file

if __name__=="__main__":
    with acquire():
        weights=verified(force=True)
        print(len(weights),sum(w["bytes"] for w in weights.values()))
