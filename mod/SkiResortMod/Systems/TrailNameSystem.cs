// Writes the trail names that TrailSystem queued (a typed rename, the custom name of an undone delete) at UIUpdate. NameSystem's
// SetCustomName makes an EndFrameBarrier command buffer: refused at PostTool, where TrailSystem runs ("Trying to create
// EntityCommandBuffer when it's not allowed"), allowed at UIUpdate (SkiSignNameSystem's rule,
// SystemOrder.cs:62 before UIUpdateSystem :67, 1.7.0f1). Registered right after SkiSignNameSystem (Mod.cs), so the catalog and the hub
// of the same frame read the new name. Game mode only. TrailSystem.FlushPendingNames catches per name: an exception never stops renames.

using Colossal.Serialization.Entities;
using Game;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailNameSystem : GameSystemBase
    {
        private TrailSystem m_Trails;
        private bool m_Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            Mod.Log.Info($"{nameof(TrailNameSystem)} created (trail names at UIUpdate)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailNameSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Game && m_Trails.PendingNameCount > 0)
                m_Trails.FlushPendingNames();
        }
    }
}
