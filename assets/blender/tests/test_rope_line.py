"""
test_rope_line: gates for assets/blender/rope_line.py (SkiRopeLineA + SkiRopePostA) and the laying helper of rope_line_preview.py.

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_rope_line.py [-- --quick]

Exit 1 on any failure. --quick skips the two child processes (R7).

- R1: names pass validate_asset_name, hold no "Fence"; sizes and colors are the closure rope's; the caps are the safety net's.
- R2: contracts hold per mesh; two in-process builds hash identically; paint_maps is deterministic.
- R3: raw FBX extents and triangle counts as stored. Written PNGs: 8-bit RGBA 512.
- R4: settings.json exact, cs2_validate 0 errors / 0 warnings, manifests without absolute paths.
- R5: tile test: 10 tiles on uneven ground in a bend: no gap in rope or cane at any joint, rope at 1.10 m and foot 0.60 m under the
  ground at every node, and a post there that covers the cane halves. Short edges and a 75 deg corner too.
- R6 (NEG): contracts reject a torn seam, an open cane, a pole vertex outside its window, a pennant off the rope, a face over the cap,
  a pole column that varies along v. The gap check of R5 reports a gap that is made on purpose.
- R7: two fresh processes write byte-identical PNGs + settings.json and identical FBX geometry.
"""

import hashlib
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
import traceback

import bpy
import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
import cs2_asset                     # noqa: E402
import cs2_validate                  # noqa: E402
import rope_line as R                # noqa: E402
import rope_line_preview as P        # noqa: E402
import safety_fence as F             # noqa: E402
import safety_fence_b as B           # noqa: E402
import trail_signs as T              # noqa: E402

QUICK = "--quick" in sys.argv
FAILS = []
MAPS = ("BaseColor", "Normal", "MaskMap", "ControlMask")


def ok(cond, msg):
    print(f"[test_rope_line] {'ok  ' if cond else 'FAIL'} {msg}")
    if not cond:
        FAILS.append(msg)


def raises(fn, *a):
    try:
        fn(*a)
    except Exception as e:  # noqa: BLE001
        return str(e)
    return None


def mesh_hash(obj):
    me = obj.data
    h = hashlib.sha1()
    for v in me.vertices:
        h.update(("%.5f %.5f %.5f;" % tuple(v.co)).encode())
    for p in me.polygons:
        h.update((",".join(str(i) for i in p.vertices) + ";").encode())
    for lp in me.uv_layers["UVMap"].data:
        h.update(("%.6f %.6f;" % tuple(lp.uv)).encode())
    for cn in me.corner_normals:
        h.update(("%.4f %.4f %.4f;" % tuple(cn.vector)).encode())
    return h.hexdigest()


def raw_fbx(path):
    """(verts raw cm, tris, geometry hash) of an exported FBX, read as stored."""
    objs = cs2_validate.import_fbx_temp(path)
    try:
        me = [o for o in objs if o.type == "MESH"][0].data
        co = np.empty(len(me.vertices) * 3, dtype=np.float64)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        tris = sum(len(p.vertices) - 2 for p in me.polygons)
        rows = sorted(tuple(np.round(r, 3) + 0.0) for r in co)
        return co, tris, hashlib.sha1(repr((rows, tris)).encode()).hexdigest()
    finally:
        cs2_validate.remove_objects(objs)


def world(obj):
    return np.array([tuple(obj.matrix_world @ v.co) for v in obj.data.vertices])


def part_indices(obj, kinds):
    return sorted({vi for p, n in zip(obj.data.polygons, F._part_names(obj)) if n.split("_")[0] in kinds for vi in p.vertices})


def joint_gap(prev, nxt):
    """Largest distance (m) from a seam vertex of `prev` to the nearest seam vertex of `nxt` (rope ring and cane edges)."""
    worst = 0.0
    for kinds in (("rope",), ("pole", "poletop", "knot")):
        pts = []
        for o, s in ((prev, R.TILE / 2), (nxt, -R.TILE / 2)):
            idx = part_indices(o, kinds)
            z = SEAM_Z[idx]
            pts.append(world(o)[[i for i, q in zip(idx, z) if abs(q - s) < 1e-6]])
        a, b = pts
        if not len(a) or not len(b):
            return 99.0
        worst = max(worst, max(float(np.linalg.norm(b - q, axis=1).min()) for q in a))
    return worst


