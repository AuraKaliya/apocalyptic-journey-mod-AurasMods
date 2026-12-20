"""Review receipts for a particular board and pair of clips. No intake into a release."""
import argparse
import json
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))
from H3Assets import digest, REPORT
from H3Workflows import save

RULES=json.loads(Path(__file__).with_name("Quality.json").read_text(encoding="utf8"))


def blank(key):
    return dict(board=key, raw=dict(reviewer="", sha256="", effectsOff=False, readable=False,
                blockers={k:None for k in RULES["blockers"]}),
                final=dict(reviewer="", sha256="", blockers={k:None for k in RULES["blockers"]},
                scores={k:None for k in RULES["scores"]}, windows={k:None for k in RULES["windows"]},
                audio=None))


def cleared(item, expected):
    flags=item["blockers"]
    return (bool(item["reviewer"].strip()) and bool(expected) and item["sha256"]==expected
            and set(flags)==set(RULES["blockers"]) and all(flag is False for flag in flags.values()))


def action_cleared(item, raw):
    return cleared(item,raw) and item["effectsOff"] is True and item["readable"] is True


def assess(record, key, raw, final):
    if record["board"] != key:
        return "重新审阅分镜"
    b=record["final"]
    if not action_cleared(record["raw"],raw):
        return "退回无特效动作"
    if (not cleared(b,final) or b["audio"] not in RULES["sound"]
            or any(b["windows"].get(k) is not True for k in RULES["windows"])):
        return "退回合成检查"
    scores=b["scores"]
    if set(scores)!=set(RULES["scores"]) or any(type(v) is not int or not 0<=v<=RULES["scores"][k]
                                               for k,v in scores.items()):
        return "评分缺失或超出范围"
    return "待开发者确认" if sum(scores.values())>=RULES["line"] else "未达到验收线"


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("shot")
    parser.add_argument("--record",type=Path)
    parser.add_argument("--screening",action="store_true",help="Blank review for a two-second character performance")
    parser.add_argument("--raw",type=Path)
    parser.add_argument("--final",type=Path)
    args=parser.parse_args()
    folder=REPORT.parent/"Direction"
    boards=json.loads((folder/"Boards.json").read_text(encoding="utf8"))
    key=next(item["revisionKey"] for item in boards if item["id"]==args.shot)
    if args.screening:
        if args.shot not in ("Amilia","Prayer") or args.record or args.raw or args.final:
            parser.error("Use --screening with one character and no review files")
        from H3Assets import ROOT
        directory=folder.parent/"Performance"
        path=directory/(args.shot+".json")
        edit=json.loads(path.read_text(encoding="utf8"))
        screening=ROOT/"build/gui/SkillCinematics/Performance"
        record=blank(key)
        record["raw"]["sha256"]=digest(screening/(args.shot+"-Action.mp4"))
        record["screening"]=dict(reviewer="",notes="",edit=digest(path),sha256=digest(screening/(args.shot+".mp4")))
        if (edit["artwork"]!=key or record["raw"]["sha256"]!=edit["variants"]["Action"]["sha256"]
                or record["screening"]["sha256"]!=edit["sha256"]):
            parser.error("Stale performance")
        save(directory/(args.shot+".blank.json"),record)
    elif args.record:
        if not args.raw or not args.final:
            parser.error("Supply both review clips")
        data=json.loads(args.record.read_text(encoding="utf8"))
        print(assess(data,key,digest(args.raw),digest(args.final)))
    else:
        save(folder/(args.shot+".blank.json"),blank(key))
