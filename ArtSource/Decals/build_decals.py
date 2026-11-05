"""
Nose art (Phase 9 cosmetics, Design/01-Game-Design/progression.md#nose-art-decided-2026-11-05): every emblem drawn into one
atlas, Assets/_Project/Art/Textures/Decals/NoseArt.png, CELLS_X x CELLS_Y cells of CELL pixels, read left to right, top
row first (cell 0 is the top left). Each emblem is flat colours with an ink outline, the planes' cartoon style, facing
right (+u): plane_kit.Model.nose_layout runs u toward the nose on both sides, so every emblem faces forward.

The plane shader (Winging It/Plane Skin) lays the equipped emblem's cell over the paint through the "Nose" UV set, so the
emblem goes over any skin and rides the fuselage onto debris. C# DecalCatalog lists the cells by index: keep EMBLEMS'
order (add new ones at the end).

Drawing is plain numpy (supersampled masks), so the atlas builds with any Python 3 that has numpy:
python ArtSource/Decals/build_decals.py
Previews (each emblem on a class, over the factory finish and a skin) need Blender, after the class build scripts:
"C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" --background --factory-startup --python ArtSource/Decals/build_decals.py -- --preview <dir>
"""
import math
import os
import struct
import sys
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, "..", ".."))
ATLAS_PATH = os.path.join(PROJECT, "Assets", "_Project", "Art", "Textures", "Decals", "NoseArt.png")

CELL = 256  # pixels per emblem cell
CELLS_X, CELLS_Y = 4, 2
SS = 3  # supersampling per pixel side
REACH = 0.9  # emblems stay inside this radius of the cell (-1..1), leaving a clear margin for filtering and mips
INK = "1E2433"  # plane_kit.INK
LINE = 0.045  # ink line round each shape, in cell units (-1..1)
RIM = 0.075  # the outer ink outline round the whole emblem

# ---------------------------------------------------------------------------------------------- shapes
# Each returns a boolean mask over the supersampled grid (X, Y in -1..1, Y up).

N = CELL * SS
_c = (np.arange(N) + 0.5) / N * 2 - 1
X, Y = np.meshgrid(_c, -_c)  # row 0 is the top


def rot(x, y, deg, cx=0.0, cy=0.0):
    a = math.radians(deg)
    dx, dy = x - cx, y - cy
    return dx * math.cos(a) + dy * math.sin(a), -dx * math.sin(a) + dy * math.cos(a)


def circle(cx, cy, r):
    return (X - cx) ** 2 + (Y - cy) ** 2 <= r * r


def ellipse(cx, cy, rx, ry, deg=0.0):
    u, v = rot(X, Y, deg, cx, cy)
    return (u / rx) ** 2 + (v / ry) ** 2 <= 1.0


def box(cx, cy, hw, hh, deg=0.0, round_=0.0):
    u, v = rot(X, Y, deg, cx, cy)
    qx, qy = np.abs(u) - hw + round_, np.abs(v) - hh + round_
    outside = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0)
    return outside <= round_


def capsule(ax, ay, bx, by, r):
    px, py, dx, dy = X - ax, Y - ay, bx - ax, by - ay
    t = np.clip((px * dx + py * dy) / (dx * dx + dy * dy), 0, 1)
    return (px - dx * t) ** 2 + (py - dy * t) ** 2 <= r * r


def polygon(pts):
    """Even-odd fill."""
    inside = np.zeros(X.shape, bool)
    n = len(pts)
    for i in range(n):
        (x0, y0), (x1, y1) = pts[i], pts[(i + 1) % n]
        if y0 == y1:
            continue
        crosses = (Y >= min(y0, y1)) & (Y < max(y0, y1))
        xs = x0 + (Y - y0) * (x1 - x0) / (y1 - y0)
        inside ^= crosses & (X < xs)
    return inside


def star(cx, cy, r_out, r_in, points=5, deg=90.0):
    pts = []
    for k in range(points * 2):
        a = math.radians(deg) + k * math.pi / points
        r = r_out if k % 2 == 0 else r_in
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return polygon(pts)


def heart(cx, cy, s, deg=0.0):
    u, v = rot(X, Y, deg, cx, cy)
    u, v = u / s, v / s
    # the classic implicit heart: (x^2 + y^2 - 1)^3 - x^2 y^3 <= 0, a little squashed
    v = v * 1.08 + 0.12
    return (u * u + v * v - 1) ** 3 - u * u * v ** 3 <= 0


def grow(mask, r):
    """The mask dilated by a disc of radius r (cell units)."""
    k = max(1, int(round(r * N / 2)))
    out = mask.copy()
    pad = np.pad(mask, k)
    for dy in range(-k, k + 1):
        w = int(math.isqrt(k * k - dy * dy))
        row = pad[k + dy:k + dy + N]
        for dx in range(-w, w + 1):
            out |= row[:, k + dx:k + dx + N]
    return out


