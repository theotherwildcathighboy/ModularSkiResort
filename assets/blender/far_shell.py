"""
far_shell.py - the last level of the stations with a barrel roof (lod_close.FAR), built instead of collapsed.

A collapse to 500 triangles pulls the sliced roof across its texture seams and eats the floor. Here the roof, its hoods and the end
frames are drawn again with fewer points on the same curve, and flat parts keep only the faces that show from outside.
Frame: the finished mesh, x across the hall, +y toward the rope side.
"""
import math
from itertools import combinations

import bmesh
from mathutils import Vector

CURVE_TOL = 0.12            # m between the drawn curve and the full one: under a pixel where the level starts
TILES = 3                   # lengths of roof: each draws one slice of the sheet, so its seams stay visible as lines
SIDE = {"n": (-1, 0, 0), "p": (1, 0, 0), "b": (0, -1, 0), "f": (0, 1, 0)}


class Mesh:
    def __init__(self, ob, table):
        self.ob, self.table = ob, table
        self.bm = bmesh.new()
        self.bm.from_mesh(ob.data)
        self.part = self.bm.faces.layers.int["part"]
        self.uv = self.bm.loops.layers.uv.active
        self.bm.normal_update()

    def name(self, f):
        i = f[self.part]
        return self.table[i - 1] if 0 < i <= len(self.table) else ""

    def faces(self, *prefixes):
        return [f for f in self.bm.faces if self.name(f).startswith(prefixes)]

    def drop(self, *prefixes):
        self.kill(self.faces(*prefixes))

    def kill(self, faces):
        bmesh.ops.delete(self.bm, geom=faces, context="FACES")

    def only(self, dirs, *prefixes):
        """Keep the faces that look along one of `dirs`."""
        dirs = [Vector(d) for d in dirs]
        self.kill([f for f in self.faces(*prefixes) if max(f.normal.dot(d) for d in dirs) < 0.7])

    def swatch(self, *prefixes):
        """(uv, part id, material) of a plain spot: the middle of the part's largest face."""
        f = max(self.faces(*prefixes), key=lambda q: q.calc_area())
        c = Vector((0.0, 0.0))
        for lp in f.loops:
            c += lp[self.uv].uv
        return c / len(f.loops), f[self.part], f.material_index

    def quad(self, cos, hint, swatch, uvs=None):
        vs = [self.bm.verts.new(c) for c in cos]
        f = self.bm.faces.new(vs)
        f.normal_update()
        uv, f[self.part], f.material_index = swatch
        ax = max(range(3), key=lambda i: abs(hint[i]))
        a, b = [i for i in range(3) if i != ax]
        for k, lp in enumerate(f.loops):        # a plain spot still needs a direction: neighbors must agree on it
            lp[self.uv].uv = uvs[k] if uvs else uv + Vector((cos[k][a], cos[k][b])) * 1e-4
        if f.normal.dot(Vector(hint)) < 0:
            f.normal_flip()
        return f

    def write(self):
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts[:], dist=0.0005)
        bmesh.ops.delete(self.bm, geom=[v for v in self.bm.verts if not v.link_faces], context="VERTS")
        self.bm.to_mesh(self.ob.data)
        self.bm.free()
        self.ob.data.update()


def _thin(pts, tol):
    """Douglas-Peucker: the indexes to keep."""
    keep = {0, len(pts) - 1}

    def rec(a, b):
        (x0, z0), (x1, z1) = pts[a], pts[b]
        ln = math.hypot(x1 - x0, z1 - z0)
        far, at = tol, None
        for i in range(a + 1, b):
            d = abs((x1 - x0) * (z0 - pts[i][1]) - (x0 - pts[i][0]) * (z1 - z0)) / ln
            if d > far:
                far, at = d, i
        if at is not None:
            keep.add(at)
            rec(a, at)
            rec(at, b)
    mid = len(pts) // 2
    keep.add(mid)
    rec(0, mid)
    rec(mid, len(pts) - 1)
    return sorted(keep | {len(pts) - 1 - i for i in keep})


