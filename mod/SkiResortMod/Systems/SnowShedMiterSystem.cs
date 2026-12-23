// Two snow sheds that meet at a bend. Our nets have no merge layers, so GeometrySystem ends every shed edge square across its own line, and
// a bend opens a wedge on its outside. This system moves the end corners of both edges onto the plane that halves the bend
// (SnowShedLineRules.Miter). The mesh, the frames, the roof snow and the collision all follow EdgeGeometry. Nodes and curves stay.
// Only a node with exactly 2 shed edges. Never saved: the game computes EdgeGeometry again at every load, and so do we.
// Phase: directly after Game.Net.GeometrySystem at Modification4 (Mod.cs), before anything reads the geometry of this frame.
// A "!!!" turns it off until the next load: bends are open again.
// Engine notes: EngineNotes/SnowShedSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SnowShedMiterSystem : GameSystemBase
    {
        private const string Tag = "Shed";

        private PrefabSystem m_Prefabs;
        private EntityQuery m_UpdatedEdges, m_AllEdges;
        private BufferLookup<ConnectedEdge> m_Edges;
        private ComponentLookup<Edge> m_EdgeData;
        private ComponentLookup<Temp> m_TempData;
        private ComponentLookup<Hidden> m_HiddenData;
        private readonly Dictionary<Entity, bool> m_IsShed = new Dictionary<Entity, bool>();   // by name: the first geometry pass of a load is before the forge
        private bool m_Loaded;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            ComponentType[] all = { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadWrite<EdgeGeometry>() };
            m_AllEdges = GetEntityQuery(new EntityQueryDesc { All = all, None = new[] { ComponentType.ReadOnly<Deleted>() } });
            m_UpdatedEdges = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadWrite<EdgeGeometry>(), ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>());
            m_Edges = GetBufferLookup<ConnectedEdge>(true);
            m_EdgeData = GetComponentLookup<Edge>(true);
            m_TempData = GetComponentLookup<Temp>(true);
            m_HiddenData = GetComponentLookup<Hidden>(true);
            Mod.Log.Info($"{nameof(SnowShedMiterSystem)} created");
        }

        /// <summary>Before the first update after a load, where GeometrySystem computes every edge.</summary>
        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            m_IsShed.Clear();
            m_Loaded = true;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SnowShedMiterSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            bool loaded = m_Loaded;
            m_Loaded = false;
            EntityQuery query = loaded ? m_AllEdges : m_UpdatedEdges;
            if (m_Error.Tripped || query.IsEmptyIgnoreFilter)
                return;
            try
            {
                Pass(query, loaded);
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(SnowShedMiterSystem), " — bends of snow sheds stay open until the next game load", ex);
            }
        }

        private void Pass(EntityQuery query, bool loaded)
        {
            var sheds = new NativeList<Entity>(8, Allocator.Temp);
            using (NativeArray<PrefabRef> refs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                bool any = false;
                for (int i = 0; i < refs.Length && !any; i++)
                    any = IsShed(refs[i].m_Prefab);
                if (any)
                    using (NativeArray<Entity> edges = query.ToEntityArray(Allocator.Temp))
                        for (int i = 0; i < edges.Length; i++)
                            if (IsShed(refs[i].m_Prefab))
                                sheds.Add(edges[i]);
            }
            if (sheds.Length > 0)
            {
                CompleteDependency();
                m_Edges.Update(this);
                m_EdgeData.Update(this);
                m_TempData.Update(this);
                m_HiddenData.Update(this);
                int ends = 0;
                for (int i = 0; i < sheds.Length; i++)
                    ends += Close(sheds[i]);
                if (loaded)
                    Mod.Log.Info($"{Tag} [bend] {ends} shed end(s) at bends closed at the load, {sheds.Length} shed edge(s)");
            }
            sheds.Dispose();
        }

        private bool IsShed(Entity prefab)
        {
            if (!m_IsShed.TryGetValue(prefab, out bool shed))
                m_IsShed[prefab] = shed = SnowShedRules.IsShedName(m_Prefabs.GetPrefabName(prefab));
            return shed;
        }

        /// <summary>Both ends of one shed edge. Returns the ends moved.</summary>
        private int Close(Entity e)
        {
            Edge edge = m_EdgeData[e];
            Bezier4x3 b = EntityManager.GetComponentData<Curve>(e).m_Bezier;
            EdgeGeometry geo = EntityManager.GetComponentData<EdgeGeometry>(e);
            float2 into = math.normalizesafe(MathUtils.StartTangent(b).xz), back = math.normalizesafe(-MathUtils.EndTangent(b).xz);
            int moved = 0;
            if (Next(e, edge.m_Start, out float2 other) && (Move(ref geo.m_Start.m_Left, false, b.a, into, other) | Move(ref geo.m_Start.m_Right, false, b.a, into, other)))
                moved++;
            if (Next(e, edge.m_End, out other) && (Move(ref geo.m_End.m_Left, true, b.d, back, other) | Move(ref geo.m_End.m_Right, true, b.d, back, other)))
                moved++;
            if (moved == 0)
                return 0;
            Measure(ref geo.m_Start);
            Measure(ref geo.m_End);
            Bounds3 reach = MathUtils.TightBounds(geo.m_Start.m_Left) | MathUtils.TightBounds(geo.m_Start.m_Right) |
                            MathUtils.TightBounds(geo.m_End.m_Left) | MathUtils.TightBounds(geo.m_End.m_Right);
            geo.m_Bounds.min.xz = reach.min.xz;   // the heights stay: the game widened them by the mesh and the terrain
            geo.m_Bounds.max.xz = reach.max.xz;
            EntityManager.SetComponentData(e, geo);
            return moved;
        }

        /// <summary>The direction into the one other shed edge at a node, in the preview too (EdgeIterator: a Temp node, the hidden originals).</summary>
        private bool Next(Entity self, Entity node, out float2 other)
        {
            other = default;
            int sheds = 0;
            var it = new EdgeIterator(self, node, m_Edges, m_EdgeData, m_TempData, m_HiddenData);
            while (it.GetNext(out EdgeIteratorValue v))
            {
                if (!EntityManager.TryGetComponent(v.m_Edge, out PrefabRef pr) || !IsShed(pr.m_Prefab))
                    continue;
                sheds++;
                if (v.m_Edge == self)
                    continue;
                Bezier4x3 b = EntityManager.GetComponentData<Curve>(v.m_Edge).m_Bezier;
                other = math.normalizesafe(v.m_End ? -MathUtils.EndTangent(b).xz : MathUtils.StartTangent(b).xz);
            }
            return sheds == 2 && math.any(other != 0f);
        }

        private static bool Move(ref Bezier4x3 side, bool atEnd, float3 node, float2 into, float2 other)
        {
            var c = atEnd ? new ShedCubic(side.d, side.c, side.b, side.a) : new ShedCubic(side.a, side.b, side.c, side.d);
            if (SnowShedLineRules.Miter(ref c, node, into, other) == 0f)
                return false;
            side = atEnd ? new Bezier4x3(c.D, c.C, c.B, c.A) : new Bezier4x3(c.A, c.B, c.C, c.D);
            return true;
        }

        private static void Measure(ref Segment s)
        {
            s.m_Length.x = MathUtils.Length(s.m_Left);
            s.m_Length.y = MathUtils.Length(s.m_Right);
        }
    }
}
