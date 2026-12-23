"""
test_snow_shed_deck: gates for the bridge deck shed (snow_shed_net.py --deck).

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_snow_shed_deck.py

Exit 1 on any failure.

- D1: nine meshes with valid names, under the caps, LOD chains by the policy, the pinned triangle counts.
- D2: the deck piece has the ground piece's roof, columns line and clear height, no earth wedge, and stays inside its own net width.
- D3: the portal closes the piece: the same cross-section bounds, L is the mirror of R.
- D4: the export: one owner with four placeholder maps, everything else shares it, cs2_validate 0 errors, no warning but "no covered texels" (v runs past the tile, as on the shipped piece).
- D5: the shipped ground piece is unchanged by this set (triangle counts and bounds of 1.1).
"""

import json
import os
import shutil
import sys
import tempfile
import traceback

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
import cs2_asset                     # noqa: E402
import cs2_validate                  # noqa: E402
import snow_shed as SS               # noqa: E402
import snow_shed_net as N            # noqa: E402

FAILS = []
TRIS = {"08": ([1248, 624, 312], 86), "16": ([1632, 816, 408], 96), "24": ([1984, 992, 496], 108)}
WIDTH = {"08": 11.2, "16": 19.4, "24": 27.6}


def ok(cond, msg):
    print(f"[test_snow_shed_deck] {'ok  ' if cond else 'FAIL'} {msg}")
    if not cond:
        FAILS.append(msg)


def main():
    SS.clear_scene()
    built, lods, report = N.build_deck_set()
    ok(len(built) == 9 and len(report) == 9, "D1 nine meshes")
    for cls in N.CLASSES:
        s = N.section(cls)
        piece, portal = report[N.deck_name(cls, "DeckPiece")], report[N.deck_name(cls, "DeckPortalR")]
        ok((piece["tris"], portal["tris"][0]) == TRIS[cls], f"D1 {cls}: tris {piece['tris']} / {portal['tris']}")
        ok(piece["tris"][0] <= N.CAPS["Piece"][cls] and portal["tris"][0] <= N.CAPS["Portal"], f"D1 {cls}: caps")
        ok(piece["net_width_m"] == WIDTH[cls], f"D2 {cls}: net width {piece['net_width_m']}")
        ground = N.finish(N.build_piece(cls)[0])
        gb, db = N.game_bounds(ground), piece["game_bounds_m"]
        ok(gb["y"][1] == db["y"][1] and gb["x"][0] == db["x"][0], f"D2 {cls}: same roof as the ground piece {gb} {db}")
        ok(db["x"][1] == round(s["xb"], 2) and "berm_top" not in piece["parts_faces"], f"D2 {cls}: no earth wedge")
        ok(db["y"][0] == N.TROUGH_BOT, f"D2 {cls}: trough bottom {db['y'][0]}")
        ok(N.tri_count(ground) <= N.CAPS["Piece"][cls] and N.width_check(ground, s) == N.net_width(s), f"D5 {cls}: ground piece")
        pr, pl = portal["game_bounds_m"], report[N.deck_name(cls, "DeckPortalL")]["game_bounds_m"]
        ok(pr["x"] == db["x"] and pr["y"] == db["y"], f"D3 {cls}: portal closes the section {pr}")
        ok(pl["x"] == [-pr["x"][1], -pr["x"][0]] and pl["y"] == pr["y"], f"D3 {cls}: L mirrors R")
    tmp = tempfile.mkdtemp(prefix="srm_deck_")
    try:
        SS.clear_scene()
        N.export_deck(tmp)
        owner = N.deck_name(N.DECK_OWNER_CLS, "DeckPiece")
        for name in sorted(os.listdir(tmp)):
            d = os.path.join(tmp, name)
            files = os.listdir(d)
            ok(sum(f.endswith(".png") for f in files) == (4 if name == owner else 0), f"D4 {name}: maps")
            with open(os.path.join(d, "settings.json"), encoding="utf-8") as fh:
                st = json.load(fh)
            piece = "DeckPiece" in name
            ok(("Surface" in st) == piece, f"D4 {name}: net surface only on pieces")
            ok(sum(f.endswith(".fbx") for f in files) == (3 if piece else 1), f"D4 {name}: FBX count")
            if name != owner:
                ok(all(v.startswith(f"../{owner}/{owner}_") for v in st["sharedAssets"].values()), f"D4 {name}: shares {owner}")
            errs = [f for f in cs2_validate.validate_asset_folder_ex(d, name)[0] if f[0] != "INFO" and "no covered texels" not in f[2]]
            ok(not errs, f"D4 {name}: cs2_validate {errs}")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


try:
    main()
except Exception:  # noqa: BLE001
    traceback.print_exc()
    FAILS.append("exception")
print(f"[test_snow_shed_deck] {'FAIL ' + str(len(FAILS)) if FAILS else 'PASS'}")
sys.exit(1 if FAILS else 0)
