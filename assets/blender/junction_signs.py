"""
junction_signs.py - T324 junction sign gantries, sign blades, arrow / symbol plates, the lift-base status board with its
open / closed lamp, and the trail map board (generation A, art round 1). Small scenery props that the T324 sign system stands
at junctions and lift bases (code-placed, never saved). Names on the blades and the live board rows come from the optional
Write Everywhere mod (DECISIONS 752 / 756): this generator also writes the WE default layouts, so the text fields and the
meshes come from the same constants and cannot drift.

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python junction_signs.py -- \
        --out <scratch dir> --export [--only SkiSignGantry18 ...] [--preview <dir>] [--shots <dir>] [--we <dir>] [--variants]

Reuses the T7 trail sign pipeline (trail_signs.py: explicit geometry, islands, guillotine packer, painted numpy maps, contracts)
and its palette (the hub's difficulty tokens, the T7 sheeting / charcoal / galvanized set) plus the lodge timber stain.

THE SET (Blender meters: x lateral, z up, readable side -Y = prefab +Z. Game frame for code and WE: (-x, z, -y))
    SkiSignGantry18 / 24   Timber log gantry. Two round log posts (0.22 m) 1.8 / 2.4 m apart (clear), a log crossbeam
        (0.20 m) on top with a snow cap, galvanized eye bolts under the beam where the top blade hangs. Posts sink 0.75 m below
        the origin (grade at the gantry center), so a fall of up to 1.5 m across the posts still reads as planted. 18 = one
        stack (one row of eye bolts, blades face +Z); 24 = two-sided stack (two rows, back-to-back blades 60 mm apart).
    SkiSignBlade12 / 16 / 20   Sign blade 1.2 / 1.6 / 2.0 x 0.26 m, 25 mm, a 6 mm front chamfer and a routed border groove
        (normal map). Two galvanized hanger straps rise 60 mm from the top edge; the next blade up (or the beam's eye bolts)
        holds them. Origin = the hang point (strap tops, blade mid-plane): blade k of a stack stands PITCH lower than k - 1.
        Colorways by color row (ControlMask G = slot 2): Lift = T7 charcoal, Trail = light blue-gray (the hub's --hubDiffFlat).
    SkiSignPlateArrow   0.20 m square plate, white sheeting, charcoal frame band, charcoal arrow pointing to the viewer's
        left. Right = rolled 180 deg about the plate normal, straight ahead = rolled 90 deg (arrow up).
    SkiSignPlateCircle / Square / Diamond / Double / Lift   Symbol plates, white sheeting with the T7 symbols at 1/3 scale
        (Double 0.30 x 0.20) and a chairlift pictogram drawn in the resort mark's style (rope, grip, hanger, L seat).
        Plates are 6 mm thick; origin = the center of the back face (it sits on the blade front).
    SkiLiftBoard   Lift-base status board: a 1.40 x 1.00 m charcoal panel in a stained timber frame on two log posts, a small
        gable roof. Header: the lift pictogram + a blank name field. Three rows (status, wait, last ride) with an hourglass and a
        clock pictogram and blank slate fields for WE text. The back carries the resort mark.
    SkiLiftBoardLampOpen / Closed   The status lamp mounted on row 1: a charcoal housing with a green (left) and a red (right)
        lens under visors. Open lights the green lens, Closed the red one (_Emissive map, purpose 34 at surgery). Two meshes on
        purpose: a per-instance lens switch has no vanilla emissive path short of the traffic-light purposes (see the report).
    SkiTrailMapBoard (optional)   A 2.2 x 1.4 m roofed board on two log posts; the face is a PLACEHOLDER painted map (generic
        mountain, forest, trails in the hub colors, lifts); the back carries the resort mark.

WHAT IS NOT HERE: no text in any mesh or texture. Without Write Everywhere a blade is arrow + symbol on a colored blade and the
board shows the lamp; with WE the layouts in --we draw the names and rows.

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
import cs2_asset       # noqa: E402
import cs2_validate    # noqa: E402
import trail_signs as TS   # noqa: E402  (T7 island / packer / paint toolkit and palette)
import lexa_mark       # noqa: E402

V = mathutils.Vector
M = mathutils.Matrix

LETTER = "A"
A = TS.A                   # px per map side: 512 (the floor) unless TEX_PX names the kind
TEX_PX = {"board": 1024, "mapboard": 1024}    # readable faces (board rows, the map) + 3.4 m posts: 512 left them at 92-103 px/m
SEED = 20261205

# --------------------------------------------------------------------------------------
# Materials (sRGB, metal, smoothness). T7 set + the lodge stain (base_lodge.WOOD_TONE) + snow
# --------------------------------------------------------------------------------------

GALV, CHARCOAL, SHEETING, PLASTIC, TINT_BASE = TS.GALV, TS.CHARCOAL, TS.SHEETING, TS.PLASTIC, TS.TINT_BASE
TIMBER = ((0.295, 0.235, 0.185), 0.0, 0.30)    # base_lodge.WOOD_TONE: one stain for logs, frames and roofs
END_GRAIN = ((0.50, 0.385, 0.27), 0.0, 0.22)   # sawn log ends, lighter than the bark side
SNOW = ((0.92, 0.935, 0.96), 0.0, 0.32)
SLATE = ((0.205, 0.215, 0.232), 0.0, 0.40)     # blank WE fields on the board: a slat one step lighter than the panel
LENS_RIM = ((0.03, 0.03, 0.035), 0.0, 0.50)
LENS = {   # (BaseColor lit, BaseColor dark, emitted sRGB)
    "green": ((0.50, 0.95, 0.58), (0.05, 0.17, 0.08), (0.15, 1.00, 0.35)),
    "red": ((1.00, 0.50, 0.44), (0.22, 0.035, 0.03), (1.00, 0.12, 0.06)),
}
LENS_SMOOTH = 0.85
EMISSIVE_PROPERTIES = dict(purpose=34, color=(1, 1, 1, 1), colorOff=(0, 0, 0, 1), intensity=2.0,
                           luminance=0, responseTime=0.05, animationIndex=-1, materialId=0)

HUB_FLAT = (170, 180, 190)      # --hubDiffFlat: the light blue-gray of the trail blades
BLADE_ROWS = (("Lift", CHARCOAL[0]), ("Trail", tuple(round(c / 255.0, 4) for c in HUB_FLAT)))
WE_INK = {"Lift": "F2F1EBFF", "Trail": "1C1D20FF"}
SYMBOL_SRGB = TS.SYMBOL_SRGB

# --------------------------------------------------------------------------------------
# Geometry constants (meters)
# --------------------------------------------------------------------------------------

SINK = 0.75                         # posts below grade (origin = grade at the center): 1.5 m fall across the posts
LOG_R, LOG_N = 0.11, 10             # gantry posts
POST_TOP = 3.80
BEAM_R = 0.10
BEAM_Z = 3.86                       # beam axis; the post tops hide inside the beam
BEAM_OVER = 0.30                    # beam past each post center
SNOW_PROFILE = ((-0.088, 0.045), (-0.075, 0.085), (-0.045, 0.118), (0.0, 0.130), (0.045, 0.118), (0.075, 0.085),
                (0.088, 0.045))     # (y, z above the beam axis), over the top; ends sit just inside the log
SNOW_END = 0.10                     # snow stops this far from the beam end
SNOW_TAPER = 0.08                   # tapered end length
HOOK_DX = 0.50                      # strap / eye bolt x (every blade width hangs at +-0.50)
EYE = dict(hx=0.016, hy=0.012, h=0.035)
HOOK_Z = BEAM_Z - BEAM_R - EYE["h"]  # strap tops of the top blade
ROW_Y_TWO = 0.030                   # two-sided gantry: blade mid-planes at y -+0.030 (25 mm blades, 35 mm gap)

BLADE_H, BLADE_T, BLADE_C, GAP = 0.26, 0.025, 0.006, 0.06
PITCH = BLADE_H + GAP               # 0.32 m per blade in a stack
STACK_MAX = 5
STRAP = dict(hx=0.0125, hy=0.003)
GROOVE = dict(e=0.014, hw=0.006)    # routed border: center line 14 mm in from the edge, 12 mm wide
SLOT = dict(margin=0.03, gap=0.02, arrow=0.20, symbol=0.30)   # blade face layout (L: arrow | symbol | name)

PLATE_H, PLATE_T, PLATE_BAND = 0.20, 0.006, 0.007
SYM_SCALE = 1.0 / 3.0               # T7 board symbols (0.60 board) on a 0.20 plate

BOARD = dict(W=1.40, H=1.00, ZC=1.90, T=0.030, POST_DX=0.55, POST_R=0.09, FRAME=0.07, FRAME_D=0.035)
MAPB = dict(W=2.20, H=1.40, ZC=1.95, T=0.030, POST_DX=0.85, POST_R=0.10, FRAME=0.08, FRAME_D=0.035)
ROOF = dict(rise=0.22, slope=22.0, front=0.40, back=0.22, over=0.12, t=0.03, ridge=0.10)
LAMP = dict(hx=0.13, hz=0.065, d=0.07, lens_dx=0.065, lens_r=0.040, rim=0.006, hood_r=0.050, hood_d=0.045, hood_n=4)

CAPS = {"gantry": 240, "blade": 60, "plate": 16, "board": 200, "lamp": 60, "mapboard": 200}

ASSETS = {
    "SkiSignGantry18": dict(kind="gantry", clear=1.8, rows=1),
    "SkiSignGantry24": dict(kind="gantry", clear=2.4, rows=2),
    "SkiSignBlade12": dict(kind="blade", W=1.2),
    "SkiSignBlade16": dict(kind="blade", W=1.6),
    "SkiSignBlade20": dict(kind="blade", W=2.0),
    "SkiSignPlateArrow": dict(kind="plate", W=0.20, symbol="arrow"),
    "SkiSignPlateCircle": dict(kind="plate", W=0.20, symbol="circle", color="green"),
    "SkiSignPlateSquare": dict(kind="plate", W=0.20, symbol="square", color="blue"),
    "SkiSignPlateDiamond": dict(kind="plate", W=0.20, symbol="diamond", color="black"),
    "SkiSignPlateDouble": dict(kind="plate", W=0.30, symbol="double", color="black"),
    "SkiSignPlateLift": dict(kind="plate", W=0.20, symbol="lift"),
    "SkiLiftBoard": dict(kind="board", **BOARD),
    "SkiLiftBoardLampOpen": dict(kind="lamp", lit="green"),
    "SkiLiftBoardLampClosed": dict(kind="lamp", lit="red"),
    "SkiTrailMapBoard": dict(kind="mapboard", **MAPB),
}
# preview-only variant (not part of the set): the 1.8 m gantry without the modeled snow cap (July rule, report open call)
VARIANTS = {"SkiSignGantry18Bare": dict(kind="gantry", clear=1.8, rows=1, snow=False)}
ROWS = {"SkiSignBlade12": BLADE_ROWS, "SkiSignBlade16": BLADE_ROWS, "SkiSignBlade20": BLADE_ROWS}


def set_atlas(prefab):
    """The T7 toolkit reads its module global A (packer, UVs, mottle): point both at the map size of this asset."""
    global A
    A = TEX_PX.get(spec_of(prefab)["kind"], 512)
    TS.A = A
    return A


def spec_of(prefab):
    return ASSETS.get(prefab) or VARIANTS[prefab]


def mesh_name(prefab):
    return prefab + LETTER


def game(p):
    """Blender (x, y, z) -> prefab-local game frame (the importer negates x; Blender -Y = game +Z)."""
    return [round(-p[0] + 0.0, 4), round(p[2] + 0.0, 4), round(-p[1] + 0.0, 4)]


# --------------------------------------------------------------------------------------
# Geometry helpers on top of the T7 toolkit
# --------------------------------------------------------------------------------------

def face_auto(part, idx, isl, out, st):
    """An explicit-UV face whose winding is fixed here: reversed (with s mirrored, so the UVs stay unmirrored) when its
    Newell normal disagrees with `out`."""
    pts = [V(part.verts[i]) for i in idx]
    if TS._newell(pts).dot(V(out)) <= 0.0:
        idx = list(reversed(idx))
        st = [(-s, q) for s, q in reversed(st)]
    part.face(idx, isl, out, st=st)


def obox(B, part, key, mat, ppm, c, ex, ey, ez, h, skip=()):
    """Oriented box: center c, unit axes ex / ey / ez, half sizes h. One planar island per face (own normal)."""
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
        isl = B.isl(f"{key}{name}", mat, ppm, tuple(n))
        part.face([corner[x] for x in cs], isl, tuple(n))


def boxi(B, part, key, mat, ppm, lo, hi, skip=(), override=None):
    """Axis box with one island per face; `override` {dir: island} replaces chosen faces' islands."""
    isl = {}
    for d in ("-x", "+x", "-y", "+y", "-z", "+z"):
        if d in skip:
            continue
        isl[d] = (override or {}).get(d) or B.isl(f"{key}{d}", mat, ppm, TS._DIR[d])
    TS.box(part, lo, hi, lambda d: isl[d], skip=skip)


