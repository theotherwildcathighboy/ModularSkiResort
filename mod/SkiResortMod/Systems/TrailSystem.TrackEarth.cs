// The cat track grade's apply, the terrain door of the trail tool's Cat track mode (gate TRAILTERRAIN: the only file that names TrackBed).
// ApplyCatTracks (PostTool, one request with every pending piece in join order):
// trail rules and money, a dry pass with every guard (any refusal: nothing is written), the verified writes, then a trail per written piece.
// The undo of a created track takes its ground back. A failed write stops; the tool keeps the pieces not built (LastCatTracks).
// JoinTrackEnds (PostTool, the hub's Connect): each loose end of a cat track bends onto its host and only the bent stretch is graded. An end
// that cannot be graded stays and says why (JoinRefusal, the trail's row in the hub). One undo step takes the shape and the ground back.
// WriteRoad (PostTool): a built trail graded along its own line, for TrailSystem.Ground.cs. RegradeInputOf, WriteRegrade: TrailSystem.Regrade.cs.
// Logs: one "[track]" line per apply and per refusal. Engine notes: EngineNotes/TrailSystem.TrackEarth.md

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>One pending piece of a Create in Cat track mode: the built trail's shape (one width) and its solved grade.</summary>
        internal sealed class TrackPiece
        {
            public TrailShape Shape;
            public GradePath Path;
            public GradeProfile Prof;
            public GradeParams Params;
            public List<EndJoin> Joins;
            /// <summary>The climb warning of the preview (empty: none).</summary>
            public GradeMsg Climb;
        }

        private TrackBed m_TrackBed;
        private TrackBed Bed => m_TrackBed ?? (m_TrackBed = new TrackBed(World, m_Terrain));

        /// <summary>The last grade refusal or result for the tool's notice line (a LocaleEN key SkiResort.CatTrack.*), its frame and its time.</summary>
        internal GradeMsg GradeNotice { get; private set; }
        internal int GradeNoticeFrame { get; private set; } = -100000;
        private float m_GradeNoticeAt = float.NegativeInfinity;
        internal GradeMsg FreshGradeNotice => NoticeTime.Shows(UnityEngine.Time.unscaledTime, m_GradeNoticeAt, NoticeTime.ShortS) ? GradeNotice : GradeMsg.Empty;

        /// <summary>Cat tracks graded this load and the last apply's line (dev / bridge).</summary>
        internal int TracksGraded;
        internal string LastTrackLine = "-";

        private void TrackEarthOnLoad()
        {
            m_JoinRefusal = default;
            m_Climbs.Clear();
            m_TrackBed?.ResetGate();
            GradeNotice = GradeMsg.Empty;
            GradeNoticeFrame = -100000;
            m_GradeNoticeAt = float.NegativeInfinity;
        }

        internal void SayGrade(GradeMsg msg)
        {
            GradeNotice = msg;
            GradeNoticeFrame = UnityEngine.Time.frameCount;
            m_GradeNoticeAt = UnityEngine.Time.unscaledTime;
        }

        // ---- climbs on foot of the built trails and tracks (the hub's trail row)

        private struct ClimbMemo
        {
            public TrailShape Shape;
            public int Terrain, Lifts, Kind, Meters;
        }

        private readonly Dictionary<Entity, ClimbMemo> m_Climbs = new Dictionary<Entity, ClimbMemo>();

        /// <summary>The climb on foot of a shape on the ground as it is, and its warning.</summary>
        private TrackClimb ClimbOnGround(TrailShape shape, byte kind, ClimbHelp help, out GradeMsg msg)
        {
            GradePath path = GradePath.Build(CatTrackModeRules.PathPoints(shape), new GradeParams().SampleStepM);
            TrackClimb c = TrackClimbRules.OnGround(path, HeightFunc(), TrackClimbRules.SpeedCap(kind == TrailRules.TrailCatTrack), help.Lifts, out float[] y);
            msg = TrackClimbRules.Msg(c, path, y, help);
            return c;
        }

        private readonly List<float4> m_LiftWays = new List<float4>();
        private int m_LiftWaysRevision = int.MinValue;
        private SkiResortHubUISystem m_HubItems;

        /// <summary>Reads m_LiftWays again when a lift changed.</summary>
        private void RefreshLiftWays()
        {
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            int revision = m_LiftCensus != null && m_LiftCensus.IsArmed ? m_LiftCensus.Revision : -1;
            if (revision == m_LiftWaysRevision)
                return;
            m_LiftWaysRevision = revision;
            m_LiftWays.Clear();
            if (revision >= 0)
                m_LiftCensus.LiftWays(m_LiftWays);
        }

        /// <summary>What can carry skiers up a climb now: the finished lifts, and a T-bar when the Lifts tab offers it.</summary>
        internal ClimbHelp ClimbHelpNow()
        {
            RefreshLiftWays();
            m_HubItems = m_HubItems ?? World.GetExistingSystemManaged<SkiResortHubUISystem>();
            return new ClimbHelp { Height = GroundY(), Lifts = m_LiftWays, TBar = m_HubItems != null && m_HubItems.OffersLift("tbar") };
        }

        /// <summary>The climb notice of a build. A build without a climb takes back the one of the build before.</summary>
        private void SayClimb(GradeMsg climb)
        {
            if (!climb.IsEmpty)
                SayGrade(climb);
            else if (TrackClimbRules.IsClimb(GradeNotice) && GradeNoticeFrame != UnityEngine.Time.frameCount)
                SayGrade(GradeMsg.Empty);
        }

        /// <summary>The height skiers climb on foot on a built trail or cat track (whole meters), 0 = none, or a bowl. The ground is read only
        /// when the trail, the terrain (TerrainKey) or a lift changed.</summary>
        internal int ClimbMetersOf(Entity trail)
        {
            int i = IndexOf(trail);
            if (i < 0)
                return 0;
            byte kind = Trails()[i].Trail.m_Kind;
            if (kind != TrailRules.TrailGroomed && kind != TrailRules.TrailNatural && kind != TrailRules.TrailCatTrack)
                return 0;
            TrailShape shape = Trails()[i].Shape;
            int terrain = TerrainKey;
            RefreshLiftWays();
            if (m_Climbs.TryGetValue(trail, out ClimbMemo memo) && memo.Terrain == terrain && memo.Lifts == m_LiftWaysRevision && memo.Kind == kind && TrailJoinRules.Same(memo.Shape, shape))
                return memo.Meters;
            TrackClimb c = ClimbOnGround(shape, kind, ClimbHelpNow(), out GradeMsg _);
            memo = new ClimbMemo { Shape = shape, Terrain = terrain, Lifts = m_LiftWaysRevision, Kind = kind, Meters = c.Warn ? DisplayUnits.Whole(c.ClimbM) : 0 };
            m_Climbs[trail] = memo;
            return memo.Meters;
        }

        // ---- the tool's preview: reads only

        internal bool TrackMap(out GradeMap map, out string gate) => Bed.TryMap(out map, out gate);

        internal GradeObstacles TrackObstacles(GradeMap map, int4 rect) => Bed.Obstacles(map, rect, this);

        internal bool TrackSolveInput(GradeMap map, GradePath path, float[] ground, GradeParams p, int4 rect, float reach, GradeObstacles obs, bool snapshot,
                                      out GradeSolveInput input, out GradeSnapshotProbe probe) =>
            Bed.TryInput(map, path, ground, p, rect, reach, obs, snapshot, out input, out probe);

        // ---- Create

        private int m_CatTracksSeq;

        /// <summary>The last graded create's report (the tool keeps the pieces not built, CatTrackModeRules.AfterCreate).</summary>
        internal CatTracksResult LastCatTracks { get; private set; } = new CatTracksResult { Seq = -1, Failed = -1 };

        /// <summary>The flags the next graded create builds with (the tool sets them before RequestCatTracks: two-way, and snowmaking by the
        /// dock's check). The request takes them when it is queued.</summary>
        internal int CatTrackFlags = TrailRules.FlagTwoWay;

        /// <summary>Queues a graded create of <paramref name="pieces"/>, in this order (the join order), at the next PostTool. Returns its
        /// sequence number: LastCatTracks carries it once the apply ran.</summary>
        internal int RequestCatTracks(List<TrackPiece> pieces, string source)
        {
            int seq = ++m_CatTracksSeq;
            m_Requests.Add(new Request { Op = Op.CatTracks, Tracks = pieces, Index = seq, Flags = CatTrackFlags, Source = source });
            return seq;
        }

        private void ApplyCatTracks(List<TrackPiece> pieces, int seq, int flags, string source)
        {
            int n = pieces?.Count ?? 0;
            LastCatTracks = new CatTracksResult { Seq = seq, Built = 0, Failed = -1 };   // an exception below: nothing built, every piece kept
            if (n == 0)
                return;
            long total = 0;
            for (int k = 0; k < n; k++)
            {
                TrailShape s = pieces[k].Shape;
                string why = TrailRules.Refusal(s, MajorRoads(true)) ?? CityLand.Refusal(Land(), s);
                if (why != null)
                {
                    Notice(why, 0);
                    LastCatTracks = new CatTracksResult { Seq = seq, Built = 0, Failed = k };
                    TrackLine($"REFUSED, piece {k + 1}/{n}: {why} ({s?.Count ?? 0} points); nothing graded", source);
                    return;
                }
                total += math.max(0, TrailRules.Fee(TrailRules.TrailCatTrack, flags, TrailRules.AreaM2(s)));
            }
            int fee = total > int.MaxValue ? int.MaxValue : (int)total;
            if (!TrailRules.CanPay(CityMoney, fee))
            {
                Notice("REFUSE_MONEY", fee);
                TrackLine($"REFUSED: {n} piece(s) cost {fee}, the city has {CityMoney}; nothing graded", source);
                return;
            }
            TrackBed bed = Bed;
            if (!bed.TryMap(out GradeMap map, out string gate))
            {
                SayGrade(GradeMsg.Of("NO_GRADING"));
                TrackLine($"REFUSED: heightmap gate: {gate}; nothing graded", source);
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();   // phase times for the GRADED line (a Create's frame, check b10)
            var plans = new List<TrackBed.Plan>(n);
            for (int k = 0; k < n; k++)
            {
                TrackPiece t = pieces[k];
                TrackBed.Plan plan = bed.PlanOn(map, t.Path, t.Prof, t.Params, plans, this, $"piece {k + 1}/{n}");
                if (!plan.Refusal.IsEmpty)
                {
                    SayGrade(plan.Refusal);
                    LastCatTracks = new CatTracksResult { Seq = seq, Built = 0, Failed = k };
                    TrackLine($"REFUSED in the dry pass: {plan.Line}; nothing graded", source);
                    return;
                }
                plans.Add(plan);
            }
            double dryMs = sw.Elapsed.TotalMilliseconds;
            int written = 0, texels = 0;
            bool failed = false;
            for (int k = 0; k < n; k++)
            {
                if (!bed.Write(map, plans[k], $"cat track {k + 1}/{n}"))
                {
                    failed = true;
                    break;
                }
                written++;
                texels += plans[k].Changed;
                LastCatTracks = new CatTracksResult { Seq = seq, Built = written, Failed = -1 };
            }
            LastCatTracks = new CatTracksResult { Seq = seq, Built = written, Failed = failed ? written : -1 };
            double writeMs = sw.Elapsed.TotalMilliseconds;
            if (texels > 0)
                bed.NoteChanged($"cat track grade ({written} piece(s))");
            for (int k = 0; k < written; k++)
            {
                TrackPiece t = pieces[k];
                Entity made = Create(t.Shape, TrailRules.TrailCatTrack, flags, $"cat track {k + 1}/{n} ({source})", true);
                if (made == Entity.Null)
                    continue;
                UndoStep step = m_Undo[m_Undo.Count - 1];   // Create pushed it: the undo takes this piece's ground and trees back
                if (plans[k].Changed > 0)
                    step.Ground.Add(new GroundPatch { Rect = plans[k].Rect, Pre = plans[k].Pre, After = plans[k].After });
                FellTreesIn(made, t.Shape, null, "cat track " + source, step);   // the one tree rule (TrailSystem.Trees.cs)
                ApplyCreateJoins(made, t.Joins, source);
            }
            double trailsMs = sw.Elapsed.TotalMilliseconds;
            TracksGraded += written;
            if (written > 0)
                Notice("BUILT_TRACK", fee);   // no rating: Create rates the ground as it was before the grading
            GradeMsg climb = GradeMsg.Empty;   // a stroke built on release never showed its plan: the warning comes with the built note
            for (int k = 0; k < written && climb.IsEmpty; k++)
                climb = TrackClimbRules.Built(pieces[k].Climb);
            if (failed)
                SayGrade(GradeMsg.Of("WRITE_FAILED"));
            else
                SayClimb(climb);
            string phases = string.Format(System.Globalization.CultureInfo.InvariantCulture, "ms dry pass {0:F1}, writes {1:F1}, trails {2:F1}", dryMs,
                writeMs - dryMs, trailsMs - writeMs);
            var lines = new System.Text.StringBuilder();
            for (int k = 0; k < plans.Count; k++)
                lines.Append(k == 0 ? "" : " | ").Append(plans[k].Line);
            TrackLine($"{(failed ? "PARTLY GRADED" : "GRADED")}: {written}/{n} piece(s), {texels} texel(s) written, fee {fee}; {phases}; {lines}", source);
        }

        // ---- Connect

        /// <summary>One joined end ready to write: the track's shape with it (and the ends before it), and the grade of its stretch.</summary>
        private sealed class TrackEnd
        {
            public LooseJoin Join;
            public TrailShape Shape;
            public int Seam;
            public TrackBed.Plan Plan;
        }

        /// <summary>Connect on a cat track: <paramref name="ends"/> (its loose ends, top first) bent onto their hosts, only the bent stretches
        /// graded. Every end is planned before the first write.</summary>
        private void JoinTrackEnds(Entity e, List<LooseJoin> ends, IReadOnlyList<Entry> trails, string source)
        {
            TrailShape old = ShapeOf(e);
            var plans = new List<TrackEnd>(2);
            GradeMsg why = GradeMsg.Empty;
            string left = "";
            TrackBed bed = Bed;
            if (!bed.TryMap(out GradeMap map, out string gate))
            {
                RefuseJoin(e, GradeMsg.Of("NO_GRADING"), false, "heightmap gate: " + gate, source);
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (LooseJoin j in ends)
            {
                TrailShape from = plans.Count > 0 ? plans[plans.Count - 1].Shape : old;
                var end = new TrackEnd { Join = j, Shape = TrailEditRules.BendEnd(from, j.AtStart, j.Snap.Pos) };
                end.Seam = TrailEndRules.Seam(from, end.Shape, j.AtStart);
                string refused;
                string key = TrailRules.Refusal(end.Shape, MajorRoads(true), old) ?? CityLand.Refusal(Land(), end.Shape, old);
                if (key != null)
                {
                    why = key == "REFUSE_HIGHWAY" ? GradeMsg.Of("JOIN_HIGHWAY")
                        : key == CityLand.RefuseTrail ? GradeGuards.Reason(GradeGuardKind.CityLimits) : GradeMsg.Of("JOIN_SHAPE");
                    refused = key;
                }
                else if (end.Seam < 0 || (plans.Count > 0 && end.Seam < plans[plans.Count - 1].Seam))
                    refused = "its stretch reaches the other end's: a second Connect joins it";   // a short track: one end at a time
                else
                {
                    end.Plan = PlanTrackEnd(bed, map, e, end, plans);
                    refused = end.Plan.Refusal.IsEmpty ? null : end.Plan.Line;
                    if (refused != null)
                        why = end.Plan.Refusal;
                }
                if (refused == null)
                    plans.Add(end);
                else
                    left += $"; {JoinText(j, trails)} NOT joined: {refused}";
            }
            double planMs = sw.Elapsed.TotalMilliseconds;
            var step = new UndoStep { What = "connect cat track" };
            int written = 0, texels = 0;
            string done = "";
            foreach (TrackEnd end in plans)
            {
                if (!bed.Write(map, end.Plan, "connect " + (end.Join.AtStart ? "top" : "bottom")))
                {
                    why = GradeMsg.Of("WRITE_FAILED");
                    left += $"; {JoinText(end.Join, trails)} NOT joined: the write failed";
                    break;
                }
                if (end.Plan.Changed > 0)
                    step.Ground.Add(new GroundPatch { Rect = end.Plan.Rect, Pre = end.Plan.Pre, After = end.Plan.After });
                written++;
                texels += end.Plan.Changed;
                done += $"{(done.Length > 0 ? ", " : "")}{JoinText(end.Join, trails)}: {end.Plan.Line}";
            }
            if (texels > 0)
                bed.NoteChanged("cat track connect");
            if (written == 0)
            {
                RefuseJoin(e, why, false, left.TrimStart(';', ' '), source);
                return;
            }
            if (!JoinShape(e, plans[written - 1].Shape, step, "connect cat track", source, true))
            {
                TakeGroundBack(step, source);
                RefuseJoin(e, GradeMsg.Of("WRITE_FAILED"), false, "the shape was not written", source);
                return;
            }
            PushUndo(step);
            Version++;
            m_JoinRefusal = default;
            Notice("JOINED_FREE", 0);
            TrackLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "CONNECTED {0}: {1}; {2} texel(s) written, free, one undo step; ms plan {3:F1}, total {4:F1}{5}",
                SkiLog.Ent(e), done, texels, planMs, sw.Elapsed.TotalMilliseconds, left), source);
            if (!why.IsEmpty)
                RefuseJoin(e, why, true, left.TrimStart(';', ' '), source);
        }

        /// <summary>The grade of one joined end's stretch, solved on the map now and planned after the ends before it. A refusal is in the
        /// plan (Refusal, Line).</summary>
        private TrackBed.Plan PlanTrackEnd(TrackBed bed, GradeMap map, Entity e, TrackEnd end, List<TrackEnd> before)
        {
            bool atStart = end.Join.AtStart;
            TrailShape s = end.Shape;
            string label = "connect " + (atStart ? "top" : "bottom");
            GradeParams p = TrackSettings();
            p.TopWidthM = s.Width[atStart ? 0 : s.Count - 1];
            p.Mode = GradeProfileMode.FollowGround;   // one straight ramp would miss the bed or the host
            var earlier = new List<TrackBed.Plan>(before.Count);
            foreach (TrackEnd b in before)
                earlier.Add(b.Plan);
            GradePath path = GradePath.Build(TrailEndRules.Side(s, end.Seam, atStart, true), p.SampleStepM);
            return SolvePlan(bed, map, path, p, e, label, earlier,
                             (rect, reach) => new GradeHold(path.Xz, TrailEndRules.Side(s, end.Seam, atStart, false), bed.CatTracks(map, rect, this, e), reach));
        }

        /// <summary>The grade of <paramref name="path"/> solved on the map now with every guard, planned after <paramref name="earlier"/>.
        /// <paramref name="self"/>: the trail being graded, no obstacle to itself. A refusal is in the plan (Refusal, Line).</summary>
        private TrackBed.Plan SolvePlan(TrackBed bed, GradeMap map, GradePath path, GradeParams p, Entity self, string label, List<TrackBed.Plan> earlier,
                                        System.Func<int4, float, GradeHold> holdOf)
        {
            TrackBed.Plan No(GradeMsg why, string line) => new TrackBed.Plan { Refusal = why, Line = label + ": " + line };
            if (path == null)
                return No(GradeGuards.Reason(GradeGuardKind.RunShape), "the stretch has no length");
            if (!GradeRaster.Bounds(map, path, null, p, out int4 rect, out float reach))
                return No(GradeGuards.Reason(GradeGuardKind.OffMap), "off the map");
            if (GradeRaster.TooLarge(rect))
                return No(GradeGuards.Reason(GradeGuardKind.TooLarge), $"the rect is {rect.z} x {rect.w} texels");
            GradeObstacles obs = bed.Obstacles(map, rect, this, self);
            GradeHold hold = holdOf?.Invoke(rect, reach);
            if (hold != null)
                obs.Runs.AddRange(hold.Corridors);
            if (!bed.TryInput(map, path, null, p, rect, reach, obs, false, out GradeSolveInput input, out GradeSnapshotProbe _))
                return No(GradeMsg.Of("TERRAIN_UNREAD"), "no terrain heights");
            input.Hold = hold;
            input.Ground = GradeInput.SolveGround(path, p, xz => input.Height(new float3(xz.x, 0f, xz.y)), GradeLots.Of(map, obs.Lots));
            GradeSolveResult solved = GradeSolver.Run(input);
            if (solved.Guard != GradeGuardKind.None)
                return No(GradeGuards.Reason(solved.Guard), $"guard {solved.Guard} at ({solved.GuardAt.x:F0}, {solved.GuardAt.y:F0})");
            if (!solved.Prof.Feasible)
                return No(GradeInput.SteepMsg(solved.Prof, solved.PlanParams), $"too steep over {path.LengthM:F0} m, {solved.Prof.ShortfallM:F0} m short");
            return bed.PlanOn(map, path, solved.Prof, solved.PlanParams, earlier, this, label, hold, self);
        }

        // ---- the Ground option of a built trail

        /// <summary>Grades the road along <paramref name="drawn"/> and writes it: its ground goes on <paramref name="step"/>, and
        /// <paramref name="shape"/> is the road's. Empty when written, else why not (nothing is written then).</summary>
        private GradeMsg WriteRoad(Entity e, TrailShape drawn, float widthM, bool digOnly, UndoStep step, out TrailShape shape, out string line)
        {
            shape = null;
            TrackBed bed = Bed;
            if (!bed.TryMap(out GradeMap map, out string gate))
            {
                line = "heightmap gate: " + gate;
                return GradeMsg.Of("NO_GRADING");
            }
            GradeParams p = TrackSettings();
            if (digOnly)
                p = GradeParams.SkiWay(p, widthM);
            else
                p.TopWidthM = widthM;
            GradePath path = GradePath.Build(CatTrackModeRules.PathPoints(drawn), p.SampleStepM);
            TrackBed.Plan plan = SolvePlan(bed, map, path, p, e, "graded road", null, null);
            line = plan.Line;
            if (!plan.Refusal.IsEmpty)
                return plan.Refusal;
            shape = TrailEditRules.FromLine(path.Xz, widthM);
            if (GradeRibbon.Build(path, 0.5f * widthM, out GradeRibbonFail _) == null || shape == null)
            {
                line += "; its edges touch";
                return GradeGuards.Reason(GradeGuardKind.RunShape);
            }
            if (!bed.Write(map, plan, "graded road"))
                return GradeMsg.Of("WRITE_FAILED");
            if (plan.Changed > 0)
            {
                step.Ground.Add(new GroundPatch { Rect = plan.Rect, Pre = plan.Pre, After = plan.After });
                bed.NoteChanged("graded road");
            }
            TracksGraded++;
            return GradeMsg.Empty;
        }

        // ---- a built trail regraded to an easier rating

        /// <summary>What the regrade of <paramref name="e"/> reads, for a worker. False: <paramref name="why"/> says it for the log.</summary>
        internal bool RegradeInputOf(Entity e, SlopeBand target, out RegradeInput input, out GradeSnapshotProbe probe, out string why)
        {
            input = null;
            probe = null;
            if (!Bed.TryMap(out GradeMap map, out why))
                return false;
            why = "off the map, too large or no terrain heights";
            return Bed.TryRegrade(map, ShapeOf(e), target, this, e, out input, out probe);
        }

        /// <summary>Writes a solved regrade of <paramref name="e"/>: its ground goes on <paramref name="step"/>. Empty when written, else why not (nothing is written then).
        /// <paramref name="blocked"/>: something was built there since the solve.</summary>
        private GradeMsg WriteRegrade(Entity e, GradeRaster solved, UndoStep step, out string line, out bool blocked)
        {
            blocked = false;
            if (!Bed.TryMap(out GradeMap map, out string gate))
            {
                line = "heightmap gate: " + gate;
                return GradeMsg.Of("NO_GRADING");
            }
            TrackBed.Plan plan = Bed.PlanOf(map, solved, this, e, "regrade");
            line = plan.Line;
            blocked = plan.Guard != GradeGuardKind.None;
            if (!plan.Refusal.IsEmpty)
                return plan.Refusal;
            if (!Bed.Write(map, plan, "regrade"))
                return GradeMsg.Of("WRITE_FAILED");
            step.Ground.Add(new GroundPatch { Rect = plan.Rect, Pre = plan.Pre, After = plan.After });
            Bed.NoteChanged("regrade");
            return GradeMsg.Empty;
        }

        private void RefuseJoin(Entity e, GradeMsg why, bool partly, string line, string source)
        {
            SetJoinRefusal(e, why.IsEmpty ? GradeMsg.Of("JOIN_SHAPE") : why, partly);   // TrailSystem.Joins.cs
            TrackLine($"{(partly ? "PARTLY CONNECTED" : "NOT CONNECTED")} {SkiLog.Ent(e)}: {line}", source);
        }

        /// <summary>The ground of an undone step back as it was before it (texels changed since keep theirs). False: the map refused it.</summary>
        private bool TakeGroundBack(UndoStep step, string source)
        {
            if (step.Ground.Count == 0 || Bed.TakeBack(step.Ground, step.What))
                return true;
            SayGrade(GradeMsg.Of("WRITE_FAILED"));
            Mod.Log.Warn($"{Tag} [undo] the {step.What} stays: its ground could not be written back, the step is kept ({source})");
            return false;
        }

        /// <summary>The settings' grade knobs (Options are in degrees; 14 = 25 %), at the default width.</summary>
        internal static GradeParams TrackSettings()
        {
            var p = new GradeParams();
            var s = Mod.Settings;
            if (s != null)
            {
                p.MaxGrade = DisplayUnits.CatTrackMaxGrade(s.CatTrackGradeMaxDeg);
                p.CutRun = math.clamp(s.CatTrackGradeCutRun, 1f, 3f);
                p.FillRun = math.clamp(s.CatTrackGradeFillRun, 1f, 4f);
                p.Mode = s.CatTrackGradeConstant ? GradeProfileMode.ConstantGrade : s.CatTrackSmoothRolls ? GradeProfileMode.SmoothRolls : GradeProfileMode.FollowGround;
            }
            return p;
        }

        private void TrackLine(string line, string source)
        {
            LastTrackLine = line;
            Mod.Log.Info($"{Tag} [track] {line} ({source})");
        }
    }
}
