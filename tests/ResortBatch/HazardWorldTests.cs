// 1.1 r21/avaworld: avalanches in the world (HazardWorldRules; pure: Unity.Mathematics + AvalancheRules + SkiDayRules + HazardSlideRules).
//   AV-D1   The daytime gate order: switches, the injury option, the city's disasters, coverage (a patrolled trail never slides by day),
//           lift hours (08:00 up to 16:30), open, debris, the 0.40 floor.
//   AV-D2   The daytime chance (DayHourShare x (H - 0.40) / 0.60; NaN and H under 0.40 give 0) and the hour's dice (deterministic, its own
//           salt, by hour).
//   AV-D3   The injury cap: 2 a slide, 1 with an active patrol building; only skiers inside the corridor, nearest the center line first.
//   AV-D4   The catch host: the patrol building, else the base station, else none (never a release mid-slope).
//   AV-D5   Release first, injure after: same frame waits, a rider in a vehicle or a custody table waits, a later frame free injures; gone,
//           already hurt or past the wait drops. The vanilla flags Injured | RequireTransport.
//   AV-D6   Roads: vanilla's speed factor at the debris wear (50 %), the wear after a slide, cleared, the fallback; a road across the corridor
//           is worn, a tunnel is untouched, a snow shed net edge over the crossing spares it (part of the crossing does not; r24: the band
//           test, along, across, 12 m above, beside; source gate: net search tree + layer bit, no object name). r46 (owner decision
//           2026-12-09, r42's host Elevation widening taken back): a shed on the terrain does not cover a road raised 4.5 m over it (debris),
//           a shed at the road's height does; a host sample more than BridgeClearanceM over the terrain is a bridge (spared: slot 15b's
//           8-17 m road), a road on the ground or on raised terrain is not, an abutment edge with a sample on the ground gets debris (r54:
//           a sample between its ends; an end on the ground of an edge with a body bridge sample is a joint, left to the neighbor: the
//           r49 check's edge 57046 at 8.0 / 10.2 m with its rim joint on the ground is spared, the rim road keeps its debris); the
//           clearance clears AvalancheLookRules' pile + block + 2 m and stays under vanilla's 8 m pillars; source gates: no HostElevation /
//           hostLiftM, the terrain sample in both scans, one Hazard [bridge] line per slide.
//   AV-D7   The cut-off gate on and off: SkiDayRules.AreaStateOf gives CutOff while debris lies on the sign's or a base's road, Open once
//           cleared; the [area] log key.
//   AV-D8   The season replay with daytime slides (ReplayDaytime) over the fixture climates and Corwen's measured year: INFO lines, the
//           worst uncovered steep trail expects at most DayTargetMax slides a year, Corwen's steep trail more than 0 (it can happen).
//   AV-D9   Source gate, the custody order: ReleaseHurt calls ReleaseRider before SkiHurtSystem.NoteReleased; AddHealthProblem is made only
//           in SkiHurtSystem.cs; no hazard file calls ReleaseHurt.
//   AV-D10  Source gate, custody first in the daytime slide: Occupancy before Slide, Slide before QueueSlideCatch.
//   AV-D11  The option: "Avalanches can injure people" default on; off gives no daytime roll at any hour or danger.
//   AV-D12  The custody-safe road path: no hazard file writes a lane blockage or a LaneObject buffer (slow only, never a closure).
//   AV-D13  The upper slope taper: terrain T 1 from 37 to 50 deg, linear down to 0.3 at 60 deg, 0.3 above; the kind factor still applies.
//   AV-D14  The skier trigger: weight 1 + 0.5 n (n on or above the start zone, at most 4), the weighted chance, the zone test.
//   AV-D15  The forest anchor: trees per hectare in the start zone (no anchor up to 28, the full 0.6 from 100), a trail cut through
//           forest keeps little of it; the season replay of an anchored trail closes no more days than the bare one (INFO: the days).
//   AV-D16  Tracks (r24): a hit track lane runs at half its composition speed (never raised, NaN / 0 composition left alone); the
//           fallback restores only a lane still at the half speed; the load sweep puts exactly half back to full and keeps any other
//           value (full, a vanilla rebuild, a lane at 0.4 x).
//   AV-D17  Source gate, tracks: no Updated tag, only TrackLane.m_SpeedLimit written, nothing saved, the sweep before the switch test.
//   AV-D18  Bridges: sizes 4 and 5 hit a deck up to 12 and 22 m, a shed on it protects, the map (DeckTally) agrees with the slide.
//   (AV-D8 replays the daytime slides at 0, 2 and 4 skiers on the start zone; the target holds at 2, the busy case.)

