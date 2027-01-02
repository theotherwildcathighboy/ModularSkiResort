"""
ski_bus_station_ground.py - the ground of the Ski Bus Station as an object of its own: mesh, textures and FBX files.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/ski_bus_station_ground.py -- \
            --out <scratch folder> [--tex 4096] [--ao-samples 32] [--mesh-only]

Why its own object: the game keeps one snow value per object. The code holds this one at zero, so the lot is plowed while the roofs of
the station (ski_bus_station.py) keep their snow.

- The slab: asphalt over the whole driving area, S.FLUSH over the lot. Its edge slopes down to LOW, under the terrain, so it is closed
  and shows no step. The two back corners and the bed behind bay 4 stay open: there the city's own ground shows, snow banks in winter.
- The islands with their curbs and ramps stand in holes of the slab.
- All paint is color in the texture: the red walk with its zebra, stop lines, bay numbers, lane lines, arrows, warning strips. It has no
  height and no edge. The game's own lines cannot draw here: a static object that is no building gets the decal layer Other.
- One texture seen from above, the same scale everywhere (PPM at 4096). The drops of the curbs lie in strips beside it.
- LOD1 and LOD2 come from the same outlines, not from a reduction: no level can open a gap.

Frame and plan: ski_bus_station.py. The build never writes under assets/import: check the result first, then copy the folder.
"""
import argparse
import json
import math
import os
import sys
import time
from dataclasses import replace

import bpy
import numpy as np
from mathutils import Vector
from mathutils.geometry import delaunay_2d_cdt

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import ski_bus_station as S      # noqa: E402
import cs2_bake                  # noqa: E402
import cs2_compose               # noqa: E402
import cs2_validate              # noqa: E402

D, K, C = S.D, S.K, S.C
cs2_asset, cs2_uv, welcome_sign = S.cs2_asset, S.cs2_uv, S.welcome_sign

NAME, PREFAB = "SkiBusStationGroundA", "SkiBusStationGround"
CAPS = (450, 230, 170)                       # triangles per level
LOW = -0.04                                  # the outer edge of the slab: under the lowest terrain (3.1 cm under the building's zero)
PPM = 96.0                                   # px per meter at 4096: 40 m = 3,840 px, 256 px stay for the lap at the street and the curb strips
STRIP_V, STRIP_H = 3840 + 44, 36             # first strip and the distance of the strips, px at 4096
AO_SAMPLES = 32

# ---- outlines (y, d) -----------------------------------------------------------------------------------------------------------------
E_, SIDE = 19.95, 0.40                       # half width of the slab, width of its slope at the sides
#: At the street the slab goes on LAP past the lot and dives under the sidewalk there: a slope that ends inside the lot leaves a strip of
#: snow across both entrances. At the lot line it is still 3.7 cm high, over the highest terrain
LAP, FRONT = 0.30, 0.35
#: the slab's outer edge with the width of the slope behind each edge. The gaps at the back are S.GRASS: two corners and the bed behind bay 4
OUTER = [((-E_, -LAP), FRONT), ((E_, -LAP), SIDE), ((E_, 35.4), SIDE), ((17.2, 35.6), SIDE), ((15.2, 37.4), SIDE),
         ((14.2, E_ * 2 + 0.05), 0.20), ((7.5, E_ * 2 + 0.05), 0.20), ((7.5, 37.45), 0.20), ((1.6, 37.45), 0.20), ((0.6, 38.2), 0.20), ((0.6, E_ * 2 + 0.05), 0.20),
         ((-14.0, E_ * 2 + 0.05), SIDE), ((-15.5, 38.6), SIDE), ((-17.6, 36.4), SIDE), ((-E_, 36.4), SIDE)]

# ---- paint ---------------------------------------------------------------------------------------------------------------------------
#: sRGB. ASPHALT was measured in the game: Pavement Surface 01 beside our walk and warning strips, whose colors are known
ASPHALT, PAINT, RED, WARN = (0.248, 0.246, 0.232), (0.80, 0.80, 0.78), (0.47, 0.175, 0.125), (0.40, 0.39, 0.375)
ROUND = 0.03                                 # the round edge of a curb stone, in the mesh at LOD0
RIM_W = 0.30                                 # the pale curb stones around an island
LINE_W = 0.15
EDGE_LINES = [(-19.25, 1.2, 35.0), (19.25, 1.2, 35.0)]                       # y, from d, to d
DASHES = [(-15.2, 13.0, 36.0), (14.0, 10.5, 35.0)]
DASH, DASH_GAP = 2.0, 4.1                    # as the game draws its car lane line (measured in sum2)
ARROWS = [(S.LANE_IN_Y, 5.4, 1), (S.LANE_IN_Y, 25.4, 1), (S.LANE_OUT_Y, 24.6, -1), (S.LANE_OUT_Y, 4.6, -1)]       # y, d, +1 = into the lot
WALK0, WALK1 = S.WALK_Y - S.WALK_W / 2, S.WALK_Y + S.WALK_W / 2

for _k in ("pad_concrete", "pad_edge"):
    if _k not in K.BLDG_MATERIALS:
        raise RuntimeError(f"the family has no material {_k}")


