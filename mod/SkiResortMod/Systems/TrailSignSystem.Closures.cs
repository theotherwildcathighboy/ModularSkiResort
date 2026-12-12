// The live side of the derived signs. The plan (TrailSignRules.PlanDerived) is pure; this partial keeps:
//   * THE CLOSED LAYER. Every ClosureCheckFrames frames (no re-plan, no burst running, the lamp idiom of TrailSignSystem.Junctions.cs) each
//     piste's flags are read straight from its SkiTrail and TrailSignRules.ShowsClosed decides: closed by the player, not open by its snow,
//     or a hazard closure (HazardClosed), only while the trail's area (its Welcome Sign) has a piste open by snow. On a change
//     only that trail's rope sets stand or go (Standing.Closures: planned with the trail, stood only while closed) and every gantry with a
//     blade naming it stands again (Write Everywhere freezes a blade's text per entity, so "(Closed)" needs a new blade; the A2 sash too).
//     One [closed] line per ClosureLogS of real time at most.
//   * THE SEASONAL LAYER. In the same check, each trail's slow, merge and caution signs (TrailSignRules.IsSeasonal; Standing.Seasonal:
//     planned with the trail) stand only while its area is in season, so a summer hill shows no slow zone (CheckSeasonal).
//   * HazardClosed is the one-function seam to the hazard system: HazardRules.ClosesTrail(SkiHazardSystem.On, SkiHazardSystem.ReasonOf),
//     the rule HazardRules.TakesSkiers reads, so the ropes stand exactly while a hazard keeps skiers out. With "Mountain hazards"
//     off, or before the first hazard pass, ReasonOf reads None: the layer follows the two flag bits alone. A hazard reason change moves
//     SkiHazardSystem.Version; the layer needs no hook, it reads every ClosureCheckFrames frames.
//   * THE TRAILHEAD NAME. Each standing trailhead name strip (SkiTrailheadNameStrip, stood only with WE names and a named trail: the header
//     alone is a finished sign) maps to its trail (m_TrailheadOf) for the Write Everywhere formula SkiSignWe.TrailheadName.
//   * THE LODGES for the gantries' Lodge rows: every lodge of every ski area (active and inactive, merged buildings not), its door the
//     footprint center ([I]: the door is not read), its rendered name while names are on (GatherLodges). LodgeRevision feeds the input hash.
// Never saved: everything here is rebuilt from the trails and the flags after a load (ResetState via ResetDerived).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSignSystem
    {
        private const int ClosureCheckFrames = 64;
        private const double ClosureLogS = 60.0;

        /// <summary>The derived kinds whose prefabs are loaded (Resolve).</summary>
        private DerivedKinds m_DerivedOn;
        /// <summary>The grading the applied plan used (the rope plate and the disc digits follow it).</summary>
        private GradeScheme m_PlanScheme;
        /// <summary>Each piste's closed state as the layer last saw it (true = its ropes stand, its blades read closed).</summary>
        private readonly Dictionary<Entity, bool> m_ClosedNow = new Dictionary<Entity, bool>();
        private readonly HashSet<int> m_AreasInSeason = new HashSet<int>();
        /// <summary>Each trail's seasonal state as the layer last saw it (true = its slow, merge and caution signs stand).</summary>
        private readonly Dictionary<Entity, bool> m_SeasonNow = new Dictionary<Entity, bool>();
        private readonly List<Entity> m_SeasonChanged = new List<Entity>();
        private int m_SeasonSwaps, m_SeasonSigns;
        private readonly HashSet<Entity> m_ClosedSeen = new HashSet<Entity>();
        private readonly List<Entity> m_ClosedChanged = new List<Entity>(), m_ClosedGone = new List<Entity>();
        private readonly List<ulong> m_GantryRequeue = new List<ulong>();
        private int m_ClosureFrame, m_ClosureSwaps, m_ClosureRopes, m_ClosureGantries;
        private double m_ClosureLogAt;
        /// <summary>The name strip the last Stand made (Entity.Null = none): DrainCreates maps it to its trail.</summary>
        private Entity m_StandStrip;
        /// <summary>The applied plan's trails that have a name while Write Everywhere names are on (index = the plan's trail index).</summary>
        private readonly List<bool> m_PlanNamed = new List<bool>();
        /// <summary>A standing trailhead name strip -> its trail (SkiSignWe.TrailheadName).</summary>
        private readonly Dictionary<Entity, Entity> m_TrailheadOf = new Dictionary<Entity, Entity>();
        /// <summary>The applied plan's lodges (index = a Lodge row's Target).</summary>
        private readonly List<Entity> m_LodgeEntities = new List<Entity>();
        private readonly List<Entity> m_LodgeSigns = new List<Entity>();
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_LodgeInfo = new List<SkiResortAttractivenessSystem.LodgeInfo>();
        // Stand's scratch: the parts of one spot and the height function over the frame's terrain
        private readonly List<SignPart> m_SpotParts = new List<SignPart>();
        private TerrainHeightData m_StandHeights;
        private Func<float2, float> m_HeightFnCache;
        private Func<BladeRow, bool> m_RowClosedCache;
        private string m_ClosedFormat;

        private Func<float2, float> m_HeightFn => m_HeightFnCache ?? (m_HeightFnCache = p => TerrainUtils.SampleHeight(ref m_StandHeights, new float3(p.x, 0f, p.y)));

        /// <summary>The hazard seam (file header): true when a hazard closes <paramref name="trail"/> to skiers (the rule TakesSkiers reads).</summary>
        private static bool HazardClosed(Entity trail) => HazardRules.ClosesTrail(SkiHazardSystem.On, SkiHazardSystem.ReasonOf(trail));

        private void ResetDerived()
        {
            m_ClosedNow.Clear();
            m_ClosedSeen.Clear();
            m_SeasonNow.Clear();
            m_SeasonSwaps = m_SeasonSigns = 0;
            m_TrailheadOf.Clear();
            m_LodgeEntities.Clear();
            m_ClosureFrame = m_ClosureSwaps = m_ClosureRopes = m_ClosureGantries = 0;
            m_ClosureLogAt = 0;
            m_ClosedFormat = null;   // the language may have changed
        }

        /// <summary>A piste (the kinds that get ropes and blades): groomed or natural.</summary>
        private static bool IsPiste(byte kind) => kind == TrailRules.TrailGroomed || kind == TrailRules.TrailNatural;

        private static int AreaOf(Entity gate) => gate == Entity.Null ? 0 : gate.Index + 1;

        /// <summary>The closed layer's check (file header). Main thread, allocation-free once the lists have grown.</summary>
        private void CheckClosures()
        {
            if (++m_ClosureFrame % ClosureCheckFrames != 0)
                return;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            m_AreasInSeason.Clear();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                if (IsPiste(e.Trail.m_Kind) && (FlagsOf(e) & TrailRules.FlagOpen) != 0)
                    m_AreasInSeason.Add(AreaOf(e.Gate));
            }
            CheckSeasonal(trails);
            m_ClosedChanged.Clear();
            m_ClosedSeen.Clear();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                if (!IsPiste(e.Trail.m_Kind))
                    continue;
                m_ClosedSeen.Add(e.Entity);
                bool closed = TrailSignRules.ShowsClosed(FlagsOf(e), HazardClosed(e.Entity), m_AreasInSeason.Contains(AreaOf(e.Gate)));
                bool was = m_ClosedNow.TryGetValue(e.Entity, out bool w) && w;
                if (closed == was && m_ClosedNow.ContainsKey(e.Entity))
                    continue;
                m_ClosedNow[e.Entity] = closed;
                if (closed != was)
                    m_ClosedChanged.Add(e.Entity);
            }
            m_ClosedGone.Clear();
            foreach (Entity t in m_ClosedNow.Keys)
                if (!m_ClosedSeen.Contains(t))
                    m_ClosedGone.Add(t);
            foreach (Entity t in m_ClosedGone)
                m_ClosedNow.Remove(t);   // a deleted trail or one no longer a piste: the re-plan removes its signs
            if (m_ClosedChanged.Count == 0 && m_SeasonChanged.Count == 0)
                return;
            int ropes = 0;
            foreach (Entity t in m_ClosedChanged)
                if (m_Standing.TryGetValue(t, out Standing st))
                    ropes += ShowClosures(t, st, m_ClosedNow[t]);
            int gantries = RequeueGantriesNaming(m_ClosedChanged);
            m_ClosureSwaps += m_ClosedChanged.Count;
            m_ClosureRopes += ropes;
            m_ClosureGantries += gantries;
            double now = m_Clock.Elapsed.TotalSeconds;
            if (now >= m_ClosureLogAt)
            {
                m_ClosureLogAt = now + ClosureLogS;
                int shown = 0;
                foreach (bool c in m_ClosedNow.Values)
                    if (c)
                        shown++;
                Mod.Log.Info($"TrailSigns [closed]: {m_ClosureSwaps} trail(s) changed state since the last line ({shown} of {m_ClosedNow.Count} " +
                             $"piste(s) show closed now; areas in season {m_AreasInSeason.Count}): {m_ClosureRopes} rope set(s) queued or removed, " +
                             $"{m_ClosureGantries} gantr(ies) stood again for their blades; hazard closures from SkiHazardSystem (HazardClosed); " +
                             $"seasonal layer: {m_SeasonSwaps} trail(s) changed season, {m_SeasonSigns} slow, merge or caution sign(s) queued or removed");
                m_ClosureSwaps = m_ClosureRopes = m_ClosureGantries = 0;
                m_SeasonSwaps = m_SeasonSigns = 0;
            }
        }

        private int FlagsOf(TrailSystem.Entry e) =>
            EntityManager.TryGetComponent(e.Entity, out SkiTrail t) ? t.m_Flags : e.Trail.m_Flags;

        /// <summary>Stands (queues) or removes one trail's planned rope sets. Returns the rope sets queued or removed.</summary>
        private int ShowClosures(Entity trail, Standing st, bool show)
        {
            if (show)
            {
                if (st.ClosedShown)
                    return 0;
                st.ClosedShown = true;
                foreach (SignSpot s in st.Closures)
                    m_Queue.Add(new Pending { Trail = trail, Spot = s, Closure = true });
                return st.Closures.Count;
            }
            if (!st.ClosedShown)
                return 0;
            st.ClosedShown = false;
            int n = st.Closures.Count;
            m_Deletes.AddRange(st.ClosureSigns);
            st.ClosureSigns.Clear();
            st.ClosureAt.Clear();
            m_Queue.RemoveAll(p => p.Trail == trail && p.Closure);
            return n;
        }

        /// <summary>The seasonal layer (TrailSignRules.IsSeasonal): each trail's slow, merge and caution signs stand while its area is in
        /// season (m_AreasInSeason, just computed). Fills m_SeasonChanged and stands or removes the changed trails' signs.</summary>
        private void CheckSeasonal(IReadOnlyList<TrailSystem.Entry> trails)
        {
            m_SeasonChanged.Clear();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                bool on = m_AreasInSeason.Contains(AreaOf(e.Gate));
                if (m_SeasonNow.TryGetValue(e.Entity, out bool was) && was == on)
                    continue;
                m_SeasonNow[e.Entity] = on;
                m_SeasonChanged.Add(e.Entity);
            }
            if (m_SeasonNow.Count > trails.Count)
            {
                var live = new HashSet<Entity>();
                for (int i = 0; i < trails.Count; i++)
                    live.Add(trails[i].Entity);
                var gone = new List<Entity>();
                foreach (Entity t in m_SeasonNow.Keys)
                    if (!live.Contains(t))
                        gone.Add(t);
                foreach (Entity t in gone)
                    m_SeasonNow.Remove(t);   // a deleted trail: the re-plan removes its signs
            }
            foreach (Entity t in m_SeasonChanged)
                if (m_Standing.TryGetValue(t, out Standing st))
                    m_SeasonSigns += ShowSeasonal(t, st, m_SeasonNow[t]);
            m_SeasonSwaps += m_SeasonChanged.Count;
        }

        /// <summary>Stands (queues) or removes one trail's seasonal signs. Returns the signs queued or removed.</summary>
        private int ShowSeasonal(Entity trail, Standing st, bool show)
        {
            if (show)
            {
                if (st.SeasonShown)
                    return 0;
                st.SeasonShown = true;
                foreach (SignSpot s in st.Seasonal)
                    m_Queue.Add(new Pending { Trail = trail, Spot = s, Seasonal = true });
                return st.Seasonal.Count;
            }
            if (!st.SeasonShown)
                return 0;
            st.SeasonShown = false;
            int n = st.Seasonal.Count;
            m_Deletes.AddRange(st.SeasonalSigns);
            st.SeasonalSigns.Clear();
            st.SeasonalAt.Clear();
            m_Queue.RemoveAll(p => p.Trail == trail && p.Seasonal);
            return n;
        }

        /// <summary>Every standing gantry with a trail blade naming one of <paramref name="trails"/> is unstood and queued again, when its
        /// blades can show it (names on: the "(Closed)" text; the A2 sashes). Returns the gantries queued.</summary>
        private int RequeueGantriesNaming(List<Entity> trails)
        {
            if (!JunctionSignSeam.NamesAvailable && (m_DerivedOn & DerivedKinds.Sash) == 0)
                return 0;
            m_GantryRequeue.Clear();
            foreach (KeyValuePair<ulong, GantryStanding> kv in m_Gantries)
            {
                GantryStanding g = kv.Value;
                if (!g.Stood || !(Names(g.Plan.Front, trails) || Names(g.Plan.Back, trails)))
                    continue;
                m_GantryRequeue.Add(kv.Key);
            }
            foreach (ulong k in m_GantryRequeue)
            {
                UnstandGantry(m_Gantries[k]);
                if (!m_GantryQueue.Contains(k))
                    m_GantryQueue.Add(k);
            }
            return m_GantryRequeue.Count;
        }

        private bool Names(List<BladeRow> rows, List<Entity> trails)
        {
            foreach (BladeRow r in rows)
                if (r.Kind == RowKind.Trail && r.Target >= 0 && r.Target < m_PlanEntities.Count && trails.Contains(m_PlanEntities[r.Target]))
                    return true;
            return false;
        }

        /// <summary>A trail row's closed state (the layer's last answer; unknown = open).</summary>
        private bool RowTrailClosed(BladeRow r) =>
            r.Kind == RowKind.Trail && r.Target >= 0 && r.Target < m_PlanEntities.Count &&
            m_ClosedNow.TryGetValue(m_PlanEntities[r.Target], out bool c) && c;

        /// <summary>The sash predicate for JunctionSignRules.Parts: null without the A2 sashes (no sash part at all).</summary>
        private Func<BladeRow, bool> SashPredicate() =>
            (m_DerivedOn & DerivedKinds.Sash) == 0 ? null : m_RowClosedCache ?? (m_RowClosedCache = RowTrailClosed);

        /// <summary>A closed trail's blade text: "{NAME} (Closed)" from SkiResort.Sign.CLOSED_SUFFIX (the active language, cached per load).
        /// With the A2 sashes loaded (DerivedKinds.Sash) the sash says closed and the text stays the plain label; the
        /// suffix is the fallback while the sash prefabs are missing.</summary>
        internal string ClosedText(string label)
        {
            if ((m_DerivedOn & DerivedKinds.Sash) != 0)
                return label ?? "";
            if (m_ClosedFormat == null)
                m_ClosedFormat = SignText("SkiResort.Sign.CLOSED_SUFFIX", "{NAME} (Closed)");
            return m_ClosedFormat.Replace("{NAME}", label ?? "");
        }

        /// <summary>The trailhead name strip stands only with Write Everywhere names and a named trail; without them the header
        /// stands alone (plate and number, a finished sign).</summary>
        private bool NameStripFor(SignSpot spot) =>
            spot.Kind == SignKind.Trailhead && spot.Trail >= 0 && spot.Trail < m_PlanNamed.Count && m_PlanNamed[spot.Trail];

        /// <summary>The trail a trailhead name strip stands for (false for any other entity).</summary>
        public bool TryGetTrailheadTrail(Entity board, out Entity trail) => m_TrailheadOf.TryGetValue(board, out trail);

        /// <summary>The trail's name on its trailhead (the catalog's, as the blades read it); null when unknown.</summary>
        internal string TrailheadNameOf(Entity trail) => m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) ? row.Name : null;

        // ---------------------------------------------------------------------------------------------------------------- lodges

        /// <summary>Every lodge of every ski area (file header) into <paramref name="lodges"/> and <paramref name="entities"/> (index-aligned).
        /// Names only when <paramref name="names"/>.</summary>
        private void GatherLodges(bool names, List<SignLodge> lodges, List<Entity> entities)
        {
            lodges.Clear();
            entities.Clear();
            JunctionSystems();
            if (m_Attract == null)
                return;
            m_Attract.CopySigns(m_LodgeSigns);
            foreach (Entity sign in m_LodgeSigns)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    if (pass == 0)
                        m_Attract.CopyActiveLodgeInfo(sign, m_LodgeInfo);
                    else
                        m_Attract.CopyInactiveLodgeInfo(sign, m_LodgeInfo);
                    foreach (SkiResortAttractivenessSystem.LodgeInfo li in m_LodgeInfo)
                    {
                        if (li.Merged || entities.Contains(li.Lodge) || !DoorOf(li.Lodge, out float2 door))
                            continue;
                        string name = null;
                        if (names && m_Names != null)
                        {
                            try
                            {
                                name = m_Names.GetRenderedLabelName(li.Lodge);
                            }
                            catch (Exception)
                            {
                                name = null;
                            }
                        }
                        lodges.Add(new SignLodge { Door = door, Name = names ? name ?? SignText("SkiResort.Sign.LODGE", "Lodge") : null });
                        entities.Add(li.Lodge);
                    }
                }
            }
        }

        /// <summary>The lodge's door: its footprint center (the PlaceOf rule of SkiResortHubUISystem.TrailMapPlaces.cs).</summary>
        private bool DoorOf(Entity building, out float2 door)
        {
            door = float2.zero;
            if (!EntityManager.Exists(building) || !EntityManager.TryGetComponent(building, out Transform tf))
                return false;
            door = tf.m_Position.xz;
            if (EntityManager.TryGetComponent(building, out PrefabRef pr) && EntityManager.TryGetComponent(pr.m_Prefab, out ObjectGeometryData g))
            {
                float3 bc = Colossal.Mathematics.MathUtils.Center(g.m_Bounds);
                door = (tf.m_Position + math.rotate(tf.m_Rotation, new float3(bc.x, 0f, bc.z))).xz;
            }
            return math.all(math.isfinite(door));
        }

        private readonly List<SignLodge> m_LodgeHash = new List<SignLodge>();
        private readonly List<Entity> m_LodgeHashEntities = new List<Entity>();

        /// <summary>The lodge side of the input hash: each lodge's door (rounded) and, names on, its name.</summary>
        private int LodgeRevision()
        {
            GatherLodges(JunctionSignSeam.NamesAvailable, m_LodgeHash, m_LodgeHashEntities);
            uint h = (uint)m_LodgeHash.Count * 2654435761u;
            foreach (SignLodge l in m_LodgeHash)
            {
                h = (h ^ math.hash(math.round(l.Door))) * 16777619u;
                if (l.Name != null)
                    h = (h ^ (uint)l.Name.GetHashCode()) * 16777619u;
            }
            return (int)h;
        }
    }
}
