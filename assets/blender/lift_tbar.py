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
AXIS_Y = -0.17                 # the hanger axis hangs this far outboard of the rope, clear of the tower wheels
BOX_Z = -0.75                  # center of the spring box
BOX_R, BOX_W = 0.17, 0.12
CORD_END = 1.75                # lower end of the hanger's own cord
STICK_L = 1.80                 # crossbar center to the upper end of the cord
HANDLE_L = 0.88                # thick part above the crossbar
BAR_W = 1.10
REACH_EMPTY, REACH_MAX = 1.80, 3.40
RAKE_DEG = 20.0                # loaded: rope point ahead, bar behind
BAR_OVER_SNOW = 0.80

# ------------------------------------------------------------------------------------------------ tower
#: rope height at the tower. 3.20 leaves 3.0 m at mid-span on a 30 m span, 3.50 on a span of about 47 m, 2.90 is for crests
TOWERS = {"SkiTBarTower29A": 2.90, "SkiTBarTower32A": 3.20, "SkiTBarTower35A": 3.50}
POST_R = 0.16
PIER_R, PIER_TOP, PIER_BOTTOM = 0.42, 0.14, -0.60
ARM_OVER_ROPE = 0.46           # crossarm center above the rope
ARM_H, ARM_D = 0.20, 0.16
ARM_HALF = 1.62
RIG_Y = HALF_GAUGE - WHEEL_W / 2 - 0.055      # center of the inboard rocker beam
PLATE = (0.36, 0.20)           # number plate

# ------------------------------------------------------------------------------------------------ stations
BULL_R = HALF_GAUGE            # rope axis radius on the bull wheel
STATION_ROPE_Z = 3.00
BASE_OUT_X = -3.00             # center of the outrigger wheels, base
TOP_OUT_X = -2.02              # the same, top
BASE_ANCHORS = {"up": (BASE_OUT_X - WHEEL_PITCH / 2, HALF_GAUGE, STATION_ROPE_Z),
                "down": (BASE_OUT_X - WHEEL_PITCH / 2, -HALF_GAUGE, STATION_ROPE_Z)}
TOP_ANCHORS = {"up": (TOP_OUT_X - WHEEL_PITCH / 2, -HALF_GAUGE, STATION_ROPE_Z),
               "down": (TOP_OUT_X - WHEEL_PITCH / 2, HALF_GAUGE, STATION_ROPE_Z)}
LOAD_POINT = (-1.20, HALF_GAUGE, 0.0)         # riders stand here, facing -X
UNLOAD_POINT = (-4.50, -HALF_GAUGE, 0.0)      # riders let go here, before the wheel, and leave to -Y
POST_X = 0.80                  # base post
TOP_POST_X = -0.50             # top post
#: ring that a crossbar sweeps when it turns around the bull wheel with the bar up (radius, height). It must stay free
SWEEP_R = (BULL_R - AXIS_Y - BAR_W / 2 - 0.02, BULL_R - AXIS_Y + BAR_W / 2 + 0.02)
SWEEP_Z = (STATION_ROPE_Z - REACH_EMPTY - 0.06, STATION_ROPE_Z - REACH_EMPTY + 0.12)

CAPS = {"SkiTBarHangerA": 300, "SkiTBarStickA": 120, "SkiTBarTower29A": 1500, "SkiTBarTower32A": 1500,
        "SkiTBarTower35A": 1500, "SkiTBarBaseA": 4000, "SkiTBarTopA": 2000}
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
    y, r = AXIS_Y, 0.020
    P = [cyl("clamp", (0, 0.036, 0), (0, -0.085, 0), 0.050, 10, "galv"),
         cyl("clampnut", (0, -0.085, 0), (0, -0.115, 0), 0.026, 6, "wheelsteel", "top"),
         box("clampjaw", (-0.075, -0.030, -0.050), (0.075, 0.030, -0.012), "galv"),
         tube("neck", [(0, -0.06, 0.0), (0, y, 0.0), (0, y, BOX_Z + BOX_R - 0.02)], r, 6, "galv", bend=4, fillet=0.09)]
    # the spring box: a flat drum, its number plate looks outboard
    P += [cyl("drum", (0, y - BOX_W / 2, BOX_Z), (0, y + BOX_W / 2, BOX_Z), BOX_R, 14, "paint"),
          cyl("drumcap", (0, y - BOX_W / 2, BOX_Z), (0, y - BOX_W / 2 - 0.014, BOX_Z), 0.105, 10, "galv", "top"),
          cyl("drumcapin", (0, y + BOX_W / 2, BOX_Z), (0, y + BOX_W / 2 + 0.014, BOX_Z), 0.105, 10, "galv", "top"),
          box("drumear", (-0.032, y - 0.032, BOX_Z + BOX_R - 0.03), (0.032, y + 0.032, BOX_Z + BOX_R + 0.05), "galv",
              drop=("-Z",)),
          cyl("throat", (0, y, BOX_Z - BOX_R + 0.02), (0, y, BOX_Z - BOX_R - 0.045), 0.030, 8, "rubber", "top"),
          cyl("cord", (0, y, BOX_Z - BOX_R), (0, y, -CORD_END), 0.0065, 4, "rubber", "none")]
    return P


