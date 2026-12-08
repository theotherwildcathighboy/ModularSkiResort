"""
snow_shed.py - the 1.1 snow shed (avalanche gallery) over a road, art round r22 (generation A). PREVIEW GATE ONLY: this
script builds the modules, paints their one shared texture set and renders the review previews. It exports no FBX and
writes nothing into assets/import (that waits for the owner's verdict).

Brief: docs/research/1.1/R21-AVAWORLD-REPORT.md section 6 (the code side: r21/avaworld, SkiHazardSystem.Roads.cs: a road
edge whose every hit sample lies under a `SkiSnowShed` footprint gets no debris).

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python snow_shed.py -- \
        --out <scratch dir> --tex-root <repo>/assets/textures [--previews <dir>] [--only SkiSnowShedS24 ...] [--samples 32]

THE SET (Blender meters: x across the road, y along it, z up; origin = road center at grade, module center along y.
Game frame = (-x, z, -y). The uphill side is +x (the closed wall), the valley side -x (the columns).)
    SkiSnowShedS24 / S12        straight modules, 4 / 2 bays of 6 m, over a 16 m road (vanilla Small Road; it also covers
                                Highway Twoway 2 lanes 12 m and Gravel Road 8 m). Columns at the bay centers, so modules
                                chain at any joint with the 6 m rhythm unbroken.
    SkiSnowShedSEnd1 / SEnd2    the portal (6 m): one bay, a 1.0 m portal pier and lintel at the open end, a concrete wing
                                wall that retains the backfill. End1 has its portal at +y (game -Z), End2 is its mirror
                                (a static object only rotates, so a mirrored end needs its own mesh).
    SkiSnowShedM24 / M12 / MEnd1 / MEnd2   the same over a 24 m road (vanilla Medium Road; Highway Twoway 4 lanes 20 m).
    Vanilla road widths: NetGeometryData.m_DefaultWidth measured in game by the bridge `roads` op (Corwen capture,
    docs/research/1.1/panorama-corwen-roads/extras.json): Small Road 16, Medium Road 24, Highway Twoway 2 lanes 12,
    Highway Twoway 4 lanes 20, Gravel Road 8, Alley 8. The dump's section names agree (Sidewalk 5 + Car Drive 3 + 3 + Sidewalk 5).

FORM (real galleries: concrete roof on a row of valley-side columns, a closed back wall into the slope, a sloped roof that
carries the slide over, backfill behind; Provo Canyon US 189: roof at 1:4 and guide walls at the ends)
    roof     0.8 m slab falling ROOF_DEG toward the valley, an earth cover on top (in the texture, not in geometry),
             downstand ribs at the column lines, a deep edge beam on the valley side. Clear height >= CLEAR everywhere
             over the road (asserted).
    wall     closed back wall, its inner face weathered dark at the foot (road spray), into a backfill wedge at
             BERM_DEG behind it: on flat ground it reads as an earth-covered gallery, on a slope the terrain buries it.
    valley   square columns every 6 m on a continuous low parapet (1.1 m).
    skirt    every part at grade runs SKIRT below 0, so a module on a graded road (the code places it level) shows no gap.
    No uphill parapet: a parapet on the uphill roof edge would dam the slide (the brief asked for one; the critique pass
    moved it, see the preview README).

TEXTURE (one 1024 set, owner SkiSnowShedS24A, every other module shares it)
    Four 496 px cells (8 px periodic gutters, mip-safe): concrete (2.0 m period at 240 px/m: Concrete034 at 1.0 x 0.5 m,
    formwork joints on a 2.0 x 1.0 m panel grid and tie holes in the normal map), the foot band (the same concrete, the lower
    2 m darkened by road spray), the drip band (streaks under the valley roof edge), earth (4.0 m period at 120 px/m:
    Rock030 grain, earth and dry grass). Every face is cut on the period grid in its own (s, q) plane frame anchored to the
    world, so the texture continues across faces and across module joints (lengths are multiples of the period).
    Albedo stays near-flat (vanilla), detail lives in the normal map. One palette: pale warm concrete, its stained foot, earth.

Deterministic: explicit vertices, fixed grid, numpy maps from fixed seeds. No top-level side effects.
"""

import argparse
import json
import math
import os
import sys
import time

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset            # noqa: E402
import park_features as PF  # noqa: E402  (Geo welded-vertex builder, Canvas, periodic_field, finish_object)

V = mathutils.Vector

LETTER = "A"
SEED = 20261207

# ---- geometry ------------------------------------------------------------------------------------------------------
CLEAR = 5.0             # m, clear height under the lowest member over the road (edge beam bottom)
SLAB = 0.8              # roof slab
OVERHANG = 0.5          # roof edge past the column's outer face
MARGIN = 0.5            # clear space between the road edge and the wall / column faces
BAY = 6.0               # column spacing
SKIRT = 2.0             # below-grade run of every part at grade
PAR_H, PAR_T = 1.1, 0.4  # valley parapet
PIER = 1.0              # portal pier and lintel depth along the road
COPE = 0.3              # wing wall upstand over the roof and the backfill
BERM_DEG = 35.0         # backfill slope (earth at its angle of repose)

CLASSES = {
    # road: vanilla width (m); col: column section; wall_t: back wall; rib: (width, depth below the slab); edge_h: edge beam
    # depth from the roof top at the valley edge; roof: slab fall toward the valley (deg)
    "S": dict(road=16.0, col=0.7, wall_t=0.9, rib=(0.6, 0.8), edge_h=1.5, roof=10.0),
    "M": dict(road=24.0, col=0.8, wall_t=1.1, rib=(0.7, 1.2), edge_h=1.9, roof=8.0),
}

MODULES = {
    # name: class, length, kind, hand (+1 portal at +y, -1 mirrored), proposed LOD0 cap
    "SkiSnowShedS24": dict(cls="S", L=24.0, kind="straight", cap=2500),
    "SkiSnowShedS12": dict(cls="S", L=12.0, kind="straight", cap=1500),
    "SkiSnowShedSEnd1": dict(cls="S", L=6.0, kind="end", hand=1, cap=1500),
    "SkiSnowShedSEnd2": dict(cls="S", L=6.0, kind="end", hand=-1, cap=1500),
    "SkiSnowShedM24": dict(cls="M", L=24.0, kind="straight", cap=3000),
    "SkiSnowShedM12": dict(cls="M", L=12.0, kind="straight", cap=1800),
    "SkiSnowShedMEnd1": dict(cls="M", L=6.0, kind="end", hand=1, cap=1800),
    "SkiSnowShedMEnd2": dict(cls="M", L=6.0, kind="end", hand=-1, cap=1800),
}
OWNER = "SkiSnowShedS24"

