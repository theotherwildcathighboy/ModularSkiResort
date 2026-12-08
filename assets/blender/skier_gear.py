"""
skier_gear.py: worn gear for skiing citizens (1.1, skiers as citizens): skis, poles, snowboard.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/skier_gear.py -- \
            --out <preview dir> [--res 900]

Spec: docs/research/skiers-as-citizens/SKIS-POLES-ASSET-SPEC.md and SNOWBOARD-ASSET-SPEC.md (docs/ is local only).
This round renders previews only (the preview gate). Export comes after the owner's verdict.

CONVENTIONS (load-bearing)
- Authoring frame: +X = forward (ski tip / board nose = direction of travel), +Y = lateral, +Z = up, meters.
  cs2_asset.orient_for_net maps it to CS2 object space (+Z forward, +Y up) at export, as for every other prop of ours.
  The ride spike's stand-in (vanilla Skateboard01) has its long axis on CS2 +Z, the same as these meshes after export.
- Origin: skis and poles = the midpoint between the two boot points on the snow plane (ski base). The boot point is the
  ski's waist station, 0.45 L from the tail. Snowboard = the midpoint between the two binding centers on the base plane.
  One transform (the probe's SkiPose foot point) poses the gear with no offset table.
- Rigid, unanimated meshes. All motion comes from the transform. Every part is a closed solid (no one-sided strips),
  because a worn ski is seen from all sides, unlike a rack ski against a wall.
- Color: one mesh per prefab. The palette color is ColorVariation channel 0 at import (SKI_PALETTE_SRGB, the rack's
  palette). The previews only tint channel 0 parts to show the variants.
"""
import math
import os
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cs2_bldg import SKI_STATIONS, BOARD_STATIONS, SKI_PALETTE_SRGB  # noqa: E402

# ------------------------------------------------------------------------------------------------ constants
SKI_L = 1.65                  # SKI_SLABS["ski"] length
SKI_BOOT_S = 0.45             # boot point = waist station (s / L)
SKI_HALF_GAP = 0.10           # ski centerlines 0.20 m apart (ESTIMATE: the e-scooter clip's feet look closer than hip
                              # width in the q15 photos; measure with the hands. 0.24 floated the outside ski ~10 cm at 23 deg)
SKI_W = 1.3                   # worn skis are 1.3x the rack's half widths (107 / 86 / 127 mm, modern all-mountain): the rack
                              # widths read 2-3 px wide at 40 m
SKI_TH = 0.018                # ski thickness at the waist
SKI_TH_TIP = 0.007            # thickness at the tip end (tapers from the shovel)
# the rack stations plus two in-between tip stations, so the curl reads round from the side
SKI_ST = tuple(sorted(set(SKI_STATIONS) | {(0.935, 0.0375, 0.024), (0.985, 0.021, 0.051)}))
# Toe / heel pieces (DECISIONS 714, LOD0 only): x ranges from the boot point, heights above the top sheet, half width.
# Graphite, not black: black skis are 0.12 sRGB, so a black piece vanished on them; graphite reads on all 6 colors.
BIND_TOE = (0.15, 0.23)
BIND_HEEL = (-0.22, -0.12)
BIND_H_TOE, BIND_H_HEEL = 0.048, 0.065     # toe at the boot face; heel lever peak at x = -0.19
BIND_HW = 0.036
BIND_RGB = (0.30, 0.31, 0.33)
SKI_ST_LOD1 =((0.00, 0.041, 0.0), (0.80, 0.049, 0.0), (1.00, 0.020, 0.055))

POLE_L = 1.20
POLE_R = 0.011                # shaft radius (the rack's 11 mm, tapered to 7 mm at the tip). The shaft carries channel 0
POLE_R_TIP = 0.007            # (a galv shaft mirrored the snow and vanished at 40 m); the grip is black
GRIP_ABOVE = 0.06             # the fist wraps the grip's middle: the pole top sits this far up the axis past the hand
# Poles ride the BODY frame (origin = boot midpoint on the snow, axes before the 7 deg forward tilt; DECISIONS 718 stance:
# squat t 0.19 + 50 % ElectricScooterStopped). HAND measured by the stance spike (r8/stance-spike 08710e53) from calibrated
# side photos: forward / up +-0.04 m, lateral unverified (front photo pending); the far hand sits ~0.07 m higher (ignored,
# symmetric poles).
HAND = (0.45, 0.20, 1.07)
# Tips tucked back and up (a carving skier's tucked poles): the old tips (0.03 m up, 0.12 out) went 0.11 m under the snow
# at lean 25 deg. pole_clearance() is the margin check (spec, Build D).
# Critic D: splayed 6 deg out (thigh clearance ~7 cm, poles read apart from the legs at 40 m) and trailing longer.
POLE_TIP_Z = 0.32             # tip at (-0.40, +-0.32, 0.32), 48.5 deg from vertical
POLE_OUT = 0.12               # tip this much further out than the grip
BODY_TILT = 7.0               # deg, forward, applied by the code about the boot midpoint (previews only here)
GRIP_L, GRIP_R = 0.14, 0.015
BASKET_UP, BASKET_R = 0.10, 0.045

BOARD_L = 1.55
BOARD_TH = 0.011
BOARD_ST = tuple(sorted(set(BOARD_STATIONS) | {(0.018, 0.104, 0.042), (0.982, 0.104, 0.042)}))
BOARD_STANCE = 0.53           # binding center to center (0.34 L)
BOARD_ANGLES = (15.0, -6.0)   # front / rear binding angle (deg), a common all-mountain stance
BOARD_STRIPES = ((0.17, 0.23), (0.77, 0.83))

# r23: the carry bundle (SkiSkierSkisCarry): the pair clamped base to base, brakes locked. Same budget as the worn pair.
SKI_BUNDLE_GAP = 0.002        # m between the two bases (BootWalkRules.CarryBundleGapM pins this line, LiftBatch BW-14b)
BUNDLE_CURL_K = 0.15          # the worn curl x this: a clamped pair is flexed together, the tips only open a little (V)
BUNDLE_LIMIT_M = 0.05         # the owner's rule: skis together, at most this far apart (BootWalkRules.CarryBundleLimitM)

BUDGET = {"SkiSkierSkis": (300, 40), "SkiSkierSkisCarry": (300, 40), "SkiSkierPoles": (120, None), "SkiSkierBoard": (300, 40)}

SNOW = (0.95, 0.96, 0.98)
# the worn-gear ColorVariation set: the rack palette minus white (white gear vanishes on snow; one palette, a subset)
WORN_PALETTE = [tuple(c) for i, c in enumerate(SKI_PALETTE_SRGB) if i != 4]
PALETTE = WORN_PALETTE
PALETTE_NAMES = ("red", "blue", "yellow", "green", "black", "orange")


def lin(c):
    return tuple(((x + 0.055) / 1.055) ** 2.4 if x > 0.04045 else x / 12.92 for x in c)


# ------------------------------------------------------------------------------------------------ mesh builder
class MB:
    """Collects vertices and faces per material slot, then builds one mesh object (normals made consistent outward)."""

    def __init__(self):
        self.v, self.f = [], []
        self.zsign, self.zoff = 1.0, 0.0      # r23: a mirrored ski (z -> -z) and its lift off the shared base plane

    def vert(self, p):
        self.v.append((p[0], p[1], self.zsign * (p[2] + self.zoff)) if self.zsign != 1.0 or self.zoff else tuple(p))
        return len(self.v) - 1

    def face(self, idx, mat, smooth=False):
        self.f.append((tuple(idx), mat, smooth))

    def prism(self, rings, mat, smooth=False, cap0=True, cap1=True):
        """Closed tube through rings of equal size (each a list of points)."""
        ids = [[self.vert(p) for p in r] for r in rings]
        n = len(rings[0])
        for a, b in zip(ids, ids[1:]):
            for i in range(n):
                j = (i + 1) % n
                self.face([a[i], a[j], b[j], b[i]], mat, smooth)
        if cap0:
            self.face(list(reversed(ids[0])), mat)
        if cap1:
            self.face(ids[-1], mat)

    def build(self, name, mats):
        me = bpy.data.meshes.new(name)
        me.from_pydata(self.v, [], [f[0] for f in self.f])
        for m in mats:
            me.materials.append(m)
        for poly, (_, mi, sm) in zip(me.polygons, self.f):
            poly.material_index = mi
            poly.use_smooth = sm
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(me)
        bm.free()
        me.update()
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob


def tris(ob):
    ob.data.calc_loop_triangles()
    return len(ob.data.loop_triangles)


def cyl_ring(c, axis, r, n, phase=0.0):
    axis = Vector(axis).normalized()
    u = axis.orthogonal().normalized()
    w = axis.cross(u)
    return [Vector(c) + r * (math.cos(phase + 2 * math.pi * k / n) * u + math.sin(phase + 2 * math.pi * k / n) * w)
            for k in range(n)]


