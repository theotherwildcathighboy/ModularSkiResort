// r50 (game 1.7): vanilla's zoom-scaled district border settings, read the way AreaBorderRenderSystem reads them
// (Game.Rendering/AreaBorderRenderSystem.cs:845-857 at 1.7.0f1: the AreaOutlineSettingsData singleton of the rendering settings prefab).
// The piste map, the run labels' outline clearance and the planner's plan lines size their lines with it (PisteMapRules.LineScale), so a
// trail outline reads like a 1.7 district border at every camera distance. No singleton (a game without it): the pure fallback curve.
// Value type: the piste map's Burst job holds a copy (AnimationCurve1 is a FixedList128Bytes of 31 samples, as vanilla's border job holds it).

using Colossal.Collections;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal struct VanillaOutline
    {
        public bool HasCurve;              // false: PisteMapRules.FallbackCurve
        public AnimationCurve1 Curve;      // AreaOutlineSettingsData.m_LineScaleCurve
        public float BorderLineWidthM;     // AreaOutlineSettingsData.m_BorderLineWidth

        /// <summary>The singleton's curve and border width, or the fallback when there is not exactly one. The query is each reader's own
        /// GetEntityQuery(ComponentType.ReadOnly&lt;AreaOutlineSettingsData&gt;()).</summary>
        public static VanillaOutline Read(EntityQuery query)
        {
            if (query.TryGetSingleton(out AreaOutlineSettingsData data) && data.m_LineScaleCurve.length > 0f)
                return new VanillaOutline { HasCurve = true, Curve = data.m_LineScaleCurve, BorderLineWidthM = data.m_BorderLineWidth };
            return new VanillaOutline { HasCurve = false, BorderLineWidthM = PisteMapRules.VanillaBorderLineWidthM };
        }

        /// <summary>m_LineScaleCurve at a camera distance (m), or the fallback curve.</summary>
        public readonly float CurveAt(float distanceM) => HasCurve ? Curve.Evaluate(distanceM) : PisteMapRules.FallbackCurve(distanceM);

        /// <summary>The line scale at a camera distance (m). A distance that is not a positive finite number (no camera controller) gives
        /// the unscaled border, as vanilla without a camera.</summary>
        public readonly float LineScaleAt(float distanceM) =>
            distanceM > 0f && !float.IsInfinity(distanceM)
                ? PisteMapRules.LineScale(CurveAt(distanceM), BorderLineWidthM)
                : PisteMapRules.LineScale(1f, BorderLineWidthM);

        /// <summary>For the logs: the source and the line scale at the camera distances of the r50 comparison.</summary>
        public string Describe()
        {
            var sb = new System.Text.StringBuilder(HasCurve ? "vanilla AreaOutlineSettingsData" : "fallback curve (no AreaOutlineSettingsData)");
            sb.Append(", border ").Append(BorderLineWidthM.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(" m; curve / line scale at");
            float[] at = { 250f, 500f, 1000f, 2000f, 4000f, 6000f };
            for (int i = 0; i < at.Length; i++)
                sb.Append(i == 0 ? " " : ", ").Append(at[i].ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(" m x")
                  .Append(CurveAt(at[i]).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(" / ")
                  .Append(LineScaleAt(at[i]).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
