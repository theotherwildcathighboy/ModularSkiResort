// The ribbon's snow color follows vanilla's. One staged step of the material setup (MaterialsReady) finds vanilla's snow
// albedo texture: first a texture property of the terrain's render material (Colossal AssetDatabase resources.terrainRenderMaterial, no
// Game.* type) whose texture is a snow albedo by name, else any loaded Texture2D named VanillaSnowName ("snowalbedo2": the area decals'
// _Snow_BaseColorMap default; see the road-snow research note). Its mean color is measured once on the GPU (a blit into a
// small linear render texture, read back). The Natural and Packed materials then draw that texture under OUR normal maps, tinted so its
// mean is TrailRibbonRules.SnowLinear (TintFor); the procedural albedos (all surfaces) already have that mean. Not found, or the
// measurement failed: one log line, and the procedural albedos stay (they are the same color by construction).
// Log discipline: one [color] line per session (source, texture, size, mean, tint, ms) and one with the terrain material's snow-named
// scalars (the tiling the bridge check compares). Nothing here is saved.

using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        /// <summary>Bind vanilla's snow albedo on Natural and Packed (false: the procedural albedos everywhere; a one-line revert).
        /// Off: drawn at our 22.4 m and 44.8 m tiling, the small dark specks of snowalbedo2 grew into brown pockmarks that read
        /// as dirt on natural trails and as cracks in the chop. The procedural albedos have the same mean
        /// (SnowLinear, measured from vanilla's snow), so the color stays matched.</summary>
        private static readonly bool BindVanillaSnow = false;
        private const string VanillaSnowName = "snowalbedo2";
        private const int MeasureSize = 256;

        private Texture m_VanillaSnow;      // null: not found (or not bound): the procedural albedos
        private float3 m_VanillaSnowMean;
        private bool m_VanillaSnowTried;

        /// <summary>The staged step: find vanilla's snow albedo and measure its mean (once per session). Logs one or two lines.</summary>
        private string FindVanillaSnow()
        {
            m_VanillaSnowTried = true;
            if (!BindVanillaSnow)
            {
                Mod.Log.Info($"{Tag} [color] vanilla snow binding off (BindVanillaSnow): procedural albedos, mean {Fmt(TrailRibbonRules.SnowLinear)} (linear)");
                return "vanilla snow (off)";
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Texture tex = null;
            string source = null;
            var scalars = new List<string>();
            try
            {
                Material terrain = Colossal.IO.AssetDatabase.AssetDatabase.global.resources.terrainRenderMaterial;
                if (terrain != null)
                {
                    foreach (string prop in terrain.GetTexturePropertyNames())
                    {
                        Texture t = terrain.GetTexture(prop);
                        if (t != null && IsSnowAlbedo(t.name))
                        {
                            tex = t;
                            Vector2 sc = terrain.GetTextureScale(prop);
                            source = $"terrain material {prop} (scale {sc.x.ToString("G4", CultureInfo.InvariantCulture)} x {sc.y.ToString("G4", CultureInfo.InvariantCulture)})";
                            break;
                        }
                    }
                    Shader sh = terrain.shader;
                    int n = sh != null ? sh.GetPropertyCount() : 0;
                    for (int i = 0; i < n && scalars.Count < 16; i++)
                    {
                        string name = sh.GetPropertyName(i);
                        if (name.IndexOf("snow", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        UnityEngine.Rendering.ShaderPropertyType type = sh.GetPropertyType(i);
                        if (type == UnityEngine.Rendering.ShaderPropertyType.Float || type == UnityEngine.Rendering.ShaderPropertyType.Range)
                            scalars.Add($"{name}={terrain.GetFloat(name).ToString("G4", CultureInfo.InvariantCulture)}");
                        else if (type == UnityEngine.Rendering.ShaderPropertyType.Vector)
                            scalars.Add($"{name}={terrain.GetVector(name)}");
                        else if (type == UnityEngine.Rendering.ShaderPropertyType.Texture)
                            scalars.Add($"{name}:{(terrain.GetTexture(name) != null ? terrain.GetTexture(name).name : "null")}");
                    }
                }
                if (tex == null)
                {
                    foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
                        if (t != null && string.Equals(t.name, VanillaSnowName, StringComparison.OrdinalIgnoreCase))
                        {
                            tex = t;
                            source = "loaded texture by name";
                            break;
                        }
                }
                if (tex != null && !MeasureMean(tex, out m_VanillaSnowMean))
                {
                    Mod.Log.Warn($"{Tag} [color] vanilla snow \"{tex.name}\" found ({source}) but its mean could not be measured: procedural albedos");
                    tex = null;
                }
            }
            catch (Exception ex)
            {
                Mod.Log.Warn($"{Tag} [color] the vanilla snow lookup threw {ex.GetType().Name}: {ex.Message}: procedural albedos");
                tex = null;
            }
            double ms = SkiFrameCost.Ms(t0);
            m_VanillaSnow = tex;
            if (tex != null)
            {
                float3 tint = TrailRibbonRules.TintFor(m_VanillaSnowMean, TrailRibbonRules.SnowLinear);
                Mod.Log.Info($"{Tag} [color] vanilla snow \"{tex.name}\" ({source}, {tex.width} x {tex.height}): mean {Fmt(m_VanillaSnowMean)} (linear), " +
                             $"natural and chop draw it tinted x{Fmt(tint)} to {Fmt(TrailRibbonRules.SnowLinear)} under our normal maps ({ms:F1} ms)");
            }
            else
                Mod.Log.Info($"{Tag} [color] no vanilla snow albedo found (terrain material, then \"{VanillaSnowName}\" by name): procedural " +
                             $"albedos, mean {Fmt(TrailRibbonRules.SnowLinear)} (linear) ({ms:F1} ms)");
            Mod.Log.Info($"{Tag} [color] terrain material snow properties: " + (scalars.Count > 0 ? string.Join(", ", scalars) : "none"));
            return "vanilla snow";
        }

        private static bool IsSnowAlbedo(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf("snow", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            foreach (string w in new[] { "albedo", "basecolor", "base_color", "diffuse" })
                if (name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        /// <summary>The mean linear color of a texture: a blit into a MeasureSize square linear half-float render texture, read back.</summary>
        private static bool MeasureMean(Texture tex, out float3 mean)
        {
            mean = default;
            RenderTexture rt = RenderTexture.GetTemporary(MeasureSize, MeasureSize, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture prev = RenderTexture.active;
            Texture2D read = null;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                read = new Texture2D(MeasureSize, MeasureSize, TextureFormat.RGBAHalf, false, true);
                read.ReadPixels(new Rect(0, 0, MeasureSize, MeasureSize), 0, 0, false);
                read.Apply(false);
                Color[] px = read.GetPixels();
                double r = 0, g = 0, b = 0;
                foreach (Color c in px)
                {
                    r += c.r;
                    g += c.g;
                    b += c.b;
                }
                mean = new float3((float)(r / px.Length), (float)(g / px.Length), (float)(b / px.Length));
                return math.all(math.isfinite(mean)) && math.cmax(mean) > 0.05f;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (read != null)
                    UnityEngine.Object.Destroy(read);
            }
        }

        /// <summary>The base color texture and tint of a surface's material: vanilla's snow on Natural and Packed when bound, else ours.</summary>
        private void BaseColorOf(int surface, Texture2D own, out Texture tex, out Color tint)
        {
            tex = own;
            tint = Color.white;
            if (m_VanillaSnow == null || (surface != TrailRibbonRules.SurfaceNatural && surface != TrailRibbonRules.SurfacePacked))
                return;
            float3 target = TrailRibbonRules.SnowLinear * (surface == TrailRibbonRules.SurfacePacked ? 0.97f : 1f);
            float3 t = TrailRibbonRules.TintFor(m_VanillaSnowMean, target);
            tex = m_VanillaSnow;
            // SetColor on a non-HDR color property converts sRGB to linear in a linear-space project: hand it the sRGB form of the tint
            tint = new Color(t.x, t.y, t.z, 1f).gamma;
        }

        private static string Fmt(float3 c) =>
            string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", c.x, c.y, c.z);
    }
}
