"""
ski_bus_station_stage.py - preview pictures of the Ski Bus Station with street, coaches, people, vanilla props and our shipped
small stop and lodge. Preview only: nothing here is exported.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/ski_bus_station_stage.py -- \
            --data <copy of shipped meshes> --scripts <vanilla-detail-benchmark.data/scripts> --cache <vlib cache> \
            --textures <assets/textures of the main checkout> --route <sweep.json> --out <folder> --job day|close|sides|sidesnight|numbers|icon|pair|night|snow|plan|sweep|hill

World: X = right seen from the street, Y = depth into the lot (street edge at -20), Z up. A plan point (y, d) of the build
script is the world point (y, d - 20). Preview stand-ins: trees, people, snow heaps, text of the boards, tiled textures.
"""
import argparse
import json
import math
import os
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import asset_view as AV              # noqa: E402
import cs2_bake                      # noqa: E402
import cs2_bldg as K                 # noqa: E402
import cs2_signset                   # noqa: E402
import ski_bus_station as S          # noqa: E402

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
lin = lambda c: tuple((v / 12.92) if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in c)
LED_RED = (1.0, 0.012, 0.008)
FONTS = {"letters": lambda: cs2_signset.typeface_path(cs2_signset.typeface("bahnschrift_semibold")),   # the small stop's letters
         "digits": lambda: os.path.join(cs2_signset.FONT_DIR, "consolab.ttf")}                       # a 1 with a flag and a foot
AMBER = (1.0, 0.55, 0.12)
W = lambda y, d, z=0.0: Vector((y, d - S.HALF, z))


def small(im, px=1024):
    if im.size[0] > px:
        im.scale(px, max(1, int(im.size[1] * px / im.size[0])))
    return im


class Look:
    def __init__(self, textures):
        self.root, self.m, self.means = textures, {}, {}

    def plain(self, name, rgb, rough=0.8, metal=0.0, emit=None, power=0.0):
        if name in self.m:
            return self.m[name]
        m, nt, b = AV._mat(name)
        b.inputs["Base Color"].default_value = (*lin(rgb), 1)
        b.inputs["Roughness"].default_value = rough
        b.inputs["Metallic"].default_value = metal
        if emit:
            b.inputs["Emission Color"].default_value = (*emit, 1)
            b.inputs["Emission Strength"].default_value = power
        self.m[name] = m
        return m

    def tiled(self, name, tset, rgb, rough=None, metal=0.0, noise=0.0, corrugated=None, bump=0.9):
        """A tiled scan in meters (the UV layer holds meters / tile), tinted to a mean color."""
        if name in self.m:
            return self.m[name]
        m, nt, b = AV._mat(name)
        L = nt.links.new
        d = os.path.join(self.root, tset)
        im = small(bpy.data.images.load(cs2_bake.find_set_map(d, "Color"), check_existing=True))
        if tset not in self.means:
            a = np.empty(im.size[0] * im.size[1] * 4, np.float32)
            im.pixels.foreach_get(a)
            c = a.reshape(-1, 4)[:, :3]
            # a 16 bit file is held as linear floats, an 8 bit file as stored
            self.means[tset] = (c if im.is_float else np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)).mean(0)
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = im
        mx = nt.nodes.new("ShaderNodeMix")
        mx.data_type, mx.blend_type, mx.clamp_result = "RGBA", "MULTIPLY", False
        mx.inputs[0].default_value = 1.0
        mx.inputs[7].default_value = (*[x / max(y, 1e-3) for x, y in zip(lin(rgb), self.means[tset])], 1)
        L(t.outputs[0], mx.inputs[6])
        col = mx.outputs[2]
        if noise:                                           # wide soft stains, so a large surface is not one color
            geo, n = nt.nodes.new("ShaderNodeNewGeometry"), nt.nodes.new("ShaderNodeTexNoise")
            n.inputs["Scale"].default_value, n.inputs["Detail"].default_value = 0.22, 5.0
            L(geo.outputs["Position"], n.inputs["Vector"])
            mr = nt.nodes.new("ShaderNodeMapRange")
            mr.inputs[1].default_value, mr.inputs[2].default_value = 0.3, 0.7
            mr.inputs[3].default_value, mr.inputs[4].default_value = 1 - noise, 1 + noise
            L(n.outputs[0], mr.inputs[0])
            m2 = nt.nodes.new("ShaderNodeMix")
            m2.data_type, m2.blend_type, m2.clamp_result = "RGBA", "MULTIPLY", False
            m2.inputs[0].default_value = 1.0
            L(col, m2.inputs[6])
            L(mr.outputs[0], m2.inputs[7])
            col = m2.outputs[2]
        L(col, b.inputs["Base Color"])
        nrm = cs2_bake.find_set_map(d, "NormalGL")
        out = None
        if nrm:
            ti = nt.nodes.new("ShaderNodeTexImage")
            ti.image = small(bpy.data.images.load(nrm, check_existing=True))
            ti.image.colorspace_settings.name = "Non-Color"
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nm.inputs[0].default_value = bump
            L(ti.outputs[0], nm.inputs["Color"])
            out = nm.outputs[0]
        if corrugated:
            geo, w = nt.nodes.new("ShaderNodeNewGeometry"), nt.nodes.new("ShaderNodeTexWave")
            w.wave_type, w.bands_direction, w.wave_profile = "BANDS", "X", "SIN"
            w.inputs["Scale"].default_value = 0.314 / corrugated     # one wave per pitch
            L(geo.outputs["Position"], w.inputs["Vector"])
            bp = nt.nodes.new("ShaderNodeBump")
            bp.inputs["Strength"].default_value, bp.inputs["Distance"].default_value = 0.9, 0.018
            L(w.outputs[1], bp.inputs["Height"])
            if out:
                L(out, bp.inputs["Normal"])
            out = bp.outputs[0]
        if out:
            L(out, b.inputs["Normal"])
        rp = cs2_bake.find_set_map(d, "Roughness")
        if rough is None and rp:
            ti = nt.nodes.new("ShaderNodeTexImage")
            ti.image = small(bpy.data.images.load(rp, check_existing=True))
            ti.image.colorspace_settings.name = "Non-Color"
            L(ti.outputs[0], b.inputs["Roughness"])
        else:
            b.inputs["Roughness"].default_value = 0.6 if rough is None else rough
        b.inputs["Metallic"].default_value = metal
        self.m[name] = m
        return m

    def kit(self, key, light):
        if key in self.m:
            return self.m[key]
        if key == S.FACE:
            return self.plain(key, (0.02, 0.02, 0.022), 0.35)
        if key in (S.D.GLASS_KEY, "glass"):
            m = AV.clear_glass(key)
            next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Alpha"].default_value = 0.24
            self.m[key] = m
            return m
        if key == "skylight":
            return self.plain(key, (0.80, 0.83, 0.84), 0.38, emit=(1, 0.70, 0.40) if light == "dusk" else (0.9, 0.95, 1.0), power=2.6 if light == "dusk" else 0.10)
        if key == "light_warm":
            return self.plain(key, (1, 0.9, 0.75), 0.5, emit=(1, 0.72, 0.42), power=9.0 if light == "dusk" else 1.2)
        q = K.BLDG_MATERIALS[key]
        rough = None if q.smooth is None else 1 - q.smooth
        if q.set is None:
            return self.plain(key, q.target_srgb, 0.6 if rough is None else rough, q.metal)
        return self.tiled(key, q.set, q.target_srgb, rough, q.metal, noise=0.10 if key.startswith("pad") else 0.0,
                          corrugated=S.D.CORR_PITCH if key == "roof_metal" and hasattr(S.D, "CORR_PITCH") else 0.074 if key == "roof_metal" else None)


