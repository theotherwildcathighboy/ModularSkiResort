"""
junction_signs.py - T324 junction sign gantries, pointed sign blades, symbol plates, the lift-base boards with their
open / closed lamp, and the trail map board (generation B, art round B after docs/research/1.1/T324-ART-CRITIQUE.md).
Small scenery props that the T324 sign system stands at junctions and lift bases (code-placed, never saved). Names on the
blades and the live board rows come from the optional Write Everywhere mod (DECISIONS 752 / 756): this generator also
writes the WE default layouts, so the text fields and the meshes come from the same constants and cannot drift.

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python junction_signs.py -- \
        --out <scratch dir> --export [--only SkiSignGantry18 ...] [--preview <dir>] [--shots <dir>] [--we <dir>] \
        [--context <dir>]

Reuses the T7 trail sign pipeline (trail_signs.py: explicit geometry, islands, guillotine packer, painted numpy maps, contracts)
and its palette (the hub's difficulty tokens, the T7 sheeting / charcoal / galvanized set) plus the lodge timber stain.

THE SET (Blender meters: x lateral, z up, readable side -Y = prefab +Z. Game frame for code and WE: (-x, z, -y))
    SkiSignGantry18 / 24   Timber log gantry, no baked snow (DECISIONS 76: snow is the game's job). Two round log posts
        (0.26 m) 1.8 / 2.4 m apart (clear), a log crossbeam (0.24 m) on top, galvanized eye bolts under the beam where the
        top blade hangs. Posts sink 0.75 m below the origin (grade at the gantry center): a fall of up to 1.5 m across the
        posts still reads as planted. 18 = one stack (one row of eye bolts, blades face +Z); 24 = two-sided stack (two rows,
        back-to-back blades 60 mm apart, paired row by row at one width: see the code contract).
    SkiSignBlade<W><S>   Sign blade, W = 09 / 16 / 20 (0.9 / 1.6 / 2.0 m) x 0.32 m x 25 mm, S = L / R (pointed end to the
        viewer's left / right: direction reads from the silhouette) or C (square ends, "ahead"). The direction arrow is
        painted on a flush white panel at the arrow end (no arrow plate prop). A dark T7 rim runs round the blade on both
        faces. Two galvanized hanger straps at +-0.30 rise 60 mm from the top edge. Origin = the hang point (strap tops,
        blade mid-plane): blade k of a stack hangs PITCH lower than k - 1. Colorways by color row (ControlMask G = slot 2):
        Lift = T7 charcoal, Trail = light blue-gray (the hub's --hubDiffFlat). 09 is the no-WE stub (arrow + symbol only).
    SkiSignPlateCircle / Square / Diamond / Double / Lift   Raised symbol plates, 0.28 m (Double 0.42 x 0.28), white
        sheeting with the T7 symbols and a chairlift pictogram (rope, grip, hanger, chair with back, seat and footrest).
        Plates are 6 mm thick; origin = the center of the back face (it sits on the blade front, next to the arrow panel).
    SkiLiftBoard   Lift-base status board for Write Everywhere: a 1.40 x 1.00 m charcoal panel in a stained timber frame on
        two log posts under a gable roof. Header: the lift pictogram + a blank name field. Three rows (status with the lamp,
        wait, last ride) with an hourglass and a clock pictogram and blank slate fields for WE text. Back: the resort mark.
    SkiLiftBoardPlain   The same board for a game without WE: a face that is complete without text (a large lift
        pictogram and the lamp), never empty rows.
    SkiLiftBoardLampOpen / Closed   The status lamp: a charcoal housing with a green (left) and a red (right) 0.11 m lens
        under a shallow visor. Open lights the green lens, Closed the red one (_Emissive map, purpose 34 at surgery).
    SkiTrailMapBoard (optional)   A 2.2 x 1.4 m roofed board on two log posts; the face is a PLACEHOLDER painted map.

THE A2 SET (T355 art round A2, generation C, fix round 2026-12-06; the B meshes above are unchanged). --a2-shots renders the
A2ArtC_* scenes (close-ups, slopes, game distances, before / after pairs with --a2-before).
    Blade color row 2 "Lodge" (LODGE_ROW, stained brown 122 / 86 / 58): a lodge row uses the LIFT object prefab with Variation 2
        (light WE ink, the single-plate name start).
    SkiSignPlateLodgeC   0.28 plate, a charcoal chalet (sd_chalet: roof, chimney, snow line, door) on white, 70 % of the plate.
    SkiSignPlateDiscC   0.28 plate, a 0.21 m disc in the class color (ControlMask G, EU rows Green / Blue / Red / Black / Route).
    SkiTrailheadPlateCircleC / Square / Diamond / Double / Disc   The junction plates drawn at 0.40 for the trailhead socket.
    SkiSignSashClosed16C / 20C   A 90 mm safety-orange band, lower-left to upper-right corner of the blade core (one sash for L,
        R and C), black keylines and CLOSED along it at 80 % of the band (twice on the 20). Origin = the blade's origin + SashZ
        0.02 m: the band runs from the blade face to 2.5 mm in front of the plates.
    SkiSignAnchorDirectionC   Placeable anchor (T355e): one log post behind the blade plane and a 2.0 m log arm at the beam
        height, eye bolts at +-0.30: the gantry's hang row, so the gantry rows hang from it unchanged.
    SkiSignAnchorBoardC   Placeable anchor: the lift board frame and roof with a blank charcoal face and a thin keyline.
    SkiTrailheadNameStrip WE layout: the trail name (TrailheadName, centered, BladeGroup), written with the junction layouts.

WHAT IS NOT HERE: no names in any mesh or texture (the only printed word is the A2 sash's CLOSED, owner call 12).
Without Write Everywhere a blade is the stub (arrow + symbol on a colored
blade) and the base shows SkiLiftBoardPlain; with WE the layouts in --we draw the names and rows.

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

LETTER = "B"               # round B (critique 2026-12-04); A was never exported or imported
A = TS.A                   # px per map side: 512 (the floor) unless TEX_PX names the kind
TEX_PX = {"board": 1024, "mapboard": 1024,    # readable faces (board rows, the map) + 3.4 m posts: 512 left them at 92-103 px/m
          "sash": 1024}                         # A2 fix round (critique M4): CLOSED at 80 % of the band blurred at 512
SEED = 20261205

# --------------------------------------------------------------------------------------
# Materials (sRGB, metal, smoothness). T7 set + the lodge stain (base_lodge.WOOD_TONE)
# --------------------------------------------------------------------------------------

GALV, CHARCOAL, SHEETING, PLASTIC, TINT_BASE = TS.GALV, TS.CHARCOAL, TS.SHEETING, TS.PLASTIC, TS.TINT_BASE
TIMBER = ((0.295, 0.235, 0.185), 0.0, 0.30)    # base_lodge.WOOD_TONE: one stain for logs, frames and roofs
END_GRAIN = ((0.50, 0.385, 0.27), 0.0, 0.22)   # sawn log ends, lighter than the bark side
SLATE = ((0.205, 0.215, 0.232), 0.0, 0.40)     # blank WE fields on the board: a slat one step lighter than the panel
LENS_RIM = ((0.03, 0.03, 0.035), 0.0, 0.50)
LENS = {   # (BaseColor lit, BaseColor dark, emitted sRGB): saturated signal colors (round A rendered salmon / mint)
    "green": ((0.06, 0.78, 0.22), (0.025, 0.11, 0.045), (0.00, 1.00, 0.22)),
    "red": ((0.86, 0.05, 0.03), (0.14, 0.02, 0.015), (1.00, 0.02, 0.00)),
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
LOG_R, LOG_N = 0.13, 10             # gantry posts (round A 0.11 read spindly at 4 m)
BEAM_R = 0.12
BEAM_Z = 4.06                       # beam axis: a 5-blade stack of 0.32 m blades still ends above 2.0 m
POST_TOP = BEAM_Z - 0.06            # the post tops hide inside the beam
BEAM_OVER = 0.30                    # beam past each post center
HOOK_DX = 0.30                      # strap / eye bolt x: every blade width (the 0.9 stub too) hangs at +-0.30
EYE = dict(hx=0.016, hy=0.012, h=0.035)
HOOK_Z = BEAM_Z - BEAM_R - EYE["h"]  # strap tops of the top blade
ROW_Y_TWO = 0.030                   # two-sided gantry: blade mid-planes at y -+0.030 (25 mm blades, 35 mm gap)

BLADE_H, BLADE_T, BLADE_C, GAP = 0.32, 0.025, 0.006, 0.06
PITCH = BLADE_H + GAP               # 0.38 m per blade in a stack
STACK_MAX = 5
TIP = 0.13                          # pointed end: tip to shoulder (L / R blades)
RIM = 0.018                         # dark T7 border (the 6 mm chamfer lies inside it)
STRAP = dict(hx=0.0125, hy=0.003)
BLADE_W = {"09": 0.9, "16": 1.6, "20": 2.0}
SIDES = ("L", "R", "C")

PLATE_H, PLATE_T, PLATE_BAND = 0.28, 0.006, 0.008
DOUBLE_W = 0.42
SYM_SCALE = PLATE_H / 0.60          # T7 board symbols (0.60 board) on a 0.28 plate
LIFT_S = PLATE_H / 0.20             # the lift glyph is drawn in 0.20-plate units
SLOT = dict(panel_in=0.010, sym_gap=0.030, name_gap=0.040, name_end=0.045)

BOARD = dict(W=1.40, H=1.00, ZC=1.90, T=0.030, POST_DX=0.55, POST_R=0.09, FRAME=0.07, FRAME_D=0.035)
MAPB = dict(W=2.20, H=1.40, ZC=1.95, T=0.030, POST_DX=0.85, POST_R=0.10, FRAME=0.08, FRAME_D=0.035)
ROOF = dict(rise=0.20, slope=26.0, half=0.32, over=0.12, t=0.03, ridge=0.10)
LAMP = dict(hx=0.145, hz=0.075, d=0.06, lens_dx=0.072, lens_r=0.055, rim=0.006, visor_r=0.064, visor_d=0.016, visor_n=4)

CAPS = {"gantry": 200, "blade": 60, "plate": 16, "board": 200, "lamp": 60, "mapboard": 200, "sash": 16, "anchor_dir": 200}

# ---- T355 art round A2 (generation C: the B meshes above stay byte for byte) ----------------------------------------------
A2_LETTER = "C"
# The lodge row (T355b RowKind.Lodge = color row 2 of every blade mesh). Fix round (critique M10): a stained brown one step
# lighter than the log stain (TIMBER), with the LIGHT ink: a lodge row uses the LIFT object prefab (light WE ink F2F1EB, the
# single-plate name start) with Variation 2. Brown with white text is the road convention for recreation and services; the v1
# tan (184, 140, 92) read as kraft paper and was the third pale field on snow. F2F1EB on it: about 6.5:1.
LODGE_ROW = ("Lodge", (0.478, 0.337, 0.227))     # sRGB (122, 86, 58)
COLOR_ROWS = BLADE_ROWS + (LODGE_ROW,)            # ColorProperties rows of the blade meshes; blade_objects() keeps Lift / Trail
DISC_PLATE_R = 0.105                              # SkiSignPlateDisc: the class disc on white (0.28 plate, 8 mm band, 27 mm white)
# Trailhead plates (fix round, critique call 2): the junction plates drawn at 0.40 (H / PLATE_H = 1.43, every print scales), for
# the trailhead header's 0.39 socket (hidden behind the plate). The double holds two smaller diamonds in the same 0.40 square (sym_fit).
TH_PLATE = 0.40
# Closed sash: a 10 mm band of safety orange from the blade's lower-left to its upper-right corner of the core (inside the rim,
# inside the pointed ends so one sash fits L / R / C), with CLOSED along it. The code stands it at the blade's origin + SashZ
# (0.02 m) along +Z: in the sash's own frame the blade's front face is Blender y = SashZ - BLADE_T / 2 = +0.0075. The band runs
# from that face to 2.5 mm proud of it: in front of the plates (6 mm) and the WE name (4 mm), so it covers both.
SASH_Z = 0.02
SASH = dict(band=0.090, inset=0.010, front=-0.0025, cap=0.066, key=0.005)   # cap: 80 % of the band inside its keylines (M4)
# Direction anchor (placeable, T355e): one log post BEHIND the blade plane and a log arm at the gantry beam height, two eye
# bolts at +-HOOK_DX: the gantry's hang row (HOOK_Z, blades facing +Z) on one post, so the gantry rows (16 blades, up to five)
# hang from it unchanged. A blank frame without the mod (the arm and bolts read as a finished sign frame).
ANCHOR_DIR = dict(post_y=LOG_R + BLADE_T / 2.0 + 0.025, arm_half=1.0, top=BEAM_Z + 0.14)

ASSETS = {
    "SkiSignGantry18": dict(kind="gantry", clear=1.8, rows=1),
    "SkiSignGantry24": dict(kind="gantry", clear=2.4, rows=2),
}
for _w, _W in BLADE_W.items():
    for _s in SIDES:
        ASSETS[f"SkiSignBlade{_w}{_s}"] = dict(kind="blade", W=_W, side=_s, code=_w)
ASSETS.update({
    "SkiSignPlateCircle": dict(kind="plate", W=PLATE_H, symbol="circle", color="green"),
    "SkiSignPlateSquare": dict(kind="plate", W=PLATE_H, symbol="square", color="blue"),
    "SkiSignPlateDiamond": dict(kind="plate", W=PLATE_H, symbol="diamond", color="black"),
    "SkiSignPlateDouble": dict(kind="plate", W=DOUBLE_W, symbol="double", color="black"),
    "SkiSignPlateLift": dict(kind="plate", W=PLATE_H, symbol="lift"),
    "SkiLiftBoard": dict(kind="board", face="we", **BOARD),
    "SkiLiftBoardPlain": dict(kind="board", face="plain", **BOARD),
    "SkiLiftBoardLampOpen": dict(kind="lamp", lit="green"),
    "SkiLiftBoardLampClosed": dict(kind="lamp", lit="red"),
    "SkiTrailMapBoard": dict(kind="mapboard", **MAPB),
})
ASSETS.update({
    "SkiSignPlateLodge": dict(kind="plate", W=PLATE_H, symbol="chalet", letter=A2_LETTER),
    "SkiSignPlateDisc": dict(kind="plate", W=PLATE_H, symbol="disc", letter=A2_LETTER),
    "SkiTrailheadPlateCircle": dict(kind="plate", W=TH_PLATE, H=TH_PLATE, symbol="circle", color="green", letter=A2_LETTER),
    "SkiTrailheadPlateSquare": dict(kind="plate", W=TH_PLATE, H=TH_PLATE, symbol="square", color="blue", letter=A2_LETTER),
    "SkiTrailheadPlateDiamond": dict(kind="plate", W=TH_PLATE, H=TH_PLATE, symbol="diamond", color="black", letter=A2_LETTER),
    "SkiTrailheadPlateDouble": dict(kind="plate", W=TH_PLATE, H=TH_PLATE, symbol="double", color="black", sym_fit=PLATE_H / DOUBLE_W,
                                    letter=A2_LETTER),
    "SkiTrailheadPlateDisc": dict(kind="plate", W=TH_PLATE, H=TH_PLATE, symbol="disc", letter=A2_LETTER),
    "SkiSignSashClosed16": dict(kind="sash", W=BLADE_W["16"], letter=A2_LETTER),
    "SkiSignSashClosed20": dict(kind="sash", W=BLADE_W["20"], letter=A2_LETTER),
    "SkiSignAnchorDirection": dict(kind="anchor_dir", letter=A2_LETTER),
    "SkiSignAnchorBoard": dict(kind="board", face="blank", letter=A2_LETTER, **BOARD),
})
A2_JUNCTION = [p for p, s in ASSETS.items() if s.get("letter") == A2_LETTER]
VARIANTS = {}
ROWS = {p: COLOR_ROWS for p, s in ASSETS.items() if s["kind"] == "blade"}
ROWS["SkiSignPlateDisc"] = TS.EU_ROWS
ROWS["SkiTrailheadPlateDisc"] = TS.EU_ROWS


def blade_objects():
    """Object prefabs on the blade meshes: {object prefab: (mesh prefab, color or None, WE layout?)}. The stub (09) has
    no name field (both colorways by color row); 16 / 20 get one object prefab per colorway for the WE ink."""
    out = {}
    for w in BLADE_W:
        for s in SIDES:
            mesh = f"SkiSignBlade{w}{s}"
            if w == "09":
                out[mesh] = (mesh, None, False)
            else:
                for color, _c in BLADE_ROWS:
                    out[f"SkiSignBlade{w}{color}{s}"] = (mesh, color, True)
    return out


def set_atlas(prefab):
    """The T7 toolkit reads its module global A (packer, UVs, mottle): point both at the map size of this asset."""
    global A
    A = TEX_PX.get(spec_of(prefab)["kind"], 512)
    TS.A = A
    return A


def spec_of(prefab):
    return ASSETS.get(prefab) or VARIANTS[prefab]


def mesh_name(prefab):
    if BOARD_LIGHT and prefab in BOARD_LIGHT_PREFABS:   # r161: the light face is a new mesh, so its own letter
        return prefab + BOARD_LIGHT_LETTER
    return prefab + spec_of(prefab).get("letter", LETTER)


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


def inset_poly(pts, d):
    """Convex CCW polygon (x, z) offset inward by d (miter joins)."""
    n = len(pts)
    lines = []
    for i in range(n):
        (x0, z0), (x1, z1) = pts[i], pts[(i + 1) % n]
        ex, ez = x1 - x0, z1 - z0
        L = math.hypot(ex, ez)
        nx, nz = -ez / L, ex / L                  # inward normal of a CCW edge
        lines.append(((x0 + nx * d, z0 + nz * d), (ex / L, ez / L)))
    out = []
    for i in range(n):
        (ax, az), (adx, adz) = lines[i - 1]
        (bx, bz), (bdx, bdz) = lines[i]
        den = adx * bdz - adz * bdx
        t = ((bx - ax) * bdz - (bz - az) * bdx) / den
        out.append((ax + adx * t, az + adz * t))
    return out


# --------------------------------------------------------------------------------------
# Builders
# --------------------------------------------------------------------------------------

def log_post(B, key, part, x, r, z0, z1, ppm=300):
    """A log post as stacked cylinders split at mid height: islands at most ~2.4 m long, so the packer keeps the scale.
    Island keys are shared by the two posts (identical (s, q)), so both posts reuse the same texels; both halves paint
    with one seed and a continuous q, so the split leaves no ring (critique S6)."""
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
    for k, sx in enumerate((-1, 1)):
        log_post(B, "bark_post", B.part(f"post_{k}"), sx * px, LOG_R, -SINK, POST_TOP)
    L = 2.0 * (px + BEAM_OVER)
    beam = B.part("beam")
    ends = []
    for sgn in (1, -1):
        e = B.isl(f"end{sgn:+d}", "endgrain", 300, (sgn, 0, 0))
        e.center = (0.0, BEAM_Z)
        e.radius = BEAM_R
        ends.append(e)
    TS.cylinder(beam, (0, 0, BEAM_Z), (1, 0, 0), BEAM_R, -L / 2, 0.0, LOG_N, B.isl("bark_beam_lo", "log", 300),
                cap_bot=ends[1])
    TS.cylinder(beam, (0, 0, BEAM_Z), (1, 0, 0), BEAM_R, 0.0, L / 2, LOG_N, B.isl("bark_beam_hi", "log", 300),
                cap_top=ends[0])
    rows = (0.0,) if spec["rows"] == 1 else (-ROW_Y_TWO, ROW_Y_TWO)
    zt = BEAM_Z - BEAM_R * 0.8
    for r, y in enumerate(rows):
        for k, x in enumerate((-HOOK_DX, HOOK_DX)):
            eb = B.part(f"eye_{r}_{k}")
            boxi(B, eb, f"eye{r}{k}", "galv", 300, (x - EYE["hx"], y - EYE["hy"], HOOK_Z), (x + EYE["hx"], y + EYE["hy"], zt),
                 skip=("+z",))
    return B


def blade_zc():
    return -GAP - BLADE_H / 2.0


def blade_outline(W, side):
    """Blade outline (x, z), CCW seen from the front (-Y): L points to the viewer's left (-x), R to the right, C square."""
    hx, hz, cz = W / 2.0, BLADE_H / 2.0, blade_zc()
    if side == "C":
        return [(-hx, cz - hz), (hx, cz - hz), (hx, cz + hz), (-hx, cz + hz)]
    pts = [(-hx, cz), (-hx + TIP, cz - hz), (hx, cz - hz), (hx, cz + hz), (-hx + TIP, cz + hz)]
    if side == "R":
        pts = [(-x, z) for x, z in reversed(pts)]
    return pts


