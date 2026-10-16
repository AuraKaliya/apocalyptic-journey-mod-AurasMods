"""Extract the installed game's font and Canvas settings for local UI acceptance."""

import argparse
import hashlib
import json
from pathlib import Path

import UnityPy


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-data", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    game_data = args.game_data.resolve()
    output = args.output.resolve()
    if output.is_relative_to(game_data.parent):
        raise ValueError("UI fixtures must stay outside the installed game.")
    source = game_data / "data.unity3d"
    if not source.is_file():
        source = game_data / "resources.assets"
    if not source.is_file():
        raise FileNotFoundError("Installed native resources are missing: data.unity3d/resources.assets")
    env = UnityPy.load(str(source))
    font_rows = []
    scalers = []
    script_ids = set()
    output.mkdir(parents=True, exist_ok=True)
    font_name = "HarmonyOS_Sans_SC_Medium Fallback"
    font_bytes = None
    font_source = None
    for obj in env.objects:
        if obj.type.name == "MonoScript":
            script = obj.read()
            if script.m_ClassName == "CanvasScaler":
                script_ids.add(obj.path_id)
    font_sources = [source, *sorted((game_data / "StreamingAssets" / "aa").rglob("fonts*.bundle"))]
    for container in font_sources:
        font_env = env if container == source else UnityPy.load(str(container))
        for obj in font_env.objects:
            if obj.type.name != "Font":
                continue
            font = obj.read()
            raw = bytes(font.m_FontData)
            font_rows.append({"name": font.m_Name, "bytes": len(raw)})
            if font.m_Name == font_name and raw:
                if font_bytes is not None and font_bytes != raw:
                    raise RuntimeError(f"Ambiguous native fallback font in {container}")
                font_bytes, font_source = raw, container
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        try:
            behaviour = obj.read()
            if behaviour.m_Script.path_id not in script_ids:
                continue
            script = behaviour.m_Script.read()
            if script.m_ClassName != "CanvasScaler":
                continue
            data = obj.read_typetree()
            scalers.append({
                "name": behaviour.m_GameObject.read().m_Name,
                "mode": data.get("m_UiScaleMode"),
                "referenceResolution": data.get("m_ReferenceResolution"),
                "match": data.get("m_MatchWidthOrHeight"),
            })
        except (AttributeError, KeyError, ValueError):
            continue
    if font_bytes is None or font_source is None:
        raise RuntimeError(f"Native source font unavailable; found {font_rows}")
    (output / "HostFont.ttf").write_bytes(font_bytes)
    with (game_data / "Managed" / "Witch.dll").open("rb") as stream:
        managed_hash = hashlib.file_digest(stream, "sha256").hexdigest()
    metadata = {"witchSha256": managed_hash, "font": font_name,
                "fontSource": str(font_source.relative_to(game_data)),
                "fontSha256": hashlib.sha256(font_bytes).hexdigest(),
                "fontRole": "installed CJK fallback source", "layoutSource": source.name, "scalers": scalers}
    (output / "host-ui.json").write_text(json.dumps(metadata, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(metadata, ensure_ascii=False))


if __name__ == "__main__":
    main()
