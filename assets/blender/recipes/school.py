"""
recipes/school.py - the ski school (Palisades board-and-batten + lantern tower) as a lodge.py recipe: `lodge.py --school` ->
SkiSchoolCommercialLowA (buildings/A).

Contract: docs/research/art/assets-2026-10/design/civic-sign.md section 2 with civic-sign-skeptic.md applied (skeptic wins)
and ROUND-SPEC R21-R25 (kit API wins, R25):
    M4  the tower is CUT cleanly through the wings. The ground-floor (GF) and upper-floor
        (UF) walls are boxes / quads with the tower footprint left out. The GF / UF roofs
        stop at the tower. The tower walls start where they become exposed (front from
        grade, sides above the GF roof strip / UF roof, back above the UF roof). The white
        bands stop at the tower corner boards. The builder asserts G10 (no same-facing
        coplanar overlap between parts, no face centroid inside a massing volume), so a
        wrong build FAILS.
    _Win cells: store (1,1)=6, upper (3,1)=8, tower (2,2)=12, back (4,3)=19 (4 cells).
Kit adaptations (R25):
- Materials come from cs2_bldg.BLDG_MATERIALS (siding_paint slot 1 for the barn-red board-and-batten, trim_white bands /
  frames / doors, metal_roof slot 3 for the tower and lantern roofs, concrete roofs).
- Prefixes follow the kit LOD tables (LOD1/LOD2 deletes + lod1_extra / lod2_extra / lod2_keep below).
- The kit never deletes ground parts (kit assert), so steps, cones and pennant poles are closed parts from z 0.02.

Pictogram: the field `emblem_school_face` (siding_paint, coplanar in the tower front grid) gets ski_launcher_glyph.cand_d
(skier on a slope), white, at 0.85 of the field. _civic.GlyphPainter paints it. GlyphPainter reads the UV -> world frame of
the face at bake time (N5).

Authoring frame: +X = road / arrival (game +Z), origin = lot center at grade. No bpy at import (recipe modules must be
import-safe). build(recipe, opts) builds the geometry and loads recipes/_civic.py lazily.

Art pass, detail pass 1 (2026-10-11, design/detail-pass-1.md 3.1 with the ten MUST-CHANGE items of
design/detail-pass-1-skeptic.md). The pass covers: word / pictogram boards on their own label quads (SKI SCHOOL name board,
meeting / bib / notice boards), 4 lesson-meeting post signs, a lift-line maze, ski racks, a flag, yellow nosing stripes,
belfry glow, sign lamps, the rubber magic-carpet belt, vanilla sub-objects (Recipe.sub_objects), and weathering
(Recipe.weather).

Fine-detail pass, step 2 (2026-10-12, build/fine-detail-step2-engine.md). The school is the REFERENCE HOST. RECIPE is a
fine_detail.FineRecipe (fine_detail=True, sign_set=SIGN_SET). `lodge.py --no-fine` rebuilds this revision without the pass
from `legacy`. The pass adds kit fine geometry (maze posts, flag masts, lesson poles), vanilla rows for the cones and entry
lanterns, kit racks, and the sign set SkiSignSetSchoolB (the OWNER of the shared building sheet, cs2_signset).

REVISION 2 (2026-10-12, twentieth look, build/school-rev2.md, 9 reference photos: the original "palisades ski school.jpg" + 8
Google Street View screenshots, 12:07-12:10):
    DOORS   the door numbering is gone (no plates "1"-"4"). The build reproduces the RED
            MARKINGS of the photos: a red placard with a white legend on the upper half of
            the two white doors (wingl = the left-wing door, main = the tower door), a red
            NO SLEDDING sign above the back door (svc, and 120856 shows it beside a back
            door), and a red fire-alarm bell high on the wall above-left of the tower door
            (original photo). The placards are sign-set faces (cs2_signset kinds
            school.markstaff / school.marknosled, vector font). The bell is modeled
            (fire_red, LOD0 only).
    ROOF    the UF roof is a MONOPITCH (shed) roof rising from the road side to the hill side
            at ROOF_PITCH_DEG 13.5 (measured on 121022, report section 1.2): front eave at the
            old band (top 6.75 at the UF front wall), back wall 8.49 m to the soffit, a 1.80 m
            back overhang carried by 7 diagonal glulam braces (120838 / 120856 / 120905), a
            0.60 m front overhang with outrigger ends, 0.40 m rakes, white fascia, timber
            soffits. The tower, the UF walls and the corner boards follow the slope. The back
            UF windows are the photos' stacked tall windows (0.95 x 2.40, 2 x 2 lights). The
            two back downspouts went (the back is the HIGH side).
    LOT     4 x 5 (was 4 x 2): the building keeps its own frame (BF, the constants below) and
            moves OX = +12 m toward the road (its front stays 4 m from the lot edge). The yard
            behind it (LOT frame) holds the learning area.
    CARPETS both in the BACK, 20.5 m apart, at a FIXED 12 % grade (6.8 deg, and Sunkid rates
            its beginner surface lift "beginners max. 15%"). Each carpet sits on a
            closed-sided ramp (timber skirt from grade, open bottom = an engine-base ground
            part). The ramp rises from the loading end (belt 0.20 m up, loading ramp + yellow
            nosing) to a 2.0 m top platform at the lot's back edge (x -19.75), where the
            player's sculpted learning hill continues. A = open carpet (left, y -10.0, 12 m
            belt, rise 1.44 m). B = the covered BUBBLE carpet (right, y +10.5, 16 m belt,
            rise 1.92 m) under a gallery of plumb arched frames every 2.0 m with frosted
            panels (an opaque baked panel: our pipeline has no verified see-through glass)
            and dark tinted side panels. The maze sits at A's loading end (the approved
            maze, mirrored onto the new carpet). The cones are a slalom in the learning
            area. Pennants mark its corners. The lesson signs face the back door. The corral
            fences line the area. The corral floodlights moved to the back wall. Two kit
            e-stops stand at the loading ends.
Row frame: every row is game (gx, gy, gz) = authoring (y, z, x) of the LOT frame, gx NOT negated (fine_detail.X_CONVENTION.
Probe X2 decides, and S1b mirrors on branch N). Building rows are written in BF and shifted by OX (_bf).
"""

import importlib.util
import json
import math
import os
import sys
import zlib

_HERE = os.path.dirname(os.path.abspath(__file__))
_BLENDER = os.path.dirname(_HERE)
if _BLENDER not in sys.path:
    sys.path.insert(0, _BLENDER)
from bldg_recipes import Budget, Recipe, PAD_RGB   # noqa: E402,F401
from fine_detail import FineRecipe, SignSetSpec, kit_row   # noqa: E402


def load_civic():
    name = "bldg_recipe_civic_helpers"
    if name in sys.modules:
        return sys.modules[name]
    spec = importlib.util.spec_from_file_location(name, os.path.join(_HERE, "_civic.py"))
    mod = importlib.util.module_from_spec(spec)
    sys.modules[name] = mod
    spec.loader.exec_module(mod)
    return mod


# ======================================================================================
# Constants. BUILDING FRAME (BF): authoring meters of the building as approved (contract 2.2). The lot frame = BF + (OX, 0,
# 0). Yard constants (marked LOT) are in the lot frame.
# ======================================================================================

LOT = (4, 5)                         # (W, D) cells: Y +-16, X +-20 (revision 2, was (4, 2))
HALF_X, HALF_Y = 4.0 * LOT[1], 4.0 * LOT[0]
OX = 12.0                            # BF -> lot frame (+X, toward the road)
GF = (-7.0, 4.0, -8.0, 15.0)         # x0, x1, y0, y1 (BF)
UF = (-7.0, 1.5, -8.0, 15.0)
TW = (-1.0, 4.0, -1.5, 3.5)          # tower, front flush with the GF front
GF_TOP, UF_TOP = 3.30, 6.60          # UF_TOP: the old flat-roof wall top (check volume only)
ROOF_GF_Z, ROOF_UF_Z = 3.45, 6.75    # GF flat roof top. UF roof top AT THE UF FRONT WALL
BAND_GF, BAND_UF = (3.15, 3.45), (6.45, 6.75)
BAND_PROUD = 0.06
GRADE_H, GRADE_PROUD = 0.30, 0.02
CORNER = 0.15                        # white corner boards
# revision 2 roof: monopitch, low at the road (+X), high at the hill (-X)
ROOF_PITCH_DEG = 13.5                # measured, build/school-rev2.md 1.2 (121022, 120943, 120817)
ROOF_T = math.tan(math.radians(ROOF_PITCH_DEG))
ROOF_TH = 0.30                       # slab / fascia depth (vertical)
OV_FRONT, OV_BACK, OV_RAKE = 0.60, 1.80, 0.40
BRACE_Y = (-7.6, -4.1, -0.3, 3.5, 7.3, 11.1, 14.6)   # back glulam braces (mid-bays + ends)
BRACE_FOOT_Z, BRACE_OUT = 3.75, 1.45                 # strut foot on the back wall, strut reach
STUB_Y = (-7.6, -5.75, -3.0, 3.9, 6.25, 8.75, 11.25, 13.75)   # front outrigger ends


def roof_top(x):
    """UF roof top z at BF x (rises toward -X)."""
    return ROOF_UF_Z + (UF[1] - x) * ROOF_T


def roof_bot(x):
    return roof_top(x) - ROOF_TH


# tower roof: hip 18 deg, overhang 0.70, truncated at a 3.0 x 3.0 deck at z 11.05, white fascia 0.25. The tower walls stop at
# the soffit
TOWER_PITCH, TOWER_OVER, TOWER_FASCIA = 18.0, 0.70, 0.25
DECK_Z0, DECK_Z1, DECK_HALF = 11.05, 11.20, 1.50
_TAN = 0.3249196962329063            # tan(18 deg)
TOWER_EAVE_TOP = DECK_Z0 - (2.5 + TOWER_OVER - DECK_HALF) * _TAN
TOWER_WALL_TOP = TOWER_EAVE_TOP - TOWER_FASCIA
# lantern (contract 2.2)
POST_TOP, POST_W = 13.40, 0.22
RAIL_TOP = DECK_Z1 + 0.35
HEAD_Z = (13.15, 13.40)
CORNICE = (13.40, 13.58, 1.70)       # z0, z1, half size
SPIRE_TOP = 15.00
BELL = (12.30, 13.00, 0.45, 0.18)    # z0, z1, r bottom, r top
GLOW_Z = 13.10
LANTERN_Z = (12.52, 12.74)           # T87c: the lantern lens z0 / z1, hung from the cross beam (underside 13.18) on a rod
# pictogram field (tower front, 3.2 m square)
FIELD = (-0.6, 2.6, 4.6, 7.8)        # y0, y1, z0, z1
FIELD_FRAC = 0.85
TC = (0.5 * (TW[0] + TW[1]), 0.5 * (TW[2] + TW[3]))    # tower center (1.5, 1.0)

# windows (contract 2.2): WinSpec(w, h, sill, lights, rows). u along the wall
WIN6 = (0.95, 1.15)                  # 6-light 3 x 2
STOREFRONTS = ((4.5, 8.5, 4), (10.0, 14.0, 4), (-7.4, -4.4, 3))   # +X face, sill 0.45 head 2.85
CORRAL_WIN = (-3.0, -0.5)            # -Y face (u = x), sill 0.60 head 2.40
UF_FRONT_Y = (-7.0, -4.5, 5.0, 7.5, 10.0, 12.5)     # +X face at x 1.5, sill 4.30
BACK_Y = (-6.0, -2.2, 1.6, 5.4, 9.2, 13.0)          # -X face, GF sill 0.90 / UF sill 4.30
BACK_UF_WIN = (0.95, 2.40, 4.30, 2, 2)               # rev 2: the photos' stacked tall windows
SIDE_N = ((-2.0, 0.90), (-4.5, 4.30), (-1.0, 4.30))  # +Y face (y 15): (x, sill)
SIDE_S = ((-4.5, 4.30), (-1.0, 4.30))                # -Y face (y -8): UF only
DOORS = (("main", "+X", 4.0, 1.0, 1.0, 2.2), ("wingr", "+X", 4.0, 9.25, 1.0, 2.2),
         ("wingl", "+X", 4.0, -3.5, 1.0, 2.2), ("svc", "-X", -7.0, -4.1, 0.9, 2.1))
