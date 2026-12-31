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
S7  the ground (ski_bus_station_ground.py): triangle pins, the edge under the terrain, islands and paint inside the slab. With the bake: two
    runs give the same four PNGs and meshes.

--quick runs S1 to S4, S6 and S7 (no bake: a light job).
"""
import argparse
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
import ski_bus_station_ground as GR          # noqa: E402

REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
QUICK = "--quick" in sys.argv
LOD, GLASS, BAKED = [7250, 2279, 329], 28, [2279, 330]      # the released mesh: a change here is a new model
GROUND = [315, 217, 98]                                    # the same for its ground
ROAD, CAR, WALK = "81c9e0309f4803a4a954aff614f9e944", "54aa39404a85cc74cbe22cea747b59c6", "934ebd9cc66c40041bc631f0c53821d0"
GROUND_ID = "CID:9f36bd9583d6fc600cd5c82d83d18a80"          # SkiBusStationGround: the code holds the snow of this object at zero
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

        for k in range(S.BAYS):
            e = GR.bay_number(k)                             # plan coordinates (y, d): d grows away from the street
            (y0, y1), (d0, d1) = ((min(p[i] for q in e for p in q), max(p[i] for q in e for p in q)) for i in (0, 1))
            near, far = S.curb_d(k), S.curb_d(k + 1) - 3.0
            ok(near + 1.0 < d0 and d1 < far - 1.0, f"S6 number {k + 1} is not in the middle of its bay: d {d0:.2f}..{d1:.2f} in {near:.2f}..{far:.2f}")
            ok(S.BUS_Y - 12.32 / 2 + 0.3 < y0 and y1 < S.STOP_LINE[0] - 2.0, f"S6 number {k + 1} shows behind a parked coach or is too far in: y {y0:.2f}..{y1:.2f}")
            ok(d1 - d0 <= 1.5 and 2.0 <= y1 - y0 <= 2.5, f"S6 number {k + 1} is {d1 - d0:.2f} x {y1 - y0:.2f} m")
            if k == 3:                                       # a driver looks to +y with the street on the right: the stem of the 4 stands right, its foot is near
                foot = [p[1] for q in e for p in q if p[0] < y0 + 0.05]
                ok(max(foot) < (d0 + d1) / 2, "S6 the 4 does not read upright for a driver")
        print("[bus_station] S6 four numbers inside the bays, upright for the driver")

        tris, box = GR.run(argparse.Namespace(out=os.path.join(tmp, "ground"), tex=1024, ao_samples=4, mesh_only=True))
        ok(list(tris.values()) == GROUND, f"S7 triangles {tris}, wanted {GROUND}")
        ok(all(a + b <= c for a, b, c in zip(LOD, GROUND, (8000, 2524, 500))), f"S7 station and ground together are over the budget: {LOD} + {GROUND}")
        ok(box["min"][1] <= -0.035 and box["max"][1] == S.SLAB, f"S7 the edge of the slab must end under the terrain (3.1 cm): {box}")
        ok(max(abs(box["min"][0]), box["max"][0], -box["min"][2]) <= 20.0 and 20.2 < box["max"][2] <= 20.35, f"S7 the ground leaves the lot, or does not reach under the sidewalk: {box}")
        flat = GR.inset(GR.OUTER)
        holes = [[p[:2] for p in ring] for _n, ring, _t, _r in GR.islands()]
        ok(all(GR.inside(p, flat) for h in holes for p in h), "S7 an island reaches over the slab's edge")
        for e in GR.white_paint():                           # paint on the flat asphalt only
            for q in e:
                ok(GR.inside(q[0], flat) and not any(GR.inside(q[0], h) for h in holes), f"S7 paint off the asphalt at {q[0]}")
        for k, (x, _y, z) in enumerate(data["walk"][3:6]):
            ok(GR.inside((-x, S.HALF - z), flat) and not any(GR.inside((-x, S.HALF - z), h) for h in holes), f"S7 the walk beside bay {k + 1} is not on the slab")
        print(f"[bus_station] S7 ground {tris}, bounds {box}")

        c = draft(tmp)
        if c:
            got = nets(c)
            ok(got[:12] == lanes(), f"S3 the lanes differ from the tested ones: {got[:12]}")
            ok(len(got) == 18 and all(g[0] == WALK and g[1] >= 10 for g in got[12:]), f"S3 the path under the walk: {got[12:]}")
            ys = {n["m_BezierCurve"][q]["y"] for n in c["ObjectSubNets"]["m_SubNets"]["$rcontent"][:12] for q in "abcd"}
            ok(ys == {S.FLUSH}, f"S3 the lanes do not lie on the asphalt: {ys}")
            ground = [o for o in c["ObjectSubObjects"]["m_SubObjects"]["$rcontent"] if o["m_Object"] == GROUND_ID]
            ok(len(ground) == 1 and ground[0]["m_ParentMesh"] == 0 and [ground[0]["m_Position"][q] for q in "xyz"] == [0, 0, 0], f"S3 the ground object: {ground}")
            for o in (o for o in c["ObjectSubObjects"]["m_SubObjects"]["$rcontent"] if o not in ground):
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
            ok([t["lod0"], t["lod1"], t["lod2"], t["glass"]] == [LOD[0], *BAKED, GLASS], f"S5 triangles {t}")
            ok(sum(f.endswith(".fbx") for f in m0["files"]) == 5, f"S5 files {sorted(m0['files'])}")
            for f, r in m0["files"].items():
                with open(os.path.join(d0, f), "rb") as fh:
                    ok(hashlib.sha1(fh.read()).hexdigest() == r["sha1"], f"S5 the manifest is old for {f}")
            b = m0.get("bounds_game_m") or {}
            ok(b.get("min") == [-11.25, 0.05, -19.47] and b.get("max") == [12.6, 8.45, 19.1], f"S5 bounds {b}")
            shared = json.loads(read(os.path.join(d0, "settings.json")))["sharedAssets"]
            ok(all(shared.get(f"{S.NAME}_LOD{k}_Emissive.png") == f"{S.NAME}_Emissive.png" for k in (1, 2)), "S5 a far level has no emissive map")
            print("[bus_station] S5 reduced finish x 2 SAME")
            men = []
            for tag in ("g0", "g1"):
                GR.run(argparse.Namespace(out=os.path.join(tmp, tag), tex=1024, ao_samples=4, mesh_only=False))
                men.append(json.loads(read(os.path.join(tmp, tag, GR.NAME, f"{GR.NAME}.manifest.json"))))
            png = [{f: r["sha1"] for f, r in m["files"].items() if f.endswith(".png")} for m in men]
            ok(len(png[0]) == 4 and png[0] == png[1] and men[0]["hashes"] == men[1]["hashes"], f"S7 two bakes of the ground differ: {png}")
            print("[bus_station] S7 ground bake x 2 SAME")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    if FAILS:
        print(f"FAIL test_bus_station: {len(FAILS)} check(s)")
        for f in FAILS:
            print("   ", f)
        sys.exit(1)
    print(f"PASS test_bus_station: {'quick (no bake)' if QUICK else 'S1 to S7'} ({time.perf_counter() - t0:.0f} s)")


if __name__ == "__main__":
    try:
        main()
    except SystemExit:
        raise
    except Exception:  # noqa: BLE001
        traceback.print_exc()
        print("FAIL test_bus_station")
        sys.exit(1)