def meter_uv(o, tile):
    """Boards, sheets and slabs run level: u = the level direction in the face, v = the other one."""
    me = o.data
    lay = me.uv_layers.new(name="M")
    for p in me.polygons:
        n = p.normal
        u = Vector((0, 1, 0)) if abs(n.z) > 0.7 else Vector((0, 0, 1)).cross(n).normalized()
        v = n.cross(u)
        for li in p.loop_indices:
            c = me.vertices[me.loops[li].vertex_index].co
            lay.data[li].uv = (c.dot(u) / tile[0], c.dot(v) / tile[1])


BAKED = {}


def baked_station(folder, tiles, light, at=(0, 0)):
    """The exported files with their maps, and the digit tiles at the places of the board table. The board shows a sample: 07:45, 41 seats."""
    objs = AV.built_objects(folder, ((1, 1, 1),) * 3, 40.0)
    c = np.array([v.co[:] for o in objs for v in o.data.vertices])
    lo, hi = c.min(0), c.max(0)
    print("[baked] bounds", lo.round(2), hi.round(2), "tris", [o["tris"] for o in objs])
    if abs(-hi[0] - S_BOUNDS[0]) > 0.02 and abs(lo[0] - S_BOUNDS[0]) > 0.02:
        raise RuntimeError("the files have another frame than the picture")
    turn = Matrix.Identity(4) if abs(lo[0] - S_BOUNDS[0]) < 0.02 else Matrix.Rotation(math.pi, 4, "Z")
    glow = 1.0 if light == "dusk" else 0.15                 # the prefab's intensity is 1. In sunlight the paint wins, as at the small stop
    for o in objs:
        o.matrix_world = Matrix.Translation((at[0], at[1], 0)) @ turn
        if o.get("glass"):
            next(n for n in o.data.materials[0].node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Alpha"].default_value = 0.24
            continue
        m = o.data.materials[0]
        next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Emission Strength"].default_value = glow
        g = m.copy()                                        # the ground keeps less snow than the roofs in the winter picture
        o.data.materials.append(g)
        for p in o.data.polygons:
            p.material_index = int(max(o.data.vertices[i].co.z for i in p.vertices) < 0.2)
        BAKED.update(roof=m, ground=g)
    lib = {}
    for i, row in enumerate(S.board_table()):
        name = f"SkiNumTileT{6 if row['face'].startswith('pylon') else 7}N{'074541'[i % 6]}C"
        if name not in lib:
            lib[name] = AV.built_objects(os.path.join(tiles, name), ((1, 1, 1),) * 3, 0.5)[0]
            lib[name].hide_render = True
            next(n for n in lib[name].data.materials[0].node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Emission Strength"].default_value = glow
        q = lib[name].copy()
        q.hide_render = False
        bpy.context.scene.collection.objects.link(q)
        x, y, z = row["at"]                                 # prefab to picture: (-x, -z, y), a turn about the vertical changes its sign twice
        q.matrix_world = Matrix.Translation((at[0] - x, at[1] - z, y)) @ Matrix.Rotation(math.radians(-row["yaw"]), 4, "Z") @ turn
    return objs


S_BOUNDS = (-13.8, 12.3)


def station(look, light, at=(0, 0)):
    parts = S.build()
    m = Matrix.Translation((at[0], at[1], 0)) @ Matrix(((0, 1, 0, 0), (-1, 0, 0, 0), (0, 0, 1, 0), (0, 0, 0, 1)))
    out = []
    for o, key in parts:
        q = K.BLDG_MATERIALS.get(key)
        meter_uv(o, q.tile_m if q and q.tile_m else (1, 1))
        o.data.materials.clear()
        o.data.materials.append(look.kit(key, light))
        o.matrix_world = m
        o["key"] = key
        if key in (S.D.GLASS_KEY, "glass"):
            o["glass"] = 1
        out.append(o)
    return out


def text(s, at, w, h, mat, rot=None, bold=0.012, align="CENTER", font=None):
    cu = bpy.data.curves.new("txt", "FONT")
    cu.body, cu.align_x, cu.align_y = s, align, "CENTER"
    cu.offset, cu.resolution_u = bold, 3
    if font:
        cu.font = bpy.data.fonts.load(FONTS[font](), check_existing=True)
    o = bpy.data.objects.new("txt", cu)
    bpy.context.scene.collection.objects.link(o)
    bpy.context.view_layer.update()
    k = min(w / max(o.dimensions.x, 1e-3), h / max(o.dimensions.y, 1e-3))
    o.matrix_world = Matrix.Translation(at) @ (rot or Matrix.Identity(4)) @ Matrix.Scale(k, 4)
    cu.materials.append(mat)
    return o


def on_face(q, s, mat, u=0.5, v=0.5, w=0.8, h=0.6, off=(0, 0), align="CENTER", font="digits"):
    """Text on a face given by its four corners as read (depot frame)."""
    P = [Vector((y + off[0], -x + off[1], z)) for x, y, z in q]
    ex, ez = P[1] - P[0], P[3] - P[0]
    n = ex.cross(ez).normalized()
    R = Matrix((ex.normalized(), ez.normalized(), n)).transposed().to_4x4()
    return text(s, P[0] + ex * u + ez * v + n * 0.012, ex.length * w, ez.length * h, mat, R, align=align, font=font)


def icon(q, kind, mat, u, v, h, off=(0, 0)):
    """A clock or a seated person on a face: signs that need no translation."""
    P = [Vector((y + off[0], -x + off[1], z)) for x, y, z in q]
    ex, ez = (P[1] - P[0]), (P[3] - P[0])
    o = P[0] + ex * u + ez * v + ex.cross(ez).normalized() * 0.012
    a, b, r = ex.normalized(), ez.normalized(), ez.length * h / 2
    ring = lambda cx, cy, rr, n=24: [(cx + rr * math.cos(2 * math.pi * i / n), cy + rr * math.sin(2 * math.pi * i / n)) for i in range(n)]
    F = []
    if kind == "clock":
        o1, i1 = ring(0, 0, 1), ring(0, 0, 0.80)
        F = [[o1[i], o1[(i + 1) % 24], i1[(i + 1) % 24], i1[i]] for i in range(24)]
        F += [[(-0.08, -0.08), (0.08, -0.08), (0.08, 0.62), (-0.08, 0.62)], [(-0.08, -0.08), (0.50, -0.08), (0.50, 0.08), (-0.08, 0.08)]]
    else:
        F = [ring(-0.22, 0.72, 0.25), [(-0.48, -0.30), (0.02, -0.30), (0.02, 0.40), (-0.48, 0.40)], [(-0.48, -0.42), (0.52, -0.42), (0.52, -0.12), (-0.48, -0.12)],
             [(0.26, -0.98), (0.52, -0.98), (0.52, -0.12), (0.26, -0.12)], [(-0.80, -0.62), (0.10, -0.62), (0.10, -0.50), (-0.80, -0.50)], [(-0.80, -0.62), (-0.62, -0.62), (-0.62, 0.42), (-0.80, 0.42)]]
    v_, f_ = [], []
    for g in F:
        f_.append(tuple(range(len(v_), len(v_) + len(g))))
        v_ += [(o + a * (x * r) + b * (y * r))[:] for x, y in g]
    me = bpy.data.meshes.new("icon")
    me.from_pydata(v_, [], f_)
    me.materials.append(mat)
    bpy.context.scene.collection.objects.link(bpy.data.objects.new("icon", me))


def boards(look, light, at=(0, 0)):
    """The departure board of the block model. SKI BUS and the black plates are parts of the model. The text is a sample: it is live in the game."""
    p = 1.1 if light == "dusk" else 1.5
    amb = look.plain("led_amber", (0.9, 0.6, 0.2), 0.5, emit=AMBER, power=p)
    wht = look.plain("led_white", (0.9, 0.9, 0.88), 0.5, emit=(0.9, 0.92, 1.0), power=p * 0.6)
    num = look.plain("num_white", (0.93, 0.92, 0.88), 0.5, emit=(1, 1, 1), power=0.5 if light == "dusk" else 0.05)
    for name, q in S.live_faces():
        show = iter("07:4541")                              # a sample: the game writes the digits
        for what, u, v, w, h in S.digit_fields(name):
            if w:
                on_face(q, next(show), amb, u, v, w, h, at)
            else:
                icon(q, what, wht, u, v, h, at)
    for k in range(S.BAYS):
        y, d = S.sign_at(k)
        x = S.xd(d)
        for sy in (1, -1):
            a, b = (x + 0.25, x - 0.25) if sy > 0 else (x - 0.25, x + 0.25)
            q = [(a, y + sy * 0.055, 2.57), (b, y + sy * 0.055, 2.57), (b, y + sy * 0.055, 3.18), (a, y + sy * 0.055, 3.18)]
            on_face(q, str(k + 1), num, w=0.7, h=0.78, off=at)


def poly(name, pts, z, mat):
    me = bpy.data.meshes.new(name)
    me.from_pydata([(x, y, z) for x, y in pts], [], [tuple(range(len(pts)))])
    me.update()
    if me.polygons[0].normal.z < 0:
        me.flip_normals()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    me.materials.append(mat)
    meter_uv(o, (3.0, 3.0))
    return o


def block(name, pts, z, mat):
    """A flat top with sides down to the ground."""
    poly(name + "s", pts, z, mat)
    n = len(pts)
    me = bpy.data.meshes.new(name)
    me.from_pydata([(x, y, h) for h in (0.0, z) for x, y in pts], [], [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)])
    me.materials.append(mat)
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    meter_uv(o, (3.0, 3.0))
    return o


rect = lambda x0, y0, x1, y1: [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]


def grounds(look, snow=False, at=(0, 0), street=(-70, 70), plan=False):
    asph = look.tiled("asphalt", "Concrete034", (0.235, 0.237, 0.245) if not snow else (0.30, 0.31, 0.325), 0.86 if not snow else 0.55, noise=0.22, bump=0.15)
    paint = look.plain("paint", (0.80, 0.80, 0.78), 0.7)
    yellow = look.plain("paint_y", (0.80, 0.62, 0.16), 0.7)
    walk = look.kit("pad_concrete", "day")
    edge = look.kit("pad_edge", "day")
    ox, oy = at
    f = oy - 20.0
    O = [poly("lot", rect(ox - 20, f, ox + 20, f + 40), 0.012, asph)]
    a, b = street
    O.append(poly("street", rect(a, f - 13.0, b, f - 3.0), 0.010, asph))
    # near sidewalk with the two driveways left open, far sidewalk
    gaps = [(ox - 20, ox - 12.0), (ox + 10.2, ox + 19.6)]
    xs = [a] + [v for g in gaps for v in g] + [b]
    for i in range(0, len(xs), 2):
        p, q = xs[i], xs[i + 1]
        if p == ox - 12.0:                              # the piece before the plaza: its ends give way to the coaches
            O.append(block(f"walk{i}", [(ox - 10.2, f - 3.0), (ox + 3.8, f - 3.0), (ox + 7.2, f - 1.5), (ox + 9.6, f + 0.25), (ox - 12.0, f + 0.25), (ox - 11.2, f - 1.5)], 0.15, walk))
            p, q = ox - 10.2, ox + 3.8
        else:
            O.append(block(f"walk{i}", rect(p, f - 3.0, q, f), 0.15, walk))
        O.append(poly(f"walkedge{i}", rect(p, f - 3.0, q, f - 2.8), 0.153, edge))
    for i, (p, q) in enumerate(gaps):
        O.append(poly(f"drive{i}", rect(p, f - 3.0, q, f), 0.016, asph))
    O.append(poly("mouths", rect(ox - 12.2, f - 3.0, ox + 10.4, f + 0.1), 0.014, asph))
    O.append(block("walkfar", rect(a, f - 16.0, b, f - 13.0), 0.15, walk))
    if not snow or plan:
        x = a
        while x < b:
            O.append(poly("dash", rect(x, f - 8.07, x + 2.0, f - 7.93), 0.02, yellow))
            x += 5.0
    # the walk, the bay numbers and the stop lines are parts of the model
    line = lambda x0, d0, x1, d1: O.append(poly("line", rect(ox + x0, oy + d0 - 20, ox + x1, oy + d1 - 20), 0.022, paint))
    for x in (-19.52, 19.40):                           # edge lines of the two side lanes, dashes where the bays open
        line(x, 1.0, x + 0.12, 35.0)
    for x, d0, d1 in ((-15.2, 13.0, 36.0), (14.0, 10.5, 35.0)):
        d = d0
        while d < d1:
            line(x, d, x + 0.12, d + 1.0)
            d += 2.4
    for px, py, up in ((-17.2, 4.0, 1), (-17.2, 24.0, 1), (16.3, 26.0, -1), (16.3, 6.0, -1)):
        O.append(poly("arrow", [(ox + px + sx, oy + py - 20 + up * sy) for sx, sy in ((-.12, 0), (.12, 0), (.12, 1.6), (.42, 1.6), (0, 2.8), (-.42, 1.6), (-.12, 1.6))], 0.022, paint))
    return O


def lawn(look, pts, z=0.05, snow=False):
    return poly("lawn", pts, z, look.plain("snowbed", (0.93, 0.94, 0.96), 0.8) if snow else look.plain("lawn", (0.27, 0.33, 0.16), 0.95))


# ---------------------------------------------------------------- props
class Props:
    def __init__(self, a, light):
        self.a, self.light, self.lib = a, light, {}
        self.src = None

    def place(self, objs, x, y, z, turn):
        m = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(turn), 4, "Z")
        out = []
        for o in objs:
            c = o.copy()
            bpy.context.scene.collection.objects.link(c)
            c.matrix_world = m
            c.hide_render = False
            out.append(c)
        return out

    def keep(self, key, objs):
        for o in objs:
            o.name = f"lib_{key}"
            o.hide_render = True
            for m in o.data.materials:
                for n in (m.node_tree.nodes if m else ()):
                    if n.type == "TEX_IMAGE" and n.image:
                        small(n.image)
        self.lib[key] = objs
        return objs

    def shipped(self, mesh, x, y, z=0.0, turn=0.0):
        if mesh not in self.lib:
            self.src = self.src or AV.Shipped(self.a.data, self.a.scripts, self.a.cache)
            objs = self.src.load(mesh)
            stage = self.a.stage
            if stage.light == "dusk":
                stage.dress(objs)
            self.keep(mesh, objs)
        return self.place(self.lib[mesh], x, y, z, turn)

    def vanilla(self, name, x, y, z=0.0, turn=0.0):
        if name not in self.lib:
            for o in [o for o in bpy.data.objects if o.name.startswith("vanilla")]:
                o.name = "old"
            self.keep(name, AV.vanilla_objects(name, self.a.cache, self.a.scripts))
        return self.place(self.lib[name], x, y, z, turn)

    def vehicle(self, name, paint, x, y, turn, z=0.012):
        key = f"{name}_{paint}"
        if key not in self.lib:
            import pxlib
            import tex_review
            import vlib
            for o in [o for o in bpy.data.objects if o.name.startswith("vanilla")]:
                o.name = "old"
            try:
                tex_review.load_vanilla(name, self.a.cache, self.a.scripts)
            except KeyError:
                pass                                    # the coach: its mesh is there, its maps are not in the shared atlas
            o = bpy.data.objects["vanilla"]
            d, hs = pxlib.tex_handles(name)
            maps = {}
            if hs[0].get("vts") and hs[0]["vts"][1]["stacks"][0]["w"] > 0:
                got = [pxlib.decode_vts(hs[0], i, 2)[0] for i in range(4)]
                maps = dict(base=got[0], ctl=got[3], msk=got[2])
            else:
                s, vm = vlib.parse_surface(vlib.read_cid(d["surf"][0])[0]), vlib.vt_map()
                for k, slot in (("base", "_BaseColorMap"), ("ctl", "_ControlMask"), ("msk", "_MaskMap")):
                    v = s[slot]
                    t = v if v in vm else "".join(v[i + 1] + v[i] for i in range(0, 32, 2))
                    maps[k] = pxlib.decode_vtt(*vm[t], level=2)[0]
            base, ctl = maps["base"][..., :3].astype(np.float32), maps["ctl"].astype(np.float32)
            for ch, rgb in enumerate(paint):
                f = ctl[..., ch:ch + 1]
                base = base * (1 - f + f * np.array(rgb, np.float32))
            h, w = base.shape[:2]
            im = bpy.data.images.new(key, w, h)
            im.pixels.foreach_set(np.dstack([base, np.ones((h, w), np.float32)]).ravel())
            im.update()
            im.pack()
            m, nt, b = AV._mat(key)
            t = nt.nodes.new("ShaderNodeTexImage")
            t.image = im
            nt.links.new(t.outputs[0], b.inputs["Base Color"])
            b.inputs["Roughness"].default_value = 0.32
            o.data.materials.clear()
            o.data.materials.append(m)
            self.keep(key, [o])
        return self.place(self.lib[key], x, y, z, turn)