def blade_slots(W, side):
    """Face layout (Blender x, blade-local; the arrow end first). The panel and the symbol sit at one fixed pitch from the
    arrow end (critique must 4), C blades share the L columns so a stack stays aligned, the double plate grows toward the
    name. name_field None = no room (the 0.9 stub)."""
    sh = -W / 2.0 + TIP
    a0 = sh + SLOT["panel_in"]
    ac = a0 + PLATE_H / 2.0
    s0 = a0 + PLATE_H + SLOT["sym_gap"]
    single, double = s0 + PLATE_H / 2.0, s0 + DOUBLE_W / 2.0
    n0, n1 = s0 + DOUBLE_W + SLOT["name_gap"], W / 2.0 - SLOT["name_end"]
    name = (n0, n1) if n1 - n0 > 0.25 else None
    out = dict(arrow_center=ac, arrow_dir={"L": "left", "R": "right", "C": "up"}[side], single_x=single, double_x=double,
               symbol_slot=(s0, s0 + DOUBLE_W), name_field=name)
    if side == "R":
        out.update(arrow_center=-ac, single_x=-single, double_x=-double, symbol_slot=(-(s0 + DOUBLE_W), -s0),
                   name_field=(-n1, -n0) if name else None)
    return out


def build_blade(spec):
    B = TS.Build()
    W, H, T, C = spec["W"], BLADE_H, BLADE_T, BLADE_C
    yf, yb = -T / 2.0, T / 2.0
    face = B.isl("face", "blade_face", 600, (0, -1, 0))
    back = B.isl("back", "blade_back", 400, (0, 1, 0))
    outline = blade_outline(W, spec["side"])
    inner = inset_poly(outline, C)
    n = len(outline)
    p = B.part("blade")
    F = [p.v((x, yf, z)) for x, z in inner]
    O = [p.v((x, yf + C, z)) for x, z in outline]
    Bk = [p.v((x, yb, z)) for x, z in outline]
    p.face(F, face, (0, -1, 0))
    for i in range(n):
        j = (i + 1) % n
        (x0, z0), (x1, z1) = outline[i], outline[j]
        L = math.hypot(x1 - x0, z1 - z0)
        out = V(((z1 - z0) / L, 0.0, -(x1 - x0) / L))
        p.face((O[i], O[j], F[j], F[i]), face, out + V((0, -1, 0)))
        p.face((O[i], O[j], Bk[j], Bk[i]), B.isl(f"edge{i}", "charcoal", 400, tuple(out)), out)
    p.face(Bk, back, (0, 1, 0))
    cz, hz = blade_zc(), H / 2.0
    for k, x in enumerate((-HOOK_DX, HOOK_DX)):
        s = B.part(f"strap_{k}")
        boxi(B, s, f"strap{k}", "galv", 450, (x - STRAP["hx"], -STRAP["hy"], cz + hz - 0.012), (x + STRAP["hx"], STRAP["hy"], 0.0),
             skip=("-z",))
    return B


def build_plate(spec):
    B = TS.Build()
    hx, hz = spec["W"] / 2.0, spec.get("H", PLATE_H) / 2.0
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
    """A real shallow gable: two equal pitches, closed gable ends, a ridge beam on the post tops."""
    zr = ztop + ROOF["rise"]
    a = math.radians(ROOF["slope"])
    xh = d["W"] / 2.0 + ROOF["over"]
    p = B.part("roof")
    for key, sgn in (("roof_f", -1), ("roof_b", 1)):
        ey = V((0.0, sgn * math.cos(a), -math.sin(a)))
        n = V((0.0, sgn * math.sin(a), math.cos(a)))
        mid = V((0.0, 0.0, zr)) + ey * (ROOF["half"] / 2.0) + n * (ROOF["t"] / 2.0)
        obox(B, p, key, "timber", 200, mid, (1, 0, 0), ey, n, (xh, ROOF["half"] / 2.0, ROOF["t"] / 2.0))
    g = B.part("gable")
    Lg = ROOF["half"] - 0.05
    for sgn in (-1, 1):
        x = sgn * (xh - 0.06)
        tri = [g.v((x, -Lg * math.cos(a), zr - Lg * math.sin(a))), g.v((x, Lg * math.cos(a), zr - Lg * math.sin(a))),
               g.v((x, 0.0, zr))]
        g.face(tri, B.isl(f"gable{sgn:+d}o", "timber", 200, (sgn, 0, 0)), (sgn, 0, 0))
        xi = x - sgn * 0.002                       # the inner face on its own vertices (no duplicate face on one vertex set)
        tri_i = [g.v((xi, -Lg * math.cos(a), zr - Lg * math.sin(a))), g.v((xi, Lg * math.cos(a), zr - Lg * math.sin(a))),
                 g.v((xi, 0.0, zr))]
        g.face(tri_i, B.isl(f"gable{sgn:+d}i", "timber", 200, (-sgn, 0, 0)), (-sgn, 0, 0))
    r = B.part("ridge")
    boxi(B, r, "ridge", "timber", 180, (-d["POST_DX"] - 0.10, -0.05, zr - ROOF["ridge"]), (d["POST_DX"] + 0.10, 0.05, zr),
         skip=("+z",))
    return zr


def build_board(spec):
    """Lift-base boards and the trail map board: panel + frame on two posts, gable roof."""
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
    """Housing + a shallow top visor per lens (16 mm deep: the raised game camera still sees the whole lens)."""
    B = TS.Build()
    hx, hz, dd = LAMP["hx"], LAMP["hz"], LAMP["d"]
    face = B.isl("face", "lamp_face", 1000, (0, -1, 0))
    p = B.part("housing")
    boxi(B, p, "housing", "charcoal", 600, (-hx, -dd, -hz), (hx, 0.0, hz), skip=("+y",), override={"-y": face})
    n = LAMP["visor_n"]
    for k, sx in enumerate((-1, 1)):
        c = V((sx * LAMP["lens_dx"], -dd, 0.0))
        h = B.part(f"visor_{k}")
        for side, r, sgn in (("o", LAMP["visor_r"], 1.0), ("i", LAMP["visor_r"] - 0.003, -1.0)):
            isl = B.isl(f"visor{k}{side}", "charcoal", 600)
            arc = math.pi * r / n
            ring0 = [h.v(c + V((r * math.cos(math.pi * i / n), 0.0, r * math.sin(math.pi * i / n)))) for i in range(n + 1)]
            ring1 = [h.v(c + V((r * math.cos(math.pi * i / n), -LAMP["visor_d"], r * math.sin(math.pi * i / n))))
                     for i in range(n + 1)]
            for i in range(n):
                mid = math.pi * (i + 0.5) / n
                out = V((math.cos(mid), 0.0, math.sin(mid))) * sgn
                face_auto(h, (ring0[i], ring0[i + 1], ring1[i + 1], ring1[i]), isl, out,
                          [(i * arc, 0.0), ((i + 1) * arc, 0.0), ((i + 1) * arc, LAMP["visor_d"]), (i * arc, LAMP["visor_d"])])
    return B


def sash_band(W):
    """The sash parallelogram (x, z), CCW from the front, and its angle: vertical ends at +-xc, lower-left to upper-right corner
    of the blade core. Returns (pts, angle rad, vertical band height)."""
    xc = W / 2.0 - TIP - SASH["inset"]
    zc, hz = blade_zc(), BLADE_H / 2.0 - RIM - SASH["inset"]
    hb = SASH["band"]
    for _ in range(30):                     # the vertical cut hb of a band of perpendicular width `band` at the slope it makes
        a = math.atan2(2 * hz - hb, 2 * xc)
        hb = SASH["band"] / math.cos(a)
    lo, hi = zc - hz, zc + hz
    return [(-xc, lo), (xc, hi - hb), (xc, hi), (-xc, lo + hb)], a, hb


def build_sash(spec):
    B = TS.Build()
    pts, _a, _hb = sash_band(spec["W"])
    yb = SASH_Z - BLADE_T / 2.0
    yf = SASH["front"]
    face = B.isl("face", "sash_face", 1000, (0, -1, 0))
    p = B.part("sash")
    F = [p.v((x, yf, z)) for x, z in pts]
    Bk = [p.v((x, yb, z)) for x, z in pts]
    p.face(F, face, (0, -1, 0))
    for i in range(4):
        j = (i + 1) % 4
        (x0, z0), (x1, z1) = pts[i], pts[j]
        L = math.hypot(x1 - x0, z1 - z0)
        out = (round((z1 - z0) / L, 6), 0.0, round(-(x1 - x0) / L, 6))
        p.face((F[i], F[j], Bk[j], Bk[i]), B.isl(f"edge{i}", "sash_edge", 300, out), out)
    return B


def build_anchor_dir(spec):
    """One log post behind the blade plane, a log arm at BEAM_Z (eye bolts at +-HOOK_DX under it: the gantry's hang row)."""
    B = TS.Build()
    d = ANCHOR_DIR
    py = d["post_y"]
    zm = round((-SINK + d["top"]) / 2.0, 3)
    post = B.part("post")
    top = B.isl("post_top", "endgrain", 300, (0, 0, 1))
    top.center, top.radius = (0.0, py), LOG_R
    TS.cylinder(post, (0, py, 0), (0, 0, 1), LOG_R, -SINK, zm, LOG_N, B.isl("bark_post_lo", "log", 300))
    TS.cylinder(post, (0, py, 0), (0, 0, 1), LOG_R, zm, d["top"], LOG_N, B.isl("bark_post_hi", "log", 300), cap_top=top)
    arm = B.part("arm")
    L = d["arm_half"]
    ends = []
    for sgn in (1, -1):
        e = B.isl(f"end{sgn:+d}", "endgrain", 300, (sgn, 0, 0))
        e.center = (0.0, BEAM_Z)
        e.radius = BEAM_R
        ends.append(e)
    TS.cylinder(arm, (0, 0, BEAM_Z), (1, 0, 0), BEAM_R, -L, 0.0, LOG_N, B.isl("bark_beam_lo", "log", 300), cap_bot=ends[1])
    TS.cylinder(arm, (0, 0, BEAM_Z), (1, 0, 0), BEAM_R, 0.0, L, LOG_N, B.isl("bark_beam_hi", "log", 300), cap_top=ends[0])
    zt = BEAM_Z - BEAM_R * 0.8
    for k, x in enumerate((-HOOK_DX, HOOK_DX)):
        boxi(B, B.part(f"eye_{k}"), f"eye{k}", "galv", 300, (x - EYE["hx"], -EYE["hy"], HOOK_Z), (x + EYE["hx"], EYE["hy"], zt),
             skip=("+z",))
    return B


