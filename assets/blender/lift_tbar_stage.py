"""
lift_tbar_stage.py - preview pictures of the T-bar models (lift_tbar.py). Previews only: nothing here is exported.

    blender --background --factory-startup -t 4 --python-exit-code 1 --python assets/blender/lift_tbar_stage.py -- \
            --textures <assets/textures> --out <folder> [--chair <folder of SkiLiftTowerFG8Q>] [--scripts <vanilla scripts>] \
            [--bench <vanilla cache>] [--shots a,b] [--samples 32] [--old <earlier lift_tbar.py>] [--baked <assets/import>]
            [--level 0] [--game-colors] [--steel r,g,b] [--packs <folder>]

--packs writes two files per station for ski_icons_3d.py instead of pictures: the finished station with its maps, the line end
toward +Y as in a cs2_review pack, and one empty bar on the bull wheel.
<station>.blend is for the card, <station>_small.blend for the small transparent picture. They are made for the menu, not as a
record of the model: see the PACK_ constants. The icons (ICON_MODE=card makes <name>Card.png, ICON_MODE=bare <name>.png):
    card  -- <folder>/SkiTBarBaseA.blend <out> SkiTBarBaseStationBuildingCard -156 line=base,y=3.25,z=3.4,lanes=-1.5;1.5,r=0.04
    bare  -- <folder>/SkiTBarBaseA_small.blend <out> SkiTBarBaseStationBuilding -156
    card  -- <folder>/SkiTBarTopA.blend <out> SkiTBarTopStationBuildingCard -143 line=top,y=2.28,z=3.4,lanes=-1.5;1.5,r=0.04
    bare  -- <folder>/SkiTBarTopA_small.blend <out> SkiTBarTopStationBuilding -143

What is real and what is a stand-in
-----------------------------------
- Meshes: the LOD0 meshes of lift_tbar.py. Materials: our scan sets and colors, projected by box. With --baked the pictures show
  the FBX files and the maps of lift_tbar_finish.py instead, at the level of --level.
- Stand-ins: the snow and grass ground, the riders (skier_gear mannequin), the tower numbers, the rope between the towers (the
  game draws its own cable) and the wall lamp (a vanilla prop, a sub-object row later).
- The chair tower is the built FBX with its own maps.

World frame: uphill = +X. The base stands at x 0, turned by 180 degrees. The top station stands at TOP_X, not turned.
"""

import argparse
import math
import os
import sys

import bmesh
import bpy
import mathutils
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset              # noqa: E402
import cs2_liftdress as D    # noqa: E402
import cs2_preview as P      # noqa: E402
import cs2_sheaves as S      # noqa: E402
import lift_tbar as L        # noqa: E402


def _gear():
    """skier_gear without its last line: the file runs its own previews when it is imported."""
    import types
    path = os.path.join(HERE, "skier_gear.py")
    src = open(path, encoding="utf-8").read().rstrip()
    if not src.endswith("\nmain()"):
        raise RuntimeError("skier_gear.py no longer ends with main(): import it directly")
    m = types.ModuleType("skier_gear")
    m.__file__ = path
    exec(compile(src[:-len("main()")], path, "exec"), m.__dict__)
    return m


G = _gear()

GRADE = 0.20
SLOPE_X0, SLOPE_X1 = 4.6, 80.0
T1_X, T2_X, TOP_X = 26.0, 54.0, 84.0
SAG = 0.18
# --packs: station -> where the empty bar hangs on the bull wheel, 0 = straight behind it
PACK_BAR_DEG = {"SkiTBarBaseA": 18.0, "SkiTBarTopA": 225.0}
PACK_STICK_FAT = 0.08           # the stick and its crossbar are this much thicker on every side, to read at menu size
PACK_STICK = (0.58, 0.085, 0.04)  # linear. Stick and crossbar in one red as on the line tile, so the T reads at menu size
PACK_WHEEL = 0.45               # the bull wheel is this much darker than in the game: under the icon light its paint goes white.
PACK_WHEEL_SMALL = 0.8          # The same in the small pack, where it stands before a dark tile
PACK_DRUM = 0.18                # the spring box of the hanger, dark
PACK_WEIGHT_IN = 1.1            # the counterweight of the top station stands this much closer (m), so the wheel can be larger
PACK_LIFT = (92, 99, 109)       # the small pack: no gray paint darker than this, it would vanish on the dark menu tile
SUN_EL = 36.0
WALL_LIGHT = "WallLightShortRange01"      # one variant of the vanilla placeholder WallLightShortRangeRandom01
JACKETS = ((0.75, 0.13, 0.10), (0.08, 0.25, 0.55), (0.90, 0.62, 0.08), (0.10, 0.45, 0.35), (0.35, 0.12, 0.42))

# shot: (scene, eye, target, lens mm at 24 mm sensor height, resolution)
W = (1600, 900)
Q = (1200, 900)
V = (900, 1100)
SHOTS = {
    "line_long": ("line", (39.0, -64.0, 16.0), (42.0, 0.0, 9.9), 41, (2000, 640)),
    "line_track": ("line", (9.5, -5.4, 3.0), (30.0, -1.2, 7.4), 26, W),
    "line_city": ("line", (-34.0, -46.0, 34.0), (22.0, 0.0, 3.0), 34, W),
    "line_100": ("line", (2.0, -88.0, 38.0), (42.0, 0.0, 9.0), 36, W),
    "line_300": ("line", (-60.0, -255.0, 110.0), (42.0, 0.0, 8.0), 60, W),
    "line_load": ("line", (3.7, 8.6, 2.7), (0.3, -1.5, 1.95), 31, W),
    "line_unload": ("line", (73.6, -6.8, 17.3), (80.8, -0.7, 16.9), 26, W),
    "line_down": ("line", (72.0, 5.5, 19.4), (40.0, 0.0, 9.8), 28, W),
    "bar_loaded": ("line", (18.4, -8.0, 4.6), (16.6, -1.5, 4.7), 31, Q),
    "bar_loaded_side": ("line", (16.5, -10.8, 4.5), (16.5, -1.5, 4.65), 42, Q),
    "bar_loaded_back": ("line", (10.4, -3.9, 3.5), (16.6, -1.5, 4.5), 34, Q),
    "bar_empty": ("line", (14.8, 7.0, 4.2), (12.8, 1.5, 4.1), 36, Q),
    "summer": ("summer", (-14.0, 20.0, 9.0), (10.0, 0.0, 2.9), 30, W),
    "compare": ("compare", (-12.0, -20.0, 5.0), (0.0, 0.0, 4.1), 45, W),
    "compare_100": ("compare", (-52.0, -84.0, 18.0), (0.0, 0.0, 4.0), 60, W),
    "old_new": ("oldnew", (20.0, 0.0, 2.7), (0.0, 0.0, 2.95), 60, W),
    "hold_down": ("hold", (-6.4, -9.6, 3.2), (0.0, -0.3, 2.95), 32, W),
    "hold_down_head": ("hold", (-2.7, -5.2, 4.4), (0.0, -1.2, 4.2), 40, Q),
    "hanger_34": ("bar", (2.7, -4.4, 2.2), (0.0, -0.1, 2.0), 34, V),
    "hanger_close": ("bar", (1.4, -2.2, 3.0), (0.0, -0.08, 2.8), 38, Q),
    "tower_front": ("tower", (-14.5, 0.0, 3.0), (0.0, 0.0, 2.95), 50, V),
    "tower_side": ("tower", (0.0, -14.5, 3.0), (0.0, 0.0, 2.95), 50, V),
    "tower_34": ("tower", (-8.6, -9.8, 5.8), (0.0, 0.0, 2.85), 46, V),
    "tower_eye": ("tower", (-4.4, -5.4, 1.65), (0.0, -0.1, 3.1), 24, V),
    "tower_head": ("tower", (-3.0, -3.9, 6.3), (0.0, -0.7, 4.95), 34, Q),
    "tower_wheels": ("tower", (-1.6, -4.0, 4.9), (0.0, -1.45, 4.65), 44, Q),
    "tower_three": ("towers3", (-16.0, -17.0, 5.5), (0.0, 0.0, 2.7), 44, W),
    "base_front": ("base", (-19.0, 0.8, 2.6), (0.0, 0.8, 2.0), 48, Q),
    "base_side": ("base", (0.2, -19.0, 2.8), (0.2, 0.0, 1.95), 46, Q),
    "base_34": ("base", (-10.5, -9.8, 5.2), (0.0, 1.0, 1.75), 42, W),
    "base_back": ("base", (12.5, 6.5, 5.2), (0.3, 1.0, 1.75), 42, W),
    "base_drive": ("base", (-3.0, -4.3, 2.3), (-0.3, 0.0, 2.5), 30, Q),
    "base_wheels": ("base", (-6.2, -4.8, 3.6), (-2.9, -0.9, 3.5), 40, Q),
    "base_eye": ("base", (5.2, 3.2, 1.65), (-1.0, 1.7, 2.1), 20, W),
    "base_hut": ("base", (3.6, 0.6, 2.0), (-0.9, 4.2, 1.6), 26, Q),
    "top_front": ("top", (-16.0, 0.8, 2.6), (0.0, 0.8, 1.95), 46, Q),
    "top_side": ("top", (0.9, -16.0, 2.8), (0.9, 0.0, 1.9), 44, Q),
    "top_34": ("top", (-8.6, -9.2, 5.0), (0.9, 0.6, 1.8), 42, W),
    "top_roof": ("top", (6.5, 12.5, 6.2), (0.8, 4.6, 1.7), 45, Q),
    "top_back": ("top", (11.0, -6.5, 4.8), (0.9, 0.6, 1.8), 42, W),
    "top_eye": ("top", (-6.4, -2.2, 1.65), (0.3, 0.1, 2.2), 22, W),
}