#: the livery of our coach: crimson body, white band, dark roof
COACH = ((0.62, 0.055, 0.06), (0.90, 0.89, 0.86), (0.30, 0.31, 0.33))


def coach(pr, x, y, turn):
    return pr.vehicle("Bus01", COACH, x, y, turn)


def decal(look, pr, mesh):
    """A shipped decal as a flat card: (material, uv corners, width, height). The game projects it, the picture shows the card."""
    if "card_" + mesh in pr.lib:
        return pr.lib["card_" + mesh]
    pr.src = pr.src or AV.Shipped(pr.a.data, pr.a.scripts, pr.a.cache)
    objs = pr.src.load(mesh)
    o = objs[0]
    top = [q for q in o.data.polygons if q.normal.z > 0.9]
    uv = o.data.uv_layers.active.data
    P = [(o.data.vertices[o.data.loops[i].vertex_index].co, uv[i].uv) for q in top for i in q.loop_indices]
    us, vs = [q.x for _c, q in P], [q.y for _c, q in P]
    a, b, c = (next(co for co, q in P if abs(q.x - u) < 1e-4 and abs(q.y - v) < 1e-4) for u, v in ((min(us), min(vs)), (max(us), min(vs)), (min(us), max(vs))))
    size = (b - a).length, (c - a).length
    if mesh not in look.m:
        t = pr.src.prefab(mesh)
        i = t.find('"m_SurfaceAssets"')
        import re
        sf = pr.src.surface(re.search(r'CID:([0-9a-f]+)"', t[i:]).group(1))
        im = pr.src.image(sf["_BaseColorMap"], "color")
        m, nt, bs = AV._mat(mesh)
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = im
        nt.links.new(n.outputs[0], bs.inputs["Base Color"])
        nt.links.new(n.outputs[1], bs.inputs["Alpha"])
        bs.inputs["Roughness"].default_value = 0.6
        look.m[mesh] = m
    for q in objs:
        bpy.data.objects.remove(q)
    pr.lib["card_" + mesh] = look.m[mesh], (min(us), min(vs), max(us), max(vs)), size
    return pr.lib["card_" + mesh]


