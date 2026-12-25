"""
lift_tbar_finish.py - the T-bar models of lift_tbar.py, ready for the import: bones, maps, lower levels, FBX files.

    blender --background --factory-startup -t 4 --python-exit-code 1 --python assets/blender/lift_tbar_finish.py -- \
            --textures <assets/textures> [--import-root <assets/import>] [--only <name>,<name>] [--ao 48]

What it writes
--------------
- Towers: <import root>/towers/P/<name>. They have no PNG of their own. Every map key points at ../SkiLiftTowerFG8P (the chair tower
  in the game). Bones Root, TrainFront and TrainBack, as lift_tower.py makes them.
- Hanger and stick: <import root>/chairs/O/<name>, on the maps of ../SkiLiftChair6O. Rigid, no bones. The origin is the lowest point, as
  on our chairs. The colors of the two mesh prefabs differ from the chair (COLORS).
- Stations: <import root>/stations/tbar/A/<name>, each with its own baked set. Bones Root and Bullwheel, as lift_terminal.py makes them.
  Nothing lies under z 0: the game continues the edges at z 0 down into the ground.
The donor folders must hold their PNG files.

FRAMES. Authoring +X = travel becomes +Z in the game, authoring -Y (outboard) becomes +X in the game, up stays up.
"""

import argparse
import dataclasses
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset             # noqa: E402
import cs2_bake              # noqa: E402
import cs2_liftdress as D    # noqa: E402
import cs2_preview           # noqa: E402
import cs2_sheaves as S      # noqa: E402
import cs2_skin              # noqa: E402
import cs2_uv                # noqa: E402
import cs2_validate          # noqa: E402
import lift_tbar as L        # noqa: E402
import lift_tbar_stage as ST  # noqa: E402  (the pictograms of the boards)

REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
TOWER_DONOR, CARRIER_DONOR = "SkiLiftTowerFG8P", "SkiLiftChair6O"
TOWER_DIR, CARRIER_DIR, STATION_DIR = "towers/P", "chairs/O", "stations/tbar/A"
CARRIERS = ("SkiTBarHangerA", "SkiTBarStickA")
SHADE = 66.0

#: the colors of the mesh prefabs (ColorProperties, channels 1 to 3, sRGB as the game reads them)
FAMILY = ((0.25, 0.26, 0.275), (0.85, 0.25, 0.10), (1.0, 1.0, 1.0))
#: The hanger takes the gray of the bull wheel: its place on the map reads 0.78, the wheel 0.56. White metal vanishes on snow.
COLORS = {"SkiTBarHangerA": ((0.72, 0.72, 0.735), (1.0, 1.0, 1.0), (0.55, 0.55, 0.56)),
          "SkiTBarStickA": ((0.55, 0.55, 0.56), (1.0, 1.0, 1.0), (0.85, 0.25, 0.10))}

# ------------------------------------------------------------------------------------------------ places on the donor maps
# Rectangles (x0, y0, x1, y1) in pixels from the top left corner. Each one is an even patch of one surface without marks.
WHEEL_DISC = (766, 211)        # center of a wheel disc on the tower map
DISC_PX = 25.5                 # its radius
TOWER_PLACES = {
    "paint": [(25, 575, 115, 870)],
    "pad": [(190, 802, 282, 1012), (464, 802, 558, 1012)],         # both sides of the warning sign
    "plate": [(472, 392, 492, 448)],
    "concrete": [(518, 700, 554, 766)],
    "galv": [(779, 205, 790, 217)],
    "grate": [(779, 205, 790, 217)],
    S.WHEEL_KEY: [(779, 205, 790, 217)],
    S.LINER_KEY: [(367, 876, 379, 930)],                           # the black stroke of the warning sign
}
TOWER_HAZARD = (187, 779, 561, 796)                                # the yellow and black band
CARRIER_PLACES = {
    "SkiTBarHangerA": {"alu": [(224, 370, 288, 505)], "galv": [(224, 292, 288, 362)], "rubber": [(376, 290, 444, 380)]},
    "SkiTBarStickA": {"pad": [(80, 292, 150, 380)], "rubber": [(164, 310, 214, 360)]},
}
TOWER_PPM, CARRIER_PPM = 90.0, 260.0


def load_map(path):
    im = bpy.data.images.load(path)
    im.colorspace_settings.name = "Non-Color"
    im.alpha_mode = "CHANNEL_PACKED"
    w, h = im.size
    a = np.empty(w * h * 4, np.float32)
    im.pixels.foreach_get(a)
    bpy.data.images.remove(im)
    return a.reshape(h, w, 4)[::-1]


