"""
Plane skins (Phase 9a): each theme is one pattern definition, baked for all four classes into
Assets/_Project/Art/Textures/Skins/<theme id>/<Class>.png on the class's skin atlas (the "Decal" UVs that
plane_kit.Model.skin_layout packs).

Only the faces a skin repaints (plane_kit.SKIN_KEYS, the body colour) have room on the atlas; everything else is parked
on a texel left clear. The team zone (wingtips, tail) is on its own material, so no skin can paint over it. A texel's
alpha says whether the skin paints there (1) or the palette shows through (0), and its colour already carries the face's
tone (light top, base side, shadow belly), picked from the normal exactly as the palette UVs are, so a skinned plane
keeps the flat-shaded look.

A pattern is f(part, p, n, frame) -> hex colour, evaluated at every texel: ``part`` is "fuselage", "wing", "tail",
"gear" or "other", ``p`` and ``n`` the point and face normal in Unity space (x right, y up, z nose), ``frame`` the class's
measurements (Frame), so one definition fits every class.

Run (after the class build scripts, which write the .blend files this reads):
"C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" --background --factory-startup --python ArtSource/Skins/build_skins.py -- [--preview <dir>]
"""
import math
import os
import struct
import sys
import zlib

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from plane_kit import COLORS, PROJECT, SKIN_KEYS, SKIN_SIZE, hx, render_previews, tones  # noqa: E402

CLASSES = ["Fighter", "Interceptor", "HeavyFighter", "Support"]
SKINS_DIR = os.path.join(PROJECT, "Assets", "_Project", "Art", "Textures", "Skins")
DILATE = 3  # pixels grown round each island, so filtering and the first mips never reach a clear texel


# ---------------------------------------------------------------------------------------------- patterns


class Frame:
    """A class's measurements, from its skinnable faces: the fuselage's length and centre line, the wing span."""

    def __init__(self, points):
        fus = points.get("fuselage") or [Vector()]
        self.z0 = min(p.z for p in fus)  # tail end
        self.z1 = max(p.z for p in fus)  # nose
        self.length = self.z1 - self.z0
        self.yc = (min(p.y for p in fus) + max(p.y for p in fus)) * 0.5
        self.span = max((abs(p.x) for p in points.get("wing", [])), default=1.0)

    def nose(self, p):
        """How far back from the nose, as a share of the fuselage length."""
        return (self.z1 - p.z) / self.length


def _hash(ix, iy, iz):
    h = (ix * 374761393 + iy * 668265263 + iz * 2147483647) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    return (h ^ (h >> 16)) / 0xFFFFFFFF


def noise(x, y, z):
    """Smooth value noise in 0..1."""
    ix, iy, iz = math.floor(x), math.floor(y), math.floor(z)
    fx, fy, fz = x - ix, y - iy, z - iz
    sx, sy, sz = (t * t * (3 - 2 * t) for t in (fx, fy, fz))

    def lerp(a, b, t):
        return a + (b - a) * t

    c = [[[_hash(ix + i, iy + j, iz + k) for k in (0, 1)] for j in (0, 1)] for i in (0, 1)]
    return lerp(lerp(lerp(c[0][0][0], c[0][0][1], sz), lerp(c[0][1][0], c[0][1][1], sz), sy),
                lerp(lerp(c[1][0][0], c[1][0][1], sz), lerp(c[1][1][0], c[1][1][1], sz), sy), sx)


def racer(part, p, n, f):
    """Cream with twin navy racing stripes nose to tail along the top, a band behind the cowl and one on each wing."""
    cream, navy = "F4F2EC", "1F3A93"
    if part == "fuselage":
        if 0.15 < f.nose(p) < 0.21:
            return navy
        if p.y > f.yc and 0.06 < abs(p.x) < 0.17:
            return navy
    if part == "wing" and 0.58 < abs(p.x) / f.span < 0.66:
        return navy
    return cream


def jungle(part, p, n, f):
    """Blotchy olive, pine and khaki camouflage over the top and sides, a pale duck-egg belly."""
    if n.y < -0.35:
        return "B3C7C4"
    s = 0.75  # blotches about a metre and a half across
    v = noise(p.x * s, p.y * s, p.z * s) * 0.65 + noise(p.x * s * 2.3 + 7.1, p.y * s * 2.3, p.z * s * 2.3 - 3.7) * 0.35
    return "3F5E3A" if v < 0.42 else "6E8050" if v < 0.6 else "B8A06A"


