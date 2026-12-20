// The park mode's halfpipe earthworks preview: while the picked halfpipe fits by the rules (TerrainParkRules.Check in
// PipeMode.Earthworks), the tool plans its bed on the CPU heights (TrailSystem.PlanPipeEarth) and shows it: the bed's outline, cut
// (orange) and fill (blue) ticks along its edges (the cat track tool's colors and tick rule), the earth cost in the fee, and a guard
// (water, a building, a lift line) as the refusal. The plan is cached by the candidate's place (cm) and the park context; the water,
// whose read completes WaterSystem's job, is checked once the cursor rests WaterRestFrames on one place. The buy plans again on the
// base heightmap (TrailSystem.BuyPipeEarth).

using Colossal.Mathematics;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private const int WaterRestFrames = 8;
        private const float EarthTickStepM = 6f;     // a cut / fill tick every this along the bed's edges
        private const float EarthTickMinM = 0.25f;   // no tick under this depth (the cat track's)
        private static readonly UnityEngine.Color EarthCutColor = new UnityEngine.Color(1f, 0.55f, 0.1f, 0.9f);    // also the cat track grade's cut ticks (Grade.cs)
        private static readonly UnityEngine.Color EarthFillColor = new UnityEngine.Color(0.25f, 0.55f, 1f, 0.9f);  // also the cat track grade's fill ticks (Grade.cs)
        private static readonly UnityEngine.Color EarthBedColor = new UnityEngine.Color(1f, 1f, 1f, 0.45f);

        private TrailSystem.PipeEarthPlan m_EarthPlan;
        private Entity m_EarthTrail = Entity.Null;
        private int m_EarthPick = -1, m_EarthAtCm, m_EarthLatCm, m_EarthCtxFrame = -1, m_EarthRest;

        /// <summary>Hover plans made this load (dev / bridge).</summary>
        internal int EarthPlans;

        /// <summary>Plans (or reuses) the candidate's earthworks and folds them into the live line: the price, can-pay and a guard as the
        /// refusal. No plan for a refused candidate, another feature or PipeMode.Natural.</summary>
        private void ParkEarthHover(TrailSystem.ParkContext c, ParkLive live, ParkSpec spec)
        {
            live.Earth = null;
            if (c == null || !live.HasCursor || live.HoverFeature >= 0 || live.Refusal != ParkRefusal.None ||
                spec.Kind != TerrainParkRules.KindPipe || c.PipeMode != PipeMode.Earthworks)
                return;
            int atCm = TrailRules.ToCm(live.Cand.AtM), latCm = TrailRules.ToCm(live.Cand.LateralM);
            bool same = m_EarthPlan != null && m_EarthTrail == ParkTarget && m_EarthPick == ParkPick && m_EarthAtCm == atCm && m_EarthLatCm == latCm &&
                        m_EarthCtxFrame == m_ParkCtxFrame;
            m_EarthRest = same ? m_EarthRest + 1 : 0;
            if (!same || (!m_EarthPlan.WaterChecked && m_EarthRest >= WaterRestFrames))
            {
                m_EarthPlan = m_Trails.PlanPipeEarth(c, live.Cand, same);
                m_EarthTrail = ParkTarget;
                m_EarthPick = ParkPick;
                m_EarthAtCm = atCm;
                m_EarthLatCm = latCm;
                m_EarthCtxFrame = m_ParkCtxFrame;
                EarthPlans++;
            }
            TrailSystem.PipeEarthPlan plan = m_EarthPlan;
            live.Earth = plan;
            if (plan.Why != null || plan.Raster == null)
            {
                live.Refusal = ParkRefusal.PipeGround;
                return;
            }
            if (plan.Guard != ParkRefusal.None)
                live.Refusal = plan.Guard;
            live.Price = spec.Price + plan.Cost;
            live.CanPay = TrailRules.CanPay(m_Trails.CityMoney, live.Price);
        }

        /// <summary>The planned bed: its outline, and cut / fill ticks out from its edges (length = the depth times the skirt's run).</summary>
        private void DrawParkEarth(TrailOverlayQueue buffer, ref TerrainHeightData hd, ParkLive live)
        {
            TrailSystem.PipeEarthPlan plan = live?.Earth;
            if (plan == null || plan.Raster == null)
                return;
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            PipeBed bed = plan.Bed;
            float2[] corners = bed.Corners();
            for (int k = 0; k < 4; k++)
                buffer.DrawLine(EarthBedColor, EarthBedColor, 0f, projected,
                    new Line3.Segment(RunAreaEmit.Ground(ref hd, corners[k]), RunAreaEmit.Ground(ref hd, corners[(k + 1) & 3])), 0.5f, round);
            GradeMap map = plan.Map;
            for (int side = -1; side <= 1; side += 2)
            {
                int n = (int)math.ceil((bed.T1 - bed.T0) / EarthTickStepM);
                for (int i = 0; i <= n; i++)
                    Tick(buffer, ref hd, plan, map, bed.T0 + (bed.T1 - bed.T0) * i / n, side * bed.HalfW, bed.Left * side, projected, round);
            }
            for (int end = 0; end <= 1; end++)
            {
                int n = (int)math.ceil(2f * bed.HalfW / EarthTickStepM);
                for (int i = 1; i < n; i++)
                    Tick(buffer, ref hd, plan, map, end == 0 ? bed.T0 : bed.T1, -bed.HalfW + 2f * bed.HalfW * i / n, bed.Axis * (end == 0 ? -1f : 1f), projected, round);
            }
        }

        private static void Tick(TrailOverlayQueue buffer, ref TerrainHeightData hd, TrailSystem.PipeEarthPlan plan, GradeMap map, float t, float x,
            float2 outward, OverlayRenderSystem.StyleFlags projected, float2 round)
        {
            float2 p = plan.Bed.World(t, x);
            float depth = PipeEarthworks.Sample(plan.Raster, map.Offset, map.Cell, p) - plan.Bed.Height(p);   // > 0: ground above the bed (cut)
            if (math.abs(depth) < EarthTickMinM)
                return;
            float len = math.clamp(math.abs(depth) * PipeEarthworks.SkirtRun, 1f, 15f);
            UnityEngine.Color col = depth > 0f ? EarthCutColor : EarthFillColor;
            buffer.DrawLine(col, col, 0f, projected, new Line3.Segment(RunAreaEmit.Ground(ref hd, p), RunAreaEmit.Ground(ref hd, p + outward * len)), 0.6f, round);
        }
    }
}
