"""
ski_bus_station.py - the Ski Bus Station: four drive-through coach bays off the street, the big sister of the small Ski Bus
Stop (ski_bus_depot.py). PREVIEW STAGE: geometry, triangle budget and LOD chain. No bake, no FBX, no import.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/ski_bus_station.py -- \
            --out <scratch folder> [--blend]

What comes from where
---------------------
- How it works: the vanilla BusStation02. One-way lanes, bays at 90 degrees to the side lanes, one stop marker per bay, a
  platform at the right side of every bay. The lanes, the bay stops and the asphalt are sub-nets and areas, not mesh.
- How it looks: the small stop. Its bars, hooks, materials, roof slope, cedar boards, LED pylon and corten boxes are imported
  from ski_bus_depot.py and are not copied, so a change of the family's palette reaches both.
- Its own signature: four sheds with one slope in a row (the small stop, repeated), and three steel gates on one straight walk
  from the street, past the noses of the coaches, to the lift side.

Frame: the small stop's authoring frame. +X = the street, Y along the street (+Y = right, seen from the street), Z up, the lot
center is the origin. `d` = depth from the lot's front edge = HALF - x. The mesh world is (y, -x, z).
All plan numbers of the bays come from the swept-path run (--plan of ski_bus_station_sweep.cjs).
"""
import argparse
import json
import math
import os
import random
import sys
import types

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import ski_bus_depot as D        # noqa: E402  (the small stop: materials, bars, hooks)
import cs2_asset                 # noqa: E402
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
BUS_Y = 2.0                                  # the coach's middle in every bay
CURB_OFF = 2.55 / 2 + 0.10                   # bay center line to curb face
SLAB = 0.15                                  # platform height over the lanes
WALK_Y, WALK_W = 9.6, 2.0                    # the walk past the coach noses

PLAZA = [(-12.0, 0.25), (-12.9, 1.5), (-13.4, 4.0), (-13.8, 6.5), (-13.6, 8.5), (-12.7, 10.0), (-11.0, 10.9), (-8.4, 11.45),
         (-3.9, 12.025), (5.7, 12.025), (7.0, 11.7), (8.2, 11.1), (9.6, 10.0), (10.9, 8.7), (11.9, 7.0), (12.3, 5.0),
         (11.8, 2.5), (10.6, 0.9), (9.6, 0.25)]                                    # (y, d)
#: a platform, relative to its curb line: (y, d - curb)
PLATFORM = [(-2.2, -3.0), (-3.8, -2.1), (-5.7, -1.2), (-5.5, -0.5), (-3.9, 0.0), (5.9, 0.0), (7.0, -0.35), (8.5, -1.2),
            (9.8, -2.2), (10.7, -3.0)]
#: kept free for a city bus stop that can come later: (y, d) of its curb in front of the lot, and of a covered way to the hall
CITY_CURB = ((-9.6, -3.0), (2.8, 0.0))
CITY_WAY = ((0.5, 0.0), (2.7, 3.4))
LIFT_PAD = [(7.9, 39.75), (7.9, 37.3), (11.6, 37.3), (11.6, 39.75)]                   # the walk's landing at the back edge

# ---- family numbers ----------------------------------------------------------------------------------------------
SLOPE = D.SLOPE                              # one roof slope for the small stop and all sheds here
CEIL_UP, ROOF_UP = 0.24, 0.30                # ceiling and roof top over the beam line
BUDGET = Budget(7700, 7900, 2500, 490, 500)  # the vanilla BusStation02: 7,712 / 2,524 / 497
GROUND = ("pad_", "planterwall_")

LOCAL_MATS = {
    "pad_edge": K.BldgMat("Concrete034", (1.1, 0.55), (0.80, 0.79, 0.76), proj="inplane"),
    "pad_warn": K.BldgMat("Concrete034", (1.1, 0.55), (0.40, 0.39, 0.375), proj="inplane"),
    "pull_steel": K.BldgMat("Metal032", (1.5, 1.5), (0.62, 0.62, 0.61), smooth=0.6, metal=0.7),
    "light_warm": K.BldgMat(None, None, (1.0, 0.86, 0.66), smooth=0.5),
}
K.BLDG_MATERIALS.update(LOCAL_MATS)
tp = D.texpass_config("v1")
K.BLDG_MATERIALS.update(tp["mats"])          # the look the small stop ships with

