"""The "built" look of the mid lodge (lodge.py --recipe L3 --look built).

The lot, both roofs, the terrace, the gazebo, the kiosk, the balconies, every door and every prop place stay as they are.
rework() takes the parts of recipes/lodge_chalet.build_chalet and changes how the walls are used:

- Windows stand in groups by room: a dining hall, a kitchen, guest rooms with a wide window beside the balcony door. The
  grid of equal single windows is gone.
- The front gable of the slope wing carries a timber truss under the overhang, with two attic lights behind it.
- The terrace stands on vertical boards over a stone base.
- Purlins under the overhangs of the road hall.

Frame: the authoring frame of recipes/lodge_chalet.py (road at +X, slope side at -X, Z up).
"""
import dataclasses
import math
import re

import cs2_bldg as K
import look_parts
from cs2_bldg import WallRef, WinSpec

PREFIXES = ("truss_", "purlin_")
LOD1_GONE = ("purlin_", "trim_podbelt")
LOD2_GONE = ("truss_",)
LOD0_CAP = 13100                    # the released 12,800 + 2.3 %
INTO_PIER = 0.03                    # the terrace wall runs into the bevel of the corner pier, else a 2 cm slit shows the inside
BASE_TOP = 0.62                     # stone base of the terrace front: under the window sills

#: released windows that go (the tag in front of a part's own suffix)
GONE = re.compile(r"_(bE\d+f|bS[01]f?|aWw\d|aWd\d|aS\d[fwd]?|aN\d[dw]|pW1)")


def _keep(parts):
    return look_parts.drop(parts, lambda n: GONE.search(n) or n.startswith("wall_pod"))


def _win(tag, wall, u, w, h, sill, lights, room, board=True):
    return K.window_bay(tag, wall, u - w / 2, u + w / 2, WinSpec(w, h, sill, lights=lights), room=room, sill_board=board)


def _road_hall(L):
    """Mass B: three groups over the storefronts and the porch, one wide group in the south gable."""
    P = []
    f = L.G_TOP
    road, south = WallRef("+X", L.B_X1), WallRef("-Y", L.B_Y0)
    P += _win("rf0", road, -14.0, 3.6, 1.4, f + 1.0, 3, "bF1E")
    P += _win("rf1", road, -6.5, 1.5, 1.15, 4.85, 2, "bF1E")
    P += _win("rf2", road, -0.55, 2.4, 1.4, f + 1.0, 2, "bF1E")
    P += _win("rf3", road, 2.75, 0.8, 1.0, f + 1.4, 1, "bF1E")
    P += _win("sg0", south, 5.2, 2.7, 1.6, 0.75, 3, "bGS")
    P += _win("sg1", south, 10.9, 1.2, 1.4, 0.9, 2, "bGS")
    P += _win("sf0", south, L.B_RIDGE_X, 3.6, 1.4, f + 0.9, 3, "bF1S")
    # purlins under the gable overhangs
    t = L.T27
    under = 0.5 * L.ROOF_T * math.sqrt(1 + t * t)
    for tag, ya, yb in (("S", L.B_Y0 - 0.90, L.B_Y0), ("N", L.B_Y1, L.B_Y1 + 0.90)):
        boxes = []
        for dx in (-5.2, -2.7, 0.0, 2.7, 5.2):
            if tag == "N" and dx == 0.0:
                continue                                   # the chimney stands there
            zt = L.B_RIDGE_Z - t * abs(dx) - under - 0.12 * t
            boxes.append(((L.B_RIDGE_X + dx - 0.11, ya, zt - 0.26), (L.B_RIDGE_X + dx + 0.11, yb, zt)))
        P += K.boxes_part(f"purlin_{tag}", boxes, "timber_heavy")
    return P


