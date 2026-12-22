// The cat track grade's apply, the terrain door of the trail tool's Cat track mode (gate TRAILTERRAIN: the only file that names TrackBed).
// ApplyCatTracks (PostTool, one request with every pending piece in join order):
//   1. the trail rules and the money of all pieces, then a dry pass: each piece re-rastered on the map after the earlier writes, every
//      guard. Any refusal: nothing is written.
//   2. the writes in join order, each verified. A failed write puts its pre-image back and stops. Earlier pieces get trails, the tool
//      keeps the others pending (LastCatTracks, CatTrackModeRules.AfterCreate).
//   3. the terrain epoch once, then a trail per written piece (fee, undo step, trees felled, joins). The ground stays graded on undo.
// Logs: one "[track]" line per apply and per refusal. Engine notes: EngineNotes/TrailSystem.TrackEarth.md

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        private const int GradeNoticeFrames = 240;

        /// <summary>One pending piece of a Create in Cat track mode: the built trail's shape (one width) and its solved grade.</summary>
        internal sealed class TrackPiece
        {
            public TrailShape Shape;
            public GradePath Path;
            public GradeProfile Prof;
            public GradeParams Params;
            public List<EndJoin> Joins;
        }

        private TrackBed m_TrackBed;
        private TrackBed Bed => m_TrackBed ?? (m_TrackBed = new TrackBed(World, m_Terrain));

        /// <summary>The last grade refusal or result for the tool's notice line (a LocaleEN key SkiResort.CatTrack.*), and its frame.</summary>
        internal GradeMsg GradeNotice { get; private set; }
        internal int GradeNoticeFrame { get; private set; } = -100000;
        internal GradeMsg FreshGradeNotice => UnityEngine.Time.frameCount - GradeNoticeFrame <= GradeNoticeFrames ? GradeNotice : GradeMsg.Empty;

        /// <summary>Cat tracks graded this load and the last apply's line (dev / bridge).</summary>
        internal int TracksGraded;
        internal string LastTrackLine = "-";

        private void TrackEarthOnLoad()
        {
            m_TrackBed?.ResetGate();
            GradeNotice = GradeMsg.Empty;
            GradeNoticeFrame = -100000;
        }

        internal void SayGrade(GradeMsg msg)
        {
            GradeNotice = msg;
            GradeNoticeFrame = UnityEngine.Time.frameCount;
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
                string why = TrailRules.Refusal(s, MajorRoads(true));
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
                FellTreesIn(made, t.Shape, null, "cat track " + source);   // the one tree rule (TrailSystem.Trees.cs)
                ApplyCreateJoins(made, t.Joins, source);
            }
            double trailsMs = sw.Elapsed.TotalMilliseconds;
            TracksGraded += written;
            if (failed)
                SayGrade(GradeMsg.Of("WRITE_FAILED"));
            string phases = string.Format(System.Globalization.CultureInfo.InvariantCulture, "ms dry pass {0:F1}, writes {1:F1}, trails {2:F1}", dryMs,
                writeMs - dryMs, trailsMs - writeMs);
            var lines = new System.Text.StringBuilder();
            for (int k = 0; k < plans.Count; k++)
                lines.Append(k == 0 ? "" : " | ").Append(plans[k].Line);
            TrackLine($"{(failed ? "PARTLY GRADED" : "GRADED")}: {written}/{n} piece(s), {texels} texel(s) written, fee {fee}; {phases}; {lines}", source);
        }

        private void TrackLine(string line, string source)
        {
            LastTrackLine = line;
            Mod.Log.Info($"{Tag} [track] {line} ({source})");
        }
    }
}