def card(q, uv, mat, name="card"):
    """A textured quad: corners lower left, lower right, upper right, upper left as read."""
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(p) for p in q], [], [(0, 1, 2, 3)])
    lay = me.uv_layers.new(name="UVMap")
    for i, c in enumerate(((uv[0], uv[1]), (uv[2], uv[1]), (uv[2], uv[3]), (uv[0], uv[3]))):
        lay.data[i].uv = c
    me.materials.append(mat)
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o


def livery(look, pr, x, y):
    """The decals of our coach at their prefab places: the resort mark on the roof, SKI BUS on both sides. The coach looks to +X."""
    m, uv, (w, h) = decal(look, pr, "SkiBusRoofDecalA")
    c = Vector((x + 0.6, y, 3.24))
    card([c + Vector(v) for v in ((-h / 2, w / 2, 0), (-h / 2, -w / 2, 0), (h / 2, -w / 2, 0), (h / 2, w / 2, 0))], uv, m)
    m, uv, (w, h) = decal(look, pr, "SkiBusDecalB")
    for s in (1, -1):
        c = Vector((x, y + s * 1.30, 2.42))
        card([c + Vector(v) for v in ((s * w / 2, 0, -h / 2), (-s * w / 2, 0, -h / 2), (-s * w / 2, 0, h / 2), (s * w / 2, 0, h / 2))], uv, m)


def bay_coach(look, pr, k, at=(0, 0)):
    # the vanilla coach is not centered: its middle is 0.18 m behind its origin
    x, y = at[0] + S.BUS_Y + 0.18, at[1] + S.BAY1_D + S.PITCH * k - S.HALF
    livery(look, pr, x, y)
    return coach(pr, x, y, 90)


