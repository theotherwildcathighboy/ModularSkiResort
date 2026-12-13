// Summer ski racks: out of season, each loaded ski rack of our lodges and stations shows its empty frame. Rules: RackSeasonRules.cs.
//   * Which racks: the sub-objects of the resort's top-level buildings (SkiResortAttractivenessSystem.CopyTopLevelLinks: lodges, the school,
//     patrol) and of the lift stations (CopyLiftViews: Base and Top) whose prefab is a loaded rack (RackSeasonRules.KindOf).
//   * Season: the building's ski area (OffSeasonStaffSystem.IsOffSeason, no open run for 12 game hours); a building in no area follows the
//     whole resort (RackSeasonRules.ShowEmpty).
//   * The swap: the loaded rack gets Game.Tools.Hidden + BatchesUpdated (not drawn, GenerateObjectsSystem.cs:976-977's idiom) and the empty
//     rack of its frame stands at the same Transform as a never-saved prop (the ParkFeatureSystem.Spawn idiom: the prefab's archetype minus
//     Static, plus Stopped, InterpolatedTransform and LivePath). Hidden is not saved and ClearSystem destroys every PrefabRef entity on a
//     load, so a save holds the loaded racks only: old saves keep their objects, and the first pass after a load swaps again.
//   * Self-heal: a vanilla tool strips Hidden from an object it touches (ApplyObjectsSystem.cs:507), and a moved or rebuilt building makes
//     new rack entities. Each pass re-hides, re-stands what moved and deletes an empty rack whose loaded rack is gone.
//   * In season: the empty rack goes (Deleted) and the loaded rack shows again (Hidden removed + BatchesUpdated).
// Phase: Modification4B (Mod.cs, beside ParkFeatureSystem: a Deleted tag at 4B reaches Modification5 before CleanUpSystem). Game mode only.
// Log discipline: one ARMED line per load, one [prefab] line, one [season] line when the count of empty racks changes, a one-shot "!!!" catch
// that shows every rack loaded again and turns the system off until the next load.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRackSeasonSystem : GameSystemBase
    {
        private const string Tag = "Racks";
        private const int CheckEveryFrames = 64;

        private struct PrefabInfo
        {
            public Entity Prefab;
            public EntityArchetype Archetype;
        }

        /// <summary>One loaded rack shown empty: the never-saved empty rack and the Transform it was stood at.</summary>
        private struct Swap
        {
            public Entity Empty;
            public Transform At;
        }

        private SkiResortAttractivenessSystem m_Attractiveness;
        private OffSeasonStaffSystem m_OffSeason;
        private PrefabSystem m_Prefabs;

        private bool m_Game, m_Armed, m_Failed, m_Resolved;
        private int m_Frame, m_LastEmpty = -1;
        private readonly Dictionary<Entity, RackKind> m_LoadedKind = new Dictionary<Entity, RackKind>();
        private readonly Dictionary<RackKind, PrefabInfo> m_Empty = new Dictionary<RackKind, PrefabInfo>();
        private readonly Dictionary<Entity, Swap> m_Swaps = new Dictionary<Entity, Swap>();
        private readonly Dictionary<Entity, Entity> m_SignOf = new Dictionary<Entity, Entity>();
        private readonly List<Entity> m_Buildings = new List<Entity>(), m_Signs = new List<Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_Lifts = new List<SkiResortAttractivenessSystem.LiftScoreView>();
        private readonly HashSet<Entity> m_KnownSigns = new HashSet<Entity>();
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>(), m_Subs = new List<Entity>();

        /// <summary>Loaded racks shown empty now, and loaded racks seen in the last pass (dev / bridge).</summary>
        public int EmptyNow => m_Swaps.Count;
        public int RacksSeen { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Swaps.Clear();      // ClearSystem destroyed every empty rack; Hidden is not saved, so every loaded rack shows
            m_Armed = m_Failed = m_Resolved = false;
            m_Frame = 0;
            m_LastEmpty = -1;
            RacksSeen = 0;
        }

        protected override void OnUpdate()
        {
            if (!m_Game || m_Failed)
                return;
            try
            {
                if (++m_Frame < CheckEveryFrames)
                    return;
                m_Frame = 0;
                if (!m_Resolved)
                    Resolve();
                if (!m_Armed)
                {
                    m_Armed = true;
                    SkiLog.Armed(Tag, $"{Tag}: ARMED (summer ski racks: out of season a loaded rack shows its empty frame, every {CheckEveryFrames} " +
                                 $"frames; {m_LoadedKind.Count} loaded rack prefab(s), {m_Empty.Count} of 2 empty rack prefab(s))");
                }
                Pass();
            }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error($"!!! {nameof(SkiRackSeasonSystem)} EXCEPTION: the summer racks are off until the next load (every rack shows " +
                              $"loaded; the saved racks are untouched). Please report this stack:\n{e}");
                try
                {
                    foreach (KeyValuePair<Entity, Swap> kv in m_Swaps)
                        Restore(kv.Key, kv.Value);
                    m_Swaps.Clear();
                }
                catch (Exception)
                {
                    // the load clears what is left
                }
            }
        }

        private void Pass()
        {
            if (m_LoadedKind.Count == 0 || m_Empty.Count == 0)
                return;
            // building -> sign, and the areas whose season is known
            m_SignOf.Clear();
            m_KnownSigns.Clear();
            m_Attractiveness.CopyTopLevelLinks(m_Buildings, m_Signs);
            for (int i = 0; i < m_Buildings.Count; i++)
                Link(m_Buildings[i], m_Signs[i]);
            m_Attractiveness.CopyLiftViews(m_Lifts);
            foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_Lifts)
            {
                Link(v.Base, v.Sign);
                Link(v.Top, v.Sign);
            }
            int off = 0;
            foreach (Entity s in m_KnownSigns)
                off += m_OffSeason.IsOffSeason(s) ? 1 : 0;

            m_Seen.Clear();
            int racks = 0;
            foreach (KeyValuePair<Entity, Entity> kv in m_SignOf)
            {
                Entity building = kv.Key;
                if (!EntityManager.Exists(building) || EntityManager.HasComponent<Deleted>(building) ||
                    !EntityManager.TryGetBuffer(building, true, out DynamicBuffer<SubObject> subs))
                    continue;
                Entity sign = kv.Value;
                bool empty = RackSeasonRules.ShowEmpty(sign != Entity.Null, sign != Entity.Null && m_OffSeason.IsOffSeason(sign), m_KnownSigns.Count, off);
                m_Subs.Clear();                 // copied first: a structural change below invalidates the buffer
                for (int i = 0; i < subs.Length; i++)
                    m_Subs.Add(subs[i].m_SubObject);
                foreach (Entity rack in m_Subs)
                {
                    if (!EntityManager.TryGetComponent(rack, out PrefabRef pr) || !m_LoadedKind.TryGetValue(pr.m_Prefab, out RackKind kind) ||
                        EntityManager.HasComponent<Deleted>(rack) || EntityManager.HasComponent<Temp>(rack) ||
                        !EntityManager.TryGetComponent(rack, out Transform at))
                        continue;
                    racks++;
                    m_Seen.Add(rack);
                    if (empty && m_Empty.TryGetValue(kind, out PrefabInfo info))
                        StandEmpty(rack, at, info);
                    else if (m_Swaps.TryGetValue(rack, out Swap sw))
                    {
                        Restore(rack, sw);
                        m_Swaps.Remove(rack);
                    }
                }
            }
            // empty racks whose loaded rack is gone (bulldozed, rebuilt, its building left the lists)
            m_Gone.Clear();
            foreach (KeyValuePair<Entity, Swap> kv in m_Swaps)
                if (!m_Seen.Contains(kv.Key))
                    m_Gone.Add(kv.Key);
            foreach (Entity r in m_Gone)
            {
                Restore(r, m_Swaps[r]);
                m_Swaps.Remove(r);
            }
            RacksSeen = racks;
            if (m_Swaps.Count != m_LastEmpty)
            {
                m_LastEmpty = m_Swaps.Count;
                Mod.Log.Info($"{Tag} [season]: {m_Swaps.Count} of {racks} loaded rack(s) show their empty frame ({off} of {m_KnownSigns.Count} " +
                             "known ski area(s) off-season)");
            }
        }

        private void Link(Entity building, Entity sign)
        {
            if (building == Entity.Null)
                return;
            if (sign != Entity.Null)
                m_KnownSigns.Add(sign);
            if (!m_SignOf.TryGetValue(building, out Entity have) || have == Entity.Null)
                m_SignOf[building] = sign;
        }

        /// <summary>Hides the loaded rack (again, after a tool stripped Hidden) and stands its empty frame at the rack's Transform.</summary>
        private void StandEmpty(Entity rack, Transform at, PrefabInfo info)
        {
            if (!EntityManager.HasComponent<Hidden>(rack))
            {
                EntityManager.AddComponent<Hidden>(rack);
                EntityManager.AddComponent<BatchesUpdated>(rack);
            }
            if (m_Swaps.TryGetValue(rack, out Swap sw) && EntityManager.Exists(sw.Empty) && !EntityManager.HasComponent<Deleted>(sw.Empty) &&
                math.all(sw.At.m_Position == at.m_Position) && math.all(sw.At.m_Rotation.value == at.m_Rotation.value))
                return;
            if (sw.Empty != Entity.Null)
                DeleteEmpty(sw.Empty);
            m_Swaps[rack] = new Swap { Empty = Spawn(info, at), At = at };
        }

        /// <summary>Deletes the empty rack and shows the loaded one again.</summary>
        private void Restore(Entity rack, Swap sw)
        {
            DeleteEmpty(sw.Empty);
            if (EntityManager.Exists(rack) && !EntityManager.HasComponent<Deleted>(rack) && EntityManager.HasComponent<Hidden>(rack))
            {
                EntityManager.RemoveComponent<Hidden>(rack);
                EntityManager.AddComponent<BatchesUpdated>(rack);
            }
        }

        private void DeleteEmpty(Entity e)
        {
            if (e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e))
                EntityManager.AddComponent<Deleted>(e);
        }

        /// <summary>One never-saved empty rack (ParkFeatureSystem.Spawn's idiom).</summary>
        private Entity Spawn(PrefabInfo info, Transform at)
        {
            Entity prop;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(info.Archetype, one);
                prop = one[0];
            }
            EntityManager.RemoveComponent<Static>(prop);
            EntityManager.AddComponent<Stopped>(prop);
            EntityManager.AddComponent<InterpolatedTransform>(prop);
            EntityManager.AddComponent<LivePath>(prop);
            EntityManager.SetComponentData(prop, new PrefabRef(info.Prefab));
            EntityManager.SetComponentData(prop, at);
            EntityManager.SetComponentData(prop, new InterpolatedTransform(at));
            if (EntityManager.HasComponent<PseudoRandomSeed>(prop))
                EntityManager.SetComponentData(prop, new PseudoRandomSeed(1));
            return prop;
        }

        /// <summary>The loaded rack prefabs and the two empty ones by name, once per load (PIPELINE PREFABID). A missing empty rack leaves
        /// its loaded racks as they are, with one [prefab] line.</summary>
        private void Resolve()
        {
            m_Resolved = true;
            m_LoadedKind.Clear();
            m_Empty.Clear();
            string[] loaded = RackSeasonRules.LoadedNames();
            string[] names = new string[loaded.Length + 2];
            Array.Copy(loaded, names, loaded.Length);
            names[loaded.Length] = RackSeasonRules.EmptyAFrame;
            names[loaded.Length + 1] = RackSeasonRules.EmptyWall;
            Entity[] found = PrefabLookup.Resolve(m_Prefabs,
                GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>()), nameof(StaticObjectPrefab), names);
            for (int n = 0; n < loaded.Length; n++)
                if (found[n] != Entity.Null)
                    m_LoadedKind[found[n]] = RackSeasonRules.KindOf(loaded[n]);
            var missing = new List<string>();
            for (int k = 0; k < 2; k++)
            {
                Entity e = found[loaded.Length + k];
                RackKind kind = k == 0 ? RackKind.AFrame : RackKind.Wall;
                if (e != Entity.Null && EntityManager.TryGetComponent(e, out ObjectData od) && od.m_Archetype.Valid)
                    m_Empty[kind] = new PrefabInfo { Prefab = e, Archetype = od.m_Archetype };
                else
                    missing.Add(names[loaded.Length + k]);
            }
            Mod.Log.Info($"{Tag} [prefab]: {m_LoadedKind.Count} loaded rack prefab(s), empty racks " +
                         (missing.Count == 0 ? "both found" : $"not loaded (their loaded racks stay as they are): {string.Join(", ", missing)}"));
        }
    }
}
