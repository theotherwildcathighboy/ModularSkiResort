"""The "built" look of the grand lodge (lodge.py --recipe L5 --look built).

The lot, the massing, the roofs, the hall, the plaza, the pools and every place that carries a prop stay as they are. What
changes is the facade, which was one window on one grid:

- The walls keep the walnut siding of the released model, so the building keeps its color.
- Windows by room: a wide living room window, a small bath window, a balcony stack. The grid is gone.
- A small roof between the third and the fourth floor, and a floor board where there is none, break the four-story wall.
- Dormers in groups: a wide one over each balcony stack, a pair beside the hall.
- Clock tower: stair windows. Side chimneys: a steel hat on legs, so that not all stacks are alike.

Every function takes `L`, the names of recipes/l5_swanky_bottom.py. Frame: that recipe's authoring frame before its shift.
"""
import dataclasses

from cs2_bldg import WallRef, WinSpec
import cs2_bldg as K

PLANK = "timber_lap"                # underside of the small roof
PENT_OUT, PENT_TOP, PENT_EDGE, PENT_SOFFIT = 0.95, 11.38, 10.76, 10.54
KNEE_OUT, KNEE_DROP, KNEE_T = 0.74, 0.80, 0.16       # knee brackets under the small roof
STACK_Y = 31.4                     # balcony stack on the road face
STACK_X = -25.0                    # balcony stack on the outer wing faces
PIPE = 0.8                         # the floor board stops this far before a corner with a drainpipe
SUITE = WinSpec(2.6, 2.0, 0.7, lights=3)
PAIR = WinSpec(1.7, 1.8, 0.8, lights=2)
BATH = WinSpec(0.9, 1.35, 1.2, lights=1)

LOD0_CAP = 35200
LOD1_GONE = ("chimhat_", "rake_dormer")
LOD2_GONE = ("chimhat_", "trim_floor", "fascia_pent", "soffit_pent", "poolcope_", "poolcap_", "poolwall_")


def _at(L, name, side, plane, s, win, floor):
    return L.window_at(name, side, plane, s, WinSpec(win.w, win.h, floor + win.sill, lights=win.lights))


def _stack(L, name, side, plane, s, near, far):
    """Doors and balconies over each other, with one window on each side: (offset, WinSpec)."""
    P = []
    wall = WallRef(side, plane)
    u0, u1 = L._u(side, s - 1.7, s + 1.7)
    for fl, zf in L.UPPER:
        belt = zf == L.Z_F[1]                  # the door on the belt floor stands on the belt
        P += L.window_at(f"{name}d{fl}", side, plane, s, WinSpec(1.6, 2.22 if belt else 2.3, zf + (0.20 if belt else 0.12), lights=2))
        P += L.balcony_lite(f"{name}{fl}", wall, u0, u1, zf + 0.10, struts=False)
        for j, (d, win) in enumerate((near, far)):
            P += _at(L, f"{name}w{fl}{j}", side, plane, s + d, win, zf)
    return P + L.balcony_posts(name, wall, u0, u1, L.UPPER)


def _pent(L, name, side, plane, a, b, knees):
    """The small roof over the third floor: a slate slab on a boarded wedge with a flat soffit, on glulam knee brackets at the
    places `knees` along the wall (between the windows)."""
    wall = WallRef(side, plane)
    u0, u1 = L._u(side, a, b)
    n, t = K._SIDES[side]
    up = K.Vector((0.0, 0.0, 1.0))
    slope = (up * PENT_OUT + n * (PENT_TOP - PENT_EDGE)).normalized()

    def pt(u, d, z):
        return K.wall_point(wall, u, z, d)

    def slab(g):
        top, low = [(0.0, PENT_TOP), (PENT_OUT, PENT_EDGE)], [(0.0, PENT_TOP - 0.09), (PENT_OUT, PENT_EDGE - 0.09)]
        g.poly([pt(u0, *top[0]), pt(u1, *top[0]), pt(u1, *top[1]), pt(u0, *top[1])], slope)
        g.poly([pt(u0, *low[1]), pt(u1, *low[1]), pt(u1, *top[1]), pt(u0, *top[1])], n)
        for u, sg in ((u0, -1.0), (u1, 1.0)):
            g.poly([pt(u, *top[0]), pt(u, *top[1]), pt(u, *low[1]), pt(u, *low[0])], t * sg)

    d, z0, z1 = PENT_OUT - 0.07, PENT_SOFFIT, PENT_EDGE - 0.05
    zw = PENT_TOP - 0.09

    def wedge(g):
        g.poly([pt(u0, 0.0, z0), pt(u1, 0.0, z0), pt(u1, d, z0), pt(u0, d, z0)], -up)
        for u, sg in ((u0 + 0.02, -1.0), (u1 - 0.02, 1.0)):
            g.poly([pt(u, 0.0, z0), pt(u, d, z0), pt(u, d, z1), pt(u, 0.0, zw)], t * sg)

    def board(g):
        g.poly([pt(u0, d, z0), pt(u1, d, z0), pt(u1, d, z1), pt(u0, d, z1)], n)
    P = (K._single(f"roof_pent{name}", slab, "lux_slate") + K._single(f"soffit_pent{name}", wedge, PLANK)
         + K._single(f"fascia_pent{name}", board, "lux_trim"))
    for k, s in enumerate(knees):
        u, _u1 = L._u(side, s, s)
        P += K.bracket(f"pent{name}{k}", pt(u, 0.0, z0 - KNEE_T / 2), side, span=KNEE_OUT, drop=KNEE_DROP, t=KNEE_T, mat="lux_glulam")
    return P


