"""
Builds the aircraft carrier pack: the floating airfield that replaces the built-up sand strips on the sea maps, then
exports it for Unity.

    blender --background --factory-startup --python ArtSource/Carrier/build_carrier.py -- [--preview <dir>]

Outputs:
    Assets/_Project/Art/Models/Carrier/Carrier.fbx      one object per asset, Unity axes
    Assets/_Project/Art/Textures/PlanePalette.png       the shared palette atlas (rewritten, same as the planes')
    ArtSource/Carrier/Carrier.blend                     the generated scene, for hand tweaks and renders

Built to CarrierBuilder's layout (Unity space, metres, the carrier's origin in the middle of its runway on the flight
deck, landing and take-off heading +z, stern to bow; the island off to +x). The deck stands DECK_HEIGHT above the
waterline, so the prefab's origin sits at sea level + DECK_HEIGHT.
    CarrierDeck        flight deck (top at y 0.1) with its runway paint: edge lines, centreline, stern rounddown
                       stripes, threshold keys, arresting wires, the deck number, catapult tracks, a foul line and the
                       parking line down the port side, deck-edge lights and the landing mirror. Origin = the carrier's.
    CarrierElevator    the starboard deck-edge lift aft of the island (the menu's parking spot), origin = the carrier's
    CarrierHull        the ship below the deck, grey sides, black boot top, red bottom, catwalks and sponson brackets
    CarrierHullCol     its plain masses (deck slabs, lift and hull)
    CarrierRepairPad   the repair zone's paint (30 x 160 m border, hatched ends, a giant wrench), origin on the zone
    CarrierIsland      the island: base, bridge, funnel, mast, team bands and the hull number. Origin at its foot.
                       CarrierIslandCol: its plain masses
    CarrierRadar       the turning search radar on top of the mast (origin on its pivot)
    CarrierAABasePort, CarrierAABaseStarboard   the AA gun's sponson tub (origin on the tub floor), its bracket running
                       back to the hull inboard; the airfield pack's AAGunHead / Cradle / Barrels mount on it unchanged
    CarrierFoam        foam lapping round the hull at the waterline (no ink), origin = the carrier's
    DeckTractor, DeckCrewYellow, DeckCrewRed   props on the deck

Everything is on the shared plane materials (Plane_Paint, Plane_Team, Plane_Ink, Weapon_Glow for lights) and palette.
"""
import math
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
for sub in ("", "Nature", "City", "Airfield"):
    sys.path.insert(0, os.path.join(HERE, "..", sub))
from plane_kit import MODELS_DIR, Model, Part, preview_arg, render_previews, to_blender  # noqa: E402
from build_nature import drop_unused_materials  # noqa: E402
from build_city import at, beam, block, cylinder, ngon_pts, prism, quad, rect_pts, windows  # noqa: E402
from build_airfield import (AA_HEAD, AA_CRADLE, AA_BARREL_X, AA_BARREL_Z, DIGITS, SEG_H, SEG_T, SEG_W, SEGMENTS,  # noqa: E402
                            annulus, band, box, glow_box, glow_material, glow_quad, paint, rect, runway_number,
                            xcyl)

FBX_PATH = os.path.join(MODELS_DIR, "Carrier", "Carrier.fbx")
BLEND_PATH = os.path.join(HERE, "Carrier.blend")

# CarrierBuilder's numbers these are built to.
DECK_HEIGHT = 16.0  # flight deck above the waterline
WL = -DECK_HEIGHT  # the waterline, carrier-local
RW_W, RW_L = 40.0, 400.0  # the runway strip painted down the deck
HW, HL = RW_W * 0.5, RW_L * 0.5
SURFACE = 0.1  # the deck collider's top
PAINT = SURFACE + 0.06
DECK_BOTTOM = -1.6
STERN, BOW = -215.0, 232.0
PORT, STARBOARD = -48.0, 40.0  # deck edges either side of the runway (planes wait down the port side)
ZONE_Z, ZONE_W, ZONE_L = 95.0, 30.0, 160.0  # repair zone: centre, size
ISLAND = (35.0, 0.0, 20.0)  # where the prefab stands the island
LIFT = (STARBOARD, STARBOARD + 14.0, -80.0, -50.0)  # x0, x1, z0, z1 of the deck-edge lift
RADAR = (0.0, 31.0, 6.0)  # island-local pivot of the radar
TUB_R = 4.2  # AA sponson tub radius