STEP = (0.02, 0.17, 0.60)            # z0, z1, depth (closed, not ground: deleted at LOD1)
STEP_SIDE = 0.25                     # step runs past the door opening each side (= band gap)
# `lodge.py --step-base v1` (opts["step_base"], off = byte-identical): the four door steps become open-bottom GROUND parts
# from z 0 (the idiom of `step_p1` and `step_porchB`). The lot keeps its slope, so the terrain can lie below the building
# plane at a door. The engine base then draws its skirt under the step outline down to the terrain, as it does under the
# walls (BatchMeshHelpers.AddBaseLines: outline edges at y 0 +- 0.01). The closed step (z 0.02 to 0.17) has no such edge and
# hung in the air (playtest 1.0.2, finding 4). A ground part is never deleted at an LOD (lodge.delete_lists), so the steps
# leave the LOD delete lists: build() hands the three changed recipe fields back in opts["recipe_replace"].
STEP_BASE_GROUND = ("step_",)
HVAC = ((-4.0, 6.0), (-4.0, 11.0))

# ---- revision 2: the red markings (photos, build/school-rev2.md section 1) ----------------
LEAF_PROUD = 0.02                    # cs2_kit.door leaf face (0.02 proud of the wall)
MARK_PROUD = 0.004                   # placard 4 mm proud of the leaf. The wall sign 6 mm
MARK_STAFF = (0.44, 0.36)            # cs2_signset school.markstaff (white "STAFF / ONLY" on red)
MARK_NOSLED = (0.76, 0.36)           # cs2_signset school.marknosled ("NO / SLEDDING", white rim)
MARK_DOORS = (("markL", "wingl"), ("markM", "main"))     # placards on these door leaves
MARK_CZ = 1.45                       # placard center above the leaf bottom (photo: ~1.4 m)
NOSLED_Z0 = 2.40                     # bottom of the NO SLEDDING sign over the svc door
ALARM_BELL = (-0.30, 2.75, 0.11, 0.07)   # (y, z, r, depth) on the tower front, above-left of main

# ---- revision 2: the yard (LOT frame) -------------------------------------------------
GRADE = 0.12                         # 12 % = 6.84 deg, both carpets
BELT_W, BELT_Z0 = 0.80, 0.20         # belt width. Belt surface height at the loading end
RAMP_L, DECK_L, COVER_H = 0.60, 2.00, 0.08
# carpets: (tag, center y, loading-end x, belt length, side cover width, top deck width, bubble)
CARPETS = (("a", -10.0, -5.75, 12.0, 0.20, 2.40, False),
           ("b", 10.5, -1.75, 16.0, 0.35, 2.60, True))
GALLERY = (0.72, 1.20, 0.80, 2.0)    # half width, side height, arc rise, frame spacing (bubble)
RIB_W, RIB_OUT, STILE_D, PANEL_T = 0.10, 0.02, 0.04, 0.012
RIB_OUT_GLS = 0.006                  # gls (cull kit v2) hoops: the arc strip's offset over the clear tunnel# the approved maze (detail pass 1), mirrored onto carpet A's loading end: lanes along X beside
# the carpet, the exit gap (x -5.15..-5.75) onto the loading ramp
MAZE_SEGS = (((-5.15, -12.5), (-8.15, -12.5)), ((-8.15, -12.5), (-8.15, -10.9)),
             ((-5.75, -10.9), (-8.15, -10.9)), ((-5.15, -11.7), (-7.55, -11.7)))
MAZE_POST = 2.0
# S5 lesson-meeting signs. T301 (1.1 backlog, B2 2026-12-03): they stood 4 m off the back wall facing it (+X), so the
# yard-side camera saw only their white backs edge-on ("barely visible"). They now stand out in the yard at the head of the
# learning lane (the cones run -X from x -7 along y +-1), 2.6 m apart, facing the yard (-X). Each board sits ON its pole
# (centered over the axis, LESSON_T thick, the pole LESSON_R into its bottom edge), so its back is free for the sign set's
# back label (cs2_signset.BACK_FACES, depth LESSON_T + 2 x LABEL_PROUD) and the symbol reads from both sides. 1.8 m apart:
# the -Y board ends 0.65 m clear of the svc door's line (lot y -4.55..-3.65; at 2.6 m spacing a pole stood in it)
LESSON_Y = (-2.7, -0.9, 0.9, 2.7)
LESSON_X, LESSON_TOP, LESSON_SIZE = -2.0, 2.6, 0.6
LESSON_FACING, LESSON_R, LESSON_T = "-X", 0.03, 0.07
CONES = ((-7.0, -1.0), (-9.0, 1.0), (-11.0, -1.0), (-13.0, 1.0), (-15.0, -1.0), (-17.0, 1.0))
CONE_R, CONE_H = 0.15, 0.45
PENNANTS = ((-4.4, -7.6), (-0.8, 8.2), (-18.8, -7.6), (-18.8, 8.2))
ESTOPS = ((-4.60, -11.25), (-0.80, 11.85))   # kit e-stops beside the loading ramps (x, y)


def _carpet_z(c, x):
    """Belt surface z at lot x of carpet c (GRADE from BELT_Z0 at the loading end)."""
    _t, _y, xl, _L, _cv, _wd, _b = c
    return BELT_Z0 + GRADE * (xl - x)


# Vanilla sub-objects for the hand-made SkiSchool prefab (contract 2.7). Game local coordinates (gx, gy, gz) = authoring (y,
# z, x) of the LOT frame. The GUIDs are inferred from the shared SpawnableObject placeholder of each variant pair
# (civicsign/guids.py). Facing (local +Z out of the wall / the bench front, game frame): authoring +X -> identity, -X ->
# Y180, +Y -> Y90, -Y -> Y-90. m_ParentMesh: -1 on the lot, 0 = on the main mesh (wall lights, vents). Benches / bins >= 0.3
# m clear of every mesh part (D10, vanilla render bounds read from the dump). Wall lights over the three secondary doors are
# WallLightShortRange (S7). Revision 2: the corral moved to the back yard (the fences line the learning area, the snowman
# stands in it). The two corral floodlights light it from the back wall (between a window and a brace, z 3.70 over the GF
# band). The AC vents moved 0.9 m off the brace lines.
Y90 = (0.0, 0.7071068, 0.0, 0.7071068)
YM90 = (0.0, -0.7071068, 0.0, 0.7071068)
Y180 = (0.0, 1.0, 0.0, 0.0)
QID = (0.0, 0.0, 0.0, 1.0)
FENCE_4M = "68c87b3894d5ed74d8180dd43c12da30"      # FenceResidentialPieceLowRandom01
FENCE_2M = "ed041afbdfcc3db4188ce264b34304a2"      # FenceResidentialPieceLowShortRandom01
SNOWMAN = "a4fdfd0ffe3c5fa4bb7cc6522ef81d01"        # SnowmanRandom01 (m_RequireSnow)
BENCH = "8df0703be09426948b5bc3262d86bc04"          # GardenBenchRandom01 (ActivityLocation)
BIN = "41e3c9ba6e1d6b948a6b1bc3499a5397"            # TrashbinRandom01
WALL_SHORT = "cfc12fde01d9da24b86ddedd657eaae1"     # WallLightShortRangeRandom01 (StreetLight)
WALL_LIGHT = "96d63256a8b9f4942b1949c7067e6613"     # WallLightRandom01 (StreetLight, mid range)
AC_VENT = "b99325ff4ff4dfd459734d8f765c2597"        # ACVentWallRandom01


def _so(guid, prefab, pos, rot, parent):
    return {"m_Object": guid, "prefab": prefab, "position": pos, "rotation": rot,
            "m_ParentMesh": parent}


def _bf(pos):
    """A game-local row position written in the BUILDING frame -> the lot frame (gz += OX)."""
    gx, gy, gz = pos
    return (gx, gy, gz + OX)


SUB_OBJECTS = (
    # T87 (2026-10-19, item 6): the white picket fence rows (FenceResidentialPieceLow*, six pieces lining the learning area
    # at lot y -13.6 / 12.6) are gone. FENCE_4M / FENCE_2M stay defined for the record
    _so(SNOWMAN, "SnowmanRandom01", (3.5, 0.0, -4.0), QID, -1),                    # learning area
    _so(BENCH, "GardenBenchRandom01", _bf((6.5, 0.0, 5.0)), QID, -1),          # +X, storefront 1
    _so(BENCH, "GardenBenchRandom01", _bf((-9.0, 0.0, 1.8)), YM90, -1),        # under the meeting board
    _so(BIN, "TrashbinRandom01", _bf((-0.9, 0.0, 4.8)), QID, -1),              # beside the main door
    _so(BIN, "TrashbinRandom01", _bf((-8.9, 0.0, 3.35)), QID, -1),             # -Y corner
    _so(WALL_SHORT, "WallLightShortRangeRandom01", _bf((-3.5, 3.02, 4.0)), QID, 0),    # wingL door
    _so(WALL_SHORT, "WallLightShortRangeRandom01", _bf((9.25, 3.02, 4.0)), QID, 0),    # wingR door
    _so(WALL_SHORT, "WallLightShortRangeRandom01", _bf((-4.1, 2.90, -7.0)), Y180, 0),  # svc door
    _so(WALL_LIGHT, "WallLightRandom01", _bf((-4.75, 3.70, -7.0)), Y180, 0),           # yard flood
    _so(WALL_LIGHT, "WallLightRandom01", _bf((7.85, 3.70, -7.0)), Y180, 0),            # yard flood
    _so(AC_VENT, "ACVentWallRandom01", _bf((12.0, 5.8, -7.0)), Y180, 0),               # back UF bays
    _so(AC_VENT, "ACVentWallRandom01", _bf((8.2, 5.8, -7.0)), Y180, 0),
    _so(AC_VENT, "ACVentWallRandom01", _bf((4.4, 5.8, -7.0)), Y180, 0),
    _so(AC_VENT, "ACVentWallRandom01", _bf((0.6, 5.8, -7.0)), Y180, 0),
)

# ---- fine-detail pass step 2 (module docstring) ------------------------------------------
SAFETY_CONE = "dc8abeea43367b24ba2668784a309e56"    # SafetyConeRandom01 (cs2_liftdress.SUBOBJ, verified)
ENTRY_LAMPS = (("mainL", 0.25), ("mainR", 1.75))    # the old lanterns' (tag, y). Lens height LAMP_Z
ENTRY_LAMP_Z = 2.55
# kit racks replacing RACKS (same order): alternating loadouts, prefab = the kit object prefab
KIT_RACKS = ("SkiDressSkiRack", "SkiDressSkiRackV2")
FINE_SUB_OBJECTS = tuple(
    _so(SAFETY_CONE, "SafetyConeRandom01", (y, 0.0, x), QID, -1) for x, y in CONES
) + tuple(
    _so(WALL_SHORT, "WallLightShortRangeRandom01", _bf((y, ENTRY_LAMP_Z, TW[1])), QID, 0)
    for _tag, y in ENTRY_LAMPS
)
# RACKS is defined below. The kit rows are appended there (KIT_ROWS)
SIGN_SET = SignSetSpec(
    prop="SkiSignSetSchool", letter="B", host="school", owner=True,
    faces=(("sign_school_face", "school.name"), ("sign_meet_face", "school.meet"),
           ("sign_bibs_face", "school.bibs"), ("sign_notice_face", "school.notice"))
    + tuple((f"sign_lesson{k}_face", f"school.lesson{k}") for k in range(4))
    + tuple((f"sign_{tag}_face", "school.markstaff") for tag, _door in MARK_DOORS)
    + (("sign_nosled_face", "school.marknosled"),))

# ---- detail pass 1 (design 3.1, skeptic M1-M10, build/detail-pass-1-kit.md API) ------
BOARD_BROWN = (0.20, 0.14, 0.10)     # cs2_bldg.BOARD_BROWN_SRGB (the slot-3 roof target)
WHITE = 0.92                         # cs2_bldg.WHITE_SRGB
SCHOOL_RED = (0.62, 0.10, 0.08)      # cs2_bldg.HUT_RED_SRGB: flag cloth, red markings
TRAIL_GREEN = (0.08, 0.50, 0.20)
TRAIL_BLUE = (0.08, 0.28, 0.72)
TRAIL_BLACK = (0.05, 0.05, 0.05)
# S1-S4 boards (BF): (name, wall side, plane, u, z bottom, w, h, frame mat)
BOARDS = (("school", "+X", 4.0, 1.0, 3.30, 4.20, 0.90, "trim_white"),    # name board
          ("meet", "-Y", -8.0, 1.8, 1.00, 2.40, 1.20, "trim_white"),      # meeting board
          ("bibs", "-Y", -8.0, -5.0, 1.20, 2.00, 0.90, "trim_white"),     # bib board
          ("notice", "+X", 4.0, 2.65, 1.10, 0.70, 1.00, "timber_heavy"))  # notice board
