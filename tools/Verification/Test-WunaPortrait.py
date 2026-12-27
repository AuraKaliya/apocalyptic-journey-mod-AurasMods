"""Check the packaged career model against the installed game's Cubism Core, without starting Unity."""
import argparse
from bisect import bisect_right
from contextlib import nullcontext
import ctypes as c
import json
import math
import os
from pathlib import Path
import struct

from WunaSeams import Seams


def require(condition, message):
    if not condition:
        raise ValueError(message)


def aligned_buffer(size):
    buffer = c.create_string_buffer(size + 63)
    return buffer, (c.addressof(buffer) + 63) & ~63


def check(root, core, reference, starlake=False, invitation=False, moon_tide=False):
    single_atlas = starlake or invitation or moon_tide
    api = c.CDLL(str(core.resolve(strict=True)))
    ptr, number, real = c.c_void_p, c.c_int, c.c_float

    def fn(name, result, *args):
        function = getattr(api, "csm" + name)
        function.argtypes, function.restype = args, result
        return function

    def read(relative):
        return json.loads((root / relative).read_text(encoding="utf-8"))

    refs = read("Columbina-Scene.model3.json" if moon_tide else "Olimya.model3.json" if invitation else "Loneer.model3.json" if starlake else "Wuna.model3.json")["FileReferences"]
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
    require(tuple(canvas) == poster == ((2976, 1674) if moon_tide else (2848, 1602) if invitation else (1792, 1008) if starlake else (2400, 1350)) and ppu.value > 0, "Expected full scene")
    require(len(refs["Textures"]) == (1 if single_atlas else 2) and all((root / file).is_file() for file in refs["Textures"]),
            "Missing scene atlas")
    parameters, drawables = ids("Parameter"), ids("Drawable")
    values = array("ParameterValues", real)
    lower, upper = array("ParameterMinimumValues", real), array("ParameterMaximumValues", real)
    counts = array("DrawableVertexCounts", number)
    vertices = array("DrawableVertexPositions", c.POINTER(real))
    opacities = array("DrawableOpacities", real)
    order = array("RenderOrders", number)
    update = fn("UpdateModel", None, ptr)
    meta = idle["Meta"]
    require(meta["Loop"] and meta["Duration"] == 12 and meta["Fps"] == 60, "Expected 12s looping idle")
    require((len(drawables), len(parameters)) == ((229, 106) if moon_tide else (114, 104) if invitation else (148, 222) if starlake else (187, 184)), "Unexpected scene mesh or parameter count")
    require(set(array("DrawableTextureIndices", number)[:len(drawables)]) == set(range(len(refs["Textures"]))), "Unused texture page")
    require(set(parameters) == {curve["Id"] for curve in idle["Curves"]}, "Motion references differ")
    tracks = {}
    for curve in idle["Curves"]:
        index = parameters.index(curve["Id"])
        raw = curve["Segments"]
        times, samples = raw[::3], raw[1::3]
        require(curve["Target"] == "Parameter" and len(raw) >= 5 and len(raw) % 3 == 2
                and not any(raw[2::3]), "Expected linear parameter tracks")
        require(times[0] == 0 and times[-1] == meta["Duration"]
                and all(a < b for a, b in zip(times, times[1:])), "Unexpected keyframe times")
        require(all(lower[index] - 1e-5 <= x <= upper[index] + 1e-5 for x in samples), curve["Id"])
        tracks[index] = times, samples
    points = sum(len(times) for times, _ in tracks.values())
    require(len(tracks) == len(idle["Curves"]) == meta["CurveCount"] and points == meta["TotalPointCount"]
            and points - len(tracks) == meta["TotalSegmentCount"], "Inconsistent motion metadata")
    kinds = array("ParameterTypes", number)
    pairs = [(parameters.index(name[:-5]), i) for i, name in enumerate(parameters) if name.endswith("Blend")]
    require(len(pairs) == (10 if moon_tide else 9 if invitation else 7 if starlake else 37) and all(kinds[a] == 0 and kinds[b] == 1 and tracks[a] == tracks[b] for a, b in pairs),
            "Normal and blend-shape axes must be independent and receive identical motion")

    # P07 authoring positions in canvas pixels. Loop continuity alone also passes on the broken export.
    def check_pose():
        landmarks = {70: (1240.4, 355.2, 1383.6, 512.9), 68: (1327.7, 405, 1411.2, 482),
                     71: (1054.8, 331.6, 1302, 618), 72: (1217.7, 470.1, 1327.4, 607.6),
                     142: (849.8, 581, 1562.9, 1054.3),
                     66: (1250.8, 455.7, 1577.4, 655.4), 30: (981.5, 479.1, 1135.6, 673.2),
                     83: (1142.5, 1049.4, 1258.1, 1264.9), 85: (1066.1, 704.2, 1232.1, 1095),
                     185: (844.2, 43, 1554.8, 1304.2), 186: (-.4, -.7, 2400.4, 1350.7)}
        for layer, bounds in landmarks.items():
            k = drawables.index("ArtMeshLayer" + str(layer))
            xy = vertices[k][:2 * counts[k]]
            x = [origin[0] + v * ppu.value for v in xy[::2]]
            y = [origin[1] - v * ppu.value for v in xy[1::2]]
            actual = (min(x), min(y), max(x), max(y))
            require(max(abs(a-b) for a, b in zip(actual, bounds)) < .15, f"Misplaced mesh {layer}: {actual}")

    def reference_ids():
        def text():
            return reference.read(struct.unpack(">H", reference.read(2))[0]).decode()
        count, = struct.unpack(">i", reference.read(4))
        ids = [(drawables.index(text()), text()) for _ in range(count)]
        require(sorted(k for k, _ in ids) == list(range(len(drawables))), "Mesh set changed")
        return ids

    def compare(frame):
        depth = []
        maximum = 0
        scale, cx, cy = ppu.value, origin[0], origin[1]
        for k, label in layers:
            alpha, z, size = struct.unpack(">ffi", reference.read(12))
            require(size == 2 * counts[k], f"Topology changed for {label}")
            require(abs(opacities[k] - alpha) < .001, f"Opacity changed for {label} at {frame}")
            depth.append((z, k))
            # PSD2Live's IR stores upward-positive coordinates relative to the top-left corner.
            source = struct.unpack(f">{size}f", reference.read(size * 4))
            points = vertices[k][:size]
            error = max(abs(value * scale + (cx if i % 2 == 0 else -cy) - source[i])
                        for i, value in enumerate(points))
            require(error < .1, f"{label} at frame {frame}: {error:.3f}px from source")
            maximum = max(maximum, error)
        require(all(order[k] == i for i, (_, k) in enumerate(sorted(depth))), f"Draw order changed at {frame}")
        return maximum

    def snapshot():
        return [(opacities[k], vertices[k][:2 * counts[k]]) for k in range(len(drawables))]

    update(model)
    if single_atlas and not moon_tide:
        # The exporter approximates Screen on known materials with ordinary
        # alpha and a screen tint. Check the MOC, independently of its poster.
        flags = array("DrawableConstantFlags", c.c_ubyte)
        require(all(flags[i] & 3 == 0 for i in range(len(drawables))), "Portrait additive overexposure")
        tints = array("DrawableScreenColors", real)
        lit = [i for i in range(len(drawables)) if max(tints[4*i:4*i+3]) > .08]
        if invitation:
            # Six articulated butterflies already animate their own screen colours.
            # Only the 48 Screen layers converted during export have a fixed tint.
            wings = {f"ArtMeshLayer{n}" for n in range(69, 75)}
            lit = [i for i in lit if drawables[i] not in wings]
        require(len(lit) == (48 if invitation else 108), f"Missing calibrated highlights: {len(lit)}")
        light_rgb = {i: tints[4*i:4*i+3] for i in lit}
        probes = ([(12, (.38, .22, .48)), (14, (.27, .25, .38)), (17, (.77, .62, .44))] if invitation else
                  [(10, (.73, .75, .85)), (17, (.92, .79, .77)), (19, (.81, .77, .81))])
        for index, rgb in probes:
            i = drawables.index(f"ArtMeshLayer{index}")
            require(max(abs(tints[4*i+j] - v) for j, v in enumerate(rgb)) < .001, f"Light tint on mesh {index}")
    seams = None if single_atlas else Seams([root / name for name in refs["Textures"]], array, drawables,
                  counts, vertices, origin, ppu.value)
    frames = round(meta["Duration"] * meta["Fps"])
    face = drawables.index("ArtMeshLayer5" if invitation else "ArtMeshLayer4" if starlake else "ArtMeshFace")
    movement = 0
    layers = reference_ids() if reference else []
    maximum = 0
    for frame in range(frames + 1):
        t = frame / meta["Fps"]
        for index, (times, samples) in tracks.items():
            j = min(len(times) - 1, bisect_right(times, t))
            weight = (t - times[j-1]) / (times[j] - times[j-1])
            values[index] = samples[j-1] + weight * (samples[j] - samples[j-1])
        update(model)
        if single_atlas and not moon_tide:
            for i, rgb in light_rgb.items():
                require(all(abs(tints[4*i+j] - v) < .001 for j, v in enumerate(rgb)),
                        f"Light tint changed on {drawables[i]} at frame {frame}")
        if seams:
            seams.check(vertices, frame)
        if frame == 0:
            first = snapshot()
            if moon_tide:
                info = read(refs["DisplayInfo"])
                labels = {m["Id"]: m["Name"] for m in info["Drawables"]}
                require(not any(key.startswith("ParamEye") for key in parameters) and
                        {labels[m] for m in drawables} >= {"EyeLashL", "EyeLashR"}, "Expected closed lashes")
            elif single_atlas:
                eyes = [(5, 1458, 289), (10, 1407, 296)] if invitation else [(4, 900, 208), (8, 871, 210)]
                for layer, x, y in eyes:
                    name = f"ArtMeshLayer{layer}"
                    i = drawables.index(name)
                    xy = vertices[i][:2 * counts[i]]
                    require(abs(origin[0] + sum(xy[::2]) * ppu.value / counts[i] - x) < 25 and
                            abs(origin[1] - sum(xy[1::2]) * ppu.value / counts[i] - y) < 25, "Eye placement")
            else:
                check_pose()
        if reference:
            maximum = max(maximum, compare(frame))
        if moon_tide:
            for alpha, xy in snapshot():
                require(math.isfinite(alpha) and all(map(math.isfinite, xy)), "Non-finite mesh values")
        y = vertices[face][1]
        require(math.isfinite(y), "Invalid face position")
        movement = max(movement, abs(y - first[face][1][1]) * ppu.value)
    require(movement > 1 and snapshot() == first, "Idle must move and meet at the loop boundary")
    if reference:
        require(not reference.read(1), "Unexpected trailing reference frames")
        print(f"PASS portrait source vs Core: {frames + 1} poses, {sum(counts[:len(drawables)])} vertices each, "
              f"max axis error {maximum:.4f}px, opacity and draw order")

    if moon_tide:
        for control in ("ParamSigh", "ParamHighWrist", "ParamNearAnkle", "ParamScarf",
                        "ParamBeatL", "ParamBeatR", "ParamMeadow", "ParamRipple"):
            index = parameters.index(control)
            original = values[index]
            values[index] = upper[index]
            update(model)
            require(snapshot() != first, "No response to " + control)
            values[index] = original
        print(f"PASS MoonTide {poster}, {len(drawables)} drawables, {len(parameters)} tracks, "
              f"{frames+1} samples, loop, closed lashes, limbs, doves, flowers and water")
        return
    if seams:
        seams.report()
    irises = ({"ArtMeshLayer4", "ArtMeshLayer9"} if invitation else
              {"ArtMeshLayer3", "ArtMeshLayer7"} if starlake else {"ArtMeshLayer40", "ArtMeshLayer44"})
    for axis, parameter in enumerate(("ParamEyeBallX", "ParamEyeBallY")):
        index = parameters.index(parameter)
        original = values[index]
        values[index] = upper[index]
        update(model)
        posed = snapshot()
        changed = {drawables[i] for i, (a, b) in enumerate(zip(first, posed)) if a != b}
        require(changed == irises, "Gaze must affect exactly the two irises")
        for name in irises:
            i = drawables.index(name)
            delta = (posed[i][1][axis] - first[i][1][axis]) * ppu.value
            require(delta > 1, f"{parameter} did not move {name} along the expected axis")
        values[index] = original
    print(f"PASS Cubism Core {fn('GetVersion', number)():#x}, {poster}, {len(drawables)} drawables, "
          f"{len(parameters)} tracks, {points} keys, {frames + 1} samples, loop seam and both gaze axes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    model = parser.add_mutually_exclusive_group()
    model.add_argument("--starlake", action="store_true")
    model.add_argument("--invitation", action="store_true")
    model.add_argument("--moon-tide", action="store_true")
    parser.add_argument("--reference", type=Path, help="poses.bin from Export.ps1 -Reference")
    parser.add_argument("--root", type=Path)
    parser.add_argument("--core", type=Path, default=Path(os.environ.get("ProgramFiles(x86)", "C:/Program Files (x86)")) /
                        "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/"
                        "Plugins/x86_64/Live2DCubismCore.dll")
    args = parser.parse_args()
    if not args.root:
        skin = ("Columbina/Skins/MoonTide" if args.moon_tide else
                "Olimya/Skins/Invitation" if args.invitation else
                "Loneer/Skins/Starlake" if args.starlake else "Wuna/Skins/WhiteSun")
        args.root = Path(__file__).resolve().parents[2] / "dist/Terrias/Resources/Characters" / skin / "Live2D"
    with args.reference.open("rb") if args.reference else nullcontext() as reference:
        check(args.root, args.core, reference, args.starlake, args.invitation, args.moon_tide)
