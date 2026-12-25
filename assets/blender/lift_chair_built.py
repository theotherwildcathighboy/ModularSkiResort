"""
The built look of the fixed-grip triple's body (lift_chair.py --style tr --split --envelope --look built).

The hanger line, the pin, the height, the backrest's top rail, the number plate and its place stay as they are, so the
numbers that the mod draws there still fit. The look changes these things:
- The seat plank becomes a frame of square steel tube: two rails and two cross bars. Air shows between the cushions.
- Back bars and armrests are square tube too, and the top rail has six sides. That pays for the frame: the carrier stays
  under its triangle cap.
- The backrest and its pads end over the seat, so a gap shows between back and seat.
- The hanger and its clamp are galvanized. The seat frame keeps the paint, so a player's color still shows.
"""
import bpy

RAIL = 0.060                # rail section = the old plank's thickness: the lowest point stays on the height contract
CROSS = 0.040
ARM = 0.036
GAP = 0.085                 # seat top to the backrest's lower edge (the plank look: 0.02)
GALV = ("tube_stem", "knuckle")
TALLY = {"seat": 40, "cushion_0": 28, "cushion_1": 28, "cushion_2": 28, "backrail": 24, "backbar_o0": 8, "backbar_o1": 8,
         "armrest_0": 10, "armrest_1": 10}


def tally(rows):
    """The parts' triangle counts of the classic body -> those of this look."""
    return tuple((n, TALLY.get(n, t)) for n, t in rows)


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


def rebuild(C, CS, parts):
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
        new = None
        if n == "seat":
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
        out.append((new or o, q))
    return out
