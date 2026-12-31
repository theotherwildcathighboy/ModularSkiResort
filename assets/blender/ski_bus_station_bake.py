"""
ski_bus_station_bake.py - textures and FBX files of the Ski Bus Station (geometry: ski_bus_station.py).

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/ski_bus_station_bake.py -- \
            --out <scratch folder> [--tex 4096] [--dry-pack]

It takes the route of the small stop (ski_bus_depot.py): one unique layout, the family's scans with the family's controls, AO,
soft weathering, a band with the printed faces, one emissive map. What is different here:
- Equal parts share their texels. The script finds them by their shape, not by a list of names.
- Tiny and one-color parts (hooks, skis, clips, letters, lamps) read a swatch in the band.
- The zebra of the walk is paint in the texture, the bay numbers and SKI BUS are outlines in the mesh.
- The digits of the board are not here: they are tiles in front of the plates (number_tiles.py classes T6 and T7).
The build never writes under assets/import: check the result first, then copy the folder.
"""
import argparse
import json
import math
import os
import random
import sys
import time
import types
from dataclasses import replace

import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import ski_bus_station as S      # noqa: E402
import cs2_bake                  # noqa: E402
import cs2_compose               # noqa: E402
import cs2_validate              # noqa: E402

D, K, C = S.D, S.K, S.C
cs2_asset, cs2_uv, cs2_submesh, welcome_sign = S.cs2_asset, S.cs2_uv, S.cs2_submesh, S.welcome_sign

PREFAB = "SkiBusStation"
AO_SAMPLES = 32
Z = Vector((0, 0, 1))

# ---- the band: printed faces and one-color swatches (px at A = 1024, multiples of 8) ---------------------------------------
BAND_PX_1024 = {"plate": (8, 8, 128, 104), "screen": (136, 8, 216, 40)}
BAND_PX_1024.update({f"n{k + 1}": (136 + 48 * k, 48, 176 + 48 * k, 96) for k in range(S.BAYS)})
SWATCHES = {        # name: (sRGB, smoothness, metal, emissive sRGB)
    "yellow": ((0.93, 0.68, 0.06), 0.50, 0.0, None), "black": ((0.055, 0.055, 0.06), 0.35, 0.0, None),
    "dark": ((0.075, 0.075, 0.08), 0.45, 0.0, None), "steel": ((0.365, 0.175, 0.105), 0.44, 0.0, None),
    "pull": ((0.62, 0.62, 0.61), 0.60, 0.4, None), "paint": ((0.80, 0.80, 0.78), 0.30, 0.0, None),
    "skired": ((0.70, 0.07, 0.06), 0.60, 0.0, None), "skiblue": ((0.09, 0.30, 0.52), 0.60, 0.0, None),
    "cream": ((0.90, 0.88, 0.82), 0.60, 0.0, None), "asphalt": ((0.215, 0.217, 0.225), 0.14, 0.0, None),
    # The light of a building mesh is on day and night. In sunlight the paint color wins, at night the light does
    "red": ((0.72, 0.024, 0.018), 0.38, 0.0, (0.98, 0.06, 0.035)),
    "warm": ((1.0, 0.86, 0.66), 0.50, 0.0, (1.0, 0.86, 0.66)),
    "sky": ((0.80, 0.83, 0.84), 0.62, 0.0, (0.72, 0.60, 0.44)),
}
BAND_PX_1024.update({n: (224 + 32 * i, 8, 248 + 32 * i, 32) for i, n in enumerate(SWATCHES)})
FLAT_KEY = {"hook_yellow": "yellow", "hook_black": "black", "case_dark": "dark", "pull_steel": "pull", "light_warm": "warm",
            "skylight": "sky", "ski_red": "skired", "ski_blue": "skiblue", "ski_cream": "cream", "led_red": "red", "road_paint": "paint",
            "road_side": "asphalt"}
FLAT_PART = ("clip_", "snowfoot_", "snowrail_", "skybar_", "kick_")          # small steel: a mip margin each would cost more than it shows
PLATE_RGB = (0.040, 0.041, 0.046)            # the board: black, but not the zero that draws as a hole
ICON_RGB, ICON_GLOW = (0.90, 0.90, 0.88), 0.62
AMBER, AMBER_GLOW = (0.98, 0.74, 0.34), (1.0, 0.77, 0.38)                    # also the ink and the light of the digit tiles
BLADE_RGB, BLADE_GLOW = (0.93, 0.92, 0.88), 0.42

DENSITY = {"pad_top_": 0.50, "pad_edge_": 0.50, "pad_ramp_": 0.55, "pad_warn_": 0.55, "pad_band_": 0.55, "pad_cross_": 0.55, "pad_walk_": 0.55,
           "plank_": 1.45, "ceil_": 0.95, "roof_": 0.80, "roofedge_": 0.70, "post_": 1.15, "beam_": 0.95, "beamf_": 0.95, "rafter_": 0.95,
           "crossb_": 0.95, "arm_": 0.95, "strut_": 0.95, "plate_": 1.40, "tower_": 1.25, "towerpost_": 1.0, "towerrail_": 1.0, "towercap_": 0.90,
           "pfs_": 1.40, "pfr_": 1.40, "plinth_": 1.25, "plinthcap_": 0.90, "planter": 0.80, "slat_": 1.0, "gatebeam_": 1.0, "lightrail_": 0.70,
           "gutter_": 0.60, "pipe_": 0.70, "block_": 0.50, "blade_": 1.0, "wallcap_": 1.0, "skyframe_": 0.60}