def checker(part, p, n, f):
    """Sun yellow with a black-and-white checkered nose and a black cheat line down each side."""
    yellow, black, white = "FFC21E", "22252C", "F4F2EC"
    if part == "fuselage":
        back = f.nose(p)
        if back < 0.2:
            sector = math.floor((math.atan2(p.y - f.yc, p.x) + math.pi) / (2 * math.pi / 12))
            row = math.floor(back / (0.2 / 3))
            return black if (sector + row) % 2 else white
        if abs(n.x) > 0.5 and abs(p.y - f.yc) < 0.05:
            return black
    return yellow


def _blotch(p, s, seed=0.0):
    return noise(p.x * s, p.y * s, p.z * s) * 0.65 + noise(p.x * s * 2.3 + 7.1 + seed, p.y * s * 2.3, p.z * s * 2.3 - 3.7) * 0.35


def shark(part, p, n, f):
    """Slate grey over a white belly, a red mouth with a row of white teeth round the nose."""
    if n.y < -0.35:
        return "ECEFF2"
    if part == "fuselage" and 0.04 < f.nose(p) < 0.2 and p.y < f.yc + 0.05:
        if p.y > f.yc - 0.12:
            return "F4F2EC" if math.floor(p.x * 9 + p.z * 4) % 2 == 0 else "C42B2B"
        return "C42B2B"
    return "6B7683"


def tiger(part, p, n, f):
    """Orange with black stripes running across the body and the wings."""
    if n.y < -0.35:
        return "F2E3C4"
    along = p.z if part != "wing" else p.z * 0.9 + abs(p.x) * 0.4
    bend = (noise(p.x * 1.5, p.y * 1.5, p.z * 1.5) - 0.5) * 0.9
    return "1E1B1A" if math.sin((along + bend) * 4.2) > 0.55 else "E8741C"


def arctic(part, p, n, f):
    """Snow white with scattered pale-blue and slate patches."""
    v = _blotch(p, 0.6, 11.0)
    return "9FB8C9" if v < 0.34 else "6E8396" if v < 0.4 else "EEF3F6"


def desert(part, p, n, f):
    """Sand, tan and umber blotches, a light sand belly."""
    if n.y < -0.35:
        return "D9C9A2"
    v = _blotch(p, 0.7, 3.0)
    return "7A5A3A" if v < 0.38 else "B48F5C" if v < 0.58 else "D8C190"


def sunset(part, p, n, f):
    """A gradient in bands from a gold nose through amber, pink and orchid to a violet tail.

    No red band: a body that reads red would pass for the red team at a distance (readability rules)."""
    stops = ["FFC93C", "FFA42B", "F2559A", "B241B4", "6B3FA0"]
    if part == "wing":
        t = 0.35 + abs(p.x) / f.span * 0.4
    else:
        t = min(max(f.nose(p), 0.0), 0.999)
    return stops[int(t * len(stops))]


def hazard(part, p, n, f):
    """Safety yellow with black warning chevrons on the tail end and across each wing.

    Yellow, not safety orange: an orange-red body would pass for the red team at a distance (readability rules)."""
    black, yellow = "1E1B1A", "FFD21E"
    band = math.floor((abs(p.x) + p.z * 0.5) * 5.5) % 2
    if part == "wing" and abs(p.x) / f.span > 0.45:
        return black if band else yellow
    if part == "fuselage" and f.nose(p) > 0.72:
        return black if math.floor((p.y + p.z * 0.5) * 5.5) % 2 else yellow
    return yellow


def midnight(part, p, n, f):
    """Near-black with a neon cyan stripe down each side, a thin one on each wing and a glowing nose ring."""
    base, neon = "181B26", "35E6E0"
    if part == "fuselage":
        if abs(n.x) > 0.5 and abs(p.y - f.yc) < 0.045:
            return neon
        if 0.1 < f.nose(p) < 0.125:
            return neon
    if part == "wing" and 0.2 < abs(p.x) / f.span < 0.26:
        return neon
    return base


def candy(part, p, n, f):
    """Bubblegum pink with mint rings round the fuselage and a mint stripe across each wing."""
    pink, mint = "FF8FC0", "9FF0D1"
    if part == "fuselage":
        return mint if math.floor(f.nose(p) * 9) % 2 else pink
    if part == "wing":
        return mint if 0.4 < abs(p.x) / f.span < 0.55 else pink
    return pink


