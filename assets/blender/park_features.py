"""
park_features.py - the 1.1 T355 terrain park features (art round A1, generation A). Nine features that the park system
(T355c ParkFeatureSystem) stands as never-saved props along a park trail's spine, plus the entrance gate in three letters.
Object prefab names are the code's; the mesh assets carry the generation letter. Design: docs/research/1.1/T355-DESIGN.md
sections 2.2 (placement, pitch, skirt), 2.5 (features, sizes, caps) and the A1 row of section 7.

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python park_features.py -- \
        --out <scratch dir> --export [--only SkiParkKickerS ...] [--views <dir>] [--shots <dir>] [--context <dir>] \
        [--manifest <file>]

THE SET (Blender meters: x lateral, z up. Every prefab's +Z (Blender -Y) points UPHILL, the T7 / T324 sign rule)
    SkiParkKickerS / M / L   Snow jumps as one shaped snow piece: a circular takeoff with a rounded crest, a short drop behind
        the lip, a flat table, a rounded knuckle, a landing that fans out 14 % and a bottom transition. 18 / 30 / 45 m long,
        lips 1.0 / 1.8 / 2.8 m. Each section: a riding top, a rolled shoulder, a 40 deg cat-pushed wall and a toe apron that
        feathers out to grade; both ends round in plan. The width is the true footprint (the manifest), not a fixed lane. A
        blue dye line across the lip and the knuckle, two orange lip stakes leaning out (recolor slot 2).
    SkiParkRailFlat   Flat-down rail (10 m, rail top 0.80 m): a snow on-ramp, a 100 mm round rail on a box-section spine with
        a gusset at the kink, three legs (slot 1 paint with a bare grind strip on top), a low rounded snow pad under it.
    SkiParkRailKink   Down-flat-down rail (12 m, rail start 0.90 m), the same parts, two gussets, four legs.
    SkiParkBox / SkiParkBoxWide   Flat box 1.0 / 2.0 m wide, 5.6 m long, 0.60 / 0.50 m high: a worn gray-blue plastic top in
        three sheets framed by galvanized coping, slot 1 uprights, side panels in a color row (slot 2), a snow on-ramp flush
        with the top, a low rounded pad.
    SkiParkPipe   Halfpipe, 22 ft (6.7 m) walls on a 6.0 m flat: a 6.4 m transition and 0.3 m of vert (18.8 m lip to lip, the
        superpipe proportion), a 1.5 m deck with a blue dye line on each lip, a rolled shoulder, outer berms at 50 degrees and
        a toe apron. No floor: the pipe floor is the trail's own snow (a floor mesh at grade would z-fight the terrain, and the
        1.0 m fit tolerance would push terrain through it). The walls lose height over 15 m at each end and the hips round in
        plan; the berm toe line stays straight. 120 m long.
    SkiParkGateS / M / L   Entrance gate: two log posts, a log beam, an orange 16-sided oval plate with the size letter (both
        faces), a charcoal rules board on the right post. The T324 gantry timber and charcoal (one family with the junction
        signs).

PLACEMENT MODEL (the code contract in every manifest, game frame = (-x, z, -y) of Blender)
    Features: origin = the takeoff start on the feature lane (spine, lateral 0), at grade. The feature runs DOWNHILL from the
    origin: footprint prefab z in [-L, 0], x in [-W/2, W/2] with W the true width at grade (manifest footprint_m; the
    T355c rule: minimum trail width = W + 2 x 1.5 m; minimum spine grade per feature in grade_pct). The code turns prefab +Z uphill (as the signs) and pitches the
    prop to the least-squares line of 5 terrain samples along the footprint (design 2.2). Every snow-built edge at grade
    carries a skirt 0.5 m down and 0.4 m out (the pipe 1.5 m down) to hide the terrain residue. The gate: origin = grade at the
    gate center, readable side (plate, board) = prefab +Z, uphill; posts sink 0.75 m (the gantry rule).

TEXTURES (three shared sets; the family-folder rule: owner and sharers under one letter folder)
    snow sheet 1024 (owner SkiParkKickerSA; sharers KickerM, KickerL, Pipe): a PERIODIC snow swatch (5.12 x 4.48 m at 100 px/m,
    laid out twice in each axis) with groomer corduroy at a 7 cm pitch along u (the fall line), the blue dye band (periodic
    along), the stake strip, the pipe's softer dye strip. Every snow face maps by its world
    parameter modulo the period into the doubled swatch, so neighboring faces continue the texture without a seam and a 45 m
    kicker gets 100 px/m with no unique texels (the vanilla overlap practice). Face extents stay under one period (the
    builders split faces to hold it).
    hardware sheet 1024 (owner SkiParkRailFlatA; sharers RailKink, Box, BoxWide): the same snow swatch at a 2.56 m period, the
    rail tube strip (slot 1 paint, bare grind strip on top), slot 1 paint, scuffed galvanized steel, the plastic top with
    two cross seams, the slot 2 side panel with slot 1 uprights.
    gate set 1024 (owner SkiParkGateSA; sharers GateM, GateL): the T7 / T324 island packer. Every gate packs the S, M and L
    plate faces into their own cells (identical UVs in all three) and keeps only its own letter's faces.

COLOR (ControlMask R = slot 1 structural dark paint, G = slot 2 safety orange: PIPELINE 0)
    slot 1: rails, legs, box frame (default the T7 SLOT1 charcoal). slot 2: lip stakes, gate plate (default park orange = the
    T7 NA pole orange, the same orange the design gives the park's edge poles), box side panels (color rows by seed: Orange,
    Blue, Green, Red, the hub tokens). Snow, dye, plastic, bare steel, timber: painted, never tinted.

LODs: the LOD policy (tools/lod-policy.json, cs2_asset.finish_with_lods) asks a chain of the kickers L / M (484 / 404 tris) and
the pipe (1,852); --lods v1 builds it, decimated from the finished mesh (PIPE_LOD_RATIOS for the pipe).
Off (default) = the shipped single-LOD output byte for byte.
Deterministic: explicit vertices, fixed UV layouts, numpy maps from fixed seeds. No top-level side effects.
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
import cs2_asset            # noqa: E402
import cs2_validate         # noqa: E402
import trail_signs as TS    # noqa: E402  (T7 island / packer / paint toolkit and palette)
import junction_signs as JS  # noqa: E402  (T324 log posts, timber paint)

V = mathutils.Vector
M = mathutils.Matrix

LETTER = "A"
SEED = 20261206
LODS_V1 = False                     # --lods v1 (cs2_asset.finish_with_lods)
SNOW_PPM = 100.0
SKIRT_OUT, SKIRT_DOWN = 0.40, 0.50
PIPE_SKIRT_OUT, PIPE_SKIRT_DOWN = 0.60, 1.50
SIDE_DEG = 40.0                     # cat-pushed snow walls (pushed snow does not hold steeper over meters)
SHOULDER = (0.35, 0.18)             # the rolled shoulder at the top of a wall (out, down) m, scaled down on low bodies
APRON_H = 0.12                      # the toe apron starts this high at the wall foot and feathers out to grade (< 10 deg)
END_ROUND = 0.6                     # pipe hips: the half-width at each end, as a share of the full width
PLAN_K0 = 0.45                      # snow bodies: the plan scale at each end (top and apron round together)
PLAN_ROW = 0.3                      # the extra plan row sits here in the end-rounding length (the curve turns fastest)
PAD_END = 1.2                       # rail / box pads: the end-rounding length (m)
SHADE_DEG = 50.0                    # tube facets (45) and rounded snow edges smooth; lips, box edges, berm tops sharp
WALL_CLEAR_M = 1.5                  # design 2.2: a feature stands with 1.5 m to each trail wall

# --------------------------------------------------------------------------------------
# Palette (sRGB, metal, smoothness)
# --------------------------------------------------------------------------------------

SNOW_RGB = (0.86, 0.88, 0.92)       # groomed snow under the preview sun: a hair under the vanilla snow overlay (cs2_weather)
SNOW_SMOOTH = 0.30
CORD_PITCH, CORD_AMP = 0.07, 0.0018  # groomer corduroy: ridge pitch, half-height (m); soft: no contour lines on walls
DYE_RGB = (0.13, 0.33, 0.84)        # park dye blue (sprayed, mixed into the snow)
PARK_ORANGE = TS.NA_POLE_ROW[1]     # (1.00, 0.42, 0.15): stakes, gate plate, the park's edge poles (design 2.2)
GALV, CHARCOAL, SHEETING, TINT_BASE, REFLECT = TS.GALV, TS.CHARCOAL, TS.SHEETING, TS.TINT_BASE, TS.REFLECT
PAINT_BASE = ((cs2_asset.RECOLOR_ALBEDO,) * 3, 0.0, 0.40)    # under slot 1: the picker tint multiplies
GRIND = ((0.66, 0.67, 0.68), 1.0, 0.62)                      # bare steel where boards and skis slide
PLASTIC_TOP = ((0.17, 0.19, 0.22), 0.0, 0.42)               # dark blue-gray HDPE box top (worn, not new black)
STRAP = ((0.45, 0.45, 0.46), 0.6, 0.35)                      # dull galvanized strap: reads as steel against any sky
PLATE_SHEETING = ((0.88, 0.87, 0.82), 0.0, 0.20)   # gate plate border and edge: warm matte white, no sky mirror
INK = (0.04, 0.04, 0.045)
SLOT1_DEFAULT = TS.SLOT1_DEFAULT
HUB = TS.HUB_SRGB
PANEL_ROWS = (("Orange", PARK_ORANGE), ("Blue", HUB["blue"]), ("Green", HUB["green"]), ("Red", HUB["red"]))
ORANGE_ROWS = (("ParkOrange", PARK_ORANGE),)

# --------------------------------------------------------------------------------------
# The features (design table 2.5). Meters. Profiles are (y along the travel, height) stations.
# --------------------------------------------------------------------------------------

KICKERS = {
    # L, lip H, takeoff angle, the lip's back drop, table, knuckle / bottom radii; wt = riding half-width at the takeoff
    # (the landing fans out 14 % wider), apron = the toe apron, tk = takeoff rows, grade = the minimum trail grade (%)
    "S": dict(L=18.0, H=1.0, theta=27.0, drop=0.20, table=3.5, rk=3.0, rt=6.0, wt=1.5, apron=1.0, tk=3, grade=8, cap=300),
    "M": dict(L=30.0, H=1.8, theta=30.0, drop=0.35, table=7.0, rk=4.5, rt=9.0, wt=2.0, apron=1.2, tk=5, grade=14, cap=420),
    "L": dict(L=45.0, H=2.8, theta=33.0, drop=0.50, table=11.0, rk=6.0, rt=12.0, wt=2.6, apron=1.5, tk=6, grade=20, cap=500),
}
LAND_FAN = 0.14                     # the landing is 14 % wider than the takeoff
LIP_ROUND = 0.15                    # the lip edge: a chamfer this far each side of the crest (not knife-edged)
LIP_BACK_DEG = 22.0                 # the lip's back side
DYE_W = 0.40                        # dye band along the travel (knuckle); the lip band runs 0.28 m up to the crest + the round
STAKE = dict(a=0.07, up=1.0, sink=0.20, back=0.25, inset=0.20, lean_deg=6.0)
GRADE_MAX = 45                      # design 2.2: 8 - 45 % spine grade; the minimum is per size

RAILS = {
    # snow: ramp top (y, z), pad height, rail polyline (y, z of the rail top), legs y, total L
    "Flat": dict(L=10.0, ramp=(2.4, 0.55), pad=0.20, rail=((2.2, 0.80), (5.6, 0.80), (8.0, 0.32)),
                 legs=(2.6, 5.6, 7.8), cap=220, run_in_row=True),
    "Kink": dict(L=12.0, ramp=(2.6, 0.65), pad=0.20, rail=((2.4, 0.90), (4.4, 0.55), (7.4, 0.55), (9.8, 0.30)),
                 legs=(2.8, 4.4, 7.4, 9.6), cap=260),
}
RAIL_R, RAIL_N = 0.05, 8
SPINE = (0.07, 0.09)                # box-section spine under the tube: width, depth below the tube (m); ~180 mm overall
GUSSET = (0.25, 0.08)               # kink gusset plate: reach along the spine, drop below it (m)
LEG_A = 0.07
PAD_WT, PAD_APRON, PAD_APRON_H = 0.75, 0.6, 0.06       # rail / box snow pads: riding half-width (rails), toe apron

BOXES = {
    "Box": dict(L=8.0, bw=1.0, bh=0.60, cap=160),
    "BoxWide": dict(L=8.0, bw=2.0, bh=0.50, cap=160),
}
BOX_Y0, BOX_LEN, BOX_PAD = 1.8, 5.6, 0.12
BOX_BAND = 0.06                     # galvanized coping: the side band and the top edge strips (an angle profile)
BOX_UPRIGHTS = (0.03, 1.40, 2.80, 4.20, 5.57)

PIPE = dict(L=120.0, half_flat=3.0, R=6.4, vert=0.3, dye=0.35, deck=1.5, bevel=(0.25, 0.15), berm_deg=50.0, berm_segs=2,
            arc_segs=6, apron_in=1.0, toe_apron=1.0, row=5.0, end_row=3.0, end_round=0.55, cap=2000)
PIPE_TAPER = ((0.0, 0.05), (6.0, 0.45), (12.0, 0.90), (15.0, 1.0), (105.0, 1.0), (108.0, 0.90), (114.0, 0.45),
              (120.0, 0.05))
# --lods v1: the pipe's LOD2 stops at 26 % of LOD0, under the 500 cap. A rebuild with fewer rows does not work: one face
# cannot span more than one UV period (5.12 m along, 4.48 m across). LOD2 drops the dye lines (undye).
PIPE_LOD_RATIOS = (0.45, 0.26)


def undye(lod):
    """The pipe's LOD2 without its dye lines: each UV corner in the pipe_dye strip moves to one snow texel. At 20-26 % the
    collapse merges dye, lip and end-cap vertices where the end taper squeezes the lip to a few cm; a triangle that then spans
    the dye strip and the snow drew a blue streak. The 0.35 m line is 0.1 px at the LOD2 switch (1,192 m)."""
    A = SHEETS["snow"]["A"]
    x0, y0, w, h = region("snow", "pipe_dye")
    sx, sy, sw, sh = region("snow", "snow")
    to = ((sx + sw / 2.0) / A, (sy + sh / 2.0) / A)
    moved = 0
    for d in lod.data.uv_layers[0].data:
        u, v = d.uv[0] * A, d.uv[1] * A
        if x0 - 1.0 <= u <= x0 + w + 1.0 and y0 - 1.0 <= v <= y0 + h + 1.0:
            d.uv = to
            moved += 1
    print(f"[park_features] {lod.name}: {moved} dye UV corners moved to snow")
PIPE_GRADE = (25, 40)               # design 2.2: the pipe's spine grade range (%)

GATE = dict(px=1.07, r=0.13, sink=0.75, beam_z=3.10, beam_r=0.12, over=0.25, plate_a=0.475, plate_b=0.33,
            plate_zc=2.59, plate_t=0.02, plate_n=16, plate_rim=0.028, strap_dx=0.26, letter_cap=0.40, stroke_m=0.0045,
            board_w=0.70, board_h=0.90, board_zc=1.55, board_t=0.03, cap=250)
GATE_TEX = 1024                     # one shared set: the S / M / L plate faces sit in their own cells
GATE_OWNER = "SkiParkGateS"
RULES = ("TERRAIN PARK", "Inspect each feature first", "Know your limits", "One rider at a time",
         "Clear the landing quickly", "Respect every closure")

ASSETS = {
    "SkiParkKickerS": dict(kind="kicker", size="S", sheet="snow"),
    "SkiParkKickerM": dict(kind="kicker", size="M", sheet="snow"),
    "SkiParkKickerL": dict(kind="kicker", size="L", sheet="snow"),
    "SkiParkPipe": dict(kind="pipe", sheet="snow"),
    "SkiParkRailFlat": dict(kind="rail", size="Flat", sheet="hw"),
    "SkiParkRailKink": dict(kind="rail", size="Kink", sheet="hw"),
    "SkiParkBox": dict(kind="box", size="Box", sheet="hw"),
    "SkiParkBoxWide": dict(kind="box", size="BoxWide", sheet="hw"),
    "SkiParkGateS": dict(kind="gate", letter="S"),
    "SkiParkGateM": dict(kind="gate", letter="M"),
    "SkiParkGateL": dict(kind="gate", letter="L"),
}


def mesh_name(prefab):
    return prefab + LETTER


def cap_of(prefab):
    spec = ASSETS[prefab]
    k = spec["kind"]
    if k == "kicker":
        return KICKERS[spec["size"]]["cap"]
    if k == "rail":
        return RAILS[spec["size"]]["cap"]
    if k == "box":
        return BOXES[spec["size"]]["cap"]
    if k == "pipe":
        return PIPE["cap"]
    return GATE["cap"]


# --------------------------------------------------------------------------------------
# The two shared sheets: fixed layouts (px, array row = UV v)
# --------------------------------------------------------------------------------------

SHEETS = {
    # snow: the periodic swatch twice in each axis (u = along the travel, v = across / up the slant); corduroy runs along u
    "snow": dict(owner="SkiParkKickerS", A=1024, regions={
        "snow": (0, 0, 1024, 896), "dye": (0, 904, 1024, 72), "stake": (8, 982, 248, 36), "pipe_dye": (264, 982, 752, 36)},
        period=(512, 448), dye_pad=8),
    "hw": dict(owner="SkiParkRailFlat", A=1024, regions={
        "snow": (0, 0, 512, 512), "tube": (528, 0, 496, 248), "paint": (528, 264, 240, 240), "galv": (784, 264, 240, 240),
        "plastic": (0, 528, 1024, 112), "panel": (0, 656, 1024, 112), "spare": (0, 784, 1024, 240)},
        period=(256, 256)),
}


def sheet_of(prefab):
    return ASSETS[prefab].get("sheet")


def owner_mesh(sheet):
    return mesh_name(SHEETS[sheet]["owner"])


def _area2(uv):
    a = 0.0
    for i in range(len(uv)):
        x0, y0 = uv[i]
        x1, y1 = uv[(i + 1) % len(uv)]
        a += x0 * y1 - x1 * y0
    return 0.5 * a


class Periodic:
    """World (s, q) meters -> px in a doubled periodic region: each face snaps its own cell base, so a face whose extent is
    under one period lands inside the region and continues its neighbors' texture."""

    def __init__(self, sheet, region="snow"):
        sh = SHEETS[sheet]
        self.x0, self.y0, self.w, self.h = sh["regions"][region]
        self.Tu, self.Tv = sh["period"][0] / SNOW_PPM, sh["period"][1] / SNOW_PPM

    def __call__(self, sq, mirror):
        s = [(-a if mirror else a) for a, _b in sq]
        q = [b for _a, b in sq]
        sb = math.floor(min(s) / self.Tu + 1e-6) * self.Tu
        qb = math.floor(min(q) / self.Tv + 1e-6) * self.Tv
        uv = [(self.x0 + (a - sb) * SNOW_PPM, self.y0 + (b - qb) * SNOW_PPM) for a, b in zip(s, q)]
        if max(u for u, _v in uv) > self.x0 + self.w + 1e-4 or max(v for _u, v in uv) > self.y0 + self.h + 1e-4:
            raise RuntimeError(f"periodic face over one period: s {min(s):.2f}..{max(s):.2f} q {min(q):.2f}..{max(q):.2f}")
        return uv