def place(obj, rects, size, ppm):
    """The UVs of a part: every side is projected along its main axis in meters and laid into a rectangle at `ppm` pixels a meter,
    or squeezed if it is larger. The long axis of the side runs along the long axis of the rectangle."""
    me = obj.data
    lay = me.uv_layers.get("UVMap") or me.uv_layers.new(name="UVMap")
    for other in [u.name for u in me.uv_layers if u.name != "UVMap"]:
        me.uv_layers.remove(me.uv_layers[other])
    m3 = obj.matrix_world.to_3x3()
    co = [obj.matrix_world @ v.co for v in me.vertices]
    sides = {}
    for p in me.polygons:
        n = m3 @ p.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        sides.setdefault((ax, n[ax] >= 0), []).append(p)
    for k, ((ax, pos), polys) in enumerate(sorted(sides.items())):
        x0, y0, x1, y1 = rects[k % len(rects)]
        i, j = [q for q in range(3) if q != ax]
        pts = {li: (co[me.loops[li].vertex_index][i], co[me.loops[li].vertex_index][j]) for p in polys for li in p.loop_indices}
        lo = [min(q[d] for q in pts.values()) for d in (0, 1)]
        ext = [max(q[d] for q in pts.values()) - lo[d] for d in (0, 1)]
        swap = (ext[0] > ext[1]) != (x1 - x0 > y1 - y0)
        w, h = (ext[1], ext[0]) if swap else ext
        su, sv = min(ppm, (x1 - x0) / max(w, 1e-6)), min(ppm, (y1 - y0) / max(h, 1e-6))
        ox, oy = x0 + ((x1 - x0) - w * su) / 2, y0 + ((y1 - y0) - h * sv) / 2
        for li, q in pts.items():
            a, b = q[0] - lo[0], q[1] - lo[1]
            if swap:
                a, b = b, a
            lay.data[li].uv = ((ox + a * su) / size, 1.0 - (oy + b * sv) / size)


def place_wheel(obj, size, patch):
    """The two side faces of a wheel on the disc of the donor, everything else on its gray rim."""
    me = obj.data
    place(obj, [patch], size, TOWER_PPM)
    lay = me.uv_layers["UVMap"]
    P = np.array([tuple(obj.matrix_world @ v.co) for v in me.vertices])
    c = (P.min(0) + P.max(0)) / 2
    m3 = obj.matrix_world.to_3x3()
    for p in me.polygons:
        if abs((m3 @ p.normal).y) > 0.99:
            for li in p.loop_indices:
                q = P[me.loops[li].vertex_index] - c
                lay.data[li].uv = ((WHEEL_DISC[0] + q[0] / L.WHEEL_R * DISC_PX) / size,
                                   1.0 - (WHEEL_DISC[1] - q[2] / L.WHEEL_R * DISC_PX) / size)


def place_hazard(obj, size):
    """The band of the crash pad: its own UVs are meters along the band."""
    lay = obj.data.uv_layers["UVMap"]
    x0, y0, x1, y1 = TOWER_HAZARD
    uv = np.array([tuple(d.uv) for d in lay.data])
    uv /= np.maximum(uv.max(0), 1e-6)
    for d, (u, v) in zip(lay.data, uv):
        d.uv = ((x0 + u * (x1 - x0)) / size, 1.0 - (y1 - v * (y1 - y0)) / size)


