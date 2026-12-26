// Avalanches in the world: daytime slides that hurt skiers (vanilla injury + ambulance), debris on roads (vanilla lane wear, a vanilla plow
// clears it), the resort cut off, the snow shed. The rules per effect are in the engine note.
// Pure file (System + Unity.Mathematics + AvalancheRules + SkiDayRules + HazardSlideRules + SnowShedRules), linked into tests/ResortBatch
// (AV-D1..AV-D12). Main thread callers only (managed arrays). It calls no custody API (gate HAZARDCUSTODY: the name matches Hazard*).
// Engine notes: EngineNotes/HazardWorldRules.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why a trail rolls or does not roll for a daytime slide at this pass (HazardWorldRules.DayGate).</summary>
    public enum DaySlideGate : byte
    {
        SwitchOff = 0,     // "Mountain hazards" or "Avalanches" off
        InjuriesOff = 1,   // "Avalanches can injure people" off: no daytime slide
        DisastersOff = 2,  // the city's Natural disasters off
        Covered = 3,       // patrolled: never slides by day
        NotNow = 4,        // outside the lift hours (the passes 09:00..16:00)
        Closed = 5,        // the player closed it or a hazard closes it: nobody skis it
        Debris = 6,        // debris lies on it already
        Low = 7,           // H under SlideFrom
        Roll = 8,          // roll the hour's dice
    }

    /// <summary>Where a caught skier is brought (HazardWorldRules.CatchHost).</summary>
    public enum CatchSpot : byte { None = 0, Patrol = 1, Base = 2 }

    /// <summary>What the custody core does with a released hurt rider this frame (HazardWorldRules.InjureStep).</summary>
    public enum InjureStep : byte { Wait = 0, Injure = 1, Drop = 2 }

    /// <summary>What a slide does to one road edge (HazardWorldRules.EdgeFate).</summary>
    public enum RoadEdgeFate : byte { Miss = 0, Tunnel = 1, Shed = 2, Debris = 3, Bridge = 4 }

    /// <summary>One edge and the snow it may lie in.</summary>
    internal interface IEdgeSnow
    {
        /// <summary>The snow covers the edge at <paramref name="t"/> (0 to 1).</summary>
        bool Covers(float t);
    }

    public static class HazardWorldRules
    {
        // ---------------------------------------------------------------------------------------------------------------- daytime slides
        /// <summary>The chance share per hourly lift-hour pass at H = 1 (the band 0.40..0.50 gives at most DayHourShare / 6). Tuned on the
        /// fixture climates (ResortBatch AV-D8: about one daytime slide every few seasons on an uncovered steep trail).</summary>
        public const double DayHourShare = 0.10;
        public const double DayFromHour = SkiDayRules.LiftsOpenHour, DayToHour = SkiDayRules.CloseHour;   // 09:00 up to 16:30

        /// <summary>The hour lies in lift hours: 09:00 up to (not including) 16:30.</summary>
        public static bool InLiftHours(double hourOfDay) => hourOfDay >= DayFromHour && hourOfDay < DayToHour;

        /// <summary>An avalanche can injure a skier in this city: every switch it needs is on.</summary>
        public static bool CanInjure(bool hazardsOn, bool avalanchesOn, bool injuriesOn, bool naturalDisasters) => hazardsOn && avalanchesOn && injuriesOn && naturalDisasters;

        /// <summary>The daytime gate, in this order: switches, the injury option, the city's disasters, coverage, lift hours, open, debris,
        /// danger.</summary>
        public static DaySlideGate DayGate(bool hazardsOn, bool avalanchesOn, bool injuriesOn, bool naturalDisasters, bool covered,
                                           double hourOfDay, bool trailOpen, bool debrisNow, double h)
        {
            if (!hazardsOn || !avalanchesOn)
                return DaySlideGate.SwitchOff;
            if (!injuriesOn)
                return DaySlideGate.InjuriesOff;
            if (!naturalDisasters)
                return DaySlideGate.DisastersOff;
            if (covered)
                return DaySlideGate.Covered;
            if (!InLiftHours(hourOfDay))
                return DaySlideGate.NotNow;
            if (!trailOpen)
                return DaySlideGate.Closed;
            if (debrisNow)
                return DaySlideGate.Debris;
            if (!(h >= HazardSlideRules.SlideFrom))
                return DaySlideGate.Low;
            return DaySlideGate.Roll;
        }

        /// <summary>The chance of a daytime slide at one hourly pass: DayHourShare x (H - 0.40) / 0.60, clamped. NaN gives 0. The frequency
        /// option is in H only (as the morning roll).</summary>
        public static double DayChance(double h)
        {
            if (!(h >= HazardSlideRules.SlideFrom))
                return 0.0;
            double c = DayHourShare * math.saturate((h - HazardSlideRules.SlideFrom) / HazardSlideRules.SlideSpan);
            return math.isfinite(c) ? math.saturate(c) : 0.0;
        }

        /// <summary>The hour's dice in [0, 1) from saved facts (the trail's top in cm, the day key, the hour 0..23): its own salt, so it
        /// never equals the morning dice.</summary>
        public static double DayDice(int topXCm, int topZCm, int dayKey, int hour)
        {
            uint x = HazardSlideRules.Fmix32(math.hash(new int4(topXCm, topZCm, dayKey * 32 + (hour & 31), 0x0DA7)));
            return x / 4294967296.0;
        }

        /// <summary>The skier-trigger weight per skier on or above the start zone, and the most skiers counted.</summary>
        public const double SkierWeightPer = 0.5;
        public const int SkierWeightCap = 4;
        /// <summary>A skier counts as on or above the start zone when its carrier stands at most this far below the zone's lower end (m).</summary>
        public const float SkierZoneBelowM = 2f;

        /// <summary>The skier-trigger weight: 1 + SkierWeightPer x min(skiers on or above the start zone, SkierWeightCap). Negative reads 0.</summary>
        public static double SkierWeight(int skiersAbove) => 1.0 + SkierWeightPer * math.clamp(skiersAbove, 0, SkierWeightCap);

        /// <summary>The weighted daytime chance: DayChance(H) x SkierWeight, at most 1.</summary>
        public static double DayChance(double h, int skiersAbove) => math.saturate(DayChance(h) * SkierWeight(skiersAbove));

        /// <summary>A carrier at height <paramref name="y"/> is on or above a start zone whose lower end lies at <paramref name="zoneBottomY"/>.</summary>
        public static bool OnOrAboveStartZone(float y, float zoneBottomY) => y >= zoneBottomY - SkierZoneBelowM;

        /// <summary>A daytime slide happens at this pass: the hour's dice under the weighted chance.</summary>
        public static bool DaySlides(double h, int skiersAbove, int topXCm, int topZCm, int dayKey, int hour) =>
            DayDice(topXCm, topZCm, dayKey, hour) < DayChance(h, skiersAbove);

        // ---------------------------------------------------------------------------------------------------------------- the forest anchor
        public const float AnchorEdgeM = 10f;          // the zone reaches this far past the trail's edge
        public const float AnchorFromPerHa = 28f;      // open glade (glade level 4): no anchor
        public const float AnchorFullPerHa = 100f;     // forest (glade level 7): the full anchor
        public const float AnchorMax = 0.6f;           // the full anchor takes 60 % off the terrain term

        /// <summary>The plan area of the start zone (a segment of <paramref name="lengthM"/> widened by <paramref name="halfWidthM"/>: a
        /// stadium), m2. Never under 1.</summary>
        public static float StartZoneAreaM2(float lengthM, float halfWidthM)
        {
            float l = math.isfinite(lengthM) ? math.max(0f, lengthM) : 0f, w = math.isfinite(halfWidthM) ? math.max(0f, halfWidthM) : 0f;
            return math.max(1f, 2f * w * l + math.PI * w * w);
        }

        /// <summary>Trees per hectare: <paramref name="trees"/> over <paramref name="areaM2"/>.</summary>
        public static float TreesPerHa(int trees, float areaM2) => math.max(0, trees) * 10000f / math.max(1f, areaM2);

        /// <summary>The anchor factor on the terrain term: 1 - AnchorMax x saturate((perHa - 28) / (100 - 28)). NaN gives 1 (no anchor).</summary>
        public static float AnchorFactor(float treesPerHa)
        {
            if (!(treesPerHa > AnchorFromPerHa))
                return 1f;
            return 1f - AnchorMax * math.saturate((treesPerHa - AnchorFromPerHa) / (AnchorFullPerHa - AnchorFromPerHa));
        }

        /// <summary>A point lies in the start zone: within <paramref name="halfWidthM"/> of the segment a..b.</summary>
        public static bool InStartZone(float2 a, float2 b, float halfWidthM, float2 p)
        {
            float2 ab = b - a;
            float len2 = math.lengthsq(ab);
            float t = len2 > 1e-6f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.distancesq(p, a + t * ab) <= halfWidthM * halfWidthM;
        }

        // ---------------------------------------------------------------------------------------------------------------- the caught skiers
        public const int MaxHurtPerSlide = 2;          // at most 2 hurt a slide
        public const int MaxHurtWithPatrol = 1;        // a patrol building in the area digs the others out

        /// <summary>The most skiers a slide may hurt: 2, or 1 with an active patrol building in the trail's ski area.</summary>
        public static int CatchCap(bool patrolActive) => patrolActive ? MaxHurtWithPatrol : MaxHurtPerSlide;

        /// <summary>Where a caught skier is brought: the patrol building, else the bottom lift's base station; None = not caught (never a
        /// release mid-slope).</summary>
        public static CatchSpot CatchHost(bool patrolLive, bool baseLive) => patrolLive ? CatchSpot.Patrol : baseLive ? CatchSpot.Base : CatchSpot.None;

        /// <summary>The caught skiers among <paramref name="n"/> skiers on the trail: those whose squared distance to the runout's center
        /// line is within <paramref name="halfWidthM"/>, nearest first (ties by <paramref name="key"/>, then index), at most
        /// <paramref name="cap"/>. Returns their indices in that order.</summary>
        public static int[] PickCaught(float[] dist2, uint[] key, int n, float halfWidthM, int cap)
        {
            float r2 = math.max(0f, halfWidthM) * math.max(0f, halfWidthM);
            int inside = 0;
            var idx = new int[n];
            for (int i = 0; i < n; i++)
                if (dist2[i] <= r2)
                    idx[inside++] = i;
            System.Array.Sort(idx, 0, inside, System.Collections.Generic.Comparer<int>.Create((a, b) =>
            {
                int c = dist2[a].CompareTo(dist2[b]);
                if (c != 0)
                    return c;
                c = key[a].CompareTo(key[b]);
                return c != 0 ? c : a.CompareTo(b);
            }));
            int k = math.clamp(cap, 0, inside);
            var r = new int[k];
            System.Array.Copy(idx, r, k);
            return r;
        }

        // ---------------------------------------------------------------------------------------------------------------- the injury
        /// <summary>Frames a released hurt rider may take to leave every vehicle and custody table before the injury is dropped (a creature
        /// the game removed, a rider someone else took). 600 frames = 10 s at 1x.</summary>
        public const int InjureWithinFrames = 600;

        /// <summary>Release first, injure after (the custody order): Injure only in a LATER frame than the release, once the creature still
        /// exists, sits in no vehicle, is in no custody table and has no health problem yet. Drop when it is gone, already hurt or the wait
        /// ran out.</summary>
        public static InjureStep Injure(bool exists, bool inVehicle, bool inCustody, bool hasHealthProblem, uint releasedAt, uint now)
        {
            if (!exists || hasHealthProblem)
                return InjureStep.Drop;
            int age = (int)(now - releasedAt);
            if (age > InjureWithinFrames)
                return InjureStep.Drop;
            if (age < 1 || inVehicle || inCustody)
                return InjureStep.Wait;
            return InjureStep.Injure;
        }

        /// <summary>The vanilla flags of an avalanche injury: Injured | RequireTransport (Game.Citizens.HealthProblemFlags 4 | 8): the walker
        /// waits and HealthProblemSystem files the ambulance request. Mirrored here so the host test needs no Game.dll.</summary>
        public const byte InjuryFlags = 4 | 8;

        // ---------------------------------------------------------------------------------------------------------------- roads
        public const float DebrisWear = 10f;       // vanilla's wear cap (NetDeteriorationSystem.cs:46): cars at 50 %
        public const float ClearedWear = 2.5f;     // under it vanilla's slowdown is 0 (VehicleUtils.cs:646)
        public const double RoadFallbackHours = 24.0;
        public const int EdgeSamples = 9;          // curve samples per road edge (t = 0, 1/8, ..., 1)
        public const float CrossStepM = 3f;        // the search between two samples; the narrowest snow is 8 m wide
        /// <summary>Vanilla's drive-speed factor of a lane at this wear (VehicleUtils.ModifyDriveSpeed, 1.7.0f1 :644-648): 1 - s^2 x 0.5,
        /// s = saturate((wear - 2.5) x 2 / 15). Mirrored for the host test and the log.</summary>
        public static float SpeedFactor(float wear)
        {
            float s = math.saturate((wear - 2.5f) * (2f / 15f));
            return 1f - s * s * 0.5f;
        }

        /// <summary>The wear a slide leaves on a car lane: the higher of its wear and DebrisWear (never lower a worn lane).</summary>
        public static float WearAfterSlide(float wear) => math.isfinite(wear) ? math.max(wear, DebrisWear) : DebrisWear;

        /// <summary>The road is clear again: the highest car-lane wear is under ClearedWear.</summary>
        public static bool Cleared(float maxWear) => !(maxWear >= ClearedWear);

        /// <summary>The fallback puts back the wear the lane had before the slide, never more than it has now (a crew that came meanwhile).</summary>
        public static float WearAfterFallback(float wearNow, float wearBefore) =>
            math.isfinite(wearBefore) ? math.min(math.isfinite(wearNow) ? wearNow : wearBefore, math.max(0f, wearBefore)) : 0f;

        /// <summary>A road edge in a slide: a tunnel is never hit; with no curve sample in the snow it is a miss; when every sample in the
        /// snow is either under a snow shed or a bridge sample (Bridged) it is spared: by the shed when any sample needed the shed,
        /// else as a bridge; any sample left on the ground: debris.</summary>
        public static RoadEdgeFate EdgeFate(bool tunnel, int samplesIn, int samplesUnderShed, int samplesBridged)
        {
            if (samplesIn <= 0)
                return RoadEdgeFate.Miss;
            if (tunnel)
                return RoadEdgeFate.Tunnel;
            if (math.max(0, samplesUnderShed) + math.max(0, samplesBridged) < samplesIn)
                return RoadEdgeFate.Debris;
            return samplesUnderShed > 0 ? RoadEdgeFate.Shed : RoadEdgeFate.Bridge;
        }

        // ---- bridges (debris and sheds use height honestly) ---------------------
        /// <summary>A host sample (road, track, path) more than this over the terrain under it is a bridge deck: a slide of size 1 to 3 runs under
        /// it and leaves no debris there (sizes 4 and 5: ClearanceM). The deposit is at most AvalancheLookRules.PileMaxM 3.5 m of mound plus BlockMaxHeightM 1.0 m of block on
        /// top (4.5 m, at the toe's middle of the largest slide only), under the clearance. 5 m stays: two logged decks with low
        /// samples at 5.1 m are spared, and a deeper pile is a look, not a reason to put debris on more bridges. Vanilla puts a road on retaining walls from its ElevationLimit 4 m and on pillars from 8 m
        /// (NetCompositionHelpers.GetElevationFlags; NetInitializeSystem.cs:934), so a 4 m wall road still gets debris and a small slide spares every
        /// pillar bridge. ResortBatch AV-D6 reads the two look constants from AvalancheLookRules.cs and keeps this over their sum.</summary>
        public const float BridgeClearanceM = 5f;

        /// <summary>The host sample at <paramref name="sampleY"/> lies more than BridgeClearanceM over the terrain under it
        /// (<paramref name="groundY"/>: TerrainUtils.SampleHeight there; NaN while the heightmap is not ready: never a bridge).</summary>
        public static bool Bridged(float sampleY, float groundY) =>
            math.isfinite(groundY) && math.isfinite(sampleY) && sampleY - groundY > BridgeClearanceM;

        /// <summary>The same against another clearance (ClearanceM).</summary>
        public static bool Bridged(float sampleY, float groundY, float clearM) =>
            math.isfinite(groundY) && math.isfinite(sampleY) && sampleY - groundY > clearM;

        /// <summary>A deck this high (m) or lower is hit where a slide of <paramref name="slide"/> still has the size <paramref name="atPlace"/>
        /// (AvalancheAreaRules.SizeAt). A large slide reaches up to AvalancheSizeRules.DeckReachM. Near its start and its very end, where only a
        /// sluff arrives, it has no height, and every smaller slide passes under a bridge.</summary>
        public static float ClearanceM(byte slide, byte atPlace) =>
            AvalancheSizeRules.Harms(atPlace) ? math.max(BridgeClearanceM, AvalancheSizeRules.DeckReachM(slide)) : BridgeClearanceM;

        /// <summary>The bridge rule of the avalanche map for one raised edge, sample by sample: the largest size that hits it. The same verdict as
        /// CountSamples and EdgeFate without a shed, the joint rule included.</summary>
        internal struct DeckTally
        {
            private int m_BodyBridged, m_EndsOnGround;
            private byte m_Body, m_Ends;

            /// <summary>A sample <paramref name="overM"/> over the ground where the slide arrives with the size <paramref name="arrives"/> (0: it does not).</summary>
            public void Add(bool end, byte slide, byte arrives, float overM)
            {
                if (arrives == 0)
                    return;
                if (Bridged(overM, 0f, ClearanceM(slide, arrives)))
                    m_BodyBridged += end ? 0 : 1;
                else if (end)
                {
                    m_EndsOnGround++;
                    m_Ends = (byte)math.max((int)m_Ends, arrives);
                }
                else
                    m_Body = (byte)math.max((int)m_Body, arrives);
            }

            public byte Arrives => JoinsOnGround(m_BodyBridged, m_EndsOnGround) ? m_Body : (byte)math.max((int)m_Body, m_Ends);
        }

        // ---- tracks ------------------------------------------------------------------------------------------------------------------
        public const float TrackDebrisFactor = 0.5f;   // a hit track lane runs at half its composition's speed (mirrors the cars' 50 %)
        public const float TrackSweepEps = 1e-4f;       // relative: "exactly half" (vanilla sets the lane to the composition speed, LaneSystem.cs:4259)

        /// <summary>The speed a slide leaves on an edge track lane: half the composition speed, never above the lane's speed now. NaN or a
        /// composition speed of 0 or less: the lane is left as it is.</summary>
        public static float TrackSpeedAfterSlide(float laneSpeed, float compositionSpeed)
        {
            if (!(compositionSpeed > 0f) || !math.isfinite(compositionSpeed))
                return laneSpeed;
            float half = compositionSpeed * TrackDebrisFactor;
            return math.isfinite(laneSpeed) ? math.min(laneSpeed, half) : half;
        }

        /// <summary>The lane sits at exactly half its composition speed (our mark: vanilla builds edge track lanes at the full speed).</summary>
        public static bool AtDebrisSpeed(float laneSpeed, float compositionSpeed) =>
            compositionSpeed > 0f && math.isfinite(compositionSpeed) && math.isfinite(laneSpeed) &&
            math.abs(laneSpeed - compositionSpeed * TrackDebrisFactor) <= TrackSweepEps * math.max(1f, compositionSpeed);

        /// <summary>The fallback (the resort's crew, RoadFallbackHours after the slide): a lane still at our half speed gets its speed before the
        /// slide back; a lane vanilla rebuilt meanwhile (another speed) is left alone.</summary>
        public static float TrackRestore(float laneSpeedNow, float speedBefore, float compositionSpeed) =>
            AtDebrisSpeed(laneSpeedNow, compositionSpeed) && math.isfinite(speedBefore) && speedBefore > 0f ? speedBefore : laneSpeedNow;

        /// <summary>The load sweep: a lane at exactly half its composition speed goes back to the full speed; any other value is kept.</summary>
        public static float TrackSweep(float laneSpeed, float compositionSpeed) =>
            AtDebrisSpeed(laneSpeed, compositionSpeed) ? compositionSpeed : laneSpeed;

        /// <summary>A road edge is a tunnel: both ends below ground (Game.Net.Elevation &lt; 0) and its composition carries the Tunnel flag
        /// (vanilla's own test, NetPollutionSystem.cs:165).</summary>
        public static bool IsTunnel(bool hasElevation, float2 elevation, bool compositionTunnel) =>
            hasElevation && elevation.x < 0f && elevation.y < 0f && compositionTunnel;

        /// <summary>Which of an edge's samples the snow covers (<paramref name="covers"/>, plan). Snow narrower than the gap between two samples
        /// still hits the edge it crosses: a sample between the ends moves along the edge (<paramref name="at"/>, t = 0 to 1) to the middle of
        /// that crossing, so the bridge and the shed tests look at the place that is hit.</summary>
        public static void HitSamples(float3[] samples, System.Func<float, float3> at, System.Func<float2, bool> covers, bool[] hit)
        {
            int last = samples.Length - 1;
            for (int k = 0; k <= last; k++)
                hit[k] = covers(samples[k].xz);
            var edge = new CalledEdge { At = at, Snow = covers };
            for (int k = 0; k < last; k++)
                if (!hit[k] && !hit[k + 1] && Crossing(ref edge, k, last, math.distance(samples[k].xz, samples[k + 1].xz), out float t, out int move))
                {
                    samples[move] = at(t);
                    hit[move] = true;
                }
        }

        private struct CalledEdge : IEdgeSnow
        {
            public System.Func<float, float3> At;
            public System.Func<float2, bool> Snow;
            public bool Covers(float t) => Snow(At(t).xz);
        }

        /// <summary>Snow that crosses an edge between its samples <paramref name="k"/> and k + 1 (<paramref name="gapM"/> apart), which both lie beside
        /// it: the middle of the crossing (<paramref name="t"/>, 0 to 1 along the edge) and the sample that moves there. The slide and the
        /// avalanche map's job both ask here.</summary>
        internal static bool Crossing<E>(ref E edge, int k, int last, float gapM, out float t, out int move) where E : struct, IEdgeSnow
        {
            t = 0f;
            move = 0;
            int steps = (int)math.ceil(gapM / CrossStepM), from = 0, to = 0;
            for (int i = 1; i < steps; i++)
                if (edge.Covers((k + i / (float)steps) / last))
                {
                    from = from == 0 ? i : from;
                    to = i;
                }
            if (from == 0)
                return false;
            float share = (from + to) / (2f * steps);
            if (!edge.Covers((k + share) / last))
                share = from / (float)steps;   // two crossings: the first one
            move = k + 1 == last || (k > 0 && share < 0.5f) ? k : k + 1;
            t = (k + share) / last;
            return move != 0;   // an edge of one piece has only its ends
        }

        /// <summary>Counts a road edge's samples in the snow (<paramref name="hit"/>, HitSamples) and, of those, the bridge samples (more than BridgeClearanceM over
        /// the terrain under them, <paramref name="groundY"/>[k]; null: no bridge test) and the ones under a snow shed (the shed net's
        /// band, SnowShedRules.UnderShed: within the shed's half width of its spine in plan and within BandDyM of the spine's height there).
        /// A bridge sample counts as a bridge only, never also under a shed. An end sample on the ground (t = 0 or 1: the node the edge
        /// shares with its neighbors) of an edge with a bridge sample between its ends in the snow does not count (JoinsOnGround).</summary>
        public static void CountSamples(float3[] samples, bool[] hit, IReadOnlyList<ShedBand> sheds, float[] groundY,
                                        out int inside, out int underShed, out int bridged) =>
            CountSamples(samples, hit, sheds, groundY, out inside, out underShed, out bridged, out _);

        /// <summary>CountSamples, with <paramref name="joints"/>: the end samples on the ground left out because the edge has a bridge
        /// sample between its ends in the snow. Why: an edge's two end samples lie on its nodes, where the bridge meets the road on the ground (an
        /// abutment, a junction); the terrain there is honestly at deck height, but that point is the neighbor edge's too, and the neighbor on
        /// the ground takes the debris through its own samples. A bridge edge is judged by its body: debris only when a sample between its
        /// ends lies on the ground in the snow (the abutment rule), never for its joint alone. An edge with no bridge sample between
        /// its ends keeps every sample (a ground road whose node alone lies in the snow still gets debris).</summary>
        public static void CountSamples(float3[] samples, bool[] hit, IReadOnlyList<ShedBand> sheds, float[] groundY,
                                        out int inside, out int underShed, out int bridged, out int joints) =>
            CountSamples(samples, hit, sheds, groundY, out inside, out underShed, out bridged, out joints, null);

        /// <summary>CountSamples, with <paramref name="onGround"/> (may be null): the indices of the samples that decide debris (in the
        /// snow, neither a bridge sample nor under a shed, joints left out), for the [raised] line. <paramref name="clearM"/>: the
        /// clearance at each sample (ClearanceM); null: BridgeClearanceM. A deck within it counts like a road on the ground, a shed on it included.</summary>
        public static void CountSamples(float3[] samples, bool[] hit, IReadOnlyList<ShedBand> sheds, float[] groundY,
                                        out int inside, out int underShed, out int bridged, out int joints, List<int> onGround, float[] clearM = null)
        {
            inside = underShed = bridged = joints = 0;
            onGround?.Clear();
            if (samples == null)
                return;
            int last = samples.Length - 1, bodyBridged = 0, endsOnGround = 0;
            for (int k = 0; k < samples.Length; k++)
            {
                float3 p = samples[k];
                if (!hit[k])
                    continue;
                inside++;
                bool end = k == 0 || k == last;
                if (groundY != null && k < groundY.Length && Bridged(p.y, groundY[k], clearM != null ? clearM[k] : BridgeClearanceM))
                {
                    bridged++;
                    if (!end)
                        bodyBridged++;
                }
                else if (SnowShedRules.UnderShed(p, sheds))
                    underShed++;
                else
                {
                    if (end)
                        endsOnGround++;
                    onGround?.Add(k);
                }
            }
            if (JoinsOnGround(bodyBridged, endsOnGround))
            {
                joints = endsOnGround;
                inside -= endsOnGround;
                onGround?.RemoveAll(k => k == 0 || k == last);
            }
        }

        /// <summary>Why a raised edge got debris, for its [raised] line: the samples that decided it (CountSamples' onGround), each with
        /// its height over the terrain and its place on the edge, "4.9 m at t 0.50" ("-" without terrain).</summary>
        public static string DebrisSamplesText(float3[] samples, float[] groundY, IReadOnlyList<int> onGround)
        {
            if (samples == null || onGround == null || onGround.Count == 0)
                return "none";
            var sb = new System.Text.StringBuilder(onGround.Count * 16);
            int last = math.max(1, samples.Length - 1);
            for (int i = 0; i < onGround.Count; i++)
            {
                int k = onGround[i];
                if (i > 0)
                    sb.Append(", ");
                float g = groundY != null && k < groundY.Length ? groundY[k] : float.NaN;
                sb.Append(math.isfinite(g) ? (samples[k].y - g).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " m" : "-");
                sb.Append(" at t ").Append((k / (float)last).ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>The edge's end samples on the ground in the snow are joints, left out of its fate: it has a bridge sample between
        /// its ends in the snow.</summary>
        public static bool JoinsOnGround(int bodySamplesBridged, int endSamplesOnGround) => bodySamplesBridged > 0 && endSamplesOnGround > 0;

        /// <summary>The debris line's height list: each sample's height over the terrain (m, one decimal), "*" after one in the snow,
        /// "-" without terrain. For an edge with any sample more than BridgeClearanceM up, so the next session reads which part was low.</summary>
        public static string HeightsText(float3[] samples, float[] groundY, bool[] hit)
        {
            if (samples == null || groundY == null)
                return "-";
            var sb = new System.Text.StringBuilder(samples.Length * 6);
            for (int k = 0; k < samples.Length; k++)
            {
                if (k > 0)
                    sb.Append(' ');
                float g = k < groundY.Length ? groundY[k] : float.NaN;
                sb.Append(math.isfinite(g) ? (samples[k].y - g).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "-");
                if (hit[k])
                    sb.Append('*');
            }
            return sb.ToString();
        }

        /// <summary>Any sample of the edge stands more than BridgeClearanceM over the terrain (in the snow or not).</summary>
        public static bool AnyRaised(float3[] samples, float[] groundY)
        {
            if (samples == null || groundY == null)
                return false;
            for (int k = 0; k < samples.Length && k < groundY.Length; k++)
                if (Bridged(samples[k].y, groundY[k]))
                    return true;
            return false;
        }

        /// <summary>One of the samples that decided the debris (CountSamples' onGround) stands on a bridge deck: a large slide reached it.</summary>
        public static bool DeckHit(float3[] samples, float[] groundY, IReadOnlyList<int> onGround)
        {
            for (int i = 0; samples != null && groundY != null && onGround != null && i < onGround.Count; i++)
                if (Bridged(samples[onGround[i]].y, groundY[onGround[i]]))
                    return true;
            return false;
        }

        /// <summary>The lowest height over the terrain among the samples in the snow that are bridge samples (the log's "deck N m up"); NaN when
        /// there is none.</summary>
        public static float LowestDeckM(float3[] samples, bool[] hit, float[] groundY, float[] clearM = null)
        {
            float low = float.NaN;
            if (samples == null || groundY == null)
                return low;
            for (int k = 0; k < samples.Length && k < groundY.Length; k++)
            {
                if (!hit[k] || !Bridged(samples[k].y, groundY[k], clearM != null ? clearM[k] : BridgeClearanceM))
                    continue;
                float h = samples[k].y - groundY[k];
                low = float.IsNaN(low) ? h : math.min(low, h);
            }
            return low;
        }

        /// <summary>The ski area is cut off: debris lies on its Welcome Sign's road edge or on one of its base stations' road edges.</summary>
        public static bool CutOff(bool signEdgeDebris, int baseEdgesWithDebris) => signEdgeDebris || baseEdgesWithDebris > 0;

        // ---------------------------------------------------------------------------------------------------------------- the season replay
        public struct DayReplay
        {
            public double Expected;     // daytime slides expected in the counted year (the sum of the hourly chances)
            public int RiskHours;       // lift-hour passes with the trail open, uncovered and H >= 0.40
            public double MaxH;         // the highest H at such a pass
        }

        /// <summary>The year twice over (the first pass warms the ring and the hysteresis, as AvalancheRules.ReplaySeason) for an UNCOVERED
        /// trail with terrain <paramref name="terrain"/>: at each lift-hour pass (09:00..16:00) where the trail is open (no risk closure),
        /// the daytime chance with <paramref name="skiersAbove"/> skiers on or above the start zone is summed. The morning slides' debris
        /// is not modeled (it only lowers the count: an upper bound).</summary>
        public static DayReplay ReplayDaytime(float[] ambient, float[] precip, float startY, float baseHeightM, float lapsePerM, float freezingC,
                                              float terrain, int frequencyPct, int skiersAbove = 0)
        {
            var r = new DayReplay();
            if (ambient == null || precip == null || precip.Length == 0 || precip.Length != ambient.Length)
                return r;
            int n = ambient.Length;
            int days = System.Math.Max(1, n / 24);
            double scale = AvalancheRules.StormScaleAt(precip, ambient, startY, baseHeightM, lapsePerM, freezingC, out _, out _);
            var s = new HazardState { DayKey = int.MinValue, ArmFrame = 0 };
            double prevH = double.NaN;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int hr = 0; hr < n; hr++)
                {
                    uint now = (uint)math.round((pass * n + hr + AvalancheRules.RingHours + 1) * AvalancheRules.FramesPerHour);
                    AvalancheRules.Weather(precip, ambient, hr, AvalancheRules.RingHours, startY, baseHeightM, lapsePerM, freezingC,
                        out double newCm, out int warm);
                    double h = AvalancheRules.DangerOf(terrain, newCm, warm, scale, frequencyPct);
                    int day = System.Math.Min(days - 1, hr / 24);
                    s = AvalancheRules.Step(s, h, prevH, false, now, hr % 24, pass * days + day);
                    prevH = h;
                    if (pass == 0)
                        continue;
                    bool open = AvalancheRules.ReasonOf(s, now) == HazardReason.None;
                    if (DayGate(true, true, true, true, false, hr % 24, open, false, h) != DaySlideGate.Roll)
                        continue;
                    r.RiskHours++;
                    r.MaxH = math.max(r.MaxH, h);
                    r.Expected += DayChance(h, skiersAbove);
                }
            }
            return r;
        }
    }
}
