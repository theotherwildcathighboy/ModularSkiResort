"""
ski_bus_station.py - the Ski Bus Station: four drive-through coach bays off the street, the big sister of the small Ski Bus
Stop (ski_bus_depot.py). This file holds the plan, the parts and the LOD lists. ski_bus_station_bake.py makes the textures and the FBX files.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/ski_bus_station.py -- \
            --out <scratch folder>          # geometry, triangle budget, LOD chain and the report. No bake, no FBX

It also writes ski_bus_station.data.json: props, areas, walking ways and digit places for the prefab. The copy beside this file is what
tools/make-bus-station-prefab.js reads (tests/test_bus_station.py compares the two).

What comes from where
---------------------
- How it works: the vanilla BusStation02. One-way lanes, bays at 90 degrees to the side lanes, one stop marker per bay, a
  platform at the right side of every bay. The lanes, the bay stops and the asphalt are sub-nets and areas, not mesh.
- How it looks: the small stop. Its bars, hooks, materials, roof slope, cedar boards, LED pylon and corten boxes are imported
  from ski_bus_depot.py and are not copied, so a change of the family's palette reaches both.
- Its own signature: four sheds with one slope in a row (the small stop, repeated), and one straight walk with three
  steel gates and one color on the ground, past the noses of the coaches, to the lift side.
- What says "ski": skis on yellow hooks on the street side, the lodges' stone at the foot, a lit roof strip over the passage.

Frame: the small stop's authoring frame. +X = the street, Y along the street (+Y = right, seen from the street), Z up, the lot
center is the origin. `d` = depth from the lot's front edge = HALF - x. The mesh world is (y, -x, z).
All plan numbers of the bays come from the swept-path run (--plan of ski_bus_station_sweep.cjs).
"""
import argparse
import dataclasses
import json
import math
import os
import random
import sys
import types

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import ski_bus_depot as D        # noqa: E402  (the small stop: materials, bars, hooks)
import cs2_asset                 # noqa: E402
import cs2_signset               # noqa: E402
import cs2_bldg as K             # noqa: E402
import cs2_submesh               # noqa: E402
import cs2_uv                    # noqa: E402
import welcome_sign              # noqa: E402
from bldg_recipes import Budget  # noqa: E402

C = welcome_sign.C
bar = D.bar

NAME = "SkiBusStationA"
LOT = (5, 5)                     # cells: 40 x 40 m
HALF = 20.0
SEED = 20261230

# ---- plan (meters), proven by the swept path ---------------------------------------------------------------------
BAY1_D, PITCH, BAYS = 13.4, 7.2, 4          # bay center lines: 13.4 / 20.6 / 27.8 / 35.0 m from the front edge
LANE_IN_Y, LANE_OUT_Y = -17.2, 16.3          # center lines of the two side lanes
BUS_Y = 0.95                                 # the coach's middle in every bay: its bumper stays 1.5 m from the walk
CURB_OFF = 2.55 / 2 + 0.10                   # bay center line to curb face
SLAB = 0.15                                  # platform height over the lanes
WALK_Y, WALK_W = 9.6, 2.0                    # the walk past the coach noses
NOSE_Y = BUS_Y + 12.32 / 2                   # the front bumper of a coach at its stop
STOP_LINE = (NOSE_Y + 0.25, NOSE_Y + 0.55)   # painted across each bay lane
#: painted ground (the walk over the lanes, the bay numbers, the foot of a ramp) stands this high over the lot. The game keeps the
#: terrain in steps of 4096 m / 65536 = 6.25 cm (TerrainSystem kDefaultHeightScaleOffset, R16_UNorm), so a leveled lot can stand up to
#: 3.1 cm over the building's zero. A sheet 1 cm over zero vanishes in places. At 5 cm it never does
FLUSH = 0.05
LIFT_Z = 0.06                                # top of the landing at the back edge
OVER = 0.010                                 # a sheet on a slab: two faces in one plane flicker

PLAZA = [(-12.0, 0.25), (-12.9, 1.5), (-13.4, 4.0), (-13.8, 6.5), (-13.6, 8.5), (-12.7, 10.0), (-11.0, 10.9), (-8.4, 11.45),
         (-3.9, 12.025), (5.7, 12.025), (7.0, 11.7), (8.2, 11.1), (9.6, 10.0), (10.9, 8.7), (11.9, 7.0), (12.3, 5.0),
         (11.8, 2.5), (10.6, 0.9), (9.6, 0.25)]                                    # (y, d)
#: a platform, relative to its curb line: (y, d - curb)
PLATFORM = [(-2.2, -3.0), (-3.8, -2.1), (-5.7, -1.2), (-5.5, -0.5), (-3.9, 0.0), (5.9, 0.0), (7.0, -0.35), (8.5, -1.2),
            (9.8, -2.2), (10.7, -3.0)]
#: kept free for a city bus stop that can come later: (y, d) of its curb in front of the lot, and of a covered way to the hall
CITY_CURB = ((-9.6, -3.0), (2.8, 0.0))
CITY_WAY = ((0.5, 0.0), (2.7, 3.4))
#: the walk leaves the plaza over a dropped curb: (left, right) of its top edge. The slab has a notch there
DROP_A, DROP_B = (8.6, 9.25), (10.6, 7.6)
PLAZA_TOP = PLAZA[:11] + [DROP_A, DROP_B] + PLAZA[14:]
#: a platform stops before the walk: full height up to RAMP_Y[0], then a ramp down to the walk's edge
RAMP_Y = (7.2, WALK_Y - WALK_W / 2)
#: planting behind bay 4, beside the lift portal. The swept path of bay 4 stays 0.4 m away
BED4 = [(0.6, 39.75), (0.6, 38.2), (1.6, 37.45), (7.3, 37.45), (7.3, 39.75)]
LIFT_PAD = [(7.9, 39.75), (7.9, 37.3), (11.6, 37.3), (11.6, 39.75)]                   # the walk's landing at the back edge

# ---- family numbers ----------------------------------------------------------------------------------------------
SLOPE = D.SLOPE                              # one roof slope for the small stop and all sheds here
CEIL_UP, ROOF_UP = 0.24, 0.30                # ceiling and roof top over the beam line
#: the vanilla BusStation02: 7,712 / 2,524 / 497. The cap went from 7,900 to 8,000 with the letters and the painted ground in the mesh
BUDGET = Budget(7900, 8000, 2500, 490, 500)
GROUND = ("pad_",)

LOCAL_MATS = {
    "pad_edge": K.BldgMat("Concrete034", (1.1, 0.55), (0.80, 0.79, 0.76), proj="inplane"),
    "pad_warn": K.BldgMat("Concrete034", (1.1, 0.55), (0.40, 0.39, 0.375), proj="inplane"),
    "pull_steel": K.BldgMat("Metal032", (1.5, 1.5), (0.62, 0.62, 0.61), smooth=0.6, metal=0.7),
    "light_warm": K.BldgMat(None, None, (1.0, 0.86, 0.66), smooth=0.5),
    "skylight": K.BldgMat(None, None, (0.80, 0.83, 0.84), smooth=0.62),        # frosted, lit from below at night
    "band_red": K.BldgMat("Concrete034", (1.1, 0.55), (0.47, 0.175, 0.125), proj="inplane"),   # the walk
    "ski_red": K.BldgMat(None, None, (0.70, 0.07, 0.06), smooth=0.6),
    "ski_blue": K.BldgMat(None, None, (0.09, 0.30, 0.52), smooth=0.6),
    "ski_cream": K.BldgMat(None, None, (0.90, 0.88, 0.82), smooth=0.6),
    "led_red": K.BldgMat(None, None, (0.80, 0.06, 0.045), smooth=0.45),        # SKI BUS
    "road_paint": K.BldgMat(None, None, (0.80, 0.80, 0.78), smooth=0.30),      # the bay numbers on the asphalt
    "road_side": K.BldgMat(None, None, (0.215, 0.217, 0.225), smooth=0.14),    # the sides of all paint: asphalt
}
K.BLDG_MATERIALS.update(LOCAL_MATS)
tp = D.texpass_config("v1")
K.BLDG_MATERIALS.update(tp["mats"])          # the look the small stop ships with
#: the outside boards and slats, darker than the small stop's cedar, toward the lodges' timber (timber_lap). Ceilings stay warm
K.BLDG_MATERIALS["cedar_dark"] = K.BLDG_MATERIALS["cedar"]._replace(target_srgb=(0.44, 0.285, 0.18)) if hasattr(
    K.BLDG_MATERIALS["cedar"], "_replace") else dataclasses.replace(K.BLDG_MATERIALS["cedar"], target_srgb=(0.44, 0.285, 0.18))
STONE = "stone_rubble"                       # the lodges' ground floor
BASE_H = 0.45                                # the stone base of the main shelter

FACE = "led_face"                            # painted band faces (board plates, numbers on the blades): the small stop's band method
#: the letters are the small stop's. The digits have a 1 with a flag and a foot. System fonts, drawn as outlines, never shipped
FONTS = {"letters": lambda: cs2_signset.typeface_path(cs2_signset.typeface("bahnschrift_semibold")),
         "digits": lambda: os.path.join(cs2_signset.FONT_DIR, "consolab.ttf")}


def xd(d):
    return HALF - d


def curb_d(k):
    return BAY1_D + PITCH * k - CURB_OFF


_GLYPH = {}


