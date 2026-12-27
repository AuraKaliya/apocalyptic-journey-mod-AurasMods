"""Read-only authoring diagnostics for one linear Cubism Idle using the game's Core.

Print JSON to stdout. The separate release checker owns role-specific and package
assertions. NumPy is only needed for this offline, all-mesh review.
"""
import argparse
import ctypes as c
import hashlib
import json
import math
import sys
from pathlib import Path

import numpy as np


LIMITS = {"vertexAxisPx": .1, "opacity": .001, "screen": .001, "order": 1}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def asset(root, relative):
    require(not Path(relative).anchor, f"Expected a relative model path: {relative}")
    path = (root / relative).resolve(strict=True)
    require(path.is_relative_to(root) and path.is_file(),
            f"Expected a local model file: {relative}")
    return path


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def tracks_for(motion, parameters):
    meta = motion["Meta"]
    duration, fps = meta["Duration"], meta["Fps"]
    require(meta["Loop"] is True and all(math.isfinite(x) and x > 0 for x in (duration, fps)),
            "Expected a finite, looping Idle")
    count = round(duration * fps)
    require(count > 0 and abs(count - duration * fps) < .001, "Idle duration must span whole frames")
    tracks = {}
    for curve in motion["Curves"]:
        key = curve["Id"]
        require(curve["Target"] == "Parameter" and key in parameters and key not in tracks,
                f"Unsupported, missing or duplicate parameter: {key}")
        raw = curve["Segments"]
        require(len(raw) >= 5 and len(raw) % 3 == 2 and not any(raw[2::3])
                and all(map(math.isfinite, raw)), f"{key}: expected finite linear segments")
        x, y = raw[::3], raw[1::3]
        require(x[0] == 0 and x[-1] == duration and all(a < b for a, b in zip(x, x[1:])),
                f"{key}: incomplete or unordered timeline")
        tracks[key] = (x, y)
    require(tracks and len(tracks) == meta["CurveCount"], "Idle track count mismatch")
    return count, fps, tracks


