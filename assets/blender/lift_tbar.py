"""
lift_tbar.py - the T-bar surface lift: hanger, stick with crossbar, line tower in three heights, base station, top station.

    blender --background --factory-startup -t 4 --python-exit-code 1 --python assets/blender/lift_tbar.py [-- <asset name> ...]

This file builds the meshes and checks them (triangle caps, rope contact, hanger clearance on every rope grade). It exports nothing.
lift_tbar_finish.py adds the bones, the maps and the export. The preview pictures come from lift_tbar_stage.py.

AXES (meters, Z up, z 0 = grade)
- Hanger and stick: origin on the rope axis. +X = travel. -Y = outboard (away from the other rope).
- Tower: origin on the post axis. +X = uphill. The up lane is y = -HALF_GAUGE, the down lane is y = +HALF_GAUGE.
- Both stations: origin under the center of the bull wheel. The line leaves toward -X at both stations, as in lift_terminal.py.
  Base: riders load on the +Y lane and travel to -X. Top: riders arrive on the -Y lane and travel to +X.
  The rope turns counterclockwise when seen from above. So "outboard" is on the right side of the travel on both lanes.
  One hanger mesh serves both lanes.

HOW THE BAR SLIDES
The stick moves along the hanger axis. Its reach s = distance from the rope to the crossbar, REACH_EMPTY to REACH_MAX. The upper
end of the stick is a thin cord. It hides in the block and in the spring box while the bar is up. The hanger has its own
short cord under the box. It hides in the handle while the bar is up. The two cords overlap at every reach (check_slide).

COLOR. Structure = "paint" (dark steel, recolor slot 1). Fittings = "galv". Wheels = the wheel of all our lifts (cs2_sheaves).
Crash pad and stick handle = "pad" (orange, recolor slot 2). Huts = "hutclad" planks with dark steel trim and a galvanized roof.

LODS. build(name, level=1 or 2) gives the lower levels of the hanger, the stick and the towers. Each keeps the marks that tell a
T-bar from a chair lift: spring box, stick, crossbar, orange pad, two wheels for each rope. The stations get their lower levels from the
finished mesh (lift_tbar_finish.py).
"""

import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_kit as K          # noqa: E402
import cs2_liftdress as D    # noqa: E402
import cs2_sheaves as S      # noqa: E402

# ------------------------------------------------------------------------------------------------ the line
HALF_GAUGE = 1.50              # rope to lift centerline. Rope gauge 3.0 m
ROPE_R = 0.024                 # the rope modeled in the stations, as in our chair stations
WHEEL_R, WHEEL_W = 0.20, 0.13  # the wheel of our fixed-grip towers
WHEEL_PITCH = 0.52
ROCKER_HALF = WHEEL_PITCH / 2 + WHEEL_R + 0.065   # the rocker carries a rope guard beyond each wheel
SEAT = 0.2326                  # tower: rope axis to wheel axle for the game cable (hexagon, radius 0.060, half height 0.052), the
                               # same number as on our fixed-grip towers (lift_tower.rope_seat)
STATION_SEAT = WHEEL_R + ROPE_R   # stations: the modeled rope touches the crests, as in lift_terminal

# ------------------------------------------------------------------------------------------------ hanger and stick
# Proportions from the photos: rope to resting bar 2.6 m, stick to crossbar 1.5 : 1, stick to box width 4 : 1
# The neck bows outboard around the wheels. It comes back to the axis below them, also on the steepest rope (sweep)
NECK = ((0, -0.06, 0.0), (0, -0.24, -0.01), (0, -0.225, -0.63), (0, -0.03, -0.77))
STEM_TOP = 0.65                # top of the block over the spring box. The block hides the cord of the stick
CLAMP_R = 0.060                # covers the cable (h 0.052) and stays in the band that the wheels of our lifts roll over
BOX_R, BOX_W = 0.175, 0.15
BOX_Z = -1.00                  # center of the spring box
BAR_W = 0.92
HANDLE_L = 1.44                # thick part of the stick above the crossbar
REACH_EMPTY = 2.60             # rope to crossbar with the bar up
CORD_END = REACH_EMPTY - 0.02  # lower end of the hanger's own cord
STICK_L = REACH_EMPTY - STEM_TOP - 0.01           # crossbar to the upper end of the cord of the stick
CORD_LAP = 0.06
REACH_MAX = CORD_END + STICK_L - CORD_LAP
RAKE_DEG = 15.0                # loaded: rope point ahead, bar behind. The same on every grade
BAR_OVER_SNOW = 0.80
YAW_MAX_DEG = 20.0             # every stick may turn around its own axis by this much, so that no two bars hang alike

# ------------------------------------------------------------------------------------------------ tower
#: rope height over the track at the tower. 4.4 works on every grade from 0 to 45 %, 4.8 up to 26 % (reach_table),
#: 4.1 is for crests and for the towers next to a station
TOWERS = {"SkiTBarTower41A": 4.10, "SkiTBarTower44A": 4.40, "SkiTBarTower48A": 4.80}
#: hold-down towers for hollows: the wheels lie over the rope
HOLD_TOWERS = {"SkiTBarTower41HoldA": 4.10, "SkiTBarTower44HoldA": 4.40}
ALL_TOWERS = {**TOWERS, **HOLD_TOWERS}
POST_R, POST_R_TOP = 0.185, 0.145
PIER_HALF, PIER_TOP, PIER_BOTTOM = 0.48, 0.16, -0.60
ARM_OVER_ROPE = 0.46           # crossarm center above the rope
HOLD_ARM_OVER_ROPE = 0.66      # the same on a hold-down tower: the wheels turn under the arm
LIFT_OVER_ARM, HOLD_LIFT_OVER_ARM = 0.78, 0.74   # lifting frame. The tops of all towers differ by 0.1 m or more
ARM_H, ARM_D = 0.20, 0.16
ARM_HALF = 1.62
RIG_Y = HALF_GAUGE - WHEEL_W / 2 - 0.055      # center of the inboard rocker beam
PLATE = (0.36, 0.20)           # number plate

# ------------------------------------------------------------------------------------------------ stations
BULL_R = HALF_GAUGE            # rope axis radius on the bull wheel
STATION_ROPE_Z = 3.40          # a resting bar hangs 0.80 m over the snow: the height at which the riders take it
BASE_OUT_X = -3.00             # center of the outrigger wheels, base
TOP_OUT_X = -2.02              # the same, top
BASE_ANCHORS = {"up": (BASE_OUT_X - WHEEL_PITCH / 2, HALF_GAUGE, STATION_ROPE_Z),
                "down": (BASE_OUT_X - WHEEL_PITCH / 2, -HALF_GAUGE, STATION_ROPE_Z)}
TOP_ANCHORS = {"up": (TOP_OUT_X - WHEEL_PITCH / 2, -HALF_GAUGE, STATION_ROPE_Z),
               "down": (TOP_OUT_X - WHEEL_PITCH / 2, HALF_GAUGE, STATION_ROPE_Z)}
LOAD_POINT = (-1.20, HALF_GAUGE, 0.0)         # riders stand here, facing -X
UNLOAD_POINT = (-4.50, -HALF_GAUGE, 0.0)      # riders let go here, before the wheel, and leave to -Y
#: base: the pairs wait here, first pair first, facing the next point. The second point lies in the gap of the fence
QUEUE_POINTS = ((1.60, 2.95, 0.0), (3.30, 2.70, 0.0), (5.00, 2.45, 0.0), (6.70, 2.20, 0.0))
POST_X = -1.00                 # base post: on the line side of the wheel, between the lanes, so that no bar passes it
TOP_POST_X = -0.50             # top post
HUT_Y = 3.46                   # window wall of both huts (+Y side)
BASE_HUT_X, TOP_HUT_X = -1.20, -1.00          # hut centers along the line
CW_X = 3.88                    # counterweight center, behind the ring
#: the bar's path: free air around it, and how far a bar swings out on the wheel
AIR, SWING_OUT = 0.60, 0.70

#: pictogram "let go of the bar" on a 0.72 x 0.56 m board: strokes (x0, y0, x1, y1, width) and discs (x, y, radius), meters
LET_GO_SIZE = (0.72, 0.56)
LET_GO = (((0.17, 0.51, 0.17, 0.215, 0.022), (0.085, 0.215, 0.255, 0.215, 0.030), (0.085, 0.215, 0.060, 0.240, 0.026),
           (0.255, 0.215, 0.280, 0.240, 0.026),                                                      # the bar, let go
           (0.500, 0.365, 0.470, 0.245, 0.062), (0.470, 0.240, 0.515, 0.165, 0.040), (0.515, 0.165, 0.475, 0.085, 0.036),
           (0.360, 0.070, 0.640, 0.070, 0.018), (0.640, 0.070, 0.672, 0.092, 0.018),                 # skier on the way out
           (0.490, 0.355, 0.375, 0.375, 0.028), (0.375, 0.375, 0.340, 0.408, 0.012), (0.375, 0.375, 0.328, 0.378, 0.012),
           (0.375, 0.375, 0.340, 0.348, 0.012),                                                      # arm and open hand
           (0.565, 0.270, 0.665, 0.270, 0.020), (0.665, 0.270, 0.630, 0.300, 0.020), (0.665, 0.270, 0.630, 0.240, 0.020)),
          ((0.515, 0.445, 0.042),))