# ---------------------------------------------------------------------------------------------- emblems
# Each is a list of (mask, hex, outlined): painted in order over the ink rim, an outlined shape gets its own ink line.


def em_star():
    gold, light = "FFD23F", "FFF1A8"
    return [(star(0, -0.02, 0.86, 0.36), gold, True),
            (star(-0.06, 0.06, 0.4, 0.17) & star(0, -0.02, 0.86, 0.36), light, False)]


def em_skull():
    bone, ink = "F4F2EC", INK
    bones = [capsule(-0.62, -0.72, 0.62, 0.42, 0.11), capsule(-0.62, 0.42, 0.62, -0.72, 0.11)]
    knobs = []
    for x, y in ((-0.62, -0.72), (0.62, 0.42), (-0.62, 0.42), (0.62, -0.72)):
        d = 0.08 if y > 0 else -0.08
        knobs += [circle(x - 0.08, y + d * 0.2, 0.13), circle(x + 0.08, y - d * 0.2, 0.13)]
    crossed = bones[0] | bones[1]
    for k in knobs:
        crossed |= k
    skull = circle(0, 0.2, 0.55) | box(0, -0.32, 0.32, 0.2, round_=0.1)
    shapes = [(crossed, bone, True), (skull, bone, True)]
    shapes += [(ellipse(-0.22, 0.14, 0.15, 0.17, 10), ink, False), (ellipse(0.22, 0.14, 0.15, 0.17, -10), ink, False)]
    shapes += [(polygon([(0, 0.0), (-0.08, -0.14), (0.08, -0.14)]), ink, False)]
    for x in (-0.16, 0.0, 0.16):
        shapes.append((box(x, -0.36, 0.018, 0.13), ink, False))
    return shapes


def em_bolt():
    red, ring, yellow = "D93A32", "F4F2EC", "FFD23F"
    bolt = polygon([(0.18, 0.86), (-0.42, -0.02), (-0.04, -0.02), (-0.26, -0.86), (0.46, 0.14), (0.06, 0.14), (0.34, 0.86)])
    return [(circle(0, 0, 0.84), ring, True), (circle(0, 0, 0.7), red, True), (bolt, yellow, True)]


def em_bomb():
    body, cap, fuse, spark, glint = "2E3445", "6B7683", "C9A46A", "FFB43C", "FFFFFF"
    shapes = [(circle(-0.1, -0.16, 0.6), body, True),
              (capsule(0.3, 0.38, 0.4, 0.58, 0.075) | capsule(0.4, 0.58, 0.6, 0.66, 0.075), fuse, True),
              (box(0.26, 0.3, 0.17, 0.13, deg=-40, round_=0.03), cap, True),
              (ellipse(-0.32, 0.08, 0.13, 0.2, -35), glint, False),
              (star(0.66, 0.68, 0.32, 0.13, points=8, deg=0), spark, True),
              (star(0.66, 0.68, 0.15, 0.06, points=8, deg=22), "FFF1A8", False)]
    return shapes


def em_ace():
    card, spade, red = "F8F6F0", "1E2433", "D93A32"
    tilt = -12
    shapes = [(box(0, 0, 0.5, 0.74, deg=tilt, round_=0.1), card, True)]

    def spade_at(cx, cy, s):
        u, v = rot(X, Y, tilt)
        # spade = upside-down heart + stem, drawn in the card's turned frame
        cu, cv = rot(np.array(cx), np.array(cy), tilt)
        hu, hv = (u - cu) / s, (v - cv) / s
        hv2 = -hv * 1.08 + 0.32
        top = (hu * hu + hv2 * hv2 - 1) ** 3 - hu * hu * hv2 ** 3 <= 0
        stem = (np.abs(hu) < 0.12 + (-0.55 - hv) * 0.9) & (hv < -0.45) & (hv > -1.25)
        return top | stem

    shapes.append((spade_at(0, 0.04, 0.34), spade, False))
    shapes.append((spade_at(-0.34, 0.5, 0.09), red, False))
    shapes.append((spade_at(0.34, -0.42, 0.09), red, False))
    return shapes


def em_heart():
    red, wing, line = "E2384D", "F4F2EC", "B9C6D6"
    shapes = []
    for side in (-1, 1):
        for k, (len_, ang) in enumerate(((0.62, 38), (0.56, 18), (0.46, -2))):
            a = math.radians(ang)
            x0, y0 = side * 0.3, 0.2 - k * 0.1
            x1, y1 = x0 + side * len_ * math.cos(a), y0 + len_ * math.sin(a)
            shapes.append((capsule(x0, y0, x1, y1, 0.12 - k * 0.015), wing, True))
    shapes.append((heart(0, -0.04, 0.44), red, True))
    shapes.append((ellipse(-0.18, 0.14, 0.08, 0.12, -30), "FF9AA8", False))
    return shapes


