"""
asset_view.py - pictures of the assets as the game holds them, and of the base game's own for comparison.
Previews only: reads the game's imported data, writes PNG files under --out, changes nothing else.

    blender --background --factory-startup -t 6 --python-exit-code 1 --python assets/blender/asset_view.py -- \
            --data <ImportedData folder> --scripts <vanilla-detail-benchmark.data/scripts> --cache <folder> \
            --out <folder> --jobs <jobs.json>

jobs.json is a list of {"key", "mesh": name or list | "vanilla": name | "built": folder of a new build ("mesh" then names the
shipped mesh whose colors it takes; "shipped_maps": true = its textures too),
"mate": folder of a second new build that stands turned by half a turn, "mate_y" meters along Y from the first,
"props": [{"mesh": [shipped names], "at": [x, y, z], "turn": degrees}] more shipped meshes in the picture (a cabin in its station),
"signs": folders of the sign sets built with it (boards and names; they are their own mesh in the game),
"shots": [...], "light": "day" | "dusk" | "snow",
"ground": "snow" | "grass", "sun": compass turn of the sun (135 lights the -Y side, 315 the +Y side), "slot1": [r, g, b] a trial color for recolor slot 1, in the values of the prefab}.
A shot is [name, [dx, dy, dz], distance m, aim, width px, height px, tilt]. The picture shows what a 1080 px high game frame with
its 45 degree lens shows at that distance, cropped to width x height, so a pixel here is a pixel in the game.
aim: "center" (distance 0 = frame the whole asset), "low" (1.5 m over the ground), "top2.5" (2.5 m under the top),
or [x, y, z] in meters from the ground center of the bounds.
Frame: Z up, the arrival side of a building faces -Y.
"""
import argparse
import glob
import json
import math
import os
import re
import struct
import sys

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_preview as P   # noqa: E402

GAME_FRAME_PX = 1080
FOV_DEG = 45.0
WIN_WARM = (1.0, 0.62, 0.30)


def srgb(c):
    c = np.asarray(c, np.float64)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


