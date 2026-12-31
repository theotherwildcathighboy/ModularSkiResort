r"""
test_bus_station - budget, data file, prefab text and export of the Ski Bus Station (ski_bus_station.py, ski_bus_station_bake.py).

    blender --background --factory-startup --python-exit-code 1 --python tests\test_bus_station.py [-- --quick]

All builds run in ONE Blender process, into scratch folders (never assets/import). Exit 1 on any failure.

S1  blockout: the triangle counts of LOD0 / LOD1 / LOD2 and of the glass equal the pins (inside the caps), and the data file it writes equals
    the copy in the repo (ski_bus_station.data.json), which tools/make-bus-station-prefab.js reads.
S2  the board table: ten faces of six digits, each tile in front of its own field, digits of T6 / T7 smaller than their field.
S3  the prefab text (make-bus-station-prefab.js --draft): it is valid JSON, has the 12 lanes of the tested block model in their order, and
    every sub-object stands on the lot. The path of the game under the red walk goes away with --no-walk-path.
S4  dry pack at 4096: density over the floor, no texture bake.
S5  reduced finish x 2 (1024 px, 4 samples): the five PNGs and all mesh hashes are equal, LOD rules, five FBX files and a manifest with
    the bounds, settings.json gives LOD1 and LOD2 the emissive map too.

S6  the painted numbers stand in the middle of their bays at the end where a coach drives in, and its driver reads them upright.

--quick runs S1 to S4 and S6 (no bake: a light job).
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import traceback

import bpy                                   # noqa: F401  (the test runs in Blender)

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import number_tiles as N                     # noqa: E402
import ski_bus_station as S                  # noqa: E402
import ski_bus_station_bake as B             # noqa: E402

REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
QUICK = "--quick" in sys.argv
LOD, GLASS, BAKED1 = [7971, 2500, 489], 28, 2498           # the released mesh: a change here is a new model
ROAD, CAR, WALK = "81c9e0309f4803a4a954aff614f9e944", "54aa39404a85cc74cbe22cea747b59c6", "934ebd9cc66c40041bc631f0c53821d0"
FAILS = []


def ok(cond, msg):
    if not cond:
        FAILS.append(msg)
        print(f"FAIL {msg}")
    return bool(cond)


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def call(main, argv):
    old, sys.argv = sys.argv, ["blender", "--", *argv]
    try:
        main()
    finally:
        sys.argv = old


def lanes():
    """The block model's lanes: in at x 17.2, out at x -16.3, one bay every 7.2 m (seen to work in the game, 240 people a day)."""
    out, z = [], [6.6, -0.6, -7.8, -15.0]
    for i, b in enumerate(z):
        near = z[i - 1] if i else 16.0
        out += [(ROAD, i, i + 1, (17.2, near), (17.2, b)), (CAR, i + 1, i + 5, (17.2, b), (-16.3, b)), (ROAD, i + 5, i + 4 if i else 9, (-16.3, b), (-16.3, near))]
    return out


def draft(tmp, *extra):
    node = shutil.which("node")
    if not ok(node, "S3 node is not on PATH"):
        return None
    r = subprocess.run([node, os.path.join(REPO, "tools", "make-bus-station-prefab.js"), "--draft", tmp, *extra], capture_output=True, text=True, encoding="utf-8")
    if not ok(r.returncode == 0, f"S3 the prefab script: {r.stderr}"):
        return None
    comps = json.loads(read(os.path.join(tmp, "SkiBusStation", "SkiBusStation.Prefab")).replace("$fstrref:", ""))["components"]["$rcontent"]
    return {c["name"]: c for c in comps}


def nets(comps):
    out = []
    for n in comps["ObjectSubNets"]["m_SubNets"]["$rcontent"]:
        c, i = n["m_BezierCurve"], n["m_NodeIndex"]
        out.append((n["m_NetPrefab"].split(":")[1], i["x"], i["y"], (c["a"]["x"], c["a"]["z"]), (c["d"]["x"], c["d"]["z"])))
    return out


