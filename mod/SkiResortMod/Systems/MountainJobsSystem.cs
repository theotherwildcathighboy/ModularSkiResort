// The roadless mountain buildings' jobs (SkiCatalog SignJobs) and the lifts' (LiftTypeDef.Jobs) live on their linked Welcome Sign.
// Pure arithmetic: MountainJobsRules.cs (tests/BuildingBatch). Why the sign: the four are top-level buildings that demand nothing, and a
// Workplace on a top-level building sets RequireRoad (BuildingInitializeSystem.cs:229-283). The sign has the road. This system gives a sign
// with a target > 0 a WorkProvider + Employee buffer and sets m_MaxWorkers to its target (what vanilla's ServiceUpgrade combine did for the
// owner). WorkProviderSystem's tick needs WorkplaceData on the sign PREFAB (:133, else it liquidates the staff). SkiResortGate.Prefab keeps
// its Workplace block with m_Workplaces 0, hence the WorkProvider add here (Workplace.cs:36-43).
// The carrier rule (MountainJobsRules header): while the area has an active road lodge, the nearest one to the sign carries these jobs and
// the own jobs of an off-road lodge on a cat track chain (SkiResortAttractivenessSystem.CarrierOf). The sign's target is then 0.
// This system writes the SIGN only. A carrier lodge's sum is read by OffSeasonStaffSystem (CarriedBy), the one writer for lodges.
// Sync: every PollFrames simulation frames, Game mode only. No component is ever removed. Phase GameSimulation (not load-bearing).
// Engine notes: EngineNotes/MountainJobsSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class MountainJobsSystem : GameSystemBase
    {
        internal const int PollFrames = 64;
        /// <summary>The update interval: the write job of a poll is complete by the next update (SystemBase completes the last Dependency
        /// first), UpdateFrames sim frames later, long after the jobs it waited for.</summary>
        internal const int UpdateFrames = 16;
        /// <summary>The first sums of a load wait for the lift snapshot (SkiLiftChargeSystem.TramLodgesKnown), at most this many polls (4,096
        /// frames, like OffSeasonRules.TramHoldMaxPolls). Without the wait a load would lay the lift staff off and hire it again.</summary>
        internal const int LiftWaitMaxPolls = 64;

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private OffSeasonStaffSystem m_OffSeason;  // the hut's and the summit lodge's sign jobs halve off-season
        private SkiLiftChargeSystem m_LiftCharge;  // the complete lifts per area (their staff)
        private SkiRunOwnershipSystem m_Ownership; // the sign cache (the load scan's signs)
        private EntityQuery m_SignProviderQuery;
        private EntityQuery m_EfficiencyParamQuery;

        private bool m_Armed, m_Disabled, m_LoadScanDone, m_TargetsReady;
        private ErrorLatch m_Error;
        private int m_Frame, m_Writes, m_Polls, m_LiftWaitPolls;

        private readonly List<Entity> m_Buildings = new List<Entity>(16);
        private readonly List<Entity> m_Signs = new List<Entity>(16);
        private readonly List<EntityRef> m_SignRefs = new List<EntityRef>(16);
        private readonly List<int> m_Jobs = new List<int>(16);
        private readonly List<bool> m_Live = new List<bool>(16);
        private readonly Dictionary<EntityRef, int> m_Targets = new Dictionary<EntityRef, int>();
        private readonly HashSet<Entity> m_Carriers = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>(4);
        // Per building: the lodge that carries its jobs (EntityRef.Null = its sign) and those jobs. The jobs are summed per carrier lodge.
        private readonly List<EntityRef> m_CarrierRefs = new List<EntityRef>(16);
        private readonly List<int> m_CarrierJobs = new List<int>(16);
        private readonly Dictionary<EntityRef, int> m_LodgeTargets = new Dictionary<EntityRef, int>();
        // The lifts, one entry per base station (a base has lifts of one type). Their rows follow the buildings' rows in the lists above.
        private struct LiftStaff
        {
            public EntityRef Sign;
            public int Type, Now, ClosedNow, Held, PlayerClosed, LowerFrames;   // Now, ClosedNow: this read; Held, PlayerClosed: with a lift under repair
            public bool TramIntake, Sights;
        }

        private readonly List<SkiLiftChargeSystem.LiftStaffRow> m_LiftRows = new List<SkiLiftChargeSystem.LiftStaffRow>(16);
        private readonly Dictionary<Entity, LiftStaff> m_Lifts = new Dictionary<Entity, LiftStaff>();
        private readonly List<Entity> m_LiftKeys = new List<Entity>(16);
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<WorkProvider> m_ProviderRO, m_ProviderRW;
        private readonly List<StaffBurst.Write> m_StaffWrites = new List<StaffBurst.Write>(4);

        /// <summary>The jobs <paramref name="lodge"/> carries for its area (0 when it carries none). OffSeasonStaffSystem adds them to its own.</summary>
        internal int CarriedBy(Entity lodge)
        {
            return m_LodgeTargets.TryGetValue(LiftCensusSystem.Ref(lodge), out int jobs) ? jobs : 0;
        }

        /// <summary>CarriedBy has read this load's links at least once (or this system stopped on a throw and keeps its last sums). Before
        /// that, OffSeasonStaffSystem writes no lodge, so a load does not lay off a carrier's staff.</summary>
        internal bool TargetsReady => m_TargetsReady || m_Disabled;

        /// <summary>The sign carries jobs (MountainJobsRules.SignCarriesJobs): its target once TargetsReady, before that the workplaces the
        /// save holds. Read by the stats system for the SignNoRoad row.</summary>
        internal bool SignCarriesJobs(Entity sign)
        {
            m_Targets.TryGetValue(LiftCensusSystem.Ref(sign), out int target);
            m_ProviderRO.Update(this);
            bool has = m_ProviderRO.TryGetComponent(sign, out WorkProvider wp);   // m_MaxWorkers: written by this mod only (EngineNotes/MountainJobsSystem.md, "Waits")
            return MountainJobsRules.SignCarriesJobs(TargetsReady, target, has, has ? wp.m_MaxWorkers : 0);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SignProviderQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<WorkProvider>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // The vanilla singleton query (CityServiceWorkplaceInitializeSystem.__AssignQueries: IncludeSystems).
            m_EfficiencyParamQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<BuildingEfficiencyParameterData>() },
                Options = EntityQueryOptions.IncludeSystems,
            });
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_ProviderRO = GetComponentLookup<WorkProvider>(isReadOnly: true);
            m_ProviderRW = GetComponentLookup<WorkProvider>(isReadOnly: false);
            Mod.Log.Info($"{nameof(MountainJobsSystem)} created (the jobs of the roadless mountain buildings and the lifts on their area's carrier: a road lodge, else the Welcome Sign)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_LoadScanDone = m_TargetsReady = false;
            m_Frame = m_Writes = m_Polls = m_LiftWaitPolls = 0;
            m_Carriers.Clear();
            m_Lifts.Clear();
            m_LodgeTargets.Clear();
            if (m_Armed)
                SkiLog.Armed("MountainJobs", $"MountainJobs: armed — {CatalogJobs()} job(s), and an off-road lodge's own jobs on a cat " +
                             "track chain, ride on the nearest active road lodge to the linked Welcome Sign, else on the sign's WorkProvider " +
                             $"(poll every {PollFrames} frames; a sign changes only when its sum does; lodges are written by OffSeason)");
        }

        /// <summary>The carried jobs per catalog row, for the armed line.</summary>
        private static string CatalogJobs()
        {
            var names = new List<string>(8);
            var jobs = new List<int>(8);
            foreach (LodgeDef l in SkiCatalog.Lodges)
            {
                if (l.SignJobs <= 0)
                    continue;
                names.Add(l.Id);
                jobs.Add(l.SignJobs);
            }
            foreach (PatrolDef p in SkiCatalog.Patrols)
            {
                names.Add(p.BuildItemId);
                jobs.Add(p.SignJobs);
            }
            foreach (LiftTypeDef t in SkiCatalog.Lifts)
            {
                names.Add("lift " + t.Id);
                jobs.Add(t.Jobs);
            }
            return MountainJobsRules.Breakdown(names, jobs);
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => UpdateFrames;

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(MountainJobsSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Frame += UpdateFrames;
            if (m_Frame % PollFrames != 0)
                return;
            try
            {
                Sync();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(MountainJobsSystem), " - mountain jobs frozen at their last value until the next game load. Please " +
                                                         "report this stack", e);
            }
        }

        private void Sync()
        {
            if (!m_PrefabCatalog.IsResolved || !m_Attractiveness.HasSnapshot)
                return;   // no recompute yet this load: no links, no carrier
            if (!m_TargetsReady && !m_LiftCharge.TramLodgesKnown && ++m_LiftWaitPolls <= LiftWaitMaxPolls)
                return;   // the lifts of this load are not known yet: the saved workplaces stay
            m_Polls++;
            m_PrefabRO.Update(this);
            m_BuildingRO.Update(this);
            m_ProviderRO.Update(this);
            if (!m_LoadScanDone)
            {
                m_LoadScanDone = true;
                LoadScan();
            }

            CollectTargets();
            foreach (KeyValuePair<EntityRef, int> kv in m_Targets)
                m_Carriers.Add(LiftCensusSystem.Ent(kv.Key));

            m_Gone.Clear();
            m_StaffWrites.Clear();
            foreach (Entity sign in m_Carriers)
            {
                if (!EntityManager.LiveObject(sign) || EntityManager.HasComponent<Temp>(sign))
                {
                    m_Gone.Add(sign);
                    continue;
                }
                if (m_OffSeason.AwaitsFirstObservation(sign))
                    continue;   // its area's off-season state after this load is not known yet: keep the saved staff
                m_Targets.TryGetValue(LiftCensusSystem.Ref(sign), out int target);
                bool has = m_ProviderRO.TryGetComponent(sign, out WorkProvider wp);   // m_MaxWorkers: written by this mod only (EngineNotes/MountainJobsSystem.md, "Waits")
                int current = has ? wp.m_MaxWorkers : 0;
                if (!MountainJobsRules.NeedsWrite(has, current, target))
                    continue;
                bool grace = MountainJobsRules.StartsGrace(has, current, target);
                short graceValue = StaffWriter.GracePeriod(m_EfficiencyParamQuery);
                if (!has)
                {
                    StaffWriter.AddProvider(EntityManager, sign, target, graceValue);
                }
                else
                {
                    m_StaffWrites.Add(new StaffBurst.Write
                    {
                        Building = sign, Target = target, Cooldown = (short)(-graceValue), SetCooldown = (byte)(grace ? 1 : 0),
                    });
                }
                m_Writes++;
                Mod.Log.Info($"MountainJobs [sign] Welcome Sign {SkiLog.Ent(sign)} workplaces {current} -> {target} ({BreakdownOf(sign)}" +
                             (has ? string.Empty : "; WorkProvider + Employee added, as ServiceUpgradeSystem does for an upgrade") +
                             (grace ? $"; vanilla grace {graceValue}" : string.Empty) +
                             (target == 0 ? "; staff over the target are laid off by the game's tick" : "; staff ride up") + ")");
            }
            for (int i = 0; i < m_Gone.Count; i++)
                m_Carriers.Remove(m_Gone[i]);
            if (m_StaffWrites.Count > 0)
            {
                m_ProviderRW.Update(this);
                Dependency = StaffRows.ScheduleWrites(m_StaffWrites, GameLayoutGuardSystem.BurstOk(nameof(StaffBurst)), EntityManager,
                    m_ProviderRW, Dependency);
            }
        }

        /// <summary>Once per load: every sign that carries a WorkProvider from the save joins the carriers (a target of 0 then lays its staff
        /// off). The signs come from the ownership system's sign cache (O(signs); the cache's own load walk is shared with the bind
        /// sweeps). Fallback while the ownership's prefab sets are not ready: every building with a WorkProvider, as before.</summary>
        private void LoadScan()
        {
            if (m_Ownership.PrefabSetsReady)
            {
                m_Ownership.CopyGates(m_ScanSigns, m_ScanSignPos);
                for (int i = 0; i < m_ScanSigns.Count; i++)
                {
                    Entity sign = m_ScanSigns[i];
                    if (EntityManager.Exists(sign) && m_ProviderRO.HasComponent(sign) && m_PrefabRO.TryGetComponent(sign, out PrefabRef pr) &&
                        m_PrefabCatalog.IsSign(pr.m_Prefab))
                        m_Carriers.Add(sign);
                }
                m_ScanSigns.Clear();
                m_ScanSignPos.Clear();
                return;
            }
            // the entity list waits for no job (no change filter, no enableable type); the prefab through the read-only lookup
            using (NativeArray<Entity> entities = m_SignProviderQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (m_PrefabRO.TryGetComponent(entities[i], out PrefabRef pr) && m_PrefabCatalog.IsSign(pr.m_Prefab))
                        m_Carriers.Add(entities[i]);
                }
            }
        }

        private readonly List<Entity> m_ScanSigns = new List<Entity>(8);   // LoadScan scratch (the sign cache's copy)
        private readonly List<Unity.Mathematics.float2> m_ScanSignPos = new List<Unity.Mathematics.float2>(8);

        /// <summary>The published top-level links become per-sign targets and per-carrier-lodge sums (MountainJobsRules.SumBySign). A
        /// building whose area has a carrier lodge adds 0 to its sign, so the sign's target drops and the game's tick lays its
        /// staff off.</summary>
        private void CollectTargets()
        {
            m_Attractiveness.CopyTopLevelLinks(m_Buildings, m_Signs);
            m_SignRefs.Clear();
            m_Jobs.Clear();
            m_Live.Clear();
            m_CarrierRefs.Clear();
            m_CarrierJobs.Clear();
            for (int i = 0; i < m_Buildings.Count; i++)
            {
                Entity b = m_Buildings[i];
                Entity sign = m_Signs[i];
                bool exists = EntityManager.Exists(b) && !EntityManager.HasComponent<Deleted>(b) && !EntityManager.HasComponent<Temp>(b);
                // a destroyed lodge or patrol building carries no jobs on the sign
                bool live = DestroyedRules.Stands(exists, exists && EntityManager.HasComponent<Destroyed>(b));
                Entity carrier = sign == Entity.Null ? Entity.Null : m_Attractiveness.CarrierOf(sign);
                bool onLodge = carrier != Entity.Null && carrier != sign;
                int jobs = live ? SeasonalSignJobsOf(b, sign, out _) : 0;
                m_SignRefs.Add(sign == Entity.Null ? EntityRef.Null : LiftCensusSystem.Ref(sign));
                m_Jobs.Add(onLodge ? 0 : jobs);
                m_Live.Add(live);
                m_CarrierRefs.Add(onLodge ? LiftCensusSystem.Ref(carrier) : EntityRef.Null);
                m_CarrierJobs.Add(onLodge ? jobs : 0);
            }
            CollectLifts();
            MountainJobsRules.SumBySign(m_SignRefs, m_Jobs, m_Live, m_Targets);
            MountainJobsRules.SumBySign(m_CarrierRefs, m_CarrierJobs, m_Live, m_LodgeTargets);
            m_TargetsReady = true;
        }

        /// <summary>One row per base station with staffed lifts, after the buildings' rows. A lift that is not linked has no employer. A base
        /// station whose lift is being redrawn keeps its jobs for a game hour, a deleted one drops them at once.</summary>
        private void CollectLifts()
        {
            m_LiftCharge.CopyLiftStaff(m_LiftRows);
            m_LiftKeys.Clear();
            foreach (Entity key in m_Lifts.Keys)
                m_LiftKeys.Add(key);
            for (int i = 0; i < m_LiftKeys.Count; i++)
            {
                LiftStaff s = m_Lifts[m_LiftKeys[i]];
                s.Now = s.ClosedNow = 0;
                m_Lifts[m_LiftKeys[i]] = s;
            }
            for (int i = 0; i < m_LiftRows.Count; i++)
            {
                SkiLiftChargeSystem.LiftStaffRow r = m_LiftRows[i];
                if (!m_Lifts.TryGetValue(r.Base, out LiftStaff s))
                    m_LiftKeys.Add(r.Base);
                int jobs = SkiCatalog.Lifts[r.Type].Jobs;
                s.Sign = r.Sign == Entity.Null ? EntityRef.Null : LiftCensusSystem.Ref(r.Sign);
                s.Type = r.Type;
                s.Now += jobs;
                s.ClosedNow += r.PlayerClosed ? jobs : 0;
                s.TramIntake = r.TramIntake;
                s.Sights = r.Sights;
                m_Lifts[r.Base] = s;
            }
            for (int i = 0; i < m_LiftKeys.Count; i++)
            {
                Entity station = m_LiftKeys[i];
                LiftStaff s = m_Lifts[station];
                if (!EntityManager.Exists(station) || EntityManager.HasComponent<Deleted>(station))
                {
                    m_Lifts.Remove(station);
                    continue;
                }
                s.Held = MountainJobsRules.HeldLiftJobs(s.Held, s.Now, ref s.LowerFrames, PollFrames, (int)LodgeSupplyRule.HoldFrames);
                s.PlayerClosed = MountainJobsRules.HeldClosedJobs(s.PlayerClosed, s.ClosedNow, s.Held, s.Now);
                if (s.Held <= 0)
                {
                    m_Lifts.Remove(station);
                    continue;
                }
                m_Lifts[station] = s;
                Entity sign = s.Sign.IsNull ? Entity.Null : LiftCensusSystem.Ent(s.Sign);
                Entity carrier = sign == Entity.Null ? Entity.Null : m_Attractiveness.CarrierOf(sign);
                bool onLodge = carrier != Entity.Null && carrier != sign;
                bool staffed = MountainJobsRules.LiftStaffed(m_OffSeason.IsOffSeason(sign), s.Sights || SkiCatalog.Lifts[s.Type].Mover == MoverKind.Shuttle, s.TramIntake);
                int jobs = MountainJobsRules.LiftJobsFor(s.Held, s.PlayerClosed, staffed);
                m_SignRefs.Add(s.Sign);
                m_Jobs.Add(onLodge ? 0 : jobs);
                m_Live.Add(true);
                m_CarrierRefs.Add(onLodge ? LiftCensusSystem.Ref(carrier) : EntityRef.Null);
                m_CarrierJobs.Add(onLodge ? jobs : 0);
            }
        }

        /// <summary>The jobs a top-level building gives to its area's carrier: the catalog's SignJobs (0 for every row with its own
        /// Workplace), or an off-road lodge's own workplaces while its cat track chain holds (LodgeSupplyRule.JobsLeave). The prefab's
        /// WorkplaceData is the truth, the catalog's Jobs the fallback.</summary>
        private int SignJobsOf(Entity building, out string name)
        {
            name = null;
            if (!m_PrefabRO.TryGetComponent(building, out PrefabRef pr))
                return 0;
            if (m_PrefabCatalog.LodgeDefs.TryGetValue(pr.m_Prefab, out LodgeDef lodge))
            {
                name = lodge.Id;
                if (!m_Attractiveness.IsOffRoadSupplied(building))
                    return lodge.SignJobs;
                name += " (off-road)";
                return EntityManager.TryGetComponent(pr.m_Prefab, out WorkplaceData wd) ? wd.m_MaxWorkers : lodge.Jobs;
            }
            if (m_PrefabCatalog.PatrolDefs.TryGetValue(pr.m_Prefab, out PatrolDef patrol))
            {
                name = patrol.BuildItemId == "patrolHQ" ? "patrol HQ" : "patrol hut";
                return patrol.SignJobs;
            }
            // A merged building counted in its area (or switched off: SignJobsFor gives 0): its tier's jobs less its own workplaces ride
            // on the carrier (MergeRules.CarriedJobs). Its own WorkProvider is never touched.
            if (m_Attractiveness.TryGetMergedView(building, out SkiResortAttractivenessSystem.MergedView merged) && MergeRules.InArea(merged.State) &&
                merged.Tier >= 0 && merged.Tier < SkiCatalog.Lodges.Count)
            {
                LodgeDef tier = SkiCatalog.Lodges[merged.Tier];
                name = "merged " + tier.Id;
                return MergeRules.CarriedJobs(tier, EntityManager.TryGetComponent(pr.m_Prefab, out WorkplaceData own) ? own.m_MaxWorkers : 0);
            }
            return 0;
        }

        /// <summary>SignJobsOf through MountainJobsRules.SignJobsFor: 0 for an Inactive building, halved for a LODGE row while its sign's
        /// area is off-season or waits for snow, and the setting is on (OffSeasonStaffSystem.IsHalf). The rows of an open patrol stay full.</summary>
        private int SeasonalSignJobsOf(Entity building, Entity sign, out string name)
        {
            int full = SignJobsOf(building, out name);
            if (full <= 0)
                return 0;
            bool inactive = m_BuildingRO.TryGetComponent(building, out Building bld) && BuildingUtils.CheckOption(bld, BuildingOption.Inactive);
            bool lodge = m_PrefabRO.TryGetComponent(building, out PrefabRef pr) && m_PrefabCatalog.LodgeDefs.ContainsKey(pr.m_Prefab) ||
                         EntityManager.HasComponent<SkiMergedLodge>(building);   // a merged lodge halves off-season like ours
            bool half = lodge && m_OffSeason.IsHalf(sign);
            int jobs = MountainJobsRules.SignJobsFor(full, inactive, lodge, half);
            if (inactive)
                name += " (Inactive: 0)";
            else if (jobs != full)
                name += " (off-season half)";
            return jobs;
        }

        /// <summary>"summit 6 + patrol hut 2 + lifts 3" for the live buildings whose jobs <paramref name="holder"/> carries, a sign or a carrier
        /// lodge (log and DUMP).</summary>
        private string BreakdownOf(Entity holder)
        {
            var names = new List<string>(4);
            var jobs = new List<int>(4);
            EntityRef id = LiftCensusSystem.Ref(holder);
            for (int i = 0; i < m_Buildings.Count && i < m_CarrierRefs.Count; i++)
            {
                EntityRef carriedBy = m_CarrierRefs[i].IsNull ? m_SignRefs[i] : m_CarrierRefs[i];
                if (carriedBy != id || !m_Live[i])
                    continue;
                int j = SeasonalSignJobsOf(m_Buildings[i], m_Signs[i], out string name);
                if (j <= 0)
                    continue;
                names.Add(name + " " + SkiLog.Ent(m_Buildings[i]));
                jobs.Add(j);
            }
            int lifts = 0;
            for (int i = m_Buildings.Count; i < m_CarrierRefs.Count; i++)
            {
                if ((m_CarrierRefs[i].IsNull ? m_SignRefs[i] : m_CarrierRefs[i]) == id)
                    lifts += m_Jobs[i] + m_CarrierJobs[i];
            }
            if (lifts > 0)
            {
                names.Add("lifts");
                jobs.Add(lifts);
            }
            return MountainJobsRules.Breakdown(names, jobs);
        }

        /// <summary>DUMP: per carrier sign its WorkProvider and staff vs the target and the breakdown.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  mountain jobs: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
              .Append(", polls ").Append(m_Polls).Append(", writes ").Append(m_Writes).Append(';');
            m_PrefabRO.Update(this);   // BreakdownOf reads through the lookups
            m_BuildingRO.Update(this);
            if (m_Carriers.Count == 0)
                sb.Append(" no sign carries mountain jobs");
            foreach (Entity sign in m_Carriers)
            {
                if (!EntityManager.Exists(sign))
                    continue;
                m_Targets.TryGetValue(LiftCensusSystem.Ref(sign), out int target);
                bool has = EntityManager.TryGetComponent(sign, out WorkProvider wp);
                int staff = EntityManager.HasBuffer<Employee>(sign) ? EntityManager.GetBuffer<Employee>(sign, isReadOnly: true).Length : 0;
                sb.Append(" sign ").Append(SkiLog.Ent(sign)).Append(": max workers ").Append(has ? wp.m_MaxWorkers.ToString(CultureInfo.InvariantCulture) : "none")
                  .Append(", target ").Append(target).Append(", staff ").Append(staff)
                  .Append(", efficiency cooldown ").Append(has ? wp.m_EfficiencyCooldown : 0)
                  .Append(" (").Append(BreakdownOf(sign)).Append(");");
            }
            foreach (KeyValuePair<EntityRef, int> kv in m_LodgeTargets)
            {
                Entity lodge = LiftCensusSystem.Ent(kv.Key);
                if (!EntityManager.Exists(lodge))
                    continue;
                bool has = EntityManager.TryGetComponent(lodge, out WorkProvider wp);
                sb.Append(" carrier lodge ").Append(SkiLog.Ent(lodge)).Append(": carries ").Append(kv.Value).Append(" (").Append(BreakdownOf(lodge))
                  .Append("), max workers ").Append(has ? wp.m_MaxWorkers.ToString(CultureInfo.InvariantCulture) : "none").Append(';');
            }
            sb.Append('\n');
        }

    }
}
