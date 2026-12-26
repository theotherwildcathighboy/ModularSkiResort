// Quick runs tool (the Resort Planner): the build makes spine trails, not run areas.
//   * The plan's trails: for the published result, each run's trail shape (PlannerTrailRules.ShapeOf from the realizer's centerline and
//     half widths), kind and flags (the conversion's mapping), ends snapped like the trail tool's strokes (against the plan's other trails,
//     the live trails and the existing lift stations), an end that skiers could not pass joined onto the trail beside it
//     (PlannerTrailRules.JoinEnds), and the fee TrailSystem will charge (TrailRules.Fee on the shape). Computed once per published result
//     on the main thread (cheap: ~170 shapes); the totals, the pod rows and the money check read these fees, so the preview total is what
//     the build charges.
//   * The build: the enabled runs, cat tracks first, TrailChunkRuns per frame. Each is one TrailSystem.RequestPlanned (applied at PostTool:
//     the trail rules, the fee into m_Paid, the sign link, a name; no trail-tool undo step, no trail-tool notice). The frame after, the made
//     entities come back (TakePlanned, matched by tag = the build's tag base + the result index); a refused one (too short, the city ran out
//     of money) is counted and shown red like a refused area was. There is no Temp / validation step: a trail has no vanilla geometry, the
//     planner's own checks (obstacles, region, crossings) stand, as with the game checks off for areas.
//   * Trees: the wild trees inside each built trail's ring are felled (plain Deleted, the bulldozer's end state, the cat track tool's
//     ClearTrees idiom), and Quick runs filler trees with them. Glade and belt members of a run (SkiRunTreeMember) stay: they belong to a
//     glade. Owned trees (sub-objects) stay.
//     The felling is TrailSystem.FellTreesIn (TrailSystem.Trees.cs, rule TrailTreeRules), the one the trail tool and the dev command
//     use too; inside another live glade trail's ring nothing falls.
//   * Undo (the hub's): every trail of the batch through TrailSystem.RequestDeleteNoUndo (refund of m_Paid there, riders first), then
//     RequestStandTrees for the trees those trails felled, then the scan again as before. The batch ends with the tool session.

