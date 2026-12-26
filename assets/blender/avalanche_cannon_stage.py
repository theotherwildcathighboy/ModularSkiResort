"""
avalanche_cannon_stage.py - the review views of SkiAvalancheCannon on a snow slope, from the exported folder (FBX + maps).

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/avalanche_cannon_stage.py -- \
        --asset <folder> --out <png folder> [--views near,skier,...]

The stage frame is the authoring frame of avalanche_cannon.py: +X = downhill, the slope runs through z 0 at the lot's front edge.
Every material draws single-sided, as the game does. `fault` paints faces seen from behind magenta and counts the pixels.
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
import avalanche_cannon as AC  # noqa: E402
import cs2_preview as P        # noqa: E402

V = mathutils.Vector
BIG, WIDE, SMALL = (1200, 900), (1400, 800), (800, 600)
#: name: (slope or None, target, direction to the camera, distance, vertical fov, resolution, level)
VIEWS = {
    "near": (35, (2.4, -0.7, 3.0), (1.0, 1.05, 0.34), 13.0, 40, BIG, 0),
    "side": (35, (2.0, -0.5, 2.9), (0.12, 1.0, 0.10), 13.5, 40, BIG, 0),
    "shelter": (35, (0.6, -2.2, 4.3), (1.0, -0.42, 0.22), 7.6, 42, BIG, 0),
    "uphill": (35, (1.2, -0.9, 3.8), (-0.8, 0.75, 0.75), 12.0, 40, BIG, 0),
    "mouth": (35, (4.6, 0.0, 3.0), (0.92, 0.30, -0.52), 4.6, 45, BIG, 0),
    "city": (35, (1.5, -0.5, 2.8), (1.0, 0.85, 0.85), 60.0, 45, WIDE, 0),
    "slope20": (20, (1.8, -0.6, 2.3), (0.35, 1.0, 0.22), 14.0, 40, SMALL, 0),
    "slope42": (42, (1.8, -0.6, 2.8), (0.35, 1.0, 0.22), 14.0, 40, SMALL, 0),
    "flat": (0, (1.8, -0.6, 2.3), (0.35, 1.0, 0.22), 14.0, 40, SMALL, 0),
    "wire": (None, (2.0, -0.9, 2.6), (1.0, 1.05, 0.30), 13.5, 40, BIG, 0),
    "lod0": (35, (2.4, -0.9, 3.1), (1.0, 1.05, 0.30), 12.5, 40, SMALL, 0),
    "lod1": (35, (2.4, -0.9, 3.1), (1.0, 1.05, 0.30), 12.5, 40, SMALL, 1),
    "lod2": (35, (2.4, -0.9, 3.1), (1.0, 1.05, 0.30), 12.5, 40, SMALL, 2),
}


def flat_mat(name, rgb, rough=0.9):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*rgb, 1)
    b.inputs["Roughness"].default_value = rough
    return m


def snow_mat():
    m = flat_mat("Snow", (0.80, 0.83, 0.87), 0.8)
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 0.9
    noise.inputs["Detail"].default_value = 6
    co = nt.nodes.new("ShaderNodeTexCoord")
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.35
    bump.inputs["Distance"].default_value = 0.25
    nt.links.new(co.outputs["Object"], noise.inputs["Vector"])
    nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], b.inputs["Normal"])
    return m


def slope_plane(deg, mat):
    bpy.ops.mesh.primitive_plane_add(size=900)
    g = bpy.context.active_object
    g.rotation_euler = (0, math.radians(deg), 0)
    g.location = (AC.LOT_EDGE, 0, 0)
    g.data.materials.append(mat)
    return g


def person(x, y, deg, mat):
    """A 1.80 m figure on skis, for scale."""
    z = AC.ground_z(x, deg)
    out = []
    for r, h0, h1 in ((0.13, 0.0, 0.85), (0.22, 0.8, 1.45), (0.12, 1.5, 1.8)):
        bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=r, depth=h1 - h0, location=(x, y, z + (h0 + h1) / 2))
        out.append(bpy.context.active_object)
    for s in (-0.11, 0.11):
        bpy.ops.mesh.primitive_cube_add(size=1, location=(x, y + s, z + 0.03), rotation=(0, math.radians(deg), 0))
        out.append(bpy.context.active_object)
        out[-1].scale = (1.7, 0.09, 0.03)
    for o in out:
        o.data.materials.append(mat)
    return out


def load(asset, name, level):
    o = P.import_generation(os.path.join(asset, f"{name}{f'_LOD{level}' if level else ''}.fbx"))
    o.name = f"Stage{level}"
    o.data.transform(mathutils.Matrix.Rotation(math.radians(90), 4, "Z"))
    return o


def fault_material():
    m = bpy.data.materials.new("Fault")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    mix = nt.nodes.new("ShaderNodeMixShader")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    a, b = nt.nodes.new("ShaderNodeEmission"), nt.nodes.new("ShaderNodeEmission")
    a.inputs[0].default_value, b.inputs[0].default_value = (0.25, 0.25, 0.25, 1), (1, 0, 1, 1)
    nt.links.new(geo.outputs["Backfacing"], mix.inputs[0])
    nt.links.new(a.outputs[0], mix.inputs[1])
    nt.links.new(b.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs[0])
    return m


def render_all(asset, out, views="all"):
    name = os.path.basename(os.path.normpath(asset))
    os.makedirs(out, exist_ok=True)
    for o in bpy.data.objects:
        o.hide_render = True
    want = list(VIEWS) + ["fault"] if views == "all" else views.split(",")
    lv = {k: load(asset, name, k) for k in range(3) if os.path.isfile(os.path.join(asset, f"{name}{f'_LOD{k}' if k else ''}.fbx"))}
    rig = P._Rig(lv[0], 48)
    P.SKY_ROTATION_DEG = 232.0
    _w, sun = P._make_world(rig, 38.0, 3.6)
    sun.data.angle = math.radians(1.2)
    cam = P._make_camera(rig)
    tint = {k: tuple(float(x) for x in AC.lin(c)) for k, c in AC.TINT.items()}     # the game reads the slots as sRGB
    mat = P._pbr_material(rig, asset, name, tint)
    mat.use_backface_culling = True
    if hasattr(mat, "use_backface_culling_shadow"):
        mat.use_backface_culling_shadow = False
    for o in lv.values():
        P._assign(o, mat)
        o.hide_render = True
    snow, dark = snow_mat(), flat_mat("Person", (0.05, 0.12, 0.30))
    for v in want:
        if v not in VIEWS:
            continue
        deg, target, d, dist, fov, res, level = VIEWS[v]
        if level not in lv:
            continue
        o = lv[level]
        o.hide_render = False
        extra = []
        if deg is not None:
            extra.append(slope_plane(deg, snow))
            extra += person(*((6.6, 1.2) if v == "side" else (3.2, 2.3)), deg, dark) if v != "mouth" else []
        if v == "wire":
            P._assign(o, flat_mat("White", (0.75, 0.77, 0.80), 0.9))
            w = o.copy()
            w.data = o.data.copy()
            bpy.context.collection.objects.link(w)
            m = w.modifiers.new("W", "WIREFRAME")
            m.thickness, m.use_replace, m.use_boundary = 0.010, True, True
            P._assign(w, flat_mat("Line", (0.01, 0.01, 0.012), 1.0))
            extra.append(w)
        cam.data.lens = 12.0 / math.tan(math.radians(fov) / 2)
        P._aim(cam, target, d, dist)
        if v == "mouth":
            cam.location.z = max(cam.location.z, AC.ground_z(cam.location.x, deg) + 0.5)
            cam.rotation_euler = (V(target) - cam.location).to_track_quat("-Z", "Y").to_euler()
        rig.scene.render.resolution_x, rig.scene.render.resolution_y = res
        P._render(rig, os.path.join(out, f"{v}.png"))
        if v == "wire":
            P._assign(o, mat)
        for e in extra:
            bpy.data.objects.remove(e, do_unlink=True)
        o.hide_render = True
        print(f"[stage] {v}")
    rows = {}
    if "skier" in want or views == "all":                 # eye height 1.7 m on the slope below, 14 m in plan from the mouth
        o = lv[0]
        o.hide_render = False
        g = slope_plane(35, snow)
        ps = person(8.6, -1.9, 35, dark)
        x, y = 16.0, 2.6
        cam.location = (x, y, AC.ground_z(x, 35) + 1.7)
        cam.rotation_euler = (V((3.0, -0.8, 2.4)) - cam.location).to_track_quat("-Z", "Y").to_euler()
        cam.data.lens = 12.0 / math.tan(math.radians(32) / 2)
        rig.scene.render.resolution_x, rig.scene.render.resolution_y = BIG
        P._render(rig, os.path.join(out, "skier.png"))
        for e in [g] + ps:
            bpy.data.objects.remove(e, do_unlink=True)
        o.hide_render = True
    if "far" in want or views == "all":                   # the city camera at 150 and 300 m, 1080 lines, cut around the asset
        for level, dist in ((0, 150), (1, 300), (2, 300)):
            if level not in lv:
                continue
            o = lv[level]
            o.hide_render = False
            g = slope_plane(35, snow)
            ps = person(3.2, 2.3, 35, dark)
            cam.data.lens = 12.0 / math.tan(math.radians(45) / 2)
            P._aim(cam, (1.5, -0.5, 2.8), (1.0, 0.85, 0.85), dist)
            rig.scene.render.resolution_x, rig.scene.render.resolution_y = 1920, 1080
            f = os.path.join(out, f"far{dist}_lod{level}.png")
            P._render(rig, f)
            im = P._load_rgba(f)
            half = (110, 75) if dist == 150 else (55, 38)
            cy, cx = im.shape[0] // 2, im.shape[1] // 2
            cut = im[cy - half[1]:cy + half[1], cx - half[0]:cx + half[0]]
            k = 6 if dist == 150 else 12
            P._write_rgba(f, np.repeat(np.repeat(cut, k, 0), k, 1))
            for e in [g] + ps:
                bpy.data.objects.remove(e, do_unlink=True)
            o.hide_render = True
    if "fault" in want:
        fm = fault_material()
        for level, o in lv.items():
            P._assign(o, fm)
            o.hide_render = False
            n = 0
            mz, md = AC.muzzle()
            cams = [((1.8, -1.0, 3.0), (math.cos(k * math.pi / 4), math.sin(k * math.pi / 4), e), 16) for e in (0.15, 0.9, -0.35)
                    for k in range(8)]
            cams += [(mz, md + V(q), 2.2) for q in ((0, 0, 0), (0.5, 0, 0), (0, 0.4, 0), (0, -0.4, 0), (0.9, 0.2, 0.2))]
            for i, (target, d, dist) in enumerate(cams):
                cam.data.lens = 12.0 / math.tan(math.radians(40) / 2)
                P._aim(cam, target, d, dist)
                rig.scene.render.resolution_x, rig.scene.render.resolution_y = 700, 700
                f = os.path.join(out, f"_fault{level}_{i:02d}.png")
                P._render(rig, f, transparent=True, view_transform="Raw")
                im = P._load_rgba(f)
                bad = (im[..., 0] > 0.6) & (im[..., 1] < 0.2) & (im[..., 2] > 0.6) & (im[..., 3] > 0.5)
                rows[f"lod{level}_{i:02d}"] = int(bad.sum())
                n += int(bad.sum())
                if bad.sum() < 12:
                    os.remove(f)
            print(f"[stage] fault LOD{level}: {n} px from behind in {len(cams)} views (17 to 24 look from under the ground)",
                  [q for q in rows.values()][-len(cams):])
            o.hide_render = True
        with open(os.path.join(out, "fault.json"), "w", encoding="utf-8") as fh:
            json.dump(rows, fh, indent=1)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--asset", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--views", default="all")
    a = ap.parse_args(argv)
    AC.SP.clear_scene()
    render_all(a.asset, a.out, a.views)


if __name__ == "__main__":
    main()