# ------------------------------------------------------------------------------------------------ materials
def mat(name, rgb, rough=0.55, metal=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*lin(rgb), 1.0)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    return m


def gear_mats(color):
    return {"col": mat(f"gear_col_{color}", color),                 # channel 0 (palette)
            "black": mat("gear_black", (0.06, 0.06, 0.07), 0.6),
            "side": mat("gear_side", (0.16, 0.16, 0.17), 0.5),
            "galv": mat("gear_galv", (0.62, 0.64, 0.66), 0.35, 0.8),
            "white": mat("gear_white", (0.93, 0.93, 0.93), 0.5),
            "bind": mat("gear_bind", BIND_RGB, 0.45)}                 # fixed, not a channel


# ------------------------------------------------------------------------------------------------ skis
def _ski_into(mb, y0, stations, M):
    """One closed ski: base (z = curl), top (z = curl + thickness), side walls, tail and tip caps."""
    rows = []
    for s, hw, curl in ((s, hw * SKI_W, curl) for s, hw, curl in stations):
        x = (s - SKI_BOOT_S) * SKI_L
        th = SKI_TH if s <= 0.80 else SKI_TH + (SKI_TH_TIP - SKI_TH) * (s - 0.80) / 0.20
        rows.append([(x, y0 - hw, curl), (x, y0 + hw, curl), (x, y0 + hw, curl + th), (x, y0 - hw, curl + th)])
    ids = [[mb.vert(p) for p in r] for r in rows]
    tipk = next(i for i, st in enumerate(stations) if st[0] >= 0.80)
    for i, (a, b) in enumerate(zip(ids, ids[1:])):
        mb.face([a[0], a[1], b[1], b[0]], M["black"])                    # base
        mb.face([a[3], b[3], b[2], a[2]], M["col"])                      # top sheet (channel 0, tip shares it)
        mb.face([a[1], a[2], b[2], b[1]], M["side"])                     # side walls
        mb.face([a[0], b[0], b[3], a[3]], M["side"])
    mb.face([ids[0][0], ids[0][3], ids[0][2], ids[0][1]], M["side"])     # tail
    mb.face(ids[-1], M["side"])                                          # tip
    return tipk


def _wedge_into(mb, x0, x1, h0, h1, hw0, hw1, y0, mi):
    """A tapered block on the top sheet (no bottom face, it sits on the ski): x0 -> x1 along the ski, heights h0 / h1,
    half widths at the base (hw0) and the top (hw1). 5 quads = 10 tris."""
    z = SKI_TH
    b = [(x0, y0 - hw0, z), (x1, y0 - hw0, z), (x1, y0 + hw0, z), (x0, y0 + hw0, z)]
    t = [(x0, y0 - hw1, z + h0), (x1, y0 - hw1, z + h1), (x1, y0 + hw1, z + h1), (x0, y0 + hw1, z + h0)]
    ib, it = [mb.vert(p) for p in b], [mb.vert(p) for p in t]
    mb.face(it, mi)                                                   # top
    for i in range(4):
        j = (i + 1) % 4
        mb.face([ib[i], ib[j], it[j], it[i]], mi)                     # sides


def _profile_into(mb, prof, y0, mi):
    """A side profile [(x, z, half width)] extruded across the ski, sitting on the top sheet. The first two points are the
    base (z = 0, no face there); the rest run over the top. 2 side faces + one face per upper edge."""
    z = SKI_TH
    L = [mb.vert((x, y0 - hw, z + h)) for x, h, hw in prof]
    R = [mb.vert((x, y0 + hw, z + h)) for x, h, hw in prof]
    n = len(prof)
    mb.face(L, mi)
    mb.face(list(reversed(R)), mi)
    for i in range(1, n):                                             # skip the base edge (0 -> 1)
        j = (i + 1) % n
        mb.face([L[i], L[j], R[j], R[i]], mi)


def _bindings_into(mb, y0, mi):
    """Toe and heel piece per ski (DECISIONS 714) at the ends of a ~0.27 m boot gap centered on the boot point. Vanilla
    citizens wear street shoes, so these mark the binding. Toe: a wedge, tallest at the boot (a toe cup). Heel: a lever
    silhouette, low at the boot face, rising to the back, then a raked rear face (critic C, so the two don't mirror)."""
    _wedge_into(mb, BIND_TOE[0], BIND_TOE[1], BIND_H_TOE, 0.018, BIND_HW, BIND_HW * 0.80, y0, mi)
    hb, ht = BIND_HW, BIND_HW * 0.80
    _profile_into(mb, [(BIND_HEEL[0], 0.0, hb), (BIND_HEEL[1], 0.0, hb), (BIND_HEEL[1], 0.040, ht),
                       (-0.19, BIND_H_HEEL, ht)], y0, mi)


def build_skis(color, lod=0, name="SkiSkierSkis"):
    M = gear_mats(color)
    order = [M["col"], M["black"], M["side"]] + ([M["bind"]] if lod == 0 else [])
    Mi = {k: order.index(M[k]) for k in ("col", "black", "side")}
    mb = MB()
    for sg in (-1, 1):
        _ski_into(mb, sg * SKI_HALF_GAP, SKI_ST if lod == 0 else SKI_ST_LOD1, Mi)
        if lod == 0:                                                   # LOD1 has no binding pieces
            _bindings_into(mb, sg * SKI_HALF_GAP, order.index(M["bind"]))
    return mb.build(f"{name}_LOD{lod}", order)


def build_skis_carry(color, lod=0, name="SkiSkierSkisCarry"):
    """r23: the carried pair as ONE bundle, base to base. Ski 1 is the worn ski (top sheet up, +z), ski 2 the same ski mirrored in z
    (top sheet down, -z), SKI_BUNDLE_GAP between the bases, both on the same y, so the pair is about 4 cm thick and 1.65 m long.
    The origin is the boot point (x 0) at the middle of the bundle. The carry pose rolls it on edge: the top sheet of ski 1 faces
    outward, the top sheet of ski 2 faces the body. Same materials as the worn pair: channel 0 (col) is the top sheet of BOTH skis, so
    the palette color shows from both sides and never the black base (r22)."""
    M = gear_mats(color)
    order = [M["col"], M["black"], M["side"]] + ([M["bind"]] if lod == 0 else [])
    Mi = {k: order.index(M[k]) for k in ("col", "black", "side")}
    stations = SKI_ST if lod == 0 else SKI_ST_LOD1
    flat = tuple((s, hw, curl * BUNDLE_CURL_K) for s, hw, curl in stations)
    mb = MB()
    for sg in (1.0, -1.0):
        mb.zsign, mb.zoff = sg, SKI_BUNDLE_GAP / 2.0
        _ski_into(mb, 0.0, flat, Mi)
        if lod == 0:
            _bindings_into(mb, 0.0, order.index(M["bind"]))
    mb.zsign, mb.zoff = 1.0, 0.0
    return mb.build(f"{name}_LOD{lod}", order)


def bundle_report(ob):
    """(gap between the two skis, thickness, length) of a built bundle, from the mesh: the ski halves are the vertices above and
    below z 0. The gap is the smallest z distance across the pair over the whole length."""
    zs = [v.co.z for v in ob.data.vertices]
    up = min(z for z in zs if z > 0.0)
    dn = max(z for z in zs if z < 0.0)
    return up - dn, max(zs) - min(zs), ob.dimensions.x


# ------------------------------------------------------------------------------------------------ poles
def pole_points(sg):
    gx, gy, gz = HAND
    grip = Vector((gx, sg * gy, gz))
    lh = POLE_L - GRIP_ABOVE                      # hand -> tip
    horiz = math.sqrt(lh ** 2 - (gz - POLE_TIP_Z) ** 2)
    out = POLE_OUT
    back = math.sqrt(max(horiz ** 2 - out ** 2, 0.0))
    tip = Vector((gx - back, sg * (gy + out), POLE_TIP_Z))
    return grip, tip


def body_matrix(lean=0.0, slope=0.0, share=1.0, tilt=BODY_TILT):
    """Body frame -> world: pitch forward by share x slope + tilt, then roll by the lean (both about the boot midpoint)."""
    return (Matrix.Rotation(math.radians(share * slope + tilt), 4, "Y")
            @ Matrix.Rotation(math.radians(lean), 4, "X"))


def pole_clearance(lean=25.0, slope=35.0, share=0.5, tilt=BODY_TILT):
    """Worst height of a pole tip / basket rim above the slope plane (both turn directions). The slope descends along +X;
    the body origin sits on the snow (no lean lift: conservative)."""
    n = Matrix.Rotation(math.radians(slope), 3, "Y") @ Vector((0, 0, 1))
    worst = 1e9
    for sg in (-1, 1):
        hand, tip = pole_points(sg)
        d = (hand - tip).normalized()
        bc = tip + d * BASKET_UP
        u = d.orthogonal().normalized()
        w = d.cross(u)
        pts = [tip] + [bc + BASKET_R * (math.cos(k * math.pi / 6) * u + math.sin(k * math.pi / 6) * w) for k in range(12)]
        for side in (-1, 1):
            R = body_matrix(lean * side, slope, share, tilt).to_3x3()
            worst = min(worst, min((R @ p).dot(n) for p in pts))
    return worst