def stick_parts():
    """Origin = crossbar center on the hanger axis (y 0 here). The stage adds AXIS_Y and the reach."""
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
        rr = 0.021 if 0 < i < 2 * n else 0.017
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
            cyl("boss", (0, 0, -0.026), (0, 0, 0.085), 0.030, 6, "rubber"),
            cyl("handle", (0, 0, 0.08), (0, 0, HANDLE_L), 0.016, 6, "pad", "top"),
            cyl("stickcord", (0, 0, HANDLE_L), (0, 0, STICK_L), 0.0050, 3, "rubber", "none")]


def check_slide():
    out = []
    for s in (REACH_EMPTY, REACH_MAX):
        lap = CORD_END - (s - STICK_L)
        out.append((s, round(lap, 3)))
        if lap < 0.05:
            raise RuntimeError(f"stick: the cords part at reach {s}")
    box_bottom = -BOX_Z + BOX_R
    if REACH_EMPTY - HANDLE_L > box_bottom + 0.045:
        raise RuntimeError("stick: the handle stops short of the spring box when the bar is up")
    return out


def reach_for(rope_over_ground, slope=0.0):
    """Reach that puts the loaded crossbar BAR_OVER_SNOW over the snow. `slope` = rise per meter along the line."""
    a = math.radians(RAKE_DEG)
    return (rope_over_ground - BAR_OVER_SNOW) / (math.cos(a) - slope * math.sin(a))


