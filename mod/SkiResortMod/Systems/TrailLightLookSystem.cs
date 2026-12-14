// The look of our run masts' and groomers' lights, written at every load onto OUR prefabs (no game file, no prefab JSON, nothing saved):
//   * SkiPisteFloodSource (the masts' spot effect): its managed LightEffect gets the soft cone and the wash range
//     (TrailLightRules: m_InnerSpotPercentage, m_LightDimmer, m_Range). Vanilla's LightCullingSystem rebuilds every light's render data
//     from these managed fields each frame (1.7.0f1 Game.Effects/LightCullingSystem.cs:417-495, GetRenderDataFromLigthEffet).
//   * The three mast prefabs (SkiPisteFloodlight / Low / Tall; the stations' floods are the Low one): the Effect buffer rows of that
//     spot get the fan (TrailLightRules.SpotRotation of SpotYawDeg: the side lamps turn up and down the trail) and WashIntensity.
//   * The groomer (GroomerRules.PrefabName): its SkiGroomerFloodSource rows get GroomerRules.FrontLightIntensity (the row ahead of the
//     machine's middle, +z) and RearLightIntensity (behind it): a strong work light ahead, a small one behind, not an hourglass.
// The Effect rows are what EffectTransformSystem reads for an effect's local rotation and intensity when it (re)places the effect
// (1.7.0f1 Game.Rendering/EffectTransformSystem.cs:150, :167; the light color is scaled by m_Intensity, LightCullingSystem.cs:106).
// A placed mast re-reads them on its next EffectsUpdated: SkiNightLightSystem stamps every run prop and station flood on its first pass
// after a load. The writes are absolute (the same values at every load), so a second load changes nothing.
// When the lights are on is not this file's business (SkiDarkSignalSystem, SkiNightLightSystem).
// Logs: one INFO line per load with the values written (one WARN per prefab that is not loaded), a one-shot "!!!" catch.

using System;
using System.Globalization;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Game.Prefabs.Effects;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailLightLookSystem : GameSystemBase
    {
        private const string EffectName = "SkiPisteFloodSource";
        private const string GroomerEffectName = "SkiGroomerFloodSource";
        internal static readonly string[] MastNames = { "SkiPisteFloodlight", "SkiPisteFloodlightLow", "SkiPisteFloodlightTall" };

        private PrefabSystem m_PrefabSystem;
        private int m_FailedLoad = -1;   // SkiLog.Loads of the load whose writes threw; -1 = none
        private ErrorLatch m_OffLine;   // one WashOffLine per later load

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            Enabled = false;   // the work is the load hook
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (m_FailedLoad >= 0)
            {
                if (m_OffLine.Take())
                    Mod.Log.Warn(TrailLightRules.WashOffLine(m_FailedLoad));
                return;
            }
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
                TrailLightSpot wash = TrailLightRules.Wash;
                light.m_InnerSpotPercentage = wash.InnerPct;
                light.m_LightDimmer = wash.Dimmer;
                light.m_Range = wash.RangeM;
                int fanned = 0, masts = 0;
                if (m_PrefabSystem.TryGetEntity(prefab, out Entity spot))
                {
                    for (int i = 0; i < MastNames.Length; i++)
                    {
                        int rows = FanMast(MastNames[i], spot);
                        if (rows > 0)
                        {
                            fanned += rows;
                            masts++;
                        }
                    }
                }
                Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "TrailLights: {0} wash: inner cone {1:0}% (was {2:0}%), dimmer {3:0.00} (was {4:0.00}), range {5:0} m (was {6:0} m), " +
                    "cone {7:0} deg, {8:0} lux at {9:0} m; {10} spot row(s) on {11} of {12} mast prefab(s) fanned +-{13:0} deg at intensity {14:0.##}",
                    EffectName, light.m_InnerSpotPercentage, inner, light.m_LightDimmer, dimmer, light.m_Range, range, light.m_SpotAngle,
                    light.m_Intensity, light.m_LuxAtDistance, fanned, masts, MastNames.Length, TrailLightRules.FanYawDeg, TrailLightRules.WashIntensity));
                GroomerLights();
            }
            catch (Exception e)
            {
                m_FailedLoad = SkiLog.Loads;
                m_OffLine.Take();   // this load writes the exception line, not the off line
                Mod.Log.Error($"!!! {nameof(TrailLightLookSystem)} EXCEPTION: the run masts and groomers keep their authored light (everything else " +
                              $"keeps working). Please report this stack:\n{e}");
            }
        }

        /// <summary>Fans the rows of <paramref name="spot"/> on one mast prefab and sets their intensity. Returns the rows written (0 when the
        /// prefab is not loaded or carries no such row).</summary>
        private int FanMast(string name, Entity spot)
        {
            // PrefabID name-only: version-0 (the three masts; tools/check-prefab-id.js keeps them version-0)
            if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), name), out PrefabBase mast) ||
                !m_PrefabSystem.TryGetEntity(mast, out Entity entity) || !EntityManager.HasBuffer<Effect>(entity))
            {
                Mod.Log.Warn($"TrailLights: the mast {name} is not loaded; its lights keep the authored aim");
                return 0;
            }
            DynamicBuffer<Effect> rows = EntityManager.GetBuffer<Effect>(entity);
            int written = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Effect row = rows[i];
                if (row.m_Effect != spot)
                    continue;
                row.m_Rotation = TrailLightRules.SpotRotation(TrailLightRules.SpotYawDeg(row.m_Position.x));
                row.m_Intensity = TrailLightRules.WashIntensity;
                rows[i] = row;
                written++;
            }
            return written;
        }

        /// <summary>The groomer's flood rows: strong ahead, small behind.</summary>
        private void GroomerLights()
        {
            // PrefabID name-only: version-0 (the groomer and its flood; tools/check-prefab-id.js keeps them version-0)
            if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(EffectPrefab), GroomerEffectName), out PrefabBase floodPrefab) ||
                !m_PrefabSystem.TryGetEntity(floodPrefab, out Entity flood) ||
                !m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), GroomerRules.PrefabName), out PrefabBase groomer) ||
                !m_PrefabSystem.TryGetEntity(groomer, out Entity entity) || !EntityManager.HasBuffer<Effect>(entity))
            {
                Mod.Log.Warn($"TrailLights: the groomer {GroomerRules.PrefabName} or its flood {GroomerEffectName} is not loaded; its lights stay as authored");
                return;
            }
            DynamicBuffer<Effect> rows = EntityManager.GetBuffer<Effect>(entity);
            int front = 0, rear = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Effect row = rows[i];
                if (row.m_Effect != flood)
                    continue;
                bool ahead = GroomerRules.IsFrontLight(row.m_Position.z);
                row.m_Intensity = ahead ? GroomerRules.FrontLightIntensity : GroomerRules.RearLightIntensity;
                rows[i] = row;
                if (ahead)
                    front++;
                else
                    rear++;
            }
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "TrailLights: groomer {0}: {1} front flood(s) at {2:0.##}, {3} rear flood(s) at {4:0.##}", GroomerRules.PrefabName, front,
                GroomerRules.FrontLightIntensity, rear, GroomerRules.RearLightIntensity));
        }

        protected override void OnUpdate()
        {
        }
    }
}
