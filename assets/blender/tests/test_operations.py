"""
test_operations.py - gates for the grooming shed, the snowmaking pump house (recipes/operations.py) and the pump riser
(pump_riser.py), version 1.2.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/tests/test_operations.py

The buildings are complete only with the props that code adds later, so most checks are about how the two fit together:
  O1  roofs: the shed has one metal slope that falls to the back, away from the doors, and no ridge. The pump house has a
      slate gable.
  O2  doors: 4 bay doors + 2 walk doors on the shed, the double door on the pump house. Each has a pull bar, lever or knob,
      and each bay door a lock and a kick plate.
  O3  numbers: 1 to 4 from left to right for a viewer in front, digits not mirrored.
  O4  snowcats: at the 4 anchors the machine (groomer.py size) stands inside the lot, clear of the building, of every prop
      and of its neighbors.
  O5  bay lamps: the plate of the vanilla lamp touches the front wall and the lamp is clear of every other part.
  O6  risers: both flanges enclose the capped flanges of the building, the riser is clear of every other part, inside the
      lot and clear of the door and of the ground props. The riser's own lamp is clear too.
  O7  riser mesh: at most 420 tris, starts at grade, nothing behind the wall line, the hand wheel on the slot 2 zone.
  O8  budgets: blockout LOD0 under the cap with room for the tile cuts.
  O9  the plain blockout (no kit flags, as test_lodge_contracts builds it) passes the build checks too.
  O10 lit rooms (--glass win): the atlas has no cold tile, and no room picture is stretched. The importer lays one square
      picture over all windows of a room (cs2_winmap.room_uvs), so a room is about as wide as its floor is high.
Each audit also runs on a broken input (NEG) and must fail there. Exit 1 on the first failure.
"""

import json
import math
import os
import sys
import traceback

import bpy

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
import bldg_recipes as R     # noqa: E402
import cs2_bldg as K         # noqa: E402
import cs2_winmap as W       # noqa: E402
import groomer as G          # noqa: E402
import lodge                 # noqa: E402
import pump_riser            # noqa: E402
import snow_props as SP      # noqa: E402

KIT = ["--window-kit", "v2", "--door-kit", "v2", "--fittings", "v1", "--structure", "v1", "--ridge", "v2", "--flags", "v2"]
CHECKS = []
BOUNDS = json.load(open(os.path.join(HERE, "subobj_bounds.json"), encoding="utf-8"))
BOUNDS = BOUNDS.get("props", BOUNDS)
GROUND = ("pad_",)
SLOPED = ("roof_", "soffit_", "rake_")
EPS = 1e-4


def ok(msg):
    CHECKS.append(msg)
    print(f"ok {msg}")


def raises(fn, what):
    try:
        fn()
    except AssertionError:
        return
    raise RuntimeError(f"NEG {what}: the audit did not fail")


# ---------------------------------------------------------------- geometry
def bbox(o):
    vs = [o.matrix_world @ v.co for v in o.data.vertices]
    return tuple(min(v[i] for v in vs) for i in range(3)), tuple(max(v[i] for v in vs) for i in range(3))


def shells(o):
    """Bounding boxes of the loose shells of a part (a joined part such as the stone base is no single box)."""
    me = o.data
    root = list(range(len(me.vertices)))

    def find(a):
        while root[a] != a:
            root[a] = root[root[a]]
            a = root[a]
        return a
    for p in me.polygons:
        a = find(p.vertices[0])
        for v in p.vertices[1:]:
            root[find(v)] = a
    out = {}
    for v in me.vertices:
        c = o.matrix_world @ v.co
        lo, hi = out.setdefault(find(v.index), ([1e9] * 3, [-1e9] * 3))
        for i in range(3):
            lo[i], hi[i] = min(lo[i], c[i]), max(hi[i], c[i])
    return list(out.values())


def hit(a, b, gap=0.0):
    """True when box a grown by `gap` overlaps box b by more than EPS."""
    return all(a[0][i] - gap < b[1][i] - EPS and b[0][i] < a[1][i] + gap - EPS for i in range(3))


