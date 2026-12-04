"""
welcome_sign.py - the resort Welcome Sign (timber-and-stone portal) -> SkiWelcomeSignA (assets/import/signs/A),
the mesh for SkiResortGate's m_Meshes (engine base, R14).

Contract: docs/research/art/assets-2026-10/design/civic-sign.md section 4 (+ 1, 5) with civic-sign-skeptic.md
applied (skeptic wins) and ROUND-SPEC R14, R18, R24, R25:
    plank   the name plank front `plankfront_sign` is EXACTLY ONE quad, 7.50 x 1.50 m,
            facing authoring +X = game +Z (the road), center / width / height exported as
            constants (PLANK_CENTRE_GAME, PLANK_W, PLANK_H) and as the manifest "we" block
            (S6). Plain walnut boards on its own island, density 1.8.
    header  "SKI AREA" (--header) from a Blender FONT curve (builtin Bfont: NOT Inter,
            skeptic claim 4. DejaVu-derived, unverified) rasterized 4 x 4 supersampled
            into the reserved BAND, cream on the slot-1 field, ControlMask 0 under the
            letters (S5), routed 3 mm (normal from height). Two snowflake ornaments.
    emblem  disc D 1.50 on the gable, ski_launcher_glyph.cand_c (the shipped launcher
            glyph, DECISIONS 148) white at 0.70 D + a white rim ring on the slot-2 field.
    M3      every painted face is a front-only part on its own island: `header_sign`,
            `emblemfront_sign` (band) and `plankfront_sign`. Rims / bodies are other parts.
    M5      the front rake stops 0.09 m past the emblem face (slab front x -0.30) with a
            flush 0.03 m barge (outer face x -0.27, no hang below the slab). S7 asserts the
            whole disc is visible along 45-deg-elevation head-on rays (BVH).
    M6      SPECS["band"] is a placeholder MaterialSpec for material_sources. The band
            SourceSet replaces the source at index sorted(keys).index("band") of the keys
            the parts USE (cs2_bake.material_sources indexes used keys).
    M8      S2 samples a grid inset >= 0.10 m (the WE box |y| <= 3.30, z 1.90-3.20).
    N3      cs2_bake multiplies AO over the restored band: the post-compose hook re-copies
            the band rects from the band PNGs exactly as _restore_reserved does.
    should-fix: band rects in px multiples of 8 at 1024 (fractions of A, integral at 512).
            Non-band UVTile offset +2 u before the bake (no kit face pinned by accident).
            Density weights within 0.55-1.8. Wall plate y +-3.30 (not into the roof).
            G3 slack >= 0.02 m on the flags (flag 1.10 m, |y| <= 7.67).
Kit API (R25): cs2_bldg builders (box_part, prism_gable, roof_slab, lantern), materials (BLDG_MATERIALS + one
local walnut plank BldgMat, prefiltered by cs2_bldg.prefilter_set, R24), retile, check_base_mode, plan_lod_targets
/ lod_chain, shipped_density. Recipe-local parts from recipes/_civic.py.

CLI (headless only):
    blender --background --factory-startup --python-exit-code 1 --python welcome_sign.py --
        [--out DIR | --export] [--letter A] [--name SkiWelcomeSignA] [--masts {0,2,3}] [--no-lanterns]
        [--header "SKI AREA"] [--finish] [--lods] [--blockout] [--preview [DIR]]
        [--we-mock [TEXT]] [--review [DIR]] [--tex 1024] [--ao-samples 48] [--no-validate]
        [--texpass {off,v1}] [--texpass-picks NAME] [--texpass-roof {key,true,slate}] [--texpass-plank NAME]
        [--texpass-heavy {lodge,key}] [--texpass-weather 1.0]
    Without --finish: blockout bake at A = 512, AO off (fast look). --blockout: geometry,
    band, contracts and the manifest only (no bake, no FBX). Exit 1 on any failure. The last line is
        PASS welcome_sign: <Name> LOD0 n, chain [n1, n2], engine base OK, tex A, ...

Fine-detail step 3d (2026-10-12, build/fine-detail-step3d-patrol-sign.md, the engine of
build/fine-detail-step2-engine.md). The DEFAULT build is the fine-detail one. `--no-fine` rebuilds the pre-pass
sign vertex for vertex (the shipped 2026-10-11 export):
    header  "SKI AREA" was vector Bfont at 186 px/m in the host band (< 300). The header face is
            split where it is plain field (y +-GATE_SPLIT_Y 1.30, between the letters' +-1.21 and
            the snowflakes' +-1.47) into the lettering panel `sign_gate_face` (2.60 x 0.60) and
            two snowflake panels `sign_gateflake{L,R}_face` (0.70 x 0.60). All three leave the
            host for the sign set SkiSignSetGateB (a sharer of the school's building sheet: kinds
            gate.header, lit, and gate.flake, used twice, 300 px/m vector). An identity row on
            SkiResortGate places it. The band keeps the emblem only (the header rect is no
            longer reserved: its texels go to the pack).
    lamps   the two post lanterns -> WallLightShortRangeRandom01 rows on the post fronts (H4): no lamp_
            part is left, so no _Emissive map (a stale one is removed, lodge.remove_stale_maps).
    masts   12-seg masts and finials (were 8 / 6). The flags unchanged. FlagPole01 / 02 have no offline
            GUID (Editor harvest, H5): the masts stay modeled (PLACEHOLDER).
    rows    the manifest gains a sub_objects block (target SkiResortGate, the hosts' (y, z, x) convention).

Texture pass v1 (2026-11-19, docs/PIPELINE.md section 1b on an asset with its own atlas). `--texpass v1`, default off = the
shipped build byte for byte. The section "Texture pass v1" below holds all of it:
    link    every scanned key takes its bake source from the family swatch (cs2_tilesheet: scan, tile size, tint, controls,
            smoothness target), and its weathered texels from the family's "~w" overlay, so the gate's stone, timber and
            shingles are the lodges' by construction. TEXPASS_PICKS are preview stand-ins for family picks that are not in
            cs2_tilesheet.TEXPASS yet (--export refuses them).
    density the gate's own skyline packer (exact margins, the free area beside the emblem rect), per-face weights and
            half-turn sharing of the parts that repeat under a half turn about the portal axis.
    weather pixels only (no cut): splash at grade, post feet, the timber outside the roof's cover, the drip line under the
            eaves, the roof's eave courses. Low frequency (every band >= 0.3 m, soft edges >= 0.1 m).
    emblem  448 px at 2048 (299 px/m, the sign sets' density) instead of 224.
"""

import argparse
import hashlib
import importlib.util
import json
import math
import os
import re
import sys
import tempfile
import time
import traceback
import types
import zlib
from dataclasses import replace

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)
import cs2_asset            # noqa: E402
import cs2_bake             # noqa: E402
import cs2_bldg as K        # noqa: E402
import cs2_compose          # noqa: E402
import cs2_uv               # noqa: E402
import cs2_validate         # noqa: E402
import ski_launcher_glyph as G   # noqa: E402
from bldg_recipes import Budget   # noqa: E402
import fine_detail as FD          # noqa: E402  (bpy-free; fine-detail step 3d)


def _load_civic():
    name = "bldg_recipe_civic_helpers"
    if name in sys.modules:
        return sys.modules[name]
    spec = importlib.util.spec_from_file_location(name, os.path.join(_HERE, "recipes", "_civic.py"))
    mod = importlib.util.module_from_spec(spec)
    sys.modules[name] = mod
    spec.loader.exec_module(mod)
    return mod


C = _load_civic()

REPO = os.path.normpath(os.path.join(_HERE, os.pardir, os.pardir))
IMPORT_ROOT = os.path.join(REPO, "assets", "import", "signs")
PREVIEW_DIR = os.path.join(REPO, "assets", "preview", "signs")
NAME = "SkiWelcomeSignA"
LETTER_DEFAULT = "A"


def letter_names(letter):
    """(export letter folder, default asset name) for a generation letter: --export writes
    assets/import/signs/<letter>/SkiWelcomeSign<letter>. The default letter A is today's output."""
    if not re.fullmatch(r"[A-Z]", letter or ""):
        raise ValueError(f"--letter must be one capital letter, got {letter!r}")
    return os.path.join(IMPORT_ROOT, letter), "SkiWelcomeSign" + letter
PREFAB = "SkiResortGate"
SPEC_TAG = "civic-sign-2026-10"

# ======================================================================================
# Constants (authoring meters, contract 4.1, lot 2 x 1 -> X +-4, Y +-8)
# ======================================================================================

LOT = (2, 1)                          # (W, D) cells: game X = authored Y = 16 m, Z = 8 m
HALF_X, HALF_Y = 4.0 * LOT[1], 4.0 * LOT[0]
LOT_MARGIN = 0.25                     # contract G3 (self-imposed, engine warns past +0.5)
PORTAL_X = -0.50
PIER_Y = 4.70
PIER = (1.20, 0.35, 2.50)             # width, shaft z0, z1
PLINTH = (1.36, 0.35)                 # width, height (ground part, open bottom)
CAP = (1.40, 2.50, 2.62)              # width, z0, z1
POST = (0.35, 2.62, 4.45)             # size, z0, z1
BEAM_D = 0.30                         # beam depth (x), centered on PORTAL_X
BEAM_Y = 5.45
LOWER_BEAM = (3.45, 3.75)
HEADER_BEAM = (3.85, 4.45)
HEADER_X = PORTAL_X + BEAM_D / 2      # -0.35: header / beam front face
HEADER_Y = 2.00                       # header face y +-2.00 (4.00 x 0.60)
BRACE = 0.15
BRACE_Z0 = 2.95
PLANK_W, PLANK_H, PLANK_T = 7.50, 1.50, 0.08
PLANK_Z = (1.80, 3.30)
PLANK_FRONT_X = PORTAL_X + PLANK_T / 2          # -0.46
FRAME_W, FRAME_T = 0.05, 0.03
STRAP_Y, STRAP_Z0 = 3.45, 3.15
PLATE = (0.40, 3.30, 4.45, 4.55)      # depth (x), half length (y), z0, z1
GABLE_HALF, GABLE_PITCH = 3.30, 30.0
GABLE_BASE = PLATE[3]                 # 4.55
GABLE_T = 0.12                        # x -0.56 .. -0.44
GABLE_FRONT_X = PORTAL_X + GABLE_T / 2          # -0.44
TAN30 = math.tan(math.radians(GABLE_PITCH))
GABLE_APEX = GABLE_BASE + GABLE_HALF * TAN30    # 6.4553
ROOF_T = 0.14
EAVE_Y = 3.45
RAKE_FRONT_X, RAKE_BACK_X = -0.30, -0.95        # M5: front rake <= 0.15 past the emblem
BARGE_T = 0.03                        # flush barge (no hang below the slab)
RIDGE_EXT = 0.05
RIDGE_CAP = (0.10, 6.55, 6.76)        # half width, z0, z1 (top 6.76 = contract)
RIDGE_PROUD = 0.01                    # T112: the cap stands 1 cm past the barges, so its end faces share no plane with theirs
EMBLEM_D, EMBLEM_T, EMBLEM_SEGS = 1.50, 0.05, 24
EMBLEM_Z = GABLE_BASE + GABLE_HALF * math.tan(math.radians(GABLE_PITCH / 2.0))   # incircle 5.4342
EMBLEM_FACE_X = GABLE_FRONT_X + EMBLEM_T        # -0.39
MAST_H, MAST_R0, MAST_R1, MAST_FINIAL = 8.0, 0.07, 0.045, 8.16
FOOTING = (0.50, 0.12)
MASTS = {0: (), 2: ((PORTAL_X, 6.50), (PORTAL_X, -6.50)),
         3: ((PORTAL_X, 6.50), (PORTAL_X, -6.50), (-3.00, 0.00))}
FLAG = (1.10, 0.75, 7.85, 0.06)       # length (flying -Y), height, top z, wave amplitude
LANTERN_AT = (PORTAL_X + POST[0] / 2, 3.15)     # (post front x, lens center z)
HEADER_TEXT = "SKI AREA"
HEADER_CAP = 0.42                     # letter cap height, m
ORNAMENT_Y, ORNAMENT_D = 1.65, 0.36
CREAM_SRGB = (0.93, 0.89, 0.78)
FIELD_SRGB = 0.80                     # cs2_asset.RECOLOR_ALBEDO under the recolor masks
EMBLEM_GLYPH_FRAC = 0.70
EMBLEM_RING = (0.06, 0.01)            # ring width, inset from the disc edge
ROUTE_DEPTH = 0.003
BAND_SMOOTH = 0.45

# WE constants (game frame: lot-center origin, +Z road, manifest "we" block, S6)
WE_MARGIN = 0.45
WE_STANDOFF = 0.004
PLANK_CENTRE_AUTH = (PLANK_FRONT_X, 0.0, 0.5 * (PLANK_Z[0] + PLANK_Z[1]))
PLANK_CENTRE_GAME = (-PLANK_CENTRE_AUTH[1] + 0.0, PLANK_CENTRE_AUTH[2], PLANK_CENTRE_AUTH[0])   # gx = -y (x-sign gate N)
WE_MAX_WIDTH = round(PLANK_W - 2 * WE_MARGIN, 3)
WE_OFFSET = (PLANK_CENTRE_GAME[0], PLANK_CENTRE_GAME[1], round(PLANK_CENTRE_GAME[2] + WE_STANDOFF, 4))
WE_LAYOUT = "assets/we/K45_WE/layouts/SkiResortGate.wedefault.xml"
WE_BOX = (3.30, 1.90, 3.20)           # M8 S2 grid: |y| <= 3.30, z 1.90 .. 3.20

# Band (contract 4.3): px at A = 1024, multiples of 8 so every A >= 128 is integral
BAND_PX_1024 = {"emblem": (8, 8, 120, 120), "header": (136, 8, 880, 120)}
RESERVED_KEYS = ("emblem", "header")

BUDGET = Budget(2000, 2500, 900, 250, 250)
TEX = 1024
AO_SAMPLES = 48
WELD_M = 0.0005
SHADE_ANGLE = 66.0
GROUND = ("pierplinth_", "footing_")
FRONT_PROBE = "plankfront_"
BAND_PARTS = ("header_", "emblemfront_")
# LOD lists (contract 4.2: kit-style names, emissive is LOD0-only, DECISIONS 77)
DELETE1 = ("strap_", "finial_", "lamp_")
DELETE2 = DELETE1 + ("brace_", "plankframe_", "plate_")
BEVEL = ("pierplinth_", "pier_", "piercap_", "tpost_", "beamlow_", "brace_", "ridge_")
# density weights (longest prefix, skeptic: 0.55 .. 1.8, the report errors past 2x)
DENSITY = {"plankfront_": 1.8, "roof_": 0.6, "soffit_": 0.55, "mast_": 0.55, "finial_": 0.55,
           "footing_": 0.8, "flag_": 1.0, "lamp_": 0.55, "strap_": 0.55}
# VariationSet defaults (target sRGB / 0.80): green trim + header field, blue emblem / flags
SLOTS = {1: (0.15, 0.31, 0.225), 2: (0.15, 0.375, 0.725)}

# Local material (kit has no 0.5 m walnut plank): WoodSiding009 boards run along u
# (16 per image height, 2:1 image) -> tile (16, 8) m = 0.50 m boards, prefiltered (R24).
PLANK_MAT = K.BldgMat("WoodSiding009", (16.0, 8.0), (0.45, 0.30, 0.18), smooth=0.35,
                      density_w=1.8)
LOCAL_MATS = {"plank": PLANK_MAT}
BAND_KEY = "band"

# ---- fine-detail step 3d (module docstring) ----------------------------------------------------------
GATE_SPLIT_Y = 1.30                   # header split: plain field between the letters and the flakes
FINE_KEYS = ("emblem",)               # band keys of the fine build (the header left for the sign set)
MAST_SEGS_FINE = 12
SIGN_SET = FD.SignSetSpec(prop="SkiSignSetGate", letter="B", host="gate", owner=False,
                          faces=(("sign_gateflakeL_face", "gate.flake"), ("sign_gate_face", "gate.header"),
                                 ("sign_gateflakeR_face", "gate.flake")))
# T285 (r7, route R-e, 2026-11-21): under the texture pass the gate's set owns its OWN copy of the sign sheet (letter D,
# the gate.header / gate.flake kinds repainted: Source Sans Pro Bold cream on the navy) instead of sharing the frozen B
# sheet, so the five B sharers stay untouched (+27.96 MB: one 2048 sheet, 5 maps, BC7 raw with mips). The object prefab
# SkiSignSetGate keeps its name and CID (read from the B staging: SIGN_SET); only its m_Meshes[0] moves to the D mesh.
SIGN_SET_T285 = replace(SIGN_SET, letter="D", owner=True)
WALL_LIGHT = ("WallLightShortRangeRandom01", "cfc12fde01d9da24b86ddedd657eaae1")
SUB_OBJECT_NOTE = ("ObjectSubObjects on SkiResortGate (the deployed prefab: keep its name / CID; drop the "
                   "ParkSign placeholder row ec48568...); m_GroupIndex 0, m_Probability 100; m_ParentMesh 0 "
                   "(on the sign mesh)")


