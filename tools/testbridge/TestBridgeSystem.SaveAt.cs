// Save the city at the instant a condition holds, so a reload can prove what a save mid-event keeps (T317 step 5: gliders in transit).
// Dev bridge code, never player code. The menu route (`__dsave`) takes seconds of UI clicks and the sim runs on meanwhile; this op polls
// from OnUpdate and calls the game's own save (GameManager.Save, the call MenuUISystem.SaveGame / QuickSave make, MenuUISystem.cs:902-922
// and :960-980) in the frame the condition is met, with the sim paused first.
//
// Op {op:"saveat", action:...}:
//   start   {name (required, must start with "bridge": the bridge's own saves only, an existing bridge save of that name is replaced),
//           transferring (N, default 2: wait until the count of SaveAtCountExtra reaches N, from the mod's part; 0 = save at once),
//           every (render frames between polls, default 3), timeoutSeconds (real time, default 300), pause (default true: the sim stops
//           in the trigger frame, so the saved state is the one that met the condition), resume (default true: the speed comes back
//           after the save)}. Replies at once with `waiting`; the result comes from `status`.
//   status  phase (idle | waiting | saving | done | failed | timeout | canceled), name, polls, best (the highest transferring count
//           seen), transferringAtTrigger, simFrameAtTrigger, saveOk, exists (the save is in the Local target), seconds, error.
//   cancel  stops a wait. A save in flight finishes.
// The save goes to the Local target, not the player's (SaveTarget op's reason: Steam Cloud saves could not be read back). It does not touch
// UserState.lastCloudTarget. Load it afterward with `load-save.ps1 -Name <name>`; the helpers are injected again there.
// UNVERIFIED in game until a slot runs it: that GameManager.Save works outside the pause menu (the preview target is made here, not by
// the panel) and that the file lists in the Load Game panel without a restart.