class Model:
    """Keep the MOC and model buffers alive as long as the NumPy views are used."""

    def __init__(self, entry, core):
        entry = entry.resolve(strict=True)
        root = entry.parent
        refs = read(entry)["FileReferences"]
        group = refs["Motions"]["Idle"]
        require(len(group) == 1, "Expected exactly one Idle")
        motion = asset(root, group[0]["File"])
        moc = asset(root, refs["Moc"])
        textures = [asset(root, name) for name in refs["Textures"]]
        self.files = {p.relative_to(root).as_posix(): digest(p) for p in [entry, motion, moc, *textures]}
        label = {}
        if refs.get("DisplayInfo"):
            info = asset(root, refs["DisplayInfo"])
            self.files[info.relative_to(root).as_posix()] = digest(info)
            label = {item["Id"]: item["Name"] for item in read(info).get("Drawables", [])}
        api = c.CDLL(str(core.resolve(strict=True)))
        ptr, integer, real = c.c_void_p, c.c_int, c.c_float

        def fn(name, result, *args):
            f = getattr(api, "csm" + name)
            f.argtypes, f.restype = args, result
            return f

        def buffer(size):
            require(size > 0, "Empty model")
            storage = c.create_string_buffer(size + 63)
            return storage, (c.addressof(storage) + 63) & ~63

        self.version = hex(fn("GetVersion", c.c_uint)())
        data = moc.read_bytes()
        self.moc, address = buffer(len(data))
        c.memmove(address, data, len(data))
        require(fn("HasMocConsistency", integer, ptr, integer)(address, len(data)), "Invalid MOC")
        source = fn("ReviveMocInPlace", ptr, ptr, integer)(address, len(data))
        require(source, "Unable to read MOC")
        size = fn("GetSizeofModel", integer, ptr)(source)
        self.storage, address = buffer(size)
        self.model = fn("InitializeModelInPlace", ptr, ptr, ptr, integer)(source, address, size)
        require(self.model, "Unable to initialize model")
        self.update = fn("UpdateModel", None, ptr)

        def array(name, kind):
            return fn("Get" + name, c.POINTER(kind), ptr)(self.model)

        def ids(name):
            count = fn("Get" + name + "Count", integer, ptr)(self.model)
            keys = [v.decode() for v in array(name + "Ids", c.c_char_p)[:count]]
            require(keys and len(set(keys)) == len(keys), f"Missing or duplicate {name} IDs")
            return keys

        canvas, origin, ppu = (real * 2)(), (real * 2)(), real()
        fn("ReadCanvasInfo", None, ptr, ptr, ptr, ptr)(self.model, canvas, origin, c.byref(ppu))
        self.canvas, self.origin, self.scale = list(canvas), np.asarray(origin).copy(), ppu.value
        require(self.scale > 0 and min(self.canvas) > 0, "Invalid drawing coordinates")
        self.drawables, self.params = ids("Drawable"), ids("Parameter")
        self.labels = [label.get(d, d) for d in self.drawables]
        self.count, self.fps, curves = tracks_for(read(motion), self.params)
        self.tracks = list(curves)
        self.targets = [self.params.index(key) for key in curves]
        times = np.arange(self.count + 1) / self.fps
        times[-1] = next(iter(curves.values()))[0][-1]  # exact closing key even for rounded FPS
        self.samples = np.array([np.interp(times, x, y) for x, y in curves.values()]).T
        view = np.ctypeslib.as_array
        n = len(self.drawables)
        self.values = view(array("ParameterValues", real), (len(self.params),))
        self.opacity = view(array("DrawableOpacities", real), (n,))
        self.order = view(array("RenderOrders", integer), (n,))
        self.colors = view(array("DrawableScreenColors", real), (n * 4,)).reshape(-1, 4)
        self.flags = view(array("DrawableConstantFlags", c.c_ubyte), (n,))
        self.update(self.model)
        sizes = array("DrawableVertexCounts", integer)[:n]
        counts = array("DrawableIndexCounts", integer)[:n]
        faces = array("DrawableIndices", c.POINTER(c.c_ushort))
        positions = array("DrawableVertexPositions", c.POINTER(real))
        uv = array("DrawableVertexUvs", c.POINTER(real))
        pages = array("DrawableTextureIndices", integer)[:n]
        self.positions, self.faces, self.uv = [], [], []
        for i, length in enumerate(sizes):
            require(0 <= pages[i] < len(textures) and length > 0 and counts[i] > 0 and counts[i] % 3 == 0,
                    f"{self.labels[i]}: missing mesh or texture")
            self.positions.append(view(positions[i], (length * 2,)).reshape(-1, 2))
            self.uv.append(view(uv[i], (length * 2,)).reshape(-1, 2))
            self.faces.append(view(faces[i], (counts[i],)).reshape(-1, 3).astype(np.int64))
        self.rest = self.xy()

    def xy(self):
        return np.concatenate(self.positions).astype(np.float64) * (self.scale, -self.scale) + self.origin

    def pose(self, frame):
        self.values[self.targets] = self.samples[frame]
        self.update(self.model)
        xy = self.xy()
        require(np.isfinite(xy).all() and np.isfinite(self.opacity).all() and np.isfinite(self.colors).all(),
                f"Non-finite state at frame {frame}")
        return xy


def areas(xy, triangles):
    a, b, d = (xy[i] for i in triangles.T)
    return (b[:, 0] - a[:, 0]) * (d[:, 1] - a[:, 1]) - (b[:, 1] - a[:, 1]) * (d[:, 0] - a[:, 0])


def topology(xy, uv, triangles):
    require(len(xy) == len(uv) and np.isfinite(xy).all() and np.isfinite(uv).all(), "Invalid rest/UV data")
    require(triangles.min() >= 0 and triangles.max() < len(xy), "Triangle index outside vertex array")
    canonical = np.sort(triangles, axis=1)
    edges = np.concatenate([canonical[:, [0, 1]], canonical[:, [0, 2]], canonical[:, [1, 2]]])
    _, counts = np.unique(edges, axis=0, return_counts=True)
    checks = {
        "unusedVertices": len(xy) - np.unique(triangles).size,
        "coincidentVertices": len(xy) - len(np.unique(xy, axis=0)),
        "duplicateFaces": len(triangles) - len(np.unique(canonical, axis=0)),
        "nonManifoldEdges": int((counts > 2).sum()),
        "degenerateFaces": int((areas(xy, triangles) == 0).sum()),
        "degenerateUV": int((areas(uv.astype(float), triangles) == 0).sum()),
        "outsideUV": int(((uv < 0) | (uv > 1)).any(axis=1).sum()),
    }
    return {k: v for k, v in checks.items() if v}