EDGES = D.EDGE_ROUND_PREFIXES + ("gatebeam_", "roofedge_")
#: boards of one wall family share one draw of scan boards, so the three platform walls can share their texels
WALL = {"1": "p", "2": "p", "3": "p"}


def flat_of(name, key):
    return "steel" if name.startswith(FLAT_PART) else FLAT_KEY.get(key)


def band_rects(A):
    return {k: tuple(p / 1024.0 for p in px) for k, px in BAND_PX_1024.items()}


# ---------------------------------------------------------------------------------------------------------------- band
def _icon(kind):
    """The clock and the seated person, as triangles in a box of 2 x 2. Signs that need no translation."""
    ring = lambda cx, cy, r, n=28: [(cx + r * math.cos(2 * math.pi * i / n), cy + r * math.sin(2 * math.pi * i / n)) for i in range(n)]
    if kind == "clock":
        o, i_ = ring(0, 0, 1), ring(0, 0, 0.80)
        F = [[o[i], o[(i + 1) % 28], i_[(i + 1) % 28], i_[i]] for i in range(28)]
        F += [[(-0.08, -0.08), (0.08, -0.08), (0.08, 0.62), (-0.08, 0.62)], [(-0.08, -0.08), (0.50, -0.08), (0.50, 0.08), (-0.08, 0.08)]]
    else:
        F = [ring(-0.22, 0.72, 0.25), [(-0.48, -0.30), (0.02, -0.30), (0.02, 0.40), (-0.48, 0.40)], [(-0.48, -0.42), (0.52, -0.42), (0.52, -0.12), (-0.48, -0.12)],
             [(0.26, -0.98), (0.52, -0.98), (0.52, -0.12), (0.26, -0.12)], [(-0.80, -0.62), (0.10, -0.62), (0.10, -0.50), (-0.80, -0.50)],
             [(-0.80, -0.62), (-0.62, -0.62), (-0.62, 0.42), (-0.80, 0.42)]]
    return [(f[0], f[i], f[i + 1]) for f in F for i in range(1, len(f) - 1)]


def paint_band(A, out_dir, name):
    """The four band maps as files, and the whole emissive map as an array."""
    rects = band_rects(A)
    base, nrm, msk, ctl, emis = (np.zeros((A, A, 4), np.float32) for _ in range(5))
    base[..., 3] = emis[..., 3] = 1.0
    nrm[...] = (0.5, 0.5, 1.0, 1.0)

    def area(key):
        sl = cs2_compose._rect_slices(rects[key], A)
        return sl, sl[0].stop - sl[0].start, sl[1].stop - sl[1].start

    def ink(key, tris, wm, hm, rgb, glow=None):
        sl, h, w = area(key)
        cov = welcome_sign._tri_coverage(tris, w, h, w / wm, h / hm)[..., None]
        base[sl][..., 0:3] = base[sl][..., 0:3] * (1 - cov) + np.array(rgb, np.float32) * cov
        if glow is not None:
            emis[sl][..., 0:3] = np.maximum(emis[sl][..., 0:3], np.array(glow, np.float32) * cov)

    size = lambda F: {n: ((Vector(q[1]) - Vector(q[0])).length, (Vector(q[3]) - Vector(q[0])).length) for n, q in F}
    faces, plates = size(S.live_faces()), size(S.plate_faces())
    for key, face in (("plate", "pylonf"), ("screen", "1f")):
        sl, h, w = area(key)
        (wm, hm), (wp, hp) = faces[face], plates[face]          # the fields count in the live face, the plate around it is larger
        base[sl][..., 0:3] = PLATE_RGB
        msk[sl][..., 3] = 0.42
        for what, u, v, fw, fh in S.digit_fields(face):
            cx, cy, r = (u - 0.5) * wm, (v - 0.5) * hm, fh * hm / 2
            if what == "colon":
                T, _s = S.glyphs(":", "digits", fw * wm, fh * hm, res=6)
                ink(key, [tuple((x + cx, y + cy) for x, y in t) for t in T], wp, hp, AMBER, AMBER_GLOW)
            elif not fw:
                ink(key, [tuple((x * r + cx, y * r + cy) for x, y in t) for t in _icon(what)], wp, hp, ICON_RGB, [ICON_GLOW * c for c in ICON_RGB])
    for k in range(S.BAYS):
        key = f"n{k + 1}"
        sl, _h, _w = area(key)
        base[sl][..., 0:3] = PLATE_RGB
        msk[sl][..., 3] = 0.42
        T, _s = S.glyphs(str(k + 1), "digits", 0.35, 0.476, res=8)
        ink(key, T, 0.50, 0.61, BLADE_RGB, [BLADE_GLOW * c for c in BLADE_RGB])
    for key, (rgb, smooth, metal, glow) in SWATCHES.items():
        sl, _h, _w = area(key)
        base[sl][..., 0:3], msk[sl][..., 0], msk[sl][..., 3] = rgb, metal, smooth
        if glow is not None:
            emis[sl][..., 0:3] = glow
    os.makedirs(out_dir, exist_ok=True)
    paths = {}
    for arr, m, is_data in ((base, "BaseColor", False), (nrm, "Normal", True), (msk, "MaskMap", True), (ctl, "ControlMask", True)):
        paths[m] = os.path.join(out_dir, f"{name}_band_{m}.png")
        cs2_asset._write_png_raw(paths[m], f"{name}Band{m}", arr, A, is_data)
    return paths, emis


