// Loose trail ends joined onto another trail (rules: TrailJoinRules), the partial of TrailSystem that applies them at PostTool.
//   * At build: the trail tool and the cat track tool hand the joins they previewed (JoinsOnto) to RequestCreate; they are applied after
//     the create, on the create's own undo step (one Ctrl+Z takes the trail and its joins back). A join whose trail changed since the
//     preview is skipped.
//   * The hub's Connect (RequestJoinLooseEnds): every loose end of one trail, one undo step; the hub's row shows a refusal (JoinRefusal). A
//     cat track's end stretch is graded again with it (TrailSystem.TrackEarth.cs, JoinTrackEnds).
// A join is free and keeps m_Paid and the pinned band (it only bends an end, as the conversion's joins do); the park features follow the new
// shape (a dropped one is refunded), the trees on the ground it gained fall as in a handle edit.

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>One trail's join to apply: <see cref="Trail"/>'s start, end or both (<see cref="Both"/>), the shape it had when the join
        /// was planned and the joined shape. <see cref="Host"/>: the (start's) host index in the planner's added list (a pending piece).</summary>
        internal struct EndJoin
        {
            public Entity Trail;
            public bool AtStart, Both;
            public int Host;
            public TrailShape Base;
            public TrailShape Shape;
        }

        /// <summary>One loose end: the trail, the trail it could join and whether it is its top.</summary>
        internal struct LooseEndRow
        {
            public Entity Trail, Host;
            public bool Top;
        }

        private readonly List<float2> m_JoinTops = new List<float2>(), m_JoinBottoms = new List<float2>();
        private readonly List<float3> m_LinkTops = new List<float3>(), m_LinkBases = new List<float3>();
        private readonly List<TrailShape> m_JoinShapes = new List<TrailShape>();
        private readonly List<byte> m_JoinKinds = new List<byte>();
        private readonly List<long> m_JoinGroups = new List<long>();
        private List<LooseJoin> m_Loose = new List<LooseJoin>();
        private readonly Dictionary<Entity, int> m_LooseFirst = new Dictionary<Entity, int>();
        private int m_LooseVersion = -1, m_LooseCensus = int.MinValue, m_LooseLots = -1, m_LooseTerrain;
        private SkiResortAttractivenessSystem m_LotSource;

        // ------------------------------------------------------------------------------------------------------------ queries

        /// <summary>The joins a new trail (or the pending pieces) of <paramref name="kind"/> would make (TrailJoinRules.JoinsOnto over the
        /// live trails and the lift stations). Empty for none.</summary>
        internal List<EndJoin> JoinsOnto(IReadOnlyList<TrailShape> added, byte kind)
        {
            var r = new List<EndJoin>();
            if (added == null || added.Count == 0)
                return r;
            IReadOnlyList<Entry> trails = JoinInputs();
            CityLand land = Land();
            System.Func<int, TrailShape, bool> outside = null;
            if (land != null)
                outside = (i, s) => CityLand.Refusal(land, s, trails[i].Shape) != null;   // an end that would bend out of the city stays loose
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(m_JoinShapes, m_JoinKinds, added, kind, m_JoinTops, m_JoinBottoms, refused: outside);
            foreach (LooseJoin j in js)
                r.Add(new EndJoin { Trail = trails[j.Trail].Entity, AtStart = j.AtStart, Both = j.Both, Host = j.Host, Base = trails[j.Trail].Shape, Shape = j.Shape });
            return r;
        }

        /// <summary>The live trails' loose ends another trail could take (TrailJoinRules.LooseEnds) and that skiers do not pass as they are,
        /// rebuilt when the trails, the lift census, the resort buildings or the terrain changed. Host and Trail index Trails().</summary>
        internal IReadOnlyList<LooseJoin> LooseEnds()
        {
            if (LooseEndsCurrent)
                return m_Loose;
            m_LooseVersion = Version;
            m_LooseCensus = LiftCensusRevision();
            m_LooseLots = BuildingLotsRevision();
            m_LooseTerrain = TerrainKey;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            JoinInputs();
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Loose = TrailJoinRules.LooseEnds(m_JoinShapes, m_JoinKinds, m_JoinGroups, m_JoinTops, m_JoinBottoms, true, m_LotSource?.BuildingLots, SkiersPass());
            LooseInputsMs = SkiFrameCost.TicksMs(t1 - t0);
            LoosePassMs = SkiFrameCost.TicksMs(System.Diagnostics.Stopwatch.GetTimestamp() - t1);
            m_LooseFirst.Clear();
            IReadOnlyList<Entry> trails = Trails();
            for (int i = m_Loose.Count - 1; i >= 0; i--)
                m_LooseFirst[trails[m_Loose[i].Trail].Entity] = i;
            return m_Loose;
        }

        /// <summary>The last LooseEnds() pass that computed: reading its inputs (Trails(), the lift stations) and the join rules (ms).</summary>
        internal double LooseInputsMs { get; private set; }
        internal double LoosePassMs { get; private set; }

        /// <summary>True when LooseEnds() would answer from its cache (no trail, lift census, resort building or terrain change since its last pass).</summary>
        internal bool LooseEndsCurrent => m_LooseVersion == Version && m_LooseCensus == LiftCensusRevision() && m_LooseLots == BuildingLotsRevision() &&
                                          m_LooseTerrain == TerrainKey;

        /// <summary>The hosts of a trail's loose ends (Entity.Null where that end has none): what its "Join loose end" joins.</summary>
        internal void LooseEndsOf(Entity trail, out Entity topHost, out Entity bottomHost)
        {
            topHost = bottomHost = Entity.Null;
            IReadOnlyList<LooseJoin> ends = LooseEnds();
            if (!m_LooseFirst.TryGetValue(trail, out int k))
                return;
            IReadOnlyList<Entry> trails = Trails();
            for (int i = k; i < ends.Count && trails[ends[i].Trail].Entity == trail; i++)
            {
                if (ends[i].AtStart)
                    topHost = trails[ends[i].Host].Entity;
                else
                    bottomHost = trails[ends[i].Host].Entity;
            }
        }

        /// <summary>The loose ends of the trails linked to <paramref name="gate"/> (the band's row): how many, and the first in Trails() order.</summary>
        internal int LooseEndsOfGate(Entity gate, out LooseEndRow first)
        {
            first = default;
            int total = 0;
            if (gate == Entity.Null)
                return 0;
            IReadOnlyList<LooseJoin> ends = LooseEnds();
            IReadOnlyList<Entry> trails = Trails();
            foreach (LooseJoin j in ends)
            {
                if (trails[j.Trail].Gate != gate)
                    continue;
                if (total++ == 0)
                    first = new LooseEndRow { Trail = trails[j.Trail].Entity, Host = trails[j.Host].Entity, Top = j.AtStart };
            }
            return total;
        }

        /// <summary>Do skiers get through at an end of the join inputs' trails (SkiLinkRules.Passes on today's stations and terrain)? After
        /// JoinInputs.</summary>
        private System.Func<TrailShape, int, bool, bool> SkiersPass()
        {
            LiftStations(m_LinkTops, m_LinkBases);
            var link = new SkiLinkInputs { Trails = m_JoinShapes, Kinds = m_JoinKinds, Boxes = TrailBox.Of(m_JoinShapes), LiftTops = m_LinkTops, LiftBases = m_LinkBases, GroundY = GroundY() };
            return (s, i, atStart) => SkiLinkRules.Passes(s, i, atStart, link);
        }

        /// <summary>Trails() as the join rules read it: shapes, kinds, groups (m_Source, else m_Link, else the trail: one old run's
        /// network is one group) and the lift stations.</summary>
        private IReadOnlyList<Entry> JoinInputs()
        {
            IReadOnlyList<Entry> trails = Trails();
            m_JoinShapes.Clear();
            m_JoinKinds.Clear();
            m_JoinGroups.Clear();
            foreach (Entry t in trails)
            {
                m_JoinShapes.Add(t.Shape);
                m_JoinKinds.Add(t.Trail.m_Kind);
                Entity g = t.Trail.m_Source != Entity.Null ? t.Trail.m_Source : t.Trail.m_Link != Entity.Null ? t.Trail.m_Link : t.Entity;
                m_JoinGroups.Add(((long)g.Index << 32) | (uint)g.Version);
            }
            LiftStations(m_JoinTops, m_JoinBottoms);
            return trails;
        }

        private int LiftCensusRevision()
        {
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            return m_LiftCensus != null && m_LiftCensus.IsArmed ? m_LiftCensus.Revision : int.MinValue + 1;
        }

        private int BuildingLotsRevision()
        {
            if (m_LotSource == null)
                m_LotSource = World.GetExistingSystemManaged<SkiResortAttractivenessSystem>();
            return m_LotSource != null ? m_LotSource.BuildingLotsRevision : -2;
        }

        private static string EndsText(EndJoin j) => j.Both ? "top and bottom" : j.AtStart ? "top" : "bottom";

        // ------------------------------------------------------------------------------------------------------------ Connect's refusal

        /// <summary>Why the last Connect left an end of a trail or cat track as it was: the hub's row shows it. It holds until the next edit of any
        /// trail (Version) or a change of the city limits (LandRevision), as the reason can be gone then.</summary>
        internal struct EndJoinRefusal
        {
            public Entity Trail;
            public bool Partly;   // the other end was connected
            public bool Ground;   // not a Connect: the trail was not graded to a road (TrailSystem.Ground.cs)
            public GradeMsg Why;
            public int Version, Land;
        }

        private EndJoinRefusal m_JoinRefusal;
        internal EndJoinRefusal JoinRefusal =>
            m_JoinRefusal.Trail != Entity.Null && m_JoinRefusal.Version == Version && m_JoinRefusal.Land == LandRevision ? m_JoinRefusal : default;

        private void SetJoinRefusal(Entity e, GradeMsg why, bool partly, bool ground = false) =>
            m_JoinRefusal = new EndJoinRefusal { Trail = e, Partly = partly, Ground = ground, Why = why, Version = Version, Land = LandRevision };

        // ------------------------------------------------------------------------------------------------------------ requests

        /// <summary>Queues a new trail with the joins its preview showed (applied on the create's undo step).</summary>
        internal void RequestCreate(TrailShape shape, byte kind, int flags, string source, List<EndJoin> joins) =>
            m_Requests.Add(new Request { Op = Op.Create, Shape = shape, Kind = kind, Flags = flags, Source = source, Joins = joins });

        /// <summary>Queues the hub's Connect: every loose end of <paramref name="trail"/> that another trail can take, one undo step.</summary>
        internal void RequestJoinLooseEnds(Entity trail, string source) =>
            m_Requests.Add(new Request { Op = Op.JoinEnds, Target = trail, Source = source });

        // ------------------------------------------------------------------------------------------------------------ apply

        /// <summary>The previewed joins of a create, on its undo step (the last one, pushed by Create). A join whose trail is gone or changed
        /// since the preview is skipped with a line.</summary>
        private void ApplyCreateJoins(Entity made, List<EndJoin> joins, string source)
        {
            if (made == Entity.Null || joins == null || joins.Count == 0 || m_Undo.Count == 0)
                return;
            UndoStep step = m_Undo[m_Undo.Count - 1];
            step.Joins = true;   // the undo deletes the new trail and restores these in place (no piece keeper)
            int done = 0;
            foreach (EndJoin j in joins)
            {
                if (!IsLiveTrail(j.Trail) || !TrailJoinRules.Same(ShapeOf(j.Trail), j.Base))
                {
                    Mod.Log.Info($"{Tag} [join] {SkiLog.Ent(j.Trail)}'s {EndsText(j)}: the trail changed since the preview, not joined ({source})");
                    continue;
                }
                if (JoinShape(j.Trail, j.Shape, step, $"join {EndsText(j)} onto {SkiLog.Ent(made)}", source))
                    done++;
            }
            if (done > 0)
            {
                Version++;
                Mod.Log.Info($"{Tag} [join] {done} loose end(s) joined onto the new trail {SkiLog.Ent(made)}; Ctrl+Z takes them back with it ({source})");
            }
        }

        /// <summary>Connect: the trail's loose ends now (TrailJoinRules.LooseEndsOf, chained), one undo step. An end that would leave the city stays
        /// loose. A cat track: JoinTrackEnds.</summary>
        private void JoinLooseEnds(Entity e, string source)
        {
            if (!IsLiveTrail(e))
            {
                Refuse("NOTHING", 0, $"[join] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            IReadOnlyList<Entry> trails = JoinInputs();
            int i = IndexOf(e);
            BuildingLotsRevision();   // finds the building source
            var found = new List<LooseJoin>();
            CityLand land = Land();
            bool outside = false;
            System.Func<int, TrailShape, bool> leaves = null;
            if (land != null && i >= 0 && m_JoinKinds[i] != TrailRules.TrailCatTrack)
                leaves = (k, s) =>
                {
                    bool r = CityLand.Refusal(land, s, trails[k].Shape) != null;
                    outside |= r;
                    return r;
                };
            int n = i < 0 ? 0 : TrailJoinRules.LooseEndsOf(i, m_JoinShapes, m_JoinKinds, m_JoinGroups, m_JoinTops, m_JoinBottoms,
                                                            new List<TrailShape>(), new List<int>(), found, true, buildings: m_LotSource?.BuildingLots, refused: leaves, passes: SkiersPass());
            if (n > 0 && m_JoinKinds[i] == TrailRules.TrailCatTrack)
            {
                JoinTrackEnds(e, found, trails, source);   // TrailSystem.TrackEarth.cs
                return;
            }
            if (n == 0)
            {
                SetJoinRefusal(e, outside ? GradeGuards.Reason(GradeGuardKind.CityLimits) : GradeMsg.Of("JOIN_NONE"), false);
                if (outside)
                    Refuse(CityLand.RefuseTrail, 0, $"[join] {SkiLog.Ent(e)}: the way there leaves the city limits", source);
                else
                    Refuse("REFUSE_JOIN", 0, $"[join] {SkiLog.Ent(e)} has no loose end another trail can take", source);
                return;
            }
            var step = new UndoStep { What = "join loose end" };
            TrailShape last = found[found.Count - 1].Shape;   // chained: the last join holds every bend
            string hosts = "";
            foreach (LooseJoin j in found)
                hosts += (hosts.Length > 0 ? ", " : "") + JoinText(j, trails);
            if (!JoinShape(e, last, step, "join loose end", source))
            {
                SetJoinRefusal(e, GradeMsg.Of("JOIN_SHAPE"), false);
                Refuse("REFUSE_SHAPE", 0, $"[join] {SkiLog.Ent(e)}: the joined shape was not written", source);
                return;
            }
            PushUndo(step);
            Version++;
            m_JoinRefusal = default;
            Notice("JOINED_FREE", 0);
            Mod.Log.Info($"{Tag} [join] {SkiLog.Ent(e)}: {hosts}; free, one undo step{(outside ? "; the other end stays loose: the way there leaves the city limits" : "")} ({source})");
            if (outside)
                SetJoinRefusal(e, GradeGuards.Reason(GradeGuardKind.CityLimits), true);
        }

        private static string JoinText(LooseJoin j, IReadOnlyList<Entry> trails) =>
            $"{(j.AtStart ? "top" : "bottom")} onto {SkiLog.Ent(trails[j.Host].Entity)} ({j.Snap.DistanceM:F1} m, {j.Snap.Kind})";

        /// <summary>Writes a joined shape into a trail and records its snapshot on <paramref name="step"/>: m_Paid and the band pin kept, the
        /// park features spread over the new shape (a dropped one refunded on the step), the hazard span clipped, the gained ground's trees felled.
        /// <paramref name="graded"/>: the ground of the moved stretch is graded for it. A cat track never moves without that.</summary>
        private bool JoinShape(Entity e, TrailShape shape, UndoStep step, string what, string source, bool graded = false)
        {
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            if (!(graded ? TrailJoinRules.Connects(t.m_Kind) : TrailJoinRules.JoinsAtBuild(t.m_Kind)) || shape == null || shape.Count < 2)
                return false;
            FeatureSpread fs = SpreadFeatures(FeaturesOf(e), t.m_Flags, shape);
            int geometry = TerrainParkRules.GeometryPaid(t.m_Paid, fs?.BeforePaid ?? 0);
            Snapshot snap = Take(e, true);   // with its snow: the undo lays it back as it was
            t = snap.Trail;                  // its open bit as Take read it
            WritePoints(e, shape, snap.Points);
            EntityManager.SetComponentData(e, PieceValue(t, geometry, fs, 0, false));
            int dropRefund = fs?.DroppedRefund ?? 0;
            if (fs != null)
                WriteFeatures(e, fs.Kept[0]);
            AddMoney(dropRefund);
            step.Charged += TrailRules.ChargedForRefund(dropRefund);
            step.Costs.Add(TrailRules.ChargedForRefund(dropRefund));   // beside Changed: a host that is gone at the undo charges nothing back
            ReshapeHazard(e, snap, shape);
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            Version++;   // Trails() reads the new shape from here on (the tree pass reads the other glades through it)
            if (TrailTreeRules.EditFells(IsGladeTrail(e)))
                FellTreesIn(e, shape, RunSourceRules.TrailRing(ShapeOf(snap.Points)), what + " " + source, step);
            DropNotice(fs);
            Mod.Log.Info($"{Tag} [{what}] {SkiLog.Ent(e)}: {snap.Points.Length} -> {shape.Count} points, m_Paid {t.m_Paid} kept{SpreadLine(fs)} ({source})");
            return true;
        }
    }
}
