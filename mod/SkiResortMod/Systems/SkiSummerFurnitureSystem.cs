// Summer furniture: while a ski area is in season, the summer-only vanilla props of its buildings (the parasols and deck chairs of the
// lodges' pool and plaza terraces) are put away; out of season the game rebuilds them from the prefab rows. Rules: SeasonDressRules.cs.
//   * Why: those props carry WeatherObject m_ForbidSnow (WeatherObject.cs:38-41). The game removes them only while the owner's
//     Surface.m_AccumulatedSnow is at least 15 (SubObjectSystem.cs:3382-3385), the lodge roof's weather: a warm spring day brought them
//     back with every trail open (r140 check, April 15:30), and a new season opened with them out until the first snowfall.
//   * Which buildings: the resort's top-level buildings (SkiResortAttractivenessSystem.CopyTopLevelLinks) and the lift stations
//     (CopyLiftViews), the set SkiRackSeasonSystem dresses. Which props: a sub-object whose prefab forbids snow (SeasonDressRules.IsSummerOnly
//     over its ObjectRequirementElement rows). Table sets, benches, heaters and lamps never do.
//   * Season: the building's ski area (OffSeasonStaffSystem: in season once observed with an open run); a building in no area follows the
//     whole resort (SeasonDressRules.StoreSummerFurniture). Unknown: nothing changes.
//   * Put away = the game's own removal: the prop gets Deleted (with its activity seats: a hidden deck chair would keep its seat, and a
//     guest would lie on air). Not Hidden: SubObjectHiddenSystem strips Hidden from any owned object whose owner is not hidden
//     (SubObjectHiddenSystem.cs:140-166, 1.7.0f1), and the seat would stay. A save made in season holds no parasols, as a save made in a snowy
//     week does in vanilla.
//   * Back out of season: one SubObjectsUpdated event per building (WetnessSystem.cs:91-95's idiom) and the game rebuilds the rows (with
//     its snow rule). Once per load also for each building with summer-only rows at its first look out of season.
//   * Re-created in season (the game rebuilds a lodge's props when its snow crosses 15, a tool touches it): the next pass, at most
//     CheckEveryFrames later, puts them away.
// Phase (load-bearing): Modification1, before SubObjectSystem (Modification2B) and SubObjectReferencesSystem (Modification3) of the same
// frame, so a Deleted prop leaves its owner's SubObject buffer before CleanUpSystem destroys it. Game mode only.
// Logs: one ARMED line per load, one [season] line per pass that put away or asked back, a one-shot "!!!" catch that
// turns the system off until the next load (the props then follow the game's snow rule again).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using SubObject = Game.Objects.SubObject;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSummerFurnitureSystem : GameSystemBase
    {
        private const string Tag = "SummerFurniture";
        private const int CheckEveryFrames = 32;   // a prop the game re-creates in season stands at most this long (about half a second)

        private SkiResortAttractivenessSystem m_Attractiveness;
        private OffSeasonStaffSystem m_OffSeason;
        private EntityArchetype m_EventArchetype;

        private bool m_Game, m_Armed, m_Failed;
        private int m_Frame;
        private readonly Dictionary<Entity, bool> m_SummerOnly = new Dictionary<Entity, bool>();     // object prefab -> forbids snow
        private readonly Dictionary<Entity, bool> m_HasSummerRows = new Dictionary<Entity, bool>();  // building prefab -> such a row
        private readonly Dictionary<Entity, Entity> m_SignOf = new Dictionary<Entity, Entity>();
        private readonly HashSet<Entity> m_Stored = new HashSet<Entity>(), m_ShowChecked = new HashSet<Entity>(), m_Signs = new HashSet<Entity>();
        private readonly List<Entity> m_Buildings = new List<Entity>(), m_LinkSigns = new List<Entity>(), m_Subs = new List<Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_Lifts = new List<SkiResortAttractivenessSystem.LiftScoreView>();

        /// <summary>Props put away and rebuilds asked this load (dev / bridge).</summary>
        public int StoredThisLoad { get; private set; }
        public int AskedThisLoad { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_EventArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<SubObjectsUpdated>());
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Armed = m_Failed = false;
            m_Frame = 0;
            m_Stored.Clear();
            m_ShowChecked.Clear();
            m_SummerOnly.Clear();
            m_HasSummerRows.Clear();
            StoredThisLoad = AskedThisLoad = 0;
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
                if (!m_Armed)
                {
                    m_Armed = true;
                    SkiLog.Armed(Tag, $"{Tag}: ARMED (in season the parasols and deck chairs of the resort's buildings are put away, out of " +
                                 $"season the game rebuilds them; every {CheckEveryFrames} frames; ObjectRequirementFlags.Snow = " +
                                 $"{(int)ObjectRequirementFlags.Snow}, the rule's {SeasonDressRules.SnowFlag})");
                }
                Pass();
            }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error($"!!! {nameof(SkiSummerFurnitureSystem)} EXCEPTION: the summer furniture is off until the next load (parasols and " +
                              $"deck chairs follow the game's snow rule). Please report this stack:\n{e}");
            }
        }

        private void Pass()
        {
            m_SignOf.Clear();
            m_Signs.Clear();
            m_Attractiveness.CopyTopLevelLinks(m_Buildings, m_LinkSigns);
            for (int i = 0; i < m_Buildings.Count; i++)
                Link(m_Buildings[i], m_LinkSigns[i]);
            m_Attractiveness.CopyLiftViews(m_Lifts);
            foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_Lifts)
            {
                Link(v.Base, v.Sign);
                Link(v.Top, v.Sign);
            }
            int inSeason = 0;
            foreach (Entity s in m_Signs)
                inSeason += m_OffSeason.IsInSeason(s) ? 1 : 0;

            int stored = 0, storedAt = 0, asked = 0;
            foreach (KeyValuePair<Entity, Entity> kv in m_SignOf)
            {
                Entity b = kv.Key, sign = kv.Value;
                if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Temp>(b) ||
                    !EntityManager.TryGetComponent(b, out PrefabRef pr))
                    continue;
                bool areaIn = sign != Entity.Null && m_OffSeason.IsInSeason(sign);
                bool areaKnown = areaIn || (sign != Entity.Null && m_OffSeason.IsOffSeason(sign));
                if (SeasonDressRules.StoreSummerFurniture(sign != Entity.Null, areaKnown, areaIn, inSeason))
                {
                    int n = PutAway(b);
                    if (n > 0)
                    {
                        stored += n;
                        storedAt++;
                        m_Stored.Add(b);
                    }
                    continue;
                }
                if (sign != Entity.Null && !areaKnown)
                    continue;   // the area's season is not known yet: the game's own rule
                if (SeasonDressRules.AskRebuildOnShow(m_Stored.Contains(b), m_ShowChecked.Contains(b), HasSummerRows(pr.m_Prefab)))
                {
                    AskRebuild(b);
                    asked++;
                }
                m_Stored.Remove(b);
                m_ShowChecked.Add(b);
            }
            StoredThisLoad += stored;
            AskedThisLoad += asked;
            if (stored > 0 || asked > 0)
                Mod.Log.Info($"{Tag} [season]: " + (stored > 0 ? $"{stored} summer prop(s) put away at {storedAt} building(s)" : "nothing put away") +
                             (asked > 0 ? $"; {asked} building(s) out of season, the game rebuilds their props" : string.Empty) +
                             $" ({inSeason} of {m_Signs.Count} ski area(s) in season; {StoredThisLoad} put away, {AskedThisLoad} rebuilt this load)");
        }

        private void Link(Entity building, Entity sign)
        {
            if (building == Entity.Null)
                return;
            if (sign != Entity.Null)
                m_Signs.Add(sign);
            if (!m_SignOf.TryGetValue(building, out Entity have) || have == Entity.Null)
                m_SignOf[building] = sign;
        }

        /// <summary>Deletes the building's summer-only props (the game's own removal). Returns how many.</summary>
        private int PutAway(Entity building)
        {
            if (!EntityManager.TryGetBuffer(building, true, out DynamicBuffer<SubObject> subs))
                return 0;
            m_Subs.Clear();                 // copied first: the structural changes below invalidate the buffer
            for (int i = 0; i < subs.Length; i++)
                m_Subs.Add(subs[i].m_SubObject);
            int n = 0;
            foreach (Entity s in m_Subs)
            {
                if (!EntityManager.TryGetComponent(s, out PrefabRef sp) || !SummerOnly(sp.m_Prefab) ||
                    EntityManager.HasComponent<Deleted>(s) || EntityManager.HasComponent<Temp>(s))
                    continue;
                EntityManager.AddComponent<Deleted>(s);
                n++;
            }
            return n;
        }

        /// <summary>The object prefab forbids snow (its own WeatherObject rows), once per prefab per load.</summary>
        private bool SummerOnly(Entity prefab)
        {
            if (m_SummerOnly.TryGetValue(prefab, out bool yes))
                return yes;
            int forbid = 0;
            if (EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<ObjectRequirementElement> req))
                for (int i = 0; i < req.Length; i++)
                    forbid |= (int)req[i].m_ForbidFlags;
            yes = SeasonDressRules.IsSummerOnly(forbid);
            m_SummerOnly[prefab] = yes;
            return yes;
        }

        /// <summary>A building prefab has a row whose prop (or a variant of its placeholder) forbids snow, once per prefab per load.</summary>
        private bool HasSummerRows(Entity buildingPrefab)
        {
            if (m_HasSummerRows.TryGetValue(buildingPrefab, out bool yes))
                return yes;
            yes = false;
            if (EntityManager.TryGetBuffer(buildingPrefab, true, out DynamicBuffer<Game.Prefabs.SubObject> rows))
                for (int i = 0; i < rows.Length && !yes; i++)
                {
                    Entity p = rows[i].m_Prefab;
                    if (SummerOnly(p))
                        yes = true;
                    else if (EntityManager.TryGetBuffer(p, true, out DynamicBuffer<PlaceholderObjectElement> variants))
                        for (int v = 0; v < variants.Length && !yes; v++)
                            yes = SummerOnly(variants[v].m_Object);
                }
            m_HasSummerRows[buildingPrefab] = yes;
            return yes;
        }

        /// <summary>One SubObjectsUpdated event naming <paramref name="building"/> (WetnessSystem.cs:91-95's idiom): the game rebuilds its
        /// sub-objects from the prefab rows at SubObjectSystem (Modification2B) of this frame; the event cleanup removes the entity.</summary>
        private void AskRebuild(Entity building)
        {
            using (var created = new Unity.Collections.NativeArray<Entity>(1, Unity.Collections.Allocator.Temp))
            {
                EntityManager.CreateEntity(m_EventArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                EntityManager.SetComponentData(created[0], new SubObjectsUpdated(building));
            }
        }
    }
}