def build_poles(color, name="SkiSkierPoles"):
    M = gear_mats(color)
    order = [M["col"], M["black"]]
    I = {"col": 0, "black": 1}
    mb = MB()
    for sg in (-1, 1):
        hand, tip = pole_points(sg)
        d = (hand - tip).normalized()
        top = hand + d * GRIP_ABOVE
        g0 = top - d * GRIP_L
        # shaft: 4-sided (the rack's), tapered, channel 0; tip spike in black
        mb.prism([cyl_ring(tip + d * 0.03, d, POLE_R_TIP, 4, math.pi / 4), cyl_ring(g0, d, POLE_R, 4, math.pi / 4)],
                 I["col"], smooth=True, cap1=False)
        spike = mb.vert(tip)
        ring = [mb.vert(p) for p in cyl_ring(tip + d * 0.03, d, POLE_R_TIP * 0.8, 3)]
        for i in range(3):
            mb.face([ring[i], ring[(i + 1) % 3], spike], I["black"])
        mb.face(list(reversed(ring)), I["black"])
        # grip: hexagonal, flaring to the top, black
        mb.prism([cyl_ring(g0, d, GRIP_R * 0.9, 6), cyl_ring(top, d, GRIP_R * 1.05, 6)], I["black"], smooth=True)
        # basket: a flat hexagonal disc with thickness, black
        bc = tip + d * BASKET_UP
        mb.prism([cyl_ring(bc - d * 0.004, d, BASKET_R, 6), cyl_ring(bc + d * 0.004, d, BASKET_R, 6)], I["black"])
    return mb.build(f"{name}_LOD0", order)


# ------------------------------------------------------------------------------------------------ snowboard
def _sweep(mb, pts, side, w, t, m):
    """Closed rectangular strap along a polyline: width w along `side` (fixed), thickness t along the in-plane normal."""
    side = Vector(side).normalized()
    rings = []
    for i, p in enumerate(pts):
        a = pts[max(i - 1, 0)]
        b = pts[min(i + 1, len(pts) - 1)]
        tan = (Vector(b) - Vector(a)).normalized()
        nrm = tan.cross(side).normalized()
        P = Vector(p)
        rings.append([P - side * w / 2 - nrm * t / 2, P + side * w / 2 - nrm * t / 2,
                      P + side * w / 2 + nrm * t / 2, P - side * w / 2 + nrm * t / 2])
    mb.prism(rings, m)


def _binding_into(mb, cx, ang, I):
    """Baseplate, heel cup + highback on the heel side (-Y), ankle and toe straps. f = foot axis (toe side = +Y)."""
    a = math.radians(ang)
    f = Vector((math.sin(a), math.cos(a), 0.0))       # heel -> toe, rotated off the board's lateral axis by `ang`
    g = Vector((math.cos(a), -math.sin(a), 0.0))      # across the foot (along the board when ang = 0)
    z0 = BOARD_TH
    c = Vector((cx, 0.0, z0))
    hl, hw, pt = 0.135, 0.065, 0.016
    plate = [c + f * hl * sf + g * hw * sg for sf, sg in ((-1, -1), (-1, 1), (1, 1), (1, -1))]
    mb.prism([plate, [p + Vector((0, 0, pt)) for p in plate]], I["black"])
    # heel cup + highback: a U around the heel in plan, 0.20 m tall, leaning back 12 deg
    ctr = c - f * 0.09                                # center of the U behind the heel
    cup = [ctr - f * 0.05 * math.sin(math.pi * k / 3.0) + g * hw * math.cos(math.pi * k / 3.0) for k in range(4)]
    lean = -f * 0.04
    bot = [p + Vector((0, 0, pt)) for p in cup]
    top = [p + Vector((0, 0, 0.20)) + lean for p in cup]

    def inward(p, ref):
        v = Vector((ref.x - p.x, ref.y - p.y, 0.0))
        return p + v.normalized() * 0.012

    ids_b = [mb.vert(p) for p in bot]
    ids_t = [mb.vert(p) for p in top]
    inner_b = [mb.vert(inward(p, ctr)) for p in bot]
    inner_t = [mb.vert(inward(p, ctr + lean)) for p in top]
    for i in range(3):
        mb.face([ids_b[i], ids_b[i + 1], ids_t[i + 1], ids_t[i]], I["black"])
        mb.face([inner_b[i + 1], inner_b[i], inner_t[i], inner_t[i + 1]], I["black"])
        mb.face([ids_t[i], ids_t[i + 1], inner_t[i + 1], inner_t[i]], I["black"])
        mb.face([ids_b[i + 1], ids_b[i], inner_b[i], inner_b[i + 1]], I["black"])
    mb.face([ids_b[0], ids_t[0], inner_t[0], inner_b[0]], I["black"])
    mb.face([ids_b[3], inner_b[3], inner_t[3], ids_t[3]], I["black"])
    # straps: ankle and toe arches over the foot
    for at, h, w in ((-0.02, 0.105, 0.045), (0.10, 0.06, 0.03)):
        base = c + f * at
        pts = [base + g * hw * math.cos(math.pi * k / 3.0) + Vector((0, 0, pt + h * math.sin(math.pi * k / 3.0)))
               for k in range(4)]
        _sweep(mb, pts, f, w, 0.008, I["strap"])


def build_board(color, lod=0, name="SkiSkierBoard"):
    M = gear_mats(color)
    order = [M["col"], M["black"], M["side"], M["white"], mat("gear_strap", (0.30, 0.31, 0.33), 0.5)]
    I = {"col": 0, "black": 1, "side": 2, "white": 3, "strap": 4}
    mb = MB()
    st = BOARD_ST if lod == 0 else ((0.0, 0.10, 0.045), (0.5, 0.125, 0.0), (1.0, 0.10, 0.045))
    rows = []
    for s, hw, kick in st:
        x = (s - 0.5) * BOARD_L
        rows.append([(x, -hw, kick), (x, hw, kick), (x, hw, kick + BOARD_TH), (x, -hw, kick + BOARD_TH)])
    ids = [[mb.vert(p) for p in r] for r in rows]
    for a, b in zip(ids, ids[1:]):
        mb.face([a[0], a[1], b[1], b[0]], I["black"])
        mb.face([a[3], b[3], b[2], a[2]], I["col"])
        mb.face([a[1], a[2], b[2], b[1]], I["side"])
        mb.face([a[0], b[0], b[3], a[3]], I["side"])
    mb.face([ids[0][0], ids[0][3], ids[0][2], ids[0][1]], I["side"])
    mb.face(ids[-1], I["side"])
    if lod == 0:
        from cs2_bldg import _hw_at
        for b0, b1 in BOARD_STRIPES:
            q = []
            for s in (b0, b1):
                hw, _k = _hw_at(BOARD_ST, s)
                q.append(((s - 0.5) * BOARD_L, hw * 0.97))
            z = BOARD_TH + 0.0015
            poly = [(q[0][0], -q[0][1], z), (q[0][0], q[0][1], z), (q[1][0], q[1][1], z), (q[1][0], -q[1][1], z)]
            mb.prism([poly, [(p[0], p[1], p[2] - 0.002) for p in poly]], I["white"], cap1=False)
        for cx, ang in zip((BOARD_STANCE / 2, -BOARD_STANCE / 2), BOARD_ANGLES):
            _binding_into(mb, cx, ang, I)
    else:
        for cx in (BOARD_STANCE / 2, -BOARD_STANCE / 2):
            p = [(cx - 0.065, -0.13, BOARD_TH), (cx + 0.065, -0.13, BOARD_TH), (cx + 0.065, 0.13, BOARD_TH),
                 (cx - 0.065, 0.13, BOARD_TH)]
            mb.prism([p, [(q[0], q[1], 0.09) for q in p]], I["black"], cap0=False)
    return mb.build(f"{name}_LOD{lod}", order)


# ------------------------------------------------------------------------------------------------ human proxy
def _limb(mb, a, b, r0, r1, m):
    a, b = Vector(a), Vector(b)
    mb.prism([cyl_ring(a, b - a, r0, 8), cyl_ring(b, b - a, r1, 8)], m, smooth=True)


