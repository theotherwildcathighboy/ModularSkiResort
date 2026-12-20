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

THE A2 SET (T355 art round A2, generation C, fix round 2026-12-06 after the Fable critique; names and sizes are
TrailSignRules.Derived.cs's art contract, the fix round's changes are listed for T355b in docs/research/1.1/A2-SIGNS-REPORT.md;
orange = what patrol sets out (rope, pennants, CLOSED, SLOW), yellow = a permanent warning on a post (MERGE); black print INK;
the scene shots live in junction_signs.py --a2-shots)
    SkiTrailheadSignC   Trailhead header: the T7 pipe post (to 2.90 m) with a charcoal 1.20 x 0.50 header at 2.50 m (face z
        0.031, so the code's z 0.035 parts sit 4 mm proud): a 4 mm plate socket (0.39, hidden behind the plate) at x 0.29 for the 0.40 SkiTrailheadPlate*
        (NA shape or EU disc) and a white number window 0.50 x 0.36 at x -0.27 for the T5 black glyph digits. A complete sign
        without Write Everywhere. Charcoal back with the resort mark between the rails.
    SkiTrailheadNameStripC   The WE name board: charcoal 1.20 x 0.24 at 2.10 m with a white keyline, its own rail and clamp on
        the header's post (same origin). The code stands it only with WE names (layout SkiTrailheadNameStrip.wedefault.xml).
    SkiClosureRope12C / 20C / 30C   Bamboo poles (34 mm, 1.20 m +-5 cm, sunk 0.60 m, leaning up to 2.5 deg, painted orange
        tops) at x = +-6 / 10 / 15 and inside, an ODD number of bays (3, 5, 5) so no pole stands at the middle; a 28 mm orange
        rope sagging 0.12 m in every bay (the middle at 0.98 m for all three); double-sided orange pennants every 0.60 m, none
        within 0.52 m of the middle.
    SkiClosedPlateC   0.90 x 0.45 black CLOSED on safety orange, 4 mm aluminum, two galvanized hooks over the rope's middle
        (origin = the rope's middle on the ground); both faces.
    SkiClosedPlateEuC   0.50 m prohibition disc on the same hooks: white, red ring, red bar top-left to bottom-right; both faces.
    SkiSlowBannerC   A-frame sandwich board 1.20 x 1.00, 15 deg lean, panels on 0.20 m into the snow, hinge rod and two
        spreaders; black SLOW on both faces.
    SkiMergeSignC   0.60 m warning-yellow diamond on the T7 post (center 2.00 m), two straight lanes joining into one.
    SkiCautionCrossC   Two T7 edge-pole bodies (56 mm) crossed at 25 deg, on to 0.40 m below the origin, fixed orange (no
        color rows), black tape at the cross.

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

One LOD on purpose: 24 - 168 tris (A2: 36 - 372), below any vanilla prop band's median LOD0; a chain saves nothing.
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
# 1.1 T355 A2 (letter C): this round's own caps (no prior owner cap), set from the first build with headroom under 10 %
CAPS.update({"trailhead": 120, "rope12": 200, "rope20": 300, "rope30": 400, "hangplate": 40, "aframe": 80,
             "diamond": 120, "cross": 60, "namestrip": 60, "hangdisc": 100})   # fix round: the split strip, the EU disc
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
T7_KINDS = ("board", "disc", "pole")


OUT_LETTER = None          # --letter: the export round's generation letter for every exported name


def mesh_name(prefab):
    return prefab + (OUT_LETTER or ASSETS.get(prefab, {}).get("letter", LETTER))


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


# --------------------------------------------------------------------------------------
# 1.1 T355 art round A2 (letter C): the derived piste signs. Names, frames and sizes are the code's art contract
# (TrailSignRules.Derived.cs "the art contract (round A2)", docs/research/1.1/T355B-REPORT.md "Prefabs A2 must deliver").
# Prefab frame: origin at the post foot or the rope's middle on the ground, +Z (Blender -Y) readable, y up.
# --------------------------------------------------------------------------------------

LODS_V1 = False            # --lods v1 (cs2_asset.finish_with_lods)
A2_LETTER = "C"            # the trail sign family's next letter (B = the shipped-to-1.1 T7 set)
SIGN_ORANGE = ORANGE_TOP   # ONE safety orange for everything patrol SETS OUT and moves: rope, pennants, CLOSED, SLOW, sash
# Palette rule (fix round, critique call 3): orange = set out by patrol, yellow = a permanent warning on a post (MERGE).
# Vanilla CS2 ships no road warning sign (Game/*.cok searched 2026-12-06: no warning-sign prefab or texture), so the tone follows
# the road warning yellow of MUTCD practice, a saturated sRGB (252, 204, 0) [U]: v1's (255, 199, 5) went ochre under AgX.
SIGN_YELLOW = ((0.99, 0.80, 0.00), 0.0, 0.55)
SIGN_RED = ((0.80, 0.05, 0.05), 0.0, 0.55)      # prohibition red (EU closed disc): ring and bar, road practice [U]
INK = ((0.035, 0.035, 0.04), 0.0, 0.45)          # black print on orange / yellow sheeting
BAMBOO = ((0.76, 0.64, 0.40), 0.0, 0.42)         # natural bamboo cane (closure rope poles)
BAMBOO_NODE = ((0.53, 0.42, 0.24), 0.0, 0.36)
BAMBOO_END = ((0.86, 0.78, 0.58), 0.0, 0.30)
ROPE_MAT = ((0.98, 0.52, 0.08), 0.0, 0.30)       # orange polypropylene rope
NA_POLE_PAINT = ((1.00, 0.42, 0.15), 0.0, 0.55)  # NA_POLE_ROW painted in BaseColor: the cross has no color rows (Variation -1)
TAPE = ((0.05, 0.05, 0.055), 0.0, 0.40)          # black tape lashing at the cross

# Trailhead (fix round, critique H1 / M1 / M2 / call 2). A 1.20 x 0.50 charcoal header at a 2.50 m center on a 2.90 m post:
# a 0.39 socket (hidden behind the plate) for the 0.40 trailhead plate (junction_signs SkiTrailheadPlate*) on the reader's left and a white number
# window on the right, for the T5 black glyph digits (number_tiles GLYPH_CLASSES "T5": ink-only meshes, so no tile edge and no
# two-tone field). Game frame: TrailheadPlate (0.29, 2.50, 0.035), TrailheadWindow (-0.27, 2.50, 0.035), T5 cell 0.14.
# The face sits at game z 0.031: the plate's back (4 mm socket) and the digit origin (glyph 1 mm off the face) at z 0.035.
# The WE name moved to its own mesh, SkiTrailheadNameStrip (same origin and rotation, the code stands it only with WE names):
# without Write Everywhere the header alone is the whole sign.
TH = dict(W=1.20, H=0.50, ZC=2.50, FACE_Z=0.031, T=0.014, TOP=2.90, RAIL_DZ=0.15, RAIL_Y=0.018,
          PLATE_GX=0.29, WIN_GX=-0.27, WIN_W=0.50, WIN_H=0.36, SOCKET=0.39, SOCKET_T=0.004, BAND=0.025,
          MARK_H=0.18, MARK_S=0.36, STRIP_H=0.24, STRIP_ZC=2.10)

# Closure rope sets. End poles at x = +-span / 2 (the code's RopePoleOutM sits them 0.5 m outside the walls). Inner bamboo poles
# split the span into an ODD number of bays <= 6 m, so no pole stands under the plate at the middle. Sag 0.12 m in every bay:
# the rope's middle is at ROPE_MID for all three classes, where the CLOSED plate hangs. Fix round: poles sunk 0.60 m (M7) and
# set by hand (L6): each leans up to 2.5 deg about its rope point (end poles across the rope only) and its top varies +-5 cm.
ROPE_BAYS = {12: 3, 20: 5, 30: 5}
BAMBOO_R, BAMBOO_N, BAMBOO_TOP, BAMBOO_SINK = 0.017, 6, 1.20, 0.60
BAMBOO_CAP = 0.92                    # painted safety-orange pole tops from here up (closure-pole practice; reads at distance)
BAMBOO_LEAN, BAMBOO_DTOP = 2.5, 0.05
ROPE_R, ROPE_N, ROPE_Z, ROPE_SAG = 0.014, 3, 1.10, 0.12   # 28 mm: a heavy closure rope (critique: 20 mm vanished at 30 m)
ROPE_MID = ROPE_Z - ROPE_SAG
PENNANT = dict(w=0.18, h=0.24, pitch=0.60, clear=0.30, mid=0.52)   # mid: no pennant within this of x = 0 (the plate's place)
HANG = dict(T=0.004, gap=0.045, hook_dx=0.10, hook=(0.006, 0.004))
AFRAME = dict(W=1.20, H=1.00, lean=15.0, T=0.016, sink=0.35, hinge_r=0.016, spread_z=0.42, band=(0.030, 0.055))
DIAMOND = dict(side=0.60, ZC=2.00, T=0.008, top=2.30, rail_dz=0.13, band=(0.014, 0.034))
CROSS = dict(lean=25.0, t_cross=1.25, sink=0.05, ext_z=0.40, dy=0.029, tape=(1.21, 1.29))   # ext_z: poles run on to z -0.40
EU_DISC = dict(D=0.50, N=16, ring=0.050, bar=0.025)   # prohibition disc: ring width, bar half width (bar = ring)

ASSETS.update({
    "SkiTrailheadSign": dict(kind="trailhead", letter=A2_LETTER, tex=1024),
    "SkiTrailheadNameStrip": dict(kind="namestrip", letter=A2_LETTER, hung=True),
    "SkiClosureRope12": dict(kind="rope", span=12.0, cap="rope12", letter=A2_LETTER, sink=BAMBOO_SINK),
    "SkiClosureRope20": dict(kind="rope", span=20.0, cap="rope20", letter=A2_LETTER, sink=BAMBOO_SINK),
    "SkiClosureRope30": dict(kind="rope", span=30.0, cap="rope30", letter=A2_LETTER, sink=BAMBOO_SINK),
    "SkiClosedPlate": dict(kind="hangplate", W=0.90, H=0.45, print="na_closed", letter=A2_LETTER, hung=True),
    "SkiClosedPlateEu": dict(kind="hangdisc", W=EU_DISC["D"], H=EU_DISC["D"], print="eu_closed", letter=A2_LETTER, hung=True),
    "SkiSlowBanner": dict(kind="aframe", letter=A2_LETTER, sink=AFRAME["sink"]),
    "SkiMergeSign": dict(kind="diamond", letter=A2_LETTER),
    "SkiCautionCross": dict(kind="cross", letter=A2_LETTER, sink=0.41),   # ext_z 0.40 + the tilted pole rim (min z -0.412)
})
A2_TRAIL = [k for k, v in ASSETS.items() if v.get("letter") == A2_LETTER]
# The hand-placed trail sign anchor (T355-DESIGN 3.5) is an object prefab on the trailhead mesh: no mesh of its own.
# Fix round (critique call 8): SkiSignAnchorPost -> SkiSignAnchorTrail (it names the sign's job, as Direction and Board do).
ANCHOR_OBJECTS = {"SkiSignAnchorTrail": "SkiTrailheadSign"}


def face_auto(part, idx, isl, out, st):
    """Explicit-UV face whose winding is fixed here (reversed with s mirrored, so the UVs stay unmirrored). For unprinted
    surfaces only: a mirror would flip printed text."""
    pts = [V(part.verts[i]) for i in idx]
    if _newell(pts).dot(V(out)) <= 0.0:
        idx = list(reversed(idx))
        st = [(-s, q) for s, q in reversed(st)]
    part.face(idx, isl, out, st=st)


def face_out(part, idx, isl, out, st_of):
    """Explicit-UV face, winding made outward first, then st_of(vertex) per corner (never mirrored: st_of maps the viewer's
    right / up on that side, so text printed through it reads right)."""
    pts = [V(part.verts[i]) for i in idx]
    if _newell(pts).dot(V(out)) <= 0.0:
        idx = list(reversed(idx))
    part.face(idx, isl, out, st=[st_of(part.verts[i]) for i in idx])


def obox(B, part, key, mat, ppm, c, ex, ey, ez, h, skip=(), override=None):
    """Oriented box: center c, unit axes ex / ey / ez, half sizes h. One planar island per face unless `override` names one."""
    c, ex, ey, ez = V(c), V(ex), V(ey), V(ez)
    corner = {}
    for i in (0, 1):
        for j in (0, 1):
            for k in (0, 1):
                corner[(i, j, k)] = part.v(c + ex * h[0] * (2 * i - 1) + ey * h[1] * (2 * j - 1) + ez * h[2] * (2 * k - 1))
    faces = {"-x": ((0, 0, 0), (0, 1, 0), (0, 1, 1), (0, 0, 1), -ex), "+x": ((1, 0, 0), (1, 1, 0), (1, 1, 1), (1, 0, 1), ex),
             "-y": ((0, 0, 0), (1, 0, 0), (1, 0, 1), (0, 0, 1), -ey), "+y": ((0, 1, 0), (1, 1, 0), (1, 1, 1), (0, 1, 1), ey),
             "-z": ((0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), -ez), "+z": ((0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1), ez)}
    for name, (*cs, n) in faces.items():
        if name in skip:
            continue
        isl = (override or {}).get(name) or B.isl(f"{key}{name}", mat, ppm, tuple(n))
        part.face([corner[x] for x in cs], isl, tuple(n))


def print_center(isl, p):
    """The (s, q) of world point p in a planar island's frame: the center the painter prints around."""
    t, b, _n = isl.frame
    isl.pc = (V(p).dot(t), V(p).dot(b))
    return isl


def _std_box(B, part, key, lo, hi, mat, ppm, skip=(), override=None):
    isl = {}
    for d in ("-x", "+x", "-y", "+y", "-z", "+z"):
        if d not in skip:
            isl[d] = (override or {}).get(d) or B.isl(f"{key}{d}", mat, ppm, _DIR[d])
    box(part, lo, hi, lambda d: isl[d], skip=skip)


def _th_frame():
    """Shared trailhead geometry: board front / back y, the post axis y (behind the rails), half width."""
    d = TH
    yf = -d["FACE_Z"]
    yb = yf + d["T"]
    return yf, yb, yb + d["RAIL_Y"] + POST_APO, d["W"] / 2.0


def _th_rail(B, k, z, yb, yp, hx):
    _std_box(B, B.part(f"rail_{k}"), f"rail{k}", (-(hx - 0.05), yb, z - RAIL_H / 2), (hx - 0.05, yp - POST_APO, z + RAIL_H / 2),
             "alu", 350, skip=("-y",))
    clamp = B.part(f"clamp_{k}")
    cylinder(clamp, (0, yp, 0), (0, 0, 1), CLAMP_R, z - CLAMP_H / 2, z + CLAMP_H / 2, CLAMP_N, B.isl(f"clamp{k}", "galv", 350),
             cap_top=B.isl(f"clamp{k}_top", "galv", 350, (0, 0, 1)), cap_bot=B.isl(f"clamp{k}_bot", "galv", 350, (0, 0, -1)))


def build_trailhead(spec):
    """Charcoal header board (white number window, 0.39 plate socket, frame keyline) on a T7 pipe post: a complete sign alone."""
    B = Build()
    d = TH
    yf, yb, yp, hx = _th_frame()
    z0, z1 = d["ZC"] - d["H"] / 2.0, d["ZC"] + d["H"] / 2.0
    face = B.isl("face", "th_face", 600, (0, -1, 0))
    face.pc = (0.0, d["ZC"])
    back = B.isl("back", "th_back", 250, (0, 1, 0))
    back.pc = (0.0, d["ZC"])
    _std_box(B, B.part("header"), "hedge", (-hx, yf, z0), (hx, yb, z1), "charcoal", 400, override={"-y": face, "+y": back})
    px, hs = -d["PLATE_GX"], d["SOCKET"] / 2.0
    _std_box(B, B.part("socket"), "socket", (px - hs, yf - d["SOCKET_T"], d["ZC"] - hs), (px + hs, yf, d["ZC"] + hs),
             "charcoal", 400, skip=("+y",))
    post = B.part("post")
    cylinder(post, (0, yp, 0), (0, 0, 1), POST_R, 0.0, d["TOP"], POST_N, B.isl("post", "galv", 200),
             cap_top=B.isl("post_cap", "plastic", 300, (0, 0, 1)))
    for k, z in enumerate((d["ZC"] - d["RAIL_DZ"], d["ZC"] + d["RAIL_DZ"])):
        _th_rail(B, k, z, yb, yp, hx)
    return B


def build_namestrip(spec):
    """SkiTrailheadNameStrip: the WE name board under the header, same origin as SkiTrailheadSign (it clamps to that post at
    STRIP_ZC with its own rail). The code stands it only when Write Everywhere names are on."""
    B = Build()
    d = TH
    yf, yb, yp, hx = _th_frame()
    s0, s1 = d["STRIP_ZC"] - d["STRIP_H"] / 2.0, d["STRIP_ZC"] + d["STRIP_H"] / 2.0
    sface = B.isl("face", "th_strip", 300, (0, -1, 0))
    sface.pc = (0.0, d["STRIP_ZC"])
    _std_box(B, B.part("strip"), "sedge", (-hx, yf, s0), (hx, yb, s1), "charcoal", 300, override={"-y": sface})
    _th_rail(B, 0, d["STRIP_ZC"], yb, yp, hx)
    return B


def rope_layout(span):
    bays = ROPE_BAYS[int(round(span))]
    L = span / bays
    return bays, L, [-span / 2.0 + k * L for k in range(bays + 1)]


def rope_z(x, span):
    """Rope height (m) at x: a parabola of ROPE_SAG in every bay, ROPE_Z at the poles."""
    bays, L, xs = rope_layout(span)
    k = min(bays - 1, max(0, int((x + span / 2.0) // L)))
    t = (x - xs[k]) / L
    return ROPE_Z - ROPE_SAG * 4.0 * t * (1.0 - t)


def tube(part, pts, r, n, isl):
    """Tube along a polyline in the XZ plane (y = 0), n sides, explicit st (around, along from 0)."""
    m = len(pts)
    arcs = [0.0]
    for i in range(1, m):
        arcs.append(arcs[-1] + (V(pts[i]) - V(pts[i - 1])).length)
    rings, frames = [], []
    for i in range(m):
        a = (V(pts[min(i + 1, m - 1)]) - V(pts[max(i - 1, 0)])).normalized()
        e1 = V((0.0, 1.0, 0.0))
        e2 = a.cross(e1)
        frames.append((e1, e2))
        rings.append([part.v(V(pts[i]) + r * (math.cos(2 * math.pi * j / n) * e1 + math.sin(2 * math.pi * j / n) * e2))
                      for j in range(n)])
    arc = 2.0 * math.pi * r / n
    for i in range(m - 1):
        e1, e2 = frames[i]
        for j in range(n):
            jj = (j + 1) % n
            mid = 2 * math.pi * (j + 0.5) / n
            out = math.cos(mid) * e1 + math.sin(mid) * e2
            face_auto(part, (rings[i][j], rings[i][jj], rings[i + 1][jj], rings[i + 1][j]), isl, out,
                      [(j * arc, arcs[i]), ((j + 1) * arc, arcs[i]), ((j + 1) * arc, arcs[i + 1]), (j * arc, arcs[i + 1])])


def build_rope(spec):
    """Bamboo poles (sunk BAMBOO_SINK), an orange rope sagging in every bay, orange pennants (none at the middle: the plate)."""
    B = Build()
    span = spec["span"]
    bays, L, xs = rope_layout(span)
    side = B.isl("bamboo", "bamboo", 300)                  # every pole shares these texels (identical (s, q))
    cap = B.isl("bamboo_end", "bamboo_end", 600)
    rng = np.random.default_rng(SEED + int(span))
    for k, x in enumerate(xs):
        p = B.part(f"pole_{k}")
        end = k in (0, len(xs) - 1)
        lx = 0.0 if end else math.radians(rng.uniform(-BAMBOO_LEAN, BAMBOO_LEAN))   # end poles lean across the rope only
        ly = math.radians(rng.uniform(-BAMBOO_LEAN, BAMBOO_LEAN))
        a = V((math.sin(lx), math.sin(ly), 1.0)).normalized()
        top = BAMBOO_TOP + rng.uniform(-BAMBOO_DTOP, BAMBOO_DTOP)
        c = V((x, 0.0, ROPE_Z)) - a * (ROPE_Z / a.z)      # the axis passes through the rope point (x, 0, ROPE_Z)
        _b, ring = cylinder(p, c, a, BAMBOO_R, -BAMBOO_SINK / a.z, top / a.z, BAMBOO_N, side)
        tc = c + a * (top / a.z)
        e1, e2 = _basis(a)
        face_out(p, ring, cap, tuple(a), lambda v, tc=tc, e1=e1, e2=e2: ((V(v) - tc).dot(e1), (V(v) - tc).dot(e2)))
    rope = B.part("rope")
    risl = B.isl("rope", "rope", 160)                     # every half bay shares it
    nh = max(2, int(math.ceil(L / 2.0 / 1.0)))
    for k in range(bays):
        xm = 0.5 * (xs[k] + xs[k + 1])
        for a, b in ((xs[k], xm), (xm, xs[k + 1])):
            pts = [(a + (b - a) * i / nh, 0.0, rope_z(a + (b - a) * i / nh, span)) for i in range(nh + 1)]
            if b == xm:
                pts = list(reversed(pts))                 # both halves run from the bay middle out: one shared island
            tube(rope, pts, ROPE_R, ROPE_N, risl)
    pn = B.part("pennants")
    pisl = B.isl("pennant", "pennant", 300)
    w, h, pitch = PENNANT["w"], PENNANT["h"], PENNANT["pitch"]
    for k in range(bays):
        a, b = xs[k] + PENNANT["clear"], xs[k + 1] - PENNANT["clear"]
        n = int(math.floor((b - a) / pitch + 1e-6)) + 1
        start = 0.5 * (a + b) - 0.5 * (n - 1) * pitch
        for i in range(n):
            c = start + i * pitch
            if abs(c) < PENNANT["mid"]:
                continue
            x0, x1 = c - w / 2.0, c + w / 2.0
            for y, out in ((-0.0006, (0, -1, 0)), (0.0006, (0, 1, 0))):
                ids = [pn.v((x0, y, rope_z(x0, span))), pn.v((x1, y, rope_z(x1, span))), pn.v((c, y, rope_z(c, span) - h))]
                face_auto(pn, ids, pisl, out, [(w, h), (0.0, h), (w / 2.0, 0.0)])   # CCW st (one orange: orientation free)
    return B


def build_hangplate(spec):
    """A thin plate hung from the rope's middle by two hooks; the print on both faces (read from up- and downhill)."""
    B = Build()
    W, H, t = spec["W"], spec["H"], HANG["T"]
    top = ROPE_MID - HANG["gap"]
    zc = top - H / 2.0
    face = B.isl("face", spec["print"], 600, (0, -1, 0))
    face.pc = (0.0, zc)
    p = B.part("plate")
    _std_box(B, p, "edge", (-W / 2, -t / 2, zc - H / 2), (W / 2, t / 2, zc + H / 2), "sign_orange", 300, skip=("+y",),
             override={"-y": face})
    ids = [p.v((x, t / 2, z)) for x, z in ((-W / 2, zc - H / 2), (W / 2, zc - H / 2), (W / 2, zc + H / 2), (-W / 2, zc + H / 2))]
    face_out(p, ids, face, (0, 1, 0), lambda v: (-v[0], v[2]))        # back print: s = -x = the downhill reader's right
    hx, hy = HANG["hook"]
    for k, sx in enumerate((-1, 1)):
        x = sx * (W / 2 - HANG["hook_dx"])
        _std_box(B, B.part(f"hook_{k}"), f"hook{k}", (x - hx, -hy, top - 0.03), (x + hx, hy, ROPE_MID + 0.004 + ROPE_R), "galv", 300)
    return B


def build_hangdisc(spec):
    """EU closed plate (fix round, critique H2): a white prohibition disc, red ring and red diagonal bar, hung from the rope's
    middle by two hooks; the print on both faces."""
    B = Build()
    D, n, t = spec["W"], EU_DISC["N"], HANG["T"]
    R = D / 2.0
    top = ROPE_MID - HANG["gap"]
    zc = top - R
    face = B.isl("face", spec["print"], 600, (0, -1, 0))
    face.pc = (0.0, zc)
    p = B.part("disc")
    ph = math.pi / 2.0                                         # a vertex at the top: the rim is flat-free under the hooks
    pts = [(R * math.cos(ph + 2 * math.pi * i / n), zc + R * math.sin(ph + 2 * math.pi * i / n)) for i in range(n)]
    F = [p.v((x, -t / 2, z)) for x, z in pts]
    Bk = [p.v((x, t / 2, z)) for x, z in pts]
    face_out(p, F, face, (0, -1, 0), lambda v: (v[0], v[2]))
    face_out(p, Bk, face, (0, 1, 0), lambda v: (-v[0], v[2]))        # back print: s = -x = the downhill reader's right
    rim = B.isl("rim", "rim", 300)
    arc = 2.0 * R * math.sin(math.pi / n)
    for i in range(n):
        j = (i + 1) % n
        mid = ph + 2 * math.pi * (i + 0.5) / n
        out = (math.cos(mid), 0.0, math.sin(mid))
        face_auto(p, (F[i], F[j], Bk[j], Bk[i]), rim, out, [(i * arc, 0.0), ((i + 1) * arc, 0.0), ((i + 1) * arc, t), (i * arc, t)])
    hx, hy = HANG["hook"]
    for k, sx in enumerate((-1, 1)):
        x = sx * HANG["hook_dx"]
        zr = zc + math.sqrt(R * R - x * x)
        _std_box(B, B.part(f"hook_{k}"), f"hook{k}", (x - hx, -hy, zr - 0.03), (x + hx, hy, ROPE_MID + 0.004 + ROPE_R), "galv", 300)
    return B


def build_aframe(spec):
    """SLOW sandwich board: two printed panels leaning 15 deg on a top hinge, two spreader bars, panels run 0.35 m into the snow (covers a 30 deg cross slope)."""
    B = Build()
    d = AFRAME
    th = math.radians(d["lean"])
    L = d["H"] / math.cos(th)
    s0 = -d["sink"] / math.cos(th)
    W, T = d["W"], d["T"]
    for key, sgn in (("panel_f", -1), ("panel_b", 1)):
        n = V((0.0, sgn * math.cos(th), math.sin(th)))
        up = V((0.0, -sgn * math.sin(th), math.cos(th)))
        foot = V((0.0, sgn * L * math.sin(th), 0.0))
        c = foot + up * ((L + s0) / 2.0) - n * (T / 2.0)
        outer = print_center(B.isl(key, "slow_face", 450, tuple(n)), foot + up * (0.55 * L))
        inner = B.isl(key + "_in", "sign_orange", 150, tuple(-n))
        obox(B, B.part(key), key, "charcoal", 300, c, (1, 0, 0), up, n, (W / 2.0, (L - s0) / 2.0, T / 2.0),
             override={"+z": outer, "-z": inner})
    hinge = B.part("hinge")
    cylinder(hinge, (-W / 2.0 - 0.01, 0, d["H"] - 0.012), (1, 0, 0), d["hinge_r"], 0.0, W + 0.02, 6, B.isl("hinge", "galv", 300),
             cap_top=B.isl("hinge_e1", "galv", 300, (1, 0, 0)), cap_bot=B.isl("hinge_e0", "galv", 300, (-1, 0, 0)))
    z = d["spread_z"]
    yi = (d["H"] - z) * math.tan(th) - T / math.cos(th) + 0.004      # 4 mm into each panel's inner face
    for k, sx in enumerate((-1, 1)):
        x = sx * (W / 2.0 - 0.04)
        _std_box(B, B.part(f"spreader_{k}"), f"spread{k}", (x - 0.012, -yi, z - 0.003), (x + 0.012, yi, z + 0.003), "galv", 300)
    return B


def diamond_outline(d):
    hd = d["side"] / math.sqrt(2.0)
    zc = d["ZC"]
    return hd, [(0.0, zc - hd), (hd, zc), (0.0, zc + hd), (-hd, zc)]


def build_diamond(spec):
    """MERGE: a 0.60 m warning diamond (aluminum, 8 mm) on the T7 pipe post with two rails and clamps."""
    B = Build()
    d = DIAMOND
    hd, outline = diamond_outline(d)
    zc = d["ZC"]
    yb = -(POST_APO + 0.022)
    yf = yb - d["T"]
    face = B.isl("face", "merge_face", 700, (0, -1, 0))
    face.pc = (0.0, zc)
    back = B.isl("back", "alu_back", 250, (0, 1, 0))
    back.pc = (0.0, zc)
    p = B.part("diamond")
    F = [p.v((x, yf, z)) for x, z in outline]
    Bk = [p.v((x, yb, z)) for x, z in outline]
    p.face(F, face, (0, -1, 0))
    p.face(Bk, back, (0, 1, 0))
    for i in range(4):
        j = (i + 1) % 4
        mx, mz = 0.5 * (outline[i][0] + outline[j][0]), 0.5 * (outline[i][1] + outline[j][1]) - zc
        out = V((mx, 0.0, mz)).normalized()
        p.face((F[i], F[j], Bk[j], Bk[i]), B.isl(f"edge{i}", "alu", 400, tuple(out)), tuple(out))
    post = B.part("post")
    cylinder(post, (0, 0, 0), (0, 0, 1), POST_R, 0.0, d["top"], POST_N, B.isl("post", "galv", 220),
             cap_top=B.isl("post_cap", "plastic", 300, (0, 0, 1)))
    for k, sz in enumerate((-1, 1)):
        z = zc + sz * d["rail_dz"]
        hl = hd - d["rail_dz"] - 0.06
        _std_box(B, B.part(f"rail_{k}"), f"rail{k}", (-hl, yb, z - RAIL_H / 2), (hl, -POST_APO, z + RAIL_H / 2), "alu", 350,
                 skip=("-y",))
        clamp = B.part(f"clamp_{k}")
        cylinder(clamp, (0, 0, 0), (0, 0, 1), CLAMP_R, z - CLAMP_H / 2, z + CLAMP_H / 2, CLAMP_N, B.isl(f"clamp{k}", "galv", 350),
                 cap_top=B.isl(f"clamp{k}_top", "galv", 350, (0, 0, 1)), cap_bot=B.isl(f"clamp{k}_bot", "galv", 350, (0, 0, -1)))
    return B


def build_cross(spec):
    """Caution: two SkiTrailPole meshes (same radius, body, tip, bands) crossed in an X in the plane that faces uphill, one in
    front of the other (touching, never intersecting), lashed with black tape at the crossing."""
    B = Build()
    d = CROSS
    th = math.radians(d["lean"])
    body = B.isl("body", "cross_pole", 260)
    tip = B.isl("tip", "orange", 300)
    a = d["t_cross"] * math.sin(th)
    ext = (d["ext_z"] - d["sink"]) / math.cos(th)          # M6: the poles run on below the snow (a cross slope)
    for k, (sx, y) in enumerate(((1, -d["dy"]), (-1, d["dy"]))):
        p = B.part(f"pole_{k}")
        cylinder(p, (-sx * a, y, -d["sink"]), (sx * math.sin(th), 0.0, math.cos(th)), POLE_R, -ext, POLE_BODY, POLE_N, body,
                 tip=(POLE_TIP, tip))
    return B


BUILDERS = {"board": build_board, "disc": build_disc, "pole": build_pole, "trailhead": build_trailhead, "rope": build_rope,
            "hangplate": build_hangplate, "hangdisc": build_hangdisc, "namestrip": build_namestrip, "aframe": build_aframe,
            "diamond": build_diamond, "cross": build_cross}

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


def set_atlas(prefab):
    """Map size of this asset (module global A, read by the packer, UVs and painter): 512 unless the spec names `tex`."""
    global A
    A = ASSETS[prefab].get("tex", 512)
    return A


def build_asset(prefab):
    spec = ASSETS[prefab]
    set_atlas(prefab)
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
    if m in A2_PAINT:
        return paint_a2(spec, isl, S, Q, k, P)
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


# --------------------------------------------------------------------------------------
# A2 paint: signed distances, the pinned sign typeface, the resort mark
# --------------------------------------------------------------------------------------

def sd_seg(x, z, a, b, r):
    """Capsule (round ends) from a to b, radius r."""
    px, pz = x - a[0], z - a[1]
    vx, vz = b[0] - a[0], b[1] - a[1]
    t = np.clip((px * vx + pz * vz) / (vx * vx + vz * vz), 0.0, 1.0)
    return np.hypot(px - t * vx, pz - t * vz) - r


def sd_bar(x, z, a, b, r):
    """Bar with square (butt) ends from a to b, half width r."""
    vx, vz = b[0] - a[0], b[1] - a[1]
    L = math.hypot(vx, vz)
    ux, uz = vx / L, vz / L
    px, pz = x - 0.5 * (a[0] + b[0]), z - 0.5 * (a[1] + b[1])
    along, across = px * ux + pz * uz, -px * uz + pz * ux
    qx, qz = np.abs(along) - L / 2.0, np.abs(across) - r
    return np.hypot(np.maximum(qx, 0.0), np.maximum(qz, 0.0)) + np.minimum(np.maximum(qx, qz), 0.0)


def sd_poly(x, z, pts):
    """Convex polygon in either winding: max of the edge half-plane distances."""
    area = sum(pts[i][0] * pts[(i + 1) % len(pts)][1] - pts[(i + 1) % len(pts)][0] * pts[i][1] for i in range(len(pts)))
    if area < 0:
        pts = list(reversed(pts))
    out = None
    for i in range(len(pts)):
        (x0, z0), (x1, z1) = pts[i], pts[(i + 1) % len(pts)]
        ex, ez = x1 - x0, z1 - z0
        L = math.hypot(ex, ez)
        d = ((x - x0) * ez - (z - z0) * ex) / L
        out = d if out is None else np.maximum(out, d)
    return out


def sd_rect(x, z, hx, hz):
    qx, qz = np.abs(x) - hx, np.abs(z) - hz
    return np.hypot(np.maximum(qx, 0.0), np.maximum(qz, 0.0)) + np.minimum(np.maximum(qx, qz), 0.0)


def _band_cov(edge, a, b, k):
    """Coverage of a <= edge <= b, edge = the distance inside an outline (m)."""
    return np.clip(_cov(a - edge, k) - _cov(b - edge, k), 0.0, 1.0)


MERGE_STROKE = 0.024    # half width of the merge pictogram's strokes (48 mm on a 0.60 m diamond)


def sd_merge(x, z):
    """Merge pictogram (diamond-center meters): two straight lanes from the lower corners join one, which runs on up to an arrow.
    Symmetric on purpose: one prefab serves a trail joining from either side."""
    r = MERGE_STROKE
    parts = [sd_bar(x, z, (0.0, -0.035), (0.0, 0.17), r),
             sd_poly(x, z, [(0.0, 0.285), (-0.085, 0.15), (0.085, 0.15)])]
    for sx in (-1.0, 1.0):
        parts.append(sd_seg(x, z, (sx * 0.155, -0.215), (0.0, -0.035), r))   # L5: straight legs (an inverted Y), no arch
    return np.minimum.reduce(parts)


SIGN_FACE = "franklin_demi_cond"      # cs2_signset TYPEFACES (sha1-pinned Windows font, rendered into texels, never shipped)
SIGN_TRACK = 0.04
_TEXT = {}


def text_raster(body, cap, max_w, face=SIGN_FACE, track=SIGN_TRACK, ppm=2400.0):
    """(coverage rows bottom-up, width m, height m, ppm, info) of one line centered on its ink and cap box. The cap shrinks so
    the ink is at most max_w wide."""
    key = (body, round(cap, 5), round(max_w, 5), face, track)
    if key in _TEXT:
        return _TEXT[key]
    import cs2_signset as SS
    import welcome_sign as WS
    tf = SS.typeface(face)
    tr = SS.track_for(tf, track)
    tris, w, stem, thin = SS.ttf_line(body, cap, tf, tr)
    if w > max_w:
        cap *= max_w / w
        tris, w, stem, thin = SS.ttf_line(body, cap, tf, tr)
    W, H = w + 0.02, cap * 1.6 + 0.02
    pw, ph = int(math.ceil(W * ppm)), int(math.ceil(H * ppm))
    cov = WS._tri_coverage(tris, pw, ph, ppm, ppm, ss=2)
    info = {"text": body, "font": tf.name, "font_sha1": tf.sha1, "cap_m": round(cap, 4), "width_m": round(w, 4),
            "stem_m": round(stem, 4)}
    _TEXT[key] = (cov, pw / ppm, ph / ppm, ppm, info)
    return _TEXT[key]


def text_cov(S, Q, body, cap, max_w, cx=0.0, cz=0.0, rot=0.0, k=None):
    """Coverage of `body` centered at (cx, cz) in face meters (x = the reader's right, z up), rotated `rot` rad CCW; 2 x 2 taps a
    texel (k px/m) over a bilinear read of the 2,400 px/m raster."""
    cov, W, H, ppm, _info = text_raster(body, cap, max_w)
    taps = ((0.0, 0.0),) if not k else tuple((a, b) for a in (-0.25 / k, 0.25 / k) for b in (-0.25 / k, 0.25 / k))
    out = np.zeros(np.shape(S), np.float32)
    c, s = math.cos(rot), math.sin(rot)
    rows, cols = cov.shape
    for da, db in taps:
        x, z = S + da - cx, Q + db - cz
        u, v = c * x + s * z, -s * x + c * z
        fx, fz = (u + W / 2.0) * ppm - 0.5, (v + H / 2.0) * ppm - 0.5
        i0, j0 = np.floor(fz).astype(int), np.floor(fx).astype(int)
        tz, tx = fz - i0, fx - j0
        acc = np.zeros(np.shape(S), np.float32)
        for di, dj, wgt in ((0, 0, (1 - tz) * (1 - tx)), (0, 1, (1 - tz) * tx), (1, 0, tz * (1 - tx)), (1, 1, tz * tx)):
            ii, jj = i0 + di, j0 + dj
            ok = (ii >= 0) & (ii < rows) & (jj >= 0) & (jj < cols)
            acc += np.where(ok, cov[np.clip(ii, 0, rows - 1), np.clip(jj, 0, cols - 1)], 0.0) * wgt
        out += acc
    return out / len(taps)


_MARK = {}


def mark_cov(S, Q, cx, cz, h, k):
    """The resort mark (lexa_mark) centered at (cx, cz), ink height h m; 4 taps a texel (junction_signs.mark_cov)."""
    import lexa_mark
    d = 0.25 / k
    px = int(max(256, min(2048, h * k * 4)))
    if px not in _MARK:
        _MARK[px] = lexa_mark.coverage(px)
    cov = _MARK[px]
    rows, cols = cov.shape
    w = h * cols / rows
    out = 0.0
    for a in (-d, d):
        for b in (-d, d):
            u = (S + a - (cx - w / 2.0)) / w
            v = ((cz + h / 2.0) - (Q + b)) / h
            inside = (u >= 0) & (u < 1) & (v >= 0) & (v < 1)
            out = out + np.where(inside, cov[np.clip((v * rows).astype(int), 0, rows - 1), np.clip((u * cols).astype(int), 0, cols - 1)], 0.0)
    return 0.25 * out


A2_PAINT = {"th_face", "th_back", "th_strip", "bamboo", "bamboo_end", "rope", "pennant", "sign_orange", "na_closed", "eu_closed",
            "slow_face", "merge_face", "alu_back", "cross_pole"}


def paint_a2(spec, isl, S, Q, k, P):
    m = isl.mat
    pc = getattr(isl, "pc", (0.0, 0.0))
    x, z = S - pc[0], Q - pc[1]
    if m == "th_face":
        d = TH
        P.solid(CHARCOAL)
        edge = np.minimum(d["W"] / 2.0 - np.abs(x), d["H"] / 2.0 - np.abs(z))
        P.over(_band_cov(edge, 0.014, 0.020, k), SHEETING)            # the keyline of the name strip and the blades
        win = sd_rect(x - (-d["WIN_GX"]), z, d["WIN_W"] / 2.0 - 0.02, d["WIN_H"] / 2.0 - 0.02) - 0.02
        P.over(_cov(win, k), SHEETING)                                # the white number field: T5 black glyphs stand on it
        gx = 0.5 * ((-d["PLATE_GX"] + d["SOCKET"] / 2.0) + (-d["WIN_GX"] - d["WIN_W"] / 2.0))
        for bz in (-d["RAIL_DZ"], d["RAIL_DZ"]):
            P.bolt(x, z, gx, bz, k)
    elif m == "th_back":
        P.solid(CHARCOAL)                                             # L1: the mark sits between the rails, clear of the post
        P.over(mark_cov(x, z, TH["MARK_S"], 0.0, TH["MARK_H"], k), SHEETING)
    elif m == "th_strip":
        P.solid(CHARCOAL)
        edge = np.minimum(TH["W"] / 2.0 - np.abs(x), TH["STRIP_H"] / 2.0 - np.abs(z))
        P.over(_band_cov(edge, 0.014, 0.020, k), SHEETING)          # the header keyline: a finished name board
    elif m == "bamboo":
        P.solid(BAMBOO)
        pitch = 0.31
        ph = np.mod(Q + 0.11, pitch) - pitch / 2.0                 # nodes every 31 cm, one 14 mm darker ring with a ridge
        node = _cov(np.abs(ph) - 0.007, k)
        P.over(node, BAMBOO_NODE)
        P.nq += 0.55 * np.clip(ph / 0.009, -1.0, 1.0) * _cov(np.abs(ph) - 0.012, k)
        P.rgb = P.rgb * (1.0 + 0.05 * np.sin(2 * math.pi * S / 0.021) + 0.04 * np.sin(2 * math.pi * Q / 0.97))[..., None]
        P.over(_cov(BAMBOO_CAP - Q, k), SIGN_ORANGE)                # the orange top (over the nodes: paint, not tape)
    elif m == "bamboo_end":
        P.solid(BAMBOO_END)
        rho = np.hypot(S, Q)
        P.over(1.0 - _cov(rho - (BAMBOO_R - 0.004), k), BAMBOO)           # the cane's rind round the cut
    elif m == "rope":
        P.solid(ROPE_MAT)
        f = np.sin(2 * math.pi * (Q / 0.028 + S / 0.063))           # the lay of a three-strand rope
        P.rgb = P.rgb * (1.0 + 0.10 * f)[..., None]
        P.ns += 0.35 * f
    elif m in ("pennant", "sign_orange"):
        P.solid(SIGN_ORANGE)
    elif m == "na_closed":
        W, H = spec["W"], spec["H"]
        P.solid(SIGN_ORANGE)
        edge = np.minimum(W / 2.0 - np.abs(x), H / 2.0 - np.abs(z))
        P.over(_band_cov(edge, 0.014, 0.032, k), INK)
        P.over(text_cov(x, z, "CLOSED", 0.22, W - 0.16, k=k), INK)
    elif m == "eu_closed":
        R = spec["W"] / 2.0
        n = EU_DISC["N"]
        rin = R * math.cos(math.pi / n) - EU_DISC["ring"]            # the ring's inner edge (the 16-gon's flats lie inside R)
        rho = np.hypot(x, z)
        P.solid(SHEETING)
        bar = np.maximum(sd_bar(x, z, (-rin, rin), (rin, -rin), EU_DISC["bar"]), rho - rin)   # top-left to bottom-right
        P.over(np.maximum(_cov(rin - rho, k), _cov(bar, k)), SIGN_RED)
    elif m == "slow_face":
        W = AFRAME["W"]
        L = AFRAME["H"] / math.cos(math.radians(AFRAME["lean"]))
        P.solid(SIGN_ORANGE)
        zlo = -0.55 * L                                                  # panel bottom edge at the foot (the sink is below it)
        zhi = 0.45 * L
        edge = np.minimum.reduce([W / 2.0 - np.abs(x), z - zlo, zhi - z])
        P.over(_band_cov(edge, AFRAME["band"][0], AFRAME["band"][1], k), INK)
        P.over(text_cov(x, z, "SLOW", 0.36, W - 0.20, cz=-0.03, k=k), INK)
    elif m == "merge_face":
        hd, _o = diamond_outline(DIAMOND)
        P.solid(SIGN_YELLOW)
        edge = (hd - (np.abs(x) + np.abs(z))) / math.sqrt(2.0)
        P.over(_band_cov(edge, DIAMOND["band"][0], DIAMOND["band"][1], k), INK)
        P.over(_cov(sd_merge(x, z), k), INK)
    elif m == "alu_back":
        P.solid(ALU)
        for bz in (-DIAMOND["rail_dz"], DIAMOND["rail_dz"]):
            P.bolt(x, z, 0.0, bz, k)
    elif m == "cross_pole":
        P.solid(NA_POLE_PAINT)
        for z0, z1, mat in POLE_BANDS + ((CROSS["tape"][0], CROSS["tape"][1], TAPE),):
            P.over(_cov(np.maximum(z0 - Q, Q - z1), k), mat)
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

def a2_contract(prefab, co):
    """The T355b art contract, measured on the welded mesh (Blender frame). Returns failure strings."""
    spec = ASSETS[prefab]
    kind = spec["kind"]
    f = []
    x, y, z = co[:, 0], co[:, 1], co[:, 2]
    d = TH
    if kind == "trailhead":
        if abs(y.min() + d["FACE_Z"] + d["SOCKET_T"]) > 1e-5:
            f.append(f"plate socket front y {y.min():.4f} != -(FACE_Z + SOCKET_T) (the plate's back at game z 0.035)")
        if abs(z.max() - d["TOP"]) > 1e-5:
            f.append(f"post top {z.max():.3f} != {d['TOP']}")
        if not (d["ZC"] + d["H"] / 2 <= d["TOP"] + 1e-6):
            f.append("the board rises above the post")
        hx = d["W"] / 2 - d["BAND"]
        if abs(d["WIN_GX"]) + d["WIN_W"] / 2 > hx or abs(d["PLATE_GX"]) + d["SOCKET"] / 2 > hx:
            f.append("the number window or the plate socket runs into the keyline")
        if -d["WIN_GX"] - d["WIN_W"] / 2 <= -d["PLATE_GX"] + d["SOCKET"] / 2 + 0.05:
            f.append("the plate socket and the number window are closer than 5 cm")
    elif kind == "namestrip":
        if abs(z.max() - (d["STRIP_ZC"] + d["STRIP_H"] / 2)) > 1e-5 or z.max() > d["ZC"] - d["H"] / 2 - 0.02:
            f.append(f"strip top {z.max():.3f}: not 2 cm or more under the header")
        if abs(y.min() + d["FACE_Z"]) > 1e-5:
            f.append(f"strip face y {y.min():.4f} != -FACE_Z (the header's face plane)")
    elif kind == "rope":
        span = spec["span"]
        if not (0.0 < x.max() - span / 2 <= BAMBOO_R + 1e-6 and 0.0 < -span / 2 - x.min() <= BAMBOO_R + 1e-6):
            f.append(f"end poles {x.min():.3f} / {x.max():.3f} not at +-{span / 2}")
        if abs(rope_z(0.0, span) - ROPE_MID) > 1e-6:
            f.append("the rope's middle is not at ROPE_MID (a pole stands under the plate)")
    elif kind in ("hangplate", "hangdisc"):
        top = z.max()
        if abs(top - (ROPE_MID + 0.004 + ROPE_R)) > 1e-5:
            f.append(f"hooks end at {top:.4f}, not over the rope's middle")
        if spec["W"] / 2 + 0.04 > PENNANT["mid"]:
            f.append("a pennant would hang in front of the plate (PENNANT mid)")
    elif kind == "aframe":
        if abs(z.max() - (AFRAME["H"] + AFRAME["hinge_r"] - 0.012)) > 0.01:
            f.append(f"A-frame top {z.max():.3f} != H")
    return f


def code_contract(prefab):
    """Game-frame facts the code mod reads (TrailSignRules.Derived.cs), for the manifest."""
    spec = ASSETS[prefab]
    kind = spec["kind"]
    d = TH
    if kind == "trailhead":
        return {"origin": "post foot on the ground (the post axis 2.9 cm behind it)", "header_m": [d["W"], d["H"]],
                "header_center_y": d["ZC"], "face_z": d["FACE_Z"], "post_top_m": d["TOP"],
                "plate_origin_game": [d["PLATE_GX"], d["ZC"], round(d["FACE_Z"] + d["SOCKET_T"], 4)], "plate_socket_m": d["SOCKET"],
                "plate_prefabs": "SkiTrailheadPlateCircle / Square / Diamond / Double / Disc (0.40 m, junction_signs.py)",
                "number_window_game": [d["WIN_GX"], d["ZC"], round(d["FACE_Z"] + d["SOCKET_T"], 4)],
                "number_window_m": [d["WIN_W"], d["WIN_H"]],
                "digits": "SkiNumTileT5N0..N9 (black glyph meshes, no Blank), cell 0.14 m, Digits(n, \"T5\", blank: false)",
                "name_strip": "SkiTrailheadNameStrip at the same origin, only with WE names",
                "anchor_object_prefabs": sorted(a for a, m in ANCHOR_OBJECTS.items() if m == prefab)}
    if kind == "namestrip":
        return {"origin": "the trailhead's post foot (same position and rotation as SkiTrailheadSign)", "strip_m": [d["W"], d["STRIP_H"]],
                "strip_center_y": d["STRIP_ZC"], "face_z": d["FACE_Z"],
                "we_layout": "SkiTrailheadNameStrip.wedefault.xml (formula TrailheadName, BladeGroup)",
                "stand_rule": "only when Write Everywhere is loaded and the trail has a name; the header alone is the vanilla sign"}
    if kind == "rope":
        bays, L, xs = rope_layout(spec["span"])
        return {"origin": "the rope's middle on the ground", "span_m": spec["span"], "end_poles_x": [-spec["span"] / 2, spec["span"] / 2],
                "inner_poles_x": [round(v, 3) for v in xs[1:-1]], "bays": bays, "pole_top_m": [BAMBOO_TOP - BAMBOO_DTOP, BAMBOO_TOP + BAMBOO_DTOP],
                "poles_sink_m": BAMBOO_SINK, "pole_lean_deg_max": BAMBOO_LEAN, "rope_at_poles_m": ROPE_Z, "rope_middle_m": ROPE_MID,
                "plate": "SkiClosedPlate (NA) / SkiClosedPlateEu at the same origin hang from the rope's middle"}
    if kind == "hangplate":
        return {"origin": "the rope's middle on the ground (= the rope set's origin)", "size_m": [spec["W"], spec["H"]],
                "top_m": round(ROPE_MID - HANG["gap"], 4), "hooks_to_m": round(ROPE_MID + ROPE_R, 4), "print": "both faces"}
    if kind == "hangdisc":
        return {"origin": "the rope's middle on the ground (= the rope set's origin)", "diameter_m": spec["W"],
                "top_m": round(ROPE_MID - HANG["gap"], 4), "hooks_to_m": round(ROPE_MID + ROPE_R, 4),
                "print": "white disc, red ring, red bar top-left to bottom-right (prohibition), both faces"}
    if kind == "aframe":
        return {"origin": "footprint center on the ground", "size_m": [AFRAME["W"], AFRAME["H"]], "panels_below_origin_m": AFRAME["sink"],
                "footprint_depth_m": round(2 * AFRAME["H"] * math.tan(math.radians(AFRAME["lean"])), 3), "print": "SLOW, both faces"}
    if kind == "diamond":
        return {"origin": "post foot", "diamond_side_m": DIAMOND["side"], "center_y": DIAMOND["ZC"],
                "pictogram": "two straight lanes merging into one (symmetric: either joining side)"}
    if kind == "cross":
        return {"origin": "between the feet on the ground", "height_m": round(-CROSS["sink"] + POLE_TIP * math.cos(math.radians(CROSS["lean"])), 3),
                "poles_below_origin_m": CROSS["ext_z"], "mesh": "two SkiTrailPole bodies (radius, length, bands), crossed at 25 deg"}
    return None


def contracts(prefab, obj, B):
    fails = []
    me = obj.data
    tris = cs2_asset.tri_count(obj)
    spec = ASSETS[prefab]
    cap = CAPS[spec.get("cap", spec["kind"])]
    if tris > cap:
        fails.append(f"tris {tris} > cap {cap}")
    co = np.array([v.co[:] for v in me.vertices])
    if spec.get("sink"):
        if not (-spec["sink"] - 0.03 <= co[:, 2].min() <= -spec["sink"] + 1e-6):
            fails.append(f"min z {co[:, 2].min():.4f}: the sunk feet must reach {-spec['sink']:.3f}")
    elif spec.get("hung"):
        pass
    elif abs(co[:, 2].min()) > 1e-6:
        fails.append(f"min z {co[:, 2].min():.6f} != 0")
    fails += a2_contract(prefab, co)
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
# A2: every angle (front, back, both sides, top, three-quarter): the critic flow's "photos from all angles"
VIEWS_A2 = (("front", (0.0, -1.0, 0.12)), ("three_quarter", (0.9, -1.1, 0.45)), ("side", (1.0, 0.0, 0.08)),
            ("side_left", (-1.0, 0.0, 0.08)), ("back", (-0.7, 1.0, 0.25)), ("top", (0.25, -0.4, 1.0)))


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
    # LOD policy (tools/lod-policy.json): only the 30 m closure rope (372 tris) is over a band (LOD1); every sign is under it.
    lods = cs2_asset.finish_with_lods(obj, name, build=LODS_V1, label=f"[trail_signs] {name}")
    cs2_asset.write_settings(asset_dir, name, supplied_lods=tuple(range(1, len(lods) + 1)))
    cs2_asset.export_fbx(obj, os.path.join(asset_dir, f"{name}.fbx"))
    lod_tris = []
    for k, lo in enumerate(lods, start=1):
        lod_tris.append(cs2_asset.tri_count(lo))
        cs2_asset.export_fbx(lo, os.path.join(asset_dir, f"{name}_LOD{k}.fbx"))
        bpy.data.objects.remove(lo, do_unlink=True)
    spec = {"kind": "prop", "lod0_cap": held["cap"], "min_texture": 512, "expected_lods": (0,)}
    findings, summary = cs2_validate.validate_asset_folder_ex(asset_dir, name, spec)
    a2 = ASSETS[prefab].get("letter") == A2_LETTER
    vkind = "hung" if (ASSETS[prefab].get("sink") or ASSETS[prefab].get("hung")) else "prop"
    findings = list(findings) + list(cs2_validate.validate_mesh(obj, kind=vkind))
    errors = [f for f in findings if f[0] == "ERROR"]
    warns = [f for f in findings if f[0] == "WARN"]
    for f in errors + warns:
        print(f"[trail_signs] {name} {f[0]} {f[1]}: {f[2]}")
    if errors:
        raise RuntimeError(f"{name}: validation errors: {errors}")
    data = {
        "generator": "assets/blender/trail_signs.py", "args": list(args or []),
        "kind": "prop (code-placed by TrailSignSystem, never saved)", "object_prefab": prefab,
        "mesh_prefab": f"{name} Mesh", "tris": {"LOD0": held["tris"], **{f"LOD{k}": t for k, t in enumerate(lod_tris, 1)}},
        "lod0_cap": held["cap"], "lods": "LOD0 only" if not lod_tris else f"LOD0 + {len(lod_tris)} (lod policy)", "texture_px": A, "maps": ["BaseColor", "Normal", "MaskMap", "ControlMask"],
        "pack_scale": round(g, 3), "bounds_m": bounds_prefab(obj), "contracts": held,
        "facing": "readable side = prefab +Z (Blender -Y); TrailSignSystem turns +Z uphill",
        "color_properties_surgery": color_properties(prefab),
        "code_contract": code_contract(prefab),
        "anchor_object_prefabs": sorted(a for a, m in ANCHOR_OBJECTS.items() if m == prefab) or None,
        "validation": {"errors": 0, "warnings": len(warns), "tris": summary.get("tris"),
                       "warn_list": [f"{c}: {m}" for _l, c, m in warns]},
    }
    if preview_dir:
        import cs2_preview
        pdir = os.path.abspath(preview_dir)
        tint = default_tint(prefab)
        views = VIEWS_A2 if a2 else VIEWS
        paths = cs2_preview.preview(obj, asset_dir, name, pdir, modes=("pbr",), views=views,
                                    tint=tint, resolution=(800, 800))
        paths += cs2_preview.preview(obj, asset_dir, name, pdir, modes=("normals", "density"),
                                     views=VIEWS[:2], tint=tint, resolution=(800, 800))
        data["previews"] = [os.path.basename(p) for p in paths]
        sheet = os.path.join(pdir, f"{name}_views.png")
        cs2_preview._write_rgba(sheet, cs2_preview._hstack(
            [cs2_preview._load_rgba(os.path.join(pdir, f"{name}_pbr_{v}.png")) for v, _d in views]))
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
    ap.add_argument("--letter", default=None, help="export round: the new generation letter of the exported names (default: as shipped)")
    ap.add_argument("--lods", default="off", choices=("off", "v1"),
                    help="v1: the LOD policy chain (the 30 m closure rope); off = the shipped output byte for byte")
    return ap.parse_args(argv)


def main(argv=None):
    global LODS_V1, OUT_LETTER
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parse_args(argv)
    LODS_V1 = args.lods == "v1"
    OUT_LETTER = args.letter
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
    t7 = {k: v for k, v in built.items() if ASSETS[k]["kind"] in T7_KINDS}
    if args.shots and t7:
        shots(t7, args.shots, samples=args.samples)       # the A2 scene shots live in junction_signs.py --a2
    print("[trail_signs] SUMMARY " + json.dumps(summary))


if __name__ == "__main__":
    main()