def glyphs(body, font, w, h, bold=0.012, res=2):
    """The outline of a text as triangles [(u, v) x 3], centered on (0, 0), scaled into w x h meters, and its size."""
    key = (body, font, bold, res)
    if key not in _GLYPH:
        cu = bpy.data.curves.new("glyphs", "FONT")
        cu.body, cu.offset, cu.resolution_u = body, bold, res
        cu.font = bpy.data.fonts.load(FONTS[font](), check_existing=True)
        o = bpy.data.objects.new("glyphs", cu)
        bpy.context.scene.collection.objects.link(o)
        me = bpy.data.meshes.new_from_object(o.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=2e-3)
        bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(7.0), verts=bm.verts[:], edges=bm.edges[:])
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        T = [tuple((v.co.x, v.co.y) for v in f.verts) for f in bm.faces if f.calc_area() > 1e-7]
        bm.free()
        bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.curves.remove(cu)
        bpy.data.meshes.remove(me)
        xs, ys = [p[0] for t in T for p in t], [p[1] for t in T for p in t]
        _GLYPH[key] = T, (min(xs), max(xs)), (min(ys), max(ys))
    T, (xa, xb), (ya, yb) = _GLYPH[key]
    k = min(w / (xb - xa), h / (yb - ya))
    return [tuple(((x - (xa + xb) / 2) * k, (y - (ya + yb) / 2) * k) for x, y in t) for t in T], (k * (xb - xa), k * (yb - ya))


def rim(tris):
    """The outer edges of a flat triangle set, as pairs of points."""
    r = lambda p: (round(p[0], 5), round(p[1], 5))
    n = {}
    for t in tris:
        for a, b in ((t[0], t[1]), (t[1], t[2]), (t[2], t[0])):
            n.setdefault(frozenset((r(a), r(b))), []).append((a, b))
    return [e[0] for e in n.values() if len(e) == 1]


def placed(parts, m):
    for o, _k in parts:
        o.data.transform(m)
        if m.determinant() < 0:
            o.data.flip_normals()
        if "prism_axis" in o:
            o["prism_axis"] = tuple((m.to_3x3() @ Vector(o["prism_axis"])).normalized())
    return parts


def box(name, lo, hi, mat, **kw):
    lo2 = tuple(min(a, b) for a, b in zip(lo, hi))
    hi2 = tuple(max(a, b) for a, b in zip(lo, hi))
    return K.box_part(name, lo2, hi2, mat, **kw)


def slab(name, pts, z1, mat="pad_concrete", rim=0.30, open_=()):
    """A platform: a walking face, a pale curb rim around it and the drop to the lane. pts = (y, d). open_ = the edges (as pairs of
    points) where a ramp goes on: no rim, no drop."""
    gone = [{(round(xd(d), 4), round(y, 4)) for y, d in e} for e in open_]
    P = [Vector((xd(d), y)) for y, d in pts]
    if sum(a.x * b.y - b.x * a.y for a, b in zip(P, P[1:] + P[:1])) < 0:
        P.reverse()
    n = len(P)
    shut = [{(round(p.x, 4), round(p.y, 4)) for p in (P[i], P[(i + 1) % n])} not in gone for i in range(n)]
    inner = []
    for i in range(n):
        a, b, c = P[i - 1], P[i], P[(i + 1) % n]
        e0, e1 = (b - a).normalized(), (c - b).normalized()
        n0, n1 = Vector((-e0.y, e0.x)), Vector((-e1.y, e1.x))
        m = (n0 + n1).normalized()
        if shut[i - 1] and shut[i]:
            inner.append(b + m * (rim / max(m.dot(n0), 0.4)))
        else:                                   # the rim ends on the ramp's edge
            e, q = (e1, n0) if shut[i - 1] else (-e0, n1)
            inner.append(b + e * (rim / max(abs(e.dot(q)), 0.4)) if shut[i - 1] or shut[i] else b)

    def top(bm):
        C.face(bm, [(p.x, p.y, z1) for p in inner], (0, 0, 1))

    def edge(bm):
        for i in range(n):
            j = (i + 1) % n
            if not shut[i]:
                continue
            C.face(bm, [(P[i].x, P[i].y, z1), (P[j].x, P[j].y, z1), (inner[j].x, inner[j].y, z1),
                        (inner[i].x, inner[i].y, z1)], (0, 0, 1))
            e = P[j] - P[i]
            C.face(bm, [(P[i].x, P[i].y, 0.0), (P[j].x, P[j].y, 0.0), (P[j].x, P[j].y, z1), (P[i].x, P[i].y, z1)],
                   (e.y, -e.x, 0))
    return C.new_part(f"pad_top_{name}", top, mat) + C.new_part(f"pad_edge_{name}", edge, "pad_edge")


def ramp(tag, faces, mat):
    """Sloped ground faces. faces = lists of (y, d, z)."""
    return C.quads_part(f"pad_ramp_{tag}", [([(xd(d), y, z) for y, d, z in q], (0, 0, 1)) for q in faces], mat)


def post(tag, x, y, z1, s=0.18, z0=SLAB, plate=0.36):
    P = bar(f"post_{tag}", (x, y, z0 + 0.015), (x, y, z1), s, s, "steel_ox", up=(1, 0, 0), caps=(False, True))
    h = plate / 2
    return P + box(f"plate_{tag}", (x - h, y - h, z0), (x + h, y + h, z0 + 0.022), "steel_ox", drop=("-Z",))


def shed(tag, y0, y1, d_hi, d_lo, line, rafters, rd=0.20, rw=0.09, sky=None):
    """One mono-pitch roof as on the small stop: exposed rafters, cedar ceiling, corrugated sheets, a steel edge, a gutter and
    a snow stop on the low side. line(x) = beam top. sky = (y, y) of a frosted strip from the high to the low edge."""
    P = []
    xh, xl = xd(d_hi), xd(d_lo)
    s = 1.0 if xh > xl else -1.0
    for i, y in enumerate(rafters):
        a, b = xl + s * 0.04, xh - s * 0.02
        P += bar(f"rafter_{tag}{i}", (a, y, line(a) + rd / 2), (b, y, line(b) + rd / 2), rw, rd, "steel_ox", caps=(True, True),
                 chamfer=0.0)
    zc, zt = CEIL_UP - 0.20 + rd, ROOF_UP - 0.20 + rd + 0.02
    pt = lambda x, y, up: (x, y, line(x) + up)
    runs = [(y0, y1)] if not sky else [(y0, sky[0]), (sky[1], y1)]
    P += C.quads_part(f"ceil_{tag}", [([pt(xl, a, zc), pt(xh, a, zc), pt(xh, b, zc), pt(xl, b, zc)], (0, 0, -1)) for a, b in runs], "cedar_ceil")
    P += C.quads_part(f"roof_{tag}", [([pt(xl, a, zt), pt(xh, a, zt), pt(xh, b, zt), pt(xl, b, zt)], (0, 0, 1)) for a, b in runs], "roof_metal")
    if sky:
        a, b = sky
        P += C.quads_part(f"skylight_{tag}", [([pt(xl, a, zt), pt(xh, a, zt), pt(xh, b, zt), pt(xl, b, zt)], (0, 0, 1)),
                                              ([pt(xl, a, zc), pt(xh, a, zc), pt(xh, b, zc), pt(xl, b, zc)], (0, 0, -1))], "skylight")
        for i, y in enumerate(sky):
            P += bar(f"skyframe_{tag}{i}", pt(xl, y, zt + 0.04), pt(xh, y, zt + 0.04), 0.09, 0.12, "steel_ox", caps=(True, True), chamfer=0.0)
        for i in range(1, 5):
            x = xl + (xh - xl) * i / 5
            P += bar(f"skybar_{tag}{i}", pt(x, a, zt + 0.015), pt(x, b, zt + 0.015), 0.05, 0.05, "steel_ox", chamfer=0.0)
    # the edge is a real fascia, 0.20 m deep, flush with the sheet and with the glass strip: a step there lets one look through
    fz = zt - 0.20
    q = []
    for y, out in ((y0, -1), (y1, 1)):
        q.append(([pt(xl, y, fz), pt(xh, y, fz), pt(xh, y, zt), pt(xl, y, zt)], (0, out, 0)))
    for x, out in ((xl, -s), (xh, s)):
        q.append(([pt(x, y0, fz), pt(x, y1, fz), pt(x, y1, zt), pt(x, y0, zt)], (out, 0, 0)))
    # its back: the edge hangs under the ceiling, and from below nobody may look through it. Bottom edge shared, 1.2 cm in at the ceiling
    for (f, (nx, ny, _z)) in q[:4]:
        q.append(([f[1], f[0], *((x - nx * 0.012, y - ny * 0.012, z - zt + zc + 0.005) for x, y, z in (f[3], f[2]))], (-nx, -ny, 0)))
    P += C.quads_part(f"roofedge_{tag}", q, "steel_ox")
    # snow stop: a double rail 0.45 m up from the low edge on short feet, its ends inside the last feet; gutter below the edge
    xs = xl + s * 0.45
    zs = line(xs) + zt
    for j, up in enumerate((0.10, 0.19)):
        P += bar(f"snowrail_{tag}{j}", (xs, y0 + 0.4, zs + up), (xs, y1 - 0.4, zs + up), 0.035, 0.035, "steel_ox", chamfer=0.0)
    m = max(2, int((y1 - y0) / 2.4))
    for j in range(m + 1):
        y = y0 + 0.4 + (y1 - y0 - 0.8) * j / m
        P += bar(f"snowfoot_{tag}{j}", (xs, y, zs - 0.01), (xs, y, zs + 0.21), 0.03, 0.05, "steel_ox", up=(1, 0, 0), chamfer=0.0)
    gx = xl - s * 0.06
    P += bar(f"gutter_{tag}", (gx, y0 + 0.02, line(xl) + zt - 0.13), (gx, y1 - 0.02, line(xl) + zt - 0.13), 0.12, 0.10, "steel_ox",
             caps=(True, True), chamfer=0.0)
    return P


