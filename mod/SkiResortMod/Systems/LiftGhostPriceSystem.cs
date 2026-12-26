// The price at the cursor is the whole lift's: the parts that the lift tool's preview leaves out go onto a station of it, before the game
// adds the prices up. In the tool's own update that was one frame late, so the price jumped with every new preview.
// Phase (load-bearing): UITooltip, before TempCostTooltipSystem (Mod.cs). Engine notes: EngineNotes/LiftLineToolSystem.md (One act, Price)

using Game;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftGhostPriceSystem : GameSystemBase
    {
        private LiftLineToolSystem m_Tool;
        private ErrorLatch m_Error;   // tripped = off until the next load
        private int m_PerfSlot;       // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<LiftLineToolSystem>();
            Mod.Log.Info($"{nameof(LiftGhostPriceSystem)} created");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftGhostPriceSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !m_Tool.IsActive)
                return;
            try
            {
                m_Tool.PriceGhost();
            }
            catch (System.Exception e)
            {
                m_Error.Fail(nameof(LiftGhostPriceSystem), " - the price at the cursor leaves out parts of the lift until the next game load", e);
            }
        }
    }
}