def fresh_scene():
    """No objects and no left-over meshes: an export needs its object names free."""
    F.clear_scene()
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)


SEAM_Z = None                        # the tile's own travel coordinate per vertex (set in test_tiles)


# --------------------------------------------------------------------------------------

def test_names():
    for n in (R.NAME, R.POST_NAME):
        ok(raises(cs2_asset.validate_asset_name, n) is None and "fence" not in n.lower(), f"R1 {n} is a valid name without 'Fence'")
    ok(raises(cs2_asset.validate_asset_name, "SkiRope_LineA") is not None, "R1 negative: underscore name raises")
    ok((R.POLE_R, R.POLE_TOP, R.POLE_SINK, R.ROPE_R, R.ROPE_Z, R.ROPE_SAG, R.PENNANT_W, R.PENNANT_H)
       == (T.BAMBOO_R, T.BAMBOO_TOP, T.BAMBOO_SINK, T.ROPE_R, T.ROPE_Z, T.ROPE_SAG, T.PENNANT["w"], T.PENNANT["h"]),
       "R1 the sizes are the closure rope's")
    ok(R.CAPS == B.CAPS, f"R1 the caps {R.CAPS} are the safety net's {B.CAPS}")
    base = R.paint_maps()["BaseColor"][0]
    c = {k: base[:, slice(*R.COLUMNS[k]), :3].mean(axis=(0, 1)) for k in ("rope", "pennant")}
    ok(np.abs(c["pennant"] - T.SIGN_ORANGE[0]).max() < 1e-4 and np.abs(c["rope"] - T.ROPE_MAT[0]).max() < 0.02,
       "R1 rope and pennants hold the closure rope's colors")


def test_inprocess():
    m1, m2 = R.paint_maps(), R.paint_maps()
    ok(all(np.array_equal(m1[k][0], m2[k][0]) for k in m1), "R2 paint_maps deterministic")
    ok(raises(R.texture_contracts, m1) is None, "R2 texture contracts hold")
    for what, build, check in (("LOD0", lambda: R.build_tile(0), lambda o: R.tile_contracts(o, 0)),
                               ("LOD1", lambda: R.build_tile(1), lambda o: R.tile_contracts(o, 1)),
                               ("post", R.build_post, R.post_contracts)):
        a, b = build(), build()
        ok(mesh_hash(a) == mesh_hash(b), f"R2 {what}: two builds hash identically")
        msg = raises(check, a)
        ok(msg is None, f"R2 {what}: contracts hold ({msg})")


def test_export(tmp):
    fresh_scene()
    R.export(tmp, args=["--out", tmp, "--export"])
    shared = {f"{R.NAME}_LOD1_{m}.png": f"{R.NAME}_{m}.png" for m in sorted(MAPS)}
    for name, fbx, ext in ((R.NAME, (("", R.TRIS[0]), ("_LOD1", R.TRIS[1])), ((-60.0, 120.0), (-200.0, 200.0))),
                           (R.POST_NAME, (("", R.POST_TRIS),), ((-60.0, 122.0), (-2.7, 2.7)))):
        d = os.path.join(tmp, name)
        for suffix, tris in fbx:
            co, n, _h = raw_fbx(os.path.join(d, f"{name}{suffix}.fbx"))
            lo, hi = co.min(axis=0), co.max(axis=0)
            fits = all(abs(lo[ax] - e[0]) <= 0.1 and abs(hi[ax] - e[1]) <= 0.1 for ax, e in zip((1, 2), ext))
            ok(fits and n == tris, f"R3 {name}{suffix}.fbx: {n} tris, y {lo[1]:.1f} .. {hi[1]:.1f}, z {lo[2]:.1f} .. {hi[2]:.1f} cm")
        ok(all(cs2_validate.read_png_header(os.path.join(d, f"{name}_{m}.png")) == (R.ATLAS, R.ATLAS, 8, 6) for m in MAPS),
           f"R3 {name}: four 8-bit RGBA maps of {R.ATLAS} px")
        f, _s = cs2_validate.validate_asset_folder_ex(d, name, R.VALIDATE_SPEC if name == R.NAME else R.VALIDATE_SPEC_POST)
        bad = [q for q in f if q[0] != "INFO"]
        ok(not bad, f"R4 {name}: validator {len(bad)} errors / warnings {bad[:2]}")
        with open(os.path.join(d, f"{name}.manifest.json"), encoding="utf-8") as fh:
            ok(not re.search(r"[A-Za-z]:[\\/]|Users[\\/]", fh.read()), f"R4 {name}: no absolute path in the manifest")
    with open(os.path.join(tmp, R.NAME, "settings.json"), encoding="utf-8") as fh:
        st = json.load(fh)
    ok(st == {"sharedAssets": shared, "LOD1": {"mode": "Skip"}, "Surface": R.SURFACE}, f"R4 settings.json exact: {st.get('Surface')}")


