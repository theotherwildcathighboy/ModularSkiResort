"""The "built" look of the A-frame day lodge (lodge.py --recipe L1 --look built).

The lot, the silhouette, the deck, the chimney and every place that carries a prop stay as they are. rework()
takes the parts of lodge.aframe_parts and changes what makes the building read as a copy grid:

- Arrival side: a glazed hall gable over the porch, set out on brackets, breaks the 44 m eave and shows the entrance from afar.
- Porch: the same pitch as the hall and the main roof, on the same posts.
- Roof: the two rows of roof windows become small groups over the rooms, in curbs of roof metal. Ice belt and valley
  pans sit one tone under the roof.
- Stone story: a base course, windows, a service door and stone piers, so that the wall has rooms behind it and carries the
  posts above.
- Gables and prow: purlins under the overhang, a belt board, vertical boards above it, timber posts and a truss at the prow.
- Deck: knee braces from the posts to the beam, and a railing of heavy timber.

Frame: the authoring frame of lodge.aframe_parts (arrival at -X, slope side at +X, Z up).
"""
import math

import cs2_bldg as K
import look_parts
from cs2_bldg import RoofSpec, WallRef, WinSpec

HALL_X = -13.55            # hall front: clear of the main eave, its gutter and the cap ring behind it
HALL_W = 4.30              # half width
HALL_Z0, HALL_EAVE = 4.24, 10.30
HALL_OVER = 0.75
DARK = "stone_rubble"      # drawn flat: a matte gray, one tone under the light roof and in the tone of the stone story

LOD1_GONE = ("purlin_", "bracket_hall", "belt_", "brace_", "canopy_svc", "lintel_", "plinthcap_b", "vent_", "flue_",
             "rwin_flash")
LOD2_GONE = ("truss_", "col_prowpost", "icebelt_")


def _group(x):
    """The room group of a part, without its family prefix."""
    return x.split("_", 1)[1] if "_" in x else x


def _drop(parts, test):
    import bpy
    out = []
    for o, m in parts:
        if test(o.name):
            bpy.data.objects.remove(o, do_unlink=True)
        else:
            out.append((o, m))
    return out


def _hall(c):
    """The arrival hall: a cross gable that dies into the main slope. Its floor beam rides on brackets off the stone wall."""
    P = []
    mp, deg = c["MAIN_PITCH"], c["MAIN_PITCH_DEG"]
    x0, w, ez = HALL_X, HALL_W, HALL_EAVE
    rz = ez + mp * w
    back = -13.1 + (ez - c["EAVE_Z"]) / mp + 0.9             # the side walls end just inside the main roof
    P += K.storey("hall", x0, back, -w, w, HALL_Z0, ez, "timber_lap", drop=("+Z", "+X"))
    P += K.prism_gable("hall", "X", x0, x0 + 0.3, -w, w, ez, rz - 0.02, ridge_at=0.0, mat="timber_vboard", inner="a1")
    rb = -13.1 + (rz - c["EAVE_Z"]) / mp + 0.35
    ea, ev = w + HALL_OVER, ez - mp * HALL_OVER
    g = K.RIDGE_GAP
    P += K.roof_slab("hallS", "X", x0 - 0.95, rb, -ea, ev, g, rz + g * mp, wall_line=-w, mat="metal_roof", ridge_x=g,
                     gable_lines=(x0, rb))
    P += K.roof_slab("hallN", "X", x0 - 0.95, rb, ea, ev, -g, rz + g * mp, wall_line=w, mat="metal_roof", ridge_x=-g,
                     gable_lines=(x0, rb))
    P += K.ridge_flashing("hall", "X", 0.0, rz, mp, mp, 0.24, x0 - 0.95, rb - 0.3)
    xr = x0 - 1.01
    for s, tag in ((-1, "S"), (1, "N")):
        P += K.roof_slab(f"hall{tag}", "X", xr - 0.06, xr + 0.06, s * ea, ev - 0.05, 0.0, rz - 0.02, thick=0.40, mat="trim",
                         prefix="rake_")
        P += K.box_part(f"fascia_hall{tag}", (xr + 0.06, s * (ea + 0.06) - 0.06, ev - 0.27), (back - 0.4, s * (ea + 0.06) + 0.06, ev + 0.15),
                        "trim")
    front = WallRef("-X", x0)
    # one tall window over the porch roof, and two lights beside the king post
    P += K.window_bay("Hall", front, -3.30, 3.30, WinSpec(6.60, 2.63, 6.42, lights=5, transom=8.05), room="Hall")
    P += K.window_bay("HallUpA", front, -1.45, -0.25, WinSpec(1.20, 1.45, 11.08, lights=1), room="Hall")
    P += K.window_bay("HallUpB", front, 0.25, 1.45, WinSpec(1.20, 1.45, 11.08, lights=1), room="Hall")
    P += K.truss_kingpost("hall", WallRef("-X", x0, -(w + 0.35), w + 0.35), 2 * (w + 0.35), ez - 0.90, deg, member=0.26,
                          braces="frame", d=0.55, frame=(2.30, 3.00))
    # the jetty: a floor beam on brackets
    P += K.box_part("beam_hallfloor", (x0 - 0.06, -w - 0.06, HALL_Z0 - 0.02), (x0 + 0.24, w + 0.06, HALL_Z0 + 0.36), "trim")
    for k, y in enumerate((-w + 0.35, w - 0.35)):
        P += K.bracket(f"hall{k}", (c["BASE_X0"], y, HALL_Z0 - 0.10), "-X", span=0.55, drop=1.0, t=0.24)
    return P