# The main deck and the bow, two convex slabs (a concave cap renders as ink).
DECK_MAIN = [(PORT, STERN), (STARBOARD, STERN), (STARBOARD, 130.0), (PORT, 130.0)]
DECK_BOW = [(PORT, 130.0), (STARBOARD, 130.0), (30.0, 190.0), (14.0, BOW), (-18.0, BOW), (-40.0, 180.0)]

# Where the prefab puts things (only used to lay out the previews; the prefab builder owns the layout).
AA_SPOTS = {"CarrierAABasePort": [(-53.0, -1.2, -170.0), (-53.0, -1.2, 105.0)],
            "CarrierAABaseStarboard": [(45.0, -1.2, -175.0), (45.0, -1.2, 115.0)]}
LAYOUT = {"DeckTractor": (30.0, SURFACE, -30.0), "DeckCrewYellow": (27.0, SURFACE, -12.0),
          "DeckCrewRed": (-30.0, SURFACE, -185.0)}


# ---------------------------------------------------------------------------------------------- deck


def deck():
    p = Part("CarrierDeck", outline=0.3)
    for poly in (DECK_MAIN, DECK_BOW):
        prism(p, poly, DECK_BOTTOM, SURFACE, "darkmetal", top="asphalt", outline=0.3)

    # White edge lines right round the deck, the runway's edge lines, centreline dashes (broken through the repair zone).
    outline = DECK_MAIN[:2] + DECK_BOW[2:] + [DECK_MAIN[3]]  # the whole deck's edge, anticlockwise from the stern
    for a, b in zip(outline, outline[1:] + outline[:1]):
        edge_line(p, a, b, 0.6, 1.2, "white")
    for s in (-1.0, 1.0):
        paint(p, rect(s * (HW - 1.0) - 0.45, -HL + 3.0, s * (HW - 1.0) + 0.45, HL - 3.0), PAINT, "white")
    z = -HL + 75.0
    while z < HL - 20.0:
        if not (ZONE_Z - ZONE_L / 2 - 10.0 < z < ZONE_Z + ZONE_L / 2 + 10.0):
            paint(p, rect(-0.45, z - 7.5, 0.45, z + 7.5), PAINT, "white")
        z += 30.0

    # The stern's rounddown: red and white stripes across it, then the threshold keys.
    for k in range(int((STARBOARD - PORT) / 4.0)):
        x = PORT + 1.2 + k * 4.0
        paint(p, [(x, STERN + 1.5), (x + 2.0, STERN + 1.5), (x + 4.0, STERN + 9.0), (x + 2.0, STERN + 9.0)], PAINT,
              "red" if k % 2 else "white")
    for s in (-1.0, 1.0):
        for i in range(4):
            x = s * (3.5 + i * 4.0)
            paint(p, rect(x - 1.0, -HL + 4.0, x + 1.0, -HL + 30.0), PAINT, "white")

    # Arresting wires across the touchdown zone, with their sheaves at either end.
    for k in range(4):
        z = -150.0 + k * 12.0
        xcyl(p, -HW + 1.0, HW - 1.0, SURFACE + 0.12, z, 0.14, "char", sides=4, outline=False)
        for s in (-1.0, 1.0):
            block(p, (s * (HW + 0.2), SURFACE + 0.25, z), (1.6, 0.5, 1.6), "sun", c=0.2, ink=0.05)

    # The deck number near the bow, read on the approach, and the catapult tracks past it.
    runway_number(p, "07", 170.0, 1.0)
    for x in (-8.0, 8.0):
        paint(p, rect(x - 0.3, 60.0, x + 0.3, BOW - 12.0), PAINT, "char")
        paint(p, rect(x - 2.0, 58.0, x + 2.0, 60.0), PAINT, "sun")
    # The foul line and the parking line the waiting planes stand along (Airfield.RunwaySpawnSlot), port side.
    for z0 in range(int(-HL + 10), int(HL - 40), 12):
        paint(p, rect(-HW - 3.2, z0, -HW - 2.6, z0 + 6.0), PAINT, "sun")
    paint(p, rect(-36.3, -190.0, -35.7, 90.0), PAINT, "sun")
    for k in range(9):  # a T at each waiting spot
        z = -170.0 + k * 30.0
        paint(p, rect(-39.0, z - 0.3, -33.0, z + 0.3), PAINT, "sun")

    # Flush edge lights down both sides of the runway and across its ends.
    for s in (-1.0, 1.0):
        for k in range(17):
            z = -HL + k * 25.0
            glow_quad(p, at(rect(s * (HW + 0.5) - 0.3, z - 0.3, s * (HW + 0.5) + 0.3, z + 0.3), PAINT + 0.02), "glint",
                      (0, 1, 0))
    for k in range(10):
        x = -18.0 + k * 4.0
        glow_box(p, (x, PAINT + 0.1, -HL + 1.5), (0.8, 0.2, 0.8), "leaf")

    landing_mirror(p)
    return p


