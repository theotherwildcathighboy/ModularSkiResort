// How a run name lies on the ground under it (SkiRunLabelSystem): the slope along and across the text, and the height that keeps the text's
// plane above the ground. RunLabelGround keeps the answers per text size, so a frame reads no terrain while the camera moves.
// Pure file: Unity.Mathematics only (the ResortBatch host links it). Engine notes: EngineNotes/SkiRunLabelSystem.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The terrain's height at a world point (SkiRunLabelSystem: TerrainUtils.SampleHeight; tests: a hill).</summary>
    internal interface ILabelGround
    {
        float HeightAt(float3 p);
    }

    /// <summary>The rise along and across the text, and the height of its center.</summary>
    internal struct LabelLie
    {
        public float Along, Across, Y;

        /// <summary>Reads the ground under a text of this half size that runs in <paramref name="direction"/> through <paramref name="center"/>
        /// (<paramref name="lift"/> over the ground there).</summary>
        public static LabelLie Read<T>(ref T ground, float3 center, float2 direction, float halfWidth, float halfHeight, float minSpan, float lift)
            where T : struct, ILabelGround
        {
            var lie = new LabelLie
            {
                Along = SlopeOver(ref ground, center, direction, math.max(halfWidth, minSpan)),
                Across = SlopeOver(ref ground, center, new float2(-direction.y, direction.x), math.max(halfHeight, minSpan)),
            };
            RunLabelRules.TextBasis(direction, lie.Along, lie.Across, out float3 x, out float3 y, out _);
            lie.Y = ClearY(ref ground, center, x, y, halfWidth, halfHeight, lift);
            return lie;
        }

        /// <summary>The center height that keeps the text's plane above the ground under all of it (RunLabelRules.ClearAlong). Never below the anchor's own height.</summary>
        public static float ClearY<T>(ref T ground, float3 center, float3 axisX, float3 axisY, float halfWidth, float halfHeight, float lift)
            where T : struct, ILabelGround
        {
            float top = center.y - lift;
            for (int i = 0; i < RunLabelRules.ClearAlong; i++)
            {
                float3 along = axisX * (halfWidth * RunLabelRules.ClearFraction(i, RunLabelRules.ClearAlong));
                for (int j = 0; j < RunLabelRules.ClearAcross; j++)
                {
                    float3 offset = along + axisY * (halfHeight * RunLabelRules.ClearFraction(j, RunLabelRules.ClearAcross));
                    top = math.max(top, ground.HeightAt(center + offset) - offset.y);
                }
            }
            return top + lift;
        }

        private static float SlopeOver<T>(ref T ground, float3 center, float2 direction, float span) where T : struct, ILabelGround
        {
            float3 step = new float3(direction.x, 0f, direction.y) * span;
            return (ground.HeightAt(center + step) - ground.HeightAt(center - step)) / (2f * span);
        }
    }

    /// <summary>The lies of one name, read once per size step and kept until Clear. Between two steps the lie is mixed, so a zoom shows no jump.</summary>
    internal sealed class RunLabelGround
    {
        /// <summary>Size steps per doubling of the text (4.4 % apart).</summary>
        public const int StepsPerDouble = 16;

        private readonly Dictionary<int, LabelLie> m_Steps = new Dictionary<int, LabelLie>();
        private float2 m_Direction;

        /// <summary>The ground, the place or the text changed: the next LieAt reads again.</summary>
        public void Clear() => m_Steps.Clear();

        /// <summary>Clear, and the new height of the center (<paramref name="lift"/> over the ground). ClearY never lies under the center, so
        /// without a new center a name would float over ground that was lowered.</summary>
        public void Renew<T>(ref T ground, ref float3 center, float lift) where T : struct, ILabelGround
        {
            Clear();
            center.y = ground.HeightAt(center) + lift;
        }

        /// <summary>The lie of a text of this size (width and height in mesh units, times <paramref name="scale"/>). The opposite direction (the
        /// name turned over) needs no new read: the slopes change sign and the height stays.</summary>
        public LabelLie LieAt<T>(ref T ground, float3 center, float2 direction, float width, float height, float scale, float minSpan, float lift)
            where T : struct, ILabelGround
        {
            bool turned = direction.Equals(-m_Direction);
            if (!turned && !direction.Equals(m_Direction))
            {
                // a name that faces the camera, while the camera turns: one read at its own size, nothing to keep
                m_Steps.Clear();
                m_Direction = direction;
                return LabelLie.Read(ref ground, center, direction, 0.5f * width * scale, 0.5f * height * scale, minSpan, lift);
            }
            float at = math.log2(scale) * StepsPerDouble;
            int step = (int)math.floor(at);
            LabelLie a = StepLie(ref ground, step, center, width, height, minSpan, lift), b = StepLie(ref ground, step + 1, center, width, height, minSpan, lift);
            float t = at - step, sign = turned ? -1f : 1f;
            return new LabelLie { Along = sign * math.lerp(a.Along, b.Along, t), Across = sign * math.lerp(a.Across, b.Across, t), Y = math.lerp(a.Y, b.Y, t) };
        }

        private LabelLie StepLie<T>(ref T ground, int step, float3 center, float width, float height, float minSpan, float lift) where T : struct, ILabelGround
        {
            if (m_Steps.TryGetValue(step, out LabelLie lie))
                return lie;
            float half = 0.5f * math.exp2(step / (float)StepsPerDouble);
            return m_Steps[step] = LabelLie.Read(ref ground, center, m_Direction, half * width, half * height, minSpan, lift);
        }
    }
}
