"""
cs2_winmap.py - which vanilla interior-atlas tile a `_Win` room shows in the game (r165).

Field rule (r165 probe, 2026-12-13, docs/research/field/2026-12-13/r165-warmwin/):
  The tile is NOT the room's UV cell id. The importer numbers its rooms 0, 1, 2, ... in its own build order
  (WindowsPostProcessor.BuildRooms, RoomIndex) and bakes that number as the "window index" into the vertex color.
  The interior shader shows atlas tile n = RoomIndex % 16 of the keyword's 4x4 atlas: column n % 4, row n // 4 counted
  from the BOTTOM of the atlas image (image row from the top = 3 - n // 4). The UV cell id (0-24) only decides which
  panes form one room. Measured on one probe with four facades (room offsets 0 / 25 / 50 / 75 gave tile shifts
  0 / 9 / 2 / 11 = the offsets mod 16), two atlases (CommercialHigh, ResidentialHigh) and three instances.

  Consequence: a pool of "warm ids" cannot pick warm tiles. What decides a tile is the room's position in the
  importer's list, which follows the `_Win` index-buffer order AFTER the import's GPU optimization
  (FBXImporter optimizeForGPU = true -> PipelinePlugin, meshoptimizer inside). The deterministic lever that does not
  depend on that order is the ATLAS: the keyword in the file name. Keywords whose atlas has no cold tile
  (COLD_TILES empty) give warm panes whatever the order.

The importer's room build (decompile 1.6.2 Colossal.AssetPipeline, PostProcessors.InteriorMapping):
  1. Islands = triangles connected through shared vertices, in the order of their first triangle.
  2. One window per island; floors from height slices (ExtractFloors); room = int(v*5)*5 + int(u*5) of the window's
     first triangle's first vertex; later windows merge into the earliest window with the same floor + room that
     touches or lies < 0.5 m away (union height <= 4 m); windows whose islands face different ways split and move to
     the END of the list.
  3. One room per window; later rooms merge into the earliest room with the same floor + room id within 2 m.
  4. RoomIndex = position in that list.
  5. The picture of a room spans the room bounds along the wall and the floor height (room_uvs), not one window.
predict_rooms() replays steps 1-4, optionally after gpu_order() (a replay of meshoptimizer's overdraw sort as
recalled from its source, UNVERIFIED: on lodge N it matched the three ground-floor shop windows and missed the hall
gable by 3 rooms). Use it for previews only, never as a gate. Each LOD `_Win` mesh is imported on its own.

The module is pure numpy.
"""

import math

import numpy as np

# ---------------------------------------------------------------------------------------------------------------
# Atlas keyword and tiles
# ---------------------------------------------------------------------------------------------------------------

# SettingsImporter.cs:295-301 (1.6.2): the importer tries these substrings of the model file name in this order;
# anything else gets the Default atlas (plus Office decoration; "Residential" names get Residential decoration).
KEYWORD_ORDER = ("Industrial", "Office", "ResidentialHigh", "ResidentialLow", "CommercialHigh", "CommercialLow")
KEYWORDS = KEYWORD_ORDER + ("Default",)

# Cold tiles per atlas, by tile number n = RoomIndex % 16 (column n % 4, row n // 4 from the atlas BOTTOM).
# From the shipped atlas PNGs (<CS2>/Cities2_Data/Content/Game/.ModdingToolchain/shared_assets_fallback/
# *_InteriorAtlas.png: per-tile mean color + a look at each tile) and the r165 night shots. Cold = a cyan, blue or
# teal room, a neon / club room, or a bare white room that glares white at night (Default). Gray shops and offices
# count as neutral, not cold.
COLD_TILES = {
    "CommercialHigh": frozenset({4, 10, 11, 13}),       # 4 club lights, 10 cyan, 11 neon strips, 13 blue floor
    "Default": frozenset({1, 9, 11, 12, 13}),           # 1 teal, 12 blue floor, 9 / 11 / 13 bare white
    "Office": frozenset({10}),                          # 10 cyan-gray office; the rest neutral white offices
    "ResidentialHigh": frozenset({0}),                  # 0 blue sea-view window; the rest warm-white homes
    "ResidentialLow": frozenset({13}),                  # 13 teal-green wall; the rest lamp-lit bedrooms
    "CommercialLow": frozenset(),                       # kiosks, cafe, book and clothes shops, wood rooms
    "Industrial": frozenset(),                          # workshops, white to amber light (not a lodge look)
}