def _porch(c):
    """The porch roof at the pitch of the hall. Posts, beam and lamps stay. The ridge dies into the hall wall under its sill."""
    P = []
    mp, deg_over = c["MAIN_PITCH"], 2.45
    rz, back, g = 6.05, HALL_X + 0.20, K.RIDGE_GAP
    ev = rz - mp * deg_over
    P += K.roof_slab("porchS", "X", -17.4, back, -deg_over, ev, g, rz + g * mp, thick=0.20, mat="metal_roof", ridge_x=g)
    P += K.roof_slab("porchN", "X", -17.4, back, deg_over, ev, -g, rz + g * mp, thick=0.20, mat="metal_roof", ridge_x=-g)
    P += K.ridge_flashing("porch", "X", 0.0, rz, mp, mp, 0.20, -17.4, back)
    half = (rz - 3.20) / mp - 0.02
    P += K.prism_gable("porch", "X", -17.15, -16.85, -half, half, 3.20, rz - 0.03, mat="timber_vboard")
    for s, tag in ((-1, "S"), (1, "N")):
        P += K.roof_slab(f"porch{tag}", "X", -17.52, -17.40, s * deg_over, ev - 0.07, 0.0, rz - 0.07, thick=0.30, mat="trim",
                         prefix="rake_")
    return P


def _roof_windows(c, spec):
    """Small roof windows in groups by room: one and three on one side of the hall, two and one on the other."""
    from mathutils import Vector
    P = []
    z, w, h = 11.0, 0.72, 1.20
    groups = (("-X", "W", ((-9.0, 1), (-16.2, 3), (9.4, 2), (16.8, 1))), ("+X", "E", ((-9.6, 2), (-17.0, 1), (15.6, 3))))
    for side, sl, row in groups:
        n, up, along = K.roof_frame(spec, side)
        g = K._roof_geometry(spec)
        x = g["e0"] + (z - g["z0"]) / g["t0"] if side == "-X" else g["e1"] - (z - g["z1"]) / g["t1"]
        for gi, (yc, count) in enumerate(row):
            for k in range(count):
                y = yc + 1.3 * (k - (count - 1) / 2)
                nm = f"{sl}g{gi}{k}"
                P += [(o, DARK if o.name.startswith("rwin_") else m)
                      for o, m in K.roof_window(nm, spec, side, y, z, w=w, h=h, room=f"rw{sl}")]
                q = Vector((x, y, z + 0.5 * spec.thick * math.sqrt(1 + g["t0"] ** 2))) + n * 0.012
                a, b0, b1 = w / 2 + 0.24, h / 2 + 0.24, h / 2 + 0.42
                P += K._single(f"rwin_flash{nm}", lambda gg, q=q: gg.poly(
                    [q - along * a - up * b1, q + along * a - up * b1, q + along * a + up * b0, q - along * a + up * b0], n), DARK)
    return P