def downpipe(tag, x_post, y, x_gut, z_gut, side):
    """From the gutter back to the post and down its face, with two clips and a shoe."""
    xp = x_post + side * 0.135
    P = bar(f"pipe_{tag}a", (x_gut, y, z_gut), (xp, y, z_gut - 0.32), 0.07, 0.07, "steel_ox", chamfer=0.0)
    P += bar(f"pipe_{tag}b", (xp, y, z_gut - 0.30), (xp, y, SLAB + 0.10), 0.07, 0.07, "steel_ox", up=(1, 0, 0), chamfer=0.0)
    P += bar(f"pipe_{tag}c", (xp, y, SLAB + 0.13), (xp + side * 0.16, y, SLAB + 0.05), 0.07, 0.07, "steel_ox", caps=(False, True), chamfer=0.0)
    for j, z in enumerate((0.9, 2.1)):
        P += box(f"clip_{tag}{j}", (x_post + side * 0.085, y - 0.055, z), (xp + side * 0.045, y + 0.055, z + 0.03), "steel_ox")
    return P


def hook(n, z):
    """The small stop's hook, without the two root faces that lie inside its base."""
    P = D.hook_parts(n, 0.0, 0.0, z, closed=True)
    for o, _k in P[1:]:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if max(v.co.x for v in f.verts) < 0.027], context="FACES_ONLY")
        bm.to_mesh(o.data)
        bm.free()
    return P


def cedar_wall(tag, x, ya, yb, z0, boards, hooks, seed, rows=(1.36, 0.88), pitch=0.62):
    """The small stop's board wall: closed boards with real gaps, a steel cap. hooks = +1 / -1 (the side) or 0, rows = their
    heights over z0."""
    rng = random.Random(seed)
    P, z, t = [], z0, D.BOARD_T / 2
    for n in range(boards):
        P += C.quads_part(f"plank_{tag}_{n}", [
            ([(x + t, ya, z), (x + t, yb, z), (x + t, yb, z + D.BOARD_H), (x + t, ya, z + D.BOARD_H)], (1, 0, 0)),
            ([(x - t, ya, z), (x - t, yb, z), (x - t, yb, z + D.BOARD_H), (x - t, ya, z + D.BOARD_H)], (-1, 0, 0)),
            ([(x - t, ya, z + D.BOARD_H), (x + t, ya, z + D.BOARD_H), (x + t, yb, z + D.BOARD_H), (x - t, yb, z + D.BOARD_H)], (0, 0, 1)),
            ([(x - t, ya, z), (x + t, ya, z), (x + t, yb, z), (x - t, yb, z)], (0, 0, -1))], "cedar_dark")
        z += D.BOARD_H + rng.choice((0.003, 0.004, 0.008, 0.012))
    P += bar(f"wallcap_{tag}", (x, ya, z + 0.015), (x, yb, z + 0.015), 0.07, 0.05, "steel_ox", chamfer=0.0)
    if hooks:
        n = 100 * seed
        for zh, off in zip((z0 + r for r in rows), (0.0, 0.28)):
            y = ya + 0.42 + off
            while y < yb - 0.3:
                h = hook(n, zh)
                m = Matrix.Translation((x + hooks * t, y, 0.0))
                P += placed(h, m @ Matrix.Rotation(math.pi, 4, "Z") if hooks < 0 else m)
                n += 1
                y += pitch
    return P


def glazing(tag, axis, plane, a, b, z0, z1, rows=1, cols=1):
    """Clear panes in a steel frame, in the plane x = plane ("X", running a..b in y) or y = plane ("Y", a..b in x)."""
    fw, fd = 0.07, 0.06
    pt = (lambda u, z: (plane, u, z)) if axis == "X" else (lambda u, z: (u, plane, z))
    side = (0, 1, 0) if axis == "X" else (1, 0, 0)
    P = []
    us = [a + (b - a) * i / cols for i in range(cols + 1)]
    for i, u in enumerate(us):
        u = min(max(u, a + fw / 2), b - fw / 2)
        P += bar(f"pfs_{tag}{i}", pt(u, z0), pt(u, z1), fd, fw, "steel_ox", up=side, chamfer=0.0)
    zs = [z0 + (z1 - z0) * i / rows for i in range(rows + 1)]
    for i, z in enumerate(zs):
        z = min(max(z, z0 + fw / 2), z1 - fw / 2)
        P += bar(f"pfr_{tag}{i}", pt(a + fw, z), pt(b - fw, z), fd, fw, "steel_ox", chamfer=0.0)
    out = (1, 0, 0) if axis == "X" else (0, -1, 0)
    for r in range(rows):
        P += C.quads_part(f"glass_{tag}{r}", [([pt(a + fw / 2, zs[r]), pt(b - fw / 2, zs[r]), pt(b - fw / 2, zs[r + 1]), pt(a + fw / 2, zs[r + 1])], out)], D.GLASS_KEY)
    return P


def slope_glass(tag, y, xa, xb, z0, top, cols):
    """Clear panes in the plane y = const under a sloped member. top(x) = its underside."""
    fw, fd = 0.07, 0.06
    P = []
    for i in range(cols + 1):
        x = min(max(xa + (xb - xa) * i / cols, xa + fw / 2), xb - fw / 2)
        P += bar(f"pfs_{tag}{i}", (x, y, z0), (x, y, top(x) + 0.01), fd, fw, "steel_ox", up=(1, 0, 0), chamfer=0.0)
    P += bar(f"pfr_{tag}0", (xa + fw, y, z0 + fw / 2), (xb - fw, y, z0 + fw / 2), fd, fw, "steel_ox", chamfer=0.0)
    P += bar(f"pfr_{tag}1", (xa + fw, y, top(xa + fw) - fw / 2), (xb - fw, y, top(xb - fw) - fw / 2), fd, fw, "steel_ox", chamfer=0.0)
    a, b = xa + fw / 2, xb - fw / 2
    return P + C.quads_part(f"glass_{tag}", [([(a, y, z0 + fw / 2), (b, y, z0 + fw / 2), (b, y, top(b) - fw / 2), (a, y, top(a) - fw / 2)], (0, -1, 0))], D.GLASS_KEY)


def blocking(tag, pts, n):
    """A closing board between two rafters or beams, seen from both sides. pts = its corners, n = its direction."""
    return C.quads_part(f"block_{tag}", [(pts, n), (pts[::-1], tuple(-v for v in n))], "steel_ox")


def stone_base(tag, lo, hi, h=BASE_H):
    """The lodges' stone with a thin concrete cap, on the platform."""
    (xa, ya), (xb, yb) = lo, hi
    P = box(f"plinth_{tag}", (xa, ya, SLAB), (xb, yb, SLAB + h), STONE, drop=("-Z", "+Z"))
    return P + box(f"plinthcap_{tag}", (xa - 0.03, ya - 0.03, SLAB + h), (xb + 0.03, yb + 0.03, SLAB + h + 0.06), "pad_edge", drop=("-Z",))


def ski_pair(tag, x, y, z0, turn, mat, length=1.68):
    """A pair of skis that hangs on a wall hook, tips up, bases to the wall. Three pieces each, open toward the wall but for the tip."""
    q = []
    for s in (-1, 1):
        c, w = y + s * 0.062, 0.050
        rail = [(z0, 0.045, 0.8), (z0 + 0.45 * length, 0.030, 0.72), (z0 + 0.90 * length, 0.045, 1.0), (z0 + length, 0.105, 0.35)]
        for (za, xa, wa), (zb, xb, wb) in zip(rail, rail[1:]):
            la = lambda z: turn * (z - z0)
            a0, a1, b0, b1 = c - w * wa + la(za), c + w * wa + la(za), c - w * wb + la(zb), c + w * wb + la(zb)
            q.append(([(x + xa, a0, za), (x + xa, a1, za), (x + xb, b1, zb), (x + xb, b0, zb)], (1, 0, 0)))
            q.append(([(x + xa, a0, za), (x + xb, b0, zb), (x + xb - 0.022, b0, zb), (x + xa - 0.022, a0, za)], (0, -1, 0)))
            q.append(([(x + xa, a1, za), (x + xb, b1, zb), (x + xb - 0.022, b1, zb), (x + xa - 0.022, a1, za)], (0, 1, 0)))
        q.append(([(x + xa - 0.022, a1, za), (x + xa - 0.022, a0, za), (x + xb - 0.022, b0, zb), (x + xb - 0.022, b1, zb)], (-1, 0, 0)))      # the tip stands off the wall
    P = C.quads_part(f"skiwall_{tag}", q, mat)
    zb = z0 + 0.45 * length
    for i, s in enumerate((-1, 1)):
        c = y + s * 0.062 + turn * 0.45 * length
        P += box(f"skibind_{tag}{i}", (x + 0.028, c - 0.036, zb - 0.15), (x + 0.075, c + 0.036, zb + 0.13), "hook_black", drop=("-X",))
    return P