def peak(events, key, value, frame, *, active=None, **detail):
    """Retain first failure, worst sample and first return following that sample."""
    old = events.get(key)
    if active is None:
        active = value > 0
    if active:
        if not old or value > old["maximum"]:
            events[key] = {"first": old["first"] if old else frame,
                           "firstLayer": old["firstLayer"] if old else detail.get("layer"),
                           "worst": frame, "maximum": value,
                           "recovered": None, **detail}
    elif old and old["recovered"] is None:
        old["recovered"] = frame


def difference_peak(deltas, maxima, key, value, frame, layer):
    """Keep sub-limit maxima, but select first/recovery frames only for actual breaches."""
    maxima[key] = max(maxima.get(key, 0.), value)
    peak(deltas, key, value, frame, active=value >= LIMITS[key], layer=layer)


def compare_layout(model, other):
    require((model.count, model.fps, model.canvas) == (other.count, other.fps, other.canvas),
            "Different time base or canvas; resample before comparison")
    require(model.drawables == other.drawables and model.labels == other.labels,
            "Drawable identities differ; compare registered landmarks and silhouettes")
    require(all(a.shape == b.shape for a, b in zip(model.positions, other.positions))
            and all(np.array_equal(a, b) for a, b in zip(model.faces, other.faces)),
            "Topology changed; compare registered landmarks and silhouettes")


def inspection_frames(report):
    """Movie indices wrap; the independent closing key is not an extra video frame."""
    count = report["frames"]
    targets = {0}
    for metrics in (report["events"], report.get("comparison", {}).get("differences", {})):
        for event in metrics.values():
            targets.update(event[field] for field in ("first", "worst", "recovered") if event[field] is not None)
    targets.update(row["worstFrame"] for row in report["inspect"])
    return sorted({(frame + step) % count for frame in targets for step in (-1, 0, 1)})


