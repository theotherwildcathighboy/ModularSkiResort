// Quick runs tool: one scan as a pure job. The runs-first planner (RunsFirstPlanner) and the realizer
// (RunsFirstRealizer) run in this one call, on the tool's worker thread (QuickRunsToolSystem.Worker.cs). The test host runs the same
// class (WorkerTests, the rf-scan and rf-replay modes), so what the host measures is what the tool runs.
// Order: the refusal ladder first (the realizer with no plan: area, relief, blocked share, a few hundred ms), so a refused region is
// never planned. Then the plan (or the cached plan: the tool's last two plans, keyed by snapshot, region, obstacles, lifts, access and
// options, so a Kinds change only realizes again), then the realizer, then the plans to pick from (PlanChoiceRules).
// Progress (0 to 1) and cancel go through the planner's own: one cancel token for both, a canceled job has Canceled set and no result.
// The job owns its result: no later job writes it, so the tool publishes it as it is.
// Inputs from the game (InputsFrom): other areas, unowned tiles and existing runs leave the planner's mask with the clearance
// the realizer uses, water leaves it, each existing lift leaves its stations and a corridor along its line (the planner has no fixed
// lift: it plans around them), existing cat tracks stay passable. "Bare" leaves every input out (the dev trigger's cross-runtime
// check against the host's golden, which plans with no input).
// Pure: System, Unity.Mathematics and the mod's pure planner files. No clock in any decision (the times are a report).
// Engine notes: EngineNotes/ResortPlanner.md (Runs-first in the tool)

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed class QuickRunsScanJob
    {
        /// <summary>Half width of the blocked corridor along an existing lift's line (m): the towers and the cable stay clear of new
        /// stations, lift ends and runs that would follow the line.</summary>
        public const float ExistingLiftCorridorM = 10f;
        /// <summary>Share of the progress bar the planner takes. The realizer's share follows (it reports no progress of its own).</summary>
        public const float PlanShare = 0.85f;

        /// <summary>A finished plan the tool may realize again without planning (its cache entry).</summary>
        public sealed class Planned
        {
            public RunsFirstResult Plan;
            public ulong Hash;
            public (string Pass, long Ms)[] PassTimes;
            public double PlanMs;
            public int BlockedCells, OpenCells;
        }

        public readonly AutoPlanInput Input;
        public readonly RunsFirstOptions Options;
        public readonly RunsFirstInputs PlannerInputs;
        public readonly string Id;
        private readonly Planned m_Cached;

        // ---- the outputs (read after Run returns)
        public AutoPlanResult Result;
        public Planned Plan;
        public readonly RealizeReport Report = new RealizeReport();
        /// <summary>The plans to pick from, smallest first (PlanChoiceRules.Of).</summary>
        public PlanChoice[] Choices = new PlanChoice[0];
        public Exception ChoicesError;   // the result is good without them
        public (int Joined, int Tracks) ShortPieces;   // QuickRunsRules.TidyShort
        public bool FromCache, Canceled, Refused;
        public double PrecheckMs, RealizeMs, ChoicesMs, TotalMs;

        private volatile RunsFirstPlanner m_Planner;
        private volatile int m_Stage;   // 0 checks, 1 planning, 2 realizing, 3 done

        /// <param name="cached">A plan for exactly this input (the tool's cache), or null: plan.</param>
        public QuickRunsScanJob(AutoPlanInput input, RunsFirstOptions options, RunsFirstInputs plannerInputs, Planned cached, string id = "scan")
        {
            Input = input;
            Options = options ?? new RunsFirstOptions();
            PlannerInputs = plannerInputs;
            m_Cached = cached;
            Id = id;
        }

        /// <summary>0 to 1, safe to read from any thread while Run works. It never goes back.</summary>
        public float Progress
        {
            get
            {
                switch (m_Stage)
                {
                    case 0: return 0f;
                    case 1:
                        RunsFirstPlanner p = m_Planner;
                        return p == null ? 0f : PlanShare * p.ProgressVolatile / 1000f;
                    case 2: return PlanShare + 0.5f * (1f - PlanShare);
                    default: return 1f;
                }
            }
        }

        /// <summary>The scan. Never throws for a refused or canceled input (a fault is a bug: the tool's Fail policy).</summary>
        public void Run()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            AutoPlanCancel cancel = Input.Cancel;
            // 1. The refusal ladder: the realizer with no plan answers BadInput when nothing else refuses the region
            if (Input.Snapshot == null || !Input.Snapshot.Valid || Input.Region == null || Input.Region.Length < 3)
            {
                Result = new AutoPlanResult { Status = AutoPlanStatus.BadInput };
                Refused = true;
                Finish(t0);
                return;
            }
            AutoPlanResult pre = RunsFirstRealizer.Realize(null, Input, null);
            PrecheckMs = SkiFrameCost.Ms(t0);
            if (pre.Status != AutoPlanStatus.BadInput)
            {
                Result = pre;
                Refused = true;
                Finish(t0);
                return;
            }
            if (cancel != null && cancel.Requested)
            {
                Canceled = true;
                Finish(t0);
                return;
            }
            // 2. The plan (or the cached one)
            if (m_Cached != null)
            {
                Plan = m_Cached;
                FromCache = true;
            }
            else
            {
                var planner = new RunsFirstPlanner { Id = Id, Inputs = PlannerInputs };
                m_Planner = planner;
                m_Stage = 1;
                long tp = System.Diagnostics.Stopwatch.GetTimestamp();
                RunsFirstResult plan = planner.Plan(Input.Snapshot, Input.Region, Options, cancel);
                double planMs = SkiFrameCost.Ms(tp);
                if (plan == null)
                {
                    Canceled = true;
                    Finish(t0);
                    return;
                }
                IReadOnlyList<(string Pass, long Ms)> times = planner.PassTimes;
                var copy = new (string, long)[times.Count];
                for (int i = 0; i < copy.Length; i++)
                    copy[i] = times[i];
                Plan = new Planned
                {
                    Plan = plan, Hash = plan.Hash(), PassTimes = copy, PlanMs = planMs, BlockedCells = planner.BlockedCells, OpenCells = planner.OpenCells,
                };
            }
            // 3. The realizer
            m_Stage = 2;
            long tr = System.Diagnostics.Stopwatch.GetTimestamp();
            AutoPlanResult res = RunsFirstRealizer.Realize(Plan.Plan, Input, Report);
            RealizeMs = SkiFrameCost.Ms(tr);
            if (res.Canceled || (cancel != null && cancel.Requested))
                Canceled = true;
            else
            {
                Result = res;
                // 4. Short pieces go to their neighbor, then the plans to pick from: parts of this result, no second plan
                long tc = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    ShortPieces = QuickRunsRules.TidyShort(res, Blocked);
                    PlanChoice[] choices = PlanChoiceRules.Of(res, PlanChoiceRules.RoadFed(Input, res.Resort));
                    foreach (PlanChoice c in choices)
                        c.Map = PlanChoiceMap.Of(res, Input.Region, c.Runs, c.Lifts);
                    Choices = choices;
                }
                catch (Exception e)
                {
                    ChoicesError = e;
                }
                ChoicesMs = SkiFrameCost.Ms(tc);
            }
            Finish(t0);
        }

        private bool Blocked(float2 p) => Blocked(Input, p);

        /// <summary>What no trail may lead over where the realizer cut a run: a surface, an unowned tile, a rail track, water.</summary>
        public static bool Blocked(AutoPlanInput input, float2 p)
        {
            if (input?.Obstacles != null)
                foreach (AutoObstacle ob in input.Obstacles)
                    if (ob?.Ring != null && ob.Ring.Length >= 3 && ob.Kind != AutoObstacleKind.CatTrack && ob.Kind != AutoObstacleKind.ExistingRun && GradeRaster.Inside(ob.Ring, p))
                        return true;
            HeightSnapshot s = input?.Snapshot;
            if (s?.Wet == null)
                return false;
            int2 t = (int2)math.round((p + s.Offset.xz) * s.Scale.xz) - new int2(s.X0, s.Z0);
            return math.all(t >= 0) && t.x < s.Width && t.y < s.Depth && s.Wet[t.y * s.Width + t.x] != 0;
        }

        private void Finish(long t0)
        {
            TotalMs = SkiFrameCost.Ms(t0);
            m_Stage = 3;
        }

        /// <summary>"grid 120, flow 80, ..." of the plan's passes (ms each), or "cached".</summary>
        public string PassText()
        {
            if (Plan == null)
                return "none";
            if (FromCache)
                return "cached";
            var sb = new System.Text.StringBuilder();
            foreach (var (pass, ms) in Plan.PassTimes)
            {
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(pass).Append(' ').Append(ms);
            }
            return sb.ToString();
        }

        /// <summary>"planner [grid=89abcdef ...] realizer [lattice=...]": the low 32 bits of each pass print and stage print,
        /// the scan's log line. rf-replay compares the full prints from a dump.</summary>
        public string PrintsText() =>
            "planner [" + RunsFirstPrint.Text(Plan?.Plan.Passes) + "] realizer [" + RunsFirstPrint.Text(Report.Stages) + "]";

        // ---------------------------------------------------------------- the planner's inputs from the tool's input

        /// <summary>What the planner must leave alone, from the tool's input. bare = no input (the host's golden plans with none).
        /// Obstacles: Surface areas with SurfaceClearanceM, unowned tiles with UnownedClearanceM, rail with RailClearanceM, existing runs with the density's gap
        /// (PlanGeometry.ClearanceOf, the realizer's clearances), cat tracks none (passable). Water: the snapshot's wet layer. Existing lifts:
        /// each station lot (StationSpot: its center and the disc that holds it, blocked ground and a RunsFirstInputs.Station) and each
        /// chord (ExistingLiftCorridorM; a planned station's lot keeps more from it, RunsFirstInputs.Lines). A row with no chord (stations with no line yet) still gives its stations.</summary>
        public static RunsFirstInputs InputsFrom(AutoPlanInput input, bool bare)
        {
            if (bare || input == null)
                return null;
            var inp = new RunsFirstInputs { Water = input.Snapshot != null && input.Snapshot.Wet != null, Access = input.Access };
            if (input.Obstacles != null)
                foreach (AutoObstacle ob in input.Obstacles)
                {
                    if (ob?.Ring == null || ob.Ring.Length == 0 || ob.Kind == AutoObstacleKind.CatTrack)
                        continue;
                    inp.Blocked.Add(new RunsFirstInputs.Shape { Pts = ob.Ring, ClearM = PlanGeometry.ClearanceOf(ob.Kind, input.Knobs.Density) });
                    if (ob.Kind == AutoObstacleKind.Rail)
                        inp.Rail.Add(ob.Ring);   // a planned station's whole lot keeps clear of it (PlanGeometry.LotClearOfRail)
                }
            if (input.Pinned != null)
                foreach (PinnedLift lift in input.Pinned)
                {
                    bool hasBottom = math.all(math.isfinite(lift.Bottom)), hasTop = math.all(math.isfinite(lift.Top));
                    for (int end = 0; end < 2; end++)
                    {
                        if (!(end == 0 ? hasBottom : hasTop))
                            continue;
                        RunsFirstInputs.Station st = StationSpot(lift, end == 1, hasBottom && hasTop);
                        inp.Blocked.Add(new RunsFirstInputs.Shape { Pts = new[] { st.Xz }, ClearM = st.RadiusM });
                        inp.Stations.Add(st);
                    }
                    if (lift.Chords != null)
                        for (int c = 0; c + 1 < lift.Chords.Length; c += 2)
                        {
                            inp.Blocked.Add(new RunsFirstInputs.Shape { Pts = new[] { lift.Chords[c], lift.Chords[c + 1] }, ClearM = ExistingLiftCorridorM });
                            inp.Lines.Add(new[] { lift.Chords[c], lift.Chords[c + 1] });
                        }
                }
            return inp;
        }

        /// <summary>The lot of an existing lift's station. PinnedLift.Bottom / Top are the stations' stub
        /// tips, which lie on the line |StubTipLocalZ| (12 or 16 m) in from the lot's center (StationAlign.PoseLift). With both tips the
        /// line's direction is known: the center is the tip moved back out along it, and the disc is the lot's half diagonal. With one
        /// tip (a station with no line yet, or a line with one station) the lot may face any way: the disc around the tip grows by the
        /// stub's length.</summary>
        public static RunsFirstInputs.Station StationSpot(PinnedLift lift, bool top, bool both)
        {
            float r = PlanGeometry.StationHalfDiagonalOf(lift.TypeIndex);
            StationDef def = SkiCatalog.StationOf((byte)math.clamp(lift.TypeIndex, 0, PlanGeometry.StationTypes - 1), top ? StationRole.Top : StationRole.Base);
            float stub = def != null && !float.IsNaN(def.StubTipLocalZ) ? math.abs(def.StubTipLocalZ) : math.abs(SkiCatalog.StubTipLocalZ);
            float2 tip = top ? lift.Top.xz : lift.Bottom.xz;
            float2 along = both ? math.normalizesafe(lift.Top.xz - lift.Bottom.xz) : float2.zero;
            if (math.lengthsq(along) < 0.5f)
                return new RunsFirstInputs.Station { Xz = tip, RadiusM = r + stub };
            return new RunsFirstInputs.Station { Xz = tip + (top ? along : -along) * stub, RadiusM = r };
        }

        /// <summary>The inputs in one clause for the log: "inputs: 12 shape(s) (3 area, 2 tile, 4 run, 1 lift), water on, 40 access point(s)".</summary>
        public static string InputsText(AutoPlanInput input, RunsFirstInputs inp)
        {
            if (inp == null)
                return "inputs: none (bare)";
            int areas = 0, tiles = 0, runs = 0, rails = 0;
            if (input?.Obstacles != null)
                foreach (AutoObstacle ob in input.Obstacles)
                {
                    if (ob?.Ring == null || ob.Ring.Length == 0)
                        continue;
                    if (ob.Kind == AutoObstacleKind.Surface)
                        areas++;
                    else if (ob.Kind == AutoObstacleKind.Unowned)
                        tiles++;
                    else if (ob.Kind == AutoObstacleKind.ExistingRun)
                        runs++;
                    else if (ob.Kind == AutoObstacleKind.Rail)
                        rails++;
                }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "inputs: {0} blocked shape(s) ({1} area, {2} unowned tile, {3} run, {4} existing lift, {7} rail piece), water {5}, {6} access point(s)",
                inp.Blocked.Count, areas, tiles, runs, input?.Pinned?.Count ?? 0, inp.Water ? "on" : "off", inp.Access?.Length ?? 0, rails);
        }

        // ---------------------------------------------------------------- the cache key

        /// <summary>FNV-1a 64 over what decides the plan: the snapshot print, the region, the obstacle print, the existing lifts, the
        /// access points, the options and the bare flag. The snapshot and obstacle prints are the tool's (heights and water, obstacle rings).</summary>
        public static ulong PlanKey(ulong snapPrint, ulong obstaclePrint, float2[] region, List<PinnedLift> pinned, float2[] access,
            float2[] lodgeRoads, RunsFirstOptions options, bool bare)
        {
            ulong h = 14695981039346656037UL;
            void U(uint v)
            {
                for (int b = 0; b < 4; b++)
                {
                    h ^= (v >> (8 * b)) & 0xFFu;
                    h *= 1099511628211UL;
                }
            }
            void L(ulong v)
            {
                U((uint)v);
                U((uint)(v >> 32));
            }
            void P(float2 p)
            {
                U(math.asuint(p.x));
                U(math.asuint(p.y));
            }
            L(snapPrint);
            L(obstaclePrint);
            U((uint)(region?.Length ?? 0));
            if (region != null)
                foreach (float2 p in region)
                    P(p);
            U((uint)(pinned?.Count ?? 0));
            if (pinned != null)
                foreach (PinnedLift l in pinned)
                {
                    U(l.Key);
                    U(l.TypeIndex);
                    P(l.Bottom.xz);
                    P(l.Top.xz);
                    U((uint)(l.Chords?.Length ?? 0));
                    if (l.Chords != null)
                        foreach (float2 p in l.Chords)
                            P(p);
                }
            U((uint)(access?.Length ?? 0));
            if (access != null)
                foreach (float2 p in access)
                    P(p);
            U((uint)(lodgeRoads?.Length ?? 0));
            if (lodgeRoads != null)
                foreach (float2 p in lodgeRoads)
                    P(p);
            L(options?.Fingerprint() ?? 0UL);
            U(bare ? 1u : 0u);
            return h;
        }
    }
}