def edge_line(p, a, b, inset, width, color):
    """A painted line ``inset`` in from the deck edge from ``a`` to ``b`` (the deck runs anticlockwise, so in = left)."""
    ax, az = a
    bx, bz = b
    dx, dz = bx - ax, bz - az
    ln = math.hypot(dx, dz)
    dx, dz = dx / ln, dz / ln
    nx, nz = -dz, dx  # left of the direction of travel
    cx = sum(x for x, _ in DECK_MAIN) / 4.0
    cz = sum(z for _, z in DECK_MAIN) / 4.0
    if nx * (cx - ax) + nz * (cz - az) < 0:
        nx, nz = -nx, -nz
    o0, o1 = inset, inset + width
    pts = [(ax + nx * o0 + dx * o1, az + nz * o0 + dz * o1), (bx + nx * o0 - dx * o1, bz + nz * o0 - dz * o1),
           (bx + nx * o1 - dx * o1, bz + nz * o1 - dz * o1), (ax + nx * o1 + dx * o1, az + nz * o1 + dz * o1)]
    paint(p, pts, PAINT, color)


def landing_mirror(p):
    """
    The landing mirror just off the runway's port edge, inside the parked planes' wingtips: a lens box with a row of
    green datum lights and an amber ball.
    """
    x, z = -HW - 5.0, -120.0
    box(p, x - 0.3, SURFACE, z - 0.3, x + 0.3, 1.2, z + 0.3, "darkmetal", outline=0.04)
    box(p, x - 2.4, 1.2, z - 0.7, x + 2.4, 2.6, z + 0.7, "darkmetal", top="metal", outline=0.06)
    face = z - 0.75
    for k in range(3):
        for s in (-1.0, 1.0):
            xx = x + s * (1.3 + k * 0.4)
            glow_quad(p, [(xx - 0.15, 1.8, face), (xx + 0.15, 1.8, face), (xx + 0.15, 2.05, face), (xx - 0.15, 2.05, face)],
                      "leaf", (0, 0, -1))
    glow_quad(p, [(x - 0.5, 1.5, face), (x + 0.5, 1.5, face), (x + 0.5, 2.4, face), (x - 0.5, 2.4, face)], "sun", (0, 0, -1))


def elevator():
    """The starboard deck-edge lift, level with the deck: hazard-striped edges and a team square in the middle."""
    p = Part("CarrierElevator", outline=0.15)
    x0, x1, z0, z1 = LIFT
    prism(p, rect(x0 - 0.5, z0, x1, z1), DECK_BOTTOM + 0.4, SURFACE, "darkmetal", top="asphalt", outline=0.15)
    for k in range(int((z1 - z0) / 2.0)):
        z = z0 + k * 2.0
        paint(p, [(x1 - 1.4, z), (x1 - 1.4, z + 1.0), (x1 - 0.2, z + 2.0), (x1 - 0.2, z + 1.0)], PAINT, "sun")
    for z in (z0 + 0.8, z1 - 0.8):
        paint(p, rect(x0 + 0.5, z - 0.3, x1 - 0.5, z + 0.3), PAINT, "sun")
    paint(p, rect(x0 + 4.0, (z0 + z1) / 2 - 5.0, x0 + 10.0, (z0 + z1) / 2 + 5.0), PAINT, "team")
    # Its rails up the hull side, and the safety net round its outboard edge.
    for z in (z0 + 3.0, z1 - 3.0):
        box(p, x0 - 1.0, DECK_BOTTOM - 10.0, z - 0.4, x0 - 0.2, DECK_BOTTOM + 0.4, z + 0.4, "metal", outline=0.06)
    for z in (z0 + 0.3, z1 - 0.3):
        beam(p, (x1, SURFACE, z), (x1 + 1.4, SURFACE + 0.8, z), 0.06, "darkmetal")
    beam(p, (x1 + 1.4, SURFACE + 0.8, z0 + 0.3), (x1 + 1.4, SURFACE + 0.8, z1 - 0.3), 0.06, "darkmetal")
    return p


# ---------------------------------------------------------------------------------------------- hull