# ---- texture ------------------------------------------------------------------------------------------------------
A = 1024
PAD = 8
CONC_T, CONC_PPM = 2.0, 240.0       # 480 px period
EARTH_T, EARTH_PPM = 4.0, 120.0     # 480 px period
CELL = 480
REGIONS = {"conc": (0, 0), "earth": (512, 0), "foot": (0, 512), "drip": (512, 512)}   # cell origin (px); content at +PAD

CONC_SRGB = (0.62, 0.61, 0.58)      # pale warm concrete (the bus depot's pad concrete family, a step darker)
CONC_SMOOTH = 0.32
FOOT_DARK = 0.30                    # road spray at the wall foot: -30 % at grade, gone by ~1.7 m
FOOT_TINT = (1.0, 0.97, 0.92)       # grime is a hair warmer than the concrete
DRIP_DARK = 0.16
EARTH_SRGB = (0.34, 0.31, 0.26)
GRASS_SRGB = (0.37, 0.37, 0.25)     # dry grass on the earth cover, muted (true in July: the game's snow covers it in winter)
EARTH_SMOOTH = 0.12
TIES = ((0.5, 0.5), (1.5, 0.5), (0.5, 1.5), (1.5, 1.5))   # formwork tie holes in the 2 x 2 m period (m)


def mesh_name(prefab):
    return prefab + LETTER


# --------------------------------------------------------------------------------------
# Cross-section
# --------------------------------------------------------------------------------------

def section(cls):
    c = CLASSES[cls]
    r = math.radians(c["roof"])
    half = c["road"] / 2.0 + MARGIN
    s = dict(c)
    s.update(half=half, tan=math.tan(r), cos=math.cos(r), sin=math.sin(r))
    s["xc1"] = -half                         # column inner face (= edge beam inner face)
    s["xc0"] = -half - c["col"]              # column outer face
    s["xe0"] = s["xc0"] - OVERHANG           # roof valley edge
    s["xei"] = -half
    s["xw"] = half                           # wall inner face
    s["xb"] = half + c["wall_t"]             # wall back = roof back edge
    s["xp0"] = s["xc0"] + 0.05               # parapet (inset 5 cm from the column faces: no coplanar faces)
    s["xp1"] = s["xp0"] + PAR_T
    s["ztop0"] = CLEAR + c["edge_h"]
    s["zb"] = ztop(s, s["xb"])
    b = math.radians(BERM_DEG)
    s.update(btan=math.tan(b), bcos=math.cos(b), bsin=math.sin(b))
    s["x_bskirt"] = s["xb"] + (s["zb"] + SKIRT) / s["btan"]
    s["x_wtoe"] = s["xb"] + (s["zb"] + COPE + SKIRT) / s["btan"]
    rib_low = zsof(s, s["xei"]) - c["rib"][1]
    if rib_low < CLEAR - 1e-6:
        raise RuntimeError(f"{cls}: rib bottom {rib_low:.2f} under the clear height {CLEAR}")
    s["rib_low"] = rib_low
    return s


def ztop(s, x):
    return s["ztop0"] + (x - s["xe0"]) * s["tan"]


def zsof(s, x):
    return ztop(s, x) - SLAB


# --------------------------------------------------------------------------------------
# Faces: convex planar polygons in an (s, q) plane frame, cut on the period grid
# --------------------------------------------------------------------------------------

def _clip(poly, axis, val, keep_ge):
    out = []
    n = len(poly)
    sg = 1.0 if keep_ge else -1.0
    for i in range(n):
        p, q = poly[i], poly[(i + 1) % n]
        dp, dq = sg * (p[axis] - val), sg * (q[axis] - val)
        if dp >= -1e-9:
            out.append(p)
        if (dp > 1e-9 and dq < -1e-9) or (dp < -1e-9 and dq > 1e-9):
            t = dp / (dp - dq)
            out.append((p[0] + t * (q[0] - p[0]), p[1] + t * (q[1] - p[1])))
    ded = []
    for p in out:
        if not ded or abs(p[0] - ded[-1][0]) > 1e-7 or abs(p[1] - ded[-1][1]) > 1e-7:
            ded.append(p)
    while len(ded) > 1 and abs(ded[0][0] - ded[-1][0]) <= 1e-7 and abs(ded[0][1] - ded[-1][1]) <= 1e-7:
        ded.pop()
    return ded


def _area(poly):
    return 0.5 * abs(sum(poly[i][0] * poly[(i + 1) % len(poly)][1] - poly[(i + 1) % len(poly)][0] * poly[i][1]
                         for i in range(len(poly))))


class CellMap:
    """(s, q) of one grid piece -> px in its kind's cell. Kinds: conc, wall (foot band where 0 <= q < 2, q = z), drip
    (drip band where 0 <= q < 2, q = depth under the roof edge), earth."""

    def __init__(self, kind):
        self.kind = kind

    def __call__(self, sq, mirror):
        s = [(-a if mirror else a) for a, _b in sq]
        q = [b for _a, b in sq]
        if self.kind == "earth":
            T, ppm, reg = EARTH_T, EARTH_PPM, "earth"
        else:
            T, ppm, reg = CONC_T, CONC_PPM, "conc"
        k = math.floor(sum(s) / len(s) / T)
        m = math.floor(sum(q) / len(q) / T)
        if self.kind == "wall" and m == 0:
            reg = "foot"
        elif self.kind == "drip" and m == 0:
            reg = "drip"
        x0, y0 = REGIONS[reg]
        uv = [(x0 + PAD + (a - k * T) * ppm, y0 + PAD + (b - m * T) * ppm) for a, b in zip(s, q)]
        for u, v in uv:
            if not (x0 + PAD - 0.01 <= u <= x0 + PAD + CELL + 0.01 and y0 + PAD - 0.01 <= v <= y0 + PAD + CELL + 0.01):
                raise RuntimeError(f"{self.kind}: piece leaves its cell ({u:.1f}, {v:.1f}) in {reg}")
        return uv


class Builder:
    def __init__(self, name, hand=1):
        self.G = PF.Geo(name, A)
        self.hand = hand
        self.parts = {}

    def face(self, part, O, S, Q, poly, out, kind):
        """`poly` convex [(s, q)] meters; 3-D = O + s S + q Q. Cut on the kind's period grid; each piece one face."""
        T = EARTH_T if kind == "earth" else CONC_T
        O, S, Q = V(O), V(S), V(Q)
        ss = [p[0] for p in poly]
        qs = [p[1] for p in poly]
        k0, k1 = math.floor(min(ss) / T + 1e-7), math.ceil(max(ss) / T - 1e-7)
        m0, m1 = math.floor(min(qs) / T + 1e-7), math.ceil(max(qs) / T - 1e-7)
        mapper = CellMap(kind)
        out_v = V(out)
        if self.hand < 0:
            out_v = V((out_v.x, -out_v.y, out_v.z))
        n0 = len(self.G.faces)
        for k in range(k0, k1):
            a = _clip(_clip(poly, 0, k * T, True), 0, (k + 1) * T, False)
            if len(a) < 3:
                continue
            for m in range(m0, m1):
                b = _clip(_clip(a, 1, m * T, True), 1, (m + 1) * T, False)
                if len(b) < 3 or _area(b) < 1e-6:
                    continue
                pts = []
                for s_, q_ in b:
                    p = O + S * s_ + Q * q_
                    if self.hand < 0:
                        p = V((p.x, -p.y, p.z))
                    pts.append(tuple(p))
                self.G.face(pts, list(b), mapper, tuple(out_v))
        self.parts[part] = self.parts.get(part, 0) + len(self.G.faces) - n0

    def rect(self, part, O, S, Q, s0, s1, q0, q1, out, kind):
        self.face(part, O, S, Q, [(s0, q0), (s1, q0), (s1, q1), (s0, q1)], out, kind)


