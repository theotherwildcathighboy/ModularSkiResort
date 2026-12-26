"""
lod_close.py - a lower level without holes: which faces of the finished mesh a far level keeps.

The LOD steps delete parts by name. Where such a part closed the shell, the level shows a hole, because the game does not draw
the back of a face. prune() looks at the mesh from 25 sides. It puts back faces where the level would show the back of a face,
drops faces that no side sees, and on the last level drops small parts, the least visible per triangle first.
uncull() does the first step for the hidden-face cull of the full mesh. On only while a generator sets ON
(the --look builds): without it every level stays as it was.
"""
import re
import math

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

ON = False
PANES = []                       # dark glass closes the shell on every level; clear glass (CLEAR) only on the last
CLEAR = []
PROTECT = []                     # part-name prefixes that no level changes, on top of the caller's
FAR = {}                         # per level a callable(object, table, delete prefixes) that draws parts itself. It returns the names of
                                 # these parts (KEPT: no list, no collapse touches them), or None when it built the whole level
KEPT = []
MIN_HOLE = {1: 0.04, 2: 0.15}    # m2 of one part's holes seen from one side (3 pixels where the level starts): less stays open
BIG = 2.0                        # m2: a part that shows this much leaves only when it is
FINE = 0.5                       # ... a row of small pieces (posts, rails, treads): less m2 per triangle than this
THIN = ("flagpanel_",)           # two faces back to back: level 1 leaves them alone
STAY = ("_leaf", "signband_", "pstripe_m")      # door leaves, lettering, the platform's yellow edge: never "small parts"
CARRY = ("leg_", "ped_", "beam_back", "beam_front", "cwmast", "chim_", "chimcap_")   # what carries a station or makes a roofline: never small
AIRY = ("glassrail_", "post_", "rail_", "trail_", "kick_")     # see-through rows: once deleted, never put back to hide what is behind
GRID = 230                       # rays along the longest side of a view
PASSES = 9
_cache = {}


def reset(on, panes=(), clear=(), protect=(), far=None):
    """Before a chain is built: on or off, the glass and the protected parts of this asset, nothing left of the one before."""
    global ON
    ON = bool(on)
    FAR.clear()
    FAR.update(far if on and far else {})
    KEPT[:] = []
    PANES[:] = [o for o in panes if o is not None]
    CLEAR[:] = [o for o in clear if o is not None]
    PROTECT[:] = protect
    _cache.clear()


def _dirs():
    out = [Vector((0.03, 0.02, -1.0)).normalized()]
    for el in (2.0, 24.0, 48.0):
        for k in range(8):
            a, e = math.radians(45.0 * k + 11.0), math.radians(el)
            out.append(-Vector((math.cos(a) * math.cos(e), math.sin(a) * math.cos(e), math.sin(e))))
    return out


def _tris(ob):
    me = ob.data
    me.calc_loop_triangles()
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    m = np.array(ob.matrix_world)
    t = np.empty(len(me.loop_triangles) * 3, np.int64)
    me.loop_triangles.foreach_get("vertices", t)
    p = np.empty(len(me.loop_triangles), np.int64)
    me.loop_triangles.foreach_get("polygon_index", p)
    return co.reshape(-1, 3) @ m[:3, :3].T + m[:3, 3], t.reshape(-1, 3), p


