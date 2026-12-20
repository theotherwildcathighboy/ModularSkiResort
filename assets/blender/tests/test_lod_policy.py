"""
test_lod_policy.py - the LOD policy table (tools/lod-policy.json) in the build library and the validator.

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_lod_policy.py

LP1  lod_policy_levels: the bands (none under 300 tris, LOD1 from 300, LOD1 + LOD2 from 400).
LP2  finish_with_lods on a 960-tri sphere: LOD1 + LOD2 at the build ratios, inside the gate; build=False builds nothing;
     a mesh under the band builds nothing; `existing` covering the band builds nothing.
LP3  lod_by_parts on a kit of boxes: the largest parts stay whole, the smallest go first, at or under the target. With a kit
     that gives one small box a color, that box is kept first.
LP4  lod_chain_gate: LOD1 over half, LOD2 over 0.32 x LOD0, LOD2 over 500 and a level above the one before are named.
LP5  write_settings: a shared_from sharer with LODs still raises by default; sharer_lods=True points every LOD key at the
     owner's LOD0 map; the default output (no LODs, no sharer_lods) is unchanged.
LP7  finish_with_lods(keep_whole=...): the named part keeps every triangle on every level, the rest decimates.
LP8  lod_by_parts on single-sided sheets (r251): 4 sheets face the front, 4 the back; a half-budget level keeps 2 of each,
     and lod_view_gate passes it. A level with only the front sheets is named by lod_view_gate (the rack fault).
LP6  cs2_validate: a 960-tri prop folder without a chain is an ERROR "lod-policy"; with lod_waiver an INFO; with its chain
     clean; a LOD2 over lod2_ratio_max x LOD0 is an ERROR "budget".

Prints one PASS line and exits 0; any failure prints FAIL and exits 1.
"""

import json
import os
import shutil
import sys
import tempfile
import traceback

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import cs2_asset      # noqa: E402
import cs2_validate   # noqa: E402

NAME = "SkiLodPolicyTestA"
CHECKS = 0


def check(cond, msg):
    global CHECKS
    CHECKS += 1
    if not cond:
        raise AssertionError(msg)


def clear_scene():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for me in list(bpy.data.meshes):
        if me.users == 0:
            bpy.data.meshes.remove(me)


def sphere(name, segs=32, rings=16):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segs, ring_count=rings, radius=0.5, location=(0, 0, 0.5))
    o = bpy.context.active_object
    o.name = name
    o.data.name = name
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.quads_convert_to_tris()
    bpy.ops.object.mode_set(mode="OBJECT")
    cs2_asset.shade_by_angle(o, 66.0, weighted=False)
    return o


def lp1():
    check(cs2_asset.lod_policy_levels(0) == (), "LP1 0 tris")
    check(cs2_asset.lod_policy_levels(299) == (), "LP1 299 tris")
    check(cs2_asset.lod_policy_levels(300) == (1,), "LP1 300 tris")
    check(cs2_asset.lod_policy_levels(399) == (1,), "LP1 399 tris")
    check(cs2_asset.lod_policy_levels(400) == (1, 2), "LP1 400 tris")
    check(cs2_asset.lod_policy_levels(30000) == (1, 2), "LP1 30000 tris")
    print("[test] LP1 bands")


def lp2():
    clear_scene()
    o = sphere(NAME)
    t0 = cs2_asset.tri_count(o)
    check(t0 == 960, f"LP2 sphere {t0} tris, want 960")
    check(cs2_asset.finish_with_lods(o, NAME, build=False) == [], "LP2 build=False built a chain")
    check(cs2_asset.finish_with_lods(o, NAME, existing=2) == [], "LP2 existing=2 built a chain")
    lods = cs2_asset.finish_with_lods(o, NAME)
    tris = [cs2_asset.tri_count(lo) for lo in lods]
    check(len(lods) == 2, f"LP2 {len(lods)} levels")
    check(tris[0] <= 0.50 * t0 and tris[1] <= 0.32 * t0 and tris[1] < tris[0], f"LP2 chain {tris} breaks the gate")
    check(abs(tris[0] - 0.45 * t0) <= 0.25 * 0.45 * t0, f"LP2 LOD1 {tris[0]} far from 45 %")
    check([lo.name for lo in lods] == [f"{NAME}_LOD1", f"{NAME}_LOD2"], f"LP2 names {[lo.name for lo in lods]}")
    small = sphere("SkiLodPolicySmallA", segs=12, rings=6)
    check(cs2_asset.finish_with_lods(small, "SkiLodPolicySmallA") == [], "LP2 a 132-tri mesh built a chain")
    print(f"[test] LP2 finish_with_lods: {t0} -> {tris}")


