// Every lift line tower shows its own number. Pure rules, tables and the per-owner diff: TowerNumberTiles.cs.
// Per numbered tower and plate face, 1-3 one-quad tile objects cover the baked height numeral with the tower's order number. The
// tiles are vanilla object entities: Owner = the tower, Secondary, Elevation(local y, flags 0). The baked plate is the fallback:
// with the tile prefabs absent this system writes nothing and logs one line per load.
// Headed towers: when the tower carries a TrainPitch with a head (TrainPitchSystem), the system poses every tile
// through the head (LiftAlignMath.HeadPose about the Head bone's pivot). A GD tower whose prefab no longer carries the beacon row gets
// the beacon (TowerNumberTiles.Beacons) as one more Secondary object on the head. A head pose change re-arms the pass (OnHeadsChanged).
// The per-owner diff then moves the tiles (delete + create, as a renumber).
// Never: Temp or Deleted towers, towers whose prefab has no plate row (counted in the order, not tiled), and Editor mode.
// Log discipline: one ARMED / OFF line per load, one line per pass that changed anything, a one-shot "!!!" catch.
// Mod.cs: UpdateAfter<TowerNumberTileSystem, LiftCensusSystem>(Modification4B), before Modification5 (the references system).
// Engine notes: EngineNotes/TowerNumberTileSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TowerNumberTileSystem : GameSystemBase
    {
        internal const int SettleFrames = 20;

        private PrefabSystem m_PrefabSystem;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private LiftTowerDiagSystem m_Diag;
        private EntityQuery m_UpdatedOwned;
        private EntityQuery m_TilePrefabScan;

        private bool m_Armed, m_Disabled;
        private int m_Frame, m_DirtyFrame;
        private readonly CensusTrigger m_Trigger = new CensusTrigger();

        // Tile prefabs, resolved lazily once per load: [cls * 11 + glyph + 1] (TowerNumberTiles.Key).
        private bool m_Resolved;
        private Entity[] m_Tile = new Entity[0];
        private bool[] m_ClassReady = new bool[0];
        private readonly Dictionary<Entity, int> m_KeyByTilePrefab = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, int> m_PlateByTowerPrefab = new Dictionary<Entity, int>();   // -1 = no plate row
        private Entity m_Beacon;                                                                          // SkiBeaconRed, or Null
        private readonly Dictionary<Entity, int> m_BeaconByTowerPrefab = new Dictionary<Entity, int>();  // -1 = none to write

        private readonly List<TowerNumberTiles.TileSpec> m_Desired = new List<TowerNumberTiles.TileSpec>();
        private readonly List<TowerNumberTiles.Slot> m_Slots = new List<TowerNumberTiles.Slot>();
        private readonly List<TowerNumberTiles.Existing> m_Existing = new List<TowerNumberTiles.Existing>();
        private readonly List<Entity> m_ExistingEntities = new List<Entity>();
        private readonly List<int> m_Del = new List<int>(), m_Add = new List<int>();
        private int m_BuffersAdded, m_Passes;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Diag = World.GetOrCreateSystemManaged<LiftTowerDiagSystem>();
            m_UpdatedOwned = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Updated>(),
                              ComponentType.ReadOnly<SubObject>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Secondary>() },
            });
            m_TilePrefabScan = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            Mod.Log.Info($"{nameof(TowerNumberTileSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Trigger.Reset();
            m_Frame = 0;
            m_DirtyFrame = 0;
            m_Resolved = false;
            m_KeyByTilePrefab.Clear();
            m_PlateByTowerPrefab.Clear();
            m_Beacon = Entity.Null;
            m_BeaconByTowerPrefab.Clear();
            m_BuffersAdded = 0;
            m_Passes = 0;
            if (!m_Armed)
                SkiLogLine.NotArmed("Towers [numbers]", mode);
        }

        /// <summary>Called by LiftCensusSystem after each build with its line edges (main thread, no ECS read here).</summary>
        internal void OnCensusBuilt(List<LiftCensus.Edge> edges)
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Trigger.TakeCensus(edges);
            m_DirtyFrame = m_Frame;
        }

        /// <summary>Called by TrainPitchSystem when a pass changed the head pitch of <paramref name="towers"/> headed tower(s): the tiles on
        /// those heads move with them.</summary>
        internal void OnHeadsChanged(int towers)
        {
            if (!m_Armed || m_Disabled)
                return;
            Arm("head pitch, " + towers + " tower(s)");
        }

        private void Arm(string why)
        {
            m_Trigger.Arm(why);
            m_DirtyFrame = m_Frame;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TowerNumberTileSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Frame++;
            try
            {
                if (m_Resolved && m_KeyByTilePrefab.Count > 0 && !m_UpdatedOwned.IsEmptyIgnoreFilter && PlatedTowerUpdated())
                    Arm("tower updated");
                if (!m_Trigger.Dirty || m_Frame - m_DirtyFrame < SettleFrames)
                    return;
                m_Trigger.Dirty = false;
                Pass(m_Trigger.Why);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! Towers [numbers]: {e.GetType().Name}: {e.Message} — disabled for this load (baked plates stay)\n{e}");
            }
        }

        private bool PlatedTowerUpdated()
        {
            NativeArray<Entity> upd = m_UpdatedOwned.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < upd.Length; i++)
                    if (PlateOf(EntityManager.GetComponentData<PrefabRef>(upd[i]).m_Prefab) >= 0)
                        return true;
                return false;
            }
            finally
            {
                upd.Dispose();
            }
        }


        private void Resolve()
        {
            if (m_Resolved)
                return;
            m_Resolved = true;
            int nc = TowerNumberTiles.Classes.Length;
            m_Tile = new Entity[nc * TowerNumberTiles.GlyphsPerClass];
            m_ClassReady = new bool[nc];
            var missing = new List<string>();
            Dictionary<string, Entity> scan = null;
            for (int c = 0; c < nc; c++)
            {
                bool ready = true;
                for (int g = TowerNumberTiles.Blank; g <= 9; g++)
                {
                    string name = TowerNumberTiles.PrefabName(c, g);
                    Entity pe = Entity.Null;
                    if (m_PrefabSystem.TryGetPrefab(new PrefabID("StaticObjectPrefab", name), out PrefabBase pb))
                        m_PrefabSystem.TryGetEntity(pb, out pe);
                    if (pe == Entity.Null)
                    {
                        scan = scan ?? ScanObjectPrefabs();
                        scan.TryGetValue(name, out pe);
                    }
                    if (pe == Entity.Null || !EntityManager.TryGetComponent(pe, out ObjectData od) || !od.m_Archetype.Valid)
                    {
                        ready = false;
                        missing.Add(name);
                        continue;
                    }
                    m_Tile[TowerNumberTiles.Key(c, g)] = pe;
                }
                m_ClassReady[c] = ready;
                if (ready)
                    for (int g = TowerNumberTiles.Blank; g <= 9; g++)
                        m_KeyByTilePrefab[m_Tile[TowerNumberTiles.Key(c, g)]] = TowerNumberTiles.Key(c, g);
            }
            // A name-only PrefabID finds the beacon on the pack only because it is a version-0 prefab (check-prefab-id.js); the scan
            // covers a dev world and an Editor re-save, as for the tiles above.
            Entity be = Entity.Null;
            if (m_PrefabSystem.TryGetPrefab(new PrefabID("StaticObjectPrefab", TowerNumberTiles.BeaconPrefab), out PrefabBase bp))
                m_PrefabSystem.TryGetEntity(bp, out be);
            if (be == Entity.Null)
            {
                scan = scan ?? ScanObjectPrefabs();
                scan.TryGetValue(TowerNumberTiles.BeaconPrefab, out be);
            }
            if (be != Entity.Null && EntityManager.TryGetComponent(be, out ObjectData bod) && bod.m_Archetype.Valid)
            {
                m_Beacon = be;
                m_KeyByTilePrefab[be] = TowerNumberTiles.BeaconKey;
            }
            var ready1 = new List<string>();
            for (int c = 0; c < nc; c++)
                if (m_ClassReady[c])
                    ready1.Add(TowerNumberTiles.Classes[c].Id);
            if (ready1.Count == 0)
                Mod.Log.Info($"Towers [numbers]: OFF — no tile prefab set is loaded ({missing.Count} of {nc * TowerNumberTiles.GlyphsPerClass} " +
                             $"missing, e.g. {missing[0]}; import pending): the towers show their baked plates, nothing is written");
            else
                SkiLog.Armed("Towers [numbers]", $"Towers [numbers]: ARMED — classes {string.Join(", ", ready1)} (tiles 1..{TowerNumberTiles.MaxNumber}, wrap)" +
                             (missing.Count > 0 ? $"; {missing.Count} prefab(s) missing, e.g. {missing[0]}: that class keeps its baked plates" : string.Empty));
        }

        private Dictionary<string, Entity> ScanObjectPrefabs()
        {
            var map = new Dictionary<string, Entity>(StringComparer.Ordinal);
            NativeArray<Entity> all = m_TilePrefabScan.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < all.Length; i++)
                {
                    string n = m_PrefabSystem.GetPrefabName(all[i]);
                    if (n != null && n.StartsWith("SkiNumTile", StringComparison.Ordinal) && !map.ContainsKey(n))
                        map[n] = all[i];
                }
            }
            finally
            {
                all.Dispose();
            }
            return map;
        }

        private int PlateOf(Entity towerPrefab)
        {
            if (m_PlateByTowerPrefab.TryGetValue(towerPrefab, out int idx))
                return idx;
            idx = -1;
            string name = m_PrefabSystem.GetPrefabName(towerPrefab);
            for (int i = 0; i < TowerNumberTiles.Plates.Length; i++)
                if (string.Equals(TowerNumberTiles.Plates[i].Prefab, name, StringComparison.Ordinal))
                    idx = i;
            m_PlateByTowerPrefab[towerPrefab] = idx;
            return idx;
        }

        /// <summary>The TowerNumberTiles.Beacons index whose beacon the code writes on this tower prefab's head. It is -1 when it has none, the
        /// beacon prefab is not loaded, or the prefab still carries its ObjectSubObjects beacon row (the engine places that one).</summary>
        private int BeaconOf(Entity towerPrefab)
        {
            if (m_BeaconByTowerPrefab.TryGetValue(towerPrefab, out int idx))
                return idx;
            idx = -1;
            string name = m_PrefabSystem.GetPrefabName(towerPrefab);
            for (int i = 0; i < TowerNumberTiles.Beacons.Length && m_Beacon != Entity.Null; i++)
                if (string.Equals(TowerNumberTiles.Beacons[i].Prefab, name, StringComparison.Ordinal))
                    idx = i;
            if (idx >= 0 && EntityManager.TryGetBuffer(towerPrefab, true, out DynamicBuffer<Game.Prefabs.SubObject> rows))
                for (int i = 0; i < rows.Length; i++)
                    if (rows[i].m_Prefab == m_Beacon)
                        idx = -1;
            m_BeaconByTowerPrefab[towerPrefab] = idx;
            return idx;
        }


        private void Pass(string why)
        {
            Resolve();
            if (m_KeyByTilePrefab.Count == 0)
                return;                                   // OFF (logged once by Resolve)
            long t0 = Stopwatch.GetTimestamp();
            m_Passes++;
            int lines = 0, numbered = 0, created = 0, deleted = 0, skippedLines = 0, untiled = 0;
            var seen = new HashSet<Entity>();
            List<List<LiftCensus.Edge>> comps = LiftTowerDiagSystem.Components(m_Trigger.Edges);
            for (int c = 0; c < comps.Count; c++)
            {
                List<LiftCensus.Edge> comp = comps[c];
                bool stale = false;
                for (int i = 0; i < comp.Count && !stale; i++)
                {
                    Entity edge = LiftCensusSystem.Ent(comp[i].Id);
                    stale = !EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge);
                }
                if (stale)
                    continue;                             // a newer census build carries the replacement
                List<List<LiftTowerDiagSystem.Hop>> paths = m_Diag.Paths(comp);
                bool any = false;
                for (int p = 0; p < paths.Count; p++)
                {
                    int r = NumberPath(paths[p], seen, ref numbered, ref created, ref deleted, ref untiled);
                    if (r < 0)
                        skippedLines++;
                    else
                        any = true;
                }
                if (any)
                    lines++;
            }
            float ms = (float)SkiFrameCost.Ms(t0);
            if (created + deleted > 0 || m_Passes == 1 || skippedLines > 0)
                Mod.Log.Info($"Towers [numbers]: pass {m_Passes} ({why}): {lines} line(s), {numbered} tower(s) numbered, tiles +{created} / -{deleted}" +
                             (untiled > 0 ? $", {untiled} tower(s) without a plate row (not tiled)" : string.Empty) +
                             (skippedLines > 0 ? $", {skippedLines} path(s) with no station role at either end (left as they are)" : string.Empty) +
                             (m_BuffersAdded > 0 ? $", SubObject buffers added so far {m_BuffersAdded}" : string.Empty) +
                             $" ({ms:F2} ms)");
        }

        /// <summary>Numbers one path's towers and reconciles their tiles. -1 = no base known (path left alone).</summary>
        private int NumberPath(List<LiftTowerDiagSystem.Hop> path, HashSet<Entity> seen, ref int numbered, ref int created, ref int deleted,
                               ref int untiled)
        {
            int n = path.Count;
            if (n < 2)
                return 0;
            int roleA = StationRoleOf(path[0].Node), roleB = StationRoleOf(path[n - 1].Node);
            if (roleA < 0 && roleB < 0)
                return -1;
            bool baseFirst = !(roleA == (int)StationRole.Top || roleB == (int)StationRole.Base);
            var along = new List<float>();
            var towers = new List<Entity>();
            float s = 0f;
            float3 prev = default;
            for (int i = 0; i < n; i++)
            {
                if (!EntityManager.TryGetComponent<Game.Net.Node>(path[i].Node, out var node))
                    continue;
                if (i > 0)
                    s += math.distance(prev.xz, node.m_Position.xz);
                prev = node.m_Position;
                if (i == 0 || i == n - 1)
                    continue;                             // station stub nodes: not line towers
                Entity tower = TowerOf(path[i].Node);
                if (tower == Entity.Null || !seen.Add(tower))
                    continue;
                along.Add(s);
                towers.Add(tower);
            }
            if (!baseFirst)
                for (int i = 0; i < along.Count; i++)
                    along[i] = s - along[i];
            int[] num = TowerNumberTiles.DisplayNumbers(along);
            for (int i = 0; i < towers.Count; i++)
            {
                int r = ReconcileTower(towers[i], num[i], ref created, ref deleted);
                if (r > 0)
                    numbered++;
                else if (r < 0)
                    untiled++;
            }
            return towers.Count;
        }

        /// <summary>1 = numbered, 0 = skipped (Temp / class not loaded), -1 = no plate row.</summary>
        private int ReconcileTower(Entity tower, int number, ref int created, ref int deleted)
        {
            if (EntityManager.HasComponent<Temp>(tower) || EntityManager.HasComponent<Deleted>(tower) ||
                !EntityManager.TryGetComponent(tower, out PrefabRef tp) || !EntityManager.TryGetComponent(tower, out Transform tt))
                return 0;
            int pi = PlateOf(tp.m_Prefab);
            if (pi < 0)
                return -1;
            TowerNumberTiles.TowerPlate plate = TowerNumberTiles.Plates[pi];
            if (!m_ClassReady[plate.Class])
                return 0;
            TowerNumberTiles.Desired(plate, number, m_Desired, m_Slots);
            if (EntityManager.TryGetComponent(tower, out TrainPitch head) && head.m_Headed)
            {
                int bi = BeaconOf(tp.m_Prefab);
                if (bi >= 0)
                    m_Desired.Add(new TowerNumberTiles.TileSpec
                    {
                        Key = TowerNumberTiles.BeaconKey, Class = -1, Glyph = TowerNumberTiles.Blank,
                        LocalPos = TowerNumberTiles.Beacons[bi].LocalPos, LocalRot = quaternion.identity,
                    });
                if (plate.OnHead)
                    TowerNumberTiles.PoseThroughHead(m_Desired, head.m_HeadPivot, head.m_HeadFrame, head.m_Head);
            }

            // the prefab row's beacon (the engine's sub-object) is never ours to diff
            ReadTiles(EntityManager, tower, tt, m_KeyByTilePrefab, m_Existing, m_ExistingEntities, BeaconOf(tp.m_Prefab) < 0 ? TowerNumberTiles.BeaconKey : -1);
            TowerNumberTiles.Reconcile(m_Existing, m_Desired, m_Del, m_Add);
            for (int i = 0; i < m_Del.Count; i++)
                EntityManager.AddComponent<Deleted>(m_ExistingEntities[m_Del[i]]);
            deleted += m_Del.Count;
            if (m_Add.Count > 0 && !EntityManager.HasBuffer<SubObject>(tower))
            {
                EntityManager.AddBuffer<SubObject>(tower);   // before the first Created child (references system, Modification5)
                m_BuffersAdded++;
            }
            for (int i = 0; i < m_Add.Count; i++)
            {
                TowerNumberTiles.TileSpec spec = m_Desired[m_Add[i]];
                CreateTile(EntityManager, tower, tt, spec.Key == TowerNumberTiles.BeaconKey ? m_Beacon : m_Tile[spec.Key], spec);
            }
            created += m_Add.Count;
            return 1;
        }

        /// <summary>The tiles that <paramref name="owner"/> has now: its sub-objects whose prefab is in <paramref name="keys"/>, less the key
        /// <paramref name="skip"/>. Also for the board of a Ski Bus Station.</summary>
        internal static void ReadTiles(EntityManager em, Entity owner, in Transform at, Dictionary<Entity, int> keys, List<TowerNumberTiles.Existing> into, List<Entity> entities, int skip = -1)
        {
            into.Clear();
            entities.Clear();
            quaternion inv = math.inverse(at.m_Rotation);
            if (!em.TryGetBuffer(owner, true, out DynamicBuffer<SubObject> subs))
                return;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity e = subs[i].m_SubObject;
                if (em.HasComponent<Deleted>(e) || !em.TryGetComponent(e, out PrefabRef its) || !keys.TryGetValue(its.m_Prefab, out int key) || key == skip ||
                    !em.TryGetComponent(e, out Transform there))
                    continue;
                into.Add(new TowerNumberTiles.Existing { Key = key, LocalPos = math.mul(inv, there.m_Position - at.m_Position) });
                entities.Add(e);
            }
        }

        /// <summary>One tile on <paramref name="owner"/>, which has a SubObject buffer already.</summary>
        internal static void CreateTile(EntityManager em, Entity owner, in Transform at, Entity prefab, in TowerNumberTiles.TileSpec spec)
        {
            EntityArchetype arch = em.GetComponentData<ObjectData>(prefab).m_Archetype;
            var one = new NativeArray<Entity>(1, Allocator.Temp);   // the (archetype, array) overload: PowerBridgeSystem's idiom
            em.CreateEntity(arch, one);
            Entity e = one[0];
            one.Dispose();
            em.AddComponentData(e, new Owner(owner));
            em.SetComponentData(e, new PrefabRef(prefab));
            em.SetComponentData(e, ObjectUtils.LocalToWorld(at, spec.LocalPos, spec.LocalRot));
            em.AddComponent<Secondary>(e);
            em.AddComponentData(e, new Elevation(spec.LocalPos.y, (ElevationFlags)0));
            if (em.HasComponent<PseudoRandomSeed>(e))
                em.SetComponentData(e, new PseudoRandomSeed((ushort)math.max(1u, math.hash(new int3(owner.Index, spec.Key, (int)(spec.LocalPos.x * 1000f))) & 0xFFFFu)));
        }

        /// <summary>The first non-carrier, non-deleted sub-object of the node (LiftTowerDiagSystem.TowerName's rule).</summary>
        private Entity TowerOf(Entity node)
        {
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<SubObject> subs))
                return Entity.Null;
            IReadOnlyDictionary<Entity, float> carriers = m_PrefabCatalog.CarrierGripTops;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity sub = subs[i].m_SubObject;
                if (EntityManager.HasComponent<Deleted>(sub) || !EntityManager.TryGetComponent(sub, out PrefabRef sp) || carriers.ContainsKey(sp.m_Prefab))
                    continue;
                return sub;
            }
            return Entity.Null;
        }

        /// <summary>StationRole of the station whose sub-net owns <paramref name="node"/> (-1 = not a catalog station's node).</summary>
        private int StationRoleOf(Entity node)
        {
            if (!EntityManager.TryGetComponent(node, out Owner owner) || !EntityManager.TryGetComponent(owner.m_Owner, out PrefabRef op))
                return -1;
            StationDef st = SkiCatalog.StationByPrefab(m_PrefabSystem.GetPrefabName(op.m_Prefab));
            return st != null ? (int)st.Role : -1;
        }
    }
}
