"""
ops_stage.py - preview stage of the two 1.2 operations buildings: the grooming shed with 0 to 4 snowcats, the pump house
with 0 to 4 risers, by day, at night and under snow. Previews only: nothing here is exported.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/ops_stage.py -- \
            --build <lodge.py --out folder> --riser <folder of SkiPumpRiserA> --groomer <folder of SkiGroomerA> \
            --bench <vanilla cache> --scripts <vanilla-detail-benchmark.data/scripts> --out <folder> [--shots a,b] [--samples 64]

What is real and what is a stand-in
-----------------------------------
- The buildings, the riser and the snowcat are the built FBX files with their shipped maps and default colors.
- Vanilla props are the game's own meshes and maps (tex_review.load_vanilla), placed from the manifest's sub_objects rows and
  at the code anchors of recipes/operations.py. A "Random" placeholder shows one fixed variant (VARIANT).
- The apron, the yard and the door path are flat stand-ins for vanilla surface areas (set later on the prefab).
- Snow is a stand-in for the game's snow shader: white by the up-facing normal, broken up by noise. What the game does under
  the overhang is not simulated.
- Night: a dim moon, the building's own emissive map, one light per lit vanilla lamp.
- Lit rooms (`_Win`): the vanilla atlas of the name's keyword, mapped as the importer does (cs2_winmap.predict_rooms and
  room_uvs). Which tile a room gets is a prediction. The depth effect is the usual interior mapping (the atlas alpha 0.5 is the
  size of the back wall), not the game's compiled shader. Every room is lit at night: in the game that depends on the presence.
"""

import argparse
import json
import math
import os
import sys

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import bldg_recipes as R     # noqa: E402
import cs2_preview as P      # noqa: E402
import cs2_winmap as W       # noqa: E402
import tex_review as T       # noqa: E402

#: the fixed variant shown for each vanilla placeholder
VARIANT = {"WallLightShortRangeRandom01": "WallLightShortRange01", "LightpoleParkRandom01": "LightpolePark03",
           "ACVentWallRandom01": "ACVentWall01", "TrashbinRandom01": "Trashbin01", "BarrelRandom01": "Barrel01",
           "PalletRandom01": "Pallet01", "DoorMatRandom01": "DoorMat01", "ACVentRoofRandom01": "ACVentRoof01",
           "CommercialACVentRoofRandom01": "CommercialACVentRoof01"}
#: lamps: (light height above the pivot, distance in front, watts, spot cone deg or None for a point light)
LAMPS = {"WallLightShortRangeRandom01": (0.0, 0.18, 45.0, None), "LightpoleParkRandom01": (3.0, 0.45, 260.0, None),
         "WallLight03": (-0.08, 0.36, 420.0, 140.0)}
WARM = (1.0, 0.78, 0.52)
RES = (1920, 1080)
#: vanilla interior atlases, and what a lit room gives in the preview (the approved lit panes are the reference)
ATLAS_DIR = os.path.join(os.environ.get("ProgramFiles(x86)", ""), "Steam", "steamapps", "common", "Cities Skylines II",
                         "Cities2_Data", "Content", "Game", ".ModdingToolchain", "shared_assets_fallback")
ROOM_NIGHT = 9.0