# --------------------------------------------------------------------------------------
# Builders
# --------------------------------------------------------------------------------------

def log_post(B, key, part, x, r, z0, z1, ppm=300):
    """A log post as stacked cylinders split at mid height: islands at most ~2.3 m long, so the packer keeps the scale.
    Island keys are shared by the two posts (identical (s, q)), so both posts reuse the same texels."""
    zm = round((z0 + z1) / 2.0, 3)
    isls = [B.isl(f"{key}_lo", "log", ppm) if not hasattr(B, key) else getattr(B, key)[0],
            B.isl(f"{key}_hi", "log", ppm) if not hasattr(B, key) else getattr(B, key)[1]]
    setattr(B, key, isls)
    TS.cylinder(part, (x, 0, 0), (0, 0, 1), r, z0, zm, LOG_N, isls[0])
    TS.cylinder(part, (x, 0, 0), (0, 0, 1), r, zm, z1, LOG_N, isls[1])


def post_x(clear):
    return clear / 2.0 + LOG_R


def build_gantry(spec):
    B = TS.Build()
    px = post_x(spec["clear"])
    # posts: one shared bark island (identical geometry in (s, q)), open ends (top hidden in the beam, foot underground)
    for k, sx in enumerate((-1, 1)):
        log_post(B, "bark_post", B.part(f"post_{k}"), sx * px, LOG_R, -SINK, POST_TOP)
    # beam along x, sawn ends
    L = 2.0 * (px + BEAM_OVER)
    beam = B.part("beam")
    ends = []
    for sgn in (1, -1):
        e = B.isl(f"end{sgn:+d}", "endgrain", 300, (sgn, 0, 0))
        e.center = (0.0, BEAM_Z)
        e.radius = BEAM_R
        ends.append(e)
    TS.cylinder(beam, (0, 0, BEAM_Z), (1, 0, 0), BEAM_R, -L / 2, 0.0, LOG_N, B.isl("bark_beam_l", "log", 300),
                cap_bot=ends[1])
    TS.cylinder(beam, (0, 0, BEAM_Z), (1, 0, 0), BEAM_R, 0.0, L / 2, LOG_N, B.isl("bark_beam_r", "log", 300),
                cap_top=ends[0])
    # snow cap: a profile swept along the beam with tapered ends
    if spec.get("snow", True):
        snow = B.part("snow")
        sisl = {-1: B.isl("snow_l", "snow", 260), 1: B.isl("snow_r", "snow", 260)}   # halves: one long strip caps the scale
        x1 = L / 2 - SNOW_END - SNOW_TAPER
        x2 = L / 2 - SNOW_END
        prof = [V((0.0, y, z)) for y, z in SNOW_PROFILE]
        u = [0.0]
        for i in range(1, len(prof)):
            u.append(u[-1] + (prof[i] - prof[i - 1]).length)
        z0 = SNOW_PROFILE[0][1]

        def ring(x, f):
            return [snow.v((x, y * (0.55 + 0.45 * f), BEAM_Z + z0 + (z - z0) * (0.45 + 0.55 * f))) for y, z in SNOW_PROFILE]

        rings = [(-x2, ring(-x2, 0.0)), (-x1, ring(-x1, 1.0)), (0.0, ring(0.0, 1.0)), (x1, ring(x1, 1.0)), (x2, ring(x2, 0.0))]
        for (xa, ra), (xb, rb) in zip(rings[:-1], rings[1:]):
            for i in range(len(SNOW_PROFILE) - 1):
                dy = SNOW_PROFILE[i + 1][0] - SNOW_PROFILE[i][0]
                dz = SNOW_PROFILE[i + 1][1] - SNOW_PROFILE[i][1]
                face_auto(snow, (ra[i], rb[i], rb[i + 1], ra[i + 1]), sisl[1 if xa + xb > 0 else -1], (0.0, -dz, dy),
                          [(xa, u[i]), (xb, u[i]), (xb, u[i + 1]), (xa, u[i + 1])])
        for sgn, r in ((1, rings[-1][1]), (-1, rings[0][1])):
            snow.face(r, B.isl(f"snowend{sgn:+d}", "snow", 260, (sgn, 0, 0)), (sgn, 0, 0))
    # eye bolts under the beam (rows: one-sided y = 0; two-sided y = -+ROW_Y_TWO)
    rows = (0.0,) if spec["rows"] == 1 else (-ROW_Y_TWO, ROW_Y_TWO)
    zt = BEAM_Z - BEAM_R * 0.8
    for r, y in enumerate(rows):
        for k, x in enumerate((-HOOK_DX, HOOK_DX)):
            eb = B.part(f"eye_{r}_{k}")
            boxi(B, eb, f"eye{r}{k}", "galv", 300, (x - EYE["hx"], y - EYE["hy"], HOOK_Z), (x + EYE["hx"], y + EYE["hy"], zt),
                 skip=("+z",))
    return B


def blade_slots(W):
    """Face layout (Blender x, blade-local). L = arrow at the viewer's left: arrow | symbol slot | name field."""
    m, g, pa, ps = SLOT["margin"], SLOT["gap"], SLOT["arrow"], SLOT["symbol"]
    arrow_c = -W / 2 + m + pa / 2
    sym0 = -W / 2 + m + pa + g
    sym1 = sym0 + ps
    name0, name1 = sym1 + g, W / 2 - m
    L = dict(arrow_center=arrow_c, symbol_slot=(sym0, sym1), name_field=(name0, name1))
    R = dict(arrow_center=-arrow_c, symbol_slot=(-sym1, -sym0), name_field=(-name1, -name0))
    return {"L": L, "R": R}


def blade_zc():
    return -GAP - BLADE_H / 2.0


def build_blade(spec):
    B = TS.Build()
    W, H, T, C = spec["W"], BLADE_H, BLADE_T, BLADE_C
    hx, hz, cz = W / 2.0, H / 2.0, blade_zc()
    yf, yb = -T / 2.0, T / 2.0
    face = B.isl("face", "blade_face", 600, (0, -1, 0))
    back = B.isl("back", "blade_back", 400, (0, 1, 0))
    edges = {d: B.isl(f"edge{d}", "tint", 400, TS._DIR[d]) for d in ("-x", "+x", "-z", "+z")}
    p = B.part("blade")
    sx = ((-1, -1), (1, -1), (1, 1), (-1, 1))
    F = [p.v((a * (hx - C), yf, cz + b * (hz - C))) for a, b in sx]
    O = [p.v((a * hx, yf + C, cz + b * hz)) for a, b in sx]
    Bk = [p.v((a * hx, yb, cz + b * hz)) for a, b in sx]
    p.face(F, face, (0, -1, 0))
    for d, i, j in (("-z", 0, 1), ("+x", 1, 2), ("+z", 2, 3), ("-x", 3, 0)):
        out = V(TS._DIR[d])
        p.face((O[i], O[j], F[j], F[i]), face, out + V((0, -1, 0)))
        p.face((O[i], O[j], Bk[j], Bk[i]), edges[d], out)
    p.face(Bk, back, (0, 1, 0))
    for k, x in enumerate((-HOOK_DX, HOOK_DX)):
        s = B.part(f"strap_{k}")
        boxi(B, s, f"strap{k}", "galv", 450, (x - STRAP["hx"], -STRAP["hy"], cz + hz - 0.012), (x + STRAP["hx"], STRAP["hy"], 0.0),
             skip=("-z",))
    return B


def build_plate(spec):
    B = TS.Build()
    hx, hz = spec["W"] / 2.0, PLATE_H / 2.0
    face = B.isl("face", "plate_face", 1000, (0, -1, 0))
    p = B.part("plate")
    boxi(B, p, "plate", "charcoal", 500, (-hx, -PLATE_T, -hz), (hx, 0.0, hz), override={"-y": face})
    return B


