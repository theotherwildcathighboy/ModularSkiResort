// The avalanche moment: a short powder-cloud burst along the slide path when a slide releases.
// Pure file (System + Unity.Mathematics), linked into tests/ResortBatch (AV-C1..AV-C8). Main thread callers only (managed arrays).
// The system that applies it is SkiAvalancheCloudSystem (engine notes: EngineNotes/SkiAvalancheCloudSystem.md).
//
//   Path      the slide path in plan: the start zone (the spine at SteepFromM) and the runout polyline (SteepToM down to the runout end),
//             with terrain heights. Its plan length L drives every size below.
//   Points    PointCount = 1 + ceil(L / PointSpacingM), clamped to [MinPoints 3, MaxPoints 6], evenly spaced from the start zone (fraction
//             0) to the runout end (fraction 1). Sizes 4 and 5 take more (BigPointCount), and show from farther away (BigReachM).
//   Timing    in simulation frames (60 a game second: SimulationSystem.cs:238). The VFX clock is the simulation clock too (VFXSystem.cs:268
//             playRate = frameDelta / (60 x dt)), so the burst keeps its shape at 8x and freezes with the game when paused.
//             Stagger: point i starts i / (n - 1) x StaggerS after the release, StaggerS = L / StaggerSpeedMps clamped to [2, 10] s: the
//             cloud's front runs downhill at about 30 m/s (a real powder avalanche runs 20-60 m/s; faster than that, the stagger collapses and the cloud
//             stands everywhere at once). Life: the point at the start zone burns LifeTopS = 5 s, the one at the runout end
//             LifeS = 5 + L / LifeGrowthM clamped to [9, 15] s, the others in between: the cloud clears from the top and
//             settles over the runout, where the debris then rises (AvalancheLookRules.Motion reads StaggerS as the front's run).
//             A set lives at most StaggerMaxS + LifeMaxS = 25 s.
//   Graph     one vanilla VFX graph, WaterVaporHugeVFX (the only white cloud that
//             reads at the hub camera distance of about 400 m). BuildingCollapseVFX and DustcloudVFX (brown puffs) were removed.
//   Scale     the graph's base scale, fixed on the carrier prefab (an instance reads its row once). The slide size drives the point
//             count, the stagger and the life instead. The bridge can multiply the base scale for a look test (SetScaleMul).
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
        NoPath = 3,       // no slide path, or one under MinCloudM (a short path piles the points into one ball)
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
        public const float CloudPathM = 150f, MinCloudM = 100f;   // the path is extended to CloudPathM where the trail goes on; under MinCloudM no cloud
        public const float StaggerSpeedMps = 30f, StaggerMinS = 2f, StaggerMaxS = 10f;   // The front's speed: about 30 m/s
        public const float LifeBaseS = 5f, LifeGrowthM = 40f, LifeMinS = 9f, LifeMaxS = 15f;   // The runout end's life
        public const float LifeTopS = 5f;   // The start zone's life
        public const int MaxSetsPerFrame = 2, MaxLiveSets = 4;
        public const int CloudMaxCount = 36;              // VFX.m_MaxCount of each cloud EffectPrefab (our own budget, not vanilla's 128)
        public const float MouthLeadS = 1f;               // a cannon's shot: the puff at the mouth, and the slide this much later

        // ---- the large slides (AvalancheSizeRules.Large on): more points, seen from farther away
        public const float CloudWidthM = 45f;             // one point's cloud after 5 s, estimated from a photo of points 66 m apart
        public const float BigSpacingShare = 0.75f;       // a point every so much of the slide's width
        public const int MaxBigPoints = CloudMaxCount - MaxLiveSets - (MaxLiveSets - 1) * MaxPoints;   // 14: every other live set at MaxPoints, and a mouth's puff in each
        /// <summary>The size (m) the game takes a large slide's point for when it decides whether the camera is near enough. The switch-off
        /// distance grows with it; a point counts as 1 m without it (AvalancheCloudAsset.SetReach).</summary>
        public const float BigReachM = 6f;

        /// <summary>The vanilla VFX graph of the cloud (an EffectPrefab name, base game: FactoryBig's steam) and its base scale. A look test
        /// (day and night, about 400 m side-on) showed it as a clear white powder cloud at this scale. The other candidates
        /// (BuildingCollapseVFX, DustcloudVFX) read as brown dirt and are not used.</summary>
        public const string Graph = "WaterVaporHugeVFX";
        public const float BaseScale = 0.6f;

        // ---- the rumble (AvalancheCloudAsset): our clip has no rise of its own, the game fades it in
        public const float RumbleRiseS = 1f;

        /// <summary>The pitch of a slide's rumble, deeper for a larger one: 1.12 for size 1, 1 for size 3, 0.88 for size 5.</summary>
        public static float RumblePitch(byte size) =>
            1f + 0.06f * (AvalancheSizeRules.Legacy - math.clamp((int)size, AvalancheSizeRules.Min, AvalancheSizeRules.Max));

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

        /// <summary>The width (m) the points of a large slide's cloud follow, or 0 for the sizes below AvalancheSizeRules.Large.</summary>
        public static float BigWidthM(byte size, float halfWidthM) =>
            size >= AvalancheSizeRules.Large && halfWidthM > 0f ? 2f * halfWidthM : 0f;

        /// <summary>The points of a large slide: one every BigSpacingShare of its width, never closer than one cloud is wide and never fewer
        /// than PointCount.</summary>
        public static int BigPointCount(float pathM, float widthM)
        {
            int n = PointCount(pathM);
            if (!(widthM > 0f) || !(pathM > 0f))
                return n;
            float step = math.clamp(BigSpacingShare * widthM, CloudWidthM, PointSpacingM);
            return math.clamp(1 + (int)math.ceil(pathM / step), n, MaxBigPoints);
        }

        public static float StaggerS(float pathM) => math.clamp((math.isfinite(pathM) ? pathM : 0f) / StaggerSpeedMps, StaggerMinS, StaggerMaxS);

        public static float LifeS(float pathM) =>
            math.clamp(LifeBaseS + (math.isfinite(pathM) ? math.max(0f, pathM) : 0f) / LifeGrowthM, LifeMinS, LifeMaxS);

        /// <summary>The life (s) of the point at fraction <paramref name="f"/> of the path (0 the start zone, 1 the runout end).</summary>
        public static float LifeAt(float pathM, float f) => math.lerp(LifeTopS, LifeS(pathM), math.saturate(f));

        // ---- the pace: a computer or a city too slow for the normal speed would stretch the slide's story (16 s) to over a minute
        public const float PaceMin = 0.2f, PaceFull = 0.9f;   // slower counts as PaceMin; from PaceFull on the pace is 1

        /// <summary>The share of the normal speed the city really runs at, 0.2 to 1: a slide's look takes so much of its simulation frames.
        /// <paramref name="smoothSpeed"/> is SimulationSystem.smoothSpeed: game seconds per real second, so it holds the speed the player
        /// picked too. Speed 3 in a fast city is 3 and gives 1. A slow motion the player picked (under 1) is divided out. Paused: 1.</summary>
        public static float Pace(float smoothSpeed, float selectedSpeed)
        {
            float rate = smoothSpeed / math.min(1f, selectedSpeed);
            return !(selectedSpeed > 0f) || !(smoothSpeed > 0f) || !(rate < PaceFull) ? 1f : math.max(PaceMin, rate);
        }

        /// <summary>The story's second <paramref name="frames"/> simulation frames after the release, at the slide's pace.</summary>
        public static float StoryS(int frames, float pace) => frames / (FramesPerSecond * pace);

        /// <summary>The simulation frames from a cannon's shot to its slide, at the slide's pace.</summary>
        public static int MouthLead(float pace) => (int)math.round(MouthLeadS * FramesPerSecond * pace);

        /// <summary>The admission of one slide's cloud, in this order: options, readiness, path, the trail's live set, the frame cap, the
        /// live cap.</summary>
        public static CloudAdmit Admit(bool hazardsOn, bool avalanchesOn, bool ready, float pathM, bool trailHasLive, int setsThisFrame,
                                       int liveSets)
        {
            if (!hazardsOn || !avalanchesOn)
                return CloudAdmit.OptionsOff;
            if (!ready)
                return CloudAdmit.NotReady;
            if (!(pathM >= MinCloudM))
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
        /// shorter than MinPathM. <paramref name="bigWidthM"/>: BigWidthM, or 0 for the plain count.
        /// <paramref name="pace"/>: Pace, the share of the frames the delays and lives take.</summary>
        public static CloudPoint[] Plan(float3[] path, float bigWidthM = 0f, float pace = 1f)
        {
            float l = PathLength(path);
            if (!(l >= MinPathM))
                return Array.Empty<CloudPoint>();
            int n = BigPointCount(l, bigWidthM);
            float second = FramesPerSecond * pace, stagger = StaggerS(l) * second;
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
                    LifeFrames = (int)math.round(LifeAt(l, f) * second),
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

        // ---- the controlled release's path : the cloud follows the spine, never a chord to a stray point
        public const float ControlPathToleranceM = 3f;   // every path point lies within this of the spine
        public const float ControlRiseToleranceM = 1f;   // the path may rise at most this between two points (terrain noise)
        public const float HopRiseM = 4f, HopLengthM = 30f;   // a bump the cloud passes: at most this high, lower ground at most this far past its top

        /// <summary>The arc lengths (m) of a controlled release's cloud path: the start zone's top (<paramref name="zoneFromM"/>, clamped to
        /// at most <paramref name="fromM"/>), then every <paramref name="stepM"/> down the spine, ending exactly at <paramref name="toM"/>.
        /// Strictly increasing; read each point ON the spine (TrailRules.PointAt) so the cloud never runs along a chord to an off-spine point.</summary>
        public static float[] ControlPathArcs(float zoneFromM, float fromM, float toM, float stepM)
        {
            var arcs = new System.Collections.Generic.List<float>();
            if (!(toM > fromM) || !(stepM > 0f))
                return arcs.ToArray();
            float top = math.min(zoneFromM, fromM);
            arcs.Add(top);
            for (float at = top + stepM; at < toM - 0.5f * stepM; at += stepM)
                if (at > top)
                    arcs.Add(at);
            arcs.Add(toM);
            return arcs.ToArray();
        }

        // ---- the fall line: a real avalanche runs down the steepest descent of the terrain, not along the trail
        public const float FallStepM = 15f;            // one step of the descent
        public const float FallProbeM = 4f;            // half-width of the central difference for the gradient
        public const float FallMinSlopeDeg = 8f;       // the slope under which the cloud stops (the runout angle: it spreads and dies)

        /// <summary>The steepest descent of the terrain from <paramref name="start"/>: a polyline (first point = start) of steps of
        /// <paramref name="stepM"/> along the downhill direction of the height gradient, at most <paramref name="lengthM"/> of plan length. It stops
        /// when the slope falls under <see cref="FallMinSlopeDeg"/>, or when the next point would rise more than <see cref="ControlRiseToleranceM"/>.</summary>
        public static float2[] FallLine(float2 start, Func<float2, float> height, float lengthM, float stepM)
        {
            var pts = new System.Collections.Generic.List<float2> { start };
            if (height == null || !(lengthM > 0f) || !(stepM > 0f))
                return pts.ToArray();
            float minSlope = math.tan(math.radians(FallMinSlopeDeg));
            float2 p = start;
            float run = 0f;
            while (run < lengthM - 0.01f && pts.Count < 256)
            {
                if (!Gradient(p, height, out float2 down, out float slope) || slope < minSlope)
                    break;
                float step = math.min(stepM, lengthM - run);
                float2 q = p + down * step;
                if (height(q) - height(p) > ControlRiseToleranceM)
                    break;
                pts.Add(q);
                p = q;
                run += step;
            }
            return pts.ToArray();
        }

        /// <summary>The plan points at terrain height.</summary>
        public static float3[] Lift(float2[] pts, Func<float2, float> height)
        {
            var r = new float3[pts.Length];
            for (int i = 0; i < pts.Length; i++)
                r[i] = new float3(pts[i].x, height(pts[i]), pts[i].y);
            return r;
        }

        /// <summary>The unit plan direction of steepest descent at <paramref name="p"/> and the slope (rise over run). False on a flat or invalid read.</summary>
        public static bool Gradient(float2 p, Func<float2, float> height, out float2 down, out float slope)
        {
            float e = FallProbeM;
            float gx = (height(p + new float2(e, 0f)) - height(p - new float2(e, 0f))) / (2f * e);
            float gz = (height(p + new float2(0f, e)) - height(p - new float2(0f, e))) / (2f * e);
            slope = math.sqrt(gx * gx + gz * gz);
            down = float2.zero;
            if (!(slope > 1e-4f) || !math.isfinite(slope))
                return false;
            down = new float2(-gx, -gz) / slope;
            return true;
        }

        /// <summary>Whether a cloud path follows the fall line: every segment's direction within <paramref name="tolDeg"/> of the descent
        /// direction at its midpoint, and no segment rising. A path along a traversing trail fails it.</summary>
        public static bool PathFollowsFallLine(float2[] path, Func<float2, float> height, float tolDeg)
        {
            if (path == null || path.Length < 2 || height == null)
                return false;
            float cos = math.cos(math.radians(tolDeg));
            for (int i = 1; i < path.Length; i++)
            {
                float2 seg = path[i] - path[i - 1];
                float len = math.length(seg);
                if (!(len > 0f) || !Gradient(0.5f * (path[i] + path[i - 1]), height, out float2 down, out _))
                    return false;
                if (math.dot(seg / len, down) < cos || height(path[i]) - height(path[i - 1]) > ControlRiseToleranceM)
                    return false;
            }
            return true;
        }

        // ---- the cloud's own wind: the vanilla steam graph drifts its particles with the wind texture VFXSystem hands every graph each
        // frame (VFXSystem.cs:274, 1.7.0f1). With the city's wind the cloud blew across the slope whatever its path was (measured: wind
        // (-1, 0) / (+1, 0) moved the cloud about 35 m to either side within 9 s; a city whose wind map is NaN showed no cloud at all). The
        // cloud's graph gets this field instead: around each live cloud the wind blows down that cloud's path, elsewhere it is calm.
        public const int WindTextureSize = 64;    // WindSystem.kTextureSize (WindSystem.cs:43): the wind map is 64 x 64 cells
        public const int WindMapSize = 14336;     // CellMapSystem.kMapSize (CellMapSystem.cs:100): a cell is 224 m
        public const int WindPadCells = 2;        // cells on each side of a path point's cell that carry its wind (the graph samples between cells)
        public const float DriftWind = 1.5f;      // the field's strength in wind-map units (the city default (0.275, 0.275) is 0.39 long)

        /// <summary>The unit plan direction from the path's first point to its last, or zero when that is under MinPathM or the end is higher
        /// than the start (a cloud never drifts uphill).</summary>
        public static float2 DownhillDir(float3[] path)
        {
            if (path == null || path.Length < 2)
                return float2.zero;
            float3 a = path[0], b = path[path.Length - 1];
            float2 d = b.xz - a.xz;
            float l = math.length(d);
            if (!(l >= MinPathM) || !math.isfinite(l) || b.y > a.y + ControlRiseToleranceM)
                return float2.zero;
            return d / l;
        }

        /// <summary>The wind map cell of a plan point, clamped to the map (CellMapSystem.GetCell, CellMapSystem.cs:203-211).</summary>
        public static int2 WindCell(float2 xz) =>
            math.clamp((int2)math.floor((0.5f + xz / WindMapSize) * WindTextureSize), 0, WindTextureSize - 1);

        /// <summary>The cloud graph's wind field: WindTextureSize x WindTextureSize cells in the wind texture's layout (index cell.x +
        /// size x cell.y, WindTextureSystem.cs:23), calm (zero) everywhere but around each path's points, where it blows down that path at
        /// <paramref name="strength"/>. A later path wins a shared cell. Non-finite points are skipped.</summary>
        public static float2[] WindField(System.Collections.Generic.IReadOnlyList<float3[]> paths, float strength)
        {
            var field = new float2[WindTextureSize * WindTextureSize];
            if (paths == null)
                return field;
            foreach (float3[] path in paths)
            {
                float2 w = DownhillDir(path) * strength;
                if (path == null || math.lengthsq(w) <= 0f)
                    continue;
                foreach (float3 p in path)
                {
                    if (!math.all(math.isfinite(p.xz)))
                        continue;
                    int2 c = WindCell(p.xz);
                    for (int y = math.max(0, c.y - WindPadCells); y <= math.min(WindTextureSize - 1, c.y + WindPadCells); y++)
                        for (int x = math.max(0, c.x - WindPadCells); x <= math.min(WindTextureSize - 1, c.x + WindPadCells); x++)
                            field[x + WindTextureSize * y] = w;
                }
            }
            return field;
        }

        /// <summary>The field at a plan point, read as WindSystem.GetWind reads the city's map (WindSystem.cs:69-78: bilinear from the
        /// point's cell toward the next one).</summary>
        public static float2 SampleWind(float2[] field, float2 xz)
        {
            int n = WindTextureSize;
            float2 cc = (0.5f + xz / WindMapSize) * n;
            int2 c = math.clamp((int2)math.floor(cc), 0, n - 1);
            int x1 = math.min(n - 1, c.x + 1), y1 = math.min(n - 1, c.y + 1);
            float tx = cc.x - c.x, ty = cc.y - c.y;
            return math.lerp(math.lerp(field[c.x + n * c.y], field[x1 + n * c.y], tx), math.lerp(field[c.x + n * y1], field[x1 + n * y1], tx), ty);
        }

        /// <summary>Whether the drift a field gives every point of a cloud path runs down that path: within <paramref name="tolDeg"/> of
        /// DownhillDir and at least half of <paramref name="minStrength"/> long. A cross-slope city wind fails it.</summary>
        public static bool DriftFollowsPath(float2[] field, float3[] path, float tolDeg, float minStrength)
        {
            float2 down = DownhillDir(path);
            if (field == null || math.lengthsq(down) <= 0f)
                return false;
            float cos = math.cos(math.radians(tolDeg));
            foreach (float3 p in path)
            {
                float2 w = SampleWind(field, p.xz);
                float l = math.length(w);
                if (!(l >= 0.5f * minStrength) || math.dot(w / l, down) < cos)
                    return false;
            }
            return true;
        }

        /// <summary>How many leading path points to keep: the path ends before the first point that rises more than
        /// <paramref name="tolM"/> above the one before it (at least 2 when there are 2). A bump does not end it: at most HopRiseM over
        /// the ground before it, and the ground is back at that height at most HopLengthM past the bump's highest point. The points lie
        /// <paramref name="stepM"/> apart (0: no bump passes).</summary>
        public static int KeepWhileDownhill(float[] heights, float tolM, float stepM = 0f)
        {
            if (heights == null || heights.Length < 3)
                return heights == null ? 0 : heights.Length;
            for (int i = 1; i < heights.Length; i++)
                if (heights[i] - heights[i - 1] > tolM)
                {
                    int down = PastBump(heights, i, stepM);
                    if (down < 0)
                        return math.max(2, i);
                    i = down;
                }
            return heights.Length;
        }

        /// <summary>The first point past the bump that starts at point <paramref name="i"/> with ground no higher than before it, or -1
        /// when the rise is no bump (KeepWhileDownhill).</summary>
        private static int PastBump(float[] heights, int i, float stepM)
        {
            if (!(stepM > 0f))
                return -1;
            float before = heights[i - 1];
            int top = i;
            for (int k = i; k < heights.Length; k++)
            {
                if (heights[k] > heights[top])
                    top = k;
                if (!(heights[k] - before <= HopRiseM) || (k - top) * stepM > HopLengthM)
                    return -1;
                if (heights[k] <= before)
                    return k;
            }
            return -1;
        }

        /// <summary>The arc (m) a cloud path runs to: the slide's toe, or CloudPathM past the crown where the trail goes on that far.</summary>
        public static float CloudToM(float crownM, float toM, float trailEndM) => math.max(toM, math.min(crownM + CloudPathM, trailEndM));

        /// <summary>Whether a cloud path is a valid run down a spine: every point within <paramref name="tolM"/> of the polyline
        /// <paramref name="spine"/>, the points' distances along it rising, and the heights not rising by more than <paramref name="riseTolM"/>.
        /// A start point off the spine fails it.</summary>
        public static bool PathFollowsSpine(float2[] path, float[] heights, float2[] spine, float tolM, float riseTolM)
        {
            if (path == null || spine == null || spine.Length < 2 || path.Length < 2 || heights == null || heights.Length != path.Length)
                return false;
            float last = -1f;
            for (int i = 0; i < path.Length; i++)
            {
                float best = float.MaxValue, along = 0f, acc = 0f;
                for (int k = 0; k + 1 < spine.Length; k++)
                {
                    float2 a = spine[k], b = spine[k + 1], ab = b - a;
                    float len = math.length(ab);
                    float t = len > 1e-6f ? math.saturate(math.dot(path[i] - a, ab) / (len * len)) : 0f;
                    float d = math.length(path[i] - (a + ab * t));
                    if (d < best)
                    {
                        best = d;
                        along = acc + t * len;
                    }
                    acc += len;
                }
                if (best > tolM || along <= last)
                    return false;
                if (i > 0 && heights[i] - heights[i - 1] > riseTolM)
                    return false;
                last = along;
            }
            return true;
        }
    }
}
