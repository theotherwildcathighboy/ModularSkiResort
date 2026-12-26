"""
The built look of the fixed-grip triple's body (lift_chair.py --style tr --split --envelope --look built).

The hanger line, the pin, the height, the backrest's top rail, the number plate and its place stay as they are, so the
numbers that the mod draws there still fit. The look changes these things:
- The seat plank becomes a frame of square steel tube: two rails and two cross bars. Air shows between the cushions.
- Back bars and armrests are square tube too, and the top rail has six sides. That pays for the frame: the carrier stays
  under its triangle cap.
- The backrest and its pads end over the seat, so a gap shows between back and seat.
- The hanger and its clamp are galvanized. The seat frame keeps the paint, so a player's color still shows.

--look bail is the second variant. The chair hangs from a closed loop: one bent tube runs from the seat frame up beside the
outer riders, over the heads and down again. The hanger ends in a clamp block in the middle of the loop, and the number plate
sits on the front of this block. The loop's legs carry the backrest, so the back bars and the armrest posts go away. The pin,
the height, the bench width, the seat and the cushions stay as they are in the first variant.
"""
import bpy

RAIL = 0.060                # rail section = the old plank's thickness: the lowest point stays on the height contract
CROSS = 0.040
ARM = 0.036
GAP = 0.085                 # seat top to the backrest's lower edge (the plank look: 0.02)
GALV = ("tube_stem", "knuckle")
TALLY = {"seat": 40, "cushion_0": 28, "cushion_1": 28, "cushion_2": 28, "backrail": 24, "backbar_o0": 8, "backbar_o1": 8,
         "armrest_0": 10, "armrest_1": 10}

# The bail variant (build frame: x travel, y lateral, z up, rope at z 0)
BAIL_R = 0.028
BAIL_BEND = 0.24            # the loop's corners
BAIL_Y = 0.872              # the tube's outer side = the bench's side, so the chair is not wider
BAIL_X = (-0.42, -0.30)     # the leg's foot (in the rear seat rail) and the top bar
BAIL_Z = -1.12              # the top bar: 1.05 over the cushions, a seated head reaches 0.90
BAIL_V = -0.70              # the hanger's upper bend
BAIL_U = -0.94              # the hanger's lower bend
CLAMP = (0.12, 0.26, 0.17)
BAIL_TALLY = {"tube_stem": 112, "backrail": 10, "backbar_o0": 6, "backbar_o1": 6}     # these pay for the loop
BAIL_DROP = ("armpost_",)
BAIL_PROXY = (("tube_bail", 18),)


def tally(rows, bail=False):
    """The parts' triangle counts of the classic body -> those of this look."""
    out = tuple((n, TALLY.get(n, t)) for n, t in rows)
    if bail:
        out = tuple((n, BAIL_TALLY.get(n, t)) for n, t in out if not n.startswith(BAIL_DROP)) + (("tube_bail", 84),)
    return out


def bail_stem(top_z, v_z, oz, lat):
    """The hanger's points: down from the grip to V, across to U over the middle of the loop, down into the clamp block."""
    x = BAIL_X[1]
    return [(0.0, lat, top_z), (0.0, lat, v_z), (x, 0.0, oz + BAIL_U), (x, 0.0, oz + BAIL_Z - 0.02)]


def _leg_x(z, seat_z):
    """x of the loop's leg line at height z."""
    return BAIL_X[0] + (BAIL_X[1] - BAIL_X[0]) * (z - seat_z) / (BAIL_Z - seat_z)


def bail_proxy(C, oz):
    """The loop in LOD2: three straight tubes with three sides."""
    seat_z = -C.tr_params().hanger_len
    a, b = (BAIL_X[0], oz + seat_z), (BAIL_X[1], oz + BAIL_Z)
    bars = [C.add_link("bail_a", (a[0], -BAIL_Y, a[1]), (b[0], -BAIL_Y, b[1]), 0.034, segments=3, extend=0.0, caps="none"),
            C.add_link("bail_b", (b[0], -BAIL_Y, b[1]), (b[0], BAIL_Y, b[1]), 0.034, segments=3, extend=0.0, caps="none"),
            C.add_link("bail_c", (b[0], BAIL_Y, b[1]), (a[0], BAIL_Y, a[1]), 0.034, segments=3, extend=0.0, caps="none")]
    return [(_join(bars, "tube_bail", C.CS), lambda n: ("tube_bail",))]


