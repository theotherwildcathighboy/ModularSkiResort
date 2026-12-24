// L1 step 1: the chair-deleted hook proof (docs/research/1.1/PLAN-1.1.md, L1 block; critique finding 3). Dev bridge code, never player
// code. It proves the removal policy before SkiRiderSystem is written:
//   * a chair (any AmusementRideCart vehicle) that gets Deleted while its riders sit in it: in the SAME frame, either hand every rider to a
//     holding anchor at the base station (one Set of CurrentVehicle + Relative + RidePassengerAnimation, no structural change on the rider)
//     or release it the vanilla way (AmusementRideDeletedBuildingCleanupSystem.DetachOccupant recipe) at the composed pose.
//   * held riders re-board chairs of the lift when chairs are there again; with no chair for HoldMaxFrames they are released at the anchor.
//   * the anchor's host (the base station) Deleted: its riders are released in that frame, the empty anchor is deleted a frame later.
// Phase: TestBridgeCustodyHookSystem runs UpdateBefore AmusementRideDeletedBuildingCleanupSystem at Modification4B (vanilla's own ride
// release slot, SystemOrder.cs:668). Chairs are sub-objects: SubObjectSystem tags them Deleted through ModificationBarrier2B, so they read
// Deleted here, and CleanUpSystem destroys them at the end of the frame. TestBridgeCustodyEventSystem (PostTool, before
// SubElementDeleteSystem, the SkiDeleteAllSystem slot) applies the test events: a section delete, a whole-line delete, a station delete and a
// reconnect poke (Updated on the line edges: SubObjectSystem respawns the chairs).
// Op {op:"hook", action:...}:
//   on      {mode:"auto" (hold while the host station stands, else release) | "hold" | "release", at:[x, z] (default: the lowest chair)}
//   off     stops the hook (held riders stay on the anchor; use seat release)
//   read    counters, held riders, orphaned EngagedInActivity, the anchor
//   event   {what:"section" | "lift" | "station" | "poke" | "deleteall"}: applied next PostTool. section = the line edge that carries the
//           most riders. deleteall = SkiDeleteAllSystem.Request (the Options button's path).