# Warm / lodge-like tiles (wood, red, lamp light). Neither cold nor warm = neutral.
WARM_TILES = {
    "CommercialHigh": frozenset({1, 2, 3, 5, 6, 7, 8, 15}),
    "Default": frozenset({0, 2, 3, 4, 5, 8, 10, 14, 15}),
    "CommercialLow": frozenset({1, 2, 4, 7, 8, 9, 13, 15}),
    "Industrial": frozenset({1, 2, 4, 5, 6, 8, 12, 14, 15}),        # tile mean red / blue over 1.15 (linear)
    "ResidentialHigh": frozenset({4, 7, 9, 10, 11, 12, 14, 15}),
    "ResidentialLow": frozenset({0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 15}),
}


def keyword_of(name):
    """Interior atlas keyword the importer picks for a model file name."""
    for k in KEYWORD_ORDER:
        if k in name:
            return k
    return "Default"


def atlas_file(keyword):
    """File name of the vanilla atlas for a keyword (shared_assets_fallback)."""
    return "Default_InteriorAtlas.png" if keyword == "Default" else f"{keyword}01_InteriorAtlas.png"


def tile_of(room_index):
    """Atlas tile of a room: (n, column, row from the TOP of the atlas image)."""
    n = int(room_index) % 16
    return n, n % 4, 3 - n // 4


def is_cold(keyword, room_index):
    return tile_of(room_index)[0] in COLD_TILES[keyword]


def order_free_warm(keyword):
    """True when every room of this atlas avoids the cold tiles, whatever the importer's room order."""
    return not COLD_TILES[keyword]


# ---------------------------------------------------------------------------------------------------------------
# Importer replay (pure)
# ---------------------------------------------------------------------------------------------------------------

def _bounds_of(points):
    p = np.asarray(points, dtype=float)
    return p.min(0), p.max(0)


def _intersects(a, b):
    (amin, amax), (bmin, bmax) = a, b
    return bool(np.all(amin <= bmax) and np.all(amax >= bmin))


def _closest(a, b):
    (amin, amax), (bmin, bmax) = a, b
    d = 0.0
    for i in range(3):
        if amin[i] > bmax[i]:
            d += (bmax[i] - amin[i]) ** 2
        elif bmin[i] > amax[i]:
            d += (amax[i] - bmin[i]) ** 2
    return math.sqrt(d) if d > 0 else 0.0


def _encap(a, b):
    return np.minimum(a[0], b[0]), np.maximum(a[1], b[1])


def _facing(n):
    # Window.DetectFacing: forward +z, back -z, right +x, left -x, else 16.
    if n[2] > 0.7072:
        return 1
    if -n[2] > 0.7072:
        return 2
    if n[0] > 0.7072:
        return 4
    if -n[0] > 0.7072:
        return 8
    return 16


def _norm(v):
    L = float(np.linalg.norm(v))
    return v / L if L > 0 else v


class _Slice:
    def __init__(self, w):
        self.bounds = (w.bounds[0].copy(), w.bounds[1].copy())
        self.miny, self.maxy = float(w.bounds[0][1]), float(w.bounds[1][1])
        self.windows = [w]
        self._buffer()

    @property
    def height(self):
        return self.maxy - self.miny

    def _buffer(self, eps=0.05):
        h = self.height
        if h > 1.75:
            self.bmax = max(eps, (2.5 - h) * 0.5)
            self.bmin = max(eps, (2.5 - h) * 0.5)
        elif h > 1.0:
            self.bmax = max(eps, (2.5 - h) * 0.4)
            self.bmin = max(eps, (2.5 - h) * 0.6)
        else:
            self.bmax = max(eps, (2.5 - h) * 0.2)
            self.bmin = max(eps, (2.5 - h) * 0.8)

    def _take(self, s, lo, hi):
        self.maxy, self.miny = hi, lo
        for w in s.windows:
            self.bounds = _encap(self.bounds, w.bounds)
            self.windows.append(w)
        s.windows = []

    def conservative_merge(self, s, floor_h):
        if self.maxy < s.miny or self.miny > s.maxy:
            return False
        hi, lo = max(self.maxy, s.maxy), min(self.miny, s.miny)
        if hi - lo > self.height and hi - lo > floor_h:
            return False
        if not _intersects(self.bounds, s.bounds) and not _closest(self.bounds, s.bounds) <= 3.0:
            return False
        self._take(s, lo, hi)
        self._buffer()
        return True

    def merge(self, s, floor_h):
        if not self.windows or not s.windows:
            return False
        # Slice.Merge compares EstimatedFloorMin > EstimatedFloorMax of ITSELF (decompile as written).
        if self.maxy + self.bmax < s.miny - s.bmin or self.miny - self.bmin > self.maxy + self.bmax:
            return False
        hi, lo = max(self.maxy, s.maxy), min(self.miny, s.miny)
        if hi - lo > self.height and hi - lo > floor_h:
            return False
        self._take(s, lo, hi)
        self._buffer(0.0)
        return True