def _posts(B, d, top):
    for k, sx in enumerate((-1, 1)):
        log_post(B, "bark_post", B.part(f"post_{k}"), sx * d["POST_DX"], d["POST_R"], -SINK, top, ppm=200)


def _panel_y(d):
    yb = -d["POST_R"] * math.cos(math.pi / LOG_N)          # panel back on the post flats
    return yb, yb - d["T"], yb - d["T"] - d["FRAME_D"]      # back, front, frame front


def _roof(B, d, ztop):
    zr = ztop + ROOF["rise"]
    a = math.radians(ROOF["slope"])
    xh = d["W"] / 2.0 + ROOF["over"]
    p = B.part("roof")
    for key, sgn, length in (("roof_f", -1, ROOF["front"]), ("roof_b", 1, ROOF["back"])):
        ey = V((0.0, sgn * math.cos(a), -math.sin(a)))
        n = V((0.0, sgn * math.sin(a), math.cos(a)))
        mid = V((0.0, 0.0, zr)) + ey * (length / 2.0) + n * (ROOF["t"] / 2.0)
        obox(B, p, key, "timber", 200, mid, (1, 0, 0), ey, n, (xh, length / 2.0, ROOF["t"] / 2.0))
    r = B.part("ridge")
    boxi(B, r, "ridge", "timber", 180, (-d["POST_DX"] - 0.10, -0.05, zr - ROOF["ridge"]), (d["POST_DX"] + 0.10, 0.05, zr),
         skip=("+z",))
    return zr


def build_board(spec):
    """Lift-base board and trail map board: panel + frame on two posts, gable roof."""
    B = TS.Build()
    d = spec
    W, H, zc = d["W"], d["H"], d["ZC"]
    yb, yf, yfr = _panel_y(d)
    ztop = zc + H / 2.0
    _posts(B, d, ztop + ROOF["rise"] - 0.05)
    fmat = "map_face" if spec["kind"] == "mapboard" else "board_face"
    p = B.part("panel")
    boxi(B, p, "panel", "charcoal", 200, (-W / 2, yf, zc - H / 2), (W / 2, yb, zc + H / 2), skip=("-y", "+y"))
    # front and back split at x = 0 (two islands each: a 2.2 m face in one island would cap the whole pack scale)
    z0, z1 = zc - H / 2, zc + H / 2
    for half, (xa, xb) in (("L", (-W / 2, 0.0)), ("R", (0.0, W / 2))):
        q = [p.v((xa, yf, z0)), p.v((xb, yf, z0)), p.v((xb, yf, z1)), p.v((xa, yf, z1))]
        p.face(q, B.isl(f"panel{half}", fmat, 600, (0, -1, 0)), (0, -1, 0))
        q = [p.v((xa, yb, z0)), p.v((xb, yb, z0)), p.v((xb, yb, z1)), p.v((xa, yb, z1))]
        p.face(q, B.isl(f"panelback{half}", "panel_back", 160, (0, 1, 0)), (0, 1, 0))
    f = d["FRAME"]
    pieces = (((-W / 2, zc + H / 2 - f), (W / 2, zc + H / 2)), ((-W / 2, zc - H / 2), (W / 2, zc - H / 2 + f)),
              ((-W / 2, zc - H / 2 + f), (-W / 2 + f, zc + H / 2 - f)), ((W / 2 - f, zc - H / 2 + f), (W / 2, zc + H / 2 - f)))
    for k, ((x0, z0), (x1, z1)) in enumerate(pieces):
        fr = B.part(f"frame_{k}")
        skip = ("+y",) if k < 2 else ("+y", "-z", "+z")
        boxi(B, fr, f"frame{k}", "timber", 250, (x0, yfr, z0), (x1, yf, z1), skip=skip)
    _roof(B, d, ztop)
    return B


def build_lamp(spec):
    B = TS.Build()
    hx, hz, dd = LAMP["hx"], LAMP["hz"], LAMP["d"]
    face = B.isl("face", "lamp_face", 1000, (0, -1, 0))
    p = B.part("housing")
    boxi(B, p, "housing", "charcoal", 600, (-hx, -dd, -hz), (hx, 0.0, hz), skip=("+y",), override={"-y": face})
    n = LAMP["hood_n"]
    for k, sx in enumerate((-1, 1)):
        c = V((sx * LAMP["lens_dx"], -dd, 0.0))
        h = B.part(f"hood_{k}")
        for side, r, sgn in (("o", LAMP["hood_r"], 1.0), ("i", LAMP["hood_r"] - 0.003, -1.0)):
            isl = B.isl(f"hood{k}{side}", "charcoal", 600)
            arc = math.pi * r / n
            ring0 = [h.v(c + V((r * math.cos(math.pi * i / n), 0.0, r * math.sin(math.pi * i / n)))) for i in range(n + 1)]
            ring1 = [h.v(c + V((r * math.cos(math.pi * i / n), -LAMP["hood_d"], r * math.sin(math.pi * i / n)))) for i in range(n + 1)]
            for i in range(n):
                mid = math.pi * (i + 0.5) / n
                out = V((math.cos(mid), 0.0, math.sin(mid))) * sgn
                face_auto(h, (ring0[i], ring0[i + 1], ring1[i + 1], ring1[i]), isl, out,
                          [(i * arc, 0.0), ((i + 1) * arc, 0.0), ((i + 1) * arc, LAMP["hood_d"]), (i * arc, LAMP["hood_d"])])
    return B


BUILDERS = {"gantry": build_gantry, "blade": build_blade, "plate": build_plate, "board": build_board,
            "mapboard": build_board, "lamp": build_lamp}


def build_asset(prefab):
    spec = spec_of(prefab)
    set_atlas(prefab)
    B = BUILDERS[spec["kind"]](spec)
    g = TS.pack(B.islands)
    objs = [TS._make_object(p) for p in B.parts]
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
    ngons = [f for f in bm.faces if len(f.verts) > 4]
    if ngons:
        bmesh.ops.triangulate(bm, faces=ngons, quad_method="BEAUTY", ngon_method="BEAUTY")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    cs2_asset.store_part_table(obj, table)
    cs2_asset.shade_by_angle(obj, 40.0 if spec["kind"] in ("gantry", "board", "mapboard") else 66.0)
    return obj, B, g


# --------------------------------------------------------------------------------------
# Signed distances for the painted art (meters, plate / face coordinates, x = viewer right, z = up)
# --------------------------------------------------------------------------------------

def sd_rrect(x, z, cx, cz, hx, hz, r=0.0):
    qx, qz = np.abs(x - cx) - (hx - r), np.abs(z - cz) - (hz - r)
    return np.hypot(np.maximum(qx, 0.0), np.maximum(qz, 0.0)) + np.minimum(np.maximum(qx, qz), 0.0) - r


def sd_poly(x, z, pts):
    """Convex polygon, CCW: max of the edge half-plane distances (exact inside, close enough outside for AA)."""
    out = None
    for i in range(len(pts)):
        (x0, z0), (x1, z1) = pts[i], pts[(i + 1) % len(pts)]
        ex, ez = x1 - x0, z1 - z0
        L = math.hypot(ex, ez)
        d = ((x - x0) * ez - (z - z0) * ex) / L
        out = d if out is None else np.maximum(out, d)
    return out


def sd_capsule(x, z, a, b, r):
    ax, az = a
    bx, bz = b
    px, pz = x - ax, z - az
    vx, vz = bx - ax, bz - az
    t = np.clip((px * vx + pz * vz) / (vx * vx + vz * vz), 0.0, 1.0)
    return np.hypot(px - t * vx, pz - t * vz) - r


def sd_arrow(x, z):
    head = sd_poly(x, z, [(-0.078, 0.0), (-0.012, -0.064), (-0.012, 0.064)])
    shaft = sd_rrect(x, z, 0.031, 0.0, 0.049, 0.021, 0.004)
    return np.minimum(head, shaft)


ROPE = ((-0.085, 0.020), (0.085, 0.070))


def _rope_z(x):
    (x0, z0), (x1, z1) = ROPE
    return z0 + (x - x0) * (z1 - z0) / (x1 - x0)


def sd_lift(x, z):
    """Chairlift pictogram in the resort mark's style: rising rope, grip, hanger, L chair (back left, seat right)."""
    hxc = -0.021
    rope = sd_capsule(x, z, ROPE[0], ROPE[1], 0.0085)
    rz = _rope_z(hxc)
    grip = sd_rrect(x, z, hxc, rz, 0.016, 0.011, 0.003)
    hanger = sd_rrect(x, z, hxc, (rz - 0.018) / 2.0, 0.0065, (rz + 0.018) / 2.0)
    back = sd_rrect(x, z, -0.024, -0.044, 0.010, 0.030, 0.003)
    seat = sd_rrect(x, z, 0.007, -0.066, 0.041, 0.0085, 0.003)
    return np.minimum.reduce([rope, grip, hanger, back, seat])


def sd_hourglass(x, z):
    top = sd_poly(x, z, [(-0.032, 0.044), (0.0, 0.004), (0.032, 0.044)])
    bot = sd_poly(x, z, [(0.0, -0.004), (-0.032, -0.044), (0.032, -0.044)])
    bars = np.minimum(sd_rrect(x, z, 0.0, 0.052, 0.042, 0.007, 0.002), sd_rrect(x, z, 0.0, -0.052, 0.042, 0.007, 0.002))
    return np.minimum.reduce([top, bot, bars])


def sd_clock(x, z):
    ring = np.abs(np.hypot(x, z) - 0.046) - 0.008
    h1 = sd_rrect(x, z, 0.0, 0.015, 0.005, 0.020, 0.002)
    h2 = sd_rrect(x, z, 0.012, 0.0, 0.017, 0.005, 0.002)
    return np.minimum.reduce([ring, h1, h2])


def sd_symbol(symbol, x, z):
    if symbol == "arrow":
        return sd_arrow(x, z)
    if symbol == "lift":
        return sd_lift(x, z)
    s = SYM_SCALE
    return TS._symbol_sd(symbol, x / s, z / s) * s


_MARK = {}


def mark_cov(S, Q, cx, cz, h, k):
    """Resort mark coverage (lexa_mark) centered at (cx, cz), ink height h meters; 4 taps a texel."""
    d = 0.25 / k
    return 0.25 * sum(_mark_tap(S + a, Q + b, cx, cz, h, k) for a in (-d, d) for b in (-d, d))