def door(tag, plane, a, b, z1):
    """A pair of glass doors with kick plates and pull bars on both sides."""
    mid = 0.5 * (a + b)
    P = []
    for j, (u, v, h) in enumerate(((a, mid - 0.005, mid - 0.13), (mid + 0.005, b, mid + 0.13))):
        P += glazing(f"{tag}{j}", "X", plane, u, v, SLAB + 0.03, z1, 1)
        P += box(f"kick_{tag}{j}", (plane - 0.036, u + 0.07, SLAB + 0.10), (plane + 0.036, v - 0.07, SLAB + 0.32), "steel_ox")
        for k, sx in enumerate((-1, 1)):
            x = plane + sx * 0.085
            P += bar(f"pull_{tag}{j}{k}", (x, h, 0.95), (x, h, 1.55), 0.03, 0.03, "pull_steel", up=(1, 0, 0), caps=(True, True), chamfer=0.0)
            for q, z in enumerate((1.02, 1.48)):
                P += bar(f"pullfoot_{tag}{j}{k}{q}", (plane + sx * 0.03, h, z), (x, h, z), 0.02, 0.02, "pull_steel", chamfer=0.0)
    return P


def main_hall():
    """The front shelter: a glass waiting room (two bays), an open passage and a bay with ski hooks behind cedar."""
    P = []
    xs, xp = xd(4.4), xd(9.4)                       # post rows: street side, platform side
    line = lambda x: 3.95 + (x - xs) * SLOPE
    Y = (-6.0, -2.8, 0.4, 2.8, 6.0)
    for r, x in (("s", xs), ("p", xp)):
        top = line(x) - 0.34
        for i, y in enumerate(Y):
            P += post(f"m{r}{i}", x, y, top + 0.01, s=0.20, plate=0.40)
        P += bar(f"beam_m{r}", (x, -6.55, top + 0.17), (x, 6.55, top + 0.17), 0.16, 0.34, "steel_ox", caps=(True, True))
    for i, y in enumerate(Y):
        a, b = xp + 0.08, xs - 0.08
        P += bar(f"crossb_m{i}", (a, y, line(a) - 0.14), (b, y, line(b) - 0.14), 0.12, 0.24, "steel_ox", chamfer=0.0)
    raf = [-6.3 + 1.4 * i for i in range(10)]
    P += shed("m", -6.7, 6.7, 3.4, 11.65, line, raf, rd=0.24, rw=0.10, sky=(0.78, 2.02))
    zg = line(xd(11.65)) + 0.26
    for i, y in ((0, Y[0]), (1, Y[4])):
        P += downpipe(f"m{i}", xp, y, xd(11.65) - 0.06, zg, -1)
    h, zp = 0.10, SLAB + BASE_H + 0.06
    ts, tp_ = line(xs) - 0.34, line(xp) - 0.34            # undersides of the two beams
    # waiting room: stone base, glass up to the beams on all sides, the doors, a cedar end wall with glass over it
    for i, (a, b) in enumerate(((Y[0], Y[1]), (Y[1], Y[2]))):
        P += glazing(f"s{i}", "X", xs, a + h, b - h, zp, ts, 1, 2)
        P += stone_base(f"{i}", (xs - 0.13, a + h), (xs + 0.13, b - h))
    P += glazing("p0", "X", xp, Y[0] + h, Y[1] - h, zp, tp_, 1, 2)
    P += stone_base("2", (xp - 0.13, Y[0] + h), (xp + 0.13, Y[1] - h))
    P += glazing("p1", "X", xp, Y[1] + h, -1.95, SLAB + 0.03, tp_, 1, 1)
    P += door("d", xp, -1.93, -0.17 + 0.0, 2.45)
    P += bar("pfr_door", (xp, -1.95, 2.49), (xp, Y[2] - h, 2.49), 0.08, 0.08, "steel_ox", chamfer=0.0)
    P += glazing("p2", "X", xp, -0.15, Y[2] - h, SLAB + 0.03, 2.45, 1, 1)
    P += glazing("p3", "X", xp, -1.95, Y[2] - h, 2.53, tp_, 1, 2)
    under = lambda x: line(x) - 0.26                     # underside of the cross beams
    P += slope_glass("i0", Y[2], xp + 0.1, xs - 0.1, SLAB + 0.10, under, 3)
    # end wall of the room, toward the pylon: cedar on both faces. Built in x = const, turned by 90 degrees
    turn = Matrix.Translation((0, Y[0], 0)) @ Matrix.Rotation(math.radians(-90), 4, "Z")
    P += stone_base("3", (xp + 0.13, Y[0] - 0.13), (xs - 0.13, Y[0] + 0.13))
    P += placed(cedar_wall("e", 0.0, xp + h, xs - h, zp, 9, 0, 5), turn)
    P += slope_glass("e0", Y[0], xp + h, xs - h, zp + 9 * D.BOARD_H + 0.10, under, 3)
    # between the beams and the ceiling: closing boards, so that no sky shows over the glass
    up = CEIL_UP + 0.04
    for r, x in (("s", xs), ("p", xp)):
        P += blocking(r, [(x, Y[0], line(x) - 0.01), (x, Y[2], line(x) - 0.01), (x, Y[2], line(x) + up), (x, Y[0], line(x) + up)], (1, 0, 0))
    for r, y in (("e", Y[0]), ("i", Y[2])):
        P += blocking(r, [(xp, y, line(xp) - 0.03), (xs, y, line(xs) - 0.03), (xs, y, line(xs) + up), (xp, y, line(xp) + up)], (0, -1, 0))
    # the hook bay: cedar with skis on yellow hooks to the street, a bench under it on the platform side
    P += stone_base("4", (xs - 0.13, Y[3] + h), (xs + 0.13, Y[4] - h))
    P += cedar_wall("h", xs, Y[3] + h, Y[4] - h, zp, 9, 1, 7, rows=(1.42,), pitch=0.56)
    for i, (n, z, t, mat) in enumerate(((0, 0.0, 0.015, "ski_red"), (1, 0.05, -0.02, "ski_cream"), (3, -0.03, 0.01, "ski_blue"), (4, 0.04, 0.03, "ski_red"))):
        P += ski_pair(str(i), xs + 0.045, Y[3] + h + 0.42 + 0.56 * n, zp + 0.06 + z, t, mat)
    P += glazing("e1", "Y", Y[4], xp + 1.9, xs - 0.08, SLAB + 0.25, 2.60, 1, 2)
    a = xp + 1.9                                         # the free end of that frame gets a lid
    P += C.quads_part("pfs_e1lid", [([(a, Y[4] - 0.03, 2.60), (a + 0.07, Y[4] - 0.03, 2.60), (a + 0.07, Y[4] + 0.03, 2.60), (a, Y[4] + 0.03, 2.60)], (0, 0, 1))], "steel_ox")
    # hanging screen over the passage, both ways
    P += screen("m", xd(7.6), 1.6, line, along="Y")
    # light strips in the ceiling, between rafters (never three at one spacing)
    for i, (d, y) in enumerate(((6.2, -4.2), (6.2, -1.4), (6.2, 4.2), (10.5, -4.2), (10.5, 5.6))):
        P += strip(f"m{i}", xd(d), y, line, 0.24)
    return P


def strip(tag, x, y, line, rd, w=1.1):
    z = line(x) + CEIL_UP - 0.20 + rd - 0.02
    a, b = x - 0.06, x + 0.06
    return C.quads_part(f"light_{tag}", [([(a, y - w / 2, z + (a - x) * SLOPE), (b, y - w / 2, z + (b - x) * SLOPE),
                                           (b, y + w / 2, z + (b - x) * SLOPE), (a, y + w / 2, z + (a - x) * SLOPE)], (0, 0, -1))], "light_warm")


def screen(tag, x, y, line, along="X", z=(2.42, 2.90), w=1.10):
    """The small stop's hanging arrival screen, with the live face on both sides."""
    s = 0.04
    lo = (x - w / 2, y - s, z[0]) if along == "X" else (x - s, y - w / 2, z[0])
    hi = (x + w / 2, y + s, z[1]) if along == "X" else (x + s, y + w / 2, z[1])
    P = box(f"screencase_{tag}", lo, hi, "case_dark", drop=("-Y", "+Y") if along == "X" else ("-X", "+X"))
    for i, u in enumerate((-w / 2 + 0.2, w / 2 - 0.2)):
        px, py = (x + u, y) if along == "X" else (x, y + u)
        P += box(f"screenhang_{tag}{i}", (px - 0.02, py - 0.02, z[1] - 0.01), (px + 0.02, py + 0.02, line(px) + 0.02), "case_dark", drop=("-Z", "+Z"))
    return P


