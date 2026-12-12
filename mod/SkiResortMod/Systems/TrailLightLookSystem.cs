// Softens the run masts' light pools (TrailLightRules): at every load it writes the soft look onto OUR effect prefab
// SkiPisteFloodSource (its managed LightEffect: m_InnerSpotPercentage, m_LightDimmer, m_Range). Nothing vanilla uses that prefab, and
// vanilla's LightCullingSystem rebuilds every light's render data from these managed fields each frame (1.7.0f1
// Game.Effects/LightCullingSystem.cs:417-495, GetRenderDataFromLigthEffet), so the next frame draws the soft pool; no game file and no
// prefab JSON changes, nothing is saved. When the lights are on is not this file's business (SkiDarkSignalSystem, SkiNightLightSystem).
// Logs: one INFO line per load with the values written (or one WARN when the prefab is not loaded), a one-shot "!!!" catch.

using System;
using System.Globalization;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Game.Prefabs.Effects;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailLightLookSystem : GameSystemBase
    {
        private const string EffectName = "SkiPisteFloodSource";

        private PrefabSystem m_PrefabSystem;
        private bool m_Failed;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            Enabled = false;   // the work is the load hook
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (m_Failed)
                return;
            try
            {
                // PrefabID name-only: version-0 (our light effects; tools/check-prefab-id.js keeps them version-0)
                if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(EffectPrefab), EffectName), out PrefabBase prefab) ||
                    !(prefab is EffectPrefab effect) || !effect.TryGet(out LightEffect light) || light == null)
                {
                    Mod.Log.Warn($"TrailLights: the light effect {EffectName} is not loaded; the run masts keep their authored light");
                    return;
                }
                float inner = light.m_InnerSpotPercentage, dimmer = light.m_LightDimmer, range = light.m_Range;
                light.m_InnerSpotPercentage = TrailLightRules.SoftInnerPct;
                light.m_LightDimmer = TrailLightRules.SoftDimmer;
                light.m_Range = TrailLightRules.SoftRangeM;
                Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "TrailLights: {0} soft pool: inner cone {1:0}% (was {2:0}%), dimmer {3:0.00} (was {4:0.00}), range {5:0} m (was {6:0} m), " +
                    "cone {7:0} deg, {8:0} lux at {9:0} m", EffectName, light.m_InnerSpotPercentage, inner, light.m_LightDimmer, dimmer,
                    light.m_Range, range, light.m_SpotAngle, light.m_Intensity, light.m_LuxAtDistance));
            }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error($"!!! {nameof(TrailLightLookSystem)} EXCEPTION: the run masts keep their authored light (everything else keeps " +
                              $"working). Please report this stack:\n{e}");
            }
        }

        protected override void OnUpdate()
        {
        }
    }
}