def inset(ring):
    """The slab's flat part: every edge of OUTER moved in by the width of its slope. Two edges in one line get a small jog."""
    P = [Vector((y, d)) for (y, d), _w in ring]
    n, out = len(P), []
    area = sum(a.x * b.y - b.x * a.y for a, b in zip(P, P[1:] + P[:1]))
    side = 1.0 if area > 0 else -1.0
    for i in range(n):
        a, b, c, w0, w1 = P[i - 1], P[i], P[(i + 1) % n], ring[i - 1][1], ring[i][1]
        e0, e1 = (b - a).normalized(), (c - b).normalized()
        n0, n1 = Vector((-e0.y, e0.x)) * side, Vector((-e1.y, e1.x)) * side
        det = e0.x * e1.y - e0.y * e1.x
        if abs(det) < 1e-6:
            out += [b + n0 * w0, b + n1 * w1]
            continue
        p, q = b + n0 * w0, b + n1 * w1
        t = ((q - p).x * e1.y - (q - p).y * e1.x) / det
        out.append(p + e0 * t)
    return [(p.x, p.y) for p in out]


def on_line(y, p, q):
    return p[1] + (q[1] - p[1]) * (y - p[0]) / (q[0] - p[0])


def islands():
    """[(name, outline [(y, d, z)], walking face [(y, d)], ramps [([(y, d, z)], paint)])]. The outline runs around island and ramp, z = its top."""
    A, B, z, f = S.DROP_A, S.DROP_B, S.SLAB, S.FLUSH
    p, q, r, s, t = S.PLAZA[10:15]
    low = (q, r, s)
    out = [("plaza", [(y, d, f if (y, d) in low else z) for y, d in S.PLAZA], S.PLAZA_TOP,
            [[(*A, z), (*q, f), (*r, f)], [(*A, z), (*r, f), (*B, z)], [(*B, z), (*r, f), (*s, f)], [(*p, z), (*q, f), (*A, z)], [(*B, z), (*s, f), (*t, z)]])]
    y0, y1 = S.RAMP_Y
    at = lambda y: next(on_line(y, a, b) for a, b in zip(S.PLATFORM[5:], S.PLATFORM[6:]) if a[0] <= y <= b[0])
    for k in range(1, S.BAYS):
        c = S.curb_d(k)
        top = [(y, c + d) for y, d in S.PLATFORM[:7]] + [(y0, c + at(y0)), (y0, c - 3.0)]
        foot = [(y1, c + at(y1), f), (y1, c - 3.0, f)]
        out.append((f"p{k}", [(y, d, z) for y, d in top[:-1]] + foot + [(*top[-1], z)], top, [[(*top[-2], z), *foot, (*top[-1], z)]]))
    return out


THIN = (0.0, 0.10, 0.60)                     # m, per level


def thin(ring, keep, tol):
    """A far level's outline: points that lie closer than tol to the line of their neighbors go, one after the other."""
    P = list(ring)
    while len(P) > 4:
        best = None
        for i, p in enumerate(P):
            if p[:2] in keep:
                continue
            a, b = Vector(P[i - 1][:2]), Vector(P[(i + 1) % len(P)][:2])
            e = (b - a).normalized()
            w = Vector(p[:2]) - a
            off = abs(e.x * w.y - e.y * w.x)
            if off < tol and (best is None or off < best[0]):
                best = off, i
        if best is None:
            return P
        P.pop(best[1])
    return P


def rounded(top, ramp):
    """{point of a walking face: the point where its flat part starts}. A curb stone has a round edge of ROUND; it runs out to nothing at a ramp."""
    P = [Vector(p) for p in top]
    side = 1.0 if sum(a.x * b.y - b.x * a.y for a, b in zip(P, P[1:] + P[:1])) > 0 else -1.0
    out = {}
    for i, b in enumerate(P):
        e0, e1 = (b - P[i - 1]).normalized(), (P[(i + 1) % len(P)] - b).normalized()
        n0, n1 = Vector((-e0.y, e0.x)) * side, Vector((-e1.y, e1.x)) * side
        m = (n0 + n1).normalized()
        q = b + m * (ROUND / max(m.dot(n0), 0.4))
        out[top[i]] = top[i] if top[i] in ramp else (q.x, q.y)
    return out


def inside(p, ring):
    x, y, hit = p[0], p[1], False
    for a, b in zip(ring, list(ring[1:]) + [ring[0]]):
        if (a[1] > y) != (b[1] > y) and x < (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) + a[0]:
            hit = not hit
    return hit


def slab_faces(holes, level):
    """The asphalt as triangles [(y, d, z) x 3]: flat inside, sloped at the edge, open where an island stands. LOD2 is one flat outline."""
    outer, flat = [p for p, _w in OUTER], inset(OUTER)
    if level == 2:
        outer, flat, holes = [p for p, _w in OUTER], None, []
    V, E = [], []
    for ring in ([outer, flat, *holes] if flat else [outer]):
        n = len(V)
        V += [Vector(p[:2]) for p in ring]
        E += [(n + i, n + (i + 1) % len(ring)) for i in range(len(ring))]
    v, _e, F = delaunay_2d_cdt(V, E, [], 0, 1e-4)[:3]
    edge = {(round(a, 3), round(b, 3)) for a, b in outer}
    z = [LOW if flat and (round(p.x, 3), round(p.y, 3)) in edge else S.FLUSH for p in v]
    out = []
    for f in F:
        c = sum((v[i] for i in f), Vector((0, 0))) / len(f)
        if inside(c, outer) and not any(inside(c, h) for h in holes):
            out.append([(v[i].x, v[i].y, z[i]) for i in f])
    return out


