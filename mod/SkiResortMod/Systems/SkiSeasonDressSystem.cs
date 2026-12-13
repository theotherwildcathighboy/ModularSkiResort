// Season dress: our buildings dress for the resort's season with the game's own snow rule. Rules: SeasonDressRules.cs, RackSeasonRules.cs.
//   * The input: SubObjectSystem places a building's snow-gated props (WeatherObject: the parasols and deck chairs forbid snow, the gas
//     heaters require it) by the building's Snow flag, Surface.m_AccumulatedSnow >= 15 (SubObjectSystem.cs:3382-3385, :2094-2143,
//     1.7.0f1). While the building's ski area is in season this system holds that roof snow at SeasonDressRules.HoldSnow or above: the game
//     then dresses the building for winter by itself (tables and heaters, no parasols, loaded racks) and never re-creates what it would
//     not place. Out of season the weather decides again: WetnessSystem moves the roof snow and asks the rebuild when it crosses 15
//     (WetnessSystem.cs:66-96; the building prefab's m_SubObjectMask names Snow, and the rack patch below adds it).
//     Deleting the props in season made the game re-create them on every pass, and hiding a rack failed: SubObjectHiddenSystem strips
//     Hidden from every owned object whose owner is not hidden (SubObjectHiddenSystem.cs:133-166), so both racks drew.
//   * Racks: at each game load every loaded ski rack prefab gets a "requires snow" requirement row, each empty rack prefab a "forbids
//     snow" row (the WeatherObject idiom, WeatherObject.cs:28-41), and each building prefab an empty rack row at each loaded rack row's
//     place (RackSeasonRules.TwinsToAdd). The game places exactly one of the two. A load in the Editor or the menu takes the patch back
//     (the Editor places every row). Nothing of it is saved: a save holds the sub-objects the game placed, old saves keep their racks
//     until the first rebuild below.
//   * Which buildings: the resort's top-level buildings (SkiResortAttractivenessSystem.CopyTopLevelLinks) and the lift stations
//     (CopyLiftViews) of our prefabs (a vanilla hotel linked to the resort keeps the weather) whose prefab has a snow-gated row. Season: the building's ski area (OffSeasonStaffSystem: in season once observed
//     with an open run); a building in no area follows the whole resort (SeasonDressRules.HoldWinterDress). At a load nothing is decided
//     (no hold, no rebuild) until the building's area season is known (SeasonDressRules.Decides: deciding earlier dressed buildings for summer
//     and back each load); an area still unknown after SeasonWaitPasses simulated passes follows the weather (a pause does not count:
//     SeasonDressRules.WaitPassCounts).
//   * Rebuild: a building whose Snow flag turns on with the hold, or that has a sub-object the flag of now would not place (an old save's
//     loaded rack in summer, a parasol from a warm day), gets one SubObjectsUpdated event (WetnessSystem.cs:91-95's idiom), once per
//     flag state (SeasonDressRules.AskAgain): no loop.
// Phase (load-bearing): Modification1, before SubObjectSystem (Modification2B) of the same frame, so the held snow and the event reach the
// rebuild together. Game mode only.
// Logs: one [prefab] line per load (the rack patch), one ARMED line, one [season] line when a pass asked a rebuild or the held count or the
// leftover count changed, a one-shot "!!!" catch that takes the rack patch back and turns the system off until the next load.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using SubObject = Game.Objects.SubObject;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSeasonDressSystem : GameSystemBase
    {
        private const string Tag = "SeasonDress";
        private const int CheckEveryFrames = 32;   // SeasonDressRules.HoldSnow is sized for this (one WetnessSystem tick between passes)

        private SkiResortAttractivenessSystem m_Attractiveness;
        private OffSeasonStaffSystem m_OffSeason;
        private PrefabSystem m_Prefabs;
        private Game.Simulation.SimulationSystem m_Simulation;   // frameIndex (SimulationSystem.cs:68): the wait counts only simulated passes
        private EntityArchetype m_EventArchetype;
        private EntityQuery m_ObjectPrefabs, m_BuildingPrefabs;

        private bool m_Game, m_Armed, m_Failed, m_Patched, m_HaveSimFrame;
        private uint m_SimFrame;
        private int m_Frame, m_LastHeld = -1, m_LastLeft = -1, m_LastWaiting = -1, m_Passes;
        private readonly Dictionary<Entity, int> m_Gate = new Dictionary<Entity, int>();              // object prefab -> snow gate
        private readonly Dictionary<Entity, bool> m_SeasonRows = new Dictionary<Entity, bool>();      // building prefab -> a snow-gated row
        private readonly Dictionary<Entity, bool> m_AskedFlag = new Dictionary<Entity, bool>();       // building -> Snow flag at its last ask
        private readonly Dictionary<Entity, Entity> m_SignOf = new Dictionary<Entity, Entity>();
        private readonly HashSet<Entity> m_Signs = new HashSet<Entity>();
        private readonly List<Entity> m_Buildings = new List<Entity>(), m_LinkSigns = new List<Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_Lifts = new List<SkiResortAttractivenessSystem.LiftScoreView>();
        private readonly List<Entity> m_RackPrefabs = new List<Entity>(), m_EmptyPrefabs = new List<Entity>();

        /// <summary>Roofs held snowy in the last pass, raises and rebuilds this load, twin rows the rack patch added (dev / bridge).</summary>
        public int HeldNow { get; private set; }
        public int RaisedThisLoad { get; private set; }
        public int AskedThisLoad { get; private set; }
        public int TwinRows { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();
            m_EventArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<SubObjectsUpdated>());
            m_ObjectPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            m_BuildingPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<BuildingData>(),
                                               ComponentType.ReadOnly<Game.Prefabs.SubObject>());
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Armed = m_Failed = false;
            m_Frame = CheckEveryFrames - 1;   // the first pass runs on the first frame; it decides once the areas' seasons are known (Decides)
            m_LastHeld = m_LastLeft = m_LastWaiting = -1;
            m_Passes = 0;
            m_HaveSimFrame = false;
            m_AskedFlag.Clear();
            HeldNow = RaisedThisLoad = AskedThisLoad = 0;
            try
            {
                if (m_Game)
                    PatchRacks();
                else if (m_Patched)
                    UnpatchRacks();
            }
            catch (Exception e)
            {
                Fail(e);
            }
            m_Gate.Clear();         // after the patch: the rack prefabs gate on snow now
            m_SeasonRows.Clear();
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
                    SkiLog.Armed(Tag, $"{Tag}: ARMED (in season the roofs of the resort's buildings hold snow {SeasonDressRules.HoldSnow} " +
                                 $"(the game's limit {SeasonDressRules.GameSnowLimit}), so the game dresses them for winter; every {CheckEveryFrames} " +
                                 $"frames; ObjectRequirementFlags.Snow = {(int)ObjectRequirementFlags.Snow}, the rule's {SeasonDressRules.SnowFlag})");
                }
                Pass();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e)
        {
            m_Failed = true;
            Mod.Log.Error($"!!! {nameof(SkiSeasonDressSystem)} EXCEPTION: the season dress is off until the next load (the props and racks " +
                          $"follow the roof's weather). Please report this stack:\n{e}");
            try
            {
                if (m_Patched)
                    UnpatchRacks();
            }
            catch (Exception)
            {
                // the next load patches afresh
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
            int inSeason = 0, unknown = 0;
            foreach (Entity s in m_Signs)
            {
                if (m_OffSeason.IsInSeason(s))
                    inSeason++;
                else if (!m_OffSeason.IsOffSeason(s))
                    unknown++;
            }
            // a load waits for the areas' seasons (SeasonDressRules.Decides): no hold, no rebuild before them
            // the wait counts only passes the simulation ran through (SeasonDressRules.WaitPassCounts): a pause never ends it
            bool waitOver = m_Passes >= SeasonDressRules.SeasonWaitPasses;
            uint simFrame = m_Simulation.frameIndex;
            bool counts = SeasonDressRules.WaitPassCounts(m_HaveSimFrame, m_SimFrame, simFrame);
            m_SimFrame = simFrame;
            m_HaveSimFrame = true;
            if (!waitOver && counts && ++m_Passes == SeasonDressRules.SeasonWaitPasses && unknown > 0)
                Mod.Log.Info($"{Tag} [season]: {unknown} ski area(s) still have no known season after {SeasonDressRules.SeasonWaitPasses} passes: " +
                             "their buildings follow the weather from now on");

            int held = 0, raised = 0, asked = 0, left = 0, waiting = 0;
            foreach (KeyValuePair<Entity, Entity> kv in m_SignOf)
            {
                Entity b = kv.Key, sign = kv.Value;
                if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Temp>(b) ||
                    !EntityManager.TryGetComponent(b, out PrefabRef pr) || !SeasonRows(pr.m_Prefab) ||
                    !EntityManager.TryGetComponent(b, out Surface surface))
                    continue;
                bool areaIn = sign != Entity.Null && m_OffSeason.IsInSeason(sign);
                bool areaKnown = areaIn || (sign != Entity.Null && m_OffSeason.IsOffSeason(sign));
                if (!SeasonDressRules.Decides(sign != Entity.Null, areaKnown, unknown, waitOver))
                {
                    waiting++;
                    continue;
                }
                bool turnsOn = false;
                if (SeasonDressRules.HoldWinterDress(sign != Entity.Null, areaKnown, areaIn, inSeason))
                {
                    held++;
                    int v = SeasonDressRules.Held(surface.m_AccumulatedSnow, out turnsOn);
                    if (v != surface.m_AccumulatedSnow)
                    {
                        surface.m_AccumulatedSnow = (byte)v;
                        EntityManager.SetComponentData(b, surface);
                        raised++;
                    }
                }
                bool flag = SeasonDressRules.SnowFlagOn(surface.m_AccumulatedSnow);
                if (!turnsOn && !AnyMismatch(b, flag))
                {
                    m_AskedFlag.Remove(b);   // dressed as the flag says: a later mismatch asks again
                    continue;
                }
                bool before = m_AskedFlag.TryGetValue(b, out bool flagThen);
                if (SeasonDressRules.AskAgain(before, flagThen, flag))
                {
                    AskRebuild(b);
                    m_AskedFlag[b] = flag;
                    asked++;
                }
                else
                {
                    left++;
                }
            }
            HeldNow = held;
            RaisedThisLoad += raised;
            AskedThisLoad += asked;
            if (asked > 0 || held != m_LastHeld || left != m_LastLeft || waiting != m_LastWaiting)
            {
                m_LastHeld = held;
                m_LastLeft = left;
                m_LastWaiting = waiting;
                Mod.Log.Info($"{Tag} [season]: {held} building(s) held snowy for the season" +
                             (waiting > 0 ? $", {waiting} wait for their ski area's season (no change before it is known)" : string.Empty) +
                             (asked > 0 ? $", {asked} rebuilt to follow their Snow flag" : string.Empty) +
                             (left > 0 ? $", {left} still show a prop their flag would not place (asked once, not again)" : string.Empty) +
                             $" ({inSeason} of {m_Signs.Count} ski area(s) in season" + (unknown > 0 ? $", {unknown} not known yet" : string.Empty) + $"; {AskedThisLoad} rebuilt, {RaisedThisLoad} roof raise(s) this load)");
            }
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

        /// <summary>A sub-object of <paramref name="building"/> the game would not place with <paramref name="snowFlag"/>.</summary>
        private bool AnyMismatch(Entity building, bool snowFlag)
        {
            if (!EntityManager.TryGetBuffer(building, true, out DynamicBuffer<SubObject> subs))
                return false;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity s = subs[i].m_SubObject;
                if (!EntityManager.TryGetComponent(s, out PrefabRef sp) || EntityManager.HasComponent<Deleted>(s) || EntityManager.HasComponent<Temp>(s))
                    continue;
                if (SeasonDressRules.Mismatch(Gate(sp.m_Prefab), snowFlag))
                    return true;
            }
            return false;
        }

        /// <summary>The object prefab's snow gate (SeasonDressRules.SnowGate over its requirement rows without a requirement entity), once
        /// per prefab per load.</summary>
        private int Gate(Entity prefab)
        {
            if (m_Gate.TryGetValue(prefab, out int gate))
                return gate;
            int require = 0, forbid = 0;
            if (EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<ObjectRequirementElement> req))
                for (int i = 0; i < req.Length; i++)
                    if (req[i].m_Requirement == Entity.Null)
                    {
                        require |= (int)req[i].m_RequireFlags;
                        forbid |= (int)req[i].m_ForbidFlags;
                    }
            gate = SeasonDressRules.SnowGate(require, forbid);
            m_Gate[prefab] = gate;
            return gate;
        }

        /// <summary>One of our building prefabs (SeasonDressRules.IsOwnPrefab: a vanilla building linked to the resort keeps the weather's
        /// look) has a row whose prop (or a variant of its placeholder) is snow-gated, once per prefab per load.</summary>
        private bool SeasonRows(Entity buildingPrefab)
        {
            if (m_SeasonRows.TryGetValue(buildingPrefab, out bool yes))
                return yes;
            yes = false;
            bool own = m_Prefabs.TryGetPrefab(buildingPrefab, out PrefabBase pb) && pb != null && SeasonDressRules.IsOwnPrefab(pb.name);
            if (own && EntityManager.TryGetBuffer(buildingPrefab, true, out DynamicBuffer<Game.Prefabs.SubObject> rows))
                for (int i = 0; i < rows.Length && !yes; i++)
                {
                    Entity p = rows[i].m_Prefab;
                    if (Gate(p) != 0)
                        yes = true;
                    else if (EntityManager.TryGetBuffer(p, true, out DynamicBuffer<PlaceholderObjectElement> variants))
                        for (int v = 0; v < variants.Length && !yes; v++)
                            yes = Gate(variants[v].m_Object) != 0;
                }
            m_SeasonRows[buildingPrefab] = yes;
            return yes;
        }

        /// <summary>One SubObjectsUpdated event naming <paramref name="building"/> (WetnessSystem.cs:91-95's idiom): the game rebuilds its
        /// sub-objects from the prefab rows at SubObjectSystem (Modification2B) of this frame; the event cleanup removes the entity.</summary>
        private void AskRebuild(Entity building)
        {
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_EventArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                EntityManager.SetComponentData(created[0], new SubObjectsUpdated(building));
            }
        }

        // ---- the rack patch ---------------------------------------------------------------------------------------------------------

        /// <summary>Loaded racks require snow, empty racks forbid it, and each building prefab gets an empty rack row at each loaded rack row
        /// (RackSeasonRules). Idempotent: a second load finds the rows and requirements in place.</summary>
        private void PatchRacks()
        {
            string[] loaded = RackSeasonRules.LoadedNames();
            var names = new string[loaded.Length + 2];
            Array.Copy(loaded, names, loaded.Length);
            names[loaded.Length] = RackSeasonRules.EmptyAFrame;
            names[loaded.Length + 1] = RackSeasonRules.EmptyWall;
            Entity[] found = PrefabLookup.Resolve(m_Prefabs, m_ObjectPrefabs, nameof(StaticObjectPrefab), names);
            Entity emptyA = found[loaded.Length], emptyW = found[loaded.Length + 1];
            var kindOf = new Dictionary<Entity, RackKind>();
            for (int n = 0; n < loaded.Length; n++)
            {
                RackKind k = RackSeasonRules.KindOf(loaded[n]);
                Entity empty = k == RackKind.AFrame ? emptyA : emptyW;
                if (found[n] != Entity.Null && empty != Entity.Null)
                    kindOf[found[n]] = k;
            }
            m_RackPrefabs.Clear();
            m_EmptyPrefabs.Clear();
            int required = 0, forbidden = 0;
            foreach (Entity p in kindOf.Keys)
            {
                m_RackPrefabs.Add(p);
                required += AddRequirement(p, ObjectRequirementFlags.Snow, 0) ? 1 : 0;
            }
            foreach (Entity e in new[] { emptyA, emptyW })
                if (e != Entity.Null)
                {
                    m_EmptyPrefabs.Add(e);
                    forbidden += AddRequirement(e, 0, ObjectRequirementFlags.Snow) ? 1 : 0;
                }
            m_Patched = true;

            int added = 0, buildings = 0, already = 0;
            var rackRows = new List<RackSeasonRules.RackRow>();
            var add = new List<int>();
            using (NativeArray<Entity> prefabs = m_BuildingPrefabs.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity bp in prefabs)
                {
                    DynamicBuffer<Game.Prefabs.SubObject> rows = EntityManager.GetBuffer<Game.Prefabs.SubObject>(bp, true);
                    rackRows.Clear();
                    bool any = false;
                    for (int i = 0; i < rows.Length; i++)
                    {
                        Entity p = rows[i].m_Prefab;
                        RackKind loadedKind = kindOf.TryGetValue(p, out RackKind k) ? k : RackKind.None;
                        RackKind emptyKind = p == emptyA && p != Entity.Null ? RackKind.AFrame : p == emptyW && p != Entity.Null ? RackKind.Wall : RackKind.None;
                        any |= loadedKind != RackKind.None;
                        rackRows.Add(new RackSeasonRules.RackRow { Loaded = loadedKind, Empty = emptyKind, Pos = rows[i].m_Position });
                    }
                    if (!any)
                        continue;
                    add.Clear();
                    if (RackSeasonRules.TwinsToAdd(rackRows, add) == 0)
                    {
                        already++;
                        continue;
                    }
                    var twins = new List<Game.Prefabs.SubObject>(add.Count);
                    foreach (int i in add)
                    {
                        Game.Prefabs.SubObject twin = rows[i];
                        twin.m_Prefab = rackRows[i].Loaded == RackKind.AFrame ? emptyA : emptyW;
                        twins.Add(twin);
                    }
                    DynamicBuffer<Game.Prefabs.SubObject> write = EntityManager.GetBuffer<Game.Prefabs.SubObject>(bp);
                    foreach (Game.Prefabs.SubObject t in twins)
                        write.Add(t);
                    added += twins.Count;
                    buildings++;
                    if (EntityManager.TryGetComponent(bp, out ObjectGeometryData geo) && (geo.m_SubObjectMask & ObjectRequirementFlags.Snow) == 0)
                    {
                        geo.m_SubObjectMask |= ObjectRequirementFlags.Snow;   // WetnessSystem asks the rebuild when this roof's snow crosses 15
                        EntityManager.SetComponentData(bp, geo);
                    }
                }
            }
            TwinRows = added;
            Mod.Log.Info($"{Tag} [prefab]: {m_RackPrefabs.Count} loaded rack prefab(s) require snow ({required} new), {m_EmptyPrefabs.Count} of 2 " +
                         $"empty rack prefab(s) forbid it ({forbidden} new); {added} empty rack row(s) added to {buildings} building prefab(s), " +
                         $"{already} already had theirs" +
                         (emptyA == Entity.Null || emptyW == Entity.Null ? " (an empty rack is not loaded: its loaded racks stay as they are)" : string.Empty));
        }

        /// <summary>Takes the rack patch back (a load into the Editor or the menu): the empty rack rows and the two requirement rows.</summary>
        private void UnpatchRacks()
        {
            m_Patched = false;
            var empties = new HashSet<Entity>(m_EmptyPrefabs);
            int removed = 0;
            if (empties.Count > 0)
                using (NativeArray<Entity> prefabs = m_BuildingPrefabs.ToEntityArray(Allocator.Temp))
                {
                    foreach (Entity bp in prefabs)
                    {
                        DynamicBuffer<Game.Prefabs.SubObject> rows = EntityManager.GetBuffer<Game.Prefabs.SubObject>(bp);
                        for (int i = rows.Length - 1; i >= 0; i--)
                            if (empties.Contains(rows[i].m_Prefab))
                            {
                                rows.RemoveAt(i);
                                removed++;
                            }
                    }
                }
            foreach (Entity p in m_RackPrefabs)
                RemoveRequirement(p, ObjectRequirementFlags.Snow, 0);
            foreach (Entity e in m_EmptyPrefabs)
                RemoveRequirement(e, 0, ObjectRequirementFlags.Snow);
            Mod.Log.Info($"{Tag} [prefab]: rack patch taken back for a load out of game mode ({removed} empty rack row(s) removed)");
            m_RackPrefabs.Clear();
            m_EmptyPrefabs.Clear();
            TwinRows = 0;
        }

        /// <summary>Adds one requirement row (the WeatherObject idiom: its own group, after the prefab's rows) unless the prefab has it.</summary>
        private bool AddRequirement(Entity prefab, ObjectRequirementFlags require, ObjectRequirementFlags forbid)
        {
            if (!EntityManager.HasBuffer<ObjectRequirementElement>(prefab))
                EntityManager.AddBuffer<ObjectRequirementElement>(prefab);
            DynamicBuffer<ObjectRequirementElement> buf = EntityManager.GetBuffer<ObjectRequirementElement>(prefab);
            for (int i = 0; i < buf.Length; i++)
                if (buf[i].m_Requirement == Entity.Null && buf[i].m_RequireFlags == require && buf[i].m_ForbidFlags == forbid)
                    return false;
            buf.Add(new ObjectRequirementElement(require, forbid, buf.Length));
            return true;
        }

        private void RemoveRequirement(Entity prefab, ObjectRequirementFlags require, ObjectRequirementFlags forbid)
        {
            if (!EntityManager.Exists(prefab) || !EntityManager.HasBuffer<ObjectRequirementElement>(prefab))
                return;
            DynamicBuffer<ObjectRequirementElement> buf = EntityManager.GetBuffer<ObjectRequirementElement>(prefab);
            for (int i = buf.Length - 1; i >= 0; i--)
                if (buf[i].m_Requirement == Entity.Null && buf[i].m_RequireFlags == require && buf[i].m_ForbidFlags == forbid)
                    buf.RemoveAt(i);
        }
    }
}
