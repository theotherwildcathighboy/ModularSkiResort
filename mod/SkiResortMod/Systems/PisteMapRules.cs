// Pure rules of the piste-map overlay: outline style by band, the dashed test for natural runs, the zoom width scale, and
// cutting a run's closed node ring into the straight pieces SkiPisteMapSystem caches and draws.
// Natural runs draw nothing on the ground, so their outline is dashed to read as "a surface, not a groomed piste".
// Dashes are cut on the CPU: OverlayRenderSystem.Buffer.DrawDashedLine (OverlayRenderSystem.cs:218-221) restarts its pattern on every edge,
// so an outline of short edges would read solid. A bad dash or gap uses SolidRing instead.
// WidthScale: a projected line keeps its width in meters, so a far camera needs wider lines to see them. Since game 1.7 it sizes
// markers only (circle diameters, dash lengths, the planner's region lines, the snow line, the ski area ring).
// LineScale: the line widths of the trail outlines, cat tracks and plan lines follow the game 1.7 district border. Vanilla draws a
// district / map tile border m_BorderLineWidth (solid) or m_BorderDashedLineWidth (dashed) x m_LineScaleCurve.Evaluate(distance from the
// camera to the edge's middle) (Game.Rendering/AreaBorderRenderSystem.cs:641-666 at 1.7.0f1, AreaUtils.HasZoomScaledBorder :499-506).
// The systems read AreaOutlineSettingsData at run time (VanillaOutline). FallbackCurve and the Vanilla* constants mirror the prefab defaults
// (Game.Prefabs/AreaOutlineSettings.cs: 2.4 m, 1.6 m, EaseInOut(0 m, 0.5, 4000 m, 6)) for a game without the singleton and for the tests.
// A width authored for k = 1 (OutlineBaseWidthM for a run outline) is multiplied by LineScale, so a trail outline is TrailBorderFactor
// solid district borders wide at every distance.
// Both ring cutters append to the caller's lists and stop at maxPieces (return value == maxPieces means the cap was reached).
// Pure file: only System, System.Collections.Generic and Unity.Mathematics (ResortBatch links it with UnityMathematics.NoDeps).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Outline style by difficulty (the hub's band colors, hub.module.scss .band*).</summary>
    /// <summary>Red and Route are the European grading's own classes (DisplayUnits.EuClassOf); the North American scheme never
    /// shows them.</summary>
    public enum PisteStyle : byte { Pending = 0, Unrateable = 1, Flat = 2, Green = 3, Blue = 4, Black = 5, DoubleBlack = 6, Red = 7, Route = 8 }

    /// <summary>The overlay's pure rules.</summary>
    public static class PisteMapRules
    {
        public const float RefZoomM = 750f;      // marker size x1 up to this camera zoom (m), WidthScale
        public const float OutlineBaseWidthM = 3f;   // a run outline's width at line scale 1 (x LineScale); the run labels keep clear of its inner half
        public const float MaxWidthScale = 6f;   // WidthScale and LineScale are capped at x6

        // Vanilla's zoom-scaled district border (game 1.7), the fallback of AreaOutlineSettingsData
        public const float VanillaBorderLineWidthM = 2.4f;        // m_BorderLineWidth
        public const float VanillaBorderDashedLineWidthM = 1.6f;  // m_BorderDashedLineWidth
        public const float CurveStartM = 0f, CurveStartScale = 0.5f;   // m_LineScaleCurve = AnimationCurve.EaseInOut(0, 0.5, 4000, 6): its end
        public const float CurveEndM = 4000f, CurveEndScale = 6f;      // keys clamp it (the prefab field's tooltip)
        public const float TrailBorderFactor = 1f;   // a trail outline is this many solid district borders wide
        public const float MinPieceM = 0.05f;    // vanilla drops pieces under 0.01 m
        // NearFactor: inside NearTaperM of the camera the piste map's lines thin linearly down to NearMinFactor. The vanilla curve bottoms
        // out at x0.5 (a 1.35 m band with its white edge), which from a 12-45 m camera read as a road-wide black-and-white band.
        public const float NearTaperM = 300f, NearMinFactor = 0.3f;
        public const int KindNatural = 3;        // RunKind.Natural

        /// <summary>Band -2 Unrateable, -1 Pending, 0..4 Flat..DoubleBlack, anything else Pending.</summary>
        public static PisteStyle StyleOf(int band)
        {
            switch (band)
            {
                case -2: return PisteStyle.Unrateable;
                case 0: return PisteStyle.Flat;
                case 1: return PisteStyle.Green;
                case 2: return PisteStyle.Blue;
                case 3: return PisteStyle.Black;
                case 4: return PisteStyle.DoubleBlack;
                default: return PisteStyle.Pending;
            }
        }

        /// <summary>The style of a band in a run grading. North American: StyleOf(band). European: the class of the band and
        /// its crux grade in percent (DisplayUnits.EuClassOf), pending and cannot be rated unchanged.</summary>
        public static PisteStyle StyleOf(int band, GradeScheme scheme, float gradePct)
        {
            if (scheme != GradeScheme.European || band < 0 || band > 4)
                return StyleOf(band);
            switch (DisplayUnits.EuClassOf(band, gradePct))
            {
                case EuClass.Green: return PisteStyle.Green;
                case EuClass.Blue: return PisteStyle.Blue;
                case EuClass.Red: return PisteStyle.Red;
                case EuClass.Black: return PisteStyle.Black;
                case EuClass.Route: return PisteStyle.Route;
                default: return PisteStyle.Flat;
            }
        }

        /// <summary>The style of a band with no grade (DisplayUnits.EuClassOfBand: the European Green band reads blue).</summary>
        public static PisteStyle StyleOfBand(int band, GradeScheme scheme) => StyleOf(band, scheme, DisplayUnits.EuGreenMaxPct);

        /// <summary>The outline alpha factor while the shown area is closed for the summer: faint, never gone (the trails stay findable
        /// for building in summer).</summary>
        public const float OffSeasonAlpha = 0.35f;

        public static float SeasonAlpha(bool summer) => summer ? OffSeasonAlpha : 1f;

        /// <summary>A natural run (the piste map counts natural runs for its log; every outline draws solid).</summary>
        public static bool IsDashed(RunFeatures f) => f.IsNatural;

        public static bool IsDashed(int kind) => IsDashed(RunFeatures.FromKind(kind));

        /// <summary>!(zoom &gt; 0) gives 1. Otherwise clamp(zoom / RefZoomM, 1, MaxWidthScale).</summary>
        public static float WidthScale(float zoom)
        {
            if (!(zoom > 0f))
                return 1f;
            float s = zoom / RefZoomM;
            if (!(s > 1f))
                return 1f;
            return s < MaxWidthScale ? s : MaxWidthScale;
        }

        /// <summary>The default m_LineScaleCurve at a camera distance (m): EaseInOut has flat end tangents, so between its keys it is the
        /// Hermite smoothstep from CurveStartScale to CurveEndScale; outside them it holds the end value. NaN or a distance at or below the
        /// start gives CurveStartScale. The game's AnimationCurve1 samples the curve 31 times and interpolates (within 0.5 % of this).</summary>
        public static float FallbackCurve(float distanceM)
        {
            if (!(distanceM > CurveStartM))
                return CurveStartScale;
            if (!(distanceM < CurveEndM))
                return CurveEndScale;
            float t = (distanceM - CurveStartM) / (CurveEndM - CurveStartM);
            return CurveStartScale + (CurveEndScale - CurveStartScale) * t * t * (3f - 2f * t);
        }

        /// <summary>The factor for a line width authored at k = 1: the vanilla curve's value x the vanilla solid border width x
        /// TrailBorderFactor / OutlineBaseWidthM, capped at MaxWidthScale. A curve value that is not a positive finite number counts as 1 (vanilla
        /// draws the border unscaled without a camera); a border width that is not one counts as VanillaBorderLineWidthM.</summary>
        public static float LineScale(float curveValue, float borderLineWidthM)
        {
            float c = curveValue > 0f && !float.IsInfinity(curveValue) ? curveValue : 1f;
            float w = borderLineWidthM > 0f && !float.IsInfinity(borderLineWidthM) ? borderLineWidthM : VanillaBorderLineWidthM;
            float k = c * w * TrailBorderFactor / OutlineBaseWidthM;
            return k < MaxWidthScale ? k : MaxWidthScale;
        }

        /// <summary>The piste map's near-camera thinning at a camera distance (m): distance / NearTaperM, clamped to NearMinFactor..1.
        /// NaN or a distance not above 0 gives NearMinFactor; a far one 1 (the vanilla width unchanged from NearTaperM out).</summary>
        public static float NearFactor(float distanceM)
        {
            if (!(distanceM > 0f))
                return NearMinFactor;
            float f = distanceM / NearTaperM;
            return f < NearMinFactor ? NearMinFactor : f > 1f ? 1f : f;
        }

        /// <summary>LineScale with the default curve and border width at a camera distance (m).</summary>
        public static float FallbackLineScale(float distanceM) => LineScale(FallbackCurve(distanceM), VanillaBorderLineWidthM);

        /// <summary>Every edge of the closed ring (closing edge included) with finite ends and xz length &gt;= MinPieceM, appended as
        /// one piece. Returns the number appended.</summary>
        public static int SolidRing(List<float3> ring, int maxPieces, List<float3> outA, List<float3> outB)
        {
            int n = ring != null ? ring.Count : 0;
            if (n < 2 || maxPieces <= 0)
                return 0;
            int added = 0;
            for (int i = 0; i < n; i++)
            {
                float3 a = ring[i], b = ring[(i + 1) % n];
                if (!Finite(a) || !Finite(b) || !(LengthXZ(a, b) >= MinPieceM))
                    continue;
                outA.Add(a);
                outB.Add(b);
                if (++added >= maxPieces)
                    return maxPieces;
            }
            return added;
        }

        /// <summary>Walks the closed ring's xz perimeter from node 0, alternating dashM on and gapM off with the phase carried across nodes
        /// (double). It appends each "on" piece clipped to its edge. Edges with a non-finite end are skipped and add no length. A
        /// non-positive dash, negative gap or non-finite value uses SolidRing instead. Stops at maxPieces.</summary>
        public static int DashRing(List<float3> ring, float dashM, float gapM, int maxPieces, List<float3> outA, List<float3> outB)
        {
            if (!(dashM > 0f) || !(gapM >= 0f) || float.IsInfinity(dashM) || float.IsInfinity(gapM))
                return SolidRing(ring, maxPieces, outA, outB);
            int n = ring != null ? ring.Count : 0;
            if (n < 2 || maxPieces <= 0)
                return 0;
            double dash = dashM, period = (double)dashM + gapM;
            double pos = 0.0;   // perimeter distance at the current edge's start
            int added = 0;
            for (int i = 0; i < n; i++)
            {
                float3 a = ring[i], b = ring[(i + 1) % n];
                if (!Finite(a) || !Finite(b))
                    continue;
                double L = LengthXZ(a, b);
                double t = 0.0;
                while (t < L)
                {
                    double p = (pos + t) % period;
                    double next;
                    if (p < dash)
                    {
                        next = Math.Min(L, t + dash - p);
                        if (next - t >= MinPieceM)
                        {
                            outA.Add(Lerp(a, b, t / L));
                            outB.Add(Lerp(a, b, next / L));
                            if (++added >= maxPieces)
                                return maxPieces;
                        }
                    }
                    else
                    {
                        next = Math.Min(L, t + period - p);
                    }
                    if (!(next > t))
                        next = L;   // numerical stall (period below t's resolution): finish the edge
                    t = next;
                }
                pos += L;
            }
            return added;
        }

        private static bool Finite(float3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
                   !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static double LengthXZ(float3 a, float3 b)
        {
            double dx = (double)b.x - a.x, dz = (double)b.z - a.z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>a + (b - a) * f in double, per component.</summary>
        private static float3 Lerp(float3 a, float3 b, double f)
        {
            return new float3(
                (float)(a.x + ((double)b.x - a.x) * f),
                (float)(a.y + ((double)b.y - a.y) * f),
                (float)(a.z + ((double)b.z - a.z) * f));
        }
    }
}
