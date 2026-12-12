// A trail switched to natural. TrailSystem.SetFeatures adds FeatureMask to the request (TrailRules.NaturalClearsMask)
// and clears the request's guns and lights bits, so the switch clears both. These cases replay that arithmetic on the real SkiTrail and
// the fee and upkeep rules. Cases:
// - NS-1 NaturalClearsMask: only a non-natural trail made natural adds FeatureMask; every other request keeps its mask
// - NS-2 the switch: groomed + guns + lights -> natural leaves no guns / lights bit, keeps the other bits (Signs off, Closed, the band pin)
// - NS-3 the refund rule as before: the switch is free and keeps m_Paid; Groomed again is free; guns / lights on again with the paid
//          steps cost nothing (OnAgainPaid)
// - NS-4 billing (the playtest's "LitHa stayed 7.844"): a natural trail, stale bits or not, bills no grooming, no snowmaking, no lights
//          (SkiRunUpkeepRates.PisteUpkeep over FeaturesOf) and its fee is the natural fee
// - NS-5 the join compares the effective bits: a natural trail with stale bits (an older save) joins a clean natural one; groomed trails
//          with different lights still do not
// - NS-6 trails across major roads: MajorRoad on the game's speed bands; a new trail across one is
//          refused (REFUSE_HIGHWAY) and one beside it is not; an edit that adds a crossing is refused, one that keeps or moves a crossing a
//          save holds is not; the shape refusals come first; the pending Blocker names it