# S7 racks (M10 gear=True, BF): in front of storefronts 3 and 2. The legacy path builds them. The fine path hosts the kit
# racks instead
_A, _W, _K, _B, _R = "accent", "trim_white", "ski_black", "ski_blue", "ski_red"
RACKS = (
    ("schoolA", 5.6, -5.9, (
        (0, 1, "ski", (_A, _K), 1.48), (2, 1, "ski", (_W, _B), 1.40),
        (3, 1, "board", (_B, _W), 1.42), (6, 1, "ski", (_R, _K), 1.55),
        (1, -1, "ski", (_K, _A), 1.52), (4, -1, "poles", _A, 1.40),
        (6, -1, "ski", (_B, _W), 1.45))),
    ("schoolB", 5.6, 12.0, (
        (1, 1, "ski", (_W, _R), 1.50), (3, 1, "ski", (_A, _K), 1.42),
        (5, 1, "board", (_K, _A), 1.46), (0, -1, "ski", (_R, _W), 1.58),
        (3, -1, "ski", (_K, _W), 1.62), (5, -1, "poles", _K, 1.38),
        (7, -1, "ski", (_B, _K), 1.44))),
)
# kit color variants (2026-10-12 ~18:50, build/kit-colour-variants.md): blue, the school's lesson / trail-board blue
# (TRAIL_BLUE). The brown siding has no slot-2 surface to match
KIT_COLOUR_SET = "blue"
# the kit rows at the racks' own centers (on grade: m_ParentMesh -1), facing game +Z (identity)
KIT_ROWS = tuple(kit_row(KIT_RACKS[i % len(KIT_RACKS)], _bf((y, 0.0, x)), parent=-1,
                         note=f"replaces skirack_{nm} (ski_rack_frame slots 8 along Y at BF "
                              f"({x}, {y}) = lot ({x + OX}, {y}))", colour_set=KIT_COLOUR_SET)
                 for i, (nm, x, y, _gear) in enumerate(RACKS))
ESTOP_ROWS = tuple(kit_row("SkiDressEStop", (y, 0.0, x), parent=-1,
                           note=f"carpet {c[0]} loading-end stop button")
                   for (x, y), c in zip(ESTOPS, CARPETS))
FLAG = (6.8, -9.0, 7.5, (1.4, 0.9))              # S8 x, y, top h, cloth (BF, along Y, faces +X)
SIGN_LAMPS = ((-0.4, 4.40), (2.4, 4.40))         # S12 (y, z) on the tower front, above S1
BELFRY_FLOOR = 1.20                              # S11 lit floor half size (posts at 1.28)
BELFRY_LIFT = 0.02                               # above the deck top / off the rail face
WEATHER_INTENSITY = 0.55     # re-swept for revision 2 (build/school-rev2.md section 7)

# VariationSet defaults (target sRGB / 0.80, contract 1.6): barn-red siding, pad orange,
# dark-brown tower / lantern roofs (slot 3: the kit's standing-seam roof is slot 3).
SLOTS = {1: (0.575, 0.35, 0.25), 2: PAD_RGB, 3: (0.25, 0.19, 0.15)}
# kit window_bay internals: jambs start at the sill bottom / end at the head top inside
# those boxes (hidden coplanar caps, cs2_bldg.window_bay) - not a recipe overlap
KIT_INTERNAL = (("jamb_", "sill_"), ("jamb_", "head_"))
# revision 2: the carpet skirts (open-bottom closed-sided ramps from grade) are the carpets' ground parts. The belt now
# starts 0.20 m up the ramp (no longer a ground part)
GROUND = ("wall_gf", "wall_tower", "band_grade", "carpet_skirt")
FIELD_FACE = "emblem_school_face"
# the flag cloth labels go with their mast at LOD1 (skeptic M8), the alarm bell and the gallery frames are LOD0 only. The
# carpet covers stay to LOD1 (they close the ramp tops)
LOD1_EXTRA = ("bell_", "step_", "hvac_", "cone_", "flagpanel_", "lanterncap_spire",
              "emblem_schoolflag", "galleryrib_")
LOD2_EXTRA = LOD1_EXTRA + ("fascia_belfryrail", "lamp_glow", "carpetrail_", "glulam_", "gallery_in")
# check_inside exemption: the brace struts bury their feet 0.12 m in the back wall
INSIDE_EXEMPT = ("glulam_",)


# ======================================================================================
# Builder
# ======================================================================================

def _boxes(C, name, boxes, mat):
    return C.new_part(name, lambda bm: [C.box_into(bm, lo, hi, drop) for lo, hi, drop in boxes],
                      mat)


def _shift(parts, dx):
    """Move BF parts into the lot frame (+dx along X). A part at identity gets its mesh moved (it may become the join's active
    object). A placed kit part (cs2_kit doors) gets its location moved."""
    import bpy
    from mathutils import Matrix
    T = Matrix.Translation((dx, 0.0, 0.0))
    for o, _k in parts:
        if o.parent is not None:
            raise RuntimeError(f"_shift: {o.name} has a parent")
        ident = (o.location.length < 1e-12 and max(abs(a) for a in o.rotation_euler) < 1e-12
                 and max(abs(s - 1.0) for s in o.scale) < 1e-12)
        if ident and o.data.users == 1:
            o.data.transform(T)
            o.data.update()
        else:
            o.location.x += dx
    bpy.context.view_layer.update()


def roof_parts(C):
    """Revision 2 UF roof (BF): slab top `roof_uf` (concrete), edge `fascia_uf` (white), soffits `soffit_uf` (timber). The slab
    is cut around the tower (x >= tx0, ty0..ty1)."""
    ux0, ux1 = UF[0], UF[1]
    gy0, gy1 = GF[2], GF[3]
    tx0, _tx1, ty0, ty1 = TW
    xF, xB = ux1 + OV_FRONT, ux0 - OV_BACK
    yL, yR = gy0 - OV_RAKE, gy1 + OV_RAKE

    def top_q(x0, x1, y0, y1):
        return ([(x0, y0, roof_top(x0)), (x1, y0, roof_top(x1)), (x1, y1, roof_top(x1)),
                 (x0, y1, roof_top(x0))], (ROOF_T, 0.0, 1.0))

    def bot_q(x0, x1, y0, y1):
        return ([(x0, y0, roof_bot(x0)), (x1, y0, roof_bot(x1)), (x1, y1, roof_bot(x1)),
                 (x0, y1, roof_bot(x0))], (0.0, 0.0, -1.0))
    P = C.quads_part("roof_uf", [top_q(xB, tx0, yL, ty0), top_q(xB, tx0, ty0, ty1),
                                 top_q(xB, tx0, ty1, yR), top_q(tx0, xF, yL, ty0),
                                 top_q(tx0, xF, ty1, yR)], "slate")           # T69: shingle roof (was concrete)
    fas = []
    for y0, y1 in ((yL, ty0), (ty1, yR)):
        fas.append(([(xF, y0, roof_bot(xF)), (xF, y1, roof_bot(xF)), (xF, y1, roof_top(xF)),
                     (xF, y0, roof_top(xF))], (1, 0, 0)))
    fas.append(([(xB, yL, roof_bot(xB)), (xB, yR, roof_bot(xB)), (xB, yR, roof_top(xB)),
                 (xB, yL, roof_top(xB))], (-1, 0, 0)))
    for yw, out in ((yL, (0, -1, 0)), (yR, (0, 1, 0))):
        fas.append(([(xB, yw, roof_bot(xB)), (xF, yw, roof_bot(xF)), (xF, yw, roof_top(xF)),
                     (xB, yw, roof_top(xB))], out))
    P += C.quads_part("fascia_uf", fas, "trim_white")
    P += C.quads_part("soffit_uf", [bot_q(ux1, xF, yL, ty0), bot_q(ux1, xF, ty1, yR),
                                    bot_q(xB, ux0, yL, yR), bot_q(ux0, ux1, yL, gy0),
                                    bot_q(ux0, ux1, gy1, yR)], "timber_lap")
    return P


def glulam_parts(C):
    """The back overhang's 7 glulam braces (an outrigger under the soffit + a diagonal strut from the back wall above the GF
    band, 120838 / 120856) and the front outrigger ends (original photo: the dark beam ends under the main eave)."""
    ux0, ux1 = UF[0], UF[1]
    xB = ux0 - OV_BACK
    cosr = math.cos(math.radians(ROOF_PITCH_DEG))
    oh, ow, sw = 0.30, 0.22, 0.20          # outrigger depth / width, strut section
    dz = 0.5 * oh / cosr                   # axis below the soffit so the top face lies on it

    def back(bm):
        for y in BRACE_Y:
            C.beam_into(bm, (ux0, y, roof_bot(ux0) - dz), (xB + 0.08, y, roof_bot(xB + 0.08) - dz),
                        ow, oh)
            xs = ux0 - BRACE_OUT
            top = (xs, y, roof_bot(xs) - 2.0 * dz)       # the outrigger's underside
            foot = (ux0, y, BRACE_FOOT_Z)
            d = [b - a for a, b in zip(foot, top)]
            n = math.sqrt(sum(v * v for v in d))
            e = [v / n * 0.12 for v in d]
            C.beam_into(bm, tuple(a - b for a, b in zip(foot, e)),
                        tuple(a + b for a, b in zip(top, e)), sw, sw)

    def front(bm):
        sh, swd = 0.24, 0.15
        dzf = 0.5 * sh / cosr
        x1 = ux1 + OV_FRONT - 0.07
        for y in STUB_Y:
            C.beam_into(bm, (ux1, y, roof_bot(ux1) - dzf), (x1, y, roof_bot(x1) - dzf), swd, sh)
    return C.new_part("glulam_back", back, "timber_heavy") + \
        C.new_part("glulam_front", front, "timber_heavy")


def marking_parts(K, C):
    """Revision 2 red markings (BF): placard faces on the two white door leaves, the NO
    SLEDDING sign over the back door (sign-set faces, mat label) and the modeled alarm bell."""
    from cs2_bldg import WallRef
    P = []
    doors = {d[0]: d for d in DOORS}
    _s0, s1, _sd = STEP
    w, h = MARK_STAFF
    for tag, dn in MARK_DOORS:
        _n, side, xw, y, _w, _hh = doors[dn]
        zc = s1 + 0.02 + MARK_CZ                    # kit door: leaf bottom = loc z + 0.02
        u = y if side == "+X" else -y
        leaf_d = K.DOOR2_LEAF.get(dn, LEAF_PROUD) if K.DOOR_KIT["version"] == 2 else LEAF_PROUD
        P += K.pane_quad(f"sign_{tag}_face", WallRef(side, xw), u - w / 2, u + w / 2,
                         zc - h / 2, zc + h / 2, d=leaf_d + MARK_PROUD, mat="label")
    _n, side, xw, y, _w, _hh = doors["svc"]
    w, h = MARK_NOSLED
    u = y if side == "+X" else -y
    P += K.pane_quad("sign_nosled_face", WallRef(side, xw), u - w / 2, u + w / 2, NOSLED_Z0,
                     NOSLED_Z0 + h, d=0.006, mat="label")
    by, bz, br, bd = ALARM_BELL
    tx1 = TW[1]
    P += C.cyl_part("bell_alarm", (tx1, by, bz), (tx1 + bd, by, bz), br, "fire_red", segs=8,
                    cap0=False)
    return P


