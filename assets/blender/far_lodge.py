"""
far_lodge.py - parts of a lodge that the far levels draw in a simple form (lod_close.FAR) instead of losing one half of them.

A part and what holds it belong together: a flag and its pole, a dormer's pane and its walls, a porch roof and its posts, water and
the paving around it. The delete lists take one half by name, and the collapse eats the other. These parts are drawn here with a few
faces each, and the collapse leaves them alone.
"""
import math

from mathutils import Vector

import far_shell

POSTS = ("col_ueg", "col_pc", "col_decklanding", "col_tland", "col_porch", "gazebocol_")      # what carries a roof or a landing
RAMPS = ("stair_s_treads", "stair_deck_treads", "stair_terr_treads")                  # a flight of treads as one slope
SLABS = ("deck_pool", "deck_w", "deck_s0", "deck_s1", "deck_landing", "deck_tland")   # paving: the top face only
PIPES = ("main_wall", "main_bend", "main_drop")                     # the pump house's main pipe, as boxes
SHEETS = (("water_", 0.30, 0.10), ("clock_", 0.12, 0.0))            # one plain face: (prefix, corner tolerance in m, m above the slab)
KEEP = ("dormer_",)                                                 # walls with a pane that stay on the last level
UP = Vector((0.0, 0.0, 1.0))


def _outline(M, faces):
    """The outer loop of flat faces that hang together: [(point, uv)]. Openings in them are gone."""
    key = lambda c: (round(c.x, 3), round(c.y, 3), round(c.z, 3))  # noqa: E731
    step, uv = {}, {}
    for f in faces:
        ks = [key(lp.vert.co) for lp in f.loops]
        for lp, k in zip(f.loops, ks):
            uv[k] = lp[M.uv].uv.copy()
        for a, b in zip(ks, ks[1:] + ks[:1]):
            step[(a, b)] = step.get((a, b), 0) + 1
    border = {a: b for a, b in step if (b, a) not in step}
    best, size = [], 0.0
    while border:
        start = at = next(iter(border))
        loop = []
        while at in border:
            loop.append(at)
            at = border.pop(at)
        area = sum((Vector(a).cross(Vector(b)) for a, b in zip(loop, loop[1:] + loop[:1])), Vector()).length / 2
        if at == start and area > size:
            best, size = loop, area
    return [(Vector(k), uv[k]) for k in best]


def _thin(loop, tol):
    """Fewer corners on the same outline: a corner goes while the line without it stays within tol."""
    pts = list(loop)
    while len(pts) > 4:
        off = []
        for i, (p, _uv) in enumerate(pts):
            a, b = pts[i - 1][0], pts[(i + 1) % len(pts)][0]
            ln = (b - a).length
            off.append(((p - a).cross(b - a).length / ln if ln > 1e-6 else 0.0, i))
        d, i = min(off)
        if d > tol:
            break
        pts.pop(i)
    return pts


def _solid(M, name):
    """A wall without its window openings: the panes of this level lie in front of it (far_panes.OUT)."""
    planes = {}
    for f in M.faces(name):
        n = f.normal
        if abs(n.z) < 0.05:
            planes.setdefault((round(n.x, 1), round(n.y, 1), round(f.calc_center_median().dot(n), 2)), []).append(f)
    for group in planes.values():
        for own in _islands(group):
            loop = _outline(M, own)
            if not loop:
                continue
            loop = _thin(loop, 0.01)
            pts = [p for p, _uv in loop]
            area = sum((a.cross(b) for a, b in zip(pts, pts[1:] + pts[:1])), Vector()).length / 2
            if len(loop) - 2 < sum(len(f.verts) - 2 for f in own) and area > 0.99 * sum(f.calc_area() for f in own):
                sw, d = (None, own[0][M.part], own[0].material_index), own[0].normal.copy()
                M.kill(own)
                _face(M, loop, d, sw)


def _face(M, loop, hint, swatch):
    M.quad([p for p, _uv in loop], hint, swatch, [uv for _p, uv in loop])


def _look(M, name):
    """The direction of a part's largest face."""
    return max(M.faces(name), key=lambda f: f.calc_area()).normal.copy()


def _sheet(M, name, tol, lift):
    faces = M.faces(name)
    d = _look(M, name)
    sw = M.swatch(name)
    loop = _thin(_outline(M, [f for f in faces if f.normal.dot(d) > 0.95]), tol)
    if name.startswith("water_"):
        slab = M.faces("deck_pool")
        z = max(v.co.z for f in slab for v in f.verts) + lift if slab else loop[0][0].z
        rim = M.faces("poolcope_" + name[6:])
        low = min(p.z for p, _uv in loop)
        top = max([z] + [v.co.z for f in rim for v in f.verts]) if low >= z - lift else z
        loop = [(Vector((p.x, p.y, top)), uv) for p, uv in loop]
    M.kill(faces)
    _face(M, loop, d, sw)


