"""
cs2_tilesheet.py - the TILED texture route for procedural buildings.

T16 texture-parity probe (2026-10-16, docs/research/art/texture-parity-2026-10-16.md) and its ROLLOUT to the eight
lodge.py buildings (2026-10-16, docs/research/art/texture-parity-rollout-2026-10-16.md).

WHY
---
Every building ships ONE unique-UV atlas (cs2_bake.bake_unique): 1,741 m2 of ski school on a 2048^2 map is 20 px/m, and
a 6.5 cm brick course is smaller than one texel. Vanilla gets 300-500 px/m on buildings of the same size from ONE main
surface whose UVs OVERLAP onto a 4096^2 sheet of tileable material swatches + trims. Measured:
- EU_CommercialHotel01_L1_3x2: 2,017 m2, 4096^2, p50 518 px/m, summed UV area 37.2
- ElementarySchool01: 99 px/m, UV sum 15.3
- the EU house is the small-building exception: 346 px/m from a unique 4096^2 on 153 m2

Mod textures import non-VT (full residency), so the vanilla house's "unique 4096^2 per building" route would cost 12 x
4096^2 for the school. The overlapped-sheet route costs one shared sheet for the whole family.

LAYOUTS (LAYOUTS[name], `grid` cells per side, a swatch spans 1 or 2 cells):
- "probe": the T16 probe: 4 x 4 swatches of A/4 (14 kit materials, palette, labels).
- "rollout": the family sheet for all eight buildings: an 8 x 8 grid of A/8 cells. It holds 8 HERO materials (the big
  walls and roofs) on 2 x 2 cells (A/4 swatches, ~300-400 px/m at 4096), 14 more materials and 15 WEATHERED variants
  ("<key>~w") on single cells (A/8, ~150-310 px/m), one palette cell (8 x 8 flat colors) and a 2 x 1 label region split
  into fixed per-building rects (LABEL_ALLOC).
- `alias` maps a key onto another key's swatch (lux_slate = slate: same CC0 set, tile and tint).
- `palette_extra` draws a set material as a flat cell (plaster: 5 m2 in total).
- `repeat` (per key, default 1): the swatch holds r x r copies of the material tile, so a face is cut every r tiles (r^2
  fewer pieces) at 1/r the px/m.

WHAT (behind Recipe.tiled / lodge.py --tiled, nothing else calls this module):
- sheet_layout(A, layout="rollout", repeats=None) -> layout dict (rects only, no pixels)
- build_sheet(out_dir, name, A, layout, repeats, cache_dir) -> layout + maps (linear arrays). It builds swatches from
  the CC0 sets (prefilter_set box-filtered to the swatch content, tint = lin(target) / set mean, recolor slots
  luminance-normalized, DetailSpec "ribs" baked into the normal). It also builds a weathered variant per "<key>~w" entry
  (weather_overlay: rule-free tile content + a periodic overlay, so clean and weathered pieces of one wall continue the
  same boards / courses). Smoothness comes from the measured vanilla table (SMOOTH_TARGET).
- write_sheet(layout, emissive=True, labels=()) -> files. It pastes the per-building label rects
  (<sheet>.aux/labels/*.npz, lodge._tiled_lod0). It writes <name>_{BaseColor,Normal,MaskMap,ControlMask,Emissive}.png
  (BaseColor sRGB alpha 1, Normal OpenGL, MaskMap R metal / A smoothness, ControlMask R/G/B slots, A 0).

tile_mesh(obj, uvtile, keys, layout, ..., weather=None) -> report replaces obj.data by a re-meshed copy:
- Every face of a tiled key is CLIPPED at the integer lines of its UVTile coordinates (world meters / tile), so each
  piece maps inside ONE swatch's content square (main textures import with Clamp wrap: no repeat).
- T-junctions are closed by inserting every split point into every polygon that shares the original edge.
- With `weather` (TileWeather), faces are also cut at the band lines of the weathering rules, and each piece picks the
  clean or the "~w" swatch by RULE (weather_rules). The code adds cheap opaque "decal strips" (sill drips,
  door-threshold scuffs) as separate quads 12 mm proud, mapped tile-continuously onto the "~w" swatch of the host.
- Flat keys map into their palette cell. Label parts map into the label rect of the building.
- The result has one UV layer "UVUnique", material slots cleared, face attributes copied, plus `cs2ts_mat` (material
  index) and `cs2ts_w` (0 clean, 1 weathered piece, 2 strip).
- T70 (--trim v1): STRIP faces (layout["strip"] keys, or `strip_prefixes` parts on a tiled key) are never cut. Each
  board maps its WHOLE length along u into the swatch width and across into a band (_strip_frames), so the tris equal
  the flat build's. `cs2ts_strip` = 1.

face_ppm / mask_stats / check_uv_cells / weather_stats / strip_stats: measurement.

Why no ALPHA decal strips: any BaseColor texel alpha <= 128 under a main-mesh UV triangle flips the WHOLE main surface
to DefaultCutout (AlphaDetectPostProcessor.cs:112-160, SurfacePostProcessor.cs:144-160, art-pipeline-v2.md row
"BaseColor A"). There is no cutout sub-mesh suffix. The strips are opaque quads that carry the wall / floor material
itself with the stain on it.

Smoothness (MaskMap A) is authored from MEASURED vanilla values (bl_smooth.py, texture-parity section 3): pitched roofs
0.25-0.35, walls 0.26-0.41, trims 0.22-0.44. Metal only on metal roofs (Barn01: metal 1.0 at 0.35) and bare galvanized
steel.
"""

import hashlib
import json
import math
import os
import sys
from dataclasses import dataclass, field

import bpy
import bmesh
import numpy as np

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)
import cs2_asset     # noqa: E402
import cs2_bake      # noqa: E402
import cs2_bldg as K  # noqa: E402
import cs2_compose   # noqa: E402
import cs2_uv        # noqa: E402

LUMA = np.array((0.2126, 0.7152, 0.0722))
SHEET_A = 4096
SWATCH = 1024
PAD = 32
W_SUFFIX = "~w"
F_SUFFIX = "~f"
# thin details drawn flat (their material's mean color) on every tiled building
FLAT_DETAIL_PREFIXES = ("gutter_", "downspout_", "snowguard_", "ridge_")
SHEET_VERSION = "rollout-1"

# ---- T70 `--trim v1` (2026-10-18, docs/research/art/trim-swatch-plan-2026-10-18.md) -----------------
# Roof-edge trims (rake / fascia / deck fascia) stop drawing a flat palette color. They sample a grain swatch
# STRIP-MAPPED along each board (u = the member's long axis over the swatch width, v = across inside a band). There are
# no tile cuts, so the LOD0 tris equal the flat build's. The ridge cap keeps its key (galv) and is strip-mapped onto its
# own swatch. Everything here is inert unless sheet_layout(trim=True) / tile_mesh(strip_prefixes=...) /
# register_trim_materials() are called: flag off is byte-identical.
STRIP_CELL = "trim_grain"                       # the sheet entry (cell (5, 7), was lux_paver~w)
STRIP_KEYS = {"trim_grain": 0, "trim_grain_w": 1}   # material key -> v-band of STRIP_CELL (bottom-up)
STRIP_PREFIXES_OWN = ("ridge_",)                # strip-mapped on their own key's swatch (galv)
TRIM_V1_PREFIXES = ("rake_", "fascia_", "deckfascia_")
TRIM_V1_REMAP = {"trim": "trim_grain", "lux_trim": "trim_grain", "trim_white": "trim_grain_w"}
TRIM_V1_RETIRE = ("lux_paver~w",)               # proven unsampled (plan 1.3). L5 pinned to weather level 4
TRIM_V1_CELL = (5, 7, 1)
TRIM_SHEET_VERSION = "+trim1"
STRIP_PPM = 400.0                               # across the board at A = 4096 (scales with the sheet)
STRIP_MIN_ALONG = 8.0                           # along-grain px/m floor at 4096: longer members (> 60 m) are cut
STRIP_SEG_M = None                              # optional along-member segment cut (m). None = no cuts
# MaskMap A of the two bands (texture-parity section 3: flat trim 0.35, siding_paint 0.38). They are kept out of
# SMOOTH_TARGET so the flag-off layout hash never sees them
TRIM_SMOOTH = {"trim_grain": 0.36, "trim_grain_w": 0.40}
TRIM_WHITE_SRGB = (0.85, 0.85, 0.85)            # band 1 = today's trim_white mean

# ---- the probe layout (T16): swatch slot (col, row) in units of A/4, rows bottom-up --------
SWATCHES = {
    "timber_lap": (0, 0), "timber_vboard": (1, 0), "siding_paint": (2, 0), "timber_shake": (3, 0),
    "deck": (0, 1), "timber_heavy": (1, 1), "stone_rubble": (2, 1), "rock": (3, 1),
    "slate": (0, 2), "plaster": (1, 2), "concrete": (2, 2), "galv": (3, 2),
    "metal_roof": (0, 3), "metal_roof_s1": (1, 3),
}
PALETTE_SLOT = (2, 3)
LABEL_SLOT = (3, 3)
PALETTE_GRID = 4

LAYOUTS = {
    "probe": {
        "grid": 4,
        "tiles": {k: (c, r, 1) for k, (c, r) in SWATCHES.items()},
        "palette": (PALETTE_SLOT[0], PALETTE_SLOT[1], 1), "palette_grid": 4,
        "labels": (LABEL_SLOT[0], LABEL_SLOT[1], 1, 1),
        "alias": {}, "palette_extra": (),
    },
    # rollout (2026-10-16): areas from the blockout census of the eight buildings (rollout doc section 2). Heroes = the
    # walls and roofs that dominate the close views
    "rollout": {
        "grid": 8,
        "tiles": {
            # heroes, 2 x 2 cells (A/4 swatch: 960 px content at 4096)
            "timber_lap": (0, 0, 2), "siding_paint": (2, 0, 2), "stone_rubble": (4, 0, 2),
            "lux_stone_tan": (6, 0, 2),
            "lux_siding_walnut": (0, 2, 2), "slate": (2, 2, 2), "metal_roof": (4, 2, 2),
            "concrete": (6, 2, 2),
            # single cells (A/8 swatch: 480 px content at 4096)
            "deck": (0, 4, 1), "galv": (1, 4, 1), "timber_shake": (2, 4, 1), "timber_heavy": (3, 4, 1),
            "timber_vboard": (4, 4, 1), "metal_roof_s1": (5, 4, 1), "lux_paver": (6, 4, 1),
            "lux_glulam": (7, 4, 1),
            "lux_siding_red": (0, 5, 1), "lux_rock": (1, 5, 1), "lux_balrail": (2, 5, 1),
            "lux_drive": (3, 5, 1), "lux_vboard_red": (4, 5, 1), "lux_tg": (5, 5, 1),
            # weathered variants (single cells)
            "timber_lap~w": (0, 6, 1), "siding_paint~w": (1, 6, 1), "stone_rubble~w": (2, 6, 1),
            "lux_stone_tan~w": (3, 6, 1), "lux_siding_walnut~w": (4, 6, 1), "slate~w": (5, 6, 1),
            "metal_roof~w": (6, 6, 1), "concrete~w": (7, 6, 1),
            "deck~w": (0, 7, 1), "timber_shake~w": (1, 7, 1), "timber_heavy~w": (2, 7, 1),
            "timber_vboard~w": (3, 7, 1), "metal_roof_s1~w": (4, 7, 1), "lux_paver~w": (5, 7, 1),
            "lux_siding_red~w": (6, 7, 1),
        },
        "palette": (7, 7, 1), "palette_grid": 8,
        "labels": (6, 5, 2, 1),
        "alias": {"lux_slate": "slate"},
        "palette_extra": ("plaster",),
    },
}

# Per-building label rects inside the rollout label region (px at A = 4096, scaled with A): (x, y, w, h) from the region
# origin. Each rect is sized by the label area of its host and by shape. Label area census: L5 26.1 m2, P2 8.7, L3 5.6,
# P1 2.6, school 2.5, L1 2.4, L4 1.4, L2 none after its sign set. The 3.3 m tower emblem of the school needs height: a
# 128-high rect held it to 34 px/m, 256 gives ~70
LABEL_ALLOC = {
    "L5": (0, 0, 512, 512), "P2": (512, 0, 256, 256), "L3": (768, 0, 256, 128),
    "school": (768, 128, 256, 256), "P1": (512, 256, 256, 128), "L1": (512, 384, 256, 128),
    "L4": (768, 384, 128, 128), "L2": (896, 384, 128, 128),
}

# Flat-color tiles (BldgMat.set None) that still tile with a procedural detail normal
FLAT_TILE_M = {"metal_roof": 3.0, "metal_roof_s1": 3.0}

# MaskMap A targets, measured on vanilla (texture-parity-2026-10-16.md section 3). The values are area-weighted means of
# EU / NA ResidentialLow01, EU_CommercialLow01, EU_CommercialHotel01, ElementarySchool01, Barn01. A CC0 roughness map
# keeps its variation at SMOOTH_GAIN around the target mean.
SMOOTH_TARGET = {
    "timber_lap": 0.35, "timber_vboard": 0.35, "siding_paint": 0.38, "timber_shake": 0.30,
    "deck": 0.30, "timber_heavy": 0.30, "stone_rubble": 0.25, "rock": 0.25,
    "slate": 0.30, "plaster": 0.30, "concrete": 0.38, "galv": 0.40,
    "metal_roof": 0.33, "metal_roof_s1": 0.33,
    # palette (flat): vanilla "other" (trims, frames) 0.22-0.44. glass_dark: hotel dark wall band 0.69 (glass reads by
    # the _Win sub-mesh, these are opaque dark panels)
    "trim": 0.35, "trim_white": 0.35, "accent": 0.30, "glass_dark": 0.70, "label": 0.30,
    "lamp": 0.45, "ski_black": 0.45, "ski_blue": 0.45, "ski_red": 0.45, "rubber": 0.15,
    "safety_yellow": 0.35, "fire_red": 0.40, "lamp_red": 0.45,
    # rollout: the swanky (L4 / L5) keys on the same vanilla classes (walls 0.26-0.41, pitched roofs 0.25-0.35, trims
    # 0.22-0.44). Water / pool tile keep their glaze, lower than before
    "lux_siding_red": 0.35, "lux_siding_walnut": 0.35, "lux_vboard_red": 0.35, "lux_tg": 0.35,
    "lux_balrail": 0.35, "lux_stone_tan": 0.25, "lux_glulam": 0.33, "lux_rock": 0.25,
    "lux_slate": 0.30, "lux_paver": 0.25, "lux_drive": 0.30, "lux_trim": 0.35,
    "lux_water": 0.85, "lux_pooltile": 0.50, "lux_ember": 0.30, "lux_hedge": 0.10,
}
SMOOTH_TARGET.update({"trim_w": 0.30, "trim_paint": 0.35, "trim_paint_w": 0.30})
# flat keys registered after the rollout (window kit v2, 2026-10-17): appended to the palette
# after every rollout key, so the rollout keys keep their cells (and the v1 builds their UVs)
PALETTE_APPENDED = ("trim_w", "trim_paint", "trim_paint_w")
SMOOTH_GAIN = 0.5
# Metal (MaskMap R) only where vanilla has it: Barn01's metal roof is metal 1.0 / smooth 0.35 (texture-parity section
# 3). Bare galvanized steel stays 1.0 (BldgMat). Every other key 0.
METAL_OVERRIDE = {}
METAL_ROLLOUT = {"metal_roof": 1.0, "metal_roof_s1": 1.0}
LABEL_PPM = 160.0           # label rects in the label swatch (building signs ~300 px/m moved to sign sets)

# Weathering class per key (weather_overlay). Keys absent here never get a "~w" swatch
W_CLASS = {
    "stone_rubble": "stone", "lux_stone_tan": "stone",
    "timber_lap": "timber", "timber_shake": "timber", "timber_heavy": "timber",
    "timber_vboard": "timber", "lux_siding_walnut": "timber", "lux_siding_red": "timber",
    "deck": "deck", "siding_paint": "paint", "metal_roof": "metal_roof",
    "metal_roof_s1": "metal_roof", "slate": "slate", "concrete": "concrete", "lux_paver": "paver",
}


def _lin(c):
    return np.asarray(K.srgb_to_linear(K._rgb3(c)), np.float64)


def _load(path):
    return K._load_raw(path)                    # (h, w, 4) float64 bottom-up, raw values


def ensure_materials():
    """The swanky keys (lux_*) live in recipes/l5_swanky_bottom.py and are registered by its builders. The family sheet
    needs them whatever building is being built."""
    from recipes import l5_swanky_bottom as _l5
    _l5.register_materials()


def base_key(skey):
    if skey.endswith("~m"):                         # T275 MOSS_CELL (texpass v1 layout only)
        return skey[:-2]
    return skey[:-len(W_SUFFIX)] if skey.endswith(W_SUFFIX) else skey


def swatch_px(key, A=SHEET_A, swatch=SWATCH, pad=PAD):
    """(x0, y0, C) of a PROBE-layout swatch: content origin (texels, bottom-up) and size."""
    col, row = SWATCHES[key]
    return col * swatch + pad, row * swatch + pad, swatch - 2 * pad


def tile_m_of(key):
    m = K.BLDG_MATERIALS[base_key(key)]
    if m.set:
        return K.square_tile_m(m)
    return _bt(FLAT_TILE_M, base_key(key))


def tiled_keys():
    return tuple(sorted(SWATCHES))


def smooth_of(key):
    f = texpass_flat(key)
    if "smooth" in f:
        return float(f["smooth"])
    k = base_key(key)
    k = V2_BASE.get(k, k)
    if k in TRIM_SMOOTH:
        return float(TRIM_SMOOTH[k])
    m = K.BLDG_MATERIALS[k]
    return float(SMOOTH_TARGET.get(k, m.smooth if m.smooth is not None else 0.4))


def metal_of(key, layout_name="rollout"):
    f = texpass_flat(key)
    if "metal" in f:
        return float(f["metal"])
    k = base_key(key)
    k = V2_BASE.get(k, k)
    if layout_name == "rollout" and k in METAL_ROLLOUT:
        return METAL_ROLLOUT[k]
    return float(METAL_OVERRIDE.get(k, K.BLDG_MATERIALS[k].metal))


# ---- T70 trim v1 helpers -----------------------------------------------------------------------------

def register_trim_materials():
    """The two strip keys, registered ONLY under --trim v1 (both carry a set, so they never join the palette list). The far
    set (LOD1 / LOD2 bake) draws them as WoodSiding009, BOX-projected like the flat trim it replaces. The reason:
    "along" gave L5's near-degenerate trim slivers their own zero-area UVTile islands, and the far pack raised (R2
    2026-10-18). trim_grain = slot-1 recolor (band 0), trim_grain_w = fixed warm white (band 1, the school)."""
    K.BLDG_MATERIALS.setdefault("trim_grain", K.BldgMat(
        "WoodSiding009", (2.4, 1.2), None, smooth=TRIM_SMOOTH["trim_grain"], slot=1, recolor=True,
        density_w=0.5, proj="box"))
    K.BLDG_MATERIALS.setdefault("trim_grain_w", K.BldgMat(
        "WoodSiding009", (2.4, 1.2), TRIM_WHITE_SRGB, smooth=TRIM_SMOOTH["trim_grain_w"],
        density_w=0.5, proj="box"))
    for k in STRIP_KEYS:
        K.WEATHER_ROLES_EXTRA.setdefault(k, "paint")


def trim_remap(parts, remap=None):
    """(parts, {part name: [old key, new key]}): rake_ / fascia_ / deckfascia_ parts on trim / lux_trim /
    trim_white take the strip keys (TRIM_V1_REMAP, or `remap`: slots_v2_trim_remap under --slots v2). The ONE
    choke point of the trim look: recipe-local trims never read RoofSpec.trim, so the kit default is not where
    this lives."""
    remap = TRIM_V1_REMAP if remap is None else remap
    out, moved = [], {}
    for o, k in parts:
        nk = remap.get(k) if o.name.startswith(TRIM_V1_PREFIXES) else None
        if nk:
            moved[o.name] = [k, nk]
            out.append((o, nk))
        else:
            out.append((o, k))
    return out, moved


# ---- T89 `--slots v2` + T85 `--glass gls` (2026-10-19, docs/research/field/2026-10-19/fix-T85-T89.md) ------------
# Three recolor slots on every building: R = the paint color (as today), G = trim boards / wood trim, B = window
# casings. Today's G (accent) and B (metal_roof) leave the recolor. They become FIXED keys that bake today's default
# color. The game reads a VariationSet color as sRGB and multiplies its LINEAR value (BatchDataSystem.cs:716-718
# 1.6.0f1: meshColor.m_ColorSet.m_Channel0.linear). So a fixed key = lin(RECOLOR_ALBEDO) x lin(old color), and a default
# that reproduces a linear target t is srgb(t / lin(RECOLOR_ALBEDO)) (slot_default_for). Everything here is inert unless
# sheet_layout / build_sheet get slots=True / glass=True, or register_slot_materials / register_glass_materials run.
# Flag off is byte-identical.
SLOTS_V2_STRIP = {"trim_grain": 0, "trim_grain_s2": 1}     # band 1 = band 0's grain, ControlMask G (slot 2)
SLOTS_V2_RETIRE = {"lux_stone_tan~w": (3, 6, 1), "lux_siding_red~w": (6, 7, 1)}   # 0 m2 sampled on all eight X builds
SLOTS_V2_TILES = {"metal_roof_dk": (3, 6, 1), "metal_roof_dk~w": (6, 7, 1)}
SLOTS_V2_RENAME_ALL = {"lux_glulam": "lux_glulam_s2", "lux_balrail": "lux_balrail_s2",   # same cells, slot-2 swatches
                       "metal_roof": "metal_roof_lt"}                                         # same hero cell, fixed light
# a v2 key reads the measured tables (smoothness, metal, flat tile, weathering class) of the key it derives from, so
# no module table is ever mutated (a v2 layout built in a process leaves the flag-off hash unchanged)
V2_BASE = {"lux_glulam_s2": "lux_glulam", "lux_balrail_s2": "lux_balrail", "metal_roof_lt": "metal_roof",
           "metal_roof_dk": "metal_roof", "trim_grain_s2": "trim_grain"}
FRAME_KEY = "frame"                                 # slot-3 casing paint (flat): reveal_ / head_ / jamb_ / sill_
FRAME_PREFIXES = ("reveal_", "head_", "jamb_", "sill_")
METAL_ROOF_LIGHT = (0.69, 0.69, 0.675)              # the old slot-3 default of L1 / L2 (prefab ColorProperties)
METAL_ROOF_DARK = (0.25, 0.25, 0.26)                # L4 / L5 (school was 0.225 0.21 0.20: within 0.03)
ACCENT_FIXED = {"accent_orange": (0.85, 0.25, 0.10), "accent_red": (0.55, 0.10, 0.08),
                "accent_green": (0.10, 0.30, 0.18)}  # the old slot-2 defaults (school / P1 / L1, L2 / L3, L5)
GLASS_KEYS = {                                      # backing plates behind the clear `_Gls` panes (sRGB albedo, emissive)
    "interior_lit": ((0.30, 0.24, 0.18), (0.85, 0.62, 0.36)),
    "interior_dim": ((0.22, 0.18, 0.14), (0.45, 0.32, 0.18)),
    "interior_dark": ((0.10, 0.09, 0.085), None),
}
PALETTE_APPENDED_V2 = (FRAME_KEY,) + tuple(ACCENT_FIXED) + ("metal_roof_dk~f",)   # renamed keys' "~f" keep their cell
PALETTE_APPENDED_GLASS = tuple(GLASS_KEYS)
SLOTS_V2_VERSION = "+slots2"
GLASS_VERSION = "+gls1"

