// The renderer settings of every runtime snow mesh (the trail ribbon, the base runouts, a slide's curb and pile, the snow shed roof
// strips): the same lighting inputs vanilla's own batches get, so the ribbon lights like the vanilla snow beside it (r144).
// - Ambient: vanilla batches carry RenderSettings.ambientProbe as their SH (Game.Rendering.BatchDataSystem.cs:2673-2674, 1.7.0f1), and
//   HDRP writes the sky's ambient probe there for each camera (HDRP SkyManager.SetupAmbientProbe). A MeshRenderer with
//   LightProbeUsage.Off gets no ambient probe at all (Unity: "the scene's ambient probe isn't provided to the shader either"), so
//   up to r143 the ribbon was lit by the sun or the moon alone: tan under a warm low sun or a storm sky, gray-brown at night while the
//   vanilla snow glowed in the night's ambient. BlendProbes with no baked probes (the game bakes none) hands the renderer that
//   same ambient probe.
// - Rendering layers: vanilla batches draw with every rendering layer (BatchManagerSystem.cs:603, :831); a new MeshRenderer has only
//   the default one. Every layer, as vanilla.
// - Reflection probes stay Off (unchanged): the sky's specular on a 0.25-0.3 smoothness surface is the one input not matched here.
// Unverified in game until the r144 check (bridge op ribbonRender A/Bs each setting live). Nothing here is saved.

using UnityEngine;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        /// <summary>The light probe mode of every runtime snow renderer (vanilla parity: the ambient probe, BlendProbes).</summary>
        internal static LightProbeUsage SnowProbeUsage = LightProbeUsage.BlendProbes;
        /// <summary>The rendering layers of every runtime snow renderer (vanilla parity: all, BatchManagerSystem.cs:603).</summary>
        internal static uint SnowRenderingLayers = uint.MaxValue;
        /// <summary>The reflection probe mode (unchanged from 1.0: Off).</summary>
        internal static ReflectionProbeUsage SnowReflectionUsage = ReflectionProbeUsage.Off;

        /// <summary>A new runtime snow renderer: the shared settings above, the caller's shadow casting.</summary>
        internal static void SetupSnowRenderer(MeshRenderer mr, ShadowCastingMode cast)
        {
            mr.shadowCastingMode = cast;
            mr.receiveShadows = true;
            mr.lightProbeUsage = SnowProbeUsage;
            mr.reflectionProbeUsage = SnowReflectionUsage;
            mr.renderingLayerMask = SnowRenderingLayers;
        }

        /// <summary>Dev (bridge op ribbonRender): sets the shared settings (null keeps one) and re-applies them to every live runtime snow
        /// renderer (found by name: SkiTrailRibbon, SkiTrailApron, SkiSlideCurb, SkiSlidePile, SkiSnowShedRoof). Returns a one-line state. Not saved;
        /// a new load starts from the defaults above.</summary>
        public string DevRender(string probes, string layers, string reflections)
        {
            if (probes != null)
                SnowProbeUsage = probes == "off" ? LightProbeUsage.Off : LightProbeUsage.BlendProbes;
            if (layers != null)
                SnowRenderingLayers = layers == "default" ? 1u : uint.MaxValue;
            if (reflections != null)
                SnowReflectionUsage = reflections == "blend" ? ReflectionProbeUsage.BlendProbes : ReflectionProbeUsage.Off;
            int n = 0;
            foreach (MeshRenderer mr in Object.FindObjectsOfType<MeshRenderer>())
            {
                if (mr == null || !IsSnowRenderer(mr.gameObject.name))
                    continue;
                SetupSnowRenderer(mr, mr.shadowCastingMode);
                n++;
            }
            string state = $"probes {SnowProbeUsage}, layers 0x{SnowRenderingLayers:X}, reflections {SnowReflectionUsage}, {n} renderer(s)";
            Mod.Log.Info($"{Tag} [dev] render {state}");
            return state;
        }

        private static bool IsSnowRenderer(string name) =>
            name != null && (name.StartsWith("SkiTrailRibbon") || name.StartsWith("SkiTrailApron") || name.StartsWith("SkiSlideCurb") || name.StartsWith("SkiSlidePile") ||
                             name.StartsWith("SkiSnowShedRoof"));
    }
}
