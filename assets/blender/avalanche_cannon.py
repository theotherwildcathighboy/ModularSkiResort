"""
avalanche_cannon.py - SkiAvalancheCannon, the remote avalanche exploder: pipe, leg, foundations and gas shelter.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/avalanche_cannon.py -- --out <folder>

WHAT. A 0.90 m steel pipe is bolted to an uphill thrust block, runs out over the slope and bends down, so that its mouth points
at the snow. A tube leg with a pinned saddle carries the bend. A gas shelter stands beside the block, with a landing, a ladder,
two gas bottles and a mast with a solar panel. An orange protective hose brings the gas to the igniter box.

AXES. +X = downhill = the front of the prefab (game +Z). z 0 = the terrain at the front edge of the 1 x 1 lot (x = 4 m): there the
placement tool samples the height of a building. The ground line of a slope s is z = (4 - x) tan s. DESIGN_DEG is the line the
heights are drawn for. Between 20 and 42 degrees nothing floats and the pipe stays free (slope_report).

BASE. Plinth mode, as the summit lodge: own foundations down to z FOOT_Z, no vertex near z 0, so the engine draws no skirt.
The RenderPrefab needs BaseProperties { m_BaseType: null, m_UseMinBounds: false }.

COLOR. Slot 1 = pipe, leg, straps (gray). Slot 2 = safety bands, hose, handrail (orange). Slot 3 = shelter walls (dark green).
Concrete, galvanized steel, door, sign, bottles and solar panel are fixed.

MUZZLE. muzzle() gives the center and the direction of the mouth. The manifest holds both in game coordinates.
"""

import argparse
import json
import math
import os
import sys

import bpy
import bmesh
import mathutils
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset        # noqa: E402
import cs2_compose      # noqa: E402
import cs2_liftdress    # noqa: E402
import cs2_validate     # noqa: E402
import cs2_weather      # noqa: E402
import lift_tower       # noqa: E402
import snow_props as SP  # noqa: E402
from carrier_split import manifest_args  # noqa: E402

V = mathutils.Vector
NAME = "SkiAvalancheCannon"
ATLAS = 2048
CAP = 4000
DESIGN_DEG = 35.0
LOT_EDGE = 4.0
FOOT_Z = -1.60

# ---- the pipe ---------------------------------------------------------------------------------------------------------
SEG = 24
R = 0.45                      # outer radius
R_IN = 0.395                  # bore
BASE = (0.30, 3.20)           # (x, z) of the axis on the thrust block
RISE = math.radians(12.0)     # the straight part rises downhill
AIM = math.radians(-65.0)     # the mouth, below the horizon
L1, BEND_R, L3 = 3.70, 0.95, 1.25
N_BEND = 6
ARC = BEND_R * (RISE - AIM)
S_END = L1 + ARC + L3
S_FLANGE = 1.86               # bolted joint of the two pipe modules
S_STRUT, S_SADDLE = 1.36, 3.25
BAND = (L1 + ARC + 0.05, S_END - 0.30)  # orange section above the mouth

# ---- foundations and shelter -------------------------------------------------------------------------------------------
BLOCK_TOP, LEDGE_Z, LEDGE_X = 3.95, 1.15, 1.15
LEG_X = BASE[0] + S_SADDLE * math.cos(RISE)
LEG_R, LEG_PAD_Z, LEG_TOP = 0.24, 0.75, 2.80
PAD_Z = 3.06                  # top of the shelter pad = floor
PX0, PX1, PY0, PY1 = -0.68, 1.02, -3.52, -1.28
CX0, CX1, CY0, CY1 = -0.55, 0.92, -3.32, -1.38
WALL_F, WALL_B = 4.84, 4.64   # wall top at the front and at the back
DOOR = (-2.32, -1.52, 3.20, 4.62)
LAND_X = 1.72
MAST = (-0.42, -3.42)

#: recolor defaults of the prefab, sRGB as the game reads them. The orange is lighter than the house's 0.85 / 0.25 / 0.10 on
#: purpose: it has to show on snow from the city view.
TINT = {"R": (0.50, 0.53, 0.54), "G": (1.0, 0.42, 0.10), "B": (0.0625, 0.3125, 0.25)}
LOD_DELETE = (("Bolt", "Hinge", "Handle", "Lug", "Yagi", "BraceMast"),
              ("Bolt", "Hinge", "Handle", "Lug", "Yagi", "BraceMast", "Gusset", "Rung", "StepIron", "MidRail", "Whip", "Rack",
               "Plate", "Pin", "FootPlate", "Bracket", "Bottle", "Strap", "BaseRail", "DoorFrame", "Gland", "LidIgn", "SolarArm",
               "MastBox", "RailPost", "TopRailRight"))
LOD_RATIOS = (0.45, 0.018)    # ceilings of the decimated rest = the beveled foundations. Every other part is rebuilt (LoftLods)
DENSITY = {"shell": 1.0, "small": 0.75, "mast": 0.36, "rest": 0.75}


# --------------------------------------------------------------------------------------------------------------------------
# Pipe axis
# --------------------------------------------------------------------------------------------------------------------------

def path(s):
    """(center, tangent, normal) of the pipe axis at length s (authoring frame). The normal points up / outward of the bend."""
    def frame(h):
        return V((math.cos(h), 0, math.sin(h))), V((-math.sin(h), 0, math.cos(h)))
    b = V((BASE[0], 0, BASE[1]))
    t0, n0 = frame(RISE)
    if s <= L1:
        return b + t0 * s, t0, n0
    c = b + t0 * L1 - n0 * BEND_R
    if s <= L1 + ARC:
        t, n = frame(RISE - (s - L1) / BEND_R)
        return c + n * BEND_R, t, n
    t, n = frame(AIM)
    return c + n * BEND_R + t * (s - L1 - ARC), t, n


def muzzle():
    """(position, direction) of the mouth center, authoring frame."""
    c, t, _n = path(S_END)
    return c, t


def ground_z(x, deg=DESIGN_DEG):
    return (LOT_EDGE - x) * math.tan(math.radians(deg))


# --------------------------------------------------------------------------------------------------------------------------
# Shapes: every face is asked for, open where another part covers it
# --------------------------------------------------------------------------------------------------------------------------

LOFTS = {}      # name -> rings and points of every round part, for the far levels


def loft(name, rings, modes, seg=SEG, cap0=False, cap1=False, phase=0.5):
    """Round skin through rings [(center, tangent, normal, radius)]. modes[i] = 'out' | 'in' | '+' | '-' (along the tangent)."""
    verts, faces = [], []
    for c, t, n, r in rings:
        y = t.cross(n)
        for j in range(seg):
            a = 2 * math.pi * (j + phase) / seg
            verts.append(c + n * (r * math.cos(a)) + y * (r * math.sin(a)))
    for i, m in enumerate(modes):
        ca = (rings[i][0] + rings[i + 1][0]) / 2
        t = rings[i][1]
        for j in range(seg):
            k = (j + 1) % seg
            idx = [i * seg + j, (i + 1) * seg + j, (i + 1) * seg + k, i * seg + k]
            ctr = sum((verts[q] for q in idx), V()) / 4
            faces.append((idx, {"out": ctr - ca, "in": ca - ctr, "+": t, "-": -t}[m]))
    last = (len(rings) - 1) * seg
    LOFTS[name] = dict(verts=[v.copy() for v in verts], seg=seg, bands=len(modes), rings=rings)
    if cap0:
        faces.append((list(range(seg)), -rings[0][1]))
    if cap1:
        faces.append((list(range(last, last + seg)), rings[-1][1]))
    return SP._mk(name, verts, faces)


def pipe_ring(s, r):
    c, t, n = path(s)
    return (c, t, n, r)


def tube(name, p0, p1, r, seg=8, cap0=False, cap1=False, up=None):
    a, b = V(p0), V(p1)
    t = (b - a).normalized()
    ref = V(up) if up else (V((1, 0, 0)) if abs(t.z) > 0.9 else V((0, 0, 1)))
    n = (ref - t * ref.dot(t)).normalized()
    return loft(name, [(a, t, n, r), (b, t, n, r)], ["out"], seg, cap0, cap1)


