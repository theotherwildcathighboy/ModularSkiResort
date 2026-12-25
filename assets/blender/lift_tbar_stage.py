"""
lift_tbar_stage.py - preview pictures of the T-bar models (lift_tbar.py). Previews only: nothing here is exported.

    blender --background --factory-startup -t 4 --python-exit-code 1 --python assets/blender/lift_tbar_stage.py -- \
            --textures <assets/textures> --out <folder> [--chair <folder of SkiLiftTowerFG8Q>] [--scripts <vanilla scripts>] \
            [--bench <vanilla cache>] [--shots a,b] [--samples 32]

What is real and what is a stand-in
-----------------------------------
- Meshes: the LOD0 meshes of lift_tbar.py. Materials: our scan sets and colors, projected by box. The baked maps come later.
- Stand-ins: the snow and grass ground, the riders (skier_gear mannequin), the tower numbers, the rope between the towers (the
  game draws its own cable) and the wall lamp (a vanilla prop, a sub-object row later).
- The chair tower is the built FBX with its own maps.

World frame: uphill = +X. The base stands at x 0, turned by 180 degrees. The top station stands at TOP_X, not turned.
"""

import argparse
import math
import os
import sys

import bpy
import mathutils
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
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
SUN_EL = 36.0
WALL_LIGHT = "WallLightShortRange01"      # one variant of the vanilla placeholder WallLightShortRangeRandom01
JACKETS = ((0.75, 0.13, 0.10), (0.08, 0.25, 0.55), (0.90, 0.62, 0.08), (0.10, 0.45, 0.35), (0.35, 0.12, 0.42))