# Stations stern to bow: z, half beam just under the deck, at the waterline, at the keel; the hull's middle is x -4.
HULL_X = -4.0
STATIONS = [(-212.0, 27.0, 19.0, 8.0), (-170.0, 29.0, 21.0, 11.0), (-60.0, 30.0, 22.0, 12.0), (80.0, 30.0, 22.0, 12.0),
            (150.0, 26.0, 17.0, 7.0), (195.0, 18.0, 9.0, 2.5), (226.0, 7.0, 1.2, 0.5)]


def hull_section(z, top, wl, keel, rake=0.0):
    """Eight points round the hull at ``z``, starboard top first; the lower points pulled back ``rake`` m (the bow)."""
    yk = WL - 7.0
    pts = [(HULL_X + top, DECK_BOTTOM, z), (HULL_X + wl, WL + 2.0, z - rake * 0.5), (HULL_X + wl * 0.95, WL - 2.0, z - rake * 0.6),
           (HULL_X + keel, yk, z - rake), (HULL_X - keel, yk, z - rake), (HULL_X - wl * 0.95, WL - 2.0, z - rake * 0.6),
           (HULL_X - wl, WL + 2.0, z - rake * 0.5), (HULL_X - top, DECK_BOTTOM, z)]
    return pts


HULL_COLORS = {0: "metal", 1: "char", 2: "barnred", 3: "barnred", 4: "barnred", 5: "char", 6: "metal", 7: "darkmetal"}


def hull_rings():
    rings = []
    for i, (z, top, wl, keel) in enumerate(STATIONS):
        rake = 0.0 if i < len(STATIONS) - 2 else (8.0 if i == len(STATIONS) - 2 else 18.0)
        rings.append(hull_section(z, top, wl, keel, rake))
    return rings


def hull():
    p = Part("CarrierHull", outline=0.35)
    rings = hull_rings()
    p.loft(rings, lambda b, s: HULL_COLORS[s], cap_start="metal", cap_end="metal", outline=0.35)

    # The transom: a dark band of ports across the stern and a team stripe under the deck.
    z = STATIONS[0][0] - 0.1
    for k in range(9):
        x = HULL_X - 20.0 + k * 5.0
        quad(p, [(x - 1.0, -6.0, z), (x + 1.0, -6.0, z), (x + 1.0, -4.5, z), (x - 1.0, -4.5, z)], "char", (0, 0, -1))
    quad(p, [(HULL_X - 24.0, -3.4, z), (HULL_X + 24.0, -3.4, z), (HULL_X + 24.0, -2.4, z), (HULL_X - 24.0, -2.4, z)], "team",
         (0, 0, -1))

    # Catwalks under the deck edges, and a row of portholes down each side.
    for s, edge in ((-1.0, PORT), (1.0, STARBOARD)):
        x0, x1 = sorted((edge, edge + s * 1.6))
        box(p, x0, DECK_BOTTOM - 1.0, -200.0, x1, DECK_BOTTOM - 0.6, 120.0, "darkmetal", outline=0.06)
        for z in range(-190, 120, 40):
            beam(p, (edge + s * 1.6, DECK_BOTTOM - 0.6, z), (edge + s * 1.6, DECK_BOTTOM + 0.6, z), 0.05, "darkmetal")
        beam(p, (edge + s * 1.6, DECK_BOTTOM + 0.6, -200.0), (edge + s * 1.6, DECK_BOTTOM + 0.6, 120.0), 0.05, "darkmetal")
        side_x = HULL_X + s * 30.0
        for z in range(-150, 100, 14):
            quad(p, [(side_x + s * 0.1, -5.0, z - 0.7), (side_x + s * 0.1, -5.0, z + 0.7), (side_x + s * 0.1, -3.8, z + 0.7),
                     (side_x + s * 0.1, -3.8, z - 0.7)], "char", (s, 0, 0))
    # The anchor hawse on each bow flank.
    for s in (-1.0, 1.0):
        quad(p, [(HULL_X + s * 21.4, -7.0, 160.0), (HULL_X + s * 21.4, -7.0, 164.0), (HULL_X + s * 21.0, -4.0, 164.0),
                 (HULL_X + s * 21.0, -4.0, 160.0)], "char", (s, 0, 0.3))
    return p


def hull_collider():
    col = Part("CarrierHullCol")
    col.loft(hull_rings(), "metal", cap_start="metal", cap_end="metal", outline=False)
    for poly in (DECK_MAIN, DECK_BOW):
        prism(col, poly, DECK_BOTTOM, SURFACE, "metal", outline=False)
    x0, x1, z0, z1 = LIFT
    prism(col, rect(x0 - 0.5, z0, x1, z1), DECK_BOTTOM + 0.4, SURFACE, "metal", outline=False)
    return col