CAPS = {"SkiTBarHangerA": 300, "SkiTBarStickA": 120, "SkiTBarTower41A": 1500, "SkiTBarTower44A": 1500,
        "SkiTBarTower48A": 1500, "SkiTBarTower41HoldA": 1500, "SkiTBarTower44HoldA": 1500, "SkiTBarBaseA": 4000,
        "SkiTBarTopA": 2000}
CAP_SLACK = 1.05
#: the share of the sides of every round part that a level keeps (at least three sides)
LOD_SIDES = {0: 1.0, 1: 0.55, 2: 0.36}
#: name starts that a lower level of a tower leaves out
TOWER_LOD1_DROP = ("bolt_", "ladder_standoff", "stepbrk_", "platelug_", "conduit", "axle_", "horn_", "mastcap", "flange")
TOWER_LOD2_DROP = TOWER_LOD1_DROP + ("guard_", "pivot_", "gusset", "ladder_rung", "jbox", "armcap_", "grate_",
                                     "hazard_")
_level = 0


def _sides(n):
    return n if _level == 0 else max(3, round(n * LOD_SIDES[_level]))


# ------------------------------------------------------------------------------------------------ small builders
def box(name, lo, hi, key, drop=()):
    c = [(a + b) / 2 for a, b in zip(lo, hi)]
    s = [abs(b - a) for a, b in zip(lo, hi)]
    return (K.add_box(name, s, c, drop=drop), key)


def bar(name, p0, p1, w, h, key, caps=True):
    """A square bar from p0 to p1: w across, h in the vertical plane."""
    a, b = Vector(p0), Vector(p1)
    d = (b - a).normalized()
    up = Vector((0, 0, 1)) if abs(d.z) < 0.99 else Vector((1, 0, 0))
    side = up.cross(d).normalized()
    n = d.cross(side)
    rot = Matrix((d, side, n)).transposed().to_euler()
    return (K.add_box(name, ((b - a).length, w, h), (a + b) / 2, rot, drop=() if caps else ("+X", "-X")), key)


def cyl(name, p0, p1, r, segs, key, caps="both", r2=None):
    a, b = Vector(p0), Vector(p1)
    rot = (b - a).to_track_quat("Z", "Y").to_euler()
    return (K.add_cyl(name, r, (b - a).length, (a + b) / 2, rot, _sides(segs), caps, r2), key)


def tube(name, pts, r, segs, key, caps="none", bend=4, fillet=None):
    return (K.tube_along(name, pts, r, segs, caps, bend, fillet), key)