def roof(M, tol=CURVE_TOL, tiles=TILES):
    """The barrel in `tiles` lengths with its hoods and end frames, on a thinned section."""
    shell = M.faces("roof_shell_")
    zc = min(v.co.z for f in shell for v in f.verts) - 3.0
    first = M.name(shell[0])
    y = [v.co.y for f in shell for v in f.verts]
    ya, yb = min(y), max(y)
    # one slice: per segment of the section the corner texture places at both ends
    sl = [f for f in shell if M.name(f) == first]
    s0, s1 = min(v.co.y for f in sl for v in f.verts), max(v.co.y for f in sl for v in f.verts)
    key = lambda co: (round(co.x, 3), round(co.z, 3))  # noqa: E731
    pts = sorted({key(v.co) for f in sl for v in f.verts}, key=lambda q: math.atan2(q[0], q[1] - zc))
    at = {}
    for f in sl:
        ks = {key(v.co) for v in f.verts}
        seg = tuple(sorted(pts.index(k) for k in ks))
        at[seg] = {(pts.index(key(lp.vert.co)), lp.vert.co.y > (s0 + s1) / 2): lp[M.uv].uv.copy() for lp in f.loops}
    idx = _thin(pts, tol)
    torn = [i for i in range(1, len(pts) - 1)                            # the texture starts again here: a seam of the map
            if (at[(i - 1, i)][(i, False)] - at[(i, i + 1)][(i, False)]).length > 1e-4]
    idx = sorted(set(idx) | {0, 1, len(pts) - 2, len(pts) - 1} | set(torn))          # 1 and -2: the straight foot of the skin
    print(f"[far-shell] section {len(pts)} points -> {len(idx)}, seams at {torn}")
    swatch = (None, shell[0][M.part], shell[0].material_index)
    new = []
    for t in range(tiles):
        y0, y1 = ya + (yb - ya) * t / tiles, ya + (yb - ya) * (t + 1) / tiles
        for a, b in zip(idx, idx[1:]):
            ua, ub = at[(a, a + 1)], at[(b - 1, b)]
            (xa, za), (xb, zb) = pts[a], pts[b]
            new.append(([(xa, y0, za), (xa, y1, za), (xb, y1, zb), (xb, y0, zb)], ((xa + xb) / 2, 0, (za + zb) / 2 - zc), swatch,
                        [ua[(a, False)], ua[(a, True)], ub[(b, True)], ub[(b, False)]]))
    skin = [pts[i] for i in idx[1:-1]]
    for tag, y_end, s in (("nose", yb, 1.0), ("back", ya, -1.0)):
        frame = M.faces(f"endframe_{tag}")
        if not frame:
            continue
        sw = M.swatch(f"endframe_{tag}")
        cloud = [v.co.copy() for f in frame for v in f.verts]
        w = 0.35                                                    # the frame's width

        def ring(inset):
            out = []
            for k, (x, z) in enumerate(skin):
                p, q = skin[max(k - 1, 0)], skin[min(k + 1, len(skin) - 1)]
                n = Vector((q[1] - p[1], -(q[0] - p[0]))).normalized()                    # inward
                n = n if n.dot(Vector((x, z - zc))) < 0 else -n
                t = Vector((x, z)) + n * inset
                near = min(cloud, key=lambda c: (c.x - t.x) ** 2 + (c.z - t.y) ** 2)
                ys = [c.y for c in cloud if (c.x - near.x) ** 2 + (c.z - near.z) ** 2 < 1e-4]
                out.append(Vector((near.x if inset else x, max(ys) if s > 0 else min(ys), near.z if inset else z)))
            return out
        ro, ri = ring(0.0), ring(w)
        hood = f"hood_{tag}"
        if M.faces(hood):
            hs = M.swatch(hood)
            for a, b in zip(ro, ro[1:]):
                if (a - Vector((a.x, y_end, a.z))).length < 0.01:
                    continue
                m = (a + b) / 2
                new.append(([(a.x, y_end, a.z), a, b, (b.x, y_end, b.z)], (m.x, 0, m.z - zc), hs, None))
        for a, b, c, d in zip(ro, ro[1:], ri[1:], ri):
            new.append(([a, b, c, d], (0, s, 0), sw, None))
        low = min(c.z for c in cloud)
        legs = low < ro[0].z - 0.2                                  # the frame runs down beside the band
        for a, d, e in ((ro[0], ri[0], -1), (ro[-1], ri[-1], 1)):
            if legs:
                new.append(([a, d, (d.x, d.y, low), (a.x, a.y, low)], (0, s, 0), sw, None))
        glass = M.faces(f"endglass_{tag}")
        if glass:
            gs = M.swatch(f"endglass_{tag}")
            foot = min(v.co.z for f in glass for v in f.verts)
            top = [q for q in ri if q.z > foot]
            ends = []
            for q, below in ((top[0], ri[ri.index(top[0]) - 1] if ri[0] is not top[0] else None),
                             (top[-1], ri[ri.index(top[-1]) + 1] if ri[-1] is not top[-1] else None)):
                ends.append(q.lerp(below, (q.z - foot) / (q.z - below.z)) if below else Vector((q.x, q.y, foot)))
            if foot - low < 0.5:                                    # the lower rail of the ring
                new.append(([Vector((ro[0].x, ro[0].y, low)), Vector((ro[-1].x, ro[-1].y, low)), ends[1], ends[0]],
                            (0, s, 0), sw, None))
            c = (ends[0] + ends[1]) / 2
            top = [ends[0]] + top + [ends[1]]
            for a, b in zip(top, top[1:]):
                if (a - b).length > 0.02:
                    new.append(([c, a, b], (0, s, 0), gs, None))
    M.drop("roof_shell_", "hood_", "endframe_", "endglass_", "ledgeback_", "endmull_", "skinrib_", "rooflining")
    for cos, hint, sw, uvs in new:
        M.quad(cos, hint, sw, uvs)