# ---------------------------------------------------------------- the game's files
class Shipped:
    """Reads mesh prefabs, geometry, surfaces and textures from an ImportedData folder."""

    def __init__(self, data, scripts, cache):
        sys.path.insert(0, scripts)
        import vlib
        self.v = vlib
        vlib.BENCH = cache
        self.cache = cache
        os.makedirs(cache, exist_ok=True)
        self.by_cid, self.slot1 = {}, None
        for p in glob.glob(os.path.join(data, "**", "*.cid"), recursive=True):
            self.by_cid[open(p, encoding="ascii", errors="ignore").read().strip()] = p[:-4]
        self.images = {}

    def prefab(self, mesh):
        for p in self.by_cid.values():
            b = os.path.basename(p)
            if b.endswith(".Prefab") and re.match(re.escape(mesh) + r" Mesh(_[0-9a-f]{32})?\.Prefab$", b):
                return open(p, encoding="utf-8-sig").read()
        raise KeyError(mesh)

    def image(self, cid, data):
        """A .Texture (18 byte header, then BC7 blocks with the mip chain) as a Blender image."""
        key = (cid, data)
        if key in self.images:
            return self.images[key]
        b = open(self.by_cid[cid], "rb").read()
        w, h = struct.unpack_from("<HH", b, 2)
        n = w * h
        hdr = b"DDS " + struct.pack("<7I", 124, 0x1007 | 0x80000, h, w, n, 0, 1) + b"\0" * 44
        hdr += struct.pack("<II4sIIIII", 32, 4, b"DX10", 0, 0, 0, 0, 0) + struct.pack("<5I", 0x1000, 0, 0, 0, 0)
        hdr += struct.pack("<5I", 98, 3, 0, 1, 0)
        p = os.path.join(self.cache, f"x{os.getpid()}.dds")
        with open(p, "wb") as f:
            f.write(hdr + b[18:18 + n])
        im = bpy.data.images.load(p, check_existing=False)
        im.colorspace_settings.name = "Non-Color"
        a = np.empty(n * 4, np.float32)
        im.pixels.foreach_get(a)
        bpy.data.images.remove(im)
        a = a.reshape(h, w, 4)[::-1].copy()
        if data == "normal":
            x, y = a[..., 3] * 2 - 1, a[..., 1] * 2 - 1
            a[..., 0], a[..., 1] = x * 0.5 + 0.5, y * 0.5 + 0.5
            a[..., 2] = np.sqrt(np.clip(1 - x * x - y * y, 0, 1)) * 0.5 + 0.5
            a[..., 3] = 1.0
        out = bpy.data.images.new(f"t{len(self.images)}", w, h, alpha=True, float_buffer=False)
        out.alpha_mode = "CHANNEL_PACKED"
        out.colorspace_settings.name = "sRGB" if data == "color" else "Non-Color"
        out.pixels.foreach_set(a.ravel())
        out.update()
        out.pack()
        self.images[key] = out
        return out

    def surface(self, cid):
        """slot -> texture id. The file holds each byte of the id with its two hex digits swapped."""
        s = self.v.parse_surface(open(self.by_cid[cid], "rb").read())
        return {k: "".join(v[i + 1] + v[i] for i in range(0, 32, 2)) for k, v in s.items()}

    def tint(self, mesh):
        """The first color set of the mesh prefab: three recolor slots. A job can try another color for slot 1."""
        t = self.prefab(mesh)
        tint = [(1.0, 1.0, 1.0)] * 3
        j = t.find('"m_ColorVariations"')
        if j >= 0:
            cols = re.findall(r'\{\s*"\$type":\s*(?:"[^"]*UnityEngine\.Color,[^"]*"|\d+),\s*([-\d.eE+]+),\s*([-\d.eE+]+),\s*'
                              r'([-\d.eE+]+),\s*[-\d.eE+]+\s*\}', t[j:])
            if len(cols) >= 3:
                tint = [tuple(srgb([float(v) for v in c])) for c in cols[:3]]
        if self.slot1:
            tint[0] = tuple(srgb(self.slot1))
        return tint

    def load(self, mesh):
        t = self.prefab(mesh)
        geom = re.search(r'"m_GeometryAsset":\s*\$fstrref:"CID:([0-9a-f]+)"', t).group(1)
        i = t.find('"m_SurfaceAssets"')
        surf = re.findall(r'\$fstrref:"CID:([0-9a-f]+)"', t[i:t.find("]", t.find("$rcontent", i))])
        g = self.v.parse_geometry(open(self.by_cid[geom], "rb").read())
        return mesh_objects(self, mesh, g, [self.surface(c) for c in surf], self.tint(mesh))


