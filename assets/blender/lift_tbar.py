"""
lift_tbar.py - the T-bar surface lift: hanger, stick with crossbar, line tower in three heights, base station, top station.

    blender --background --factory-startup -t 4 --python-exit-code 1 --python assets/blender/lift_tbar.py

This file builds the meshes and checks them (triangle caps, rope contact, hanger clearance). It exports nothing. The preview
pictures come from lift_tbar_stage.py.

AXES (meters, Z up, z 0 = grade)
- Hanger and stick: origin on the rope axis. +X = travel. -Y = outboard (away from the other rope).
- Tower: origin on the post axis. +X = uphill. The up lane is y = -HALF_GAUGE, the down lane is y = +HALF_GAUGE.
- Both stations: origin under the center of the bull wheel. The line leaves toward -X at both stations, as in lift_terminal.py.
  Base: riders load on the +Y lane and travel to -X. Top: riders arrive on the -Y lane and travel to +X.
  The rope turns counterclockwise when seen from above. So "outboard" is on the right side of the travel on both lanes.
  One hanger mesh serves both lanes.

HOW THE BAR SLIDES
The stick moves along the hanger axis. Its reach s = distance from the rope to the crossbar, REACH_EMPTY to REACH_MAX. The upper
end of the stick is a thin cord. It hides in the neck tube and in the spring box while the bar is up. The hanger has its own
short cord under the box. It hides in the handle while the bar is up. The two cords overlap at every reach (check_slide).

COLOR. Structure = "paint" (dark steel, recolor slot 1). Fittings = "galv". Wheels = the wheel of all our lifts (cs2_sheaves).
Crash pad and stick handle = "pad" (orange, recolor slot 2). Huts = "hutclad" planks with dark steel trim and a galvanized roof.

LODS (not built yet). LOD1 at most half of LOD0: 8-segment wheels, no bolts, rungs, gratings or bosses. LOD2: no wheels, box
post, hut as three boxes. Hanger and stick: LOD1 with 4-segment tubes, LOD2 one box each.
"""

import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_kit as K          # noqa: E402
import cs2_liftdress as D    # noqa: E402
import cs2_sheaves as S      # noqa: E402

# ------------------------------------------------------------------------------------------------ the line
HALF_GAUGE = 1.50              # rope to lift centerline. Rope gauge 3.0 m
ROPE_R = 0.024                 # hauling rope radius, as on our chair stations
WHEEL_R, WHEEL_W = 0.20, 0.13  # the wheel of our fixed-grip towers
WHEEL_PITCH = 0.52
ROCKER_HALF = WHEEL_PITCH / 2 + WHEEL_R + 0.065   # the rocker carries a rope guard beyond each wheel
SEAT = 0.1915                  # rope axis above the wheel axle (rope rests on both flanks of the groove)

# ------------------------------------------------------------------------------------------------ hanger and stick
# Proportions from the photos: rope to resting bar 2.6 m, stick to crossbar 1.5 : 1, stick to box width 4 : 1
NECK_OUT = 0.21                # the neck bows this far outboard, around the tower wheels, and comes back under the rope
STEM_TOP = 0.65                # from here down the neck lies on the hanger axis and hides the cord of the stick
BOX_R, BOX_W = 0.175, 0.15
BOX_Z = -1.00                  # center of the spring box
BAR_W = 0.92
HANDLE_L = 1.44                # thick part of the stick above the crossbar
REACH_EMPTY = 2.60             # rope to crossbar with the bar up
CORD_END = REACH_EMPTY - 0.02  # lower end of the hanger's own cord
STICK_L = REACH_EMPTY - STEM_TOP - 0.01           # crossbar to the upper end of the cord of the stick
CORD_LAP = 0.06
REACH_MAX = CORD_END + STICK_L - CORD_LAP
RAKE_DEG = 20.0                # loaded: rope point ahead, bar behind. pose_for() changes it where the reach ends
RAKE_LIMITS = (15.0, 30.0)
BAR_OVER_SNOW = 0.80
YAW_MAX_DEG = 20.0             # every stick may turn around its own axis by this much, so that no two bars hang alike

