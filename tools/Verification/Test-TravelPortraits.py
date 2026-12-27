"""Verify the nine stage companions with the installed Cubism runtime."""
import argparse
import ctypes as c
import json
import math
from pathlib import Path
import struct




def require(condition, message):
    if not condition:
        raise ValueError(message)


def aligned_buffer(size):
    buffer = c.create_string_buffer(size + 63)
    return buffer, (c.addressof(buffer) + 63) & ~63


def check(root, core):
    api = c.CDLL(str(core.resolve(strict=True)))
    ptr, number, real = c.c_void_p, c.c_int, c.c_float

    def fn(name, result, *args):
        function = getattr(api, "csm" + name)
        function.argtypes, function.restype = args, result
        return function

    def read(relative):
        return json.loads((root / relative).read_text(encoding="utf-8"))

    refs = read("Model.model3.json")["FileReferences"]
    idle = read(refs["Motions"]["Idle"][0]["File"])
    moc = (root / refs["Moc"]).read_bytes()
    # Keep both Python buffers alive while using the native views into their storage.
    moc_buffer, addr = aligned_buffer(len(moc))
    c.memmove(addr, moc, len(moc))
    require(fn("HasMocConsistency", number, ptr, number)(addr, len(moc)), "Moc consistency failed")
    revived = fn("ReviveMocInPlace", ptr, ptr, number)(addr, len(moc))
    require(revived, "Moc revival failed")
    size = fn("GetSizeofModel", number, ptr)(revived)
    model_buffer, memory = aligned_buffer(size)
    model = fn("InitializeModelInPlace", ptr, ptr, ptr, number)(revived, memory, size)
    require(model, "Model initialization failed")

    def array(name, kind):
        return fn("Get" + name, c.POINTER(kind), ptr)(model)

    def ids(kind):
        count = fn("Get" + kind + "Count", number, ptr)(model)
        return [s.decode() for s in array(kind + "Ids", c.c_char_p)[:count]]

    canvas, origin, ppu = (real * 2)(), (real * 2)(), real()
    fn("ReadCanvasInfo", None, ptr, ptr, ptr, ptr)(model, canvas, origin, c.byref(ppu))
    with (root / "Poster.png").open("rb") as image:
        poster = struct.unpack(">II", image.read(24)[16:24])
    require(tuple(canvas) == poster and ppu.value > 0, "Poster and rig canvas differ")
    require(refs["Textures"] == ["Atlas.png"] and (root / "Atlas.png").is_file(), "Missing atlas")
    parameters, art = ids("Parameter"), ids("Drawable")
    values = array("ParameterValues", real)
    lengths = array("DrawableVertexCounts", number)
    positions = array("DrawableVertexPositions", c.POINTER(real))
    opacity = array("DrawableOpacities", real)
    update = fn("UpdateModel", None, ptr)
    def pose():
        update(model)
        require(all(opacity[k] > .98 for k in range(len(art))), "Invisible surface")
        return [v for k in range(len(art)) for v in positions[k][:2 * lengths[k]]]
    meta = idle["Meta"]
    require(meta["Loop"] and meta["Duration"] == 6 and meta["CurveCount"] == 4, "Idle metadata")
    curves = {parameters.index(item["Id"]): item["Segments"] for item in idle["Curves"]}
    require(len(curves) == 4 and art, "Motion targets")
    motion = 0
    for frame in range(97):
        for index, segments in curves.items():
            require(len(segments) == 290 and abs(segments[3*frame] - frame/16) < .001, "Idle samples")
            values[index] = segments[3*frame+1]
        now = pose()
        if frame == 0:
            first = now
        require(all(map(math.isfinite, now)), "Invalid vertex")
        motion = max(motion, max(abs(x-y) for x,y in zip(now,first)) * ppu.value)
    require(first == now and motion > 1, "Missing deformation or open loop")
    if root.name == "Olimya":
        require(len(art) == 3, "Expected separate figure, pendant and coin")
        for name in ("ParamAttentionX","ParamAttentionY","ParamOffer"):
            index = parameters.index(name)
            values[index] = 1
            changed = pose()
            require(max(abs(x-y) for x,y in zip(changed,first)) * ppu.value > 1, "No reaction to " + name)
            values[index] = 0
    print(f"{root.name} {poster} {len(parameters)} parameters, {motion:.1f}px motion, closed loop")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--core", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    for actor in ("Olimya","Raven","ChestCat","Nightmare","MageCat","Krisna","Dusk","ClayDoll","SandroneCat"):
        check(args.root / actor, args.core)