def em_crown():
    gold, light, ruby, sapphire, emerald = "F2B627", "FFE07A", "D93A32", "2F7DF6", "3FB86A"
    top = polygon([(-0.72, -0.2), (-0.8, 0.46), (-0.4, 0.12), (0, 0.62), (0.4, 0.12), (0.8, 0.46), (0.72, -0.2)])
    shapes = [(top, gold, True), (box(0, -0.38, 0.76, 0.18, round_=0.05), gold, True)]
    for x, y in ((-0.8, 0.5), (0.0, 0.66), (0.8, 0.5)):
        shapes.append((circle(x, y, 0.11), light, True))
    for x, c in ((-0.44, ruby), (0.0, sapphire), (0.44, emerald)):
        shapes.append((ellipse(x, -0.38, 0.1, 0.11), c, True))
    shapes.append((circle(0, 0.18, 0.12), ruby, True))
    return shapes


# id (as in DecalCatalog: never rename a shipped one), display name, drawing; cell = index in this list
EMBLEMS = [
    ("star", "Lucky Star", em_star),
    ("skull", "Jolly Roger", em_skull),
    ("bolt", "Lightning", em_bolt),
    ("bomb", "Cartoon Bomb", em_bomb),
    ("ace", "Ace of Spades", em_ace),
    ("heart", "Winged Heart", em_heart),
    ("crown", "Crown", em_crown),
]


# ---------------------------------------------------------------------------------------------- render


def hexrgb(h):
    return np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)], np.float32)


def fitted(draw):
    """The emblem's shapes, scaled down (about the centre) if they or their ink rim would reach past REACH."""
    global X, Y
    x0, y0 = X, Y
    union = np.zeros(X.shape, bool)
    for mask, _, _ in draw():
        union |= mask
    reach = float(np.sqrt(X[union] ** 2 + Y[union] ** 2).max()) + RIM
    k = min(1.0, REACH / reach)
    if k < 1.0:
        X, Y = x0 / k, y0 / k
    try:
        return draw()
    finally:
        X, Y = x0, y0


def render(shapes):
    """One cell, RGBA uint8, rows from the top."""
    rgb = np.zeros((N, N, 3), np.float32)
    alpha = np.zeros((N, N), bool)
    union = np.zeros((N, N), bool)
    for mask, _, _ in shapes:
        union |= mask
    rim = grow(union, RIM)
    rgb[rim] = hexrgb(INK)
    alpha |= rim
    for mask, h, outlined in shapes:
        if outlined:
            line = grow(mask, LINE) & ~mask
            rgb[line] = hexrgb(INK)
        rgb[mask] = hexrgb(h)
    reach = X ** 2 + Y ** 2 <= REACH * REACH
    alpha &= reach
    a = alpha.astype(np.float32)
    # box-filter down, premultiplied, then straight alpha with the ink colour under the clear texels (no dark/odd fringe)
    pm = (rgb * a[..., None]).reshape(CELL, SS, CELL, SS, 3).mean(axis=(1, 3))
    aa = a.reshape(CELL, SS, CELL, SS).mean(axis=(1, 3))
    out = np.empty((CELL, CELL, 4), np.uint8)
    col = np.where(aa[..., None] > 0, pm / np.maximum(aa[..., None], 1e-6), hexrgb(INK))
    out[..., :3] = np.clip(col + 0.5, 0, 255).astype(np.uint8)
    out[..., 3] = np.clip(aa * 255 + 0.5, 0, 255).astype(np.uint8)
    return out


def write_png(path, img):
    """RGBA array, rows from the top, as an 8-bit PNG."""
    h, w, _ = img.shape
    raw = b"".join(b"\x00" + img[y].tobytes() for y in range(h))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n")
        f.write(chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)))
        f.write(chunk(b"IDAT", zlib.compress(raw, 9)))
        f.write(chunk(b"IEND", b""))


def build():
    if len(EMBLEMS) > CELLS_X * CELLS_Y:
        raise SystemExit(f"{len(EMBLEMS)} emblems don't fit {CELLS_X} x {CELLS_Y} cells")
    atlas = np.zeros((CELL * CELLS_Y, CELL * CELLS_X, 4), np.uint8)
    atlas[..., :3] = hexrgb(INK).astype(np.uint8)
    for i, (eid, _, draw) in enumerate(EMBLEMS):
        r, c = divmod(i, CELLS_X)
        cell = render(fitted(draw))
        atlas[r * CELL:(r + 1) * CELL, c * CELL:(c + 1) * CELL] = cell
        print(f"[decals] {i} {eid}: {int((cell[..., 3] > 127).mean() * 100)}% of the cell")
    write_png(ATLAS_PATH, atlas)
    print("[decals] wrote", ATLAS_PATH)