class _Views:
    """The finished mesh with its panes, and what each ray from outside meets first on it."""

    def __init__(self, ob, level, grid=GRID):
        self.through = level == 0         # full mesh: a gap that shows the sky is a hole too; on a lower level a thin part may go
        P, T, self.poly = _tris(ob)
        self.n_poly = len(ob.data.polygons)
        for w in PANES + (CLEAR if level > 1 else []):
            Pw, Tw, _p = _tris(w)
            T = np.vstack([T, Tw + len(P)])
            P = np.vstack([P, Pw])
        self.poly = np.concatenate([self.poly, np.full(len(T) - len(self.poly), -1)])      # -1 = glass
        self.V, self.T = [Vector(p) for p in P], T
        lo, hi = P.min(0), P.max(0)
        self.step = float((hi - lo).max()) / grid
        tree = BVHTree.FromPolygons(self.V, T.tolist())
        c, R = Vector((lo + hi) / 2), float(np.linalg.norm(hi - lo)) / 2 + 0.2
        self.rays, n = [], int(2 * R / self.step)
        for k, d in enumerate(_dirs()):
            s = d.cross(Vector((0, 0, 1)))
            s = (s if s.length > 0.2 else Vector((1, 0, 0))).normalized()
            u = s.cross(d).normalized()
            for i in range(n):
                row = c - d * R + u * (i * self.step - R)
                for j in range(n):
                    o = row + s * (j * self.step - R)
                    _co, nn, f, _l = tree.ray_cast(o, d)
                    if f is not None and nn.dot(d) < -0.02 and self.poly[f] >= 0:
                        self.rays.append((k, o, d, int(self.poly[f])))

    def look(self, alive):
        """(hole area per face that would close it, visible area per face): each the largest over the sides."""
        keep = np.array([p < 0 or alive[p] for p in self.poly.tolist()])
        idx = np.nonzero(keep)[0]
        cast = BVHTree.FromPolygons(self.V, self.T[idx].tolist()).ray_cast
        poly = self.poly[idx].tolist()
        a = self.step ** 2
        hole, seen = {}, {}
        for k, o, d, f0 in self.rays:
            _co, nn, f, _l = cast(o, d)
            if f is None or nn.dot(d) > 0.02:
                if not alive[f0] and (f is not None or self.through):
                    hole[(f0, k)] = hole.get((f0, k), 0.0) + a
            elif poly[f] >= 0:
                seen[(poly[f], k)] = seen.get((poly[f], k), 0.0) + a
        return hole, seen


    def behind(self, alive, names):
        """Per part: the largest area, over the sides, where taking it away would show the back of a face."""
        keep = np.array([p < 0 or alive[p] for p in self.poly.tolist()])
        idx = np.nonzero(keep)[0]
        cast = BVHTree.FromPolygons(self.V, self.T[idx].tolist()).ray_cast
        poly = self.poly[idx].tolist()
        cost = {}
        for k, o, d, _f0 in self.rays:
            co, _n, f, _l = cast(o, d)
            if f is None or poly[f] < 0:
                continue
            part = names[poly[f]]
            for _step in range(12):
                co, nn, f, _l = cast(co + d * 1e-3, d)
                if f is None:
                    break
                if poly[f] < 0 or names[poly[f]] != part:
                    if nn.dot(d) > 0.02:
                        cost[(part, k)] = cost.get((part, k), 0.0) + self.step ** 2
                    break
        out = {}
        for (p, _k), a in cost.items():
            out[p] = max(out.get(p, 0.0), a)
        return out


def uncull(ob, kill, grid=320):
    """The faces of `kill` (indexes that the hidden-face cull wants to delete) that may go: not those that close a visible hole."""
    if not ON or not kill:
        return kill
    v = _Views(ob, 0, grid)
    alive = np.ones(v.n_poly, bool)
    alive[list(kill)] = False
    back = set()
    for _again in range(4):
        hole, _seen = v.look(alive)
        new = {f for (f, _k), a in hole.items() if a >= 1.5 * v.step ** 2}
        if not new:
            break
        back |= new
        alive[list(new)] = True
    print(f"[lod-close] cull: {len(back)} of {len(kill)} faces stay, they close a visible hole", flush=True)
    return [f for f in kill if f not in back]


def _count(ob, alive, protect, planar_deg):
    """Triangles of the level after its planar pass."""
    bm = _cut(ob, alive, protect, planar_deg)
    n = sum(len(f.verts) - 2 for f in bm.faces)
    bm.free()
    return n


def _cut(ob, alive, protect, planar_deg=1.0):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    dead = [f for f in bm.faces if not alive[f.index]]
    fixed = {v for f in bm.faces if protect[f.index] for v in f.verts}
    bmesh.ops.delete(bm, geom=dead, context="FACES")
    bm.verts.index_update()
    bm.edges.index_update()
    free = [v for v in bm.verts if v.link_faces and v not in fixed]
    edges = [e for e in bm.edges if not any(v in fixed for v in e.verts)]
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(planar_deg), use_dissolve_boundaries=False, verts=free, edges=edges,
                             delimit={"UV", "SHARP"})
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method="BEAUTY", ngon_method="BEAUTY")
    return bm


def prune(ob, table, prefixes, target, level, protect_prefixes=(), fixed_ids=()):
    """Edit the copy `ob` in place: the level before its collapse. Returns the number of deleted faces. `fixed_ids`: parts that
    the caller rebuilds itself. They stay whole and do not count toward `target`, but the name lists still remove them."""
    own = FAR[level](ob, table, tuple(prefixes or ())) if level in FAR else ()
    built = own is None
    KEPT[:] = own or ()
    if built:
        prefixes, protect_prefixes = (), ()
    pid = np.empty(len(ob.data.polygons), np.int32)
    ob.data.attributes["part"].data.foreach_get("value", pid)
    names = ["" if i < 1 or i > len(table) else table[i - 1] for i in pid.tolist()]
    gone = tuple(prefixes or ())                # a part of PROTECT that the caller's own list names goes with it
    whole = () if built else tuple(protect_prefixes) + tuple(q for q in PROTECT if not (gone and q.startswith(gone)))
    free = _spare_ground(ob, names, protect_prefixes, level) if level > 1 else ()
    protect = np.array([bool(whole) and n.startswith(whole) and n not in free for n in names])
    if level < 2:
        protect |= np.array([n.startswith(THIN) and not (prefixes and n.startswith(tuple(prefixes))) for n in names])
    kept = set(KEPT)
    protect |= np.array([n in kept for n in names])
    if built:                                   # a ceiling shows from the valley, no view of _dirs() looks up
        protect |= np.array([p.normal.z < -0.7 for p in ob.data.polygons])
    if fixed_ids:
        own = np.isin(pid, list(fixed_ids)) & np.array([not (prefixes and n.startswith(tuple(prefixes))) for n in names])
        protect |= own
        target += sum(len(ob.data.polygons[f].vertices) - 2 for f in np.nonzero(own)[0].tolist())
    key = (len(names), tuple(prefixes), int(target), level)
    if key not in _cache:
        v = ("views", level > 1 and bool(CLEAR))
        if v not in _cache or _cache[v].n_poly != len(names):
            _cache[v] = _Views(ob, level)
        _cache[key] = _choose(ob, _cache[v], names, prefixes, protect, target, level)
    alive = _cache[key]
    bm = _cut(ob, alive, protect)
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()
    return int((~alive).sum())