def bar(name, p0, p1, w, h, up=None, caps=(False, False)):
    """Box bar, `w` across, `h` along `up`. Caps only where an end shows."""
    a, b = V(p0), V(p1)
    d = (b - a).normalized()
    ref = V(up) if up else (V((1, 0, 0)) if abs(d.z) > 0.95 else V((0, 0, 1)))
    side = d.cross(ref).normalized()
    u = side.cross(d).normalized()
    q = [(1, 1), (-1, 1), (-1, -1), (1, -1)]
    verts = [p + side * (sx * w / 2) + u * (sy * h / 2) for p in (a, b) for sx, sy in q]
    faces = []
    for k in range(4):
        m = (k + 1) % 4
        faces.append(([k, m, 4 + m, 4 + k], side * (q[k][0] + q[m][0]) + u * (q[k][1] + q[m][1])))
    if caps[0]:
        faces.append(([0, 1, 2, 3], -d))
    if caps[1]:
        faces.append(([4, 5, 6, 7], d))
    return SP._mk(name, verts, faces)


def prism(name, poly, axis, a0, a1, skip=(), caps=(True, True), splits=None):
    """Convex outline `poly` (points in 3D, on any plane) swept along the unit vector `axis` from a0 to a1.
    skip = outline edges without a face. splits = index lists for the end faces (a concave outline in convex pieces)."""
    ax = V(axis)
    P = [V(p) for p in poly]
    n = len(P)
    ctr = sum(P, V()) / n
    verts = [p + ax * a0 for p in P] + [p + ax * a1 for p in P]
    faces = []
    area = sum(((P[i] - ctr).cross(P[(i + 1) % n] - ctr) for i in range(n)), V())
    turn = 1.0 if area.dot(ax) > 0 else -1.0
    for i in range(n):
        if i in skip:
            continue
        j = (i + 1) % n
        out = (P[j] - P[i]).cross(ax) * turn
        faces.append(([i, j, n + j, n + i], out))
    for idx in (splits or [list(range(n))]):
        if caps[0]:
            faces.append((list(idx), -ax))
        if caps[1]:
            faces.append(([n + i for i in idx], ax))
    return SP._mk(name, verts, faces)


def box(name, x, y, z, skip_bottom=False):
    pts = [(x[0], 0, z[0]), (x[1], 0, z[0]), (x[1], 0, z[1]), (x[0], 0, z[1])]
    return prism(name, pts, (0, 1, 0), y[0], y[1], skip=(0,) if skip_bottom else ())


def bolt(name, p, axis, r=0.030, h=0.045, seg=6):
    return tube(name, V(p) - V(axis) * 0.004, V(p) + V(axis) * h, r, seg, cap1=True)


def bevel(obj, width):
    m = obj.modifiers.new("Bevel", type="BEVEL")
    m.width, m.segments, m.limit_method, m.angle_limit = width, 1, "ANGLE", math.radians(40)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=m.name)
    return obj


# --------------------------------------------------------------------------------------------------------------------------
# Build
# --------------------------------------------------------------------------------------------------------------------------