# ---- texture pass v1 (module docstring; every name below is read only under --texpass v1) --------------------------
TEXPASS_CHOICES = ("off", "v1")
# Preview stand-ins for family picks that are proposed but not in cs2_tilesheet.TEXPASS yet (the entry format of that
# table). A key the family pass defines always wins over a stand-in, and --export refuses a build that used one: the gate
# ships only what the family table says.
TEXPASS_PICKS = {
    "family": {},
    # + the stone as the summit agent recommends it (r4-fleet/tex/l4/NOTE.md, variant D2): Poly Haven stone_wall at
    # 3.2 m, 20-50 cm fieldstones (the pre-pass Bricks096 draws gray rubble in salmon mortar). The family table carries
    # the shingle (timber_shake) and heavy timber (timber_heavy) keys, so the stone is the one stand-in left
    "proposed": {"stone_rubble": {"set": "PHStoneWall", "tile_m": (3.2, 3.2), "flatten_m": 0.2}},
}
TP_ROOF_CHOICES = ("key", "true", "slate")
TP_ROOF_ROLE = "gate_roof"            # cs2_tilesheet.texpass_role(TP_ROOF_ROLE) when the family table grows one
TP_ROOF_KEY = "timber_shake"          # the key the shipped roof draws (the family draws it on gable walls only)
TP_ROOF_SLATE = "slate"
TP_TRUE_SIZE_M = {"PHRoofSlates02": 3.0, "WoodSiding013": 1.8}     # scan edge in the world (roof "true")
# roof "true": pass controls over the family key's, the gate's roof only (the key's gable walls keep theirs).
# contrast 0.40 (the key: 0.55): at 3.0 m the single light shingles read as speckle on the 12.8 m2 roof, not as
# courses (the 2026-11-20 roof call, sign/NOTE.md)
TP_ROOF_TRUE_CONTROLS = {"contrast": 0.40}
TP_TRIM_KEY = "trim_grain"            # the family's painted trim (cs2_tilesheet.register_trim_materials, --trim v1)
TP_TRIM_PREFIXES = ("beamhead_", "beamheadfront_", "barge_", "ridge_", "plankframe_", "emblemrim_")
TP_UNDER_KEY = "timber_heavy"         # the roof slab's underside: boards, not the roof's own key
# --texpass-heavy: the members' heavy timber (the family key, Wood060 at 0.77 m). lodge = its swatch at the lodge
# sheet's density (N 128 = 166 px/m; L3 draws the key at 155.8 px/m), key = the swatch rule of every other key (3 x the
# gate's 223.5 px/m: N 640). At N 640 the scan's pore relief survives the bake as per-texel normal noise: the beam at
# 7 m read as cork, fine luma sd 9.77 at gain 1.0 against 2.00 shipped (normal tilt rms 15.8 deg). The box filter to
# N 128 averages the pores the way the lodge cell does (sign/NOTE.md, 2026-11-20 06:20)
TP_HEAVY_KEY = "timber_heavy"
TP_HEAVY_CHOICES = ("lodge", "key")
TP_HEAVY_LODGE_PPM = 166.0
TP_PLANK_KEY = "sign_plank"
# The name plank: boards per scan image, board width in the world (the tile = boards x width), the scan's seam phase
# (periods from the image top, measured on the NormalGL row profile) so a seam sits on the plank's bottom edge.
TP_PLANKS = {
    # the family's siding scan (timber_lap under v1: 14 boards per image, 17.1 cm at its 2.4 m tile) snapped to nine
    # boards on the 1.50 m plank (16.7 cm, 0.97 x the family scale); the shipped plank drew three 0.50 m boards of a
    # 15 cm siding scan stretched 3.3 x
    # normal_lean: the scan's baked tilt (mean slope -6.3 deg along v at gain 1.3, the family's P13 limit is 2) de-tilted
    # the family's way (scripts/p13_lean.py in the sign agent's stage: the de-tilted swatch leans +0.7, slope then +0.4)
    "lap9": dict(set="PHWeatheredPlankSiding", boards=14, board_m=PLANK_H / 9.0, seam_phase=0.516,
                 controls={"contrast": 0.8, "normal_gain": 1.3, "normal_lean": (0.0, 0.7)}),
    # six 25 cm planed pine boards (Planks021, 11 per image): fewer lines behind the name, the scan about 1.6 x its size
    "pine6": dict(set="Planks021", boards=11, board_m=PLANK_H / 6.0, seam_phase=0.984,
                  controls={"chroma": 0.6, "contrast": 0.7, "normal_gain": 1.3}),
}
TP_BAND_PX_1024 = {"emblem": (8, 8, 232, 232), "header": BAND_PX_1024["header"]}   # emblem 448 px at 2048
TP_BAND_TOP = 0.25
# T285 (r7, the owner's reel review: "the OLD logo"; owner ruling 2026-11-20: the new mark WITHOUT text): the disc
# carries the designer's mark (lexa_mark: variant 01, lift, run and peak with snowflakes; release/CREDITS.md credits the
# designer for the logo). Placement in the 1.50 m disc: the mark's ink box centered at (dx, dy) m from the disc center,
# its height h m (width = h x lexa_mark.ink_aspect()):
# - "mark" (default): the whole mark inside the shipped ring (no ring text: the badge's "MODULAR SKI RESORT" would name
#   the mod on every player's resort).
# - "old": the pre-T285 emblem (ski_launcher_glyph.cand_c, the stock snowflake and mountain the handoff calls clip art).
# Rings: (center radius, width) m. clip_r: the mark is cut at this radius (None = the mark fits inside the ring, checked).
TP_EMBLEMS = {
    "mark": dict(h_m=0.84, dx_m=0.0, dy_m=0.14, rings=((0.71, 0.06),), clip_r=None),
    "old": None,
}
# T285 palette (one architect, one palette; five hues cut to three plus stone): dark timber (the members' heavy timber
# swatch, unchanged), the designer's navy #1B3E6B (logo variants 05-08) on BOTH slots, cream letters (the WE name, the
# header, the emblem art), plus the stone. Slot 1 (header beam, top plate, barges, ridge, emblem rim) leaves the lodge
# green, slot 2 (disc, flags) leaves the royal blue (0.15, 0.375, 0.725). The game decodes a VariationSet color from sRGB
# and multiplies it into the 0.80 field in linear (the reel: the 1.0.4 trim reads (0.111, 0.241, 0.172) =
# lin(0.80) x lin(slot 1)), so a slot for an in-game sRGB target t is lin_to_srgb(srgb_to_lin(t) / srgb_to_lin(0.80))
# (tp_slot_for). The plank leaves the orange-reading (0.45, 0.30, 0.18) for walnut #5B3A24: the WE name's cream reads
# at 8.3 : 1 instead of 6.1 : 1 (WCAG luminance ratio).
TP_NAVY_SRGB = (0x1B / 255.0, 0x3E / 255.0, 0x6B / 255.0)
TP_PLANK_SRGB = (0x5B / 255.0, 0x3A / 255.0, 0x24 / 255.0)
# Density weights (stone = 1). Longest prefix, then TP_FACE_W by the face's authoring normal. The packer scales all of
# them by one factor found by bisection (the px/m of a weight-1 face) and clamps an island that is wider than the atlas.
# T285 ("blurry pillar textures"): the stone piers and plinths 1.4 (the pier from 223.5 to about 310 px/m, vanilla
# 340-520), paid by parts that cannot show more: the members' heavy timber is a swatch box-filtered to 166 px/m
# (TP_HEAVY_LODGE_PPM), so posts / braces / low beam above that buy nothing; the roof top and the gable are seen from
# 20 m and up. Offline pack on the probe dump (sign/NOTE.md): k 228.0 -> 225.8, pier 228 -> 316 px/m.
TP_DENSITY = {"pier_": 1.4, "pierplinth_": 1.4, "piercap_": 0.6, "tpost_": 0.8, "brace_": 0.75, "beamlow_": 0.6,
              "beamhead_": 0.35, "beamheadfront_": 0.35, "plate_": 0.35, "gable_": 0.4, "plankfront_": 0.55,
              "plankbody_": 0.35, "plankframe_": 0.5, "strap_": 0.5, "roof_": 0.5, "soffit_": 0.35, "barge_": 0.5,
              "ridge_": 0.5, "emblemrim_": 0.5, "mast_": 0.3, "finial_": 0.3, "flag_": 0.35, "footing_": 0.5}
# (part prefix, axis, sign, weight): faces whose authoring normal has sign * n[axis] > 0.5 (hidden or rarely seen sides)
TP_FACE_W = (("roof_", 2, -1.0, 0.35), ("roof_", 0, 1.0, 0.1), ("roof_", 0, -1.0, 0.1), ("pierplinth_", 2, 1.0, 0.4), ("piercap_", 2, -1.0, 0.25),
             ("beamlow_", 2, 1.0, 0.4), ("beamlow_", 2, -1.0, 0.6), ("beamhead_", 2, 1.0, 0.4),
             ("beamhead_", 2, -1.0, 0.4))
# Parts that repeat under a half turn about the vertical axis through (PORTAL_X, 0): the right pier is the left pier turned,
# the back of the lower beam and of the name plank are their fronts turned. A copy takes its partner's texels (no viewpoint
# shows both a face and its partner: the partner faces the other way or stands on the far side of the portal).
TP_SHARE = ("pier_", "pierplinth_", "piercap_", "tpost_", "brace_", "beamlow_", "plankbody_", "plankfront_", "mast_",
            "finial_", "footing_", "gable_")
TP_SHARE_BACK = ("gable_",)           # the original is the BACK face here: the front's AO holds the emblem's contact ring
# Parts unrolled into one strip island (tp_unwrap): prefix -> (prism axis in authoring, None = the part's own long axis;
# "u" = the way around runs along u (masonry: courses keep v = up), "v" = along v (members: the grain keeps u = along)).
# The library projects every face of a box on its own, so a 10.9 m beam was four face islands and eight chamfer slivers,
# each with its own 32 px margin; unrolled, the scan also runs round the corners without a jump.
TP_UNWRAP = {"pier_": ((0.0, 0.0, 1.0), "u"), "pierplinth_": ((0.0, 0.0, 1.0), "u"), "piercap_": ((0.0, 0.0, 1.0), "u"),
             "tpost_": ((0.0, 0.0, 1.0), "v"), "brace_": (None, "v"), "beamlow_": ((0.0, 1.0, 0.0), "v"),
             "plate_": ((0.0, 1.0, 0.0), "v"), "beamhead_": ((0.0, 1.0, 0.0), "v"), "barge_": (None, "v"),
             "ridge_": ((1.0, 0.0, 0.0), "v")}
TP_PARK_U = 2.0                       # copies wait this far outside the atlas during the bake (only originals are baked)
TP_WEATHER_CLASS = {TP_TRIM_KEY: "paint", TP_PLANK_KEY: "timber", "rock": "stone"}   # keys cs2_tilesheet.W_CLASS lacks
TP_RATIO_PPM = 48.0                   # the weathered / clean ratio tiles are kept at this density (low frequency only)
TP_RATIO_BLUR_M = 0.025               # ... after a periodic Gaussian of this sigma (features >= 5 cm)


def fine_rows():
    """The fine build's rows (DESIGN frame (gx, gy, gz) = authoring (y, z, x)). lodge.sub_objects_block writes them
    through rule T into the game frame, gx negated. The rows are the two post lanterns as short-range wall lights
    on the post fronts (the old lens height), facing the road (+Z)."""
    lx, lz = LANTERN_AT
    return tuple(WALL_LIGHT + ((sy * PIER_Y, lz, lx), (0.0, 0.0, 0.0, 1.0), 0) for sy in (-1.0, 1.0))


# ======================================================================================
# CLI
# ======================================================================================

def parse_args(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="welcome_sign.py")
    ap.add_argument("--out", default=None)
    ap.add_argument("--export", action="store_true",
                    help="write to assets/import/signs/<letter> (default letter A)")
    ap.add_argument("--letter", default=LETTER_DEFAULT,
                    help="generation letter: the --export folder signs/<letter> and, without --name, "
                         "the asset name SkiWelcomeSign<letter>")
    ap.add_argument("--name", default=None, help="asset name (default SkiWelcomeSign<letter>)")
    ap.add_argument("--masts", type=int, default=2, choices=(0, 2, 3))
    ap.add_argument("--no-lanterns", action="store_true")
    ap.add_argument("--header", default=HEADER_TEXT)
    ap.add_argument("--finish", action="store_true")
    ap.add_argument("--lods", action="store_true")
    ap.add_argument("--blockout", action="store_true")
    ap.add_argument("--preview", nargs="?", const="", default=None, metavar="DIR")
    ap.add_argument("--we-mock", nargs="?", const="Ski area 1", default=None, metavar="TEXT")
    ap.add_argument("--review", nargs="?", const="", default=None, metavar="DIR")
    ap.add_argument("--tex", type=int, default=TEX, choices=(512, 1024, 2048))
    ap.add_argument("--closeups", nargs="?", const="", default=None, metavar="DIR",
                    help="T72: render the CLOSEUP_SHOTS (stone pier, roof) with the shipped textures into DIR (default: the preview dir)")
    ap.add_argument("--ao-samples", type=int, default=AO_SAMPLES)
    ap.add_argument("--no-validate", action="store_true")
    # fine-detail step 3d (module docstring)
    ap.add_argument("--no-fine", action="store_true",
                    help="the pre-pass sign (header in the band, modeled lanterns, 8-seg masts)")
    ap.add_argument("--signset-out", default=None, help="sign-set letter folder (default: beside --out)")
    # wave 0 of 1.1 (2026-12-03): the gate set's back labels re-import under a new mesh letter, prefab name and CID unchanged
    # (same rule as lodge.py --signset-letter). Default: the spec's own letter, so a build without the flag is byte-identical.
    ap.add_argument("--signset-letter", default=None, help="sign set mesh letter for this round (default: the spec's letter)")
    # texture pass v1 (the section "Texture pass v1"); off = byte-identical
    ap.add_argument("--texpass", default="off", choices=TEXPASS_CHOICES,
                    help="v1 = texture pass v1 (family swatch sources, own pack, weathering; off = byte-identical)")
    ap.add_argument("--texpass-picks", default="family", choices=tuple(sorted(TEXPASS_PICKS)),
                    help="preview stand-ins for family picks that cs2_tilesheet.TEXPASS lacks (family = none)")
    ap.add_argument("--texpass-roof", default="true", choices=TP_ROOF_CHOICES,
                    help="the roof under the pass: true = the family's shingle scan at its true size (11.5 cm courses; "
                         "the 2026-11-20 call), key = the key as it stands (6.9 cm wall courses), slate = the family's "
                         "roof key")
    ap.add_argument("--texpass-plank", default="pine6", choices=tuple(sorted(TP_PLANKS)),
                    help="the name plank under the pass: pine6 = six 25 cm planed boards (the 2026-11-20 call), "
                         "lap9 = nine rough-sawn boards of the family's siding scan")
    ap.add_argument("--texpass-heavy", default="lodge", choices=TP_HEAVY_CHOICES,
                    help="the members' heavy timber under the pass: lodge = the family key's swatch at the lodge "
                         "sheet's density (N 128, 166 px/m), key = at 3 x the gate's density like every other key")
    ap.add_argument("--texpass-weather", type=float, default=1.0, help="weathering strength under the pass (0 = none)")
    ap.add_argument("--texpass-emblem", default="mark", choices=tuple(TP_EMBLEMS),
                    help="the disc under the pass (T285): mark = the designer's mark without text, old = the pre-T285 "
                         "snowflake and mountain")
    return ap.parse_args(argv)


def clear_scene():
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.cameras, bpy.data.lights,
                  bpy.data.images, bpy.data.curves):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


# ======================================================================================
# Parts
# ======================================================================================

def band_rects(A, keys=RESERVED_KEYS, px_1024=None):
    """{key: (u0, v0, u1, v1)} fractions. px = BAND_PX_1024 (or `px_1024`, the texture pass's table) scaled, integral
    (asserted)."""
    out = {}
    for k in keys:
        px = [p * A / 1024.0 for p in (px_1024 or BAND_PX_1024)[k]]
        if any(abs(p - round(p)) > 1e-9 for p in px):
            raise ValueError(f"band rect {k} not integral at A = {A}: {px}")
        out[k] = tuple(round(p) / float(A) for p in px)
    return out


def ground_prefixes(args):
    """GROUND minus the mast footings when --masts 0 (every listed prefix must give OK
    engine-base edges, cs2_bldg.check_base_mode)."""
    return tuple(g for g in GROUND if g != "footing_" or MASTS[args.masts])