def _scored(cur, tgt):
    d = _closest(cur.bounds, tgt.bounds)
    if d < 5.0:
        if cur.bounds[1][1] < tgt.bounds[0][1]:
            return tgt.bounds[0][1] - cur.bounds[1][1]
        if cur.bounds[0][1] > tgt.bounds[1][1]:
            return cur.bounds[0][1] - tgt.bounds[1][1]
        return 0.0
    return d


def _extract_floors(windows, floor_h):
    sl = sorted((_Slice(w) for w in windows), key=lambda s: s.miny)    # .NET List.Sort is unstable on ties
    for num in range(len(sl) - 1, -1, -1):
        for i in range(num):
            if sl[i].conservative_merge(sl[num], floor_h):
                del sl[num]
                break
    scored = []
    for num2 in range(len(sl) - 1, -1, -1):
        for j in range(num2):
            d = _scored(sl[j], sl[num2])
            if 20.0 >= d:
                scored.append((d, sl[j], sl[num2]))
    scored.sort(key=lambda t: t[0])
    for _, tgt, src in scored:
        tgt.merge(src, floor_h)
    sl = [s for s in sl if s.windows]
    for num3 in range(len(sl) - 1, -1, -1):
        for num4 in range(num3):
            if sl[num4].merge(sl[num3], floor_h):
                del sl[num3]
                break
    for k, s in enumerate(sl):
        for w in s.windows:
            w.floor = k
            # Slice.FloorBounds: the lower margin goes down, the upper one is subtracted too (decompile as written)
            w.floor_y = (float(s.bounds[0][1]) - s.bmin, float(s.bounds[1][1]) - s.bmax)


class _Window:
    def __init__(self, islands, tri_bounds):
        self.islands = list(islands)
        b = None
        for isl in self.islands:
            for t in isl:
                b = tri_bounds[t] if b is None else _encap(b, tri_bounds[t])
        self.bounds = b
        self.floor = -1
        self.floor_y = (0.0, 0.0)
        self.room = -1
        self.empty = False
        self.normal = None

    @property
    def tris(self):
        for isl in self.islands:
            yield from isl

    def merge(self, w):
        if self.empty or w.empty or self.floor != w.floor or self.room != w.room:
            return False
        if _intersects(w.bounds, self.bounds) or _closest(w.bounds, self.bounds) < 0.5:
            lo = min(self.bounds[0][1], w.bounds[0][1])
            if max(self.bounds[1][1], w.bounds[1][1]) - lo > 4.0:
                return False
            self.bounds = _encap(self.bounds, w.bounds)
            self.islands += w.islands
            w.empty, w.islands = True, []
            return True
        return False


def _update_cache(tri, ts, cache_size, stamp):
    misses = 0
    for v in tri:
        if stamp[0] - ts.get(v, 0) > cache_size:
            ts[v] = stamp[0]
            stamp[0] += 1
            misses += 1
    return misses