def build():
    X, Y, Z = V((1, 0, 0)), V((0, 1, 0)), V((0, 0, 1))
    C, G, L, S, A, D = SP.Z_CONCRETE, SP.Z_GALV, SP.Z_LIVERY, SP.Z_PLASTIC, SP.Z_ACCENT, SP.Z_RUBBER
    parts = []

    def add(obj, zone):
        parts.append((obj, zone))

    # ---- pipe: base flange, joint flange, bend, mouth lip, bore ---------------------------------------------------------
    prof = [(0.0, 0.62), (0.075, 0.62), (0.075, R), (S_FLANGE - 0.07, R), (S_FLANGE - 0.07, 0.57), (S_FLANGE + 0.07, 0.57),
            (S_FLANGE + 0.07, R)]
    modes = ["out", "+", "out", "-", "out", "+"]
    for k in range(N_BEND + 1):
        prof.append((L1 + ARC * k / N_BEND, R))
        modes.append("out")
    prof += [(S_END - 0.13, R), (S_END - 0.13, 0.49), (S_END, 0.49), (S_END, R_IN), (S_END - L3, R_IN)]
    modes += ["out", "-", "out", "+", "in"]
    for k in (1, 2, 3):
        prof.append((S_END - L3 - ARC * k / N_BEND, R_IN))
        modes.append("in")
    rings = [pipe_ring(s, r) for s, r in prof]
    c, t, n, r = rings[-1]
    add(loft("BodyPipe", rings, modes), L)
    add(loft("BodyBoreEnd", [(c, t, n, r), (c + t * 0.01, t, n, r - 0.01)], ["+"], cap1=True), D)

    _c, t0, n0 = path(0)
    for k in range(8):                                  # anchor nuts of the base flange
        a = 2 * math.pi * (k + 0.5) / 8
        add(bolt(f"BoltBase{k}", path(0.075)[0] + (n0 * math.cos(a) + Y * math.sin(a)) * 0.545, t0, 0.036, 0.075), G)
    for k in range(6):                                  # gussets between the flange and the pipe
        a = 2 * math.pi * k / 6
        rad = n0 * math.cos(a) + Y * math.sin(a)
        b = path(0.073)[0]
        side = t0.cross(rad)
        add(prism(f"Gusset{k}", [b + rad * 0.44, b + rad * 0.60, b + rad * 0.44 + t0 * 0.30], side, -0.014, 0.014, skip=(0, 2)), L)
    for k in range(10):                                 # through bolts of the joint
        a = 2 * math.pi * k / 10
        rad = n0 * math.cos(a) + Y * math.sin(a)
        add(tube(f"BoltJoint{k}", path(S_FLANGE - 0.115)[0] + rad * 0.512, path(S_FLANGE + 0.115)[0] + rad * 0.512, 0.028, 5,
                 True, True), G)

    # ---- straps, struts, saddle, leg ------------------------------------------------------------------------------------
    for tag, s, w in (("Strut", S_STRUT, 0.09), ("Saddle", S_SADDLE, 0.17)):
        add(loft(f"Strap{tag}", [pipe_ring(s - w, R - 0.004), pipe_ring(s - w, R + 0.028), pipe_ring(s + w, R + 0.028),
                                 pipe_ring(s + w, R - 0.004)], ["-", "out", "+"]), L)
        c, t, n = path(s)
        top = c + n * (R + 0.024)
        add(prism(f"Lug{tag}", [top - t * 0.09, top + t * 0.09, top + t * 0.05 + n * 0.12, top - t * 0.05 + n * 0.12], (0, 1, 0),
                  -0.018, 0.018, skip=(0,)), G)
    c, t, n = path(S_STRUT)
    for sg in (-1, 1):
        foot = V((0.95, 0.54 * sg, LEDGE_Z))
        add(box(f"FootPlate{sg}", (0.82, 1.08), (foot.y - 0.13, foot.y + 0.13), (LEDGE_Z - 0.004, LEDGE_Z + 0.03), True), G)
        add(tube(f"Strut{sg}", foot + Z * 0.02, c - n * 0.30 + Y * (0.34 * sg), 0.055, 8), L)
    sx, sz = LEG_X, path(S_SADDLE)[0].z
    for sg in (-1, 1):
        fan = [(sx - 0.30, 0, sz - 0.39), (sx - 0.12, 0, 3.02), (sx - 0.06, 0, 2.94), (sx + 0.06, 0, 2.94), (sx + 0.12, 0, 3.02),
               (sx + 0.30, 0, sz - 0.33)]
        add(prism(f"SaddleFan{sg}", fan, (0, 1, 0), sg * 0.15 - 0.022, sg * 0.15 + 0.022, skip=(5,)), L)
    add(prism("LegLug", [(sx - 0.11, 0, LEG_TOP - 0.01), (sx + 0.11, 0, LEG_TOP - 0.01), (sx + 0.11, 0, 3.06), (sx + 0.05, 0, 3.15),
                         (sx - 0.05, 0, 3.15), (sx - 0.11, 0, 3.06)], (0, 1, 0), -0.124, 0.124, skip=(0,)), L)
    add(tube("Pin", (sx, -0.225, 3.05), (sx, 0.225, 3.05), 0.052, 8, True, True), G)
    add(tube("LegTube", (sx, 0, LEG_PAD_Z + 0.03), (sx, 0, LEG_TOP), LEG_R, 12, cap1=True), L)
    add(box("PlateLeg", (sx - 0.36, sx + 0.36), (-0.36, 0.36), (LEG_PAD_Z - 0.004, LEG_PAD_Z + 0.045), True), G)
    for k in range(4):
        a = math.pi / 2 * k
        rad = X * math.cos(a) + Y * math.sin(a)
        b = V((sx, 0, LEG_PAD_Z + 0.043))
        add(prism(f"GussetLeg{k}", [b + rad * (LEG_R - 0.012), b + rad * 0.34, b + rad * (LEG_R - 0.012) + Z * 0.26], Z.cross(rad),
                  -0.014, 0.014, skip=(0, 2)), L)
        a += math.pi / 4
        add(bolt(f"BoltLeg{k}", b + (X * math.cos(a) + Y * math.sin(a)) * 0.40, Z, 0.034, 0.07), G)
    for k in range(4):                                  # step irons to the pin
        z = 1.32 + 0.36 * k
        add(bar(f"StepIron{k}", (sx - 0.03, -0.42, z), (sx - 0.03, 0.42, z), 0.04, 0.04, caps=(True, True)), G)
    add(prism("SignLeg", [(0, -0.29, 1.62), (0, 0.29, 1.62), (0, 0, 2.12)], (1, 0, 0), sx + LEG_R - 0.012, sx + LEG_R + 0.014), D)

    # ---- igniter box and gas hose -----------------------------------------------------------------------------------------
    c, t, n = path(0.98)
    b0 = c + n * (R - 0.02)

    def pb(name, u, v, w):
        q = [b0 + t * u[0] + n * w[0], b0 + t * u[1] + n * w[0], b0 + t * u[1] + n * w[1], b0 + t * u[0] + n * w[1]]
        return prism(name, q, (0, 1, 0), v[0], v[1])
    add(pb("IgnFoot", (-0.13, 0.13), (-0.10, 0.10), (0.0, 0.10)), G)
    add(pb("CabinetIgn", (-0.23, 0.23), (-0.18, 0.18), (0.09, 0.37)), G)
    add(pb("LidIgn", (-0.25, 0.25), (-0.20, 0.20), (0.366, 0.40)), G)
    p_in = b0 + n * 0.21 - Y * 0.172
    knots = [V((0.40, CY1 - 0.01, 3.86)), V((0.40, CY1 + 0.16, 3.86)), V((0.50, -0.98, 3.94)), V((0.78, -0.70, 4.02)),
             V((p_in.x - 0.04, -0.46, p_in.z + 0.0)), p_in + Y * -0.10, p_in]
    pts = [knots[0]]
    for i in range(1, len(knots) - 2):
        p0, p1, p2, p3 = knots[i - 1], knots[i], knots[i + 1], knots[i + 2]
        for k in range(2):
            u = k / 2
            pts.append(0.5 * ((2 * p1) + (p2 - p0) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u +
                              (3 * p1 - p0 - 3 * p2 + p3) * u ** 3))
    pts += knots[-2:]
    hr = []
    nref = V((0, 0, 1))
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        nref = (nref - d * nref.dot(d)).normalized()
        hr.append((p, d, nref.copy(), 0.075))
    add(loft("Hose", hr, ["out"] * (len(hr) - 1), 8), S)
    build.hose = [p.copy() for p in pts]
    add(tube("GlandWall", (0.40, CY1 - 0.01, 3.86), (0.40, CY1 + 0.05, 3.86), 0.115, 8, cap1=True), G)
    add(tube("GlandBox", p_in + Y * 0.01, p_in - Y * 0.05, 0.105, 8, cap1=True), G)

    # ---- foundations ------------------------------------------------------------------------------------------------------
    lean = math.tan(RISE)
    xt = BASE[0] - lean * (BLOCK_TOP - BASE[1])
    xl = BASE[0] + lean * (BASE[1] - LEDGE_Z)
    o = [(-0.85, 0, FOOT_Z), (LEDGE_X, 0, FOOT_Z), (LEDGE_X, 0, LEDGE_Z), (xl, 0, LEDGE_Z), (xt, 0, BLOCK_TOP),
         (-0.55, 0, BLOCK_TOP), (-0.85, 0, 3.62), (-0.85, 0, LEDGE_Z)]
    add(bevel(prism("PadThrust", o, (0, 1, 0), -0.76, 0.76, skip=(0,), splits=[[0, 1, 2, 3, 7], [7, 3, 4, 5, 6]]), 0.035), C)
    add(bevel(box("PadLeg", (sx - 0.62, sx + 0.62), (-0.62, 0.62), (FOOT_Z, LEG_PAD_Z), True), 0.035), C)
    add(bevel(box("PadShelter", (PX0, PX1), (PY0, PY1), (FOOT_Z, PAD_Z), True), 0.03), C)

    # ---- shelter ------------------------------------------------------------------------------------------------------------
    w = [(CX0, 0, PAD_Z - 0.01), (CX1, 0, PAD_Z - 0.01), (CX1, 0, WALL_F), (CX0, 0, WALL_B)]
    add(prism("CabinWalls", w, (0, 1, 0), CY0, CY1, skip=(0, 2)), A)
    e = 0.022
    for i, (p0, p1) in enumerate((((CX0 - e / 2, CY0, 0), (CX0 - e / 2, CY1, 0)), ((CX1 + e / 2, CY0, 0), (CX1 + e / 2, CY1, 0)),
                                  ((CX0 - e, CY0 - e / 2, 0), (CX1 + e, CY0 - e / 2, 0)),
                                  ((CX0 - e, CY1 + e / 2, 0), (CX1 + e, CY1 + e / 2, 0)))):
        z = PAD_Z + 0.045
        add(bar(f"BaseRail{i}", (p0[0], p0[1], z), (p1[0], p1[1], z), e, 0.10, caps=(i > 1, i > 1)), G)
    sl = (WALL_F - WALL_B) / (CX1 - CX0)
    x0, x1 = CX0 - 0.12, CX1 + 0.17
    zz = [WALL_B + sl * (x - CX0) - 0.015 for x in (x0, x1)]
    add(prism("Roof", [(x0, 0, zz[0]), (x1, 0, zz[1]), (x1, 0, zz[1] + 0.10), (x0, 0, zz[0] + 0.10)], (0, 1, 0), CY0 - 0.04,
              CY1 + 0.11), G)
    y0, y1, z0, z1 = DOOR
    add(box("DoorFrame", (CX1 - 0.01, CX1 + 0.035), (y0 - 0.06, y1 + 0.06), (z0 - 0.035, z1 + 0.06)), G)
    add(box("DoorLeaf", (CX1 + 0.03, CX1 + 0.062), (y0, y1), (z0 + 0.01, z1)), G)
    for k, z in enumerate((3.42, 3.93, 4.42)):
        add(tube(f"Hinge{k}", (CX1 + 0.064, y1 - 0.004, z - 0.055), (CX1 + 0.064, y1 - 0.004, z + 0.055), 0.020, 6, True, True), G)
    add(bar("Handle", (CX1 + 0.105, y0 + 0.10, 3.84), (CX1 + 0.105, y0 + 0.10, 4.08), 0.028, 0.028, caps=(True, True)), D)
    for k, z in enumerate((3.87, 4.05)):
        add(bar(f"HandlePost{k}", (CX1 + 0.058, y0 + 0.10, z), (CX1 + 0.098, y0 + 0.10, z), 0.026, 0.026), D)
    ys = (y0 + y1) / 2 + 0.03
    add(prism("SignDoor", [(0, ys - 0.20, 4.18), (0, ys + 0.20, 4.18), (0, ys, 4.525)], (1, 0, 0), CX1 + 0.055, CX1 + 0.072,
              caps=(False, True)), D)

    # ---- landing, ladder, handrail, bottles --------------------------------------------------------------------------------
    ly0, ly1 = -3.32, -1.42
    add(box("Landing", (PX1 - 0.004, LAND_X), (ly0, ly1), (PAD_Z - 0.075, PAD_Z - 0.012)), G)
    for k, y in enumerate((ly0 + 0.10, ly1 - 0.10)):
        add(prism(f"Bracket{k}", [(PX1 - 0.004, 0, PAD_Z - 0.073), (LAND_X - 0.10, 0, PAD_Z - 0.073), (PX1 - 0.004, 0, PAD_Z - 0.62)],
                  (0, 1, 0), y - 0.025, y + 0.025, skip=(0, 2)), G)
    lx = LAND_X + 0.022
    ls = (-3.26, -2.72)
    top, mid = PAD_Z + 0.95, PAD_Z + 0.50
    for k, y in enumerate(ls):
        add(bar(f"Stile{k}", (lx, y, -0.40), (lx, y, top + 0.05), 0.045, 0.05, caps=(False, True)), S)
    for k in range(10):
        z = PAD_Z - 0.30 * (k + 1)
        add(bar(f"Rung{k}", (lx, ls[0], z), (lx, ls[1], z), 0.034, 0.034), G)
    add(bar("RailPost", (lx, ly1 + 0.04, PAD_Z - 0.09), (lx, ly1 + 0.04, top + 0.05), 0.045, 0.045, caps=(True, True)), S)
    for tag, z in (("TopRail", top), ("MidRail", mid)):
        add(bar(f"{tag}Front", (lx, ls[1], z), (lx, ly1 + 0.04, z), 0.038, 0.038), S)
        add(bar(f"{tag}Right", (CX1 - 0.01, ly1 + 0.04, z), (lx, ly1 + 0.04, z), 0.038, 0.038), S)
        add(bar(f"{tag}Left", (CX1 - 0.01, ls[0], z), (lx, ls[0], z), 0.038, 0.038), S)
    for k, y in enumerate((-2.60, -2.88)):
        b = V((CX1 + 0.155, y, PAD_Z - 0.006))
        q = [(0.0, 0.125), (0.96, 0.125), (1.07, 0.062), (1.075, 0.048), (1.19, 0.048)]
        add(loft(f"Bottle{k}", [(b + Z * h, Z, X, r) for h, r in q], ["out"] * 4, 10, cap1=True), D)
    add(bar("Rack", (CX1 + 0.292, -3.03, PAD_Z + 0.70), (CX1 + 0.292, -2.45, PAD_Z + 0.70), 0.03, 0.05, caps=(True, True)), G)
    for k, y in enumerate((-3.045, -2.435)):
        add(bar(f"RackArm{k}", (CX1 - 0.01, y, PAD_Z + 0.70), (CX1 + 0.306, y, PAD_Z + 0.70), 0.03, 0.05, caps=(False, True)), G)

    # ---- mast: solar panel, electronics, antenna -----------------------------------------------------------------------------
    mx, my = MAST
    mt = 7.20
    add(tube("Mast", (mx, my, PAD_Z - 0.01), (mx, my, mt), 0.045, 8, cap1=True), G)
    for k, z in enumerate((3.55, 4.35)):
        add(bar(f"BraceMast{k}", (mx, CY0 + 0.01, z), (mx, my - 0.06, z), 0.13, 0.05, caps=(False, True)), G)
    pn = V((math.cos(math.radians(40)), 0, math.sin(math.radians(40))))
    pu = V((-pn.z, 0, pn.x))
    pc = V((mx + 0.17, my, 6.35))
    q = [pc - pu * 0.31, pc + pu * 0.31, pc + pu * 0.31 + pn * 0.04, pc - pu * 0.31 + pn * 0.04]
    add(prism("SolarPanel", q, (0, 1, 0), -0.48, 0.48), D)
    for k in (-1, 1):
        a = pc + pu * (0.17 * k) + pn * 0.004
        add(bar(f"SolarArm{k}", (mx, my, a.z - 0.05 * k), a, 0.05, 0.05), G)
    add(box("MastBox", (mx + 0.03, mx + 0.23), (my - 0.15, my + 0.15), (5.28, 5.72)), G)
    add(bar("YagiBoom", (mx, my, 6.98), (mx + 0.78, my, 6.98), 0.03, 0.03, caps=(False, True)), G)
    for k, (dx, h) in enumerate(((0.16, 0.24), (0.36, 0.21), (0.56, 0.18), (0.74, 0.15))):
        add(bar(f"YagiRod{k}", (mx + dx, my, 6.98 - h), (mx + dx, my, 6.98 + h), 0.022, 0.022, caps=(True, True)), G)
    add(bar("Whip", (mx, my, mt - 0.02), (mx, my, mt + 0.75), 0.022, 0.022, caps=(False, True)), G)
    return parts


