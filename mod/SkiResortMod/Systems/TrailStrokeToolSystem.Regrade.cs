// The picked trail's regrade: the offer in the dock's bar ("Regrade to" and a rating), its preview and the build.
//   * The offer: the rating of "Keep to" when the trail is harder, without one the next easier rating. A worker solves the new ground once
//     per pick (TrailRegrade.Solve), again when the trail, the ground or "Keep to" changes. So the chip knows if it can be done, or why not.
//   * The plan: the map shows the stretches it digs and fills, the dock earth, price and depth. Nothing changes before Build.
// The dock's clicks come at UIUpdate and wait for this tool's update. Log: "Trail tool [regrade]". Engine notes: EngineNotes/TrailRegrade.md

using System.Threading.Tasks;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The state of the picked trail's regrade (bindings.ts REGRADE).</summary>
    internal enum RegradeStage : byte { None, Working, Ready, Refused, Open }

    public sealed partial class TrailStrokeToolSystem
    {
        /// <summary>The rating the bar offers for the picked trail (Flat: no offer).</summary>
        internal SlopeBand RegradeTo { get; private set; }
        internal RegradeStage Regrading { get; private set; }
        /// <summary>The solved ground (Ready, Open), or what the refusal measured (Refused; null without a solve).</summary>
        internal RegradeResult Regrade { get; private set; }
        internal int RegradeCost { get; private set; }
        /// <summary>Refused: the reason's key (hubText.ts REGRADE_WHY), else empty.</summary>
        internal string RegradeWhy { get; private set; } = "";

        private Task<RegradeResult> m_RegradeTask;
        private GradeSnapshotProbe m_RegradeProbe;
        private GradeCancel m_RegradeCancel;
        private int m_RegradeAct = -1;                    // the dock's click that waits: 1 open the plan, 2 build, 0 back
        private Entity m_RegradeOf = Entity.Null;         // what RegradeTo was read for
        private int m_RegradeVersion = -1, m_RegradeTerrain;
        private SlopeBand m_RegradeKeep;
        private double m_RegradeReadMs;                   // the inputs read on the main thread, for the log

        /// <summary>A click in the dock's bar: 1 = show the plan, 2 = build it, 0 = back.</summary>
        internal void ClickRegrade(int act) => m_RegradeAct = act;

        private void UpdateRegrade()
        {
            int act = m_RegradeAct, terrain = m_Trails.TerrainKey;
            m_RegradeAct = -1;
            if (Picked != m_RegradeOf || m_Trails.Version != m_RegradeVersion || terrain != m_RegradeTerrain || TargetBand != m_RegradeKeep)
            {
                DropRegrade();
                m_RegradeOf = Picked;
                m_RegradeVersion = m_Trails.Version;
                m_RegradeTerrain = terrain;
                m_RegradeKeep = TargetBand;
                RegradeTo = Picked != Entity.Null && m_Trails.CanRegrade(Picked, out SlopeBand now) ? TrailRegrade.TargetOf(now, TargetBand) : SlopeBand.Flat;
                if (RegradeTo != SlopeBand.Flat)
                    StartRegrade();
                return;   // a click on what is gone does nothing
            }
            if (act == 0 && Regrading == RegradeStage.Open)
                Regrading = RegradeStage.Ready;
            else if (act == 1 && Regrading == RegradeStage.Ready)
            {
                Regrading = RegradeStage.Open;
                Op = TrailOp.None;
            }
            else if (act == 2 && Regrading == RegradeStage.Open)
            {
                m_Trails.RequestRegrade(Picked, Regrade, RegradeCost, "bar");
                DropRegrade();
            }
            PollRegrade();
        }

        private void StartRegrade()
        {
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!m_Trails.RegradeInputOf(Picked, RegradeTo, out RegradeInput input, out m_RegradeProbe, out string why))
            {
                RefuseRegrade("GROUND", why);
                return;
            }
            m_RegradeReadMs = (System.Diagnostics.Stopwatch.GetTimestamp() - from) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            m_RegradeCancel = input.Cancel = new GradeCancel();
            Regrading = RegradeStage.Working;
            m_RegradeTask = Task.Run(() => TrailRegrade.Solve(input));
        }

        private void PollRegrade()
        {
            if (m_RegradeTask == null || !m_RegradeTask.IsCompleted)
                return;
            RegradeResult res = m_RegradeTask.GetAwaiter().GetResult();   // a faulted job rethrows here: the tool's catch disables it
            int misses = m_RegradeProbe.Misses;
            m_RegradeTask = null;
            m_RegradeProbe = null;
            Regrade = res;
            string line = $"{SkiLog.Ent(Picked)} to {RegradeTo}: {res.LengthM:F0} m of trail, earth {res.EarthM3:F0} m3, deepest {res.DepthM:F1} m, " +
                          $"now {res.Band} (S {res.S * 100f:F1} %, P {res.P * 100f:F1} %), {res.TotalMs:F1} ms, inputs {m_RegradeReadMs:F1} ms";
            if (misses > 0)
                RefuseRegrade("GROUND", $"{line}; the snapshot was read outside its rect {misses} time(s)");
            else if (!res.Ok)
                RefuseRegrade(WhyKey(res), $"{line}; {res.Refusal} {res.Guard} at ({res.At.x:F0}, {res.At.y:F0})");
            else
            {
                RegradeCost = PipeEarthworks.Cost(res.Raster.CutM3, res.Raster.FillM3);
                Regrading = RegradeStage.Ready;
                Mod.Log.Info($"{Tag} [regrade] {line}, price {RegradeCost}");
            }
        }

        private void RefuseRegrade(string why, string line)
        {
            Regrading = RegradeStage.Refused;
            RegradeWhy = why;
            Mod.Log.Info($"{Tag} [regrade] refused, {why}: {line}");
        }

        /// <summary>The reason a player reads (hubText.ts REGRADE_WHY).</summary>
        private static string WhyKey(RegradeResult r)
        {
            switch (r.Refusal)
            {
                case RegradeRefusal.EndToEnd: return "ENDS";
                case RegradeRefusal.TooDeep: return "DEEP";   // with Regrade.DepthM
                case RegradeRefusal.Lot: return "BUILDING";
                case RegradeRefusal.Run: return "WAY";
                case RegradeRefusal.Guard:
                    switch (r.Guard)
                    {
                        case GradeGuardKind.Water: return "WATER";
                        case GradeGuardKind.CityLimits: return "LAND";
                        case GradeGuardKind.LiftLine:
                        case GradeGuardKind.LiftTower: return "LIFT";
                    }
                    break;
            }
            return "GROUND";
        }

        private void DropRegrade()
        {
            m_RegradeCancel?.Request();
            m_RegradeCancel = null;
            m_RegradeTask = null;
            m_RegradeProbe = null;
            m_RegradeVersion = -1;                        // the next update offers again
            Regrading = RegradeStage.None;
            Regrade = null;
            RegradeCost = 0;
            RegradeWhy = "";
        }

        private static readonly UnityEngine.Color s_CutColor = new UnityEngine.Color(0.95f, 0.55f, 0.15f, 0.55f), s_FillColor = new UnityEngine.Color(0.25f, 0.65f, 0.95f, 0.55f);

        /// <summary>The stretches the open plan changes, as wide as it moves the ground: orange where it digs, blue where it fills.</summary>
        private void DrawRegrade(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            if (Regrading != RegradeStage.Open)
                return;
            RegradeResult r = Regrade;
            const int Every = 3;                          // the points are 2 m apart
            const float FromM = 0.25f;
            for (int k = 0; k + 1 < r.Y.Length; k += Every)
            {
                int to = math.min(k + Every, r.Y.Length - 1), mid = (k + to) / 2;
                float move = r.Y[mid] - r.Ground[mid];
                if (math.abs(move) < FromM)
                    continue;
                UnityEngine.Color c = move < 0f ? s_CutColor : s_FillColor;
                buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected,
                    new Colossal.Mathematics.Line3.Segment(RunAreaEmit.Ground(ref hd, r.Spine.At[k]), RunAreaEmit.Ground(ref hd, r.Spine.At[to])), 2f * r.Half[mid], new float2(0f, 0f));
            }
        }
    }
}