def build_parts(args, fine=False):
    P = []
    px = PORTAL_X
    # ---- piers: plinth (ground), shaft, cap, posts, beams, braces --------------------
    for tag, sy in (("l", -1.0), ("r", 1.0)):
        y = sy * PIER_Y
        w, h = PLINTH
        P += K.box_part(f"pierplinth_{tag}", (px - w / 2, y - w / 2, 0.0), (px + w / 2, y + w / 2, h),
                        "stone_rubble", ground=True)
        w, z0, z1 = PIER
        P += K.box_part(f"pier_{tag}", (px - w / 2, y - w / 2, z0), (px + w / 2, y + w / 2, z1),
                        "stone_rubble", drop=("-Z", "+Z"))
        w, z0, z1 = CAP
        P += K.box_part(f"piercap_{tag}", (px - w / 2, y - w / 2, z0), (px + w / 2, y + w / 2, z1),
                        "rock")
        s, z0, z1 = POST
        P += K.box_part(f"tpost_{tag}", (px - s / 2, y - s / 2, z0), (px + s / 2, y + s / 2, z1),
                        "timber_heavy", drop=("-Z", "+Z"))
        yi, yo = y - sy * s / 2, y + sy * s / 2          # post inner / outer face
        for k, (ya, yb) in enumerate(((yi, sy * (PIER_Y - 0.675)), (yo, sy * (BEAM_Y - 0.075)))):
            P += C.beam_part(f"brace_{tag}{k}", (px, ya, BRACE_Z0), (px, yb, LOWER_BEAM[0]),
                             BRACE, BRACE, "timber_heavy", extend=0.08)
    bx0, bx1 = px - BEAM_D / 2, px + BEAM_D / 2
    P += K.box_part("beamlow_sign", (bx0, -BEAM_Y, LOWER_BEAM[0]), (bx1, BEAM_Y, LOWER_BEAM[1]),
                    "timber_heavy")
    # header beam: body quads cut at y +-2.00 (no T-junction with the front quads)
    z0, z1 = HEADER_BEAM
    ys = (-BEAM_Y, -HEADER_Y, HEADER_Y, BEAM_Y)
    body = [([(bx0, -BEAM_Y, z0), (bx0, BEAM_Y, z0), (bx0, BEAM_Y, z1), (bx0, -BEAM_Y, z1)], (-1, 0, 0)),
            ([(bx0, -BEAM_Y, z0), (bx1, -BEAM_Y, z0), (bx1, -BEAM_Y, z1), (bx0, -BEAM_Y, z1)], (0, -1, 0)),
            ([(bx0, BEAM_Y, z0), (bx1, BEAM_Y, z0), (bx1, BEAM_Y, z1), (bx0, BEAM_Y, z1)], (0, 1, 0))]
    for a, b in zip(ys, ys[1:]):
        body.append(([(bx0, a, z1), (bx1, a, z1), (bx1, b, z1), (bx0, b, z1)], (0, 0, 1)))
        body.append(([(bx0, a, z0), (bx1, a, z0), (bx1, b, z0), (bx0, b, z0)], (0, 0, -1)))
    P += C.quads_part("beamhead_sign", body, "trim")
    P += C.quads_part("beamheadfront_sign", [
        ([(bx1, -BEAM_Y, z0), (bx1, -HEADER_Y, z0), (bx1, -HEADER_Y, z1), (bx1, -BEAM_Y, z1)], (1, 0, 0)),
        ([(bx1, HEADER_Y, z0), (bx1, BEAM_Y, z0), (bx1, BEAM_Y, z1), (bx1, HEADER_Y, z1)], (1, 0, 0))],
        "trim")
    if fine:          # fine-detail step 3d: three single-quad faces for the sign set (routed in run())
        g = GATE_SPLIT_Y
        for nm, ya, yb in (("sign_gateflakeL_face", -HEADER_Y, -g), ("sign_gate_face", -g, g),
                           ("sign_gateflakeR_face", g, HEADER_Y)):
            P += C.quads_part(nm, [([(bx1, ya, z0), (bx1, yb, z0), (bx1, yb, z1), (bx1, ya, z1)], (1, 0, 0))],
                              "trim")
    else:
        P += C.quads_part("header_sign", [([(bx1, -HEADER_Y, z0), (bx1, HEADER_Y, z0),
                                            (bx1, HEADER_Y, z1), (bx1, -HEADER_Y, z1)], (1, 0, 0))],
                          BAND_KEY)
    # ---- plank: body (+X dropped), ONE front quad, frame strips, straps ----------------
    pz0, pz1 = PLANK_Z
    hw = PLANK_W / 2
    fx = PLANK_FRONT_X
    P += K.box_part("plankbody_sign", (fx - PLANK_T, -hw, pz0), (fx, hw, pz1), "plank", drop=("+X",))
    P += C.quads_part("plankfront_sign", [([(fx, -hw, pz0), (fx, hw, pz0), (fx, hw, pz1),
                                            (fx, -hw, pz1)], (1, 0, 0))], "plank")
    fw, ft = FRAME_W, FRAME_T
    frame = [((fx, -hw, pz1 - fw), (fx + ft, hw, pz1), ("-X",)),
             ((fx, -hw, pz0), (fx + ft, hw, pz0 + fw), ("-X",)),
             ((fx, -hw, pz0 + fw), (fx + ft, -hw + fw, pz1 - fw), ("-X", "-Z", "+Z")),
             ((fx, hw - fw, pz0 + fw), (fx + ft, hw, pz1 - fw), ("-X", "-Z", "+Z"))]
    P += C.new_part("plankframe_sign", lambda bm: [C.box_into(bm, lo, hi, d) for lo, hi, d in frame],
                    "trim")
    straps = [((fx, sy * STRAP_Y - 0.03, STRAP_Z0), (fx + 0.012, sy * STRAP_Y + 0.03, LOWER_BEAM[0] + 0.02),
               ("-X",)) for sy in (-1.0, 1.0)]
    P += C.new_part("strap_sign", lambda bm: [C.box_into(bm, lo, hi, d) for lo, hi, d in straps], "galv")
    # ---- wall plate, gable, roof, barges, ridge cap ------------------------------------
    d, hl, z0, z1 = PLATE
    P += K.box_part("plate_sign", (px - d / 2, -hl, z0), (px + d / 2, hl, z1), "timber_heavy")
    P += K.prism_gable("sign", "X", px - GABLE_T / 2, px + GABLE_T / 2, -GABLE_HALF, GABLE_HALF,
                       GABLE_BASE, GABLE_APEX, ridge_at=0.0, mat="timber_vboard")
    half_c = 0.5 * ROOF_T / math.cos(math.radians(GABLE_PITCH))

    def centre_z(y_signed, side):
        # center plane of the `side` slab (side -1 rises toward +y) at across-coordinate y
        return GABLE_APEX + half_c + TAN30 * (-side * y_signed)
    for tag, side in (("L", -1.0), ("R", 1.0)):
        e = side * EAVE_Y
        r = -side * K.RIDGE_GAP     # T112: slabs cut on the vertical plane at the ridge, as the lodges (no crossed barges)
        ez, rz = centre_z(e, side), centre_z(r, side)
        P += K.roof_slab(f"sign{tag}", "X", RAKE_BACK_X, RAKE_FRONT_X, e, ez, r, rz, thick=ROOF_T,
                         wall_line=side * GABLE_HALF, mat="timber_shake", ridge_x=r)
        for end, (a0, a1) in (("f", (RAKE_FRONT_X, RAKE_FRONT_X + BARGE_T)),
                              ("b", (RAKE_BACK_X - BARGE_T, RAKE_BACK_X))):
            P += K.roof_slab(f"sign{tag}{end}", "X", a0, a1, e, ez, r, rz, thick=ROOF_T,
                             mat="trim", prefix="barge_", ridge_x=r)
    rw, rz0, rz1 = RIDGE_CAP
    P += K.box_part("ridge_sign", (RAKE_BACK_X - BARGE_T - RIDGE_PROUD, -rw, rz0), (RAKE_FRONT_X + BARGE_T + RIDGE_PROUD, rw, rz1),
                    "trim")
    # ---- emblem disc: front fan (band) + rim ------------------------------------------
    R = EMBLEM_D / 2
    ring_f = [(EMBLEM_FACE_X, R * math.cos(2 * math.pi * k / EMBLEM_SEGS),
               EMBLEM_Z + R * math.sin(2 * math.pi * k / EMBLEM_SEGS)) for k in range(EMBLEM_SEGS)]
    centre = (EMBLEM_FACE_X, 0.0, EMBLEM_Z)
    P += C.quads_part("emblemfront_sign", [([centre, ring_f[k], ring_f[(k + 1) % EMBLEM_SEGS]],
                                            (1, 0, 0)) for k in range(EMBLEM_SEGS)], BAND_KEY)
    rim = []
    for k in range(EMBLEM_SEGS):
        a, b = ring_f[k], ring_f[(k + 1) % EMBLEM_SEGS]
        a0, b0 = (GABLE_FRONT_X, a[1], a[2]), (GABLE_FRONT_X, b[1], b[2])
        out = (0.0, 0.5 * (a[1] + b[1]), 0.5 * (a[2] + b[2]) - EMBLEM_Z)
        rim.append(([a0, b0, b, a], out))
    P += C.quads_part("emblemrim_sign", rim, "trim")
    # ---- masts, footings, finials, waved two-sided flags -----------------------------
    for k, (mx, my) in enumerate(MASTS[args.masts]):
        fw_, fh_ = FOOTING
        P += K.box_part(f"footing_{k}", (mx - fw_ / 2, my - fw_ / 2, 0.0), (mx + fw_ / 2, my + fw_ / 2, fh_),
                        "concrete", ground=True)
        ms, fs = (MAST_SEGS_FINE, MAST_SEGS_FINE) if fine else (8, 6)
        P += C.cyl_part(f"mast_{k}", (mx, my, fh_), (mx, my, MAST_H), MAST_R0, "trim_white", segs=ms,
                        cap0=False, r1=MAST_R1)

        def finial(bm, mx=mx, my=my, fs=fs):
            C.cyl_into(bm, (mx, my, MAST_H), (mx, my, MAST_H + 0.08), MAST_R1, fs, False, False, 0.08)
            C.cyl_into(bm, (mx, my, MAST_H + 0.08), (mx, my, MAST_FINIAL), 0.08, fs, False, False, 0.0)
        P += C.new_part(f"finial_{k}", finial, "trim_white")
        L, H, ztop, amp = FLAG
        cols = 3
        y0 = my - (MAST_R0 + 0.01)
        if getattr(args, "texpass", "off") not in (None, "off"):
            # T285 (see-through audit1 LOD0 h2 / h3): the mast tapers to MAST_R1 at the flag, so the flag that started
            # 1 cm off the base radius left a 3 cm slit (a 0.5 px line at 20 m); start it inside the thin end instead
            y0 = my - 0.5 * MAST_R1

        def flag(bm, mx=mx, y0=y0):
            for c_ in range(cols):
                s0, s1 = L * c_ / cols, L * (c_ + 1) / cols
                x0_, x1_ = (mx + amp * math.sin(math.pi * 2 * s0 / L), mx + amp * math.sin(math.pi * 2 * s1 / L))
                for side, off in ((1.0, 0.0), (-1.0, -0.004)):
                    pts = [(x0_ + off, y0 - s0, ztop - H), (x1_ + off, y0 - s1, ztop - H),
                           (x1_ + off, y0 - s1, ztop), (x0_ + off, y0 - s0, ztop)]
                    C.face(bm, pts, (side, 0, 0))
        P += C.new_part(f"flag_{k}", flag, "accent")
    # ---- lanterns on the post fronts (kit lantern: lamp_ lens + arm) -------------------
    if not args.no_lanterns and not fine:      # fine: WallLightShortRange rows (fine_rows)
        lx, lz = LANTERN_AT
        for tag, sy in (("l", -1.0), ("r", 1.0)):
            lp, _pt = K.lantern(f"sign{tag}", (lx, sy * PIER_Y, lz), "+X", kind="wall", h=0.40, w=0.25)
            P += lp
    P = C.remat(P, (("soffit_", "timber_heavy"), ("lamp_signlarm", "galv"), ("lamp_signrarm", "galv")))
    return P


# ======================================================================================
# Materials (projection, bake sources) - kit table + the local plank + the band
# ======================================================================================

def projection_specs(keys):
    kit = [k for k in keys if k in K.BLDG_MATERIALS]
    out = dict(K.projection_specs(kit))
    for k in keys:
        if k in LOCAL_MATS:
            m = LOCAL_MATS[k]
            out[k] = cs2_bake.MaterialSpec(texture_set=m.set, metres_per_tile=K.square_tile_m(m),
                                           metal=float(m.metal), slot=m.slot, projection="box")
        elif k == BAND_KEY:
            out[k] = cs2_bake.MaterialSpec(albedo=(0.8, 0.8, 0.8), metres_per_tile=1.0)   # M6
    missing = [k for k in keys if k not in out]
    if missing:
        raise KeyError(f"no projection spec for {missing}")
    return out


def native_ppm(mat):
    """Source px per meter of a set material's Color map over its image tile (PNG header). None when unknown.
    cs2_bldg.prefilter_set has no cap and UPsamples past it (kit need)."""
    p = cs2_bake.find_set_map(cs2_bake._set_dir(mat.set), "Color")
    if p is None or not p.lower().endswith(".png"):
        return None
    w, h, _d, _c = cs2_validate.read_png_header(p)
    tu, tv = K.image_tile_m(mat)
    return min(w / tu, h / tv)