def args_():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="lift_tbar_stage.py")
    ap.add_argument("--textures", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--chair", default=None)
    ap.add_argument("--scripts", default=None)
    ap.add_argument("--bench", default=None)
    ap.add_argument("--shots", default=None)
    ap.add_argument("--old", default=None, help="an earlier lift_tbar.py for the picture old_new")
    ap.add_argument("--samples", type=int, default=32)
    ap.add_argument("--baked", default=None, help="assets/import: show the finished files")
    ap.add_argument("--game-colors", action="store_true", help="with --baked: the recolor tints as the game reads them (sRGB)")
    ap.add_argument("--steel", default=None, metavar="R,G,B", help="with --baked: the steel color of the stations (sRGB)")
    ap.add_argument("--packs", default=None, help="write the station packs for ski_icons_3d.py to this folder, no pictures")
    ap.add_argument("--level", type=int, default=0, help="with --baked: 1 or 2 = a lower level")
    return ap.parse_args(a)


# ------------------------------------------------------------------------------------------------ ground
def ground(x):
    if x <= SLOPE_X0:
        return 0.0
    return GRADE * (min(x, SLOPE_X1) - SLOPE_X0)


# ------------------------------------------------------------------------------------------------ materials
def lin(c):
    return tuple(((v + 0.055) / 1.055) ** 2.4 if v > 0.04045 else v / 12.92 for v in c)


class Mats(dict):
    def __init__(self, tex):
        super().__init__()
        self.tex = tex

    def plain(self, key, rgb, rough=0.55, metal=0.0, linear=False, wear=0.10):
        m = bpy.data.materials.new("TB_" + key.replace(":", "_"))
        m.use_nodes = True
        nt = m.node_tree
        b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        c = tuple(rgb) if linear else lin(rgb)
        b.inputs["Base Color"].default_value = (*c, 1)
        b.inputs["Roughness"].default_value = rough
        b.inputs["Metallic"].default_value = metal
        if wear:                                     # soft weathering: brightness and gloss vary over about half a meter
            tc = nt.nodes.new("ShaderNodeTexCoord")
            n = nt.nodes.new("ShaderNodeTexNoise")
            n.inputs["Scale"].default_value, n.inputs["Detail"].default_value = 3.1, 8.0
            nt.links.new(tc.outputs["Object"], n.inputs["Vector"])
            r = nt.nodes.new("ShaderNodeMapRange")
            r.inputs["From Min"].default_value, r.inputs["From Max"].default_value = 0.3, 0.7
            r.inputs["To Min"].default_value, r.inputs["To Max"].default_value = 1 - 2 * wear, 1 + 2 * wear
            nt.links.new(n.outputs[0], r.inputs["Value"])
            h = nt.nodes.new("ShaderNodeHueSaturation")
            h.inputs["Color"].default_value = (*c, 1)
            nt.links.new(r.outputs[0], h.inputs["Value"])
            nt.links.new(h.outputs[0], b.inputs["Base Color"])
        self[key] = m
        return m

    def scan(self, key, folder, tile, tint, rough=None, metal=0.0, bump=1.0, rot=(0, 0, 0)):
        d = os.path.join(self.tex, folder)
        f = {k: next((os.path.join(d, x) for x in sorted(os.listdir(d)) if x.endswith((k + ".jpg", k + ".png"))), None)
             for k in ("_Color", "_NormalGL", "_Roughness")}
        m = bpy.data.materials.new("TB_" + key)
        m.use_nodes = True
        nt = m.node_tree
        b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        tc = nt.nodes.new("ShaderNodeTexCoord")
        mp = nt.nodes.new("ShaderNodeMapping")
        mp.inputs["Scale"].default_value = (1 / tile,) * 3
        mp.inputs["Rotation"].default_value = rot
        nt.links.new(tc.outputs["Object"], mp.inputs[0])

        def img(k, cs):
            t = nt.nodes.new("ShaderNodeTexImage")
            t.image = bpy.data.images.load(f[k], check_existing=True)
            t.image.colorspace_settings.name = cs
            t.projection, t.projection_blend = "BOX", 0.15
            nt.links.new(mp.outputs[0], t.inputs[0])
            return t.outputs[0]
        mul = nt.nodes.new("ShaderNodeMix")
        mul.data_type, mul.blend_type = "RGBA", "MULTIPLY"
        mul.inputs["Factor"].default_value = 1.0
        nt.links.new(img("_Color", "sRGB"), mul.inputs[6])
        mul.inputs[7].default_value = (*tint, 1)
        nt.links.new(mul.outputs[2], b.inputs["Base Color"])
        if rough is None:
            nt.links.new(img("_Roughness", "Non-Color"), b.inputs["Roughness"])
        else:
            b.inputs["Roughness"].default_value = rough
        b.inputs["Metallic"].default_value = metal
        bp = nt.nodes.new("ShaderNodeBump")
        bp.inputs["Strength"].default_value, bp.inputs["Distance"].default_value = 0.25 * bump, 0.02
        bw = nt.nodes.new("ShaderNodeRGBToBW")
        nt.links.new(img("_Color", "sRGB"), bw.inputs[0])
        nt.links.new(bw.outputs[0], bp.inputs["Height"])
        nt.links.new(bp.outputs[0], b.inputs["Normal"])
        self[key] = m
        return m

    def label(self, key, kind, size, words=None):
        h, w = int(size[1] * 700), int(size[0] * 700)
        base, ctl = np.zeros((h, w, 4), np.float32), np.zeros((h, w, 4), np.float32)
        D.paint_board(kind, (0, h, 0, w), None, base, ctl, size_m=size, words=words)
        self.image(key, base)

    def image(self, key, px):
        im = bpy.data.images.new("LB_" + key.replace(":", "_"), px.shape[1], px.shape[0], float_buffer=True)
        im.colorspace_settings.name = "Linear Rec.709"
        im.pixels.foreach_set(px.ravel())
        im.pack()
        m = bpy.data.materials.new("TB_" + key.replace(":", "_"))
        m.use_nodes = True
        nt = m.node_tree
        b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = im
        nt.links.new(t.outputs[0], b.inputs["Base Color"])
        b.inputs["Roughness"].default_value = 0.55
        self[key] = m


def bumpy(m, wave_scale, axis, strength, dist=0.03, offs=0.0):
    """Ribs (standing seams, grating bars, groomed snow) as a bump on a material."""
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    tc = nt.nodes.new("ShaderNodeTexCoord")
    wv = nt.nodes.new("ShaderNodeTexWave")
    wv.bands_direction = axis
    wv.wave_profile = "SIN"
    wv.inputs["Scale"].default_value = wave_scale
    wv.inputs["Phase Offset"].default_value = offs
    nt.links.new(tc.outputs["Object"], wv.inputs[0])
    r = nt.nodes.new("ShaderNodeMapRange")
    r.inputs["From Min"].default_value, r.inputs["From Max"].default_value = 0.72, 0.95
    nt.links.new(wv.outputs[1], r.inputs["Value"])
    bp = nt.nodes.new("ShaderNodeBump")
    bp.inputs["Strength"].default_value, bp.inputs["Distance"].default_value = strength, dist
    nt.links.new(r.outputs[0], bp.inputs["Height"])
    old = b.inputs["Normal"].links
    if old:
        nt.links.new(old[0].from_socket, bp.inputs["Normal"])
    nt.links.new(bp.outputs[0], b.inputs["Normal"])
    return m


def hazard(M, period=0.15):
    """Yellow and black stripes at 45 degrees. The UV of the band is in meters."""
    m = bpy.data.materials.new("TB_hazard")
    m.use_nodes = True
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    uv = nt.nodes.new("ShaderNodeUVMap")
    sp = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(uv.outputs[0], sp.inputs[0])

    def op(kind, a, v):
        n = nt.nodes.new("ShaderNodeMath")
        n.operation = kind
        nt.links.new(a, n.inputs[0])
        if isinstance(v, float):
            n.inputs[1].default_value = v
        elif v is not None:
            nt.links.new(v, n.inputs[1])
        return n.outputs[0]
    t = op("GREATER_THAN", op("FRACT", op("DIVIDE", op("ADD", sp.outputs[0], sp.outputs[1]), period), None), 0.5)
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    nt.links.new(t, mix.inputs["Factor"])
    mix.inputs[6].default_value = (*lin((0.95, 0.74, 0.05)), 1)
    mix.inputs[7].default_value = (*lin((0.08, 0.08, 0.085)), 1)
    nt.links.new(mix.outputs[2], b.inputs["Base Color"])
    b.inputs["Roughness"].default_value = 0.6
    M["hazard"] = m


def let_go(M, ppm=900):
    """The pictogram "let go of the bar" from its strokes (L.LET_GO): black on a yellow field with a black border."""
    w, h = L.LET_GO_SIZE
    X, Y = np.meshgrid((np.arange(int(w * ppm)) + 0.5) / ppm, (np.arange(int(h * ppm)) + 0.5) / ppm)
    strokes, discs = L.LET_GO
    d = np.full(X.shape, 9.0)
    for x0, y0, x1, y1, t in strokes:
        u = np.clip(((X - x0) * (x1 - x0) + (Y - y0) * (y1 - y0)) / ((x1 - x0) ** 2 + (y1 - y0) ** 2), 0, 1)
        d = np.minimum(d, np.hypot(X - x0 - u * (x1 - x0), Y - y0 - u * (y1 - y0)) - t / 2)
    for x, y, r in discs:
        d = np.minimum(d, np.hypot(X - x, Y - y) - r)
    edge = np.minimum(np.minimum(X, w - X), np.minimum(Y, h - Y))
    d = np.minimum(d, np.maximum(0.012 - edge, edge - 0.024))
    k = np.clip(0.5 - d * ppm, 0, 1)[..., None]
    px = np.ones((*X.shape, 4), np.float32)
    px[..., :3] = np.array(lin((0.95, 0.74, 0.05))) * (1 - k) + np.array(lin((0.08, 0.08, 0.085))) * k
    M.image("label:letgo", px)


def materials(tex):
    M = Mats(tex)
    M.plain("paint", (0.25, 0.26, 0.275), 0.48, 0.1)
    M.plain("trim", (0.25, 0.26, 0.275), 0.55, 0.1)
    M.plain("drive", (0.30, 0.33, 0.35), 0.45, 0.1)
    M.scan("galv", "Metal032", 2.0, (2.09 * 0.80, 1.93 * 0.80, 1.76 * 0.80), 0.62, 0.25, 0.3)
    bumpy(M.scan("roof", "Metal032", 2.0, (1.45, 1.36, 1.28), 0.60, 0.25, 0.3), 1.05, "Y", 0.9)
    bumpy(M.scan("grate", "Metal032", 2.0, (1.15, 1.08, 1.0), 0.65, 0.25, 0.2), 9.0, "Y", 1.0, 0.02)
    M.plain(S.WHEEL_KEY, (0.57, 0.575, 0.58), 0.60, 0.30)
    M["wheelsteel"] = M[S.WHEEL_KEY]
    M.plain(S.LINER_KEY, (0.10, 0.10, 0.105), 0.85, 0.0, wear=0.0)
    M.plain("rubber", (0.12, 0.12, 0.125), 0.75, 0.0, wear=0.0)
    M.scan("concrete", "Concrete034", 3.0, (0.661, 0.625, 0.547), 0.80)
    M.plain("pad", (0.76, 0.34, 0.17), 0.70)      # slot 2 orange as it shows on the baked chair tower
    M.scan("hutclad", "PHWeatheredPlankSiding", 2.4, (1.15, 0.98, 0.80), 0.80, bump=2.0)
    M.plain("door", (0.0625, 0.3125, 0.25), 0.55)
    M.scan("timber", "PHWeatheredBrownPlanks", 1.6, (2.3, 2.05, 1.75), 0.80)
    M.plain("glass", (0.07, 0.09, 0.11), 0.08, 0.0, wear=0.0)
    M.plain("rope", (0.32, 0.32, 0.33), 0.55, 0.5, wear=0.0)
    M.plain("safety_yellow", (0.93, 0.72, 0.06), 0.5)
    M.plain("safety_black", (0.10, 0.10, 0.10), 0.6, wear=0.0)
    M.plain("darksteel", (0.20, 0.21, 0.22), 0.5, 0.1)
    M.plain("fire_red", (0.72, 0.08, 0.06), 0.45)
    M.plain("plate", (0.90, 0.90, 0.87), 0.5, wear=0.04)
    M.label("label:track", "tickets", (0.73, 0.32), ("STAY IN", "TRACK"))
    M.label("label:load", "waithere", (0.66, 0.385), ("LOAD", "HERE"))
    M.label("label:unload", "unload", (0.70, 0.55))
    M.label("label:ops", "ops", (1.06, 0.28))
    M["label"] = M["label:load"]
    M.plain("alu", (0.79, 0.80, 0.81), 0.45, 0.2, wear=0.05)
    hazard(M)
    let_go(M)
    return M


# ------------------------------------------------------------------------------------------------ stage
class Stage:
    def __init__(self, a):
        self.a = a
        for o in list(bpy.data.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        self.M = materials(a.textures)
        bpy.ops.mesh.primitive_plane_add(size=0.01, location=(0, 0, -50))
        self.rig = P._Rig(bpy.context.active_object, a.samples)
        self.cam = P._make_camera(self.rig)
        self.world, self.sun = P._make_world(self.rig, elevation_deg=SUN_EL, sun_energy=4.4)
        nt = self.world.node_tree                    # a paler sky light: the shadows on snow must not turn deep blue
        bg = nt.nodes["Background"]
        hs = nt.nodes.new("ShaderNodeHueSaturation")
        hs.inputs["Saturation"].default_value = 0.62
        nt.links.new(bg.inputs[0].links[0].from_socket, hs.inputs["Color"])
        nt.links.new(hs.outputs[0], bg.inputs[0])
        bg.inputs[1].default_value = 0.075
        self.sc = self.rig.scene
        P._set_engine(self.sc, "EEVEE")
        self.sc.eevee.taa_render_samples = a.samples
        self.sc.view_settings.view_transform = "AgX"
        self.sc.view_settings.look = "AgX - Medium High Contrast"
        self.sc.render.image_settings.file_format = "PNG"
        self.keep = set(bpy.data.objects)
        self.mesh, self.info = {}, {}
        for n in L.CAPS:
            self._model(L, n, n)
        self.old = None
        if a.old:
            import importlib.util
            spec = importlib.util.spec_from_file_location("lift_tbar_old", a.old)
            self.old = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(self.old)
            for n in ("SkiTBarHangerA", "SkiTBarStickA", "SkiTBarTower32A"):
                self._model(self.old, n, "old:" + n)
        self.lamp = self._lamp()
        self.scene = None

    def _baked(self, name, grades=None):
        """The finished file of a model in the frame of lift_tbar.py, with its own maps. `grades` turns the train bones of a tower."""
        import json
        import tex_review as T
        sub = "towers/P" if name in L.ALL_TOWERS else "stations/tbar/A" if name in L.STATIONS else "chairs/O"
        root = os.path.join(self.a.baked, *sub.split("/"))
        man = json.load(open(os.path.join(root, name, f"{name}.manifest.json"), encoding="utf-8"))
        lv = self.a.level
        o = T._import(os.path.join(root, name, f"{name}.fbx" if lv == 0 else f"{name}_LOD{lv}.fbx"))
        bpy.context.view_layer.update()              # the files are in centimeters with Y up
        m = (Matrix.Rotation(math.pi / 2, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "X") @ Matrix.Scale(0.01, 4)) @ o.matrix_world
        o.parent = None
        o.modifiers.clear()
        o.data.transform(m)
        o.matrix_world = Matrix.Identity(4)
        for arm in [q for q in bpy.data.objects if q.type == "ARMATURE"]:
            bpy.data.objects.remove(arm, do_unlink=True)
        if "pivot_game" in man:                      # hanger and stick: the origin moves back to the pivot
            o.data.transform(Matrix.Translation((0, 0, -man["pivot_game"][1])))
        if grades:
            z = L.ALL_TOWERS[name]
            turn = dict(zip(("TrainBack", "TrainFront"), grades))
            names = {g.index: g.name for g in o.vertex_groups}
            c = Matrix.Translation((0, 0, z))
            rot = {k: c @ Matrix.Rotation(-math.atan(g), 4, "Y") @ c.inverted() for k, g in turn.items()}
            for v in o.data.vertices:
                g = next((names[q.group] for q in v.groups if q.weight > 0.5), "Root")
                if g in rot:
                    v.co = rot[g] @ v.co
        owner = man["shared_from"].split("/")[-1] if "shared_from" in man else name
        key = "baked:" + (name if name in ("SkiTBarHangerA", "SkiTBarStickA") else owner)
        if key not in self.M:
            # the orange of our lifts is lighter in our previews than in the game, on the chair towers too
            tint = {c: (tuple(v) if tuple(v) == tuple(cs2_asset.PAD_RGB) and not self.a.game_colors else lin(v))
                    for c, v in zip("RGB", man["colors_srgb"])}
            if self.a.steel and name in L.STATIONS:
                tint["R"] = lin([float(c) for c in self.a.steel.split(",")])
            self.M[key] = P._pbr_material(self.rig, os.path.join(root, owner), owner, tint)
        P._assign(o, self.M[key])
        o.name = name + "_baked"
        o.hide_render = True
        return o

    def _model(self, mod, name, key, *grades):
        if self.a.baked and mod is L:
            parts, info = L.build(name)
            for q, _k in parts:
                bpy.data.objects.remove(q, do_unlink=True)
            ob = self._baked(name, *grades)
            self.mesh[key], self.info[key] = ob, info
            self.keep.add(ob)
            return
        parts, info = mod.build(name, *grades)
        bpy.context.view_layer.update()
        ob = mod.join(name, parts, self.M)
        ob.hide_render = True
        self.mesh[key], self.info[key] = ob, info
        self.keep.add(ob)

    def _lamp(self):
        """The vanilla wall lamp, or None if the vanilla dump is not at hand."""
        if not (self.a.scripts and self.a.bench):
            return None
        try:
            import tex_review as T
            o, mdir, mname, tint = T.load_vanilla(WALL_LIGHT, self.a.bench, self.a.scripts)
            P._assign(o, P._pbr_material(self.rig, mdir, mname, tint))
            o.hide_render = True
            self.keep.add(o)
            return o
        except Exception as e:                      # noqa: BLE001 - a preview without the lamp is still a preview
            print(f"[stage] vanilla lamp not loaded: {e}")
            return None

    # ---- helpers ----
    def put(self, name, m):
        src = self.mesh[name] if isinstance(name, str) else name
        o = bpy.data.objects.new(src.name + "_i", src.data)
        o.matrix_world = m
        self.sc.collection.objects.link(o)
        return o

    def station(self, name, m):
        self.put(name, m)
        inf = self.info[name]
        x, y, z = inf["door"]
        s = 1 if y > 0 else -1
        if self.lamp is not None:                    # the lamp's own front is -Y after the import
            self.put(self.lamp, m @ inf["m"] @ Matrix.Translation((x, y + s * 0.01, z + 2.20))
                     @ Matrix.Rotation(math.pi if s > 0 else 0.0, 4, "Z"))

    def number(self, m, rope_z, text, mod=L, hold=False):
        over = mod.HOLD_ARM_OVER_ROPE if hold else mod.ARM_OVER_ROPE
        az = rope_z + over - mod.ARM_H / 2 - 0.02 - mod.PLATE[1] / 2
        for s in (-1, 1):
            cu = bpy.data.curves.new("num", "FONT")
            cu.body, cu.size, cu.align_x, cu.align_y = text, 0.21, "CENTER", "CENTER"
            cu.materials.append(self.M["safety_black"])
            o = bpy.data.objects.new("num", cu)
            self.sc.collection.objects.link(o)
            o.matrix_world = m @ Matrix.Translation((s * 0.0135, -0.88 + L.PLATE[0] / 2, az)) \
                @ Matrix.Rotation(s * math.pi / 2, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "X")

    def tower(self, name, m, text, grades=(0.0, 0.0)):
        """A tower with its rockers turned to the grades of its two spans."""
        key = f"{name}@{grades[0]:.3f},{grades[1]:.3f}" if any(grades) else name
        if key not in self.mesh:
            self._model(L, name, key, grades)
        self.put(key, m)
        self.number(m, L.ALL_TOWERS[name], text, L, name in L.HOLD_TOWERS)

    def bar(self, rope, yaw, reach, rake, twist=0.0):
        """A hanger with its stick. `twist` = turn of the stick around its own axis in degrees."""
        m = Matrix.Translation(rope) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Rotation(math.radians(rake), 4, "Y")
        self.put("SkiTBarHangerA", m)
        ms = m @ Matrix.Translation((0, 0, -reach)) @ Matrix.Rotation(math.radians(twist), 4, "Z")
        self.put("SkiTBarStickA", ms)
        return ms.translation

    def person(self, at, yaw, color=None, skis=None, slope=0.0, lean=0.0):
        o = G.build_proxy("ski", "Rider" if color else "Figure175")
        kids = list(o.children)
        if color:
            m = bpy.data.materials.new("jacket")
            m.use_nodes = True
            m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*lin(color), 1)
            m.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.8
            pants = self.M["safety_black"]
            o.data.materials.clear()
            o.data.materials.append(m)
            o.data.materials.append(pants)
            for p in o.data.polygons:
                if p.center.z < 0.95:
                    p.material_index = 1
        nk, _k = L.cyl("neck", (0.015, 0, 1.44), (0.035, 0, 1.56), 0.05, 8, "x")
        nk.data.materials.append(o.data.materials[0])
        nk.parent = o
        kids.append(nk)
        if color:
            kids[0].data.materials.clear()
            kids[0].data.materials.append(self.M["safety_black"])
            for p in kids[0].data.polygons:
                p.use_smooth = True
        base = Matrix.Translation(at) @ Matrix.Rotation(yaw, 4, "Z")
        o.matrix_world = base @ Matrix.Translation((0, 0, 0.02 if skis else 0.0)) @ Matrix.Rotation(math.radians(lean), 4, "Y")
        for k in kids:
            k.matrix_parent_inverse = Matrix.Identity(4)
        if skis:
            s = G.build_skis(skis)
            s.matrix_world = base @ Matrix.Rotation(-math.atan(slope), 4, "Y")
        return o

    def loaded(self, x, rope_z, grade_fn, seed, y=-L.HALF_GAUGE):
        """A loaded bar on the up lane at rope point x: the reach that puts the crossbar 0.8 m over the snow."""
        def solve(rake):
            a, r = math.radians(rake), L.REACH_EMPTY
            for _ in range(60):
                r += (rope_z - r * math.cos(a) - grade_fn(x - r * math.sin(a)) - L.BAR_OVER_SNOW) * 0.6
            return r
        rake = L.RAKE_DEG
        s = solve(rake)
        if not L.REACH_EMPTY <= s <= L.REACH_MAX:
            raise RuntimeError(f"loaded bar at x {x}: reach {s:.2f}")
        p = self.bar((x, y, rope_z), 0.0, s, rake)
        self.pair(p, grade_fn, seed)
        return round(s, 2), rake

    def pair(self, p, grade_fn, seed):
        """Two riders on the crossbar at p."""
        rx = p.x + 0.115
        g = (grade_fn(rx + 0.3) - grade_fn(rx - 0.3)) / 0.6
        for k, sy in enumerate((-1, 1)):
            c = JACKETS[(seed + k * 2) % len(JACKETS)]
            self.person((rx, p.y + sy * 0.31, grade_fn(rx)), 0.0, c, JACKETS[(seed + k + 1) % len(JACKETS)], g, -4.0)

    # ---- grounds ----
    def flat_ground(self, size=160.0, grass=False):
        self.slab(lambda x: 0.0, -size / 2, size / 2, grass)

    def slab(self, fn, x0, x1, grass=False, half=70.0):
        xs = sorted(set([x0, x1] + list(np.arange(x0, x1, 2.0)) + [v for v in (SLOPE_X0, SLOPE_X1) if x0 < v < x1]))
        ys = sorted(set(list(np.arange(-half, half + 1, 2.0))))
        rng = np.random.default_rng(3)
        verts, faces = [], []
        for x in xs:
            for y in ys:
                far = max(0.0, abs(y) - 9.0)
                verts.append((x, y, fn(x) + min(far * 0.03, 1.5) * (0.5 + 0.5 * math.sin(x * 0.11 + y * 0.17))
                              + (0.05 * rng.random() if far > 0 else 0)))
        n = len(ys)
        for i in range(len(xs) - 1):
            for j in range(n - 1):
                faces.append((i * n + j, (i + 1) * n + j, (i + 1) * n + j + 1, i * n + j + 1))
        me = bpy.data.meshes.new("ground")
        me.from_pydata(verts, [], faces)
        for p in me.polygons:
            p.use_smooth = True
        o = bpy.data.objects.new("ground", me)
        self.sc.collection.objects.link(o)
        me.materials.append(self.grass() if grass else self.snow())
        bpy.ops.mesh.primitive_plane_add(size=9000.0, location=(0, 0, -9.0))     # the valley floor up to the horizon
        bpy.context.active_object.data.materials.append(me.materials[0])

    def snow(self):
        if "snow" not in self.M:
            m = bpy.data.materials.new("TB_snow")
            m.use_nodes = True
            nt = m.node_tree
            b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
            b.inputs["Base Color"].default_value = (0.80, 0.83, 0.88, 1)
            b.inputs["Roughness"].default_value = 0.8
            g = nt.nodes.new("ShaderNodeNewGeometry")
            n = nt.nodes.new("ShaderNodeTexNoise")
            n.inputs["Scale"].default_value, n.inputs["Detail"].default_value = 2.2, 9.0
            nt.links.new(g.outputs["Position"], n.inputs["Vector"])
            bp = nt.nodes.new("ShaderNodeBump")
            bp.inputs["Strength"].default_value, bp.inputs["Distance"].default_value = 0.35, 0.12
            nt.links.new(n.outputs[0], bp.inputs["Height"])
            nt.links.new(bp.outputs[0], b.inputs["Normal"])
            self.M["snow"] = m
            t = m.copy()
            t.name = "TB_track"
            bumpy(t, 2.6, "Y", 0.5, 0.05)
            next(n for n in t.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = \
                (0.66, 0.71, 0.80, 1)
            self.M["track"] = t
            self.M.plain("rut", (0.80, 0.84, 0.90), 0.7, wear=0.03)
        return self.M["snow"]

    def grass(self):
        if "grass" not in self.M:
            m = self.M.plain("grass", (0.36, 0.42, 0.20), 0.95, wear=0.22)
            nt = m.node_tree
            n = next(n for n in nt.nodes if n.type == "TEX_NOISE")
            n.inputs["Scale"].default_value = 1.3
            bp = nt.nodes.new("ShaderNodeBump")
            f = nt.nodes.new("ShaderNodeTexNoise")
            f.inputs["Scale"].default_value, f.inputs["Detail"].default_value = 14.0, 8.0
            tc = nt.nodes.new("ShaderNodeTexCoord")
            nt.links.new(tc.outputs["Object"], f.inputs["Vector"])
            bp.inputs["Strength"].default_value, bp.inputs["Distance"].default_value = 0.9, 0.08
            nt.links.new(f.outputs[0], bp.inputs["Height"])
            nt.links.new(bp.outputs[0], next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED").inputs["Normal"])
        return self.M["grass"]

    def ribbon(self, fn, x0, x1, y0, y1, lift, mat):
        xs = sorted(set(list(np.arange(x0, x1, 1.0)) + [x1] + [v for v in (SLOPE_X0, SLOPE_X1) if x0 < v < x1]))
        me = bpy.data.meshes.new("ribbon")
        me.from_pydata([(x, y, fn(x) + lift) for x in xs for y in (y0, y1)], [],
                       [(2 * i, 2 * i + 2, 2 * i + 3, 2 * i + 1) for i in range(len(xs) - 1)])
        me.materials.append(self.M[mat])
        o = bpy.data.objects.new("ribbon", me)
        self.sc.collection.objects.link(o)

    def track(self, fn, x0, x1):
        yc = -L.HALF_GAUGE
        self.ribbon(fn, x0, x1, yc - 1.15, yc + 1.05, 0.006, "track")
        for s in (-1, 1):
            for k in (-1, 1):
                y = yc + s * 0.31 + k * 0.10
                self.ribbon(fn, x0, x1, y - 0.045, y + 0.045, 0.012, "rut")

    # ---- the line ----
    def line(self, summer=False):
        fn = ground
        self.slab(fn, -200.0, 340.0, summer, 250.0)
        if not summer:
            self.track(fn, -1.0, 79.0)
        flip = Matrix.Rotation(math.pi, 4, "Z")
        self.station("SkiTBarBaseA", flip)
        gt = ground(TOP_X)
        self.station("SkiTBarTopA", Matrix.Translation((TOP_X, 0, gt)))
        towers = (("SkiTBarTower48A", T1_X, "1"), ("SkiTBarTower48A", T2_X, "2"))
        pts = [(-L.BASE_ANCHORS["up"][0], L.STATION_ROPE_Z)] + [(x, ground(x) + L.TOWERS[nm]) for nm, x, _t in towers] \
            + [(TOP_X + L.TOP_ANCHORS["up"][0], gt + L.STATION_ROPE_Z)]

        for (nm, x, t), a, b in zip(towers, pts, pts[2:]):
            p = (x, ground(x) + L.TOWERS[nm])
            g = ((p[1] - a[1] + 4 * SAG) / (p[0] - a[0]), (b[1] - p[1] - 4 * SAG) / (b[0] - p[0]))    # at the tower, with the sag
            self.tower(nm, Matrix.Translation((x, 0, ground(x))), t, g)

        def rope(x):
            for (xa, za), (xb, zb) in zip(pts, pts[1:]):
                if x <= xb:
                    u = (x - xa) / (xb - xa)
                    return za + (zb - za) * u - 4 * SAG * u * (1 - u) if u >= 0 else za
            return pts[-1][1]
        self.rope_z = rope
        for s in (-1, 1):
            prof = []
            for (xa, _z), (xb, _zb) in zip(pts, pts[1:]):
                prof += [(xa + (xb - xa) * i / 10, s * L.HALF_GAUGE) for i in range(10)]
            prof.append((pts[-1][0], s * L.HALF_GAUGE))
            o, _k = L.tube("lane", [(x, y, rope(x)) for x, y in prof], L.ROPE_R, 6, "rope", bend=2)
            o.data.materials.append(self.M["rope"])
        low = min((rope(x) - ground(x), x) for x in np.arange(3.3, 81.0, 0.5))
        mid = [(round(rope((a + b) / 2) - ground((a + b) / 2), 2)) for (a, _), (b, _) in zip(pts, pts[1:])]
        print(f"[stage] rope over ground: lowest {low[0]:.2f} m at x {low[1]:.1f}, at mid-span {mid}")
        # empty bars come down, every 9 m. Each stick has its own turn
        def twist(i):
            return L.YAW_MAX_DEG * math.sin(2.4 * i + 0.8)
        print(f"[stage] empty bar over ground at mid-span: {[round(v - L.REACH_EMPTY, 2) for v in mid]}")
        for i, x in enumerate(np.arange(12.7, 80.0, 9.0)):
            self.bar((x, L.HALF_GAUGE, rope(x)), math.pi, L.REACH_EMPTY, 0.0, twist(i))
        reaches = []
        for i, x in enumerate(np.arange(8.4, 76.0, 9.0)):
            if summer or i in (4,):
                self.bar((x, -L.HALF_GAUGE, rope(x)), 0.0, L.REACH_EMPTY, 0.0, twist(i + 5))
            else:
                reaches.append(self.loaded(x, rope(x), fn, i))
        print(f"[stage] (reach, rake) of the loaded bars: {reaches}")
        # around the bull wheels: one empty bar behind each
        for cx, cz, ang in ((0.0, L.STATION_ROPE_Z, math.radians(200)), (TOP_X, gt + L.STATION_ROPE_Z, math.radians(20))):
            p = Vector((cx + L.BULL_R * math.cos(ang), L.BULL_R * math.sin(ang), cz))
            self.bar(p, ang + math.pi / 2, L.REACH_EMPTY, 0.0)
        if summer:
            self.person((4.4, 5.4, 0.0), math.radians(200))
            return
        # two riders wait at the load point, the bar comes from behind
        self.loaded(2.2, L.STATION_ROPE_Z, fn, 3)
        self.queue(flip)
        # riders leave at the top
        for j, (x, y, a) in enumerate(((81.4, -4.0, -55.0), (82.6, -5.2, -65.0))):
            self.person((x, y, ground(x)), math.radians(a), JACKETS[j], JACKETS[j + 2])

    def queue(self, m):
        """Pairs at the queue points of the base, each pair faces the next point."""
        ahead = Vector(L.LOAD_POINT)
        for k, q in enumerate(L.QUEUE_POINTS):
            q = Vector(q)
            d = (ahead - q).normalized()
            n = Vector((-d.y, d.x, 0.0))
            w = m @ q
            yaw = math.atan2(d.y, d.x) + m.to_euler().z
            for j in (-1, 1):
                self.person(w + (m.to_3x3() @ n) * (0.31 * j), yaw, JACKETS[(k + 2 * j) % 5], JACKETS[(k + j + 2) % 5])
            ahead = q

    # ---- scenes ----
    def set_scene(self, key):
        if key == self.scene:
            return
        for o in [o for o in bpy.data.objects if o not in self.keep]:
            bpy.data.objects.remove(o, do_unlink=True)
        self.scene = key
        I = Matrix.Identity(4)
        if key in ("line", "summer"):
            self.line(key == "summer")
            return
        self.flat_ground()
        if key == "tower":
            self.tower("SkiTBarTower48A", I, "7")
            self.straight(L.TOWERS["SkiTBarTower48A"])
            self.bar((1.5, L.HALF_GAUGE, L.TOWERS["SkiTBarTower48A"]), math.pi, L.REACH_EMPTY, 0.0, 12.0)
            self.person((-0.7, 1.05, 0.0), math.radians(200))
        elif key == "towers3":
            for i, nm in enumerate(L.TOWERS):
                m = Matrix.Translation(((i - 1) * 6.5 * 0.7, (1 - i) * 6.5 * 0.7, 0))
                self.tower(nm, m, str(i + 1))
                self.straight(L.TOWERS[nm], m, 1.6)
            self.person((-1.6, -2.6, 0.0), math.radians(220))
        elif key == "hold":
            self.hold()
        elif key == "bar":
            z = L.STATION_ROPE_Z
            self.straight(z, Matrix.Translation((0, L.HALF_GAUGE, 0)), 30.0, (-1,))
            self.bar((0, 0, z), 0.0, L.REACH_EMPTY, 0.0)
            self.person((-1.5, 0.1, 0.0), math.radians(-60))
        elif key == "base":
            self.station("SkiTBarBaseA", I)
            self.straight(L.STATION_ROPE_Z, I, 30.0, (-1, 1), L.BASE_ANCHORS["up"][0], GRADE)
            for ang in (math.radians(-35),):
                self.bar(Vector((L.BULL_R * math.cos(ang), L.BULL_R * math.sin(ang), L.STATION_ROPE_Z)), ang + math.pi / 2,
                         L.REACH_EMPTY, 0.0)
            self.person((-3.0, 2.4, 0.0), math.radians(-20))
        elif key == "top":
            self.station("SkiTBarTopA", I)
            self.straight(L.STATION_ROPE_Z, I, 30.0, (-1, 1), L.TOP_ANCHORS["up"][0], -GRADE * 0.0 - 0.10)
            self.bar(Vector((L.BULL_R * math.cos(0.5), L.BULL_R * math.sin(0.5), L.STATION_ROPE_Z)), 0.5 + math.pi / 2,
                     L.REACH_EMPTY, 0.0)
            self.person((1.5, -3.0, 0.0), math.radians(170))
        elif key == "compare":
            self.tower("SkiTBarTower48A", Matrix.Translation((0, -4.2, 0)), "4")
            self.straight(L.TOWERS["SkiTBarTower48A"], Matrix.Translation((0, -4.2, 0)), 40.0)
            self.chair(Matrix.Translation((0, 3.6, 0)))
            self.person((-1.2, -0.9, 0.0), math.radians(200))

        elif key == "oldnew":
            if self.old is None:
                raise RuntimeError("the picture old_new needs --old")
            O, name, yo, yn = self.old, "SkiTBarTower32A", -3.4, 3.4
            m = Matrix.Translation((0, yo, 0))
            self.put("old:" + name, m)
            self.number(m, O.TOWERS[name], "1", O)
            self.straight(O.TOWERS[name], m)
            a = math.radians(O.RAKE_DEG)
            s = (O.TOWERS[name] - 0.80) / math.cos(a)
            h = Matrix.Translation((3.4, yo - O.HALF_GAUGE, O.TOWERS[name])) @ Matrix.Rotation(a, 4, "Y")
            self.put("old:SkiTBarHangerA", h)
            h = h @ Matrix.Translation((0, O.AXIS_Y, -s))
            self.put("old:SkiTBarStickA", h)
            self.pair(h.translation, lambda x: 0.0, 0)
            h = Matrix.Translation((2.0, yo + O.HALF_GAUGE, O.TOWERS[name])) @ Matrix.Rotation(math.pi, 4, "Z")
            self.put("old:SkiTBarHangerA", h)
            self.put("old:SkiTBarStickA", h @ Matrix.Translation((0, O.AXIS_Y, -O.REACH_EMPTY)))
            name = "SkiTBarTower48A"
            m = Matrix.Translation((0, yn, 0))
            self.tower(name, m, "2")
            self.straight(L.TOWERS[name], m)
            self.loaded(3.4, L.TOWERS[name], lambda x: 0.0, 0, yn - L.HALF_GAUGE)
            self.bar((2.0, yn + L.HALF_GAUGE, L.TOWERS[name]), math.pi, L.REACH_EMPTY, 0.0, 14.0)

    def hold(self, lower=0.227, upper=0.379):
        """A hollow on a line of 30 % on average: the rope bends up by 8 degrees and the tower holds it down."""
        def fn(x):
            return x * (lower if x < 0 else upper)
        for o in [o for o in bpy.data.objects if o not in self.keep]:
            bpy.data.objects.remove(o, do_unlink=True)
        name = "SkiTBarTower44HoldA"
        z = L.ALL_TOWERS[name]
        self.slab(fn, -80.0, 60.0)
        self.track(fn, -60.0, 50.0)
        self.tower(name, Matrix.Identity(4), "5", (lower, upper))
        for s in (-1, 1):
            for x in (-60.0, 50.0):
                o, _k = L.cyl("rope", (0, s * L.HALF_GAUGE, z), (x, s * L.HALF_GAUGE, z + fn(x)), L.ROPE_R, 6, "rope")
                o.data.materials.append(self.M["rope"])
        r = [self.loaded(x, z + fn(x), fn, i) for i, x in enumerate((0.12, 9.12, 18.12, -8.88, -17.88))]
        print(f"[stage] hold-down: (reach, rake) of the loaded bars: {r}")
        for i, x in enumerate((-2.6, 6.4, 15.4, -11.6)):
            self.bar((x, L.HALF_GAUGE, z + fn(x)), math.pi, L.REACH_EMPTY, 0.0, L.YAW_MAX_DEG * math.sin(2.4 * i + 0.8))

    def straight(self, z, m=None, half=30.0, sides=(-1, 1), x_end=None, rise=0.0):
        """A rope past a single model. With x_end the rope runs from there to -X and rises by `rise` per meter."""
        for s in sides:
            y = s * L.HALF_GAUGE
            a, b = ((-half, y, z), (half, y, z)) if x_end is None else \
                ((x_end, y, z), (x_end - half, y, z + rise * half))
            o, _k = L.cyl("rope", a, b, L.ROPE_R, 6, "rope")
            o.data.materials.append(self.M["rope"])
            o.matrix_world = (m or Matrix.Identity(4)) @ o.matrix_basis

    def chair(self, m):
        d = self.a.chair
        if not d:
            print("[stage] no chair tower folder given")
            return
        name = os.path.basename(d.rstrip("/\\"))
        import tex_review as T
        o, _subs = T.load_ours(d, name, "chair")
        tex = d
        while not any(f.endswith("_BaseColor.png") for f in os.listdir(tex)) and os.path.dirname(tex) != tex:
            tex = os.path.dirname(tex)
        nm = next((f[:-len("_BaseColor.png")] for f in sorted(os.listdir(tex)) if f.endswith("_BaseColor.png")), None)
        print(f"[stage] chair tower maps: {nm}")
        if nm:
            tint = {"R": lin((0.25, 0.26, 0.275)), "G": lin(cs2_asset.PAD_RGB)} if self.a.game_colors else None
            P._assign(o, P._pbr_material(self.rig, tex, nm, tint))
        o.matrix_world = m @ Matrix.Rotation(math.pi / 2, 4, "Z")
        bpy.context.view_layer.update()
        zs = [(o.matrix_world @ v.co) for v in o.data.vertices]
        print(f"[stage] chair tower size x {min(p.x for p in zs):.2f}..{max(p.x for p in zs):.2f} y {min(p.y for p in zs):.2f}.."
              f"{max(p.y for p in zs):.2f} z {min(p.z for p in zs):.2f}..{max(p.z for p in zs):.2f}")

    @staticmethod
    def _parts(o):
        """The loose parts of a joined mesh: (lowest corner, highest corner, bone names, vertex numbers), in pack coordinates."""
        me = o.data
        up = list(range(len(me.vertices)))

        def root(a):
            while up[a] != a:
                up[a] = up[up[a]]
                a = up[a]
            return a
        seen = {}
        for v in me.vertices:                        # split seams share a position
            up[root(v.index)] = root(seen.setdefault(tuple(round(c, 3) for c in v.co), v.index))
        for e in me.edges:
            up[root(e.vertices[0])] = root(e.vertices[1])
        parts = {}
        for v in me.vertices:
            parts.setdefault(root(v.index), []).append(v)
        for vs in parts.values():
            p = [o.matrix_world @ v.co for v in vs]
            yield (Vector([min(q[i] for q in p) for i in range(3)]), Vector([max(q[i] for q in p) for i in range(3)]),
                   {o.vertex_groups[g.group].name for v in vs for g in v.groups if g.weight > 0.5}, {v.index for v in vs})

    def _pick(self, o, want):
        bpy.context.view_layer.update()
        return set().union(*(p[3] for p in self._parts(o) if want(p)))

    def _repaint(self, o, want, k):
        """The parts that `want` picks get a copy of their material, its color times k."""
        pick = self._pick(o, want)
        if not pick:
            raise SystemExit(f"{o.name}: no part to repaint")
        m = o.data.materials[0].copy()
        self._between(m, "MULTIPLY", (k, k, k, 1.0))
        o.data.materials.append(m)
        for f in o.data.polygons:
            if f.vertices[0] in pick:
                f.material_index = len(o.data.materials) - 1

    @staticmethod
    def _shadowless(o):
        """The repainted faces as their own object without a shadow: a second wheel on the snow competes with the real one."""
        new = o.copy()
        new.data = o.data.copy()
        new.name = o.name + "_wheel"
        o.users_collection[0].objects.link(new)
        last = len(o.data.materials) - 1
        for q, other in ((o, True), (new, False)):
            bm = bmesh.new()
            bm.from_mesh(q.data)
            bmesh.ops.delete(bm, geom=[f for f in bm.faces if (f.material_index == last) == other], context="FACES")
            bm.to_mesh(q.data)
            bm.free()
        new.visible_shadow = False
        return new

    def _drop(self, o, want):
        pick = self._pick(o, want)
        if not pick:
            raise SystemExit(f"{o.name}: no part to hide")
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.index in pick], context="VERTS")
        bm.to_mesh(o.data)
        bm.free()

    @staticmethod
    def _between(m, kind, rgba):
        """A mix node between the base color and its map."""
        nt = m.node_tree
        b = nt.nodes["Principled BSDF"].inputs["Base Color"]
        mix = nt.nodes.new("ShaderNodeMixRGB")
        mix.blend_type = kind
        mix.inputs[0].default_value = 1.0
        mix.inputs[2].default_value = rgba
        nt.links.new(b.links[0].from_socket, mix.inputs[1])
        nt.links.new(mix.outputs[0], b)
        return mix

    def _lift(self, m):
        """Dark gray paint becomes PACK_LIFT. Colored paint and wood stay."""
        rgb = [((c / 255.0 + 0.055) / 1.055) ** 2.4 for c in PACK_LIFT]
        mix = self._between(m, "LIGHTEN", (*rgb, 1.0))
        nt = m.node_tree
        hsv, less = nt.nodes.new("ShaderNodeSeparateColor"), nt.nodes.new("ShaderNodeMath")
        hsv.mode, less.operation = "HSV", "LESS_THAN"
        less.inputs[1].default_value = 0.35
        nt.links.new(mix.inputs[1].links[0].from_socket, hsv.inputs[0])
        nt.links.new(hsv.outputs[1], less.inputs[0])
        nt.links.new(less.outputs[0], mix.inputs[0])

    def pack(self, name, path, small=False):
        """One station as an input of ski_icons_3d.py. The line end is -X in lift_tbar.py and +Y in a pack. The fences stay out, they
        shrink the wheel. `small` = for the transparent menu picture, the dark paint is lifted."""
        turn = Matrix.Rotation(-math.pi / 2, 4, "Z")
        inst = [self.put(name, turn)]
        ang = math.radians(PACK_BAR_DEG[name])
        rope = turn @ Vector((L.BULL_R * math.cos(ang), L.BULL_R * math.sin(ang), L.STATION_ROPE_Z))
        before = set(bpy.data.objects)
        self.bar(rope, ang, L.REACH_EMPTY, 0.0)
        new = [o for o in bpy.data.objects if o not in before]
        for o in new:
            if "Stick" in o.name:
                for v in o.data.vertices:
                    v.co += v.normal * PACK_STICK_FAT
                self._between(o.data.materials[0], "MIX", (*PACK_STICK, 1.0))
        inst += new
        self._repaint(inst[0], lambda p: "Bullwheel" in p[2], PACK_WHEEL_SMALL if small else PACK_WHEEL)
        inst.append(self._shadowless(inst[0]))
        for o in new:
            if "Hanger" in o.name:
                self._repaint(o, lambda p: 2.1 < p[0].z and p[1].z < 2.6, PACK_DRUM)
        if "Base" in name:
            self._drop(inst[0], lambda p: p[1].z < 1.4 and (p[1].x < -1.4 or p[1].y < -2.9 or (p[0].x > 3.6 and p[1].y < -0.3)))
        else:                                        # the stop switch and its red cord stand right behind the bar
            self._drop(inst[0], lambda p: p[1].z < 1.2 and p[1].x < -0.2 and p[0].y > 1.2)
            near = self._pick(inst[0], lambda p: p[1].y < -3.0)
            for v in inst[0].data.vertices:
                if v.index in near:
                    v.co += inst[0].matrix_world.inverted().to_3x3() @ Vector((0, PACK_WEIGHT_IN, 0))
        if small:
            for m in {m for o in inst for m in o.data.materials}:
                self._lift(m)
        for o in [q for q in bpy.data.objects if q not in inst]:
            bpy.data.objects.remove(o, do_unlink=True)
        for im in {n.image for o in inst for m in o.data.materials for n in m.node_tree.nodes if n.type == "TEX_IMAGE"}:
            im.pack()                                # the tinted base color exists only in memory
        bpy.ops.wm.save_as_mainfile(filepath=path)
        print(f"[stage] pack {name}: {len(inst)} objects")

    def shoot(self, shot):
        key, eye, tgt, lens, res = SHOTS[shot]
        self.set_scene(key)
        self.cam.location = eye
        self.cam.rotation_euler = (Vector(tgt) - Vector(eye)).to_track_quat("-Z", "Y").to_euler()
        self.cam.data.lens = lens
        self.cam.data.clip_start = 0.05
        # the sun stands on the camera's side, 50 degrees to the left: every picture shows a lit face and a shaded face
        d = Vector(eye) - Vector(tgt)
        az = math.atan2(d.y, d.x) + math.radians(-50.0)
        e = math.radians(SUN_EL)
        s = Vector((math.cos(az) * math.cos(e), math.sin(az) * math.cos(e), math.sin(e)))
        self.sun.rotation_euler = (-s).to_track_quat("-Z", "Y").to_euler()
        for n in self.world.node_tree.nodes:
            if n.type == "TEX_SKY":
                n.sun_rotation = az - math.pi
        self.sc.camera = self.cam
        self.sc.render.resolution_x, self.sc.render.resolution_y = res
        self.sc.render.resolution_percentage = 100
        self.sc.render.film_transparent = False
        p = os.path.join(self.a.out, shot + ".png")
        self.sc.render.filepath = p
        bpy.ops.render.render(write_still=True)
        print(f"[stage] {shot} -> {os.path.basename(p)}")


def main():
    a = args_()
    a.out = os.path.abspath(a.out)
    os.makedirs(a.out, exist_ok=True)
    if a.packs:
        if not a.baked:
            raise SystemExit("--packs shows the finished files: pass --baked")
        os.makedirs(a.packs, exist_ok=True)
        for n in L.STATIONS:                         # a pack removes everything else, so each one gets its own stage
            for small in (False, True):
                Stage(a).pack(n, os.path.join(os.path.abspath(a.packs), n + ("_small" if small else "") + ".blend"), small)
        print("[stage] PASS")
        return
    want = a.shots.split(",") if a.shots else list(SHOTS)
    for s in want:
        if s not in SHOTS:
            raise SystemExit(f"unknown shot {s}")
    st = Stage(a)
    for s in sorted(want, key=lambda k: list(SHOTS).index(k)):
        st.shoot(s)
    print("[stage] PASS")


if __name__ == "__main__":
    main()
