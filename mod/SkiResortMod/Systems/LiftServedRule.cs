// The lift-served rule and the power predicate. Consumers: SkiResortAttractivenessSystem, SkiResortStatsSystem, SkiLiftChargeSystem and
// SkiLiftTicketSystem, via LiftCensusSystem.CopyServeLifts / ReadLiftPower. tests/LiftBatch and tests/ResortBatch link it.
// A run is served by lift L when all of these hold:
//   * L's row is Complete.
//   * IsPowered(L.Power) holds.
//   * The run's top T (a trail's higher spine end, a bowl's or an old area's highest outline point) has T.y <= TopY + TopMarginM.
//   * The xz distance from T to the nearest chord of L is <= ServeRadiusM.
// Both bounds are inclusive. The nearest lift serves. A tie goes to the lower EntityRef.
// A run that a skier enters DOWNHILL from a served run is served too. AssignLinked needs linked outlines, a reachable junction, and a real
// part of the run below it. Cat tracks carry service level or downhill. TerminalsOnly lifts (tram) measure to TopXZ instead.
// IsPowered is the only "powered" predicate in the mod. PowerGatesService = false turns power into status only. A lift is powered from its
// base station only. Pure file: System, System.Collections.Generic, Unity.Mathematics, EntityRef and SkiCatalog consts.
// Engine notes: EngineNotes/LiftServedRule.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A lift's power from its base station's ElectricityConsumer (the 4-argument PowerOf).</summary>
    public enum LiftPower : byte
    {
        Unknown = 0,   // no base station in the build, not complete, or no ElectricityConsumer: treated as powered
        Powered = 1,   // no electricity warning, or at least half of the wanted power arrives (3/4 when coming back)
        NoPower = 2,   // the game's NoElectricity or Bottleneck warning and under half of the wanted power
        Pending = 3,   // no electricity dispatch has judged the consumer yet and the lift has no powered read this load: held, not
                       // powered (IsPowered false), shown as no outage (Power != NoPower). The caller fails it open after PendingMaxFrames
    }

    /// <summary>What a run is to the lift of another ski area (LiftServedRule.ServesElsewhere), least to most. None: it does not count, or its area
    /// is closed for skiing. Unknown: its area is held for its ratings after a load. OpenLit: open, with a night session.</summary>
    public enum ElsewhereRuns : byte
    {
        None = 0,
        Unknown = 1,
        Open = 2,
        OpenLit = 3,
    }

    public static class LiftServedRule
    {
        // The lift type's numbers have one source: SkiCatalog.FixedGrip. tests/ResortBatch CatalogGuardTests CG-1 pins alias == row ==
        // const
        public const float ServeRadiusM = SkiCatalog.FixedGrip.ServeRadiusM;
        public const float TopMarginM = SkiCatalog.FixedGrip.TopMarginM;

        /// <summary>One-value reversal to "power is status only". With false, a NoPower lift still serves. The field is static readonly,
        /// not const, so the compiler folds nothing and warns about nothing.</summary>
        public static readonly bool PowerGatesService = true;

        /// <summary>= Game.Buildings.ElectricityConsumerFlags (ElectricityConsumerFlags.cs:5-12).</summary>
        public const byte FlagConnected = 1, FlagNoElectricityWarning = 2, FlagBottleneckWarning = 4;

        public struct Chord
        {
            public float2 A, B;   // xz
        }

        public struct Lift
        {
            public EntityRef Id;          // census Row.Id (the live base, else the live top, else an edge)
            public EntityRef Base, Top;   // census Row.Base / Row.Top
            public bool Complete;         // census State == Complete
            public LiftPower Power;       // Unknown unless Complete
            public float TopY;            // top station stub-tip y. NaN when the top station is not in the last build
            public int FirstChord;        // slice of the chord list
            public int ChordCount;
            // The row's lift type's rule
            public byte Rule;             // (byte)ServeRuleKind: 0 AlongLine (default), 1 TerminalsOnly
            public float RadiusM;         // ≤ 0 (struct default) = SkiCatalog.FixedGrip.ServeRadiusM
            public float TopMarginM;      // ≤ 0 (struct default) = SkiCatalog.FixedGrip.TopMarginM
            public float2 TopXZ;          // the top station's HV stub tip xz. NaN when the top is not in the last build
            public bool ParkLift;         // the row's type adds to a terrain park it serves (LiftTypeDef.ParkLift)
            // Closed by the player through a whole lift day (SkiLiftChargeSystem.MarkClosedForDay): it serves nothing until it was open for a game hour.
            // Power does not change that, so the as-if-open pass (AllPowered) leaves it out too. Default false.
            public bool ClosedForDay;

            public bool Serves =>
                Built && IsPowered(Power) && !ClosedForDay;

            /// <summary>Serves without the power factor and the player's Close: complete, with chords and a known top (the hub's
            /// runs-in-reach count).</summary>
            public bool Built =>
                Complete && ChordCount > 0 && !float.IsNaN(TopY);

            /// <summary>The radius the rule uses: RadiusM when &gt; 0, else the fixed-grip ServeRadiusM.</summary>
            public float EffectiveRadiusM => RadiusM > 0f ? RadiusM : ServeRadiusM;

            /// <summary>The top margin the rule uses: TopMarginM when &gt; 0, else the fixed-grip TopMarginM.</summary>
            public float EffectiveTopMarginM => TopMarginM > 0f ? TopMarginM : LiftServedRule.TopMarginM;
        }

        /// <summary>The game's electricity warning on the consumer gives NoPower. Without the warning the result is Powered.</summary>
        public static LiftPower PowerOf(byte consumerFlags)
        {
            return (consumerFlags & (FlagNoElectricityWarning | FlagBottleneckWarning)) != 0
                ? LiftPower.NoPower
                : LiftPower.Powered;
        }

        /// <summary>When 2 × fulfilled &lt; wanted, under half of the wanted power arrives and the lift is NoPower. A NoPower lift is back
        /// at 4 × fulfilled ≥ 3 × wanted (hysteresis).</summary>
        public const int HalfPowerDivisor = 2, BackPowerNumerator = 3, BackPowerDenominator = 4;

        /// <summary>The result is NoPower only when the game shows its electricity warning and under half of the wanted power arrives (2 ×
        /// fulfilled &lt; wanted). A NoPower lift comes back when the warning clears or at least three quarters arrive (4 × fulfilled ≥ 3 ×
        /// wanted). The math is exact in long. When wanted ≤ 0 the result is Powered. Before electricity unlocks the game sets no warning
        /// (DispatchElectricitySystem.cs:61, :106-109) and fulfilled may be 0, so the warning test comes first. Fields:
        /// ElectricityConsumer.m_WantedConsumption / m_FulfilledConsumption (ElectricityConsumer.cs:8-10). fulfilled = min(flow share ×
        /// wanted, wanted) (DispatchElectricitySystem.cs:105). The caller passes the station's last value (Unknown on the first read). The
        /// 1-argument overload stays for tests/LiftBatch.</summary>
        public static LiftPower PowerOf(byte consumerFlags, int wantedConsumption, int fulfilledConsumption, LiftPower last)
        {
            if ((consumerFlags & (FlagNoElectricityWarning | FlagBottleneckWarning)) == 0)
                return LiftPower.Powered;
            if (wantedConsumption <= 0)
                return LiftPower.Powered;
            if (last == LiftPower.NoPower)
                return (long)fulfilledConsumption * BackPowerDenominator >= (long)wantedConsumption * BackPowerNumerator
                    ? LiftPower.Powered : LiftPower.NoPower;
            return (long)fulfilledConsumption * HalfPowerDivisor >= wantedConsumption ? LiftPower.Powered : LiftPower.NoPower;
        }

        /// <summary>The power read for a station with its consumer's cooldown counter (ElectricityConsumer.m_CooldownCounter). Fixes the
        /// fail-open start. The game raises its no-power warning only on the SECOND short dispatch
        /// (DispatchElectricitySystem.kAlertCooldown = 2, :208, and HandleCooldown :128-143). A dispatch runs every 128 sim frames (offset
        /// 126, :222-230). AdjustElectricityConsumptionSystem sets the wanted power at offset 0 (:385-392). So a fresh unpowered station
        /// showed no warning for up to ~380 frames and the warning-first rule read it Powered. Its chairs ran, then stopped.
        /// The order of the checks:
        ///   * (1) A warning: use the 4-argument rule (half / three quarters).
        ///   * (2) Connected and fulfilled &gt;= wanted &gt; 0: Powered. A dispatch with wanted 0 sets Connected too (:115-122), and the
        ///     wanted power arrives at the next offset 0. Connected alone is stale (LiftBatch PG-5 caught it).
        ///   * (3) A lift read Powered or NoPower before this load: Powered. The game's cooldown absorbs one short dispatch, as before.
        ///   * (4) No powered history (last Unknown / Pending): if the station was dispatched short (cooldown &gt; 0, wanted &gt; 0), use
        ///     the half rule without waiting for the warning. Otherwise the result is Pending (not dispatched yet, wanted still 0, or
        ///     electricity locked). When electricity is locked, HandleCooldown never runs (:102-105), and the caller's ExpirePending fails
        ///     it open.</summary>
        public static LiftPower PowerOf(byte consumerFlags, int wantedConsumption, int fulfilledConsumption, short cooldownCounter,
                                        LiftPower last)
        {
            if ((consumerFlags & (FlagNoElectricityWarning | FlagBottleneckWarning)) != 0)
                return PowerOf(consumerFlags, wantedConsumption, fulfilledConsumption, last);
            if ((consumerFlags & FlagConnected) != 0 && wantedConsumption > 0 && fulfilledConsumption >= wantedConsumption)
                return LiftPower.Powered;
            if (last == LiftPower.Powered || last == LiftPower.NoPower)
                return LiftPower.Powered;
            if (cooldownCounter > 0 && wantedConsumption > 0)
                return (long)fulfilledConsumption * HalfPowerDivisor >= wantedConsumption ? LiftPower.Powered : LiftPower.NoPower;
            return LiftPower.Pending;
        }

        /// <summary>Sim frames a station may read Pending before it fails open to Powered: 3 dispatch periods (384 frames, 6.4 s at 1x). A
        /// station built just after a dispatch gets its wanted power at the next offset 0. It gets its first judged dispatch at offset 126
        /// (at most 254 frames later). So a powered lift starts within one or two dispatches (about 2-4 s at 1x). Only a city whose
        /// electricity is locked (no dispatch ever judges the consumer) waits the full window.</summary>
        public const uint PendingMaxFrames = 3u * 128u;

        /// <summary>The pending window of one read. When raw is Pending, the window starts on its first read (pendingSince = now). After
        /// PendingMaxFrames the read is Powered (timedOut = true, pendingSince cleared: fail open). Any other raw value clears the window
        /// and is returned unchanged. The subtraction is unchecked uint (the frame counter may wrap). The caller keeps pendingSince per
        /// station (NoBackSince = none).</summary>
        public static LiftPower ExpirePending(LiftPower raw, ref uint pendingSince, uint nowFrame, out bool timedOut)
        {
            timedOut = false;
            if (raw != LiftPower.Pending)
            {
                pendingSince = NoBackSince;
                return raw;
            }
            if (pendingSince == NoBackSince)
                pendingSince = nowFrame;
            if (unchecked(nowFrame - pendingSince) >= PendingMaxFrames)
            {
                pendingSince = NoBackSince;
                timedOut = true;
                return LiftPower.Powered;
            }
            return LiftPower.Pending;
        }

        /// <summary>The "powered" predicate for service, lift value, lift billing and the lift charge's operating count. Unknown counts as
        /// powered. Pending (the first dispatch has not judged the station yet) does not, so its chairs wait instead of running unpowered
        /// for a few seconds. With PowerGatesService false, power is status only everywhere (one switch).</summary>
        public static bool IsPowered(LiftPower power)
        {
            return !PowerGatesService || (power != LiftPower.NoPower && power != LiftPower.Pending);
        }

        /// <summary>Sim frames of raw Powered reads before a NoPower lift counts as powered again. The value is 4 dispatch periods
        /// (DispatchElectricitySystem.cs:222-230: every 128 frames, offset 126). That is 8.5 s at 1× (60 sim frames a second,
        /// SimulationSystem.cs:238) and about 2.8 game minutes (262,144 frames a day, TimeSystem.cs:18). It absorbs the brownout pattern
        /// (the warning is on for 128 of every 384 frames, DispatchElectricitySystem.cs:126-142).</summary>
        public const uint PowerBackHoldFrames = 512u;

        /// <summary>No Powered streak in progress (GuardPower's backSince). A streak that starts on frame 2³² − 1 itself (about 2.3 years
        /// of play at 60 frames a second) restarts at the next read. This causes one read of delay.</summary>
        public const uint NoBackSince = uint.MaxValue;

        /// <summary>A streak whose station was not read for more than this many sim frames is stale (2 × PowerBackHoldFrames = 1,024).
        /// Every Complete row is read at least every 256 frames (the attraction's and the charge's power polls). So a gap this long means
        /// the row was not Complete, or not read, meanwhile.</summary>
        public const uint PowerStreakStaleFrames = 2u * PowerBackHoldFrames;

        /// <summary>The effective power after one read. raw = PowerOf(4 arguments) of this read, computed with the station's last effective
        /// value. lastEffective = that value. NoPower → Powered waits until raw has read Powered for PowerBackHoldFrames (backSince = the
        /// first frame of the current Powered streak). The elapsed time uses unchecked uint subtraction, so the frame counter may wrap.
        /// Every other transition is immediate. raw NoPower ends a streak (recut = true when one was running). raw Unknown passes through
        /// and clears the streak. For a station whose lastEffective is Powered or Unknown, the result is raw unchanged. Allocation-free and
        /// Burst-safe, with no state of its own (the caller keeps backSince per station).</summary>
        public static LiftPower GuardPower(LiftPower raw, LiftPower lastEffective, ref uint backSince, uint nowFrame, out bool recut)
        {
            recut = false;
            if (raw == LiftPower.NoPower)
            {
                recut = backSince != NoBackSince;
                backSince = NoBackSince;
                return LiftPower.NoPower;
            }
            if (raw != LiftPower.Powered || lastEffective != LiftPower.NoPower)
            {
                backSince = NoBackSince;
                return raw;
            }
            if (backSince == NoBackSince)
                backSince = nowFrame;
            if (unchecked(nowFrame - backSince) >= PowerBackHoldFrames)
            {
                backSince = NoBackSince;
                return LiftPower.Powered;
            }
            return LiftPower.NoPower;
        }

        /// <summary>backSince, or NoBackSince when the station was last read more than PowerStreakStaleFrames before
        /// <paramref name="nowFrame"/> (unchecked uint subtraction). Call it before GuardPower with the station's previous read frame. A
        /// caller that does not track read frames skips it. This fails open: a streak that started before a section redraw may then count
        /// across the gap.</summary>
        public static uint ExpireStreak(uint backSince, uint lastReadFrame, uint nowFrame)
        {
            return backSince != NoBackSince && unchecked(nowFrame - lastReadFrame) > PowerStreakStaleFrames ? NoBackSince : backSince;
        }

        /// <summary>The run predicate: a lift carries guests (counts, moves, has capacity) when it is complete, powered (IsPowered: Unknown
        /// counts, PowerGatesService false ignores power) and not closed. It equals SkiMoneyRules.LiftOperating(complete, IsPowered(power))
        /// &amp;&amp; !closed (ResortBatch HK-3) and Lift.Serves' power factor (LiftBatch PG-1).</summary>
        public static bool Carries(bool complete, LiftPower power, bool closed)
        {
            return complete && IsPowered(power) && !closed;
        }

        /// <summary>Carries for a caller that holds the status's bool (the hub: shownPowered = Power != NoPower, the attraction's
        /// LiftScoreView.Powered or the hub's own CopyServeLifts read).</summary>
        public static bool Carries(bool complete, bool shownPowered, bool closed)
        {
            return complete && (!PowerGatesService || shownPowered) && !closed;
        }

        /// <summary><paramref name="lifts"/> with every finished lift powered, into <paramref name="into"/> (cleared first). True when one of them
        /// was not: only then can a rule answer differ. The as-if-open score reads it, so a power cut moves no price.</summary>
        public static bool AllPowered(List<Lift> lifts, List<Lift> into)
        {
            into.Clear();
            bool any = false;
            for (int l = 0; l < lifts.Count; l++)
            {
                Lift lift = lifts[l];
                if (lift.Complete && !IsPowered(lift.Power))
                {
                    lift.Power = LiftPower.Powered;
                    any = true;
                }
                into.Add(lift);
            }
            return any;
        }

        /// <summary><paramref name="lifts"/> with every finished lift powered and none closed by the player, into <paramref name="into"/> (cleared first):
        /// what the area has built. True when one of them was closed for a day: without one AllPowered gives the same answers.</summary>
        public static bool AsBuilt(List<Lift> lifts, List<Lift> into)
        {
            AllPowered(lifts, into);
            bool any = false;
            for (int l = 0; l < into.Count; l++)
            {
                Lift lift = into[l];
                if (!lift.ClosedForDay)
                    continue;
                lift.ClosedForDay = false;
                into[l] = lift;
                any = true;
            }
            return any;
        }

        /// <summary>Squared xz distance from p to segment ab (a degenerate segment is the point a).</summary>
        public static float DistanceSqXZ(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.dot(ab, ab);
            float t = len2 > 0f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.lengthsq(p - (a + t * ab));
        }

        /// <summary>Does <paramref name="lift"/> serve a run whose top is <paramref name="runTop"/>?
        /// <paramref name="distanceM"/> is the xz distance to its nearest chord (+inf when false).</summary>
        public static bool Reaches(float3 runTop, in Lift lift, List<Chord> chords, out float distanceM)
        {
            return Reaches(runTop, in lift, chords, false, out distanceM);
        }

        /// <summary>Reaches with the power factor optional. ignorePower = true asks only "is this run within the lift's reach" (Built
        /// instead of Serves). Geometry and the top margin are the same.</summary>
        public static bool Reaches(float3 runTop, in Lift lift, List<Chord> chords, bool ignorePower, out float distanceM)
        {
            distanceM = float.PositiveInfinity;
            // The row's own margin and radius (the fixed-grip consts only for a struct-default Lift)
            float radius = lift.EffectiveRadiusM;
            if (!(ignorePower ? lift.Built : lift.Serves) || !math.all(math.isfinite(runTop)) || runTop.y > lift.TopY + lift.EffectiveTopMarginM)
                return false;
            float2 p = runTop.xz;
            if (lift.Rule == (byte)ServeRuleKind.TerminalsOnly)
            {
                // A tram serves the run tops around its top station only (inclusive radius)
                if (!math.all(math.isfinite(lift.TopXZ)))
                    return false;
                float t2 = math.lengthsq(p - lift.TopXZ);
                if (!(t2 <= radius * radius))
                    return false;
                distanceM = math.sqrt(t2);
                return true;
            }
            float best = float.PositiveInfinity;
            int end = lift.FirstChord + lift.ChordCount;
            for (int c = lift.FirstChord; c < end; c++)
            {
                float d2 = DistanceSqXZ(p, chords[c].A, chords[c].B);
                if (d2 < best)
                    best = d2;
            }
            if (!(best <= radius * radius))
                return false;
            distanceM = math.sqrt(best);
            return true;
        }

        /// <summary>Does a park lift of <paramref name="lifts"/> reach the park trail whose highest outline node is
        /// <paramref name="runTop"/>? Directly only: a trail reached downhill from another one is not lapped by the lift.
        /// <paramref name="built"/> = one does, power and the player's Close aside (one closed for a whole lift day does not). The result =
        /// one that runs does: with power and not <paramref name="closed"/> (parallel to lifts, null = none).</summary>
        public static bool ParkLiftReaches(float3 runTop, List<Lift> lifts, List<Chord> chords, List<bool> closed, out bool built)
        {
            built = false;
            for (int l = 0; lifts != null && l < lifts.Count; l++)
            {
                Lift lift = lifts[l];
                if (!lift.ParkLift || !Reaches(runTop, in lift, chords, true, out _))
                    continue;
                if (lift.ClosedForDay)
                    continue;
                built = true;
                if (IsPowered(lift.Power) && !(closed != null && l < closed.Count && closed[l]))
                    return true;
            }
            return false;
        }

        /// <summary>A lodge at <paramref name="lodgeXz"/> is summit-served when any lift of <paramref name="lifts"/> Serves (complete,
        /// powered, chords &gt; 0, TopY finite) and its TopXZ lies within <paramref name="radiusM"/> (inclusive) of the lodge, or its top
        /// station stands in the lodge's base area (<paramref name="topInBase"/>, as lifts; null = no base known). The caller passes the lifts of the lodge's ski area (SkiCatalog.Ladder.SummitServedRadiusM = 300). The result is false for a non-finite
        /// lodge position, an empty or null list, a NaN TopXZ (top not in the build), or a radius that is not &gt;= 0.
        /// Allocation-free.</summary>
        public static bool SummitServed(float2 lodgeXz, List<Lift> lifts, float radiusM, List<bool> topInBase = null)
        {
            if (lifts == null || !math.all(math.isfinite(lodgeXz)) || !(radiusM >= 0f))
                return false;
            float r2 = radiusM * radiusM;
            for (int l = 0; l < lifts.Count; l++)
            {
                Lift lift = lifts[l];
                if (!lift.Serves || !math.all(math.isfinite(lift.TopXZ)))
                    continue;
                if (math.lengthsq(lodgeXz - lift.TopXZ) <= r2 || (topInBase != null && l < topInBase.Count && topInBase[l]))
                    return true;
            }
            return false;
        }

        /// <summary>A summit lodge also counts as reached when it stands within <paramref name="radiusM"/> (inclusive) of an edge of a
        /// served run's outline (the caller checks served, SkiCatalog.Ladder.SummitRunRadiusM = 100). A null or short outline, a non-finite
        /// position or a radius that is not &gt;= 0 gives false. Allocation-free.</summary>
        public static bool OutlineWithin(float2 xz, float2[] outlineXZ, float radiusM)
        {
            if (outlineXZ == null || outlineXZ.Length < 2 || !math.all(math.isfinite(xz)) || !(radiusM >= 0f))
                return false;
            float r2 = radiusM * radiusM;
            for (int i = 0; i < outlineXZ.Length; i++)
            {
                float2 a = outlineXZ[i], ab = outlineXZ[(i + 1) % outlineXZ.Length] - a;
                float len2 = math.lengthsq(ab);
                float t = len2 > 0f ? math.saturate(math.dot(xz - a, ab) / len2) : 0f;
                if (math.lengthsq(xz - (a + ab * t)) <= r2)
                    return true;
            }
            return false;
        }

        /// <summary>Index of the serving lift (smallest distance, and on a tie the lower Id), or −1.</summary>
        public static int ServingLift(float3 runTop, List<Lift> lifts, List<Chord> chords, out float distanceM)
        {
            int best = -1;
            distanceM = float.PositiveInfinity;
            for (int l = 0; l < lifts.Count; l++)
            {
                if (!Reaches(runTop, lifts[l], chords, out float d))
                    continue;
                if (best < 0 || d < distanceM || (d == distanceM && lifts[l].Id.CompareTo(lifts[best].Id) < 0))
                {
                    best = l;
                    distanceM = d;
                }
            }
            return best;
        }

        /// <summary>For every run top: its serving lift (or −1) and the distance. For every lift: how many runs it serves (a run within
        /// reach of two lifts counts for both). This is the "serves N runs" reverse map. Output lists are cleared and filled.
        /// Allocation-free once grown.</summary>
        public static void Assign(List<float3> runTops, List<Lift> lifts, List<Chord> chords,
            List<int> servingLift, List<float> servingDistanceM, List<int> servedCount)
        {
            servingLift.Clear();
            servingDistanceM.Clear();
            servedCount.Clear();
            for (int l = 0; l < lifts.Count; l++)
                servedCount.Add(0);
            for (int r = 0; r < runTops.Count; r++)
            {
                int best = -1;
                float bestD = float.PositiveInfinity;
                for (int l = 0; l < lifts.Count; l++)
                {
                    if (!Reaches(runTops[r], lifts[l], chords, out float d))
                        continue;
                    servedCount[l]++;
                    if (best < 0 || d < bestD || (d == bestD && lifts[l].Id.CompareTo(lifts[best].Id) < 0))
                    {
                        best = l;
                        bestD = d;
                    }
                }
                servingLift.Add(best);
                servingDistanceM.Add(bestD);
            }
        }

        /// <summary>For every lift: how many run tops lie within its reach, power ignored (Reaches with ignorePower). It is Assign's
        /// servedCount for a lift that has power, and the same count for a lift without power or with power pending. The hub's lift row
        /// shows it (SkiResortStatsSystem, LiftStats.RunsServed), so an unpowered lift reads its runs, not "no runs". Service, scoring and
        /// capacity keep the power-gated Assign. Linked runs do not add (as in Assign). The output list is cleared and filled.
        /// Allocation-free once grown.</summary>
        public static void CountInReach(List<float3> runTops, List<Lift> lifts, List<Chord> chords, List<int> inReachCount)
        {
            inReachCount.Clear();
            for (int l = 0; l < lifts.Count; l++)
            {
                int n = 0;
                for (int r = 0; r < runTops.Count; r++)
                {
                    if (Reaches(runTops[r], lifts[l], chords, true, out float _))
                        n++;
                }
                inReachCount.Add(n);
            }
        }

        /// <summary>Two runs of the same ski area are linked in either of two cases. First, any outline node of one lies within this many
        /// meters (xz, inclusive) of the other's outline (a node or a point on an edge). Second, their outlines overlap (an edge crossing,
        /// or a node inside the other's ring). The value is 25 m. A connector is drawn from a node placed on or beside the run it leaves,
        /// so the two outlines meet within a brush width or two. Runs 26 m apart are not linked (ServedLinkTests). It is one const, with no
        /// setting. A cat track's own nodes within this distance of each other are also joined for its climb walk (across the
        /// ribbon).</summary>
        public const float LinkMeters = 25f;

        /// <summary>Downhill linking. A run entered from a link is served only when at least min(MinBelowM, its drop / BelowDropDivisor) of
        /// it lies below the entry (BelowJunction).</summary>
        public const float MinBelowM = 30f, BelowDropDivisor = 3f;

        /// <summary>How far above the place where a skier entered a run or a cat track they can still go (the cap, AssignLinked). A
        /// junction or a track node higher than that is out of reach. The 3 m value covers node-height noise and a graded track's small
        /// rises. A real climb (a cat track up the mountain) stops them. The cap is a height cap, not a sum of climbs. A summed budget
        /// would restart at every run a track crosses (the skier steps onto the run and back). The cap never grows along a chain.</summary>
        public const float ClimbToleranceM = 3f;

        /// <summary>Rule 1 of the downhill linking: is a real part of a run below the entry height <paramref name="entryY"/>? entryY - minY
        /// &gt;= min(MinBelowM, (maxY - minY) / BelowDropDivisor), inclusive. minY / maxY are the run's lowest / highest outline node. A
        /// flat outline (no heights) needs nothing. NaN fails.</summary>
        public static bool BelowJunction(float entryY, float minY, float maxY)
        {
            float need = math.min(MinBelowM, (maxY - minY) / BelowDropDivisor);
            return entryY - minY >= need;
        }

        /// <summary>One place where a skier can pass from one linked run to the other. FromY / ToY are the height of the place on each run.
        /// On each run the place is an outline node (Node2 = -1) or lies on the edge Node - Node2. The edge case covers a crossing, or a
        /// node of the other run inside this one's ring (its nearest edge). The place is the cat track walk's entry and exit. A track's
        /// outline is simplified (GradeRibbon), so a straight track has nodes only at its ends and the place must reach both ends of its
        /// edge.</summary>
        public struct Contact
        {
            public float FromY, ToY;
            public int FromNode, FromNode2, ToNode, ToNode2;
        }

        /// <summary>The run-to-run link graph of one recompute. Build(outlines, heights, areas) fills a CSR adjacency and, per direction of
        /// each link, its contacts (Contact). It is SELF-VALIDATING. The graph is kept and no pair is tested when two conditions hold.
        /// First, the per-run outline and height arrays are the very same objects as at the last Build (the catalog keeps one array per run
        /// until its outline moves or its nodes are re-snapped). Second, the area ids are equal. So the O(n^2 x nodes) pass runs only after
        /// an outline, a height, a binding or the run set changed, not on every soft recompute. Then a pair whose two outline and height
        /// arrays are the objects of a pair the Build before tested takes that answer (PairMemo): a trail edit tests only the pairs of the
        /// edited trails. Main thread, one instance per caller.</summary>
        public sealed class RunLinks
        {
            private readonly List<float2[]> m_Outlines = new List<float2[]>(32);
            private readonly List<float[]> m_HeightsIn = new List<float[]>(32);   // the caller's arrays (the reuse test)
            private readonly List<float[]> m_Heights = new List<float[]>(32);     // the ones read: null when absent or mismatched
            private readonly List<int> m_Areas = new List<int>(32);
            private readonly List<float4> m_Box = new List<float4>(32);   // minX, minZ, maxX, maxZ of each outline
            private readonly List<float2> m_YRange = new List<float2>(32);   // lowest, highest node y (0, 0 without heights)
            private readonly List<int> m_TopNode = new List<int>(32);        // the highest node (the first on a tie, and 0 without heights)
            private readonly List<int> m_NodeStart = new List<int>(33);      // run -> first slot of its nodes in the per-node lists
            private readonly List<int> m_Start = new List<int>(33);
            private readonly List<int> m_Adj = new List<int>(64);
            private readonly List<int> m_SlotFirst = new List<int>(64);      // per adjacency slot: its contacts in m_Contacts
            private readonly List<int> m_SlotCount = new List<int>(64);
            private readonly List<Contact> m_Contacts = new List<Contact>(256);
            private readonly List<int> m_PairA = new List<int>(32);
            private readonly List<int> m_PairB = new List<int>(32);
            private readonly List<int> m_PairAB = new List<int>(32);         // per pair: first contact A -> B, count, first B -> A, count
            private readonly List<int> m_PairABn = new List<int>(32);
            private readonly List<int> m_PairBA = new List<int>(32);
            private readonly List<int> m_PairBAn = new List<int>(32);
            private readonly List<int> m_Fill = new List<int>(32);
            private readonly List<float> m_BestY = new List<float>(64);      // AddContacts scratch, per node of b: its best node of a
            private readonly List<float> m_BestBoard = new List<float>(64);
            private readonly List<int> m_BestI = new List<int>(64);
            private readonly List<Contact> m_Back = new List<Contact>(64);  // AddContacts: the B -> A contacts until A -> B is done
            // A cat track's walk graph (built on first use per Build): per node its neighbors' slice of m_WalkAdj
            private readonly List<int> m_WalkFirst = new List<int>(256);
            private readonly List<int> m_WalkCount = new List<int>(256);
            private readonly List<int> m_WalkAdj = new List<int>(1024);
            private readonly List<bool> m_WalkBuilt = new List<bool>(32);
            // AssignLinked's scratch
            internal readonly List<int> Queue = new List<int>(32);
            internal readonly List<bool> Queued = new List<bool>(32);
            internal readonly List<float> Cap = new List<float>(32);         // per run: the highest a skier on it gets (+inf = all of it)
            internal readonly List<bool> Dirty = new List<bool>(32);         // per run: a cat track with new entries
            internal readonly List<float> EntryCap = new List<float>(256);   // per node: the best cap a skier gets on with (cat tracks)
            internal readonly List<float> NodeCap = new List<float>(256);    // per node: the cap it is reached with, -inf unreached
            internal readonly List<int> Flood = new List<int>(64);
            // The pruned pass: one uniform grid per run, built on first use per Build, and the candidate scratch lists
            private readonly List<RunGrid> m_Grids = new List<RunGrid>(32);
            private readonly List<int> m_Cand = new List<int>(64);
            private readonly List<int> m_Cand2 = new List<int>(64);
            private bool m_Valid;

            /// <summary>The query slack of the pruned pass (m): a grid query covers its reach plus this, so float rounding at a cell border
            /// never drops a candidate. A larger candidate set only costs time: every candidate gets the brute-force test.</summary>
            private const float Slack = 1f;

            /// <summary>How many Builds recomputed the graph / kept it (diagnostics, tests).</summary>
            public int Rebuilds, Reuses;

            /// <summary>The last recomputing Build's run pairs within reach: answered from the pair memo (both runs' outline and height
            /// arrays the very objects of a pair the Build before tested) / tested. PairsFromPeer: of the answered, those the Peer's memo gave.</summary>
            public int PairsReused, PairsTested, PairsFromPeer;

            /// <summary>Another caller's graph over the same catalog arrays (the hub's rows and the attractiveness score build one each, over
            /// other run sets, orders and area ids). A pair this graph's memo lacks takes the answer the peer's last recomputing Build kept
            /// for the very same four arrays: an answer is a function of the arrays alone (PairMemo), so the graph is the same bit for bit
            /// (MigrationBatch MB-LK-PEER). Main thread: the two never build at once.</summary>
            public RunLinks Peer { get; set; }

            /// <summary>Takes the pair answers <paramref name="from"/>'s last recomputing Build kept into this graph's memo (an answer this memo
            /// already holds stays). The next Build answers those pairs without a test and gives the same graph as a fresh Build (an answer is
            /// a function of the four arrays alone: PairMemo, MigrationBatch MB-LK-ADOPT). <paramref name="from"/> must be idle (a worker that
            /// built it has finished). Returns how many answers were taken.</summary>
            public int Adopt(RunLinks from)
            {
                if (from == null || from == this)
                    return 0;
                int taken = 0;
                foreach (KeyValuePair<PairKey, PairMemo> kv in from.m_PairLast)
                {
                    if (m_PairLast.ContainsKey(kv.Key))
                        continue;
                    m_PairLast[kv.Key] = kv.Value;
                    taken++;
                }
                return taken;
            }

            /// <summary>One tested pair's answer: linked, and its contacts A -> B and B -> A as AddContacts appended them. A pair's answer is a
            /// function of the two outlines and their heights alone (the boxes and grids come from them; contacts hold node indices, never run
            /// indices), so a later Build appends the same contacts for the same arrays and the graph equals a fresh Build bit for bit.</summary>
            private sealed class PairMemo
            {
                public bool Linked;
                public Contact[] AB, BA;
            }

            /// <summary>A pair by its arrays (reference identity, in the order tested: i &lt; j).</summary>
            private readonly struct PairKey : IEquatable<PairKey>
            {
                private readonly float2[] m_A, m_B;
                private readonly float[] m_HA, m_HB;

                public PairKey(float2[] a, float[] ha, float2[] b, float[] hb)
                {
                    m_A = a;
                    m_HA = ha;
                    m_B = b;
                    m_HB = hb;
                }

                public bool Equals(PairKey o) =>
                    ReferenceEquals(m_A, o.m_A) && ReferenceEquals(m_B, o.m_B) && ReferenceEquals(m_HA, o.m_HA) && ReferenceEquals(m_HB, o.m_HB);

                public override bool Equals(object obj) => obj is PairKey k && Equals(k);

                public override int GetHashCode()
                {
                    unchecked
                    {
                        int h = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m_A);
                        h = h * 397 ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m_B);
                        h = h * 397 ^ (m_HA != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m_HA) : 0);
                        return h * 397 ^ (m_HB != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m_HB) : 0);
                    }
                }
            }

            // the pairs the last recomputing Build tested or kept, and this Build's (swapped at its end; a pair no Build asks again drops)
            private Dictionary<PairKey, PairMemo> m_PairLast = new Dictionary<PairKey, PairMemo>();
            private Dictionary<PairKey, PairMemo> m_PairNext = new Dictionary<PairKey, PairMemo>();

            /// <summary>Tests only: every node pair and every edge pair is tested (no grid). The reference the pruned pass must equal bit for bit
            /// (MigrationBatch MB-LK, LiftBatch ServedLinkTests).</summary>
            internal bool BruteForce { get; set; }

            /// <summary>The run count of the last Build.</summary>
            public int Count => m_Areas.Count;

            /// <summary>The ski area id the last Build got for run <paramref name="run"/>.</summary>
            internal int AreaOf(int run) => m_Areas[run];

            /// <summary>A graph of its own over the same runs with other area ids: the split of a hill between two signs, before any run moves.
            /// The pairs both graphs hold are answered from this one's memo. It allocates.</summary>
            internal RunLinks WithAreas(List<int> areas)
            {
                var split = new RunLinks { Peer = this };
                split.Build(m_Outlines, m_HeightsIn, areas);
                return split;
            }

            /// <summary>Number of links the last Build found.</summary>
            public int LinkCount => m_PairA.Count;

            /// <summary>The runs linked to run <paramref name="run"/>: a slice of the adjacency (first slot and count).</summary>
            public void NeighboursOf(int run, out int first, out int count)
            {
                first = m_Start[run];
                count = m_Start[run + 1] - first;
            }

            /// <summary>The run at adjacency slot <paramref name="slot"/> (from NeighboursOf).</summary>
            public int Neighbour(int slot)
            {
                return m_Adj[slot];
            }

            /// <summary>The contacts of adjacency slot <paramref name="slot"/> (the run -> the run at that slot): first index and count.</summary>
            public void ContactsOf(int slot, out int first, out int count)
            {
                first = m_SlotFirst[slot];
                count = m_SlotCount[slot];
            }

            /// <summary>Contact <paramref name="index"/> (from ContactsOf).</summary>
            public Contact ContactAt(int index)
            {
                return m_Contacts[index];
            }

            /// <summary>Run <paramref name="run"/>'s lowest and highest outline node y (0, 0 without heights).</summary>
            public float2 YRange(int run)
            {
                return m_YRange[run];
            }

            internal int TopNode(int run) => m_TopNode[run];

            internal int NodeStart(int run) => m_NodeStart[run];

            internal int NodeCount(int run) => m_NodeStart[run + 1] - m_NodeStart[run];

            internal float NodeY(int run, int node)
            {
                float[] y = m_Heights[run];
                return y != null ? y[node] : 0f;
            }

            /// <summary>Builds (or keeps) the graph without heights. Every node is at y 0, that is flat terrain. There the downhill rule
            /// reduces to the plain link rule (every contact usable, every linked run served).</summary>
            public bool Build(List<float2[]> outlines, List<int> areas)
            {
                return Build(outlines, null, areas);
            }

            /// <summary>Builds (or keeps) the graph. outlines[i] = run i's outline nodes (xz). A null or empty entry means no outline, and
            /// the run is never linked. heights[i] = their y in the same order (a null list, a null entry or another length means flat, y
            /// 0). areas[i] = run i's ski area id (any int). A negative id means no area, and the run is never linked. One entry per run.
            /// Returns true when the graph was recomputed.</summary>
            public bool Build(List<float2[]> outlines, List<float[]> heights, List<int> areas)
            {
                int n = outlines.Count;
                if (areas.Count != n || (heights != null && heights.Count != n))
                    throw new ArgumentException("areas, heights and outlines differ in length");
                if (m_Valid && SameInputs(outlines, heights, areas))
                {
                    Reuses++;
                    return false;
                }
                Rebuilds++;
                PairsReused = PairsTested = PairsFromPeer = 0;
                m_PairNext.Clear();
                m_Outlines.Clear();
                m_HeightsIn.Clear();
                m_Heights.Clear();
                m_Areas.Clear();
                m_Box.Clear();
                m_YRange.Clear();
                m_TopNode.Clear();
                m_NodeStart.Clear();
                m_PairA.Clear();
                m_PairB.Clear();
                m_PairAB.Clear();
                m_PairABn.Clear();
                m_PairBA.Clear();
                m_PairBAn.Clear();
                m_Contacts.Clear();
                m_WalkBuilt.Clear();
                m_WalkAdj.Clear();
                int nodes = 0;
                for (int i = 0; i < n; i++)
                {
                    float2[] o = outlines[i];
                    float[] hy = heights != null ? heights[i] : null;
                    m_Outlines.Add(o);
                    m_HeightsIn.Add(hy);
                    if (o == null || hy == null || hy.Length != o.Length)
                        hy = null;
                    m_Heights.Add(hy);
                    m_Areas.Add(areas[i]);
                    m_Box.Add(BoxOf(o));
                    float lo = 0f, hi = 0f;
                    int top = 0;
                    if (hy != null && hy.Length > 0)
                    {
                        lo = hi = hy[0];
                        for (int k = 1; k < hy.Length; k++)
                        {
                            if (hy[k] < lo) lo = hy[k];
                            if (hy[k] > hi)
                            {
                                hi = hy[k];
                                top = k;
                            }
                        }
                    }
                    m_YRange.Add(new float2(lo, hi));
                    m_TopNode.Add(top);
                    m_NodeStart.Add(nodes);
                    nodes += o != null ? o.Length : 0;
                    m_WalkBuilt.Add(false);
                }
                m_NodeStart.Add(nodes);
                float margin = LinkMeters;
                for (int i = 0; i < n; i++)
                {
                    if (m_Areas[i] < 0 || m_Outlines[i] == null || m_Outlines[i].Length == 0)
                        continue;
                    float4 bi = m_Box[i];
                    for (int j = i + 1; j < n; j++)
                    {
                        if (m_Areas[j] != m_Areas[i] || m_Outlines[j] == null || m_Outlines[j].Length == 0)
                            continue;
                        float4 bj = m_Box[j];
                        if (bi.z + margin < bj.x || bj.z + margin < bi.x || bi.w + margin < bj.y || bj.w + margin < bi.y)
                            continue;   // boxes (grown by LinkMeters) apart: no node pair is within reach and no edges cross
                        var key = new PairKey(m_Outlines[i], m_Heights[i], m_Outlines[j], m_Heights[j]);
                        bool own = m_PairLast.TryGetValue(key, out PairMemo kept) || m_PairNext.TryGetValue(key, out kept);
                        if (own || (Peer != null && Peer != this && Peer.m_PairLast.TryGetValue(key, out kept)))
                        {
                            PairsReused++;
                            if (!own)
                                PairsFromPeer++;
                            m_PairNext[key] = kept;
                            if (kept.Linked)
                            {
                                m_PairA.Add(i);
                                m_PairB.Add(j);
                                m_PairAB.Add(m_Contacts.Count);
                                m_Contacts.AddRange(kept.AB);
                                m_PairABn.Add(kept.AB.Length);
                                m_PairBA.Add(m_Contacts.Count);
                                m_Contacts.AddRange(kept.BA);
                                m_PairBAn.Add(kept.BA.Length);
                            }
                            continue;
                        }
                        PairsTested++;
                        var memo = new PairMemo { Linked = Linked(i, j) };
                        if (memo.Linked)
                        {
                            m_PairA.Add(i);
                            m_PairB.Add(j);
                            AddContacts(i, j);
                            int last = m_PairAB.Count - 1;
                            memo.AB = m_Contacts.GetRange(m_PairAB[last], m_PairABn[last]).ToArray();
                            memo.BA = m_Contacts.GetRange(m_PairBA[last], m_PairBAn[last]).ToArray();
                        }
                        m_PairNext[key] = memo;
                    }
                }
                Dictionary<PairKey, PairMemo> swap = m_PairLast;
                m_PairLast = m_PairNext;
                m_PairNext = swap;
                m_PairNext.Clear();
                // CSR: counts, prefix sums, fill. The order of a run's neighbors is a function of the inputs alone.
                m_Start.Clear();
                m_Fill.Clear();
                for (int i = 0; i <= n; i++)
                    m_Start.Add(0);
                for (int k = 0; k < m_PairA.Count; k++)
                {
                    m_Start[m_PairA[k] + 1]++;
                    m_Start[m_PairB[k] + 1]++;
                }
                for (int i = 0; i < n; i++)
                {
                    m_Start[i + 1] += m_Start[i];
                    m_Fill.Add(m_Start[i]);
                }
                m_Adj.Clear();
                m_SlotFirst.Clear();
                m_SlotCount.Clear();
                for (int k = 0; k < m_Start[n]; k++)
                {
                    m_Adj.Add(0);
                    m_SlotFirst.Add(0);
                    m_SlotCount.Add(0);
                }
                for (int k = 0; k < m_PairA.Count; k++)
                {
                    int a = m_PairA[k], b = m_PairB[k];
                    int sa = m_Fill[a]++, sb = m_Fill[b]++;
                    m_Adj[sa] = b;
                    m_SlotFirst[sa] = m_PairAB[k];
                    m_SlotCount[sa] = m_PairABn[k];
                    m_Adj[sb] = a;
                    m_SlotFirst[sb] = m_PairBA[k];
                    m_SlotCount[sb] = m_PairBAn[k];
                }
                m_Valid = true;
                return true;
            }

            /// <summary>The contacts of the linked pair (i, j), appended A -> B, then B -> A (one pass over the tests fills both). The
            /// contacts are:
            ///   * Per node of a source: the near node of the other run (within LinkMeters) that a skier boards highest, i.e. the most of
            ///     min(its y, the source node's y). A tie goes to the lower node (on a cat track the uphill neighbor would sit above the
            ///     skier's cap).
            ///   * Per edge crossing: the crossing point's height on each edge (linear between its nodes).
            ///   * Per node inside the other's ring: that node's own height on both sides (the same ground).
            ///   * Per node with no near node, outside the ring and within LinkMeters of an edge: its own height and the height of the
            ///     nearest point on that edge.
            /// Only nodes inside the other outline's box grown by LinkMeters are tested (no other node is near it or inside it).</summary>
            private void AddContacts(int i, int j)
            {
                float2[] a = m_Outlines[i], b = m_Outlines[j];
                float4 ba = Grow(m_Box[i]), bb = Grow(m_Box[j]);
                float r2 = LinkMeters * LinkMeters;
                float2 reach = new float2(LinkMeters + Slack);
                m_Back.Clear();
                m_BestI.Clear();
                m_BestY.Clear();
                m_BestBoard.Clear();
                for (int q = 0; q < b.Length; q++)
                {
                    m_BestI.Add(-1);
                    m_BestY.Add(0f);
                    m_BestBoard.Add(0f);
                }
                m_PairAB.Add(m_Contacts.Count);
                for (int p = 0; p < a.Length; p++)
                {
                    if (!InBox(a[p], bb))
                        continue;
                    int best = -1;
                    float ya = NodeY(i, p), bestY = 0f, bestBoard = 0f;
                    NodesNear(j, a[p] - reach, a[p] + reach, m_Cand);
                    for (int c = 0; c < m_Cand.Count; c++)
                    {
                        int q = m_Cand[c];
                        if (math.lengthsq(a[p] - b[q]) > r2)
                            continue;
                        float yb = NodeY(j, q), board = math.min(ya, yb);
                        if (best < 0 || board > bestBoard || (board == bestBoard && yb < bestY))
                        {
                            best = q;
                            bestY = yb;
                            bestBoard = board;
                        }
                        if (m_BestI[q] < 0 || board > m_BestBoard[q] || (board == m_BestBoard[q] && ya < m_BestY[q]))
                        {
                            m_BestI[q] = p;
                            m_BestY[q] = ya;
                            m_BestBoard[q] = board;
                        }
                    }
                    if (best >= 0)
                        m_Contacts.Add(new Contact { FromY = ya, ToY = bestY, FromNode = p, FromNode2 = -1, ToNode = best, ToNode2 = -1 });
                }
                for (int q = 0; q < b.Length; q++)
                {
                    if (m_BestI[q] >= 0)
                        m_Back.Add(new Contact { FromY = NodeY(j, q), ToY = m_BestY[q], FromNode = q, FromNode2 = -1, ToNode = m_BestI[q], ToNode2 = -1 });
                }
                if (a.Length >= 3 && b.Length >= 3)
                {
                    for (int p = 0; p < a.Length; p++)
                    {
                        int p1 = p + 1 < a.Length ? p + 1 : 0;
                        if (!SpansBox(a[p], a[p1], m_Box[j]))
                            continue;
                        EdgesNear(j, math.min(a[p], a[p1]) - Slack, math.max(a[p], a[p1]) + Slack, m_Cand);
                        for (int c = 0; c < m_Cand.Count; c++)
                        {
                            int q = m_Cand[c];
                            int q1 = q + 1 < b.Length ? q + 1 : 0;
                            if (!CrossAt(a[p], a[p1], b[q], b[q1], out float s, out float t))
                                continue;
                            float ya = math.lerp(NodeY(i, p), NodeY(i, p1), s), yb = math.lerp(NodeY(j, q), NodeY(j, q1), t);
                            m_Contacts.Add(new Contact { FromY = ya, ToY = yb, FromNode = p, FromNode2 = p1, ToNode = q, ToNode2 = q1 });
                            m_Back.Add(new Contact { FromY = yb, ToY = ya, FromNode = q, FromNode2 = q1, ToNode = p, ToNode2 = p1 });
                        }
                    }
                    for (int p = 0; p < a.Length; p++)
                    {
                        if (!InBox(a[p], bb) || !InsideOf(j, a[p]))
                            continue;
                        float y = NodeY(i, p);
                        NearestEdge(b, a[p], out int q0, out int q1);
                        m_Contacts.Add(new Contact { FromY = y, ToY = y, FromNode = p, FromNode2 = -1, ToNode = q0, ToNode2 = q1 });
                        m_Back.Add(new Contact { FromY = y, ToY = y, FromNode = q0, FromNode2 = q1, ToNode = p, ToNode2 = -1 });
                    }
                    for (int q = 0; q < b.Length; q++)
                    {
                        if (!InBox(b[q], ba) || !InsideOf(i, b[q]))
                            continue;
                        float y = NodeY(j, q);
                        NearestEdge(a, b[q], out int p0, out int p1);
                        m_Contacts.Add(new Contact { FromY = y, ToY = y, FromNode = p0, FromNode2 = p1, ToNode = q, ToNode2 = -1 });
                        m_Back.Add(new Contact { FromY = y, ToY = y, FromNode = q, FromNode2 = -1, ToNode = p0, ToNode2 = p1 });
                    }
                    for (int p = 0; p < a.Length; p++)
                    {
                        if (!InBox(a[p], bb) || InsideOf(j, a[p]) || NearNode(j, a[p], r2) || !NearEdge(j, a[p], r2, out int q0, out int q1))
                            continue;
                        float ya = NodeY(i, p), yb = math.lerp(NodeY(j, q0), NodeY(j, q1), EdgeParameter(a[p], b[q0], b[q1]));
                        m_Contacts.Add(new Contact { FromY = ya, ToY = yb, FromNode = p, FromNode2 = -1, ToNode = q0, ToNode2 = q1 });
                        m_Back.Add(new Contact { FromY = yb, ToY = ya, FromNode = q0, FromNode2 = q1, ToNode = p, ToNode2 = -1 });
                    }
                    for (int q = 0; q < b.Length; q++)
                    {
                        if (!InBox(b[q], ba) || InsideOf(i, b[q]) || NearNode(i, b[q], r2) || !NearEdge(i, b[q], r2, out int p0, out int p1))
                            continue;
                        float yb = NodeY(j, q), ya = math.lerp(NodeY(i, p0), NodeY(i, p1), EdgeParameter(b[q], a[p0], a[p1]));
                        m_Contacts.Add(new Contact { FromY = ya, ToY = yb, FromNode = p0, FromNode2 = p1, ToNode = q, ToNode2 = -1 });
                        m_Back.Add(new Contact { FromY = yb, ToY = ya, FromNode = q, FromNode2 = -1, ToNode = p0, ToNode2 = p1 });
                    }
                }
                m_PairABn.Add(m_Contacts.Count - m_PairAB[m_PairAB.Count - 1]);
                m_PairBA.Add(m_Contacts.Count);
                m_Contacts.AddRange(m_Back);
                m_PairBAn.Add(m_Back.Count);
            }

            // ---- the pruned pass. Every test of the brute-force pass runs unchanged on a candidate set: the grid cells that a test's
            // reach (plus Slack) overlaps. That set holds every node or edge the test can accept, and it is visited in ascending index order.
            // So every first-on-a-tie choice and the order of the contacts equal the brute-force pass bit for bit (MigrationBatch MB-LK
            // checks it on converted Corwen and torture). Converted Corwen: 11 trails, 2520 nodes, rings of up to 564 nodes.

            /// <summary>The grid of run <paramref name="run"/> for this Build (built on first use).</summary>
            private RunGrid GridOf(int run)
            {
                while (m_Grids.Count <= run)
                    m_Grids.Add(new RunGrid());
                RunGrid g = m_Grids[run];
                if (g.Generation != Rebuilds)
                {
                    g.Build(m_Outlines[run], m_Box[run]);
                    g.Generation = Rebuilds;
                }
                return g;
            }

            /// <summary>The nodes of run <paramref name="run"/> that may lie in the box lo - hi, ascending (all of them in the brute-force
            /// pass).</summary>
            private void NodesNear(int run, float2 lo, float2 hi, List<int> into)
            {
                if (BruteForce)
                {
                    All(m_Outlines[run].Length, into);
                    return;
                }
                GridOf(run).Nodes(lo, hi, into);
            }

            /// <summary>The edges (k = node k to node k + 1) of run <paramref name="run"/> that may overlap the box lo - hi, ascending (all
            /// of them in the brute-force pass).</summary>
            private void EdgesNear(int run, float2 lo, float2 hi, List<int> into)
            {
                if (BruteForce)
                {
                    All(m_Outlines[run].Length, into);
                    return;
                }
                GridOf(run).Edges(lo, hi, into);
            }

            private static void All(int n, List<int> into)
            {
                into.Clear();
                for (int k = 0; k < n; k++)
                    into.Add(k);
            }

            /// <summary>RingMath.Inside(run's ring, p): the even-odd test over the edges whose row holds p.y (the same arithmetic per edge).</summary>
            private bool InsideOf(int run, float2 p)
            {
                float2[] ring = m_Outlines[run];
                return BruteForce ? RingMath.Inside(ring, p) : GridOf(run).Inside(p, ring);
            }

            /// <summary>NearAnyNode(p, run's ring, r2).</summary>
            private bool NearNode(int run, float2 p, float r2)
            {
                float2[] ring = m_Outlines[run];
                if (BruteForce)
                    return NearAnyNode(p, ring, r2);
                float2 reach = new float2(LinkMeters + Slack);
                GridOf(run).Nodes(p - reach, p + reach, m_Cand2);
                for (int c = 0; c < m_Cand2.Count; c++)
                {
                    if (math.lengthsq(p - ring[m_Cand2[c]]) <= r2)
                        return true;
                }
                return false;
            }

            /// <summary>NearestEdge(run's ring, p), then: is that edge within r2 of p? The pruned pass tests only the edges near p. It finds
            /// the same edge whenever the answer is yes: every edge within r2 is a candidate, so the first one at the least distance is too.</summary>
            private bool NearEdge(int run, float2 p, float r2, out int k0, out int k1)
            {
                float2[] ring = m_Outlines[run];
                if (BruteForce)
                {
                    NearestEdge(ring, p, out k0, out k1);
                    return DistanceSqXZ(p, ring[k0], ring[k1]) <= r2;
                }
                float2 reach = new float2(LinkMeters + Slack);
                GridOf(run).Edges(p - reach, p + reach, m_Cand2);
                k0 = 0;
                k1 = ring.Length > 1 ? 1 : 0;
                float bestD = float.PositiveInfinity;
                int best = -1;
                for (int c = 0; c < m_Cand2.Count; c++)
                {
                    int k = m_Cand2[c];
                    float d = DistanceSqXZ(p, ring[k], ring[k + 1 < ring.Length ? k + 1 : 0]);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = k;
                    }
                }
                if (best < 0)
                    return false;
                k0 = best;
                k1 = k0 + 1 < ring.Length ? k0 + 1 : 0;
                return DistanceSqXZ(p, ring[k0], ring[k1]) <= r2;
            }

            /// <summary>OutlinesLinked(run i, run j), on the grid of j (the same tests on the candidates; only a yes or no).</summary>
            private bool Linked(int i, int j)
            {
                float2[] a = m_Outlines[i], b = m_Outlines[j];
                if (BruteForce)
                    return OutlinesLinked(a, b);
                float r2 = LinkMeters * LinkMeters;
                float2 reach = new float2(LinkMeters + Slack);
                for (int p = 0; p < a.Length; p++)
                {
                    if (NearNode(j, a[p], r2))
                        return true;
                }
                if (a.Length < 3 || b.Length < 3)
                    return false;
                for (int p = 0; p < a.Length; p++)
                {
                    float2 a0 = a[p], a1 = a[p + 1 < a.Length ? p + 1 : 0];
                    EdgesNear(j, math.min(a0, a1) - reach, math.max(a0, a1) + reach, m_Cand);
                    for (int c = 0; c < m_Cand.Count; c++)
                    {
                        int q = m_Cand[c];
                        float2 b0 = b[q], b1 = b[q + 1 < b.Length ? q + 1 : 0];
                        if (SegmentsCross(a0, a1, b0, b1) || DistanceSqXZ(a0, b0, b1) <= r2 || DistanceSqXZ(b0, a0, a1) <= r2)
                            return true;
                    }
                }
                return RingMath.Inside(b, a[0]) || RingMath.Inside(a, b[0]);
            }

            /// <summary>One run's uniform grid: its nodes and its edges (edge k = node k to node k + 1, the last back to 0) per cell, as CSR
            /// lists in ascending index order. A cell is at least LinkMeters wide, about 1024 cells per run. An edge sits in every cell its box
            /// overlaps. Reused across Builds (arrays grow, never shrink).</summary>
            private sealed class RunGrid
            {
                internal int Generation = -1;
                private float m_X0, m_Y0, m_Cell;
                private float4 m_Box;
                private int m_W, m_H, m_Count, m_Mark;
                private int[] m_NodeStart = new int[1], m_NodeItems = new int[0], m_EdgeStart = new int[1], m_EdgeItems = new int[0];
                private int[] m_Fill = new int[0], m_Seen = new int[0];

                internal void Build(float2[] o, float4 box)
                {
                    m_Box = box;
                    m_Count = o.Length;
                    float w = box.z - box.x, h = box.w - box.y;
                    m_Cell = math.max(LinkMeters, math.sqrt(math.max(w * h, 1f) / 1024f));
                    m_X0 = box.x;
                    m_Y0 = box.y;
                    m_W = math.max(1, (int)(w / m_Cell) + 1);
                    m_H = math.max(1, (int)(h / m_Cell) + 1);
                    int cells = m_W * m_H;
                    m_NodeStart = Fit(m_NodeStart, cells + 1);
                    m_EdgeStart = Fit(m_EdgeStart, cells + 1);
                    m_Fill = Fit(m_Fill, cells);
                    m_NodeItems = Fit(m_NodeItems, m_Count);
                    if (m_Seen.Length < m_Count)
                    {
                        m_Seen = new int[m_Count];
                        m_Mark = 0;
                    }
                    Array.Clear(m_NodeStart, 0, cells + 1);
                    Array.Clear(m_EdgeStart, 0, cells + 1);
                    for (int k = 0; k < m_Count; k++)
                        m_NodeStart[Col(o[k].x) + m_W * Row(o[k].y) + 1]++;
                    int edgeItems = 0;
                    for (int k = 0; k < m_Count; k++)
                    {
                        EdgeCells(o, k, out int c0, out int c1, out int r0, out int r1);
                        for (int r = r0; r <= r1; r++)
                        {
                            for (int c = c0; c <= c1; c++)
                                m_EdgeStart[c + m_W * r + 1]++;
                        }
                        edgeItems += (c1 - c0 + 1) * (r1 - r0 + 1);
                    }
                    m_EdgeItems = Fit(m_EdgeItems, edgeItems);
                    for (int c = 0; c < cells; c++)
                    {
                        m_NodeStart[c + 1] += m_NodeStart[c];
                        m_EdgeStart[c + 1] += m_EdgeStart[c];
                    }
                    Array.Copy(m_NodeStart, m_Fill, cells);
                    for (int k = 0; k < m_Count; k++)
                        m_NodeItems[m_Fill[Col(o[k].x) + m_W * Row(o[k].y)]++] = k;
                    Array.Copy(m_EdgeStart, m_Fill, cells);
                    for (int k = 0; k < m_Count; k++)
                    {
                        EdgeCells(o, k, out int c0, out int c1, out int r0, out int r1);
                        for (int r = r0; r <= r1; r++)
                        {
                            for (int c = c0; c <= c1; c++)
                                m_EdgeItems[m_Fill[c + m_W * r]++] = k;
                        }
                    }
                }

                private void EdgeCells(float2[] o, int k, out int c0, out int c1, out int r0, out int r1)
                {
                    float2 p = o[k], q = o[k + 1 < o.Length ? k + 1 : 0];
                    float2 lo = math.min(p, q), hi = math.max(p, q);
                    c0 = Col(lo.x);
                    c1 = Col(hi.x);
                    r0 = Row(lo.y);
                    r1 = Row(hi.y);
                }

                private static int[] Fit(int[] a, int n)
                {
                    return a.Length >= n ? a : new int[math.max(n, a.Length * 2)];
                }

                /// <summary>The column of x, clamped (monotone in x: (x - x0) / cell rounds monotonically).</summary>
                private int Col(float x)
                {
                    float c = math.floor((x - m_X0) / m_Cell);
                    return !(c >= 0f) ? 0 : c >= m_W ? m_W - 1 : (int)c;
                }

                private int Row(float y)
                {
                    float r = math.floor((y - m_Y0) / m_Cell);
                    return !(r >= 0f) ? 0 : r >= m_H ? m_H - 1 : (int)r;
                }

                /// <summary>Does the query box lo - hi miss every node and edge (they all lie in the run's box)?</summary>
                private bool Misses(float2 lo, float2 hi)
                {
                    return hi.x < m_Box.x || hi.y < m_Box.y || lo.x > m_Box.z || lo.y > m_Box.w;
                }

                internal void Nodes(float2 lo, float2 hi, List<int> into)
                {
                    into.Clear();
                    if (Misses(lo, hi))
                        return;
                    int c0 = Col(lo.x), c1 = Col(hi.x), r0 = Row(lo.y), r1 = Row(hi.y);
                    for (int r = r0; r <= r1; r++)
                    {
                        for (int c = c0; c <= c1; c++)
                        {
                            int cell = c + m_W * r;
                            for (int s = m_NodeStart[cell]; s < m_NodeStart[cell + 1]; s++)
                                into.Add(m_NodeItems[s]);
                        }
                    }
                    if (into.Count > 1)
                        into.Sort();
                }

                internal void Edges(float2 lo, float2 hi, List<int> into)
                {
                    into.Clear();
                    if (Misses(lo, hi))
                        return;
                    int mark = NextMark();
                    int c0 = Col(lo.x), c1 = Col(hi.x), r0 = Row(lo.y), r1 = Row(hi.y);
                    for (int r = r0; r <= r1; r++)
                    {
                        for (int c = c0; c <= c1; c++)
                        {
                            int cell = c + m_W * r;
                            for (int s = m_EdgeStart[cell]; s < m_EdgeStart[cell + 1]; s++)
                            {
                                int e = m_EdgeItems[s];
                                if (m_Seen[e] == mark)
                                    continue;
                                m_Seen[e] = mark;
                                into.Add(e);
                            }
                        }
                    }
                    if (into.Count > 1)
                        into.Sort();
                }

                /// <summary>RingMath.Inside(ring, p) over the edges in p's row from p's column (less Slack) to the east end. An edge that flips
                /// the even-odd count spans p.y (it is in p's row) and crosses the ray east of p (it reaches a cell at or east of p's
                /// column). Each edge is counted once, with RingMath.Inside's arithmetic (edge k is its pair i = k + 1, j = k).</summary>
                internal bool Inside(float2 p, float2[] ring)
                {
                    if (p.y < m_Box.y || p.y >= m_Box.w)
                        return false;   // no edge has one end at or below p.y and the other above it
                    int mark = NextMark();
                    int row = Row(p.y), c0 = Col(p.x - Slack);
                    bool inside = false;
                    for (int c = c0; c < m_W; c++)
                    {
                        int cell = c + m_W * row;
                        for (int s = m_EdgeStart[cell]; s < m_EdgeStart[cell + 1]; s++)
                        {
                            int e = m_EdgeItems[s];
                            if (m_Seen[e] == mark)
                                continue;
                            m_Seen[e] = mark;
                            float2 a = ring[e + 1 < ring.Length ? e + 1 : 0], b = ring[e];
                            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                                inside = !inside;
                        }
                    }
                    return inside;
                }

                private int NextMark()
                {
                    if (m_Mark == int.MaxValue)
                    {
                        Array.Clear(m_Seen, 0, m_Seen.Length);
                        m_Mark = 0;
                    }
                    return ++m_Mark;
                }
            }

            private static bool NearAnyNode(float2 p, float2[] ring, float r2)
            {
                for (int k = 0; k < ring.Length; k++)
                {
                    if (math.lengthsq(p - ring[k]) <= r2)
                        return true;
                }
                return false;
            }

            /// <summary>Where on segment a - b the point nearest to p lies, 0 to 1.</summary>
            private static float EdgeParameter(float2 p, float2 a, float2 b)
            {
                float2 ab = b - a;
                float len2 = math.dot(ab, ab);
                return len2 > 0f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            }

            private static float4 Grow(float4 box)
            {
                return box + new float4(-LinkMeters, -LinkMeters, LinkMeters, LinkMeters);
            }

            private static bool InBox(float2 p, float4 box)
            {
                return p.x >= box.x && p.y >= box.y && p.x <= box.z && p.y <= box.w;
            }

            /// <summary>Does segment p0-p1's xz extent overlap the box (a crossing of the box's outline needs it)?</summary>
            private static bool SpansBox(float2 p0, float2 p1, float4 box)
            {
                float2 lo = math.min(p0, p1), hi = math.max(p0, p1);
                return !(hi.x < box.x || lo.x > box.z || hi.y < box.y || lo.y > box.w);
            }

            /// <summary>Builds run <paramref name="run"/>'s walk graph once per Build. Each node is joined to its two ring neighbors and to
            /// every other node of the same outline within LinkMeters (across a cat track's ribbon).</summary>
            internal void EnsureWalk(int run)
            {
                if (m_WalkBuilt[run])
                    return;
                m_WalkBuilt[run] = true;
                int g0 = m_NodeStart[run], m = NodeCount(run);
                while (m_WalkFirst.Count < m_NodeStart[m_NodeStart.Count - 1])
                {
                    m_WalkFirst.Add(0);
                    m_WalkCount.Add(0);
                }
                float2[] o = m_Outlines[run];
                float r2 = LinkMeters * LinkMeters;
                float2 reach = new float2(LinkMeters + Slack);
                for (int k = 0; k < m; k++)
                {
                    m_WalkFirst[g0 + k] = m_WalkAdj.Count;
                    // the candidates: the nodes near k (every node in the brute-force pass) and its two ring neighbors, ascending
                    NodesNear(run, o[k] - reach, o[k] + reach, m_Cand);
                    if (!BruteForce)
                    {
                        m_Cand.Add((k + 1) % m);
                        m_Cand.Add((k + m - 1) % m);
                        m_Cand.Sort();
                    }
                    for (int c = 0; c < m_Cand.Count; c++)
                    {
                        int l = m_Cand[c];
                        if (l == k || (c > 0 && l == m_Cand[c - 1]))
                            continue;
                        bool ring = l == (k + 1) % m || k == (l + 1) % m;
                        if (ring || math.lengthsq(o[k] - o[l]) <= r2)
                            m_WalkAdj.Add(l);
                    }
                    m_WalkCount[g0 + k] = m_WalkAdj.Count - m_WalkFirst[g0 + k];
                }
            }

            internal bool WalkBuiltFor(int run) => run >= 0 && run < m_WalkBuilt.Count && m_WalkBuilt[run];

            internal int NodeCountOf(int run) => NodeCount(run);

            internal void WalkOf(int run, int node, out int first, out int count)
            {
                first = m_WalkFirst[m_NodeStart[run] + node];
                count = m_WalkCount[m_NodeStart[run] + node];
            }

            internal int WalkAt(int index) => m_WalkAdj[index];

            private bool SameInputs(List<float2[]> outlines, List<float[]> heights, List<int> areas)
            {
                if (m_Areas.Count != outlines.Count)
                    return false;
                for (int i = 0; i < outlines.Count; i++)
                {
                    if (!ReferenceEquals(m_Outlines[i], outlines[i]) || m_Areas[i] != areas[i] ||
                        !ReferenceEquals(m_HeightsIn[i], heights != null ? heights[i] : null))
                        return false;
                }
                return true;
            }

            private static float4 BoxOf(float2[] outline)
            {
                if (outline == null || outline.Length == 0)
                    return new float4(0f);
                float2 lo = outline[0], hi = outline[0];
                for (int k = 1; k < outline.Length; k++)
                {
                    lo = math.min(lo, outline[k]);
                    hi = math.max(hi, outline[k]);
                }
                return new float4(lo.x, lo.y, hi.x, hi.y);
            }

            /// <summary>The ring edge k0 - k1 nearest to p (xz, the first on a tie).</summary>
            private static void NearestEdge(float2[] ring, float2 p, out int k0, out int k1)
            {
                k0 = 0;
                float bestD = float.PositiveInfinity;
                for (int k = 0; k < ring.Length; k++)
                {
                    float d = DistanceSqXZ(p, ring[k], ring[k + 1 < ring.Length ? k + 1 : 0]);
                    if (d < bestD)
                    {
                        bestD = d;
                        k0 = k;
                    }
                }
                k1 = k0 + 1 < ring.Length ? k0 + 1 : 0;
            }
        }

        /// <summary>Are two outlines linked? They are linked in each of these cases:
        ///   * Any node of a is within LinkMeters (xz, inclusive) of any node or edge of b (or the reverse).
        ///   * An edge of a crosses an edge of b.
        ///   * A node of a lies inside b's ring (or the reverse).
        /// Rings are implicitly closed (the last node connects to the first, as the catalog's RingMetrics reads them). Null or empty gives
        /// false.</summary>
        public static bool OutlinesLinked(float2[] a, float2[] b)
        {
            if (a == null || b == null || a.Length == 0 || b.Length == 0)
                return false;
            float r2 = LinkMeters * LinkMeters;
            for (int i = 0; i < a.Length; i++)
            {
                for (int j = 0; j < b.Length; j++)
                {
                    if (math.lengthsq(a[i] - b[j]) <= r2)
                        return true;
                }
            }
            if (a.Length < 3 || b.Length < 3)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                float2 a0 = a[i], a1 = a[i + 1 < a.Length ? i + 1 : 0];
                for (int j = 0; j < b.Length; j++)
                {
                    float2 b0 = b[j], b1 = b[j + 1 < b.Length ? j + 1 : 0];
                    if (SegmentsCross(a0, a1, b0, b1) || DistanceSqXZ(a0, b0, b1) <= r2 || DistanceSqXZ(b0, a0, a1) <= r2)
                        return true;
                }
            }
            return RingMath.Inside(b, a[0]) || RingMath.Inside(a, b[0]);
        }

        private static float Cross(float2 o, float2 p, float2 q)
        {
            return (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x);
        }

        /// <summary>Proper crossing of segments p0-p1 and q0-q1 (touching is already caught by the node distance test).</summary>
        private static bool SegmentsCross(float2 p0, float2 p1, float2 q0, float2 q1)
        {
            float d1 = Cross(q0, q1, p0), d2 = Cross(q0, q1, p1), d3 = Cross(p0, p1, q0), d4 = Cross(p0, p1, q1);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        /// <summary>SegmentsCross with the crossing's parameters: the point is p0 + s (p1 - p0) = q0 + t (q1 - q0).</summary>
        private static bool CrossAt(float2 p0, float2 p1, float2 q0, float2 q1, out float s, out float t)
        {
            float d1 = Cross(q0, q1, p0), d2 = Cross(q0, q1, p1), d3 = Cross(p0, p1, q0), d4 = Cross(p0, p1, q1);
            s = t = 0f;
            if (!(((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f))))
                return false;
            s = d1 / (d1 - d2);
            t = d3 / (d3 - d4);
            return true;
        }

        /// <summary>What this lift serves of the ski areas other than its own (<paramref name="runs"/> = the state of each run): the most of the
        /// runs it reaches itself, or whose directly served run it reaches (<paramref name="servedRoot"/>, AssignLinked). Such a lift is not
        /// held for its own closed area (LiftClosedRule.ClosedWith). Power is not read: a lift without power has its own hold. The lists run
        /// per run, but for <paramref name="chords"/>. With one ski area it is always None.</summary>
        public static ElsewhereRuns ServesElsewhere(in Lift lift, int area, List<Chord> chords, List<float3> runTops, List<int> runAreas,
            List<ElsewhereRuns> runs, List<int> servedRoot)
        {
            var most = ElsewhereRuns.None;
            for (int r = 0; r < runTops.Count && most != ElsewhereRuns.OpenLit; r++)
            {
                if (runAreas[r] == area || runs[r] <= most)
                    continue;
                int root = servedRoot[r];
                if (Reaches(runTops[r], in lift, chords, true, out _) ||
                    root >= 0 && root != r && Reaches(runTops[root], in lift, chords, true, out _))
                    most = runs[r];
            }
            return most;
        }

        /// <summary>A new Welcome Sign took the lifts of <paramref name="ofNewSign"/> (per lift). The runs that hang on them follow: served by
        /// those lifts and by no other lift of the city (another area's, or one of no area), directly or downhill, every finished lift read as
        /// powered. Links never cross areas, so the split hill is solved again: a run that would lose its service in the new area stays, and
        /// with it the nearest moved runs its service can come through. No run loses its service. A run already in <paramref name="newArea"/> is not listed. Once per
        /// placed sign: it allocates.</summary>
        public static void FollowNewSign(List<float3> runTops, RunLinks links, List<int> runAreas, int newArea, List<Lift> lifts,
            List<bool> ofNewSign, List<Chord> chords, List<bool> catTracks, List<int> into)
        {
            into.Clear();
            var powered = new List<Lift>(lifts.Count);
            AllPowered(lifts, powered);
            List<int> own = RootsOf(runTops, links, powered, ofNewSign, true, chords, catTracks);
            List<int> others = RootsOf(runTops, links, powered, ofNewSign, false, chords, catTracks);
            for (int r = 0; r < runTops.Count; r++)
            {
                if (runAreas[r] != newArea && own[r] >= 0 && others[r] < 0)
                    into.Add(r);
            }
            if (links == null || links.Count != runTops.Count)
                return;
            List<int> before = ServedRoots(runTops, links, powered, chords, catTracks);
            var areas = new List<int>(runAreas.Count);
            bool dropped = true;
            while (dropped && into.Count > 0)
            {
                areas.Clear();
                areas.AddRange(runAreas);
                for (int i = 0; i < into.Count; i++)
                    areas[into[i]] = newArea;
                List<int> after = ServedRoots(runTops, links.WithAreas(areas), powered, chords, catTracks);
                dropped = into.RemoveAll(r => after[r] < 0) > 0;
                for (int r = 0; r < runTops.Count && !dropped; r++)
                {
                    if (before[r] < 0 || after[r] >= 0)
                        continue;
                    HashSet<int> near = NearestOf(links, r, into);   // a run that stayed was reached through one that moved: that one stays too
                    dropped = into.RemoveAll(near.Contains) > 0;
                }
            }
        }

        /// <summary>The Welcome Sign of some lifts goes. <paramref name="liftArea"/> = per lift the area it belongs to afterwards, -1 = none.
        /// <paramref name="into"/> = per run the area it can move to: the one of the lift that serves it, directly or downhill, every finished
        /// lift read as powered. -1 = no lift of a remaining area serves it. The split hill is solved again: where a run would lose its
        /// service, its linked runs all go to one area, the one with the most directly served runs of them. A run left out would be deleted,
        /// so none is. <paramref name="groups"/> = per run its converted network (-1 = none, null = no networks): its runs go together, with the
        /// first of them a lift serves. NotJudged = the run has no outline yet (a NaN top), or no lift serves it and a run of its own area has
        /// none, which it can hang on. Only the caller can place such a run. Per event: it allocates.</summary>
        public static void AreasWithoutSign(List<float3> runTops, RunLinks links, List<Lift> lifts, List<int> liftArea, List<Chord> chords,
            List<bool> catTracks, List<int> groups, List<int> into)
        {
            into.Clear();
            var some = new List<Lift>(lifts.Count);
            AllPowered(lifts, some);
            for (int l = 0; l < some.Count; l++)
            {
                Lift lift = some[l];
                lift.Complete &= liftArea[l] >= 0;
                some[l] = lift;
            }
            var serving = new List<int>(runTops.Count);
            var roots = new List<int>(runTops.Count);
            AssignLinked(runTops, links, some, chords, serving, new List<float>(), new List<int>(), roots, new List<int>(), catTracks);
            for (int r = 0; r < runTops.Count; r++)
                into.Add(roots[r] >= 0 ? liftArea[serving[roots[r]]] : -1);
            KeepGroups(groups, into);
            KeepSplitServed(runTops, links, some, liftArea, chords, catTracks, groups, roots, into);
            MarkNotJudged(runTops, links, into);
            KeepGroups(groups, into);
        }

        /// <summary>AreasWithoutSign: nothing says yet whether a lift serves this run.</summary>
        public const int NotJudged = -2;

        private static void MarkNotJudged(List<float3> runTops, RunLinks links, List<int> into)
        {
            var open = new HashSet<int>();   // the areas with a run that has no outline yet
            for (int r = 0; r < into.Count; r++)
            {
                if (!math.all(math.isfinite(runTops[r])))
                    open.Add(links.AreaOf(r));
            }
            for (int r = 0; r < into.Count; r++)
            {
                if (into[r] < 0 && open.Contains(links.AreaOf(r)))
                    into[r] = NotJudged;
            }
        }

        /// <summary>The runs of one converted network go where its first run with an area goes.</summary>
        private static void KeepGroups(List<int> groups, List<int> into)
        {
            if (groups == null)
                return;
            var area = new Dictionary<int, int>();
            for (int r = 0; r < into.Count; r++)
            {
                if (groups[r] >= 0 && into[r] >= 0 && !area.ContainsKey(groups[r]))
                    area.Add(groups[r], into[r]);
            }
            for (int r = 0; r < into.Count; r++)
            {
                if (groups[r] >= 0 && area.TryGetValue(groups[r], out int a))
                    into[r] = a;
            }
        }

        /// <summary>AreasWithoutSign's second look: the linked runs of one that the split cuts from its lift go to one area.</summary>
        private static void KeepSplitServed(List<float3> runTops, RunLinks links, List<Lift> lifts, List<int> liftArea, List<Chord> chords,
            List<bool> catTracks, List<int> groups, List<int> roots, List<int> into)
        {
            int areaCount = 1;
            for (int l = 0; l < liftArea.Count; l++)
                areaCount = math.max(areaCount, liftArea[l] + 1);
            // The links that stay: both runs of one sign now and of one sign afterwards
            var split = new List<int>(into.Count);
            for (int r = 0; r < into.Count; r++)
                split.Add(into[r] >= 0 && links.AreaOf(r) >= 0 ? links.AreaOf(r) * areaCount + into[r] : -1);
            List<int> after = ServedRoots(runTops, links.WithAreas(split), lifts, chords, catTracks);
            var done = new HashSet<int>();
            for (int r = 0; r < into.Count; r++)
            {
                if (into[r] < 0 || roots[r] < 0 || after[r] >= 0 || done.Contains(r))
                    continue;
                HashSet<int> hill = LinkedTo(links, r, groups);
                done.UnionWith(hill);
                var direct = new int[areaCount];
                int best = into[r];
                for (int m = 0; m < into.Count; m++)
                {
                    if (into[m] >= 0 && roots[m] == m && hill.Contains(m))
                        direct[into[m]]++;
                }
                for (int a = 0; a < areaCount; a++)
                {
                    if (direct[a] > direct[best])
                        best = a;
                }
                for (int m = 0; m < into.Count; m++)
                {
                    if (into[m] >= 0 && hill.Contains(m))
                        into[m] = best;
                }
            }
        }

        /// <summary>The runs of <paramref name="moved"/> the fewest links away from <paramref name="run"/>. Empty when none is linked to it.</summary>
        private static HashSet<int> NearestOf(RunLinks links, int run, List<int> moved)
        {
            var seen = new HashSet<int> { run };
            var ring = new List<int> { run };
            var near = new HashSet<int>();
            while (ring.Count > 0 && near.Count == 0)
            {
                var next = new List<int>();
                for (int i = 0; i < ring.Count; i++)
                {
                    links.NeighboursOf(ring[i], out int first, out int count);
                    for (int k = first; k < first + count; k++)
                    {
                        int m = links.Neighbour(k);
                        if (!seen.Add(m))
                            continue;
                        next.Add(m);
                        if (moved.Contains(m))
                            near.Add(m);
                    }
                }
                ring = next;
            }
            return near;
        }

        /// <summary>Every run linked to <paramref name="run"/>, over any number of links and converted networks, itself included.</summary>
        private static HashSet<int> LinkedTo(RunLinks links, int run, List<int> groups)
        {
            var hill = new HashSet<int> { run };
            var open = new List<int> { run };
            for (int head = 0; head < open.Count; head++)
            {
                int group = groups != null ? groups[open[head]] : -1;
                for (int m = 0; group >= 0 && m < groups.Count; m++)
                {
                    if (groups[m] == group && hill.Add(m))
                        open.Add(m);
                }
                links.NeighboursOf(open[head], out int first, out int count);
                for (int k = first; k < first + count; k++)
                {
                    if (hill.Add(links.Neighbour(k)))
                        open.Add(links.Neighbour(k));
                }
            }
            return hill;
        }

        /// <summary>AssignLinked's served roots with only the lifts whose <paramref name="mask"/> value is <paramref name="want"/>.</summary>
        private static List<int> RootsOf(List<float3> runTops, RunLinks links, List<Lift> lifts, List<bool> mask, bool want,
            List<Chord> chords, List<bool> catTracks)
        {
            var some = new List<Lift>(lifts);
            for (int l = 0; l < some.Count; l++)
            {
                Lift lift = some[l];
                lift.Complete &= mask[l] == want;
                some[l] = lift;
            }
            return ServedRoots(runTops, links, some, chords, catTracks);
        }

        /// <summary>AssignLinked's served roots alone.</summary>
        private static List<int> ServedRoots(List<float3> runTops, RunLinks links, List<Lift> lifts, List<Chord> chords, List<bool> catTracks)
        {
            var roots = new List<int>(runTops.Count);
            AssignLinked(runTops, links, lifts, chords, new List<int>(), new List<float>(), new List<int>(), roots, new List<int>(), catTracks);
            return roots;
        }

        /// <summary>The served rule with downhill run-to-run links. The attraction and stats paths both call it, so they cannot disagree.
        /// It runs <c>Assign</c> first (servingLift / servingDistanceM / servedCount stay DIRECT). Then a work-list pass runs over
        /// <paramref name="links"/> (Build it first. A graph of another size is ignored). Every served run carries a CAP: the highest a
        /// skier on it can get (+inf for a directly served run: its whole outline). Through a contact (ContactAt):
        /// - From a plain run R, the contact is usable when its height on R is at most R's cap. From a cat track T
        ///   (<paramref name="catTracks"/>, null = none), it is usable at a node of T the skiers reach.
        /// - The skier enters at p = min(height on the source, height on the target). The target's cap is min(source cap, p +
        ///   ClimbToleranceM), so a cap never grows along a chain (no 3 m ratchet per hop).
        /// - A plain run is served by the contact only when BelowJunction(p, its lowest, its highest node y) holds (a real part of it lies
        ///   below). A cat track is served by any contact with a track node no higher than the cap (the place's node or an end of its
        ///   edge). A cat track's skiers reach every node joined to an entry through nodes no higher than that entry's cap (either way
        ///   along it, and across its ribbon: RunLinks.EnsureWalk). A directly served track is entered at its top node with cap +inf.
        /// servedRoot = the directly served run of the chain that first reached it. servedVia = the run it was first reached through
        /// (breadth-first from the directly served runs in index order). For an unserved run both are -1. Without heights (flat) every
        /// contact is usable and every linked run passes, i.e. the old link rule. Output lists are cleared and filled. Allocation-free once
        /// grown. A mask shorter than the run count reads false for the missing indices. Details: EngineNotes/LiftServedRule.md, "Near
        /// AssignLinked".</summary>
        public static void AssignLinked(List<float3> runTops, RunLinks links, List<Lift> lifts, List<Chord> chords,
            List<int> servingLift, List<float> servingDistanceM, List<int> servedCount,
            List<int> servedRoot, List<int> servedVia, List<bool> catTracks = null)
        {
            Assign(runTops, lifts, chords, servingLift, servingDistanceM, servedCount);
            int n = runTops.Count;
            servedRoot.Clear();
            servedVia.Clear();
            for (int r = 0; r < n; r++)
            {
                servedVia.Add(-1);
                servedRoot.Add(servingLift[r] >= 0 ? r : -1);
            }
            if (links == null || links.Count != n)
                return;
            List<int> queue = links.Queue;
            List<bool> queued = links.Queued, dirty = links.Dirty;
            List<float> cap = links.Cap, entryCap = links.EntryCap, nodeCap = links.NodeCap;
            queue.Clear();
            queued.Clear();
            dirty.Clear();
            cap.Clear();
            entryCap.Clear();
            nodeCap.Clear();
            int nodes = links.NodeStart(n);
            for (int g = 0; g < nodes; g++)
            {
                entryCap.Add(float.NegativeInfinity);
                nodeCap.Add(float.NegativeInfinity);
            }
            for (int r = 0; r < n; r++)
            {
                bool direct = servingLift[r] >= 0;
                cap.Add(direct ? float.PositiveInfinity : float.NegativeInfinity);
                queued.Add(direct);
                dirty.Add(false);
                if (!direct)
                    continue;
                queue.Add(r);
                if (IsTrack(catTracks, r) && links.NodeCount(r) > 0)
                {
                    entryCap[links.NodeStart(r) + links.TopNode(r)] = float.PositiveInfinity;
                    dirty[r] = true;
                }
            }
            for (int head = 0; head < queue.Count; head++)
            {
                int r = queue[head];
                queued[r] = false;
                bool track = IsTrack(catTracks, r);
                if (track && dirty[r])
                {
                    dirty[r] = false;
                    Walk(links, r);
                }
                int g0 = links.NodeStart(r);
                links.NeighboursOf(r, out int first, out int count);
                for (int k = 0; k < count; k++)
                {
                    int slot = first + k, m = links.Neighbour(slot);
                    bool mTrack = IsTrack(catTracks, m);
                    float2 range = links.YRange(m);
                    links.ContactsOf(slot, out int c0, out int cn);
                    for (int c = c0; c < c0 + cn; c++)
                    {
                        Contact ct = links.ContactAt(c);
                        // The highest a skier at the place gets. For a plain run, that is the run's cap. On a track, it is the best cap of
                        // a reached node (the place's node or an end of its edge) that is no lower than the place
                        float skier = cap[r];
                        if (track)
                        {
                            skier = PlaceCap(nodeCap, g0 + ct.FromNode, ct.FromY);
                            if (ct.FromNode2 >= 0)
                                skier = math.max(skier, PlaceCap(nodeCap, g0 + ct.FromNode2, ct.FromY));
                        }
                        if (!(ct.FromY <= skier))
                            continue;   // the skiers do not reach this contact on the source
                        float p = math.min(ct.FromY, ct.ToY);
                        float next = math.min(skier, p + ClimbToleranceM);
                        bool changed;
                        if (mTrack)
                        {
                            // Onto the track at the place's node, or at either end of its edge no higher than the cap. The place lies
                            // between the two ends' heights, so the lower end qualifies whenever the place does
                            changed = Enter(links, entryCap, m, ct.ToNode, next);
                            if (ct.ToNode2 >= 0)
                                changed |= Enter(links, entryCap, m, ct.ToNode2, next);
                            if (changed)
                                dirty[m] = true;
                        }
                        else
                        {
                            changed = next > cap[m] && BelowJunction(p, range.x, range.y);
                            if (changed)
                                cap[m] = next;
                        }
                        if (!changed)
                            continue;
                        if (servedRoot[m] < 0)
                        {
                            servedRoot[m] = servedRoot[r];
                            servedVia[m] = r;
                        }
                        if (!queued[m])
                        {
                            queued[m] = true;
                            queue.Add(m);
                        }
                    }
                }
            }
        }

        /// <summary>Reached track node g's cap when a place at height y is no higher than it, else -inf.</summary>
        private static float PlaceCap(List<float> nodeCap, int g, float y)
        {
            float c = nodeCap[g];
            return y <= c ? c : float.NegativeInfinity;
        }

        /// <summary>Records an entry at track m's node k with cap c when the node is no higher than c and c beats its last entry.</summary>
        private static bool Enter(RunLinks links, List<float> entryCap, int m, int k, float c)
        {
            int g = links.NodeStart(m) + k;
            if (!(c > entryCap[g]) || !(links.NodeY(m, k) <= c))
                return false;
            entryCap[g] = c;
            return true;
        }

        private static bool IsTrack(List<bool> catTracks, int r)
        {
            return catTracks != null && r < catTracks.Count && catTracks[r];
        }

        /// <summary>Cat track <paramref name="run"/>'s reached nodes from its entries (EntryCap): entries in descending cap order, each
        /// flooding its walk graph through nodes no higher than its cap. NodeCap = the cap a node was first reached with (the highest, by
        /// the order), -inf when unreached. A node reached from a higher cap is never re-flooded by a lower one. What the lower cap reaches
        /// from there lies inside the higher cap's flood.</summary>
        private static void Walk(RunLinks links, int run)
        {
            links.EnsureWalk(run);
            int g0 = links.NodeStart(run), m = links.NodeCount(run);
            List<float> entryCap = links.EntryCap, nodeCap = links.NodeCap;
            List<int> flood = links.Flood;
            for (int k = 0; k < m; k++)
                nodeCap[g0 + k] = float.NegativeInfinity;
            while (true)
            {
                int start = -1;
                float c = float.NegativeInfinity;
                for (int k = 0; k < m; k++)
                {
                    if (nodeCap[g0 + k] == float.NegativeInfinity && entryCap[g0 + k] > c && links.NodeY(run, k) <= entryCap[g0 + k])
                    {
                        c = entryCap[g0 + k];
                        start = k;
                    }
                }
                if (start < 0)
                    return;
                flood.Clear();
                flood.Add(start);
                nodeCap[g0 + start] = c;
                for (int h = 0; h < flood.Count; h++)
                {
                    links.WalkOf(run, flood[h], out int first, out int count);
                    for (int e = first; e < first + count; e++)
                    {
                        int v = links.WalkAt(e);
                        if (nodeCap[g0 + v] != float.NegativeInfinity || !(links.NodeY(run, v) <= c))
                            continue;
                        nodeCap[g0 + v] = c;
                        flood.Add(v);
                    }
                }
            }
        }
    }

    /// <summary>One ski area's "closed" state with its hysteresis. A plain value the caller keeps per area.</summary>
    public struct AreaClosedState
    {
        public bool Known;          // the area has been observed (settled) at least once
        public bool Closed;         // the published state: the area has no open run, held for LiftClosedRule.HoldFrames
        public bool Pending;        // the observed state differs from Closed and has kept differing since PendingSince
        public uint PendingSince;   // the sim frame of the first observation of the differing state
    }

    /// <summary>What the player's Close did to one lift (LiftClosedRule.StepPlayerClose). A plain value the caller keeps per lift.</summary>
    public struct PlayerCloseState
    {
        public bool Known;          // the lift has been observed at least once
        public bool InHours;        // the last observation lay in the lift hours of a season day
        public bool Shut, Ran;      // in this lift day: closed at an observation, open for LiftClosedRule.HoldFrames in the lift hours
        public uint OpenSince;      // the sim frame since which it is open in the lift hours without a break
        public bool WholeDay;       // closed through one whole lift day and not Ran since: it counts for nothing
        public bool Low;            // while the player has it closed, the lift costs the held share (once its last rider is off)
    }

    /// <summary>The "closed" signal of a lift: its ski area has no open run. This is the state SkiLiftChargeSystem bills "at 25 %: no open
    /// run in its ski area" (SkiMoneyRules.LiftAreaRunOpen). It feeds LiftServedRule.Carries' closed flag (ChairPinSystem.IsLoopClosed,
    /// TramShuttleSystem.IsClosed, the [state] lines). A lift with no ski area is never closed. Hysteresis: the published state flips only
    /// when the observed area state has held for HoldFrames sim frames (one game hour). So a run that thaws for a minute does not start and
    /// stop the chairs. The clock is the sim frame index that the charge system already reads (SimulationSystem.frameIndex, 262,144 per
    /// game day: SkiMoneyRules.TicksPerDay). It is observed at each charge snapshot (a pass every 1,024 frames at most). So a flip lands
    /// between HoldFrames and HoldFrames + 1,024 frames after the area changed. The first settled observation after a load is taken at
    /// once. Pure, with no allocation.</summary>
    public static class LiftClosedRule
    {
        /// <summary>One game hour in sim frames: 262,144 / 24 = 10,922.67, rounded up.</summary>
        public const uint HoldFrames = 10923u;

        /// <summary>Feed one observation: <paramref name="areaOpen"/> is true when the area has an open run. <paramref name="nowFrame"/> is
        /// the sim frame (wrap-safe). Returns the published closed state.</summary>
        public static bool Step(ref AreaClosedState s, bool areaOpen, uint nowFrame)
        {
            bool observedClosed = !areaOpen;
            if (!s.Known)
            {
                s.Known = true;
                s.Closed = observedClosed;
                s.Pending = false;
                return s.Closed;
            }
            if (observedClosed == s.Closed)
            {
                s.Pending = false;
                return s.Closed;
            }
            if (!s.Pending)
            {
                s.Pending = true;
                s.PendingSince = nowFrame;
            }
            if (unchecked(nowFrame - s.PendingSince) >= HoldFrames)
            {
                s.Closed = observedClosed;
                s.Pending = false;
            }
            return s.Closed;
        }

        /// <summary>The lift's closed flag. It is never set for a lift with no ski area (<paramref name="linked"/> false). Otherwise it is
        /// the area's published state.</summary>
        public static bool ClosedFor(bool linked, in AreaClosedState s)
        {
            return linked && s.Known && s.Closed;
        }

        /// <summary>The area's closed flag for one lift: a lift that serves an open run of another area (<paramref name="elsewhere"/>,
        /// LiftServedRule.ServesElsewhere) runs on. <paramref name="s"/> is that lift's own state, default for a lift that has served
        /// none since its area closed. It opens at once at the first such run; after that the area's hysteresis holds (Step). Without another
        /// area the answer is <paramref name="areaClosed"/> and the state stays default. While the other area is held for its ratings
        /// (Unknown) nothing is observed: a lift with a state, or closed before (<paramref name="wasClosed"/>), stays as it is; any other one
        /// is not known to be closed (<paramref name="known"/> false).</summary>
        public static bool ClosedWith(bool areaClosed, ElsewhereRuns elsewhere, bool wasClosed, ref AreaClosedState s, uint nowFrame, out bool known)
        {
            known = true;
            if (!areaClosed)
            {
                s = default;
                return false;
            }
            if (elsewhere == ElsewhereRuns.Unknown)
            {
                known = s.Known || wasClosed;
                return s.Known ? s.Closed : wasClosed;
            }
            bool serves = elsewhere >= ElsewhereRuns.Open;
            return !serves && !s.Known || Step(ref s, serves, nowFrame);
        }

        /// <summary>The lift has a night session: its own area's (<paramref name="areaNight"/>), or the one of another area whose lit open run it
        /// serves. It then closes at 22:00 (SkiDayRules.CloseHourOf).</summary>
        public static bool NightOf(bool areaNight, ElsewhereRuns elsewhere) => areaNight || elsewhere == ElsewhereRuns.OpenLit;

        /// <summary>A Shuttle type (the tram) is exempt from the no-open-run hold, since trams keep running in summer as sightseeing. Loop
        /// types (chairlifts, gondolas) and untyped rows (null) keep it.</summary>
        public static bool HoldsWhenClosed(LiftTypeDef type)
        {
            return type == null || type.Mover != MoverKind.Shuttle;
        }

        /// <summary>The lift's closed flag after the exemption: the area's published closed state, never for a Shuttle type.
        /// SkiLiftChargeSystem stores it in LiftCharge.Closed and the closed pair set (TramShuttleSystem.IsClosed,
        /// ChairPinSystem.IsLoopClosed, the hub), so the held reason "closed" never names a tram.</summary>
        public static bool ClosedForLift(bool areaClosed, LiftTypeDef type)
        {
            return areaClosed && HoldsWhenClosed(type);
        }

        /// <summary>ClosedForLift with the tram's summer intake: a Shuttle runs off-season only while it can take riders, that is while a
        /// summer lodge stands (SkiLiftSpreadRules.SummerLodge, <paramref name="sightseeingIntake"/>: the sightseers come from
        /// there; the off-season keeps that lodge open, OffSeasonRules.CloseActionOf). A tram with no such lodge would turn empty all
        /// summer: it holds like a chairlift (and bills the held share). Loop types ignore the intake.</summary>
        public static bool ClosedForLift(bool areaClosed, LiftTypeDef type, bool sightseeingIntake)
        {
            return areaClosed && (HoldsWhenClosed(type) || !sightseeingIntake);
        }

        /// <summary>A complete lift that has had no power for at least SkiCustodyRules.PowerDebounceFrames (the custody's power-cut
        /// debounce, about 11 game minutes) cannot run: it takes no new line, its line leaves (SkiRiderSystem), and it bills the held share
        /// (SkiMoneyRules.LiftChargeBillingOf). A shorter blip changes nothing.</summary>
        public static bool NoPowerHeld(bool complete, bool powered, uint unpoweredFrames)
        {
            return complete && !powered && unpoweredFrames >= NoPowerHoldFrames;
        }

        /// <summary>The no-power hold debounce (sim frames): SkiCustodyRules.PowerDebounceFrames, kept here so the hosts without the custody
        /// rules compile this file (LiftBatch checks the two agree).</summary>
        public const uint NoPowerHoldFrames = 2048;

        /// <summary>The player's Close lift holds the lift, for the bill: closed (<paramref name="playerClosed"/>) and its last rider off
        /// (<paramref name="occupied"/> = SkiRiderSystem.OccupiedLift, the loop gate's own input: until then it runs and bills as before). A
        /// closed lift without power (<paramref name="noPowerHeld"/>) stands whoever sits on it.</summary>
        public static bool PlayerHeld(bool complete, bool playerClosed, bool occupied, bool noPowerHeld)
        {
            return complete && playerClosed && (!occupied || noPowerHeld);
        }

        /// <summary>One observation of the player's Close, once per charge snapshot. <paramref name="season"/>: the lift has lift days now (its
        /// area is not held for the season); <paramref name="offSeason"/>: its area is held and out of its season dates;
        /// <paramref name="inHours"/>: inside its lift hours; <paramref name="storm"/>: a storm holds it.
        /// Both states end once the lift is open for HoldFrames in the lift hours. A shorter opening changes nothing.
        /// WholeDay starts when a lift day ends in which it was closed and did not run that long. It is never on in the off-season.
        /// Low starts with a Close in the lift hours, or without a season. At the end of a lift day it is WholeDay. At night and in a storm it
        /// stays as it was, so a lift that would stand anyway is not made cheaper by a click, and one closed all summer stays cheap in its first
        /// night. The first observation (a load, a new lift) takes <paramref name="playerClosed"/>.</summary>
        public static void StepPlayerClose(ref PlayerCloseState s, bool playerClosed, bool season, bool offSeason, bool inHours, bool storm, uint now)
        {
            bool was = s.InHours, first = !s.Known;
            s.Known = true;
            s.InHours = season && inHours;
            if (first || playerClosed || !inHours)   // not s.InHours: with every lift closed the area can be held for want of a served trail
                s.OpenSince = now;
            if (first)
            {
                s.WholeDay = playerClosed && season && !offSeason;
                s.Low = playerClosed;
                s.Shut = s.InHours && playerClosed;
                s.Ran = s.InHours && !playerClosed;
                return;
            }
            if (unchecked(now - s.OpenSince) >= HoldFrames)
            {
                s.Ran = true;
                s.WholeDay = s.Low = false;
            }
            if (s.InHours)
                s.Shut |= playerClosed;
            else
            {
                if (was && season)   // a lift day ended
                    s.Low = s.WholeDay |= s.Shut && !s.Ran;
                s.Shut = s.Ran = false;
            }
            if (playerClosed && (!season || (inHours && !storm)))
                s.Low = true;
            if (offSeason)
                s.WholeDay = false;
        }

        /// <summary>The billing's area state: a lift bills NoOpenRun only while its area has no counted
        /// run AND the lift is held for it (<paramref name="liftHeld"/> = ClosedForLift: the season hold). A lift that runs without a counted
        /// run bills in full: the tram for summer sightseeing, and a Loop lift until the published closed state follows the
        /// run count (LiftClosedRule.Step, at most HoldFrames). The night hold (LiftHoursRules.OutOfHours) is no input: within a season day
        /// a lift bills in full by night too.</summary>
        public static bool AreaOpenForBilling(bool areaRunOpen, bool liftHeld)
        {
            return areaRunOpen || !liftHeld;
        }

        /// <summary>The share of the full rate a held lift bills while its area has no counted run or the player closed it:
        /// SkiMoneyRules.LiftClosedShare (10 %) for every type. A running tram bills in full (AreaOpenForBilling). The type
        /// argument stays for the callers.</summary>
        public static float NoOpenRunShare(LiftTypeDef type)
        {
            return SkiMoneyRules.LiftClosedShare;
        }
    }
}
