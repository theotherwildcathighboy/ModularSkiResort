"""The "built" look of the A-frame day lodge (lodge.py --recipe L1 --look built).

The lot, the silhouette, the deck, the porch, the chimney and every place that carries a prop stay as they are. rework()
takes the parts of lodge.aframe_parts and changes what makes the building read as a copy grid:

- Arrival side: a glazed hall gable over the porch, set out on brackets, breaks the 44 m eave and shows the entrance from afar.
- Roof: the two rows of small roof windows become groups of large ones over the rooms, with a metal ice belt along the eaves.
- Stone story: windows, a service door and stone piers, so that the wall has rooms behind it and carries the posts above.
- Gables and prow: purlins under the overhang, a belt board, vertical boards above it, timber posts and a truss at the prow.
- Deck: knee braces from the posts to the beam.

Frame: the authoring frame of lodge.aframe_parts (arrival at -X, slope side at +X, Z up).
"""
import math

import cs2_bldg as K
from cs2_bldg import RoofSpec, WallRef, WinSpec

HALL_X = -13.55            # hall front: clear of the main eave, its gutter and the cap ring behind it
HALL_W = 4.30              # half width
HALL_Z0, HALL_EAVE = 4.24, 10.30
HALL_OVER = 0.75

LOD1_GONE = ("purlin_", "bracket_hall", "belt_", "brace_", "canopy_svc", "lintel_", "plinthcap_b")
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
    P += K.window_bay("Hall", front, -3.30, 3.30, WinSpec(6.60, 3.20, 5.85, lights=5, transom=8.05), room="Hall")
    P += K.window_bay("HallUpA", front, -1.45, -0.25, WinSpec(1.20, 1.45, 11.08, lights=1), room="Hall")
    P += K.window_bay("HallUpB", front, 0.25, 1.45, WinSpec(1.20, 1.45, 11.08, lights=1), room="Hall")
    P += K.truss_kingpost("hall", WallRef("-X", x0, -(w + 0.35), w + 0.35), 2 * (w + 0.35), ez - 0.90, deg, member=0.26,
                          braces="frame", d=0.55, frame=(2.30, 3.00))
    # the jetty: a floor beam on brackets
    P += K.box_part("beam_hallfloor", (x0 - 0.06, -w - 0.06, HALL_Z0 - 0.02), (x0 + 0.24, w + 0.06, HALL_Z0 + 0.36), "trim")
    for k, y in enumerate((-w + 0.35, w - 0.35)):
        P += K.bracket(f"hall{k}", (c["BASE_X0"], y, HALL_Z0 - 0.10), "-X", span=0.55, drop=1.0, t=0.24)
    return P


def _roof_windows(c, spec):
    """Groups of three large roof windows, each over one room."""
    P = []
    for side, sl, groups in (("-X", "W", (-14.2, 14.2)), ("+X", "E", (-14.2, 16.0))):
        for gi, yc in enumerate(groups):
            for k in (-1, 0, 1):
                P += K.roof_window(f"{sl}g{gi}{k + 1}", spec, side, yc + 1.55 * k, 12.6, w=1.15, h=2.1,
                                   room=f"rw{sl}")
    return P


def _ice_belt(c):
    """Flat metal along the eaves, where ice builds up: a strip on the slab, 0.95 m up the slope."""
    P = []
    mp = c["MAIN_PITCH"]
    top = 0.12 * math.sqrt(1 + mp * mp) + 0.012
    ez, over = c["EAVE_Z"], c["OVER"]
    run = 0.95 / math.sqrt(1 + mp * mp)

    def strip(name, x_edge, sgn, y0, y1):
        pts = [(x_edge, y0, ez + top), (x_edge, y1, ez + top), (x_edge + sgn * run, y1, ez + mp * run + top),
               (x_edge + sgn * run, y0, ez + mp * run + top)]
        from mathutils import Vector
        return K._single(f"icebelt_{name}", lambda g: g.poly([Vector(p) for p in pts], Vector((-sgn * mp, 0, 1.0))), "trim")
    wx, ex = c["S2_X0"] - over, c["S2_X1"] + over
    hw = HALL_W + 0.02
    P += strip("WS", wx, 1, -22.0, -hw)
    P += strip("WN", wx, 1, hw, 22.0)
    P += strip("ES", ex, -1, -22.0, c["PROW_Y0"] - 1.0)
    P += strip("EN", ex, -1, c["PROW_Y1"] + 1.0, 22.0)
    return P


