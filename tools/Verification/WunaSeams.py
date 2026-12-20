"""P07 seam regressions, read from the shipped meshes and atlas pages, without an art checkout."""
from contextlib import contextmanager
import ctypes as c
from math import dist, isfinite


def require(ok, message):
    if not ok:
        raise ValueError(message)


@contextmanager
def atlas_pages(paths):
    """Sample native Windows PNGs read-only. The test runner needs no imaging packages."""
    gdip = c.WinDLL("gdiplus.dll")

    class Startup(c.Structure):
        _fields_ = [("version", c.c_uint), ("callback", c.c_void_p),
                    ("background", c.c_int), ("codecs", c.c_int)]

    def call(name, *args):
        status = getattr(gdip, name)(*args)
        require(status == 0, f"{name} returned {status}")

    token = c.c_size_t()
    call("GdiplusStartup", c.byref(token), c.byref(Startup(1)), None)
    pages = []
    try:
        for path in paths:
            handle, width, height = c.c_void_p(), c.c_uint(), c.c_uint()
            call("GdipCreateBitmapFromFile", c.c_wchar_p(str(path.resolve(strict=True))), c.byref(handle))
            pages.append((handle, width, height))
            call("GdipGetImageWidth", handle, c.byref(width))
            call("GdipGetImageHeight", handle, c.byref(height))

        def sample(index, u, v):
            image, w, h = pages[index]
            rgba = c.c_uint()
            call("GdipBitmapGetPixel", image, int(w.value * u), int(h.value * (1 - v)), c.byref(rgba))
            return rgba.value

        yield sample
    finally:
        for image, _, _ in pages:
            gdip.GdipDisposeImage(image)
        gdip.GdiplusShutdown(token)


def weights(triangles, xy, x, y):
    """Locate the actual neutral triangle, independent of grid density, order and atlas packing."""
    for i, j, k, det in triangles:
        dx, dy = x - xy[i], y - xy[i+1]
        u = (dx * (xy[k+1] - xy[i+1]) - dy * (xy[k] - xy[i])) / det
        v = (dy * (xy[j] - xy[i]) - dx * (xy[j+1] - xy[i+1])) / det
        if min(1-u-v, u, v) >= -1e-5:
            return (i, 1-u-v), (j, u), (k, v)
    raise ValueError(f"Outside neutral mesh at ({x:.3f}, {y:.3f})")


def point(xy, bindings):
    return tuple(sum(xy[i+axis] * w for i, w in bindings) for axis in (0, 1))


def area(p, i, j, k):
    return (p[j] - p[i]) * (p[k+1] - p[i+1]) - (p[j+1] - p[i+1]) * (p[k] - p[i])