using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    /// <summary>The hook slot (Modification4B, before vanilla's ride cleanup).</summary>
    public partial class TestBridgeCustodyHookSystem : GameSystemBase
    {
        private TestBridgeSystem m_Bridge;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Bridge = World.GetOrCreateSystemManaged<TestBridgeSystem>();
        }

        protected override void OnUpdate()
        {
            m_Bridge.TickHook();
        }
    }

    /// <summary>The test events (PostTool, before SubElementDeleteSystem: where a bulldoze's Deleted stands).</summary>
    public partial class TestBridgeCustodyEventSystem : GameSystemBase
    {
        private TestBridgeSystem m_Bridge;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Bridge = World.GetOrCreateSystemManaged<TestBridgeSystem>();
        }

        protected override void OnUpdate()
        {
            m_Bridge.TickHookEvent();
        }
    }

    public partial class TestBridgeSystem
    {
        private const int HookHoldMaxFrames = 1800;      // render frames a held rider waits for a chair (30 s at 60 fps)
        private const int HookReboardEvery = 15;         // render frames between re-board passes
        private const float HookSlotM = 0.8f;            // line slot spacing on the anchor

        private bool m_HookOn;
        private string m_HookMode = "auto";
        private Entity m_HookAnchor, m_HookHost;
        private float3 m_HookAnchorPos;
        private string m_HookEvent;
        private int m_HookHeldSince = -1;
        private int m_HookDeletedChairs, m_HookHandoffs, m_HookReleasedInFrame, m_HookReboarded, m_HookTimedRelease, m_HookHostGoneRelease,
            m_HookEvents, m_HookFrames, m_HookVanished, m_HookLeftAnchor;
        private readonly HashSet<Entity> m_HookOnAnchor = new HashSet<Entity>();
        private readonly JArray m_HookLog = new JArray();

        private JObject HookCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "on": return HookOn(args);
                case "off": m_HookOn = false; return HookRead();
                case "read": return HookRead();
                case "event":
                    m_HookEvent = (string)args["what"] ?? throw new ArgumentException("hook event: what (section, lift, station, poke, deleteall)");
                    if (m_HookEvent == "deleteall")
                    {
                        // The production path: the Options button's request, run by SkiDeleteAllSystem within two frames.
                        m_HookEvent = null;
                        Type t = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("SkiResortMod.Systems.SkiDeleteAllSystem")).FirstOrDefault(x => x != null)
                            ?? throw new InvalidOperationException("SkiDeleteAllSystem is not loaded");
                        t.GetMethod("Request").Invoke(null, new object[] { "bridge hook" });
                        m_HookEvents++;
                        HookNote("event deleteall: requested");
                        return new JObject { ["queued"] = "deleteall" };
                    }
                    return new JObject { ["queued"] = m_HookEvent };
                default: throw new ArgumentException($"hook: unknown action '{action}' (on, off, read, event)");
            }
        }

        private JObject HookOn(JObject args)
        {
            m_HookMode = (string)args["mode"] ?? "auto";
            if (m_HookMode != "auto" && m_HookMode != "hold" && m_HookMode != "release")
                throw new ArgumentException("hook on: mode auto, hold or release");
            float2 at;
            if (args["at"] is JArray a)
                at = new float2((float)a[0], (float)a[1]);
            else
            {
                var chairs = SeatCarriers();
                if (chairs.Count == 0)
                    throw new InvalidOperationException("no lift chairs in this city: pass at:[x, z]");
                at = chairs.OrderBy(c => c.p.y).First().p.xz;
            }
            m_HookAnchorPos = new float3(at.x, TerrainHeight(at.x, at.y), at.y);
            m_HookHost = HookNearestStation(at);
            if (m_HookAnchor == Entity.Null || !EntityManager.Exists(m_HookAnchor) || EntityManager.HasComponent<Deleted>(m_HookAnchor))
                m_HookAnchor = SeatSpawnVehicle(SeatGripPrefab(), m_HookAnchorPos);
            // A holding anchor with its host station, as SkiRiderSystem makes them: the heal keeps its riders while the host stands.
            SeatMark(m_HookAnchor, 5, m_HookHost);
            m_HookOn = true;
            m_HookDeletedChairs = m_HookHandoffs = m_HookReleasedInFrame = m_HookReboarded = m_HookTimedRelease = m_HookHostGoneRelease = 0;
            m_HookEvents = m_HookFrames = m_HookVanished = m_HookLeftAnchor = 0;
            m_HookHeldSince = -1;
            m_HookOnAnchor.Clear();
            m_HookLog.Clear();
            Mod.Log.Info($"Hook on: mode {m_HookMode}, anchor {EntityId(m_HookAnchor)} at {m_HookAnchorPos}, host {EntityId(m_HookHost)} {PrefabNameOf(m_HookHost)}");
            JObject r = HookRead();
            r["hostPrefab"] = PrefabNameOf(m_HookHost);
            return r;
        }

        private Entity HookNearestStation(float2 at)
        {
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<OTransform>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity b in all)
                {
                    string name = PrefabNameOf(b) ?? "";
                    if (!name.StartsWith("Ski") || !name.Contains("BaseStation"))
                        continue;
                    float d = math.distance(EntityManager.GetComponentData<OTransform>(b).m_Position.xz, at);
                    if (d < bestD) { bestD = d; best = b; }
                }
            }
            return best;
        }

        private bool HookLive(Entity e) => e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);

        private void HookNote(string what)
        {
            if (m_HookLog.Count < 200)
                m_HookLog.Add($"{m_Simulation.frameIndex} {what}");
            Mod.Log.Info("Hook " + what);
        }

        /// <summary>Modification4B, before vanilla's ride cleanup.</summary>
        internal void TickHook()
        {
            if (!m_HookOn)
                return;
            try
            {
                m_HookFrames++;
                EntityManager em = EntityManager;
                // 1. Carts Deleted this frame (the tag lives until CleanUpSystem at the end of the frame).
                EntityQuery deleted = GetEntityQuery(ComponentType.ReadOnly<AmusementRideCart>(), ComponentType.ReadOnly<Deleted>());
                bool hostLive = HookLive(m_HookHost);
                bool anchorLive = HookLive(m_HookAnchor);
                if (!deleted.IsEmptyIgnoreFilter)
                {
                    var gone = new HashSet<Entity>();
                    using (NativeArray<Entity> all = deleted.ToEntityArray(Allocator.Temp))
                        foreach (Entity v in all)
                            gone.Add(v);
                    m_HookDeletedChairs += gone.Count(v => v != m_HookAnchor);
                    var riders = HookRidersOf(gone);
                    int held = 0, released = 0;
                    foreach ((Entity c, Entity v) in riders)
                    {
                        bool hold = m_HookMode == "hold" || (m_HookMode == "auto" && hostLive);
                        if (hold && anchorLive && v != m_HookAnchor)
                        {
                            HookToAnchor(c);
                            held++;
                        }
                        else
                        {
                            HookRelease(c, v);
                            released++;
                        }
                    }
                    m_HookHandoffs += held;
                    m_HookReleasedInFrame += released;
                    if (riders.Count > 0)
                        HookNote($"deleted {gone.Count} carts with {riders.Count} riders: held {held}, released {released} (host live {hostLive})");
                }
                // 2. The anchor's host gone: release its riders now, delete the empty anchor next frame.
                if (anchorLive && !hostLive && m_HookOnAnchor.Count > 0)
                {
                    int n = 0;
                    foreach (Entity c in m_HookOnAnchor.ToList())
                    {
                        if (HookRiderLive(c))
                        {
                            HookRelease(c, m_HookAnchor);
                            n++;
                        }
                    }
                    m_HookOnAnchor.Clear();
                    m_HookHostGoneRelease += n;
                    HookNote($"host gone: released {n} from the anchor");
                }
                else if (anchorLive && !hostLive && m_HookOnAnchor.Count == 0 && m_HookMode == "auto")
                {
                    em.AddComponent<Deleted>(m_HookAnchor);
                    HookNote("host gone: empty anchor deleted");
                    m_HookAnchor = Entity.Null;
                }
                // 3. Re-board / time out.
                if (anchorLive && m_HookOnAnchor.Count > 0 && m_HookFrames % HookReboardEvery == 0)
                    HookReboard();
            }
            catch (Exception e)
            {
                m_HookOn = false;
                Mod.Log.Error($"Hook EXCEPTION, hook off: {e}");
            }
        }

        private bool HookRiderLive(Entity c)
        {
            if (EntityManager.Exists(c) && !EntityManager.HasComponent<Deleted>(c))
                return true;
            m_HookVanished++;
            return false;
        }

        private List<(Entity c, Entity v)> HookRidersOf(HashSet<Entity> vehicles)
        {
            var list = new List<(Entity, Entity)>();
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>(),
                ComponentType.Exclude<Deleted>());
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in all)
                {
                    Entity v = EntityManager.GetComponentData<CurrentVehicle>(c).m_Vehicle;
                    if (vehicles.Contains(v))
                        list.Add((c, v));
                }
            }
            return list;
        }

        /// <summary>The handoff: one Set of CurrentVehicle + Relative + RidePassengerAnimation, no structural change on the rider.</summary>
        private void HookToAnchor(Entity c)
        {
            EntityManager em = EntityManager;
            int slot = m_HookOnAnchor.Count;
            em.SetComponentData(c, new CurrentVehicle(m_HookAnchor, CreatureVehicleFlags.Ready));   // SEAT-OK: a seated rider moved between our vehicles
            em.SetComponentData(c, new Relative { m_Position = new float3(0f, 0f, -HookSlotM * (slot % 40)) + new float3(0.8f * (slot / 40), 0f, 0f),
                m_Rotation = quaternion.identity, m_BoneIndex = new int3(0, -1, -1) });
            if (em.HasComponent<RidePassengerAnimation>(c))
                em.SetComponentData(c, new RidePassengerAnimation { m_Activity = (byte)ActivityType.Standing });
            m_HookOnAnchor.Add(c);
            if (m_HookHeldSince < 0)
                m_HookHeldSince = m_HookFrames;
        }

        /// <summary>Vanilla release at the composed pose of vehicle v (it may be Deleted this frame: its Transform is still there).</summary>
        private void HookRelease(Entity c, Entity v)
        {
            EntityManager em = EntityManager;
            OTransform world = em.GetComponentData<OTransform>(c);
            if (em.Exists(v) && em.HasComponent<OTransform>(v) && em.HasComponent<Relative>(c))
                world = ObjectUtils.LocalToWorld(em.GetComponentData<OTransform>(v), em.GetComponentData<Relative>(c).ToTransform());
            world.m_Position.y = TerrainHeight(world.m_Position.x, world.m_Position.z);
            float3 f = math.forward(world.m_Rotation);
            world.m_Rotation = quaternion.LookRotationSafe(math.normalizesafe(new float3(f.x, 0f, f.z), new float3(0, 0, 1)), math.up());
            Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
            if (res.m_Citizen != Entity.Null && em.Exists(res.m_Citizen))
                em.RemoveComponent<EngagedInActivity>(res.m_Citizen);
            em.RemoveComponent<Relative>(c);
            em.RemoveComponent<Unspawned>(c);
            em.AddComponent(c, new ComponentTypeSet(ComponentType.ReadWrite<Moving>(), ComponentType.ReadWrite<TransformFrame>(),
                ComponentType.ReadWrite<HumanNavigation>(), ComponentType.ReadWrite<HumanCurrentLane>()));
            em.SetComponentData(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));
            em.SetComponentData(c, world);
            em.AddComponent<Updated>(c);
            em.RemoveComponent<CurrentVehicle>(c);
            em.RemoveComponent<RidePassengerAnimation>(c);
            em.AddComponent<BatchesUpdated>(c);
            res.m_Flags &= ~(ResidentFlags.WaitingTransport | ResidentFlags.Arrived | ResidentFlags.Hangaround | ResidentFlags.InVehicle
                | ResidentFlags.PreferredLeader | ResidentFlags.NoLateDeparture | ResidentFlags.IgnoreBenches | ResidentFlags.IgnoreAreas
                | ResidentFlags.CannotIgnore);
            res.m_Timer = 0;
            em.SetComponentData(c, res);
            m_SeatHeld.Remove(c);
            m_HookOnAnchor.Remove(c);
        }

        /// <summary>Held riders back onto live chairs nearest the anchor (up to 4 a chair); none for HookHoldMaxFrames: release at the anchor.</summary>
        private void HookReboard()
        {
            EntityManager em = EntityManager;
            // A held rider must still sit on the anchor: someone else (the heal, the game) may have released it, and re-seating a walker
            // with a bare CurrentVehicle Set skips the lane / search-tree steps of a real seat.
            foreach (Entity c in m_HookOnAnchor.ToList())
                if (!HookRiderLive(c))
                    m_HookOnAnchor.Remove(c);
                else if (!em.HasComponent<CurrentVehicle>(c) || em.GetComponentData<CurrentVehicle>(c).m_Vehicle != m_HookAnchor)
                {
                    m_HookOnAnchor.Remove(c);
                    m_HookLeftAnchor++;
                }
            if (m_HookOnAnchor.Count == 0)
            {
                m_HookHeldSince = -1;
                return;
            }
            var chairs = SeatCarriers().Where(k => k.name.StartsWith("SkiLiftChair") || k.name.StartsWith("SkiGondola"))
                .OrderBy(k => math.distance(k.p, m_HookAnchorPos)).Take(200).ToList();
            var taken = new Dictionary<Entity, int>();
            EntityQuery seated = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>());
            using (NativeArray<CurrentVehicle> cvs = seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                foreach (CurrentVehicle cv in cvs)
                    taken[cv.m_Vehicle] = (taken.TryGetValue(cv.m_Vehicle, out int t) ? t : 0) + 1;
            int moved = 0;
            var queue = new Queue<Entity>(m_HookOnAnchor);
            foreach (var k in chairs)
            {
                int used = taken.TryGetValue(k.e, out int t) ? t : 0;
                while (used < 4 && queue.Count > 0)
                {
                    Entity c = queue.Dequeue();
                    if (!em.HasComponent<AmusementRideCart>(k.e))
                        em.AddComponent<AmusementRideCart>(k.e);
                    SeatMark(k.e, SeatKind(k.name));
                    em.SetComponentData(c, new CurrentVehicle(k.e, CreatureVehicleFlags.Ready));   // SEAT-OK: from the hook anchor onto a chair
                    em.SetComponentData(c, new Relative { m_Position = new float3((used % 4 - 1.5f) * 0.6f, 0f, 0.1f), m_Rotation = quaternion.identity,
                        m_BoneIndex = new int3(0, -1, -1) });
                    em.SetComponentData(c, new RidePassengerAnimation { m_Activity = (byte)ActivityType.JoyRideSitting });
                    m_HookOnAnchor.Remove(c);
                    used++;
                    moved++;
                }
                if (queue.Count == 0)
                    break;
            }
            if (moved > 0)
            {
                m_HookReboarded += moved;
                HookNote($"re-boarded {moved}, {m_HookOnAnchor.Count} still held");
            }
            if (m_HookOnAnchor.Count == 0)
            {
                m_HookHeldSince = -1;
                return;
            }
            if (m_HookHeldSince >= 0 && m_HookFrames - m_HookHeldSince > HookHoldMaxFrames)
            {
                int n = 0;
                foreach (Entity c in m_HookOnAnchor.ToList())
                {
                    HookRelease(c, m_HookAnchor);
                    n++;
                }
                m_HookTimedRelease += n;
                m_HookHeldSince = -1;
                HookNote($"hold window over: released {n} at the anchor");
            }
        }

        /// <summary>PostTool, before SubElementDeleteSystem.</summary>
        internal void TickHookEvent()
        {
            string what = m_HookEvent;
            if (what == null)
                return;
            m_HookEvent = null;
            try
            {
                EntityManager em = EntityManager;
                var riders = SeatScan(out int _);
                var chairs = SeatCarriers();
                var perEdge = new Dictionary<Entity, int>();
                foreach (var ch in chairs)
                    perEdge[ch.owner] = 0;
                foreach (var r in riders)
                {
                    if (!em.HasComponent<Owner>(r.vehicle))
                        continue;
                    Entity o = em.GetComponentData<Owner>(r.vehicle).m_Owner;
                    if (perEdge.ContainsKey(o))
                        perEdge[o]++;
                }
                var targets = new List<Entity>();
                if (what == "section")
                    targets.AddRange(perEdge.Where(kv => em.HasComponent<Edge>(kv.Key) && !em.HasComponent<Owner>(kv.Key))
                        .OrderByDescending(kv => kv.Value).Take(1).Select(kv => kv.Key));
                else if (what == "lift")
                    targets.AddRange(perEdge.Keys.Where(e => em.HasComponent<Edge>(e) && !em.HasComponent<Owner>(e)));
                else if (what == "station")
                {
                    if (HookLive(m_HookHost))
                        targets.Add(m_HookHost);
                }
                else if (what == "poke")
                {
                    var edges = perEdge.Keys.Where(e => em.HasComponent<Edge>(e)).ToList();
                    foreach (Entity e in edges)
                        if (!em.HasComponent<Updated>(e))
                            em.AddComponent<Updated>(e);
                    m_HookEvents++;
                    HookNote($"event poke: Updated on {edges.Count} line edges carrying {perEdge.Values.Sum()} riders");
                    return;
                }
                else
                    throw new ArgumentException($"hook event: unknown '{what}'");
                var touch = new List<Entity>();
                foreach (Entity e in targets)
                {
                    if (em.HasComponent<Edge>(e))
                    {
                        Edge edge = em.GetComponentData<Edge>(e);
                        touch.Add(edge.m_Start);
                        touch.Add(edge.m_End);
                    }
                    if (em.HasComponent<Applied>(e)) em.RemoveComponent<Applied>(e);
                    if (em.HasComponent<Created>(e)) em.RemoveComponent<Created>(e);
                    if (em.HasComponent<Updated>(e)) em.RemoveComponent<Updated>(e);
                    em.AddComponent<Deleted>(e);
                }
                foreach (Entity n in touch.Distinct())
                    if (HookLive(n) && !em.HasComponent<Owner>(n) && !em.HasComponent<Updated>(n))
                        em.AddComponent<Updated>(n);
                m_HookEvents++;
                HookNote($"event {what}: deleted {targets.Count} ({string.Join(", ", targets.Select(t => PrefabNameOf(t) + " " + EntityId(t)))}), riders on their chairs " +
                         (what == "station" ? "-" : targets.Sum(t => perEdge.TryGetValue(t, out int n) ? n : 0).ToString()));
            }
            catch (Exception e)
            {
                Mod.Log.Error($"Hook event EXCEPTION: {e}");
            }
        }

        /// <summary>Citizens with EngagedInActivity, no ExpectedRidePassenger, whose creature is on no AmusementRideCart (the heal's step 4 rule).</summary>
        private int HookOrphans(out int engaged)
        {
            EntityManager em = EntityManager;
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<EngagedInActivity>(), ComponentType.Exclude<Deleted>());
            int orphans = 0;
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                engaged = all.Length;
                foreach (Entity z in all)
                {
                    if (em.HasComponent<ExpectedRidePassenger>(z))
                        continue;
                    Entity c = em.HasComponent<CurrentTransport>(z) ? em.GetComponentData<CurrentTransport>(z).m_CurrentTransport : Entity.Null;
                    Entity v = c != Entity.Null && em.Exists(c) && em.HasComponent<CurrentVehicle>(c) ? em.GetComponentData<CurrentVehicle>(c).m_Vehicle : Entity.Null;
                    if (v != Entity.Null && em.Exists(v) && em.HasComponent<AmusementRideCart>(v))
                        continue;
                    orphans++;
                }
            }
            return orphans;
        }

        private JObject HookRead()
        {
            int orphans = HookOrphans(out int engaged);
            var riders = SeatScan(out int foreign);
            return new JObject
            {
                ["on"] = m_HookOn, ["mode"] = m_HookMode, ["anchor"] = EntityId(m_HookAnchor), ["anchorLive"] = HookLive(m_HookAnchor),
                ["host"] = EntityId(m_HookHost), ["hostLive"] = HookLive(m_HookHost), ["onAnchor"] = m_HookOnAnchor.Count,
                ["deletedChairs"] = m_HookDeletedChairs, ["handoffs"] = m_HookHandoffs, ["releasedInFrame"] = m_HookReleasedInFrame,
                ["reboarded"] = m_HookReboarded, ["timedRelease"] = m_HookTimedRelease, ["hostGoneRelease"] = m_HookHostGoneRelease,
                ["events"] = m_HookEvents, ["hookVanished"] = m_HookVanished, ["leftAnchor"] = m_HookLeftAnchor,
                ["riders"] = riders.Count, ["otherCartRiders"] = foreign, ["engaged"] = engaged, ["orphans"] = orphans,
                ["seatHeld"] = m_SeatHeld.Count, ["seatVanished"] = m_SeatVanished, ["seatGaps"] = m_SeatGaps,
                ["frame"] = m_Simulation.frameIndex, ["log"] = new JArray(m_HookLog.Skip(Math.Max(0, m_HookLog.Count - 20))),
            };
        }
    }
}