TAIL_Y = [-20.8 + i * 2.6 for i in range(17)]


def _tails(tag, axis, at, wall, sgn, eave_z, pitch, over):
    """Rafter tails under the eave: they follow the slope and end 0.10 m behind the fascia."""
    g = K._Geo()
    for a in at:
        K.sloped_tail(g, axis, a, wall + sgn * over, eave_z, wall - sgn * 0.05, pitch)
    return [(g.finish(f"tail_{tag}"), "timber_heavy")]


def _roof_metal(c):
    """Ice belt along the eaves and pans in the valleys, one tone under the roof."""
    from mathutils import Vector
    P = []
    mp, ez, over = c["MAIN_PITCH"], c["EAVE_Z"], c["OVER"]
    top = 0.12 * math.sqrt(1 + mp * mp)
    wx, ex = c["S2_X0"] - over, c["S2_X1"] + over
    belt = 0.95 / math.sqrt(1 + mp * mp)

    def strip(name, x_edge, sgn, y0, y1, a, b, lift):
        z = lambda d: ez + mp * d + top + lift              # noqa: E731
        pts = [(x_edge + sgn * a, y0, z(a)), (x_edge + sgn * a, y1, z(a)), (x_edge + sgn * b, y1, z(b)), (x_edge + sgn * b, y0, z(b))]
        return K._single(f"icebelt_{name}", lambda g: g.poly([Vector(p) for p in pts], Vector((-sgn * mp, 0, 1.0))), DARK)
    hw = HALL_W + HALL_OVER + 0.1
    P += strip("WS", wx, 1, -22.0, -hw, 0.0, belt, 0.012)
    P += strip("WN", wx, 1, hw, 22.0, 0.0, belt, 0.012)
    P += strip("ES", ex, -1, -22.0, c["PROW_Y0"] - 1.3, 0.0, belt, 0.012)
    P += strip("EN", ex, -1, c["PROW_Y1"] + 1.3, 22.0, 0.0, belt, 0.012)

    def valley(name, x_edge, sgn, y_mid, s, ridge_z, pitch, y_out, eave_z):
        """One pan: a wing on the main slope and a wing on the slope of the cross gable, 0.25 m each side of the valley."""
        def at(y):
            zc = ridge_z - pitch * abs(y - y_mid)
            return Vector((x_edge + sgn * (zc - ez) / mp, y, zc + top + 0.014))
        a, b = at(y_out), at(y_mid + s * 0.30)
        d = 0.30
        side, front = Vector((0, s * d, 0)), Vector((-sgn * d, 0, 0))
        P.extend(K._single(f"icebelt_{name}m", lambda g: g.poly([a, a + side, b + side, b], Vector((-sgn * mp, 0, 1))), DARK))
        P.extend(K._single(f"icebelt_{name}c", lambda g: g.poly([a, a + front, b + front, b], Vector((0, s * pitch, 1))), DARK))
    rz = HALL_EAVE + mp * HALL_W
    for s, tag in ((-1, "S"), (1, "N")):
        valley(f"valW{tag}", wx, 1, 0.0, s, rz, mp, s * (HALL_W + HALL_OVER + 0.01), None)
        # below the hall's eave the pan runs on beside the eave board, down to the belt
        y0, y1 = sorted((s * (HALL_W + HALL_OVER + 0.01), s * (HALL_W + HALL_OVER + 0.48)))
        P += strip(f"foot{tag}", wx, 1, y0, y1, belt, (HALL_EAVE - mp * (HALL_OVER + 0.01) - ez) / mp, 0.013)
        y_out = c["PROW_Y0"] - 0.98 if s < 0 else c["PROW_Y1"] + 0.98
        valley(f"valE{tag}", ex, -1, c["PROW_RIDGE_Y"], s, c["PROW_RIDGE"], c["PROW_PITCH"], y_out, None)
    return P


