"""
rope_line.py - the drawn rope line, a second fence net beside the safety net: SkiRopeLineA (the lane mesh tile) and
SkiRopePostA (the post at every joint and end). Previews: rope_line_preview.py. Gates: tests/test_rope_line.py.

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python rope_line.py -- --out ../import/fences/A --export

THE ASSETS (prefab-local meters: x lateral, y up, z travel along the lane)

SkiRopeLineA is the tile that the vanilla curve shader repeats along a drawn fence.
- One 4.000 m tile, z in [-2, +2], ONE bay: a bamboo pole at the tile start, the rope to the next pole, eight pennants.
- CurveProperties: TilingCount 1, OverrideLength 0, GeometryTiling and StraightTiling true. This is the setup of the vanilla house
  fences (NA_FenceResidentialHigh01 Mesh and 20 more: a 4 m tile, TilingCount 1). The game draws round(length / 4 m) whole tiles and
  stretches them to the length (BatchDataHelpers.GetTileCount / BuildCurveMatrix), so an edge always starts and ends at rope height.
  The 2 of the safety net would cut a tile at mid bay, where the rope hangs 12 cm lower than on the post.
- Pole: 6-sided bamboo cane, 34 mm, y -0.60 .. 1.20, with the top 28 cm painted orange. Its axis stands ON the tile end: each
  tile carries one half of the cane at z = -2 and the other half at z = +2, and two neighbors make one whole cane. So no vertex
  leaves the tile, and the node's post covers the halves on a joint (a whole pole beside the joint reads as two poles tied together).
- Rope: 28 mm, 3-sided, y 1.10 at the poles, 0.98 at mid bay. Every ring lies in a plane z = constant, so the last ring of a tile is
  the first ring of the next one, vertex for vertex.
- Pennants: 0.18 x 0.24 m, one every 0.50 m, across the poles too (0.25 m from each tile end). Each is a pair of single-sided
  triangles (the Curved templates have no double-sided variant). The tips swing a few centimeters to the sides.
- Knot: a 6-sided wrap of rope round the pole at rope height, split like the pole.
- LOD1: a 3-sided pole, a two-piece rope that is 56 mm thick and pennants 1/4 larger (both hold their pixels farther out), no knot.
- Pole and rope carry round (radial) normals, so 6 and 3 sides shade as a cylinder.

SkiRopePostA is the node object's mesh (UtilityLane.m_NodeObject): one 40 mm pole with a larger knot, centered, y -0.60 .. 1.22. It
swallows the halves of the tiles that meet at the node, and the rope ends.

LOOK: every size and color comes from the automatic closure rope (trail_signs.py constants). The maps hold the final colors, so the
mesh prefabs need no ColorProperties.

ATLAS (512 px, both assets): COLUMNS along u, each uniform or periodic along v, because the curve shader was seen to remap V on a
lane mesh (safety_fence_b.py). The height of a pole runs along u.
    pole [4, 388) | rope [396, 428) | pennant [436, 468) | cane end [476, 508)
All texels are opaque. The template is Curved (the vanilla wood fence), so no cutout is needed.

DETERMINISM: explicit vertex lists, hand-laid UVs, analytic maps, no random numbers.
"""

import argparse
import math
import os
import sys

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset            # noqa: E402
import cs2_validate         # noqa: E402
import safety_fence as F    # noqa: E402  (part / join / map helpers)
import trail_signs as T     # noqa: E402  (the closure rope's sizes and colors)

REPO = os.path.normpath(os.path.join(HERE, "..", ".."))

# --------------------------------------------------------------------------------------
# Names, budgets
# --------------------------------------------------------------------------------------

NAME, POST_NAME = "SkiRopeLineA", "SkiRopePostA"
ATLAS = 512
TRIS = (68, 34)                              # (LOD0, LOD1), exact
CAPS = (76, 34)                              # the safety net's caps (safety_fence_b.CAPS)
POST_TRIS, POST_CAP = 28, 32
SURFACE = {"materialTemplate": "Curved"}
TILING_COUNT, OVERRIDE_LENGTH = 1, 0.0
VALIDATE_SPEC = {"kind": "hanging", "cutout": False, "lod0_cap": CAPS[0], "expected_lods": (0, 1)}
VALIDATE_SPEC_POST = {"kind": "hanging", "cutout": False, "lod0_cap": POST_CAP, "expected_lods": (0,)}