# --------------------------------------------------------------------------------------------------------------------------
# Paint: every texel from its place on the part. Heights in meters give the normal map.
# --------------------------------------------------------------------------------------------------------------------------

def lin(c):
    c = np.asarray(c, np.float64)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def ss(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def line(x, at, w):
    """1 on the line `at`, 0 from w away, soft."""
    return 1 - ss(0.4 * w, w, np.abs(x - at))


def nz(P, cell, seed, octaves=2):
    """Value noise, about -1 .. 1."""
    out = np.zeros(len(P))
    amp = 1.0
    for o in range(octaves):
        out += amp * (2 * cs2_weather.vnoise3(P / np.asarray(cell) * 2 ** o + 31.7, seed + o) - 1)
        amp *= 0.5
    return out / (2 - 2 ** (1 - octaves))


def pipe_coords(P):
    """(s, radius, angle about the axis with 0 on top) of points near the pipe."""
    t0, n0 = path(0)[1:]
    b = np.array(path(0)[0])
    c, t1, n1 = path(L1 + ARC)
    s1 = (P - b) @ np.array(t0)
    s3 = (P - np.array(c)) @ np.array(t1)
    ctr = b + np.array(t0) * L1 - np.array(n0) * BEND_R
    d = P - ctr
    h = np.arctan2(d[:, 2], d[:, 0]) - math.pi / 2       # heading of the tangent in the bend
    s2 = (RISE - h) * BEND_R
    straight = s1 <= L1
    down = ~straight & (s3 >= 0) & (h < AIM + 0.6)
    s = np.where(straight, s1, np.where(down, L1 + ARC + s3, L1 + np.clip(s2, 0, ARC)))
    v1 = (P - b) @ np.array(n0)
    v3 = (P - np.array(c)) @ np.array(n1)
    v2 = np.hypot(d[:, 0], d[:, 2]) - BEND_R
    v = np.where(straight, v1, np.where(down, v3, v2))
    return s, np.hypot(v, P[:, 1]), np.arctan2(P[:, 1], v)


CON, GAL = (0.610, 0.600, 0.575), (0.660, 0.675, 0.685)
N80 = (0.80, 0.80, 0.80)


class Paint:
    """One call per face: name, points (N, 3), face normal -> color (sRGB), metal, smoothness, control mask, height."""

    def __call__(self, name, P, N, ppm):
        n = len(P)
        self.P, self.N, self.n = P, N, n
        self.col = np.tile(np.asarray(N80), (n, 1))
        self.met, self.smo, self.h = np.zeros(n), np.full(n, 0.42), np.zeros(n)
        self.ctl = np.zeros((n, 3))
        for pre, fn in self.TABLE:
            if name.startswith(pre):
                fn(self, name)
                break
        else:
            self.galv(name)
        return np.clip(self.col, 0, 1), self.met, np.clip(self.smo, 0.05, 0.9), self.ctl, self.h

    def mul(self, k):
        self.col = self.col * np.asarray(k)[:, None]

    def mix(self, rgb, w):
        w = np.clip(w, 0, 1)[:, None]
        self.col = self.col * (1 - w) + np.asarray(rgb) * w

    def slot(self, ch, w=1.0):
        w = np.broadcast_to(np.clip(w, 0, 1), (self.n,))
        self.ctl = self.ctl * (1 - w[:, None])
        self.ctl[:, ch] = w

    # -- base coats --
    def concrete(self, name):
        P = self.P
        self.col = np.tile(np.asarray(CON), (self.n, 1))
        self.smo[:] = 0.16
        self.mul(1 + 0.055 * nz(P, 0.9, 5, 3) + 0.03 * nz(P, 0.07, 9))
        up = abs(self.N[2]) > 0.75
        if not up:
            z = P[:, 2]
            u = P[:, 1] if abs(self.N[0]) > 0.7 else P[:, 0]
            board = (z + 0.21) % 0.60                    # form panels: a joint every 0.60 m, four tie holes a panel
            j = line(np.minimum(board, 0.60 - board), 0, 0.016)
            tie = np.hypot((u + 0.13) % 0.62 - 0.31, board - 0.30)
            hole = 1 - ss(0.016, 0.030, tie)
            self.h += -0.006 * j - 0.016 * hole
            self.mul(1 - 0.16 * j - 0.45 * hole)
            self.mul(1 + 0.05 * nz(np.stack([P[:, 0] * 0.4, P[:, 1] * 0.4, np.floor((z + 0.21) / 0.60) * 3.3], 1), 1.0, 77, 1))
            run = ss(0.15, 0.75, nz(np.stack([P[:, 0], P[:, 1], z * 0.12], 1), 0.16, 21))   # water marks from the top edge
            top = {"PadThrust": BLOCK_TOP, "PadLeg": LEG_PAD_Z, "PadShelter": PAD_Z}[name]
            self.mul(1 - 0.17 * run * ss(1.5, 0.1, top - z))
            damp = ss(0.55, -0.15, z - ground_z(P[:, 0]))
            self.mul(1 - 0.17 * damp)
        else:
            self.mul(1 - 0.10 * ss(0.1, 0.8, nz(P, 0.35, 41)))
        self.h += 0.0012 * nz(P, 0.045, 3)
        if name == "PadThrust" and self.N[0] > 0.6 and self.N[2] > 0.05:      # rust runs under the base flange
            s, r, a = pipe_coords(P)
            run = ss(0.1, 0.7, nz(np.stack([P[:, 1], P[:, 1] * 0, P[:, 2] * 0.2], 1), 0.09, 61))
            self.mix((0.42, 0.29, 0.19), 0.45 * run * ss(2.62, 2.45, P[:, 2]) * ss(1.5, 2.5, P[:, 2]) * (np.abs(P[:, 1]) < 0.55))
            g = 1 - ss(0.66, 0.70, r)                    # grout bed
            self.mix((0.70, 0.69, 0.66), 0.7 * g)
            self.h += 0.012 * g

    def galv(self, name=None):
        P = self.P
        self.col = np.tile(np.asarray(GAL), (self.n, 1))
        self.met[:] = 0.30
        self.smo[:] = 0.42
        self.mul(1 + 0.05 * nz(P, 0.035, 12, 1) + 0.05 * nz(P, 0.5, 13))
        self.smo += 0.04 * nz(P, 0.05, 14, 1)

    def steel(self, name=None, slot=0):
        P = self.P
        self.slot(slot)
        self.smo[:] = 0.44
        self.mul(1 + 0.035 * nz(P, 0.7, 15, 2))
        self.mul(1 - 0.10 * ss(0.25, 0.8, nz(P, 0.22, 17, 3)))
        chip = ss(0.60, 0.68, nz(P, 0.045, 18, 2) * ss(0.25, 0.75, nz(P, 0.55, 19, 1)))     # few, in groups
        self.mix((0.36, 0.26, 0.20), chip * 0.8)
        self.ctl *= (1 - chip * 0.8)[:, None]

    def safety(self, name=None):
        self.steel(slot=1)

    # -- parts --
    def pipe(self, name):
        P = self.P
        s, r, a = pipe_coords(P)
        if name == "BodyBoreEnd" or r.mean() < R_IN + 0.012:
            self.col = np.tile(np.asarray((0.13, 0.12, 0.115)), (self.n, 1))
            self.mul(1 - 0.75 * ss(0.15, 1.5, S_END - s))
            self.mul(1 + 0.15 * nz(P, 0.2, 23))
            self.smo[:] = 0.18
            return
        self.steel()
        weld = np.zeros(self.n)
        for k in range(N_BEND + 1):
            weld = np.maximum(weld, line(s, L1 + ARC * k / N_BEND, 0.022))
        for at in (0.93, 2.80):
            weld = np.maximum(weld, line(s, at, 0.020))
        for at, lo, hi in ((2.2, 0.08, 0.93), (-2.0, 0.93, S_FLANGE), (2.0, S_FLANGE, 2.80), (-2.3, 2.80, L1),
                           (2.9, L1 + ARC, S_END - 0.13)):
            weld = np.maximum(weld, line(a, at, 0.024 / R) * (s > lo) * (s < hi))
        self.h += 0.006 * weld * (1 + 0.35 * np.sin(np.where(weld > 0, a * R + s, 0) * 260))
        self.mul(1 - 0.16 * weld)
        flange = (r > R + 0.04) & (s > 1.0) & (s < 3.0)
        gap = line(s, S_FLANGE, 0.012) * flange          # the joint between the two flanges
        self.mul(1 - 0.75 * gap)
        self.h -= 0.008 * gap
        # water marks from the joint and the straps down the sides
        drip = ss(0.2, 0.8, nz(np.stack([s, 0 * s, np.abs(a) * 0.15], 1), 0.07, 25)) * ss(0.5, 1.6, np.abs(a))
        near = sum(ss(0.30, 0.0, np.abs(s - q)) for q in (S_FLANGE, S_STRUT, S_SADDLE))
        self.mix((0.46, 0.36, 0.28), 0.30 * drip * np.clip(near, 0, 1))
        band = ss(BAND[0] - 0.004, BAND[0] + 0.004, s) * ss(BAND[1] + 0.004, BAND[1] - 0.004, s)
        self.slotband(band)
        # soot: dense on the lip, in tongues up the pipe
        t = S_END - s
        tongue = 0.52 + 0.34 * nz(np.stack([np.cos(a), np.sin(a), 0 * a], 1), 0.30, 27, 3)
        soot = ss(1.0, 0.18, t / tongue) ** 1.4
        self.mix((0.10, 0.095, 0.09), 0.93 * soot)
        self.ctl *= (1 - 0.93 * soot)[:, None]
        self.smo = self.smo * (1 - 0.55 * soot)

    def slotband(self, w):
        keep = self.ctl[:, 0].copy()
        self.ctl[:, 0] = keep * (1 - w)
        self.ctl[:, 1] = keep * w

    def leg(self, name):
        self.steel()
        z = self.P[:, 2]
        w = ss(2.246, 2.254, z) * ss(2.554, 2.546, z)
        self.slotband(w)
        self.mul(1 - 0.22 * ss(1.15, 0.80, z))
        d = line(z, 1.75, 0.018)
        self.h += 0.004 * d

    def hose(self, name):
        self.slot(1)
        self.smo[:] = 0.40
        P = self.P
        best, arc = np.full(self.n, 1e9), np.zeros(self.n)
        L = 0.0
        for p, q in zip(build.hose[:-1], build.hose[1:]):
            p, q = np.array(p), np.array(q)
            d = q - p
            ln = np.linalg.norm(d)
            t = np.clip((P - p) @ d / ln ** 2, 0, 1)
            e = np.linalg.norm(P - (p + t[:, None] * d), axis=1)
            m = e < best
            best = np.where(m, e, best)
            arc = np.where(m, L + t * ln, arc)
            L += ln
        w = 0.5 + 0.5 * np.cos(arc * 2 * math.pi / 0.045)
        self.h += 0.009 * w
        self.mul(0.70 + 0.30 * ss(0.05, 0.6, w))
        self.mul(1 + 0.04 * nz(P, 0.3, 29))

    def cabin(self, name):
        P, N = self.P, self.N
        self.steel(slot=2)
        side = abs(N[0]) > 0.7
        u = (P[:, 1] - CY0) if side else (P[:, 0] - CX0)
        W = (CY1 - CY0) if side else (CX1 - CX0)
        pitch = 0.20
        f = np.abs((u % pitch) - pitch / 2)
        rib = ss(0.055, 0.030, f)                         # trapezoid sheet
        flat = ss(0.055, 0.065, u) * ss(0.055, 0.065, W - u)       # corner angles stay flat
        self.h += 0.016 * rib * flat
        self.mul(1 + 0.10 * (rib - 0.5) * flat)
        self.mul(1 - 0.30 * line(u, 0.060, 0.012) - 0.30 * line(W - u, 0.060, 0.012))
        z = P[:, 2]
        self.mul(1 - 0.20 * ss(PAD_Z + 0.45, PAD_Z + 0.05, z + 0.08 * nz(P, 0.25, 33)))
        zt = WALL_B + (WALL_F - WALL_B) * (P[:, 0] - CX0) / (CX1 - CX0)
        self.mul(1 - 0.25 * ss(0.16, 0.0, zt - z))       # shade under the eave
        if not side:                                      # one vent in each end wall
            cx = 0.10 if N[1] > 0 else 0.45
            self.vent(P[:, 0] - cx, z - 4.22, 0.21, 0.16)

    def vent(self, u, v, hw, hh, fixed=GAL):
        """Louvered plate with a frame, centered at (0, 0)."""
        d = np.maximum(np.abs(u) - hw, np.abs(v) - hh)
        plate = ss(0.004, -0.004, d)
        inner = ss(-0.030, -0.038, d)
        f = (v % 0.060) / 0.060
        slat = inner * (0.020 * (1 - f) + 0.0)
        self.h = self.h * (1 - plate) + plate * 0.020 * (1 - inner) + slat
        self.mix(fixed, plate)
        self.met = self.met * (1 - plate) + 0.30 * plate
        self.ctl *= (1 - plate)[:, None]
        dark = inner * ss(0.45, 0.95, f)
        self.mul(1 - 0.80 * dark)

    def roof(self, name):
        P, N = self.P, self.N
        if N[2] > 0.7:
            self.galv()
            y = P[:, 1] - (CY0 - 0.04)
            seam = line((y + 0.17) % 0.34, 0.17, 0.020)
            self.h += 0.022 * seam
            self.mul(1 - 0.10 * line((y + 0.17) % 0.34, 0.17 + 0.026, 0.020) + 0.05 * seam)
            self.mul(1 - 0.10 * ss(0.2, 0.8, nz(np.stack([P[:, 0] * 0.2, P[:, 1], 0 * y], 1), 0.12, 35)))
        elif N[2] < -0.7:
            self.galv()
            self.mul(np.full(self.n, 0.75))
        else:
            self.steel(slot=2)
            self.mul(np.full(self.n, 0.86))

    def door(self, name):
        P, N = self.P, self.N
        self.galv()
        if name == "DoorFrame" or N[0] < 0.7:
            self.mul(np.full(self.n, 0.80))
            return
        y0, y1, z0, z1 = DOOR
        u, v = P[:, 1] - (y0 + y1) / 2, P[:, 2] - (z0 + z1) / 2
        self.col = np.tile(np.asarray((0.735, 0.745, 0.74)), (self.n, 1))
        self.met[:] = 0.05
        self.mul(1 + 0.04 * nz(P, 0.4, 37) - 0.12 * ss(z0 + 0.30, z0, P[:, 2]))
        d = np.maximum(np.abs(u) - 0.40, np.abs(v) - 0.70)
        self.mul(1 - 0.35 * line(d, -0.006, 0.014))
        self.vent(u, P[:, 2] - 3.60, 0.27, 0.24, (0.66, 0.67, 0.67))

    def sign(self, name):
        """Yellow warning triangle with a burst. No text."""
        P, N = self.P, self.N
        self.col = np.tile(np.asarray((0.72, 0.72, 0.70)), (self.n, 1))
        self.met[:] = 0.2
        if N[0] < 0.7:
            return
        if name == "SignLeg":
            c, hw, z0, z1 = 0.0, 0.29, 1.62, 2.12
        else:
            c, hw, z0, z1 = (DOOR[0] + DOOR[1]) / 2 + 0.03, 0.20, 4.18, 4.525
        H = z1 - z0
        u, v = (P[:, 1] - c), P[:, 2] - z0
        k = hw / math.hypot(H, hw)
        d = np.minimum(v, (H - v - np.abs(u) * H / hw) * k) / H     # distance to the nearest edge, in heights
        self.col = np.tile(np.asarray((0.93, 0.72, 0.05)), (self.n, 1))
        self.met[:] = 0
        self.smo[:] = 0.5
        self.mix((0.05, 0.05, 0.05), ss(0.022, 0.034, d) * ss(0.105, 0.093, d))
        rr, th = np.hypot(u, v - 0.335 * H) / H, np.arctan2(v - 0.335 * H, u)
        spike = np.abs(((th / (2 * math.pi) * 9 + 0.25) % 1) - 0.5) * 2
        long = 0.150 + 0.05 * np.sin(th * 2 + 0.6)
        star = 0.070 + (long - 0.045) * spike
        self.mix((0.05, 0.05, 0.05), ss(star + 0.008, star - 0.008, rr))
        self.mix((0.93, 0.72, 0.05), ss(0.040, 0.030, rr))

    def ignbox(self, name):
        self.galv()
        if name == "CabinetIgn" and abs(self.N[1]) > 0.7:
            c, t, n = path(0.98)
            u = (self.P - np.array(c)) @ np.array(t)
            v = (self.P - np.array(c)) @ np.array(n) - (R - 0.02) - 0.23
            d = np.maximum(np.abs(u) - 0.19, np.abs(v) - 0.10)
            self.mul(1 - 0.35 * line(d, 0, 0.014))
            self.h -= 0.004 * line(d, 0, 0.014)

    def grate(self, name):
        self.galv()
        if self.N[2] > 0.7:
            x, y = self.P[:, 0], self.P[:, 1]
            f = np.abs((y % 0.065) - 0.0325)
            g = np.abs((x % 0.130) - 0.065)
            hole = ss(0.022, 0.016, f) * ss(0.056, 0.050, g)
            edge = np.minimum(np.minimum(x - PX1, LAND_X - x), np.minimum(y + 3.32, -1.42 - y))
            hole *= ss(0.03, 0.04, edge)
            self.mul(1 - 0.82 * hole)
            self.h -= 0.02 * hole
            self.met *= 1 - hole

    def bottle(self, name):
        z = self.P[:, 2] - PAD_Z
        self.col = np.tile(np.asarray((0.30, 0.37, 0.43)), (self.n, 1))
        self.mix((0.62, 0.16, 0.10), ss(0.945, 0.955, z))
        self.mix((0.55, 0.52, 0.42), ss(1.065, 1.075, z))
        self.mul(1 + 0.05 * nz(self.P, 0.25, 43) - 0.2 * ss(0.12, 0.0, z))
        self.smo[:] = 0.5

    def solar(self, name):
        self.galv()
        if self.N[2] > 0.5 and self.N[0] > 0.5:
            pn = np.array((math.cos(math.radians(40)), 0, math.sin(math.radians(40))))
            pu = np.array((-pn[2], 0, pn[0]))
            v = (self.P - np.array((MAST[0] + 0.17, 0, 6.35))) @ pu
            u = self.P[:, 1] - MAST[1]
            d = np.maximum(np.abs(u) - 0.455, np.abs(v) - 0.285)
            g = ss(0.004, -0.004, d)
            cell = np.maximum(line((u + 0.455) % 0.114, 0.057, 0.006), line((v + 0.285) % 0.114, 0.057, 0.006))
            self.mix((0.055, 0.075, 0.135), g)
            self.mix((0.30, 0.34, 0.42), g * cell * 0.7)
            self.met *= 1 - g
            self.smo = self.smo * (1 - g) + 0.80 * g
            self.h -= 0.006 * g

    def dark(self, name):
        self.col = np.tile(np.asarray((0.16, 0.165, 0.17)), (self.n, 1))
        self.smo[:] = 0.35

    TABLE = [("BodyPipe", pipe), ("BodyBore", pipe), ("Pad", concrete), ("LegTube", leg), ("Hose", hose), ("CabinetIgn", ignbox),
             ("Cabin", cabin), ("Roof", roof), ("Door", door), ("Sign", sign), ("Landing", grate), ("Bottle", bottle),
             ("SolarPanel", solar), ("Handle", dark), ("Gusset", steel), ("Strap", steel), ("Strut", steel), ("SaddleFan", steel),
             ("LegLug", steel), ("Stile", safety), ("Rail", safety), ("TopRail", safety), ("MidRail", safety)]


def paint_hook(base, nrm, msk, ctl, ao, mesh, A):
    """lift_tower.apply_finish_textures post_compose: replaces the four maps (linear color), the AO goes in once."""
    names = json.loads(mesh[cs2_asset.PART_TABLE_PROP])
    part = cs2_compose.part_indices(mesh)
    B = np.zeros((A, A, 3))
    M, S, H, W = np.zeros((A, A)), np.full((A, A), 0.4), np.zeros((A, A)), np.ones((A, A))
    K = np.zeros((A, A, 3))
    B[:] = lin((0.5, 0.5, 0.5))
    paint = Paint()
    for dil in (7.0, 0.75):                               # first the bleed, then the exact faces over it
        for poly, sl, mask, X, Y, q, P, ppm in cs2_compose.iter_face_rasters(mesh, A, "UVUnique", dil, None):
            qm, Pm, Mt = cs2_compose._affine_uv_to_world(q, P)
            uv = np.stack([X[mask] - qm[0], Y[mask] - qm[1]], 1)
            w = Pm + uv @ Mt
            w = np.stack([-w[:, 1], w[:, 0], w[:, 2]], 1)      # net frame -> authoring frame
            nn = cs2_compose._poly_normal(P)
            nn = np.array((-nn[1], nn[0], nn[2]))
            c, m, s, k, h = paint(names[part[poly.index] - 1], w, nn, ppm)
            for arr, val in ((B, lin(c)), (M, m), (S, s), (K, k), (H, h), (W, np.full(len(h), ppm))):
                t = arr[sl]
                t[mask] = val
    a = ao[..., 0]
    occ = np.clip(a * 0.90 + 0.10, 0, 1)
    hid = ss(0.16, 0.05, a)                               # under a strap or a plate: a far level without that part shows it
    occ = occ * (1 - hid) + 0.80 * hid
    dark = B.mean(2) < 0.03
    B *= np.where(dark, 0.5 + 0.5 * occ, occ)[..., None]
    out = np.ones((A, A, 4), np.float32)
    out[..., :3] = B
    nm = np.ones((A, A, 4), np.float32)
    nm[..., :3] = cs2_compose.height_to_normal(H, W, 1.0)
    mk = np.zeros((A, A, 4), np.float32)
    mk[..., 0], mk[..., 3] = M, S
    ck = np.zeros((A, A, 4), np.float32)
    ck[..., :3] = K
    return out, nm, mk, ck


# --------------------------------------------------------------------------------------------------------------------------
# Far levels: round parts are built again with fewer sides on the texture of LOD0, so a band or a weld stays where it is
# --------------------------------------------------------------------------------------------------------------------------

#: band = (ring a, ring b, band that lends the texture or None, radius a, radius b)
_P1 = [(i, i + 1, None, None, None) for i in range(18)]
_P2 = [(0, 1, None, None, None), (1, 2, None, None, None), (2, 3, None, None, None), (3, 6, 4, R, R), (6, 7, None, None, None),
       (7, 9, None, None, None), (9, 11, None, None, None), (11, 13, None, None, None), (13, 14, None, None, None),
       (14, 16, 15, R, R)]
LOFT_LEVELS = {"BodyPipe": ((2, _P1), (3, _P2)), "Hose": ((2, None), (2, "pairs"))}
MOUTH_CAP = {1: (18, R_IN), 2: (16, R)}      # ring and radius of the dark disc that closes the bore


class LoftLods:
    """cs2_asset.finish_with_lods(fixed=...): everything but the foundations. Boxes pass as they are."""

    def parts(self, table):
        return {i for i, n in enumerate(table, start=1) if not n.startswith("Pad")}

    def apply(self, obj, table, level):
        me = obj.data
        bm = bmesh.new()
        bm.from_mesh(me)
        layer, uv = bm.faces.layers.int["part"], bm.loops.layers.uv.active
        by = {}
        for f in bm.faces:
            by.setdefault(f[layer], []).append(f)
        kill = []
        for pid, name in enumerate(table, start=1):
            if name not in LOFTS or pid not in by:
                continue
            faces = by[pid]
            if name == "BodyBoreEnd":
                cap = max(faces, key=lambda f: len(f.verts))
                c_uv = sum((lp[uv].uv for lp in cap.loops), mathutils.Vector((0, 0))) / len(cap.loops)
                ring, rad = MOUTH_CAP[level]
                step = LOFT_LEVELS["BodyPipe"][level - 1][0]
                L = LOFTS["BodyPipe"]
                vs = [bm.verts.new(self.point(L, ring, j, rad)) for j in range(0, L["seg"], step)]
                self.face(bm, vs, [c_uv] * len(vs), layer, uv, pid, self.net(L["rings"][ring][1]))
                kill += faces
                continue
            L = LOFTS[name]
            step, bands = LOFT_LEVELS.get(name, ((2, None), (2, None)))[level - 1]
            n = L["seg"]
            if bands is None:
                bands = [(i, i + 1, None, None, None) for i in range(L["bands"])]
            elif bands == "pairs":
                bands = [(i, min(i + 2, L["bands"]), None, None, None) for i in range(0, L["bands"], 2)]
            kd = mathutils.kdtree.KDTree(len(L["verts"]))
            for k, p in enumerate(L["verts"]):
                kd.insert(self.net(p), k)
            kd.balance()
            quad, caps = {}, []
            for f in faces:
                hit = {}
                for lp in f.loops:
                    _p, k, dist = kd.find(lp.vert.co)
                    if dist > 0.002:
                        raise RuntimeError(f"{name}: vertex {dist:.4f} m off its ring")
                    hit[(k // n, k % n)] = lp[uv].uv.copy()
                rows = {i for i, _j in hit}
                if len(rows) == 1:
                    caps.append((rows.pop(), hit, f.normal.copy()))
                    continue
                js = {j for _i, j in hit}
                j0 = next(j for j in js if (j + 1) % n in js)
                quad[(min(rows), j0)] = (hit, f.normal.copy())
            new = {}

            def vert(i, j, r):
                key = (i, j % n, r)
                if key not in new:
                    new[key] = bm.verts.new(self.point(L, i, j % n, r))
                return new[key]
            for ia, ib, lend, ra, rb in bands:
                span = [lend] if lend is not None else list(range(ia, ib))
                for j in range(0, n, step):
                    block = {(i, q): quad[(i, (j + q) % n)][0] for i in span for q in range(step)}
                    whole = all((block[(i, q)][(i2, (j + q + 1) % n)] - block[(i, q + 1)][(i2, (j + q + 1) % n)]).length < 1e-5
                                for i in span for q in range(step - 1) for i2 in (i, i + 1)) and \
                        all((block[(i, q)][(i + 1, (j + q + e) % n)] - block[(i + 1, q)][(i + 1, (j + q + e) % n)]).length < 1e-5
                            for i in span[:-1] for q in range(step) for e in (0, 1))
                    a, b = span[0], span[-1]
                    if whole:
                        t = [block[(a, 0)][(a, j)], block[(b, 0)][(b + 1, j)], block[(b, step - 1)][(b + 1, (j + step) % n)],
                             block[(a, step - 1)][(a, (j + step) % n)]]
                    else:                                  # a seam runs through: one face lends its texture, stretched
                        h = block[(a, 0)]
                        t = [h[(a, j)], h[(a + 1, j)], h[(a + 1, (j + 1) % n)], h[(a, (j + 1) % n)]]
                    vs = [vert(ia, j, ra), vert(ib, j, rb), vert(ib, j + step, rb), vert(ia, j + step, ra)]
                    self.face(bm, vs, t, layer, uv, pid, sum((quad[(a, (j + q) % n)][1] for q in range(step)), V()))
            for i, hit, nrm in caps:
                js = range(0, n, step)
                self.face(bm, [vert(i, j, None) for j in js], [hit[(i, j)] for j in js], layer, uv, pid, nrm)
            kill += faces
        bmesh.ops.delete(bm, geom=kill, context="FACES")
        bm.to_mesh(me)
        bm.free()
        me.update()
        ids = self.parts(table)
        attr = me.attributes["part"].data
        left = [p for p in me.polygons if attr[p.index].value in ids]
        return len(left), sum(len(p.vertices) - 2 for p in left)

    @staticmethod
    def net(p):
        """Authoring frame -> net frame (cs2_asset.orient_for_net)."""
        return V((p.y, -p.x, p.z))

    def point(self, L, ring, j, r):
        p, c = L["verts"][ring * L["seg"] + j], L["rings"][ring][0]
        if r is not None:
            p = c + (p - c).normalized() * r
        return self.net(p)

    @staticmethod
    def face(bm, vs, uvs, layer, uv, pid, want):
        n = mathutils.geometry.normal([v.co for v in vs])
        if n.dot(want) < 0:
            vs, uvs = vs[::-1], uvs[::-1]
        f = bm.faces.new(vs)
        f[layer], f.smooth = pid, True
        for lp, q in zip(f.loops, uvs):
            lp[uv].uv = q


def write_flat_maps(d, A):
    """Neutral source maps: the finish bake wants four files, the hook paints all of them."""
    for suffix, rgba in (("BaseColor", (0.6, 0.6, 0.6, 1)), ("Normal", (0.5, 0.5, 1, 1)), ("MaskMap", (0, 0, 0, 0.4)),
                         ("ControlMask", (0, 0, 0, 0))):
        arr = np.tile(np.asarray(rgba, np.float32), (A, A, 1))
        cs2_asset._write_png_raw(os.path.join(d, f"{NAME}_{suffix}.png"), f"{NAME}_{suffix}", arr, A, suffix != "BaseColor")


# --------------------------------------------------------------------------------------------------------------------------
# Checks on the parts, before the join
# --------------------------------------------------------------------------------------------------------------------------

def _part_mesh(o):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.transform(o.matrix_world)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    vs = [v.co.copy() for v in bm.verts]
    fs = [[v.index for v in f.verts] for f in bm.faces]
    bm.free()
    return vs, fs


def audit(parts):
    """Floating parts, coplanar twins (z-fighting) and double-sided faces. Returns a list of findings."""
    bad = []
    data = [(o.name, *_part_mesh(o)) for o, _z in parts]
    trees = [BVHTree.FromPolygons(v, f) for _n, v, f in data]
    for i, (name, vs, fs) in enumerate(data):
        near = 9.0
        for j, t in enumerate(trees):
            if i == j:
                continue
            if trees[i].overlap(t):
                near = 0.0
                break
            for p in vs:
                hit = t.find_nearest(p, 0.02)
                if hit[0] is not None:
                    near = min(near, hit[3])
        if near > 0.005 and not name.startswith("Pad"):
            bad.append(f"{name} floats: nearest part {near:.3f} m")
        for f in fs:
            a, b, c = (vs[k] for k in f)
            nrm = (b - a).cross(c - a)
            if nrm.length < 1e-9:
                bad.append(f"{name}: zero-area face")
                continue
            nrm.normalize()
            for wa, wb in ((1 / 3, 1 / 3), (0.6, 0.2), (0.2, 0.6), (0.2, 0.2)):
                p = a * wa + b * wb + c * (1 - wa - wb)
                for j, t in enumerate(trees):
                    if j == i:
                        continue
                    hit = t.find_nearest(p, 0.0035)
                    if hit[0] is not None and hit[1].dot(nrm) > 0.999 and abs((hit[0] - p).length) < 0.0035:
                        bad.append(f"{name} and {data[j][0]}: coplanar at {tuple(round(q, 2) for q in p)}, gap {hit[3] * 1000:.1f} mm")
    return sorted(set(bad))


def slope_report():
    """Clear heights and cover on slopes of 20 to 42 degrees: (degrees, mouth, pipe at the block, block toe, shelter toe)."""
    c, t = muzzle()
    lip = c.z - 0.49 * math.cos(AIM)
    rows = []
    for deg in (0, 20, 25, 30, 35, 40, 42):
        g = lambda x: ground_z(x, deg)        # noqa: E731
        rows.append({"deg": deg, "mouth_center_above": round(c.z - g(c.x), 2), "mouth_lip_above": round(lip - g(c.x), 2),
                     "pipe_above_at_block": round(BASE[1] - R - g(0.45), 2), "leg_pad_uphill_edge": round(LEG_PAD_Z - g(LEG_X - 0.62), 2),
                     "thrust_foot_depth": round(g(LEDGE_X) - FOOT_Z, 2), "leg_foot_depth": round(g(LEG_X + 0.62) - FOOT_Z, 2),
                     "shelter_foot_depth": round(g(PX1) - FOOT_Z, 2), "floor_above_uphill": round(PAD_Z - g(CX0), 2),
                     "floor_above_downhill": round(PAD_Z - g(LAND_X), 2)})
    return rows


# --------------------------------------------------------------------------------------------------------------------------

def triangulate(obj):
    """Split the faces here, with their corner normals kept: the FBX exporter puts the normals of an n-gon on the wrong corners."""
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    m = obj.modifiers.new("ExportTris", type="TRIANGULATE")
    m.keep_custom_normals, m.quad_method, m.ngon_method = True, "BEAUTY", "BEAUTY"
    bpy.ops.object.modifier_apply(modifier=m.name)


def make(out_root, finish=True, atlas=ATLAS, args=None):
    SP.clear_scene()
    parts = build()
    bpy.context.view_layer.update()
    bad = audit(parts)
    for b in bad:
        print(f"[cannon] AUDIT {b}")
    per = sorted(((SP.tri_count(o), o.name) for o, _z in parts), reverse=True)
    print("[cannon] tris per part:", ", ".join(f"{n} {t}" for t, n in per[:22]))
    SP.DENSITY_REL = dict(DENSITY)
    SP.DENSITY_MAST = ("Pad",)
    SP.DENSITY_SHELL = ("Body", "Cabin", "Sign", "Door", "Leg", "Hose")
    obj = SP.finish(parts, NAME, atlas, base_pivot=False, smooth=True)
    cs2_asset.validate_asset_name(NAME)
    tris = SP.tri_count(obj)
    lo = [min(v.co[i] for v in obj.data.vertices) for i in range(3)]
    hi = [max(v.co[i] for v in obj.data.vertices) for i in range(3)]
    print(f"[cannon] LOD0 {tris} tris (cap {CAP}), net-frame bounds {[round(v, 3) for v in lo]} .. {[round(v, 3) for v in hi]}")
    if tris > CAP:
        raise RuntimeError(f"{NAME}: {tris} tris over the {CAP} cap")
    near0 = [round(v.co.z, 4) for v in obj.data.vertices if abs(v.co.z) <= 0.02]
    if near0:
        raise RuntimeError(f"{NAME}: {len(near0)} vertices near z 0, the engine would draw a base skirt")
    d = os.path.join(os.path.abspath(out_root), NAME)
    os.makedirs(d, exist_ok=True)
    lt = []
    if finish:
        write_flat_maps(d, atlas)
        # a hairline strip keeps the default pad strip of the lift towers out of this atlas
        if not lift_tower.apply_finish_textures(obj, d, NAME, atlas_size=atlas, reserved_strips=[(0.0, 0.9985, 1.0, 1.0)],
                                                ao_samples=32, post_compose=paint_hook, packer=SP.density_packer):
            raise RuntimeError(f"{NAME}: the finish bake failed")
        lods = cs2_asset.finish_with_lods(obj, NAME, delete_prefixes=LOD_DELETE, label=f"[cannon] {NAME}", fixed=LoftLods(),
                                          ratios=LOD_RATIOS)
        for i, o in enumerate([obj] + lods):
            if i:                                         # the levels shade as the full model: weighted, without its old normals
                if "custom_normal" in o.data.attributes:
                    o.data.attributes.remove(o.data.attributes["custom_normal"])
                cs2_asset.shade_by_angle(o, 66.0)
            triangulate(o)
            cs2_asset.export_fbx(o, os.path.join(d, f"{NAME}{f'_LOD{i}' if i else ''}.fbx"))
        lt = [SP.tri_count(o) for o in lods]
        cs2_asset.write_settings(d, NAME, supplied_lods=tuple(range(1, len(lods) + 1)))
    c, t = muzzle()
    gc, gt = cs2_liftdress.blender_to_game(c), cs2_liftdress.blender_to_game(t)
    e = bpy.data.objects.new("MuzzlePoint", None)
    e.empty_display_type = "SINGLE_ARROW"
    e.location = V((c.y, -c.x, c.z))
    e.rotation_euler = V((t.y, -t.x, t.z)).to_track_quat("Z", "Y").to_euler()
    bpy.context.collection.objects.link(e)
    man = {"generator": "avalanche_cannon.py", "prefab": NAME, "args": args, "tris": [tris] + lt, "atlas_px": atlas, "tint": TINT,
           "bounds_game_m": {"min": [round(-hi[0], 3), round(lo[2], 3), round(-hi[1], 3)],
                             "max": [round(-lo[0], 3), round(hi[2], 3), round(-lo[1], 3)]},
           "muzzle_game": {"position": [round(v, 3) for v in gc], "direction": [round(v, 4) for v in gt], "bore_radius": R_IN},
           "slopes": slope_report(), "audit": bad, "px_per_m": SP.LAST_REPACK["final"]["px_per_m"] if finish and SP.LAST_REPACK else None}
    cs2_validate.write_manifest(d, NAME, man)
    print(f"[cannon] muzzle, game local: position {man['muzzle_game']['position']}, direction {man['muzzle_game']['direction']}")
    for row in man["slopes"]:
        print("[cannon] slope", row)
    print(f"[cannon] {'PASS' if not bad else f'{len(bad)} FINDINGS'} LOD0 {tris}, LODs {lt} -> {d}")
    return obj, d


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--no-finish", action="store_true", help="geometry and checks only")
    ap.add_argument("--atlas", type=int, default=ATLAS)
    ap.add_argument("--blend", help="save the finished scene here")
    ap.add_argument("--stage", help="render the review views into this folder (avalanche_cannon_stage.py)")
    ap.add_argument("--views", default="all")
    a = ap.parse_args(argv)
    obj, d = make(a.out, finish=not a.no_finish, atlas=a.atlas, args=manifest_args(a, os.path.join(HERE, "..", "..")))
    if a.blend:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(a.blend))
    if a.stage:
        import avalanche_cannon_stage
        avalanche_cannon_stage.render_all(d, a.stage, a.views)


if __name__ == "__main__":
    main()