def prop_box(row):
    """Authoring-frame box of a sub-object row (game local (x, y, z) = authoring (y, z, x))."""
    prefab, guid, (gx, gy, gz), q, _parent = row
    lo, hi = BOUNDS[guid]["bounds"]
    yaw = 2.0 * math.atan2(q[1], q[3])
    pts = []
    for x in (lo[0], hi[0]):
        for y in (lo[1], hi[1]):
            for z in (lo[2], hi[2]):
                rx = x * math.cos(yaw) + z * math.sin(yaw)
                rz = -x * math.sin(yaw) + z * math.cos(yaw)
                pts.append((gz + rz, gx + rx, gy + y))
    return tuple(min(p[i] for p in pts) for i in range(3)), tuple(max(p[i] for p in pts) for i in range(3))


def in_lot(box, lot, margin=0.0):
    hx, hy = 4.0 * lot[1], 4.0 * lot[0]
    return (box[0][0] >= -hx + margin and box[1][0] <= hx - margin
            and box[0][1] >= -hy + margin and box[1][1] <= hy - margin)


# ---------------------------------------------------------------- audits (called with the real and with broken inputs)
def audit_cats(anchors, parts, rows, lot):
    boxes = [((x, y - G.TILLER_Y, 0.0), (x + G.OVERALL_L, y + G.TILLER_Y, 3.03)) for x, y, _z in anchors]
    for k, b in enumerate(boxes):
        assert in_lot(b, lot, 0.25), f"snowcat {k}: box {b} leaves the lot"
        for o, _m in parts:
            if o.name.startswith(GROUND):
                continue
            for s in shells(o):
                assert not hit(b, s, 0.30), f"snowcat {k}: under 0.30 m to {o.name} {s}"
        for r in rows:
            assert not hit(b, prop_box(r), 0.20), f"snowcat {k}: under 0.20 m to {r[0]}"
        for j in range(k):
            assert not hit(b, boxes[j], 0.90), f"snowcats {j} and {k} stand under 0.90 m apart"
    return boxes


def audit_lamp(name, at, prop, parts, wall_x, ceiling, own=()):
    assert abs(at[0] - wall_x) <= 0.02, f"{name}: the plate is {abs(at[0] - wall_x):.3f} m off the wall"
    row = prop + ((at[1], at[2], at[0]), (0.0, 0.0, 0.0, 1.0), 0)
    lo, hi = prop_box(row)
    b = ((max(lo[0], wall_x + 0.005), lo[1], lo[2]), hi)
    under = min(ceiling(wall_x), ceiling(hi[0]))
    assert hi[2] < under - 0.05, f"{name}: the lamp top {hi[2]:.2f} m reaches the roof slab at {under:.2f} m"
    for o, _m in parts:
        if o.name.startswith(own + SLOPED):              # a sloped part is no box: `ceiling` covers it
            continue
        for s in shells(o):
            assert not hit(b, s, 0.02), f"{name}: the lamp touches {o.name} {s}"
    return b


def audit_risers(anchors, parts, rows, lot, stats, flange_r):
    pipes = {o.name: bbox(o) for o, _m in parts if o.name.startswith("pipe_")}
    px, pz = pump_riser.recipe_numbers()
    out = []
    for k, (x, y, _z) in enumerate(anchors):
        blind, wall = pipes[f"pipe_blind{k}"], pipes[f"pipe_wall{k}"]
        r_blind = 0.5 * (blind[1][1] - blind[0][1])
        r_wall = 0.5 * (wall[1][1] - wall[0][1])
        # the flange is an 8-gon with a corner at 22.5 deg: its flat sides are the nearest points
        flat = flange_r * math.cos(math.pi / pump_riser.SEG)
        assert flat > r_blind + 0.005 and flat > r_wall + 0.005, f"riser {k}: flange {flat:.3f} m does not cover the cap"
        assert abs(0.5 * (blind[0][0] + blind[1][0]) - (x + px)) < 0.002, f"riser {k}: off the capped flange"
        assert abs(0.5 * (wall[0][2] + wall[1][2]) - pz) < 0.002, f"riser {k}: off the wall flange"
        assert 0.12 < blind[0][2] and blind[1][2] < 0.25, f"riser {k}: blind flange {blind} outside the riser's flange"
        b = ((x + 0.0, y - 0.29, 0.0), (x + stats["hi_x"], y + 0.29, stats["hi_z"]))
        assert in_lot(b, lot, 0.25), f"riser {k}: leaves the lot"
        for o, _m in parts:
            if o.name.startswith(("pipe_", "capflange_", "wall_pump", "plinthcap_")):
                continue
            for s in shells(o):
                assert not hit(b, s, 0.0), f"riser {k}: touches {o.name} {s}"
        for r in rows:
            assert not hit(b, prop_box(r), 0.05), f"riser {k}: under 0.05 m to {r[0]}"
        # the pipe itself stays in front of the stone base and its cap
        cap = max(bbox(o)[1][0] for o, _m in parts if o.name == "plinthcap_pump")
        assert x + px - pump_riser.PIPE_R > cap + 0.02, f"riser {k}: the pipe cuts the stone cap at x {cap:.3f}"
        out.append(b)
    return out


