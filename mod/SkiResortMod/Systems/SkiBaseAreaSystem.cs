// The base areas of every ski area (BaseAreaRules): collects the lodges, merged hotels, lift stations and Welcome Signs and derives the bases again only
// when one of them was added, removed, moved or linked to another sign. Readers: the ground overlay, the trail map and the link rules (BaseLinkRules).
// The members come from the lists other systems already keep (the lift census, the resort links, the sign cache): no walk over the city.
// They are compared every PollFrames frames, paused too, and at once when the census or the resort links report a change.
// A lift belongs to one ski area as in the hub's lift list: by its bottom station, else by its top. Nothing is saved.
// Phase UIUpdate, before the hub. The recompute also calls Refresh, between its lodge links and the rules that ask, so the bases it reads are its own.
// Logs: ARMED once per load, one "BaseAreas" line per change with the widest span (a long row of buildings would chain into one wide base).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The bases of one ski area. A new object per change: readers may keep the reference and compare it.</summary>
    internal sealed class ResortBases
    {
        public Entity Sign;
        public List<BaseGroup> Bases;
        /// <summary>The building each base's name flies to, as Bases: a lodge, else a lift bottom.</summary>
        public Entity[] Anchors;
        /// <summary>Each base's outline (plan, m), as Bases.</summary>
        public List<float2[]>[] Outlines;
        /// <summary>The members' plan positions; BaseGroup.Members indexes them.</summary>
        public float2[] MemberXz;
    }

    public sealed partial class SkiBaseAreaSystem : GameSystemBase
    {
        private const int PollFrames = 32;

        private struct Found
        {
            public Entity Sign, Building;
            public BaseMember Member;

            public bool Same(in Found o) => Sign == o.Sign && Building == o.Building && Member.Kind == o.Member.Kind && Member.Road == o.Member.Road &&
                                            Member.At.Equals(o.Member.At);
        }

        private LiftCensusSystem m_Census;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiPrefabCatalogSystem m_Catalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        // Read-only lookups: these buildings move by tools on the main thread only, so no job is waited for
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<Deleted> m_DeletedRO;

        private readonly SkiResortIndex m_Index = new SkiResortIndex();
        private readonly List<Entity> m_Signs = new List<Entity>(4), m_Tops = new List<Entity>(32), m_TopSigns = new List<Entity>(32);
        private readonly List<float2> m_SignXz = new List<float2>(4);
        private readonly List<LiftCensus.Row> m_Rows = new List<LiftCensus.Row>(16);
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private List<Found> m_Now = new List<Found>(48), m_Was = new List<Found>(48);
        private readonly List<ResortBases> m_Resorts = new List<ResortBases>(4);
        private readonly Dictionary<Entity, int> m_BaseOf = new Dictionary<Entity, int>(48);   // member building -> its base's number (m_Places index + 1)
        private readonly List<BasePlace> m_Places = new List<BasePlace>(8);
        private readonly List<Entity> m_PlaceSigns = new List<Entity>(8);

        private bool m_Armed, m_Disabled;
        private int m_Frame, m_SeenCensus, m_SeenLinks;
        private ErrorLatch m_Error;

        /// <summary>Counts the changes of any ski area's bases.</summary>
        internal int Revision { get; private set; }

        /// <summary>The bases of one ski area, or null (not linked, none yet, or the system is off).</summary>
        internal ResortBases Of(Entity sign)
        {
            for (int i = 0; i < m_Resorts.Count; i++)
                if (m_Resorts[i].Sign == sign)
                    return m_Resorts[i];
            return null;
        }

        /// <summary>The number of the base a lodge, lift station, sign or merged hotel belongs to, for BaseLinkRules.SameBase. 0: none, or the bases
        /// are not derived. The numbers change with Revision.</summary>
        internal int BaseOf(Entity building) => m_BaseOf.TryGetValue(building, out int number) ? number : 0;

        /// <summary>The ground of the base a building belongs to, or null.</summary>
        internal BasePlace PlaceOf(Entity building) => m_BaseOf.TryGetValue(building, out int number) ? m_Places[number - 1] : null;

        /// <summary>The base of one ski area whose outline holds a point (a building that is no member: the bus depot), or null.</summary>
        internal BasePlace PlaceAt(Entity sign, float2 xz)
        {
            for (int i = 0; i < m_Places.Count; i++)
                if (m_PlaceSigns[i] == sign && BaseLinkRules.Inside(m_Places[i], xz))
                    return m_Places[i];
            return null;
        }

        /// <summary>Every base of every ski area and its sign, by number - 1.</summary>
        internal IReadOnlyList<BasePlace> Places => m_Places;
        internal IReadOnlyList<Entity> PlaceSigns => m_PlaceSigns;

        /// <summary>Per lift, whether its top station stands in the base of <paramref name="lodge"/> (LiftServedRule.SummitServed).</summary>
        internal void TopsInBaseOf(Entity lodge, List<LiftServedRule.Lift> lifts, List<bool> into)
        {
            into.Clear();
            int number = BaseOf(lodge);
            for (int i = 0; i < lifts.Count; i++)
                into.Add(BaseLinkRules.SameBase(number, BaseOf(LiftCensusSystem.Ent(lifts[i].Top))));
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_DeletedRO = GetComponentLookup<Deleted>(isReadOnly: true);
            Mod.Log.Info($"{nameof(SkiBaseAreaSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Frame = 0;
            m_SeenCensus = m_SeenLinks = int.MinValue;
            Clear();
            if (m_Armed)
                SkiLog.Armed("BaseAreas", $"BaseAreas: ARMED — lodges, merged hotels, lift stations and the Welcome Sign within {BaseAreaRules.LinkM:F0} m of each other " +
                             $"make one base; outline {BaseAreaRules.OutlineM:F0} m around each; members compared every {PollFrames} frames");
        }

        private void Clear()
        {
            m_Was.Clear();
            m_Resorts.Clear();
            ClearPlaces();
            Revision++;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBaseAreaSystem), perfT0);
        }

        private void ClearPlaces()
        {
            m_BaseOf.Clear();
            m_Places.Clear();
            m_PlaceSigns.Clear();
        }

        // The links before their first pass would show a city without lodges
        private bool Ready => m_Armed && !m_Disabled && m_Census.IsArmed && m_Ownership.PrefabSetsReady && m_Attractiveness.RecomputeCount != 0;

        private void OnUpdateBody()
        {
            if (Ready && (++m_Frame >= PollFrames || m_Census.Revision != m_SeenCensus || m_Attractiveness.RecomputeCount != m_SeenLinks))
                Refresh();
        }

        /// <summary>Compares the members now and derives the bases again when one changed. Main thread; no job is waited for. Never throws.</summary>
        internal void Refresh()
        {
            if (!Ready)
                return;
            m_Frame = 0;
            m_SeenCensus = m_Census.Revision;
            m_SeenLinks = m_Attractiveness.RecomputeCount;
            try
            {
                Collect();
                if (!Changed())
                    return;
                (m_Was, m_Now) = (m_Now, m_Was);
                DeriveAll();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Clear();
                m_Error.Fail(nameof(SkiBaseAreaSystem), " — no base areas until the next game load (everything else keeps working). Please report this stack", e);
            }
        }

        /// <summary>Every linked member now, into m_Now, in a fixed order. A new member kind joins here with its own list.</summary>
        private void Collect()
        {
            m_TransformRO.Update(this);
            m_PrefabRO.Update(this);
            m_BuildingRO.Update(this);
            m_DeletedRO.Update(this);
            m_Now.Clear();
            m_Seen.Clear();
            m_Index.Clear();
            m_Ownership.CopyGates(m_Signs, m_SignXz);
            for (int i = 0; i < m_Signs.Count; i++)
            {
                if (!StatsWarmRules.SignInIndex(m_SignXz[i].x, m_SignXz[i].y))
                    continue;
                m_Index.Add(LiftCensusSystem.Ref(m_Signs[i]), m_SignXz[i]);
                Add(m_Signs[i], m_Signs[i], BaseMemberKind.Sign, false);
            }

            m_Attractiveness.CopyTopLevelLinks(m_Tops, m_TopSigns);
            IReadOnlyDictionary<Entity, LodgeDef> lodges = m_Catalog.LodgeDefs;
            for (int i = 0; i < m_Tops.Count; i++)
            {
                if (m_TopSigns[i] == Entity.Null || !m_PrefabRO.TryGetComponent(m_Tops[i], out PrefabRef prefab))
                    continue;
                if (!lodges.TryGetValue(prefab.m_Prefab, out LodgeDef def))
                {
                    if (m_Attractiveness.IsMergedLodge(m_Tops[i]))
                        Add(m_TopSigns[i], m_Tops[i], BaseMemberKind.Hotel, false);
                    continue;
                }
                bool hasRoad = m_BuildingRO.TryGetComponent(m_Tops[i], out Building building) && building.m_RoadEdge != Entity.Null;
                Add(m_TopSigns[i], m_Tops[i], BaseMemberKind.Lodge, LodgeSupplyRule.IsRoadLodge(def.RoadRule, hasRoad));
            }

            m_Census.CopyRows(m_Rows);
            for (int i = 0; i < m_Rows.Count; i++)
            {
                Entity bottom = LiftCensusSystem.Ent(m_Rows[i].Base), top = LiftCensusSystem.Ent(m_Rows[i].Top);
                if (!TryAt(bottom, out float3 at) && !TryAt(top, out at))
                    continue;
                if (!m_Index.TryResolve(at.xz, SkiRunOwnershipSystem.TetherMeters, out EntityRef sign, out float _))
                    continue;
                Entity area = LiftCensusSystem.Ent(sign);
                Add(area, bottom, BaseMemberKind.LiftBottom, false);
                Add(area, top, BaseMemberKind.LiftTop, false);
            }
            m_Now.Sort(s_Order);
        }

        private static readonly Comparison<Found> s_Order = (a, b) =>
            a.Sign != b.Sign ? a.Sign.CompareTo(b.Sign) : a.Building.CompareTo(b.Building);

        private void Add(Entity sign, Entity building, BaseMemberKind kind, bool road)
        {
            if (TryAt(building, out float3 at) && m_Seen.Add(building))   // a station two rows share counts once
                m_Now.Add(new Found { Sign = sign, Building = building, Member = new BaseMember { At = at, Kind = kind, Road = road } });
        }

        private bool TryAt(Entity e, out float3 at)
        {
            at = default;
            if (e == Entity.Null || m_DeletedRO.HasComponent(e) || !m_TransformRO.TryGetComponent(e, out Game.Objects.Transform t))
                return false;
            at = t.m_Position;
            return math.all(math.isfinite(at));
        }

        private bool Changed()
        {
            if (m_Now.Count != m_Was.Count)
                return true;
            for (int i = 0; i < m_Now.Count; i++)
                if (!m_Now[i].Same(m_Was[i]))
                    return true;
            return false;
        }

        private void DeriveAll()
        {
            m_Resorts.Clear();
            ClearPlaces();
            var text = new StringBuilder("BaseAreas:");
            for (int from = 0, to; from < m_Was.Count; from = to)
            {
                to = from;
                var members = new List<BaseMember>();
                while (to < m_Was.Count && m_Was[to].Sign == m_Was[from].Sign)
                    members.Add(m_Was[to++].Member);
                ResortBases resort = Build(from, members, out int groups);
                m_Resorts.Add(resort);
                Describe(text, resort, members.Count, groups);
            }
            Revision++;
            if (m_Was.Count == 0)
                text.Append(" no members");
            SkiLog.OnChange("BaseAreas", text.ToString());
        }

        /// <summary>One ski area's bases; <paramref name="members"/> are the rows of m_Was from <paramref name="from"/> on.</summary>
        private ResortBases Build(int from, List<BaseMember> members, out int groups)
        {
            List<BaseGroup> bases = BaseAreaRules.Derive(members, out groups);
            var xz = new float2[members.Count];
            for (int i = 0; i < xz.Length; i++)
                xz[i] = members[i].At.xz;
            var outlines = new List<float2[]>[bases.Count];
            var anchors = new Entity[bases.Count];
            for (int b = 0; b < outlines.Length; b++)
            {
                int[] own = bases[b].Members;
                var centers = new float2[own.Length];
                int anchor = -1;
                for (int i = 0; i < own.Length; i++)
                {
                    centers[i] = xz[own[i]];
                    BaseMemberKind kind = members[own[i]].Kind;
                    if (BaseAreaRules.MakesBase(kind) && (anchor < 0 || kind < members[anchor].Kind))
                        anchor = own[i];
                }
                anchors[b] = m_Was[from + anchor].Building;
                outlines[b] = BaseAreaRules.Outline(centers, BaseAreaRules.OutlineM);
                m_Places.Add(new BasePlace(centers, outlines[b]));
                m_PlaceSigns.Add(m_Was[from].Sign);
                for (int i = 0; i < own.Length; i++)
                    m_BaseOf[m_Was[from + own[i]].Building] = m_Places.Count;
            }
            return new ResortBases { Sign = m_Was[from].Sign, Bases = bases, Anchors = anchors, Outlines = outlines, MemberXz = xz };
        }

        private static void Describe(StringBuilder text, ResortBases resort, int members, int groups)
        {
            float widest = 0f;
            text.Append(" sign ").Append(SkiLog.Ent(resort.Sign)).Append(": ").Append(members).Append(" member(s), ").Append(groups)
                .Append(" group(s), ").Append(resort.Bases.Count).Append(" base(s) [");
            for (int b = 0; b < resort.Bases.Count; b++)
            {
                BaseGroup g = resort.Bases[b];
                widest = math.max(widest, g.SpanM);
                text.Append(b > 0 ? ", " : "").Append(g.Name);
                if (g.Number > 0)
                    text.Append(' ').Append(g.Number);
                text.Append(' ').Append(g.Members.Length).Append(" in ").Append(g.SpanM.ToString("F0", CultureInfo.InvariantCulture)).Append(" m");
            }
            text.Append("], widest span ").Append(widest.ToString("F0", CultureInfo.InvariantCulture)).Append(" m;");
        }

        /// <summary>A base's name in the player's language ("Main base", "North base 2"), "" for one without a name.</summary>
        internal static string NameOf(BaseGroup g)
        {
            if (g.Name == BaseName.None)
                return "";
            string name = Text("SkiResort.Label.BASE_AREA[" + g.Name + "]");
            return g.Number > 0
                ? Text("SkiResort.Label.BASE_AREA_NUMBERED").Replace("{NAME}", name).Replace("{N}", g.Number.ToString(CultureInfo.InvariantCulture))
                : name;
        }

        private static string Text(string key)
        {
            var dictionary = Game.SceneFlow.GameManager.instance?.localizationManager?.activeDictionary;
            return dictionary != null && dictionary.TryGetValue(key, out string text) && !string.IsNullOrEmpty(text) ? text : key;
        }
    }
}
