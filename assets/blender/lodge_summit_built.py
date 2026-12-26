"""The "built" look of the summit lodge (lodge.py --recipe L4 --look built).

The glass dining room, the terrace, the plinth, the porch, both roofs, every door and every prop place stay as they are.
rework() changes the walls of the arrival block:

- Windows by room: a wide lounge window and a stair light beside the porch, wide guest room windows above, narrow ones
  between them. The same window on every side is gone.
- The free gable gets a timber truss under the overhang, attic lights behind it and a wide window per floor. The gable
  with the chimney gets purlins.

Frame: the authoring frame of recipes/l4_swanky_top.py (forecourt at +X, terrace at -X, Z up).
"""
import math
import re

import cs2_bldg as K
import look_parts
from cs2_bldg import WallRef, WinSpec

LOD1_GONE = ("purlin_", "rake_dormer")
LOD2_GONE = ("truss_ugab", "pier_plinth")

#: released windows that go. The porch, the balcony and the doors keep their parts
KIT = K.KIT2_PARTS + ("win_", "cmull_", "ctran_")
GONE = re.compile(r"_(ug\d|uf\d|ul\d|ub\d|ubf[02]|ue[sn]\d\d)")


def _keep(parts):
    return look_parts.drop(parts, lambda n: n.startswith(KIT) and not n.startswith("win_uentry_") and GONE.search(n))


def _win(tag, wall, u, w, h, sill, lights, room):
    return K.window_bay(tag, wall, u - w / 2, u + w / 2, WinSpec(w, h, sill, lights=lights), room=room)


def _windows(L):
    P = []
    g, f, t = L.Z_ARRIVAL, L.Z_LOUNGE, L.Z_DECK
    front, back = WallRef("+X", L.U_X1), WallRef("-X", L.U_X0)
    south, north = WallRef("-Y", L.U_Y0), WallRef("+Y", L.U_Y1)
    # forecourt side: the quoins reach 0.9 m in from each corner, the porch roof covers y -6.4 to 1.4
    P += _win("rg0", front, -11.0, 4.6, 2.1, g + 0.8, 4, "ugf00")
    P += _win("rg1", front, 3.6, 2.6, 2.1, g + 0.8, 3, "ugf10")
    P += _win("rg2", front, 6.7, 0.9, 1.4, g + 1.5, 1, "ugf11")
    P += _win("rf0", front, -11.0, 3.6, 1.45, f + 0.85, 3, "uff0")
    P += _win("rf1", front, -7.4, 0.9, 1.1, f + 1.2, 1, "uff1")
    P += _win("rf2", front, 5.0, 3.6, 1.45, f + 0.85, 3, "uff0")
    P += _win("rf3", front, 1.7, 0.9, 1.1, f + 1.2, 1, "uff1")
    # terrace side: the balcony brackets stand at y 0.7, 5.0 and 8.3, the balcony door at y 4.5
    P += _win("tl0", back, -2.85, 2.8, 1.5, t + 0.65, 3, "ulow")
    P += _win("tl1", back, -7.0, 0.9, 1.0, t + 1.15, 1, "ulow")
    P += _win("tg0", back, -2.85, 2.8, 2.0, g + 0.9, 3, "ubgf")
    P += _win("tg1", back, -6.7, 1.7, 2.0, g + 0.9, 2, "ubgf")
    P += _win("tf0", back, -2.1, 2.3, 1.5, f + 0.85, 3, "ubf1")
    P += _win("tf1", back, -7.0, 1.4, 1.5, f + 0.85, 2, "ubf1")
    # chimney gable: the stack stands at x 6.4 to 9.6
    P += _win("sg0", south, 4.2, 2.5, 2.0, g + 0.9, 3, "ues0")
    P += _win("sg1", south, 11.6, 1.0, 1.5, g + 1.4, 1, "ues0")
    P += _win("sf0", south, 4.2, 1.7, 1.45, f + 0.85, 2, "ues1")
    P += _win("sf1", south, 11.6, 1.7, 1.45, f + 0.85, 2, "ues1")
    # free gable
    P += _win("ng0", north, -6.2, 3.8, 2.0, g + 0.9, 4, "uen0")
    P += _win("ng1", north, -10.9, 1.0, 1.5, g + 1.4, 1, "uen0")
    P += _win("nf0", north, -L.U_RIDGE_X, 3.8, 1.45, f + 0.85, 4, "uen1")
    for k, s in enumerate((-1, 1)):
        P += _win(f"na{k}", north, -L.U_RIDGE_X + s * 0.95, 1.1, 1.6, L.U_EAVE + 0.75, 1, "uen1")
    return P


def _gables(L):
    P = []
    under = 0.15 * math.sqrt(2.0)                # half of the 0.30 m slab at 45 degrees
    P += K.truss_kingpost("ugab", WallRef("+Y", L.U_Y1, -L.U_X1, -L.U_X0), L.U_X1 - L.U_X0, L.U_EAVE - under - 0.24, 45.0,
                          member=0.30, braces="frame", d=0.85, frame=(2.0, 3.0), mat="lux_glulam")
    boxes = []
    for dx in (-5.4, -3.3, 3.3, 5.4):
        zt = L.U_EAVE + 0.5 * (L.U_X1 - L.U_X0) - abs(dx) - under - 0.12
        boxes.append(((L.U_RIDGE_X + dx - 0.12, L.U_Y0 - 1.10, zt - 0.28), (L.U_RIDGE_X + dx + 0.12, L.U_Y0, zt)))
    return P + K.boxes_part("purlin_us", boxes, "lux_glulam")


def rework(parts, L, opts):
    """The released parts -> the parts of this look. Changed recipe fields go to opts["recipe_replace"]."""
    r = L.RECIPE
    opts.setdefault("recipe_replace", {}).update(
        lod1_extra=tuple(r.lod1_extra) + LOD1_GONE, lod2_extra=tuple(r.lod2_extra) + LOD2_GONE,
        texpass={**r.texpass, "drip_skip": look_parts.NO_DRIP})
    return _keep(parts) + _windows(L) + _gables(L)