def lp3():
    clear_scene()
    parts = []
    for i, s in enumerate((2.0, 1.0, 0.5, 0.25, 0.12, 0.06)):
        bpy.ops.mesh.primitive_cube_add(size=s, location=(3.0 * i, 0, s / 2))
        p = bpy.context.active_object
        p.name = f"kit{i}"
        parts.append(p)
    tags = []
    for i, p in enumerate(parts):
        bpy.ops.object.select_all(action="DESELECT")
        p.select_set(True)
        bpy.context.view_layer.objects.active = p
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        tags.append((p, f"kit{i}"))
    table = cs2_asset.tag_parts(tags)
    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = obj.data.name = "SkiLodPolicyKitA"
    cs2_asset.store_part_table(obj, table)
    lods = cs2_asset.lod_by_parts(obj, "SkiLodPolicyKitA", [36, 12])
    t = [cs2_asset.tri_count(lo) for lo in lods]
    check(t == [36, 12], f"LP3 tris {t}, want [36, 12] (12 per box)")
    big = max(lods[1].data.vertices, key=lambda v: v.co.z).co.z
    check(abs(big - 2.0) < 1e-4, f"LP3 LOD2 lost the largest box (top {big})")
    for lo in lods:
        bpy.data.objects.remove(lo, do_unlink=True)

    class Kit:
        def unit(self, name):
            return name

        def color(self, name):
            return "R" if name == "kit4" else None

    lods = cs2_asset.lod_by_parts(obj, "SkiLodPolicyKitA", [36, 12], kit=Kit())
    t2 = [cs2_asset.tri_count(lo) for lo in lods]
    top = max(lods[1].data.vertices, key=lambda v: v.co.z).co.z
    check(t2 == [36, 12] and abs(top - 0.12) < 1e-4, f"LP3 kit: tris {t2}, LOD2 top {top} (want the colored 0.12 box)")
    print(f"[test] LP3 lod_by_parts: 72 -> {t}, kit {t2}")


def lp7():
    clear_scene()
    body = sphere("lp7body")
    bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.02, depth=2.0, location=(0.8, 0, 1.0))
    pole = bpy.context.active_object
    pole.name = "Lance"
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    table = cs2_asset.tag_parts([(body, "Body"), (pole, "Lance")])
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    pole.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = o.data.name = "SkiLodPolicyLanceA"
    cs2_asset.store_part_table(o, table)
    pole_t = cs2_asset._tris_of(o, table, lambda n: n == "Lance")
    lods = cs2_asset.finish_with_lods(o, "SkiLodPolicyLanceA", keep_whole=("Lance",))
    kept = [cs2_asset._tris_of(lo, table, lambda n: n == "Lance") for lo in lods]
    tris = [cs2_asset.tri_count(o)] + [cs2_asset.tri_count(lo) for lo in lods]
    check(pole_t > 0 and len(lods) == 2 and kept == [pole_t, pole_t], f"LP7 pole tris {kept}, want {pole_t} on both levels")
    check(cs2_asset.lod_chain_gate(tris) == [], f"LP7 chain {tris} breaks the gate")
    print(f"[test] LP7 keep_whole: {tris}, pole {pole_t} on every level")


def lp8():
    clear_scene()
    tags = []
    for i in range(8):
        y, sgn = (-0.05, -1.0) if i < 4 else (0.05, 1.0)
        x = 0.5 * (i % 4)
        vs = [(x, y, 0.0), (x + 0.4, y, 0.0), (x + 0.4, y, 1.5), (x, y, 1.5)]
        face = (0, 1, 2, 3) if sgn < 0 else (3, 2, 1, 0)      # -y normal for the front sheets, +y for the back ones
        me = bpy.data.meshes.new(f"lp8s{i}")
        me.from_pydata(vs, [], [face])
        o = bpy.data.objects.new(f"lp8s{i}", me)
        bpy.context.scene.collection.objects.link(o)
        tags.append((o, f"sheet{i}"))
    table = cs2_asset.tag_parts(tags)
    bpy.ops.object.select_all(action="DESELECT")
    for o, _n in tags:
        o.select_set(True)
    bpy.context.view_layer.objects.active = tags[0][0]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = obj.data.name = "SkiLodPolicySheetA"
    cs2_asset.store_part_table(obj, table)
    faces = cs2_asset._unit_facing(obj, None)
    check(sorted(faces.values()) == ["+y"] * 4 + ["-y"] * 4, f"LP8 facings {faces}")
    lods = cs2_asset.lod_by_parts(obj, "SkiLodPolicySheetA", [8])
    ys = [p.normal.y for p in lods[0].data.polygons]
    front = sum(1 for p in lods[0].data.polygons if p.normal.y < 0)
    check(cs2_asset.tri_count(lods[0]) == 8 and front == 2, f"LP8 kept {len(ys)} faces, {front} front (want 2 of 4)")
    check(cs2_asset.lod_view_gate(obj, lods) == [], f"LP8 balanced level flagged: {cs2_asset.lod_view_gate(obj, lods)}")
    one = obj.copy()
    one.data = obj.data.copy()
    bpy.context.scene.collection.objects.link(one)
    cs2_asset._keep_tagged_ids(one, {1, 2, 3, 4}, keep=True)     # the front sheets only (part ids 1-4)
    bad = cs2_asset.lod_view_gate(obj, [one])
    check(len(bad) >= 1 and "one side lost" in bad[0], f"LP8 a front-only level was not named: {bad}")
    print(f"[test] LP8 one-sided sheets: kept {front} front + {len(ys) - front} back; front-only named: {bad[0]}")