# ------------------------------------------------------------------------------------------------ wheel units
def wheel_unit(tag, cx, side, rope_z, over, arm_z, x0=None):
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
    P = [cyl("pier", (0, 0, PIER_BOTTOM), (0, 0, PIER_TOP), PIER_R, 14, "concrete", "top"),
         cyl("flange", (0, 0, PIER_TOP), (0, 0, PIER_TOP + 0.03), 0.29, 14, "paint", "top"),
         cyl("mast", (0, 0, PIER_TOP), (0, 0, top), POST_R, 14, "paint", "none", r2=0.135),
         cyl("mastcap", (0, 0, top), (0, 0, top + 0.02), 0.150, 12, "galv", "both")]
    for k in range(6):
        a = math.pi * (k + 0.5) / 3
        c = (0.24 * math.cos(a), 0.24 * math.sin(a))
        P.append(cyl(f"bolt_{k}", (*c, PIER_TOP + 0.03), (*c, PIER_TOP + 0.075), 0.022, 5, "galv", "top"))
    P.append(box("crossarm", (-ARM_D / 2, -ARM_HALF, arm_z - ARM_H / 2), (ARM_D / 2, ARM_HALF, arm_z + ARM_H / 2), "paint"))
    for s in (-1, 1):
        P += K.gusset(f"arm{s}", 0.34, -0.34, 0.03, (0, s * 0.135, arm_z - ARM_H / 2), (0, 0, s * math.pi / 2), "paint")
        P.append(box(f"armcap_{s}", (-ARM_D / 2 - 0.012, s * ARM_HALF, arm_z - ARM_H / 2 - 0.012),
                     (ARM_D / 2 + 0.012, s * (ARM_HALF + 0.016), arm_z + ARM_H / 2 + 0.012), "galv"))
        P += wheel_unit("n" if s < 0 else "p", 0.0, s, rope_z, True, arm_z - ARM_H / 2)
        # lifting frame over each rope: post and short arm, for the hoist that lifts the rope off
        ly = s * (HALF_GAUGE - 0.10)
        P.append(box(f"liftpost_{s}", (-0.04, ly - 0.04, arm_z + ARM_H / 2), (0.04, ly + 0.04, arm_z + 0.62), "paint", ("-Z",)))
        P.append(box(f"liftbar_{s}", (-0.30, ly - 0.035, arm_z + 0.62), (0.30, ly + 0.035, arm_z + 0.69), "paint"))
        # work step beside the post, on the downhill side of the crossarm
        P.append(box(f"grate_{s}", (-ARM_D / 2 - 0.42, s * 0.42, arm_z - 0.05), (-ARM_D / 2, s * 1.20, arm_z - 0.015), "grate"))
        for j, yy in enumerate((0.50, 1.12)):
            P.append(bar(f"stepbrk_{s}{j}", (-ARM_D / 2 - 0.40, s * yy, arm_z - 0.065), (-ARM_D / 2, s * yy, arm_z - 0.075),
                         0.04, 0.03, "galv"))
    # ladder on the downhill side of the post: two rails and rungs up to the step
    lx = -(POST_R + 0.17)
    z0, z1 = 0.55, arm_z + 0.62
    for s in (-1, 1):
        P.append(cyl(f"ladder_rail_{s}", (lx, s * 0.19, z0), (lx, s * 0.19, z1), 0.021, 5, "galv", "both"))
        for j, z in enumerate((0.85, rope_z - 0.45)):
            P.append(bar(f"ladder_standoff_{s}{j}", (lx, s * 0.19, z), (-0.06, s * 0.10, z), 0.035, 0.03, "galv", False))
    n = int((z1 - 0.25 - z0 - 0.12) / 0.30)
    for k in range(n + 1):
        z = z0 + 0.12 + 0.30 * k
        P.append(cyl(f"ladder_rung_{k}", (lx, -0.19, z), (lx, 0.19, z), 0.014, 3, "galv", "none"))
    # number plate under the crossarm on the up lane side, read from both travel directions
    P.append(box("plate", (-0.012, -0.88, arm_z - ARM_H / 2 - 0.02 - PLATE[1]), (0.012, -0.88 + PLATE[0], arm_z - ARM_H / 2 - 0.02),
                 "plate"))
    for k, yy in enumerate((-0.82, -0.58)):
        P.append(box(f"platelug_{k}", (-0.016, yy - 0.02, arm_z - ARM_H / 2 - 0.05), (0.016, yy + 0.02, arm_z - ARM_H / 2), "galv",
                     ("+Z",)))
    # crash pad, open on the ladder side
    P += crashpad(0.20, 1.70)
    # safety line: conduit and a junction box on the post
    P.append(box("jbox", (-0.09, POST_R - 0.03, 1.95), (0.09, POST_R + 0.10, 2.22), "galv", ("-Y",)))
    P.append(cyl("conduit", (0, POST_R + 0.03, 2.22), (0, POST_R + 0.01, arm_z - ARM_H / 2), 0.016, 4, "galv", "none"))
    return P


def crashpad(z0, z1, r=0.34, t=0.07, segs=9, arc=270.0):
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    half = math.radians(arc) / 2
    ang = [-half + i * 2 * half / segs for i in range(segs + 1)]
    R = [[bm.verts.new((rr * math.cos(a), rr * math.sin(a), z)) for a in ang] for rr, z in
         ((r, z0), (r, z1), (r - t, z1), (r - t, z0))]
    for i in range(4):
        a, b = R[i], R[(i + 1) % 4]
        for k in range(segs):
            bm.faces.new((a[k], a[k + 1], b[k + 1], b[k]))
    bm.faces.new([q[0] for q in R])
    bm.faces.new([q[-1] for q in R])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    K._box_project_uv(bm)
    return [(K._new_obj("crashpad", bm), "pad")]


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
def hut(x0, x1, hy, z_front, z_back, win_front, door_side, front_sill=1.0, small=False):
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
    P += window("side", side, xm - ww, xm + ww, front_sill + fz, zt)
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


