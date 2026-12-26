"""
fault_scan.py - looks for modeling faults in exported asset folders (the FBX files the game gets, every level).
    blender --background --factory-startup --python-exit-code 1 --python fault_scan.py -- --out scan.json [--step 0.06] <folder> ...
Prints one line per finding: BACK (a ray from outside meets the back of a face first: hole, slit or turned face), LOOSE (a part that
touches nothing), FOOT (a post whose lower end is in the air), COPLANAR (two exposed faces within 3 mm: flicker), STRETCH (texture
drawn more than 6 times longer one way), LOD (outline that a lower level loses or adds). Exit 0: it reports, a person judges.
"""
import argparse
import json
import math
import os
import sys
from collections import defaultdict

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

TOUCH = 0.015          # m: parts this close count as joined
FLICKER = 0.003        # m: closer than this, two faces fight for the pixel
SUBS = ("", "_Win", "_Gls")
CENTI = 95.0           # no asset is this large in meters, and none this small in centimeters


def load(path):
    """One FBX -> (points, triangles, uv per corner) in meters, Z up, corners in face order."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    bpy.context.view_layer.update()
    P, T, UV, n = [], [], [], 0
    for o in set(bpy.data.objects) - before:
        if o.type == "MESH":
            me = o.data
            me.calc_loop_triangles()
            co = np.empty(len(me.vertices) * 3)
            me.vertices.foreach_get("co", co)
            m = np.array(o.matrix_world)
            P.append(co.reshape(-1, 3) @ m[:3, :3].T + m[:3, 3])
            tv = np.empty(len(me.loop_triangles) * 3, np.int64)
            tl = np.empty(len(me.loop_triangles) * 3, np.int64)
            me.loop_triangles.foreach_get("vertices", tv)
            me.loop_triangles.foreach_get("loops", tl)
            uv = np.zeros(len(me.loops) * 2)
            if me.uv_layers:
                me.uv_layers[0].data.foreach_get("uv", uv)
            T.append(tv.reshape(-1, 3) + n)
            UV.append(uv.reshape(-1, 2)[tl].reshape(-1, 3, 2))
            n += len(me.vertices)
    for o in set(bpy.data.objects) - before:
        bpy.data.objects.remove(o)
    return np.concatenate(P), np.concatenate(T), np.concatenate(UV)


def level(folder, name, tag, n_sub=3):
    """All surfaces of one level as one mesh; the clear glass stays out: the game shows what is behind it."""
    P, T, UV, S, n = [], [], [], [], 0
    for k, sub in enumerate(SUBS[:n_sub]):
        f = os.path.join(folder, f"{name}{tag}{sub}.fbx")
        if os.path.isfile(f):
            p, t, uv = load(f)
            P.append(p); T.append(t + n); UV.append(uv); S.append(np.full(len(t), k)); n += len(p)
    if not P:
        return None
    P, T, UV, S = np.concatenate(P), np.concatenate(T), np.concatenate(UV), np.concatenate(S)
    if np.ptp(P, axis=0).max() > CENTI:          # a file in centimeters with Y up
        P = np.stack([P[:, 0], -P[:, 2], P[:, 1]], 1) / 100
    e1, e2 = P[T[:, 1]] - P[T[:, 0]], P[T[:, 2]] - P[T[:, 0]]
    N = np.cross(e1, e2)
    A = np.linalg.norm(N, axis=1) / 2
    ok = A > 1e-9
    P, T, UV, S, N, A = P, T[ok], UV[ok], S[ok], N[ok], A[ok]
    N /= (A * 2)[:, None]
    V = [Vector(p) for p in P]
    return {"P": P, "T": T, "UV": UV, "S": S, "N": N, "A": A, "V": V, "tree": BVHTree.FromPolygons(V, T.tolist(), epsilon=0.0)}


def groups(pts, cell):
    """[(point, weight)] -> clusters of neighbor cells, the largest first."""
    g = defaultdict(list)
    for p in pts:
        g[tuple(int(math.floor(c / cell)) for c in p)].append(p)
    seen, out = set(), []
    for k in list(g):
        if k in seen:
            continue
        stack, mine = [k], []
        seen.add(k)
        while stack:
            c = stack.pop()
            mine += g[c]
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    for dz in (-1, 0, 1):
                        q = (c[0] + dx, c[1] + dy, c[2] + dz)
                        if q in g and q not in seen:
                            seen.add(q)
                            stack.append(q)
        out.append(np.array(mine))
    return sorted(out, key=len, reverse=True)


def directions():
    out = []
    for az in range(0, 360, 45):
        for el in (-25, 0, 35):
            a, e = math.radians(az + 7), math.radians(el)
            out.append((f"from {az + 7:03d} deg, {el:+d}", Vector((-math.cos(a) * math.cos(e), -math.sin(a) * math.cos(e), -math.sin(e)))))
    return out + [("from above", Vector((0.03, 0.02, -1)).normalized())]


def rays(M, step, dirs, z0):
    """For each direction: hit mask and the points where a ray meets a back first."""
    lo, hi = M["P"].min(0), M["P"].max(0)
    lo[2] = max(lo[2], z0)
    c, R = Vector((lo + hi) / 2), float(np.linalg.norm(hi - lo)) / 2 + 0.5
    cast, masks, back = M["tree"].ray_cast, {}, []
    for label, d in dirs:
        s = d.cross(Vector((0, 0, 1)))
        s = (s if s.length > 0.2 else Vector((1, 0, 0))).normalized()
        u = s.cross(d).normalized()
        n = int(2 * R / step)
        mask = np.zeros((n, n), bool)
        for i in range(n):
            row = c - d * R + u * (i * step - R)
            for k in range(n):
                o = row + s * (k * step - R)
                if d.z > 0.01 and o.z < z0:
                    o = o + d * ((z0 - o.z) / d.z)
                    if cast(o, Vector((-d.x, -d.y, 0)))[0] is not None:      # starts inside or behind something
                        continue
                elif o.z < z0:
                    continue
                h = cast(o, d)
                if h[0] is None or h[0].z < z0:
                    continue
                mask[i, k] = True
                if h[1].dot(d) > 0.05:
                    back.append((label, d, h[0]))
        masks[label] = mask
    return masks, back


def islands(M):
    """Faces joined by a shared point -> island number per face."""
    _, inv = np.unique(np.round(M["P"], 3), axis=0, return_inverse=True)
    inv = inv.reshape(-1)
    parent = list(range(inv.max() + 1))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    W = inv[M["T"]]
    for a, b, c in W.tolist():
        a, b, c = find(a), find(b), find(c)
        parent[b] = a
        parent[find(c)] = a
    root = np.array([find(a) for a in W[:, 0].tolist()])
    return np.unique(root, return_inverse=True)[1].reshape(-1)


def loose(M, isl, ground):
    """Islands that no chain of touching parts joins to the ground."""
    n = isl.max() + 1
    parent = list(range(n))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    T, tree, V, P = M["T"], M["tree"], M["V"], M["P"]
    for a, b in tree.overlap(tree):
        if isl[a] != isl[b]:
            parent[find(int(isl[a]))] = find(int(isl[b]))
    seen = set()
    for f, tri in enumerate(T.tolist()):
        i = int(isl[f])
        pts = [V[v] for v in tri if (i, v) not in seen]
        seen.update((i, v) for v in tri)
        pts.append((V[tri[0]] + V[tri[1]] + V[tri[2]]) / 3)
        for p in pts:
            for _co, _n, g, _d in tree.find_nearest_range(p, TOUCH):
                if isl[g] != i:
                    parent[find(i)] = find(int(isl[g]))
    low, box = {}, {}
    for i in range(n):
        q = P[T[isl == i].reshape(-1)]
        r = find(i)
        lo, hi = q.min(0), q.max(0)
        low[r] = min(low.get(r, 1e9), lo[2])
        b = box.get(r)
        box[r] = (np.minimum(b[0], lo), np.maximum(b[1], hi)) if b else (lo, hi)
    return [(box[r][0], box[r][1]) for r in low if low[r] > ground + 0.03]


def feet(M, isl, ground):
    """Upright thin parts whose lower end stands on nothing and touches nothing."""
    out, T, P, tree = [], M["T"], M["P"], M["tree"]
    for i in range(isl.max() + 1):
        q = P[np.unique(T[isl == i].reshape(-1))]
        lo, hi = q.min(0), q.max(0)
        w, h = max(hi[0] - lo[0], hi[1] - lo[1]), hi[2] - lo[2]
        if h < 0.5 or w > 0.7 or h < 3 * w or lo[2] < ground + 0.02:
            continue
        end = q[q[:, 2] < lo[2] + 0.03]
        c = Vector(end.mean(0))
        near = any(isl[g] != i for p in list(end) + [c] for _a, _b, g, _d in tree.find_nearest_range(Vector(p), 0.03))
        if near:
            continue
        o, gap = c - Vector((0, 0, 0.002)), None
        h_ = tree.ray_cast(o, Vector((0, 0, -1)))
        gap = (c.z - h_[0].z) if h_[0] is not None else c.z - ground
        out.append((c, gap, h))
    return out


def coplanar(M):
    out, T, N, A, tree, V = [], M["T"], M["N"], M["A"], M["tree"], M["V"]
    for f in np.nonzero(A > 0.002)[0].tolist():
        n = Vector(N[f])
        a, b, c = (V[v] for v in T[f].tolist())
        for w in ((1 / 3, 1 / 3, 1 / 3), (0.6, 0.2, 0.2), (0.2, 0.6, 0.2), (0.2, 0.2, 0.6)):
            p = a * w[0] + b * w[1] + c * w[2]
            hit = False
            for co, _n, g, _d in tree.find_nearest_range(p, FLICKER):
                if g == f or Vector(N[g]).dot(n) < 0.99:
                    continue
                v = co - p
                if (v - n * v.dot(n)).length < 5e-4 and g > f:
                    hit = True
                    break
            if hit and tree.ray_cast(p + n * 0.006, n, 0.05)[0] is None:
                out.append((p, float(A[f]) / 4, int(g)))
    return out


def stretch(M):
    P, T, UV = M["P"], M["T"], M["UV"]
    e1, e2 = P[T[:, 1]] - P[T[:, 0]], P[T[:, 2]] - P[T[:, 0]]
    x = e1 / np.maximum(np.linalg.norm(e1, axis=1), 1e-9)[:, None]
    y = np.cross(M["N"], x)
    G = np.stack([np.stack([(e1 * x).sum(1), (e2 * x).sum(1)], 1), np.stack([(e1 * y).sum(1), (e2 * y).sum(1)], 1)], 1)
    U = np.stack([UV[:, 1] - UV[:, 0], UV[:, 2] - UV[:, 0]], 2)
    J = U @ np.linalg.inv(G + np.eye(2) * 1e-12)
    s = np.linalg.svd(J, compute_uv=False)
    bad = (s[:, 0] > 6 * np.maximum(s[:, 1], 1e-12)) & (s[:, 0] > 0.004) & (M["A"] > 0.02) & (M["S"] == 0)
    return [(P[T[f]].mean(0), float(M["A"][f]), float(s[f, 0] / max(s[f, 1], 1e-9))) for f in np.nonzero(bad)[0]]


def scan(folder, step, floor=0.04):
    name = os.path.basename(os.path.normpath(folder))
    rows, L = [], {}

    def say(kind, lv, text, **data):
        rows.append(dict(kind=kind, level=lv, text=text, **data))
        print(f"{kind} {name} L{lv} {text}", flush=True)

    def at(p):
        return [round(float(c), 2) for c in p]
    dirs, masks = directions(), {}
    for lv, tag in enumerate(("", "_LOD1", "_LOD2")):
        M = level(folder, name, tag)
        if M is None:
            continue
        L[lv] = M
        st = step if lv == 0 else step * 2
        _, back = rays(M, st, dirs, floor)
        by = defaultdict(lambda: defaultdict(list))         # one spot per 1 m cell, with its worst direction
        for label, d, p in back:
            by[tuple(int(math.floor(c)) for c in p)][label].append(p)
        found = []
        for spot in by.values():
            label, g = max(spot.items(), key=lambda kv: len(kv[1]))
            if len(g) * st * st > 0.004 * (1 + lv * 8):
                found.append((len(g) * st * st, f"{len(spot)} views, worst {label}", at(np.mean(g, 0)), at(np.ptp(g, 0))))
        found.sort(reverse=True)
        print(f"TOTAL {name} L{lv} {len(M['T'])} tris, size {np.ptp(M['P'], axis=0).round(1).tolist()}, back area {len(back) * st * st:.2f} m2 in {len(found)} spots", flush=True)
        for a, label, c, s in found[:40]:
            say("BACK", lv, f"{a:.3f} m2 {label} at {c} size {s}", area=a, dir=label, at=c)
    M = L[0]
    isl = islands(M)
    for lo, hi in loose(M, isl, 0.0):
        say("LOOSE", 0, f"box {at(lo)} .. {at(hi)}", at=at((lo + hi) / 2))
    for c, gap, h in feet(M, isl, 0.0):
        say("FOOT", 0, f"at {at(c)} {gap:.2f} m over the next surface, {h:.2f} m tall", at=at(c))
    co = coplanar(M)
    for g in groups([p for p, _a, _g in co], 0.5)[:40]:
        area = sum(a for p, a, _g in co if np.abs(np.array(p) - g).sum(1).min() < 1e-6)
        if area > 0.003:
            say("COPLANAR", 0, f"{area:.3f} m2 at {at(g.mean(0))} size {at(np.ptp(g, 0))}", at=at(g.mean(0)), area=area)
    sr = stretch(M)
    for g in groups([p for p, _a, _r in sr], 1.0)[:20]:
        mine = [(a, r) for p, a, r in sr if np.abs(np.array(p) - g).sum(1).min() < 1e-6]
        say("STRETCH", 0, f"{sum(a for a, _ in mine):.2f} m2, up to {max(r for _, r in mine):.0f}:1 at {at(g.mean(0))}", at=at(g.mean(0)))
    coarse = [d for d in dirs if not d[0].endswith("-25")]
    lo, hi = L[0]["P"].min(0), L[0]["P"].max(0)
    for lv in L:         # the same ray grid for all levels, so pad every level to the box of LOD0
        L[lv]["P"] = np.vstack([L[lv]["P"], lo, hi])
        masks[lv] = rays(L[lv], 0.12, coarse, floor)[0]
    for lv in L:
        if lv:
            for label, m0 in masks[0].items():
                m1 = masks[lv][label]
                lost, more, all_ = (m0 & ~m1).sum(), (m1 & ~m0).sum(), max(1, m0.sum())
                if lost / all_ > 0.02 or more / all_ > 0.02:
                    say("LOD", lv, f"{label}: outline {-100 * lost / all_:.1f} % / {100 * more / all_:+.1f} %")
    return rows


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("folders", nargs="+")
    ap.add_argument("--out", required=True)
    ap.add_argument("--step", type=float, default=0.06, help="m between the rays")
    ap.add_argument("--floor", type=float, default=0.04, help="z of the lowest ground around the building (terraces on a slope)")
    a = ap.parse_args(sys.argv[sys.argv.index("--") + 1:])
    out = {}
    for f in a.folders:
        out[os.path.basename(os.path.normpath(f))] = scan(f, a.step, a.floor)
        with open(a.out, "w", encoding="utf-8") as fh:
            json.dump(out, fh, indent=1)


if __name__ == "__main__":
    main()
