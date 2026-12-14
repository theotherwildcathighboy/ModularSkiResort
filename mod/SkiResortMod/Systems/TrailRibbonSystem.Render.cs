// The renderer settings of every runtime snow mesh (the trail ribbon, the base runouts, a slide's curb and pile, the snow shed roof
// strips): the same lighting inputs vanilla's own batches get, so the ribbon lights like the vanilla snow beside it.
// - Ambient: vanilla batches carry RenderSettings.ambientProbe as their SH (Game.Rendering.BatchDataSystem.cs:2673-2674, 1.7.0f1), and
//   HDRP writes the sky's ambient probe there for each camera (HDRP SkyManager.SetupAmbientProbe). A MeshRenderer with
//   LightProbeUsage.Off gets no ambient probe at all (Unity: "the scene's ambient probe isn't provided to the shader either"), so
//   before this, the ribbon was lit by the sun or the moon alone: tan under a warm low sun or a storm sky, gray-brown at night while the
//   vanilla snow glowed in the night's ambient. BlendProbes with no baked probes (the game bakes none) hands the renderer that
//   same ambient probe.
// - Rendering layers: vanilla batches draw with every rendering layer (BatchManagerSystem.cs:603, :831); a new MeshRenderer has only
//   the default one. Every layer, as vanilla.
// - Reflection probes stay Off (unchanged): the sky's specular on a 0.25-0.3 smoothness surface is the one input not matched here.
// Nothing here is saved.

using UnityEngine;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        /// <summary>The light probe mode of every runtime snow renderer (vanilla parity: the ambient probe, BlendProbes).</summary>
        private const LightProbeUsage SnowProbeUsage = LightProbeUsage.BlendProbes;
        /// <summary>The rendering layers of every runtime snow renderer (vanilla parity: all, BatchManagerSystem.cs:603).</summary>
        private const uint SnowRenderingLayers = uint.MaxValue;
        /// <summary>The reflection probe mode: Off, the one input not matched (header).</summary>
        private const ReflectionProbeUsage SnowReflectionUsage = ReflectionProbeUsage.Off;

        /// <summary>A new runtime snow renderer: the shared settings above, the caller's shadow casting.</summary>
        internal static void SetupSnowRenderer(MeshRenderer mr, ShadowCastingMode cast)
        {
            mr.shadowCastingMode = cast;
            mr.receiveShadows = true;
            mr.lightProbeUsage = SnowProbeUsage;
            mr.reflectionProbeUsage = SnowReflectionUsage;
            mr.renderingLayerMask = SnowRenderingLayers;
        }
    }
}