def build_proxy(kind="ski", name="HumanProxy175"):
    """A 1.75 m mannequin (preview only, never exported). ski = the vanilla e-scooter 'stopped' stance as seen in the
    spike photos (upright, knees bent, hands forward at chest height); board = side-on, knees bent, arms low."""
    pm = mat("proxy_gray", (0.42, 0.44, 0.48), 0.8)
    mb = MB()
    if kind == "squat":   # DECISIONS 718 stance (stance-1-today-vs-best.png, lower panel), body frame before the tilt
        feet = [(0.0, s * SKI_HALF_GAP, 0.05) for s in (-1, 1)]
        knees = [(0.17, s * 0.12, 0.43) for s in (-1, 1)]
        hips = [(-0.13, s * 0.10, 0.74) for s in (-1, 1)]
        pelvis, chest, neck = (-0.13, 0, 0.76), (-0.04, 0, 1.18), (0.0, 0, 1.36)
        sh = [(-0.01, s * 0.19, 1.31) for s in (-1, 1)]
        el = [(0.21, s * 0.22, 1.17) for s in (-1, 1)]
        hands = [(HAND[0], s * HAND[1], HAND[2]) for s in (-1, 1)]
        head = (0.04, 0.0, 1.50)
        fwd = Vector((1, 0, 0))
    elif kind == "ski":
        feet = [(0.0, s * SKI_HALF_GAP, 0.05) for s in (-1, 1)]
        knees = [(0.07, s * 0.12, 0.47) for s in (-1, 1)]
        hips = [(-0.03, s * 0.10, 0.90) for s in (-1, 1)]
        pelvis, chest, neck = (-0.03, 0, 0.92), (0.0, 0, 1.30), (0.02, 0, 1.46)
        sh = [(0.02, s * 0.19, 1.43) for s in (-1, 1)]
        el = [(0.08, s * 0.25, 1.17) for s in (-1, 1)]
        hands = [(HAND[0], s * HAND[1], HAND[2]) for s in (-1, 1)]
        head = (0.04, 0.0, 1.62)
        fwd = Vector((1, 0, 0))
    else:   # side-on on the board: facing +Y (toe side), feet on the binding centers
        feet = [(s * BOARD_STANCE / 2, 0.0, BOARD_TH + 0.05) for s in (-1, 1)]
        knees = [(s * 0.22, 0.10, 0.47) for s in (-1, 1)]
        hips = [(s * 0.10, -0.02, 0.88) for s in (-1, 1)]
        pelvis, chest, neck = (0.0, -0.02, 0.90), (0.0, 0.0, 1.28), (0.0, 0.01, 1.44)
        sh = [(s * 0.19, 0.0, 1.41) for s in (-1, 1)]
        el = [(s * 0.34, 0.06, 1.17) for s in (-1, 1)]
        hands = [(s * 0.46, 0.10, 0.98) for s in (-1, 1)]
        head = (0.03, 0.03, 1.60)
        fwd = Vector((0, 1, 0))
    for i in range(2):
        _limb(mb, feet[i], knees[i], 0.055, 0.058, 0)
        _limb(mb, knees[i], hips[i], 0.058, 0.075, 0)
        _limb(mb, sh[i], el[i], 0.045, 0.04, 0)
        _limb(mb, el[i], hands[i], 0.04, 0.032, 0)
        boot = Vector(feet[i])
        b = [boot + fwd * 0.16 + Vector((0, 0, -0.05)), boot - fwd * 0.12 + Vector((0, 0, -0.05))]
        _limb(mb, b[1], b[0], 0.06, 0.05, 0)
    _limb(mb, pelvis, chest, 0.15, 0.17, 0)
    _limb(mb, chest, neck, 0.17, 0.06, 0)
    ob = mb.build(name, [pm])
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.11, location=head, segments=12, ring_count=8)
    hd = bpy.context.active_object
    hd.data.materials.append(pm)
    hd.parent = ob
    return ob


# ------------------------------------------------------------------------------------------------ rendering
def setup_scene(res):
    sc = bpy.context.scene
    for eng in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE"):
        try:
            sc.render.engine = eng
            break
        except TypeError:
            continue
    sc.render.resolution_x, sc.render.resolution_y = res, int(res * 0.75)
    sc.render.film_transparent = False
    sc.view_settings.view_transform = "AgX"
    w = bpy.data.worlds.new("sky")
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.65, 0.80, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.7
    sc.world = w
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 4.0
    sun.angle = math.radians(3)
    so = bpy.data.objects.new("sun", sun)
    so.rotation_euler = (math.radians(50), 0, math.radians(35))
    sc.collection.objects.link(so)
    bpy.ops.mesh.primitive_plane_add(size=400, location=(0, 0, -0.0005))
    g = bpy.context.active_object
    g.name = "snow"
    g.data.materials.append(mat("snow", SNOW, 0.7))
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    return cam, g


def aim(cam, target, direction, dist, lens=50.0, ortho=None):
    d = Vector(direction).normalized()
    cam.location = Vector(target) + d * dist
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = lens
    cam.data.clip_start, cam.data.clip_end = 0.01, 500
    if ortho:
        cam.data.type = "ORTHO"
        cam.data.ortho_scale = ortho
    else:
        cam.data.type = "PERSP"


def render(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path


def load_px(path):
    im = bpy.data.images.load(path)
    w, h = im.size
    a = np.array(im.pixels[:], dtype=np.float32).reshape(h, w, 4)
    bpy.data.images.remove(im)
    return a


def save_px(a, path):
    h, w = a.shape[:2]
    im = bpy.data.images.new("sheet", w, h, alpha=True)
    im.pixels = a.astype(np.float32).ravel()
    im.filepath_raw = path
    im.file_format = "PNG"
    im.save()
    bpy.data.images.remove(im)


def sheet(paths, cols, out, pad=6):
    ims = [load_px(p) for p in paths]
    h, w = ims[0].shape[:2]
    rows = (len(ims) + cols - 1) // cols
    S = np.ones((rows * h + (rows + 1) * pad, cols * w + (cols + 1) * pad, 4), np.float32)
    S[..., :3] = 0.12
    for k, im in enumerate(ims):
        r, c = divmod(k, cols)
        r = rows - 1 - r                      # Blender pixel rows run bottom-up
        y0, x0 = pad + r * (h + pad), pad + c * (w + pad)
        S[y0:y0 + h, x0:x0 + w] = im
    save_px(S, out)
    for p in paths:
        os.remove(p)
    return out


def show(objs, on):
    for o in bpy.data.objects:
        if o.type == "MESH" and o.name != "snow":
            o.hide_render = True
    for o in objs:
        o.hide_render = not on
        for ch in o.children:
            ch.hide_render = not on


def set_col(objs, rgb):
    for o in objs:
        for m in o.data.materials:
            if m.name.startswith("gear_col"):
                m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*lin(rgb), 1.0)


