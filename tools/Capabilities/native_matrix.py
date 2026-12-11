"""Read the native coverage tables. The published catalog never needs the private game sources."""
import re
import native_sources

DIRECTIONS = "读取 判断 预览 执行 观察 输入变换 内容管理 流程扩展 策略注册 结果追溯".split()
STATES = dict(zip("全部缺待内—", ["限定范围完整", "部分覆盖", "缺少接入", "待核", "内部", "不适用"]))


def require(ok, detail):
    if not ok:
        raise ValueError(f"Native coverage: {detail}")


def table(text, title, header):
    section = text.split("## " + title + "\n", 1)[1].split("\n## ", 1)[0]
    rows = [[s.strip() for s in line.strip("|").split("|")]
            for line in section.splitlines() if line.startswith("|")]
    require(rows[0] == header and len(rows) > 2, title)
    seen = set()
    for row in rows[2:]:
        require(len(row) == len(header) and all(row) and row[0] not in seen, row)
        seen.add(row[0])
        yield row


def load(root, doc, abilities, version):
    text = doc.read_text(encoding="utf-8")
    build = re.search(r"Steam 构建 (\d+)", text)[1]
    baseline = re.search(r"Core (\d+\.\d+\.\d+)\*\*", text)[1]
    require(tuple(map(int, version.split(".")[:3])) >= tuple(map(int, baseline.split("."))),
            "compiled contracts predate the matrix")
    profiles = dict(table(text, "范围规则", ["范围", "所有者、窗口、退出和失败"]))
    lookup = {}
    for item in abilities.values():
        item["nativeRows"] = []
        if item["provider"] == "Core":
            lookup.setdefault(item["localId"], []).append(item)
    rows = {}
    for key, title, profile, anchors, code, note in table(text, "原生入口与消费边界",
            ["编号", "场景", "范围", "原生定位", "Core 相关实现", "输入、实际消费及边界"]):
        require(re.fullmatch(r"[A-Z]\d\d-\d{2,}", key) and profile in profiles, key)
        source = (doc.parent / re.fullmatch(r"\[.+?\]\((.+?)\)", code)[1]).resolve()
        require(source.is_file(), source)
        native = anchors.split("、")
        require(all(re.fullmatch(r"[\w.]+\.\w+@[1-9]\d*", n) for n in native), anchors)
        rows[key] = dict(id=key, title=title, profile=profile, scope=profiles[profile],
                         native=native, source=source.relative_to(root).as_posix(), note=note,
                         evidence="静态定位", runtime="按会话解析", directions=[], references=[])
    for key, *cells in table(text, "方向与接口映射", ["编号", *DIRECTIONS]):
        require(key in rows, key)
        row = rows[key]
        for direction, cell in zip(DIRECTIONS, cells):
            mark, body = cell[0], cell[1:]
            names = re.findall(r"\x60([\w.]+)\x60", body)
            require(mark in STATES and "、".join(chr(96)+n+chr(96) for n in names) == body
                    and len(names) == len(set(names)), (key, cell))
            refs = []
            for name in names:
                require(len(lookup.get(name, [])) == 1, (key, name))
                item = lookup[name][0]
                if key not in item["nativeRows"]:
                    item["nativeRows"].append(key)
                    row["references"].append(item["id"])
                refs.append(dict(id=item["id"], compiled=bool(item["contractVersion"]),
                                 sdk=item["anchor"], sdkSource=item["source"]))
            require(mark not in "全部" or refs, (key, direction))
            require(mark not in "内—" or not refs, (key, direction))
            require(mark != "全" or all(r["compiled"] or r["sdk"] for r in refs), (key, direction))
            row["directions"].append(dict(name=direction, state=STATES[mark], refs=refs))
        row["review"] = "扩展" if row["profile"] == "扩展" else (
            "有缺口" if any(c[0] in "部缺待" for c in cells) else "限定范围")
    require(all(r["directions"] for r in rows.values()), "missing direction row")
    missing = [a["id"] for a in abilities.values() if a["provider"] == "Core"
               and a["area"] == "Cards" and not a["nativeRows"]]
    require(not missing, missing)
    return dict(document=doc.relative_to(root).as_posix(), gameBuild=build, reviewedCore=baseline,
                assemblies=["Witch.dll", "Witch.Core.dll", "AllScripts.dll"],
                sources=native_sources.scan(root, build, rows.values()),
                domain="B04", coverage="部分覆盖", directions=DIRECTIONS,
                states=list(STATES.values()), rows=list(rows.values()))