def finish(tmp, tag):
    out = os.path.join(tmp, tag)
    call(B.main, ["--out", out, "--tex", "1024", "--ao-samples", "4"])
    d = os.path.join(out, S.NAME)
    return d, json.loads(read(os.path.join(d, f"{S.NAME}.manifest.json")))


def main():
    t0, tmp = time.perf_counter(), tempfile.mkdtemp(prefix="bus_station_")
    try:
        call(S.main, ["--out", tmp])
        rep = json.loads(read(os.path.join(tmp, f"{S.NAME}.report.json")))
        ok(rep["tris"] == LOD and rep["glass"] == GLASS, f"S1 triangles {rep['tris']} glass {rep['glass']}, wanted {LOD} and {GLASS}")
        ok(rep["tris"][0] + GLASS <= S.BUDGET.lod0_cap and rep["tris"][1] <= 0.5 * rep["tris"][0] and rep["tris"][2] <= S.BUDGET.lod2_cap, "S1 over a cap")
        text = read(os.path.join(tmp, "ski_bus_station.data.json"))
        ok(text == read(os.path.join(HERE, "..", "ski_bus_station.data.json")), "S1 ski_bus_station.data.json in the repo is old: copy the new one over it")
        data = json.loads(text)
        print(f"[bus_station] S1 {rep['tris']} glass {rep['glass']}, data file the same")

        faces = {}
        for r in data["board"]:
            faces.setdefault(r["face"], []).append(r)
            off = sum((a - b) ** 2 for a, b in zip(r["at"], r["center"])) ** 0.5
            ok(0.0125 < off < 0.0145, f"S2 {r['face']} {r['field']}: the tile is {off:.3f} m from the plate")
        ok(len(faces) == 10 and all([r["field"] for r in f] == ["hour 10", "hour 1", "minute 10", "minute 1", "seats 10", "seats 1"] for f in faces.values()),
           f"S2 the fields of the board: { {k: len(v) for k, v in faces.items()} }")
        for face, rows in faces.items():
            cls = N.GLYPH_CLASSES["T6" if face.startswith("pylon") else "T7"]
            ok(cls["cap_max"] <= rows[0]["height"], f"S2 {face}: a digit of {cls['cap_max']} m in a field of {rows[0]['height']} m")
        print(f"[bus_station] S2 {len(data['board'])} digits on {len(faces)} faces")

        sides, PAINT = {}, [o for o, _key in S.walk() + S.bay_numbers() + S.stop_lines()]
        for o in PAINT:
            level = all(p.normal.z > 0.99 for p in o.data.polygons)
            ok(level or all(abs(p.normal.z) < 0.01 for p in o.data.polygons), f"S6 {o.name}: tops and sides in one part")
            sides.setdefault(level, []).append(o.name)
        ok(len(sides[True]) == len(sides[False]) == 15 and all(n.split("_")[2][0] == "s" for n in sides[False]), f"S6 paint without sides of its own: {sides}")
        for o in (o for o in PAINT if o.name.startswith("pad_num_") and "_s" not in o.name):
            k, V = int(o.name.split("_")[2].split(".")[0]), [o.matrix_world @ v.co for v in o.data.vertices]
            (x0, x1), (y0, y1) = ((min(v[i] for v in V), max(v[i] for v in V)) for i in (0, 1))
            near, far = S.xd(S.curb_d(k)), S.xd(S.curb_d(k + 1) - 3.0)
            ok(far + 1.0 < x0 and x1 < near - 1.0, f"S6 number {k + 1} is not in the middle of its bay: x {x0:.2f}..{x1:.2f} in {far:.2f}..{near:.2f}")
            ok(S.BUS_Y - 12.32 / 2 + 0.3 < y0 and y1 < S.STOP_LINE[0] - 2.0, f"S6 number {k + 1} shows behind a parked coach or is too far in: y {y0:.2f}..{y1:.2f}")
            ok(x1 - x0 <= 1.5 and 2.0 <= y1 - y0 <= 2.5, f"S6 number {k + 1} is {x1 - x0:.2f} x {y1 - y0:.2f} m")
            if k == 3:                                       # a driver looks to +y with +x on the right: the stem of the 4 stands right, its foot is near
                foot = [v.x for v in V if v.y < y0 + 0.05]
                ok(min(foot) > (x0 + x1) / 2, "S6 the 4 does not read upright for a driver")
        print("[bus_station] S6 four numbers inside the bays, upright for the driver")

        c = draft(tmp)
        if c:
            got = nets(c)
            ok(got[:12] == lanes(), f"S3 the lanes differ from the tested ones: {got[:12]}")
            ok(len(got) == 16 and all(g[0] == WALK and g[1] >= 10 for g in got[12:]), f"S3 the path under the walk: {got[12:]}")
            for o in c["ObjectSubObjects"]["m_SubObjects"]["$rcontent"]:
                p = o["m_Position"]
                ok(abs(p["x"]) <= 20 and abs(p["z"]) <= 20 and 0 <= p["y"] < 5, f"S3 off the lot: {o['m_Object']} {p}")
                ok(o["m_ParentMesh"] == (0 if p["y"] > 0 else -1), f"S3 parent mesh of {o['m_Object']}")
            ok(nets(draft(tmp, "--no-walk-path")) == lanes(), "S3 --no-walk-path leaves other lanes than the 12")
            print(f"[bus_station] S3 {len(got)} lanes and paths, {len(c['ObjectSubObjects']['m_SubObjects']['$rcontent'])} sub-objects")

        call(B.main, ["--out", os.path.join(tmp, "dry"), "--dry-pack"])
        if not QUICK:
            (d0, m0), (_d1, m1) = finish(tmp, "fin0"), finish(tmp, "fin1")
            ok(m0["hashes"] == m1["hashes"], f"S5 mesh hashes differ: {m0['hashes']} vs {m1['hashes']}")
            png = [{f: r["sha1"] for f, r in m["files"].items() if f.endswith(".png")} for m in (m0, m1)]
            ok(len(png[0]) == 5 and png[0] == png[1], f"S5 PNGs differ: {png}")
            t = m0["tris"]
            ok([t["lod0"], t["lod1"], t["lod2"], t["glass"]] == [LOD[0], BAKED1, LOD[2], GLASS], f"S5 triangles {t}")
            ok(sum(f.endswith(".fbx") for f in m0["files"]) == 5, f"S5 files {sorted(m0['files'])}")
            for f, r in m0["files"].items():
                with open(os.path.join(d0, f), "rb") as fh:
                    ok(hashlib.sha1(fh.read()).hexdigest() == r["sha1"], f"S5 the manifest is old for {f}")
            b = m0.get("bounds_game_m") or {}
            ok(b.get("min") == [-12.3, 0.0, -19.75] and b.get("max") == [13.8, 8.45, 19.75], f"S5 bounds {b}")
            shared = json.loads(read(os.path.join(d0, "settings.json")))["sharedAssets"]
            ok(all(shared.get(f"{S.NAME}_LOD{k}_Emissive.png") == f"{S.NAME}_Emissive.png" for k in (1, 2)), "S5 a far level has no emissive map")
            print("[bus_station] S5 reduced finish x 2 SAME")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    if FAILS:
        print(f"FAIL test_bus_station: {len(FAILS)} check(s)")
        for f in FAILS:
            print("   ", f)
        sys.exit(1)
    print(f"PASS test_bus_station: {'quick (S1 to S4)' if QUICK else 'S1 to S5'} ({time.perf_counter() - t0:.0f} s)")


if __name__ == "__main__":
    try:
        main()
    except SystemExit:
        raise
    except Exception:  # noqa: BLE001
        traceback.print_exc()
        print("FAIL test_bus_station")
        sys.exit(1)