using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Game.Assets;
using Game.SceneFlow;
using Game.UI.Menu;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private static readonly Regex s_SaveAtName = new Regex("^bridge[A-Za-z0-9_-]{0,60}$", RegexOptions.Compiled);

        private string m_SaveAtPhase = "idle", m_SaveAtName, m_SaveAtError;
        private int m_SaveAtNeed, m_SaveAtEvery = 3, m_SaveAtPolls, m_SaveAtBest, m_SaveAtAtTrigger, m_SaveAtTick;
        private uint m_SaveAtFrame;
        private bool m_SaveAtPause = true, m_SaveAtResume = true, m_SaveAtOk, m_SaveAtExists;
        private float m_SaveAtSpeed;
        private double m_SaveAtTimeout;
        private readonly Stopwatch m_SaveAtWatch = new Stopwatch();
        private Task<bool> m_SaveAtTask;
        private RenderTexture m_SaveAtPreview;

        private JObject SaveAtCommand(JObject args)
        {
            string action = (string)args["action"] ?? "status";
            switch (action)
            {
                case "start":
                    {
                        if (m_SaveAtPhase == "waiting" || m_SaveAtPhase == "saving")
                            throw new InvalidOperationException($"saveat: a run is {m_SaveAtPhase} (cancel it, or wait for status)");
                        string name = (string)args["name"] ?? throw new ArgumentException("saveat start: name (bridge...)");
                        if (!s_SaveAtName.IsMatch(name))
                            throw new ArgumentException($"saveat start: name '{name}' must match bridge[A-Za-z0-9_-]* (the bridge's own saves only)");
                        if (GameManager.instance.gameMode != Game.GameMode.Game || m_City.City == Unity.Entities.Entity.Null)
                            throw new InvalidOperationException($"saveat: needs a loaded city (mode {GameManager.instance.gameMode})");
                        m_SaveAtName = name;
                        m_SaveAtNeed = (int?)args["transferring"] ?? 2;
                        m_SaveAtEvery = Math.Max(1, (int?)args["every"] ?? 3);
                        m_SaveAtTimeout = (double?)args["timeoutSeconds"] ?? 300.0;
                        m_SaveAtPause = (bool?)args["pause"] ?? true;
                        m_SaveAtResume = (bool?)args["resume"] ?? true;
                        m_SaveAtPolls = m_SaveAtBest = m_SaveAtAtTrigger = m_SaveAtTick = 0;
                        m_SaveAtFrame = 0;
                        m_SaveAtOk = m_SaveAtExists = false;
                        m_SaveAtError = null;
                        m_SaveAtWatch.Restart();
                        if (m_SaveAtNeed > 0)
                            SaveAtCount();   // throws now, not in the first poll, when nothing here can count
                        m_SaveAtPhase = "waiting";
                        Mod.Log.Info($"SaveAt: waiting for transferring >= {m_SaveAtNeed}, then saving '{name}' (every {m_SaveAtEvery} frames, timeout {m_SaveAtTimeout:0} s, pause {m_SaveAtPause})");
                        return SaveAtState();
                    }
                case "cancel":
                    if (m_SaveAtPhase == "waiting")
                        m_SaveAtPhase = "canceled";
                    return SaveAtState();
                case "status":
                    return SaveAtState();
                default:
                    throw new ArgumentException($"saveat: unknown action '{action}' (start, status, cancel)");
            }
        }

        private JObject SaveAtState()
        {
            var r = new JObject
            {
                ["phase"] = m_SaveAtPhase,
                ["name"] = m_SaveAtName,
                ["want"] = m_SaveAtNeed,
                ["polls"] = m_SaveAtPolls,
                ["best"] = m_SaveAtBest,
                ["transferringAtTrigger"] = m_SaveAtAtTrigger,
                ["simFrameAtTrigger"] = m_SaveAtFrame,
                ["saveOk"] = m_SaveAtOk,
                ["exists"] = m_SaveAtExists,
                ["seconds"] = Math.Round(m_SaveAtWatch.Elapsed.TotalSeconds, 1),
                ["simSpeed"] = m_Simulation.selectedSpeed,
            };
            if (m_SaveAtError != null)
                r["error"] = m_SaveAtError;
            return r;
        }

        /// <summary>Called every frame from OnUpdate.</summary>
        private void TickSaveAt()
        {
            if (m_SaveAtPhase == "waiting")
            {
                if (m_SaveAtWatch.Elapsed.TotalSeconds > m_SaveAtTimeout)
                {
                    m_SaveAtPhase = "timeout";
                    Mod.Log.Warn($"SaveAt: timeout after {m_SaveAtTimeout:0} s, best transferring {m_SaveAtBest}, '{m_SaveAtName}' not saved");
                    return;
                }
                if (m_SaveAtNeed > 0 && ++m_SaveAtTick < m_SaveAtEvery)
                    return;
                m_SaveAtTick = 0;
                int count = 0;
                if (m_SaveAtNeed > 0)
                {
                    try
                    {
                        count = SaveAtCount();
                    }
                    catch (Exception e)
                    {
                        SaveAtFail(e);
                        return;
                    }
                    m_SaveAtPolls++;
                    m_SaveAtBest = Math.Max(m_SaveAtBest, count);
                    if (count < m_SaveAtNeed)
                        return;
                }
                BeginSave(count);
            }
            else if (m_SaveAtPhase == "saving" && m_SaveAtTask != null && m_SaveAtTask.IsCompleted)
            {
                try
                {
                    m_SaveAtOk = m_SaveAtTask.Status == TaskStatus.RanToCompletion && m_SaveAtTask.Result;
                    if (m_SaveAtTask.IsFaulted)
                        m_SaveAtError = m_SaveAtTask.Exception?.GetBaseException().Message;
                    var db = MenuHelpers.GetSanitizedCloudTarget("Local").db;
                    m_SaveAtExists = db.Exists<PackageAsset>(SaveHelpers.GetAssetDataPath<SaveGameMetadata>(db, m_SaveAtName), out _);
                }
                catch (Exception e)
                {
                    m_SaveAtError = e.Message;
                }
                if (m_SaveAtPreview != null)
                {
                    UnityEngine.Object.Destroy(m_SaveAtPreview);
                    m_SaveAtPreview = null;
                }
                if (m_SaveAtPause && m_SaveAtResume && m_SaveAtSpeed > 0f)
                    m_Simulation.selectedSpeed = m_SaveAtSpeed;
                m_SaveAtTask = null;
                m_SaveAtPhase = m_SaveAtOk && m_SaveAtExists ? "done" : "failed";
                Mod.Log.Info($"SaveAt: '{m_SaveAtName}' {m_SaveAtPhase} (saveOk {m_SaveAtOk}, exists {m_SaveAtExists}, transferring {m_SaveAtAtTrigger} at sim frame {m_SaveAtFrame}){(m_SaveAtError != null ? ", error " + m_SaveAtError : "")}");
            }
        }

        private int SaveAtCount()
        {
            int? count = null;
            SaveAtCountExtra(ref count);
            return count ?? throw new InvalidOperationException("saveat: this build has nothing to count: give transferring=0 to save at once");
        }

        private void BeginSave(int count)
        {
            try
            {
                m_SaveAtAtTrigger = count;
                m_SaveAtFrame = m_Simulation.frameIndex;
                m_SaveAtSpeed = m_Simulation.selectedSpeed;
                if (m_SaveAtPause)
                    m_Simulation.selectedSpeed = 0f;   // the sim stops in this frame: the save holds the state that met the condition
                var menu = World.GetExistingSystemManaged<MenuUISystem>() ?? throw new InvalidOperationException("MenuUISystem is not loaded");
                var db = MenuHelpers.GetSanitizedCloudTarget("Local").db;
                SaveInfo info = menu.GetSaveInfo(autoSave: false);
                m_SaveAtPreview = Game.UI.ScreenCaptureHelper.CreateRenderTarget("SaveGamePanel", 680, 383);
                try
                {
                    Game.UI.ScreenCaptureHelper.CaptureScreenshot(Camera.main, m_SaveAtPreview, new MenuHelpers.SaveGamePreviewSettings());
                }
                catch (Exception e)
                {
                    Mod.Log.Warn($"SaveAt: preview capture failed ({e.Message}); the save keeps a blank preview");
                }
                m_SaveAtPhase = "saving";
                Mod.Log.Info($"SaveAt: condition met (transferring {count}) at sim frame {m_SaveAtFrame}, saving '{m_SaveAtName}' to Local");
                m_SaveAtTask = GameManager.instance.Save(m_SaveAtName, info, db, m_SaveAtPreview);
            }
            catch (Exception e)
            {
                SaveAtFail(e);
            }
        }

        private void SaveAtFail(Exception e)
        {
            m_SaveAtError = e.Message;
            m_SaveAtPhase = "failed";
            if (m_SaveAtPause && m_SaveAtResume && m_SaveAtSpeed > 0f)
                m_Simulation.selectedSpeed = m_SaveAtSpeed;
            Mod.Log.Warn($"SaveAt: failed: {e}");
        }
    }
}