def platform_shed(k):
    """The slim shed of bay k + 1: one post row at the back edge, the roof reaches out to the curb on struts."""
    P = []
    c = curb_d(k)
    x = xd(c - 2.45)
    line = lambda q: 3.00 + (x - q) * SLOPE          # rises toward the coach, as the small stop rises toward its curb
    Y = (-1.2, 2.3, 5.8)
    top = line(x) - 0.26
    for i, y in enumerate(Y):
        P += post(f"{k}{i}", x, y, top + 0.01, s=0.18)
        P += bar(f"arm_{k}{i}", (x + 0.35, y, line(x + 0.35) - 0.11), (x - 2.15, y, line(x - 2.15) - 0.11), 0.12, 0.22, "steel_ox", caps=(True, True), chamfer=0.0)
        P += bar(f"strut_{k}{i}", (x - 0.06, y, 2.05), (x - 1.15, y, line(x - 1.15) - 0.20), 0.09, 0.09, "steel_ox", chamfer=0.0)
    P += bar(f"beam_{k}", (x, -1.9, top + 0.13), (x, 6.5, top + 0.13), 0.14, 0.26, "steel_ox", caps=(True, True))
    xf = x - 1.95
    P += bar(f"beamf_{k}", (xf, -1.9, line(xf) - 0.08), (xf, 6.5, line(xf) - 0.08), 0.10, 0.16, "steel_ox", caps=(True, True), chamfer=0.0)
    P += shed(str(k), -2.0, 6.6, c - 0.22, c - 3.0, line, [-1.7 + 1.6 * i for i in range(6)])
    P += downpipe(str(k), x, Y[0], xd(c - 3.0) + 0.06, line(xd(c - 3.0)) + 0.17, 1)
    # one bay of cedar with hooks, one bay of glass; the middle platform is turned around, so the row does not repeat
    ced, gl = ((0, 1), (1, 2)) if k != 2 else ((1, 2), (0, 1))
    P += cedar_wall(str(k), x, Y[ced[0]] + 0.09, Y[ced[1]] - 0.09, SLAB + 0.10, 9, -1, 10 + k)
    P += glazing(str(k), "X", x, Y[gl[0]] + 0.09, Y[gl[1]] - 0.09, SLAB + 0.25, 2.55, 1, 2)
    P += screen(str(k), x - 1.25, 4.05 if k != 2 else 0.55, line, along="X", z=(2.38, 2.80), w=0.96)
    P += strip(f"{k}a", x - 0.95, 0.70, line, 0.20)
    P += strip(f"{k}b", x - 0.95, 4.70 if k != 2 else 3.9, line, 0.20)
    return P


def sign_at(k):
    """(y, d) of the bay number."""
    return (6.95, curb_d(k) - 1.55) if k else (7.3, 10.2)


def bay_sign(k):
    """The bay number: a corten blade on a steel post at the coach's nose, number faces toward the walk and the platform."""
    y, d = sign_at(k)
    x = xd(d)
    P = post(f"n{k}", x, y, 3.32, s=0.10, plate=0.26)
    P += box(f"blade_{k}", (x - 0.30, y - 0.045, 2.50), (x + 0.30, y + 0.045, 3.25), "corten")
    for tag, sy in (("f", 1), ("b", -1)):
        q = [(x - 0.25, y + sy * 0.055, 2.57), (x + 0.25, y + sy * 0.055, 2.57), (x + 0.25, y + sy * 0.055, 3.18), (x - 0.25, y + sy * 0.055, 3.18)]
        P += C.quads_part(f"ledface_n{k}{tag}", [(q, (0, sy, 0))], FACE)
    return P


def gate(tag, d, w=2.5, h=2.95, deep=1.5, z0=SLAB):
    """A portal on the walk: two level steel frames with dark cedar slats across them."""
    P = []
    f = lambda y: h + 0.13
    a, b = WALK_Y - w / 2 - 0.60, WALK_Y + w / 2 + 0.40
    xs = (xd(d) + deep / 2, xd(d) - deep / 2)
    for j, x in enumerate(xs):
        for i, s in enumerate((-1, 1)):
            P += post(f"g{tag}{j}{i}", x, WALK_Y + s * w / 2, h + 0.01, s=0.16, z0=z0, plate=0.34)
        P += bar(f"gatebeam_{tag}{j}", (x, a, f(a)), (x, b, f(b)), 0.14, 0.26, "steel_ox", caps=(True, True))
    n = 9
    for i in range(n):
        y = a + 0.18 + (b - a - 0.36) * i / (n - 1)
        P += bar(f"slat_{tag}{i}", (xs[0] + 0.22, y, f(y) + 0.13 + 0.055), (xs[1] - 0.22, y, f(y) + 0.13 + 0.055), 0.06, 0.12, "cedar_dark", caps=(True, True), chamfer=0.0)
    x = xd(d)
    lz = lambda y: f(y) + 0.105
    P += C.quads_part(f"light_g{tag}", [([(x - 0.05, WALK_Y - 0.8, lz(WALK_Y - 0.8)), (x + 0.05, WALK_Y - 0.8, lz(WALK_Y - 0.8)),
                                          (x + 0.05, WALK_Y + 0.8, lz(WALK_Y + 0.8)), (x - 0.05, WALK_Y + 0.8, lz(WALK_Y + 0.8))], (0, 0, -1))], "light_warm")
    P += bar(f"lightrail_g{tag}", (x, WALK_Y - 0.85, lz(WALK_Y - 0.85) + 0.045), (x, WALK_Y + 0.85, lz(WALK_Y + 0.85) + 0.045), 0.12, 0.08, "steel_ox", caps=(True, True), chamfer=0.0)
    return P


# ---- the pylon: the small stop's tower, 1.35 x, with the departure board under the letters ------------------------------
PY_Y, PY_D, PY_T, PY_TOP = (-11.55, -9.05), 2.3, 0.34, 8.40
PY_LED = (5.86, 8.02)                        # SKI over BUS, two rows of 1.08 m: red letters on the weathering steel itself
PY_FOOT = (0.95, 0.44, 0.30)                 # the stone foot: height, half depth, how far it stands out at the ends
PY_BOARD = (3.72, 5.52)                      # the live face: 2.26 x 1.80 m, lower edge over the roof line of a coach
PY_POST = 0.12


def pylon():
    P = []
    (ya, yb), p = PY_Y, PY_POST
    xm = xd(PY_D)
    xa, xb = xm - PY_T / 2, xm + PY_T / 2
    u0, u1 = ya + p - 0.005, yb - p + 0.005
    for tag, fx, out in (("f", xb, (1, 0, 0)), ("b", xa, (-1, 0, 0))):
        P += C.quads_part(f"tower_{tag}", [([(fx, u0, a), (fx, u1, a), (fx, u1, b), (fx, u0, b)], out)
                                          for a, b in ((SLAB + PY_FOOT[0], PY_BOARD[0]), (PY_BOARD[1], PY_TOP - 0.02))], "corten")
    for i, (u, v) in enumerate(((ya, ya + p), (yb - p, yb))):
        y = 0.5 * (u + v)
        P += bar(f"towerpost_{i}", (xm, y, SLAB + PY_FOOT[0]), (xm, y, PY_TOP - 0.015), PY_T + 0.07, p, "steel_ox", up=(0, 1, 0), chamfer=0.012)
    P += stone_base("py", (xm - PY_FOOT[1], ya - PY_FOOT[2]), (xm + PY_FOOT[1], yb + PY_FOOT[2]), h=PY_FOOT[0])
    P += box("towercap_0", (xa - 0.06, ya - 0.03, PY_TOP - 0.02), (xb + 0.06, yb + 0.03, PY_TOP + 0.05), "steel_ox")
    for i, z in enumerate((2.35, 3.60, 5.67, 8.16)):
        P += bar(f"towerrail_{i}", (xm, ya + p - 0.005, z), (xm, yb - p + 0.005, z), PY_T + 0.05, 0.06, "steel_ox", chamfer=0.0)
    zm = 0.5 * sum(PY_LED)                       # SKI over BUS, flat red letters 1.5 cm in front of the steel
    for tag, fx, s in (("f", xb, 1), ("b", xa, -1)):
        for word, za, zb in (("ski", zm, PY_LED[1]), ("bus", PY_LED[0], zm)):
            T, _size = glyphs(word.upper(), "letters", 0.86 * (u1 - u0), 0.76 * (zb - za))
            P += C.quads_part(f"ltr_{word}_{tag}", [([(fx + s * 0.015, 0.5 * (ya + yb) + s * u, 0.5 * (za + zb) + v) for u, v in t], (s, 0, 0)) for t in T], "led_red")
    z0, z1 = PY_BOARD                            # black only behind the digits
    P += box("ledcase_brd", (xa - 0.045, u0, z0), (xb + 0.045, u1, z1), "case_dark", drop=("-X", "+X"))
    return P


def live_faces():
    """Every face that shows the departure board: (name, corners lower left, lower right, upper right, upper left as read)."""
    F = []
    xm = xd(PY_D)
    u0, u1 = PY_Y[0] + PY_POST + 0.02, PY_Y[1] - PY_POST - 0.02
    z0, z1 = PY_BOARD[0] + 0.03, PY_BOARD[1] - 0.03
    for s in (1, -1):
        x = xm + s * (PY_T / 2 + 0.05)
        a, b = (u0, u1) if s > 0 else (u1, u0)          # +X face, seen from the street: +Y is right
        F.append((f"pylon{'fb'[s < 0]}", [(x, a, z0), (x, b, z0), (x, b, z1), (x, a, z1)]))
    rows = [("m", xd(7.6), 1.6, "Y", (2.42, 2.90), 1.10)]
    for k in range(1, BAYS):
        rows.append((str(k), xd(curb_d(k) - 2.45) - 1.25, 4.05 if k != 2 else 0.55, "X", (2.38, 2.80), 0.96))
    for tag, x, y, along, (za, zb), w in rows:
        for s in (1, -1):
            h = w / 2 - 0.02
            if along == "Y":
                a, b = (y - h, y + h) if s > 0 else (y + h, y - h)
                q = [(x + s * 0.045, a, za + .02), (x + s * 0.045, b, za + .02), (x + s * 0.045, b, zb - .02), (x + s * 0.045, a, zb - .02)]
            else:
                a, b = (x + h, x - h) if s > 0 else (x - h, x + h)
                q = [(a, y + s * 0.045, za + .02), (b, y + s * 0.045, za + .02), (b, y + s * 0.045, zb - .02), (a, y + s * 0.045, zb - .02)]
            F.append((f"{tag}{'fb'[s < 0]}", q))
    return F


