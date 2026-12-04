// TrailConvertSystem, the backup save before the conversion (critique finding 5). The AutoSaveSystem recipe (Game/AutoSaveSystem.cs
// AutoSave, 1.7.0f1): a preview render target, the camera shot, MenuUISystem.GetSaveInfo, GameManager.Save into AssetDatabase.user, queued
// on the "SaveLoadGame" task queue so it never runs beside another save or a load. Two differences: GetSaveInfo(autoSave: false), so the
// auto-save pruning (PruneAutoSaves deletes old auto-saves beyond the player's count) never removes the backup, and a fixed name that says
// what it is: "<city> before trails <date>". The save holds the city as it is before Convert.
// The task's result arrives on another thread: it writes one int (generation * 4 + result), so an answer from an earlier attempt or from
// before a load can never be taken for the current one. OnUpdate (main thread) reads it in PollBackup. The timeout counts only while the
// "SaveLoadGame" queue holds nothing (AutoSaveSystem.cs:35's read): a save that waits behind another save or a load never times out.
// Whether that count includes the task that runs now is unverified (Colossal.Core is not in the decompile); the timeout stands either way.
// The name: the city name with every character a file name cannot hold replaced (TrailConvertRules.BackupNameOf).
// Unverified in game until the G-M sheet's backup step: a failure leaves the old runs untouched and the card names it.

using System;
using System.Threading.Tasks;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Assets;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Menu;
using UnityEngine;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailConvertSystem
    {
        private const float BackupTimeoutS = 120f;

        private volatile int m_BackupAnswer;   // generation * 4 + (1 saved, 2 failed); written once by the task
        private int m_BackupGen;
        private float m_BackupStarted;

        private void ResetBackup()
        {
            m_BackupGen = (m_BackupGen + 1) & 0x0FFFFFFF;   // an answer still in flight from before is now foreign
            m_BackupStarted = 0f;
        }

        private void StartBackup()
        {
            string city = "City";
            try
            {
                string n = World.GetExistingSystemManaged<Game.City.CityConfigurationSystem>()?.cityName;
                if (!string.IsNullOrWhiteSpace(n))
                    city = n.Trim();
            }
            catch (Exception)
            {
                // the name is cosmetic: the default stands
            }
            BackupName = TrailConvertRules.BackupNameOf(city, DateTime.Now.ToString("yyyy-MM-dd HH-mm"));
            m_BackupGen = (m_BackupGen + 1) & 0x0FFFFFFF;
            int gen = m_BackupGen;
            m_BackupStarted = UnityEngine.Time.realtimeSinceStartup;
            m_Phase = Phase.Saving;
            Revision++;
            string name = BackupName;
            Mod.Log.Info($"{Tag} [backup] writing \"{name}\" before the conversion");
            TaskManager.instance.EnqueueTask("SaveLoadGame", () => SaveBackup(name, gen), 1);
        }

        private async Task SaveBackup(string name, int gen)
        {
            RenderTexture preview = null;
            bool ok = false;
            try
            {
                preview = ScreenCaptureHelper.CreateRenderTarget("PreviewSaveGame-SkiBackup", 680, 383);
                ScreenCaptureHelper.CaptureScreenshot(Camera.main, preview, new MenuHelpers.SaveGamePreviewSettings());
                MenuUISystem menu = World.GetExistingSystemManaged<MenuUISystem>();
                SaveInfo info = menu.GetSaveInfo(autoSave: false);
                ok = await GameManager.instance.Save(name, info, AssetDatabase.user, preview);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"{Tag} [backup] the save threw: {e.GetType().Name}: {e.Message}");
                ok = false;
            }
            finally
            {
                if (preview != null)
                    CoreUtils.Destroy(preview);
            }
            m_BackupAnswer = gen * 4 + (ok ? 1 : 2);
        }

        private void PollBackup()
        {
            int a = m_BackupAnswer;
            int r = a >> 2 == m_BackupGen ? a & 3 : 0;
            if (r == 0)
            {
                if (TaskManager.instance.taskQueue.GetPendingCount("SaveLoadGame") > 0)
                {
                    m_BackupStarted = UnityEngine.Time.realtimeSinceStartup;   // still queued or saving: the clock starts when the queue is empty
                    return;
                }
                if (UnityEngine.Time.realtimeSinceStartup - m_BackupStarted < BackupTimeoutS)
                    return;
            }
            if (r == 1)
            {
                Mod.Log.Info($"{Tag} [backup] saved \"{BackupName}\"");
                BackupFailed = false;
                Apply("after the backup save");
                return;
            }
            Mod.Log.Warn($"{Tag} [backup] FAILED ({(r == 0 ? "no answer in " + BackupTimeoutS + " s" : "the game refused the save")}): nothing " +
                         "converted. Convert again runs without a backup.");
            BackupFailed = true;
            BackupName = "";
            m_BackupGen = (m_BackupGen + 1) & 0x0FFFFFFF;   // a late answer of this attempt is ignored
            m_Phase = Phase.Offer;
            Revision++;
        }
    }
}
