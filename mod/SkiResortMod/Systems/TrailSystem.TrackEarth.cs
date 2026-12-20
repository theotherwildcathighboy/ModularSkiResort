// The cat track grade, the engine door of the trail tool's Cat track mode (gate TRAILTERRAIN: the only file that names TrackBed).
// Create in Cat track mode queues every pending piece in one request (RequestCatTracks). ApplyCatTracks, at PostTool:
//   1. the trail rules of each piece and the money for all of them: a refusal changes nothing;
//   2. a dry pass in join order: each piece re-rastered on the base map as it will be after the earlier pieces' writes, every guard.
//      Any refusal: nothing is written;
//   3. the writes in join order, each verified. A failed write puts that piece's pre-image back and stops: the pieces written before it
//      get their trails (no graded ground without a trail);
//   4. the terrain epoch once, then a trail per piece (fee, one undo step each, its trees felled, its joins), as in Trail mode.
// The ground stays graded after an undo or a delete (no terrain undo). The tool's preview reads the same obstacles and inputs here.
// Logs: one "[track]" line per apply and per refusal.
// Engine notes: EngineNotes/TrailSystem.TrackEarth.md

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

        /// <summary>Queues a graded create of <paramref name="pieces"/>, in this order (the join order), at the next PostTool.</summary>
        internal void RequestCatTracks(List<TrackPiece> pieces, string source) =>
            m_Requests.Add(new Request { Op = Op.CatTracks, Tracks = pieces, Source = source });

        private void ApplyCatTracks(List<TrackPiece> pieces, string source)
        {
            int n = pieces?.Count ?? 0;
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
                    TrackLine($"REFUSED, piece {k + 1}/{n}: {why} ({s?.Count ?? 0} points); nothing graded", source);
                    return;
                }
                total += math.max(0, TrailRules.Fee(TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, TrailRules.AreaM2(s)));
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
            var plans = new List<TrackBed.Plan>(n);
            for (int k = 0; k < n; k++)
            {
                TrackPiece t = pieces[k];
                TrackBed.Plan plan = bed.PlanOn(map, t.Path, t.Prof, t.Params, plans, this, $"piece {k + 1}/{n}");
                if (!plan.Refusal.IsEmpty)
                {
                    SayGrade(plan.Refusal);
                    TrackLine($"REFUSED in the dry pass: {plan.Line}; nothing graded", source);
                    return;
                }
                plans.Add(plan);
            }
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
            }
            if (texels > 0)
                bed.NoteChanged($"cat track grade ({written} piece(s))");
            for (int k = 0; k < written; k++)
            {
                TrackPiece t = pieces[k];
                Entity made = Create(t.Shape, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, $"cat track {k + 1}/{n} ({source})", true);
                if (made == Entity.Null)
                    continue;
                FellTreesIn(made, t.Shape, null, "cat track " + source);   // the one tree rule (TrailSystem.Trees.cs)
                ApplyCreateJoins(made, t.Joins, source);
            }
            TracksGraded += written;
            if (failed)
                SayGrade(GradeMsg.Of("WRITE_FAILED"));
            var lines = new System.Text.StringBuilder();
            for (int k = 0; k < plans.Count; k++)
                lines.Append(k == 0 ? "" : " | ").Append(plans[k].Line);
            TrackLine($"{(failed ? "PARTLY GRADED" : "GRADED")}: {written}/{n} piece(s), {texels} texel(s) written, fee {fee}; {lines}", source);
        }

        private void TrackLine(string line, string source)
        {
            LastTrackLine = line;
            Mod.Log.Info($"{Tag} [track] {line} ({source})");
        }
    }
}