def _mark_tap(S, Q, cx, cz, h, k):
    px = int(max(256, min(2048, h * k * 4)))
    if px not in _MARK:
        _MARK[px] = lexa_mark.coverage(px)
    cov = _MARK[px]
    rows, cols = cov.shape
    w = h * cols / rows
    u = (S - (cx - w / 2.0)) / w
    v = ((cz + h / 2.0) - Q) / h
    inside = (u >= 0) & (u < 1) & (v >= 0) & (v < 1)
    ci = np.clip((u * cols).astype(int), 0, cols - 1)
    ri = np.clip((v * rows).astype(int), 0, rows - 1)
    return np.where(inside, cov[ri, ci], 0.0)


# --------------------------------------------------------------------------------------
# Paint
# --------------------------------------------------------------------------------------

class Paint(TS.Paint):
    def __init__(self, shape):
        super().__init__(shape)
        self.emi = np.zeros(shape + (3,), np.float32)

    def scale_rgb(self, f):
        self.rgb = self.rgb * np.asarray(f, np.float32)[..., None]


def _grain(S, Q, seed):
    rng = np.random.default_rng(seed)
    ph = rng.uniform(0, 2 * math.pi, 6)
    s = S + 0.010 * np.sin(Q / 0.37 + ph[5])
    f = (0.50 * np.sin(2 * math.pi * s / 0.031 + ph[0]) + 0.30 * np.sin(2 * math.pi * s / 0.053 + ph[1])
         + 0.20 * np.sin(2 * math.pi * s / 0.023 + ph[2]))
    crack = np.exp(-((np.mod(s + ph[3] * 0.05, 0.19) - 0.095) / 0.003) ** 2) * (0.5 + 0.5 * np.sin(Q / 0.21 + ph[4]))
    return f, crack


def paint_log(P, S, Q, seed):
    P.solid(TIMBER)
    f, crack = _grain(S, Q, seed)
    P.scale_rgb(1.0 + 0.09 * f - 0.35 * crack)
    P.ns += 0.18 * f
    P.smooth = P.smooth - 0.06 * crack


def paint_endgrain(P, S, Q, isl, k):
    P.solid(END_GRAIN)
    cs, cq = isl.center
    rho = np.hypot(S - cs, Q - cq)
    rings = 0.5 + 0.5 * np.sin(2 * math.pi * rho / 0.012)
    P.scale_rgb(0.88 + 0.12 * rings)
    P.over(TS._cov(isl.radius * 0.93 - rho, k), TIMBER)        # the bark ring outside 0.93 r


def paint_blade_face(P, S, Q, k, W, front):
    P.solid(TINT_BASE, ctl=1.0)
    zc = blade_zc()
    if front:
        e = np.minimum(W / 2.0 - np.abs(S), BLADE_H / 2.0 - np.abs(Q - zc))
        vert = (W / 2.0 - np.abs(S)) < (BLADE_H / 2.0 - np.abs(Q - zc))
        de = e - GROOVE["e"]
        g = np.clip(1.0 - np.abs(de) / GROOVE["hw"], 0.0, 1.0)
        P.scale_rgb(1.0 - 0.18 * g)
        tilt = 0.55 * np.sign(de) * (g > 0)
        P.ns += np.where(vert, -np.sign(S), 0.0) * tilt
        P.nq += np.where(vert, 0.0, -np.sign(Q - zc)) * tilt
    for bx in (-HOOK_DX, HOOK_DX):
        P.bolt(S, Q, bx, zc + BLADE_H / 2.0 - 0.032, k)


def paint_plate_face(P, S, Q, k, spec):
    P.solid(SHEETING)
    sym = spec["symbol"]
    ink = (SYMBOL_SRGB[spec["color"]], 0.0, 0.50) if "color" in spec else CHARCOAL
    P.over(TS._cov(sd_symbol(sym, S, Q), k), ink)
    edge = np.minimum(spec["W"] / 2.0 - np.abs(S), PLATE_H / 2.0 - np.abs(Q))
    P.over(TS._cov(edge - PLATE_BAND, k), CHARCOAL)


def board_layout(d):
    """Lift board face layout (Blender x / z): header and three rows inside the frame."""
    W, H, zc, f = d["W"], d["H"], d["ZC"], d["FRAME"]
    x0, x1 = -W / 2 + f + 0.03, W / 2 - f - 0.03
    ztop = zc + H / 2 - f
    head = dict(icon=(x0 + 0.09, ztop - 0.11, 0.18), name=(x0 + 0.21, x1, ztop - 0.11), rule=ztop - 0.215)
    rows = []
    for i, key in enumerate(("status", "wait", "last")):
        zr = ztop - 0.33 - 0.19 * i
        rows.append(dict(key=key, z=zr, icon_x=x0 + 0.13, field=(x0 + 0.30, x1), h=0.15))
    return dict(x0=x0, x1=x1, head=head, rows=rows)


def paint_board_face(P, S, Q, k, d):
    P.solid(CHARCOAL)
    L = board_layout(d)
    ix, iz, ih = L["head"]["icon"]
    s = ih / PLATE_H
    P.over(TS._cov(sd_lift((S - ix) / s, (Q - iz) / s) * s, k), SHEETING)
    P.over(TS._cov(np.maximum(np.abs(Q - L["head"]["rule"]) - 0.006, np.abs(S - (L["x0"] + L["x1"]) / 2) - (L["x1"] - L["x0"]) / 2), k),
           SHEETING)
    for r in L["rows"]:
        f0, f1 = r["field"]
        P.over(TS._cov(sd_rrect(S, Q, (f0 + f1) / 2, r["z"], (f1 - f0) / 2, r["h"] / 2, 0.01), k), SLATE)
        for bx in (f0 + 0.025, f1 - 0.025):
            P.bolt(S, Q, bx, r["z"], k)
        if r["key"] == "wait":
            P.over(TS._cov(sd_hourglass(S - r["icon_x"], Q - r["z"]), k), SHEETING)
        elif r["key"] == "last":
            P.over(TS._cov(sd_clock(S - r["icon_x"], Q - r["z"]), k), SHEETING)


def paint_panel_back(P, S, Q, k, d):
    P.solid(CHARCOAL)
    h = min(0.45, d["H"] * 0.45)
    P.over(mark_cov(S, Q, 0.0, d["ZC"], h, k), SHEETING)


def _wave(u, a, f, ph):
    return a * np.sin(2 * math.pi * f * u + ph)


def paint_map_face(P, S, Q, k, d):
    """PLACEHOLDER trail map: generic peaks, forest, trails in the hub colors, two lifts, a title band with the mark."""
    W, H, zc, f = d["W"], d["H"], d["ZC"], d["FRAME"]
    u = (S + W / 2.0) / W
    v = (Q - (zc - H / 2.0)) / H
    ridge = 0.74 + 0.06 * np.sin(2 * math.pi * 1.3 * u + 0.4) + 0.04 * np.sin(2 * math.pi * 3.1 * u + 1.7)
    P.solid(((0.66, 0.79, 0.92), 0.0, 0.5))
    snowy = TS._cov((v - ridge) * H, k)
    shade = 0.90 + 0.08 * np.sin(2 * math.pi * (3.0 * u + 1.5 * v)) + 0.04 * np.sin(2 * math.pi * (7.0 * u - 2.0 * v) + 1.1)
    P.over(snowy, ((0.93, 0.945, 0.97), 0.0, 0.45))
    P.rgb = np.where(snowy[..., None] > 0.5, P.rgb * shade[..., None], P.rgb)
    forest = (_wave(u, 0.06, 2.3, 0.3) + _wave(v, 0.05, 3.1, 1.2) + 0.48 - v)
    fcov = TS._cov(-forest * H, k) * snowy
    P.over(fcov, ((0.15, 0.27, 0.17), 0.0, 0.3))
    P.rgb = P.rgb * (1.0 + 0.10 * fcov * np.sin(2 * math.pi * (2.0 * u + 1.3 * v) + 0.7))[..., None]
    # trails (map units -> meters: x = u * W, z = v * H)
    def line(pts, rgb, wpx=0.010):
        sd = None
        for a, b in zip(pts[:-1], pts[1:]):
            dist = sd_capsule(u * W, v * H, (a[0] * W, a[1] * H), (b[0] * W, b[1] * H), wpx)
            sd = dist if sd is None else np.minimum(sd, dist)
        P.over(TS._cov(sd, k) * snowy, (rgb, 0.0, 0.5))
    hub = TS.HUB_SRGB
    line([(0.24, 0.66), (0.27, 0.52), (0.21, 0.36), (0.29, 0.16)], hub["green"])
    line([(0.46, 0.70), (0.41, 0.55), (0.48, 0.40), (0.42, 0.18)], hub["blue"])
    line([(0.62, 0.72), (0.67, 0.56), (0.63, 0.38), (0.58, 0.16)], hub["black"])
    line([(0.80, 0.66), (0.84, 0.50), (0.78, 0.28)], hub["blue"])
    for a, b in (((0.33, 0.12), (0.46, 0.70)), ((0.66, 0.12), (0.80, 0.66))):
        sd = sd_capsule(u * W, v * H, (a[0] * W, a[1] * H), (b[0] * W, b[1] * H), 0.004)
        P.over(TS._cov(sd, k), CHARCOAL)
        for t in np.linspace(0.0, 1.0, 6):
            P.over(TS._cov(np.hypot(u * W - (a[0] + t * (b[0] - a[0])) * W, v * H - (a[1] + t * (b[1] - a[1])) * H) - 0.012, k),
                   CHARCOAL)
    # title band (blank: a name field for a later WE layout) with the mark at the left
    P.over(TS._cov((zc + H / 2 - f - 0.16) - Q, k), CHARCOAL)
    P.over(mark_cov(S, Q, -W / 2 + f + 0.13, zc + H / 2 - f - 0.08, 0.12, k), SHEETING)