def _bail_part(C, p, n, seat_z, back_top, pan_bot):
    """The part `n` in the bail variant, or None when it is the same as in the first variant."""
    s = -1.0 if n.endswith("0") else 1.0
    if n == "backrail":
        x = _leg_x(back_top, seat_z)
        return C.add_link(n, (x, -BAIL_Y, back_top), (x, BAIL_Y, back_top), p.rail_radius, segments=5, extend=0.0,
                          caps="none")
    if n.startswith("backbar_o"):                       # a short arm from the leg to the backrest's lower end
        z = pan_bot + 0.05
        y0 = p.width * 0.45 - 0.02
        x = _leg_x(z, seat_z) - 0.02
        return C.add_link(n, (x, s * y0, z), (x, s * BAIL_Y, z), 0.022, segments=3, extend=0.0, caps="none")
    if n.startswith("armrest_"):
        z = seat_z + 0.28
        x0, x1 = _leg_x(z, seat_z), -0.02
        return C.cs2_kit.add_box(n, (x1 - x0, ARM, ARM), ((x0 + x1) / 2.0, s * (BAIL_Y - 0.004), z), drop=("-X",))
    if n == "clampblock":
        o = C.cs2_kit.add_box(n, CLAMP, (BAIL_X[1], 0.0, BAIL_Z))
        o["relief"] = "map:bolts"
        return o
    front = BAIL_X[1] + CLAMP[0] / 2.0
    if n == "plate_rim":
        return C.cs2_kit.add_box(n, (0.012, p.plate_w, p.plate_h), (front + 0.006, 0.0, BAIL_Z), drop=("+X", "-X"))
    if n == "plate_face":
        return C.add_plate_face(n, front + 0.012, 0.0, BAIL_Z, p.plate_w, p.plate_h, -1)
    return None


def _join(objs, name, CS):
    for o in objs:
        CS.bake_transform(o)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = o.data.name = name
    o["relief"] = "geo"
    return o


def _seat(C, CS, p, seat_z):
    box = C.cs2_kit.add_box
    half = p.width / 2.0
    rear, front = -0.45 + RAIL / 2.0, -0.45 + p.seat_depth - RAIL / 2.0
    bars = [box(f"seat_r{i}", (RAIL, p.width, RAIL), (x, 0.0, seat_z)) for i, x in enumerate((rear, front))]
    for i, s in enumerate((-1.0, 1.0)):
        bars.append(box(f"seat_c{i}", (front - rear, CROSS, CROSS), ((rear + front) / 2.0, s * (half - 0.06), seat_z),
                        drop=("+X", "-X")))
    return _join(bars, "seat", CS)


def rebuild(C, CS, parts, bail=False):
    """Replace the seat, the cushions, the backrest and the pads in the list that lift_chair._tr_split_rebuild made (build
    frame, rope at z 0). `C` is the lift_chair module that runs, `CS` its split helpers."""
    p = C.tr_params()
    seat_z = -p.hanger_len
    seat_top = seat_z + p.seat_thick / 2.0
    back_top = seat_top + p.back_height
    pan_top = back_top - p.rail_radius
    y_out = p.width / 2.0 - 0.06

    def side(name):
        return -1.0 if name.endswith("0") else 1.0

    pan_bot = seat_top + GAP
    pitch = (p.width - 0.20) / 3.0
    cw = C.KAGELOK_U["cushion_w"] / C.KAGELOK_U["cushion_pitch"] * pitch
    cx = -0.45 + p.seat_depth / 2.0 + 0.03
    out = []
    for o, q in parts:
        n = o.name
        if bail and n.startswith(BAIL_DROP):
            C._remove_objects([o])
            continue
        new = _bail_part(C, p, n, seat_z, back_top, pan_bot) if bail else None
        if new is not None:
            C._remove_objects([o])
        elif n == "seat":
            C._remove_objects([o])
            new = _seat(C, CS, p, seat_z)
        elif n.startswith("cushion_"):
            m = int(n[-1]) - 1
            C._remove_objects([o])
            new = C.add_profile_slab(n, C.cushion_profile(0.46, 0.09, 0.05, xs=0.46 / 0.50), cw, (cx, m * pitch, seat_top))
        elif n.startswith("pad_"):
            m = int(n[-1]) - 1
            C._remove_objects([o])
            new = C.add_profile_slab(n, C.pad_profile(pan_top - pan_bot, 0.07), cw, (-0.36, m * pitch, pan_bot))
        elif n == "backrail":
            C._remove_objects([o])
            hl = p.width * 0.49
            new = C.add_link(n, (-0.50, -hl, back_top), (-0.50, hl, back_top), p.rail_radius, segments=6, extend=0.0)
        elif n.startswith("backbar_o"):
            C._remove_objects([o])
            z0, z1 = seat_z, back_top - 0.01
            new = C.cs2_kit.add_box(n, (ARM, ARM, z1 - z0), (-0.486, side(n) * y_out, (z0 + z1) / 2.0), drop=("+Z", "-Z"))
        elif n.startswith("armrest_"):
            C._remove_objects([o])
            x0, x1 = -0.486, -0.02
            new = C.cs2_kit.add_box(n, (x1 - x0, ARM, ARM), ((x0 + x1) / 2.0, side(n) * y_out, seat_z + 0.28), drop=("-X",))
        elif n == "backrest":
            C._remove_objects([o])
            new = C.cs2_kit.add_box(n, (0.04, p.width * 0.90, pan_top - pan_bot), (-0.45, 0.0, (pan_top + pan_bot) / 2.0))
            new["relief"] = "map:seams"
        if new is not None:
            new.name = new.data.name = n
        out.append((new or o, q))
    if bail:
        (x0, x1), y = BAIL_X, BAIL_Y
        loop = C.cs2_kit.tube_along("tube_bail", [(x0, -y, seat_z), (x1, -y, BAIL_Z), (x1, y, BAIL_Z), (x0, y, seat_z)],
                                    BAIL_R, segments=6, caps="none", bend_rings=3, fillet=BAIL_BEND)
        loop["relief"] = "geo"
        out.append((loop, C.QUAD_PAINT))
    return out