# ---------------------------------------------------------------------------------------------------------------- UVs
class Faces:
    """The joined mesh by part: name -> polygons, in the authoring frame."""

    def __init__(self, obj, table):
        self.me = obj.data
        self.lay = self.me.uv_layers[cs2_bake.TILE_LAYER]
        self.uv = cs2_uv.loop_uvs(self.lay)
        pv = cs2_compose.part_indices(self.me)
        self.by = {}
        for p in self.me.polygons:
            self.by.setdefault(table[int(pv[p.index]) - 1], []).append(p)

    def co(self, li):
        return self.me.vertices[self.me.loops[li].vertex_index].co

    def loops(self, p):
        return range(p.loop_start, p.loop_start + p.loop_total)

    def done(self):
        cs2_uv.set_loop_uvs(self.lay, self.uv)


right_of = lambda n: Z.cross(Vector((n.x, n.y, 0))).normalized()             # image right on a wall, seen from outside


def set_uvs(obj, table, axes, keys):
    """UVTile for all textured parts: bars as strips, flat boxes unfolded, one scan board per plank, the curbs as straight strips."""
    D.uv_prisms(obj, table, axes)
    f = Faces(obj, table)
    tile = {k: K.square_tile_m(m) for k, m in K.BLDG_MATERIALS.items() if m.set}
    tp = S.tp
    rows = D.scan_board_rows(tp["wall_boards"], tp["wall_set"])
    ok = [i for i in range(len(rows)) if i not in tp["wall_skip"]]
    picks, ceil_at = {}, {}
    for n, polys in f.by.items():
        part = n.split("_")
        if part[0] == "plank":
            fam = WALL.get(part[1], part[1])
            zs = [f.co(li).z for p in polys for li in f.loops(p)]
            za, zb = min(zs), max(zs)
            for p in polys:
                if abs(p.normal.z) > 0.9:
                    continue
                r = right_of(p.normal)
                side = "f" if r.x + r.y > 0 else "b"
                if (fam, side) not in picks:
                    rng = random.Random(f"{S.SEED}{fam}{side}")
                    picks[fam, side] = [rng.choice(ok)]
                    while len(picks[fam, side]) < 16:       # never one scan board twice within three
                        picks[fam, side].append(rng.choice([i for i in ok if i not in picks[fam, side][-3:]]))
                    ceil_at[fam, side] = rng.random() * 5
                v0, v1 = rows[picks[fam, side][int(part[2])]]
                for li in f.loops(p):
                    c = f.co(li)
                    f.uv[li] = (ceil_at[fam, side] + r.dot(c) / tp["wall_tile"], v0 + (c.z - za) / max(zb - za, 1e-6) * (v1 - v0))
        elif part[0] == "ceil":
            rng = random.Random(f"{S.SEED}ceil{'m' if part[1] == 'm' else 'p'}")
            du, dv = rng.random(), rng.randrange(tp["ceil_boards"]) / tp["ceil_boards"]
            for p in polys:
                for li in f.loops(p):                        # the boards run along the shed
                    c = f.co(li)
                    f.uv[li] = (du + c.y / tp["ceil_tile"], dv + c.x / tp["ceil_tile"])
        elif part[0] == "slat":
            ls = [li for p in polys for li in f.loops(p)]     # one scan board around the whole slat: no seam on its faces
            lo, hi = min(f.uv[li][1] for li in ls), max(f.uv[li][1] for li in ls)
            v0, v1 = rows[ok[int(part[1][1:]) % len(ok)]]              # slat_a0 to slat_c8
            for li in ls:
                f.uv[li] = (f.uv[li][0] * tile["steel_ox"] / tp["wall_tile"], v0 + (f.uv[li][1] - lo) / (hi - lo) * (v1 - v0))
        elif part[0] == "plinthcap":
            T, top = tile[keys[n]], max(f.co(li).z for p in polys for li in f.loops(p))
            for p in polys:
                a, b = (1.0 if v > 0.5 else -1.0 if v < -0.5 else 0.0 for v in p.normal[:2])
                for li in f.loops(p):
                    c = f.co(li)
                    f.uv[li] = ((c.x + a * (top - c.z)) / T, (c.y + b * (top - c.z)) / T)
        elif n.startswith("pad_edge_"):
            T, s, row = tile[keys[n]], 0.0, 0
            top = max(f.co(li).z for p in polys for li in f.loops(p))
            level = [p for p in polys if p.normal.z > 0.5]
            for p in (p for p in polys if p.normal.z <= 0.5):
                e = right_of(p.normal)
                q = [f.co(li).copy() for li in f.loops(p)]
                a = min(q, key=lambda c: c.dot(e))
                L = max((c - a).dot(e) for c in q)
                ends = {(round(c.x, 3), round(c.y, 3)) for c in q}
                if s + L > 12.0:
                    s, row = 0.0, row + 1
                mate = next(t for t in level if ends <= {(round(f.co(li).x, 3), round(f.co(li).y, 3)) for li in f.loops(t)})
                for t in (p, mate):
                    for li in f.loops(t):
                        c = f.co(li)
                        inward = abs((c - a).dot(p.normal)) if t is mate else 0.0
                        f.uv[li] = ((s + (c - a).dot(e)) / T, ((c.z if t is p else top) + inward) / T + 3 * row)
                s += L
    f.done()