def foam():
    """Foam where the sea laps the hull: a band hugging the waterline, a bow wave and a wash under the stern."""
    p = Part("CarrierFoam")
    y = WL + 0.25
    for i, ((za, ta, wa, _), (zb, tb, wb, _)) in enumerate(zip(STATIONS, STATIONS[1:])):
        for s in (-1.0, 1.0):
            grow = 1.0 if i < len(STATIONS) - 3 else 2.0
            pts = [(HULL_X + s * wa, y, za), (HULL_X + s * wb, y, zb), (HULL_X + s * (wb + 3.0 * grow), y, zb),
                   (HULL_X + s * (wa + 3.0 * grow), y, za)]
            quad(p, pts, "foam", (0, 1, 0))
    for s in (-1.0, 1.0):  # the bow wave peeling off each side
        quad(p, [(HULL_X + s * 1.0, y, 214.0), (HULL_X + s * 12.0, y, 190.0), (HULL_X + s * 16.0, y, 178.0),
                 (HULL_X + s * 3.0, y, 210.0)], "foam", (0, 1, 0))
    quad(p, [(HULL_X - 19.0, y, -212.0), (HULL_X + 19.0, y, -212.0), (HULL_X + 15.0, y, -232.0), (HULL_X - 15.0, y, -232.0)],
         "foam", (0, 1, 0))
    return p


# ---------------------------------------------------------------------------------------------- island


def wall_number(p, text, x_face, normal_x, z_mid, y0, scale, color="white"):
    """Blocky 7-segment numbers on an upright wall facing +/-x, read from that side."""
    w, gap = SEG_W * scale, 3.0 * scale
    total = len(text) * w + (len(text) - 1) * gap
    for i, ch in enumerate(text):
        u0 = -total / 2 + i * (w + gap)
        rects = ([(SEG_W / 2 - SEG_T / 2, 0, SEG_W / 2 + SEG_T / 2, SEG_H)] if ch == "1"
                 else [SEGMENTS[s] for s in DIGITS[ch]])
        for a0, b0, a1, b1 in rects:
            # Looking at the wall from +x, +u (the reader's right) runs toward +z; from -x toward -z.
            za, zb = z_mid + normal_x * (u0 + a0 * scale), z_mid + normal_x * (u0 + a1 * scale)
            ya, yb = y0 + b0 * scale, y0 + b1 * scale
            quad(p, [(x_face, ya, za), (x_face, ya, zb), (x_face, yb, zb), (x_face, yb, za)], color, (normal_x, 0, 0))


