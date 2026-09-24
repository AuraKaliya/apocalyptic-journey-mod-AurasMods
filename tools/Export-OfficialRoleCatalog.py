"""Export native role identities from the current game's actual Career bundles."""
from __future__ import annotations

import argparse
import csv
import hashlib
import io
import json
from pathlib import Path

import UnityPy


def sha256(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def export(game_data: Path, version: str, output: Path) -> None:
    root = game_data / "StreamingAssets/aa/StandaloneWindows64/dataconfig_assets_dataconfigs"
    roles: dict[str, dict[str, str]] = {}
    sources = []
    tables = {}
    for kind in ("data", "text"):
        bundles = list((root / kind).glob("career_*.bundle"))
        if len(bundles) != 1:
            raise ValueError(f"Expected one {kind}/career bundle, got {len(bundles)}")
        bundle = bundles[0]
        sources.append({"path": str(bundle.relative_to(game_data)), "sha256": sha256(bundle)})
        found = 0
        for obj in UnityPy.load(str(bundle)).objects:
            if obj.type.name != "TextAsset":
                continue
            asset = obj.read()
            if asset.m_Name.lower() != "career":
                continue
            found += 1
            body = asset.m_Script
            if isinstance(body, bytes):
                body = body.decode("utf-8-sig")
            tables[kind.title()] = hashlib.sha256(body.encode("utf-8")).hexdigest().upper()
            for row in list(csv.DictReader(io.StringIO(body.lstrip("\ufeff"))))[1:]:
                source_id = (row.get("Id") or "").strip()
                identifier = source_id.lstrip("*")
                if not identifier:
                    continue
                identifier = identifier if identifier.startswith("career_") else "career_" + identifier
                item = roles.setdefault(identifier, {"id": identifier, "sourceId": source_id})
                for source, target in (("Name", "name"), ("Title", "title"), ("Character", "character"), ("Animation", "animation")):
                    if source in row:
                        item[target] = row[source] or ""
        if found != 1:
            raise ValueError(f"Expected one Career TextAsset in {bundle}, got {found}")
    document = {"schemaVersion": 1, "runtimeVersion": version,
                "witchSha256": sha256(game_data / "Managed/Witch.dll"),
                "sourceTables": tables, "sourceBundles": sources, "roles": list(roles.values())}
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Exported {len(roles)} native roles from {version}: {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-data", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    export(args.game_data.resolve(), args.version, args.output.resolve())
