// The trail tool's lot warning: the partial of TrailStrokeToolSystem that reads the lots of our resort buildings and marks a
// readout whose corridor crosses one (TrailLotRules, pure; TrailTooltipSystem shows "Crosses the lot of <building>" as a warning line).
// The lots are read at each stroke start and kept while the tool stays open: no building of ours can be placed, moved or removed while
// the trail tool is the active tool. A readout pays only TrailLotRules.FirstCrossed over the cached list.
// A warning, never a refusal: Create builds the trail as drawn (the player may want a trail past the lodge's yard).
// No log line in a timed region: the scan runs on the player's press.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Lots.md

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private struct LotPrefab
        {
            public string Name;
            public bool Station;
            public bool Sign;   // the Welcome Sign (TrailLotKinds.NamedAsSign)
        }

        private readonly List<TrailLot> m_Lots = new List<TrailLot>();
        private readonly List<string> m_LotPrefabNames = new List<string>();
        private readonly List<string> m_LotCustomNames = new List<string>();
        private readonly List<bool> m_LotSigns = new List<bool>();
        private readonly Dictionary<Entity, LotPrefab> m_LotPrefabs = new Dictionary<Entity, LotPrefab>();
        private readonly List<TrailShape> m_LotPieces = new List<TrailShape>();
        private EntityQuery m_LotQuery;
        private bool m_LotQueryMade;
        private SkiPrefabCatalogSystem m_LotCatalog;
        private Game.UI.NameSystem m_LotNames;
        private int m_LotsLogged = -1;

        /// <summary>The slowest lot scan this load (ms) and the lots cached now (the dev status line).</summary>
        internal double LotsMaxMs { get; private set; }
        internal int LotCount => m_Lots.Count;

        /// <summary>A load forgets the prefab table and the lots (they belong to the city).</summary>
        private void ForgetLots()
        {
            m_Lots.Clear();
            m_LotPrefabNames.Clear();
            m_LotCustomNames.Clear();
            m_LotSigns.Clear();
            m_LotPrefabs.Clear();
            m_LotsLogged = -1;
            LotsMaxMs = 0.0;
        }

        /// <summary>Our building prefabs of a lot kind (once per load, again while none resolved).</summary>
        private void ResolveLotPrefabs()
        {
            if (m_LotPrefabs.Count > 0)
                return;
            m_LotCatalog ??= World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            foreach (CatalogName n in SkiCatalog.AllPrefabNames())
            {
                if (!TrailLotKinds.Warns(n.Kind))
                    continue;
                if (m_LotCatalog.TryGetPrefab(n.TypeName, n.Name, out Entity prefab, out PrefabBase _) && prefab != Entity.Null)
                    m_LotPrefabs[prefab] = new LotPrefab { Name = n.Name, Station = n.Kind == CatalogKind.Station, Sign = TrailLotKinds.NamedAsSign(n.Kind) };
            }
        }

        /// <summary>Reads the lots of our resort buildings (the stroke start). Main thread.</summary>
        private void RefreshLots(string why)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            ResolveLotPrefabs();
            if (!m_LotQueryMade)
            {
                m_LotQueryMade = true;
                m_LotQuery = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>(),
                                  ComponentType.ReadOnly<Game.Objects.Transform>() },
                    None = new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
                });
            }
            m_Lots.Clear();
            m_LotPrefabNames.Clear();
            m_LotCustomNames.Clear();
            m_LotSigns.Clear();
            int scanned = 0, stations = 0;
            if (m_LotPrefabs.Count > 0)
            {
                m_LotNames ??= World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
                EntityManager em = EntityManager;
                using (NativeArray<Entity> buildings = m_LotQuery.ToEntityArray(Allocator.Temp))
                using (NativeArray<PrefabRef> prefabs = m_LotQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                {
                    scanned = buildings.Length;
                    for (int i = 0; i < buildings.Length; i++)
                    {
                        if (!m_LotPrefabs.TryGetValue(prefabs[i].m_Prefab, out LotPrefab lp))
                            continue;
                        if (!em.TryGetComponent(prefabs[i].m_Prefab, out BuildingData bd))
                            continue;
                        Game.Objects.Transform t = em.GetComponentData<Game.Objects.Transform>(buildings[i]);
                        if (!math.all(math.isfinite(t.m_Position)))
                            continue;
                        float3 right = math.mul(t.m_Rotation, new float3(1f, 0f, 0f));
                        float3 fwd = math.mul(t.m_Rotation, new float3(0f, 0f, 1f));
                        m_Lots.Add(TrailLot.Of(t.m_Position.xz, right.xz, fwd.xz, bd.m_LotSize, lp.Station));
                        m_LotPrefabNames.Add(lp.Name);
                        m_LotCustomNames.Add(m_LotNames.TryGetCustomName(buildings[i], out string custom) && !string.IsNullOrEmpty(custom) ? custom : null);
                        m_LotSigns.Add(lp.Sign);
                        if (lp.Station)
                            stations++;
                    }
                }
            }
            double ms = SkiFrameCost.Ms(t0);
            if (ms > LotsMaxMs)
                LotsMaxMs = ms;
            if (m_Lots.Count != m_LotsLogged)
            {
                m_LotsLogged = m_Lots.Count;
                Mod.Log.Info($"{Tag} [lots] {m_Lots.Count} resort building lot(s) a stroke is warned about ({stations} lift station(s), exempt " +
                             $"where a trail end meets them), read in {ms:F2} ms over {scanned} building(s), {m_LotPrefabs.Count} prefab(s) of ours ({why})");
            }
        }

        /// <summary>The readout's lot line: the first lot the shape crosses and how many.</summary>
        private void LotsOf(Live live, TrailShape shape)
        {
            int k = TrailLotRules.FirstCrossed(shape, m_Lots, out int count);
            SetLot(live, k, count);
        }

        /// <summary>A pending trail of several pieces: the lots every piece Create builds crosses (the dragged piece as previewed).</summary>
        private void PendingLots(Live live, TrailShape preview)
        {
            m_LotPieces.Clear();
            for (int i = 0; i < m_Pending.Count; i++)
                m_LotPieces.Add(i == m_DragPiece && preview != null ? preview : m_Pending[i]);
            int k = TrailLotRules.FirstCrossed(m_LotPieces, m_Lots, out int count);
            m_LotPieces.Clear();
            SetLot(live, k, count);
        }

        private void SetLot(Live live, int k, int count)
        {
            bool hit = k >= 0 && k < m_Lots.Count;
            live.LotCount = hit ? count : 0;
            live.LotPrefab = hit ? m_LotPrefabNames[k] : null;
            live.LotCustomName = hit ? m_LotCustomNames[k] : null;
            live.LotSign = hit && m_LotSigns[k];
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeLotsTypes()
        {
            GetComponentLookup<Game.Buildings.Extension>(isReadOnly: true);   // from here on: the lots job of TrailStrokeToolSystem.Guide.cs
            GetComponentLookup<BuildingData>(isReadOnly: true);
            GetComponentLookup<Game.Tools.Temp>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Building>(isReadOnly: true);
            GetComponentLookup<PrefabRef>(isReadOnly: true);
            GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
        }
    }
}