# ---------------------------------------------------------------- run
def parts_of(key):
    lodge.clear_scene()
    rec = R.get_recipe(key)
    args = lodge.parse_args(["--recipe", key, "--letter", "A", "--blockout"] + KIT)
    opts = {"tower": True, "roof_windows": "win", "window_kit": lodge.window_kit_cfg(rec, args),
            "door_kit": lodge.door_kit_cfg(rec, args), "fittings": lodge.fittings_cfg(rec, args)}
    opts = {k: v for k, v in opts.items() if v is not None}
    parts = lodge.build_parts(rec, opts)
    return rec, parts, rec.builder.__globals__


def check_doors(names, doors, bays=()):
    for d in doors:
        hw = K.DOOR2_HARDWARE.get(d)
        assert hw and not isinstance(hw, str), f"door {d}: no hardware ({hw})"
        assert all(n in names for n in hw), f"door {d}: hardware {hw} not built"
    for b in bays:
        for part in ("pull", "lever", "kick"):
            assert f"door_{b}_{part}" in names, f"bay door {b}: no {part}"


def check_digits(parts, tag):
    objs = {o.name: o for o, _m in parts}
    ys = [sum(v.co.y for v in objs[f"sign_{tag}{n}d"].data.vertices)
          / len(objs[f"sign_{tag}{n}d"].data.vertices) for n in (1, 2, 3, 4)]
    assert ys == sorted(ys), f"{tag}: numbers run right to left for a viewer in front {ys}"
    o = objs[f"sign_{tag}4d"]
    tall = max(shells(o), key=lambda s: s[1][2] - s[0][2])
    lo, hi = bbox(o)
    assert tall[0][1] > 0.5 * (lo[1] + hi[1]), f"{tag}: the 4 is mirrored"


def audit_rooms(rec, parts, cells):
    """O10: the importer's rooms of the `win_` panes. cells = {room: (col, row)}. Returns (rooms, widest, narrowest)."""
    assert W.order_free_warm(rec.interior), f"{rec.key}: the {rec.interior} atlas has cold tiles"
    assert W.keyword_of(rec.asset) == rec.interior, f"{rec.key}: the importer reads {W.keyword_of(rec.asset)} from {rec.asset}"
    pos, nrm, uvs, tris = [], [], [], []
    for o, _m in parts:
        if not o.name.startswith("win_"):
            continue
        col, row = cells[K._room_of(o.name)]
        for p in o.data.polygons:
            n = o.matrix_world.to_3x3() @ p.normal
            if abs(n.z) > 0.9:
                continue
            b = len(pos)
            for v in p.vertices:                         # authoring (x, y, z) -> game (y, z, x)
                c = o.matrix_world @ o.data.vertices[v].co
                pos.append((c.y, c.z, c.x))
                nrm.append((n.y, n.z, n.x))
                uvs.append(((col + 0.5) / 5.0, (row + 0.5) / 5.0))
            tris += [(b, b + k, b + k + 1) for k in range(1, len(p.vertices) - 1)]
    rooms = W.predict_rooms(pos, nrm, uvs, tris)
    uv, size, _i = W.room_uvs(pos, tris, rooms)
    ratio = []
    for t, tri in enumerate(tris):
        q = [pos[i] for i in tri]
        lo, hi = min(range(3), key=lambda i: q[i][1]), max(range(3), key=lambda i: q[i][1])
        assert uv[t, hi, 1] > uv[t, lo, 1], f"{rec.key}: a room picture is upside down at {q[0]}"
        if max(max(c[i] for c in q) - min(c[i] for c in q) for i in (0, 2)) > 0.3:       # not the 0.2 m door lite
            ratio.append(size[t, 0] / size[t, 1])
    assert 0.6 <= min(ratio) and max(ratio) <= 1.6, f"{rec.key}: room picture {min(ratio):.2f} to {max(ratio):.2f} times as wide as high"
    return len(rooms), max(ratio), min(ratio)