LIVE = "live_board"                          # the departure board: its own mesh and material (sub-mesh "Brd")
FACE = "led_face"                            # painted band faces (SKI BUS, bay numbers): the small stop's band method


def xd(d):
    return HALF - d


def curb_d(k):
    return BAY1_D + PITCH * k - CURB_OFF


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


def slab(name, pts, z1, mat="pad_concrete", rim=0.30):
    """A platform: a walking face, a pale curb rim around it and the drop to the lane. pts = (y, d), convex."""
    P = [Vector((xd(d), y)) for y, d in pts]
    if sum(a.x * b.y - b.x * a.y for a, b in zip(P, P[1:] + P[:1])) < 0:
        P.reverse()
    n = len(P)
    inner = []
    for i in range(n):
        a, b, c = P[i - 1], P[i], P[(i + 1) % n]
        e0, e1 = (b - a).normalized(), (c - b).normalized()
        n0, n1 = Vector((-e0.y, e0.x)), Vector((-e1.y, e1.x))
        m = (n0 + n1).normalized()
        inner.append(b + m * (rim / max(m.dot(n0), 0.4)))

    def top(bm):
        C.face(bm, [(p.x, p.y, z1) for p in inner], (0, 0, 1))

    def edge(bm):
        for i in range(n):
            j = (i + 1) % n
            C.face(bm, [(P[i].x, P[i].y, z1), (P[j].x, P[j].y, z1), (inner[j].x, inner[j].y, z1),
                        (inner[i].x, inner[i].y, z1)], (0, 0, 1))
            e = P[j] - P[i]
            C.face(bm, [(P[i].x, P[i].y, 0.0), (P[j].x, P[j].y, 0.0), (P[j].x, P[j].y, z1), (P[i].x, P[i].y, z1)],
                   (e.y, -e.x, 0))
    return C.new_part(f"pad_top_{name}", top, mat) + C.new_part(f"pad_edge_{name}", edge, "pad_edge")


def post(tag, x, y, z1, s=0.18, z0=SLAB, plate=0.36):
    P = bar(f"post_{tag}", (x, y, z0 + 0.015), (x, y, z1), s, s, "steel_ox", up=(1, 0, 0), caps=(False, True))
    h = plate / 2
    return P + box(f"plate_{tag}", (x - h, y - h, z0), (x + h, y + h, z0 + 0.022), "steel_ox", drop=("-Z",))


def shed(tag, y0, y1, d_hi, d_lo, line, rafters, rd=0.20, rw=0.09):
    """One mono-pitch roof as on the small stop: exposed rafters, cedar ceiling, corrugated sheets, a steel edge, a gutter and
    a snow stop on the low side. line(x) = beam top."""
    P = []
    xh, xl = xd(d_hi), xd(d_lo)
    s = 1.0 if xh > xl else -1.0
    for i, y in enumerate(rafters):
        a, b = xl + s * 0.04, xh - s * 0.02
        P += bar(f"rafter_{tag}{i}", (a, y, line(a) + rd / 2), (b, y, line(b) + rd / 2), rw, rd, "steel_ox", caps=(True, True),
                 chamfer=0.0)
    zc, zt = CEIL_UP - 0.20 + rd, ROOF_UP - 0.20 + rd + 0.02
    pt = lambda x, y, up: (x, y, line(x) + up)
    P += C.quads_part(f"ceil_{tag}", [([pt(xl, y0, zc), pt(xh, y0, zc), pt(xh, y1, zc), pt(xl, y1, zc)], (0, 0, -1))], "cedar_ceil")
    P += C.quads_part(f"roof_{tag}", [([pt(xl, y0, zt), pt(xh, y0, zt), pt(xh, y1, zt), pt(xl, y1, zt)], (0, 0, 1))], "roof_metal")
    # the edge is a real fascia, 0.20 m deep, 1.5 cm proud, with a drip lip under the sheet
    fz = zt - 0.20
    q = []
    for y, out in ((y0, -1), (y1, 1)):
        q.append(([pt(xl, y, fz), pt(xh, y, fz), pt(xh, y, zt + 0.015), pt(xl, y, zt + 0.015)], (0, out, 0)))
    for x, out in ((xl, -s), (xh, s)):
        q.append(([pt(x, y0, fz), pt(x, y1, fz), pt(x, y1, zt + 0.015), pt(x, y0, zt + 0.015)], (out, 0, 0)))
    P += C.quads_part(f"roofedge_{tag}", q, "steel_ox")
    # snow stop: a double rail 0.45 m up from the low edge on short feet; gutter below the edge
    xs = xl + s * 0.45
    zs = line(xs) + zt
    for j, up in enumerate((0.10, 0.19)):
        P += bar(f"snowrail_{tag}{j}", (xs, y0 + 0.25, zs + up), (xs, y1 - 0.25, zs + up), 0.035, 0.035, "steel_ox", chamfer=0.0)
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