def island():
    p = Part("CarrierIsland", outline=0.16)
    col = Part("CarrierIslandCol")

    def mass(poly, y0, y1, color, top=None):
        prism(p, poly, y0, y1, color, top=top or color, outline=0.16)
        prism(col, poly, y0, y1, "metal", outline=False)

    base = rect_pts(10.0, 44.0, 1.2)
    mass(base, -0.5, 9.0, "metal", top="darkmetal")
    windows(p, base, 5.0, 8.6, "window", floor=3.6, frac=0.35, cols=6, margin=2.0, gap=0.5, min_half=4.0)
    quad(p, [(-5.08, 0.0, -8.0), (-5.08, 0.0, -2.0), (-5.08, 3.6, -2.0), (-5.08, 3.6, -8.0)], "char", (-1, 0, 0))  # a door
    tier = rect_pts(9.0, 32.0, 1.0, 0.0, 2.0)
    mass(tier, 9.0, 14.0, "metal", top="darkmetal")
    band(p, tier, 12.6, 1.0, "team", off=0.06)
    bridge = rect_pts(11.0, 18.0, 1.4, -0.5, 10.0)
    mass(bridge, 14.0, 17.4, "metal", top="white")
    windows(p, bridge, 15.0, 16.9, "window", floor=2.0, frac=0.8, cols=1, margin=1.0, min_half=2.0)
    # Primary flight control: a glass box hanging out over the deck, aft, facing the runway.
    pri = rect_pts(3.0, 8.0, 0.4, -6.0, -6.0)
    mass(pri, 12.0, 14.6, "metal", top="white")
    quad(p, [(-7.58, 12.6, -9.5), (-7.58, 12.6, -2.5), (-7.58, 14.2, -2.5), (-7.58, 14.2, -9.5)], "window", (-1, 0, 0))

    # The funnel, raked aft, black-capped.
    funnel = [at(rect_pts(5.6, 9.0, 1.4, 0.3, -7.0), 14.0), at(rect_pts(5.0, 8.0, 1.3, 0.3, -8.5), 20.5)]
    p.loft(funnel, "metal", cap_start="metal", cap_end="char", outline=0.14)
    col.loft(funnel, "metal", cap_start="metal", cap_end="metal", outline=False)
    p.loft([at(rect_pts(5.12, 8.12, 1.3, 0.3, -8.4), 19.4), at(rect_pts(5.06, 8.06, 1.3, 0.3, -8.45), 20.3)], "char",
           outline=False)

    # The mast: a tripod up from the bridge roof, yards across it, a lamp and the radar on top.
    mx, mz = RADAR[0], RADAR[2]
    for dx, dz in ((-2.6, -2.0), (2.6, -2.0), (0.0, 3.0)):
        beam(p, (mx + dx, 17.4, mz + dz), (mx, RADAR[1] - 1.0, mz), 0.22, "metal", ink=0.06)
    block(p, (mx, RADAR[1] - 0.6, mz), (1.8, 0.8, 1.8), "darkmetal", c=0.2, ink=0.05)
    for y, half in ((23.0, 5.0), (27.0, 3.5)):
        beam(p, (mx - half, y, mz), (mx + half, y, mz), 0.1, "metal", ink=0.04)
        for s in (-1.0, 1.0):
            beam(p, (mx + s * half, y, mz), (mx + s * half, y - 1.4, mz), 0.04, "darkmetal")
    beam(p, (mx, RADAR[1] - 1.0, mz - 4.0), (mx, RADAR[1] + 4.0, mz - 4.0), 0.08, "darkmetal")  # whip aerial
    glow_box(p, (mx, RADAR[1] + 4.3, mz - 4.0), (0.5, 0.5, 0.5), "red")
    beam(p, (mx, 17.4, mz - 4.0), (mx, RADAR[1] - 1.0, mz - 4.0), 0.12, "metal", ink=0.04)

    # The hull number big on both sides, a team flag aft.
    for s in (-1.0, 1.0):
        wall_number(p, "07", s * 5.07, s, 6.0, 1.0, 0.22)
        quad(p, [(s * 4.57, 9.6, -12.0), (s * 4.57, 9.6, -6.0), (s * 4.57, 12.2, -6.0), (s * 4.57, 12.2, -12.0)], "team",
             (s, 0, 0))
    return [p, col]


def radar():
    """A wide search radar: a slatted rectangular array on a turning drum, white face, grey back."""
    p = Part("CarrierRadar", RADAR, outline=0.06)
    rx, ry, rz = RADAR
    cylinder(p, rx, rz, ry - 0.2, ry + 0.6, 0.6, "darkmetal", sides=8, ink=0.05)
    sections = []
    for k in range(6):
        x = -4.0 + k * 1.6
        bow = 0.04 * x * x
        sections.append([(rx + x, ry + 0.8 + y, rz + 0.4 + bow + t) for y, t in ((0.0, 0.0), (2.2, 0.0), (2.2, -0.25), (0.0, -0.25))])
    p.loft(sections, lambda b, s: "metal" if s == 2 else "white", cap_start="white", cap_end="white")
    beam(p, (rx, ry + 0.6, rz), (rx, ry + 1.9, rz + 0.3), 0.12, "darkmetal")
    return p


# ---------------------------------------------------------------------------------------------- AA sponsons