def paint_lamp_face(P, S, Q, k, spec):
    P.solid(CHARCOAL)
    for color, sx in (("green", -1), ("red", 1)):
        cx = sx * LAMP["lens_dx"]
        rho = np.hypot(S - cx, Q)
        lit = spec["lit"] == color
        on, off, emi = LENS[color]
        P.over(TS._cov(rho - (LAMP["lens_r"] + LAMP["rim"]), k), LENS_RIM)
        cov = TS._cov(rho - LAMP["lens_r"], k)
        ripple = 0.94 + 0.06 * np.cos(2 * math.pi * rho / 0.010)
        P.over(cov, (on if lit else off, 0.0, LENS_SMOOTH))
        P.rgb = P.rgb * np.where(cov[..., None] > 0.5, ripple[..., None], 1.0)
        tilt = 0.35 * np.clip(rho / LAMP["lens_r"], 0, 1) * cov
        dd = np.maximum(rho, 1e-6)
        P.ns += tilt * (S - cx) / dd
        P.nq += tilt * Q / dd
        if lit:
            P.emi = P.emi * (1.0 - cov[..., None]) + np.asarray(emi, np.float32) * cov[..., None]


def paint_island(prefab, isl, S, Q, k):
    spec = spec_of(prefab)
    P = Paint(S.shape)
    m = isl.mat
    seed = SEED + sum(map(ord, isl.key))
    if m == "log":
        paint_log(P, S, Q, seed)
    elif m == "endgrain":
        paint_endgrain(P, S, Q, isl, k)
    elif m == "timber":
        s0, s1, q0, q1 = isl.ext          # boards: grain runs along the long axis, streaks vary across the short one
        if (s1 - s0) > (q1 - q0):
            paint_log(P, Q, S, seed)
            P.nq, P.ns = P.ns * 0.5, P.nq * 0.0
        else:
            paint_log(P, S, Q, seed)
            P.ns *= 0.5
    elif m == "snow":
        P.solid(SNOW)
        P.scale_rgb(1.0 + 0.015 * np.sin(S / 0.05 + Q / 0.03))
    elif m == "blade_face":
        paint_blade_face(P, S, Q, k, spec["W"], True)
    elif m == "blade_back":
        paint_blade_face(P, S, Q, k, spec["W"], False)
    elif m == "tint":
        P.solid(TINT_BASE, ctl=1.0)
    elif m == "plate_face":
        paint_plate_face(P, S, Q, k, spec)
    elif m == "board_face":
        paint_board_face(P, S, Q, k, spec)
    elif m == "map_face":
        paint_map_face(P, S, Q, k, spec)
    elif m == "panel_back":
        paint_panel_back(P, S, Q, k, spec)
    elif m == "lamp_face":
        paint_lamp_face(P, S, Q, k, spec)
    else:
        P.solid({"galv": GALV, "charcoal": CHARCOAL, "plastic": PLASTIC}[m])
    return P


def has_emissive(prefab):
    return spec_of(prefab)["kind"] == "lamp"


def paint_maps(prefab, B):
    rng = np.random.default_rng(SEED + sum(map(ord, prefab)))
    lf = TS._lowfreq(rng)
    base = np.zeros((A, A, 4), np.float32)
    nrm = np.zeros((A, A, 4), np.float32)
    msk = np.zeros((A, A, 4), np.float32)
    ctl = np.zeros((A, A, 4), np.float32)
    emi = np.zeros((A, A, 4), np.float32)
    base[..., :3] = 0.5
    nrm[..., 0] = nrm[..., 1] = 0.5
    nrm[..., 2] = nrm[..., 3] = 1.0
    emi[..., 3] = 1.0
    for isl in B.islands:
        x0, y0, w, h, rot = isl.place
        s0, s1, q0, q1 = isl.ext
        k = isl.k
        PX, PY = np.meshgrid(np.arange(x0, x0 + w) + 0.5, np.arange(y0, y0 + h) + 0.5)
        if not rot:
            S, Q = s0 + (PX - x0 - TS.PAD) / k, q0 + (PY - y0 - TS.PAD) / k
        else:
            Q, S = q1 - (PX - x0 - TS.PAD) / k, s0 + (PY - y0 - TS.PAD) / k
        P = paint_island(prefab, isl, S, Q, k)
        ys, xs = slice(y0, y0 + h), slice(x0, x0 + w)
        mott = lf[ys, xs]
        base[ys, xs, :3] = P.rgb * (1.0 + 0.02 * mott)[..., None]
        msk[ys, xs, 0] = P.metal
        msk[ys, xs, 3] = P.smooth + 0.03 * mott
        ctl[ys, xs, 1] = P.ctl
        emi[ys, xs, :3] = P.emi
        nu, nv = (P.ns, P.nq) if not rot else (-P.nq, P.ns)
        nz = np.sqrt(np.clip(1.0 - nu * nu - nv * nv, 0.0, 1.0))
        nrm[ys, xs, 0] = 0.5 + 0.5 * nu
        nrm[ys, xs, 1] = 0.5 + 0.5 * nv
        nrm[ys, xs, 2] = 0.5 + 0.5 * nz
    for arr in (base, nrm, msk, ctl, emi):
        np.clip(arr, 0.0, 1.0, out=arr)
    base[..., 3] = 1.0
    emi[..., 3] = 1.0
    msk[..., 1] = msk[..., 2] = 0.0
    ctl[..., 0] = ctl[..., 2] = ctl[..., 3] = 0.0
    maps = {"BaseColor": (base, False), "Normal": (nrm, True), "MaskMap": (msk, True), "ControlMask": (ctl, True)}
    if has_emissive(prefab):
        maps["Emissive"] = (emi, False)
    return maps


def write_maps(prefab, B, asset_dir):
    name = mesh_name(prefab)
    maps = paint_maps(prefab, B)
    for suffix, (arr, is_data) in maps.items():
        cs2_asset._write_png_raw(os.path.join(asset_dir, f"{name}_{suffix}.png"), f"{name}_{suffix}", arr, A, is_data)
    return list(maps)


# --------------------------------------------------------------------------------------
# Contracts
# --------------------------------------------------------------------------------------

def contracts(prefab, obj, B):
    spec = spec_of(prefab)
    kind = spec["kind"]
    fails = []
    me = obj.data
    tris = cs2_asset.tri_count(obj)
    cap = CAPS[kind]
    if tris > cap:
        fails.append(f"tris {tris} > cap {cap}")
    co = np.array([v.co[:] for v in me.vertices])
    lo, hi = co.min(axis=0), co.max(axis=0)
    if kind in ("gantry", "board", "mapboard") and abs(lo[2] + SINK) > 1e-5:
        fails.append(f"post foot {lo[2]:.4f} != -SINK")
    if kind == "blade" and abs(hi[2]) > 1e-5:
        fails.append(f"hang point: max z {hi[2]:.4f} != 0")
    if kind in ("plate", "lamp") and abs(hi[1]) > 1e-5:
        fails.append(f"mount: back face y {hi[1]:.4f} != 0")
    if kind == "gantry":
        # the widest blade that may hang here clears both posts by 0.15 m
        wmax = max(s["W"] for s in ASSETS.values() if s["kind"] == "blade" and s["W"] <= spec["clear"] - 0.2 + 1e-6)
        if wmax / 2 + 0.10 > spec["clear"] / 2:
            fails.append("widest blade does not clear the posts")
        if HOOK_Z - STACK_MAX * PITCH < 2.0:
            fails.append(f"a {STACK_MAX}-blade stack ends below 2.0 m")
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
    for i in B.islands:
        if (i.key == "face" or i.key in ("panelL", "panelR")) and i.frame[2].y > -0.99:
            fails.append(f"readable island {i.key} does not face -Y (prefab +Z)")
    if fails:
        raise RuntimeError(f"{obj.name}: contracts FAILED: " + "; ".join(fails))
    dens = {i.key: round(i.k, 1) for i in B.islands}
    out = {"tris": tris, "cap": cap, "verts": len(me.vertices), "faces": len(me.polygons),
           "bounds_blender_m": [[round(float(v), 4) for v in lo], [round(float(v), 4) for v in hi]], "px_per_m": dens}
    print(f"[junction_signs] {obj.name}: contracts hold, {tris} tris (cap {cap}), px/m min {min(dens.values()):.0f} "
          f"max {max(dens.values()):.0f}")
    return out


def bounds_prefab(obj):
    co = np.array([v.co[:] for v in obj.data.vertices])
    g = np.stack([-co[:, 0], co[:, 2], -co[:, 1]], axis=1)
    return {"min": [round(float(v), 4) for v in g.min(axis=0)], "max": [round(float(v), 4) for v in g.max(axis=0)]}


# --------------------------------------------------------------------------------------
# Code contract (game frame) and the Write Everywhere layouts
# --------------------------------------------------------------------------------------

def code_contract(prefab):
    spec = spec_of(prefab)
    kind = spec["kind"]
    if kind == "gantry":
        rows = (0.0,) if spec["rows"] == 1 else (-ROW_Y_TWO, ROW_Y_TWO)
        return {"stack": "one-sided" if spec["rows"] == 1 else "two-sided (back-to-back)",
                "hang_rows": [{"origin_game": game((0.0, y, HOOK_Z)), "blade_facing": "+Z" if y <= 0 else "-Z (yaw 180)"}
                              for y in rows],
                "blade_k_origin": "hang row origin - (0, k * pitch, 0)", "pitch_m": PITCH, "stack_max": STACK_MAX,
                "lowest_blade_bottom_m": round(HOOK_Z - STACK_MAX * PITCH, 3),
                "blade_widths": [s["W"] for s in ASSETS.values() if s["kind"] == "blade" and s["W"] <= spec["clear"] - 0.2 + 1e-6],
                "post_centers_x_game": [round(post_x(spec["clear"]), 4), round(-post_x(spec["clear"]), 4)],
                "posts_sink_m": SINK, "max_fall_across_posts_m": 2 * SINK}
    if kind == "blade":
        W = spec["W"]
        zc = blade_zc()
        yf = -BLADE_T / 2.0
        out = {"origin": "hang point (strap tops, blade mid-plane)", "front_face_z_game": round(-yf, 4),
               "face_center_y_game": round(zc, 4), "pitch_m": PITCH, "color_rows": [n for n, _c in BLADE_ROWS],
               "plates_mount": "plate origin (its back center) on the front face: z_game = front_face_z_game"}
        for side, sl in blade_slots(W).items():
            out[f"layout_{side}"] = {
                "arrow_plate_origin_game": game((sl["arrow_center"], yf, zc)),
                "arrow_roll_deg_about_+Z": 0 if side == "L" else 180,
                "symbol_slot_x_game": sorted(round(-x, 4) for x in sl["symbol_slot"]),
                "single_symbol_origin_game": game(((sl["symbol_slot"][1] - 0.10) if side == "L" else (sl["symbol_slot"][0] + 0.10), yf, zc)),
                "double_symbol_origin_game": game((sum(sl["symbol_slot"]) / 2.0, yf, zc)),
                "name_field_x_game": sorted(round(-x, 4) for x in sl["name_field"]),
                "name_field_width_m": round(sl["name_field"][1] - sl["name_field"][0], 4)}
        return out
    if kind == "plate":
        return {"origin": "back face center", "size_m": [spec["W"], PLATE_H], "thickness_m": PLATE_T,
                "arrow": "points to the viewer's left; right = roll 180 about the face normal; ahead = roll 90 (sign [U])"
                if spec["symbol"] == "arrow" else None}
    if kind == "board":
        L = board_layout(spec)
        yb, yf, yfr = _panel_y(spec)
        r0 = L["rows"][0]
        return {"lamp_origin_game": game((r0["icon_x"], yf, r0["z"])),
                "lamp_meshes": {"open": "SkiLiftBoardLampOpen", "closed": "SkiLiftBoardLampClosed"},
                "posts_sink_m": SINK, "footprint_m": [round(spec["W"] + 2 * ROOF["over"], 3), round(ROOF["front"] + ROOF["back"], 3)]}
    if kind == "lamp":
        return {"origin": "back face center (on the board panel)", "lit": spec["lit"],
                "emissive_properties_surgery": EMISSIVE_PROPERTIES}
    return {"posts_sink_m": SINK}


