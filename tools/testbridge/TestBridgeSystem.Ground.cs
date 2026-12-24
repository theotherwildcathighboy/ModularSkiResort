// Ops "sites", "net" and "doze": what stands on and below the ground. `sites` looks for free spots of a lot size beside a road, `net` reads what
// crosses a planned line and at which height, `doze` removes one thing by id or point, tunnels too. Lots are BuildingData.m_LotSize x 8 m with
// the front at local +z (BuildingUtils.cs:168). A net's height range and width come from its composition (NetCompositionData). `doze` marks the
// thing Deleted, as the game does for a condemned building (CondemnedBuildingSystem.cs:39); SubElementDeleteSystem then takes a building's own
// nets and areas. Only `doze` writes. The game has the last word on a spot: `hover` tells. Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Colossal.Entities;
using Colossal.Mathematics;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const float GroundCellM = 8f;
        private const float GroundBelowM = 3f;        // a net this far under the ground is a tunnel or a pipe, not a street in a cut
        private const int GroundMostSpots = 6000;     // spots tried per call; with more roads the steps along them get longer

        /// <summary>A rectangle on the map. Forward = the side with the front.</summary>
        private struct GroundLot
        {
            public Entity Entity;
            public float2 At, Forward, Half;   // Half: half the width, half the depth

            public float2 Right => new float2(Forward.y, -Forward.x);

            public float Reach => math.length(Half);

            /// <summary>Meters from the rectangle, 0 inside.</summary>
            public float Distance(float2 p)
            {
                float2 d = p - At;
                return math.length(math.max(0f, math.abs(new float2(math.dot(d, Right), math.dot(d, Forward))) - Half));
            }

            /// <summary>Two rectangles overlap unless one of their four axes parts them.</summary>
            public bool Overlaps(GroundLot b)
            {
                float2 d = b.At - At;
                foreach (float2 axis in new[] { Right, Forward, b.Right, b.Forward })
                {
                    float reach = math.abs(math.dot(axis, Right)) * Half.x + math.abs(math.dot(axis, Forward)) * Half.y
                        + math.abs(math.dot(axis, b.Right)) * b.Half.x + math.abs(math.dot(axis, b.Forward)) * b.Half.y;
                    if (math.abs(math.dot(axis, d)) >= reach)
                        return false;
                }
                return true;
            }
        }

        /// <summary>A piece of road, track, pipe or cable.</summary>
        private struct GroundNet
        {
            public Entity Entity;
            public Bezier4x3 Curve;
            public float Length, HalfWidth;
            public Bounds1 Heights;   // of its body, from the height of its curve
        }

        private List<GroundLot> GroundLots(float2 near, float radius)
        {
            var lots = new List<GroundLot>();
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
            using NativeArray<Game.Objects.Transform> places = query.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp);
            using NativeArray<PrefabRef> prefabs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (!EntityManager.TryGetComponent(prefabs[i].m_Prefab, out BuildingData data))
                    continue;
                float3 forward = math.mul(places[i].m_Rotation, new float3(0f, 0f, 1f));
                var lot = new GroundLot
                {
                    Entity = entities[i], At = places[i].m_Position.xz, Forward = math.normalizesafe(forward.xz, new float2(0f, 1f)), Half = (float2)data.m_LotSize * GroundCellM / 2f,
                };
                if (math.distance(lot.At, near) <= radius + lot.Reach)
                    lots.Add(lot);
            }
            return lots;
        }

        private List<GroundNet> GroundNets(float2 near, float radius)
        {
            var nets = new List<GroundNet>();
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
            using NativeArray<Curve> curves = query.ToComponentDataArray<Curve>(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                Bezier4x2 line = curves[i].m_Bezier.xz;
                if (math.distance(line.a, near) - curves[i].m_Length > radius || MathUtils.Distance(line, near, out float _) > radius)
                    continue;
                var net = new GroundNet { Entity = entities[i], Curve = curves[i].m_Bezier, Length = curves[i].m_Length, HalfWidth = RoadHalfWidth(entities[i]) };
                if (EntityManager.TryGetComponent(entities[i], out Composition made) && EntityManager.TryGetComponent(made.m_Edge, out NetCompositionData body))
                {
                    net.HalfWidth = body.m_Width / 2f;
                    net.Heights = body.m_HeightRange;
                }
                nets.Add(net);
            }
            return nets;
        }

        /// <summary>Where a net comes closest to this lot, or false when its body stays outside.</summary>
        private static bool GroundTouches(GroundLot lot, GroundNet net, out float3 at)
        {
            at = default;
            float best = net.HalfWidth;
            int steps = math.max(2, (int)math.ceil(net.Length / 4f));
            bool found = false;
            for (int i = 0; i <= steps; i++)
            {
                float3 p = MathUtils.Position(net.Curve, i / (float)steps);
                float m = lot.Distance(p.xz);
                if (m >= best)
                    continue;
                best = m;
                at = p;
                found = true;
            }
            return found;
        }

        private float GroundHeight(float3 at) => at.y - TerrainHeight(at.x, at.z);

        /// <summary>The building or line that a net belongs to, or null.</summary>
        private string GroundOwner(Entity e) => EntityManager.HasComponent<Owner>(e) && TopOwner(e) != e ? TopOwnerName(e) : null;

        // ---- sites ----

        private JObject SitesCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            float3 near = TransitNear(args["near"]) ?? throw new ArgumentException("sites: near=x,z,radius (or an id or prefab name), and prefab= or lot=width,depth in cells of 8 m");
            int2 cells = SitesLot(args);
            float2 size = (float2)cells * GroundCellM;
            float steep = (float?)args["rise"] ?? 4f;
            int limit = math.clamp((int?)args["limit"] ?? 5, 1, 50);
            float far = near.z + math.cmax(size) * 2f;
            List<GroundLot> lots = GroundLots(near.xy, far);
            List<GroundNet> nets = GroundNets(near.xy, far);
            List<GroundNet> roads = nets.Where(n => EntityManager.HasComponent<ConnectedBuilding>(n.Entity) && math.abs(GroundHeight(MathUtils.Position(n.Curve, 0.5f))) < GroundBelowM).ToList();
            float step = math.max(GroundCellM, roads.Sum(r => r.Length) * 2f / GroundMostSpots);
            WaterSurfaceData<SurfaceWater> water = World.GetOrCreateSystemManaged<WaterSystem>().GetSurfaceData(out JobHandle filled);
            filled.Complete();

            var spots = new List<Site>();
            int tried = 0, wet = 0, sloped = 0;
            foreach (GroundNet road in roads)
            {
                int steps = math.max(1, (int)(road.Length / step));
                for (int i = 0; i < steps * 2; i++)
                {
                    float t = (i / 2 + 0.5f) / steps;
                    float2 along = math.normalizesafe(MathUtils.Tangent(road.Curve, t).xz, new float2(1f, 0f));
                    float2 away = i % 2 == 0 ? new float2(along.y, -along.x) : new float2(-along.y, along.x);
                    float3 middle = MathUtils.Position(road.Curve, t);
                    var lot = new GroundLot { At = middle.xz + away * (road.HalfWidth + size.y / 2f + 0.5f), Forward = -away, Half = size / 2f };
                    if (math.distance(lot.At, near.xy) > near.z)
                        continue;
                    tried++;
                    float rise = SitesRise(lot, ref water, out bool inWater);
                    wet += inWater ? 1 : 0;
                    sloped += !inWater && rise > steep ? 1 : 0;
                    if (!inWater && rise <= steep)
                        spots.Add(SitesSpot(lot, road.Entity, rise, lots, nets));
                }
            }
            // The best first, then only those that do not overlap a better one
            var chosen = new List<Site>();
            foreach (Site spot in spots.OrderBy(s => s.InTheWay.Count).ThenBy(s => s.Rise + math.distance(s.Lot.At, near.xy) / 200f))
            {
                if (chosen.Count >= limit)
                    break;
                if (!chosen.Any(c => c.Lot.Overlaps(spot.Lot)))
                    chosen.Add(spot);
            }
            int free = spots.Count(s => s.InTheWay.Count == 0);
            var rows = new JArray(chosen.Select(s => SitesRow(s, near.xy)));
            string text = $"{cells.x} x {cells.y} cells: {free} free of {tried} spots beside roads within {near.z:0} m ({sloped} rise more than {steep:0.#} m, {wet} in water)";
            foreach (JToken row in rows)
                text += "\n" + row["text"];
            return new JObject { ["text"] = text, ["lot"] = new JArray(cells.x, cells.y), ["tried"] = tried, ["free"] = free, ["tooSteep"] = sloped, ["inWater"] = wet, ["sites"] = rows };
        }

        private struct Site
        {
            public GroundLot Lot;
            public Entity Road;
            public float Rise;
            public List<Entity> InTheWay;
            public List<(Entity Net, float Height)> Below;
        }

        private int2 SitesLot(JObject args)
        {
            if (args["prefab"] != null)
            {
                Entity prefab = FindPrefabEntity((string)args["prefab"]);
                return EntityManager.TryGetComponent(prefab, out BuildingData data) ? data.m_LotSize : throw new ArgumentException($"sites: {args["prefab"]} is no building");
            }
            int[] v = args["lot"] is JArray list ? list.Select(x => (int)x).ToArray()
                : ((string)args["lot"] ?? "").Split(',', 'x').Where(p => p.Trim().Length > 0).Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
            return v.Length == 2 && v.All(n => n > 0) ? new int2(v[0], v[1]) : throw new ArgumentException("sites: prefab=<a building>, or lot=width,depth in cells of 8 m");
        }

        /// <summary>Highest less lowest ground on the lot.</summary>
        private float SitesRise(GroundLot lot, ref WaterSurfaceData<SurfaceWater> water, out bool inWater)
        {
            float low = float.MaxValue, high = float.MinValue;
            inWater = false;
            int2 steps = math.max(1, (int2)math.round(lot.Half * 2f / GroundCellM));
            for (int i = 0; i <= steps.x; i++)
            {
                for (int k = 0; k <= steps.y; k++)
                {
                    float2 p = lot.At + lot.Right * (i / (float)steps.x * 2f - 1f) * lot.Half.x + lot.Forward * (k / (float)steps.y * 2f - 1f) * lot.Half.y;
                    float y = TerrainHeight(p.x, p.y);
                    low = math.min(low, y);
                    high = math.max(high, y);
                    inWater |= WaterUtils.SampleDepth(ref water, new float3(p.x, y, p.y)) > 0.2f;
                }
            }
            return high - low;
        }

        private Site SitesSpot(GroundLot lot, Entity road, float rise, List<GroundLot> lots, List<GroundNet> nets)
        {
            var site = new Site { Lot = lot, Road = road, Rise = rise, InTheWay = new List<Entity>(), Below = new List<(Entity, float)>() };
            float reach = lot.Reach;
            foreach (GroundLot other in lots)
            {
                if (math.distance(other.At, lot.At) < reach + other.Reach && lot.Overlaps(other))
                    site.InTheWay.Add(other.Entity);
            }
            foreach (GroundNet net in nets)
            {
                if (net.Entity == road || math.distance(net.Curve.a.xz, lot.At) - net.Length > reach + net.HalfWidth || !GroundTouches(lot, net, out float3 at))
                    continue;
                float height = GroundHeight(at);
                if (height < -GroundBelowM)
                    site.Below.Add((net.Entity, height));
                else if (GroundOwner(net.Entity) == null)   // a building's own ways count with the building
                    site.InTheWay.Add(net.Entity);
            }
            return site;
        }

        private JObject SitesRow(Site s, float2 near)
        {
            double yaw = Math.Round((math.degrees(math.atan2(s.Lot.Forward.x, s.Lot.Forward.y)) + 360f) % 360f);
            string[] way = s.InTheWay.Select(NameAndId).ToArray();
            string[] below = s.Below.GroupBy(b => PrefabNameOf(b.Net)).Select(g => $"{g.Key} {-g.Max(b => b.Height):0} m down").ToArray();
            return new JObject
            {
                ["text"] = $"{s.Lot.At.x:0},{s.Lot.At.y:0} yaw {yaw}, rises {s.Rise:0.0} m, by {NameAndId(s.Road)}: " + (way.Length == 0 ? "free" : $"in the way {string.Join(", ", way)}") +
                    (below.Length > 0 ? $"; below: {string.Join(", ", below)}" : ""),
                ["x"] = Math.Round(s.Lot.At.x, 1), ["z"] = Math.Round(s.Lot.At.y, 1), ["yaw"] = yaw, ["m"] = Math.Round(math.distance(s.Lot.At, near)), ["riseM"] = Math.Round(s.Rise, 1),
                ["road"] = NameAndId(s.Road), ["inTheWay"] = new JArray(way),
                ["below"] = new JArray(s.Below.Select(b => new JObject { ["name"] = NameAndId(b.Net), ["heightM"] = Math.Round(b.Height, 1) })),
            };
        }

        // ---- net ----

        private JObject NetCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            List<float3> points = NetPoints(args["points"]);
            float width = (float?)args["width"] ?? 0f;
            if (width <= 0f && args["prefab"] != null)
                width = EntityManager.TryGetComponent(FindPrefabEntity((string)args["prefab"]), out NetGeometryData shape) ? shape.m_DefaultWidth : throw new ArgumentException($"net: {args["prefab"]} is no net");
            if (width <= 0f)
                width = GroundCellM;
            // The planned line, every 2 m or so. A height is above the ground at its point, and the line runs straight between the points, as the tool draws it
            var line = new List<float3>();
            for (int i = 0; i + 1 < points.Count; i++)
            {
                float3 a = points[i], b = points[i + 1];
                a.y += TerrainHeight(a.x, a.z);
                b.y += TerrainHeight(b.x, b.z);
                int steps = math.max(1, (int)math.ceil(math.distance(a.xz, b.xz) / 2f));
                for (int k = i == 0 ? 0 : 1; k <= steps; k++)
                    line.Add(math.lerp(a, b, k / (float)steps));
            }
            float2 middle = (line.Aggregate(new float2(float.MaxValue), (m, p) => math.min(m, p.xz)) + line.Aggregate(new float2(float.MinValue), (m, p) => math.max(m, p.xz))) / 2f;
            float radius = line.Max(p => math.distance(p.xz, middle)) + width;

            var rows = new List<JObject>();
            foreach (GroundNet net in GroundNets(middle, radius))
            {
                Bezier4x2 flat = net.Curve.xz;
                float best = width / 2f + net.HalfWidth, gap = float.MaxValue;
                float3 here = default, there = default;
                bool meets = false;
                foreach (float3 p in line)
                {
                    if (math.distance(net.Curve.a.xz, p.xz) - net.Length > best)
                        continue;
                    float m = MathUtils.Distance(flat, p.xz, out float t);
                    if (m > width / 2f + net.HalfWidth)
                        continue;
                    float3 q = MathUtils.Position(net.Curve, t);
                    // Of all points where the bodies share the ground plan, the one with the least height between them
                    if (math.abs(q.y - p.y) >= gap)
                        continue;
                    gap = math.abs(q.y - p.y);
                    here = p;
                    there = q;
                    meets = true;
                }
                if (meets)
                    rows.Add(NetRow(net, here, there));
            }
            var buildings = new List<JObject>();
            foreach (GroundLot lot in GroundLots(middle, radius))
            {
                float3[] over = line.Where(p => lot.Distance(p.xz) < width / 2f).ToArray();
                if (over.Length > 0)
                    buildings.Add(new JObject { ["name"] = NameAndId(lot.Entity), ["x"] = Math.Round(over[0].x), ["z"] = Math.Round(over[0].z), ["lineHeightM"] = Math.Round(over.Max(p => GroundHeight(p)), 1) });
            }
            rows = rows.OrderBy(r => Math.Abs((double)r["gapM"])).ToList();
            float dip = line.Min(p => GroundHeight(p)), top = line.Max(p => GroundHeight(p));
            string text = $"{line.Count * 2} m of line, {dip:0.#} to {top:0.#} m over the ground: {rows.Count} nets and {buildings.Count} lots on its way";
            foreach (JObject row in rows.Take(20))
                text += "\n" + row["text"];
            return new JObject
            {
                ["text"] = text, ["widthM"] = Math.Round(width, 1), ["lowestM"] = Math.Round(dip, 1), ["highestM"] = Math.Round(top, 1), ["nets"] = new JArray(rows), ["buildings"] = new JArray(buildings),
            };
        }

        private JObject NetRow(GroundNet net, float3 line, float3 at)
        {
            float gap = at.y - line.y;   // above the planned line is positive
            string owner = GroundOwner(net.Entity);
            string where = math.abs(gap) < 0.5f ? "at its height" : gap > 0f ? $"{gap:0.0} m above it" : $"{-gap:0.0} m below it";
            return new JObject
            {
                ["text"] = $"{NameAndId(net.Entity)}{(owner == null ? "" : " of " + owner)} at {at.x:0},{at.z:0}: {where} (it lies {GroundHeight(at):0.0} m over the ground, its body {at.y + net.Heights.min - line.y:0.0} to {at.y + net.Heights.max - line.y:0.0} m from the line)",
                ["name"] = NameAndId(net.Entity), ["owner"] = owner, ["x"] = Math.Round(at.x), ["z"] = Math.Round(at.z), ["gapM"] = Math.Round(gap, 1), ["heightM"] = Math.Round(GroundHeight(at), 1),
                ["lineHeightM"] = Math.Round(GroundHeight(line), 1), ["bodyFromLineM"] = new JArray(Math.Round(at.y + net.Heights.min - line.y, 1), Math.Round(at.y + net.Heights.max - line.y, 1)),
                ["widthM"] = Math.Round(net.HalfWidth * 2f, 1),
            };
        }

        /// <summary>[[x,z],[x,z,height]] as for __net, or as text "x,z,height;x,z". No height = on the ground.</summary>
        private static List<float3> NetPoints(JToken points)
        {
            float[][] all = points is JArray list ? list.Select(p => p.Select(v => (float)v).ToArray()).ToArray()
                : ((string)points ?? "").Split(';').Where(p => p.Trim().Length > 0).Select(p => p.Split(',').Select(v => float.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray()).ToArray();
            if (all.Length < 2 || all.Any(p => p.Length < 2 || p.Length > 3))
                throw new ArgumentException("net: points needs two or more: [[x,z,height],[x,z,height]] or x,z,height;x,z,height (height above the ground, 0 without)");
            return all.Select(p => new float3(p[0], p.Length == 3 ? p[2] : 0f, p[1])).ToList();
        }

        // ---- doze ----

        private JObject DozeCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            bool dry = (bool?)args["dry"] ?? false;
            List<Entity> targets;
            if (args["id"] != null)
            {
                targets = (args["id"] is JArray ids ? ids.Select(i => (string)i) : ((string)args["id"]).Split(';').Select(i => i.Trim())).Select(ParseEntity).Distinct().ToList();
            }
            else
            {
                float[] v = args["at"] is JArray at ? at.Select(x => (float)x).ToArray()
                    : ((string)args["at"] ?? "").Split(',').Where(p => p.Trim().Length > 0).Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
                if (v.Length != 2)
                    throw new ArgumentException("doze: id=index:version (several with ;), or at=x,z; with dry=true it only tells what is there");
                targets = DozeAt(new float2(v[0], v[1]));
                if (targets.Count != 1 && !((bool?)args["all"] ?? false))
                {
                    return new JObject
                    {
                        ["text"] = targets.Count == 0 ? "nothing to remove there" : $"{targets.Count} things there, nothing removed: give an id, or all=true\n" + string.Join("\n", targets.Select(t => (string)DozeRow(t)["text"])),
                        ["removed"] = new JArray(), ["there"] = new JArray(targets.Select(DozeRow)),
                    };
                }
            }
            foreach (Entity target in targets)
                DozeCheck(target);
            var rows = new JArray(targets.Select(DozeRow));
            string words = string.Join("; ", rows.Select(r => (string)r["text"]));
            if (dry)
                return new JObject { ["text"] = "would remove " + words, ["removed"] = new JArray(), ["there"] = rows };
            EntityCommandBuffer buffer = World.GetOrCreateSystemManaged<EndFrameBarrier>().CreateCommandBuffer();
            var gone = new HashSet<Entity>(targets);
            foreach (Entity target in targets)
            {
                buffer.AddComponent<Deleted>(target);
                if (EntityManager.HasComponent<Game.Net.Edge>(target))
                    DozeEnds(target, gone, buffer);
            }
            return new JObject { ["text"] = "removed " + words, ["removed"] = rows };
        }

        /// <summary>Lots under the point, and every net whose body lies over or under it. Parts of a building count with the building.</summary>
        private List<Entity> DozeAt(float2 at)
        {
            List<Entity> found = GroundLots(at, 1f).Where(l => l.Distance(at) <= 0f).Select(l => TopOwner(l.Entity)).ToList();
            foreach (GroundNet net in GroundNets(at, 60f))
            {
                if (MathUtils.Distance(net.Curve.xz, at, out float _) <= net.HalfWidth && GroundOwner(net.Entity) == null)
                    found.Add(net.Entity);
            }
            return found.Distinct().ToList();
        }

        private void DozeCheck(Entity e)
        {
            string owner = GroundOwner(e);
            if (owner != null)
                throw new ArgumentException($"doze: {NameAndId(e)} is a part of {owner}. Remove that, or the part in its panel");
            bool fits = EntityManager.HasComponent<Building>(e) || EntityManager.HasComponent<Game.Net.Edge>(e) || (EntityManager.HasComponent<Game.Objects.Static>(e) && EntityManager.HasComponent<Game.Objects.Object>(e));
            if (!fits || EntityManager.HasComponent<Game.Objects.OutsideConnection>(e))
                throw new ArgumentException($"doze: {NameAndId(e)} is no building, net or fixed object (a transit line: line action=delete)");
        }

        private JObject DozeRow(Entity e)
        {
            var row = new JObject { ["name"] = NameAndId(e) };
            float3 at = default;
            if (EntityManager.TryGetComponent(e, out Curve curve))
            {
                at = MathUtils.Position(curve.m_Bezier, 0.5f);
                row["lengthM"] = Math.Round(curve.m_Length);
            }
            else
            {
                PlaceOf(e, out at);
            }
            float height = GroundHeight(at);
            row["x"] = Math.Round(at.x);
            row["z"] = Math.Round(at.z);
            row["heightM"] = Math.Round(height, 1);
            row["text"] = $"{row["name"]} at {at.x:0},{at.z:0}" + (row["lengthM"] != null ? $", {row["lengthM"]} m long" : "") + (height < -GroundBelowM ? $", {-height:0} m down" : height > GroundBelowM ? $", {height:0} m up" : "");
            return row;
        }

        /// <summary>A net's ends: a node that nothing else uses goes too, any other is built again with the nets that stay (as the bulldozer leaves it).</summary>
        private void DozeEnds(Entity edge, HashSet<Entity> gone, EntityCommandBuffer buffer)
        {
            Game.Net.Edge ends = EntityManager.GetComponentData<Game.Net.Edge>(edge);
            foreach (Entity node in new[] { ends.m_Start, ends.m_End })
            {
                var stay = new List<Entity>();
                if (EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges))
                {
                    foreach (ConnectedEdge other in edges)
                    {
                        if (!gone.Contains(other.m_Edge) && !EntityManager.HasComponent<Deleted>(other.m_Edge))
                            stay.Add(other.m_Edge);
                    }
                }
                if (stay.Count == 0 && !EntityManager.HasComponent<Owner>(node))
                {
                    if (gone.Add(node))
                        buffer.AddComponent<Deleted>(node);
                    continue;
                }
                if (gone.Contains(node))
                    continue;
                buffer.AddComponent<Updated>(node);
                foreach (Entity other in stay)
                {
                    buffer.AddComponent<Updated>(other);
                    Game.Net.Edge both = EntityManager.GetComponentData<Game.Net.Edge>(other);
                    foreach (Entity end in new[] { both.m_Start, both.m_End })
                    {
                        if (!gone.Contains(end))
                            buffer.AddComponent<Updated>(end);
                    }
                }
            }
        }
    }
}