BUILDERS = {"gantry": build_gantry, "blade": build_blade, "plate": build_plate, "board": build_board,
            "mapboard": build_board, "lamp": build_lamp, "sash": build_sash, "anchor_dir": build_anchor_dir}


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
    cs2_asset.shade_by_angle(obj, 40.0 if spec["kind"] in ("gantry", "board", "mapboard", "anchor_dir") else 66.0)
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


def sd_circle(x, z, cx, cz, r):
    return np.hypot(x - cx, z - cz) - r


def sd_arrow(x, z):
    """Arrow pointing to the viewer's left, 0.20-plate units."""
    head = sd_poly(x, z, [(-0.078, 0.0), (-0.012, -0.064), (-0.012, 0.064)])
    shaft = sd_rrect(x, z, 0.031, 0.0, 0.049, 0.021, 0.004)
    return np.minimum(head, shaft)


def sd_arrow_dir(x, z, direction):
    if direction == "left":
        return sd_arrow(x, z)
    if direction == "right":
        return sd_arrow(-x, z)
    return sd_arrow(-z, x)                      # up


ROPE = ((-0.074, 0.056), (0.074, 0.084))
LIFT_G = 0.92                     # glyph scale inside the 0.20 plate (keeps the rope clear of the plate band)


def _rope_z(x):
    (x0, z0), (x1, z1) = ROPE
    return z0 + (x - x0) * (z1 - z0) / (x1 - x0)


def sd_lift(x, z):
    """Chairlift pictogram (0.20-plate units): rising rope, grip, a straight hanger into the chair back, the seat,
    and a seated rider (head, torso, thigh, shin) kept 8-9 mm clear of the chair so the shapes do not merge.
    Round A drew back + seat as a detached 'L' under a bar, and the first round-B bend read as a zigzag."""
    g = LIFT_G
    x, z = x / g, z / g
    hx = -0.045
    rz = _rope_z(hx)
    parts = [
        sd_capsule(x, z, ROPE[0], ROPE[1], 0.0075),
        sd_rrect(x, z, hx, rz, 0.015, 0.0105, 0.003),
        sd_capsule(x, z, (hx, rz), (hx, -0.058), 0.0080),            # hanger + chair back, one stroke
        sd_capsule(x, z, (hx, -0.058), (0.004, -0.058), 0.0080),      # seat
        sd_circle(x, z, -0.008, 0.024, 0.017),                         # rider: head
        sd_capsule(x, z, (-0.014, 0.000), (-0.020, -0.032), 0.0090),  # torso
        sd_capsule(x, z, (-0.020, -0.032), (0.026, -0.032), 0.0090),  # thigh
        sd_capsule(x, z, (0.026, -0.032), (0.032, -0.074), 0.0090),   # shin
    ]
    return np.minimum.reduce(parts) * g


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


FOOD_DX = 0.042            # fork / knife axes (plate meters); the glyph spans about 0.13 x 0.20 m (70 %) on the 0.28 plate
FOOD_S = 1.08              # fix round: the whole glyph 8 % larger, strokes about 40 % heavier


def sd_food(x, z):
    """T353 Food glyph (a fork and a knife), kept for the Food plate only (fix round: no prefab this round; the lodge row shows
    the chalet). Drawn for the 0.28 plate: heavy rounded handles, a fork with three open tines (5 mm gaps), a knife with a
    straight spine and a curved edge; 70 % of the plate high."""
    x, z = x / FOOD_S, z / FOOD_S
    fx, kx = -FOOD_DX, FOOD_DX
    fork = np.minimum.reduce([
        sd_capsule(x, z, (fx, -0.088), (fx, -0.012), 0.0125),
        sd_poly(x, z, [(fx - 0.0105, -0.014), (fx + 0.0105, -0.014), (fx + 0.021, 0.020), (fx - 0.021, 0.020)]),
        sd_rrect(x, z, fx, 0.026, 0.021, 0.011, 0.006),
        sd_capsule(x, z, (fx - 0.0155, 0.026), (fx - 0.0155, 0.086), 0.0055),
        sd_capsule(x, z, (fx, 0.026), (fx, 0.086), 0.0055),
        sd_capsule(x, z, (fx + 0.0155, 0.026), (fx + 0.0155, 0.086), 0.0055),
    ])
    knife = np.minimum(
        sd_capsule(x, z, (kx, -0.088), (kx, -0.012), 0.0125),
        sd_poly(x, z, [(kx - 0.0135, -0.016), (kx + 0.0135, -0.016), (kx + 0.018, 0.030), (kx + 0.014, 0.065),
                       (kx + 0.004, 0.088), (kx - 0.008, 0.094), (kx - 0.0135, 0.092)]))
    return np.minimum(fork, knife) * FOOD_S


CHALET = dict(eave=0.118, eave_z=0.004, apex=0.100, wall=0.084, base=-0.098, gap=0.007, snow=0.024, door=(0.019, -0.040),
              win=(0.045, 0.013), chim=(0.040, 0.066, 0.094))


def sd_chalet(x, z):
    """Lodge plate glyph (fix round, critique H3 / call 9): a gabled chalet silhouette, about 84 % of the 0.28 plate wide and
    70 % high: a broad roof with eaves, one chimney, a white snow line inside the roof, a white eave line, a white door and a
    gable window. Drawn from scratch (basic shapes): no resort's or brand's mark. Returns the INK region (white details cut out)."""
    c = CHALET
    roof = sd_poly(x, z, [(-c["eave"], c["eave_z"]), (c["eave"], c["eave_z"]), (0.0, c["apex"])])
    walls = sd_rrect(x, z, 0.0, 0.5 * (c["base"] + c["eave_z"] - c["gap"]), c["wall"], 0.5 * (c["eave_z"] - c["gap"] - c["base"]))
    cx0, cx1, ctop = c["chim"]
    chim = sd_rrect(x, z, 0.5 * (cx0 + cx1), 0.5 * (ctop + 0.030), 0.5 * (cx1 - cx0), 0.5 * (ctop - 0.030))
    ink = np.minimum.reduce([roof, walls, chim])
    # the snow line: a white chevron `snow` inside the roof edges, 6 mm wide, stopping short of the eaves
    slope = (c["apex"] - c["eave_z"]) / c["eave"]
    edge = (c["apex"] - z - slope * np.abs(x)) / math.sqrt(1.0 + slope * slope)    # distance inside the roof's slopes
    snow = np.maximum(np.abs(edge - c["snow"]) - 0.003, np.abs(x) - (c["eave"] - 0.040))
    snow = np.maximum(snow, c["eave_z"] + 0.012 - z)
    dw, dtop = c["door"]
    door = sd_rrect(x, z, 0.0, 0.5 * (c["base"] + dtop), dw, 0.5 * (dtop - c["base"]) + 0.001, 0.004)
    wz, wh = c["win"]
    win = sd_rrect(x, z, 0.0, wz, wh, wh, 0.002)
    return np.maximum(ink, -np.minimum.reduce([snow, door, win]))


def sd_symbol(symbol, x, z):
    if symbol == "food":
        return sd_food(x, z)
    if symbol == "chalet":
        return sd_chalet(x, z)
    if symbol == "lift":
        return sd_lift(x / LIFT_S, z / LIFT_S) * LIFT_S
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


def paint_blade_face(P, S, Q, k, spec, front):
    """Tinted blade (ctl 1) inside a dark T7 rim (ctl 0). Front: the flush white arrow panel at the arrow end and the
    strap bolts. Back (s = -x): rim and bolts only, so a back seen under a shorter stack reads as a finished panel."""
    W, side = spec["W"], spec["side"]
    x = S if front else -S
    sd = sd_poly(x, Q, blade_outline(W, side))
    P.solid(TINT_BASE, ctl=1.0)
    P.over(1.0 - TS._cov(sd + RIM, k), CHARCOAL, ctl=0.0)
    zc = blade_zc()
    if front:
        sl = blade_slots(W, side)
        ac = sl["arrow_center"]
        h = PLATE_H / 2.0
        panel = sd_rrect(S, Q, ac, zc, h, h, 0.004)
        P.over(TS._cov(panel, k), SHEETING, ctl=0.0)
        P.over(TS._cov(panel, k) * (1.0 - TS._cov(panel + PLATE_BAND, k)), CHARCOAL, ctl=0.0)
        P.over(TS._cov(sd_arrow_dir((S - ac) / LIFT_S, (Q - zc) / LIFT_S, sl["arrow_dir"]) * LIFT_S, k), CHARCOAL, ctl=0.0)
    for bx in (-HOOK_DX, HOOK_DX):
        P.bolt(S, Q, bx, zc + BLADE_H / 2.0 - 0.032, k)


def paint_plate_face(P, S, Q, k, spec):
    """Every plate is drawn in 0.28-plate units: a larger plate (the 0.40 trailhead plates) scales the whole print, band too."""
    sc = spec.get("H", PLATE_H) / PLATE_H
    S, Q, k, W = S / sc, Q / sc, k * sc, spec["W"] / sc
    P.solid(SHEETING)
    sym = spec["symbol"]
    edge = np.minimum(W / 2.0 - np.abs(S), PLATE_H / 2.0 - np.abs(Q))
    if sym == "disc":            # EU class disc under ControlMask G (the EuDiscColors rows), white field, charcoal band
        P.over(TS._cov(np.hypot(S, Q) - DISC_PLATE_R, k), TINT_BASE, ctl=1.0)
        P.over(TS._cov(edge - PLATE_BAND, k), CHARCOAL)
        return
    ink = (SYMBOL_SRGB[spec["color"]], 0.0, 0.50) if "color" in spec else CHARCOAL
    f = spec.get("sym_fit", 1.0)
    P.over(TS._cov(sd_symbol(sym, S / f, Q / f) * f, k), ink)
    P.over(TS._cov(edge - PLATE_BAND, k), CHARCOAL)


def board_layout(d):
    """Lift board face layouts (Blender x / z). we: header (icon + name), rule, three rows; the lamp sits in the icon
    column of row 1, wholly on the panel (clear of the frame and of the hourglass row). plain: big pictogram + lamp."""
    W, H, zc, f = d["W"], d["H"], d["ZC"], d["FRAME"]
    x0, x1 = -W / 2 + f + 0.03, W / 2 - f - 0.03
    ztop = zc + H / 2 - f
    head = dict(icon=(x0 + 0.10, ztop - 0.11, 0.18), name=(x0 + 0.24, x1, ztop - 0.11), rule=ztop - 0.215)
    rows = []
    for i, key in enumerate(("status", "wait", "last")):
        zr = ztop - 0.33 - 0.19 * i
        rows.append(dict(key=key, z=zr, icon_x=x0 + 0.15, field=(x0 + 0.34, x1), h=0.15))
    plain = dict(icon=(-0.20, zc + 0.01, 0.62), rule_x=0.17, lamp=(0.40, zc + 0.01))
    return dict(x0=x0, x1=x1, head=head, rows=rows, plain=plain)


def lamp_mount(d):
    L = board_layout(d)
    if d.get("face") == "plain":
        return L["plain"]["lamp"]
    r0 = L["rows"][0]
    return (r0["icon_x"], r0["z"])


#: r147 (--board-face light, previews): the r140 check read the roofed lift board as a black silhouette (a charcoal face under
#: a timber roof, in the roof's shadow). light, WE layout: a navy header band (white chair icon, the WE lift name in light
#: ink: the board keeps a dark top that reads on snow from afar), a pale aluminum face under it, the three WE fields white
#: with a charcoal keyline (clearly lighter than the face), charcoal hourglass / clock, the row ink charcoal
#: (BOARD_LIGHT_INK). light, plain layout: the sheeting face with the charcoal pictogram. dark = the shipped board byte for byte.
BOARD_LIGHT = False
BOARD_LIGHT_FIELD = ((0.70, 0.71, 0.72), 0.0, 0.50)
BOARD_LIGHT_FACE = ((0.74, 0.75, 0.76), 0.0, 0.50)
BOARD_LIGHT_HEAD = ((0.055, 0.10, 0.20), 0.0, 0.42)          # navy powder coat
BOARD_LIGHT_INK = "26282AFF"
#: r161 (import, DECISIONS 941): the two light boards are new meshes under their own letter (SkiLiftBoardD,
#: SkiLiftBoardPlainD); every other junction asset keeps its letter. C is the A2 set's letter, so D
BOARD_LIGHT_PREFABS = ("SkiLiftBoard", "SkiLiftBoardPlain")
BOARD_LIGHT_LETTER = "D"


def _paint_board_face_light(P, S, Q, k, d):
    """r147 light WE board face (BOARD_LIGHT_* above)."""
    L = board_layout(d)
    W, H, zc, f = d["W"], d["H"], d["ZC"], d["FRAME"]
    P.solid(BOARD_LIGHT_FACE)
    ztop = zc + H / 2 - f
    zr = L["head"]["rule"]
    # the band runs under the frame on three sides and ends at the rule line (its lower edge is the rule)
    P.over(TS._cov(np.maximum(np.abs(S) - W / 2, np.abs(Q - (ztop + 0.05 + zr) / 2) - (ztop + 0.05 - zr) / 2), k),
           BOARD_LIGHT_HEAD)
    ix, iz, ih = L["head"]["icon"]
    s = ih / 0.20
    P.over(TS._cov(sd_lift((S - ix) / s, (Q - iz) / s) * s, k), SHEETING)
    for r in L["rows"]:
        f0, f1 = r["field"]
        sd = sd_rrect(S, Q, (f0 + f1) / 2, r["z"], (f1 - f0) / 2, r["h"] / 2, 0.01)
        P.over(TS._cov(sd, k), CHARCOAL)
        P.over(TS._cov(sd + 0.006, k), SHEETING)                 # a 6 mm charcoal keyline round a white field
        for bx in (f0 + 0.025, f1 - 0.025):
            P.bolt(S, Q, bx, r["z"], k)
        if r["key"] == "wait":
            P.over(TS._cov(sd_hourglass(S - r["icon_x"], Q - r["z"]), k), CHARCOAL)
        elif r["key"] == "last":
            P.over(TS._cov(sd_clock(S - r["icon_x"], Q - r["z"]), k), CHARCOAL)


def paint_board_face(P, S, Q, k, d):
    global CHARCOAL, SHEETING, SLATE
    if BOARD_LIGHT and d.get("face") not in ("blank", "plain"):
        return _paint_board_face_light(P, S, Q, k, d)
    if BOARD_LIGHT and d.get("face") == "plain":
        saved = CHARCOAL, SHEETING, SLATE
        CHARCOAL, SHEETING, SLATE = saved[1], saved[0], BOARD_LIGHT_FIELD
        try:
            return _paint_board_face(P, S, Q, k, d)
        finally:
            CHARCOAL, SHEETING, SLATE = saved
    return _paint_board_face(P, S, Q, k, d)


def _paint_board_face(P, S, Q, k, d):
    P.solid(CHARCOAL)
    if d.get("face") == "blank":     # blank board anchor: a finished charcoal face with a thin keyline; WE users write their own text
        inner_x, inner_z = d["W"] / 2 - d["FRAME"] - 0.035, d["H"] / 2 - d["FRAME"] - 0.035
        r = np.maximum(np.abs(S) - inner_x, np.abs(Q - d["ZC"]) - inner_z)
        P.over(TS._cov(np.abs(r) - 0.004, k), SHEETING)
        return
    L = board_layout(d)
    if d.get("face") == "plain":
        ix, iz, ih = L["plain"]["icon"]
        s = ih / 0.20
        P.over(TS._cov(sd_lift((S - ix) / s, (Q - iz) / s) * s, k), SHEETING)
        zc, H, f = d["ZC"], d["H"], d["FRAME"]
        rx = L["plain"]["rule_x"]
        P.over(TS._cov(np.maximum(np.abs(S - rx) - 0.006, np.abs(Q - zc) - (H / 2 - f - 0.10)), k), SHEETING)
        return
    ix, iz, ih = L["head"]["icon"]
    s = ih / 0.20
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


