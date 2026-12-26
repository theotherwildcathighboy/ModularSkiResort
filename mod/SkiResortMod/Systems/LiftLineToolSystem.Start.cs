// The stations of a lift that is not built, as the game's own preview, before the whole preview stands. Before the first click the base
// station stands at the cursor and faces up the slope. After it the station stays, turns toward the cursor and becomes the top when the
// cursor goes below it. While the line follows the cursor, both stations stand and the overlay draws the line (LiftLineToolSystem.Live.cs).
// The clicked spot is where the rope leaves the station, so a station turns around that spot. LiftStartRules has the numbers.
// Engine notes: EngineNotes/LiftLineToolSystem.md (The first station)

using Colossal.Entities;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineToolSystem
    {
        private bool m_StationsShown;               // the preview holds stations and no line (m_Ghost: the whole lift)
        private ComingStation m_ShownA, m_ShownB;   // the poses that preview has
        private float2 m_StartDir, m_StartAim;      // where the line leaves the first station: now, and where it turns to
        private float2 m_StartAt;                   // the cursor's spot of the last look at the slope
        private float m_StartAimedAt;
        private StationRole m_StartRole = StationRole.Base;
        private float m_ShownAt = float.NegativeInfinity;
        private bool m_NewlyShown;                  // the last frame made a new preview: its cost is in this frame's time
        private int m_ShownFrames, m_CalmFrames;    // for the cost line of the line to the cursor (LogLive)
        private float m_ShownSumS, m_CalmSumS, m_ShownWorstS;

        /// <summary>The first station alone, for a frame without a line to the cursor. A standing station, a loose end or a rope under the cursor
        /// takes no new station.</summary>
        private void UpdateStart()
        {
            if (m_State != ToolState.PickBase && m_State != ToolState.PickTop)
                return;   // the click of this frame picked the second end
            if (m_LivePlan)
            {
                m_StartDir = m_StartAim = math.normalizesafe(EndPos(m_Top).xz - EndPos(m_Base).xz, m_StartDir);
                m_StartRole = m_ComingA.On ? m_ComingA.Def.Role : StationRole.Base;
                return;
            }
            bool first = m_State == ToolState.PickBase;
            if (applyMode == ApplyMode.Apply || SectionTakesClick || m_DelEdge != Entity.Null || (!first && !m_HasHit))
                return;   // a section's own preview, or the mouse is over the hub: the station waits
            LiftTypeDef type = WantType;
            if (first ? !m_HasHit || type == null || m_HoverStation >= 0 || m_HoverLoose >= 0 : m_Base.Kind != LiftLineEndKind.Ground)
            {
                DropStart();
                return;
            }
            if (!first && m_LandStanding && Coming)
            {
                ShowStations();   // the ends are far enough apart, but one is outside the city's land
                return;
            }
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            if (!hd.isCreated)
                return;
            float3 tip = first ? m_Hit : m_Base.Pos;
            if (first)
                AimUphill(tip, hd);
            else
                AimAtCursor(tip);
            m_StartDir = m_StationsShown ? LiftStartRules.Turn(m_StartDir, m_StartAim, LiftStartRules.TurnDegPerS * UnityEngine.Time.unscaledDeltaTime) : m_StartAim;
            m_ComingB = default;
            m_ComingA = StandAt(type, m_StartRole, tip.xz, m_StartDir, hd);
            if (m_ComingA.Prefab == Entity.Null)
                DropStart();
            else
                ShowStations();
        }

        /// <summary>Before the first click: a base, its line up the slope. The slope is read again at the pace of the line to the cursor.</summary>
        private void AimUphill(float3 tip, TerrainHeightData hd)
        {
            m_StartRole = StationRole.Base;
            float now = UnityEngine.Time.unscaledTime, still = StillS(tip);
            if (m_StationsShown && !LiftLivePace.PlanNow(math.distance(tip.xz, m_StartAt), now - m_StartAimedAt, 0f, still))
                return;
            m_StartAimedAt = now;
            m_StartAt = tip.xz;
            m_StartAim = LiftStartRules.Uphill(tip.xz, p => TerrainUtils.SampleHeight(ref hd, new float3(p.x, 0f, p.y)), m_StationsShown ? m_StartAim : float2.zero);
            if (math.lengthsq(m_StartAim) > 0f)
                return;
            // flat ground and no station yet: the line leaves away from the camera
            m_StartAim = m_CameraUpdate.TryGetViewer(out Viewer viewer) && viewer.camera != null
                ? math.normalizesafe(((float3)viewer.camera.transform.forward).xz, new float2(0f, 1f)) : new float2(0f, 1f);
        }

        /// <summary>After the first click, while the cursor is too near for a line: the station faces the cursor, its role goes by the heights.</summary>
        private void AimAtCursor(float3 tip)
        {
            bool picks = TryLiveEnd(out LineEnd end);
            float3 to = picks ? EndPos(end) : m_GroundEnd;
            float2 d = to.xz - tip.xz;
            if (math.length(d) >= LiftStartRules.FaceFromM)
                m_StartAim = math.normalize(d);
            StationRole? other = picks ? RoleOf(end, out _) : null;
            m_StartRole = other.HasValue ? LiftActRules.RoleOfGroundEnd(other, tip.y, to.y, true) : LiftStartRules.Role(m_StartRole, tip.y, to.y);
        }

        /// <summary>One station with the end of its rope at <paramref name="tip"/>, its line toward <paramref name="dir"/>.</summary>
        private ComingStation StandAt(LiftTypeDef type, StationRole role, float2 tip, float2 dir, TerrainHeightData hd)
        {
            StationDef baseDef = SkiCatalog.StationOf(type.Index, StationRole.Base), topDef = SkiCatalog.StationOf(type.Index, StationRole.Top);
            bool isBase = role == StationRole.Base;
            float2 far = tip + dir * LiftStartRules.PoseM;
            StationAlign.LiftPose pose = LiftActRules.PoseFromTips(isBase ? tip : far, isBase ? far : tip, baseDef, topDef);
            return !pose.Valid ? default : isBase ? Stand(baseDef, pose.BasePosition, pose.BaseRotation, hd) : Stand(topDef, pose.TopPosition, pose.TopRotation, hd);
        }

        /// <summary>Between two plans: the models turn and stand where the next plan will put them. The plan keeps its own poses.</summary>
        private void Follow(LineEnd end)
        {
            ComingStation a = m_ComingA, b = m_ComingB;
            if (PlaceComing(end))
                ShowStations();
            m_ComingA = a;
            m_ComingB = b;
        }

        private void CountFrame()
        {
            float s = UnityEngine.Time.unscaledDeltaTime;
            if (m_NewlyShown)
            {
                m_NewlyShown = false;
                m_ShownFrames++;
                m_ShownSumS += s;
            }
            else
            {
                m_CalmFrames++;
                m_CalmSumS += s;
            }
        }

        /// <summary>The preview holds the coming stations and no line. A pose that stands already is not made again.</summary>
        private void ShowStations()
        {
            if (m_StationsShown && SamePose(m_ComingA, m_ShownA) && SamePose(m_ComingB, m_ShownB))
                return;
            ClearGhost(null);
            if (!Coming)
                return;
            applyMode = ApplyMode.Clear;   // the game takes the old preview over for the new one in the same frame, as its own object tool does
            var sw = System.Diagnostics.Stopwatch.StartNew();
            EmitStations();
            m_ShownWorstS = math.max(m_ShownWorstS, (float)sw.Elapsed.TotalSeconds);
            m_ShownAt = UnityEngine.Time.unscaledTime;
            m_StationsShown = m_NewlyShown = true;
            m_ShownA = m_ComingA;
            m_ShownB = m_ComingB;
        }

        private static bool SamePose(ComingStation a, ComingStation b) =>
            a.Def == b.Def && math.distancesq(a.Position, b.Position) < 1e-4f && math.distancesq(a.Rotation.value, b.Rotation.value) < 1e-8f;

        private void DropStart()
        {
            m_ComingA = m_ComingB = default;
            ClearGhost(null);
        }

        /// <summary>Since when the cursor's end rests (s).</summary>
        private float StillS(float3 at)
        {
            float now = UnityEngine.Time.unscaledTime;
            if (!(math.distance(at.xz, m_LiveCursor.xz) <= 0.05f))
            {
                m_LiveCursor = at;
                m_LiveStillAt = now;
            }
            return now - m_LiveStillAt;
        }
    }
}