# ------------------------------------------------------------------------------------------------ tower
#: rope height over the track at the tower. 4.4 works on every grade from 0 to 45 %, 4.8 up to 25 % (reach_table),
#: 4.1 is for crests and for the towers next to a station
TOWERS = {"SkiTBarTower41A": 4.10, "SkiTBarTower44A": 4.40, "SkiTBarTower48A": 4.80}
POST_R, POST_R_TOP = 0.185, 0.145
PIER_HALF, PIER_TOP, PIER_BOTTOM = 0.48, 0.16, -0.60
ARM_OVER_ROPE = 0.46           # crossarm center above the rope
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
        "SkiTBarTower48A": 1500, "SkiTBarBaseA": 4000, "SkiTBarTopA": 2000}
CAP_SLACK = 1.05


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
    return (K.add_cyl(name, r, (b - a).length, (a + b) / 2, rot, segs, caps, r2), key)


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
    return [cyl("clamp", (0, 0.040, 0), (0, -0.075, 0), 0.052, 8, "galv"),
            box("clampjaw", (-0.085, -0.032, -0.052), (0.085, 0.032, -0.012), "galv"),
            tube("neck", [(0, -0.05, 0.0), (0, -NECK_OUT - 0.02, -0.01), (0, -NECK_OUT, -0.43), (0, 0, -STEM_TOP + 0.03),
                          (0, 0, BOX_Z + BOX_R - 0.02)], 0.024, 6, "galv", bend=3, fillet=0.15),
            # the spring box: one light tone all over, so that it reads as a solid drum from far away
            cyl("drum", (0, -w, BOX_Z), (0, w, BOX_Z), BOX_R, 14, "alu"),
            cyl("drumcap", (0, -w, BOX_Z), (0, -w - 0.022, BOX_Z), 0.120, 8, "alu", "top"),
            cyl("drumcapin", (0, w, BOX_Z), (0, w + 0.022, BOX_Z), 0.120, 8, "alu", "top"),
            box("drumear", (-0.045, -0.045, BOX_Z + BOX_R - 0.04), (0.045, 0.045, BOX_Z + BOX_R + 0.05), "galv", drop=("-Z",)),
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


def check_slide():
    for s in (REACH_EMPTY, REACH_MAX):
        if CORD_END - (s - STICK_L) < CORD_LAP - 1e-6:
            raise RuntimeError(f"stick: the cords part at reach {s}")
    if REACH_EMPTY - HANDLE_L > -BOX_Z + BOX_R:
        raise RuntimeError("stick: the handle stops short of the spring box when the bar is up")
    if REACH_EMPTY - STICK_L < STEM_TOP:
        raise RuntimeError("stick: the cord sticks out over the neck when the bar is up")
    return (REACH_EMPTY, round(REACH_MAX, 2))


def rope_for(reach, rake_deg, grade):
    """Rope height over the track at which a loaded bar has this reach. `grade` = rise per meter along the line."""
    a = math.radians(rake_deg)
    return BAR_OVER_SNOW + reach * (math.cos(a) - grade * math.sin(a))


def pose_for(rope_over_ground, grade=0.0):
    """(rake in degrees, reach) of a loaded bar: RAKE_DEG where the stick allows it, else the nearest rake that fits."""
    def reach(rake):
        a = math.radians(rake)
        return (rope_over_ground - BAR_OVER_SNOW) / (math.cos(a) - grade * math.sin(a))
    rake = RAKE_DEG
    while reach(rake) > REACH_MAX and rake > 0.0:
        rake -= 0.25
    while reach(rake) < REACH_EMPTY and rake < 45.0:
        rake += 0.25
    return rake, reach(rake)


def reach_table(rakes=(15, 20, 25, 30), grades=(0.0, 0.15, 0.30, 0.45)):
    """{(rake, grade): (lowest rope, highest rope)} that the sliding stick can carry."""
    return {(r, g): (rope_for(REACH_EMPTY, r, g), rope_for(REACH_MAX, r, g)) for r in rakes for g in grades}


# ------------------------------------------------------------------------------------------------ wheel units
def wheel_unit(tag, cx, side, rope_z, over, arm_z):
    """Two wheels on a rocker, hung from a crossarm at height arm_z. side = +1 / -1 (lane y sign). `over` = the rope runs over
    the wheels (support). False = the wheels press on the rope from above (hold-down). Everything but the wheels and the short
    rope guards stays inboard, so the hanger passes outboard."""
    az = rope_z - SEAT if over else rope_z + SEAT
    y = side * HALF_GAUGE
    ry = side * RIG_Y
    P = []
    for k, dx in enumerate((-WHEEL_PITCH / 2, WHEEL_PITCH / 2)):
        P += S.wheel(f"sheave_{tag}_{k}", f"liner_{tag}_{k}", WHEEL_R, WHEEL_W, (cx + dx, y, az))
        P.append(cyl(f"axle_{tag}{k}", (cx + dx, ry, az), (cx + dx, y + side * (WHEEL_W / 2 + 0.028), az), 0.022, 6, "galv",
                     "both"))
    half = ROCKER_HALF
    P.append(box(f"rocker_{tag}", (cx - half, ry - 0.022, az - 0.055), (cx + half, ry + 0.022, az + 0.055), "galv"))
    # drop plate from the crossarm to the rocker pivot
    y0 = ry - side * 0.050
    P.append(bar(f"drop_{tag}", (cx, y0, arm_z), (cx, y0, az - 0.075), 0.050, 0.13, "paint"))
    P.append(cyl(f"pivot_{tag}", (cx, y0 - side * 0.05, az), (cx, ry + side * 0.05, az), 0.042, 8, "galv"))
    # rope guards: they catch a rope that jumps off to the outside. They end 0.09 m outboard of the rope
    for k, sx in enumerate((-1, 1)):
        gx = cx + sx * (half - 0.025)
        gz = az - 0.055 if over else az + 0.055
        tip = rope_z - 0.075 if over else rope_z + 0.075
        P.append(bar(f"guard_{tag}{k}", (gx, ry, gz), (gx, y + side * 0.075, tip), 0.05, 0.016, "galv"))
    return P


# ------------------------------------------------------------------------------------------------ tower
def tower_parts(rope_z):
    arm_z = rope_z + ARM_OVER_ROPE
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
    lift_z = arm_z + 0.78
    for s in (-1, 1):
        P += K.gusset(f"arm{s}", 0.36, -0.36, 0.03, (0, s * 0.135, arm_z - ARM_H / 2), (0, 0, s * math.pi / 2), "paint")
        P.append(box(f"armcap_{s}", (-ARM_D / 2 - 0.012, s * ARM_HALF, arm_z - ARM_H / 2 - 0.012),
                     (ARM_D / 2 + 0.012, s * (ARM_HALF + 0.016), arm_z + ARM_H / 2 + 0.012), "galv"))
        P += wheel_unit("n" if s < 0 else "p", 0.0, s, rope_z, True, arm_z - ARM_H / 2)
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
        P += wheel_unit("n" if s < 0 else "p", ox, s, z, False, arm_z - 0.10)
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
    H.append(box("cabinetduct", (c0 + 0.20, w - 0.12, 0.05), (c0 + 0.30, w, 0.85), "galv", ("-Z", "+Z", "+Y")))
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
    P.append(box("outarm", (ox - 0.075, -RIG_Y + 0.03, arm_z - 0.09), (ox + 0.075, RIG_Y - 0.03, arm_z + 0.09), "paint"))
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
    az = rope_z - SEAT
    y, ry = side * HALF_GAUGE, side * RIG_Y
    P = []
    for k, dx in enumerate((-WHEEL_PITCH / 2, WHEEL_PITCH / 2)):
        P += S.wheel(f"sheave_{tag}_{k}", f"liner_{tag}_{k}", WHEEL_R, WHEEL_W, (cx + dx, y, az))
        P.append(cyl(f"axle_{tag}{k}", (cx + dx, ry, az), (cx + dx, y + side * (WHEEL_W / 2 + 0.028), az), 0.022, 6, "galv"))
    half = ROCKER_HALF
    P.append(box(f"rocker_{tag}", (cx - half, ry - 0.022, az - 0.055), (cx + half, ry + 0.022, az + 0.055), "galv"))
    P.append(box(f"riser_{tag}", (cx - 0.075, ry - side * 0.03, arm_z - 0.09), (cx + 0.075, ry - side * 0.13, az + 0.07), "paint"))
    P.append(cyl(f"pivot_{tag}", (cx, ry - side * 0.15, az), (cx, ry + side * 0.05, az), 0.042, 8, "galv"))
    for k, sx in enumerate((-1, 1)):
        gx = cx + sx * (half - 0.025)
        P.append(bar(f"guard_{tag}{k}", (gx, ry, az - 0.055), (gx, y + side * 0.075, rope_z - 0.075), 0.05, 0.016, "galv"))
    return P


# ------------------------------------------------------------------------------------------------ all models
def build(name):
    """(parts, info) of one model by its asset name."""
    info = {}
    if name == "SkiTBarHangerA":
        P = hanger_parts()
    elif name == "SkiTBarStickA":
        P = stick_parts()
    elif name in TOWERS:
        P = tower_parts(TOWERS[name])
    elif name == "SkiTBarBaseA":
        P, info = base_parts()
    elif name == "SkiTBarTopA":
        P, info = top_parts()
    else:
        raise KeyError(name)
    if name not in ("SkiTBarHangerA", "SkiTBarStickA"):
        bpy.context.view_layer.update()
        S.cull_hidden_bosses(P, name)
    return P, info


def check_wheels(name, parts, rope_z, over):
    """The rope axis lies SEAT above (or below) every wheel axle."""
    bpy.context.view_layer.update()
    for o, _k in parts:
        if o.name.startswith("sheave_"):
            P = [o.matrix_world @ v.co for v in o.data.vertices]
            zc = (min(p.z for p in P) + max(p.z for p in P)) / 2
            gap = rope_z - zc if over else zc - rope_z
            if abs(gap - SEAT) > 0.002:
                raise RuntimeError(f"{name} {o.name}: rope {gap:.3f} from the axle, want {SEAT}")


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


#: parts that hold the rope or the wheel. The hanger passes them closely by design: check_passing measures them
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


def check_passing(name, parts, rope_z, path, rakes, want=0.03):
    """Smallest distance between a hanger with its stick and the model while it moves along `path` [(x, y, yaw)]. The clamp and
    the first centimeters of the neck are left out: they hold the rope. Returns {rake: (distance, part)}."""
    from mathutils.bvhtree import BVHTree
    trees = []
    for o, _k in parts:
        if o.name.startswith("wheelrope"):
            continue
        m = o.matrix_world
        trees.append((o.name, BVHTree.FromPolygons([m @ v.co for v in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons])))
    H, St = hanger_parts(), stick_parts()
    bpy.context.view_layer.update()
    hang = [p for o, _k in H if not o.name.startswith("clamp") for p in surface_points(o, 0.08) if p.length > 0.12]
    stick = [p for o, _k in St for p in surface_points(o, 0.08)]
    for o, _k in H + St:
        bpy.data.objects.remove(o, do_unlink=True)
    res = {}
    for rake in rakes:
        reach = REACH_EMPTY if rake == 0 else min(REACH_MAX, (rope_z - BAR_OVER_SNOW) / math.cos(math.radians(rake)))
        pts = hang + [p + Vector((0, 0, -reach)) for p in stick]
        best = (9.0, "")
        for x, y, yaw in path:
            m = Matrix.Translation((x, y, rope_z)) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Rotation(math.radians(rake), 4, "Y")
            W = [m @ p for p in pts]
            for nm, tree in trees:
                for p in W:
                    hit = tree.find_nearest(p, best[0])
                    if hit[0] is not None and hit[3] < best[0]:
                        best = (hit[3], nm)
        res[rake] = (round(best[0], 3), best[1])
        if best[0] < want:
            raise RuntimeError(f"{name}: a hanger at {rake} degrees comes within {best[0]:.3f} m of {best[1]}")
    return res


def lane_path(x0, x1, up_y, n=33):
    """Both lanes from x0 to x1. `up_y` = y of the lane that runs toward +X."""
    xs = [x0 + (x1 - x0) * i / (n - 1) for i in range(n)]
    return [(x, up_y, 0.0) for x in xs] + [(x, -up_y, math.pi) for x in xs]


def ring_path(n=19):
    return [(BULL_R * math.cos(a), BULL_R * math.sin(a), a + math.pi / 2)
            for a in (math.pi * (i / (n - 1) - 0.5) for i in range(n))]


def report():
    rows = []
    print(f"[tbar] reach (bar up, longest): {check_slide()}")
    print("[tbar] rope height over the track, lowest..highest, by rake (rows) and grade (columns 0, 15, 30, 45 %)")
    T = reach_table()
    for r in sorted({k[0] for k in T}):
        print(f"[tbar]   {r} deg: " + ", ".join(f"{T[(r, g)][0]:.2f}..{T[(r, g)][1]:.2f}" for g in (0.0, 0.15, 0.30, 0.45)))
    for nm, h in TOWERS.items():
        print(f"[tbar]   {nm}: (rake, reach) at 0, 15, 25, 30, 45 %: "
              + ", ".join("%.1f / %.2f" % pose_for(h, g) for g in (0.0, 0.15, 0.25, 0.30, 0.45)))
    for name, cap in CAPS.items():
        parts, _i = build(name)
        bpy.context.view_layer.update()
        n = tris(parts)
        co = [o.matrix_world @ v.co for o, _k in parts for v in o.data.vertices]
        lo = [min(p[i] for p in co) for i in range(3)]
        hi = [max(p[i] for p in co) for i in range(3)]
        rows.append((name, n, cap, lo, hi))
        print(f"[tbar] {name}: {n} tris (cap {cap}), x {lo[0]:.2f}..{hi[0]:.2f}, y {lo[1]:.2f}..{hi[1]:.2f}, "
              f"z {lo[2]:.2f}..{hi[2]:.2f}")
        if name in TOWERS:
            check_wheels(name, parts, TOWERS[name], True)
            print(f"[tbar]   hanger past the tower, by rake: "
                  f"{check_passing(name, parts, TOWERS[name], lane_path(-1.6, 1.6, -HALF_GAUGE), (0, 10, 20, 30))}")
        elif name in ("SkiTBarBaseA", "SkiTBarTopA"):
            base = name == "SkiTBarBaseA"
            z, out = STATION_ROPE_Z, BASE_OUT_X if base else TOP_OUT_X
            check_wheels(name, parts, z, not base)
            print("[tbar]   air around the bars: %.2f m (%s)" % check_air(name, parts, out - 1.0))
            obst = [q for q in parts if not q[0].name.startswith(("bull", "spoke_"))]
            # base: the +Y lane runs to -X. Top: the -Y lane runs to +X. Both are the same lane seen along the travel
            path = lane_path(out - 0.9, 0.0, -HALF_GAUGE)
            print(f"[tbar]   hanger through the station, by rake: {check_passing(name, obst, z, path + ring_path(), (0,))} "
                  f"{check_passing(name, obst, z, path, (20, 30))}")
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
    report()