def paint_sash_face(P, S, Q, k, spec):
    """Safety orange band, black keylines along its long edges, CLOSED along the band (Franklin Gothic Demi Cond, the A2 sign face)."""
    pts, a, hb = sash_band(spec["W"])
    zc = blade_zc()
    P.solid(TS.SIGN_ORANGE)
    perp = -S * math.sin(a) + (Q - zc) * math.cos(a)            # distance from the band's center line
    half = SASH["band"] / 2.0
    P.over(1.0 - TS._cov(np.abs(perp) - (half - SASH["key"]), k), TS.INK)
    xc = pts[1][0]
    L = 2.0 * xc / math.cos(a)                                   # the band's length along its center line
    n = 2 if spec["W"] >= 2.0 else 1                             # M4: twice on the 20 (left and right thirds), once on the 16
    for i in range(n):
        t = 0.0 if n == 1 else (i - 0.5) * 0.5 * L                # along the band from its middle
        P.over(TS.text_cov(S, Q, "CLOSED", SASH["cap"], 0.42 * L, t * math.cos(a), zc + t * math.sin(a), a, k), TS.INK)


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
        ripple = 0.94 + 0.06 * np.cos(2 * math.pi * rho / 0.012)
        P.over(cov, (on if lit else off, 0.0, LENS_SMOOTH))
        P.rgb = P.rgb * np.where(cov[..., None] > 0.5, ripple[..., None], 1.0)
        tilt = 0.35 * np.clip(rho / LAMP["lens_r"], 0, 1) * cov
        dd = np.maximum(rho, 1e-6)
        P.ns += tilt * (S - cx) / dd
        P.nq += tilt * Q / dd
        if lit:
            P.emi = P.emi * (1.0 - cov[..., None]) + np.asarray(emi, np.float32) * cov[..., None]


def _seed_key(key):
    """One seed for the two halves of a split log (and both posts): the grain runs on across the split."""
    for suf in ("_lo", "_hi"):
        if key.endswith(suf):
            return key[: -len(suf)]
    return key


def paint_island(prefab, isl, S, Q, k):
    spec = spec_of(prefab)
    P = Paint(S.shape)
    m = isl.mat
    seed = SEED + sum(map(ord, _seed_key(isl.key)))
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
    elif m == "blade_face":
        paint_blade_face(P, S, Q, k, spec, True)
    elif m == "blade_back":
        paint_blade_face(P, S, Q, k, spec, False)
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
    elif m == "sash_face":
        paint_sash_face(P, S, Q, k, spec)
    elif m == "sash_edge":
        P.solid(TS.SIGN_ORANGE)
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
        # atlas-space mottle differs per island: none on logs, so the two halves of a split post match (no seam ring)
        mott = np.zeros_like(lf[ys, xs]) if isl.mat in ("log", "endgrain") else lf[ys, xs]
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

def gantry_widths(spec):
    """Blade widths a gantry may hang: the widest clears both posts by 0.10 m."""
    return [W for W in sorted(BLADE_W.values()) if W / 2 + 0.10 <= spec["clear"] / 2 + 1e-6]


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
    if kind in ("gantry", "board", "mapboard", "anchor_dir") and abs(lo[2] + SINK) > 1e-5:
        fails.append(f"post foot {lo[2]:.4f} != -SINK")
    if kind == "blade":
        if abs(hi[2]) > 1e-5:
            fails.append(f"hang point: max z {hi[2]:.4f} != 0")
        if abs(hi[0] - lo[0] - spec["W"]) > 1e-4:
            fails.append(f"blade length {hi[0] - lo[0]:.4f} != W")
        sl = blade_slots(spec["W"], spec["side"])
        if spec["side"] != "C" and HOOK_DX + STRAP["hx"] > spec["W"] / 2 - TIP - 0.005:
            fails.append("a strap sits on the pointed end")
        far = max(abs(sl["symbol_slot"][0]), abs(sl["symbol_slot"][1]))
        if far > spec["W"] / 2 - RIM + 1e-6:
            fails.append("the double plate runs over the rim")
        if spec["code"] != "09" and sl["name_field"] is None:
            fails.append("no name field on a WE blade")
    if kind in ("plate", "lamp") and abs(hi[1]) > 1e-5:
        fails.append(f"mount: back face y {hi[1]:.4f} != 0")
    if kind == "plate" and spec.get("H", PLATE_H) == PLATE_H and PLATE_H > BLADE_H - 2 * RIM + 1e-6:
        fails.append("the plate covers the blade rim")
    if kind == "gantry":
        if not gantry_widths(spec):
            fails.append("no blade width clears the posts")
        if HOOK_Z - STACK_MAX * PITCH < 2.0:
            fails.append(f"a {STACK_MAX}-blade stack ends below 2.0 m")
    if kind == "sash":
        W = spec["W"]
        if hi[0] > W / 2 - TIP + 1e-6 or lo[0] < -(W / 2 - TIP) - 1e-6:
            fails.append("the sash runs onto the pointed ends")
        if hi[2] > blade_zc() + BLADE_H / 2 - RIM + 1e-6 or lo[2] < blade_zc() - BLADE_H / 2 + RIM - 1e-6:
            fails.append("the sash runs onto the rim")
        if abs(hi[1] - (SASH_Z - BLADE_T / 2)) > 1e-5 or abs(lo[1] - SASH["front"]) > 1e-5:
            fails.append(f"sash y {lo[1]:.4f}..{hi[1]:.4f}: must run from the blade face to 2.5 mm proud")
        if SASH["front"] > -(PLATE_T - (SASH_Z - BLADE_T / 2)) - 0.001:
            fails.append("the sash is not in front of the plates")
    if kind == "anchor_dir":
        if abs(ANCHOR_DIR["post_y"] - LOG_R - BLADE_T / 2) < 0.02:
            fails.append("the post touches the blade plane")
        if HOOK_Z - STACK_MAX * PITCH < 2.0:
            fails.append(f"a {STACK_MAX}-blade stack ends below 2.0 m")
    if kind == "board":
        L = board_layout(spec)
        lx, lz = lamp_mount(spec)
        inner = spec["W"] / 2 - spec["FRAME"]
        if abs(lx) + LAMP["hx"] > inner - 0.02:
            fails.append("the lamp housing touches the frame")
        if spec["face"] == "we":
            if lx + LAMP["hx"] > L["rows"][0]["field"][0] - 0.02:
                fails.append("the lamp housing runs into the status field")
            if lz - LAMP["hz"] < L["rows"][1]["z"] + 0.06 + 0.03:
                fails.append("the lamp housing crowds the hourglass row")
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

STACK_RULES = [
    "One blade width per gantry: every row of one gantry uses the same width, so arrows and symbols form columns.",
    "Without Write Everywhere every row is the 0.9 stub (SkiSignBlade09L / R / C: arrow + symbol, no name field).",
    "With WE: Gantry18 hangs 16 blades, Gantry24 hangs 20 blades (16 when every name fits).",
    "Side per row: L / R for a turn to the viewer's left / right, C for ahead; the symbol plate sits at single_symbol_origin"
    " (double: double_symbol_origin).",
    "Gantry24 (two-sided): row k of the back stack pairs with row k of the front stack at the same width. Prefer equal"
    " row counts; a difference of one row is allowed (the longer side's last blade shows a finished back: rim, bolts);"
    " two or more rows apart = use two Gantry18 instead.",
]


def code_contract(prefab):
    spec = spec_of(prefab)
    kind = spec["kind"]
    if kind == "gantry":
        rows = (0.0,) if spec["rows"] == 1 else (-ROW_Y_TWO, ROW_Y_TWO)
        return {"stack": "one-sided" if spec["rows"] == 1 else "two-sided (back-to-back)",
                "hang_rows": [{"origin_game": game((0.0, y, HOOK_Z)), "blade_facing": "+Z" if y <= 0 else "-Z (yaw 180)"}
                              for y in rows],
                "blade_k_origin": "hang row origin - (0, k * pitch, 0)", "pitch_m": PITCH, "stack_max": STACK_MAX,
                "lowest_blade_bottom_m": round(HOOK_Z - STACK_MAX * PITCH, 3), "blade_widths": gantry_widths(spec),
                "post_centers_x_game": [round(post_x(spec["clear"]), 4), round(-post_x(spec["clear"]), 4)],
                "posts_sink_m": SINK, "max_fall_across_posts_m": 2 * SINK, "rules": STACK_RULES}
    if kind == "blade":
        W = spec["W"]
        zc = blade_zc()
        yf = -BLADE_T / 2.0
        sl = blade_slots(W, spec["side"])
        return {"origin": "hang point (strap tops, blade mid-plane)", "side": spec["side"],
                "points_to": {"L": "viewer's left (game +X)", "R": "viewer's right (game -X)", "C": "none (square ends)"}[spec["side"]],
                "arrow": f"painted ({sl['arrow_dir']}) on the flush panel at {game((sl['arrow_center'], yf, zc))}",
                "front_face_z_game": round(-yf, 4), "face_center_y_game": round(zc, 4), "pitch_m": PITCH,
                "color_rows": [n for n, _c in COLOR_ROWS],
                "lodge_row": "row 2 (T355b RowKind.Lodge) on the LIFT object prefab: light WE ink, single-plate name start",
                "plates_mount": "plate origin (its back center) on the front face: z_game = front_face_z_game",
                "single_symbol_origin_game": game((sl["single_x"], yf, zc)),
                "double_symbol_origin_game": game((sl["double_x"], yf, zc)),
                "name_field_x_game": sorted(round(-x, 4) for x in sl["name_field"]) if sl["name_field"] else None,
                "name_field_width_m": round(sl["name_field"][1] - sl["name_field"][0], 4) if sl["name_field"] else 0.0,
                "object_prefabs": sorted(o for o, (m, _c, _w) in blade_objects().items() if m == prefab)}
    if kind == "plate":
        out = {"origin": "back face center", "size_m": [spec["W"], spec.get("H", PLATE_H)], "thickness_m": PLATE_T}
        if prefab.startswith("SkiTrailheadPlate"):
            out["mount"] = "trailhead header socket: TrailheadPlate (0.29, 2.50, 0.035), the plate's back on the socket"
        if spec["symbol"] == "disc":
            out["color_rows"] = [n for n, _c in TS.EU_ROWS]
            out["pick"] = "variation = index in TrailSignRules.EuDiscColors (Green, Blue, Red, Black, Route)"
        return out
    if kind == "sash":
        pts, a, _hb = sash_band(spec["W"])
        return {"origin": f"the blade's origin + (0, 0, {SASH_Z}) (JunctionSignRules.SashZ), the blade's rotation",
                "covers": "the blade's front face from the lower-left to the upper-right corner of its core (inside the rim and the "
                          "pointed ends: one sash for L / R / C)", "angle_deg": round(math.degrees(a), 2),
                "z_game_rel_origin": [round(-(SASH_Z - BLADE_T / 2), 4), round(-SASH["front"], 4)],
                "in_front_of": "the plates (6 mm) and the WE name (4 mm)", "blade_width_m": spec["W"]}
    if kind == "anchor_dir":
        return {"origin": "post foot at grade, blade plane at z_game 0", "hang_row_origin_game": game((0.0, 0.0, HOOK_Z)),
                "blade_facing": "+Z", "blade_k_origin": "hang row origin - (0, k * pitch, 0)", "pitch_m": PITCH,
                "stack_max": STACK_MAX, "blade_widths": sorted(BLADE_W.values()),
                "post_center_game": game((0.0, ANCHOR_DIR["post_y"], 0.0)), "posts_sink_m": SINK,
                "placeable": "T355e: UIObject + PlaceableObject; the linked rows are the gantry rows of the nearest decision point"}
    if kind == "board" and spec.get("face") == "blank":
        return {"face": "blank charcoal (WE users type their own text; WE saves hand text itself)", "posts_sink_m": SINK,
                "placeable": "T355e: UIObject + PlaceableObject",
                "footprint_m": [round(spec["W"] + 2 * ROOF["over"], 3), round(2 * ROOF["half"] * math.cos(math.radians(ROOF["slope"])), 3)]}
    if kind == "board":
        yb, yf, yfr = _panel_y(spec)
        lx, lz = lamp_mount(spec)
        return {"face": "Write Everywhere rows" if spec["face"] == "we" else "complete without text (no WE)",
                "lamp_origin_game": game((lx, yf, lz)),
                "lamp_meshes": {"open": "SkiLiftBoardLampOpen", "closed": "SkiLiftBoardLampClosed"},
                "pick": "SkiLiftBoard when Write Everywhere is loaded, else SkiLiftBoardPlain",
                "posts_sink_m": SINK, "footprint_m": [round(spec["W"] + 2 * ROOF["over"], 3),
                                                      round(2 * ROOF["half"] * math.cos(math.radians(ROOF["slope"])), 3)]}
    if kind == "lamp":
        return {"origin": "back face center (on the board panel)", "lit": spec["lit"],
                "emissive_properties_surgery": EMISSIVE_PROPERTIES}
    return {"posts_sink_m": SINK}


def _f(v):
    return "0" if abs(v) < 5e-5 else f"{v:.4f}".rstrip("0").rstrip(".")


def _node(name, pos, scale, maxw, ink, formula, align, emissive=0.0, group=None):
    """One WE layout node (T325): a <children> tree that holds ONE <self> (WETextDataXmlTree.self is a single element: the XML reader keeps
    the first <self> of a tree and drops the rest), plus its update group. pivot: WE centers each text mesh on x (FontSystem.AlignVertices),
    then shifts it by (pivot - 0.5) x its width (WEPreCullingSystem.GetEffectiveOffsetPosition, after the MaxWidthMeters fit). The glyph x is
    negated, so the text reads from +X toward -X: MiddleLeft = the text starts at the offset (as read), MiddleRight = it ends there. The
    default MiddleCenter would center the text ON the field's edge. group: the blades freeze their name on it (WE_BLADE_GROUP)."""
    pivot = {"Right": "MiddleRight", "Center": "MiddleCenter"}.get(align, "MiddleLeft")   # Center: the text centers ON the offset
    tail = f"\n    <updateGroup>{group}</updateGroup>" if group else ""
    return f"""  <children>
    <self itemName="{name}">
      <transform alignment="{align}" arrayAxisOrder="XYZ" pivot="{pivot}">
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
    </self>{tail}
  </children>"""


WE_STANDOFF = 0.004
WE_CAP_PER_SCALE = 0.952          # cap height (m) per unit scale.y, Source Sans Pro (assets/we/gen_layouts.ps1)
WE_BLADE_CAP = 0.12
WE_BOARD_CAP = {"name": 0.090, "row": 0.072}
WE_TRAILHEAD_CAP = 0.115          # the 0.24 strip: cap about half its height, as the blades (0.12 on 0.32)
WE_FN = "&amp;SkiResortMod.SkiSignWe;"
# T325: the blades' update group (Integrations/WriteEverywhereIntegration.cs BladeGroup: our namespace 0x5352, entity-scoped id 0x1401).
# WE evaluates a blade's name once, then freezes it; a rename re-stands the gantry. Board rows carry no group: WE polls them (live status).
WE_BLADE_GROUP = "0x53521401"


