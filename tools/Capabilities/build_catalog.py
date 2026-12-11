"""Combine the authored domain index with compiled contracts and SDK evidence. Offline only."""
import json
import native_matrix
import re
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
OUT = ROOT / "outputs/capability-study"
DOC = ROOT / "docs/Core/架构/业务能力库.md"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_index(text, search):
    groups, abilities = [], {}
    category = None
    for line in text.splitlines():
        if line.startswith("### ") and " · " in line:
            category, area = line[4:].split(" · ")
        elif line.startswith("#### "):
            provider, domain, scope = line[5:].split(" · ")
            group = dict(provider=provider, domain=domain, category=category, scope=scope)
            groups.append(group)
        elif line.startswith("| ") and " \x60" in line:
            kind, level, name, title, status, link = [v.strip() for v in line.strip("|").split("|")]
            name = name.strip("\x60")
            identity = f"{provider}/{kind}/{name}"
            require(identity not in abilities, f"Duplicate {identity}")
            source = anchor = ""
            if link != "—":
                anchor, path = re.fullmatch(r"\[(.*?)\]\((.*?)\)", link).groups()
                file = (DOC.parent / path).resolve()
                require(file.is_file(), path)
                source = file.relative_to(ROOT).as_posix()
            abilities[identity] = dict(id=identity, provider=provider, domain=domain, area=area,
                category=category, kind=kind, localId=name, title=title, scopeHint=scope,
                level=int(level[0]), management="管理" in level, evidence=status, anchor=anchor,
                source=source, line=None, nodes=[], status="候选", contractVersion=None,
                aliases=search["aliases"].get(identity, []), example=search["examples"].get(identity))
        elif line and not line.startswith(("#", "|", "<")) and groups:
            group["boundary"] = line
    for key, example in search["examples"].items():
        require(key in abilities and all(k in abilities for k in example["related"]), key)
    require(set(search["aliases"]) <= abilities.keys(), "Stale search alias")
    return groups, abilities


def bind(abilities, bindings):
    seen = set()
    for binding in bindings:
        key = binding["id"]
        require(key in abilities and key not in seen, f"Missing or duplicate contract {key}")
        seen.add(key)
        item = abilities[key]
        require(binding["domain"] == item["area"] and binding["level"] == item["level"],
                f"Review domain or level of {key}")
        item.update(status="已接入", contractVersion=binding["major"], binding=binding, title=binding["title"])
    for binding in bindings:
        source = binding["source"]
        if source:
            require(source in seen and abilities[source]["contractVersion"] == binding["sourceMajor"],
                    f"Missing dependency {source}")


def matches(item, member):
    # Staging and submission share old method names but differ in ownership of commit.
    if item["anchor"] in ("IShopApi.Trade", "IShopApi.RefreshShop"):
        return ("IStagingContext" in member["signature"]) == item["localId"].startswith("Shop.Stage")
    return True


def sdk_links(data, abilities):
    anchors = {}
    for item in abilities.values():
        if item["provider"] == "Core" and item["anchor"]:
            anchors.setdefault(item["anchor"], []).append(item)
    for interface in data["sdk"]:
        interface["serviceKeys"] = [s["key"] for s in data["services"]
                                    if s["type"].split(".")[-1] == interface["id"]]
        for member in interface["members"]:
            key = interface["id"]+"."+member["id"]
            items = [a for a in anchors.get(key, []) if matches(a, member)]
            member["references"] = [a["id"] for a in items]
            if interface["kind"] == "point":
                require(items, f"Unclassified hook {key}")
            for item in items:
                require(item["source"] == interface["path"], f"Stale source link {key}")
                item["line"] = item["line"] or member["line"]
    for items in anchors.values():
        for item in items:
            require(item["line"], f"Missing declaration {item['anchor']}")


def node_links(text, nodes, abilities):
    links = {}
    for line in text.splitlines():
        if line.startswith("| \x60"):
            key, _, targets = [v.strip() for v in line.strip("|").split("|")]
            links[key.strip("\x60")] = targets
    require(set(links) == {n["TypeId"] for n in nodes}, "Review workshop node coverage")
    for node in nodes:
        key = node["TypeId"]
        node["references"] = []
        if links[key] == "仅编辑器":
            continue
        for local in links[key].split("、"):
            items = [a for a in abilities.values() if a["provider"] == "Core" and a["localId"] == local]
            require(len(items) == 1, f"Ambiguous node mapping {key} / {local}")
            items[0]["nodes"].append(key)
            node["references"].append(items[0]["id"])


def main():
    data = read(OUT / "sources.json")
    text = DOC.read_text(encoding="utf-8")
    index, nodes = text.split("## 8　", 1)[1].split("## 9　", 1)
    groups, abilities = read_index(index, read(HERE / "search.json"))
    bind(abilities, data["bindings"])
    sdk_links(data, abilities)
    node_links(nodes.split("## 10　", 1)[0], data["nodes"], abilities)
    coverage = native_matrix.load(ROOT, DOC.with_name("原生业务覆盖矩阵.md"), abilities, data["version"])
    # A new SDK overload is visible as a gap even before a typed key has been designed.
    coverage["sdkMembers"] = [
        dict(interface=service["id"], member=member["id"], signature=member["signature"],
             keys=[key for key in member["references"] if abilities[key]["contractVersion"]])
        for service in data["sdk"] if service["id"] in ("ICombatCardApi", "CombatCardPoints")
        for member in service["members"]]
    data.update(schemaVersion=3, nativeCoverage=coverage, document=DOC.relative_to(ROOT).as_posix(), groups=groups,
                abilities=list(abilities.values()), notice="已接入表示本构建包含声明。运行时仍须按模块、权限和作用域绑定。")
    payload = json.dumps(data, ensure_ascii=False)
    template = (HERE / "browser.html").read_text(encoding="utf-8")
    html = template.replace("__VERSION__", data["version"]).replace("__DATA__", payload.replace("<", r"\u003c"))
    (OUT / "catalog.json").write_text(json.dumps(data, ensure_ascii=False, indent=2)+"\n", encoding="utf-8")
    (OUT / "index.html").write_text(html, encoding="utf-8")
    print(f"Core {data['version']} / {len(abilities)} entries / {len(data['bindings'])} compiled contracts")
    print(OUT / "index.html")


if __name__ == "__main__":
    main()