def strips():
    """({point of an outline: (row, distance)}, number of rows): where the drop that starts at this point lies in the texture. An outline runs
    counterclockwise. An edge never breaks: it starts a new row."""
    out, row, full = {}, 0, 4096 / PPM - 0.4
    for _n, ring, _top, _ramps in islands():
        P, s = ring if turn(ring) else ring[::-1], 0.0
        for a, b in zip(P, P[1:] + P[:1]):
            L = (Vector(b[:2]) - Vector(a[:2])).length
            if s + L > full:
                row, s = row + 1, 0.0
            out[tuple(round(v, 3) for v in a[:2])] = row, s
            s += L
        row += 1
    if STRIP_V + STRIP_H * row > 4096:
        raise RuntimeError(f"{row} rows of curb strips do not fit")
    return out, row


def turn(ring):
    """True if the outline runs counterclockwise in the authoring frame (x = 20 - d, y), seen from above."""
    P = [(S.xd(p[1]), p[0]) for p in ring]
    return sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(P, P[1:] + P[:1])) > 0


def build_parts(level=0):
    """[(object, material key)] in the authoring frame."""
    P, holes = [], []
    up = (0, 0, 1)
    for name, ring, top, ramps in islands():
        keep = {tuple(p[:2]) for r in ramps for p in r}
        if level:
            ring = thin(ring, keep, THIN[level])
            left = {p[:2] for p in ring}
            top = [p for p in top if p in left or p in keep]
        holes.append([p[:2] for p in ring])
        round_ = rounded(top, {tuple(p[:2]) for r in ramps for p in r}) if not level else {p: p for p in top}
        P += C.quads_part(f"pad_top_{name}", [([(S.xd(round_[p][1]), round_[p][0], S.SLAB) for p in top], up)], "pad_concrete")
        lift = lambda p: p[2] - (ROUND if round_.get(p[:2], p[:2]) != p[:2] else 0.0)
        ring = [(*p[:2], lift(p)) for p in ring]
        if not level:
            Q = [[(S.xd(p[1]), p[0], p[2]) for p in q] for a, b in loop(ring) if a[:2] in round_ and b[:2] in round_
                 for q in [[a, b] + [(*round_[c[:2]], S.SLAB) for c in (b, a) if round_[c[:2]] != c[:2]]] if len(q) > 2]
            P += C.quads_part(f"pad_edge_{name}", [(q, up) for q in Q], "pad_edge")
        P += C.quads_part(f"pad_ramp_{name}", [([(S.xd(d), y, z) for y, d, z in r], up) for r in ramps], "pad_edge")
        ring = ring if turn(ring) else ring[::-1]
        W = []
        for a, b in zip(ring, ring[1:] + ring[:1]):
            if max(a[2], b[2]) > S.FLUSH + 1e-6:         # the drop goes on under the slab, down to the lot: no seam at its foot
                p, q = (S.xd(a[1]), a[0]), (S.xd(b[1]), b[0])
                W.append(([(*p, 0.0), (*q, 0.0), (*q, b[2]), (*p, a[2])], (q[1] - p[1], p[0] - q[0], 0)))
        P += C.quads_part(f"pad_wall_{name}", W, "pad_edge")
    P += C.quads_part("pad_slab", [([(S.xd(d), y, z) for y, d, z in t], up) for t in slab_faces(holes, level)], "pad_edge")
    return P


# ---------------------------------------------------------------------------------------------------------------- layout
def set_layout(obj, layer):
    """The texture coordinates of any level: seen from above for all that lies, in strips for the drops. obj is oriented (y, -x, z)."""
    me = obj.data
    lay = me.uv_layers.get(layer) or me.uv_layers.new(name=layer)
    (way, _rows), k = strips(), PPM / 4096.0
    bad = 0
    for p in me.polygons:
        co = [(me.vertices[me.loops[li].vertex_index].co, li) for li in p.loop_indices]
        if abs(p.normal.z) > 0.5:
            for v, li in co:                             # authoring y = v.x, x = -v.y
                lay.data[li].uv = ((S.HALF - v.x) * k, (S.HALF - v.y) * k)
            continue
        right = Vector((0, 0, 1)).cross(p.normal)        # seen from outside: the way of the outline
        s = [right.dot(v) for v, _li in co]
        a = co[s.index(min(s))][0]
        row, start = way.get((round(a.x, 3), round(S.HALF + a.y, 3)), (None, 0.0))
        if row is None:
            bad += 1
            continue
        start = min(start, 4096 / PPM - 0.3 - (max(s) - min(s)))                # the longer edges of a far level
        for (v, li), q in zip(co, s):
            lay.data[li].uv = ((start + q - min(s) + 0.15) * k, (STRIP_V + STRIP_H * row) / 4096.0 + v.z * k)
    if bad:
        raise RuntimeError(f"{obj.name}: {bad} faces have no place in the layout")
    me.uv_layers.active = lay
    lay.active_render = True