def _box(M, name, inset=0.0):
    """The part as five plain faces."""
    lo, hi = far_shell.box(M, name)
    lo, hi = [lo[0] + inset, lo[1] + inset, lo[2]], [hi[0] - inset, hi[1] - inset, hi[2]]
    sw = M.swatch(name)
    M.kill(M.faces(name))
    for i in range(3):
        for d in (lo, hi) if i < 2 else (hi,):
            j, k = [q for q in range(3) if q != i]
            cos = []
            for a, b in ((lo, lo), (hi, lo), (hi, hi), (lo, hi)):
                c = [0.0] * 3
                c[i], c[j], c[k] = d[i], a[j], b[k]
                cos.append(c)
            M.quad(cos, [(1.0 if d is hi else -1.0) if q == i else 0.0 for q in range(3)], sw)


def _islands(faces):
    """The loose pieces of one part."""
    todo, out = set(faces), []
    while todo:
        stack, own = [todo.pop()], []
        while stack:
            f = stack.pop()
            own.append(f)
            near = {g for v in f.verts for g in v.link_faces} & todo
            todo -= near
            stack += near
        out.append(own)
    return out


def _post(M, name):
    boxes = {}
    for own in _islands(M.faces(name)):                              # the pieces of one post (shaft, cap, foot) overlap from above
        co = [v.co for f in own for v in f.verts]
        lo, hi = ([fn(c[i] for c in co) for i in range(3)] for fn in (min, max))
        at = next((k for k in boxes if math.dist(k, ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2)) < 0.4), None)
        if at:
            lo, hi = [min(a, b) for a, b in zip(lo, boxes[at][0])], [max(a, b) for a, b in zip(hi, boxes[at][1])]
        boxes[at or ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2)] = (lo, hi)
    z0 = min(lo[2] for lo, _hi in boxes.values())
    pier = [n for n in M.table if n == "pier_" + name[len("col_"):] and M.faces(n)]
    z0 = far_shell.box(M, pier[0])[0][2] if pier else z0             # down to the ground: the stone under it leaves
    sw = M.swatch(name)
    M.kill(M.faces(name))
    for (x0, y0, _z), (x1, y1, z1) in boxes.values():
        for a, b, d in (((x0, y0), (x1, y0), (0, -1, 0)), ((x0, y1), (x1, y1), (0, 1, 0)), ((x0, y0), (x0, y1), (-1, 0, 0)),
                        ((x1, y0), (x1, y1), (1, 0, 0))):
            M.quad([(*a, z0), (*b, z0), (*b, z1), (*a, z1)], d, sw)


def _chimney(M, name, cap):
    """Four sides up to the cap's top edge, and the cap's top. A stack that gets wider below keeps its own sides."""
    lo, hi = far_shell.box(M, name)
    z1, top = hi[2], far_shell.box(M, cap)[1][2]
    sw = M.swatch(cap)
    M.kill(M.faces(cap))
    head = [v.co for f in M.faces(name) for v in f.verts if v.co.z > z1 - 0.01]
    x0, x1, y0, y1 = min(c.x for c in head), max(c.x for c in head), min(c.y for c in head), max(c.y for c in head)
    if x0 - lo[0] < 0.05 and hi[0] - x1 < 0.05 and y0 - lo[1] < 0.05 and hi[1] - y1 < 0.05:
        far_shell.block(M, name, tuple(far_shell.SIDE.values()))
    for v in {v for f in M.faces(name) for v in f.verts if v.co.z > z1 - 0.01}:
        v.co.z = top
    M.quad([(x0, y0, top), (x1, y0, top), (x1, y1, top), (x0, y1, top)], UP, sw)


def _pole(M, name):
    """A flag's pole with three sides."""
    lo, hi = far_shell.box(M, name)
    low = [v.co for f in M.faces(name) for v in f.verts]
    foot = [c for c in low if c.z < lo[2] + 0.1]
    cx, cy = (sum(c[i] for c in foot) / len(foot) for i in (0, 1))
    sw = M.swatch(name)
    M.kill(M.faces(name))
    ring = [(cx + 0.06 * math.cos(a), cy + 0.06 * math.sin(a)) for a in (math.radians(90 + 120 * k) for k in range(3))]
    for a, b in zip(ring, ring[1:] + ring[:1]):
        M.quad([(*a, lo[2]), (*b, lo[2]), (*b, hi[2]), (*a, hi[2])], ((a[0] + b[0]) / 2 - cx, (a[1] + b[1]) / 2 - cy, 0), sw)


