// Whether a gondola can leave an upper base station over the hill behind it, by the lift tool's own planner (LiftBatch MS-6).
// Pure. Engine notes: EngineNotes/MidStationSystem.md (The ground)

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static partial class MidStationRules
    {
        // The test line over the hill behind an upper base: its length, how far the real ground counts, and the part near the station.
        private const float TestLineM = 260f, TestGroundM = 160f, TestLevelM = 40f, NearM = 90f;

        /// <summary>A gondola can leave an upper base station that stands here: a test line up its axis has no span near the station that is
        /// too low or too steep for the game. <paramref name="groundAt"/> reads the bare terrain by the station's local z and x,
        /// <paramref name="stationY"/> = the station's height. The station cuts its level pad first (LiftLineInput.PadGround).</summary>
        public static bool BaseFits(StationDef station, float stationY, Func<float, float, float> groundAt, LiftTowerPlanner planner = null)
        {
            float zTip = station.StubTipLocalZ;
            float far = groundAt(zTip - TestGroundM, 0f);
            float climb = math.clamp((far - groundAt(zTip - TestGroundM + 20f, 0f)) / 20f, 0f, 0.4f);
            float Ground(float s, float right)
            {
                float raw = s <= TestGroundM ? groundAt(zTip - s, -right) : far + climb * (math.min(s, TestLineM - TestLevelM) - TestGroundM);
                return LiftLineInput.PadGround(raw, s, station, stationY);
            }
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(station.LiftTypeId);
            float top = Ground(TestLineM, 0f);
            var edit = new LiftLineEdit(c, new float3(0f, stationY, 0f), new float3(0f, top, TestLineM), stationY + station.RopeAnchorLocalY,
                                        top + station.RopeAnchorLocalY, planner: planner)
                { AnchorRunA = station.RopeAnchorRunM, AnchorRunB = station.RopeAnchorRunM, BaseIsB = false };
            LiftTowerPlan plan = edit.Replan((s, l) => { float3 p = edit.PointAt(s, l); return Ground(p.z, p.x); },
                                             (s, l) => { float3 p = edit.PointFromB(s, l); return Ground(p.z, p.x); });
            if (plan == null)
                return true;
            for (int i = 0; i < plan.Spans.Length && plan.Nodes[i].AlongM < NearM; i++)
                if (plan.Spans[i].FloorViolated || plan.Spans[i].SlopeViolated)
                    return false;
            return true;
        }
    }
}