# ---------------------------------------------------------------------------------------------------------------- paint
def cover(Y, Dm, edges, soft):
    """Part of a texel (0..1) inside the outline(s) given as edges [(p, q)]. Y, Dm = plan coordinates of the texels, soft = the width of
    one texel in meters."""
    e = np.array([(*p[:2], *q[:2]) for p, q in edges], np.float32)
    lo, hi = np.minimum(e[:, :2], e[:, 2:]).min(0) - 2 * soft, np.maximum(e[:, :2], e[:, 2:]).max(0) + 2 * soft
    out = np.zeros(Y.shape, np.float32)
    rows, cols = np.nonzero((Dm[:, 0] > lo[1]) & (Dm[:, 0] < hi[1]))[0], np.nonzero((Y[0] > lo[0]) & (Y[0] < hi[0]))[0]
    if not len(rows) or not len(cols):
        return out
    sl = slice(rows[0], rows[-1] + 1), slice(cols[0], cols[-1] + 1)
    y, d = Y[sl], Dm[sl]
    dist, hit = np.full(y.shape, 1e9, np.float32), np.zeros(y.shape, bool)
    for ay, ad, by, bd in e:
        ey, ed = by - ay, bd - ad
        t = np.clip(((y - ay) * ey + (d - ad) * ed) / max(ey * ey + ed * ed, 1e-12), 0, 1)
        dist = np.minimum(dist, np.hypot(y - ay - t * ey, d - ad - t * ed))
        if ad != bd:
            hit ^= ((ad > d) != (bd > d)) & (y < ey * (d - ad) / ed + ay)
    out[sl] = np.clip(0.5 + np.where(hit, dist, -dist) / soft, 0, 1)
    return out


loop = lambda ring: list(zip(ring, list(ring[1:]) + [ring[0]]))
rect = lambda y0, d0, y1, d1: loop([(y0, d0), (y1, d0), (y1, d1), (y0, d1)])


def rim(tris):
    """The outer edges of a flat triangle set, as pairs of points."""
    r, n = lambda p: (round(p[0], 5), round(p[1], 5)), {}
    for t in tris:
        for a, b in ((t[0], t[1]), (t[1], t[2]), (t[2], t[0])):
            n.setdefault(frozenset((r(a), r(b))), []).append((a, b))
    return [e[0] for e in n.values() if len(e) == 1]


def bay_number(k):
    """The outline of a bay's number in plan coordinates (y, d). A coach drives toward +y and its driver reads the digit upright: its top
    points to +y, its right side to the street (-d)."""
    wide = max(S.glyphs(str(i + 1), "digits", 9.0, 1.0, bold=0.02)[1][0] for i in range(S.BAYS))      # the widest digit at 1 m height
    T, _s = S.glyphs(str(k + 1), "digits", 9.0, 1.0, bold=0.02)
    y, d = S.NUM_AT[0], S.curb_d(k) + S.NUM_AT[1]
    put = lambda p: (y + p[1] * S.NUM_SIZE[1], d - p[0] * S.NUM_SIZE[0] / wide)
    return [(put(a), put(b)) for a, b in rim(T)]


def stop_line(k):
    return rect(S.STOP_LINE[0], S.curb_d(k) + 0.12, S.STOP_LINE[1], S.curb_d(k) + 3.2)


def arrow(y, d, way):
    """A straight arrow of 4 m, its head in the driving direction."""
    P = [(-0.075, -2.0), (0.075, -2.0), (0.075, 0.55), (0.36, 0.55), (0.0, 2.0), (-0.36, 0.55), (-0.075, 0.55)]
    return loop([(y + a, d + way * b) for a, b in P])


def white_paint():
    out = [bay_number(k) for k in range(S.BAYS)] + [stop_line(k) for k in range(S.BAYS)] + [arrow(*a) for a in ARROWS]
    out += [rect(y - LINE_W / 2, a, y + LINE_W / 2, b) for y, a, b in EDGE_LINES]
    for y, a, b in DASHES:
        out += [rect(y - LINE_W / 2, a + i * (DASH + DASH_GAP), y + LINE_W / 2, a + i * (DASH + DASH_GAP) + DASH) for i in range(int((b - a - DASH) / (DASH + DASH_GAP)) + 1)]
    return out


#: the landing under the gate to the lifts: flush concrete with a rim of curb stones, out to the edges of the slab at its back and side
LANDING = [(7.5 if y < 8.0 else y, 39.99 if d > 39.0 else d) for y, d in S.LIFT_PAD]


def red_walk():
    """The walk from the plaza's front edge to the back edge of the lot."""
    q, r, s = S.PLAZA[11:14]
    return [loop([(6.95, -1.0), (9.2, -1.0), (9.2, 0.27), (WALK1, 1.6), S.DROP_B, S.DROP_A, (WALK0, 2.4)]), loop([S.DROP_A, q, r, s, S.DROP_B]),
            loop([(WALK0, on_line(WALK0, q, r)), r, (WALK1, on_line(WALK1, r, s)), (WALK1, 39.99), (WALK0, 39.99)])]