def detail_parts(K, C, fine=False):
    """Detail pass 1 dressing ON THE BUILDING (BF, design/detail-pass-1.md 3.1 as corrected by the skeptic) + the revision-2
    markings. LOD rules: `sign_` boards to LOD1 (kit LOD2_DELETE), `emblem_schoolflag` LOD0 only (LOD1_EXTRA), stripes / flag
    mast / lamps LOD0 only (kit LOD1_DELETE). fine: the kit's fine=True geometry and NO modeled racks (KIT_ROWS replace
    them)."""
    from cs2_bldg import WallRef
    P = []
    fk = {"fine": True} if fine else {}
    # S1-S4 boards (label quads stamped by recipe.labels "display" entries)
    for nm, side, plane, u, z, w, h, mat in BOARDS:
        P += K.sign_board(nm, WallRef(side, plane), u, z, w, h, mat=mat)
    # S7 ski racks with real gear (M10). The fine-detail pass hosts the kit racks instead
    if not fine:
        for nm, x, y, gear in RACKS:
            P += K.ski_rack_frame(nm, x, y, slots=8, mat="galv", along="Y", skis=gear,
                                  ski_mat="accent", gear=True)
    # S8 flag: the cloth is two label quads (white skier on red), facing the road
    fx, fy, fh, cloth = FLAG
    P += K.flag_mast("school", fx, fy, h=fh, flag=cloth, along="Y", face=True, **fk)
    # S9 nosing stripes: the 4 door steps (outer 0.05 m)
    _s0, s1, sd = STEP
    for nm, side, xw, y, w, _hh in DOORS:
        sg = 1.0 if side == "+X" else -1.0
        xc = xw + sg * (sd - 0.025)
        y0, y1 = y - w / 2 - STEP_SIDE, y + w / 2 + STEP_SIDE
        P += K.safety_stripe(f"step{nm}", (xc, y0), (xc, y1), s1)
    # revision 2: the red markings (the door numbering is gone)
    P += marking_parts(K, C)
    # S11 belfry glow: a lit floor on the lantern deck + the balustrade's inner faces
    cx, cy = TC
    # T87c (2026-10-19, item 10 "too bright, floating"): with fittings v1 the 9.0 m2 of lit floor (5.76) + balustrade faces
    # (3.3) are gone (a whole lit belfry read as a white-hot box at night). The light is ONE small lantern lens
    # (bell_lantern, in school_parts) at the vanilla lens scale
    if K.FITTINGS.get("version", 0) < 1:
        f, zf = BELFRY_FLOOR, DECK_Z1 + BELFRY_LIFT
        P += C.quads_part("lamp_belfryfloor", [([(cx - f, cy - f, zf), (cx + f, cy - f, zf),
                                                  (cx + f, cy + f, zf), (cx - f, cy + f, zf)],
                                                 (0, 0, 1))], "lamp")
        h, t, a = DECK_HALF, 0.05, DECK_HALF - POST_W
        zr0, zr1 = zf, RAIL_TOP - 0.01
        xi0, xi1 = cx - h + t + BELFRY_LIFT, cx + h - t - BELFRY_LIFT
        yi0, yi1 = cy - h + t + BELFRY_LIFT, cy + h - t - BELFRY_LIFT
        P += C.quads_part("lamp_belfryrail", [
            ([(xi0, cy - a, zr0), (xi0, cy + a, zr0), (xi0, cy + a, zr1), (xi0, cy - a, zr1)], (1, 0, 0)),
            ([(xi1, cy + a, zr0), (xi1, cy - a, zr0), (xi1, cy - a, zr1), (xi1, cy + a, zr1)], (-1, 0, 0)),
            ([(cx + a, yi0, zr0), (cx - a, yi0, zr0), (cx - a, yi0, zr1), (cx + a, yi0, zr1)], (0, 1, 0)),
            ([(cx - a, yi1, zr0), (cx + a, yi1, zr0), (cx + a, yi1, zr1), (cx - a, yi1, zr1)], (0, -1, 0))],
            "lamp")
    # S12 sign lamps over the name board (lenses `lamp_sign<k>`, arms remapped to galv)
    for k, (y, z) in enumerate(SIGN_LAMPS):
        if K.FITTINGS.get("version", 0) >= 1:
            # T101 r3 (2026-10-19, DECISIONS 320: vanilla props first): the sign lamps are a matched pair of vanilla
            # WallLight03 goosenecks (cs2_fittings ROWS["school"]["wall"]). The modeled gooseneck (T102 r2) is out
            continue
        else:
            lp, _pt = K.lantern(f"sign{k}", (TW[1], y, z), "+X", kind="wall", h=0.18, w=0.25)
        P += lp
    return P


def carpet_parts(K, C, c):
    """One magic carpet (LOT frame) at the fixed GRADE: `carpet_skirt<t>` the closed-sided ramp
    from grade (open bottom: a ground part), `carpet_belt<t>` (rubber), `carpetrail_<t>` raised
    side covers (accent), `carpetrail_ramp<t>` the loading ramp, `carpet_skirt<t>deck` +
    `carpetdeck_<t>` the top platform (flush with the belt end), `stripe_ramp<t>` / `stripe_top<t>`."""
    tag, yc, xl, L, cov, wd, _bubble = c
    xt, xe = xl - L, xl - L - DECK_L
    hb, wb = BELT_W / 2.0, BELT_W / 2.0 + cov
    z0, zt = _carpet_z(c, xl), _carpet_z(c, xt)
    yl, yr = yc - wb, yc + wb
    P = []
    # closed-sided ramp: two trapezoid skirts + the loading-end face (the deck block closes the top)
    P += C.quads_part(f"carpet_skirt{tag}", [
        ([(xl, yl, 0.0), (xt, yl, 0.0), (xt, yl, zt), (xl, yl, z0)], (0, -1, 0)),
        ([(xl, yr, 0.0), (xt, yr, 0.0), (xt, yr, zt), (xl, yr, z0)], (0, 1, 0)),
        ([(xl, yl, 0.0), (xl, yr, 0.0), (xl, yr, z0), (xl, yl, z0)], (1, 0, 0))], "timber_heavy")
    P += C.quads_part(f"carpet_belt{tag}", [
        ([(xl, yc - hb, z0), (xt, yc - hb, zt), (xt, yc + hb, zt), (xl, yc + hb, z0)],
         (GRADE, 0.0, 1.0))], "rubber")
    rail = []
    ch = COVER_H
    for ya, yb, yin, yout, sg in ((yl, yc - hb, yc - hb, yl, 1.0), (yc + hb, yr, yc + hb, yr, -1.0)):
        rail.append(([(xl, ya, z0 + ch), (xt, ya, zt + ch), (xt, yb, zt + ch), (xl, yb, z0 + ch)],
                     (GRADE, 0.0, 1.0)))
        rail.append(([(xl, yin, z0), (xt, yin, zt), (xt, yin, zt + ch), (xl, yin, z0 + ch)],
                     (0.0, sg, 0.0)))
        rail.append(([(xl, yout, z0), (xt, yout, zt), (xt, yout, zt + ch), (xl, yout, z0 + ch)],
                     (0.0, -sg, 0.0)))
        rail.append(([(xl, ya, z0), (xl, yb, z0), (xl, yb, z0 + ch), (xl, ya, z0 + ch)], (1, 0, 0)))
        rail.append(([(xt, ya, zt), (xt, yb, zt), (xt, yb, zt + ch), (xt, ya, zt + ch)], (-1, 0, 0)))
    P += C.quads_part(f"carpetrail_{tag}", rail, "accent")

    def ramp(bm):
        lo_z = 0.02
        x_lo = xl + RAMP_L
        C.face(bm, [(xl, yc - hb, lo_z), (x_lo, yc - hb, lo_z), (x_lo, yc + hb, lo_z),
                    (xl, yc + hb, lo_z)], (0, 0, -1))
        C.face(bm, [(xl, yc - hb, lo_z), (x_lo, yc - hb, lo_z), (xl, yc - hb, z0)], (0, -1, 0))
        C.face(bm, [(xl, yc + hb, lo_z), (x_lo, yc + hb, lo_z), (xl, yc + hb, z0)], (0, 1, 0))
        C.face(bm, [(x_lo, yc - hb, lo_z), (x_lo, yc + hb, lo_z), (xl, yc + hb, z0),
                    (xl, yc - hb, z0)], (0.3, 0, 1))
    P += C.new_part(f"carpetrail_ramp{tag}", ramp, "accent")
    # the top platform (a ground block, open bottom) and its deck top
    yd0, yd1 = yc - wd / 2.0, yc + wd / 2.0
    P += C.quads_part(f"carpet_skirt{tag}deck", [
        ([(xe, yd0, 0.0), (xt, yd0, 0.0), (xt, yd0, zt), (xe, yd0, zt)], (0, -1, 0)),
        ([(xe, yd1, 0.0), (xt, yd1, 0.0), (xt, yd1, zt), (xe, yd1, zt)], (0, 1, 0)),
        ([(xe, yd0, 0.0), (xe, yd1, 0.0), (xe, yd1, zt), (xe, yd0, zt)], (-1, 0, 0)),
        ([(xt, yd0, 0.0), (xt, yl, 0.0), (xt, yl, zt), (xt, yd0, zt)], (1, 0, 0)),
        ([(xt, yr, 0.0), (xt, yd1, 0.0), (xt, yd1, zt), (xt, yr, zt)], (1, 0, 0))], "timber_heavy")
    P += C.quads_part(f"carpetdeck_{tag}", [([(xe, yd0, zt), (xt, yd0, zt), (xt, yd1, zt),
                                              (xe, yd1, zt)], (0, 0, 1))], "deck")
    # nosing: the loading edge (sunk 15 mm into the ramp / belt) and the landing edge on the deck
    hs = hb - 0.01                                  # 10 mm in from the ramp / cover sides
    P += K.safety_stripe(f"ramp{tag}", (xl + 0.025, yc - hs), (xl + 0.025, yc + hs), z0 - 0.015,
                         t=0.023)
    P += K.safety_stripe(f"top{tag}", (xt - 0.025, yc - hs), (xt - 0.025, yc + hs), zt)
    return P


def _hip_flashing(K, name, outer, inner, ends):
    """T303: ridge v2 hip caps (cs2_bldg._edge_flashing, 12 tris per hip) on a four-hip roof. Face i is outer[i], outer[i+1],
    inner[i+1], inner[i] (inner may repeat one apex); hip i runs outer[i] -> ends[i] between faces i and i - 1. Each cap
    starts up the hip until both legs stay inside the eave lines (kit hip_roof's rule). One `galv` part, no bevel."""
    from mathutils import Vector
    cg = K._Geo()
    pn = []
    for i in range(4):
        j = (i + 1) % 4
        nv = (Vector(outer[j]) - Vector(outer[i])).cross(Vector(inner[i]) - Vector(outer[i])).normalized()
        pn.append(nv if nv.z > 0 else -nv)
    hleg = 0.6 * K.RIDGE_LEG
    for i in range(4):
        ci, cr = Vector(outer[i]), Vector(ends[i])
        e = (cr - ci).normalized()
        s = 0.0
        for k in ((i + 1) % 4, (i - 1) % 4):
            ed = (Vector(outer[k]) - ci).normalized()
            th = math.acos(max(-1.0, min(1.0, ed.dot(e))))
            s = max(s, hleg / max(math.tan(th), 1e-3) + 0.01)
        K._edge_flashing(cg, ci + e * s, cr, pn[i], pn[(i - 1) % 4], leg=hleg)
    fo = cg.finish(name)
    fo["no_bevel"] = 1                      # sheet flashing: no 2 cm bevel (hip_roof's rule)
    return [(fo, "galv")]