def pack_margin(A):
    """16 px at 1024 (cs2_uv default, mip-4 safe), 8 at 512: the library FRACTION packer
    leaves islands outside [0, 1] with 16 px on ~260 islands at 512 (measured 2026-10-11)."""
    return max(8, int(A) // 64)


def bake_sources(keys, base_ppm, band_paths):
    """{mat_index: SourceSet}: index = sorted(USED keys).index(key) (M6). Kit materials via cs2_bldg.material_specs
    (prefiltered, R24), the plank via cs2_bldg.prefilter_set, the band from the painted A x A band PNGs (uv None =
    the packed source layer, for the 1:1 restore, cs2_bake.py:862-869)."""
    keys = sorted(keys)
    kit = [k for k in keys if k in K.BLDG_MATERIALS]
    specs, info = K.material_specs(kit, base_ppm)
    for k in keys:
        if k in LOCAL_MATS:
            m = LOCAL_MATS[k]
            ppm = max(4.0, K.PREFILTER_FACTOR * float(base_ppm) * float(m.density_w))
            native = native_ppm(m)
            if native is not None and ppm > native:
                ppm = native            # never UPsample (the 16 m plank tile: 3,292 px, 8 min)
            pf = K.prefilter_set(m.set, K.image_tile_m(m), ppm)
            tl = K.srgb_to_linear(tuple(m.target_srgb))
            tint = tuple(a / max(b, 1e-6) for a, b in zip(tl, pf["mean_lin"]))
            specs[k] = cs2_bake.MaterialSpec(texture_set=pf["dir"], metres_per_tile=pf["tile_sq"],
                                             tint=tint, metal=float(m.metal),
                                             rough=1.0 - float(m.smooth), projection="box")
            info[k] = dict(set=m.set, filtered_dir=pf["dir"], N=pf["N"], ppm=round(ppm, 2),
                           tile_sq=pf["tile_sq"], tint_lin=[round(t, 4) for t in tint],
                           target_srgb=list(m.target_srgb), local=True)
    out = {}
    for i, k in enumerate(keys):
        if k == BAND_KEY:
            out[i] = cs2_bake.SourceSet(base=band_paths["BaseColor"], normal=band_paths["Normal"],
                                        normal_convention="GL", mask=band_paths["MaskMap"],
                                        control=band_paths["ControlMask"], uv=None, slot=0,
                                        recolor_albedo=False)
            info[k] = dict(band=True, files={m: os.path.basename(p) for m, p in band_paths.items()})
            continue
        ss = cs2_bake._resolve_spec(cs2_bake._as_material_spec(specs[k], k), k)
        out[i] = replace(ss, uv=cs2_bake.TILE_LAYER)
    return out, info, keys.index(BAND_KEY)


# ======================================================================================
# Band (N6 text raster, painted PNGs)
# ======================================================================================

def _tri_coverage(tris, w, h, ppu, ppv, ss=4):
    """Coverage (h, w) bottom-up of 2D triangles (meters, origin = rect center)."""
    W, H = w * ss, h * ss
    cov = np.zeros((H, W), np.float32)
    xs = ((np.arange(W) + 0.5) / ss - w / 2.0) / ppu
    ys = ((np.arange(H) + 0.5) / ss - h / 2.0) / ppv
    for (a, b, c) in tris:
        x0, x1 = min(a[0], b[0], c[0]), max(a[0], b[0], c[0])
        y0, y1 = min(a[1], b[1], c[1]), max(a[1], b[1], c[1])
        j0, j1 = np.searchsorted(xs, x0), np.searchsorted(xs, x1, side="right")
        i0, i1 = np.searchsorted(ys, y0), np.searchsorted(ys, y1, side="right")
        if j1 <= j0 or i1 <= i0:
            continue
        X, Y = np.meshgrid(xs[j0:j1], ys[i0:i1])
        d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(d) < 1e-14:
            continue
        l1 = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / d
        l2 = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / d
        inside = (l1 >= 0) & (l2 >= 0) & (l1 + l2 <= 1)
        cov[i0:i1, j0:j1][inside] = 1.0
    return cov.reshape(h, ss, w, ss).mean(axis=(1, 3))


def text_triangles(body, cap_m):
    """FONT curve (builtin Bfont) -> triangulated mesh -> 2D triangles in meters, scaled so
    the cap height (bbox height of an all-caps line) is `cap_m`, centered on the origin.
    Returns (tris, width_m)."""
    cu = bpy.data.curves.new("CivicSignTextCurve", type="FONT")
    cu.body = body
    cu.size = 1.0
    cu.align_x = "CENTER"
    ob = bpy.data.objects.new("CivicSignText", cu)
    bpy.context.scene.collection.objects.link(ob)
    try:
        dg = bpy.context.evaluated_depsgraph_get()
        me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        tris = [tuple((v.co.x, v.co.y) for v in f.verts) for f in bm.faces]
        bm.free()
        bpy.data.meshes.remove(me)
    finally:
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.curves.remove(cu)
    pts = np.array([p for t in tris for p in t], np.float64)
    lo, hi = pts.min(0), pts.max(0)
    s = cap_m / (hi[1] - lo[1])
    c = 0.5 * (lo + hi)
    out = [tuple(((p[0] - c[0]) * s, (p[1] - c[1]) * s) for p in t) for t in tris]
    return out, float((hi[0] - lo[0]) * s)


def _place(dst, cov_topdown, cx_px, cy_px):
    """Max-blend a top-down coverage square into the bottom-up array `dst`, centered at
    (cx_px, cy_px) in dst's (column, row-from-bottom) pixels."""
    s = cov_topdown.shape[0]
    src = cov_topdown[::-1]
    r0 = int(round(cy_px - s / 2.0))
    c0 = int(round(cx_px - s / 2.0))
    if r0 < 0 or c0 < 0 or r0 + s > dst.shape[0] or c0 + s > dst.shape[1]:
        raise ValueError("band glyph does not fit its rect")
    dst[r0:r0 + s, c0:c0 + s] = np.maximum(dst[r0:r0 + s, c0:c0 + s], src)


def paint_band(A, header_text, out_dir, name, keys=RESERVED_KEYS, px_1024=None, emblem=None):
    """Paint the band (contract 4.3 steps 1-6) into A x A arrays (bottom-up, BaseColor display-encoded as the
    importer reads it) and write <name>_band_<Map>.png into `out_dir` (never the asset folder: a stray PNG is a
    validator ERROR). `emblem` = a TP_EMBLEMS key (texture pass only; None = the shipped emblem). Returns (paths,
    arrays, coverage {key: (rect slices, cov)}, report)."""
    rects = band_rects(A, px_1024=px_1024)
    base = np.zeros((A, A, 4), np.float32)
    nrm = np.zeros((A, A, 4), np.float32)
    msk = np.zeros((A, A, 4), np.float32)
    ctl = np.zeros((A, A, 4), np.float32)
    base[..., 3] = 1.0
    nrm[...] = (0.5, 0.5, 1.0, 1.0)
    cream = np.array(CREAM_SRGB, np.float32)
    cov_out, rep = {}, {}
    # -- header -----------------------------------------------------------------------
    if "header" in keys:
        _paint_header(A, header_text, rects, base, nrm, msk, ctl, cream, cov_out, rep)
    # -- emblem ---------------------------------------------------------------------------
    _paint_emblem(A, rects, base, msk, ctl, cov_out, rep, emblem=emblem)
    # -- write ------------------------------------------------------------------------------
    os.makedirs(out_dir, exist_ok=True)
    paths = {}
    for arr, m, is_data in ((base, "BaseColor", False), (nrm, "Normal", True), (msk, "MaskMap", True),
                            (ctl, "ControlMask", True)):
        p = os.path.join(out_dir, f"{name}_band_{m}.png")
        cs2_asset._write_png_raw(p, f"{name}Band{m}", arr, A, is_data)
        paths[m] = p
    return paths, {"BaseColor": base, "Normal": nrm, "MaskMap": msk, "ControlMask": ctl}, cov_out, rep


def _paint_header(A, header_text, rects, base, nrm, msk, ctl, cream, cov_out, rep):
    """The band's header rect (paint_band's original header block, unchanged)."""
    sl = cs2_compose._rect_slices(rects["header"], A)
    h, w = sl[0].stop - sl[0].start, sl[1].stop - sl[1].start
    ppu, ppv = w / (2 * HEADER_Y), h / (HEADER_BEAM[1] - HEADER_BEAM[0])
    tris, text_w = text_triangles(header_text, HEADER_CAP)
    max_w = 2 * (ORNAMENT_Y - ORNAMENT_D / 2 - 0.05)
    if text_w > max_w:
        raise ValueError(f"header text {header_text!r} is {text_w:.2f} m wide > {max_w:.2f} m "
                         f"(between the ornaments)")
    cov = _tri_coverage(tris, w, h, ppu, ppv)
    s = int(round(ORNAMENT_D * ppu))
    flake = G.render_alpha(G.snowflake(128.0, 128.0, 112.0, 24.0, bw=18.0), s, ss=8)
    for sy in (-1.0, 1.0):
        _place(cov, flake, w / 2.0 + sy * ORNAMENT_Y * ppu, h / 2.0)
    fld = FIELD_SRGB
    base[sl][..., 0:3] = fld * (1.0 - cov[..., None]) + cream * cov[..., None]
    ctl[sl][..., 0] = np.clip(1.0 - 2.0 * cov, 0.0, 1.0)
    msk[sl][..., 3] = BAND_SMOOTH
    nrm[sl][..., 0:3] = cs2_compose.height_to_normal(-ROUTE_DEPTH * cov, 0.5 * (ppu + ppv))[..., 0:3]
    cov_out["header"] = (sl, cov)
    rep["header"] = dict(px=(w, h), ppm=(round(ppu, 2), round(ppv, 2)), text=header_text,
                         text_width_m=round(text_w, 3), cap_m=HEADER_CAP, font="Bfont (builtin)",
                         ornament_px=s, coverage_mean=round(float(cov.mean()), 4))


def emblem_cov_lexa(w, h, ppm, spec):
    """T285: the disc's white coverage (w x h, BOTTOM-UP like the band arrays) for a TP_EMBLEMS entry: the designer's
    mark (lexa_mark, 4 x 4 supersampled) placed at (dx, dy) m, cut at clip_r, plus the rings. Raises when an unclipped
    mark would touch the outer ring or a clipped one leaves the rect."""
    import lexa_mark as LM
    asp = LM.ink_aspect()
    mark = LM.coverage(int(round(max(spec["h_m"] * asp, spec["h_m"]) * ppm)), ss=4)    # top-down
    mh, mw = mark.shape
    cx, cy = w / 2.0 + spec["dx_m"] * ppm, h / 2.0 - spec["dy_m"] * ppm               # top-down pixels
    r0, c0 = int(round(cy - mh / 2.0)), int(round(cx - mw / 2.0))
    cov = np.zeros((h, w), np.float32)
    ya, xa, yb, xb = max(r0, 0), max(c0, 0), min(r0 + mh, h), min(c0 + mw, w)
    cov[ya:yb, xa:xb] = mark[ya - r0:yb - r0, xa - c0:xb - c0]
    ss = 4
    yy, xx = np.meshgrid((np.arange(h * ss) + 0.5) / ss, (np.arange(w * ss) + 0.5) / ss, indexing="ij")
    rr = np.hypot(xx - w / 2.0, yy - h / 2.0) / ppm

    def down(m):
        return m.astype(np.float32).reshape(h, ss, w, ss).mean(axis=(1, 3))
    if spec["clip_r"] is not None:
        cov *= down(rr <= spec["clip_r"])
    else:
        r_in = min((rm - rw / 2.0 for rm, rw in spec["rings"]), default=EMBLEM_D / 2.0)
        if float(cov[down(rr >= r_in - 0.03) > 0].max(initial=0.0)) > 0.0:
            raise ValueError("T285 emblem: the mark comes within 3 cm of the ring (TP_EMBLEMS)")
    for rm, rw in spec["rings"]:
        cov = np.maximum(cov, down(np.abs(rr - rm) <= rw / 2.0))
    return cov[::-1].copy()


def _paint_emblem(A, rects, base, msk, ctl, cov_out, rep, emblem=None):
    """The band's emblem rect (paint_band's original emblem block, unchanged when `emblem` is None or "old"; else the
    designer's mark per TP_EMBLEMS[emblem], T285)."""
    fld = FIELD_SRGB
    sl = cs2_compose._rect_slices(rects["emblem"], A)
    h, w = sl[0].stop - sl[0].start, sl[1].stop - sl[1].start
    ppm = w / EMBLEM_D
    if emblem is not None and TP_EMBLEMS[emblem] is not None:
        spec = TP_EMBLEMS[emblem]
        covE = emblem_cov_lexa(w, h, ppm, spec)
        white = 0.92
        base[sl][..., 0:3] = fld * (1.0 - covE[..., None]) + white * covE[..., None]
        ctl[sl][..., 1] = np.clip(1.0 - 2.0 * covE, 0.0, 1.0)
        msk[sl][..., 3] = BAND_SMOOTH
        cov_out["emblem"] = (sl, covE)
        rep["emblem"] = dict(px=(w, h), ppm=round(ppm, 2), glyph=f"lexa_mark ({emblem})", spec=dict(spec),
                             white_frac=round(float(covE.mean()), 4))
        return
    gs = int(round(EMBLEM_GLYPH_FRAC * EMBLEM_D * ppm))
    covE = np.zeros((h, w), np.float32)
    _place(covE, G.render_alpha(G.cand_c(), gs, ss=8), w / 2.0, h / 2.0)
    ss = 4
    yy, xx = np.meshgrid((np.arange(h * ss) + 0.5) / ss, (np.arange(w * ss) + 0.5) / ss, indexing="ij")
    rr = np.hypot(xx - w / 2.0, yy - h / 2.0) / ppm
    rw, inset = EMBLEM_RING
    ring = (np.abs(rr - (EMBLEM_D / 2 - inset - rw / 2)) <= rw / 2).astype(np.float32)
    ring = ring.reshape(h, ss, w, ss).mean(axis=(1, 3))
    covE = np.maximum(covE, ring)
    white = 0.92
    base[sl][..., 0:3] = fld * (1.0 - covE[..., None]) + white * covE[..., None]
    ctl[sl][..., 1] = np.clip(1.0 - 2.0 * covE, 0.0, 1.0)
    msk[sl][..., 3] = BAND_SMOOTH
    cov_out["emblem"] = (sl, covE)
    rep["emblem"] = dict(px=(w, h), ppm=round(ppm, 2), glyph="ski_launcher_glyph.cand_c",
                         glyph_px=gs, ring=EMBLEM_RING)


def set_band_uvs(obj, table, A, layer=cs2_bake.TILE_LAYER, keys=RESERVED_KEYS, px_1024=None):
    """Band faces -> their rect (u along authoring +y, v along +z, read from +X). Every other loop is shifted +2 u
    (integer: same tiling) so no kit face can be pinned (skeptic determinism (a)). Runs on the joined mesh in the
    AUTHORING frame."""
    rects = band_rects(A, px_1024=px_1024)
    me = obj.data
    lay = me.uv_layers[layer]
    uv = cs2_uv.loop_uvs(lay)
    pv = np.zeros(len(me.polygons), np.int32)
    me.attributes["part"].data.foreach_get("value", pv)
    names = {i + 1: n for i, n in enumerate(table)}
    z0, z1 = HEADER_BEAM
    R = EMBLEM_D / 2
    for p in me.polygons:
        n = names.get(int(pv[p.index]), "")
        sl = range(p.loop_start, p.loop_start + p.loop_total)
        if n.startswith("header_"):
            u0, v0, u1, v1 = rects["header"]
            for li in sl:
                co = me.vertices[me.loops[li].vertex_index].co
                uv[li] = (u0 + (co.y + HEADER_Y) / (2 * HEADER_Y) * (u1 - u0),
                          v0 + (co.z - z0) / (z1 - z0) * (v1 - v0))
        elif n.startswith("emblemfront_"):
            u0, v0, u1, v1 = rects["emblem"]
            for li in sl:
                co = me.vertices[me.loops[li].vertex_index].co
                uv[li] = (u0 + (co.y + R) / EMBLEM_D * (u1 - u0),
                          v0 + (co.z - (EMBLEM_Z - R)) / EMBLEM_D * (v1 - v0))
    cs2_uv.set_loop_uvs(lay, uv)
    # every non-band UV island moved by a whole number of tiles (same texture phase) so its
    # min u >= 2: no kit face can lie inside a reserved rect and be pinned by accident
    band_faces = sorted(p.index for p in me.polygons
                        if names.get(int(pv[p.index]), "").startswith(BAND_PARTS))
    others = sorted(set(range(len(me.polygons))) - set(band_faces))
    start, total = cs2_uv.face_loop_table(me)
    for isl in cs2_uv.uv_islands(me, lay, faces=others):
        idx = np.concatenate([np.arange(start[f], start[f] + total[f]) for f in isl])
        k = math.ceil(2.0 - float(uv[idx, 0].min()))
        uv[idx, 0] += k
    cs2_uv.set_loop_uvs(lay, uv)
    pinned = sorted(cs2_uv.pinned_faces(me, lay, [rects[k] for k in keys]))
    if pinned != band_faces:
        raise RuntimeError(f"S3: pinned faces {len(pinned)} != band faces {len(band_faces)}")
    return rects


# ======================================================================================
# Contracts
# ======================================================================================

def _faces_of(obj, table, prefix):
    pv = np.zeros(len(obj.data.polygons), np.int32)
    obj.data.attributes["part"].data.foreach_get("value", pv)
    ids = {i + 1 for i, n in enumerate(table) if n.startswith(prefix)}
    return [p for p in obj.data.polygons if int(pv[p.index]) in ids]


def _bvh_without(obj, table, exclude_prefixes):
    pv = np.zeros(len(obj.data.polygons), np.int32)
    obj.data.attributes["part"].data.foreach_get("value", pv)
    ex = {i + 1 for i, n in enumerate(table) if n.startswith(tuple(exclude_prefixes))}
    M = obj.matrix_world
    verts = [tuple(M @ v.co) for v in obj.data.vertices]
    polys = [tuple(p.vertices) for p in obj.data.polygons if int(pv[p.index]) not in ex]
    return BVHTree.FromPolygons(verts, polys)


def contracts_authoring(obj, table, args):
    """S1, S2 (M8), S4, S7 (M5), G3, G4 on the joined mesh BEFORE orient_for_net."""
    rep = {}
    # S1: plankfront = ONE quad, +X, 7.50 x 1.50, center (-0.46, 0, 2.55)
    fs = _faces_of(obj, table, FRONT_PROBE)
    if len(fs) != 1 or len(fs[0].vertices) != 4:
        raise RuntimeError(f"S1: {FRONT_PROBE} has {len(fs)} polygons "
                           f"({[len(f.vertices) for f in fs]} verts), want ONE quad")
    f = fs[0]
    n = obj.matrix_world.to_3x3() @ f.normal
    co = np.array([tuple(obj.matrix_world @ obj.data.vertices[v].co) for v in f.vertices])
    ext = co.max(0) - co.min(0)
    cen = co.mean(0)
    if (n - Vector((1, 0, 0))).length > 1e-4:
        raise RuntimeError(f"S1/G4: plank normal {tuple(n)} != +X")
    if abs(ext[1] - PLANK_W) > 1e-3 or abs(ext[2] - PLANK_H) > 1e-3 or ext[0] > 1e-5:
        raise RuntimeError(f"S1: plank extents {ext} != (0, {PLANK_W}, {PLANK_H})")
    if np.abs(cen - np.array(PLANK_CENTRE_AUTH)).max() > 1e-4:
        raise RuntimeError(f"S1: plank center {cen} != {PLANK_CENTRE_AUTH}")
    rep["S1"] = dict(extents=[round(float(x), 4) for x in ext], centre=[round(float(x), 4) for x in cen])
    # S2 (M8): 21 x 5 rays along +X from the WE box, 5 m, hit nothing
    bvh = _bvh_without(obj, table, (FRONT_PROBE,))
    hy, z0, z1 = WE_BOX
    hits = []
    for i in range(21):
        for j in range(5):
            p = Vector((PLANK_FRONT_X + 1e-3, -hy + 2 * hy * i / 20, z0 + (z1 - z0) * j / 4))
            h = bvh.ray_cast(p, Vector((1, 0, 0)), 5.0)
            if h[0] is not None:
                hits.append((round(p.y, 2), round(p.z, 2)))
    if hits:
        raise RuntimeError(f"S2: {len(hits)} WE-box rays hit geometry: {hits[:6]}")
    rep["S2"] = "105 rays clear"
    # S4: eave underside >= header top + 0.005. Emblem inside the gable triangle, margin
    roof_z = min(float((obj.matrix_world @ obj.data.vertices[v].co).z)
                 for pre in ("roof_", "soffit_", "barge_") for p in _faces_of(obj, table, pre)
                 for v in p.vertices)
    if roof_z < HEADER_BEAM[1] + 0.005 - 1e-6:
        raise RuntimeError(f"S4: roof underside {roof_z:.4f} < header top + 0.005")
    # the slabs really pitch DOWN from the ridge: eave underside on the gable line and
    # nothing of the roof above the ridge cap (an inverted slab passes the line above)
    # lowest slab corner: the eave end face is perpendicular to the slope, so the bottom
    # corner sits h sin(pitch) inboard of the eave line, on the gable top line
    eave_under = GABLE_APEX - (EAVE_Y - 0.5 * ROOF_T * math.sin(math.radians(GABLE_PITCH))) * TAN30
    roof_top = max(float((obj.matrix_world @ obj.data.vertices[v].co).z)
                   for pre in ("roof_", "barge_") for p in _faces_of(obj, table, pre)
                   for v in p.vertices)
    if abs(roof_z - eave_under) > 0.01 or roof_top > RIDGE_CAP[2] + 1e-6:
        raise RuntimeError(f"S4: roof pitch wrong: eave underside {roof_z:.4f} (want "
                           f"{eave_under:.4f}), slab top {roof_top:.4f} (cap {RIDGE_CAP[2]})")
    margin = 1e9
    for p in _faces_of(obj, table, "emblemfront_"):
        for v in p.vertices:
            c = obj.matrix_world @ obj.data.vertices[v].co
            d_base = c.z - GABLE_BASE
            d_rake = ((GABLE_APEX - abs(c.y) * TAN30) - c.z) * math.cos(math.radians(GABLE_PITCH))
            margin = min(margin, d_base, d_rake)
    if margin < 0.10 - 1e-6:
        raise RuntimeError(f"S4: emblem margin to the gable triangle {margin:.3f} < 0.10")
    rep["S4"] = dict(roof_underside_min=round(roof_z, 4), roof_top=round(roof_top, 4),
                     emblem_margin=round(margin, 4))
    # S7 (M5): the whole disc visible along 45-deg-elevation head-on rays
    bvh = _bvh_without(obj, table, ("emblemfront_",))
    d = Vector((math.cos(math.radians(45)), 0.0, math.sin(math.radians(45))))
    blocked = []
    pts = [(0.0, 0.0)] + [(r * math.cos(2 * math.pi * k / 24), r * math.sin(2 * math.pi * k / 24))
                          for r in (0.25, 0.50, EMBLEM_D / 2 - 0.01) for k in range(24)]
    for (py, pz) in pts:
        p = Vector((EMBLEM_FACE_X + 1e-3, py, EMBLEM_Z + pz))
        if bvh.ray_cast(p, d, 30.0)[0] is not None:
            blocked.append((round(py, 2), round(pz, 2)))
    if blocked:
        raise RuntimeError(f"S7: {len(blocked)} of {len(pts)} emblem points hidden at 45 deg: "
                           f"{blocked[:6]}")
    rep["S7"] = f"{len(pts)} emblem points visible at 45 deg"
    # G3 (+ G1 below grade)
    W = K._world_coords(obj)
    lo, hi = W.min(0), W.max(0)
    mx, my = max(-lo[0], hi[0]), max(-lo[1], hi[1])
    if mx > HALF_X - LOT_MARGIN + 1e-6 or my > HALF_Y - LOT_MARGIN + 1e-6 or lo[2] < -1e-5:
        raise RuntimeError(f"G3: |x| {mx:.3f} |y| {my:.3f} min z {lo[2]:.4f} (limits "
                           f"{HALF_X - LOT_MARGIN}, {HALF_Y - LOT_MARGIN}, 0)")
    rep["G3"] = dict(x=(round(float(lo[0]), 3), round(float(hi[0]), 3)),
                     y=(round(float(lo[1]), 3), round(float(hi[1]), 3)),
                     z=(round(float(lo[2]), 3), round(float(hi[2]), 3)),
                     margin_x=round(HALF_X - mx, 3), margin_y=round(HALF_Y - my, 3))
    return rep


def contracts_oriented(obj, table):
    """G4 after orient_for_net (plank normal Blender -Y) and S6 (game-frame plank center
    = PLANK_CENTRE_GAME via the export map (x, y, z) -> (-x, z, -y): the game negates FBX x)."""
    f = _faces_of(obj, table, FRONT_PROBE)[0]
    n = obj.matrix_world.to_3x3() @ f.normal
    if (n - Vector((0, -1, 0))).length > 1e-4:
        raise RuntimeError(f"G4: oriented plank normal {tuple(n)} != (0, -1, 0)")
    co = np.array([tuple(obj.matrix_world @ obj.data.vertices[v].co) for v in f.vertices]).mean(0)
    game = (float(-co[0]) + 0.0, float(co[2]), float(-co[1]))      # FBX-raw (x, z, -y), then the game negates x
    if max(abs(a - b) for a, b in zip(game, PLANK_CENTRE_GAME)) > 1e-4:
        raise RuntimeError(f"S6: game plank center {game} != {PLANK_CENTRE_GAME}")
    return dict(plank_centre_game=[round(x, 4) for x in game], normal_game=(0, 0, 1))


def check_band(arrays, cov, rects, A, uv_obj=None, table=None, band_top=0.125):
    """S3 (texel aspect) + S5 (ControlMask zero under coverage >= 0.5, field slot, R+G+B <= 1, BaseColor alpha 1). S3
    UV containment is checked by set_band_uvs' pinning."""
    rep = {}
    ctl, base = arrays["ControlMask"], arrays["BaseColor"]
    if (ctl[..., 0:3].sum(-1) > 1.0 + 1e-3).any():
        raise RuntimeError("S5: ControlMask R + G + B > 1")
    if (base[..., 3] < 1.0).any():
        raise RuntimeError("S5: BaseColor alpha < 1")
    for key, ch in (("header", 0), ("emblem", 1)):
        if key not in cov:                  # fine-detail step 3d: the header left for the sign set
            continue
        sl, c = cov[key]
        sub = ctl[sl]
        if (sub[..., 0:3][c >= 0.5] > 0.0).any():
            raise RuntimeError(f"S5: {key} ControlMask non-zero under coverage >= 0.5")
        if not (sub[..., ch][c <= 0.0] == 1.0).all():
            raise RuntimeError(f"S5: {key} field slot {ch + 1} not 1 off the glyphs")
        rep[key] = dict(glyph_texels=int((c >= 0.5).sum()), field_texels=int((c <= 0.0).sum()))
    sl = cs2_compose._rect_slices(rects["header"], A)
    h, w = sl[0].stop - sl[0].start, sl[1].stop - sl[1].start
    exp_h = w / (2 * HEADER_Y) * (HEADER_BEAM[1] - HEADER_BEAM[0])
    if abs(exp_h - h) > 1.0:
        raise RuntimeError(f"S3: header texel aspect off by {exp_h - h:.2f} px")
    sl = cs2_compose._rect_slices(rects["emblem"], A)
    if (sl[0].stop - sl[0].start) != (sl[1].stop - sl[1].start):
        raise RuntimeError("S3: emblem rect not square")
    if max(r[3] for r in rects.values()) > band_top + 1e-9:
        raise RuntimeError(f"band top above v {band_top}")
    rep["S3"] = dict(header_px=(w, h), header_aspect_err_px=round(exp_h - h, 3))
    return rep


# ======================================================================================
# Bake hook
# ======================================================================================

def make_post(obj, band_paths, A, dspecs, keys=RESERVED_KEYS, px_1024=None, tp=None, table=None, mat_keys=None):
    rects = [band_rects(A, px_1024=px_1024)[k] for k in keys]

    def hook(base, nrm, msk, ctl, ao, mesh, A_):
        # N3: AO was multiplied over the restored band - copy it again, exactly as
        # cs2_bake._restore_reserved does (sRGB -> linear, tint 1, normal GL raw, mask R/A,
        # control RGB)
        px = {m: cs2_bake._load_rgba(p, A, f"band {m}") for m, p in band_paths.items()}
        for r in rects:
            sl = cs2_compose._rect_slices(r, A)
            base[sl][..., 0:3] = K.srgb_to_linear(px["BaseColor"][sl][..., 0:3])
            nrm[sl][..., 0:3] = px["Normal"][sl][..., 0:3]
            msk[sl][..., 0] = px["MaskMap"][sl][..., 0]
            msk[sl][..., 3] = px["MaskMap"][sl][..., 3]
            ctl[sl][..., 0:3] = px["ControlMask"][sl][..., 0:3]
        part_map, ppm = cs2_compose.rasterise_face_fields(mesh, A)
        h = cs2_compose.detail_height(mesh, A, dspecs) if dspecs else None
        uncovered = nrm[..., 0:3].max(axis=-1) < 1e-3
        opts = {"reserved": rects, "part_map": part_map, "noise_amp": 0.03, "gloss_var": 0.03,
                "contact": K.contact_map(mesh, A)}
        base, nrm, msk, ctl = cs2_compose.compose_maps(base, nrm, msk, ctl, None, h, ppm, opts)
        keep = np.zeros((A, A), bool)
        for r in rects:
            keep[cs2_compose._rect_slices(r, A)] = True
        n = nrm[..., 0:3] * 2.0 - 1.0
        n[..., 2] = np.maximum(n[..., 2], 0.05)
        n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-6)
        fix = ~keep
        nrm[fix, 0:3] = (n * 0.5 + 0.5)[fix]
        nrm[uncovered & fix, 0:3] = (0.5, 0.5, 1.0)
        nrm[..., 3] = 1.0
        if tp is not None:                  # texture pass: the weathering, on the composed maps, outside the band
            hook.weather = tp_weather(base, msk, mesh, A, table, mat_keys, rects, tp)
        hook.density = K.shipped_density(obj, A)
        hook.band_copied = True
        print(f"[sign] compose: band re-copied over AO (N3), relief "
              f"{(float(h.min()), float(h.max())) if h is not None else None}, w=1 median "
              f"{hook.density['median_w1']} px/m @ {A}")
        return base, nrm, msk, ctl
    hook.density = None
    hook.band_copied = False
    hook.weather = None
    return hook