def conifer(look, x, y, h, seed, snow=False):
    rng = random.Random(seed)
    v, f, white = [], [], []
    n, layers = 14, max(6, int(h * 1.1))
    for i in range(layers):
        t = i / layers
        z = h * (0.12 + 0.86 * t)
        r = h * 0.21 * (1 - t) ** 0.85 + 0.12
        top = z + h * 0.20 * (1 - 0.5 * t)
        c = len(v)
        v.append((0, 0, top))
        turn = rng.random() * 6
        for j in range(n):
            a = turn + 2 * math.pi * j / n
            q = r * (1.0 if j % 2 else 0.66) * rng.uniform(0.85, 1.12)
            v.append((q * math.cos(a), q * math.sin(a), z - (0.10 * r if j % 2 else -0.05 * r)))
        f += [(c, c + 1 + j, c + 1 + (j + 1) % n) for j in range(n)]
        if snow:                                            # a load of snow on every second branch
            c = len(v)
            v += [(0.0, 0.0, top + 0.05 * r)] + [(0.80 * q[0], 0.80 * q[1], q[2] + 0.25 * (top - q[2]) + 0.04 * r) for q in v[c - n:c]]
            white += list(range(len(f), len(f) + n // 2))
            f += [(c, c + 1 + j, c + 1 + (j + 1) % n) for j in range(0, n, 2)]
    me = bpy.data.meshes.new("conifer")
    me.from_pydata(v, [], f)
    m = look.m.get("needles") or look.plain("needles", (0.17, 0.235, 0.14), 0.95)
    me.materials.append(m)
    me.materials.append(look.plain("treesnow", (0.93, 0.945, 0.97), 0.85))
    for i in white:
        me.polygons[i].material_index = 1
    o = bpy.data.objects.new("conifer", me)
    bpy.context.scene.collection.objects.link(o)
    o.location = (x, y, 0)
    bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.018 * h, depth=0.2 * h, location=(x, y, 0.09 * h))
    bpy.context.active_object.data.materials.append(look.plain("bark", (0.24, 0.18, 0.13), 0.95))
    return o


JACKETS = [(0.85, 0.32, 0.08), (0.10, 0.34, 0.55), (0.72, 0.10, 0.12), (0.16, 0.45, 0.33), (0.90, 0.72, 0.12), (0.45, 0.20, 0.50), (0.22, 0.25, 0.30), (0.12, 0.55, 0.62)]


def person(look, pr, x, y, yaw, i, z=S.SLAB, skis=False):
    """yaw 0 = looks to +X. Some carry skis on the shoulder (our shipped prop)."""
    o = G.build_proxy("ski", f"P{i}")
    pants = look.plain(f"pants{i % 3}", ((0.10, 0.10, 0.12), (0.18, 0.20, 0.26), (0.28, 0.26, 0.24))[i % 3], 0.85)
    skin, hat = look.plain("skin", (0.80, 0.62, 0.50), 0.7), look.plain(f"hat{i % 4}", ((0.80, 0.2, 0.15), (0.9, 0.9, 0.88), (0.12, 0.13, 0.16), (0.15, 0.35, 0.55))[i % 4], 0.8)
    o.data.materials.clear()
    for m in (look.plain(f"jacket{i % 8}", JACKETS[i % 8], 0.75), pants, skin, hat):
        o.data.materials.append(m)
    kids = list(o.children)
    for p in o.data.polygons:
        p.use_smooth = True
        if p.center.z < 0.92:
            p.material_index = 1
    for k in kids:
        k.data.materials.clear()
        k.data.materials.append(skin)
        k.data.materials.append(hat)
        for p in k.data.polygons:
            p.use_smooth = True
            if (k.matrix_basis @ p.center).z - 0.0 > (sum((k.matrix_basis @ q.center).z for q in k.data.polygons) / len(k.data.polygons)):
                p.material_index = 1
    m = Matrix.Translation((x, y, z)) @ Matrix.Rotation(yaw, 4, "Z")
    o.matrix_world = m
    for k in kids:
        k.matrix_parent_inverse = Matrix.Identity(4)
    if skis:
        for c in pr.shipped("SkiSkierSkisCarryA", 0, 0):
            c.matrix_world = m @ Matrix.Translation((0.02, -0.20, 1.52)) @ Matrix.Rotation(math.radians(90), 4, "Z") @ Matrix.Rotation(math.radians(12), 4, "X")
    return o


def dressing(look, pr, light, at=(0, 0), snow=False):
    """The vanilla props of S.sub_objects()."""
    ox, oy = at
    n = 0
    for prop, _g, (y, d, z), turn, _note in S.sub_objects():
        x, wy = y + ox, d - 20 + oy
        if prop == "GardenBenchRandom01":
            pr.vanilla("GardenBench03", x, wy, z, turn + 180)
        elif prop == "SkiDressSkiRack_Red":
            pr.shipped("SkiDressSkiRackD", x, wy, z, turn)
        elif prop == "GroundLightShortRange01":
            pr.vanilla(prop, x, wy, z, turn)
            uplight(x, wy, z + 0.12, light)
        elif prop == "SkiDressSkiRackEmpty":
            pr.shipped("SkiDressSkiRackEmptyB", x, wy, z, turn)
        elif prop == "LightpoleParkRandom01":
            pr.vanilla("LightpolePark01", x, wy, z, turn)
            lamp(x, wy, 4.2, 260, light)
        elif prop == "StreetlightSingle02":
            pr.vanilla("StreetlightSingle02", x, wy, z, turn)
            lamp(x + (2.0 if x < ox else -2.0), wy, 7.6, 900, light)
        elif prop == "TrashbinRandom01":
            pr.vanilla("TrashbinEmpty01", x, wy, z, turn)
        elif prop == "TreeWildRandom01":
            conifer(look, x, wy, (3.6, 4.4, 8.5, 7.0)[n % 4], n, snow)
            n += 1
        elif prop == "GreenBushCity01":
            rng = random.Random(int(x * 53))                # its leaf cards need the game's shader: a stand-in of its size
            for _i in range(5):
                bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=0.26, location=(x + rng.uniform(-.3, .3), wy + rng.uniform(-.2, .2), z + rng.uniform(.25, .5)))
                r = bpy.context.active_object
                for v in r.data.vertices:
                    v.co *= rng.uniform(0.78, 1.15)
                r.data.materials.append(look.plain("shrub", (0.27, 0.36, 0.18), 0.95))
        elif prop == "RockRandom01":
            bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=0.42 + 0.1 * (len(look.m) % 3), location=(x, wy, z + 0.12))
            r = bpy.context.active_object
            rng = random.Random(int(x * 97 + wy * 31))
            for v in r.data.vertices:
                v.co *= rng.uniform(0.85, 1.12)
            r.scale = (1.2, 0.9, 0.65)
            r.data.materials.append(look.plain("rock", (0.47, 0.46, 0.44), 0.9))


def lamp(x, y, z, watt, light):
    if light != "dusk":
        return
    ld = bpy.data.lights.new("L", "SPOT")
    ld.energy, ld.color, ld.spot_size, ld.spot_blend, ld.shadow_soft_size = watt, (1.0, 0.74, 0.46), math.radians(135), 0.7, 0.2
    o = bpy.data.objects.new("L", ld)
    o.location = (x, y, z)
    bpy.context.scene.collection.objects.link(o)


def uplight(x, y, z, light):
    if light != "dusk":
        return
    ld = bpy.data.lights.new("U", "SPOT")
    ld.energy, ld.color, ld.spot_size, ld.spot_blend, ld.shadow_soft_size = 420, (1.0, 0.70, 0.42), math.radians(75), 0.8, 0.08
    o = bpy.data.objects.new("U", ld)
    o.location = (x, y, z)
    o.rotation_euler = Vector((0, 0.95, 3.4)).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.collection.objects.link(o)


def ceiling_lights(at=(0, 0)):
    """An area lamp under every light strip of the sheds and gates: the places of the vanilla ceiling lamps in the prefab."""
    data = json.load(open(os.path.join(HERE, "ski_bus_station.data.json"), encoding="utf-8"))
    for o in data["objects"]:
        if o["prop"] == "RoofLight03":
            c = Vector((at[0] - o["at"][0], at[1] - o["at"][2], o["at"][1]))
            ld = bpy.data.lights.new("A", "AREA")
            ld.shape, ld.size, ld.size_y, ld.energy, ld.color = "RECTANGLE", 1.1, 0.25, 60.0 if "light_g" in o["note"] else 110.0, (1.0, 0.70, 0.40)
            q = bpy.data.objects.new("A", ld)
            q.location = c - Vector((0, 0, 0.04))
            bpy.context.scene.collection.objects.link(q)
            ld = bpy.data.lights.new("P", "POINT")          # the light that comes back from the floor to the wooden ceiling
            ld.energy, ld.color, ld.shadow_soft_size, ld.use_shadow = 16.0, (1.0, 0.66, 0.36), 0.4, False
            q = bpy.data.objects.new("P", ld)
            q.location = c - Vector((0, 0, 1.0))
            bpy.context.scene.collection.objects.link(q)


def mountains(snow):
    from mathutils import noise
    m, nt, b = AV._mat("hill")
    b.inputs["Roughness"].default_value = 0.95
    geo, sep = nt.nodes.new("ShaderNodeNewGeometry"), nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(geo.outputs["Normal"], sep.inputs[0])
    mx = nt.nodes.new("ShaderNodeMix")
    mx.data_type = "RGBA"
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs[1].default_value, mr.inputs[2].default_value = 0.62, 0.84
    nt.links.new(sep.outputs[2], mr.inputs[0])
    nt.links.new(mr.outputs[0], mx.inputs[0])
    mx.inputs[6].default_value = (0.30, 0.33, 0.38, 1) if snow else (0.20, 0.23, 0.22, 1)
    mx.inputs[7].default_value = (0.82, 0.86, 0.92, 1) if snow else (0.13, 0.19, 0.12, 1)
    nt.links.new(mx.outputs[2], b.inputs["Base Color"])
    n, rows, r0, r1 = 420, 60, 320.0, 2300.0
    v = []
    for i in range(rows):
        t = i / (rows - 1)
        for a in range(n):
            w = 2 * math.pi * a / n
            r = r0 + (r1 - r0) * t
            x, y = r * math.cos(w), r * math.sin(w)
            back = 0.30 + 0.70 * max(0.0, 0.5 + 0.5 * math.sin(w))
            q = noise.ridged_multi_fractal(Vector((x / 900, y / 900, 3.7)), 1.0, 2.1, 6, 1.0, 2.0)
            v.append((x, y, (t ** 0.9) * 330 * back * (0.25 + 0.62 * q) - (6 if i == 0 else 0)))
    f = [(i * n + a, i * n + (a + 1) % n, (i + 1) * n + (a + 1) % n, (i + 1) * n + a) for i in range(rows - 1) for a in range(n)]
    me = bpy.data.meshes.new("hills")
    me.from_pydata(v, [], f)
    for p in me.polygons:
        p.use_smooth = True
    me.materials.append(m)
    bpy.context.scene.collection.objects.link(bpy.data.objects.new("hills", me))