def _f(v):
    return "0" if abs(v) < 5e-5 else f"{v:.4f}".rstrip("0").rstrip(".")


def _node(name, pos, scale, maxw, ink, formula, align, emissive=0.0):
    return f"""    <self itemName="{name}">
      <transform alignment="{align}" arrayAxisOrder="XYZ">
        <offsetPosition x="{_f(pos[0])}" y="{_f(pos[1])}" z="{_f(pos[2])}" />
        <offsetRotation x="0" y="0" z="0" />
        <scale x="{_f(scale)}" y="{_f(scale)}" z="1" />
        <mustDraw>1</mustDraw>
        <instanceCount>-1</instanceCount>
        <arraySpacingData />
        <arrayInstancesData>
          <defaultValue x="1" y="1" z="1" />
        </arrayInstancesData>
      </transform>
      <textMesh fontName="" rescaleHeightOnTextOverflow="true">
        <text formulae="{formula}"></text>
        <MaxWidthMeters>{_f(maxw)}</MaxWidthMeters>
      </textMesh>
      <defaultStyle>
        <color>{ink}</color>
        <emissiveColor>{ink}</emissiveColor>
        <metallic>0</metallic>
        <smoothness>0.2</smoothness>
        <emissiveIntensity>{_f(emissive)}</emissiveIntensity>
        <emissiveExposureWeight>0</emissiveExposureWeight>
        <coatStrength>0</coatStrength>
        <colorMask1>FFFFFF</colorMask1>
        <colorMask2>FFFFFF</colorMask2>
        <colorMask3>FFFFFF</colorMask3>
      </defaultStyle>
    </self>"""


WE_STANDOFF = 0.004
WE_CAP_PER_SCALE = 0.952          # cap height (m) per unit scale.y, Source Sans Pro (assets/we/gen_layouts.ps1)
WE_BLADE_CAP = 0.10
WE_BOARD_CAP = {"name": 0.090, "row": 0.072}
WE_FN = "&amp;SkiResortMod.SkiSignWe;"


def we_text_fields():
    """Every WE text field: {object prefab: [(itemName, blender center, width, cap, align, ink, formula)]}."""
    out = {}
    zc = blade_zc()
    yf = -BLADE_T / 2.0
    for prefab, spec in ASSETS.items():
        if spec["kind"] != "blade":
            continue
        w = prefab[len("SkiSignBlade"):]
        for side, sl in blade_slots(spec["W"]).items():
            n0, n1 = sl["name_field"]
            pad = 0.01
            # L: text starts at the field's viewer-left edge; R: it ends at the viewer-right edge
            x = n0 + pad if side == "L" else n1 - pad
            for color, _c in BLADE_ROWS:
                out[f"SkiSignBlade{w}{color}{side}"] = [("Name", (x, yf, zc), n1 - n0 - 2 * pad, WE_BLADE_CAP,
                                                         "Left" if side == "L" else "Right", WE_INK[color], WE_FN + "BladeText")]
    d = ASSETS["SkiLiftBoard"]
    L = board_layout(d)
    _yb, yf, _yfr = _panel_y(d)
    hx0, hx1, hz = L["head"]["name"]
    fields = [("Lift name", (hx0, yf, hz), hx1 - hx0, WE_BOARD_CAP["name"], "Left", "F2F1EBFF", WE_FN + "LiftName")]
    for r, (label, fn) in zip(L["rows"], (("Status", "LiftStatus"), ("Wait", "LiftWait"), ("Last ride", "LastRide"))):
        f0, f1 = r["field"]
        fields.append((label, (f0 + 0.03, yf, r["z"]), f1 - f0 - 0.06, WE_BOARD_CAP["row"], "Left", "F2F1EBFF", WE_FN + fn))
    out["SkiLiftBoard"] = fields
    return out