def _spare_ground(ob, names, prefixes, level):
    """Small ground parts (steps, post feet) that the last level may drop. The biggest part of each prefix stays: every
    ground prefix needs its foot on every level."""
    area = {}
    for n, f in zip(names, ob.data.polygons):
        area[n] = area.get(n, 0.0) + f.area
    big = _limits(ob, level)[1]
    free = set()
    for q in prefixes:
        own = sorted((n for n in area if n.startswith(q)), key=area.get)
        free |= {n for n in own[:-1] if area[n] < 4.0 * big}
    return free


def _limits(ob, level):
    """(smallest hole, biggest droppable part) in m2. Level 2 comes on where a pixel covers more the bigger the building is
    (the game's switch rule, for about 500 triangles): a quarter pixel may stay open, a part of three pixels may go."""
    if level < 2:
        return MIN_HOLE[level], BIG
    co = np.array([v.co for v in ob.data.vertices])
    px = float((co.max(0) - co.min(0)).sum()) * 0.57735 / (3 * 500) ** 0.5
    return max(MIN_HOLE[level], 0.25 * px * px), max(BIG, 3.0 * px * px)


def _family(name):
    return re.sub(r"\d+[a-z]*$", "", name)


def _choose(ob, views, names, prefixes, protect, target, level):
    min_hole, big = _limits(ob, level)
    n = len(names)
    dead = np.array([x.startswith(tuple(prefixes)) if prefixes else False for x in names]) & ~protect
    named = dead.copy()
    closing = np.zeros(n, bool)
    dropped = set()
    for turn in range(PASSES):
        for _again in range(3):
            alive = ~dead | closing | protect
            hole, seen = views.look(alive)
            by_part = {}
            for (f, k), a in hole.items():
                by_part[(names[f], k)] = by_part.get((names[f], k), 0.0) + a
            new = {f for (f, k) in hole if by_part[(names[f], k)] >= min_hole and not alive[f]
                   and not names[f].startswith(AIRY)}
            if not new:
                break
            closing[list(new)] = True
        vis = np.zeros(n, bool)
        vis[list({f for f, _k in seen})] = True
        shown = alive & (vis | protect)
        tris = _count(ob, shown, protect, 1.0)
        over = tris - target
        if level < 2 or over <= 0 or turn == PASSES - 1:
            break
        # the least visible parts per triangle go, until about the surplus is gone
        area, size = {}, {}
        for (f, k), a in seen.items():
            area[(names[f], k)] = area.get((names[f], k), 0.0) + a
        for f in np.nonzero(shown & ~protect)[0].tolist():
            if names[f].startswith(CARRY) or any(s in names[f] for s in STAY):
                continue
            size[names[f]] = size.get(names[f], 0) + len(ob.data.polygons[f].vertices) - 2
        best = {}
        for (p, _k), a in area.items():
            best[p] = max(best.get(p, 0.0), a)
        gone, cost = 0, views.behind(shown, names)
        for p in sorted((q for q in size if cost.get(q, 0.0) < 2.0 * min_hole
                         and best.get(q, 0.0) < max(big, FINE * size[q])), key=lambda q: best.get(q, 0.0) / size[q]):
            if gone >= over * 0.7:
                break
            dropped.add(p)
            gone += size[p]
        if not gone:
            break
        out = np.array([x in dropped for x in names]) & ~protect
        dead |= out
        closing &= ~out
    print(f"[lod-close] level {level}: {int(named.sum())} faces by name, {int((closing & shown).sum())} put back over holes, "
          f"{int((alive & ~shown).sum())} unseen, {len(dropped)} small parts out -> {tris} tris (target {target})"
          + (f": {', '.join(sorted(dropped)[:14])}" if dropped else ""), flush=True)
    if over > 0:
        left = {}
        for f in np.nonzero(shown)[0].tolist():
            fam = _family(names[f]) + ("*" if protect[f] else "")
            left[fam] = left.get(fam, 0) + len(ob.data.polygons[f].vertices) - 2
        most = sorted(left, key=left.get, reverse=True)[:30]
        print("[lod-close] over the target, most triangles before the planar pass: "
              + ", ".join(f"{p} {left[p]}" for p in most), flush=True)
    return shown