using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class HazardWorldTests
    {
        private const string Tag = "hazard/";
        private const string ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        /// <summary>The owner's target: about one daytime slide every few seasons on an uncovered steep trail. The worst fixture year may
        /// expect at most this many.</summary>
        private const double DayTargetMax = 0.5;
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Gate();
            Chance();
            Catch();
            Injure();
            Roads();
            CutOff();
            Replay();
            CustodyOrder();
            DaySource();
            Option();
            SlowOnly();
            Taper();
            Trigger();
            Forest();
            Tracks();
            TrackSource();
            SlidesOnBridges();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        // ------------------------------------------------------------------------------------------------------------------------ AV-D1, D2

        private static DaySlideGate G(bool on = true, bool av = true, bool inj = true, bool dis = true, bool cov = false, double hour = 11.0,
                                      bool open = true, bool debris = false, double h = 0.45) =>
            HazardWorldRules.DayGate(on, av, inj, dis, cov, hour, open, debris, h);

        private static void Gate()
        {
            Check(G() == DaySlideGate.Roll, "AV-D1", "every gate open does not roll");
            Check(G(on: false) == DaySlideGate.SwitchOff && G(av: false) == DaySlideGate.SwitchOff, "AV-D1", "a switch off rolls");
            Check(HazardWorldRules.CanInjure(true, true, true, true) && !HazardWorldRules.CanInjure(false, true, true, true) && !HazardWorldRules.CanInjure(true, false, true, true) &&
                  !HazardWorldRules.CanInjure(true, true, false, true) && !HazardWorldRules.CanInjure(true, true, true, false), "AV-D1", "each switch alone ends the injuries");
            Check(G(inj: false) == DaySlideGate.InjuriesOff && G(inj: false, dis: false) == DaySlideGate.InjuriesOff, "AV-D1",
                  "the injury option off rolls (or is not checked before the disasters)");
            Check(G(dis: false) == DaySlideGate.DisastersOff, "AV-D1", "the city's Natural disasters off rolls");
            Check(G(cov: true) == DaySlideGate.Covered && G(cov: true, h: 1.0) == DaySlideGate.Covered, "AV-D1",
                  "a covered (patrolled) trail rolls by day: no injury on a covered trail");
            Check(G(hour: 8.99) == DaySlideGate.NotNow && G(hour: 9.0) == DaySlideGate.Roll && G(hour: 16.0) == DaySlideGate.Roll &&
                  G(hour: 16.5) == DaySlideGate.NotNow && G(hour: 5.0) == DaySlideGate.NotNow, "AV-D1",
                  "lift hours are not 09:00 up to 16:30 (the morning window belongs to the early slides)");
            Check(G(open: false) == DaySlideGate.Closed && G(debris: true) == DaySlideGate.Debris, "AV-D1", "a closed trail or one with debris rolls");
            Check(G(h: 0.39) == DaySlideGate.Low && G(h: double.NaN) == DaySlideGate.Low && G(h: 0.40) == DaySlideGate.Roll, "AV-D1", "the 0.40 floor");
        }

        private static void Chance()
        {
            Check(HazardWorldRules.DayChance(0.39) == 0.0 && HazardWorldRules.DayChance(0.40) == 0.0 && HazardWorldRules.DayChance(double.NaN) == 0.0,
                  "AV-D2", "H <= 0.40 or NaN has a daytime chance");
            Check(Near(HazardWorldRules.DayChance(1.0), HazardWorldRules.DayHourShare, 1e-12) &&
                  Near(HazardWorldRules.DayChance(0.5), HazardWorldRules.DayHourShare / 6.0, 1e-12) &&
                  Near(HazardWorldRules.DayChance(2.0), HazardWorldRules.DayHourShare, 1e-12), "AV-D2", "DayChance != DayHourShare x (H - 0.40) / 0.60, clamped");
            Check(HazardWorldRules.DayHourShare < HazardSlideRules.SlideDayShare, "AV-D2", "an hourly daytime chance is not smaller than the morning's day chance");
            double a = HazardWorldRules.DayDice(123456, -98765, 4711, 10), b = HazardWorldRules.DayDice(123456, -98765, 4711, 10);
            Check(a == b && a >= 0.0 && a < 1.0, "AV-D2", "the hour's dice are not deterministic in [0, 1)");
            Check(HazardWorldRules.DayDice(123456, -98765, 4711, 11) != a && HazardWorldRules.DayDice(123456, -98765, 4712, 10) != a &&
                  HazardSlideRules.Dice(123456, -98765, 4711) != a, "AV-D2", "the hour's dice ignore the hour or the day, or equal the morning dice");
            int n = 20000, low = 0;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double d = HazardWorldRules.DayDice(i * 7919, -i * 104729, i / 24, i % 24);
                sum += d;
                if (d < 0.25)
                    low++;
            }
            Check(Near(sum / n, 0.5, 0.02) && Near(low / (double)n, 0.25, 0.02), "AV-D2", $"the hour's dice are not uniform (mean {sum / n:F3})");
            Check(HazardWorldRules.DaySlides(1.0, 0, 5, 6, 7, 9) == (HazardWorldRules.DayDice(5, 6, 7, 9) < HazardWorldRules.DayHourShare), "AV-D2",
                  "DaySlides != dice < chance");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D3, D4

        private static void Catch()
        {
            Check(HazardWorldRules.CatchCap(false) == 2 && HazardWorldRules.CatchCap(true) == 1 && HazardWorldRules.MaxHurtPerSlide == 2, "AV-D3",
                  "the injury cap is not 2 a slide (1 with a patrol building)");
            // five skiers: squared distances to the center line; half width 10 m (100 m^2)
            float[] d2 = { 50f, 400f, 4f, 99f, 4f };
            uint[] key = { 5u, 4u, 9u, 2u, 1u };
            int[] p = HazardWorldRules.PickCaught(d2, key, 5, 10f, 2);
            Check(p.Length == 2 && p[0] == 4 && p[1] == 2, "AV-D3", "not the nearest two (ties by key): " + string.Join(",", p));
            p = HazardWorldRules.PickCaught(d2, key, 5, 10f, 1);
            Check(p.Length == 1 && p[0] == 4, "AV-D3", "the patrol cap does not keep only the nearest");
            p = HazardWorldRules.PickCaught(d2, key, 5, 10f, 9);
            Check(p.Length == 4 && Array.IndexOf(p, 1) < 0, "AV-D3", "a skier outside the corridor (20 m out) is caught");
            Check(HazardWorldRules.PickCaught(d2, key, 5, 1f, 2).Length == 0 && HazardWorldRules.PickCaught(new float[0], new uint[0], 0, 10f, 2).Length == 0,
                  "AV-D3", "a narrow corridor or an empty trail catches someone");
            Check(HazardWorldRules.CatchHost(true, true) == CatchSpot.Patrol && HazardWorldRules.CatchHost(true, false) == CatchSpot.Patrol &&
                  HazardWorldRules.CatchHost(false, true) == CatchSpot.Base && HazardWorldRules.CatchHost(false, false) == CatchSpot.None, "AV-D4",
                  "the catch host is not patrol, then base, then none");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D5

        private static void Injure()
        {
            const uint rel = 1000;
            Check(HazardWorldRules.Injure(true, false, false, false, rel, rel) == InjureStep.Wait, "AV-D5", "injured in the release frame");
            Check(HazardWorldRules.Injure(true, true, false, false, rel, rel + 5) == InjureStep.Wait, "AV-D5", "injured while in a vehicle");
            Check(HazardWorldRules.Injure(true, false, true, false, rel, rel + 5) == InjureStep.Wait, "AV-D5", "injured while in a custody table");
            Check(HazardWorldRules.Injure(true, false, false, false, rel, rel + 1) == InjureStep.Injure, "AV-D5", "a free walker a frame later is not injured");
            Check(HazardWorldRules.Injure(false, false, false, false, rel, rel + 1) == InjureStep.Drop &&
                  HazardWorldRules.Injure(true, false, false, true, rel, rel + 1) == InjureStep.Drop, "AV-D5", "a gone or already hurt citizen is not dropped");
            Check(HazardWorldRules.Injure(true, true, false, false, rel, rel + HazardWorldRules.InjureWithinFrames + 1) == InjureStep.Drop &&
                  HazardWorldRules.Injure(true, false, false, false, rel, rel + HazardWorldRules.InjureWithinFrames) == InjureStep.Injure, "AV-D5",
                  "the wait does not end at InjureWithinFrames");
            Check(HazardWorldRules.Injure(true, false, false, false, uint.MaxValue - 1, 1) == InjureStep.Injure, "AV-D5", "the frame wrap");
            Check(HazardWorldRules.InjuryFlags == 12, "AV-D5", "the injury flags are not Injured (4) | RequireTransport (8)");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D6

        private static void Roads()
        {
            Check(Near(HazardWorldRules.SpeedFactor(10f), 0.5, 1e-6) && HazardWorldRules.SpeedFactor(2.5f) == 1f && HazardWorldRules.SpeedFactor(0f) == 1f,
                  "AV-D6", "the speed factor is not vanilla's (50 % at wear 10, none under 2.5)");
            Check(HazardWorldRules.WearAfterSlide(0f) == 10f && HazardWorldRules.WearAfterSlide(10f) == 10f && HazardWorldRules.WearAfterSlide(float.NaN) == 10f,
                  "AV-D6", "the wear after a slide");
            Check(HazardWorldRules.Cleared(2.4f) && !HazardWorldRules.Cleared(2.5f) && !HazardWorldRules.Cleared(10f) && HazardWorldRules.Cleared(float.NaN),
                  "AV-D6", "cleared is not wear under 2.5");
            Check(HazardWorldRules.WearAfterFallback(10f, 1.5f) == 1.5f && HazardWorldRules.WearAfterFallback(1f, 1.5f) == 1f &&
                  HazardWorldRules.WearAfterFallback(10f, float.NaN) == 0f, "AV-D6", "the fallback is not the wear before, never higher than now");
            Check(HazardWorldRules.EdgeFate(false, 0, 0, 0) == RoadEdgeFate.Miss && HazardWorldRules.EdgeFate(true, 3, 0, 0) == RoadEdgeFate.Tunnel &&
                  HazardWorldRules.EdgeFate(false, 3, 3, 0) == RoadEdgeFate.Shed && HazardWorldRules.EdgeFate(false, 3, 2, 0) == RoadEdgeFate.Debris &&
                  HazardWorldRules.EdgeFate(true, 0, 0, 0) == RoadEdgeFate.Miss && HazardWorldRules.EdgeFate(false, 3, 0, 3) == RoadEdgeFate.Bridge &&
                  HazardWorldRules.EdgeFate(false, 3, 1, 2) == RoadEdgeFate.Shed && HazardWorldRules.EdgeFate(false, 3, 0, 2) == RoadEdgeFate.Debris &&
                  HazardWorldRules.EdgeFate(true, 3, 0, 3) == RoadEdgeFate.Tunnel, "AV-D6", "the edge fate order (r46: bridge after shed, a sample on the ground wins)");
            Check(HazardWorldRules.IsTunnel(true, new float2(-8f, -6f), true) && !HazardWorldRules.IsTunnel(true, new float2(-8f, 0f), true) &&
                  !HazardWorldRules.IsTunnel(true, new float2(-8f, -6f), false) && !HazardWorldRules.IsTunnel(false, new float2(-8f, -6f), true), "AV-D6",
                  "the tunnel test is not vanilla's (both ends below and the Tunnel flag)");
            // r46: the bridge clearance. Strictly more than BridgeClearanceM over the terrain; a NaN terrain (no heightmap) is never a bridge
            Check(HazardWorldRules.Bridged(105.01f, 100f) && !HazardWorldRules.Bridged(105f, 100f) && !HazardWorldRules.Bridged(100.3f, 100f) &&
                  !HazardWorldRules.Bridged(130f, float.NaN) && !HazardWorldRules.Bridged(float.NaN, 0f) && !HazardWorldRules.Bridged(-20f, 0f), "AV-D6",
                  "the bridge test is not 'more than BridgeClearanceM over the terrain'");
            // the clearance clears the deposit: AvalancheLookRules' pile top plus its tallest block; under vanilla's 8 m
            // pillar threshold (every pillar bridge is spared). AvalancheLookRules is not linked here: its constants are read from the source.
            string look = File.ReadAllText(Path.Combine(SystemsDir, "AvalancheLookRules.cs"));
            float pileMax = LookConst(look, "PileMaxM"), blockMax = LookConst(look, "BlockMaxHeightM");
            Check(!float.IsNaN(pileMax) && !float.IsNaN(blockMax) && HazardWorldRules.BridgeClearanceM >= pileMax + blockMax &&
                  HazardWorldRules.BridgeClearanceM < 8f, "AV-D6",
                  $"BridgeClearanceM {HazardWorldRules.BridgeClearanceM} must be at least the pile top {pileMax} + block {blockMax} and under 8 m");
            // the runout runs north along x = 0 (y 0..200), half width 30 m; a road runs east-west at y = 100 from x -200 to 200, terrain 0
            float2[] runout = { new float2(0f, 0f), new float2(0f, 100f), new float2(0f, 200f) };
            var road = Line(HazardWorldRules.EdgeSamples, 0f);
            float[] flat = Ground(HazardWorldRules.EdgeSamples, 0f);
            HazardWorldRules.CountSamples(road, In(road, runout, 30f), null, flat, out int inside, out int under, out int bridged);
            Check(inside == 1 && under == 0 && bridged == 0 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  $"a road on the ground across the corridor is not worn (inside {inside}, bridged {bridged})");
            Check(HazardWorldRules.EdgeFate(true, inside, under, bridged) == RoadEdgeFate.Tunnel, "AV-D6", "a tunnel across the corridor is touched");
            // a road on raised terrain (the player's berm 30 m up, the road on it) is on the ground: debris
            HazardWorldRules.CountSamples(Line(HazardWorldRules.EdgeSamples, 30f), In(Line(HazardWorldRules.EdgeSamples, 30f), runout, 30f), null, Ground(HazardWorldRules.EdgeSamples, 30f),
                out inside, out under, out bridged);
            Check(inside == 1 && bridged == 0 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  "a road on raised terrain counts as a bridge (the terrain under it is the measure, not its elevation)");
            // r24: a shed net edge along the road over the crossing (x -20..20, half width 8 m, at road height)
            ShedBand[] shed = { Band(new float3(-20f, 0f, 100f), new float3(20f, 0f, 100f), 8f) };
            HazardWorldRules.CountSamples(road, In(road, runout, 30f), shed, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Shed, "AV-D6",
                  "a snow shed edge over the crossing does not protect the edge");
            // a denser road (25 samples, 3 in the corridor) with a shed over the east half of the crossing only
            var dense = Line(25, 0f);
            ShedBand[] half = { Band(new float3(1f, 0f, 100f), new float3(40f, 0f, 100f), 8f) };
            HazardWorldRules.CountSamples(dense, In(dense, runout, 30f), half, Ground(25, 0f), out inside, out under, out bridged);
            Check(inside == 3 && under == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  $"a shed over part of the crossing spares the edge (inside {inside}, under {under})");
            ShedBand[] far = { Band(new float3(500f, 0f, 100f), new float3(540f, 0f, 100f), 8f) };
            HazardWorldRules.CountSamples(road, In(road, runout, 30f), far, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 0, "AV-D6", "a shed elsewhere protects the edge");
            // a shed crossing the road at right angles (x = 0, z 80..120): the crossing sample lies inside its band
            ShedBand[] across = { Band(new float3(0f, 0f, 80f), new float3(0f, 0f, 120f), 8f) };
            HazardWorldRules.CountSamples(road, In(road, runout, 30f), across, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 1, "AV-D6", "a shed across the road over the crossing does not protect it");
            // a shed on a bridge 12 m above the road (the band's height test): no protection
            ShedBand[] above = { Band(new float3(-20f, 12f, 100f), new float3(20f, 12f, 100f), 8f) };
            HazardWorldRules.CountSamples(road, In(road, runout, 30f), above, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 0, "AV-D6", "a shed 12 m above the road protects it (the band's height test)");
            // the shed beside the road (spine 10 m off, half width 8 m): no protection
            ShedBand[] beside = { Band(new float3(-20f, 0f, 110f), new float3(20f, 0f, 110f), 8f) };
            HazardWorldRules.CountSamples(road, In(road, runout, 30f), beside, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 0, "AV-D6", "a shed 10 m beside the road (half width 8 m) protects it");
            // r46 (r42 taken back): a road the net tool raised 4.5 m (retaining walls, under the bridge clearance) and a shed on the terrain
            // under it: the shed does not cover it (only BandDyM of the shed's own height counts) and it is no bridge: debris
            ShedBand[] onTerrain = { Band(new float3(-20f, 0f, 100f), new float3(20f, 0f, 100f), 8f) };
            var walled = Line(HazardWorldRules.EdgeSamples, 4.5f);
            HazardWorldRules.CountSamples(walled, In(walled, runout, 30f), onTerrain, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 0 && bridged == 0 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  "a shed on the terrain covers a road raised 4.5 m over it (r42's widening must stay gone)");
            Check(!SnowShedRules.UnderShed(walled[4], onTerrain), "AV-D6", "UnderShed widens the band beyond BandDyM");
            // the same shed at the road's own height covers it
            ShedBand[] atRoad = { Band(new float3(-20f, 4.5f, 100f), new float3(20f, 4.5f, 100f), 8f) };
            HazardWorldRules.CountSamples(walled, In(walled, runout, 30f), atRoad, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Shed, "AV-D6",
                  "a shed at the road's own height does not cover it");
            // slot 15b's road: raised 8 .. 17 m over terrain 0 (Elevation 8.0 / 17.07): a bridge sample (12.5 m at the crossing), spared as a
            // bridge with or without a shed on the terrain under it; without terrain heights it is on the ground and the terrain shed does not cover it
            var raised = new float3[HazardWorldRules.EdgeSamples];
            for (int k = 0; k < raised.Length; k++)
                raised[k] = new float3(-200f + 400f * k / (raised.Length - 1), 8f + 9f * k / (raised.Length - 1), 100f);
            HazardWorldRules.CountSamples(raised, In(raised, runout, 30f), onTerrain, null, out inside, out under, out bridged);
            Check(inside == 1 && under == 0 && bridged == 0 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  "without terrain heights a shed on the terrain covers a road 12 m above it");
            HazardWorldRules.CountSamples(raised, In(raised, runout, 30f), onTerrain, flat, out inside, out under, out bridged);
            Check(inside == 1 && under == 0 && bridged == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Bridge, "AV-D6",
                  $"a road 12.5 m over the terrain at the crossing is not spared as a bridge (under {under}, bridged {bridged})");
            Check(Near(HazardWorldRules.LowestDeckM(raised, In(raised, runout, 30f), flat), 12.5, 1e-4) && float.IsNaN(HazardWorldRules.LowestDeckM(road, In(road, runout, 30f), flat)),
                  "AV-D6", "the lowest deck is not the bridge sample's height over the terrain (NaN without one)");
            // a bridge whose corridor holds one sample on the ground (an abutment): debris
            var abutment = Line(25, 0f);
            abutment[12].y = 9f;   // x = 0 on a 9 m deck, x = -16.7 and 16.7 on the ground
            HazardWorldRules.CountSamples(abutment, In(abutment, runout, 30f), null, Ground(25, 0f), out inside, out under, out bridged);
            Check(inside == 3 && bridged == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  $"an edge with samples on the ground in the corridor is spared as a bridge (inside {inside}, bridged {bridged})");
            // r54 (r49 check: edge 57046:3, Elevation 8 / 12.3 m, got debris; its neighbor bridge 57044:3, lowest deck 7.0 m, was spared; the
            // ground edges 57045 / 57047 / 57048 got debris): a level deck leaving the valley rim. The end sample on the rim (t = 0, the node
            // it shares with the road on the ground) sits on the terrain; the terrain falls away under the body: 8.0, then the middle's mean
            // (8 + 12.3) / 2, then 12.3 m, and the far end joins 57044 at 7.0 m. The corridor (x 0 .. 50) holds the rim joint and two deck samples.
            float[] clear57046 = { 0f, 8.0f, 10.15f, 12.3f, 12.3f, 12.3f, 12.3f, 12.3f, 7.0f };
            var deck = new float3[HazardWorldRules.EdgeSamples];
            var valley = new float[HazardWorldRules.EdgeSamples];
            for (int k = 0; k < deck.Length; k++)
            {
                deck[k] = new float3(20f * k, 100f, 100f);
                valley[k] = 100f - clear57046[k];
            }
            float2[] gully = { new float2(20f, 0f), new float2(20f, 100f), new float2(20f, 200f) };
            HazardWorldRules.CountSamples(deck, In(deck, gully, 30f), null, valley, out inside, out under, out bridged, out int joints);
            Check(inside == 2 && bridged == 2 && joints == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Bridge, "AV-D6",
                  $"r54: the 57046 deck (8.0 / 10.2 m over the terrain, its rim joint on the ground) is not spared as a bridge (inside {inside}, " +
                  $"bridged {bridged}, joints {joints})");
            string heights = HazardWorldRules.HeightsText(deck, valley, In(deck, gully, 30f));
            Check(heights.StartsWith("0.0* 8.0* 10.", StringComparison.Ordinal) && heights.EndsWith(" 12.3 7.0", StringComparison.Ordinal) && heights.Split(' ').Length == 9 &&
                  HazardWorldRules.AnyRaised(deck, valley) && !HazardWorldRules.AnyRaised(road, flat) && HazardWorldRules.HeightsText(deck, null, In(deck, gully, 30f)) == "-",
                  "AV-D6", $"r54: the [raised] line's heights ({heights})");
            // the ground road on the rim (57045) ends at the same node, in the corridor: it keeps the debris (no bridge sample in its body)
            var rim = new float3[HazardWorldRules.EdgeSamples];
            for (int k = 0; k < rim.Length; k++)
                rim[k] = new float3(-20f * (rim.Length - 1 - k), 100f, 100f);   // x -160 .. 0, the last sample on the shared node
            HazardWorldRules.CountSamples(rim, In(rim, gully, 30f), null, Ground(HazardWorldRules.EdgeSamples, 100f), out inside, out under, out bridged, out joints);
            Check(inside == 1 && joints == 0 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  $"r54: the ground road whose end node alone lies in the corridor lost its debris (inside {inside}, joints {joints})");
            // a ramp whose body is still on the ground in the corridor (4.0 m at t = 1/8, under BridgeClearanceM): debris, as r46
            float[] ramp = (float[])valley.Clone();
            ramp[1] = 100f - 4.0f;
            HazardWorldRules.CountSamples(deck, In(deck, gully, 30f), null, ramp, out inside, out under, out bridged, out joints);
            Check(inside == 2 && bridged == 1 && joints == 1 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  $"r54: a ramp with a body sample on the ground in the corridor is spared (inside {inside}, bridged {bridged}, joints {joints})");
            // the joint rule needs both: a bridge sample in the body and an end on the ground
            Check(HazardWorldRules.JoinsOnGround(1, 1) && !HazardWorldRules.JoinsOnGround(0, 1) && !HazardWorldRules.JoinsOnGround(2, 0), "AV-D6",
                  "r54: JoinsOnGround is not 'a body bridge sample and an end on the ground'");
            // r58 (r56 check, the logged numbers; the 57046 case above was inferred): edge 56882:3 (57046 after a reload) "heights over the
            // terrain 2.0 2.1 2.3 2.5 4.9* 8.2* 11.5* 14.5* 19.0* m" and its neighbor 56883:3 "19.0* 23.2* 20.7* 13.7* 8.0* 4.7* 4.4* 3.7* 1.8* m"
            // ("*" = in the corridor, nothing else). Both are vanilla pillar decks (the shared node about 19 m up is over 2 x ElevationLimit 4,
            // NetCompositionHelpers.GetElevationFlags: Elevated; the ground roads beside them read -0.3 .. 0.4 m, so the heightmap holds a
            // ground road's fill and 2 - 5 m is air under a deck). 56882: its four low samples lie outside the corridor and decide nothing; the
            // t 0.50 sample in the corridor is 4.9 m up, not more than 5 m: debris (the owner rule). 56883: three body samples 4.7 / 4.4 / 3.7 m
            // up: debris; its 1.8 m end is a joint. With those samples above 5 m, both are spared.
            float[] h56882 = { 2.0f, 2.1f, 2.3f, 2.5f, 4.9f, 8.2f, 11.5f, 14.5f, 19.0f };
            float[] h56883 = { 19.0f, 23.2f, 20.7f, 13.7f, 8.0f, 4.7f, 4.4f, 3.7f, 1.8f };
            var span = new float3[HazardWorldRules.EdgeSamples];
            for (int k = 0; k < span.Length; k++)
                span[k] = new float3(10f * k, 100f, 0f);   // x 0 .. 80
            float[] Under(float[] h) { var g = new float[h.Length]; for (int k = 0; k < h.Length; k++) g[k] = 100f - h[k]; return g; }
            float2[] from40 = { new float2(45f, 0f), new float2(300f, 0f) };   // half width 6: x 40 .. 80 in the corridor (t 0.50 .. 1)
            float2[] whole = { new float2(-10f, 0f), new float2(100f, 0f) };
            var low = new System.Collections.Generic.List<int>();
            HazardWorldRules.CountSamples(span, In(span, from40, 6f), null, Under(h56882), out inside, out under, out bridged, out joints, low);
            string why = HazardWorldRules.DebrisSamplesText(span, Under(h56882), low);
            Check(inside == 5 && bridged == 4 && joints == 0 && low.Count == 1 && low[0] == 4 && why == "4.9 m at t 0.50" &&
                  HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris &&
                  HazardWorldRules.HeightsText(span, Under(h56882), In(span, from40, 6f)) == "2.0 2.1 2.3 2.5 4.9* 8.2* 11.5* 14.5* 19.0*", "AV-D6",
                  $"r58: edge 56882 as logged (4.9 m at t 0.50 in the corridor) is not debris decided by that one sample (inside {inside}, " +
                  $"bridged {bridged}, joints {joints}, samples '{why}')");
            HazardWorldRules.CountSamples(span, In(span, whole, 6f), null, Under(h56883), out inside, out under, out bridged, out joints, low);
            why = HazardWorldRules.DebrisSamplesText(span, Under(h56883), low);
            Check(inside == 8 && bridged == 5 && joints == 1 && low.Count == 3 && low[0] == 5 && low[2] == 7 && why.StartsWith("4.7 m at t 0.6", StringComparison.Ordinal) &&
                  why.Contains(", 4.4 m at t 0.75, 3.7 m at t 0.8") && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Debris, "AV-D6",
                  $"r58: edge 56883 as logged (every sample in the corridor; 4.7 / 4.4 / 3.7 m in its body) is not debris by those three (inside {inside}, " +
                  $"bridged {bridged}, joints {joints}, samples '{why}')");
            float[] h56882up = (float[])h56882.Clone();
            h56882up[4] = 5.1f;
            float[] h56883up = { 19.0f, 23.2f, 20.7f, 13.7f, 8.0f, 5.1f, 5.1f, 5.1f, 1.8f };
            HazardWorldRules.CountSamples(span, In(span, from40, 6f), null, Under(h56882up), out inside, out under, out bridged, out joints, low);
            bool up82 = HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Bridge && low.Count == 0;
            HazardWorldRules.CountSamples(span, In(span, whole, 6f), null, Under(h56883up), out inside, out under, out bridged, out joints, low);
            Check(up82 && HazardWorldRules.EdgeFate(false, inside, under, bridged) == RoadEdgeFate.Bridge && joints == 1 && low.Count == 0 &&
                  HazardWorldRules.DebrisSamplesText(span, null, low) == "none", "AV-D6",
                  "r58: the two logged decks with their low corridor samples at 5.1 m are not spared (the joint rule and the 5 m rule together)");
            string pathSrc = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Tracks.cs"));
            Check(File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Roads.cs")).Contains("out inside, out underShed, out bridged, out joints, onGround, decks.ClearM);") &&
                  File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Roads.cs")).Contains("Hazard [raised] edge") &&
                  File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Roads.cs")).Contains("DebrisSamplesText(samples, ground, onGround)") &&
                  File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Roads.cs")).Contains("heights over the terrain (* in the snow)"), "AV-D6",
                  "source gate (r54): the road scan reads the joints and prints the [raised] heights");
            Check(System.Text.RegularExpressions.Regex.Matches(pathSrc, @"Log\.Info\(\$""Hazard \[path\]").Count == 1 && pathSrc.Contains("pathEdges++ == 0"), "AV-D6",
                  "source gate (r42): one Hazard [path] line per slide (count + first edge), not one per path edge");
            string roads = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Roads.cs"));
            Check(!roads.Contains("SnowShedPrefabName") && !roads.Contains("ShedQuads") && roads.Contains("GetNetSearchTree") &&
                  roads.Contains("SnowShedSystem.IsShedPrefab"), "AV-D6",
                  "source gate (r24): the road debris test must find sheds through the net search tree and the shed layer bit, not by an object name");
            // r46 source gates: r42's host elevation plumbing is gone; the terrain under the samples decides; roads, tracks and paths all
            // count bridges into one tally with one "Hazard [bridge]" summary per slide
            string tracks = pathSrc;
            string shedRules = File.ReadAllText(Path.Combine(SystemsDir, "SnowShedRules.cs"));
            Check(!roads.Contains("HostElevation") && !tracks.Contains("HostElevation") && !shedRules.Contains("hostLiftM") &&
                  !roads.Contains("Game.Net.Elevation el) ? el.m_Elevation : float2.zero"), "AV-D6",
                  "source gate (r46): r42's host Elevation widening is back (HostElevation / hostLiftM)");
            Check(roads.Contains("TerrainUtils.SampleHeight") && System.Text.RegularExpressions.Regex.Matches(roads, @"GroundUnder\(samples, ground\)").Count == 1 &&
                  System.Text.RegularExpressions.Regex.Matches(tracks, @"GroundUnder\(samples, ground\)").Count == 1, "AV-D6",
                  "source gate (r46): the road scan and the track / path test (FateOf) must sample the terrain under the samples");
            Check(roads.Contains("bridges.Note(edge,") && roads.Contains("SnowShedRules.HostRoad") && tracks.Contains("SnowShedRules.HostTrack") &&
                  tracks.Contains("SnowShedRules.HostPath") && System.Text.RegularExpressions.Regex.Matches(roads, @"bridges\.Log\(").Count == 1 &&
                  System.Text.RegularExpressions.Regex.Matches(roads, @"Hazard \[bridge\] the avalanche on .+ ran under").Count == 1, "AV-D6",
                  "source gate (r46): roads, tracks and paths must note their bridges into the slide's tally, logged once per slide");
        }

        /// <summary>AV-D18: a large slide reaches a bridge deck by its size and the deck's height; a shed on the deck protects it; the avalanche
        /// map's rule for an edge (DeckTally) gives the slide's verdict.</summary>
        private static void SlidesOnBridges()
        {
            float[] reach = { 5f, 5f, 5f, 12f, 22f };
            for (byte s = 1; s <= 5; s++)
                Check(HazardWorldRules.ClearanceM(s, s) == reach[s - 1] && HazardWorldRules.ClearanceM(s, 1) == HazardWorldRules.BridgeClearanceM &&
                      HazardWorldRules.ClearanceM(s, 0) == HazardWorldRules.BridgeClearanceM && HazardWorldRules.ClearanceM(s, 2) == reach[s - 1], "AV-D18",
                      $"a size {s} slide reaches decks up to {HazardWorldRules.ClearanceM(s, s)} m, expected {reach[s - 1]} (5 where only a sluff arrives)");
            float2[] runout = { new float2(0f, 0f), new float2(0f, 200f) };
            int n = HazardWorldRules.EdgeSamples;
            float[] flat = Ground(n, 0f);
            var low = new System.Collections.Generic.List<int>();
            RoadEdgeFate Fate(float deckM, byte size, ShedBand[] sheds)
            {
                var clear = new float[n];
                for (int k = 0; k < n; k++)
                    clear[k] = HazardWorldRules.ClearanceM(size, size);
                HazardWorldRules.CountSamples(Line(n, deckM), In(Line(n, deckM), runout, 30f), sheds, flat, out int inside, out int under, out int bridged, out _, low, clear);
                return HazardWorldRules.EdgeFate(false, inside, under, bridged);
            }
            // the deck's height, and what each size does to it
            float[] deck = { 0f, 4.5f, 5.1f, 10f, 12f, 12.1f, 20f, 22f, 22.1f, 60f };
            for (byte s = 2; s <= 5; s++)
                foreach (float d in deck)
                {
                    RoadEdgeFate want = d <= reach[s - 1] ? RoadEdgeFate.Debris : RoadEdgeFate.Bridge, got = Fate(d, s, null);
                    bool hit = HazardWorldRules.DeckHit(Line(n, d), flat, low);
                    Check(got == want && hit == (want == RoadEdgeFate.Debris && d > HazardWorldRules.BridgeClearanceM), "AV-D18",
                          $"a size {s} slide and a deck {d} m up: {got}, expected {want} (counted as a hit deck: {hit})");
                }
            // a shed on the deck, on the ground under it, and on a deck that the slide does not reach
            ShedBand[] Shed(float y) => new[] { Band(new float3(-20f, y, 100f), new float3(20f, y, 100f), 8f) };
            Check(Fate(10f, 4, Shed(10f)) == RoadEdgeFate.Shed && Fate(10f, 4, Shed(0f)) == RoadEdgeFate.Debris && Fate(20f, 5, Shed(20f)) == RoadEdgeFate.Shed &&
                  Fate(20f, 4, Shed(20f)) == RoadEdgeFate.Bridge, "AV-D18", "a shed on the deck does not protect it, or a shed under the bridge does");
            // the map's tally against CountSamples on made edges: any heights, any part of the edge in the corridor, any size
            var rnd = new System.Random(287);
            int differ = 0, hits = 0, spared = 0;
            for (int i = 0; i < 20000; i++)
            {
                byte size = (byte)rnd.Next(2, 6);
                var line = new float3[n];
                var clear = new float[n];
                var tally = new HazardWorldRules.DeckTally();
                float a = (float)rnd.NextDouble() * 30f, b = (float)rnd.NextDouble() * 30f, x0 = -150f + (float)rnd.NextDouble() * 200f;
                bool any = false;
                for (int k = 0; k < n; k++)
                {
                    float up = rnd.Next(4) == 0 ? 0f : math.lerp(a, b, k / (n - 1f));
                    line[k] = new float3(x0 + 12f * k, up, 100f);
                    bool inside = In(line, runout, 30f)[k];
                    any |= inside;
                    byte at = (byte)rnd.Next(2, size + 1);
                    clear[k] = HazardWorldRules.ClearanceM(size, at);
                    tally.Add(k == 0 || k == n - 1, size, inside ? at : (byte)0, up);
                }
                HazardWorldRules.CountSamples(line, In(line, runout, 30f), null, flat, out int ins, out int und, out int bri, out _, null, clear);
                bool debris = HazardWorldRules.EdgeFate(false, ins, und, bri) == RoadEdgeFate.Debris;
                differ += debris != (tally.Arrives != 0) ? 1 : 0;
                hits += debris ? 1 : 0;
                spared += any && !debris ? 1 : 0;
            }
            Check(differ == 0 && hits > 1000 && spared > 1000, "AV-D18", $"the map and the slide disagree on {differ} of 20,000 raised edges ({hits} hit, {spared} spared)");
            // source: both scans of the slide and the map's job read the one clearance; nothing destroys a net
            string roads = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Roads.cs")), tracks = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Tracks.cs")),
                   map = File.ReadAllText(Path.Combine(SystemsDir, "AvalancheAreaRules.cs"));
            Check(roads.Contains("decks.At(samples, ground);") && tracks.Contains("decks.At(samples, ground);") && roads.Contains("m_Snow.Arrives(") &&
                  map.Contains("new HazardWorldRules.DeckTally()") && !roads.Contains("Destroyed>") && !tracks.Contains("Destroyed>"), "AV-D18",
                  "source gate: the road scan, the track scan or the map's rule no longer uses the slide's clearance");
        }

        /// <summary>The samples within <paramref name="halfM"/> of a line: snow with straight sides.</summary>
        private static bool[] In(float3[] samples, float2[] line, float halfM)
        {
            var hit = new bool[samples.Length];
            for (int k = 0; k < hit.Length; k++)
                hit[k] = HazardSlideRules.PolylineDist2(line, samples[k].xz) <= halfM * halfM;
            return hit;
        }

        /// <summary>A road of n samples east-west at z = 100 from x -200 to 200, at height y.</summary>
        private static float3[] Line(int n, float y)
        {
            var line = new float3[n];
            for (int k = 0; k < n; k++)
                line[k] = new float3(-200f + 400f * k / (n - 1), y, 100f);
            return line;
        }

        /// <summary>The terrain height under n samples: all at y.</summary>
        private static float[] Ground(int n, float y)
        {
            var g = new float[n];
            for (int k = 0; k < n; k++)
                g[k] = y;
            return g;
        }

        /// <summary>A "public const float Name = 1.5f" value read from a source text (several per line allowed); NaN when absent.</summary>
        private static float LookConst(string src, string name)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(src, @"\b" + name + @"\s*=\s*([0-9.]+)f");
            return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : float.NaN;
        }

        /// <summary>A straight shed band from a to b, its spine sampled every SnowShedRules.SpineStepM.</summary>
        private static ShedBand Band(float3 a, float3 b, float half)
        {
            int n = SnowShedRules.SpineSamples(math.distance(a, b));
            var spine = new float3[n];
            for (int i = 0; i < n; i++)
                spine[i] = math.lerp(a, b, i / (float)(n - 1));
            return new ShedBand { Spine = spine, Half = half };
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D7

        private static void CutOff()
        {
            Check(HazardWorldRules.CutOff(true, 0) && HazardWorldRules.CutOff(false, 1) && !HazardWorldRules.CutOff(false, 0), "AV-D7",
                  "the cut-off rule (the sign's road or any base station's road)");
            var a = new SkiDayRules.AreaFacts { ScoreKnown = true, Efficiency = 1.0, RunsCounted = 3, SkiDayLodges = 2 };
            const float nine = 9f / 24f;
            Check(SkiDayRules.AreaStateOf(a, nine, false, 0, 154) == SkiDayRules.AreaState.Open, "AV-D7", "setup: the area is not Open");
            a.CutOff = true;
            Check(SkiDayRules.AreaStateOf(a, nine, false, 0, 154) == SkiDayRules.AreaState.CutOff, "AV-D7", "a cut-off area still starts ski days");
            Check(SkiDayRules.AreaStateOf(a, nine, false, 154, 154) == SkiDayRules.AreaState.CutOff, "AV-D7", "a full cut-off area reads Full");
            a.CutOff = false;
            Check(SkiDayRules.AreaStateOf(a, nine, false, 0, 154) == SkiDayRules.AreaState.Open, "AV-D7", "the cleared road does not open the area again");
            Check((byte)SkiDayRules.AreaState.CutOff == 8 && SkiDayRules.AreaLogKey(SkiDayRules.AreaState.CutOff, SkiDayRules.LogKeyOpen) == SkiDayRules.LogKeyCutOff &&
                  SkiDayRules.LogKeyCutOff == 7, "AV-D7", "the CutOff state value (append only) or its [area] key");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D8

        private static readonly (string Name, float[] Heights)[] s_Climates =
        {
            ("ContinentalMountainVillageClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("PolarTwinMountainClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("TemperateRiverDeltaClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("R2cgHighTopCalibratedClimate", new[] { 1000f, 1400f, 1642f, 2000f }),
            ("ContinentalLakelandClimate", new[] { 0f, 290f, 500f, 1000f }),
            ("CorwenMeasuredClimate", new[] { 0f, 290f, 500f, 1000f }),
        };
        private static readonly float[] s_Bands = { 0.80f, 1.0f };
        private const float CorwenAbove = 821f - 530.7532f;   // Corwen's start zone over its climate base (HazardTests.CorwenAbove)

        /// <summary>The skiers on or above the start zone in the replays: none (a natural release), the busy case the target holds at, the cap.</summary>
        private static readonly int[] s_Skiers = { 0, DesignSkiers, HazardWorldRules.SkierWeightCap };
        private const int DesignSkiers = 2;

        private static void Replay()
        {
            double worst = 0.0, corwen = -1.0, corwen0 = -1.0, corwenCap = -1.0;
            string worstAt = "-";
            int tables = 0;
            foreach ((string name, float[] heights) in s_Climates)
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!Check(File.Exists(path), "AV-D8", "fixture missing: " + path))
                    return;
                HazardTests.ReadClimate(path, out float[] t, out float[] pr);
                tables++;
                var line = new System.Text.StringBuilder();
                foreach (float above in heights)
                {
                    foreach (float band in s_Bands)
                    {
                        line.Append(string.Format(CultureInfo.InvariantCulture, " +{0:0}/T{1:0.0}:", above, band));
                        foreach (int n in s_Skiers)
                        {
                            HazardWorldRules.DayReplay r = HazardWorldRules.ReplayDaytime(t, pr, above, 0f, 0.01f, 0f, band, 100, n);
                            line.Append(string.Format(CultureInfo.InvariantCulture, " {0:0.000}", r.Expected));
                            if (n == DesignSkiers && r.Expected > worst)
                            {
                                worst = r.Expected;
                                worstAt = name + " +" + above + " T " + band.ToString("0.0", CultureInfo.InvariantCulture);
                            }
                            if (n == DesignSkiers)
                                line.Append(string.Format(CultureInfo.InvariantCulture, " ({0} h, max H {1:0.00})", r.RiskHours, r.MaxH));
                        }
                        line.Append(';');
                    }
                }
                Console.WriteLine("INFO  hazard/AV-D8 " + name + " daytime slides expected a year (uncovered, frequency 100; skiers on the start " +
                                  "zone 0 / " + DesignSkiers + " / " + HazardWorldRules.SkierWeightCap + "):" + line);
                if (name == "CorwenMeasuredClimate")
                {
                    corwen0 = HazardWorldRules.ReplayDaytime(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, 0).Expected;
                    corwen = HazardWorldRules.ReplayDaytime(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, DesignSkiers).Expected;
                    corwenCap = HazardWorldRules.ReplayDaytime(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, HazardWorldRules.SkierWeightCap).Expected;
                    double f200 = HazardWorldRules.ReplayDaytime(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 200, DesignSkiers).Expected;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "INFO  hazard/AV-D8 Corwen measured year, start zone +{0:0} m, T 1.0, frequency 100 %: {1:0.000} / {2:0.000} / {3:0.000} daytime " +
                        "slides a year with 0 / {4} / {5} skiers on the start zone (one every {6:0.0} / {7:0.0} / {8:0.0} years); {9:0.000} at 200 % with {4}",
                        CorwenAbove, corwen0, corwen, corwenCap, DesignSkiers, HazardWorldRules.SkierWeightCap, Every(corwen0), Every(corwen),
                        Every(corwenCap), f200));
                }
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  hazard/AV-D8 worst {0:0.000} a year at {1} with {2} skiers; DayHourShare {3}",
                worst, worstAt, DesignSkiers, HazardWorldRules.DayHourShare));
            Check(tables == s_Climates.Length && worst <= DayTargetMax, "AV-D8",
                  $"the worst fixture expects {worst:F3} daytime slides a year at {worstAt} with {DesignSkiers} skiers (target: at most {DayTargetMax})");
            Check(corwen > 0.0, "AV-D8", "Corwen's steep uncovered trail can never slide by day (the feature never happens there)");
            Check(corwen0 < corwen && corwen < corwenCap + 1e-12, "AV-D8", "the skier trigger does not raise the season count");
        }

        private static double Every(double perYear) => perYear > 0 ? 1.0 / perYear : double.PositiveInfinity;

        // ------------------------------------------------------------------------------------------------------------------------ AV-D13..D15

        private static void Taper()
        {
            const byte nat = HazardRules.TrailKindNatural;
            Check(AvalancheRules.Terrain(0.75f, nat) == 1f && AvalancheRules.Terrain(1.0f, nat) == 1f && AvalancheRules.Terrain(1.19f, nat) == 1f,
                  "AV-D13", "37..50 deg is not full terrain");
            float mid = 0.5f * (AvalancheRules.TaperFromGrade + AvalancheRules.TaperToGrade);
            Check(Near(AvalancheRules.Terrain(mid, nat), 0.65, 1e-4), "AV-D13", $"the taper midpoint (55 deg) != 0.65: {AvalancheRules.Terrain(mid, nat)}");
            Check(Near(AvalancheRules.Terrain(AvalancheRules.TaperToGrade, nat), 0.3, 1e-5) && Near(AvalancheRules.Terrain(5f, nat), 0.3, 1e-5),
                  "AV-D13", "60 deg and steeper is not the floor 0.3");
            Check(Near(AvalancheRules.Terrain(5f, HazardRules.TrailKindGroomed), 0.12, 1e-5), "AV-D13", "the kind factor is lost on the taper");
            Check(AvalancheRules.Taper(float.NaN) == 1f && AvalancheRules.Terrain(float.NaN, nat) == 0f, "AV-D13", "NaN");
            Check(Near(Math.Atan(AvalancheRules.TaperFromGrade) * 180.0 / Math.PI, 50.0, 0.01) &&
                  Near(Math.Atan(AvalancheRules.TaperToGrade) * 180.0 / Math.PI, 60.0, 0.01), "AV-D13", "the taper grades are not 50 and 60 deg");
            float prev = 2f;
            bool falls = true;
            for (float g = AvalancheRules.TaperFromGrade; g <= 2f; g += 0.01f)
            {
                float v = AvalancheRules.Terrain(g, nat);
                falls &= v <= prev + 1e-6f;
                prev = v;
            }
            Check(falls, "AV-D13", "the taper is not monotone");
        }

        private static void Trigger()
        {
            Check(HazardWorldRules.SkierWeight(0) == 1.0 && HazardWorldRules.SkierWeight(1) == 1.5 && HazardWorldRules.SkierWeight(4) == 3.0 &&
                  HazardWorldRules.SkierWeight(9) == 3.0 && HazardWorldRules.SkierWeight(-2) == 1.0, "AV-D14", "the skier weight is not 1 + 0.5 n, n 0..4");
            Check(Near(HazardWorldRules.DayChance(0.46, 2), 2.0 * HazardWorldRules.DayChance(0.46), 1e-12) &&
                  HazardWorldRules.DayChance(0.39, 4) == 0.0 && HazardWorldRules.DayChance(1.0, 4) <= 1.0, "AV-D14", "the weighted chance");
            Check(HazardWorldRules.OnOrAboveStartZone(800f, 800f) && HazardWorldRules.OnOrAboveStartZone(798.5f, 800f) &&
                  !HazardWorldRules.OnOrAboveStartZone(797f, 800f) && HazardWorldRules.OnOrAboveStartZone(900f, 800f), "AV-D14",
                  "on or above the start zone (its lower end less 2 m)");
            string day = Code(Src("SkiHazardSystem.Daytime.cs")) ?? "";
            Check(day.Contains("HazardWorldRules.DayChance(m.H, above)") && day.Contains("m_Carriers.SkiersAbove(trail, m.ZoneBottomY)"), "AV-D14",
                  "the daytime roll does not weigh the skiers on the start zone");
        }

        private static void Forest()
        {
            Check(HazardWorldRules.AnchorFactor(0f) == 1f && HazardWorldRules.AnchorFactor(28f) == 1f && Near(HazardWorldRules.AnchorFactor(64f), 0.7, 1e-5) &&
                  Near(HazardWorldRules.AnchorFactor(100f), 0.4, 1e-6) && Near(HazardWorldRules.AnchorFactor(300f), 0.4, 1e-6) &&
                  HazardWorldRules.AnchorFactor(float.NaN) == 1f, "AV-D15", "the anchor factor (28 per ha none, 100 per ha the full 0.6)");
            // a start zone 60 m long on a 30 m wide trail: zone half width 15 + 10 = 25 m
            float area = HazardWorldRules.StartZoneAreaM2(60f, 25f);
            Check(Near(area, 2 * 25 * 60 + Math.PI * 625, 0.5), "AV-D15", $"the stadium area {area}");
            float forest = HazardWorldRules.AnchorFactor(HazardWorldRules.TreesPerHa((int)Math.Round(area * 0.0100), area));
            float glade = HazardWorldRules.AnchorFactor(HazardWorldRules.TreesPerHa((int)Math.Round(area * 0.0070), area));
            // cut through forest: trees only in the two 10 m edge bands and the cap rings (radius 15..25 m)
            double edges = 2 * 10 * 60 + Math.PI * (625 - 225);
            float cut = HazardWorldRules.AnchorFactor(HazardWorldRules.TreesPerHa((int)Math.Round(edges * 0.0100), area));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  hazard/AV-D15 start zone 60 x 30 m: untouched forest (100 per ha) x {0:0.00}, glade at 70 per ha x {1:0.00}, cut through forest " +
                "x {2:0.00}, open x 1.00", forest, glade, cut));
            Check(Near(forest, 0.4, 0.01) && glade > forest && cut > glade && cut > 0.75f, "AV-D15",
                  "a trail cut through forest keeps its anchor, or the glade / forest order is wrong");
            Check(HazardWorldRules.InStartZone(new float2(0, 0), new float2(0, 60), 25f, new float2(24f, 30f)) &&
                  !HazardWorldRules.InStartZone(new float2(0, 0), new float2(0, 60), 25f, new float2(26f, 30f)) &&
                  HazardWorldRules.InStartZone(new float2(0, 0), new float2(0, 60), 25f, new float2(0f, 84f)) &&
                  HazardWorldRules.InStartZone(new float2(0, 0), new float2(0, 0), 25f, new float2(10f, 10f)), "AV-D15", "the start zone test");
            string path = Path.Combine(ClimateDir, "CorwenMeasuredClimate.csv");
            if (!Check(File.Exists(path), "AV-D15", "fixture missing: " + path))
                return;
            HazardTests.ReadClimate(path, out float[] t, out float[] pr);
            AvalancheRules.ReplayResult bare = AvalancheRules.ReplaySeason(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false);
            AvalancheRules.ReplayResult anchored = AvalancheRules.ReplaySeason(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f * forest, 100, false);
            AvalancheRules.ReplayResult cutR = AvalancheRules.ReplaySeason(t, pr, CorwenAbove, 0f, 0.01f, 0f, 1.0f * cut, 100, false);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  hazard/AV-D15 Corwen measured year, uncovered T 1.0: {0} closed day(s) bare, {1} cut through forest, {2} in untouched forest; " +
                "max H {3:0.00} / {4:0.00} / {5:0.00}", bare.ClosedDays, cutR.ClosedDays, anchored.ClosedDays, bare.MaxH, cutR.MaxH, anchored.MaxH));
            Check(anchored.ClosedDays <= cutR.ClosedDays && cutR.ClosedDays <= bare.ClosedDays && bare.ClosedDays <= 1, "AV-D15",
                  "the anchor raises the closed days, or the bare steep trail closes more than about 1 day a season");
            string forestSrc = Code(Src("SkiHazardSystem.Forest.cs")) ?? "";
            string hz = Code(Src("SkiHazardSystem.cs")) ?? "";
            Check(forestSrc.Contains("HazardWorldRules.AnchorFactor(") && hz.Contains("AvalancheRules.DangerOf(m.Terrain * m.Anchor,"), "AV-D15",
                  "the pass does not read the forest anchor");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D9, D10, D12

        private static string Src(string file)
        {
            string path = Path.Combine(SystemsDir, file);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        private static string Code(string text) => text == null ? null : Regex.Replace(text, @"//.*$", "", RegexOptions.Multiline);

        private static void CustodyOrder()
        {
            string hurt = Code(Src("SkiRiderSystem.Hurt.cs"));
            if (!Check(hurt != null, "AV-D9", "missing SkiRiderSystem.Hurt.cs (run from the repo root)"))
                return;
            int m = hurt.IndexOf("internal bool ReleaseHurt(", StringComparison.Ordinal);
            int rel = hurt.IndexOf("ReleaseRider(", m + 1, StringComparison.Ordinal);
            int note = hurt.IndexOf("NoteReleased(", m + 1, StringComparison.Ordinal);
            Check(m >= 0 && rel > m && note > rel, "AV-D9", "ReleaseHurt does not call ReleaseRider before SkiHurtSystem.NoteReleased (release first)");
            foreach (string path in Directory.GetFiles("mod/SkiResortMod", "*.cs", SearchOption.AllDirectories))
            {
                string rp = path.Replace('\\', '/');
                if (rp.Contains("/obj/") || rp.Contains("/bin/"))
                    continue;
                string name = Path.GetFileName(path);
                string code = Code(File.ReadAllText(path));
                bool makes = Regex.IsMatch(code, @"new\s+(Game\.Events\.)?AddHealthProblem\b|AddHealthProblem\s*>");
                if (makes)
                    Check(name == "SkiHurtSystem.cs", "AV-D9", "AddHealthProblem made outside SkiHurtSystem.cs: " + rp);
                if (Regex.IsMatch(name, @"^(Hazard\w*|SkiHazard\w*|SkiTrailHazard|AvalancheRules|PatrolCoverageRules)(\.\w+)?\.cs$"))
                    Check(!Regex.IsMatch(code, @"\bReleaseHurt\s*\(|\bNoteReleased\s*\("), "AV-D9", "a hazard file releases or injures a rider: " + rp);
                if (Regex.IsMatch(code, @"\bNoteReleased\s*\("))
                    Check(name == "SkiRiderSystem.Hurt.cs" || name == "SkiHurtSystem.cs", "AV-D9", "NoteReleased called outside the custody core: " + rp);
            }
        }

        private static void DaySource()
        {
            string day = Code(Src("SkiHazardSystem.Daytime.cs"));
            if (!Check(day != null, "AV-D10", "missing SkiHazardSystem.Daytime.cs"))
                return;
            int m = day.IndexOf("private bool DaySlide(", StringComparison.Ordinal);
            int occ = day.IndexOf("Occupancy(", m + 1, StringComparison.Ordinal);
            int slide = day.IndexOf("Slide(trail", m + 1, StringComparison.Ordinal);
            int q = day.IndexOf("QueueSlideCatch(", m + 1, StringComparison.Ordinal);
            Check(m >= 0 && occ > m && slide > occ && q > slide, "AV-D10", "the daytime slide is not Occupancy -> Slide -> QueueSlideCatch (custody first)");
            string slideSrc = Code(Src("SkiHazardSystem.Slide.cs"));
            Check(slideSrc != null && slideSrc.Contains("m_DayOccupancy ? 0 : m_Carriers.CarriersOn(trail)"), "AV-D10",
                  "the occupancy does not drop only the trail's skiers for a daytime slide");
        }

        private static void SlowOnly()
        {
            foreach (string path in Directory.GetFiles(SystemsDir, "*.cs"))
            {
                string name = Path.GetFileName(path);
                if (!Regex.IsMatch(name, @"^(Hazard\w*|SkiHazard\w*)(\.\w+)?\.cs$"))
                    continue;
                string code = Code(File.ReadAllText(path));
                Check(!Regex.IsMatch(code, @"m_BlockageStart|m_BlockageEnd|LaneObject\b|RemoveLaneObject|AddLaneObject"), "AV-D12",
                      "a hazard file writes a lane blockage or a LaneObject buffer (debris slows, never closes): " + name);
            }
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D11

        private static void Option()
        {
            string settings = File.Exists("mod/SkiResortMod/Settings/SkiResortSettings.cs") ? File.ReadAllText("mod/SkiResortMod/Settings/SkiResortSettings.cs") : "";
            Check(Regex.IsMatch(settings, @"const bool DefaultAvalancheInjuries\s*=\s*true;") &&
                  settings.Contains("AvalancheInjuries = DefaultAvalancheInjuries;"), "AV-D11", "\"Avalanches can injure people\" is not default on");
            bool any = false;
            for (int hour = 0; hour < 24; hour++)
                for (double h = 0.0; h <= 1.0; h += 0.05)
                    any |= HazardWorldRules.DayGate(true, true, false, true, false, hour, true, false, h) == DaySlideGate.Roll;
            Check(!any, "AV-D11", "the injury option off still rolls a daytime slide");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-D16, D17

        private static void Tracks()
        {
            Check(HazardWorldRules.TrackDebrisFactor == 0.5f, "AV-D16", "the track debris factor is not one half");
            Check(HazardWorldRules.TrackSpeedAfterSlide(44.4f, 44.4f) == 22.2f, "AV-D16", "a full-speed lane does not go to half");
            Check(HazardWorldRules.TrackSpeedAfterSlide(10f, 44.4f) == 10f, "AV-D16", "a slower lane is raised by the slide");
            Check(HazardWorldRules.TrackSpeedAfterSlide(float.NaN, 40f) == 20f, "AV-D16", "a NaN lane does not get the half speed");
            Check(HazardWorldRules.TrackSpeedAfterSlide(30f, 0f) == 30f && HazardWorldRules.TrackSpeedAfterSlide(30f, float.NaN) == 30f &&
                  HazardWorldRules.TrackSpeedAfterSlide(30f, -5f) == 30f, "AV-D16", "a lane with no composition speed is changed");
            foreach (float full in new[] { 8.3f, 22.2f, 44.4f, 69.4f, 1000f })
            {
                float half = HazardWorldRules.TrackSpeedAfterSlide(full, full);
                Check(HazardWorldRules.TrackSweep(half, full) == full, "AV-D16", $"the sweep does not put half of {full} back to full");
                Check(HazardWorldRules.TrackSweep(full, full) == full, "AV-D16", $"the sweep changes a full lane ({full})");
                Check(HazardWorldRules.TrackSweep(full * 0.4f, full) == full * 0.4f && HazardWorldRules.TrackSweep(full * 0.51f, full) == full * 0.51f,
                      "AV-D16", $"the sweep changes a lane that is not at exactly half ({full})");
                Check(HazardWorldRules.TrackRestore(half, full, full) == full, "AV-D16", $"the fallback does not restore a half lane ({full})");
                Check(HazardWorldRules.TrackRestore(full * 0.8f, full, full) == full * 0.8f, "AV-D16",
                      $"the fallback overwrites a lane vanilla rebuilt meanwhile ({full})");
                Check(HazardWorldRules.TrackRestore(half, float.NaN, full) == half && HazardWorldRules.TrackRestore(half, 0f, full) == half,
                      "AV-D16", "the fallback restores a NaN or zero speed before");
            }
            Check(HazardWorldRules.TrackSweep(float.NaN, 40f) != 40f && HazardWorldRules.TrackSweep(20f, 0f) == 20f, "AV-D16",
                  "the sweep acts on a NaN lane or a missing composition speed");
        }

        private static void TrackSource()
        {
            string path = Path.Combine(SystemsDir, "SkiHazardSystem.Tracks.cs");
            string code = File.Exists(path) ? Code(File.ReadAllText(path)) : "";
            Check(code.Length > 0, "AV-D17", "SkiHazardSystem.Tracks.cs is missing");
            Check(!Regex.IsMatch(code, @"Updated|PathfindUpdated|BatchesUpdated|AddComponent"), "AV-D17",
                  "the track file adds Updated / PathfindUpdated / a component (it must slow trains, never rebuild or reroute)");
            Check(!Regex.IsMatch(code, @"ISerializable|SaveLayouts|IWriter"), "AV-D17", "the track file saves something");
            foreach (Match mm in Regex.Matches(code, @"(w+).(m_w+)s*=(?!=)"))
                Check(mm.Groups[1].Value == "tl" && mm.Groups[2].Value == "m_SpeedLimit", "AV-D17",
                      "the track file writes a field other than TrackLane.m_SpeedLimit: " + mm.Value);
            string sys = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.cs"));
            int upd = sys.IndexOf("protected override void OnUpdate()", StringComparison.Ordinal);
            int sweep = upd < 0 ? -1 : sys.IndexOf("SweepTracks();", upd, StringComparison.Ordinal);
            int on = upd < 0 ? -1 : sys.IndexOf("bool on = On;", upd, StringComparison.Ordinal);
            Check(sweep > upd && on > sweep, "AV-D17", "the load sweep does not run before the switch test in OnUpdate");
        }
    }
}