def gilded(part, p, n, f):
    """Polished gold with a cream band behind the cowl and thin cream edging down the wings."""
    gold, cream = "E0B02E", "F6EBC8"
    if part == "fuselage" and 0.15 < f.nose(p) < 0.19:
        return cream
    if part == "wing" and abs(p.x) / f.span > 0.9:
        return cream
    return gold


# id (lower case, as in SkinCatalog), display name, pattern
THEMES = [
    ("racer", "Racer", racer),
    ("jungle", "Jungle", jungle),
    ("checker", "Checkerboard", checker),
    ("shark", "Shark", shark),
    ("tiger", "Tiger", tiger),
    ("arctic", "Arctic", arctic),
    ("desert", "Desert", desert),
    ("sunset", "Sunset", sunset),
    ("hazard", "Hazard", hazard),
    ("midnight", "Midnight", midnight),
    ("candy", "Candy", candy),
    ("gilded", "Gilded", gilded),
]


# ---------------------------------------------------------------------------------------------- bake


def part_of(name):
    if name.startswith(("Body", "Engine")):
        return "fuselage"
    if name.startswith(("WingLeft", "WingRight")):
        return "wing"
    if name.startswith(("HorizontalStabilizer", "VerticalStabilizer")):
        return "tail"
    if name.startswith("Gear"):
        return "gear"
    return "other"


def unity(v):
    """Blender (x, y, z) -> Unity (x, z, y)."""
    return Vector((v[0], v[2], v[1]))


def skin_triangles():
    """Every skinnable triangle of the open .blend: (part, uv px 3x2, Unity points 3x3, Unity normal, tone)."""
    skin = {i for i, (n, _) in enumerate(COLORS) if n in SKIN_KEYS}
    tris = []
    for o in bpy.data.objects:
        if o.type != "MESH" or "col" not in o.data.attributes or "Decal" not in o.data.uv_layers:
            continue
        mesh, mw = o.data, o.matrix_world
        normal_mw = mw.to_3x3().inverted().transposed()
        cols = mesh.attributes["col"].data
        uv = mesh.uv_layers["Decal"].data
        part = part_of(o.name)
        for poly in mesh.polygons:
            if cols[poly.index].value not in skin:
                continue
            n = (normal_mw @ poly.normal).normalized()
            tone = 0 if n.z > 0.7 else 2 if n.z < -0.5 else 1  # as plane_kit.Part.finish picks the palette swatch
            loops = list(poly.loop_indices)
            for k in range(1, len(loops) - 1):  # the kit triangulates, but fan any n-gon all the same
                idx = (loops[0], loops[k], loops[k + 1])
                verts = [mesh.loops[li].vertex_index for li in idx]
                tris.append((part,
                             np.array([uv[li].uv[:] for li in idx]) * SKIN_SIZE,
                             [unity(mw @ mesh.vertices[v].co) for v in verts],
                             unity(n), tone))
    return tris


def bake(tris, pattern, frame):
    """RGBA atlas (rows from the bottom, as UV v), alpha 1 where the skin paints."""
    img = np.zeros((SKIN_SIZE, SKIN_SIZE, 4), np.uint8)
    cache = {}

    def rgb(h, tone):
        if (h, tone) not in cache:
            cache[(h, tone)] = tones("", h)[tone]  # an ordinary ramp: no flat or team rule applies
        return cache[(h, tone)]

    for part, uv, pts, n, tone in tris:
        (ax, ay), (bx, by), (cx, cy) = uv
        area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay)
        if abs(area) < 1e-9:
            continue
        x0, x1 = max(int(math.floor(min(ax, bx, cx))), 0), min(int(math.ceil(max(ax, bx, cx))), SKIN_SIZE - 1)
        y0, y1 = max(int(math.floor(min(ay, by, cy))), 0), min(int(math.ceil(max(ay, by, cy))), SKIN_SIZE - 1)
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        wa = ((bx - xs) * (cy - ys) - (cx - xs) * (by - ys)) / area
        wb = ((cx - xs) * (ay - ys) - (ax - xs) * (cy - ys)) / area
        wc = 1.0 - wa - wb
        inside = (wa >= -1e-6) & (wb >= -1e-6) & (wc >= -1e-6)
        for j, i in zip(*np.nonzero(inside)):
            p = pts[0] * wa[j, i] + pts[1] * wb[j, i] + pts[2] * wc[j, i]
            img[y0 + j, x0 + i] = (*rgb(pattern(part, p, n, frame), tone), 255)
    return dilate(img)