def heap(look, x, y, sx, sy, h, seed):
    n = 18
    rng = random.Random(seed)
    v = []
    for j in range(n + 1):
        for i in range(n + 1):
            u, w = 2 * i / n - 1, 2 * j / n - 1
            r = max(0.0, 1 - (abs(u) ** 2.4 + abs(w) ** 2.4))
            v.append((x + u * sx / 2, y + w * sy / 2, h * r ** 0.6 * rng.uniform(0.82, 1.08) + (0.0 if r else -0.05)))
    f = [(j * (n + 1) + i, j * (n + 1) + i + 1, (j + 1) * (n + 1) + i + 1, (j + 1) * (n + 1) + i) for j in range(n) for i in range(n)]
    me = bpy.data.meshes.new("heap")
    me.from_pydata(v, [], f)
    for p in me.polygons:
        p.use_smooth = True
    me.materials.append(look.plain("snowheap", (0.93, 0.945, 0.97), 0.85))
    bpy.context.scene.collection.objects.link(bpy.data.objects.new("heap", me))


# ---------------------------------------------------------------- pictures
def shoot(st, path, eye, aim, fov=45.0, res=(1600, 900), ortho=None):
    c, sc = st.cam, st.sc
    c.location = eye
    c.rotation_euler = (Vector(aim) - Vector(eye)).to_track_quat("-Z", "Y").to_euler()
    c.data.sensor_fit = "HORIZONTAL"
    if ortho:
        c.data.type, c.data.ortho_scale = "ORTHO", ortho
    else:
        c.data.type, c.data.sensor_width = "PERSP", 36.0
        c.data.angle = math.radians(fov)
    c.data.clip_start = 0.1
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("[picture]", path)


def crowd(look, pr, at=(0, 0), hill=False):
    ox, oy = at
    P = [(-4.7, 7.3, 1.2, 0), (-0.9, 7.4, 4.6, 0), (1.6, 8.6, -1.4, 1), (2.6, 10.6, 1.4, 0), (4.4, 11.0, 1.8, 1), (0.4, 6.2, 2.6, 0), (-7.6, 10.4, 0.6, 1), (-6.8, 10.8, 3.6, 0), (9.4, 3.0, 1.5, 1), (9.9, 5.2, 1.6, 0), (9.5, 9.1, 1.5, 1),
         (0.9, 18.2, 1.4, 0), (2.9, 18.4, 2.2, 1), (3.5, 17.4, -0.5, 0), (-0.8, 25.1, 1.2, 0), (1.4, 25.6, 1.9, 1), (4.3, 25.4, 1.0, 0),
         (2.2, 32.6, 1.3, 0), (5.1, 32.4, 1.9, 1), (9.7, 17.2, 1.6, 0), (9.4, 21.0, 1.6, 1), (9.8, 31.4, 1.6, 0), (-8.0, 1.4, 0.4, 0), (-7.2, 1.7, 3.4, 0)]
    for i, (y, d, yaw, s) in enumerate(P):
        z = S.SLAB if d < 12 or (y < 8 and any(S.curb_d(k) - 3 < d < S.curb_d(k) for k in range(1, 4))) else 0.02
        person(look, pr, ox + y, oy + d - 20, yaw, i, z, bool(s))


def scene(a, light, ground="grass"):
    AV.clear()
    st = AV.Stage(light="snow" if light == "snow" else light, samples=a.samples, ground=ground, sun_rot=a.sun)
    st.ground.location.z = -0.02
    if light == "dusk":
        st.sc.view_settings.exposure = 1.0
        st.sc.world.node_tree.nodes["Background"].inputs[1].default_value = 0.018
    elif light == "day":
        st.sc.view_settings.exposure = 0.45
    a.stage = st
    return st, Look(a.textures), Props(a, light)


def snow_all(look):
    for k in ("steel_ox", "roof_metal", "corten", "bed_rock", "cedar", "cedar_dark", "skylight", "stone_rubble", "rock", "shrub"):
        if k in look.m:
            AV.add_snow(look.m[k], 1.0)
    for k in ("pad_concrete", "pad_edge", "asphalt", "band_red"):
        if k in look.m:
            AV.add_snow(look.m[k], 0.35)
    for k, m in BAKED.items():
        AV.add_snow(m, 1.0 if k == "roof" else 0.35)


def around(look, snow, back=True):
    rng = random.Random(9)
    for i in range(46):
        x = rng.uniform(-75, 75)
        y = rng.uniform(26, 80) if back else rng.uniform(60, 110)
        if -64 < x < 64 and y < 26:
            continue
        conifer(look, x, y, rng.uniform(8, 17), 100 + i, snow)


def full(look, pr, light, snow=False, coaches=(0, 1, 2, 3), people=True):
    grounds(look, snow)
    if pr.a.baked:
        baked_station(pr.a.baked, pr.a.tiles, light)
    else:
        station(look, light)
        boards(look, light)
    dressing(look, pr, light, snow=snow)
    lawn(look, [W(-20, 36.4)[:2], W(-17.6, 36.4)[:2], W(-15.5, 38.6)[:2], W(-14, 40)[:2], W(-20, 40)[:2]], snow=snow)
    lawn(look, [W(20, 35.4)[:2], W(17.2, 35.6)[:2], W(15.2, 37.4)[:2], W(14.2, 40)[:2], W(20, 40)[:2]], snow=snow)
    lawn(look, [W(*p)[:2] for p in S.BED4], snow=snow)
    for k in coaches:
        bay_coach(look, pr, k)
    if people:
        crowd(look, pr)


def dims(look, st):
    """Measure lines and labels over the plan."""
    ink = look.plain("ink", (0, 0, 0), 1.0, emit=(0.0, 0.0, 0.0), power=0.0)
    wht = look.plain("ink_w", (1, 1, 1), 1.0, emit=(1, 1, 1), power=1.0)
    blue = look.plain("ink_b", (0.02, 0.10, 0.35), 1.0, emit=(0.02, 0.10, 0.45), power=0.8)
    z = 12.0

    def tag(s, x, y, h=0.95, rot=0.0, w=30.0, mat=ink, plate=True):
        o = text(s, (x, y, z + 0.05), w, h, mat, Matrix.Rotation(rot, 4, "Z"), bold=0.008)
        if plate:
            bpy.context.view_layer.update()
            dx, dy = o.dimensions.x / 2 + 0.25, o.dimensions.y / 2 + 0.18
            if rot:
                dx, dy = dy, dx
            poly("plate", rect(x - dx, y - dy, x + dx, y + dy), z, wht)

    def line(p, q, s, off=0.0, h=0.95):
        p, q = Vector(p), Vector(q)
        e = (q - p).normalized()
        n = Vector((-e.y, e.x))
        t = 0.05
        poly("dim", [(p + n * t)[:], (q + n * t)[:], (q - n * t)[:], (p - n * t)[:]], z - 0.02, blue)
        for c in (p, q):
            poly("dimend", [(c + n * .45 + e * t)[:], (c + n * .45 - e * t)[:], (c - n * .45 - e * t)[:], (c - n * .45 + e * t)[:]], z - 0.02, blue)
        m = (p + q) / 2 + n * off
        tag(s, m.x, m.y, h, 0 if abs(e.x) > 0.5 else math.pi / 2, mat=blue)
    return tag, line