def cedar_wall(tag, x, ya, yb, z0, boards, hooks, seed):
    """The small stop's board wall: closed boards with real gaps, a steel cap. hooks = +1 / -1 (the side) or 0."""
    rng = random.Random(seed)
    P, z, t = [], z0, D.BOARD_T / 2
    for n in range(boards):
        P += C.quads_part(f"plank_{tag}_{n}", [
            ([(x + t, ya, z), (x + t, yb, z), (x + t, yb, z + D.BOARD_H), (x + t, ya, z + D.BOARD_H)], (1, 0, 0)),
            ([(x - t, ya, z), (x - t, yb, z), (x - t, yb, z + D.BOARD_H), (x - t, ya, z + D.BOARD_H)], (-1, 0, 0)),
            ([(x - t, ya, z + D.BOARD_H), (x + t, ya, z + D.BOARD_H), (x + t, yb, z + D.BOARD_H), (x - t, yb, z + D.BOARD_H)], (0, 0, 1)),
            ([(x - t, ya, z), (x + t, ya, z), (x + t, yb, z), (x - t, yb, z)], (0, 0, -1))], "cedar")
        z += D.BOARD_H + rng.choice((0.003, 0.004, 0.008, 0.012))
    P += bar(f"wallcap_{tag}", (x, ya, z + 0.015), (x, yb, z + 0.015), 0.07, 0.05, "steel_ox", chamfer=0.0)
    if hooks:
        n = 100 * seed
        for zh, off in ((z0 + 1.36, 0.0), (z0 + 0.88, 0.24)):
            y = ya + 0.42 + off
            while y < yb - 0.3:
                h = D.hook_parts(n, 0.0, 0.0, zh, closed=True)
                m = Matrix.Translation((x + hooks * t, y, 0.0))
                P += placed(h, m @ Matrix.Rotation(math.pi, 4, "Z") if hooks < 0 else m)
                n += 1
                y += 0.52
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
    P += shed("m", -6.7, 6.7, 3.4, 11.65, line, raf, rd=0.24, rw=0.10)
    zg = line(xd(11.65)) + 0.26
    for i, y in ((0, Y[0]), (1, Y[4])):
        P += downpipe(f"m{i}", xp, y, xd(11.65) - 0.06, zg, -1)
    h = 0.10
    zt = 2.95
    # waiting room: two glass bays to the street, one to the platform, the doors, a cedar end wall with a glass strip over it
    P += glazing("s0", "X", xs, Y[0] + h, Y[1] - h, SLAB + 0.25, zt + 0.35, 1, 2)
    P += glazing("s1", "X", xs, Y[1] + h, Y[2] - h, SLAB + 0.25, zt + 0.35, 1, 2)
    for i, (a, b) in enumerate(((Y[0], Y[1]), (Y[1], Y[2]))):
        P += box(f"plinth_{i}", (xs - 0.09, a + h, SLAB), (xs + 0.09, b - h, SLAB + 0.25), "corten", drop=("-Z",))
    P += glazing("p0", "X", xp, Y[0] + h, Y[1] - h, SLAB + 0.25, 2.80, 1, 2)
    P += box("plinth_2", (xp - 0.09, Y[0] + h, SLAB), (xp + 0.09, Y[1] - h, SLAB + 0.25), "corten", drop=("-Z",))
    P += glazing("p1", "X", xp, Y[1] + h, -1.95, SLAB + 0.03, 2.80, 1, 1)
    P += door("d", xp, -1.93, -0.17 + 0.0, 2.45)
    P += bar("pfr_door", (xp, -1.95, 2.49), (xp, Y[2] - h, 2.49), 0.08, 0.08, "steel_ox", chamfer=0.0)
    P += glazing("p2", "X", xp, -0.15, Y[2] - h, SLAB + 0.03, 2.45, 1, 1)
    P += glazing("i0", "Y", Y[2], xp + 0.1, xs - 0.1, SLAB + 0.10, 2.80, 1, 3)
    # end wall of the room, toward the pylon: cedar on both faces. Built in x = const, turned by 90 degrees
    turn = Matrix.Translation((0, Y[0], 0)) @ Matrix.Rotation(math.radians(-90), 4, "Z")
    P += placed(cedar_wall("e", 0.0, xp + h, xs - h, SLAB + 0.10, 12, 0, 5), turn)
    # the hook bay: cedar to the street, hooks to the platform side
    P += cedar_wall("h", xs, Y[3] + h, Y[4] - h, SLAB + 0.10, 11, -1, 7)
    P += glazing("e1", "Y", Y[4], xp + 1.9, xs - 0.1, SLAB + 0.25, 2.60, 1, 2)
    # hanging screen over the passage, both ways
    P += screen("m", xd(7.6), 1.6, line, along="Y")
    # light strips in the ceiling, between rafters (never three at one spacing)
    for i, (d, y) in enumerate(((6.2, -4.2), (6.2, -1.4), (6.2, 4.2), (10.5, -4.2), (10.5, 1.4), (10.5, 5.6))):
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