using System.Collections.Generic;
using System.Globalization;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class QuickRunsToolSystem
    {
        /// <summary>Trails queued per frame. A create is the trail rules, one ring rating and a name pick (well under a millisecond each);
        /// 6 keeps a 170-run plan at about 30 frames.</summary>
        internal const int TrailChunkRuns = 6;
        /// <summary>Frames to wait for TrailSystem's answer to a chunk (it answers the same frame at PostTool; a guard only).</summary>
        private const int TrailWaitFrames = 30;
        /// <summary>The tag stride between builds (a build has far fewer runs than this).</summary>
        private const int TrailTagStride = 1 << 16;

        private TrailSystem m_TrailSys;
        private TrailSystem TrailSys => m_TrailSys ?? (m_TrailSys = World.GetOrCreateSystemManaged<TrailSystem>());

        private AutoPlanResult m_PlanTrailsOf;                 // the result the arrays below were made for
        private TrailShape[] m_PlanShapes = new TrailShape[0];
        private byte[] m_PlanKinds = new byte[0];
        private int[] m_PlanFlags = new int[0];
        private int[] m_PlanFees = new int[0];
        private int m_PlanSnapped, m_PlanNoShape;
        private int m_TrailTag, m_TrailBuilds;                 // the tag base of the build in flight
        private int m_TrailRefused, m_TrailMissing, m_TreesFelled;
        private readonly List<TrailSystem.PlannedOut> m_TrailOut = new List<TrailSystem.PlannedOut>();

        /// <summary>The fee of each result run as a trail (-1 = no trail: it is not built).</summary>
        private int[] PlanFees()
        {
            EnsurePlanTrails();
            return m_PlanFees;
        }

        /// <summary>The planned run becomes a trail of its own. One that is too short, or part of another run's trail, counts nowhere.</summary>
        internal bool MakesTrail(int run)
        {
            EnsurePlanTrails();
            return run < m_PlanShapes.Length && m_PlanShapes[run] != null;
        }

        /// <summary>The plan's trail shapes for m_Published (file header). Recomputed only when the published result changed.</summary>
        private void EnsurePlanTrails()
        {
            AutoPlanResult r = m_Published;
            if (ReferenceEquals(r, m_PlanTrailsOf))
                return;
            m_PlanTrailsOf = r;
            int n = r?.Runs.Count ?? 0;
            var shapes = new TrailShape[n];
            m_PlanKinds = new byte[n];
            m_PlanFlags = new int[n];
            m_PlanFees = new int[n];
            m_PlanNoShape = 0;
            int parts = 0;
            for (int i = 0; i < n; i++)
            {
                shapes[i] = QuickRunsRules.TrailOf(r.Runs[i], out m_PlanKinds[i], out m_PlanFlags[i]);
                if (shapes[i] != null)
                    continue;
                if (r.Runs[i].PartOf >= 0)
                    parts++;
                else
                    m_PlanNoShape++;
            }
            var live = new List<TrailShape>();
            var liveKinds = new List<byte>();
            var tops = new List<float2>();
            var bottoms = new List<float2>();
            if (n > 0)
            {
                IReadOnlyList<TrailSystem.Entry> trails = TrailSys.Trails();
                for (int j = 0; j < trails.Count; j++)
                    if (trails[j].Trail.m_Kind != TrailRules.TrailBowl)
                    {
                        live.Add(trails[j].Shape);
                        liveKinds.Add(trails[j].Trail.m_Kind);
                    }
                TrailSys.LiftStations(tops, bottoms);
            }
            var list = new List<TrailShape>(shapes);
            IReadOnlyList<float2[]> roads = n > 0 ? TrailSys.MajorRoads() : null;
            CityLand land = n > 0 ? TrailSys.Land() : null;
            // what TrailSystem.Create will ask: a snap never makes a planned trail one that the build refuses
            System.Func<TrailShape, bool> refused = s => (TrailRules.Refusal(s, roads) ?? CityLand.Refusal(land, s)) != null;
            m_PlanSnapped = PlannerTrailRules.SnapEnds(list, live, tops, bottoms, refused);
            int joined = 0, loose = 0, rounded = 0;
            if (n > 0)
            {
                var link = new SkiLinkInputs { GroundY = TrailSys.GroundY() };
                var liftTops = new List<float3>();
                var liftBases = new List<float3>();
                TrailSys.LiftStations(liftTops, liftBases);
                foreach (PlanLift l in r.Resort?.Lifts ?? new PlanLift[0])
                {
                    liftTops.Add(l.Top);
                    liftBases.Add(l.Bottom);
                }
                link.LiftTops = liftTops;
                link.LiftBases = liftBases;
                AutoPlanInput input = m_Input;
                joined = PlannerTrailRules.JoinEnds(list, m_PlanKinds, live, liveKinds, link, refused, p => QuickRunsScanJob.Blocked(input, p), out loose);
                rounded = PlannerTrailRules.RoundCorners(list, m_PlanKinds, live, liveKinds, link, refused, p => QuickRunsScanJob.Blocked(input, p));
            }
            m_PlanShapes = list.ToArray();
            for (int i = 0; i < n; i++)
                m_PlanFees[i] = m_PlanShapes[i] == null ? -1 : PlannerTrailRules.FeeOf(m_PlanShapes[i], m_PlanKinds[i], m_PlanFlags[i]);
            if (n > 0)
                Mod.Log.Info($"QuickRuns [trails]: {n - m_PlanNoShape - parts} of {n} planned run(s) as trails ({parts} short piece(s) in a neighbor's trail, " +
                             $"{m_PlanNoShape} too short or without a centerline: not built), {m_PlanSnapped} end(s) snapped onto a trail or lift station, {joined} joined where skiers could not pass, {loose} left loose, {rounded} with a corner rounded ({live.Count} live trail(s), " +
                             $"{tops.Count} lift top(s))");
        }

        /// <summary>BuildFromTool's trail branch, after its checks (plan fresh, enabled runs, money for the trail fees and the lifts).</summary>
        private void BuildTrails(string why)
        {
            EnsurePlanTrails();
            AutoPlanResult r = m_Published;
            m_BuildQueue.Clear();
            int noShape = 0;
            for (int i = 0; i < r.Runs.Count; i++)
            {
                if (!IsEnabled(i))
                    continue;
                if (r.Runs[i].PartOf >= 0)
                    continue;   // the run it is part of carries it
                if (i >= m_PlanShapes.Length || m_PlanShapes[i] == null)
                {
                    noShape++;
                    continue;
                }
                m_BuildQueue.Add(i);
            }
            int tracksFirst = 0;   // the cat tracks first (plan 7.6), each group in the result's order
            for (int q = 0; q < m_BuildQueue.Count; q++)
            {
                int i = m_BuildQueue[q];
                if (m_PlanKinds[i] != TrailRules.TrailCatTrack)
                    continue;
                m_BuildQueue.RemoveAt(q);
                m_BuildQueue.Insert(tracksFirst++, i);
            }
            m_BuildTracks = tracksFirst;
            if (m_BuildQueue.Count == 0)
            {
                Say($"QuickRuns [build]: REFUSED — none of the {noShape} enabled run(s) makes a trail (each is shorter than " +
                    $"{TrailRules.MinLengthM:F0} m) ({why})", NoticeKey("NOTHING_ENABLED"));
                return;
            }
            m_TrailTag = ++m_TrailBuilds * TrailTagStride;
            m_TrailRefused = m_TrailMissing = m_TreesFelled = 0;
            m_BuildFee = m_Totals.Fee;
            m_Refused.Clear();
            m_Batch.Clear();
            m_BatchFresh = false;
            m_BuildTotal = m_BuildQueue.Count;
            m_BuildDone = m_BuildChunk = 0;
            m_StopBuild = m_BuildPartial = false;
            m_BuildStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            m_BuildStartFrame = m_Frame;
            m_ChunkMaxMs = 0.0;
            m_ChunkMaxFrames = 0;
            Say($"QuickRuns [build]: START — {m_BuildTotal} trail(s) ({m_BuildTracks} cat track(s) first, then {m_BuildTotal - m_BuildTracks} " +
                $"piste(s)) in chunks of {TrailChunkRuns} ({why}{(noShape > 0 ? $", {noShape} run(s) skipped: too short for a trail" : string.Empty)}), " +
                $"fee {m_BuildFee}");
            TakeChunk();
            EmitTrails(m_EmitWhy);
        }

        /// <summary>One TrailSystem request per run of m_EmitIdx (applied at this frame's PostTool).</summary>
        private void EmitTrails(string why)
        {
            TrailSystem trails = TrailSys;
            foreach (int i in m_EmitIdx)
                trails.RequestPlanned(m_PlanShapes[i], m_PlanKinds[i], m_PlanFlags[i], m_TrailTag + i, "planner " + why);
            m_Phase = ToolPhase.Emitted;
            m_EmitFrame = m_Frame;
            Bump();
            if (SkiResortSettings.DiagnosticsOn)
                Mod.Log.Info($"QuickRuns [probe] build {why}: {m_EmitIdx.Count} trail request(s) queued ({m_BuildDone} of {m_BuildTotal} built before)");
        }

        /// <summary>Emitted (trail build): collect TrailSystem's answers for the chunk (or give up after TrailWaitFrames), fell the trees,
        /// then the next chunk or the end of the build.</summary>
        private void UpdateTrailsEmitted()
        {
            TrailSystem trails = TrailSys;
            trails.TakePlanned(m_TrailOut);
            var got = new Dictionary<int, TrailSystem.PlannedOut>();
            for (int k = m_TrailOut.Count - 1; k >= 0; k--)
            {
                TrailSystem.PlannedOut o = m_TrailOut[k];
                int i = o.Tag - m_TrailTag;
                if (i < 0 || i >= TrailTagStride)
                {
                    m_TrailOut.RemoveAt(k);   // an answer of an older build (the tool closed while its chunk was queued): not ours to keep
                    continue;
                }
                if (m_EmitIdx.Contains(i))
                {
                    got[i] = o;
                    m_TrailOut.RemoveAt(k);
                }
            }
            int waited = m_Frame - m_EmitFrame;
            if (got.Count < m_EmitIdx.Count && waited <= TrailWaitFrames && trails.PendingPlanned > 0)
                return;
            AutoPlanResult r = m_Published;
            int before = m_Batch.Count, refused = 0, missing = 0, felled = 0;
            foreach (int i in m_EmitIdx)
            {
                AutoRun run = r.Runs[i];
                if (!got.TryGetValue(i, out TrailSystem.PlannedOut o))
                {
                    missing++;
                    m_Refused.Add(run.Id);
                    continue;
                }
                if (o.Trail == Entity.Null)
                {
                    refused++;
                    m_Refused.Add(run.Id);
                    continue;
                }
                var fell = new List<TrailSystem.FelledTree>();
                m_Batch.Add(new BatchRun { Run = o.Trail, Id = run.Id, Fee = o.Fee, Felled = fell });
                felled += trails.FellTreesIn(o.Trail, m_PlanShapes[i], null, "planner build", fell);   // the shared rule (TrailTreeRules)
            }
            m_TrailRefused += refused;
            m_TrailMissing += missing;
            m_TreesFelled += felled;
            if (refused + missing > 0)
            {
                m_BuildPartial = true;
                Say($"QuickRuns [build]: chunk {m_BuildChunk}: {refused} trail(s) refused by the trail rules or the money, {missing} without an " +
                    "answer — shown red, the rest goes on");
            }
            m_BuildDone += m_Batch.Count - before;
            m_BatchFresh = m_Batch.Count > 0;
            double chunkMs = SkiFrameCost.Ms(m_ChunkStartTicks);
            m_ChunkMaxMs = System.Math.Max(m_ChunkMaxMs, chunkMs);
            m_ChunkMaxFrames = System.Math.Max(m_ChunkMaxFrames, m_Frame - m_ChunkFrame);
            if (SkiResortSettings.DiagnosticsOn)
                Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "QuickRuns [probe] build chunk {0}: {1} trail(s) made, {2} of {3} built; {4} tree(s) felled; {5:F0} ms wall over {6} frame(s)",
                    m_BuildChunk, m_Batch.Count - before, m_BuildDone, m_BuildTotal, felled, chunkMs, m_Frame - m_ChunkFrame));
            Bump();
            if (m_BuildQueue.Count > 0 && !m_StopBuild)
            {
                TakeChunk();
                m_Phase = ToolPhase.Retry;   // the next chunk is queued next frame
                return;
            }
            FinishBuild();
        }

        /// <summary>The hub's Undo for a batch entry: queued delete with the refund of its m_Paid (TrailSystem). False when the entry
        /// is not a live trail (deleted meanwhile: nothing comes back, as for a bulldozed area).</summary>
        private bool UndoTrail(BatchRun b, out int paid)
        {
            paid = 0;
            TrailSystem trails = TrailSys;
            if (!trails.IsLiveTrail(b.Run))
                return false;
            paid = TrailRules.Refund(EntityManager.GetComponentData<SkiTrail>(b.Run).m_Paid);
            trails.RequestDeleteNoUndo(b.Run, "planner undo");
            return true;
        }

        /// <summary>The bind line's view of a batch entry: bound (its sign), and what it paid (m_Paid).</summary>
        private bool TrailBind(BatchRun b, out Entity gate, out int paid)
        {
            gate = Entity.Null;
            paid = 0;
            if (!EntityManager.TryGetComponent(b.Run, out SkiTrail t))
                return false;
            paid = t.m_Paid;
            if (EntityManager.TryGetComponent(b.Run, out SkiRunBinding binding))
                gate = binding.m_Gate;
            return true;
        }
    }
}
