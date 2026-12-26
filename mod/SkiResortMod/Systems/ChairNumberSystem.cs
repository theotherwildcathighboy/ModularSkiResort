// The numbers on chairs and gondola cabins: a pool of number plates (GameObject and MeshRenderer, never an entity, never saved) on the
// carriers near the camera. The rules are ChairNumberRules.cs. Trams and T-bars have none.
// - ChairNumberSystem (PreCulling, after the camera moved): numbers the carriers at each loop cache build, then starts a Burst job that reads
//   the poses of the nearest carriers in the picture, as the mover left them this frame. No loop near the camera: no job.
// - ChairNumberPlaceSystem (CompleteRendering, where the engine has already waited for the same poses): moves the plates.
// - A carrier that is gone, hidden or off its loop has no pose in the result, so its plate goes in the same frame.
// Log: [chair numbers], one line when the numbered counts change. An exception ends the plates until the next load, the lifts run on.
// Engine notes: EngineNotes/ChairNumberSystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Rendering;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairNumberSystem : GameSystemBase
    {
        private struct Carrier
        {
            public Entity Body;
            public int Loop;
        }

        private struct Pick
        {
            public int Index;
            public float D2;
            public float3 Position;
            public quaternion Rotation;
        }

        private struct Picks : ChairNumberRules.IPicks
        {
            public NativeArray<Pick> List;
            public float3 Position;       // the carrier on offer
            public quaternion Rotation;

            public float D2(int slot) => List[slot].D2;

            public void Set(int slot, int index, float d2) => List[slot] = new Pick { Index = index, D2 = d2, Position = Position, Rotation = Rotation };
        }

        /// <summary>The nearest carriers in the picture, with their poses.</summary>
        [BurstCompile]
        private struct PickJob : IJob
        {
            [ReadOnly] public NativeArray<Carrier> Carriers;
            [ReadOnly] public NativeArray<int2> Ranges;   // the near loops: first carrier, count
            public int RangeCount;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<Deleted> Deleted;
            [ReadOnly] public ComponentLookup<Hidden> Hidden;
            public float3 Camera, Forward;
            public float Cone, ShowM;
            public NativeArray<Pick> Result;
            public NativeArray<int> Count;

            public void Execute()
            {
                var picks = new Picks { List = Result };
                int count = 0;
                for (int r = 0; r < RangeCount; r++)
                    for (int i = Ranges[r].x; i < Ranges[r].x + Ranges[r].y; i++)
                    {
                        Entity e = Carriers[i].Body;
                        // false for a dead entity too
                        if (!Transforms.TryGetComponent(e, out Transform t) ||
                            !ChairNumberRules.Shows(t.m_Position - Camera, Forward, Cone, ShowM, out float d2) ||
                            Deleted.HasComponent(e) || Hidden.HasComponent(e))
                            continue;
                        picks.Position = t.m_Position;
                        picks.Rotation = t.m_Rotation;
                        ChairNumberRules.Offer(ref picks, ref count, ChairNumberRules.PoolSize, i, d2);
                    }
                Count[0] = count;
            }
        }

        /// <summary>One plate set of the pool.</summary>
        private sealed class Slot
        {
            public GameObject Go;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public Entity Body;           // Null = free
            public int Number;            // what the mesh shows
            public string Type;
            public bool Fresh, Seen;
        }

        private ChairPinSystem m_ChairPin;
        private CameraUpdateSystem m_Camera;
        private ComponentLookup<Transform> m_Transforms;
        private ComponentLookup<Deleted> m_Deleted;
        private ComponentLookup<Hidden> m_Hidden;

        private NativeList<Carrier> m_Carriers;
        private NativeArray<int2> m_Ranges;
        private NativeArray<Pick> m_Result;
        private NativeArray<int> m_Count;
        private JobHandle m_Job;
        private bool m_Started;                                          // a result of this frame is on its way

        private readonly List<int> m_Numbers = new List<int>();          // parallel to m_Carriers
        private readonly List<string> m_Types = new List<string>();      // per loop
        private readonly List<int2> m_LoopRange = new List<int2>();      // per loop: first carrier, count
        private readonly ChairNumberRules.Memory<Entity> m_Memory = new ChairNumberRules.Memory<Entity>();
        private Func<Entity, bool> m_Exists;
        private readonly List<Entity> m_LoopCarriers = new List<Entity>();
        private readonly List<double> m_LoopOffsets = new List<double>();
        private readonly List<int> m_Keys = new List<int>(), m_Previous = new List<int>(), m_LoopNumbers = new List<int>();

        private readonly List<Slot> m_Slots = new List<Slot>();
        private readonly Dictionary<Entity, Slot> m_SlotOf = new Dictionary<Entity, Slot>();
        private readonly List<int> m_New = new List<int>();              // picks without a plate, nearest first
        private Comparison<int> m_Nearest;
        private int m_Builds;                                            // plates built this frame
        private readonly List<float3> m_Pos = new List<float3>(), m_Normal = new List<float3>();
        private readonly List<float2> m_Uv = new List<float2>();
        private readonly List<int> m_Tris = new List<int>();
        private readonly List<Vector3> m_MeshPos = new List<Vector3>(), m_MeshNormal = new List<Vector3>();
        private readonly List<Vector2> m_MeshUv = new List<Vector2>();
        private Texture2D m_Picture;
        private Material m_Material;

        private bool m_Game;
        private int m_SeenBuilds = -1, m_LoggedCarriers = -1, m_LoggedLoops = -1;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Transforms = GetComponentLookup<Transform>(isReadOnly: true);
            m_Deleted = GetComponentLookup<Deleted>(isReadOnly: true);
            m_Hidden = GetComponentLookup<Hidden>(isReadOnly: true);
            m_Carriers = new NativeList<Carrier>(256, Allocator.Persistent);
            m_Ranges = new NativeArray<int2>(16, Allocator.Persistent);
            m_Result = new NativeArray<Pick>(ChairNumberRules.PoolSize, Allocator.Persistent);
            m_Count = new NativeArray<int>(1, Allocator.Persistent);
            m_Exists = e => EntityManager.Exists(e);
            m_Nearest = (a, b) => m_Result[a].D2.CompareTo(m_Result[b].D2);
            Mod.Log.Info($"{nameof(ChairNumberSystem)} created (numbers on chairs and cabins: runtime plates, never saved)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Clear();
            m_Game = mode.IsGame();
        }

        protected override void OnDestroy()
        {
            Clear();
            foreach (Slot s in m_Slots)
            {
                if (s.Go != null)
                    UnityEngine.Object.Destroy(s.Go);
                if (s.Mesh != null)
                    UnityEngine.Object.Destroy(s.Mesh);
            }
            if (m_Material != null)
                UnityEngine.Object.Destroy(m_Material);
            if (m_Picture != null)
                UnityEngine.Object.Destroy(m_Picture);
            m_Carriers.Dispose();
            m_Ranges.Dispose();
            m_Result.Dispose();
            m_Count.Dispose();
            base.OnDestroy();
        }

        /// <summary>No plate, no number. The pool's objects stay for the next city.</summary>
        private void Clear()
        {
            m_Job.Complete();
            m_Started = false;
            m_Carriers.Clear();
            m_Numbers.Clear();
            m_Types.Clear();
            m_LoopRange.Clear();
            m_Memory.Clear();
            HideAll();
            m_SeenBuilds = m_LoggedCarriers = m_LoggedLoops = -1;
        }

        private void HideAll()
        {
            foreach (Slot s in m_Slots)
                Free(s);
            m_SlotOf.Clear();
        }

        private static void Free(Slot s)
        {
            if (s.Body == Entity.Null)
                return;
            s.Body = Entity.Null;
            if (s.Go != null)
                s.Go.SetActive(false);
        }

        private void Fail(Exception e)
        {
            m_Game = false;
            Clear();
            m_Error.Fail(nameof(ChairNumberSystem), ": no numbers on chairs until the next load, the lifts run", e);
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ChairNumberSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game)
                return;
            try
            {
                StartPick();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // ================================================================ the numbers

        private void Renumber()
        {
            m_Carriers.Clear();
            m_Numbers.Clear();
            m_Types.Clear();
            m_LoopRange.Clear();
            int loops = m_ChairPin.NumberLoops, numbered = 0;
            for (int l = 0; l < loops; l++)
            {
                m_ChairPin.CopyNumberLoop(l, m_LoopCarriers, m_LoopOffsets, out string type);
                int first = m_Carriers.Length;
                m_Types.Add(type);
                if (ChairNumberRules.PlatesOf(type).Count == 0 || m_LoopCarriers.Count == 0)
                {
                    m_LoopRange.Add(new int2(first, 0));
                    continue;
                }
                numbered++;
                if (m_ChairPin.NumberPartner(l, out _) >= 0)
                {
                    m_LoopNumbers.Clear();
                    for (int i = 0; i < m_LoopCarriers.Count; i++)
                        m_LoopNumbers.Add(0);   // NumberTogether
                }
                else
                {
                    Number(m_LoopCarriers, m_LoopOffsets, false);
                }
                for (int i = 0; i < m_LoopCarriers.Count; i++)
                {
                    m_Carriers.Add(new Carrier { Body = m_LoopCarriers[i], Loop = l });
                    m_Numbers.Add(m_LoopNumbers[i]);
                }
                m_LoopRange.Add(new int2(first, m_LoopCarriers.Count));
            }
            for (int l = 0; l < loops; l++)
                if (m_LoopRange[l].y > 0 && m_ChairPin.NumberPartner(l, out bool lower) is int upper && upper >= 0 && lower && m_LoopRange[upper].y > 0)
                    NumberTogether(l, m_LoopRange[l], m_LoopRange[upper]);
            m_Memory.Prune(m_Exists);   // never cleared here: the carriers of an open rope are in no loop, and it closes again
            if (numbered > 0)
                PlateMaterial();   // the digits' picture is made with the first numbered lift (at the load), not when the camera arrives
            if (m_Ranges.Length < loops)
            {
                m_Ranges.Dispose();
                m_Ranges = new NativeArray<int2>(2 * loops, Allocator.Persistent);
            }
            if (m_Carriers.Length != m_LoggedCarriers || numbered != m_LoggedLoops)
            {
                m_LoggedCarriers = m_Carriers.Length;
                m_LoggedLoops = numbered;
                Mod.Log.Info($"{nameof(ChairNumberSystem)} [chair numbers]: {m_Carriers.Length} carrier(s) on {numbered} lift(s) have a number");
            }
        }

        private void Number(List<Entity> carriers, List<double> places, bool keep)
        {
            m_Keys.Clear();
            foreach (Entity e in carriers)
                m_Keys.Add(e.Index);
            m_Memory.Read(carriers, m_Previous);
            if (keep && ChairNumberRules.Complete(m_Previous))
            {
                m_LoopNumbers.Clear();
                m_LoopNumbers.AddRange(m_Previous);
                return;
            }
            ChairNumberRules.Assign(places, m_Keys, m_Previous, m_LoopNumbers);
            m_Memory.Keep(carriers, m_LoopNumbers);
        }

        /// <summary>The cabins of two gondolas at a mid station, where cabins run through: one row of numbers. Once every cabin has its own, it stays,
        /// whether the cabins run through or turn.</summary>
        private void NumberTogether(int lowerLoop, int2 lower, int2 upper)
        {
            m_LoopCarriers.Clear();
            for (int i = 0; i < lower.y + upper.y; i++)
                m_LoopCarriers.Add(m_Carriers[NumberAt(i, lower, upper)].Body);
            m_ChairPin.JoinedPlaces(lowerLoop, m_LoopOffsets);
            if (m_LoopOffsets.Count != m_LoopCarriers.Count)
                return;
            Number(m_LoopCarriers, m_LoopOffsets, true);
            for (int i = 0; i < m_LoopNumbers.Count; i++)
                m_Numbers[NumberAt(i, lower, upper)] = m_LoopNumbers[i];
        }

        private static int NumberAt(int i, int2 lower, int2 upper) => i < lower.y ? lower.x + i : upper.x + i - lower.y;

        /// <summary>One cabin takes another one's place at a mid station (ChairPinSystem.Seam.cs): the two change their numbers and their plates,
        /// so the number stays with the cabin that the eye follows. <paramref name="a"/>, <paramref name="b"/> = their places in the loops' lists.</summary>
        internal void Swap(int loopA, int a, Entity bodyA, int loopB, int b, Entity bodyB)
        {
            if (!m_Game)
                return;
            m_Memory.Swap(bodyA, bodyB);
            if (Owns(loopA, a, bodyA, out int i) && Owns(loopB, b, bodyB, out int k))
                (m_Numbers[i], m_Numbers[k]) = (m_Numbers[k], m_Numbers[i]);
            m_SlotOf.TryGetValue(bodyA, out Slot sa);
            m_SlotOf.TryGetValue(bodyB, out Slot sb);
            Move(bodyA, sb);
            Move(bodyB, sa);
        }

        private bool Owns(int loop, int index, Entity body, out int at)
        {
            at = -1;
            if (loop < 0 || loop >= m_LoopRange.Count || index >= m_LoopRange[loop].y || m_Carriers[m_LoopRange[loop].x + index].Body != body)
                return false;
            at = m_LoopRange[loop].x + index;
            return true;
        }

        private void Move(Entity body, Slot slot)
        {
            if (slot == null)
            {
                m_SlotOf.Remove(body);
                return;
            }
            slot.Body = body;
            m_SlotOf[body] = slot;
        }

        // ================================================================ the pick

        private void StartPick()
        {
            m_Job.Complete();
            m_Started = true;   // from here on a frame without a job means: no plate
            m_Count[0] = 0;
            if (m_ChairPin.WheelBuilds != m_SeenBuilds)
            {
                m_SeenBuilds = m_ChairPin.WheelBuilds;
                Renumber();
            }
            Camera cam = m_Carriers.Length > 0 ? m_Camera.activeCamera : null;
            if (cam == null)
                return;
            float3 at = cam.transform.position;
            float show = ChairNumberRules.ShowDistanceM(cam.fieldOfView, cam.pixelHeight);
            int near = 0;
            for (int l = 0; l < m_LoopRange.Count; l++)
                if (m_LoopRange[l].y > 0 && m_ChairPin.NumberLoopNear(l, at, show))
                    m_Ranges[near++] = m_LoopRange[l];
            if (near == 0)
                return;
            m_Transforms.Update(this);
            m_Deleted.Update(this);
            m_Hidden.Update(this);
            m_Job = new PickJob
            {
                Carriers = m_Carriers.AsArray(),
                Ranges = m_Ranges,
                RangeCount = near,
                Transforms = m_Transforms,
                Deleted = m_Deleted,
                Hidden = m_Hidden,
                Camera = at,
                Forward = cam.transform.forward,
                Cone = ChairNumberRules.ViewCone(cam.fieldOfView, cam.aspect),
                ShowM = show,
                Result = m_Result,
                Count = m_Count,
            }.Schedule(Dependency);
            Dependency = m_Job;
        }

        // ================================================================ the plates

        /// <summary>Moves the plates onto this frame's carriers (ChairNumberPlaceSystem).</summary>
        internal void Place()
        {
            if (!m_Game || !m_Started)
                return;
            m_Started = false;
            try
            {
                m_Job.Complete();
                int count = m_Count[0];
                if (count == 0 && m_SlotOf.Count == 0)
                    return;
                foreach (Slot s in m_Slots)
                    s.Seen = false;
                m_New.Clear();
                m_Builds = 0;
                for (int i = 0; i < count; i++)
                {
                    if (m_SlotOf.TryGetValue(m_Carriers[m_Result[i].Index].Body, out Slot s))
                        Put(s, m_Result[i]);
                    else
                        m_New.Add(i);
                }
                foreach (Slot s in m_Slots)
                    if (!s.Seen && s.Body != Entity.Null)
                    {
                        m_SlotOf.Remove(s.Body);
                        Free(s);
                    }
                m_New.Sort(m_Nearest);
                int free = 0;
                foreach (int i in m_New)
                {
                    if (m_Builds >= ChairNumberRules.BuildsPerFrame)
                        break;
                    while (free < m_Slots.Count && m_Slots[free].Body != Entity.Null)
                        free++;
                    if (free == m_Slots.Count)
                        m_Slots.Add(NewSlot());
                    Slot s = m_Slots[free];
                    s.Body = m_Carriers[m_Result[i].Index].Body;
                    s.Fresh = true;
                    m_SlotOf[s.Body] = s;
                    Put(s, m_Result[i]);
                    s.Go.SetActive(true);
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Put(Slot s, Pick p)
        {
            s.Seen = true;
            Carrier c = m_Carriers[p.Index];
            Show(s, m_Types[c.Loop], m_Numbers[p.Index]);
            s.Go.transform.SetPositionAndRotation(p.Position, p.Rotation);
            // A plate new on this carrier has no last place: the camera's motion alone for one frame
            MotionVectorGenerationMode motion = s.Fresh ? MotionVectorGenerationMode.Camera : MotionVectorGenerationMode.Object;
            if (s.Renderer.motionVectorGenerationMode != motion)
                s.Renderer.motionVectorGenerationMode = motion;
            s.Fresh = false;
        }

        private void Show(Slot s, string type, int number)
        {
            if (s.Number == number && s.Type == type)
                return;
            if (!s.Fresh && m_Builds >= ChairNumberRules.BuildsPerFrame)
                return;   // a new number of the same carrier waits its turn
            m_Builds++;
            s.Number = number;
            s.Type = type;
            ChairNumberRules.Build(ChairNumberRules.PlatesOf(type), number, m_Pos, m_Normal, m_Uv, m_Tris);
            m_MeshPos.Clear();
            m_MeshNormal.Clear();
            m_MeshUv.Clear();
            for (int i = 0; i < m_Pos.Count; i++)
            {
                m_MeshPos.Add(m_Pos[i]);
                m_MeshNormal.Add(m_Normal[i]);
                m_MeshUv.Add(m_Uv[i]);
            }
            s.Mesh.Clear();
            s.Mesh.SetVertices(m_MeshPos);
            s.Mesh.SetNormals(m_MeshNormal);
            s.Mesh.SetUVs(0, m_MeshUv);
            s.Mesh.SetTriangles(m_Tris, 0);   // sets the bounds too
        }

        private Slot NewSlot()
        {
            var s = new Slot { Mesh = new Mesh { name = "SkiChairNumber" }, Go = new GameObject("SkiChairNumber " + m_Slots.Count) };
            UnityEngine.Object.DontDestroyOnLoad(s.Go);
            s.Go.SetActive(false);
            s.Go.AddComponent<MeshFilter>().sharedMesh = s.Mesh;
            s.Renderer = s.Go.AddComponent<MeshRenderer>();
            TrailRibbonSystem.SetupSnowRenderer(s.Renderer, ShadowCastingMode.Off);   // the lighting inputs of vanilla's own batches
            s.Renderer.sharedMaterial = PlateMaterial();
            return s;
        }

        /// <summary>One opaque lit material for all plates: day, night, fog and shadow as for the metal behind them.</summary>
        private Material PlateMaterial()
        {
            if (m_Material != null)
                return m_Material;
            m_Picture = new Texture2D(ChairNumberRules.Columns * ChairNumberRules.CellW, ChairNumberRules.CellH, TextureFormat.RGBA32, true, false)
            {
                name = "SkiChairNumber digits",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            m_Picture.SetPixelData(ChairNumberRules.Pixels(), 0);
            m_Picture.Apply(true, true);
            Shader sh = Shader.Find("HDRP/Lit");
            Material tpl = sh == null ? Colossal.IO.AssetDatabase.AssetDatabase.global.resources.materialLibrary.GetMaterial("Default") : null;
            if (sh == null && tpl == null)
                throw new InvalidOperationException("HDRP/Lit not found and the library has no \"Default\"");
            m_Material = sh != null ? new Material(sh) : new Material(tpl);
            m_Material.name = "SkiChairNumber";
            m_Material.SetTexture("_BaseColorMap", m_Picture);
            m_Material.SetColor("_BaseColor", Color.white);
            m_Material.SetFloat("_Smoothness", 0.4f);
            m_Material.SetFloat("_Metallic", 0f);
            HDMaterial.SetSurfaceType(m_Material, false);
            HDMaterial.SetAlphaClipping(m_Material, false);
            HDMaterial.ValidateMaterial(m_Material);
            return m_Material;
        }
    }

    /// <summary>The second half of the frame: the plates onto the carriers.</summary>
    public sealed partial class ChairNumberPlaceSystem : GameSystemBase
    {
        private ChairNumberSystem m_Numbers;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Numbers = World.GetOrCreateSystemManaged<ChairNumberSystem>();
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ChairNumberPlaceSystem), perfT0);
        }

        private void OnUpdateBody() => m_Numbers.Place();
    }
}