def _stone_story(c):
    """Windows, a staff door and piers for the stone story."""
    P = []
    x0, x1, y0, y1 = c["BASE_X0"], c["BASE_X1"], c["BASE_Y0"], c["BASE_Y1"]
    west, south, north, east = WallRef("-X", x0), WallRef("-Y", y0), WallRef("+Y", y1), WallRef("+X", x1)

    def win(tag, wall, u, room, w=2.3, sill=2.05, h=1.35, lights=2):
        out = K.window_bay(tag, wall, u - w / 2, u + w / 2, WinSpec(w, h, sill, lights=lights), room=room)
        return out + K.wall_box(f"lintel_{tag}", wall, u - w / 2 - 0.35, u + w / 2 + 0.35, sill + h + 0.09, sill + h + 0.41,
                                0.0, 0.07, "timber_heavy")
    for k, u in enumerate((-18.0, -13.1, 13.1, 18.0)):
        P += win(f"BaseW{k}", west, u, f"baseW{'a' if u < 0 else 'b'}")
    for k, u in enumerate((-9.6, 1.6, 9.0)):
        P += win(f"BaseS{k}", south, u, "baseS")
    for k, u in enumerate((-9.6, 8.6)):
        P += win(f"BaseN{k}", north, u, "baseN")
    for k, u in enumerate((-18.6, -11.6, 11.6, 18.6)):
        P += win(f"BaseE{k}", east, u, "baseE", sill=1.75)
    # the staff door, with a slab, a sheet canopy and its two brackets
    P += K.box_part("step_svc", (-5.1, y0 - 1.1, 0.0), (-2.9, y0, 0.16), "concrete", ground=True)
    family, K.DOOR_KIT["family"] = K.DOOR_KIT["family"], "utility"      # a solid leaf with a vision panel and a lever
    try:
        P += K.door_unit("svc", south, -4.0, 1.10, 2.15, 0.16, room="baseS")
    finally:
        K.DOOR_KIT["family"] = family
    P += K._single("canopy_svc", lambda g: K._beam_into(g, (-4.0, y0 + 0.02, 2.98), (-4.0, y0 - 1.05, 2.76), 1.9, 0.08), "metal_roof")
    for k, u in enumerate((-4.75, -3.25)):
        P += K.bracket(f"halls{k}", (u, y0, 2.62), "-Y", span=0.80, drop=0.55, t=0.08, mat="trim")
    # piers: under the corners and between the rooms, up to the cap
    d = 0.42
    for k, y in enumerate((-20.0, -15.5, -10.75, 10.75, 15.5, 20.0)):
        P += K.box_part(f"pier_w{k}", (x0 - d, y - 0.45, 0.0), (x0, y + 0.45, 3.58), "stone_rubble", drop=("+Z",), ground=True)
        P += K.box_part(f"plinthcap_b{k}", (x0 - d - 0.06, y - 0.51, 3.58), (x0 + 0.02, y + 0.51, 3.70), DARK)
    # base course: a step of 0.08 m in the stone, open at the porch, the staff door and the chimney
    b, bt = 0.08, 0.35
    rx = c["RIDGE_AT_X"]
    for k, (lo, hi, back) in enumerate((((x0 - b, y0 - b), (x0, -2.95), "+X"), ((x0 - b, 2.95), (x0, y1 + b), "+X"),
                                        ((x0, y0 - b), (-5.15, y0), "+Y"), ((-2.85, y0 - b), (x1, y0), "+Y"),
                                        ((x0, y1), (rx - 1.75, y1 + b), "-Y"), ((rx + 1.75, y1), (x1, y1 + b), "-Y"))):
        P += K.box_part(f"basecourse_{k}", (*lo, 0.0), (*hi, bt), "stone_rubble", drop=(back,), ground=True)
    for k, y in enumerate((-1.9, 1.9)):                       # stone bases under the porch posts
        P += K.stone_pier(f"porch{k}", -16.5, y, 0.56, 0.56, 0.0, 0.85)
    return P