def oct_decode(e):
    n = np.zeros((len(e), 3))
    n[:, :2] = e
    n[:, 2] = 1 - np.abs(e[:, 0]) - np.abs(e[:, 1])
    t = np.clip(-n[:, 2], 0, 1)
    n[:, 0] += np.where(n[:, 0] >= 0, -t, t)
    n[:, 1] += np.where(n[:, 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=1)[:, None]


def mesh_objects(src, name, g, surfaces, tint):
    objs = []
    for mi, m in enumerate(g["meshes"]):
        pos = src.v.attr_float(*m["attrs"][0])[:, :3].astype(np.float64)
        uv = src.v.attr_float(*m["attrs"][4])[:, :2].astype(np.float64)
        tri = m["indices"].reshape(-1, 3)
        V = np.stack([-pos[:, 0], -pos[:, 2], pos[:, 1]], 1)
        me = bpy.data.meshes.new(f"{name}_{mi}")
        me.from_pydata(V.tolist(), [], tri[:, ::-1].tolist())
        me.update()
        lay = me.uv_layers.new(name="UV")
        loops = np.empty(len(me.loops), np.int32)
        me.loops.foreach_get("vertex_index", loops)
        lay.data.foreach_set("uv", uv[loops].astype(np.float32).ravel())
        n = oct_decode(src.v.attr_float(*m["attrs"][1]).astype(np.float64))
        n = np.stack([-n[:, 0], -n[:, 2], n[:, 1]], 1)
        fn = np.cross(V[tri[:, 2]] - V[tri[:, 0]], V[tri[:, 1]] - V[tri[:, 0]])
        fn /= np.maximum(np.linalg.norm(fn, axis=1), 1e-12)[:, None]
        agree = float(np.median((fn * n[tri[:, 0]]).sum(1)))
        if agree > 0.8:
            me.shade_smooth()
            me.normals_split_custom_set_from_vertices(n.tolist())
        else:
            print(f"[view] {name}: normals not read (median {agree:.2f}), flat shading")
        o = bpy.data.objects.new(me.name, me)
        bpy.context.scene.collection.objects.link(o)
        s = surfaces[mi] if mi < len(surfaces) else {}
        o["tris"] = len(tri)
        if "_InteriorAtlas" in s:
            o["glass"] = 1
            me.materials.append(window_material(f"{name}_win"))
        elif not s.get("_BaseColorMap") or s["_BaseColorMap"] not in src.by_cid:
            o["glass"] = 1
            me.materials.append(clear_glass(f"{name}_gls"))
        else:
            maps = {k: src.image(s[k], d) for k, d in (("_BaseColorMap", "color"), ("_NormalMap", "normal"), ("_MaskMap", "data"),
                                                       ("_ControlMask", "data"), ("_EmissiveColorMap", "color"))
                    if s.get(k) in src.by_cid}
            me.materials.append(map_material(name, maps, tint))
        objs.append(o)
    return objs


def vanilla_objects(name, cache, scripts):
    """A base game model with its own maps (the finest level)."""
    import tex_review
    got = tex_review.load_vanilla(name, cache, scripts)
    o = bpy.data.objects["vanilla"]
    folder, stem = os.path.join(cache, "maps"), name.replace("_", "") + "V"
    maps = {}
    for key, suffix, space in (("_BaseColorMap", "BaseColor", "sRGB"), ("_NormalMap", "Normal", "Non-Color"),
                               ("_MaskMap", "MaskMap", "Non-Color")):
        im = bpy.data.images.load(os.path.join(folder, f"{stem}_{suffix}.png"), check_existing=False)
        im.colorspace_settings.name, im.alpha_mode = space, "CHANNEL_PACKED"
        maps[key] = im
    o.data.materials.clear()
    o.data.materials.append(map_material(name, maps, None))
    o["tris"] = sum(len(p.vertices) - 2 for p in o.data.polygons)
    return [o] if got is not None else []


def extent(objs):
    pts = np.array([v.co[:] for o in objs for v in o.data.vertices])
    return float((pts.max(0) - pts.min(0)).max())


def built_objects(folder, tint, size=20.0):
    """A fresh build that is not in the game yet: <folder>/<name>.fbx + _Win.fbx and its PNG maps. `size` = the shipped mesh's
    largest side in meters: some files are in centimeters with Y up, also those of small parts."""
    stem = os.path.basename(folder.rstrip("/\\"))
    objs = []
    for suffix in ("", "_Win", "_Gls"):
        path = os.path.join(folder, f"{stem}{suffix}.fbx")
        if not os.path.exists(path):
            continue
        before = set(bpy.data.objects)
        bpy.ops.import_scene.fbx(filepath=path)
        bpy.context.view_layer.update()
        for o in sorted(set(bpy.data.objects) - before, key=lambda x: x.name):
            if o.type != "MESH":
                continue
            o.data.transform(o.matrix_world)
            if suffix == "" and not objs:
                centi = extent([o]) > 10.0 * size
            if centi:
                o.data.transform(mathutils.Matrix(((0.01, 0, 0, 0), (0, 0, -0.01, 0), (0, 0.01, 0, 0), (0, 0, 0, 1))))
            o.parent, o.matrix_world = None, mathutils.Matrix.Identity(4)
            o.modifiers.clear()
            o.data.materials.clear()
            if suffix:
                o["glass"] = 1
                o.data.materials.append(window_material(f"{stem}_win") if suffix == "_Win" else clear_glass(f"{stem}_gls"))
            else:
                maps = {}
                settings = os.path.join(folder, "settings.json")
                shared = json.load(open(settings)).get("sharedAssets", {}) if os.path.exists(settings) else {}
                for key, tail, space in (("_BaseColorMap", "BaseColor", "sRGB"), ("_NormalMap", "Normal", "Non-Color"),
                                         ("_MaskMap", "MaskMap", "Non-Color"), ("_ControlMask", "ControlMask", "Non-Color"),
                                         ("_EmissiveColorMap", "Emissive", "sRGB")):
                    own = f"{stem}_{tail}.png"
                    f = os.path.join(folder, shared.get(own, own))
                    if os.path.exists(f):
                        im = bpy.data.images.load(f, check_existing=False)
                        im.colorspace_settings.name, im.alpha_mode = space, "CHANNEL_PACKED"
                        maps[key] = im
                o.data.materials.append(map_material(stem, maps, tint))
            o["tris"] = sum(len(p.vertices) - 2 for p in o.data.polygons)
            objs.append(o)
    return objs


# ---------------------------------------------------------------- materials
def _mat(name):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    return m, m.node_tree, next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")


def map_material(name, maps, tint):
    m, nt, b = _mat(name)

    def tex(k):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = maps[k]
        return n
    col = tex("_BaseColorMap").outputs["Color"]
    if "_ControlMask" in maps:
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex("_ControlMask").outputs["Color"], sep.inputs[0])
        for ch in range(3):
            mx = nt.nodes.new("ShaderNodeMix")
            mx.data_type, mx.blend_type = "RGBA", "MULTIPLY"
            nt.links.new(sep.outputs[ch], mx.inputs["Factor"])
            nt.links.new(col, mx.inputs[6])
            mx.inputs[7].default_value = (*tint[ch], 1.0)
            col = mx.outputs[2]
    nt.links.new(col, b.inputs["Base Color"])
    if "_NormalMap" in maps:
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(tex("_NormalMap").outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs[0], b.inputs["Normal"])
    if "_MaskMap" in maps:
        t = tex("_MaskMap")
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(t.outputs["Color"], sep.inputs[0])
        nt.links.new(sep.outputs[0], b.inputs["Metallic"])
        inv = nt.nodes.new("ShaderNodeMath")
        inv.operation = "SUBTRACT"
        inv.inputs[0].default_value = 1.0
        nt.links.new(t.outputs["Alpha"], inv.inputs[1])
        nt.links.new(inv.outputs[0], b.inputs["Roughness"])
    if "_EmissiveColorMap" in maps:
        nt.links.new(tex("_EmissiveColorMap").outputs["Color"], b.inputs["Emission Color"])
        b.inputs["Emission Strength"].default_value = 0.0
        m["emissive"] = 3.0
    return m