# ------------------------------------------------------------------------------------------------ base station
def base_parts():
    z = STATION_ROPE_Z
    P = bull_wheel() + station_rope(BASE_OUT_X)
    # drive head: post, cantilever beam under the wheel, gearbox and a vertical motor
    beam_z0, beam_z1 = 2.36, 2.66
    x = POST_X
    P += station_post(beam_z1, 0.38, x)
    P.append(box("headbeam", (-0.42, -0.15, beam_z0), (x - 0.19, 0.15, beam_z1), "paint", ("+X",)))
    P.append(box("headcap", (x - 0.23, -0.23, beam_z1), (x + 0.23, 0.23, beam_z1 + 0.025), "paint"))
    P.append(bar("headbrace", (x - 0.12, 0, 1.52), (0.36, 0, beam_z0 + 0.06), 0.14, 0.12, "paint", False))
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
    P.append(box("motorbox", (0.14, -0.10, beam_z0 - 0.86), (0.27, 0.10, beam_z0 - 0.64), "galv"))
    P.append(tube("motorcable", [(0.25, 0, beam_z0 - 0.80), (0.40, 0.10, beam_z0 - 1.12), (x - 0.15, 0.26, 1.25)], 0.018, 5, "rubber",
                  bend=4))
    # brake disc and caliper on the shaft, under the wheel
    P.append(cyl("brakedisc", (0, 0, z - 0.19), (0, 0, z - 0.165), 0.42, 18, "galv", "both"))
    P.append(box("brakecaliper", (0.30, -0.09, beam_z1 - 0.005), (0.50, 0.09, z - 0.10), "fire_red"))
    # control cabinet on the load side of the post, inside the ring that the bars sweep
    P.append(box("cabinet", (x - 0.24, 0.19, 0.85), (x + 0.20, 0.40, 1.60), "galv", ("-Y",)))
    P.append(box("cabinetdoor", (x - 0.21, 0.40, 0.88), (x + 0.17, 0.412, 1.57), "drive", ("-Y",)))
    P.append(cyl("cabinetlock", (x + 0.11, 0.41, 1.22), (x + 0.11, 0.435, 1.22), 0.022, 6, "wheelsteel", "top"))
    P.append(box("cabinetlabel", (x - 0.10, 0.41, 1.36), (x + 0.02, 0.416, 1.48), "safety_yellow", ("-Y",)))
    P.append(box("conduitdown", (x - 0.05, 0.24, 0.10), (x + 0.03, 0.32, 0.85), "galv", ("-Z", "+Z")))
    # frame toward the line: spine beam, outrigger post and crossarm
    ox = BASE_OUT_X
    arm_z = z + ARM_OVER_ROPE + 0.10
    P.append(box("outfoot", (ox - 0.42, -0.42, -0.60), (ox + 0.42, 0.42, 0.14), "concrete", ("-Z",)))
    P.append(cyl("outflange", (ox, 0, 0.14), (ox, 0, 0.17), 0.27, 12, "paint", "top"))
    for k in range(4):
        a = math.pi * (k + 0.5) / 2
        c = (ox + 0.215 * math.cos(a), 0.215 * math.sin(a))
        P.append(cyl(f"outbolt_{k}", (*c, 0.17), (*c, 0.22), 0.024, 5, "galv", "top"))
    P.append(cyl("outpost", (ox, 0, 0.14), (ox, 0, arm_z + 0.16), 0.13, 12, "paint", "none"))
    P.append(cyl("outpostcap", (ox, 0, arm_z + 0.16), (ox, 0, arm_z + 0.18), 0.15, 12, "galv"))
    P.append(box("spine", (ox + 0.10, -0.09, beam_z0 + 0.04), (-0.40, 0.09, beam_z1 - 0.04), "paint", ("+X", "-X")))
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
          D.board("load", (-2.55, 2.46, 1.95), (0.94, -0.34), 0.66, 0.385, mount="post", post_z0=0.0, fine=True)]
    P += D.estop_post("base", (-0.75, 2.42), 0.0)
    # timber fences: the queue side and the side where the empty bars come down
    for tag, y, xs in (("q", 2.42, (-0.10, 0.95, 2.00)), ("d", -2.42, (-1.90, -0.50, 0.90, 2.30))):
        for k, xx in enumerate(xs):
            P.append(cyl(f"fencepost_{tag}{k}", (xx, y, -0.40), (xx, y, 1.12), 0.055, 7, "timber", "top"))
        for j, zz in enumerate((0.55, 0.98)):
            P.append(bar(f"fencerail_{tag}{j}", (xs[0] - 0.15, y - 0.075 * (1 if y > 0 else -1), zz),
                         (xs[-1] + 0.15, y - 0.075 * (1 if y > 0 else -1), zz), 0.04, 0.12, "timber"))
    H, info = hut(2.45, 4.45, 1.10, 2.78, 2.44, 1.50, +1)
    P += H
    # sign over the window, cable from the cabinet to the hut
    fx = info["front_x"]
    P.append(box("board_ops", (fx - 0.045, -0.54, 2.36), (fx - 0.022, 0.54, 2.66), "galv", ()))
    P.append(quad("label_ops", [(fx - 0.049, 0.53, 2.37), (fx - 0.049, -0.53, 2.37), (fx - 0.049, -0.53, 2.65),
                                (fx - 0.049, 0.53, 2.65)], "label:ops"))
    P += D.extinguisher("hut", (info["door"][0] + 0.72, 1.10), (0, 1), 0.75)
    P += D.tools("hut", (info["door"][0] - 0.62, 1.42), (0, 1), info["floor"] - 0.17, gap=0.26)
    return P, info