def set_band_uvs(obj, table, A, keys):
    """Printed faces read their rect the right way round, one-color parts read their swatch. All other islands move out of the band."""
    rects = band_rects(A)
    f = Faces(obj, table)
    quads = {f"ledface_l_{n}": ("plate" if n.startswith("pylon") else "screen", q) for n, q in S.plate_faces()}
    for k in range(S.BAYS):
        y, d = S.sign_at(k)
        x = S.xd(d)
        for tag, sy in (("f", 1), ("b", -1)):               # seen from +Y, image right is +X in the authoring frame
            q = [(x - sy * -0.25, y, 2.57), (x + sy * -0.25, y, 2.57), None, (x - sy * -0.25, y, 3.18)]
            quads[f"ledface_n{k}{tag}"] = (f"n{k + 1}", q)
    band = []
    for n, polys in f.by.items():
        flat = flat_of(n, keys[n])
        if n in quads:
            rect, q = quads[n]
            (u0, v0, u1, v1), o = rects[rect], Vector(q[0])
            ex, ey = Vector(q[1]) - o, Vector(q[3]) - o
            for p in polys:
                if right_of(p.normal).dot(ex) <= 0:
                    raise RuntimeError(f"{n}: the printed face is mirrored")
                band.append(p.index)
                for li in f.loops(p):
                    c = f.co(li) - o
                    f.uv[li] = (u0 + c.dot(ex) / ex.length_squared * (u1 - u0), v0 + c.dot(ey) / ey.length_squared * (v1 - v0))
        elif flat:
            u0, v0, u1, v1 = rects[flat]
            for p in polys:                                  # a circle in the swatch: every face keeps a real area
                band.append(p.index)
                for j, li in enumerate(f.loops(p)):
                    a = 2 * math.pi * j / p.loop_total
                    f.uv[li] = (0.5 * (u0 + u1) + 0.28 * (u1 - u0) * math.cos(a), 0.5 * (v0 + v1) + 0.28 * (v1 - v0) * math.sin(a))
    f.done()
    me, uv = f.me, f.uv
    others = sorted(set(range(len(me.polygons))) - set(band))
    start, total = cs2_uv.face_loop_table(me)
    for isl in cs2_uv.uv_islands(me, f.lay, faces=others):
        idx = np.concatenate([np.arange(start[i], start[i] + total[i]) for i in isl])
        uv[idx, 0] += math.ceil(2.0 - float(uv[idx, 0].min()))
    f.done()
    if sorted(cs2_uv.pinned_faces(me, f.lay, list(rects.values()))) != sorted(band):
        raise RuntimeError("the faces in the band are not the band's faces")
    return rects


def plank_panels(mesh, uv, start, total, free):
    """The boards of one wall side as ONE island, laid out as they stand (meters). See ski_bus_depot._plank_panels."""
    names = cs2_compose.read_part_table(mesh)
    pid = cs2_compose.part_indices(mesh)
    groups, box = {}, {}
    co = lambda li: mesh.vertices[mesh.loops[li].vertex_index].co
    for i in free:
        n = names[int(pid[i]) - 1]
        if not n.startswith("plank_"):
            continue
        box.setdefault(n, []).extend(co(li) for li in range(start[i], start[i] + total[i]))
        groups[i] = n
    for i, n in list(groups.items()):
        c = box[n]
        thin = 0 if max(p.x for p in c) - min(p.x for p in c) < max(p.y for p in c) - min(p.y for p in c) else 1
        lo, hi = min(p[thin] for p in c), max(p[thin] for p in c)
        nv = mesh.polygons[i].normal
        edge = abs(nv.z) > 0.9
        s = 1.0 if edge or nv[thin] > 0 else -1.0
        r = right_of(Vector((s, 0, 0)) if thin == 0 else Vector((0, s, 0)))
        for li in range(start[i], start[i] + total[i]):
            p = co(li)
            uv[li] = (r.dot(p), p.z + (math.copysign(D.BOARD_EDGE_BAND, nv.z) * (hi - p[thin]) / max(hi - lo, 1e-6) if edge else 0.0))
        groups[i] = f"{n.split('_')[1]}{'+' if s > 0 else '-'}"
    return groups


# ---------------------------------------------------------------------------------------------------------------- sharing
NO_SHARE = ("ledface_", "tower_", "plinth_")


def share_groups(obj, table, keys):
    """Equal parts (one shape, moved) read one island. Their dirt depends on the height or the place on the slope only."""
    f = Faces(obj, table)
    co = np.array([v.co[:] for v in f.me.vertices])
    pts = lambda p: co[[f.me.loops[li].vertex_index for li in f.loops(p)]]
    seen, groups, rep = {}, [], {}
    for n in sorted(f.by):
        if n.startswith(NO_SHARE) or flat_of(n, keys[n]):
            continue
        c = [pts(p) for p in f.by[n]]
        lo = np.min([q.min(0) for q in c], 0)
        sig = (keys[n], n.split("_")[0], len(c), tuple(np.round(np.max([q.max(0) for q in c], 0) - lo, 2)))
        for m, d in seen.setdefault(sig, []):
            t = c[0][0] - d["pts"][0][0]
            if all(len(a) == len(b) and np.abs(a - b - t).max() < 2e-3 for a, b in zip(c, d["pts"])):
                d["same"].append(n)
                break
        else:
            seen[sig].append((n, dict(pts=c, same=[])))
    for lst in seen.values():
        for n, d in lst:
            if d["same"]:
                groups.append(([p.index for p in f.by[n]], [[p.index for p in f.by[m]] for m in d["same"]]))
                rep[n] = 1 + len(d["same"])
    return groups, rep


