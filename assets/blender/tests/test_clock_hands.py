"""
Clock hands that follow the game clock (clock_hands.py). A synthetic clock tower block with two dials (+X and -Y faces, the
lodge's capsule hands and the tram's tapered hands) goes through the shipping path (hand_geometry -> tag -> join -> export_level) and
must meet these conditions:

  CK1  The rule: hand_angles at 03:00 / 10:10 / 16:45 / midnight, and engine_angles (timeOfDay x 2 / 24 turns) = hand_angles at every
       minute of the day.
  CK2  The rig: infer_rig finds one ClockHour<k> + ClockMinute<k> per dial, the head at the dial center (1 mm), the axis on the
       outward dial normal. A hand that does not point up, or a dial whose hands disagree on the pivot, refuses.
  CK3  Export (bones): the FBX re-imports (rig_probe.roundtrip) with Root (identity rest) + the four hand bones, each head at the dial
       center in the raw file frame (cm, raw = (x, z, -y) x 100), each bone's +Y on the raw outward normal (the bone points out of
       the dial, so a positive TimeRotation speed is clockwise from the front), no unweighted and no multi-bone vertex, every
       hand vertex on its own bone and the wall on Root.
  CK4  Pose: pose_mesh at 03:00 sends the hour hand tip to the viewer's right (3 o'clock), at 16:45 the minute hand tip to the
       viewer's left (9 o'clock) and the hour hand between 4 and 5, on both dials.
  CK5  Off is off: in "paint" mode hand_geometry is never called by the generators, export_level writes a plain FBX (no armature),
       mark_settings and manifest_block return None; set_mode refuses an unknown mode.
  CK6  The painters: cs2_bldg.paint_clock and tram_station.paint_clock_dial draw the 10:10 hands in "paint" mode and none in
       "bones" mode; every other pixel is the same.
  CK7  settings.json: mark_settings adds "useProceduralAnimation": true in "bones" mode and keeps the other keys.
  CK8  parked (around the atlas bake): the hands step PARK_M out along their normals (no AO ghost of the rest pose on the dial)
       and return bit for bit; the wall does not move; paint mode moves nothing.

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_clock_hands.py
"""
import json
import math
import os
import sys
import tempfile

import bmesh
import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import clock_hands as CH  # noqa: E402
import cs2_asset  # noqa: E402

FAILS = []


def check(ok, tag, msg):
    print(f"{'PASS' if ok else 'FAIL'} {tag}: {msg}")
    if not ok:
        FAILS.append(tag)


def clear():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        bpy.data.meshes.remove(m)
    for a in list(bpy.data.armatures):
        bpy.data.armatures.remove(a)


def mk(name, faces):
    """faces = [[(x, y, z), ...], ...] -> one object (verts not shared between faces of different calls)."""
    bm = bmesh.new()
    for f in faces:
        bm.faces.new([bm.verts.new(p) for p in f])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    return o


DIALS = (   # (name, k, center on the face, outward normal, style)
    ("ct", 0, (2.08, 0.0, 20.3), (1.0, 0.0, 0.0), CH.style_lodge(2.9)),
    ("ctdial", 1, (0.0, -2.02, 20.5), (0.0, -1.0, 0.0), CH.style_tram()),
)


def build():
    """A 4 x 4 x 4 m block (the wall, Root) with two dials' hands, joined and tagged as the generators do. Returns (obj, table)."""
    clear()
    parts = []
    c = [(-2, -2, 18), (2, -2, 18), (2, 2, 18), (-2, 2, 18), (-2, -2, 22), (2, -2, 22), (2, 2, 22), (-2, 2, 22)]
    box = [[c[0], c[3], c[2], c[1]], [c[4], c[5], c[6], c[7]], [c[0], c[1], c[5], c[4]], [c[1], c[2], c[6], c[5]],
           [c[2], c[3], c[7], c[6]], [c[3], c[0], c[4], c[7]]]
    parts.append((mk("wall_ct", box), None))
    for name, k, ctr, n, style in DIALS:
        for part, pts, nrm, _b in CH.hand_geometry(name, k, ctr, n, style):
            o = mk(part, [pts])
            o.data.update()
            if np.dot(np.array(o.data.polygons[0].normal), np.array(nrm)) < 0:
                o.data.flip_normals()
            parts.append((o, None))
    table = cs2_asset.tag_parts(parts)
    bpy.ops.object.select_all(action="DESELECT")
    for o, _q in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = parts[0][0]
    bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = "ClockProbe"
    cs2_asset.store_part_table(obj, table)
    return obj, table