# ======================================================================================
# Texture pass v1 (--texpass v1; nothing below runs with the flag off)
# ======================================================================================

def _srgb_to_lin1(c):
    c = float(c)
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def _lin_to_srgb1(c):
    c = min(max(float(c), 0.0), 1.0)
    return c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1.0 / 2.4) - 0.055


def tp_slot_for(target_srgb, field=FIELD_SRGB):
    """The VariationSet color that shows `target_srgb` in game on the 0.80 recolor field (T285: the game decodes
    the slot from sRGB and multiplies in linear)."""
    f = _srgb_to_lin1(field)
    return tuple(round(_lin_to_srgb1(_srgb_to_lin1(t) / f), 4) for t in target_srgb)


def tp_game_srgb(slot, field=FIELD_SRGB):
    """What a slot color shows in game on the 0.80 field (the inverse of tp_slot_for)."""
    f = _srgb_to_lin1(field)
    return tuple(round(_lin_to_srgb1(_srgb_to_lin1(s) * f), 4) for s in slot)


def tp_slots():
    """{1: slot 1, 2: slot 2} sRGB VariationSet colors under the pass: the designer's navy on both (T285)."""
    return {i: tp_slot_for(TP_NAVY_SRGB) for i in (1, 2)}


def texpass_begin(args):
    """None when the pass is off. Else register the family pass in cs2_tilesheet (plus this build's stand-ins), the family
    trim keys, the gate's plank key and its roof choice, and return the pass context. texpass_end undoes every table
    change, so a later build in the same process sees the tables as they were."""
    version = getattr(args, "texpass", "off")
    if version in (None, "off"):
        return None
    if getattr(args, "no_fine", False):
        raise ValueError("--texpass needs the fine build (drop --no-fine)")
    import cs2_tilesheet as TS
    tp = {"TS": TS, "version": version, "undo": [], "standins": {}, "weather": max(0.0, float(args.texpass_weather)),
          "work": tempfile.mkdtemp(prefix="sign_texpass_"), "roof": args.texpass_roof, "plank": args.texpass_plank,
          "heavy": args.texpass_heavy, "emblem": getattr(args, "texpass_emblem", "mark"),
          "slots": tp_slots(), "plank_srgb": TP_PLANK_SRGB}
    family = TS.TEXPASS[version]
    merged = dict(family)       # register_texpass skips a family key this build never registers (the lodges' slots v2)
    for k, s in sorted(TEXPASS_PICKS[args.texpass_picks].items()):
        if k not in family:                         # the family's own entry always wins
            merged[k] = dict(s)
            tp["standins"][k] = dict(s)
    if tp["standins"] and args.export:
        raise ValueError(f"--export with stand-in picks {sorted(tp['standins'])}: the gate ships only what "
                         f"cs2_tilesheet.TEXPASS[{version!r}] defines (--texpass-picks family)")
    try:
        plank = TP_PLANKS[args.texpass_plank]
        tile = plank["boards"] * plank["board_m"]
        K.BLDG_MATERIALS[TP_PLANK_KEY] = K.BldgMat(plank["set"], (tile, tile), tp["plank_srgb"],
                                                   smooth=PLANK_MAT.smooth)
        tp["undo"].append(lambda: K.BLDG_MATERIALS.pop(TP_PLANK_KEY, None))
        merged[TP_PLANK_KEY] = dict({"set": plank["set"], "tile_m": (tile, tile)}, **plank["controls"])
        TS.unregister_texpass()
        TS.TEXPASS[version] = merged
        tp["undo"].append(lambda: TS.TEXPASS.__setitem__(version, family))
        TS.register_texpass(version)
        tp["undo"].append(TS.unregister_texpass)
        TS.register_trim_materials()                # trim_grain: the family's painted trim (setdefault, stays registered)
        import inspect
        tp["cls_arg"] = "cls" in inspect.signature(TS.weather_overlay).parameters
        for k, cls in sorted(TP_WEATHER_CLASS.items()):      # until weather_overlay takes the class (sign/patches)
            if not tp["cls_arg"] and k not in TS.W_CLASS:
                TS.W_CLASS[k] = cls
                tp["undo"].append(lambda k=k: TS.W_CLASS.pop(k, None))
        role = getattr(TS, "texpass_role", None)    # the family's role table, once it has one (sign/patches)
        key = role(TP_ROOF_ROLE, TP_ROOF_KEY) if role else TP_ROOF_KEY
        if args.texpass_roof == "slate":
            key = TP_ROOF_SLATE
        elif args.texpass_roof == "true":
            m = K.BLDG_MATERIALS[key]
            size = TP_TRUE_SIZE_M.get(m.set)
            if size is None:
                raise KeyError(f"--texpass-roof true: no true size on record for {m.set} (TP_TRUE_SIZE_M)")
            K.BLDG_MATERIALS[key] = replace(m, tile_m=(size, size))
            tp["undo"].append(lambda key=key, m=m: K.BLDG_MATERIALS.__setitem__(key, m))
            if TP_ROOF_TRUE_CONTROLS:               # TS.TEXPASS[version] is this build's own merged dict
                TS.TEXPASS[version][key] = {**TS.TEXPASS[version][key], **TP_ROOF_TRUE_CONTROLS}
        tp["roof_key"] = key
    except Exception:
        texpass_end(tp)
        raise
    print(f"[sign] texpass {version}: family keys {sorted(family)}, stand-ins {sorted(tp['standins'])}, roof "
          f"{args.texpass_roof} -> {tp['roof_key']}, plank {args.texpass_plank}, heavy {args.texpass_heavy}, "
          f"weather {tp['weather']}")
    return tp


def texpass_end(tp):
    if tp is None:
        return
    while tp["undo"]:
        tp["undo"].pop()()


def tp_remat(parts, tp):
    """The pass's keys: the roof slabs on the roof key, painted trim on the family's grain trim, the plank on its key."""
    out = []
    for o, k in parts:
        n = o.name
        if n.startswith("roof_"):
            k = tp["roof_key"]
        elif k == "trim" and n.startswith(TP_TRIM_PREFIXES):
            k = TP_TRIM_KEY
        elif k == "plank":
            k = TP_PLANK_KEY
        out.append((o, k))
    return out


def _tp_mesh_arrays(obj):
    me = obj.data
    co = K._world_coords(obj)
    lv = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get("vertex_index", lv)
    start, total = cs2_uv.face_loop_table(me)
    nrm = np.empty(len(me.polygons) * 3, np.float32)
    me.polygons.foreach_get("normal", nrm)
    R = np.array(obj.matrix_world, np.float64)[:3, :3]
    nrm = nrm.reshape(-1, 3).astype(np.float64) @ R.T
    pv = np.zeros(len(me.polygons), np.int32)
    me.attributes["part"].data.foreach_get("value", pv)
    return me, co, lv, start, total, nrm, pv


def tp_uvs(obj, table, keys, tp):
    """Pass work on the joined mesh in the AUTHORING frame, before the band UVs:
    - roof tops: planar UVs, v up the slope on both sides (the kit's box projection ran one slope's courses upside down
      and stretched both by 1 / cos(pitch)).
    - the roof slab's underside: boards (TP_UNDER_KEY) running down the slope, not the roof key.
    - plank: a board seam of the scan on the plank's bottom edge.
    - density_w per face (TP_DENSITY, TP_FACE_W).
    Returns the half-turn share map (tp_share)."""
    me, co, lv, start, total, nrm, pv = _tp_mesh_arrays(obj)
    lay = me.uv_layers[cs2_bake.TILE_LAYER]
    uv = cs2_uv.loop_uvs(lay)
    names = [""] + list(table)
    mi = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get("material_index", mi)
    w = np.ones(len(me.polygons), np.float32)
    t_roof = K.square_tile_m(K.BLDG_MATERIALS[tp["roof_key"]])
    t_under = K.square_tile_m(K.BLDG_MATERIALS[TP_UNDER_KEY])
    i_under = sorted(keys).index(TP_UNDER_KEY)
    plank = TP_PLANKS[tp["plank"]]
    t_plank = plank["boards"] * plank["board_m"]
    dv_plank = (1.0 - plank["seam_phase"] / plank["boards"]) - PLANK_Z[0] / t_plank
    up = np.array((0.0, 0.0, 1.0))
    prefixes = sorted(TP_DENSITY.items(), key=lambda kv: -len(kv[0]))
    rep = {"roof_top": 0, "roof_under": 0, "plank": 0, "unwrapped": 0, "frame": 0}
    skeys = sorted(keys)
    by_part = {}
    for f in range(len(me.polygons)):
        by_part.setdefault(names[int(pv[f])], []).append(f)
    for name, faces in sorted(by_part.items()):
        for pre, (axis, mode) in sorted(TP_UNWRAP.items(), key=lambda kv: -len(kv[0])):
            if name.startswith(pre):
                tile = K.square_tile_m(K.BLDG_MATERIALS[skeys[int(mi[faces[0]])]])
                rep["unwrapped"] += tp_unwrap(faces, axis, mode, co, lv, start, total, nrm, uv, tile)
                break
        if name.startswith("plankframe_"):          # the frame's four front strips: one island each, not a hollow ring
            front = [f for f in faces if nrm[f][0] > 0.5]
            for i, f in enumerate(front):
                uv[int(start[f]):int(start[f] + total[f]), 0] += 7.0 * (i + 1)     # whole tiles: same texture phase
            rep["frame"] += len(front)
    for f in range(len(me.polygons)):
        name = names[int(pv[f])]
        n = nrm[f]
        sl = slice(int(start[f]), int(start[f] + total[f]))
        P = co[lv[sl]]
        if name.startswith(("roof_", "soffit_")) and abs(n[2]) > 0.5:
            ud = np.cross(up, n)
            ud /= max(float(np.linalg.norm(ud)), 1e-12)
            if n[2] > 0.0 and name.startswith("roof_"):
                vd = np.cross(n, ud)                          # up the slope
                uv[sl] = np.stack([P @ ud, P @ vd], 1) / t_roof
                rep["roof_top"] += 1
            elif n[2] < 0.0:
                d = np.cross(n, ud)                           # the slope line; boards run along it (u = the scan's grain)
                uv[sl] = np.stack([P @ d, P @ np.cross(n, d)], 1) / t_under
                mi[f] = i_under
                rep["roof_under"] += 1
        elif name.startswith("roof_") and abs(n[0]) > 0.5:
            # the slab's rake ends (behind the flush barges): along the slope, not a diagonal bar across the atlas
            Q = P - P.mean(0)
            d = np.linalg.eigh(np.cov(Q.T))[1][:, -1]
            d = d * (1.0 if d[2] > 0 else -1.0)
            uv[sl] = np.stack([P @ d, P @ np.cross(n, d)], 1) / t_roof
            rep["roof_rake"] = rep.get("roof_rake", 0) + 1
        elif name.startswith(("plankbody_", "plankfront_")) and abs(n[2]) < 0.5:
            uv[sl, 1] += dv_plank
            rep["plank"] += 1
        wt = 1.0
        for pre, val in prefixes:
            if name.startswith(pre):
                wt = float(val)
                break
        for pre, ax, sg, val in TP_FACE_W:
            if name.startswith(pre) and sg * n[ax] > 0.5:
                wt = float(val)
        w[f] = wt
    cs2_uv.set_loop_uvs(lay, uv)
    me.polygons.foreach_set("material_index", mi)
    me.attributes[cs2_uv.DENSITY_ATTR].data.foreach_set("value", w)
    share = tp_share(me, co, lv, start, total, nrm, pv, names)
    share["uv_edits"] = rep
    return share


def tp_unwrap(faces, axis, mode, co, lv, start, total, nrm, uv, tile):
    """Unroll one prism-like part's side faces (normal within about 17 degrees of square to `axis`: the faces and the
    chamfers between them) into one strip in the tile layer: one coordinate is the meter along the axis, the other the
    meters walked round the section. Each face only slides along the strip (no turn: `mode` "u" keeps v = along and
    u x v = the normal with the way round = axis x normal, "v" keeps u = along with the way round = normal x axis), so the
    source normals stay valid and the scan runs round the corners. The strip is cut at the widest gap between neighbor
    normals (a dropped face), else so that the face looking at -X (the back) comes last. Caps, cap chamfers and corner
    triangles keep the UVs they had. Returns the number of faces moved."""
    P_all = co[np.unique(np.concatenate([lv[int(start[f]):int(start[f] + total[f])] for f in faces]))]
    if axis is None:                                # the part's own long axis
        c = np.cov((P_all - P_all.mean(0)).T)
        ev, evec = np.linalg.eigh(c)
        a = evec[:, int(np.argmax(ev))]
        a = a * (1.0 if a[int(np.argmax(np.abs(a)))] > 0 else -1.0)
    else:
        a = np.array(axis, np.float64)
    a = a / np.linalg.norm(a)
    e1 = np.cross(a, (1.0, 0.0, 0.0)) if abs(a[0]) < 0.9 else np.cross(a, (0.0, 0.0, 1.0))
    e1 = np.cross(e1, a)                            # in the section plane; for a = Y or Z this is +X
    e1 = e1 / np.linalg.norm(e1)
    e2 = np.cross(a, e1)
    side = [f for f in faces if abs(float(nrm[f] @ a)) < 0.3]
    if len(side) < 2:
        return 0
    phi = np.array([math.atan2(float(nrm[f] @ e2), float(nrm[f] @ e1)) for f in side])
    order = np.argsort(phi, kind="stable")
    groups = []                                     # faces of one direction (coplanar pieces) share a strip slot
    for j in order:
        if groups and abs(phi[j] - groups[-1][0]) < 0.035:
            groups[-1][1].append(side[int(j)])
        else:
            groups.append([float(phi[j]), [side[int(j)]]])
    if len(groups) > 1 and abs(groups[0][0] + 2.0 * math.pi - groups[-1][0]) < 0.035:
        groups[0][1] += groups.pop()[1]
    ng = len(groups)
    gaps = [(groups[(i + 1) % ng][0] - groups[i][0]) % (2.0 * math.pi) for i in range(ng)]
    if ng > 1 and max(gaps) > math.radians(60.0):
        first = (int(np.argmax(gaps)) + 1) % ng     # the strip starts after the widest gap
    else:
        back = math.atan2(float(-e2[0]), float(-e1[0]))          # the direction of -X in the section plane
        last = int(np.argmin([abs((g[0] - back + math.pi) % (2.0 * math.pi) - math.pi) for g in groups]))
        first = (last + 1) % ng if mode == "u" else (last - 1) % ng
    seq = [groups[(first + i) % ng] for i in range(ng)] if mode == "u" else         [groups[(first - i) % ng] for i in range(ng)]
    s0, moved = 0.0, 0
    for _phi, fs in seq:
        n = np.sum([nrm[f] for f in fs], axis=0)
        n = n - a * float(n @ a)
        n = n / max(float(np.linalg.norm(n)), 1e-12)
        t = np.cross(a, n) if mode == "u" else np.cross(n, a)
        q_all = np.concatenate([co[lv[int(start[f]):int(start[f] + total[f])]] @ t for f in fs])
        q0, q1 = float(q_all.min()), float(q_all.max())
        for f in fs:
            sl = slice(int(start[f]), int(start[f] + total[f]))
            P = co[lv[sl]]
            around, along = s0 + (P @ t - q0), P @ a
            uv[sl] = (np.stack([around, along], 1) if mode == "u" else np.stack([along, around], 1)) / tile
            moved += 1
        s0 += q1 - q0
    return moved


