// r29 objectactions (contract 94, DECISIONS 821): the hub's Closed check writes the trail's FlagClosed. TrailSystem.RequestClosed queues
// RequestFeatures(trail, KeepKind, FlagClosed, TrailRules.ClosedBits(closed)); TrailSystem.SetFeatures takes TrailRules.FeatureRequestMask of the
// mask and writes SkiTrail.WithFlags(mask, bits) (plus the unpark bit, which a Close never triggers: the kind stays). These cases replay that
// arithmetic on the real SkiTrail type (SkiTrail.cs, linked against SaveBatch's engine shims) and its save codec. Cases:
// - TB-CL1 set: FlagClosed goes on, PlayerClosed reads it, every other bit and field stays (all 32 bits on except the Close, and all off)
// - TB-CL2 clear: FlagClosed goes off, nothing else moves; set then clear is the identity; a second set is a no-op
// - TB-CL3 the bit survives the save round trip (Serialize / Deserialize, 31 bytes, the layout v1 of SaveBatch SL-TR2), set and clear
// - TB-CL4 the mask: the Close request carries no band pin and no park bit, and FeatureRequestMask strips those two from any mask
// - TB-CL5 the saved bit is the one the readers test: FlagClosed = 1 << 1 = HazardRules.FlagPlayerClosed (the routing's mirror), and a
//          closed flag word reads ShowsClosed in season (the ropes), whatever the snow bit says