# ------------------------------------------------------------------------------------------------ top station
def top_parts():
    z = STATION_ROPE_Z
    P = bull_wheel(segs=28, spokes=6) + station_rope(TOP_OUT_X, 14)
    beam_z0, beam_z1 = 2.32, 2.58
    x = TOP_POST_X
    P += station_post(beam_z0, 0.34, x)
    ox = TOP_OUT_X
    cx = 0.72                  # counterweight, behind the wheel shaft
    # fixed frame: one long beam on the post. The wheel sits on a carriage that a counterweight pulls to +X
    P.append(box("headbeam", (ox - 0.10, -0.13, beam_z0), (cx + 0.22, 0.13, beam_z1), "paint"))
    P.append(bar("headbrace", (x - 0.12, 0, 1.45), (x - 0.95, 0, beam_z0 + 0.04), 0.13, 0.11, "paint", False))
    P.append(box("carriage", (-0.42, -0.21, beam_z1 + 0.012), (0.42, 0.21, beam_z1 + 0.10), "galv"))
    for j, sy in enumerate((-1, 1)):
        P.append(box(f"shoe_{j}", (-0.36, sy * 0.13, beam_z1 - 0.10), (0.36, sy * 0.20, beam_z1 + 0.02), "galv", ("+Z",)))
    P.append(cyl("shaft", (0, 0, beam_z1 + 0.10), (0, 0, z - 0.13), 0.10, 10, "galv", "none"))
    # counterweight: it hangs from the end of the beam between two guides
    P.append(cyl("cwsheave", (cx - 0.07, 0.05, beam_z1 + 0.05), (cx - 0.07, -0.05, beam_z1 + 0.05), 0.12, 12, "wheelsteel"))
    P.append(cyl("cwropeh", (0.40, 0, beam_z1 + 0.09), (cx - 0.09, 0, beam_z1 + 0.17), 0.012, 4, "rope", "none"))
    P.append(cyl("cwropev", (cx + 0.05, 0, beam_z1 + 0.06), (cx + 0.05, 0, 1.42), 0.012, 4, "rope", "none"))
    P.append(box("cwslot", (cx + 0.02, -0.03, beam_z0 - 0.004), (cx + 0.08, 0.03, beam_z1 + 0.004), "rubber"))
    P.append(box("cweight", (cx - 0.17, -0.34, 0.62), (cx + 0.22, 0.34, 1.24), "concrete"))
    P.append(box("cwstrap", (cx - 0.02, -0.355, 0.605), (cx + 0.10, 0.355, 1.255), "galv"))
    P.append(box("cweye", (cx + 0.02, -0.04, 1.25), (cx + 0.08, 0.04, 1.44), "galv"))
    for s in (-1, 1):
        P.append(bar(f"cwguide_{s}", (cx + 0.04, s * 0.39, -0.30), (cx + 0.04, s * 0.39, beam_z0 + 0.05), 0.05, 0.05, "paint", True))
        P.append(bar(f"cwguidearm_{s}", (cx + 0.04, s * 0.41, beam_z0 + 0.08), (cx + 0.04, s * 0.12, beam_z0 + 0.08), 0.05, 0.06,
                     "paint", False))
    # outrigger crossarm on the end of the beam: it carries the wheels from below the rope
    arm_z = beam_z0 + 0.13
    P.append(box("outarm", (ox - 0.075, -RIG_Y + 0.03, arm_z - 0.09), (ox + 0.075, RIG_Y - 0.03, arm_z + 0.09), "paint"))
    for s in (-1, 1):
        P += top_wheels("n" if s < 0 else "p", ox, s, z, arm_z)
    # board for the arriving rider, who looks to +X
    yb = -0.72
    P.append(box("board_unload", (ox - 0.10, yb - 0.36, arm_z - 0.66), (ox - 0.08, yb + 0.36, arm_z - 0.09), "galv"))
    P.append(quad("label_unload", [(ox - 0.104, yb + 0.35, arm_z - 0.65), (ox - 0.104, yb - 0.35, arm_z - 0.65),
                                   (ox - 0.104, yb - 0.35, arm_z - 0.10), (ox - 0.104, yb + 0.35, arm_z - 0.10)], "label:unload"))
    # safety wand: a rider who stays on the bar pushes it and stops the lift
    P.append(cyl("wandpost", (ox + 0.55, -0.80, -0.40), (ox + 0.55, -0.80, 0.95), 0.045, 7, "galv", "top"))
    P.append(box("wandbox", (ox + 0.47, -0.88, 0.62), (ox + 0.63, -0.72, 0.80), "safety_yellow"))
    P.append(cyl("wand", (ox + 0.55, -0.88, 0.71), (ox + 0.55, -2.15, 0.71), 0.016, 5, "fire_red"))
    H, info = hut(2.36, 3.70, 0.82, 2.62, 2.40, 1.05, -1, small=True)
    P += H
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
    """The rope axis lies SEAT above (or below) every wheel axle, and nothing but wheels, axles and guards reaches outboard."""
    bpy.context.view_layer.update()
    for o, _k in parts:
        P = [o.matrix_world @ v.co for v in o.data.vertices]
        if o.name.startswith("sheave_"):
            zc = (min(p.z for p in P) + max(p.z for p in P)) / 2
            gap = rope_z - zc if over else zc - rope_z
            if abs(gap - SEAT) > 0.002:
                raise RuntimeError(f"{name} {o.name}: rope {gap:.3f} from the axle, want {SEAT}")
        # the room of a hanger that hangs plumb: neck and box at the lane, from the rope down
        lane = HALF_GAUGE
        for p in P:
            if abs(p.y) > lane - AXIS_Y - 0.05 and abs(p.y) < lane - AXIS_Y + 0.12 and rope_z - 1.9 < p.z < rope_z - 0.02 \
                    and -4.0 < p.x < 0.0 and not o.name.startswith(("label", "board_load")):
                raise RuntimeError(f"{name} {o.name}: in the way of the hanger at {tuple(round(c, 2) for c in p)}")