def gallery_parts(C, c, gls=False):
    """The bubble carpet's covered gallery (LOT frame): plumb arched frames every GALLERY[3] m, standing on the side covers.
    `gallery_side` dark tinted side panels (glass_dark), `gallery_roof` the frosted arc (trim_white: an OPAQUE baked panel,
    see-through glass is unverified in our pipeline), `gallery_in` the inside (seen through the open ends), `galleryrib_<t>`
    white stiles on the sides + frame strips over the arc.

    gls (T95, cad-review-2026-10-19 section 6, lodge.py --glass gls): the most CAD-looking object of the resort (a white
    plastic tube, shot 22.17) becomes a clear tunnel. `gallery_side` / `gallery_roof` go to the plain-glass `_Gls` sub-mesh
    (RECIPE.gls_extra, DECISIONS 281), the ribs are `galv` aluminum hoops, and the code drops the opaque inner skin
    `gallery_in` (the double-sided glass shows the belt). The arc has the review's 12 facets (15 deg steps, +252 LOD0 tris).
    T101 (DECISIONS 317) moved the rooftop units to vanilla rows, which pays for it under the 7,000 cap at weather level 0
    (the integration build had kept 6 facets: 7,170 with 12)."""
    tag, yc, xl, L, _cov, _wd, _b = c
    xt = xl - L
    a, hs, rise, step = GALLERY

    def zc(x):
        return _carpet_z(c, x) + COVER_H

    # profile (lateral v, height h above the cover top): side, 3 (gls: 6) arc segments, apex, mirrored
    arc = [(-a * math.cos(math.radians(t)), hs + rise * math.sin(math.radians(t)))
           for t in ((0.0, 15.0, 30.0, 45.0, 60.0, 75.0, 90.0) if gls else (0.0, 30.0, 60.0, 90.0))]
    prof = [(-a, 0.0)] + arc + [(-v, h) for v, h in reversed(arc[:-1])] + [(a, 0.0)]
    segs = list(zip(prof, prof[1:]))                # 8 segments: side, 3 + 3 arc, side

    def pt(x, v, h):
        return (x, yc + v, zc(x) + h)

    def seg_quad(x0, x1, p, q, off=0.0):
        (v0, h0), (v1, h1) = p, q
        nv, nh = (h1 - h0), -(v1 - v0)              # a normal of the segment in (v, h)
        n = math.hypot(nv, nh)
        nv, nh = nv / n, nh / n
        if nv * ((v0 + v1) / 2) + nh * ((h0 + h1) / 2 - hs * 0.5) < 0:
            nv, nh = -nv, -nh                       # outward (away from the tunnel axis)
        ov, oh = nv * off, nh * off
        pts = [pt(x0, v0 + ov, h0 + oh), pt(x1, v0 + ov, h0 + oh),
               pt(x1, v1 + ov, h1 + oh), pt(x0, v1 + ov, h1 + oh)]
        return pts, (0.0, nv, nh)

    side_q, roof_q, in_q = [], [], []
    for i, (p, q) in enumerate(segs):
        pts, out = seg_quad(xl, xt, p, q)
        (side_q if i in (0, len(segs) - 1) else roof_q).append((pts, out))
        ipts, _o = seg_quad(xl, xt, p, q, off=-PANEL_T)    # the panel's inner skin (no weld)
        in_q.append((ipts[::-1], (-out[0], -out[1], -out[2])))
    P = C.quads_part("gallery_side", side_q, "glass_dark")
    P += C.quads_part("gallery_roof", roof_q, "glass_dark" if gls else "trim_white")
    if not gls:
        P += C.quads_part("gallery_in", in_q, "trim_white")
    n = int(round(L / step))
    rib = []
    # cull kit v2 (T273): through the clear tunnel (gls) a camera sees each hoop from inside, where the stile and arc strips
    # had no face (the see-through gate: 7 FAIL, 480-680 px at 20 m). Each hoop gets its inner faces: the stiles 2 mm
    # outside the glass, the arc strips 3 mm under their outer face (no cheeks needed). +28 tris per hoop
    import cs2_bldg
    inner = gls and cs2_bldg.CULL_KIT.get("version", 1) >= 2
    for k in range(n + 1):
        x = xl - L * k / n
        xa, xb = x + RIB_W / 2.0, x - RIB_W / 2.0
        if xa > xl:
            xa, xb = xl, xl - RIB_W
        if xb < xt:
            xa, xb = xt + RIB_W, xt
        for i, (p, q) in enumerate(segs):
            if i in (0, len(segs) - 1):             # side stile: its outer face + two cheeks
                (v0, h0), (_v1, h1) = p, q
                sg = -1.0 if v0 < 0 else 1.0
                vo = v0 + sg * STILE_D
                rib.append(([pt(xa, vo, h0), pt(xb, vo, h0), pt(xb, vo, h1), pt(xa, vo, h1)],
                            (0.0, sg, 0.0)))
                for xx, sx in ((xa, 1.0), (xb, -1.0)):
                    rib.append(([pt(xx, v0, h0), pt(xx, vo, h0), pt(xx, vo, h1), pt(xx, v0, h1)],
                                (sx, 0.0, 0.0)))
                if inner:
                    vi = v0 + sg * 0.002
                    rib.append(([pt(xa, vi, h0), pt(xa, vi, h1), pt(xb, vi, h1), pt(xb, vi, h0)], (0.0, -sg, 0.0)))
                    # B2 (2026-12-03, see-through gate): the stile box was open at its top, where the arc strip starts
                    # RIB_OUT out (inside the 0.04 m stile depth): from above the open top showed the ground through the
                    # hoop (h2-h8, 4.1-6.7 px). A top cap closes it (+4 tris per hoop). The +side segment runs top to
                    # bottom (h0 = hs), so the top is max(h0, h1): b2s2 capped that side's foot and kept 7 FAILs there
                    ht = max(h0, h1)
                    rib.append(([pt(xa, vi, ht), pt(xa, vo, ht), pt(xb, vo, ht), pt(xb, vi, ht)], (0.0, 0.0, 1.0)))
            else:                                   # arc: an offset frame strip
                # B2 (2026-12-03): over the clear tunnel the strip sits RIB_OUT_GLS (6 mm) proud, not RIB_OUT (2 cm), so the
                # cheekless slot between the glass and the strip's inner face is 3 mm (0 tris; cheeks would cost 48 tris a
                # hoop). The see-through gate still shows ONE sliver (b2s3 5.8 px at the middle hoop, b2s6 4.0 px at the
                # last one, 1.1 px thick, 1 solid view of ~500, it moves between builds): allowlisted (tests/data/see_through_allow.json, SkiSchool)
                ro = RIB_OUT_GLS if inner else RIB_OUT
                rib.append(seg_quad(xa, xb, p, q, off=ro))
                if inner:
                    ipts, (_x, nv, nh) = seg_quad(xa, xb, p, q, off=ro - 0.003)
                    rib.append((ipts[::-1], (0.0, -nv, -nh)))
    P += C.quads_part(f"galleryrib_{tag}", rib, "galv" if gls else "trim_white")
    return P


def lesson_sign(K, name, x, y, fine=False):
    """T301: a lesson-meeting sign with its board ON the pole (LOT frame), the part names and the face of
    cs2_bldg.post_sign (`sign_<n>_post`, `sign_<n>_frame`, `sign_<n>_face`) so the LOD lists, weights and the sign set
    route it as before. The board box LESSON_SIZE square x LESSON_T is centered over the pole axis (post_sign hangs it in
    front of the pole, where the pole would cover a back label). The pole (6 seg uncapped at the foot, fine: 12 seg + top
    cap, as post_sign) ends LESSON_R inside the board, its 6-seg corners 5 mm inside the board's faces."""
    from mathutils import Vector
    w = h = LESSON_SIZE
    z0, zt, zb = K.GROUND_LIFT, LESSON_TOP, LESSON_TOP - LESSON_SIZE
    if LESSON_R >= LESSON_T / 2.0:
        raise ValueError(f"lesson_sign {name}: pole r {LESSON_R} pokes out of a {LESSON_T} m board")
    _n, tv = K._SIDES[LESSON_FACING]
    wall = K.WallRef(LESSON_FACING, x)
    uc = Vector((float(x), float(y), 0.0)).dot(tv)
    ztop = zb + LESSON_R
    if fine:
        parts = K._single(f"sign_{name}_post",
                          lambda g: g.cyl((x, y, z0), (x, y, ztop), LESSON_R, 12, cap0=False, cap1=True), "galv")
    else:
        parts = K._single(f"sign_{name}_post",
                          lambda g: g.cyl((x, y, z0), (x, y, ztop), LESSON_R, 6, cap0=False), "galv")
    lo, hi = K._wall_aabb(wall, uc - w / 2, uc + w / 2, zb, zt, -LESSON_T / 2.0, LESSON_T / 2.0)
    parts += K._single(f"sign_{name}_frame", lambda g: g.aabb(lo, hi), "trim_white")
    parts += K.pane_quad(f"sign_{name}_face", wall, uc - w / 2, uc + w / 2, zb, zt,
                         d=LESSON_T / 2.0 + K.LABEL_PROUD, mat="label")
    return parts


def yard_parts(K, C, fine=False, gls=False):
    """The revision-2 back yard (LOT frame): both carpets, the bubble gallery, the maze at
    carpet A's loading end, the lesson signs, the slalom cones (legacy path) and the pennants.
    gls (lodge.py --glass gls): the gallery is clear glass (gallery_parts)."""
    fk = {"fine": True} if fine else {}
    P = []
    for c in CARPETS:
        P += carpet_parts(K, C, c)
        if c[6]:
            P += gallery_parts(C, c, gls=gls)
    # S6 maze at carpet A's loading end (galv posts, slot-2 tape)
    P += K.maze_fence("carpet", MAZE_SEGS, h=1.0, post_every=MAZE_POST, **fk)
    # S5 lesson-meeting signs out in the yard, facing it (T301: lesson_sign). Their back labels sit LABEL_PROUD off the
    # board's back: cs2_signset.BACK_FACES must hold that depth
    import cs2_signset
    back = cs2_signset.BACK_FACES.get(SIGN_SET.prop, {})
    want = round(LESSON_T + 2.0 * K.LABEL_PROUD, 6)
    if any(round(back.get(f"sign_lesson{k}_face", -1.0), 6) != want for k in range(len(LESSON_Y))):
        raise RuntimeError(f"school: cs2_signset.BACK_FACES lesson depths {back} != {want}")
    for k, y in enumerate(LESSON_Y):
        P += lesson_sign(K, f"lesson{k}", LESSON_X, y, fine=fine)
    if not fine:                                # fine: SafetyConeRandom01 rows (design A.2)
        for k, (x, y) in enumerate(CONES):
            P += C.cyl_part(f"cone_{k}", (x, y, 0.02), (x, y, 0.02 + CONE_H), CONE_R,
                            "accent", segs=8, r1=0.0)
    for k, (x, y) in enumerate(PENNANTS):
        # B2 (see-through gate, 12.4 px at pennant 0's hoist): the ripple cloth starts inside the mast (flag_mast hoist)
        P += K.flag_mast(f"corral{k}", x, y, h=2.0, flag=(0.35, 0.25), hoist=K.FLAG_HOIST_IN, **fk)
    return P


def massing_volumes():
    """The G10b check boxes (LOT frame): GF, UF up to its old flat-roof wall top (conservative
    under the monopitch), the tower."""
    gx0, gx1, gy0, gy1 = GF
    ux0, ux1 = UF[0], UF[1]
    tx0, tx1, ty0, ty1 = TW
    return [((gx0 + OX, gy0, 0.0), (gx1 + OX, gy1, GF_TOP)),
            ((ux0 + OX, gy0, GF_TOP), (ux1 + OX, gy1, UF_TOP)),
            ((tx0 + OX, ty0, 0.0), (tx1 + OX, ty1, TOWER_WALL_TOP))]