def road_face(L):
    """The road face beside the hall and at its ends."""
    P = []
    x = L.M_X1
    for tag, sg in (("a", -1.0), ("b", 1.0)):
        for fl, zf in L.UPPER:
            P += _at(L, f"mr{tag}s{fl}", "+X", x, sg * 13.6, SUITE, zf)
            P += _at(L, f"mr{tag}b{fl}", "+X", x, sg * 18.6, BATH, zf)
        P += _stack(L, f"mrb{tag}", "+X", x, sg * STACK_Y, (-sg * 3.05, BATH), (sg * 2.95, PAIR))
        P += _pent(L, f"m{tag}", "+X", x, *sorted((sg * 10.6, sg * 20.95)), knees=[sg * s for s in (11.1, 16.5, 20.45)])
    return P


def court_face(L):
    """The middle of the courtyard face: one wide window per floor over the terrace door."""
    P = []
    for fl, zf in L.UPPER:
        P += _at(L, f"mcs{fl}", "-X", L.M_X0, 0.0, SUITE, zf)
    return P


def wing_faces(L, tag, cside, cplane, oside, oplane):
    """Courtyard face: a wide and a double window beside the gable bay. Outer face: balconies, then the chimney, then rooms."""
    P = []
    for fl, zf in L.UPPER:
        P += _at(L, f"wc{tag}s{fl}", cside, cplane, -25.8, SUITE, zf)
        P += _at(L, f"wc{tag}p{fl}", cside, cplane, -11.4, PAIR, zf)
        P += _at(L, f"wo{tag}s{fl}", oside, oplane, -13.8, SUITE, zf)
        P += _at(L, f"wo{tag}b{fl}", oside, oplane, -10.2, BATH, zf)
    P += _stack(L, f"wob{tag}", oside, oplane, STACK_X, (-3.1, BATH), (3.0, PAIR))
    for j, x in enumerate((-28.1, STACK_X, -14.6, -10.6)):
        P += L.window_column(f"wo{tag}{j}", oside, oplane, x, (), gf=True)
    return P + _pent(L, f"w{tag}", oside, oplane, -17.1, -8.1, knees=(-16.6, -11.6, -8.6))


def dormers(L, mspec, wspecs):
    """(roof, side, place along the ridge, width, WinSpec) of every dormer. The courtyard ones keep their places: vents stand
    between them."""
    small, wide = WinSpec(1.3, 1.2, 0.25, lights=2), WinSpec(2.3, 1.3, 0.25, lights=3)
    out = [(mspec, "+X", -STACK_Y, 3.6, wide), (mspec, "+X", -17.3, 2.2, small), (mspec, "+X", -13.9, 2.2, small),
           (mspec, "+X", 17.6, 3.6, wide), (mspec, "+X", STACK_Y, 3.6, wide)]
    out += [(mspec, "-X", y, 2.4, small) for y in (-8.0, 0.0, 8.0)]
    for tag, _y0, y1 in L.WINGS:
        inner, outer = ("+Y", "-Y") if y1 < 0 else ("-Y", "+Y")
        out += [(wspecs[tag], inner, -26.5, 2.4, small), (wspecs[tag], inner, -11.5, 2.4, small),
                (wspecs[tag], outer, STACK_X, 3.6, wide)]
    return out