def check_sweep(name, parts):
    """No part stands in the ring that an empty crossbar sweeps around the bull wheel (the half x > 0) or on the lanes."""
    for o, _k in parts:
        P = [o.matrix_world @ v.co for v in o.data.vertices]
        if max(p.z for p in P) < SWEEP_Z[0] or min(p.z for p in P) > SWEEP_Z[1] or max(p.x for p in P) < 0.0:
            continue
        if o.name.startswith("motorcable"):
            continue
        # the footprint of the part, sampled over its bounding box edges
        x0, x1 = max(0.0, min(p.x for p in P)), max(p.x for p in P)
        y0, y1 = min(p.y for p in P), max(p.y for p in P)
        rr = [math.hypot(x0 + (x1 - x0) * i / 8, y0 + (y1 - y0) * j / 8) for i in range(9) for j in range(9)]
        if any(SWEEP_R[0] < r < SWEEP_R[1] for r in rr):
            raise RuntimeError(f"{name} {o.name}: stands in the ring of the crossbar, radius {min(rr):.2f}..{max(rr):.2f}")


def report():
    rows = []
    print("[tbar] cord overlap at (reach, m):", check_slide())
    for name, cap in CAPS.items():
        parts, _i = build(name)
        bpy.context.view_layer.update()
        n = tris(parts)
        co = [o.matrix_world @ v.co for o, _k in parts for v in o.data.vertices]
        lo = [min(p[i] for p in co) for i in range(3)]
        hi = [max(p[i] for p in co) for i in range(3)]
        if name in TOWERS:
            check_wheels(name, parts, TOWERS[name], True)
        elif name == "SkiTBarBaseA":
            check_wheels(name, parts, STATION_ROPE_Z, False)
            check_sweep(name, parts)
        elif name == "SkiTBarTopA":
            check_wheels(name, parts, STATION_ROPE_Z, True)
            check_sweep(name, parts)
        rows.append((name, n, cap, lo, hi))
        print(f"[tbar] {name}: {n} tris (cap {cap}), x {lo[0]:.2f}..{hi[0]:.2f}, y {lo[1]:.2f}..{hi[1]:.2f}, "
              f"z {lo[2]:.2f}..{hi[2]:.2f}")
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
