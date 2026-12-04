"""
trail_signs.py - the 1.1 T7 trail sign set, finished art (generation B; A was the first round, never imported). Six small
scenery props that TrailSignSystem stands along the trails (code-placed, never saved). Object prefab names are the code's
(TrailSignRules); the mesh assets carry the generation letter.

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python trail_signs.py -- \
        --out <scratch dir> --export [--only SkiTrailPole ...] [--preview <dir>] [--shots <dir>]

THE SET (prefab-local meters: x lateral, y up, z = the readable side. Origin = post foot on the ground)
    SkiTrailSignCircleB / SquareB / DiamondB / DoubleB   NA difficulty markers. A white board 0.60 x 0.60 m (Double
        0.88 x 0.60), 12 mm thick, center 2.10 m. Charcoal edge frame: a 5 mm chamfer plus an 18 mm painted band and charcoal
        edges, so the white board keeps an outline against snow. Symbol: green circle, blue square, black diamond, two black
        diamonds, printed on BOTH faces (BACK_PRINT; the back reuses the face texels, the post and rails cross it), so trails
        read from below too. Two galvanized bolt heads at the rail heights. Two aluminum backing rails and two galvanized
        clamp collars hold the board to a 60 mm galvanized pipe post (to 2.45 m, black plastic cap).
    SkiTrailSignDiscB   EU pole-top piste marker. A 0.40 m disc (20 segments), 14 mm thick with a steep chamfer, both faces
        plain in the class color (recolor slot 2) inside a white 30 mm rim. A box bracket and a collar hold it to a 50 mm
        pole in the same color (to 2.10 m, disc center 2.0 m). No trail number and no face bolts: the class color carries it.
    SkiTrailPoleB   trail edge pole. 56 mm, 1.90 m body and a 5 cm tip, in the slot-2 color, with a painted fluorescent
        orange top (1.62 m to the tip, 33 cm) over one 8 cm reflective white band: a piste pole, not a road delineator.

FACING
    The readable faces point to Blender -Y = prefab +Z. TrailSignSystem turns a sign with quaternion.RotateY(YawOf(-dir)),
    so prefab +Z faces uphill, toward the skier coming down. Unverified in game until the set is imported.

COLOR (one palette for the set: the hub's difficulty tokens, see HUB_DIFF)
    ControlMask G = slot 2 = m_Colors[1] on the disc faces, the disc pole, the edge pole body. Everything else is painted in
    BaseColor (ControlMask 0). Rows follow TrailSignRules.EuDiscColors / PoleColors order (ROWS below) and store the hub
    tokens; the NA symbols are painted as the tinted result, so both schemes show the same green and blue. Slot 1 and slot 3
    stay at the defaults (no texel uses them). The NA markers carry no ColorProperties.

MATERIALS (BaseColor sRGB as written, MaskMap R metal / A smoothness)
    galvanized steel = the beacon / tower galv set (Metal032 mean), aluminum mill finish (rails), charcoal powder coat, white
    sign sheeting, black plastic, fluorescent orange paint, a near-white tint base under slot 2. Weathering is low-frequency
    only (a 2 % mottle of 16 cells, PIPELINE 5 cm rule). Bolt heads live in the normal map and span >= 6 texels.

UV / ATLAS
    One 512 px set per asset (the texture floor). Every face belongs to an island with one planar frame (or an unrolled
    cylinder). A guillotine packer places the islands at their target px/m times the largest common scale that fits, with
    a 3 px margin painted in the island's own material. Rotation by 90 degrees is allowed (never a mirror).

One LOD on purpose: 24 - 168 tris, below any vanilla prop band's median LOD0; a chain saves nothing.
Deterministic: explicit vertices, packed UVs, numpy maps from a fixed seed. No top-level side effects.
"""

import argparse
import json
import math
import os
import sys

import bmesh
import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset     # noqa: E402
import cs2_validate  # noqa: E402

REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
V = mathutils.Vector

# --------------------------------------------------------------------------------------
# Budgets, atlas
# --------------------------------------------------------------------------------------

LETTER = "B"               # round B (critique 2026-12-04); A was never imported
A = 512                    # px, every map (texture floor 512)
PAD = 3                    # px margin around every island (mip bleed, painted in the island's material)
SCALE_START = 2.5          # the packer tries this common px/m scale first, then shrinks 4 % per step
SEED = 20261204
CAPS = {"board": 120, "disc": 170, "pole": 32}   # disc 160 -> 170 in-round (20 rim segments, under 5 % over)
BACK_PRINT = True          # NA board back carries the face print (white, frame, symbol); False = plain charcoal back


def _s2l(c):
    return (c / 12.92) if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def _l2s(c):
    return c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1.0 / 2.4) - 0.055


# --------------------------------------------------------------------------------------
# Materials (sRGB, metal, smoothness)
# --------------------------------------------------------------------------------------

GALV = ((0.50, 0.53, 0.565), 1.0, 0.57)       # beacon / tower galv set (Metal032 mean)
ALU = ((0.62, 0.63, 0.64), 1.0, 0.48)         # aluminum mill finish (rails only)
CHARCOAL = ((0.11, 0.115, 0.12), 0.0, 0.42)   # powder coat
SHEETING = ((0.86, 0.86, 0.84), 0.0, 0.55)    # white sign sheeting
PLASTIC = ((0.045, 0.045, 0.05), 0.0, 0.35)
TINT_BASE = ((0.94, 0.94, 0.94), 0.0, 0.55)   # under ControlMask G: the row color multiplies it
REFLECT = ((0.84, 0.85, 0.86), 0.0, 0.72)     # reflective tape
ORANGE_TOP = ((1.00, 0.38, 0.04), 0.0, 0.55)  # fluorescent orange pole top (painted, not a color row)

# ONE palette for the set: the hub's difficulty tokens (mod/SkiResortUI/src/hub/hub.module.scss --hubDiff*, the same values
# as trailMapRules.ts MAP_COLOR). The EU rows store them as the slot-2 tint; the NA symbols are painted as the tinted result
# (token x TINT_BASE in linear), so a green circle and a green disc render the same green.
HUB_DIFF = {"green": (76, 175, 80), "blue": (52, 120, 220), "red": (214, 48, 40), "black": (14, 14, 18),
            "route": (240, 130, 20)}