def _stone_story(c):
    """Windows, a staff door and piers for the stone story."""
    P = []
    x0, x1, y0, y1 = c["BASE_X0"], c["BASE_X1"], c["BASE_Y0"], c["BASE_Y1"]
    west, south, north, east = WallRef("-X", x0), WallRef("-Y", y0), WallRef("+Y", y1), WallRef("+X", x1)

    def win(tag, wall, u, room, w=2.3, sill=2.05, h=1.35, lights=2):
        out = K.window_bay(tag, wall, u - w / 2, u + w / 2, WinSpec(w, h, sill, lights=lights), room=room)
        return out + K.wall_box(f"lintel_{tag}", wall, u - w / 2 - 0.35, u + w / 2 + 0.35, sill + h + 0.09, sill + h + 0.41,
                                0.0, 0.07, "concrete")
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
    P += K.door_unit("svc", south, -4.0, 1.10, 2.15, 0.16, room="baseS")
    P += K._single("canopy_svc", lambda g: K._beam_into(g, (-4.0, y0 + 0.02, 2.98), (-4.0, y0 - 1.05, 2.76), 1.9, 0.08), "metal_roof")
    for k, u in enumerate((-4.75, -3.25)):
        P += K.bracket(f"halls{k}", (u, y0, 2.62), "-Y", span=0.80, drop=0.55, t=0.08, mat="trim")
    # piers: under the corners and between the rooms, up to the cap
    d = 0.42
    zt = c["S1_Z"] - 0.13
    for k, y in enumerate((-20.0, -15.5, -10.75, 10.75, 15.5, 20.0)):
        P += K.box_part(f"pier_w{k}", (x0 - d, y - 0.45, 0.0), (x0, y + 0.45, 3.45), "stone_rubble", drop=("+Z",), ground=True)
        P += K._single(f"plinthcap_b{k}", lambda g, y=y: g.prism([(x0 - d - 0.05, y - 0.5, 3.45), (x0 + 0.02, y - 0.5, 3.45),
                                                                 (x0 + 0.02, y - 0.5, zt - 0.05), (x0 - d - 0.05, y - 0.5, 3.60)],
                                                                (0.0, 1.0, 0.0)), "concrete")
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


def rework(parts, c, opts):
    """lodge.aframe_parts -> the parts of this look. Recipe fields that must follow go to opts["recipe_replace"]."""
    import bldg_recipes as R
    spec = RoofSpec("gable", c["S2_X0"], c["S2_X1"], c["BASE_Y0"], c["BASE_Y1"], c["S2_Z"], c["MAIN_PITCH_DEG"], axis="Y",
                    overhang=c["OVER"], rake_over=1.0, ridge_at=c["RIDGE_AT_X"], thick=0.24, mat="metal_roof")

    def gone(n):
        g = _group(n)
        return n.startswith(("rwin_", "win_rw", "snowguard_W", "fascia_park", "gutter_W", "tail_W", "gable_mainS", "gable_mainN")) \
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
        ys = [(-20.8 + i * 2.6) for i in range(17)]
        P += K.boxes_part(f"tail_W{tag}", [((c["S2_X0"] - 0.86, y - 0.06, ez + 0.42), (c["S2_X0"] - 0.24, y + 0.06, ez + 0.58))
                                           for y in ys if a + 0.3 < y < b - 0.3], "timber_heavy")
    P += K.snow_guard("W", spec, "-X", spans=((-22.0, -hw - 0.1), (hw + 0.1, 22.0)))
    P += _hall(c) + _roof_windows(c, spec) + _ice_belt(c) + _stone_story(c) + _gable_ends(c) + _prow(c) + _deck_braces(c)
    opts["recipe_replace"] = {
        "ground_prefixes": tuple(R.L1.ground_prefixes) + ("pier_w", "pier_porch"),
        "lod1_extra": tuple(R.L1.lod1_extra) + LOD1_GONE, "lod2_extra": tuple(R.L1.lod2_extra) + LOD2_GONE}
    return parts + P