def _gable_ends(c):
    """Purlins under the gable overhangs and a belt board where the boards change direction."""
    P = []
    mp, ez, rx, rz = c["MAIN_PITCH"], c["EAVE_Z"], c["RIDGE_AT_X"], c["RIDGE_Z"]
    under = 0.12 * math.sqrt(1 + mp * mp)
    xs = [c["S2_X0"] + 0.05, -9.6, -7.0, rx, -2.0, 0.6, c["S2_X1"] - 0.05]
    for tag, ya, yb in (("S", -21.0, -22.10), ("N", 21.0, 22.10)):
        boxes = []
        for x in xs:
            if tag == "N" and abs(x - rx) < 2.0:
                continue                                       # the chimney stands there
            zt = rz - mp * abs(x - rx) - under + 0.01 - (0.13 * mp if x != rx else 0.13 * mp)
            boxes.append(((x - 0.13, min(ya, yb), zt - 0.30), (x + 0.13, max(ya, yb), zt)))
        P += K.boxes_part(f"purlin_{tag}", boxes, "timber_heavy")
        y0, y1 = sorted((ya, ya + (-0.06 if tag == "S" else 0.06)))
        P += K.box_part(f"belt_{tag}", (c["S2_X0"], y0 - (0.15 if tag == "S" else -0.0), c["S2_Z"] - 0.14),
                        (c["S2_X1"], y1 + (0.15 if tag == "N" else 0.0), c["S2_Z"] + 0.14), "trim")
    return P


def _prow(c):
    """Short posts on the deck carry the feet of the prow rafters (clear of the downspouts), with a collar tie in the gable."""
    P = []
    x = c["PROW_X1"] + 0.86
    pp, py, prz = c["PROW_PITCH"], c["PROW_RIDGE_Y"], c["PROW_RIDGE"]
    drop = 0.12 * math.sqrt(1 + pp * pp) + 0.20
    zr = lambda y: prz - pp * abs(y - py) - drop              # noqa: E731  (rafter center under the slab)
    for k, y in enumerate((c["PROW_Y0"] - 0.60, c["PROW_Y1"] + 0.60)):
        P += K.col(f"prowpost{k}", x, y, c["DECK_TOP"], zr(y) + 0.10, size=0.34)
    zc = 15.0
    half = (prz - drop - zc) / pp
    s = 0.24
    P += K._single("truss_prow", lambda g: (
        K._beam_into(g, (x, c["PROW_Y0"] - 0.85, zr(c["PROW_Y0"] - 0.85)), (x, py, zr(py)), s, 0.30),
        K._beam_into(g, (x, c["PROW_Y1"] + 0.85, zr(c["PROW_Y1"] + 0.85)), (x, py, zr(py)), s, 0.30),
        K._beam_into(g, (x, py - half - 0.1, zc), (x, py + half + 0.1, zc), s, 0.30),
        K._beam_into(g, (x, py, zc), (x, py, zr(py)), s, s, up=K.Vector((1, 0, 0)))), "timber_heavy")
    return P


def _deck_braces(c):
    """Knee braces from each deck post to the beam it carries."""
    P = []
    dy = c["DECK_Y"] + 0.2
    zu = c["DECK_TOP"] - 0.16
    px = c["DECK_X1"] + 0.2 - 0.25
    n = max(2, int(math.ceil(2.0 * (dy - 0.25) / 4.3)))
    ys = [-(dy - 0.25) + 2.0 * (dy - 0.25) * k / n for k in range(n + 1)]

    def build(g):
        for i, y in enumerate(ys):
            for sg in (-1, 1):
                if (i == 0 and sg < 0) or (i == n and sg > 0):
                    continue
                K._beam_into(g, (px, y, zu - 1.15), (px, y + sg * 0.85, zu - 0.24), 0.12, 0.14)
    P += K._single("brace_deck", build, "trim")
    return P