# shot: (scene, eye, target, lens mm at 24 mm sensor height, resolution)
W = (1600, 900)
Q = (1200, 900)
V = (900, 1100)
SHOTS = {
    "line_long": ("line", (39.0, -64.0, 15.0), (42.0, 0.0, 9.3), 41, (2000, 640)),
    "line_track": ("line", (9.5, -5.2, 3.0), (30.0, -1.2, 6.6), 26, W),
    "line_city": ("line", (-34.0, -46.0, 34.0), (22.0, 0.0, 3.0), 34, W),
    "line_load": ("line", (3.6, -8.6, 2.3), (0.5, -0.4, 1.75), 27, W),
    "line_unload": ("line", (75.5, -7.6, 16.9), (81.6, -0.9, 16.4), 26, W),
    "line_down": ("line", (72.0, 5.5, 18.6), (40.0, 0.0, 9.0), 28, W),
    "bar_loaded": ("line", (17.6, -5.6, 4.0), (16.4, -1.4, 3.85), 30, Q),
    "bar_loaded_side": ("line", (16.1, -8.6, 3.9), (16.1, -1.6, 4.0), 38, Q),
    "bar_loaded_back": ("line", (11.6, -3.4, 2.9), (16.6, -1.55, 3.75), 40, Q),
    "bar_empty": ("line", (14.6, 6.4, 3.6), (12.9, 1.6, 3.55), 44, Q),
    "summer": ("summer", (-15.0, -21.0, 9.5), (10.0, 0.0, 2.6), 30, W),
    "compare": ("compare", (-9.5, -17.0, 4.6), (0.0, 0.3, 4.2), 32, W),
    "hanger_34": ("bar", (2.3, -3.7, 1.9), (0.0, -0.15, 1.72), 31, V),
    "hanger_close": ("bar", (1.2, -1.9, 2.75), (0.0, -0.12, 2.55), 40, Q),
    "tower_front": ("tower", (-11.0, 0.0, 2.2), (0.0, 0.0, 2.05), 48, V),
    "tower_side": ("tower", (0.0, -11.0, 2.2), (0.0, 0.0, 2.05), 48, V),
    "tower_34": ("tower", (-6.5, -7.5, 4.6), (0.0, 0.0, 2.0), 46, V),
    "tower_eye": ("tower", (-3.4, -4.2, 1.65), (0.0, -0.1, 2.25), 26, V),
    "tower_head": ("tower", (-2.6, -3.4, 4.6), (0.0, -0.75, 3.3), 34, Q),
    "tower_wheels": ("tower", (-1.5, -3.6, 3.25), (0.0, -1.45, 3.1), 44, Q),
    "tower_three": ("towers3", (-12.0, -13.0, 4.5), (0.0, 0.0, 1.9), 44, W),
    "base_front": ("base", (-17.0, 0.0, 2.4), (0.0, 0.0, 1.8), 50, Q),
    "base_side": ("base", (0.6, 17.0, 2.6), (0.6, 0.0, 1.7), 44, Q),
    "base_34": ("base", (-9.5, 10.5, 5.2), (0.5, 0.0, 1.75), 48, W),
    "base_back": ("base", (11.5, 8.5, 4.8), (0.6, 0.0, 1.75), 46, W),
    "base_drive": ("base", (-2.5, -4.0, 2.1), (0.2, 0.0, 2.2), 32, Q),
    "base_wheels": ("base", (-5.6, 4.6, 3.1), (-2.9, 1.2, 3.1), 44, Q),
    "base_eye": ("base", (2.2, 5.2, 1.65), (-0.7, 0.2, 2.0), 20, W),
    "base_hut": ("base", (0.2, 5.0, 1.9), (3.3, 0.9, 1.5), 28, Q),
    "top_front": ("top", (-14.0, 0.0, 2.4), (0.0, 0.0, 1.7), 48, Q),
    "top_side": ("top", (0.6, -14.0, 2.6), (0.6, 0.0, 1.6), 44, Q),
    "top_34": ("top", (-8.0, -8.5, 4.8), (0.6, 0.0, 1.65), 46, W),
    "top_back": ("top", (9.0, 7.5, 4.6), (0.6, 0.0, 1.6), 44, W),
    "top_eye": ("top", (-5.0, -3.6, 1.65), (0.3, -0.2, 2.0), 22, W),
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
    ap.add_argument("--samples", type=int, default=32)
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
        im = bpy.data.images.new("LB_" + kind, w, h, float_buffer=True)
        im.colorspace_settings.name = "Linear Rec.709"
        im.pixels.foreach_set(base.ravel())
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
            parts, info = L.build(n)
            bpy.context.view_layer.update()
            ob = L.join(n, parts, self.M)
            ob.hide_render = True
            self.mesh[n], self.info[n] = ob, info
            self.keep.add(ob)
        self.lamp = self._lamp()
        self.scene = None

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
            self.put(self.lamp, m @ Matrix.Translation((x, y + s * 0.01, z + 2.20))
                     @ Matrix.Rotation(math.pi if s > 0 else 0.0, 4, "Z"))

    def number(self, m, rope_z, text):
        az = rope_z + L.ARM_OVER_ROPE - L.ARM_H / 2 - 0.02 - L.PLATE[1] / 2
        for s in (-1, 1):
            cu = bpy.data.curves.new("num", "FONT")
            cu.body, cu.size, cu.align_x, cu.align_y = text, 0.21, "CENTER", "CENTER"
            cu.materials.append(self.M["safety_black"])
            o = bpy.data.objects.new("num", cu)
            self.sc.collection.objects.link(o)
            o.matrix_world = m @ Matrix.Translation((s * 0.0135, -0.88 + L.PLATE[0] / 2, az)) \
                @ Matrix.Rotation(s * math.pi / 2, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "X")

    def tower(self, name, m, text):
        self.put(name, m)
        self.number(m, L.TOWERS[name], text)

    def bar(self, rope, yaw, reach, rake):
        m = Matrix.Translation(rope) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Rotation(math.radians(rake), 4, "Y")
        self.put("SkiTBarHangerA", m)
        ms = m @ Matrix.Translation((0, L.AXIS_Y, -reach))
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

    def loaded(self, x, rope_z, grade_fn, seed):
        """A loaded bar on the up lane at rope point x: the reach that puts the crossbar 0.8 m over the snow."""
        a = math.radians(L.RAKE_DEG)
        s = L.REACH_EMPTY
        for _ in range(60):
            over = rope_z - s * math.cos(a) - grade_fn(x - s * math.sin(a))
            s += (over - L.BAR_OVER_SNOW) * 0.6
        if not L.REACH_EMPTY <= s <= L.REACH_MAX:
            raise RuntimeError(f"loaded bar at x {x}: reach {s:.2f}")
        p = self.bar((x, -L.HALF_GAUGE, rope_z), 0.0, s, L.RAKE_DEG)
        rx = p.x + 0.115
        g = (grade_fn(rx + 0.3) - grade_fn(rx - 0.3)) / 0.6
        for k, sy in enumerate((-1, 1)):
            c = JACKETS[(seed + k * 2) % len(JACKETS)]
            self.person((rx, p.y + sy * 0.31, grade_fn(rx)), 0.0, c, JACKETS[(seed + k + 1) % len(JACKETS)], g, -4.0)
        return s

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
        yc = -(L.HALF_GAUGE - L.AXIS_Y)
        self.ribbon(fn, x0, x1, yc - 1.15, yc + 1.05, 0.006, "track")
        for s in (-1, 1):
            for k in (-1, 1):
                y = yc + s * 0.31 + k * 0.10
                self.ribbon(fn, x0, x1, y - 0.045, y + 0.045, 0.012, "rut")

    # ---- the line ----
    def line(self, summer=False):
        fn = ground
        self.slab(fn, -60.0, 170.0, summer)
        if not summer:
            self.track(fn, -1.0, 79.0)
        flip = Matrix.Rotation(math.pi, 4, "Z")
        self.station("SkiTBarBaseA", flip)
        gt = ground(TOP_X)
        self.station("SkiTBarTopA", Matrix.Translation((TOP_X, 0, gt)))
        towers = (("SkiTBarTower32A", T1_X, "1"), ("SkiTBarTower35A", T2_X, "2"))
        for nm, x, t in towers:
            self.tower(nm, Matrix.Translation((x, 0, ground(x))), t)
        pts = [(-L.BASE_ANCHORS["up"][0], L.STATION_ROPE_Z)] + [(x, ground(x) + L.TOWERS[nm]) for nm, x, _t in towers] \
            + [(TOP_X + L.TOP_ANCHORS["up"][0], gt + L.STATION_ROPE_Z)]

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
        # empty bars come down, every 9 m
        for i, x in enumerate(np.arange(12.7, 80.0, 9.0)):
            self.bar((x, L.HALF_GAUGE, rope(x)), math.pi, L.REACH_EMPTY, 0.0)
        reaches = []
        for i, x in enumerate(np.arange(8.4, 76.0, 9.0)):
            if summer or i in (4,):
                self.bar((x, -L.HALF_GAUGE, rope(x)), 0.0, L.REACH_EMPTY, 0.0)
            else:
                reaches.append(round(self.loaded(x, rope(x), fn, i), 2))
        print(f"[stage] reach of the loaded bars: {reaches}")
        # around the bull wheels: one empty bar behind each
        for cx, cz, ang in ((0.0, L.STATION_ROPE_Z, math.radians(200)), (TOP_X, gt + L.STATION_ROPE_Z, math.radians(20))):
            p = Vector((cx + L.BULL_R * math.cos(ang), L.BULL_R * math.sin(ang), cz))
            self.bar(p, ang + math.pi / 2, L.REACH_EMPTY, 0.0)
        if summer:
            self.person((3.8, -5.4, 0.0), math.pi)
            return
        # two riders wait at the load point, the bar comes from behind
        self.loaded(2.2, L.STATION_ROPE_Z, fn, 3)
        for k in range(3):
            for j, dy in enumerate((-0.31, 0.31)):
                self.person((-2.0 - 1.9 * k, -(L.HALF_GAUGE - L.AXIS_Y) + dy - 0.25 * k, 0.0), math.radians(2 * k),
                            JACKETS[(k + 2 * j) % 5], JACKETS[(k + j + 2) % 5])
        # riders leave at the top
        for j, (x, y, a) in enumerate(((81.6, -4.0, -55.0), (82.6, -5.0, -65.0))):
            self.person((x, y, ground(x)), math.radians(a), JACKETS[j], JACKETS[j + 2])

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
            self.tower("SkiTBarTower32A", I, "7")
            self.straight(L.TOWERS["SkiTBarTower32A"])
            self.bar((1.5, L.HALF_GAUGE, 3.2), math.pi, L.REACH_EMPTY, 0.0)
            self.person((-0.7, 1.05, 0.0), math.radians(200))
        elif key == "towers3":
            for i, nm in enumerate(L.TOWERS):
                m = Matrix.Translation(((i - 1) * 6.5 * 0.7, (1 - i) * 6.5 * 0.7, 0))
                self.tower(nm, m, str(i + 1))
                self.straight(L.TOWERS[nm], m, 1.6)
            self.person((-1.6, -2.6, 0.0), math.radians(220))
        elif key == "bar":
            z = 3.0
            self.straight(z, Matrix.Translation((0, L.HALF_GAUGE, 0)), 30.0, (-1,))
            self.bar((0, 0, z), 0.0, L.REACH_EMPTY, 0.0)
            self.person((-1.5, 0.1, 0.0), math.radians(-60))
        elif key == "base":
            self.station("SkiTBarBaseA", I)
            self.straight(L.STATION_ROPE_Z, I, 30.0, (-1, 1), L.BASE_ANCHORS["up"][0], GRADE)
            for ang in (math.radians(-35),):
                self.bar(Vector((L.BULL_R * math.cos(ang), L.BULL_R * math.sin(ang), L.STATION_ROPE_Z)), ang + math.pi / 2,
                         L.REACH_EMPTY, 0.0)
            self.person((-1.05, 3.1, 0.0), math.radians(230))
        elif key == "top":
            self.station("SkiTBarTopA", I)
            self.straight(L.STATION_ROPE_Z, I, 30.0, (-1, 1), L.TOP_ANCHORS["up"][0], -GRADE * 0.0 - 0.10)
            self.bar(Vector((L.BULL_R * math.cos(0.5), L.BULL_R * math.sin(0.5), L.STATION_ROPE_Z)), 0.5 + math.pi / 2,
                     L.REACH_EMPTY, 0.0)
            self.person((1.5, -3.0, 0.0), math.radians(170))
        elif key == "compare":
            self.tower("SkiTBarTower32A", Matrix.Translation((0, -4.2, 0)), "4")
            self.straight(3.2, Matrix.Translation((0, -4.2, 0)), 40.0)
            self.chair(Matrix.Translation((0, 3.6, 0)))
            self.person((-1.2, -0.9, 0.0), math.radians(200))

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
            P._assign(o, P._pbr_material(self.rig, tex, nm, None))
        o.matrix_world = m @ Matrix.Rotation(math.pi / 2, 4, "Z")
        bpy.context.view_layer.update()
        zs = [(o.matrix_world @ v.co) for v in o.data.vertices]
        print(f"[stage] chair tower size x {min(p.x for p in zs):.2f}..{max(p.x for p in zs):.2f} y {min(p.y for p in zs):.2f}.."
              f"{max(p.y for p in zs):.2f} z {min(p.z for p in zs):.2f}..{max(p.z for p in zs):.2f}")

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