def blur(a, px):
    """A soft blur by repeated box means (periodic)."""
    for axis in (0, 1):
        n = max(1, int(round(px)))
        for _ in range(3):
            c = np.cumsum(np.concatenate([a.take(range(-n, 0), axis), a, a.take(range(n), axis)], axis), axis, dtype=np.float64)
            w = 2 * n + 1
            pad = np.zeros_like(c.take([0], axis))
            c = np.concatenate([pad, c], axis)
            a = ((c.take(range(w, c.shape[axis]), axis) - c.take(range(0, c.shape[axis] - w), axis)) / w).astype(np.float32)
    return a


def asphalt(Y, Dm, nz, ppm, rng):
    """(color factor with the mean 1, relief in meters) of worn asphalt like the game's Pavement Surface 01: a dense crackle of 2 to 5 cm
    with dark pits, short hairlines, almost no wide stains."""
    unit = lambda a: (a - a.mean()) / a.std()
    wy, wd = (0.9 * (nz.fbm(Y / 0.11, Dm / 0.11, q, 2) - 0.5) for q in (61.0, 63.0))              # bent, else some cracks follow the grid of the noise
    line = lambda s, w0, w1, seed: 1 - D.smoothstep(w0, w1, np.abs(nz((0.81 * Y + 0.59 * Dm) / s + wy, (0.81 * Dm - 0.59 * Y) / s + wd, seed) - 0.5))
    white = rng.standard_normal(Y.shape, np.float32)
    grain = 0.75 * unit(white) + 0.65 * unit(blur(rng.standard_normal(Y.shape, np.float32), max(1, ppm * 0.012)))
    dense = 0.45 + 0.55 * D.smoothstep(0.35, 0.62, nz.fbm(Y / 0.35, Dm / 0.35, 81.0, 2))
    fine = np.maximum(line(0.055, 0.03, 0.11, 71.0), line(0.085, 0.02, 0.08, 73.0)) * dense
    hair = line(0.42, 0.003, 0.012, 75.0) * D.smoothstep(0.47, 0.60, nz.fbm(Y / 0.45, Dm / 0.45, 83.0, 2))
    pit = D.smoothstep(1.5, 2.3, unit(blur(rng.standard_normal(Y.shape, np.float32), max(1, ppm * 0.018))))
    wide = nz.fbm(Y / 2.6, Dm / 2.6, 5.0, 3) - 0.5
    tone = np.clip(1 + 0.17 * grain, 0.4, 1.8) * (1 + 0.16 * wide) * (1 - 0.34 * fine) * (1 - 0.50 * hair) * (1 - 0.45 * pit)
    return tone / tone.mean(), 0.0016 * grain - 0.0028 * fine - 0.0040 * hair - 0.0035 * pit


def wheel_tracks(Y, Dm, nz):
    """Where the wheels of the coaches run: a little darker and smoother. 0..1"""
    out = np.zeros(Y.shape, np.float32)
    band = lambda v, at: np.exp(-((np.abs(v - at) - 0.95) / 0.30) ** 2)
    fade = lambda v, a, b: D.smoothstep(a, a + 3.0, v) * (1 - D.smoothstep(b - 3.0, b, v))
    for y in (S.LANE_IN_Y, S.LANE_OUT_Y):
        out = np.maximum(out, band(Y, y) * fade(Dm, -3.5, 36.0))
    for k in range(S.BAYS):
        out = np.maximum(out, band(Dm, S.BAY1_D + S.PITCH * k) * fade(Y, -13.5, 15.0))
    return out * (0.55 + 0.45 * nz.fbm(Y / 1.7, Dm / 1.7, 33.0, 2))


