// SkiCoachLiverySystem: the ski coach livery on game 1.7 (1.0.5 hotfix, AUDIT row 7; decompile 1.7.0f1).
//
// Why: the coach (SkiCoachBus) is vanilla Bus01's meshes with two decal sub-objects (SkiBusDecal / SkiBusRoofDecal, decal meshes with
// DecalProperties.m_LayerMask 8 = Vehicles). 1.7 stops decal reception on every mesh whose decal layer has none of bits 0-2
// (ManagedBatchSystem.MaterialKey.receivesDecals, ManagedBatchSystem.cs:77-87; the material leaves the decal render queue and gets
// _SupportDecals 0, :162-176, :1313-1321, :1498-1502). A vehicle mesh's layer is Vehicles only (ObjectInitializeSystem.cs:1446-1449,
// :1487-1490). So the livery decals still draw but nothing receives them: the coach drives plain.
// What: once per load, in Deserialize (before any culling builds a coach batch), each mesh of the coach prefab whose MeshData.m_DecalLayer
// is Vehicles without bits 0-2 gets DecalLayers.Buildings added. receivesDecals is then true and the material keeps the 1.6.4 decal path;
// our Vehicles-mask decals match the Vehicles bit as before. The batch material key is built from MeshData.m_DecalLayer when a mesh's
// group is first made (ManagedBatchSystem.cs:1119-1120), so the write must precede the first coach on screen: Deserialize does.
// Cost / side effect: the meshes are vanilla Bus01's, so vanilla buses become decal receivers again too, as they were on 1.6.4 (an extra
// Buildings bit: a building decal volume a bus drives through can now tint it; vanilla building decals sit on walls, so rarely). Prefab
// data in memory only: nothing is saved, nothing changes with the mod off.
// Log: one "Coach [livery]" line per load (patched / already / missing). An exception logs one "!!!" line; the coach then drives plain.
// Mod.cs: UpdateAfter<SkiCoachLiverySystem, RequiredComponentSystem>(Deserialize).

using System;
using Colossal.Entities;
using Game;
using Game.Prefabs;
using Game.Rendering;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachLiverySystem : GameSystemBase
    {
        /// <summary>The receiver bits ManagedBatchSystem.MaterialKey.receivesDecals tests (decalLayerMask &amp; 7).</summary>
        internal const DecalLayers ReceiverBits = DecalLayers.Terrain | DecalLayers.Roads | DecalLayers.Buildings;

        private PrefabSystem m_PrefabSystem;

        /// <summary>The last load's verdict (bridge / tests).</summary>
        internal string LastState { get; private set; } = "not run";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiCoachLiverySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                // PrefabID name-only: version-0 (SkiCoachBus; tools/check-prefab-id.js keeps it version-0)
                if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(CarPrefab), SkiCoachSystem.BusPrefabName), out PrefabBase p) ||
                    !m_PrefabSystem.TryGetEntity(p, out Entity coach) || !EntityManager.HasBuffer<SubMesh>(coach))
                {
                    LastState = "coach prefab missing";
                    Mod.Log.Warn($"Coach [livery]: prefab {SkiCoachSystem.BusPrefabName} not found or has no meshes; livery reception not set");
                    return;
                }
                DynamicBuffer<SubMesh> meshes = EntityManager.GetBuffer<SubMesh>(coach, isReadOnly: true);
                int patched = 0, already = 0;
                var sb = new System.Text.StringBuilder();
                // Copy the mesh entities first: SetComponentData on another entity may not invalidate this buffer, but stay safe.
                var list = new Entity[meshes.Length];
                for (int i = 0; i < meshes.Length; i++)
                    list[i] = meshes[i].m_SubMesh;
                foreach (Entity mesh in list)
                {
                    if (!EntityManager.TryGetComponent(mesh, out MeshData data))
                        continue;
                    if ((data.m_DecalLayer & ReceiverBits) != 0)
                    {
                        already++;
                        continue;
                    }
                    DecalLayers old = data.m_DecalLayer;
                    data.m_DecalLayer |= DecalLayers.Buildings;
                    EntityManager.SetComponentData(mesh, data);
                    patched++;
                    sb.Append(sb.Length > 0 ? ", " : "").Append($"{m_PrefabSystem.GetPrefabName(mesh)} {old} -> {data.m_DecalLayer}");
                }
                LastState = $"patched {patched}, already {already}";
                Mod.Log.Info($"Coach [livery]: {patched} coach mesh(es) made decal receivers again{(sb.Length > 0 ? $" ({sb})" : "")}, " +
                             $"{already} already receiving (game 1.7 stops decals on vehicle-only meshes)");
            }
            catch (Exception e)
            {
                LastState = "EXCEPTION: " + e.GetType().Name;
                Mod.Log.Error($"!!! Coach [livery] EXCEPTION — the coach drives without its livery this load:\n{e}");
            }
        }
    }
}