def _railing(c):
    """The deck railing in heavy timber: posts of 0.14 m every 1.4 m, a cap of 0.14 x 0.10 m and two rails."""
    from mathutils import Vector
    P = []
    x1, dy, z = c["DECK_X1"], c["DECK_Y"], c["DECK_TOP"]
    sx0 = max(c["BASE_X1"] + 0.3, x1 + 0.5)
    sx1 = sx0 + 1.4
    sx = c["S2_X1"] + 0.12 if c["EAVE_Z"] - 0.35 > z + 1.6 else 4.6
    up = Vector((0, 0, 1))
    runs = (("F0", (x1, -dy), (x1, 1.5)), ("F1", (x1, 3.0), (x1, dy)), ("S", (sx, -dy), (x1, -dy)), ("N", (sx, dy), (x1, dy)),
            ("landing0", (sx1 + 0.03, 1.5), (sx1 + 0.03, 3.0)), ("landing1", (sx1 + 0.03, 3.0), (x1, 3.0)),
            ("landingb", (x1, 1.5), (sx0 - 0.05, 1.5)))
    ends = set()
    for name, a, b in runs:
        a, b = Vector((*a, z)), Vector((*b, z))
        L = (b - a).length
        d = (b - a) / L
        side = d.cross(up)
        n = max(1, int(round(L / 1.4)))
        posts, rails = K._Geo(), K._Geo()
        made = 0
        for k in range(n + 1):
            q = a + d * (L * k / n)
            key = (round(q.x, 1), round(q.y, 1))
            if key in ends:                       # a corner post belongs to the run that came first
                continue
            ends.add(key)
            made += 1
            posts.aabb((q.x - 0.07, q.y - 0.07, z), (q.x + 0.07, q.y + 0.07, z + 1.01), drop=("+Z", "-Z"))
        for zz, w, h in ((1.06, 0.14, 0.10), (0.66, 0.05, 0.12), (0.30, 0.05, 0.12)):
            rails.obb((a + b) * 0.5 + up * zz, (d, side, up), (L / 2 + (0.07 if zz > 1 else 0.0), w / 2, h / 2))
        if made:
            P.append((posts.finish(f"trail_{name}p"), "trim"))
        P.append((rails.finish(f"trail_{name}r"), "trim"))
    # the stair landing stands on the same posts as the deck, with a brace each way
    px = sx1 - 0.1
    for k, y in enumerate((1.7, 2.8)):
        P += K.col(f"decklanding{k}", px, y, 0.0, z - 0.16, size=0.20, ground=True, mat="trim")
    P += K._single("brace_landing", lambda g: [K._beam_into(g, (px, y, z - 1.10), (px - 0.80, y, z - 0.20), 0.10, 0.12)
                                               for y in (1.7, 2.8)], "trim")
    return P


