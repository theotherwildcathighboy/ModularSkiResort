"""
test_winmap - lit-window tiles (cs2_winmap.py): the field rule, the atlas classes and the night-window atlas gate.
Pure numpy, no build: seconds.

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_winmap.py

Gates:
  W1  keyword_of follows the importer's substring order (SettingsImporter.cs:295-301, 1.6.2): Industrial, Office,
      ResidentialHigh, ResidentialLow, CommercialHigh, CommercialLow, else Default.
  W2  tile_of = RoomIndex % 16, column n % 4, row n // 4 from the atlas bottom: the r165 probe readings (four facades
      of one probe at room offsets 0 / 25 / 50 / 75, CommercialHigh and ResidentialHigh) come out of the rule.
  W3  the importer replay on the probe geometry gives 100 rooms in face order (wall * 25 + id), with and without the
      GPU-order replay (every pane of a wall lies on one plane, so the overdraw sort keeps the order): the case the field
      measured.
  W4  the classes are well formed: every tile 0-15 sits in at most one of COLD / WARM per atlas; CommercialLow is
      order-free warm (no cold tile), CommercialHigh and Default are not.
  W5  hotel-room atlas gate: a Grand Lodge (SkiLodgeSwankyBottom*) `_Win` asset under assets/import has hotel rooms on
      its upper floors and uses the HOTEL_KEYWORDS atlas (ResidentialLow: lamp-lit bedrooms, one cold tile), unless it is
      one of the older names (LODGE_EXCEPTIONS). Vanilla hotels (EU / NA_CommercialHotel01, GrandHotel01) use the Default
      atlas with Office decoration (their `_Win` surfaces reference the Default atlas CID), but Default has five cold tiles
      of sixteen, so a lodge takes ResidentialLow. Room order cannot be steered reliably (see cs2_winmap): the atlas is
      the lever.
  W6  tram stations have no interior rooms: a tram base or top station (SkiTram*Station*) manifest under assets/import
      lists no `_Win` file, unless it is one of the older names (TRAM_ROOM_EXCEPTIONS); the panes are dark glazing.
  W7  workshop buildings (WORKSHOP_PREFIXES: grooming shed, pump house) under assets/import light their windows: `_Win` at
      LOD0, LOD1 and LOD2 with the Industrial atlas (workshop rooms, no cold tile). CommercialLow has no cold tile either, but
      its tiles are shops (tile 4 is a burger bar, and a building with five rooms shows it).
  W8  room_uvs on the probe: every pane is its own room, so its picture is upright and inside 0-1, and four windows of
      one room share one picture that is more than 3 times as wide as high.
Exit 1 on any failure (summary line); one PASS line otherwise.
"""

import json
import os
import sys
import traceback

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
import cs2_winmap as W  # noqa: E402

REPO = os.path.dirname(os.path.dirname(HERE))
IMPORT_ROOT = os.path.join(REPO, "assets", "import")
FAILS = []

# Grand Lodge `_Win` assets older than the hotel-room rule: CommercialLow B / X and CommercialHigh K-N (shipped or earlier
# candidates) and the CommercialLow candidate O (superseded by the hotel-room rule before any import).
LODGE_EXCEPTIONS = frozenset([f"SkiLodgeSwankyBottomCommercialHigh{x}" for x in "KLMN"]
                             + [f"SkiLodgeSwankyBottomCommercialLow{x}" for x in "BXO"])
HOTEL_LODGE_PREFIXES = ("SkiLodgeSwankyBottom",)
HOTEL_KEYWORDS = ("ResidentialLow",)
# Tram stations with interior rooms, older than the no-rooms rule (base A-F, top A-D, the CommercialLow candidate G).
TRAM_ROOM_EXCEPTIONS = frozenset(
    [f"SkiTramBaseStation{x}" for x in "ABCDEF"] + [f"SkiTramTopStation{x}" for x in "ABCD"]
    + ["SkiTramBaseStationCommercialLowG"])
WORKSHOP_PREFIXES = ("SkiGroomingShed", "SkiPumpHouse")
TRAM_PREFIXES = ("SkiTramBaseStation", "SkiTramTopStation")

# r165 probe readings: (keyword, room index, tile column, tile row from the atlas TOP). Room index = facade offset +
# pane id; offsets A 0, B 25, C 50, D 75 (shots p-n-ch-g1-y180 / -y90 / -y0 / -y270, p-n-rh-hut-y180).
PROBE_READINGS = [
    ("CommercialHigh", 0 + 13, 1, 0),     # facade A id 13: blue-floor shop
    ("CommercialHigh", 0 + 11, 3, 1),     # facade A id 11: neon strips
    ("CommercialHigh", 0 + 17, 1, 3),     # facade A id 17: red-curtain stage
    ("CommercialHigh", 25 + 11, 0, 2),    # facade B id 11: club lights
    ("CommercialHigh", 25 + 12, 1, 2),    # facade B id 12: wood slats
    ("CommercialHigh", 50 + 8, 2, 1),     # facade C id 8: cyan shop
    ("CommercialHigh", 50 + 11, 1, 0),    # facade C id 11: blue-floor shop
    ("CommercialHigh", 50 + 15, 1, 3),    # facade C id 15: red-curtain stage
    ("CommercialHigh", 75 + 16, 3, 1),    # facade D id 16: neon strips
    ("ResidentialHigh", 8, 0, 1),         # facade A id 8: blue sofa
    ("ResidentialHigh", 24, 0, 1),        # facade A id 24: blue sofa again (24 % 16 = 8)
    ("ResidentialHigh", 7, 3, 2),         # facade A id 7: dark wood room
    ("ResidentialHigh", 2, 2, 3),         # facade A id 2: yellow-green bench
]