# --------------------------------------------------------------------------------------
# Geometry (authoring frame: x = travel, y = lateral, z = up; orient_for_net turns it into the net frame)
# --------------------------------------------------------------------------------------

TILE = 4.0
POLE_WINDOW = 0.030                          # pole and knot vertices stay this close to a tile end
POLE_R, POLE_N, POLE_TOP, POLE_SINK = T.BAMBOO_R, T.BAMBOO_N, T.BAMBOO_TOP, T.BAMBOO_SINK
POST_R, POST_TOP = 0.020, POLE_TOP + 0.02    # its flats lie outside the 34 mm cane that it swallows
ROPE_R, ROPE_N, ROPE_Z, ROPE_SAG = T.ROPE_R, T.ROPE_N, T.ROPE_Z, T.ROPE_SAG
LOD1_ROPE_R, LOD1_PENNANT = 0.028, 5.0 / 4.0
ROPE_COLS = (4, 2)                           # rope pieces per tile (LOD0, LOD1)
PENNANT_W, PENNANT_H = T.PENNANT["w"], T.PENNANT["h"]
PENNANT_PITCH, PENNANT_N = 0.50, 8           # sold pennant strings: 36 flags on 60 ft = 0.51 m
PENNANT_TWIN = 0.0006
PENNANT_SWING = (0.030, -0.022, 0.012, -0.034, 0.024, 0.036, -0.014, -0.028)   # tip offset to the side
KNOT_R, KNOT_HALF = 0.026, 0.036             # tile knot: a six-sided taper (circumradius, half height)
POST_KNOT_R, POST_KNOT_HALF = 0.031, 0.044

# --------------------------------------------------------------------------------------
# Atlas
# --------------------------------------------------------------------------------------

COLUMNS = {"pole": (4, 388), "rope": (396, 428), "pennant": (436, 468), "end": (476, 508)}
REGION_OF = {"pole": "pole", "poletop": "end", "rope": "rope", "knot": "rope", "pennant": "pennant"}
INSET = 0.5
H_RANGE = (-POLE_SINK, POST_TOP)             # pole height over the pole column
LAY_CYCLES = 36                              # rope lay: cycles over the atlas height (one 1 m piece: 28 mm a turn)
NODE_PITCH, NODE_AT, NODE_HALF = 0.31, 0.045, 0.007        # cane joints: every 31 cm


def _col(region):
    c0, c1 = COLUMNS[region]
    return c0 + INSET, c1 - INSET


def pole_u(h):
    u0, u1 = _col("pole")
    return u0 + (h - H_RANGE[0]) / (H_RANGE[1] - H_RANGE[0]) * (u1 - u0)


# --------------------------------------------------------------------------------------
# Parts
# --------------------------------------------------------------------------------------

def _area2(uv):
    p = np.asarray(uv, np.float64)
    return F._signed_area(p)


class Mesh:
    """Explicit verts / faces / texel UVs. face() turns the winding outward and keeps the UVs unmirrored."""

    def __init__(self, name):
        self.name, self.verts, self.faces, self.uvs = name, [], [], []

    def v(self, p):
        self.verts.append(tuple(float(c) for c in p))
        return len(self.verts) - 1

    def face(self, ids, uv, out, region):
        pts = np.array([self.verts[i] for i in ids])
        n = np.cross(pts[1] - pts[0], pts[2] - pts[0])
        ids, uv = list(ids), [tuple(q) for q in uv]
        if float(np.dot(n, np.asarray(out, np.float64))) < 0.0:
            ids.reverse()
            uv.reverse()
        if _area2(uv) < 0.0:
            if region == "pole":                          # u is the height: mirror v
                m = min(q[1] for q in uv) + max(q[1] for q in uv)
                uv = [(q[0], m - q[1]) for q in uv]
            else:
                c0, c1 = _col(region)
                uv = [(c0 + c1 - q[0], q[1]) for q in uv]
        self.faces.append(tuple(ids))
        self.uvs.append(uv)

    def build(self):
        return F._part(self.name, self.verts, self.faces, self.uvs, ATLAS)