class Dye:
    """The dye band: periodic along (s), band-local q (0 .. band width) across."""

    def __init__(self, sheet):
        sh = SHEETS[sheet]
        self.x0, self.y0, self.w, self.h = sh["regions"]["dye"]
        self.pad = sh["dye_pad"]
        self.Tu = sh["period"][0] / SNOW_PPM

    def __call__(self, sq, mirror):
        s = [(-a if mirror else a) for a, _b in sq]
        sb = math.floor(min(s) / self.Tu + 1e-6) * self.Tu
        uv = [(self.x0 + (a - sb) * SNOW_PPM, self.y0 + self.pad + b * SNOW_PPM) for a, (_s, b) in zip(s, sq)]
        if max(u for u, _v in uv) > self.x0 + self.w + 1e-4 or max(v for _u, v in uv) > self.y0 + self.h - self.pad + 1e-4:
            raise RuntimeError(f"dye face over its band: s {min(s):.2f}..{max(s):.2f} q {[round(b, 3) for _a, b in sq]}")
        return uv


class Stretch:
    """(s, q) ranges -> a region (inset by pad). keep_aspect: one scale for both axes (fits the larger)."""

    def __init__(self, rect, s_range, q_range, pad=4, keep_aspect=False):
        x0, y0, w, h = rect
        self.x0, self.y0, self.w, self.h = x0 + pad, y0 + pad, w - 2 * pad, h - 2 * pad
        self.s0, self.s1 = s_range
        self.q0, self.q1 = q_range
        self.ku = self.w / max(1e-9, self.s1 - self.s0)
        self.kv = self.h / max(1e-9, self.q1 - self.q0)
        if keep_aspect:
            self.ku = self.kv = min(self.ku, self.kv)

    def __call__(self, sq, mirror):
        out = []
        for s, q in sq:
            if mirror:
                s = self.s0 + self.s1 - s
            out.append((self.x0 + (s - self.s0) * self.ku, self.y0 + (q - self.q0) * self.kv))
        return out


def region(sheet, name):
    return SHEETS[sheet]["regions"][name]


# --------------------------------------------------------------------------------------
# Geometry: welded vertices, faces with px UVs
# --------------------------------------------------------------------------------------

class Geo:
    def __init__(self, name, A):
        self.name, self.A = name, A
        self.verts, self.key, self.faces = [], {}, []
        self.notes = {}

    def v(self, p):
        p = tuple(round(float(c), 6) + 0.0 for c in p)
        i = self.key.get(p)
        if i is None:
            i = len(self.verts)
            self.verts.append(p)
            self.key[p] = i
        return i

    def face(self, pts, sq, mapper, out):
        """`pts` 3-D corners, `sq` their (s, q) meters, `mapper` (sq, mirror) -> px. The winding follows `out`; a mapping
        that would mirror against the 3-D winding is taken mirrored in s (one surface flips as a whole, so it stays
        continuous). Collapsed corners (welded) drop out; a face with no area is skipped."""
        idx = [self.v(p) for p in pts]
        keep = []
        for i, st in zip(idx, sq):
            if keep and keep[-1][0] == i:
                continue
            keep.append((i, st))
        while len(keep) > 1 and keep[0][0] == keep[-1][0]:
            keep.pop()
        if len(keep) < 3 or len({i for i, _st in keep}) < 3:
            return
        idx = [i for i, _st in keep]
        sq = [st for _i, st in keep]
        n = TS._newell([V(self.verts[i]) for i in idx])
        if n.length < 1e-7:
            return
        if n.dot(V(out)) < 0.0:
            idx.reverse()
            sq.reverse()
        uv = mapper(sq, False)
        if _area2(uv) < 0.0:
            uv = mapper(sq, True)
        if _area2(uv) <= 1e-6:
            raise RuntimeError(f"{self.name}: face UV area {_area2(uv):.3g} (mapper {type(mapper).__name__})")
        self.faces.append((tuple(idx), [(u / self.A, v / self.A) for u, v in uv]))


def geo_object(G):
    me = bpy.data.meshes.new(G.name)
    me.from_pydata(G.verts, [], [f[0] for f in G.faces])
    me.update()
    if len(me.polygons) != len(G.faces):
        raise RuntimeError(f"{G.name}: {len(me.polygons)} polygons for {len(G.faces)} faces")
    layer = me.uv_layers.new(name="UVMap")
    for poly, (idx, uv) in zip(me.polygons, G.faces):
        if tuple(poly.vertices) != idx:
            raise RuntimeError(f"{G.name}: polygon {poly.index} vertex order changed")
        for k, li in enumerate(poly.loop_indices):
            layer.data[li].uv = uv[k]
    obj = bpy.data.objects.new(G.name, me)
    bpy.context.collection.objects.link(obj)
    return obj


def finish_object(obj, angle):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5)
    ngons = [f for f in bm.faces if len(f.verts) > 4]
    if ngons:
        bmesh.ops.triangulate(bm, faces=ngons, quad_method="BEAUTY", ngon_method="BEAUTY")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    cs2_asset.shade_by_angle(obj, angle)
    return obj


# --------------------------------------------------------------------------------------
# Snow bodies (kickers, rail and box pads): a profile swept along the travel. The section has a riding top, a rolled
# shoulder, a 40 deg wall, a toe apron that feathers out to grade and a skirt below grade. The plan follows the height (a
# tall station is wide at its foot), the landing fans out, and both ends round in plan. UVs: u = along the travel (the
# corduroy runs along u), v = the cross-section arc from the center line.
# --------------------------------------------------------------------------------------