def _floor_board(L):
    """A board at the fourth floor where no small roof runs, on M and on the wings."""
    z0, z1, t = L.Z_F[3] - 0.10, L.Z_F[3] + 0.09, 0.07
    out = []

    def on_x(x, ya, yb, sg):
        a, b = sorted((x, x + t * sg))
        out.append(((a, ya, z0), (b, yb, z1), ("-X" if sg > 0 else "+X",)))

    def on_y(y, xa, xb, sg):
        a, b = sorted((y, y + t * sg))
        out.append(((xa, a, z0), (xb, b, z1), ("-Y" if sg > 0 else "+Y",)))
    g = L.XG_HALF
    for sg in (-1.0, 1.0):
        on_x(L.M_X1, *sorted((sg * (24.0 + g), sg * 36.0)), 1.0)
        on_x(L.M_X0, *sorted((sg * (16.0 - g), 0.0)), -1.0)
        on_y(sg * 36.0, L.M_X0, L.M_X1 - PIPE, sg)
    for _tag, y0, y1 in L.WINGS:
        on_x(L.W_X0, y0, y1, -1.0)
        c, o = (y1, y0) if y1 < 0 else (y0, y1)
        sg = 1.0 if y1 < 0 else -1.0
        on_y(c, L.W_X0 + PIPE, L.XG_WING - g, sg)
        on_y(c, L.XG_WING + g, L.M_X0, sg)
        on_y(o, L.W_X0 + PIPE, -20.7, -sg)
    return K.boxes_part("trim_floor", out, "lux_trim")


def _tower(L):
    """Stair windows on the two open sides of the shaft, one below and one above its belt."""
    P = []
    cx, cy = L.CT_C
    lo, hi = _bounds_of(L, "tower_ctshaft")
    hs = 0.5 * (hi[0] - lo[0])
    for side, plane, s, tag in (("+X", cx + hs, cy, "x"), ("+Y", cy + hs, cx, "y")):
        for k, z in enumerate((8.55, 13.15)):
            P += L.window_at(f"ctw{tag}{k}", side, plane, s, WinSpec(0.8, 1.7, z, lights=1))
    return P


_PARTS = []
BANNER_FOOT = 1.45
LOD2_TRIS = 796                     # the merged far panes (far_panes.py) pay for a body that keeps its chimneys


def _bounds_of(L, name):
    return L.parts_bounds(_PARTS, (name,))


def _hats(L):
    """A steel hat on four legs over the three stacks that carry no pots."""
    P = []
    for nm in ("hx", "ws", "wn"):
        lo, hi = _bounds_of(L, f"chimcap_{nm}")
        x0, y0, x1, y1, z = lo[0] + 0.12, lo[1] + 0.12, hi[0] - 0.12, hi[1] - 0.12, hi[2]
        legs = [((x, y, z), (x + 0.12, y + 0.12, z + 0.62), ("-Z", "+Z")) for x in (x0, x1 - 0.12) for y in (y0, y1 - 0.12)]
        P += K.boxes_part(f"chimhat_{nm}", legs + [((x0 - 0.22, y0 - 0.22, z + 0.60), (x1 + 0.22, y1 + 0.22, z + 0.70), ())], "metal_roof")
    return P


def _collar(L):
    """A cone at the foot of the tower's spire: it covers the tips of the four hip flashings."""
    lo, hi = _bounds_of(L, "tower_ctfin")
    x, y = 0.5 * (lo[0] + hi[0]), 0.5 * (lo[1] + hi[1])
    return K._single("tower_ctcollar", lambda g: g.cyl((x, y, lo[2] - 0.10), (x, y, lo[2] + 0.34), 0.34, 8, r1=0.10, cap0=False, cap1=False),
                     "metal_roof")


def _lift_banners(L):
    """The banners at the hall's piers end above the stone ledge that runs into them."""
    for o, _ in _PARTS:
        if o.name.startswith("banner_h"):
            for v in o.data.vertices:
                if v.co.z < 1.0:
                    v.co.z = BANNER_FOOT


def finish(L, parts, recipe, opts):
    """Floor board, tower and chimneys. The recipe fields that follow go to opts["recipe_replace"]."""
    _PARTS[:] = parts
    _lift_banners(L)
    parts = parts + _floor_board(L) + _hats(L) + _collar(L) + (_tower(L) if opts.get("tower", True) else [])
    opts["recipe_replace"] = {"budget": dataclasses.replace(recipe.budget, lod0_cap=LOD0_CAP, lod2=LOD2_TRIS),
                              "lod1_extra": tuple(recipe.lod1_extra) + LOD1_GONE, "lod2_extra": tuple(recipe.lod2_extra) + LOD2_GONE}
    _PARTS.clear()
    return parts