def window_material(name):
    """The game draws rooms behind these panes. Here: dark glass by day, warm rooms with some variation at dusk."""
    m, nt, b = _mat(name)
    b.inputs["Base Color"].default_value = (0.02, 0.025, 0.03, 1)
    b.inputs["Roughness"].default_value = 0.08
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    vor = nt.nodes.new("ShaderNodeTexWhiteNoise")
    sc = nt.nodes.new("ShaderNodeVectorMath")
    sc.operation = "SCALE"
    sc.inputs[3].default_value = 0.35
    fl = nt.nodes.new("ShaderNodeVectorMath")
    fl.operation = "FLOOR"
    nt.links.new(geo.outputs["Position"], sc.inputs[0])
    nt.links.new(sc.outputs[0], fl.inputs[0])
    nt.links.new(fl.outputs[0], vor.inputs["Vector"])
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs[3].default_value, mr.inputs[4].default_value = 0.55, 1.15
    nt.links.new(vor.outputs["Value"], mr.inputs[0])
    mx = nt.nodes.new("ShaderNodeMix")
    mx.data_type, mx.blend_type = "RGBA", "MULTIPLY"
    mx.inputs[0].default_value = 1.0
    mx.inputs[6].default_value = (*WIN_WARM, 1)
    nt.links.new(mr.outputs[0], mx.inputs[7])
    nt.links.new(mx.outputs[2], b.inputs["Emission Color"])
    b.inputs["Emission Strength"].default_value = 0.0
    m["emissive"] = 1.6
    return m


