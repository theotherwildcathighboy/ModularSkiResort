"""The "built" look of the ski school (lodge.py --school --look built).

The lot, the roofs, the bell tower, the colors, the yard, every prop place and the texture sheet stay as they are. What changes is
the use of the walls:

- Road side: the upper windows stand in groups, three beside the tower and two apart, not on one grid.
- Tower: slit windows climb with the stairs on both sides.
- Slope side: three wide hall windows between the braces, small ones at the ends. On the ground floor a door to the yard under
  an awning, a wide classroom window, and two small windows.

Frame: the building frame of recipes/school.py. The wall vents of the prefab hang at y 0.6, 4.4, 8.2 and 12.0 (z 5.8), its yard
lights at y -4.75 and 7.85 (z 3.7): no window comes near them.
"""
import cs2_bldg as K
from cs2_bldg import WallRef, WinSpec

UPPER_FRONT_Y = (-6.75, -3.0, 4.85, 6.35, 7.85, 11.0, 13.7)
YARD_DOOR = ("yard", "-X", -7.0, 1.3, 1.1, 2.2)
SLITS = ((3.45, 3.95), (2.95, 5.30), (2.50, 6.75))       # (x, sill) on both sides of the tower
HALL = ((2.1, 1.9), (5.9, 1.9), (9.75, 1.9))             # (y, width) of the tall upper windows
SMALL_UP = (-6.0, -2.2, 13.2)
AWNING = (-0.45, 3.05)                                   # y0, y1
LOD1_GONE = ("awning_", "lanterncap_collar")
DRIP_SKIP = ("sill_twf",)                                # its strip ran over the rim of the tower sign


def budget(b):
    """LOD0 cap for the wide windows and the gutters."""
    import dataclasses
    return dataclasses.replace(b, lod0_cap=7700)


def _small(name, wall, u, sill, w6, h6, room):
    return K.window_bay(name, wall, u - w6 / 2, u + w6 / 2, WinSpec(w6, h6, sill, lights=3, rows=2), room=room)


def front(L, wall):
    P = []
    for k, y in enumerate(UPPER_FRONT_Y):
        P += _small(f"uff{k}", wall, y, 4.30, *L.WIN6, "upper")
    return P


def back(L, wall):
    """The slope side. u = -y on this wall."""
    P = []
    w6, h6 = L.WIN6
    _bw, bh, bs, _bl, br = L.BACK_UF_WIN
    for k, (y, w) in enumerate(HALL):
        P += K.window_bay(f"backu{k}", wall, -y - w / 2, -y + w / 2, WinSpec(w, bh, bs, lights=3, rows=br), room="back")
    for k, y in enumerate(SMALL_UP):
        P += _small(f"backs{k}", wall, -y, 4.30 if y < 0 else 5.0, w6, h6, "back")
    P += K.window_bay("backclass", wall, -9.9, -5.1, WinSpec(4.8, 1.75, 0.85, lights=4), room="back")
    for k, y in enumerate((-6.3, 13.0)):
        P += _small(f"backg{k}", wall, -y, 0.90, w6, h6, "back")
    # one light on each side of the yard door
    for k, y in enumerate((0.1, 2.5)):
        P += K.window_bay(f"backd{k}", wall, -y - 0.3, -y + 0.3, WinSpec(0.6, 1.75, 0.55, lights=1), room="back")
    return P


def awning(plane):
    """A sheet roof on two struts over the yard door."""
    y0, y1 = AWNING
    ym = 0.5 * (y0 + y1)
    P = K._single("awning_yard", lambda g: K._beam_into(g, (plane - 0.01, ym, 3.02), (plane - 1.35, ym, 2.72), y1 - y0, 0.09),
                  "metal_roof")
    return P + K._single("awning_struts", lambda g: [K._beam_into(g, (plane - 0.01, y, 2.28), (plane - 0.98, y, 2.76), 0.08, 0.10)
                                                     for y in (y0 + 0.18, y1 - 0.18)], "trim_white")


def collar(L):
    """A cone round the foot of the belfry's spire, over the tips of the four hip flashings."""
    (cx, cy), (_z0, z1, ch) = L.TC, L.CORNICE
    apex = z1 + ch * 0.4663076581549986
    return K._single("lanterncap_collar", lambda g: g.cyl((cx, cy, apex - 0.10), (cx, cy, apex + 0.16), 0.25, 8, r1=0.075, cap0=False, cap1=False),
                     "metal_roof")


def gutters(L):
    """Gutters on the low eave, left and right of the tower. A pipe at each end runs to the flat roof and on to grade."""
    x = L.UF[1] + L.OV_FRONT + 0.06
    z = L.roof_top(x - 0.06) - 0.05
    ya, yb, ta, tb = L.GF[2], L.GF[3], L.TW[2], L.TW[3]
    P = []
    for tag, y0, y1, y in (("S", ya - L.OV_RAKE, ta - 0.02, ya + 0.70), ("N", tb + 0.02, yb + L.OV_RAKE, yb - 0.70)):
        P += K.gutter(f"uf{tag}", (x, y0), (x, y1), z)
        P += K.downspout(f"uf{tag}", L.UF[1] + 0.10, y, z, "+X", wall_gap=L.OV_FRONT + 0.06 - 0.10, z_bottom=L.ROOF_GF_Z + 0.05, ledge_drain=True)
    return [(o, "trim_white") for o, _ in P]


def slits(L, south, north):
    P = []
    for k, (x, sill) in enumerate(SLITS):
        for tag, wall, u in (("s", south, x), ("n", north, -x)):
            P += K.window_bay(f"slit{tag}{k}", wall, u - 0.15, u + 0.15, WinSpec(0.30, 0.90, sill, lights=1), room="tower",
                              sill_board=False, head_board=False)
    return P