def gpu_order(positions, tris, threshold=1.05, cache_size=16):
    """Triangle order after meshoptimizer's overdraw pass (meshopt_optimizeOverdraw, as recalled from its source:
    hard clusters start at full 3-miss triangles of a 16-entry cache, soft clusters split at the cluster ACMR x
    threshold, then a stable counting sort of the clusters by an 11-bit key, the most outward-facing first: key =
    dot(cluster area centroid - mesh index centroid, cluster normal)). The vertex-cache pass is taken as order-
    preserving (it is for disjoint patches). UNVERIFIED against the game's PipelinePlugin; the r165 field shots
    matched it only in part (see the module doc). Returns a list of input triangle numbers in output order."""
    P = np.asarray(positions, dtype=float)
    T = np.asarray(tris, dtype=int).reshape(-1, 3)
    n = len(T)
    if n == 0:
        return []
    ts, stamp, hard = {}, [cache_size + 1], []
    for i in range(n):
        m = _update_cache(T[i], ts, cache_size, stamp)
        if i == 0 or m == 3:
            hard.append(i)
    ts, stamp, soft = {}, [0], []
    for it, start in enumerate(hard):
        end = hard[it + 1] if it + 1 < len(hard) else n
        stamp[0] += cache_size + 1
        cm = sum(_update_cache(T[i], ts, cache_size, stamp) for i in range(start, end))
        thr = threshold * (cm / float(end - start))
        soft.append(start)
        stamp[0] += cache_size + 1
        rm = rf = 0
        for i in range(start, end):
            rm += _update_cache(T[i], ts, cache_size, stamp)
            rf += 1
            if rm / float(rf) <= thr:
                soft.append(i + 1)
                stamp[0] += cache_size + 1
                rm = rf = 0
        if soft[-1] != start:
            soft.pop()
    mesh_c = P[T.reshape(-1)].mean(0)
    data = []
    for k, start in enumerate(soft):
        end = soft[k + 1] if k + 1 < len(soft) else n
        area_sum, cen, nrm = 0.0, np.zeros(3), np.zeros(3)
        for i in range(start, end):
            p0, p1, p2 = P[T[i]]
            c = np.cross(p1 - p0, p2 - p0)
            a = float(np.linalg.norm(c))
            cen += (p0 + p1 + p2) * (a / 3.0)
            nrm += c
            area_sum += a
        cen = cen / area_sum if area_sum > 0 else cen
        L = float(np.linalg.norm(nrm))
        nrm = nrm / L if L > 0 else nrm
        data.append(float(np.dot(cen - mesh_c, nrm)))
    dmax = max([1e-3] + [abs(d) for d in data])
    bits = 11
    scale = (1 << bits) - 1
    keys = []
    for d in data:
        v = 0.5 - 0.5 * (d / dmax)
        v = min(max(v, 0.0), 1.0)
        keys.append(int(v * scale + 0.5) & scale)
    order = sorted(range(len(soft)), key=lambda k: keys[k])      # stable, like the counting sort
    out = []
    for k in order:
        start = soft[k]
        end = soft[k + 1] if k + 1 < len(soft) else n
        out.extend(range(start, end))
    return out