# ------------------------------------------------------------------------------------------------ joining, bones, files
def joined(name, parts, shift=(0.0, 0.0, 0.0)):
    """One tagged object in the net frame. Returns (object, part table)."""
    bpy.context.view_layer.update()
    table = cs2_asset.tag_parts(parts)
    bpy.ops.object.select_all(action="DESELECT")
    for o, _k in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = parts[0][0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.join()
    t = bpy.context.active_object
    t.name = t.data.name = name
    if any(shift):
        t.data.transform(Matrix.Translation(shift))
    cs2_asset.store_part_table(t, table)
    cs2_asset.orient_for_net(t)
    cs2_asset.shade_by_angle(t, SHADE, weighted=False)
    return t, table


def one_slot(t):
    t.data.materials.clear()
    t.data.polygons.foreach_set("material_index", [0] * len(t.data.polygons))


def tower_bones(table):
    """{part: bone}. The parts of the half toward +X (names on 1) ride TrainFront: that half looks to +Z in the game."""
    out = {}
    for n in table:
        if n.startswith(L.TRAIN):
            out[n] = {"0": "TrainBack", "1": "TrainFront"}[n[-1]]
    return out


def check(ok, label, detail=""):
    if not ok:
        raise RuntimeError(f"{label} {detail}")
    print(f"[tbar-finish] ok {label}")


def write_skinned(levels, table, bones, heads, out_dir, name):
    """Weights, armature and the FBX of every level, then the round trip of the files."""
    arm = cs2_skin.build_armature(name + "Rig", heads)
    weights = {}
    for i, o in enumerate(levels):
        weights[str(i)] = cs2_skin.assign(o, table, bones, list(heads))
        cs2_asset.export_fbx_skinned(o, arm, os.path.join(out_dir, f"{name}.fbx" if i == 0 else f"{name}_LOD{i}.fbx"))
    for i, w in weights.items():
        check(all(w[b] > 0 for b in heads), f"{name} LOD{i}: every bone moves something", str(w))
    return arm, weights


RUN_ARGS = {}       # the arguments of this run, for the manifests


def run_args(a):
    """vars(a) with each folder named from `assets` on: a manifest holds no path of this machine."""
    def short(v):
        v = v.replace("\\", "/")
        return v[v.rindex("/assets/") + 1:] if "/assets/" in v else os.path.basename(v)
    return {k: short(v) if k in ("textures", "import_root", "work") else v for k, v in vars(a).items()}


def finish_folder(name, out_dir, spec, manifest, objs):
    """Validation and manifest of one asset folder. `objs` = the scene objects of the asset: renamed, so that the files can load."""
    for o in objs:
        o.name = o.name + "Src"
        o.data.name = o.name
    findings = cs2_validate.validate_asset_folder(out_dir, name, spec)
    warn = [f[1] + ": " + f[2] for f in findings if f[0] == "WARN"]
    print(f"[tbar-finish] {name}: 0 errors, {len(warn)} warnings " + " | ".join(w[:150] for w in warn))
    cs2_validate.write_manifest(out_dir, name, {"generator": "lift_tbar_finish.py", "args": RUN_ARGS, "kind": spec["kind"], "caps": spec,
                                                "warnings": warn, **manifest})


def bounds_game(t):
    """The bounds in the game frame, meters: x = -net x, y = net z, z = -net y."""
    P = np.array([tuple(v.co) for v in t.data.vertices])
    lo, hi = P.min(0), P.max(0)
    return {"min": [round(float(v), 4) for v in (-hi[0], lo[2], -hi[1])],
            "max": [round(float(v), 4) for v in (-lo[0], hi[2], -lo[1])]}


def folder(root, sub, name):
    d = os.path.join(root, *sub.split("/"), name)
    os.makedirs(d, exist_ok=True)
    cs2_asset.assert_new_asset_name(name, REPO)
    for f in os.listdir(d):                       # only the files of this very asset
        if f in (f"{name}.fbx", f"{name}.manifest.json", "settings.json") or f.startswith(f"{name}_"):
            os.remove(os.path.join(d, f))
    return d


def drop(objs):
    for o in objs:
        data = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if isinstance(data, bpy.types.Mesh):
            bpy.data.meshes.remove(data)


# ------------------------------------------------------------------------------------------------ towers
def tower(name, a):
    size = 1024
    out_dir = folder(a.import_root, TOWER_DIR, name)
    rope_z = L.ALL_TOWERS[name]
    levels, table0 = [], None
    weights = {}
    heads = {"Root": (0.0, 0.0, 0.0), "TrainFront": (0.0, 0.0, rope_z), "TrainBack": (0.0, 0.0, rope_z)}
    arm = cs2_skin.build_armature(name + "Rig", heads)
    for lv in (0, 1, 2):
        parts, _i = L.build(name, level=lv)
        bpy.context.view_layer.update()
        for o, key in parts:
            if key == "hazard":
                place_hazard(o, size)
            elif o.name.startswith("sheave_") and not o.name.startswith("sheave_hub"):
                place_wheel(o, size, TOWER_PLACES[S.WHEEL_KEY][0])
            else:
                place(o, TOWER_PLACES[key], size, TOWER_PPM)
        t, table = joined(name if lv == 0 else f"{name}_LOD{lv}", parts)
        one_slot(t)
        bones = tower_bones(table)
        if lv == 0:
            table0 = table
            # the horns stand on the pin itself, so they have no side
            by_side = cs2_skin.bones_by_travel(t, table, lambda n: n.startswith(L.TRAIN) and not n.startswith("horn_"), "TrainFront",
                                               "TrainBack")
            bad = {k: (bones[k], v) for k, v in by_side.items() if bones[k] != v}
            check(not bad, f"{name}: the names of the halves and their sides agree", str(bad))
        weights[str(lv)] = cs2_skin.assign(t, table, bones, list(heads))
        check(all(v > 0 for v in weights[str(lv)].values()), f"{name} LOD{lv}: every bone moves something")
        cs2_asset.export_fbx_skinned(t, arm, os.path.join(out_dir, f"{name}.fbx" if lv == 0 else f"{name}_LOD{lv}.fbx"))
        levels.append(t)
    cs2_asset.sibling_settings(out_dir, name, TOWER_DONOR, 2)
    trip = cs2_skin.roundtrip(out_dir, name, 2, heads, check, name)
    n = [cs2_asset.tri_count(t) for t in levels]
    y0 = rope_z
    arm_z = rope_z + (L.HOLD_ARM_OVER_ROPE if name in L.HOLD_TOWERS else L.ARM_OVER_ROPE)
    top = max(v.co.z for v in levels[0].data.vertices)
    plate_y = arm_z - L.ARM_H / 2 - 0.02 - L.PLATE[1] / 2
    finish_folder(name, out_dir, {"kind": "tower", "lod0_cap": int(L.CAPS[name] * L.CAP_SLACK), "lod1_ratio": 0.5, "lod2_cap": 500,
                                  "hero": False, "expected_lods": (1, 2), "top_y": top}, {
        "tris": {f"LOD{i}": v for i, v in enumerate(n)}, "part_table": table0, "bounds_game": bounds_game(levels[0]),
        "colors_srgb": FAMILY, "shared_from": f"../{TOWER_DONOR}/{TOWER_DONOR}", "atlas_px": size,
        "bones": {"heads_game": {b: [-h[0] + 0.0, h[2], -h[1] + 0.0] for b, h in heads.items()}, "weights": weights,
                  "roundtrip": trip},
        "anchors_game": {"up": [L.HALF_GAUGE, y0, 0.0], "down": [-L.HALF_GAUGE, y0, 0.0]},
        "number_plate_game": {"center": [round(0.88 - L.PLATE[0] / 2, 4), round(plate_y, 4), 0.0], "faces_z": [0.012, -0.012],
                              "size": list(L.PLATE)},
        "hold_down": name in L.HOLD_TOWERS}, levels)
    drop(levels + [arm])
    return n


# ------------------------------------------------------------------------------------------------ hanger and stick
def carrier(name, a):
    size = 512
    out_dir = folder(a.import_root, CARRIER_DIR, name)
    places = CARRIER_PLACES[name]
    levels, low = [], None
    for lv in (0, 1, 2):
        parts, _i = L.build(name, level=lv)
        bpy.context.view_layer.update()
        if lv == 0:
            low = min((o.matrix_world @ v.co).z for o, _k in parts for v in o.data.vertices)
        for o, key in parts:
            place(o, places[key], size, CARRIER_PPM)
        t, table = joined(name if lv == 0 else f"{name}_LOD{lv}", parts, (0.0, 0.0, -low))
        one_slot(t)
        cs2_asset.export_fbx(t, os.path.join(out_dir, f"{name}.fbx" if lv == 0 else f"{name}_LOD{lv}.fbx"))
        levels.append(t)
    path = cs2_asset.sibling_settings(out_dir, name, CARRIER_DONOR, 2)
    settings = json.load(open(path, encoding="utf-8"))
    settings.pop("useProceduralAnimation")                 # no bones: the code moves the whole object
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(settings, fh, indent=2)
    n = [cs2_asset.tri_count(t) for t in levels]
    pivot = [0.0, round(-low, 4), 0.0]
    print(f"[tbar-finish] {name}: {'GripRope' if name == 'SkiTBarHangerA' else 'BarPivot'} = {pivot} (meters, x y z in the game, from "
          f"the origin of the mesh)")
    finish_folder(name, out_dir, {"kind": "hanging", "lod0_cap": int(L.CAPS[name] * L.CAP_SLACK), "lod1_ratio": 0.5, "lod2_cap": 100,
                                  "expected_lods": (1, 2)}, {
        "tris": {f"LOD{i}": v for i, v in enumerate(n)}, "part_table": table, "bounds_game": bounds_game(levels[0]),
        "colors_srgb": COLORS[name], "shared_from": f"../{CARRIER_DONOR}/{CARRIER_DONOR}", "atlas_px": size,
        "pivot_game": pivot, "reach_m": [L.REACH_EMPTY, round(L.REACH_MAX, 3)], "rake_deg": L.RAKE_DEG}, levels)
    drop(levels)
    return n


# ------------------------------------------------------------------------------------------------ stations: maps
BULL = ("bullrim", "bullhub", "bullcap", "spoke_")
STATION_ATLAS = {"SkiTBarBaseA": 1024, "SkiTBarTopA": 1024}     # 55 and 70 px a meter, as our chair stations have
#: more pixels for what the eye reads, fewer for what lies flat or hides
DENSITY = {"label_": 3.2, "hutwall": 1.3, "hutroof": 1.2, "door": 1.3, "hazard_": 2.0, "crashpad_": 1.1, "bullrim": 0.8, "spoke_": 0.8,
           "wheelrope": 0.6, "foot": 0.7, "hutslab": 0.6, "outfoot": 0.7, "cwfoot": 0.6, "cweight": 0.7, "shaft": 0.6}
#: triangles for the round parts of LOD1 and LOD2
REST = {"SkiTBarBaseA": (740, 235), "SkiTBarTopA": (300, 200)}
LOD1_DROP = ("postbolt_", "outbolt_", "motorfin_", "motorcable", "motorfan", "gearring2", "gusset_foot", "snowbrk_", "cabinetlock",
             "cabinetlabel", "cabinetduct", "conduitdown", "postbox", "axle_", "horn_", "bullcap", "tool", "shovel", "broom")
LOD2_DROP = LOD1_DROP + ("sheave_", "liner_", "guard_", "pivot_", "gusset_", "snowbar_", "pipe", "drip_", "win_front_bar",
                         "motorbox", "brakecaliper", "brakedisc", "gearring", "bearing", "door_hut_handle", "door_hut_kick", "shoe_",
                         "cwcheek_", "cwstrap_", "cwsheave", "cwlug", "cweye", "swivel", "cwarm", "corner_", "skirt", "outflange",
                         "baseplate", "doorstep", "estop", "wand", "hazard_", "ext", "win_front_l", "win_front_r", "win_front_t", "win_front_sill",
                         "win_side_l", "win_side_r", "win_side_t", "win_side_sill", "door_hut_jamb", "door_hut_head", "outarmcap_", "rocker_",
                         "drop_", "cabinet", "board_ops", "board_track", "headcap", "outpostcap", "board_load",
                         "label_load")


#: plain boxes and thin posts: a lower level takes them as they are. Only the round parts lose triangles
KEEP = ("foot", "outfoot", "hutslab", "cwfoot", "post", "headbeam", "headbrace", "spine", "outarm", "hutwall", "hutroof", "win_",
        "door", "rocker_", "drop_", "riser_", "spoke_", "fencerail_", "cweight", "cwbeam", "cwpost_", "cabinet", "label_", "board_", "carriage",
        "corner_", "skirt", "drip_", "flange", "baseplate", "outflange")


class KeepParts:
    """The hook of cs2_asset.make_lod_chain: the wheels in their lower form (cs2_sheaves) and the parts of KEEP untouched."""

    def __init__(self):
        self.wheels = S.lod_fixed()
        self.ids = set()

    def parts(self, table):
        self.ids = {i for i, n in enumerate(table, 1) if n.startswith(KEEP)}
        return self.wheels.parts(table) | self.ids

    def apply(self, obj, table, level):
        n, tris = self.wheels.apply(obj, table, level)
        me = obj.data
        part = np.zeros(len(me.polygons), np.int32)
        me.attributes["part"].data.foreach_get("value", part)
        kept = {}
        for p, q in zip(me.polygons, part):
            if q in self.ids:
                kept[table[q - 1]] = kept.get(table[q - 1], 0) + len(p.vertices) - 2
        print(f"[tbar-finish] LOD{level} kept: " + ", ".join(f"{k} {v}" for k, v in sorted(kept.items(), key=lambda q: -q[1])))
        return n + len(kept), tris + sum(kept.values())


def _save_srgb(path, linear):
    """A linear picture (rows from the top) as an sRGB PNG."""
    h, w = linear.shape[:2]
    im = bpy.data.images.new(os.path.basename(path), w, h, alpha=False)
    px = np.ones((h, w, 4), np.float32)
    px[..., :3] = cs2_preview._linear_to_srgb(np.clip(linear[..., :3], 0, 1).astype(np.float32))
    im.pixels.foreach_set(px[::-1].ravel())
    im.filepath_raw, im.file_format = path, "PNG"
    im.save()
    bpy.data.images.remove(im)


def _save_data(path, rgb):
    h, w = rgb.shape[:2]
    im = bpy.data.images.new(os.path.basename(path), w, h, alpha=False, is_data=True)
    im.colorspace_settings.name = "Non-Color"
    px = np.ones((h, w, 4), np.float32)
    px[..., :3] = rgb
    im.pixels.foreach_set(px[::-1].ravel())
    im.filepath_raw, im.file_format = path, "PNG"
    im.save()
    bpy.data.images.remove(im)


def mottle(n=512, seed=5):
    """A tile of soft weathering around 0.80: brightness varies by about 6 % over half a meter."""
    f = np.fft.fft2(np.random.default_rng(seed).standard_normal((n, n)))
    k = np.hypot(*np.meshgrid(np.fft.fftfreq(n) * n, np.fft.fftfreq(n) * n))
    g = np.real(np.fft.ifft2(f * (k > 0) / np.maximum(k, 1.0) ** 1.3 * np.exp(-(k / 90.0) ** 2)))
    return 0.80 * (1.0 + 0.06 * np.clip(g / g.std(), -2.5, 2.5))


def ribs(n, count, slope, dark):
    """(brightness, normal picture) of `count` raised ribs across a tile. The ribs run along u. `slope` = the
    sides of a rib, `dark` = how much darker the foot of a rib is."""
    x = ((np.arange(n) + 0.5) / n * count) % 1.0                       # rows from the top of the picture
    side = np.where(x < 0.14, 1.0, 0.0) - np.where((x > 0.34) & (x < 0.48), 1.0, 0.0)
    ny = slope * side / np.sqrt((slope * side) ** 2 + 1.0)
    nrm = np.stack([np.full(n, 0.5), ny * 0.5 + 0.5, np.sqrt(1.0 - ny ** 2) * 0.5 + 0.5], -1)
    bright = 1.0 - dark * (side < 0) + 0.4 * dark * (side > 0)
    return np.broadcast_to(bright[:, None, None], (n, n, 1)), np.broadcast_to(nrm[:, None], (n, n, 3))


def sources(parts, a, work):
    """The materials of the previews as sources for the bake: {material slot: SourceSet}."""
    MS, lin = cs2_bake.MaterialSpec, ST.lin
    soft = os.path.join(work, "mottle.png")
    g = mottle()
    _save_srgb(soft, np.repeat(g[..., None], 3, -1))
    plain = {   # color (sRGB), roughness, metal, recolor slot
        "paint": ((0.25, 0.26, 0.275), 0.48, 0.1, 1), "trim": ((0.25, 0.26, 0.275), 0.55, 0.1, 1),
        "drive": ((0.30, 0.33, 0.35), 0.45, 0.1, 0), S.WHEEL_KEY: ((0.57, 0.575, 0.58), 0.60, 0.30, 0),
        S.LINER_KEY: ((0.10, 0.10, 0.105), 0.85, 0.0, 0), "rubber": ((0.12, 0.12, 0.125), 0.75, 0.0, 0),
        "pad": (cs2_asset.PAD_RGB, 0.70, 0.0, 2), "door": ((0.0625, 0.3125, 0.25), 0.55, 0.0, 0),
        "glass": ((0.07, 0.09, 0.11), 0.08, 0.0, 0), "rope": ((0.32, 0.32, 0.33), 0.55, 0.5, 0),
        "safety_yellow": ((0.93, 0.72, 0.06), 0.5, 0.0, 0), "safety_black": ((0.10, 0.10, 0.10), 0.6, 0.0, 0),
        "darksteel": ((0.20, 0.21, 0.22), 0.5, 0.1, 0), "fire_red": ((0.72, 0.08, 0.06), 0.45, 0.0, 0),
        "alu": ((0.79, 0.80, 0.81), 0.45, 0.2, 0)}
    spec = {k: MS(albedo=lin(c), rough=r, metal=m, slot=s, metres_per_tile=4.0) for k, (c, r, m, s) in plain.items()}
    spec["galv"] = MS(texture_set="Metal032", metres_per_tile=2.0, tint=(1.672, 1.544, 1.408), rough=0.62, metal=0.25)
    spec["roof"] = MS(texture_set="Metal032", metres_per_tile=2.0, tint=(1.45, 1.36, 1.28), rough=0.60, metal=0.25)
    spec["grate"] = MS(texture_set="Metal032", metres_per_tile=2.0, tint=(1.15, 1.08, 1.0), rough=0.65, metal=0.25)
    spec["concrete"] = MS(texture_set="Concrete034", metres_per_tile=3.0, tint=(0.661, 0.625, 0.547), rough=0.80, metal=0.0)
    spec["hutclad"] = MS(texture_set="PHWeatheredPlankSiding", metres_per_tile=2.4, tint=(1.15, 0.98, 0.80), rough=0.80, metal=0.0)
    spec["timber"] = MS(texture_set="PHWeatheredBrownPlanks", metres_per_tile=1.6, tint=(2.3, 2.05, 1.75), rough=0.80, metal=0.0)
    keys = sorted({k for _o, k in parts})
    for k in keys:
        if k == "hazard" or k.startswith("label"):
            spec[k] = MS(albedo=(0.5, 0.5, 0.5), rough=0.55, metal=0.0)
    missing = [k for k in keys if k not in spec]
    if missing:
        raise KeyError(f"materials without a source: {missing}")
    src = cs2_bake.material_sources({k: spec[k] for k in keys}, parts, texture_root=a.textures)
    for i, k in enumerate(keys):
        put = lambda **kw: src.__setitem__(i, dataclasses.replace(src[i], **kw))      # noqa: B023, E731 - used at once
        if k in plain and k not in ("glass", S.LINER_KEY, "rubber", "rope", "safety_black"):
            c = src[i].base
            put(base=soft, tint=tuple(v / 0.80 ** 2.2 for v in c))
        elif k in ("roof", "grate"):
            n, count = 1024, 7 if k == "roof" else 36
            dark, nrm = ribs(n, count, 0.45 if k == "roof" else 0.20, 0.14 if k == "roof" else 0.25)
            im = cs2_preview._srgb_to_linear(load_map(src[i].base)[:n, :n, :3])
            if k == "roof":                                      # both huts fall along y: the seams run down the slope, along v
                dark, nrm = np.swapaxes(dark, 0, 1), np.swapaxes(nrm, 0, 1)[..., [1, 0, 2]]
            b, nn = os.path.join(work, f"{k}.png"), os.path.join(work, f"{k}n.png")
            _save_srgb(b, im * dark)
            _save_data(nn, nrm)
            put(base=b, normal=nn, normal_convention="GL")
        elif k == "hazard":
            n = 256
            y, x = np.mgrid[0:n, 0:n] / n
            s = (((x + (1.0 - y)) % 1.0) > 0.5)[..., None]
            p = os.path.join(work, "hazard.png")
            _save_srgb(p, np.where(s, np.array(lin((0.08, 0.08, 0.085))), np.array(lin((0.95, 0.74, 0.05)))))
            put(base=p, uv="UVOwn", rough=0.60)
        elif k.startswith("label"):
            p = os.path.join(work, k.replace(":", "_") + ".png")
            _save_srgb(p, label_picture(k)[::-1])
            put(base=p, uv="UVOwn")
    return src, keys


def label_picture(key):
    """The picture of a board, linear, rows from the bottom."""
    if key == "label:letgo":
        class Grab(dict):
            def image(self, k, px):
                self[k] = px
        g = Grab()
        ST.let_go(g)
        return g[key][..., :3]
    kind, size, words = {"label:track": ("tickets", (0.73, 0.32), ("STAY IN", "TRACK")), "label:load": ("waithere", (0.66, 0.385),
                                                                                                    ("LOAD", "HERE")),
                         "label:ops": ("ops", (1.06, 0.28), None), "label": ("waithere", (0.66, 0.385), ("LOAD", "HERE"))}[key]
    h, w = int(size[1] * 700), int(size[0] * 700)
    base, ctl = np.zeros((h, w, 4), np.float32), np.zeros((h, w, 4), np.float32)
    D.paint_board(kind, (0, h, 0, w), None, base, ctl, size_m=size, words=words)
    return base[..., :3]


# ------------------------------------------------------------------------------------------------ stations: mesh
def cut_ground(parts):
    """Every vertex under z 0 rises to z 0. Faces that then lie flat on the ground go away."""
    bpy.context.view_layer.update()
    for o, _k in parts:
        o.data.transform(o.matrix_world)
        o.matrix_world = Matrix.Identity(4)
        bm = bmesh.new()
        bm.from_mesh(o.data)
        for v in bm.verts:
            if v.co.z < 1e-4:
                v.co.z = 0.0
        flat = [f for f in bm.faces if all(v.co.z <= 1e-6 for v in f.verts)]
        if flat:
            bmesh.ops.delete(bm, geom=flat, context="FACES")
        bm.to_mesh(o.data)
        bm.free()
    bpy.context.view_layer.update()


def seed(obj):
    """The layer that the packer starts from: one smart projection per part, moved out of the unit square."""
    lay = obj.data.uv_layers.new(name="UVSeed", do_init=False)
    obj.data.uv_layers.active = lay
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.0, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    lay = obj.data.uv_layers["UVSeed"].data
    uv = np.empty(len(lay) * 2, dtype=np.float32)
    lay.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    uv[:, 0] += 2.0 - np.floor(uv[:, 0].min())
    lay.foreach_set("uv", uv.ravel())


def station(name, a):
    out_dir = folder(a.import_root, STATION_DIR, name)
    work = os.path.join(a.work, name)
    os.makedirs(work, exist_ok=True)
    A = a.atlas or STATION_ATLAS[name]
    parts, info = L.build(name)
    cut_ground(parts)
    for o, k in parts:
        lay = o.data.uv_layers
        lay.active.name = "UVOwn"
        for u in [u.name for u in lay if u.name != "UVOwn"]:
            lay.remove(lay[u])
        if k == "hazard":
            for d in lay["UVOwn"].data:
                d.uv = (d.uv[0] / 0.15, d.uv[1] / 0.15)
        for extra in [c.name for c in o.data.color_attributes]:
            o.data.color_attributes.remove(o.data.color_attributes[extra])
    cs2_uv.set_density(parts, DENSITY)
    for o, _k in parts:
        seed(o)
    src, keys = sources(parts, a, work)
    tri_by = {}
    for o, _k in parts:
        tri_by[o.name] = L.tris([(o, _k)])
    t, table = joined(name, parts)
    n0 = cs2_asset.tri_count(t)
    print(f"[tbar-finish] {name}: {len(table)} parts, {n0} tris, materials {keys}")
    print("[tbar-finish] largest parts: " + ", ".join(f"{k} {v}" for k, v in sorted(tri_by.items(), key=lambda q: -q[1])[:40]))
    ring = cs2_validate.ground_ring_report(t)
    check(ring["verdict"] == "OK" and not ring["blocked_edges"] and not ring["below_verts"], f"{name}: the edges at z 0 are open",
          str(ring))
    cs2_bake.bake_unique(t, out_dir, name, A, src, ao_samples=a.ao, src_uv="UVSeed", margin_px=max(2, A * 3 // 1024))
    dens = cs2_uv.face_px_per_m(t.data, t.data.uv_layers[cs2_uv.UNIQUE_LAYER], A)
    area = np.array([p.area for p in t.data.polygons])
    order = np.argsort(dens)
    med = float(dens[order][np.searchsorted(np.cumsum(area[order]), area.sum() / 2)])
    print(f"[tbar-finish] {name}: {area.sum():.0f} m2 on {A} px, {med:.0f} px a meter in the middle")
    low_rails = tuple(k for k in table if k.startswith("fencerail_") and k.endswith("0"))
    lods = cs2_asset.make_lod_chain(t, name, targets=REST[name], tol=0.35, delete_prefixes=(LOD1_DROP, LOD2_DROP + low_rails),
                                    shade_angle=SHADE, fixed=KeepParts())
    for lv, o in enumerate(lods, 1):
        r = cs2_validate.ground_ring_report(o)
        check(r["verdict"] == "OK" and not r["blocked_edges"] and not r["below_verts"], f"{name} LOD{lv}: the edges at z 0 are open", str(r))
    levels = [t] + lods
    heads = {"Root": (0.0, 0.0, 0.0), "Bullwheel": (0.0, 0.0, L.STATION_ROPE_Z)}
    bones = {n: "Bullwheel" for n in table if n.startswith(BULL)}
    arm, weights = write_skinned(levels, table, bones, heads, out_dir, name)
    cs2_asset.write_settings(out_dir, name, supplied_lods=(1, 2), procedural_animation=True)
    trip = cs2_skin.roundtrip(out_dir, name, 2, heads, check, name)
    n = [cs2_asset.tri_count(o) for o in levels]
    b = bounds_game(t)

    def game(p):
        return [round(-p[1] + 0.0, 4), round(p[2], 4), round(p[0] + 0.0, 4)]
    m = info["m"]
    dx, dy, dz = info["door"]
    s = 1 if dy > 0 else -1
    lamp = m @ Vector((dx, dy + s * 0.01, dz + 2.20))
    out = (m.to_3x3() @ Vector((0, s, 0))).normalized()
    anchors = L.BASE_ANCHORS if name == "SkiTBarBaseA" else L.TOP_ANCHORS
    pts = {"load": game(L.LOAD_POINT), "queue": [game(q) for q in L.QUEUE_POINTS]} if name == "SkiTBarBaseA" else {"unload": game(L.UNLOAD_POINT)}
    finish_folder(name, out_dir, {"kind": "building", "lod0_cap": int(L.CAPS[name] * L.CAP_SLACK), "lod2_cap": 500, "hero": True,
                                  "expected_lods": (1, 2)}, {
        "tris": {f"LOD{i}": v for i, v in enumerate(n)}, "part_table": table, "bounds_game": b, "colors_srgb": FAMILY, "atlas_px": A,
        "px_per_m_median": round(med, 1), "ao_samples": a.ao,
        "bones": {"heads_game": {k: [-h[0] + 0.0, h[2], -h[1] + 0.0] for k, h in heads.items()}, "weights": weights, "roundtrip": trip},
        "anchors_game": {k: game(v) for k, v in anchors.items()}, "points_game": pts,
        "wall_lamp_game": {"at": game(lamp), "faces": game(out)}}, levels)
    drop(levels + [arm])
    return n


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="lift_tbar_finish.py")
    ap.add_argument("--textures", required=True)
    ap.add_argument("--import-root", default=os.path.join(HERE, "..", "import"))
    ap.add_argument("--only", default=None)
    ap.add_argument("--ao", type=int, default=48)
    ap.add_argument("--atlas", type=int, default=0, help="another map size for the stations")
    ap.add_argument("--work", default=os.path.join(HERE, "..", "preview", "tbar-work"), help="folder for the source pictures of the bake")
    a = ap.parse_args(argv)
    for k in ("textures", "import_root", "work"):
        setattr(a, k, os.path.abspath(getattr(a, k)))
    RUN_ARGS.update(run_args(a))
    only = a.only.split(",") if a.only else list(L.CAPS)
    rows = {}
    for name in only:
        for o in list(bpy.data.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        rows[name] = (carrier if name in CARRIERS else tower if name in L.ALL_TOWERS else station)(name, a)
    for name, n in rows.items():
        print(f"[tbar-finish] {name}: LOD0 {n[0]}, LOD1 {n[1]} ({n[1] / n[0]:.2f}), LOD2 {n[2]} ({n[2] / n[0]:.2f})")
    print("[tbar-finish] PASS")


if __name__ == "__main__":
    main()