def bay_sign(k):
    """The bay number: a corten blade on a steel post at the coach's nose, number faces toward the walk and the platform."""
    y, d = (7.55, curb_d(k) - 1.95) if k else (7.75, 10.9)
    x = xd(d)
    P = post(f"n{k}", x, y, 3.32, s=0.10, plate=0.26)
    P += box(f"blade_{k}", (x - 0.30, y - 0.045, 2.50), (x + 0.30, y + 0.045, 3.25), "corten")
    for tag, sy in (("f", 1), ("b", -1)):
        q = [(x - 0.25, y + sy * 0.055, 2.57), (x + 0.25, y + sy * 0.055, 2.57), (x + 0.25, y + sy * 0.055, 3.18), (x - 0.25, y + sy * 0.055, 3.18)]
        P += C.quads_part(f"ledface_n{k}{tag}", [(q, (0, sy, 0))], FACE)
    return P


def gate(tag, d, w=2.5, h=2.95, deep=1.5):
    """A portal on the walk: two steel frames with the roof's slope and cedar slats across them. The high end points to the
    coaches. The slats lie on the frames, so the portal is a small piece of the sheds' roof without its sheets."""
    P = []
    f = lambda y: h + 0.13 - (y - WALK_Y) * SLOPE
    a, b = WALK_Y - w / 2 - 0.60, WALK_Y + w / 2 + 0.40
    xs = (xd(d) + deep / 2, xd(d) - deep / 2)
    for j, x in enumerate(xs):
        for i, s in enumerate((-1, 1)):
            P += post(f"g{tag}{j}{i}", x, WALK_Y + s * w / 2, h - s * SLOPE * w / 2 + 0.01, s=0.16, plate=0.34)
        P += bar(f"gatebeam_{tag}{j}", (x, a, f(a)), (x, b, f(b)), 0.14, 0.26, "steel_ox", caps=(True, True))
    n = 9
    for i in range(n):
        y = a + 0.18 + (b - a - 0.36) * i / (n - 1)
        P += bar(f"slat_{tag}{i}", (xs[0] + 0.22, y, f(y) + 0.13 + 0.055), (xs[1] - 0.22, y, f(y) + 0.13 + 0.055), 0.06, 0.12, "cedar", caps=(True, True), chamfer=0.0)
    x = xd(d)
    lz = lambda y: f(y) + 0.105
    P += C.quads_part(f"light_g{tag}", [([(x - 0.05, WALK_Y - 0.8, lz(WALK_Y - 0.8)), (x + 0.05, WALK_Y - 0.8, lz(WALK_Y - 0.8)),
                                          (x + 0.05, WALK_Y + 0.8, lz(WALK_Y + 0.8)), (x - 0.05, WALK_Y + 0.8, lz(WALK_Y + 0.8))], (0, 0, -1))], "light_warm")
    P += bar(f"lightrail_g{tag}", (x, WALK_Y - 0.85, lz(WALK_Y - 0.85) + 0.045), (x, WALK_Y + 0.85, lz(WALK_Y + 0.85) + 0.045), 0.12, 0.08, "steel_ox", caps=(True, True), chamfer=0.0)
    return P


