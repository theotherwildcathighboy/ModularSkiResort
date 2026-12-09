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
        private static int FeaturesMoney(SkiTrail t, int mask, int bits, int fee, int featPaid, out int newPaid, out SkiTrail written)
        {
            int m = TrailRules.FeatureRequestMask(mask);
            int f2 = (t.m_Flags & ~m) | (bits & m);
            int geo = Math.Max(0, t.m_Paid - Math.Max(0, featPaid));   // TerrainParkRules.GeometryPaid
            Check(geo == TerrainParkRules.GeometryPaid(t.m_Paid, featPaid), "TB-CL6", "the replay's geometry share is not TerrainParkRules.GeometryPaid");
            int charge = TrailRules.FeaturesCharge(t.m_Kind, t.m_Flags, t.m_Kind, f2, t.m_Paid, geo, featPaid, fee, out newPaid);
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

            int c1 = FeaturesMoney(lag, TrailRules.FlagClosed, TrailRules.ClosedBits(true), fee, 0, out int p1, out SkiTrail closed);
            Check(c1 == 0 && p1 == paid && closed.m_Paid == paid, "TB-CL6", $"Close on a lagging trail charged {c1}, m_Paid {paid} -> {p1} (want 0, {paid})");
            Check(closed.m_Flags == 0x18E && TrailRules.PlayerClosed(closed.m_Flags), "TB-CL6", $"Close wrote flags 0x{closed.m_Flags:X} (want 0x18E)");
            int c2 = FeaturesMoney(closed, TrailRules.FlagClosed, TrailRules.ClosedBits(false), fee, 0, out int p2, out SkiTrail reopened);
            Check(c2 == 0 && p2 == paid && SameTrail(reopened, lag), "TB-CL6", $"Reopen charged {c2}, m_Paid {paid} -> {p2}, or did not restore the trail");
            int charged = TrailRules.ChargedForCost(c1);
            Check(charged == 0 && TrailRules.StepMoney(charged) == 0 && TrailRules.UndoMoney(charged) == 0, "TB-CL6",
                "the Close's undo step books money (Charged " + charged + ")");

            int c3 = FeaturesMoney(lag, TrailRules.FlagSignsOff, TrailRules.FlagSignsOff, fee, 0, out int p3, out _);
            int c4 = FeaturesMoney(lag.WithFlags(TrailRules.FlagSignsOff, TrailRules.FlagSignsOff), TrailRules.FlagSignsOff, 0, fee, 0, out int p4, out _);
            Check(c3 == 0 && c4 == 0 && p3 == paid && p4 == paid, "TB-CL7", $"Signs off / on on a lagging trail charged {c3} / {c4}, m_Paid {p3} / {p4}");
            SkiTrail park = ClosedSample(TrailRules.FlagOpen | TrailRules.FlagPark).WithPaid(15000);
            int c5 = FeaturesMoney(park, TrailRules.FlagClosed, TrailRules.ClosedBits(true), 30000, 4000, out int p5, out _);
            Check(c5 == 0 && p5 == 15000, "TB-CL7", $"Close on a lagging park trail charged {c5}, m_Paid 15000 -> {p5}");

            SkiTrail plain = ClosedSample(TrailRules.FlagOpen).WithPaid(paid);
            int c6 = FeaturesMoney(plain, TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking, 25000, 0, out int p6, out _);
            Check(c6 == 25000 - paid && p6 == 25000, "TB-CL8", $"Snowmaking on charged {c6}, m_Paid -> {p6} (want {25000 - paid}, 25000)");
            int c7 = FeaturesMoney(park, TrailRules.FlagLights, TrailRules.FlagLights, 30000, 4000, out int p7, out _);
            Check(c7 == 30000 - 11000 && p7 == 30000 + 4000, "TB-CL8", $"Lights on a park trail charged {c7}, m_Paid -> {p7} (want 19000, 34000)");
            Check(TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailGroomed, TrailRules.FlagClosed | TrailRules.FlagSignsOff | TrailRules.FlagTwoWay |
                                        TrailRules.GroomingPlanMask | TrailRules.FlagOpen) &&
                  TrailRules.FeeNeutral(TrailRules.TrailNatural, 0, TrailRules.TrailNatural, TrailRules.FlagSnowmaking) &&
                  !TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) &&
                  !TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailGroomed, TrailRules.FlagLights) &&
                  !TrailRules.FeeNeutral(TrailRules.TrailGroomed, 0, TrailRules.TrailNatural, 0), "TB-CL8",
                "FeeNeutral does not read exactly the kind, snowmaking and lights");
        }
    }
}