def corners(M, name, reach=0.45):
    """Rounded corners of a wall's openings as one slanted edge: chains of points closer than `reach` keep their two ends."""
    faces = M.faces(name)
    verts = {v for f in faces for v in f.verts}
    pts = {}
    for v in verts:
        if v.co.z > 0.05:
            pts.setdefault((round(v.co.x, 3), round(v.co.z, 3)), []).append(v)
    link = {k: set() for k in pts}
    lookup = {v: k for k, vs in pts.items() for v in vs}
    for f in faces:
        for e in f.edges:
            a, b = (lookup.get(v) for v in e.verts)
            if a and b and a != b and math.dist(a, b) < reach:
                link[a].add(b)
                link[b].add(a)
    done, moves = set(), {}
    for k in sorted(pts):
        if k in done or not link[k]:
            continue
        chain, todo = [], [k]
        while todo:
            q = todo.pop()
            if q not in done:
                done.add(q)
                chain.append(q)
                todo += sorted(link[q])
        if len(chain) < 3:
            continue
        a, b = max(((p, q) for p in chain for q in chain), key=lambda c: math.dist(*c))
        for q in chain:
            moves[q] = a if math.dist(q, a) <= math.dist(q, b) else b
    target = {}
    for q, to in moves.items():
        for v in pts[q]:
            ends = [w for w in pts[to] if abs(w.co.y - v.co.y) < 0.02]
            if ends and ends[0] is not v:
                target[v] = ends[0]
    bmesh.ops.weld_verts(M.bm, targetmap=target)


def sheet(M, name, planes):
    """One plain face per wall in place of the many dark ones behind the panes. planes: (corners, direction)."""
    if M.faces(name):
        sw = M.swatch(name)
        M.drop(name)
        for cos, hint in planes:
            M.quad(cos, hint, sw)


