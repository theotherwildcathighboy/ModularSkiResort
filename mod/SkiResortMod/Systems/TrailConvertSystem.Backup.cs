// TrailConvertSystem, the backup save before the conversion (critique finding 5). The AutoSaveSystem recipe (Game/AutoSaveSystem.cs
// AutoSave, 1.7.0f1): a preview render target, the camera shot, MenuUISystem.GetSaveInfo, GameManager.Save into AssetDatabase.user, queued
// on the "SaveLoadGame" task queue so it never runs beside another save or a load. Two differences: GetSaveInfo(autoSave: false), so the
// auto-save pruning (PruneAutoSaves deletes old auto-saves beyond the player's count) never removes the backup, and a fixed name that says
// what it is: "<city> before trails <date>". The save holds the city as it is before Convert.
// The task's result arrives on another thread: it only writes two fields. OnUpdate (main thread) reads them in PollBackup.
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

        private volatile int m_BackupResult;   // 0 running, 1 saved, 2 failed
        private float m_BackupStarted;

        private void ResetBackup()
        {
            m_BackupResult = 0;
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
            BackupName = $"{city} before trails {DateTime.Now:yyyy-MM-dd HH-mm}";
            m_BackupResult = 0;
            m_BackupStarted = UnityEngine.Time.realtimeSinceStartup;
            m_Phase = Phase.Saving;
            Revision++;
            string name = BackupName;
            Mod.Log.Info($"{Tag} [backup] writing \"{name}\" before the conversion");
            TaskManager.instance.EnqueueTask("SaveLoadGame", () => SaveBackup(name), 1);
        }

        private async Task SaveBackup(string name)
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
            m_BackupResult = ok ? 1 : 2;
        }

        private void PollBackup()
        {
            int r = m_BackupResult;
            if (r == 0 && UnityEngine.Time.realtimeSinceStartup - m_BackupStarted < BackupTimeoutS)
                return;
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
            m_Phase = Phase.Offer;
            Revision++;
        }
    }
}
