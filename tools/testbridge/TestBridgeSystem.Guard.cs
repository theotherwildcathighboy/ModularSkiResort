// Op "guard": finds writes to a component that the entity does not have. The player build has no check for them: the value goes to a
// wrong address, and the write's version number lands in the archetype's own list of chunks. The game dies later, when it uses that entry.
//   {op:"guard", on:true|false}   look at every archetype's chunk list four times per frame (off by default)
//   {op:"guard", test:true}     makes one such write on an entity of its own, to prove that a look finds it. Quit the game afterwards.
//   {op:"guard"}                  the findings so far, and what a look costs
// A finding names the archetype, and the system whose last run had that version number: that system (or its job) made the write.
// If it ran again since, the systems just below and above that number narrow it down. Read-only: the damage stays.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Game;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace SkiTestBridge
{
    /// <summary>One look per phase it is registered in (Mod.cs).</summary>
    public partial class TestBridgeGuardSystem : GameSystemBase
    {
        internal static bool s_On;
        internal static readonly JArray s_Found = new JArray();
        internal static long s_Looks, s_Ticks, s_MaxTicks;
        internal static int s_Archetypes, s_MaxChunk;
        internal static string s_Off;

        // Offsets into the engine's internal Archetype struct, read by name (Offsets). LayoutFits compares what they give with the public counts.
        private static int s_DataAt = -1, s_CountAt, s_EmptyPtrAt, s_EmptyLengthAt;
        private const int ChunkLimit = 1 << 20;
        private const int RefreshLooks = 4, MaxFound = 40;

        private UpdateSystem m_Updates;
        private NativeList<EntityArchetype> m_All;
        private readonly HashSet<(long, int, int)> m_Known = new HashSet<(long, int, int)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Updates = World.GetOrCreateSystemManaged<UpdateSystem>();
            m_All = new NativeList<EntityArchetype>(8192, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            m_All.Dispose();
            base.OnDestroy();
        }

        protected override unsafe void OnUpdate()
        {
            if (!s_On)
                return;
            long t0 = Stopwatch.GetTimestamp();
            if (m_All.Length == 0 || s_Looks % RefreshLooks == 0)
            {
                m_All.Clear();
                EntityManager.GetAllArchetypes(m_All);
                s_Archetypes = m_All.Length;
                if (!LayoutFits())
                {
                    s_On = false;
                    return;
                }
            }
            for (int i = 0; i < m_All.Length; i++)
            {
                EntityArchetype archetype = m_All[i];
                byte* a = *(byte**)&archetype;
                if (a == null)
                    continue;
                Look(archetype, *(int**)(a + s_DataAt), *(int*)(a + s_CountAt), 0);
                Look(archetype, *(int**)(a + s_EmptyPtrAt), *(int*)(a + s_EmptyLengthAt), 1);
            }
            s_Looks++;
            long ticks = Stopwatch.GetTimestamp() - t0;
            s_Ticks += ticks;
            s_MaxTicks = Math.Max(s_MaxTicks, ticks);
        }

        private static void Offsets()
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            int At(Type type, string field) => UnsafeUtility.GetFieldOffset(type.GetField(field, all) ?? throw new MissingFieldException(type.Name, field));
            Type archetype = typeof(EntityArchetype).Assembly.GetType("Unity.Entities.Archetype", true);
            Type data = archetype.GetField("Chunks", all).FieldType, empty = archetype.GetField("ChunksWithEmptySlots", all).FieldType;
            int chunks = At(archetype, "Chunks"), slots = At(archetype, "ChunksWithEmptySlots");
            s_CountAt = chunks + At(data, "<Count>k__BackingField");
            s_EmptyPtrAt = slots + At(empty, "Ptr");
            s_EmptyLengthAt = slots + At(empty, "m_length");
            s_DataAt = chunks + At(data, "m_Data");
        }

        private unsafe bool LayoutFits()
        {
            if (s_DataAt < 0)
                Offsets();
            for (int i = 0; i < m_All.Length; i++)
            {
                EntityArchetype archetype = m_All[i];
                byte* a = *(byte**)&archetype;
                if (a == null || (*(int*)(a + s_CountAt) == archetype.ChunkCount && *(int*)(a + s_EmptyLengthAt) >= 0 && *(int*)(a + s_EmptyLengthAt) <= archetype.ChunkCount))
                    continue;
                s_Off = $"the engine's layout differs from the one this op knows (archetype {i}): no looks";
                Mod.Log.Warn("Guard: " + s_Off);
                return false;
            }
            return true;
        }

        private unsafe void Look(EntityArchetype archetype, int* list, int count, int which)
        {
            for (int i = 0; i < count; i++)
            {
                int chunk = list[i];
                if ((uint)chunk < ChunkLimit)
                {
                    s_MaxChunk = Math.Max(s_MaxChunk, chunk);
                    continue;
                }
                if (s_Found.Count < MaxFound && m_Known.Add(((long)list, i, chunk)))
                    Report(archetype, i, count, unchecked((uint)chunk), which);
            }
        }

        private void Report(EntityArchetype archetype, int slot, int count, uint value, int which)
        {
            string types;
            using (NativeArray<ComponentType> list = archetype.GetComponentTypes(Allocator.Temp))
                types = string.Join(", ", list.Select(t => t.GetManagedType()?.Name ?? t.TypeIndex.Value.ToString()));
            uint now = GlobalSystemVersion;
            var systems = new List<(long ago, string name)>();
            foreach (ComponentSystemBase s in World.Systems)
                systems.Add((unchecked((int)(s.LastSystemVersion - value)), s.GetType().FullName));
            var row = new JObject
            {
                ["phase"] = m_Updates.currentPhase.ToString(), ["frame"] = UnityEngine.Time.frameCount, ["list"] = which == 0 ? "chunks" : "chunks with empty slots",
                ["slot"] = $"{slot} of {count}", ["value"] = $"0x{value:x8}", ["versionNow"] = $"0x{now:x8}", ["versionsAgo"] = unchecked((int)(now - value)),
                ["by"] = new JArray(systems.Where(s => s.ago == 0).Select(s => s.name)),
                ["ranBefore"] = new JArray(systems.Where(s => s.ago < 0).OrderByDescending(s => s.ago).Take(4).Select(s => $"{s.ago} {s.name}")),
                ["ranAfter"] = new JArray(systems.Where(s => s.ago > 0).OrderBy(s => s.ago).Take(4).Select(s => $"+{s.ago} {s.name}")),
                ["archetype"] = types,
            };
            s_Found.Add(row);
            Mod.Log.Error("Guard: a write to a component that the entity does not have: " + row.ToString(Newtonsoft.Json.Formatting.None));
        }
    }

    /// <summary>Marks the entity of the op's own test, so that its archetype holds nothing else.</summary>
    internal struct GuardTestOnly : IComponentData
    {
        public int Value { get; set; }
    }

    public partial class TestBridgeSystem
    {
        private JObject GuardCommand(JObject args)
        {
            if (args["on"] != null)
                TestBridgeGuardSystem.s_On = (bool)args["on"];
            if ((bool?)args["test"] == true)
            {
                Entity e = EntityManager.CreateEntity();
                EntityManager.AddComponentData(e, default(GuardTestOnly));
                EntityManager.SetComponentData(e, new Game.Objects.Elevation { m_Elevation = 1f });   // it has no Elevation: the fault on purpose
            }
            double ms = 1000.0 / Stopwatch.Frequency;
            return new JObject
            {
                ["on"] = TestBridgeGuardSystem.s_On, ["off"] = TestBridgeGuardSystem.s_Off, ["looks"] = TestBridgeGuardSystem.s_Looks, ["archetypes"] = TestBridgeGuardSystem.s_Archetypes,
                ["highestChunk"] = TestBridgeGuardSystem.s_MaxChunk, ["msPerLook"] = Math.Round(TestBridgeGuardSystem.s_Ticks * ms / Math.Max(1, TestBridgeGuardSystem.s_Looks), 3),
                ["msMax"] = Math.Round(TestBridgeGuardSystem.s_MaxTicks * ms, 3), ["found"] = TestBridgeGuardSystem.s_Found.DeepClone(),
            };
        }
    }
}