# ---------------------------------------------------------------------------------------------------------------- weathering
def paint(me, A, table, base, msk, _tp):
    """The small stop's weathering (ski_bus_depot.paint_weather_v1) for this plan: soft, low in contrast, every mark 5 cm or
    wider. Returns the relief in meters and changes base (linear) and msk in place."""
    P, N, part = D.world_fields(me, A)
    P, N = P.astype(np.float32), N.astype(np.float32)
    h = np.zeros((A, A), np.float32)
    nz, step, luma = D.Noise(S.SEED), D.smoothstep, D.LUMA.astype(np.float32)
    ids = {n: i + 1 for i, n in enumerate(table)}
    vs = np.array([(-v.co.y, v.co.x, v.co.z) for v in me.vertices], np.float32)          # authoring frame
    pv, boxes = cs2_compose.part_indices(me), np.zeros((len(table) + 1, 2, 3), np.float32)
    group = {}
    for p in me.polygons:
        group.setdefault(int(pv[p.index]), set()).update(p.vertices)
    for i, vi in group.items():
        q = vs[list(vi)]
        boxes[i] = q.min(0), q.max(0)
    named = lambda *pre: [i for n, i in ids.items() if n.startswith(pre) and i in group]

    class Sel:
        def __init__(self, *pre):
            self.i = np.nonzero(np.isin(part, named(*pre)))
            self.x, self.y, self.z = (P[self.i][..., k] for k in range(3))
            self.n = N[self.i]
            self.box = boxes[part[self.i]]
            self.c = base[self.i[0], self.i[1], :3]

        def put(self, smooth=None, relief=None):
            base[self.i[0], self.i[1], :3] = self.c
            if smooth is not None:
                msk[self.i[0], self.i[1], 3] = np.clip(msk[self.i[0], self.i[1], 3] + smooth, 0, 1)
            if relief is not None:
                h[self.i] += relief

    v3 = lambda *c: np.array(c, np.float32)
    # steel: even satin paint, road salt at the feet, a rust line and a weld where a post meets its plate
    s = Sel("post_", "beam", "rafter_", "crossb_", "plate_", "towerpost_", "towerrail_", "towercap_", "pfs_", "pfr_", "wallcap_", "roofedge_",
            "arm_", "strut_", "gatebeam_", "gutter_", "pipe_", "block_", "skyframe_", "lightrail_")
    m = nz.fbm(s.x / 0.9 + 3, s.y / 0.9, s.z / 1.4)
    s.c = s.c * (0.94 + 0.12 * m)[..., None]
    zz = s.z - S.SLAB
    haze = (1.0 - step(0.02, 0.50, zz + 0.16 * (nz(s.x / 0.3, s.y / 0.3, s.z / 0.3) - 0.5)))[..., None]
    s.c = s.c * (1 - 0.12 * haze) + v3(0.214, 0.178, 0.147) * (0.12 * haze)
    s.c *= 1.0 + np.exp(-((zz - 0.042) / 0.05) ** 2)[..., None] * v3(0.10, -0.08, -0.20)
    s.put(-0.30 * haze[..., 0] + 0.05 * (m - 0.5), 0.002 * nz.fbm(s.x / 0.10 + 7, s.y / 0.10, s.z / 0.14))
    s = Sel("plate_")                                        # four bolts on each foot plate
    c, r = 0.5 * (s.box[:, 0] + s.box[:, 1]), 0.5 * (s.box[:, 1] - s.box[:, 0])
    dist = np.hypot(np.abs(s.x - c[:, 0]) - 0.72 * r[:, 0], np.abs(s.y - c[:, 1]) - 0.72 * r[:, 1])
    dome = np.clip(1 - (dist / 0.022) ** 2, 0, 1) * (s.n[..., 2] > 0.9)
    s.c = s.c * (1 + 0.5 * dome - 0.40 * step(0.038, 0.024, dist) * (dist > 0.022) * (s.n[..., 2] > 0.9))[..., None]
    s.put(0.1 * dome, 0.008 * dome)
    # boards: a little color from board to board, gray where the snow lies against the wall, damp ends
    rng = np.random.default_rng(S.SEED + 3)
    per = np.ones((len(table) + 1, 3), np.float32)
    tone = {}
    for n in sorted(ids):
        if n.startswith(("plank_", "slat_")):
            a = n.split("_")
            k = (WALL.get(a[1], a[1]), a[2]) if len(a) > 2 else ("slat", a[1][1:])
            if k not in tone:
                l, hue = rng.uniform(0.90, 1.10), rng.uniform(-0.035, 0.035)
                tone[k] = (l * (1 + hue), l, l * (1 - hue * 1.5))
            per[ids[n]] = tone[k]
    s = Sel("plank_", "slat_")
    s.c = s.c * per[part[s.i]] * (0.95 + 0.10 * nz.fbm((s.x + s.y) / 0.9, s.z / 0.5, 9.0))[..., None]
    zz = s.z - s.box[:, 0, 2] + (s.box[:, 0, 2] - S.SLAB)
    splash = (1 - step(0.10, 0.60, zz + 0.10 * (nz((s.x + s.y) / 0.4, s.z / 0.4, 1.0) - 0.5)))[..., None]
    gray = (s.c @ luma)[..., None]
    s.c = (gray + (s.c - gray) * (1 - 0.25 * splash)) * (1 - 0.08 * splash)
    ends = 1 - step(0.0, 0.10, np.minimum(np.minimum(s.y - s.box[:, 0, 1], s.box[:, 1, 1] - s.y) + 9 * (s.box[:, 1, 1] - s.box[:, 0, 1] < 0.2),
                                          np.minimum(s.x - s.box[:, 0, 0], s.box[:, 1, 0] - s.x) + 9 * (s.box[:, 1, 0] - s.box[:, 0, 0] < 0.2)))
    s.c = s.c * (1 - 0.10 * ends)[..., None]
    s.put(-0.10 * splash[..., 0])
    s = Sel("ceil_")
    s.c = s.c * (0.94 + 0.12 * nz.fbm(s.y / 1.1 + 40, s.x / 0.5, 2.0))[..., None]
    s.put()
    # weathering steel: slow drift, fine streaks down, darker runs under the rails
    s = Sel("tower_", "planterwall_", "blade_")
    drift = nz.fbm(s.y / 0.9 + s.x, s.z / 1.8, 5.0 + s.x, 3)
    hue = step(0.35, 0.65, nz.fbm(s.y / 1.3 + 2 * s.x, s.z / 2.2, 27.0, 2))[..., None]
    streak = nz.fbm((s.y + s.x) / 0.15, s.z / 2.4, 11.0, 3)
    s.c = s.c * (0.90 + 0.20 * drift)[..., None] * (v3(0.96, 1.0, 1.04) * (1 - hue) + v3(1.06, 1.0, 0.92) * hue)
    s.c = s.c * (0.94 + 0.12 * (0.6 * streak + 0.4 * nz.fbm((s.y + s.x) / 0.30, s.z / 3.2, 17.0, 2)))[..., None]
    runs = np.zeros_like(s.z)
    for zr in (2.35, 3.60, S.PY_BOARD[0], 5.67, 8.16):
        dz = zr - s.z
        runs = np.maximum(runs, (dz > 0) * (1 - step(0.0, 0.8, dz)))
    runs = runs * step(0.28, 0.62, streak) * np.isin(part[s.i], named("tower_"))
    s.c = s.c * (1 - runs[..., None] * v3(0.20, 0.23, 0.24))
    low = (1 - step(S.SLAB, 0.55, s.z))[..., None] * np.isin(part[s.i], named("planterwall_"))[..., None]
    s.c = s.c * (1 + low * v3(0.08, -0.03, -0.10))
    s.put(-0.05 * runs - 0.04 * (drift - 0.5))
    # stone: damp and dark at the foot
    s = Sel("plinth_")
    foot = (1 - step(0.0, 0.22, s.z - S.SLAB + 0.08 * (nz((s.x + s.y) / 0.25, s.z / 0.25, 3.0) - 0.5)))[..., None]
    s.c = s.c * (1 - foot * v3(0.18, 0.17, 0.15))
    s.put()
    # roof sheets: soft streaks down the slope, sheet laps, dirt along the low edge
    s = Sel("roof_")
    up, sign = (s.z - s.box[:, 0, 2]) / S.SLOPE, s.x
    st = nz.fbm(s.y / 0.22, sign / 2.6, 41.0, 3)
    dirt = 1 - step(0.0, 1.2, up + 0.5 * (st - 0.5))
    lap = 12 * D.CORR_PITCH_V1
    line = 1 - step(0.015, 0.045, np.abs(((s.y / lap + 0.5) % 1.0) - 0.5) * lap)
    s.c = s.c * (0.92 + 0.16 * st)[..., None] * (1 - 0.18 * dirt)[..., None] * (1 - 0.12 * line)[..., None]
    s.put(-0.06 * dirt, -0.003 * line)
    # concrete: wide soft stains, saw joints, a rust halo at the feet, darker at the curb
    s = Sel("pad_top_", "pad_edge_", "pad_ramp_", "pad_band_", "pad_warn_", "pad_cross_", "pad_walk_")
    up = s.n[..., 2] > 0.8
    s.c = s.c * (0.93 + 0.14 * nz.fbm(s.x / 1.9, s.y / 1.9, 51.0, 3))[..., None] * (0.97 + 0.06 * nz.fbm(s.x / 0.25, s.y / 0.25, 53.0, 2))[..., None]
    slabs = np.isin(part[s.i], named("pad_top_")) & up
    gap = np.minimum(np.abs(((s.x / 2.4 + 0.5) % 1) - 0.5), np.abs(((s.y / 2.4 + 0.5) % 1) - 0.5)) * 2.4
    joint = (1 - step(0.014, 0.042, gap)) * slabs
    s.c = s.c * (1 - 0.30 * joint)[..., None]
    feet = np.zeros_like(s.x)
    for i in named("plate_"):
        c = 0.5 * (boxes[i, 0] + boxes[i, 1])
        near = (np.abs(s.x - c[0]) < 0.9) & (np.abs(s.y - c[1]) < 0.9)
        feet[near] = np.maximum(feet[near], np.exp(-((s.x[near] - c[0]) ** 2 + (s.y[near] - c[1]) ** 2) / 0.30 ** 2))
    s.c = s.c * (1 - (feet * up)[..., None] * v3(0.08, 0.16, 0.24))
    wall = (1 - step(0.0, 0.13, s.z)) * ~up
    s.c = s.c * (1 - 0.14 * wall)[..., None]
    s.put(None, -0.007 * joint)
    # the zebra of the walk: bars across it in every bay lane, a little worn
    for k in range(S.BAYS):
        s = Sel(f"pad_cross_{k}")
        depth = S.HALF - s.x - S.curb_d(k)
        end = (S.curb_d(k + 1) - 3.05 if k < S.BAYS - 1 else 37.25) - S.curb_d(k)
        t = depth - (0.45 if not k else 0.40)
        n = math.floor((end - 0.45 - 0.40) / 1.0)
        a = 0.02
        bar = step(-a, a, t % 1.0) * (1 - step(0.5 - a, 0.5 + a, t % 1.0)) * (t > -a) * (t < n + 0.6) * (s.n[..., 2] > 0.8)
        wear = 0.80 + 0.20 * step(0.28, 0.44, nz.fbm(s.x / 0.30, s.y / 0.30, 91.0, 3))
        cov = (bar * wear)[..., None]
        s.c = s.c * (1 - cov) + v3(0.60, 0.60, 0.57) * cov
        s.put()
    return h