# ---- the pylon: the small stop's tower, 1.35 x, with the departure board under the letters ------------------------------
PY_Y, PY_D, PY_T, PY_TOP = (-11.55, -9.05), 2.3, 0.34, 8.40
PY_LED = (5.86, 8.02)                        # SKI over BUS, two rows of 1.08 m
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
                                          for a, b in ((SLAB, PY_BOARD[0]), (PY_BOARD[1], PY_LED[0]), (PY_LED[1], PY_TOP - 0.02))], "corten")
    for i, (u, v) in enumerate(((ya, ya + p), (yb - p, yb))):
        y = 0.5 * (u + v)
        P += bar(f"towerpost_{i}", (xm, y, SLAB + 0.017), (xm, y, PY_TOP - 0.015), PY_T + 0.07, p, "steel_ox", up=(0, 1, 0), chamfer=0.012)
        P += box(f"towerplate_{i}", (xm - 0.34, y - 0.2, SLAB), (xm + 0.34, y + 0.2, SLAB + 0.025), "steel_ox", drop=("-Z",))
    P += box("towercap_0", (xa - 0.06, ya - 0.03, PY_TOP - 0.02), (xb + 0.06, yb + 0.03, PY_TOP + 0.05), "steel_ox")
    for i, z in enumerate((1.95, 3.60, 5.67, 8.16)):
        P += bar(f"towerrail_{i}", (xm, ya + p - 0.005, z), (xm, yb - p + 0.005, z), PY_T + 0.05, 0.06, "steel_ox", chamfer=0.0)
    for nm, (z0, z1) in (("led", PY_LED), ("brd", PY_BOARD)):
        P += box(f"ledcase_{nm}", (xa - 0.045, u0, z0), (xb + 0.045, u1, z1), "case_dark", drop=("-X", "+X"))
    zm = 0.5 * sum(PY_LED)
    for tag, fx, out in (("f", xb + 0.045, (1, 0, 0)), ("b", xa - 0.045, (-1, 0, 0))):
        for w, a, b in (("ski", zm, PY_LED[1]), ("bus", PY_LED[0], zm)):
            P += C.quads_part(f"ledface_{w}_{tag}", [([(fx, u0, a), (fx, u1, a), (fx, u1, b), (fx, u0, b)], out)], FACE)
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