def tp_share(me, co, lv, start, total, nrm, pv, names):
    """Faces of the TP_SHARE parts that repeat under the half turn (x, y, z) -> (2 PORTAL_X - x, -y, z): pair each with its
    image (centroid, normal and every vertex within 0.1 mm) and name one of the two the original. The original is the face of
    the plank front, else of the first part by name (pier_l before pier_r), else, inside one part, the face that looks at the
    road (+X), else the one on the -Y side. Returns the copies' faces and loops with their originals' loops."""
    area = cs2_uv.face_world_areas(me)
    elig = np.array([f for f in range(len(me.polygons)) if names[int(pv[f])].startswith(TP_SHARE)], np.int64)
    out = dict(dup_faces=np.zeros(0, np.int64), dup_loops=np.zeros(0, np.int64), canon_loops=np.zeros(0, np.int64),
               pairs=0, saved_m2=0.0, parts={})
    if len(elig) == 0:
        return out
    cen = np.array([co[lv[int(start[f]):int(start[f] + total[f])]].mean(0) for f in elig])
    nn = nrm[elig]
    turn = np.array((-1.0, -1.0, 1.0))
    shift = np.array((2.0 * PORTAL_X, 0.0, 0.0))
    rc, rn = cen * turn + shift, nn * turn
    done = set()
    dup_f, dup_l, can_l = [], [], []
    for a in range(len(elig)):
        f = int(elig[a])
        if f in done:
            continue
        d = np.abs(cen - rc[a]).max(1) + np.abs(nn - rn[a]).max(1)
        b = int(np.argmin(d))
        g = int(elig[b])
        if d[b] > 1e-4 or g == f or g in done or int(total[f]) != int(total[g]):
            continue
        lf = np.arange(int(start[f]), int(start[f] + total[f]))
        lg = np.arange(int(start[g]), int(start[g] + total[g]))
        Pf, Pg = co[lv[lf]] * turn + shift, co[lv[lg]]
        dist = np.abs(Pf[:, None, :] - Pg[None, :, :]).max(2)
        match = dist.argmin(1)
        if float(dist.min(1).max()) > 1e-4 or len(set(match.tolist())) != len(match):
            continue
        nf, ng = names[int(pv[f])], names[int(pv[g])]
        if nf != ng:
            if nf.startswith(FRONT_PROBE) != ng.startswith(FRONT_PROBE):
                f_first = nf.startswith(FRONT_PROBE)
            else:
                f_first = nf < ng
        elif abs(nrm[f][0]) > 1e-3:
            f_first = (nrm[f][0] > 0.0) != nf.startswith(TP_SHARE_BACK)
        else:
            f_first = cen[a][1] < cen[b][1]
        if f_first:                                   # g copies f: g's loop match[i] <- f's loop i
            dup_f.append(g)
            dup_l.append(lg[match])
            can_l.append(lf)
            part = ng
        else:
            dup_f.append(f)
            dup_l.append(lf)
            can_l.append(lg[match])
            part = nf
        out["parts"][part] = round(out["parts"].get(part, 0.0) + float(area[dup_f[-1]]), 3)
        done.update((f, g))
    if dup_f:
        out.update(dup_faces=np.array(dup_f, np.int64), dup_loops=np.concatenate(dup_l).astype(np.int64),
                   canon_loops=np.concatenate(can_l).astype(np.int64), pairs=len(dup_f),
                   saved_m2=round(float(area[np.array(dup_f)].sum()), 2))
    return out


SKYLINE_ORDERS = ("height", "width", "area", "side")


def skyline_pack(sizes, W, H, blocked=(), order="height"):
    """Bottom-left skyline packing of padded rects `sizes` [(w, h)] (px, ints) into W x H, in `order` (SKYLINE_ORDERS:
    tallest / widest / largest / longest side first). `blocked` = [(x0, x1, top)]: columns whose floor starts at `top` (a
    reserved rect in a corner). Returns [(x, y)] in input order, or None when a rect does not fit. Pure Python (no bpy):
    deterministic for a given input."""
    sky = [(0, 0, int(W))]                                    # (x, y, width), sorted by x

    def raise_to(sky, x, w, top):
        new = []
        for sx, sy, sw in sky:
            ex = sx + sw
            if ex <= x or sx >= x + w:
                new.append((sx, sy, sw))
                continue
            if sx < x:
                new.append((sx, sy, x - sx))
            if ex > x + w:
                new.append((x + w, sy, ex - (x + w)))
        new.append((x, top, w))
        new.sort()
        merged = [new[0]]
        for sx, sy, sw in new[1:]:
            px, py, pw = merged[-1]
            if py == sy and px + pw == sx:
                merged[-1] = (px, py, pw + sw)
            else:
                merged.append((sx, sy, sw))
        return merged
    for x0, x1, top in blocked:
        sky = raise_to(sky, int(x0), int(x1 - x0), int(top))
    pos = [None] * len(sizes)
    rank = {"height": lambda i: (-sizes[i][1], -sizes[i][0], i), "width": lambda i: (-sizes[i][0], -sizes[i][1], i),
            "area": lambda i: (-sizes[i][0] * sizes[i][1], -sizes[i][1], i),
            "side": lambda i: (-max(sizes[i]), -min(sizes[i]), i)}[order]
    for i in sorted(range(len(sizes)), key=rank):
        w, h = int(sizes[i][0]), int(sizes[i][1])
        best = None
        for j, (sx, _sy, _sw) in enumerate(sky):
            if sx + w > W:
                break
            y, k = 0, j
            while k < len(sky) and sky[k][0] < sx + w:
                y = max(y, sky[k][1])
                k += 1
            if y + h > H:
                continue
            if best is None or (y, sx) < best:
                best = (y, sx)
        if best is None:
            return None
        y, x = best
        pos[i] = (x, y)
        sky = raise_to(sky, x, w, y + h)
    return pos


def tp_pack_plan(obj, A, reserved, margin, share):
    """The pass's unique layout, computed on the tile layer before the bake: every UV island of the free faces (not in a
    reserved rect, not a share copy) keeps its shape and direction (uniform scale and a move only: the bake does not turn
    tangent normals) at px/m = k x its area-weighted density_w, k the largest value whose rects the skyline packer fits with
    `margin` px between islands. An island wider or taller than the atlas is clamped to it. Returns the plan."""
    me = obj.data
    lay = me.uv_layers[cs2_bake.TILE_LAYER]
    pinned = cs2_uv.pinned_faces(me, lay, reserved)
    hold = set(pinned) | set(int(f) for f in share["dup_faces"])
    free = [i for i in range(len(me.polygons)) if i not in hold]
    uv = cs2_uv.loop_uvs(lay)
    start, total = cs2_uv.face_loop_table(me)
    wa = cs2_uv.face_world_areas(me)
    ua = cs2_uv.face_uv_areas(me, uv, start, total)
    weights = cs2_uv.face_density_weights(me)
    isl = []
    for faces in cs2_uv.uv_islands(me, lay, faces=free):
        idx = np.concatenate([np.arange(start[f], start[f] + total[f]) for f in faces])
        a3, a2 = float(wa[faces].sum()), float(ua[faces].sum())
        m_per_uv = math.sqrt(a3 / a2) if a2 > 1e-14 and a3 > 1e-12 else 0.0
        wt = float((weights[faces] * wa[faces]).sum() / a3) if a3 > 1e-12 else 1.0
        lo, hi = uv[idx].min(0), uv[idx].max(0)
        isl.append(dict(idx=idx, faces=faces, lo=lo, ext=(hi - lo), m=m_per_uv, w=wt))
    half = margin // 2
    blocked = []
    for (u0, v0, u1, v1) in reserved:
        if u0 * A > margin or v0 * A > margin:
            raise ValueError(f"texpass pack: reserved rect {(u0, v0, u1, v1)} is not in the lower-left corner")
        blocked.append((0, int(math.ceil(u1 * A)) + half, int(math.ceil(v1 * A)) + half))
    lim = float(A - margin - 1)

    def scales(k):
        out = []
        for d in isl:
            s = d["m"] * k * d["w"]                            # px per UV unit
            ex = float(max(d["ext"][0], d["ext"][1], 1e-12))
            out.append(min(s, lim / ex))
        return out

    def fit(k, order):
        sc = scales(k)
        sizes = [(max(1, int(math.ceil(d["ext"][0] * s))) + margin, max(1, int(math.ceil(d["ext"][1] * s))) + margin)
                 for d, s in zip(isl, sc)]
        pos = skyline_pack(sizes, A, A, blocked, order)
        return None if pos is None else (sc, pos)
    best = None                                     # (k, order, (scales, positions)): the densest fit of any order
    for order in SKYLINE_ORDERS:
        lo_k, hi_k, got = 1.0, 4096.0, None
        for _ in range(22):
            k = 0.5 * (lo_k + hi_k)
            r = fit(k, order)
            if r is None:
                hi_k = k
            else:
                lo_k, got = k, (k, order, r)
        # a heuristic packer is not monotone in k: a few steps above the bisection's edge sometimes fit again
        for step in range(1, 13):
            if got is None:
                break
            r = fit(got[0] * (1.0 + 0.01 * step), order)
            if r is not None:
                got = (got[0] * (1.0 + 0.01 * step), order, r)
        if got is not None and (best is None or got[0] > best[0]):
            best = got
    if best is None:
        raise RuntimeError("texpass pack: nothing fits")
    k, pack_order, (sc, pos) = best
    islands, face_ppm, px_area, clamped = [], np.zeros(len(me.polygons)), 0.0, 0
    for d, s, (x, y) in zip(isl, sc, pos):
        islands.append((d["idx"], d["lo"], float(s), int(x + half), int(y + half)))
        ppm = s / d["m"] if d["m"] > 0 else 0.0
        face_ppm[d["faces"]] = ppm
        px_area += float(ua[d["faces"]].sum()) * s * s
        clamped += int(s < d["m"] * k * d["w"] * (1.0 - 1e-9))
    return dict(A=int(A), margin=int(margin), k=float(k), islands=islands, pinned=sorted(pinned), face_ppm=face_ppm,
                fill=px_area / float(A * A), clamped=clamped, free_faces=len(free), order=pack_order)


def tp_pack_layout(plan, shr):
    """The stand-in for cs2_uv._pack_layout during the pass's bake: write the plan into UVUnique and park the share copies
    outside the atlas, so the bake, its AO and the compose step see every shared face once (its original)."""
    def layout(obj, mesh, A, reserved, margin_px=None, equalise=True, density_layer=cs2_uv.DENSITY_ATTR, share=None):
        if int(A) != plan["A"]:
            raise RuntimeError(f"texpass pack: plan made for {plan['A']}, bake asks {A}")
        layer = mesh.uv_layers[cs2_uv.UNIQUE_LAYER]
        mesh.uv_layers.active = layer
        uv = cs2_uv.loop_uvs(layer)
        for idx, lo, s, x, y in plan["islands"]:
            uv[idx] = ((uv[idx] - lo) * s + np.array((x, y), np.float64)) / float(A)
        if len(shr["dup_loops"]):                   # every copy at u >= TP_PARK_U, whatever its tile UV was
            uv[shr["dup_loops"], 0] += TP_PARK_U - float(uv[shr["dup_loops"], 0].min())
        cs2_uv.set_loop_uvs(layer, uv)
        d = plan["face_ppm"][plan["face_ppm"] > 0]
        print(f"[sign] texpass pack @ {A}: {len(plan['islands'])} islands, {len(plan['pinned'])} pinned faces, "
              f"{len(shr['dup_faces'])} shared faces parked, margin {plan['margin']} px, w=1 {plan['k']:.1f} px/m, "
              f"fill {plan['fill']:.3f}, clamped {plan['clamped']}")
        return {"A": int(A), "margin_px": plan["margin"], "faces": len(mesh.polygons),
                "pinned_faces": len(plan["pinned"]), "islands": len(plan["islands"]), "band": (0.0, 1.0),
                "w1_px_per_m": round(plan["k"], 2), "fill": round(plan["fill"], 4), "clamped": plan["clamped"],
                "order": plan["order"],
                "shared_faces": int(len(shr["dup_faces"])),
                "px_per_m": {"min": float(d.min()) if d.size else 0.0, "median": float(np.median(d)) if d.size else 0.0,
                             "max": float(d.max()) if d.size else 0.0}}
    return layout


def tp_finish_uvs(obj, plan, share, reserved):
    """After the bake: every share copy takes its original's packed UVs. Then the library's layout contract (every loop in
    [0, 1], nothing free inside a reserved rect, no collapsed island)."""
    me = obj.data
    layer = me.uv_layers[cs2_uv.UNIQUE_LAYER]
    uv = cs2_uv.loop_uvs(layer)
    if len(share["dup_loops"]):
        uv[share["dup_loops"]] = uv[share["canon_loops"]]
        cs2_uv.set_loop_uvs(layer, uv)
    cs2_uv.check_layout(me, me.uv_layers[cs2_uv.UNIQUE_LAYER], reserved, set(plan["pinned"]))


def _tp_native_px(mat):
    """Texels across the SQUARE tile of a set material's Color map (a 2:1 set is stacked along its short axis)."""
    p = cs2_bake.find_set_map(cs2_bake._set_dir(mat.set), "Color")
    img = bpy.data.images.load(p, check_existing=False)
    try:
        return int(max(img.size[0], img.size[1]))
    finally:
        bpy.data.images.remove(img)


def tp_swatch_source(key, ppm, tp):
    """One scanned key's bake source = the FAMILY SWATCH content (cs2_tilesheet._swatch_maps: the registered pass's scan,
    tile size, tint to the palette mean, swatch controls, rib relief, smoothness target) at 3 x `ppm` (never past the scan's
    own resolution), written as a tiling set. Also the key's weathered / clean ratio tile and smoothness shift from the
    family's "~w" overlay (cs2_tilesheet.weather_overlay with the sheet's seed), blurred to low frequency: tp_weather
    samples it at the face's tile UV. Returns (MaterialSpec, info)."""
    TS = tp["TS"]
    m = K.BLDG_MATERIALS[key]
    tile = K.square_tile_m(m)
    native = _tp_native_px(m)
    # in steps of 128 px, so two builds whose packs differ by a few px/m share one prefiltered tile (the cache key is N)
    N = int(max(16, min(128 * math.ceil(tile * K.PREFILTER_FACTOR * float(ppm) / 128.0), native)))
    if key == TP_HEAVY_KEY and tp.get("heavy") == "lodge":    # the lodge sheet's density, in the same 128 px steps
        N = int(min(128 * max(1, round(tile * TP_HEAVY_LODGE_PPM / 128.0)), native))
    swatch = getattr(TS, "swatch_maps", None) or TS._swatch_maps      # the public name once the family module has it
    base, nrm, metal, sm, slot, info = swatch(key, N, None, repeat=1, layout_name="rollout")
    if key in TS.TRIM_SMOOTH:                               # the strip keys' measured smoothness (not in SMOOTH_TARGET)
        sm = np.clip(sm - sm.mean() + float(TS.TRIM_SMOOTH[key]), 0.0, 1.0)
    tag = f"sw_{key}_{N}"
    ddir = os.path.join(tp["work"], tag)
    os.makedirs(ddir, exist_ok=True)
    col = np.rint(np.clip(K.linear_to_srgb(base), 0.0, 1.0) * 255.0) / 255.0
    for mp, rgb in (("Color", col), ("NormalGL", nrm), ("Roughness", np.repeat((1.0 - sm)[..., None], 3, -1))):
        px = np.ones(rgb.shape[:2] + (4,), np.float64)
        px[..., :3] = np.clip(rgb, 0.0, 1.0)
        K._write_raw_png(os.path.join(ddir, f"{tag}_{mp}.png"), px)
    spec = cs2_bake.MaterialSpec(texture_set=ddir, metres_per_tile=tile, tint=(1.0, 1.0, 1.0), metal=float(metal),
                                 rough=None, slot=int(slot), recolor_albedo=True if m.recolor else None,
                                 projection="planar" if m.proj == "inplane" else "box")
    info = dict(info, swatch=True, N=N, native_px=native, source_ppm=round(N / tile, 1), filtered_dir=ddir,
                target_srgb=list(m.target_srgb) if m.target_srgb else None,
                mean_srgb=[round(float(c), 3) for c in K.linear_to_srgb(base.reshape(-1, 3).mean(0))],
                smooth_mean=round(float(sm.mean()), 3), standin=key in tp["standins"])
    cls = TS.W_CLASS.get(key) or TP_WEATHER_CLASS.get(key)
    if cls and tp["weather"] > 0.0:
        wkey = key + TS.W_SUFFIX
        seed = int(hashlib.sha1(wkey.encode()).hexdigest()[:8], 16)                 # the sheet's seed for this cell
        bw, _mt, smw = TS.weather_overlay(wkey, base, nrm, metal, sm, seed, **({"cls": cls} if tp["cls_arg"] else {}))
        sig = TP_RATIO_BLUR_M * N / tile
        ratio = TS.blur_periodic(bw / np.maximum(base, 1e-4), sig)
        ds = TS.blur_periodic(smw - sm, sig)
        nr = int(max(16, min(N, round(tile * TP_RATIO_PPM))))
        tp.setdefault("ratio", {})[key] = (K.box_filter(ratio, nr).astype(np.float32),
                                          K.box_filter(ds[..., None], nr)[..., 0].astype(np.float32))
        info["weather_class"] = cls
        info["weather_ratio_mean"] = [round(float(c), 3) for c in ratio.reshape(-1, 3).mean(0)]
    return spec, info


def tp_bake_sources(keys, key_ppm, band_paths, tp):
    """bake_sources under the pass: scanned keys from the family swatch (tp_swatch_source), flat keys as before."""
    keys = sorted(keys)
    flat = [k for k in keys if k != BAND_KEY and not K.BLDG_MATERIALS[k].set]
    specs, info = K.material_specs(flat, 64.0)
    out = {}
    for i, k in enumerate(keys):
        if k == BAND_KEY:
            out[i] = cs2_bake.SourceSet(base=band_paths["BaseColor"], normal=band_paths["Normal"],
                                        normal_convention="GL", mask=band_paths["MaskMap"],
                                        control=band_paths["ControlMask"], uv=None, slot=0, recolor_albedo=False)
            info[k] = dict(band=True, files={m: os.path.basename(p) for m, p in band_paths.items()})
            continue
        if k not in flat:
            specs[k], info[k] = tp_swatch_source(k, key_ppm.get(k, 64.0), tp)
        ss = cs2_bake._resolve_spec(cs2_bake._as_material_spec(specs[k], k), k)
        out[i] = replace(ss, uv=cs2_bake.TILE_LAYER)
    return out, info, keys.index(BAND_KEY)