using System;
using System.Collections.Generic;
using System.IO;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>Colossal BinaryWriter's encoding for the shim IWriter (as SaveBatch's ByteWriter): little-endian, Entity as its index.</summary>
        private sealed class ClosedWriter : IWriter
        {
            public readonly List<byte> Bytes = new List<byte>();
            public void Write(byte v) { Bytes.Add(v); }
            public void Write(int v) { for (int i = 0; i < 4; i++) Bytes.Add((byte)(v >> (8 * i))); }
            public void Write(long v) { for (int i = 0; i < 8; i++) Bytes.Add((byte)(v >> (8 * i))); }
            public void Write(double v) { Write(BitConverter.DoubleToInt64Bits(v)); }
            public void Write(Entity v) { Write(v.Index); }
        }

        private sealed class ClosedReader : IReader
        {
            private readonly List<byte> m_Bytes;
            private int m_Pos;
            public ClosedReader(List<byte> bytes) { m_Bytes = bytes; }
            private byte Next()
            {
                if (m_Pos >= m_Bytes.Count)
                    throw new EndOfStreamException("read past the block (" + m_Bytes.Count + " bytes)");
                return m_Bytes[m_Pos++];
            }
            public void Read(out byte v) { v = Next(); }
            public void Read(out int v) { v = 0; for (int i = 0; i < 4; i++) v |= Next() << (8 * i); }
            public void Read(out long v) { v = 0; for (int i = 0; i < 8; i++) v |= (long)Next() << (8 * i); }
            public void Read(out double v) { Read(out long b); v = BitConverter.Int64BitsToDouble(b); }
            public void Read(out Entity v) { Read(out int i); v = i < 0 ? Entity.Null : new Entity { Index = i, Version = 1 }; }
        }

        /// <summary>What TrailSystem.SetFeatures writes for a Close request on <paramref name="t"/> (a Close keeps the kind, so no unpark).</summary>
        private static SkiTrail ApplyClose(SkiTrail t, bool closed)
        {
            int mask = TrailRules.FeatureRequestMask(TrailRules.FlagClosed);
            int bits = TrailRules.ClosedBits(closed);
            return t.WithFlags(mask, bits & ~TrailRules.FlagPark);
        }

        private static SkiTrail ClosedRoundTrip(SkiTrail v, out int bytes)
        {
            var w = new ClosedWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var back = new SkiTrail();
            back.Deserialize(new ClosedReader(w.Bytes));
            return back;
        }

        private static bool SameTrail(SkiTrail a, SkiTrail b) =>
            a.m_Kind == b.m_Kind && a.m_Rating == b.m_Rating && a.m_Flags == b.m_Flags && a.m_StepCm == b.m_StepCm && a.m_Source.Index == b.m_Source.Index &&
            a.m_Link.Index == b.m_Link.Index && a.m_Paid == b.m_Paid && a.m_Created == b.m_Created && a.m_Spare == b.m_Spare;

        private static SkiTrail ClosedSample(int flags) => new SkiTrail
        {
            m_Kind = TrailRules.TrailGroomed,
            m_Rating = 2,
            m_Flags = flags,
            m_StepCm = 1000,
            m_Source = new Entity { Index = 4242, Version = 1 },
            m_Link = new Entity { Index = 77, Version = 1 },
            m_Paid = 123450,
            m_Created = 4567,
            m_Spare = 0x5A5A1234,
            m_Version = SkiTrail.CurrentVersion,
        };

        private static void ClosedTests()
        {
            int cl = TrailRules.FlagClosed;
            foreach (int start in new[] { 0, ~cl, TrailRules.FlagOpen | TrailRules.FlagSnowmaking | TrailRules.FlagPark | TrailRules.FlagBandPinned })
            {
                SkiTrail src = ClosedSample(start);
                string at = $" (flags 0x{start:X})";

                // TB-CL1 set
                SkiTrail on = ApplyClose(src, true);
                Check(TrailRules.PlayerClosed(on.m_Flags) && !TrailRules.PlayerClosed(src.m_Flags), "TB-CL1", "Close did not set FlagClosed" + at);
                Check((on.m_Flags & ~cl) == (src.m_Flags & ~cl), "TB-CL1", $"Close moved another bit: 0x{src.m_Flags:X} -> 0x{on.m_Flags:X}" + at);
                Check(SameTrail(on.WithFlags(cl, src.m_Flags), src), "TB-CL1", "Close changed a field other than m_Flags" + at);

                // TB-CL2 clear, identity, idempotence
                SkiTrail off = ApplyClose(on, false);
                Check(!TrailRules.PlayerClosed(off.m_Flags) && SameTrail(off, src), "TB-CL2", "set then clear is not the start value" + at);
                Check(SameTrail(ApplyClose(on, true), on), "TB-CL2", "a second Close changed the value" + at);
                Check((ApplyClose(ClosedSample(start | cl), false).m_Flags) == (start & ~cl), "TB-CL2", "clear moved another bit" + at);

                // TB-CL3 the save round trip
                SkiTrail onBack = ClosedRoundTrip(on, out int bytes);
                Check(bytes == 31, "TB-CL3", "SkiTrail wrote " + bytes + " bytes, want 31 (layout v1)");
                Check(SameTrail(onBack, on) && TrailRules.PlayerClosed(onBack.m_Flags), "TB-CL3", "a closed trail did not come back closed" + at);
                SkiTrail offBack = ClosedRoundTrip(ApplyClose(onBack, false), out _);
                Check(SameTrail(offBack, src) && !TrailRules.PlayerClosed(offBack.m_Flags), "TB-CL3", "a reopened trail did not come back open" + at);
            }

            // TB-CL4 the mask
            Check(TrailRules.FeatureRequestMask(cl) == cl, "TB-CL4", "the Close mask is not FlagClosed alone");
            Check(TrailRules.FeatureRequestMask(-1) == ~(TrailRules.FlagBandPinned | TrailRules.FlagPark), "TB-CL4",
                "FeatureRequestMask does not strip exactly the band pin and the park bit");
            Check(TrailRules.ClosedBits(true) == cl && TrailRules.ClosedBits(false) == 0, "TB-CL4", "ClosedBits is not FlagClosed / 0");

            // TB-CL5 the readers' bit
            Check(cl == 1 << 1 && cl == HazardRules.FlagPlayerClosed, "TB-CL5", "FlagClosed is not bit 1, the bit HazardRules reads");
            Check(!HazardRules.TakesSkiers(ApplyClose(ClosedSample(TrailRules.FlagOpen), true).m_Flags, false, HazardReason.None), "TB-CL5",
                "a closed trail still takes skiers (HazardRules.TakesSkiers)");
            Check(TrailSignRules.ShowsClosed(ApplyClose(ClosedSample(TrailRules.FlagOpen), true).m_Flags, false, true) &&
                  !TrailSignRules.ShowsClosed(ClosedSample(TrailRules.FlagOpen).m_Flags, false, true), "TB-CL5",
                "the ropes do not follow the Close in season (TrailSignRules.ShowsClosed)");

            ClosedFreeTests();
        }

        /// <summary>What TrailSystem.SetFeatures charges and writes for a request on <paramref name="t"/> (kind kept, the given mask and bits),
        /// with today's fee <paramref name="fee"/> and the park features' paid sum <paramref name="featPaid"/>: the same call, the same inputs.</summary>
        private static int FeaturesMoney(SkiTrail t, int mask, int bits, int oldFee, int fee, int featPaid, out int newPaid, out SkiTrail written,
                                         byte paidSteps = 0)
        {
            int m = TrailRules.FeatureRequestMask(mask);
            int f2 = (t.m_Flags & ~m) | (bits & m);
            int geo = Math.Max(0, t.m_Paid - Math.Max(0, featPaid));   // TerrainParkRules.GeometryPaid
            Check(geo == TerrainParkRules.GeometryPaid(t.m_Paid, featPaid), "TB-CL6", "the replay's geometry share is not TerrainParkRules.GeometryPaid");
            int charge = TrailRules.FeaturesCharge(t.m_Kind, t.m_Flags, t.m_Kind, f2, t.m_Paid, geo, featPaid, oldFee, fee, paidSteps, out newPaid);
            written = t.WithFlags(m, bits & ~TrailRules.FlagPark).WithPaid(newPaid);
            return charge;
        }

        // r33 (in-game, main a562bbd3): closing Lower Chickadee logged "flags 0x18C -> 0x18E, fee now 19920, charged 60 (m_Paid 19860 -> 19920)":
        // SetFeatures charged EditCharge(m_Paid, fee), the lag of a converted run's m_Paid behind today's fee. The Close is promised free.
        // - TB-CL6 a trail whose m_Paid lags its fee: Close charges 0 and leaves m_Paid; Reopen too; the undo step books 0 both ways; the old
        //          arithmetic (EditCharge) is what charged the 60
        // - TB-CL7 the other fee-neutral request, Signs on / off (promised free in SkiResortHubUISystem.Trails.cs): 0, m_Paid kept; a park trail's
        //          m_Paid (geometry + features) kept exactly
        // - TB-CL8 a request that changes the fee still pays the full catch-up (snowmaking on: fee minus m_Paid), and FeeNeutral reads only
        //          the fee's inputs (kind, snowmaking, lights; a natural trail's snow bits are not)
        private static void ClosedFreeTests()
        {
            const int paid = 19860, fee = 19920, flags = 0x18C;   // the game's numbers: open, band pinned, lights, snowmaking
            SkiTrail lag = ClosedSample(flags).WithPaid(paid);
            Check(TrailRules.EditCharge(paid, fee, out int oldPaid) == 60 && oldPaid == fee, "TB-CL6", "the premise: EditCharge on the lag is not 60");

            int c1 = FeaturesMoney(lag, TrailRules.FlagClosed, TrailRules.ClosedBits(true), fee, fee, 0, out int p1, out SkiTrail closed);
            Check(c1 == 0 && p1 == paid && closed.m_Paid == paid, "TB-CL6", $"Close on a lagging trail charged {c1}, m_Paid {paid} -> {p1} (want 0, {paid})");
            Check(closed.m_Flags == 0x18E && TrailRules.PlayerClosed(closed.m_Flags), "TB-CL6", $"Close wrote flags 0x{closed.m_Flags:X} (want 0x18E)");
            int c2 = FeaturesMoney(closed, TrailRules.FlagClosed, TrailRules.ClosedBits(false), fee, fee, 0, out int p2, out SkiTrail reopened);
            Check(c2 == 0 && p2 == paid && SameTrail(reopened, lag), "TB-CL6", $"Reopen charged {c2}, m_Paid {paid} -> {p2}, or did not restore the trail");
            int charged = TrailRules.ChargedForCost(c1);
            Check(charged == 0 && TrailRules.StepMoney(charged) == 0 && TrailRules.UndoMoney(charged) == 0, "TB-CL6",
                "the Close's undo step books money (Charged " + charged + ")");

            int c3 = FeaturesMoney(lag, TrailRules.FlagSignsOff, TrailRules.FlagSignsOff, fee, fee, 0, out int p3, out _);
            int c4 = FeaturesMoney(lag.WithFlags(TrailRules.FlagSignsOff, TrailRules.FlagSignsOff), TrailRules.FlagSignsOff, 0, fee, fee, 0, out int p4, out _);
            Check(c3 == 0 && c4 == 0 && p3 == paid && p4 == paid, "TB-CL7", $"Signs off / on on a lagging trail charged {c3} / {c4}, m_Paid {p3} / {p4}");
            SkiTrail park = ClosedSample(TrailRules.FlagOpen | TrailRules.FlagPark).WithPaid(15000);
            int c5 = FeaturesMoney(park, TrailRules.FlagClosed, TrailRules.ClosedBits(true), 30000, 30000, 4000, out int p5, out _);
            Check(c5 == 0 && p5 == 15000, "TB-CL7", $"Close on a lagging park trail charged {c5}, m_Paid 15000 -> {p5}");

            SkiTrail plain = ClosedSample(TrailRules.FlagOpen).WithPaid(paid);
            int c6 = FeaturesMoney(plain, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, fee, 25000, 0, out int p6, out _);
            Check(c6 == 25000 - paid && p6 == 25000, "TB-CL8", $"Snowmaking on charged {c6}, m_Paid -> {p6} (want {25000 - paid}, 25000)");
            int c7 = FeaturesMoney(park, TrailRules.FlagLights, TrailRules.FlagLights, 25000, 30000, 4000, out int p7, out _);
            Check(c7 == 30000 - 11000 && p7 == 30000 + 4000, "TB-CL8", $"Lights on a park trail charged {c7}, m_Paid -> {p7} (want 19000, 34000)");
            Check(TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailGroomed, TrailRules.FlagClosed | TrailRules.FlagSignsOff | TrailRules.FlagTwoWay |
                                        TrailRules.GroomingPlanMask | TrailRules.FlagOpen) &&
                  TrailRules.FeeNeutral(TrailRules.TrailNatural, 0, TrailRules.TrailNatural, TrailRules.FlagSnowmaking) &&
                  !TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) &&
                  !TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailGroomed, TrailRules.FlagLights) &&
                  !TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailNatural, 0), "TB-CL8",
                "FeeNeutral does not read exactly the kind, snowmaking and lights");

            // the hub's Add snow guns: a cat track from an older save gets them for nothing, and m_Paid stays
            SkiTrail track = ClosedSample(TrailRules.FlagOpen | TrailRules.FlagTwoWay).WithKind(TrailRules.TrailCatTrack).WithPaid(paid);
            int c8 = FeaturesMoneyAt(track, TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, 9000f, 0, out int p8, out _, out _, out bool free);
            Check(c8 == 0 && p8 == paid && free, "TB-CL8b", $"snow guns on a cat track charged {c8}, m_Paid {paid} -> {p8}");
            const int guns = TrailRules.FlagSnowmaking;
            Check(TrailRules.TakesGuns(TrailRules.TrailCatTrack, 0) && TrailRules.TakesGuns(TrailRules.TrailGroomed, TrailRules.FlagLights) && !TrailRules.TakesGuns(TrailRules.TrailCatTrack, guns) &&
                  !TrailRules.TakesGuns(TrailRules.TrailGroomed, guns) && !TrailRules.TakesGuns(TrailRules.TrailNatural, 0) && !TrailRules.TakesGuns(TrailRules.TrailBowl, 0), "TB-CL8b", "which trails Add snow guns takes");

            FeeLowerTests();
        }

        /// <summary>What TrailSystem.SetFeatures charges and writes for a request (the new kind, mask, bits) on <paramref name="t"/> with plan
        /// area <paramref name="areaM2"/>: the same fee calls (TrailRules.Fee of the new flags and of the old ones, same area), FeaturesFree and
        /// FeaturesCharge with the same inputs.</summary>
        private static int FeaturesMoneyAt(SkiTrail t, byte kind, int mask, int bits, float areaM2, int featPaid, out int newPaid, out int oldFee,
                                           out int newFee, out bool free, byte paidSteps = 0)
        {
            int m = TrailRules.FeatureRequestMask(mask);
            int f2 = (t.m_Flags & ~m) | (bits & m);
            newFee = TrailRules.Fee(kind, f2, areaM2);
            oldFee = TrailRules.Fee(t.m_Kind, t.m_Flags, areaM2);
            free = TrailRules.FeaturesFree(t.m_Kind, t.m_Flags, kind, f2, oldFee, newFee, paidSteps);
            return TrailRules.FeaturesCharge(t.m_Kind, t.m_Flags, kind, f2, t.m_Paid, TerrainParkRules.GeometryPaid(t.m_Paid, featPaid), featPaid,
                                             oldFee, newFee, paidSteps, out newPaid);
        }

        // r34 (the r33 open idea, owner-approved): a features request whose new fee is at most the old flags' fee at today's rates charges 0,
        // and m_Paid stays exactly as it was (never raised, never lowered: Off has never refunded, the delete refunds m_Paid).
        // - TB-CL9  the premise: a lagging groomed trail (snowmaking, lights; m_Paid under even the natural fee) where the old arithmetic
        //           (EditCharge on the lag) charges for guns Off, lights Off and Groomed -> natural
        // - TB-CL10 guns Off, lights Off, Groomed -> natural each charge 0, m_Paid kept, the undo step books 0
        // - TB-CL11 turning something on still pays the full catch-up (guns On, natural -> Groomed), and Off then On pays exactly what On alone
        //           would (no saving, no double charge); a park trail's m_Paid (geometry + features) is kept exactly by Off
        // - TB-CL12 FeeNotRaised needs both fees known (an unknown kind's -1 is never free by this rule)
        private static void FeeLowerTests()
        {
            const float area = 20000f;
            const int full = TrailRules.FlagOpen | TrailRules.FlagSnowmaking | TrailRules.FlagLights;
            byte g = TrailRules.TrailGroomed, n = TrailRules.TrailNatural;
            int feeFull = TrailRules.Fee(g, full, area), feeNoGuns = TrailRules.Fee(g, full & ~TrailRules.FlagSnowmaking, area);
            int feeNoLights = TrailRules.Fee(g, full & ~TrailRules.FlagLights, area), feeNatural = TrailRules.Fee(n, full, area);
            int paid = feeNatural - 100;
            SkiTrail lag = ClosedSample(full).WithPaid(paid);

            // TB-CL9 the premise
            Check(paid > 0 && feeNatural < feeNoGuns && feeNatural < feeNoLights && feeNoGuns < feeFull && feeNoLights < feeFull, "TB-CL9",
                  $"fees not ordered: full {feeFull}, no guns {feeNoGuns}, no lights {feeNoLights}, natural {feeNatural}");
            Check(TrailRules.EditCharge(paid, feeNoGuns, out _) > 0 && TrailRules.EditCharge(paid, feeNoLights, out _) > 0 &&
                  TrailRules.EditCharge(paid, feeNatural, out _) == 100, "TB-CL9", "the premise: EditCharge on the lag does not charge for an Off");

            // TB-CL10 Off is free and keeps m_Paid
            var offs = new (string What, byte Kind, int Mask, int Bits)[]
            {
                ("guns Off", g, TrailRules.FlagSnowmaking, 0),
                ("lights Off", g, TrailRules.FlagLights, 0),
                ("Groomed -> natural", n, 0, 0),
            };
            foreach (var o in offs)
            {
                int c = FeaturesMoneyAt(lag, o.Kind, o.Mask, o.Bits, area, 0, out int p, out int before, out int after, out bool free);
                Check(c == 0 && p == paid && free && after < before, "TB-CL10",
                      $"{o.What} on a lagging trail charged {c}, m_Paid {paid} -> {p}, fee {before} -> {after} (want 0, m_Paid kept)");
                int charged = TrailRules.ChargedForCost(c);
                Check(TrailRules.StepMoney(charged) == 0 && TrailRules.UndoMoney(charged) == 0, "TB-CL10", $"{o.What}: the undo step books money");
            }

            // TB-CL11 On pays the catch-up; Off then On pays what On alone pays
            SkiTrail noGuns = ClosedSample(full & ~TrailRules.FlagSnowmaking).WithPaid(paid);
            int cOn = FeaturesMoneyAt(noGuns, g, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, area, 0, out int pOn, out _, out _, out bool freeOn);
            Check(!freeOn && cOn == feeFull - paid && pOn == feeFull, "TB-CL11", $"guns On charged {cOn}, m_Paid -> {pOn} (want {feeFull - paid}, {feeFull})");
            SkiTrail natural = new SkiTrail { m_Kind = n, m_Flags = full, m_Paid = paid };
            int cGroom = FeaturesMoneyAt(natural, g, 0, 0, area, 0, out int pGroom, out _, out _, out bool freeGroom);
            Check(!freeGroom && cGroom == feeFull - paid && pGroom == feeFull, "TB-CL11",
                  $"natural -> Groomed charged {cGroom}, m_Paid -> {pGroom} (want {feeFull - paid}, {feeFull})");
            int cOff = FeaturesMoneyAt(lag, g, TrailRules.FlagSnowmaking, 0, area, 0, out int pOff, out _, out _, out _);
            int cBack = FeaturesMoneyAt(lag.WithFlags(TrailRules.FlagSnowmaking, 0).WithPaid(pOff), g, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking,
                                        area, 0, out int pBack, out _, out _, out _);
            Check(cOff + cBack == TrailRules.EditCharge(paid, feeFull, out int pDirect) && pBack == pDirect, "TB-CL11",
                  $"Off then On charged {cOff} + {cBack}, m_Paid {pBack}; On alone would charge {feeFull - paid}, m_Paid {pDirect}");
            SkiTrail park = ClosedSample(full | TrailRules.FlagPark).WithPaid(paid + 4000);
            int cPark = FeaturesMoneyAt(park, g, TrailRules.FlagLights, 0, area, 4000, out int pPark, out _, out _, out _);
            Check(cPark == 0 && pPark == paid + 4000, "TB-CL11", $"lights Off on a lagging park trail charged {cPark}, m_Paid {paid + 4000} -> {pPark}");

            // TB-CL12 unknown fees
            Check(TrailRules.FeeNotRaised(100, 100) && TrailRules.FeeNotRaised(100, 40) && !TrailRules.FeeNotRaised(100, 101) &&
                  !TrailRules.FeeNotRaised(-1, -1) && !TrailRules.FeeNotRaised(100, -1) && !TrailRules.FeeNotRaised(-1, 0), "TB-CL12",
                  "FeeNotRaised is not 0 <= new <= old");

            OnAgainTests();
        }

        // r37 (in-game, build 828efb73): guns On again on a groomed trail whose m_Paid lagged today's fee charged ¢60 of catch-up, while the hub
        // promised "Fee paid: on again costs nothing." (RUN_PROPS_TIP[FeePaid], RUN_PROPS_PAID; shown for the RunRow.paidSteps bits =
        // SkiRunBinding.m_Flags & SkiRunFees.PaidSteps, the bits SetFeatures passes as paidSteps).
        // - TB-CL13 a paid step On on a lagging trail charges 0 and keeps m_Paid (guns, lights, natural -> Groomed with all steps paid); the undo
        //           step books 0
        // - TB-CL14 an unpaid step On still pays the full catch-up, alone or beside a paid one (natural -> Groomed with the guns step unpaid)
        // - TB-CL15 Off then On = 0 when the step is paid; the lag stays in m_Paid for a later edit that raises the fee (an unpaid step On)
        // - TB-CL16 OnAgainPaid / StepsTurnedOn: the steps a request turns on, unknown kinds and a cat track
        private static void OnAgainTests()
        {
            const float area = 20000f;
            const int full = TrailRules.FlagOpen | TrailRules.FlagSnowmaking | TrailRules.FlagLights;
            const byte all = SkiRunFees.PaidSteps, noGunsPaid = SkiRunFees.PaidGroomed | SkiRunFees.PaidLights;
            byte g = TrailRules.TrailGroomed, n = TrailRules.TrailNatural;
            int feeFull = TrailRules.Fee(g, full, area), feeNatural = TrailRules.Fee(n, full, area);
            int paid = feeNatural - 100;
            SkiTrail noGuns = ClosedSample(full & ~TrailRules.FlagSnowmaking).WithPaid(paid);
            SkiTrail noLights = ClosedSample(full & ~TrailRules.FlagLights).WithPaid(paid);
            SkiTrail natural = new SkiTrail { m_Kind = n, m_Flags = full, m_Paid = paid };
            Check(TrailRules.EditCharge(paid, feeFull, out _) > 0, "TB-CL13", "the premise: the trail does not lag its fee");

            // TB-CL13 a paid step On is free
            var ons = new (string What, SkiTrail From, byte Kind, int Mask, int Bits)[]
            {
                ("guns On", noGuns, g, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking),
                ("lights On", noLights, g, TrailRules.FlagLights, TrailRules.FlagLights),
                ("natural -> Groomed", natural, g, 0, 0),
            };
            foreach (var o in ons)
            {
                int c = FeaturesMoneyAt(o.From, o.Kind, o.Mask, o.Bits, area, 0, out int p, out int before, out int after, out bool free, all);
                Check(c == 0 && p == paid && free && after > before, "TB-CL13",
                      $"{o.What} with the step paid charged {c}, m_Paid {paid} -> {p}, fee {before} -> {after} (want 0, m_Paid kept)");
                int charged = TrailRules.ChargedForCost(c);
                Check(TrailRules.StepMoney(charged) == 0 && TrailRules.UndoMoney(charged) == 0, "TB-CL13", $"{o.What}: the undo step books money");
            }
            int cw = FeaturesMoney(noGuns, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, TrailRules.Fee(g, noGuns.m_Flags, area), feeFull, 0,
                                   out int pw, out SkiTrail wrote, all);
            Check(cw == 0 && wrote.m_Paid == paid && (wrote.m_Flags & TrailRules.FlagSnowmaking) != 0, "TB-CL13",
                  $"guns On (paid) wrote m_Paid {wrote.m_Paid}, flags 0x{wrote.m_Flags:X}, charged {cw}");

            // TB-CL14 an unpaid step On pays
            int cU = FeaturesMoneyAt(noGuns, g, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, area, 0, out int pU, out _, out _, out bool freeU,
                                     noGunsPaid);
            Check(!freeU && cU == feeFull - paid && pU == feeFull, "TB-CL14", $"unpaid guns On charged {cU}, m_Paid -> {pU} (want {feeFull - paid}, {feeFull})");
            int cM = FeaturesMoneyAt(natural, g, 0, 0, area, 0, out int pM, out _, out _, out bool freeM, noGunsPaid);
            Check(!freeM && cM == feeFull - paid && pM == feeFull, "TB-CL14",
                  $"natural -> Groomed with the guns step unpaid charged {cM}, m_Paid -> {pM} (want {feeFull - paid}, {feeFull})");
            SkiTrail bare = ClosedSample(TrailRules.FlagOpen).WithPaid(paid);
            int cB = FeaturesMoneyAt(bare, g, TrailRules.FlagSnowmaking | TrailRules.FlagLights, TrailRules.FlagSnowmaking | TrailRules.FlagLights, area, 0,
                                     out _, out _, out _, out bool freeB, noGunsPaid);
            Check(!freeB && cB == feeFull - paid, "TB-CL14", $"guns (unpaid) and lights (paid) On together charged {cB} (want {feeFull - paid})");

            // TB-CL15 Off then On is free when paid; the lag stays for a fee-raising edit
            SkiTrail lag = ClosedSample(full).WithPaid(paid);
            int cOff = FeaturesMoneyAt(lag, g, TrailRules.FlagSnowmaking, 0, area, 0, out int pOff, out _, out _, out _, all);
            SkiTrail off = lag.WithFlags(TrailRules.FlagSnowmaking, 0).WithPaid(pOff);
            int cBack = FeaturesMoneyAt(off, g, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, area, 0, out int pBack, out _, out _, out _, all);
            Check(cOff == 0 && cBack == 0 && pBack == paid, "TB-CL15", $"Off then On (paid) charged {cOff} + {cBack}, m_Paid {paid} -> {pBack}");
            int cLater = FeaturesMoneyAt(noLights, g, TrailRules.FlagLights, TrailRules.FlagLights, area, 0, out int pLater, out _, out _, out _,
                                         SkiRunFees.PaidGroomed | SkiRunFees.PaidSnowmaking);
            Check(cLater == feeFull - paid && pLater == feeFull, "TB-CL15",
                  $"the lag did not stay for a later fee-raising edit: unpaid lights On charged {cLater}, m_Paid -> {pLater} (want {feeFull - paid})");

            // TB-CL16 the rule itself
            Check(TrailRules.StepsTurnedOn(n, full, g, full) == all && TrailRules.StepsTurnedOn(g, full, n, full) == 0 &&
                  TrailRules.StepsTurnedOn(g, TrailRules.FlagLights, g, full) == SkiRunFees.PaidSnowmaking, "TB-CL16",
                  "StepsTurnedOn is not the new steps the old features lack");
            Check(TrailRules.OnAgainPaid(n, full, g, full, all) && !TrailRules.OnAgainPaid(n, full, g, full, noGunsPaid) &&
                  TrailRules.OnAgainPaid(g, full, g, full, 0) && !TrailRules.OnAgainPaid(n, 0, g, 0, 0) &&
                  TrailRules.OnAgainPaid(n, 0, g, 0, (byte)(SkiRunFees.PaidGroomed | 1 | 32)), "TB-CL16",   // 1, 32: SkiRunBinding.FlagPaid, FlagStepsKnown
                  "OnAgainPaid does not read exactly the steps turned on against the paid ones");
            Check(!TrailRules.OnAgainPaid(99, 0, g, 0, all) && !TrailRules.OnAgainPaid(g, 0, 99, 0, all) &&
                  !TrailRules.OnAgainPaid(TrailRules.TrailCatTrack, 0, g, 0, all), "TB-CL16",
                  "OnAgainPaid is not false for an unknown kind or a base change");
        }
    }
}