# ---- texture pass v1 (2026-10-29, docs/PIPELINE.md "Texture pass": the L2 hut pilot) ------------------------------
# Three family swatches move to CC0 photogrammetry scans (Poly Haven; provenance in assets/texture-sources.json). Each
# keeps its key's cut grid (square tile x repeat == the old square tile, a power-of-two scale, so the tile UVs come out
# bit-identical), so no building's LOD0 tris move: only sheet and far-set pixels change. A key that drew its set's
# native color keeps the pre-pass swatch mean (target_srgb, measured on the rollout sheet), so the palette holds.
# Inert unless register_texpass("v1") runs (lodge.py --texpass v1): flag off is byte-identical.
TEXPASS_VERSION = "+tex1"
TEXPASS = {
    "v1": {
        # 1.57 m scan at 2.4 m (x 1.53): 17 cm rough-sawn lapped boards (WoodSiding009 drew painted 15 cm boards, tinted).
        # The scan holds 14 boards (11.2 cm), not 7: the pilot's tile 1.2 x repeat 2 drew 8.6 cm boards, under the range
        # below (its gate measured the 2-board harmonic of the luminance autocorrelation: alternate boards differ in tone).
        # Tile 2.4 x 1 is the key's old period, so the cut grid and the far-set units are the flag-off ones.
        # normal_gain 1.6: the scan's seams read flatter than the old set's. Its mean slope is -3.8 deg along v raw (-7.3
        # at gain 1.6, P13): the butt steps are too shallow to close the course. A tilt of the bake plane is likely but
        # unproven (u is 0.0); the de-tilted swatch's lean is (0, +1.8) (it was +8.7), a mean slope of +1.3 deg. The
        # key leans it further, to (0, +4.14) = a mean slope of -1.7 deg (P13 limit 2.0; 0.3 left for the 8-bit
        # rounding and a later control), ON PURPOSE: the shipped WoodSiding009 swatch has a mean slope of -2.86 deg,
        # and the sun shades a wall about 1 % per degree, so the de-tilted wall rendered 3.3-4.7 % darker than shipped
        # at 7-68 m. A -1.9 lean recovered about three quarters of that (-0.9 to -1.4 % at 20-68 m) on the same mesh,
        # cameras and albedo; -1.7 gives up about 0.2 % of it. The one exception to the de-tilted rule (the
        # normal_lean note below): it keeps part of the shipped look's tilt, so the family's biggest wall does not
        # darken under the pass
        # row_shuffle 14: every board row of the tile takes its own u offset (wrap), so the scan's butt joints and
        # knots stop lining up in columns every 2.4 m (L1's gable is 17 x 6 tiles); contrast 0.6: the two-tone
        # boards and knots repeat as a pattern at 20-45 m (luminance CoV 0.284 -> 0.170, shipped 0.123); row_level 1.0:
        # the scan's darker / redder board rows recur every 2.4 m up a 15 m gable (row-level CoV on a wall at 20 m
        # 0.053, shipped 0.029); each row scaled to the tile mean: 0.026, the boards and their grain stay
        "timber_lap": {"set": "PHWeatheredPlankSiding", "tile_m": (2.4, 2.4), "contrast": 0.6, "row_shuffle": 14,
                       "row_level": 1.0, "normal_gain": 1.6, "normal_lean": (0.0, 4.14)},
        # 1.5 m scan at 1.6 m (x 1.07): 20 x 14.5 cm slates (RoofingTiles003 drew 40 cm slates with scratch streaks).
        # Its normal map carries a bake tilt: mean slope (+7.1, +6.4) deg raw where a relief that tiles has 0 (no
        # course explains a u tilt, and its faces rise up the slope where a lapped course's fall; the butts face down-
        # slope, so it is not laid upside down). At gain 1.3 it leaned (-9.0, -7.2) and the shaded roof slope rendered
        # 23 % darker than flag-off. De-tilted (normal_lean (0, +0.5)) the roof slopes that face away from the sun read
        # 15 % darker than the shipped slate at 45 / 68 m: the shipped scan kept a +10.6 deg kick toward the ridge (real
        # butts, lauze-deep). normal_lean (0, +10) puts the kick back (TEXPASS_ROOF_KICK_MAX_DEG, P13; v runs up the
        # slope on every slate roof top: tests/test_roof_uvv.py). The scan's moss and tone
        # patches (0.3-0.8 m) repeat every 1.6 m and read as a mottle on L3's 936 m2 of roof from the lift: chroma 0.5
        # halves the moss green, flatten_m 0.25 divides out the patches above the slate size (low-frequency CoV 0.064 ->
        # 0.026; slate-to-slate tone and the course seams stay; without it the 1.6 m repeat returns as eave-parallel bands)
        "slate": {"set": "PHGrayRoofTiles02", "tile_m": (1.6, 1.6), "repeat": 2,
                  "target_srgb": (0.214, 0.224, 0.215), "chroma": 0.5, "flatten_m": 0.25, "normal_gain": 1.3,
                  "normal_lean": (0.0, 10.0)},
        # 1.8 m scan at 1.54 m (x 0.86): 12 cm weathered deck boards; the recipes' repeat 2 stays. On L3's 15 m deck
        # the scan repeated as a grid: its ~0.5 m water stains (flatten_m 0.15: low-frequency CoV 0.089 -> 0.012, was
        # 0.021) and its rust specks (chroma 0.25, contrast 0.6: luminance CoV 0.287 -> 0.172, was 0.151); normal_gain
        # 1.6 keeps the board seams legible once the albedo is calm. flatten_m 0.08 (was 0.15): the scan's 5-15 cm
        # stains passed the 0.15 m sigma and read as a regular mottle on L4's 511 m2 terrace at 14 m (off-seam blotch
        # CoV 0.029 flag-off, 0.048 at 0.15, 0.028 at 0.08; the board seam profile holds, 0.088 -> 0.087). row_shuffle
        # 13: the knot and stain clusters that span several boards lined up into diagonal rows on a large deck (L3's
        # terrace from 8-14 m); each board row takes its own u offset, the cuts land on the board seams (no new
        # in-board break) and the stain correlation across boards halves (0.056 -> 0.025). Both: blotch 0.031,
        # luminance CoV 0.162, low-frequency CoV 0.007
        "deck": {"set": "PHWeatheredBrownPlanks", "tile_m": (1.54, 1.54), "chroma": 0.25, "flatten_m": 0.08,
                 "contrast": 0.6, "row_shuffle": 13, "normal_gain": 1.6},
        # Sawn heavy timber (posts, beams, knee braces, sign backs, L3's opaque balustrades, P1's log posts): Planks021
        # drew 14 cm floor planks, so every 20-24 cm member face carried 1-2 plank seams and nail-hole pairs along it.
        # Wood060 is a seam-free face; at 0.77 m x 4 (the key's 3.08 m period, tile factor 2 like slate) it reads as
        # one solid member at 6-8 m (luminance CoV 0.184, low-frequency CoV 0.009); the key's tint keeps its color.
        # normal_gain 1.0 (as lux_glulam_s2's Wood077), not 1.6: at 1.6 the scan's pore relief (tilt 8.3 deg on the lodge
        # sheet) drew a fine speckle on every member face (L3's 8 m balustrade: pixel-scale luma sd +21 % over the
        # shipped Planks021; the sign's denser swatch read as cork / granite). At 1.0 (tilt 5.3, Planks021 5.9) it is
        # 12 % under the shipped faces and the grain still reads. No course to measure, so P6 skips it (TEXPASS_SOLID)
        "timber_heavy": {"set": "Wood060", "tile_m": (0.77, 0.77), "repeat": 4, "normal_gain": 1.0},
        # L5 (l5 NOTE section 3, render set PD). lux_stone_tan: 1.52 m Poly Haven squared fieldstone at 2.4 m (x 1.58):
        # 33 cm courses (P6), buff stones in gray mortar (Bricks096 drew gray rubble in salmon mortar, the same scan as
        # the plaza); chroma 0.7 / contrast 0.8 calm its rust stones (loud on the chimneys at 22 m), normal_gain 0.85
        # brings the tilt rms 28.6 -> about 24 deg (walls 15-25)
        "lux_stone_tan": {"set": "PHRusticStoneWall", "tile_m": (2.4, 2.4), "chroma": 0.7, "contrast": 0.8,
                          "normal_gain": 0.85},
        # stone_rubble (L1-L4 plinths, piers and chimneys; the welcome sign's piers and plinths): Poly Haven stone_wall
        # (2.0 m random fieldstone) at 3.2 m (x 1.6): 20-50 cm stones in tight joints, the fieldstone of the reference
        # lodges. Bricks096 drew slobbered farm rubble from a 2:1 image stacked twice: its ring stone and lichen spots
        # came back every 1.6 m up a wall (a ladder on L1's chimney) and its 0.5 m blotches read as a grid at 20-45 m
        # (low-frequency CoV 0.083 -> 0.022, luminance CoV 0.40 -> 0.30). 3.2 m is the key's period, so the cut grid and
        # the far units are the flag-off ones; flatten_m 0.2 calms the scan's stained patches. Its mean slope is -3.8
        # deg along v raw (P13); normal_lean (0, -0.8) is the de-tilted swatch's lean (-0.9 on the 960 px hero cut,
        # where -0.8 leaves the smaller residual: +1.4 deg against +1.6)
        "stone_rubble": {"set": "PHStoneWall", "tile_m": (3.2, 3.2), "flatten_m": 0.2, "normal_lean": (0.0, -0.8)},
        # lux_paver: interlocking concrete unit pavers at 1.6 m (9 cm courses: 0.8 x a 22.5 x 11.25 cm unit; the cut
        # grid allows only x 2 steps) instead of a rubble wall laid flat; normal_gain 1.6: the joints read at 30 m
        "lux_paver": {"set": "PavingStones135", "tile_m": (1.6, 1.6), "normal_gain": 1.6},
        # lux_glulam_s2 (L4 + L5): seam-free sawn timber at 0.77 m x 4 (Planks021 drew deck planking, a seam every
        # 14 cm along every post and truss); square tile 1.54 -> 0.77: tile factor 2
        "lux_glulam_s2": {"set": "Wood077", "tile_m": (0.77, 0.77), "repeat": 4},
        # lux_siding_red / lux_vboard_red (L5 low floors, clock tower): the porch gables' cedar (recipe TG_LIN
        # (0.30, 0.135, 0.060), lux_tg, the same WoodSiding009 scan) instead of SIDING_RED_LIN, which renders mauve under
        # the sky light (blue = green) and matches the structural timber's value, so the posts in front did not separate.
        # Light cedar low, walnut high: the two-tone of the references (One Ski Hill Place, Peak 7). The clock tower
        # wears the same cedar (the Peak 7 tower wears its walls' siding); its TRIM_WOOD corner trim stays dark.
        # T276 (r7-tex): under the pass L5's F2 band and hall take the walnut and only the gable fields keep this key
        # (l5_swanky_bottom PALETTE_V1): a dark chocolate (luminance 0.046), so the timber trusses (0.11) read in front
        "lux_siding_red": {"target_srgb": (0.30, 0.22, 0.17)},
        # lux_vboard_red: battens at 0.35 m = every second 17.5 cm board seam, 8 per 2.8 m
        # tile (K.BATTEN's 0.30 m beat against the boards every 2.1 m and broke at every tile edge: 9.33 per tile)
        "lux_vboard_red": {"detail": {"seams_m": 0.35}, "target_srgb": (0.5838, 0.403, 0.2717)},
        # timber_vboard (the patrol HQ's and the patrol hut's walls and gables): the flag-off scan and tile
        # (WoodSiding009, 15 cm boards) with RAISED battens, 19 x 50 mm, every 0.30 m = on every second board seam,
        # 8 per 2.4 m tile (the flag-off BATTEN drew 10 mm grooves at the same pitch: a faint line at 6 m, a plain
        # wall at 18 m; real patrol board-and-batten carries a raised strip every 24-30 cm under one dark stain).
        # The scan's cell carries a baked tilt (mean slope v -4.1 deg on the shipped sheet, -4.9 with the battens):
        # normal_lean (0, 0) de-tilts it (P13) (p2 NOTE 2.1)
        "timber_vboard": {"normal_lean": (0.0, 0.0),
                          "detail": {"seams_m": 0.30, "seam_width_m": 0.05, "seam_depth_m": -0.019}},
        # timber_shake is wall shingles (gable walls of L2 / L3 / L5, L3's kiosk walls). The one roof that draws the key
        # is the welcome sign's (TEXPASS_ROLES["gate_roof"]); 6.9 cm is too fine for a roof, so the sign picks its own
        # roof scale (welcome_sign.py --texpass-roof: true size or slate, never the key as is). WoodSiding013 (a 1.4 m shingle-siding scan) was drawn at 1.8 m: 22.5 cm courses that
        # read as boards. Poly Haven roof_slates_02 (split larch shingles despite the name, 26 courses per 3.0 m) at the
        # key's 1.8 m: 6.9 cm courses, the alpine wall-shingle scale. Its light / dark blotches repeat every 1.8 m
        # (flatten_m), single light shingles repeat as dots (contrast 0.55); normal_gain 1.4 carries the courses.
        # Its mean slope is +1.6 deg at gain 1.4 (under the P13 limit); normal_lean (0, 0) is the de-tilted swatch's
        # lean (it was (+0.9, -1.4)). contrast 0.40 / normal_gain 1.2 for the one eye-level wall (L3's kiosk at 7 m):
        # at 0.55 / 1.4 its pixel-scale speckle was +55 % over the shipped WoodSiding013; at 0.40 / 1.2 +37 %, the
        # courses still read (tilt rms 18.8 -> 16.7 deg, luminance CoV 0.195 -> 0.142). contrast 0.30: +32 %, the
        # courses still read at 7 m and the mean is kept (luminance CoV 0.142 -> 0.106); the normal map carries most
        # of the speckle, so a lower contrast buys little more. De-tilted, the sunlit shingle walls read 5-9 % darker
        # than the shipped WoodSiding013, whose normals lean up the wall (P13 v slope -3.63): normal_lean
        # (0, +1.54) gives a P13 v slope of -1.7, the gate's 2.0 with a 0.3 margin (a lean to -1.9 won back
        # about 40 % of the gap); +v runs up every timber_shake wall of the family (UV-v check, 2026-11-20)
        "timber_shake": {"set": "PHRoofSlates02", "tile_m": (1.8, 1.8), "target_srgb": (0.406, 0.352, 0.275),
                         "chroma": 0.5, "flatten_m": 0.15, "contrast": 0.30, "normal_gain": 1.2,
                         "normal_lean": (0.0, 1.54)},
        # siding_paint (the ski school only; slot-1 recolor, so a LIGHT neutral swatch: the player's color multiplies).
        # WoodSiding009 turned 90 deg drew a lap profile stood upright (15 cm "boards", grooves) and its butt-joint column
        # as one horizontal line through every board every 2.4 m. Poly Haven wood_planks_grey (1.5 m, 5 vertical boards)
        # turned into the key's row frame at 1.2 m x 2 (the 2.4 m period: cut grid, tris, far units kept): 24 cm boards
        # (a 1x10) with a raised 19 x 50 mm batten on every joint (the timber_vboard batten), the reference school's
        # 0.20-0.23 m pitch. contrast 0.35: matte paint hides the grain (luminance CoV 0.125 shipped -> about 0.11);
        # nflatten_m 0.10 takes out the scan's 1.2 m board-warp bands and keeps the board relief. Mean height slope
        # (-0.15, +0.22) deg as drawn: P13 holds without a normal_lean
        "siding_paint": {"set": "PHWoodPlanksGray", "tile_m": (1.2, 1.2), "repeat": 2, "rot": 1, "flatten_m": 0.15,
                         "contrast": 0.35, "nflatten_m": 0.10, "normal_gain": 1.6,
                         "detail": {"seams_m": 0.24, "seam_width_m": 0.05, "seam_depth_m": -0.019}},
    },
}
# Real-world course / board pitch (m) a pass key must show at its tile size: lap siding exposure 10-20 cm, slate and
# tile courses 10-25 cm, deck boards 9-16 cm on center, wall shingles 6-19 cm (alpine larch 6-10, US cedar sidewall
# 12.5-19). test_texpass P6 measures each scan
# (the FUNDAMENTAL of the Color map's row-profile autocorrelation at texture-sources.json size_m, times tile_m / size_m;
# count the seams on the normal map when you pick a scan: a bond or a two-tone board pattern has a stronger harmonic).
TEXPASS_PITCH = {"timber_lap": (0.10, 0.20), "slate": (0.10, 0.25), "deck": (0.09, 0.16), "timber_shake": (0.06, 0.19),
                 # squared fieldstone courses 15-50 cm; unit pavers 8-15 cm courses
                 "lux_stone_tan": (0.15, 0.50), "lux_paver": (0.08, 0.15),
                 # random fieldstone has no course: P6 reads its stone-height rhythm (stone_wall at 3.2 m: 13.8 cm);
                 # rubble stones 10-50 cm high (a 1.6 m tile, 6.9 cm, fails it: the scan drawn under its true size)
                 "stone_rubble": (0.10, 0.50),
                 # board-and-batten boards 20-30 cm on center (1x8 .. 1x12; the reference school 0.20-0.23 m)
                 "siding_paint": (0.20, 0.30)}
# Pass keys with no course or board pitch to measure (P6 skips them; the grain scale is judged on renders): seam-free
# member faces, and detail- or color-only keys that keep the flag-off scan
TEXPASS_SOLID = ("timber_heavy", "lux_glulam_s2", "lux_vboard_red", "lux_siding_red", "timber_vboard")
# Swatch controls a pass key may carry (texpass_apply runs them in this order on the sheet swatch and on the far source);
# the color ones move the swatch mean, which the target_srgb tint then restores. "rot" = quarter turns of the square
# scan tile before everything else: a scan whose boards run VERTICAL in the file (PHWoodPlanksGray) under a uv_rot 90 key
# (timber_vboard stores its boards along the swatch rows). The key's BldgMat, tile and UVs do not change, so the cut grid
# and the far layout hold; only the pixels turn. "nflatten_m" = flatten_m for the relief: the normal map's slope
# blurred at that sigma (m) is taken out, so a scan's board warp and cupping along the board, which repeats with the
# tile, stops drawing light / dark bands across a wall at 20 m (PHWoodPlanksGray at tile 1.2: one band every 1.2 m);
# relief finer than about 3 x sigma (board seams, grain, battens drawn later by the key's detail spec) stays
# normal_lean (u, v deg, after normal_gain): a lapped / shingled scan's normal map does not average to the face
# normal (each face leans one way, its butt step is a few texels wide), so the sun shades the whole surface as if it
# faced elsewhere; the control turns the swatch's mean normal to the stated lean. The value is the DE-TILTED swatch's
# lean (its mean slope subtracted in slope space, then renormalized; P13), never a lean borrowed from another scan:
# that copies the other scan's normal-map artifact. u is 0 (a course is symmetric across u)
# row_shuffle n = a horizontal-board tile cut into n board rows, each shifted by its own u offset (wrap): butt joints
# and knots stop lining up in columns every tile
# row_level k (0..1, needs row_shuffle: the same n rows) = each board row's luminance scaled toward the tile mean by
# k (in log space; 1.0 = every row at the mean): darker / lighter rows of the scan stop recurring every tile up a wall;
# the grain and the seams inside a row stay
TEXPASS_CONTROLS = ("rot", "chroma", "flatten_m", "contrast", "row_shuffle", "row_level", "nflatten_m", "normal_gain",
                    "normal_lean")
# Tilt gate (test_texpass P13): the mean height slope (mean of -n.x / n.z, -n.y / n.z) of a relief that tiles is 0, so
# a nonzero mean slope is a tilt baked into the normal map (the bake plane), not relief. Every pass key's sheet swatch
# (after normal_gain and normal_lean) stays under this in u and v (PHGrayRoofTiles02 at gain 1.3: +9.2 / +7.8)
TEXPASS_MAX_MEAN_SLOPE_DEG = 2.0
# Roof kick (the one P13 exception): a lapped roof unit rests on the course below, so its face pitches flatter than the
# roof and its mean normal leans up the slope. That lean is real, not a bake tilt: the shipped RoofingTiles003 slate
# carried +10.6 deg (sawtooth rows at a 20 cm pitch, butt steps at +38 deg), and the de-tilted v1 slate read 15 %
# darker than it looking toward the sun (lean +10 brings it to -0.1 %). A key listed here may keep a mean v slope down
# to -limit, i.e. a normal leaning toward +v, which is up the slope only where every roof face that draws the key
# runs its UV v toward the ridge (tests/test_roof_uvv.py, on the export). u stays under TEXPASS_MAX_MEAN_SLOPE_DEG, and a
# lean toward -v (down the slope) is never allowed. lux_slate draws slate's cell (alias), so it shares the kick
TEXPASS_ROOF_KICK_MAX_DEG = {"slate": 11.0}
# Flat (procedural) keys a pass re-draws, by EXACT key (no V2_BASE fallback: metal_roof_dk and metal_roof_s1 derive
# from metal_roof but have their own proposers). metal_roof_lt (the fixed light roof, slots v2) is a COATED
# standing-seam panel (PVDF, 20-35 gloss units at 60 degrees: satin), not bare metal: METAL_ROLLOUT 1.0 made it a
# mid-gray mirror that reads dark slate from the play views away from the sun (release shot 2026-11-10) and navy at
# dusk (the chimney cap and the stove pipes left metal 1.0 for the same reason, T95 / T91). ribs = RAISED seams per
# 3.0 m tile (7 = 0.43 m, real panels 0.30-0.46 m; the rollout drew 6 grooves at 0.50 m), rib_m = (half top, half base,
# height) of the trapezoid in the normal map, ao = the contact shade beside a rib in the albedo (the MaskMap has no AO
# channel), smooth_streak = sd of a faint down-slope wash in the smoothness. light_w = the light roof takes the
# orphaned "metal_roof~w" cell as "metal_roof_lt~w" (no building has sampled that cell since slots v2: L1's 1,841 m2
# roof drew no roof-eave band and no valley pieces), drawn as a dirt wash without rust (paint = True). The renamed
# cell's ControlMask follows metal_roof_lt (slot 0): the old cell carried the recolor roof's slot-3 mask.
# metal_roof_s1 (the P1 recolor roof, 33 m2) keeps the recolor model of vanilla's barn roof (metal 1.0, light neutral
# albedo, the slot tint multiplies), so its character comes from the normal and the smoothness: panel = an
# exposed-fastener ribbed panel, the common utility-shack roof (the shipped 3 cm grooves at 0.50 m read as a flat
# painted slab past 20 m). 26 mm trapezoid major ribs (28 mm top, 96 mm base) at 0.30 m (PBR / R-panel: 1-1/4 in ribs 12 in on
# center), 10 per 3.0 m tile, two 3 mm minor ribs per pan, a sheet = 3 pans (36 in coverage).
# can_mm = the oil-canning bow of a pan; panel = sheet-to-sheet albedo shade; streak / sm_streak = soft down-slope
# run-off 6-12 cm wide (darker / rougher); rib tops +0.05 smoothness; albedo features >= 5 cm. Same cell, 0 tris, 0 MB.
# r7 T272 (owner review of 1.0.4: the L1 roof "blurry, we went backwards"): px/m (320), tile (3.0 m) and mip (3.5 at
# 45 m, 4.1 at 70 m on a 1080p frame) are 1.0.3's; the coated model lost the metal's reflections, and its one feature
# was a 40 mm rib with an 11 % albedo dip, under 1.2 px at 45 m. Now: the rib 20 mm tall (was 14; real standing seams
# 25-50 mm), a darker contact line at each seam (ao 0.35, ao_m = its Gaussian sigma 16 mm: about the width of 1.0.4's
# line, sigma 17.5 mm, at three times its depth; a wider 22 mm band at 0.22 read as a soft smudge in review, the line
# reads as an edge), and pan-to-pan paint shade (pan = +-2.5 % albedo) and sheen (pan_sm = +-0.06 before SMOOTH_GAIN),
# one value per pan. Albedo column contrast across the ribs at mip 2 / 3 / 4 (45 m on a 4K / 1440p / 1080p frame):
# 1.0.4 0.09 at mip 4 -> 0.39 / 0.37 / 0.29; albedo mean -1.9 % (the line), smoothness sd 0.006 -> 0.021, mean 0.40
# held; same cell, 0 tris, 0 MB
TEXPASS_FLAT = {
    "v1": {"metal_roof_lt": {"metal": 0.0, "smooth": 0.40, "ribs": 7, "rib_m": (0.007, 0.022, 0.020), "ao": 0.35,
                             "ao_m": 0.016, "pan": 0.025, "pan_sm": 0.06,
                             "smooth_streak": 0.012, "light_w": True, "paint": True},
           "metal_roof_s1": {"panel": {"name": "rib30w", "profile": "rib", "pitch_m": 0.30, "rib_top": 0.028, "rib_base": 0.096,
                                       "rib_h": 0.026, "can_mm": 0.3, "panel": 0.008, "streak": 0.0,
                                       "sm_streak": 0.030, "sheet_ribs": 3}},
           # metal_roof_dk (L4's dining roof and fascias, L5's porte-cochere roof, the school's tower and lantern roof):
           # the light roof's raised seam (7 per 3.0 m tile = 0.43 m, the same trapezoid) on the shipped dark metal
           # (metal 1.0; albedo and smoothness unchanged). The rollout's 0.50 m grooves did not read at 14 m: a flat
           # black slab. It stayed bare metal until r21: metal_roof_lt's coated model lifted L4's dining roof above the
           # slate beside it in the Blender preview (luminance 0.13 -> 0.27, slate 0.21).
           # r21 looks (test slot 13, the Grand Lodge's black porte-cochere roof at every hour, shipped T too): in game a
           # metal 1.0 texel with this albedo (linear 0.031) is a mirror that reflects 3 % and has no diffuse term, so it
           # draws black under sun, sky and lamps alike (the Blender sky preview hides it: its Nishita sky is far
           # brighter than the game's reflection probes). Coated now, the way a dark standing-seam roof is built
           # (painted steel = a dielectric): metal 0, the same albedo and smoothness, and the light roof's seam line (ao)
           # so the ribs read by albedo, not by reflection. Same cell, 0 tris, 0 MB
           "metal_roof_dk": {"metal": 0.0, "ribs": 7, "rib_m": (0.007, 0.020, 0.014), "ao": 0.35, "ao_m": 0.016,
                             "paint": True}},
}
PANEL_SS = 4                   # a panel swatch is box-filtered from PANEL_SS x its content size
TEXPASS_COLOR_CONTROLS = ("chroma", "flatten_m", "contrast", "row_level")
# Low-frequency gate (test_texpass P10): a tile repeats every tile_m, so blotches above the board / course scale read as
# a grid. Luminance CoV after a periodic Gaussian of TEXPASS_LF_SIGMA_M may not exceed max(TEXPASS_LF_RATIO x the
# pre-pass swatch, TEXPASS_LF_FLOOR) (measured: shipped deck 0.021 clean, v1 deck 0.089 a visible grid)
TEXPASS_LF_SIGMA_M = 0.2
TEXPASS_LF_RATIO = 1.25
TEXPASS_LF_FLOOR = 0.03
_TEXPASS_STATE = {"version": None, "saved": {}}
# Dark-metal gate (r21 looks, test_texpass P18): CS2's lit shader has no diffuse term for a metal texel, so metal >= 0.5 with
# a dark albedo is a 3 % mirror that draws black at every hour (the Grand Lodge's metal_roof_dk porte-cochere roof, linear
# luminance 0.031). Under a texture pass, build_sheet refuses any sheet cell with metal >= METAL_GATE_MIN and linear base
# luminance below METAL_DARK_MIN_LUM (measured: galv 0.24 and metal_roof_s1 0.60 pass). A dark roof is painted = metal 0.
METAL_GATE_MIN = 0.5
METAL_DARK_MIN_LUM = 0.15


def dark_metal_findings(means):
    """The sheet cells (build_sheet "means") that draw black in game: [(key, metal, linear luminance)]."""
    out = []
    for key, m in sorted(means.items()):
        lum = float(np.dot(np.asarray(m["base"][:3], np.float64), LUMA))
        if float(m["msk"][0]) >= METAL_GATE_MIN and lum < METAL_DARK_MIN_LUM:
            out.append((key, round(float(m["msk"][0]), 3), round(lum, 4)))
    return out


# Roles: an asset OFF the family sheet (the welcome sign bakes its own atlas from the family swatches) asks for "the family's
# key for this role" instead of naming a key, so a key split or a rename reaches it without an edit in its generator.
TEXPASS_ROLES = {"gate_roof": "timber_shake"}       # the welcome sign's roof slabs: the one roof use of the shingle key


def texpass_role(role, default=None):
    """The material key the family assigns to `role` (TEXPASS_ROLES), else `default`."""
    return TEXPASS_ROLES.get(role, default)


def texpass_version():
    return _TEXPASS_STATE["version"]


def texpass_flat(key):
    """The active pass's flat-key spec for `key` (its weathered "~w" twin included; exact key, no V2_BASE fallback),
    {} when off."""
    v = _TEXPASS_STATE["version"]
    if not v:
        return {}
    return dict(TEXPASS_FLAT.get(v, {}).get(base_key(key), {}))


def texpass_specs(version):
    """{key: spec} of a pass, alias followers included: lux_slate draws slate's cell, so it takes slate's scan, tile
    and mean (tile_mesh refuses an alias whose tile differs, and its far bake must draw what LOD0 draws)."""
    specs = dict(TEXPASS[version])
    for a, t in sorted(LAYOUTS["rollout"]["alias"].items()):
        if t in specs and a not in specs:
            specs[a] = {f: v for f, v in specs[t].items() if f != "repeat"}
    return specs


def _texpass_mat(m, s):
    """The pass BldgMat: set / tile_m / target_srgb from the spec (a spec without "set" keeps the key's scan and tile).
    "detail": the key's rib detail under the pass: None = no ribs, a dict = DetailSpec fields over the key's own spec
    (e.g. {"seams_m": 0.35} retunes the rib pitch, depth and width stay). A NEGATIVE seam_depth_m is a RAISED rib (a
    batten over each board joint). It lives on the BldgMat, so the sheet swatch (_ribs_height) and the far bake
    (cs2_compose.detail_height) draw the same ribs."""
    from dataclasses import replace as _rp
    kw = {"set": s.get("set", m.set), "tile_m": tuple(s.get("tile_m", m.tile_m))}
    if "target_srgb" in s:
        kw["target_srgb"] = tuple(s["target_srgb"])
    if "detail" in s:
        if s["detail"] is not None and m.detail is None:
            raise ValueError(f"texpass: detail fields on a key without a DetailSpec ({m.set})")
        kw["detail"] = None if s["detail"] is None else _rp(m.detail, **s["detail"])
    return _rp(m, **kw)


def texpass_overlay(mats):
    """{key: BldgMat} as the active pass registers them (unchanged when off): for a registry that re-registers its
    keys after register_texpass and compares definitions (l5_swanky_bottom.register_materials)."""
    v = _TEXPASS_STATE["version"]
    if not v:
        return mats
    specs = texpass_specs(v)
    return {k: (_texpass_mat(m, specs[k]) if k in specs else m) for k, m in mats.items()}


def register_texpass(version):
    """lodge.py --texpass VERSION: swap the pass's keys' BldgMat (set, tile, palette mean) in BLDG_MATERIALS (the far
    bake and the sheet both read it) and switch the sheet layout to the pass's repeats and hash. None / "off" restores
    the originals (unregister_texpass); idempotent per version. Raises when a set folder lacks a map."""
    import cs2_bake
    if version in (None, "off"):
        unregister_texpass()
        return
    if _TEXPASS_STATE["version"] == version:
        return
    unregister_texpass()
    ensure_materials()                  # the lux_* followers exist (and are saved) before the swap
    specs = texpass_specs(version)
    for k, s in sorted(specs.items()):
        if "set" not in s:              # detail-only key: its scan is the flag-off one
            continue
        sdir = os.path.join(cs2_bake.TEXTURE_ROOT, s["set"])
        miss = [m for m in ("Color", "NormalGL", "Roughness")
                if not os.path.isdir(sdir) or cs2_bake.find_set_map(sdir, m) is None]
        if miss:
            raise FileNotFoundError(f"texpass {version}: {s['set']} lacks {miss} under {sdir} "
                                    f"(assets/texture-sources.json lists the downloads)")
    for k, s in sorted(specs.items()):
        if k not in K.BLDG_MATERIALS:   # a --slots v2 key (lux_glulam_s2): register_slot_materials adopts it later
            continue
        _TEXPASS_STATE["saved"][k] = K.BLDG_MATERIALS[k]
        K.BLDG_MATERIALS[k] = _texpass_mat(K.BLDG_MATERIALS[k], s)
    _TEXPASS_STATE["version"] = version


def texpass_adopt():
    """Swap the active pass's keys that were registered AFTER register_texpass (lodge.main registers the pass before
    any material is read; the --slots v2 keys such as lux_glulam_s2 come later, from register_slot_materials). The
    pre-pass material is saved, so unregister_texpass restores it. No-op when the pass is off."""
    v = _TEXPASS_STATE["version"]
    if not v:
        return
    for k, s in sorted(texpass_specs(v).items()):
        if k not in _TEXPASS_STATE["saved"] and k in K.BLDG_MATERIALS:
            _TEXPASS_STATE["saved"][k] = K.BLDG_MATERIALS[k]
            K.BLDG_MATERIALS[k] = _texpass_mat(K.BLDG_MATERIALS[k], s)


