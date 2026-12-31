// Asks what a Ski Bus Stop on the cursor would do to the ride (SkiCoachSystem.Preview). SkiParkingRingTooltipSystem shows the answer, and
// SkiBusRoadOverlaySystem the route that the stop would share. The place comes from SkiAreaRingOverlaySystem.Depot, a frame of lag at most.
// Phase ModificationEnd: paused or not, and after the frame's barriers. The object tool makes and removes entities there in the same frames, so
// the entities of the road searches add no wait of their own. Game mode only. An exception switches it off until the next load.

using System;
using Game;
using Unity.Entities;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBusRidePreviewSystem : GameSystemBase
    {
        private SkiAreaRingOverlaySystem m_Rings;
        private SkiCoachSystem m_Coaches;
        private bool m_Game, m_Disabled, m_On;
        private float m_LastSeen;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Rings = World.GetOrCreateSystemManaged<SkiAreaRingOverlaySystem>();
            m_Coaches = World.GetOrCreateSystemManaged<SkiCoachSystem>();
            Mod.Log.Info($"{nameof(SkiBusRidePreviewSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = m_On = false;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBusRidePreviewSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Game)
                return;
            SkiAreaRingOverlaySystem.DepotInHand depot = m_Rings.Depot;
            bool inTown = depot.Shown && m_Rings.DepotSpot == SkiDayRules.DepotSpot.InTown;
            if (!inTown && !m_On)
                return;
            try
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (inTown)
                {
                    m_On = true;
                    m_LastSeen = now;
                    if (depot.Road != Entity.Null)
                        m_Coaches.TendPreview(new SkiCoachSystem.PreviewSpot { Sign = depot.Sign, Road = depot.Road, Moved = depot.Moved, At = depot.At, Station = depot.Station }, now);
                }
                else if (now - m_LastSeen > SkiBusWalkRules.HoldSeconds)   // the object tool shows no building in some frames
                {
                    m_On = false;
                    m_Coaches.EndPreview();
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Coaches.EndPreview();
                m_Error.Fail(nameof(SkiBusRidePreviewSystem), ", no line says what a new Ski Bus Stop does to the ride until the next game load", e);
            }
        }
    }
}