def predict_rooms(positions, normals, uvs, tris, floor_h=3.0, max_window_distance=2.0, optimize=True):
    """Replay the importer's room build on one `_Win` mesh (optimize=True first replays the GPU reorder, gpu_order).

    positions / normals: (V, 3) in the importer frame (meters, Y up; mirroring does not change the result).
    uvs: (V, 2). tris: (T, 3) vertex indices in index-buffer order (vertices already split per UV like the game's
    mesh). Returns a list of rooms in RoomIndex order: dicts {index, cell, floor, tris: [triangle numbers], tile,
    bounds: (min, max) = Room.Bounds, windows: [{facing, normal, tris}]}."""
    P = np.asarray(positions, dtype=float)
    N = np.asarray(normals, dtype=float)
    UV = np.asarray(uvs, dtype=float)
    T0 = np.asarray(tris, dtype=int).reshape(-1, 3)
    perm = gpu_order(P, T0) if optimize else list(range(len(T0)))
    T = T0[perm] if len(perm) else T0
    tri_bounds = [_bounds_of(P[t]) for t in T]
    # 1. islands through shared vertex indices, in first-triangle order (iterative Island.RecursiveAdd)
    by_vert = {}
    for ti, t in enumerate(T):
        for v in t:
            by_vert.setdefault(int(v), []).append(ti)
    added = np.zeros(len(T), dtype=bool)
    islands = []
    for ti in range(len(T)):
        if added[ti]:
            continue
        isl, stack = [], [ti]
        added[ti] = True
        while stack:
            cur = stack.pop()
            isl.append(cur)
            for v in T[cur]:
                for nb in by_vert[int(v)]:
                    if not added[nb]:
                        added[nb] = True
                        stack.append(nb)
        isl.sort()
        islands.append(isl)
    # 2. windows
    windows = [_Window([isl], tri_bounds) for isl in islands]
    _extract_floors(windows, floor_h)
    for w in windows:
        first = w.islands[0][0]
        u, v = UV[T[first][0]] * 5.0
        w.room = int(v) * 5 + int(u)
    for num in range(len(windows) - 1, -1, -1):
        for i in range(num):
            if windows[i].merge(windows[num]):
                del windows[num]
                break

    def calc_normal(w):
        s = np.zeros(3)
        for t in w.tris:
            for v in T[t]:
                s += _norm(N[v])
        w.normal = _norm(s)

    for w in windows:
        calc_normal(w)
    split_out = []
    for num2 in range(len(windows) - 1, -1, -1):
        w = windows[num2]
        if len(w.islands) == 1:
            continue
        own = _facing(w.normal)
        groups, mixed = {}, False
        for isl in w.islands:
            s = np.zeros(3)
            for t in isl:
                for v in T[t]:
                    s += _norm(N[v])
            s = _norm(s)
            f = _facing(s)
            if f != own and float(np.dot(s, w.normal)) > 0.2588:
                f = own
            groups.setdefault(f, []).append(isl)
            mixed = mixed or f != own
        if not mixed:
            continue
        for f, isls in groups.items():
            parts = [_Window([isl], tri_bounds) for isl in isls]
            for p in parts:
                p.floor, p.floor_y, p.room = w.floor, w.floor_y, w.room
            for n3 in range(len(parts) - 1, -1, -1):
                for k in range(n3):
                    if parts[k].merge(parts[n3]):
                        del parts[n3]
                        break
            split_out.extend(parts)
        del windows[num2]
    for p in split_out:
        calc_normal(p)
    windows.extend(split_out)
    # 3. rooms
    rooms = []
    for w in windows:
        lo, hi = w.bounds[0] - np.array([0.05, 0, 0.05]), w.bounds[1] + np.array([0.05, 0, 0.05])
        lo[1], hi[1] = min(lo[1], w.floor_y[0]), max(hi[1], w.floor_y[1])      # a room is as high as its floor
        rooms.append({"floor": w.floor, "cell": w.room, "windows": [w], "bounds": (lo, hi)})
    for num in range(len(rooms) - 1, -1, -1):
        r = rooms[num]
        for i in range(num):
            o = rooms[i]
            if o["floor"] != r["floor"] or o["cell"] != r["cell"]:
                continue
            if _intersects(o["bounds"], r["bounds"]) or _closest(o["bounds"], r["bounds"]) <= max_window_distance:
                o["windows"] += r["windows"]
                o["bounds"] = _encap(o["bounds"], r["bounds"])
                del rooms[num]
                break
    out = []
    for j, r in enumerate(rooms):
        ts = sorted(int(perm[t]) for w in r["windows"] for t in w.tris)
        out.append({"index": j, "cell": r["cell"], "floor": r["floor"], "tris": ts,
                    "tile": tile_of(j)[0], "bounds": r["bounds"],
                    "windows": [{"facing": _facing(w.normal), "normal": w.normal,
                                 "tris": sorted(int(perm[t]) for t in w.tris)} for w in r["windows"]]})
    return out


def room_uvs(positions, tris, rooms):
    """The room picture of every triangle corner, as the importer bakes it (WindowsPostProcessor.UpdateUVs): one picture
    spans the whole room side: the room bounds along the wall, the floor height up. rooms = predict_rooms(...). The
    importer counts both axes the other way. Here they read as seen from outside. That the game's shader does not mirror
    the picture left to right is an assumption.

    Returns (uv (T, 3, 2) with u to the viewer's right and v up, size (T, 2) = picture width and height in meters,
    room index (T,)). A room is stretched when size[0] / size[1] is far from 1: the atlas tiles are square."""
    P = np.asarray(positions, dtype=float)
    T = np.asarray(tris, dtype=int).reshape(-1, 3)
    uv, size, idx = np.zeros((len(T), 3, 2)), np.zeros((len(T), 2)), np.full(len(T), -1, dtype=int)
    for r in rooms:
        lo, hi = r["bounds"]
        c, ext = (lo + hi) / 2.0, hi - lo
        for w in r["windows"]:
            n = w["normal"]
            right = _norm(np.cross(n, np.array([0.0, 1.0, 0.0])))
            up = np.cross(right, n)
            if w["facing"] == 16:                        # a slanted wall: the picture spans the window alone
                q = P[T[w["tris"]].reshape(-1)] - c
                wh = np.array([np.ptp(q @ right), np.ptp(q @ up)])
            else:
                wh = np.array([ext[0] if w["facing"] in (1, 2) else ext[2], ext[1]])
            for t in w["tris"]:
                q = P[T[t]] - c
                q = q - np.outer(q @ n, n)
                uv[t, :, 0] = 0.5 + (q @ right) / (wh[0] * 1.0001)
                uv[t, :, 1] = 0.5 + (q @ up) / (wh[1] * 1.0001)
                size[t], idx[t] = wh, r["index"]
    return uv, size, idx
