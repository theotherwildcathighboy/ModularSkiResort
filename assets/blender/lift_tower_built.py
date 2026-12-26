"""
The built look of the chair towers (lift_tower.py --look built, FG and DQ members).

The shape that the game relies on stays: mast, axle, lanes, bounds, foundation size, crash pad, number plates, bones. The
look changes these things:
- The foundation has a chamfered top edge and a square steel base plate with twelve anchor nuts. Both show outside the
  crash pad. The old round plate sat under the pad and nobody saw it.
- A mast joint is a bolted flange, not a plain ring.
- The signal conduit starts in a hand box over the crash pad and has clamps on the mast.
- The crossarm has end plates and a pair of ribs over each hanger.
- Hangers, beams and rockers of the sheave trains are galvanized steel, as on the fixed-grip stations. The mast, the
  crossarm and the lifting frame keep the paint, so a player's color still covers the tower.
- The pins between beam and wheel rocker hang in straps. On the old towers they float in the gap.

A detachable tower has another head (an outside model or its rebuild): it takes the foundation, base plate, joints, hand box and
galvanized trains, and its head keeps its shape.

All parts keep the known name prefixes, so the LOD tables and the skin table need no new rows.
"""
import math

import bmesh

import cs2_kit as K

PLATE_HALF = 0.70           # base plate half side; the foundation's is 0.90, the pad's radius 0.56
PLATE_CLIP = 0.16           # its cut corners
NUT_LINE = 0.625            # anchor nuts from the axis; clear of the pad's shell
NUT_R, NUT_H = 0.034, 0.040
CHAMFER = 0.05              # foundation top edge
JOINT_W, JOINT_T = 0.075, 0.09
JOINT_BOLTS = 8
CLAMP_STEP = 1.9            # conduit clamps along the mast
TRAIN = ("hanger_", "yoke_", "rocker_main_", "rocker_sub_", "rocker_link_", "sheave_arm_")


def _prism_uv(o, axis):
    o["dp_axis"] = axis
    return o


def _remove(parts, test):
    import bpy
    gone = [p for p in parts if test(p[0].name)]
    for p in gone:
        parts.remove(p)
        bpy.data.objects.remove(p[0], do_unlink=True)
    return gone


def _foundation(parts):
    pad = next(o for o, _k in parts if o.name == "pad")
    me = pad.data
    bm = bmesh.new()
    bm.from_mesh(me)
    top = max(v.co.z for v in bm.verts)
    edges = [e for e in bm.edges if all(abs(v.co.z - top) < 1e-5 for v in e.verts) and len(e.link_faces) == 2]
    bmesh.ops.bevel(bm, geom=edges, offset=CHAMFER, segments=1, affect="EDGES", profile=0.5)
    K._box_project_uv(bm)
    bm.to_mesh(me)
    bm.free()
    me.update()


def _base_plate(T, parts, spec):
    _remove(parts, lambda n: n.startswith(("flange_mastbase", "bolt_mastbase_")))
    h, c = PLATE_HALF, PLATE_CLIP
    zc, t = (T.FG_FLANGE_Z, T.FG_FLANGE_T) if spec.family == "FG" else (T.DQ_FLANGE_Z, T.DQ_FLANGE_T)
    z0, z1 = zc - t / 2.0, zc + t / 2.0
    ring = [(h, -h + c), (h, h - c), (h - c, h), (-h + c, h), (-h, h - c), (-h, -h + c), (-h + c, -h), (h - c, -h)]
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    lo = [bm.verts.new((x, y, z0)) for x, y in ring]
    hi = [bm.verts.new((x, y, z1)) for x, y in ring]
    bm.faces.new(hi)
    for i in range(8):
        j = (i + 1) % 8
        bm.faces.new((lo[i], lo[j], hi[j], hi[i]))
    K._box_project_uv(bm)
    plate = K._new_obj("flange_mastbase", bm, (0, 0, 0), (0, 0, 0), "geo")
    parts.append((_prism_uv(plate, (0.0, 0.0, 1.0)), "paint"))
    k = 0
    for ax, ay, tx, ty in ((1, 0, 0, 1), (0, 1, 1, 0), (-1, 0, 0, 1), (0, -1, 1, 0)):
        for t in (-0.36, 0.0, 0.36):
            x, y = ax * NUT_LINE + tx * t, ay * NUT_LINE + ty * t
            parts.append((K.add_cyl(f"bolt_mastbase_{k}", NUT_R, NUT_H, (x, y, z1 + NUT_H / 2.0),
                                    (0.0, 0.0, 0.3 + 0.7 * k), 6, "top"), "galv"))
            k += 1


