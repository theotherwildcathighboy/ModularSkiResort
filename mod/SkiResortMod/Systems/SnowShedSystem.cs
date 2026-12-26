// Snow sheds: the run-time half of our own shed net. The rules are SnowShedRules.cs (pure, ResortBatch SH-*).
//   * Forge, at EVERY load (OnGameLoadingComplete, Game and Editor; prefab entities outlive a city, so the forge is idempotent): each net
//     prefab named SkiSnowShed* gets NetData.m_RequiredLayers = m_ConnectLayers = bit 30 (SnowShedRules.LayerMask) and
//     NetGeometryData.m_MergeLayers = None, m_EdgeLengthRange.max = 64 m (SnowShedRules.EdgeLengthMaxM), plus PlacementFlags.AllowMirror
//     (the vanilla Reverse option and the Replace-mode flip, NetToolSystem.cs:5825, :3482, :3637-3640); each SkiSnowShed*Frame object
//     prefab loses ObjectGeometryData's Overridable and gets IgnoreSecondaryCollision (SnowShedRules.IsFrameName). Same pattern as
//     LiftLineToolSystem.SetTypeLayers (bits 24 + type; bit 30 is clear of them). The FencePrefab placement and geometry flags stay (OnGround, DisallowZoneOverlay; StrictNodes, BlockZone, FlattenTerrain:
//     FlattenTerrain keeps the hill out of the shed interior between the host's edge and the wall). The price: ForgePrice.
//   * Portals: never-saved props (PIPELINE "never-saved props": the archetype minus Static, plus Stopped, InterpolatedTransform, LivePath)
//     where SnowShedRules.EndAt says so: every real end and, on a bridge, the joints of a deck piece. R or L by PortalWallRight.
//     ClearSystem destroys them at a load; they stand again at the first pass. No DeadEnd node piece (every shed node is DeadEnd).
//   * Roof snow: one GameObject + MeshRenderer per shed edge (the TrailRibbon idiom, nothing an entity, nothing saved), laid on the roof
//     profile between the edge's left and right curves (EdgeGeometry), SnowShedRules.RoofSnowM thick from the ground snow at the edge
//     middle (SkiSnowInjectionSystem.TrySampleDepthM: our snow readback, altitude-correct; no snapshot = no strip). The material is the
//     ribbon's packed snow (TrailRibbonSystem.RoofSnowMaterial).
//   * Rescan: every CheckEveryFrames, only when the Edge order version moved (an edge added, removed or edited anywhere) or after a load.
//     A shed set key (SnowShedRules.EdgeKey summed) decides whether portals and strips are rebuilt. The snow is re-read every SnowCheckS of
//     real time; a strip is rebuilt only when its quantized thickness changed.
// Phase: Modification4B (Mod.cs, beside the trail signs: a Deleted tag there still reaches vanilla's Modification5 systems). Game mode
// only for portals and snow; the forge runs in every mode.
// Log discipline: one [forge] line per load, one [ends] line per rebuild of the shed set, one [snow] line per strip change pass (counts),
// one [prefab] line per load, a one-shot "!!!" that turns portals and snow off until the next load (the forge stays).

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SnowShedSystem : GameSystemBase
    {
        private const string Tag = "Shed";
        private const int CheckEveryFrames = 16;
        private const float SnowCheckS = 10f;

        private struct PortalPrefabs
        {
            public Entity R, L;
            public EntityArchetype ArchR, ArchL;
            public EntityArchetype LiveR, LiveL;   // PrefabLookup.LivePropArchetype (default: Spawn takes five structural changes)
        }

        private sealed class Strip
        {
            public GameObject Go;
            public Mesh Mesh;
            public float Thickness;
            public uint Key;
            public int Ends;   // bit 0: the strip closes at the start node, bit 1: at the end node (ShedEnd.SnowEnds)
        }

        private struct ShedEdgeInfo
        {
            public Entity Edge, Prefab;
            public uint Key;
            public bool Deck, Inverted;   // draws the deck piece (OnDeck); the composition runs against the drawing direction
        }

        public static SnowShedSystem Current { get; private set; }

        private PrefabSystem m_Prefabs;
        private SkiSnowInjectionSystem m_Snow;
        private TrailRibbonSystem m_Ribbons;
        private EntityQuery m_EdgeQuery, m_NetPrefabQuery, m_ObjectPrefabQuery, m_PiecePrefabQuery, m_CompositionQuery;
        private readonly HashSet<Entity> m_ShedPrefabs = new HashSet<Entity>();
        private readonly Dictionary<Entity, ShedClass> m_ClassOf = new Dictionary<Entity, ShedClass>();
        private readonly Dictionary<Entity, PortalPrefabs> m_PortalOf = new Dictionary<Entity, PortalPrefabs>();
        private readonly Dictionary<Entity, PortalPrefabs> m_DeckPortalOf = new Dictionary<Entity, PortalPrefabs>();
        private readonly HashSet<Entity> m_DeckPieces = new HashSet<Entity>();   // of the classes with a deck portal; empty: every edge counts as ground
        // live portal archetype per prefab archetype (PrefabLookup.LivePropArchetype; archetypes live as long as the world, so kept across loads)
        private readonly Dictionary<EntityArchetype, EntityArchetype> m_LiveByArchetype = new Dictionary<EntityArchetype, EntityArchetype>();
        private readonly List<ShedEdgeInfo> m_Edges = new List<ShedEdgeInfo>();
        private readonly Dictionary<Entity, int> m_EdgeAt = new Dictionary<Entity, int>();   // shed edge -> its place in m_Edges
        private readonly List<Entity> m_Portals = new List<Entity>();
        private readonly Dictionary<Entity, Strip> m_Strips = new Dictionary<Entity, Strip>();
        private readonly List<Vector3> m_V = new List<Vector3>();
        private readonly List<Vector2> m_Uv = new List<Vector2>();
        private readonly List<float3> m_Verts = new List<float3>();
        private readonly List<float2> m_Uvs = new List<float2>();
        private readonly List<int> m_Tris = new List<int>();
        private bool m_Game, m_Failed, m_Resolved, m_Armed;
        private ErrorLatch m_Error;
        private int m_Frame, m_SeenOrder = -1;
        private uint m_SetKey;
        private float m_LastSnowCheck = -1e9f;

        /// <summary>Shed net prefabs forged this load, shed edges, real ends, joints (nodes with 2+ shed edges), portals standing, edges on
        /// a deck piece, portals at joints, strips shown, set rebuilds this load (dev / bridge).</summary>
        public int Forged { get; private set; }
        public int EdgeCount => m_Edges.Count;
        public int Ends { get; private set; }
        public int Joints { get; private set; }
        public int PortalCount => m_Portals.Count;
        public int DeckEdges { get; private set; }
        public int JointPortals { get; private set; }
        public int StripsShown { get; private set; }
        public int Rebuilds { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Snow = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Ribbons = World.GetOrCreateSystemManaged<TrailRibbonSystem>();
            m_EdgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_NetPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>(), ComponentType.ReadOnly<NetGeometryData>());
            m_ObjectPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            m_PiecePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetPieceData>());
            m_CompositionQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadWrite<PlaceableNetComposition>());
            Current = this;
            Mod.Log.Info($"{nameof(SnowShedSystem)} created (snow sheds: own net layer bit {SnowShedRules.LayerBit}, code portals, roof snow strips)");
        }

        protected override void OnDestroy()
        {
            ClearStrips();
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Failed = m_Resolved = m_Armed = false;
            m_Portals.Clear();   // ClearSystem destroyed every PrefabRef entity: no portal of ours stands after a load
            ClearStrips();
            m_Edges.Clear();
            m_EdgeAt.Clear();
            m_Frame = 0;
            m_SeenOrder = -1;
            m_SetKey = 0;
            m_LastSnowCheck = -1e9f;
            Ends = Joints = StripsShown = Rebuilds = DeckEdges = JointPortals = 0;
            try
            {
                Forge();
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! {Tag} [forge] failed: snow sheds may join roads this session. Please report this stack:\n{e}");
            }
        }

        /// <summary>The forge (see the header). Every SkiSnowShed* net prefab, every load.</summary>
        private void Forge()
        {
            m_ShedPrefabs.Clear();
            m_ClassOf.Clear();
            var sb = new StringBuilder();
            using (NativeArray<Entity> all = m_NetPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity p in all)
                {
                    string name = m_Prefabs.GetPrefabName(p);
                    if (!SnowShedRules.IsShedName(name))
                        continue;
                    NetData net = EntityManager.GetComponentData<NetData>(p);
                    NetGeometryData geo = EntityManager.GetComponentData<NetGeometryData>(p);
                    Layer was = net.m_RequiredLayers;
                    SnowShedRules.Forge(out uint required, out uint connect);
                    net.m_RequiredLayers = (Layer)required;
                    net.m_ConnectLayers = (Layer)connect;
                    EntityManager.SetComponentData(p, net);
                    geo.m_MergeLayers = Layer.None;
                    geo.m_EdgeLengthRange.max = SnowShedRules.EdgeLengthMaxM;
                    geo.m_ElevatedLength = SnowShedRules.EdgeLengthMaxM;   // the tool splits a raised course by this one (CourseSplitSystem.cs:3532)
                    EntityManager.SetComponentData(p, geo);
                    ShedClass cls = SnowShedRules.ClassOf(name);
                    string mirror = "no PlaceableNetData";
                    if (EntityManager.TryGetComponent(p, out PlaceableNetData place))
                    {
                        place.m_PlacementFlags |= Game.Net.PlacementFlags.AllowMirror;
                        if (cls != null)
                            place.m_DefaultConstructionCost = (uint)cls.CostPer8M;
                        EntityManager.SetComponentData(p, place);
                        mirror = "mirror on";
                    }
                    m_ShedPrefabs.Add(p);
                    if (cls != null)
                        m_ClassOf[p] = cls;
                    sb.Append(name).Append(" (was 0x").Append(((uint)was).ToString("X")).Append(", ").Append(mirror)
                      .Append(cls != null ? $", class {cls.WidthM:F0} m" : ", no class: flat roof, no portals").Append("); ");
                }
            }
            Forged = m_ShedPrefabs.Count;
            string price = ForgePrice();
            int frames = 0;
            using (NativeArray<Entity> all = m_ObjectPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity p in all)
                {
                    if (!SnowShedRules.IsFrameName(m_Prefabs.GetPrefabName(p)) || !EntityManager.TryGetComponent(p, out ObjectGeometryData og))
                        continue;
                    og.m_Flags &= ~Game.Objects.GeometryFlags.Overridable;   // else the host hides every frame (SnowShedRules.IsFrameName)
                    og.m_Flags |= Game.Objects.GeometryFlags.IgnoreSecondaryCollision;   // else the frames refuse the shed over a host
                    EntityManager.SetComponentData(p, og);
                    frames++;
                }
            }
            Mod.Log.Info($"{Tag} [forge] {Forged} shed net prefab(s) on layer bit {SnowShedRules.LayerBit} (required = connect = 0x" +
                         $"{SnowShedRules.LayerMask:X}, merge None, edges up to {SnowShedRules.EdgeLengthMaxM:F0} m), " +
                         $"{frames} frame prefab(s) not overridable, no secondary collision, {price}: {(Forged == 0 ? "none loaded" : sb.ToString())}");
        }

        /// <summary>The price per 8 m on every shed piece, where the game reads it for a new composition, and on the compositions that exist
        /// already: they outlive a city, and the first load makes some before the forge runs. The net tool, the money display, the refund
        /// and the check for enough money are the game's own. A standing shed is never billed: the game charges the difference of a change.
        /// No upkeep, so an old save pays nothing new. The prefab object gets the price too: a game mode puts its default data back from
        /// there at the next load (PlaceableNetPieceGlobalMode) and logs a warning per piece without it.</summary>
        private string ForgePrice()
        {
            int pieces = 0, compositions = 0;
            using (NativeArray<Entity> all = m_PiecePrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity p in all)
                {
                    ShedClass cls = SnowShedRules.ClassOfPiece(m_Prefabs.GetPrefabName(p));
                    if (cls == null)
                        continue;
                    var data = new PlaceableNetPieceData { m_ConstructionCost = (uint)cls.CostPer8M };
                    if (EntityManager.HasComponent<PlaceableNetPieceData>(p))
                        EntityManager.SetComponentData(p, data);
                    else
                        EntityManager.AddComponentData(p, data);   // perf-sync-ok: once per piece and session
                    if (m_Prefabs.TryGetPrefab(p, out PrefabBase prefab))
                        prefab.AddOrGetComponent<PlaceableNetPiece>().m_ConstructionCost = data.m_ConstructionCost;
                    pieces++;
                }
            }
            using (NativeArray<Entity> all = m_CompositionQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    if (!m_ClassOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab, out ShedClass cls))
                        continue;
                    EntityManager.SetComponentData(e, new PlaceableNetComposition { m_ConstructionCost = (uint)cls.CostPer8M });
                    compositions++;
                }
            }
            return $"price on {pieces} piece(s) and {compositions} composition(s)";
        }

        /// <summary>The edge is a shed edge: its prefab carries the shed bit (after the forge). For other systems (the debris test).</summary>
        internal static bool IsShedPrefab(EntityManager em, Entity prefab) =>
            prefab != Entity.Null && em.TryGetComponent(prefab, out NetData nd) && SnowShedRules.IsShedLayers((uint)nd.m_RequiredLayers);

        // ---------------------------------------------------------------------------------------------------------------- update

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SnowShedSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Failed || m_ShedPrefabs.Count == 0)
                return;
            try
            {
                if (++m_Frame < CheckEveryFrames)
                    return;
                m_Frame = 0;
                if (!m_Resolved)
                    ResolvePortals();
                if (!m_Armed)
                {
                    m_Armed = true;
                    SkiLog.Armed(Tag, $"{Tag}: ARMED (portals at real ends and roof snow strips, checked every {CheckEveryFrames} frames when an " +
                                 $"edge changed; snow every {SnowCheckS:F0} s)");
                }
                int order = EntityManager.GetComponentOrderVersion<Edge>();
                if (order != m_SeenOrder)
                {
                    m_SeenOrder = order;
                    if (Scan())
                        Restand();
                }
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now - m_LastSnowCheck >= SnowCheckS || m_StripsDirty)
                {
                    m_LastSnowCheck = now;
                    m_StripsDirty = !Snow();
                }
            }
            catch (Exception e)
            {
                m_Failed = true;
                m_Error.Fail(nameof(SnowShedSystem), ": shed portals and roof snow are off until the next load (the sheds themselves and " +
                                                     "the forge are untouched). Please report this stack", e);
                try
                {
                    DeletePortals();
                    ClearStrips();
                }
                catch (Exception)
                {
                    // the load clears what is left
                }
            }
        }

        private bool m_StripsDirty;

        /// <summary>The shed edges now. True when the set key moved (an edge added, removed, moved, flipped, re-classed, onto or off a bridge).</summary>
        private bool Scan()
        {
            m_Edges.Clear();
            m_EdgeAt.Clear();
            uint key = 0;
            using (NativeArray<Entity> edges = m_EdgeQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> refs = m_EdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    if (!m_ShedPrefabs.Contains(refs[i].m_Prefab))
                        continue;
                    Bezier4x3 b = EntityManager.GetComponentData<Curve>(edges[i]).m_Bezier;
                    bool deck = OnDeck(edges[i]);
                    uint k = SnowShedRules.EdgeKey(edges[i].Index, edges[i].Version, b.a, b.d, refs[i].m_Prefab.Index, deck);
                    m_EdgeAt[edges[i]] = m_Edges.Count;
                    m_Edges.Add(new ShedEdgeInfo { Edge = edges[i], Prefab = refs[i].m_Prefab, Key = k, Deck = deck, Inverted = Inverted(edges[i]) });
                    key += k;
                }
            }
            key ^= (uint)m_Edges.Count * 2654435761u;
            if (key == m_SetKey)
                return false;
            m_SetKey = key;
            return true;
        }

        // ---------------------------------------------------------------------------------------------------------------- portals

        private void ResolvePortals()
        {
            m_Resolved = true;
            m_PortalOf.Clear();
            m_DeckPortalOf.Clear();
            m_DeckPieces.Clear();
            var byName = new Dictionary<string, Entity>(StringComparer.Ordinal);
            using (NativeArray<Entity> all = m_ObjectPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity p in all)
                {
                    string n = m_Prefabs.GetPrefabName(p);
                    if (SnowShedRules.IsShedName(n) && !byName.ContainsKey(n))
                        byName[n] = p;
                }
            }
            var sb = new StringBuilder();
            NativeArray<Entity> pieces = m_PiecePrefabQuery.ToEntityArray(Allocator.Temp);
            foreach (KeyValuePair<Entity, ShedClass> kv in m_ClassOf)
            {
                ShedClass c = kv.Value;
                byName.TryGetValue(c.PortalR ?? "", out Entity r);
                byName.TryGetValue(c.PortalL ?? "", out Entity l);
                if (r == Entity.Null && l == Entity.Null)
                {
                    sb.Append(c.Net).Append(": no portal prefab; ");
                    continue;
                }
                m_PortalOf[kv.Key] = Pair(r, l);
                sb.Append(c.Net).Append(r != Entity.Null && l != Entity.Null ? ": R + L" : ": one portal for both ends");
                byName.TryGetValue(c.DeckPortalR ?? "", out Entity deckR);
                byName.TryGetValue(c.DeckPortalL ?? "", out Entity deckL);
                if (deckR != Entity.Null || deckL != Entity.Null)
                {
                    m_DeckPortalOf[kv.Key] = Pair(deckR, deckL);
                    sb.Append(deckR != Entity.Null && deckL != Entity.Null ? ", deck R + L" : ", one deck portal for both ends");
                    foreach (Entity p in pieces)
                        if (SnowShedRules.IsDeckPiece(m_Prefabs.GetPrefabName(p), c))
                            m_DeckPieces.Add(p);
                }
                sb.Append("; ");
            }
            pieces.Dispose();
            Mod.Log.Info($"{Tag} [prefab] portals: {(sb.Length == 0 ? "no shed class loaded; " : sb.ToString())}{m_DeckPieces.Count} deck piece(s)");
        }

        /// <summary>The two mirrored portals. A missing one stands its twin (the wall then shows on the wrong side: logged).</summary>
        private PortalPrefabs Pair(Entity r, Entity l)
        {
            if (r == Entity.Null) r = l;
            if (l == Entity.Null) l = r;
            EntityArchetype archR = EntityManager.GetComponentData<ObjectData>(r).m_Archetype;
            EntityArchetype archL = EntityManager.GetComponentData<ObjectData>(l).m_Archetype;
            return new PortalPrefabs { R = r, L = l, ArchR = archR, ArchL = archL, LiveR = LiveOf(archR), LiveL = LiveOf(archL) };
        }

        private EntityArchetype LiveOf(EntityArchetype arch)
        {
            if (!m_LiveByArchetype.TryGetValue(arch, out EntityArchetype live))
                m_LiveByArchetype[arch] = live = PrefabLookup.LivePropArchetype(EntityManager, arch);
            return live;
        }

        /// <summary>Every portal again (the shed set changed): the old ones get Deleted, one prop stands per end that needs one.</summary>
        private void Restand()
        {
            Rebuilds++;
            DeletePortals();
            var joints = new HashSet<Entity>();
            int ends = 0, decks = 0, jointPortals = 0;
            foreach (ShedEdgeInfo e in m_Edges)
            {
                if (e.Deck)
                    decks++;
                Bezier4x3 b = EntityManager.GetComponentData<Curve>(e.Edge).m_Bezier;
                for (int side = 0; side < 2; side++)
                {
                    bool atEnd = side == 1;
                    ShedEnd end = EndOf(e, atEnd, out Entity node, out int n, out float3 next);
                    bool real = SnowShedRules.RealEnd(n);
                    if (real)
                        ends++;
                    else
                        joints.Add(node);
                    if (end.Portal == ShedPortal.None ||
                        !(end.Portal == ShedPortal.Deck ? m_DeckPortalOf : m_PortalOf).TryGetValue(e.Prefab, out PortalPrefabs pp))
                        continue;
                    if (!real)
                        jointPortals++;
                    float3 outward = atEnd ? MathUtils.EndTangent(b) : -MathUtils.StartTangent(b);
                    outward.y = 0f;
                    outward = math.normalizesafe(outward, new float3(0f, 0f, 1f));
                    quaternion rot = quaternion.LookRotationSafe(outward, math.up());
                    bool right = SnowShedRules.PortalWallRight(atEnd, e.Inverted);
                    float3 pos = atEnd ? b.d : b.a;
                    if (!real && m_ClassOf.TryGetValue(e.Prefab, out ShedClass cls))
                    {
                        float run = math.length(next.xz);
                        float3 flat = math.normalizesafe(new float3(next.x, 0f, next.z), outward);
                        ShedPose pose = SnowShedLineRules.JointPose(end.Portal, pos, outward, flat, run > 1e-3f ? next.y / run : 0f, right, cls);
                        pos = pose.Position;
                        rot = pose.Rotation;
                    }
                    m_Portals.Add(Spawn(right ? pp.R : pp.L, right ? pp.LiveR : pp.LiveL, right ? pp.ArchR : pp.ArchL, pos, rot,
                        (ushort)(1 + ((node.Index * 7) & 0x7FFF))));
                }
            }
            Ends = ends;
            Joints = joints.Count;
            DeckEdges = decks;
            JointPortals = jointPortals;
            m_StripsDirty = true;
            Mod.Log.Info($"{Tag} [ends] {m_Edges.Count} shed edge(s), {decks} on a deck piece: {ends} real end(s), {joints.Count} joint / crossing " +
                         $"node(s), {m_Portals.Count} portal(s) standing, {jointPortals} of them at joints (never saved; rebuild {Rebuilds} this load)");
        }

        /// <summary>One end of a shed edge by SnowShedRules.EndAt: its node, the shed edges there (0 once the edge is gone), the direction from
        /// the node into the other edge and the answer.</summary>
        private ShedEnd EndOf(ShedEdgeInfo e, bool atEnd, out Entity node, out int shedEdges, out float3 into)
        {
            into = default;
            node = Entity.Null;
            shedEdges = 0;
            if (!EntityManager.TryGetComponent(e.Edge, out Edge edge))
                return default;
            node = atEnd ? edge.m_End : edge.m_Start;
            ShedFace other = default;
            if (EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected))
                for (int i = 0; i < connected.Length; i++)
                {
                    if (!m_EdgeAt.TryGetValue(connected[i].m_Edge, out int at))
                        continue;
                    shedEdges++;
                    if (connected[i].m_Edge == e.Edge || !EntityManager.TryGetComponent(connected[i].m_Edge, out Edge next))
                        continue;
                    bool itsEnd = next.m_End == node;
                    other = Face(m_Edges[at], itsEnd);
                    Bezier4x3 b = EntityManager.GetComponentData<Curve>(connected[i].m_Edge).m_Bezier;
                    into = itsEnd ? -MathUtils.EndTangent(b) : MathUtils.StartTangent(b);
                }
            return SnowShedRules.EndAt(shedEdges, Face(e, atEnd), other);
        }

        private static ShedFace Face(ShedEdgeInfo e, bool atEnd) =>
            new ShedFace { Prefab = e.Prefab.Index, Deck = e.Deck, WallRight = SnowShedRules.PortalWallRight(atEnd, e.Inverted) };

        /// <summary>The edge draws the deck piece: read from its composition, so it follows the section's own choice.</summary>
        private bool OnDeck(Entity edge)
        {
            if (m_DeckPieces.Count == 0 || !EntityManager.TryGetComponent(edge, out Composition comp) ||
                !EntityManager.TryGetBuffer(comp.m_Edge, true, out DynamicBuffer<NetCompositionPiece> pieces))
                return false;
            for (int i = 0; i < pieces.Length; i++)
                if (m_DeckPieces.Contains(pieces[i].m_Piece))
                    return true;
            return false;
        }

        /// <summary>What stands at one end of a shed edge, in words (the test bridge's shed op).</summary>
        public string DescribeEnd(Entity edge, bool atEnd)
        {
            if (!m_EdgeAt.TryGetValue(edge, out int at))
                return "not scanned yet";
            ShedEnd end = EndOf(m_Edges[at], atEnd, out _, out _, out _);
            return end.Portal == ShedPortal.None ? "none" : end.Portal + (SnowShedRules.PortalWallRight(atEnd, m_Edges[at].Inverted) ? " R" : " L");
        }

        /// <summary>The composition of a shed edge runs against its drawing direction (left-hand traffic, SnowShedRules header).</summary>
        private bool Inverted(Entity edge) =>
            EntityManager.TryGetComponent(edge, out Composition comp) && comp.m_Edge != Entity.Null &&
            EntityManager.TryGetComponent(comp.m_Edge, out NetCompositionData data) &&
            (data.m_Flags.m_General & CompositionFlags.General.Invert) != 0;

        /// <summary>One never-saved portal prop: one structural change with the live archetype (PrefabLookup.SpawnLiveProp).</summary>
        private Entity Spawn(Entity prefab, EntityArchetype live, EntityArchetype archetype, float3 pos, quaternion rot, ushort seed) =>
            PrefabLookup.SpawnLiveProp(EntityManager, prefab, live, archetype, new Transform(pos, rot), seed);

        private void DeletePortals()
        {
            foreach (Entity p in m_Portals)
                if (EntityManager.Exists(p) && !EntityManager.HasComponent<Deleted>(p))
                    EntityManager.AddComponent<Deleted>(p);
            m_Portals.Clear();
        }

        // ---------------------------------------------------------------------------------------------------------------- roof snow

        /// <summary>One snow pass: each shed edge's thickness from the ground snow at its middle; strips built, rebuilt or hidden; strips of
        /// gone edges destroyed. False while the material is not ready (the pass runs again next check).</summary>
        private bool Snow()
        {
            Material mat = m_Ribbons.RoofSnowMaterial();
            if (mat == null)
                return false;
            var live = new HashSet<Entity>();
            foreach (ShedEdgeInfo e in m_Edges)
                live.Add(e.Edge);
            int built = 0, hidden = 0, shown = 0;
            foreach (ShedEdgeInfo e in m_Edges)
            {
                Bezier4x3 b = EntityManager.GetComponentData<Curve>(e.Edge).m_Bezier;
                float3 mid = MathUtils.Position(b, 0.5f);
                float depth = m_Snow != null && m_Snow.TrySampleDepthM(mid.xz, out float d) ? d : float.NaN;
                float thick = SnowShedRules.RoofSnowM(depth);
                m_Strips.TryGetValue(e.Edge, out Strip s);
                if (float.IsNaN(depth) && s != null && s.Go != null)
                {
                    if (s.Go.activeSelf)
                        shown++;
                    continue;   // no snow reading at this moment: the roof keeps what it has
                }
                if (thick <= 0f)
                {
                    if (s != null && s.Go != null && s.Go.activeSelf)
                    {
                        s.Go.SetActive(false);
                        hidden++;
                    }
                    continue;
                }
                if (s == null)
                {
                    s = new Strip();
                    m_Strips[e.Edge] = s;
                }
                int ends = (EndOf(e, false, out _, out _, out _).SnowEnds ? 1 : 0) | (EndOf(e, true, out _, out _, out _).SnowEnds ? 2 : 0);
                if (s.Mesh == null || s.Key != e.Key || s.Thickness != thick || s.Ends != ends)
                {
                    if (!Build(e, s, thick, ends, mat))
                        continue;
                    built++;
                }
                if (!s.Go.activeSelf)
                    s.Go.SetActive(true);
                shown++;
            }
            var gone = new List<Entity>();
            foreach (Entity k in m_Strips.Keys)
                if (!live.Contains(k))
                    gone.Add(k);
            foreach (Entity k in gone)
            {
                Destroy(m_Strips[k]);
                m_Strips.Remove(k);
            }
            if (built > 0 || hidden > 0 || gone.Count > 0 || shown != StripsShown)
                Mod.Log.Info($"{Tag} [snow] roof snow on {shown} of {m_Edges.Count} shed edge(s): {built} strip(s) built, {hidden} hidden (ground " +
                             $"snow under {SnowShedRules.RoofSnowFromM * 100f:F0} cm or no snow reading), {gone.Count} dropped");
            StripsShown = shown;
            return true;
        }

        private bool Build(ShedEdgeInfo e, Strip s, float thick, int ends, Material mat)
        {
            if (!EntityManager.TryGetComponent(e.Edge, out EdgeGeometry geo) || !EntityManager.TryGetComponent(e.Edge, out Composition comp) ||
                !EntityManager.TryGetComponent(comp.m_Edge, out NetCompositionData data) || !(data.m_Width > 0f))
                return false;
            bool inverted = (data.m_Flags.m_General & CompositionFlags.General.Invert) != 0;
            m_ClassOf.TryGetValue(e.Prefab, out ShedClass cls);
            float2[] roof = cls != null ? cls.Roof : SnowShedRules.FlatRoof(data.m_Width, data.m_HeightRange.max);
            var left = new List<float3>();
            var right = new List<float3>();
            AddSegment(geo.m_Start, left, right, true);
            AddSegment(geo.m_End, left, right, false);
            SnowShedRules.LayStrip(left.ToArray(), right.ToArray(), roof, data.m_Width, inverted, thick, m_Verts, m_Uvs, m_Tris,
                                   (ends & 1) != 0, (ends & 2) != 0);
            if (m_Tris.Count == 0)
                return false;
            m_V.Clear();
            m_Uv.Clear();
            for (int i = 0; i < m_Verts.Count; i++)
            {
                m_V.Add(m_Verts[i]);
                m_Uv.Add(m_Uvs[i]);
            }
            var mesh = new Mesh { name = "SkiSnowShedRoof " + e.Edge.Index };
            mesh.SetVertices(m_V);
            mesh.SetUVs(0, m_Uv);
            mesh.SetTriangles(m_Tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            if (s.Go == null)
            {
                s.Go = new GameObject("SkiSnowShedRoof " + e.Edge.Index);
                UnityEngine.Object.DontDestroyOnLoad(s.Go);
                s.Go.AddComponent<MeshFilter>();
                MeshRenderer mr = s.Go.AddComponent<MeshRenderer>();
                TrailRibbonSystem.SetupSnowRenderer(mr, ShadowCastingMode.On);   // the ribbon's lighting inputs (TrailRibbonSystem.Render.cs)
            }
            s.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
            s.Go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (s.Mesh != null)
                UnityEngine.Object.Destroy(s.Mesh);
            s.Mesh = mesh;
            s.Key = e.Key;
            s.Thickness = thick;
            s.Ends = ends;
            return true;
        }

        /// <summary>One half of an edge (EdgeGeometry.m_Start / m_End) sampled every SnowShedRules.StripStepM; the second half skips its first
        /// row (the same points as the first half's last).</summary>
        private static void AddSegment(Game.Net.Segment seg, List<float3> left, List<float3> right, bool first)
        {
            int n = SnowShedRules.StripSamples(math.max(seg.m_Length.x, seg.m_Length.y));
            for (int i = first ? 0 : 1; i < n; i++)
            {
                float t = i / (float)(n - 1);
                left.Add(MathUtils.Position(seg.m_Left, t));
                right.Add(MathUtils.Position(seg.m_Right, t));
            }
        }

        private static void Destroy(Strip s)
        {
            if (s.Go != null)
                UnityEngine.Object.Destroy(s.Go);
            if (s.Mesh != null)
                UnityEngine.Object.Destroy(s.Mesh);
            s.Go = null;
            s.Mesh = null;
        }

        private void ClearStrips()
        {
            foreach (Strip s in m_Strips.Values)
                Destroy(s);
            m_Strips.Clear();
            StripsShown = 0;
        }
    }
}