def _cloth(M, name):
    """A flag's cloth as two flat faces back to back, in the color of its middle."""
    faces = M.faces(name)
    d = _look(M, name)
    mid = sum((f.calc_center_median() for f in faces), Vector()) / len(faces)
    f = min(faces, key=lambda q: (q.calc_center_median() - mid).length - 0.5 * abs(q.normal.dot(d)))
    sw = (sum((lp[M.uv].uv for lp in f.loops), Vector((0.0, 0.0))) / len(f.loops), f[M.part], f.material_index)
    side = d.cross(UP).normalized()
    new = []
    for s in (1.0, -1.0):
        co = [v.co for f in faces if f.normal.dot(d) * s > 0.3 for v in f.verts]
        if co:
            ends = [max(co, key=lambda c: a * c.dot(side) + b * c.z) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            new.append(([c + d * s * 0.01 for c in ends], d * s, sw))
    M.kill(faces)
    for q in new:
        M.quad(*q)


def _ramp(M, name):
    faces = [f for f in M.faces(name) if f.normal.z > 0.9]
    sw = M.swatch(name)
    low, high = (pick(faces, key=lambda f: f.calc_center_median().z) for pick in (min, max))
    run = high.calc_center_median() - low.calc_center_median()
    run.z = 0.0
    run.normalize()
    side = run.cross(UP)
    ends = []
    for f, s in ((low, -1.0), (high, 1.0)):
        co = [v.co.copy() for v in f.verts]
        ends += [max(co, key=lambda c: s * c.dot(run) * 10 + t * c.dot(side)) for t in (-1.0 * s, 1.0 * s)]
    M.kill(M.faces(name))
    a, b, c, d = ends
    M.quad([a, b, c, d], UP, sw)


def _dormer(M, tag):
    front = f"dormer_{tag}_front"
    d = _look(M, front)
    M.only([d], front, f"dormer_{tag}_gable")
    faces = M.faces(front)
    loop = _outline(M, faces)
    sw = M.swatch(front)
    side = d.cross(UP).normalized()
    ends = [max(loop, key=lambda q: a * q[0].dot(side) + b * q[0].z) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    M.kill(faces)
    _face(M, ends, d, sw)
    mid = sum((p for p, _uv in ends), Vector()) / 4
    for k in (0, 1):
        cheek = f"dormer_{tag}_cheek{k}"
        if M.faces(cheek):
            c = max(M.faces(cheek), key=lambda f: f.calc_area()).calc_center_median() - mid
            out = side if c.dot(side) > 0 else -side
            M.kill([f for f in M.faces(cheek) if f.normal.dot(out) < 0.7])
    for name in [n for n in M.table if n.startswith(f"dormerroof_dormer{tag}") and n[len(f"dormerroof_dormer{tag}"):] in ("0", "1")]:
        M.kill([f for f in M.faces(name) if f.normal.z < 0.4])


def far(level):
    """The callable for lod_close.FAR[level]."""
    def build(ob, table, gone):
        M = far_shell.Mesh(ob, table)
        have = {M.name(f) for f in M.bm.faces}
        kept = []

        def draw(fn, name, *args):
            fn(M, name, *args)
            kept.append(name)
        for name in sorted(n for n in have if n.startswith("flagpanel_") and not n.startswith(gone)):
            pole = "flag_" + name[len("flagpanel_"):]
            if pole in have:
                draw(_pole, pole)
            if level > 1:
                draw(_cloth, name)
        if level < 2:
            for name in sorted(n for n in have if n.startswith("chimhat_")):      # its thin legs leave: the hood becomes a box
                draw(_box, name, 0.15)
        if level > 1:
            for name in sorted(n for n in have if n.startswith("wall_")):
                _solid(M, name)
            for name in sorted(n for n in have if n.startswith("dormer_") and n.endswith("_front")):
                tag = name[len("dormer_"):-len("_front")]
                _dormer(M, tag)
                kept += [n for n in have if n.startswith((f"dormer_{tag}_", f"dormerroof_dormer{tag}"))]
            for cap in sorted(n for n in have if n.startswith("chimcap_")):
                shaft = next((n for n in ("chim_" + cap[8:] + "top", "chim_" + cap[8:]) if n in have), None)
                if shaft:
                    draw(_chimney, shaft, cap)
            for name in sorted(have):
                for prefix, tol, lift in SHEETS:
                    if name.startswith(prefix) and name.endswith(("_face", "main", "t0", "t1")):
                        draw(_sheet, name, tol, lift)
                if name.startswith(POSTS):
                    draw(_post, name)
                if name in PIPES:
                    draw(_box, name)
                if name.startswith(RAMPS):
                    draw(_ramp, name)
                if name.startswith(SLABS):
                    draw(lambda M, n: far_shell.block(M, n, ((0, 0, 1),)), name)
        n = sum(len(f.verts) - 2 for f in M.bm.faces if M.name(f) in set(kept))
        M.write()
        print(f"[far-lodge] level {level}: {len(kept)} parts drawn simply, {n} tris", flush=True)
        return tuple(kept)
    return build