def ck1():
    for (h, m), want in (((3, 0), (90.0, 0.0)), ((10, 10), (305.0, 60.0)), ((16, 45), (142.5, 270.0)), ((0, 0), (0.0, 0.0)),
                         ((12, 0), (0.0, 0.0))):
        got = CH.hand_angles(h, m)
        check(abs(got[0] - want[0]) < 1e-9 and abs(got[1] - want[1]) < 1e-9, "CK1", f"{h:02d}:{m:02d} -> {got} (want {want})")
    bad = 0
    for t in range(1440):
        r, e = CH.hand_angles(t // 60, t % 60), CH.engine_angles(t / 1440.0)
        bad += any(min(abs(a - b) % 360.0, 360.0 - abs(a - b) % 360.0) > 1e-6 for a, b in zip(r, e))
    check(bad == 0, "CK1b", f"engine (2 / 24 turns a day) = rule at every minute ({bad} off)")


def ck2(obj, table):
    rig = CH.infer_rig(obj, table)
    names = sorted(r[0] for r in rig)
    check(names == ["ClockHour0", "ClockHour1", "ClockMinute0", "ClockMinute1"], "CK2", f"bones {names}")
    for bone, part, head, axis in rig:
        k = int(bone[-1])
        _n, _k, ctr, n, _s = DIALS[k]
        lift = CH.LIFT["h"]
        want = np.array(ctr) + np.array(n) * lift
        check(np.abs(np.array(head) - want).max() < 0.001 and np.abs(np.array(axis) - np.array(n)).max() < 1e-4, "CK2b",
              f"{bone} ({part}): head {np.round(head, 4).tolist()} (want {np.round(want, 4).tolist()}), axis {np.round(axis, 4).tolist()}")
    # negatives: a hand turned to 3 o'clock, and a minute hand slid 5 mm sideways
    co = np.array([v.co[:] for v in obj.data.vertices])
    isl = CH.hand_islands(obj, table)
    vi = isl["clockhand_ct0h"][0]
    turned = co.copy()
    turned[vi] = CH.rotate_about(co[vi], np.array(DIALS[0][2]), DIALS[0][3], 90.0)
    obj.data.vertices.foreach_set("co", turned.reshape(-1).astype(np.float32))
    try:
        CH.infer_rig(obj, table)
        check(False, "CK2c", "a hand at 3 o'clock is refused")
    except RuntimeError as e:
        check("does not point up" in str(e), "CK2c", f"a hand at 3 o'clock is refused ({e})")
    slid = co.copy()
    vm = isl["clockhand_ct0m"][0]
    slid[vm] = slid[vm] + np.array([0.0, 0.005, 0.0])
    obj.data.vertices.foreach_set("co", slid.reshape(-1).astype(np.float32))
    try:
        CH.infer_rig(obj, table)
        check(False, "CK2d", "pivots 5 mm apart are refused")
    except RuntimeError as e:
        check("pivots differ" in str(e), "CK2d", f"pivots 5 mm apart are refused ({e})")
    obj.data.vertices.foreach_set("co", co.reshape(-1).astype(np.float32))
    obj.data.update()


def ck3(obj, tmp):
    import rig_probe
    from mathutils import Quaternion, Vector
    path = os.path.join(tmp, "ClockProbe.fbx")
    CH.export_level(obj, path)
    rig = CH._RIG["rig"]
    clear()
    rep, _arm, _me = rig_probe.roundtrip(path)
    bones = {b["name"]: b for b in rep["bones"]}
    check(sorted(bones) == sorted(["Root"] + [r[0] for r in rig]), "CK3", f"bones in the file {sorted(bones)}")
    root = bones.get("Root")
    check(root is not None and root["parent"] is None and np.abs(np.array(root["local_rot_xyzw"]) - [0, 0, 0, 1]).max() < 1e-4,
          "CK3b", f"Root identity rest ({root and root['local_rot_xyzw']})")
    for bone, _part, head, axis in rig:
        b = bones.get(bone)
        if b is None:
            check(False, "CK3c", f"{bone} missing")
            continue
        want = np.array([head[0], head[2], -head[1]]) * 100.0
        q = b["world_rot_xyzw"]
        y = Quaternion((q[3], q[0], q[1], q[2])) @ Vector((0.0, 1.0, 0.0))
        wy = np.array([axis[0], axis[2], -axis[1]])
        check(b["parent"] == "Root" and np.abs(np.array(b["head_world"]) - want).max() < 0.1 and
              np.abs(np.array(y[:]) - wy).max() < 1e-3, "CK3c",
              f"{bone}: head {b['head_world']} cm (want {np.round(want, 2).tolist()}), +Y {np.round(np.array(y[:]), 4).tolist()} "
              f"(want the outward normal {wy.tolist()}), parent {b['parent']}")
    m = rep["mesh"]
    check(m["unweighted_verts"] == 0 and m["multi_bone_verts"] == 0, "CK3d",
          f"{m['unweighted_verts']} unweighted, {m['multi_bone_verts']} multi-bone vertices")
    g = m["groups"]
    hands = {k: v["verts"] for k, v in g.items() if k != "Root"}
    check(g.get("Root", {}).get("verts") == 24 and all(v > 0 for v in hands.values()) and len(hands) == 4, "CK3e",
          f"Root {g.get('Root', {}).get('verts')} verts (the wall: 6 faces x 4), hands {hands}")


def tip(P, pivot):
    """The hand's direction: its outline is symmetric about its center line, so the vertex mean lies on it."""
    return P.mean(axis=0) - pivot


def ck4():
    obj, table = build()
    rig = CH.infer_rig(obj, table)
    isl = CH.hand_islands(obj, table)
    groups = {bone: (isl[part][0], np.array(head), np.array(axis)) for bone, part, head, axis in rig}
    base = np.array([v.co[:] for v in obj.data.vertices])
    for (h, mi), want in (((3, 0), {"ClockHour": "right"}), ((16, 45), {"ClockMinute": "left", "ClockHour": "4-5"})):
        obj.data.vertices.foreach_set("co", base.reshape(-1).astype(np.float32))
        CH.pose_mesh(obj, groups, h, mi)
        co = np.array([v.co[:] for v in obj.data.vertices])
        for bone, (vi, head, n) in groups.items():
            stem = bone.rstrip("0123456789")
            if stem not in want:
                continue
            right = np.cross([0.0, 0.0, 1.0], n)
            t = tip(co[vi], head)
            u, v = float(t @ right), float(t[2])
            ang = math.degrees(math.atan2(u, v)) % 360.0        # clockwise from 12 as the viewer sees it
            exp = {"right": 90.0, "left": 270.0, "4-5": 142.5}[want[stem]]
            check(abs(ang - exp) < 0.5, "CK4", f"{h:02d}:{mi:02d} {bone}: tip at {ang:.1f} deg clockwise from 12 (want {exp})")


def ck5(tmp):
    CH.set_mode("paint")
    obj, _table = build()
    path = os.path.join(tmp, "Plain.fbx")
    CH.export_level(obj, path)
    clear()
    before = set(bpy.data.objects.keys())
    bpy.ops.wm.fbx_import(filepath=path)
    new = [bpy.data.objects[n] for n in bpy.data.objects.keys() if n not in before]
    check(not any(o.type == "ARMATURE" for o in new) and CH.mark_settings(tmp) is None and CH.manifest_block() is None,
          "CK5", f"paint mode: plain FBX ({sorted(o.type for o in new)}), no settings mark, no manifest block")
    try:
        CH.set_mode("spin")
        check(False, "CK5b", "an unknown mode is refused")
    except ValueError:
        check(True, "CK5b", "an unknown mode is refused")


def ck6():
    import cs2_bldg as K
    import tram_station as TS
    out = {}
    for mode in ("paint", "bones"):
        CH.set_mode(mode)
        b1 = np.zeros((96, 96, 4), np.float32)
        c1 = np.zeros((96, 96, 4), np.float32)
        K.paint_clock((0, 96, 0, 96), b1, c1)
        b2 = np.zeros((256, 256, 4), np.float32)
        c2 = np.zeros((256, 256, 4), np.float32)
        TS.paint_clock_dial(None, b2, c2)
        out[mode] = (b1.copy(), b2.copy())
    CH.set_mode("bones")
    for i, (nm, px) in enumerate((("paint_clock", 96), ("paint_clock_dial", 256))):
        p, b = out["paint"][i][..., :3], out["bones"][i][..., :3]
        diff = np.abs(p - b).max(axis=2) > 1e-6
        darker = (p.mean(axis=2) < b.mean(axis=2) - 1e-6)
        # the minute hand at 10:10 points to 2 o'clock (60 deg): a sample 70 % out along it
        a = math.radians(60.0)
        if i == 0:
            L = 0.36 * 0.7
            x, y = 0.5 + L * math.sin(a), 0.5 + L * math.cos(a)
        else:
            L = 0.82 * 0.7 / 3.0
            x, y = 0.5 + L * math.sin(a), 0.5 + L * math.cos(a)
        r, c = int(y * px), int(x * px)
        check(diff.any() and bool(np.all(darker[diff])) and bool(darker[r, c]), "CK6",
              f"{nm}: {int(diff.sum())} pixels differ, all darker in paint mode, the minute hand sample at ({r}, {c}) is a hand "
              f"only in paint mode")


def ck7(tmp):
    CH.set_mode("bones")
    p = os.path.join(tmp, "settings.json")
    with open(p, "w", encoding="utf-8", newline="\n") as fh:
        json.dump({"sharedAssets": True, "LOD1": {"mode": "Skip"}}, fh, indent=2)
        fh.write("\n")
    CH.mark_settings(tmp)
    with open(p, "r", encoding="utf-8") as fh:
        s = json.load(fh)
    check(s == {"sharedAssets": True, "LOD1": {"mode": "Skip"}, "useProceduralAnimation": True}, "CK7", f"settings {s}")


def ck8():
    """parked: the hands step PARK_M out along their dial normals for the bake and come back to the exact float32 positions; the wall
    stays put; a no-op in paint mode."""
    CH.set_mode("bones")
    obj, table = build()
    me = obj.data
    before = np.empty(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get("co", before)
    isl = CH.hand_islands(obj, table)
    with CH.parked(obj):
        during = np.empty_like(before)
        me.vertices.foreach_get("co", during)
        d = (during - before).reshape(-1, 3)
        moved = {p: float(np.linalg.norm(d[vi], axis=1).mean()) for p, (vi, _n) in isl.items()}
        hv = np.concatenate([vi for vi, _n in isl.values()])
        rest = np.setdiff1d(np.arange(len(me.vertices)), hv)
        ok_moved = all(abs(v - CH.PARK_M) < 1e-3 for v in moved.values()) and float(np.abs(d[rest]).max()) == 0.0
        out0 = float(d[isl["clockhand_ct0h"][0]].mean(axis=0) @ np.array(DIALS[0][3]))
    after = np.empty_like(before)
    me.vertices.foreach_get("co", after)
    check(ok_moved and abs(out0 - CH.PARK_M) < 1e-3 and np.array_equal(before, after), "CK8",
          f"parked: hands {sorted(set(round(v, 3) for v in moved.values()))} m out (dial 0 along +n {out0:.3f}), wall still, back bit for bit")
    CH.set_mode("paint")
    with CH.parked(obj):
        same = np.empty_like(before)
        me.vertices.foreach_get("co", same)
    check(np.array_equal(before, same), "CK8b", "paint mode: parked moves nothing")


def main():
    tmp = tempfile.mkdtemp(prefix="clock_hands_")
    ck1()
    CH.set_mode("bones")
    obj, table = build()
    ck2(obj, table)
    ck3(obj, tmp)
    CH.set_mode("bones")
    ck4()
    ck5(tmp)
    ck6()
    ck7(tmp)
    ck8()
    CH.set_mode("paint")
    print(f"test_clock_hands: {len(FAILS)} failed" + (f" ({', '.join(FAILS)})" if FAILS else ""))
    if FAILS:
        raise SystemExit(1)


main()