def aa_sponson(name, inboard):
    """The gun's tub: a steel splinter ring open aft, a pedestal at the airfield gun's height, a bracket to the hull."""
    p = Part(name, outline=0.08)
    prism(p, ngon_pts(TUB_R + 0.3, 12), -0.6, 0.0, "darkmetal", top="asphalt", outline=0.08)
    r_in, r_out, steps = TUB_R - 0.25, TUB_R, 14
    a0, a1 = math.radians(-60.0), math.radians(240.0)
    rings = []
    for k in range(steps + 1):
        a = a0 + (a1 - a0) * k / steps
        sec = [(r_in, 0.0), (r_out, 0.0), (r_out, 1.4), (r_in, 1.4)]
        rings.append([(r * math.cos(a), y, r * math.sin(a)) for r, y in sec])
    p.loft(rings, lambda b, s: "white" if s == 2 else "metal", cap_start="metal", cap_end="metal", outline=0.06)
    band_pts = [((r_out + 0.05) * math.cos(a0 + (a1 - a0) * k / steps), (r_out + 0.05) * math.sin(a0 + (a1 - a0) * k / steps))
                for k in range(steps + 1)]
    for (xa, za), (xb, zb) in zip(band_pts, band_pts[1:]):
        quad(p, [(xa, 0.9, za), (xb, 0.9, zb), (xb, 1.2, zb), (xa, 1.2, za)], "team", (xa + xb, 0, za + zb))
    cylinder(p, 0.0, 0.0, 0.0, 0.4, 1.1, "darkmetal", sides=8, ink=0.05)
    cylinder(p, 0.0, 0.0, 0.4, AA_HEAD[1] - 0.4, 0.7, "metal", sides=8, ink=0.06)
    for x, z in ((-2.2, -1.4), (2.2, -1.6)):  # ready-use lockers inside the tub
        block(p, (x, 0.5, z), (0.9, 0.9, 1.2), "darkmetal", top="metal", c=0.08, ink=0.04)
    # The bracket: a tapering girder from under the tub back in to the hull side.
    p.loft([at(rect(-2.4, -2.0, 2.4, 2.0), -0.6), at(rect(inboard * 6.0 - 1.4, -1.4, inboard * 6.0 + 1.4, 1.4), -8.0)],
           "metal", cap_start="metal", cap_end="metal", outline=0.08)
    return p


# ---------------------------------------------------------------------------------------------- props


def deck_tractor():
    """A squat yellow aircraft tug, nose +z."""
    p = Part("DeckTractor", outline=0.05)
    block(p, (0.0, 0.7, 0.0), (2.4, 0.9, 4.0), "sun", top="sun", c=0.25, ink=0.05)
    block(p, (0.0, 1.45, -1.0), (1.4, 0.7, 1.2), "sun", top="darkmetal", c=0.15, ink=0.04)
    beam(p, (0.0, 0.5, 2.0), (0.0, 0.4, 3.4), 0.08, "darkmetal")  # tow bar
    for z in (-1.3, 1.3):
        for s in (-1.0, 1.0):
            xcyl(p, s * 1.05, s * 1.35, 0.4, z, 0.4, "tire", sides=8, cap="metal", outline=False)
    return p


def deck_crew(name, shirt):
    """A deck crewman in a coloured jersey and helmet, facing +z, waving a plane on with both arms up."""
    p = Part(name, outline=0.035)
    for s in (-1.0, 1.0):
        block(p, (s * 0.17, 0.1, 0.05), (0.24, 0.2, 0.42), "tire", c=0.04, ink=0.02)
        block(p, (s * 0.17, 0.6, 0.0), (0.26, 0.85, 0.3), "khaki", c=0.06, ink=0.025)
        beam(p, (s * 0.38, 1.65, 0.0), (s * 0.75, 2.4, 0.15), 0.09, shirt)
        block(p, (s * 0.8, 2.5, 0.17), (0.14, 0.14, 0.14), "sand", c=0.03, ink=0.015)
    block(p, (0.0, 1.38, 0.0), (0.66, 0.78, 0.4), shirt, c=0.1, ink=0.03)
    block(p, (0.0, 1.95, 0.0), (0.38, 0.4, 0.38), "sand", c=0.08, ink=0.025)
    block(p, (0.0, 2.15, -0.02), (0.44, 0.22, 0.44), shirt, c=0.08, ink=0.02)
    block(p, (0.0, 1.98, 0.2), (0.3, 0.08, 0.04), "char", c=0.01, ink=0.01)  # goggles
    return p


def repair_pad():
    """The zone's paint, relative to the zone (on the deck): a yellow border, hatched ends, a giant wrench."""
    p = Part("CarrierRepairPad")
    y = 0.1
    hw, hl, line = ZONE_W * 0.5, ZONE_L * 0.5, 1.5
    for s in (-1.0, 1.0):
        paint(p, rect(s * hw - line / 2, -hl - line / 2, s * hw + line / 2, hl + line / 2), y, "sun")
        paint(p, rect(-hw, s * hl - line / 2, hw, s * hl + line / 2), y, "sun")
    for s in (-1.0, 1.0):
        z0, z1 = sorted((s * (hl - 2.0), s * (hl - 12.0)))
        x = -hw + 1.5
        while x + 10.0 + 2.2 < hw - 1.0:
            paint(p, [(x, z0), (x + 2.2, z0), (x + 12.2, z1), (x + 10.0, z1)], y, "sun")
            x += 5.0
    paint(p, rect(-3.0, -18.0, 3.0, 15.0), y, "sun")
    annulus(p, 0.0, -24.0, 3.4, 7.0, 8, (), y, "sun")
    annulus(p, 0.0, 22.0, 4.0, 8.0, 8, (1, 2), y, "sun")
    return p