def tp_fields(me, A, dilate_px=3.0):
    """Per texel of the unique layout: authoring position and normal (the mesh is oriented: its (x, y, z) = authoring
    (y, -x, z)), part id (0 = gutter), material index (-1 = gutter) and the face's tile UV. Two passes: dilated (the borders
    the first mips read), then exact."""
    tile = cs2_bake.ATLAS_LAYER if cs2_bake.ATLAS_LAYER in me.uv_layers else cs2_bake.TILE_LAYER
    tuv = cs2_uv.loop_uvs(me.uv_layers[tile])
    ids = cs2_compose.part_indices(me)
    mi = cs2_bake._polygon_material_indices(me)
    P = np.zeros((A, A, 3), np.float32)
    N = np.zeros((A, A, 3), np.float32)
    T = np.zeros((A, A, 2), np.float32)
    part = np.zeros((A, A), np.int32)
    mat = np.full((A, A), -1, np.int32)
    for dil in (float(dilate_px), 0.0):
        for poly, sl, mask, X, Y, q, Pv, _ppm in cs2_compose.iter_face_rasters(me, A, cs2_uv.UNIQUE_LAYER, dil):
            qm, Pm, Mt = cs2_compose._affine_uv_to_world(q, Pv)
            d = np.stack([X - qm[0], Y - qm[1]], -1)
            w = Pm + d @ Mt
            t = tuv[poly.loop_start:poly.loop_start + poly.loop_total]
            tm = t.mean(0)
            Tt = np.linalg.lstsq(q - qm, t - tm, rcond=None)[0]
            nw = poly.normal
            P[sl][mask] = np.stack([-w[..., 1], w[..., 0], w[..., 2]], -1)[mask]
            N[sl][mask] = (-nw.y, nw.x, nw.z)
            T[sl][mask] = (tm + d @ Tt)[mask]
            part[sl][mask] = ids[poly.index]
            mat[sl][mask] = mi[poly.index]
    return P, N, T, part, mat


def _tp_smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def tp_weather(base, msk, me, A, table, keys, reserved, tp):
    """The pass's weathering, pixels only (LINEAR base and MaskMap changed in place; nothing inside a reserved rect):
    where a real timber-and-stone gate weathers, the texel moves toward the family's "~w" look of its key (the ratio tile of
    tp_swatch_source at the face's tile UV), by a soft mask in authoring meters:
        splash   piers, plinths, footings: from grade to the family's side base band (TileWeather.base_h)
        feet     posts and braces: the first 0.3 m over the pier cap (water stands on the cap)
        exposed  posts, braces, beams, plate: outside the roof's cover (|y| past the eave line)
        eave     roof tops: the lowest courses, the family's roof-eave band length up the slope
        cap      pier cap tops: patches
        trim     barges and ridge: thin, patchy
    plus the drip line: beams darker and a little glossier in a 0.4 m band under each eave. Every mask is at least 0.3 m
    deep with soft edges of 0.1 m or more, and is the same under the half turn that the shared parts repeat by (it reads |y|
    and z only). Returns the report."""
    import cs2_weather
    TS = tp["TS"]
    strength = float(tp["weather"])
    rep = {"strength": strength, "rules": {}}
    if strength <= 0.0:
        return rep
    P, N, T, part, mat = tp_fields(me, A)
    keys = sorted(keys)
    names = [""] + list(table)
    rules = TS.TileWeather()
    seed = zlib.crc32(b"SkiResortGate:texpass")
    covered = part > 0
    for r in reserved:
        covered[cs2_compose._rect_slices(r, A)] = False
    idx = np.nonzero(covered)
    p = P[idx].astype(np.float64)
    n = N[idx]
    pid = part[idx]
    z, ay = p[:, 2], np.abs(p[:, 1])
    wob = cs2_weather.vnoise3(p / 0.6, seed) - 0.5                     # 0.6 m cells, +-0.5
    patch = cs2_weather.vnoise3(p / 0.45 + 17.0, seed + 1)

    def of(*prefixes):
        ids = [i for i, nm in enumerate(names) if nm and nm.startswith(prefixes)]
        return np.isin(pid, ids)
    m = np.zeros(len(z), np.float64)
    h = float(rules.base_h["side"])
    sel = of("pier_", "pierplinth_", "footing_")
    splash = np.where(sel, 1.0 - _tp_smooth(h - 0.35, h + 0.05, z + 0.25 * wob), 0.0)
    sel = of("tpost_", "brace_")
    feet = np.where(sel, 0.9 * (1.0 - _tp_smooth(0.08, 0.38, z - POST[1] + 0.12 * wob)), 0.0)
    sel = of("tpost_", "brace_", "beamlow_", "beamhead_", "beamheadfront_", "plate_")
    exposed = np.where(sel, 0.75 * _tp_smooth(EAVE_Y - 0.35, EAVE_Y + 0.45, ay + 0.3 * wob), 0.0)
    sel = of("roof_") & (n[:, 2] > 0.5)
    up_slope = (EAVE_Y - ay) / math.cos(math.radians(GABLE_PITCH))
    band = float(rules.roof_eave_m["back"])
    eave = np.where(sel, 0.85 * (1.0 - _tp_smooth(0.3 * band, band, up_slope + 0.3 * wob)), 0.0)
    sel = of("piercap_") & (n[:, 2] > 0.5)
    cap = np.where(sel, 0.6 * _tp_smooth(0.35, 0.75, patch), 0.0)
    sel = of("barge_", "ridge_")
    trim = np.where(sel, 0.45 * (0.6 + 0.8 * patch), 0.0)
    for nm, a in (("splash", splash), ("feet", feet), ("exposed", exposed), ("eave", eave), ("cap", cap),
                  ("trim", trim)):
        m = np.maximum(m, a)
        rep["rules"][nm] = {"texels": int((a > 0.05).sum()), "mean": round(float(a[a > 0.05].mean()), 3)
                            if (a > 0.05).any() else 0.0}
    m = np.clip(m * strength, 0.0, 1.0)
    b = base[idx][:, :3].astype(np.float64)
    s = msk[idx][:, 3].astype(np.float64)
    kid = mat[idx]
    t = T[idx].astype(np.float64)
    used = {}
    for i, key in enumerate(keys):
        got = tp.get("ratio", {}).get(key)
        if got is None:
            continue
        sel = (kid == i) & (m > 0.003)
        if not sel.any():
            continue
        ratio, ds = got
        nr = ratio.shape[0]
        f = (t[sel] % 1.0) * nr - 0.5
        i0 = np.floor(f).astype(np.int64)
        fr = f - i0
        x0, y0 = i0[:, 0] % nr, i0[:, 1] % nr
        x1, y1 = (x0 + 1) % nr, (y0 + 1) % nr
        wx, wy = fr[:, 0:1], fr[:, 1:2]
        rr = ((ratio[y0, x0] * (1 - wx) + ratio[y0, x1] * wx) * (1 - wy)
              + (ratio[y1, x0] * (1 - wx) + ratio[y1, x1] * wx) * wy)
        dd = ((ds[y0, x0] * (1 - wx[:, 0]) + ds[y0, x1] * wx[:, 0]) * (1 - wy[:, 0])
              + (ds[y1, x0] * (1 - wx[:, 0]) + ds[y1, x1] * wx[:, 0]) * wy[:, 0])
        mm = m[sel]
        b[sel] *= 1.0 + (rr - 1.0) * mm[:, None]
        s[sel] += dd * mm
        used[key] = int(sel.sum())
    # the drip line: the eaves end over the beams, their runoff wets a band of every beam face under them
    sel = of("beamlow_", "beamhead_", "beamheadfront_", "plate_")
    drip = np.where(sel, np.exp(-((ay - EAVE_Y) / 0.20) ** 2) * (0.6 + 0.8 * patch), 0.0) * strength
    b *= (1.0 - 0.14 * np.clip(drip, 0.0, 1.0))[:, None]
    s += 0.05 * np.clip(drip, 0.0, 1.0)
    rep["rules"]["drip"] = {"texels": int((drip > 0.05).sum()), "mean": round(float(drip[drip > 0.05].mean()), 3)
                            if (drip > 0.05).any() else 0.0}
    base[idx[0], idx[1], :3] = np.clip(b, 0.0, 1.0).astype(np.float32)
    msk[idx[0], idx[1], 3] = np.clip(s, 0.0, 1.0).astype(np.float32)
    rep["keys"] = used
    rep["family_rules"] = {"base_h_side": h, "roof_eave_m_back": band}
    return rep


def tp_density_table(obj, table, A, face_keys):
    """Shipped px/m per part and per material key (area-weighted median over the faces, share copies included) and the
    faces' kept area."""
    me = obj.data
    d = cs2_uv.face_px_per_m(me, me.uv_layers[cs2_uv.UNIQUE_LAYER], A)
    a = cs2_uv.face_world_areas(me)
    pv = cs2_compose.part_indices(me)
    names = [""] + list(table)

    def wmed(sel):
        sel = sel & np.isfinite(d)
        if not sel.any():
            return None
        order = np.argsort(d[sel])
        dd, aa = d[sel][order], a[sel][order]
        c = np.cumsum(aa)
        return round(float(dd[np.searchsorted(c, 0.5 * c[-1])]), 1)
    by_part, by_key = {}, {}
    for i, nm in enumerate(names):
        sel = pv == i
        if nm and sel.any():
            by_part[nm] = [round(float(a[sel].sum()), 2), wmed(sel)]
    for k in sorted(set(face_keys)):
        sel = np.array([fk == k for fk in face_keys])
        by_key[k] = [round(float(a[sel].sum()), 2), wmed(sel)]
    return {"by_part_m2_ppm": by_part, "by_key_m2_ppm": by_key}


# ======================================================================================
# Run
# ======================================================================================

def mesh_hash(obj):
    import lodge
    return lodge.mesh_hash(obj)


def _sha(path):
    with open(path, "rb") as fh:
        return hashlib.sha1(fh.read()).hexdigest()[:12]


def we_block():
    return {"PLANK_CENTRE_GAME": list(PLANK_CENTRE_GAME), "normal_game": [0.0, 0.0, 1.0],
            "PLANK_W": PLANK_W, "PLANK_H": PLANK_H, "WE_MARGIN": WE_MARGIN,
            "WE_MAX_WIDTH": WE_MAX_WIDTH, "WE_STANDOFF": WE_STANDOFF, "WE_OFFSET": list(WE_OFFSET),
            "layout": WE_LAYOUT, "frame": "game: lot-center origin at grade, +Z road, y up"}


def _we_mock_object(obj, text, A):
    """Preview-only copy of `obj` + the WE mock text on the plank (post-orient frame), its
    loops mapped to a fully-covered cream texel of the header. Never exported."""
    rects = band_rects(A)
    u0, v0, u1, v1 = rects["header"]
    ctl = None
    tris, w = text_triangles(text, 0.55)
    scale = min(1.0, WE_MAX_WIDTH / max(w, 1e-6))
    mock = obj.copy()
    mock.data = obj.data.copy()
    mock.name = obj.name + "WeMock"
    bpy.context.scene.collection.objects.link(mock)
    bm = bmesh.new()
    bm.from_mesh(mock.data)
    lay = bm.loops.layers.uv.get(cs2_uv.UNIQUE_LAYER)
    # authoring (x, y, z) -> post-orient Blender (y, -x, z). The plank faces Blender -Y
    yb = -(PLANK_FRONT_X + WE_STANDOFF)
    zc = PLANK_CENTRE_AUTH[2]
    cream_uv = getattr(_we_mock_object, "cream_uv", (0.5 * (u0 + u1), 0.5 * (v0 + v1)))
    for t in tris:
        vs = [bm.verts.new((p[0] * scale, yb, zc + p[1] * scale)) for p in t]
        try:
            f = bm.faces.new(vs)
        except ValueError:
            continue
        f.normal_update()
        if f.normal.y > 0:
            f.normal_flip()
        for lp in f.loops:
            lp[lay].uv = cream_uv
    bm.to_mesh(mock.data)
    bm.free()
    return mock


# T72 (review 9): close-ups for the stone / roof density check. (name, part prefixes the camera centers on, camera
# direction in the ORIENTED Blender frame (-y = the road side, as the "front" view), distance m)
CLOSEUP_SHOTS = (("stone", ("pier_r", "piercap_r", "tpost_r"), (0.50, -1.0, 0.30), 5.0),
                 ("roof", ("roof_signR",), (0.55, -1.0, 0.85), 6.5))


def render_closeups(obj, table, asset_dir, name, out_dir, tint):
    """PBR close-ups (cs2_preview rig, the shipped textures) of CLOSEUP_SHOTS at noon. Written as
    `<name>_closeup_<shot>.png`."""
    import cs2_preview
    os.makedirs(out_dir, exist_ok=True)
    rig = cs2_preview._Rig(obj, None)
    written = []
    try:
        cam = cs2_preview._make_camera(rig)
        cs2_preview._assign(obj, cs2_preview._pbr_material(rig, asset_dir, name, tint))
        sc = rig.scene
        sc.render.resolution_x, sc.render.resolution_y = 1300, 1000
        _world, sun = cs2_preview._make_world(rig, **cs2_preview.NOON)
        gnd = cs2_preview._make_ground(rig)
        for vname, prefixes, vdir, dist in CLOSEUP_SHOTS:
            pts = [tuple(obj.matrix_world @ obj.data.vertices[v].co)
                   for pre in prefixes for p in _faces_of(obj, table, pre) for v in p.vertices]
            if not pts:
                raise RuntimeError(f"closeup {vname}: no faces for {prefixes}")
            cs2_preview._aim(cam, Vector(np.mean(pts, axis=0)), vdir, dist)
            written.append(cs2_preview._render(rig, os.path.join(out_dir, f"{name}_closeup_{vname}.png"),
                                               engine="EEVEE"))
        for o in (gnd, sun):
            rig.objects.remove(o)
            bpy.data.objects.remove(o, do_unlink=True)
        sc.world = None
    finally:
        rig.restore()
    return written


def run(args):
    tp = texpass_begin(args)                # None with --texpass off (the default)
    try:
        return _run(args, tp)
    finally:
        texpass_end(tp)