# ---------------------------------------------------------------------------------------------------------------- the build
def tris_of(o):
    return cs2_asset.tri_count(o)


def run(a):
    if not bpy.app.background:
        raise RuntimeError("headless only (PIPELINE section 2)")
    out = os.path.abspath(a.out)
    if os.path.normcase(os.path.join("assets", "import")) in os.path.normcase(out):
        raise RuntimeError("--out must not be under assets/import")
    t0, A, name = time.perf_counter(), int(a.tex), cs2_asset.validate_asset_name(S.NAME)
    folder, work = os.path.join(out, name), os.path.join(out, "_work")
    os.makedirs(folder, exist_ok=True)
    welcome_sign.clear_scene()
    parts = [(o, D.BAND_KEY if k == S.FACE else k) for o, k in S.build()]
    import cs2_fittings
    gl = cs2_fittings.audit_glass(types.SimpleNamespace(key="busstation", yaw_deg=90.0), parts, texpass="v1", pane_prefixes=("glass_",))
    print(f"[station] glass gate: {gl['panes']} panes, {len(gl['violations'])} structural, {len(gl['proud'])} proud trim")
    keys = {o.name: k for o, k in parts}
    parts = [(o, D.BAND_KEY if flat_of(o.name, k) else k) for o, k in parts]        # a part that reads a swatch bakes from the band
    used = sorted({k for _o, k in parts})
    axes = {o.name: tuple(o["prism_axis"]) for o, _k in parts if "prism_axis" in o}
    cs2_uv.set_density(parts, DENSITY)
    table = cs2_asset.tag_parts(parts)
    K.strip_uv_layers(parts)
    proj = dict(K.projection_specs([k for k in used if k != D.BAND_KEY]))
    proj[D.BAND_KEY] = cs2_bake.MaterialSpec(albedo=(0.8, 0.8, 0.8), metres_per_tile=1.0)
    cs2_bake.material_sources(proj, parts)
    K.retile([(o, k) for o, k in parts if k != D.BAND_KEY], proj)
    obj = S.join(parts, name)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=D.WELD_M)
    bpy.ops.object.mode_set(mode="OBJECT")
    cs2_asset.store_part_table(obj, table)
    cs2_asset.shade_by_angle(obj, D.SHADE_ANGLE, weighted=True)
    set_uvs(obj, table, axes, keys)
    rects = set_band_uvs(obj, table, A, keys)
    cs2_asset.orient_for_net(obj)
    glass = cs2_submesh.split_submesh(obj, table, ("glass_",), "Gls")
    base = {"lod0": K.check_base_mode(obj, table, "engine", S.GROUND)["verdict"]}
    n0 = K.assert_budget(obj, S.BUDGET, 0)
    tris = dict(lod0=n0, glass=tris_of(glass))
    hashes = dict(lod0=D.mesh_hash(obj, layers=(), attrs=False), glass=D.mesh_hash(glass))
    groups, shared = share_groups(obj, table, keys)
    pack = {}

    def pack_hook(*x, **kw):
        pack.update(D.depot_pack_v1(*x, panels=plank_panels, **kw))
        return dict(pack)
    saved, cs2_uv._pack_layout = cs2_uv._pack_layout, pack_hook
    try:
        if a.dry_pack:
            obj.data.uv_layers.active = obj.data.uv_layers[cs2_bake.TILE_LAYER]
            cs2_uv.pack_unique(obj, A, list(rects.values()), margin_px=welcome_sign.pack_margin(A), share=groups)
        else:
            band_paths, emis = paint_band(A, work, name)
            area = K.area_report(obj, sizes=(A,), table=table)
            specs, info = K.material_specs([k for k in used if k != D.BAND_KEY], area["predicted_ppm_w1"][A])
            controls = dict(S.tp["controls"], cedar_dark=S.tp["controls"]["cedar"])
            controls["corten"] = dict(controls["corten"], contrast=0.95, flatten_m=0.8)      # the pylon is one large rusty sheet, seen from far
            for k in ("pad_edge", "pad_warn", "band_red"):
                controls[k] = controls["pad_concrete"]
            specs = D.controlled_specs(specs, info, work, controls)
            sources = {}
            for i, k in enumerate(used):
                if k == D.BAND_KEY:
                    sources[i] = cs2_bake.SourceSet(base=band_paths["BaseColor"], normal=band_paths["Normal"], normal_convention="GL",
                                                    mask=band_paths["MaskMap"], control=band_paths["ControlMask"], uv=None, slot=0, recolor_albedo=False)
                else:
                    sources[i] = replace(cs2_bake._resolve_spec(cs2_bake._as_material_spec(specs[k], k), k), uv=cs2_bake.TILE_LAYER)
            hook = D.make_post(obj, band_paths, A, table, rects, S.tp, paint=paint, edges=EDGES)
            bpy.context.scene.world = bpy.context.scene.world or bpy.data.worlds.new("World")
            bpy.context.scene.world.light_settings.distance = 1.0
            rep = cs2_bake.bake_unique(obj, folder, name, A, sources, reserved=list(rects.values()), margin_px=welcome_sign.pack_margin(A),
                                       ao_samples=a.ao_samples, post_compose=hook, emissive=False, src_uv=cs2_bake.TILE_LAYER, share=groups)
            if not hook.done:
                raise RuntimeError("post hook did not run")
            cs2_asset._write_png_raw(os.path.join(folder, f"{name}_Emissive.png"), f"{name}Emissive", emis, A, False)
            print(f"[station] bake {rep['seconds']}")
    finally:
        cs2_uv._pack_layout = saved
    dens = D.density_table(obj, table, A, keys)
    D.print_density(dens)
    if a.dry_pack:
        print(f"PASS ski_bus_station_bake: DRY PACK {n0} tris, tex {A}, w=1 {pack['w1_px_per_m']} px/m, fill {pack['fill']}, shared {sum(shared.values())}")
        return
    hashes["lod0_shipped"] = D.mesh_hash(obj)
    c = np.array([v.co[:] for o in (obj, glass) for v in o.data.vertices])
    lo, hi = c.min(0), c.max(0)
    box = {k: [round(float(v), 3) for v in q] for k, q in (("min", (-hi[0], lo[2], -hi[1])), ("max", (-lo[0], hi[2], -lo[1])))}
    cs2_asset.export_fbx(obj, os.path.join(folder, f"{name}.fbx"))
    cs2_submesh.export_submeshes(glass, name, "Gls", folder, lods=(1,))
    lods = S.lod_levels(obj, name, table)
    for i, lod in enumerate(lods, 1):
        tris[f"lod{i}"] = tris_of(lod)
        base[f"lod{i}"] = K.check_base_mode(lod, table, "engine", S.GROUND)["verdict"]
        hashes[f"lod{i}"] = D.mesh_hash(lod)
        cs2_asset.export_fbx(lod, os.path.join(folder, f"{name}_LOD{i}.fbx"))
    if tris["lod1"] > 0.5 * n0 or tris["lod2"] > S.BUDGET.lod2_cap:
        raise RuntimeError(f"LOD chain over the rule: {tris}")
    path = cs2_asset.write_settings(folder, name, supplied_lods=(1, 2))
    with open(path, encoding="utf-8") as f:                  # the far levels glow only if their surface has the emissive map too
        st = json.load(f)
    st["sharedAssets"].update({f"{name}_LOD{k}_Emissive.png": f"{name}_Emissive.png" for k in (1, 2)})
    with open(path, "w", encoding="utf-8") as f:
        json.dump(st, f, indent=2)
    obj.name = obj.data.name = name + "Src"
    for lod in lods:
        bpy.data.objects.remove(lod, do_unlink=True)
    findings, summary = cs2_validate.validate_asset_folder_ex(folder, name, {
        "kind": "building", "lod0_cap": S.BUDGET.lod0_cap, "lod2_cap": S.BUDGET.lod2_cap, "hero": True, "expected_lods": (1, 2),
        "expected_submeshes": ("Gls",), "max_texture": A, "base_mode": "engine", "lot_m": (8 * S.LOT[0], 8 * S.LOT[1])})
    back = {f"lod{k}": v for k, v in summary["tris"].items()}
    if back != {k: v for k, v in tris.items() if k != "glass"}:          # make-bus-station-prefab.js stops on another count
        raise RuntimeError(f"the FBX files hold {back} triangles, the model has {tris}")
    bad = [f for f in findings if f[0] in ("ERROR", "WARN")]
    for f in bad:
        print("   ", f)
    maps = sorted(f for f in os.listdir(folder) if f.endswith(".png"))
    cs2_validate.write_manifest(folder, name, dict(
        generator="ski_bus_station_bake.py", prefab=PREFAB, lot=list(S.LOT), args=dict(tex=A, ao_samples=a.ao_samples), tris=tris,
        budget=dict(lod0_cap=S.BUDGET.lod0_cap, lod1=S.BUDGET.lod1, lod2_cap=S.BUDGET.lod2_cap, vanilla_bus_station_02=[7712, 2524, 497]),
        bounds_game_m=box, hashes=hashes, engine_base=base, pack=pack, ppm_by_material=dens["material"], ppm_by_prefix=dens["prefix"],
        ppm_columns=["p50 px/m", "min px/m", "area m2", "tris"], share=shared,
        texture=dict(size=A, maps=maps, lods_share_lod0_maps=True, memory_mb_bc7_with_mips=round(len(maps) * A * A * 4 / 3 / 1048576, 1)),
        validate=dict(errors=[f[1:] for f in bad if f[0] == "ERROR"], warnings=[f[1:] for f in bad if f[0] == "WARN"])))
    if any(f[0] == "ERROR" for f in bad):
        raise RuntimeError("cs2_validate found errors")
    print(f"PASS ski_bus_station_bake: {name} {tris}, tex {A}, w=1 {pack['w1_px_per_m']} px/m, {time.perf_counter() - t0:.0f} s")


def main():
    ap = argparse.ArgumentParser(prog="ski_bus_station_bake.py")
    ap.add_argument("--out", required=True)
    ap.add_argument("--tex", type=int, default=4096, choices=(1024, 2048, 4096))
    ap.add_argument("--ao-samples", type=int, default=AO_SAMPLES)
    ap.add_argument("--dry-pack", action="store_true", help="the layout and its density table only")
    run(ap.parse_args(sys.argv[sys.argv.index("--") + 1:]))


if __name__ == "__main__":
    main()