def check_line(tag, tiles, posts, h, nodes):
    gaps = [joint_gap(a, b) for a, b in zip(tiles, tiles[1:])]
    ok(max(gaps) < 1e-4, f"R5 {tag}: {len(tiles)} tiles, largest gap {max(gaps) * 1000:.4f} mm over {len(gaps)} joints")
    check_nodes(tag, posts, h, nodes)


def check_nodes(tag, posts, h, nodes):
    worst_foot = worst_top = 0.0
    for o, (xy, _d) in zip(posts, nodes):
        w, g = world(o), h(*xy)
        worst_foot = max(worst_foot, abs(w[:, 2].min() - (g - R.POLE_SINK)))
        worst_top = max(worst_top, abs(w[:, 2].max() - (g + R.POST_TOP)))
    ok(len(posts) == len(nodes) and max(worst_foot, worst_top) < 1e-5, f"R5 {tag}: {len(posts)} posts stand 0.60 m in the ground")


def test_tiles():
    global SEAM_Z
    F.clear_scene()
    tile, post = R.build_tile(0), R.build_post()
    SEAM_Z = F._prefab_co(tile)[:, 2]
    h, length, path = P.tile_test_line()
    tiles, posts = P.lay_line(tile, post, "t10", length, path, h, max_edge=P.TEST_EDGE_M)
    ns = P.nodes_of(length, P.TEST_EDGE_M)
    ok(len(tiles) == 10, f"R5 the test line has {len(tiles)} tiles ({length:.1f} m, {len(ns) - 1} edges)")
    check_line("uneven ground, bend", tiles, posts, h, [path(s) for s in ns])
    # rope height over the ground at each node
    rope = part_indices(tile, ("rope",))
    start = [i for i in rope if abs(SEAM_Z[i] + R.TILE / 2) < 1e-6]
    counts = [R.tile_count(b - a) for a, b in zip(ns, ns[1:])]
    off = [abs(world(tiles[sum(counts[:k])])[start][:, 2].mean() - h(*path(ns[k])[0]) - R.ROPE_Z) for k in range(len(counts))]
    ok(max(off) < 1e-4, f"R5 the rope meets every node 1.10 m over the ground (off by {max(off) * 1000:.3f} mm)")
    # the node's post covers the 34 mm cane
    ok(R.POST_R * math.cos(math.radians(30.0)) > R.POLE_R and R.POST_TOP > R.POLE_TOP, "R5 the post covers the cane halves at a node")
    # every edge length the net allows gives whole tiles
    n = [R.tile_count(q) for q in np.arange(R.MIN_EDGE_M, P.MAX_EDGE_M + 1e-6, 0.05)]
    bays = [q / max(1, k) for q, k in zip(np.arange(R.MIN_EDGE_M, P.MAX_EDGE_M + 1e-6, 0.05), n)]
    ok(min(n) >= 1 and min(bays) > 2.0 and max(bays) <= 6.01, f"R5 bays of {min(bays):.2f} .. {max(bays):.2f} m on edges of 2.05 .. 16 m")
    # a 75 deg corner on a 45 % slope: each edge ends in the corner post
    h2 = P.ground_fn(0.45)
    e1, e2 = P.straight(10.0, 0.0, (-10.0, 0.0)), P.straight(6.0, 75.0)
    t1, p1 = P.lay_line(tile, post, "c1", *e1, h2)
    t2, p2 = P.lay_line(tile, post, "c2", *e2, h2)
    corner = np.array([0.0, 0.0, R.ROPE_Z])
    end = [i for i in rope if abs(SEAM_Z[i] - R.TILE / 2) < 1e-6]
    d = max(np.linalg.norm(world(t1[-1])[end].mean(axis=0) - corner), np.linalg.norm(world(t2[0])[start].mean(axis=0) - corner))
    ok(d < 1e-4 and (len(t1), len(t2)) == (2, 2), f"R5 75 deg corner: both ropes end on the post's axis ({d * 1000:.3f} mm)")
    check_nodes("corner", p1 + p2, h2, [e1[1](0.0), e1[1](10.0), e2[1](0.0), e2[1](6.0)])
    # negative: a tile pushed 5 mm along the line leaves a gap that the check sees
    for v in tiles[4].data.vertices:
        v.co.x += 0.005
    ok(joint_gap(tiles[3], tiles[4]) > 0.004, "R6 a 5 mm gap made on purpose is found")


