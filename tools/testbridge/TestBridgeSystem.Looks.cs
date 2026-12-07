// Op "looks" (r18/looks, 1.1: T323 snow gun spray, T304 Grand Lodge lighting, T305 tram top lights, OPP #6 rock tint). Runtime A/B
// switches for the slot's look picks. Dev only, nothing is saved: every change lives in this run of the game. Never save after it
// (a save keeps the swapped sub-objects of T305). "reset" puts everything back; quitting does too.
// Report: docs/research/1.1/R18-LOOKS-REPORT.md (slot steps, candidates, what the code below rests on). Citations: decompile 1.7.0f1.
// The spray candidate must be an ImportedData prefab: VFXSystem builds its VisualEffect table once (Game.Effects/VFXSystem.cs:134-169).
//
//   spray  : {graph: "none" | "Fountain" | "FountainSmall" | "Sewage" | "ExtinguishingHelicopter", tilt (deg, 0), yaw (deg, per gun
//            default), scale (x the plume row, 1), lift (m, 0)}. Adds a second effect row on the six plume guns that points at OUR
//            SkiSnowGunSpray (ImportedData; Disaster-gated like the plume, so the plume's lease switches it and the plume's cap of 256
//            nearest guns is its cap), at the plume row's muzzle, tilted `tilt` degrees from vertical toward the barrel aim (towers and
//            fan yaw -22 deg, lances 0 deg: snow-gun-plume-2026-10-17.md section 4). The graph is put on the spray's VisualEffect from
//            the vanilla VFX of the same name (the vfxprobe swap; T270 showed it renders). "none" removes the rows.
//            A changed row is removed first and added again 3 frames later, so EffectControlSystem enables a FRESH instance with the
//            new rotation (T270 left open whether a tilt reaches an instance that is already on: EffectControlSystem.cs:877-918
//            keeps the old entry when index and prefab match).
//   state  : spray rows per gun, the spray and plume VisualEffects (graph, Count, live particles), the swapped light rows and meshes.
//   lights : {building: "SkiTramTopStationBuilding", from: "LightpoleParkRandom01", to: "<prefab name>", yaw (deg, 0), dy (m, 0)}
//            points the building prefab's SubObject rows of `from` at `to` (position kept; yaw added) and stamps Updated on its
//            placed buildings, so SubObjectSystem replaces the props (SubObjectSystem.cs:4116-4124 query, :1282 removes the unused
//            old ones). {to: "reset"} puts the rows back. T305 candidates: SkiPisteFloodlightLow (ours, the FG / DQ station lamp since
//            DECISIONS 247), "Street Light Single Placeholder" (vanilla, 6.35 m single arm), LightpoleCommercialRandom01 (vanilla,
//            10.6 m double arm).
//   mesh   : {prefab: "SkiLodgeGrand", from: "SkiLodgeSwankyBottomT Mesh", to: "<mesh prefab name>" | "reset", updated (false)}
//            points the object prefab's SubMesh rows at another RenderPrefab and stamps BatchesUpdated (Updated with updated: true)
//            on its placed objects, so the batches are built again. T304: the Grand Lodge `_Win` builds (lit rooms) after their import.
//   rock   : {mesh: "<mesh prefab name>", channel: 0 | 1 | 2 | "off"} sets that mesh's ColorVariation rows to the external source
//            TerrainRock on one channel (rock color n -> mesh channel n, ColorProperties.cs:142-162, MeshColorSystem.cs:931-943).
//            On our family sheet every channel is a recolor slot (R paint, G trim, B casings), so this previews the map's rock color
//            on that slot, not on the stone: a color check across biomes, not the feature. {rock: "colors"} (no mesh) replies the
//            map's three rock colors (TerrainMaterialSystem.RockColors) and the render settings prefab.
//   reset  : everything above back.
using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.VFX;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        // The guns whose prefab carries the plume row (SkiSnowGunPlumeSystem.GunNames).
        private static readonly string[] LooksGunNames =
        {
            "SkiSnowGunTower", "SkiSnowGunTowerLow", "SkiSnowGunTowerTall",
            "SkiSnowGunFan", "SkiSnowGunLance", "SkiSnowGunLanceTall",
        };

        private const string LooksSprayEffect = "SkiSnowGunSpray";
        private const string LooksPlumeEffect = "SkiSnowGunPlume";

        // Candidate graph -> the vanilla VFX prefab whose VisualEffect carries it (VFXSystem.cs:146: "VFX " + prefab name).
        private static readonly Dictionary<string, string> LooksSprayGraphs = new Dictionary<string, string>
        {
            ["Fountain"] = "FountainVFX",
            ["FountainSmall"] = "FountainSmallVFX",
            ["Sewage"] = "SewageVFX",
            ["ExtinguishingHelicopter"] = "ExtinguishingHelicopterVFX",
        };

        private sealed class LooksSprayPending
        {
            public string graph;
            public float tilt;
            public float? yaw;
            public float scale;
            public float lift;
            public int frames;
        }

        private LooksSprayPending m_LooksPending;
        private string m_LooksSprayGraph = "none";
        private float m_LooksSprayTilt;
        private readonly Dictionary<(Entity, int), SubObject> m_LooksSubSaved = new Dictionary<(Entity, int), SubObject>();
        private readonly Dictionary<(Entity, int), Entity> m_LooksMeshSaved = new Dictionary<(Entity, int), Entity>();
        private readonly Dictionary<(Entity, int), ColorVariation> m_LooksColorSaved = new Dictionary<(Entity, int), ColorVariation>();

        private JObject LooksCommand(JObject args)
        {
            string action = (string)args["action"] ?? "state";
            switch (action)
            {
                case "spray": return LooksSpray(args);
                case "state": return LooksState();
                case "lights": return LooksLights(args);
                case "mesh": return LooksMesh(args);
                case "rock": return LooksRock(args);
                case "reset": return LooksReset();
                default: throw new ArgumentException("looks action: spray, state, lights, mesh, rock, reset");
            }
        }

        /// <summary>The barrel aim of a gun in its prefab frame (deg about +Y from +Z): towers and fan -22, lances 0.</summary>
        private static float LooksGunYaw(string gun) => gun.StartsWith("SkiSnowGunLance", StringComparison.Ordinal) ? 0f : -22f;

        /// <summary>A rotation that leans +Y by `tiltDeg` toward the horizontal direction `yawDeg` (from +Z, about +Y).</summary>
        private static quaternion LooksTilt(float yawDeg, float tiltDeg)
        {
            if (math.abs(tiltDeg) < 1e-4f)
                return quaternion.identity;
            float y = math.radians(yawDeg);
            float3 dir = new float3(math.sin(y), 0f, math.cos(y));
            float3 axis = math.normalize(math.cross(new float3(0f, 1f, 0f), dir));
            return quaternion.AxisAngle(axis, math.radians(tiltDeg));
        }

        private JObject LooksSpray(JObject args)
        {
            string graph = (string)args["graph"] ?? "none";
            if (graph != "none" && !LooksSprayGraphs.ContainsKey(graph))
                throw new ArgumentException("spray graph: none, " + string.Join(", ", LooksSprayGraphs.Keys));
            var pending = new LooksSprayPending
            {
                graph = graph,
                tilt = (float?)args["tilt"] ?? 0f,
                yaw = (float?)args["yaw"],
                scale = (float?)args["scale"] ?? 1f,
                lift = (float?)args["lift"] ?? 0f,
                frames = 3,
            };
            FindPrefabEntity(LooksSprayEffect);   // throws when SkiSnowGunSpray is not installed in ImportedData
            int removed = LooksSprayRemoveRows(out int stamped);
            if (graph == "none")
            {
                m_LooksPending = null;
                m_LooksSprayGraph = "none";
                Mod.Log.Info($"looks spray: none ({removed} row(s) removed, {stamped} gun(s) stamped)");
                return new JObject { ["graph"] = "none", ["removed"] = removed, ["placedStamped"] = stamped };
            }
            JObject swap = VfxSwap(LooksSprayEffect, LooksSprayGraphs[graph]);
            if (removed == 0)
                return LooksSprayApply(pending, swap);
            m_LooksPending = pending;   // TickLooks adds the rows after 3 frames: a fresh enable with the new rotation
            return new JObject
            {
                ["graph"] = graph, ["tilt"] = pending.tilt, ["removed"] = removed, ["placedStamped"] = stamped, ["swap"] = swap,
                ["pending"] = true, ["note"] = "rows are added again in 3 frames; read them with looks state",
            };
        }

        private void TickLooks()
        {
            if (m_LooksPending == null)
                return;
            if (--m_LooksPending.frames > 0)
                return;
            LooksSprayPending p = m_LooksPending;
            m_LooksPending = null;
            try
            {
                LooksSprayApply(p, null);
            }
            catch (Exception e)
            {
                Mod.Log.Warn("looks spray: deferred add failed: " + e);
            }
        }

        /// <summary>Removes every spray row from the gun prefabs; stamps their placed guns. Returns the row count.</summary>
        private int LooksSprayRemoveRows(out int stamped)
        {
            Entity spray = FindPrefabEntity(LooksSprayEffect);
            var guns = new List<Entity>();
            foreach (string n in LooksGunNames)
                guns.Add(FindPrefabEntity(n));
            int removed = 0;
            var touched = new HashSet<Entity>();
            foreach (Entity gp in guns)
            {
                if (!EntityManager.HasBuffer<Effect>(gp))
                    continue;
                DynamicBuffer<Effect> fx = EntityManager.GetBuffer<Effect>(gp);
                for (int i = fx.Length - 1; i >= 0; i--)
                {
                    if (fx[i].m_Effect != spray)
                        continue;
                    fx.RemoveAt(i);
                    removed++;
                    touched.Add(gp);
                }
            }
            stamped = VfxStampPlaced(touched);
            return removed;
        }

        private JObject LooksSprayApply(LooksSprayPending p, JObject swap)
        {
            Entity spray = FindPrefabEntity(LooksSprayEffect);
            Entity plume = FindPrefabEntity(LooksPlumeEffect);
            var guns = new List<(string, Entity)>();
            foreach (string n in LooksGunNames)
                guns.Add((n, FindPrefabEntity(n)));
            var rows = new JArray();
            var touched = new HashSet<Entity>();
            foreach ((string name, Entity gp) in guns)
            {
                if (!EntityManager.HasBuffer<Effect>(gp))
                {
                    rows.Add(new JObject { ["gun"] = name, ["row"] = "no Effect buffer" });
                    continue;
                }
                DynamicBuffer<Effect> fx = EntityManager.GetBuffer<Effect>(gp);
                int pi = -1;
                for (int i = 0; i < fx.Length; i++)
                    if (fx[i].m_Effect == plume) { pi = i; break; }
                if (pi < 0)
                {
                    rows.Add(new JObject { ["gun"] = name, ["row"] = "no plume row" });
                    continue;
                }
                Effect s = fx[pi];
                float yaw = p.yaw ?? LooksGunYaw(name);
                s.m_Effect = spray;
                s.m_Scale = s.m_Scale * p.scale;
                s.m_Position = s.m_Position + new float3(0f, p.lift, 0f);
                s.m_Rotation = math.mul(s.m_Rotation, LooksTilt(yaw, p.tilt));
                fx.Add(s);
                touched.Add(gp);
                float3 up = math.mul(s.m_Rotation, new float3(0f, 1f, 0f));
                rows.Add(new JObject
                {
                    ["gun"] = name, ["index"] = fx.Length - 1, ["yaw"] = yaw,
                    ["axis"] = new JArray(Math.Round(up.x, 3), Math.Round(up.y, 3), Math.Round(up.z, 3)),
                    ["scale"] = Math.Round(s.m_Scale.x, 3),
                });
            }
            int stamped = VfxStampPlaced(touched);
            m_LooksSprayGraph = p.graph;
            m_LooksSprayTilt = p.tilt;
            Mod.Log.Info($"looks spray: {p.graph} tilt {p.tilt} on {touched.Count} gun prefab(s), {stamped} placed gun(s) stamped");
            var r = new JObject { ["graph"] = p.graph, ["tilt"] = p.tilt, ["rows"] = rows, ["placedStamped"] = stamped };
            if (swap != null)
                r["swap"] = swap;
            return r;
        }

        private JObject LooksState()
        {
            var r = new JObject { ["sprayGraph"] = m_LooksSprayGraph, ["sprayTilt"] = m_LooksSprayTilt, ["pending"] = m_LooksPending != null };
            var effects = new JArray();
            foreach (string n in new[] { LooksSprayEffect, LooksPlumeEffect })
            {
                VisualEffect ve = VfxFind(n);
                effects.Add(new JObject
                {
                    ["name"] = n, ["found"] = ve != null,
                    ["asset"] = ve != null && ve.visualEffectAsset != null ? ve.visualEffectAsset.name : null,
                    ["count"] = ve != null && ve.HasInt("Count") ? ve.GetInt("Count") : -1,
                    ["aliveParticles"] = ve != null ? ve.aliveParticleCount : -1,
                });
            }
            r["effects"] = effects;
            Entity spray = Entity.Null;
            try { spray = FindPrefabEntity(LooksSprayEffect); } catch (ArgumentException) { r["sprayPrefab"] = "not installed"; }
            var guns = new JArray();
            foreach (string n in LooksGunNames)
            {
                Entity gp = FindPrefabEntity(n);
                int rows = 0;
                if (spray != Entity.Null && EntityManager.HasBuffer<Effect>(gp))
                {
                    DynamicBuffer<Effect> fx = EntityManager.GetBuffer<Effect>(gp);
                    for (int i = 0; i < fx.Length; i++)
                        if (fx[i].m_Effect == spray) rows++;
                }
                guns.Add(new JObject { ["gun"] = n, ["sprayRows"] = rows });
            }
            r["guns"] = guns;
            r["lightRowsSwapped"] = m_LooksSubSaved.Count;
            r["meshRowsSwapped"] = m_LooksMeshSaved.Count;
            r["colorRowsChanged"] = m_LooksColorSaved.Count;
            return r;
        }

        private JObject LooksLights(JObject args)
        {
            string building = (string)args["building"] ?? "SkiTramTopStationBuilding";
            string to = (string)args["to"] ?? throw new ArgumentException("lights: give `to` (a prefab name or \"reset\")");
            Entity bp = FindPrefabEntity(building);
            if (!EntityManager.HasBuffer<SubObject>(bp))
                throw new ArgumentException(building + " has no SubObject buffer");
            if (to == "reset")
            {
                int back = LooksLightsReset(bp);
                int st = LooksStamp(new HashSet<Entity> { bp }, updated: true);
                return new JObject { ["building"] = building, ["restored"] = back, ["placedStamped"] = st };
            }
            string from = (string)args["from"] ?? "LightpoleParkRandom01";
            Entity fromE = FindPrefabEntity(from);
            Entity toE = FindPrefabEntity(to);
            float yaw = (float?)args["yaw"] ?? 0f;
            float dy = (float?)args["dy"] ?? 0f;
            LooksLightsReset(bp);   // always from the shipped rows, so candidates never stack
            DynamicBuffer<SubObject> subs = EntityManager.GetBuffer<SubObject>(bp);
            var rows = new JArray();
            for (int i = 0; i < subs.Length; i++)
            {
                SubObject so = subs[i];
                if (so.m_Prefab != fromE)
                    continue;
                m_LooksSubSaved[(bp, i)] = so;
                so.m_Prefab = toE;
                so.m_Position = so.m_Position + new float3(0f, dy, 0f);
                so.m_Rotation = math.mul(quaternion.RotateY(math.radians(yaw)), so.m_Rotation);
                subs[i] = so;
                rows.Add(new JArray(i, Math.Round(so.m_Position.x, 2), Math.Round(so.m_Position.y, 2), Math.Round(so.m_Position.z, 2)));
            }
            int stamped = LooksStamp(new HashSet<Entity> { bp }, updated: true);
            Mod.Log.Info($"looks lights: {building} {rows.Count} row(s) {from} -> {to} (yaw {yaw}, dy {dy}), {stamped} placed stamped");
            return new JObject { ["building"] = building, ["from"] = from, ["to"] = to, ["rows"] = rows, ["placedStamped"] = stamped };
        }

        private int LooksLightsReset(Entity onlyPrefab)
        {
            int n = 0;
            var done = new List<(Entity, int)>();
            foreach (KeyValuePair<(Entity, int), SubObject> kv in m_LooksSubSaved)
            {
                (Entity prefab, int i) = kv.Key;
                if (onlyPrefab != Entity.Null && prefab != onlyPrefab)
                    continue;
                done.Add(kv.Key);
                if (!EntityManager.Exists(prefab) || !EntityManager.HasBuffer<SubObject>(prefab))
                    continue;
                DynamicBuffer<SubObject> subs = EntityManager.GetBuffer<SubObject>(prefab);
                if (i < subs.Length)
                {
                    subs[i] = kv.Value;
                    n++;
                }
            }
            foreach ((Entity, int) k in done)
                m_LooksSubSaved.Remove(k);
            return n;
        }

        private JObject LooksMesh(JObject args)
        {
            string prefab = (string)args["prefab"] ?? "SkiLodgeGrand";
            string to = (string)args["to"] ?? throw new ArgumentException("mesh: give `to` (a mesh prefab name or \"reset\")");
            bool updated = (bool?)args["updated"] ?? false;
            Entity op = FindPrefabEntity(prefab);
            if (!EntityManager.HasBuffer<SubMesh>(op))
                throw new ArgumentException(prefab + " has no SubMesh buffer");
            int back = LooksMeshReset(op);
            if (to == "reset")
            {
                int st = LooksStamp(new HashSet<Entity> { op }, updated);
                return new JObject { ["prefab"] = prefab, ["restored"] = back, ["placedStamped"] = st };
            }
            string from = (string)args["from"] ?? throw new ArgumentException("mesh: give `from` (the mesh prefab name to replace)");
            Entity fromE = FindPrefabEntity(from);
            Entity toE = FindPrefabEntity(to);
            DynamicBuffer<SubMesh> meshes = EntityManager.GetBuffer<SubMesh>(op);
            int n = 0;
            for (int i = 0; i < meshes.Length; i++)
            {
                SubMesh sm = meshes[i];
                if (sm.m_SubMesh != fromE)
                    continue;
                m_LooksMeshSaved[(op, i)] = sm.m_SubMesh;
                sm.m_SubMesh = toE;
                meshes[i] = sm;
                n++;
            }
            int stamped = LooksStamp(new HashSet<Entity> { op }, updated);
            Mod.Log.Info($"looks mesh: {prefab} {n} row(s) {from} -> {to}, {stamped} placed stamped ({(updated ? "Updated" : "BatchesUpdated")})");
            return new JObject { ["prefab"] = prefab, ["from"] = from, ["to"] = to, ["rows"] = n, ["placedStamped"] = stamped };
        }

        private int LooksMeshReset(Entity onlyPrefab)
        {
            int n = 0;
            var done = new List<(Entity, int)>();
            foreach (KeyValuePair<(Entity, int), Entity> kv in m_LooksMeshSaved)
            {
                (Entity prefab, int i) = kv.Key;
                if (onlyPrefab != Entity.Null && prefab != onlyPrefab)
                    continue;
                done.Add(kv.Key);
                if (!EntityManager.Exists(prefab) || !EntityManager.HasBuffer<SubMesh>(prefab))
                    continue;
                DynamicBuffer<SubMesh> meshes = EntityManager.GetBuffer<SubMesh>(prefab);
                if (i < meshes.Length)
                {
                    SubMesh sm = meshes[i];
                    sm.m_SubMesh = kv.Value;
                    meshes[i] = sm;
                    n++;
                }
            }
            foreach ((Entity, int) k in done)
                m_LooksMeshSaved.Remove(k);
            return n;
        }

        private JObject LooksRock(JObject args)
        {
            string mesh = (string)args["mesh"];
            if (string.IsNullOrEmpty(mesh))
                return LooksRockColors();
            Entity me = FindPrefabEntity(mesh);
            if (!EntityManager.HasBuffer<ColorVariation>(me))
                throw new ArgumentException(mesh + " has no ColorVariation buffer (no ColorProperties)");
            JToken ch = args["channel"];
            bool off = ch == null || (ch.Type == JTokenType.String && (string)ch == "off");
            int channel = off ? -1 : (int)ch;
            if (!off && (channel < 0 || channel > 2))
                throw new ArgumentException("rock channel: 0, 1, 2 or \"off\"");
            DynamicBuffer<ColorVariation> cv = EntityManager.GetBuffer<ColorVariation>(me);
            int n = 0;
            for (int i = 0; i < cv.Length; i++)
            {
                if (m_LooksColorSaved.TryGetValue((me, i), out ColorVariation saved))
                    cv[i] = saved;
                if (off)
                    continue;
                ColorVariation v = cv[i];
                if (!m_LooksColorSaved.ContainsKey((me, i)))
                    m_LooksColorSaved[(me, i)] = v;
                v.m_ColorSourceType = ColorSourceType.TerrainRock;
                for (int c = 0; c < 3; c++)
                    v.SetExternalChannelIndex(c, c == channel ? channel : -1);
                cv[i] = v;
                n++;
            }
            if (off)
            {
                var drop = new List<(Entity, int)>();
                foreach ((Entity, int) k in m_LooksColorSaved.Keys)
                    if (k.Item1 == me) drop.Add(k);
                foreach ((Entity, int) k in drop)
                    m_LooksColorSaved.Remove(k);
            }
            int stamped = LooksStampMeshUsers(me);
            JObject colors = LooksRockColors();
            Mod.Log.Info($"looks rock: {mesh} channel {(off ? "off" : channel.ToString())} ({n} variation row(s)), {stamped} placed stamped");
            return new JObject { ["mesh"] = mesh, ["channel"] = off ? (JToken)"off" : channel, ["rows"] = n, ["placedStamped"] = stamped, ["rock"] = colors };
        }

        private JObject LooksRockColors()
        {
            TerrainMaterialSystem tms = World.GetOrCreateSystemManaged<TerrainMaterialSystem>();
            ColorSet rc = tms.RockColors;
            string settings = null;
            FieldInfo f = typeof(TerrainMaterialSystem).GetField("m_TerrainRenderSettingsPrefab", BindingFlags.Instance | BindingFlags.NonPublic);
            if (f != null && f.GetValue(tms) is PrefabBase p)
                settings = p.name;
            JArray Col(Color c) => new JArray(Math.Round(c.r, 4), Math.Round(c.g, 4), Math.Round(c.b, 4), Math.Round(c.a, 4));
            return new JObject
            {
                ["renderSettings"] = settings ?? "(fallback or none)",
                ["rock0"] = Col(rc.m_Channel0), ["rock1"] = Col(rc.m_Channel1), ["rock2"] = Col(rc.m_Channel2),
            };
        }

        /// <summary>Stamps BatchesUpdated on every placed object whose prefab's SubMesh rows name `mesh`.</summary>
        private int LooksStampMeshUsers(Entity mesh)
        {
            var users = new HashSet<Entity>();
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<SubMesh>());
            NativeArray<Entity> ents = q.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < ents.Length; i++)
                {
                    DynamicBuffer<SubMesh> sm = EntityManager.GetBuffer<SubMesh>(ents[i], isReadOnly: true);
                    for (int j = 0; j < sm.Length; j++)
                        if (sm[j].m_SubMesh == mesh) { users.Add(ents[i]); break; }
                }
            }
            finally
            {
                ents.Dispose();
                q.Dispose();
            }
            return LooksStamp(users, updated: false);
        }

        /// <summary>Stamps BatchesUpdated (or Updated) on every placed object of those prefabs.</summary>
        private int LooksStamp(HashSet<Entity> prefabs, bool updated)
        {
            if (prefabs.Count == 0)
                return 0;
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Object>());
            NativeArray<Entity> ents = q.ToEntityArray(Allocator.Temp);
            var hit = new List<Entity>();
            try
            {
                for (int i = 0; i < ents.Length; i++)
                    if (prefabs.Contains(EntityManager.GetComponentData<PrefabRef>(ents[i]).m_Prefab))
                        hit.Add(ents[i]);
            }
            finally
            {
                ents.Dispose();
                q.Dispose();
            }
            foreach (Entity e in hit)
            {
                if (updated)
                {
                    if (!EntityManager.HasComponent<Updated>(e))
                        EntityManager.AddComponent<Updated>(e);
                }
                else if (!EntityManager.HasComponent<BatchesUpdated>(e))
                {
                    EntityManager.AddComponent<BatchesUpdated>(e);
                }
            }
            return hit.Count;
        }

        private JObject LooksReset()
        {
            // r20 (test slot 13): a world without the spray prefab (the PLAYER world: SkiSnowGunSpray lives in ImportedData only) or without
            // the gun prefabs has no spray rows to put back; reset skips that part instead of throwing "no prefab named".
            int sprayRows = 0, gunsStamped = 0;
            string spraySkipped = LooksPrefabMissing();
            if (spraySkipped == null)
                sprayRows = LooksSprayRemoveRows(out gunsStamped);
            m_LooksPending = null;
            m_LooksSprayGraph = "none";
            JObject swaps = VfxRestoreSwaps();
            var subPrefabs = new HashSet<Entity>();
            foreach ((Entity, int) k in m_LooksSubSaved.Keys)
                subPrefabs.Add(k.Item1);
            int lights = LooksLightsReset(Entity.Null);
            int lightStamped = LooksStamp(subPrefabs, updated: true);
            var meshPrefabs = new HashSet<Entity>();
            foreach ((Entity, int) k in m_LooksMeshSaved.Keys)
                meshPrefabs.Add(k.Item1);
            int meshes = LooksMeshReset(Entity.Null);
            int meshStamped = LooksStamp(meshPrefabs, updated: false);
            var colorMeshes = new HashSet<Entity>();
            foreach (KeyValuePair<(Entity, int), ColorVariation> kv in m_LooksColorSaved)
            {
                (Entity me, int i) = kv.Key;
                colorMeshes.Add(me);
                if (EntityManager.Exists(me) && EntityManager.HasBuffer<ColorVariation>(me))
                {
                    DynamicBuffer<ColorVariation> cv = EntityManager.GetBuffer<ColorVariation>(me);
                    if (i < cv.Length)
                        cv[i] = kv.Value;
                }
            }
            int colors = m_LooksColorSaved.Count;
            m_LooksColorSaved.Clear();
            int colorStamped = 0;
            foreach (Entity me in colorMeshes)
                colorStamped += LooksStampMeshUsers(me);
            return new JObject
            {
                ["sprayRows"] = sprayRows, ["gunsStamped"] = gunsStamped, ["spraySkipped"] = spraySkipped, ["vfx"] = swaps,
                ["lightRows"] = lights, ["lightStamped"] = lightStamped, ["meshRows"] = meshes, ["meshStamped"] = meshStamped,
                ["colorRows"] = colors, ["colorStamped"] = colorStamped,
            };
        }

        /// <summary>The first spray prefab (SkiSnowGunSpray, then the guns) this world lacks, as a note; null when all exist.</summary>
        private string LooksPrefabMissing()
        {
            var names = new List<string> { LooksSprayEffect };
            names.AddRange(LooksGunNames);
            foreach (string n in names)
            {
                try
                {
                    FindPrefabEntity(n);
                }
                catch (ArgumentException)
                {
                    return "no prefab named '" + n + "' in this world: no spray rows to reset";
                }
            }
            return null;
        }
    }
}