using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Entities;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>What TrailSystem.SetFeatures writes for a Groomed toggle (RequestFeatures(trail, kind, 0, 0)) on <paramref name="t"/>.</summary>
        private static SkiTrail ApplyGroomedToggle(SkiTrail t, byte newKind)
        {
            int mask = 0, bits = 0;
            if (TrailRules.NaturalClearsMask(t.m_Kind, newKind, 0) != 0)
            {
                mask |= TrailRules.FeatureMask;
                bits &= ~TrailRules.FeatureMask;
            }
            mask = TrailRules.FeatureRequestMask(mask);
            return t.WithKind(newKind).WithFlags(mask, bits & ~TrailRules.FlagPark);
        }

        private static void NaturalSwitchTests()
        {
            const string w = "NS";
            int guns = TrailRules.FlagSnowmaking, lights = TrailRules.FlagLights, fm = TrailRules.FeatureMask;
            byte g = TrailRules.TrailGroomed, n = TrailRules.TrailNatural;

            // NS-1
            Check(TrailRules.NaturalClearsMask(g, n, 0) == fm, w + "-1", "groomed -> natural must add FeatureMask");
            Check(TrailRules.NaturalClearsMask(g, n, TrailRules.FlagClosed) == (fm | TrailRules.FlagClosed), w + "-1", "the request's own mask stays");
            Check(TrailRules.NaturalClearsMask(n, n, 0) == 0 && TrailRules.NaturalClearsMask(n, g, 0) == 0 && TrailRules.NaturalClearsMask(g, g, lights) == lights &&
                  TrailRules.NaturalClearsMask(TrailRules.TrailCatTrack, TrailRules.TrailCatTrack, 0) == 0, w + "-1", "only the switch to natural adds the mask");

            // NS-2
            int start = guns | lights | TrailRules.FlagSignsOff | TrailRules.FlagClosed | TrailRules.FlagBandPinned | TrailRules.FlagOpen;
            SkiTrail src = SkiTrail.New(g, start, 400, 5000, 1);
            SkiTrail nat = ApplyGroomedToggle(src, n);
            Check(nat.m_Kind == n, w + "-2", "kind " + nat.m_Kind);
            Check((nat.m_Flags & fm) == 0, w + "-2", $"guns / lights bits stayed: 0x{nat.m_Flags:X}");
            Check((nat.m_Flags & ~fm) == (start & ~fm), w + "-2", $"another bit moved: 0x{start:X} -> 0x{nat.m_Flags:X}");
            Check(nat.m_Paid == 5000, w + "-2", "m_Paid " + nat.m_Paid);
            SkiTrail again = ApplyGroomedToggle(nat, g);
            Check(again.m_Kind == g && (again.m_Flags & fm) == 0, w + "-2", "Groomed again comes back plain (the toggles read Off)");

            // NS-3 the money, as SetFeatures computes it
            const float area = 20000f;
            byte paidSteps = TrailRules.PaidStepsOf(g, guns | lights);
            int oldFee = TrailRules.Fee(g, src.m_Flags, area), natFee = TrailRules.Fee(n, nat.m_Flags, area);
            int charge = TrailRules.FeaturesCharge(g, src.m_Flags, n, nat.m_Flags, 5000, 5000, 0, oldFee, natFee, paidSteps, out int paid);
            Check(charge == 0 && paid == 5000, w + "-3", $"the switch to natural charged {charge}, m_Paid {paid}");
            int plainFee = TrailRules.Fee(g, again.m_Flags, area);
            charge = TrailRules.FeaturesCharge(n, nat.m_Flags, g, again.m_Flags, 5000, 5000, 0, natFee, plainFee, paidSteps, out paid);
            Check(charge == 0 && paid == 5000, w + "-3", $"Groomed again charged {charge}, m_Paid {paid}");
            int litFlags = again.m_Flags | lights;
            charge = TrailRules.FeaturesCharge(g, again.m_Flags, g, litFlags, 5000, 5000, 0, plainFee, TrailRules.Fee(g, litFlags, area), paidSteps, out paid);
            Check(charge == 0 && paid == 5000 && TrailRules.OnAgainPaid(g, again.m_Flags, g, litFlags, paidSteps), w + "-3",
                  $"lights on again (paid once) charged {charge}");

            // NS-4 billing
            foreach (int stale in new[] { 0, guns, lights, guns | lights })
            {
                RunFeatures f = TrailRules.FeaturesOf(n, stale);
                RunUpkeep u = SkiRunUpkeepRates.PisteUpkeep(f, 7.844f, 7.844f);
                Check(!f.Groomed && !f.Snowmaking && !f.Lights, w + "-4", $"natural 0x{stale:X} reads features");
                Check(u.LitHa == 0f && u.Lights == 0f && u.Snowmaking == 0f && u.Grooming == 0f && u.Total == 0f, w + "-4",
                      $"natural 0x{stale:X} bills: lit {u.LitHa} ha, total {u.Total}");
                Check(TrailRules.Fee(n, stale, area) == TrailRules.Fee(n, 0, area), w + "-4", $"natural 0x{stale:X} fee differs");
            }
            RunUpkeep lit = SkiRunUpkeepRates.PisteUpkeep(TrailRules.FeaturesOf(g, lights), 7.844f, 7.844f);
            Check(lit.LitHa > 7.8f && lit.Lights > 0f, w + "-4", "control: a lit groomed trail bills its lights");

            // NS-5 the join bits
            Check(TrailRules.JoinFeatureBits(n, guns | lights) == TrailRules.JoinFeatureBits(n, 0), w + "-5", "stale natural bits refuse a join");
            Check(TrailRules.JoinFeatureBits(g, lights) != TrailRules.JoinFeatureBits(g, 0), w + "-5", "groomed lit / unlit must still differ");
            Check(TrailRules.JoinFeatureBits(g, guns | lights | TrailRules.FlagClosed) == (guns | lights), w + "-5", "only the feature bits count");
        }

        private static void MajorRoadTests()
        {
            const string w = "NS-6";
            // The speed bands of the test slot 7 capture (m/s): highways 44.44-66.67, Medium Road 27.78, Small Road 22.22, alleys 16.67
            Check(TrailRules.MajorRoad(true, 16.67f) && TrailRules.MajorRoad(false, 33.33f) && TrailRules.MajorRoad(false, 44.44f), w,
                  "highway rules at any speed, and a large road's speed, are major");
            Check(!TrailRules.MajorRoad(false, 27.78f) && !TrailRules.MajorRoad(false, 22.22f) && !TrailRules.MajorRoad(false, 16.67f), w,
                  "medium, small roads and alleys stay allowed");
            Check(!TrailRules.MajorRoad(false, float.NaN), w, "a non-finite speed reads not major");

            // A highway running east-west along z = 0; trails drawn north-south
            var roads = new List<float2[]> { new[] { new float2(-500f, 0f), new float2(0f, 0f), new float2(500f, 0f) } };
            TrailShape across = TrailRules.Line(new float2(0f, 200f), new float2(0f, -200f), 30f);
            TrailShape beside = TrailRules.Line(new float2(0f, 200f), new float2(0f, 20f), 30f);
            Check(TrailRules.Refusal(across, roads) == "REFUSE_HIGHWAY", w, "a new trail across a major road is refused");
            Check(TrailRules.Refusal(beside, roads) == null, w, "a trail that stops short of the road is built");
            Check(TrailRules.Refusal(across, null) == null && TrailRules.Refusal(across, new List<float2[]>()) == null, w,
                  "no road list (the shape-only callers) refuses nothing more");
            Check(TrailRules.Refusal(across) == null, w, "the shape-only Refusal is unchanged");
            TrailShape shortAcross = TrailRules.Line(new float2(0f, 5f), new float2(0f, -5f), 30f);
            Check(TrailRules.Refusal(shortAcross, roads) == "REFUSE_SHORT", w, "the shape refusal comes first");

            // Edits: the old shape's crossings count (save compatibility: a trail a save holds across a highway stays editable)
            TrailShape moved = TrailRules.Line(new float2(40f, 200f), new float2(40f, -200f), 30f);
            Check(TrailRules.Refusal(moved, roads, across) == null, w, "an edit that moves an existing crossing along the road is allowed");
            Check(TrailRules.Refusal(across, roads, beside) == "REFUSE_HIGHWAY", w, "an edit that adds a crossing is refused");
            Check(TrailRules.Refusal(beside, roads, across) == null, w, "an edit that removes a crossing is allowed");
            var two = new List<float2[]>(roads) { new[] { new float2(-500f, -100f), new float2(500f, -100f) } };
            TrailShape oneOfTwo = TrailRules.Line(new float2(0f, 200f), new float2(0f, -50f), 30f);
            Check(TrailRules.CrossedRoadCount(across, two) == 2 && TrailRules.CrossedRoadCount(oneOfTwo, two) == 1, w, "the crossing count");
            Check(TrailRules.Refusal(across, two, oneOfTwo) == "REFUSE_HIGHWAY", w, "an edit that adds a second crossing is refused");

            // The pending trail's Create button (TrailPending.Blocker) names it; without roads it does not
            var pieces = new List<TrailShape> { across };
            Check(TrailPending.Blocker(pieces, TrailRules.TrailGroomed, 0, long.MaxValue, roads, out _) == "REFUSE_HIGHWAY", w,
                  "the pending Blocker refuses a piece across a major road");
            Check(TrailPending.Blocker(pieces, TrailRules.TrailGroomed, 0, long.MaxValue, out _) == null, w, "the old Blocker overload is unchanged");

            // The segment test
            Check(TrailRules.SegmentsCross(new float2(0f, -1f), new float2(0f, 1f), new float2(-1f, 0f), new float2(1f, 0f)), w, "a plus crosses");
            Check(!TrailRules.SegmentsCross(new float2(0f, 1f), new float2(0f, 2f), new float2(-1f, 0f), new float2(1f, 0f)), w, "a gap does not");
            Check(TrailRules.SegmentsCross(new float2(0f, 0f), new float2(0f, 2f), new float2(-1f, 0f), new float2(1f, 0f)), w, "a touch counts");
        }
    }
}