def test_negatives():
    F.clear_scene()

    def moved(kinds, pick, delta, want, lod=0):
        t = R.build_tile(lod)
        idx = part_indices(t, kinds)
        co = F._prefab_co(t)
        for i in [j for j in idx if pick(co[j])]:
            t.data.vertices[i].co += P.Vec(delta)                   # Blender frame: x lateral, -y travel, z up
        t.data.update()
        msg = raises(R.tile_contracts, t, lod)
        ok(msg is not None and want in msg, f"R6 {want!r} is rejected ({str(msg)[:110]})")

    moved(("rope",), lambda p: p[2] > 1.999, (0.0, 0.0, 0.004), "seam: the rope's end rings")
    moved(("pole",), lambda p: p[2] > 1.999 and p[1] > 0, (0.004, 0.0, 0.0), "two halves of the pole")
    moved(("pole",), lambda p: p[2] < -1.98 and p[2] > -1.9999, (0.0, -0.05, 0.0), "window")
    moved(("pennant",), lambda p: p[1] > 0.95, (0.0, 0.0, 0.01), "off the rope")
    t = R.build_tile(0)
    msg = raises(R.tile_contracts, t, 1)
    ok(msg is not None and "cap 34" in msg, "R6 a mesh over the LOD1 cap is rejected")
    maps = {k: (v[0].copy(), v[1]) for k, v in R.paint_maps().items()}
    maps["BaseColor"][0][3, 40, 0] = 0.1
    msg = raises(R.texture_contracts, maps)
    ok(msg is not None and "varies along v" in msg, "R6 a pole column that varies along v is rejected")


def test_fresh():
    if QUICK:
        print("[test_rope_line] skip R7 fresh processes (--quick)")
        return
    roots = [tempfile.mkdtemp(prefix="test_rope_child_") for _ in range(2)]
    try:
        for r in roots:
            c = subprocess.run([bpy.app.binary_path, "--background", "--factory-startup", "--python-exit-code", "1", "--python",
                                os.path.join(HERE, "rope_line.py"), "--", "--out", r, "--export"],
                               cwd=HERE, capture_output=True, text=True, timeout=900)
            ok(c.returncode == 0, f"R7 child export exit {c.returncode}" + ("" if c.returncode == 0 else (c.stdout + c.stderr)[-1500:]))
        for name in (R.NAME, R.POST_NAME):
            for f in sorted(os.listdir(os.path.join(roots[0], name))):
                a, b = (os.path.join(r, name, f) for r in roots)
                if f.endswith(".fbx"):
                    ok(raw_fbx(a)[2] == raw_fbx(b)[2], f"R7 {f}: geometry identical")
                elif f.endswith((".png", "settings.json")):
                    with open(a, "rb") as fa, open(b, "rb") as fb:
                        ok(fa.read() == fb.read(), f"R7 {f}: byte-identical")
    finally:
        for r in roots:
            shutil.rmtree(r, ignore_errors=True)


def main():
    tmp = tempfile.mkdtemp(prefix="test_rope_line_")
    try:
        F.clear_scene()
        test_names()
        test_inprocess()
        test_export(tmp)
        test_tiles()
        test_negatives()
        test_fresh()
    except Exception:  # noqa: BLE001
        traceback.print_exc()
        FAILS.append("exception")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print(f"[test_rope_line] {'FAILED ' + str(len(FAILS)) if FAILS else 'ALL OK'}")
    if FAILS:
        for f in FAILS:
            print(f"[test_rope_line]   - {f}")
        sys.exit(1)


if __name__ == "__main__":
    main()
