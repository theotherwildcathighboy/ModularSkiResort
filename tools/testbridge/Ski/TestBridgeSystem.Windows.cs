// tools/testbridge/TestBridgeSystem.Windows.cs - lit night windows. Dev bridge code, never player code.
// Op {op:"windows"}. The `set` action is a FORCED state: never save the city after it.
//
//   read {prefabs (names, default the shipped lodge / school / patrol set), all false}: per placed building of those prefabs: the
//        vanilla CitizenPresence (m_Presence, m_Delta), Building flags (Illuminated), the WorkProvider max workers, the position and the
//        y the _Win shader gets: (0.2 + presence / 255) x lightFactor x Illuminated (Game.Rendering/BatchDataHelpers.cs:59-66,
//        decompile 1.7.0f1), with the renderer's last light factor (BatchDataSystem.m_LastLightFactor, reflection).
//   set {ids ["index:version"], presence 0-255}: writes m_Presence (m_Delta 0) and makes BatchDataSystem re-stamp every building's
//        BuildingState on its next frame (m_LastCitizenPresenceVersion moved, reflection; BatchDataSystem.cs:2612-2619). Pause the sim
//        first (speed 0): CitizenPresenceSystem then does not run and the value holds.
//   lights: the mod's SkiBuildingLightsSystem last pass (option B): per building its kind, open, lift close, guests inside / seats (and
//        whether the seat numbers were known), the presence before the pass and the target it wrote. Read-only.
//   textures {match (substrings)}: loaded Texture objects whose name contains one of them (name, size, format, runtime bytes), and
//        the count / MB of every loaded Texture. Answers "is a texture of a mesh nobody draws resident".
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Buildings;
using Game.Companies;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private static readonly string[] kR23Prefabs =
        {
            "SkiLodgeGrand", "SkiLodgeSummit", "SkiLodgeMid", "SkiAFrameDayLodge", "SkiLodgeHut", "SkiSchool", "SkiPatrolHQ", "SkiPatrolHut",
            "SkiGroomingShed", "SkiPumpHouse", "SkiAvalancheCannon",
        };

        private JObject WindowsCommand(JObject args)
        {
            switch ((string)args["action"] ?? "read")
            {
                case "read": return WindowsRead(args);
                case "set": return WindowsSet(args);
                case "textures": return WindowsTextures(args);
                case "lights": return WindowsLights();
                default: throw new ArgumentException("windows: action read | set | textures | lights");
            }
        }

        private object R23BatchField(string name, object value = null)
        {
            BatchDataSystem sys = World.GetExistingSystemManaged<BatchDataSystem>() ?? throw new InvalidOperationException("no BatchDataSystem");
            FieldInfo f = typeof(BatchDataSystem).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                          ?? throw new InvalidOperationException($"BatchDataSystem has no {name} (game patch?)");
            if (value != null)
                f.SetValue(sys, value);
            return f.GetValue(sys);
        }

        private JObject WindowsRead(JObject args)
        {
            HashSet<string> names = args["prefabs"] != null ? new HashSet<string>(Names(args["prefabs"])) : new HashSet<string>(kR23Prefabs);
            bool all = (bool?)args["all"] == true;
            float light = (float)R23BatchField("m_LastLightFactor");
            var rows = new JArray();
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<CitizenPresence>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Game.Common.Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            try
            {
                using NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp);
                foreach (Entity e in es)
                {
                    string prefab = m_Prefabs.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab);
                    if (!all && !names.Contains(prefab))
                        continue;
                    CitizenPresence cp = EntityManager.GetComponentData<CitizenPresence>(e);
                    Building b = EntityManager.GetComponentData<Building>(e);
                    bool lit = (b.m_Flags & Game.Buildings.BuildingFlags.Illuminated) != 0;
                    int workers = EntityManager.HasComponent<WorkProvider>(e) ? EntityManager.GetComponentData<WorkProvider>(e).m_MaxWorkers : -1;
                    var pos = EntityManager.HasComponent<Game.Objects.Transform>(e) ? EntityManager.GetComponentData<Game.Objects.Transform>(e).m_Position : default;
                    bool abandoned = EntityManager.HasComponent<Abandoned>(e) || EntityManager.HasComponent<Game.Common.Destroyed>(e);
                    double y = abandoned || !lit ? 0 : (0.2 + cp.m_Presence * 0.0031372549) * light;
                    rows.Add(new JObject
                    {
                        ["id"] = EntityId(e), ["prefab"] = prefab, ["presence"] = cp.m_Presence, ["delta"] = cp.m_Delta, ["illuminated"] = lit,
                        ["abandoned"] = abandoned, ["maxWorkers"] = workers, ["y"] = Math.Round(y, 3),
                        ["pos"] = new JArray(Math.Round(pos.x, 1), Math.Round(pos.y, 1), Math.Round(pos.z, 1)),
                    });
                }
            }
            finally { q.Dispose(); }
            return new JObject { ["lightFactor"] = light, ["simSpeed"] = m_Simulation.selectedSpeed, ["count"] = rows.Count, ["rows"] = rows };
        }

        private JObject WindowsSet(JObject args)
        {
            int p = (int?)args["presence"] ?? throw new ArgumentException("windows set: presence 0-255");
            if (p < 0 || p > 255)
                throw new ArgumentException("windows set: presence 0-255");
            var done = new JArray();
            foreach (string id in Names(args["ids"]))
            {
                Entity e = ParseEntity(id);
                if (!EntityManager.HasComponent<CitizenPresence>(e))
                    throw new ArgumentException($"{id} has no CitizenPresence");
                EntityManager.SetComponentData(e, new CitizenPresence { m_Presence = (byte)p, m_Delta = 0 });
                done.Add(id);
            }
            uint v = (uint)R23BatchField("m_LastCitizenPresenceVersion");
            R23BatchField("m_LastCitizenPresenceVersion", unchecked(v - 1));
            return new JObject
            {
                ["set"] = done, ["presence"] = p, ["simSpeed"] = m_Simulation.selectedSpeed,
                ["note"] = m_Simulation.selectedSpeed > 0 ? "the sim runs: CitizenPresenceSystem may overwrite it; pause first" : "held while paused; never save after it",
            };
        }

        private JObject WindowsLights()
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiBuildingLightsSystem")
                ?? throw new InvalidOperationException("SkiBuildingLightsSystem not found (the mod is older than r23/windows)");
            object sys = World.GetExistingSystemManaged(type) ?? throw new InvalidOperationException("SkiBuildingLightsSystem is not registered");
            MethodInfo read = type.GetMethod("DevRead", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("SkiBuildingLightsSystem has no DevRead");
            return JObject.Parse((string)read.Invoke(sys, null));
        }

        private JObject WindowsTextures(JObject args)
        {
            string[] match = Names(args["match"]).ToArray();
            Texture[] all = Resources.FindObjectsOfTypeAll<Texture>();
            long total = 0;
            var rows = new JArray();
            foreach (Texture t in all)
            {
                long bytes = Profiler.GetRuntimeMemorySizeLong(t);   // 0 in a non-development player: fall back to the format size
                if (bytes == 0 && t.graphicsFormat != GraphicsFormat.None)
                {
                    for (int m = 0; m < Math.Max(1, t.mipmapCount); m++)
                        bytes += (long)GraphicsFormatUtility.ComputeMipmapSize(Math.Max(1, t.width >> m), Math.Max(1, t.height >> m), t.graphicsFormat);
                    if (t is Texture2DArray arr)
                        bytes *= arr.depth;
                }
                total += bytes;
                if (match.Length > 0 && match.Any(m => t.name.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0))
                    rows.Add(new JObject
                    {
                        ["name"] = t.name, ["w"] = t.width, ["h"] = t.height, ["format"] = t is Texture2D t2 ? t2.format.ToString() : t.GetType().Name,
                        ["mips"] = t.mipmapCount, ["mib"] = Math.Round(bytes / 1048576.0, 2),
                    });
            }
            return new JObject
            {
                ["matched"] = rows.Count, ["matchedMib"] = Math.Round(rows.Sum(r => (double)r["mib"]), 2), ["rows"] = rows,
                ["allTextures"] = all.Length, ["allMib"] = Math.Round(total / 1048576.0, 1),
                // Unity's own counters (work in a release player): the bytes of loaded textures now, and the total if nothing streamed.
                ["unityCurrentTextureMib"] = Math.Round(Texture.currentTextureMemory / 1048576.0, 1),
                ["unityTotalTextureMib"] = Math.Round(Texture.totalTextureMemory / 1048576.0, 1),
                ["gpuMemoryMb"] = SystemInfo.graphicsMemorySize,
            };
        }
    }
}