def quad(name, corners, key):
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    bm.faces.new([bm.verts.new(c) for c in corners])
    f = bm.faces[:][0]
    for lp, uv in zip(f.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
        lp[bm.loops.layers.uv.active].uv = uv
    return (K._new_obj(name, bm), key)


def lathe_z(name, profile, segs, key, loc=(0, 0, 0)):
    """A closed profile [(r, z)] turned around Z."""
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    rings = [[bm.verts.new((r * math.cos(2 * math.pi * k / segs), r * math.sin(2 * math.pi * k / segs), z))
              for k in range(segs)] for r, z in profile]
    n = len(rings)
    for i in range(n):
        a, b = rings[i], rings[(i + 1) % n]
        for k in range(segs):
            j = (k + 1) % segs
            bm.faces.new((a[k], a[j], b[j], b[k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    return (K._new_obj(name, bm, loc), key)


def moved(parts, m):
    """The parts with the matrix m baked into their transform."""
    for o, _k in parts:
        o.matrix_world = m @ o.matrix_basis
    return parts


def tris(parts):
    return sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o, _k in parts)


def join(name, parts, mats):
    """One object with one material slot per key. `mats`: {key: material}."""
    keys = []
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    for o, key in parts:
        if key not in keys:
            keys.append(key)
        mi = keys.index(key)
        me = o.data
        src = me.uv_layers.active
        vs = [bm.verts.new(o.matrix_basis @ v.co) for v in me.vertices]
        flip = o.matrix_basis.determinant() < 0
        for p in me.polygons:
            loops = list(p.loop_indices)
            if flip:
                loops.reverse()
            try:
                f = bm.faces.new([vs[me.loops[li].vertex_index] for li in loops])
            except ValueError:
                continue
            f.material_index = mi
            f.smooth = True
            if src is not None:
                for lp, li in zip(f.loops, loops):
                    lp[uvl].uv = src.data[li].uv
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for k in keys:
        me.materials.append(mats[k])
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    me.set_sharp_from_angle(angle=math.radians(66))
    for o, _k in parts:
        bpy.data.objects.remove(o, do_unlink=True)
    return ob


# ------------------------------------------------------------------------------------------------ hanger
def hanger_parts():
    w = BOX_W / 2
    # the clamp is round about Y: the hanger hangs plumb, so the clamp must cover the cable on every grade
    return [cyl("clamp", (0, 0.068, 0), (0, -0.075, 0), CLAMP_R, 10, "galv"),
            box("clampnut", (-0.034, -0.150, -0.045), (0.034, -0.105, 0.045), "galv"),
            tube("neck", list(NECK), 0.024, 6, "galv", bend=3, fillet=0.13),
            # the spring box: one light tone all over, so that it reads as a solid drum from far away
            cyl("drum", (0, -w, BOX_Z), (0, w, BOX_Z), BOX_R, 14, "alu"),
            cyl("drumcap", (0, -w, BOX_Z), (0, -w - 0.022, BOX_Z), 0.120, 8, "alu", "top"),
            cyl("drumcapin", (0, w, BOX_Z), (0, w + 0.022, BOX_Z), 0.120, 8, "alu", "top"),
            box("drumear", (-0.034, -0.045, BOX_Z + BOX_R - 0.04), (0.034, 0.045, -STEM_TOP), "galv", drop=("-Z",)),
            cyl("throat", (0, 0, BOX_Z - BOX_R + 0.02), (0, 0, BOX_Z - BOX_R - 0.05), 0.036, 6, "rubber", "top"),
            cyl("cord", (0, 0, BOX_Z - BOX_R), (0, 0, -CORD_END), 0.0075, 4, "rubber", "none")]


def stick_parts():
    """Origin = crossbar center on the hanger axis."""
    n = 4
    pts = []
    for i in range(2 * n + 1):                        # a shallow bow: the middle lies ahead, the tips turn up
        t = (i - n) / n
        pts.append((-0.045 * t * t, t * BAR_W / 2, 0.075 * abs(t) ** 3))
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    rings = []
    for i, p in enumerate(pts):
        a, b = Vector(pts[max(i - 1, 0)]), Vector(pts[min(i + 1, 2 * n)])
        d = (b - a).normalized()
        u = Vector((1, 0, 0))
        w = d.cross(u).normalized()
        u = w.cross(d)
        rr = 0.027 if 0 < i < 2 * n else 0.021
        rings.append([bm.verts.new(Vector(p) + rr * (math.cos(k * math.pi / 2 + 0.785) * u + math.sin(k * math.pi / 2 + 0.785) * w))
                      for k in range(4)])
    for a, b in zip(rings, rings[1:]):
        for k in range(4):
            bm.faces.new((a[k], a[(k + 1) % 4], b[(k + 1) % 4], b[k]))
    bm.faces.new(rings[0])
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    return [(K._new_obj("crossbar", bm), "rubber"),
            cyl("boss", (0, 0, -0.028), (0, 0, 0.10), 0.036, 6, "rubber"),
            cyl("handle", (0, 0, 0.09), (0, 0, HANDLE_L), 0.021, 6, "pad", "top"),
            cyl("stickcord", (0, 0, HANDLE_L), (0, 0, STICK_L), 0.0060, 3, "rubber", "none")]


def hanger_lod(level):
    """The hanger with fewer sides: jaw, neck, spring box and cord. The highest and the lowest point stay."""
    w = BOX_W / 2 + 0.018
    neck = {1: dict(segs=4, bend=2, fillet=0.13), 2: dict(segs=3, bend=2, fillet=0.10)}[level]
    path = list(NECK) if level == 1 else [*NECK[:-1], (0, 0, BOX_Z + BOX_R - 0.03)]          # no block on level 2: the neck ends in the box
    P = [cyl("clamp", (0, 0.068, 0), (0, -0.150, 0), CLAMP_R, 10, "galv"),
         tube("neck", path, 0.026, neck["segs"], "galv", bend=neck["bend"], fillet=neck["fillet"]),
         cyl("drum", (0, -w, BOX_Z), (0, w, BOX_Z), BOX_R, 16, "alu"),
         tube("cord", [(0, 0, BOX_Z - BOX_R), (0, 0, -CORD_END)], 0.0085, 3, "rubber")]
    if level == 1:
        P.append(box("drumear", (-0.034, -0.045, BOX_Z + BOX_R - 0.04), (0.034, 0.045, -STEM_TOP), "galv", drop=("-Z",)))
    return P


def stick_lod(level):
    """The stick with fewer sides: the bowed crossbar, the orange handle and the cord."""
    r = 0.029
    pts = [(-0.045 * t * t, t * BAR_W / 2, 0.075 * abs(t) ** 3) for t in ((-1.0, -0.5, 0.5, 1.0) if level == 1 else (-1.0, 0.0, 1.0))]
    P = [tube("crossbar", pts, r, 3, "rubber", bend=2, caps="both" if level == 1 else "none"),
         tube("handle", [(0, 0, 0), (0, 0, HANDLE_L)], 0.022, 4 if level == 1 else 3, "pad"),
         tube("stickcord", [(0, 0, HANDLE_L), (0, 0, STICK_L)], 0.0070, 3, "rubber")]
    return P


def check_slide():
    for s in (REACH_EMPTY, REACH_MAX):
        if CORD_END - (s - STICK_L) < CORD_LAP - 1e-6:
            raise RuntimeError(f"stick: the cords part at reach {s}")
    if REACH_EMPTY - HANDLE_L > -BOX_Z + BOX_R:
        raise RuntimeError("stick: the handle stops short of the spring box when the bar is up")
    if REACH_EMPTY - STICK_L < STEM_TOP:
        raise RuntimeError("stick: the cord sticks out over the block when the bar is up")
    return (REACH_EMPTY, round(REACH_MAX, 2))


def rope_for(reach, rake_deg, grade):
    """Rope height over the track at which a loaded bar has this reach. `grade` = rise per meter along the line."""
    a = math.radians(rake_deg)
    return BAR_OVER_SNOW + reach * (math.cos(a) - grade * math.sin(a))


def pose_for(rope_over_ground, grade=0.0):
    """(rake in degrees, reach) of a loaded bar."""
    a = math.radians(RAKE_DEG)
    return RAKE_DEG, (rope_over_ground - BAR_OVER_SNOW) / (math.cos(a) - grade * math.sin(a))


def reach_table(rakes=(15, 20, 25, 30), grades=(0.0, 0.15, 0.30, 0.45)):
    """{(rake, grade): (lowest rope, highest rope)} that the sliding stick can carry."""
    return {(r, g): (rope_for(REACH_EMPTY, r, g), rope_for(REACH_MAX, r, g)) for r in rakes for g in grades}


# ------------------------------------------------------------------------------------------------ wheel units
def wheel_unit(tag, cx, side, rope_z, over, arm_z, station=False):
    """Two wheels on a rocker, hung from a crossarm at height arm_z. side = +1 / -1 (lane y sign). `over` = the rope runs over
    the wheels (support). False = the wheels press on the rope from above (hold-down). The rocker has two halves, one plate beside the
    other. Each half turns on the pin at the height of the rope, so each wheel stays on its own span (tilt_train). Everything but the wheels, the axles and the short
    rope guards stays inboard, so the hanger passes outboard."""
    seat = STATION_SEAT if station else SEAT
    up = -1 if over else 1                            # the side of the rope on which the wheels lie
    az = rope_z + up * seat
    y = side * HALF_GAUGE
    ry = side * RIG_Y
    P = []
    for k, dx in enumerate((-WHEEL_PITCH / 2, WHEEL_PITCH / 2)):
        P += (S.wheel if _level == 0 else lod_wheel)(f"sheave_{tag}_{k}", f"liner_{tag}_{k}", WHEEL_R, WHEEL_W, (cx + dx, y, az))
        P.append(cyl(f"axle_{tag}{k}", (cx + dx, ry, az), (cx + dx, y + side * (WHEEL_W / 2 + 0.028), az), 0.022, 6, "galv",
                     "both"))
    half = ROCKER_HALF
    z0, z1 = sorted((az - up * 0.05, rope_z + up * -0.062))
    for k, sx in enumerate((-1, 1)):
        ya, yb = (ry - 0.022, ry - 0.001) if k == 0 else (ry + 0.001, ry + 0.022)
        xa, xb = sorted((cx - sx * 0.062, cx + sx * half))
        P.append(box(f"rocker_{tag}{k}", (xa, ya, az - 0.055), (xb, yb, az + 0.055), "galv"))
        P.append(box(f"horn_{tag}{k}", (cx - 0.062, ya + 0.003, z0), (cx + 0.062, yb - 0.003, z1), "galv"))
    # drop plate from the crossarm to the rocker pin
    y0 = ry - side * 0.050
    P.append(bar(f"drop_{tag}", (cx, y0, arm_z), (cx, y0, rope_z - 0.075), 0.050, 0.13, "paint"))
    P.append(cyl(f"pivot_{tag}", (cx, y0 - side * 0.05, rope_z), (cx, ry + side * 0.030, rope_z), 0.042, 8, "galv"))
    # rope guards: they catch a rope that jumps off to the outside. They end 0.09 m outboard of the rope
    for k, sx in enumerate((-1, 1)):
        gx = cx + sx * (half - 0.025)
        # station, line side: the rope bends away toward the guard, so this guard lies beyond the height of the axles
        tip = az + up * 0.05 if station and sx < 0 else rope_z + up * 0.095
        P.append(bar(f"guard_{tag}{k}", (gx, ry, az), (gx, y + side * 0.075, tip), 0.05, 0.016, "galv"))
    return P


def lod_wheel(name, liner, r, w, loc):
    """The wheel of the lower levels: two flat discs and one dark band, 8 sides on level 1 and 6 on level 2."""
    n = 8 if _level == 1 else 6
    x, y, z = loc
    ring = [(x + r * math.cos(2 * math.pi * (k + 0.5) / n), z + r * math.sin(2 * math.pi * (k + 0.5) / n)) for k in range(n)]
    out = []
    for nm, key, faces in ((name, S.WHEEL_KEY, "discs"), (liner, S.LINER_KEY, "band")):
        bm = bmesh.new()
        bm.loops.layers.uv.new("UVMap")
        A, B = ([bm.verts.new((px, y + s * w / 2, pz)) for px, pz in ring] for s in (-1, 1))
        if faces == "discs":
            bm.faces.new(A)
            bm.faces.new(list(reversed(B)))
        else:
            for k in range(n):
                j = (k + 1) % n
                bm.faces.new((A[j], A[k], B[k], B[j]))
        bm.normal_update()
        K._box_project_uv(bm)
        out.append((K._new_obj(nm, bm), key))
    return out


#: the parts of a tower that turn with the rope. Names on 0 turn with the span toward -X, names on 1 with the span toward +X
TRAIN = ("sheave_", "liner_", "axle_", "rocker_", "horn_", "guard_")


def tilt_train(parts, rope_z, back, front):
    """The halves of the rockers turned about the pins to the rope grades (rise per meter toward +X) of the two spans."""
    c = Matrix.Translation((0, 0, rope_z))
    m = [c @ Matrix.Rotation(-math.atan(g), 4, "Y") @ c.inverted() for g in (back, front)]
    for o, _k in parts:
        if o.name.startswith(TRAIN):
            o.matrix_world = m[int(o.name[-1])] @ o.matrix_world
    bpy.context.view_layer.update()
    return parts


# ------------------------------------------------------------------------------------------------ tower
def tower_parts(rope_z, hold=False):
    arm_z = rope_z + (HOLD_ARM_OVER_ROPE if hold else ARM_OVER_ROPE)
    top = arm_z + ARM_H / 2 + 0.10
    h = PIER_HALF
    P = [box("pier", (-h, -h, PIER_BOTTOM), (h, h, PIER_TOP), "concrete", ("-Z",)),
         box("flange", (-0.32, -0.32, PIER_TOP), (0.32, 0.32, PIER_TOP + 0.035), "paint", ("-Z",)),
         cyl("mast", (0, 0, PIER_TOP), (0, 0, top), POST_R, 14, "paint", "none", r2=POST_R_TOP),
         cyl("mastcap", (0, 0, top), (0, 0, top + 0.02), POST_R_TOP + 0.015, 12, "galv", "both")]
    for k in range(4):
        c = (0.255 * (-1 if k & 1 else 1), 0.255 * (-1 if k & 2 else 1))
        P.append(cyl(f"bolt_{k}", (*c, PIER_TOP + 0.03), (*c, PIER_TOP + 0.09), 0.028, 6, "galv", "top"))
    P.append(box("crossarm", (-ARM_D / 2, -ARM_HALF, arm_z - ARM_H / 2), (ARM_D / 2, ARM_HALF, arm_z + ARM_H / 2), "paint"))
    lift_z = arm_z + (HOLD_LIFT_OVER_ARM if hold else LIFT_OVER_ARM)
    for s in (-1, 1):
        P += K.gusset(f"arm{s}", 0.36, -0.36, 0.03, (0, s * 0.135, arm_z - ARM_H / 2), (0, 0, s * math.pi / 2), "paint")
        P.append(box(f"armcap_{s}", (-ARM_D / 2 - 0.012, s * ARM_HALF, arm_z - ARM_H / 2 - 0.012),
                     (ARM_D / 2 + 0.012, s * (ARM_HALF + 0.016), arm_z + ARM_H / 2 + 0.012), "galv"))
        P += wheel_unit("n" if s < 0 else "p", 0.0, s, rope_z, not hold, arm_z - ARM_H / 2)
        # lifting frame: two leaning posts and one long bar over both ropes, for the hoist that lifts the rope off
        P.append(bar(f"liftpost_{s}", (0, s * 1.02, arm_z + 0.06), (0, s * 1.46, lift_z), 0.075, 0.075, "paint", False))
        # work step beside the post, on the downhill side of the crossarm
        P.append(box(f"grate_{s}", (-ARM_D / 2 - 0.42, s * 0.42, arm_z - 0.05), (-ARM_D / 2, s * 1.20, arm_z - 0.015), "grate"))
        for j, yy in enumerate((0.50, 1.12)):
            P.append(bar(f"stepbrk_{s}{j}", (-ARM_D / 2 - 0.40, s * yy, arm_z - 0.065), (-ARM_D / 2, s * yy, arm_z - 0.075),
                         0.04, 0.03, "paint"))
    P.append(box("liftbar", (-0.045, -1.72, lift_z - 0.02), (0.045, 1.72, lift_z + 0.07), "paint"))
    # ladder on the downhill side of the post: two rails and rungs up to the step. Dark, as on the chair towers
    lx = -(POST_R + 0.17)
    z0, z1 = 0.55, arm_z + 0.62
    for s in (-1, 1):
        P.append(cyl(f"ladder_rail_{s}", (lx, s * 0.20, z0), (lx, s * 0.20, z1), 0.024, 5, "paint", "both"))
        for j, z in enumerate((0.85, 0.5 * (0.85 + rope_z), rope_z - 0.15)):
            P.append(bar(f"ladder_standoff_{s}{j}", (lx, s * 0.20, z), (-0.06, s * 0.10, z), 0.035, 0.03, "paint", False))
    n = int((z1 - 0.25 - z0 - 0.12) / 0.32)
    for k in range(n + 1):
        z = z0 + 0.12 + 0.32 * k
        P.append(cyl(f"ladder_rung_{k}", (lx, -0.20, z), (lx, 0.20, z), 0.015, 3, "paint", "none"))
    # number plate under the crossarm on the up lane side, read from both travel directions
    P.append(box("plate", (-0.012, -0.88, arm_z - ARM_H / 2 - 0.02 - PLATE[1]), (0.012, -0.88 + PLATE[0], arm_z - ARM_H / 2 - 0.02),
                 "plate"))
    for k, yy in enumerate((-0.82, -0.58)):
        P.append(box(f"platelug_{k}", (-0.016, yy - 0.02, arm_z - ARM_H / 2 - 0.05), (0.016, yy + 0.02, arm_z - ARM_H / 2), "galv",
                     ("+Z",)))
    P += crashpad("mast", PIER_TOP + 0.06, 2.00, 0.36)
    # safety line: conduit and a junction box on the post
    P.append(box("jbox", (-0.09, POST_R - 0.04, 2.25), (0.09, POST_R + 0.09, 2.52), "galv", ("-Y",)))
    P.append(cyl("conduit", (0, POST_R + 0.02, 2.52), (0, POST_R_TOP + 0.01, arm_z - ARM_H / 2), 0.016, 4, "galv", "none"))
    return P


def crashpad(tag, z0, z1, r=0.36, t=0.07, segs=9, arc=270.0, at=(0.0, 0.0), turn=0.0):
    """Pad shell around a post, open toward -X (turned by `turn` degrees), with the yellow and black band of the chair towers."""
    segs = _sides(segs)
    half = math.radians(arc) / 2
    ang = [math.radians(turn) - half + i * 2 * half / segs for i in range(segs + 1)]

    def ring(bm, rr, z):
        return [bm.verts.new((at[0] + rr * math.cos(a), at[1] + rr * math.sin(a), z)) for a in ang]
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    R = [ring(bm, *q) for q in ((r, z0), (r, z1), (r - t, z1), (r - t, z0))]
    for i in range(4):
        a, b = R[i], R[(i + 1) % 4]
        for k in range(segs):
            bm.faces.new((a[k], a[k + 1], b[k + 1], b[k]))
    bm.faces.new([q[0] for q in R])
    bm.faces.new([q[-1] for q in R])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    out = [(K._new_obj(f"crashpad_{tag}", bm), "pad")]
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    a, b = ring(bm, r + 0.004, z1 - 0.16), ring(bm, r + 0.004, z1 - 0.02)
    for k in range(segs):
        f = bm.faces.new((a[k], a[k + 1], b[k + 1], b[k]))
        for lp, (i, v) in zip(f.loops, ((k, 0.0), (k + 1, 0.0), (k + 1, 0.14), (k, 0.14))):
            lp[uv].uv = (r * (ang[i] - ang[0]), v)
    out.append((K._new_obj(f"hazard_{tag}", bm), "hazard"))
    return out


# ------------------------------------------------------------------------------------------------ bull wheel
def bull_wheel(segs=36, spokes=8):
    z = STATION_ROPE_Z
    root = BULL_R - ROPE_R
    P = [lathe_z("bullrim", [(1.37, z - 0.062), (1.545, z - 0.062), (root, z - 0.022), (root, z + 0.022), (1.545, z + 0.062),
                             (1.37, z + 0.062)], segs, "wheelsteel"),
         cyl("bullhub", (0, 0, z - 0.13), (0, 0, z + 0.13), 0.20, 14, "wheelsteel"),
         cyl("bullcap", (0, 0, z + 0.13), (0, 0, z + 0.20), 0.10, 8, "galv", "top")]
    for k in range(spokes):
        a = 2 * math.pi * (k + 0.5) / spokes
        d = Vector((math.cos(a), math.sin(a), 0))
        P.append(bar(f"spoke_{k}", d * 0.17 + Vector((0, 0, z)), d * 1.40 + Vector((0, 0, z)), 0.095, 0.075, "wheelsteel",
                     False))
    return P


def station_rope(out_x, majors=22):
    z = STATION_ROPE_Z
    x1 = out_x - WHEEL_PITCH / 2
    pts = [(x1, -HALF_GAUGE, z), (0, -HALF_GAUGE, z)]
    pts += [(BULL_R * math.sin(math.pi * k / majors), -BULL_R * math.cos(math.pi * k / majors), z) for k in range(1, majors)]
    pts += [(0, HALF_GAUGE, z), (x1, HALF_GAUGE, z)]
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    rings = []
    for i, p in enumerate(pts):
        d = (Vector(pts[min(i + 1, len(pts) - 1)]) - Vector(pts[max(i - 1, 0)])).normalized()
        s = Vector((0, 0, 1)).cross(d)
        rings.append([bm.verts.new(Vector(p) + ROPE_R * (math.cos(k * math.pi / 2.5) * s + Vector((0, 0, math.sin(k * math.pi / 2.5)))))
                      for k in range(5)])
    for a, b in zip(rings, rings[1:]):
        for k in range(5):
            bm.faces.new((a[k], a[(k + 1) % 5], b[(k + 1) % 5], b[k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    return [(K._new_obj("wheelrope", bm), "rope")]


def station_post(z1, w, x):
    """Square post on a concrete foot, with a base plate, bolts and gussets."""
    P = [box("foot", (x - 0.62, -0.55, -0.60), (x + 0.62, 0.55, 0.16), "concrete", ("-Z",)),
         box("baseplate", (x - 0.36, -0.36, 0.16), (x + 0.36, 0.36, 0.195), "paint", ("-Z",)),
         box("post", (x - w / 2, -w / 2, 0.19), (x + w / 2, w / 2, z1), "paint", ("-Z",))]
    for i, sx in enumerate((-1, 1)):
        for j, sy in enumerate((-1, 1)):
            P.append(cyl(f"postbolt_{i}{j}", (x + sx * 0.29, sy * 0.29, 0.195), (x + sx * 0.29, sy * 0.29, 0.25), 0.028, 6,
                         "galv", "top"))
    for s in (-1, 1):
        P += K.gusset(f"foot{s}", 0.15, 0.22, 0.025, (x, s * w / 2, 0.195), (0, 0, s * math.pi / 2), "paint")
        P += K.gusset(f"footx{s}", 0.15, 0.22, 0.025, (x + s * w / 2, 0, 0.195), (0, 0, 0 if s > 0 else math.pi), "paint")
    return P


# ------------------------------------------------------------------------------------------------ hut
def hut(x0, x1, hy, z_front, z_back, win_front, door_side, front_sill=1.0, small=False, side_span=None):
    """Operator hut with a lean-to roof that falls to the back (+X), so the snow slides off away from the lift. The window
    front looks along the line (-X). door_side = +1 / -1 (the Y wall that carries the door)."""
    fz = 0.16
    P = [box("hutslab", (x0 - 0.12, -hy - 0.12, -0.60), (x1 + 0.12, hy + 0.12, fz), "concrete", ("-Z",))]
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    V = [bm.verts.new(p) for p in ((x0, -hy, fz), (x1, -hy, fz), (x1, hy, fz), (x0, hy, fz),
                                   (x0, -hy, z_front), (x1, -hy, z_back), (x1, hy, z_back), (x0, hy, z_front))]
    for i in ((0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
        bm.faces.new([V[k] for k in i])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    if bm.faces[:][0].normal.y > 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    P.append((K._new_obj("hutwall", bm), "hutclad"))
    t = 0.09
    for i, (cx, sx, zz) in enumerate(((x0, -1, z_front), (x1, 1, z_back))):
        for j, sy in enumerate((-1, 1)):
            cy = sy * hy
            P.append(box(f"corner_{i}{j}", (cx - (0.07 if sx > 0 else 0.022), cy - (0.07 if sy > 0 else 0.022), fz),
                         (cx + (0.022 if sx > 0 else 0.07), cy + (0.022 if sy > 0 else 0.07), zz - 0.02), "trim", ("-Z", "+Z")))
    # sill board round the foot of the walls
    P.append(box("skirt", (x0 - 0.018, -hy - 0.018, fz), (x1 + 0.018, hy + 0.018, fz + 0.11), "trim", ("-Z",)))

    def window(tag, face, u0, u1, z0, z1, bars=0):
        """face "-X", "+Y", "-Y": frame, sill and pane on the wall."""
        fw, pr = 0.065, 0.045

        def at(name, a0, a1, c0, c1, d0, d1, key):
            if face == "-X":
                return box(name, (x0 - d1, a0, c0), (x0 - d0, a1, c1), key, ("+X",))
            s = 1 if face == "+Y" else -1
            return box(name, (a0, s * (hy + d0), c0), (a1, s * (hy + d1), c1), key, ("-Y",) if s > 0 else ("+Y",))
        Q = [at(f"win_{tag}_pane", u0, u1, z0, z1, -0.01, 0.012, "glass"),
             at(f"win_{tag}_l", u0 - fw, u0, z0, z1, 0, pr, "trim"), at(f"win_{tag}_r", u1, u1 + fw, z0, z1, 0, pr, "trim"),
             at(f"win_{tag}_t", u0 - fw, u1 + fw, z1, z1 + fw, 0, pr, "trim"),
             at(f"win_{tag}_sill", u0 - fw - 0.03, u1 + fw + 0.03, z0 - 0.05, z0, 0, 0.09, "galv")]
        for b in range(bars):
            u = u0 + (u1 - u0) * (b + 1) / (bars + 1)
            Q.append(at(f"win_{tag}_bar{b}", u - 0.02, u + 0.02, z0, z1, 0.0, 0.03, "trim"))
        return Q
    zt = min(z_front, z_back) - 0.32
    P += window("front", "-X", -win_front / 2, win_front / 2, front_sill + fz, zt + 0.12, 1)
    side = "-Y" if door_side > 0 else "+Y"
    xm = (x0 + x1) / 2
    ww = min(0.45, (x1 - x0) / 2 - 0.25)
    a0, a1 = (x0 + side_span[0], x0 + side_span[1]) if side_span else (xm - ww, xm + ww)
    P += window("side", side, a0, a1, front_sill + fz, zt)
    dx = xm
    P += [(o, "trim" if ("jamb" in o.name or "head" in o.name) else "galv" if ("handle" in o.name or "kick" in o.name)
           else "door") for o, _k in K.door("hut", w=0.80, h=1.95, reveal=0.05, loc=(dx, door_side * hy, fz),
                                           facing="+Y" if door_side > 0 else "-Y")]
    # door step
    sy = door_side * (hy + 0.12)
    P.append(box("doorstep", (dx - 0.50, sy, -0.30), (dx + 0.50, sy + door_side * 0.42, fz - 0.05), "grate", ("-Z",)))
    # roof sheet with overhang, drip edge and snow bar
    slope = (z_back - z_front) / (x1 - x0)
    ox0, ox1, oy = x0 - 0.38, x1 + 0.22, hy + 0.22

    def rz(x):
        return z_front + slope * (x - x0)
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    th = 0.10
    V = [bm.verts.new((x, y, rz(x) + dz)) for dz in (0.0, th) for x, y in ((ox0, -oy), (ox1, -oy), (ox1, oy), (ox0, oy))]
    for i in ((3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
        bm.faces.new([V[k] for k in i])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    P.append((K._new_obj("hutroof", bm), "roof"))
    for s in (-1, 1):
        P.append(bar(f"drip_{s}", (ox0, s * (oy + 0.012), rz(ox0) + th - 0.055), (ox1, s * (oy + 0.012), rz(ox1) + th - 0.055),
                     0.024, 0.15, "trim"))
    P.append(box("drip_f", (ox0 - 0.024, -oy - 0.024, rz(ox0) - 0.03), (ox0, oy + 0.024, rz(ox0) + th + 0.02), "trim"))
    P.append(box("drip_b", (ox1, -oy - 0.024, rz(ox1) - 0.03), (ox1 + 0.024, oy + 0.024, rz(ox1) + th - 0.01), "trim"))
    sx = x1 - 0.12
    for k, dz in enumerate((0.11,) if small else (0.07, 0.15)):
        P.append(cyl(f"snowbar_{k}", (sx, -oy + 0.06, rz(sx) + th + dz), (sx, oy - 0.06, rz(sx) + th + dz), 0.014, 5, "galv"))
    nb = 2 if small else 3
    for k in range(nb):
        yy = -oy + 0.16 + k * (2 * oy - 0.32) / (nb - 1)
        P.append(box(f"snowbrk_{k}", (sx - 0.02, yy - 0.012, rz(sx) + th - 0.02), (sx + 0.05, yy + 0.012, rz(sx) + th + 0.18),
                     "galv", ("-Z",)))
    if not small:              # stove pipe
        px, py = x1 - 0.42, -door_side * (hy - 0.35)
        P += [cyl("pipe", (px, py, rz(px)), (px, py, rz(px) + 0.62), 0.055, 8, "galv", "none"),
              cyl("pipecap", (px, py, rz(px) + 0.62), (px, py, rz(px) + 0.70), 0.095, 8, "galv", r2=0.02)]
    info = {"door": (dx, door_side * hy, fz), "door_top": fz + 2.01, "front_x": x0, "front_top": z_front, "rz": rz, "floor": fz}
    return P, info


def turned_hut(cx, *a, **k):
    """hut() turned by 90 degrees: the window front looks to -Y (at the track), the center stands at x = cx."""
    H, info = hut(*a, **k)
    m = Matrix.Translation((cx, 0, 0)) @ Matrix.Rotation(math.pi / 2, 4, "Z")
    info["m"] = m
    return H, info


def fence(tag, pts, pitch=1.6):
    """Timber fence along a polyline: round posts and two boards on the far side of the posts."""
    P, n = [], 0
    for (ax, ay), (bx, by) in zip(pts, pts[1:]):
        length = math.hypot(bx - ax, by - ay)
        k = max(1, round(length / pitch))
        ux, uy = (bx - ax) / length, (by - ay) / length
        for i in range(k + (1 if (bx, by) == pts[-1] else 0)):
            x, y = ax + (bx - ax) * i / k, ay + (by - ay) * i / k
            P.append(cyl(f"fencepost_{tag}{n}", (x, y, -0.40), (x, y, 1.12), 0.055, 6, "timber", "top"))
            n += 1
        for j, zz in enumerate((0.55, 0.98)):
            ox, oy = uy * 0.072, -ux * 0.072
            P.append(bar(f"fencerail_{tag}{n}{j}", (ax + ox - ux * 0.08, ay + oy - uy * 0.08, zz),
                         (bx + ox + ux * 0.08, by + oy + uy * 0.08, zz), 0.04, 0.13, "timber"))
    return P


# ------------------------------------------------------------------------------------------------ base station
def base_parts():
    z = STATION_ROPE_Z
    P = bull_wheel() + station_rope(BASE_OUT_X)
    # drive head: post on the line side, a beam that reaches back under the wheel, gearbox and a vertical motor
    beam_z0, beam_z1 = z - 0.64, z - 0.34
    x = POST_X
    P += station_post(beam_z1, 0.38, x)
    P.append(box("headbeam", (x + 0.19, -0.15, beam_z0), (0.36, 0.15, beam_z1), "paint", ("-X",)))
    P.append(box("headcap", (x - 0.23, -0.23, beam_z1), (x + 0.23, 0.23, beam_z1 + 0.025), "paint"))
    P.append(bar("headbrace", (x + 0.12, 0, beam_z0 - 0.62), (x + 0.62, 0, beam_z0 + 0.06), 0.14, 0.12, "paint", False))
    P.append(cyl("shaft", (0, 0, beam_z1), (0, 0, z - 0.13), 0.10, 10, "galv", "none"))
    P.append(cyl("bearing", (0, 0, beam_z1), (0, 0, beam_z1 + 0.09), 0.19, 12, "galv", "top"))
    P.append(cyl("gearring", (0, 0, beam_z0), (0, 0, beam_z0 - 0.08), 0.29, 14, "galv", "both"))
    P.append(cyl("gearbox", (0, 0, beam_z0 - 0.08), (0, 0, beam_z0 - 0.46), 0.25, 12, "drive", "both"))
    P.append(cyl("gearring2", (0, 0, beam_z0 - 0.46), (0, 0, beam_z0 - 0.52), 0.21, 12, "galv", "both"))
    P.append(cyl("motor", (0, 0, beam_z0 - 0.52), (0, 0, beam_z0 - 1.02), 0.165, 12, "drive", "both"))
    for k in range(3):
        zz = beam_z0 - 0.62 - 0.12 * k
        P.append(cyl(f"motorfin_{k}", (0, 0, zz), (0, 0, zz - 0.03), 0.185, 12, "drive", "both"))
    P.append(cyl("motorfan", (0, 0, beam_z0 - 1.02), (0, 0, beam_z0 - 1.10), 0.18, 12, "galv", "both"))
    P.append(box("motorbox", (-0.27, -0.10, beam_z0 - 0.86), (-0.14, 0.10, beam_z0 - 0.64), "galv"))
    P.append(tube("motorcable", [(-0.25, 0, beam_z0 - 0.80), (-0.46, 0.06, beam_z0 - 1.16), (x + 0.10, 0.24, beam_z0 - 1.30)], 0.018,
                  5, "rubber", bend=4))
    P.append(box("postbox", (x - 0.10, 0.19, beam_z0 - 1.44), (x + 0.12, 0.31, beam_z0 - 1.16), "galv", ("-Y",)))
    P.append(box("conduitdown", (x - 0.02, 0.19, 0.10), (x + 0.05, 0.26, beam_z0 - 1.44), "galv", ("-Z", "+Z")))
    P.append(cyl("brakedisc", (0, 0, z - 0.19), (0, 0, z - 0.165), 0.42, 18, "galv", "both"))
    P.append(box("brakecaliper", (-0.50, -0.09, beam_z1 - 0.005), (-0.30, 0.09, z - 0.10), "fire_red"))
    # frame toward the line: spine beam, outrigger post with a pad, crossarm
    ox = BASE_OUT_X
    arm_z = z + ARM_OVER_ROPE + 0.10
    P.append(box("outfoot", (ox - 0.42, -0.42, -0.60), (ox + 0.42, 0.42, 0.14), "concrete", ("-Z",)))
    P.append(box("outflange", (ox - 0.27, -0.27, 0.14), (ox + 0.27, 0.27, 0.175), "paint", ("-Z",)))
    for k in range(4):
        c = (ox + 0.21 * (-1 if k & 1 else 1), 0.21 * (-1 if k & 2 else 1))
        P.append(cyl(f"outbolt_{k}", (*c, 0.17), (*c, 0.23), 0.026, 5, "galv", "top"))
    P.append(cyl("outpost", (ox, 0, 0.14), (ox, 0, arm_z + 0.16), 0.13, 12, "paint", "none"))
    P.append(cyl("outpostcap", (ox, 0, arm_z + 0.16), (ox, 0, arm_z + 0.18), 0.15, 12, "galv"))
    P += crashpad("out", 0.22, 2.00, 0.28, turn=180.0, at=(ox, 0.0))
    P.append(box("spine", (ox + 0.10, -0.09, beam_z0 + 0.04), (x - 0.18, 0.09, beam_z1 - 0.04), "paint", ("+X", "-X")))
    P.append(box("outarm", (ox - 0.08, -ARM_HALF, arm_z - 0.10), (ox + 0.08, ARM_HALF, arm_z + 0.10), "paint"))
    for s in (-1, 1):
        P += K.gusset(f"outarm{s}", 0.34, -0.34, 0.03, (ox, s * 0.12, arm_z - 0.10), (0, 0, s * math.pi / 2), "paint")
        P.append(box(f"outarmcap_{s}", (ox - 0.092, s * ARM_HALF, arm_z - 0.112), (ox + 0.092, s * (ARM_HALF + 0.016),
                                                                                  arm_z + 0.112), "galv"))
        P += wheel_unit("n" if s < 0 else "p", ox, s, z, False, arm_z - 0.10, True)
    # boards. The rider at the load point looks to -X
    P.append(box("board_track", (ox + 0.08, 0.52, arm_z - 0.17), (ox + 0.10, 1.27, arm_z + 0.17), "galv", ("-X",)))
    P.append(quad("label_track", [(ox + 0.103, 0.53, arm_z - 0.16), (ox + 0.103, 1.26, arm_z - 0.16),
                                  (ox + 0.103, 1.26, arm_z + 0.16), (ox + 0.103, 0.53, arm_z + 0.16)], "label:track"))
    P += [(o, "label:load" if k == "label" else k) for o, k in
          D.board("load", (-2.86, 3.42, 1.95), (0.90, -0.44), 0.66, 0.385, mount="post", post_z0=0.0, fine=True)]
    P += D.estop_post("base", (0.22, 3.38), 0.0)
    # timber fences outside the ring of the bars: behind the wheel, and along the queue. The queue comes in between them
    P += fence("d", [(-1.70, -3.46), (1.55, -3.46), (3.46, -1.55), (3.46, 1.05)])
    P += fence("q", [(0.55, 3.80), (3.60, 3.80)])
    H, info = turned_hut(BASE_HUT_X, HUT_Y, HUT_Y + 2.0, 1.10, 2.78, 2.44, 1.50, +1, side_span=(0.24, 0.96))
    fx = info["front_x"]
    H.append(box("board_ops", (fx - 0.045, -0.54, 2.36), (fx - 0.022, 0.54, 2.66), "galv", ()))
    H.append(quad("label_ops", [(fx - 0.049, 0.53, 2.37), (fx - 0.049, -0.53, 2.37), (fx - 0.049, -0.53, 2.65),
                                (fx - 0.049, 0.53, 2.65)], "label:ops"))
    H += D.extinguisher("hut", (info["door"][0] + 0.72, 1.10), (0, 1), 0.75)
    H += D.tools("hut", (info["door"][0] - 0.62, 1.42), (0, 1), info["floor"] - 0.17, gap=0.26)
    # control cabinet on the wall beside the side window
    c0, w = fx + 1.26, -1.10
    H.append(box("cabinet", (c0, w - 0.22, 0.85), (c0 + 0.52, w, 1.65), "galv", ("+Y",)))
    H.append(box("cabinetdoor", (c0 + 0.03, w - 0.232, 0.88), (c0 + 0.49, w - 0.22, 1.62), "drive", ("+Y",)))
    H.append(cyl("cabinetlock", (c0 + 0.42, w - 0.23, 1.25), (c0 + 0.42, w - 0.255, 1.25), 0.022, 6, "wheelsteel", "top"))
    H.append(box("cabinetlabel", (c0 + 0.12, w - 0.238, 1.40), (c0 + 0.25, w - 0.23, 1.53), "safety_yellow", ("+Y",)))
    H.append(box("cabinetduct", (c0 + 0.20, w - 0.13, 0.05), (c0 + 0.30, w, 0.85), "galv", ("-Z", "+Z", "+Y")))
    P += moved(H, info["m"])
    return P, info


# ------------------------------------------------------------------------------------------------ top station
def top_parts():
    z = STATION_ROPE_Z
    P = bull_wheel(segs=26, spokes=6) + station_rope(TOP_OUT_X, 14)
    beam_z0, beam_z1 = z - 0.72, z - 0.46
    x = TOP_POST_X
    P += station_post(beam_z0, 0.34, x)
    ox = TOP_OUT_X
    # fixed frame: one long beam on the post. The wheel sits on a carriage that a counterweight pulls to +X
    P.append(box("headbeam", (ox - 0.10, -0.13, beam_z0), (0.46, 0.13, beam_z1), "paint"))
    P.append(bar("headbrace", (x - 0.12, 0, beam_z0 - 0.80), (x - 0.95, 0, beam_z0 + 0.04), 0.13, 0.11, "paint", False))
    P.append(box("carriage", (-0.40, -0.21, beam_z1 + 0.012), (0.40, 0.21, beam_z1 + 0.10), "galv"))
    for j, sy in enumerate((-1, 1)):
        P.append(box(f"shoe_{j}", (-0.36, sy * 0.13, beam_z1 - 0.10), (0.36, sy * 0.20, beam_z1 + 0.02), "galv", ("+Z",)))
    P.append(cyl("shaft", (0, 0, beam_z1 + 0.10), (0, 0, z - 0.13), 0.10, 10, "galv", "none"))
    # tension: a rope from the head of the wheel shaft runs over the ring of the bars to a concrete weight in its own frame
    cx, rz, rs = CW_X, z + 0.36, 0.17
    P.append(cyl("swivel", (0, 0, z + 0.20), (0, 0, rz + 0.05), 0.065, 8, "galv", "top"))
    P.append(cyl("cwropeh", (0.05, 0, rz), (cx - rs, 0, rz), 0.014, 4, "rope", "none"))
    P.append(cyl("cwropev", (cx, 0, rz - rs), (cx, 0, 1.70), 0.014, 4, "rope", "none"))
    P.append(cyl("cwsheave", (cx - rs, 0.035, rz - rs), (cx - rs, -0.035, rz - rs), rs - 0.012, 10, "wheelsteel"))
    for s in (-1, 1):
        P.append(box(f"cwcheek_{s}", (cx - rs - 0.07, s * 0.045, rz - rs - 0.07), (cx - rs + 0.07, s * 0.065, rz + 0.10), "paint"))
        P.append(box(f"cwpost_{s}", (cx - 0.07, s * 0.67, 0.10), (cx + 0.07, s * 0.81, rz + 0.22), "paint", ("-Z",)))
        P.append(box(f"cwstrap_{s}", (cx - 0.515, s * 0.30, 0.485), (cx + 0.515, s * 0.38, 1.515), "galv"))
    P.append(box("cwbeam", (cx - 0.08, -0.86, rz + 0.08), (cx + 0.08, 0.86, rz + 0.24), "paint"))
    P.append(box("cwarm", (cx - rs - 0.07, -0.065, rz + 0.08), (cx - 0.08, 0.065, rz + 0.20), "paint", ("+X",)))
    P.append(box("cweight", (cx - 0.50, -0.60, 0.50), (cx + 0.50, 0.60, 1.50), "concrete"))
    P.append(box("cweye", (cx - 0.05, -0.36, 1.50), (cx + 0.05, 0.36, 1.58), "paint", ("-Z",)))
    P.append(box("cwlug", (cx - 0.03, -0.05, 1.58), (cx + 0.03, 0.05, 1.72), "galv", ("-Z",)))
    P.append(box("cwfoot", (cx - 0.58, -0.98, -0.60), (cx + 0.58, 0.98, 0.14), "concrete", ("-Z",)))
    # outrigger crossarm on the end of the beam: it carries the wheels from below the rope
    arm_z = beam_z0 + 0.13
    P.append(box("outarm", (ox - 0.075, -RIG_Y + 0.07, arm_z - 0.09), (ox + 0.075, RIG_Y - 0.07, arm_z + 0.09), "paint"))
    for s in (-1, 1):
        P += top_wheels("n" if s < 0 else "p", ox, s, z, arm_z)
    # board for the arriving rider, who looks to +X. It hangs on the centerline, between the bars
    w, h, bx, bz = LET_GO_SIZE[0] / 2, LET_GO_SIZE[1], ox - 0.12, beam_z0 - 0.04
    P.append(box("board_unload", (bx, -w - 0.015, bz - h - 0.03), (bx + 0.02, w + 0.015, bz), "galv"))
    P.append(quad("label_unload", [(bx - 0.004, w, bz - h - 0.015), (bx - 0.004, -w, bz - h - 0.015),
                                   (bx - 0.004, -w, bz - 0.015), (bx - 0.004, w, bz - 0.015)], "label:letgo"))
    # safety wand under the bars: a rider who stays on pushes it and stops the lift
    wx = ox + 0.62
    P.append(cyl("wandpost", (wx, -0.36, -0.40), (wx, -0.36, 0.72), 0.045, 6, "galv", "top"))
    P.append(box("wandbox", (wx - 0.08, -0.43, 0.38), (wx + 0.08, -0.29, 0.56), "safety_yellow"))
    P.append(cyl("wand", (wx, -0.43, 0.46), (wx, -2.00, 0.46), 0.016, 4, "fire_red"))
    H, info = turned_hut(TOP_HUT_X, HUT_Y, HUT_Y + 1.34, 0.82, 2.62, 2.40, 1.05, -1, small=True)
    P += moved(H, info["m"])
    return P, info


def top_wheels(tag, cx, side, rope_z, arm_z):
    """The support pair of the top station: the rocker sits on the crossarm end."""
    az = rope_z - STATION_SEAT
    y, ry = side * HALF_GAUGE, side * RIG_Y
    P = []
    for k, dx in enumerate((-WHEEL_PITCH / 2, WHEEL_PITCH / 2)):
        P += S.wheel(f"sheave_{tag}_{k}", f"liner_{tag}_{k}", WHEEL_R, WHEEL_W, (cx + dx, y, az))
        P.append(cyl(f"axle_{tag}{k}", (cx + dx, ry, az), (cx + dx, y + side * (WHEEL_W / 2 + 0.028), az), 0.022, 6, "galv"))
    half = ROCKER_HALF
    P.append(box(f"rocker_{tag}", (cx - half, ry - 0.022, az - 0.055), (cx + half, ry + 0.022, az + 0.055), "galv"))
    P.append(box(f"riser_{tag}", (cx - 0.075, ry - side * 0.07, arm_z - 0.09), (cx + 0.075, ry - side * 0.15, az + 0.07), "paint"))
    P.append(cyl(f"pivot_{tag}", (cx, ry - side * 0.17, az), (cx, ry + side * 0.05, az), 0.042, 8, "galv"))
    for k, sx in enumerate((-1, 1)):
        gx = cx + sx * (half - 0.025)
        tip = az - 0.05 if sx < 0 else rope_z - 0.095        # line side: see wheel_unit
        P.append(bar(f"guard_{tag}{k}", (gx, ry, az), (gx, y + side * 0.075, tip), 0.05, 0.016, "galv"))
    return P


# ------------------------------------------------------------------------------------------------ all models
def tower_lod(name, level):
    """A tower with fewer sides and without the small parts (TOWER_LOD1_DROP, TOWER_LOD2_DROP)."""
    rope_z, hold = ALL_TOWERS[name], name in HOLD_TOWERS
    drop = TOWER_LOD1_DROP if level == 1 else TOWER_LOD2_DROP
    keep = []
    for o, k in tower_parts(rope_z, hold):
        if o.name.startswith(drop):
            bpy.data.objects.remove(o, do_unlink=True)
        else:
            keep.append((o, k))
    return keep


def build(name, grades=None, level=0):
    """(parts, info) of one model by its asset name. `grades` (back, front) turns the rockers of a tower to its two spans.
    `level` 1 or 2 = the lower levels of the hanger, the stick and the towers."""
    global _level
    if level:
        _level = level
        try:
            P = hanger_lod(level) if name == "SkiTBarHangerA" else stick_lod(level) if name == "SkiTBarStickA" else tower_lod(name, level)
        finally:
            _level = 0
        return P, {}
    info = {}
    if name == "SkiTBarHangerA":
        P = hanger_parts()
    elif name == "SkiTBarStickA":
        P = stick_parts()
    elif name in ALL_TOWERS:
        P = tower_parts(ALL_TOWERS[name], name in HOLD_TOWERS)
    elif name == "SkiTBarBaseA":
        P, info = base_parts()
    elif name == "SkiTBarTopA":
        P, info = top_parts()
    else:
        raise KeyError(name)
    if name not in ("SkiTBarHangerA", "SkiTBarStickA"):
        bpy.context.view_layer.update()
        S.cull_hidden_bosses(P, name)
    if grades is not None:
        tilt_train(P, ALL_TOWERS[name], *grades)
    return P, info


def check_wheels(name, parts, rope_z, over, seat):
    """The rope axis lies `seat` above (or below) every wheel axle."""
    bpy.context.view_layer.update()
    for o, _k in parts:
        if o.name.startswith("sheave_"):
            P = [o.matrix_world @ v.co for v in o.data.vertices]
            zc = (min(p.z for p in P) + max(p.z for p in P)) / 2
            gap = rope_z - zc if over else zc - rope_z
            if abs(gap - seat) > 0.002:
                raise RuntimeError(f"{name} {o.name}: rope {gap:.3f} from the axle, want {seat}")


def surface_points(o, step=0.10):
    """Points on the triangles of an object, `step` apart, in world space."""
    me = o.data
    me.calc_loop_triangles()
    m = o.matrix_world
    out = []
    for t in me.loop_triangles:
        a, b, c = (m @ me.vertices[i].co for i in t.vertices)
        n = max(1, math.ceil(max((b - a).length, (c - a).length, (c - b).length) / step))
        for i in range(n + 1):
            for j in range(n + 1 - i):
                out.append(a + (b - a) * (i / n) + (c - a) * (j / n))
    return out


#: parts that hold the rope or the wheel. The hanger passes them closely by design: sweep measures them
AT_ROPE = ("outarm", "riser_", "rocker_", "sheave_", "liner_", "axle_", "pivot_", "guard_", "drop_", "wheelrope", "bull", "spoke_",
           "wand")


def check_air(name, parts, x_line):
    """Free air around the path of the bars at a station: AIR around box, stick and crossbar, with the swing to the outside.
    The path = both lanes from x_line to 0 and the half circle behind the wheel. Returns the smallest air and its part."""
    worst = (9.0, "")
    for o, _k in parts:
        if o.name.startswith(AT_ROPE):
            continue
        for p in surface_points(o):
            depth = STATION_ROPE_Z - p.z
            if depth < 0.60 or p.z < 0.30 or p.x < x_line:
                continue
            off = (math.hypot(p.x, p.y) if p.x > 0.0 else abs(p.y)) - BULL_R
            half = BAR_W / 2 if depth > 2.0 else BOX_R + 0.02
            swing = SWING_OUT * min(1.0, depth / REACH_EMPTY) if off > 0.0 else 0.0
            air = abs(off) - half - swing
            if air < worst[0]:
                worst = (air, o.name)
    if worst[0] < AIR - 1e-3:
        raise RuntimeError(f"{name}: {worst[1]} leaves {worst[0]:.2f} m of air around the bars, want {AIR}")
    return worst


#: station: (x of the anchor of the line, y of the up lane, yaw of the up lane, sign of the line rope toward -X)
STATIONS = {"SkiTBarBaseA": (BASE_ANCHORS["up"][0], HALF_GAUGE, math.pi, 1.0),
            "SkiTBarTopA": (TOP_ANCHORS["up"][0], -HALF_GAUGE, 0.0, -1.0)}
SWEEP_GRADES = tuple(g / 100 for g in range(-10, 61, 5))
SWEEP_SWINGS = (0.0, 4.0, -4.0, 8.0, -8.0)            # degrees sideways, + = toward the tower
SWEEP_LIMIT = 0.45                                    # the check fails under SWEEP_GAP up to this grade
SWEEP_GAP = 0.03
BEND_DEG = 8.0                                        # the largest bend of the rope at a tower
SWEEP_FAR = 0.15                                      # larger distances are not measured
#: loaded bar up, empty bar up, empty bar down
SWEEP_CASES = (("loaded up", RAKE_DEG, True), ("empty up", 0.0, True), ("empty down", 0.0, False))


def _thin(points, cell=0.012):
    seen = {}
    for p in points:
        seen.setdefault(tuple(round(c / cell) for c in p), p)
    return np.array([tuple(p) for p in seen.values()])


def carrier_points():
    """(root of the neck, hanger, stick): points on the surfaces, origin on the rope. The jaw is left out: it holds the rope and
    rolls over the wheels in a band of CLAMP_R, as on our chairs. The root is the level start of the neck beside the wheels."""
    H, St = hanger_parts(), stick_parts()
    bpy.context.view_layer.update()
    hang = [p for o, _k in H for p in surface_points(o, 0.05)]
    root = [p for p in hang if abs(p.z) <= 0.065 and abs(p.y) > 0.10]
    hang = [p for p in hang if abs(p.z) > 0.065]
    stick = [p for o, _k in St for p in surface_points(o, 0.12)]
    for o, _k in H + St:
        bpy.data.objects.remove(o, do_unlink=True)
    return _thin(root), _thin(hang), _thin(stick, 0.03)


def solids(parts):
    """[(name, BVH, lowest corner, highest corner)] of the parts as they stand."""
    out = []
    for o, _k in parts:
        if not o.name.startswith("wheelrope"):
            V = [o.matrix_world @ v.co for v in o.data.vertices]
            A = np.array([tuple(p) for p in V])
            out.append((o.name, BVHTree.FromPolygons(V, [tuple(p.vertices) for p in o.data.polygons]), A.min(0), A.max(0)))
    return out


def smallest_gap(P, things, best):
    """The smallest distance from the points P (n x 3) to the solids if it is under best[0]: (distance, part name)."""
    for nm, tree, lo, hi in things:
        near = P[np.all((P > lo - best[0]) & (P < hi + best[0]), axis=1)]
        for p in near:
            hit = tree.find_nearest(Vector(p), best[0])
            if hit[0] is not None and hit[3] < best[0]:
                best = (hit[3], nm)
    return best


def spans(name, g, bend=0.0):
    """(back, front) grades of a tower: the steeper span has the grade g. A support tower bends the rope down, a hold-down up."""
    other = math.tan(math.atan(g) - math.radians(bend))
    return (g, other) if name in TOWERS else (other, g)


def sweep(name, parts, follow=True, grades=SWEEP_GRADES, root_only=False, bend=0.0):
    """{case: {grade: (smallest gap, part)}} of a hanger with its stick that moves past a tower or a station on a rope of each
    grade. The hanger does not pitch with the rope. `follow` = the rockers of a tower turn with the rope. `bend` = degrees between
    the two spans of a tower."""
    root, hang, stick = carrier_points()
    tower = name in ALL_TOWERS
    rz = ALL_TOWERS[name] if tower else STATION_ROPE_Z
    fixed = solids([q for q in parts if not (tower and q[0].name.startswith(TRAIN))])
    train = [q for q in parts if tower and q[0].name.startswith(TRAIN)]
    rest = {o.name: o.matrix_world.copy() for o, _k in train}
    if tower:
        xs, up_y, up_yaw = np.arange(-1.30, 1.301, 0.04), -HALF_GAUGE, 0.0
    else:
        ax, up_y, up_yaw, sign = STATIONS[name]
        xs = np.arange(ax - 1.3, 0.001, 0.04)
    res = {c[0]: {} for c in SWEEP_CASES}
    for g in grades:
        for o, _k in train:
            o.matrix_world = rest[o.name]
        if follow and train:
            tilt_train(train, rz, *spans(name, g, bend))
        things = fixed + solids(train)
        for case, rake, up in SWEEP_CASES:
            reach = REACH_EMPTY if rake == 0.0 else min(REACH_MAX, max(REACH_EMPTY, pose_for(rz, g)[1]))
            pts = root if root_only else np.vstack((hang, stick + np.array((0, 0, -reach))))
            yaw = up_yaw if up else up_yaw + math.pi
            if tower:
                back, front = spans(name, g, bend)
                rise = [x * (back if x < 0.0 else front) for x in xs]
            else:
                rise = [sign * g * max(0.0, ax - x) for x in xs]
            poses = [(x, up_y if up else -up_y, rz + dz, yaw) for x, dz in zip(xs, rise)]
            if not tower and not up:
                poses += [(x, y, rz, a) for x, y, a in ring_path()]
            # the stop wand must meet a loaded bar: riders who did not let go push it
            solid = [t for t in things if not (rake and t[0] == "wand")]
            best = (SWEEP_FAR, "")
            for swing in SWEEP_SWINGS:
                R = Matrix.Rotation(math.radians(swing), 3, "X") @ Matrix.Rotation(math.radians(rake), 3, "Y")
                cloud = [pts @ np.array(Matrix.Rotation(a, 3, "Z") @ R).T + np.array((x, y, z)) for x, y, z, a in poses]
                best = smallest_gap(np.vstack(cloud), solid, best)
            res[case][g] = best
    for o, _k in train:
        o.matrix_world = rest[o.name]
    bpy.context.view_layer.update()
    return res


def print_sweep(res):
    """One line for each case. Returns the cases that go under SWEEP_GAP up to SWEEP_LIMIT."""
    bad = []
    for case, row in res.items():
        low = [g for g, (d, _p) in row.items() if d < SWEEP_GAP]
        d, g, part = min((d, g, p) for g, (d, p) in row.items() if g <= SWEEP_LIMIT + 1e-6)
        print(f"[tbar]   {case:10s} smallest gap to 45 %: {d:.3f} m at {100 * g:.0f} % ({part or 'over ' + str(SWEEP_FAR)}). "
              f"Under {SWEEP_GAP} m: {', '.join(f'{100 * v:.0f}' for v in low) or 'none'}. By grade: "
              + " ".join(f"{row[v][0]:.3f}" for v in row))
        bad += [(case, v) for v in low if v <= SWEEP_LIMIT + 1e-6]
    return bad


def check_sweep(name, parts):
    bad = print_sweep(sweep(name, parts))
    print("[tbar]   root of the neck beside the wheels:")
    bad += print_sweep(sweep(name, parts, grades=(-0.10, 0.0, 0.15, 0.30, 0.45), root_only=True))
    if name in ALL_TOWERS:
        print(f"[tbar]   rope bent by {BEND_DEG:.0f} degrees at the tower (grade of the steeper span):")
        for root in (False, True):
            bad += print_sweep(sweep(name, parts, grades=(0.0, 0.15, 0.30, 0.45), root_only=root, bend=BEND_DEG))
    if bad:
        raise RuntimeError(f"{name}: the hanger comes closer than {SWEEP_GAP} m: {bad}")
    if name not in ALL_TOWERS:
        return
    # the rockers must turn freely under the arm
    pairs = []
    for g, bend in [(g, b) for g in SWEEP_GRADES for b in (0.0, BEND_DEG)]:
        T, _i = build(name, spans(name, g, bend))
        a = solids([q for q in T if q[0].name.startswith(TRAIN)])
        b = solids([q for q in T if not q[0].name.startswith(TRAIN)])
        pairs += [(g, p[0], q[0]) for p in a for q in b if not q[0].startswith("pivot_") and p[1].overlap(q[1])]
        for o, _k in T:
            bpy.data.objects.remove(o, do_unlink=True)
    if [p for p in pairs if p[0] <= SWEEP_LIMIT + 1e-6]:
        raise RuntimeError(f"{name}: the rocker hits the tower: {pairs}")
    print(f"[tbar]   rockers free of the tower at every grade to 60 %: {not pairs} {pairs[:3] or ''}")


def ring_path(n=19):
    return [(BULL_R * math.cos(a), BULL_R * math.sin(a), a + math.pi / 2)
            for a in (math.pi * (i / (n - 1) - 0.5) for i in range(n))]


def report(only=()):
    """Build and check every model, or only the named ones. The sweep of all models takes about eight minutes."""
    rows = []
    print(f"[tbar] reach (bar up, longest): {check_slide()}")
    print("[tbar] rope height over the track, lowest..highest, by rake (rows) and grade (columns 0, 15, 30, 45 %)")
    T = reach_table()
    for r in sorted({k[0] for k in T}):
        print(f"[tbar]   {r} deg: " + ", ".join(f"{T[(r, g)][0]:.2f}..{T[(r, g)][1]:.2f}" for g in (0.0, 0.15, 0.30, 0.45)))
    for nm, h in TOWERS.items():
        print(f"[tbar]   {nm}: reach at 0, 15, 25, 30, 45 %: "
              + ", ".join("%.2f" % pose_for(h, g)[1] for g in (0.0, 0.15, 0.25, 0.30, 0.45)))
    for name, cap in CAPS.items():
        if only and name not in only:
            continue
        parts, _i = build(name)
        bpy.context.view_layer.update()
        n = tris(parts)
        co = [o.matrix_world @ v.co for o, _k in parts for v in o.data.vertices]
        lo = [min(p[i] for p in co) for i in range(3)]
        hi = [max(p[i] for p in co) for i in range(3)]
        rows.append((name, n, cap, lo, hi))
        print(f"[tbar] {name}: {n} tris (cap {cap}), x {lo[0]:.2f}..{hi[0]:.2f}, y {lo[1]:.2f}..{hi[1]:.2f}, "
              f"z {lo[2]:.2f}..{hi[2]:.2f}")
        if name in ALL_TOWERS:
            check_wheels(name, parts, ALL_TOWERS[name], name in TOWERS, SEAT)
        elif name in STATIONS:
            check_wheels(name, parts, STATION_ROPE_Z, name == "SkiTBarTopA", STATION_SEAT)
            print("[tbar]   air around the bars: %.2f m (%s)" % check_air(name, parts, STATIONS[name][0] + WHEEL_PITCH / 2 - 1.0))
        if name in ALL_TOWERS or name in STATIONS:
            check_sweep(name, parts)
        for o, _k in parts:
            bpy.data.objects.remove(o, do_unlink=True)
    bad = [r[0] for r in rows if r[1] > r[2] * CAP_SLACK]
    if bad:
        raise RuntimeError(f"over the cap: {bad}")
    print("[tbar] PASS")
    return rows


if __name__ == "__main__":
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    report(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else ())