def review(model, warn_ratio, baseline=None):
    require(0 < warn_ratio < 1, "Expected a review threshold between 0 and 1")
    if baseline:
        compare_layout(model, baseline)
    sizes = [len(x) for x in model.positions]
    offsets = np.cumsum([0, *sizes])
    starts = np.cumsum([0] + [len(t) for t in model.faces])
    static = {}
    for i, faces in enumerate(model.faces):
        issues = topology(model.rest[offsets[i]:offsets[i + 1]], model.uv[i], faces)
        if issues:
            static[model.drawables[i]] = issues
    triangles = np.concatenate([t + offset for t, offset in zip(model.faces, offsets)])
    rest = areas(model.rest, triangles)
    valid = rest != 0
    safe = np.where(valid, rest, 1.)
    events, deltas, maxima = {}, {}, {}
    minima = np.full(len(sizes), np.inf)
    worst = np.zeros(len(sizes), dtype=int)
    flips = np.zeros(len(sizes), dtype=int)
    previous = None
    for frame in range(model.count + 1):
        xy = model.pose(frame)
        if frame == 0:
            initial, alpha, order = xy.copy(), model.opacity.copy(), model.order.copy()
            screen = model.colors.copy()
        if previous is not None:
            steps = xy - previous
            length = np.hypot(steps[:, 0], steps[:, 1])
            vertex = int(length.argmax())
            part = int(np.searchsorted(offsets, vertex, side="right") - 1)
            peak(events, "largestStepPx", float(length[vertex]), frame, layer=model.labels[part])
        previous = xy
        ratios = areas(xy, triangles) / safe
        ratios[~valid] = np.inf
        low = np.minimum.reduceat(ratios, starts[:-1])
        if frame < model.count:  # don't count the explicit closing key twice
            flips += low <= 0
        worst[low < minima] = frame
        minima = np.minimum(low, minima)
        j = int(ratios.argmin())
        index = int(np.searchsorted(starts, j, side="right") - 1)
        for key, threshold in (("nonPositiveArea", 0.), ("compression", warn_ratio)):
            # First/worst locate an actual triangle. Magnitude is the deficit, not a score.
            value = max(0., threshold - float(ratios[j]))
            active = ratios[j] <= 0 if threshold == 0 else ratios[j] < threshold
            peak(events, key, value, frame, active=active, layer=model.labels[index], triangle=j - int(starts[index]),
                 ratio=float(ratios[j]), opacity=float(model.opacity[index]))
        if baseline:
            difference = np.abs(xy - baseline.pose(frame))
            vertex = int(difference.argmax() // 2)
            part = int(np.searchsorted(offsets, vertex, side="right") - 1)
            difference_peak(deltas, maxima, "vertexAxisPx", float(difference.max()), frame, model.labels[part])
            for key, difference in (("opacity", abs(model.opacity - baseline.opacity)),
                                    ("order", abs(model.order - baseline.order)),
                                    ("screen", abs(model.colors - baseline.colors).max(axis=1))):
                difference_peak(deltas, maxima, key, float(difference.max()), frame,
                                model.labels[int(difference.argmax())])
    seam = {"vertexAxisPx": float(abs(xy - initial).max()),
            "opacity": float(abs(alpha - model.opacity).max()), "order": int(abs(order - model.order).max()),
            "screen": float(abs(screen - model.colors).max())}
    report = {
        "core": model.version, "sha256": model.files, "fps": model.fps, "frames": model.count,
        "canvas": model.canvas,
        "closingKey": model.count, "tracks": len(model.tracks), "drawables": len(sizes),
        "vertices": len(model.rest), "triangles": len(rest), "compressionThreshold": warn_ratio,
        "topology": static, "events": events, "loop": seam,
        "inspect": [{"id": model.drawables[i], "layer": model.labels[i], "minRatio": float(low),
                     "worstFrame": int(worst[i]), "nonPositiveFrames": int(flips[i])}
                    for i, low in enumerate(minima) if low < warn_ratio],
    }
    if baseline:
        report["comparison"] = {
            "baselineSha256": baseline.files, "baselineTracks": len(baseline.tracks),
            "absentTracks": sorted(set(baseline.tracks) - set(model.tracks)),
            "extraTracks": sorted(set(model.tracks) - set(baseline.tracks)),
            "changedBlendFlags": [model.labels[i] for i in np.flatnonzero((baseline.flags ^ model.flags) & 3)],
            "limits": LIMITS, "maxima": maxima, "differences": deltas,
        }
    report["inspectionFrames"] = inspection_frames(report)
    report["failures"] = failures(report)
    return report


def failures(report):
    problems = {"degenerateFaces", "duplicateFaces", "nonManifoldEdges"}
    errors = []
    if any(problems.intersection(v) for v in report["topology"].values()):
        errors.append("topology")
    if "nonPositiveArea" in report["events"]:
        errors.append("nonPositiveArea")
    if any(report["loop"].values()):
        errors.append("loop")
    if "comparison" in report:
        comparison = report["comparison"]
        errors.extend(key for key in ("absentTracks", "extraTracks", "changedBlendFlags") if comparison[key])
        # Same-layout migration only. The project source-vs-Core limits also apply here.
        errors.extend(key for key, limit in LIMITS.items() if comparison["maxima"][key] >= limit)
    return errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("entry", type=Path, help="Candidate .model3.json")
    parser.add_argument("--core", type=Path, required=True, help="Game's Live2DCubismCore.dll")
    parser.add_argument("--baseline", type=Path, help="Same topology and sampling as candidate")
    parser.add_argument("--warn-ratio", type=float, default=.05)
    args = parser.parse_args()
    model = Model(args.entry, args.core)
    baseline = Model(args.baseline, args.core) if args.baseline else None
    result = review(model, args.warn_ratio, baseline)
    print(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False))
    return int(bool(result["failures"]))


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError, TypeError, IndexError) as exc:
        print(f"Cannot review model: {exc}", file=sys.stderr)
        sys.exit(2)
