"""Panes of the last LOD: the lights of one window become one quad.

A window of two lights with a transom costs eight triangles in `_Win` on every level. At the last level a window is a pixel
or two wide, so its bars are gone and one quad shows the same. Lights merge only on one plane, in one room and into a full
rectangle, so nothing but the bars between them gets covered.
"""
import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

GAP = 0.45      # lights closer than this belong to one window
GRID = 5        # the room atlas: the cell of a pane's UV picks its room


def merged(win, merge_rects, gap=GAP):
    """A copy of `win` with merged panes. `merge_rects(rects, gap)`: greedy merge of (u0, u1, v0, v1, members)."""
    cp = win.copy()
    cp.data = win.data.copy()
    cp.name = cp.data.name = win.name + "Merged"
    bpy.context.scene.collection.objects.link(cp)
    bm = bmesh.new()
    bm.from_mesh(cp.data)
    uv = bm.loops.layers.uv.active
    groups = {}
    for f in bm.faces:
        if len(f.verts) != 4:
            continue
        n = f.normal
        up = Vector((0, 0, 1)) - n * n.z
        if up.length < 1e-3:
            continue
        up.normalize()
        right = up.cross(n).normalized()
        us, vs = [v.co.dot(right) for v in f.verts], [v.co.dot(up) for v in f.verts]
        r = (min(us), max(us), min(vs), max(vs))
        if abs((r[1] - r[0]) * (r[3] - r[2]) - f.calc_area()) > 1e-3:
            continue                                                        # no rectangle
        mid = sum((lp[uv].uv for lp in f.loops), Vector((0, 0))) / 4
        d = f.verts[0].co.dot(n)
        key = (round(n.x, 2), round(n.y, 2), round(n.z, 2), round(d, 2), int(mid.x * GRID), int(mid.y * GRID))
        g = groups.setdefault(key, (n.copy(), d, right, up, []))
        g[4].append(r + ([f],))
    gone = []
    for n, d, right, up, rects in groups.values():
        for u0, u1, v0, v1, faces in merge_rects(rects, gap):
            if len(faces) < 2:
                continue
            big = max(faces, key=lambda f: f.calc_area())
            bu, bv = [v.co.dot(right) for v in big.verts], [v.co.dot(up) for v in big.verts]
            cu, cv = sum(bu) / 4, sum(bv) / 4
            new = bm.faces.new([bm.verts.new(n * d + right * (u1 if a > cu else u0) + up * (v1 if b > cv else v0))
                                for a, b in zip(bu, bv)], big)
            for a, b in zip(new.loops, big.loops):
                a[uv].uv = b[uv].uv
            gone += faces
    before = len(bm.faces) - len(gone)
    bmesh.ops.delete(bm, geom=gone, context="FACES")
    bm.normal_update()
    bm.to_mesh(cp.data)
    bm.free()
    cp.data.update()
    print(f"[far-panes] {win.name}: {len(win.data.polygons)} panes -> {len(cp.data.polygons)} on the last level "
          f"({len(gone)} merged, {before - len(cp.data.polygons)} lost)", flush=True)
    return cp


OUT = 0.12                      # m: the last level's panes lie in front of walls that have no openings there (far_lodge.py)


def forward(win):
    """Move each pane out by OUT along its own direction."""
    for p in win.data.polygons:
        p.use_smooth = False
    bm = bmesh.new()
    bm.from_mesh(win.data)
    bmesh.ops.split_edges(bm, edges=bm.edges[:])
    bm.normal_update()
    for f in bm.faces:
        for v in f.verts:
            v.co += f.normal * OUT
    bm.to_mesh(win.data)
    bm.free()
    win.data.update()


def drop_unbacked(win, body, table, gone, kept=(), reach=0.6):
    """Delete the panes of `win` whose wall leaves the body on this level (part-name prefixes `gone`, without `kept`): a pane needs
    a face of a part that stays close behind it, or it hangs in the air."""
    left = [not n.startswith(tuple(gone)) or n.startswith(tuple(kept) or ("//",)) for n in table]
    pid = body.data.attributes["part"].data
    stay = [tuple(p.vertices) for p in body.data.polygons
            if not 0 < pid[p.index].value <= len(table) or left[pid[p.index].value - 1]]
    tree = BVHTree.FromPolygons([body.matrix_world @ v.co for v in body.data.vertices], stay)
    bm = bmesh.new()
    bm.from_mesh(win.data)
    bm.transform(win.matrix_world)
    lost = []
    for f in bm.faces:
        _co, n, i, _d = tree.ray_cast(f.calc_center_median() + f.normal * 0.3, -f.normal, reach)
        if i is None or abs(n.dot(f.normal)) < 0.7:
            lost.append(f)
    n_lost = len(lost)
    bmesh.ops.delete(bm, geom=lost, context="FACES")
    bm.transform(win.matrix_world.inverted())
    bm.to_mesh(win.data)
    bm.free()
    win.data.update()
    print(f"[far-panes] {win.name}: {n_lost} panes without a wall behind them are gone", flush=True)
    return n_lost