def dilate(img):
    """Grows each island by DILATE pixels, copying its edge colour outward."""
    for _ in range(DILATE):
        filled = img[..., 3] > 0
        grown = img.copy()
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            src = np.roll(np.roll(img, dy, 0), dx, 1)
            take = ~filled & (src[..., 3] > 0) & (grown[..., 3] == 0)
            grown[take] = src[take]
        img = grown
    img[-1, -1] = 0  # the parked texel: every face a skin doesn't paint samples here
    return img


def write_png(path, img):
    """RGBA (or RGB) array, rows from the bottom, as an 8-bit PNG."""
    h, w, ch = img.shape
    raw = b"".join(b"\x00" + img[h - 1 - y].tobytes() for y in range(h))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n")
        f.write(chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6 if ch == 4 else 2, 0, 0, 0)))
        f.write(chunk(b"IDAT", zlib.compress(raw, 9)))
        f.write(chunk(b"IEND", b""))


def skin_path(theme_id, cls):
    return os.path.join(SKINS_DIR, theme_id, cls + ".png")


def blend_path(cls):
    return os.path.join(PROJECT, "ArtSource", cls, cls + ".blend")


# ---------------------------------------------------------------------------------------------- previews

SHOTS = [
    ("threequarter", (-9.5, 4.2, 10.5), (0, -0.2, 0.2)),
    ("rear_high", (8.0, 7.5, -10.5), (0, -0.2, 0.0)),
]


def show_skin(png):
    """Points Plane_Paint at the skin: the palette where the skin's alpha is 0, the skin where it's 1."""
    mat = bpy.data.materials["Plane_Paint"]
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    palette = next(nd for nd in nt.nodes if nd.type == "TEX_IMAGE")
    uvmap = nt.nodes.new("ShaderNodeUVMap")
    uvmap.uv_map = "Decal"
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(png)
    tex.image.alpha_mode = "STRAIGHT"
    tex.interpolation = "Linear"
    nt.links.new(uvmap.outputs["UV"], tex.inputs["Vector"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    nt.links.new(tex.outputs["Alpha"], mix.inputs["Factor"])
    nt.links.new(palette.outputs["Color"], mix.inputs[6])
    nt.links.new(tex.outputs["Color"], mix.inputs[7])
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])


def previews(out_dir):
    """One render per class, theme and shot, plus contact sheets: a row per theme, a column per class."""
    for theme_id, _, _ in THEMES:
        for cls in CLASSES:
            bpy.ops.wm.open_mainfile(filepath=blend_path(cls))
            show_skin(skin_path(theme_id, cls))
            render_previews(out_dir, [(f"{theme_id}_{cls}_{name}", pos, target, None) for name, pos, target in SHOTS])
    for name, _, _ in SHOTS:
        rows = []
        for theme_id, _, _ in THEMES:
            cells = []
            for cls in CLASSES:
                im = bpy.data.images.load(os.path.join(out_dir, f"{theme_id}_{cls}_{name}.png"))
                w, h = im.size
                px = np.array(im.pixels[:], np.float32).reshape(h, w, im.channels)[..., :3]
                cells.append((px[::2, ::2] * 255 + 0.5).astype(np.uint8))  # half size, rows from the bottom
            rows.append(np.concatenate(cells, axis=1))
        write_png(os.path.join(out_dir, f"sheet_{name}.png"), np.concatenate(rows[::-1], axis=0))
        print("[skins] sheet", os.path.join(out_dir, f"sheet_{name}.png"))


# ---------------------------------------------------------------------------------------------- main


def build():
    for cls in CLASSES:
        bpy.ops.wm.open_mainfile(filepath=blend_path(cls))
        tris = skin_triangles()
        points = {}
        for part, _, pts, _, _ in tris:
            points.setdefault(part, []).extend(pts)
        frame = Frame(points)
        print(f"[skins] {cls}: {len(tris)} skin triangles, fuselage {frame.length:.2f} m, span {frame.span:.2f} m")
        for theme_id, _, pattern in THEMES:
            img = bake(tris, pattern, frame)
            write_png(skin_path(theme_id, cls), img)
            print(f"[skins]   {theme_id}: {int((img[..., 3] > 0).mean() * 100)}% of the atlas painted")


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    build()
    if "--preview" in argv:
        previews(argv[argv.index("--preview") + 1])
