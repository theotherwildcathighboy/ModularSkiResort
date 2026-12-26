// The longest lift (LiftLengthRules), before anything is planned. The second end follows the cursor up to the limit and stops there. A station or
// a loose end past the limit is not taken. Only the player's own picks are asked: a scripted line keeps the ends it was planned with.
// A lift that stands is never asked. Its gaps can always be closed, however long it is (EngineNotes/LiftLineToolSystem.md, The longest lift).

using Colossal.Mathematics;
using Game.Simulation;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineToolSystem
    {
        private bool m_LengthStanding;   // the cursor is past the longest lift: the notice names the limit
        private bool m_LengthBlocks;     // and a click picks nothing (a station or a loose end past the limit, or a full lift)
        private float3 m_GroundEnd;      // where a second end on open ground stands: the cursor, or the limit in its direction
        private float3 m_LimitHit = float.NaN, m_LimitFrom = float.NaN;   // what m_GroundEnd was found for
        private LiftTypeDef m_LimitType;
        private float m_LimitRoomM;
        private readonly float[] m_LimitGround = new float[1024];

        /// <summary>After HoverEnd: limits the second end. Without a hit the last answer stays, as the last plan does.</summary>
        private void LimitEnd()
        {
            if (m_State != ToolState.PickTop)
            {
                m_LengthStanding = m_LengthBlocks = false;
                m_GroundEnd = m_Hit;
                m_LimitHit = float.NaN;   // the next second end is measured anew
                return;
            }
            if (!m_HasHit)
                return;
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            float max = LiftLengthRules.RoomM(m_Type.Id, 0f, closesGap: true);
            float3 from = EndPos(m_Base);
            m_LengthBlocks = false;
            if (m_HoverStation >= 0 || m_HoverLoose >= 0)
            {
                // Both ends stand, so a loose end here closes a gap of a built lift: only the new part is measured.
                float3 to = m_HoverStation >= 0 ? m_Census.StationAt(m_HoverStation).StubTip : m_LooseEnds[m_HoverLoose].Pos;
                float d = math.distance(from.xz, to.xz);
                m_LengthStanding = hd.isCreated && (d > max || ReadGround(hd, from, to, d) && LiftLengthRules.LineM(m_LimitGround, d, m_C.MaxSpanM) > max);
                if (!m_LengthStanding)
                    return;
                m_HoverStation = m_HoverLoose = -1;
                m_LengthBlocks = true;
            }
            else
            {
                m_LengthStanding = false;
            }
            float room = LiftLengthRules.RoomM(m_Type.Id, HubLengthM(m_Base), closesGap: false), wanted = math.distance(from.xz, m_Hit.xz);
            if (!m_Hit.Equals(m_LimitHit) || !from.Equals(m_LimitFrom) || m_LimitType != m_Type || m_LimitRoomM != room)
            {
                m_LimitHit = m_Hit;
                m_LimitFrom = from;
                m_LimitType = m_Type;
                m_LimitRoomM = room;
                m_GroundEnd = m_Hit;
                if (hd.isCreated && wanted > 1f && ReadGround(hd, from, m_Hit, math.min(wanted, room)))
                {
                    float fit = LiftLengthRules.FitM(m_LimitGround, wanted, m_C.MaxSpanM, room);
                    if (fit < wanted)
                    {
                        m_GroundEnd = math.lerp(from, m_Hit, fit / wanted);
                        m_GroundEnd.y = TerrainUtils.SampleHeight(ref hd, m_GroundEnd);
                    }
                }
                else if (room <= 0f)
                {
                    m_GroundEnd = from;
                }
            }
            if (!m_GroundEnd.Equals(m_Hit))
            {
                m_LengthStanding = true;
                bool loose = m_Base.Kind == LiftLineEndKind.LooseEnd;
                m_LengthBlocks |= math.distance(from.xz, m_GroundEnd.xz) < LiftLineInput.MinLengthM(m_C, !loose, loose);
            }
        }

        /// <summary>The ground every LiftLengthRules.StepM from <paramref name="from"/> toward <paramref name="to"/>, over the first
        /// <paramref name="lengthM"/>. False without a finite length.</summary>
        private bool ReadGround(TerrainHeightData hd, float3 from, float3 to, float lengthM)
        {
            float d = math.distance(from.xz, to.xz);
            if (!(lengthM > 0f) || !math.isfinite(lengthM) || !(d > 0f))
                return false;
            int n = math.min(m_LimitGround.Length, (int)math.ceil(lengthM / LiftLengthRules.StepM) + 2);
            for (int i = 0; i < m_LimitGround.Length; i++)
                m_LimitGround[i] = i < n ? TerrainUtils.SampleHeight(ref hd, math.lerp(from, to, i * LiftLengthRules.StepM / d)) : m_LimitGround[n - 1];
            return true;
        }

        private Game.UI.Localization.LocalizedString LengthNotice() => T("TOO_LONG", ("MAX", M(LiftLengthRules.MaxM(m_Type?.Id))));
    }
}
