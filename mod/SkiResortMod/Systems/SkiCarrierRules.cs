// SkiCarrierRules: pure rules of the ski carriers (skiers on an abstract spine). SkiCarrierSystem applies them; tests/LiftBatch
// SkiCarrierTests pins them. The ability tier is a stable hash of the citizen (vanilla-saved fields); it is not saved itself.
// Each skier's line: |lane| + amplitude <= 1 (units of the usable half width) keeps it inside the trail; lane and turns taper to the
// spine at both ends, so handoff points sit on it. Lean comes from the sideways acceleration only, never past MaxLeanDeg.
// Frames: plan coordinates are (x, z) of Unity's left-handed world, y up. "Right" of a direction t is (t.y, -t.x) (SpineMath.Offset).
// Pure file: System, Unity.Mathematics and ISpineSource.cs (Burst-safe: the generic members take a struct spine).
// Engine notes: EngineNotes/SkiCarrierRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One skier's line down a spine (not saved: rebuilt from the citizen's hash).</summary>
    public struct SkiLine
    {
        public byte Tier;          // SkiCarrierRules.Tier* (0 green .. 3 double black)
        public float LaneFrac;     // the line's center across the usable half width, [-1, 1]
        public float AmpFrac;      // the turn amplitude as a share of the usable half width; |LaneFrac| + AmpFrac <= 1
        public float WaveM;        // one full left-right turn cycle, m along the spine
        public float Phase;        // rad
        public float SpeedMps;     // speed along the line
        public float LeanCapRad;   // the tier cap (never above MaxLeanDeg)
        public byte Board;         // SkiCarrierRules.Board*: 0 skis, 1 snowboard regular (left foot forward), 2 snowboard goofy
        public ushort GearSeed;    // the skis' or board's PseudoRandomSeed (its worn color), SkiCarrierRules.GearSeedOf
        public ushort PoleSeed;    // the poles' PseudoRandomSeed
    }

    /// <summary>The arc-length layout of one carrier's trip: glide-in, the spine part, lead-out.</summary>
    public struct SkiPath
    {
        public float SStart;       // entry arc on the spine (the lift top's nearest point)
        public float SEnd;         // the end arc (the spine's length)
        public float2 GlideFrom;   // plan point the glide starts at (the unload point)
        public float GlideLen;     // m; the glide covers s in [SStart - GlideLen, SStart)
        public float2 OutTo;       // plan point of the lift gate
        public float OutLen;       // m; the lead-out covers s in (SEnd, SEnd + OutLen]; 0 = none (decided at the end)
        public byte Through;       // SkiCarrierRules.ThroughIn / ThroughOut: no speed ramp at that end (a fork: the skier skis through)

        public float Begin => SStart - GlideLen;
        public float Finish => SEnd + OutLen;
    }

    /// <summary>A carrier pose in plan plus the body's up (world, y up).</summary>
    public struct SkiPose
    {
        public float2 Position;    // plan
        public float2 Heading;     // unit, plan
        public float3 Up;          // the body's up: leaned INTO the turn
        public float LeanRad;      // signed: + = leaning to the right of the heading
        public float2 SideAccel;   // the sideways acceleration used (after the cap), m/s2, plan; points to the turn's center
        public float Stretch;      // |dP/ds|: line meters per spine meter
        public float SpeedMps;     // speed along the line here
    }

    public enum BottomChoice : byte { AnotherLap = 0, GoHome = 1 }

    /// <summary>Why a glide in from the lift top is skied hidden (SkiCarrierRules.GlideHiddenBy).</summary>
    public enum GlideHide : byte { None = 0, Long = 1, Steep = 2, Uphill = 3 }

    public static class SkiCarrierRules
    {
        public const byte TierGreen = 0, TierBlue = 1, TierBlack = 2, TierDoubleBlack = 3;
        public const int TierCount = 4;

        /// <summary>The approved ability mix, cumulative: green 20 / blue 60 / black 15 / double black 5 (est).</summary>
        public static readonly float[] MixCumulative = { 0.20f, 0.80f, 0.95f, 1.00f };
        /// <summary>The lean cap by tier, deg (spike Problem 3, PASS: each cap hit exactly).</summary>
        public static readonly float[] LeanCapDeg = { 15f, 19f, 23f, 25f };
        /// <summary>The hard cap above every tier, deg (spike Q12: at 40 a stiff standing body read as falling over).</summary>
        public const float MaxLeanDeg = 32f;
        /// <summary>Speed by tier, m/s: 20 / 32 / 44 / 50 km/h (DESIGN-REFERENCES 1.x, weak; est). Each skier draws +-10 %.</summary>
        public static readonly float[] SpeedMps = { 5.6f, 8.9f, 12.2f, 13.9f };
        /// <summary>Turn amplitude as a share of the usable half width, min / max by tier: beginners traverse wide, experts turn tight.</summary>
        public static readonly float[] AmpMin = { 0.55f, 0.35f, 0.15f, 0.08f };
        public static readonly float[] AmpMax = { 0.85f, 0.60f, 0.35f, 0.20f };
        /// <summary>One full turn cycle, m, min / max by tier: long traverses for beginners, short turns for experts.</summary>
        public static readonly float[] WaveMin = { 60f, 36f, 22f, 14f };
        public static readonly float[] WaveMax = { 90f, 56f, 34f, 22f };
        /// <summary>How far the lane may sit from the spine, as a share of the room the turns leave: experts keep near the fall line.</summary>
        public static readonly float[] LaneSpread = { 1.0f, 1.0f, 0.6f, 0.35f };
        /// <summary>The steepest the line may cross the fall line, as lateral meters per spine meter (tan of the angle: 61 / 54 / 48 /
        /// 45 deg). On a wide trail the turn length grows so a traverse stays a traverse, not a walk across the slope (FitToRun).</summary>
        public static readonly float[] MaxCrossSlope = { 1.8f, 1.4f, 1.1f, 1.0f };

        /// <summary>Kept free at each trail edge, m (a body plus skis).</summary>
        public const float EdgeMarginM = 1.5f;
        /// <summary>The lane tapers to the spine over this length before the end of the spine part, m (spike Q12: 40 m; none at the entry,
        /// Lateral).</summary>
        public const float LaneTaperM = 40f;
        /// <summary>The skiers of one carrier leave its top one after another, this far apart along the glide, m (a ski's 1.65 and a
        /// gap): the k-th starts UnloadGapM x k before the glide's begin and stands at the unload point until its turn (Point clamps the
        /// arc, the speed there is GlideSpeedMps). A cabin of 8 empties in about 5 s at 1x.</summary>
        public const float UnloadGapM = 2f;
        /// <summary>The most skiers one top staggers in one frame (a tram cabin's crowd waits at most 24 x UnloadGapM).</summary>
        public const int UnloadSlotsMax = 24;

        /// <summary>The start arc of the <paramref name="slot"/>-th skier handed off at one top in one frame (0 = the first: the glide's
        /// begin).</summary>
        public static float UnloadStartS(float begin, int slot) => begin - UnloadGapM * math.clamp(slot, 0, UnloadSlotsMax);
        /// <summary>Speed at the glide start and at the lead-out end, m/s, and the ramp length, m.</summary>
        public const float GlideSpeedMps = 3f;
        public const float RampM = 30f;
        /// <summary>Half the second-difference window for heading and acceleration, m. 3 m keeps 0.86 of a 14 m turn's acceleration and
        /// spreads a 2 m spine vertex over 6 m (spike: 1.5 m made corners cusp).</summary>
        public const float PoseWindowM = 3f;
        public const float Gravity = 9.81f;

        /// <summary>A run's nearest spine point may lie this far from the lift top (plan, m) for a glide off the ramp (LiftServedRule's
        /// fixed-grip ServeRadiusM).</summary>
        public const float GlideMaxM = 150f;
        /// <summary>A lift base within this distance of a spine's end (plan, m) takes its skiers into the line.</summary>
        public const float BottomReachM = 150f;
        /// <summary>With no base that near: a run-out to a base this far at most, at most RunOutClimbM above the end.</summary>
        public const float RunOutM = 300f, RunOutClimbM = 5f;
        /// <summary>A run start higher than the top station plus this is not reachable from it.</summary>
        public const float EntryAboveStationM = 15f;

        // the glide in from the unload point and the top transfer are straight lines in plan over whatever ground
        // lies between (up to GlideMaxM). Only a short one over gentle ground reads as skiing (GlideVisible); a longer one or one over a
        // steep step or a rise is skied hidden (the body, skis and poles Unspawned until the spine entry or the line), and the top pick
        // prefers a route whose glide reads (GlideHiddenWeight).
        /// <summary>The longest glide that is shown, m.</summary>
        public const float GlideVisibleMaxM = 30f;
        /// <summary>The steepest drop over one GlideGradeStepM step of a shown glide (m per m, about 24 deg): steeper reads as
        /// straight-lining a face.</summary>
        public const float GlideMaxDropGrade = 0.45f;
        /// <summary>The steepest rise over one step of a shown glide (m per m): more reads as skiing uphill.</summary>
        public const float GlideMaxRiseGrade = 0.12f;
        /// <summary>The glide's terrain is sampled this often, m.</summary>
        public const float GlideGradeStepM = 5f;
        /// <summary>A top route whose glide is not shown keeps this share of its pick weight.</summary>
        public const float GlideHiddenWeight = 0.2f;

        /// <summary>The glide samples for a chord of <paramref name="chordM"/>: both ends and every GlideGradeStepM between (2..64).</summary>
        public static int GlideSamples(float chordM) =>
            math.clamp((int)math.ceil(math.max(0f, chordM) / GlideGradeStepM) + 1, 2, 64);

        /// <summary>A glide of <paramref name="chordM"/> whose steepest step drops <paramref name="maxDropGrade"/> and rises
        /// <paramref name="maxRiseGrade"/> (m per m, both 0 or more) reads as skiing: short and over gentle ground. NaN is not shown.</summary>
        public static bool GlideVisible(float chordM, float maxDropGrade, float maxRiseGrade) =>
            GlideHiddenBy(chordM, maxDropGrade, maxRiseGrade) == GlideHide.None;

        /// <summary>Why a glide is not shown (the log counts it).</summary>
        public static GlideHide GlideHiddenBy(float chordM, float maxDropGrade, float maxRiseGrade) =>
            !(chordM <= GlideVisibleMaxM) ? GlideHide.Long : !(maxDropGrade <= GlideMaxDropGrade) ? GlideHide.Steep
            : !(maxRiseGrade <= GlideMaxRiseGrade) ? GlideHide.Uphill : GlideHide.None;

        /// <summary>The steepest drop and rise between consecutive heights <paramref name="h0"/>..<paramref name="h1"/> sampled
        /// <paramref name="stepM"/> apart, folded in: call once per step.</summary>
        public static void FoldGrade(float h0, float h1, float stepM, ref float maxDrop, ref float maxRise)
        {
            if (!(stepM > 1e-3f))
                return;
            float g = (h1 - h0) / stepM;
            if (!math.isfinite(g))
            {
                maxDrop = maxRise = float.PositiveInfinity;
                return;
            }
            maxDrop = math.max(maxDrop, -g);
            maxRise = math.max(maxRise, g);
        }
        /// <summary>A run is skied from an entry only if at least this much spine is left below it, m.</summary>
        public const float MinRunM = 60f;
        /// <summary>Per-segment skier counts (the T3 traffic hook): one bucket per this many meters of spine.</summary>
        public const float SegmentM = 10f;
        /// <summary>The uniform spine step the system packs every spine at, m.</summary>
        public const float PackStepM = 2f;

        /// <summary>Sim frames per movement second (TimeSystem: 262,144 frames a game day; a game hour is about 182 s of movement).</summary>
        public const float FramesPerSecond = 60f;
        /// <summary>RUNS 3.4 rule 1: a skier goes home when the time left is under one more lap plus 30 game minutes.</summary>
        public const uint HomeMarginFrames = 5461;
        /// <summary>Glide-in, lead-out and the unload in a lap estimate, s.</summary>
        public const float LapOverheadS = 30f;

        // ================================================================ ability

        /// <summary>The stable skier hash from saved citizen fields (Citizen.m_PseudoRandom, m_BirthDay).</summary>
        public static uint SkierHash(ushort pseudoRandom, short birthDay) =>
            math.hash(new uint2(pseudoRandom, unchecked((uint)(ushort)birthDay) ^ 0x5A170000u));

        /// <summary>The tier of a skier hash, by the approved mix.</summary>
        public static byte TierOf(uint hash)
        {
            float u = (hash >> 8) * (1f / 16777216f);
            for (byte t = 0; t < TierCount - 1; t++)
                if (u < MixCumulative[t])
                    return t;
            return TierDoubleBlack;
        }

        /// <summary>The skier's own line: lane, turn width and length, phase, speed and lean cap from its tier and hash.</summary>
        public static SkiLine LineFor(byte tier, uint hash)
        {
            int t = math.min((int)tier, TierCount - 1);
            var r = new Unity.Mathematics.Random(math.hash(new uint2(hash, 0x9E3779B9u)) | 1u);
            float amp = math.lerp(AmpMin[t], AmpMax[t], r.NextFloat());
            float room = 1f - amp;
            return new SkiLine
            {
                Tier = (byte)t,
                AmpFrac = amp,
                LaneFrac = r.NextFloat(-1f, 1f) * room * LaneSpread[t],
                WaveM = math.lerp(WaveMin[t], WaveMax[t], r.NextFloat()),
                Phase = r.NextFloat(0f, 2f * math.PI),
                SpeedMps = SpeedMps[t] * r.NextFloat(0.9f, 1.1f),
                LeanCapRad = math.radians(math.min(LeanCapDeg[t], MaxLeanDeg)),
                Board = BoardOf(hash),
                GearSeed = GearSeedOf(hash, GearSaltSkisOrBoard),
                PoleSeed = GearSeedOf(hash, GearSaltPoles),
            };
        }

        /// <summary>The line fitted to a run of this typical usable half width (m): the turn length grows until the line crosses the fall
        /// line no steeper than the tier's MaxCrossSlope (the sine's steepest slope is 2 pi x amplitude / wave).</summary>
        public static SkiLine FitToRun(SkiLine line, float usableRefM)
        {
            int t = math.min((int)line.Tier, TierCount - 1);
            float ampM = line.AmpFrac * math.max(0f, usableRefM);
            line.WaveM = math.max(line.WaveM, 2f * math.PI * ampM / MaxCrossSlope[t]);
            return line;
        }

        /// <summary>The typical usable half width of a packed spine: the mean over its samples.</summary>
        public static float UsableRef(float[] half)
        {
            if (half == null || half.Length == 0)
                return 0f;
            double sum = 0;
            foreach (float h in half)
                sum += UsableHalfWidth(h);
            return (float)(sum / half.Length);
        }

        /// <summary>Does a run of this rating band (SlopeBand: 0 flat, 1 green .. 4 double black; negative = pending or unrated, read as
        /// blue) suit this tier? A skier takes runs up to one band above its own (green skier: flat and green).</summary>
        public static bool BandFits(byte tier, sbyte band)
        {
            int b = band < 0 ? 2 : band;
            return b <= tier + 1;
        }

        /// <summary>Picks a run index from the candidates' bands: uniform over the ones that fit (by hash), else the easiest one (a skier
        /// never gets stuck at a top). -1 when there is none.</summary>
        public static int PickRun(byte tier, IReadOnlyList<sbyte> bands, uint hash)
        {
            if (bands == null || bands.Count == 0)
                return -1;
            int fits = 0;
            for (int i = 0; i < bands.Count; i++)
                if (BandFits(tier, bands[i]))
                    fits++;
            if (fits > 0)
            {
                int k = (int)(math.hash(new uint2(hash, (uint)bands.Count)) % (uint)fits);
                for (int i = 0; i < bands.Count; i++)
                    if (BandFits(tier, bands[i]) && k-- == 0)
                        return i;
            }
            int easiest = 0;
            for (int i = 1; i < bands.Count; i++)
                if ((bands[i] < 0 ? 2 : bands[i]) < (bands[easiest] < 0 ? 2 : bands[easiest]))
                    easiest = i;
            return easiest;
        }

        // ================================================================ the line and the pose

        public static float UsableHalfWidth(float halfWidthM) => math.max(0f, halfWidthM - EdgeMarginM);

        /// <summary>The lateral offset at s in the spine part (positive = right), within +-usable. The lane holds from the entry on and
        /// tapers to the middle only toward the end (the lead-out); the turns fade in from the entry and out toward the end. A taper at
        /// the entry would send every skier of a cabin to one point (merged skiers at a gondola top); each glides to its own lane point
        /// (Point). <paramref name="near"/>: the things in the way there (SkierClear), none by default.</summary>
        public static float Lateral(in SkiLine line, in SkiPath path, float s, float usableHalfM, in ClearNear near = default)
        {
            float edge = math.max(0f, math.min(s - path.SStart, path.SEnd - s));
            float laneTaper = math.smoothstep(0f, 1f, math.saturate(math.max(0f, path.SEnd - s) / LaneTaperM));
            float wave = math.max(1f, line.WaveM);
            float turnTaper = math.saturate(edge / (wave * 0.5f));
            float frac = line.LaneFrac * laneTaper +
                         line.AmpFrac * math.sin(2f * math.PI * (s - path.SStart) / wave + line.Phase) * turnTaper;
            float own = frac * usableHalfM;
            if (near.Any || near.Eases)
                own = SkierClear.Edge(own + laneTaper * SkierClear.Shift(near, s, SkierClear.Own(line, path.SStart, s, usableHalfM)), usableHalfM);
            if (near.Stop.Any)
                own = SkiStopRules.Lateral(near.Stop, s, own, usableHalfM);
            return own;
        }

        /// <summary>The line's plan point at s (clamped to the path).</summary>
        public static float2 Point<TSpine>(ref TSpine spine, in SkiLine line, in SkiPath path, float s, in ClearNear near = default) where TSpine : ISpineSource
        {
            s = math.clamp(s, path.Begin, path.Finish);
            if (s < path.SStart)
            {
                // the glide-in ends at the skier's own lane point at the entry, not the spine's middle (the unload spread)
                spine.Sample(path.SStart, out float2 entry, out float2 et, out float eh);
                float2 lane = SpineMath.Offset(entry, et, Lateral(line, path, path.SStart, UsableHalfWidth(eh), near));
                float f = path.GlideLen > 1e-3f ? (path.SStart - s) / path.GlideLen : 0f;
                return math.lerp(lane, path.GlideFrom, math.saturate(f));
            }
            if (s > path.SEnd)
            {
                spine.Sample(path.SEnd, out float2 end, out _, out _);
                float f = path.OutLen > 1e-3f ? (s - path.SEnd) / path.OutLen : 0f;
                return math.lerp(end, path.OutTo, math.saturate(f));
            }
            spine.Sample(s, out float2 p, out float2 t, out float half);
            return SpineMath.Offset(p, t, Lateral(line, path, s, UsableHalfWidth(half), near));
        }

        /// <summary>SkiPath.Through: the path starts at a fork (the skier arrives at speed: no ramp up) / ends at a fork (it skis on: no
        /// slow-down).</summary>
        public const byte ThroughIn = 1, ThroughOut = 2;
        /// <summary>A fork is decided this far past the turn length's half, the lane taper and the turn taper, before the skier reaches it
        /// (m): a path that now ends at the fork bends the line from there with no jump.</summary>
        public const float ForkMarginM = 5f;

        /// <summary>How far before a fork the skier decides it (m): the lane taper and half a turn, whichever is longer, plus ForkMarginM.
        /// Ending the path at the fork from there on changes neither the lane (LaneTaperM) nor the turns (half a wave) where the skier is.</summary>
        public static float ForkLeadM(in SkiLine line) => math.max(LaneTaperM, 0.5f * line.WaveM) + ForkMarginM;

        /// <summary>The path cut at a fork: it ends at <paramref name="leaveM"/> (the skier leaves there) with no slow-down.</summary>
        public static SkiPath LeaveAt(SkiPath path, float leaveM)
        {
            path.SEnd = math.clamp(leaveM, path.SStart, path.SEnd);
            path.OutLen = 0f;
            path.Through |= ThroughOut;
            return path;
        }

        /// <summary>The path onto a run entered at <paramref name="entryS"/> from <paramref name="from"/> (the skier's plan position) to
        /// <paramref name="entryPoint"/> (the spine point there): a glide in, then the spine to its end. <paramref name="through"/> (entered at
        /// a fork): no ramp up.</summary>
        public static SkiPath EnterAt(float entryS, float spineLengthM, float2 from, float2 entryPoint, bool through) =>
            new SkiPath
            {
                SStart = entryS, SEnd = spineLengthM, GlideFrom = from, GlideLen = math.max(1f, math.distance(from, entryPoint)),
                Through = through ? ThroughIn : (byte)0,
            };

        /// <summary>The speed along the line at s: up from GlideSpeedMps over RampM after the path's begin, down to it over RampM before
        /// the finish (neither at a fork, SkiPath.Through).</summary>
        public static float SpeedAt(in SkiLine line, in SkiPath path, float s)
        {
            float up = (path.Through & ThroughIn) != 0 ? 1f : math.smoothstep(0f, 1f, math.saturate((s - path.Begin) / RampM));
            float down = (path.Through & ThroughOut) != 0 ? 1f : math.smoothstep(0f, 1f, math.saturate((path.Finish - s) / RampM));
            return math.lerp(GlideSpeedMps, math.max(GlideSpeedMps, line.SpeedMps), math.min(up, down));
        }

        /// <summary>The carrier pose at s: heading along the line, body up leaned INTO the turn by the sideways acceleration only, capped
        /// by the tier.</summary>
        public static SkiPose Pose<TSpine>(ref TSpine spine, in SkiLine line, in SkiPath path, float s, in ClearNear near = default) where TSpine : ISpineSource
        {
            const float ds = PoseWindowM;
            if (s < path.Begin)
            {
                // waiting at the unload point for its turn (UnloadStartS): standing, facing the glide, the wait at GlideSpeedMps per
                // arc meter (a stretch from the clamped window would shorten it up to five times)
                float2 g = Point(ref spine, line, path, path.Begin + ds, near) - path.GlideFrom;
                float gl = math.length(g);
                float2 gh;
                if (gl > 1e-4f)
                    gh = g / gl;
                else
                    spine.Sample(0f, out _, out gh, out _);
                return new SkiPose
                {
                    Position = path.GlideFrom, Heading = gh, Up = math.up(), LeanRad = 0f, SideAccel = float2.zero, Stretch = 1f,
                    SpeedMps = GlideSpeedMps,
                };
            }
            float2 p0 = Point(ref spine, line, path, s - ds, near);
            float2 p1 = Point(ref spine, line, path, s, near);
            float2 p2 = Point(ref spine, line, path, s + ds, near);
            float2 d1 = (p2 - p0) / (2f * ds);
            float2 d2 = (p2 - 2f * p1 + p0) / (ds * ds);
            float stretch = math.length(d1);
            float2 h;
            if (stretch > 1e-4f)
                h = d1 / stretch;
            else
            {
                spine.Sample(math.clamp(s, 0f, spine.LengthM), out _, out h, out _);
                stretch = 1f;
            }
            float v = SpeedAt(line, path, s);
            if (near.Stop.Any)
                v = SkiStopRules.Speed(near.Stop, s, v);
            // The curvature vector (the part of d2 across the heading) x v^2: the sideways acceleration, toward the turn's center. The
            // along-track part is dropped (spike Q12).
            float2 a = (d2 - h * math.dot(d2, h)) * (v * v / math.max(stretch * stretch, 1e-4f));
            float cap = math.min(line.LeanCapRad, math.radians(MaxLeanDeg));
            float maxA = Gravity * math.tan(cap);
            float am = math.length(a);
            if (am > maxA)
                a *= maxA / am;
            float3 up = math.normalize(new float3(a.x, Gravity, a.y));
            float lean = math.atan2(math.length(a), Gravity);
            float2 right = new float2(h.y, -h.x);
            return new SkiPose
            {
                Position = p1,
                Heading = h,
                Up = up,
                LeanRad = math.dot(a, right) >= 0f ? lean : -lean,
                SideAccel = a,
                Stretch = math.max(stretch, 0.2f),
                SpeedMps = v,
            };
        }

        // ================================================================ the top transfer

        /// <summary>A transfer on the flat or a little uphill: a relaxed skate, m/s (about 12.6 km/h; est).</summary>
        public const float SkateMps = 3.5f;
        /// <summary>Downhill a transfer glides faster: up to this share of the skier's own speed at FullGlideGrade or steeper.</summary>
        public const float TransferGlideShare = 0.6f;
        /// <summary>The grade (drop / plan length) up to which a transfer is a skate, and from which it is a full glide.</summary>
        public const float SkateGrade = 0.02f, FullGlideGrade = 0.15f;

        /// <summary>The cruise speed of a transfer of plan length <paramref name="lengthM"/> that drops <paramref name="dropM"/> (negative:
        /// it climbs): a skate on the flat or uphill, up to TransferGlideShare of the skier's speed downhill; never under GlideSpeedMps.</summary>
        public static float TransferCruiseMps(float skierMps, float dropM, float lengthM)
        {
            float grade = dropM / math.max(lengthM, 1f);
            float f = math.saturate((grade - SkateGrade) / (FullGlideGrade - SkateGrade));
            return math.max(GlideSpeedMps, math.lerp(SkateMps, math.max(SkateMps, skierMps * TransferGlideShare), f));
        }

        /// <summary>The carrier pose of a transfer at s in [0, path.OutLen]: a straight line from path.GlideFrom (the unload point) to
        /// path.OutTo (the target's line gate), upright (no turn, no lean), speed up from GlideSpeedMps over RampM to the cruise and down
        /// again over the last RampM (SpeedAt's ramps).</summary>
        public static SkiPose TransferPose(in SkiPath path, float s, float cruiseMps)
        {
            float len = math.max(path.OutLen, 1e-3f);
            float u = math.saturate(s / len);
            float2 d = path.OutTo - path.GlideFrom;
            float2 h = math.normalizesafe(d, new float2(0f, 1f));
            float up = math.smoothstep(0f, 1f, math.saturate(s / RampM));
            float down = math.smoothstep(0f, 1f, math.saturate((len - s) / RampM));
            return new SkiPose
            {
                Position = math.lerp(path.GlideFrom, path.OutTo, u),
                Heading = h,
                Up = new float3(0f, 1f, 0f),
                LeanRad = 0f,
                SideAccel = float2.zero,
                Stretch = 1f,
                SpeedMps = math.lerp(GlideSpeedMps, math.max(GlideSpeedMps, cruiseMps), math.min(up, down)),
            };
        }

        /// <summary>The next arc position after dt seconds: the line's real speed is v, so the spine parameter moves v / stretch.</summary>
        public static float Advance(float s, float dtS, in SkiPose pose) => s + math.max(0f, dtS) * pose.SpeedMps / pose.Stretch;

        // ================================================================ entry and the spine geometry

        /// <summary>The arc of the spine point nearest to <paramref name="point"/> (plan) and its distance. A 2 m scan, then a refine.</summary>
        public static float NearestArc<TSpine>(ref TSpine spine, float2 point, out float distM) where TSpine : ISpineSource
        {
            float len = spine.LengthM;
            float best = 0f, bestD = float.MaxValue;
            int n = math.max(1, (int)math.ceil(len / 2f));
            for (int i = 0; i <= n; i++)
            {
                float s = math.min(len, i * 2f);
                spine.Sample(s, out float2 p, out _, out _);
                float d = math.distancesq(p, point);
                if (d < bestD)
                {
                    bestD = d;
                    best = s;
                }
            }
            float lo = math.max(0f, best - 2f), hi = math.min(len, best + 2f);
            for (int k = 0; k < 24; k++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                spine.Sample(m1, out float2 q1, out _, out _);
                spine.Sample(m2, out float2 q2, out _, out _);
                if (math.distancesq(q1, point) <= math.distancesq(q2, point))
                    hi = m2;
                else
                    lo = m1;
            }
            float sOut = (lo + hi) * 0.5f;
            spine.Sample(sOut, out float2 q, out _, out _);
            distM = math.distance(q, point);
            return sOut;
        }

        /// <summary>Full widths from an outline: twice the distance from each spine point to the nearest outline edge.</summary>
        public static float[] WidthsFromOutline(float2[] points, float2[] outline)
        {
            var w = new float[points.Length];
            int m = outline?.Length ?? 0;
            for (int i = 0; i < points.Length; i++)
            {
                float best = float.MaxValue;
                for (int j = 0; j < m; j++)
                {
                    float2 a = outline[j], b = outline[(j + 1) % m];
                    float2 ab = b - a;
                    float t = math.dot(ab, ab) > 1e-9f ? math.saturate(math.dot(points[i] - a, ab) / math.dot(ab, ab)) : 0f;
                    best = math.min(best, math.distancesq(points[i], a + ab * t));
                }
                w[i] = m > 0 ? 2f * math.sqrt(best) : 0f;
            }
            return w;
        }

        /// <summary>Smooths widths without ever raising one: a moving minimum over +-k, then a moving mean of that over +-k (each mean
        /// value is a mean of minima that all include the point's own raw width, so it never exceeds it). In place.</summary>
        public static void ErodeBlur(float[] w, int k)
        {
            int n = w.Length;
            if (n == 0 || k <= 0)
                return;
            var eroded = new float[n];
            for (int i = 0; i < n; i++)
            {
                float m = float.MaxValue;
                for (int j = math.max(0, i - k); j <= math.min(n - 1, i + k); j++)
                    m = math.min(m, w[j]);
                eroded[i] = m;
            }
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                int c = 0;
                for (int j = math.max(0, i - k); j <= math.min(n - 1, i + k); j++)
                {
                    sum += eroded[j];
                    c++;
                }
                w[i] = math.min(w[i], sum / c);
            }
        }

        /// <summary>Reverses the points (and widths) so the first is the end nearer to the run's top point. True when it reversed.</summary>
        public static bool OrientDownhill(float2[] points, float[] widths, float2 topXZ)
        {
            int n = points.Length;
            if (n < 2 || math.distancesq(points[0], topXZ) <= math.distancesq(points[n - 1], topXZ))
                return false;
            Array.Reverse(points);
            if (widths != null)
                Array.Reverse(widths);
            return true;
        }

        /// <summary>Resamples any spine at a uniform step (the last step adjusted so the length is exact): positions and half widths.</summary>
        public static void Resample<TSpine>(ref TSpine spine, float stepM, out float2[] pos, out float[] half, out float step)
            where TSpine : ISpineSource
        {
            float len = spine.LengthM;
            int n = math.max(2, (int)math.ceil(len / math.max(0.1f, stepM)) + 1);
            step = len / (n - 1);
            pos = new float2[n];
            half = new float[n];
            for (int i = 0; i < n; i++)
            {
                spine.Sample(math.min(len, i * step), out pos[i], out _, out half[i]);
            }
        }

        /// <summary>Smoothing passes over the packed positions ([1/4, 1/2, 1/4], ends fixed) and the width erode / blur radius (samples).</summary>
        public const int PackSmoothPasses = 2;
        public const int PackWidthRadius = 3;

        /// <summary>Packs any spine for the carriers: a uniform PackStepM resample, light smoothing of the positions (a polyline corner
        /// would cusp an offset line), per-vertex tangents (central differences, so a lateral offset is continuous across vertices) and
        /// half widths that never exceed the source's (ErodeBlur).</summary>
        public static void Pack<TSpine>(ref TSpine spine, out float2[] pos, out float2[] tan, out float[] half, out float step)
            where TSpine : ISpineSource
        {
            Resample(ref spine, PackStepM, out pos, out half, out step);
            int n = pos.Length;
            var tmp = new float2[n];
            for (int pass = 0; pass < PackSmoothPasses; pass++)
            {
                tmp[0] = pos[0];
                tmp[n - 1] = pos[n - 1];
                for (int i = 1; i < n - 1; i++)
                    tmp[i] = 0.25f * pos[i - 1] + 0.5f * pos[i] + 0.25f * pos[i + 1];
                Array.Copy(tmp, pos, n);
            }
            tan = new float2[n];
            for (int i = 0; i < n; i++)
                tan[i] = SpineMath.Tangent(pos[math.max(0, i - 1)], pos[math.min(n - 1, i + 1)]);
            ErodeBlur(half, PackWidthRadius);
        }

        /// <summary>The uniform-step lookup shared by UniformSpine (host) and SkiCarrierSystem's packed spine (Burst): sample index i and
        /// fraction t for arc s.</summary>
        public static void Locate(float s, float step, int count, float length, out int i, out float t)
        {
            if (count < 2 || step <= 1e-6f)
            {
                i = 0;
                t = 0f;
                return;
            }
            float f = math.clamp(s, 0f, length) / step;
            i = math.min((int)f, count - 2);
            t = math.saturate(f - i);
        }

        public static int SegmentCount(float lengthM) => math.max(1, (int)math.ceil(lengthM / SegmentM));

        public static int SegmentOf(float s, float lengthM) => math.clamp((int)(s / SegmentM), 0, SegmentCount(lengthM) - 1);

        // ================================================================ the time budget (RUNS 3.2 / 3.4)

        /// <summary>Sim frames one more lap takes: the line wait, the ride up, the overhead and the run down.</summary>
        public static uint LapFrames(float lineWaitS, float liftLengthM, float liftSpeedMps, float runLengthM, float skiSpeedMps)
        {
            float s = math.max(0f, lineWaitS) + math.max(0f, liftLengthM) / math.max(0.5f, liftSpeedMps) + LapOverheadS +
                      math.max(0f, runLengthM) / math.max(1f, skiSpeedMps);
            return (uint)math.min(s * FramesPerSecond, 1e9f);
        }

        /// <summary>The line wait in seconds: riders ahead over the lift's seats per second (seats per carrier x speed / spacing).</summary>
        public static float LineWaitS(int ridersAhead, int seatsPerCarrier, float speedMps, float spacingM)
        {
            float perS = math.max(1, seatsPerCarrier) * math.max(0.1f, speedMps) / math.max(1f, spacingM);
            return math.max(0, ridersAhead) / perS;
        }

        /// <summary>The decision at a run's end. No deadline, a closed lift or too little time: home. Wrap-safe (signed frame difference).</summary>
        public static BottomChoice AtBottom(uint now, uint deadline, bool hasDeadline, uint lapFrames, bool liftAccepts)
        {
            if (!hasDeadline || !liftAccepts)
                return BottomChoice.GoHome;
            long left = unchecked((int)(deadline - now));
            return left >= (long)lapFrames + HomeMarginFrames ? BottomChoice.AnotherLap : BottomChoice.GoHome;
        }

        // The skier pace: AtBottom wants the whole next lap plus HomeMarginFrames before the deadline. A visible lap costs 2-4 game hours
        // (the day clock runs about 19.8x the movement, SkiPaceRules), so with it a skier went home with a lap and a half of its day left.
        // LapFits gives one more ride while the skier can board before its deadline and that ride ends within the line's own grace (the
        // lift line's rule, SkiLiftDayRules.MayBoard): the last chair, as at a real resort. At the top the lap rule (DayTop) sends a
        // skier whose run would end past its deadline home on the hidden way (capped half an hour past it, HomeReadyAt).

        /// <summary>The grace a ride may end past the deadline, frames (= SkiLiftDayRules.LastRideGraceFrames, one game hour; LiftBatch pins
        /// the pair: this file stays free of the lift day rules).</summary>
        public const uint LapGraceFrames = 10923;

        /// <summary>The frames one more lap needs before the deadline: the way into the line and the wait there (<paramref name="lineWaitS"/>
        /// plus LapOverheadS), and the part of the ride up that would end past LapGraceFrames. The run down after it is not in it: it ends after
        /// the deadline only on the hidden way home (the top's lap rule).</summary>
        public static uint LapBudgetFrames(float lineWaitS, float liftLengthM, float liftSpeedMps)
        {
            double toBoard = (math.max(0f, lineWaitS) + LapOverheadS) * FramesPerSecond;
            double ride = math.max(0f, liftLengthM) / math.max(0.5f, liftSpeedMps) * FramesPerSecond;
            return (uint)math.min(toBoard + math.max(0.0, ride - LapGraceFrames), 1e9);
        }

        /// <summary>The decision at a run's end: no deadline or a closed lift: home; else another lap when the time left before the
        /// deadline covers <paramref name="budgetFrames"/> (LapBudgetFrames). Wrap-safe.</summary>
        public static BottomChoice LapFits(uint now, uint deadline, bool hasDeadline, uint budgetFrames, bool liftAccepts)
        {
            if (!hasDeadline || !liftAccepts)
                return BottomChoice.GoHome;
            long left = unchecked((int)(deadline - now));
            return left >= (long)budgetFrames ? BottomChoice.AnotherLap : BottomChoice.GoHome;
        }

        // ================================================================ snowboarders and the body frame

        public const byte BoardNone = 0, BoardRegular = 1, BoardGoofy = 2;
        /// <summary>The share of riders on a snowboard (25 %, an estimate; the ability mix decides the real one).</summary>
        public const float BoarderShare = 0.25f;
        /// <summary>The goofy share among boarders (left foot back). ESTIMATE, unverified: roughly a third of riders are goofy.</summary>
        public const float GoofyShare = 0.35f;

        /// <summary>The forward body tilt of a skier about the boot midpoint, deg.</summary>
        public const float ForwardTiltDeg = 7f;
        /// <summary>How much of the slope pitch the body follows (0 = plumb, 1 = square to the slope). With the 7 deg tilt the boot soles
        /// then pitch at most 7 deg off the skis from flat to 35 deg (0.6 = 1 - 2 x 7 / 35): SC-12 keeps them within 0.03 m. A dev override
        /// (bridge `skier pose` slope) for the photo verdict.</summary>
        public const float BodySlopeShare = 0.6f;
        /// <summary>A boarder's forward tilt, deg: none (the glide clip bends the knees itself).</summary>
        public const float BoardTiltDeg = 0f;
        /// <summary>A boarder's body yaw from the travel direction, deg, regular (goofy = minus this). +90 = facing the right of the
        /// travel, the regular rider's toe side. UNVERIFIED for the glide clip's own facing: checked in the slot, a dev override.</summary>
        public const float BoardBodyYawDeg = 90f;
        /// <summary>The board mesh yawed 180 deg more: without it the highbacks stood on the toe side (SkiSkierBoardA has them at the mesh
        /// +x, bounds x -0.147..0.176, the side a regular rider faces).</summary>
        public const bool BoardMeshFlip = true;
        /// <summary>The half length of the terrain probe for the slope pitch, m (the skis' 1.5 m).</summary>
        public const float SlopeProbeM = 1.5f;

        /// <summary>The board role of a skier hash: BoarderShare of riders board, GoofyShare of those goofy (bits independent of the tier).</summary>
        public static byte BoardOf(uint hash)
        {
            // Random over a second hash, not the raw bits: the raw hash bits leaned on the tier (2.4 points in SC-13).
            var r = new Unity.Mathematics.Random(math.hash(new uint2(hash, 0xB0A2D5EDu)) | 1u);
            r.NextUInt();
            float u = r.NextFloat();
            if (u >= BoarderShare)
                return BoardNone;
            return u < BoarderShare * GoofyShare ? BoardGoofy : BoardRegular;
        }

        /// <summary>The slope pitch along the heading from two terrain points behind and ahead, rad: + = downhill ahead.</summary>
        public static float SlopeDown(float3 behind, float3 ahead) =>
            math.atan2(behind.y - ahead.y, math.max(1e-3f, math.distance(behind.xz, ahead.xz)));

        /// <summary>The body's rotation about the boot midpoint (the carrier origin). Built in this order: heading + lean (the carrier pose,
        /// <paramref name="fwdH"/> plan heading, <paramref name="up"/> the leaned up), then a pitch about the body's side axis of
        /// slopeShare x slope + tilt (forward = the top moves ahead), then the boarder's yaw about the pitched up. With pitch 0 and yaw 0
        /// it is the LookRotation(fwdH, up) exactly.</summary>
        public static quaternion BodyRotation(float3 fwdH, float3 up, float slopeDownRad, float slopeShare, float tiltRad, float yawRad)
        {
            quaternion r = quaternion.LookRotationSafe(fwdH, up);
            float pitch = slopeShare * slopeDownRad + tiltRad;
            if (pitch != 0f)
                r = math.mul(r, quaternion.RotateX(pitch));   // local X = the side axis; +angle tips the up toward +Z (forward)
            if (yawRad != 0f)
                r = math.mul(r, quaternion.RotateY(yawRad));
            return r;
        }

        /// <summary>The body yaw of a board role, rad (0 for skis). Regular faces the right of the travel, goofy the left.</summary>
        public static float BoardYawRad(byte board, float regularYawDeg) =>
            board == BoardRegular ? math.radians(regularYawDeg) : board == BoardGoofy ? -math.radians(regularYawDeg) : 0f;

        /// <summary>The board's yaw on the ski frame, rad: nose = travel. A goofy rider's board is the twin mesh yawed 180 deg so its toe side
        /// faces the rider (SNOWBOARD-ASSET-SPEC). <paramref name="flip"/> adds 180 deg when the first import shows the toe side mirrored.</summary>
        public static float BoardMeshYawRad(byte board, bool flip) =>
            (board == BoardGoofy ? math.PI : 0f) + (flip ? math.PI : 0f);

        // ================================================================ the gear seam

        /// <summary>The skis' pose under a carrier pose (the spike Q11 rule, mechanics PASS with a stand-in): origin at the foot point
        /// (the carrier's position), forward pitched along the slope from <paramref name="behind"/> to <paramref name="ahead"/> (terrain
        /// points 1.5 m either side along the heading), side axis from the body's up, so the skis are edged INTO the turn by the lean.
        /// Returns the forward and up axes; the caller builds the rotation (LookRotation(forward, up)).</summary>
        public static void SkisAxes(float3 behind, float3 ahead, float3 bodyUp, out float3 forward, out float3 up)
        {
            float3 sf = math.normalizesafe(ahead - behind, new float3(0f, 0f, 1f));
            float3 side = math.normalizesafe(math.cross(bodyUp, sf), math.cross(new float3(0f, 1f, 0f), sf));
            forward = sf;
            up = math.normalizesafe(math.cross(sf, side), bodyUp);
        }

        // ================================================================ the cross slope

        /// <summary>How much of the cross slope the rider stack (body, skis or board, poles) rolls with: 1 = square to the terrain across
        /// the travel. The lean adds on top; StackRoll clamps the sum at MaxLeanDeg.</summary>
        public const float CrossSlopeShare = 1f;
        /// <summary>The board's widest half width, m (cs2_bldg BOARD_STATIONS: 0.146 at s 0.11 and 0.89): the edge that sinks first.</summary>
        public const float BoardEdgeHalfM = 0.146f;
        /// <summary>The most a board or the skis (and the rider) are lifted off the foot point along the terrain normal, m. The lift is
        /// BoardEdgeHalfM x sin(the gear's roll against the terrain), so a flat glide gets none. The skis get the same lift.</summary>
        public const float BoardLiftMaxM = 0.03f;

        /// <summary>The terrain normal from the four probes around the foot point (behind / ahead along the heading, left / right across it).
        /// It is exactly square to ahead - behind, the skis' forward.</summary>
        public static float3 TerrainNormal(float3 behind, float3 ahead, float3 left, float3 right) =>
            math.normalizesafe(math.cross(ahead - behind, right - left), new float3(0f, 1f, 0f));

        /// <summary>The cross slope about the plan heading, rad: + = the terrain falls to the right of the travel (its normal tips right,
        /// the lean's sign convention).</summary>
        public static float CrossSlope(float3 normal, float3 fwdH) =>
            math.atan2(math.dot(normal, new float3(fwdH.z, 0f, -fwdH.x)), normal.y);

        /// <summary>The rider stack's roll about the plan heading, rad: the lean plus CrossSlopeShare x the cross slope, never past
        /// MaxLeanDeg either way.</summary>
        public static float StackRoll(float leanRad, float crossRad)
        {
            float cap = math.radians(MaxLeanDeg);
            return math.clamp(leanRad + CrossSlopeShare * crossRad, -cap, cap);
        }

        /// <summary>The up rolled about the plan heading <paramref name="fwdH"/> by <paramref name="rollRad"/> (+ = toward the right).
        /// With the cross slope 0 it is Pose's leaned up.</summary>
        public static float3 RollUp(float3 fwdH, float rollRad) =>
            new float3(fwdH.z, 0f, -fwdH.x) * math.sin(rollRad) + new float3(0f, math.cos(rollRad), 0f);

        /// <summary>The skis' or the board's axes on the terrain: forward along the slope chord, up = the terrain normal rolled about the
        /// forward by <paramref name="relRollRad"/> (the stack roll minus the cross slope: the lean the terrain leaves, + = right).</summary>
        public static void GearAxes(float3 behind, float3 ahead, float3 normal, float relRollRad, out float3 forward, out float3 up)
        {
            forward = math.normalizesafe(ahead - behind, new float3(0f, 0f, 1f));
            float3 side = math.normalizesafe(math.cross(normal, forward), new float3(forward.z, 0f, -forward.x));
            up = math.normalize(normal * math.cos(relRollRad) + side * math.sin(relRollRad));
        }

        /// <summary>The gear's lift off the foot point, m: the board's widest edge's sink at this roll against the terrain, at most
        /// BoardLiftMaxM. The skis use it too (their inside edge reaches 0.164 m out, so up to the cap they still sink a little).</summary>
        public static float BoardLift(float relRollRad) => math.min(BoardLiftMaxM, BoardEdgeHalfM * math.sin(math.abs(relRollRad)));

        // ================================================================ gear colors

        /// <summary>PseudoRandomSeed.kColorVariation (decompile 1.7.0f1 Game.Common/PseudoRandomSeed.cs:19).</summary>
        public const uint ColorVariationReason = 47969u;
        /// <summary>The worn colors per gear mesh (ColorProperties m_ColorVariations of SkiSkier{Skis,Board,Poles}A).</summary>
        public const int GearColorCount = 6;
        /// <summary>Per-piece salts for GearSeedOf: the skis or board and the poles pick independently.</summary>
        public const uint GearSaltSkisOrBoard = 0x6A09E667u, GearSaltPoles = 0xBB67AE85u;

        /// <summary>A gear entity's PseudoRandomSeed from the rider hash (citizen based, so stable over reloads) and a piece salt.</summary>
        public static ushort GearSeedOf(uint hash, uint salt) => (ushort)(math.hash(new uint2(hash, salt)) >> 8);

        /// <summary>The color variation the game picks for a gear seed: MeshColorSystem draws from
        /// GetRandom(kColorVariation | subMesh.m_RandomSeed &lt;&lt; 16) (MeshColorSystem.cs:569; m_RandomSeed is 0 for a one-mesh object,
        /// ObjectInitializeSystem.cs:1368-1373), then keeps variation i with probability 100 / (100 (i + 1)) (SetColor, :797-806; every
        /// variation has m_Probability 100 and no sync flags, ColorProperties.cs:149-151). GetRandom is
        /// Random(max(1, seed ^ reason)) and two NextUInt (PseudoRandomSeed.cs).</summary>
        public static int GearColorIndex(ushort seed, int variations)
        {
            var r = new Unity.Mathematics.Random(math.max(1u, seed ^ ColorVariationReason));
            r.NextUInt();
            r.NextUInt();
            int pick = 0, total = 0;
            for (int i = 0; i < variations; i++)
            {
                total += 100;
                if (r.NextInt(total) < 100)
                    pick = i;
            }
            return pick;
        }

        // ================================================================ the load's adoption

        /// <summary>The adoption of a load runs in steps of at most this much main-thread time (ms) per frame; one carrier at least.</summary>
        public const double AdoptStepMs = 2.5;

        /// <summary>Frames the adoption may wait for a frame without spine or graph work.</summary>
        public const int MaxAdoptHolds = 4;

        /// <summary>The adoption waits one frame when this frame built a run's spines or the run graph (that work had the frame), until
        /// MaxAdoptHolds such frames in one load (a catalog that rebuilds frame after frame never starves it).</summary>
        public static bool AdoptHolds(bool spineWorkThisFrame, int holdsSoFar) => spineWorkThisFrame && holdsSoFar < MaxAdoptHolds;

        /// <summary>One more carrier in this frame's adoption step: always the first, then while the step's time is under AdoptStepMs.</summary>
        public static bool AdoptStepGoesOn(double stepMs, int doneThisStep) => doneThisStep == 0 || stepMs < AdoptStepMs;

        /// <summary>The component sets a walker of <paramref name="walker"/>'s set passes through when the intercept takes it, in the order
        /// the take writes them. A follower leaves its group first (DissolveGroup removes <paramref name="groupMember"/>; a leader keeps
        /// its own set), then Board removes <paramref name="grounded"/> (one change) and adds <paramref name="seat"/> (one change), then
        /// Hide adds <paramref name="hidden"/>; <paramref name="cleared"/> are the update tags the frame's cleanup takes off again. Each
        /// set a world never had is a new archetype, made on the take's frame and matched against every entity query of the world; the set
        /// made once at load costs the take nothing. Distinct sets (by <paramref name="key"/>), the walker's own set left out.</summary>
        public static List<List<T>> TakeArchetypeChain<T, TKey>(IList<T> walker, Func<T, TKey> key, T groupMember, T[] grounded, T[] seat,
                                                              T hidden, T[] cleared)
        {
            var cmp = EqualityComparer<TKey>.Default;
            var outSets = new List<List<T>>();
            var seen = new List<HashSet<TKey>>();
            void Note(List<T> set)
            {
                var keys = new HashSet<TKey>(cmp);
                foreach (T t in set)
                    keys.Add(key(t));
                foreach (HashSet<TKey> s in seen)
                    if (s.SetEquals(keys))
                        return;
                seen.Add(keys);
                outSets.Add(set);
            }
            List<T> Without(IList<T> set, IList<T> drop)
            {
                var o = new List<T>(set.Count);
                foreach (T t in set)
                {
                    bool gone = false;
                    foreach (T d in drop)
                        gone |= cmp.Equals(key(t), key(d));
                    if (!gone)
                        o.Add(t);
                }
                return o;
            }
            List<T> With(IList<T> set, IList<T> add)
            {
                var o = new List<T>(set);
                foreach (T a in add)
                {
                    bool has = false;
                    foreach (T t in o)
                        has |= cmp.Equals(key(t), key(a));
                    if (!has)
                        o.Add(a);
                }
                return o;
            }
            var own = new List<T>(walker);
            Note(own);   // the walker's own set: left out of the answer below
            var starts = new List<List<T>> { own };
            List<T> follower = Without(own, new[] { groupMember });
            if (follower.Count != own.Count)
                starts.Add(follower);
            foreach (List<T> start in starts)
            {
                if (start != own)
                    Note(start);
                List<T> off = Without(start, grounded);
                Note(off);
                List<T> seated = With(off, seat);
                Note(seated);
                List<T> hid = With(seated, new[] { hidden });
                Note(hid);
                Note(Without(hid, cleared));
            }
            outSets.RemoveAt(0);
            return outSets;
        }

        /// <summary>The component set of a list without <paramref name="remove"/> and with each of <paramref name="add"/> once, compared by
        /// <paramref name="key"/> (the type index: an access mode never makes two types). Order kept; an added type goes to the end.</summary>
        public static List<T> SwapTypes<T, TKey>(IList<T> types, Func<T, TKey> key, T remove, T[] add)
        {
            var cmp = EqualityComparer<TKey>.Default;
            TKey gone = key(remove);
            var outList = new List<T>(types.Count + add.Length);
            foreach (T t in types)
                if (!cmp.Equals(key(t), gone))
                    outList.Add(t);
            foreach (T a in add)
            {
                bool has = false;
                foreach (T t in outList)
                    has |= cmp.Equals(key(t), key(a));
                if (!has)
                    outList.Add(a);
            }
            return outList;
        }
    }

    /// <summary>A packed spine over managed arrays (the host twin of SkiCarrierSystem's Burst spine; same Locate, same interpolation):
    /// positions and half widths linear between samples, the tangent interpolated between the vertex tangents.</summary>
    public struct UniformSpine : ISpineSource
    {
        public float2[] Pos;
        public float2[] Tan;
        public float[] Half;
        public float Step;

        public UniformSpine(float2[] pos, float2[] tan, float[] half, float step)
        {
            Pos = pos;
            Tan = tan;
            Half = half;
            Step = step;
        }

        /// <summary>Packs a source spine (SkiCarrierRules.Pack).</summary>
        public static UniformSpine Of<TSpine>(ref TSpine source) where TSpine : ISpineSource
        {
            SkiCarrierRules.Pack(ref source, out float2[] pos, out float2[] tan, out float[] half, out float step);
            return new UniformSpine(pos, tan, half, step);
        }

        public float LengthM => Pos == null || Pos.Length < 2 ? 0f : Step * (Pos.Length - 1);

        public void Sample(float s, out float2 position, out float2 tangent, out float halfWidthM)
        {
            SkiCarrierRules.Locate(s, Step, Pos.Length, LengthM, out int i, out float t);
            if (Pos.Length < 2)
            {
                position = Pos.Length > 0 ? Pos[0] : float2.zero;
                tangent = new float2(0f, 1f);
                halfWidthM = Half.Length > 0 ? Half[0] : 0f;
                return;
            }
            position = math.lerp(Pos[i], Pos[i + 1], t);
            tangent = math.normalizesafe(math.lerp(Tan[i], Tan[i + 1], t), SpineMath.Tangent(Pos[i], Pos[i + 1]));
            halfWidthM = math.lerp(Half[i], Half[i + 1], t);
        }
    }
}