PLATE_IN = 0.005             # the plate lies this far behind the live face, in the plane of the case's edges


def plate_faces():
    """The plates behind the live faces: the same middle, wider and higher by the margin up to the case."""
    out = []
    for n, q in live_faces():
        P = [Vector(p) for p in q]
        ex, ez = (P[1] - P[0]).normalized(), (P[3] - P[0]).normalized()
        a, b = (0.025, 0.03) if n.startswith("pylon") else (0.02, 0.02)
        back = ex.cross(ez) * PLATE_IN
        out.append((n, [tuple(p + ex * (a * i) + ez * (b * j) - back) for p, i, j in zip(P, (-1, 1, 1, -1), (-1, -1, 1, 1))]))
    return out


def board_plates():
    """The black plates of the board, each closes the front of its case. The clock, the colon and the seat are printed on them, the
    digits are tiles in front of them."""
    return [p for n, q in plate_faces() for p in C.quads_part(f"ledface_l_{n}", [(q, (Vector(q[1]) - Vector(q[0])).cross(Vector(q[3]) - Vector(q[0])).normalized()[:])], FACE)]


def painted(name, k, faces, mat):
    """Paint on the asphalt: only the top has the color of the paint. Its 5 cm sides have the color of the asphalt, else a driver sees a
    slab that lies on the road."""
    side = [f for f in faces if abs(f[1][2]) < 0.5]
    return C.quads_part(f"{name}_{k}", [f for f in faces if abs(f[1][2]) >= 0.5], mat) + C.quads_part(f"{name}_s{k}", side, "road_side")


def walk():
    """The red walk over the lanes: one strip, FLUSH over the asphalt, in pieces. A zebra is painted on the pieces in the bay lanes."""
    w0, w1 = WALK_Y - WALK_W / 2, WALK_Y + WALK_W / 2
    on = lambda y, p, q: p[1] + (q[1] - p[1]) * (y - p[0]) / (q[0] - p[0])
    q, r, s = PLAZA[11:14]
    P = []
    for k in range(BAYS):
        a, b = curb_d(k), curb_d(k + 1) - 3.0 if k < BAYS - 1 else LIFT_PAD[1][1]
        start = [(w0, on(w0, q, r)), r, (w1, on(w1, r, s))] if not k else [(w0, a), (w1, a)]
        ring = start + [(w1, b), (w0, b)]
        F = [([(xd(d), y, FLUSH) for y, d in ring], (0, 0, 1))]
        for (y, da), sy in ((start[-1], 1), (start[0], -1)):
            F.append(([(xd(da), y, 0.0), (xd(b), y, 0.0), (xd(b), y, FLUSH), (xd(da), y, FLUSH)], (0, sy, 0)))
        P += painted("pad_cross", k, F, "band_red")
        if k:
            c = curb_d(k)
            P += painted("pad_walk", k, [([(xd(c - 3.0), w0, FLUSH), (xd(c - 3.0), w1, FLUSH), (xd(c), w1, FLUSH), (xd(c), w0, FLUSH)], (0, 0, 1)),
                                         ([(xd(c - 3.0), w1, 0.0), (xd(c), w1, 0.0), (xd(c), w1, FLUSH), (xd(c - 3.0), w1, FLUSH)], (0, 1, 0))], "band_red")
    return P


NUM_SIZE = (1.35, 2.3)                       # a bay number on the asphalt, wide x long: stretched along the way, as road paint is
NUM_AT = (-3.4, 2.1)                         # its middle: y so far in that a parked coach (tail at -5.2) hides it, depth from the bay's curb = half the 4.2 m gap


def bay_numbers():
    """The numbers on the asphalt inside the bays, at the end where a coach drives in. A coach drives toward +y, and its driver reads
    them upright: the top of a digit points to +y, its right side to +x (the street)."""
    wide = max(glyphs(str(k + 1), "digits", 9.0, 1.0, bold=0.02)[1][0] for k in range(BAYS))      # the widest digit at 1 m height
    P = []
    for k in range(BAYS):
        T, _s = glyphs(str(k + 1), "digits", 9.0, 1.0, bold=0.02)
        T = [tuple((u * NUM_SIZE[0] / wide, v * NUM_SIZE[1]) for u, v in t) for t in T]
        at = lambda u, v, z: (xd(curb_d(k) + NUM_AT[1]) + u, NUM_AT[0] + v, z)
        F = [([at(*p, FLUSH) for p in t], (0, 0, 1)) for t in T]
        for a, b in rim(T):
            e, c = Vector((b[0] - a[0], b[1] - a[1])), next(p for t in T if a in t and b in t for p in t if p not in (a, b))
            n = Vector((e.y, -e.x))
            n = -n if n.dot(Vector((c[0] - a[0], c[1] - a[1]))) > 0 else n
            F.append(([at(*a, 0.0), at(*b, 0.0), at(*b, FLUSH), at(*a, FLUSH)], (n.x, n.y, 0)))
        P += painted("pad_num", k, F, "road_paint")
    return P


def stop_lines():
    """The white line across each bay lane where a coach stops, 0.3 x 3.1 m."""
    P, (y0, y1) = [], STOP_LINE
    for k in range(BAYS):
        a, b = xd(curb_d(k) + 0.12), xd(curb_d(k) + 3.2)
        ring = [(a, y0), (b, y0), (b, y1), (a, y1)] if a < b else [(b, y0), (a, y0), (a, y1), (b, y1)]
        F = [([(*p, FLUSH) for p in ring], (0, 0, 1))]
        for p, q in zip(ring, ring[1:] + ring[:1]):
            F.append(([(*p, 0.0), (*q, 0.0), (*q, FLUSH), (*p, FLUSH)], (q[1] - p[1], p[0] - q[0], 0)))
        P += painted("pad_stop", k, F, "road_paint")
    return P


def digit_fields(face):
    """The six digit tiles of a board, as (what, u, v, width, height) in parts of the face as read: four for the time, two for the
    free seats. The clock, the colon and the seat are printed on the plate."""
    if face.startswith("pylon"):
        w, h = 0.158, 0.37
        return [("clock", 0.10, 0.73, 0, 0.21), ("hour 10", 0.285, 0.73, w, h), ("hour 1", 0.455, 0.73, w, h), ("colon", 0.565, 0.73, 0.05, 0.22),
                ("minute 10", 0.675, 0.73, w, h), ("minute 1", 0.845, 0.73, w, h), ("seat", 0.455, 0.27, 0, 0.36),
                ("seats 10", 0.675, 0.27, w, h), ("seats 1", 0.845, 0.27, w, h)]
    w, h = 0.095, 0.58
    return [("clock", 0.075, 0.5, 0, 0.29), ("hour 10", 0.205, 0.5, w, h), ("hour 1", 0.31, 0.5, w, h), ("colon", 0.3715, 0.5, 0.022, 0.30),
            ("minute 10", 0.44, 0.5, w, h), ("minute 1", 0.545, 0.5, w, h), ("seat", 0.695, 0.5, 0, 0.42), ("seats 10", 0.82, 0.5, w, h),
            ("seats 1", 0.925, 0.5, w, h)]


def board_table():
    """The digit tiles in prefab meters (x, y up, z to the street): the field on the plate (center, width, height), and the place of
    the tile (at, yaw in degrees). A tile looks along its own +Z, its strokes lie 3 mm behind its origin."""
    T = []
    for name, q in live_faces():
        P = [Vector((-y, z, x)) for x, y, z in q]
        ex, ey = P[1] - P[0], P[3] - P[0]
        n = ey.cross(ex).normalized()                    # the prefab frame is left-handed
        for what, u, v, w, h in digit_fields(name):
            if w and what != "colon":
                c = P[0] + ex * u + ey * v - n * PLATE_IN
                T.append(dict(face=name, field=what, center=[round(t, 3) for t in c], width=round(ex.length * w, 3), height=round(ey.length * h, 3),
                              at=[round(t, 3) + 0.0 for t in c + n * (OVER + 0.003)], yaw=round(math.degrees(math.atan2(n.x, n.z))) % 360))
    return T


def planter(tag, x0, y0, x1, y1, zt=0.62, zb=0.50):
    """The small stop's corten box."""
    th, P = 0.05, []
    b0 = SLAB
    for i, (lo, hi, inner) in enumerate((((x0, y0, b0), (x1, y0 + th, zt), "+Y"), ((x0, y1 - th, b0), (x1, y1, zt), "-Y"),
                                         ((x0, y0 + th, b0), (x0 + th, y1 - th, zt), "+X"), ((x1 - th, y0 + th, b0), (x1, y1 - th, zt), "-X"))):
        P += K.box_part(f"planterwall_{tag}{i}", lo, hi, "corten", drop=("-Z",) + (("-Y", "+Y") if i > 1 else ()))
    P += C.quads_part(f"planterbed_{tag}", [([(x0 + th, y0 + th, zb), (x1 - th, y0 + th, zb), (x1 - th, y1 - th, zb), (x0 + th, y1 - th, zb)], (0, 0, 1))], "bed_rock")
    return P


