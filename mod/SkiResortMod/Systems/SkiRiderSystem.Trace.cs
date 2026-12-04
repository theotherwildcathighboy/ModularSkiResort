// SkiRiderSystem.Trace - the release trace (1.1 L1, W14 round 3; L1-REPORT section 9). Dev only: off until the bridge turns it on
// (rider trace), nothing persisted (a table in memory, cleared on load; no component, no save layout).
//
// Every rider released while the trace is on (and every matched control walker the bridge places with DevReleaseControl) is
// remembered with its release frame. SkiRiderSystem runs at Modification4B: a creature that ResidentAISystem marked Deleted (its
// command buffer plays back before this frame's modification systems) still exists here, and CleanUpSystem destroys it only at the
// end of the frame. So the trace sees the creature's last state on the frame it is Deleted: PathOwner flags, Blocker, Target,
// TravelPurpose, lane, age since release. That separates H1 (PathFlags.Stuck -> TickWalking StuckLoop, ResidentAISystem.cs:1430-1435)
// from H2 (PathFlags.Failed -> ReturnHome -> NoPathToHome, :2765-2799) per creature, ours and the control's.

using System;
using System.Collections.Generic;
using System.Text;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private struct TraceEntry
        {
            public uint Frame;
            public byte Group;   // 0 our released rider, 1 matched control walker
            public bool Reset;
            public bool Exposed;   // counted in the early window (alive EarlyWindowFrames after release, or deleted before)
        }

        private const uint TraceWindowFrames = 16384;   // a creature alive this long after release counts as survived
        // The window-matched gate (W14 round 3: watchread counted riders from the seat, ~17800 frames, but the control from its placement,
        // ~5200, so city life after a lodge visit counted against the riders). Both groups are judged over the same age since release:
        // exposed = alive at EarlyWindowFrames or deleted before; vanished = deleted within it and not arrived. The bridge gates on it.
        public const uint EarlyWindowFrames = 4096;
        private readonly int[] m_EarlyExposed = new int[2], m_EarlyVanished = new int[2];
        private readonly List<Entity> m_TraceExposedNow = new List<Entity>();
        private bool m_TraceOn;
        private readonly Dictionary<Entity, TraceEntry> m_Trace = new Dictionary<Entity, TraceEntry>();
        private readonly List<Entity> m_TraceScratch = new List<Entity>();
        // per group: tracked, deleted, survived, destroyed unseen; deleted by class (key: "stuck" / "failed" / "other"), samples
        private readonly int[,] m_TraceCounts = new int[2, 4];
        private readonly Dictionary<string, int>[] m_TraceClasses = { new Dictionary<string, int>(), new Dictionary<string, int>() };
        private readonly List<string>[] m_TraceSamples = { new List<string>(), new List<string>() };
        private readonly List<uint>[] m_TraceAges = { new List<uint>(), new List<uint>() };
        private readonly List<float3> m_TraceSpots = new List<float3>();   // every traced rider's release point, kept after its deletion

        /// <summary>Dev seam (bridge rider trace): starts (clears) or stops the release trace.</summary>
        public bool DevTrace(bool on)
        {
            m_TraceOn = on;
            ClearTrace();
            Mod.Log.Info($"Riders [trace]: {(on ? "ON" : "OFF")}");
            return on;
        }

        private void ClearTrace()
        {
            m_Trace.Clear();
            m_TraceSpots.Clear();
            Array.Clear(m_TraceCounts, 0, m_TraceCounts.Length);
            Array.Clear(m_EarlyExposed, 0, 2);
            Array.Clear(m_EarlyVanished, 0, 2);
            for (int g = 0; g < 2; g++)
            {
                m_TraceClasses[g].Clear();
                m_TraceSamples[g].Clear();
                m_TraceAges[g].Clear();
            }
        }

        private void TraceReleased(Entity c, bool reset)
        {
            if (!m_TraceOn)
                return;
            if (!m_Trace.ContainsKey(c))
                m_TraceCounts[0, 0]++;
            m_Trace[c] = new TraceEntry { Frame = m_Simulation.frameIndex, Group = 0, Reset = reset };
            if (EntityManager.HasComponent<Transform>(c))
                m_TraceSpots.Add(EntityManager.GetComponentData<Transform>(c).m_Position);
        }

        /// <summary>Dev seam (bridge rider control): the release points of the riders traced since the trace went on, the deleted ones
        /// included. The matched control is placed here, so a spot whose riders vanish fast still gets its control walkers.</summary>
        public List<float3> DevTraceSpots() => new List<float3>(m_TraceSpots);

        /// <summary>Dev seam (bridge rider control): places a grounded walker at <paramref name="at"/> (one of our riders' release points)
        /// the way a release does it, minus the seat: the position, HumanCurrentLane(Obsolete) for vanilla's lane pick, the walker reset,
        /// Updated. It joins the trace as matched control. False for a seated, gone or non-walking creature.</summary>
        public bool DevReleaseControl(Entity walker, float3 at)
        {
            EntityManager em = EntityManager;
            if (!em.Exists(walker) || em.HasComponent<Deleted>(walker) || em.HasComponent<CurrentVehicle>(walker) ||
                !em.HasComponent<HumanCurrentLane>(walker) || !em.HasComponent<Transform>(walker))
                return false;
            LeaveWalkPlace(walker);   // before the lane write below: no stale LaneObject entry on the lane it walked on
            Transform t = em.GetComponentData<Transform>(walker);
            t.m_Position = at;
            em.SetComponentData(walker, t);
            em.SetComponentData(walker, new HumanCurrentLane(CreatureLaneFlags.Obsolete));
            SkiCustodyRelease.ResetWalker(em, walker);
            em.AddComponent<Updated>(walker);
            if (m_TraceOn)
            {
                if (!m_Trace.ContainsKey(walker))
                    m_TraceCounts[1, 0]++;
                m_Trace[walker] = new TraceEntry { Frame = m_Simulation.frameIndex, Group = 1, Reset = true };
            }
            return true;
        }

        /// <summary>Each frame while the trace holds creatures: capture the ones Deleted this frame, drop the gone and the survivors.</summary>
        private void TickTrace()
        {
            if (m_Trace.Count == 0)
                return;
            EntityManager em = EntityManager;
            uint now = m_Simulation.frameIndex;
            m_TraceScratch.Clear();
            m_TraceExposedNow.Clear();
            foreach (KeyValuePair<Entity, TraceEntry> kv in m_Trace)
            {
                Entity c = kv.Key;
                TraceEntry e = kv.Value;
                int g = e.Group;
                uint age = now - e.Frame;
                bool early = age <= EarlyWindowFrames && !e.Exposed;
                if (!em.Exists(c))
                {
                    m_TraceCounts[g, 3]++;   // destroyed before we saw Deleted: counted as vanished in the early window (conservative)
                    if (early) { m_EarlyExposed[g]++; m_EarlyVanished[g]++; }
                    m_TraceScratch.Add(c);
                }
                else if (em.HasComponent<Deleted>(c))
                {
                    m_TraceCounts[g, 1]++;
                    bool arrived = Capture(c, e, now);
                    if (early)
                    {
                        m_EarlyExposed[g]++;
                        if (!arrived)
                            m_EarlyVanished[g]++;
                    }
                    m_TraceScratch.Add(c);
                }
                else
                {
                    if (!e.Exposed && age >= EarlyWindowFrames)
                    {
                        m_EarlyExposed[g]++;   // alive through the early window
                        m_TraceExposedNow.Add(c);
                    }
                    if (age > TraceWindowFrames)
                    {
                        m_TraceCounts[g, 2]++;
                        m_TraceScratch.Add(c);
                    }
                }
            }
            foreach (Entity c in m_TraceExposedNow)
            {
                TraceEntry e = m_Trace[c];
                e.Exposed = true;
                m_Trace[c] = e;
            }
            foreach (Entity c in m_TraceScratch)
                m_Trace.Remove(c);
        }

        /// <summary>Records the deleted creature's last state; true when it had arrived (its citizen is in the building it walked to).</summary>
        private bool Capture(Entity c, TraceEntry e, uint now)
        {
            EntityManager em = EntityManager;
            int g = e.Group;
            PathFlags pf = em.HasComponent<PathOwner>(c) ? em.GetComponentData<PathOwner>(c).m_State : 0;
            string cls = (pf & PathFlags.Stuck) != 0 ? "stuck" : (pf & PathFlags.Failed) != 0 ? "failed" : "other";
            Entity citizen = em.HasComponent<Game.Creatures.Resident>(c) ? em.GetComponentData<Game.Creatures.Resident>(c).m_Citizen : Entity.Null;
            bool arrived = false;
            Entity target = em.HasComponent<Target>(c) ? em.GetComponentData<Target>(c).m_Target : Entity.Null;
            if (citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<CurrentBuilding>(citizen))
                arrived = target != Entity.Null && em.GetComponentData<CurrentBuilding>(citizen).m_CurrentBuilding == target;
            if (arrived)
                cls = "arrived";
            m_TraceClasses[g].TryGetValue(cls, out int n);
            m_TraceClasses[g][cls] = n + 1;
            m_TraceAges[g].Add(now - e.Frame);
            if (m_TraceSamples[g].Count < 12)
            {
                var sb = new StringBuilder();
                sb.Append($"{c.Index}:{c.Version} age {now - e.Frame} {cls} path [{pf}]");
                if (em.HasComponent<Blocker>(c))
                {
                    Blocker b = em.GetComponentData<Blocker>(c);
                    sb.Append($" blocker {b.m_Blocker.Index}:{b.m_Blocker.Version} {b.m_Type}");
                }
                sb.Append($" target {target.Index}:{target.Version}");
                if (citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<TravelPurpose>(citizen))
                    sb.Append($" purpose {em.GetComponentData<TravelPurpose>(citizen).m_Purpose}");
                if (em.HasComponent<HumanCurrentLane>(c))
                {
                    HumanCurrentLane l = em.GetComponentData<HumanCurrentLane>(c);
                    sb.Append($" lane {l.m_Lane.Index}:{l.m_Lane.Version} [{l.m_Flags}]");
                }
                sb.Append(e.Reset ? " reset" : " no-reset");
                m_TraceSamples[g].Add(sb.ToString());
                Mod.Log.Info($"Riders [trace]: {(g == 0 ? "rider" : "control")} deleted {sb}");
            }
            return arrived;
        }

        /// <summary>The trace as JSON for the bridge (rider traceread): per group tracked / deleted / survived / unseen / live, deleted by
        /// class (stuck, failed, arrived, other), the median age at deletion, the early window (exposed / vanished within
        /// EarlyWindowFrames of release) and up to 12 samples.</summary>
        public string DevTraceRead()
        {
            var sb = new StringBuilder("{");
            sb.Append($"\"on\":{(m_TraceOn ? "true" : "false")},\"live\":{m_Trace.Count}");
            for (int g = 0; g < 2; g++)
            {
                List<uint> ages = m_TraceAges[g];
                ages.Sort();
                uint med = ages.Count > 0 ? ages[ages.Count / 2] : 0;
                sb.Append($",\"{(g == 0 ? "riders" : "control")}\":{{\"tracked\":{m_TraceCounts[g, 0]},\"deleted\":{m_TraceCounts[g, 1]}," +
                          $"\"survived\":{m_TraceCounts[g, 2]},\"unseen\":{m_TraceCounts[g, 3]},\"medianAge\":{med}," +
                          $"\"early\":{{\"window\":{EarlyWindowFrames},\"exposed\":{m_EarlyExposed[g]},\"vanished\":{m_EarlyVanished[g]}}},\"classes\":{{");
                bool first = true;
                foreach (KeyValuePair<string, int> kv in m_TraceClasses[g])
                {
                    sb.Append($"{(first ? "" : ",")}\"{kv.Key}\":{kv.Value}");
                    first = false;
                }
                sb.Append("},\"samples\":[");
                for (int i = 0; i < m_TraceSamples[g].Count; i++)
                    sb.Append($"{(i == 0 ? "" : ",")}\"{m_TraceSamples[g][i].Replace("\"", "'")}\"");
                sb.Append("]}");
            }
            sb.Append("}");
            return sb.ToString();
        }
    }
}