def unregister_texpass():
    for k, old in _TEXPASS_STATE["saved"].items():
        K.BLDG_MATERIALS[k] = old
    _TEXPASS_STATE["saved"] = {}
    _TEXPASS_STATE["version"] = None


def texpass_repeats():
    """{key: r} the active pass adds to the sheet's repeats ({} when off). Keyed like the sheet's repeats: a v2 key
    (lux_glulam_s2) under its base key (lux_glulam), which sheet_layout reads for the v2 cell."""
    v = _TEXPASS_STATE["version"]
    return {V2_BASE.get(k, k): int(s["repeat"]) for k, s in TEXPASS[v].items() if "repeat" in s} if v else {}


def texpass_tile_factors():
    """{key: f} for the active pass's keys whose square tile changed, f = pre-pass square tile / pass square tile
    ({} when off). UVTile is meters / square tile (cs2_bake.project_world_uv, cs2_bldg.retile), so a pass key's UVTile
    is exactly f x its pre-pass UVTile; f must be a power of two (exact in float, like the repeat)."""
    out = {}
    for k, old in sorted(_TEXPASS_STATE["saved"].items()):
        t0, t1 = K.square_tile_m(old), K.square_tile_m(K.BLDG_MATERIALS[k])
        f = t0 / t1
        if f == 1.0:
            continue
        if math.frexp(f)[0] != 0.5:
            raise ValueError(f"texpass: {k} square tile {t0} -> {t1} m is not a power-of-two scale")
        out[k] = f
    return out


def texpass_swatch(key):
    """{control: value} (TEXPASS_CONTROLS) the active pass applies to `key`'s scan ({} when off; an alias follower
    such as lux_slate takes its target's). chroma scales the color away from each texel's luminance (a scan's rust or
    lichen stains, tinted to the palette mean, turn loud); flatten_m divides out the luminance (and roughness)
    variation above that scale (a scan's stains repeat as a grid at the tile period); contrast scales the luminance
    detail round its mean (specks that repeat as a pattern on a big surface); normal_gain scales the tangent slope (a
    scan's true-scale relief reads flat at game distance). texpass_apply runs them on the sheet swatch and on the far
    source alike, so the far set draws what LOD0 draws."""
    v = _TEXPASS_STATE["version"]
    s = texpass_specs(v).get(key) if v else None
    return {f: (tuple(float(x) for x in s[f]) if f == "normal_lean" else float(s[f]))
            for f in TEXPASS_CONTROLS if f in s} if s else {}


def _normal_gain(nrm, g):
    """0..1-encoded tangent normals with the slope (x, y) scaled by g, renormalized."""
    n = nrm * 2.0 - 1.0
    n[..., :2] *= g
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-9)
    return n * 0.5 + 0.5


def normal_lean_deg(nrm):
    """(u, v) degrees of the mean of 0..1-encoded tangent normals (atan2(x, z), atan2(y, z) of the mean vector)."""
    n = np.asarray(nrm, np.float64)[..., :3].reshape(-1, 3) * 2.0 - 1.0
    m = (n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)).mean(0)
    return float(np.degrees(np.arctan2(m[0], m[2]))), float(np.degrees(np.arctan2(m[1], m[2])))


def mean_slope_deg(nrm):
    """(u, v) degrees of the mean height slope of 0..1-encoded tangent normals: atan of mean(-x / z), mean(-y / z),
    z clamped at 0.05 as _normal_lean clamps it. 0 for any relief that tiles; anything else is a baked tilt (P13)."""
    n = np.asarray(nrm, np.float64)[..., :3].reshape(-1, 3) * 2.0 - 1.0
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    z = np.maximum(n[:, 2], 0.05)
    return (float(np.degrees(np.arctan((-n[:, 0] / z).mean()))),
            float(np.degrees(np.arctan((-n[:, 1] / z).mean()))))


def _normal_lean(nrm, lean):
    """0..1-encoded tangent normals rotated as one (Rodrigues) so that their mean points at `lean` (u, v degrees):
    the relief is kept, only its mean turns."""
    n = np.asarray(nrm, np.float64)[..., :3] * 2.0 - 1.0
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-9)
    a = n.reshape(-1, 3).mean(0)
    a /= np.linalg.norm(a)
    tu, tv = (np.tan(np.radians(float(x))) for x in lean)
    b = np.array([tu, tv, 1.0]) / np.sqrt(tu * tu + tv * tv + 1.0)
    v = np.cross(a, b)
    sn, cs = float(np.linalg.norm(v)), float(np.dot(a, b))
    if sn > 1e-12:
        k = v / sn
        Kx = np.array([[0.0, -k[2], k[1]], [k[2], 0.0, -k[0]], [-k[1], k[0], 0.0]])
        n = n @ (np.eye(3) + sn * Kx + (1.0 - cs) * (Kx @ Kx)).T
    n[..., 2] = np.maximum(n[..., 2], 0.05)
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-9)
    return n * 0.5 + 0.5


def _normal_flatten(nrm, sigma_px):
    """0..1-encoded tangent normals of one seamless tile with the low-frequency slope taken out: the slope field
    (x / z, y / z = the height gradient) minus its periodic blur at sigma_px plus its mean, renormalized. High-passing
    the gradient high-passes the height field, so the fine relief keeps its shape."""
    n = nrm * 2.0 - 1.0
    z = np.maximum(n[..., 2:3], 0.05)
    s = n[..., :2] / z
    s = s - blur_periodic(s, sigma_px) + s.reshape(-1, 2).mean(0)
    v = np.concatenate([s, np.ones(s.shape[:2] + (1,))], -1)
    v /= np.linalg.norm(v, axis=-1, keepdims=True)
    return v * 0.5 + 0.5


def rot_tile(lin, nrm, rough, k):
    """k quarter turns of one square tile (rows bottom-up, u = columns). np.rot90 moves a feature at (u, v) to
    (v, 1 - u), so a tangent vector (x, y) becomes (y, -x): the normals turn with the image (the turned normal map of
    a height field equals the normal map of the turned height field)."""
    for _ in range(int(k) % 4):
        if lin.shape[0] != lin.shape[1]:
            raise ValueError(f"texpass rot needs a square tile, got {lin.shape[:2]}")
        lin, rough = np.rot90(lin), np.rot90(rough)
        n = np.rot90(nrm) * 2.0 - 1.0
        nrm = np.stack([n[..., 1], -n[..., 0], n[..., 2]], -1) * 0.5 + 0.5
    return np.ascontiguousarray(lin), np.ascontiguousarray(nrm), np.ascontiguousarray(rough)


def blur_periodic(img, sigma_px):
    """Gaussian blur of a seamless (N, N[, C]) tile with wrap-around (FFT), sigma in px."""
    n0, n1 = img.shape[:2]
    f0, f1 = np.fft.fftfreq(n0), np.fft.fftfreq(n1)
    g = np.exp(-2.0 * (np.pi * float(sigma_px)) ** 2 * (f0[:, None] ** 2 + f1[None, :] ** 2))
    if img.ndim == 2:
        return np.real(np.fft.ifft2(np.fft.fft2(img) * g))
    return np.stack([np.real(np.fft.ifft2(np.fft.fft2(img[..., c]) * g)) for c in range(img.shape[2])], -1)


def lf_cov(lin, ppm, sigma_m=TEXPASS_LF_SIGMA_M):
    """Low-frequency luminance CoV of one seamless tile (linear RGB, ppm px per meter): std of the luminance blurred at
    sigma_m over its mean - the blotches that read as a grid when the tile repeats (P10)."""
    lum = np.asarray(lin, np.float64)[..., :3] @ LUMA
    return float(blur_periodic(lum, sigma_m * ppm).std() / max(float(lum.mean()), 1e-9))


def _row_shuffle(n_rows, lin, nrm, rough):
    """Horizontal-board tile: shift each of its n_rows board rows by its own u offset (wrap-around). The rows are cut on
    the lap seams (the darkest phase of the row-mean luminance folded at the board pitch), so no cut shows; the
    offsets are fractions of the tile (one fixed seed), so the sheet swatch and the far source shift alike."""
    N = lin.shape[0]
    pitch = N / float(n_rows)
    prof = (lin[..., :3] @ LUMA).mean(1)
    idx = np.floor(np.mod(np.arange(N), pitch)).astype(int)
    fold = np.bincount(idx, weights=prof) / np.maximum(np.bincount(idx), 1)
    phase = float(np.argmin(fold)) + 0.5
    edges = np.rint(phase + np.arange(n_rows + 1) * pitch).astype(int)
    rng = np.random.default_rng(20261119)
    out = [lin.copy(), nrm.copy(), rough.copy()]
    for i in range(n_rows):
        sh = int(round(float(rng.random()) * lin.shape[1]))
        rows = np.arange(edges[i], edges[i + 1]) % N
        for a, o in zip((lin, nrm, rough), out):
            o[rows] = np.roll(a[rows], sh, axis=1)
    return out


def _row_level(n_rows, k, lin):
    """Horizontal-board tile: scale each of its n_rows board rows (cut as _row_shuffle cuts them; a u shift does not
    move a row's mean, so the cut is the same before and after the shuffle) by (tile mean / row mean) ** k of the
    luminance. The rows' tone steps that recur every tile up a wall go; the grain and seams inside a row stay."""
    if n_rows < 2:
        raise ValueError("texpass: row_level needs row_shuffle (the board rows)")
    N = lin.shape[0]
    pitch = N / float(n_rows)
    lum = lin[..., :3] @ LUMA
    prof = lum.mean(1)
    idx = np.floor(np.mod(np.arange(N), pitch)).astype(int)
    fold = np.bincount(idx, weights=prof) / np.maximum(np.bincount(idx), 1)
    phase = float(np.argmin(fold)) + 0.5
    edges = np.rint(phase + np.arange(n_rows + 1) * pitch).astype(int)
    m = float(lum.mean())
    out = lin.copy()
    for i in range(n_rows):
        rows = np.arange(edges[i], edges[i + 1]) % N
        out[rows] = lin[rows] * (m / max(float(lum[rows].mean()), 1e-9)) ** float(k)
    return out


def texpass_apply(tps, lin, nrm, rough, ppm):
    """One seamless scan tile (linear RGB, 0..1 normals, roughness; ppm px per meter) through a pass key's controls
    (texpass_swatch) in TEXPASS_CONTROLS order. flatten and contrast keep every channel's mean exactly."""
    def keep_mean(new, old):
        return new * (old.reshape(-1, 3).mean(0) / np.maximum(new.reshape(-1, 3).mean(0), 1e-9))
    if "rot" in tps:
        lin, nrm, rough = rot_tile(lin, nrm, rough, int(round(tps["rot"])))
    if "chroma" in tps:
        lum = (lin @ LUMA)[..., None]
        lin = lum + (lin - lum) * tps["chroma"]
    if "flatten_m" in tps:
        sig = tps["flatten_m"] * ppm
        lum = lin @ LUMA
        lin = keep_mean(lin * (lum.mean() / np.maximum(blur_periodic(lum, sig), 1e-6))[..., None], lin)
        rough = np.clip(rough - blur_periodic(rough, sig) + rough.mean(), 0.0, 1.0)
    if "contrast" in tps:
        lum = lin @ LUMA
        m = lum.mean()
        lin = keep_mean(lin * ((m + (lum - m) * tps["contrast"]) / np.maximum(lum, 1e-6))[..., None], lin)
    if "row_shuffle" in tps:
        lin, nrm, rough = _row_shuffle(int(tps["row_shuffle"]), lin, nrm, rough)
    if "row_level" in tps:
        lin = keep_mean(_row_level(int(tps.get("row_shuffle", 0)), tps["row_level"], lin), lin)
    if "nflatten_m" in tps:
        nrm = _normal_flatten(nrm, tps["nflatten_m"] * ppm)
    if "normal_gain" in tps:
        nrm = _normal_gain(nrm, tps["normal_gain"])
    if "normal_lean" in tps:
        nrm = _normal_lean(nrm, tps["normal_lean"])
    return lin, nrm, rough


_TEXPASS_FAR_DIR = {}


def texpass_far_specs(specs, info=None):
    """{key: cs2_bake.MaterialSpec} for the far bake with the active pass's controls run on each pass key's
    prefiltered source (cs2_bldg.material_specs), the tint re-derived from the result as material_specs derives it:
    without this the far set drew the raw scan (orange deck stains, flat slate relief) while LOD0 drew the swatch.
    Writes into a per-process temp folder (parallel builds never share a file). Unchanged when off."""
    from dataclasses import replace as _rp
    import tempfile
    v = _TEXPASS_STATE["version"]
    if not v:
        return specs
    out = dict(specs)
    for k in sorted(specs):
        s, tps = specs[k], texpass_swatch(k)
        if not tps or not s.texture_set:
            continue
        src = os.path.normpath(s.texture_set)
        tag = os.path.basename(src)
        root = _TEXPASS_FAR_DIR.get("root") or _TEXPASS_FAR_DIR.setdefault(
            "root", tempfile.mkdtemp(prefix="cs2_texpass_far_"))
        dtag = f"{tag}+{v}"
        ddir = os.path.join(root, dtag)
        os.makedirs(ddir, exist_ok=True)
        col = _load(os.path.join(src, f"{tag}_Color.png"))[..., :3]
        nrm = _load(os.path.join(src, f"{tag}_NormalGL.png"))[..., :3]
        rough = _load(os.path.join(src, f"{tag}_Roughness.png"))[..., 0]
        lin, nrm, rough = texpass_apply(tps, K.srgb_to_linear(col), nrm, rough, col.shape[0] / s.metres_per_tile)
        q = np.rint(np.clip(K.linear_to_srgb(lin), 0.0, 1.0) * 255.0) / 255.0
        mean_lin = K.srgb_to_linear(q).reshape(-1, 3).mean(0)
        for m, rgb in (("Color", q), ("NormalGL", nrm), ("Roughness", np.repeat(rough[..., None], 3, -1))):
            px = np.ones(rgb.shape[:2] + (4,), np.float64)
            px[..., :3] = np.clip(rgb, 0.0, 1.0)
            K._write_raw_png(os.path.join(ddir, f"{dtag}_{m}.png"), px)
        mat = K.BLDG_MATERIALS[k]
        if mat.tint is not None or not any(f in tps for f in TEXPASS_COLOR_CONTROLS):
            tint = s.tint                           # no color control: material_specs' tint holds bit for bit
        elif mat.target_srgb is not None:
            tint = tuple(float(a) / max(float(b), 1e-6) for a, b in zip(_lin(mat.target_srgb), mean_lin))
        else:
            tint = (1.0, 1.0, 1.0)
        out[k] = _rp(s, texture_set=ddir, tint=tint)
        if info is not None and k in info:
            info[k] = dict(info[k], texpass=tps, tint_lin=[round(t, 4) for t in tint])
    return out


def _bt(table, k):
    """table[k], else the table entry of the key a v2 key derives from (V2_BASE)."""
    return table[k] if k in table else table[V2_BASE[k]]


def _recolor_lin():
    return float(K.srgb_to_linear(cs2_asset.RECOLOR_ALBEDO))


def fixed_srgb(colour):
    """sRGB albedo that reproduces a recolor region (RECOLOR_ALBEDO) under the VariationSet `colour` as the game draws
    it: lin(base) x lin(color) (the color is sRGB-encoded, BatchDataSystem.cs:716-718)."""
    lin = np.clip(_recolor_lin() * np.asarray(K.srgb_to_linear(np.asarray(colour, np.float64))), 0.0, 1.0)
    return tuple(round(float(x), 5) for x in K.linear_to_srgb(lin))


def slot_default_for(target_lin):
    """The VariationSet color (sRGB, as stored in ColorProperties) that turns a RECOLOR_ALBEDO region into the linear
    albedo `target_lin` (the inverse of fixed_srgb). It is clipped to [0, 1]."""
    c = np.clip(np.asarray(target_lin, np.float64) / _recolor_lin(), 0.0, 1.0)
    return tuple(round(float(x), 4) for x in K.linear_to_srgb(c))


def slots_v2_rename():
    """{old key: v2 key} drawn from the old key's cell. The balcony walls (lux_balrail) join slot 2 only while they share
    the glulam's color (one wood constant, T90's TRIM_WOOD_LIN): one slot = one default color, so a different
    balcony color stays fixed. HEAD f43ac56 (= export X): glulam (0.50, 0.24, 0.10) != balcony (0.22, 0.10, 0.045)."""
    ensure_materials()
    out = dict(SLOTS_V2_RENAME_ALL)
    gl, br = K.BLDG_MATERIALS.get("lux_glulam"), K.BLDG_MATERIALS.get("lux_balrail")
    if gl is None or br is None or gl.target_srgb != br.target_srgb:
        out.pop("lux_balrail")
    return out


def strip_keys(slots=False):
    return SLOTS_V2_STRIP if slots else STRIP_KEYS


def register_slot_materials():
    """--slots v2 keys. metal_roof_lt (the fixed light roof: same seam detail, no recolor) draws in metal_roof's hero cell,
    so the 3,435 m2 roof of L1 keeps its density. metal_roof_dk takes a retired weathered cell. Only NEW keys are added
    (BLDG_MATERIALS, WEATHER_ROLES_EXTRA). Every existing entry and every module table stays as it was."""
    from dataclasses import replace as _rp
    ensure_materials()
    register_trim_materials()
    tg = K.BLDG_MATERIALS["trim_grain"]
    K.BLDG_MATERIALS.setdefault("trim_grain_s2", _rp(tg, slot=2))
    mr = K.BLDG_MATERIALS["metal_roof"]
    K.BLDG_MATERIALS.setdefault("metal_roof_lt", _rp(mr, target_srgb=fixed_srgb(METAL_ROOF_LIGHT), slot=0,
                                                     recolor=False))
    K.BLDG_MATERIALS.setdefault("metal_roof_dk", _rp(mr, target_srgb=fixed_srgb(METAL_ROOF_DARK), slot=0,
                                                     recolor=False))
    ren = slots_v2_rename()
    for a in ("lux_glulam", "lux_balrail"):     # the slot-2 wood (balcony walls only when they share the glulam color)
        if a in ren:
            K.BLDG_MATERIALS.setdefault(ren[a], _rp(K.BLDG_MATERIALS[a], slot=2, recolor=True))
    K.BLDG_MATERIALS.setdefault(FRAME_KEY, K.BldgMat(None, None, (0.80, 0.80, 0.80), smooth=0.35, slot=3,
                                                     recolor=True))
    for k, t in ACCENT_FIXED.items():           # smoothness = SMOOTH_TARGET["accent"]
        K.BLDG_MATERIALS.setdefault(k, K.BldgMat(None, None, fixed_srgb(t), smooth=SMOOTH_TARGET["accent"],
                                                 density_w=0.5))
    import cs2_weather
    roles = {**cs2_weather.MAT_ROLES, **K.WEATHER_ROLES_EXTRA}
    K.WEATHER_ROLES_EXTRA.setdefault("trim_grain_s2", "paint")
    for a, b in ren.items():
        K.WEATHER_ROLES_EXTRA.setdefault(b, roles.get(a, "timber"))   # lux_* carry no role (L4 / L5 weather None)
    K.WEATHER_ROLES_EXTRA.setdefault("metal_roof_dk", roles["metal_roof"])
    K.WEATHER_ROLES_EXTRA.setdefault(FRAME_KEY, "paint")
    for k in ACCENT_FIXED:
        K.WEATHER_ROLES_EXTRA.setdefault(k, roles.get("accent", "paint"))
    texpass_adopt()                             # the pass's slots-v2 keys (lux_glulam_s2) exist only from here


def register_glass_materials():
    """--glass gls: the three interior palette keys of the backing plates (lit / dim carry emissive)."""
    for k, (alb, emi) in GLASS_KEYS.items():
        K.BLDG_MATERIALS.setdefault(k, K.BldgMat(None, None, alb, smooth=0.30, density_w=0.25, emissive_srgb=emi))
        K.WEATHER_ROLES_EXTRA.setdefault(k, "none")


def slots_v2_trim_remap(recipe_key):
    """The roof-edge boards' strip key per building: L4 / L5 keep band 0 (slot 1: their glulam is the slot-2 wood trim).
    Every other building moves its boards to band 1 (slot 2). The school's white boards go to band 1 too (default slot 2
    = white)."""
    if recipe_key in ("L4", "L5"):
        return {"trim": "trim_grain", "lux_trim": "trim_grain", "trim_white": "trim_grain_s2"}
    return {"trim": "trim_grain_s2", "lux_trim": "trim_grain_s2", "trim_white": "trim_grain_s2"}


def slots_v2_remap(parts, recipe_key, accent_key, no_frame=()):
    """(parts, {part: [old, new]}): window casings -> FRAME_KEY (slot 3), accent -> its fixed color key, metal_roof ->
    metal_roof_dk on the dark-roof buildings (else metal_roof_lt), lux_glulam / lux_balrail -> their slot-2 keys.
    `no_frame`: exact part names the casing rule skips (the door kit's liners: a door is not a window casing)."""
    no_frame = set(no_frame)
    ren = slots_v2_rename()
    dark = recipe_key in ("L4", "L5", "school")
    out, moved = [], {}
    for o, k in parts:
        nk = None
        if (o.name.startswith(FRAME_PREFIXES) and o.name not in no_frame
                and k not in ("galv", "concrete", "glass_dark", "label")):
            nk = FRAME_KEY
        elif k == "accent":
            nk = accent_key
        elif k == "metal_roof" and dark:
            nk = "metal_roof_dk"
        elif k in ren:
            nk = ren[k]
        if nk and nk != k:
            moved[o.name] = [k, nk]
            out.append((o, nk))
        else:
            out.append((o, k))
    return out, moved


def flat_detail_prefixes(trim=False):
    """FLAT_DETAIL_PREFIXES, minus the strip-mapped own-swatch prefixes (ridge_) under --trim v1."""
    if not trim:
        return FLAT_DETAIL_PREFIXES
    return tuple(p for p in FLAT_DETAIL_PREFIXES if p not in STRIP_PREFIXES_OWN)


def strip_guard(C):
    """Guard rows at each band edge of the strip cell: 16 px at 480 (mip 4), scaled with the sheet."""
    return max(4, int(round(C / 30.0)))


# ======================================================================================
# Layout
# ======================================================================================

