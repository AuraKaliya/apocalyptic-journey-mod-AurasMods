"""Disable only the single-instance launcher flag in an owned acceptance copy."""
import hashlib
import json
import os
from pathlib import Path
import sys
import uuid

def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest().upper()


def prepare(fixture_data: Path, source_data: Path) -> None:
    fixture_data = fixture_data.resolve(strict=True)
    source_data = source_data.resolve(strict=True)
    marker = fixture_data.parent / "acceptance-fixture.json"
    mapping = json.loads(marker.read_text(encoding="utf-8-sig"))
    if Path(mapping["gameData"]).resolve() != fixture_data or fixture_data == source_data:
        raise ValueError("Only an owned isolated fixture may change its launch settings.")
    target = fixture_data / "boot.config"
    original = target.read_bytes()
    source = (source_data / "boot.config").read_bytes()
    if original != source:
        raise ValueError("The fixture must still match the untouched native input.")
    lines = original.splitlines(keepends=True)
    removed = [line for line in lines if line.startswith(b"single-instance=")]
    if len(removed) != 1:
        raise ValueError("Expected exactly one native single-instance boot option.")
    output = b"".join(line for line in lines if not line.startswith(b"single-instance="))
    temporary = target.with_name(target.name + ".parallel-" + uuid.uuid4().hex + ".tmp")
    temporary.write_bytes(output)
    # Atomic replacement breaks the fixture's hard link; never modify it in place.
    os.replace(temporary, target)
    if (source_data / "boot.config").read_bytes() != source:
        raise ValueError("Original native input changed.")
    receipt = {"field": "boot.config:single-instance",
               "originalSha256": digest(source), "fixtureSha256": digest(output),
               "removedOptions": 1, "originalUnchanged": True}
    (Path(mapping["reportDirectory"]) / "native-startup-override.json").write_text(
        json.dumps(receipt, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    prepare(Path(sys.argv[1]), Path(sys.argv[2]))