def shed():
    rec, parts, g = parts_of("shed")
    names = {o.name for o, _m in parts}
    # O1
    roof = next(o for o, _m in parts if o.name == "roof_shed")
    top = max(roof.data.polygons, key=lambda p: p.area)
    pitch = math.degrees(math.acos(top.normal.z))
    assert dict((o.name, m) for o, m in parts)["roof_shed"].startswith("metal_roof")
    assert top.normal.x < -0.1 and abs(top.normal.y) < 1e-5 and 8.0 < pitch < 18.0, (tuple(top.normal), pitch)
    assert not [n for n in names if n.startswith("ridge_")] and "slate" not in {m for _o, m in parts}
    door_x = max(bbox(o)[1][0] for o, _m in parts if o.name.startswith("wall_shedbay"))
    assert door_x > 0.0 > g["SX"][0], "the doors are not on the high side"
    ok(f"O1 shed: one metal slope, {pitch:.1f} deg, falls to the back")
    check_doors(names, ("work", "yard"), [f"shedbay{k}" for k in range(4)])
    raises(lambda: check_doors(names - {"door_shedbay2_pull"}, ("work",), ["shedbay2"]), "O2 a bay door without its pull bar")
    ok("O2 shed: 4 bay doors with pull bar, lock and kick plate, 2 walk doors with hardware")
    check_digits(parts, "shed")
    ok("O3 shed: bays 1 to 4 from left to right, not mirrored")
    cats = audit_cats(g["SHED_CAT_ANCHORS"], parts, rec.sub_objects, rec.lot)
    raises(lambda: audit_cats([(1.60, y, z) for _x, y, z in g["SHED_CAT_ANCHORS"]], parts, (), rec.lot),
           "O4 a snowcat 0.85 m too close")
    raises(lambda: audit_cats([(x + 0.8, y, z) for x, y, z in g["SHED_CAT_ANCHORS"]], parts, (), rec.lot), "O4 out of the lot")
    ok(f"O4 shed: 4 snowcats inside the lot, front end at x {cats[0][1][0]:.2f} of 12")
    x, y, z = g["SHED_LAMP_ANCHORS"][0]

    def lamp(at, k=0):
        return audit_lamp(f"bay lamp {k}", at, g["LAMP_PROP"], parts, g["SX"][1], g["shed_under"], own=("wall_shedtop",))
    for k, at in enumerate(g["SHED_LAMP_ANCHORS"]):
        lamp(at, k)
    raises(lambda: lamp((x, y, g["SHED_NO"][0])), "O5 a lamp on the bay number")
    raises(lambda: lamp((x + 0.1, y, z)), "O5 a floating lamp")
    raises(lambda: lamp((x, y, z + 0.6)), "O5 a lamp in the roof")
    ok("O5 shed: 4 bay lamps on the wall, clear of numbers, windows and roof")
    n, wide, narrow = audit_rooms(rec, parts, rec.rooms)
    raises(lambda: audit_rooms(rec, parts, {**rec.rooms, "bay0b": rec.rooms["bay0a"]}), "O10 one room over a whole bay door")
    ok(f"O10 shed: {n} lit rooms, picture {narrow:.2f} to {wide:.2f} times as wide as high")


def pump(stats):
    rec, parts, g = parts_of("pumphouse")
    names = {o.name for o, _m in parts}
    mats = {m for _o, m in parts}
    assert "slate" in mats and [n for n in names if n.startswith("ridge_")] and not [m for m in mats if m == "metal_roof"]
    ok("O1 pump house: slate gable")
    check_doors(names, ("pump",))
    ok(f"O2 pump house: the double door has its hardware {K.DOOR2_HARDWARE['pump']}")
    check_digits(parts, "pump")
    ok("O3 pump house: pumps 1 to 4 from left to right, not mirrored")
    an = g["PUMP_ANCHORS"]
    audit_risers(an, parts, rec.sub_objects, rec.lot, stats, pump_riser.FLANGE_R)
    raises(lambda: audit_risers(an, parts, (), rec.lot, stats, 0.24), "O6 a riser flange as small as the cap")
    raises(lambda: audit_risers([(x, y - 1.6, z) for x, y, z in an], parts, (), rec.lot, stats, pump_riser.FLANGE_R),
           "O6 risers 1.6 m to the left")
    lamp = pump_riser.LAMP_ROW
    assert lamp[1] in BOUNDS and BOUNDS[lamp[1]]["prefab"] == lamp[0], f"lamp row {lamp[:2]}"
    for k, (x, y, _z) in enumerate(an):
        audit_lamp(f"riser lamp {k}", (x, y, pump_riser.LAMP_Z), lamp[:2], parts, g["PX"][1], lambda _x: g["pump_under"](g["PX"][1]),
                   own=("wall_pumpfront",))
    n, wide, narrow = audit_rooms(rec, parts, rec.rooms)
    ok(f"O10 pump house: {n} lit rooms, picture {narrow:.2f} to {wide:.2f} times as wide as high")
    ok("O6 pump house: 4 risers cover the capped flanges, clear of door, louvers, numbers and props")