def block(M, name, dirs=((-1, 0, 0), (1, 0, 0), (0, -1, 0), (0, 1, 0), (0, 0, 1))):
    """A plain box for a part with bevels: each side keeps the texture of the part's largest face that looks there."""
    faces = M.faces(name)
    if not faces:
        return
    lo, hi = box(M, name)
    new = []
    for d in dirs:
        ax = next(i for i in range(3) if d[i])
        u, v = [i for i in range(3) if i != ax]
        side = [f for f in faces if f.normal.dot(Vector(d)) > 0.95]
        if not side:
            continue
        big = max(side, key=lambda f: f.calc_area())
        co = [(lp.vert.co[u], lp.vert.co[v], lp[M.uv].uv.copy()) for lp in big.loops]
        # the three corners that span the most
        (a0, b0, t0), (a1, b1, t1), (a2, b2, t2) = max(combinations(co, 3), key=lambda q: abs(
            (q[1][0] - q[0][0]) * (q[2][1] - q[0][1]) - (q[2][0] - q[0][0]) * (q[1][1] - q[0][1])))
        det = (a1 - a0) * (b2 - b0) - (a2 - a0) * (b1 - b0)
        cos, uvs = [], []
        for p, q in ((lo[u], lo[v]), (hi[u], lo[v]), (hi[u], hi[v]), (lo[u], hi[v])):
            c = [0.0] * 3
            c[ax], c[u], c[v] = (hi if d[ax] > 0 else lo)[ax], p, q
            s = ((p - a0) * (b2 - b0) - (a2 - a0) * (q - b0)) / det
            t = ((a1 - a0) * (q - b0) - (p - a0) * (b1 - b0)) / det
            cos.append(c)
            uvs.append(t0 + (t1 - t0) * s + (t2 - t0) * t)
        new.append((cos, d, (None, big[M.part], big.material_index), uvs))
    M.kill(faces)
    for q in new:
        M.quad(*q)


def box(M, *prefixes):
    vs = [v.co for f in M.faces(*prefixes) for v in f.verts]
    return [min(c[i] for c in vs) for i in range(3)], [max(c[i] for c in vs) for i in range(3)]


def gondola(ob, table, _gone=()):
    """The glass hall: its walls and floors, the light frame lines on the glass, the shell."""
    M = Mesh(ob, table)
    roof(M)
    corners(M, "wall_nose")
    _lo, (wx, y1, zt) = box(M, "wall_nose")
    y0 = box(M, "wall_back")[0][1]
    zb = box(M, "coping_")[0][2]
    xi = wx - 0.04
    sheet(M, "paneback", [([(s * xi, y0, zb), (s * xi, y1, zb), (s * xi, y1, zt), (s * xi, y0, zt)], (-s, 0, 0)) for s in (-1, 1)])
    for tag, d in SIDE.items():
        if tag == "f":
            continue
        M.only([d], f"mull_{tag}", f"transom_{tag}", f"mull_cf{tag}", f"mull_cb{tag}")
        M.only([d, (0, 0, 1)], f"coping_{'back' if tag == 'b' else tag}")
        M.only([d], f"door_{tag}_leaf", f"door_opr{tag}_leaf")
    M.only([SIDE["f"]], "mull_f", "spandrel_nose", "ringbeam_nose")
    M.only([SIDE["n"], SIDE["p"], (0, 0, 1)], "canopy_")
    M.only([(0, 0, 1)], "apron_", "platf_m", "floor_")
    M.only([(0, 0, 1), (0, -1, 0)], "pstripe_m")
    M.drop(*GONDOLA_GONE)
    M.kill([f for f in M.bm.faces if M.name(f) in ("ringbeam_n", "ringbeam_p") and f.normal.y < 0.7])      # their front closes the corner
    M.write()


GONDOLA_GONE = ("bolt_", "clamp_", "drip_", "kick_", "post_", "rail_", "lrung_", "lrail_", "lstand_", "hatch_", "tyre", "detrail_", "railhang_",
                "sheave", "spoke_", "wheelhub", "wheelrope", "haulrope_", "drive_", "tension_", "lamp_", "wx", "comm", "cabinet_", "insul_",
                "gatebox_", "guideframe_", "portalframe_", "opr", "door_opr_", "door_oprb_jamb", "door_oprb_head", "door_oprb_handle",
                "door_oprb_kick", "door_n_frame", "door_p_frame", "door_n_stile", "door_p_stile", "door_n_bar", "door_p_bar", "doorpost_",
                "doorhead_", "stepback_", "awning", "canopyrod_", "grate_", "dkbeam_", "stringer_", "stread_", "stpost", "lfoot_", "board_",
                "label_", "platf_n", "platf_p", "pstripe_n", "pstripe_p", "batten_", "belt_", "ringbeam_back",
                "ceil_", "stepb", "outrig_", "snowguard_", "ladder", "lcage")