# ---------------------------------------------------------------------------------------------- build


def build():
    model = Model("Carrier")
    materials = model.materials + [glow_material()]
    parts = [deck(), elevator(), hull(), hull_collider(), foam(), repair_pad()] + island() + [radar()]
    parts += [aa_sponson("CarrierAABasePort", 1.0), aa_sponson("CarrierAABaseStarboard", -1.0)]
    parts += [deck_tractor(), deck_crew("DeckCrewYellow", "sun"), deck_crew("DeckCrewRed", "red")]
    for part in parts:
        obj = part.finish(model.collection, materials)
        drop_unused_materials(obj)
        model.objects.append(obj)
    model.export(FBX_PATH, BLEND_PATH)


# ---------------------------------------------------------------------------------------------- previews


def lay_out():
    for o in [o for o in bpy.data.objects if o.name.endswith("Col")]:
        bpy.data.objects.remove(o)
    bpy.data.objects["CarrierIsland"].location = to_blender(ISLAND)
    bpy.data.objects["CarrierRadar"].location = to_blender(tuple(a + b for a, b in zip(ISLAND, RADAR)))
    bpy.data.objects["CarrierRepairPad"].location = to_blender((0.0, SURFACE, ZONE_Z))
    for name, pos in LAYOUT.items():
        bpy.data.objects[name].location = to_blender(pos)
    bpy.data.objects["DeckCrewRed"].rotation_euler = (0.0, 0.0, math.radians(180.0))
    # The airfield pack's gun on each sponson (linked from its .blend), and a sea to float in.
    lib = os.path.join(HERE, "..", "Airfield", "Airfield.blend")
    pieces = ("AAGunHead", "AAGunCradle", "AAGunBarrelLeft", "AAGunBarrelRight")
    with bpy.data.libraries.load(lib, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in pieces]
    pivots = {"AAGunHead": AA_HEAD, "AAGunCradle": AA_CRADLE, "AAGunBarrelLeft": (-AA_BARREL_X, AA_CRADLE[1], AA_BARREL_Z),
              "AAGunBarrelRight": (AA_BARREL_X, AA_CRADLE[1], AA_BARREL_Z)}
    col = bpy.context.scene.collection
    for base, spots in AA_SPOTS.items():
        src_base = bpy.data.objects[base]
        for i, spot in enumerate(spots):
            b = src_base if i == 0 else src_base.copy()
            if i:
                col.objects.link(b)
            b.location = to_blender(spot)
            for obj in dst.objects:
                o = obj.copy()
                col.objects.link(o)
                o.location = to_blender(tuple(a + c for a, c in zip(spot, pivots[obj.name.split(".")[0]])))
    mesh = bpy.data.meshes.new("Sea")
    s = 1500.0
    mesh.from_pydata([to_blender(v) for v in ((-s, WL, -s), (s, WL, -s), (s, WL, s), (-s, WL, s))], [], [(0, 1, 2, 3)])
    sea = bpy.data.objects.new("Sea", mesh)
    m = bpy.data.materials.new("SeaMat")
    m.diffuse_color = (0.05, 0.25, 0.45, 1.0)
    try:
        m.use_nodes = True
        m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.03, 0.2, 0.38, 1.0)
        m.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.3
    except Exception:
        pass
    mesh.materials.append(m)
    col.objects.link(sea)


SHOTS = [
    ("carrier_overview", (-320.0, 140.0, -420.0), (0.0, -8.0, 0.0), None),
    ("carrier_top", (-4.0, 900.0, 8.0), (-4.0, 0.0, 8.0), 520.0),
    ("carrier_side", (420.0, 20.0, 40.0), (0.0, -6.0, 10.0), None),
    ("carrier_approach", (0.0, 34.0, -620.0), (0.0, 0.0, -120.0), None),
    ("carrier_island", (-10.0, 22.0, -30.0), (35.0, 12.0, 20.0), None),
    ("carrier_bow", (-150.0, 30.0, 330.0), (0.0, -6.0, 150.0), None),
    ("carrier_aa", (-70.0, 8.0, -150.0), (-53.0, 0.0, -170.0), None),
    ("carrier_lift", (20.0, 10.0, -85.0), (46.0, 0.0, -65.0), None),
]


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    build()
    out = preview_arg(argv)
    if out:
        lay_out()
        render_previews(out, SHOTS)
