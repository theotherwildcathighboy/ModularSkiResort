// SkiResortHubUISystem, the buildings binding.
//   `buildings` (bindings.ts BuildingRow): one row per building of every ski area and of none (Not linked): our own lodges, the ski school,
//            patrol huts and HQs and bus depots (the attraction model's top-level links, SkiResortAttractivenessSystem.CopyTopLevelLinks), and
//            the merged city buildings (the merged rows `mergedLodges` writes: RefreshMergedRows), and the grooming sheds and pump houses
//            (AddOperationsRows, .Operations.cs). Kind, item, number, name, one state word and,
//            for a merged one, its tier, merge state and fee. Rules, order and the writer: BuildingRowRules (pure, BindingBatch tests it).
//            The Buildings view joins the lodge rows with `lodgeSeats` and `lodgeParking` by entity for its folds (no fact twice on the wire).
//            The view tiles read it too (the Buildings tile: open of all), so it is built while the hub is open. Panel binding, no Demand.
//            Rows rebuild when the attraction snapshot, the lodge numbers or the merged rows moved, else at most once per SkiDayRefreshFrames
//            (a switch toggled in the info panel, the off-season close), and push only when the content changed. A rename pushes at once
//            (the per-frame name poll, as the seat rows). Reads per rebuild, main thread: PrefabRef, Building (its option mask), Destroyed,
//            and the Policy buffer of a switched-off building (IsClosedByResort). Nothing saved.
// One shape per TypeBegin: every row writes every field ("one-shape crash", PIPELINE).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private readonly ArrayPush m_BuildingsPush = new ArrayPush("buildings");
        private RawValueBinding m_Buildings;
        private OffSeasonStaffSystem m_OffSeason;
        private List<BuildingRowRules.Row> m_BuildingRows = new List<BuildingRowRules.Row>(16);
        private List<BuildingRowRules.Row> m_BuildingScratch = new List<BuildingRowRules.Row>(16);
        private readonly List<Entity> m_BuildingTop = new List<Entity>(16);
        private readonly List<Entity> m_BuildingTopSigns = new List<Entity>(16);
        private readonly List<Entity> m_BuildingSigns = new List<Entity>(4);
        private readonly Comparison<BuildingRowRules.Row> m_BuildingOrder = BuildingRowRules.Compare;
        private int m_BuildingSigAttract = int.MinValue, m_BuildingSigNumbers = int.MinValue, m_BuildingSigMerged = int.MinValue,
                    m_BuildingFrames, m_BuildingRevision;

        private const int StaffCardFrames = 30;
        private MountainJobsSystem m_MountainJobs;
        private ComponentLookup<WorkProvider> m_StaffProviderRO;
        private ValueBinding<HubStaffCardState> m_StaffCard;
        private Entity m_StaffCardSelected, m_StaffCardLodge;
        private int m_StaffCardTicks;

        /// <summary>bindings.ts StaffCardState.</summary>
        public struct HubStaffCardState : IJsonWritable, IEquatable<HubStaffCardState>
        {
            public bool Shown;
            public int Jobs, Staff, Carried;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.StaffCardState");
                writer.PropertyName("shown");
                writer.Write(Shown);
                writer.PropertyName("jobs");
                writer.Write(Jobs);
                writer.PropertyName("staff");
                writer.Write(Staff);
                writer.PropertyName("carried");
                writer.Write(Carried);
                writer.TypeEnd();
            }

            public bool Equals(HubStaffCardState o) => Shown == o.Shown && Jobs == o.Jobs && Staff == o.Staff && Carried == o.Carried;
            public override bool Equals(object obj) => obj is HubStaffCardState o && Equals(o);
            public override int GetHashCode() => (Jobs * 397) ^ (Staff * 31) ^ Carried ^ (Shown ? 1 << 30 : 0);
        }

        /// <summary>OnCreate: the off-season system that says whether the resort closed a building, and the staff's sources.</summary>
        private void InitBuildings()
        {
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_MountainJobs = World.GetOrCreateSystemManaged<MountainJobsSystem>();
            m_StaffProviderRO = GetComponentLookup<WorkProvider>(isReadOnly: true);
        }

        /// <summary>A building's workplaces now (WorkProvider.m_MaxWorkers, written by this mod only for our buildings, so the read-only
        /// lookup waits for no job), the people employed at the last staff poll and the jobs it carries for its ski area.
        /// Jobs -1 = no workplaces here. Call m_StaffProviderRO.Update first.</summary>
        private void StaffNumbers(Entity building, out int jobs, out int staff, out int carried)
        {
            bool has = m_StaffProviderRO.TryGetComponent(building, out WorkProvider provider);
            jobs = has ? provider.m_MaxWorkers : -1;
            staff = has ? m_OffSeason.StaffOf(building) : -1;
            carried = has ? Math.Min(Math.Max(0, jobs), m_MountainJobs.CarriedBy(building)) : 0;
        }

        /// <summary>`staffCard` (bindings.ts StaffCardState): the card beside the game's panel for a selected lodge that carries jobs of its
        /// ski area. Always observed like busCard: a compare per frame until one of our lodges is selected, then StaffNumbers every
        /// StaffCardFrames.</summary>
        private void PushStaffCard()
        {
            Entity selected = m_StaffCard.active ? m_SelectedInfo.selectedEntity : Entity.Null;
            if (selected != m_StaffCardSelected)
            {
                m_StaffCardSelected = selected;
                m_StaffCardLodge = selected != Entity.Null && EntityManager.TryGetComponent(selected, out PrefabRef prefabRef) &&
                                   m_PrefabCatalog.LodgeDefs.ContainsKey(prefabRef.m_Prefab) ? selected : Entity.Null;
                m_StaffCardTicks = 0;
            }
            if (m_StaffCardLodge == Entity.Null || !EntityManager.Exists(m_StaffCardLodge) || EntityManager.HasComponent<Deleted>(m_StaffCardLodge))
            {
                m_StaffCard.Update(default);
                return;
            }
            if (--m_StaffCardTicks > 0)
                return;
            m_StaffCardTicks = StaffCardFrames;
            m_StaffProviderRO.Update(this);
            StaffNumbers(m_StaffCardLodge, out int jobs, out int staff, out int carried);
            m_StaffCard.Update(carried > 0 ? new HubStaffCardState { Shown = true, Jobs = jobs, Staff = staff, Carried = carried } : default);
        }

        /// <summary>A load: no rows known, a fresh push.</summary>
        private void ResetBuildings()
        {
            m_BuildingsPush.Reset();
            m_BuildingRows.Clear();
            m_BuildingSigAttract = m_BuildingSigNumbers = m_BuildingSigMerged = int.MinValue;
            m_BuildingFrames = 0;
            m_BuildingRevision++;
            m_StaffCardSelected = m_StaffCardLodge = Entity.Null;
            m_StaffCardTicks = 0;
        }

        /// <summary>OnUpdate: rebuilds the rows while observed, polls the names, then pushes (PushArray dedups by revision).</summary>
        private void PushBuildings()
        {
            bool active = m_Buildings.active;
            if (active)
            {
                RefreshMergedRows();
                RefreshBuildings();
                PollBuildingNames();
            }
            PushArray(m_BuildingsPush, active, m_BuildingRevision, m_BuildingRows.Count);
        }

        private void RefreshBuildings()
        {
            m_BuildingFrames++;
            int attract = m_Attractiveness.Generation, numbers = m_Numbers.Revision, merged = m_MergedPushRevision;
            bool built = m_BuildingSigAttract != int.MinValue;
            bool moved = attract != m_BuildingSigAttract || numbers != m_BuildingSigNumbers || merged != m_BuildingSigMerged;
            if (built && !moved && m_BuildingFrames < SkiDayRefreshFrames)
                return;
            m_BuildingFrames = 0;
            m_BuildingSigAttract = attract;
            m_BuildingSigNumbers = numbers;
            m_BuildingSigMerged = merged;

            List<BuildingRowRules.Row> rows = m_BuildingScratch;
            rows.Clear();
            m_StaffProviderRO.Update(this);
            m_Attractiveness.CopySigns(m_BuildingSigns);
            m_Attractiveness.CopyTopLevelLinks(m_BuildingTop, m_BuildingTopSigns);
            IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs = m_PrefabCatalog.LodgeDefs;
            IReadOnlyDictionary<Entity, SchoolDef> schoolDefs = m_PrefabCatalog.SchoolDefs;
            IReadOnlyDictionary<Entity, PatrolDef> patrolDefs = m_PrefabCatalog.PatrolDefs;
            HashSet<Entity> depots = m_PrefabCatalog.DepotPrefabSet;
            string depotItem = SkiCatalog.Depots.Count > 0 ? SkiCatalog.Depots[0].BuildItemId : "busDepot";
            for (int i = 0; i < m_BuildingTop.Count; i++)
            {
                Entity b = m_BuildingTop[i];
                if (b == Entity.Null || !EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Temp>(b) ||
                    EntityManager.HasComponent<SkiMergedLodge>(b))
                    continue;   // merged buildings come from the merged rows below
                if (!EntityManager.TryGetComponent(b, out PrefabRef prefabRef))
                    continue;
                Entity prefab = prefabRef.m_Prefab;
                BuildingKind kind;
                string item;
                if (lodgeDefs.TryGetValue(prefab, out LodgeDef lodge))
                {
                    kind = BuildingKind.Lodge;
                    item = lodge.BuildItemId;
                }
                else if (schoolDefs.TryGetValue(prefab, out SchoolDef school))
                {
                    kind = BuildingKind.School;
                    item = school.BuildItemId;
                }
                else if (patrolDefs.TryGetValue(prefab, out PatrolDef patrol))
                {
                    kind = BuildingKind.Patrol;
                    item = patrol.BuildItemId;
                }
                else if (depots.Contains(prefab))
                {
                    kind = BuildingKind.Depot;
                    item = depotItem;
                }
                else
                    continue;
                bool hasData = EntityManager.TryGetComponent(b, out Building data);
                bool switchedOn = hasData && !BuildingUtils.CheckOption(data, BuildingOption.Inactive);
                bool destroyed = EntityManager.HasComponent<Destroyed>(b);
                bool closed = hasData && !switchedOn && !destroyed && m_OffSeason.IsClosedByResort(b);
                string raw = m_NameSystem.TryGetCustomName(b, out string custom) ? custom : null;
                Entity sign = m_BuildingTopSigns[i];
                StaffNumbers(b, out int jobs, out int staff, out int carried);
                rows.Add(new BuildingRowRules.Row
                {
                    Sign = LiftCensusSystem.Ref(sign),
                    Building = LiftCensusSystem.Ref(b),
                    Kind = kind,
                    Item = item ?? "",
                    Number = kind == BuildingKind.Lodge ? m_Numbers.ShownNumberOf(b) : 0,
                    RawName = raw,
                    Name = LodgeNumberRule.DisplayName(raw),
                    State = BuildingRowRules.OwnState(hasData, switchedOn, destroyed, closed),
                    Tier = -1,
                    Merge = -1,
                    Monthly = 0,
                    Jobs = jobs,
                    Staff = staff,
                    Carried = carried,
                    Rank = RankOf(sign),
                });
            }
            for (int i = 0; i < m_MergedRows.Count; i++)
            {
                MergedRow m = m_MergedRows[i];
                bool closed = m.State == (int)MergeRules.State.Inactive && EntityManager.Exists(m.Building) && m_OffSeason.IsClosedByResort(m.Building);
                rows.Add(new BuildingRowRules.Row
                {
                    Sign = LiftCensusSystem.Ref(m.Sign),
                    Building = LiftCensusSystem.Ref(m.Building),
                    Kind = BuildingKind.Merged,
                    Item = "",
                    Number = 0,
                    RawName = null,
                    Name = m.Name ?? "",
                    State = BuildingRowRules.MergedState(m.State, closed),
                    Tier = m.Tier,
                    Merge = m.State,
                    Monthly = m.Monthly,
                    Jobs = -1,   // a merged building's own staff are not the resort's
                    Staff = -1,
                    Carried = 0,
                    Rank = RankOf(m.Sign),
                });
            }
            AddOperationsRows(rows);
            rows.Sort(m_BuildingOrder);
            BuildingRowRules.NumberServices(rows);
            bool same = rows.Count == m_BuildingRows.Count;
            for (int r = 0; same && r < rows.Count; r++)
                same = rows[r].SameAs(m_BuildingRows[r]);
            if (same)
                return;
            m_BuildingScratch = m_BuildingRows;   // swap: no allocation after warm-up
            m_BuildingRows = rows;
            m_BuildingRevision++;
        }

        /// <summary>The area's place in the snapshot's sign order. Not linked = int.MaxValue; a sign the snapshot lost = int.MaxValue - 1.</summary>
        private int RankOf(Entity sign)
        {
            if (sign == Entity.Null)
                return int.MaxValue;
            int i = m_BuildingSigns.IndexOf(sign);
            return i >= 0 ? i : int.MaxValue - 1;
        }

        /// <summary>A rename shows without a reload (PollLodgeNames' rule): one dictionary read per own row each frame. Merged names follow
        /// the merged rows' refresh.</summary>
        private void PollBuildingNames()
        {
            bool changed = false;
            for (int i = 0; i < m_BuildingRows.Count; i++)
            {
                BuildingRowRules.Row r = m_BuildingRows[i];
                if (r.Kind == BuildingKind.Merged)
                    continue;
                if (!NameMoved(LiftCensusSystem.Ent(r.Building), r.RawName, out string raw, out string shown))
                    continue;
                r.RawName = raw;
                r.Name = shown;
                m_BuildingRows[i] = r;
                changed = true;
            }
            if (changed)
                m_BuildingRevision++;
        }

        /// <summary>`buildings` (bindings.ts BuildingRow): BuildingRowRules.Write with the game's entity writer.</summary>
        private void WriteBuildings(IJsonWriter writer)
        {
            BuildingRowRules.Write(writer, m_BuildingRows, s_WriteEntityRef);
        }

        private static readonly Action<IJsonWriter, EntityRef> s_WriteEntityRef = WriteEntityRef;

        private static void WriteEntityRef(IJsonWriter writer, EntityRef e)
        {
            UnityWriters.Write(writer, LiftCensusSystem.Ent(e));
        }
    }
}