def build_parts():
    P = slab("plaza", PLAZA_TOP, SLAB, open_=[(PLAZA[10], DROP_A), (DROP_A, DROP_B), (DROP_B, PLAZA[14])])
    z, (a, b), (p, q, r, s, t) = SLAB, (DROP_A, DROP_B), PLAZA[10:15]
    P += ramp("plaza", [[(*a, z), (*q, FLUSH), (*r, FLUSH)], [(*a, z), (*r, FLUSH), (*b, z)], [(*b, z), (*r, FLUSH), (*s, FLUSH)]], "band_red")
    P += ramp("flare", [[(*p, z), (*q, FLUSH), (*a, z)], [(*b, z), (*s, FLUSH), (*t, z)]], "pad_edge")
    P += C.quads_part("pad_ramp_foot", [([(xd(e[1]), e[0], 0.0), (xd(g[1]), g[0], 0.0), (xd(g[1]), g[0], ze), (xd(e[1]), e[0], zg)], (-(g[0] - e[0]), -(g[1] - e[1]), 0))
                                        for e, g, zg, ze in ((p, q, z, FLUSH), (q, r, FLUSH, FLUSH), (r, s, FLUSH, FLUSH), (s, t, FLUSH, z))], "pad_edge")
    w0, w1 = WALK_Y - WALK_W / 2, WALK_Y + WALK_W / 2
    # one color along the whole walk
    P += C.quads_part("pad_band_0", [([(xd(d), y, SLAB + OVER) for y, d in ((6.95, 0.27), (9.2, 0.27), (w1, 1.6), DROP_B, DROP_A, (w0, 2.4))], (0, 0, 1))], "band_red")
    y0, y1 = RAMP_Y
    at = lambda y: next(e0[1] + (e1[1] - e0[1]) * (y - e0[0]) / (e1[0] - e0[0]) for e0, e1 in zip(PLATFORM[5:], PLATFORM[6:]) if e0[0] <= y <= e1[0])
    for k in range(1, BAYS):
        c = curb_d(k)
        top = PLATFORM[:7] + [(y0, at(y0)), (y0, -3.0)]
        P += slab(f"p{k}", [(y, c + d) for y, d in top], SLAB, open_=[((y0, c + at(y0)), (y0, c - 3.0))])
        P += ramp(f"p{k}", [[(y0, c + at(y0), SLAB), (y1, c + at(y1), FLUSH), (y1, c - 3.0, FLUSH), (y0, c - 3.0, SLAB)]], "pad_edge")
        P += C.quads_part(f"pad_ramp_side{k}", [([(xd(da), y0, 0.0), (xd(db), y1, 0.0), (xd(db), y1, FLUSH), (xd(da), y0, SLAB)], (out, 0, 0))
                                                for da, db, out in ((c + at(y0), c + at(y1), -1), (c - 3.0, c - 3.0, 1))], "pad_edge")
    P += walk() + bay_numbers() + stop_lines()
    P += slab("lift", LIFT_PAD, LIFT_Z)
    P += C.quads_part("pad_band_1", [([(xd(d), y, LIFT_Z + OVER) for y, d in ((w0, 37.3), (w1, 37.3), (w1, 39.75), (w0, 39.75))], (0, 0, 1))], "band_red")
    # the dark warning strip along every curb where a coach opens its doors
    for k in range(BAYS):
        c = curb_d(k)
        a, b = xd(c - 0.36), xd(c - 0.72)
        P += C.quads_part(f"pad_warn_{k}", [([(a, -3.7, SLAB + OVER), (b, -3.7, SLAB + OVER), (b, 5.6, SLAB + OVER), (a, 5.6, SLAB + OVER)], (0, 0, 1))], "pad_warn")
    P += main_hall()
    for k in range(1, BAYS):
        P += platform_shed(k)
    for k in range(BAYS):
        P += bay_sign(k)
    for tag, d, z in (("a", 3.2, SLAB), ("b", 6.3, SLAB), ("c", 38.5, LIFT_Z)):
        P += gate(tag, d, z0=z)
    P += pylon() + board_plates()
    P += planter("0", xd(8.9), -12.6, xd(5.4), -8.4)
    P += planter("1", xd(2.0), 3.3, xd(0.9), 6.5, zt=0.55, zb=0.44)
    return P


#: vanilla and shipped props: (prop, guid, (y, d, z), turn in degrees, note). Placed on the prefab, never modeled here.
BENCH, BIN = "8df0703be09426948b5bc3262d86bc04", "41e3c9ba6e1d6b948a6b1bc3499a5397"
LAMP, STREET = "c987b53e24a01e744b4a00ee5b1f8a08", "6759a2660b0752d40bab880c0fc20f83"
BUSH = "f707ce3af416cb64ea63afcd977c197d"
UPLIGHT, DOWNLIGHT = "c64a43bf7cd87ff4088882a2b2044ec1", "9941294ce11529c42a120ac622d61cbd"
RACK, RACK_EMPTY = "CID:697285a4905f6972960bf5d91fe8307c", "CID:d1c6d5163d994ca395b4e92fcf8867b3"      # props of this mod
TREE, ROCK = "f7955fd41c1617847b4a4138acabcbcb", "3f3008bdf841128428290d4f3678baa7"


def sub_objects():
    R = [("GardenBenchRandom01", BENCH, (-4.4, 5.0, SLAB), 0, "waiting room, back to the street glass"),
         ("GardenBenchRandom01", BENCH, (-1.3, 5.0, SLAB), 0, "waiting room"),
         ("GardenBenchRandom01", BENCH, (4.4, 5.05, SLAB), 0, "under the hooks"),
         ("GardenBenchRandom01", BENCH, (-8.9, 9.85, SLAB), 0, "in front of the planter, toward bay 1"),
         ("TrashbinRandom01", BIN, (1.0, 9.8, SLAB), 0, "passage"),
         ("TrashbinRandom01", BIN, (-7.6, 4.8, SLAB), 0, "beside the pylon"),
         ("SkiDressSkiRack_Red", RACK, (7.4, 3.6, SLAB), 90, "shipped prop of the mod"),
         ("SkiDressSkiRackEmpty", RACK_EMPTY, (7.4, 5.7, SLAB), 90, "shipped prop of the mod"),
         ("LightpoleParkRandom01", LAMP, (-7.7, 3.6, SLAB), 0, "plaza"),
         ("LightpoleParkRandom01", LAMP, (3.05, 2.6, SLAB), 0, "plaza"),
         ("LightpoleParkRandom01", LAMP, (11.35, 4.75, SLAB), 0, "walk"),
         ("GroundLightShortRange01", UPLIGHT, (-10.95, 1.15, SLAB), 0, "warm light on the pylon"),
         ("GroundLightShortRange01", UPLIGHT, (-9.65, 1.15, SLAB), 0, "warm light on the pylon"),
         ("StreetlightSingle02", STREET, (-19.6, 10.0, 0.0), 90, "side lane in"),
         ("StreetlightSingle02", STREET, (-19.6, 28.0, 0.0), 90, "side lane in"),
         ("StreetlightSingle02", STREET, (19.6, 12.0, 0.0), -90, "side lane out"),
         ("StreetlightSingle02", STREET, (19.6, 30.0, 0.0), -90, "side lane out"),
         ("TreeWildRandom01", TREE, (-11.5, 6.4, 0.5), 0, "planter"), ("TreeWildRandom01", TREE, (-9.6, 7.9, 0.5), 0, "planter"),
         ("TreeWildRandom01", TREE, (18.3, 37.6, 0.0), 0, "back corner"), ("TreeWildRandom01", TREE, (-18.6, 39.0, 0.0), 0, "back corner"),
         ("GreenBushCity01", BUSH, (3.9, 1.45, 0.42), 20, "front planter"), ("GreenBushCity01", BUSH, (4.6, 1.4, 0.42), 130, "front planter"),
         ("GreenBushCity01", BUSH, (6.0, 1.5, 0.42), 250, "front planter"),
         ("RockRandom01", ROCK, (5.3, 1.45, 0.36), 0, "front planter"),
         ("RockRandom01", ROCK, (-10.4, 6.6, 0.5), 0, "planter"), ("RockRandom01", ROCK, (-8.9, 6.2, 0.5), 0, "planter"),
         ("RockRandom01", ROCK, (16.8, 38.6, 0.0), 0, "back corner"),
         ("GreenBushCity01", BUSH, (1.7, 38.7, 0.0), 40, "behind bay 4"), ("GreenBushCity01", BUSH, (3.1, 38.3, 0.0), 170, "behind bay 4"),
         ("GreenBushCity01", BUSH, (5.6, 38.8, 0.0), 290, "behind bay 4"), ("RockRandom01", ROCK, (4.4, 38.5, 0.0), 0, "behind bay 4"),
         ("RockRandom01", ROCK, (6.6, 38.2, 0.0), 0, "behind bay 4")]
    for k in range(1, BAYS):
        d = curb_d(k) - 2.45
        yb = (0.55, 2.0 + 2.05, 0.55)[k - 1]
        R.append(("GardenBenchRandom01", BENCH, (yb, d + 0.62, SLAB), 0, f"platform {k + 1}, in front of the cedar"))
        R.append(("TrashbinRandom01", BIN, (-2.3, d + 0.35, SLAB), 0, f"platform {k + 1}"))
    return R


#: areas of the prefab in (y, d). tools/make-bus-station-prefab.js adds the lanes, the lines and the arrows
GRASS = [[(-20, 36.4), (-17.6, 36.4), (-15.5, 38.6), (-14, 40), (-20, 40)], [(20, 35.4), (17.2, 35.6), (15.2, 37.4), (14.2, 40), (20, 40)],
         [(0.6, 40), (0.6, 38.2), (1.6, 37.45), (7.3, 37.45), (7.3, 40)]]            # no asphalt here, the city's own ground shows
