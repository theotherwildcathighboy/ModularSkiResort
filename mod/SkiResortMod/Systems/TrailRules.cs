// Pure rules of the spine trails.
// A trail is a prefab-less entity: SkiTrail + a SkiTrailPoint buffer + the reused SkiRunBinding, SkiRunName and
// SkiRulesStamp. Every number a system or the tool needs about a trail comes from here, so tests/TrailBatch can pin it:
//   * the save contract of the shape: THE SPINE IS THE POLYLINE THROUGH THE SAVED POINTS (cm, order = skiing direction), one width per
//     point with the spine centered between the walls. The smoothing that made the points is not a contract: a later version may
//     smooth better without a layout change. Handles move control nodes (PointControl) and regenerate the points between them.
//   * the stroke smoothing: raw brush samples -> points every PointStepM of arc;
//   * the profile: length, drop, the steepest GradeWindowM window (where it lies), the rating band;
//   * money: the fee by plan area (width x length) with the 1.0.x fee table (SkiRunFees), m_Paid as the truth for refunds and deltas;
//   * the tool readouts: capacity (skiers at once) and winter snow reliability.
// Pure file: System + Unity.Mathematics only (net48 mod and the net8 host). No ECS, no Unity engine types.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A trail shape in meters (the unsaved, float side of SkiTrailPoint): positions in plan, one full width per point, point
    /// flags. Order = skiing direction.</summary>
    public sealed class TrailShape
    {
        public float2[] Pos;
        public float[] Width;
        public int[] Flags;

        public int Count => Pos == null ? 0 : Pos.Length;

        public TrailShape(int n)
        {
            Pos = new float2[n];
            Width = new float[n];
            Flags = new int[n];
        }
    }

    /// <summary>One trail's plan box (minX, minZ, maxX, maxZ of its points) and its widest point: the skip test of SnapToTrail. The spine
    /// and both end points lie inside the box, so a box out of every reach from a point holds no snap for it. Unknown (a null or short
    /// shape): MaxWidthM NaN, never skipped.</summary>
    public struct TrailBox
    {
        public float4 Box;
        public float MaxWidthM;

        public static TrailBox Of(TrailShape s)
        {
            if (s == null || s.Count < 2)
                return new TrailBox { MaxWidthM = float.NaN };
            float4 b = new float4(s.Pos[0], s.Pos[0]);
            float w = 0f;
            for (int i = 0; i < s.Count; i++)
            {
                b.xy = math.min(b.xy, s.Pos[i]);
                b.zw = math.max(b.zw, s.Pos[i]);
                w = math.max(w, s.Width[i]);
            }
            return new TrailBox { Box = b, MaxWidthM = w };
        }

        /// <summary>The boxes of <paramref name="shapes"/>, one per entry, into <paramref name="into"/> (cleared first).</summary>
        public static List<TrailBox> Of(IReadOnlyList<TrailShape> shapes, List<TrailBox> into = null)
        {
            into = into ?? new List<TrailBox>();
            into.Clear();
            int n = shapes == null ? 0 : shapes.Count;
            for (int i = 0; i < n; i++)
                into.Add(Of(shapes[i]));
            return into;
        }
    }

    /// <summary>A trail's profile on the terrain (never saved: the terrain is the truth).</summary>
    public struct TrailProfile
    {
        /// <summary>DropM: the first point's height less the last one's, so negative for a stroke drawn uphill. Players see SkiedDropM.</summary>
        public float LengthM, AreaM2, DropM, TopM, BottomM, MeanGrade, MaxGrade, MinWidthM, MaxWidthM;

        /// <summary>The drop a skier skis: the carriers ski a trail downhill whatever way
        /// it was drawn (SkiCarrierSystem's spine, "reversed"), so it is the absolute DropM. 0 for NaN.</summary>
        public float SkiedDropM => float.IsNaN(DropM) ? 0f : Math.Abs(DropM);
        /// <summary>The steepest stretch of the spine that drops 30 m (RatingBandRules.DropGrade).</summary>
        public float DropGrade;
        /// <summary>That stretch, as arc lengths (m) along the spine.</summary>
        public float DropFromM, DropToM;
        /// <summary>A stroke being drawn (Profile's count): the drop (m) that still fits when it goes on this steep, until it rates harder than
        /// LeftBand. 0 = nothing to say: not steep, more than ShowLeftM, or no harder rating.</summary>
        public float LeftM;
        public SlopeBand LeftBand;
        /// <summary>The stretch the rating comes from (RatingBandRules.DropDecides): the long one, else the steepest window.</summary>
        public bool DropDecides => RatingBandRules.DropDecides(DropGrade, MaxGrade);
        /// <summary>The steepest window: its start and end as arc lengths (m) along the spine.</summary>
        public float SteepFromM, SteepToM;
        public SlopeBand Band;
        /// <summary>The steepest window as ground: the color of its bar on the trail. Band is the whole trail's rating and can be easier.</summary>
        public SlopeBand SteepBand => SkiSlopeClassifier.BandOf(MaxGrade);
    }

    public static class TrailRules
    {
        // ---- SkiTrail.m_Kind (saved: never renumber). 0 = unknown. Reserved: 5 glade, 6 park, 7 moguls, 8 race,
        //      9 tubing. Snowmaking and night lights are flags, not kinds.
        public const byte TrailUnknown = 0, TrailGroomed = 1, TrailNatural = 2, TrailCatTrack = 3, TrailBowl = 4;

        // ---- SkiTrail.m_Flags bits (saved). Bit 9 is the terrain park; 10 and up are reserved (moguls, race, avalanche control). A writer changes only
        //      its own bits (spare rule P3, SkiTrail.WithFlags).
        public const int FlagSignsOff = 1 << 0;      // no generated signs on this trail
        public const int FlagClosed = 1 << 1;        // closed by the player
        public const int FlagSnowmaking = 1 << 2;    // snowmaking on this trail
        public const int FlagLights = 1 << 3;        // night lights on this trail
        public const int GroomingPlanMask = 3 << 4;  // grooming plan (0 = nightly)
        public const int FlagTwoWay = 1 << 6;        // cat tracks
        public const int FlagOpen = 1 << 7;          // the saved open state, so a load does not flicker (as SkiTrackPack)
        public const int FlagBandPinned = 1 << 8;    // m_Rating holds the converted run's band (set by the conversion) until a
                                                     // geometry edit clears the bit (TrailEditRules.ClearPin / PinnedBand)
        public const int FlagPark = 1 << 9;          // A terrain park (groomed only); its features are the SkiTrailFeature buffer
        public const int FeatureMask = FlagSnowmaking | FlagLights;

        // ---- SkiTrailPoint.m_Flags bits (saved). Bit 3 and 4 are reserved by the layout review ("no sign here", rope line).
        public const int PointControl = 1 << 0;      // a control node (a handle); points without it are generated between
        public const int PointCorner = 1 << 1;       // a hard corner (no smoothing through it)
        public const int PointWidthByHand = 1 << 2;  // the width was set by hand (an auto-width pass leaves it)
        public const int PointNoSign = 1 << 3;       // reserved
        public const int PointRope = 1 << 4;         // reserved

        /// <summary>SkiTrail.m_StepCm of a new trail: one SkiTrailSnow element per 10 m of arc.</summary>
        public const int DefaultStepCm = 1000;

        // ---- the stroke
        public const float RawMinStepM = 0.5f;       // raw brush samples closer than this to the last one are dropped
        public const float StrokeStepShare = 0.25f;  // a drag is sampled every width x this (the vanilla brush drag density)
        public const int MaxStrokeSamplesPerFrame = 256;
        public const float SmoothStepM = 2f;         // the resample step before the moving average
        public const float PointStepM = 10f;         // the saved point spacing (about; the points split the length evenly)
        public const float ControlEveryM = 50f;      // a control node about every 50 m, plus both ends
        public const float GradeWindowM = RatingBandRules.PitchM;   // the rating window (the steepest 30 m)
        public const float ShowLeftM = 20f;          // TrailProfile.LeftM shows from this much drop on: 10 m of the 30 are used
        public const float LeftEndM = 20f;           // "this steep": the last part of the stroke
        public const float MinWidthM = 6f, MaxWidthM = 400f;   // the width range of the trail tool
        public const float MinLengthM = 30f;         // shorter strokes are refused (one grade window)
        public const int MaxPoints = 4000;           // 40 km at 10 m: a guard, not a design limit

        /// <summary>Undo depth of the trail tool (create and delete, this session only; cleared at load).</summary>
        public const int UndoDepth = 16;

        // ---- encoding (cm)

        public static int ToCm(float m)
        {
            if (float.IsNaN(m) || float.IsInfinity(m))
                return 0;
            double cm = Math.Round(m * 100.0);
            return cm > int.MaxValue ? int.MaxValue : cm < int.MinValue ? int.MinValue : (int)cm;
        }

        public static float FromCm(int cm) => cm / 100f;

        // ---- features and money

        /// <summary>The 1.0.x feature view of a trail: groomed / natural piste, cat track; snowmaking and lights from the flags. A bowl
        /// counts as a natural piste. Unknown kinds: RunFeatures.Unknown (no fee, no capacity).</summary>
        public static RunFeatures FeaturesOf(byte kind, int flags)
        {
            bool snow = (flags & FlagSnowmaking) != 0, lights = (flags & FlagLights) != 0;
            switch (kind)
            {
                case TrailGroomed: return RunFeatures.Of(RunBase.Piste, true, snow, lights);
                case TrailNatural: return RunFeatures.Of(RunBase.Piste, false, false, false);
                case TrailBowl: return RunFeatures.Of(RunBase.Piste, false, false, false);
                case TrailCatTrack: return RunFeatures.Of(RunBase.CatTrack, true, snow, lights);
                default: return RunFeatures.Unknown;
            }
        }

        /// <summary>The flags a new trail is built with: the tool's flags, with snowmaking as the switch says. Only a groomed trail and a cat
        /// track carry guns and lights, so a natural trail never keeps those bits.</summary>
        public static int NewFlags(byte kind, int flags, bool guns) =>
            kind != TrailGroomed && kind != TrailCatTrack ? flags & ~FeatureMask : guns ? flags | FlagSnowmaking : flags & ~FlagSnowmaking;

        /// <summary>The snowcat works here, so the map's own rocks go like the trees. A natural trail and a bowl keep them.</summary>
        public static bool ClearsRocks(byte kind) => kind == TrailGroomed || kind == TrailCatTrack;

        /// <summary>The hub's Add snow guns takes this trail: a groomed trail or a cat track that has none.</summary>
        public static bool TakesGuns(byte kind, int flags) => (kind == TrailGroomed || kind == TrailCatTrack) && (flags & FlagSnowmaking) == 0;

        /// <summary>The build fee of a trail: the 1.0.x one-time run fee (SkiRunFees) by plan area = width x length, every feature step
        /// it has included. -1 for an unknown kind. The same rule as the refund table, so a converted run's paid fee and a
        /// drawn trail's fee agree within rounding.</summary>
        public static int Fee(byte kind, int flags, float areaM2) => SkiRunFees.Fee(FeaturesOf(kind, flags), areaM2);

        /// <summary>The fee has the snowmaking step in it (a cat track pays nothing for its guns): the trail tool's fee line says so.</summary>
        public static bool FeeHasGuns(byte kind, int flags) => (PaidStepsOf(kind, flags) & SkiRunFees.PaidSnowmaking) != 0;

        /// <summary>The paid-steps bits a new trail's SkiRunBinding carries (SkiRunFees.PaidSteps): every step its fee included.</summary>
        public static byte PaidStepsOf(byte kind, int flags) => SkiRunFees.StepsOf(FeaturesOf(kind, flags));

        // ---- the player's Close: the hub's Closed check writes FlagClosed through TrailSystem.RequestClosed

        /// <summary>The player closed the trail (FlagClosed). Readers: HazardRules.TakesSkiers (routing), TrailSignRules.ShowsClosed (ropes),
        /// SkiResortDaySystem.WatchTrails (no thin-snow event), the hub's trail row and map.</summary>
        public static bool PlayerClosed(int flags) => (flags & FlagClosed) != 0;

        /// <summary>The RequestFeatures bits of the Closed check (the mask is FlagClosed alone, so no other bit moves: spare rule P3).</summary>
        public static int ClosedBits(bool closed) => closed ? FlagClosed : 0;

        /// <summary>The switch to natural clears the snowmaking and lights bits. A natural trail has neither (FeaturesOf masks them, so
        /// nothing billed or ran), but the stale bits read as "remembered" toggles and kept two natural trails from joining. The refund rule is
        /// unchanged: the switch is free, m_Paid stays and the paid steps stay paid ("on again costs nothing" after Groomed again).
        /// Returns the request mask to apply: <paramref name="mask"/> plus FeatureMask when the request makes a non-natural trail natural.
        /// The bits for the added mask are 0 (the caller's bits never set them on a natural trail: the hub refuses those toggles).</summary>
        public static int NaturalClearsMask(byte kind, byte newKind, int mask) =>
            newKind == TrailNatural && kind != TrailNatural ? mask | FeatureMask : mask;

        /// <summary>The snowmaking and lights bits a graded road keeps when it becomes a plain trail again: those whose step the trail has paid. A
        /// road pays nothing for its guns and lights, so the others go off instead of costing money.</summary>
        public static int OffRoadBits(int flags, byte paidSteps) =>
            ((paidSteps & SkiRunFees.PaidSnowmaking) != 0 ? flags & FlagSnowmaking : 0) | ((paidSteps & SkiRunFees.PaidLights) != 0 ? flags & FlagLights : 0);

        /// <summary>The feature bits two trails compare for a join: the effective ones (FeaturesOf), so a natural trail's stale
        /// bits from a save made before the switch cleared them never refuse a join.</summary>
        public static int JoinFeatureBits(byte kind, int flags)
        {
            RunFeatures f = FeaturesOf(kind, flags);
            return (f.Snowmaking ? FlagSnowmaking : 0) | (f.Lights ? FlagLights : 0);
        }

        /// <summary>A features request's mask without the bits no toggle may write: the band pin (the conversion and the geometry edits own it) and the
        /// park flag (the park actions own it). TrailSystem.SetFeatures applies it before it writes.</summary>
        public static int FeatureRequestMask(int mask) => mask & ~(FlagBandPinned | FlagPark);

        /// <summary>What an edit (a width change, a reshape, a feature added) costs: the new fee minus what the trail paid so far, never
        /// below 0. A smaller trail is not refunded now: m_Paid keeps the most it ever paid and the delete refunds it all. So any
        /// sequence of edits pays exactly the fee of the largest version (the 1.0.x StepCharge idea). <paramref name="newPaid"/> is the
        /// m_Paid to write.</summary>
        public static int EditCharge(int paid, int newFee, out int newPaid)
        {
            int p = paid > 0 ? paid : 0;
            int charge = newFee > p ? newFee - p : 0;
            newPaid = p + charge;
            return charge;
        }

        /// <summary>A features request leaves the fee's inputs as they were (FeaturesOf: the kind, snowmaking and lights as the fee reads
        /// them). The Closed check, Signs on / off, a grooming plan or two-way bit: these are free.</summary>
        public static bool FeeNeutral(byte kind, int flags, byte newKind, int newFlags) => FeaturesOf(kind, flags).Equals(FeaturesOf(newKind, newFlags));

        /// <summary>A features request whose new fee is at most the fee of the old flags at today's rates (same area): snowmaking Off,
        /// lights Off, Groomed to natural. Both fees known (an unknown kind's -1 is never "not raised").</summary>
        public static bool FeeNotRaised(int oldFee, int newFee) => oldFee >= 0 && newFee >= 0 && newFee <= oldFee;

        /// <summary>The fee steps (SkiRunFees.StepsOf) a features request turns on: the new features' steps the old ones lack.</summary>
        public static byte StepsTurnedOn(byte kind, int flags, byte newKind, int newFlags) =>
            (byte)(SkiRunFees.StepsOf(FeaturesOf(newKind, newFlags)) & ~SkiRunFees.StepsOf(FeaturesOf(kind, flags)));

        /// <summary>A features request that turns on only steps the trail paid once already (<paramref name="paidSteps"/>: its
        /// SkiRunBinding.m_Flags &amp; SkiRunFees.PaidSteps, the bits the hub reads as RunRow.paidSteps). The hub promises it: "Fee paid: on
        /// again costs nothing." (RUN_PROPS_PAID, RUN_PROPS_TIP[FeePaid]).
        /// Both features known and the same base (piste or cat track): the steps and the area are then the fee's only inputs, so nothing else
        /// in the request can raise it. The lag stays in m_Paid for a later edit that raises the fee.</summary>
        public static bool OnAgainPaid(byte kind, int flags, byte newKind, int newFlags, byte paidSteps)
        {
            RunFeatures a = FeaturesOf(kind, flags), b = FeaturesOf(newKind, newFlags);
            if (!a.Known || !b.Known || a.Base != b.Base)
                return false;
            int unpaid = StepsTurnedOn(kind, flags, newKind, newFlags) & ~(paidSteps & SkiRunFees.PaidSteps);
            return unpaid == 0;
        }

        /// <summary>A features request that costs nothing and keeps m_Paid: fee-neutral (FeeNeutral), fee-lowering (FeeNotRaised), or one
        /// that turns on only paid steps (OnAgainPaid).</summary>
        public static bool FeaturesFree(byte kind, int flags, byte newKind, int newFlags, int oldFee, int newFee, byte paidSteps) =>
            FeeNeutral(kind, flags, newKind, newFlags) || FeeNotRaised(oldFee, newFee) || OnAgainPaid(kind, flags, newKind, newFlags, paidSteps);

        /// <summary>What a features request (TrailSystem.SetFeatures) costs and the m_Paid it writes. A free request (FeaturesFree: fee-neutral,
        /// a new fee at most the old flags' fee <paramref name="oldFee"/>, or only steps in <paramref name="paidSteps"/> turned on) costs 0 and keeps
        /// <paramref name="paid"/> exactly, even when it lags today's fee (a rates change, a converted run): EditCharge would settle that lag, and the
        /// Closed check, the Signs toggle, turning a feature off and turning a paid step on again are promised free. m_Paid is kept, never lowered:
        /// Off has never refunded (EditCharge: m_Paid keeps the most the trail ever paid, the delete refunds it all), so a lower m_Paid would only cut the
        /// later delete refund. Any other request (an unpaid step On, natural to Groomed with the step unpaid): EditCharge on the geometry share
        /// (<paramref name="geometryPaid"/>, TerrainParkRules.GeometryPaid), then the park features' own paid sum (<paramref name="featuresPaid"/>) goes
        /// back on top.</summary>
        public static int FeaturesCharge(byte kind, int flags, byte newKind, int newFlags, int paid, int geometryPaid, int featuresPaid, int oldFee,
                                         int newFee, byte paidSteps, out int newPaid)
        {
            if (FeaturesFree(kind, flags, newKind, newFlags, oldFee, newFee, paidSteps))
            {
                newPaid = paid;
                return 0;
            }
            int charge = EditCharge(geometryPaid, newFee, out int geo);
            newPaid = geo + featuresPaid;
            return charge;
        }

        /// <summary>The refund of a deleted trail: everything it paid (SkiTrail.m_Paid), never a fee recomputed from today's rates (a
        /// balance change or a rules sync must not change a refund). Negative or zero: nothing.</summary>
        public static int Refund(int paid) => paid > 0 ? paid : 0;

        /// <summary>The Charged of an undo step that took <paramref name="cost"/> from the city (create, edit, join, feature change).</summary>
        public static int ChargedForCost(int cost) => cost;

        /// <summary>The Charged of an undo step that paid <paramref name="refund"/> to the city (delete, cut): negative.</summary>
        public static int ChargedForRefund(int refund) => -refund;

        /// <summary>The city money the step itself booked: -Charged (a cost takes money, a refund gives it).</summary>
        public static int StepMoney(int charged) => -charged;

        /// <summary>The city money its undo books: the step's money reversed, +Charged. A cost comes back to the city; a refund is charged
        /// back, and the undo is refused when the city cannot pay it. Action + undo nets 0; doing the action again books StepMoney again.</summary>
        public static int UndoMoney(int charged) => charged;

        /// <summary>An undo step whose trails are gone does nothing. They went without a step of their own: the Resort Planner's Undo paid back all
        /// they had paid, a bulldozed Welcome Sign pays nothing. <paramref name="created"/>, <paramref name="changed"/>: the trails the step made and
        /// changed, and how many of each stand. A split or cut whose piece is gone is void too: its undo would give the piece back for free.
        /// <paramref name="joins"/>: the changed trails only bent their ends to the new one. A delete holds neither and is never void.</summary>
        public static bool UndoIsVoid(bool joins, int created, int createdLive, int changed, int changedLive) =>
            created + changed > 0 && (createdLive + changedLive == 0 || (!joins && changed > 0 && (changedLive == 0 || createdLive < created)));

        /// <summary>The Charged an undo reverses, with the trail the step created: gone, its fee (<paramref name="createdFee"/>) stays out.</summary>
        public static int LiveCharged(int charged, int createdFee, bool createdLive, IReadOnlyList<int> costs, Func<int, bool> live) =>
            LiveCharged(charged - createdFee, costs, live) + (createdLive ? createdFee : 0);

        /// <summary>The snow of an undone step lies as it did only for a short while: 6 game hours. Later the snow of today stays, or an undo would
        /// bring back a sheet that melted or was skied off long ago. A re-created trail then starts with the natural snow.</summary>
        public const uint SnowBackFrames = 262144u / 24u * 6u;
        public static bool SnowComesBack(uint frame, uint taken) => unchecked(frame - taken) <= SnowBackFrames;

        /// <summary>The Charged an undo reverses. <paramref name="costs"/>: what each trail of the step paid, null or empty for a step of one trail.
        /// A trail that is gone was refunded with everything it paid, so its cost stays out.</summary>
        public static int LiveCharged(int charged, IReadOnlyList<int> costs, Func<int, bool> live)
        {
            if (costs == null || costs.Count == 0)
                return charged;
            int sum = 0;
            for (int i = 0; i < costs.Count; i++)
                if (live(i))
                    sum += costs[i];
            return ChargedForCost(sum);
        }

        /// <summary>Can the city pay <paramref name="cost"/>? Unlimited money reads PlayerMoney.kMaxMoney. A free action always passes.</summary>
        public static bool CanPay(long money, int cost) => cost <= 0 || money >= cost;

        /// <summary>Skiers a day on the trail, the hub's capacity rule (SkiResortScore.RunSkiersPerDay without the served and open
        /// factors): ha x skiers per ha by band (45 / 25 / 15 / 7.5) x the natural (0.5) or cat track (0.25) factor. Flat: 0.</summary>
        public static int Capacity(SlopeBand band, byte kind, int flags, float areaM2)
        {
            RunFeatures f = FeaturesOf(kind, flags);
            if (!f.Known || !(areaM2 > 0f))
                return 0;
            double area = areaM2 < SkiResortScore.MaxCapacityAreaM2 ? areaM2 : SkiResortScore.MaxCapacityAreaM2;
            double skiers = area / 10000.0 * SkiResortScore.SkiersPerHa(SkiResortScore.BandState.Rated,(byte)band) * SkiResortScore.SkiersFactorOf(f);
            return (int)Math.Floor(skiers + 0.5);
        }

        // ---- geometry

        /// <summary>The spine length in plan (m): the polyline through the points.</summary>
        public static float LengthM(TrailShape s)
        {
            float len = 0f;
            for (int i = 1; i < s.Count; i++)
                len += math.distance(s.Pos[i - 1], s.Pos[i]);
            return len;
        }

        /// <summary>The plan area (m2): each segment's length x the mean of its two widths.</summary>
        public static float AreaM2(TrailShape s)
        {
            double a = 0.0;
            for (int i = 1; i < s.Count; i++)
                a += math.distance(s.Pos[i - 1], s.Pos[i]) * 0.5 * (s.Width[i - 1] + s.Width[i]);
            return (float)a;
        }

        /// <summary>A trail is skied downhill whatever way it was drawn: true when its first point stands lower than its last, so the
        /// readers that follow the skier reverse it (SkiCarrierSystem's spine, the sign plan's input; the saved shape keeps the drawn order).
        /// A NaN height reads false (keep the drawn order).</summary>
        public static bool DrawnUphill(float firstHeight, float lastHeight) => firstHeight < lastHeight;

        /// <summary>A copy of the shape in the opposite order (points, widths, flags).</summary>
        public static TrailShape Reversed(TrailShape s)
        {
            int n = s.Count;
            var r = new TrailShape(n);
            for (int i = 0; i < n; i++)
            {
                r.Pos[i] = s.Pos[n - 1 - i];
                r.Width[i] = s.Width[n - 1 - i];
                r.Flags[i] = s.Flags[n - 1 - i];
            }
            return r;
        }

        /// <summary>The arc length (m) at each point.</summary>
        public static float[] Arc(float2[] pos)
        {
            var arc = new float[pos.Length];
            for (int i = 1; i < pos.Length; i++)
                arc[i] = arc[i - 1] + math.distance(pos[i - 1], pos[i]);
            return arc;
        }

        /// <summary>The segment index k with arc[k] &lt;= s &lt;= arc[k + 1] (binary search; s clamped to the ends).</summary>
        public static int SegmentAt(float[] arc, float s)
        {
            int n = arc.Length;
            if (n < 2 || s <= arc[0])
                return 0;
            if (s >= arc[n - 1])
                return n - 2;
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (arc[mid] <= s)
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }

        /// <summary>Distance in plan from <paramref name="p"/> to the spine, the arc length of the closest spine point and the full width
        /// there. float.MaxValue for a shape with no segment.</summary>
        public static float DistanceToSpine(TrailShape s, float2 p, out float atM, out float widthM) =>
            DistanceToSpine(s, p, out atM, out widthM, out _);

        /// <summary>DistanceToSpine that also returns the closest spine point itself (<paramref name="pointM"/>), so a caller needs no arc
        /// table to place it. The shape's first point for a shape with no segment.</summary>
        public static float DistanceToSpine(TrailShape s, float2 p, out float atM, out float widthM, out float2 pointM)
        {
            float best = float.MaxValue, run = 0f;
            atM = 0f;
            widthM = 0f;
            pointM = s.Count > 0 ? s.Pos[0] : float2.zero;
            for (int i = 1; i < s.Count; i++)
            {
                float2 a = s.Pos[i - 1], b = s.Pos[i];
                float2 ab = b - a;
                float len2 = math.lengthsq(ab);
                float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
                float d = math.distance(p, a + ab * t);
                float seg = math.sqrt(len2);
                if (d < best)
                {
                    best = d;
                    atM = run + seg * t;
                    widthM = math.lerp(s.Width[i - 1], s.Width[i], t);
                    pointM = a + ab * t;
                }
                run += seg;
            }
            return best;
        }

        /// <summary>Two trails' corridors touch when the walls are at most this far apart (m), edge to edge: the skiers' graph (a branch off a
        /// trail, SkiRunGraphRules Split exits), the signs (a loose fork, TrailSignRules) and the trail tool's snap and stroke join
        /// (TrailEditRules.TouchMarginM) use this one constant.</summary>
        public const float CorridorMarginM = 25f;

        /// <summary>A point of one trail (its start, full width <paramref name="otherWidthM"/> there) lies <paramref name="distanceM"/> from
        /// another trail's spine (full width <paramref name="hostWidthM"/> at the nearest point): the corridors touch when the walls are at
        /// most <paramref name="marginM"/> apart.</summary>
        public static bool CorridorsTouch(float distanceM, float hostWidthM, float otherWidthM, float marginM = CorridorMarginM) =>
            distanceM <= 0.5f * (hostWidthM + otherWidthM) + marginM;

        /// <summary>True when <paramref name="p"/> lies on the trail: within half its width of the spine (plus a pick margin).</summary>
        public static bool Hits(TrailShape s, float2 p, float marginM, out float distanceM)
        {
            distanceM = DistanceToSpine(s, p, out _, out float w);
            return distanceM <= w * 0.5f + marginM;
        }

        // ---- the stroke

        /// <summary>Adds a raw sample (x, z, brush size) unless it lies closer than RawMinStepM to the last kept one. True when kept.</summary>
        public static bool AddRaw(List<float3> raw, float x, float z, float size)
        {
            var s = new float3(x, z, size);
            if (raw.Count > 0 && math.distance(raw[raw.Count - 1].xy, s.xy) < RawMinStepM)
                return false;
            raw.Add(s);
            return true;
        }

        /// <summary>Samples the cursor's move of one frame: points every <c>size x StrokeStepShare</c> from the last kept sample (or
        /// <paramref name="from"/> when there is none) to <paramref name="to"/>, the end point included, each through AddRaw. The same
        /// density the vanilla brush drag had (one sample every size x 0.25 m), so a fast drag does not leave long straight chords.
        /// Returns the number of samples kept. Capped at MaxStrokeSamplesPerFrame (a cursor jump across the map is not a stroke).</summary>
        public static int AddSegment(List<float3> raw, float2 from, float2 to, float size)
        {
            float2 a = raw.Count > 0 ? raw[raw.Count - 1].xy : from;
            float step = math.max(RawMinStepM, size * StrokeStepShare);
            float len = math.distance(a, to);
            int n = math.min(MaxStrokeSamplesPerFrame, math.max(1, (int)math.ceil(len / step)));
            int kept = 0;
            for (int i = 1; i <= n; i++)
            {
                float2 p = math.lerp(a, to, i / (float)n);
                if (AddRaw(raw, p.x, p.y, size))
                    kept++;
            }
            if (raw.Count == 0 && AddRaw(raw, to.x, to.y, size))
                kept++;
            return kept;
        }

        /// <summary>Raw samples (x, z, brush size = full width) to a trail shape: resample every SmoothStepM, a moving average over
        /// about half the mean width (3 passes, ends fixed), then points every ~PointStepM (the length split evenly) with the averaged
        /// width clamped to [MinWidthM, MaxWidthM], control nodes at both ends and about every ControlEveryM. Null when shorter than two
        /// smoothing steps. Deterministic: the same samples give the same shape.</summary>
        public static TrailShape Smooth(IReadOnlyList<float3> raw)
        {
            if (raw == null || raw.Count < 2)
                return null;
            var arc = new float[raw.Count];
            for (int i = 1; i < raw.Count; i++)
                arc[i] = arc[i - 1] + math.distance(raw[i - 1].xy, raw[i].xy);
            float len = arc[arc.Length - 1];
            if (!(len >= SmoothStepM * 2f))
                return null;
            int m = (int)math.ceil(len / SmoothStepM) + 1;
            var pos = new float2[m];
            var size = new float[m];
            int seg = 0;
            for (int k = 0; k < m; k++)
            {
                float at = math.min(len, k * SmoothStepM);
                while (seg < raw.Count - 2 && arc[seg + 1] < at)
                    seg++;
                float f = math.saturate((at - arc[seg]) / math.max(1e-4f, arc[seg + 1] - arc[seg]));
                pos[k] = math.lerp(raw[seg].xy, raw[seg + 1].xy, f);
                size[k] = math.lerp(raw[seg].z, raw[seg + 1].z, f);
            }
            float meanSize = 0f;
            for (int k = 0; k < m; k++)
                meanSize += size[k];
            meanSize /= m;
            int half = math.max(1, (int)math.round(math.clamp(meanSize * 0.5f, 4f, 24f) / SmoothStepM / 2f));
            for (int pass = 0; pass < 3; pass++)
            {
                var np = new float2[m];
                var ns = new float[m];
                for (int k = 0; k < m; k++)
                {
                    if (k == 0 || k == m - 1)
                    {
                        np[k] = pos[k];
                        ns[k] = size[k];
                        continue;
                    }
                    int a = math.max(0, k - half), b = math.min(m - 1, k + half);
                    float2 sp = 0f;
                    float ss = 0f;
                    for (int j = a; j <= b; j++)
                    {
                        sp += pos[j];
                        ss += size[j];
                    }
                    np[k] = sp / (b - a + 1);
                    ns[k] = ss / (b - a + 1);
                }
                pos = np;
                size = ns;
            }
            float[] s = Arc(pos);
            float total = s[m - 1];
            int pc = math.max(2, (int)math.ceil(total / PointStepM) + 1);
            if (pc > MaxPoints)
                pc = MaxPoints;
            var shape = new TrailShape(pc);
            int at2 = 0;
            int controlEvery = math.max(1, (int)math.round(ControlEveryM / (total / (pc - 1))));
            for (int k = 0; k < pc; k++)
            {
                float target = math.min(total, k * total / (pc - 1));
                while (at2 < m - 2 && s[at2 + 1] < target)
                    at2++;
                float f = math.saturate((target - s[at2]) / math.max(1e-4f, s[at2 + 1] - s[at2]));
                shape.Pos[k] = math.lerp(pos[at2], pos[at2 + 1], f);
                shape.Width[k] = math.clamp(math.lerp(size[at2], size[at2 + 1], f), MinWidthM, MaxWidthM);
                shape.Flags[k] = k == 0 || k == pc - 1 || k % controlEvery == 0 ? PointControl : 0;
            }
            return shape;
        }

        /// <summary>A straight trail from a to b with points every ~PointStepM (scripted tests, the dev trigger).</summary>
        public static TrailShape Line(float2 a, float2 b, float widthM)
        {
            float len = math.distance(a, b);
            int pc = math.clamp((int)math.ceil(len / PointStepM) + 1, 2, MaxPoints);
            var shape = new TrailShape(pc);
            int controlEvery = math.max(1, (int)math.round(ControlEveryM / PointStepM));
            for (int k = 0; k < pc; k++)
            {
                shape.Pos[k] = math.lerp(a, b, (float)k / (pc - 1));
                shape.Width[k] = math.clamp(widthM, MinWidthM, MaxWidthM);
                shape.Flags[k] = k == 0 || k == pc - 1 || k % controlEvery == 0 ? PointControl : 0;
            }
            return shape;
        }

        /// <summary>Why a shape cannot become a trail, or null when it can: too few points, too many, too short, a non-finite value or a
        /// width out of range. The key names a LocaleEN line SkiResort.Trail.REFUSE_*.</summary>
        public static string Refusal(TrailShape s)
        {
            if (s == null || s.Count < 2)
                return "REFUSE_SHORT";
            if (s.Count > MaxPoints)
                return "REFUSE_LONG";
            for (int i = 0; i < s.Count; i++)
            {
                if (!math.all(math.isfinite(s.Pos[i])) || !math.isfinite(s.Width[i]))
                    return "REFUSE_SHAPE";
                if (s.Width[i] < MinWidthM - 0.01f || s.Width[i] > MaxWidthM + 0.01f)
                    return "REFUSE_SHAPE";
            }
            return LengthM(s) < MinLengthM ? "REFUSE_SHORT" : null;
        }

        // ---- major roads

        /// <summary>A road without highway rules is major from this speed limit up (m/s, the game's RoadData.m_SpeedLimit = the prefab value
        /// / 3.6, decompile 1.7.0f1 Game.Prefabs/NetInitializeSystem.cs:2018). The test slot 7 capture on Corwen (PanoramaRoads.MajorMps)
        /// reads Medium Road 27.78, Small Road 22.22, alleys and gravel 16.67, highways 44.44-66.67. So 30 keeps small and medium roads
        /// allowed and takes the faster large roads. The prefab has no road class field (RoadPrefab: m_SpeedLimit, m_HighwayRules,
        /// m_ZoneBlock, m_TrafficLights).</summary>
        public const float MajorRoadMps = 30f;

        /// <summary>A road edge a new trail may not cross: highway rules (RoadFlags.UseHighwayRules, set from RoadPrefab.m_HighwayRules,
        /// NetInitializeSystem.cs:2029-2031) or a speed limit at MajorRoadMps or more. A non-finite speed reads not major.</summary>
        public static bool MajorRoad(bool highwayRules, float speedMps) => highwayRules || (math.isfinite(speedMps) && speedMps >= MajorRoadMps);

        /// <summary>The first road line (plan polylines of at-grade major road edges) the trail's spine crosses, or -1. A crossing is an
        /// intersection of a spine segment and a road segment (touching counts). A road whose bounds miss the spine's is skipped. Null or
        /// empty lists cross nothing.</summary>
        public static int FirstCrossedRoad(TrailShape s, IReadOnlyList<float2[]> roads)
        {
            if (s == null || s.Count < 2 || roads == null)
                return -1;
            Bounds(s.Pos, s.Count, out float2 lo, out float2 hi);
            for (int r = 0; r < roads.Count; r++)
                if (Crosses(s, lo, hi, roads[r]))
                    return r;
            return -1;
        }

        /// <summary>How many road lines the spine crosses (0 for null or empty).</summary>
        public static int CrossedRoadCount(TrailShape s, IReadOnlyList<float2[]> roads)
        {
            if (s == null || s.Count < 2 || roads == null)
                return 0;
            Bounds(s.Pos, s.Count, out float2 lo, out float2 hi);
            int n = 0;
            for (int r = 0; r < roads.Count; r++)
                if (Crosses(s, lo, hi, roads[r]))
                    n++;
            return n;
        }

        /// <summary>Refusal plus the major road rule: "REFUSE_HIGHWAY" when the spine crosses a road of <paramref name="roads"/>. For an
        /// edit, <paramref name="old"/> is the trail before it: only an edit that adds a crossing (more road lines crossed than before) is
        /// refused. So a trail a save holds across a highway stays as it is, stays editable, and its crossing may move along the road.</summary>
        public static string Refusal(TrailShape s, IReadOnlyList<float2[]> roads, TrailShape old = null)
        {
            string shape = Refusal(s);
            if (shape != null)
                return shape;
            if (roads == null || roads.Count == 0)
                return null;
            int now = old == null ? (FirstCrossedRoad(s, roads) >= 0 ? 1 : 0) : CrossedRoadCount(s, roads);
            if (now == 0)
                return null;
            return old != null && now <= CrossedRoadCount(old, roads) ? null : "REFUSE_HIGHWAY";
        }

        private static bool Crosses(TrailShape s, float2 lo, float2 hi, float2[] road)
        {
            if (road == null || road.Length < 2)
                return false;
            Bounds(road, road.Length, out float2 rLo, out float2 rHi);
            if (math.any(rHi < lo) || math.any(rLo > hi))
                return false;
            return PolylinesCross(s.Pos, s.Count, road);
        }

        private static void Bounds(float2[] pts, int n, out float2 lo, out float2 hi)
        {
            lo = new float2(float.MaxValue);
            hi = new float2(float.MinValue);
            for (int i = 0; i < n; i++)
            {
                lo = math.min(lo, pts[i]);
                hi = math.max(hi, pts[i]);
            }
        }

        private static bool PolylinesCross(float2[] a, int na, float2[] b)
        {
            for (int j = 0; j + 1 < b.Length; j++)
            {
                float2 b0 = b[j], b1 = b[j + 1];
                float2 bLo = math.min(b0, b1), bHi = math.max(b0, b1);
                for (int i = 0; i + 1 < na; i++)
                {
                    float2 a0 = a[i], a1 = a[i + 1];
                    if (math.any(math.max(a0, a1) < bLo) || math.any(math.min(a0, a1) > bHi))
                        continue;
                    if (SegmentsCross(a0, a1, b0, b1))
                        return true;
                }
            }
            return false;
        }

        /// <summary>Two plan segments meet (an end on the other segment counts; collinear overlaps count).</summary>
        public static bool SegmentsCross(float2 p0, float2 p1, float2 q0, float2 q1)
        {
            float d1 = Orient(q0, q1, p0), d2 = Orient(q0, q1, p1), d3 = Orient(p0, p1, q0), d4 = Orient(p0, p1, q1);
            if (((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f)))
                return true;
            return (d1 == 0f && OnSegment(q0, q1, p0)) || (d2 == 0f && OnSegment(q0, q1, p1)) ||
                   (d3 == 0f && OnSegment(p0, p1, q0)) || (d4 == 0f && OnSegment(p0, p1, q1));
        }

        private static float Orient(float2 a, float2 b, float2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        private static bool OnSegment(float2 a, float2 b, float2 p) => math.all(p >= math.min(a, b)) && math.all(p <= math.max(a, b));

        // ---- the profile

        /// <summary>The profile over the terrain: heights every SmoothStepM along the spine (<paramref name="heightAt"/> = the terrain
        /// height at a plan point), the drop (first minus last), the mean grade, and the steepest GradeWindowM window of the spine with its
        /// place. The band is the trail rule (RatingBandRules) on the spine: the trail's rating while SkiTrail.m_Rating
        /// is 0. <paramref name="count"/>: with LeftM, up to the end of the rating it has, or of <paramref name="keep"/>.</summary>
        public static TrailProfile Profile(TrailShape s, Func<float2, float> heightAt, bool count = false, SlopeBand keep = SlopeBand.Flat)
        {
            var p = new TrailProfile { MinWidthM = float.MaxValue };
            if (s == null || s.Count < 2)
                return default;
            float[] arc = Arc(s.Pos);
            float total = arc[arc.Length - 1];
            p.LengthM = total;
            p.AreaM2 = AreaM2(s);
            for (int i = 0; i < s.Count; i++)
            {
                p.MinWidthM = math.min(p.MinWidthM, s.Width[i]);
                p.MaxWidthM = math.max(p.MaxWidthM, s.Width[i]);
            }
            SpineLine line = SpineOf(s.Pos, arc);
            float[] at = line.D;
            int m = at.Length;
            var h = new float[m];
            p.TopM = float.MinValue;
            p.BottomM = float.MaxValue;
            for (int k = 0; k < m; k++)
            {
                h[k] = heightAt != null ? heightAt(line.At[k]) : 0f;
                p.TopM = math.max(p.TopM, h[k]);
                p.BottomM = math.min(p.BottomM, h[k]);
            }
            p.DropM = h[0] - h[m - 1];
            p.MeanGrade = total > 1f ? math.abs(p.DropM) / total : 0f;
            // the steepest window: GradeWindowM of arc (or the whole trail when shorter)
            p.MaxGrade = RatingBandRules.SteepestWindow(h, at, m, GradeWindowM, out int from, out int to);
            p.SteepFromM = at[from];
            p.SteepToM = at[to];
            var open = new int[m];
            p.DropGrade = RatingBandRules.DropGrade(h, at, m, open, out p.DropFromM, out p.DropToM);
            p.Band = RatingBandRules.BandOf(p.DropGrade, p.MaxGrade);
            if (count && total >= GradeWindowM && (keep == SlopeBand.Flat || keep >= p.Band))
            {
                p.LeftBand = (SlopeBand)math.max((int)SlopeBand.Green, math.max((int)keep, (int)p.Band));
                float left = RatingBandRules.Budget(h, at, m, p.LeftBand, GradeWindowM, LeftEndM, open);
                p.LeftM = left <= ShowLeftM ? left : 0f;
            }
            return p;
        }

        /// <summary>The center line as Profile and the rating (SkiSlopeClassifier.AddSpine) read it: a point about every SmoothStepM. Null for
        /// under 2 points or no length.</summary>
        public static SpineLine SpineOf(float2[] pos) => pos == null || pos.Length < 2 ? null : SpineOf(pos, Arc(pos));

        private static SpineLine SpineOf(float2[] pos, float[] arc)
        {
            float total = arc[arc.Length - 1];
            int m = math.max(2, (int)math.ceil(total / SmoothStepM) + 1);
            var line = new SpineLine { At = new float2[m], D = new float[m] };
            for (int k = 0; k < m; k++)
            {
                line.D[k] = math.min(total, k * total / (m - 1));
                line.At[k] = PointAt(pos, arc, line.D[k]);
            }
            return line;
        }

        /// <summary>Frames a stroke (or a pending drag's preview) must stay unchanged before the draw readout runs the ring rater: about
        /// 0.2 s at 60 fps. The ring rater costs about a frame on a long trail; at every readout (6 frames) a 894 m stroke dragged at
        /// 50.9 fps against 64 without the tool (p99 44 ms).</summary>
        public const int RingSettleFrames = 12;

        /// <summary>The longest held stroke (or dragged pending piece) the ring rater rates while the mouse is held (m). A longer one is rated
        /// once on release: the hold-still rating costs 16-33 ms per update at 1.3-5.2 km.</summary>
        public const float RateLiveMaxM = 1000f;

        /// <summary>A held stroke of <paramref name="lengthM"/> is rated live (else "Rated on release").</summary>
        public static bool RatesLive(float lengthM) => !(lengthM > RateLiveMaxM);

        /// <summary>Whether the draw readout runs the ring rater now: its rating is the profile's estimate (shown as "about"), the stroke is
        /// unchanged since that readout, it has held RingSettleFrames, and it is not longer than RateLiveMaxM. The release (the pending
        /// trail) always rates, once.</summary>
        public static bool RingDue(bool estimate, bool unchanged, int framesSinceReadout, float lengthM) =>
            estimate && unchanged && framesSinceReadout >= RingSettleFrames && RatesLive(lengthM);

        /// <summary>The band and grade a trail is shown with, in the draw tooltip, the hover tooltip and the built notice. The area
        /// rater's answer on the outline ring when it rated (the catalog's and the hub's number), else the spine profile's steepest window;
        /// the two differ by a point or so, so every reader must use this one.</summary>
        public static void RatingShown(in TrailProfile profile, bool ringRated, SlopeBand ringBand, float ringGrade, out SlopeBand band, out float grade)
        {
            band = ringRated ? ringBand : profile.Band;
            grade = ringRated ? ringGrade : profile.MaxGrade;
        }

        /// <summary>The plan point at arc length <paramref name="d"/> (clamped to the ends).</summary>
        public static float2 PointAt(float2[] pos, float[] arc, float d)
        {
            int k = SegmentAt(arc, d);
            float seg = arc[k + 1] - arc[k];
            float f = seg > 1e-6f ? math.saturate((d - arc[k]) / seg) : 0f;
            return math.lerp(pos[k], pos[k + 1], f);
        }

        /// <summary>The trail tool's winter snow line key (SkiResort.Trail.SKIERS_ + SNOW / SNOW_NO_GUNS, the skiers line's two forms). The guns share of SnowShares is where guns
        /// could make snow; it counts only for a trail built with snowmaking (FeaturesOf: groomed and FlagSnowmaking, the dock's Snow guns box).</summary>
        public static string SnowLineKey(byte kind, int flags) => FeaturesOf(kind, flags).Snowmaking ? "SNOW" : "SNOW_NO_GUNS";

        /// <summary>The skiers line's count form (SkiResort.Trail.SKIERS[_SNOW[_NO_GUNS]] + this): "_ONE" for exactly 1 ("Room for 1 skier a
        /// day", never "1 skiers"), else empty.</summary>
        public static string SkiersCountSuffix(int skiers) => skiers == 1 ? "_ONE" : string.Empty;

        /// <summary>The draw readout shows the skiers line and the fee only for a stroke that can be a trail: a stroke under MinLengthM
        /// (Refusal "REFUSE_SHORT") shows its rating, its size and the too-short line alone ("Room for 1 skier a day" and a fee beside
        /// "Too short" priced a trail that Create refuses).</summary>
        public static bool ReadoutPrices(string refusal) => refusal != "REFUSE_SHORT";

        /// <summary>The draw readout's skiers line: where it prices (ReadoutPrices), and not on a cat track (Cat track mode, Ski way
        /// included). A cat track is graded on Create, so a capacity from the band of today's ground is not what gets built.</summary>
        public static bool ReadoutSkiers(string refusal, byte kind) => ReadoutPrices(refusal) && kind != TrailCatTrack;

        /// <summary>Winter snow reliability of a trail by height: the share of its length (0..1) above the winter snow line (natural
        /// snow) and above the snowmaking line (guns can work). Heights every SmoothStepM along the spine. A NaN line (no climate) gives
        /// NaN shares; a shape without length gives 0.</summary>
        public static void SnowShares(TrailShape s, Func<float2, float> heightAt, float snowLineM, float gunsLineM,
                                      out float naturalShare, out float gunsShare)
        {
            naturalShare = gunsShare = 0f;
            if (s == null || s.Count < 2 || heightAt == null)
                return;
            if (float.IsNaN(snowLineM) || float.IsNaN(gunsLineM))
            {
                naturalShare = gunsShare = float.NaN;
                return;
            }
            float[] arc = Arc(s.Pos);
            float total = arc[arc.Length - 1];
            if (!(total > 0f))
                return;
            int m = math.max(2, (int)math.ceil(total / SmoothStepM) + 1);
            int nat = 0, guns = 0;
            for (int k = 0; k < m; k++)
            {
                float hgt = heightAt(PointAt(s.Pos, arc, math.min(total, k * total / (m - 1))));
                if (hgt >= snowLineM)
                    nat++;
                if (hgt >= gunsLineM)
                    guns++;
            }
            naturalShare = (float)nat / m;
            gunsShare = (float)guns / m;
        }
    }
}
