"""Removal of released parts for a second look (lodge.py --look built).

The looks drop the released windows by name. The panes of a door can end like a window: "win_uentry_ug0" is the glass of the
entrance, "win_ugf00_ug00" the first light of window ug0. A pane that goes while its door stays leaves a hole, and one looks
through the building. So each removed pane must be a light of a removed window frame, else the build stops.
"""
import math
import re

NO_DRIP = ("sill_",)            # no weather strip under any window: its end reads as the outline of a panel
FRAME = ("reveal_", "head_", "sill_")


def lost_glass(gone):
    """The removed panes that are no light of a removed frame. `gone`: names of all removed parts."""
    frames = {re.sub(r"^[a-z]+_", "", n) for n in gone if n.startswith(FRAME)}
    out = []
    for n in gone:
        if n.startswith("win_"):
            tag = n.split("_", 2)[-1]
            if not any(tag.startswith(f) and tag[len(f):].isdigit() for f in frames):
                out.append(n)
    return out


def ceiling(parts, prefix, name, mat):
    """The undersides of the roof parts `prefix` become a part of their own, for a roof one stands under."""
    import bmesh
    import cs2_bldg as K
    loops = []
    for o, _ in parts:
        if o.name.startswith(prefix):
            bm = bmesh.new()
            bm.from_mesh(o.data)
            bm.normal_update()
            low = [f for f in bm.faces if f.normal.z < -0.3]
            loops += [([v.co.copy() for v in f.verts], f.normal.copy()) for f in low]
            bmesh.ops.delete(bm, geom=low, context="FACES")
            bm.to_mesh(o.data)
            bm.free()
    if not loops:
        raise RuntimeError(f"no underside on {prefix}")
    return K._single(name, lambda g: [g.poly(p, n) for p, n in loops], mat)


def widen(parts, prefixes, axis, by):
    """Push both ends of the parts out along `axis` (0 = x), into the boards that close them."""
    for o, _ in parts:
        if o.name.startswith(prefixes):
            at = [v.co[axis] for v in o.data.vertices]
            lo, hi = min(at), max(at)
            for v in o.data.vertices:
                if v.co[axis] < lo + 1e-4:
                    v.co[axis] -= by
                elif v.co[axis] > hi - 1e-4:
                    v.co[axis] += by


def pitched_vent(name, spec, x, y, r=0.08, rise=0.55, segs=8):
    """A vent pipe on a steep roof: pipe and flashing skirt end on the plane of the roof, not on a level ring."""
    import cs2_bldg as K
    d = 0.01
    dx = (K.roof_z(spec, x + d, y) - K.roof_z(spec, x - d, y)) / (2 * d)
    dy = (K.roof_z(spec, x, y + d) - K.roof_z(spec, x, y - d)) / (2 * d)
    top = K.roof_z(spec, x, y)
    wide = 2.0 * r

    def ring(g, rad, z=None, low=0.0):
        out = []
        for k in range(segs):
            a = 2.0 * math.pi * (k + 0.5) / segs
            px, py = rad * math.cos(a), rad * math.sin(a)
            out.append(g.v((x + px, y + py, top + dx * px + dy * py - low if z is None else z)))
        return out

    def band(g, lo, hi):
        for k in range(segs):
            j = (k + 1) % segs
            q = (lo[k].co + lo[j].co) / 2.0
            g.face([lo[k], lo[j], hi[j], hi[k]], (q.x - x, q.y - y, 0.0))

    def pipe(g):
        z_skirt = top + wide * math.hypot(dx, dy) + 0.05
        zt = z_skirt + rise
        band(g, ring(g, wide, low=0.02), ring(g, r * 1.02, z_skirt))
        band(g, ring(g, r, z_skirt - 0.04), ring(g, r, zt))
        g.cyl((x, y, zt), (x, y, zt + 0.10), r * 1.75, segs, r1=r * 0.20)
    return K._single(f"vent_{name}", pipe, "ski_black")


def drop(parts, goes):
    """parts without those whose name `goes` accepts. Their objects are deleted."""
    import bpy
    gone = [(o, m) for o, m in parts if goes(o.name)]
    lost = lost_glass([o.name for o, _ in gone])
    if lost:
        raise RuntimeError(f"the look removes the glass of doors that stay: {lost[:8]}")
    names = {o.name for o, _ in gone}
    kept = [(o, m) for o, m in parts if o.name not in names]
    for o, _ in gone:
        bpy.data.objects.remove(o, do_unlink=True)
    return kept