def build(recipe, opts):
    import cs2_bldg as K
    import cs2_kit
    C = load_civic()
    from cs2_bldg import WallRef, WinSpec
    fine = bool(getattr(recipe, "fine_detail", False))
    built = opts.get("look") == "built"           # lodge.py --look built: the walls of school_built.py
    door_rows = DOORS
    if built:
        import types
        import school_built as SB
        names = types.SimpleNamespace(**globals())
        door_rows = DOORS + (SB.YARD_DOOR,)
    P = []
    gx0, gx1, gy0, gy1 = GF
    ux0, ux1 = UF[0], UF[1]
    tx0, tx1, ty0, ty1 = TW

    # ---- GF walls: three boxes, the tower footprint left out (M4) ------------------------
    P += _boxes(C, "wall_gf", [
        ((gx0, gy0, 0.0), (gx1, ty0, GF_TOP), ("-Z", "+Z", "+Y")),
        ((gx0, ty1, 0.0), (gx1, gy1, GF_TOP), ("-Z", "+Z", "-Y")),
        ((gx0, ty0, 0.0), (tx0, ty1, GF_TOP), ("-Z", "+Z", "+Y", "-Y", "+X"))], "siding_paint")
    # ---- UF walls (revision 2): tops follow the roof underside, the tower left out --------
    zf, zb = roof_bot(ux1), roof_bot(ux0)
    P += C.quads_part("wall_uf", [
        ([(ux1, gy0, GF_TOP), (ux1, ty0, GF_TOP), (ux1, ty0, zf), (ux1, gy0, zf)], (1, 0, 0)),
        ([(ux1, ty1, GF_TOP), (ux1, gy1, GF_TOP), (ux1, gy1, zf), (ux1, ty1, zf)], (1, 0, 0)),
        ([(ux0, gy0, GF_TOP), (ux0, gy1, GF_TOP), (ux0, gy1, zb), (ux0, gy0, zb)], (-1, 0, 0)),
        ([(ux0, gy0, GF_TOP), (ux1, gy0, GF_TOP), (ux1, gy0, zf), (ux0, gy0, zb)], (0, -1, 0)),
        ([(ux0, gy1, GF_TOP), (ux1, gy1, GF_TOP), (ux1, gy1, zf), (ux0, gy1, zb)], (0, 1, 0))],
        "siding_paint")

    # ---- tower: front from grade (field cell left out), sides / back where exposed -----
    fy0, fy1, fz0, fz1 = FIELD
    zs_front = [0.0, GF_TOP, fz0, fz1, TOWER_WALL_TOP]
    polys = C.grid_quads(lambda u, v: (tx1, u, v), [ty0, fy0, fy1, ty1], zs_front, (1, 0, 0),
                         skip={(1, 2)})
    for yw, out in ((ty0, (0, -1, 0)), (ty1, (0, 1, 0))):
        polys += C.grid_quads(lambda u, v, yw=yw: (u, yw, v), [ux1, tx1],
                              [ROOF_GF_Z, ROOF_UF_Z, TOWER_WALL_TOP], out)
        polys.append(([(tx0, yw, roof_top(tx0)), (ux1, yw, roof_top(ux1)),
                       (ux1, yw, TOWER_WALL_TOP), (tx0, yw, TOWER_WALL_TOP)], out))
    polys += C.grid_quads(lambda u, v: (tx0, u, v), [ty0, ty1], [roof_top(tx0), TOWER_WALL_TOP],
                          (-1, 0, 0))
    P += C.quads_part("wall_tower", polys, "siding_paint")
    P += C.quads_part(FIELD_FACE, [([(tx1, fy0, fz0), (tx1, fy1, fz0), (tx1, fy1, fz1),
                                     (tx1, fy0, fz1)], (1, 0, 0))], "siding_paint")

    # ---- GF flat roof strip (the canopy with the white fascia), the UF monopitch (rev 2) --
    P += C.quads_part("roof_gf", [
        ([(ux1, gy0, ROOF_GF_Z), (gx1, gy0, ROOF_GF_Z), (gx1, ty0, ROOF_GF_Z), (ux1, ty0, ROOF_GF_Z)], (0, 0, 1)),
        ([(ux1, ty1, ROOF_GF_Z), (gx1, ty1, ROOF_GF_Z), (gx1, gy1, ROOF_GF_Z), (ux1, gy1, ROOF_GF_Z)], (0, 0, 1))],
        "slate")                                                               # T69
    P += roof_parts(C)
    P += glulam_parts(C)

    # ---- white GF band, stopping at the tower corner boards (M4) -------------------------
    b = BAND_PROUD
    cb = CORNER / 2.0
    z0, z1 = BAND_GF
    P += _boxes(C, "fascia_gf", [
        ((gx1, gy0, z0), (gx1 + b, ty0 - cb, z1), ("-X", "-Y")),
        ((gx1, ty1 + cb, z0), (gx1 + b, gy1, z1), ("-X", "+Y")),
        ((gx0 - b, gy0 - b, z0), (gx1 + b, gy0, z1), ("+Y",)),
        ((gx0 - b, gy1, z0), (gx1 + b, gy1 + b, z1), ("-Y",)),
        ((gx0 - b, gy0, z0), (gx0, gy1, z1), ("+X", "-Y", "+Y"))], "trim_white")

    # ---- grade band (ground), gaps at the doors ---------------------------------------
    gp = GRADE_PROUD
    gaps_front = sorted((dy - w / 2 - STEP_SIDE, dy + w / 2 + STEP_SIDE)
                        for _n, s, _x, dy, w, _h in door_rows if s == "+X")
    gaps_back = sorted((dy - w / 2 - STEP_SIDE, dy + w / 2 + STEP_SIDE)
                       for _n, s, _x, dy, w, _h in door_rows if s == "-X")

    def runs(a0, a1, gaps):
        out, cur = [], a0
        for g0, g1 in gaps:
            out.append((cur, g0))
            cur = g1
        out.append((cur, a1))
        return [(s0, s1) for s0, s1 in out if s1 - s0 > 1e-6]
    gb = []
    for y0, y1 in runs(gy0, gy1, gaps_front):
        gb.append(((gx1, y0, 0.0), (gx1 + gp, y1, GRADE_H), ("-X", "-Z")))
    for y0, y1 in runs(gy0, gy1, gaps_back):
        gb.append(((gx0 - gp, y0, 0.0), (gx0, y1, GRADE_H), ("+X", "-Z")))
    gb.append(((gx0 - gp, gy0 - gp, 0.0), (gx1 + gp, gy0, GRADE_H), ("+Y", "-Z")))
    gb.append(((gx0 - gp, gy1, 0.0), (gx1 + gp, gy1 + gp, GRADE_H), ("-Y", "-Z")))
    P += _boxes(C, "band_grade", gb, "concrete")

    # ---- white corner boards (trim_: LOD2 delete), UF corners up to the roof underside ---
    def cbox(x, y, z0, z1):
        return ((x - cb, y - cb, z0), (x + cb, y + cb, z1), ())
    corners = [cbox(x, y, GRADE_H, BAND_GF[0]) for x in (gx0, gx1) for y in (gy0, gy1)]
    corners += [cbox(x, y, BAND_GF[1], roof_bot(x)) for x in (gx0, ux1) for y in (gy0, gy1)]
    corners += [cbox(tx1, y, GRADE_H, TOWER_WALL_TOP) for y in (ty0, ty1)]
    corners += [cbox(tx0, y, roof_top(tx0 + cb), TOWER_WALL_TOP) for y in (ty0, ty1)]
    P += _boxes(C, "trim_corner", corners, "trim_white")

    # ---- truncated hip tower roof, fascia, soffit (recipe-local: kit hip_roof is full) -
    o0x, o1x, o0y, o1y = tx0 - TOWER_OVER, tx1 + TOWER_OVER, ty0 - TOWER_OVER, ty1 + TOWER_OVER
    cx, cy = TC
    h = DECK_HALF
    te = TOWER_EAVE_TOP
    outer = [(o0x, o0y, te), (o1x, o0y, te), (o1x, o1y, te), (o0x, o1y, te)]
    inner = [(cx - h, cy - h, DECK_Z0), (cx + h, cy - h, DECK_Z0), (cx + h, cy + h, DECK_Z0),
             (cx - h, cy + h, DECK_Z0)]
    roof = []
    for i in range(4):
        j = (i + 1) % 4
        mid = ((outer[i][0] + outer[j][0]) / 2 - cx, (outer[i][1] + outer[j][1]) / 2 - cy, 2.0)
        roof.append(([outer[i], outer[j], inner[j], inner[i]], mid))
    P += C.quads_part("roof_tower", roof, "metal_roof")
    if K.RIDGE.get("version", 0) >= 2:
        # T303 (1.1 backlog, B2 2026-12-03): the four hips met bare. Each face's standing seams run down its own slope (the
        # planar UV is right), so at a hip the seams of two faces meet at an angle: the "mismatched roof lines" / chevron
        # fold of the shot. A real hip roof caps that joint, and the kit's hip_roof does under ridge v2: the same bent
        # flashing here (_hip_flashing, 12 tris per hip, +48), ended at the deck corner
        P += _hip_flashing(K, "ridge_tower", outer, inner, inner)
    fz = te - TOWER_FASCIA
    fas, sof = [], []
    wall_r = [(tx0, ty0), (tx1, ty0), (tx1, ty1), (tx0, ty1)]
    for i in range(4):
        j = (i + 1) % 4
        (ax, ay, _), (bx, by, _) = outer[i], outer[j]
        out = ((ax + bx) / 2 - cx, (ay + by) / 2 - cy, 0.0)
        fas.append(([(ax, ay, fz), (bx, by, fz), (bx, by, te), (ax, ay, te)], out))
        sof.append(([(ax, ay, fz), (bx, by, fz), (wall_r[j][0], wall_r[j][1], fz),
                     (wall_r[i][0], wall_r[i][1], fz)], (0, 0, -1)))
    P += C.quads_part("fascia_tower", fas, "trim_white")
    P += C.quads_part("soffit_tower", sof, "trim_white")

    # ---- lantern (belfry) -------------------------------------------------------------
    # T302 (1.1 backlog, B2 2026-12-03): the belfry's white boards were flat paint while the boards below (fascia_gf, the
    # tower fascia) carry the trim pass's painted-grain strip (trim v1: fascia_ parts on trim_white -> trim_grain_w, under
    # slots v2 trim_grain_s2, the slot-2 white). The horizontal belfry boards take the fascia_ prefix so the same ONE
    # remap (cs2_tilesheet.trim_remap) grains them: the deck and cornice EDGE bands (their wide top / bottom stay
    # lanterncap_: a strip face must fit the 0.52 m band), the rails and the head boards. lod2_keep holds the ones LOD2
    # kept before (kit LOD2_DELETE drops fascia_); the rails stay LOD2-deleted as lanternrail_ was. Same faces, same tris.
    # The posts stay flat, like the corner boards below them. The deck floor (the belfry face the high camera sees most) was
    # a flat white slab too; it is metal-clad like the two roofs around it (metal_roof, 0 tris)
    sides = ("-Z", "+Z")
    P += _boxes(C, "lanterncap_deck", [((cx - h, cy - h, DECK_Z0), (cx + h, cy + h, DECK_Z1),
                                        ("-X", "+X", "-Y", "+Y"))], "metal_roof")
    P += _boxes(C, "fascia_belfrydeck", [((cx - h, cy - h, DECK_Z0), (cx + h, cy + h, DECK_Z1), sides)],
                "trim_white")
    pw = POST_W
    posts = [((cx + sx * (h - pw / 2) - pw / 2, cy + sy * (h - pw / 2) - pw / 2, DECK_Z1),
              (cx + sx * (h - pw / 2) + pw / 2, cy + sy * (h - pw / 2) + pw / 2, POST_TOP),
              ("-Z", "+Z")) for sx in (-1, 1) for sy in (-1, 1)]
    P += _boxes(C, "lanterncol_school", posts, "trim_white")
    rails, heads = [], []
    a0, a1 = -h + pw, h - pw
    t = 0.05
    for side in ("-X", "+X", "-Y", "+Y"):
        if side in ("-X", "+X"):
            xx = cx + (-h if side == "-X" else h - t)
            rails.append(((xx, cy + a0, DECK_Z1), (xx + t, cy + a1, RAIL_TOP), ("-Z",)))
            heads.append(((xx, cy + a0, HEAD_Z[0]), (xx + t, cy + a1, HEAD_Z[1]), ("+Z",)))
        else:
            yy = cy + (-h if side == "-Y" else h - t)
            rails.append(((cx + a0, yy, DECK_Z1), (cx + a1, yy + t, RAIL_TOP), ("-Z",)))
            heads.append(((cx + a0, yy, HEAD_Z[0]), (cx + a1, yy + t, HEAD_Z[1]), ("+Z",)))
    P += _boxes(C, "fascia_belfryrail", rails, "trim_white")
    P += _boxes(C, "fascia_belfryhead", heads, "trim_white")
    c0, c1, ch = CORNICE
    P += _boxes(C, "lanterncap_cornice", [((cx - ch, cy - ch, c0), (cx + ch, cy + ch, c1),
                                           ("-X", "+X", "-Y", "+Y"))], "trim_white")
    P += _boxes(C, "fascia_belfrycornice", [((cx - ch, cy - ch, c0), (cx + ch, cy + ch, c1), sides)],
                "trim_white")
    apex = c1 + ch * 0.4663076581549986         # tan(25 deg)
    base4 = [(cx - ch, cy - ch, c1), (cx + ch, cy - ch, c1), (cx + ch, cy + ch, c1),
             (cx - ch, cy + ch, c1)]
    pyr = []
    for i in range(4):
        j = (i + 1) % 4
        out = ((base4[i][0] + base4[j][0]) / 2 - cx, (base4[i][1] + base4[j][1]) / 2 - cy, 1.0)
        pyr.append(([base4[i], base4[j], (cx, cy, apex)], out))
    P += C.quads_part("lanterncap_roof", pyr, "metal_roof")
    if K.RIDGE.get("version", 0) >= 2:
        # T303, B2 critique: the belfry pyramid showed the same bare chevron. The same caps (+48), ended 0.10 m from the
        # axis in plan, under the spire base (r 0.08)
        tip = (cx, cy, apex)
        f = 0.10 / (ch * math.sqrt(2.0))
        ends = [tuple(tip[a] + (b[a] - tip[a]) * f for a in range(3)) for b in base4]
        P += _hip_flashing(K, "ridge_lantern", base4, [tip] * 4, ends)
    P += C.cyl_part("lanterncap_spire", (cx, cy, apex - 0.08), (cx, cy, SPIRE_TOP), 0.08, "galv",
                    segs=6, cap0=False, r1=0.0)
    bz0, bz1, br0, br1 = BELL
    P += C.cyl_part("bell_school", (cx, cy, bz0), (cx, cy, bz1), br0, "galv", segs=10, r1=br1)
    # T69: the lamp cone hangs: a cross beam between two opposite head boards (ends 3 cm into them, inside their z span so no
    # coplanar face) and a hanger rod from the beam into the cone top (2 cm each end)
    P += _boxes(C, "bell_beam", [((cx - h + 0.02, cy - 0.07, HEAD_Z[0] + 0.03), (cx + h - 0.02, cy + 0.07, HEAD_Z[0] + 0.17), ())],
                "trim_white")
    P += C.cyl_part("bell_hanger", (cx, cy, bz1 - 0.02), (cx, cy, HEAD_Z[0] + 0.05), 0.04, "galv", segs=6)
    if K.FITTINGS.get("version", 0) >= 1:
        # T101 r3 (2026-10-19, DECISIONS 320: vanilla props first): NO belfry light at all (the hung lantern read as hanging
        # in front of / inside the bell).
        # No lens, no glow, no emissive in the belfry. (T87c before it: a LANTERN hung from the cross beam beside the bell: a
        # rod from the beam (underside 13.18) into a cone cap, an 8-seg lens 0.18 m across x 0.22 m (0.124 m2 lit, the scale
        # of a vanilla wall-light lens, and the prefab keeps the vanilla house intensity 0.6, prop-emissive-lights.md section
        # 1.1) and a base plate. The old 0.5 x 0.5 m lit quad floated at 13.10 and the 2.4 m lit floor + balustrade faces
        # (together 9.0 m2) are gone with it (above). z0 / z1 = LANTERN_Z. Every piece overlaps its neighbor by >= 1 cm
        pass
    else:
        P += C.quads_part("lamp_glow", [([(cx - 0.25, cy - 0.25, GLOW_Z), (cx + 0.25, cy - 0.25, GLOW_Z),
                                          (cx + 0.25, cy + 0.25, GLOW_Z), (cx - 0.25, cy + 0.25, GLOW_Z)],
                                         (0, 0, -1))], "lamp")

    # ---- windows (kit window_bay, frames remapped to white) ---------------------------
    front = WallRef("+X", gx1)
    for k, (y0, y1, n) in enumerate(STOREFRONTS):
        P += K.window_bay(f"store{k}", front, y0, y1, WinSpec(y1 - y0, 2.40, 0.45, lights=n),
                          room="store")
    south = WallRef("-Y", gy0)
    P += K.window_bay("corral", south, CORRAL_WIN[0], CORRAL_WIN[1],
                      WinSpec(CORRAL_WIN[1] - CORRAL_WIN[0], 1.80, 0.60, lights=3), room="store")
    w6, h6 = WIN6
    uf_front = WallRef("+X", ux1)
    if built:
        P += SB.front(names, uf_front) + SB.back(names, WallRef("-X", gx0)) + SB.awning(gx0) + SB.collar(names) + SB.gutters(names)
    for k, y in enumerate(() if built else UF_FRONT_Y):
        P += K.window_bay(f"uff{k}", uf_front, y - w6 / 2, y + w6 / 2,
                          WinSpec(w6, h6, 4.30, lights=3, rows=2), room="upper")
    back = WallRef("-X", gx0)
    bw, bh, bs, bl, br = BACK_UF_WIN
    for k, y in enumerate(() if built else BACK_Y):
        u = -y
        P += K.window_bay(f"backg{k}", back, u - w6 / 2, u + w6 / 2,
                          WinSpec(w6, h6, 0.90, lights=3, rows=2), room="back")
        P += K.window_bay(f"backu{k}", back, u - bw / 2, u + bw / 2,
                          WinSpec(bw, bh, bs, lights=bl, rows=br), room="back")
    north = WallRef("+Y", gy1)
    for k, (x, sill) in enumerate(SIDE_N):
        u = -x
        P += K.window_bay(f"sn{k}", north, u - w6 / 2, u + w6 / 2,
                          WinSpec(w6, h6, sill, lights=3, rows=2), room="back")
    for k, (x, sill) in enumerate(SIDE_S):
        P += K.window_bay(f"ss{k}", south, x - w6 / 2, x + w6 / 2,
                          WinSpec(w6, h6, sill, lights=3, rows=2), room="back")
    tfront = WallRef("+X", tx1)
    P += K.window_bay("twf", tfront, TC[1] - 0.6, TC[1] + 0.6, WinSpec(1.2, 1.4, 8.4, lights=2),
                      room="tower")
    tsouth = WallRef("-Y", ty0)
    P += K.window_bay("tws", tsouth, 1.0, 2.0, WinSpec(1.0, 1.2, 8.6, lights=2), room="tower")
    if built:
        P += SB.slits(names, tsouth, WallRef("+Y", ty1))
    for tag, wall, u in () if built else (("slits", tsouth, 2.75), ("slitn", WallRef("+Y", ty1), -2.75)):
        P += K.window_bay(tag, wall, u - 0.15, u + 0.15, WinSpec(0.30, 0.90, 4.4, lights=1),
                          room="tower", sill_board=False, head_board=False)

    # ---- doors (cs2_kit.door, white) on closed concrete steps --------------------------
    s0, s1, sd = STEP
    step_base = opts.get("step_base") == "v1"       # STEP_BASE_GROUND: steps as engine-base ground parts
    for nm, side, xw, y, w, hh in door_rows:
        sg = 1.0 if side == "+X" else -1.0
        xs = sorted((xw, xw + sg * sd))
        if step_base:
            P += K.box_part(f"step_{nm}", (xs[0], y - w / 2 - STEP_SIDE, 0.0),
                            (xs[1], y + w / 2 + STEP_SIDE, s1), "concrete", ground=True,
                            drop=("-X",) if side == "+X" else ("+X",))
        else:
            P += K.box_part(f"step_{nm}", (xs[0], y - w / 2 - STEP_SIDE, s0),
                            (xs[1], y + w / 2 + STEP_SIDE, s1), "concrete",
                            drop=("-X",) if side == "+X" else ("+X",))
        if K.DOOR_KIT["version"] == 2:  # door kit v2 (utility): recessed steel leaf, posts + header.
            # the photo's two STAFF ONLY doors (MARK_DOORS) are flush, the others get a vision panel
            u = y if side == "+X" else -y
            P += K.door_unit(nm, WallRef(side, xw), u, w, hh, s1,
                             room="store" if side == "+X" else "back",
                             vision=nm not in {d for _t, d in MARK_DOORS},
                             leaf_key="trim_white", casing_key="trim_paint", liner_key="trim_paint")
            continue
        for o, _q in cs2_kit.door(nm, w=w, h=hh, loc=(xw, y, s1), facing=side):
            P.append((o, "trim_white"))

    # ---- entry lanterns (beside the main door). fine: vanilla WallLightShortRange rows (H4)
    if not fine:
        for tag, y in ENTRY_LAMPS:
            lp, _pt = K.lantern(tag, (tx1, y, ENTRY_LAMP_Z), "+X", kind="wall", h=0.35, w=0.20)
            P += lp

    # ---- downspouts (front only: the back is the HIGH side of the monopitch), HVAC on the slope
    # close look (2026-10-17, coordinator): with fittings the two downpipes go: the school has no gutter (Palisades
    # photos), and a pipe that starts in a drip-edge fascia reads as an error at 1.5 m
    for nm, x, y, zt, nrm in (() if K.FITTINGS.get("version", 0) >= 1 else
                              (("fs", gx1 + 0.10, gy0 + 0.30, ROOF_GF_Z, "-X"),
                               ("fn", gx1 + 0.10, gy1 - 0.30, ROOF_GF_Z, "-X"))):
        P += K.downspout(nm, x, y, zt, nrm, size=0.08, wall_gap=0.06, z_bottom=0.20,
                         shoe_dir="+X")      # fittings v1: the shoe kicks out (nrm points at the wall)
    for k, (x, y) in enumerate(HVAC):
        if K.FITTINGS.get("version", 0) >= 1:
            # T101 (DECISIONS 305 / 317, vanilla props first): only the level curb is ours. The unit on it is a vanilla
            # ACMachineRoofRandom01 row (cs2_fittings ROWS["school"]["curb"]). T87b's modeled unit (cs2_bldg.rooftop_unit,
            # 284 tris) stays in the kit, unused here.
            # T101 r3 (2026-10-19, DECISIONS 320: vanilla props first): no curb either ("vanilla only, never ours"). The
            # units sit on the roof with no gap: cs2_fittings ROWS["school"]["roof"] seats ACMachineRoof02 / 03 on the
            # 13.5-deg slope.
            continue
        P += K.box_part(f"hvac_{'ab'[k]}", (x - 0.75, y - 0.5, roof_top(x + 0.75) - 0.05),
                        (x + 0.75, y + 0.5, roof_top(x - 0.75) + 0.75), "galv", drop=("-Z",))

    # ---- detail pass 1 + revision-2 markings on the building -----------------------------
    P += detail_parts(K, C, fine)

    # ---- into the lot frame, then the yard (revision 2) ---------------------------------
    _shift(P, OX)
    P += yard_parts(K, C, fine, gls=opts.get("glass") == "gls")

    # ---- material remap (kit hard-codes "trim" = slot 1 = barn red here) --------------
    if K.WINDOW_KIT["version"] == 2:     # window kit v2: warm off-white paint, weathered sills
        P = C.remat(P, (("sill_", "trim_paint_w"), ("head_", "trim_paint"), ("jamb_", "trim_paint"),
                        ("mull_", "trim_paint"), ("ctran_", "trim_paint"), ("reveal_", "trim_paint"),
                        ("sash_", "trim_paint"), ("lamp_main", "galv"), ("lamp_sign", "galv")))
    else:
        P = C.remat(P, (("sill_", "trim_white"), ("head_", "trim_white"), ("jamb_", "trim_white"),
                        ("mull_", "trim_white"), ("ctran_", "trim_white"), ("lamp_main", "galv"),
                        ("lamp_sign", "galv")))
    lenses = ("lamp_mainL", "lamp_mainR") + tuple(f"lamp_sign{k}" for k in range(len(SIGN_LAMPS)))
    P = [(o, "lamp" if o.name in lenses else k) for o, k in P]

    # ---- contracts on the parts (lot frame) -------------------------------------------
    C.assert_lot_margin(P, HALF_X, HALF_Y, 0.25, "school")
    C.check_coplanar(P, exempt=KIT_INTERNAL)
    C.check_inside(P, massing_volumes(), exempt=INSIDE_EXEMPT + ((tuple(f"sign_{t}_face" for t, _d in MARK_DOORS)
                                                               if K.DOOR_KIT["version"] == 2 else ())))   # door kit v2: placards on the recessed leaves
    if step_base:                               # the steps are ground parts now: they stay at every LOD
        opts["recipe_replace"] = {
            "ground_prefixes": tuple(recipe.ground_prefixes) + STEP_BASE_GROUND,
            "lod1_extra": tuple(p for p in recipe.lod1_extra if p not in STEP_BASE_GROUND),
            "lod2_extra": tuple(p for p in recipe.lod2_extra if p not in STEP_BASE_GROUND)}
    if built:
        replaced = opts.setdefault("recipe_replace", {})
        replaced["lod1_extra"] = tuple(replaced.get("lod1_extra", recipe.lod1_extra)) + SB.LOD1_GONE
        replaced["budget"] = SB.budget(recipe.budget)
        replaced["lod2_extra"] = tuple(replaced.get("lod2_extra", recipe.lod2_extra)) + SB.LOD1_GONE
        replaced["texpass"] = {**recipe.texpass, "drip_skip": SB.DRIP_SKIP}
    if opts.get("texpass", "off") != "off":     # T278: the v1 emblem on the tower field + the flags (v1_labels)
        opts.setdefault("recipe_replace", {})["labels"] = v1_labels()
    return P