HUB_SRGB = {k: tuple(round(c / 255.0, 4) for c in v) for k, v in HUB_DIFF.items()}
SYMBOL_SRGB = {k: tuple(round(_l2s(_s2l(c) * _s2l(TINT_BASE[0][0])), 4) for c in HUB_SRGB[k])
               for k in ("green", "blue", "black")}

# Color rows (sRGB as the prefab stores them). Order = TrailSignRules.EuDiscColors / PoleColors.
EU_ROWS = (("Green", HUB_SRGB["green"]), ("Blue", HUB_SRGB["blue"]), ("Red", HUB_SRGB["red"]),
           ("Black", HUB_SRGB["black"]), ("Route", HUB_SRGB["route"]))
NA_POLE_ROW = ("NaPole", (1.00, 0.42, 0.15))                      # PIPELINE's sRGB orange (safety, not a rating)
ROWS = {"SkiTrailSignDisc": EU_ROWS, "SkiTrailPole": (NA_POLE_ROW,) + EU_ROWS}
SLOT1_DEFAULT = (0.25, 0.26, 0.275)

# --------------------------------------------------------------------------------------
# Geometry constants (meters, Blender Z up, readable side -Y)
# --------------------------------------------------------------------------------------

# NA boards (round B: 0.60 m, center 2.10 m, 12 mm HDPE-style board)
POST_R, POST_TOP, POST_N = 0.030, 2.45, 8
PLATE_H, PLATE_T, PLATE_C, PLATE_ZC = 0.60, 0.012, 0.005, 2.10
FRAME_W = 0.018            # painted band from the outer edge (the 5 mm chamfer lies inside it)
RAIL_DZ, RAIL_H = 0.245, 0.050
CLAMP_R, CLAMP_H, CLAMP_N = 0.037, 0.060, 6
BOLT_R = 0.011
POST_APO = POST_R * math.cos(math.pi / POST_N)   # flat-to-axis distance (a flat faces -Y)
PLATE_YB = -(POST_APO + 0.022)                   # board back (rails fill 22 mm to the post flat)
PLATE_YF = PLATE_YB - PLATE_T
SYMBOLS = {"circle": dict(r=0.19), "square": dict(h=0.17), "diamond": dict(d=0.21),
           "double": dict(d=0.18, dx=0.20)}

# EU disc (round B: center 2.0 m, 20 segments, steep 63 deg chamfer: sharp to the face, smooth into the rim)
DPOLE_R, DPOLE_TOP, DPOLE_N = 0.025, 2.10, 8
DISC_R, DISC_T, DISC_ZC, DISC_N = 0.20, 0.014, 2.00, 20
DISC_C, DISC_CD = 0.004, 0.008       # chamfer radial inset, chamfer depth
DISC_RIM = 0.030
DPOLE_APO = DPOLE_R * math.cos(math.pi / DPOLE_N)
DISC_YB = -(DPOLE_APO + 0.016)
DISC_YF = DISC_YB - DISC_T
BRACKET = dict(hx=0.030, hz=0.060)
COLLAR_R, COLLAR_H, COLLAR_N = 0.031, 0.080, 6
DISC_SHARP_DEG = 50.0      # disc build shades at 50: face / chamfer (63) sharp, chamfer / rim (27) and 18 deg facets smooth

# Edge pole (round B: piste pole head = an orange top and one reflective band; 56 mm kept)
POLE_R, POLE_BODY, POLE_TIP, POLE_N = 0.028, 1.90, 1.95, 8
POLE_BANDS = ((1.54, 1.62, REFLECT), (1.62, 1.95, ORANGE_TOP))   # the tip is orange too: a 33 cm top

ASSETS = {
    "SkiTrailSignCircle": dict(kind="board", symbol="circle", color="green", W=0.60),
    "SkiTrailSignSquare": dict(kind="board", symbol="square", color="blue", W=0.60),
    "SkiTrailSignDiamond": dict(kind="board", symbol="diamond", color="black", W=0.60),
    "SkiTrailSignDouble": dict(kind="board", symbol="double", color="black", W=0.88),
    "SkiTrailSignDisc": dict(kind="disc"),
    "SkiTrailPole": dict(kind="pole"),
}


def mesh_name(prefab):
    return prefab + LETTER


# --------------------------------------------------------------------------------------
# Islands + parts
# --------------------------------------------------------------------------------------

class Island:
    """A set of faces that share one 2-D parameterization (s, q) in meters, one material and one target px/m."""

    def __init__(self, key, mat, ppm, normal=None):
        self.key, self.mat, self.ppm = key, mat, float(ppm)
        self.frame = None
        if normal is not None:
            n = V(normal).normalized()
            b = V((0.0, 0.0, 1.0))
            if abs(n.z) > 0.9:
                b = V((0.0, 1.0, 0.0)) if n.z > 0 else V((0.0, -1.0, 0.0))
            b = (b - n * b.dot(n)).normalized()
            t = b.cross(n)                     # t x b = n: CCW seen from outside stays CCW in (s, q)
            self.frame = (t, b, n)
        self.st = []                           # every corner's (s, q), for the extents
        self.place = None                      # (x0, y0, w, h, rot) px
        self.k = None                          # px per meter after packing

    def extents(self):
        a = np.array(self.st)
        return float(a[:, 0].min()), float(a[:, 0].max()), float(a[:, 1].min()), float(a[:, 1].max())


def _newell(pts):
    n = V((0.0, 0.0, 0.0))
    for i, p in enumerate(pts):
        q = pts[(i + 1) % len(pts)]
        n.x += (p.y - q.y) * (p.z + q.z)
        n.y += (p.z - q.z) * (p.x + q.x)
        n.z += (p.x - q.x) * (p.y + q.y)
    return n


class Part:
    def __init__(self, name):
        self.name = name
        self.verts = []
        self.faces = []                        # (idx tuple, island, [(s, q)])

    def v(self, p):
        self.verts.append(tuple(float(c) for c in p))
        return len(self.verts) - 1

    def face(self, idx, isl, out, st=None):
        """Add a face. `out` is the outward direction. A planar face (st None) flips its vertex order to agree and takes
        (s, q) from the island frame. A face with explicit st must already agree (else the UVs would mirror): raises."""
        idx = tuple(idx)
        pts = [V(self.verts[i]) for i in idx]
        n = _newell(pts)
        if n.dot(V(out)) <= 0.0:
            if st is not None:
                raise RuntimeError(f"{self.name}: face {idx} winds inward with explicit UVs")
            idx, pts = tuple(reversed(idx)), list(reversed(pts))
        if st is None:
            t, b, fn = isl.frame
            if _newell(pts).dot(fn) <= 0.0:
                raise RuntimeError(f"{self.name}: face {idx} faces away from island {isl.key}")
            st = [(p.dot(t), p.dot(b)) for p in pts]
        isl.st.extend(st)
        self.faces.append((idx, isl, list(st)))


