// StationFacingRefusalSystem, the T-bar part: refuses a T-bar bottom station on a slope that its line could not leave.
// The station cuts into the hill (its height: StationAlign.LevelPlane), so it leaves a bank on the line side. The verdict is
// LiftLineInput.TBarBaseRefusal, the rule of the lift tool itself: a station that may stand here never gets TBAR_BASE from its line, and
// the hill beside it is not too steep or tilted for every line.
// A station that joins a line's end is not judged (that line was accepted), nor is one that stands where it stood. A station that is
// being moved is judged on the hill without its old pad (TBarBareHill).
// The tooltip shows the lift tool's sentence (RefusalTooltipSystem). One plan per new position of the preview.

using Colossal.Entities;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class StationFacingRefusalSystem
    {
        private readonly LiftTowerPlanner m_BasePlanner = new LiftTowerPlanner();
        private TerrainSystem m_Terrain;
        private TBarBareHill m_BareHill;
        private Transform m_JudgedAt;      // the last position judged, and its verdict
        private bool m_Judged;
        private TBarRefusal m_BaseRefusal;
        private PowerJoinEpisode m_BankEpisode;

        /// <summary>Why the last evaluation refused a T-bar bottom station for its ground, else None (the tooltip reads it).</summary>
        internal TBarRefusal RefusingBankNow { get; private set; }

        private bool RefusesBank(Entity station, StationDef def, in Transform at)
        {
            if (def.LiftTypeId != "tbar" || def.Role != StationRole.Base)
                return false;
            Entity original = EntityManager.GetComponentData<Temp>(station).m_Original;
            bool moved = EntityManager.TryGetComponent(original, out Transform stood);
            if (moved && stood.Equals(at))
                return false;
            if (m_Judged && m_JudgedAt.Equals(at))
                return m_BaseRefusal != TBarRefusal.None;
            m_Terrain ??= World.GetOrCreateSystemManaged<TerrainSystem>();
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return false;
            float3 o = at.m_Position;
            quaternion r = at.m_Rotation;
            float Terrain(float3 p) => TerrainUtils.SampleHeight(ref hd, p);
            System.Func<float3, float> bare = moved ? (m_BareHill ??= new TBarBareHill(World)).Under(def, original, in stood) : null;
            m_BaseRefusal = LiftLineInput.TBarBaseRefusal(def, o.y, (z, x) =>
            {
                float3 p = o + math.mul(r, new float3(x, 0f, z));
                return moved ? StationAlign.BareGround(def, stood.m_Position, stood.m_Rotation, p, Terrain, bare) : Terrain(p);
            }, m_BasePlanner, o, r);
            m_JudgedAt = at;
            m_Judged = true;
            return m_BaseRefusal != TBarRefusal.None;
        }

        private void SettleBank(string what)
        {
            RefusingBankNow = what != null ? m_BaseRefusal : TBarRefusal.None;
            if (TempRefusal.Step(ref m_BankEpisode, what != null, "StationBank"))
                Mod.Log.Info($"StationBank: REFUSED — {what}; shown red, cannot be placed (no T-bar can leave it: {m_BaseRefusal})");
        }
    }
}