def sweep(look, a, z=0.03, bays=(0, 1, 2, 3)):
    R = json.load(open(a.route))
    fill = [look.plain(f"sw{k}", c, 1.0, emit=lin(c), power=0.45) for k, c in enumerate(((0.96, 0.78, 0.45), (0.62, 0.80, 0.90), (0.72, 0.86, 0.60), (0.90, 0.68, 0.72)))]
    dark = look.plain("sw_line", (0.12, 0.12, 0.14), 1.0)
    low = 99
    for k in bays:
        b = R["bays"][k]
        for part in ("in", "out"):
            seq = b[part]
            me_v, me_f = [], []
            for s in seq:
                c = len(me_v)
                me_v += [(-p[0], p[1] - 20, z + 0.002 * k) for p in s["b"]]
                me_f.append((c, c + 1, c + 2, c + 3))
                low = min(low, min(p[1] for p in s["b"]))
            me = bpy.data.meshes.new("sweep")
            me.from_pydata(me_v, [], me_f)
            me.materials.append(fill[k])
            bpy.context.scene.collection.objects.link(bpy.data.objects.new("sweep", me))
            for s in seq[::12]:
                P = [Vector((-p[0], p[1] - 20)) for p in s["b"]]
                for i in range(4):
                    p, q = P[i], P[(i + 1) % 4]
                    e = (q - p).normalized()
                    n = Vector((-e.y, e.x)) * 0.035
                    poly("ol", [(p + n)[:], (q + n)[:], (q - n)[:], (p - n)[:]], z + 0.02, dark)
            for u, v in zip(seq, seq[1:]):
                p, q = Vector((-u["f"][0], u["f"][1] - 20)), Vector((-v["f"][0], v["f"][1] - 20))
                if (q - p).length > 1e-3:
                    e = (q - p).normalized()
                    n = Vector((-e.y, e.x)) * 0.07
                    poly("path", [(p + n)[:], (q + n)[:], (q - n)[:], (p - n)[:]], z + 0.022, look.plain("path", (0.75, 0.05, 0.05), 1.0))
    print(f"[sweep] the coach reaches {low:.2f} m of depth in the street (the center line is at -8.0)")