def detachable(ob, table, _gone=()):
    """The open station: deck, two legs, the closed band, the huts, the shell."""
    M = Mesh(ob, table)
    lo, hi = box(M, "bandfoot_")                                   # the ceiling runs out to the band
    sw = M.swatch("soffit_")
    roof(M)
    M.drop(*GONDOLA_GONE, "beam_", "winframe_", "stovepipe", "maze_", "gate_", "carpet_", "stripe_", "chev_", "ceil_", "flange_",
           "legfin_", "spine_", "hutcorner_", "cabmull_", "doorlite_", "sill_", "door_", "bandlining_", "soffit_", "undrail_")
    M.only([SIDE["p"]], "band_p_", "band_upp")
    M.only([SIDE["n"]], "band_n_", "band_upn")
    M.only([SIDE["b"]], "band_back", "bandfoot_back")
    M.only([SIDE["f"]], "band_nose_", "bandfoot_nose_")
    a, b = box(M, "band_nose_")                                    # dark behind the openings of the nose
    s = SIDE["f"][1]
    y = (b if s > 0 else a)[1] - 0.6 * s
    M.quad([(a[0], y, a[2]), (b[0], y, a[2]), (b[0], y, b[2]), (a[0], y, b[2])], SIDE["f"], sw)
    M.only([SIDE["p"]], "bandfoot_p")
    M.only([SIDE["n"]], "bandfoot_n")
    z = min(v.co.z for f in M.faces("bandfoot_p") for v in f.verts if v.co.x > hi[0] - 0.02)      # where the sides end now
    M.quad([(lo[0], lo[1], z), (hi[0], lo[1], z), (hi[0], hi[1], z), (lo[0], hi[1], z)], (0, 0, -1), sw)
    for name in ("plinth_f", "plinth_r", "cab_walls", "engroom_walls", "cabroof", "engroof", "opbase"):
        block(M, name)
    for name in ("pad_f", "pad_r"):
        block(M, name, tuple(SIDE.values()))
    for name in ("crosshead_f", "crosshead_r"):
        block(M, name, ((-1, 0, 0), (1, 0, 0), (0, -1, 0), (0, 1, 0), (0, 0, -1)))
        top = box(M, name)[1][2]
        for v in {v for f in M.faces(name) for v in f.verts if v.co.z > top - 0.01}:
            v.co.z = z
    M.write()


def fixed_grip(ob, table, _gone=()):
    """The operator's hut keeps its roof: without it the level shows the dark top of the walls. The top's wheel is a flat drum of
    eight sides on its column: without it the column stands alone. It counts as the column, so it does not turn."""
    M = Mesh(ob, table)
    if M.faces("column") and M.faces("sheave_bull_rim"):
        lo, hi = map(Vector, box(M, "sheave_bull_rim"))
        uv, _part, _mat = M.swatch("sheave_bull_rim")
        sw = (uv, *M.swatch("column")[1:])
        c, r = (lo + hi) / 2, (hi.x - lo.x) / 2
        ring = [(c.x + r * math.cos(a), c.y + r * math.sin(a)) for a in (math.pi / 8 * (2 * k + 1) for k in range(8))]
        for z, up in ((hi.z, 1), (lo.z, -1)):
            for k in (1, 3, 5):
                M.quad([(*ring[j], z) for j in (0, k, k + 1, k + 2)], (0, 0, up), sw)
        for k in range(8):
            (ax, ay), (bx, by) = ring[k], ring[(k + 1) % 8]
            M.quad([(ax, ay, lo.z), (bx, by, lo.z), (bx, by, hi.z), (ax, ay, hi.z)], (ax + bx - 2 * c.x, ay + by - 2 * c.y, 0), sw)
        M.drop("sheave_bull_rim")
    M.write()
    return tuple(n for n in table if n.startswith(("hutroof", "column")))