def rework(parts, c, opts):
    """lodge.aframe_parts -> the parts of this look. Recipe fields that must follow go to opts["recipe_replace"]."""
    import bldg_recipes as R
    spec = RoofSpec("gable", c["S2_X0"], c["S2_X1"], c["BASE_Y0"], c["BASE_Y1"], c["S2_Z"], c["MAIN_PITCH_DEG"], axis="Y",
                    overhang=c["OVER"], rake_over=1.0, ridge_at=c["RIDGE_AT_X"], thick=0.24, mat="metal_roof")

    def gone(n):
        g = _group(n)
        if g.startswith("porch") and n.startswith(("roof_", "ridge_", "gable_", "rake_", "soffit_")):
            return True
        return n.startswith(("trail_F", "trail_S", "trail_N", "trail_landing", "col_decklanding", "rwin_", "win_rw", "snowguard_W", "fascia_park", "gutter_W", "tail_", "gable_mainS", "gable_mainN")) \
            or g.startswith("ParkC") or "_ParkC" in n
    parts = _drop(parts, gone)
    ez, over = c["EAVE_Z"], c["OVER"]
    hw = HALL_W
    fx = c["S2_X0"] - over - 0.07
    P = []
    for tag, gy in (("S", -20.85), ("N", 20.85)):
        P += K.prism_gable(f"main{tag}", "Y", gy - 0.15, gy + 0.15, c["S2_X0"], c["S2_X1"], c["S2_Z"], c["RIDGE_Z"] + 0.05,
                           ridge_at=c["RIDGE_AT_X"], mat="timber_vboard")
    for tag, a, b in (("S", -22.05, -hw), ("N", hw, 22.05)):
        P += K.box_part(f"fascia_park{tag}", (fx - 0.06, a, ez - 0.27), (fx + 0.06, b, ez + 0.15), "trim")
        P += K.gutter(f"W{tag}", (c["S2_X0"] - over - 0.25, max(a, -22.0)), (c["S2_X0"] - over - 0.25, min(b, 22.0)), ez - 0.10)
        P += _tails(f"W{tag}", "Y", [y for y in TAIL_Y if a + 0.3 < y < b - 0.3], c["S2_X0"], -1, ez, c["MAIN_PITCH"], over)
    P += _tails("E", "Y", TAIL_Y, c["S2_X1"], 1, ez, c["MAIN_PITCH"], over)
    for tag, y, sgn in (("PS", c["PROW_Y0"], -1), ("PN", c["PROW_Y1"], 1)):
        P += _tails(tag, "X", [5.8 + i * 1.5 for i in range(4)], y, sgn, ez, c["PROW_PITCH"], 1.0)
    P += K.snow_guard("W", spec, "-X", spans=((-22.0, -hw - 0.1), (hw + 0.1, 22.0)))
    P += _hall(c) + _porch(c) + _roof_windows(c, spec) + _roof_metal(c) + _stone_story(c) + _gable_ends(c) + _prow(c)
    P += _deck_braces(c) + _railing(c)
    for k, (x, y) in enumerate(((c["RIDGE_AT_X"] - 1.9, -13.9), (c["RIDGE_AT_X"] - 2.6, 11.6), (c["RIDGE_AT_X"] + 2.2, -18.7))):
        P += look_parts.pitched_vent(f"small{k}", spec, x, y, r=0.08, rise=0.42, segs=6)
    # two clay pots on the stack, each in a flashing collar
    top = c["RIDGE_Z"] + 1.16
    for k, dx in enumerate((-0.62, 0.62)):
        P += K.chimney_pot(f"north{k}", c["RIDGE_AT_X"] + dx, 21.55, top - 0.02, top + 0.62, r=0.19)
        P += K._single(f"flue_collar{k}", lambda g, dx=dx: g.cyl((c["RIDGE_AT_X"] + dx, 21.55, top - 0.01),
                                                                (c["RIDGE_AT_X"] + dx, 21.55, top + 0.10), 0.32, 8, r1=0.21,
                                                                cap0=False, cap1=False), DARK)
    paint = {"gutter": "trim", "downspout": "trim", "plinthcap": DARK}
    parts = [(o, paint.get(o.name.split("_", 1)[0], m)) for o, m in parts + P]
    opts["recipe_replace"] = {
        "tiled_flat": ("icebelt_", "rwin_", "lintel_", "plinthcap_", "flue_"),
        "ground_prefixes": tuple(R.L1.ground_prefixes) + ("pier_w", "pier_porch", "basecourse_"),
        "texpass": {**R.L1.texpass, "drip_skip": look_parts.NO_DRIP},
        "lod1_extra": tuple(R.L1.lod1_extra) + LOD1_GONE, "lod2_extra": tuple(R.L1.lod2_extra) + LOD2_GONE}
    return parts