def rope_z(x, cols=ROPE_COLS[0]):
    """Height (m) of the BUILT rope axis at x in [-2, 2]: the parabola sampled at the columns, straight between them."""
    step = TILE / cols
    k = min(cols - 1, max(0, int((x + TILE / 2) // step)))
    a, b = -TILE / 2 + k * step, -TILE / 2 + (k + 1) * step

    def par(q):
        t = (q + TILE / 2) / TILE
        return ROPE_Z - ROPE_SAG * 4.0 * t * (1.0 - t)

    return par(a) + (par(b) - par(a)) * (x - a) / (b - a)


def _angles(end, sides):
    """Ring angles (deg, 0 = travel): the half circle that faces into the tile from its start (end -1) or end (+1), or all of it (0)."""
    if end == 0:
        return [30.0 + 360.0 * i / sides for i in range(sides)], True
    if sides == 3:                           # the start half carries two sides, the end half the third, in the seam plane
        return ([90.0, 270.0] if end > 0 else [-90.0, 0.0, 90.0]), False
    return [(180.0 if end > 0 else 0.0) - 90.0 + 360.0 * i / sides for i in range(sides // 2 + 1)], False


def _mid(ang, i, j):
    return math.radians(ang[i] + ((ang[j] - ang[i]) % 360.0) / 2.0)


def _ring_pts(cx, r, z, angles):
    return [(cx + r * math.cos(math.radians(a)), r * math.sin(math.radians(a)), z) for a in angles]


def _pole(tag, cx, end, sides, r, top, with_top):
    """A cane (end 0) or the half of one that stands on a tile end."""
    ang, closed = _angles(end, sides)
    m = Mesh(f"pole_{tag}")
    b, t = ([m.v(p) for p in _ring_pts(cx, r, z, ang)] for z in (-POLE_SINK, top))
    u0, u1 = pole_u(-POLE_SINK), pole_u(top)
    n = len(ang)
    rows = ATLAS / sides
    for i in range(n if closed else n - 1):
        j = (i + 1) % n
        v0, v1 = i * rows + INSET, (i + 1) * rows - INSET
        mid = _mid(ang, i, j)
        m.face((b[i], b[j], t[j], t[i]), [(u0, v0), (u0, v1), (u1, v1), (u1, v0)], (math.cos(mid), math.sin(mid), 0.0), "pole")
    parts = [m.build()]
    if with_top:
        c = Mesh(f"poletop_{tag}")
        ids = [c.v(p) for p in _ring_pts(cx, r, top, ang)]
        u0, u1 = _col("end")
        uv = _ring_pts(0.5 * (u0 + u1), 0.5 * (u1 - u0) - 1.0, 0.0, ang)
        for quad in (((0, 1, 2, 3), (3, 4, 5, 0)) if closed else ((0, 1, 2, 3),)):
            c.face([ids[q] for q in quad], [(uv[q][0], ATLAS / 2 + uv[q][1]) for q in quad], (0, 0, 1), "end")
        parts.append(c.build())
    return parts


def _rope(name, lod):
    m = Mesh(name)
    cols, r = ROPE_COLS[lod], (ROPE_R if lod == 0 else LOD1_ROPE_R)
    xs = [-TILE / 2 + TILE * k / cols for k in range(cols + 1)]
    ang = [2.0 * math.pi * j / ROPE_N for j in range(ROPE_N)]
    rings = [[m.v((x, r * math.cos(a), rope_z(x, cols) + r * math.sin(a))) for a in ang] for x in xs]
    u0, u1 = _col("rope")
    for k in range(cols):
        for j in range(ROPE_N):
            jj = (j + 1) % ROPE_N
            mid = 2.0 * math.pi * (j + 0.5) / ROPE_N
            a, b = u0 + (u1 - u0) * j / ROPE_N, u0 + (u1 - u0) * (j + 1) / ROPE_N
            m.face((rings[k][j], rings[k][jj], rings[k + 1][jj], rings[k + 1][j]),
                   [(a, INSET), (b, INSET), (b, ATLAS - INSET), (a, ATLAS - INSET)],
                   (0.0, math.cos(mid), math.sin(mid)), "rope")
    return m.build()


def _knot(tag, cx, end, r, half, pole_r):
    """Six-sided wrap round the cane (or its half), edge on edge with it: wide below, closing into the cane at the top. The
    open underside faces the ground."""
    ang, closed = _angles(end, POLE_N)
    m = Mesh(f"knot_{tag}")
    ri = 0.98 * pole_r
    rings = [[m.v(p) for p in _ring_pts(cx, rr, z, ang)] for rr, z in ((r, ROPE_Z - half), (ri, ROPE_Z + half))]
    u0, u1 = _col("rope")
    for i in range(len(ang) if closed else len(ang) - 1):
        j = (i + 1) % len(ang)
        mid = _mid(ang, i, j)
        m.face((rings[0][i], rings[0][j], rings[1][j], rings[1][i]), [(u0, 8.0), (u1, 8.0), (u1, 48.0), (u0, 48.0)],
               (math.cos(mid), math.sin(mid), 0.0), "rope")
    return m.build()


def pennant_centers():
    return [-TILE / 2 + PENNANT_PITCH * (k + 0.5) for k in range(PENNANT_N)]


def _pennants(name, lod):
    m = Mesh(name)
    cols, k = ROPE_COLS[lod], (1.0 if lod == 0 else LOD1_PENNANT)
    u0, u1 = _col("pennant")
    v0, v1 = 200.0, 200.0 + (u1 - u0) * PENNANT_H / PENNANT_W
    for c, swing in zip(pennant_centers(), PENNANT_SWING):
        x0, x1 = c - k * PENNANT_W / 2, c + k * PENNANT_W / 2
        for side in (-1.0, 1.0):
            y = side * PENNANT_TWIN
            ids = [m.v((x0, y, rope_z(x0, cols))), m.v((x1, y, rope_z(x1, cols))), m.v((c, y + swing, rope_z(c, cols) - k * PENNANT_H))]
            m.face(ids, [(u0, v1), (u1, v1), (0.5 * (u0 + u1), v0)], (0.0, side, 0.0), "pennant")
    return m.build()


def tile_name(lod):
    return NAME if lod == 0 else f"{NAME}_LOD{lod}"


def _finish(parts, name, cols=None):
    """Join, turn into the net frame, shade. Poles and rope get radial normals."""
    obj = F._join(parts, name)
    cs2_asset.orient_for_net(obj)
    cs2_asset.shade_by_angle(obj, 66.0, weighted=False)
    me = obj.data
    normals = [tuple(c.vector) for c in me.corner_normals]
    for p, part in zip(me.polygons, F._part_names(obj)):
        kind = part.split("_")[0]
        if kind not in ("pole", "rope", "knot"):
            continue
        for li in p.loop_indices:
            x, y, z = me.vertices[me.loops[li].vertex_index].co
            if kind != "rope":
                q = (x, y - (0.0 if cols is None else math.copysign(TILE / 2, y)), 0.0)
            else:
                q = (x, 0.0, z - rope_z(-y, cols))
            d = math.sqrt(sum(c * c for c in q))
            normals[li] = tuple(c / d for c in q)
    me.normals_split_custom_set(normals)
    me.update()
    return obj


def build_tile(lod=0):
    cols = ROPE_COLS[lod]
    parts = []
    for tag, end in (("start", -1), ("end", 1)):
        parts += _pole(tag, end * TILE / 2, end, POLE_N if lod == 0 else 3, POLE_R, POLE_TOP, lod == 0)
        if lod == 0:
            parts.append(_knot(tag, end * TILE / 2, end, KNOT_R, KNOT_HALF, POLE_R))
    parts += [_rope("rope_0", lod), _pennants("pennant_0", lod)]
    return _finish(parts, tile_name(lod), cols)


def build_post():
    parts = _pole("node", 0.0, 0, POLE_N, POST_R, POST_TOP, True)
    return _finish(parts + [_knot("node", 0.0, 0, POST_KNOT_R, POST_KNOT_HALF, POST_R)], POST_NAME)


# --------------------------------------------------------------------------------------
# Maps
# --------------------------------------------------------------------------------------

def paint_maps():
    """{suffix: (rgba float32 (ATLAS, ATLAS, 4), rows bottom-up, is_data)}. Both assets use the same maps."""
    n = ATLAS
    u = np.arange(n, dtype=np.float64) + 0.5
    v = u[:, None]
    rgb = np.zeros((n, n, 3))
    smooth = np.zeros((n, n))
    nx = np.zeros((n, n))
    edges = [0, 392, 432, 472, n]                                  # guards hold their neighbor's color (no dark mips)
    pole, rope, pen, end = (slice(edges[i], edges[i + 1]) for i in range(4))

    def mat(xs, m):
        rgb[:, xs], smooth[:, xs] = m[0], m[2]

    for xs, m in ((pole, T.BAMBOO), (rope, T.ROPE_MAT), (pen, T.SIGN_ORANGE), (end, T.BAMBOO_END)):
        mat(xs, m)
    # the cane: height runs along u
    u0, u1 = _col("pole")
    h = H_RANGE[0] + (u - u0) / (u1 - u0) * (H_RANGE[1] - H_RANGE[0])
    k = (u1 - u0) / (H_RANGE[1] - H_RANGE[0])

    def cov(sd):
        return np.clip(0.5 - sd * k, 0.0, 1.0)

    ph = np.mod(h - NODE_AT + NODE_PITCH / 2, NODE_PITCH) - NODE_PITCH / 2
    node, paint = cov(np.abs(ph) - NODE_HALF), cov(T.BAMBOO_CAP - h)
    row = np.asarray(T.BAMBOO[0])[None, :] * (1.0 + 0.04 * np.sin(2 * math.pi * h / 0.97))[:, None]
    row = row * (1 - node[:, None]) + np.asarray(T.BAMBOO_NODE[0]) * node[:, None]
    row = row * (1 - paint[:, None]) + np.asarray(T.SIGN_ORANGE[0]) * paint[:, None]
    rgb[:, pole] = row[None, pole]
    s = T.BAMBOO[2] * (1 - node) + T.BAMBOO_NODE[2] * node
    smooth[:, pole] = (s * (1 - paint) + T.SIGN_ORANGE[2] * paint)[None, pole]
    nx[:, pole] = (0.55 * np.clip(ph / 0.009, -1, 1) * cov(np.abs(ph) - 0.012))[None, pole]
    # the rope: a lay that repeats LAY_CYCLES times over the atlas height
    c0, c1 = _col("rope")
    lay = np.sin(2 * math.pi * (LAY_CYCLES * v / n + (u[None, :] - c0) / (c1 - c0)))
    rgb[:, rope] *= (1.0 + 0.06 * lay[:, rope])[..., None]
    nx[:, rope] = 0.16 * lay[:, rope]

    base = np.ones((n, n, 4), np.float32)
    base[..., :3] = np.clip(rgb, 0.0, 1.0)
    nrm = np.ones_like(base)
    nx = np.clip(nx, -0.9, 0.9)
    nrm[..., 0], nrm[..., 1] = 0.5 + 0.5 * nx, 0.5
    nrm[..., 2] = 0.5 + 0.5 * np.sqrt(1.0 - nx * nx)
    msk = np.zeros_like(base)
    msk[..., 3] = smooth
    return {"BaseColor": (base, False), "Normal": (nrm, True), "MaskMap": (msk, True), "ControlMask": (np.zeros_like(base), True)}


# --------------------------------------------------------------------------------------
# Contracts (raise on failure, return the measured numbers)
# --------------------------------------------------------------------------------------

def _uv_fails(obj):
    bad = zero = mirrored = 0
    for name, pts in zip(F._part_names(obj), F._uv_faces(obj, ATLAS)):
        a = F._signed_area(pts)
        zero += abs(a) < 1e-9
        mirrored += a < -1e-9
        c0, c1 = COLUMNS[REGION_OF[name.split("_")[0]]]
        bad += bool((pts[:, 0] < c0 - 1e-6).any() or (pts[:, 0] > c1 + 1e-6).any() or (pts < 0).any() or (pts > ATLAS).any())
    return [f"UV: {bad} faces outside their column, {zero} zero-area, {mirrored} mirrored"] if bad or zero or mirrored else []


def _by_part(obj):
    """{part kind: set of vertex indices}."""
    out = {}
    for p, n in zip(obj.data.polygons, F._part_names(obj)):
        out.setdefault(n.split("_")[0], set()).update(p.vertices)
    return out


def tile_contracts(obj, lod):
    fails = []
    P = F._prefab_co(obj)
    lo, hi = P.min(axis=0), P.max(axis=0)
    tris = cs2_asset.tri_count(obj)
    if tris != TRIS[lod] or tris > CAPS[lod]:
        fails.append(f"tris {tris} (expected {TRIS[lod]}, cap {CAPS[lod]})")
    if abs(lo[2] + TILE / 2) > 1e-5 or abs(hi[2] - TILE / 2) > 1e-5:
        fails.append(f"z extent {lo[2]:.5f} .. {hi[2]:.5f} is not -2 .. +2")
    if abs(lo[1] + POLE_SINK) > 1e-5 or abs(hi[1] - POLE_TOP) > 1e-5:
        fails.append(f"y extent {lo[1]:.5f} .. {hi[1]:.5f} is not {-POLE_SINK} .. {POLE_TOP}")
    parts = _by_part(obj)
    # the seam: the rope's ring at the end equals its ring at the start
    r = P[sorted(parts["rope"])]
    a, b = (r[np.abs(r[:, 2] - s) < 1e-6][:, :2] for s in (-TILE / 2, TILE / 2))
    if len(a) != ROPE_N or len(b) != ROPE_N:
        fails.append(f"seam: {len(a)} / {len(b)} ring vertices at the tile ends, not {ROPE_N}")
        seam = 1.0
    else:
        seam = max(float(np.linalg.norm(b - q, axis=1).min()) for q in a)
        if seam > 1e-5:
            fails.append(f"seam: the rope's end rings are {seam * 1000:.2f} mm apart")
    if abs(float(a[:, 1].mean()) - ROPE_Z) > 1e-5:
        fails.append("seam: the rope is not at ROPE_Z on the tile end")
    # the canes: each end holds one half, and the two halves close to one cane across the seam
    cane = P[sorted(set().union(*(parts[k] for k in ("pole", "poletop", "knot") if k in parts)))]
    reach = float((TILE / 2 - np.abs(cane[:, 2])).max())
    if reach > POLE_WINDOW or np.abs(cane[:, 2]).max() > TILE / 2 + 1e-6:
        fails.append(f"window: a pole / knot vertex {reach:.4f} m from the tile end (at most {POLE_WINDOW})")
    for kind in ("pole", "poletop", "knot"):             # part by part: the pole's top corners also exist in the cap
        if kind not in parts:
            continue
        p = P[sorted(parts[kind])]
        s0, s1 = (p[np.abs(p[:, 2] - s) < 1e-6][:, :2] for s in (-TILE / 2, TILE / 2))
        if not len(s0) or len(s0) != len(s1) or max(float(np.linalg.norm(s1 - q, axis=1).min()) for q in s0) > 1e-5:
            fails.append(f"seam: the two halves of the pole do not close ({kind})")
    # pennants: outward twins, tops on the rope axis
    tops = [p for p in P[sorted(parts["pennant"])] if p[1] > ROPE_Z - ROPE_SAG - 0.02]
    off = max(abs(p[1] - rope_z(p[2], ROPE_COLS[lod])) for p in tops)
    if off > 1e-4 or len(tops) != 4 * PENNANT_N:
        fails.append(f"pennants: {len(tops)} top corners, up to {off * 1000:.1f} mm off the rope")
    faces = [p for p, n in zip(obj.data.polygons, F._part_names(obj)) if n.startswith("pennant")]
    if sorted(round(p.normal.x) for p in faces) != [-1] * PENNANT_N + [1] * PENNANT_N:
        fails.append("pennants: not one face to each side")
    fails += _uv_fails(obj)
    if fails:
        raise RuntimeError(f"{obj.name}: contracts FAILED: " + "; ".join(fails))
    out = {"tris": tris, "verts": len(obj.data.vertices), "seam_mm": round(seam * 1000, 4),
           "pole_reach_m": round(reach, 4),
           "bounds_prefab_m": {"min": [round(float(q), 4) for q in lo], "max": [round(float(q), 4) for q in hi]}}
    print(f"[rope_line] {obj.name} contracts hold: {out}")
    return out


def post_contracts(obj):
    fails = []
    P = F._prefab_co(obj)
    lo, hi = P.min(axis=0), P.max(axis=0)
    tris = cs2_asset.tri_count(obj)
    if tris != POST_TRIS or tris > POST_CAP:
        fails.append(f"tris {tris} (expected {POST_TRIS}, cap {POST_CAP})")
    if abs(lo[1] + POLE_SINK) > 1e-5 or abs(hi[1] - POST_TOP) > 1e-5:
        fails.append(f"y extent {lo[1]:.4f} .. {hi[1]:.4f}")
    if np.abs(lo[[0, 2]] + hi[[0, 2]]).max() > 1e-5:
        fails.append("not centered on its origin")
    fails += _uv_fails(obj)
    if fails:
        raise RuntimeError(f"{obj.name}: contracts FAILED: " + "; ".join(fails))
    print(f"[rope_line] {obj.name} contracts hold: {tris} tris")
    return {"tris": tris, "verts": len(obj.data.vertices),
            "bounds_prefab_m": {"min": [round(float(q), 4) for q in lo], "max": [round(float(q), 4) for q in hi]}}


def texture_contracts(maps):
    fails = []
    base, msk, ctl = maps["BaseColor"][0], maps["MaskMap"][0], maps["ControlMask"][0]
    if float(base[..., 3].min()) < 1.0:
        fails.append("BaseColor alpha < 255")
    if float(ctl.max()) > 0.0 or float(msk[..., :3].max()) > 0.0:
        fails.append("ControlMask or MaskMap RGB not 0")
    tol = 1.5 / 255.0
    for region in ("pole", "pennant", "end"):
        xs = slice(*COLUMNS[region])
        for m, (arr, _d) in maps.items():
            if float(np.ptp(arr[:, xs], axis=0).max()) > tol:
                fails.append(f"{m}: the {region} column varies along v")
    q = ATLAS // 4                                                   # 36 cycles: a quarter of the atlas holds 9 whole turns
    xs = slice(*COLUMNS["rope"])
    if float(np.abs(base[:-q, xs] - base[q:, xs]).max()) > 2 * tol:
        fails.append("the rope column does not repeat along v")
    if fails:
        raise RuntimeError("texture contracts FAILED: " + "; ".join(fails))


# --------------------------------------------------------------------------------------
# The game's tiling, for tests and previews
# --------------------------------------------------------------------------------------

def tile_count(length):
    """Tiles the game draws on an edge (GetTileCount with TilingCount 1; round half to even, as Mathf.RoundToInt)."""
    return int(round(length / TILE))


MIN_EDGE_M = 0.5 * TILE / TILING_COUNT + 0.05        # NetInitializeSystem: the shortest edge the fence net allows


# --------------------------------------------------------------------------------------
# Export
# --------------------------------------------------------------------------------------

def _portable(arg):
    if not os.path.isabs(arg):
        return arg
    rel = os.path.relpath(os.path.abspath(arg), REPO)
    return "<outside-repo>" if rel.startswith("..") or os.path.isabs(rel) else rel.replace("\\", "/")


def _check_folder(d, name, spec, meshes):
    findings, _summary = cs2_validate.validate_asset_folder_ex(d, name, spec)
    for o in meshes:
        findings += cs2_validate.validate_mesh(o, kind="hanging")
    errors = [f for f in findings if f[0] == "ERROR"]
    if errors:
        raise RuntimeError(f"{name}: validation errors: {errors}")
    warns = [f"{c}: {m}" for lv, c, m in findings if lv == "WARN"]
    for w in warns:
        print(f"[rope_line] {name} WARN {w}")
    return {"errors": 0, "warnings": len(warns), "warn_list": warns}


def export(out_root, args=None):
    """Build, check and write both asset folders. Returns {"lod0", "lod1", "post", "dir", "post_dir"}."""
    import cs2_preview
    out_root = os.path.abspath(out_root)
    maps = paint_maps()
    texture_contracts(maps)
    lod0, lod1, post = build_tile(0), build_tile(1), build_post()
    held = {"LOD0": tile_contracts(lod0, 0), "LOD1": tile_contracts(lod1, 1)}
    held_post = post_contracts(post)
    dirs = {}
    for name in (NAME, POST_NAME):
        dirs[name] = os.path.join(out_root, name)
        os.makedirs(dirs[name], exist_ok=True)
        F._clean_asset_dir(dirs[name], name)
        F.write_maps(dirs[name], name, maps, ATLAS)
    d, pd = dirs[NAME], dirs[POST_NAME]
    cs2_asset.write_settings(d, NAME, supplied_lods=(1,), surface=SURFACE)
    cs2_asset.export_fbx(lod0, os.path.join(d, f"{NAME}.fbx"))
    cs2_asset.export_fbx(lod1, os.path.join(d, f"{NAME}_LOD1.fbx"))
    cs2_asset.write_settings(pd, POST_NAME)
    cs2_asset.export_fbx(post, os.path.join(pd, f"{POST_NAME}.fbx"))
    lb = F.bounds_record(lod0)
    dims = [lb["max"][i] - lb["min"][i] for i in range(3)]
    sw = cs2_preview.lod_switch_table(dims, list(TRIS), area=lb["area_m2"])
    common = {"generator": "assets/blender/rope_line.py", "args": [_portable(a) for a in (args or [])], "texture_px": ATLAS,
              "maps": ["BaseColor", "Normal", "MaskMap", "ControlMask"], "atlas_columns_px": COLUMNS, "v_robust": True,
              "color_properties": "none (final colors in the maps, as the closure rope)"}
    cs2_validate.write_manifest(d, NAME, {
        **common, "kind": "hanging (lane mesh tile)", "lane_mesh": True, "mesh_prefabs": [f"{NAME} Mesh", f"{NAME}_LOD1 Mesh"],
        "material_template": SURFACE["materialTemplate"], "surface_settings": SURFACE,
        "curve_properties": {"tiling_count": TILING_COUNT, "override_length_m": OVERRIDE_LENGTH, "geometry_tiling": True,
                             "straight_tiling": True},
        "tile_length_m": TILE, "bays": 1, "shortest_edge_m": MIN_EDGE_M,
        "tris": {"LOD0": TRIS[0], "LOD1": TRIS[1]}, "caps": {"LOD0": CAPS[0], "LOD1": CAPS[1]},
        "geometry": {"pole_diameter_m": 2 * POLE_R, "pole_top_y": POLE_TOP, "pole_sink_m": POLE_SINK, "rope_diameter_m": 2 * ROPE_R,
                     "rope_y": ROPE_Z, "rope_sag_m": ROPE_SAG, "pennant_m": [PENNANT_W, PENNANT_H], "pennant_pitch_m": PENNANT_PITCH},
        "prefab_bounds": {"LOD0": lb, "LOD1": F.bounds_record(lod1)}, "contracts": held,
        "lod_switch_formula": {"switch_m": {k: round(x, 1) for k, x in sw["switch"].items()}, "cull_m": round(sw["cull"], 1),
                               "note": "object formula; lanes may select LODs differently (unverified)"},
        "validation": _check_folder(d, NAME, VALIDATE_SPEC, (lod0, lod1)), "node_post": POST_NAME})
    cs2_validate.write_manifest(pd, POST_NAME, {
        **common, "kind": "hanging (node object mesh, sunk 0.60 m)", "mesh_prefabs": [f"{POST_NAME} Mesh"],
        "tris": {"LOD0": POST_TRIS}, "caps": {"LOD0": POST_CAP}, "lods": "LOD0 only (under the LOD policy's first band)",
        "prefab_bounds": {"LOD0": F.bounds_record(post)}, "contracts": held_post,
        "validation": _check_folder(pd, POST_NAME, VALIDATE_SPEC_POST, (post,))})
    print(f"[rope_line] exported {NAME} ({TRIS[0]} / {TRIS[1]} tris) and {POST_NAME} ({POST_TRIS} tris)")
    return {"lod0": lod0, "lod1": lod1, "post": post, "dir": d, "post_dir": pd}


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="rope_line.py", description="the drawn rope line: lane tile and joint post")
    ap.add_argument("--out", default=None, help="letter folder, e.g. ../import/fences/A")
    ap.add_argument("--export", action="store_true", help="write the asset folders (needs --out)")
    a = ap.parse_args(argv)
    F.clear_scene()
    if a.export:
        if not a.out:
            raise SystemExit("--export needs --out")
        export(a.out, args=argv)
        return
    texture_contracts(paint_maps())
    for lod in (0, 1):
        tile_contracts(build_tile(lod), lod)
    post_contracts(build_post())
    print("[rope_line] built (no export; pass --out <letter dir> --export)")


if __name__ == "__main__":
    main()
