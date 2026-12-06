// Mountain hazards, the slides (1.1 T354b, docs/research/1.1/T354-DESIGN.md section 2.3, owner calls DECISIONS 807: call 1 = B, call 5
// yes). The pure rules are HazardSlideRules.cs; this partial applies them in SkiHazardSystem's hourly pass, main thread, no per-frame work.
//   The roll   per trail at the passes 05:00, 06:00 and 07:00 of a day (HazardSlideRules.Gate): "Mountain hazards" and "Avalanches" on, the
//              city's Natural disasters on (CityConfigurationSystem.naturalDisasters), not covered by patrol, no debris yet, not decided
//              today, H >= 0.40. Then the occupancy (below): occupied waits for the next pass, at 07:00 the day is skipped. Then the dice
//              (saved facts: the trail's top in cm and the day key) against the chance. The day's decision is saved (SkiTrailHazard bit 4 +
//              m_Spare): a reload never rolls twice.
//   THE ORDER (custody first, the owner's call 1 = B): a slide fires only when no ski carrier is on the trail AND no rider of ours is in
//              custody at, or bound to, any building it would destroy (SkiRiderSystem.RidersAt: line, holding spot, lunch seat, a lift's
//              carriers, a skier's lodge). In the same pass, in this order: (1) debris on the runout, the trail closed (reason Debris);
//              (2) every lift whose line chord crosses the corridor, and every lift whose station is destroyed, gets the debris close
//              (SkiLiftService bit 1 + m_Spare0: the Close lift path, boarding stops at once, the empty loop holds); (3) the buildings get
//              vanilla's Damage + Destroy events (DestroyAbandonedSystem's and DebugSystem's path: no EventPrefab, no target buffer, so the
//              InitializeSystem :649 trap does not apply). The window lies before lift hours (08:00) and outside lunch, so the hill is
//              empty; the occupancy check proves it per building. This file calls no custody API (gate HAZARDCUSTODY): it never moves,
//              releases or seats a rider; it waits for them.
//   Clear      debris and the lift close end after 12 game hours with an active patrol building in the ski area at the slide, 36 without
//              (minute resolution through the pass's expiry check). A destroyed building stays vanilla's (the player rebuilds or
//              bulldozes it); every reader of ours treats it as T354a's reader table says.
// Logs: "Hazard [event] Avalanche on ..." (the hub's ledger kind 13 at T354c), "Hazard [event] ... closed: avalanche debris" (kind 14),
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
            public float RadiusM;
            public bool Sign, Owned, Station;
        }

        private EntityArchetype m_DamageEvent, m_DestroyEvent;
        private EntityQuery m_HazardQuery, m_LiftServiceQuery, m_BuildingQuery;
        private SkiRiderSystem m_Riders;
        private SkiCarrierSystem m_Carriers;
        private LiftCensusSystem m_Census;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private Game.UI.NameSystem m_Names;

        private readonly HashSet<Entity> m_DebrisLifts = new HashSet<Entity>();   // base stations under a debris close (seeded at load)
        private readonly Dictionary<Entity, int> m_DisastersOffDay = new Dictionary<Entity, int>();   // ski area -> day key logged
        private readonly Dictionary<Entity, int> m_WaitDay = new Dictionary<Entity, int>();           // trail -> day key logged
        private readonly List<PathBuilding> m_PathBuildings = new List<PathBuilding>(256);
        private uint m_PathScanFrame;
        private bool m_PathScanned;
        private readonly List<Entity> m_ChordBases = new List<Entity>(64), m_ChordTops = new List<Entity>(64);
        private readonly List<float4> m_Chords = new List<float4>(64);
        private int m_SlideRolls, m_SlideWaits, m_SlideSkips, m_Slides, m_BuildingsDestroyed, m_LiftsClosed;

        private void CreateSlides()
        {
            m_DamageEvent = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Damage>());
            m_DestroyEvent = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Destroy>());
            m_HazardQuery = GetEntityQuery(ComponentType.ReadOnly<SkiTrailHazard>(), ComponentType.Exclude<Deleted>());
            m_LiftServiceQuery = GetEntityQuery(ComponentType.ReadOnly<SkiLiftService>(), ComponentType.Exclude<Deleted>());
            m_BuildingQuery = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.Exclude<Destroyed>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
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
            m_PathScanned = false;
            m_SlideRolls = m_SlideWaits = m_SlideSkips = m_Slides = m_BuildingsDestroyed = m_LiftsClosed = 0;
        }

        // ------------------------------------------------------------------------------------------------ load (fix-check N4)

        /// <summary>The reasons of the saved hazard states, before the first pass (which waits for the patrol lists): a saved control,
        /// danger or debris closure reads closed from the load, and the first pass logs no "closed (was None)". The debris-closed lifts are
        /// listed for their expiry. One summary line.</summary>
        private void SeedReasons(uint now)
        {
            m_Seeded = true;
            int control = 0, danger = 0, debris = 0;
            using (NativeArray<Entity> trails = m_HazardQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity t in trails)
                {
                    HazardReason r = AvalancheRules.ReasonOf(EntityManager.GetComponentData<SkiTrailHazard>(t).State, now);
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
            if (m.Runout == null || m.Runout.Length == 0)
            {
                EntityManager.SetComponentData(trail, hz.WithSlideDecision(dayKey));   // no start zone or no runout: no slide path
                return changed;
            }

            // Occupancy: the slide waits for every skier and rider (the order: custody first)
            var hits = new List<PathBuilding>();
            var lifts = new List<Entity>();
            bool occupied = Occupancy(trail, m, hits, lifts, out string why);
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
            double chance = HazardSlideRules.Chance(m.H, frequency), dice = HazardSlideRules.Dice(m.TopXCm, m.TopZCm, dayKey);
            if (!(dice < chance))
            {
                Mod.Log.Info($"Hazard [slide] \"{NameOf(trail)}\" rolled, no slide (dice {dice:F3}, chance {chance:F3} at danger {m.H:F2}, " +
                             $"frequency {frequency} %)");
                return changed;
            }
            return Slide(trail, m, hz, now, hits, lifts, chance, dice) | changed;
        }

        /// <summary>Who keeps the slide from firing now: skiers on the trail, riders at a building in the path. Fills the buildings it
        /// would destroy and the lifts it would close (chords across the corridor, lifts of a destroyed station). True = occupied.</summary>
        private bool Occupancy(Entity trail, in TrailMemo m, List<PathBuilding> destroy, List<Entity> lifts, out string why)
        {
            why = null;
            int skiers = m_Carriers.CarriersOn(trail);
            if (skiers > 0)
                why = $"{skiers} skier(s) on the trail";
            ScanPath();
            foreach (PathBuilding b in m_PathBuildings)
            {
                if (!HazardSlideRules.CircleInCorridor(m.Runout, m.HalfWidthM, b.Xz, b.RadiusM))
                    continue;
                int riders = m_Riders.RidersAt(b.Entity);
                SlideBuildingFate fate = HazardSlideRules.FateOf(b.Sign, b.Owned, b.Station, riders);
                if (fate == SlideBuildingFate.Occupied)
                    why = (why == null ? "" : why + "; ") + $"{riders} rider(s) at \"{BuildingName(b.Entity, b.Prefab)}\"";
                else if (fate == SlideBuildingFate.Destroy)
                    destroy.Add(b);
            }
            m_Census.CopyLiftChords(m_ChordBases, m_ChordTops, m_Chords);
            for (int i = 0; i < m_Chords.Count; i++)
            {
                Entity b = m_ChordBases[i];
                float4 c = m_Chords[i];
                bool stationHit = false;
                foreach (PathBuilding d in destroy)
                    stationHit |= d.Entity == b || d.Entity == m_ChordTops[i];
                if ((stationHit || HazardSlideRules.ChordInCorridor(m.Runout, m.HalfWidthM, c.xy, c.zw)) && !lifts.Contains(b))
                    lifts.Add(b);
            }
            return why != null;
        }

        /// <summary>Every standing building with its plan circle, once per pass (a slide is rare: the scan runs only when a trail reaches
        /// the dice). The Welcome Sign, sub-buildings (Owner, not a station) are marked for FateOf.</summary>
        private void ScanPath()
        {
            uint now = m_Simulation.frameIndex;
            if (m_PathScanned && m_PathScanFrame == now)
                return;
            m_PathScanned = true;
            m_PathScanFrame = now;
            m_PathBuildings.Clear();
            using (NativeArray<Entity> es = m_BuildingQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> ts = m_BuildingQuery.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
            using (NativeArray<PrefabRef> ps = m_BuildingQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    Entity prefab = ps[i].m_Prefab;
                    float radius = EntityManager.TryGetComponent(prefab, out ObjectGeometryData geo) && math.all(math.isfinite(geo.m_Size))
                        ? 0.5f * math.length(geo.m_Size.xz) : 10f;
                    m_PathBuildings.Add(new PathBuilding
                    {
                        Entity = es[i], Prefab = prefab, Xz = ts[i].m_Position.xz, RadiusM = radius,
                        Sign = m_PrefabCatalog.IsSign(prefab), Owned = EntityManager.HasComponent<Owner>(es[i]),
                        Station = m_PrefabCatalog.IsStation(prefab),
                    });
                }
            }
        }

        /// <summary>The slide itself, in the order of the file header: debris and the trail closed, the lifts' debris close, the buildings.</summary>
        private bool Slide(Entity trail, in TrailMemo m, SkiTrailHazard hz, uint now, List<PathBuilding> destroy, List<Entity> lifts, double chance,
                           double dice)
        {
            bool patrol = m.Gate != Entity.Null && m_GatePatrols.TryGetValue(m.Gate, out List<PatrolCoverageRules.Patrol> pl) && pl.Count > 0;
            double hours = HazardSlideRules.ClearHours(patrol);
            int until = AvalancheRules.FrameIn(now, hours);
            // (1) debris on the runout: the trail closes (entry-only, as every hazard closure)
            EntityManager.SetComponentData(trail, hz.WithDebris(m.DebrisFromCm, m.DebrisToCm, until));
            m_Slides++;
            Mod.Log.Info($"Hazard [event] Avalanche on \"{NameOf(trail)}\" (ledger kind 13): debris {m.DebrisFromCm / 100.0:F0}-{m.DebrisToCm / 100.0:F0} m " +
                         $"along the trail, cleared in {hours:F0} h ({(patrol ? "a patrol building in the area" : "no patrol building in the area")}); " +
                         $"danger {m.H:F2}, dice {dice:F3} < chance {chance:F3}; {lifts.Count} lift(s) and {destroy.Count} building(s) in its path");
            bool changed = SetReason(trail, HazardReason.Debris, m.H, m.Covered);
            if (m_NextExpiry == 0 || (int)((uint)until - (uint)m_NextExpiry) < 0)
                m_NextExpiry = until;
            // (2) the lifts: the Close lift path (boarding stops now, the empty loop holds)
            foreach (Entity b in lifts)
                CloseLiftForDebris(b, until, hours, trail);
            // (3) the buildings: vanilla Destruction (nobody of ours is at them: Occupancy proved it in this pass)
            foreach (PathBuilding b in destroy)
                DestroyBuilding(b, trail);
            return changed;
        }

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
        }

        /// <summary>Vanilla's destroy path for one building: a Damage event (full structural damage) and a Destroy event, as
        /// DestroyAbandonedSystem and the developer menu's "Destroy Selected Building" make them (Event entities: vanilla's DamageSystem and
        /// DestroySystem apply them in Modification2 and PrepareCleanUpSystem removes them).</summary>
        private void DestroyBuilding(in PathBuilding b, Entity trail)
        {
            if (!EntityManager.Exists(b.Entity) || EntityManager.HasComponent<Deleted>(b.Entity) || EntityManager.HasComponent<Destroyed>(b.Entity))
                return;
            EntityManager.SetComponentData(CreateOne(m_DamageEvent), new Game.Objects.Damage(b.Entity, new float3(1f, 0f, 0f)));
            EntityManager.SetComponentData(CreateOne(m_DestroyEvent), new Game.Objects.Destroy(b.Entity, Entity.Null));
            m_BuildingsDestroyed++;
            Mod.Log.Info($"Hazard [damage] \"{BuildingName(b.Entity, b.Prefab)}\" ({b.Entity.Index}:{b.Entity.Version}, {(b.Station ? "lift station" : "building")}) " +
                         $"destroyed by the avalanche on \"{NameOf(trail)}\" (vanilla Damage + Destroy; no rider of ours was at it)");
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

        /// <summary>The trail's runout as a plan polyline (HazardSlideRules.RunoutSamples up to RunoutEnd, the end point last) and the
        /// debris span in cm. Null without a start zone (a 1.0.x area, a flat trail).</summary>
        private float2[] RunoutOf(TrailShape shape, in TrailProfile p, out int fromCm, out int toCm)
        {
            fromCm = toCm = 0;
            if (shape == null || shape.Count < 2 || !(p.SteepToM > p.SteepFromM) || !(p.LengthM > 0f))
                return null;
            float[] arc = TrailRules.Arc(shape.Pos);
            float[] s = HazardSlideRules.RunoutSamples(p.SteepToM, p.LengthM);
            if (s.Length == 0)
            {
                HazardSlideRules.SpanCm(p.SteepFromM, p.LengthM, p.LengthM, out fromCm, out toCm);
                return new[] { TrailRules.PointAt(shape.Pos, arc, p.LengthM) };
            }
            var pts = new float2[s.Length];
            for (int i = 0; i < s.Length; i++)
                pts[i] = TrailRules.PointAt(shape.Pos, arc, s[i]);
            float end = HazardSlideRules.RunoutEnd(p.SteepToM, p.LengthM, m_Trails.HeightsAt(pts));
            var line = new List<float2>(s.Length + 1);
            for (int i = 0; i < s.Length && s[i] < end; i++)
                line.Add(pts[i]);
            line.Add(TrailRules.PointAt(shape.Pos, arc, end));
            HazardSlideRules.SpanCm(p.SteepToM, end, p.LengthM, out fromCm, out toCm);
            return line.ToArray();
        }

        private string NameOf(Entity trail) =>
            m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) && row.Name != null ? row.Name : $"trail {trail.Index}";

        private string LiftName(Entity baseStation) =>
            m_Names.TryGetCustomName(baseStation, out string n) && !string.IsNullOrEmpty(n) ? n : $"lift {baseStation.Index}:{baseStation.Version}";

        private string BuildingName(Entity building, Entity prefab)
        {
            if (m_Names.TryGetCustomName(building, out string n) && !string.IsNullOrEmpty(n))
                return n;
            return prefab != Entity.Null ? m_Prefabs.GetPrefabName(prefab) : $"building {building.Index}";
        }

        /// <summary>1.1 T354b (hub, T354c): the trail's debris now: its span in m along the spine and the until frame. False without debris.</summary>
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
            $"buildings destroyed {m_BuildingsDestroyed}";
    }
}