def we_text_fields():
    """Every WE text field: {object prefab: [(itemName, blender center, width, cap, align, ink, formula)]}."""
    out = {}
    zc = blade_zc()
    yf = -BLADE_T / 2.0
    for obj, (mesh, color, has_we) in blade_objects().items():
        if not has_we:
            continue
        spec = ASSETS[mesh]
        n0, n1 = blade_slots(spec["W"], spec["side"])["name_field"]
        pad = 0.01
        right = spec["side"] == "R"           # R: the name ends next to the symbol (viewer-right edge)
        if color == "Lift":
            # T336 (import slot, is-gantry-4): a lift row only ever carries the single lift plate, so the bare half of the double
            # symbol slot read as a dark square beside the chair icon. The lift name starts right after the single plate.
            if right:
                n1 += DOUBLE_W - PLATE_H
            else:
                n0 -= DOUBLE_W - PLATE_H
        x = n1 - pad if right else n0 + pad
        out[obj] = [("Name", (x, yf, zc), n1 - n0 - 2 * pad, WE_BLADE_CAP, "Right" if right else "Left", WE_INK[color],
                     WE_FN + "BladeText")]
    d = ASSETS["SkiLiftBoard"]
    L = board_layout(d)
    _yb, yf, _yfr = _panel_y(d)
    hx0, hx1, hz = L["head"]["name"]
    bink = BOARD_LIGHT_INK if BOARD_LIGHT else "F2F1EBFF"      # r147 light: the rows' ink on the white fields
    fields = [("Lift name", (hx0, yf, hz), hx1 - hx0, WE_BOARD_CAP["name"], "Left", "F2F1EBFF", WE_FN + "LiftName")]
    for r, (label, fn) in zip(L["rows"], (("Status", "LiftStatus"), ("Wait", "LiftWait"), ("Last ride", "LastRide"))):
        f0, f1 = r["field"]
        fields.append((label, (f0 + 0.03, yf, r["z"]), f1 - f0 - 0.06, WE_BOARD_CAP["row"], "Left", bink, WE_FN + fn))
    out["SkiLiftBoard"] = fields
    # T355 A2 fix round: the trailhead name lives on its own prefab, SkiTrailheadNameStrip (trail_signs.py TH: 1.20 x 0.24 charcoal
    # strip at STRIP_ZC, face z_game FACE_Z, same origin as the header), stood only with WE names (critique H1).
    th = TS.TH
    out["SkiTrailheadNameStrip"] = [("Trail name", (0.0, -th["FACE_Z"], th["STRIP_ZC"]), th["W"] - 2 * 0.06, WE_TRAILHEAD_CAP,
                                     "Center", "F2F1EBFF", WE_FN + "TrailheadName")]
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
            group = WE_BLADE_GROUP if fn.endswith("BladeText") or fn.endswith("TrailheadName") else None
            nodes.append(_node(name, pos, cap / WE_CAP_PER_SCALE, width, ink, fn, align, group=group))
        txt = ("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
               f"<!-- Write Everywhere default layout for {prefab} (optional: the mod works without WE). Generated by\n"
               f"     assets/blender/junction_signs.py (T324 art {LETTER}{'; T355 A2 art ' + A2_LETTER if prefab == 'SkiTrailheadNameStrip' else ''}) from the same constants as the mesh: VARIANT N (x negated).\n"
               "     Frame = prefab-local game meters, offset = text field anchor on the front face + 4 mm, rotation y 0 faces +Z.\n"
               "     Formulae: public static methods of SkiResortMod.SkiSignWe (Integrations/WriteEverywhereIntegration.cs, T325).\n"
               "     One <children> tree per text. Never add hideMesh. -->\n"
               "<WELayout>\n" + "\n".join(nodes) + "\n</WELayout>\n")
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


VIEWS_A2 = VIEWS[:3] + (("side_left", (-1.0, 0.0, 0.08)),) + VIEWS[3:]


def default_tint(prefab):
    rows = ROWS.get(prefab)
    if prefab == "SkiSignPlateDisc":
        return {"G": TS.srgb_to_linear(rows[1][1])}                    # the Blue row
    return {"G": TS.srgb_to_linear(rows[1][1])} if rows else None      # previews show the Trail row (the common one)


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
        "generator": "assets/blender/junction_signs.py", "args": list(args or []), "ticket": (f"T355 art A2 ({A2_LETTER})" if prefab in A2_JUNCTION else f"T324 art {LETTER}"),
        "kind": ("placeable anchor (T355e surgery: UIObject + PlaceableObject; saved by vanilla)" if "Anchor" in prefab
                 else "prop (code-placed by the sign system, never saved)"),
        "object_prefabs": sorted(o for o, (m, _c, _w) in blade_objects().items() if m == prefab) or [prefab],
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
        gnd = spec_of(prefab)["kind"] not in ("blade", "plate", "lamp", "sash")
        views = VIEWS_A2 if prefab in A2_JUNCTION else VIEWS
        paths = cs2_preview.preview(obj, asset_dir, name, pdir, modes=("pbr",), views=views, tint=tint, resolution=(800, 800),
                                    ground=gnd)
        paths += cs2_preview.preview(obj, asset_dir, name, pdir, modes=("density",), views=VIEWS[1:2], tint=tint,
                                     resolution=(800, 800), ground=gnd)
        sheet = os.path.join(pdir, f"{name}_views.png")
        cs2_preview._write_rgba(sheet, cs2_preview._hstack(
            [cs2_preview._load_rgba(os.path.join(pdir, f"{name}_pbr_{v}.png")) for v, _d in views]))
        data["previews"] = [os.path.basename(p) for p in paths] + [os.path.basename(sheet)]
    cs2_validate.write_manifest(asset_dir, name, data)
    print(f"[junction_signs] exported {asset_dir}: {held['tris']} tris, {A} px x {len(maps)} maps, 0 errors / {len(warns)} warnings")
    return asset_dir, obj, data


# --------------------------------------------------------------------------------------
# Scene shots: close-ups, lineup, game distances, the junction (sample names: PREVIEW ONLY)
# --------------------------------------------------------------------------------------

def _txt_mat(rig, rgb, name, emit=None):
    mat = rig.track_data(bpy.data.materials, bpy.data.materials.new(name))
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (*TS.srgb_to_linear(rgb), 1.0)
    bsdf.inputs["Roughness"].default_value = 0.8
    if emit:
        bsdf.inputs["Emission Color"].default_value = (*emit, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 3.0
    return mat


def load_context(ctx_dir):
    """Scale references from a local folder (never committed): a vanilla citizen body and the vanilla ParkSignpost01,
    decoded from the installed game with the vanilla-detail-benchmark readers (docs/research/art/vanilla-detail-benchmark.md)
    and written as Blender-frame OBJ: Male_body.obj, ParkSignpost01_uv.obj (+ ParkSignpost01_base.png). Missing files fall
    back to a 1.8 m stand-in figure / no signpost. Returns {key: (mesh, label)}."""
    out = {}
    files = (("person", "Male_body.obj", None, (0.36, 0.39, 0.45)), ("signpost", "ParkSignpost01_uv.obj", "ParkSignpost01_base.png", None))
    for key, fn, tex, rgb in files:
        p = os.path.join(ctx_dir, fn) if ctx_dir else ""
        if not (p and os.path.exists(p)):
            continue
        before = set(bpy.data.objects)
        bpy.ops.wm.obj_import(filepath=p, forward_axis="Y", up_axis="Z")
        new = [o for o in bpy.data.objects if o not in before]
        o = new[0]
        me = o.data
        for poly in me.polygons:
            poly.use_smooth = True
        mat = bpy.data.materials.new(f"T324ctx_{key}")
        mat.use_nodes = True
        bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        bsdf.inputs["Roughness"].default_value = 0.8
        if tex and os.path.exists(os.path.join(ctx_dir, tex)):
            node = mat.node_tree.nodes.new("ShaderNodeTexImage")
            node.image = bpy.data.images.load(os.path.join(ctx_dir, tex))
            mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
        else:
            bsdf.inputs["Base Color"].default_value = (*TS.srgb_to_linear(rgb or (0.5, 0.5, 0.5)), 1.0)
        me.materials.clear()
        me.materials.append(mat)
        o.hide_render = True
        out[key] = (me, {"person": "vanilla citizen body (Male_body, bind pose, matte)",
                         "signpost": "vanilla ParkSignpost01 (its BaseColor, untinted)"}[key])
    if "person" not in out:                         # stand-in: a 1.8 m figure
        bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.19, depth=1.50, location=(0, 0, 0.75))
        body = bpy.context.active_object
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.13, location=(0, 0, 1.66))
        head = bpy.context.active_object
        bpy.ops.object.select_all(action="DESELECT")
        body.select_set(True)
        head.select_set(True)
        bpy.context.view_layer.objects.active = body
        bpy.ops.object.join()
        mat = bpy.data.materials.new("T324ctx_person")
        mat.use_nodes = True
        next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (0.1, 0.12, 0.16, 1)
        body.data.materials.append(mat)
        body.hide_render = True
        out["person"] = (body.data, "1.8 m stand-in figure")
    return out