# ======================================================================================
# Recipe
# ======================================================================================

RECIPE = FineRecipe(
    key="school", aliases=("ski-school",), letter="A",
    asset="SkiSchoolCommercialLow", prefab="SkiSchool", category="buildings",
    lot=LOT, base_mode="engine", plinth=None, yaw_deg=0.0, tex=2048, allow_4096=False,
    # B2 (2026-12-03): 7,000 -> 7,200 (tiled LOD0 7,145 at weather level 0: tower hip flashing +48, gallery stile caps +36,
    # the rest unattributed tile / strip cuts; the small-overage rule, <= 5 %)
    budget=Budget(6000, 7200, 2800, 500, 500),
    # texture pass (read ONLY under lodge.py --texpass): no under-eave band. On painted siding the "~w" cell is dirt, and
    # the wall under a deep eave is the cleanest, least faded part of a painted building (the 1.8 m back overhang, the
    # bubble gallery over the carpet skirt). The splash bands at grade and the sill drips stay. weather_level 0 = the
    # flag-off level the pass must keep (lodge.assert_texpass_level)
    texpass={"eave_h": 0.0, "weather_level": 0},
    massing="custom", builder=build,
    rooms={"store": (1, 1), "upper": (3, 1), "tower": (2, 2), "back": (4, 3)},
    interior="CommercialLow", slots=SLOTS,
    ground_prefixes=GROUND,
    arrival_prefixes=("door_main", "door_wing", FIELD_FACE, "win_store"),
    # lodge.delete_lists: LOD2 = kit LOD2_DELETE + lod2_extra (lod1_extra is NOT inherited)
    lod1_extra=LOD1_EXTRA,
    lod2_extra=LOD2_EXTRA,
    # lanterncol_school: kit LOD2_DELETE drops "lanterncol_", which left the lantern cap floating 1.95 m over the deck at
    # LOD2 (buildings-review-geometry F4). lod2_keep takes exact part names. fascia_uf: the monopitch's edge (revision 2)
    # closes the roof at LOD2
    lod2_keep=(FIELD_FACE, "fascia_gf", "fascia_uf", "lanterncol_school", "fascia_belfrydeck", "fascia_belfryhead",
               "fascia_belfrycornice"),
    # T95: under --glass gls the gallery tunnel is clear glass on the `_Gls` sub-mesh (gallery_parts)
    gls_extra=("gallery_side", "gallery_roof"),
    labels=((FIELD_FACE, None, {}),),      # painter bound in _labels() (needs the class)
    cull_ok=(),
    views=(("tower", (0.85, -0.55, 0.55)), ("carpets", (0.55, 1.0, 0.45)),
           ("bubble", (1.0, 0.15, 0.30))),
    notes="civic-sign contract section 2 + skeptic M4; detail pass 1; fine-detail step 2; "
          "REVISION 2 (twentieth look): no door numbers, the photos' red markings, a 13.5 deg "
          "monopitch UF roof with a braced back overhang, lot 4 x 5, both magic carpets in the "
          "back at 12 % on closed-sided ramps (the right one a covered bubble gallery)",
    weather=None,                          # set below (WEATHER)
    weights=(),                            # set below (WEIGHTS)
    sub_objects=SUB_OBJECTS + FINE_SUB_OBJECTS + KIT_ROWS + ESTOP_ROWS,
    # fine-detail pass (opt-in, lodge.py --no-fine restores `legacy`: this revision without it)
    fine_detail=True,
    sign_set=SIGN_SET,
    kit_colour_set=KIT_COLOUR_SET,
    legacy=(("sub_objects", SUB_OBJECTS),),
)