def digit_fields(face):
    """The six digit tiles of a board, as (what, u, v, width, height) in parts of the face as read: four for the time, two for the
    free seats. The clock, the colon and the seat are printed on the plate."""
    if face.startswith("pylon"):
        w, h = 0.158, 0.37
        return [("clock", 0.10, 0.73, 0, 0.21), ("hour 10", 0.285, 0.73, w, h), ("hour 1", 0.455, 0.73, w, h), ("colon", 0.565, 0.73, 0.05, 0.22),
                ("minute 10", 0.675, 0.73, w, h), ("minute 1", 0.845, 0.73, w, h), ("seat", 0.455, 0.27, 0, 0.36),
                ("seats 10", 0.675, 0.27, w, h), ("seats 1", 0.845, 0.27, w, h)]
    w, h = 0.095, 0.58
    return [("clock", 0.085, 0.5, 0, 0.36), ("hour 10", 0.205, 0.5, w, h), ("hour 1", 0.31, 0.5, w, h), ("colon", 0.375, 0.5, 0.03, 0.34),
            ("minute 10", 0.44, 0.5, w, h), ("minute 1", 0.545, 0.5, w, h), ("seat", 0.70, 0.5, 0, 0.46), ("seats 10", 0.82, 0.5, w, h),
            ("seats 1", 0.925, 0.5, w, h)]


def board_table():
    """The digit tiles in prefab meters (x, y up, z to the street): center, width, height."""
    T = []
    for name, q in live_faces():
        P = [Vector((-y, z, x)) for x, y, z in q]
        ex, ey = P[1] - P[0], P[3] - P[0]
        for what, u, v, w, h in digit_fields(name):
            if w and what != "colon":
                c = P[0] + ex * u + ey * v
                T.append(dict(face=name, field=what, center=[round(t, 3) for t in c], width=round(ex.length * w, 3), height=round(ey.length * h, 3)))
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
    P = slab("plaza", PLAZA, SLAB)
    for k in range(1, BAYS):
        P += slab(f"p{k}", [(y, curb_d(k) + d) for y, d in PLATFORM], SLAB)
    P += slab("lift", LIFT_PAD, SLAB)
    # the dark warning strip along every curb where a coach opens its doors
    for k in range(BAYS):
        c = curb_d(k)
        a, b = xd(c - 0.36), xd(c - 0.72)
        P += C.quads_part(f"pad_warn_{k}", [([(a, -3.7, SLAB + 0.006), (b, -3.7, SLAB + 0.006), (b, 5.6, SLAB + 0.006), (a, 5.6, SLAB + 0.006)], (0, 0, 1))], "pad_warn")
    P += main_hall()
    for k in range(1, BAYS):
        P += platform_shed(k)
    for k in range(BAYS):
        P += bay_sign(k)
    for tag, d in (("a", 3.4), ("b", 8.2), ("c", 38.5)):
        P += gate(tag, d)
    P += pylon()
    P += planter("0", xd(8.9), -12.6, xd(5.4), -8.4)
    P += planter("1", xd(2.0), 3.3, xd(0.9), 6.5, zt=0.55, zb=0.44)
    return P


#: vanilla and shipped props: (prop, guid, (y, d, z), turn in degrees, note). Placed on the prefab, never modeled here.
BENCH, BIN = "8df0703be09426948b5bc3262d86bc04", "41e3c9ba6e1d6b948a6b1bc3499a5397"
LAMP, STREET = "c987b53e24a01e744b4a00ee5b1f8a08", "6759a2660b0752d40bab880c0fc20f83"
BUSH = "f707ce3af416cb64ea63afcd977c197d"
TREE, ROCK = "f7955fd41c1617847b4a4138acabcbcb", "3f3008bdf841128428290d4f3678baa7"


