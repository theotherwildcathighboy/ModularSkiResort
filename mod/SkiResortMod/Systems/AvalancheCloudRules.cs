// The avalanche moment (1.1 T357, owner request DECISIONS 815): a short powder-cloud burst along the slide path when a slide releases.
// Pure file (System + Unity.Mathematics), linked into tests/ResortBatch (AV-C1..AV-C8). Main thread callers only (managed arrays).
// The system that applies it is SkiAvalancheCloudSystem (engine notes: EngineNotes/SkiAvalancheCloudSystem.md).
//
//   Path      the slide path in plan: the start zone (the spine at SteepFromM) and the runout polyline (SteepToM down to the runout end),
//             with terrain heights. Its plan length L drives every size below.
//   Points    PointCount = 1 + ceil(L / PointSpacingM), clamped to [MinPoints 3, MaxPoints 6], evenly spaced from the start zone (fraction
//             0) to the runout end (fraction 1). Each point faces down the path (yaw of the local tangent).
//   Timing    in simulation frames (60 a game second: SimulationSystem.cs:238). The VFX clock is the simulation clock too (VFXSystem.cs:268
//             playRate = frameDelta / (60 x dt)), so the burst keeps its shape at 8x and freezes with the game when paused.
//             Stagger: point i starts i / (n - 1) x StaggerS after the release, StaggerS = L / StaggerSpeedMps clamped to [1, 3] s: the
//             cloud runs downhill. Life: each point burns LifeS = 5 + L / LifeGrowthM, clamped to [5, 15] s, from its own start.
//   Scale     the graph's base scale, fixed per carrier prefab (an instance reads its row once). The slide size drives the point
//             count, the stagger and the life instead. The bridge can multiply the base scale for the look test (SetScaleMul).
//   Rumble    one sound per slide, at the point nearest the path's middle, for that point's life (a separate owner entity).
//   Admit     one cloud set per slide, and never two on one trail at a time; "Mountain hazards" and "Avalanches" both on; at most
//             MaxSetsPerFrame new sets in one simulation frame and MaxLiveSets alive at once (MaxLiveSets x MaxPoints <= CloudMaxCount, the
//             VFX prefab's own instance cap: VFXSystem.cs:224 drops instances past it silently).

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why a slide gets its cloud or not (AvalancheCloudRules.Admit).</summary>
    public enum CloudAdmit : byte
    {
        Yes = 0,
        OptionsOff = 1,   // "Mountain hazards" or "Avalanches" off
        NotReady = 2,     // the cloud prefabs are not registered, or VFXSystem has not indexed them yet
        NoPath = 3,       // no slide path (under MinPathM)
        TrailLive = 4,    // this trail's cloud from an earlier slide still burns
        FrameCap = 5,     // MaxSetsPerFrame sets started in this simulation frame already
        LiveCap = 6,      // MaxLiveSets sets burn already
    }

    /// <summary>One point of a cloud set: where, which way, when it starts after the release and how long it burns.</summary>
    public struct CloudPoint
    {
        public float3 Position;
        public float YawRad;
        public int DelayFrames;
        public int LifeFrames;
        public bool Rumble;
    }

    public static class AvalancheCloudRules
    {
        public const int FramesPerSecond = 60;            // SimulationSystem.cs:238 (60 simulation frames a game second)
        public const int MinPoints = 3, MaxPoints = 6;
        public const float PointSpacingM = 80f;
        public const float MinPathM = 1f;
        public const float StaggerSpeedMps = 120f, StaggerMinS = 1f, StaggerMaxS = 3f;
        public const float LifeBaseS = 5f, LifeGrowthM = 40f, LifeMinS = 5f, LifeMaxS = 15f;
        public const int MaxSetsPerFrame = 2, MaxLiveSets = 4;
        public const int CloudMaxCount = 32;              // VFX.m_MaxCount of each cloud EffectPrefab (our own budget, not vanilla's 128)

        /// <summary>The vanilla VFX graphs a cloud may use (EffectPrefab names, base game) and each one's base scale. Index 0 is the
        /// default; the others stay registered for the look test's A/B (bridge `hazard cloud graph=`). Base scales are first guesses: the
        /// collapse dust's cells are scale 0.05 per meter of cell (BuildingInitializeSystem.cs:401-419), so 1.5 is a ~30 m billow.</summary>
        public static readonly string[] Graphs = { "BuildingCollapseVFX", "WaterVaporHugeVFX", "DustcloudVFX" };
        public static readonly float[] GraphBaseScale = { 1.5f, 0.6f, 1.2f };

        /// <summary>Plan length (m) of a polyline (x, z; y ignored). NaN-safe: a non-finite segment counts 0.</summary>
        public static float PathLength(float3[] path)
        {
            if (path == null)
                return 0f;
            float l = 0f;
            for (int i = 1; i < path.Length; i++)
            {
                float d = math.distance(path[i - 1].xz, path[i].xz);
                if (math.isfinite(d))
                    l += d;
            }
            return l;
        }

        public static int PointCount(float pathM) =>
            !(pathM > 0f) ? MinPoints : math.clamp(1 + (int)math.ceil(pathM / PointSpacingM), MinPoints, MaxPoints);

        public static float StaggerS(float pathM) => math.clamp((math.isfinite(pathM) ? pathM : 0f) / StaggerSpeedMps, StaggerMinS, StaggerMaxS);

        public static float LifeS(float pathM) =>
            math.clamp(LifeBaseS + (math.isfinite(pathM) ? math.max(0f, pathM) : 0f) / LifeGrowthM, LifeMinS, LifeMaxS);

        /// <summary>The base scale of graph <paramref name="graph"/> (an index into Graphs; out of range = the default's).</summary>
        public static float BaseScale(int graph) => GraphBaseScale[graph >= 0 && graph < GraphBaseScale.Length ? graph : 0];

        /// <summary>The admission of one slide's cloud, in this order: options, readiness, path, the trail's live set, the frame cap, the
        /// live cap.</summary>
        public static CloudAdmit Admit(bool hazardsOn, bool avalanchesOn, bool ready, float pathM, bool trailHasLive, int setsThisFrame,
                                       int liveSets)
        {
            if (!hazardsOn || !avalanchesOn)
                return CloudAdmit.OptionsOff;
            if (!ready)
                return CloudAdmit.NotReady;
            if (!(pathM >= MinPathM))
                return CloudAdmit.NoPath;
            if (trailHasLive)
                return CloudAdmit.TrailLive;
            if (setsThisFrame >= MaxSetsPerFrame)
                return CloudAdmit.FrameCap;
            if (liveSets >= MaxLiveSets)
                return CloudAdmit.LiveCap;
            return CloudAdmit.Yes;
        }

        /// <summary>The cloud's points along <paramref name="path"/> (start zone first, runout end last): PointCount points evenly spaced
        /// by plan length, the stagger and life in simulation frames, the rumble on the point nearest the middle. Empty when the path is
        /// shorter than MinPathM.</summary>
        public static CloudPoint[] Plan(float3[] path)
        {
            float l = PathLength(path);
            if (!(l >= MinPathM))
                return Array.Empty<CloudPoint>();
            int n = PointCount(l);
            int stagger = (int)math.round(StaggerS(l) * FramesPerSecond);
            int life = (int)math.round(LifeS(l) * FramesPerSecond);
            var pts = new CloudPoint[n];
            int mid = n / 2;   // n >= 3: the middle point (the lower of the two middles for an even n)
            for (int i = 0; i < n; i++)
            {
                float f = i / (float)(n - 1);
                At(path, l * f, out float3 pos, out float2 dir);
                pts[i] = new CloudPoint
                {
                    Position = pos,
                    YawRad = math.lengthsq(dir) > 1e-6f ? math.atan2(dir.x, dir.y) : 0f,
                    DelayFrames = (int)math.round(stagger * f),
                    LifeFrames = life,
                    Rumble = i == mid,
                };
            }
            return pts;
        }

        /// <summary>The point at plan arc length <paramref name="s"/> along the polyline (height interpolated) and the unit plan direction
        /// of its segment.</summary>
        public static void At(float3[] path, float s, out float3 pos, out float2 dir)
        {
            pos = path[0];
            dir = float2.zero;
            float acc = 0f;
            for (int i = 1; i < path.Length; i++)
            {
                float d = math.distance(path[i - 1].xz, path[i].xz);
                if (!(d > 0f) || !math.isfinite(d))
                    continue;
                dir = (path[i].xz - path[i - 1].xz) / d;
                if (acc + d >= s || i == path.Length - 1)
                {
                    float t = math.saturate((s - acc) / d);
                    pos = math.lerp(path[i - 1], path[i], t);
                    return;
                }
                acc += d;
            }
            pos = path[path.Length - 1];
        }
    }
}