X, Y, Z = (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)
NX, NY, NZ = (-1.0, 0.0, 0.0), (0.0, -1.0, 0.0), (0.0, 0.0, -1.0)


def _slope_frames(s):
    """Roof-parallel frame: q = x / cos (q 0 at x 0). Returns (Q vector, q(x))."""
    Qr = (s["cos"], 0.0, s["sin"])
    return Qr, (lambda x: x / s["cos"])


def build_module(prefab):
    spec = MODULES[prefab]
    s = section(spec["cls"])
    L = spec["L"]
    end = spec["kind"] == "end"
    B = Builder(mesh_name(prefab), spec.get("hand", 1))
    y0, y1 = -L / 2.0, L / 2.0
    Qr, qr = _slope_frames(s)
    up_roof = (-s["sin"], 0.0, s["cos"])
    dn_roof = (s["sin"], 0.0, -s["cos"])
    rib_w, rib_d = s["rib"]
    cols = [0.0] if end else [y0 + BAY / 2.0 + i * BAY for i in range(int(round(L / BAY)))]

    # roof top (earth) and the backfill
    B.rect("roof_top", (0, 0, ztop(s, 0.0)), Y, Qr, y0, y1, qr(s["xe0"]), qr(s["xb"]), up_roof, "earth")
    Qb = (s["bcos"], 0.0, -s["bsin"])
    qb_end = (s["zb"] + SKIRT) / s["bsin"]
    B.rect("berm_top", (s["xb"], 0, s["zb"]), Y, Qb, y0, y1, 0.0, qb_end, (s["bsin"], 0.0, s["bcos"]), "earth")
    # valley edge beam: the fascia (drip streaks hang from the roof edge), its bottom, its inner face
    B.rect("fascia", (s["xe0"], 0, s["ztop0"]), Y, NZ, y0, y1, 0.0, s["edge_h"], NX, "drip")
    B.rect("edge_bottom", (0, 0, CLEAR), Y, X, y0, y1, s["xe0"], s["xei"], NZ, "conc")
    B.rect("edge_inner", (s["xei"], 0, 0), Y, Z, y0, y1, CLEAR, zsof(s, s["xei"]), X, "conc")
    # soffit and the back wall
    B.rect("soffit", (0, 0, zsof(s, 0.0)), Y, Qr, y0, y1, qr(s["xei"]), qr(s["xw"]), dn_roof, "conc")
    B.rect("wall_inner", (s["xw"], 0, 0), Y, Z, y0, y1, -SKIRT, zsof(s, s["xw"]), NX, "wall")

    def rib(yc, w, faces=("lo", "hi", "bottom")):
        yl, yh = yc - w / 2.0, yc + w / 2.0
        prof = [(s["xei"], zsof(s, s["xei"]) - rib_d), (s["xw"], zsof(s, s["xw"]) - rib_d),
                (s["xw"], zsof(s, s["xw"])), (s["xei"], zsof(s, s["xei"]))]
        if "lo" in faces:
            B.face("rib", (0, yl, 0), X, Z, prof, NY, "conc")
        if "hi" in faces:
            B.face("rib", (0, yh, 0), X, Z, prof, Y, "conc")
        B.rect("rib", (0, 0, zsof(s, 0.0) - rib_d), Y, Qr, yl, yh, qr(s["xei"]), qr(s["xw"]), dn_roof, "conc")

    def column(yl, yh, part="column"):
        B.rect(part, (s["xc1"], 0, 0), Y, Z, yl, yh, -SKIRT, CLEAR, X, "wall")
        B.rect(part, (s["xc0"], 0, 0), Y, Z, yl, yh, -SKIRT, CLEAR, NX, "wall")
        B.rect(part, (0, yl, 0), X, Z, s["xc0"], s["xc1"], -SKIRT, CLEAR, NY, "wall")
        B.rect(part, (0, yh, 0), X, Z, s["xc0"], s["xc1"], -SKIRT, CLEAR, Y, "wall")

    def parapet(ya, yb, cap_lo, cap_hi):
        B.rect("parapet", (s["xp1"], 0, 0), Y, Z, ya, yb, -0.5, PAR_H, X, "wall")
        B.rect("parapet", (s["xp0"], 0, 0), Y, Z, ya, yb, -SKIRT, PAR_H, NX, "wall")
        B.rect("parapet", (0, 0, PAR_H), Y, X, ya, yb, s["xp0"], s["xp1"], Z, "conc")
        if cap_lo:
            B.rect("parapet", (0, ya, 0), X, Z, s["xp0"], s["xp1"], -SKIRT, PAR_H, NY, "wall")
        if cap_hi:
            B.rect("parapet", (0, yb, 0), X, Z, s["xp0"], s["xp1"], -SKIRT, PAR_H, Y, "wall")

    def end_caps(ye, out, portal=False):
        O = (0, ye, 0)
        B.face("end_cap", O, X, Z, [(s["xe0"], CLEAR), (s["xei"], CLEAR), (s["xei"], ztop(s, s["xei"])),
                                     (s["xe0"], s["ztop0"])], out, "conc")
        B.face("end_cap", O, X, Z, [(s["xei"], zsof(s, s["xei"])), (s["xw"], zsof(s, s["xw"])),
                                     (s["xw"], ztop(s, s["xw"])), (s["xei"], ztop(s, s["xei"]))], out, "conc")
        if portal:
            B.face("end_cap", O, X, Z, [(s["xei"], zsof(s, s["xei"]) - rib_d), (s["xw"], zsof(s, s["xw"]) - rib_d),
                                         (s["xw"], zsof(s, s["xw"])), (s["xei"], zsof(s, s["xei"]))], out, "conc")
            return
        B.face("end_cap", O, X, Z, [(s["xw"], -SKIRT), (s["xb"], -SKIRT), (s["xb"], s["zb"]),
                                     (s["xw"], ztop(s, s["xw"]))], out, "wall")
        B.face("end_cap", O, X, Z, [(s["xb"], -SKIRT), (s["x_bskirt"], -SKIRT), (s["xb"], s["zb"])], out, "earth")

    for yc in cols:
        rib(yc, rib_w)
        column(yc - s["col"] / 2.0, yc + s["col"] / 2.0)
    # parapet between the columns (its ends die into the columns; module ends get a cap)
    edges = [y0] + [v for yc in cols for v in (yc - s["col"] / 2.0, yc + s["col"] / 2.0)]
    edges += [y1 - PIER] if end else [y1]
    for i in range(0, len(edges), 2):
        parapet(edges[i], edges[i + 1], cap_lo=(i == 0), cap_hi=(i + 2 >= len(edges) and not end))
    end_caps(y0, NY)
    if not end:
        end_caps(y1, Y)
    else:
        # portal: pier, lintel, the end faces of the edge beam / slab / lintel, the wing wall
        column(y1 - PIER, y1, part="pier")
        rib(y1 - PIER / 2.0, PIER, faces=("lo",))
        end_caps(y1, Y, portal=True)
        wt = s["wall_t"]
        ya, yb = y1, y1 + wt
        zw_top = ztop(s, s["xw"]) + COPE
        wing = [(s["xw"], -SKIRT), (s["x_wtoe"], -SKIRT), (s["xb"], s["zb"] + COPE), (s["xw"], zw_top)]
        B.face("wing", (0, yb, 0), X, Z, wing, Y, "wall")
        B.face("wing", (0, ya, 0), X, Z, [(s["xw"], ztop(s, s["xw"])), (s["xb"], s["zb"]), (s["xb"], s["zb"] + COPE),
                                         (s["xw"], zw_top)], NY, "conc")
        B.face("wing", (0, ya, 0), X, Z, [(s["xb"], s["zb"]), (s["x_bskirt"], -SKIRT), (s["x_wtoe"], -SKIRT),
                                         (s["xb"], s["zb"] + COPE)], NY, "conc")
        B.rect("wing", (0, 0, ztop(s, 0.0) + COPE), Y, Qr, ya, yb, qr(s["xw"]), qr(s["xb"]), up_roof, "conc")
        B.rect("wing", (s["xb"], 0, s["zb"] + COPE), Y, Qb, ya, yb, 0.0, (s["zb"] + COPE + SKIRT) / s["bsin"],
               (s["bsin"], 0.0, s["bcos"]), "conc")
        B.rect("wing", (s["xw"], 0, 0), Y, Z, ya, yb, -SKIRT, zw_top, NX, "wall")

    obj = PF.geo_object(B.G)
    PF.finish_object(obj, 40.0)
    return obj, s, B.parts


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def density(obj):
    """px/m per face (faces >= 0.05 m2): sqrt(uv area px2 / area m2)."""
    me = obj.data
    uv = me.uv_layers.active.data
    out = []
    for p in me.polygons:
        if p.area < 0.05:
            continue
        pts = [uv[li].uv for li in p.loop_indices]
        a = 0.0
        for i in range(len(pts)):
            a += pts[i].x * pts[(i + 1) % len(pts)].y - pts[(i + 1) % len(pts)].x * pts[i].y
        out.append(math.sqrt(abs(0.5 * a) * A * A / p.area))
    out.sort()
    return {"min": round(out[0], 1), "median": round(out[len(out) // 2], 1), "max": round(out[-1], 1)}


# --------------------------------------------------------------------------------------
# Texture sheet
# --------------------------------------------------------------------------------------

def _load(path, data=False):
    img = bpy.data.images.load(path)
    if data:
        img.colorspace_settings.name = "Non-Color"
    w, h = img.size
    buf = np.empty(w * h * 4, np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape(h, w, 4)


def _resample(src, out_h, out_w):
    """Periodic box prefilter + bilinear resample of a tileable map."""
    h, w = src.shape[:2]
    fy, fx = h / out_h, w / out_w
    k = max(1, int(round(min(fy, fx))))
    if k > 1:                     # separable periodic box
        acc = np.zeros_like(src)
        for dy in range(k):
            acc += np.roll(src, -dy, 0)
        src, acc = acc, np.zeros_like(src)
        for dx in range(k):
            acc += np.roll(src, -dx, 1)
        src = acc / (k * k)
    ys = (np.arange(out_h) + 0.5) * fy - 0.5 * k
    xs = (np.arange(out_w) + 0.5) * fx - 0.5 * k
    y0 = np.floor(ys).astype(int)
    x0 = np.floor(xs).astype(int)
    ty = (ys - y0)[:, None, None]
    tx = (xs - x0)[None, :, None]
    a = src[np.ix_(y0 % h, x0 % w)]
    b = src[np.ix_(y0 % h, (x0 + 1) % w)]
    c = src[np.ix_((y0 + 1) % h, x0 % w)]
    d = src[np.ix_((y0 + 1) % h, (x0 + 1) % w)]
    return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty


def _smooth(x, a, b):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def _groove(d, w):
    return np.clip(1.0 - np.abs(d) / w, 0.0, 1.0) ** 2


def concrete_swatch(tex_root):
    """(rgb, smooth, nu, nv) of one 2 x 2 m concrete period at CONC_PPM."""
    base = os.path.join(tex_root, "Concrete034", "Concrete034_1K-JPG_")
    col = _load(base + "Color.jpg")[..., :3]
    nrm = _load(base + "NormalGL.jpg", data=True)[..., :3]
    rough = _load(base + "Roughness.jpg", data=True)[..., :1]
    tw, th = int(CONC_PPM * 1.0), int(CONC_PPM * 0.5)           # the scan (1.1 x 0.55 m) at 1.0 x 0.5 m
    col = np.tile(_resample(col, th, tw), (CELL // th, CELL // tw, 1))
    nrm = np.tile(_resample(nrm, th, tw), (CELL // th, CELL // tw, 1))
    rough = np.tile(_resample(rough, th, tw), (CELL // th, CELL // tw, 1))[..., 0]
    lum = col @ np.array((0.2126, 0.7152, 0.0722), np.float32)
    rel = lum / max(1e-6, float(lum.mean())) - 1.0
    mott = PF.periodic_field(CELL, CELL, CONC_T, CONC_T, 0.25, 2.0, 1.0, SEED + 1)
    Xs, Ys = np.meshgrid((np.arange(CELL) + 0.5) / CONC_PPM, (np.arange(CELL) + 0.5) / CONC_PPM)
    # formwork: vertical joints every 2.0 m (s = 0), horizontal every 1.0 m, four tie holes per period
    ds = np.minimum(Xs, CONC_T - Xs)
    dq = np.minimum(np.abs(Ys - 1.0), np.minimum(Ys, CONC_T - Ys))
    H = -0.006 * _groove(ds, 0.0125) - 0.005 * _groove(dq, 0.0125)
    tie = np.zeros_like(H)
    for tx, ty in TIES:
        tie = np.maximum(tie, _groove(np.hypot(Xs - tx, Ys - ty), 0.016))
    H -= 0.010 * tie
    gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) * CONC_PPM / 2.0
    gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) * CONC_PPM / 2.0
    nu = 0.8 * (nrm[..., 0] * 2 - 1) - gx
    nv = 0.8 * (nrm[..., 1] * 2 - 1) - gy
    shade = 1.0 + 0.30 * rel + 0.035 * mott - 0.04 * np.maximum(_groove(ds, 0.0125), _groove(dq, 0.0125)) - 0.12 * tie
    rgb = np.asarray(CONC_SRGB, np.float32)[None, None, :] * shade[..., None]
    smooth = CONC_SMOOTH + 0.06 * (float(rough.mean()) - rough)
    return rgb, smooth, nu, nv


def earth_swatch(tex_root):
    base = os.path.join(tex_root, "Rock030", "Rock030_2K-PNG_")
    col = _load(base + "Color.png")[..., :3]
    nrm = _load(base + "NormalGL.png", data=True)[..., :3]
    t = int(EARTH_PPM * 2.0)                                     # Rock030 grain at 2.0 m, twice per 4 m period
    col = np.tile(_resample(col, t, t), (2, 2, 1))
    nrm = np.tile(_resample(nrm, t, t), (2, 2, 1))
    lum = col @ np.array((0.2126, 0.7152, 0.0722), np.float32)
    rel = lum / max(1e-6, float(lum.mean())) - 1.0
    patch = PF.periodic_field(CELL, CELL, EARTH_T, EARTH_T, 0.4, 3.0, 1.2, SEED + 2)
    # critique 1: full-strength patches tiled as a 4 m wallpaper at 100-300 m. Half-strength, soft-edged patches
    grass = 0.5 * _smooth(patch, -0.3, 0.6)[..., None]
    rgb = (np.asarray(EARTH_SRGB, np.float32) * (1 - grass) + np.asarray(GRASS_SRGB, np.float32) * grass)
    mott = PF.periodic_field(CELL, CELL, EARTH_T, EARTH_T, 0.15, 1.0, 1.0, SEED + 3)
    rgb = rgb * (1.0 + 0.22 * rel + 0.03 * mott)[..., None]
    nu = 0.6 * (nrm[..., 0] * 2 - 1)
    nv = 0.6 * (nrm[..., 1] * 2 - 1)
    return rgb, EARTH_SMOOTH + 0.03 * mott, nu, nv


def _pad(arr, band):
    """PAD gutters: periodic along u; periodic along v too, or edge-replicated for a band."""
    pw = ((0, 0), (PAD, PAD)) + (((0, 0),) if arr.ndim == 3 else ())
    arr = np.pad(arr, pw, mode="wrap")
    ph = ((PAD, PAD), (0, 0)) + (((0, 0),) if arr.ndim == 3 else ())
    return np.pad(arr, ph, mode="edge" if band else "wrap")


def paint_sheet(tex_root):
    C = PF.Canvas(A)
    C.put((0, 0, A, A), np.asarray(CONC_SRGB, np.float32), CONC_SMOOTH, ctl_r=0.0, ctl_g=0.0)
    rgb, sm, nu, nv = concrete_swatch(tex_root)
    V_ = (np.arange(CELL) + 0.5) / CONC_PPM                      # v in meters (band height)
    U_ = (np.arange(CELL) + 0.5) / CONC_PPM
    # foot band: v = z. Road spray darkens the foot; a ragged top edge (low-frequency along u)
    # critique 2: a fine ragged edge read as a barcode on the columns at 30 m. Splash height varies over 0.3-1.5 m only
    rag = PF.periodic_field(1, CELL, CONC_T, 1.0, 0.3, 1.5, 0.8, SEED + 4)[0]
    fade = 1.0 - _smooth(V_[:, None] + 0.25 * rag[None, :], 0.15, 1.7)
    foot = rgb * (1.0 - FOOT_DARK * fade)[..., None]
    foot = foot * (1.0 - fade[..., None] + fade[..., None] * np.asarray(FOOT_TINT, np.float32))
    # drip band: v = depth under the roof edge. Critique 2: dense 6-30 cm streaks read as icicles / a barcode on the
    # fascia at 30 m. Now a few soft 15-60 cm streaks (>= 36 texels), of varying length
    st = PF.periodic_field(1, CELL, CONC_T, 1.0, 0.15, 0.6, 0.6, SEED + 5)[0]
    ln = PF.periodic_field(1, CELL, CONC_T, 1.0, 0.2, 1.2, 0.8, SEED + 6)[0]
    streak = _smooth(st, 0.2, 0.8)[None, :]
    length = (0.5 + 0.9 * (0.5 + 0.5 * ln))[None, :]
    drip = streak * (1.0 - _smooth(V_[:, None] / length, 0.3, 1.0))
    top = 1.0 - _smooth(V_[:, None], 0.0, 0.35)                 # a soft wet line right under the edge
    dk = np.clip(DRIP_DARK * drip + 0.08 * top, 0.0, 0.35)
    drip_rgb = rgb * (1.0 - dk)[..., None]
    ert = earth_swatch(tex_root)
    for reg, (r, s_, u_, v_), band in (("conc", (rgb, sm, nu, nv), False), ("foot", (foot, sm, nu, nv), True),
                                       ("drip", (drip_rgb, sm - 0.04 * dk, nu, nv), True), ("earth", ert, False)):
        x0, y0 = REGIONS[reg]
        size = CELL + 2 * PAD
        C.put((x0, y0, size, size), _pad(r, band), _pad(s_, band), nu=_pad(u_, band), nv=_pad(v_, band),
              ctl_r=0.0, ctl_g=0.0)
    del U_
    return C.maps()


def write_sheet(asset_dir, name, maps):
    os.makedirs(asset_dir, exist_ok=True)
    for suffix, (arr, is_data) in maps.items():
        cs2_asset._write_png_raw(os.path.join(asset_dir, f"{name}_{suffix}.png"), f"{name}_{suffix}", arr, A, is_data)


# --------------------------------------------------------------------------------------
# Previews
# --------------------------------------------------------------------------------------

VIEW_DIRS = (("three_quarter", (-0.9, -1.0, 0.55)), ("valley", (-1.0, -0.12, 0.12)), ("uphill", (1.0, -0.25, 0.45)),
             ("along", (-0.12, -1.0, 0.10)), ("top", (-0.05, -0.08, 1.0)), ("under", None))


def _lin(rgb):
    return [float(c) for c in (np.asarray(rgb, np.float32) ** 2.2)] + [1.0]


def flat_material(rig, name, srgb, rough=0.8, alpha=1.0):
    mat = rig.track_data(bpy.data.materials, bpy.data.materials.new(name))
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = _lin(srgb)
    bsdf.inputs["Roughness"].default_value = rough
    if alpha < 1.0:
        bsdf.inputs["Alpha"].default_value = alpha
    return mat


def noise_material(rig, name, srgb, scale, var=0.06, bump=0.25, rough=0.85):
    """World-space noise in color and bump (terrain, snow debris)."""
    mat = rig.track_data(bpy.data.materials, bpy.data.materials.new(name))
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = scale
    noise.inputs["Detail"].default_value = 6.0
    nt.links.new(geo.outputs["Position"], noise.inputs["Vector"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    lin = _lin(srgb)[:3]
    ramp.color_ramp.elements[0].position, ramp.color_ramp.elements[1].position = 0.3, 0.7
    ramp.color_ramp.elements[0].color = [c * (1 - var) for c in lin] + [1.0]
    ramp.color_ramp.elements[1].color = [min(1.0, c * (1 + var)) for c in lin] + [1.0]
    nt.links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
    bp = nt.nodes.new("ShaderNodeBump")
    bp.inputs["Strength"].default_value = bump
    nt.links.new(noise.outputs["Fac"], bp.inputs["Height"])
    nt.links.new(bp.outputs["Normal"], bsdf.inputs["Normal"])
    bsdf.inputs["Roughness"].default_value = rough
    return mat


def _mesh_obj(rig, name, verts, faces, mat):
    me = rig.track_data(bpy.data.meshes, bpy.data.meshes.new(name))
    me.from_pydata(verts, [], faces)
    me.update()
    for p in me.polygons:
        p.use_smooth = True
    o = rig.track(bpy.data.objects.new(name, me))
    bpy.context.collection.objects.link(o)
    me.materials.append(mat)
    return o


def _box(rig, name, c, size, mat, rot_z=0.0):
    hx, hy, hz = size[0] / 2, size[1] / 2, size[2] / 2
    vs = [(x, y, z) for x in (-hx, hx) for y in (-hy, hy) for z in (0.0, size[2])]
    fs = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    o = _mesh_obj(rig, name, vs, fs, mat)
    for p in o.data.polygons:
        p.use_smooth = False
    o.location = c
    o.rotation_euler = (0, 0, rot_z)
    del hz
    return o


def _grid(paths, cols, out):
    import cs2_preview as P
    imgs = [P._load_rgba(p) for p in paths]
    h, w = imgs[0].shape[:2]
    rows = (len(imgs) + cols - 1) // cols
    sheet = np.ones((rows * h + (rows - 1) * 6, cols * w + (cols - 1) * 6, 4), np.float32)
    for i, im in enumerate(imgs):
        r, c = divmod(i, cols)
        r = rows - 1 - r          # pixel rows run bottom-up: the first view row goes on top
        sheet[r * (h + 6): r * (h + 6) + h, c * (w + 6): c * (w + 6) + w] = im
    P._write_rgba(out, sheet)
    return out


def module_views(prefab, obj, s, tex_dir, tex_name, out_dir, samples):
    import cs2_preview as P
    rig = P._Rig(obj, samples)
    paths = []
    try:
        cam = P._make_camera(rig)
        P._make_world(rig, **P.NOON)
        gnd = P._make_ground(rig)
        gnd.scale = (max(1.0, 260.0 / P.GROUND_SIZE_M),) * 2 + (1.0,)
        gnd.location.z = -0.01
        P._assign(obj, P._pbr_material(rig, tex_dir, tex_name, None))
        # a 1.8 m person and a 4 m truck box under the roof for scale
        _box(rig, "ref_person", (s["xc1"] + 1.0, -1.0, 0.0), (0.5, 0.35, 1.8), flat_material(rig, "ref_p", (0.10, 0.12, 0.20)))
        _box(rig, "ref_truck", (-1.6, MODULES[prefab]["L"] / 2.0 - 2.0, 0.0), (2.5, 9.0, 4.0),
             flat_material(rig, "ref_t", (0.80, 0.80, 0.78), 0.5))
        res = (900, 640)
        for vname, vdir in VIEW_DIRS:
            rig.scene.render.resolution_x, rig.scene.render.resolution_y = res
            if vdir is None:      # road level inside, looking along the road
                cam.data.lens = 12.0 / math.tan(math.radians(70.0) / 2.0)
                cam.location = V((1.6, -MODULES[prefab]["L"] / 2.0 - 8.0, 1.6))
                cam.rotation_euler = (V((-1.0, 6.0, 3.2)) - cam.location).to_track_quat("-Z", "Y").to_euler()
            else:
                P._frame(cam, obj, vdir, res)
            p = os.path.join(out_dir, f"{mesh_name(prefab)}_{vname}.png")
            paths.append(P._render(rig, p, engine="EEVEE"))
    finally:
        rig.restore()
    sheet = _grid(paths, 3, os.path.join(out_dir, f"{mesh_name(prefab)}_views.png"))
    for p in paths:
        os.remove(p)
    return sheet


# ---- the context scene: a mountain road, a chain of modules, the hill above, an avalanche runout -----------------------

CHAINS = {
    "S": (("SkiSnowShedSEnd2", -21.0), ("SkiSnowShedS24", -6.0), ("SkiSnowShedS12", 12.0), ("SkiSnowShedSEnd1", 21.0)),
    "M": (("SkiSnowShedMEnd2", -15.0), ("SkiSnowShedM24", 0.0), ("SkiSnowShedMEnd1", 15.0)),
}
HILL_DEG = 32.0
FILL_DEG = 12.0
VALLEY_DEG = 28.0
SEASONS = ("winter", "shoulder", "summer")


def add_engine_snow(mat):
    """Stand-in for the engine's prop snow in deep winter (prop-weathering.md 1.2: a flat white layer on every object
    instance while the global temperature is <= 0). Up-facing faces go white; the falloff on slopes is unverified."""
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    link = next(lk for lk in nt.links if lk.to_socket == bsdf.inputs["Base Color"])
    src = link.from_socket
    nt.links.remove(link)
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(geo.outputs["Normal"], sep.inputs["Vector"])
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value, mr.inputs["From Max"].default_value = 0.55, 0.80
    nt.links.new(sep.outputs["Z"], mr.inputs["Value"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    nt.links.new(mr.outputs["Result"], mix.inputs["Factor"])
    nt.links.new(src, mix.inputs[6])
    mix.inputs[7].default_value = _lin((0.90, 0.92, 0.95))
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])
    return mat


def terrain_z(s, x, y, half_len, wing_t):
    """The owner's sculpt: a road bench, the valley falling away, the hill. Over the gallery the hill comes down to the
    roof's back edge (backfilled); past the wing walls the natural cut slope starts at the road edge."""
    th = math.tan(math.radians(HILL_DEG))
    road_edge = s["road"] / 2.0 + 1.0
    natural = max(0.0, (x - road_edge) * th)
    z = natural
    if x >= s["xw"]:
        # the backfill: from the roof's back edge up at FILL_DEG until it meets the hill; past the wing walls it falls
        # away along the road at the backfill angle
        fill = s["zb"] + max(0.0, x - s["xb"]) * math.tan(math.radians(FILL_DEG))
        fill -= max(0.0, abs(y) - (half_len + wing_t)) * math.tan(math.radians(BERM_DEG))
        z = max(natural, fill)
    bench_valley = s["xc0"] - 1.0
    if x < bench_valley:
        z = -(bench_valley - x) * math.tan(math.radians(VALLEY_DEG))
    return z


def _noise2(x, y, seed):
    return (math.sin(0.21 * x + 1.7 * seed) * math.cos(0.17 * y - 0.6 * seed) + 0.5 * math.sin(0.53 * x - 0.37 * y + seed)
            + 0.25 * math.sin(1.13 * x + 0.91 * y + 2.0 * seed)) / 1.75


def build_terrain(rig, s, half_len, mat, x_rng=(-90.0, 110.0), y_rng=(-130.0, 130.0), step=0.5):
    xs = np.arange(x_rng[0], x_rng[1] + 1e-6, step)
    ys = np.arange(y_rng[0], y_rng[1] + 1e-6, step)
    # coarser away from the road
    xs = np.array([x for x in xs if abs(x) < 45 or abs(round(x / 2.0) * 2.0 - x) < 1e-6])
    ys = np.array([y for y in ys if abs(y) < half_len + 15 or abs(round(y / 2.0) * 2.0 - y) < 1e-6])
    verts = []
    for y in ys:
        for x in xs:
            z = terrain_z(s, float(x), float(y), half_len, s["wall_t"])
            if abs(x) > 14 or abs(y) > half_len + 3:
                z += 0.35 * _noise2(float(x), float(y), 3) * min(1.0, (abs(x) - 10) / 20 if abs(x) > 10 else 0.0)
            verts.append((float(x), float(y), z - 0.02))
    nx = len(xs)
    faces = [(j * nx + i, j * nx + i + 1, (j + 1) * nx + i + 1, (j + 1) * nx + i)
             for j in range(len(ys) - 1) for i in range(nx - 1)]
    return _mesh_obj(rig, "ctx_terrain", verts, faces, mat)


def build_road(rig, s, mats, length=260.0):
    """A vanilla-width road: 5 m sidewalks and 3 m (S) / 3 + 4 m (M) lanes, dashed center line."""
    objs = []
    hw = s["road"] / 2.0
    side = 5.0
    L2 = length / 2.0
    objs.append(_box(rig, "ctx_asphalt", (0, 0, -0.2), (2 * (hw - side), length, 0.22), mats["asphalt"]))
    for sg in (-1, 1):
        objs.append(_box(rig, f"ctx_walk{sg}", (sg * (hw - side / 2.0), 0, -0.2), (side, length, 0.35), mats["walk"]))
        objs.append(_box(rig, f"ctx_edge{sg}", (sg * (hw - side - 0.25), 0, 0.0), (0.12, length, 0.025), mats["paint"]))
    y = -L2
    while y < L2:
        objs.append(_box(rig, f"ctx_dash{int(y)}", (0, y + 1.5, 0.0), (0.15, 3.0, 0.025), mats["paint"]))
        y += 9.0
    return objs


def build_runout(rig, s, half_len, mat, half_w=13.0):
    """Avalanche debris: down the hill, over the roof, off the valley edge and down the slope below. Nothing under the roof."""
    xs = np.arange(-50.0, 60.0 + 1e-6, 0.5)
    ys = np.arange(-half_w - 4.0, half_w + 4.0 + 1e-6, 0.5)
    verts, idx = [], {}
    for j, y in enumerate(ys):
        for i, x in enumerate(xs):
            edge = half_w + 2.5 * _noise2(float(x) * 1.5, 0.0, 7) - (0.03 * max(0.0, x - 20.0))
            m = float(_smooth(np.float64(edge - abs(y)), 0.0, 2.5))
            if m <= 0.0:
                continue
            on_roof = s["xe0"] <= x <= s["xb"]
            base = ztop(s, x) if on_roof else terrain_z(s, float(x), float(y), half_len, s["wall_t"])
            toe = 1.0 + 1.2 * float(_smooth(np.float64(-x), 12.0, 30.0))
            t = m * (0.35 + 0.35 * (0.5 + 0.5 * _noise2(float(x) * 2.1, float(y) * 2.3, 11))) * toe
            if x < s["xe0"] and x > s["xe0"] - 1.5:
                continue      # the curtain falls clear of the edge beam
            idx[(i, j)] = len(verts)
            verts.append((float(x), float(y), base + t))
    faces = []
    for (i, j), a in idx.items():
        b, c, d = idx.get((i + 1, j)), idx.get((i + 1, j + 1)), idx.get((i, j + 1))
        if None not in (b, c, d):
            faces.append((a, b, c, d))
    return _mesh_obj(rig, "ctx_runout", verts, faces, mat)


def context_shots(built, cls, out_dir, samples, runout_too=True, season="winter"):
    summer = season == "summer"
    import cs2_preview as P
    s = section(cls)
    chain = CHAINS[cls]
    first = built[chain[0][0]][0]
    for o, *_r in built.values():
        o.hide_render = True
    rig = P._Rig(first, samples)
    first.hide_render = True
    saved_rot = P.SKY_ROTATION_DEG
    P.SKY_ROTATION_DEG = -40.0         # sun from the valley side: the open columns face the light
    written = []
    try:
        cam = P._make_camera(rig)
        P._make_world(rig, **P.NOON)
        tex_dir, tex_name = built[OWNER][1], mesh_name(OWNER)
        mat = P._pbr_material(rig, tex_dir, tex_name, None, mat_name="ShedA_ctx")
        if season == "winter":
            add_engine_snow(mat)
        half_len = 0.0
        for prefab, yc in chain:
            obj = built[prefab][0]
            me = obj.data.copy()
            rig.track_data(bpy.data.meshes, me)
            me.materials.clear()
            me.materials.append(mat)
            o = rig.track(bpy.data.objects.new(f"ctx_{prefab}", me))
            bpy.context.collection.objects.link(o)
            o.location = (0.0, yc, 0.0)
            half_len = max(half_len, abs(yc) + MODULES[prefab]["L"] / 2.0)
        if summer:
            tmat = noise_material(rig, "ctx_grass", (0.36, 0.40, 0.24), 0.08, var=0.12, bump=0.2)
        else:
            tmat = noise_material(rig, "ctx_snow", (0.90, 0.92, 0.95), 0.45, var=0.03, bump=0.25, rough=0.75)
        build_terrain(rig, s, half_len, tmat)
        mats = {"asphalt": flat_material(rig, "ctx_asph", (0.17, 0.17, 0.18), 0.9),
                "walk": flat_material(rig, "ctx_walk", (0.55, 0.55, 0.53), 0.85),
                "paint": flat_material(rig, "ctx_paint", (0.85, 0.85, 0.82), 0.6)}
        build_road(rig, s, mats)
        lane = 1.5 if cls == "S" else 3.5
        _box(rig, "ctx_truck", (-lane, 4.0, 0.0), (2.5, 10.0, 3.9), flat_material(rig, "ctx_tr", (0.78, 0.78, 0.76), 0.5))
        _box(rig, "ctx_car", (lane, -14.0, 0.0), (1.8, 4.4, 1.45), flat_material(rig, "ctx_car", (0.55, 0.08, 0.07), 0.4))
        _box(rig, "ctx_car2", (lane, 40.0, 0.0), (1.8, 4.4, 1.45), flat_material(rig, "ctx_car2", (0.12, 0.20, 0.40), 0.4))
        _box(rig, "ctx_person", (s["road"] / 2.0 - 1.5, -8.0, 0.0), (0.5, 0.35, 1.8),
             flat_material(rig, "ctx_pp", (0.12, 0.14, 0.24)))
        res = (1600, 900)
        rig.scene.render.resolution_x, rig.scene.render.resolution_y = res
        tag = f"{cls}_{season}"

        def shot(name, target, direction, dist, fov=45.0):
            cam.data.lens = 12.0 / math.tan(math.radians(fov) / 2.0)
            P._aim(cam, target, direction, dist)
            p = os.path.join(out_dir, f"ShedA_{tag}_{name}.png")
            written.append(P._render(rig, p, engine="EEVEE"))

        def driver(name):
            cam.data.lens = 12.0 / math.tan(math.radians(60.0) / 2.0)
            cam.location = V((1.5 if cls == "S" else 3.5, -half_len - 30.0, 1.6))
            cam.rotation_euler = (V((0.0, 0.0, 3.0)) - cam.location).to_track_quat("-Z", "Y").to_euler()
            p = os.path.join(out_dir, f"ShedA_{tag}_{name}.png")
            written.append(P._render(rig, p, engine="EEVEE"))

        if season != "winter":
            shot("100m", (0, 0, 4.0), (-0.85, -0.55, 0.42), 100.0)
            return written
        driver("30m_driver")
        shot("30m_valley", (0, 0, 4.0), (-0.95, -0.35, 0.25), 30.0, fov=60.0)
        shot("100m", (0, 0, 4.0), (-0.85, -0.55, 0.42), 100.0)
        shot("300m", (0, 0, 4.0), (-0.70, -0.55, 0.75), 300.0)
        shot("game_150m", (0, 0, 2.0), (-0.55, -0.60, 0.78), 150.0)
        if runout_too:
            mat_d = noise_material(rig, "ctx_debris", (0.86, 0.89, 0.95), 1.6, var=0.05, bump=0.6, rough=0.8)
            build_runout(rig, s, half_len, mat_d)
            shot("runout_100m", (0, 0, 4.0), (-0.85, -0.55, 0.42), 100.0)
            shot("runout_300m", (0, 0, 4.0), (-0.70, -0.55, 0.75), 300.0)
            driver("runout_30m_driver")
    finally:
        P.SKY_ROTATION_DEG = saved_rot
        rig.restore()
    return written


# --------------------------------------------------------------------------------------
# Main
# --------------------------------------------------------------------------------------

def clear_scene():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)


def parse_args(argv):
    ap = argparse.ArgumentParser(prog="snow_shed.py")
    ap.add_argument("--out", required=True)
    ap.add_argument("--tex-root", default=os.path.join(HERE, "..", "textures"))
    ap.add_argument("--previews")
    ap.add_argument("--only", nargs="*")
    ap.add_argument("--samples", type=int, default=32)
    ap.add_argument("--no-context", action="store_true")
    ap.add_argument("--no-views", action="store_true")
    return ap.parse_args(argv)


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parse_args(argv)
    t0 = time.time()
    clear_scene()
    out = os.path.abspath(args.out)
    tex_dir = os.path.join(out, mesh_name(OWNER))
    write_sheet(tex_dir, mesh_name(OWNER), paint_sheet(os.path.abspath(args.tex_root)))
    names = args.only or list(MODULES)
    if args.previews and not args.no_context:
        need = {p for c in CHAINS.values() for p, _y in c}
        names = list(dict.fromkeys(list(names) + sorted(need)))
    built, report, fails = {}, {}, []
    for prefab in names:
        obj, s, parts = build_module(prefab)
        tris = tri_count(obj)
        cap = MODULES[prefab]["cap"]
        dims = obj.dimensions
        bb = [obj.matrix_world @ V(c) for c in obj.bound_box]
        report[mesh_name(prefab)] = {
            "class": MODULES[prefab]["cls"], "length_m": MODULES[prefab]["L"], "road_m": s["road"],
            "tris": tris, "cap": cap, "parts_faces": parts, "density_px_m": density(obj),
            "bounds_m": {"x": [round(min(v.x for v in bb), 2), round(max(v.x for v in bb), 2)],
                         "y": [round(min(v.y for v in bb), 2), round(max(v.y for v in bb), 2)],
                         "z": [round(min(v.z for v in bb), 2), round(max(v.z for v in bb), 2)]},
            "clear_height_m": round(min(CLEAR, s["rib_low"]), 2), "roof_deg": s["roof"],
            "roof_top_back_m": round(s["zb"], 2)}
        if tris > cap:
            fails.append(f"{mesh_name(prefab)} {tris} tris > cap {cap}")
        built[prefab] = (obj, tex_dir)
        print(f"[snow_shed] {mesh_name(prefab)}: {tris} tris (cap {cap}), {round(dims.x, 1)} x {round(dims.y, 1)} x "
              f"{round(dims.z, 1)} m, px/m {report[mesh_name(prefab)]['density_px_m']}")
    with open(os.path.join(out, "snow_shed.manifest.json"), "w", encoding="utf-8") as f:
        json.dump({"generator": "assets/blender/snow_shed.py", "letter": LETTER, "texture": f"{A} shared, owner "
                   f"{mesh_name(OWNER)}", "modules": report}, f, indent=2)
    if fails:
        raise RuntimeError("caps: " + "; ".join(fails))
    if args.previews:
        pv = os.path.abspath(args.previews)
        os.makedirs(pv, exist_ok=True)
        if not args.no_views:
            for prefab in (args.only or list(MODULES)):
                obj, tdir = built[prefab]
                print("[snow_shed] views ->", module_views(prefab, obj, section(MODULES[prefab]["cls"]), tdir,
                                                           mesh_name(OWNER), pv, args.samples))
        if not args.no_context:
            for cls in ("S", "M"):
                for p in context_shots(built, cls, pv, args.samples, runout_too=(cls == "S"), season="winter"):
                    print("[snow_shed] context ->", p)
            for season in ("shoulder", "summer"):
                for p in context_shots(built, "S", pv, args.samples, runout_too=False, season=season):
                    print("[snow_shed] context ->", p)
    print(f"PASS snow_shed: {len(built)} modules, " + ", ".join(f"{k} {v['tris']}" for k, v in report.items())
          + f" ({time.time() - t0:.0f} s)")


if __name__ == "__main__":
    main()