def lp4():
    check(cs2_asset.lod_chain_gate([1000, 450, 200]) == [], "LP4 a good chain was flagged")
    check(any("LOD1" in b for b in cs2_asset.lod_chain_gate([1000, 510, 200])), "LP4 LOD1 over half not named")
    check(any("0.32" in b for b in cs2_asset.lod_chain_gate([1000, 450, 330])), "LP4 LOD2 ratio not named")
    check(any("500" in b for b in cs2_asset.lod_chain_gate([4000, 1500, 600])), "LP4 LOD2 over 500 not named")
    check(any("LOD2 300 > LOD1 200" in b for b in cs2_asset.lod_chain_gate([1000, 200, 300])), "LP4 a rising level")
    print("[test] LP4 lod_chain_gate")


def lp5(tmp):
    d = os.path.join(tmp, "sharer")
    os.makedirs(d)
    try:
        cs2_asset.write_settings(d, "SkiLodSharerA", supplied_lods=(1,), shared_from="../SkiOwnA/SkiOwnA")
        check(False, "LP5 a sharer with LODs did not raise")
    except ValueError:
        pass
    p = cs2_asset.write_settings(d, "SkiLodSharerA", supplied_lods=(1, 2), shared_from="../SkiOwnA/SkiOwnA",
                                 sharer_lods=True)
    s = json.load(open(p, encoding="utf-8"))
    sa = s["sharedAssets"]
    for k in (1, 2):
        for m in cs2_asset.SHARED_MAPS:
            check(sa[f"SkiLodSharerA_LOD{k}_{m}.png"] == f"../SkiOwnA/SkiOwnA_{m}.png", f"LP5 LOD{k} {m}: {sa}")
        check(s[f"LOD{k}"] == {"mode": "Skip"}, f"LP5 LOD{k} not Skip")
    p = cs2_asset.write_settings(d, "SkiLodSharerA")
    check(json.load(open(p, encoding="utf-8")) == {}, "LP5 the default output changed")
    print("[test] LP5 write_settings sharer_lods")


def lp6(tmp):
    clear_scene()
    root = os.path.join(tmp, NAME)
    os.makedirs(root)
    o = sphere(NAME)
    cs2_asset.export_fbx(o, os.path.join(root, f"{NAME}.fbx"))
    cs2_asset.make_texture_set(root, NAME, size=512)
    cs2_asset.write_settings(root, NAME)
    spec = {"kind": "prop", "expected_lods": (0,)}
    try:
        cs2_validate.validate_asset_folder(root, NAME, spec)
        check(False, "LP6 a 960-tri prop without a chain validated")
    except cs2_validate.AssetValidationError as e:
        check(any(c == "lod-policy" for l, c, _m in e.findings if l == "ERROR"), f"LP6 codes {e.findings}")
    f = cs2_validate.validate_asset_folder(root, NAME, dict(spec, lod_waiver="test: a hero prop seen only close"))
    check(any(c == "lod-policy" and l == "INFO" for l, c, _m in f), "LP6 the waiver gave no INFO")
    lods = cs2_asset.finish_with_lods(o, NAME)
    for k, lo in enumerate(lods, start=1):
        cs2_asset.export_fbx(lo, os.path.join(root, f"{NAME}_LOD{k}.fbx"))
    cs2_asset.write_settings(root, NAME, supplied_lods=(1, 2))
    f = cs2_validate.validate_asset_folder(root, NAME, {"kind": "prop"})
    check(not [c for l, c, _m in f if l == "ERROR"], f"LP6 the folder with its chain errors: {f}")
    # a LOD2 over 0.32 x LOD0: the LOD1 file as LOD2
    shutil.copyfile(os.path.join(root, f"{NAME}_LOD1.fbx"), os.path.join(root, f"{NAME}_LOD2.fbx"))
    try:
        cs2_validate.validate_asset_folder(root, NAME, {"kind": "prop"})
        check(False, "LP6 a LOD2 at 45 % validated")
    except cs2_validate.AssetValidationError as e:
        check(any(c == "budget" for l, c, _m in e.findings if l == "ERROR"), f"LP6 LOD2 ratio codes {e.findings}")
    print("[test] LP6 validator lod-policy / lod_waiver / LOD2 ratio")


def run():
    tmp = tempfile.mkdtemp(prefix="cs2_lod_policy_test_")
    try:
        lp1()
        lp2()
        lp3()
        lp4()
        lp5(tmp)
        lp6(tmp)
        lp7()
        lp8()
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print(f"PASS test_lod_policy: {CHECKS} checks")


if __name__ == "__main__":
    try:
        run()
    except Exception:
        traceback.print_exc()
        print("FAIL test_lod_policy")
        sys.exit(1)
