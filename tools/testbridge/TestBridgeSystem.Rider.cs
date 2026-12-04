// L1 dev op on the PRODUCTION custody API (SkiRiderSystem, reflection: the bridge does not reference the mod). Dev bridge code, never player
// code. Riders come from the seat op's pickers (lone walkers near `at`, then residents spawned for citizens inside buildings).
// Op {op:"rider", action:...}:
//   seat    {n, on:"chairs" (default) | "line", rideOn (true: never unload at the top), claim (true: Leisure + Target = the nearest lodge of
//           ours, the way a claimed skier travels), at:[x, z]}: SeatOnCarrier over every riding carrier, or SeatInLine at each base station.
//   read    SkiRiderSystem.DevRead + orphaned EngagedInActivity + other cart riders + the heal's last line.
//   follow  {radius (150)}: the drawn follow error of riders near the camera: rider InterpolatedTransform vs vehicle InterpolatedTransform
//           x Relative (both from the last Rendering pass: this op runs at UIUpdate, before Rendering).
//   vanish  {n (1)}: Deleted on the citizens of n riders (HouseholdAndCitizenRemoveSystem then deletes the seated creature, the game's path).
//   leisure checks every custody rider's citizen: TravelPurpose Leisure and the creature's Target a building of ours (save / load assert).
//   release releases every rider of ours through SkiRiderSystem.Release.
//   hold    {on (true)}: SkiRiderSystem.DevHold: the loop with the most chair riders reads as held (no power or closed) in its PowerPass;
//           the riders are released after the power debounce. on:false clears it.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object m_RiderSystem;
        private Type m_RiderType;

        private object RiderSystem()
        {
            if (m_RiderSystem != null)
                return m_RiderSystem;
            m_RiderType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiRiderSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("SkiRiderSystem is not loaded (the mod is older than 1.1 L1)");
            m_RiderSystem = World.GetExistingSystemManaged(m_RiderType) ?? throw new InvalidOperationException("SkiRiderSystem is not registered");
            return m_RiderSystem;
        }

        private object RiderCall(string method, params object[] args) =>
            m_RiderType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public).Invoke(RiderSystem(), args);

        private JObject RiderCommand(JObject args)
        {
            RiderSystem();
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "seat": return RiderSeat(args);
                case "read": return RiderRead();
                case "follow": return RiderFollow(args);
                case "vanish": return RiderVanish(args);
                case "leisure": return RiderLeisure();
                case "release": return RiderReleaseAll();
                case "watch": return RiderWatch(args);
                case "watchread": return RiderWatchRead();
                case "hold":
                    {
                        Entity b = (Entity)RiderCall("DevHold", (bool?)args["on"] ?? true);
                        return new JObject { ["holdBase"] = EntityId(b), ["frame"] = m_Simulation.frameIndex };
                    }
                case "day":
                    // 1.1 L2: per base station its service (Open / Closing / Closed) and the day counts (line, carriers, on the way)
                    return new JObject { ["lifts"] = JArray.Parse((string)RiderCall("DevDay")), ["frame"] = m_Simulation.frameIndex };
                case "close":
                case "open":
                    {
                        // 1.1 L2: Close lift / Open lift through the player's request queue on base station i of DevBaseStations (default 0)
                        var bases = (List<Entity>)RiderCall("DevBaseStations");
                        int i = (int?)args["i"] ?? 0;
                        if (i < 0 || i >= bases.Count)
                            throw new ArgumentException($"rider {action}: i {i} out of range ({bases.Count} base stations)");
                        RiderCall(action == "close" ? "RequestClose" : "RequestOpen", bases[i]);
                        return new JObject { ["base"] = EntityId(bases[i]), ["action"] = action, ["frame"] = m_Simulation.frameIndex };
                    }
                default: throw new ArgumentException($"rider: unknown action '{action}' (seat, read, follow, vanish, leisure, release, hold, watch, watchread, day, close, open)");
            }
        }

        private JObject RiderSeat(JObject args)
        {
            int n = (int?)args["n"] ?? throw new ArgumentException("rider seat: n");
            string on = (string)args["on"] ?? "chairs";
            bool rideOn = (bool?)args["rideOn"] ?? true;
            bool claim = (bool?)args["claim"] ?? true;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float2 near = args["at"] is JArray a ? new float2((float)a[0], (float)a[1]) : float2.zero;
            List<Entity> riders = SeatPickWalkers(near, n);
            int walkers = riders.Count;
            riders.AddRange(SeatSpawnResidents(n - walkers));
            var carriers = (List<Entity>)RiderCall("DevCarriers");
            var bases = (List<Entity>)RiderCall("DevBaseStations");
            Entity lodge = claim ? RiderNearestLodge(near) : Entity.Null;
            int seated = 0, refused = 0, ci = 0;
            foreach (Entity c in riders)
            {
                if (claim && lodge != Entity.Null)
                    RiderClaim(c, lodge);
                bool ok = false;
                if (on == "line")
                {
                    if (bases.Count > 0)
                        ok = (bool)RiderCall("SeatInLine", c, bases[seated % bases.Count], rideOn);
                }
                else
                {
                    for (int tries = 0; tries < carriers.Count && !ok; tries++, ci++)
                        ok = (bool)RiderCall("SeatOnCarrier", c, carriers[ci % carriers.Count], rideOn);
                }
                if (ok) seated++; else refused++;
            }
            Mod.Log.Info($"RiderOp seated {seated} ({on}), refused {refused}, {walkers} walkers, {riders.Count - walkers} spawned in {watch.ElapsedMilliseconds} ms at frame {m_Simulation.frameIndex}");
            return new JObject { ["seated"] = seated, ["refused"] = refused, ["walkers"] = walkers, ["spawned"] = riders.Count - walkers, ["ms"] = watch.ElapsedMilliseconds,
                ["lodge"] = EntityId(lodge), ["carriers"] = carriers.Count, ["bases"] = bases.Count };
        }

        private Entity RiderNearestLodge(float2 near)
        {
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<OTransform>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
                foreach (Entity b in all)
                {
                    string name = PrefabNameOf(b) ?? "";
                    if (!name.StartsWith("Ski") || !name.Contains("Lodge"))
                        continue;
                    float d = math.distance(EntityManager.GetComponentData<OTransform>(b).m_Position.xz, near);
                    if (d < bestD) { bestD = d; best = b; }
                }
            return best;
        }

        /// <summary>A claimed skier's trip: the citizen's TravelPurpose Leisure, the creature's Target the lodge.</summary>
        private void RiderClaim(Entity creature, Entity lodge)
        {
            EntityManager em = EntityManager;
            Entity z = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
            if (z != Entity.Null && em.Exists(z))
                SeatSet(z, new TravelPurpose { m_Purpose = Game.Citizens.Purpose.Leisure });
            SeatSet(creature, new Target { m_Target = lodge });
        }

        private JObject RiderRead()
        {
            JObject r = JObject.Parse((string)RiderCall("DevRead"));
            r["orphans"] = HookOrphans(out int engaged);
            r["engaged"] = engaged;
            SeatScan(out int foreign);
            r["otherCartRiders"] = foreign;
            Type heal = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiCustodyHeal")).FirstOrDefault(t => t != null);
            r["healLine"] = (string)heal?.GetProperty("LastLine", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
            r["frame"] = m_Simulation.frameIndex;
            return r;
        }

        private JObject RiderFollow(JObject args)
        {
            float radius = (float?)args["radius"] ?? 150f;
            EntityManager em = EntityManager;
            float3 cam = UnityEngine.Camera.main != null ? (float3)UnityEngine.Camera.main.transform.position : float3.zero;
            var riders = SeatScan(out int _);
            var errors = new List<float>();
            foreach (var r in riders)
            {
                Entity c = r.creature, v = r.vehicle;
                if (!em.HasComponent<InterpolatedTransform>(c) || !em.HasComponent<InterpolatedTransform>(v) || !em.HasComponent<Relative>(c))
                    continue;
                InterpolatedTransform ic = em.GetComponentData<InterpolatedTransform>(c);
                // Only riders drawn now: RelativeObjectSystem composes a rider only while it is NearCamera (RelativeObjectSystem.cs:145),
                // so a culled rider keeps a stale InterpolatedTransform that nobody sees. Filter on culling, not on that stale position.
                if (!em.HasComponent<CullingInfo>(c) || em.GetComponentData<CullingInfo>(c).m_CullingIndex == 0)
                    continue;
                if (math.distance(em.GetComponentData<InterpolatedTransform>(v).m_Position, cam) > radius)
                    continue;
                OTransform composed = ObjectUtils.LocalToWorld(em.GetComponentData<InterpolatedTransform>(v).ToTransform(), em.GetComponentData<Relative>(c).ToTransform());
                errors.Add(math.distance(ic.m_Position, composed.m_Position));
            }
            errors.Sort();
            return new JObject
            {
                ["near"] = errors.Count, ["riders"] = riders.Count, ["mean"] = errors.Count > 0 ? errors.Average() : 0f,
                ["p95"] = errors.Count > 0 ? errors[Math.Min(errors.Count - 1, (int)(errors.Count * 0.95f))] : 0f,
                ["max"] = errors.Count > 0 ? errors[errors.Count - 1] : 0f, ["cam"] = new JArray(cam.x, cam.y, cam.z), ["frame"] = m_Simulation.frameIndex,
            };
        }

        private JObject RiderVanish(JObject args)
        {
            int n = (int?)args["n"] ?? 1;
            EntityManager em = EntityManager;
            var done = new JArray();
            foreach (var r in SeatScan(out int _).Take(n))
            {
                Entity z = em.GetComponentData<Game.Creatures.Resident>(r.creature).m_Citizen;
                if (z == Entity.Null || !em.Exists(z) || em.HasComponent<Deleted>(z))
                    continue;
                em.AddComponent<Deleted>(z);
                done.Add($"{EntityId(r.creature)} citizen {EntityId(z)} on {r.name}");
            }
            Mod.Log.Info($"RiderOp vanish: {done.Count} citizens deleted at frame {m_Simulation.frameIndex}");
            return new JObject { ["deleted"] = done.Count, ["which"] = done };
        }

        private JObject RiderLeisure()
        {
            EntityManager em = EntityManager;
            int total = 0, leisure = 0, target = 0;
            var bad = new JArray();
            foreach (var r in SeatScan(out int _))
            {
                total++;
                Entity z = em.GetComponentData<Game.Creatures.Resident>(r.creature).m_Citizen;
                bool l = z != Entity.Null && em.HasComponent<TravelPurpose>(z) && em.GetComponentData<TravelPurpose>(z).m_Purpose == Game.Citizens.Purpose.Leisure;
                Entity t = em.HasComponent<Target>(r.creature) ? em.GetComponentData<Target>(r.creature).m_Target : Entity.Null;
                bool ok = t != Entity.Null && em.Exists(t) && (PrefabNameOf(t) ?? "").StartsWith("Ski");
                if (l) leisure++;
                if (ok) target++;
                if ((!l || !ok) && bad.Count < 10)
                    bad.Add($"{EntityId(r.creature)} leisure {l} target {EntityId(t)} {PrefabNameOf(t)}");
            }
            return new JObject { ["riders"] = total, ["leisure"] = leisure, ["lodgeTarget"] = target, ["bad"] = bad };
        }

        private JObject RiderReleaseAll()
        {
            int n = 0;
            foreach (var r in SeatScan(out int _))
                if ((bool)RiderCall("Release", r.creature))
                    n++;
            return new JObject { ["released"] = n };
        }

        // The W14 vanish gate (rider watch / watchread): the seated riders and a control group of ordinary walkers near them, snapshot at
        // one frame. watchread counts, per group, the creatures gone since (not Exists or Deleted). Riders still seated are left out; the
        // gate is released share <= control share over the same window.
        private List<Entity> m_WatchRiders = new List<Entity>(), m_WatchControl = new List<Entity>();
        private uint m_WatchFrame;

        private JObject RiderWatch(JObject args)
        {
            EntityManager em = EntityManager;
            m_WatchRiders = SeatScan(out int _).Select(r => r.creature).ToList();
            float2 near = float2.zero;
            if (args["at"] is JArray a)
                near = new float2((float)a[0], (float)a[1]);
            else if (m_WatchRiders.Count > 0)
                near = m_WatchRiders.Aggregate(float2.zero, (s, c) => s + em.GetComponentData<InterpolatedTransform>(c).m_Position.xz) / m_WatchRiders.Count;
            m_WatchControl = SeatPickWalkers(near, (int?)args["n"] ?? 300);
            m_WatchFrame = m_Simulation.frameIndex;
            Mod.Log.Info($"RiderOp watch: {m_WatchRiders.Count} riders, {m_WatchControl.Count} control walkers near ({near.x:F0}, {near.y:F0}) at frame {m_WatchFrame}");
            return new JObject { ["riders"] = m_WatchRiders.Count, ["control"] = m_WatchControl.Count, ["at"] = new JArray(near.x, near.y), ["frame"] = m_WatchFrame };
        }

        private JObject RiderWatchRead()
        {
            EntityManager em = EntityManager;
            bool Gone(Entity c) => !em.Exists(c) || em.HasComponent<Deleted>(c);
            int seated = 0, released = 0, releasedGone = 0, walking = 0, controlGone = 0;
            foreach (Entity c in m_WatchRiders)
            {
                if (Gone(c)) { released++; releasedGone++; continue; }
                if (em.HasComponent<CurrentVehicle>(c)) { seated++; continue; }
                released++;
                if (em.HasComponent<HumanCurrentLane>(c) && em.GetComponentData<HumanCurrentLane>(c).m_Lane != Entity.Null)
                    walking++;
            }
            foreach (Entity c in m_WatchControl)
                if (Gone(c))
                    controlGone++;
            float rs = released > 0 ? releasedGone / (float)released : 0f, cs = m_WatchControl.Count > 0 ? controlGone / (float)m_WatchControl.Count : 0f;
            bool pass = released > 0 && rs <= cs;
            Mod.Log.Info($"RiderOp watchread: released {releasedGone}/{released} gone ({rs:P1}), control {controlGone}/{m_WatchControl.Count} gone ({cs:P1}), " +
                         $"{seated} still seated, {walking} released on a lane, over {m_Simulation.frameIndex - m_WatchFrame} frames: {(pass ? "PASS" : "FAIL")}");
            return new JObject
            {
                ["seated"] = seated, ["released"] = released, ["releasedGone"] = releasedGone, ["releasedOnLane"] = walking, ["releasedShare"] = rs,
                ["control"] = m_WatchControl.Count, ["controlGone"] = controlGone, ["controlShare"] = cs, ["frames"] = m_Simulation.frameIndex - m_WatchFrame,
                ["pass"] = pass,
            };
        }
    }
}