# ------------------------------------------------------------------------------------------------ phone set (C)
def phone_set_c(out, res, cam, snow, skis, poles, px_ski):
    """Previews C (toe / heel pieces, DECISIONS 714): phone-sized, at most 2 panels per image, stacked vertically."""
    tmp = []

    def r(name):
        p = os.path.join(out, f"_{name}.png")
        tmp.append(p)
        return render(p)

    sk_all = [skis, poles, px_ski]
    # 1. close side: the gear alone at the boot zone, then on the proxy
    px_ski.data.materials.append(mat("proxy_shoe", (0.45, 0.30, 0.20), 0.8))   # staging: shoes apart from the pieces
    for p in px_ski.data.polygons:
        if max(px_ski.data.vertices[v].co.z for v in p.vertices) < 0.12:
            p.material_index = 1
    show([skis], True)
    aim(cam, (0.0, 0, 0.06), (0, -1, 0.10), 3, ortho=0.75); r("c_side_gear")
    show(sk_all, True)
    aim(cam, (0.05, 0, 0.75), (0, -1, 0.05), 7, ortho=2.0); r("c_side_proxy")
    sheet(tmp[:], 1, os.path.join(out, "c1-close-side.png")); tmp.clear()
    # 2. 3/4 back: the proxy, then the binding zone close up
    aim(cam, (0.05, 0, 0.80), (-0.9, -0.8, 0.5), 4.2, lens=40); r("c_34back_proxy")
    show([skis], True)
    aim(cam, (0.0, 0, 0.05), (-0.9, -0.8, 0.75), 1.15, lens=50); r("c_34back_close")
    sheet(tmp[:], 1, os.path.join(out, "c2-34-back.png")); tmp.clear()
    # 3. the pieces on all 6 worn colors (graphite vs. each top sheet), boot zone close up
    lineup = []
    for k, col in enumerate(PALETTE):
        sk = build_skis(col, name=f"c_var_{k}")
        sk.location = (0.0, (k - 2.5) * 0.36, 0.0)
        lineup.append(sk)
    show(lineup, True)
    aim(cam, (0.0, 0, 0.0), (-0.55, -0.35, 1.0), 3.1, lens=40); r("c_colors")
    sheet(tmp[:], 1, os.path.join(out, "c3-bindings-on-6-colors.png")); tmp.clear()
    # 4. game distance ~40 m: four skiers (red, yellow, black, green), 3x crop of a 1080p frame
    crowd = list(sk_all)
    for k, (ci, dx, dy) in enumerate(((2, -3.0, -2.0), (4, 2.5, -3.5), (3, -1.5, 4.5))):
        sk = build_skis(PALETTE[ci], name=f"cg_ski_{k}")
        pl = build_poles(PALETTE[ci], name=f"cg_pole_{k}")
        px = build_proxy("ski", name=f"cg_proxy_{k}")
        for o in (sk, pl, px):
            o.location = (dx, dy, 0.0)
        crowd += [sk, pl, px]
    show(crowd, True)
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = 1920, 1080
    aim(cam, (0, 0.5, 0.8), (0.55, -0.75, 0.55), 40, lens=21); r("cg_full")
    a = load_px(tmp[-1])
    h, w = a.shape[:2]
    crop = a[h // 2 - 135:h // 2 + 135, w // 2 - 240:w // 2 + 240]
    save_px(np.repeat(np.repeat(crop, 3, 0), 3, 1), os.path.join(out, "c4-game-distance-40m-crop-x3.png"))
    os.remove(tmp.pop())
    sc.render.resolution_x, sc.render.resolution_y = res, int(res * 0.75)
    print("[gear] previews C ->", out)


# ------------------------------------------------------------------------------------------------ phone set (D)
def phone_set_d(out, res, cam, snow, skis, poles):
    """Previews D (poles on the measured HAND, DECISIONS 718 stance): side, 3/4 back, a carve check on a slope, 40 m crop.
    Body (proxy + poles) carries the 7 deg tilt about the boot midpoint; the skis stay in the ski frame."""
    tmp = []

    def r(name):
        p = os.path.join(out, f"_{name}.png")
        tmp.append(p)
        return render(p)

    px = build_proxy("squat", name="SquatProxy")
    body = [poles, px]
    for o in body:
        o.matrix_world = body_matrix() @ o.matrix_world
    bpy.context.view_layer.update()
    allo = [skis, poles, px]
    show(allo, True)
    # 1. side: full figure, then the grip / hand close up
    aim(cam, (0.05, 0, 0.75), (0, -1, 0.05), 7, ortho=2.0); r("d_side")
    hw = body_matrix() @ Vector(HAND).to_4d()
    aim(cam, hw.xyz - Vector((0, 0.20, 0)), (0.35, -1.0, 0.25), 1.2, lens=50); r("d_side_grip")
    sheet(tmp[:], 1, os.path.join(out, "d1-side.png")); tmp.clear()
    # 2. 3/4 back: full figure, then the tucked tips behind the boots
    aim(cam, (0.0, 0, 0.75), (-0.9, -0.8, 0.5), 4.2, lens=40); r("d_34back")
    aim(cam, (-0.30, 0, 0.25), (-0.9, -0.9, 0.55), 1.8, lens=45); r("d_34back_tips")
    sheet(tmp[:], 1, os.path.join(out, "d2-34-back.png")); tmp.clear()
    # front: the only view that shows the splay and the thigh clearance
    aim(cam, (0.05, 0, 0.75), (1, 0, 0.08), 7, ortho=1.9); r("d_front")
    aim(cam, (0.05, 0, 0.60), (1, -0.25, 0.35), 2.6, lens=45); r("d_front_34")
    sheet(tmp[:], 1, os.path.join(out, "d5-front.png")); tmp.clear()
    # 3. carve check: lean 25 deg on a 35 deg slope, body slope share 0.5 (the margin case), seen from behind and downhill
    slope, lean, share = 35.0, 25.0, 0.5
    for o in body:
        o.matrix_world = body_matrix().inverted() @ o.matrix_world
    # the lean lift the pose code owes (spec Build A): along the slope normal, skis and body together. pole_clearance()
    # leaves it out (conservative); the render includes it, so the inside ski is not shown buried.
    nrm = Matrix.Rotation(math.radians(slope), 3, "Y") @ Vector((0, 0, 1))
    lift = Matrix.Translation(nrm * (SKI_HALF_GAP + 0.049 * SKI_W) * math.sin(math.radians(lean)))
    ski_m = lift @ Matrix.Rotation(math.radians(slope), 4, "Y") @ Matrix.Rotation(math.radians(lean), 4, "X")
    body_m = lift @ body_matrix(lean, slope, share)
    skis.matrix_world = ski_m @ skis.matrix_world
    for o in body:
        o.matrix_world = body_m @ o.matrix_world
    snow.rotation_euler = (0, math.radians(slope), 0)
    bpy.context.view_layer.update()
    nrm = Matrix.Rotation(math.radians(slope), 3, "Y") @ Vector((0, 0, 1))
    aim(cam, nrm * 0.6, Vector((-0.8, -0.25, 0.0)) + nrm * 0.9, 4.0, lens=40); r("d_carve_back")   # uphill, behind
    aim(cam, nrm * 0.6, Vector((-0.3, -1.0, 0.0)) + nrm * 0.15, 3.6, lens=40); r("d_carve_side")   # sun side
    sheet(tmp[:], 1, os.path.join(out, "d3-carve-lean25-slope35.png")); tmp.clear()
    skis.matrix_world = ski_m.inverted() @ skis.matrix_world
    for o in body:
        o.matrix_world = body_m.inverted() @ body_matrix() @ o.matrix_world
    snow.rotation_euler = (0, 0, 0)
    # 4. game distance ~40 m: four skiers (red, yellow, black, green), 3x crop of a 1080p frame
    crowd = list(allo)
    for k, (ci, dx, dy, yaw) in enumerate(((2, -3.0, -2.0, 40), (4, 2.5, -3.5, -55), (3, -1.5, 4.5, 110))):
        sk = build_skis(PALETTE[ci], name=f"dg_ski_{k}")
        pl = build_poles(PALETTE[ci], name=f"dg_pole_{k}")
        pp = build_proxy("squat", name=f"dg_proxy_{k}")
        for o in (pl, pp):
            o.matrix_world = body_matrix() @ o.matrix_world
        for o in (sk, pl, pp):
            o.matrix_world = Matrix.Translation((dx, dy, 0.0)) @ Matrix.Rotation(math.radians(yaw), 4, "Z") @ o.matrix_world
        crowd += [sk, pl, pp]
    show(crowd, True)
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = 1920, 1080
    snow.data.materials[0].node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*lin((0.78, 0.84, 0.93)), 1)
    aim(cam, (0, 0.5, 0.8), (0.5, -0.7, 0.85), 40, lens=21); r("dg_full")      # higher camera, blue-shaded snow
    a = load_px(tmp[-1])
    h, w = a.shape[:2]
    crop = a[h // 2 - 135:h // 2 + 135, w // 2 - 240:w // 2 + 240]
    save_px(np.repeat(np.repeat(crop, 3, 0), 3, 1), os.path.join(out, "d4-game-distance-40m-crop-x3.png"))
    os.remove(tmp.pop())
    sc.render.resolution_x, sc.render.resolution_y = res, int(res * 0.75)
    print("[gear] previews D ->", out)


# ------------------------------------------------------------------------------------------------ export
# One 512^2 four-map set per asset (the texture floor), flat swatches: every material slot owns a horizontal band of the
# atlas and its faces are planar-projected into that band (flat color, so overlap inside a band is harmless). ControlMask
# R (ColorVariation channel 0) marks the top sheet, albedo 0.80 under the mask (the dress-kit rule). Materials are dropped
# before the FBX (CS2 binds textures by mesh name only).
EXPORT_A = 512
SWATCH = {   # material-name prefix -> (sRGB albedo, smoothness, ControlMask R)
    "gear_col": ((0.80, 0.80, 0.80), 0.45, 1.0),
    "gear_black": ((0.06, 0.06, 0.07), 0.40, 0.0),
    "gear_side": ((0.16, 0.16, 0.17), 0.50, 0.0),
    "gear_bind": (BIND_RGB, 0.55, 0.0),
    "gear_white": ((0.93, 0.93, 0.93), 0.50, 0.0),
    "gear_strap": ((0.30, 0.31, 0.33), 0.50, 0.0),
}
# name -> (builder(color, lod, name), the supplied LODs beyond LOD0). The poles ship LOD0 only (DECISIONS 719, 108 tris):
# empty tuple = no LOD1 FBX, no LOD1 remap, settings.json without LOD rows.
ASSETS = {"SkiSkierSkis": (build_skis, (1,)), "SkiSkierSkisCarry": (build_skis_carry, (1,)), "SkiSkierBoard": (build_board, (1,)),
          "SkiSkierPoles": (lambda color, lod=0, name="SkiSkierPoles": build_poles(color, name=name), ())}


def _swatch_key(mname):
    return next(k for k in SWATCH if mname.startswith(k))


def swatch_uv(ob):
    """Band k of the atlas = material slot k. Per-face planar projection along the dominant normal axis, one uniform scale
    per band (texel density = 512 px / the band's largest extent)."""
    me = ob.data
    n = len(me.materials)
    band = 1.0 / max(n, 1)
    ins = 3.0 / EXPORT_A
    uvl = me.uv_layers.new(name="UVMap")
    proj = {}
    for p in me.polygons:
        ax = max(range(3), key=lambda i: abs(p.normal[i]))
        keep = [i for i in range(3) if i != ax]
        proj[p.index] = [(me.vertices[me.loops[li].vertex_index].co[keep[0]],
                          me.vertices[me.loops[li].vertex_index].co[keep[1]]) for li in p.loop_indices]
    for k in range(n):
        faces = [p for p in me.polygons if p.material_index == k]
        if not faces:
            continue
        pts = [uv for p in faces for uv in proj[p.index]]
        u0, v0 = min(q[0] for q in pts), min(q[1] for q in pts)
        s = min((1.0 - 2 * ins) / max(max(q[0] for q in pts) - u0, 1e-4), (band - 2 * ins) / max(max(q[1] for q in pts) - v0, 1e-4))
        for p in faces:
            for li, (a, b) in zip(p.loop_indices, proj[p.index]):
                uvl.data[li].uv = (ins + (a - u0) * s, k * band + ins + (b - v0) * s)
    return [_swatch_key(m.name) for m in me.materials]


def write_maps(out_dir, name, keys):
    import cs2_asset
    A = EXPORT_A
    n = len(keys)
    base, nrm, msk, ctl = (np.zeros((A, A, 4), np.float32) for _ in range(4))
    nrm[...] = (0.5, 0.5, 1.0, 1.0)
    base[..., 3] = 1.0
    for k, key in enumerate(keys):
        rgb, smooth, cr = SWATCH[key]
        r0 = int(round(k * A / n))
        r1 = A if k == n - 1 else int(round((k + 1) * A / n))
        rows = slice(A - r1, A - r0)                       # _write_png flips: row 0 = top = v 1
        base[rows, :, :3] = rgb
        msk[rows, :, 3] = smooth
        ctl[rows, :, 0] = cr
    for m, a, data in (("BaseColor", base, False), ("Normal", nrm, True), ("MaskMap", msk, True), ("ControlMask", ctl, True)):
        cs2_asset._write_png(os.path.join(out_dir, f"{name}_{m}.png"), f"{name}_{m}", a, A, is_data=data)


def export_gear(import_root, letter, only=None):
    import cs2_asset
    import cs2_validate
    repo = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
    report = {}
    for base, (fn, extra_lods) in ASSETS.items():
        if only and base not in only:
            continue
        name = f"{base}{letter}"
        cs2_asset.validate_asset_name(name)
        cs2_asset.assert_new_asset_name(name, repo)
        d = os.path.join(import_root, "gear", letter, name)
        os.makedirs(d, exist_ok=True)
        cs2_asset.clean_asset_folder(d, name)
        lods = [fn(WORN_PALETTE[0], lod=lod, name=f"x{base}") for lod in (0,) + extra_lods]
        keys = None
        for lod, ob in enumerate(lods):
            kk = swatch_uv(ob)
            if lod == 0:
                keys = kk
            else:                                           # LOD1 slots are a subset: remap into LOD0's bands
                remap = [keys.index(k) for k in kk]
                n0 = len(keys)
                band1, band0 = 1.0 / len(kk), 1.0 / n0
                for p in ob.data.polygons:
                    for li in p.loop_indices:
                        u, v = ob.data.uv_layers.active.data[li].uv
                        kb = p.material_index
                        ob.data.uv_layers.active.data[li].uv = (u, remap[kb] * band0 + (v - kb * band1) * band0 / band1)
            ob.data.materials.clear()
            cs2_asset.orient_for_net(ob)
            ob.name = name if lod == 0 else f"{name}_LOD1"
            cs2_asset.export_fbx(ob, os.path.join(d, f"{ob.name}.fbx"))
        write_maps(d, name, keys)
        cs2_asset.write_settings(d, name, supplied_lods=extra_lods)
        cap0, cap1 = BUDGET[base]
        findings = cs2_validate.validate_asset_folder(d, name, {"kind": "prop", "lod0_cap": int(cap0 * 1.05),
                                                                 "expected_lods": extra_lods})
        report[name] = {"dir": d, "tris": tuple(tris(ob) for ob in lods),
                        "findings": [f for f in findings if f[0] != "INFO"]}
        print(f"[gear] exported {name}: tris {report[name]['tris']} -> {d}")
        for f in report[name]["findings"]:
            print(f"[gear]   {f[0]} {f[1]}: {f[2]}")
    # attachment points in the CS2 mesh frame (x lateral, y up, z forward), BEFORE the game's import-time x negation
    print("[gear] SkiSkierSkis boot points (CS2 mesh frame):", [(sg * SKI_HALF_GAP, 0.0, 0.0) for sg in (-1, 1)])
    print("[gear] SkiSkierBoard binding centers (CS2 mesh frame, plate top y):",
          [(0.0, round(BOARD_TH + 0.016, 3), round(x, 3)) for x in (BOARD_STANCE / 2, -BOARD_STANCE / 2)])
    print("[gear] SkiSkierPoles grip / tip per side (body frame before the tilt: x fwd, y lat, z up; origin = boot midpoint):",
          [tuple(tuple(round(c, 3) for c in v) for v in pole_points(sg)) for sg in (-1, 1)])
    return report


# ------------------------------------------------------------------------------------------------ r23 carry previews
# The carry pose of BootWalkRules (CS2 body frame: x right, y up, z forward) mapped to this authoring frame (X forward, Y left,
# Z up): shoulder offset (0.2 right, 1.47 up, -0.12 behind) -> (-0.12, -0.2, 1.47); roll -90 about the forward axis puts the top
# sheet outward (-Y here, the right side); pitch 22 deg takes the tips down.
CARRY_OFFSET = (-0.12, -0.20, 1.47)
CARRY_PITCH = 22.0


def carry_matrix():
    return (Matrix.Translation(CARRY_OFFSET) @ Matrix.Rotation(math.radians(CARRY_PITCH), 4, "Y")
            @ Matrix.Rotation(math.radians(90.0), 4, "X"))


def build_walker(name="walker"):
    """A 1.75 m mannequin standing upright, the right hand up on the bundle (shoulder-carry stand-in, preview only)."""
    pm = mat("proxy_gray", (0.42, 0.44, 0.48), 0.8)
    mb = MB()
    for sg in (-1, 1):
        hip, knee, ankle = (0.0, sg * 0.10, 0.92), (0.04, sg * 0.10, 0.50), (0.0, sg * 0.10, 0.08)
        _limb(mb, hip, knee, 0.085, 0.06, 0)
        _limb(mb, knee, ankle, 0.06, 0.045, 0)
        _limb(mb, (-0.05, sg * 0.10, 0.04), (0.17, sg * 0.10, 0.04), 0.055, 0.05, 0)      # boot
    sh_l, sh_r = (0.0, 0.19, 1.43), (0.0, -0.19, 1.43)
    _limb(mb, sh_l, (0.03, 0.23, 1.17), 0.045, 0.04, 0)                                    # left arm hangs
    _limb(mb, (0.03, 0.23, 1.17), (0.05, 0.22, 0.93), 0.04, 0.032, 0)
    _limb(mb, sh_r, (0.02, -0.28, 1.19), 0.045, 0.04, 0)                                   # right arm up to the bundle
    _limb(mb, (0.02, -0.28, 1.19), (0.34, -0.21, 1.27), 0.04, 0.032, 0)
    _limb(mb, (0.0, 0, 0.95), (0.0, 0, 1.30), 0.15, 0.17, 0)
    _limb(mb, (0.0, 0, 1.30), (0.0, 0, 1.50), 0.17, 0.06, 0)
    ob = mb.build(name, [pm])
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.11, location=(0.02, 0, 1.63), segments=12, ring_count=8)
    hd = bpy.context.active_object
    hd.data.materials.append(pm)
    hd.parent = ob
    return ob