def _slope_wing(L):
    """Mass A. The wall light between the balcony doors hangs at y -12.5; the brackets of the side balcony stand at x -11.6,
    -8.25, -4.75 and -1.25."""
    P = []
    f1, f2 = L.G_TOP, L.L1_TOP
    west, side, side2 = WallRef("-X", L.A2_X0), WallRef("-Y", L.A_Y0), WallRef("-Y", L.A2_Y0)
    north, north2 = WallRef("+Y", L.A_Y1), WallRef("+Y", L.A2_Y1)
    for k, y in enumerate((-13.55, -11.45)):
        P += _win(f"wd{k}", west, -y, 0.9, 2.2, f2 + 0.30, 1, "aL2W", board=False)
    for k, y in enumerate((-16.1, -8.9)):
        P += _win(f"ww{k}", west, -y, 2.5, 1.45, f2 + 0.85, 3, "aL2W")
    for k, s in enumerate((-1, 1)):                        # attic lights beside the king post
        P += _win(f"wa{k}", west, -L.A_RIDGE_Y + s * 0.95, 1.1, 1.05, 10.10, 1, "aL2W")
    d, m = 0.55, 0.26
    P += K.truss_kingpost("wing", WallRef("-X", L.A2_X0, -L.A2_Y1, -L.A2_Y0), L.A2_Y1 - L.A2_Y0, L.L2_TOP - 0.36, L.PITCH_DEG,
                          member=m, braces="frame", d=d, frame=(2.3, 3.2))
    P += _win("sk0", side, -8.6, 3.6, 1.5, 0.80, 4, "aGS")
    for k, x in enumerate((-3.2, -1.7)):
        P += _win(f"sk{k + 1}", side, x, 0.9, 0.9, 1.40, 1, "aGS")
    P += _win("sl0", side, -9.95, 2.4, 1.4, f1 + 0.9, 3, "aL1S")
    P += _win("sl1", side, -6.5, 2.4, 1.4, f1 + 0.9, 3, "aL1S")
    P += _win("sl2", side, 0.45, 1.2, 1.4, f1 + 0.9, 2, "aL1S")
    for k, x in enumerate((-7.1, -4.9)):
        P += _win(f"sd{k}", side2, x, 0.9, 2.2, f2 + 0.30, 1, "aL2S", board=False)
    P += _win("sw0", side2, -10.0, 2.4, 1.4, f2 + 0.9, 3, "aL2S")
    P += _win("sw1", side2, -2.0, 2.4, 1.4, f2 + 0.9, 3, "aL2S")
    # the dining hall opens onto the terrace with one wide glass front and one door
    P += _win("nd0", north, 8.0, 4.4, 2.2, L.TERR_TOP + 0.05, 4, "aL1N", board=False)
    P += _win("nd1", north, 2.6, 1.0, 2.2, L.TERR_TOP + 0.05, 1, "aL1N", board=False)
    P += _win("nw0", north2, 8.0, 2.4, 1.4, f2 + 0.9, 3, "aL2N")
    P += _win("nw1", north2, 2.6, 1.2, 1.4, f2 + 0.9, 2, "aL2N")
    return P


def _span(parts, prefix):
    """(lo, hi) of the parts whose names start with `prefix`."""
    at = [v.co for o, _ in parts if o.name.startswith(prefix) for v in o.data.vertices]
    return [min(c) for c in zip(*at)], [max(c) for c in zip(*at)]


def _pavilion(parts):
    """The open pavilion: the slates run into the boards at both ends, and one looks up at boards."""
    look_parts.widen(parts, ("roof_gz", "soffit_gz"), 0, 0.05)
    return look_parts.ceiling(parts, "roof_gz", "soffit_gzboards", "timber_lap")


def _terrace_front(L, parts):
    """Vertical boards over a stone base, with a belt board between them that stops at the two doors."""
    P = []
    x0, x1, y0, y1 = L.POD_X0, L.B_X0, L.A_Y1, L.POD_Y1
    drop = ("+Z", "+X", "-Y")
    P += K.storey("pod", x0, x1, y0 - INTO_PIER, y1, 0.0, BASE_TOP, "stone_rubble", ground=True, drop=drop)
    P += K.storey("terrace", x0, x1, y0 - INTO_PIER, y1, BASE_TOP, L.POD_TOP, "timber_vboard", drop=drop + ("-Z",))
    west, north = WallRef("-X", x0), WallRef("+Y", y1)
    P += _win("pwide", west, -3.0, 2.4, 1.4, 0.90, 3, "podW")
    z0, z1, d = BASE_TOP - 0.07, BASE_TOP + 0.07, 0.05
    (_, wa, _), (_, wb, _) = _span(parts, "entry_podW")                 # the belt runs into the door posts
    (na, _, _), (nb, _, _) = _span(parts, "entry_podN")
    P += K.wall_boxes("trim_podbeltW", west, [(-y1, -wb + 0.02, z0, z1, 0.0, d), (-wa - 0.02, -y0, z0, z1, 0.0, d)], "trim")
    P += K.wall_boxes("trim_podbeltN", north, [(-x1, -nb + 0.02, z0, z1, 0.0, d), (-na - 0.02, -x0, z0, z1, 0.0, d)], "trim")
    P += K.box_part("trim_podcorner", (x0 - 0.07, y1 - 0.11, BASE_TOP), (x0 + 0.11, y1 + 0.07, L.POD_TOP - 0.16), "trim")
    return P


def rework(parts, L, opts):
    """The released parts -> the parts of this look. Changed recipe fields go to opts["recipe_replace"]."""
    r = L.RECIPE
    P = _keep(parts)
    P += _road_hall(L) + _slope_wing(L) + _terrace_front(L, P) + _pavilion(P)
    opts.setdefault("recipe_replace", {}).update(
        lod1_extra=tuple(r.lod1_extra) + LOD1_GONE, lod2_extra=tuple(r.lod2_extra) + LOD2_GONE,
        texpass={**r.texpass, "drip_skip": look_parts.NO_DRIP},
        budget=dataclasses.replace(r.budget, lod0_cap=LOD0_CAP))
    return P