def riser():
    SP.clear_scene()
    parts = pump_riser.build(*pump_riser.recipe_numbers())
    tris = sum(SP.tri_count(o) for o, _z in parts)
    boxes = [bbox(o) for o, _z in parts]
    lo = [min(b[0][i] for b in boxes) for i in range(3)]
    hi = [max(b[1][i] for b in boxes) for i in range(3)]
    assert tris <= pump_riser.CAP, f"riser {tris} tris over {pump_riser.CAP}"
    assert abs(lo[2]) < 1e-5 and lo[0] > -1e-5, f"riser bounds {lo} .. {hi}"
    orange = {o.name for o, z in parts if z == SP.Z_PLASTIC}
    assert orange == {"Wheel", "WheelHub", "Spoke0", "Spoke1"}, orange
    assert 0.6 <= hi[0] <= 1.0 and 1.7 <= hi[2] <= 2.0, hi
    solid = [b for (o, _z), b in zip(parts, boxes) if o.name != "Conduit"]
    lamp = pump_riser.LAMP_ROW

    def lamp_clear(z):
        lb = prop_box(lamp[:2] + ((0.0, z, 0.0), (0.0, 0.0, 0.0, 1.0), 0))
        for b in solid:
            assert not hit(((0.02, lb[0][1], lb[0][2]), lb[1]), b, 0.02), f"the riser lamp at z {z} touches the riser {b}"
    lamp_clear(pump_riser.LAMP_Z)
    raises(lambda: lamp_clear(1.60), "O7 the lamp down on the elbow")
    ok(f"O7 riser: {tris} tris (cap {pump_riser.CAP}), {hi[0]:.2f} m deep, orange = {sorted(orange)}")
    return {"hi_x": hi[0], "hi_z": max(b[1][2] for b in solid)}


def budgets():
    import tempfile
    for key, cuts in (("shed", 0.80), ("pumphouse", 0.85)):
        with tempfile.TemporaryDirectory(prefix="ops_") as d:
            rec = R.get_recipe(key)
            r = lodge.run(rec, lodge.parse_args(["--recipe", key, "--letter", "A", "--blockout", "--cull", "v2"] + KIT
                                                + ["--out", d]))
        t = r["tris"][0]
        assert t <= cuts * rec.budget.lod0_cap, f"{key}: blockout {t} tris leaves no room for the tile cuts"
        ok(f"O8 {key}: blockout {t} tris, cap {rec.budget.lod0_cap}")


def plain():
    import tempfile

    def run(key):
        with tempfile.TemporaryDirectory(prefix="ops_") as d:
            return lodge.run(R.get_recipe(key), lodge.parse_args(["--recipe", key, "--letter", "A", "--blockout", "--out", d]))
    tris = {key: run(key)["tris"][0] for key in ("shed", "pumphouse")}
    unit = K.door_unit
    K.door_unit = lambda *a, **k: unit(*a, **dict(k, casing=None))

    def no_overlap():
        try:
            run("pumphouse")
        except RuntimeError as e:
            assert "coplanar overlap" not in str(e), str(e)
            raise
    try:
        raises(no_overlap, "O9 the post casing on a door that is mounted on the wall face")
    finally:
        K.door_unit = unit
    ok(f"O9 plain blockouts: {tris}")


def main():
    stats = riser()
    shed()
    pump(stats)
    budgets()
    plain()
    print(f"PASS test_operations: {len(CHECKS)} checks")


if __name__ == "__main__":
    try:
        main()
    except Exception:  # noqa: BLE001
        traceback.print_exc()
        print("FAIL test_operations")
        sys.exit(1)
