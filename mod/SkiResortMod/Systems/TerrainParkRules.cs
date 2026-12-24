// Pure rules of the terrain parks. A terrain park is a groomed
// trail with TrailRules.FlagPark; its features are the saved SkiTrailFeature buffer (what and where); the props are derived and never saved
// (ParkFeatureSystem stands them from these rules). Everything a system, the tool or the hub needs about a feature comes from here, so
// tests/TrailBatch (TB-PK*) pins it:
//   * the feature table (the A1 manifest, assets/blender/park_features.manifest.json: footprint_m, min_trail_width_m,
//     grade_pct, prefab names), prices and upkeep;
//   * placement validation: the footprint inside the trail with WallClearM to each wall (= the manifest's min trail width
//     W + 2 x 1.5 m), GapM of snow between features (GapRailBoxM between rails and boxes), the per-size grade window, the halfpipe rules
//     (a straight or gently curving section, PipeGradeMinPct-PipeGradeMaxPct, ground within PipeEvenM of a fitted plane, snow guns), StationClearM from a lift
//     station and LineClearM from a lift line chord, at most MaxPerTrail features;
//   * Auto line (deterministic from the spine, never a halfpipe), the re-projection after a section edit (Distribute: an untouched
//     feature keeps its cm, one off the new corridor is dropped and refunded), the pose (pitched to a least-squares line through 5
//     terrain samples, rolled to the cross slope), the seasonal stand rule, the park size and the entrance gate slot;
//   * the halfpipe's dressing: SkiPisteFloodlightTall masts in pairs along both decks on a lit trail, aimed
//     into the pipe (MastAimRules, the lit-trail mast aim), and flags at the pipe's four corners (the vanilla pole plus its cloth). Never
//     saved. Along the pipe its masts replace the lit trail's own wall masts (PipeMastPoints, ParkMastKeepM: TrailPropRules skips them);
//   * the stand pass's pure half: StandKey and StandPlan read the trail's LIVE flags (the trail cache is rebuilt on
//     an edit only, and the snow model flips FlagOpen without one), and the height check compares the terrain under each anchor with the
//     terrain there at stand time (Anchors, Drifted), never with the fitted pose height;
//   * an edit re-checks every kept feature against the new shape (Revalidate): a feature that no longer fits is dropped
//     and refunded like one off the corridor.
// Frame: a feature's origin is its takeoff start on the feature lane at grade; prefab +Z points uphill; the feature
// runs to prefab z = -L. Lateral offset: + = left of the skiing direction (the trail's leftN).
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One feature row of the table (a palette entry).</summary>
    public sealed class ParkSpec
    {
        public byte Kind, Size;
        /// <summary>The object prefab (A1 manifest object_prefab).</summary>
        public string Prefab;
        /// <summary>The hub string key (LocaleEN "SkiResort.Park.*").</summary>
        public string Key;
        /// <summary>Footprint at grade: length along the fall line and width (A1 manifest footprint_m).</summary>
        public float LengthM, WidthM;
        /// <summary>The grade window (%) of the spine under the footprint (A1 manifest grade_pct).</summary>
        public float GradeMinPct, GradeMaxPct;
        /// <summary>One-time price and the monthly upkeep in season (design table 2.4).</summary>
        public int Price, Upkeep;
        /// <summary>The park size this feature makes (1 S, 2 M, 3 L).</summary>
        public int SizeClass;
        /// <summary>The snow kept clear before and after it (GapM, GapRailBoxM for rails and boxes).</summary>
        public float GapM;
        /// <summary>The A1 manifest's min_trail_width_m (footprint W + 2 x WallClearM), for the readout.</summary>
        public float MinTrailWidthM => WidthM + 2f * TerrainParkRules.WallClearM;
    }

    /// <summary>A feature on the float side (never saved): its arc along the spine (the takeoff), its lateral offset (+ left of the skiing
    /// direction), kind, size, flags and paid. Index = its index in the trail's SkiTrailFeature buffer.</summary>
    public struct ParkItem
    {
        public byte Kind, Size;
        public float AtM, LateralM;
        public int Flags, Paid;
        public int Index;
    }

    /// <summary>Why a known feature does not stand (TerrainParkRules.WaitOf).</summary>
    public enum ParkWait : byte { None = 0, NoGuns = 1, NoSnow = 2 }

    /// <summary>One feature's wait, for the hub row and the hover: why, the trail's snow under it now (m, -1 = not measured yet) and the
    /// open depth it waits for (m).</summary>
    public struct ParkWaitInfo
    {
        public ParkWait Why;
        public float NowM, NeedM;
    }

    /// <summary>A placement refusal (the tool's readout key: LocaleEN "SkiResort.Park.REFUSE_*").</summary>
    public enum ParkRefusal : byte
    {
        None = 0, NotGroomed, Unknown, Cap, OffTrail, Narrow, Gap, Flat, Steep, PipeBend, PipeUneven, PipeGuns, Station, LiftLine,
        // the halfpipe's earthworks (PipeEarthworks): the bed too deep, its skirt reaches water, a building, another trail or land outside
        // the city, the ground could not be shaped
        PipeDeep, PipeWater, PipeBuilding, PipeGround, PipeTrail, PipeLand,
    }

    /// <summary>How Check judges a halfpipe's ground. Earthworks: the pipe will shape its bed (PipeEarthworks), so only the bed's depth
    /// counts (EarthMaxM). Natural: the ground as it is (the grade window and PipeEvenM): a kept pipe must still sit on its bed, and a map
    /// whose heightmap the mod cannot write builds pipes on the natural ground.</summary>
    public enum PipeMode : byte
    {
        Natural = 0, Earthworks,
    }

    /// <summary>What Check measured on the way to its verdict (the readout and the refusal log): the fitted grade, the halfpipe's unevenness
    /// and bend. Has* = the value was measured (a rule that never ran leaves it unset).</summary>
    public struct ParkMeasure
    {
        public float GradePct, UnevenM, BendDeg;
        public bool HasGrade, HasUneven, HasBend;
        /// <summary>The halfpipe's bed (PipeMode.Earthworks): its depth (the largest cut or fill) and pitch.</summary>
        public float DepthM, PitchPct;
        public bool HasDepth;

        public string Describe() =>
            (HasGrade ? $"grade {GradePct:F1} %" : "grade -") + (HasBend ? $", bend {BendDeg:F1} deg" : "") + (HasUneven ? $", uneven {UnevenM:F2} m" : "") +
            (HasDepth ? $", bed depth {DepthM:F1} m at {PitchPct:F1} %" : "");
    }

    /// <summary>A feature's derived pose: the prefab's origin and rotation, the downhill axis in plan and the fitted grade / roll.</summary>
    public struct ParkPose
    {
        public float3 Pos;
        public quaternion Rot;
        public float2 Axis;
        public float GradePct, RollRad;
    }

    /// <summary>A never-saved dressing prop of a halfpipe (a mast or a flag): prefab, plan position, the facing (unit, plan).</summary>
    public struct ParkDress
    {
        public string Prefab;
        public float2 Pos;
        public float2 Fwd;
        public bool Mast;
    }

    public static class TerrainParkRules
    {
        // ---- SkiTrailFeature.m_Kind (saved: never renumber). 0 = unknown.
        public const byte KindKicker = 1, KindRailFlat = 2, KindRailKink = 3, KindBox = 4, KindBoxWide = 5, KindPipe = 6;

        // ---- SkiTrailFeature.m_Flags bits (saved). The rest reserved, kept as read.
        public const int FeatureFlagLateral = 1 << 0;   // placed off the feature lane by hand (Alt): the lateral offset is kept on edits
        public const int FeatureFlagMirrored = 1 << 1;  // reserved for a mirrored feature (none mirrors in 1.1)

        // ---- placement
        public const float WallClearM = 1.5f;           // snow between a footprint and each wall
        public const float GapM = 12f;                  // snow between one feature's landing and the next one's takeoff
        public const float GapRailBoxM = 8f;            // ... between rails and boxes
        public const int MaxPerTrail = 30;              // the tool's cap
        public const float CorridorExtraM = 5f;         // an edit keeps a feature within half the width + this of the new spine
        public const float StationClearM = 20f;         // the gantry clearances (PIPELINE.md, junction signs)
        public const float LineClearM = 8f;
        // A halfpipe is straight; the trail around it may curve gently. The trail's heading, smoothed over PipeHeadingWindowM, stays
        // within PipeBendDeg of the pipe's axis along its length. On a centered arc of radius R the ends turn L / 2R: 25 degrees on the
        // 120 m pipe is a radius of 138 m. The earthworks dig a straight bed whatever the trail does, so the limit only keeps the pipe
        // reading as part of the trail; a sharper curve or a kink turns visibly away from it. The corridor rule (Narrow) still keeps the
        // straight footprint inside the walls.
        public const float PipeBendDeg = 25f;
        public const float PipeHeadingWindowM = 10f;
        // The halfpipe's grade window over its 120 m. FIS superpipes are shaped to 15-18 degrees (27-32 %). The window is wider on purpose:
        // 18 % (about 10 degrees) is a gentle mini-pipe pitch (unverified) that still carries a rider wall to wall, and 45 % is every
        // feature's steepest (the kickers' max). A narrower window over 120 m of natural ground refuses ordinary trails.
        public const float PipeGradeMinPct = 18f, PipeGradeMaxPct = 45f;
        // ... ground within this of a plane fitted over the footprint (9 x 3 samples across all 35 m). A convex break-over alone leaves
        // 1-2 m on natural ground; 3 m keeps out a ridge or a gully, not an ordinary slope.
        public const float PipeEvenM = 3.0f;
        public const float SampleStepM = 2f;            // the footprint check samples along its length
        public const float MaxRollRad = 0.35f;          // a feature rolls at most 20 degrees to the cross slope

        // ---- Auto line and the gate
        public const float AutoFirstM = 25f;            // the first feature: the gate 15 m in, then 10 m to the first takeoff
        public const float AutoStepM = 5f;              // nothing fits here: try again this far down
        public const float GateAboveM = 10f;            // the entrance gate this far above the first feature

        // ---- the halfpipe's dressing: masts and flags just outside the berm toe (toe at x = 18.25 m)
        public const string MastPrefab = "SkiPisteFloodlightTall";
        public const float DressOutM = 19.75f;          // from the pipe's center line: 1.5 m outside the berm toe
        public const float MastEndM = 10f;              // the first and last pair this far from the pipe's ends
        public const float MastSpacingM = 27.5f;        // pairs about every 25-30 m (spread evenly between the end pairs)
        /// <summary>The flag prefab (vanilla first): the first of these that is loaded; none loaded = no flags, one log line.</summary>
        // vanilla StaticObjectPrefabs (the vanilla prefab dump, 1.7.0f1): FlagPole01 is the bare pole (mesh bounds 0.34 x 9.55 m high), its
        // flag is the separate FlagPole01_Clt (the cloth alone, 7.9-9.2 m up, 2.2 m along +Z, same origin); 02 the same at 9.43 m. Neither
        // has an ObjectSubObjects component (only SubObjectDefaultProbability), so a never-saved pole makes no saved child.
        public static readonly string[] FlagPrefabs = { "FlagPole01", "FlagPole02" };
        public const string FlagClothSuffix = "_Clt";
        public static string FlagCloth(string pole) => pole == null ? null : pole + FlagClothSuffix;
        /// <summary>A lit trail's own wall mast keeps this far from a halfpipe mast (TrailPropRules): the pipe's pairs light that section.
        /// Half the pipe's pair spacing plus 1 m, so a wall near the pipe's decks gets none along it; above TrailPropRules.MinSpacingM, so
        /// no two masts stand closer than the closest wall spacing.</summary>
        public const float ParkMastKeepM = TrailPropRules.ParkMastKeepM;   // = MastSpacingM * 0.5f + 1f (TB-PK12f)
        /// <summary>The height check's limit (ParkFeatureSystem every HeightCheckS): the terrain under an anchor moved this much since the stand.</summary>
        public const float HeightDriftM = 0.25f;
        /// <summary>An edit's re-check of a kept feature allows this much (cm rounding of the saved place must never drop an untouched one).</summary>
        public const float KeptSlackM = 0.05f, KeptSlackPct = 0.25f;

        public const string GatePrefabS = "SkiParkGateS", GatePrefabM = "SkiParkGateM", GatePrefabL = "SkiParkGateL";

        // The table (A1 manifest v3 + design table 2.4). Palette order = the tool's picker order.
        public static readonly ParkSpec[] Palette =
        {
            new ParkSpec { Kind = KindKicker, Size = 0, Prefab = "SkiParkKickerS", Key = "KICKER_S", LengthM = 18f, WidthM = 7.23f, GradeMinPct = 8f, GradeMaxPct = 45f, Price = 1500, Upkeep = 60, SizeClass = 1, GapM = GapM },
            new ParkSpec { Kind = KindKicker, Size = 1, Prefab = "SkiParkKickerM", Key = "KICKER_M", LengthM = 30f, WidthM = 10.54f, GradeMinPct = 14f, GradeMaxPct = 45f, Price = 3000, Upkeep = 120, SizeClass = 2, GapM = GapM },
            new ParkSpec { Kind = KindKicker, Size = 2, Prefab = "SkiParkKickerL", Key = "KICKER_L", LengthM = 45f, WidthM = 14.72f, GradeMinPct = 20f, GradeMaxPct = 45f, Price = 6000, Upkeep = 240, SizeClass = 3, GapM = GapM },
            new ParkSpec { Kind = KindRailFlat, Size = 0, Prefab = "SkiParkRailFlat", Key = "RAIL", LengthM = 10f, WidthM = 4.07f, GradeMinPct = 8f, GradeMaxPct = 45f, Price = 2500, Upkeep = 40, SizeClass = 1, GapM = GapRailBoxM },
            new ParkSpec { Kind = KindRailKink, Size = 0, Prefab = "SkiParkRailKink", Key = "RAIL_KINK", LengthM = 12f, WidthM = 4.33f, GradeMinPct = 8f, GradeMaxPct = 45f, Price = 3500, Upkeep = 40, SizeClass = 2, GapM = GapRailBoxM },
            new ParkSpec { Kind = KindBox, Size = 0, Prefab = "SkiParkBox", Key = "BOX", LengthM = 8f, WidthM = 4.19f, GradeMinPct = 8f, GradeMaxPct = 45f, Price = 2000, Upkeep = 40, SizeClass = 1, GapM = GapRailBoxM },
            new ParkSpec { Kind = KindBoxWide, Size = 0, Prefab = "SkiParkBoxWide", Key = "BOX_WIDE", LengthM = 8f, WidthM = 4.94f, GradeMinPct = 8f, GradeMaxPct = 45f, Price = 2000, Upkeep = 40, SizeClass = 1, GapM = GapRailBoxM },
            new ParkSpec { Kind = KindPipe, Size = 0, Prefab = "SkiParkPipe", Key = "PIPE", LengthM = 120f, WidthM = 35.29f, GradeMinPct = PipeGradeMinPct, GradeMaxPct = PipeGradeMaxPct, Price = 40000, Upkeep = 1500, SizeClass = 3, GapM = GapM },
        };

        /// <summary>Palette indices of the halfpipe and the kickers (the Auto line lists).</summary>
        public const int PickKickerS = 0, PickKickerM = 1, PickKickerL = 2, PickRail = 3, PickRailKink = 4, PickBox = 5, PickBoxWide = 6, PickPipe = 7;

        /// <summary>Every prefab a park can stand (features, gates, masts); flags separately (FlagPrefabs).</summary>
        public static string[] AllPrefabs()
        {
            var all = new List<string>();
            foreach (ParkSpec s in Palette)
                all.Add(s.Prefab);
            all.Add(MastPrefab);
            foreach (string f in FlagPrefabs)
            {
                all.Add(f);
                all.Add(FlagCloth(f));
            }
            return all.ToArray();
        }

        /// <summary>The palette index of a saved kind and size; -1 for an unknown kind (kept as read, never stood).</summary>
        public static int PickOf(byte kind, byte size)
        {
            for (int i = 0; i < Palette.Length; i++)
                if (Palette[i].Kind == kind && (kind != KindKicker || Palette[i].Size == size))
                    return i;
            return -1;
        }

        public static ParkSpec SpecOf(byte kind, byte size)
        {
            int i = PickOf(kind, size);
            return i < 0 ? null : Palette[i];
        }

        /// <summary>The gate prefab of a park size (1 S, 2 M, 3 L); null for none.</summary>
        public static string GatePrefab(int sizeClass) =>
            sizeClass == 1 ? GatePrefabS : sizeClass == 2 ? GatePrefabM : sizeClass == 3 ? GatePrefabL : null;

        /// <summary>Snow between two features: GapRailBoxM when both are rails or boxes, else GapM.</summary>
        public static float GapBetween(ParkSpec a, ParkSpec b) => math.max(a.GapM, b.GapM);

        /// <summary>Can this trail kind be a terrain park (groomed only: real parks are groomed and shaped)?</summary>
        public static bool ParkKind(byte trailKind) => trailKind == TrailRules.TrailGroomed;

        // ------------------------------------------------------------------------------------------------------------ the saved side

        /// <summary>The float side of a trail's features on <paramref name="s"/>: each takeoff projected onto the spine (arc, signed
        /// lateral; a feature not placed by hand sits on the lane, lateral 0).</summary>
        public static List<ParkItem> Items(TrailShape s, IList<SkiTrailFeature> saved)
        {
            var items = new List<ParkItem>(saved?.Count ?? 0);
            if (s == null || s.Count < 2 || saved == null)
                return items;
            for (int i = 0; i < saved.Count; i++)
            {
                SkiTrailFeature f = saved[i];
                Project(s, new float2(TrailRules.FromCm(f.m_X), TrailRules.FromCm(f.m_Z)), out float at, out float lat, out float _);
                items.Add(new ParkItem
                {
                    Kind = f.m_Kind, Size = f.m_Size, AtM = at, LateralM = (f.m_Flags & FeatureFlagLateral) != 0 ? lat : 0f, Flags = f.m_Flags,
                    Paid = f.m_Paid, Index = i,
                });
            }
            return items;
        }

        /// <summary>The closest spine point to <paramref name="p"/>: its arc, the signed lateral distance (+ left of the skiing direction) and
        /// the full width there. Returns the distance.</summary>
        public static float Project(TrailShape s, float2 p, out float atM, out float lateralM, out float widthM)
        {
            float best = float.MaxValue, run = 0f;
            atM = lateralM = widthM = 0f;
            for (int i = 1; i < s.Count; i++)
            {
                float2 a = s.Pos[i - 1], b = s.Pos[i];
                float2 ab = b - a;
                float len2 = math.lengthsq(ab);
                float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
                float2 q = a + ab * t;
                float d = math.distance(p, q);
                float seg = math.sqrt(len2);
                if (d < best)
                {
                    best = d;
                    atM = run + seg * t;
                    widthM = math.lerp(s.Width[i - 1], s.Width[i], t);
                    float cross = ab.x * (p.y - a.y) - ab.y * (p.x - a.x);   // > 0: p left of the segment
                    lateralM = cross >= 0f ? d : -d;
                }
                run += seg;
            }
            return best;
        }

        /// <summary>The plan point at arc <paramref name="atM"/> offset <paramref name="lateralM"/> to the left of the skiing direction.</summary>
        public static float2 PlanAt(TrailShape s, float[] arc, float atM, float lateralM)
        {
            float2 p = TrailRules.PointAt(s.Pos, arc, atM);
            if (lateralM == 0f)
                return p;
            return p + LeftAt(s, arc, atM) * lateralM;
        }

        /// <summary>The unit left normal of the spine at arc <paramref name="atM"/> (left of the skiing direction).</summary>
        public static float2 LeftAt(TrailShape s, float[] arc, float atM)
        {
            int k = TrailRules.SegmentAt(arc, atM);
            float2 t = s.Pos[k + 1] - s.Pos[k];
            float len = math.length(t);
            t = len > 1e-6f ? t / len : new float2(0f, 1f);
            return new float2(-t.y, t.x);
        }

        /// <summary>The trail's full width at arc <paramref name="atM"/>.</summary>
        public static float WidthAt(TrailShape s, float[] arc, float atM)
        {
            int k = TrailRules.SegmentAt(arc, atM);
            float seg = arc[k + 1] - arc[k];
            float f = seg > 1e-6f ? math.saturate((atM - arc[k]) / seg) : 0f;
            return math.lerp(s.Width[k], s.Width[k + 1], f);
        }

        /// <summary>The saved element of a feature placed at <paramref name="it"/> on <paramref name="s"/>.</summary>
        public static SkiTrailFeature ToSaved(TrailShape s, float[] arc, ParkItem it)
        {
            float2 p = PlanAt(s, arc, it.AtM, (it.Flags & FeatureFlagLateral) != 0 ? it.LateralM : 0f);
            return SkiTrailFeature.New(TrailRules.ToCm(p.x), TrailRules.ToCm(p.y), it.Kind, it.Size, it.Flags, it.Paid); // SPARE-OK: a newly bought feature, never over a stored one
        }

        // ------------------------------------------------------------------------------------------------------------ validation

        /// <summary>Why <paramref name="cand"/> cannot stand on the trail (None = it can). <paramref name="others"/>: the trail's features
        /// (the one at <paramref name="skip"/> left out: a moved feature). <paramref name="height"/> null skips the grade and evenness
        /// checks (no terrain). <paramref name="stations"/> (lift stations, plan) and <paramref name="lines"/> (lift line chords, xy -> zw)
        /// may be null.</summary>
        public static ParkRefusal Check(TrailShape s, float[] arc, byte trailKind, int trailFlags, Func<float2, float> height, IList<ParkItem> others,
            int skip, ParkItem cand, IList<float2> stations, IList<float4> lines) =>
            Check(s, arc, trailKind, trailFlags, height, others, skip, cand, stations, lines, false);

        /// <summary>Check with <paramref name="kept"/>: the re-check of a feature already built (Revalidate) allows KeptSlackM and KeptSlackPct.</summary>
        public static ParkRefusal Check(TrailShape s, float[] arc, byte trailKind, int trailFlags, Func<float2, float> height, IList<ParkItem> others,
            int skip, ParkItem cand, IList<float2> stations, IList<float4> lines, bool kept) =>
            Check(s, arc, trailKind, trailFlags, height, others, skip, cand, stations, lines, kept, out ParkMeasure _);

        /// <summary>Check with what it measured (<paramref name="m"/>: the readout's numbers and the refusal log's), the pipe's ground natural.</summary>
        public static ParkRefusal Check(TrailShape s, float[] arc, byte trailKind, int trailFlags, Func<float2, float> height, IList<ParkItem> others,
            int skip, ParkItem cand, IList<float2> stations, IList<float4> lines, bool kept, out ParkMeasure m) =>
            Check(s, arc, trailKind, trailFlags, height, others, skip, cand, stations, lines, kept, PipeMode.Natural, out m);

        /// <summary>Check with the halfpipe's ground rule (<paramref name="pipe"/>; a kept feature is always judged Natural: it stands on
        /// the bed it was built with).</summary>
        public static ParkRefusal Check(TrailShape s, float[] arc, byte trailKind, int trailFlags, Func<float2, float> height, IList<ParkItem> others,
            int skip, ParkItem cand, IList<float2> stations, IList<float4> lines, bool kept, PipeMode pipe, out ParkMeasure m)
        {
            bool earth = cand.Kind == KindPipe && pipe == PipeMode.Earthworks && !kept;
            m = default;
            float slack = kept ? KeptSlackM : 0f, slackPct = kept ? KeptSlackPct : 0f;
            if (!ParkKind(trailKind))
                return ParkRefusal.NotGroomed;
            ParkSpec spec = SpecOf(cand.Kind, cand.Size);
            if (spec == null)
                return ParkRefusal.Unknown;
            int count = 0;
            if (others != null)
                for (int i = 0; i < others.Count; i++)
                    if (i != skip)
                        count++;
            if (count >= MaxPerTrail)
                return ParkRefusal.Cap;
            if (s == null || s.Count < 2 || arc == null)
                return ParkRefusal.OffTrail;
            float len = arc[arc.Length - 1];
            if (cand.AtM < -slack || cand.AtM + spec.LengthM > len + 0.01f + slack)
                return ParkRefusal.OffTrail;

            // the footprint inside the walls with WallClearM (the min trail width rule), sampled along its length on both sides
            Frame(s, arc, cand.AtM, cand.LateralM, spec.LengthM, out float2 origin, out float2 axis);
            float2 left = new float2(-axis.y, axis.x);
            int steps = math.max(1, (int)math.ceil(spec.LengthM / SampleStepM));
            for (int k = 0; k <= steps; k++)
            {
                float t = spec.LengthM * k / steps;
                float2 c = origin + axis * t;
                for (int side = -1; side <= 1; side += 2)
                {
                    float2 p = c + left * (side * spec.WidthM * 0.5f);
                    float d = TrailRules.DistanceToSpine(s, p, out float _, out float w);
                    if (d > w * 0.5f - WallClearM + 0.01f + slack)
                        return ParkRefusal.Narrow;
                }
            }

            // snow between features (a side-by-side line clear of this one's footprint is fine)
            if (others != null)
                for (int i = 0; i < others.Count; i++)
                {
                    if (i == skip)
                        continue;
                    ParkSpec o = SpecOf(others[i].Kind, others[i].Size);
                    if (o == null)
                        continue;
                    float g = math.max(0f, GapBetween(spec, o) - slack);
                    bool alongOverlap = cand.AtM - g < others[i].AtM + o.LengthM - 0.01f && others[i].AtM < cand.AtM + spec.LengthM + g - 0.01f;
                    bool sideOverlap = math.abs(cand.LateralM - others[i].LateralM) < (spec.WidthM + o.WidthM) * 0.5f + WallClearM;
                    if (alongOverlap && sideOverlap)
                        return ParkRefusal.Gap;
                }

            // the grade under the footprint (per size), the halfpipe's own rules (the earthworks pitch the pipe's bed into its window)
            if (height != null && !earth)
            {
                Fit(origin, axis, spec.LengthM, height, out float _, out float grade);
                float pct = grade * 100f;
                m.GradePct = pct;
                m.HasGrade = true;
                if (pct < spec.GradeMinPct - 0.01f - slackPct)
                    return ParkRefusal.Flat;
                if (pct > spec.GradeMaxPct + 0.01f + slackPct)
                    return ParkRefusal.Steep;
            }
            if (cand.Kind == KindPipe)
            {
                m.BendDeg = MaxBendDeg(s, arc, cand.AtM, spec.LengthM, axis);
                m.HasBend = true;
                if (m.BendDeg > PipeBendDeg)
                    return ParkRefusal.PipeBend;
                if (height != null && earth)
                {
                    PipeBed bed = PipeEarthworks.Solve(origin, axis, spec.LengthM, spec.WidthM, spec.GradeMinPct, spec.GradeMaxPct, height);
                    m.GradePct = bed.FitGradePct;
                    m.HasGrade = true;
                    m.DepthM = bed.DepthM;
                    m.PitchPct = bed.PitchPct;
                    m.HasDepth = true;
                    // the readout names the depth and the slope: a flat or steep slope alone never refuses, only the bed it would need
                    if (bed.DepthM > PipeEarthworks.EarthMaxM)
                        return ParkRefusal.PipeDeep;
                }
                else if (height != null)
                {
                    m.UnevenM = Unevenness(origin, axis, spec.LengthM, spec.WidthM, height);
                    m.HasUneven = true;
                    if (m.UnevenM > PipeEvenM + slack)
                        return ParkRefusal.PipeUneven;
                }
                if ((trailFlags & TrailRules.FlagSnowmaking) == 0)
                    return ParkRefusal.PipeGuns;
            }

            // lift stations and lift lines
            float2[] box = Box(origin, axis, spec.LengthM, spec.WidthM);
            if (stations != null)
                for (int i = 0; i < stations.Count; i++)
                    if (PointToBox(stations[i], box) < StationClearM - slack)
                        return ParkRefusal.Station;
            if (lines != null)
                for (int i = 0; i < lines.Count; i++)
                    if (SegmentToBox(lines[i].xy, lines[i].zw, box) < LineClearM - slack)
                        return ParkRefusal.LiftLine;
            return ParkRefusal.None;
        }

        /// <summary>A feature's frame in plan: its origin (the takeoff on its lane) and the downhill axis (the chord from the takeoff to the
        /// end of its footprint, so a straight feature on a bend follows the bend's mean direction).</summary>
        public static void Frame(TrailShape s, float[] arc, float atM, float lateralM, float lengthM, out float2 origin, out float2 axis)
        {
            float len = arc[arc.Length - 1];
            origin = PlanAt(s, arc, atM, lateralM);
            float2 end = PlanAt(s, arc, math.min(len, atM + lengthM), lateralM);
            float2 d = end - origin;
            float l = math.length(d);
            if (l > 1e-3f)
            {
                axis = d / l;
                return;
            }
            float2 left = LeftAt(s, arc, atM);
            axis = new float2(left.y, -left.x);
        }

        /// <summary>The least-squares line through 5 terrain samples along the footprint: the height at the origin and the grade
        /// (drop per meter, + = downhill).</summary>
        public static void Fit(float2 origin, float2 axis, float lengthM, Func<float2, float> height, out float originY, out float grade)
        {
            double st = 0, sh = 0, stt = 0, sth = 0;
            const int n = 5;
            for (int k = 0; k < n; k++)
            {
                double t = lengthM * k / (n - 1);
                double h = height(origin + axis * (float)t);
                st += t;
                sh += h;
                stt += t * t;
                sth += t * h;
            }
            double den = n * stt - st * st;
            double b = den > 1e-9 ? (n * sth - st * sh) / den : 0.0;
            double a = (sh - b * st) / n;
            originY = (float)a;
            grade = (float)-b;
        }

        /// <summary>The largest angle (degrees) between the feature's axis and the spine's heading over [atM, atM + lengthM]. The heading
        /// at a point is the chord over PipeHeadingWindowM around it (clamped to the trail), so the drawn stroke's small wiggles between
        /// spine points do not read as a bend.</summary>
        public static float MaxBendDeg(TrailShape s, float[] arc, float atM, float lengthM, float2 axis)
        {
            float worst = 0f, len = arc[arc.Length - 1], half = PipeHeadingWindowM * 0.5f;
            int steps = math.max(1, (int)math.ceil(lengthM / 5f));
            for (int k = 0; k <= steps; k++)
            {
                float at = math.min(len, atM + lengthM * k / steps);
                float2 d = TrailRules.PointAt(s.Pos, arc, math.min(len, at + half)) - TrailRules.PointAt(s.Pos, arc, math.max(0f, at - half));
                float l = math.length(d);
                if (!(l > 1e-3f))
                    continue;
                float c = math.clamp(math.dot(d / l, axis), -1f, 1f);
                worst = math.max(worst, math.degrees(math.acos(c)));
            }
            return worst;
        }

        /// <summary>The largest distance of the ground from a plane fitted over the footprint (5 x 3 samples): the halfpipe's evenness.</summary>
        public static float Unevenness(float2 origin, float2 axis, float lengthM, float widthM, Func<float2, float> height)
        {
            float2 left = new float2(-axis.y, axis.x);
            var t = new List<double>();
            var x = new List<double>();
            var h = new List<double>();
            for (int i = 0; i <= 8; i++)
                for (int j = -1; j <= 1; j++)
                {
                    double tt = lengthM * i / 8.0, xx = j * widthM * 0.5;
                    t.Add(tt);
                    x.Add(xx);
                    h.Add(height(origin + axis * (float)tt + left * (float)xx));
                }
            // normal equations for h = a + b t + c x (x is symmetric around 0, so c decouples)
            int n = t.Count;
            double st = 0, sh = 0, stt = 0, sth = 0, sxx = 0, sxh = 0;
            for (int i = 0; i < n; i++)
            {
                st += t[i];
                sh += h[i];
                stt += t[i] * t[i];
                sth += t[i] * h[i];
                sxx += x[i] * x[i];
                sxh += x[i] * h[i];
            }
            double den = n * stt - st * st;
            double b = den > 1e-9 ? (n * sth - st * sh) / den : 0.0;
            double a = (sh - b * st) / n;
            double c = sxx > 1e-9 ? sxh / sxx : 0.0;
            double worst = 0;
            for (int i = 0; i < n; i++)
                worst = Math.Max(worst, Math.Abs(h[i] - (a + b * t[i] + c * x[i])));
            return (float)worst;
        }

        /// <summary>The footprint's four corners (plan): takeoff left, takeoff right, end right, end left.</summary>
        public static float2[] Box(float2 origin, float2 axis, float lengthM, float widthM)
        {
            float2 left = new float2(-axis.y, axis.x) * (widthM * 0.5f);
            float2 end = origin + axis * lengthM;
            return new[] { origin + left, origin - left, end - left, end + left };
        }

        private static bool Inside(float2 p, float2[] box)
        {
            bool sign = false, set = false;
            for (int i = 0; i < 4; i++)
            {
                float2 a = box[i], b = box[(i + 1) & 3];
                float cross = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                if (math.abs(cross) < 1e-6f)
                    continue;
                bool s = cross > 0f;
                if (set && s != sign)
                    return false;
                sign = s;
                set = true;
            }
            return true;
        }

        private static float PointToSegment(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.lengthsq(ab);
            float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.distance(p, a + ab * t);
        }

        /// <summary>Plan distance from a point to the footprint (0 inside).</summary>
        public static float PointToBox(float2 p, float2[] box)
        {
            if (Inside(p, box))
                return 0f;
            float d = float.MaxValue;
            for (int i = 0; i < 4; i++)
                d = math.min(d, PointToSegment(p, box[i], box[(i + 1) & 3]));
            return d;
        }

        /// <summary>Plan distance from a segment to the footprint (0 when they touch).</summary>
        public static float SegmentToBox(float2 a, float2 b, float2[] box)
        {
            if (Inside(a, box) || Inside(b, box))
                return 0f;
            float d = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                float2 c = box[i], e = box[(i + 1) & 3];
                if (Crosses(a, b, c, e))
                    return 0f;
                d = math.min(d, math.min(math.min(PointToSegment(a, c, e), PointToSegment(b, c, e)),
                    math.min(PointToSegment(c, a, b), PointToSegment(e, a, b))));
            }
            return d;
        }

        private static bool Crosses(float2 p1, float2 p2, float2 q1, float2 q2)
        {
            float d1 = Cross(q2 - q1, p1 - q1), d2 = Cross(q2 - q1, p2 - q1), d3 = Cross(p2 - p1, q1 - p1), d4 = Cross(p2 - p1, q2 - p1);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        // ------------------------------------------------------------------------------------------------------------ Auto line

        /// <summary>The palette picks Auto line cycles through for a rating band: green = S kickers, wide boxes, flat rails;
        /// blue = S and M kickers, rails, boxes; black and steeper = M and L kickers, kinked rails. Never a halfpipe.</summary>
        public static int[] AutoPicks(SlopeBand band)
        {
            switch (band)
            {
                case SlopeBand.Flat:
                case SlopeBand.Green:
                    return new[] { PickKickerS, PickBoxWide, PickRail };
                case SlopeBand.Blue:
                    return new[] { PickKickerS, PickRail, PickKickerM, PickBox };
                default:
                    return new[] { PickKickerM, PickRailKink, PickKickerL };
            }
        }

        /// <summary>Auto line: fills the trail from AutoFirstM down, the band's picks in turn, GapM of snow after each, around
        /// the features already there (kept). Deterministic from the inputs: the preview equals the result. Adds to <paramref name="into"/>
        /// (new items with Paid = the price, Index -1).</summary>
        public static void AutoLine(TrailShape s, float[] arc, byte trailKind, int trailFlags, SlopeBand band, Func<float2, float> height,
            IList<ParkItem> existing, IList<float2> stations, IList<float4> lines, List<ParkItem> into)
        {
            into.Clear();
            if (s == null || s.Count < 2 || !ParkKind(trailKind))
                return;
            var all = new List<ParkItem>(existing ?? Array.Empty<ParkItem>());
            int[] picks = AutoPicks(band);
            float len = arc[arc.Length - 1];
            float at = AutoFirstM;
            int k = 0;
            while (at < len && all.Count < MaxPerTrail)
            {
                bool placed = false;
                for (int j = 0; j < picks.Length; j++)
                {
                    ParkSpec spec = Palette[picks[(k + j) % picks.Length]];
                    var cand = new ParkItem { Kind = spec.Kind, Size = spec.Size, AtM = at, LateralM = 0f, Flags = 0, Paid = spec.Price, Index = -1 };
                    if (Check(s, arc, trailKind, trailFlags, height, all, -1, cand, stations, lines) != ParkRefusal.None)
                        continue;
                    all.Add(cand);
                    into.Add(cand);
                    at += spec.LengthM + GapM;
                    k += j + 1;
                    placed = true;
                    break;
                }
                if (!placed)
                    at += AutoStepM;
            }
        }

        // ------------------------------------------------------------------------------------------------------------ edits

        /// <summary>Re-projects a trail's saved features onto the new shapes of an edit (one shape for a reshape or a join, two for a split
        /// or a cut). Each feature goes with the shape it lies closest to; it stays when it lies within half the width + CorridorExtraM of
        /// that spine and its footprint still ends on it, else it goes to <paramref name="dropped"/> (refunded by the caller). A feature on the
        /// lane whose projection lands within 1 cm of its saved place keeps its cm exactly (an untouched section); one off the lane by hand
        /// keeps its plan place. <paramref name="kept"/>[k] receives shape k's features in order. A null shape takes none.</summary>
        public static void Distribute(IList<SkiTrailFeature> saved, TrailShape[] shapes, List<SkiTrailFeature>[] kept, List<SkiTrailFeature> dropped)
        {
            dropped.Clear();
            for (int k = 0; k < kept.Length; k++)
                kept[k].Clear();
            if (saved == null)
                return;
            var arcs = new float[shapes.Length][];
            for (int k = 0; k < shapes.Length; k++)
                arcs[k] = shapes[k] != null && shapes[k].Count >= 2 ? TrailRules.Arc(shapes[k].Pos) : null;
            for (int i = 0; i < saved.Count; i++)
            {
                SkiTrailFeature f = saved[i];
                float2 p = new float2(TrailRules.FromCm(f.m_X), TrailRules.FromCm(f.m_Z));
                int best = -1;
                float bestD = float.MaxValue, at = 0f, lat = 0f, w = 0f;
                for (int k = 0; k < shapes.Length; k++)
                {
                    if (arcs[k] == null)
                        continue;
                    float d = Project(shapes[k], p, out float a, out float l, out float ww);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = k;
                        at = a;
                        lat = l;
                        w = ww;
                    }
                }
                ParkSpec spec = SpecOf(f.m_Kind, f.m_Size);
                float length = spec != null ? spec.LengthM : 0f;
                if (best < 0 || bestD > w * 0.5f + CorridorExtraM || at + length > arcs[best][arcs[best].Length - 1] + 0.5f)
                {
                    dropped.Add(f);
                    continue;
                }
                if ((f.m_Flags & FeatureFlagLateral) != 0)
                {
                    kept[best].Add(f);   // off the lane by hand: its plan place is the player's
                    continue;
                }
                float2 q = TrailRules.PointAt(shapes[best].Pos, arcs[best], at);
                int x = TrailRules.ToCm(q.x), z = TrailRules.ToCm(q.y);
                kept[best].Add(math.abs(x - f.m_X) <= 1 && math.abs(z - f.m_Z) <= 1 ? f : f.WithPlace(x, z));
            }
        }

        /// <summary>Sum of m_Paid over features (negative values count 0).</summary>
        public static int PaidOf(IList<SkiTrailFeature> features)
        {
            int sum = 0;
            if (features != null)
                for (int i = 0; i < features.Count; i++)
                    sum += math.max(0, features[i].m_Paid);
            return sum;
        }

        /// <summary>The geometry share of a trail's m_Paid: everything it paid minus its features' (the base of an edit's fee delta).</summary>
        public static int GeometryPaid(int trailPaid, int featuresPaid) => math.max(0, trailPaid - math.max(0, featuresPaid));

        /// <summary>An edit's re-check of the features Distribute kept on shape <paramref name="s"/>: each one, in order, must
        /// still pass Check against the new shape and the ones kept before it (width, the end of the trail, gap, grade, the halfpipe's bend
        /// and evenness, lift stations and lines, the cap: a join of two full parks keeps MaxPerTrail). Two rules are the stand rule's, not
        /// the edit's: the trail's kind (a natural trail keeps its layout dormant, M4) and the halfpipe's snow guns (guns off keeps the pipe,
        /// it waits). A kept feature gets KeptSlackM / KeptSlackPct. The ones that fail go to <paramref name="dropped"/> (appended),
        /// <paramref name="kept"/> keeps the rest in order. <paramref name="height"/> null skips the terrain rules.</summary>
        public static void Revalidate(TrailShape s, int trailFlags, Func<float2, float> height, IList<float2> stations, IList<float4> lines,
            List<SkiTrailFeature> kept, List<SkiTrailFeature> dropped)
        {
            if (kept == null || kept.Count == 0)
                return;
            if (s == null || s.Count < 2)
            {
                dropped.AddRange(kept);
                kept.Clear();
                return;
            }
            float[] arc = TrailRules.Arc(s.Pos);
            List<ParkItem> items = Items(s, kept);
            var ok = new List<ParkItem>(items.Count);
            var keep = new List<SkiTrailFeature>(kept.Count);
            int flags = trailFlags | TrailRules.FlagSnowmaking;
            for (int i = 0; i < items.Count; i++)
            {
                ParkItem it = items[i];
                if (SpecOf(it.Kind, it.Size) == null)
                {
                    keep.Add(kept[i]);   // an unknown kind is kept as read (the spare rule): never stood, never checked
                    continue;
                }
                if (Check(s, arc, TrailRules.TrailGroomed, flags, height, ok, -1, it, stations, lines, true) == ParkRefusal.None)
                {
                    ok.Add(it);
                    keep.Add(kept[i]);
                }
                else
                    dropped.Add(kept[i]);
            }
            kept.Clear();
            kept.AddRange(keep);
        }

        // ------------------------------------------------------------------------------------------------------------ standing

        /// <summary>The stand rule: a park's features stand while the trail has the snow for them (<paramref name="snowOk"/>, SnowHolds),
        /// open or not: the night close, the player's Close and a storm close keep them. A halfpipe also needs the trail's snow guns on
        /// (FlagSnowmaking); it has no snow depth of its own to wait for.</summary>
        public static bool Stands(int trailFlags, byte kind, byte size, bool snowOk)
        {
            if ((trailFlags & TrailRules.FlagPark) == 0 || SpecOf(kind, size) == null || !snowOk)
                return false;
            return kind != KindPipe || (trailFlags & TrailRules.FlagSnowmaking) != 0;
        }

        /// <summary>Why a known feature does not stand: None = it stands (or the kind is unknown), NoGuns = a halfpipe on a trail without snow
        /// guns, NoSnow = the trail's snow under it is under its open depth. The guns come first: a pipe without them waits for them even
        /// in deep snow.</summary>
        public static ParkWait WaitOf(int trailFlags, byte kind, byte size, bool snowOk)
        {
            if ((trailFlags & TrailRules.FlagPark) == 0 || SpecOf(kind, size) == null)
                return ParkWait.None;
            if (kind == KindPipe && (trailFlags & TrailRules.FlagSnowmaking) == 0)
                return ParkWait.NoGuns;
            return snowOk ? ParkWait.None : ParkWait.NoSnow;
        }

        /// <summary>The trail's snow under a feature: it comes once the mean depth over its segments reaches the trail's own open bar
        /// (TrailSnowModel.OpenBarM: 20 in) and goes only when it falls under the trail's keep bar
        /// (KeepBarM: 6 in), so a pack near the bar does not stand and pull the feature every day. <paramref name="held"/> = it
        /// stood on the last pass.</summary>
        public static bool SnowHolds(float meanDepthM, float openBarM, float keepBarM, bool held) =>
            meanDepthM >= (held ? keepBarM : openBarM);

        /// <summary>The stand pass's key (ParkFeatureSystem): everything a park's props depend on but the terrain. <paramref name="liveFlags"/>
        /// are the trail's flags read live (the trail cache keeps the flags of its last edit). <paramref name="snowOk"/>[i] is
        /// whether the trail has the snow for item i (SnowHolds).</summary>
        public static ulong StandKey(int liveFlags, TrailShape shape, IList<SkiTrailFeature> saved, IList<ParkItem> items, IList<bool> snowOk,
            bool lit, int prefabCount)
        {
            ulong h = 14695981039346656037UL;
            void U(uint v)
            {
                h ^= v;
                h *= 1099511628211UL;
            }
            U((uint)(liveFlags & (TrailRules.FlagPark | TrailRules.FlagSnowmaking | TrailRules.FlagLights)));   // not FlagOpen: the open state stands nothing
            int n = shape?.Count ?? 0;
            U((uint)n);
            for (int i = 0; i < n; i++)
            {
                U((uint)TrailRules.ToCm(shape.Pos[i].x));
                U((uint)TrailRules.ToCm(shape.Pos[i].y));
                U((uint)TrailRules.ToCm(shape.Width[i]));
            }
            int m = saved?.Count ?? 0;
            U((uint)m);
            for (int i = 0; i < m; i++)
            {
                U((uint)saved[i].m_X);
                U((uint)saved[i].m_Z);
                U((uint)(saved[i].m_Kind | (saved[i].m_Size << 8)));
                U((uint)saved[i].m_Flags);
                if (items != null && i < items.Count)
                    U(snowOk != null && i < snowOk.Count && snowOk[i] ? 1u : 0u);
            }
            U(lit ? 1u : 0u);
            U((uint)prefabCount);
            return h;
        }

        /// <summary>The features that stand now (Stands on the live flags), in order; <paramref name="waiting"/> = known kinds that wait for
        /// snow or guns, <paramref name="unknown"/> = unknown kinds (kept, never stood).</summary>
        public static void StandPlan(int liveFlags, IList<ParkItem> items, IList<bool> snowOk, List<ParkItem> stood, out int waiting, out int unknown)
        {
            stood.Clear();
            waiting = unknown = 0;
            if (items == null)
                return;
            for (int i = 0; i < items.Count; i++)
            {
                ParkItem it = items[i];
                if (SpecOf(it.Kind, it.Size) == null)
                {
                    unknown++;
                    continue;
                }
                bool ok = snowOk != null && i < snowOk.Count && snowOk[i];
                if (Stands(liveFlags, it.Kind, it.Size, ok))
                    stood.Add(it);
                else
                    waiting++;
            }
        }

        /// <summary>A stood feature's height anchors: its takeoff, middle and end on the footprint's axis.</summary>
        public static void Anchors(ParkPose pose, float lengthM, List<float2> into)
        {
            float2 o = pose.Pos.xz;
            into.Add(o);
            into.Add(o + pose.Axis * (lengthM * 0.5f));
            into.Add(o + pose.Axis * lengthM);
        }

        /// <summary>The height check: true when the terrain under any anchor moved more than HeightDriftM since the stand.
        /// <paramref name="y"/>[i] is the TERRAIN height at <paramref name="xz"/>[i] taken at stand time (never a fitted height: on ground that
        /// is not a plane the fit differs from the terrain for good, and the park would re-stand every check).</summary>
        public static bool Drifted(IList<float2> xz, IList<float> y, Func<float2, float> height)
        {
            if (height == null || xz == null || y == null)
                return false;
            int n = math.min(xz.Count, y.Count);
            for (int i = 0; i < n; i++)
                if (math.abs(height(xz[i]) - y[i]) > HeightDriftM)
                    return true;
            return false;
        }

        /// <summary>The plan points of the halfpipe masts a lit park trail stands (PipeDress' masts, no terrain needed: Frame alone), for the
        /// trail's own mast walk to keep ParkMastKeepM off (TrailPropRules). Empty when the trail is not a lit park or has no known halfpipe.
        /// The pipe's masts stand only with the pipe (its art and its snow); while it waits the section has no wall masts either.</summary>
        public static void PipeMastPoints(TrailShape s, IList<SkiTrailFeature> saved, int trailFlags, List<float2> into)
        {
            into.Clear();
            if (s == null || s.Count < 2 || saved == null || saved.Count == 0 ||
                (trailFlags & TrailRules.FlagPark) == 0 || (trailFlags & TrailRules.FlagLights) == 0)
                return;
            float[] arc = TrailRules.Arc(s.Pos);
            List<ParkItem> items = Items(s, saved);
            var dress = new List<ParkDress>();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Kind != KindPipe)
                    continue;
                ParkSpec spec = SpecOf(items[i].Kind, items[i].Size);
                if (spec == null)
                    continue;
                Frame(s, arc, items[i].AtM, items[i].LateralM, spec.LengthM, out float2 origin, out float2 axis);
                var pose = new ParkPose { Pos = new float3(origin.x, 0f, origin.y), Axis = axis, GradePct = 30f, Rot = quaternion.identity };
                PipeDress(pose, spec.LengthM, true, null, null, dress);
                foreach (ParkDress d in dress)
                    if (d.Mast)
                        into.Add(d.Pos);
            }
        }

        /// <summary>The halfpipe's masts and flags keep the trail dressing's clear rules. Blocked: within
        /// TrailPropRules.StationKeepOutM of a lift station, within LineClearM of a lift line chord (the features' own line rule: a mast is as
        /// tall as a lift's span is low), or on another trail (<paramref name="otherTrail"/>, the Placer's rule; the pipe's own trail is not
        /// "other": the masts stand on its decks).</summary>
        public static bool DressBlocked(float2 p, IList<float2> stations, IList<float4> lines, Func<float2, bool> otherTrail)
        {
            if (stations != null)
                for (int i = 0; i < stations.Count; i++)
                    if (math.distancesq(p, stations[i]) < TrailPropRules.StationKeepOutM * TrailPropRules.StationKeepOutM)
                        return true;
            if (lines != null)
                for (int i = 0; i < lines.Count; i++)
                    if (PointToSegment(p, lines[i].xy, lines[i].zw) < LineClearM)
                        return true;
            return otherTrail != null && otherTrail(p);
        }

        /// <summary>Drops the blocked dressing (DressBlocked; a flag and its cloth share a point, so they go together). Returns the count dropped.</summary>
        public static int ClearDress(List<ParkDress> dress, IList<float2> stations, IList<float4> lines, Func<float2, bool> otherTrail) =>
            dress == null ? 0 : dress.RemoveAll(d => DressBlocked(d.Pos, stations, lines, otherTrail));

        /// <summary>The same rule on bare points (the pipe mast points the trail's own mast walk keeps off).</summary>
        public static int ClearPoints(List<float2> pts, IList<float2> stations, IList<float4> lines, Func<float2, bool> otherTrail) =>
            pts == null ? 0 : pts.RemoveAll(q => DressBlocked(q, stations, lines, otherTrail));

        /// <summary>What the dressing's clear rules read (stations, lift line chords, the trail set's version), folded into a pipe trail's
        /// stand key, so a lift or a trail built later next to the pipe re-stands its dressing.</summary>
        public static ulong BlockersKey(ulong key, IList<float2> stations, IList<float4> lines, int trailsVersion)
        {
            ulong h = key;
            void U(uint v)
            {
                h ^= v;
                h *= 1099511628211UL;
            }
            U((uint)trailsVersion);
            int n = stations?.Count ?? 0;
            U((uint)n);
            for (int i = 0; i < n; i++)
            {
                U((uint)TrailRules.ToCm(stations[i].x));
                U((uint)TrailRules.ToCm(stations[i].y));
            }
            int m = lines?.Count ?? 0;
            U((uint)m);
            for (int i = 0; i < m; i++)
            {
                U((uint)TrailRules.ToCm(lines[i].x));
                U((uint)TrailRules.ToCm(lines[i].y));
                U((uint)TrailRules.ToCm(lines[i].z));
                U((uint)TrailRules.ToCm(lines[i].w));
            }
            return h;
        }

        /// <summary>The park size of a set of features (the largest SizeClass, 0 for none or unknown kinds).</summary>
        public static int SizeOf(IList<ParkItem> items)
        {
            int size = 0;
            if (items != null)
                for (int i = 0; i < items.Count; i++)
                {
                    ParkSpec s = SpecOf(items[i].Kind, items[i].Size);
                    if (s != null)
                        size = math.max(size, s.SizeClass);
                }
            return size;
        }

        /// <summary>The monthly upkeep of a set of features (design table 2.4).</summary>
        public static int UpkeepOf(IList<ParkItem> items)
        {
            int sum = 0;
            if (items != null)
                for (int i = 0; i < items.Count; i++)
                {
                    ParkSpec s = SpecOf(items[i].Kind, items[i].Size);
                    if (s != null)
                        sum += s.Upkeep;
                }
            return sum;
        }

        /// <summary>The entrance gate's arc: GateAboveM above the first feature, never above the trail's top. -1 for none.</summary>
        public static float GateAtM(IList<ParkItem> items)
        {
            if (items == null || items.Count == 0)
                return -1f;
            float first = float.MaxValue;
            for (int i = 0; i < items.Count; i++)
                if (SpecOf(items[i].Kind, items[i].Size) != null)
                    first = math.min(first, items[i].AtM);
            return first == float.MaxValue ? -1f : math.max(0f, first - GateAboveM);
        }

        /// <summary>A feature's pose: the origin at the fitted height over its takeoff, +Z uphill, pitched to the least-squares
        /// line of 5 terrain samples along the footprint and rolled to the cross slope (MaxRollRad at most). False for an unknown kind.</summary>
        public static bool Pose(TrailShape s, float[] arc, ParkItem it, Func<float2, float> height, out ParkPose pose)
        {
            pose = default;
            ParkSpec spec = SpecOf(it.Kind, it.Size);
            if (spec == null || s == null || s.Count < 2 || height == null)
                return false;
            Frame(s, arc, it.AtM, it.LateralM, spec.LengthM, out float2 origin, out float2 axis);
            Fit(origin, axis, spec.LengthM, height, out float y, out float grade);
            float2 left = new float2(-axis.y, axis.x);
            float2 mid = origin + axis * (spec.LengthM * 0.5f);
            float hl = height(mid + left * (spec.WidthM * 0.5f)), hr = height(mid - left * (spec.WidthM * 0.5f));
            float roll = math.clamp(math.atan2(hl - hr, spec.WidthM), -MaxRollRad, MaxRollRad);
            pose.Pos = new float3(origin.x, y, origin.y);
            pose.Rot = Rotation(axis, grade, roll);
            pose.Axis = axis;
            pose.GradePct = grade * 100f;
            pose.RollRad = roll;
            return true;
        }

        /// <summary>+Z uphill (against <paramref name="axis"/>), the uphill end raised by <paramref name="grade"/> per meter, +X (the left of
        /// the skiing direction) raised by <paramref name="roll"/>.</summary>
        public static quaternion Rotation(float2 axis, float grade, float roll)
        {
            float2 up = -axis;
            float yaw = math.atan2(up.x, up.y);
            float pitch = -math.atan(grade);
            return math.mul(quaternion.RotateY(yaw), math.mul(quaternion.RotateX(pitch), quaternion.RotateZ(roll)));
        }

        /// <summary>The halfpipe's dressing: on a lit trail (<paramref name="lit"/>) SkiPisteFloodlightTall masts in pairs on
        /// both sides, DressOutM from the center line, the first and last pair MastEndM from the ends and pairs about every MastSpacingM
        /// between, each aimed into the pipe with the lit-trail lean downhill (MastAimRules); and a flag at each of the four corners when
        /// <paramref name="flag"/> is not null (the pole, and its cloth <paramref name="cloth"/> at the same place when not null).</summary>
        public static void PipeDress(ParkPose pose, float lengthM, bool lit, string flag, string cloth, List<ParkDress> into)
        {
            into.Clear();
            float2 axis = pose.Axis, left = new float2(-axis.y, axis.x);
            float2 origin = pose.Pos.xz;
            float fall = math.max(0f, pose.GradePct / 100f);
            if (lit)
            {
                float span = math.max(0f, lengthM - 2f * MastEndM);
                int pairs = math.max(2, (int)math.round(span / MastSpacingM) + 1);
                for (int k = 0; k < pairs; k++)
                {
                    float t = MastEndM + span * k / (pairs - 1);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float2 p = origin + axis * t + left * (side * DressOutM);
                        // the right-hand mast (side -1) has the pipe on its left: ccw (TrailPropRules' rule for a right-wall mast)
                        if (!MastAimRules.AimFromTangent(axis.x, axis.y, side < 0, fall, out float fx, out float fz))
                            continue;
                        into.Add(new ParkDress { Prefab = MastPrefab, Pos = p, Fwd = new float2(fx, fz), Mast = true });
                    }
                }
            }
            if (flag != null)
                for (int e = 0; e <= 1; e++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float2 p = origin + axis * (e * lengthM) + left * (side * DressOutM);
                        float2 fly = FlagFly(axis, left, e, side);
                        into.Add(new ParkDress { Prefab = flag, Pos = p, Fwd = fly, Mast = false });
                        if (cloth != null)
                            into.Add(new ParkDress { Prefab = cloth, Pos = p, Fwd = fly, Mast = false });
                    }
        }

        /// <summary>The way a corner flag's
        /// cloth flies. The vanilla cloth FlagPole01_Clt is a flat sheet in the pole's local Y-Z plane (mesh bounds x 0.0003 m, 2.2 m along +Z;
        /// the 1.7.0f1 prefab dump). Flying along the pipe's axis (Fwd = -axis), that sheet would stand edge-on from either end of the pipe, the usual
        /// view: invisible while its shadow shows. So it flies out of the corner, half along the axis (away from the pipe's
        /// middle) and half across it (away from the pipe), so it shows from the ends and from the sides (sin 45 deg of its width).</summary>
        public static float2 FlagFly(float2 axis, float2 left, int end, int side)
        {
            return math.normalizesafe(axis * (end == 0 ? -1f : 1f) + left * side, -axis);
        }

        // ---- trees: a standing feature, the halfpipe and its masts / flags fell the trees in their footprint, as a lift-line Build fells its corridor.
        // Trunk in plan only:
        // never a tree outside the footprint plus TreeMarginM, or farther than TreeDressM from a mast or flag. The felled trees stay felled
        // on Remove all, Off, a thaw and Undo (the bulldozer's rule, as the planner's trails and the cat tracks).
        public const float TreeMarginM = 2f;     // around a footprint: the meshes' skirt and lip reach up to 0.6 m past WidthM, a crown the rest
        public const float TreeDressM = 3f;      // around a halfpipe mast or flag pole
        public const int MaxFellPerStand = 2000; // a guard: a 120 m pipe in dense forest fells a few hundred

        /// <summary>The footprint of a standing feature grown by TreeMarginM on every side (plan): the trees inside it fall.</summary>
        public static float2[] TreeBox(ParkPose pose, ParkSpec spec) =>
            Box(pose.Pos.xz - pose.Axis * TreeMarginM, pose.Axis, spec.LengthM + 2f * TreeMarginM, spec.WidthM + 2f * TreeMarginM);

        /// <summary>True when a tree whose trunk stands at <paramref name="trunk"/> must fall: inside one of <paramref name="boxes"/>
        /// (TreeBox) or within TreeDressM of a mast or flag in <paramref name="dress"/>.</summary>
        public static bool FellsTree(float2 trunk, IList<float2[]> boxes, IList<float2> dress)
        {
            if (boxes != null)
                for (int i = 0; i < boxes.Count; i++)
                    if (boxes[i] != null && Inside(trunk, boxes[i]))
                        return true;
            if (dress != null)
                for (int i = 0; i < dress.Count; i++)
                    if (math.distancesq(trunk, dress[i]) <= TreeDressM * TreeDressM)
                        return true;
            return false;
        }

        /// <summary>The plan bounds of every tree zone (the search box); false when there is none.</summary>
        public static bool TreeBounds(IList<float2[]> boxes, IList<float2> dress, out float2 min, out float2 max)
        {
            min = new float2(float.MaxValue);
            max = new float2(float.MinValue);
            bool any = false;
            if (boxes != null)
                foreach (float2[] b in boxes)
                    if (b != null)
                        foreach (float2 p in b)
                        {
                            min = math.min(min, p);
                            max = math.max(max, p);
                            any = true;
                        }
            if (dress != null)
                foreach (float2 p in dress)
                {
                    min = math.min(min, p - TreeDressM);
                    max = math.max(max, p + TreeDressM);
                    any = true;
                }
            return any;
        }

        // ---- the refusal log (TrailStrokeToolSystem.ParkLog): one hover line per (trail, kind, rule), a click always
        public const double RefusalQuietS = 3.0;   // a refusal not seen for this long logs again
        public const double RefusalMinGapS = 1.0;  // a rule change at the edge of two rules logs at most this often

        /// <summary>The hover refusal log key: the trail, the pick and the rule. The place is not in it: a sweep along a trail measures a
        /// new number at every step but is one refusal, so the log stays a line per rule, not per step.</summary>
        public static long RefusalLogKey(int trailIndex, int pick, ParkRefusal r) =>
            ((long)(uint)trailIndex << 32) | ((long)(pick & 0xFF) << 8) | (long)((byte)r & 0xFF);

        /// <summary>Whether a hover refusal logs now: its key differs from the last one logged (the rule, the pick or the trail changed;
        /// at most every RefusalMinGapS), or the last refusal of the same key was seen over RefusalQuietS ago (the cursor left and came
        /// back). <paramref name="lastKey"/> < 0 = nothing logged yet. <paramref name="lastSeenS"/> = when the last refusal was seen,
        /// <paramref name="lastLoggedS"/> = when a line was logged.</summary>
        public static bool RefusalLogDue(long key, long lastKey, double nowS, double lastSeenS, double lastLoggedS)
        {
            if (lastKey < 0)
                return true;
            if (key != lastKey)
                return nowS - lastLoggedS >= RefusalMinGapS;
            return nowS - lastSeenS >= RefusalQuietS;
        }

        /// <summary>The limits of a feature, for a refusal line (the log names the rule's limit beside the measure).</summary>
        public static string LimitsOf(ParkSpec spec) =>
            $"limits grade {spec.GradeMinPct:F0}-{spec.GradeMaxPct:F0} %, width {spec.MinTrailWidthM:F1} m" +
            (spec.Kind == KindPipe ? $", bend {PipeBendDeg:F0} deg, uneven {PipeEvenM:F1} m" : "");

        /// <summary>The refusal's string key suffix (LocaleEN "SkiResort.Park.REFUSE_" + this).</summary>
        public static string RefusalKey(ParkRefusal r)
        {
            switch (r)
            {
                case ParkRefusal.NotGroomed: return "NOT_GROOMED";
                case ParkRefusal.Unknown: return "UNKNOWN";
                case ParkRefusal.Cap: return "CAP";
                case ParkRefusal.OffTrail: return "OFF_TRAIL";
                case ParkRefusal.Narrow: return "NARROW";
                case ParkRefusal.Gap: return "GAP";
                case ParkRefusal.Flat: return "FLAT";
                case ParkRefusal.Steep: return "STEEP";
                case ParkRefusal.PipeBend: return "PIPE_BEND";
                case ParkRefusal.PipeUneven: return "PIPE_UNEVEN";
                case ParkRefusal.PipeGuns: return "PIPE_GUNS";
                case ParkRefusal.Station: return "STATION";
                case ParkRefusal.LiftLine: return "LIFT_LINE";
                case ParkRefusal.PipeDeep: return "PIPE_DEEP";
                case ParkRefusal.PipeWater: return "PIPE_WATER";
                case ParkRefusal.PipeBuilding: return "PIPE_BUILDING";
                case ParkRefusal.PipeGround: return "PIPE_GROUND";
                case ParkRefusal.PipeTrail: return "PIPE_TRAIL";
                case ParkRefusal.PipeLand: return "PIPE_LAND";
            }
            return null;
        }
    }
}