def _basis(axis):
    """(e1, e2) with e1 x e2 = axis (azimuth runs CCW about the axis)."""
    a = V(axis).normalized()
    if abs(a.z) > 0.9:
        e1 = V((1.0, 0.0, 0.0)) if a.z > 0 else V((0.0, 1.0, 0.0))
    else:
        e1 = V((0.0, 0.0, 1.0))
    e1 = (e1 - a * e1.dot(a)).normalized()
    e2 = a.cross(e1)
    return e1, e2


def cylinder(part, center, axis, r, h0, h1, n, side_isls, cap_top=None, cap_bot=None, phase=None, tip=None):
    """Tube about `axis` from h0 to h1. `side_isls`: one island, or several to split the unrolled strip (long tubes).
    `tip`: (h_tip, island) closes the top with a cone instead of a flat cap."""
    a = V(axis).normalized()
    e1, e2 = _basis(a)
    c = V(center)
    ph = math.pi / n if phase is None else phase

    def ring(h):
        return [part.v(c + a * h + r * (math.cos(ph + 2 * math.pi * i / n) * e1 + math.sin(ph + 2 * math.pi * i / n) * e2))
                for i in range(n)]

    b, t = ring(h0), ring(h1)
    side_isls = side_isls if isinstance(side_isls, (list, tuple)) else [side_isls]
    per = int(math.ceil(n / len(side_isls)))
    arc = 2.0 * math.pi * r / n
    for i in range(n):
        j = (i + 1) % n
        isl = side_isls[i // per]
        u0 = (i - (i // per) * per) * arc
        mid = ph + 2 * math.pi * (i + 0.5) / n
        out = math.cos(mid) * e1 + math.sin(mid) * e2
        part.face((b[i], b[j], t[j], t[i]), isl, out, st=[(u0, h0), (u0 + arc, h0), (u0 + arc, h1), (u0, h1)])
    if tip is not None:
        h_tip, isl = tip
        apex = part.v(c + a * h_tip)
        slant = math.hypot(r, h_tip - h1)
        for i in range(n):
            j = (i + 1) % n
            mid = ph + 2 * math.pi * (i + 0.5) / n
            out = math.cos(mid) * e1 + math.sin(mid) * e2 + a * (r / max(1e-6, h_tip - h1))
            part.face((t[i], t[j], apex), isl, out, st=[(i * arc, 0.0), ((i + 1) * arc, 0.0), ((i + 0.5) * arc, slant)])
    elif cap_top is not None:
        part.face(t, cap_top, a)
    if cap_bot is not None:
        part.face(b, cap_bot, -a)
    return b, t


def box(part, lo, hi, isl_of, skip=()):
    """Axis box. `isl_of(dir_name)` gives each face's island. `skip`: face names to leave open."""
    x0, y0, z0 = lo
    x1, y1, z1 = hi
    c = {}
    for i, x in enumerate((x0, x1)):
        for j, y in enumerate((y0, y1)):
            for k, z in enumerate((z0, z1)):
                c[(i, j, k)] = part.v((x, y, z))
    faces = {
        "-x": ([c[(0, 0, 0)], c[(0, 1, 0)], c[(0, 1, 1)], c[(0, 0, 1)]], (-1, 0, 0)),
        "+x": ([c[(1, 0, 0)], c[(1, 1, 0)], c[(1, 1, 1)], c[(1, 0, 1)]], (1, 0, 0)),
        "-y": ([c[(0, 0, 0)], c[(1, 0, 0)], c[(1, 0, 1)], c[(0, 0, 1)]], (0, -1, 0)),
        "+y": ([c[(0, 1, 0)], c[(1, 1, 0)], c[(1, 1, 1)], c[(0, 1, 1)]], (0, 1, 0)),
        "-z": ([c[(0, 0, 0)], c[(1, 0, 0)], c[(1, 1, 0)], c[(0, 1, 0)]], (0, 0, -1)),
        "+z": ([c[(0, 0, 1)], c[(1, 0, 1)], c[(1, 1, 1)], c[(0, 1, 1)]], (0, 0, 1)),
    }
    for name, (idx, out) in faces.items():
        if name not in skip:
            part.face(idx, isl_of(name), out)


# --------------------------------------------------------------------------------------
# The three builds
# --------------------------------------------------------------------------------------

class Build:
    def __init__(self):
        self.islands = []
        self.parts = []

    def isl(self, key, mat, ppm, normal=None):
        i = Island(key, mat, ppm, normal)
        self.islands.append(i)
        return i

    def part(self, name):
        p = Part(name)
        self.parts.append(p)
        return p


_DIR = {"-x": (-1, 0, 0), "+x": (1, 0, 0), "-y": (0, -1, 0), "+y": (0, 1, 0), "-z": (0, 0, -1), "+z": (0, 0, 1)}


def build_board(spec):
    B = Build()
    W, H = spec["W"], PLATE_H
    hx, hz, cz = W / 2.0, H / 2.0, PLATE_ZC
    face = B.isl("face", "face_na", 700, (0, -1, 0))
    back = None if BACK_PRINT else B.isl("back", "charcoal", 300, (0, 1, 0))
    edges = {d: B.isl(f"edge{d}", "charcoal", 450, _DIR[d]) for d in ("-x", "+x", "-z", "+z")}
    # board: front F (inset by the chamfer), outer front rim O, back B
    p = B.part("board")
    sx = ((-1, -1), (1, -1), (1, 1), (-1, 1))
    F = [p.v((a * (hx - PLATE_C), PLATE_YF, cz + b * (hz - PLATE_C))) for a, b in sx]
    O = [p.v((a * hx, PLATE_YF + PLATE_C, cz + b * hz)) for a, b in sx]
    Bk = [p.v((a * hx, PLATE_YB, cz + b * hz)) for a, b in sx]
    p.face(F, face, (0, -1, 0))
    sides = (("-z", 0, 1), ("+x", 1, 2), ("+z", 2, 3), ("-x", 3, 0))
    for d, i, j in sides:
        out = V(_DIR[d])
        p.face((O[i], O[j], F[j], F[i]), face, out + V((0, -1, 0)))
        p.face((O[i], O[j], Bk[j], Bk[i]), edges[d], out)
    if BACK_PRINT:
        # the back reuses the face island: seen from behind, (s, q) = (-x, z) is viewer-right / up, so the print is
        # unmirrored (every symbol is symmetric in x) and costs no texels
        bq = list(reversed(Bk))
        p.face(bq, face, (0, 1, 0), st=[(-p.verts[i][0], p.verts[i][2]) for i in bq])
    else:
        p.face(Bk, back, (0, 1, 0))
    # post (a flat faces -Y), cap
    post = B.part("post")
    cylinder(post, (0, 0, 0), (0, 0, 1), POST_R, 0.0, POST_TOP, POST_N,
             B.isl("post", "galv", 220), cap_top=B.isl("post_cap", "plastic", 300, (0, 0, 1)))
    # rails + clamp collars at the bolt heights
    for k, sz in enumerate((-1, 1)):
        z = cz + sz * RAIL_DZ
        rail = B.part(f"rail_{k}")
        isl = {d: B.isl(f"rail{k}{d}", "alu", 350, _DIR[d]) for d in ("-x", "+x", "+y", "-z", "+z")}
        box(rail, (-(hx - 0.04), PLATE_YB, z - RAIL_H / 2), (hx - 0.04, -POST_APO, z + RAIL_H / 2),
            lambda d, isl=isl: isl[d], skip=("-y",))
        clamp = B.part(f"clamp_{k}")
        cylinder(clamp, (0, 0, 0), (0, 0, 1), CLAMP_R, z - CLAMP_H / 2, z + CLAMP_H / 2, CLAMP_N,
                 B.isl(f"clamp{k}", "galv", 350), cap_top=B.isl(f"clamp{k}_top", "galv", 350, (0, 0, 1)),
                 cap_bot=B.isl(f"clamp{k}_bot", "galv", 350, (0, 0, -1)))
    return B


def build_disc(spec):
    B = Build()
    cz = DISC_ZC
    front = B.isl("front", "disc_face", 650, (0, -1, 0))
    back = B.isl("back", "disc_face", 650, (0, 1, 0))
    rim = [B.isl(f"rim{h}", "rim", 450) for h in range(2)]
    # disc about +Y: e1 = Z, e2 = X
    p = B.part("disc")
    e1, e2 = _basis((0, 1, 0))
    c = V((0.0, 0.0, cz))

    def ring(r, y):
        return [p.v(c + V((0, y, 0)) + r * (math.cos(2 * math.pi * i / DISC_N) * e1 + math.sin(2 * math.pi * i / DISC_N) * e2))
                for i in range(DISC_N)]

    FI = ring(DISC_R - DISC_C, DISC_YF)
    FO = ring(DISC_R, DISC_YF + DISC_CD)
    BK = ring(DISC_R, DISC_YB)
    p.face(FI, front, (0, -1, 0))
    arc = 2 * math.pi * DISC_R / DISC_N
    per = DISC_N // 2
    for i in range(DISC_N):
        j = (i + 1) % DISC_N
        mid = 2 * math.pi * (i + 0.5) / DISC_N
        out = math.cos(mid) * e1 + math.sin(mid) * e2
        p.face((FO[i], FO[j], FI[j], FI[i]), front, out + V((0, -1, 0)))
        u0 = (i % per) * arc
        y0, y1 = DISC_YF + DISC_CD, DISC_YB
        p.face((FO[i], FO[j], BK[j], BK[i]), rim[i // per], out, st=[(u0, y0), (u0 + arc, y0), (u0 + arc, y1), (u0, y1)])
    p.face(BK, back, (0, 1, 0))
    pole = B.part("pole")
    cylinder(pole, (0, 0, 0), (0, 0, 1), DPOLE_R, 0.0, DPOLE_TOP, DPOLE_N,
             B.isl("pole", "tint", 260), cap_top=B.isl("pole_cap", "tint", 300, (0, 0, 1)))
    br = B.part("bracket")
    isl = {d: B.isl(f"bracket{d}", "galv", 350, _DIR[d]) for d in ("-x", "+x", "+y", "-z", "+z")}
    box(br, (-BRACKET["hx"], DISC_YB, cz - BRACKET["hz"]), (BRACKET["hx"], -DPOLE_APO, cz + BRACKET["hz"]),
        lambda d: isl[d], skip=("-y",))
    col = B.part("collar")
    cylinder(col, (0, 0, 0), (0, 0, 1), COLLAR_R, cz - COLLAR_H / 2, cz + COLLAR_H / 2, COLLAR_N,
             B.isl("collar", "galv", 350), cap_top=B.isl("collar_top", "galv", 350, (0, 0, 1)),
             cap_bot=B.isl("collar_bot", "galv", 350, (0, 0, -1)))
    return B


def build_pole(spec):
    B = Build()
    p = B.part("pole")
    cylinder(p, (0, 0, 0), (0, 0, 1), POLE_R, 0.0, POLE_BODY, POLE_N, B.isl("body", "pole_banded", 260),
             tip=(POLE_TIP, B.isl("tip", "orange", 300)))
    return B


BUILDERS = {"board": build_board, "disc": build_disc, "pole": build_pole}

# --------------------------------------------------------------------------------------
# Packing + UVs
# --------------------------------------------------------------------------------------

def _guillotine(items):
    """Place (w, h, key) items (unrotated px sizes) into A x A free rects, best short-side fit, 90 deg rotation allowed.
    Returns {key: (x, y, w, h, rot)} or None."""
    free = [(0, 0, A, A)]
    place = {}
    for w, h, key in items:
        best = None
        for fi, (fx, fy, fw, fh) in enumerate(free):
            for rot in (False, True):
                ww, hh = (h, w) if rot else (w, h)
                if ww <= fw and hh <= fh:
                    score = (min(fw - ww, fh - hh), fy, fx, rot)
                    if best is None or score < best[0]:
                        best = (score, fi, rot, ww, hh)
        if best is None:
            return None
        _s, fi, rot, ww, hh = best
        fx, fy, fw, fh = free.pop(fi)
        place[key] = (fx, fy, ww, hh, rot)
        if fw - ww < fh - hh:
            split = ((fx + ww, fy, fw - ww, hh), (fx, fy + hh, fw, fh - hh))
        else:
            split = ((fx + ww, fy, fw - ww, fh), (fx, fy + hh, ww, fh - hh))
        free.extend(r for r in split if r[2] > 0 and r[3] > 0)
    return place


def pack(islands):
    """Pack every island at ppm x g for the largest g (from SCALE_START, -4 % steps) that fits A x A."""
    for i in islands:
        i.ext = i.extents()
    g = SCALE_START
    while g > 0.05:
        items = []
        for isl in islands:
            s0, s1, q0, q1 = isl.ext
            k = isl.ppm * g
            items.append((int(math.ceil((s1 - s0) * k)) + 2 * PAD, int(math.ceil((q1 - q0) * k)) + 2 * PAD, isl.key))
        items.sort(key=lambda t: (-max(t[0], t[1]), -t[0] * t[1], t[2]))
        place = _guillotine(items)
        if place is not None:
            for isl in islands:
                isl.place, isl.k = place[isl.key], isl.ppm * g
            return g
        g *= 0.96
    raise RuntimeError("islands do not fit the atlas")


def st_to_texel(isl, s, q):
    s0, s1, q0, q1 = isl.ext
    x0, y0, _w, _h, rot = isl.place
    k = isl.k
    if not rot:
        return x0 + PAD + (s - s0) * k, y0 + PAD + (q - q0) * k
    return x0 + PAD + (q1 - q) * k, y0 + PAD + (s - s0) * k


def _make_object(part):
    me = bpy.data.meshes.new(part.name)
    me.from_pydata(part.verts, [], [f[0] for f in part.faces])
    me.update()
    layer = me.uv_layers.new(name="UVMap")
    if len(me.polygons) != len(part.faces):
        raise RuntimeError(f"{part.name}: {len(me.polygons)} polygons for {len(part.faces)} faces")
    for poly, (idx, isl, st) in zip(me.polygons, part.faces):
        if tuple(poly.vertices) != idx:
            raise RuntimeError(f"{part.name}: polygon {poly.index} vertex order changed")
        for k, li in enumerate(poly.loop_indices):
            u, v = st_to_texel(isl, *st[k])
            layer.data[li].uv = (u / A, v / A)
    obj = bpy.data.objects.new(part.name, me)
    bpy.context.collection.objects.link(obj)
    return obj


def build_asset(prefab):
    spec = ASSETS[prefab]
    B = BUILDERS[spec["kind"]](spec)
    g = pack(B.islands)
    objs = [_make_object(p) for p in B.parts]
    table = cs2_asset.tag_parts([(o, None) for o in objs])
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = obj.data.name = mesh_name(prefab)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5)
    ngons = [f for f in bm.faces if len(f.verts) > 4]       # caps and disc faces: our split, not the exporter's fan
    if ngons:
        bmesh.ops.triangulate(bm, faces=ngons, quad_method="BEAUTY", ngon_method="BEAUTY")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    cs2_asset.store_part_table(obj, table)
    cs2_asset.shade_by_angle(obj, DISC_SHARP_DEG if spec["kind"] == "disc" else 66.0)
    return obj, B, g


# --------------------------------------------------------------------------------------
# Maps
# --------------------------------------------------------------------------------------

def _lowfreq(rng, cells=16):
    g = rng.standard_normal((cells + 1, cells + 1)).astype(np.float32)
    x = np.linspace(0.0, cells, A, dtype=np.float32)
    i0 = np.clip(np.floor(x).astype(int), 0, cells - 1)
    f = x - i0
    rows = g[i0] * (1.0 - f)[:, None] + g[i0 + 1] * f[:, None]
    out = rows[:, i0] * (1.0 - f)[None, :] + rows[:, i0 + 1] * f[None, :]
    return out / max(1e-6, float(np.abs(out).max()))


def _cov(sd, k):
    """Anti-aliased coverage of the region sd < 0 (sd in meters, k px/m)."""
    return np.clip(0.5 - sd * k, 0.0, 1.0)


def _symbol_sd(symbol, x, z):
    p = SYMBOLS[symbol]
    if symbol == "circle":
        return np.hypot(x, z) - p["r"]
    if symbol == "square":
        return np.maximum(np.abs(x), np.abs(z)) - p["h"]
    if symbol == "diamond":
        return (np.abs(x) + np.abs(z) - p["d"]) / math.sqrt(2.0)
    d, dx = p["d"], p["dx"]
    a = (np.abs(x - dx) + np.abs(z) - d) / math.sqrt(2.0)
    b = (np.abs(x + dx) + np.abs(z) - d) / math.sqrt(2.0)
    return np.minimum(a, b)


class Paint:
    """Per-island texel arrays: rgb (h, w, 3), metal, smooth, ctl_g, and the normal tilt (ns, nq) in island axes."""

    def __init__(self, shape):
        self.rgb = np.zeros(shape + (3,), np.float32)
        self.metal = np.zeros(shape, np.float32)
        self.smooth = np.zeros(shape, np.float32)
        self.ctl = np.zeros(shape, np.float32)
        self.ns = np.zeros(shape, np.float32)
        self.nq = np.zeros(shape, np.float32)

    def solid(self, mat, ctl=0.0):
        rgb, metal, smooth = mat
        self.rgb[...] = rgb
        self.metal[...] = metal
        self.smooth[...] = smooth
        self.ctl[...] = ctl

    def over(self, cov, mat, ctl=None):
        rgb, metal, smooth = mat
        c = cov[..., None]
        self.rgb = self.rgb * (1.0 - c) + np.asarray(rgb, np.float32) * c
        self.metal = self.metal * (1.0 - cov) + metal * cov
        self.smooth = self.smooth * (1.0 - cov) + smooth * cov
        if ctl is not None:
            self.ctl = self.ctl * (1.0 - cov) + ctl * cov

    def bolt(self, x, z, bx, bz, k):
        dx, dz = x - bx, z - bz
        d = np.hypot(dx, dz)
        cov = _cov(d - BOLT_R, k)
        self.over(cov, GALV, ctl=0.0)
        tilt = 0.6 * np.clip(d / BOLT_R, 0.0, 1.0) * cov
        dd = np.maximum(d, 1e-6)
        self.ns += tilt * dx / dd
        self.nq += tilt * dz / dd


def paint_island(prefab, isl, S, Q, k):
    spec = ASSETS[prefab]
    P = Paint(S.shape)
    m = isl.mat
    if m == "face_na":
        x, z = S, Q - PLATE_ZC
        P.solid(SHEETING)
        P.over(_cov(_symbol_sd(spec["symbol"], x, z), k), (SYMBOL_SRGB[spec["color"]], 0.0, 0.50))
        edge = np.minimum(spec["W"] / 2.0 - np.abs(x), PLATE_H / 2.0 - np.abs(z))
        P.over(_cov(edge - FRAME_W, k), CHARCOAL)
        for bz in (-RAIL_DZ, RAIL_DZ):
            P.bolt(x, z, 0.0, bz, k)
    elif m == "disc_face":
        x, z = S, Q - DISC_ZC
        P.solid(TINT_BASE, ctl=1.0)
        rho = np.hypot(x, z)
        P.over(_cov((DISC_R - DISC_RIM) - rho, k), SHEETING, ctl=0.0)       # plain face: no bolts (read as a button)
    elif m == "pole_banded":
        P.solid(TINT_BASE, ctl=1.0)
        for z0, z1, mat in POLE_BANDS:
            P.over(_cov(np.maximum(z0 - Q, Q - z1), k), mat, ctl=0.0)
    elif m == "tint":
        P.solid(TINT_BASE, ctl=1.0)
    elif m == "orange":
        P.solid(ORANGE_TOP)
    elif m == "rim":
        P.solid(SHEETING)
    else:
        P.solid({"galv": GALV, "alu": ALU, "charcoal": CHARCOAL, "plastic": PLASTIC}[m])
    return P


def paint_maps(prefab, B):
    rng = np.random.default_rng(SEED + sum(map(ord, prefab)))
    lf = _lowfreq(rng)
    base = np.zeros((A, A, 4), np.float32)
    nrm = np.zeros((A, A, 4), np.float32)
    msk = np.zeros((A, A, 4), np.float32)
    ctl = np.zeros((A, A, 4), np.float32)
    base[..., :3] = 0.5
    base[..., 3] = 1.0
    nrm[..., 0] = nrm[..., 1] = 0.5
    nrm[..., 2] = nrm[..., 3] = 1.0
    for isl in B.islands:
        x0, y0, w, h, rot = isl.place
        s0, s1, q0, q1 = isl.ext
        k = isl.k
        PX, PY = np.meshgrid(np.arange(x0, x0 + w) + 0.5, np.arange(y0, y0 + h) + 0.5)
        if not rot:
            S, Q = s0 + (PX - x0 - PAD) / k, q0 + (PY - y0 - PAD) / k
        else:
            Q, S = q1 - (PX - x0 - PAD) / k, s0 + (PY - y0 - PAD) / k
        P = paint_island(prefab, isl, S, Q, k)
        ys, xs = slice(y0, y0 + h), slice(x0, x0 + w)
        mott = lf[ys, xs]
        base[ys, xs, :3] = P.rgb * (1.0 + 0.02 * mott)[..., None]
        msk[ys, xs, 0] = P.metal
        msk[ys, xs, 3] = P.smooth + 0.03 * mott
        ctl[ys, xs, 1] = P.ctl     # region mask with a one-texel soft edge (a binary edge stair-steps the tint)
        nu, nv = (P.ns, P.nq) if not rot else (-P.nq, P.ns)
        nz = np.sqrt(np.clip(1.0 - nu * nu - nv * nv, 0.0, 1.0))
        nrm[ys, xs, 0] = 0.5 + 0.5 * nu
        nrm[ys, xs, 1] = 0.5 + 0.5 * nv
        nrm[ys, xs, 2] = 0.5 + 0.5 * nz
    for arr in (base, nrm, msk, ctl):
        np.clip(arr, 0.0, 1.0, out=arr)
    base[..., 3] = 1.0
    msk[..., 1] = msk[..., 2] = 0.0
    ctl[..., 0] = ctl[..., 2] = ctl[..., 3] = 0.0
    return {"BaseColor": (base, False), "Normal": (nrm, True), "MaskMap": (msk, True), "ControlMask": (ctl, True)}


def write_maps(prefab, B, asset_dir):
    name = mesh_name(prefab)
    maps = paint_maps(prefab, B)
    out = []
    for suffix in ("BaseColor", "Normal", "MaskMap", "ControlMask"):
        arr, is_data = maps[suffix]
        path = os.path.join(asset_dir, f"{name}_{suffix}.png")
        cs2_asset._write_png_raw(path, f"{name}_{suffix}", arr, A, is_data)
        out.append(path)
    return out


# --------------------------------------------------------------------------------------
# Contracts
# --------------------------------------------------------------------------------------

def contracts(prefab, obj, B):
    fails = []
    me = obj.data
    tris = cs2_asset.tri_count(obj)
    cap = CAPS[ASSETS[prefab]["kind"]]
    if tris > cap:
        fails.append(f"tris {tris} > cap {cap}")
    co = np.array([v.co[:] for v in me.vertices])
    if abs(co[:, 2].min()) > 1e-6:
        fails.append(f"min z {co[:, 2].min():.6f} != 0")
    layer = me.uv_layers[0]
    zero = mirrored = out_range = 0
    for p in me.polygons:
        pts = np.array([layer.data[li].uv[:] for li in p.loop_indices]) * A
        x, y = pts[:, 0], pts[:, 1]
        sa = 0.5 * float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1)))
        if abs(sa) < 1e-6:
            zero += 1
        elif sa < 0.0:
            mirrored += 1
        if (pts < -1e-6).any() or (pts > A + 1e-6).any():
            out_range += 1
    if zero or mirrored or out_range:
        fails.append(f"UV faces: {zero} zero-area, {mirrored} mirrored, {out_range} out of range")
    # every face points away from its part's own axis / plane (the build orients them; re-check after the weld)
    readable = [i for i in B.islands if i.key in ("face", "front")]
    for i in readable:
        if i.frame[2].y > -0.99:
            fails.append(f"readable island {i.key} does not face -Y (prefab +Z)")
    if fails:
        raise RuntimeError(f"{obj.name}: contracts FAILED: " + "; ".join(fails))
    lo, hi = co.min(axis=0), co.max(axis=0)
    dens = {i.key: round(i.k, 1) for i in B.islands}
    out = {"tris": tris, "cap": cap, "verts": len(me.vertices), "faces": len(me.polygons),
           "bounds_blender_m": [[round(float(v), 4) for v in lo], [round(float(v), 4) for v in hi]],
           "px_per_m": dens}
    print(f"[trail_signs] {obj.name}: contracts hold, {tris} tris (cap {cap}), px/m min {min(dens.values()):.0f} "
          f"max {max(dens.values()):.0f}")
    return out


def bounds_prefab(obj):
    co = np.array([v.co[:] for v in obj.data.vertices])
    x, y, z = co[:, 0], co[:, 2], -co[:, 1]
    return {"min": [round(float(x.min()), 4), round(float(y.min()), 4), round(float(z.min()), 4)],
            "max": [round(float(x.max()), 4), round(float(y.max()), 4), round(float(z.max()), 4)]}


# --------------------------------------------------------------------------------------
# Export + previews
# --------------------------------------------------------------------------------------

VIEWS = (("front", (0.0, -1.0, 0.12)), ("three_quarter", (0.9, -1.1, 0.45)), ("side", (1.0, 0.0, 0.08)),
         ("back", (-0.7, 1.0, 0.25)), ("top", (0.25, -0.4, 1.0)))


def srgb_to_linear(c):
    return tuple((v / 12.92) if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in c)


def default_tint(prefab):
    rows = ROWS.get(prefab)
    return {"G": srgb_to_linear(rows[0][1])} if rows else None


def color_properties(prefab):
    rows = ROWS.get(prefab)
    if not rows:
        return None
    return {"slot": "G = slot 2 = m_Colors[1]", "rows_srgb": [
        {"row": i, "name": n, "m_Colors": [list(SLOT1_DEFAULT) + [1], list(c) + [1], [1, 1, 1, 1]]}
        for i, (n, c) in enumerate(rows)],
        "m_ChannelsBinding": "0, 1, 2 (m_CanBeModifiedByExternal false), as SkiAFrameDayLodge Mesh"}


def export_one(prefab, out_root, preview_dir=None, args=None):
    name = mesh_name(prefab)
    asset_dir = os.path.join(os.path.abspath(out_root), name)
    os.makedirs(asset_dir, exist_ok=True)
    for f in os.listdir(asset_dir):
        pth = os.path.join(asset_dir, f)
        if os.path.isfile(pth) and (f.startswith(name) or f == "settings.json"):
            os.remove(pth)
    obj, B, g = build_asset(prefab)
    held = contracts(prefab, obj, B)
    write_maps(prefab, B, asset_dir)
    cs2_asset.write_settings(asset_dir, name)
    cs2_asset.export_fbx(obj, os.path.join(asset_dir, f"{name}.fbx"))
    spec = {"kind": "prop", "lod0_cap": held["cap"], "min_texture": 512, "expected_lods": (0,)}
    findings, summary = cs2_validate.validate_asset_folder_ex(asset_dir, name, spec)
    findings = list(findings) + list(cs2_validate.validate_mesh(obj, kind="prop"))
    errors = [f for f in findings if f[0] == "ERROR"]
    warns = [f for f in findings if f[0] == "WARN"]
    for f in errors + warns:
        print(f"[trail_signs] {name} {f[0]} {f[1]}: {f[2]}")
    if errors:
        raise RuntimeError(f"{name}: validation errors: {errors}")
    data = {
        "generator": "assets/blender/trail_signs.py", "args": list(args or []),
        "kind": "prop (code-placed by TrailSignSystem, never saved)", "object_prefab": prefab,
        "mesh_prefab": f"{name} Mesh", "tris": {"LOD0": held["tris"]}, "lod0_cap": held["cap"],
        "lods": "LOD0 only", "texture_px": A, "maps": ["BaseColor", "Normal", "MaskMap", "ControlMask"],
        "pack_scale": round(g, 3), "bounds_m": bounds_prefab(obj), "contracts": held,
        "facing": "readable side = prefab +Z (Blender -Y); TrailSignSystem turns +Z uphill",
        "color_properties_surgery": color_properties(prefab),
        "validation": {"errors": 0, "warnings": len(warns), "tris": summary.get("tris"),
                       "warn_list": [f"{c}: {m}" for _l, c, m in warns]},
    }
    if preview_dir:
        import cs2_preview
        pdir = os.path.abspath(preview_dir)
        tint = default_tint(prefab)
        paths = cs2_preview.preview(obj, asset_dir, name, pdir, modes=("pbr",), views=VIEWS,
                                    tint=tint, resolution=(800, 800))
        paths += cs2_preview.preview(obj, asset_dir, name, pdir, modes=("normals", "density"),
                                     views=VIEWS[:2], tint=tint, resolution=(800, 800))
        data["previews"] = [os.path.basename(p) for p in paths]
        sheet = os.path.join(pdir, f"{name}_views.png")
        cs2_preview._write_rgba(sheet, cs2_preview._hstack(
            [cs2_preview._load_rgba(os.path.join(pdir, f"{name}_pbr_{v}.png")) for v, _d in VIEWS]))
        data["views_sheet"] = os.path.basename(sheet)
        print(f"[trail_signs] views sheet -> {sheet}")
    cs2_validate.write_manifest(asset_dir, name, data)
    print(f"[trail_signs] exported {asset_dir}: {held['tris']} tris, {A} px x 4 maps, "
          f"0 errors / {len(warns)} warnings")
    return asset_dir, obj, data


# --------------------------------------------------------------------------------------
# Scene shots: close-ups, the color-row lineup, game-distance views
# --------------------------------------------------------------------------------------

def shots(built, out_dir, samples=None):
    """`built`: {prefab: (obj, asset_dir)}. Renders T7Art<letter>_*.png into out_dir. Returns the paths."""
    import cs2_preview as P
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    first = next(iter(built.values()))[0]
    rig = P._Rig(first, samples)
    first.hide_render = True
    written = []
    mats = {}
    meshes = {}

    def mesh_for(prefab, tint_row):
        key = (prefab, tint_row)
        if key not in meshes:
            obj, adir = built[prefab]
            me = rig.track_data(bpy.data.meshes, obj.data.copy())
            tint = None
            if tint_row is not None:
                tint = {"G": srgb_to_linear(dict(ROWS[prefab])[tint_row])}
            me.materials.clear()
            me.materials.append(P._pbr_material(rig, adir, mesh_name(prefab), tint,
                                                mat_name=f"T7Art{LETTER}_{prefab}_{tint_row}"))
            meshes[key] = me
        return meshes[key]

    def inst(prefab, row, loc, yaw_deg=0.0):
        o = rig.track(bpy.data.objects.new(f"T7I_{prefab}_{len(rig.objects)}", mesh_for(prefab, row)))
        bpy.context.collection.objects.link(o)
        o.location = loc
        o.rotation_euler = (0.0, 0.0, math.radians(yaw_deg))
        o.hide_render = True
        return o

    try:
        cam = P._make_camera(rig)
        _w, sun = P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        ground.scale = (30.0, 30.0, 1.0)
        sc = rig.scene

        def shot(label, group, target, direction, distance, res):
            for o in rig.objects:
                if o.name.startswith("T7I_"):
                    o.hide_render = o not in group
            sc.render.resolution_x, sc.render.resolution_y = res
            P._aim(cam, target, direction, distance)
            path = os.path.join(out_dir, f"T7Art{LETTER}_{label}.png")
            written.append(P._render(rig, path, engine="EEVEE"))
            print(f"[trail_signs] shot -> {path}")

        # close-ups (head height, three-quarter front)
        for prefab in built:
            kind = ASSETS[prefab]["kind"]
            row = ROWS[prefab][0][0] if prefab in ROWS else None
            o = inst(prefab, row, (0.0, 0.0, 0.0))
            tz = {"board": PLATE_ZC, "disc": DISC_ZC, "pole": 1.62}[kind]
            dist = {"board": 1.6 if ASSETS[prefab].get("W", 0.0) < 0.7 else 2.0, "disc": 1.1, "pole": 1.0}[kind]
            shot(f"{prefab}_close", [o], (0.0, 0.0, tz), (0.55, -1.0, 0.22), dist, (900, 900))
            shot(f"{prefab}_close_back", [o], (0.0, 0.0, tz), (-0.55, 1.0, 0.22), dist, (900, 900))

        # lineup: the four boards, the disc rows, the pole rows
        line = []
        x = 0.0
        for prefab in ("SkiTrailSignCircle", "SkiTrailSignSquare", "SkiTrailSignDiamond", "SkiTrailSignDouble"):
            if prefab in built:
                line.append(inst(prefab, None, (x, 0.0, 0.0)))
                x += 1.05 if ASSETS[prefab]["W"] < 0.7 else 1.3
        if "SkiTrailSignDisc" in built:
            x += 0.2
            for n, _c in EU_ROWS:
                line.append(inst("SkiTrailSignDisc", n, (x, 0.0, 0.0)))
                x += 0.6
        if "SkiTrailPole" in built:
            x += 0.2
            for n, _c in ROWS["SkiTrailPole"]:
                line.append(inst("SkiTrailPole", n, (x, 0.0, 0.0)))
                x += 0.4
        mid = (x - 0.4) / 2.0
        shot("lineup", line, (mid, 0.0, 1.3), (0.25, -1.0, 0.18), 0.5 * x + 0.3, (2000, 800))

        # game distance: a 24 m wide trail edge pair, uphill = -Y, poles every 12 m (compressed from 50 m to fit the frame)
        scene = []
        for side in (-1, 1):
            for j in range(-3, 4):
                scene.append(inst("SkiTrailPole", "NaPole", (side * 12.0, j * 12.0, 0.0)))
        scene.append(inst("SkiTrailSignSquare", None, (-14.0, -4.0, 0.0)))
        scene.append(inst("SkiTrailSignDouble", None, (14.0, 6.0, 0.0)))
        scene.append(inst("SkiTrailSignCircle", None, (-14.0, 18.0, 0.0)))
        for j in range(-3, 4):
            scene.append(inst("SkiTrailPole", "Red", (40.0, j * 12.0, 0.0)))
        scene.append(inst("SkiTrailSignDisc", "Red", (42.0, 0.0, 0.0)))
        scene.append(inst("SkiTrailSignDisc", "Blue", (42.0, 24.0, 0.0)))
        for d in (15, 30, 60, 120):
            shot(f"game_{d}m", scene, (14.0, 0.0, 1.0), (0.35, -1.0, 0.85), float(d), (1920, 1080))
        # up-slope: the camera below the trail looking up the mountain sees the backs
        for d in (30, 60):
            shot(f"game_upslope_{d}m", scene, (14.0, 0.0, 1.0), (0.35, 1.0, 0.85), float(d), (1920, 1080))
    finally:
        rig.restore()
        for me in list(meshes.values()):
            try:
                if me.users == 0:
                    bpy.data.meshes.remove(me)
            except ReferenceError:
                pass
    return written


# --------------------------------------------------------------------------------------
# Command line
# --------------------------------------------------------------------------------------

def clear_scene():
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for coll in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.cameras, bpy.data.lights):
        for item in list(coll):
            if item.users == 0:
                coll.remove(item)