def clear_glass(name):
    m, nt, b = _mat(name)
    b.inputs["Base Color"].default_value = (0.03, 0.04, 0.05, 1)
    b.inputs["Roughness"].default_value = 0.05
    b.inputs["Alpha"].default_value = 0.45
    m.surface_render_method = "BLENDED"
    return m


def add_snow(m, amount):
    """White on the faces that look up, as the game's shader adds it. Glass keeps none."""
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(geo.outputs["Normal"], sep.inputs[0])
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 1.1
    noise.inputs["Detail"].default_value = 4.0
    nt.links.new(geo.outputs["Position"], noise.inputs["Vector"])
    add = nt.nodes.new("ShaderNodeMath")
    add.operation = "MULTIPLY_ADD"
    add.inputs[1].default_value = 0.35
    nt.links.new(noise.outputs[0], add.inputs[0])
    nt.links.new(sep.outputs[2], add.inputs[2])
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.interpolation_type = "SMOOTHSTEP"
    mr.inputs[1].default_value, mr.inputs[2].default_value = 0.88, 0.98
    mr.inputs[4].default_value = amount
    nt.links.new(add.outputs[0], mr.inputs[0])
    for sock, val in (("Base Color", (0.86, 0.88, 0.91, 1)), ("Roughness", 0.75), ("Metallic", 0.0)):
        i = b.inputs[sock]
        old = i.links[0].from_socket if i.links else None
        mx = nt.nodes.new("ShaderNodeMix")
        mx.data_type = "RGBA" if sock == "Base Color" else "FLOAT"
        a, c, o = (6, 7, 2) if sock == "Base Color" else (2, 3, 0)
        nt.links.new(mr.outputs[0], mx.inputs[0])
        if old:
            nt.links.new(old, mx.inputs[a])
        else:
            mx.inputs[a].default_value = i.default_value
        mx.inputs[c].default_value = val
        nt.links.new(mx.outputs[o], i)


# ---------------------------------------------------------------- scene
LIGHTS = {"day": (34.0, 4.2, 0.07, 1.0), "snow": (34.0, 4.2, 0.07, 1.0), "dusk": (2.5, 0.25, 0.05, 1.0)}