def carry_previews(out, res, cam, snow):
    sun = bpy.data.objects["sun"]
    world = bpy.context.scene.world.node_tree.nodes["Background"]
    red = PALETTE[0]
    bundle = build_skis_carry(red)
    bundle1 = build_skis_carry(red, lod=1)
    worn = build_skis(red, name="worn_for_compare")
    t0, t1 = tris(bundle), tris(bundle1)
    w0 = tris(worn)
    gap, thick, length = bundle_report(bundle)
    b0, b1 = BUDGET["SkiSkierSkisCarry"]
    print(f"[carry] tris LOD0 {t0} / {b0} (worn pair {w0}), LOD1 {t1} / {b1}")
    print(f"[carry] bundle gap {gap * 1000:.1f} mm (limit {BUNDLE_LIMIT_M * 1000:.0f} mm), thickness {thick * 1000:.1f} mm, length {length:.2f} m")
    assert t0 <= b0 and t1 <= b1, "carry bundle over the SkiSkierSkis budget"
    assert abs(gap - SKI_BUNDLE_GAP) < 1e-6 and gap <= BUNDLE_LIMIT_M, "bundle gap"
    # both top sheets outward: faces of the col slot above z 0 face +z, below z 0 face -z (the carry roll turns +z outward)
    me = bundle.data
    up = sum(1 for p in me.polygons if p.material_index == 0 and p.normal.z > 0.9 and p.center.z > 0)
    dn = sum(1 for p in me.polygons if p.material_index == 0 and p.normal.z < -0.9 and p.center.z < 0)
    bad = sum(1 for p in me.polygons if p.material_index == 1 and abs(p.normal.z) > 0.9 and abs(p.center.z) > 0.012)
    print(f"[carry] top-sheet quads outward: ski 1 {up}, ski 2 {dn}; black base quads facing out: {bad}")
    assert up > 0 and dn > 0 and bad == 0, "top sheets must be the outer faces, bases inside"
    tmp = []

    def r(name):
        pth = os.path.join(out, f"_{name}.png")
        tmp.append(pth)
        return render(pth)

    # 1. the bundle alone, six angles (authoring frame: X forward, Y left, Z up)
    show([bundle], True)
    c = (0.05, 0, 0.0)
    aim(cam, c, (0, 0, 1), 6, ortho=2.0); r("a_top")
    aim(cam, c, (0, 0, -1), 6, ortho=2.0); snow.hide_render = True; r("a_under"); snow.hide_render = False
    aim(cam, c, (0, -1, 0.0), 6, ortho=2.0); r("a_side")
    aim(cam, c, (1.0, -1.0, 0.8), 3.4, lens=45); r("a_34_front")
    aim(cam, c, (-1.0, 0.9, 0.6), 3.4, lens=45); r("a_34_back")
    aim(cam, (0.85, 0, 0.0), (0.9, -0.6, 0.45), 0.9, lens=50); r("a_tip_close")
    sheet(tmp[:], 3, os.path.join(out, "1-bundle-six-angles.png")); tmp.clear()
    # same bundle on the snow at the preview height, base-to-base detail at the binding
    show([bundle], True)
    aim(cam, (0.0, 0, 0.0), (0.2, -1.0, 0.25), 0.8, lens=50); r("d_binding")
    aim(cam, (-0.74, 0, 0.0), (-0.6, -1.0, 0.3), 0.8, lens=50); r("d_tail")
    sheet(tmp[:], 2, os.path.join(out, "2-bundle-binding-and-tail.png")); tmp.clear()

    # 2. on the shoulder-carry stand-in: side, front, 3/4 at 2 / 10 / 30 m, day and dusk
    walker = build_walker()
    bundle.matrix_world = carry_matrix()
    worn.matrix_world = carry_matrix() @ Matrix.Identity(4)
    bpy.context.view_layer.update()
    bpy.context.scene.render.resolution_x, bpy.context.scene.render.resolution_y = 1280, 720
    views = (("side", (0, -1, 0.04)), ("front", (1, 0, 0.04)), ("34", (0.9, -0.8, 0.25)))
    # (label, distance, framing target z, lens): the same lens at every distance, a crop later for the far ones
    dists = ((2, 1.45, 35.0), (10, 1.2, 35.0), (30, 1.0, 35.0))
    lights = {"day": ((0.55, 0.65, 0.80, 1), 0.7, 4.0, (50, 0, 35), (1.0, 1.0, 1.0)),
              "dusk": ((0.95, 0.55, 0.40, 1), 0.35, 1.6, (82, 0, 35), (1.0, 0.62, 0.42))}
    for tag, (bg, bgs, energy, rot, colr) in lights.items():
        world.inputs[0].default_value = bg
        world.inputs[1].default_value = bgs
        sun.data.energy = energy
        sun.data.color = colr
        sun.rotation_euler = tuple(math.radians(v) for v in rot)
        show([walker, bundle], True)
        for dist, tz, lens in dists:
            for vname, vec in views:
                aim(cam, (0.1, 0, tz), vec, dist, lens=lens)
                p = r(f"w_{tag}_{dist}_{vname}")
                if dist == 30:                       # 30 m is a few dozen px: crop the middle and enlarge x3 so the bundle can be judged
                    a = load_px(p)
                    h, w = a.shape[:2]
                    save_px(np.repeat(np.repeat(a[h // 2 - 120:h // 2 + 120, w // 2 - 213:w // 2 + 213], 3, 0), 3, 1), p)
        sheet_equal(tmp[:], 3, os.path.join(out, f"3-shoulder-carry-{tag}.png"), 1280, 720); tmp.clear()
    # 3. before / after, 10 m 3/4, day (the r22 worn pair on the same figure against the bundle)
    world.inputs[0].default_value = (0.55, 0.65, 0.80, 1); world.inputs[1].default_value = 0.7
    sun.data.energy = 4.0; sun.data.color = (1, 1, 1); sun.rotation_euler = tuple(math.radians(v) for v in (50, 0, 35))
    show([walker, worn], True)
    aim(cam, (0.1, 0, 1.2), (0.9, -0.8, 0.25), 6, lens=35); r("c_before_worn")
    show([walker, bundle], True)
    aim(cam, (0.1, 0, 1.2), (0.9, -0.8, 0.25), 6, lens=35); r("c_after_bundle")
    sheet_equal(tmp[:], 2, os.path.join(out, "4-before-after-34-10m-day.png"), 1280, 720); tmp.clear()
    print("[carry] previews ->", out)


def sheet_equal(paths, cols, out, w, h, pad=6):
    """Like sheet(), after scaling every tile to w x h (the 30 m crops are smaller)."""
    ims = []
    for p in paths:
        a = load_px(p)
        ah, aw = a.shape[:2]
        if (aw, ah) != (w, h):
            ys = (np.arange(h) * ah // h)
            xs = (np.arange(w) * aw // w)
            a = a[ys][:, xs]
        ims.append(a)
    rows = (len(ims) + cols - 1) // cols
    S = np.ones((rows * h + (rows + 1) * pad, cols * w + (cols + 1) * pad, 4), np.float32)
    S[..., :3] = 0.12
    for k, im in enumerate(ims):
        r_, c_ = divmod(k, cols)
        r_ = rows - 1 - r_
        S[pad + r_ * (h + pad):pad + r_ * (h + pad) + h, pad + c_ * (w + pad):pad + c_ * (w + pad) + w] = im
    save_px(S, out)
    for p in paths:
        os.remove(p)


# ------------------------------------------------------------------------------------------------ main
def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = argv[argv.index("--out") + 1] if "--out" in argv else os.path.abspath("gear-previews")
    res = int(argv[argv.index("--res") + 1]) if "--res" in argv else 900
    os.makedirs(out, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if "--export" in argv:          # skis + board (DECISIONS 712 / 717) and poles, LOD0 only (DECISIONS 719)
        letter = argv[argv.index("--letter") + 1]
        root = argv[argv.index("--import-root") + 1] if "--import-root" in argv else os.path.join(
            os.path.dirname(os.path.abspath(__file__)), "..", "import")
        only = argv[argv.index("--only") + 1].split(",") if "--only" in argv else None
        export_gear(os.path.abspath(root), letter, only)
        return
    cam, snow = setup_scene(res)
    if "--carry" in argv:
        carry_previews(out, res, cam, snow)
        return

    red, blue = PALETTE[0], PALETTE[1]
    skis = build_skis(red)
    skis1 = build_skis(red, lod=1)
    poles = build_poles(red)
    board = build_board(blue)
    board1 = build_board(blue, lod=1)
    px_ski = build_proxy("ski")
    px_brd = build_proxy("board")

    counts = {"SkiSkierSkis": (tris(skis), tris(skis1)), "SkiSkierPoles": (tris(poles), None),
              "SkiSkierBoard": (tris(board), tris(board1))}
    dims = {o.name: tuple(round(x, 3) for x in o.dimensions) for o in (skis, poles, board)}
    print("[gear] tris", counts)
    print("[gear] dims (x fwd, y lat, z up)", dims)
    for k, (l0, l1) in counts.items():
        b0, b1 = BUDGET[k]
        print(f"[gear] {k}: LOD0 {l0} / {b0}" + (f", LOD1 {l1} / {b1}" if l1 is not None else ""))
        assert l0 <= b0 * 1.05 and (l1 is None or l1 <= b1 * 1.05), f"{k} over budget"
    for g in (skis, poles):
        bb = [g.matrix_world @ Vector(c) for c in g.bound_box]
        print(f"[gear] {g.name} min z {min(v.z for v in bb):.4f}")
    gt = [pole_points(s) for s in (-1, 1)]
    ang = math.degrees(math.atan2((gt[0][0] - gt[0][1]).xy.length, gt[0][0].z - gt[0][1].z))
    print(f"[gear] pole grip {tuple(round(x, 3) for x in gt[1][0])} tip {tuple(round(x, 3) for x in gt[1][1])} "
          f"angle from vertical {ang:.1f} deg")

    for sh in (1.0, 0.75, 0.5, 0.0):
        print(f"[gear] pole clearance lean 25 / slope 35 / tilt {BODY_TILT:.0f} / body slope share {sh:.2f}: "
              f"{pole_clearance(share=sh):+.3f} m (flat, lean 25: {pole_clearance(slope=0.0):+.3f})")
    if "--set" in argv and argv[argv.index("--set") + 1] == "d":
        phone_set_d(out, res, cam, snow, skis, poles)
        return
    if "--set" in argv and argv[argv.index("--set") + 1] == "c":
        phone_set_c(out, res, cam, snow, skis, poles, px_ski)
        return

    ski_set = [skis, poles]
    sk_all = [skis, poles, px_ski]
    for o in (px_brd, board, board1):
        o.location.x += 0.0
    tmp = []

    def r(name):
        p = os.path.join(out, f"_{name}.png")
        tmp.append(p)
        return render(p)

    # 1. skis + poles alone: top, side, 3/4, under, close (tip + boot zone)
    show([skis, poles], True)
    c = (0.08, 0, 0.35)
    aim(cam, (0.08, 0, 0.02), (0, 0, 1), 6, ortho=2.3); r("s_top")
    aim(cam, c, (0, -1, 0), 6, ortho=2.3); r("s_side")
    aim(cam, c, (1.0, -1.1, 0.8), 4.2, lens=45); r("s_34")
    snow.hide_render = True
    aim(cam, (0.08, 0, 0.0), (0.2, -0.3, -1), 5, ortho=2.3); r("s_under")
    snow.hide_render = False
    aim(cam, (0.80, 0.0, 0.04), (0.7, -1.0, 0.5), 1.1, lens=50); r("s_close_tip")
    show([skis, poles, px_ski], True)
    aim(cam, (0.30, -0.22, 1.02), (0.9, -1.0, 0.35), 1.3, lens=50); r("s_close_grip_hand")
    show([skis, poles], True)
    tri = sheet(tmp[:], 3, os.path.join(out, "1-skis-poles-angles.png")); tmp.clear()

    # 2. on the 1.75 m proxy (e-scooter stance): side, back, front 3/4, top
    show(sk_all, True)
    c = (0.05, 0, 0.85)
    aim(cam, c, (0, -1, 0.05), 7, ortho=2.4); r("p_side")
    aim(cam, c, (-1, 0, 0.12), 7, ortho=2.4); r("p_back")
    aim(cam, c, (1.0, -0.8, 0.45), 4.6, lens=40); r("p_34front")
    aim(cam, c, (-0.8, -1.0, 0.6), 4.6, lens=40); r("p_34back")
    sheet(tmp[:], 2, os.path.join(out, "2-skier-proxy-stance.png")); tmp.clear()

    # 3. lean 23 deg (black-tier cap): body, skis and poles rolled about the travel axis together
    rot = Matrix.Rotation(math.radians(23), 4, "X")
    # Rolling about the boot midpoint sinks the inside ski by (stance / 2 + half width) x sin(lean) ~ 6 cm at 23 deg.
    # The preview lifts the group so the low edge sits on the snow (what the pose code should do, see the spec).
    lift = (SKI_HALF_GAP + 0.049 * SKI_W) * math.sin(math.radians(23))
    print(f"[gear] lean 23 deg: inside-ski sink without a lift = {lift:.3f} m")
    rot = Matrix.Translation((0, 0, lift)) @ rot
    for o in sk_all:
        o.matrix_world = rot @ o.matrix_world
    aim(cam, (0, 0.2, 0.8), (-1, 0, 0.12), 7, ortho=2.6); r("l_back")
    aim(cam, (0, 0.2, 0.8), (1.0, -0.6, 0.3), 4.8, lens=40); r("l_front")
    for o in sk_all:
        o.matrix_world = rot.inverted() @ o.matrix_world
    sheet(tmp[:], 2, os.path.join(out, "3-skier-lean-23.png")); tmp.clear()

    # 4. snowboard alone + on the proxy
    show([board], True)
    aim(cam, (0, 0, 0.05), (0, 0, 1), 6, ortho=1.9); r("b_top")
    aim(cam, (0, 0, 0.1), (0, -1, 0.02), 6, ortho=1.9); r("b_side")
    aim(cam, (0, 0, 0.05), (0.9, -1.0, 0.8), 2.8, lens=45); r("b_34")
    snow.hide_render = True
    aim(cam, (0, 0, 0.0), (0.2, -0.3, -1), 5, ortho=1.9); r("b_under")
    snow.hide_render = False
    aim(cam, (0.265, 0, 0.08), (0.6, -1.0, 0.8), 0.9, lens=50); r("b_close_binding")
    show([board, px_brd], True)
    aim(cam, (0, 0, 0.85), (1.0, 0.9, 0.35), 4.6, lens=40); r("b_proxy")
    sheet(tmp[:], 3, os.path.join(out, "4-snowboard.png")); tmp.clear()

    # 5. color variants (the rack palette), skis + poles + boards on snow
    variants = []
    for k, col in enumerate(PALETTE):
        sk = build_skis(col, name=f"var_ski_{k}")
        pl = build_poles(col, name=f"var_pole_{k}")
        bd = build_board(col, name=f"var_board_{k}")
        y = (k - 3) * 0.75
        for o in (sk, pl):
            o.location = (0.0, y, 0.0)
        pl.hide_render = True
        bd.location = (0.0, y, 0.0)
        bd.rotation_euler = (0, 0, 0)
        bd.location.x = -2.4
        variants += [sk, pl, bd]
    show(variants, True)
    for o in variants:
        if o.name.startswith("var_pole"):
            o.hide_render = True
    aim(cam, (-1.2, 0, 0.0), (0.35, -0.5, 1.0), 6.8, lens=35); r("v_lineup")
    sheet(tmp[:], 1, os.path.join(out, "5-color-variants.png")); tmp.clear()

    # 6. game distance: ~40 m, 1080p-equivalent crop (horizontal FOV ~60 deg), skier + boarder side by side
    extra = []
    for k, (ci, dx, dy) in enumerate(((2, -3.0, -2.0), (4, 2.5, -3.5), (3, -1.5, 4.5))):   # yellow, black, green
        sk = build_skis(PALETTE[ci], name=f"g_ski_{k}")
        pl = build_poles(PALETTE[ci], name=f"g_pole_{k}")
        px = build_proxy("ski", name=f"g_proxy_{k}")
        for o in (sk, pl, px):
            o.location = (dx, dy, 0.0)
        extra += [sk, pl, px]
    show(sk_all + [board, px_brd] + extra, True)
    for o in (board, px_brd):
        o.location.y = 3.0
    bpy.context.scene.render.resolution_x, bpy.context.scene.render.resolution_y = 1920, 1080
    aim(cam, (0, 1.5, 0.8), (0.55, -0.75, 0.55), 40, lens=21); r("g_40m_full")
    a = load_px(tmp[-1])
    h, w = a.shape[:2]
    crop = a[h // 2 - 135:h // 2 + 135, w // 2 - 240:w // 2 + 240]
    big = np.repeat(np.repeat(crop, 3, 0), 3, 1)
    save_px(big, os.path.join(out, "6-game-distance-40m-crop-x3.png"))
    os.replace(tmp[-1], os.path.join(out, "6-game-distance-40m-full.png")); tmp.clear()
    # 7. board + proxy turned 80 deg to the travel line (plan 1.1 A1): a skid / traverse check. Red arrow = travel (+X).
    bpy.context.scene.render.resolution_x, bpy.context.scene.render.resolution_y = res, int(res * 0.75)
    for o in (board, px_brd):
        o.location = (0, 0, 0)
    bpy.context.view_layer.update()          # matrix_world is stale until the depsgraph updates
    mb = MB()
    shaft = [(-1.6, -0.025, 0.002), (0.9, -0.025, 0.002), (0.9, 0.025, 0.002), (-1.6, 0.025, 0.002)]
    head = [(0.9, -0.10, 0.002), (1.25, 0.0, 0.002), (0.9, 0.10, 0.002)]
    mb.prism([shaft, [(p[0], p[1], 0.006) for p in shaft]], 0)
    mb.prism([head, [(p[0], p[1], 0.006) for p in head]], 0)
    arrow = mb.build("travel_arrow", [mat("arrow", (0.85, 0.12, 0.10), 0.6)])
    yaw = Matrix.Rotation(math.radians(80), 4, "Z")
    for o in (board, px_brd):
        o.matrix_world = yaw @ o.matrix_world
    show([board, px_brd, arrow], True)
    aim(cam, (0, 0, 0.8), (0.9, -1.0, 0.75), 5.2, lens=40); r("t_34")
    aim(cam, (0, 0, 0.1), (0, 0, 1), 8, ortho=3.4); r("t_top")
    aim(cam, (0, 0, 0.85), (1, 0, 0.12), 7, ortho=2.4); r("t_front")
    aim(cam, (0, 0, 0.85), (-0.3, 1.0, 0.25), 6, lens=40); r("t_side")
    sheet(tmp[:], 2, os.path.join(out, "7-board-turned-80deg-to-travel.png")); tmp.clear()
    print("[gear] previews ->", out)


main()
