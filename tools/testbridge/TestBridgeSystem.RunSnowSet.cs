// tools/testbridge/TestBridgeSystem.RunSnowSet.cs - the write form of the `runSnow` op (r10/map-fill). Dev bridge code, never player code.
// Not safe to save after: a test that uses it never saves the city again (load the save fresh instead).
//
// `runSnow` {cm: 0}: sets the snow the hub's run rows read to `cm` for every run, so a summer soak can reach the off-season state and the
// summer card without waiting for the rows to melt. What the rows read (code, SkiSnowInjectionSystem.RefreshRunSnow, SkiResortStatsSystem.RunLiveStats):
//   - a natural or injected run: its entry in SkiSnowInjectionSystem.m_RunSnow (Source, State, Share, OpenShare, Multiplier, MeanDepthM,
//     SnapshotFrame). The entry is rebuilt from the game's snow-depth texture by the measure-only readback (every 1,024 sim frames), or carried
//     over unchanged for up to 4,096 frames after the last snapshot. This op overwrites the entry and stamps SnapshotFrame with the current frame.
//   - a cat track: the entry above AND its made-snow pack, SkiSnowInjectionSystem.m_TrackMade (eight cells). This op sets every cell to `cm`.
// The game's own snow texture is not touched (use `summer` with removeSnow for that). With cm >= 91 the entry is Open with share 1 (the open
// bar is 0.91 m), below it Closed with share 0: this is a summer helper, not a model of partial snow.
// Replies per run: the entry before and after. Read-only form (no `cm`): see TestBridgeSystem.Snow.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const BindingFlags RunSnowSetFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private JObject RunSnowSetCommand(JObject args)
        {
            float cm = (float)args["cm"];
            if (!(cm >= 0f))
                throw new ArgumentException("cm must be 0 or more");
            float depthM = cm / 100f;
            bool open = cm >= 91f;

            Type injType = FindTypeByName("SkiResortMod.Systems.SkiSnowInjectionSystem")
                ?? throw new InvalidOperationException("SkiSnowInjectionSystem not found (is Modular Ski Resort loaded?)");
            object inj = World.GetExistingSystemManaged(injType)
                ?? throw new InvalidOperationException("SkiSnowInjectionSystem is not registered");
            var runDict = injType.GetField("m_RunSnow", RunSnowSetFlags)?.GetValue(inj) as IDictionary
                ?? throw new InvalidOperationException("m_RunSnow not found (the mod's field changed: update this op)");
            var trackDict = injType.GetField("m_TrackMade", RunSnowSetFlags)?.GetValue(inj) as IDictionary
                ?? throw new InvalidOperationException("m_TrackMade not found (the mod's field changed: update this op)");

            uint frame = m_Simulation.frameIndex;
            var runs = new JArray();
            foreach (object key in KeysOf(runDict))
            {
                object v = runDict[key];   // a boxed RunSnow: the field writes below change the box, the indexer stores it back
                Type t = v.GetType();
                var row = new JObject { ["entity"] = EntityId((Entity)key) };
                row["before"] = new JObject
                {
                    ["source"] = t.GetField("Source").GetValue(v).ToString(), ["state"] = t.GetField("State").GetValue(v).ToString(),
                    ["share"] = (float)t.GetField("Share").GetValue(v), ["meanDepthM"] = (float)t.GetField("MeanDepthM").GetValue(v),
                };
                SetEnum(t, v, "Source", "Measured");
                SetEnum(t, v, "State", open ? "Open" : "Closed");
                SetEnum(t, v, "Gap", "None");
                t.GetField("Share").SetValue(v, open ? 1f : 0f);
                t.GetField("OpenShare").SetValue(v, open ? 1f : 0f);
                t.GetField("Multiplier").SetValue(v, open ? 1f : 0f);
                t.GetField("MeanDepthM").SetValue(v, depthM);
                t.GetField("SnowShare").SetValue(v, open ? 1f : 0f);
                t.GetField("SnowMeanDepthM").SetValue(v, depthM);
                t.GetField("ExcludedShare").SetValue(v, 0f);
                t.GetField("SnapshotFrame").SetValue(v, frame);
                runDict[key] = v;
                row["after"] = new JObject
                {
                    ["source"] = "Measured", ["state"] = open ? "Open" : "Closed", ["share"] = open ? 1f : 0f, ["meanDepthM"] = depthM,
                };
                runs.Add(row);
            }
            int tracks = 0;
            foreach (object key in KeysOf(trackDict))
            {
                object v = trackDict[key];
                Type t = v.GetType();
                for (int i = 0; i < 8; i++)
                    t.GetField("C" + i).SetValue(v, depthM);
                trackDict[key] = v;
                tracks++;
            }
            Mod.Log.Info($"runSnow set: {runs.Count} run entr(ies) and {tracks} cat track pack(s) set to {cm} cm at sim frame {frame}. Never save after this op.");
            return new JObject
            {
                ["cm"] = cm, ["frame"] = frame, ["runEntries"] = runs.Count, ["trackPacks"] = tracks, ["runs"] = runs,
                ["note"] = "the hub's rows follow at the next stats rebuild (the hub panel must be open). The game's snow texture is unchanged: next measure-only readback (<= 1,024 sim frames) writes the texture's own values back unless it was reset (summer removeSnow).",
            };
        }

        private static List<object> KeysOf(IDictionary d)
        {
            var keys = new List<object>(d.Count);
            foreach (object k in d.Keys)
                keys.Add(k);
            return keys;
        }

        private static void SetEnum(Type owner, object boxed, string field, string name)
        {
            FieldInfo f = owner.GetField(field);
            f.SetValue(boxed, Enum.Parse(f.FieldType, name));
        }
    }
}