class Stage:
    def __init__(self, light="day", samples=32, ground="snow", sun_rot=135.0):
        sc = bpy.context.scene
        self.light = light
        el, energy, sky, _ = LIGHTS[light]
        w = bpy.data.worlds.new("Sky")
        w.use_nodes = True
        nt = w.node_tree
        s = nt.nodes.new("ShaderNodeTexSky")
        s.sky_type = "MULTIPLE_SCATTERING"
        s.sun_disc = False
        s.sun_elevation, s.sun_rotation, s.altitude = math.radians(el), math.radians(sun_rot), 1800.0
        nt.links.new(s.outputs[0], nt.nodes["Background"].inputs[0])
        nt.nodes["Background"].inputs[1].default_value = sky
        sc.world = w
        ld = bpy.data.lights.new("Sun", "SUN")
        ld.energy, ld.angle = energy, math.radians(0.6)
        if light == "dusk":
            ld.color = (1.0, 0.55, 0.35)
        sun = bpy.data.objects.new("Sun", ld)
        sc.collection.objects.link(sun)
        r, e = math.radians(sun_rot), math.radians(el)
        d = mathutils.Vector((-math.cos(r) * math.cos(e), -math.sin(r) * math.cos(e), math.sin(e)))
        sun.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
        cd = bpy.data.cameras.new("Cam")
        cd.sensor_fit, cd.sensor_height, cd.clip_end = "VERTICAL", 24.0, 20000.0
        self.cam = bpy.data.objects.new("Cam", cd)
        sc.collection.objects.link(self.cam)
        sc.camera = self.cam
        if ground:
            bpy.ops.mesh.primitive_plane_add(size=3000.0)
            g = bpy.context.active_object
            g.name = "Ground"
            m, gnt, b = _mat("Ground")
            b.inputs["Base Color"].default_value = (0.80, 0.82, 0.85, 1) if ground == "snow" else (0.11, 0.14, 0.05, 1)
            b.inputs["Roughness"].default_value = 0.9
            n = gnt.nodes.new("ShaderNodeTexNoise")
            n.inputs["Scale"].default_value = 0.25
            n.inputs["Detail"].default_value = 8.0
            bump = gnt.nodes.new("ShaderNodeBump")
            bump.inputs["Strength"].default_value = 0.25
            geo = gnt.nodes.new("ShaderNodeNewGeometry")
            gnt.links.new(geo.outputs["Position"], n.inputs["Vector"])
            gnt.links.new(n.outputs[0], bump.inputs["Height"])
            gnt.links.new(bump.outputs[0], b.inputs["Normal"])
            g.data.materials.append(m)
            self.ground = g
        P._set_engine(sc, "EEVEE")
        sc.eevee.taa_render_samples = samples
        for attr, val in (("use_raytracing", True), ("use_shadows", True), ("use_fast_gi", True)):
            if hasattr(sc.eevee, attr):
                setattr(sc.eevee, attr, val)
        sc.view_settings.view_transform = "AgX"
        try:
            sc.view_settings.look = "AgX - Medium High Contrast"
        except TypeError:
            pass
        sc.render.image_settings.file_format = "PNG"
        sc.render.image_settings.color_mode = "RGB"
        self.sc = sc

    def dress(self, objs):
        """Light the rooms at dusk, put snow on the roofs in the snow picture."""
        for m in {s.material for o in objs for s in o.material_slots if s.material}:
            b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
            if self.light == "dusk" and m.get("emissive"):
                b.inputs["Emission Strength"].default_value = m["emissive"]
            if self.light == "snow" and not any(o.get("glass") for o in objs if m.name in o.data.materials):
                add_snow(m, 1.0)

    def shoot(self, objs, shots, folder, key):
        pts = np.array([(o.matrix_world @ mathutils.Vector(c))[:] for o in objs for c in o.bound_box])
        lo, hi = pts.min(0), pts.max(0)
        c = (lo + hi) / 2
        made = []
        for name, d, dist, aim, w, h, *rest in shots:
            zoom = rest[0] if rest else 1.0
            t = mathutils.Vector(c)
            if aim == "low":
                t.z = max(lo[2], 0) + 1.5
            elif isinstance(aim, str) and aim.startswith("top"):
                t.z = hi[2] - float(aim[3:] or 0)
            elif aim != "center":
                t = mathutils.Vector((c[0] + aim[0], c[1] + aim[1], max(lo[2], 0.0) + aim[2]))
            dv = mathutils.Vector(d).normalized()
            if dist <= 0:                      # frame the whole asset
                dist = 1.25 * float(np.linalg.norm(hi - lo)) / 2 / math.tan(math.radians(FOV_DEG / 2)) * GAME_FRAME_PX / min(w, h)
                dist = dist * min(w, h) / GAME_FRAME_PX
                fov = math.tan(math.radians(FOV_DEG / 2))
            else:
                fov = math.tan(math.radians(FOV_DEG / 2)) * h / GAME_FRAME_PX / zoom
            self.cam.location = t + dv * dist
            self.cam.rotation_euler = (-dv).to_track_quat("-Z", "Y").to_euler()
            self.cam.data.lens = 12.0 / fov
            self.sc.render.resolution_x, self.sc.render.resolution_y = w, h
            p = os.path.join(folder, f"{key}__{name}.png")
            self.sc.render.filepath = p
            bpy.ops.render.render(write_still=True)
            made.append(p)
        return made


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def main():
    ap = argparse.ArgumentParser()
    for k in ("data", "scripts", "cache", "out", "jobs"):
        ap.add_argument("--" + k, required=True)
    ap.add_argument("--samples", type=int, default=24)
    a = ap.parse_args(sys.argv[sys.argv.index("--") + 1:])
    os.makedirs(a.out, exist_ok=True)
    jobs = json.load(open(a.jobs))
    stats = {}
    for j in jobs:
        clear()
        if main.src is None:
            main.src = Shipped(a.data, a.scripts, a.cache)
        src = main.src
        src.images = {}
        src.slot1 = j.get("slot1")
        try:
            objs = vanilla_objects(j["vanilla"], a.cache, a.scripts) if "vanilla" in j else []
            if "built" in j:
                olds = src.load(j["mesh"])
                objs += built_objects(j["built"], src.tint(j["mesh"]), extent(olds))
                if j.get("shipped_maps"):           # the shipped textures on the new mesh: only the shading differs
                    # window and glass meshes may come in another order: pair them by size
                    for new, old in zip(*(sorted(x, key=lambda o: o["tris"]) for x in (objs, olds))):
                        new.data.materials.clear()
                        new.data.materials.append(old.data.materials[0])
                if "mate" in j:
                    mate = built_objects(j["mate"], src.tint(j["mesh"]), extent(olds))
                    for o in mate:
                        o.data.transform(mathutils.Matrix.Translation((0, j["mate_y"], 0)) @ mathutils.Matrix.Rotation(math.pi, 4, "Z"))
                    objs += mate
                for folder in j.get("signs", ()):
                    objs += built_objects(folder, src.tint(j["mesh"]), 10.0)
                for old in olds:
                    bpy.data.objects.remove(old)
            for name in ([] if "vanilla" in j or "built" in j else [j["mesh"]] if isinstance(j["mesh"], str) else j["mesh"]):
                objs += src.load(name)
            for q in j.get("props", ()):
                more = [o for name in q["mesh"] for o in src.load(name)]
                for o in more:
                    o.data.transform(mathutils.Matrix.Translation(q["at"]) @ mathutils.Matrix.Rotation(math.radians(q.get("turn", 0)), 4, "Z"))
                objs += more
        except (KeyError, FileNotFoundError, AssertionError, RuntimeError) as e:
            print(f"[view] SKIP {j['key']}: {e!r}")
            continue
        st = Stage(j.get("light", "day"), a.samples, j.get("ground", "snow"), float(j.get("sun", 135.0)))
        st.dress(objs)
        bpy.context.view_layer.update()
        st.shoot(objs, j["shots"], a.out, j["key"])
        pts = np.array([v[:] for o in objs for v in o.bound_box])
        stats[j["key"]] = {"tris": [o["tris"] for o in objs], "size": (pts.max(0) - pts.min(0)).round(2).tolist(),
                           "min": pts.min(0).round(2).tolist()}
        print("[view]", j["key"], stats[j["key"]], flush=True)
    p = os.path.join(a.out, "stats.json")
    old = json.load(open(p)) if os.path.exists(p) else {}
    old.update(stats)
    json.dump(old, open(p, "w"), indent=1)


main.src = None
if __name__ == "__main__":
    main()
