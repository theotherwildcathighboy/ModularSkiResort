// Op "runSnow": the hub's run rows next to the game's own snow inside each run's outline (the reads of TestBridgeSystem.Snow.cs). By
// reflection, read only. The form with `cm` writes and lives in TestBridgeSystem.RunSnowSet.cs.

using System;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>Op "runSnow": {step (m, default 8), limit (default 200), optional entity (an index)}. The hub's run rows next to the
        /// game's snow inside each run's outline. Per run: entity, name, kind, the hub's openState (0 closed, 1 patchy, 2 open, -1 none),
        /// snowPct, estimated, depthCm (-1 = not measured), gunWhy, and `game` = the snow over a step-m grid inside the outline (count,
        /// meanM, maxM, shareOpenBar, shareKeepBar). The stats rows refresh only while the hub panel is open: open it first.</summary>
        private JObject RunSnowCommand(JObject args)
        {
            if (args["cm"] != null)
                return RunSnowSetCommand(args);   // the write form
            float step = args["step"] != null ? (float)args["step"] : 8f;
            int limit = args["limit"] != null ? (int)args["limit"] : 200;
            int only = args["entity"] != null ? (int)args["entity"] : -1;
            if (!(step >= 1f))
                throw new ArgumentException("step must be at least 1 m");

            Type statsType = FindTypeByName("SkiResortMod.Systems.SkiResortStatsSystem");
            object stats = statsType != null ? World.GetExistingSystemManaged(statsType) : null;
            if (stats == null)
                throw new InvalidOperationException("SkiResortStatsSystem not found (is Modular Ski Resort loaded?)");
            int runCount = (int)statsType.GetProperty("RunCount").GetValue(stats);
            int liveCount = (int)statsType.GetProperty("RunLiveCount").GetValue(stats);
            System.Reflection.MethodInfo getRun = statsType.GetMethod("GetRun");
            System.Reflection.MethodInfo getLive = statsType.GetMethod("GetRunLive");

            var data = ReadSnow(out float2 offset, out float2 area);
            try
            {
                var rows = new JArray();
                int n = Math.Min(runCount, liveCount);
                for (int i = 0; i < n && rows.Count < limit; i++)
                {
                    object run = getRun.Invoke(stats, new object[] { i });
                    object live = getLive.Invoke(stats, new object[] { i });
                    Entity e = (Entity)Field(run, "Entity");
                    if (only >= 0 && e.Index != only)
                        continue;
                    var row = new JObject
                    {
                        ["entity"] = e.Index,
                        ["name"] = (string)Field(run, "Name"),
                        ["kind"] = (int)Field(run, "Kind"),
                        ["bound"] = (bool)Field(run, "Bound"),
                        ["openState"] = (int)Field(live, "OpenState"),
                        ["snowPct"] = (int)Field(live, "SnowPct"),
                        ["estimated"] = (bool)Field(live, "SnowEstimated"),
                        ["depthCm"] = (int)Field(live, "SnowDepthCm"),
                        ["gunWhy"] = (int)Field(live, "GunWhy"),
                        ["openFactor"] = (float)Field(live, "OpenFactor"),
                        // RunSnowGap, -1 on a build without the field
                        ["snowGap"] = live.GetType().GetField("SnowGap") is System.Reflection.FieldInfo gap ? (int)gap.GetValue(live) : -1,
                    };
                    if (EntityManager.Exists(e) && EntityManager.HasBuffer<Game.Areas.Node>(e))
                    {
                        DynamicBuffer<Game.Areas.Node> nodes = EntityManager.GetBuffer<Game.Areas.Node>(e, true);
                        var ring = new float2[nodes.Length];
                        float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
                        for (int k = 0; k < nodes.Length; k++)
                        {
                            ring[k] = nodes[k].m_Position.xz;
                            lo = math.min(lo, ring[k]);
                            hi = math.max(hi, ring[k]);
                        }
                        SnowAgg agg = default;
                        int cells = 0;
                        for (float z = lo.y + step * 0.5f; z <= hi.y && cells < kMaxSnowPoints; z += step)
                        {
                            for (float x = lo.x + step * 0.5f; x <= hi.x && cells < kMaxSnowPoints; x += step)
                            {
                                var p = new float2(x, z);
                                if (!InRing(ring, p))
                                    continue;
                                cells++;
                                agg.Add(SnowAt(data, offset, area, p));
                            }
                        }
                        JObject game = agg.ToJson();
                        game["center"] = new JArray(Math.Round((lo.x + hi.x) * 0.5f, 1), Math.Round((lo.y + hi.y) * 0.5f, 1));
                        row["game"] = game;
                    }
                    rows.Add(row);
                }
                return new JObject { ["runs"] = rows, ["runRows"] = runCount, ["liveRows"] = liveCount };
            }
            finally
            {
                data.Dispose();
            }
        }
    }
}