def sheet_layout(A=SHEET_A, layout="rollout", repeats=None, trim=False, slots=False, glass=False):
    """Rects of every swatch / the palette / the label region for sheet size A (no pixels).
    - trim (T70 --trim v1, rollout only): TRIM_V1_RETIRE leaves, STRIP_CELL takes its cell, and
      out["strip"] maps each strip key to {rect_px, band, bands, guard_px, ppm}. Every other tile and
      every palette rect stays where it is (the palette list is built from LAYOUTS, not from out).
    - slots (T89 --slots v2, needs trim): SLOTS_V2_RETIRE leave, metal_roof_dk + its ~w take their cells,
      lux_glulam's cell is drawn as lux_glulam_s2, and band 1 of the strip cell is trim_grain_s2. The new flat keys
      are appended after every existing palette key.
    - glass (T85 --glass gls): the interior keys are appended last."""
    spec = LAYOUTS[layout]
    if trim and layout != "rollout":
        raise ValueError("trim v1 needs the rollout layout")
    if slots and not trim:
        raise ValueError("--slots v2 needs --trim v1 (the slot-2 boards live on the strip cell)")
    if layout == "rollout":
        ensure_materials()              # the palette order must not depend on which builder ran
    if trim:
        register_trim_materials()
    if slots:
        register_slot_materials()
    if glass:
        register_glass_materials()
    g = int(spec["grid"])
    cell = A // g
    if cell * g != A:
        raise ValueError(f"sheet {A} not divisible by grid {g}")
    repeats = dict(repeats or {})
    for k, r in texpass_repeats().items():          # texture pass: the scan's repeat keeps the old cut grid
        repeats[k] = max(int(repeats.get(k, 1)), r)
    out = {"A": A, "layout": layout, "grid": g, "cell": cell, "tiles": {}, "palette": {},
           "alias": dict(spec["alias"]), "palette_extra": list(spec["palette_extra"]),
           "repeats": {k: int(v) for k, v in sorted(repeats.items())}}
    tiles_spec = dict(spec["tiles"])
    if trim:
        for k in TRIM_V1_RETIRE:
            if tiles_spec.pop(k, None) != TRIM_V1_CELL:
                raise RuntimeError(f"trim v1: {k} is not at {TRIM_V1_CELL} (the plan's proven-free cell)")
        tiles_spec[STRIP_CELL] = TRIM_V1_CELL
    if slots:
        for k, cell_ in SLOTS_V2_RETIRE.items():
            if tiles_spec.pop(k, None) != cell_:
                raise RuntimeError(f"slots v2: {k} is not at {cell_} (the proven-unsampled cell)")
        tiles_spec.update(SLOTS_V2_TILES)
        for a, b in slots_v2_rename().items():
            tiles_spec[b] = tiles_spec.pop(a)
        if texpass_flat("metal_roof_lt").get("light_w"):   # texture pass only: flag off keeps the orphaned key
            tiles_spec["metal_roof_lt" + W_SUFFIX] = tiles_spec.pop("metal_roof" + W_SUFFIX)
        mslot = MOSS_SLOT.get(_TEXPASS_STATE["version"] or "")
        if mslot:                                       # T275 (texture pass only): the moss cell takes an unsampled slot
            if tiles_spec.pop(mslot[0], None) != mslot[1]:
                raise RuntimeError(f"moss cell: {mslot[0]} is not at {mslot[1]} (the unsampled slot)")
            tiles_spec[MOSS_CELL] = mslot[1]
    for k, (c, r, span) in tiles_spec.items():
        sw = span * cell
        pad = max(8, sw // 32)
        C = sw - 2 * pad
        rep = int(repeats.get(V2_BASE.get(base_key(k), base_key(k)), 1))   # a v2 key keeps its base key's repeat
        if C % rep:
            raise ValueError(f"{k}: content {C} not divisible by repeat {rep}")
        out["tiles"][k] = {"rect_px": [c * cell + pad, r * cell + pad, C], "swatch_px": sw,
                           "pad": pad, "repeat": rep}
    pc, pr, ps = spec["palette"]
    out["palette_rect"] = [pc * cell, pr * cell, ps * cell]
    out["palette_grid"] = int(spec["palette_grid"])
    lc, lr, lw, lh = spec["labels"]
    out["label_region"] = [lc * cell, lr * cell, lw * cell, lh * cell]
    out["label_rect"] = list(out["label_region"])
    # flat keys -> palette cells (sorted, deterministic)
    late = (set(PALETTE_APPENDED) | set(PALETTE_APPENDED_V2) | set(PALETTE_APPENDED_GLASS) | set(SLOTS_V2_TILES)
            | set(SLOTS_V2_RENAME_ALL.values()))
    flat = sorted(k for k, m in K.BLDG_MATERIALS.items()
                  if not m.set and k not in spec["tiles"] and k not in out["alias"]
                  and k not in late)
    flat += [k for k in spec["palette_extra"] if k not in flat]
    if layout == "rollout":
        ff = sorted(k + F_SUFFIX for k in spec["tiles"] if not k.endswith(W_SUFFIX))
        if slots:                       # a renamed key's "~f" keeps the palette cell of the key it replaces
            ren = slots_v2_rename()
            ff = [ren.get(k[:-len(F_SUFFIX)], k[:-len(F_SUFFIX)]) + F_SUFFIX for k in ff]
        flat += ff
    # keys added after the rollout go LAST, so every earlier key keeps its palette cell
    flat += [k for k in PALETTE_APPENDED if k in K.BLDG_MATERIALS and k not in flat]
    if slots:
        flat += [k for k in PALETTE_APPENDED_V2 if k not in flat]
    if glass:
        flat += [k for k in PALETTE_APPENDED_GLASS if k not in flat]
    pg = out["palette_grid"]
    pcell = (ps * cell) // pg
    if len(flat) > pg * pg:
        raise RuntimeError(f"palette overflow: {len(flat)} flat keys > {pg * pg}")
    PX, PY = out["palette_rect"][:2]
    for i, key in enumerate(flat):
        out["palette"][key] = {"rect_px": [PX + (i % pg) * pcell, PY + (i // pg) * pcell, pcell]}
    if trim:
        x0, y0, C = out["tiles"][STRIP_CELL]["rect_px"]
        out["strip"] = {k: {"rect_px": [x0, y0, C], "band": b, "bands": 2, "guard_px": strip_guard(C),
                            "ppm": STRIP_PPM * C / 480.0} for k, b in sorted(strip_keys(slots).items())}
    if slots:
        out["slots"] = "v2"
    if glass:
        out["glass"] = "gls"
    out["hash"] = layout_hash(out)
    return out


def label_rect_for(layout, recipe_key):
    """The building's own rect in the label region (rollout), else the whole region."""
    LX, LY, LW, LH = layout["label_region"]
    if layout["layout"] != "rollout" or recipe_key not in LABEL_ALLOC:
        return [LX, LY, LW, LH]
    s = layout["A"] / 4096.0
    x, y, w, h = LABEL_ALLOC[recipe_key]
    return [LX + int(x * s), LY + int(y * s), int(w * s), int(h * s)]


def swatch_key(layout, key, weathered=False):
    """The sheet entry a material key draws from: (skey | None for palette)."""
    k = layout["alias"].get(key, key)
    if weathered and (k + W_SUFFIX) in layout["tiles"]:
        return k + W_SUFFIX
    return k if k in layout["tiles"] else None


def layout_hash(layout):
    keys = sorted({base_key(k) for k in layout["tiles"]} | {k for k in layout["palette"] if not k.endswith(F_SUFFIX)})
    mats = {k: repr(K.BLDG_MATERIALS[k]) for k in keys}
    d = {"v": SHEET_VERSION, "tiles": layout["tiles"], "palette": layout["palette"],
         "repeats": layout["repeats"], "mats": mats, "smooth": SMOOTH_TARGET, "metal": METAL_ROLLOUT}
    if layout.get("strip"):             # T70 trim v1 only: the flag-off blob keeps its key set
        d["v"] = SHEET_VERSION + TRIM_SHEET_VERSION
        d["trim"] = 1
        d["strip"] = layout["strip"]
        d["mats"].update({k: repr(K.BLDG_MATERIALS[k]) for k in strip_keys(layout.get("slots") == "v2")})
        d["trim_smooth"] = TRIM_SMOOTH
    if layout.get("slots") == "v2":     # T89 / T85: the flag-off blob keeps its key set
        d["v"] += SLOTS_V2_VERSION
        d["mats"].update({k: repr(K.BLDG_MATERIALS[k]) for k in (FRAME_KEY, "metal_roof_dk", "trim_grain_s2")
                          + tuple(slots_v2_rename().values()) + tuple(ACCENT_FIXED)})
    if layout.get("glass") == "gls":
        d["v"] += GLASS_VERSION
        d["mats"].update({k: repr(K.BLDG_MATERIALS[k]) for k in PALETTE_APPENDED_GLASS})
    if _TEXPASS_STATE["version"]:       # texture pass: the flag-off blob keeps its key set
        d["v"] += TEXPASS_VERSION
        d["texpass"] = {_TEXPASS_STATE["version"]: texpass_specs(_TEXPASS_STATE["version"])}
        d["texpass_flat"] = TEXPASS_FLAT.get(_TEXPASS_STATE["version"], {})
    blob = json.dumps(d, sort_keys=True, default=str)
    return hashlib.sha1(blob.encode("utf-8")).hexdigest()[:16]


# ======================================================================================
# Swatch pixels
# ======================================================================================

def _ribs_height(C, tile_m, spec, along_u):
    """DetailSpec 'ribs' grooves (lines of constant horizontal coordinate) as an (C, C) height
    field in meters. along_u True: the horizontal in-plane axis is u (columns vary along u)."""
    s = (np.arange(C) + 0.5) / C * tile_m
    pitch = float(spec.seams_m)
    w = float(getattr(spec, "seam_width_m", 0.012) or 0.012)
    d = float(getattr(spec, "seam_depth_m", 0.004) or 0.004)
    ph = np.mod(s, pitch)
    dist = np.minimum(ph, pitch - ph)
    if d < 0:                           # raised rib (batten): flat top `w` wide, 8 mm linear shoulders
        n = tile_m / pitch
        if abs(n - round(n)) > 1e-6:
            raise ValueError(f"raised ribs: pitch {pitch} m does not divide the {tile_m} m swatch period")
        prof = -d * np.clip((w / 2.0 - dist) / 0.008 + 0.5, 0.0, 1.0)
    else:
        prof = np.where(dist < w / 2.0, -d * 0.5 * (1.0 + np.cos(np.pi * dist / (w / 2.0))), 0.0)
    if along_u:
        return np.broadcast_to(prof[None, :], (C, C)).copy()
    return np.broadcast_to(prof[:, None], (C, C)).copy()


def _rib_height(C, tile_m, n_ribs, rib_m):
    """Raised trapezoid seams (meters): n_ribs per tile, one centered on the tile edge (the phase of _ribs_height).
    Returns (height profile, distance to the nearest seam center)."""
    half_top, half_base, height = (float(x) for x in rib_m)
    s = (np.arange(C) + 0.5) / C * tile_m
    pitch = tile_m / int(n_ribs)
    ph = np.mod(s, pitch)
    d = np.minimum(ph, pitch - ph)
    t = np.clip((half_base - d) / max(half_base - half_top, 1e-9), 0.0, 1.0)
    return height * (t * t * (3.0 - 2.0 * t)), d


def _rib_pan_shade(key, C, n_ribs, reps=1):
    """r7 T272: one value in -1..1 (mean 0, max |v| 1) per pan between two raised ribs (_rib_height's phase: a rib on the
    tile edge, pan k spans k..k+1 pitches), as a (C,) profile across the ribs, `reps` identical tile copies (the swatch
    repeat). Deterministic per key."""
    n = int(n_ribs)
    rng = np.random.default_rng(int(hashlib.sha1(f"{key}:pan".encode()).hexdigest()[:8], 16))
    sh = rng.uniform(-1.0, 1.0, n)
    sh -= sh.mean()
    sh /= max(float(np.abs(sh).max()), 1e-9)
    idx = np.floor((np.arange(C) + 0.5) / C * n * int(reps)).astype(int) % n
    return sh[idx]


def _panel_profile(u, spec):
    """Height (m) across a panel's ribs at u (m, periodic in the pitch): "rib" = a trapezoid major rib (rib_h high,
    rib_top / rib_base wide; default 19 mm, 20 / 64 mm) + two 3 mm minor ribs per pan; "seam" = a raised 16 mm
    standing seam (10 mm top, 32 mm base)."""
    p = float(spec["pitch_m"])
    ph = np.mod(u, p)
    d = np.minimum(ph, p - ph)                       # distance to the nearest rib center
    if spec["profile"] == "seam":
        t = np.clip((d - 0.005) / (0.016 - 0.005), 0.0, 1.0)
        return 0.016 * 0.5 * (1.0 + np.cos(np.pi * t))
    if spec["profile"] == "rib":
        a, b = float(spec.get("rib_top", 0.020)) / 2, float(spec.get("rib_base", 0.064)) / 2
        t = np.clip((d - a) / (b - a), 0.0, 1.0)
        major = float(spec.get("rib_h", 0.019)) * 0.5 * (1.0 + np.cos(np.pi * t))
        minor = np.zeros_like(u)
        for k in (1, 2):
            dm = np.abs(ph - p * k / 3.0)
            minor += np.where(dm < 0.014, 0.003 * 0.5 * (1.0 + np.cos(np.pi * dm / 0.014)), 0.0)
        return major + minor
    raise KeyError(spec["profile"])


def _panel_box(a, f):
    s = a.shape
    return a.reshape(s[0] // f, f, s[1] // f, f, *s[2:]).mean((1, 3))


def _panel_maps(key, C, tile_m, spec, smooth_mean, along_u=True):
    """(luminance factor (C, C) mean 1, normal 0..1 (C, C, 3), smoothness (C, C) mean smooth_mean) of a TEXPASS_FLAT
    "panel" spec. The ribs are columns (constant u, v up the slope; rows when not along_u), everything periodic in the
    tile; built at PANEL_SS x and box-filtered (the normals as vectors). Deterministic per key and spec name."""
    f = PANEL_SS
    n = C * f
    ppm = n / tile_m
    u = (np.arange(n) + 0.5) / n * tile_m
    pitch = float(spec["pitch_m"])
    npan = int(round(tile_m / pitch))
    if abs(npan * pitch - tile_m) > 1e-9:
        raise ValueError(f"texpass panel {key}: pitch {pitch} does not divide the {tile_m} m tile")
    prof = _panel_profile(u, spec)
    h = np.broadcast_to(prof[None, :], (n, n)).copy()
    sd = int(hashlib.sha1(f"{key}:{spec['name']}".encode()).hexdigest()[:8], 16)
    rng = np.random.default_rng(sd)
    pan = np.floor(np.mod(u + pitch / 2, tile_m) / pitch).astype(int) % npan   # pan index per column
    # oil canning: each pan bows a little across its width, the bow drifting up the slope
    can = float(spec["can_mm"]) * 1e-3
    ph = np.mod(u, pitch) / pitch
    bow = np.sin(np.pi * ph) ** 2
    amp = _pnoise(n, n / 3.0, sd + 1, beta=2.4, aniso=(0.0001, 1.0))[:, :1]
    per_pan = rng.uniform(-1.0, 1.0, npan)[pan]
    drift = _pnoise(n, n / 3.0, sd + 2, beta=2.2)
    h += can * bow[None, :] * (0.6 * per_pan[None, :] + 0.25 * amp + 0.35 * drift)
    # albedo: sheet-to-sheet shade, then the run-off streaks (6-12 cm wide, >= 5 cm)
    k = int(spec.get("sheet_ribs", 1))
    nsheet = max(1, npan // k)
    shade = rng.uniform(-1.0, 1.0, nsheet)
    shade -= shade.mean()
    sheet_of = (pan // k) % nsheet
    lum = 1.0 + float(spec["panel"]) * shade[sheet_of][None, :] * np.ones((n, 1))
    st = blur_periodic(_streaks(n, sd + 3, 0.09 * ppm, True), 0.02 * ppm)
    st = st / max(st.max(), 1e-9)
    lum *= 1.0 - float(spec["streak"]) * 2.0 * st
    # smoothness: rib tops burnished, streaks rougher, sheets differ a little, a fine grain
    top = prof / max(prof.max(), 1e-9)
    sm = smooth_mean + 0.05 * np.clip(top, 0, 1)[None, :] - float(spec["sm_streak"]) * 2.0 * st \
        + 0.012 * shade[sheet_of][None, :] + 0.008 * _pnoise(n, 6.0, sd + 5, beta=1.0)
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5 * ppm
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5 * ppm
    nv = np.stack([-gx, -gy, np.ones_like(h)], -1)
    nv /= np.linalg.norm(nv, axis=-1, keepdims=True)
    nv = _panel_box(nv, f)
    nv /= np.maximum(np.linalg.norm(nv, axis=-1, keepdims=True), 1e-9)
    lum = _panel_box(lum, f)
    lum = lum / lum.mean()                                    # recolor rule: the mean luminance holds
    sm = _panel_box(sm, f)
    sm = np.clip(smooth_mean + (sm - sm.mean()), 0.0, 1.0)
    nrm = nv * 0.5 + 0.5
    if not along_u:
        lum, sm = lum.T.copy(), sm.T.copy()
        nrm = np.stack([nrm[..., 1].T, nrm[..., 0].T, nrm[..., 2].T], -1)
    return lum, nrm, sm


def _swatch_maps(key, C, cache_dir=None, repeat=1, layout_name="probe"):
    """Linear base (C,C,3), normal 0..1 (C,C,3), metal, smooth (C,C), slot, info. With repeat
    r the content holds r x r copies of the material tile (prefiltered at C / r)."""
    m = K.BLDG_MATERIALS[key]
    tile = tile_m_of(key)
    r = int(repeat)
    N = C // r
    ppm = N / tile
    info = {"key": key, "tile_m": round(tile, 4), "ppm": round(ppm, 1), "set": m.set, "repeat": r}
    if m.set:
        pf = K.prefilter_set(m.set, K.image_tile_m(m), ppm, cache_dir=cache_dir)
        if pf["N"] != N:
            raise RuntimeError(f"{key}: prefilter N {pf['N']} != content {N}")
        tag = os.path.basename(pf["dir"])
        col = _load(os.path.join(pf["dir"], f"{tag}_Color.png"))[..., :3]
        nrm = _load(os.path.join(pf["dir"], f"{tag}_NormalGL.png"))[..., :3]
        rough = _load(os.path.join(pf["dir"], f"{tag}_Roughness.png"))[..., 0]
        lin = K.srgb_to_linear(col)
        tps = texpass_swatch(key)                   # texture pass only ({} when off)
        mean_lin = np.asarray(pf["mean_lin"])
        if tps:
            lin, nrm, rough = texpass_apply(tps, lin, nrm, rough, ppm)
            if any(f in tps for f in TEXPASS_COLOR_CONTROLS):
                mean_lin = lin.reshape(-1, 3).mean(0)   # the target mean is met after the color changes
            info["texpass"] = tps
        if m.tint is not None:
            tint = np.asarray(K._rgb3(m.tint))
        elif m.target_srgb is not None:
            tint = _lin(m.target_srgb) / np.maximum(mean_lin, 1e-6)
        else:
            tint = np.ones(3)
        base = lin * tint
        info["tint_lin"] = [round(float(t), 4) for t in tint]
        sm = 1.0 - rough if m.smooth is None else np.full((N, N), float(m.smooth))
        if r > 1:
            base = np.tile(base, (r, r, 1)); nrm = np.tile(nrm, (r, r, 1)); sm = np.tile(sm, (r, r))
    else:
        base = np.broadcast_to(_lin(m.target_srgb), (C, C, 3)).copy()
        nrm = np.broadcast_to(np.array((0.5, 0.5, 1.0)), (C, C, 3)).copy()
        sm = np.full((C, C), float(m.smooth if m.smooth is not None else 0.4))
    if m.recolor:
        lum = base @ LUMA
        k = float(K.srgb_to_linear(cs2_asset.RECOLOR_ALBEDO)) / max(float(lum.mean()), 1e-6)
        base = np.repeat(np.clip(lum * k, 0, 1)[..., None], 3, -1)
        info["recolor_scale"] = round(k, 4)
    tpf = texpass_flat(key) if not m.set else {}
    if tpf.get("panel"):
        along_u = (int(m.uv_rot) % 180 == 0)
        tgt0 = float(tpf["smooth"]) if "smooth" in tpf else SMOOTH_TARGET.get(V2_BASE.get(key, key), float(sm.mean()))
        lumf, nrm, panel_sm = _panel_maps(key, C, tile * r, tpf["panel"], tgt0, along_u)
        base = base * lumf[..., None]
        info["detail"] = f"panel {tpf['panel']['name']}, {'columns' if along_u else 'rows'}"
        info["texpass_flat"] = dict(tpf)
    elif tpf.get("ribs"):
        rot = int(m.uv_rot) % 180
        along_u = (rot == 0)
        prof, dist = _rib_height(C, tile * r, tpf["ribs"] * r, tpf["rib_m"])
        h = (np.broadcast_to(prof[None, :], (C, C)) if along_u else np.broadcast_to(prof[:, None], (C, C))).copy()
        det = cs2_compose.height_to_normal(h.astype(np.float32), C / (tile * r))
        nrm = cs2_compose.blend_rnm(nrm.astype(np.float32), det)
        if tpf.get("ao"):
            line = 1.0 - float(tpf["ao"]) * np.exp(-0.5 * (dist / float(tpf.get("ao_m", 0.0175))) ** 2)
            base = base * (line[None, :, None] if along_u else line[:, None, None])
        if tpf.get("pan"):              # r7 T272: pan-to-pan paint shade (albedo) and sheen (smoothness), one value per pan
            pan_sh = _rib_pan_shade(key, C, tpf["ribs"], r)
            pf = 1.0 + float(tpf["pan"]) * pan_sh
            pf = pf / pf.mean()                                     # the swatch mean (target_srgb) holds
            base = base * (pf[None, :, None] if along_u else pf[:, None, None])
        if tpf.get("smooth_streak"):
            aniso = (1.0, 0.04) if along_u else (0.04, 1.0)
            sm = sm + float(tpf["smooth_streak"]) * _pnoise(C, 0.08 * C / (tile * r), 11, beta=1.6, aniso=aniso)
        if tpf.get("pan_sm"):           # r7 T272: before SMOOTH_GAIN (the stored spread is pan_sm x SMOOTH_GAIN)
            pan_sh = _rib_pan_shade(key, C, tpf["ribs"], r)
            sm = sm + float(tpf["pan_sm"]) * (pan_sh[None, :] if along_u else pan_sh[:, None])
        info["detail"] = f"raised ribs {tile / tpf['ribs']:.4f} m, {'columns' if along_u else 'rows'}"
        info["texpass_flat"] = dict(tpf)
    elif m.detail is not None and getattr(m.detail, "seam_axes", None) == "ribs" and m.detail.seams_m:
        rot = int(m.uv_rot) % 180
        along_u = (rot == 0)            # planar / box: u is the horizontal in-plane axis
        h = _ribs_height(C, tile * r, m.detail, along_u)
        det = cs2_compose.height_to_normal(h.astype(np.float32), C / (tile * r))
        nrm = cs2_compose.blend_rnm(nrm.astype(np.float32), det)
        info["detail"] = f"ribs {m.detail.seams_m} m, {'columns' if along_u else 'rows'}"
    src_mean = float(sm.mean())
    tgt = float(tpf["smooth"]) if "smooth" in tpf else SMOOTH_TARGET.get(V2_BASE.get(key, key), src_mean)
    sm = np.clip(tgt + (sm - src_mean) * SMOOTH_GAIN, 0.0, 1.0)
    if tpf.get("panel"):
        sm = panel_sm                                   # a flat key's smoothness is the constant tgt: the panel's replaces it
    info["smooth_src_mean"] = round(src_mean, 3)
    info["smooth_mean"] = round(float(sm.mean()), 3)
    metal = metal_of(key, layout_name)
    info["metal"] = metal
    info["slot"] = int(m.slot)
    return base, np.asarray(nrm, np.float64), metal, sm, int(m.slot), info


# ---- weathering overlays (periodic: a weathered piece continues its clean neighbors' tile) --

def _pnoise(C, scale_px, seed, beta=2.0, aniso=(1.0, 1.0)):
    """Periodic (C x C) fractal noise, zero mean / unit std: white noise shaped by 1/f^beta
    above the cut-off 1/scale_px (FFT, so it wraps exactly at the swatch edges)."""
    rng = np.random.default_rng(seed)
    F = np.fft.fft2(rng.standard_normal((C, C)))
    fy = np.fft.fftfreq(C)[:, None] * aniso[1]
    fx = np.fft.fftfreq(C)[None, :] * aniso[0]
    f = np.sqrt(fx * fx + fy * fy)
    amp = 1.0 / np.maximum(f, 1.0 / max(scale_px, 1.0)) ** (beta / 2.0)
    amp[0, 0] = 0.0
    n = np.real(np.fft.ifft2(F * amp))
    return (n - n.mean()) / max(n.std(), 1e-9)


def _smooth(x, lo, hi):
    t = np.clip((x - lo) / (hi - lo), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def _streaks(C, seed, width_px, vertical_cols):
    """Down-running streaks: thin bands of constant u (vertical_cols) with length modulation."""
    rng = np.random.default_rng(seed + 7)
    n = C
    cols = _pnoise(n, width_px * 1.5, seed + 11, beta=1.2, aniso=(1.0, 0.0001))[0]   # 1-D along u
    band = _smooth(cols, 0.9, 1.9)                                                     # ~15 % of columns
    lenmod = _smooth(_pnoise(n, n / 2.5, seed + 13, beta=2.5), -0.4, 0.9)
    s = band[None, :] * lenmod
    s *= 0.6 + 0.4 * rng.random()
    return s if vertical_cols else s.T


def swatch_maps(key, C, cache_dir=None, repeat=1, layout_name="rollout"):
    """One key's swatch content as the sheet draws it (linear base, normal, metal, smoothness, slot, info): the registered
    pass's scan, tile, tint, controls, rib relief and smoothness target. The public reader for an asset that bakes its own
    atlas from the family's materials (welcome_sign.tp_swatch_source), so it draws the lodges' material by construction."""
    return _swatch_maps(key, C, cache_dir, repeat=repeat, layout_name=layout_name)


def weather_overlay(key, base, nrm, metal, sm, seed, cls=None):
    """(base, metal, sm) of the "~w" variant: the clean tile with a PARTIAL overlay (never a uniform tone shift, so a clean
    / weathered boundary reads as the edge of a stain, and the overlay stays sparse). Classes (W_CLASS): stone damp +
    lichen, timber silver-graying + water marks, paint dirt, metal-roof streaks, slate moss, concrete drip stains, deck
    / paver scuff. Linear albedo. Deterministic per key."""
    cls = cls or _bt(W_CLASS, base_key(key))    # `cls`: a key off the sheet names its class itself (the gate's plank, rock)
    m = K.BLDG_MATERIALS[base_key(key)]
    C = base.shape[0]
    vertical_cols = (int(m.uv_rot) % 180 == 0)          # box / planar: world-vertical = v
    lum = (base @ LUMA)[..., None]
    b, mt, s = base.copy(), np.full((C, C), float(metal)), sm.copy()
    if cls == "stone":
        damp = _smooth(_pnoise(C, C / 2.2, seed, 2.2), -0.3, 1.2)
        lich = _smooth(_pnoise(C, C / 18.0, seed + 1, 1.4), 1.1, 1.9) * _smooth(_pnoise(C, C / 3, seed + 2), 0.0, 1.0)
        b = b * (1.0 - 0.22 * damp[..., None])
        b = b * (1 - 0.55 * lich[..., None]) + np.array((0.33, 0.34, 0.25)) * 0.55 * lich[..., None]
        s = s + 0.04 * damp - 0.10 * lich
    elif cls in ("timber", "deck"):
        g = _smooth(_pnoise(C, C / 2.0, seed, 2.0), -0.6, 0.9)
        grey = lum * np.array((1.0, 1.0, 1.04)) * 1.25
        b = b * (1 - 0.55 * g[..., None]) + grey * 0.55 * g[..., None]
        if cls == "timber":
            st = _streaks(C, seed + 3, C / 60.0, vertical_cols)
            b = b * (1.0 - 0.20 * st[..., None])
        else:
            sc = _smooth(_pnoise(C, C / 10.0, seed + 4, 1.6), 0.8, 1.8)
            b = b * (1.0 + 0.18 * sc[..., None])          # foot-worn, lighter
        s = s - 0.05 * g
    elif cls == "paint":
        d = _smooth(_pnoise(C, C / 2.5, seed, 2.2), -0.2, 1.1)
        st = _streaks(C, seed + 3, C / 70.0, vertical_cols)
        dirt = np.clip(0.6 * d + 0.7 * st, 0, 1)
        b = b * (1.0 - 0.20 * dirt[..., None])
        s = s - 0.06 * dirt
    elif cls == "metal_roof" and texpass_flat(key).get("paint"):
        st = _streaks(C, seed + 3, C / 50.0, True)            # a coated panel rusts only at cut edges: dirt wash
        dirt = np.clip(0.75 * st + 0.25 * _smooth(_pnoise(C, C / 2.2, seed, 2.2), -0.2, 1.3), 0.0, 1.0)
        b = b * (1.0 - 0.30 * dirt[..., None]) + np.array((0.060, 0.052, 0.042)) * 0.30 * dirt[..., None]
        s = s - 0.07 * dirt
    elif cls == "metal_roof":
        st = _streaks(C, seed + 3, C / 50.0, True)            # planar roofs: v runs up the slope
        rust = st * _smooth(_pnoise(C, C / 6.0, seed + 5, 1.8), 0.3, 1.2)
        b = b * (1.0 - 0.28 * st[..., None])
        b = b * (1 - 0.5 * rust[..., None]) + np.array((0.30, 0.16, 0.09)) * 0.5 * rust[..., None] * lum.mean()
        mt = mt * (1.0 - 0.5 * rust)
        s = s - 0.08 * st
    elif cls == "slate":
        moss = _smooth(_pnoise(C, C / 2.4, seed, 2.3), 0.1, 1.3)
        b = b * (1 - 0.5 * moss[..., None]) + np.array((0.075, 0.095, 0.045)) * 0.5 * moss[..., None]
        s = s - 0.08 * moss
    elif cls == "concrete":
        st = _streaks(C, seed + 3, C / 55.0, vertical_cols)
        g = _smooth(_pnoise(C, C / 3.0, seed, 2.0), 0.0, 1.3)
        b = b * (1.0 - (0.25 * st + 0.10 * g)[..., None])
        s = s - 0.05 * np.clip(st + g, 0, 1)
    elif cls == "paver":
        d = _smooth(_pnoise(C, C / 6.0, seed, 1.8), 0.0, 1.2)
        b = b * (1.0 - 0.15 * d[..., None])
        s = s - 0.04 * d
    else:
        raise KeyError(cls)
    return np.clip(b, 0, 1), np.clip(mt, 0, 1), np.clip(s, 0, 1)


# ---- T275 (r7-tex, 2026-11-21): the terrace-side eave moss fades out (--texpass v1, recipe opt-in texpass["eave_fade"]) --
# The roof-eave rule weathers a z-cut band along the back eave: a ruler-straight top edge over the terrace. A face cannot
# fade (BaseColor alpha < 255 = cutout), so the fade lives in the texture: under rules.eave_fade the band's top snaps to
# a slate cell row (_WeatherCtx.setup_eave_fade), the rows below stay slate~w (the band) and the row above takes
# MOSS_CELL: slate~w's own moss (same key, same seed, so the seam with the band is invisible) under a ramp that fades
# out up the slope along a wandering front (moss_fade). The valley moss beside the dormers keeps its cut pieces (an
# accepted look). The cell takes metal_roof_s1~w's slot (MOSS_SLOT), which no family building samples (W manifests:
# 0 m2); no other cell moves, so the other buildings' UVs stay and their pixels change only in that slot.
MOSS_CELL = "slate~m"
M_SUFFIX = "~m"
MOSS_SLOT = {"v1": ("metal_roof_s1~w", (4, 7, 1))}
MOSS_FADE = (0.35, 0.12, 0.16)       # the front at v = f0 + f1 x wave(u) in cell units (L4 slate: 1 cell = 3.2 m), +- w soft
MOSS_MIN_BAND = 0.03                 # the snapped band keeps at least this much (cells) of full moss above the eave


def moss_fade(C):
    """(C x C) ramp of MOSS_CELL, rows = v from the bottom: 1 at v = 0 (the band top: full slate~w moss), 0 above a front
    that wanders along u (three waves, periodic in u, deterministic), smoothstep half-width MOSS_FADE[2]."""
    f0, f1, w = MOSS_FADE
    rng = np.random.default_rng(int(hashlib.sha1(MOSS_CELL.encode()).hexdigest()[:8], 16))
    u = (np.arange(C) + 0.5) / C
    wave = sum(a * np.sin(2 * math.pi * (k * u + rng.uniform())) for k, a in ((1, 0.55), (2, 0.30), (5, 0.15)))
    front = (f0 + f1 * wave)[None, :]
    v = ((np.arange(C) + 0.5) / C)[:, None]
    return 1.0 - _smooth(v, front - w, front + w)


def moss_overlay(base, nrm, metal, sm, C):
    """(base, metal, sm, pad_lo, pad_hi) of MOSS_CELL: the clean slate swatch blended toward slate~w (weather_overlay
    with slate~w's own key and seed) by moss_fade. pad_lo / pad_hi = (base, sm) of the full-moss and the clean swatch:
    the cell's v padding takes its true neighbors (slate~w below the row, clean slate above), not a wrap."""
    wk = "slate" + W_SUFFIX
    seed = int(hashlib.sha1(wk.encode()).hexdigest()[:8], 16)
    bw, mw, sw = weather_overlay(wk, base, nrm, metal, sm, seed)
    R = moss_fade(C)
    b = base + (bw - base) * R[..., None]
    s = sm + (sw - sm) * R
    return np.clip(b, 0, 1), mw, np.clip(s, 0, 1), (bw, sw), (base, sm)


def _blur_u(a, w):
    """Periodic box blur of width w px along u (axis 1)."""
    w = max(1, int(w))
    if w <= 1:
        return a
    F = np.cumsum(np.concatenate([a[:, -w:], a, a[:, :w]], axis=1), axis=1, dtype=np.float64)
    lo = w // 2
    out = (F[:, w + lo:w + lo + a.shape[1]] - F[:, lo:lo + a.shape[1]]) / w
    return out


def _gauss_rows(prof, sigma):
    """1-D gaussian smoothing (edge-replicated) of a per-row profile."""
    r = int(3 * sigma)
    x = np.arange(-r, r + 1)
    k = np.exp(-0.5 * (x / sigma) ** 2); k /= k.sum()
    p = np.pad(prof, ((r, r),) + ((0, 0),) * (prof.ndim - 1), mode="edge")
    return np.apply_along_axis(lambda c: np.convolve(c, k, mode="valid"), 0, p)


def _board_interiors(lum, C):
    """[(row0, row1)] board interiors of the lap-siding source. They are the rows between the lap seams, which are the dark
    shadow dips of the row-mean luminance. The measured pitch is 0.15 m = 60 px at 400 px/m."""
    row = _gauss_rows(lum.mean(1), 1.0)
    seam = row < np.median(row) - 0.05
    edge = max(3, int(round(C / 96.0)))          # 5 px at 480: the lip and the shadow edge
    grow = seam.copy()
    for d in range(1, edge + 1):
        grow |= np.roll(seam, d) | np.roll(seam, -d)
    runs, r0 = [], None
    n = len(grow)
    for i in range(n):
        if not grow[i] and r0 is None:
            r0 = i
        if (grow[i] or i == n - 1) and r0 is not None:
            r1 = i if grow[i] else n
            if r1 - r0 >= max(16, C // 16):
                runs.append((r0, r1))
            r0 = None
    if len(runs) < 4:
        raise RuntimeError(f"trim stock: only {len(runs)} board interiors found in WoodSiding009")
    return runs


def _strip_maps(C, cache_dir=None, slots=False):
    """The STRIP_CELL content (C x C, plan section 2.2): two v-bands of H = C / 2 rows, bottom-up. Band 0 = slot-1 stain /
    paint (luminance-normalized to RECOLOR_ALBEDO, light fade streaks). Band 1 = fixed warm white paint (the same grain
    at +-4 % luminance). Columns (u) run ALONG the grain. Authored from WoodSiding009 at STRIP_PPM:
    - board interiors (no lap seams) stacked with mirrored v and cross-fades
    - the lap shading removed (low-frequency row detrend)
    - the full 2.4 m source period squeezed into C columns (periodic in u)
    - normal u-blurred (1/6 width), so the along-member stretch (7-37x on 3-44 m runs) shows streaks, not smeared knots

    Returns (base linear (C,C,3), nrm 0..1, metal (C,C), smooth (C,C), ctl (C,C,4), info)."""
    H = C // 2
    ppm = STRIP_PPM * C / 480.0
    pf = K.prefilter_set("WoodSiding009", (2.4, 1.2), ppm, cache_dir=cache_dir)
    N = pf["N"]
    if N % C:
        raise RuntimeError(f"trim stock: source {N} px is not a multiple of the cell content {C}")
    tag = os.path.basename(pf["dir"])
    col = _load(os.path.join(pf["dir"], f"{tag}_Color.png"))[..., :3]
    nrm = _load(os.path.join(pf["dir"], f"{tag}_NormalGL.png"))[..., :3] * 2.0 - 1.0
    rough = _load(os.path.join(pf["dir"], f"{tag}_Roughness.png"))[..., 0]
    lin = K.srgb_to_linear(col)
    lum = lin @ LUMA
    runs = _board_interiors(lum, C)
    # lap shading out: divide each row by its low-frequency luminance trend (sigma 1/40 of the content), the normal's
    # row-mean tilt out the same way. The grain (high-frequency rows) stays
    sig = max(2.0, C / 40.0)
    trend = _gauss_rows(lum.mean(1), sig)
    lin_d = lin * (float(lum.mean()) / np.maximum(trend, 1e-6))[:, None, None]
    ntr = _gauss_rows(nrm.mean(1), sig)
    nrm_d = nrm - ntr[:, None, :] * np.array((1.0, 1.0, 0.0))
    sq = N // C                                   # squeeze the 2.4 m period into C columns

    def squeeze(a):
        return a.reshape(a.shape[0], C, sq, *a.shape[2:]).mean(2)
    lin_d, nrm_d, rough_s = squeeze(lin_d), squeeze(nrm_d), squeeze(rough)
    cf = max(4, C // 60)                          # 8 px cross-fade at 480

    def stack(first, shift_u):
        """H rows from interiors first, first + 3, ... (mirrored every other one), cross-faded."""
        rows_l, rows_n, rows_r = [], [], []
        k = 0
        filled = 0
        while filled < H + cf:
            r0, r1 = runs[(first + 3 * k) % len(runs)]
            sl = slice(r0, r1)
            pl, pn, pr = lin_d[sl], nrm_d[sl], rough_s[sl]
            if k % 2:
                pl, pn, pr = pl[::-1], pn[::-1] * np.array((1.0, -1.0, 1.0)), pr[::-1]
            sh = (shift_u * (k + 1)) % C
            pl, pn, pr = np.roll(pl, sh, 1), np.roll(pn, sh, 1), np.roll(pr, sh, 1)
            if rows_l:
                t = ((np.arange(cf) + 0.5) / cf)[:, None]
                rows_l[-1][-cf:] = rows_l[-1][-cf:] * (1 - t[..., None]) + pl[:cf] * t[..., None]
                rows_n[-1][-cf:] = rows_n[-1][-cf:] * (1 - t[..., None]) + pn[:cf] * t[..., None]
                rows_r[-1][-cf:] = rows_r[-1][-cf:] * (1 - t) + pr[:cf] * t
                pl, pn, pr = pl[cf:], pn[cf:], pr[cf:]
            rows_l.append(pl.copy()); rows_n.append(pn.copy()); rows_r.append(pr.copy())
            filled += len(pl)
            k += 1
        return (np.concatenate(rows_l)[:H], np.concatenate(rows_n)[:H], np.concatenate(rows_r)[:H], k)

    seed = int(hashlib.sha1(STRIP_CELL.encode()).hexdigest()[:8], 16)
    bands = []
    for b in (0, 1):
        if slots and b == 1:            # T89 --slots v2: band 1 = band 0's pixels, ControlMask G (slot 2)
            bands.append(bands[0])
            continue
        L_, N_, R_, used = stack(first=b, shift_u=(C // 7) * (1 + 2 * b) + 13 * b)
        L_ = _blur_u(L_, max(1, C // 20))
        N_ = _blur_u(N_, max(1, C // 6))
        N_[..., 2] = np.maximum(N_[..., 2], 0.05)
        R_ = _blur_u(R_, max(1, C // 20))
        g = L_ @ LUMA
        gm = float(g.mean())
        rel = (g - gm) / max(float(g.std()), 1e-6)
        sm = 1.0 - R_
        if b == 0:
            # light weathering (plan 2.2): low-frequency +-8 % fade along u, ~10 % of the columns -12 % (drips run
            # across the board = down a fascia face). The color is re-normalized after, so every building keeps its
            # approved trim color mean-for-mean
            fade = _pnoise(C, C / 2.5, seed, 2.2)[:H]
            st = _streaks(C, seed + 3, C / 60.0, True)[:H]
            lum_b = g * (1.0 + 0.08 * np.clip(fade, -1.5, 1.5)) * (1.0 - 0.12 * st)
            k_ = float(K.srgb_to_linear(cs2_asset.RECOLOR_ALBEDO)) / max(float(lum_b.mean()), 1e-6)
            base = np.repeat(np.clip(lum_b * k_, 0, 1)[..., None], 3, -1)
            sm = sm - 0.04 * st
            tgt = TRIM_SMOOTH["trim_grain"]
        else:
            white = _lin(TRIM_WHITE_SRGB)
            v = 1.0 + 0.04 * np.clip(rel, -2.5, 2.5)
            v = v / float(v.mean())
            base = np.clip(white[None, None, :] * v[..., None], 0, 1)
            N_[..., :2] *= 0.5                     # paint fills the grain: half the relief
            tgt = TRIM_SMOOTH["trim_grain_w"]
        N_ /= np.maximum(np.linalg.norm(N_, axis=-1, keepdims=True), 1e-9)
        src_mean = float(sm.mean())
        sm = np.clip(tgt + (sm - src_mean) * SMOOTH_GAIN, 0.0, 1.0)
        bands.append((base, N_ * 0.5 + 0.5, sm, used))
    base = np.concatenate([bands[0][0], bands[1][0]])
    nrm_o = np.concatenate([bands[0][1], bands[1][1]])
    sm = np.concatenate([bands[0][2], bands[1][2]])
    metal = np.zeros((C, C))
    ctl = np.zeros((C, C, 4))
    ctl[:H, :, 0] = 1.0              # slot 1 over band 0 (its guard rows too: mip bleed stays in-band)
    if slots:
        ctl[H:, :, 1] = 1.0          # T89: slot 2 over band 1
    info = {"key": STRIP_CELL, "set": "WoodSiding009", "ppm": round(ppm, 1), "tile_m": round(C / ppm, 4),
            "repeat": 1, "bands": {k: {"band": b, "rows": [b * H, (b + 1) * H]}
                                   for k, b in strip_keys(slots).items()},
            "guard_px": strip_guard(C), "interiors": len(runs), "cross_fade_px": cf, "metal": 0.0, "slot": 1,
            "smooth_mean": [round(float(bands[0][2].mean()), 3), round(float(bands[1][2].mean()), 3)],
            "base_mean_lin": [[round(float(x), 4) for x in bands[b][0].reshape(-1, 3).mean(0)] for b in (0, 1)]}
    return base, nrm_o, metal, sm, ctl, info


def _put(dst, x0, y0, block):
    h, w = block.shape[:2]
    dst[y0:y0 + h, x0:x0 + w] = block


def build_sheet(out_dir, name, A=SHEET_A, swatch=SWATCH, pad=PAD, keys=None, cache_dir=None,
                layout="probe", repeats=None, trim=False, slots=False, glass=False):
    """The family sheet (module doc). Returns the layout (sheet_layout) with these keys: "maps" (linear arrays), "tiles"
    (per-swatch info) and "means" (per-swatch mean base / mask / ctl, used to fill label backgrounds without the
    pixels). `keys` limits the probe swatches. trim (T70 --trim v1): STRIP_CELL is written by _strip_maps with a
    per-texel ControlMask."""
    if layout == "probe" and A != 4 * swatch:
        raise ValueError("probe sheet is a 4 x 4 swatch grid")
    if layout == "rollout":
        ensure_materials()
    lay = sheet_layout(A, layout, repeats, trim=trim, slots=slots, glass=glass)
    base = np.zeros((A, A, 4)); base[..., 3] = 1.0     # LINEAR rgb + alpha (stamp_on_face wants 4)
    nrm = np.zeros((A, A, 3)); nrm[..., :] = (0.5, 0.5, 1.0)
    msk = np.zeros((A, A, 4))
    ctl = np.zeros((A, A, 4))
    emi = np.zeros((A, A, 3))
    means = {}
    tiles = lay["tiles"]
    want = sorted(tiles) if (keys is None or layout != "probe") else sorted(k for k in tiles if k in keys)
    for skey in want:
        t = tiles[skey]
        x0, y0, C = t["rect_px"]
        pd = t["pad"]
        k = base_key(skey)
        wrap = lambda a: np.pad(a, ((pd, pd), (pd, pd)) + ((0, 0),) * (a.ndim - 2), mode="wrap")
        if trim and skey == STRIP_CELL:
            b, n, mt, sm, cc, info = _strip_maps(C, cache_dir, slots=slots)
            X, Y = x0 - pd, y0 - pd
            _put(base[..., :3], X, Y, wrap(b))
            _put(nrm, X, Y, wrap(n))
            mm = np.zeros((C, C, 4)); mm[..., 0] = mt; mm[..., 3] = sm
            _put(msk, X, Y, wrap(mm))
            _put(ctl, X, Y, wrap(cc))
            info["rect_px"] = [x0, y0, C]
            t.update(info)
            H = C // 2
            for kk, bb in strip_keys(slots).items():
                rs = slice(bb * H, (bb + 1) * H)
                means[kk] = {"base": b[rs].reshape(-1, 3).mean(0).tolist(),
                             "msk": [0.0, 0, 0, float(sm[rs].mean())],
                             "ctl": [float(round(cc[rs, :, c].mean())) for c in range(3)] + [0.0]}
            means[skey] = means["trim_grain"]
            continue
        b, n, metal, sm, slot, info = _swatch_maps(k, C, cache_dir, repeat=t["repeat"], layout_name=layout)
        pad_b = pad_m = wrap
        mt = np.full((C, C), float(metal))
        if skey.endswith(W_SUFFIX):
            seed = int(hashlib.sha1(skey.encode()).hexdigest()[:8], 16)
            b, mt, sm = weather_overlay(skey, b, n, metal, sm, seed)
            info["weathered"] = _bt(W_CLASS, k)
            info["smooth_mean"] = round(float(sm.mean()), 3)
        elif skey == MOSS_CELL:                         # T275: the eave fade cell (texpass v1 layout only)
            b, mt, sm, lo_, hi_ = moss_overlay(b, n, metal, sm, C)
            info["weathered"] = "moss_fade"
            info["smooth_mean"] = round(float(sm.mean()), 3)
            # rows = v from the bottom: below the row lies the band (slate~w), above it clean slate; u wraps
            vpad = lambda a, a_lo, a_hi: np.pad(np.concatenate([a_lo[-pd:], a, a_hi[:pd]], 0),
                                                ((0, 0), (pd, pd)) + ((0, 0),) * (a.ndim - 2), mode="wrap")
            mm_ = lambda s_: np.stack([mt, np.zeros_like(mt), np.zeros_like(mt), s_], -1)
            pad_b = lambda a: vpad(a, lo_[0], hi_[0])
            pad_m = lambda a: vpad(a, mm_(lo_[1]), mm_(hi_[1]))
        X, Y = x0 - pd, y0 - pd
        _put(base[..., :3], X, Y, pad_b(b))
        _put(nrm, X, Y, wrap(n))
        mm = np.zeros((C, C, 4)); mm[..., 0] = mt; mm[..., 3] = sm
        _put(msk, X, Y, pad_m(mm))
        if slot:
            cc = np.zeros((C, C, 4)); cc[..., slot - 1] = 1.0
            _put(ctl, X, Y, wrap(cc))
        info["rect_px"] = [x0, y0, C]
        t.update(info)
        means[skey] = {"base": b.reshape(-1, 3).mean(0).tolist(), "msk": [float(mt.mean()), 0, 0, float(sm.mean())],
                       "ctl": ([1.0 if slot == c + 1 else 0.0 for c in range(3)] + [0.0])}
    for key, cellinfo in lay["palette"].items():
        cx, cy, cell = cellinfo["rect_px"]
        if key.endswith(F_SUFFIX):
            bk = key[:-len(F_SUFFIX)]
            mn = means[bk]
            m = K.BLDG_MATERIALS[bk]
            base[cy:cy + cell, cx:cx + cell, :3] = mn["base"]
            msk[cy:cy + cell, cx:cx + cell, 0] = mn["msk"][0]
            msk[cy:cy + cell, cx:cx + cell, 3] = mn["msk"][3]
            if m.slot:
                ctl[cy:cy + cell, cx:cx + cell, m.slot - 1] = 1.0
            cellinfo.update({"smooth": float(mn["msk"][3]), "metal": float(mn["msk"][0]), "slot": int(m.slot),
                             "emissive": False, "flat_of": bk})
            means[key] = mn
            continue
        m = K.BLDG_MATERIALS[key]
        if m.set:                                   # palette_extra: the set's tinted mean, flat
            pf = K.prefilter_set(m.set, K.image_tile_m(m), 8.0 / K.square_tile_m(m), cache_dir=cache_dir)
            tint = np.asarray(K._rgb3(m.tint)) if m.tint is not None else (
                _lin(m.target_srgb) / np.maximum(np.asarray(pf["mean_lin"]), 1e-6)
                if m.target_srgb is not None else np.ones(3))
            alb = np.asarray(pf["mean_lin"]) * tint
        else:
            alb = _lin(m.target_srgb)
        if m.recolor:
            alb = np.full(3, float(K.srgb_to_linear(cs2_asset.RECOLOR_ALBEDO)))
        smv = smooth_of(key) if (layout == "rollout" or key in SMOOTH_TARGET) else \
            (m.smooth if m.smooth is not None else 0.4)
        mtv = metal_of(key, layout)
        base[cy:cy + cell, cx:cx + cell, :3] = alb
        msk[cy:cy + cell, cx:cx + cell, 0] = mtv
        msk[cy:cy + cell, cx:cx + cell, 3] = smv
        if m.slot:
            ctl[cy:cy + cell, cx:cx + cell, m.slot - 1] = 1.0
        if m.emissive_srgb is not None:
            emi[cy:cy + cell, cx:cx + cell] = _lin(m.emissive_srgb)
        cellinfo.update({"smooth": float(smv), "metal": float(mtv), "slot": int(m.slot),
                         "emissive": m.emissive_srgb is not None, "flat_from_set": bool(m.set)})
        means[key] = {"base": [float(x) for x in alb], "msk": [float(mtv), 0, 0, float(smv)],
                      "ctl": [1.0 if m.slot == c + 1 else 0.0 for c in range(3)] + [0.0]}
    LX, LY, LW, LH = lay["label_region"]
    lab = K.BLDG_MATERIALS["label"]
    base[LY:LY + LH, LX:LX + LW, :3] = _lin(lab.target_srgb)
    msk[LY:LY + LH, LX:LX + LW, 3] = SMOOTH_TARGET["label"]
    lay["maps"] = {"base": base, "nrm": nrm, "msk": msk, "ctl": ctl, "emi": emi}
    if _TEXPASS_STATE["version"]:
        dark = dark_metal_findings(means)
        if dark:
            raise ValueError(f"dark metal on the sheet (draws black in game, METAL_DARK_MIN_LUM {METAL_DARK_MIN_LUM}): "
                             f"{dark}; paint it (texpass_flat metal 0) or lighten the albedo")
    lay["means"] = means
    lay["name"] = name
    lay["out_dir"] = out_dir
    # probe compatibility: the old key names
    if layout == "probe":
        lay["label_rect"] = [LX, LY, LW]
    return lay


def write_sheet(layout, emissive=True, labels=()):
    """Paste the label npz files (paste_labels) and encode + write the PNGs (BaseColor sRGB,
    Emissive sRGB, the rest raw). Returns the file names."""
    A = layout["A"]
    mp = layout["maps"]
    for p in labels:
        paste_labels(layout, p)
    name, out_dir = layout["name"], layout["out_dir"]
    os.makedirs(out_dir, exist_ok=True)

    def rgba(rgb, a=1.0):
        o = np.ones((A, A, 4), np.float32)
        o[..., :3] = np.clip(rgb, 0, 1)
        o[..., 3] = a
        return o
    n = mp["nrm"] * 2 - 1
    n[..., 2] = np.maximum(n[..., 2], 0.05)
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-6)
    msk = np.clip(mp["msk"], 0, 1).astype(np.float32); msk[..., 1] = 0.0; msk[..., 2] = 0.0
    ctl = np.clip(mp["ctl"], 0, 1).astype(np.float32); ctl[..., 3] = 0.0
    over = ctl[..., :3].sum(-1) > 1.0 + 1e-3
    if over.any():
        raise RuntimeError(f"sheet ControlMask not exclusive on {int(over.sum())} texels")
    files = []
    maps = [(rgba(K.linear_to_srgb(mp["base"][..., :3])), "BaseColor", False),
            (rgba(n * 0.5 + 0.5), "Normal", True), (msk, "MaskMap", True), (ctl, "ControlMask", True)]
    if emissive:
        maps.append((rgba(K.linear_to_srgb(mp["emi"])), "Emissive", False))
    for arr, suf, is_data in maps:
        p = os.path.join(out_dir, f"{name}_{suf}.png")
        cs2_asset._write_png_raw(p, f"{name}_{suf}", arr, A, is_data)
        files.append(os.path.basename(p))
    return files


def save_layout(layout, path):
    d = {k: v for k, v in layout.items() if k not in ("maps",)}
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(d, fh, indent=1, sort_keys=True, default=lambda o: o.tolist() if hasattr(o, "tolist") else str(o))
        fh.write("\n")


def load_layout(path):
    with open(path, "r", encoding="utf-8") as fh:
        return json.load(fh)


# ---- labels on a shared sheet: each building paints its own rect, the sheet composes them --

def paint_labels(layout, label_rects, recipe_labels, me, table, out_npz, margin=6):
    """Paint one building's labels into full-size scratch arrays (only its label rect is
    used), fill each rect with its host material's mean look first (fill_label_backgrounds),
    then save the building's label rect (base linear, msk, ctl, nrm) to `out_npz`."""
    A = layout["A"]
    base = np.zeros((A, A, 4), np.float32); base[..., 3] = 1.0
    ctl = np.zeros((A, A, 4), np.float32)
    msk = np.zeros((A, A, 4), np.float32)
    nrm = np.zeros((A, A, 3), np.float32); nrm[...] = (0.5, 0.5, 1.0)
    LX, LY, LW, LH = layout["label_rect"]
    lab = K.BLDG_MATERIALS["label"]
    base[LY:LY + LH, LX:LX + LW, :3] = _lin(lab.target_srgb)
    msk[LY:LY + LH, LX:LX + LW, 3] = SMOOTH_TARGET["label"]
    for pre, L in label_rects.items():
        mean = layout["means"].get(swatch_key(layout, L["key"]) or L["key"]) or layout["means"].get(L["key"])
        (ox, oy), (w, h) = L["origin_px"], L["size_px"]
        r = (slice(max(LY, oy - margin), min(LY + LH, oy + h + margin)),
             slice(max(LX, ox - margin), min(LX + LW, ox + w + margin)))
        if mean is not None:
            base[r[0], r[1], :3] = mean["base"]
            msk[r[0], r[1]] = mean["msk"]
            ctl[r[0], r[1]] = np.round(mean["ctl"])
    for prefix, painter, kw in recipe_labels:
        p = K.make_painter(painter, kw, face=prefix)
        cs2_compose.stamp_on_face(base, ctl, me, table, prefix, p)
    sl = (slice(LY, LY + LH), slice(LX, LX + LW))
    np.savez_compressed(out_npz, rect=np.array([LX, LY, LW, LH]), base=base[sl][..., :3],
                        msk=msk[sl], ctl=ctl[sl], nrm=nrm[sl])
    return out_npz


def paste_labels(layout, npz_path):
    d = np.load(npz_path)
    LX, LY, LW, LH = [int(v) for v in d["rect"]]
    mp = layout["maps"]
    sl = (slice(LY, LY + LH), slice(LX, LX + LW))
    mp["base"][sl][..., :3] = d["base"]
    mp["msk"][sl] = d["msk"]
    mp["ctl"][sl] = d["ctl"]
    mp["nrm"][sl] = d["nrm"]


# ======================================================================================
# Weathering rules (which faces take the "~w" swatch)
# ======================================================================================

@dataclass(frozen=True)
class TileWeather:
    """Rule set for LOD0 weathering on the tile sheet (rollout doc section 3). Heights in meters. Per-side dicts are keyed
    front (the arrival / road side, -Y after orient_for_net) / side / back. "North" cannot be known at authoring time
    (the player rotates the lot), so the BACK facade plays the weather side: it gets the most."""
    base_h: dict = field(default_factory=lambda: {"front": 0.5, "side": 0.8, "back": 1.1})
    eave_h: dict = field(default_factory=lambda: {"front": 0.0, "side": 0.4, "back": 0.6})
    roof_eave_m: dict = field(default_factory=lambda: {"front": 0.0, "side": 0.0, "back": 1.2, "top": 0.0})
    valleys: bool = True              # roof pieces beside a rising roof / wall (valley, cheek, chimney)
    valley_m: float = 0.8
    sill_drips: bool = True           # strip under every window sill on a weatherable wall
    drip_h: float = 0.7
    thresholds: bool = True           # strip on the floor in front of each door
    threshold_d: float = 0.9
    strip_offset: float = 0.012       # strips sit this far proud of their host face
    level: int = 0                    # fallback ladder position (weather_level), for the record
    # texture pass (lodge.py --texpass v1, recipe.texpass["grade"]): the design grade of a plinth recipe as
    # (z0, gx, gy, z_cap) in the tiled (oriented) frame, z_grade = min(z0 + gx x + gy y, z_cap). The base bands
    # then measure height ABOVE THAT GRADE (the splash line follows the slope down the plinth), not above z 0,
    # which on a 35 % slope weathered the whole plinth and a band of siding meters above the ground. z_cap keeps
    # every band cut under the plinth's z 0 contract (no vertex in |z| <= 0.01). None = the z-0 rule.
    grade: object = None
    # texture pass (recipe.texpass["band_skip"]): part-name prefixes whose faces take no base band (no cut, clean):
    # slender posts, whose concrete footings take the splash; under the grade every post foot meets the band
    band_skip: tuple = ()
    # texture pass (recipe.texpass["drip_skip"]): sill part-name prefixes whose window hangs no sill-drip strip. Under
    # an upper window the 0.7 m strip ends mid-wall and reads as a hard gray rectangle hanging from the sill; under a
    # ground-floor window it reaches the base band or the plinth and reads as run-off
    drip_skip: tuple = ()
    # B2 / T296 (recipe.texpass["roof_skip"]): roof part-name prefixes that take no roof weathering (no eave band, valley
    # or moss): a 1.4 m entry canopy against the wall read as one big "valley", so the whole canopy sampled the
    # half-density slate~w cell (slates twice the main roof's size). () = every flag-off build
    roof_skip: tuple = ()
    # T275 (recipe.texpass["eave_fade"]): on slate roofs the roof-eave band ends at a cell row and the row above takes
    # MOSS_CELL (the moss fades out up the slope). False = the z-cut band (every flag-off build)
    eave_fade: bool = False


def weather_level(level):
    """The 'where tris allow' ladder: 0 everything, then drop the most expensive cut lines
    first (eave bands, roof eave bands + drips, front base bands), last the strips."""
    W = TileWeather()
    if level <= 0:
        return W
    if level == 1:
        return TileWeather(eave_h={"front": 0, "side": 0, "back": 0}, level=1)
    if level == 2:
        return TileWeather(eave_h={"front": 0, "side": 0, "back": 0},
                           roof_eave_m={"front": 0, "side": 0, "back": 0, "top": 0}, sill_drips=False, level=2)
    if level == 3:
        return TileWeather(base_h={"front": 0.0, "side": 0.8, "back": 1.1}, eave_h={"front": 0, "side": 0, "back": 0},
                           roof_eave_m={"front": 0, "side": 0, "back": 0, "top": 0}, sill_drips=False, level=3)
    if level == 4:
        return TileWeather(base_h={"front": 0, "side": 0, "back": 0}, eave_h={"front": 0, "side": 0, "back": 0},
                           roof_eave_m={"front": 0, "side": 0, "back": 0, "top": 0}, sill_drips=False, level=4)
    return None


def _side_of(n):
    h = np.array((n[0], n[1]))
    L = float(np.linalg.norm(h))
    if L < 0.3:
        return "top"
    h /= L
    if -h[1] > 0.7:
        return "front"
    if h[1] > 0.7:
        return "back"
    return "side"


class _WeatherCtx:
    """Per-triangle weathering context: world normals, sides, band lines, BVH."""

    def __init__(self, Vw, tris, keys_t, parts_t, part_name, layout, rules, ground_parts=()):
        from mathutils.bvhtree import BVHTree
        from mathutils import Vector
        self.V = Vw
        self.rules = rules
        self.Vector = Vector
        self.tris = tris
        self.part_name = part_name
        polys = [list(t) for t in tris]
        self.bvh = BVHTree.FromPolygons([tuple(v) for v in Vw], polys, all_triangles=False)
        nt = len(tris)
        self.n = np.zeros((nt, 3)); self.zmin = np.zeros(nt); self.zmax = np.zeros(nt)
        self.side = []
        self.wkey = []              # the weathered swatch (or None) per tri
        for i, t in enumerate(tris):
            P = Vw[list(t)]
            s = np.zeros(3)
            for j in range(1, len(P) - 1):
                s += np.cross(P[j] - P[0], P[j + 1] - P[0])
            L = np.linalg.norm(s)
            self.n[i] = s / L if L > 1e-12 else (0, 0, 1)
            self.zmin[i], self.zmax[i] = P[:, 2].min(), P[:, 2].max()
            self.side.append(_side_of(self.n[i]))
            sk = swatch_key(layout, keys_t[i], weathered=True)
            self.wkey.append(sk if (sk is not None and sk.endswith(W_SUFFIX)) else None)
        self.grade = getattr(rules, "grade", None)
        if self.grade is not None:                  # height above the design grade, per tri
            hv = Vw[:, 2] - self.z_grade(Vw)
            self.hmin = np.array([hv[list(t)].min() for t in tris])
            self.hmax = np.array([hv[list(t)].max() for t in tris])
        skip = tuple(getattr(rules, "band_skip", ()) or ())
        self.no_base = np.array([bool(skip) and part_name(int(p)).startswith(skip) for p in parts_t], bool)
        self.wall = np.abs(self.n[:, 2]) < 0.35
        rskip = tuple(getattr(rules, "roof_skip", ()) or ())
        self.roof = np.array([(self.n[i, 2] >= 0.35 and self.wkey[i] is not None and
                               _bt(W_CLASS, base_key(self.wkey[i])) in ("slate", "metal_roof") and
                               not (rskip and part_name(int(parts_t[i])).startswith(rskip))) for i in range(nt)])
        # roof eave height per part (lowest z of its roof-class faces)
        self.part_eave = {}
        self.fade_top = {}              # T275: tri -> the cell row its eave fade takes (setup_eave_fade)
        for i in np.flatnonzero(self.roof):
            p = parts_t[i]
            self.part_eave[p] = min(self.part_eave.get(p, 1e9), self.zmin[i])
        self.parts_t = parts_t
        self.sheltered = np.zeros(nt, bool)
        self.top_flat = np.zeros(nt, bool)
        for i in np.flatnonzero(self.wall):
            if self.wkey[i] is None:
                continue
            P = Vw[list(tris[i])]
            top = np.abs(P[:, 2] - self.zmax[i]) < 0.01
            if top.sum() < 2:
                continue
            self.top_flat[i] = True
            q = P[top].mean(0) + self.n[i] * 0.15
            q[2] = self.zmax[i] - 0.05
            hit = self.bvh.ray_cast(Vector(q), Vector((0, 0, 1)), 1.5)
            self.sheltered[i] = hit[0] is not None

    def z_grade(self, P):
        """Design-grade z under world points P (..., 3) (rules.grade)."""
        z0, gx, gy, cap = self.grade
        return np.minimum(z0 + gx * P[..., 0] + gy * P[..., 1], cap)

    def lines(self, i):
        """Cut lines for tri i as (c, kind): kind "z" = world z, "h" = height above the design grade (base
        bands under rules.grade); only those strictly inside the tri's range of that kind."""
        R = self.rules
        if self.wkey[i] is None:
            return []
        out = []
        sd = self.side[i]
        hk = "z" if self.grade is None else "h"
        if self.wall[i]:
            h = R.base_h.get(sd, 0.0)
            if h > 0 and not self.no_base[i]:
                out.append((h, hk))
            e = R.eave_h.get(sd, 0.0)
            if e > 0 and self.sheltered[i]:
                out.append((self.zmax[i] - e, "z"))
        elif self.roof[i]:
            d = R.roof_eave_m.get(sd, 0.0)
            if d > 0 and i not in self.fade_top:       # T275: a faded band ends on a cell line (tile_pieces cuts it)
                rise = d * math.sqrt(max(0.0, 1.0 - self.n[i, 2] ** 2))
                out.append((self.part_eave.get(self.parts_t[i], self.zmin[i]) + rise, "z"))
        lo = lambda k: self.zmin[i] if k == "z" else self.hmin[i]
        hi = lambda k: self.zmax[i] if k == "z" else self.hmax[i]
        return [(c, k) for c, k in out if lo(k) + 0.02 < c < hi(k) - 0.02]

    def classify(self, i, cz, cpt, cell=None):
        """'base' | 'eave' | 'roof_eave' | 'valley' | 'moss' | None for a piece of tri i (centroid cpt, tile cell)."""
        R = self.rules
        if self.wkey[i] is None:
            return None
        sd = self.side[i]
        if self.wall[i]:
            h = R.base_h.get(sd, 0.0)
            hc = cz if self.grade is None else float(cpt[2] - self.z_grade(np.asarray(cpt, np.float64)))
            if h > 0 and hc < h and not self.no_base[i]:
                return "base"
            e = R.eave_h.get(sd, 0.0)
            if e > 0 and self.sheltered[i] and cz > self.zmax[i] - e:
                return "eave"
            return None
        if self.roof[i]:
            ft = self.fade_top.get(i)
            if ft is not None and cell is not None:     # T275: the band is the rows under ft, the fade row is ft
                cv = int(cell[1])
                if cv < ft:
                    return "roof_eave"
                if R.valleys and self._valley(i, cpt):
                    return "valley"
                return "moss" if cv == ft else None
            d = R.roof_eave_m.get(sd, 0.0)
            if d > 0:
                rise = d * math.sqrt(max(0.0, 1.0 - self.n[i, 2] ** 2))
                if cz < self.part_eave.get(self.parts_t[i], self.zmin[i]) + rise:
                    return "roof_eave"
            if R.valleys and self._valley(i, cpt):
                return "valley"
        return None

    def setup_eave_fade(self, tuv):
        """T275 (rules.eave_fade): for each slate roof tri with a roof-eave band (roof_eave_m of its side > 0) the cell row
        its fade takes: v_e = v at the part's eave (the tri's own UV affine, v up the slope); the band top is the first or
        second row line at least MOSS_MIN_BAND above v_e, whichever brings the moss's mean reach (band + the fade front
        MOSS_FADE[0]) nearer the rule's roof_eave_m. Per tri, so UV islands of one plane that differ by whole cells agree.
        Prints one line per (part, side): the full band and the mean reach, in meters."""
        if not getattr(self.rules, "eave_fade", False):
            return
        rep = {}
        for i in np.flatnonzero(self.roof):
            if _bt(W_CLASS, base_key(self.wkey[i])) != "slate":
                continue
            sd = self.side[i]
            d = self.rules.roof_eave_m.get(sd, 0.0)
            if d <= 0:
                continue
            P = self.V[list(self.tris[i])]
            a = _affine_tile(P, np.asarray(tuv[i], np.float64))
            if a is None:
                continue
            p0, u0, A = a
            n = self.n[i]
            up = np.array((0.0, 0.0, 1.0)) - n * n[2]
            up /= max(np.linalg.norm(up), 1e-9)
            dvds = float(A[1] @ up)                     # cells per meter up the slope
            if dvds <= 1e-6 or up[2] <= 1e-6:           # v must run up the slope (tests/test_roof_uvv.py)
                continue
            ze = self.part_eave.get(self.parts_t[i], self.zmin[i])
            ve = float(u0[1] + A[1] @ (P[0] - p0)) + (ze - float(P[0, 2])) / float(up[2]) * dvds
            c0 = math.ceil(ve + MOSS_MIN_BAND)
            top = min((c0, c0 + 1), key=lambda c: abs(c - ve + MOSS_FADE[0] - d * dvds))
            self.fade_top[i] = int(top)
            k = (self.part_name(int(self.parts_t[i])), sd)
            rep.setdefault(k, set()).add((round(float(top - ve) / dvds, 2), round(float(top - ve + MOSS_FADE[0]) / dvds, 2)))
        for (nm, sd), v in sorted(rep.items()):
            print(f"[tile] eave fade {nm} ({sd}): full band, mean reach (m) {sorted(v)}", flush=True)

    def _valley(self, i, cpt):
        V = self.Vector
        n = self.n[i]
        q = V(tuple(np.asarray(cpt) + n * 0.06))
        for a in range(8):
            ang = a * math.pi / 4
            d = V((math.cos(ang), math.sin(ang), 0.0))
            loc, nrm, idx, dist = self.bvh.ray_cast(q, d, self.rules.valley_m)
            if loc is None or idx is None or idx == i:
                continue
            if float(np.dot(self.n[idx], n)) > 0.98:            # same plane (own slope)
                continue
            if self.parts_t[idx] == self.parts_t[i] and float(np.dot(self.n[idx], n)) > 0.9:
                continue
            if self.n[idx, 2] < -0.3:                              # a soffit above: not rising
                continue
            return True
        return False


# ======================================================================================
# Geometry: clip tiled faces at tile boundaries, map every face into the sheet
# ======================================================================================

def _face_attrs(me):
    """FACE-domain attributes to carry (name -> (data_type, array))."""
    out = {}
    for a in me.attributes:
        if a.domain != "FACE" or a.name.startswith(".") or a.name in ("sharp_face", "material_index"):
            continue
        if a.data_type == "INT":
            arr = np.zeros(len(me.polygons), np.int32)
        elif a.data_type == "FLOAT":
            arr = np.zeros(len(me.polygons), np.float32)
        elif a.data_type == "BOOLEAN":
            arr = np.zeros(len(me.polygons), bool)
        else:
            continue
        a.data.foreach_get("value", arr)
        out[a.name] = (a.data_type, arr)
    return out


def _clip(poly, axis, c, keep_ge):
    """Sutherland-Hodgman against uv[axis] >= c (keep_ge) or <= c. poly: list of dicts
    {uv: (2,), p: (3,), on: frozenset of original edges it lies on, key: hashable}."""
    out = []
    n = len(poly)
    if n == 0:
        return out
    ins = lambda q: (q["uv"][axis] >= c - 1e-9) if keep_ge else (q["uv"][axis] <= c + 1e-9)
    for i in range(n):
        P, Q = poly[i], poly[(i + 1) % n]
        pi, qi = ins(P), ins(Q)
        if pi:
            out.append(P)
        if pi != qi:
            dp, dq = P["uv"][axis] - c, Q["uv"][axis] - c
            t = dp / (dp - dq)
            uv = P["uv"] + (Q["uv"] - P["uv"]) * t
            uv[axis] = c
            common = P["on"] & Q["on"]
            out.append({"uv": uv, "p": P["p"] + (Q["p"] - P["p"]) * t, "on": common,
                        "edge_t": None, "key": None, "_pq": (P, Q, t)})
    return out


def _clip_z(poly, zfun, c, keep_ge):
    """Sutherland-Hodgman against world z >= c / <= c. The crossing of a segment is computed
    from its endpoints in a CANONICAL order, so the two pieces sharing that segment get
    bit-identical points (one vertex key)."""
    out = []
    n = len(poly)
    if n == 0:
        return out
    z = [zfun(q["p"]) for q in poly]
    ins = lambda zz: (zz >= c - 1e-9) if keep_ge else (zz <= c + 1e-9)
    for i in range(n):
        j = (i + 1) % n
        P, Q = poly[i], poly[j]
        pi, qi = ins(z[i]), ins(z[j])
        if pi:
            out.append(P)
        if pi != qi:
            A_, B_, za, zb = (P, Q, z[i], z[j])
            if (tuple(A_["uv"]), tuple(A_["p"])) > (tuple(B_["uv"]), tuple(B_["p"])):
                A_, B_, za, zb = B_, A_, zb, za
            t = (za - c) / (za - zb)
            uv = A_["uv"] + (B_["uv"] - A_["uv"]) * t
            common = A_["on"] & B_["on"]
            out.append({"uv": uv, "p": A_["p"] + (B_["p"] - A_["p"]) * t, "on": common,
                        "edge_t": None, "key": None, "_pq": (A_, B_, t)})
    return out


def _cells_of(recs, uv3, max_cells, ti, key):
    lo = np.floor(uv3.min(0) + 1e-7); hi = np.ceil(uv3.max(0) - 1e-7)
    nx, ny = int(max(hi[0] - lo[0], 1)), int(max(hi[1] - lo[1], 1))
    if nx * ny > max_cells:
        raise RuntimeError(f"tri {ti} ({key}) spans {nx}x{ny} tiles")
    return lo, nx, ny


def _affine_tile(Pw, U):
    """(origin p0, u0, A 2x3) with uv = u0 + A (p - p0) for a planar polygon (world Pw, tile U)."""
    E = np.stack([Pw[1] - Pw[0], Pw[2] - Pw[0]], 1)          # 3 x 2
    F = np.stack([U[1] - U[0], U[2] - U[0]], 1)                # 2 x 2
    G = E.T @ E
    if abs(np.linalg.det(G)) < 1e-14:
        return None
    Aff = F @ np.linalg.inv(G) @ E.T                           # 2 x 3
    return Pw[0], U[0], Aff


# keys whose tiles have horizontal courses that must stay aligned around wall corners (box
# projection keeps v = world z continuous there): their patches only shift along u, unless small
COURSED = ("stone_rubble", "lux_stone_tan", "timber_lap", "lux_siding_red", "lux_siding_walnut",
           "timber_shake", "slate", "lux_slate")
SHIFT_FREE_M2 = 0.6


def shift_patches(tuv, tris, V, Mw, fmat, fpart, keys, skey, tiles, is_label):
    """Move every PLANAR PATCH into a single cell along a tile axis (in place on `tuv`). A patch is a set of connected
    coplanar faces of one part and key with continuous UVTile. This applies to a patch whose extent along that axis is
    under one tile but which straddles a tile line. The texture inside the patch stays continuous. Box / planar / along
    projections already restart the pattern at every change of plane, so nothing visible is lost. The exception is the
    course alignment of COURSED walls around corners (v = world z): those patches only shift along v when the patch is
    under SHIFT_FREE_M2. This saves the cut + T-junction triangles of most small parts (posts, rails, brackets, gutters,
    trims, stair treads, member sides). Returns {"patches_shifted": n, "axes": [u, v]}."""
    n = len(tris)
    Rw = Mw[:3, :3]
    nrm = np.zeros((n, 3)); area = np.zeros(n)
    for i, t in enumerate(tris):
        P = V[list(t)] @ Rw.T
        s = np.zeros(3)
        for j in range(1, len(P) - 1):
            s += np.cross(P[j] - P[0], P[j + 1] - P[0])
        L = np.linalg.norm(s)
        area[i] = 0.5 * L
        nrm[i] = s / L if L > 1e-12 else (0, 0, 1)
    parent = list(range(n))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    edge_owner = {}
    for i, t in enumerate(tris):
        if is_label[i] or skey[i] not in tiles:
            continue
        m = len(t)
        for j in range(m):
            a, b = int(t[j]), int(t[(j + 1) % m])
            e = (a, b) if a < b else (b, a)
            uva, uvb = tuv[i][j], tuv[i][(j + 1) % m]
            edge_owner.setdefault(e, []).append((i, {a: uva, b: uvb}))
    for e, own in edge_owner.items():
        for x in range(len(own)):
            for y in range(x + 1, len(own)):
                i, ui = own[x]; j, uj = own[y]
                if fpart[i] != fpart[j] or fmat[i] != fmat[j] or float(nrm[i] @ nrm[j]) < 0.9998:
                    continue
                if all(np.abs(ui[v] - uj[v]).max() < 1e-6 for v in e):
                    ra, rb = find(i), find(j)
                    if ra != rb:
                        parent[ra] = rb
    groups = {}
    for i in range(n):
        if is_label[i] or skey[i] not in tiles:
            continue
        groups.setdefault(find(i), []).append(i)
    shifted = 0
    axes = [0, 0]
    for g in groups.values():
        U = np.concatenate([tuv[i] for i in g])
        lo, hi = U.min(0), U.max(0)
        key = keys[int(fmat[g[0]])]
        sh = np.zeros(2)
        for ax in (0, 1):
            ext = hi[ax] - lo[ax]
            if ext >= 1.0 - 1e-6 or math.floor(lo[ax] + 1e-7) == math.floor(hi[ax] - 1e-7):
                continue
            if ax == 1 and key in COURSED and float(area[g].sum()) >= SHIFT_FREE_M2:
                continue
            up = math.ceil(lo[ax]) - lo[ax]          # move up onto the next line
            dn = math.floor(hi[ax]) - hi[ax]         # or down below the previous one
            sh[ax] = up if abs(up) <= abs(dn) else dn
            axes[ax] += 1
        if sh.any():
            for i in g:
                tuv[i] = tuv[i] + sh
            shifted += 1
    return {"patches": len(groups), "patches_shifted": shifted, "axes_uv": axes}


def strip_region(layout, sk):
    """(x0, u width, v_lo, v_hi, across px/m, band) of the sheet region a strip face of sheet key `sk`
    samples: a band of STRIP_CELL (minus its guard rows) or the whole content square of its own swatch."""
    st = layout.get("strip", {}).get(sk)
    if st is not None:
        x0, y0, C = st["rect_px"]
        H = C // st["bands"]
        g = st["guard_px"]
        yb = y0 + st["band"] * H
        return x0, C, yb + g, yb + H - g, float(st["ppm"]), st["band"]
    t = layout["tiles"][sk]
    x0, y0, C = t["rect_px"]
    return x0, C, y0, y0 + C, C / (tile_m_of(sk) * t.get("repeat", 1)), None


def _strip_frames(Vw, tris, fpart, part_name, is_strip, skey, layout, seg_m=None):
    """Strip UV frames (plan section 2.4, per planar patch). Patch = the strip faces of one part that share an edge and a
    plane (a board face). Welded rings such as a four-box deck fascia stay apart: their faces meet at an angle or at a
    T. The code builds the frame in this order:
    - d = the patch's long in-plane axis (2-D PCA, sign-fixed). Near-square patches take the horizontal in-plane axis.
    - b = n x d (so (u, v) is never mirrored)
    - u along d, v along b at the across px/m

    A patch that fits the band at the across px/m maps ISOTROPIC (short members, end caps). A longer one maps its WHOLE
    length over the swatch width (u stretched, the stock's grain runs along u). One v origin and one u origin per patch,
    hashed (crc32 of part / patch), so every face of a board shows its own strip of the stock. With seg_m the patch is
    cut (by the caller) at the world lines s = k seg_m along d, each segment with its own u origin. A member so long
    that its along density would fall under STRIP_MIN_ALONG is cut the same way. The cut is at width / STRIP_MIN_ALONG
    (60 m at 4096, report auto_cut_parts). Raises when a face is wider than the band. Returns ({tri: frame}, report),
    frame = dict(M (2, 3), o [(2,) per segment k, keyed k - k0], seg (seg_m, k0, d) | None)."""
    import zlib
    by_part = {}
    for i in np.flatnonzero(is_strip):
        by_part.setdefault(int(fpart[i]), []).append(int(i))
    A = layout["A"]
    min_along = STRIP_MIN_ALONG * A / 4096.0
    frames = {}
    rep = {"parts": len(by_part), "patches": 0, "stretched": 0, "segments": 0, "max_len_m": 0.0,
           "min_along_ppm": None, "max_across_m": 0.0, "auto_cut_parts": []}

    def h(s):
        return zlib.crc32(s.encode("utf-8")) & 0xFFFFFFFF
    up = np.array((0.0, 0.0, 1.0))
    nrm = {}
    for i in np.flatnonzero(is_strip):
        P = Vw[[int(v) for v in tris[i]]]
        nn = np.zeros(3)
        for j in range(1, len(P) - 1):
            nn += np.cross(P[j] - P[0], P[j + 1] - P[0])
        nrm[int(i)] = nn / max(np.linalg.norm(nn), 1e-12)
    for p in sorted(by_part):
        faces = by_part[p]
        nm = part_name(p)
        parent = {f: f for f in faces}

        def find(a):
            while parent[a] != a:
                parent[a] = parent[parent[a]]
                a = parent[a]
            return a
        owner = {}
        for ti in faces:
            vs = [int(v) for v in tris[ti]]
            for j in range(len(vs)):
                e = tuple(sorted((vs[j], vs[(j + 1) % len(vs)])))
                for o in owner.get(e, ()):
                    if float(nrm[o] @ nrm[ti]) > 0.9998:
                        ra, rb = find(o), find(ti)
                        if ra != rb:
                            parent[max(ra, rb)] = min(ra, rb)
                owner.setdefault(e, []).append(ti)
        groups = {}
        for ti in faces:
            groups.setdefault(find(ti), []).append(ti)
        for pi, g in enumerate(sorted(groups.values(), key=min)):
            sks = {skey[t] for t in g}
            if len(sks) != 1:
                raise RuntimeError(f"strip part {nm}: one patch with keys {sorted(sks)}")
            sk = sks.pop()
            x0, Cu, v_lo, v_hi, ppm_a, band = strip_region(layout, sk)
            Hu = v_hi - v_lo
            n = nrm[g[0]]
            P = Vw[sorted({int(v) for t in g for v in tris[t]})]
            e1 = np.cross(up, n)
            if np.linalg.norm(e1) < 1e-6:
                e1 = np.array((1.0, 0.0, 0.0))
            e1 /= np.linalg.norm(e1)
            e2 = np.cross(n, e1)
            c = P.mean(0)
            Q = np.stack([(P - c) @ e1, (P - c) @ e2], 1)
            ev, evec = np.linalg.eigh(np.cov(Q.T) if len(Q) > 2 else np.eye(2))
            if ev[1] < 1.2 * ev[0]:
                d = e1
            else:
                d = e1 * evec[0, 1] + e2 * evec[1, 1]
                d /= np.linalg.norm(d)
            d = d * (1.0 if d[np.argmax(np.abs(d))] > 0 else -1.0)
            b = np.cross(n, d)
            b /= max(np.linalg.norm(b), 1e-12)
            s, t = P @ d, P @ b
            Ls, Lt = float(np.ptp(s)), float(np.ptp(t))
            ext_v = Lt * ppm_a
            rep["max_across_m"] = max(rep["max_across_m"], round(Lt, 4))
            rep["max_len_m"] = max(rep["max_len_m"], round(Ls, 3))
            if ext_v > Hu + 1e-6:
                raise RuntimeError(f"strip {nm}: a face {Lt:.3f} m across > the band's {Hu / ppm_a:.3f} m ({sk})")
            seg = None
            if Ls * ppm_a <= Cu + 1e-6:
                ppm_u, span = ppm_a, Ls * ppm_a                 # fits: isotropic, no stretch
            elif seg_m:
                ppm_u = min(float(Cu), ppm_a * seg_m) / seg_m
                span = seg_m * ppm_u
                seg = seg_m
            else:
                ppm_u, span = Cu / max(Ls, 1e-9), float(Cu)    # the whole member over the swatch width
                if ppm_u < min_along:
                    # over-long member (L5's 74 m main fascia): cut at world lines every width / floor m (60 m at 4096).
                    # These are the only members that pay tris (~16 per cut on a beveled board)
                    seg = Cu / min_along
                    ppm_u = min_along
                    rep["auto_cut_parts"].append(nm)
            if ppm_u < ppm_a - 1e-9:
                rep["stretched"] += 1
            if ppm_u < min_along:
                raise RuntimeError(f"strip {nm}: {Ls:.1f} m member -> {ppm_u:.1f} px/m along the grain "
                                   f"(< {min_along:.1f}): split it or segment it")
            rep["min_along_ppm"] = round(ppm_u, 2) if rep["min_along_ppm"] is None else \
                min(rep["min_along_ppm"], round(ppm_u, 2))
            v0 = v_lo + h(f"{nm}|{pi}|v") % (int(Hu - ext_v) + 1)
            ou = lambda k: x0 + (h(f"{nm}|{pi}|u{k}") % (int(Cu - span) + 1) if span < Cu - 1e-6 else 0)
            M = np.stack([d * ppm_u, b * ppm_a])
            ov = v0 - float(t.min()) * ppm_a
            if seg is None:
                fr = {"M": M, "o": [np.array((ou(0) - float(s.min()) * ppm_u, ov))], "seg": None}
                rep["segments"] += 1
            else:
                k0 = int(math.floor(float(s.min()) / seg + 1e-9))
                k1 = int(math.floor(float(s.max()) / seg - 1e-9))
                fr = {"M": M, "o": [np.array((ou(k) - k * seg * ppm_u, ov)) for k in range(k0, k1 + 1)],
                      "seg": (seg, k0, d)}
                rep["segments"] += k1 - k0 + 1
            rep["patches"] += 1
            for ti in g:
                frames[ti] = fr
    rep["auto_cut_parts"] = sorted(set(rep["auto_cut_parts"]))
    return frames, rep


def tile_mesh(obj, uvtile, keys, layout, label_prefixes=(), label_ppm=LABEL_PPM, max_cells=4096,
              ground_prefixes=(), ground_band=0.011, weather=None, patch_shift=True, flat_prefixes=(),
              grid_offset=0.0, strip_prefixes=(), strip_seg_m=None, label_weights=None):
    """
    Re-mesh `obj` for the sheet (module doc). `uvtile`: (n_loops, 2) UVTile coordinates of obj's CURRENT loops (tiles).
    `keys`: sorted material keys (material_index -> key). `weather`: TileWeather or None (no weathering). Returns a
    report dict (tris before / after, sliced faces, pieces, T-junction inserts, weathering counts per rule).
    """
    me = obj.data
    A = layout["A"]
    tiles = layout["tiles"]; pal = layout["palette"]
    alias = layout.get("alias", {})
    table = json.loads(me[cs2_asset.PART_TABLE_PROP])
    # -- triangulate a working bmesh, carrying UVTile as a UV layer --------------------
    tmp_uv = me.uv_layers.new(name="CS2TS_tile", do_init=False)
    cs2_uv.set_loop_uvs(tmp_uv, uvtile)
    bm = bmesh.new()
    bm.from_mesh(me)
    me.uv_layers.remove(me.uv_layers["CS2TS_tile"])
    part_l = bm.faces.layers.int.get("part")
    _pn = lambda pi: table[pi - 1] if 1 <= pi <= len(table) else ""
    _lab = lambda f: part_l is not None and any(_pn(f[part_l]).startswith(pre) for pre in label_prefixes)
    uvl = bm.loops.layers.uv["CS2TS_tile"]

    def _convex(f):
        if len(f.loops) == 3:
            return True
        if len(f.loops) > 4:
            return False
        q = [l[uvl].uv for l in f.loops]
        cr = [(q[(i + 1) % 4] - q[i]).cross(q[(i + 2) % 4] - q[(i + 1) % 4]) for i in range(4)]
        return all(c > 1e-12 for c in cr) or all(c < -1e-12 for c in cr)
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if not _lab(f) and not _convex(f)])
    bm.verts.index_update(); bm.faces.index_update()
    V = np.array([v.co[:] for v in bm.verts], np.float64)
    Mw = np.array(obj.matrix_world, np.float64)
    Vw = V @ Mw[:3, :3].T + Mw[:3, 3]
    zfun = lambda p: float(p @ Mw[2, :3] + Mw[2, 3])
    tris, tuv, fmat, fpart = [], [], [], []
    for f in bm.faces:
        tris.append([l.vert.index for l in f.loops])
        tuv.append([l[uvl].uv[:] for l in f.loops])
        fmat.append(f.material_index)
        fpart.append(f[part_l] if part_l is not None else 0)
    fattr = {}
    for name_, (dt, _arr) in _face_attrs(me).items():
        lay = (bm.faces.layers.int.get(name_) if dt == "INT" else
               bm.faces.layers.float.get(name_) if dt == "FLOAT" else
               bm.faces.layers.bool.get(name_) if dt == "BOOLEAN" else None)
        if lay is None:
            continue
        fattr[name_] = (dt, np.array([f[lay] for f in bm.faces]))
    bm.free()
    tuv = [np.array(t, np.float64) for t in tuv]
    skey = []
    for i, k_ in enumerate(fmat):
        kk = keys[k_]
        fk_ = V2_BASE.get(kk, kk)
        if fk_ in FLAT_TILE_M:                     # projection_specs: flat keys use 1 m per unit
            tuv[i] = tuv[i] / FLAT_TILE_M[fk_]
        sk = alias.get(kk, kk)
        if sk in tiles:
            r = int(tiles[sk].get("repeat", 1))
            if r > 1:
                tuv[i] = tuv[i] / r
            if grid_offset:
                # plinth recipes: no vertex may sit in |z| <= 0.01 (check_base_mode), and box / along projections put a
                # tile line exactly at z = 0. The whole grid moves together, so every pattern stays continuous
                tuv[i] = tuv[i] + grid_offset
            if kk != sk and abs(tile_m_of(kk) - tile_m_of(sk)) > 1e-6:
                raise ValueError(f"alias {kk} -> {sk}: tile {tile_m_of(kk)} != {tile_m_of(sk)}")
        skey.append(sk)
    fmat = np.array(fmat, np.int64); fpart = np.array(fpart, np.int64)
    n_tris0 = len(tris)
    part_name = lambda pi: table[pi - 1] if 1 <= pi <= len(table) else ""
    is_label = np.array([any(part_name(int(p)).startswith(pre) for pre in label_prefixes)
                         for p in fpart], bool)
    # T70 strips (--trim v1): a strip key (STRIP_KEYS, in layout["strip"]) or a strip_prefixes part on a
    # tiled key: no tile cuts, no patch shift, UVs from _strip_frames (empty layout / prefixes = all False)
    strip_lay = layout.get("strip") or {}
    is_strip = np.array([(not is_label[i]) and (skey[i] in strip_lay or (
        bool(strip_prefixes) and skey[i] in tiles
        and any(part_name(int(fpart[i])).startswith(f) for f in strip_prefixes)))
        for i in range(len(fpart))], bool)
    # flat details (FLAT_DETAIL_PREFIXES + recipe.tiled_flat): a tiled key drawn as its swatch's
    # mean color from a palette cell "<key>~f" (no cuts), the vanilla way of texturing gutters,
    # ridges, snow guards and other thin trims
    is_flatp = np.array([(not is_label[i]) and (not is_strip[i]) and skey[i] in tiles and (skey[i] + F_SUFFIX) in pal
                         and any(part_name(int(fpart[i])).startswith(f) for f in flat_prefixes)
                         for i in range(len(fpart))], bool)
    n_shift = shift_patches(tuv, tris, V, Mw, fmat, fpart, keys, skey, tiles, is_label | is_flatp | is_strip) \
        if patch_shift else {}
    sframes, srep = ({}, None)
    if is_strip.any():
        sframes, srep = _strip_frames(Vw, tris, fpart, part_name, is_strip, skey, layout, seg_m=strip_seg_m)
    pkey = []
    for i in range(len(fpart)):
        if is_strip[i]:
            pkey.append(None)
        elif is_label[i] or (skey[i] in tiles and not is_flatp[i]):
            pkey.append(None)
        elif is_flatp[i]:
            pkey.append(skey[i] + F_SUFFIX)
        else:
            pkey.append(keys[int(fmat[i])])
    # -- label rects (shelf-packed in the building's label rect, one ppm that fits all) ---
    # label_weights {prefix: factor} (recipe.texpass["label_w"], --texpass only): a label draws at ppm x factor, so a
    # small sign seen close (the P1 door disc, 0.7 m at 3-6 m) takes the rect's spare width beside the big one that
    # sets the ppm (the 1.5 m roof cross). None = one ppm for all (flag off: byte-identical)
    LX, LY, LW, LH = (layout["label_rect"] + [layout["label_rect"][2]])[:4] \
        if len(layout["label_rect"]) == 3 else layout["label_rect"]
    ext = {}
    for pre in label_prefixes:
        sel = np.array([part_name(int(p)).startswith(pre) for p in fpart], bool)
        if not sel.any():
            continue
        mpt = np.array([(tile_m_of(skey[i]) * tiles[skey[i]].get("repeat", 1)) if skey[i] in tiles else 1.0
                        for i in np.flatnonzero(sel)])
        uvm = np.concatenate([tuv[i] * m for i, m in zip(np.flatnonzero(sel), mpt)])   # meters
        kk = np.bincount(fmat[sel]).argmax()
        ext[pre] = (uvm.min(0), uvm.max(0), keys[int(kk)])
    gut = 8

    def _pack(ppm):
        res, cx, cy, shelf = {}, LX + gut, LY + gut, 0
        for pre, (lo, hi, kk) in ext.items():
            p = ppm * float(label_weights.get(pre, 1.0)) if label_weights else ppm
            w_px = int(math.ceil((hi[0] - lo[0]) * p)) + 1
            h_px = int(math.ceil((hi[1] - lo[1]) * p)) + 1
            if cx + w_px > LX + LW - gut:
                cx, cy, shelf = LX + gut, cy + shelf + gut, 0
            if cy + h_px > LY + LH - gut or cx + w_px > LX + LW - gut:
                return None
            res[pre] = dict(origin=(cx, cy), lo=lo, ppm=p, size=(w_px, h_px), key=kk)
            cx += w_px + gut
            shelf = max(shelf, h_px)
        return res
    label_map = {}
    if ext:
        ppm = label_ppm
        while ppm > 2.0:
            label_map = _pack(ppm)
            if label_map is not None:
                break
            ppm *= 0.94
        if not label_map:
            raise RuntimeError("label rect overflow")
    # -- per-key palette affine (all faces of a flat key share one map) ----------------
    flat_aff = {}
    for pk in sorted({x for x in pkey if x is not None}):
        if pk not in pal:
            raise KeyError(f"tile_mesh: key {pk!r} is neither tiled nor in the palette")
        sel = [i for i in range(len(pkey)) if pkey[i] == pk]
        pts = np.concatenate([tuv[i] for i in sel])
        lo, hi = pts.min(0), pts.max(0)
        e = float(max(hi[0] - lo[0], hi[1] - lo[1], 1e-6))
        cx, cy, cell = pal[pk]["rect_px"]
        s = (cell * 0.5) / e                                 # texels per UVTile unit
        flat_aff[pk] = (np.array((cx + cell * 0.25, cy + cell * 0.25)) - lo * s, s)
    # -- weathering context ------------------------------------------------------------
    wctx = None
    if weather is not None:
        wctx = _WeatherCtx(Vw, tris, [keys[k] for k in fmat], fpart, part_name, layout, weather)
        for i in np.flatnonzero(is_flatp | is_strip):
            wctx.wkey[i] = None
        if getattr(weather, "eave_fade", False) and MOSS_CELL in tiles:     # T275: the eave band fades out
            wctx.setup_eave_fade(tuv)
    # height above the design grade of a local point (base bands under weather.grade; else unused)
    hfun = (lambda p: zfun(p) - float(wctx.z_grade(np.asarray(p, np.float64) @ Mw[:3, :3].T + Mw[:3, 3]))) \
        if wctx is not None and wctx.grade is not None else zfun
    wcount = {}
    # -- clip ----------------------------------------------------------------------------
    vreg = {}
    vpos = []

    def vid(key, p):
        i = vreg.get(key)
        if i is None:
            i = len(vpos); vreg[key] = i; vpos.append(np.asarray(p, np.float64))
        return i
    edge_pts = {}
    out_polys = []       # (poly [(vid, uvpx, rec)], ti, wflag)
    n_sliced = n_pieces = 0
    n_ground_skip = [0]
    n_band = [0]

    def tile_pieces(recs, uv3, ti, key, ground):
        lo, nx, ny = _cells_of(recs, uv3, max_cells, ti, key)
        if nx * ny == 1:
            return [(recs, (lo[0], lo[1]))], False

        def low_piece(pc):
            return len(pc) >= 3 and max(zfun(r["p"]) for r in pc) <= ground_band + 1e-4
        cuts = []
        for ax, l0, n_ in ((0, lo[0], nx), (1, lo[1], ny)):
            cs = []
            for j in range(1, n_):
                c_ = l0 + j
                if ground and (low_piece(_clip(recs, ax, c_, True)) or low_piece(_clip(recs, ax, c_, False))):
                    n_ground_skip[0] += 1
                    continue
                cs.append(c_)
            cuts.append([None] + cs + [None])
        out = []
        for ia in range(len(cuts[0]) - 1):
            strip = recs
            if cuts[0][ia] is not None:
                strip = _clip(strip, 0, cuts[0][ia], True)
            if cuts[0][ia + 1] is not None:
                strip = _clip(strip, 0, cuts[0][ia + 1], False)
            for ib in range(len(cuts[1]) - 1):
                pc = strip
                if cuts[1][ib] is not None:
                    pc = _clip(pc, 1, cuts[1][ib], True)
                if cuts[1][ib + 1] is not None:
                    pc = _clip(pc, 1, cuts[1][ib + 1], False)
                if len(pc) >= 3:
                    cen = np.mean([r["uv"] for r in pc], 0)
                    out.append((pc, (math.floor(cen[0]), math.floor(cen[1]))))
        return out, True

    for ti in range(len(tris)):
        vs = [int(x) for x in tris[ti]]
        k = int(fmat[ti]); key = keys[k]; sk = skey[ti]
        uv3 = tuv[ti]
        nvs = len(vs)
        recs = []
        for vi, v in enumerate(vs):
            ons = {tuple(sorted((vs[vi - 1], v))), tuple(sorted((v, vs[(vi + 1) % nvs])))}
            recs.append({"uv": uv3[vi].copy(), "p": V[v].copy(), "on": frozenset(ons),
                         "key": ("o", v), "vert": v})
        pieces = []
        if is_strip[ti]:
            seg = sframes[ti]["seg"]
            if seg is None:
                pieces.append((recs, None))
            else:                                    # optional segment cuts along the member
                sl, _k0, d_ax = seg                  # world lines s = k * sl along the patch axis
                Rw = Mw[:3, :3]
                for r in recs:
                    r["uv"] = np.array((float((r["p"] @ Rw.T + Mw[:3, 3]) @ d_ax) / sl, 0.5))
                su = np.array([r["uv"] for r in recs])
                pcs, sliced = tile_pieces(recs, su, ti, key, False)
                n_sliced += int(sliced)
                pieces = [(pc, None) for pc, _c in pcs]
        elif sk in tiles and not is_label[ti] and not is_flatp[ti]:
            ground = any(part_name(int(fpart[ti])).startswith(g) for g in ground_prefixes)
            pieces, sliced = tile_pieces(recs, uv3, ti, key, ground)
            n_sliced += int(sliced)
            if wctx is not None:
                for c, kind in wctx.lines(ti):
                    fn = zfun if kind == "z" else hfun
                    nxt = []
                    for pc, cell in pieces:
                        for keep in (False, True):
                            q = _clip_z(pc, fn, c, keep)
                            if len(q) >= 3:
                                nxt.append((q, cell))
                    if len(nxt) > len(pieces):
                        n_band[0] += 1
                    pieces = nxt
        else:
            pieces.append((recs, None))
        for pc, cell in pieces:
            wflag = 0
            rect = tiles.get(sk, {}).get("rect_px")
            if cell is not None and wctx is not None and wctx.wkey[ti] is not None:
                cpt = np.mean([r["p"] for r in pc], 0)
                rule = wctx.classify(ti, zfun(cpt), cpt @ Mw[:3, :3].T + Mw[:3, 3], cell)
                if rule is not None:
                    wflag = 1
                    rect = tiles[MOSS_CELL if rule == "moss" else wctx.wkey[ti]]["rect_px"]
                    wcount[rule] = wcount.get(rule, 0) + 1
            poly = []
            for r in pc:
                if r.get("key") is None:
                    common = r["on"]
                    if common:
                        ea, eb = sorted(common)[0]
                        P, Q, t = r["_pq"]
                        tp = _t_on(P, ea, eb, V); tq = _t_on(Q, ea, eb, V)
                        tt = tp + (tq - tp) * t
                        r["key"] = ("e", ea, eb, round(tt, 7))
                        r["edge_t"] = ((ea, eb), tt)
                        r["p"] = V[ea] + (V[eb] - V[ea]) * tt
                    else:
                        r["key"] = ("i", ti, round(float(r["uv"][0]), 7), round(float(r["uv"][1]), 7))
                vi_ = vid(r["key"], r["p"])
                if is_label[ti]:
                    pre = next(p for p in label_map if part_name(int(fpart[ti])).startswith(p))
                    L = label_map[pre]
                    mpt = (tile_m_of(sk) * tiles[sk].get("repeat", 1)) if sk in tiles else 1.0
                    uvpx = np.asarray(L["origin"]) + (r["uv"] * mpt - L["lo"]) * L["ppm"]
                elif is_strip[ti]:
                    sf = sframes[ti]
                    pw = r["p"] @ Mw[:3, :3].T + Mw[:3, 3]
                    kseg = 0
                    if sf["seg"] is not None:
                        sl, k0, d_ax = sf["seg"]
                        cw = np.mean([q["p"] for q in pc], 0) @ Mw[:3, :3].T + Mw[:3, 3]
                        kseg = int(min(max(math.floor(float(cw @ d_ax) / sl) - k0, 0), len(sf["o"]) - 1))
                    uvpx = sf["M"] @ pw + sf["o"][kseg]
                elif cell is not None:
                    fr = np.clip(r["uv"] - np.asarray(cell), 0.0, 1.0)
                    uvpx = np.array((rect[0], rect[1])) + fr * rect[2]
                else:
                    off, s = flat_aff[pkey[ti]]
                    uvpx = off + r["uv"] * s
                poly.append((vi_, uvpx, r))
            P3 = np.array([vpos[q[0]] for q in poly])
            if len(poly) < 3 or _poly_area3(P3) < 1e-9:
                continue
            out_polys.append((poly, ti, wflag))
            n_pieces += 1
            for vi_, _uv, r in poly:
                if r["key"][0] == "e":
                    (ea, eb), tt = r["edge_t"]
                    edge_pts.setdefault((ea, eb), {})[round(tt, 7)] = vi_
    # -- decal strips (sill drips, door thresholds): separate quads, never welded ---------
    strips = []
    LAST_STRIPS["plan"] = []
    if wctx is not None:
        strips = _plan_strips(wctx, Vw, tris, fpart, part_name, weather, ground_band)
        # r4/tex 2026-11-20: the plan the strip gate judges (audit_strips, on the punched mesh after the ladder)
        names = getattr(strips, "names", None)
        names = names if names is not None and len(names) == len(strips) else [None] * len(strips)
        LAST_STRIPS["plan"] = [{"rule": rule, "part": nm, "host": part_name(int(fpart[ti_h])), "wkey": wctx.wkey[ti_h],
                                "quad": np.array(q, np.float64), "n": np.array(wctx.n[ti_h], np.float64),
                                "offset": float(weather.strip_offset)} for (q, ti_h, rule), nm in zip(strips, names)]
        Minv = np.linalg.inv(Mw)
        for sid, (Pw4, ti_h, rule) in enumerate(strips):
            Ph = Vw[list(tris[ti_h])]
            aff = _affine_tile(Ph, tuv[ti_h])
            if aff is None:
                continue
            p0, u0, Aff = aff
            Ul = np.array([u0 + Aff @ (q - p0) for q in Pw4])
            Pl = (np.c_[Pw4, np.ones(len(Pw4))] @ Minv.T)[:, :3]
            recs = [{"uv": Ul[j].copy(), "p": Pl[j].copy(), "on": frozenset(), "key": ("s", sid, j)}
                    for j in range(len(Pw4))]
            pcs, _sl = tile_pieces(recs, Ul, ti_h, keys[int(fmat[ti_h])], False)
            rect = tiles[wctx.wkey[ti_h]]["rect_px"]
            for pc, cell in pcs:
                poly = []
                for r in pc:
                    if r.get("key") is None:
                        r["key"] = ("s", sid, round(float(r["uv"][0]), 7), round(float(r["uv"][1]), 7))
                    fr = np.clip(r["uv"] - np.asarray(cell), 0.0, 1.0)
                    poly.append((vid(r["key"], r["p"]), np.array((rect[0], rect[1])) + fr * rect[2], r))
                P3 = np.array([vpos[q[0]] for q in poly])
                if len(poly) < 3 or _poly_area3(P3) < 1e-9:
                    continue
                out_polys.append((poly, ti_h, 2))
            wcount[rule] = wcount.get(rule, 0) + 1
    # -- T-junctions: insert every split point of an original edge into every polygon
    #    edge lying on that original edge ----------------------------------------------
    for (ea, eb), d in edge_pts.items():
        d[0.0] = vreg[("o", ea)] if ("o", ea) in vreg else None
        d[1.0] = vreg[("o", eb)] if ("o", eb) in vreg else None
    n_ins = 0
    n_tj_skip = 0
    final = []
    for poly, ti, wflag in out_polys:
        if is_label[ti] or wflag == 2:
            final.append(([(q[0], q[1]) for q in poly], ti, wflag))
            continue
        newp = []
        gpoly = any(part_name(int(fpart[ti])).startswith(g) for g in ground_prefixes)
        n = len(poly)
        for i in range(n):
            vi_, uvp, r = poly[i]
            vj, uvq, s = poly[(i + 1) % n]
            newp.append((vi_, uvp))
            ce = _edge_common(r, s)
            if ce is None:
                continue
            tp = _t_of(r, ce, V); tq = _t_of(s, ce, V)
            pts = edge_pts.get(ce)
            if not pts:
                continue
            lo_, hi_ = min(tp, tq), max(tp, tq)
            mids = sorted((t, v) for t, v in pts.items() if v is not None and lo_ + 1e-6 < t < hi_ - 1e-6
                          and v != vi_ and v != vj)
            if tq < tp:
                mids = mids[::-1]
            zw = lambda q: zfun(vpos[q])
            on_ground_edge = max(abs(zw(vi_)), abs(zw(vj))) <= 1e-5
            for t, v in mids:
                if gpoly and not on_ground_edge and zw(v) <= ground_band + 1e-4:
                    n_tj_skip += 1
                    continue
                f = (t - tp) / (tq - tp)
                newp.append((v, uvp + (uvq - uvp) * f))
                n_ins += 1
        final.append((newp, ti, wflag))
    # -- build the new mesh -------------------------------------------------------------
    new = bpy.data.meshes.new(me.name + "_tiled")
    nv = len(vpos)
    new.vertices.add(nv)
    new.vertices.foreach_set("co", np.array(vpos, np.float32).ravel())
    loop_tot = np.array([len(p) for p, _t, _w in final], np.int32)
    loop_start = np.concatenate([[0], np.cumsum(loop_tot)[:-1]]).astype(np.int32)
    lv = np.array([q[0] for p, _t, _w in final for q in p], np.int32)
    luv = np.array([q[1] for p, _t, _w in final for q in p], np.float64) / A
    new.loops.add(len(lv))
    new.loops.foreach_set("vertex_index", lv)
    new.polygons.add(len(final))
    new.polygons.foreach_set("loop_start", loop_start)
    new.polygons.foreach_set("loop_total", loop_tot)
    src = np.array([ti for _p, ti, _w in final], np.int64)
    wfl = np.array([w for _p, _t, w in final], np.int32)
    new.update(calc_edges=True)
    lay = new.uv_layers.new(name=cs2_uv.UNIQUE_LAYER)
    cs2_uv.set_loop_uvs(lay, luv)
    for name_, (dt, arr) in fattr.items():
        at = new.attributes.get(name_) or new.attributes.new(name_, dt, "FACE")
        at.data.foreach_set("value", arr[src])
    km = new.attributes.new("cs2ts_mat", "INT", "FACE")
    km.data.foreach_set("value", fmat[src].astype(np.int32))
    kw = new.attributes.new("cs2ts_w", "INT", "FACE")
    kw.data.foreach_set("value", wfl)
    if is_strip.any():                          # T70: strip faces (strip_stats). Never on a flag-off build
        ks = new.attributes.new("cs2ts_strip", "INT", "FACE")
        ks.data.foreach_set("value", is_strip[src].astype(np.int32))
    for k_, v_ in me.items():
        new[k_] = v_
    old = obj.data
    obj.data = new
    bpy.data.meshes.remove(old)
    new.name = obj.name
    # triangulate (collinear T-junction points make n-gons, and the export triangulates anyway)
    bm = bmesh.new(); bm.from_mesh(new)
    lab_l = bm.faces.layers.int.get("part")
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if not (lab_l is not None and any(
        part_name(f[lab_l]).startswith(pre) for pre in label_prefixes))],
        quad_method="BEAUTY", ngon_method="BEAUTY")
    deg = [f for f in bm.faces if f.calc_area() < 1e-10]
    if deg:
        bmesh.ops.delete(bm, geom=deg, context="FACES")
    bm.to_mesh(new); bm.free()
    new.update()
    cs2_asset.shade_by_angle(obj, 66.0, weighted=True)
    wn = np.zeros(len(new.polygons), np.int32)
    new.attributes["cs2ts_w"].data.foreach_get("value", wn)
    extra = {}
    if srep is not None:
        sn = np.zeros(len(new.polygons), np.int32)
        new.attributes["cs2ts_strip"].data.foreach_get("value", sn)
        extra["strip"] = dict(srep, tris_in=int(is_strip.sum()), tris_out=int(sn.sum()),
                              strip_prefixes=list(strip_prefixes), seg_m=strip_seg_m)
    return dict(extra, **{"tris_before": int(n_tris0), "tris_after": int(len(new.polygons)), "sliced_tris": int(n_sliced),
            "pieces": int(n_pieces), "tjunction_inserts": int(n_ins), "verts": int(len(new.vertices)),
            "label_rects": {p: {"origin_px": [int(v) for v in L["origin"]], "size_px": list(L["size"]),
                                "ppm": round(float(L["ppm"]), 1), "key": L["key"]} for p, L in label_map.items()},
            "label_rect": [int(LX), int(LY), int(LW), int(LH)],
            "degenerate_removed": len(deg), "ground_cuts_skipped": n_ground_skip[0],
            "ground_tjunctions_left": n_tj_skip, "patch_shift": n_shift,
            "flat_detail_tris": int(is_flatp.sum()), "flat_prefixes": list(flat_prefixes),
            "weather": None if weather is None else {
                "level": int(weather.level), "band_cut_tris": int(n_band[0]), "pieces_by_rule": wcount,
                "strips": len(strips), "tris_weathered": int((wn == 1).sum()), "tris_strips": int((wn == 2).sum())}})


def _plan_strips(wctx, Vw, tris, fpart, part_name, R, ground_band):
    """[(world quad (4,3) CCW seen from outside, host tri index, rule)] for sill drips and
    door thresholds. A strip is kept only when every corner has its host plane right behind
    (below) it, so it never overhangs an edge. The list's .names holds each strip's sill part (None for a threshold),
    for the strip gate (audit_strips)."""
    from mathutils import Vector
    bvh = wctx.bvh
    out = _Strips()
    by_part = {}
    for i, p in enumerate(fpart):
        by_part.setdefault(int(p), []).append(i)

    def pts_of(idx):
        return np.concatenate([Vw[list(tris[i])] for i in idx])

    def frame(P):
        H = P[:, :2] - P[:, :2].mean(0)
        C = np.cov(H.T) if len(H) > 2 else np.eye(2)
        w, v = np.linalg.eigh(C)
        L = np.array((v[0, 1], v[1, 1], 0.0)); L /= np.linalg.norm(L)
        T = np.array((-L[1], L[0], 0.0))
        return L, T

    def host_at(q, d, maxd, want):
        loc, nrm, idx, dist = bvh.ray_cast(Vector(tuple(q)), Vector(tuple(d)), maxd)
        if loc is None or idx is None or not want(idx):
            return None
        return np.array(loc), idx

    if R.sill_drips:
        skip = tuple(getattr(R, "drip_skip", ()) or ())
        for p, idx in sorted(by_part.items()):
            nm = part_name(p)
            if not nm.startswith("sill_") or (skip and nm.startswith(skip)):
                continue
            P = pts_of(idx)
            L, T = frame(P)
            c = P.mean(0)
            hl = 0.5 * float(np.ptp(P @ L))
            zb = float(P[:, 2].min())
            if zb - R.drip_h < 0.3 or hl < 0.25:
                continue
            want = lambda j: wctx.wall[j] and wctx.wkey[j] is not None
            hit = None
            for sgn in (1, -1):
                q = c.copy(); q[2] = zb - 0.10
                h = host_at(q, T * sgn, 0.6, want)
                if h is not None and (hit is None or np.linalg.norm(h[0] - q) < np.linalg.norm(hit[0] - q)):
                    hit = (h[0], h[1], sgn)
            if hit is None:
                continue
            loc, ti_h, sgn = hit
            nrm_h = wctx.n[ti_h]
            out_dir = -T * sgn
            if float(np.dot(nrm_h, out_dir)) < 0.9:
                continue
            a = hl - 0.06
            w0 = loc + out_dir * R.strip_offset
            z0, z1 = zb - R.drip_h, zb - 0.005
            corners = [w0 - L * a, w0 + L * a]
            quad = [np.array((c_[0], c_[1], z)) for c_, z in ((corners[0], z0), (corners[1], z0),
                                                              (corners[1], z1), (corners[0], z1))]
            ok = True
            for q in quad:
                h = host_at(q, -out_dir, 0.06, lambda j: abs(float(np.dot(wctx.n[j], nrm_h))) > 0.99)
                if h is None:
                    ok = False
                    break
            if not ok:
                continue
            quad = np.array(quad)
            if float(np.dot(np.cross(quad[1] - quad[0], quad[2] - quad[0]), out_dir)) < 0:
                quad = quad[::-1]
            out.append((quad, ti_h, "sill_drip"))
            out.names.append(nm)
    if R.thresholds:
        doors = [(p, idx) for p, idx in sorted(by_part.items()) if part_name(p).startswith("door_")]
        groups = []
        for p, idx in doors:
            P = pts_of(idx)
            lo, hi = P.min(0), P.max(0)
            for g in groups:
                if np.all(lo - 0.3 <= g[1]) and np.all(hi + 0.3 >= g[0]):
                    g[0] = np.minimum(g[0], lo); g[1] = np.maximum(g[1], hi); g[2].append(P)
                    break
            else:
                groups.append([lo, hi, [P]])
        floor_ok = lambda j: (wctx.n[j, 2] > 0.8 and wctx.wkey[j] is not None
                              and _bt(W_CLASS, base_key(wctx.wkey[j])) in ("deck", "concrete", "paver", "stone"))
        for lo, hi, Ps in groups:
            P = np.concatenate(Ps)
            L, T = frame(P)
            c = P.mean(0)
            hl = 0.5 * float(np.ptp(P @ L)) + 0.15
            zb = float(P[:, 2].min())
            found = []
            for sgn in (1, -1):
                q = c + T * sgn * 0.6; q[2] = zb + 0.3
                h = host_at(q, np.array((0, 0, -1.0)), 0.7, floor_ok)
                if h is not None and abs(h[0][2] - zb) < 0.35:
                    found.append((sgn, h))
            if len(found) != 1:
                continue
            sgn, (loc, ti_h) = found[0]
            zf = max(float(loc[2]) + R.strip_offset, ground_band + 0.014)
            cT = float(np.dot(c, T))
            base_pt = c - T * (np.dot(c, T) - cT)
            depth = R.threshold_d
            for _try in range(2):
                q0 = base_pt + T * sgn * 0.05
                q1 = base_pt + T * sgn * (0.05 + depth)
                quad = [q0 - L * hl, q0 + L * hl, q1 + L * hl, q1 - L * hl]
                quad = [np.array((q[0], q[1], zf)) for q in quad]
                ok = all(host_at(np.array((q[0], q[1], zf + 0.02)), np.array((0, 0, -1.0)), 0.2,
                                 lambda j: wctx.n[j, 2] > 0.8) is not None for q in quad)
                if ok:
                    break
                depth = 0.55
            if not ok:
                continue
            quad = np.array(quad)
            if np.cross(quad[1] - quad[0], quad[2] - quad[0])[2] < 0:
                quad = quad[::-1]
            out.append((quad, ti_h, "threshold"))
            out.names.append(None)
    return out


class _Strips(list):
    """_plan_strips' result: [(quad, host tri, rule)] with .names, each strip's source part (the sill; None for a
    threshold)."""

    def __init__(self):
        super().__init__()
        self.names = []


# ---------------------------------------------------------------------------------------------------------------------
# A DRIP STRIP LIES ON ITS WALL (r4/tex, 2026-11-20). _plan_strips checks a strip's four corners only; between them L3's
# Mass B gable strip ran off the shingle gable onto the boards below (critic batch 5; drip_skip since cc860caf).
# audit_strips judges every sill-drip strip of the accepted weather level on the built LOD0 (tile_mesh's output with the
# window holes punched; the strips themselves are no wall): rays on a grid over the strip (rows STRIP_STEP_M apart over
# its full height, columns at most STRIP_COL_M apart, the end ones 2 cm in) look STRIP_REACH_M behind its face for the
# host wall: a face parallel to the host (|cos| >= 0.99), on the host's swatch (swatch_key "~w", aliases resolved), at
# the host plane (strip_offset +- STRIP_PLANE_TOL_M). Nothing there is "air" (the strip floats: a window hole, a wall
# that ends, a recess); anything else is an overrun (another key, another plane, a face at an angle). A strip fails when
# one column has more than STRIP_TOL_M of either. A strip that ends mid-wall is NOT judged here (that is drip_skip's
# call, by frame). STRIP_AUDIT_MODE "raise" (the default) fails the build on a failing strip STRIP_ALLOW does not list;
# "report" prints each as a [strips] WARN line and goes on (the triage run). STRIP_ALLOW holds the accepted ones,
# (building key, sill part prefix, one-line reason[, flag]); a listed strip is reported under "allowed", never passed
# silently. The flag (STRIP_ALLOW_FLAGS, default "any") is the texture-pass state the entry holds for: "off" for shipped
# geometry the pass fixes (recipe.texpass drip_skip), so the same strip in a pass build still raises. lodge.py runs it
# after the weather ladder with the pass from its args (a direct lodge.run does not register it; texpass_version() is
# the fallback).
# ---------------------------------------------------------------------------------------------------------------------
STRIP_AUDIT_MODE = "raise"
STRIP_ALLOW_FLAGS = ("off", "v1", "any")
STRIP_ALLOW = (
    # (building key, sill part prefix, reason[, flag "off" | "v1" | "any" (default)])
    ("L1", "sill_ParkC", "hidden: x 0..0.9 runs inside the entry canopy's metal roof where it meets the wall"),
    ("L2", "sill_aE", "shipped geometry; fixed under v1 by drip_skip (off the shake gable onto the boards)", "off"),
    ("L2", "sill_aW", "shipped geometry; fixed under v1 by drip_skip (off the shake gable onto the boards)", "off"),
    ("L3", "sill_bSa", "shipped geometry; fixed under v1 by drip_skip (off the shake gable onto the boards)", "off"),
    ("L4", "sill_ubf1", "hidden: its top 0.07 m on the walnut lies inside the belt trim_ubelt (0.10 m proud)", "off"),
    ("P2", "sill_hqw", "hidden: its bottom 0.1 m on the floor edge lies in and under the porch deck"),
)
STRIP_STEP_M = 0.025         # sample rows over the strip's height
STRIP_COL_M = 0.10           # widest gap between sample columns
STRIP_REACH_M = 0.04         # how far behind the strip's face a ray looks (the host plane sits strip_offset behind)
STRIP_PLANE_TOL_M = 0.01     # the host plane's depth tolerance
STRIP_TOL_M = 0.0            # off-wall length one sample column may have
LAST_STRIPS = {"plan": []}   # tile_mesh's last strip plan (audit_strips' default input)
LAST_STRIP_AUDIT = {}


def _strip_allow(building, part, texpass):
    """The STRIP_ALLOW reason for this sill's strip under texture pass `texpass` ("off" / "v1"), else None."""
    for e in STRIP_ALLOW:
        flag = e[3] if len(e) > 3 else "any"
        if e[0] == building and part and part.startswith(e[1]) and flag in ("any", texpass):
            return e[2]
    return None


def audit_strips(obj, keys, layout, building, texpass=None, plan=None):
    """The strip gate (see the block comment) on `obj`, the built LOD0, for the sill-drip strips of `plan` (default
    LAST_STRIPS["plan"], the last tile_mesh call's; `keys` its sorted keys, `layout` its sheet layout). Returns
    {"building", "texpass", "strips", "judged", "hits", "allowed" (+ "reason")}, one row per strip: {"part" (the sill),
    "host", "wkey", "z", "width_m", "center", "air_m", "over_m" (the worst column's), "behind" {what: samples},
    "cols_off", "off_at_m"}. Raises in STRIP_AUDIT_MODE "raise" on a hit STRIP_ALLOW does not list for this pass
    (`texpass`, default texpass_version())."""
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    bad = [e for e in STRIP_ALLOW if len(e) not in (3, 4) or (len(e) == 4 and e[3] not in STRIP_ALLOW_FLAGS)]
    if bad:
        raise ValueError(f"STRIP_ALLOW: entries need (building, sill prefix, reason[, flag in {STRIP_ALLOW_FLAGS}]): "
                         f"{bad}")
    texpass = (texpass_version() if texpass is None else texpass) or "off"
    rows = [r for r in (LAST_STRIPS["plan"] if plan is None else plan) if r["rule"] == "sill_drip"]
    judged, hits, allowed = [], [], []
    if rows:
        me = obj.data
        n = len(me.polygons)
        co = np.zeros(len(me.vertices) * 3); me.vertices.foreach_get("co", co)
        M = np.array(obj.matrix_world)
        V = co.reshape(-1, 3) @ M[:3, :3].T + M[:3, 3]
        lt = np.zeros(n, np.int32); me.polygons.foreach_get("loop_total", lt)
        ls = np.zeros(n, np.int32); me.polygons.foreach_get("loop_start", ls)
        lv = np.zeros(len(me.loops), np.int32); me.loops.foreach_get("vertex_index", lv)
        mi = np.zeros(n, np.int32); me.attributes["cs2ts_mat"].data.foreach_get("value", mi)
        wf = np.zeros(n, np.int32); me.attributes["cs2ts_w"].data.foreach_get("value", wf)
        keep = np.flatnonzero(wf != 2)                  # the strips themselves are no wall
        polys = [[int(v) for v in lv[ls[i]: ls[i] + lt[i]]] for i in keep]
        bvh = BVHTree.FromPolygons([tuple(v) for v in V], polys, all_triangles=False)
        nrm = np.zeros((len(polys), 3))
        for j, pv in enumerate(polys):
            P = V[pv]
            s = np.zeros(3)
            for k in range(1, len(P) - 1):
                s += np.cross(P[k] - P[0], P[k + 1] - P[0])
            L = np.linalg.norm(s)
            if L > 1e-12:
                nrm[j] = s / L
        sw = [swatch_key(layout, keys[int(mi[i])], weathered=True) for i in keep]
        for r in rows:
            q = np.asarray(r["quad"], np.float64)
            nh = np.asarray(r["n"], np.float64)
            z0, z1 = float(q[:, 2].min()), float(q[:, 2].max())
            lo, hi = q[q[:, 2] < 0.5 * (z0 + z1)], q[q[:, 2] >= 0.5 * (z0 + z1)]
            if float(np.dot(hi[1] - hi[0], lo[1] - lo[0])) < 0:
                hi = hi[::-1]
            wid, hgt = float(np.linalg.norm(lo[1] - lo[0])), z1 - z0
            nr = max(1, int(round(hgt / STRIP_STEP_M)))
            nc = max(3, int(math.ceil(max(wid - 0.04, 0.0) / STRIP_COL_M)) + 1)
            e = min(0.02 / wid, 0.5) if wid > 1e-6 else 0.5
            depth = 0.004 + float(r.get("offset", 0.012))
            air, over, behind = np.zeros(nc), np.zeros(nc), {}
            us = np.linspace(e, 1.0 - e, nc)
            ax = (lo[1] - lo[0]) / max(wid, 1e-9)
            jit = (np.zeros(3), 0.001 * ax + (0.0, 0.0, 0.0007), -0.001 * ax - (0.0, 0.0, 0.0007))
            for ci, u in enumerate(us):
                b, t = lo[0] + (lo[1] - lo[0]) * u, hi[0] + (hi[1] - hi[0]) * u
                for v in (np.arange(nr) + 0.5) / nr:
                    p = b + (t - b) * v + nh * 0.004
                    for dp in jit:                  # a ray on a cut line can slip between two faces: retry 1 mm off
                        _loc, _n, j, d = bvh.ray_cast(Vector(tuple(p + dp)), Vector(tuple(-nh)), 0.004 + STRIP_REACH_M)
                        if j is not None:
                            break
                    if j is None:
                        what = "air"
                    elif abs(float(np.dot(nrm[j], nh))) < 0.99:
                        what = f"angle:{sw[j]}"
                    elif sw[j] != r["wkey"]:
                        what = str(sw[j])
                    elif abs(d - depth) > STRIP_PLANE_TOL_M:
                        what = f"plane:{sw[j]}"
                    else:
                        continue
                    behind[what] = behind.get(what, 0) + 1
                    (air if what == "air" else over)[ci] += hgt / nr
            rec = {"part": r.get("part"), "host": r.get("host"), "wkey": r["wkey"], "z": [round(z0, 3), round(z1, 3)],
                   "width_m": round(wid, 3), "center": [round(float(x), 3) for x in q.mean(0)],
                   "air_m": round(float(air.max()), 3), "over_m": round(float(over.max()), 3),
                   "behind": dict(sorted(behind.items())), "cols_off": f"{int(((air + over) > 1e-9).sum())}/{nc}",
                   "off_at_m": [round(float(us[k] * wid), 3) for k in np.flatnonzero((air + over) > 1e-9)]}
            judged.append(rec)
            if float((air + over).max()) <= STRIP_TOL_M + 1e-9:
                continue
            why = _strip_allow(building, rec["part"], texpass)
            (allowed if why else hits).append(dict(rec, reason=why) if why else rec)
    out = {"building": building, "texpass": texpass, "strips": len(rows), "judged": judged, "hits": hits,
           "allowed": allowed}
    LAST_STRIP_AUDIT.clear()
    LAST_STRIP_AUDIT.update(out)

    def line(h):
        return (f"{h['part']} on {h['host']} ({h['wkey']}): {h['air_m']} m in the air, {h['over_m']} m over "
                f"{', '.join(k for k in h['behind'] if k != 'air') or '-'} ({h['cols_off']} columns), z {h['z'][0]}.."
                f"{h['z'][1]}, at {h['center']}")
    for a in allowed:
        print(f"[strips] allowed {building} (texpass {texpass}): {line(a)} ({a['reason']})")
    if hits and STRIP_AUDIT_MODE == "raise":
        raise RuntimeError(f"strips {building} (texpass {texpass}): {len(hits)} sill-drip strip(s) off their host wall "
                           f"(cs2_tilesheet.audit_strips; skip it with recipe.texpass drip_skip, or list an accepted "
                           f"one in STRIP_ALLOW with its reason and pass flag): "
                           + "; ".join(line(h) for h in hits[:12]))
    for h in hits:
        print(f"[strips] WARN {building} (texpass {texpass}): {line(h)}")
    print(f"[strips] gate {building} (texpass {texpass}): {len(rows)} sill drips, {len(hits)} off their wall, "
          f"{len(allowed)} allowed")
    return out


def _poly_area3(P):
    s = np.zeros(3)
    for i in range(1, len(P) - 1):
        s += np.cross(P[i] - P[0], P[i + 1] - P[0])
    return 0.5 * float(np.linalg.norm(s))


def _t_on(rec, ea, eb, V):
    """parameter of a record along original edge (ea, eb): 0 at ea, 1 at eb."""
    k = rec["key"]
    if k is not None and k[0] == "o":
        return 0.0 if k[1] == ea else 1.0
    if rec.get("edge_t") is not None:
        return rec["edge_t"][1]
    d = V[eb] - V[ea]
    return float(np.dot(rec["p"] - V[ea], d) / max(np.dot(d, d), 1e-18))


def _edge_common(r, s):
    c = r["on"] & s["on"]
    if not c:
        return None
    return sorted(c)[0]


def _t_of(rec, edge, V):
    return _t_on(rec, edge[0], edge[1], V)


# ======================================================================================
# Measurement
# ======================================================================================

def _wq(x, w):
    o = np.argsort(x); xs, ws = x[o], w[o]; c = np.cumsum(ws) / ws.sum()
    return lambda f: float(xs[min(np.searchsorted(c, f), len(xs) - 1)])


def face_ppm(obj, A, keys, mat_attr="cs2ts_mat", uv_layer=None, mat_index=None, split_weather=False):
    """{key: {p10, p50, p90, area_m2, n}} shipped px/m per material on `uv_layer`. With
    split_weather the weathered pieces / strips report under "<key>~w"."""
    me = obj.data
    lay = me.uv_layers[uv_layer] if uv_layer else (me.uv_layers.get(cs2_uv.UNIQUE_LAYER) or me.uv_layers.active)
    uv = cs2_uv.loop_uvs(lay)
    co = np.empty(len(me.vertices) * 3, np.float32); me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3).astype(np.float64)
    M = np.array(obj.matrix_world)
    co = co @ M[:3, :3].T
    if mat_index is None:
        mat_index = np.zeros(len(me.polygons), np.int32)
        me.attributes[mat_attr].data.foreach_get("value", mat_index)
    wfl = np.zeros(len(me.polygons), np.int32)
    if split_weather and me.attributes.get("cs2ts_w") is not None:
        me.attributes["cs2ts_w"].data.foreach_get("value", wfl)
    out = {}
    ppm = np.zeros(len(me.polygons)); area = np.zeros(len(me.polygons))
    for p in me.polygons:
        vs = [me.loops[i].vertex_index for i in range(p.loop_start, p.loop_start + p.loop_total)]
        ls = list(range(p.loop_start, p.loop_start + p.loop_total))
        a3 = 0.0; au = 0.0
        for i in range(1, len(vs) - 1):
            a3 += 0.5 * np.linalg.norm(np.cross(co[vs[i]] - co[vs[0]], co[vs[i + 1]] - co[vs[0]]))
            d1 = uv[ls[i]] - uv[ls[0]]; d2 = uv[ls[i + 1]] - uv[ls[0]]
            au += 0.5 * abs(d1[0] * d2[1] - d1[1] * d2[0])
        area[p.index] = a3
        ppm[p.index] = A * math.sqrt(au / a3) if a3 > 1e-9 else 0.0
    for k in sorted(set(int(x) for x in mat_index)):
        for wsel, suf in ((wfl == 0, ""), (wfl > 0, W_SUFFIX)):
            sel = (mat_index == k) & (area > 1e-9) & wsel
            if not sel.any():
                continue
            q = _wq(ppm[sel], area[sel])
            out[keys[k] + suf] = {"p10": round(q(0.1), 1), "p50": round(q(0.5), 1), "p90": round(q(0.9), 1),
                                  "area_m2": round(float(area[sel].sum()), 1), "faces": int(sel.sum())}
    return out


def strip_stats(obj, A, keys, mat_attr="cs2ts_mat", strip_attr="cs2ts_strip"):
    """T70: {key: {across_p50, across_p10, along_p10, along_p50, area_m2, faces}} of the strip faces. The
    geometric-mean face_ppm hides the 1:10 anisotropy, so this splits the UV Jacobian of every face into
    its singular values: across = the larger (the band's px/m), along = the smaller (grain stretch)."""
    me = obj.data
    if me.attributes.get(strip_attr) is None:
        return {}
    uv = cs2_uv.loop_uvs(me.uv_layers[cs2_uv.UNIQUE_LAYER]) * A
    co = np.empty(len(me.vertices) * 3, np.float32); me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3).astype(np.float64) @ np.array(obj.matrix_world)[:3, :3].T
    mi = np.zeros(len(me.polygons), np.int32); me.attributes[mat_attr].data.foreach_get("value", mi)
    sf = np.zeros(len(me.polygons), np.int32); me.attributes[strip_attr].data.foreach_get("value", sf)
    acc = {}
    for p in me.polygons:
        if not sf[p.index]:
            continue
        ls = list(range(p.loop_start, p.loop_start + p.loop_total))
        vs = [me.loops[i].vertex_index for i in ls]
        e1, e2 = co[vs[1]] - co[vs[0]], co[vs[2]] - co[vs[0]]
        a3 = 0.5 * float(np.linalg.norm(np.cross(e1, e2)))
        if a3 < 1e-9:
            continue
        x = e1 / np.linalg.norm(e1)
        y = e2 - x * (e2 @ x); y /= max(np.linalg.norm(y), 1e-12)
        E = np.array([[e1 @ x, e2 @ x], [e1 @ y, e2 @ y]])
        U = np.stack([uv[ls[1]] - uv[ls[0]], uv[ls[2]] - uv[ls[0]]], 1)
        J = U @ np.linalg.inv(E)
        sv = np.linalg.svd(J, compute_uv=False)
        acc.setdefault(keys[int(mi[p.index])], []).append((sv[0], sv[1], a3))
    out = {}
    for k, rows in sorted(acc.items()):
        r = np.array(rows)
        qa, qb = _wq(r[:, 0], r[:, 2]), _wq(r[:, 1], r[:, 2])
        out[k] = {"across_p10": round(qa(0.1), 1), "across_p50": round(qa(0.5), 1),
                  "along_p10": round(qb(0.1), 1), "along_p50": round(qb(0.5), 1),
                  "area_m2": round(float(r[:, 2].sum()), 1), "faces": len(rows)}
    return out


def strip_part_sites(obj, strip_attr="cs2ts_strip"):
    """T70: {part: {c: centroid, n: outward horizontal normal of its biggest face, area_m2, len_m}} of every
    strip part (world frame of `obj`), so previews and reviews can aim at a named trim."""
    me = obj.data
    if me.attributes.get(strip_attr) is None:
        return {}
    table = json.loads(me[cs2_asset.PART_TABLE_PROP])
    n = len(me.polygons)
    sf = np.zeros(n, np.int32); me.attributes[strip_attr].data.foreach_get("value", sf)
    pa = np.zeros(n, np.int32); me.attributes["part"].data.foreach_get("value", pa)
    M = np.array(obj.matrix_world)
    acc = {}
    for p in me.polygons:
        if not sf[p.index]:
            continue
        nm = table[pa[p.index] - 1] if 1 <= pa[p.index] <= len(table) else ""
        c = M[:3, :3] @ np.array(p.center[:]) + M[:3, 3]
        nn = M[:3, :3] @ np.array(p.normal[:])
        d = acc.setdefault(nm, {"ca": np.zeros(3), "a": 0.0, "pts": [], "best": (0.0, None)})
        d["ca"] += c * p.area; d["a"] += p.area
        d["pts"].append(c)
        if abs(nn[2]) < 0.6 and p.area > d["best"][0]:
            d["best"] = (p.area, nn)
    out = {}
    for nm, d in sorted(acc.items()):
        P = np.array(d["pts"])
        nn = d["best"][1]
        h = (0.0, 0.0) if nn is None else tuple(nn[:2] / max(np.linalg.norm(nn[:2]), 1e-9))
        out[nm] = {"c": [round(float(v), 3) for v in d["ca"] / max(d["a"], 1e-9)], "n": [round(v, 3) for v in h],
                   "area_m2": round(d["a"], 2), "len_m": round(float(np.ptp(P, axis=0).max()), 2)}
    return out


def bc7_mb(A, maps=4):
    """Raw BC7 with a full mip chain: 1 byte / texel x 4/3."""
    return round(A * A * 4.0 / 3.0 * maps / 1e6, 2)


def mask_stats(obj, maskmap_path, keys, mat_attr="cs2ts_mat", mat_index=None, uv_layer=None):
    """{key: {A_mean, A_p10, A_p50, A_p90, metal_mean, area_m2}}: the shipped MaskMap sampled at
    each triangle's centroid UV (3D-area weighted, so overlapped UVs count per use)."""
    me = obj.data
    img = K._load_raw(maskmap_path)
    H, W = img.shape[:2]
    lay = me.uv_layers[uv_layer] if uv_layer else (me.uv_layers.get(cs2_uv.UNIQUE_LAYER) or me.uv_layers.active)
    uv = cs2_uv.loop_uvs(lay)
    co = np.empty(len(me.vertices) * 3, np.float32); me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3).astype(np.float64)
    if mat_index is None:
        mat_index = np.zeros(len(me.polygons), np.int32)
        me.attributes[mat_attr].data.foreach_get("value", mat_index)
    acc = {}
    for p in me.polygons:
        ls = list(range(p.loop_start, p.loop_start + p.loop_total))
        vs = [me.loops[i].vertex_index for i in ls]
        for i in range(1, len(vs) - 1):
            a3 = 0.5 * np.linalg.norm(np.cross(co[vs[i]] - co[vs[0]], co[vs[i + 1]] - co[vs[0]]))
            if a3 <= 1e-9:
                continue
            c = (uv[ls[0]] + uv[ls[i]] + uv[ls[i + 1]]) / 3.0
            x = int(np.clip(c[0] * W, 0, W - 1)); y = int(np.clip(c[1] * H, 0, H - 1))
            acc.setdefault(int(mat_index[p.index]), []).append((img[y, x, 3], img[y, x, 0], a3))
    out = {}
    for k, rows in sorted(acc.items()):
        r = np.array(rows)
        a, m, w = r[:, 0], r[:, 1], r[:, 2]
        q = _wq(a, w)
        out[keys[k]] = {"A_mean": round(float((a * w).sum() / w.sum()), 3), "A_p10": round(q(0.1), 3),
                        "A_p50": round(q(0.5), 3), "A_p90": round(q(0.9), 3),
                        "metal_mean": round(float((m * w).sum() / w.sum()), 3),
                        "area_m2": round(float(w.sum()), 1)}
    return out


def ctl_rgb_stats(obj, ctl_path, keys, mat_attr="cs2ts_mat"):
    """{key: [R, G, B] area-weighted means}: the composed ControlMask at each triangle's centroid UV (T89 gate: every
    key draws exactly its slot, mask_stats only reads R)."""
    me = obj.data
    img = K._load_raw(ctl_path)
    H, W = img.shape[:2]
    lay = me.uv_layers.get(cs2_uv.UNIQUE_LAYER) or me.uv_layers.active
    uv = cs2_uv.loop_uvs(lay)
    co = np.empty(len(me.vertices) * 3, np.float32); me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3).astype(np.float64)
    mi = np.zeros(len(me.polygons), np.int32)
    me.attributes[mat_attr].data.foreach_get("value", mi)
    acc = {}
    for p in me.polygons:
        ls = list(range(p.loop_start, p.loop_start + p.loop_total))
        vs = [me.loops[i].vertex_index for i in ls]
        for i in range(1, len(vs) - 1):
            a3 = 0.5 * np.linalg.norm(np.cross(co[vs[i]] - co[vs[0]], co[vs[i + 1]] - co[vs[0]]))
            if a3 <= 1e-9:
                continue
            c = (uv[ls[0]] + uv[ls[i]] + uv[ls[i + 1]]) / 3.0
            x = int(np.clip(c[0] * W, 0, W - 1)); y = int(np.clip(c[1] * H, 0, H - 1))
            acc.setdefault(int(mi[p.index]), []).append((*img[y, x, :3], a3))
    out = {}
    for k, rows in sorted(acc.items()):
        r = np.array(rows)
        w = r[:, 3]
        out[keys[k]] = [round(float((r[:, c] * w).sum() / w.sum()), 3) for c in range(3)]
    return out


def weather_stats(obj, keys, mat_attr="cs2ts_mat"):
    """{key: {area_m2, weathered_m2, strip_m2, share}} of the shipped LOD0."""
    me = obj.data
    mi = np.zeros(len(me.polygons), np.int32); me.attributes[mat_attr].data.foreach_get("value", mi)
    wf = np.zeros(len(me.polygons), np.int32); me.attributes["cs2ts_w"].data.foreach_get("value", wf)
    ar = np.zeros(len(me.polygons)); me.polygons.foreach_get("area", ar)
    out = {}
    for k in sorted(set(mi.tolist())):
        s = mi == k
        tot = float(ar[s & (wf != 2)].sum())
        w1 = float(ar[s & (wf == 1)].sum()); w2 = float(ar[s & (wf == 2)].sum())
        if w1 + w2 <= 0:
            continue
        out[keys[k]] = {"area_m2": round(tot, 1), "weathered_m2": round(w1, 1), "strip_m2": round(w2, 1),
                        "share": round(w1 / max(tot, 1e-9), 3)}
    return out


def fill_label_backgrounds(layout, label_rects, margin=6):
    """PROBE layout: give every label rect its host material's mean look before the painter
    runs (a recolor slot keeps its ControlMask, so a painted field still takes the tint)."""
    mp = layout["maps"]
    for pre, L in label_rects.items():
        key = L["key"]
        if key in layout["tiles"]:
            x0, y0, C = layout["tiles"][key]["rect_px"]
            sl = (slice(y0, y0 + C), slice(x0, x0 + C))
        else:
            cx, cy, cell = layout["palette"][key]["rect_px"]
            sl = (slice(cy + 4, cy + cell - 4), slice(cx + 4, cx + cell - 4))
        (ox, oy), (w, h) = L["origin_px"], L["size_px"]
        r = (slice(oy - margin, oy + h + margin), slice(ox - margin, ox + w + margin))
        mp["base"][r[0], r[1], :3] = mp["base"][sl[0], sl[1], :3].reshape(-1, 3).mean(0)
        mp["msk"][r[0], r[1]] = mp["msk"][sl[0], sl[1]].reshape(-1, 4).mean(0)
        mp["ctl"][r[0], r[1]] = np.round(mp["ctl"][sl[0], sl[1]].reshape(-1, 4).mean(0))
        mp["nrm"][r[0], r[1]] = (0.5, 0.5, 1.0)


def check_uv_cells(obj, layout, keys, mat_attr="cs2ts_mat", tol_px=0.51):
    """Every loop of a face must sample inside its key's region (clean or weathered tile
    content square, palette cell or the label rect). Returns {key: n faces outside}."""
    me = obj.data
    A = layout["A"]
    uv = cs2_uv.loop_uvs(me.uv_layers[cs2_uv.UNIQUE_LAYER]) * A
    mi = np.zeros(len(me.polygons), np.int32)
    me.attributes[mat_attr].data.foreach_get("value", mi)
    lr = layout["label_rect"]
    LX, LY = lr[0], lr[1]
    LW = lr[2]; LH = lr[3] if len(lr) > 3 else lr[2]
    alias = layout.get("alias", {})
    bad = {}
    for p in me.polygons:
        key = keys[int(mi[p.index])]
        sk = alias.get(key, key)
        q = uv[p.loop_start:p.loop_start + p.loop_total]
        rects = []
        for kk in (sk, sk + W_SUFFIX, sk + M_SUFFIX):  # T275: "~m" = MOSS_CELL (texpass v1 layout only)
            if kk in layout["tiles"]:
                x0, y0, C = layout["tiles"][kk]["rect_px"]; rects.append((x0, y0, C, C))
        for kk in (key, sk + F_SUFFIX):
            if kk in layout["palette"]:
                x, y, s = layout["palette"][kk]["rect_px"]; rects.append((x, y, s, s))
        if sk in (layout.get("strip") or {}):      # T70: the key's band of the strip cell (guards excluded)
            x0, C, v_lo, v_hi, _ppm, _b = strip_region(layout, sk)
            rects = [(x0, v_lo, C, v_hi - v_lo)]
        rects.append((LX, LY, LW, LH))
        ok = any(((q[:, 0] >= x - tol_px) & (q[:, 0] <= x + w + tol_px) & (q[:, 1] >= y - tol_px)
                  & (q[:, 1] <= y + h + tol_px)).all() for x, y, w, h in rects)
        if not ok:
            bad[key] = bad.get(key, 0) + 1
    return bad


# ======================================================================================
# CLI: compose the family sheet (base swatches + every building's label rect)
#   blender -b --factory-startup --python cs2_tilesheet.py -- compose <sheet_dir> <name>
#       [--A 4096] [--layout rollout] [--repeats key=r,...] [--no-emissive] [--trim v1]
# ======================================================================================

def _cli(argv):
    import argparse
    ap = argparse.ArgumentParser(prog="cs2_tilesheet.py")
    ap.add_argument("cmd", choices=("compose",))
    ap.add_argument("sheet_dir")
    ap.add_argument("name")
    ap.add_argument("--A", type=int, default=SHEET_A)
    ap.add_argument("--layout", default="rollout")
    ap.add_argument("--repeats", default="")
    ap.add_argument("--no-emissive", action="store_true")
    ap.add_argument("--trim", default="off", choices=("off", "v1"))
    a = ap.parse_args(argv)
    reps = {kv.split("=")[0]: int(kv.split("=")[1]) for kv in a.repeats.split(",") if kv}
    lay = build_sheet(a.sheet_dir, a.name, A=a.A, layout=a.layout, repeats=reps, trim=a.trim == "v1")
    ldir = os.path.join(a.sheet_dir + ".aux", "labels")
    labels = sorted(os.path.join(ldir, f) for f in os.listdir(ldir) if f.endswith(".npz")) \
        if os.path.isdir(ldir) else []
    files = write_sheet(lay, emissive=not a.no_emissive, labels=labels)
    os.makedirs(a.sheet_dir + ".aux", exist_ok=True)
    save_layout(lay, os.path.join(a.sheet_dir + ".aux", f"{a.name}.layout.json"))
    print(f"[tilesheet] composed {a.name} ({a.layout}, {a.A}, hash {lay['hash']}) with {len(labels)} "
          f"label rect(s): {files}")


if __name__ == "__main__":
    try:
        _cli(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    except Exception:  # noqa: BLE001
        import traceback
        traceback.print_exc()
        sys.exit(1)
