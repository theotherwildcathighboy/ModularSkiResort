"""
test_tram_hall_glow - r159 base hall glow (`tram_station.py --hall-glow ceiling | clerestory`): `_Win` panes in the base hall
(one room cell per bay) so the hall reads lit at night like the gondola base hall. ceiling = linear luminaires under the roof;
clerestory = panes behind the upper glazing. Blockout builds only (no bake, no export): a light job (about 5 min).

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_tram_hall_glow.py

Gates:
  G1  flag off untouched: --hall-glow defaults to off and leaves no attribute on the args (the shipped manifests' args stay as
      they were); apply_hall_glow(off) leaves HALL_GLOW None, no panes and win_cells() = WIN_CELLS; each mode adds its own room
      ids (ceiling 10..13, clerestory 10..13 + 20..23, none shared with the shipped 6 / 8 / 17 / 18) and uniquely named panes;
      the top refuses the flag (open air, DECISIONS 928).
  G2  the main mesh holds: for each mode the base main mesh after the `_Win` split is the flag-off main mesh (an order-free
      hash of part names, material indices and rounded corners; the UVMap smart project sees more faces, so it is left out)
      with the same tri count (the LOD0 cap is untouched; the glazing stays glass); the `_Win` room ids are the shipped ones
      plus the mode's; C11g reports the panes (24 ceiling / 12 clerestory) on their backing; `_Win` grows by 2 tris a pane.
  G3  the same with --polish r147 (the r147 base glazing polish that waits for a verdict).
  G4  C11g fails: for each mode a box 0.20 m on the room side of a pane; ceiling luminaires 0.40 m under the roof; clerestory
      panes 0.60 m behind the glass.
Exit 1 on any failure (summary line); one PASS line otherwise.
"""

import hashlib
import os
import sys
import traceback

import bpy  # noqa: F401
import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
import tram_station as ts  # noqa: E402

FAILS = []
SHIPPED_IDS = [6, 8, 17, 18]
GLOW_IDS = [10, 11, 12, 13]


def check(cond, msg):
    print(f"[glow-test] {'ok  ' if cond else 'FAIL'} {msg}")
    if not cond:
        FAILS.append(msg)
    return cond