def _joints(T, parts, spec, info):
    _remove(parts, lambda n: n.startswith("stiff_mastjoint_"))
    for j, z in enumerate(info["joints"], start=1):
        parts += [(o, "paint") for o, _q in K.stiffener_ring(f"mastjoint_{j}", spec.mast_r, w=JOINT_W, t=JOINT_T,
                                                             loc=(0.0, 0.0, z), segs=info.get("ring_segs", 16))]
        r = spec.mast_r + JOINT_W * 0.58
        for k in range(JOINT_BOLTS):
            a = 2.0 * math.pi * (k + 0.5) / JOINT_BOLTS
            parts.append((K.add_cyl(f"bolt_mastjoint_{j}_{k}", 0.021, JOINT_T + 0.07,
                                    (r * math.cos(a), r * math.sin(a), z), (0.0, 0.0, a), 4, "both"), "galv"))


def _conduit(T, parts, spec, info):
    ci = info["conduit"]
    rho, y_back = ci["rho"], ci["y_back"]
    z0 = ci["z_foot"] + 0.13
    y1 = rho + 0.055
    w, h = 0.24, 0.34
    box = K.add_box("jbox_1", (w, y1 - y_back, h), (0.0, (y1 + y_back) / 2.0, z0 + h / 2.0), drop=("-Y",))
    parts.append((box, "galv"))
    z, top, k = z0 + h + 1.2, ci["z_box"][0] - 0.4, 0
    while z < top:
        if all(abs(z - zj) > 0.25 for zj in info["joints"]):
            y0 = T._mast_surface_y(spec.mast_r, 16, 0.06) - 0.005
            y2 = rho + 0.031
            o = K.add_box(f"conduit_clamp_{k}", (0.12, y2 - y0, 0.05), (0.0, (y0 + y2) / 2.0, z), drop=("-Y",))
            parts.append((_prism_uv(o, (0.0, 0.0, 1.0)), "galv"))
            k += 1
        z += CLAMP_STEP


def _crossarm(T, parts, spec):
    half, d, t, z = T.FG_ARM_SPAN / 2.0, T.FG_ARM_D, T.FG_ARM_T, spec.tube_top
    for tag, s in (("n", -1.0), ("p", 1.0)):
        o = K.add_box(f"stiff_armend_{tag}", (d + 0.05, 0.024, t + 0.05), (0.0, s * (half + 0.007), z))
        parts.append((_prism_uv(o, (0.0, 1.0, 0.0)), "paint"))
        hang = next(o for o, _k in parts if o.name == f"hanger_{tag}")
        yh = hang.location.y
        for ft, fx in (("f", 1.0), ("b", -1.0)):
            for i, dy in enumerate((-0.09, 0.09)):
                if abs(yh + dy) > half - 0.03:          # the hanger sits at the arm's end: the end plate stands there
                    continue
                o = K.add_box(f"stiff_armrib_{tag}{ft}{i}", (0.045, 0.018, t - 0.05),
                              (fx * (d / 2.0 + 0.0175), yh + dy, z), drop=("-X" if fx > 0 else "+X",))
                parts.append((_prism_uv(o, (0.0, 0.0, 1.0)), "paint"))


def _pin_lugs(parts):
    """The stiff trains of the older towers show loose pins between beam and rocker: a lug closes each gap."""
    def box(o):
        p = [o.matrix_world @ v.co for v in o.data.vertices]
        return [(min(v[i] for v in p), max(v[i] for v in p)) for i in range(3)]
    import bpy
    bpy.context.view_layer.update()
    by = {o.name: box(o) for o, _k in parts if o.name.startswith(("pivot_", "rocker_"))}
    for name, pin in by.items():
        if not name.startswith("pivot_"):
            continue
        tag = name.split("_")[1]
        x, y = sum(pin[0]) / 2.0, sum(pin[1]) / 2.0
        main, sub = by.get(f"rocker_main_{tag}"), by.get(name.replace("pivot_", "rocker_sub_", 1))
        if not main or not sub or main[2][0] <= sub[2][1]:
            continue
        z0, z1 = sub[2][1] - 0.02, main[2][0] + 0.02
        o = K.add_box(name.replace("pivot_", "yoke_pin_", 1), (0.12, (pin[1][1] - pin[1][0]) * 0.55, z1 - z0),
                      (x, y, (z0 + z1) / 2.0), drop=("+Z", "-Z"))
        parts.append((_prism_uv(o, (0.0, 0.0, 1.0)), "galv"))


def rebuild(T, parts, spec, info):
    """Turn the parts of lift_tower.fg_parts or dq_parts into the built look. `T` is the lift_tower module that runs."""
    _foundation(parts)
    if "mastbase" in " ".join(o.name for o, _k in parts):
        _base_plate(T, parts, spec)
    _joints(T, parts, spec, info)
    if "conduit" in info:
        _conduit(T, parts, spec, info)
    if spec.family == "FG":
        _crossarm(T, parts, spec)
        if not T.SKINNED:
            _pin_lugs(parts)
    parts[:] = [(o, "galv" if o.name.startswith(TRAIN) else k) for o, k in parts]
    return parts
