// tools/testbridge/TestBridgeSystem.WorldPick.cs - the world pick. Dev bridge code, never player code.
// Op {op:"worldpick"}, read only: the production SkiWorldPickSystem does the pick; this op reads it and aims the bridge's own `seq`
// `move` + `click` steps (real OS input: the game window needs focus, tools/testbridge/focus-game.ps1). Reflection only: the bridge does
// not reference the mod.
//
//   state: SkiWorldPickSystem's counters (StateText), ToolSystem.selected, SelectedInfoUISystem.selectedEntity (the panel), the hub's
//          open flag, its world picks applied, worldPick seq, the shown area, the hovered run and the last hub trigger text.
//   aimCim: of the visible riders (SkiRiderSystem.VisibleBodies, composed poses) on screen and outside the edge-scroll band, the one nearest
//          the screen center (optional `body` "i:v": that one, `on` "slope": only the skiers on the slopes): feet + 1 m as wx / wy / wz
//          and client pixels. In a paused sim (op sim speed 0) a skier holds still between the aim and the click.
//   aimTrail: a terrain point inside a catalog outline where WorldPickRules.PickOutline (all outlines, smallest first) answers that run,
//          on screen and outside the edge band; optional `run` "i:v" aims at that one, else the first row that has such a point.
using System;
using System.Collections.Generic;
using System.Reflection;
using Game.UI.InGame;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const float WorldPickTorsoM = 1.0f;

        private JObject WorldPickCommand(JObject args)
        {
            switch ((string)args["action"] ?? "state")
            {
                case "state": return WorldPickState();
                case "aimCim": return WorldPickAimCim(args);
                case "aimTrail": return WorldPickAimTrail(args);
                default: throw new ArgumentException("worldpick: action state | aimCim | aimTrail");
            }
        }

        private Type WorldPickModType(string name)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType("SkiResortMod.Systems." + name);
                if (t != null)
                    return t;
            }
            throw new InvalidOperationException($"{name} is not in this build (no world pick)");
        }

        private object WorldPickModSystem(string name) =>
            World.GetExistingSystemManaged(WorldPickModType(name)) ?? throw new InvalidOperationException($"{name} is not registered");

        private static object WorldPickGet(object o, string member)
        {
            Type t = o.GetType();
            PropertyInfo p = t.GetProperty(member, kAny);
            if (p != null)
                return p.GetValue(o);
            FieldInfo f = t.GetField(member, kAny) ?? throw new InvalidOperationException($"{t.Name} has no {member}");
            return f.GetValue(o);
        }

        private static string WorldPickEnt(Entity e) => e == Entity.Null ? "-" : $"{e.Index}:{e.Version}";

        private JObject WorldPickState()
        {
            object pick = WorldPickModSystem("SkiWorldPickSystem");
            object hub = WorldPickModSystem("SkiResortHubUISystem");
            var info = World.GetExistingSystemManaged<SelectedInfoUISystem>();
            object seqBinding = WorldPickGet(hub, "m_WorldPickSeq");
            return new JObject
            {
                ["pick"] = (string)pick.GetType().GetMethod("StateText", kAny).Invoke(pick, null),
                ["clicks"] = (int)WorldPickGet(pick, "Clicks"),
                ["vanilla"] = (int)WorldPickGet(pick, "VanillaWins"),
                ["cim"] = (int)WorldPickGet(pick, "CimPicks"),
                ["trail"] = (int)WorldPickGet(pick, "TrailPicks"),
                ["panelCloses"] = (int)WorldPickGet(pick, "PanelCloses"),
                ["misses"] = (int)WorldPickGet(pick, "Misses"),
                ["hoverTests"] = (int)WorldPickGet(pick, "HoverTests"),
                ["maxClickMs"] = Math.Round((double)WorldPickGet(pick, "MaxClickMs"), 3),
                ["maxHoverMs"] = Math.Round((double)WorldPickGet(pick, "MaxHoverMs"), 3),
                ["selected"] = WorldPickEnt(m_Tools.selected),
                ["selectedPrefab"] = PrefabNameOf(m_Tools.selected),
                ["panel"] = WorldPickEnt(info != null ? info.selectedEntity : Entity.Null),
                ["activeTool"] = m_Tools.activeTool != null ? m_Tools.activeTool.toolID : "-",
                ["hubOpen"] = (bool)WorldPickGet(hub, "IsOpen"),
                ["hubPicks"] = (int)WorldPickGet(hub, "WorldPicks"),
                ["worldPickSeq"] = (int)seqBinding,
                ["shownArea"] = WorldPickEnt((Entity)WorldPickGet(hub, "ShownSign")),
                ["hovered"] = WorldPickEnt((Entity)WorldPickGet(hub, "HoveredRun")),
                ["worldHover"] = WorldPickEnt((Entity)WorldPickGet(hub, "m_WorldHoverRun")),
                ["lastTrigger"] = (string)WorldPickGet(hub, "LastTriggerText"),
            };
        }

        /// <summary>The client pixel of a world point, or false when behind the camera, off screen or in the edge-scroll band.</summary>
        private bool WorldPickScreen(float3 world, out double x, out double y, out double centerDist)
        {
            Vector3 s = m_Camera.activeCamera.WorldToScreenPoint(world);
            x = Math.Round(s.x);
            y = Math.Round(Screen.height - 1 - s.y);
            centerDist = Math.Sqrt(Math.Pow(s.x - Screen.width / 2.0, 2) + Math.Pow(s.y - Screen.height / 2.0, 2));
            return s.z > 0f && IsSafeTarget(s);
        }

        private JObject WorldPickAimCim(JObject args)
        {
            object riders = WorldPickModSystem("SkiRiderSystem");
            var bodies = new List<Entity>();
            bool slope = (string)args["on"] == "slope";
            object source = slope ? WorldPickModSystem("SkiCarrierSystem") : riders;
            int read = (int)source.GetType().GetMethod(slope ? "VisibleSkiers" : "VisibleBodies", kAny).Invoke(source, new object[] { bodies });
            MethodInfo pose = riders.GetType().GetMethod("ComposedPose", kAny);
            string want = (string)args["body"];
            Entity best = Entity.Null;
            float3 bestAt = default;
            double bestD = double.MaxValue, bx = 0, by = 0;
            int onScreen = 0;
            foreach (Entity b in bodies)
            {
                if (want != null && WorldPickEnt(b) != want)
                    continue;
                var t = (Game.Objects.Transform)pose.Invoke(riders, new object[] { b });
                float3 torso = t.m_Position + math.mul(t.m_Rotation, new float3(0f, 1f, 0f)) * WorldPickTorsoM;
                if (!WorldPickScreen(torso, out double x, out double y, out double d))
                    continue;
                onScreen++;
                if (d < bestD)
                {
                    bestD = d;
                    best = b;
                    bestAt = torso;
                    bx = x;
                    by = y;
                }
            }
            var reply = new JObject { ["riders"] = read, ["visible"] = bodies.Count, ["onScreen"] = onScreen, ["body"] = WorldPickEnt(best) };
            if (best != Entity.Null)
            {
                reply["wx"] = bestAt.x;
                reply["wy"] = bestAt.y;
                reply["wz"] = bestAt.z;
                reply["client"] = new JArray(bx, by);
                reply["prefab"] = PrefabNameOf(best);
            }
            return reply;
        }

        private JObject WorldPickAimTrail(JObject args)
        {
            object catalog = WorldPickModSystem("SkiRunCatalogSystem");
            Type rules = WorldPickModType("WorldPickRules");
            MethodInfo pickOutline = rules.GetMethod("PickOutline", BindingFlags.Public | BindingFlags.Static);
            int n = (int)WorldPickGet(catalog, "RowCount");
            MethodInfo getRow = catalog.GetType().GetMethod("GetRow", kAny);
            var rows = new List<object>(n);
            var rings = new List<float2[]>(n);
            for (int i = 0; i < n; i++)
            {
                object row = getRow.Invoke(catalog, new object[] { i });
                var ring = (float2[])WorldPickGet(row, "OutlineXZ");
                if (ring == null || ring.Length < 3)
                    continue;
                rows.Add(row);
                rings.Add(ring);
            }
            string want = (string)args["run"];
            for (int r = 0; r < rings.Count; r++)
            {
                Entity run = (Entity)WorldPickGet(rows[r], "Entity");
                if (want != null && WorldPickEnt(run) != want)
                    continue;
                float2[] ring = rings[r];
                float2 mean = float2.zero;
                foreach (float2 p in ring)
                    mean += p;
                mean /= ring.Length;
                // candidates: the vertex mean, then points 30 % of the way from each vertex to the mean (inside a convex-ish strip)
                var cands = new List<float2> { mean };
                for (int k = 0; k < ring.Length; k += Math.Max(1, ring.Length / 24))
                    cands.Add(math.lerp(ring[k], mean, 0.3f));
                foreach (float2 c in cands)
                {
                    object[] call = { c, rings, null };
                    int got = (int)pickOutline.Invoke(null, call);
                    if (got != r)
                        continue;
                    float3 at = new float3(c.x, TerrainHeight(c.x, c.y), c.y);
                    if (!WorldPickScreen(at, out double x, out double y, out _))
                        continue;
                    return new JObject
                    {
                        ["run"] = WorldPickEnt(run), ["gate"] = WorldPickEnt((Entity)WorldPickGet(rows[r], "Gate")),
                        ["name"] = (string)WorldPickGet(rows[r], "Name"), ["isTrail"] = (bool)WorldPickGet(rows[r], "IsTrail"),
                        ["kind"] = (int)WorldPickGet(rows[r], "Kind"), ["areaM2"] = Math.Round((float)call[2]),
                        ["wx"] = at.x, ["wy"] = at.y, ["wz"] = at.z, ["client"] = new JArray(x, y), ["outlines"] = rings.Count,
                    };
                }
            }
            return new JObject { ["run"] = "-", ["outlines"] = rings.Count, ["why"] = "no outline point on screen (move the camera over a trail)" };
        }
    }
}
