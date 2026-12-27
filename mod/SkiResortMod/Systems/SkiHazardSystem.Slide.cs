// Mountain hazards, the slides.
// The pure rules are HazardSlideRules.cs; this partial applies them in SkiHazardSystem's hourly pass, main thread, no per-frame work.
//   The roll   per trail at the passes 05:00, 06:00 and 07:00 of a day (HazardSlideRules.Gate): "Mountain hazards" and "Avalanches" on, the
//              city's Natural disasters on (CityConfigurationSystem.naturalDisasters), not covered by patrol, no debris yet, not decided
//              today, H >= 0.40. Then the occupancy (below): occupied waits for the next pass, at 07:00 the day is skipped. Then the dice
//              (saved facts: the trail's top in cm and the day key) against the chance. The day's decision is saved (SkiTrailHazard bit 4 +
//              m_Spare): a reload never rolls twice.
//   THE ORDER (custody first): a slide fires only when no ski carrier is on the trail AND no rider of ours is in
//              custody at, or bound to, any building it would destroy (SkiRiderSystem.RidersAt: line, holding spot, lunch seat, a lift's
//              carriers, a skier's lodge) AND no rider of ours is on the carriers of a lift it would close. The buildings
//              it would destroy: the oriented footprint touches its snow (SlideSnow), not spared (HazardSlideRules.FateOf: only the resort's own),
//              at most the size's count, the nearest to the center line first. In the same pass, in this order: (1) debris on the runout, the trail closed (reason Debris);
//              (2) every lift whose line chord crosses the snow, and every lift whose station is destroyed, gets the debris close
//              (SkiLiftService bit 1 + m_Spare0: the Close lift path, boarding stops at once, the empty loop holds); (3) the buildings get
//              vanilla's Damage + Destroy events (DestroyAbandonedSystem's and DebugSystem's path: no EventPrefab, no target buffer, so the
//              InitializeSystem :649 trap does not apply) and vanilla's destroyed icon. The window lies before lift hours (09:00) and outside lunch, so the hill is
//              empty; the occupancy check proves it per building. This file calls no custody API (gate HAZARDCUSTODY): it never moves,
//              releases or seats a rider; it waits for them.
//   Clear      debris and the lift close end after the size's clear time (AvalancheSizeRules: 2 to 72 game hours, less with an active patrol building)
//              (minute resolution through the pass's expiry check). A destroyed building stays vanilla's (the player rebuilds or
//              bulldozes it); every reader of ours treats it as the DestroyedRules header says.
// Logs: "Hazard [event] Avalanche on ..." (the hub's ledger kind 13), "Hazard [event] ... closed: avalanche debris" (kind 14),
// "Hazard [damage]" per destroyed building, "Hazard [slide]" for a wait, a skipped day, a roll without a slide and the disasters gate (once a
// day per ski area), "Hazard [load]" (the reasons seeded from the save).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private struct PathBuilding
        {
            public Entity Entity, Prefab;
            public float2 Xz;
            public float Dist2;   // to the runout's center line (Targets: the nearest first after ours)
            public bool Sign, Owned, Station, Ours, Indestructible;
        }

        private EntityArchetype m_DamageEvent, m_DestroyEvent;
        private EntityQuery m_HazardQuery, m_LiftServiceQuery, m_BuildingQuery, m_MergedQuery, m_FireConfigQuery, m_DisasterConfigQuery, m_InsideQuery;
        private Game.Notifications.IconCommandSystem m_IconCommands;
        private SkiRiderSystem m_Riders;
        private SkiCarrierSystem m_Carriers;
        private LiftCensusSystem m_Census;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private Game.UI.NameSystem m_Names;

        private readonly HashSet<Entity> m_DebrisLifts = new HashSet<Entity>();   // base stations under a debris close (seeded at load)
        private readonly Dictionary<Entity, int> m_DisastersOffDay = new Dictionary<Entity, int>();   // ski area -> day key logged
        private readonly Dictionary<Entity, int> m_WaitDay = new Dictionary<Entity, int>();           // trail -> day key logged
        private readonly List<PathBuilding> m_PathBuildings = new List<PathBuilding>(64);
        private readonly List<Entity> m_AllBuildings = new List<Entity>(1024);                              // the pass's copy (ScanPath)
        private readonly List<Game.Objects.Transform> m_AllTransforms = new List<Game.Objects.Transform>(1024);
        private readonly HashSet<Entity> m_DestroyedThisPass = new HashSet<Entity>();   // one event pair per building a pass
        private readonly Dictionary<Entity, uint> m_SlideFrame = new Dictionary<Entity, uint>();   // trail -> frame of its last slide (undo)
        private uint m_PathScanFrame, m_DestroyedFrame, m_SeedCheckFrame, m_LoadFrame;
        private bool m_PathScanned, m_VanillaChecked, m_VanillaDestroy;
        private int m_Scans, m_ScanRead, m_ScanAll, m_BuildingsCapped, m_SlideLiftWaits;
        private double m_ScanMaxMs;
        private readonly List<Entity> m_ChordBases = new List<Entity>(64), m_ChordTops = new List<Entity>(64);
        private readonly List<float4> m_Chords = new List<float4>(64);
        private int m_SlideRolls, m_SlideWaits, m_SlideSkips, m_Slides, m_BuildingsDestroyed, m_LiftsClosed;

        private void CreateSlides()
        {
            m_DamageEvent = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Damage>());
            m_DestroyEvent = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Destroy>());
            m_HazardQuery = GetEntityQuery(ComponentType.ReadOnly<SkiTrailHazard>(), ComponentType.Exclude<Deleted>());
            m_LiftServiceQuery = GetEntityQuery(ComponentType.ReadOnly<SkiLiftService>(), ComponentType.Exclude<Deleted>());
            m_MergedQuery = GetEntityQuery(ComponentType.ReadOnly<SkiMergedLodge>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_BuildingQuery = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.Exclude<Destroyed>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>(), ComponentType.Exclude<Game.Objects.Placeholder>());   // every vanilla disaster
            // path skips Placeholder buildings (FloodCheckSystem.cs:262, WeatherPhenomenonSystem.cs:190, FireHazardSystem.cs:309-312)
            m_FireConfigQuery = GetEntityQuery(ComponentType.ReadOnly<FireConfigurationData>());
            m_DisasterConfigQuery = GetEntityQuery(ComponentType.ReadOnly<DisasterConfigurationData>());
            m_InsideQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Citizens.Citizen>(), ComponentType.ReadOnly<Game.Citizens.CurrentBuilding>(),
                ComponentType.Exclude<Deleted>());
            CreateRoads();   // road edges and snow sheds (SkiHazardSystem.Roads.cs)
            m_IconCommands = World.GetOrCreateSystemManaged<Game.Notifications.IconCommandSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Carriers = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Names = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
        }

        private void ResetSlides()
        {
            m_DebrisLifts.Clear();
            m_DisastersOffDay.Clear();
            m_WaitDay.Clear();
            m_PathBuildings.Clear();
            m_AllBuildings.Clear();
            m_AllTransforms.Clear();
            m_DestroyedThisPass.Clear();
            m_SlideFrame.Clear();
            m_PathScanned = m_VanillaChecked = false;
            m_SeedCheckFrame = 0;
            m_SlideRolls = m_SlideWaits = m_SlideSkips = m_Slides = m_BuildingsDestroyed = m_LiftsClosed = 0;
            m_Scans = m_ScanRead = m_ScanAll = m_BuildingsCapped = m_SlideLiftWaits = 0;
            m_ScanMaxMs = 0;
            ResetDay();     // SkiHazardSystem.Daytime.cs
            ResetRoads();   // SkiHazardSystem.Roads.cs
            ResetPaths();   // SkiHazardSystem.Path.cs
        }

        // ------------------------------------------------------------------------------------------------ load (fix-check N4)

        /// <summary>The reasons of the saved hazard states, before the first pass (which waits for the patrol lists): a saved control,
        /// danger or debris closure reads closed from the load, and the first pass logs no "closed (was None)". The debris-closed lifts are
        /// listed for their expiry. One summary line.</summary>
        private void SeedReasons(uint now)
        {
            m_Seeded = true;
            m_LoadFrame = now;
            int control = 0, danger = 0, debris = 0;
            using (NativeArray<Entity> trails = m_HazardQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity t in trails)
                {
                    SkiTrailHazard hz = EntityManager.GetComponentData<SkiTrailHazard>(t);
                    HazardReason r = AvalancheRules.ReasonOf(hz.State, now);
                    if (r == HazardReason.Debris && TryGetSlide(t, hz.m_DebrisUntilFrame, out SkiTrailSlide s) && !m_SlideBook.Exists(o => o.Same(s)))
                        m_SlideBook.Add(s);
                    if (r == HazardReason.None)
                        continue;
                    m_Reason[t] = r;
                    if (r == HazardReason.Control) control++;
                    else if (r == HazardReason.Danger) danger++;
                    else debris++;
                }
            }
            m_DebrisLifts.Clear();
            using (NativeArray<Entity> lifts = m_LiftServiceQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity b in lifts)
                    if (EntityManager.GetComponentData<SkiLiftService>(b).DebrisFlag)
                        m_DebrisLifts.Add(b);
            }
            m_Version++;
            Mod.Log.Info($"Hazard [load] closures as saved: {control + danger + debris} trail(s) closed (control {control}, danger {danger}, " +
                         $"debris {debris}), {m_DebrisLifts.Count} lift(s) with a debris close; the first pass keeps them");
            NoteDebrisLifts("debris close as saved");   // the lifts' service follows at once, also after a switch-on
        }

        /// <summary>While the pass cannot run (the ready gate, no climate table), a seeded reason whose saved time
        /// ended is dropped (a Control or a debris), so a stalled pass never holds a trail shut. A Danger closure has no time: it waits for
        /// the pass. At most once every 256 frames.</summary>
        private void ExpireSeeded(uint now)
        {
            if (m_Reason.Count == 0 || (m_SeedCheckFrame != 0 && (int)(now - m_SeedCheckFrame) < 256))
                return;
            m_SeedCheckFrame = now == 0 ? 1u : now;
            bool changed = false;
            foreach (Entity t in new List<Entity>(m_Reason.Keys))
            {
                HazardReason r = EntityManager.TryGetComponent(t, out SkiTrailHazard hz) ? AvalancheRules.ReasonOf(hz.State, now) : HazardReason.None;
                if (r == m_Reason[t])
                    continue;
                if (r == HazardReason.None)
                    m_Reason.Remove(t);
                else
                    m_Reason[t] = r;
                changed = true;
                Mod.Log.Info($"Hazard [trail] \"{NameOf(t)}\" {(r == HazardReason.None ? "open again" : "now " + r)}: its saved time ended " +
                             "before the first hazard pass");
            }
            if (changed)
                Published();
        }

        /// <summary>A slide hit <paramref name="trail"/> after <paramref name="frame"/> (memory only: the undo stack is memory too).</summary>
        internal bool SlidSince(Entity trail, uint frame) => m_SlideFrame.TryGetValue(trail, out uint f) && (int)(f - frame) > 0;

        /// <summary>A trail edit wrote the trail's hazard state (join, reshape, undo: TrailSystem): its reason follows at once (a joined
        /// debris closes the trail now, a cleared one opens it), not at the next pass.</summary>
        internal void RefreshReason(Entity trail)
        {
            if (!m_SeenOn || m_Disabled || !EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                return;
            HazardReason r = AvalancheRules.ReasonOf(hz.State, m_Simulation.frameIndex);
            bool changed = m_Memo.TryGetValue(trail, out TrailMemo m) ? SetReason(trail, r, m.H, m.Covered)
                         : SetReasonNoMemo(trail, r);
            if (changed)
                Published();
            NoteDebrisExpiry(trail, m_Simulation.frameIndex);
            AdoptSlide(trail, hz);   // the slide's record follows the debris onto this trail (SkiHazardSystem.Path.cs)
        }

        private bool SetReasonNoMemo(Entity trail, HazardReason r)
        {
            HazardReason was = m_Reason.TryGetValue(trail, out HazardReason w) ? w : HazardReason.None;
            if (was == r)
                return false;
            if (r == HazardReason.None)
                m_Reason.Remove(trail);
            else
                m_Reason[trail] = r;
            return true;
        }

        // ------------------------------------------------------------------------------------------------ the slide step (per trail, per pass)

        /// <summary>The slide decision of one trail at this pass (after Step). True when its reason changed (debris).</summary>
        private bool SlideStep(Entity trail, in TrailMemo m, uint now, double hourOfDay, int dayKey, int frequency)
        {
            if (!EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                return false;
            bool changed = ClearDebrisIfDone(trail, ref hz, now);
            bool debrisNow = (hz.m_Flags & AvalancheRules.FlagDebris) != 0 && AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now);
            bool decided = hz.SlideDecidedOn(dayKey);
            SlideGate g = HazardSlideRules.Gate(true, SkiResortSettings.AvalanchesOn, NaturalDisastersOn, m.Covered, hourOfDay, decided, debrisNow,
                                                m.H, false);
            if (g == SlideGate.DisastersOff && m.H >= HazardSlideRules.SlideFrom && HazardSlideRules.InWindow(hourOfDay) && !m.Covered &&
                !debrisNow && m.Gate != Entity.Null && (!m_DisastersOffDay.TryGetValue(m.Gate, out int logged) || logged != dayKey))
            {
                m_DisastersOffDay[m.Gate] = dayKey;
                Mod.Log.Info($"Hazard [slide] ski area {m.Gate.Index}:{m.Gate.Version}: no slide on \"{NameOf(trail)}\" (danger {m.H:F2}): the " +
                             "city's Natural disasters setting is off");
            }
            if (g != SlideGate.Roll)
            {
                if (HazardSlideRules.MarksDay(g))
                    EntityManager.SetComponentData(trail, hz.WithSlideDecision(dayKey));
                return changed;
            }
            // the dice first (one roll a day, the same answer at every pass): no path and no building scan on the many days without a slide
            double chance = math.min(1.0, HazardSlideRules.Chance(m.H) * SlopeLoadRules.ChanceFactor(m.LoadM)), dice = HazardSlideRules.Dice(m.TopXCm, m.TopZCm, dayKey);
            bool slides = m.HasRelease && dice < chance;
            byte size = slides ? RolledSize(trail, m, dayKey, 0) : (byte)0;
            TrailMemo aimed = size > 0 ? Aimed(trail, m, size) : m;
            if (aimed.Runout == null)
            {
                EntityManager.SetComponentData(trail, hz.WithSlideDecision(dayKey));   // no slide today, or no way down
                if (m.HasRelease)
                {
                    m_SlideRolls++;
                    Mod.Log.Info($"Hazard [slide] \"{NameOf(trail)}\" rolled, no slide (dice {dice:F3}, chance {chance:F3} at danger {m.H:F2}; " +
                                 $"frequency {frequency} % is in the danger){(slides ? ": no path down the slope" : "")}");
                }
                return changed;
            }

            // Occupancy: the slide waits for every skier and rider (the order: custody first)
            var hits = new List<PathBuilding>();
            var lifts = new List<Entity>();
            bool occupied = Occupancy(trail, aimed, hits, lifts, out string why, out int capped);
            g = HazardSlideRules.Gate(true, true, true, false, hourOfDay, false, false, m.H, occupied);
            if (g == SlideGate.Wait)
            {
                m_SlideWaits++;
                if (!m_WaitDay.TryGetValue(trail, out int w) || w != dayKey)
                {
                    m_WaitDay[trail] = dayKey;
                    Mod.Log.Info($"Hazard [slide] \"{NameOf(trail)}\" waits for the next hourly pass (until 07:00): {why}");
                }
                return changed;
            }
            hz = hz.WithSlideDecision(dayKey);
            EntityManager.SetComponentData(trail, hz);
            if (g == SlideGate.SkipDay)
            {
                m_SlideSkips++;
                Mod.Log.Info($"Hazard [slide] \"{NameOf(trail)}\" no slide today: still occupied at 07:00 ({why})");
                return changed;
            }
            m_SlideRolls++;
            return Slide(trail, aimed, hz, now, hits, lifts, chance, dice, capped) | changed;
        }

        /// <summary>Who keeps the slide from firing now: skiers on the trail, riders at a building in the path. Fills the buildings it
        /// would destroy and the lifts it would close (chords across its snow, lifts of a destroyed station). True = occupied.</summary>
        private bool Occupancy(Entity trail, in TrailMemo m, List<PathBuilding> destroy, List<Entity> lifts, out string why, out int capped)
        {
            why = null;
            capped = 0;
            int skiers = m_DayOccupancy ? 0 : m_Carriers.CarriersOn(trail);   // a daytime slide catches them (SkiHazardSystem.Daytime.cs)
            if (!m_DayOccupancy && m.Crossed != null)
                foreach (CrossedTrail c in m.Crossed)
                    skiers += m_Carriers.CarriersOn(c.Trail);
            if (skiers > 0)
                why = $"{skiers} skier(s) on the trail or on one the slide crosses";
            if ((int)(m_Simulation.frameIndex - m_LoadFrame) < (int)AvalancheRules.FramesPerHour)
                why = (why == null ? "" : why + "; ") + "the first game hour after the load (the rider tables settle first)";
            if (why != null)
                return true;   // already occupied, no path scan
            m_PathBuildings.Clear();
            ScanPath(m, m_PathBuildings);
            return PathTargets(m, m_PathBuildings, destroy, lifts, ref why, out capped);
        }

        /// <summary>The buildings that the slide destroys and the lifts it closes. True: a rider is at one of them.
        /// <paramref name="found"/>: the buildings in the snow (ScanPath).</summary>
        private bool PathTargets(in TrailMemo m, List<PathBuilding> found, List<PathBuilding> destroy, List<Entity> lifts, ref string why, out int capped)
        {
            BuildingTargets(m, found, destroy, ref why, out capped);
            if (!AvalancheSizeRules.Harms(m.Slide.m_Size))
                return why != null;   // a sluff closes no lift
            m_Census.CopyLiftChords(m_ChordBases, m_ChordTops, m_Chords);
            for (int i = 0; i < m_Chords.Count; i++)
            {
                Entity b = m_ChordBases[i];
                if (lifts.Contains(b) || !LiftHit(m, b, m_ChordTops[i], m_Chords[i], destroy))
                    continue;
                lifts.Add(b);
                // the debris close comes only with empty carriers, by the same rule as the buildings (wait, skip at 07:00)
                int aboard = m_Riders.RidersOnCarriers(b);
                if (aboard > 0)
                {
                    m_SlideLiftWaits++;
                    why = (why == null ? "" : why + "; ") + $"{aboard} rider(s) on the carriers of \"{LiftName(b)}\"";
                }
            }
            return why != null;
        }

        /// <summary>The slide closes this lift: it takes one of the two stations, or its snow runs under this piece of the line.</summary>
        private static bool LiftHit(in TrailMemo m, Entity baseStation, Entity topStation, float4 c, List<PathBuilding> destroy)
        {
            bool stationHit = false;
            foreach (PathBuilding d in destroy)
                stationHit |= d.Entity == baseStation || d.Entity == topStation;
            return stationHit || m.Snow.Under(c.xy, c.zw);
        }

        /// <summary>The buildings that the slide destroys. <paramref name="count"/>: for the hub, as if nobody were there, so the people of the moment
        /// change nothing.</summary>
        private void BuildingTargets(in TrailMemo m, List<PathBuilding> found, List<PathBuilding> destroy, ref string why, out int capped, bool count = false)
        {
            HashSet<Entity> people = count || SkiResortSettings.AvalancheInjuriesOn ? null : WithPeople(found);
            // the candidates (not spared), then the slide's targets: the nearest to the center line, at most the size's count
            var cand = new List<PathBuilding>();
            var riders = new List<int>();
            foreach (PathBuilding b in found)
            {
                int r = count ? 0 : m_Riders.RidersAt(b.Entity);
                if (HazardSlideRules.FateOf(b.Ours, b.Sign, b.Owned, b.Station, r, b.Indestructible, people != null && people.Contains(b.Entity)) ==
                    SlideBuildingFate.Spare)
                    continue;
                cand.Add(b);
                riders.Add(r);
            }
            var ours = new bool[cand.Count];
            var dist2 = new float[cand.Count];
            for (int i = 0; i < cand.Count; i++)
            {
                ours[i] = cand[i].Ours;
                dist2[i] = cand[i].Dist2;
            }
            int[] pick = HazardSlideRules.Targets(ours, dist2, cand.Count, AvalancheSizeRules.Buildings(m.Slide.m_Size));
            capped = cand.Count - pick.Length;
            foreach (int i in pick)
            {
                PathBuilding b = cand[i];
                if (HazardSlideRules.FateOf(b.Ours, b.Sign, b.Owned, b.Station, riders[i], b.Indestructible) == SlideBuildingFate.Occupied)
                    why = (why == null ? "" : why + "; ") + $"{riders[i]} rider(s) at \"{BuildingName(b.Entity, b.Prefab)}\"";
                else
                    destroy.Add(b);
            }
        }

        /// <summary>The standing buildings whose oriented plan footprint touches the slide's snow, with their marks for
        /// FateOf and Targets. Bounded: the entities and Transforms are copied once per pass (only when a trail reaches the
        /// occupancy step), then only the centers inside the slide's bounds + ReachCapM are read further. Timed for "Hazard [cost]".</summary>
        private void ScanPath(in TrailMemo m, List<PathBuilding> into)
        {
            if (AvalancheSizeRules.Buildings(m.Slide.m_Size) == 0)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            CopyBuildings();
            BuildingBox(m, out float2 lo, out float2 hi);
            int read = 0;
            for (int i = 0; i < m_AllBuildings.Count; i++)
            {
                Game.Objects.Transform t = m_AllTransforms[i];
                if (HazardSlideRules.InBox(t.m_Position.xz, lo, hi) && ReadBuilding(m, m_AllBuildings[i], t.m_Position, t.m_Rotation, into))
                    read++;
            }
            m_Scans++;
            m_ScanRead += read;
            m_ScanAll = m_AllBuildings.Count;
            m_ScanMaxMs = Math.Max(m_ScanMaxMs, SkiFrameCost.Ms(t0));
        }

        /// <summary>The city's buildings, copied once a frame.</summary>
        private void CopyBuildings()
        {
            uint now = m_Simulation.frameIndex;
            if (m_PathScanned && m_PathScanFrame == now)
                return;
            m_PathScanned = true;
            m_PathScanFrame = now;
            m_AllBuildings.Clear();
            m_AllTransforms.Clear();
            using (NativeArray<Entity> es = m_BuildingQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> ts = m_BuildingQuery.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                for (int i = 0; i < es.Length; i++)
                {
                    m_AllBuildings.Add(es[i]);
                    m_AllTransforms.Add(ts[i]);
                }
        }

        /// <summary>No building whose center lies outside this box is read for a slide.</summary>
        private static void BuildingBox(in TrailMemo m, out float2 lo, out float2 hi) =>
            HazardSlideRules.CorridorBounds(m.Runout, m.HalfWidthM + HazardSlideRules.ReachCapM, out lo, out hi);

        /// <summary>Lists one building of the box when its footprint touches the snow. False: it is gone.</summary>
        private bool ReadBuilding(in TrailMemo m, Entity e, float3 pos, quaternion turn, List<PathBuilding> into)
        {
            if (!EntityManager.TryGetComponent(e, out PrefabRef pr))
                return false;
            Entity prefab = pr.m_Prefab;
            float2 blo = new float2(-5f), bhi = new float2(5f);
            if (EntityManager.TryGetComponent(prefab, out ObjectGeometryData geo) && math.all(math.isfinite(geo.m_Bounds.min)) &&
                math.all(math.isfinite(geo.m_Bounds.max)))
            {
                blo = geo.m_Bounds.min.xz;
                bhi = geo.m_Bounds.max.xz;
            }
            HazardSlideRules.Footprint(pos, turn, blo, bhi, out float2 c0, out float2 c1, out float2 c2, out float2 c3);
            if (!m.Snow.Hits(c0, c1, c2, c3))
                return true;
            if (m_PrefabCatalog.CannonPrefabSet.Contains(prefab))
                return true;   // it stands above the snow, and the slide passes it
            bool station = m_PrefabCatalog.IsStation(prefab);
            into.Add(new PathBuilding
            {
                Entity = e, Prefab = prefab, Xz = pos.xz, Dist2 = HazardSlideRules.PolylineDist2(m.Runout, pos.xz),
                Sign = m_PrefabCatalog.IsSign(prefab), Owned = EntityManager.HasComponent<Owner>(e), Station = station,
                Ours = station || m_PrefabCatalog.IsUpgradeBuilding(prefab) || m_PrefabCatalog.OperationsPrefabSet.Contains(prefab),
                Indestructible = HazardSlideRules.Indestructible(IntegrityOf(prefab)),
            });
            return true;
        }

        /// <summary>The resort's buildings among <paramref name="hits"/> with a person inside, by the test vanilla uses for the people a
        /// destroyed building traps (Citizen + CurrentBuilding, AddHealthProblemSystem.cs:416). Read only when a slide is due and "Avalanches
        /// can injure people" is off.</summary>
        private HashSet<Entity> WithPeople(List<PathBuilding> hits)
        {
            var ours = new HashSet<Entity>();
            foreach (PathBuilding b in hits)
                if (b.Ours)
                    ours.Add(b.Entity);
            var with = new HashSet<Entity>();
            if (ours.Count == 0)
                return with;
            using (NativeArray<Game.Citizens.CurrentBuilding> at = m_InsideQuery.ToComponentDataArray<Game.Citizens.CurrentBuilding>(Allocator.Temp))   // perf-sync-ok: per slide of size 3 or more with a resort building in its path and injuries off (rare)
                for (int i = 0; i < at.Length && with.Count < ours.Count; i++)
                    if (ours.Contains(at[i].m_CurrentBuilding))
                        with.Add(at[i].m_CurrentBuilding);
            if (with.Count > 0)
                Mod.Log.Info($"Hazard [slide] {with.Count} of {ours.Count} resort building(s) in the path spared: people inside, and \"Avalanches can injure people\" is off");
            return with;
        }

        /// <summary>Vanilla's structural integrity of a building prefab (EventHelpers.GetStructuralIntegrity, 1.7.0f1 :136-159):
        /// DestructibleObjectData when the prefab has it, else the fire configuration's value by spawnable level. 0 (destructible) when the
        /// configuration is missing.</summary>
        private float IntegrityOf(Entity prefab)
        {
            if (EntityManager.TryGetComponent(prefab, out DestructibleObjectData d))
                return d.m_StructuralIntegrity;
            if (m_FireConfigQuery.IsEmptyIgnoreFilter)
                return 0f;
            FireConfigurationData f = m_FireConfigQuery.GetSingleton<FireConfigurationData>();
            int level = EntityManager.TryGetComponent(prefab, out SpawnableBuildingData s) ? s.m_Level : -1;
            return HazardSlideRules.BuildingIntegrity(level, f.m_BuildingStructuralIntegrity, f.m_StructuralIntegrityLevel1,
                f.m_StructuralIntegrityLevel2, f.m_StructuralIntegrityLevel3, f.m_StructuralIntegrityLevel4, f.m_StructuralIntegrityLevel5);
        }

        /// <summary>The slide itself, in the order of the file header: debris and the trail closed, the lifts' debris close, the buildings.</summary>
        private bool Slide(Entity trail, in TrailMemo m, SkiTrailHazard hz, uint now, List<PathBuilding> destroy, List<Entity> lifts, double chance,
                           double dice, int capped)
        {
            m_BuildingsCapped += capped;   // per slide, not per scan: here, so the forced slide (bridge) counts it too
            if (m_DestroyedFrame == now)
                destroy.RemoveAll(b => m_DestroyedThisPass.Contains(b.Entity));   // an earlier slide of this pass hit it
            bool patrol = m.Gate != Entity.Null && m_GatePatrols.TryGetValue(m.Gate, out List<PatrolCoverageRules.Patrol> pl) && pl.Count > 0;
            byte size = m.Slide.m_Size;
            double hours = AvalancheSizeRules.ClearHours(size, patrol);
            int until = AvalancheRules.FrameIn(now, hours);
            // (1) debris on the runout: the trail closes (entry-only, as every hazard closure)
            EntityManager.SetComponentData(trail, hz.WithDebris(m.DebrisFromCm, m.DebrisToCm, until));
            LoadSlid(trail, size);
            WriteSlide(trail, m, until, now);   // the record of its path, and the trails it crosses (SkiHazardSystem.Path.cs)
            m_Slides++;
            Mod.Log.Info($"Hazard [event] Avalanche on \"{NameOf(trail)}\" (ledger kind 13): size {size}, {m.Slide.LengthM:F0} m down the slope, debris {m.DebrisFromCm / 100.0:F0}-{m.DebrisToCm / 100.0:F0} m " +
                         $"along the trail, cleared in {hours:F0} h ({(patrol ? "a patrol building in the area" : "no patrol building in the area")}); " +
                         $"danger {m.H:F2}, dice {dice:F3} < chance {chance:F3}; {lifts.Count} lift(s) and {destroy.Count} building(s) in its path");
            m_SlideFrame[trail] = now;   // TrailSystem's undo keeps this newer debris (TrailHazardEditRules.Restored)
            m_LookPace[trail] = PaceOf();
            SkiResortDaySystem.Current?.NoteHazardEvent(m.Gate, SkiDayEventKind.Avalanche, trail, m_PendingHurt,
                cutOff: size >= AvalancheSizeRules.Large);   // the ledger kind 13 (Count = skiers hurt, 0 in the morning; flag 1 = a very large one)
            if (size > AvalancheSizeRules.Min)
                Cloud(trail, m);   // the powder cloud (a look only; it never blocks the slide)
            BreakTrees(NameOf(trail), m.Snow, m.Path, m.Slide.LengthM, m.HalfWidthM, size, now, m_LookPace[trail], m_OwnBlast ? Entity.Null : m.Gate, trail);   // SkiHazardSystem.Forest.cs
            bool changed = SetReason(trail, HazardReason.Debris, m.H, m.Covered);
            if (m_NextExpiry == 0 || (int)((uint)until - (uint)m_NextExpiry) < 0)
                m_NextExpiry = until;
            // (2) the lifts: the Close lift path (boarding stops now, the empty loop holds)
            foreach (Entity b in lifts)
                CloseLiftForDebris(b, until, hours, trail);
            // (3) the buildings: vanilla Destruction (nobody of ours is at them: Occupancy proved it in this pass)
            int lost = 0;
            long price = 0;
            foreach (PathBuilding b in destroy)
                if (DestroyBuilding(b, trail))
                {
                    lost++;
                    price += SkiMergeSystem.OwnConstructionCost(EntityManager, b.Entity);
                }
            if (lost > 0)
                SkiResortDaySystem.Current?.NoteHazardEvent(m.Gate, SkiDayEventKind.BuildingsLost, trail, lost);   // the ledger kind 15
            bool roads = false;
            if (AvalancheSizeRules.Harms(size))
                roads = RoadDebrisFor(trail, m, hours, now);   // (4) debris on the roads in the snow (SkiHazardSystem.Roads.cs)
            if (m_PendingHurt > 0 || lost > 0 || roads || lifts.Count > 0 || m.Crossed?.Count > 0)   // every slide closes its own trail: that alone is no news
                SkiNewsSystem.Current?.NoteAvalanche(m.Gate, trail, m_PendingHurt);
            if (m_OwnBlast)
                SkiRecordSystem.Current?.NoteBlast(m.Gate, trail, m.Slide);
            else
                SkiRecordSystem.Current?.NoteSlide(m.Gate, trail, m.Slide, lost, (int)math.min(price, int.MaxValue), m_PendingHurt);
            return changed;
        }

        /// <summary>Asks SkiAvalancheCloudSystem for this slide's powder cloud on the slide's own path (CloudPath). A look only: an error
        /// here is logged and the slide goes on.</summary>
        private void Cloud(Entity trail, in TrailMemo m)
        {
            try
            {
                SkiAvalancheCloudSystem.Current?.Request(trail, NameOf(trail), CloudPath(m.Slide), m.Slide, m_LookPace[trail]);
            }
            catch (Exception ex)
            {
                Mod.Log.Warn("Hazard [cloud] \"" + NameOf(trail) + "\": no cloud (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        /// <summary>A lift under the debris closes through the Close lift path until <paramref name="until"/>; a later debris close stays.</summary>
        private void CloseLiftForDebris(Entity baseStation, int until, double hours, Entity trail)
        {
            if (!EntityManager.Exists(baseStation) || EntityManager.HasComponent<Deleted>(baseStation))
                return;
            if (EntityManager.TryGetComponent(baseStation, out SkiLiftService s))
            {
                int keep = s.DebrisFlag && AvalancheRules.FrameAfter(s.m_Spare0, (uint)until) ? s.m_Spare0 : until;   // a later close stays
                EntityManager.SetComponentData(baseStation, s.WithDebrisClose(keep));   // read-modify-write (spare rule)
            }
            else
            {
                // SPARE-OK: a station that has none (no Close lift was ever pressed there)
                EntityManager.AddComponentData(baseStation, new SkiLiftService(0).WithDebrisClose(until));
            }
            m_DebrisLifts.Add(baseStation);
            m_LiftsClosed++;
            if (m_NextExpiry == 0 || (int)((uint)until - (uint)m_NextExpiry) < 0)
                m_NextExpiry = until;
            m_Riders.NoteLiftService(baseStation, $"avalanche debris close for {hours:F0} h");
            Mod.Log.Info($"Hazard [event] \"{LiftName(baseStation)}\" closed: avalanche debris (ledger kind 14) from \"{NameOf(trail)}\" for {hours:F0} h");
            SkiResortDaySystem.Current?.NoteHazardEvent(Entity.Null, SkiDayEventKind.LiftDebris, baseStation, 0);   // the ledger kind 14
        }

        /// <summary>Vanilla's destroy path for one building: a Damage event (full structural damage) and a Destroy event, as
        /// DestroyAbandonedSystem and the developer menu's "Destroy Selected Building" make them (Event entities: vanilla's DamageSystem and
        /// DestroySystem apply them in Modification2 and PrepareCleanUpSystem removes them).</summary>
        private bool DestroyBuilding(in PathBuilding b, Entity trail)
        {
            if (!EntityManager.Exists(b.Entity) || EntityManager.HasComponent<Deleted>(b.Entity) || EntityManager.HasComponent<Destroyed>(b.Entity))
                return false;
            uint now = m_Simulation.frameIndex;
            if (m_DestroyedFrame != now)
            {
                m_DestroyedFrame = now;
                m_DestroyedThisPass.Clear();
            }
            if (!m_DestroyedThisPass.Add(b.Entity))
                return false;   // a second slide of this pass reached it (its first event pair is not applied yet)
            if (!VanillaDestroyPresent())
                return false;
            EntityManager.SetComponentData(CreateOne(m_DamageEvent), new Game.Objects.Damage(b.Entity, new float3(1f, 0f, 0f)));
            EntityManager.SetComponentData(CreateOne(m_DestroyEvent), new Game.Objects.Destroy(b.Entity, Entity.Null));
            IconDestroyed(b.Entity);
            m_BuildingsDestroyed++;
            Mod.Log.Info($"Hazard [damage] \"{BuildingName(b.Entity, b.Prefab)}\" ({b.Entity.Index}:{b.Entity.Version}, " +
                         $"{(b.Station ? "lift station" : b.Ours ? "resort building" : "building")}) destroyed by the avalanche on \"{NameOf(trail)}\" " +
                         "(vanilla Damage + Destroy, destroyed icon; no rider of ours was at it)");
            return true;
        }

        /// <summary>Vanilla's destroyed notification on the ruin, as its disaster and collapse paths raise it (InitializeSystem.cs:680-685,
        /// WeatherDamageSystem.cs:132-134): the problem icons go, DisasterConfigurationData.m_DestroyedNotificationPrefab comes. No
        /// EventPrefab, no target.</summary>
        private void IconDestroyed(Entity building)
        {
            Game.Notifications.IconCommandBuffer icons = m_IconCommands.CreateCommandBuffer();
            icons.Remove(building, Game.Notifications.IconPriority.Problem);
            icons.Remove(building, Game.Notifications.IconPriority.FatalProblem);
            if (m_DisasterConfigQuery.IsEmptyIgnoreFilter)
                return;
            Entity icon = m_DisasterConfigQuery.GetSingleton<DisasterConfigurationData>().m_DestroyedNotificationPrefab;
            if (icon != Entity.Null)
                icons.Add(building, icon, Game.Notifications.IconPriority.FatalProblem, Game.Notifications.IconClusterLayer.Default,
                          Game.Notifications.IconFlags.IgnoreTarget);
        }

        /// <summary>Vanilla's DamageSystem and DestroySystem apply the events (both are lock rows). Without them no building
        /// is touched (logged once a load): the debris and the lift close still happen.</summary>
        private bool VanillaDestroyPresent()
        {
            if (!m_VanillaChecked)
            {
                m_VanillaChecked = true;
                m_VanillaDestroy = World.GetExistingSystemManaged<Game.Objects.DamageSystem>() != null &&
                                   World.GetExistingSystemManaged<Game.Objects.DestroySystem>() != null;
                if (!m_VanillaDestroy)
                    Mod.Log.Warn("Hazard [damage] vanilla's DamageSystem or DestroySystem is missing: slides leave buildings standing this load");
            }
            return m_VanillaDestroy;
        }

        /// <summary>One entity of an archetype (the single-entity CreateEntity overload needs ReadOnlySpan, absent from this target).</summary>
        private Entity CreateOne(EntityArchetype archetype)
        {
            using (var created = new Unity.Collections.NativeArray<Entity>(1, Unity.Collections.Allocator.Temp))
            {
                EntityManager.CreateEntity(archetype, created);
                return created[0];
            }
        }

        // ------------------------------------------------------------------------------------------------ expiry

        /// <summary>A debris span whose until frame passed is cleared (bit 1, span, until; spare rule). The reason follows through ReasonOf.
        /// False: the reason change (if any) is SetReason's.</summary>
        private bool ClearDebrisIfDone(Entity trail, ref SkiTrailHazard hz, uint now)
        {
            if ((hz.m_Flags & AvalancheRules.FlagDebris) == 0 || AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now))
                return false;
            hz = hz.WithoutDebris();
            EntityManager.SetComponentData(trail, hz);
            m_Looks.Remove(trail);
            Mod.Log.Info($"Hazard [trail] \"{NameOf(trail)}\" avalanche debris cleared");
            return false;
        }

        /// <summary>The trail's debris until frame joins the next expiry check.</summary>
        private void NoteDebrisExpiry(Entity trail, uint now)
        {
            if (!EntityManager.TryGetComponent(trail, out SkiTrailHazard hz) || (hz.m_Flags & AvalancheRules.FlagDebris) == 0 ||
                !AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now))
                return;
            if (m_NextExpiry == 0 || (int)((uint)hz.m_DebrisUntilFrame - (uint)m_NextExpiry) < 0)
                m_NextExpiry = hz.m_DebrisUntilFrame;
        }

        /// <summary>Lifts whose debris close ended open again (bit 1 cleared, the riders' service revision bumped); the others' until
        /// frames join the next expiry check. False (a lift is no trail reason).</summary>
        private bool ExpireLifts(uint now)
        {
            if (m_DebrisLifts.Count == 0)
                return false;
            foreach (Entity b in new List<Entity>(m_DebrisLifts))
            {
                if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || !EntityManager.TryGetComponent(b, out SkiLiftService s) ||
                    !s.DebrisFlag)
                {
                    m_DebrisLifts.Remove(b);
                    continue;
                }
                if (AvalancheRules.FrameAfter(s.m_Spare0, now))
                {
                    if (m_NextExpiry == 0 || (int)((uint)s.m_Spare0 - (uint)m_NextExpiry) < 0)
                        m_NextExpiry = s.m_Spare0;
                    continue;
                }
                EntityManager.SetComponentData(b, s.WithoutDebrisClose());
                m_DebrisLifts.Remove(b);
                m_Riders.NoteLiftService(b, "avalanche debris cleared");
                Mod.Log.Info($"Hazard [event] \"{LiftName(b)}\" open again: avalanche debris cleared");
            }
            return false;
        }

        /// <summary>The switch flipped: the debris-closed lifts' service changed for the readers (HZ-OFF reads them open).</summary>
        private void NoteDebrisLifts(string why)
        {
            foreach (Entity b in m_DebrisLifts)
                if (EntityManager.Exists(b))
                    m_Riders.NoteLiftService(b, why);
        }

        // ------------------------------------------------------------------------------------------------ facts and names

        private string NameOf(Entity trail) =>
            IsMapSlide(trail) ? $"map slide {-1 - trail.Index}" : m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) && row.Name != null ? row.Name : $"trail {trail.Index}";

        /// <summary>The lift's name as the hub's Lifts list shows it (SkiResortStatsSystem's row: the custom name, else the default "Lift N"),
        /// so a log line and the hub name the same lift (not a raw entity id). Before the stats'
        /// first build: the base station's custom name, else the entity.</summary>
        private string LiftName(Entity baseStation)
        {
            SkiResortStatsSystem stats = World.GetExistingSystemManaged<SkiResortStatsSystem>();
            if (stats != null)
            {
                int count = stats.LiftCount;
                for (int i = 0; i < count; i++)
                {
                    LiftStats row = stats.GetLift(i);
                    if (row.Entity == baseStation && !string.IsNullOrEmpty(row.Name))
                        return row.Name;
                }
            }
            return m_Names.TryGetCustomName(baseStation, out string n) && !string.IsNullOrEmpty(n) ? n : $"lift {baseStation.Index}:{baseStation.Version}";
        }

        private string BuildingName(Entity building, Entity prefab)
        {
            if (m_Names.TryGetCustomName(building, out string n) && !string.IsNullOrEmpty(n))
                return n;
            return prefab != Entity.Null ? m_Prefabs.GetPrefabName(prefab) : $"building {building.Index}";
        }

        /// <summary>The trail's debris now: its span in m along the spine and the until frame. False without debris.</summary>
        internal bool TryGetDebris(Entity trail, out float fromM, out float toM, out int untilFrame)
        {
            fromM = toM = 0f;
            untilFrame = 0;
            if (!EntityManager.TryGetComponent(trail, out SkiTrailHazard hz) || (hz.m_Flags & AvalancheRules.FlagDebris) == 0 ||
                !AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, m_Simulation.frameIndex))
                return false;
            fromM = hz.m_DebrisFromCm / 100f;
            toM = hz.m_DebrisToCm / 100f;
            untilFrame = hz.m_DebrisUntilFrame;
            return true;
        }

        /// <summary>The slide counters for the "Hazard [cost]" line.</summary>
        private string SlideCounters() =>
            $"slides: rolls {m_SlideRolls}, waits {m_SlideWaits}, days skipped {m_SlideSkips}, slides {m_Slides}, lifts closed {m_LiftsClosed}, " +
            $"buildings destroyed {m_BuildingsDestroyed}, spared by the cap {m_BuildingsCapped}, waits for lift riders {m_SlideLiftWaits}; path " +
            $"scans {m_Scans} over {m_ScanAll} buildings, {m_ScanRead} read past the bounds prefilter, max {m_ScanMaxMs:F3} ms; {DayCounters()}";
    }
}
