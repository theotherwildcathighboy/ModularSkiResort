// The avalanche cloud's own wind. The cloud is a vanilla steam graph; its particles drift with the WindTexture that VFXSystem hands every
// graph each frame (VFXSystem.cs:274, 1.7.0f1), so the city's wind, not the slide path, set where the cloud went: across the slope.
//   What     after VFXSystem in Rendering, every frame, our graph's VisualEffect ("VFX " + its prefab name, VFXSystem.cs:144-146) gets
//            AvalancheCloudRules.WindField (down each live cloud set's path, calm elsewhere; 64 x 64 RGFloat like WindTextureSystem).
//   Pace     the graph plays faster by the clouds' pace: in a slow city the puffs grow as fast as at the normal speed.
//   Rebuild  when SkiAvalancheCloudSystem.Revision changes (a set starts or ends): a 32 KB upload. The lookup runs only while a set burns.
//   Fail     "!!!" once on a throw, then off until the next load (the cloud drifts with the city's wind again).
// Logs: one Measurement-diagnostics line per rebuild (the cells that blow and their direction).

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using SkiResortMod.Settings;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.VFX;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiAvalancheCloudWindSystem : GameSystemBase
    {
        private static readonly int WindTextureId = Shader.PropertyToID("WindTexture");   // VFXSystem.VFXIDs.WindTexture (VFXSystem.cs:29)

        private Texture2D m_Texture;
        private VisualEffect m_Vfx;
        private readonly List<float3[]> m_Paths = new List<float3[]>(AvalancheCloudRules.MaxLiveSets);
        private int m_Revision = int.MinValue;
        private bool m_Disabled;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Texture = new Texture2D(AvalancheCloudRules.WindTextureSize, AvalancheCloudRules.WindTextureSize, TextureFormat.RGFloat, false, true)
            {
                name = "SkiAvalancheCloudWind",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            Upload(new float2[AvalancheCloudRules.WindTextureSize * AvalancheCloudRules.WindTextureSize]);
            Mod.Log.Info($"{nameof(SkiAvalancheCloudWindSystem)} created");
        }

        protected override void OnDestroy()
        {
            if (m_Texture != null)
                UnityEngine.Object.Destroy(m_Texture);
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Vfx = null;
            m_Revision = int.MinValue;
            m_Disabled = false;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiAvalancheCloudWindSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            SkiAvalancheCloudSystem cloud = SkiAvalancheCloudSystem.Current;
            if (m_Disabled || cloud == null || m_Texture == null)
                return;
            try
            {
                if (cloud.Revision != m_Revision)
                {
                    m_Revision = cloud.Revision;
                    cloud.LivePaths(m_Paths);
                    float2[] field = AvalancheCloudRules.WindField(m_Paths, AvalancheCloudRules.DriftWind);
                    Upload(field);
                    if (m_Paths.Count > 0 && SkiResortSettings.DiagnosticsOn)
                        Mod.Log.Info($"Hazard [cloud] wind: {m_Paths.Count} cloud(s), {Blowing(field)} cell(s) blow down their path at " +
                                     $"{AvalancheCloudRules.DriftWind:F1}, the rest calm; graph {(m_Vfx != null || Find() ? "found" : "not found yet")}");
                }
                if (m_Paths.Count == 0 && m_Vfx == null)
                    return;   // nothing burns and nothing is cached: no lookup
                if (m_Vfx == null && !Find())
                    return;
                m_Vfx.SetTexture(WindTextureId, m_Texture);
                if (cloud.GraphPace < 1f)
                    m_Vfx.playRate /= cloud.GraphPace;   // VFXSystem has just written this frame's rate (VFXSystem.cs:272, 1.7.0f1)
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! Hazard [cloud] wind threw; the cloud drifts with the city's wind until the next load:\n{e}");
            }
        }

        private bool Find()
        {
            GameObject go = GameObject.Find("VFX " + AvalancheCloudAsset.EffectName);
            m_Vfx = go != null ? go.GetComponent<VisualEffect>() : null;
            if (m_Vfx != null && !m_Vfx.HasTexture(WindTextureId))
            {
                Mod.Log.Warn("Hazard [cloud] wind: the cloud's graph has no WindTexture; the cloud keeps the city's wind");
                m_Disabled = true;
                m_Vfx = null;
            }
            return m_Vfx != null;
        }

        private void Upload(float2[] field)
        {
            Unity.Collections.NativeArray<float2> raw = m_Texture.GetRawTextureData<float2>();
            raw.CopyFrom(field);
            m_Texture.Apply(false, false);
        }

        private static int Blowing(float2[] field)
        {
            int n = 0;
            foreach (float2 w in field)
                if (math.lengthsq(w) > 0f)
                    n++;
            return n;
        }
    }
}