def _run(args, tp=None):
    if not bpy.app.background:
        raise RuntimeError("welcome_sign.py runs headless only (ROUND-SPEC R10)")
    t0 = time.perf_counter()
    letter_dir, default_name = letter_names(args.letter)
    name = cs2_asset.validate_asset_name(args.name or default_name)
    rep = cs2_validate._Report(name)
    cs2_validate.lint_asset_name(name, rep)
    if any(f[0] == "ERROR" for f in rep):
        raise RuntimeError(f"{name}: name lint {list(rep)}")
    out = os.path.abspath(args.out) if args.out else (letter_dir if args.export else
                                                      os.path.join(tempfile.gettempdir(), "welcome_sign", args.letter))
    asset_dir = os.path.join(out, name)
    A = int(args.tex) if args.finish else 512
    ao = int(args.ao_samples) if args.finish else 0
    clear_scene()
    fine = not getattr(args, "no_fine", False)          # fine-detail step 3d (module docstring)
    bkeys = FINE_KEYS if fine else RESERVED_KEYS
    # 1-2 parts
    parts = build_parts(args, fine)
    names = [o.name for o, _ in parts]
    if len(set(names)) != len(names) or any("." in n for n in names):
        raise RuntimeError(f"part names not unique: {names}")
    signset = None
    if fine:                       # the header faces leave the host for the sign set (cs2_signset)
        import cs2_signset
        ss = SIGN_SET if tp is None else SIGN_SET_T285
        if getattr(args, "signset_letter", None):   # a sign-set fix re-imports under a new mesh letter (lodge.py T173 rule)
            ss = replace(ss, letter=args.signset_letter)
        # an earlier build in this process left its (unlinked) sign-set object: drop it, so this one is named
        # exactly ss.mesh (the FBX model node the importer pairs the textures by)
        for o in [o for o in bpy.data.objects if o.name == ss.mesh or o.name.startswith(ss.mesh + ".")]:
            me = o.data
            bpy.data.objects.remove(o, do_unlink=True)
            if me is not None and me.users == 0:
                bpy.data.meshes.remove(me)
        parts, routed = cs2_signset.route(parts, ss)
        # the object prefab's CID: always the B staging's (SkiSignSetGate keeps its CID when its mesh is re-lettered)
        cid = cs2_signset.mint_cid(SIGN_SET) if args.export else (cs2_signset.staged_cid(SIGN_SET)
                                                                   or cs2_signset.PLACEHOLDER_CID)
        sobj = cs2_signset.build_sign_set(routed, ss, yaw_deg=0.0)
        signset = {"obj": sobj, "cid": cid, "faces": [o.name for o, _k in routed], "spec": ss,
                   "row": FD.sign_set_row(ss, cid, bounds=cs2_signset.bounds_game(sobj))}
        for o, _k in routed:
            me = o.data
            bpy.data.objects.remove(o, do_unlink=True)
            bpy.data.meshes.remove(me)
    if tp is not None:
        parts = tp_remat(parts, tp)
    keys = sorted({k for _o, k in parts})
    # 3-5 bevel, density, tags
    n_bev = K.bevel_parts(parts, prefixes=BEVEL)
    cs2_uv.set_density(parts, DENSITY if tp is None else TP_DENSITY)
    table = cs2_asset.tag_parts(parts)
    dspecs = K.detail_specs([(o, k) for o, k in parts if k in K.BLDG_MATERIALS])
    if tp is not None:                      # the family swatch already carries a key's rib relief (battens)
        dspecs = {n: d for n, d in dspecs.items() if getattr(d, "seam_axes", None) != "ribs"}
    # 6 materials: UVTile projection (band placeholder, M6) + kit retile
    K.strip_uv_layers(parts)
    proj = projection_specs(keys)
    cs2_bake.material_sources(proj, parts)
    K.retile([(o, k) for o, k in parts if k in K.BLDG_MATERIALS], proj)
    # 7 join + weld + table + shade
    bpy.ops.object.select_all(action="DESELECT")
    for o, _m in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = parts[0][0]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = name
    obj.data.name = name
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=WELD_M)
    bpy.ops.object.mode_set(mode="OBJECT")
    cs2_asset.store_part_table(obj, table)
    cs2_asset.shade_by_angle(obj, SHADE_ANGLE, weighted=True)
    # band UVs (authoring frame), band paint, contracts before orient
    band_px = None if tp is None else TP_BAND_PX_1024
    share = None if tp is None else tp_uvs(obj, table, keys, tp)
    rects = set_band_uvs(obj, table, A, keys=bkeys, px_1024=band_px)
    # per run (name, A, asset folder): two builds at once never share band PNGs
    band_dir = os.path.join(tempfile.gettempdir(), "welcome_sign",
                            f"{name}_{A}_{zlib.crc32(asset_dir.encode('utf-8')):08x}")
    band_paths, band_arrays, cov, band_rep = paint_band(A, args.header, band_dir, name, keys=bkeys, px_1024=band_px,
                                                        emblem=None if tp is None else tp["emblem"])
    band_check = check_band(band_arrays, cov, rects, A, band_top=0.125 if tp is None else TP_BAND_TOP)
    pre = contracts_authoring(obj, table, args)
    # 8 orient, G4 / S6, engine base G1 / G2
    cs2_asset.orient_for_net(obj)
    post = contracts_oriented(obj, table)
    ground = ground_prefixes(args)
    base0 = K.check_base_mode(obj, table, "engine", ground)
    n0 = K.assert_budget(obj, BUDGET, 0)
    area = K.area_report(obj)
    result = dict(name=name, asset_dir=asset_dir, tris={0: n0}, contracts=dict(pre, **post),
                  band=dict(band_rep, check=band_check, dir=band_dir,
                            rects={k: [round(x, 6) for x in r]
                                                              for k, r in rects.items() if k in bkeys},
                            png_sha1={m: _sha(p) for m, p in band_paths.items()}),
                  base={0: base0}, area=area, bevelled=n_bev, keys=keys, parts=len(table),
                  hashes={"LOD0_prebake": mesh_hash(obj)}, masts=args.masts,
                  lanterns=not args.no_lanterns, header=args.header)
    if fine:
        result["fine"] = True
        result["sub_objects"] = sub_objects_block(fine_rows() + ((signset["row"],) if signset else ()))
        result["sign_set"] = {"cid": signset["cid"], "faces": signset["faces"], "mesh": signset["spec"].mesh,
                              "obj": signset["obj"]}
    print(f"[sign] {name}: LOD0 {n0} tris, kept {area['kept_m2']} m2, predicted w=1 px/m "
          f"{area['predicted_ppm_w1']}, contracts {sorted(result['contracts'])}")
    os.makedirs(asset_dir, exist_ok=True)
    if args.blockout:
        _manifest(asset_dir, name, args, result, A, t0)
        print(f"PASS welcome_sign: {name} BLOCKOUT LOD0 {n0}, engine base {base0['verdict']}, "
              f"band {list(bkeys)}")
        return result, obj
    # 9 bake (reserved band, post hook)
    base_ppm = area["predicted_ppm_w1"].get(A) or 0.48 * A / math.sqrt(max(area["sum_w2a"], 1.0))
    if tp is None:
        sources, mat_info, band_index = bake_sources(keys, base_ppm, band_paths)
        hook = make_post(obj, band_paths, A, dspecs, keys=bkeys)
    else:                                   # texture pass: own layout first, then sources at the densities it gives
        reserved = [tuple(float(x) for x in rects[k]) for k in bkeys]
        plan = tp_pack_plan(obj, A, reserved, pack_margin(A), share)
        face_keys = [keys[int(i)] for i in cs2_bake._polygon_material_indices(obj.data)]
        key_ppm = {}
        for fk, d in zip(face_keys, plan["face_ppm"]):
            key_ppm[fk] = max(key_ppm.get(fk, 0.0), float(d))
        sources, mat_info, band_index = tp_bake_sources(keys, key_ppm, band_paths, tp)
        hook = make_post(obj, band_paths, A, dspecs, keys=bkeys, px_1024=band_px, tp=tp, table=table, mat_keys=keys)
    world = bpy.context.scene.world or bpy.data.worlds.new("World")
    bpy.context.scene.world = world
    world.light_settings.distance = 2.0
    emissive = not args.no_lanterns and not fine       # fine: the lanterns are vanilla rows
    saved_pack = cs2_uv._pack_layout
    if tp is not None:
        cs2_uv._pack_layout = tp_pack_layout(plan, share)
    try:
        brep = cs2_bake.bake_unique(obj, asset_dir, name, A, sources,
                                    reserved=[rects[k] for k in bkeys],
                                    margin_px=pack_margin(A),
                                    ao_samples=ao, post_compose=hook, emissive=emissive,
                                    src_uv=cs2_bake.TILE_LAYER)
    finally:
        cs2_uv._pack_layout = saved_pack
    if not hook.band_copied:
        raise RuntimeError("post hook did not run")
    if tp is not None:
        tp_finish_uvs(obj, plan, share, reserved)
        covered = A * A - int(brep["uncovered_texels"])
        result["texpass"] = {
            "version": tp["version"], "picks": args.texpass_picks, "standins": tp["standins"],
            "roof": [args.texpass_roof, tp["roof_key"]], "plank": args.texpass_plank, "heavy": args.texpass_heavy,
            "pack": dict(brep["pack"], covered_texels=covered, planned_fill_texels=int(plan["fill"] * A * A)),
            "share": {k: v for k, v in share.items() if k in ("pairs", "saved_m2", "parts", "uv_edits")},
            "weather": hook.weather, "key_ppm": {k: round(v, 1) for k, v in sorted(key_ppm.items())},
            "density": tp_density_table(obj, table, A, face_keys),
            "emblem_px": int(round((rects["emblem"][2] - rects["emblem"][0]) * A)),
            "emblem": tp["emblem"], "plank_srgb": [round(c, 4) for c in tp["plank_srgb"]],
            "slots_game_srgb": {str(k): list(tp_game_srgb(v)) for k, v in tp["slots"].items()}}
        result["slots"] = dict(tp["slots"])
        hook.density = K.shipped_density(obj, A)        # with the share copies on their originals
    result["bake"] = {k: brep[k] for k in ("A", "margin_px", "uncovered_texels", "seconds", "files", "ao")}
    result["bake"]["band_index"] = band_index
    if fine:                       # a map this build no longer writes (the old _Emissive) goes
        import lodge
        stale = lodge.remove_stale_maps(asset_dir, name, brep["files"])
        if stale:
            result["bake"]["stale_maps_removed"] = stale
    result["density"] = hook.density
    result["materials"] = mat_info
    result["tex"] = A
    result["hashes"]["LOD0"] = mesh_hash(obj)
    cs2_asset.export_fbx(obj, os.path.join(asset_dir, f"{name}.fbx"))
    # 10 LODs
    lods = []
    if args.lods:
        recipe_like = types.SimpleNamespace(budget=BUDGET, ground_prefixes=ground)
        (t1, t2), plan = K.plan_lod_targets(obj, table, recipe_like, delete_lists=(DELETE1, DELETE2),
                                            protect_prefixes=ground)
        lods, infos = K.lod_chain(obj, name, (t1, t2), (DELETE1, DELETE2), ground)
        result["lod_plan"], result["lod_info"] = plan, infos
        for lvl, lod in enumerate(lods, start=1):
            result["base"][lvl] = K.check_base_mode(lod, table, "engine", ground)
            result["tris"][lvl] = cs2_asset.tri_count(lod)
            if lvl == 2:
                K.assert_budget(lod, BUDGET, 2)
            result["hashes"][f"LOD{lvl}"] = mesh_hash(lod)
            cs2_asset.export_fbx(lod, os.path.join(asset_dir, f"{name}_LOD{lvl}.fbx"))
    cs2_asset.write_settings(asset_dir, name, supplied_lods=tuple(range(1, len(lods) + 1)))
    batches = 2 * (1 + len(lods))
    if batches > 16:
        raise RuntimeError(f"G5: {batches} batches > 16")
    result["batches"] = batches
    # 11 previews / review
    tint = {"RGB"[k - 1]: tuple(v) for k, v in (result.get("slots") or SLOTS).items()}
    W = K._world_coords(obj)
    size = tuple(float(v) for v in (W.max(0) - W.min(0)))
    if lods:
        import cs2_preview
        result["lod_switch_m"] = cs2_preview.lod_switch_table(
            size, [result["tris"][i] for i in sorted(result["tris"])], area=area["kept_m2"])
    if signset is not None:
        result["sign_set"].update(_export_sign_set(signset, args, name, result, size, area))
    if args.closeups is not None:
        for f in render_closeups(obj, table, asset_dir, name, os.path.abspath(args.closeups or PREVIEW_DIR), tint):
            print(f"[sign] closeup -> {f}")
    if args.preview is not None:
        import cs2_preview
        prev = args.preview or PREVIEW_DIR
        views = [("front", (0.0, -1.0, 0.25)), ("three_quarter", (1.0, -1.2, 0.45)),
                 ("three_quarter_left", (-1.0, -1.2, 0.45)), ("back", (0.3, 1.0, 0.5)),
                 ("game_high", (0.6, -1.0, 1.4)), ("emblem_45", (0.0, -1.0, 1.0))]
        modes = ("pbr", "dusk", "normals", "density") + (("lod",) if lods else ())
        files = cs2_preview.preview(obj, asset_dir, name, prev, modes=modes, views=views,
                                    lods=lods or None, tint=tint)
        if args.we_mock:
            sl, c = cov["header"] if "header" in cov else cov["emblem"]     # fine: the emblem's white
            ii, jj = np.argwhere(c >= 0.999)[len(np.argwhere(c >= 0.999)) // 2]
            _we_mock_object.cream_uv = ((sl[1].start + jj + 0.5) / A, (sl[0].start + ii + 0.5) / A)
            mock = _we_mock_object(obj, args.we_mock, A)
            files += cs2_preview.preview(mock, asset_dir, name, prev, modes=("pbr",),
                                         views=[("plank_we_mock", (0.0, -1.0, 0.15))], tint=tint)
            me = mock.data
            bpy.data.objects.remove(mock, do_unlink=True)
            bpy.data.meshes.remove(me)
        obj.data.materials.clear()
        result["previews"] = [os.path.relpath(f, REPO) for f in files]
    if args.review is not None:
        import cs2_review
        result["review_pack"] = cs2_review.write_pack(
            name, asset_dir, dict(enumerate([obj] + lods)), {},
            meta={"generator": "welcome_sign.py", "args": vars(args), "kind": "building",
                  "caps": {0: BUDGET.lod0_cap, 1: result["tris"].get(1), 2: BUDGET.lod2_cap},
                  "letter": "A", "tint": tint, "lot_cells": list(LOT)},
            out_dir=args.review or None,
            **({"manifest": {"sub_objects": result["sub_objects"]}} if fine else {}),
            **({"extra_meshes": {"SignSet": (signset["obj"], *result["sign_set"]["texture"])}}
               if signset is not None and result["sign_set"].get("texture") else {}))
    result["extent_game_m"] = {"x": round(size[0], 2), "y": round(size[2], 2), "z": round(size[1], 2)}
    for lod in lods:
        me = lod.data
        bpy.data.objects.remove(lod, do_unlink=True)
        bpy.data.meshes.remove(me)
    _manifest(asset_dir, name, args, result, A, t0)
    if not args.no_validate:
        obj.name, obj.data.name = name + "Src", name + "Src"
        findings = cs2_validate.validate_asset_folder(asset_dir, name, {
            "kind": "building", "lod0_cap": BUDGET.lod0_cap, "lod2_cap": BUDGET.lod2_cap,
            "hero": True, "expected_lods": tuple(range(1, len(lods) + 1)),
            "expected_submeshes": (), "max_texture": max(A, 1024), "base_mode": "engine",
            "lot_m": (8 * LOT[0], 8 * LOT[1])})
        errs = [f for f in findings if f[0] == "ERROR"]
        warns = [f for f in findings if f[0] == "WARN"]
        result["validate"] = {"errors": len(errs), "warnings": len(warns),
                              "warn": [f[1:] for f in warns][:12]}
        print(f"[sign] validate_asset_folder: {len(errs)} errors, {len(warns)} warnings")
        if emissive:
            w_, h_, _d, _c = cs2_validate.read_png_header(os.path.join(asset_dir, f"{name}_Emissive.png"))
            if (w_, h_) != (A, A):
                raise RuntimeError(f"_Emissive {w_}x{h_} != {A}")
    chain = [result["tris"][i] for i in sorted(result["tris"]) if i]
    print(f"[sign] asset folder: {asset_dir}")
    print(f"PASS welcome_sign: {name} LOD0 {n0}, chain {chain}, engine base {base0['verdict']}, "
          f"tex {A}, px/m med {(result.get('density') or {}).get('median_w1')}, masts {args.masts}")
    return result, obj


def _manifest(asset_dir, name, args, result, A, t0):
    data = {
        "generator": "welcome_sign.py", "spec": SPEC_TAG, "prefab": PREFAB, "args": vars(args),
        "kind": "building", "lot": list(LOT), "tris": result.get("tris"),
        "budget": vars(BUDGET), "parts": result.get("parts"), "materials_used": result.get("keys"),
        "materials": result.get("materials"), "tex": result.get("tex", A),
        "bake": result.get("bake"), "shipped_density": result.get("density"),
        "area_report": result.get("area"), "engine_base": result.get("base"),
        "contracts": result.get("contracts"), "band": result.get("band"),
        "lod_plan": result.get("lod_plan"), "lod_info": result.get("lod_info"),
        "lod_switch_m": result.get("lod_switch_m"), "batches_per_mesh_group": result.get("batches"),
        "extent_game_m": result.get("extent_game_m"), "mesh_hash": result.get("hashes"),
        "slots_variation_set": {str(k): list(v) for k, v in (result.get("slots") or SLOTS).items()},
        "emissive": ({"purpose": "BuildingActive 72", "intensity": 0.6}
                     if not args.no_lanterns and not result.get("fine") else None),
        "constants": {"PORTAL_X": PORTAL_X, "PIER_Y": PIER_Y, "PLANK": [PLANK_W, PLANK_H, PLANK_T],
                      "PLANK_Z": list(PLANK_Z), "HEADER": [2 * HEADER_Y, HEADER_BEAM[1] - HEADER_BEAM[0]],
                      "GABLE": [GABLE_HALF, GABLE_PITCH, round(GABLE_APEX, 4)],
                      "EMBLEM": [EMBLEM_D, round(EMBLEM_Z, 4), EMBLEM_FACE_X],
                      "RAKE_X": [RAKE_BACK_X, RAKE_FRONT_X], "BARGE_T": BARGE_T,
                      "MASTS": [list(m) for m in MASTS[args.masts]], "FLAG": list(FLAG)},
        "we": we_block(),
        "review_pack": result.get("review_pack"), "previews": result.get("previews"),
        "total_seconds": round(time.perf_counter() - t0, 1),
    }
    if result.get("texpass"):      # texture pass: the key exists only on a pass build
        data["texpass"] = result.get("texpass")
    if result.get("fine"):         # fine-detail step 3d: keys only on the fine build (--no-fine unchanged)
        data["sub_objects"] = result.get("sub_objects")
        ss = {k: v for k, v in (result.get("sign_set") or {}).items() if k not in ("obj", "texture")}
        data["fine_detail"] = {"fine_detail": True, "x_convention": FD.X_CONVENTION, "sign_set": ss or None,
                               "rows": (result.get("sub_objects") or {}).get("kinds"),
                               "header": {"split_y": GATE_SPLIT_Y, "band_keys": list(FINE_KEYS),
                                          "was": "vector Bfont at 186 px/m in the host band"},
                               "masts_segs": MAST_SEGS_FINE,
                               "placeholders": ["masts + flags (FlagPole01 / 02: Editor harvest, H5)"]}
    cs2_validate.write_manifest(asset_dir, name, data)


def sub_objects_block(rows):
    """The manifest's sub_objects block for SkiResortGate (lodge.sub_objects_block's shape and checks:
    verified GUIDs, kit / sign-set CIDs) + the fine-detail x convention and row kinds."""
    import types
    import lodge
    rec = types.SimpleNamespace(key="sign", prefab=PREFAB, sub_objects=tuple(rows))
    block = lodge.sub_objects_block(rec)
    block["notes"] = SUB_OBJECT_NOTE
    block["x_convention"] = FD.X_CONVENTION
    block["kinds"] = {"vanilla": sum(1 for o in block["objects"] if o.get("kind") != "mod"),
                      "mod": sum(1 for o in block["objects"] if o.get("kind") == "mod")}
    return block


def _export_sign_set(signset, args, name, result, size, area):
    """Export the gate's sign set (cs2_signset: SkiSignSetGateB, a sharer of the B sheet; under the texture pass
    SkiSignSetGateD, the owner of its own sheet copy, T285) once the LOD chain exists: its cull targets the sign's LOD2
    switch (design C.4). Returns the numbers merged into result["sign_set"] (+ "texture" for the pack)."""
    import cs2_preview
    import cs2_signset
    sw = (result.get("lod_switch_m") or {}).get("switch") or {}
    target = sw.get(2) or sw.get("2") or (max(sw.values()) if sw else None) or \
        cs2_preview.lod_switch_table(size, [result["tris"][0]], area=area["kept_m2"])["cull"]
    letter_dir = os.path.abspath(args.signset_out) if args.signset_out else \
        cs2_signset.letter_dir_for(signset["spec"], args.export, args.out)
    host = {"name": name, "recipe": "welcome_sign", "prefab": PREFAB,
            "lot_half_game": [4.0 * LOT[0], 4.0 * LOT[1]], "switch_lod2_m": round(float(target), 2),
            "host_tris": result["tris"]}
    rep = cs2_signset.export_sign_set(signset["obj"], signset["spec"], letter_dir, host=host, cid=signset["cid"],
                                      mint=bool(args.export))
    owner_dir = os.path.join(os.path.dirname(letter_dir), cs2_signset.SHEET_LETTER, cs2_signset.SHEET_OWNER)
    if not os.path.isdir(owner_dir):
        owner_dir = cs2_signset.owner_dir_shipped()
    if rep["owner"]:
        owner_dir = None                    # T285: its own sheet PNGs are in its folder
    val = cs2_signset.validate_sign_set(rep["asset_dir"], rep["name"], owner_dir)
    print(f"[sign] sign set {rep['name']}: {rep['tris']} tris, cull m_Bias {rep['cull']['m_Bias']} (target "
          f"{rep['cull']['target_m']} m), bounds {rep['bounds_game']}, validate {len(val['errors'])} errors / "
          f"{len(val['warnings'])} warnings -> {rep['asset_dir']}")
    if val["errors"]:
        raise RuntimeError(f"sign set {rep['name']}: validator errors {val['errors'][:4]}")
    return {"asset_dir": os.path.relpath(rep["asset_dir"], REPO).replace("\\", "/")
            if rep["asset_dir"].startswith(REPO) else rep["asset_dir"],
            "tris": rep["tris"], "cull": rep["cull"], "bounds_game": rep["bounds_game"],
            "row": {k: (list(v) if isinstance(v, tuple) else v) for k, v in rep["row"].items()},
            "owner": rep["owner"], "validate": val,
            "staged": [os.path.relpath(p, REPO).replace("\\", "/") for p in rep["staged"]],
            "texture": (cs2_signset.SHEET_OWNER, owner_dir)}


def main():
    args = parse_args()
    run(args)


if __name__ == "__main__":
    try:
        main()
    except Exception:  # noqa: BLE001 - unambiguous exit status for the harness
        traceback.print_exc()
        sys.exit(1)