STAND = [(-8.0, 2.2), (-8.0, 11.1), (-3.9, 11.6), (5.6, 11.6), (6.9, 11.3), (8.4, 10.3), (8.4, 2.2)]                  # where people wait: the plaza
STAND_BAY = [(-2.2, -2.7), (-3.7, -1.9), (-5.2, -1.15), (-5.1, -0.65), (-3.8, -0.35), (5.9, -0.35), (6.9, -0.65), (7.0, -2.7)]   # and a platform


def prefab_data(parts):
    """What the prefab needs from the model, in prefab meters (x left seen from the street, y up, z to the street) and yaw degrees."""
    r = lambda v: round(v + 0.0, 3) + 0.0
    at = lambda y, d, z: [r(-y), r(z), r(HALF - d)]
    obj = [dict(prop=p, ref=g, at=at(*q), yaw=(180 - t if p.startswith("GardenBench") else -t) % 360, note=n) for p, g, q, t, n in sub_objects()]
    for o, _k in parts:
        if o.name.startswith("light_"):          # a round vanilla ceiling lamp under each light strip: the strip glows, the lamp lights the floor
            c = sum((v.co for v in o.data.vertices), Vector()) / len(o.data.vertices)
            obj.append(dict(prop="RoofLight03", ref=DOWNLIGHT, at=[r(-c.y), r(c.z), r(c.x)], yaw=0, note=o.name))
    a, b, c = GRASS
    lot = [(-20, 0), a[0], a[1], a[2], a[3], *c, b[3], b[2], b[1], b[0], (20, 0)]
    ring = lambda pts, z: [at(y, d, z) for y, d in pts]
    return dict(lot=LOT, objects=obj, asphalt=ring(lot, 0.0),
                stand=[ring(STAND, SLAB)] + [ring([(y, curb_d(k) + d) for y, d in STAND_BAY], SLAB) for k in range(1, BAYS)],
                walk=[at(WALK_Y, d, 0.0) for d in [4.0] + [curb_d(k) - 1.5 for k in range(1, BAYS)] + [39.5]],
                spawn=[at(y, d, SLAB) for y, d in ((-3.0, 7.4), (1.4, 8.6), (4.4, 8.8))] + [at(2.4, curb_d(k) - 0.9, SLAB) for k in range(1, BAYS)],
                access=[at(y, d, 0.0) for y, d in ((-4.0, 0.4), (1.6, 0.4), (9.6, 0.6), (9.6, 39.6))] + [at(WALK_Y, curb_d(k) - 1.5, 0.0) for k in range(1, BAYS)],
                board=board_table())


DELETE1 = ("plate_", "hook", "clip_", "pull", "kick_", "snowfoot_", "snowrail_", "wallcap_", "pad_warn",
           "light_", "lightrail_", "pipe_", "skibind_", "skybar_", "block_", "towerrail_", "pfr_", "crossb_")
DELETE2 = DELETE1 + ("pfs_", "strut_", "screenhang_", "screencase_", "planterbed_", "gutter_", *(f"plinth{c}_{k}" for c in ("", "cap") for k in range(5)), "beamf_", "slat_", "arm_", "ledcase_", "rafter_", "blade_",
                     "ledface_n", "ledface_l_m", "ledface_l_1", "ledface_l_2", "ledface_l_3", "ltr_", "pad_num_", "pad_stop_", "skiwall_", "skyframe_", "pad_ramp_flare", "plank_1", "plank_2", "plank_3", "plank_e")


PROTECT = ("pad_top", "pad_stop", "pad_cross", "pad_walk", "pad_num")          # the reduction leaves flat ground marks alone, else their feet lift off


def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def lod_levels(obj, name, table):
    """LOD1 and LOD2. The reduction can press a thin part flat, so that two faces stand on the same corners. An importer that drops such
    a double leaves a hole and another triangle count than the manifest, so the second face gets corners of its own."""
    like = types.SimpleNamespace(budget=BUDGET, ground_prefixes=GROUND)
    goals, _plan = K.plan_lod_targets(obj, table, like, delete_lists=(DELETE1, DELETE2), protect_prefixes=PROTECT)
    lods, _infos = K.lod_chain(obj, name, goals, (DELETE1, DELETE2), PROTECT)
    for lod in lods:
        bm = bmesh.new()
        bm.from_mesh(lod.data)
        seen, twice = set(), []
        for f in bm.faces:
            k = frozenset(v.index for v in f.verts)
            twice += [f] if k in seen else []
            seen.add(k)
        if twice:
            bmesh.ops.split(bm, geom=twice)
            bm.to_mesh(lod.data)
        bm.free()
        K.check_base_mode(lod, table, "engine", GROUND)
        print(f"[station] {lod.name}: {len(twice)} doubled faces got their own corners")
    return lods


def solids(parts):
    """What a coach can touch, for the swept-path check: footprints as (name, z from, z to, [(y, d), ...])."""
    out = [["slab_plaza", 0.0, SLAB, PLAZA], ["slab_lift", 0.0, SLAB, LIFT_PAD]]
    out += [[f"slab_p{k}", 0.0, SLAB, [(y, curb_d(k) + d) for y, d in PLATFORM]] for k in range(1, BAYS)]
    for o, _k in parts:
        if o.name.startswith("pad_"):
            continue
        c = [v.co for v in o.data.vertices]
        x0, x1, y0, y1, z0, z1 = (g(p[i] for p in c) for i in range(3) for g in (min, max))
        out.append([o.name, z0, z1, [(y0, HALF - x1), (y1, HALF - x1), (y1, HALF - x0), (y0, HALF - x0)]])
    return [[n, round(a, 3), round(b, 3), [[round(y, 3), round(d, 3)] for y, d in q]] for n, a, b, q in out]


def join(parts, name):
    bpy.ops.object.select_all(action="DESELECT")
    for o, _k in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = parts[0][0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = o.data.name = name
    return o


def build(collect=None):
    """The parts, checked."""
    parts = build_parts()
    names = [o.name for o, _k in parts]
    if len(set(names)) != len(names) or any("." in n for n in names):
        raise RuntimeError("part names not unique")
    C.assert_lot_margin(parts, HALF, HALF)
    return parts


def main():
    ap = argparse.ArgumentParser(prog="ski_bus_station.py")
    ap.add_argument("--out", required=True)
    a = ap.parse_args(sys.argv[sys.argv.index("--") + 1:])
    out = os.path.abspath(a.out)
    if os.path.normcase(os.path.join("assets", "import")) in os.path.normcase(out):
        raise RuntimeError("previews only: --out must not be under assets/import")
    os.makedirs(out, exist_ok=True)
    welcome_sign.clear_scene()
    parts = build()
    by = {}
    for o, _k in parts:
        fam = o.name.split("_")[0]
        by[fam] = by.get(fam, 0) + tris(o)
    print("[station] tris by family:", dict(sorted(by.items(), key=lambda t: -t[1])))
    import cs2_fittings
    gl = cs2_fittings.audit_glass(types.SimpleNamespace(key="busstation", yaw_deg=90.0), parts, texpass="v1", pane_prefixes=("glass_",))
    print(f"[station] glass gate: {gl['panes']} panes, {len(gl['violations'])} structural, {len(gl['proud'])} proud trim")
    cs2_uv.set_density(parts, {})
    touch, data = solids(parts), prefab_data(parts)
    table = cs2_asset.tag_parts(parts)
    obj = join(parts, NAME)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=D.WELD_M)
    bpy.ops.object.mode_set(mode="OBJECT")
    cs2_asset.store_part_table(obj, table)
    cs2_asset.orient_for_net(obj)
    glass = cs2_submesh.split_submesh(obj, table, ("glass_",), "Gls")
    n0, ng = K.assert_budget(obj, BUDGET, 0), tris(glass)
    K.check_base_mode(obj, table, "engine", GROUND)
    lods = lod_levels(obj, NAME, table)
    t = [n0] + [tris(o) for o in lods]
    zs = [v.co for v in obj.data.vertices]
    rep = dict(name=NAME, lot_cells=LOT, tris=t, glass=ng, parts=len(table),
               bounds=[[round(f(c[i] for c in zs), 3) for i in range(3)] for f in (min, max)],
               solids=touch, vanilla_bus_station_02=[7712, 2524, 497], live_faces=[n for n, _q in live_faces()])
    json.dump(rep, open(os.path.join(out, f"{NAME}.report.json"), "w", encoding="utf-8", newline="\n"), indent=1)
    row = lambda v: json.dumps(v, ensure_ascii=False)
    with open(os.path.join(out, "ski_bus_station.data.json"), "w", encoding="utf-8", newline="\n") as f:      # one row per line. The repo holds a copy
        f.write("{\n" + ",\n".join(f" {row(k)}: " + ("[\n  " + ",\n  ".join(row(v) for v in x) + "\n ]" if x and isinstance(x, list) else row(x)) for k, x in data.items()) + "\n}\n")
    if t[1] > 0.5 * t[0] or t[2] > BUDGET.lod2_cap:
        raise RuntimeError(f"LOD chain over the rule: {t}")
    print(f"PASS ski_bus_station: LOD {t}, glass {ng}, bounds {rep['bounds']}")


if __name__ == "__main__":
    main()