def write_we(we_dir):
    root = os.path.join(os.path.abspath(we_dir), "K45_WE", "layouts")
    os.makedirs(root, exist_ok=True)
    written = []
    for prefab, fields in we_text_fields().items():
        nodes = []
        for name, c, width, cap, align, ink, fn in fields:
            pos = game(c)
            pos[2] = round(pos[2] + WE_STANDOFF, 4)
            nodes.append(_node(name, pos, cap / WE_CAP_PER_SCALE, width, ink, fn, align))
        txt = ("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
               f"<!-- Write Everywhere default layout for {prefab} (optional: the mod works without WE). Generated by\n"
               "     assets/blender/junction_signs.py (T324 art A) from the same constants as the mesh: VARIANT N (x negated).\n"
               "     Frame = prefab-local game meters, offset = text field anchor on the front face + 4 mm, rotation y 0 faces +Z.\n"
               "     Formulae name static methods the T325 integration registers; update groups are added there. Never add hideMesh. -->\n"
               "<WELayout>\n  <children>\n" + "\n".join(nodes) + "\n  </children>\n</WELayout>\n")
        path = os.path.join(root, f"{prefab}.wedefault.xml")
        with open(path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(txt)
        written.append(path)
    print(f"[junction_signs] wrote {len(written)} WE layouts -> {root}")
    return written


# --------------------------------------------------------------------------------------
# Export + per-asset previews
# --------------------------------------------------------------------------------------

VIEWS = (("front", (0.0, -1.0, 0.12)), ("three_quarter", (0.9, -1.1, 0.45)), ("side", (1.0, 0.0, 0.08)),
         ("back", (-0.7, 1.0, 0.25)), ("top", (0.25, -0.4, 1.0)))


def default_tint(prefab):
    rows = ROWS.get(prefab)
    return {"G": TS.srgb_to_linear(rows[0][1])} if rows else None


def color_properties(prefab):
    rows = ROWS.get(prefab)
    if not rows:
        return None
    return {"slot": "G = slot 2 = m_Colors[1]", "rows_srgb": [
        {"row": i, "name": n, "m_Colors": [list(TS.SLOT1_DEFAULT) + [1], list(c) + [1], [1, 1, 1, 1]]}
        for i, (n, c) in enumerate(rows)], "pick": "by seed (TrailSignSystem.SeedOf idiom)"}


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
    maps = write_maps(prefab, B, asset_dir)
    cs2_asset.write_settings(asset_dir, name)
    cs2_asset.export_fbx(obj, os.path.join(asset_dir, f"{name}.fbx"))
    set_atlas(prefab)
    vspec = {"kind": "prop", "lod0_cap": held["cap"], "min_texture": 512, "expected_lods": (0,)}
    findings, summary = cs2_validate.validate_asset_folder_ex(asset_dir, name, vspec)
    findings = list(findings) + list(cs2_validate.validate_mesh(obj, kind="hung"))
    errors = [f for f in findings if f[0] == "ERROR"]
    warns = [f for f in findings if f[0] == "WARN"]
    for f in errors + warns:
        print(f"[junction_signs] {name} {f[0]} {f[1]}: {f[2]}")
    if errors:
        raise RuntimeError(f"{name}: validation errors: {errors}")
    data = {
        "generator": "assets/blender/junction_signs.py", "args": list(args or []), "ticket": "T324 art A",
        "kind": "prop (code-placed by the T324 sign system, never saved)", "object_prefab": prefab,
        "mesh_prefab": f"{name} Mesh", "tris": {"LOD0": held["tris"]}, "lod0_cap": held["cap"], "lods": "LOD0 only",
        "texture_px": A, "maps": maps, "pack_scale": round(g, 3), "bounds_m": bounds_prefab(obj), "contracts": held,
        "facing": "readable side = prefab +Z (Blender -Y)", "code_contract": code_contract(prefab),
        "color_properties_surgery": color_properties(prefab),
        "validation": {"errors": 0, "warnings": len(warns), "warn_list": [f"{c}: {m}" for _l, c, m in warns]},
    }
    if preview_dir:
        import cs2_preview
        pdir = os.path.abspath(preview_dir)
        tint = default_tint(prefab)
        # blades hang below their origin and plates / lamps are centered on it: no ground plane for those
        gnd = spec_of(prefab)["kind"] not in ("blade", "plate", "lamp")
        paths = cs2_preview.preview(obj, asset_dir, name, pdir, modes=("pbr",), views=VIEWS, tint=tint, resolution=(800, 800),
                                    ground=gnd)
        paths += cs2_preview.preview(obj, asset_dir, name, pdir, modes=("density",), views=VIEWS[1:2], tint=tint,
                                     resolution=(800, 800), ground=gnd)
        sheet = os.path.join(pdir, f"{name}_views.png")
        cs2_preview._write_rgba(sheet, cs2_preview._hstack(
            [cs2_preview._load_rgba(os.path.join(pdir, f"{name}_pbr_{v}.png")) for v, _d in VIEWS]))
        data["previews"] = [os.path.basename(p) for p in paths] + [os.path.basename(sheet)]
    cs2_validate.write_manifest(asset_dir, name, data)
    print(f"[junction_signs] exported {asset_dir}: {held['tris']} tris, {A} px x {len(maps)} maps, 0 errors / {len(warns)} warnings")
    return asset_dir, obj, data


# --------------------------------------------------------------------------------------
# Scene shots: close-ups, lineup, game distances, the junction (sample names: PREVIEW ONLY)
# --------------------------------------------------------------------------------------

def _txt_mat(rig, P, rgb, name):
    mat = rig.track_data(bpy.data.materials, bpy.data.materials.new(name))
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    lin = TS.srgb_to_linear(rgb)
    bsdf.inputs["Base Color"].default_value = (*lin, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.8
    return mat


def shots(built, out_dir, samples=None):
    """`built`: {prefab: (obj, asset_dir)}. Renders T324ArtA_*.png into out_dir."""
    import cs2_preview as P
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    first = next(iter(built.values()))[0]
    rig = P._Rig(first, samples)
    first.hide_render = True
    written = []
    meshes = {}
    mats = {}

    def mesh_for(prefab, row):
        key = (prefab, row)
        if key not in meshes:
            obj, adir = built[prefab]
            me = rig.track_data(bpy.data.meshes, obj.data.copy())
            tint = {"G": TS.srgb_to_linear(dict(ROWS[prefab])[row])} if row is not None else None
            me.materials.clear()
            me.materials.append(P._pbr_material(rig, adir, mesh_name(prefab), tint, mat_name=f"T324A_{prefab}_{row}"))
            meshes[key] = me
        return meshes[key]

    def inst(prefab, row, mw):
        o = rig.track(bpy.data.objects.new(f"J_{prefab}_{len(rig.objects)}", mesh_for(prefab, row)))
        bpy.context.collection.objects.link(o)
        o.matrix_world = mw
        o.hide_render = True
        return o

    def text(body, mw, size, align, rgb):
        cu = rig.track_data(bpy.data.curves, bpy.data.curves.new(f"JT_{len(rig.objects)}", type="FONT"))
        cu.body = body
        cu.size = size
        cu.align_x = align
        cu.align_y = "CENTER"
        key = tuple(rgb)
        if key not in mats:
            mats[key] = _txt_mat(rig, P, rgb, f"T324A_text_{len(mats)}")
        cu.materials.append(mats[key])
        o = rig.track(bpy.data.objects.new(f"J_text_{len(rig.objects)}", cu))
        bpy.context.collection.objects.link(o)
        o.matrix_world = mw
        o.hide_render = True
        return o

    def T(x, y, z):
        return M.Translation((x, y, z))

    def Rz(deg):
        return M.Rotation(math.radians(deg), 4, "Z")

    def Ry(deg):
        return M.Rotation(math.radians(deg), 4, "Y")

    RX90 = M.Rotation(math.radians(90.0), 4, "X")      # text plane (XY, normal +Z) -> faces -Y, reads +X
    INK = {k: tuple(int(v[i:i + 2], 16) / 255.0 for i in (0, 2, 4)) for k, v in WE_INK.items()}

    def fit_text(o, width):
        bpy.context.view_layer.update()
        w = o.dimensions.x
        if w > width:
            o.matrix_world = o.matrix_world @ M.Scale(width / w, 4)

    def plate_name(sym):
        return {"lift": "SkiSignPlateLift", "green": "SkiSignPlateCircle", "blue": "SkiSignPlateSquare",
                "black": "SkiSignPlateDiamond", "double": "SkiSignPlateDouble"}[sym]

    def blade_group(mw_blade, W, color, side, sym, name, names=True):
        group = [inst(f"SkiSignBlade{int(round(W * 10))}", color, mw_blade)]
        sl = blade_slots(W)[side]
        zc, yf = blade_zc(), -BLADE_T / 2.0
        roll = 0.0 if side == "L" else 180.0
        if sym == "up":
            roll = 90.0
        group.append(inst("SkiSignPlateArrow", None, mw_blade @ T(sl["arrow_center"], yf, zc) @ Ry(roll)))
        pn = plate_name(sym if sym != "up" else "green")
        s0, s1 = sl["symbol_slot"]
        if pn == "SkiSignPlateDouble":
            x = (s0 + s1) / 2.0
        else:
            x = (s1 - 0.10) if side == "L" else (s0 + 0.10)
        group.append(inst(pn, None, mw_blade @ T(x, yf, zc)))
        if names and name:
            n0, n1 = sl["name_field"]
            xa = n0 + 0.01 if side == "L" else n1 - 0.01
            o = text(name, mw_blade @ T(xa, yf - 0.002, zc - 0.004) @ RX90, WE_BLADE_CAP / 0.72, "LEFT" if side == "L" else "RIGHT",
                     INK[color])
            fit_text(o, n1 - n0 - 0.02)
            group.append(o)
        return group

    def gantry_group(prefab, mw, stacks, names=True):
        """stacks: list of rows; each row a list of (W, color, side, symbol, name) from the top."""
        group = [inst(prefab, None, mw)]
        spec = ASSETS[prefab]
        rows = (0.0,) if spec["rows"] == 1 else (-ROW_Y_TWO, ROW_Y_TWO)
        for (ry, blades) in zip(rows, stacks):
            for kk, (W, color, side, sym, name) in enumerate(blades):
                mwb = mw @ T(0.0, ry, HOOK_Z - kk * PITCH)
                if ry > 0:
                    mwb = mwb @ Rz(180.0)
                group += blade_group(mwb, W, color, side, sym, name, names)
        return group

    def board_group(mw, lamp="SkiLiftBoardLampOpen", names=True):
        d = ASSETS["SkiLiftBoard"]
        group = [inst("SkiLiftBoard", None, mw)]
        L = board_layout(d)
        _yb, yf, _yfr = _panel_y(d)
        r0 = L["rows"][0]
        if lamp in built:
            group.append(inst(lamp, None, mw @ T(r0["icon_x"], yf, r0["z"])))
        if names:
            vals = ("Storm Peak Express", "Open" if lamp.endswith("Open") else "Closed", "Wait 5 min", "Last ride 4:00 PM")
            for (label, c, width, cap, align, ink, fn), val in zip(we_text_fields()["SkiLiftBoard"], vals):
                o = text(val, mw @ T(c[0], c[1] - 0.003, c[2] - 0.003) @ RX90, cap / 0.72, "LEFT", (0.95, 0.945, 0.92))
                fit_text(o, width)
                group.append(o)
        return group

    try:
        cam = P._make_camera(rig)
        _w, sun = P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        ground.scale = (30.0, 30.0, 1.0)
        sc = rig.scene

        cap = None

        def caption(on):
            nonlocal cap
            if cap is None:
                cu = rig.track_data(bpy.data.curves, bpy.data.curves.new("JT_caption", type="FONT"))
                cu.body = "Names via Write Everywhere (preview only; the meshes carry no text)"
                cu.size = 0.028
                mat = rig.track_data(bpy.data.materials, bpy.data.materials.new("T324A_caption"))
                mat.use_nodes = True
                b = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
                b.inputs["Base Color"].default_value = (0.0, 0.0, 0.0, 1.0)
                b.inputs["Emission Color"].default_value = (1.0, 0.85, 0.2, 1.0)
                b.inputs["Emission Strength"].default_value = 3.0
                cu.materials.append(mat)
                cap = rig.track(bpy.data.objects.new("J_caption", cu))
                bpy.context.collection.objects.link(cap)
                cap.parent = cam
                cap.location = (-0.70, -0.385, -1.0)
            return [cap] if on else []

        def shot(label, group, target, direction, distance, res, world=None):
            nonlocal sun
            for o in rig.objects:
                if o.name.startswith("J_"):
                    o.hide_render = o not in group
            if cap is not None and cap in group:
                aspect = res[0] / res[1]
                half = math.tan(math.radians(P.VERTICAL_FOV_DEG) / 2.0)
                sc_ = min(1.0, aspect / 1.78)
                cap.location = (-half * aspect + 0.02, -half + 0.02, -1.0)
                cap.scale = (sc_, sc_, sc_)
            if world is not None:
                rig.objects.remove(sun)
                bpy.data.objects.remove(sun, do_unlink=True)
                _w2, sun = P._make_world(rig, **world)
            sc.render.resolution_x, sc.render.resolution_y = res
            P._aim(cam, target, direction, distance)
            path = os.path.join(out_dir, f"T324Art{LETTER}_{label}.png")
            written.append(P._render(rig, path, engine="EEVEE"))
            print(f"[junction_signs] shot -> {path}")
            if world is not None:
                rig.objects.remove(sun)
                bpy.data.objects.remove(sun, do_unlink=True)
                _w3, sun = P._make_world(rig, **P.NOON)

        I = M.Identity(4)
        # --- close-ups -------------------------------------------------------------------------------------------
        if "SkiSignGantry18" in built and "SkiSignBlade16" in built:
            g = gantry_group("SkiSignGantry18", I, [[(1.6, "Lift", "L", "lift", "Storm Peak Express"),
                                                    (1.2, "Trail", "L", "green", "Hot Cakes"),
                                                    (1.6, "Trail", "L", "blue", "Upper Ridge"),
                                                    (1.2, "Trail", "L", "black", "Chute 3"),
                                                    (1.6, "Trail", "L", "double", "to Lower Bowl")]])
            shot("gantry18_close", g + caption(True), (0.0, 0.0, 2.9), (0.45, -1.0, 0.05), 4.6, (1200, 1400))
            shot("gantry18_close_back", g, (0.0, 0.0, 2.9), (-0.45, 1.0, 0.05), 4.6, (1200, 1400))
            g2 = gantry_group("SkiSignGantry18", I, [[(1.6, "Lift", "L", "lift", None), (1.2, "Trail", "L", "green", None),
                                                     (1.6, "Trail", "L", "blue", None), (1.2, "Trail", "L", "black", None),
                                                     (1.6, "Trail", "L", "double", None)]], names=False)
            shot("gantry18_vanilla", g2, (0.0, 0.0, 2.9), (0.45, -1.0, 0.05), 4.6, (1200, 1400))
            shot("gantry18_beam_detail", g2, (0.55, 0.0, 3.6), (0.6, -1.0, 0.35), 1.4, (1200, 900))
        if "SkiSignGantry18Bare" in built:
            shot("gantry18bare_close", [inst("SkiSignGantry18Bare", None, I)], (0.0, 0.0, 3.0), (0.45, -1.0, 0.1), 4.6,
                 (1000, 1200))
        if "SkiSignGantry24" in built and "SkiSignBlade20" in built:
            g = gantry_group("SkiSignGantry24", I, [
                [(2.0, "Lift", "R", "lift", "Summit Gondola"), (1.6, "Trail", "R", "blue", "Glades Traverse"),
                 (2.0, "Trail", "R", "double", "The Chutes"), (1.2, "Trail", "R", "green", "Sunset")],
                [(2.0, "Lift", "L", "lift", "Storm Peak Express"), (1.6, "Trail", "L", "green", "Easy Street"),
                 (1.6, "Trail", "L", "up", "to Base Area")]])
            shot("gantry24_close", g + caption(True), (0.0, 0.0, 2.9), (0.45, -1.0, 0.05), 5.4, (1400, 1300))
            shot("gantry24_close_back", g + caption(True), (0.0, 0.0, 2.9), (-0.45, 1.0, 0.05), 5.4, (1400, 1300))
        if "SkiSignBlade16" in built:
            for color in ("Lift", "Trail"):
                for side, sym, nm in (("L", "lift" if color == "Lift" else "blue", "Storm Peak Express" if color == "Lift" else "Upper Ridge"),
                                      ("R", "lift" if color == "Lift" else "double", "Summit Gondola" if color == "Lift" else "The Chutes")):
                    g = blade_group(T(0, 0, 1.6), 1.6, color, side, sym, nm)
                    shot(f"blade16_{color.lower()}_{side}_close", g + caption(True), (0.0, 0.0, 1.6 + blade_zc()), (0.35, -1.0, 0.15),
                         1.6, (1400, 600))
            g = blade_group(T(0, 0, 1.6), 1.6, "Trail", "L", "green", None, names=False)
            shot("blade16_hardware", g, (-0.45, 0.0, 1.6 - 0.05), (0.5, -1.0, 0.45), 0.55, (1000, 800))
        for pn in ("SkiSignPlateArrow", "SkiSignPlateCircle", "SkiSignPlateSquare", "SkiSignPlateDiamond", "SkiSignPlateDouble",
                   "SkiSignPlateLift"):
            if pn in built:
                o = inst(pn, None, T(0, 0, 1.5))
                shot(f"{pn}_close", [o], (0.0, 0.0, 1.5), (0.25, -1.0, 0.1), 0.42 if ASSETS[pn]["W"] < 0.25 else 0.6, (700, 600))
        if "SkiLiftBoard" in built:
            b = board_group(I, "SkiLiftBoardLampOpen")
            shot("liftboard_close", b + caption(True), (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.6, (1200, 1100))
            b2 = board_group(I, "SkiLiftBoardLampClosed", names=False)
            shot("liftboard_vanilla_closed", b2, (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.6, (1200, 1100))
            shot("liftboard_back", b2, (0.0, 0.0, 1.9), (-0.45, 1.0, 0.05), 2.6, (1200, 1100))
            shot("liftboard_lamp_detail", b2, (-0.45, -0.2, 2.05), (0.35, -1.0, 0.2), 0.7, (1000, 800))
            shot("liftboard_dusk_open", board_group(I, "SkiLiftBoardLampOpen", names=False), (0.0, 0.0, 1.9),
                 (0.35, -1.0, 0.05), 2.6, (1200, 1100), world=P.DUSK)
            shot("liftboard_dusk_closed", b2, (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.6, (1200, 1100), world=P.DUSK)
        if "SkiTrailMapBoard" in built:
            m = [inst("SkiTrailMapBoard", None, I)]
            shot("mapboard_close", m, (0.0, 0.0, 1.95), (0.3, -1.0, 0.05), 3.4, (1300, 1100))
            shot("mapboard_back", m, (0.0, 0.0, 1.95), (-0.45, 1.0, 0.05), 3.4, (1300, 1100))

        # --- lineup ----------------------------------------------------------------------------------------------
        line = []
        x = 0.0
        for pn in ("SkiSignGantry18", "SkiSignGantry24"):
            if pn in built:
                x += post_x(ASSETS[pn]["clear"]) + 0.2
                line.append(inst(pn, None, T(x, 0, 0)))
                x += post_x(ASSETS[pn]["clear"]) + 0.6
        for pn in ("SkiSignBlade12", "SkiSignBlade16", "SkiSignBlade20"):
            if pn in built:
                W = ASSETS[pn]["W"]
                for j, (color, _c) in enumerate(BLADE_ROWS):
                    line.append(inst(pn, color, T(x + W / 2, 0, 2.2 - j * 0.4)))
                x += W + 0.3
        px0 = x
        for j, pn in enumerate(("SkiSignPlateArrow", "SkiSignPlateCircle", "SkiSignPlateSquare", "SkiSignPlateDiamond",
                                "SkiSignPlateDouble", "SkiSignPlateLift")):
            if pn in built:
                line.append(inst(pn, None, T(px0 + 0.2 + (j % 2) * 0.4, 0, 2.3 - (j // 2) * 0.35)))
        x = px0 + 1.1
        if "SkiLiftBoard" in built:
            x += 0.8
            line += board_group(T(x, 0, 0), "SkiLiftBoardLampOpen", names=False)
            line.append(inst("SkiLiftBoardLampClosed", None, T(x + 0.9, -0.2, 1.2)))
            x += 1.0
        if "SkiTrailMapBoard" in built:
            x += 1.4
            line.append(inst("SkiTrailMapBoard", None, T(x, 0, 0)))
            x += 1.3
        shot("lineup", line, (x / 2.0, 0.0, 2.0), (0.15, -1.0, 0.12), 0.62 * x + 1.5, (2400, 1000))

        # --- the junction scene (two gantries + map board + lift board), sample names PREVIEW ONLY ---------------
        need = ("SkiSignGantry18", "SkiSignGantry24", "SkiSignBlade12", "SkiSignBlade16", "SkiSignBlade20")
        if all(n in built for n in need):
            left = [(1.6, "Lift", "L", "lift", "Storm Peak Express"), (1.2, "Trail", "L", "green", "Hot Cakes"),
                    (1.6, "Trail", "L", "blue", "Upper Ridge"), (1.6, "Trail", "L", "blue", "to Lower Bowl")]
            right = [(2.0, "Lift", "R", "lift", "Summit Gondola"), (2.0, "Trail", "R", "double", "The Chutes"),
                     (1.6, "Trail", "R", "black", "Chute 3"), (1.6, "Trail", "R", "green", "Sunset"),
                     (1.6, "Trail", "R", "green", "Easy Street")]
            back = [(1.6, "Trail", "L", "up", "to Base Area")]

            def junction(names):
                j = gantry_group("SkiSignGantry18", T(-3.3, 0.0, 0.0) @ Rz(-8.0), [left], names)
                j += gantry_group("SkiSignGantry24", T(3.5, 0.4, 0.0) @ Rz(8.0), [right, back], names)
                if "SkiTrailMapBoard" in built:
                    j.append(inst("SkiTrailMapBoard", None, T(0.0, 2.2, 0.0)))
                if "SkiLiftBoard" in built:
                    j += board_group(T(8.6, 3.6, 0.0) @ Rz(16.0), "SkiLiftBoardLampOpen", names)
                return j

            J = junction(True)
            JV = junction(False)
            shot("junction_approach", J + caption(True), (0.6, 1.0, 2.6), (0.05, -1.0, 0.02), 11.5, (1920, 1080))
            shot("junction_three_quarter", J + caption(True), (1.5, 1.0, 2.4), (0.75, -1.0, 0.22), 13.0, (1920, 1080))
            shot("junction_vanilla", JV, (0.6, 1.0, 2.6), (0.05, -1.0, 0.02), 11.5, (1920, 1080))
            for dist in (15, 30, 60, 120):
                shot(f"game_{dist}m", JV, (1.0, 1.0, 2.0), (0.35, -1.0, 0.85), float(dist), (1920, 1080))
            for dist in (30, 60):
                shot(f"game_upslope_{dist}m", JV, (1.0, 1.0, 2.0), (0.35, 1.0, 0.85), float(dist), (1920, 1080))
    finally:
        rig.restore()
    return written


# --------------------------------------------------------------------------------------
# Command line
# --------------------------------------------------------------------------------------

def parse_args(argv):
    ap = argparse.ArgumentParser(prog="junction_signs.py", description="T324 junction sign set generator")
    ap.add_argument("--out", default=None, help="folder for the asset folders (scratch; never assets/import unasked)")
    ap.add_argument("--export", action="store_true")
    ap.add_argument("--only", nargs="*", default=None, help="object prefab names (default: the whole set)")
    ap.add_argument("--variants", action="store_true", help="also build the preview-only variants (gantry without snow)")
    ap.add_argument("--preview", default=None, help="per-asset preview folder (pbr x 5 views, density)")
    ap.add_argument("--shots", default=None, help="folder for T324ArtA_* close-ups, lineup, junction and game-distance shots")
    ap.add_argument("--we", default=None, help="folder for the Write Everywhere layouts (K45_WE/layouts/*.wedefault.xml)")
    ap.add_argument("--samples", type=int, default=None)
    return ap.parse_args(argv)


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parse_args(argv)
    TS.clear_scene()
    names = args.only or list(ASSETS)
    if args.variants:
        names += [n for n in VARIANTS if n not in names]
    for n in names:
        if n not in ASSETS and n not in VARIANTS:
            raise SystemExit(f"unknown asset {n!r}; one of {list(ASSETS) + list(VARIANTS)}")
    if args.we:
        write_we(args.we)
    if not args.export:
        for n in names:
            obj, B, g = build_asset(n)
            contracts(n, obj, B)
        print("[junction_signs] built (no export; pass --out <dir> --export)")
        return
    if not args.out:
        raise SystemExit("--export needs --out")
    built, summary = {}, {}
    for n in names:
        adir, obj, data = export_one(n, args.out, preview_dir=args.preview, args=argv)
        built[n] = (obj, adir)
        dens = data["contracts"]["px_per_m"]
        summary[n] = {"tris": data["tris"]["LOD0"], "cap": data["lod0_cap"], "warnings": data["validation"]["warn_list"],
                      "px_per_m_min": min(dens.values()), "px_per_m_face": dens.get("face") or dens.get("panelL")}
    if args.shots:
        shots(built, args.shots, samples=args.samples)
    if args.out:
        with open(os.path.join(os.path.abspath(args.out), "junction-signs-A.summary.json"), "w", encoding="utf-8") as fh:
            json.dump({"summary": summary, "code_contract": {n: code_contract(n) for n in names}}, fh, indent=1)
    print("[junction_signs] SUMMARY " + json.dumps(summary))


if __name__ == "__main__":
    main()