def sub_objects():
    R = [("GardenBenchRandom01", BENCH, (-4.4, 5.0, SLAB), 0, "waiting room, back to the street glass"),
         ("GardenBenchRandom01", BENCH, (-1.3, 5.0, SLAB), 0, "waiting room"),
         ("GardenBenchRandom01", BENCH, (4.4, 5.05, SLAB), 0, "under the hooks"),
         ("GardenBenchRandom01", BENCH, (-8.9, 9.85, SLAB), 0, "in front of the planter, toward bay 1"),
         ("TrashbinRandom01", BIN, (1.0, 9.8, SLAB), 0, "passage"),
         ("TrashbinRandom01", BIN, (-7.6, 4.8, SLAB), 0, "beside the pylon"),
         ("SkiDressSkiRackEmpty", "ours", (7.4, 3.6, SLAB), 90, "shipped prop of the mod"),
         ("SkiDressSkiRackEmpty", "ours", (7.4, 5.7, SLAB), 90, "shipped prop of the mod"),
         ("LightpoleParkRandom01", LAMP, (-7.7, 3.6, SLAB), 0, "plaza"),
         ("LightpoleParkRandom01", LAMP, (7.6, 1.2, SLAB), 0, "plaza"),
         ("LightpoleParkRandom01", LAMP, (11.0, 6.0, SLAB), 0, "walk"),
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
         ("RockRandom01", ROCK, (16.8, 38.6, 0.0), 0, "back corner")]
    for k in range(1, BAYS):
        d = curb_d(k) - 2.45
        yb = (0.55, 2.0 + 2.05, 0.55)[k - 1]
        R.append(("GardenBenchRandom01", BENCH, (yb, d + 0.62, SLAB), 0, f"platform {k + 1}, in front of the cedar"))
        R.append(("TrashbinRandom01", BIN, (-2.3, d + 0.35, SLAB), 0, f"platform {k + 1}"))
    return R


DELETE1 = ("plate_", "towerplate_", "hook", "clip_", "pull", "kick_", "snowfoot_", "snowrail_", "screenhang_", "wallcap_", "pad_warn",
           "light_", "lightrail_", "pipe_", "towerrail_", "pfr_", "crossb_")
DELETE2 = DELETE1 + ("pfs_", "strut_", "screencase_", "planterbed_", "gutter_", "plinth_", "beamf_", "slat_", "arm_", "ledcase_", "rafter_", "blade_",
                     "ledface_n", "plank_1", "plank_2", "plank_3", "plank_e")


def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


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
    """Parts -> checks -> one mesh in the oriented frame, its glass, its live faces."""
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
    touch = solids(parts)
    table = cs2_asset.tag_parts(parts)
    obj = join(parts, NAME)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=D.WELD_M)
    bpy.ops.object.mode_set(mode="OBJECT")
    cs2_asset.store_part_table(obj, table)
    cs2_asset.orient_for_net(obj)
    glass = cs2_submesh.split_submesh(obj, table, ("glass_",), "Gls")
    n0, ng, nb = K.assert_budget(obj, BUDGET, 0), tris(glass), 2 * len(live_faces())
    (t1, t2), plan = K.plan_lod_targets(obj, table, types.SimpleNamespace(budget=BUDGET, ground_prefixes=GROUND),
                                        delete_lists=(DELETE1, DELETE2), protect_prefixes=("pad_top",))
    lods, _i = K.lod_chain(obj, NAME, (t1, t2), (DELETE1, DELETE2), ("pad_top",))
    t = [n0] + [tris(o) for o in lods]
    zs = [v.co for v in obj.data.vertices]
    rep = dict(name=NAME, lot_cells=LOT, tris=t, glass=ng, live_board=nb, parts=len(table),
               bounds=[[round(f(c[i] for c in zs), 3) for i in range(3)] for f in (min, max)],
               solids=touch, vanilla_bus_station_02=[7712, 2524, 497], live_faces=[n for n, _q in live_faces()], board_digits=board_table(),
               sub_objects=[dict(prop=p, guid=g, y=q[0], d=q[1], z=q[2], turn=r, note=n) for p, g, q, r, n in sub_objects()])
    json.dump(rep, open(os.path.join(out, f"{NAME}.report.json"), "w", encoding="utf-8", newline="\n"), indent=1)
    if t[1] > 0.5 * t[0] or t[2] > BUDGET.lod2_cap:
        raise RuntimeError(f"LOD chain over the rule: {t}")
    print(f"PASS ski_bus_station: LOD {t}, glass {ng}, live board {nb}, bounds {rep['bounds']}")


if __name__ == "__main__":
    main()
