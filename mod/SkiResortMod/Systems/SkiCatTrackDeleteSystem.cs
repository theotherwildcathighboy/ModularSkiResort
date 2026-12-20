// The hub row's cat track delete, applied where vanilla sees it. The hub runs in UIUpdate, after ModificationSystem in MainLoop
// (Game.Common/SystemOrder.cs:58-67). CleanUpSystem destroys Deleted entities right after MainLoop
// (Game.SceneFlow/GameManager.cs:2391-2399). A Deleted tag added from the hub would be gone before Game.Areas.SearchSystem (Modification5,
// SystemOrder.cs:200) reads it. The destroyed area stays in the search tree, and a later Burst job crashes on it.
// Scheduling (load-bearing): UpdateBefore<SkiCatTrackDeleteSystem, SubElementDeleteSystem>(PostTool). This is the Delete all anchor.
// PostTool runs every frame, paused included (Game.Tools/ToolSystem.cs:251-257). Gate: tools/check-ui-phase-deletes.js.
// A trail cat track goes through TrailSystem (its fee refunded, undoable). An area cat track (1.0.x) is deleted like the bulldozer: the
// game-mode bulldozer cannot pick a Space area (BulldozeToolSystem.cs:1495-1500, RaycastJobs.cs:113). The ground stays graded, no refund.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCatTrackDeleteSystem : GameSystemBase
    {
        private readonly List<KeyValuePair<Entity, string>> m_Queue = new List<KeyValuePair<Entity, string>>();
        private TrailSystem m_Trails;
        private SkiPrefabCatalogSystem m_Catalog;

        /// <summary>Queues one delete for this frame's or the next frame's PostTool.</summary>
        public void Request(Entity run, string why) => m_Queue.Add(new KeyValuePair<Entity, string>(run, why));

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            Mod.Log.Info($"{nameof(SkiCatTrackDeleteSystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            // A request never crosses a load
            m_Queue.Clear();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiCatTrackDeleteSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Queue.Count == 0)
                return;
            foreach (KeyValuePair<Entity, string> request in m_Queue)
                Delete(request.Key, request.Value);
            m_Queue.Clear();
        }

        private void Delete(Entity e, string why)
        {
            if (m_Trails.IsLiveTrail(e) && EntityManager.GetComponentData<SkiTrail>(e).m_Kind == TrailRules.TrailCatTrack)
            {
                m_Trails.RequestDelete(e, "hub row: " + why);
                Mod.Log.Info($"Cat track [delete]: trail {SkiLog.Ent(e)} queued ({why}); the ground stays graded");
                return;
            }
            Entity prefab = m_Catalog.EntityOf(SkiCatalog.Names.RunCatTrack);
            if (e == Entity.Null || prefab == Entity.Null || !EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e) ||
                EntityManager.HasComponent<Temp>(e) || !EntityManager.TryGetComponent(e, out PrefabRef pr) || pr.m_Prefab != prefab)
            {
                Mod.Log.Info($"Cat track [delete]: {SkiLog.Ent(e)} is not a live cat track ({why}): nothing deleted");
                return;
            }
            RunAreaEmit.DeleteLikeBulldozer(EntityManager, e);
            Mod.Log.Info($"Cat track [delete]: DELETED area cat track {SkiLog.Ent(e)} ({why}); the ground stays graded, no refund");
        }
    }
}