def check(cond, msg):
    if not cond:
        FAILS.append(msg)
        print("FAIL", msg)


def w1():
    cases = {
        "SkiLodgeSwankyBottomCommercialHighN_Win": "CommercialHigh",
        "SkiLodgeSwankyBottomCommercialLowO_LOD1_Win": "CommercialLow",
        "SkiTramBaseStationF_Win": "Default",
        "SkiTramBaseStationCommercialLowG_Win": "CommercialLow",
        "SkiLodgeSwankyBottomResidentialLowP_Win": "ResidentialLow",
        "SkiSchoolCommercialLowX_Win": "CommercialLow",
        "OfficeResidentialHigh": "Office",
        "CommercialHighResidentialLow": "ResidentialLow",
        "IndustrialOffice": "Industrial",
    }
    for name, kw in cases.items():
        check(W.keyword_of(name) == kw, f"W1 keyword_of({name!r}) = {W.keyword_of(name)!r}, want {kw!r}")
    check(W.atlas_file("Default") == "Default_InteriorAtlas.png", "W1 Default atlas file")
    check(W.atlas_file("CommercialLow") == "CommercialLow01_InteriorAtlas.png", "W1 CommercialLow atlas file")


def w2():
    for kw, idx, col, row in PROBE_READINGS:
        n, c, r = W.tile_of(idx)
        check((c, r) == (col, row), f"W2 {kw} room {idx}: rule gives tile ({c}, {r}), probe read ({col}, {row})")
    check(W.tile_of(16) == W.tile_of(0) and W.tile_of(31) == W.tile_of(15), "W2 period 16")


def probe_arrays():
    """The retired lit-window probe's `_Win` geometry in the importer frame (Y up): walls A -z, B +x, C +z, D -x (any assignment
    works; only the face order and the planes matter), 25 panes each, pane (col, row) -> UV cell (col, row)."""
    wall, pane, pitch, x0, z0, off, inset = 16.0, 2.2, 3.0, 0.9, 1.0, 0.03, 0.10
    half = wall / 2.0
    walls = [((0, 0, -1), (1, 0, 0)), ((1, 0, 0), (0, 0, 1)), ((0, 0, 1), (-1, 0, 0)), ((-1, 0, 0), (0, 0, -1))]
    P, N, UV, T = [], [], [], []
    for n_, t_ in walls:
        n_, t_ = np.array(n_, float), np.array(t_, float)
        for row in range(5):
            for col in range(5):
                s0, y0 = -half + x0 + col * pitch, z0 + row * pitch
                base = n_ * (half + off)
                corners = [base + t_ * s0 + np.array([0, y0, 0]),
                           base + t_ * (s0 + pane) + np.array([0, y0, 0]),
                           base + t_ * (s0 + pane) + np.array([0, y0 + pane, 0]),
                           base + t_ * s0 + np.array([0, y0 + pane, 0])]
                c0, r0 = (col + inset) / 5.0, (row + inset) / 5.0
                c1, r1 = (col + 1 - inset) / 5.0, (row + 1 - inset) / 5.0
                uvs = [(c0, r0), (c1, r0), (c1, r1), (c0, r1)]
                k = len(P)
                P += corners
                N += [n_] * 4
                UV += uvs
                T += [(k, k + 1, k + 2), (k, k + 2, k + 3)]
    return np.array(P), np.array(N), np.array(UV), np.array(T)


