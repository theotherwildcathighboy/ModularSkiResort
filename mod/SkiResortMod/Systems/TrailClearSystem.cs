// Clears the spine trails when a city loads. The vanilla ClearSystem destroys only entities that carry one of its 20 component
// types (PrefabRef, LoadedIndex, ...; ClearSystem.cs:23-50, 1.7.0f1), so a prefab-less trail entity survived a load from inside a city.
// Without it, a save loaded from inside a city came up with the session's trails beside the file's (the session's copies with a dead sign link,
// the [relink] line).
// This system runs in the same phase, right before ClearSystem (Deserialize, LoadGameSystem.cs:53), and destroys every SkiTrail entity.
// DestroyEntity is right here, not the Deleted tag: no system runs between the clear and the deserialize, and the NameSystem's table is
// replaced by the load (gate TRAILDEL marker). Logs one line when it cleared anything.

using Game;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailClearSystem : GameSystemBase
    {
        private EntityQuery m_Trails;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = GetEntityQuery(ComponentType.ReadOnly<SkiTrail>());
            Mod.Log.Info($"{nameof(TrailClearSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailClearSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Trails.IsEmptyIgnoreFilter)
                return;
            int n = m_Trails.CalculateEntityCount();
            EntityManager.DestroyEntity(m_Trails);   // TRAILDEL-OK: load clear before deserialize, as the vanilla ClearSystem (header)
            Mod.Log.Info($"Trail [clear] load: {n} trail entit(ies) of the previous city destroyed before the deserialize");
        }
    }
}
