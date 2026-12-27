"""lod_loose.py - pieces of a lower level that hang in the air because the part that held them is gone.

A flag without its pole, a pane without its dormer. A piece is loose when it touches nothing on its level and does not reach the
ground. It is a fault only when the full mesh has something next to the same place: what floats there too was built so.
"""
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

REACH = {1: 0.30, 2: 0.60}      # m: this close counts as touching. A collapse moves the faces of a level a little
GROUND = 0.40                   # m over the lowest point of the level
MIN_SIZE = 0.35                 # m: a smaller piece is a dot
ROD = 0.30                      # m: a rail thinner than this may lose its hangers, they are finer than a pixel


def triangles(objs, matrix):
    out = []
    for o in (o for o in objs if o.type == "MESH"):
        me = o.data
        me.calc_loop_triangles()
        co = np.array([matrix @ (o.matrix_world @ v.co) for v in me.vertices]).reshape(-1, 3)
        out.append(co[np.array([t.vertices[:] for t in me.loop_triangles], int).reshape(-1, 3)])
    return np.concatenate(out)


def _find(up, i):
    while up[i] != i:
        up[i] = up[up[i]]
        i = up[i]
    return i


def groups(T, reach):
    """Triangle indexes of the pieces that touch each other, the largest first."""
    n = len(T)
    up = list(range(n))
    at = {}
    for i, tri in enumerate(T):
        for c in np.round(tri, 3).tolist():
            j = at.setdefault(tuple(c), i)
            up[_find(up, i)] = _find(up, j)
    tree = BVHTree.FromPolygons([Vector(c) for c in T.reshape(-1, 3)], [(3 * i, 3 * i + 1, 3 * i + 2) for i in range(n)],
                                all_triangles=True)
    done = set()
    for i, tri in enumerate(T):
        for a, b in ((0, 1), (1, 2), (2, 0)):
            p, q = tri[a], tri[b]
            key = tuple(sorted((tuple(np.round(p, 2)), tuple(np.round(q, 2)))))
            if key in done:
                continue
            done.add(key)
            m = max(1, int(np.linalg.norm(q - p) / max(reach, 0.3)))
            for k in range(m + 1):
                for _co, _n, j, _d in tree.find_nearest_range(Vector(p + (q - p) * (k / m)), reach):
                    ri, rj = _find(up, i), _find(up, j)
                    if ri != rj:
                        up[ri] = rj
    out = {}
    for i in range(n):
        out.setdefault(_find(up, i), []).append(i)
    return sorted(out.values(), key=len, reverse=True)


def _rests(T, g, lo, hi):
    """A roof on its walls: at the height of the piece's lower rim the tops of other parts stand under it, over most of its width
    both ways. Only the eave, seen by nobody from below, is missing between them."""
    P = np.delete(T, g, 0).reshape(-1, 3)
    P = P[(P[:, :2] > lo[:2]).all(1) & (P[:, :2] < hi[:2]).all(1) & (np.abs(P[:, 2] - lo[2]) < 0.05)]
    return len(P) > 0 and bool((P[:, :2].max(0) - P[:, :2].min(0) > 0.6 * (hi - lo)[:2]).all())


def loose(T0, T, level):
    """[(center, size)] of the pieces of `T` (level 1, 2) that lost their hold. `T0`: the full mesh. Arrays (n, 3, 3) in m, z up."""
    reach = REACH.get(level, REACH[2])
    lo0, hi0 = T0.min(1), T0.max(1)
    floor = T[..., 2].min() + GROUND
    out = []
    for g in groups(T, reach):
        lo, hi = T[g].reshape(-1, 3).min(0), T[g].reshape(-1, 3).max(0)
        if lo[2] <= floor or (hi - lo).max() < MIN_SIZE or sorted(hi - lo)[1] < ROD or _rests(T, g, lo, hi):
            continue
        near = ((hi0 >= lo - reach) & (lo0 <= hi + reach)).all(1)
        inside = ((lo0 >= lo - 0.08) & (hi0 <= hi + 0.08)).all(1)
        if (near & ~inside).any():
            out.append(([round(float(v), 2) for v in (lo + hi) / 2], round(float((hi - lo).max()), 2)))
    return out


def waive(found, pieces, tol=0.10):
    """(waived, left, stale). `found`: [(level, center, size)]. `pieces`: the same for the known faults of one model
    (tools/lod-policy.json "loose"). One waiver takes one piece at its own level, place and size (`tol` m); a stale one takes none."""
    left, waived, stale = list(found), [], []
    for lvl, at, size in pieces:
        hit = next((f for f in left if f[0] == lvl and abs(f[2] - size) <= tol and
                    all(abs(a - b) <= tol for a, b in zip(f[1], at))), None)
        if hit is None:
            stale.append((lvl, at, size))
        else:
            left.remove(hit)
            waived.append(hit)
    return waived, left, stale