# (shot, building, bought, mode, eye, target, lens mm at 24 mm sensor height, resolution or None). Authoring frame.
SHOTS = {
    "shed_34_0": ("shed", 0, "day", (33.0, -30.0, 17.0), (0.9, -0.9, 1.7), 44, None),
    "shed_34_2": ("shed", 2, "day", (33.0, -30.0, 17.0), (0.9, -0.9, 1.7), 44, None),
    "shed_34_4": ("shed", 4, "day", (33.0, -30.0, 17.0), (0.9, -0.9, 1.7), 44, None),
    "shed_yard": ("shed", 3, "day", (24.0, 34.0, 12.0), (-0.5, 2.5, 1.8), 40, None),
    "shed_front": ("shed", 1, "day", (52.0, -0.6, 6.0), (0.0, -0.6, 2.9), 54, None),
    "shed_back": ("shed", 2, "day", (-37.0, 24.0, 17.0), (-3.0, -0.8, 2.2), 38, None),
    "shed_door": ("shed", 0, "day", (9.4, -14.6, 1.9), (1.6, -11.9, 1.75), 26, None),
    "shed_bay": ("shed", 4, "day", (10.4, 1.2, 2.4), (1.4, 3.6, 3.4), 26, None),
    "shed_night": ("shed", 2, "night", (31.0, -27.0, 13.0), (0.6, -0.6, 1.8), 38, None),
    "shed_night_bay": ("shed", 2, "night", (11.5, -1.0, 3.2), (1.4, -4.4, 3.9), 26, None),
    "shed_winter": ("shed", 2, "winter", (33.0, -30.0, 17.0), (0.9, -0.9, 1.7), 44, None),
    "shed_winter_back": ("shed", 2, "winter", (-34.0, -25.0, 18.0), (-3.0, -0.8, 2.2), 38, None),
    "shed_city": ("shed", 4, "day", (54.0, -42.0, 56.0), (0.0, 0.0, 1.0), 38, None),
    "pump_34": ("pumphouse", 2, "day", (17.0, -14.5, 8.2), (0.4, -0.4, 2.1), 42, None),
    "pump_34_0": ("pumphouse", 0, "day", (17.0, -14.5, 8.2), (0.4, -0.4, 2.1), 42, None),
    "pump_34_4": ("pumphouse", 4, "day", (17.0, 14.5, 8.2), (0.4, 0.4, 2.1), 42, None),
    "pump_front": ("pumphouse", 2, "day", (25.0, 0.0, 3.4), (0.0, 0.0, 2.9), 42, None),
    "pump_back": ("pumphouse", 2, "day", (-19.0, 13.0, 8.5), (-1.0, 0.0, 2.2), 38, None),
    "pump_door": ("pumphouse", 2, "day", (9.2, -6.4, 2.1), (3.0, -3.7, 1.75), 30, None),
    "pump_riser": ("pumphouse", 2, "day", (6.6, -0.6, 2.0), (3.2, 0.9, 1.45), 30, None),
    "pump_night": ("pumphouse", 2, "night", (16.0, -13.0, 7.0), (0.2, -0.2, 1.9), 38, None),
    "pump_night_door": ("pumphouse", 2, "night", (9.5, -9.0, 2.6), (2.0, -4.2, 2.0), 32, None),
    "pump_winter": ("pumphouse", 2, "winter", (17.0, -14.5, 8.2), (0.4, -0.4, 2.1), 42, None),
}


def fin(p):
    """Authoring (x, y, z) -> the exported frame the FBX files carry: x = y, y = -x."""
    return mathutils.Vector((p[1], -p[0], p[2]))


def load_ours(asset_dir, name, tag):
    """tex_review.load_ours for a file of any size: it takes a mesh under 200 units for meters, and the riser is 197 cm."""
    old = T._frame_fix

    def cm(o):
        bpy.context.view_layer.update()
        return mathutils.Matrix.Rotation(math.radians(90.0), 4, "X") @ mathutils.Matrix.Scale(0.01, 4)
    T._frame_fix = cm
    try:
        return T.load_ours(asset_dir, name, tag)
    finally:
        T._frame_fix = old


def args_():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="ops_stage.py")
    ap.add_argument("--build", required=True)
    ap.add_argument("--riser", required=True)
    ap.add_argument("--groomer", required=True)
    ap.add_argument("--bench", required=True)
    ap.add_argument("--scripts", default=T.VANILLA_SCRIPTS)
    ap.add_argument("--out", required=True)
    ap.add_argument("--shots", default=None)
    ap.add_argument("--samples", type=int, default=64)
    ap.add_argument("--letter", default="A")
    ap.add_argument("--scale", type=float, default=1.0)
    return ap.parse_args(a)


