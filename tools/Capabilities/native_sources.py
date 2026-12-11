"""Locate static evidence in the optional local decompilation. Never distribute source text."""
from collections import defaultdict
import re

# Include constructors, callers and UI consumers even when they have no public SDK counterpart.
FIELDS = ("FightcardList nascentList usedCardList cardItemList WaitCard createCardQueue "
          "UnCardList enchasedDict cardList CardTopCount").split()
TOKEN = re.compile(r"\b(?:" + "|".join(FIELDS) + r")\b")
MEMBER = re.compile(r"^\s*(?:public|protected|private|internal) [^;{}=\n]*?\b(\w+)\s*\(")
LOOKUP = {"OutDeckUIData": "局外视图数据容器", "ScriptExecutorPlayerInfoWrap": "脚本字段转发",
          "ScriptExecutorWrap": "脚本字段转发"}


def scan(root, build, rows):
    folder = root / "开发参考资料" / "反编译" / build / "游戏程序集"
    result = dict(available=folder.is_dir(), fields=FIELDS, files=[], missing=[])
    if not result["available"]:
        return result
    anchors = defaultdict(list)
    for row in rows:
        for anchor in row["native"]:
            owner, part = anchor.split(".", 1)
            method, number = part.split("@")
            anchors[owner].append((row["id"], method, int(number)))
    located = set()
    for path in sorted(folder.rglob("*.cs")):
        lines = path.read_text(encoding="utf-8-sig").splitlines()
        matches = defaultdict(list)
        for number, line in enumerate(lines, 1):
            for field in set(TOKEN.findall(line)):
                matches[field].append(number)
        related = set()
        if path.parts[len(folder.parts)] in ("Witch", "AllScripts"):
            for identity, method, number in anchors[path.stem]:
                if number > len(lines):
                    continue
                m = MEMBER.match(lines[number-1])
                if m and m[1].removeprefix("_0024Rougamo_") == method:
                    located.add((identity, path.stem, method, number))
                    related.add(identity)
        if matches or related:
            status = "有关联场景" if related else LOOKUP.get(path.stem, "待归类")
            result["files"].append(dict(id=path.relative_to(folder).as_posix(), title=path.stem,
                                        fields=dict(sorted(matches.items())), status=status,
                                        references=sorted(related)))
    expected = {(identity, owner, method, number) for owner, refs in anchors.items()
                for identity, method, number in refs}
    result["missing"] = sorted(expected - located)
    if result["missing"]:
        raise ValueError(f"Review native anchors for {build}: {result['missing']}")
    return result