def w3():
    P, N, UV, T = probe_arrays()
    for opt in (False, True):
        rooms = W.predict_rooms(P, N, UV, T, optimize=opt)
        check(len(rooms) == 100, f"W3 optimize={opt}: {len(rooms)} rooms, want 100")
        bad = [(r["index"], r["cell"]) for r in rooms if r["cell"] != r["index"] % 25 or r["tris"][0] // 50 != r["index"] // 25]
        check(not bad, f"W3 optimize={opt}: rooms out of face order {bad[:6]}")


def w4():
    for kw in W.KEYWORDS:
        cold = W.COLD_TILES.get(kw)
        check(cold is not None, f"W4 {kw}: no COLD_TILES row")
        warm = W.WARM_TILES.get(kw, frozenset())
        check(not (cold or set()) & warm, f"W4 {kw}: tiles both cold and warm {sorted((cold or set()) & warm)}")
        check(all(0 <= n < 16 for n in (cold or set()) | warm), f"W4 {kw}: tile outside 0-15")
    check(W.order_free_warm("CommercialLow"), "W4 CommercialLow must be order-free warm")
    check(not W.order_free_warm("CommercialHigh") and not W.order_free_warm("Default"),
          "W4 CommercialHigh / Default have cold tiles")
    check(W.is_cold("CommercialHigh", 10) and not W.is_cold("CommercialHigh", 6), "W4 is_cold CommercialHigh 10 / 6")


def manifests(prefixes, root=None):
    """(name, manifest) of every manifest under assets/import (archive skipped) whose asset name starts with a prefix."""
    for r, _dirs, files in os.walk(root or IMPORT_ROOT):
        if os.sep + "archive" in r:
            continue
        for f in files:
            if f.endswith(".manifest.json") and f.startswith(prefixes):
                with open(os.path.join(r, f), encoding="utf-8") as fh:
                    yield f[:-len(".manifest.json")], json.load(fh)


def win_files(m):
    return sorted(k for k in (m.get("files") or {}) if k.endswith("_Win.fbx"))


def w5(root=None):
    seen = 0
    for name, m in manifests(HOTEL_LODGE_PREFIXES, root):
        if not win_files(m):
            continue
        seen += 1
        if name in LODGE_EXCEPTIONS:
            continue
        kw = W.keyword_of(name)
        check(kw in HOTEL_KEYWORDS, f"W5 {name}: `_Win` atlas {kw}; a lodge with hotel rooms uses {HOTEL_KEYWORDS} "
                                    f"(or extend LODGE_EXCEPTIONS with a ledger entry)")
    check(root is not None or seen >= 4, f"W5 only {seen} Grand Lodge `_Win` manifests found under {IMPORT_ROOT}")
    print(f"[W5] {seen} Grand Lodge `_Win` manifests checked")
    return seen


def w6(root=None):
    seen = 0
    for name, m in manifests(TRAM_PREFIXES, root):
        seen += 1
        wins = win_files(m)
        if wins and name not in TRAM_ROOM_EXCEPTIONS:
            check(False, f"W6 {name}: a tram station has no interior rooms, but its manifest lists {wins}")
    check(root is not None or seen >= 10, f"W6 only {seen} tram station manifests found under {IMPORT_ROOT}")
    print(f"[W6] {seen} tram station manifests checked")
    return seen


def w7(root=None):
    seen = 0
    for name, m in manifests(WORKSHOP_PREFIXES, root):
        seen += 1
        want = sorted(f"{name}{lod}_Win.fbx" for lod in ("", "_LOD1", "_LOD2"))
        check(win_files(m) == want, f"W7 {name}: lit windows {win_files(m)}, want {want}")
        check(W.keyword_of(name) == "Industrial", f"W7 {name}: `_Win` atlas {W.keyword_of(name)}, a workshop uses Industrial")
    check(root is not None or seen >= 2, f"W7 only {seen} workshop manifests found under {IMPORT_ROOT}")
    print(f"[W7] {seen} workshop manifests checked")
    return seen


def w8():
    P, N, UV, T = probe_arrays()
    uv, size, idx = W.room_uvs(P, T, W.predict_rooms(P, N, UV, T))
    check(idx.min() >= 0 and uv.min() >= 0.0 and uv.max() <= 1.0, f"W8 uv {uv.min():.3f}..{uv.max():.3f}, rooms from {idx.min()}")
    for t, tri in enumerate(T):
        n, p = N[tri[0]], P[tri]
        right = np.cross(n, (0.0, 1.0, 0.0))                 # game frame (left-handed): the right hand of a viewer in front
        for a, b in ((0, 1), (1, 2), (2, 0)):
            du, dv = uv[t, b] - uv[t, a]
            dr, dy = float((p[b] - p[a]) @ right), float(p[b][1] - p[a][1])
            check(du * dr >= -1e-9 and dv * dy >= -1e-9 and (abs(dr) < 1e-6 or du != 0) and (abs(dy) < 1e-6 or dv != 0),
                  f"W8 triangle {t}: the room picture is mirrored or upside down")
    keep = np.array([t for t in range(8)])                   # the first four panes of one wall, 0.8 m gaps, in one room
    one = np.full_like(UV, 0.1)
    r = W.predict_rooms(P, N, one, T[keep])
    _uv, size, _i = W.room_uvs(P, T[keep], r)
    check(len(r) == 1 and size[0, 0] > 3.0 * size[0, 1], f"W8 four windows in one room: {len(r)} rooms, picture {size[0]}")


def main():
    for g in (w1, w2, w3, w4, w5, w6, w7, w8):
        try:
            g()
        except Exception:
            traceback.print_exc()
            FAILS.append(f"{g.__name__} raised")
    if FAILS:
        print(f"test_winmap: {len(FAILS)} FAIL")
        sys.exit(1)
    print("test_winmap: PASS (W1-W8)")


main()