def make_hook(A):
    """cs2_bake post_compose: base (linear), normals, masks. The bake brings the concrete and the ambient occlusion, this adds the asphalt,
    all paint, the weathering and the relief."""
    lin = lambda c: np.array([K.srgb_to_linear(np.float32(v)) for v in c], np.float32)

    def hook(base, nrm, msk, ctl, ao, mesh, A_):
        ppm, n = PPM * A / 4096.0, int(round(40 * PPM * A / 4096.0))
        nr = n + int(math.ceil((LAP + 0.04) * ppm))           # rows: the 40 m of the lot and the lap at the street
        top = slice(0, nr), slice(0, n)
        px, py = (np.arange(n, dtype=np.float32) + 0.5) / ppm, (np.arange(nr, dtype=np.float32) + 0.5) / ppm
        Y, Dm = np.broadcast_to(S.HALF - px[None, :], (nr, n)), np.broadcast_to((2 * S.HALF - py)[:, None], (nr, n))
        # v = x + 20 in the authoring frame, d = 20 - x
        nz, rng, step, soft = D.Noise(S.SEED + 7), np.random.default_rng(S.SEED + 11), D.smoothstep, 1.0 / ppm
        occ = np.clip(ao[..., 0:1] * (1 - cs2_bake.AO_FLOOR) + cs2_bake.AO_FLOOR, 0, 1)[top]
        occ = np.where(ao[..., 0:1][top] < 1e-3, 1.0, occ)                                             # no ground there, or hidden under a post
        c, sm = base[top][..., :3], msk[top][..., 3]
        h = np.zeros((A, A), np.float32)
        land = np.zeros((nr, n), np.float32)
        curb = np.zeros((nr, n), np.float32)
        # concrete between plaza and sidewalk. Its ends run inward from the plaza's corners: straight ones show a white tip beside the sidewalk
        (y0, d0), y1 = S.PLAZA[0], S.PLAZA[-1][0]
        land = np.maximum(land, cover(Y, Dm, loop([(y0, d0 + 0.02), (y1, d0 + 0.02), (y1 - 0.7, d0 - 0.6), (y0 + 0.7, d0 - 0.6)]), soft))
        # the landing at the back is flush: no drop, its rim runs along the three sides that meet the asphalt
        pads = [(ring, walk, [p[:2] for p in ring if p[2] > S.FLUSH + 1e-6], True) for _name, ring, walk, _r in islands()]
        for ring, walk, edge, closed in pads + [(LANDING, LANDING, LANDING, False)]:
            land = np.maximum(land, cover(Y, Dm, loop([p[:2] for p in ring]), soft))
            e = loop(edge) if closed else list(zip(edge, edge[1:]))
            near = np.full((nr, n), 1e9, np.float32)
            for (ay, ad), (by, bd) in e:
                ey, ed = by - ay, bd - ad
                t = np.clip(((Y - ay) * ey + (Dm - ad) * ed) / (ey * ey + ed * ed), 0, 1)
                near = np.minimum(near, np.hypot(Y - ay - t * ey, Dm - ad - t * ed))
            on = cover(Y, Dm, loop(walk), soft)
            curb = np.maximum(curb, on * np.clip(0.5 + (RIM_W - near) / soft, 0, 1))
            h[top] -= 0.004 * on * np.exp(-((near - RIM_W) / 0.012) ** 2)                # the joint behind the curb stones
            c *= (1 - 0.32 * on * np.exp(-((near - RIM_W) / 0.014) ** 2))[..., None]
        lum = (c @ D.LUMA.astype(np.float32)) / np.maximum(occ[..., 0], 1e-3)
        solid = land > 0.99
        rough = np.clip(lum / max(float(np.median(lum[solid])), 1e-4), 0.55, 1.6)                       # the concrete's own light and dark
        c *= (1 + 0.10 * curb)[..., None]
        # concrete: wide soft stains, saw joints, more dirt at the curb
        stain = (0.93 + 0.14 * nz.fbm(Y / 1.9, Dm / 1.9, 51.0, 3)) * (0.97 + 0.06 * nz.fbm(Y / 0.25, Dm / 0.25, 53.0, 2))
        gap = np.minimum(np.abs(((Y / 2.4 + 0.5) % 1) - 0.5), np.abs((((S.HALF - Dm) / 2.4 + 0.5) % 1) - 0.5)) * 2.4
        joint = (1 - step(0.014, 0.042, gap)) * solid * (1 - curb)
        c *= (stain * (1 - 0.30 * joint))[..., None]
        h[top] -= 0.007 * joint
        # asphalt
        tone, rel = asphalt(Y, Dm, nz, ppm, rng)
        track = wheel_tracks(Y, Dm, nz)
        spot = np.zeros((nr, n), np.float32)                                                            # oil where the engines stand
        for k in range(S.BAYS):
            r = np.hypot((Y - S.BUS_Y + 4.6) / 1.0, (Dm - S.BAY1_D - S.PITCH * k) / 0.55) + 0.8 * (nz.fbm(Y / 0.4, Dm / 0.4, 91.0 + k, 3) - 0.5)
            spot = np.maximum(spot, 1 - step(0.35, 1.0, r))
        road = lin(ASPHALT) * (tone * (1 - 0.13 * track) * (1 - 0.28 * spot))[..., None] * occ
        a = land[..., None]
        c[...] = c * a + road * (1 - a)
        sm[...] = sm * land + (0.14 + 0.07 * track + 0.12 * spot) * (1 - land)
        nrm[top][..., :3] = nrm[top][..., :3] * a + np.array((0.5, 0.5, 1.0), np.float32) * (1 - a)
        h[top] += rel * (1 - land)
        shade = rough * land + np.clip(1 + (tone - 1) * 0.45, 0.5, 1.5) * (1 - land)                    # what shows through a coat of paint

        def coat(cov, rgb, wear, smooth, fill):
            cov = cov * wear
            c[...] = c * (1 - cov[..., None]) + lin(rgb) * (shade * (0.95 + 0.10 * nz.fbm(Y / 1.3, Dm / 1.3, 57.0, 2)))[..., None] * occ * cov[..., None]
            sm[...] = sm * (1 - cov) + smooth * cov
            h[top] *= 1 - fill * cov

        whole = np.ones((nr, n), np.float32)
        # the dark warning strip along every curb where a coach opens its doors
        warn = np.zeros((nr, n), np.float32)
        for k in range(S.BAYS):
            d1 = S.curb_d(k)
            warn = np.maximum(warn, cover(Y, Dm, rect(-3.7, d1 - 0.72, 5.6, d1 - 0.36), soft))
        coat(warn, WARN, whole, 0.22, 0.0)
        red = np.zeros((nr, n), np.float32)
        for e in red_walk():
            red = np.maximum(red, cover(Y, Dm, e, soft))
        worn = 0.96 + 0.04 * step(0.26, 0.42, nz.fbm(Y / 0.35, Dm / 0.35, 95.0, 3))
        coat(red, RED, worn, 0.24, 0.35)
        # the zebra of the walk: bars across it in every bay lane
        zebra = np.zeros((nr, n), np.float32)
        for k in range(S.BAYS):
            end = (S.curb_d(k + 1) - 3.05 if k < S.BAYS - 1 else 37.25) - S.curb_d(k)
            t0 = S.curb_d(k) + (0.45 if not k else 0.40)
            for i in range(math.floor((end - 0.85) / 1.0) + 1):
                zebra = np.maximum(zebra, cover(Y, Dm, rect(WALK0, t0 + i, WALK1, t0 + i + 0.5), soft))
        wear = 0.80 + 0.20 * step(0.28, 0.44, nz.fbm(Y / 0.30, Dm / 0.30, 91.0, 3))
        coat(zebra, PAINT, wear, 0.30, 0.45)
        white = np.zeros((nr, n), np.float32)
        for e in white_paint():
            white = np.maximum(white, cover(Y, Dm, e, soft))
        coat(white, PAINT, wear, 0.30, 0.45)
        e = max(1, 4 * A // 4096)                            # the outer border goes on past the 40 m, else the far mips mix in another color
        for m in (base, nrm, msk):
            m[nr:nr + e, :n] = m[nr - 1:nr, :n]
            m[:nr + e, n:n + 4 * e] = m[:nr + e, n - 1:n]
        # the drops of the curbs: damp and dirty at the foot
        P = np.zeros((A, A), np.float32)
        for row in range(strips()[1]):
            v0 = (STRIP_V + STRIP_H * row) * A / 4096.0
            r0, r1 = int(max(nr, v0 - 10 * A / 4096.0)), int(min(A, v0 + 26 * A / 4096.0))
            P[r0:r1] = ((np.arange(r0, r1) + 0.5 - v0) / ppm)[:, None]
        foot = 1 - step(S.FLUSH, S.FLUSH + 0.05, P[nr:])
        base[nr:, :, :3] *= (1 - 0.16 * foot)[..., None]
        ctl[..., :3] = 0.0
        out = cs2_compose.compose_maps(base, nrm, msk, ctl, None, h, ppm, {"gloss_var": 0.0, "contact": None})
        hook.done = True
        return out
    hook.done = False
    return hook


# ---------------------------------------------------------------------------------------------------------------- the build
def mesh(level):
    """One level: joined, turned into the game's frame, shaded, with its part table."""
    parts = build_parts(level)
    table = cs2_asset.tag_parts(parts)
    return parts, table


def finish(parts, table, name):
    obj = S.join(parts, name)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=D.WELD_M)
    bpy.ops.object.mode_set(mode="OBJECT")
    cs2_asset.store_part_table(obj, table)
    cs2_asset.shade_by_angle(obj, 50.0, weighted=True)      # the round edge of the curbs is smooth, their drop is not
    cs2_asset.orient_for_net(obj)
    return obj