def smooth01(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def end_round(y, L, c, k0=END_ROUND):
    """Plan rounding at both ends: 1 inside, k0 at the very end, a quarter-ellipse in between."""
    d = min(y, L - y)
    if d >= c:
        return 1.0
    t = max(0.0, d / c)
    return k0 + (1.0 - k0) * math.sqrt(max(0.0, 1.0 - (1.0 - t) ** 2))


def body_section(h, wt, apron, apron_h, skirt):
    """The right half (x >= 0) of a snow body section at height h: [(x, z)] from the top edge outward: shoulder start, wall
    top, wall foot, apron end (grade), skirt foot. Low bodies scale the shoulder and the apron height down."""
    so, sd = skirt
    s = min(1.0, h / 0.8)
    shw, shd = SHOULDER[0] * s, SHOULDER[1] * s
    ah = apron_h * min(1.0, h / 0.6)
    drop = max(0.0, h - shd - ah)
    xw = wt + shw + drop / math.tan(math.radians(SIDE_DEG))
    xa = xw + apron
    return [(wt, h), (wt + shw, h - shd), (xw, ah), (xa, 0.0), (xa + so, -sd)]


HALF_PARTS = ("shoulder", "wall", "apron", "skirt")


def snow_body(G, prof, wt_of, mapper, dye=None, apron=1.0, apron_h=APRON_H, skirt=(SKIRT_OUT, SKIRT_DOWN),
              split_top=False, dye_parts=("top",), plan_of=None):
    """prof: [(y, h, tag)], tag of the segment that starts at the station ("snow" | "dye"); first and last h = 0.
    wt_of(y): the riding half-width. plan_of(y): a plan scale on the whole section above grade (the rounded ends: the
    apron outline rounds with the top); the skirt keeps its own reach. Dye goes on the riding top only (sprayed dye stops at
    the riding width). Returns (q along the center line, the half-width at grade over the whole body)."""
    if abs(prof[0][1]) > 1e-9 or abs(prof[-1][1]) > 1e-9:
        raise ValueError("a snow body starts and ends at grade")
    q = [0.0]
    for i in range(1, len(prof)):
        q.append(q[-1] + math.hypot(prof[i][0] - prof[i - 1][0], prof[i][1] - prof[i - 1][1]))
    secs = []
    for (y, h, _t) in prof:
        half = body_section(h, wt_of(y), apron, apron_h, skirt)
        if plan_of is not None:
            k = plan_of(y)
            half = [(x * k, z) for x, z in half[:4]] + [(half[3][0] * k + skirt[0], half[4][1])]
        left = [(-x, z) for x, z in reversed(half)]
        pts = left + ([(0.0, h)] if split_top else []) + half
        parts = list(reversed(HALF_PARTS)) + (["top", "top"] if split_top else ["top"]) + list(HALF_PARTS)
        # cross arc from the center line (signed), continuous over the section
        ch = [half[0][0]]
        for k in range(1, len(half)):
            ch.append(ch[-1] + math.hypot(half[k][0] - half[k - 1][0], half[k][1] - half[k - 1][1]))
        c = [-v for v in reversed(ch)] + ([0.0] if split_top else []) + ch
        secs.append(dict(y=y, h=h, pts=pts, parts=parts, c=c, xa=half[3][0]))
    band0 = {}
    for i in range(len(prof) - 1):
        if prof[i][2] == "dye":
            band0[i] = band0[i - 1] if (i - 1) in band0 else q[i]     # one band per contiguous dye run
    for i in range(len(prof) - 1):
        a, b = secs[i], secs[i + 1]
        tagd = prof[i][2] == "dye" and dye is not None
        for j, part in enumerate(a["parts"]):
            (xa0, za0), (xa1, za1) = a["pts"][j], a["pts"][j + 1]
            (xb0, zb0), (xb1, zb1) = b["pts"][j], b["pts"][j + 1]
            pts = [(xa0, a["y"], za0), (xa1, a["y"], za1), (xb1, b["y"], zb1), (xb0, b["y"], zb0)]
            dx, dz = (xa1 - xa0, za1 - za0) if abs(xa1 - xa0) + abs(za1 - za0) > 1e-6 else (xb1 - xb0, zb1 - zb0)
            out = (-dz, 0.0, dx)                         # left normal of a left-to-right section segment = outward / up
            ca0, ca1, cb0, cb1 = a["c"][j], a["c"][j + 1], b["c"][j], b["c"][j + 1]
            if tagd and part in dye_parts:
                q0, q1 = q[i] - band0[i], q[i + 1] - band0[i]
                G.face(pts, [(ca0, q0), (ca1, q0), (cb1, q1), (cb0, q1)], dye, out)
            else:
                G.face(pts, [(q[i], ca0), (q[i], ca1), (q[i + 1], cb1), (q[i + 1], cb0)], mapper, out)
    # end skirts: from the grade line at each end out and down, with corner triangles to the side skirts
    so, sd = skirt
    sl = math.hypot(so, sd)
    xmax = max(s["xa"] for s in secs)
    end_m = Stretch(mapper_rect(mapper), (-(xmax + so) - 0.01, xmax + so + 0.01), (0.0, sl + 0.01), pad=8, keep_aspect=True)
    for end, sgn_y in ((secs[0], -1.0), (secs[-1], 1.0)):
        y = end["y"]
        xa = end["xa"]
        xs = (-xa, 0.0, xa)
        k = (xa + so) / xa
        for j in range(len(xs) - 1):
            x0, x1 = xs[j], xs[j + 1]
            pts = [(x0, y, 0.0), (x1, y, 0.0), (x1 * k, y + sgn_y * so, -sd), (x0 * k, y + sgn_y * so, -sd)]
            G.face(pts, [(x0, sl), (x1, sl), (x1 * k, 0.0), (x0 * k, 0.0)], end_m, (0.0, sgn_y, 0.4))
        for sgn in (-1, 1):
            pts = [(sgn * xa, y, 0.0), (sgn * (xa + so), y, -sd), (sgn * (xa + so), y + sgn_y * so, -sd)]
            G.face(pts, [(0.0, sl), (0.0, 0.0), (so, 0.0)], end_m, (sgn, sgn_y, 0.4))
    return q, xmax


def mapper_rect(m):
    return (m.x0, m.y0, m.w, m.h)


def split_runs(stations, cell):
    """Insert stations so that no segment is longer (arc) than `cell`. stations: [(y, h, tag)]."""
    out = [stations[0]]
    for i in range(1, len(stations)):
        y0, h0, t0 = out[-1]
        y1, h1, t1 = stations[i]
        n = max(1, int(math.ceil(math.hypot(y1 - y0, h1 - h0) / cell - 1e-9)))
        for k in range(1, n):
            f = k / n
            out.append((y0 + (y1 - y0) * f, h0 + (h1 - h0) * f, t0))
        out.append(stations[i])
    return out


def insert_stations(stations, ys, min_gap=0.25):
    """Add stations at the given y (linear height between neighbors), unless a station is already within min_gap."""
    st = list(stations)
    for y in ys:
        if any(abs(s[0] - y) < min_gap for s in st):
            continue
        for i in range(len(st) - 1):
            (y0, h0, t0), (y1, h1, _t1) = st[i], st[i + 1]
            if y0 < y < y1:
                st.insert(i + 1, (y, h0 + (h1 - h0) * (y - y0) / (y1 - y0), t0))
                break
    return st


# --------------------------------------------------------------------------------------
# Kickers
# --------------------------------------------------------------------------------------

def kicker_profile(size):
    """Stations [(y, h, tag)] and the ride facts (lip, table, knuckle, landing angle) for the T355d jump table."""
    d = KICKERS[size]
    H, th = d["H"], math.radians(d["theta"])
    R = H / (1.0 - math.cos(th))
    arc = R * th
    cl = LIP_ROUND
    a_round = th - cl / R                          # the takeoff curve ends here; a chamfer rounds the crest
    a_dye = (arc - cl - 0.28) / R                  # the lip dye: the last 0.28 m of the takeoff + the round
    n = d["tk"]
    angs = sorted(set([th * k / n for k in range(n)] + [a_dye, a_round]))
    angs = [a for a in angs if a <= a_round + 1e-9]
    st = []
    for a in angs:
        tag = "dye" if a >= a_dye - 1e-9 else "snow"
        st.append((R * math.sin(a), R * (1.0 - math.cos(a)), tag))
    y_lip = R * math.sin(th)
    bk = math.radians(LIP_BACK_DEG)
    st.append((y_lip + cl * math.cos(bk), H - cl * math.sin(bk), "snow"))     # the far side of the rounded crest
    zt = H - d["drop"]
    y_t0 = y_lip + d["drop"] / math.tan(bk)
    st.append((y_t0, zt, "snow"))
    y_k = y_t0 + d["table"]
    rk, rt = d["rk"], d["rt"]

    def end_y(al):
        D = zt - (rk + rt) * (1.0 - math.cos(al))
        return y_k + (rk + rt) * math.sin(al) + D / math.tan(al), D

    lo, hi = math.radians(1.0), math.radians(40.0)
    for _ in range(80):
        mid = 0.5 * (lo + hi)
        if end_y(mid)[0] > d["L"]:
            lo = mid
        else:
            hi = mid
    al = 0.5 * (lo + hi)
    _ye, D = end_y(al)
    # knuckle: dye over its first DYE_W of arc
    kn = max(2, int(math.ceil(math.degrees(al) / 5.0)))
    kangs = sorted(set([al * k / kn for k in range(kn + 1)] + [min(al, DYE_W / rk)]))
    for a in kangs:
        tag = "dye" if a < min(al, DYE_W / rk) - 1e-9 else "snow"
        st.append((y_k + rk * math.sin(a), zt - rk * (1.0 - math.cos(a)), tag))
    y_l0 = y_k + rk * math.sin(al)
    z_l0 = zt - rk * (1.0 - math.cos(al))
    y_l1 = y_l0 + D / math.tan(al)
    z_l1 = z_l0 - D
    st.append((y_l1, z_l1, "snow"))
    tn = max(2, int(math.ceil(math.degrees(al) / 5.0)))
    for k in range(1, tn + 1):
        a = al * (1.0 - k / tn)
        st.append((y_l1 + rt * (math.sin(al) - math.sin(a)), z_l1 - rt * (math.cos(a) - math.cos(al)), "snow"))
    st[-1] = (d["L"], 0.0, "snow")
    # split long segments (the periodic swatch: 5.12 m along), keep tags
    st = split_runs(st, SHEETS["snow"]["period"][0] / SNOW_PPM - 0.12)
    facts = {"lip": [round(y_lip, 3), H], "takeoff_deg": d["theta"], "lip_round_m": cl,
             "table": [round(y_t0, 3), round(y_k, 3), round(zt, 3)], "knuckle_y": round(y_k, 3),
             "landing_deg_rel": round(math.degrees(al), 2), "landing": [round(y_l0, 3), round(y_l1, 3)], "end_y": d["L"]}
    return st, facts


def kicker_wt(size, y_lip):
    """(riding half-width of y, the plan scale of y, the end-rounding length)."""
    d = KICKERS[size]
    L = d["L"]
    c_end = max(2.0, 0.10 * L)

    def wt_of(y):
        return d["wt"] * (1.0 + LAND_FAN * smooth01((y - y_lip) / (L - y_lip)))

    def plan_of(y):
        return end_round(y, L, c_end, PLAN_K0)
    return wt_of, plan_of, c_end


def build_kicker(prefab):
    spec = ASSETS[prefab]
    d = KICKERS[spec["size"]]
    G = Geo(mesh_name(prefab), SHEETS["snow"]["A"])
    st, facts = kicker_profile(spec["size"])
    y_lip = facts["lip"][0]
    wt_of, plan_of, c_end = kicker_wt(spec["size"], y_lip)
    # one row near each end, where the quarter-ellipse turns fastest; the takeoff and run-out rows carry the rest of the curve
    st = insert_stations(st, [PLAN_ROW * c_end, d["L"] - PLAN_ROW * c_end])
    split = 2.0 * d["wt"] * (1.0 + LAND_FAN) > SHEETS["snow"]["period"][1] / SNOW_PPM - 0.08
    _q, half = snow_body(G, st, wt_of, Periodic("snow"), dye=Dye("snow"), apron=d["apron"], split_top=split,
                         plan_of=plan_of)
    # lip stakes (slot 2 orange), standing in the lip's dye band, leaning out off the ride line
    y = y_lip - STAKE["back"]
    z0, z1 = d["H"] - STAKE["sink"], d["H"] + STAKE["up"]
    zz = z1 - z0
    a = STAKE["a"] / 2.0
    lean = math.tan(math.radians(STAKE["lean_deg"]))
    m = Stretch(region("snow", "stake"), (0.0, zz), (0.0, STAKE["a"]), pad=4)
    xs = wt_of(y) - STAKE["inset"]
    for sgn in (-1, 1):
        x = sgn * xs
        c = [(x - a, y - a), (x + a, y - a), (x + a, y + a), (x - a, y + a)]
        top = [(cx + sgn * zz * lean, cy, z1) for cx, cy in c]
        for k in range(4):
            (x0, y0), (x1, y1) = c[k], c[(k + 1) % 4]
            out = ((y1 - y0), -(x1 - x0), 0.0)
            G.face([(x0, y0, z0), (x1, y1, z0), top[(k + 1) % 4], top[k]],
                   [(0.0, STAKE["a"]), (0.0, 0.0), (zz, 0.0), (zz, STAKE["a"])], m, out)
        G.face(top, [(zz - 0.04, 0.0), (zz - 0.04, STAKE["a"]), (zz, STAKE["a"]), (zz, 0.0)], m, (0, 0, 1))
    W = round(2.0 * half, 2)
    facts.update({"footprint_m": [d["L"], W], "lip_height_m": d["H"], "stakes_x": round(xs, 3),
                  "riding_width_m": [round(2 * d["wt"], 2), round(2 * d["wt"] * (1 + LAND_FAN), 2)],
                  "side_deg": SIDE_DEG, "apron_m": d["apron"],
                  "min_trail_width_m": round(W + 2 * WALL_CLEAR_M, 1), "grade_pct": [d["grade"], GRADE_MAX]})
    G.notes = facts
    return G


# --------------------------------------------------------------------------------------
# Rails and boxes
# --------------------------------------------------------------------------------------

def ramp_profile(L, ramp_y, ramp_h, pad, pad_end, back=0.30, cell=2.5, n=3):
    """Snow: an on-ramp (eased curve) to (ramp_y, ramp_h), a steep back face down to the pad, the pad to pad_end, run-out to
    grade at L."""
    st = []
    for k in range(n + 1):
        f = k / n
        st.append((ramp_y * f, ramp_h * (f ** 1.6), "snow"))
    st.append((ramp_y + back, pad, "snow"))
    st.append((pad_end, pad, "snow"))
    st.append((L, 0.0, "snow"))
    return split_runs(st, cell)


def pad_body(G, L, st, wt, run_in_row=False):
    """A rail or box pad: the shared snow body helper at pad scale (rounded plan corners, a feathered toe). run_in_row: one
    more row in the run-in corner (where the tris allow it)."""
    if run_in_row:
        st = insert_stations(st, [PLAN_ROW * PAD_END])
    return snow_body(G, st, lambda y: wt, Periodic("hw"), apron=PAD_APRON, apron_h=PAD_APRON_H,
                     plan_of=lambda y: end_round(y, L, PAD_END, PLAN_K0))


def tube(G, pts, r, n, mapper_seg, mapper_cap):
    """Round tube along a polyline in the y-z plane (x = 0). Rings mitered at the joints; a vertex on top; u = angle from
    the bottom (the bare grind strip sits at u = 0.5). Both ends capped."""
    P = [V((0.0, y, z - r)) for y, z in pts]                 # centerline (input = rail TOP)
    rings = []
    for i in range(len(P)):
        if i == 0:
            d = (P[1] - P[0]).normalized()
            k = 1.0
        elif i == len(P) - 1:
            d = (P[-1] - P[-2]).normalized()
            k = 1.0
        else:
            d0, d1 = (P[i] - P[i - 1]).normalized(), (P[i + 1] - P[i]).normalized()
            d = (d0 + d1).normalized()
            k = 1.0 / max(0.2, math.cos(0.5 * d0.angle(d1)))
        side = V((1.0, 0.0, 0.0))
        up = V((0.0, 0.0, 1.0))
        up = (up - d * up.dot(d)).normalized()
        ring = []
        for j in range(n):
            phi = 2.0 * math.pi * j / n
            ring.append(P[i] + r * (-math.cos(phi)) * up * k + r * math.sin(phi) * side)
        rings.append(ring)
    for i in range(len(P) - 1):
        seg = (P[i + 1] - P[i]).length
        for j in range(n):
            jn = (j + 1) % n
            u0, u1 = j / n, (j + 1) / n
            mid = 2.0 * math.pi * (j + 0.5) / n
            out = (math.sin(mid), 0.0, -math.cos(mid))
            G.face([rings[i][j], rings[i][jn], rings[i + 1][jn], rings[i + 1][j]],
                   [(u0, 0.0), (u1, 0.0), (u1, seg), (u0, seg)], mapper_seg(seg), out)
    for i, sgn in ((0, -1.0), (len(P) - 1, 1.0)):
        d = (P[1] - P[0]) if i == 0 else (P[-1] - P[-2])
        d = d.normalized() * sgn
        ring = rings[i]
        sq = [(math.sin(2.0 * math.pi * j / n) * r, -math.cos(2.0 * math.pi * j / n) * r) for j in range(n)]
        G.face(ring, sq, mapper_cap, tuple(d))


def spine(G, rail):
    """The box-section spine under the tube (sides + bottom, mitered at the joints, end plates) and a gusset plate hanging
    under each kink. Returns the spine's bottom line [(y, z)] for the legs."""
    hw, dep = SPINE[0] / 2.0, SPINE[1]
    C = [V((0.0, y, z - RAIL_R)) for y, z in rail]           # the tube center line: the spine's hidden top
    C[0] = C[0] + (C[1] - C[0]).normalized() * 0.03          # end plates stand back from the tube caps (no coplanar faces)
    C[-1] = C[-1] + (C[-2] - C[-1]).normalized() * 0.03
    Bt, N, D = [], [], []
    for i in range(len(C)):
        if i == 0:
            d, k = (C[1] - C[0]).normalized(), 1.0
        elif i == len(C) - 1:
            d, k = (C[-1] - C[-2]).normalized(), 1.0
        else:
            d0, d1 = (C[i] - C[i - 1]).normalized(), (C[i + 1] - C[i]).normalized()
            d, k = (d0 + d1).normalized(), 1.0 / max(0.2, math.cos(0.5 * d0.angle(d1)))
        nrm = V((0.0, d.z, -d.y))                            # down, square to the run
        Bt.append(C[i] + nrm * (RAIL_R + dep) * k)
        N.append(nrm)
        D.append(d)
    paint = region("hw", "paint")
    for i in range(len(C) - 1):
        seg = (C[i + 1] - C[i]).length
        hgt = RAIL_R + dep
        side_m = Stretch(paint, (0.0, seg), (0.0, hgt), pad=8)
        for sgn in (-1, 1):
            x = sgn * hw
            G.face([(x, C[i].y, C[i].z), (x, C[i + 1].y, C[i + 1].z), (x, Bt[i + 1].y, Bt[i + 1].z), (x, Bt[i].y, Bt[i].z)],
                   [(0.0, hgt), (seg, hgt), (seg, 0.0), (0.0, 0.0)], side_m, (sgn, 0.0, 0.0))
        nb = (N[i] + N[i + 1]).normalized()
        G.face([(-hw, Bt[i].y, Bt[i].z), (hw, Bt[i].y, Bt[i].z), (hw, Bt[i + 1].y, Bt[i + 1].z), (-hw, Bt[i + 1].y, Bt[i + 1].z)],
               [(0.0, 0.0), (SPINE[0], 0.0), (SPINE[0], seg), (0.0, seg)], Stretch(paint, (0.0, SPINE[0]), (0.0, seg), pad=8),
               tuple(nb))
    end_m = Stretch(paint, (-hw, hw), (0.0, RAIL_R + dep), pad=8)
    for i, sgn in ((0, -1.0), (len(C) - 1, 1.0)):
        d = D[i] * sgn
        G.face([(-hw, C[i].y, C[i].z), (hw, C[i].y, C[i].z), (hw, Bt[i].y, Bt[i].z), (-hw, Bt[i].y, Bt[i].z)],
               [(-hw, RAIL_R + dep), (hw, RAIL_R + dep), (hw, 0.0), (-hw, 0.0)], end_m, tuple(d))
    reach, drop = GUSSET
    gm = Stretch(paint, (-reach, reach), (-drop, 0.0), pad=8)
    for i in range(1, len(C) - 1):
        d0, d1 = (C[i] - C[i - 1]).normalized(), (C[i + 1] - C[i]).normalized()
        p0, p1 = Bt[i] - d0 * reach, Bt[i] + d1 * reach
        p2 = Bt[i] + N[i] * drop
        for sgn in (-1, 1):
            x = sgn * (hw + 0.006)
            G.face([(x, p0.y, p0.z), (x, p1.y, p1.z), (x, p2.y, p2.z)], [(-reach, 0.0), (reach, 0.0), (0.0, -drop)], gm,
                   (sgn, 0.0, 0.0))
    return [(b.y, b.z) for b in Bt]


def leg(G, x, y, z0, z1, a, mapper):
    h = a / 2.0
    c = [(x - h, y - h), (x + h, y - h), (x + h, y + h), (x - h, y + h)]
    for k in range(4):
        (x0, y0), (x1, y1) = c[k], c[(k + 1) % 4]
        G.face([(x0, y0, z0), (x1, y1, z0), (x1, y1, z1), (x0, y0, z1)], [(0.0, z0), (a, z0), (a, z1), (0.0, z1)], mapper,
               ((y1 - y0), -(x1 - x0), 0.0))


def build_rail(prefab):
    spec = ASSETS[prefab]
    d = RAILS[spec["size"]]
    G = Geo(mesh_name(prefab), SHEETS["hw"]["A"])
    cell = SHEETS["hw"]["period"][0] / SNOW_PPM - 0.06
    rail = d["rail"]
    st = ramp_profile(d["L"], d["ramp"][0], d["ramp"][1], d["pad"], rail[-1][0], back=1.0, cell=cell, n=2)
    _q, half = pad_body(G, d["L"], st, PAD_WT, run_in_row=d.get("run_in_row", False))
    tube_len = sum(math.hypot(rail[i + 1][0] - rail[i][0], rail[i + 1][1] - rail[i][1]) for i in range(len(rail) - 1))
    tube(G, rail, RAIL_R, RAIL_N, lambda seg: Stretch(region("hw", "tube"), (0.0, 1.0), (0.0, seg), pad=4),
         Stretch(region("hw", "paint"), (-RAIL_R, RAIL_R), (-RAIL_R, RAIL_R), pad=8))
    bottom = spine(G, rail)
    legm = Stretch(region("hw", "paint"), (0.0, LEG_A), (-SKIRT_DOWN, 1.0), pad=8)
    for y in d["legs"]:
        leg(G, 0.0, y, -SKIRT_DOWN, rail_z(bottom, y) + 0.01, LEG_A, legm)
    W = round(2.0 * half, 2)
    G.notes = {"footprint_m": [d["L"], W], "rail_top_polyline_m": [list(p) for p in rail], "rail_d_m": 2 * RAIL_R,
               "spine_m": list(SPINE), "legs_y": list(d["legs"]), "ramp_top": list(d["ramp"]), "pad_m": d["pad"],
               "rail_len_m": round(tube_len, 3), "min_trail_width_m": round(W + 2 * WALL_CLEAR_M, 1),
               "grade_pct": [8, GRADE_MAX]}
    return G


def rail_z(rail, y):
    for i in range(len(rail) - 1):
        (y0, z0), (y1, z1) = rail[i], rail[i + 1]
        if min(y0, y1) - 1e-9 <= y <= max(y0, y1) + 1e-9:
            return z0 + (z1 - z0) * (y - y0) / (y1 - y0)
    raise ValueError(f"leg at {y} outside the rail")


def build_box(prefab):
    spec = ASSETS[prefab]
    d = BOXES[spec["size"]]
    G = Geo(mesh_name(prefab), SHEETS["hw"]["A"])
    cell = SHEETS["hw"]["period"][0] / SNOW_PPM - 0.06
    bh, hw = d["bh"], d["bw"] / 2.0
    y0, y1 = BOX_Y0, BOX_Y0 + BOX_LEN
    st = ramp_profile(d["L"], y0, bh, BOX_PAD, y1, back=1.0, cell=cell, n=2)
    _q, half = pad_body(G, d["L"], st, hw + 0.25, run_in_row=True)
    z0 = 0.0                              # box bottom: inside the pad
    cop = BOX_BAND
    # top: a plastic sheet framed by galvanized coping strips along both edges and across the tail (u along, v across)
    xs = (-hw, -hw + cop, hw - cop, hw)
    ys = (y0, y1 - cop, y1)
    for i in range(3):
        for j in range(2):
            xa, xb, ya, yb = xs[i], xs[i + 1], ys[j], ys[j + 1]
            if i == 1 and j == 0:
                m = Stretch(region("hw", "plastic"), (ya, yb), (xa, xb), pad=4)
            else:
                m = Stretch(region("hw", "galv"), (ya, yb), (xa, xb), pad=8)
            G.face([(xa, ya, bh), (xb, ya, bh), (xb, yb, bh), (xa, yb, bh)], [(ya, xa), (ya, xb), (yb, xb), (yb, xa)], m,
                   (0, 0, 1))
    pz = bh - BOX_BAND
    panel = Stretch(region("hw", "panel"), (0.0, BOX_LEN), (z0, pz), pad=4)
    band = Stretch(region("hw", "galv"), (0.0, BOX_LEN), (pz, bh), pad=8)
    for sgn in (-1, 1):
        x = sgn * hw
        G.face([(x, y0, z0), (x, y1, z0), (x, y1, pz), (x, y0, pz)], [(0.0, z0), (BOX_LEN, z0), (BOX_LEN, pz), (0.0, pz)],
               panel, (sgn, 0, 0))
        G.face([(x, y0, pz), (x, y1, pz), (x, y1, bh), (x, y0, bh)], [(0.0, pz), (BOX_LEN, pz), (BOX_LEN, bh), (0.0, bh)],
               band, (sgn, 0, 0))
    # tail end: slot 1 steel plate (the front end is inside the ramp)
    endm = Stretch(region("hw", "paint"), (-hw, hw), (z0, bh), pad=8)
    G.face([(-hw, y1, z0), (hw, y1, z0), (hw, y1, bh), (-hw, y1, bh)], [(-hw, z0), (hw, z0), (hw, bh), (-hw, bh)], endm,
           (0, 1, 0))
    W = round(2.0 * half, 2)
    G.notes = {"footprint_m": [d["L"], W], "box_top_z_m": bh, "box_y_m": [y0, y1], "box_width_m": d["bw"],
               "coping_m": cop, "ramp_top": [y0, bh], "pad_m": BOX_PAD, "min_trail_width_m": round(W + 2 * WALL_CLEAR_M, 1),
               "grade_pct": [8, GRADE_MAX]}
    return G


# --------------------------------------------------------------------------------------
# Halfpipe: 22 ft (6.7 m) walls on a 6.0 m flat with a 6.4 m transition and 0.3 m of vert (18.8 m lip to lip). Each wall:
# a low inner apron onto the floor, the transition, a dyed lip, a 1.5 m deck, a rolled shoulder, a 50 deg outer berm and a
# toe apron. The berm toe stays put along the whole pipe (the plan keeps its width), the ends lose height only and round
# in plan (the hips).
# --------------------------------------------------------------------------------------

def pipe_section(f, k_end=1.0):
    """One wall's cross-section (x >= 0 side) at height factor f and plan rounding k_end: [(x, z, tag)] inner skirt -> outer
    skirt, tag of the segment that starts at the point."""
    p = PIPE
    R, xf = p["R"], p["half_flat"]
    Hfull = R + p["vert"]
    Hw = Hfull * f
    bw, bd = p["bevel"]
    run = (Hfull - bd) / math.tan(math.radians(p["berm_deg"]))       # the berm's plan run at full height
    pts = [(xf - p["apron_in"] - PIPE_SKIRT_OUT, -PIPE_SKIRT_DOWN, "snow"), (xf - p["apron_in"], -0.03, "snow")]
    for k in range(p["arc_segs"] + 1):
        a = 0.5 * math.pi * k / p["arc_segs"]
        pts.append((xf + R * math.sin(a), (R - R * math.cos(a)) * f, "snow"))
    xl = xf + R
    pts.append((xl, Hw, "dye"))
    pts.append((xl + p["dye"], Hw, "snow"))
    xd = xl + p["deck"]
    pts.append((xd, Hw, "snow"))
    xb, zb = xd + bw * k_end, Hw - bd * f
    pts.append((xb, zb, "snow"))
    x_toe, z_toe = xb + run * k_end, 0.15 * f
    for k in range(1, p["berm_segs"]):
        g = k / p["berm_segs"]
        pts.append((xb + (x_toe - xb) * g, zb + (z_toe - zb) * g, "snow"))
    pts.append((x_toe, z_toe, "snow"))
    xa = x_toe + p["toe_apron"] * k_end
    pts.append((xa, 0.0, "snow"))
    pts.append((xa + PIPE_SKIRT_OUT, -PIPE_SKIRT_DOWN, "snow"))
    return pts


def taper(y):
    for i in range(len(PIPE_TAPER) - 1):
        (y0, f0), (y1, f1) = PIPE_TAPER[i], PIPE_TAPER[i + 1]
        if y0 - 1e-9 <= y <= y1 + 1e-9:
            t = (y - y0) / (y1 - y0) if y1 > y0 else 0.0
            t = t * t * (3.0 - 2.0 * t)
            return f0 + (f1 - f0) * t
    return PIPE_TAPER[-1][1]


def pipe_rows():
    L, step, es = PIPE["L"], PIPE["row"], PIPE["end_row"]
    t0, t1 = PIPE_TAPER[3][0], PIPE_TAPER[4][0]
    ys = [round(es * k, 6) for k in range(int(round(t0 / es)))]
    ys += [round(t0 + step * k, 6) for k in range(int(round((t1 - t0) / step)))]
    ys += [round(t1 + es * k, 6) for k in range(int(round((L - t1) / es)) + 1)]
    return ys


def build_pipe(prefab):
    G = Geo(mesh_name(prefab), SHEETS["snow"]["A"])
    L = PIPE["L"]
    ys = pipe_rows()
    hip = 2.0 * PIPE["end_row"]
    secs = [pipe_section(taper(y), end_round(y, L, hip, PIPE["end_round"])) for y in ys]
    snow = Periodic("snow")
    for sgn in (-1, 1):
        for i in range(len(ys) - 1):
            a, b = secs[i], secs[i + 1]
            qa, qb = [0.0], [0.0]
            for j in range(1, len(a)):
                qa.append(qa[-1] + math.hypot(a[j][0] - a[j - 1][0], a[j][1] - a[j - 1][1]))
                qb.append(qb[-1] + math.hypot(b[j][0] - b[j - 1][0], b[j][1] - b[j - 1][1]))
            for j in range(len(a) - 1):
                pts = [(sgn * a[j][0], ys[i], a[j][1]), (sgn * a[j + 1][0], ys[i], a[j + 1][1]),
                       (sgn * b[j + 1][0], ys[i + 1], b[j + 1][1]), (sgn * b[j][0], ys[i + 1], b[j][1])]
                tx, tz = a[j + 1][0] - a[j][0], a[j + 1][1] - a[j][1]
                if abs(tx) + abs(tz) < 1e-6:
                    tx, tz = b[j + 1][0] - b[j][0], b[j + 1][1] - b[j][1]
                nx, nz = -tz, tx                         # left normal of a segment walking inner -> outer = up / inside
                out = (sgn * nx, 0.0, nz)
                q0, q1 = 0.5 * (qa[j] + qb[j]), 0.5 * (qa[j + 1] + qb[j + 1])
                if a[j][2] == "dye":
                    dm = Stretch(region("snow", "pipe_dye"), (ys[i], ys[i + 1]), (0.0, PIPE["dye"]), pad=4)
                    sq = [(ys[i], 0.0), (ys[i], q1 - q0), (ys[i + 1], q1 - q0), (ys[i + 1], 0.0)]
                    G.face(pts, sq, dm, out)
                else:
                    sq = [(ys[i], q0), (ys[i], q1), (ys[i + 1], q1), (ys[i + 1], q0)]
                    G.face(pts, sq, snow, out)
        # end caps: the (low) section polygon closed along the skirt bottom
        for i, sy in ((0, -1.0), (len(ys) - 1, 1.0)):
            sec = secs[i]
            xs = [p[0] for p in sec]
            zs = [p[1] for p in sec]
            m = Stretch(region("snow", "snow"), (min(xs), max(xs)), (min(zs), max(zs)), pad=8, keep_aspect=True)
            G.face([(sgn * x, ys[i], z) for x, z, _t in sec], [(x, z) for x, z, _t in sec], m, (0.0, sy, 0.0))
    s1 = pipe_section(1.0)
    toe = s1[-2][0]
    W = round(2 * toe, 2)
    G.notes = {"footprint_m": [L, W], "lip_to_lip_m": round(2 * (PIPE["half_flat"] + PIPE["R"]), 3),
               "wall_m": round(PIPE["R"] + PIPE["vert"], 3), "transition_r_m": PIPE["R"], "vert_m": PIPE["vert"],
               "flat_m": 2 * PIPE["half_flat"], "deck_m": PIPE["deck"], "berm_deg": PIPE["berm_deg"],
               "section_full_m": [[round(x, 3), round(z, 3)] for x, z, _t in s1],
               "taper": [list(t) for t in PIPE_TAPER], "floor": "none (the trail's own snow)",
               "min_trail_width_m": round(W + 2 * WALL_CLEAR_M, 1), "grade_pct": list(PIPE_GRADE)}
    return G


# --------------------------------------------------------------------------------------
# Gate (T7 / T324 island toolkit, one 1024 set shared by the three letters)
# --------------------------------------------------------------------------------------

def build_gate(prefab):
    g = GATE
    B = TS.Build()
    for k, sx in enumerate((-1, 1)):
        JS.log_post(B, "bark_post", B.part(f"post_{k}"), sx * g["px"], g["r"], -g["sink"], g["beam_z"] - 0.06)
    L = 2.0 * (g["px"] + g["over"])
    beam = B.part("beam")
    ends = []
    for sgn in (1, -1):
        e = B.isl(f"end{sgn:+d}", "endgrain", 300, (sgn, 0, 0))
        e.center = (0.0, g["beam_z"])
        e.radius = g["beam_r"]
        ends.append(e)
    TS.cylinder(beam, (0, 0, g["beam_z"]), (1, 0, 0), g["beam_r"], -L / 2, 0.0, JS.LOG_N, B.isl("bark_beam_lo", "log", 300),
                cap_bot=ends[1])
    TS.cylinder(beam, (0, 0, g["beam_z"]), (1, 0, 0), g["beam_r"], 0.0, L / 2, JS.LOG_N, B.isl("bark_beam_hi", "log", 300),
                cap_top=ends[0])
    # oval plate hung under the beam on two galvanized straps (both faces print the letter). The three letters' plate faces
    # are separate parts on their own islands: every gate mesh packs all three (one shared atlas, identical UVs) and keeps
    # only its own letter's faces.
    a, b, zc, t, n = g["plate_a"], g["plate_b"], g["plate_zc"], g["plate_t"], g["plate_n"]
    p = B.part("plate")
    yf, yb = -t / 2.0, t / 2.0
    ring = [(a * math.cos(2 * math.pi * i / n), zc + b * math.sin(2 * math.pi * i / n)) for i in range(n)]
    F = [p.v((x, yf, z)) for x, z in ring]
    Bk = [p.v((x, yb, z)) for x, z in ring]
    for letter in ("S", "M", "L"):
        fp = B.part(f"plateface_{letter}")
        face = B.isl(f"face_{letter}", "plate_face", 700, (0, -1, 0))
        fp.face([fp.v((x, yf, z)) for x, z in ring], face, (0, -1, 0))
        bq = list(reversed([fp.v((x, yb, z)) for x, z in ring]))
        fp.face(bq, face, (0, 1, 0), st=[(-fp.verts[i][0], fp.verts[i][2]) for i in bq])
    rim = [B.isl(f"rim{h}", "rim", 400) for h in range(2)]
    per = n // 2
    for i in range(n):
        j = (i + 1) % n
        u0 = (i % per) * 0.16
        mid = 2 * math.pi * (i + 0.5) / n
        out = (math.cos(mid) * b, 0.0, math.sin(mid) * a)
        p.face((F[i], Bk[i], Bk[j], F[j]), rim[i // per], out, st=[(u0, t), (u0, 0.0), (u0 + 0.16, 0.0), (u0 + 0.16, t)])
    for k, sx in enumerate((-1, 1)):
        s = B.part(f"strap_{k}")
        x = sx * g["strap_dx"]
        ztop = g["beam_z"] - g["beam_r"] * 0.55
        zbot = zc + b * math.sqrt(max(0.0, 1.0 - (x / a) ** 2)) - 0.03
        JS.boxi(B, s, f"strap{k}", "strap", 300, (x - 0.0125, -t / 2 - 0.004, zbot), (x + 0.0125, t / 2 + 0.004, ztop),
                skip=("+z", "-z"))
    # rules board on the right post (viewer's right = +x), in front of it
    bw, bh, bz, bt = g["board_w"], g["board_h"], g["board_zc"], g["board_t"]
    bx = g["px"]
    yb0 = -g["r"]
    bd = B.part("board")
    bface = B.isl("bface", "board_face", 420, (0, -1, 0))
    JS.boxi(B, bd, "board", "charcoal", 260, (bx - bw / 2, yb0 - bt, bz - bh / 2), (bx + bw / 2, yb0, bz + bh / 2),
            override={"-y": bface})
    return B


def gate_object(prefab):
    TS.A = GATE_TEX
    JS.A = GATE_TEX
    B = build_gate(prefab)
    g = TS.pack(B.islands)
    own = f"plateface_{ASSETS[prefab]['letter']}"
    objs = [TS._make_object(p) for p in B.parts if not p.name.startswith("plateface_") or p.name == own]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = obj.data.name = mesh_name(prefab)
    finish_object(obj, 40.0)
    return obj, B, g


# --- text (installed typefaces, never shipped: cs2_signset's pinned-sha1 vector path) -----------------------------------

def _typeface():
    import cs2_signset as CS
    for key in ("ssp_bold", "franklin_demi_cond"):
        try:
            tf = CS.typeface(key)
            CS.typeface_path(tf)
            return CS, tf
        except (FileNotFoundError, RuntimeError, KeyError) as e:
            print(f"[park_features] typeface {key} unavailable: {e}")
    raise RuntimeError("no pinned typeface available for the gate letter and rules board")


def text_image(lines, W, H, k, grow_m=0.0):
    """Coverage image (rows bottom-up) of the face W x H meters (origin = face center) at k px/m. lines: [(body, cap, cx, cy,
    max_w)] in face meters. grow_m > 0 thickens every stroke by that much on each side (a disk max filter)."""
    import welcome_sign
    CS, tf = _typeface()
    w, h = int(math.ceil(W * k)), int(math.ceil(H * k))
    tris = []
    for body, cap, cx, cy, max_w in lines:
        t, width, _stem, _thin = CS.ttf_line(body, cap, tf)
        sc = min(1.0, max_w / width) if max_w else 1.0
        tris += [tuple((x * sc + cx, y * sc + cy) for x, y in tri) for tri in t]
    cov = welcome_sign._tri_coverage(tris, w, h, w / W, h / H, ss=4)
    r = int(round(grow_m * k))
    if r > 0:
        pad = np.pad(cov, r)
        out = cov.copy()
        for dy in range(-r, r + 1):
            for dx in range(-r, r + 1):
                if dx * dx + dy * dy <= r * r:
                    out = np.maximum(out, pad[r + dy:r + dy + h, r + dx:r + dx + w])
        cov = out
    return cov, w, h


def sample(img, w, h, W, H, X, Z):
    """img sampled at face meters (X, Z) (origin = face center), bilinear."""
    fx = np.clip((X + W / 2.0) * (w / W) - 0.5, 0, w - 1.001)
    fz = np.clip((Z + H / 2.0) * (h / H) - 0.5, 0, h - 1.001)
    x0, z0 = np.floor(fx).astype(int), np.floor(fz).astype(int)
    tx, tz = fx - x0, fz - z0
    a = img[z0, x0] * (1 - tx) + img[z0, x0 + 1] * tx
    b = img[z0 + 1, x0] * (1 - tx) + img[z0 + 1, x0 + 1] * tx
    return a * (1 - tz) + b * tz


_TXT = {}


def plate_edge_dist(x, z):
    """Distance (m) inside the gate plate's polygon outline (the 16-gon the mesh uses, vertices on the oval)."""
    g = GATE
    a, b, n = g["plate_a"], g["plate_b"], g["plate_n"]
    d = None
    for i in range(n):
        t0, t1 = 2 * math.pi * i / n, 2 * math.pi * (i + 1) / n
        x0, z0, x1, z1 = a * math.cos(t0), b * math.sin(t0), a * math.cos(t1), b * math.sin(t1)
        ex, ez = x1 - x0, z1 - z0
        ln = math.hypot(ex, ez)
        nx, nz = -ez / ln, ex / ln                         # inward normal of a counterclockwise polygon
        di = (x - x0) * nx + (z - z0) * nz
        d = di if d is None else np.minimum(d, di)
    return d


def paint_gate_island(prefab, isl, S, Q, k):
    g = GATE
    P = JS.Paint(S.shape)
    m = isl.mat
    seed = SEED + sum(map(ord, JS._seed_key(isl.key)))
    if m == "log":
        JS.paint_log(P, S, Q, seed)
    elif m == "endgrain":
        JS.paint_endgrain(P, S, Q, isl, k)
    elif m == "plate_face":
        x, z = S, Q - g["plate_zc"]
        a, b = g["plate_a"], g["plate_b"]
        P.solid(TINT_BASE, ctl=1.0)
        edge = plate_edge_dist(x, z)                       # meters inside the 16-gon edge (an even border, no facets)
        P.over(np.clip(0.5 + (g["plate_rim"] - edge) * k, 0.0, 1.0), PLATE_SHEETING, ctl=0.0)    # white border
        letter = isl.key.split("_")[1]
        key = ("letter", letter)
        if key not in _TXT:
            _TXT[key] = text_image([(letter, g["letter_cap"], 0.0, 0.0, None)], 2 * a, 2 * b, 900, grow_m=g["stroke_m"])
        img, w, h = _TXT[key]
        P.over(sample(img, w, h, 2 * a, 2 * b, x, z), (INK, 0.0, 0.45), ctl=0.0)
    elif m == "rim":
        P.solid(PLATE_SHEETING)                           # the sheeting wraps the plate edge: opaque white, never tinted
    elif m == "board_face":
        bw, bh = g["board_w"], g["board_h"]
        x, z = S - g["px"], Q - g["board_zc"]
        P.solid(CHARCOAL)
        if "rules" not in _TXT:
            lines = [(RULES[0], 0.070, 0.0, 0.30, bw - 0.12)]
            for i, body in enumerate(RULES[1:]):
                lines.append((body, 0.034, 0.0, 0.14 - i * 0.090, bw - 0.12))
            _TXT["rules"] = text_image(lines, bw, bh, 600)
            _TXT["rules_head"] = text_image(lines[:1], bw, bh, 600)
        img, w, h = _TXT["rules"]
        head, _w, _h = _TXT["rules_head"]
        cov = sample(img, w, h, bw, bh, x, z)
        hc = sample(head, w, h, bw, bh, x, z)
        P.over(np.clip(cov - hc, 0, 1), (SHEETING[0], 0.0, 0.50))
        P.over(hc, (PARK_ORANGE, 0.0, 0.50))          # header in the park orange, painted (never tinted)
        # a thin orange rule under the header and a frame band
        P.over(TS._cov(np.maximum(np.abs(x) - (bw / 2 - 0.06), np.abs(z - 0.235) - 0.006), k), (PARK_ORANGE, 0.0, 0.5))
        edge = np.minimum(bw / 2.0 - np.abs(x), bh / 2.0 - np.abs(z))
        P.over(TS._cov(edge - 0.02, k), (tuple(c * 0.6 for c in CHARCOAL[0]), 0.0, 0.40))
    else:
        P.solid({"galv": GALV, "strap": STRAP, "charcoal": CHARCOAL}[m])
    return P


def gate_maps(prefab, B):
    A = GATE_TEX
    rng = np.random.default_rng(SEED + sum(map(ord, GATE_OWNER)))      # one shared set: the owner's seed
    lf = TS._lowfreq(rng)
    base = np.zeros((A, A, 4), np.float32)
    nrm = np.zeros((A, A, 4), np.float32)
    msk = np.zeros((A, A, 4), np.float32)
    ctl = np.zeros((A, A, 4), np.float32)
    base[..., :3] = 0.5
    nrm[..., 0] = nrm[..., 1] = 0.5
    nrm[..., 2] = nrm[..., 3] = 1.0
    for isl in B.islands:
        x0, y0, w, h, rot = isl.place
        s0, s1, q0, q1 = isl.ext
        k = isl.k
        PX, PY = np.meshgrid(np.arange(x0, x0 + w) + 0.5, np.arange(y0, y0 + h) + 0.5)
        if not rot:
            S, Q = s0 + (PX - x0 - TS.PAD) / k, q0 + (PY - y0 - TS.PAD) / k
        else:
            Q, S = q1 - (PX - x0 - TS.PAD) / k, s0 + (PY - y0 - TS.PAD) / k
        P = paint_gate_island(prefab, isl, S, Q, k)
        ys, xs = slice(y0, y0 + h), slice(x0, x0 + w)
        mott = np.zeros_like(lf[ys, xs]) if isl.mat in ("log", "endgrain") else lf[ys, xs]
        base[ys, xs, :3] = P.rgb * (1.0 + 0.02 * mott)[..., None]
        msk[ys, xs, 0] = P.metal
        msk[ys, xs, 3] = P.smooth + 0.03 * mott
        ctl[ys, xs, 1] = P.ctl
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


# --------------------------------------------------------------------------------------
# Sheet paint (numpy, array row = UV v)
# --------------------------------------------------------------------------------------

def periodic_field(ph, pw, Tu, Tv, lam_lo, lam_hi, falloff, seed):
    """Tileable noise (ph x pw texels over Tv x Tu meters) with physical wavelengths lam_lo..lam_hi m."""
    rng = np.random.default_rng(seed)
    fy = np.fft.fftfreq(ph) * ph / Tv
    fx = np.fft.fftfreq(pw) * pw / Tu
    FX, FY = np.meshgrid(fx, fy)
    f = np.hypot(FX, FY)
    amp = np.where((f >= 1.0 / lam_hi) & (f <= 1.0 / lam_lo), 1.0 / np.maximum(f, 1e-6) ** falloff, 0.0)
    n = np.real(np.fft.ifft2(amp * np.exp(1j * rng.uniform(0, 2 * np.pi, (ph, pw)))))
    pk = float(np.abs(n).max())
    return (n / pk if pk > 1e-12 else n).astype(np.float32)


def snow_swatch(ph, pw, seed):
    """(rgb, smooth, nu, nv) of one period of shaped snow: soft cut undulation, shovel-scale relief, fine grain, glints."""
    Tu, Tv = pw / SNOW_PPM, ph / SNOW_PPM
    und = periodic_field(ph, pw, Tu, Tv, 0.6, 3.0, 1.2, seed + 1)
    mid = periodic_field(ph, pw, Tu, Tv, 0.10, 0.45, 1.0, seed + 2)
    grain = periodic_field(ph, pw, Tu, Tv, 0.035, 0.09, 0.6, seed + 3)
    # corduroy: groomer ridges at a ~7 cm pitch running along u (the fall line), a slight wobble and a fading amplitude
    pitch = ph / max(1, round(ph / (CORD_PITCH * SNOW_PPM)))     # px, a whole number of ridges per period
    wob = periodic_field(ph, pw, Tu, Tv, 1.5, 5.0, 1.0, seed + 5)
    fade = np.clip(0.75 + 0.35 * periodic_field(ph, pw, Tu, Tv, 0.8, 4.0, 1.0, seed + 6), 0.3, 1.0)
    rows = np.arange(ph, dtype=np.float32)[:, None] + 0.5 + 0.8 * wob
    ridge = np.cos(2.0 * np.pi * rows / pitch)                   # +1 = crest
    cord = CORD_AMP * fade * ridge
    hgt = 0.018 * und + 0.005 * mid + 0.0012 * grain + cord      # meters
    d = 1.0 / SNOW_PPM
    dhu = (np.roll(hgt, -1, axis=1) - np.roll(hgt, 1, axis=1)) / (2 * d)
    dhv = (np.roll(hgt, -1, axis=0) - np.roll(hgt, 1, axis=0)) / (2 * d)
    nu, nv = -dhu, -dhv
    shade = 1.0 + 0.014 * und + 0.008 * grain - 0.012 * np.clip(-mid, 0, 1) + 0.007 * fade * ridge
    rgb = np.empty((ph, pw, 3), np.float32)
    for c in range(3):
        rgb[..., c] = SNOW_RGB[c] * shade
    rgb[..., 2] += 0.006 * np.clip(-und, 0, 1)                  # a cool hint in the hollows
    rng = np.random.default_rng(seed + 4)
    glint = (rng.random((ph // 2, pw // 2)) < 0.0035).repeat(2, 0).repeat(2, 1)   # 2 x 2 texel glints (mip-stable)
    smooth = SNOW_SMOOTH + 0.03 * grain
    smooth = np.where(glint, 0.80, smooth)
    return rgb, smooth.astype(np.float32), nu.astype(np.float32), nv.astype(np.float32)


class Canvas:
    def __init__(self, A):
        self.A = A
        self.base = np.zeros((A, A, 4), np.float32)
        self.nrm = np.zeros((A, A, 4), np.float32)
        self.msk = np.zeros((A, A, 4), np.float32)
        self.ctl = np.zeros((A, A, 4), np.float32)
        self.base[..., :3] = SNOW_RGB
        self.nrm[..., 0] = self.nrm[..., 1] = 0.5
        self.nrm[..., 2] = 1.0
        self.msk[..., 3] = SNOW_SMOOTH

    def put(self, rect, rgb, smooth, metal=0.0, nu=None, nv=None, ctl_r=None, ctl_g=None):
        x0, y0, w, h = rect
        ys, xs = slice(y0, y0 + h), slice(x0, x0 + w)
        self.base[ys, xs, :3] = rgb
        self.msk[ys, xs, 3] = smooth
        self.msk[ys, xs, 0] = metal
        if nu is not None:
            nz = np.sqrt(np.clip(1.0 - nu * nu - nv * nv, 0.0, 1.0))
            self.nrm[ys, xs, 0] = 0.5 + 0.5 * nu
            self.nrm[ys, xs, 1] = 0.5 + 0.5 * nv
            self.nrm[ys, xs, 2] = 0.5 + 0.5 * nz
        if ctl_r is not None:
            self.ctl[ys, xs, 0] = ctl_r
        if ctl_g is not None:
            self.ctl[ys, xs, 1] = ctl_g

    def dilate(self, rect, d=8):
        """Edge-replicate a region's border into its gutter (mip-safe margins)."""
        x0, y0, w, h = rect
        A = self.A
        for arr in (self.base, self.nrm, self.msk, self.ctl):
            for k in range(1, d + 1):
                if y0 - k >= 0:
                    arr[y0 - k, x0:x0 + w] = arr[y0, x0:x0 + w]
                if y0 + h - 1 + k < A:
                    arr[y0 + h - 1 + k, x0:x0 + w] = arr[y0 + h - 1, x0:x0 + w]
            y_lo, y_hi = max(0, y0 - d), min(A, y0 + h + d)
            for k in range(1, d + 1):
                if x0 - k >= 0:
                    arr[y_lo:y_hi, x0 - k] = arr[y_lo:y_hi, x0]
                if x0 + w - 1 + k < A:
                    arr[y_lo:y_hi, x0 + w - 1 + k] = arr[y_lo:y_hi, x0 + w - 1]

    def maps(self):
        for arr in (self.base, self.nrm, self.msk, self.ctl):
            np.clip(arr, 0.0, 1.0, out=arr)
        self.base[..., 3] = 1.0
        self.nrm[..., 3] = 1.0
        self.msk[..., 1] = self.msk[..., 2] = 0.0
        self.ctl[..., 2] = self.ctl[..., 3] = 0.0
        return {"BaseColor": (self.base, False), "Normal": (self.nrm, True), "MaskMap": (self.msk, True),
                "ControlMask": (self.ctl, True)}


def _rows(h, w):
    return np.meshgrid(np.arange(w) + 0.5, np.arange(h) + 0.5)


def paint_snow_region(C, sheet, seed):
    sh = SHEETS[sheet]
    x0, y0, w, h = sh["regions"]["snow"]
    pw, ph = sh["period"]
    rgb, sm, nu, nv = snow_swatch(ph, pw, seed)
    C.put((x0, y0, w, h), np.tile(rgb, (h // ph, w // pw, 1)), np.tile(sm, (h // ph, w // pw)),
          nu=np.tile(nu, (h // ph, w // pw)), nv=np.tile(nv, (h // ph, w // pw)), ctl_r=0.0, ctl_g=0.0)
    C.dilate((x0, y0, w, h))
    return rgb, sm, nu, nv


def paint_snow_sheet():
    sh = SHEETS["snow"]
    C = Canvas(sh["A"])
    rgb, sm, nu, nv = paint_snow_region(C, "snow", SEED)
    pw, ph = sh["period"]
    # dye band: the swatch's top rows, blue mixed in with a sprayed edge
    x0, y0, w, h = sh["regions"]["dye"]
    pad = sh["dye_pad"]
    X, Y = _rows(h, w)
    q = (Y - pad) / SNOW_PPM                                      # band-local meters
    s = X / SNOW_PPM
    blot = periodic_field(h, pw, pw / SNOW_PPM, h / SNOW_PPM, 0.04, 0.5, 0.8, SEED + 9)
    blot = np.tile(blot, (1, w // pw))[:h]
    edge = np.minimum(q, DYE_W - q) + 0.035 * blot                # meters inside the band (ragged spray edge)
    cov = np.clip(edge / 0.05 + 0.5, 0.0, 1.0) * (0.86 + 0.10 * blot)
    snow_rgb = np.tile(rgb[:h], (1, w // pw, 1))
    dye_rgb = snow_rgb * (1 - cov[..., None]) + np.asarray(DYE_RGB, np.float32) * cov[..., None] * \
        (snow_rgb / np.asarray(SNOW_RGB, np.float32))
    C.put((x0, y0, w, h), dye_rgb, np.tile(sm[:h], (1, w // pw)) * (1 - 0.3 * cov), nu=np.tile(nu[:h], (1, w // pw)),
          nv=np.tile(nv[:h], (1, w // pw)), ctl_r=0.0, ctl_g=0.0)
    C.dilate((x0, y0, w, h))
    # stake strip: orange (slot 2) with a reflective band; u = height from the stake foot (the strip lies along u)
    x0, y0, w, h = sh["regions"]["stake"]
    z1 = STAKE["sink"] + STAKE["up"]
    X, Y = _rows(h, w)
    uz = (X - 4) / (w - 8) * z1
    band = (uz > z1 - 0.32) & (uz < z1 - 0.22)
    rgbs = np.where(band[..., None], np.asarray(REFLECT[0], np.float32), np.asarray(TINT_BASE[0], np.float32))
    C.put((x0, y0, w, h), rgbs, np.where(band, REFLECT[2], 0.50), ctl_r=0.0, ctl_g=np.where(band, 0.0, 1.0))
    C.dilate((x0, y0, w, h), d=4)
    # pipe lip dye: the park blue at ~75 % saturation (a long pipe lip reads loud at full strength); u = along (stretched per
    # row), v = across the 0.35 m band, a sprayed edge each side
    x0, y0, w, h = sh["regions"]["pipe_dye"]
    X, Y = _rows(h, w)
    qd = (Y - 4) / (h - 8) * PIPE["dye"]
    noise = periodic_field(h, w, 6.0, 0.36, 0.08, 1.0, 0.8, SEED + 10)
    cov = np.clip((np.minimum(qd, PIPE["dye"] - qd) + 0.02 * noise) / 0.04 + 0.5, 0.0, 1.0) * (0.84 + 0.08 * noise)
    dye = np.asarray(DYE_RGB, np.float32)
    lum = float(dye @ np.asarray((0.2126, 0.7152, 0.0722), np.float32))
    dye = lum + 0.75 * (dye - lum)
    srgb = np.asarray(SNOW_RGB, np.float32) * (1.0 + 0.01 * noise)[..., None]
    C.put((x0, y0, w, h), srgb * (1 - cov[..., None]) + dye * cov[..., None], SNOW_SMOOTH * (1 - 0.3 * cov), ctl_r=0.0,
          ctl_g=0.0)
    C.dilate((x0, y0, w, h), d=4)
    return C.maps()


def paint_hw_sheet():
    sh = SHEETS["hw"]
    C = Canvas(sh["A"])
    rgb, sm, _nu, _nv = paint_snow_region(C, "hw", SEED + 50)
    rng = np.random.default_rng(SEED + 51)
    # tube strip: u = angle from the bottom (0 .. 1), v = along. Slot 1 paint, a bare grind strip on top (u 0.36 - 0.64)
    x0, y0, w, h = sh["regions"]["tube"]
    X, Y = _rows(h, w)
    u = (X - 4) / (w - 8)
    bare = np.clip((0.14 - np.abs(u - 0.5)) * (w - 8) + 0.5, 0.0, 1.0)
    scratch = periodic_field(h, w, 1.0, 1.0, 0.012, 0.05, 0.5, SEED + 52)          # streaks run along v
    scratch = 0.5 + 0.5 * np.repeat(scratch[:1], h, axis=0)
    paint = np.asarray(PAINT_BASE[0], np.float32) * (1.0 + 0.02 * periodic_field(h, w, 1, 1, 0.1, 0.6, 1, SEED + 53))[..., None]
    steel = np.asarray(GRIND[0], np.float32) * (0.92 + 0.10 * scratch)[..., None]
    C.put((x0, y0, w, h), paint * (1 - bare[..., None]) + steel * bare[..., None],
          PAINT_BASE[2] * (1 - bare) + (GRIND[2] - 0.08 * scratch) * bare, metal=bare, ctl_r=1.0 - bare, ctl_g=0.0)
    C.dilate((x0, y0, w, h))
    # plain slot 1 paint (legs, box top rails, ends, rail caps)
    x0, y0, w, h = sh["regions"]["paint"]
    mott = periodic_field(h, w, 1, 1, 0.1, 0.6, 1, SEED + 54)
    C.put((x0, y0, w, h), np.asarray(PAINT_BASE[0], np.float32) * (1.0 + 0.02 * mott)[..., None], PAINT_BASE[2] + 0.02 * mott,
          ctl_r=1.0, ctl_g=0.0)
    C.dilate((x0, y0, w, h))
    # galvanized coping and side band: mottle plus bright lengthwise scuffs where edges are ridden (u = along)
    x0, y0, w, h = sh["regions"]["galv"]
    mott = periodic_field(h, w, 1, 1, 0.1, 0.6, 1, SEED + 55)
    sc = periodic_field(h, w, 1, 1, 0.01, 0.05, 0.4, SEED + 57)
    scuff = np.clip((np.repeat(sc[:, :1], w, axis=1) - 0.35) * 4.0, 0, 1)
    C.put((x0, y0, w, h), np.asarray(GALV[0], np.float32) * (1.0 + 0.03 * mott + 0.10 * scuff)[..., None],
          GALV[2] + 0.03 * mott + 0.10 * scuff, metal=1.0, ctl_r=0.0, ctl_g=0.0)
    C.dilate((x0, y0, w, h))
    # plastic top: u along the box (wear streaks run along), v across; two cross seams split it into three sheets
    x0, y0, w, h = sh["regions"]["plastic"]
    st = periodic_field(h, w, 1, 1, 0.02, 0.08, 0.5, SEED + 56)
    streak = 0.5 + 0.5 * np.repeat(st[:, :1], w, axis=1)
    wear = np.clip((streak - 0.55) * 3.0, 0, 1) * 0.6
    X, _Y = _rows(h, w)
    sfrac = (X - 4) / (w - 8)
    seam = np.zeros_like(sfrac)
    nsu = np.zeros_like(sfrac)
    for c in (1.0 / 3.0, 2.0 / 3.0):
        dpx = (sfrac - c) * (w - 8)
        seam = np.maximum(seam, np.clip(1.6 - np.abs(dpx), 0.0, 1.0))
        nsu += np.where(np.abs(dpx) < 2.5, -0.35 * np.sign(dpx), 0.0)
    rgbt = np.asarray(PLASTIC_TOP[0], np.float32) * (1.0 + 0.9 * wear)[..., None] * (1.0 - 0.55 * seam)[..., None]
    C.put((x0, y0, w, h), rgbt, PLASTIC_TOP[2] - 0.12 * wear, nu=nsu, nv=np.zeros_like(nsu), ctl_r=0.0, ctl_g=0.0)
    C.dilate((x0, y0, w, h))
    # side panel: slot 2 tint with slot 1 steel uprights and a kick band at the foot (s = 0 .. BOX_LEN along u)
    x0, y0, w, h = sh["regions"]["panel"]
    X, Y = _rows(h, w)
    s = (X - 4) / (w - 8) * BOX_LEN
    kpx = (w - 8) / BOX_LEN
    up = np.zeros_like(s)
    for c in BOX_UPRIGHTS:
        up = np.maximum(up, np.clip((0.03 - np.abs(s - c)) * kpx + 0.5, 0.0, 1.0))
    kick = np.clip(((h - 8) * 0.10 - (Y - 4)) + 0.5, 0.0, 1.0)
    steel = np.maximum(up, kick)
    rgbp = np.asarray(TINT_BASE[0], np.float32) * (1 - steel[..., None]) + np.asarray(PAINT_BASE[0], np.float32) * steel[..., None]
    C.put((x0, y0, w, h), rgbp, 0.50 - 0.1 * steel, ctl_r=steel, ctl_g=1.0 - steel)
    C.dilate((x0, y0, w, h))
    x0, y0, w, h = sh["regions"]["spare"]
    C.put((x0, y0, w, h), np.asarray(PAINT_BASE[0], np.float32), PAINT_BASE[2], ctl_r=1.0, ctl_g=0.0)
    return C.maps()


def write_sheet(sheet, asset_dir, name):
    maps = paint_snow_sheet() if sheet == "snow" else paint_hw_sheet()
    A = SHEETS[sheet]["A"]
    for suffix, (arr, is_data) in maps.items():
        cs2_asset._write_png_raw(os.path.join(asset_dir, f"{name}_{suffix}.png"), f"{name}_{suffix}", arr, A, is_data)
    return list(maps)


# --------------------------------------------------------------------------------------
# Build, contracts, export
# --------------------------------------------------------------------------------------

BUILDERS = {"kicker": build_kicker, "rail": build_rail, "box": build_box, "pipe": build_pipe}


def build_asset(prefab):
    kind = ASSETS[prefab]["kind"]
    if kind == "gate":
        obj, B, g = gate_object(prefab)
        return obj, {"gate_build": B, "pack_scale": g}
    G = BUILDERS[kind](prefab)
    obj = geo_object(G)
    finish_object(obj, SHADE_DEG)
    return obj, {"notes": G.notes}


def contracts(prefab, obj, info):
    spec = ASSETS[prefab]
    kind = spec["kind"]
    fails = []
    me = obj.data
    tris = cs2_asset.tri_count(obj)
    cap = cap_of(prefab)
    if tris > cap:
        fails.append(f"tris {tris} > cap {cap}")
    co = np.array([v.co[:] for v in me.vertices])
    lo, hi = co.min(axis=0), co.max(axis=0)
    A = GATE_TEX if kind == "gate" else SHEETS[spec["sheet"]]["A"]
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
    above = co[co[:, 2] > 0.01]
    facts = {}
    if kind in ("kicker", "rail", "box"):
        Lf, Wf = info["notes"]["footprint_m"]
        if above[:, 1].min() < -1e-4 or above[:, 1].max() > Lf + 1e-4:
            fails.append(f"above-grade y {above[:, 1].min():.3f}..{above[:, 1].max():.3f} outside 0..{Lf}")
        if np.abs(above[:, 0]).max() > Wf / 2 + 1e-4:
            fails.append(f"above-grade |x| {np.abs(above[:, 0]).max():.3f} > {Wf / 2}")
        if lo[2] < -SKIRT_DOWN - 1e-4:
            fails.append(f"min z {lo[2]:.3f} below the skirt")
        facts = {"above_grade_y": [round(float(above[:, 1].min()), 3), round(float(above[:, 1].max()), 3)],
                 "above_grade_halfwidth": round(float(np.abs(above[:, 0]).max()), 3)}
    if kind == "kicker":
        d = KICKERS[spec["size"]]
        if abs(hi[2] - d["H"] - STAKE["up"]) > 1e-3:
            fails.append(f"stake top {hi[2]:.3f} != lip + {STAKE['up']}")
        body = co[co[:, 2] < d["H"] + 0.05]                       # all but the stake tops (stake feet sit 0.2 m down)
        if not 0.0 <= d["H"] - body[:, 2].max() < 0.08:          # the rounded crest sits a few cm under the design lip
            fails.append(f"snow top {body[:, 2].max():.3f} != lip {d['H']}")
    if kind == "pipe":
        if lo[2] < -PIPE_SKIRT_DOWN - 1e-4 or abs(hi[2] - PIPE["R"] - PIPE["vert"]) > 1e-3:
            fails.append(f"pipe z range {lo[2]:.3f}..{hi[2]:.3f}")
        if np.abs(above[:, 0]).min() < PIPE["half_flat"] - 1e-3:
            fails.append("a wall stands on the pipe floor")
    if kind == "gate":
        if abs(lo[2] + GATE["sink"]) > 1e-4:
            fails.append(f"post foot {lo[2]:.4f} != -sink")
        if GATE["plate_zc"] - GATE["plate_b"] < 2.25:
            fails.append("plate lower than 2.25 m (skier clearance)")
    if fails:
        raise RuntimeError(f"{obj.name}: contracts FAILED: " + "; ".join(fails))
    out = {"tris": tris, "cap": cap, "verts": len(me.vertices), "faces": len(me.polygons),
           "bounds_blender_m": [[round(float(v), 4) for v in lo], [round(float(v), 4) for v in hi]]}
    out.update(facts)
    print(f"[park_features] {obj.name}: contracts hold, {tris} tris (cap {cap}), bounds "
          f"{(hi - lo).round(2).tolist()} m")
    return out


def code_contract(prefab, info):
    spec = ASSETS[prefab]
    kind = spec["kind"]
    if kind == "gate":
        return {"origin": "grade at the gate center", "readable": "prefab +Z (turn it uphill)", "posts_sink_m": GATE["sink"],
                "clear_width_m": round(2 * (GATE["px"] - GATE["r"]), 3), "plate_bottom_m": GATE["plate_zc"] - GATE["plate_b"],
                "letter": spec["letter"], "footprint_m": [round(2 * (GATE["px"] + GATE["over"] + GATE["beam_r"]), 3), 0.4]}
    n = info["notes"]
    c = {"origin": "takeoff start on the feature lane (lateral 0), at grade",
         "frame": "prefab +Z = uphill (the sign rule); the feature runs to prefab z = -L",
         "pitch": "least-squares line of 5 terrain samples over prefab z in [-L, 0] (design 2.2)",
         "skirt_m": [PIPE_SKIRT_OUT, PIPE_SKIRT_DOWN] if kind == "pipe" else [SKIRT_OUT, SKIRT_DOWN]}
    c.update({k: v for k, v in n.items()})
    c["footprint_note"] = "[L, W] m: W = the true width at grade (apron ends), no fixed lane width in the art"
    c["min_trail_width_rule"] = f"T355c: footprint W + 2 x {WALL_CLEAR_M} m wall clearance"
    c["grade_pct_note"] = "[min, max] spine grade (%) for this feature: below the min a rider cannot carry the speed"
    c["ride_frame_note"] = "y values = distance downhill from the origin (prefab z = -y), heights above the pitched plane"
    return c


def export_one(prefab, out_root, views_dir=None, args=None):
    name = mesh_name(prefab)
    asset_dir = os.path.join(os.path.abspath(out_root), name)
    os.makedirs(asset_dir, exist_ok=True)
    for f in os.listdir(asset_dir):
        pth = os.path.join(asset_dir, f)
        if os.path.isfile(pth) and (f.startswith(name) or f == "settings.json"):
            os.remove(pth)
    obj, info = build_asset(prefab)
    held = contracts(prefab, obj, info)
    lods = cs2_asset.finish_with_lods(obj, name, build=LODS_V1, label=f"[park_features] {name}",
                                      ratios=PIPE_LOD_RATIOS if ASSETS[prefab]["kind"] == "pipe" else None)
    if ASSETS[prefab]["kind"] == "pipe" and len(lods) > 1:
        undye(lods[1])
    sup = tuple(range(1, len(lods) + 1))
    sheet = sheet_of(prefab)
    if sheet is None and prefab == GATE_OWNER:
        maps = gate_maps(prefab, info["gate_build"])
        for suffix, (arr, is_data) in maps.items():
            cs2_asset._write_png_raw(os.path.join(asset_dir, f"{name}_{suffix}.png"), f"{name}_{suffix}", arr, GATE_TEX,
                                     is_data)
        cs2_asset.write_settings(asset_dir, name, supplied_lods=sup)
        tex_dir, tex_name, A, tex = asset_dir, name, GATE_TEX, "gate set OWNER (S / M / L plate cells)"
    elif sheet is None:
        own = mesh_name(GATE_OWNER)
        cs2_asset.write_settings(asset_dir, name, supplied_lods=sup, shared_from=f"../{own}/{own}", sharer_lods=True)
        tex_dir, tex_name, A = os.path.join(os.path.dirname(asset_dir), own), own, GATE_TEX
        tex = f"gate set sharer of {own}"
    elif SHEETS[sheet]["owner"] == prefab:
        write_sheet(sheet, asset_dir, name)
        cs2_asset.write_settings(asset_dir, name, supplied_lods=sup)
        tex_dir, tex_name, A, tex = asset_dir, name, SHEETS[sheet]["A"], f"{sheet} sheet OWNER"
    else:
        own = owner_mesh(sheet)
        cs2_asset.write_settings(asset_dir, name, supplied_lods=sup, shared_from=f"../{own}/{own}", sharer_lods=True)
        tex_dir, tex_name, A = os.path.join(os.path.dirname(asset_dir), own), own, SHEETS[sheet]["A"]
        tex = f"{sheet} sheet sharer of {own}"
    cs2_asset.export_fbx(obj, os.path.join(asset_dir, f"{name}.fbx"))
    for k, lo in enumerate(lods, start=1):
        cs2_asset.export_fbx(lo, os.path.join(asset_dir, f"{name}_LOD{k}.fbx"))
        bpy.data.objects.remove(lo, do_unlink=True)
    vspec = {"kind": "prop", "lod0_cap": held["cap"], "min_texture": 512, "expected_lods": (0,)}
    findings, summary = cs2_validate.validate_asset_folder_ex(asset_dir, name, vspec)
    findings = list(findings) + list(cs2_validate.validate_mesh(obj, kind="skirted"))
    errors = [f for f in findings if f[0] == "ERROR"]
    warns = [f for f in findings if f[0] == "WARN"]
    for f in errors + warns:
        print(f"[park_features] {name} {f[0]} {f[1]}: {f[2]}")
    if errors:
        raise RuntimeError(f"{name}: validation errors: {errors}")
    dens = sorted(r["px_per_m"] for r in cs2_validate.part_density(obj.data, A, units_per_m=1.0) if r["area_m2"] >= 0.05)
    data = {
        "generator": "assets/blender/park_features.py", "args": list(args or []), "ticket": f"T355 A1 art {LETTER}",
        "kind": "prop (stood by the T355c park system, never saved)", "object_prefab": prefab,
        "mesh_prefab": f"{name} Mesh", "tris": {"LOD0": held["tris"]}, "lod0_cap": held["cap"], "lods": "LOD0 only",
        "texture": tex, "texture_px": A, "bounds_m": JS.bounds_prefab(obj), "contracts": held,
        "px_per_m_parts": {"min": round(dens[0], 1), "median": round(dens[len(dens) // 2], 1)} if dens else None,
        "code_contract": code_contract(prefab, info), "color_properties_surgery": color_properties(prefab),
        "validation": {"errors": 0, "warnings": len(warns), "warn_list": [f"{c}: {m}" for _l, c, m in warns]},
    }
    if views_dir:
        data["views"] = views(prefab, obj, tex_dir, tex_name, views_dir)
    cs2_validate.write_manifest(asset_dir, name, data)
    print(f"[park_features] exported {asset_dir}: {held['tris']} tris, {tex}, 0 errors / {len(warns)} warnings")
    return asset_dir, obj, data, (tex_dir, tex_name)


def color_properties(prefab):
    spec = ASSETS[prefab]
    rows = None
    if spec["kind"] == "box":
        rows = PANEL_ROWS
    elif spec["kind"] in ("kicker", "gate"):
        rows = ORANGE_ROWS
    out = {"slot1_default": list(SLOT1_DEFAULT) if spec["kind"] in ("rail", "box") else None}
    if rows:
        out.update({"slot": "G = slot 2 = m_Colors[1]", "rows_srgb": [
            {"row": i, "name": n, "m_Colors": [list(SLOT1_DEFAULT) + [1], list(c) + [1], [1, 1, 1, 1]]}
            for i, (n, c) in enumerate(rows)], "pick": "by seed (TrailSignSystem.SeedOf idiom)" if len(rows) > 1 else
            "one row"})
    return out


def default_tint(prefab):
    spec = ASSETS[prefab]
    t = {"R": TS.srgb_to_linear(SLOT1_DEFAULT)}
    if spec["kind"] == "box":
        t["G"] = TS.srgb_to_linear(PANEL_ROWS[0][1])
    else:
        t["G"] = TS.srgb_to_linear(PARK_ORANGE)
    return t


# --------------------------------------------------------------------------------------
# Previews: per-asset views from all angles, then the scene shots
# --------------------------------------------------------------------------------------

VIEW_DIRS = (("three_quarter", (0.9, -1.1, 0.55)), ("front", (0.0, -1.0, 0.18)), ("back", (0.0, 1.0, 0.18)),
             ("left", (-1.0, 0.0, 0.15)), ("right", (1.0, 0.0, 0.15)), ("top", (0.02, -0.05, 1.0)))


def _grid(paths, cols, out):
    import cs2_preview as P
    imgs = [P._load_rgba(p) for p in paths]
    h, w = imgs[0].shape[:2]
    rows = (len(imgs) + cols - 1) // cols
    sheet = np.ones((rows * h + (rows - 1) * 6, cols * w + (cols - 1) * 6, 4), np.float32)
    for i, im in enumerate(imgs):
        r, c = divmod(i, cols)
        sheet[r * (h + 6): r * (h + 6) + h, c * (w + 6): c * (w + 6) + w] = im
    P._write_rgba(out, sheet)
    return out


def views(prefab, obj, tex_dir, tex_name, out_dir):
    """front / back / left / right / top / three-quarter of one asset (front = the uphill face, prefab +Z)."""
    import cs2_preview as P
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    rig = P._Rig(obj, None)
    paths = []
    try:
        cam = P._make_camera(rig)
        _w, _sun = P._make_world(rig, **P.NOON)
        gnd = P._make_ground(rig)
        ext = max(obj.dimensions) * 6.0              # the ground runs past every view edge (no dark skirt underside)
        gnd.scale = (max(1.0, ext / P.GROUND_SIZE_M),) * 2 + (1.0,)
        P._assign(obj, P._pbr_material(rig, tex_dir, tex_name, default_tint(prefab)))
        res = (900, 640)
        for vname, vdir in VIEW_DIRS:
            rig.scene.render.resolution_x, rig.scene.render.resolution_y = res
            P._frame(cam, obj, vdir, res)
            p = os.path.join(out_dir, f"{mesh_name(prefab)}_{vname}.png")
            paths.append(P._render(rig, p, engine="EEVEE"))
    finally:
        rig.restore()
    sheet = _grid(paths, 3, os.path.join(out_dir, f"{mesh_name(prefab)}_views.png"))
    print(f"[park_features] views -> {sheet}")
    return [os.path.basename(p) for p in paths] + [os.path.basename(sheet)]


def load_context(ctx_dir):
    """Local scale and comparison references (decoded from the installed game, never committed): Male_body.obj (a vanilla
    citizen, bind pose), SkateParkRail01 / 02 and SkateParkBox01 / 02 (_uv.obj + _base.png, the shared vanilla atlas,
    untinted). Returns {key: (mesh, label)}."""
    out = {}
    if not ctx_dir:
        return out
    for key, fn, tex in (("person", "Male_body.obj", None),
                         ("SkateParkRail01", "SkateParkRail01_uv.obj", "SkateParkRail01_base.png"),
                         ("SkateParkRail02", "SkateParkRail02_uv.obj", "SkateParkRail02_base.png"),
                         ("SkateParkBox01", "SkateParkBox01_uv.obj", "SkateParkBox01_base.png"),
                         ("SkateParkBox02", "SkateParkBox02_uv.obj", "SkateParkBox02_base.png")):
        p = os.path.join(ctx_dir, fn)
        if not os.path.exists(p):
            continue
        before = set(bpy.data.objects)
        bpy.ops.wm.obj_import(filepath=p, forward_axis="Y", up_axis="Z")
        new = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]
        if not new:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        for o in new:
            o.select_set(True)
        bpy.context.view_layer.objects.active = new[0]
        if len(new) > 1:
            bpy.ops.object.join()
        o = bpy.context.active_object
        for poly in o.data.polygons:
            poly.use_smooth = True
        mat = bpy.data.materials.new(f"A1ctx_{key}")
        mat.use_nodes = True
        bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        bsdf.inputs["Roughness"].default_value = 0.75
        if tex and os.path.exists(os.path.join(ctx_dir, tex)):
            node = mat.node_tree.nodes.new("ShaderNodeTexImage")
            node.image = bpy.data.images.load(os.path.join(ctx_dir, tex))
            mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
        else:
            bsdf.inputs["Base Color"].default_value = (0.05, 0.07, 0.11, 1.0)      # a dark ski suit
        o.data.materials.clear()
        o.data.materials.append(mat)
        o.hide_render = True
        out[key] = (o.data, "vanilla citizen (Male_body)" if key == "person" else f"vanilla {key} (base color, untinted)")
    return out


def shots(built, out_dir, ctx_dir=None, samples=None):
    """`built`: {prefab: (obj, tex_dir, tex_name)}. Renders ParkArt<LETTER>_*.png: lineup, scale close-ups, the park on a slope
    at 30 / 60 / 120 m, the halfpipe, the vanilla stand-in comparison."""
    import cs2_preview as P
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    ctx = load_context(ctx_dir)
    first = next(iter(built.values()))[0]
    rig = P._Rig(first, samples)
    first.hide_render = True
    written = []
    meshes = {}
    caps = {}

    def mesh_for(prefab):
        if prefab not in meshes:
            obj, tdir, tname = built[prefab]
            me = rig.track_data(bpy.data.meshes, obj.data.copy())
            me.materials.clear()
            me.materials.append(P._pbr_material(rig, tdir, tname, default_tint(prefab), mat_name=f"Park{LETTER}_{prefab}"))
            meshes[prefab] = me
        return meshes[prefab]

    def link(name, data, mw):
        o = rig.track(bpy.data.objects.new(f"K_{name}_{len(rig.objects)}", data))
        bpy.context.collection.objects.link(o)
        o.matrix_world = mw
        o.hide_render = True
        return o

    def inst(prefab, mw):
        return [link(prefab, mesh_for(prefab), mw)] if prefab in built else []

    def context(key, mw):
        return [link(f"ctx_{key}", ctx[key][0], mw)] if key in ctx else []

    def T(x, y, z):
        return M.Translation((x, y, z))

    def Rz(deg):
        return M.Rotation(math.radians(deg), 4, "Z")

    def Rx(deg):
        return M.Rotation(math.radians(deg), 4, "X")

    def caption(textline, slot=0):
        if textline not in caps:
            cu = rig.track_data(bpy.data.curves, bpy.data.curves.new(f"KT_cap{len(caps)}", type="FONT"))
            cu.body = textline
            cu.size = 0.026
            mat = JS._txt_mat(rig, (0.0, 0.0, 0.0), f"Park{LETTER}_caption{len(caps)}", emit=(1.0, 0.85, 0.2))
            cu.materials.append(mat)
            o = rig.track(bpy.data.objects.new(f"K_caption{len(caps)}", cu))
            bpy.context.collection.objects.link(o)
            o.parent = cam
            caps[textline] = (o, slot)
        caps[textline] = (caps[textline][0], slot)
        return [caps[textline][0]]

    try:
        cam = P._make_camera(rig)
        _w, sun = P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        sc = rig.scene

        def shot(label, group, target, direction, distance, res, ground_mw=None, ground_scale=8.0):
            for o in rig.objects:
                if o.name.startswith("K_"):
                    o.hide_render = o not in group
            ground.matrix_world = (ground_mw or M.Identity(4)) @ M.Scale(ground_scale, 4)
            aspect = res[0] / res[1]
            half = math.tan(math.radians(P.VERTICAL_FOV_DEG) / 2.0)
            s_ = min(1.0, aspect / 1.78)
            for o, slot in caps.values():
                o.location = (-half * aspect + 0.02, -half + 0.02 + slot * 0.036 * s_, -1.0)
                o.scale = (s_, s_, s_)
            sc.render.resolution_x, sc.render.resolution_y = res
            P._aim(cam, target, direction, distance)
            path = os.path.join(out_dir, f"ParkArt{LETTER}_{label}.png")
            written.append(P._render(rig, path, engine="EEVEE"))
            print(f"[park_features] shot -> {path}")

        I = M.Identity(4)
        # --- lineup (everything but the pipe), person for scale ------------------------------------------------------
        line, x = [], 0.0
        for pn, wdt in (("SkiParkGateS", 3.0), ("SkiParkGateM", 3.0), ("SkiParkGateL", 3.0), ("SkiParkBox", 4.0),
                        ("SkiParkBoxWide", 5.0), ("SkiParkRailFlat", 4.0), ("SkiParkRailKink", 4.0), ("SkiParkKickerS", 8.0),
                        ("SkiParkKickerM", 11.0), ("SkiParkKickerL", 16.0)):
            if pn in built:
                x += wdt / 2 + 1.0
                line += inst(pn, T(x, 0.0, 0.0))
                x += wdt / 2 + 1.0
        line += context("person", T(-1.0, -1.5, 0.0))
        shot("lineup", line + caption("Gate S M L, box, wide box, rail, kinked rail, kicker S M L. A vanilla citizen stands at the left."),
             (x / 2, 18.0, 1.0), (0.45, -1.0, 0.55), 0.95 * x, (2400, 1100))
        shot("lineup_side", line, (x / 2, 20.0, 1.0), (1.0, -0.15, 0.25), 0.9 * x, (2400, 1000))

        # --- scale close-ups -------------------------------------------------------------------------------------------
        tbl = {k: kicker_profile(k)[1]["table"] for k in KICKERS}          # people stand on the table (y0, y1, z)
        for pn, tgt, dirn, dist, ppos in (("SkiParkRailFlat", (0, 5.0, 0.6), (0.9, -0.7, 0.35), 7.5, (1.9, 4.4, 0.0)),
                                          ("SkiParkRailKink", (0, 6.0, 0.6), (-0.9, -0.6, 0.35), 8.5, (-1.9, 6.4, 0.0)),
                                          ("SkiParkBox", (0, 4.5, 0.4), (0.9, -0.7, 0.4), 7.0, (1.7, 4.0, 0.0)),
                                          ("SkiParkBoxWide", (0, 4.5, 0.4), (0.9, -0.7, 0.4), 7.5, (2.2, 4.0, 0.0)),
                                          ("SkiParkKickerS", (0, 6.0, 0.6), (0.9, -0.6, 0.4), 15.0, (4.4, 5.5, 0.0)),
                                          ("SkiParkKickerM", (0, 11.0, 1.0), (0.9, -0.5, 0.45), 26.0,
                                           (0.0, tbl["M"][0] + 1.0, tbl["M"][2])),
                                          ("SkiParkKickerL", (0, 17.0, 1.4), (0.9, -0.5, 0.45), 38.0,
                                           (0.0, tbl["L"][0] + 1.5, tbl["L"][2])),
                                          ("SkiParkGateM", (0, 0, 1.8), (0.4, -1.0, 0.12), 6.0, (0.3, -1.2, 0.0))):
            if pn in built:
                g = inst(pn, I) + context("person", T(*ppos) @ Rz(-20.0))
                shot(f"{pn}_scale", g, tgt, dirn, dist, (1600, 1000))
        if "SkiParkGateM" in built:
            g = inst("SkiParkGateM", I)
            shot("gate_plate_detail", g, (0.0, 0.0, 2.6), (0.25, -1.0, 0.05), 1.6, (1200, 900))
            shot("gate_board_detail", g, (GATE["px"], -0.2, GATE["board_zc"]), (0.2, -1.0, 0.05), 1.4, (1100, 1100))
            shot("gate_back", g, (0.0, 0.0, 2.2), (-0.3, 1.0, 0.1), 5.5, (1300, 1000))
        if "SkiParkKickerM" in built:
            g = inst("SkiParkKickerM", I)
            shot("kickerM_lip_detail", g, (0.0, 6.5, 1.6), (0.7, -1.0, 0.45), 6.0, (1400, 1000))
            shot("kickerM_profile", g + context("person", T(0.0, tbl["M"][0] + 1.0, tbl["M"][2]) @ Rz(-90.0)), (0.0, 15.0, 1.4), (1.0, 0.0, -0.045), 24.0,
                 (2200, 800))
        if "SkiParkRailFlat" in built:
            g = inst("SkiParkRailFlat", I)
            shot("rail_hardware_detail", g, (0.0, 5.6, 0.6), (0.7, -0.6, 0.5), 2.2, (1300, 1000))

        # --- the halfpipe ---------------------------------------------------------------------------------------------
        if "SkiParkPipe" in built:
            g = inst("SkiParkPipe", I) + context("person", T(0.0, 60.0, 0.0)) + context("person", T(PIPE["half_flat"] + PIPE["R"] + 0.8, 64.0, PIPE["R"] + PIPE["vert"]) @ Rz(80.0))
            shot("pipe_drop_in", g, (0.0, 40.0, 2.0), (0.0, -1.0, 0.35), 45.0, (1920, 1080))
            shot("pipe_three_quarter", g, (0.0, 55.0, 2.0), (0.8, -0.9, 0.6), 75.0, (1920, 1080))
            shot("pipe_inside", g, (0.0, 62.0, 2.5), (0.05, -1.0, 0.12), 16.0, (1920, 1080))
            shot("pipe_wall_person", g, (9.0, 63.0, 4.6), (-1.0, -0.25, 0.22), 13.0, (1600, 1000))
            shot("pipe_end_taper", g, (0.0, 112.0, 2.0), (0.5, 1.0, 0.35), 32.0, (1920, 1080))
            shot("pipe_section", g, (0.0, 60.0, 2.5), (0.0, 1.0, 0.0), 34.0, (2200, 900))

        # --- the park on a slope: 18 deg, travel = +Y goes downhill; game camera distances ---------------------------
        slope = Rx(-18.0)
        run = [("SkiParkGateL", 11.0, -4.0), ("SkiParkKickerS", 0.0, 6.0), ("SkiParkBox", 0.0, 34.0),
               ("SkiParkRailFlat", 0.0, 54.0), ("SkiParkKickerM", 0.0, 76.0), ("SkiParkRailKink", -5.0, 120.0),
               ("SkiParkBoxWide", 5.0, 120.0), ("SkiParkKickerL", 0.0, 144.0)]
        park = []

        def upright(px, py):                             # a point on the slope, no rotation (signs and people stand plumb)
            return T(*(slope @ V((px, py, 0.0))))

        for pn, px, py in run:
            # features pitch with the slope (design 2.2); the gate is a sign and stands plumb, facing uphill
            park += inst(pn, upright(px, py) if pn.startswith("SkiParkGate") else slope @ T(px, py, 0.0))
        if "SkiParkPipe" in built:
            park += inst("SkiParkPipe", slope @ T(-40.0, 20.0, 0.0))
        for px, py in ((2.5, 30.0), (-3.0, 70.0), (13.8, -6.5), (7.5, 104.0)):
            park += context("person", upright(px, py) @ Rz(-20.0))
        line_tgt = slope @ V((0.0, 75.0, 0.0))
        for dist in (30, 60, 120):
            shot(f"park_{dist}m", park, line_tgt, (0.45, 1.0, 1.1), float(dist), (1920, 1080), ground_mw=slope,
                 ground_scale=10.0)
        shot("park_30m_kickers", park, slope @ V((0.0, 12.0, 0.0)), (0.55, 0.8, 0.9), 30.0, (1920, 1080), ground_mw=slope,
             ground_scale=10.0)
        shot("park_from_top_60m", park, line_tgt, (0.35, -1.0, 0.85), 60.0, (1920, 1080), ground_mw=slope, ground_scale=10.0)
        shot("park_pipe_60m", park, slope @ V((-40.0, 60.0, 0.0)), (0.5, 1.0, 1.0), 60.0, (1920, 1080), ground_mw=slope,
             ground_scale=10.0)
        shot("park_120m_overview", park, slope @ V((-18.0, 70.0, 0.0)), (0.6, 0.6, 1.0), 160.0, (1920, 1080), ground_mw=slope,
             ground_scale=10.0)

        # --- vanilla stand-in comparison: same camera, same scale -------------------------------------------------------
        if ctx:
            def comp_row(names_ours, names_van):
                g, labels = [], []
                xx = 0.0
                for ours, van in zip(names_ours, names_van):
                    # ours stands with its rail / box centered on the vanilla piece's center
                    if ours in built:
                        cy = 5.0 if "Rail" in ours else BOX_Y0 + BOX_LEN / 2
                        g += inst(ours, T(xx, -cy, 0.0))
                    if van in ctx:
                        g += context(van, T(xx + 3.2, 0.0, 0.0) @ Rz(0.0))
                    labels.append(f"{ours[7:]} / {van}")
                    xx += 8.0
                return g, labels, xx

            g, labels, xx = comp_row(("SkiParkRailFlat", "SkiParkRailKink", "SkiParkBox", "SkiParkBoxWide"),
                                     ("SkateParkRail01", "SkateParkRail02", "SkateParkBox01", "SkateParkBox02"))
            g += context("person", T(xx - 2.5, 3.5, 0.0) @ Rz(-30.0))
            capt = caption("Each pair: ours on the left, the vanilla stand-in on the right (vanilla base color, untinted).", 1) +                 caption("   ".join(labels), 0)
            shot("compare_close", g + capt, (xx / 2 - 2.0, 0.0, 0.5), (0.35, -1.0, 0.45), 22.0, (2400, 1100))
            shot("compare_30m", g + capt, (xx / 2 - 2.0, 0.0, 0.5), (0.2, -1.0, 1.0), 30.0, (1920, 1080))
            shot("compare_60m", g + capt, (xx / 2 - 2.0, 0.0, 0.5), (0.2, -1.0, 1.0), 60.0, (1920, 1080))

        # --- white on white: a plain snow ground and a low winter sun, the same park and cameras ---------------------
        sun.hide_render = True
        P._make_world(rig, elevation_deg=WINTER_SUN_DEG, sun_energy=WINTER_SUN_ENERGY)
        snow_ground_material(rig, ground)
        for dist in (30, 60, 120):
            shot(f"winter_{dist}m", park, line_tgt, (0.45, 1.0, 1.1), float(dist), (1920, 1080), ground_mw=slope,
                 ground_scale=10.0)
        shot("winter_pipe_60m", park, slope @ V((-40.0, 60.0, 0.0)), (0.5, 1.0, 1.0), 60.0, (1920, 1080), ground_mw=slope,
             ground_scale=10.0)
    finally:
        rig.restore()
    return written


WINTER_SUN_DEG, WINTER_SUN_ENERGY = 22.0, 3.2
GROUND_SNOW_RGB = (0.90, 0.92, 0.95)     # a plain snow ground a hair brighter than our snow (the vanilla overlay side)


def snow_ground_material(rig, ground):
    """A plain snow ground (world-space noise in color and bump, no corduroy) for the white-on-white test."""
    import cs2_preview as P
    mat = rig.track_data(bpy.data.materials, bpy.data.materials.new("A1SnowGround"))
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 0.45
    noise.inputs["Detail"].default_value = 6.0
    nt.links.new(geo.outputs["Position"], noise.inputs["Vector"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    lin = [float(c) for c in P._srgb_to_linear(np.asarray(GROUND_SNOW_RGB, np.float32))]
    ramp.color_ramp.elements[0].position, ramp.color_ramp.elements[1].position = 0.3, 0.7
    ramp.color_ramp.elements[0].color = [c * 0.96 for c in lin] + [1.0]
    ramp.color_ramp.elements[1].color = [min(1.0, c * 1.02) for c in lin] + [1.0]
    nt.links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.25
    nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    bsdf.inputs["Roughness"].default_value = 0.75
    ground.data.materials.clear()
    ground.data.materials.append(mat)
    return mat


# Before / after pairs: the same cameras, light and ground for both generations (from above at 60 m)
PAIR_SETS = (
    ("kickers", (("SkiParkKickerS", 0.0, 0.0), ("SkiParkKickerM", 14.0, 0.0), ("SkiParkKickerL", 32.0, 0.0)),
     (16.0, 22.0, 1.0)),
    ("pipe", (("SkiParkPipe", 0.0, 0.0),), (0.0, 24.0, 2.0)),
    ("rails", (("SkiParkRailFlat", 0.0, 0.0), ("SkiParkRailKink", 6.0, 0.0), ("SkiParkBox", 12.0, 0.0),
               ("SkiParkBoxWide", 18.0, 0.0)), (9.0, 5.0, 0.3)),
)
PAIR_DIR = (0.25, -0.55, 1.0)


def pair_shots(built, out_dir, tag, samples=None, tint=None):
    """pair_<set>_<tag>.png for the before / after composites. `built`: {prefab: (obj, tex_dir, tex_name)}."""
    import cs2_preview as P
    tint = tint or default_tint
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    first = next(iter(built.values()))[0]
    rig = P._Rig(first, samples)
    first.hide_render = True
    written = {}
    try:
        cam = P._make_camera(rig)
        P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        snow_ground_material(rig, ground)
        ground.scale = (10.0, 10.0, 1.0)
        sc = rig.scene
        shown = []
        for set_name, items, target in PAIR_SETS:
            for o in shown:
                o.hide_render = True
            shown = []
            for pn, x, y in items:
                if pn not in built:
                    continue
                obj, tdir, tname = built[pn]
                me = rig.track_data(bpy.data.meshes, obj.data.copy())
                me.materials.clear()
                me.materials.append(P._pbr_material(rig, tdir, tname, tint(pn), mat_name=f"Pair{tag}_{pn}"))
                o = rig.track(bpy.data.objects.new(f"P_{pn}", me))
                bpy.context.collection.objects.link(o)
                o.matrix_world = M.Translation((x, y, 0.0))
                shown.append(o)
            sc.render.resolution_x, sc.render.resolution_y = 1600, 1000
            P._aim(cam, target, PAIR_DIR, 60.0)
            written[set_name] = P._render(rig, os.path.join(out_dir, f"pair_{set_name}_{tag}.png"), engine="EEVEE")
            print(f"[park_features] pair -> {written[set_name]}")
    finally:
        rig.restore()
    return written


# --------------------------------------------------------------------------------------
# Command line
# --------------------------------------------------------------------------------------

def parse_args(argv):
    ap = argparse.ArgumentParser(prog="park_features.py", description="T355 terrain park feature generator (A1)")
    ap.add_argument("--out", default=None, help="folder for the asset folders (scratch; never assets/import unasked)")
    ap.add_argument("--export", action="store_true")
    ap.add_argument("--only", nargs="*", default=None, help="object prefab names (default: all; sheet owners build first)")
    ap.add_argument("--views", default=None, help="per-asset views folder (front, back, left, right, top, three-quarter)")
    ap.add_argument("--shots", default=None, help="folder for ParkArt<LETTER>_* lineup, scale, slope and comparison shots")
    ap.add_argument("--context", default=None, help="local folder with the vanilla OBJ references (never committed)")
    ap.add_argument("--manifest", default=None, help="write the family manifest JSON here (the committed one)")
    ap.add_argument("--samples", type=int, default=None)
    ap.add_argument("--letter", default=None, help="export round: the family's new generation letter (default: as shipped)")
    ap.add_argument("--lods", default="off", choices=("off", "v1"),
                    help="v1: the LOD policy chain (kickers L / M, the pipe); off = the shipped single-LOD output byte for byte")
    return ap.parse_args(argv)


def order(names):
    owners = [SHEETS[s]["owner"] for s in SHEETS] + [GATE_OWNER]
    return [n for n in owners if n in names] + [n for n in names if n not in owners]


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    global LODS_V1, LETTER
    args = parse_args(argv)
    LODS_V1 = args.lods == "v1"
    if args.letter:
        LETTER = args.letter
    TS.clear_scene()
    names = args.only or list(ASSETS)
    for n in names:
        if n not in ASSETS:
            raise SystemExit(f"unknown asset {n!r}; one of {list(ASSETS)}")
    if not args.export:
        for n in names:
            obj, info = build_asset(n)
            contracts(n, obj, info)
        print("[park_features] built (no export; pass --out <dir> --export)")
        return
    if not args.out:
        raise SystemExit("--export needs --out")
    names = order(names)
    built, summary, manifest = {}, {}, {}
    for n in names:
        adir, obj, data, tex = export_one(n, args.out, views_dir=args.views, args=argv)
        built[n] = (obj, tex[0], tex[1])
        summary[n] = {"tris": data["tris"]["LOD0"], "cap": data["lod0_cap"], "texture": data["texture"],
                      "px_per_m_parts": data["px_per_m_parts"], "warnings": data["validation"]["warn_list"]}
        manifest[mesh_name(n)] = {k: data[k] for k in ("object_prefab", "mesh_prefab", "tris", "lod0_cap", "texture",
                                                       "texture_px", "bounds_m", "px_per_m_parts", "code_contract",
                                                       "color_properties_surgery", "validation")}
    if args.shots:
        shots(built, args.shots, ctx_dir=args.context, samples=args.samples)
        pair_shots(built, args.shots, "after", samples=args.samples)
    with open(os.path.join(os.path.abspath(args.out), f"park-features-{LETTER}.summary.json"), "w", encoding="utf-8") as fh:
        json.dump(summary, fh, indent=1)
    if args.manifest:
        with open(args.manifest, "w", encoding="utf-8", newline="\n") as fh:
            json.dump({"generator": "assets/blender/park_features.py", "ticket": f"T355 A1 art {LETTER} (previews; not imported)",
                       "note": "Mesh facts and the code contract per asset. Code frame: prefab +Z = uphill, a feature runs "
                               "from its origin to prefab z = -L. Sheets: snow (owner SkiParkKickerSA), hardware (owner "
                               "SkiParkRailFlatA), gates one 1024 set (owner SkiParkGateSA).",
                       "sheets": {k: {"owner": mesh_name(v["owner"]), "px": v["A"], "regions": v["regions"],
                                      "period_px": v["period"]} for k, v in SHEETS.items()},
                       "assets": manifest}, fh, indent=1)
    print("[park_features] SUMMARY " + json.dumps(summary))


if __name__ == "__main__":
    main()
