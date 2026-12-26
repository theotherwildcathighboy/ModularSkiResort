"""The "built" look of the snowmaking pump house (lodge.py --recipe pumphouse --look built).

The lot, the walls, the service door, the four pump bays with their flanges and the prop places stay as they are. What changes:

- One wide air intake over two bays and a small one beside it, in place of four equal ones. The bay numbers are small signs
  beside the pipes.
- The water main leaves through the west wall, turns down over a concrete block and carries a valve with a hand wheel.
- A sheet metal roof with a ridge vent.
- Back wall: one window band for the control room and a single window.

Frame: the authoring frame of recipes/operations.py (yard at +X, Z up).
"""
import dataclasses
import math

from mathutils import Vector

import cs2_bldg as K
import look_parts
from cs2_bldg import WallRef, WinSpec

INTAKES = ((-1.86, 1.22, 2.30, 3.22, 7), (3.65, 4.75, 2.50, 3.12, 5))   # (y0, y1, z0, z1, blades)
NUMBER = (-0.62, 2.02, 0.32)                                           # u from the bay center, center z, diameter
MAIN_X, MAIN_Z, MAIN_R = 0.90, 1.55, 0.21
MAIN_OUT = 0.95                                                         # main pipe center in front of the west wall
VENT_Y = (-1.9, 1.9)                                                    # ridge vent
LOD0_CAP = 3050
GROUND = ("wall_pump", "block_main")
LOD1_GONE = ("main_wheel", "main_bolt", "flange_main")
LOD2_GONE = ("main_stem", "main_wheel", "flange_main", "ridgevent_slats")


def front(L, wall):
    P = []
    for k, (a, b, z0, z1, n) in enumerate(INTAKES):
        P += L.louver(K, f"pump{k}", wall, a, b, z0, z1, blades=n)
    for k, yb in enumerate(L.PUMP_BAYS):
        P += L.number_plate(K, f"pump{k + 1}", wall, k + 1, yb + NUMBER[0], NUMBER[1], NUMBER[2])
    return P


def door_seam(L, wall):
    """The dark joint between the two leaves of the service door."""
    y, _w, h = L.PUMP_DOOR
    return K.wall_boxes("door_pump_seam", wall, [(y - 0.012, y + 0.012, L.FLOOR_Z + 0.03, L.FLOOR_Z + h - 0.02, 0.0, 0.026)], "ski_black")


def back(L, wall):
    P = K.window_bay("bc", wall, -3.05, -0.35, WinSpec(2.70, 0.85, 2.15, lights=4), room="pump")
    return P + K.window_bay("bs", wall, 3.75, 4.65, WinSpec(0.90, 0.85, 2.15, lights=1), room="pump")


def main_pipe(L, C):
    """The water main: wall flange, a run out of the wall, a bend, a valve and the run into the block."""
    x, z, r, y0 = MAIN_X, MAIN_Z, MAIN_R, L.PY[0]
    y1 = y0 - MAIN_OUT
    d, seg = 0.24, 12
    # one pipe in three runs: neighbors share the ring on the miter plane, so the bend stays closed
    m = 1.0 / math.cos(math.radians(22.5))
    up = [(0.0, 1.0), (-m * math.sin(math.radians(22.5)), m * math.cos(math.radians(22.5))),
          (-m * math.sin(math.radians(67.5)), m * math.cos(math.radians(67.5))), (-1.0, 0.0)]
    at = [(y0, z), (y1 + d, z), (y1, z - d), (y1, 0.40)]

    def ring(i, k):
        a = 2.0 * math.pi * k / seg
        return Vector((x + r * math.cos(a), at[i][0] + r * math.sin(a) * up[i][0], at[i][1] + r * math.sin(a) * up[i][1]))

    P = []
    for i, tag in enumerate(("wall", "bend", "drop")):
        def run(g, i=i):
            mid = Vector((x, 0.5 * (at[i][0] + at[i + 1][0]), 0.5 * (at[i][1] + at[i + 1][1])))
            for k in range(seg):
                q = [ring(i, k), ring(i, k + 1), ring(i + 1, k + 1), ring(i + 1, k)]
                g.poly(q, sum(q, Vector()) / 4.0 - mid)
        P += K._single(f"main_{tag}", run, "trim")
    P += C.cyl_part("flange_mainw", (x, y0, z), (x, y0 - 0.06, z), r + 0.11, "galv", segs=seg, cap0=False)
    for k, zf in enumerate((1.02, 0.56)):
        P += C.cyl_part(f"flange_main{k}", (x, y1, zf - 0.035), (x, y1, zf + 0.035), r + 0.10, "galv", segs=seg)
    P += C.cyl_part("main_stem", (x, y1 - r + 0.02, 0.79), (x, y1 - r - 0.24, 0.79), 0.045, "ski_black", segs=6, cap0=False)
    P += C.cyl_part("main_wheel", (x, y1 - r - 0.17, 0.79), (x, y1 - r - 0.21, 0.79), 0.19, "safety_yellow", segs=12)
    P += K.box_part("block_main", (x - 0.45, y1 - 0.42, 0.0), (x + 0.45, y1 + 0.42, 0.40), "concrete", drop=("-Z",), ground=True)
    return P


def ridge_vent(L):
    """A low louvered box that sits astride the ridge, with its own small gable."""
    t = math.tan(math.radians(L.PUMP_PITCH))
    xc = 0.5 * (L.PX[0] + L.PX[1])
    zr = L.PUMP_EAVE + t * 0.5 * (L.PX[1] - L.PX[0]) + L.pump_half()
    a, b = VENT_Y
    w, z0, z1 = 0.42, zr - t * 0.42 - 0.06, zr + 0.42
    P = K.box_part("ridgevent_body", (xc - w, a, z0), (xc + w, b, z1), "ski_black", drop=("-Z", "+Z"))

    def slats(g):
        for sg in (-1.0, 1.0):
            x = xc + sg * w
            for k in range(3):
                za = z1 - 0.04 - 0.19 * k
                g.poly([(x + sg * 0.09, a, za - 0.13), (x + sg * 0.09, b, za - 0.13), (x + sg * 0.01, b, za), (x + sg * 0.01, a, za)],
                       (sg, 0.0, 0.8))
    P += K._single("ridgevent_slats", slats, "galv")

    def gables(g):                       # closes the ends between the box and its little roof
        rise = t * (w + 0.22) - 0.03
        for y, n in ((a, -1.0), (b, 1.0)):
            g.poly([(xc - w, y, z1), (xc + w, y, z1), (xc + w, y, z1 - 0.03 + t * 0.22), (xc, y, z1 + rise), (xc - w, y, z1 - 0.03 + t * 0.22)],
                   (0.0, n, 0.0))
    P += K._single("ridgevent_gables", gables, "ski_black")
    for sg, tag in ((-1.0, "a"), (1.0, "b")):
        P += K.roof_slab(f"vent{tag}", "Y", a - 0.14 + 0.004 * (sg > 0), b + 0.14 - 0.004 * (sg > 0), xc + sg * (w + 0.22), z1 - 0.03, xc, z1 - 0.03 + t * (w + 0.22),
                         thick=0.07, mat="metal_roof", prefix="ridgevent_")
    return P


def rework_fields(opts, r):
    opts.setdefault("recipe_replace", {}).update(
        budget=dataclasses.replace(r.budget, lod0_cap=LOD0_CAP),
        texpass={**r.texpass, "drip_skip": look_parts.NO_DRIP},
        ground_prefixes=GROUND, lod1_extra=tuple(r.lod1_extra) + LOD1_GONE, lod2_extra=tuple(r.lod2_extra) + LOD2_GONE)