def shots(built, out_dir, samples=None, ctx_dir=None, work_dir=None):
    """`built`: {prefab: (obj, asset_dir)}. Renders T324Art<LETTER>_*.png into out_dir."""
    import cs2_preview as P
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    # scale references (made before the rig, so the rig hides them; instanced below as J_ objects)
    ctx = load_context(ctx_dir)
    t7 = None
    if work_dir:
        TS.A = 512
        t7obj, t7B, _g = TS.build_asset("SkiTrailSignCircle")
        t7dir = os.path.join(os.path.abspath(work_dir), "_t7_context")
        os.makedirs(t7dir, exist_ok=True)
        TS.write_maps("SkiTrailSignCircle", t7B, t7dir)
        t7obj.hide_render = True
        t7 = (t7obj, t7dir, TS.mesh_name("SkiTrailSignCircle"))
    first = next(iter(built.values()))[0]
    rig = P._Rig(first, samples)
    first.hide_render = True
    written = []
    meshes = {}
    mats = {}

    def mesh_for(prefab, row):
        key = (prefab, row)
        if key not in meshes:
            if prefab == "T7":
                obj, adir, nm = t7
            else:
                obj, adir = built[prefab]
                nm = mesh_name(prefab)
            me = rig.track_data(bpy.data.meshes, obj.data.copy())
            tint = {"G": TS.srgb_to_linear(dict(ROWS[prefab])[row])} if row is not None else None
            me.materials.clear()
            me.materials.append(P._pbr_material(rig, adir, nm, tint, mat_name=f"T324{LETTER}_{prefab}_{row}"))
            meshes[key] = me
        return meshes[key]

    def link(name, data, mw):
        o = rig.track(bpy.data.objects.new(f"J_{name}_{len(rig.objects)}", data))
        bpy.context.collection.objects.link(o)
        o.matrix_world = mw
        o.hide_render = True
        return o

    def inst(prefab, row, mw):
        return link(prefab, mesh_for(prefab, row), mw)

    def context(key, mw):
        if key == "t7":
            return [inst("T7", None, mw)] if t7 else []
        return [link(f"ctx_{key}", ctx[key][0], mw)] if key in ctx else []

    def text(body, mw, size, align, rgb):
        cu = rig.track_data(bpy.data.curves, bpy.data.curves.new(f"JT_{len(rig.objects)}", type="FONT"))
        cu.body = body
        cu.size = size
        cu.align_x = align
        cu.align_y = "CENTER"
        key = tuple(rgb)
        if key not in mats:
            mats[key] = _txt_mat(rig, rgb, f"T324{LETTER}_text_{len(mats)}")
        cu.materials.append(mats[key])
        return link("text", cu, mw)

    def T(x, y, z):
        return M.Translation((x, y, z))

    def Rz(deg):
        return M.Rotation(math.radians(deg), 4, "Z")

    RX90 = M.Rotation(math.radians(90.0), 4, "X")      # text plane (XY, normal +Z) -> faces -Y, reads +X
    INK = {k: tuple(int(v[i:i + 2], 16) / 255.0 for i in (0, 2, 4)) for k, v in WE_INK.items()}

    def fit_text(o, width):
        bpy.context.view_layer.update()
        w = o.dimensions.x
        if w > width:
            o.matrix_world = o.matrix_world @ M.Scale(width / w, 4)

    PLATES = {"lift": "SkiSignPlateLift", "green": "SkiSignPlateCircle", "blue": "SkiSignPlateSquare",
              "black": "SkiSignPlateDiamond", "double": "SkiSignPlateDouble"}

    def wcode(W):
        return f"{int(round(W * 10)):02d}"

    def blade_group(mw_blade, W, color, side, sym, name, names=True):
        group = [inst(f"SkiSignBlade{wcode(W)}{side}", color, mw_blade)]
        sl = blade_slots(W, side)
        zc, yf = blade_zc(), -BLADE_T / 2.0
        x = sl["double_x"] if sym == "double" else sl["single_x"]
        group.append(inst(PLATES[sym], None, mw_blade @ T(x, yf, zc)))
        if names and name and sl["name_field"]:
            n0, n1 = sl["name_field"]
            right = side == "R"
            xa = n1 - 0.01 if right else n0 + 0.01
            o = text(name, mw_blade @ T(xa, yf - 0.002, zc - 0.005) @ RX90, WE_BLADE_CAP / 0.72, "RIGHT" if right else "LEFT",
                     INK[color])
            fit_text(o, n1 - n0 - 0.02)
            group.append(o)
        return group

    def gantry_group(prefab, mw, W, stacks, names=True):
        """stacks: one list per hang row; each row (color, side, symbol, name) from the top. One width per gantry."""
        group = [inst(prefab, None, mw)]
        spec = ASSETS[prefab]
        rows = (0.0,) if spec["rows"] == 1 else (-ROW_Y_TWO, ROW_Y_TWO)
        for (ry, blades) in zip(rows, stacks):
            for kk, (color, side, sym, name) in enumerate(blades):
                mwb = mw @ T(0.0, ry, HOOK_Z - kk * PITCH)
                if ry > 0:
                    mwb = mwb @ Rz(180.0)
                group += blade_group(mwb, W, color, side, sym, name, names)
        return group

    def board_group(mw, lamp="SkiLiftBoardLampOpen", names=True):
        prefab = "SkiLiftBoard" if names else "SkiLiftBoardPlain"
        d = ASSETS[prefab]
        group = [inst(prefab, None, mw)]
        _yb, yf, _yfr = _panel_y(d)
        lx, lz = lamp_mount(d)
        if lamp in built:
            group.append(inst(lamp, None, mw @ T(lx, yf, lz)))
        if names:
            vals = ("Storm Peak Express", "Open" if lamp.endswith("Open") else "Closed", "Wait 5 min", "Last ride 4:00 PM")
            for (label, c, width, cap, align, ink, fn), val in zip(we_text_fields()["SkiLiftBoard"], vals):
                o = text(val, mw @ T(c[0], c[1] - 0.003, c[2] - 0.003) @ RX90, cap / 0.72, "LEFT", (0.95, 0.945, 0.92))
                fit_text(o, width)
                group.append(o)
        return group

    try:
        P.EMISSIVE_STRENGTH = 1.0          # 5 and 2.5 washed the lit lens to mint / salmon under AgX; game intensity 2.0 [U]
        cam = P._make_camera(rig)
        _w, sun = P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        ground.scale = (30.0, 30.0, 1.0)
        sc = rig.scene
        caps = {}

        def caption(textline, slot=0):
            """Camera-locked caption lines (yellow): slot 0 = the WE note, slot 1 = the placeholder map note."""
            if textline not in caps:
                cu = rig.track_data(bpy.data.curves, bpy.data.curves.new(f"JT_cap{len(caps)}", type="FONT"))
                cu.body = textline
                cu.size = 0.028
                mat = _txt_mat(rig, (0.0, 0.0, 0.0), f"T324{LETTER}_caption{len(caps)}", emit=(1.0, 0.85, 0.2))
                cu.materials.append(mat)
                o = rig.track(bpy.data.objects.new(f"J_caption{len(caps)}", cu))
                bpy.context.collection.objects.link(o)
                o.parent = cam
                caps[textline] = (o, slot)
            caps[textline] = (caps[textline][0], slot)   # the slot is per shot (CAP_MAP is slot 0 alone, 1 with CAP_WE)
            return [caps[textline][0]]

        CAP_WE = "Names via Write Everywhere (preview only; the meshes carry no text)"
        CAP_MAP = "Map board face: placeholder texture"

        def shot(label, group, target, direction, distance, res, world=None, shadow=True, folder=None):
            nonlocal sun
            for o in rig.objects:
                if o.name.startswith("J_"):
                    o.hide_render = o not in group
            aspect = res[0] / res[1]
            half = math.tan(math.radians(P.VERTICAL_FOV_DEG) / 2.0)
            sc_ = min(1.0, aspect / 1.78)
            for o, slot in caps.values():
                o.location = (-half * aspect + 0.02, -half + 0.02 + slot * 0.04 * sc_, -1.0)
                o.scale = (sc_, sc_, sc_)
            if world is not None:
                rig.objects.remove(sun)
                bpy.data.objects.remove(sun, do_unlink=True)
                _w2, sun = P._make_world(rig, **world)
            sun.data.use_shadow = shadow
            sc.render.resolution_x, sc.render.resolution_y = res
            P._aim(cam, target, direction, distance)
            os.makedirs(folder or out_dir, exist_ok=True)
            path = os.path.join(folder or out_dir, f"T324Art{LETTER}_{label}.png")
            written.append(P._render(rig, path, engine="EEVEE"))
            print(f"[junction_signs] shot -> {path}")
            sun.data.use_shadow = True
            if world is not None:
                rig.objects.remove(sun)
                bpy.data.objects.remove(sun, do_unlink=True)
                _w3, sun = P._make_world(rig, **P.NOON)

        I = M.Identity(4)
        G18_WE = [("Lift", "L", "lift", "Storm Peak Express"), ("Trail", "L", "green", "Hot Cakes"),
                  ("Trail", "L", "blue", "Upper Ridge"), ("Trail", "C", "black", "Chute 3"),
                  ("Trail", "L", "double", "to Lower Bowl")]
        G24_FRONT = [("Lift", "R", "lift", "Summit Gondola"), ("Trail", "R", "blue", "Glades Traverse"),
                     ("Trail", "R", "double", "The Chutes"), ("Trail", "C", "green", "Sunset")]
        G24_BACK = [("Lift", "L", "lift", "Storm Peak Express"), ("Trail", "L", "green", "Easy Street"),
                    ("Trail", "C", "green", "to Base Area"), ("Trail", "L", "blue", "Upper Ridge")]
        # --- close-ups -------------------------------------------------------------------------------------------
        if "SkiSignGantry18" in built:
            g = gantry_group("SkiSignGantry18", I, 1.6, [G18_WE])
            shot("gantry18_close", g + caption(CAP_WE), (0.0, 0.0, 3.0), (0.45, -1.0, 0.05), 5.0, (1200, 1400))
            shot("gantry18_close_back", g, (0.0, 0.0, 3.0), (-0.45, 1.0, 0.05), 5.0, (1200, 1400))
            g2 = gantry_group("SkiSignGantry18", I, 0.9, [G18_WE], names=False)
            shot("gantry18_vanilla", g2, (0.0, 0.0, 3.0), (0.45, -1.0, 0.05), 5.0, (1200, 1400))
            shot("gantry18_beam_detail", g2, (0.45, 0.0, 3.8), (0.6, -1.0, 0.35), 1.5, (1200, 900))
            shot("gantry18_post_seam", [inst("SkiSignGantry18", None, I)], (-1.03, 0.0, 1.6), (0.3, -1.0, 0.1), 1.6, (900, 1100))
        if "SkiSignGantry24" in built:
            g = gantry_group("SkiSignGantry24", I, 2.0, [G24_FRONT, G24_BACK])
            shot("gantry24_close", g + caption(CAP_WE), (0.0, 0.0, 3.0), (0.45, -1.0, 0.05), 5.8, (1400, 1300))
            shot("gantry24_close_back", g + caption(CAP_WE), (0.0, 0.0, 3.0), (-0.45, 1.0, 0.05), 5.8, (1400, 1300))
            g3 = gantry_group("SkiSignGantry24", I, 0.9, [G24_FRONT, G24_BACK[:3]], names=False)
            shot("gantry24_vanilla_pairing", g3, (0.0, 0.0, 3.0), (0.45, -1.0, 0.05), 5.8, (1400, 1300))
        for color in ("Lift", "Trail"):
            for side, sym, nm in (("L", "lift" if color == "Lift" else "blue", "Storm Peak Express" if color == "Lift" else "Upper Ridge"),
                                  ("R", "lift" if color == "Lift" else "double", "Summit Gondola" if color == "Lift" else "The Chutes"),
                                  ("C", "lift" if color == "Lift" else "green", "Village Lift" if color == "Lift" else "to Base Area")):
                if f"SkiSignBlade16{side}" not in built:
                    continue
                g = blade_group(T(0, 0, 1.6), 1.6, color, side, sym, nm)
                shot(f"blade16_{color.lower()}_{side}_close", g + caption(CAP_WE), (0.0, 0.0, 1.6 + blade_zc()),
                     (0.35, -1.0, 0.15), 1.75, (1400, 600))
        if "SkiSignBlade09L" in built:
            g = []
            for j, (side, sym) in enumerate((("L", "green"), ("C", "black"), ("R", "double"))):
                for i, color in enumerate(("Lift", "Trail")):
                    g += blade_group(T((i - 0.5) * 1.05, 0, 2.0 - j * PITCH), 0.9, color, side, sym if color == "Trail" else "lift",
                                     None, names=False)
            shot("blade09_stubs", g, (0.0, 0.0, 2.0 + blade_zc() - PITCH), (0.25, -1.0, 0.1), 2.6, (1300, 900))
        if "SkiSignBlade16L" in built:
            g = blade_group(T(0, 0, 1.6), 1.6, "Trail", "L", "green", None, names=False)
            shot("blade16_hardware", g, (-0.40, 0.0, 1.6 - 0.05), (0.5, -1.0, 0.45), 0.65, (1000, 800))
        for pn in ("SkiSignPlateCircle", "SkiSignPlateSquare", "SkiSignPlateDiamond", "SkiSignPlateDouble", "SkiSignPlateLift"):
            if pn in built:
                o = inst(pn, None, T(0, 0, 1.5))
                shot(f"{pn}_close", [o], (0.0, 0.0, 1.5), (0.25, -1.0, 0.1), 0.58 if ASSETS[pn]["W"] < 0.35 else 0.8, (700, 600))
        if "SkiLiftBoard" in built and "SkiLiftBoardPlain" in built:
            b = board_group(I, "SkiLiftBoardLampOpen")
            shot("liftboard_close", b + caption(CAP_WE), (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.7, (1200, 1100))
            shot("liftboard_close_noshadow", b, (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.7, (1200, 1100), shadow=False,
                 folder=os.path.join(os.path.abspath(work_dir or out_dir), "debug"))
            b2 = board_group(I, "SkiLiftBoardLampClosed", names=False)
            shot("liftboard_vanilla_closed", b2, (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.7, (1200, 1100))
            shot("liftboard_back", b2, (0.0, 0.0, 1.9), (-0.45, 1.0, 0.05), 2.7, (1200, 1100))
            lx, lz = lamp_mount(ASSETS["SkiLiftBoard"])
            shot("liftboard_lamp_detail", b, (lx, -0.2, lz - 0.05), (0.35, -1.0, 0.2), 0.75, (1000, 800))
            shot("liftboard_lamp_from_above", b, (lx, -0.2, lz), (0.3, -1.0, 0.9), 1.0, (1000, 800))
            bo = board_group(I, "SkiLiftBoardLampOpen", names=False)
            shot("liftboard_dusk_open", bo, (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.7, (1200, 1100), world=P.DUSK)
            shot("liftboard_dusk_closed", b2, (0.0, 0.0, 1.9), (0.35, -1.0, 0.05), 2.7, (1200, 1100), world=P.DUSK)
            sg = board_group(I, "SkiLiftBoardLampOpen") + context("person", T(1.35, -0.55, 0.0) @ Rz(-12.0)) \
                + context("t7", T(-1.55, 0.2, 0.0)) + context("signpost", T(2.6, 0.9, 0.0) @ Rz(-20.0))
            shot("liftboard_scale", sg + caption(CAP_WE), (0.4, 0.0, 1.8), (0.25, -1.0, 0.08), 6.0, (1600, 1000))
        if "SkiTrailMapBoard" in built:
            m = [inst("SkiTrailMapBoard", None, I)]
            shot("mapboard_close", m + caption(CAP_MAP), (0.0, 0.0, 1.95), (0.3, -1.0, 0.05), 3.5, (1300, 1100))
            shot("mapboard_back", m, (0.0, 0.0, 1.95), (-0.45, 1.0, 0.05), 3.5, (1300, 1100))

        # --- lineup ----------------------------------------------------------------------------------------------
        line = []
        x = 0.0
        for pn in ("SkiSignGantry18", "SkiSignGantry24"):
            if pn in built:
                x += post_x(ASSETS[pn]["clear"]) + 0.2
                line.append(inst(pn, None, T(x, 0, 0)))
                x += post_x(ASSETS[pn]["clear"]) + 0.6
        for w in BLADE_W:
            W = BLADE_W[w]
            for j, side in enumerate(SIDES):
                pn = f"SkiSignBlade{w}{side}"
                if pn in built:
                    line.append(inst(pn, "Trail" if j else "Lift", T(x + W / 2, 0, 2.6 - j * 0.42)))
            x += W + 0.3
        px0 = x
        for j, pn in enumerate(("SkiSignPlateCircle", "SkiSignPlateSquare", "SkiSignPlateDiamond", "SkiSignPlateLift",
                                "SkiSignPlateDouble")):
            if pn in built:
                line.append(inst(pn, None, T(px0 + 0.25 + (j % 2) * 0.5, 0, 2.4 - (j // 2) * 0.4)))
        x = px0 + 1.3
        if "SkiLiftBoard" in built:
            x += 0.8
            line += board_group(T(x, 0, 0), "SkiLiftBoardLampOpen", names=False)
            x += 1.8
            line += board_group(T(x, 0, 0), "SkiLiftBoardLampClosed", names=True)
            x += 1.0
        if "SkiTrailMapBoard" in built:
            x += 1.4
            line.append(inst("SkiTrailMapBoard", None, T(x, 0, 0)))
            x += 1.3
        line += context("person", T(x + 0.5, -0.3, 0.0))
        x += 1.0
        shot("lineup", line + caption(CAP_WE), (x / 2.0, 0.0, 2.0), (0.15, -1.0, 0.12), 0.62 * x + 1.5, (2400, 1000))

        # --- the junction scene (two gantries + map board + lift board), sample names PREVIEW ONLY ---------------
        if "SkiSignGantry18" in built and "SkiSignGantry24" in built:
            left = G18_WE[:4]

            def junction(names):
                w18, w24 = (1.6, 2.0) if names else (0.9, 0.9)
                j = gantry_group("SkiSignGantry18", T(-3.3, 0.0, 0.0) @ Rz(-8.0), w18, [left], names)
                j += gantry_group("SkiSignGantry24", T(3.5, 0.4, 0.0) @ Rz(8.0), w24, [G24_FRONT, G24_BACK], names)
                if "SkiTrailMapBoard" in built:
                    j.append(inst("SkiTrailMapBoard", None, T(0.0, 2.2, 0.0)))
                if "SkiLiftBoard" in built:
                    j += board_group(T(8.6, 3.6, 0.0) @ Rz(16.0), "SkiLiftBoardLampOpen", names)
                j += context("person", T(-1.2, -1.4, 0.0) @ Rz(10.0)) + context("t7", T(-5.6, -0.6, 0.0) @ Rz(-10.0)) \
                    + context("signpost", T(-7.3, 1.6, 0.0) @ Rz(-25.0))
                return j

            J = junction(True)
            JV = junction(False)
            shot("junction_approach", J + caption(CAP_WE) + caption(CAP_MAP, 1), (0.4, 1.0, 2.6), (0.05, -1.0, 0.02), 12.0,
                 (1920, 1080))
            shot("junction_three_quarter", J + caption(CAP_WE) + caption(CAP_MAP, 1), (1.5, 1.0, 2.4), (0.75, -1.0, 0.22), 13.5,
                 (1920, 1080))
            shot("junction_vanilla", JV + caption(CAP_MAP, 1), (0.4, 1.0, 2.6), (0.05, -1.0, 0.02), 12.0, (1920, 1080))
            for dist in (15, 30, 60, 120):
                shot(f"game_{dist}m", JV, (1.0, 1.0, 2.0), (0.35, -1.0, 0.85), float(dist), (1920, 1080))
            for dist in (30, 60):
                shot(f"game_upslope_{dist}m", JV, (1.0, 1.0, 2.0), (0.35, 1.0, 0.85), float(dist), (1920, 1080))
            shot("game_30m_we", J, (1.0, 1.0, 2.0), (0.35, -1.0, 0.85), 30.0, (1920, 1080))
    finally:
        rig.restore()
    return written



# --------------------------------------------------------------------------------------
# T355 A2 scene shots: the derived signs with their plates, digits and sashes as the code stands them (PREVIEW ONLY names)
# --------------------------------------------------------------------------------------

A2_TRAIL = ("SkiTrailheadSign", "SkiTrailheadNameStrip", "SkiClosureRope12", "SkiClosureRope20", "SkiClosureRope30", "SkiClosedPlate", "SkiClosedPlateEu",
            "SkiSlowBanner", "SkiMergeSign", "SkiCautionCross", "SkiTrailSignDisc", "SkiTrailSignCircle", "SkiTrailPole")
A2_SHOT_NEEDS = ["SkiSignGantry18", "SkiSignBlade16L", "SkiSignBlade16R", "SkiSignBlade16C", "SkiSignPlateCircle",
                 "SkiSignPlateSquare", "SkiSignPlateDiamond", "SkiSignPlateLift", "SkiSignBlade20L"]


def gb(p):
    """Game frame (prefab-local, the code's constants) -> Blender."""
    return (-p[0], -p[2], p[1])


def shots_a2(built, out_dir, samples=None, ctx_dir=None, work_dir=None, before=None):
    """A2ArtC_*.png: close-ups (front and back), the trailhead NA / EU with its 0.40 plate and T5 digits (with and without the WE
    name strip), rope sets with their plates, the EU discs with T4 digits in every row, a gantry with a lodge row and a closed
    sash, the anchors, a lineup, a scale shot, slope shots (10 / 20 / 30 deg, cross-slope and fall line) and the game distances.
    `before`: a folder built from the v1 commit's generators (index.json + v1.blend + maps) -> pair_<HIGH>.png before / after
    pairs at 15 / 30 / 60 m. The trail meshes and the digit glyphs are built here from their own generators (same constants)."""
    import cs2_preview as P
    import number_tiles as NT
    out_dir = os.path.abspath(out_dir)
    work = os.path.join(os.path.abspath(work_dir or out_dir), "_a2_shots")
    os.makedirs(out_dir, exist_ok=True)
    ctx = load_context(ctx_dir)
    src = {}            # prefab -> (obj, dir, map name, rows)
    for pn, (obj, adir) in built.items():
        src[pn] = (obj, adir, mesh_name(pn), ROWS.get(pn))
    for pn in A2_TRAIL:
        d = os.path.join(work, pn)
        os.makedirs(d, exist_ok=True)
        obj, B, _g = TS.build_asset(pn)
        TS.write_maps(pn, B, d)
        obj.hide_render = True
        src[pn] = (obj, d, TS.mesh_name(pn), TS.ROWS.get(pn))
    for cls in ("T4", "T5"):
        d = os.path.join(work, f"tiles_{cls}")
        os.makedirs(d, exist_ok=True)
        owner = f"tiles{cls}"
        for m, arr in NT.glyph_maps(cls).items():
            cs2_asset._write_png(os.path.join(d, f"{owner}_{m}.png"), f"{owner}_{m}", np.flipud(arr), 512, is_data=True)
        for g in range(10):
            ob = NT.build_glyph(cls, g)
            ob.hide_render = True
            src[NT.tile_name(cls, g)] = (ob, d, owner, None)
    if before:                       # v1 meshes (built by the v1 generators, saved with their maps): keys "V1:<prefab>"
        with open(os.path.join(before, "index.json"), encoding="utf-8") as fh:
            idx = json.load(fh)
        with bpy.data.libraries.load(os.path.join(before, "v1.blend")) as (_src, dst):
            dst.objects = [v["obj"] for v in idx.values()]
        for key, v in idx.items():
            ob = bpy.data.objects[v["obj"]]
            src["V1:" + key] = (ob, os.path.join(before, v["dir"]), v["map"], [tuple(r) for r in v["rows"]] if v.get("rows") else None)
    first = next(iter(built.values()))[0]
    rig = P._Rig(first, samples)
    first.hide_render = True
    written, meshes, mats = [], {}, {}

    def mesh_for(pn, row, tint=None):
        key = (pn, row, tint)
        if key not in meshes:
            obj, adir, nm, rows = src[pn]
            me = rig.track_data(bpy.data.meshes, obj.data.copy())
            t = tint if tint is not None else (dict(rows)[row] if row is not None else None)
            me.materials.clear()
            me.materials.append(P._pbr_material(rig, adir, nm, {"G": TS.srgb_to_linear(t)} if t is not None else None,
                                                mat_name=f"A2{A2_LETTER}_{pn}_{row}_{tint}"))
            meshes[key] = me
        return meshes[key]

    def link(name, data, mw):
        o = rig.track(bpy.data.objects.new(f"J_{name}_{len(rig.objects)}", data))
        bpy.context.collection.objects.link(o)
        o.matrix_world = mw
        o.hide_render = True
        return o

    def inst(pn, row, mw, tint=None):
        return link(pn, mesh_for(pn, row, tint), mw)

    def T(x, y, z):
        return M.Translation((x, y, z))

    def Rz(deg):
        return M.Rotation(math.radians(deg), 4, "Z")

    def Ry(deg):
        return M.Rotation(math.radians(deg), 4, "Y")

    RX90 = M.Rotation(math.radians(90.0), 4, "X")

    def text(body, mw, size, align, rgb):
        cu = rig.track_data(bpy.data.curves, bpy.data.curves.new(f"JT_{len(rig.objects)}", type="FONT"))
        cu.body = body
        cu.size = size
        cu.align_x = align
        cu.align_y = "CENTER"
        k = tuple(rgb)
        if k not in mats:
            mats[k] = _txt_mat(rig, rgb, f"A2{A2_LETTER}_text_{len(mats)}")
        cu.materials.append(mats[k])
        return link("text", cu, mw)

    def fit(o, width):
        bpy.context.view_layer.update()
        if o.dimensions.x > width:
            o.matrix_world = o.matrix_world @ M.Scale(width / o.dimensions.x, 4)

    def context(key, mw):
        return [link(f"ctx_{key}", ctx[key][0], mw)] if key in ctx else []

    def digits(n, cls, blank, window_g, cell, mw, v1=False):
        """TrailSignRules.Digits, in Blender: the window (game frame) to Blender, digit i at game x = window.x - u."""
        out = []
        t = str(n)
        k = len(t)
        back = blank and k < 3
        wx, wy, wz = gb(window_g)
        pre = "V1:" if v1 else ""
        if back:
            out.append(inst(pre + NT.tile_name(cls, None), None, mw @ T(wx, wy, wz)))
        for i, ch in enumerate(t):
            u = (i - (k - 1) * 0.5) * cell
            out.append(inst(pre + NT.tile_name(cls, int(ch)), None, mw @ T(wx + u, wy - (0.003 if back else 0.0), wz)))
        return out

    TH_PLATE_PN = {"green": ("SkiTrailheadPlateCircle", None), "blue": ("SkiTrailheadPlateSquare", None),
                   "black": ("SkiTrailheadPlateDiamond", None), "double": ("SkiTrailheadPlateDouble", None)}
    NA_PLATE = {"green": ("SkiSignPlateCircle", None), "blue": ("SkiSignPlateSquare", None), "black": ("SkiSignPlateDiamond", None)}
    EU = {"green": "Green", "blue": "Blue", "red": "Red", "black": "Black", "route": "Route"}
    th = TS.TH
    TH_PLATE_G = (th["PLATE_GX"], th["ZC"], round(th["FACE_Z"] + th["SOCKET_T"], 4))
    TH_WIN_G = (th["WIN_GX"], th["ZC"], round(th["FACE_Z"] + th["SOCKET_T"], 4))
    T5_CELL = NT.layout("T5")["cell_w"]

    def trailhead(mw, scheme, cls_color, number, name=None):
        """The code's trailhead: header + plate + T5 digits; the name strip and its WE name only with a name (WE on)."""
        g = [inst("SkiTrailheadSign", None, mw)]
        pn, row = TH_PLATE_PN[cls_color] if scheme == "na" else ("SkiTrailheadPlateDisc", EU[cls_color])
        g.append(inst(pn, row, mw @ T(*gb(TH_PLATE_G))))
        g += digits(number, "T5", False, TH_WIN_G, T5_CELL, mw)
        if name:
            g.append(inst("SkiTrailheadNameStrip", None, mw))
            o = text(name, mw @ T(0.0, -th["FACE_Z"] - 0.003, th["STRIP_ZC"] - 0.004) @ RX90, WE_TRAILHEAD_CAP / 0.72, "CENTER",
                     (0.95, 0.945, 0.92))
            fit(o, th["W"] - 0.12)
            g.append(o)
        return g

    def trailhead_v1(mw, cls_color, number):
        """v1 (83ff99e6): one mesh with the empty strip, the 0.28 junction plate at (0.22, 2.05), T3 tiles with the Blank."""
        pn, row = NA_PLATE[cls_color]
        return ([inst("V1:SkiTrailheadSign", None, mw), inst(pn, row, mw @ T(*gb((0.22, 2.05, 0.035))))]
                + digits(number, "T3", True, (-0.20, 2.05, 0.035), 0.10, mw, v1=True))

    def disc(mw, row, number, v1=False):
        return [inst("SkiTrailSignDisc", row, mw)] + (digits(number, "T4", False, (0.0, 2.0, 0.057), 0.09, mw, v1=v1) if number else [])

    def rope(mw, width, eu, plate_mw=None, v1=False):
        pre = "V1:" if v1 else ""
        return [inst(pre + f"SkiClosureRope{width}", None, mw),
                inst(pre + ("SkiClosedPlateEu" if eu else "SkiClosedPlate"), None, plate_mw or mw)]

    INK = {k: tuple(int(v[i:i + 2], 16) / 255.0 for i in (0, 2, 4)) for k, v in WE_INK.items()}
    PL = {"lift": ("SkiSignPlateLift", None), "lodge": ("SkiSignPlateLodge", None), "green": ("SkiSignPlateCircle", None),
          "blue": ("SkiSignPlateSquare", None), "black": ("SkiSignPlateDiamond", None), "eu_red": ("SkiSignPlateDisc", "Red"),
          "eu_blue": ("SkiSignPlateDisc", "Blue"), "eu_green": ("SkiSignPlateDisc", "Green"), "eu_black": ("SkiSignPlateDisc", "Black"),
          "eu_route": ("SkiSignPlateDisc", "Route"), "lodge_v1": ("V1:SkiSignPlateLodge", None)}
    LODGE_V1 = (0.722, 0.549, 0.361)

    def blade(mwb, row, side, sym, name, closed=False, names=True, v1=False):
        """A blade as T355b stands it (fix round): a Lodge row = the Lift object prefab (light ink, single-plate name start),
        Variation 2; a closed row = the sash and no "(Closed)" suffix (the suffix stays the no-art fallback)."""
        tint = LODGE_V1 if (v1 and row == "Lodge") else None
        g = [inst(f"SkiSignBlade16{side}", row, mwb, tint)]
        sl = blade_slots(1.6, side)
        zc, yf = blade_zc(), -BLADE_T / 2.0
        pn, prow = PL[sym]
        g.append(inst(pn, prow, mwb @ T(sl["single_x"], yf, zc)))
        if names and name and sl["name_field"]:
            n0, n1 = sl["name_field"]
            light = row == "Lift" or (row == "Lodge" and not v1)
            if light:
                if side == "R":
                    n1 += DOUBLE_W - PLATE_H
                else:
                    n0 -= DOUBLE_W - PLATE_H
            right = side == "R"
            o = text(name + (" (Closed)" if closed and v1 else ""), mwb @ T(n1 - 0.01 if right else n0 + 0.01, yf - 0.002, zc - 0.005)
                     @ RX90, WE_BLADE_CAP / 0.72, "RIGHT" if right else "LEFT", INK["Lift" if light else "Trail"])
            fit(o, n1 - n0 - 0.02)
            g.append(o)
        if closed:
            g.append(inst("SkiSignSashClosed16", None, mwb @ T(0.0, -SASH_Z, 0.0)))
        return g

    def stack(mw, rows, names=True, v1=False):
        g = []
        for k, (row, side, sym, name, closed) in enumerate(rows):
            g += blade(mw @ T(0.0, 0.0, HOOK_Z - k * PITCH), row, side, sym, name, closed, names, v1)
        return g

    G_ROWS = [("Lift", "L", "lift", "Storm Peak Express", False), ("Trail", "L", "lodge", "Summit Lodge", False),
              ("Trail", "R", "blue", "Upper Ridge", True), ("Trail", "C", "green", "Easy Street", False)]
    G_LODGE = [("Lodge" if r[2] == "lodge" else r[0],) + r[1:] for r in G_ROWS]
    G_EU = [("Lift", "L", "lift", "Storm Peak Express", False), ("Lodge", "L", "lodge", "Summit Lodge", False),
            ("Trail", "R", "eu_red", "12 Falcon Plunge", True), ("Trail", "C", "eu_blue", "7 Easy Street", False)]

    try:
        P.EMISSIVE_STRENGTH = 1.0
        cam = P._make_camera(rig)
        _w, sun = P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        ground.scale = (40.0, 40.0, 1.0)
        sc = rig.scene
        caps = {}

        def caption(line, slot=0):
            if line not in caps:
                cu = rig.track_data(bpy.data.curves, bpy.data.curves.new(f"JT_cap{len(caps)}", type="FONT"))
                cu.body = line
                cu.size = 0.028
                cu.materials.append(_txt_mat(rig, (0.0, 0.0, 0.0), f"A2{A2_LETTER}_caption{len(caps)}", emit=(1.0, 0.85, 0.2)))
                o = rig.track(bpy.data.objects.new(f"J_caption{len(caps)}", cu))
                bpy.context.collection.objects.link(o)
                o.parent = cam
                caps[line] = (o, slot)
            caps[line] = (caps[line][0], slot)
            return [caps[line][0]]

        CAP = "Names via Write Everywhere (preview only; the meshes carry no text)"

        def shot(label, group, target, direction, distance, res, world=None, cf=1.0):
            """cf < 1: the captions sit in the corner of the centered crop of that fraction (the pair sheets crop it)."""
            nonlocal sun
            for o in rig.objects:
                if o.name.startswith("J_"):
                    o.hide_render = o not in group
            aspect = res[0] / res[1]
            half = math.tan(math.radians(P.VERTICAL_FOV_DEG) / 2.0)
            sc_ = min(1.0, aspect / 1.78) * cf
            for o, slot in caps.values():
                o.location = ((-half * aspect + 0.02) * cf, (-half + 0.02) * cf + slot * 0.04 * sc_, -1.0)
                o.scale = (sc_, sc_, sc_)
            if world is not None:
                rig.objects.remove(sun)
                bpy.data.objects.remove(sun, do_unlink=True)
                _w2, sun = P._make_world(rig, **world)
            sc.render.resolution_x, sc.render.resolution_y = res
            P._aim(cam, target, direction, distance)
            path = os.path.join(out_dir, f"A2Art{A2_LETTER}_{label}.png")
            written.append(P._render(rig, path, engine="EEVEE"))
            print(f"[junction_signs] shot -> {path}")
            if world is not None:
                rig.objects.remove(sun)
                bpy.data.objects.remove(sun, do_unlink=True)
                _w3, sun = P._make_world(rig, **P.NOON)
            return path

        I = M.Identity(4)
        # --- close-ups ---------------------------------------------------------------------------------------------------
        th_na = trailhead(I, "na", "blue", 12, "Upper Ridge")
        shot("trailhead_na_close", th_na + caption(CAP), (0.0, 0.0, 2.3), (0.3, -1.0, 0.08), 3.0, (1100, 1300))
        shot("trailhead_back", trailhead(I, "na", "blue", 12, "Upper Ridge"), (0.0, 0.0, 2.3), (-0.4, 1.0, 0.1), 3.0, (1100, 1300))
        th_eu = trailhead(I, "eu", "red", 128, "Falcon Plunge")
        shot("trailhead_eu_close", th_eu + caption(CAP), (0.0, 0.0, 2.3), (0.3, -1.0, 0.08), 3.0, (1100, 1300))
        shot("trailhead_no_we", trailhead(I, "na", "black", 7), (0.0, 0.0, 2.1), (0.3, -1.0, 0.08), 3.0, (1100, 1300))
        shot("trailhead_no_we_11", trailhead(I, "na", "double", 11), (0.0, 0.0, 2.1), (0.3, -1.0, 0.08), 3.0, (1100, 1300))
        shot("trailhead_hardware", th_na, (0.0, 0.0, 2.4), (0.6, -1.0, 0.5), 1.5, (1100, 900))
        ths = []
        for j, (sch, col, n) in enumerate((("na", "green", 1), ("na", "blue", 11), ("na", "black", 45), ("na", "double", 7),
                                            ("eu", "red", 128), ("eu", "route", 3))):
            ths += trailhead(T((j - 2.5) * 1.45, 0, 0), sch, col, n)
        shot("trailhead_plates", ths, (0.0, 0.0, 2.4), (0.05, -1.0, 0.05), 6.5, (2000, 700))
        for w, eu in ((12, False), (20, True), (30, False)):
            r = rope(I, w, eu)
            shot(f"rope{w}_{'eu' if eu else 'na'}", r + context("person", T(-1.5, -0.8, 0.0)), (0.0, 0.0, 0.8), (0.15, -1.0, 0.18),
                 0.62 * w + 2.0, (1800, 700))
        shot("rope_plate_close", rope(I, 12, False), (0.0, 0.0, 0.85), (0.35, -1.0, 0.15), 2.0, (1200, 900))
        # fix check N1 / N2: the hero close-ups face the sun (the subject turned 45 deg toward the sun's azimuth, sun at 35 deg),
        # so the face colors read as painted; shaded faces stay in the slope and game shots
        SUNLIT = dict(elevation_deg=35.0, sun_energy=4.0)
        R45 = Rz(45.0)

        def turn(v):
            return tuple(R45.to_3x3() @ V(v))

        shot("rope_plate_eu_close", rope(R45, 12, True), (0.0, 0.0, 0.75), turn((0.35, -1.0, 0.15)), 1.8, (1200, 900), world=SUNLIT)
        shot("rope_pole_detail", rope(I, 12, False), (6.0, 0.0, 0.7), (0.5, -1.0, 0.3), 1.8, (900, 1000))
        trio = [inst("SkiSlowBanner", None, T(-2.2, 0, 0)), inst("SkiMergeSign", None, T(0.0, 0, 0)),
                inst("SkiCautionCross", None, T(2.2, 0, 0))] + context("person", T(3.6, -0.3, 0.0))
        trio_sun = [inst("SkiSlowBanner", None, R45 @ T(-2.2, 0, 0)), inst("SkiMergeSign", None, R45 @ T(0.0, 0, 0)),
                    inst("SkiCautionCross", None, R45 @ T(2.2, 0, 0))] + context("person", R45 @ T(3.6, -0.3, 0.0))
        shot("slow_merge_caution", trio_sun, turn((0.6, 0.0, 1.2)), turn((0.25, -1.0, 0.12)), 6.5, (1800, 1000), world=SUNLIT)
        shot("slow_merge_caution_back", trio, (0.6, 0.0, 1.2), (-0.25, 1.0, 0.12), 6.5, (1800, 1000))
        discs = []
        for j, (row, n) in enumerate((("Green", 1), ("Blue", 11), ("Red", 128), ("Black", 45), ("Route", 3))):
            discs += disc(T((j - 2) * 0.75, 0, 0), row, n)
        shot("eu_discs_t4", discs, (0.0, 0.0, 1.95), (0.1, -1.0, 0.06), 3.4, (1800, 800))
        shot("eu_disc_t4_close", disc(I, "Red", 128), (0.0, 0.0, 2.0), (0.35, -1.0, 0.1), 0.9, (900, 900))
        shot("eu_disc_t4_close_11", disc(I, "Blue", 11), (0.0, 0.0, 2.0), (0.2, -1.0, 0.1), 0.9, (900, 900))
        g = [inst("SkiSignGantry18", None, I)] + stack(I, G_LODGE)
        shot("gantry_lodge_sash_na", g + caption(CAP), (0.0, 0.0, 3.1), (0.4, -1.0, 0.05), 5.2, (1200, 1400))
        ge = [inst("SkiSignGantry18", None, I)] + stack(I, G_EU)
        shot("gantry_lodge_sash_eu", ge + caption(CAP), (0.0, 0.0, 3.1), (0.4, -1.0, 0.05), 5.2, (1200, 1400))
        gv = [inst("SkiSignGantry18", None, I)] + stack(I, G_LODGE, names=False)
        shot("gantry_no_we", gv, (0.0, 0.0, 3.1), (0.4, -1.0, 0.05), 5.2, (1200, 1400))
        shot("sash_detail", gv, (0.0, 0.0, HOOK_Z - 2 * PITCH + blade_zc()), (0.5, -1.0, 0.25), 1.9, (1300, 800))
        sash20 = [inst("SkiSignBlade20L", "Trail", T(0, 0, 2.0)), inst("SkiSignSashClosed20", None, T(0, -SASH_Z, 2.0))]
        shot("sash20_detail", sash20, (0.0, 0.0, 2.0 + blade_zc()), (0.25, -1.0, 0.1), 2.4, (1500, 700))
        lodge_rows = []
        for j, (row, side, sym) in enumerate((("Lift", "L", "lift"), ("Lodge", "L", "lodge"), ("Trail", "R", "blue"),
                                              ("Lodge", "C", "lodge"))):
            lodge_rows += blade(T(0, 0, 2.4 - j * PITCH), row, side, sym, None, names=False)
        shot("lodge_row_colors", lodge_rows, (0.0, 0.0, 2.4 - 1.5 * PITCH + blade_zc()), (0.25, -1.0, 0.1), 2.6, (1300, 1000))
        shot("lodge_plate_close", [inst("SkiSignPlateLodge", None, T(0, 0, 2.0))], (0.0, 0.0, 2.0), (0.15, -1.0, 0.05), 0.75,
             (900, 900))
        ad = [inst("SkiSignAnchorDirection", None, I)]
        ad2 = ad + stack(I, G_ROWS[:1] + G_ROWS[2:])
        shot("anchor_direction_rows", ad2 + caption(CAP), (0.0, 0.0, 2.8), (0.4, -1.0, 0.05), 5.0, (1100, 1300))
        # --- lineup and scale --------------------------------------------------------------------------------------------
        line, x = [], 0.0
        for item, wdt in ((lambda m: trailhead(m, "na", "blue", 12, "Upper Ridge"), 1.4), (lambda m: trailhead(m, "eu", "red", 1), 1.4),
                          (lambda m: [inst("SkiSlowBanner", None, m)], 1.6), (lambda m: [inst("SkiMergeSign", None, m)], 1.2),
                          (lambda m: [inst("SkiCautionCross", None, m)], 1.4), (lambda m: rope(m, 12, False), 12.6),
                          (lambda m: [inst("SkiSignAnchorBoard", None, m)], 1.9),
                          (lambda m: [inst("SkiSignAnchorDirection", None, m)] + stack(m, G_ROWS[:1] + G_ROWS[2:3], names=False), 2.4)):
            x += wdt / 2.0
            line += item(T(x, 0, 0))
            x += wdt / 2.0 + 0.4
        line.append(inst("SkiClosedPlateEu", None, T(x + 0.4, 0, 0.0)))
        x += 1.2
        line += context("person", T(x + 0.3, -0.3, 0.0))
        x += 0.8
        shot("lineup", line, (x / 2.0, 0.0, 1.7), (0.1, -1.0, 0.1), 0.62 * x + 1.5, (2600, 900))
        sg = trailhead(T(0, 0, 0), "na", "blue", 12) + context("person", T(0.9, -0.5, 0.0) @ Rz(-12.0)) \
            + [inst("SkiTrailSignCircle", None, T(-1.4, 0.3, 0.0)), inst("SkiSlowBanner", None, T(2.4, 0.4, 0.0))] \
            + context("signpost", T(-3.0, 1.2, 0.0) @ Rz(-20.0))
        shot("scale", sg, (0.0, 0.0, 1.6), (0.2, -1.0, 0.08), 7.0, (1600, 1000))
        # --- slopes: the ground tilted 10 / 20 / 30 deg across the signs (x) and along the fall line (uphill = -Y, the readers);
        # every sign stands as the code stands it: origin on the ground at its own x / y, upright, the rope set rolled to the
        # cross slope (its plate with the same roll: the T355b fix of open call 4) ------------------------------------------
        for deg in (10, 20, 30):
            t = math.tan(math.radians(deg))
            for mode in ("cross", "fall"):
                h = (lambda x_, y_: x_ * t) if mode == "cross" else (lambda x_, y_: -y_ * t)
                ground.rotation_euler = (-math.radians(deg), 0.0, 0.0) if mode == "fall" else (0.0, -math.radians(deg), 0.0)
                items = []
                for xi, fn in ((-6.6, lambda m: trailhead(m, "na", "blue", 12, "Upper Ridge")),
                               (-4.4, lambda m: [inst("SkiMergeSign", None, m)]),
                               (-2.4, lambda m: [inst("SkiSlowBanner", None, m)]),
                               (-0.4, lambda m: [inst("SkiCautionCross", None, m)])):
                    items += fn(T(xi, 0.0, h(xi, 0.0)))
                    if xi in (-2.4, -0.4):     # the ground clearance of the sunk feet, measured on the placed mesh (+ = lifted)
                        ob = items[-1]
                        zl = min(v.co.z for v in ob.data.vertices)          # the panel or pole bottoms (local)
                        low = [ob.matrix_world @ v.co for v in ob.data.vertices if v.co.z <= zl + 0.01]
                        gap = max((w.z - h(w.x, w.y)) for w in low)            # the worst bottom corner vs the slope
                        print(f"[junction_signs] slope {mode} {deg} deg: {ob.data.name} worst bottom corner vs ground {gap:+.3f} m "
                              f"({'buried' if gap < 0 else 'LIFTED'})")
                xr = 7.0
                roll = Ry(-deg) if mode == "cross" else I
                items += rope(T(xr, 0.0, h(xr, 0.0)) @ roll, 12, False)
                items += context("person", T(1.4, -0.6, h(1.4, -0.6)))
                view = (0.25, -1.0, 0.22) if mode == "cross" else (1.0, -0.45, 0.35)
                shot(f"slope_{mode}_{deg}deg", items, (0.6, 0.0, h(0.6, 0.0) + 0.9), view, 15.0, (2000, 900))
                feet = (0.55, -1.0, 0.5) if mode == "cross" else (1.0, -0.45, 0.35)
                shot(f"slope_{mode}_{deg}deg_feet", items, (-1.4, 0.0, h(-1.4, 0.0) + 0.3), feet, 4.2, (1400, 800))
        ground.rotation_euler = (0.0, 0.0, 0.0)
        # --- game distances: a trail top with the A2 set (vanilla look: no WE); the v1 scene's positions, plus an EU rope ----
        scene = trailhead(T(-6.0, 0.0, 0.0), "na", "blue", 12) + rope(T(1.0, 5.0, 0.0), 20, False)
        scene += [inst("SkiSlowBanner", None, T(8.0, -3.0, 0.0)), inst("SkiMergeSign", None, T(12.5, 2.0, 0.0) @ Rz(-10.0)),
                  inst("SkiCautionCross", None, T(-12.0, 5.0, 0.0))]
        scene += [inst("SkiSignGantry18", None, T(4.0, 15.0, 0.0))] + stack(T(4.0, 15.0, 0.0), G_LODGE, names=False)
        scene += disc(T(-2.5, -6.0, 0.0), "Red", 12) + disc(T(16.0, 9.0, 0.0), "Blue", 7)
        scene += trailhead(T(-10.0, 12.0, 0.0), "eu", "red", 12) + context("person", T(-4.4, -1.0, 0.0))
        scene += rope(T(-3.0, 22.0, 0.0), 12, True)
        for dd in (15, 30, 60, 120):
            shot(f"game_{dd}m", scene, (2.0, 3.0, 1.2), (0.35, -1.0, 0.85), float(dd), (1920, 1080))
        for dd in (30, 60):
            shot(f"game_upslope_{dd}m", scene, (2.0, 3.0, 1.2), (0.35, 1.0, 0.85), float(dd), (1920, 1080))
        shot("game_30m_dusk", scene, (2.0, 3.0, 1.2), (0.35, -1.0, 0.85), 30.0, (1920, 1080), world=P.DUSK)
        # --- before / after pairs (v1 = 83ff99e6) for each HIGH at 15 / 30 / 60 m: same scene, same camera -------------------
        if before:
            person = lambda: context("person", T(1.4, -0.4, 0.0))
            # fix check: one fixed crop per sheet (CROP = the kept fraction of a 2560 x 1440 frame, centered on the target), so the
            # subject fills the cell at its true pixel size on a 1440p screen; same crop at 15 / 30 / 60 m
            PAIR_RES = (2560, 1440)
            CROP = {"H1_trailhead": 0.30, "H2_eu_closed": 0.40, "H3_lodge": 0.36, "H4_digit_one": 0.20}
            pairs = {
                "H1_trailhead": (lambda: trailhead_v1(I, "blue", 11) + person(), lambda: trailhead(I, "na", "blue", 11) + person(),
                                 (0.4, 0.0, 1.6)),
                "H2_eu_closed": (lambda: rope(I, 12, True, v1=True) + person(), lambda: rope(I, 12, True) + person(), (0.0, 0.0, 0.8)),
                "H3_lodge": (lambda: stack(I, [("Lift", "L", "lift", None, False), ("Lodge", "L", "lodge_v1", None, False)], names=False,
                                           v1=True) + [inst("SkiSignGantry18", None, I)] + person(),
                             lambda: stack(I, [("Lift", "L", "lift", None, False), ("Lodge", "L", "lodge", None, False)], names=False)
                             + [inst("SkiSignGantry18", None, I)] + person(), (0.3, 0.0, 2.2)),
                "H4_digit_one": (lambda: disc(T(-0.7, 0, 0), "Blue", 11, v1=True) + disc(T(0.0, 0, 0), "Red", 1, v1=True)
                                 + disc(T(0.7, 0, 0), "Green", 12, v1=True) + person(),
                                 lambda: disc(T(-0.7, 0, 0), "Blue", 11) + disc(T(0.0, 0, 0), "Red", 1) + disc(T(0.7, 0, 0), "Green", 12)
                                 + person(), (0.3, 0.0, 1.6)),
            }

            def crop(path, cf):
                img = P._load_rgba(path)
                h_, w_ = img.shape[:2]
                ch, cw = int(round(h_ * cf)), int(round(w_ * cf))
                y0, x0 = (h_ - ch) // 2, (w_ - cw) // 2
                img = img[y0:y0 + ch, x0:x0 + cw]
                P._write_rgba(path, img)
                return img
            for key, (mk_before, mk_after, tgt) in pairs.items():
                gb_, ga_ = mk_before(), mk_after()
                rows_ = []
                cf = CROP[key]
                for dd in (15, 30, 60):
                    pb = shot(f"pair_{key}_{dd}m_before", gb_ + caption(f"BEFORE v1 - {dd} m", 0), tgt, (0.3, -1.0, 0.45), float(dd),
                              PAIR_RES, cf=cf)
                    pa = shot(f"pair_{key}_{dd}m_after", ga_ + caption(f"AFTER fix round - {dd} m", 0), tgt, (0.3, -1.0, 0.45), float(dd),
                              PAIR_RES, cf=cf)
                    rows_.append(P._hstack([crop(pb, cf), crop(pa, cf)], pad=8))
                gap = np.full((8, rows_[0].shape[1], 4), (0.5, 0.5, 0.5, 1.0), np.float32)
                sheet = np.concatenate([x for r in reversed(rows_) for x in (r, gap)][:-1], axis=0)   # bottom-up rows: 15 m on top
                path = os.path.join(out_dir, f"A2Art{A2_LETTER}_pair_{key}.png")
                P._write_rgba(path, sheet)
                written.append(path)
                print(f"[junction_signs] pair sheet -> {path}")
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
    ap.add_argument("--only", nargs="*", default=None, help="mesh prefab names (default: the whole set)")
    ap.add_argument("--variants", action="store_true", help="also build the preview-only variants (none in round B)")
    ap.add_argument("--preview", default=None, help="per-asset preview folder (pbr x 5 views, density)")
    ap.add_argument("--shots", default=None, help="folder for T324Art<LETTER>_* close-ups, lineup, junction and game-distance shots")
    ap.add_argument("--we", default=None, help="folder for the Write Everywhere layouts (K45_WE/layouts/*.wedefault.xml)")
    ap.add_argument("--context", default=None, help="local folder with vanilla scale references (OBJ; never committed)")
    ap.add_argument("--samples", type=int, default=None)
    ap.add_argument("--a2-shots", default=None, help="T355 A2: folder for the A2Art<letter>_* scene shots (needs the A2 junction set "
                                                     "and A2_SHOT_NEEDS in --only; builds the trail meshes and digit tiles itself)")
    ap.add_argument("--a2-before", default=None, help="with --a2-shots: a v1 folder (index.json + v1.blend + maps) for the before / after "
                                                       "pairs at 15 / 30 / 60 m (scratch only)")
    ap.add_argument("--board-face", dest="board_face", default="dark", choices=("dark", "light"),
                    help="r147 (previews): light = the lift boards' face white with charcoal print (and the WE board ink "
                         "charcoal); dark = the shipped boards byte for byte")
    return ap.parse_args(argv)


def main(argv=None):
    global BOARD_LIGHT
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parse_args(argv)
    BOARD_LIGHT = args.board_face == "light"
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
        shots(built, args.shots, samples=args.samples, ctx_dir=args.context, work_dir=args.out)
    if args.a2_shots:
        shots_a2(built, args.a2_shots, samples=args.samples, ctx_dir=args.context, work_dir=args.out, before=args.a2_before)
    if args.out:
        with open(os.path.join(os.path.abspath(args.out), f"junction-signs-{LETTER}.summary.json"), "w", encoding="utf-8") as fh:
            json.dump({"summary": summary, "code_contract": {n: code_contract(n) for n in names},
                       "blade_objects": {o: list(v) for o, v in blade_objects().items()}}, fh, indent=1)
    print("[junction_signs] SUMMARY " + json.dumps(summary))


if __name__ == "__main__":
    main()
