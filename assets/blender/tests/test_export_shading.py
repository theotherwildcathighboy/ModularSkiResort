"""
test_export_shading.py - the FBX export keeps the corner normals, and the validator catches a file that lost them.

    blender --background --factory-startup --python tests\\test_export_shading.py

A beveled 16-side cylinder and a plate with an L-shaped face (n-gons, quads) go through export_fbx in both modes:
(1) The fixed export has the scene's share of wrongly shaded area (drift limit of the validator).
(2) The old export does not. If it does, Blender repaired its exporter: EXPORT_KEEP_NORMALS can go.
(3) Both files hold the same triangles (position and UV), so a new export of an old model changes only its shading.
(4) check_shading: no error on the fixed file, an error on the old one, a warning on the old one when no scene value is known.
(5) The manifest carries the scene value.
(6) A beveled part in a join (it has custom normals) does not cost the other parts their sharp edges.
"""
import json
import math
import os
import sys
import tempfile

import bmesh
import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import cs2_asset as A       # noqa: E402
import cs2_kit as K         # noqa: E402
import cs2_sheaves as S     # noqa: E402
import cs2_validate as V    # noqa: E402


def make(name):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=16, radius1=1.0, radius2=1.0, depth=0.6)
    pts = [(2, 0, 0), (4, 0, 0), (4, 1, 0), (3, 1, 0), (3, 2, 0), (2, 2, 0)]
    f = bm.faces.new([bm.verts.new(p) for p in pts])
    r = bmesh.ops.extrude_face_region(bm, geom=[f])
    bmesh.ops.translate(bm, vec=(0, 0, 0.3), verts=[v for v in r["geom"] if isinstance(v, bmesh.types.BMVert)])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    sharp = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle() > math.radians(40)]
    bmesh.ops.bevel(bm, geom=sharp, offset=0.03, segments=1, affect="EDGES", profile=0.5)
    uv = bm.loops.layers.uv.new("UVMap")
    for face in bm.faces:
        for lp in face.loops:
            c = lp.vert.co
            lp[uv].uv = (c.x * 0.11 + c.z * 0.013, c.y * 0.12 + c.z * 0.017)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    me.shade_smooth()
    mod = o.modifiers.new("w", "WEIGHTED_NORMAL")
    mod.keep_sharp = True
    with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o]):
        bpy.ops.object.modifier_apply(modifier="w")
    return o


def triangles(path):
    objs = V.import_fbx_temp(path)
    me = [o for o in objs if o.type == "MESH"][0].data
    uv = me.uv_layers[0].data
    out = sorted(tuple(sorted(tuple(round(c, 3) for c in me.vertices[me.loops[i].vertex_index].co)
                              + tuple(round(c, 4) for c in uv[i].uv) for i in p.loop_indices)) for p in me.polygons)
    share = A.wrong_shading_share(me)
    V.remove_objects(objs)
    return out, share


def check(path, folder):
    rep = V._Report("t")
    objs = V.import_fbx_temp(path)
    V.check_shading([o for o in objs if o.type == "MESH"][0].data, os.path.basename(path), folder, rep)
    V.remove_objects(objs)
    return [f[0] for f in rep]


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    o = make("ShadeProbe")
    scene = A.wrong_shading_share(o.data)
    with tempfile.TemporaryDirectory() as d:
        new, old = os.path.join(d, "ShadeProbe.fbx"), os.path.join(d, "ShadeProbe_old.fbx")
        assert A.EXPORT_KEEP_NORMALS, "the fix must be the default"
        A.export_fbx(o, new)
        A.EXPORT_KEEP_NORMALS = False
        try:
            A.export_fbx(o, old)
        finally:
            A.EXPORT_KEEP_NORMALS = True
        tn, sn = triangles(new)
        to, so = triangles(old)
        print(f"[shade] scene {scene:.3f}, fixed file {sn:.3f}, old file {so:.3f}, {len(tn)} / {len(to)} triangles")
        assert abs(sn - scene) <= V.SHADE_DRIFT_MAX, (sn, scene)
        assert so > scene + 0.2, "the exporter's own triangulation keeps the normals now: EXPORT_KEEP_NORMALS can go"
        assert tn == to, "the two modes must write the same triangles"
        assert check(new, d) == ["INFO"]
        assert check(old, d) == ["ERROR"]
        man = V.write_manifest(d, "ShadeProbe", {})
        with open(man, encoding="utf-8") as fh:
            assert abs(json.load(fh)["shading"]["ShadeProbe.fbx"] - scene) < 0.001
        A.EXPORT_SHADING.clear()
        assert check(new, d) == ["INFO"], "the manifest value must be used"
        os.remove(man)
        assert check(old, d) == ["WARN"]
    shares = {}
    for clear in (True, False):
        A.CLEAR_OLD_NORMALS = clear
        bpy.ops.object.select_all(action="SELECT")
        bpy.ops.object.delete()
        beam = K.add_box("beam", (2.0, 0.3, 0.3), (0.0, 0.0, 2.0))
        S.bevel_parts([(beam, "paint")], {"beam": 2}, width=0.02)
        K.add_box("box", (0.24, 0.16, 0.34), (0.0, 0.0, 0.0), drop=("-Y",))
        bpy.ops.object.select_all(action="SELECT")
        bpy.context.view_layer.objects.active = beam
        bpy.ops.object.join()
        A.shade_by_angle(beam, 66.0)
        shares[clear] = A.wrong_shading_share(beam.data)
    A.CLEAR_OLD_NORMALS = True
    print(f"[shade] join with old normals: {shares[True]:.3f} cleared, {shares[False]:.3f} kept")
    assert shares[True] < shares[False] - 0.05, shares
    print("PASS test_export_shading")


try:
    main()
except BaseException:
    import traceback
    traceback.print_exc()
    sys.exit(1)