# ---------------------------------------------------------------- materials
def snow_wrap(mat):
    """Add the snow stand-in to a Principled material: one mix value (0 = off) named SNOW."""
    nt = mat.node_tree
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    src = out.inputs["Surface"].links[0].from_socket
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(geo.outputs["True Normal"], sep.inputs[0])
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 1.7
    noise.inputs["Detail"].default_value = 5.0
    nt.links.new(geo.outputs["Position"], noise.inputs["Vector"])
    add = nt.nodes.new("ShaderNodeMath")
    add.operation = "MULTIPLY_ADD"
    add.inputs[1].default_value = 0.35
    nt.links.new(noise.outputs[0], add.inputs[0])
    nt.links.new(sep.outputs["Z"], add.inputs[2])
    ramp = nt.nodes.new("ShaderNodeMapRange")
    ramp.inputs["From Min"].default_value = 0.72
    ramp.inputs["From Max"].default_value = 0.92
    nt.links.new(add.outputs[0], ramp.inputs["Value"])
    gate = nt.nodes.new("ShaderNodeMath")
    gate.name = "SNOW"
    gate.operation = "MULTIPLY"
    gate.inputs[1].default_value = 0.0
    nt.links.new(ramp.outputs[0], gate.inputs[0])
    snow = nt.nodes.new("ShaderNodeBsdfPrincipled")
    snow.inputs["Base Color"].default_value = (0.86, 0.89, 0.93, 1.0)
    snow.inputs["Roughness"].default_value = 0.75
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(gate.outputs[0], mix.inputs[0])
    nt.links.new(src, mix.inputs[1])
    nt.links.new(snow.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    return mat


def flat_mat(name, rgb, rough=0.9, noise=0.0, scale=2.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*rgb, 1.0)
    b.inputs["Roughness"].default_value = rough
    if noise:
        n = nt.nodes.new("ShaderNodeTexNoise")
        n.inputs["Scale"].default_value = scale
        n.inputs["Detail"].default_value = 6.0
        r = nt.nodes.new("ShaderNodeValToRGB")
        r.color_ramp.elements[0].position, r.color_ramp.elements[1].position = 0.3, 0.7
        r.color_ramp.elements[0].color = (*[c * (1 - noise) for c in rgb], 1.0)
        r.color_ramp.elements[1].color = (*[min(1.0, c * (1 + noise)) for c in rgb], 1.0)
        g = nt.nodes.new("ShaderNodeNewGeometry")
        nt.links.new(g.outputs["Position"], n.inputs["Vector"])
        nt.links.new(n.outputs[0], r.inputs[0])
        nt.links.new(r.outputs[0], b.inputs["Base Color"])
    return m


def asset_folder(root, key, letter):
    """(folder, name) of a build: with the interior keyword (lit rooms, --glass win) or without it (--glass gls)."""
    rc = R.get_recipe(key)
    for base in (rc.asset, rc.asset.replace(rc.interior, "")):
        if os.path.isdir(os.path.join(root, base + letter)):
            return os.path.join(root, base + letter), base + letter
    return os.path.join(root, rc.asset + letter), rc.asset + letter


def room_material(o, name):
    """Lit rooms on a `_Win` object: per corner the room picture (RoomUV), per face the picture size and the atlas tile, then
    an interior-mapping node chain. Returns the material."""
    me = o.data
    V = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", V)
    V = V.reshape(-1, 3)
    uv0 = me.uv_layers.active.data
    pos, nrm, uvs, tris, corner = [], [], [], [], []
    for p in me.polygons:                                # exported frame (x, y, z) -> game (-x, z, -y)
        b = len(pos)
        for li in p.loop_indices:
            x, y, z = V[me.loops[li].vertex_index]
            pos.append((-x, z, -y))
            nrm.append((-p.normal.x, p.normal.z, -p.normal.y))
            uvs.append(tuple(uv0[li].uv))
        for k in range(1, p.loop_total - 1):
            tris.append((b, b + k + 1, b + k))
            corner.append((p.loop_start, p.loop_start + k + 1, p.loop_start + k))
    rooms = W.predict_rooms(pos, nrm, uvs, tris)
    uv, size, idx = W.room_uvs(pos, tris, rooms)
    ruv, dim, til = (me.attributes.new(n, "FLOAT_VECTOR", "CORNER") for n in ("RoomUV", "RoomDim", "RoomTile"))
    for t, loops in enumerate(corner):
        n, col, row = W.tile_of(idx[t])
        for c, li in enumerate(loops):
            ruv.data[li].vector = (uv[t, c, 0], uv[t, c, 1], 0.0)
            dim.data[li].vector = (size[t, 0], size[t, 1], size[t, 1])
            til.data[li].vector = (col, 3 - row, 0.0)
    kw = W.keyword_of(name)
    print(f"[stage] {name}: atlas {kw}, {len(rooms)} rooms, tiles {[r['tile'] for r in rooms]}, picture width / height "
          f"{(size[:, 0] / size[:, 1]).min():.2f} to {(size[:, 0] / size[:, 1]).max():.2f}")
    m = bpy.data.materials.new("ROOMS_" + name)
    m.use_nodes = True
    nt = m.node_tree
    bs = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")

    def vm(op, a, b=None, c=None):
        n = nt.nodes.new("ShaderNodeVectorMath")
        n.operation = op
        for i, v in enumerate((a, b, c)):
            if v is None:
                continue
            if isinstance(v, (tuple, float)):
                if op == "SCALE" and i == 1:
                    n.inputs["Scale"].default_value = v
                else:
                    n.inputs[i].default_value = v
            else:
                nt.links.new(v, n.inputs["Scale"] if op == "SCALE" and i == 1 else n.inputs[i])
        return n.outputs["Value"] if op == "DOT_PRODUCT" else n.outputs["Vector"]

    def attr(k):
        n = nt.nodes.new("ShaderNodeAttribute")
        n.attribute_name = k
        return n.outputs["Vector"]

    def fm(op, a, b, c=None):
        n = nt.nodes.new("ShaderNodeMath")
        n.operation = op
        for i, v in enumerate((a, b, c)):
            if isinstance(v, float):
                n.inputs[i].default_value = v
            elif v is not None:
                nt.links.new(v, n.inputs[i])
        return n.outputs[0]

    def comb(x, y, z):
        n = nt.nodes.new("ShaderNodeCombineXYZ")
        for i, v in enumerate((x, y, z)):
            if isinstance(v, float):
                n.inputs[i].default_value = v
            else:
                nt.links.new(v, n.inputs[i])
        return n.outputs[0]

    def sep(v):
        n = nt.nodes.new("ShaderNodeSeparateXYZ")
        nt.links.new(v, n.inputs[0])
        return n.outputs
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    nor, inc = geo.outputs["True Normal"], geo.outputs["Incoming"]
    up = (0.0, 0.0, 1.0)
    right = vm("CROSS_PRODUCT", up, nor)
    look = vm("SCALE", inc, -1.0)
    # the ray in the room box: x right, y up, z into the room, each side -1 .. 1
    ray = vm("DIVIDE", comb(vm("DOT_PRODUCT", look, right), vm("DOT_PRODUCT", look, up), vm("DOT_PRODUCT", inc, nor)),
             vm("SCALE", attr("RoomDim"), 0.5))
    p0 = vm("ADD", vm("MULTIPLY", attr("RoomUV"), (2.0, 2.0, 0.0)), (-1.0, -1.0, -1.0))
    inv = vm("DIVIDE", (1.0, 1.0, 1.0), ray)
    k = sep(vm("SUBTRACT", vm("ABSOLUTE", inv), vm("MULTIPLY", p0, inv)))
    hit = vm("ADD", p0, vm("SCALE", ray, fm("MINIMUM", fm("MINIMUM", k[0], k[1]), k[2])))
    # the picture is drawn in perspective: the back wall is half the size of the opening
    img = vm("SCALE", hit, fm("DIVIDE", 0.5, fm("MULTIPLY_ADD", fm("ADD", sep(hit)[2], 1.0), 0.5, 1.0)))
    img = vm("MINIMUM", vm("MAXIMUM", vm("ADD", img, (0.5, 0.5, 0.0)), (0.01, 0.01, 0.0)), (0.99, 0.99, 1.0))
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(os.path.join(ATLAS_DIR, W.atlas_file(kw)), check_existing=True)
    tex.image.alpha_mode = "CHANNEL_PACKED"
    tex.extension = "EXTEND"
    nt.links.new(vm("SCALE", vm("ADD", attr("RoomTile"), img), 0.25), tex.inputs["Vector"])
    nt.links.new(tex.outputs["Color"], bs.inputs["Emission Color"])
    nt.links.new(vm("SCALE", tex.outputs["Color"], 0.5), bs.inputs["Base Color"])       # by day a dark room behind glass
    bs.inputs["Emission Strength"].default_value = 0.0
    bs.inputs["Roughness"].default_value = 0.05
    return m


# ---------------------------------------------------------------- stage
class Stage:
    def __init__(self, a):
        self.a = a
        T.clear()
        self.groups = {}
        self.lights = {}
        self.proto = {}
        d, nm = asset_folder(a.build, "shed", a.letter)
        self.shed, self.shed_subs = T.load_ours(d, nm, "shed")
        self._rooms(self.shed_subs, nm)
        self.rig = P._Rig(self.shed, a.samples)
        self.cam = P._make_camera(self.rig)
        self.world, self.sun = P._make_world(self.rig, **P.NOON)
        self.sheet = {}
        self.exposure = self.rig.scene.view_settings.exposure
        self.groups["shed"] = [self.shed] + self.shed_subs
        self._building("shed", self.shed, d, nm)
        d, nm = asset_folder(a.build, "pumphouse", a.letter)
        if os.path.isdir(d):
            o, subs = T.load_ours(d, nm, "pump")
            self._rooms(subs, nm)
            self.groups["pumphouse"] = [o] + subs
            self._building("pumphouse", o, d, nm)
        self._grounds()
        self._bought()

    # ---- assets ----
    @staticmethod
    def _rooms(subs, name):
        for s in subs:
            if s.name.endswith("_Win"):
                P._assign(s, room_material(s, name))

    def _building(self, key, o, d, name):
        """Maps from the composed family sheet, tint from the manifest's slot defaults."""
        sname = f"SkiTileSheet{self.a.letter}"
        sdir = os.path.join(self.a.build, "_" + sname)
        tint, rec = T.recipe_tint(key, d, name)
        k = json.dumps(tint, sort_keys=True)
        if k not in self.sheet:
            self.sheet[k] = snow_wrap(P._pbr_material(self.rig, sdir, sname, tint, mat_name=f"M_{key}"))
        P._assign(o, self.sheet[k])
        man = json.load(open(os.path.join(d, f"{name}.manifest.json"), encoding="utf-8"))
        rows = man["sub_objects"]["objects"]
        for r in rows:
            gx, gy, gz = r["position"]
            qx, qy, qz, qw = r["rotation"]
            yaw = -2.0 * math.atan2(qy, qw)
            self.place(key, r["prefab"], mathutils.Vector((-gx, -gz, gy)), yaw, lit=True)
        print(f"[stage] {key}: {len(rows)} vanilla rows, tint {tint}")

    def vanilla(self, prefab):
        """One hidden prototype per vanilla prop."""
        rp = VARIANT.get(prefab, prefab)
        if rp not in self.proto:
            before = set(bpy.data.objects)
            try:
                o, md, mn, t = T.load_vanilla(rp, self.a.bench, self.a.scripts)
                P._assign(o, snow_wrap(P._pbr_material(self.rig, md, mn, T.game_tint(t) if t else None, mat_name=f"M_{rp}")))
            except Exception as e:                         # noqa: BLE001 - a map the reader cannot decode
                got = [x for x in bpy.data.objects if x not in before]
                if got:
                    o = got[0]
                    P._assign(o, snow_wrap(flat_mat(f"M_{rp}", (0.20, 0.13, 0.08))))
                    print(f"[stage] {rp}: maps not decoded ({type(e).__name__}), plain wood stand-in color")
                else:                                      # no mesh in the dump: a cylinder of the measured bounds
                    b = json.load(open(os.path.join(HERE, "subobj_bounds.json"), encoding="utf-8"))["props"]
                    lo, hi = next(v["bounds"] for v in b.values() if v["prefab"] == prefab)
                    bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=0.5 * (hi[0] - lo[0]), depth=hi[1] - lo[1])
                    o = bpy.context.active_object
                    o.data.transform(mathutils.Matrix.Translation((0.0, 0.0, 0.5 * (hi[1] + lo[1]))))
                    P._assign(o, snow_wrap(flat_mat(f"M_{rp}", (0.06, 0.07, 0.06), 0.5)))
                    print(f"[stage] {rp}: no mesh in the dump, a cylinder of its bounds stands in")
            o.name = "proto_" + rp
            o.hide_render = True
            self.proto[rp] = o
        return self.proto[rp]

    def place(self, group, prefab, loc, yaw, lit=False):
        p = self.vanilla(prefab)
        o = bpy.data.objects.new(f"{group}_{prefab}_{len(self.groups.setdefault(group, []))}", p.data)
        bpy.context.scene.collection.objects.link(o)
        o.location = loc
        o.rotation_euler = (0.0, 0.0, yaw)
        self.groups[group].append(o)
        if lit and prefab in LAMPS:
            h, fwd, watts, cone = LAMPS[prefab]
            ld = bpy.data.lights.new(o.name + "_L", "SPOT" if cone else "POINT")
            ld.energy = watts
            ld.color = WARM
            ld.shadow_soft_size = 0.08
            if cone:
                ld.spot_size, ld.spot_blend = math.radians(cone), 0.6
            lo = bpy.data.objects.new(o.name + "_L", ld)
            bpy.context.scene.collection.objects.link(lo)
            lo.location = loc + mathutils.Vector((math.sin(yaw) * fwd, -math.cos(yaw) * fwd, h))
            self.lights.setdefault(group, []).append(lo)
        return o

    def _bought(self):
        """The props code adds: snowcats + bay lamps, risers + their lamp."""
        import importlib
        g = R.get_recipe("shed").builder.__globals__
        self.groomer = T.load_ours(os.path.abspath(self.a.groomer), "SkiGroomerA", "cat")[0]
        P._assign(self.groomer, snow_wrap(P._pbr_material(self.rig, os.path.abspath(self.a.groomer), "SkiGroomerA", None,
                                                          mat_name="M_cat")))
        self.groomer.hide_render = True
        rear = max(v.co.y for v in self.groomer.data.vertices)       # the nose looks along -Y of the exported frame
        for k, ((x, y, z), lamp) in enumerate(zip(g["SHED_CAT_ANCHORS"], g["SHED_LAMP_ANCHORS"])):
            c = bpy.data.objects.new(f"cat{k}", self.groomer.data)
            bpy.context.scene.collection.objects.link(c)
            c.location = fin((x, y, z)) - mathutils.Vector((0.0, rear, 0.0))
            self.groups[f"shed+{k}"] = [c]
            self.place(f"shed+{k}", g["LAMP_PROP"][0], fin(lamp), 0.0, lit=True)
        rd = os.path.join(os.path.abspath(self.a.riser), "SkiPumpRiserA")
        if "pumphouse" in self.groups and os.path.isdir(rd):
            riser = importlib.import_module("pump_riser")
            self.riser = load_ours(rd, "SkiPumpRiserA", "riser")[0]
            P._assign(self.riser, snow_wrap(P._pbr_material(self.rig, rd, "SkiPumpRiserA", T.game_tint(riser.TINT),
                                                            mat_name="M_riser")))
            self.riser.hide_render = True
            for k, p in enumerate(g["PUMP_ANCHORS"]):
                c = bpy.data.objects.new(f"riser{k}", self.riser.data)
                bpy.context.scene.collection.objects.link(c)
                c.location = fin(p)
                self.groups[f"pumphouse+{k}"] = [c]
                self.place(f"pumphouse+{k}", riser.LAMP_ROW[0], fin((p[0], p[1], riser.LAMP_Z)), 0.0, lit=True)

    def _plane(self, group, x0, x1, y0, y1, z, mat):
        a, b = fin((x0, y0, z)), fin((x1, y1, z))
        me = bpy.data.meshes.new("pl")
        xs, ys = sorted((a.x, b.x)), sorted((a.y, b.y))
        me.from_pydata([(xs[0], ys[0], z), (xs[1], ys[0], z), (xs[1], ys[1], z), (xs[0], ys[1], z)], [], [(0, 1, 2, 3)])
        o = bpy.data.objects.new(f"{group}_pl", me)
        bpy.context.scene.collection.objects.link(o)
        P._assign(o, mat)
        self.groups.setdefault(group, []).append(o)

    def _grounds(self):
        grass = snow_wrap(flat_mat("grass", (0.105, 0.125, 0.055), noise=0.30, scale=2.6))
        gravel = snow_wrap(flat_mat("gravel", (0.21, 0.195, 0.17), noise=0.25, scale=9.0))
        conc = snow_wrap(flat_mat("concrete", (0.30, 0.295, 0.28), noise=0.12, scale=1.3))
        self._plane("ground", -400, 400, -400, 400, 0.0, grass)
        self._plane("shed", -12.0, 12.0, -16.0, 16.0, 0.004, gravel)
        self._plane("shed", 1.4, 12.0, -15.6, 13.95, 0.009, conc)
        self._plane("pumphouse", 3.0, 8.0, -5.6, -2.8, 0.004, conc)
        self._plane("pumphouse", 3.0, 4.6, -2.8, 5.7, 0.004, gravel)

    # ---- render ----
    def shot(self, name, path):
        key, n, mode, eye, tgt, lens, res = SHOTS[name]
        on = {key, "ground"} | {f"{key}+{k}" for k in range(n)}
        night, winter = mode == "night", mode == "winter"
        for g, obs in self.groups.items():
            for o in obs:
                o.hide_render = g not in on
        for g, ls in self.lights.items():
            for lo in ls:
                lo.hide_render = not (night and g in on)
        for m in bpy.data.materials:
            if m.use_nodes and m.node_tree and "SNOW" in m.node_tree.nodes:
                m.node_tree.nodes["SNOW"].inputs[1].default_value = 1.0 if winter else 0.0
            if m.name.startswith(("M_", "ROOMS_")) and m.use_nodes:
                for b in m.node_tree.nodes:
                    if b.type == "BSDF_PRINCIPLED" and b.inputs["Emission Color"].is_linked:
                        b.inputs["Emission Strength"].default_value = \
                            0.0 if not night else (2.2 if m.name.startswith("M_") else ROOM_NIGHT)
        # the sun stands behind the camera's shoulder, so the walls it looks at are lit
        rot = (240.0 if eye[0] < 0 else (115.0 if eye[1] > 5.0 else 62.0))
        bg = self.world.node_tree.nodes["Background"]
        sky = next(k for k in self.world.node_tree.nodes if k.bl_idname == "ShaderNodeTexSky")
        for ln in list(bg.inputs[0].links):
            self.world.node_tree.links.remove(ln)
        if night:
            bg.inputs[0].default_value = (0.020, 0.032, 0.070, 1.0)
            bg.inputs[1].default_value = 1.0
            T.set_sun(self.world, self.sun, rot, 48.0)
            self.sun.data.energy = 0.22
            self.sun.data.color = (0.62, 0.74, 1.0)
        else:
            self.world.node_tree.links.new(sky.outputs[0], bg.inputs[0])
            bg.inputs[1].default_value = P.SKY_STRENGTH
            T.set_sun(self.world, self.sun, rot, 30.0 if winter else 42.0)
            sky.sun_elevation = math.radians(30.0 if winter else 42.0)
            self.sun.data.energy = 2.6 if winter else P.NOON["sun_energy"]
            self.sun.data.color = (1.0, 1.0, 1.0)
        e, t = fin(eye), fin(tgt)
        self.cam.location = e
        self.cam.rotation_euler = (t - e).to_track_quat("-Z", "Y").to_euler()
        self.cam.data.lens = float(lens)
        sc = self.rig.scene
        sc.view_settings.exposure = self.exposure + (0.0 if night else (0.1 if winter else 0.55))
        w, h = res or RES
        sc.render.resolution_x, sc.render.resolution_y = int(w * self.a.scale), int(h * self.a.scale)
        P._render(self.rig, path, engine="EEVEE")
        print(f"[stage] {name} -> {path}")


def main():
    a = args_()
    os.makedirs(a.out, exist_ok=True)
    st = Stage(a)
    names = [s.strip() for s in a.shots.split(",")] if a.shots else list(SHOTS)
    for n in names:
        if SHOTS[n][0] not in st.groups:
            print(f"[stage] {n} skipped: {SHOTS[n][0]} not built")
            continue
        st.shot(n, os.path.join(os.path.abspath(a.out), f"{n}.png"))
    print(f"[stage] PASS {len(names)} shot(s), vanilla props shown: {sorted(st.proto)}")
    _ = np


if __name__ == "__main__":
    main()
