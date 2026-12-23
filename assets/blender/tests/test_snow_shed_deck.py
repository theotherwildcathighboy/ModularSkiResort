"""
test_snow_shed_deck: gates for the bridge deck shed (snow_shed_net.py --deck).

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_snow_shed_deck.py

Exit 1 on any failure.

- D1: twelve meshes with valid names, under the caps, LOD chains by the policy, the pinned triangle counts.
- D2: the deck piece has the ground piece's roof, columns line and clear height, no earth wedge, and stays inside its own net width.
- D3: the portal closes the piece: the same cross-section bounds, L is the mirror of R; its sleeve reaches SLEEVE into the shed and
  stays HIDE behind the piece's faces, and no face of it lies in a face of the piece or of a ground portal standing back to back.
- D6: the joint box: 12 triangles, from the inner wall to the wedge's toe, 2 to 6 m under the shed line, wall_t thick, centered.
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
TRIS = {"08": ([1248, 624, 312], 150), "16": ([1632, 816, 408], 178), "24": ([1984, 992, 496], 202)}
BOX = {"08": 8.1, "16": 8.91, "24": 9.63}
WIDTH = {"08": 11.2, "16": 19.4, "24": 27.6}


def ok(cond, msg):
    print(f"[test_snow_shed_deck] {'ok  ' if cond else 'FAIL'} {msg}")
    if not cond:
        FAILS.append(msg)


def planes(obj, half_turn=False, dz=0.0):
    """Every face as (normal, plane distance, bounds, corners) in the game frame."""
    g = N.bl_to_game(N.np.array([v.co[:] for v in obj.data.vertices]))
    g = g * N.np.array([-1.0, 1.0, -1.0]) if half_turn else g + N.np.array([0.0, 0.0, dz])
    out = []
    for p in obj.data.polygons:
        v = g[list(p.vertices)]
        n = -N.np.cross(v[1] - v[0], v[2] - v[0])   # the game frame is left-handed
        n = n / N.np.linalg.norm(n)
        out.append((n, float(n @ v[0]), v.min(0), v.max(0), v))
    return out


def common_area(a, b):
    """The area two convex 2D polygons share."""
    def area(p):
        return 0.5 * sum(p[i][0] * p[(i + 1) % len(p)][1] - p[(i + 1) % len(p)][0] * p[i][1] for i in range(len(p)))
    b = b if area(b) > 0 else b[::-1]
    for i, p in enumerate(b):
        q, out = b[(i + 1) % len(b)], []
        side = [(q[0] - p[0]) * (v[1] - p[1]) - (q[1] - p[1]) * (v[0] - p[0]) for v in a]
        for k, u in enumerate(a):
            v, su, sv = a[(k + 1) % len(a)], side[k], side[(k + 1) % len(a)]
            if su >= 0:
                out.append(u)
            if su * sv < 0:
                t = su / (su - sv)
                out.append((u[0] + t * (v[0] - u[0]), u[1] + t * (v[1] - u[1])))
        if len(out) < 3:
            return 0.0
        a = out
    return abs(area(a))


def fights(a, b):
    """Pairs of faces that look the same way in one plane (3 mm) and overlap: they flicker."""
    n = 0
    for fa in a:
        for fb in b:
            if fa[0] @ fb[0] > 0.9999 and abs(fa[1] - fb[1]) < 0.003:
                ax = [i for i in range(3) if i != int(N.np.argmax(N.np.abs(fa[0])))]
                n += common_area([tuple(v[ax]) for v in fa[4]], [tuple(v[ax]) for v in fb[4]]) > 1e-4
    return n


def main():
    SS.clear_scene()
    built, lods, report = N.build_deck_set()
    ok(len(built) == 12 and len(report) == 12, "D1 twelve meshes")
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
        box = report[N.deck_name(cls, "JointBox")]
        bx = box["game_bounds_m"]
        ok(box["tris"] == [12] and abs(bx["x"][1] - bx["x"][0] - BOX[cls]) < 0.021 and abs(bx["x"][0] + bx["x"][1]) < 0.011, f"D6 {cls}: box {box['tris']} {bx}")
        ok(bx["y"] == [-6.0, -2.0] and abs(bx["z"][1] - s["wall_t"] / 2) < 0.006 and abs(bx["z"][0] + s["wall_t"] / 2) < 0.006, f"D6 {cls}: box height and depth")
        deck, base, back = built[(cls, "DeckPiece")], built[(cls, "DeckPortalR")], N.finish(N.build_portal(cls, "L")[0])
        ok(pr["z"] == [-N.SLEEVE, 0.0] and portal["parts_faces"].get("sleeve", 0) >= 7, f"D3 {cls}: sleeve z {pr['z']}")
        ok(fights(planes(base), planes(deck, dz=-N.HALF_L)) == 0, f"D3 {cls}: the portal does not flicker into its own piece")
        ok(fights(planes(base), planes(back, half_turn=True)) == 0, f"D3 {cls}: it does not flicker into a ground portal back to back")
        # the ground portal's wing wall lies in the deck's inner wall: the cover strip stands in front of all of it, toward the road
        strip = [f for f in planes(base) if f[0][0] < -0.99 and abs(f[1] + s["xw"] - N.HIDE) < 1e-4]
        ok(bool(strip) and min(f[2][2] for f in strip) < -s["wall_t"] and max(f[3][1] for f in strip) > SS.zsof(s, s["xw"]) - 0.001
           and min(f[2][1] for f in strip) <= N.TROUGH_TOP + 0.001, f"D3 {cls}: cover strip over the wing wall")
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