def shape_hash(t, table):
    """An order-free shape hash of the main mesh: the sorted set of (part name, material index, rounded corner coords) of
    every polygon. The join interleaves the glow parts by object name, so vertex and polygon ORDER may differ; the shape,
    the parts and the materials may not. The UVMap is left out (the smart project sees the extra faces)."""
    me = t.data
    co = np.empty(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get("co", co)
    co = np.round(co.astype(np.float64).reshape(-1, 3), 4)
    part = np.empty(len(me.polygons), np.int32)
    me.attributes["part"].data.foreach_get("value", part)
    keys = sorted((table[int(part[p.index]) - 1], p.material_index, tuple(sorted(tuple(co[i]) for i in p.vertices)))
                  for p in me.polygons)
    return hashlib.sha1(repr(keys).encode()).hexdigest()[:16]


def build(argv, inject=None):
    t, win, table, report = ts.build_checked(argv, inject=inject)
    return {"hash": shape_hash(t, table), "tris": ts.cs2_asset.tri_count(t), "ids": sorted(report["C11"]),
            "glow": report.get("C11g"), "win_tris": ts.cs2_asset.tri_count(win)}


def g1():
    a = ts.parse_args(["--role", "base"])
    check(not hasattr(a, "hall_glow"), "G1 --hall-glow off leaves no args attribute")
    check(ts.apply_hall_glow(a) is None and ts.HALL_GLOW is None, "G1 apply_hall_glow(off) -> HALL_GLOW None")
    check(ts.win_cells("base") == ts.WIN_CELLS["base"] and ts.hall_glow_panes() == [],
          "G1 win_cells(base) = WIN_CELLS and no panes when off")
    for mode, n_panes, n_cells in (("ceiling", 24, 4), ("clerestory", 12, 8)):
        b = ts.parse_args(["--role", "base", "--hall-glow", mode])
        check(b.hall_glow == mode and ts.apply_hall_glow(b) == mode, f"G1 --hall-glow {mode} parses and applies")
        cells = ts.hall_glow_cells()
        check(len(cells) == n_cells and sorted(ts.win_cells("base")) == sorted(list(ts.WIN_CELLS["base"]) + list(cells)),
              f"G1 {mode}: win_cells(base) adds {n_cells} cells")
        ids = [r * 5 + c for c, r in cells.values()]
        check(not set(ids) & set(SHIPPED_IDS) and len(set(ids)) == n_cells, f"G1 {mode}: own room ids {sorted(ids)}")
        check(ts.win_cells("top") == ts.WIN_CELLS["top"], f"G1 {mode}: the top never takes the hall cells")
        names = [n for _p, n, _pts, _f in ts.hall_glow_panes()]
        check(len(names) == len(set(names)) == n_panes, f"G1 {mode}: {n_panes} uniquely named panes ({len(names)})")
    ts.apply_hall_glow(a)
    try:
        ts.parse_args(["--role", "top", "--hall-glow", "ceiling"])
        check(False, "G1 the top must refuse --hall-glow")
    except SystemExit:
        check(True, "G1 the top refuses --hall-glow (open air)")


WANT = {"ceiling": (24, GLOW_IDS), "clerestory": (12, GLOW_IDS + [20, 21, 22, 23])}


def pair(off, extra, mode, tag):
    on = build(["--role", "base", "--hall-glow", mode] + extra)
    ts.apply_hall_glow(ts.parse_args(["--role", "base"]))
    n_panes, ids = WANT[mode]
    check(on["hash"] == off["hash"], f"{tag} {mode}: main mesh glow on = off ({on['hash']} / {off['hash']})")
    check(on["tris"] == off["tris"], f"{tag} {mode}: LOD0 tris unchanged ({on['tris']} / {off['tris']})")
    check(off["ids"] == SHIPPED_IDS, f"{tag} off: `_Win` ids {off['ids']} = shipped")
    check(on["ids"] == sorted(SHIPPED_IDS + ids), f"{tag} {mode}: `_Win` ids {on['ids']}")
    g = on["glow"] or {}
    check(g.get("panes") == n_panes and g.get("cells") == ids, f"{tag} {mode}: C11g {g}")
    check(on["win_tris"] - off["win_tris"] == 2 * n_panes,
          f"{tag} {mode}: `_Win` +{2 * n_panes} tris ({off['win_tris']} -> {on['win_tris']})")


def expect_c11g(label, argv, inject):
    try:
        ts.build_checked(argv, inject=inject)
        check(False, f"G4 {label}: build passed but must fail C11g")
    except ts.ContractError as e:
        check(str(e).startswith("C11g"), f"G4 {label}: fails with {str(e)[:120]}")
    finally:
        ts.apply_hall_glow(ts.parse_args(["--role", "base"]))


def g4():
    for mode in ("ceiling", "clerestory"):
        argv = ["--role", "base", "--hall-glow", mode]
        ts.apply_hall_glow(ts.parse_args(argv))
        _p, _n, pts, facing = ts.hall_glow_panes()[0]
        ts.apply_hall_glow(ts.parse_args(["--role", "base"]))
        c = [sum(p[i] for p in pts) / 4.0 for i in range(3)]
        q = [c[i] - 0.20 * facing[i] if mode == "clerestory" else c[i] + 0.20 * facing[i] for i in range(3)]

        def hang_box(k, q=q):
            k.box("injbox", q[0] - 0.05, q[0] + 0.05, q[1] - 0.05, q[1] + 0.05, q[2] - 0.05, q[2] + 0.05, "steel")
        expect_c11g(f"{mode}: a box 0.20 m on the room side of a pane", argv, hang_box)
    saved = ts.HALL_GLOW_DROP, ts.HALL_GLOW_INSET
    try:
        ts.HALL_GLOW_DROP = 0.40
        expect_c11g("ceiling: luminaires 0.40 m under the roof", ["--role", "base", "--hall-glow", "ceiling"], None)
        ts.HALL_GLOW_INSET = 0.60
        expect_c11g("clerestory: panes 0.60 m behind the glass", ["--role", "base", "--hall-glow", "clerestory"], None)
    finally:
        ts.HALL_GLOW_DROP, ts.HALL_GLOW_INSET = saved


def main():
    try:
        g1()
        off = build(["--role", "base"])
        pair(off, [], "ceiling", "G2")
        pair(off, [], "clerestory", "G2")
        off = build(["--role", "base", "--polish", "r147"])
        pair(off, ["--polish", "r147"], "ceiling", "G3")
        pair(off, ["--polish", "r147"], "clerestory", "G3")
        g4()
    except Exception:
        traceback.print_exc()
        FAILS.append("exception")
    finally:
        ts.apply_hall_glow(ts.parse_args(["--role", "base"]))
    if FAILS:
        print(f"[glow-test] FAILED {len(FAILS)}: {FAILS}")
        sys.exit(1)
    print("[glow-test] PASS test_tram_hall_glow")


main()
