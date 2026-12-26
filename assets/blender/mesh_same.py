"""
mesh_same.py - does a new build hold the same triangles as the mesh that the game loads?

Use it before a new export of an old model that must change in one thing only (its shading, its colors).

    blender --background --factory-startup --python assets/blender/mesh_same.py --
            --data <ImportedData/<hash> folder> --scripts <folder with vlib.py> --cache <folder>
            --jobs <jobs.json> --out <result.json>

jobs.json is a list of {"mesh": name in the game, "fbx": new file, "part": 0}. part = 1, 2 for the window and glass meshes.
Each line of the answer: triangles old / new, triangles without a partner (corners within `tol`), the largest corner offset (mm)
and UV difference of the partners, and the wrongly shaded share (cs2_asset.wrong_shading_share) old / new.
"""
import argparse
import json
import os
import re
import sys

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import asset_view as V      # noqa: E402
import cs2_asset            # noqa: E402


def shipped_mesh(src, name, part):
    """One mesh of a mesh prefab, without its textures."""
    src.image = lambda *a: None
    t = src.prefab(name)
    geom = re.search(r'"m_GeometryAsset":\s*\$fstrref:"CID:([0-9a-f]+)"', t).group(1)
    g = src.v.parse_geometry(open(src.by_cid[geom], "rb").read())
    m = g["meshes"][part]
    pos = src.v.attr_float(*m["attrs"][0])[:, :3].astype(np.float64)
    uv = src.v.attr_float(*m["attrs"][4])[:, :2].astype(np.float64)
    n = V.oct_decode(src.v.attr_float(*m["attrs"][1]).astype(np.float64))
    tri = m["indices"].reshape(-1, 3)[:, ::-1]
    P = np.stack([-pos[:, 0], -pos[:, 2], pos[:, 1]], 1)
    N = np.stack([-n[:, 0], -n[:, 2], n[:, 1]], 1)
    return P[tri], uv[tri], N[tri]


def file_mesh(path, size):
    """The mesh of an FBX in the view's frame. `size` = the shipped mesh's largest side in meters: some files are in
    centimeters with Y up, and a small part in centimeters is not larger than a building in meters."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    bpy.context.view_layer.update()
    new = [o for o in bpy.data.objects if o not in before]
    o = [x for x in new if x.type == "MESH"][0]
    me = o.data
    me.transform(o.matrix_world)
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    if (co.max(0) - co.min(0)).max() > 20.0 * size:
        me.transform(mathutils.Matrix(((0.01, 0, 0, 0), (0, 0, -0.01, 0), (0, 0.01, 0, 0), (0, 0, 0, 1))))
    me.calc_loop_triangles()
    k = len(me.loop_triangles)
    lt, vt = np.empty(k * 3, np.int32), np.empty(k * 3, np.int32)
    me.loop_triangles.foreach_get("loops", lt)
    me.loop_triangles.foreach_get("vertices", vt)
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers[0].data.foreach_get("uv", uv)
    cn = np.empty(len(me.loops) * 3)
    me.corner_normals.foreach_get("vector", cn)
    out = co.reshape(-1, 3)[vt].reshape(k, 3, 3), uv.reshape(-1, 2)[lt].reshape(k, 3, 2), cn.reshape(-1, 3)[lt].reshape(k, 3, 3)
    for x in new:
        bpy.data.objects.remove(x, do_unlink=True)
    return out


def share(P, N, deg=cs2_asset.SHADE_ANGLE_DEG):
    fn = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0])
    ln = np.linalg.norm(fn, axis=1)
    fn /= np.maximum(ln, 1e-12)[:, None]
    n = N / np.maximum(np.linalg.norm(N, axis=2), 1e-9)[..., None]
    return float(ln[(n * fn[:, None]).sum(2).min(1) < np.cos(np.radians(deg))].sum() / max(ln.sum(), 1e-12))


def compare(old, new):
    (Pa, Ua, Na), (Pb, Ub, Nb) = old, new
    size = float((Pa.reshape(-1, 3).max(0) - Pa.reshape(-1, 3).min(0)).max())
    tol = max(0.001, size * 4e-5)                   # the game stores positions rounded
    kd = mathutils.kdtree.KDTree(len(Pa))
    for i, c in enumerate(Pa.mean(1)):
        kd.insert(c, i)
    kd.balance()
    used = np.zeros(len(Pa), bool)
    lone, off, duv = [], 0.0, 0.0
    rolls = [(0, 1, 2), (1, 2, 0), (2, 0, 1)]
    for j, c in enumerate(Pb.mean(1)):
        best = None
        for _co, i, _d in kd.find_range(c, tol):
            if used[i]:
                continue
            for r in rolls:
                d = np.linalg.norm(Pa[i][list(r)] - Pb[j], axis=1).max()
                if d < tol * 2:
                    u = float(np.abs(Ua[i][list(r)] - Ub[j]).max())
                    if best is None or u < best[0]:
                        best = (u, i, d)
        if best is None:
            lone.append(j)
        else:
            used[best[1]] = True
            off, duv = max(off, best[2]), max(duv, best[0])
    area = np.linalg.norm(np.cross(Pb[:, 1] - Pb[:, 0], Pb[:, 2] - Pb[:, 0]), axis=1) / 2
    return {"tris": [len(Pa), len(Pb)], "only_old": int((~used).sum()), "only_new": len(lone),
            "only_new_area": round(float(area[lone].sum() / area.sum()), 5) if lone else 0.0,
            "only_new_at": [[round(float(x), 2) for x in Pb[j].mean(0)] for j in lone[:4]],
            "offset_mm": round(off * 1000, 2), "uv": round(duv, 5),
            "shading": [round(share(Pa, Na), 3), round(share(Pb, Nb), 3)]}


def main():
    ap = argparse.ArgumentParser()
    for k in ("data", "scripts", "cache", "jobs", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args(sys.argv[sys.argv.index("--") + 1:])
    src = V.Shipped(a.data, a.scripts, a.cache)
    out = {}
    with open(a.jobs, encoding="utf-8") as f:
        jobs = json.load(f)
    for j in jobs:
        key = j["mesh"] + (f"#{j['part']}" if j.get("part") else "")
        bpy.ops.wm.read_factory_settings(use_empty=True)
        try:
            old = shipped_mesh(src, j["mesh"], j.get("part", 0))
            pts = old[0].reshape(-1, 3)
            out[key] = compare(old, file_mesh(j["fbx"], float((pts.max(0) - pts.min(0)).max())))
        except (KeyError, IndexError, FileNotFoundError, RuntimeError, AssertionError) as e:
            out[key] = {"error": repr(e)}
        print("[same]", key, json.dumps(out[key]), flush=True)
    with open(a.out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, indent=1)


if __name__ == "__main__":
    main()