def far_level(k):
    parts, table = mesh(k)
    K.strip_uv_layers(parts)
    for o, _key in parts:
        o.data.materials.clear()
    obj = finish(parts, table, f"{NAME}_LOD{k}")
    set_layout(obj, cs2_uv.UNIQUE_LAYER)
    return obj


def neighbors():
    """The station's own parts stand on this ground while the ambient occlusion bakes: soft dark feet under posts, walls and planters."""
    out = []
    turn90 = np.array(((0, 1, 0, 0), (-1, 0, 0, 0), (0, 0, 1, 0), (0, 0, 0, 1)), np.float64)
    from mathutils import Matrix
    for o, _k in S.build():
        o.data.transform(Matrix(turn90.tolist()))
        out.append(o)
    return out


def run(a):
    if not bpy.app.background:
        raise RuntimeError("headless only (PIPELINE section 2)")
    out = os.path.abspath(a.out)
    if os.path.normcase(os.path.join("assets", "import")) in os.path.normcase(out):
        raise RuntimeError("--out must not be under assets/import")
    t0, A = time.perf_counter(), int(a.tex)
    folder, work = os.path.join(out, cs2_asset.validate_asset_name(NAME)), os.path.join(out, "_work_ground")
    os.makedirs(folder, exist_ok=True)
    os.makedirs(work, exist_ok=True)
    welcome_sign.clear_scene()
    parts, table = mesh(0)
    used = sorted({k for _o, k in parts})
    K.strip_uv_layers(parts)
    proj = dict(K.projection_specs(used))
    cs2_bake.material_sources(proj, parts)
    K.retile(parts, proj)
    obj = finish(parts, table, NAME)
    tris = dict(lod0=cs2_asset.tri_count(obj))
    lods = [far_level(k) for k in (1, 2)]
    tris.update({f"lod{k}": cs2_asset.tri_count(o) for k, o in enumerate(lods, 1)})
    for (k, n), cap in zip(tris.items(), CAPS):
        if n > cap:
            raise RuntimeError(f"{k}: {n} triangles, the cap is {cap}")
    if tris["lod1"] > 0.5 * tris["lod0"] and not a.mesh_only:
        print(f"[ground] LOD1 has {tris['lod1']} of {tris['lod0']} triangles: more than half")
    print(f"[ground] triangles {tris}, parts {len(table)}")
    c = np.array([v.co[:] for v in obj.data.vertices])
    lo, hi = c.min(0), c.max(0)
    box = {k: [round(float(v), 3) for v in q] for k, q in (("min", (-hi[0], lo[2], -hi[1])), ("max", (-lo[0], hi[2], -lo[1])))}
    if a.mesh_only:
        set_layout(obj, cs2_uv.UNIQUE_LAYER)
        print(f"PASS ski_bus_station_ground: MESH ONLY {tris}, bounds {box}")
        return tris, box
    specs, info = K.material_specs(used, PPM * A / 4096.0)
    specs = D.controlled_specs(specs, info, work, {k: S.tp["controls"]["pad_concrete"] for k in used})
    sources = {i: replace(cs2_bake._resolve_spec(cs2_bake._as_material_spec(specs[k], k), k), uv=cs2_bake.TILE_LAYER) for i, k in enumerate(used)}
    near = neighbors()
    hook = make_hook(A)
    bpy.context.scene.world = bpy.context.scene.world or bpy.data.worlds.new("World")
    bpy.context.scene.world.light_settings.distance = 1.0

    def pack(o, _mesh, size, _reserved, margin_px=None, **_kw):
        set_layout(o, cs2_uv.UNIQUE_LAYER)
        return {"A": int(size), "margin_px": max(4, 10 * size // 4096), "w1_px_per_m": round(PPM * size / 4096.0, 1), "packer": "from above"}
    saved = cs2_uv._pack_layout, cs2_bake._isolate
    cs2_uv._pack_layout = pack
    cs2_bake._isolate = lambda scene, keep: saved[1](scene, (*keep, *near))
    try:
        rep = cs2_bake.bake_unique(obj, folder, NAME, A, sources, margin_px=10 * A // 4096, ao_samples=a.ao_samples, post_compose=hook, emissive=False, src_uv=cs2_bake.TILE_LAYER)
    finally:
        cs2_uv._pack_layout, cs2_bake._isolate = saved
    if not hook.done:
        raise RuntimeError("post hook did not run")
    print(f"[ground] bake {rep['seconds']}")
    for o in near:
        bpy.data.objects.remove(o, do_unlink=True)
    hashes = {}
    for o, suffix in ((obj, ""), (lods[0], "_LOD1"), (lods[1], "_LOD2")):
        hashes["lod" + (suffix[-1:] or "0")] = D.mesh_hash(o)
        cs2_asset.export_fbx(o, os.path.join(folder, f"{NAME}{suffix}.fbx"))
    cs2_asset.write_settings(folder, NAME, supplied_lods=(1, 2))
    obj.name = obj.data.name = NAME + "Src"
    for o in lods:
        bpy.data.objects.remove(o, do_unlink=True)
    findings, summary = cs2_validate.validate_asset_folder_ex(folder, NAME, {"kind": "prop", "lod0_cap": CAPS[0], "lod2_cap": CAPS[2], "lod1_ratio": 0.75, "expected_lods": (1, 2), "max_texture": A})
    back = {f"lod{k}": v for k, v in summary["tris"].items()}
    if back != tris:                                     # make-bus-station-prefab.js stops on another count
        raise RuntimeError(f"the FBX files hold {back} triangles, the model has {tris}")
    bad = [f for f in findings if f[0] in ("ERROR", "WARN")]
    for f in bad:
        print("   ", f)
    maps = sorted(f for f in os.listdir(folder) if f.endswith(".png"))
    cs2_validate.write_manifest(folder, NAME, dict(
        generator="ski_bus_station_ground.py", prefab=PREFAB, args=dict(tex=A, ao_samples=a.ao_samples), tris=tris, budget=dict(caps=list(CAPS)), bounds_game_m=box,
        hashes=hashes, texture=dict(size=A, px_per_m=PPM * A / 4096.0, maps=maps, lods_share_lod0_maps=True, memory_mb_bc7_with_mips=round(len(maps) * A * A * 4 / 3 / 1048576, 1)),
        validate=dict(errors=[f[1:] for f in bad if f[0] == "ERROR"], warnings=[f[1:] for f in bad if f[0] == "WARN"])))
    if any(f[0] == "ERROR" for f in bad):
        raise RuntimeError("cs2_validate found errors")
    print(f"PASS ski_bus_station_ground: {NAME} {tris}, tex {A}, {PPM * A / 4096.0:.0f} px/m, {time.perf_counter() - t0:.0f} s")
    return tris, box


def main():
    ap = argparse.ArgumentParser(prog="ski_bus_station_ground.py")
    ap.add_argument("--out", required=True)
    ap.add_argument("--tex", type=int, default=4096, choices=(2048, 4096))        # 1024 is 24 px per meter: under the floor of cs2_validate
    ap.add_argument("--ao-samples", type=int, default=AO_SAMPLES)
    ap.add_argument("--mesh-only", action="store_true", help="the three levels and their layout, no textures, no files")
    run(ap.parse_args(sys.argv[sys.argv.index("--") + 1:]))


if __name__ == "__main__":
    main()