def job(a):
    P = lambda n: os.path.join(a.out, n + ".png")
    os.makedirs(a.out, exist_ok=True)
    if a.job == "day":
        st, look, pr = scene(a, "day")
        full(look, pr, "day")
        around(look, False)
        mountains(False)
        coach(pr, 27, -26.5, 90)
        livery(look, pr, 27, -26.5)
        pr.vehicle("Car03", ((0.62, 0.64, 0.66), (0.5,) * 3, (0.2,) * 3), -32, -29.5, -90)
        shoot(st, P("01-street"), (-27, -39, 5.0), (0.5, -8, 2.4), 54)
        shoot(st, P("02-birds-eye"), (-34, -44, 36), (0, -2.0, 0), 47)
        shoot(st, P("03-waiting"), (5.3, -14.4, 1.72), (-4.0, -10.9, 1.95), 72)
        shoot(st, P("03b-platform"), (-5.4, -1.9, 1.75), (6.5, -2.0, 1.9), 66)
        shoot(st, P("03c-walk"), (9.6, -21.5, 1.75), (9.55, 6, 1.75), 58)
    elif a.job == "close":
        st, look, pr = scene(a, "day")
        full(look, pr, "day", people=False, coaches=())
        shoot(st, P("12-pylon"), (-12.6, -26.0, 4.6), (-10.2, -18, 5.4), 40)
        shoot(st, P("12b-screen"), (1.6, -15.2, 2.3), (1.6, -12.4, 2.66), 30)
        shoot(st, P("12c-screen-platform"), (7.0, -1.98, 2.3), (4.05, -1.98, 2.59), 30)
        shoot(st, P("12d-stop"), (13.5, -9.0, 3.2), (7.0, -4.5, 0.0), 50)
        shoot(st, P("12e-hooks"), (4.6, -21.5, 1.7), (4.4, -15.6, 1.6), 50)
    elif a.job in ("sides", "sidesnight"):                  # all around, without trees in the way: what an orbit in the game shows
        dark = a.job == "sidesnight"
        light, end = ("dusk", "-night") if dark else ("day", "")
        st, look, pr = scene(a, light)
        full(look, pr, light, coaches=(0, 2) if dark else (0, 1, 2, 3))
        mountains(False)
        if dark:
            ceiling_lights()
        for n, at, to, fov in (("13a-front", (0, -52, 13), (0, -2, 1.5), 48), ("13b-right", (54, -2, 13), (0, 0, 1.5), 48), ("13c-back", (0, 54, 13), (0, 0, 1.5), 48),
                               ("13d-left", (-54, -2, 13), (0, 0, 1.5), 48), ("13e-player", (-58, -74, 72), (0, -1, 0), 34), ("13f-player-back", (52, 70, 66), (0, -1, 0), 34)):
            shoot(st, P(n + end), at, to, fov)
        if not dark:
            shoot(st, P("13g-roof-back"), (-6, 13, 11), (0, -11, 3.2), 56)
            shoot(st, P("13h-pylon-back"), (-14.5, -4.5, 6.5), (-9.5, -17, 4.2), 56)
    elif a.job == "numbers":                                # the painted numbers: two bays empty, two taken, and what a driver sees
        st, look, pr = scene(a, "day")
        full(look, pr, "day", coaches=(0, 2))
        mountains(False)
        shoot(st, P("14a-numbers-from-above"), (-30, -14, 40), (-1.5, 1.5, 0), 40)
        shoot(st, P("14b-numbers-driver"), (-12.6, 1.6, 2.25), (-3.0, 0.75, 0.0), 66)
    elif a.job == "icon":                                   # the scene of the menu pictures (ski_icons_3d.py): the front half, two coaches
        st, look, pr = scene(a, "day")
        baked_station(a.baked, a.tiles, "dusk")
        for k in (0, 1):
            bay_coach(look, pr, k)
        back = S.BAY1_D + S.PITCH + 2.2 - 20                # behind bay 2
        poly("asphalt", rect(-14.4, -19.9, 12.9, back), 0.0, look.tiled("asphalt", "Concrete034", (0.235, 0.237, 0.245), 0.86, noise=0.22, bump=0.15))
        bpy.data.objects.remove(st.ground, do_unlink=True)
        bpy.context.view_layer.update()
        for o in [o for o in bpy.data.objects if o.type == "MESH"]:
            y = [(o.matrix_world @ Vector(c)).y for c in o.bound_box]
            if max(y) <= back + 0.01:
                continue
            if min(y) >= back - 0.4:
                bpy.data.objects.remove(o, do_unlink=True)
                continue
            o.data = o.data.copy()
            bm = bmesh.new()
            bm.from_mesh(o.data)
            inv = o.matrix_world.inverted()
            bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=inv @ Vector((0, back, 0)),
                                   plane_no=o.matrix_world.to_3x3().transposed() @ Vector((0, 1, 0)), clear_outer=True)
            bm.to_mesh(o.data)
            bm.free()
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.abspath(a.out), "icon-scene.blend"))
    elif a.job == "pair":
        st, look, pr = scene(a, "day")
        full(look, pr, "day")
        around(look, False)
        mountains(False)
        pr.shipped("SkiBusDepotB", -30.0, -16.0, 0.0, 0)
        poly("lotsmall", rect(-38.0, -20, -22.0, -12), 0.012, look.plain("gravel", (0.50, 0.49, 0.46), 0.95))
        for i, (x, y, yaw) in enumerate(((-28.5, -17.0, -1.5), (-26.9, -16.7, -1.7), (-31.7, -16.8, -1.2))):
            person(look, pr, x, y, yaw, i, 0.15, i == 1)
        shoot(st, P("06-small-stop-and-station"), (-13.0, -58, 7.5), (-11.5, -12, 3.2), 66)
    elif a.job == "night":
        st, look, pr = scene(a, "dusk")
        full(look, pr, "dusk", coaches=(0, 2))
        around(look, False)
        mountains(False)
        ceiling_lights()
        for x in (-40, -8, 30):
            pr.vanilla("StreetlightSingle02", x, -34.6, 0.15, 180)
            lamp(x, -32.6, 7.6, 900, "dusk")
        shoot(st, P("04-night"), (-25, -36, 3.6), (0.5, -8, 2.7), 54)
        shoot(st, P("04b-night-platform"), (9.6, -13.6, 1.75), (-4, -2.0, 2.2), 66)
        shoot(st, P("04c-night-from-above"), (-34, -44, 36), (0, -2.0, 0), 47)
    elif a.job == "snow":
        st, look, pr = scene(a, "snow", "snow")
        full(look, pr, "day", snow=True)
        heap(look, -17.6, 18.6, 4.2, 2.4, 1.5, 1)
        heap(look, 17.6, 18.2, 4.4, 3.0, 1.7, 2)
        heap(look, 4.0, 18.7, 6.6, 2.2, 1.2, 3)
        around(look, True)
        mountains(True)
        snow_all(look)
        shoot(st, P("05-winter"), (-29, -39, 9.0), (0.5, -5, 1.6), 52)
    elif a.job == "plan":
        st, look, pr = scene(a, "day")
        full(look, pr, "day", people=False)
        for o in bpy.data.objects:                      # the plan looks under the sheds
            if o.name.split("_")[0] in ("roof", "ceil", "rafter", "roofedge", "snowrail", "snowfoot", "gutter", "arm", "beamf", "crossb", "light", "gatebeam", "strut"):
                o.hide_render = True
        tag, line = dims(look, st)
        line((-20, 22.0), (20, 22.0), "40.0 m = 5 cells")
        line((-22.4, -20), (-22.4, 20), "40.0 m = 5 cells")
        for k in range(3):
            line((14.2, S.BAY1_D + S.PITCH * k - 20), (14.2, S.BAY1_D + S.PITCH * (k + 1) - 20), "7.2", h=0.8)
        c = S.curb_d(1)
        line((-1.4, c - 23.0), (-1.4, c - 20), "3.0", h=0.7)
        line((-13.6, -13.4), (12.4, -13.4), "26.0", h=0.7)
        line((-12.8, -21.0), (-19.3, -21.0), "6.5", h=0.7)
        line((10.6, -21.0), (18.9, -21.0), "8.3", h=0.7)
        for k in range(4):
            tag(f"BAY {k + 1}", S.BUS_Y, S.BAY1_D + S.PITCH * k - 20, 1.0)
        tag("IN", -17.2, -8.0, 1.0)
        tag("OUT", 16.3, -8.0, 1.0)
        tag("WALK 2.0 m", 9.6, 4.2, 0.75, math.pi / 2)
        b = S.BAY1_D + S.PITCH * 2 - 20
        line((S.NOSE_Y, b + 2.4), (S.WALK_Y - S.WALK_W / 2, b + 2.4), "1.5", off=0.75, h=0.6)
        tag("WAITING ROOM", -2.8, -12.0, 0.65)
        tag("PYLON + BOARD", -10.4, -16.7, 0.55)
        tag("TO THE LIFT / LODGE", 9.6, 21.0, 0.7)
        zone = look.plain("zone", (0.55, 0.14, 0.02), 1.0, emit=(0.60, 0.10, 0.0), power=0.5)
        for (xa, da), (xb, db) in (S.CITY_CURB, S.CITY_WAY):
            for p, q in (((xa, da), (xb, da)), ((xa, db), (xb, db)), ((xa, da), (xa, db)), ((xb, da), (xb, db))):
                p, q = Vector((p[0], p[1] - 20)), Vector((q[0], q[1] - 20))
                n = max(2, int((q - p).length / 0.8))
                for i in range(n):
                    u, v = p.lerp(q, i / n), p.lerp(q, (i + 0.6) / n)
                    poly("zone", rect(min(u.x, v.x) - 0.06, min(u.y, v.y) - 0.06, max(u.x, v.x) + 0.06, max(u.y, v.y) + 0.06), 12.0, zone)
        tag("KEPT FREE: CITY BUS STOP", -3.6, -21.6, 0.62, mat=zone)
        tag("COVERED WAY", -1.75, -18.9, 0.5, mat=zone)
        tag("STREET", 0, -28.0, 1.2)
        shoot(st, P("07-plan-measured"), (0, -4.0, 60), (0, -4.0, 0), res=(1600, 1600), ortho=58.0)
    elif a.job == "sweep":
        st, look, pr = scene(a, "day")
        grounds(look, plan=True)
        station(look, "day")
        for o in bpy.data.objects:
            if o.get("key") and not o.name.startswith(("pad", "planter", "post", "tower", "plank", "pf")):
                o.hide_render = True
        sweep(look, a)
        tag, line = dims(look, st)
        for k in range(4):
            tag(f"BAY {k + 1}", S.BUS_Y, S.BAY1_D + S.PITCH * k - 20, 0.9)
        tag("COACH 12.32 x 2.55 m, WHEELBASE 5.9 m, NO REVERSING, STEERING 44 DEG IN / 40 DEG OUT", 0, 23.0, 0.8, w=50)
        shoot(st, P("08-swept-path"), (0, -5.0, 60), (0, -5.0, 0), res=(1600, 1600), ortho=60.0)
    elif a.job == "hill":
        st, look, pr = scene(a, "snow", "snow")
        full(look, pr, "day", snow=True, coaches=(0, 1, 3))
        heap(look, 17.6, 18.2, 4.4, 3.0, 1.7, 2)
        heap(look, 4.0, 18.7, 6.6, 2.2, 1.2, 3)
        lodge = pr.shipped("SkiLodgeChaletCommercialHighL", 14.0, 46.0, 0.0, 0)
        for m in {m for o in lodge if not o.get("glass") for m in o.data.materials}:
            AV.add_snow(m, 1.0)
            for n in m.node_tree.nodes:                     # a roof of this pitch holds snow too
                if n.type == "MAP_RANGE" and n.interpolation_type == "SMOOTHSTEP":
                    n.inputs[1].default_value, n.inputs[2].default_value = 0.72, 0.86
        poly("way", rect(8.4, 19.75, 10.8, 30.5), 0.05, look.kit("pad_concrete", "day"))
        for i, (x, y, yaw) in enumerate(((9.3, 21.5, 1.6), (10.1, 23.4, 1.5), (9.2, 25.8, 1.7), (9.9, 27.6, 1.5), (9.4, 29.4, 1.6), (9.7, 13.5, 1.6), (9.3, 6.4, 1.6), (12.4, 26.4, 2.8), (13.2, 26.2, 0.2))):
            person(look, pr, x, y, yaw, 30 + i, 0.05, i % 2 == 0)
        around(look, True, back=False)
        mountains(True)
        snow_all(look)
        shoot(st, P("11-at-the-hill"), (-31, -42, 23.0), (5, 7, 0.5), 56)
        shoot(st, P("11b-walk-to-the-lodge"), (9.75, 2.2, 1.9), (10.6, 34, 4.2), 66)
    else:
        raise SystemExit(f"unknown job {a.job}")


def main():
    ap = argparse.ArgumentParser()
    for k in ("data", "scripts", "cache", "textures", "route", "out", "job"):
        ap.add_argument("--" + k, required=True)
    ap.add_argument("--baked", help="a folder with the exported files: the pictures show them in place of the block model")
    ap.add_argument("--tiles", default=os.path.join(HERE, "..", "import", "numtiles", "C"), help="the digit tiles for --baked")
    ap.add_argument("--samples", type=int, default=48)
    ap.add_argument("--sun", type=float, default=52.0)
    a = ap.parse_args(sys.argv[sys.argv.index("--") + 1:])
    sys.path.insert(0, a.scripts)
    import pxlib
    import vlib
    vlib.BENCH = a.cache
    pxlib.TMP = os.path.join(a.cache, "tmp")
    jobs = a.job.split(",")
    for j in jobs:
        a.job = j
        job(a)


if __name__ == "__main__":
    main()