def _disp(face, *draws, symmetric=False):
    """A "display" label entry (cs2_bldg.display via make_painter, plain data)."""
    return (face, "display", {"draws": tuple(draws), "symmetric": symmetric})


def _seed(face):
    return zlib.crc32(face.encode("utf-8")) & 0xFFFF


# Stamp table (the LEGACY / --no-signset path: the host atlas paints these faces with the kit's 5x7 display font). The
# shipping path routes them to the sign set, cs2_signset.SHEET
LESSON_SHAPES = (("circle", 0.80, TRAIL_GREEN), ("square", 0.70, TRAIL_BLUE),
                 ("diamond", 0.86, TRAIL_BLACK), ("glyph:cand_d", 0.86, SCHOOL_RED))
DISPLAY_LABELS = (
    _disp("sign_school_face", ("text", {"lines": ("SKI SCHOOL",), "fg": WHITE,
                                        "bg": BOARD_BROWN})),
    # meeting board: the school's skier (white on red, as the tower field) + the three
    # trail-difficulty symbols, on white
    _disp("sign_meet_face", ("shapes", {"items": (
        ("square", 0.21, 0.5, 0.80, SCHOOL_RED), ("glyph:cand_d", 0.21, 0.5, 0.68, WHITE),
        ("circle", 0.525, 0.5, 0.333, TRAIL_GREEN), ("square", 0.7083, 0.5, 0.283, TRAIL_BLUE),
        ("diamond", 0.8917, 0.5, 0.383, TRAIL_BLACK)), "bg": WHITE})),
    _disp("sign_bibs_face", ("bibs", {"n": 8, "seed": _seed("sign_bibs_face"),
                                      "bg": BOARD_BROWN})),
    _disp("sign_notice_face", ("notices", {"seed": _seed("sign_notice_face")})),
) + tuple(
    _disp(f"sign_lesson{k}_face", ("shapes", {"items": ((kind, 0.5, 0.5, size, rgb),),
                                              "bg": WHITE}))
    for k, (kind, size, rgb) in enumerate(LESSON_SHAPES)
) + tuple(
    _disp(f"sign_{tag}_face", ("text", {"lines": ("STAFF", "ONLY"), "fg": WHITE, "bg": SCHOOL_RED}))
    for tag, _door in MARK_DOORS
) + (
    _disp("sign_nosled_face", ("text", {"lines": ("NO", "SLEDDING"), "fg": WHITE,
                                        "bg": SCHOOL_RED})),
) + tuple(
    _disp(f"emblem_schoolflag{s}_face", ("glyph", {"prims": "cand_d", "fg": WHITE, "frac": 0.85,
                                                   "bg": SCHOOL_RED}))
    for s in "AB"
)
# Texel-density weights (design 2.0 rule w = clamp(4 / (stroke_m x ppm_w1), 1, 3), M4): exact face names (longest prefix wins
# in lodge.part_weights). Revision 2: the yard's large low-detail surfaces (skirts, deck, gallery) and the bigger slab top
# are down-weighted so the building's w = 1 density holds (D6 >= 40 px/m)
WEIGHTS = (("sign_school_face", 1.75), ("sign_meet_face", 1.5), ("emblem_schoolflag", 1.5)) + \
    tuple((f"sign_lesson{k}_face", 1.5) for k in range(len(LESSON_Y))) + \
    (("carpet_skirt", 0.5), ("carpetdeck_", 0.5), ("carpet_belt", 0.5), ("carpetrail_", 0.4),
     ("gallery_in", 0.25), ("gallery_", 0.4), ("galleryrib_", 0.3), ("roof_uf", 0.5),
     ("glulam_", 0.45))
# Weathering (design 3.1 overrides, DECISIONS 171: free slots + snow 0.0 are the module defaults, ground "grade" automatic in
# engine mode)
WEATHER = {"intensity": WEATHER_INTENSITY, "overrides": (
    ("carpet_belt", {"role": "pad"}),              # rubber belt: scuffs
    ("carpetrail_", {"role": "paint"}), ("cone_", {"role": "pad", "scale": 0.6}),
    ("maze_", {"role": "pad", "scale": 0.5}), ("hvac_", {"role": "paint"}),   # T87b: painted units, not bare galv
    ("bell_", {"role": "none"}), ("stripe_", {"role": "paint", "scuff": 1.0}))}


def _labels():
    """Bind the oriented glyph painter (a callable is a legal make_painter entry)."""
    import dataclasses

    class _Lazy:
        """Defers loading _civic (bpy) until the bake calls the painter."""
        __name__ = "glyph_cand_d"

        def __call__(self, rect, base, ctl):
            return load_civic().GlyphPainter(FIELD_FACE, "cand_d", FIELD_FRAC)(rect, base, ctl)
    return dataclasses.replace(RECIPE, labels=((FIELD_FACE, _Lazy(), {}),) + DISPLAY_LABELS,
                               weights=WEIGHTS, weather=WEATHER)


RECIPE = _labels()

# T278 (1.0.4, texture pass v1): the school's emblem. 1.0.3 drew ski_launcher_glyph.cand_d, a launcher-icon candidate (a
# skier on a solid slope wedge); on the tower it reads as a figure kneeling on a sled at 45 m. Under --texpass v1 the
# tower field becomes a sign tile (white rim TILE_RIM, SCHOOL_RED inside) with EMBLEM_V1 in white at FIELD_FRAC_V1
# (school_emblem.py: an original pictogram to the r7 research spec, every stroke >= 3 texels at the mip a 45 m 1080p frame
# samples); both flag cloths draw EMBLEM_V1 on SCHOOL_RED. Why the field is there: the tower is the school's landmark from
# the slope, and a pictogram reads where "SKI SCHOOL" text is too small. Why a tile: a painted sign panel is how a school
# marks its building, and it explains the field's smooth face in the board-and-batten siding. Drop-in (the 1.0.5 school
# options: a mascot or a sign): one more school_emblem design plus this one name, same faces, same label rects, same
# painters. The sign set boards keep cand_d: sheet C is frozen (a new emblem there = letter D + an import + the school
# prefab's sign rows).
EMBLEM_V1 = "emblem_skier_b"
FIELD_FRAC_V1 = 0.82            # 2.62 m glyph (figure 2.04 m) in the 2.82 m red of the tile (school_emblem.FIELD_GLYPH_M)
TILE_RIM = 0.06                 # of the 3.2 m field per side: 0.19 m = 5.4 texels at mip 1


def v1_labels(emblem=EMBLEM_V1):
    """The label table under --texpass v1 (build() hands it back in opts["recipe_replace"]): the tower field is the tile
    with `emblem`, the flags draw `emblem` on SCHOOL_RED; every other label is DISPLAY_LABELS unchanged. Same prefixes, so
    the label rects stay."""
    white = (WHITE, WHITE, WHITE)
    tile = ("shapes", {"items": (("square", 0.5, 0.5, 1.0, white), ("square", 0.5, 0.5, 1.0 - 2.0 * TILE_RIM, SCHOOL_RED)),
                       "bg": None})
    field = _disp(FIELD_FACE, tile, ("glyph", {"prims": emblem, "fg": WHITE, "frac": FIELD_FRAC_V1}))
    # overnight call 5: the meeting board and the fourth lesson board (LESSON_SHAPES[3]) draw `emblem` too. This is the
    # legacy --no-signset path; the shipping path paints them on the sign set (cs2_signset.sheet_for), and the host
    # atlas never holds these faces there (they route to the sign set)
    old = "glyph:cand_d"
    rest = tuple(_disp(e[0], *((d[0], dict(d[1], items=tuple(((f"glyph:{emblem}" if it[0] == old else it[0]),) + tuple(it[1:])
                                                               for it in d[1]["items"])))
                               if d[0] == "shapes" else d for d in e[2]["draws"]), symmetric=e[2]["symmetric"])
                 if e[0] in ("sign_meet_face", "sign_lesson3_face") else e
                 for e in DISPLAY_LABELS if not e[0].startswith("emblem_schoolflag"))
    flags = tuple(_disp(f"emblem_schoolflag{s}_face", ("glyph", {"prims": emblem, "fg": WHITE, "frac": 0.85,
                                                                 "bg": SCHOOL_RED}))
                  for s in "AB")
    return (field,) + rest + flags


# ======================================================================================
# Manifest sub-object block. Detail pass 1: lodge.py writes it from Recipe.sub_objects on every export
# (lodge.sub_objects_block, skeptic S4 keys), so a re-export no longer drops it. merge_manifest stays as a no-op-safe script
# for older exports.
# ======================================================================================

def manifest_block():
    """{"sub_objects": <the block lodge.py writes>} (lodge imported lazily: needs bpy). With the sign set, lodge appends its
    identity row at export (the staged CID), and so does this."""
    import dataclasses
    import lodge
    import fine_detail as FD
    rec = RECIPE
    if rec.sign_set is not None:
        ss = rec.sign_set
        cid = FD.staged_cid(ss.prop, ss.letter, kind="signs") or "0" * 32
        sm = os.path.join(_BLENDER, os.pardir, "import", ss.category, ss.letter, ss.mesh,
                          f"{ss.mesh}.manifest.json")
        bounds = None
        if os.path.isfile(sm):                      # the exported set's game-local bounds
            with open(sm, encoding="utf-8") as fh:
                bg = json.load(fh).get("bounds_game") or {}
            bounds = (bg["min"], bg["max"]) if bg else None
        rec = dataclasses.replace(rec, sub_objects=tuple(rec.sub_objects)
                                  + (FD.sign_set_row(ss, cid, bounds=bounds),))
    return {"sub_objects": lodge.sub_objects_block(rec)}


def merge_manifest(asset_dir, name="SkiSchoolCommercialLowA"):
    """Make <asset_dir>/<name>.manifest.json carry the recipe's sub-object block: no write
    when it already does (lodge.py wrote it), else add / replace it (idempotent)."""
    path = os.path.join(asset_dir, f"{name}.manifest.json")
    with open(path, encoding="utf-8") as fh:
        data = json.load(fh)
    block = manifest_block()
    if data.get("sub_objects") == block["sub_objects"]:
        print(f"[school] manifest sub_objects already current: {path} "
              f"({len(block['sub_objects']['objects'])} objects, no write)")
        return path
    data.update(block)
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(data, fh, indent=2, sort_keys=False, default=str)
    print(f"[school] manifest sub_objects merged: {path} ({len(block['sub_objects']['objects'])} objects)")
    return path


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    if len(argv) != 2 or argv[0] != "--merge-manifest":
        print("usage: school.py -- --merge-manifest <asset_dir>")
        sys.exit(2)
    merge_manifest(os.path.abspath(argv[1]))