def parse_args(argv):
    ap = argparse.ArgumentParser(prog="trail_signs.py", description="T7 trail sign set generator")
    ap.add_argument("--out", default=None, help="folder for the asset folders (scratch; never assets/import unasked)")
    ap.add_argument("--export", action="store_true")
    ap.add_argument("--only", nargs="*", default=None, help="object prefab names (default: all six)")
    ap.add_argument("--preview", default=None, help="per-asset preview folder (pbr x 5 views, normals, density)")
    ap.add_argument("--shots", default=None, help="folder for T7Art<letter>_* close-ups, lineup and game-distance shots")
    ap.add_argument("--samples", type=int, default=None)
    return ap.parse_args(argv)


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parse_args(argv)
    clear_scene()
    names = args.only or list(ASSETS)
    for n in names:
        if n not in ASSETS:
            raise SystemExit(f"unknown asset {n!r}; one of {list(ASSETS)}")
    if not args.export:
        for n in names:
            obj, B, g = build_asset(n)
            contracts(n, obj, B)
        print("[trail_signs] built (no export; pass --out <dir> --export)")
        return
    if not args.out:
        raise SystemExit("--export needs --out")
    built, summary = {}, {}
    for n in names:
        adir, obj, data = export_one(n, args.out, preview_dir=args.preview, args=argv)
        built[n] = (obj, adir)
        summary[n] = {"tris": data["tris"]["LOD0"], "cap": data["lod0_cap"], "warnings": data["validation"]["warn_list"],
                      "px_per_m_min": min(data["contracts"]["px_per_m"].values())}
    if args.shots:
        shots(built, args.shots, samples=args.samples)
    print("[trail_signs] SUMMARY " + json.dumps(summary))


if __name__ == "__main__":
    main()