# ---------------------------------------------------------------------------------------------- previews (Blender)

CLASSES = ["Fighter", "Interceptor", "HeavyFighter", "Support"]
SHOTS = [("side", (-9.0, 1.2, 1.6), (0, 0.0, 1.0)), ("right", (9.0, 1.2, 1.6), (0, 0.0, 1.0)),
         ("threequarter", (-7.5, 3.0, 8.5), (0, -0.2, 0.6))]


def show(emblem_index, skin_png=None):
    """Points Plane_Paint at the skin (optional) and the emblem's cell, as the Unity shader does."""
    import bpy
    mat = bpy.data.materials["Plane_Paint"]
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    base = next(nd for nd in nt.nodes if nd.type == "TEX_IMAGE").outputs["Color"]
    if skin_png:
        uv = nt.nodes.new("ShaderNodeUVMap")
        uv.uv_map = "Decal"
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(skin_png)
        tex.image.alpha_mode = "STRAIGHT"
        nt.links.new(uv.outputs["UV"], tex.inputs["Vector"])
        mix = nt.nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        nt.links.new(tex.outputs["Alpha"], mix.inputs["Factor"])
        nt.links.new(base, mix.inputs[6])
        nt.links.new(tex.outputs["Color"], mix.inputs[7])
        base = mix.outputs[2]
    # cell rect in UV (v from the bottom)
    r, c = divmod(emblem_index, CELLS_X)
    ox, oy, sx, sy = c / CELLS_X, 1 - (r + 1) / CELLS_Y, 1 / CELLS_X, 1 / CELLS_Y
    uv = nt.nodes.new("ShaderNodeUVMap")
    uv.uv_map = "Nose"
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(uv.outputs["UV"], sep.inputs[0])
    mapping = nt.nodes.new("ShaderNodeMapping")
    mapping.inputs["Location"].default_value = (ox, oy, 0)
    mapping.inputs["Scale"].default_value = (sx, sy, 1)
    nt.links.new(uv.outputs["UV"], mapping.inputs["Vector"])
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(ATLAS_PATH, check_existing=True)
    tex.image.alpha_mode = "STRAIGHT"
    tex.extension = "CLIP"
    nt.links.new(mapping.outputs["Vector"], tex.inputs["Vector"])
    # inside the 0..1 square only
    inside = None
    for axis in ("X", "Y"):
        for op, edge in (("GREATER_THAN", 0.0), ("LESS_THAN", 1.0)):
            m = nt.nodes.new("ShaderNodeMath")
            m.operation = op
            m.inputs[1].default_value = edge
            nt.links.new(sep.outputs[axis], m.inputs[0])
            if inside is None:
                inside = m.outputs[0]
            else:
                mul = nt.nodes.new("ShaderNodeMath")
                mul.operation = "MULTIPLY"
                nt.links.new(inside, mul.inputs[0])
                nt.links.new(m.outputs[0], mul.inputs[1])
                inside = mul.outputs[0]
    fac = nt.nodes.new("ShaderNodeMath")
    fac.operation = "MULTIPLY"
    nt.links.new(inside, fac.inputs[0])
    nt.links.new(tex.outputs["Alpha"], fac.inputs[1])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    nt.links.new(fac.outputs[0], mix.inputs["Factor"])
    nt.links.new(base, mix.inputs[6])
    nt.links.new(tex.outputs["Color"], mix.inputs[7])
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])


def previews(out_dir):
    import bpy
    sys.path.insert(0, os.path.join(HERE, ".."))
    from plane_kit import render_previews
    skins = os.path.join(PROJECT, "Assets", "_Project", "Art", "Textures", "Skins")
    for i, (eid, _, _) in enumerate(EMBLEMS):
        cls = CLASSES[i % len(CLASSES)]
        skin = ("racer", "jungle", "midnight", None)[i % 4]
        bpy.ops.wm.open_mainfile(filepath=os.path.join(PROJECT, "ArtSource", cls, cls + ".blend"))
        show(i, os.path.join(skins, skin, cls + ".png") if skin else None)
        render_previews(out_dir, [(f"{eid}_{cls}_{name}", pos, target, None) for name, pos, target in SHOTS])


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--preview" in argv:
        previews(argv[argv.index("--preview") + 1])
    else:
        build()