class Seams:
    # Numbers denote the exported drawable IDs, not indices in the SDK arrays.
    layers = {"cuff": 30, "torso": 71, "shoulder": 70, "sleeve": 66, "hair": 72, "train": 142,
              "cuffLight": 29, "sleeveLight": 65, "shoulderLight": 69,
              "halo": 149, "outerHair": 148, "rearHair": 73}

    def __init__(self, paths, array, drawables, counts, vertices, origin, scale):
        self.triangles = {}
        self.minimum = {}
        self.joins = []
        self.peak = {}
        self.scale = scale
        self.ids = {name: drawables.index(f"ArtMeshLayer{n}") for name, n in self.layers.items()}
        sizes = array("DrawableIndexCounts", c.c_int)
        faces = array("DrawableIndices", c.POINTER(c.c_ushort))
        pages = array("DrawableTextureIndices", c.c_int)
        uvs = array("DrawableVertexUvs", c.POINTER(c.c_float))
        neutral = {name: vertices[k][:2 * counts[k]] for name, k in self.ids.items()}
        for name, k in self.ids.items():
            mesh = []
            require(sizes[k] > 0 and sizes[k] % 3 == 0, name)
            for start in range(0, sizes[k], 3):
                a, b, d = (2*i for i in faces[k][start:start+3])
                det = area(neutral[name], a, b, d)
                require(abs(det) > 1e-12, f"Degenerate {name} triangle {start//3}")
                mesh.append((a, b, d, det))
            self.triangles[name] = mesh

        def locate(name, x, y):
            return weights(self.triangles[name], neutral[name], (784+x-origin[0])/scale, (origin[1]-50-y)/scale)

        waist = [(x, y) for y in (538, 542, 545) for x in range(322, 458, 9)]
        with atlas_pages(paths) as sample:
            def color(name, x, y):
                k = self.ids[name]
                return sample(pages[k], *point(uvs[k], locate(name, x+.5, y+.5)))

            def alpha(name, x, y):
                return color(name, x, y) >> 24

            # The right clasp belongs to the waist. A glow on the old arm mask also leaves a ghost.
            for x, y in [(331, 520), (324, 529), (330, 528), (319, 535), (331, 536)]:
                require(alpha("torso", x, y) >= 250 and
                        alpha("cuff", x, y) == alpha("cuffLight", x, y) == 0,
                        f"Pendant on cuff or absent at {x},{y}")
            highlight = color("torso", 331, 520)
            require((highlight >> 16 & 255) >= 185 and (highlight & 255) >= 135,
                    "The clasp highlight was replaced by stretched backing")
            require(alpha("cuff", 305, 518) >= 250, "Lost right sleeve")
            for x, y in [(487, 478), (486, 469), (479, 461)]:
                require(alpha("hair", x, y) >= 245 and alpha("sleeve", x, y) == 0,
                        f"Hair cut into raised sleeve at {x},{y}")
            require(alpha("hair", 467, 496) < 10, "Filled intentional opening in the curl")
            require(alpha("outerHair", 222, 333) == alpha("rearHair", 222, 333) == 0,
                    "Metal stuck to the moving hair")
            require(alpha("halo", 248, 340) >= 245 and alpha("halo", 272, 335) >= 245,
                    "Missing halo arcs behind the loop")
            for x, y in waist:
                top = alpha("torso", x, y)
                require(top + alpha("train", x, y) * (1 - top/255) >= 252, f"Missing waist backing at {x},{y}")
            # The front cloth fades in over an opaque underlap. Test both layers and the fire pass.
            for x in (500, 512, 528):
                for light in ("sleeveLight", "shoulderLight"):
                    require(max(alpha(light, x, y) for y in range(424, 437)) > 0, f"Empty {light} column at {x}")
                for y in range(424, 437):
                    s = alpha("sleeve", x, y)
                    b = alpha("shoulder", x, y)
                    require(s + b * (1-s/255) >= 252, f"Elbow coverage at {x},{y}")
                    delta = alpha("sleeveLight", x, y) - alpha("shoulderLight", x, y) * s/255
                    require(abs(delta) <= 4, f"Artificial light rim at {x},{y}")
                require(0 < alpha("sleeve", x, 427) < 255, "Hard horizontal sleeve cut")

        def join(a, b, limit, points):
            for x, y in points:
                self.joins.append((a, b, limit, (x, y), locate(a, x, y), locate(b, x, y)))

        join("torso", "train", .5, waist)
        join("shoulder", "sleeve", .85, [(x, y) for y in (426, 430, 434) for x in range(494, 554, 8)])
        join("torso", "hair", .75, [(458, 465), (445, 485), (453, 510), (467, 526)])
        join("hair", "sleeve", 1.5, [(479, 440), (486, 456), (490, 470), (495, 482)])
        self.triangles = {k: v for k, v in self.triangles.items() if k in {"cuff", "torso", "shoulder", "sleeve", "hair", "train"}}
        self.sizes = {n: len(neutral[n]) for n in self.triangles}

    def check(self, vertices, frame):
        posed = {n: vertices[self.ids[n]][:length] for n, length in self.sizes.items()}
        for name, triangles in self.triangles.items():
            p = posed[name]
            worst = 1.0
            for i, (a, b, d, original) in enumerate(triangles):
                ratio = area(p, a, b, d) / original
                if not isfinite(ratio) or ratio < .25:
                    raise ValueError(f"{name} triangle {i} at frame {frame}, signed area ratio {ratio:.4f}")
                worst = min(worst, ratio)
            self.minimum[name] = min(worst, self.minimum.get(name, 1.0))
        for a, b, limit, coord, left, right in self.joins:
            slip = dist(point(posed[a], left), point(posed[b], right)) * self.scale
            require(slip <= limit, f"{a}/{b} at {coord}, frame {frame}: {slip:.3f}px > {limit}")
            self.peak[a, b] = max(slip, self.peak.get((a, b), 0))

    def report(self):
        print("PASS P07 atlas ownership, waist and sleeve overlap, light, curl opening and halo")
        print("Minimum signed area ratios", ", ".join(f"{n} {v:.3f}" for n, v in self.minimum.items()))
        print(f"PASS {sum(map(len, self.triangles.values()))} triangles, {len(self.joins)} anchors per pose",
              ", ".join(f"{a}/{b} {v:.3f}px" for (a, b), v in self.peak.items()))
