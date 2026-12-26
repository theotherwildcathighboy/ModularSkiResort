// The rider revision of the chair and tram movers moves only when the ride view changed. Pure: no
// Unity, no Game types, linked into tests/LiftBatch (RideRevisionTests, RR-1 to RR-4).
//
// Why: ChairPinSystem and TramShuttleSystem rebuild their caches on a watchdog every 4096 render frames (about 2 game hours at
// 8x), and a plain rebuild count would make every watchdog pass move SkiRiderSystem.LiftsRevision, and each reader of it redo its
// work: SkiRiderSystem.RefreshLoops (the carrier copies and tags), SkiCarrierSystem (the lift list and the run graph) and the lunch links.
// Each mover hashes what CopyRideLoops hands out (stations, lift type, shuttle flag, carriers in order with their versions, the length
// and the load point) after a rebuild, and RiderRebuilds moves only when that hash moved. A watchdog pass that repairs something (a
// respawned chair, a moved station, another carrier count) changes the hash and still moves the revision.
//
// The signature is ORDER-FREE. The
// chair list comes from the m_AllChairQuery chunk walk (ChairPinSystem.BuildLoopCache) and the loop list from the station chunk walk; both
// follow the chunk order, and the movers' own structural changes reorder it between two rebuilds: the bounds refresh adds Updated to the
// moving chairs (ChairPinSystem.Mover.cs, one batched AddComponent) and the game removes it at the frame's end, so each chair leaves its
// chunk and comes back at another index (Unity Entities moves an entity on an archetype change and fills the hole with the chunk's last
// entity). The same set of carriers in another order is the same ride view: every reader keys by entity or by station, never by list
// position. So the carriers of a loop are sorted by (index, version) and the loop hashes are sorted before they are combined.

namespace SkiResortMod.Systems
{
    /// <summary>The hash and the revision step of the movers' ride view (ChairPinSystem / TramShuttleSystem.RiderRebuilds).</summary>
    public static class RideRevisionRules
    {
        /// <summary>The hash before anything is mixed in (FNV-1a 64 offset basis).</summary>
        public const ulong Seed = 14695981039346656037UL;

        /// <summary>The signature "never built": a load sets it, so the first rebuild always moves the revision. Finish never returns it.</summary>
        public const ulong Unbuilt = 0UL;

        /// <summary>Lengths and positions are compared in centimeters: float noise under that does not move the revision.</summary>
        public const double MetersScale = 100.0;

        /// <summary>Directions are compared in thousandths.</summary>
        public const double DirScale = 1000.0;

        public static ulong Mix(ulong h, long v) => unchecked((h ^ (ulong)v) * 1099511628211UL);

        public static ulong MixMeters(ulong h, double m) => Mix(h, (long)System.Math.Round(m * MetersScale));

        public static ulong MixDir(ulong h, double d) => Mix(h, (long)System.Math.Round(d * DirScale));

        /// <summary>One lift: its stations (index, version), type index, shuttle flag, carrier count, length and load point.</summary>
        public static ulong MixLoop(ulong h, int baseIndex, int baseVersion, int topIndex, int topVersion, int typeIndex, bool shuttle,
                                    int carriers, double lengthM, bool loadKnown, double lx, double ly, double lz, double dx, double dy, double dz)
        {
            h = Mix(h, baseIndex); h = Mix(h, baseVersion);
            h = Mix(h, topIndex); h = Mix(h, topVersion);
            h = Mix(h, typeIndex);
            h = Mix(h, shuttle ? 1 : 0);
            h = Mix(h, carriers);
            h = MixMeters(h, lengthM);
            h = Mix(h, loadKnown ? 1 : 0);
            if (loadKnown)
            {
                h = MixMeters(h, lx); h = MixMeters(h, ly); h = MixMeters(h, lz);
                h = MixDir(h, dx); h = MixDir(h, dy); h = MixDir(h, dz);
            }
            return h;
        }

        /// <summary>A gondola's load point at its top (the ride down) on a loop's signature.</summary>
        public static ulong MixTopLoad(ulong h, double px, double py, double pz, double dx, double dy, double dz) =>
            MixDir(MixDir(MixDir(MixMeters(MixMeters(MixMeters(h, px), py), pz), dx), dy), dz);

        /// <summary>The loop's rope speed: the ride times follow it.</summary>
        public static ulong MixSpeed(ulong h, double mps) => MixMeters(h, mps);

        /// <summary>One carrier of the lift last mixed (a respawn keeps the index and moves the version). LoopSignature mixes them in
        /// CarrierKey order.</summary>
        public static ulong MixCarrier(ulong h, int index, int version) => Mix(Mix(h, index), version);

        /// <summary>A carrier's sort key: index, then version (both as found in the entity).</summary>
        public static long CarrierKey(int index, int version) => ((long)index << 32) | (uint)version;

        /// <summary>One loop's signature: MixLoop from Seed, then its carriers sorted by CarrierKey (the first <paramref name="count"/>
        /// of <paramref name="carrierKeys"/>, sorted in place). The carrier order of the list does not move it.</summary>
        public static ulong LoopSignature(int baseIndex, int baseVersion, int topIndex, int topVersion, int typeIndex, bool shuttle,
                                          double lengthM, bool loadKnown, double lx, double ly, double lz, double dx, double dy, double dz,
                                          long[] carrierKeys, int count)
        {
            ulong h = MixLoop(Seed, baseIndex, baseVersion, topIndex, topVersion, typeIndex, shuttle, count, lengthM, loadKnown, lx, ly, lz, dx, dy, dz);
            if (count > 1)
                System.Array.Sort(carrierKeys, 0, count);
            for (int i = 0; i < count; i++)
                h = MixCarrier(h, (int)(carrierKeys[i] >> 32), (int)(uint)carrierKeys[i]);
            return h;
        }

        /// <summary>The ride view's signature from its loop signatures (the first <paramref name="count"/> of
        /// <paramref name="loopSignatures"/>, sorted in place): the loop order does not move it. Never Unbuilt.</summary>
        public static ulong Combine(ulong[] loopSignatures, int count)
        {
            if (count > 1)
                System.Array.Sort(loopSignatures, 0, count);
            ulong h = Seed;
            for (int i = 0; i < count; i++)
                h = Mix(h, unchecked((long)loopSignatures[i]));
            return Finish(h, count);
        }

        /// <summary>Diagnostics only: the same view hashed in LIST order (loops and carriers as handed out). When it moves while the
        /// order-free signature stays, a rebuild only reordered the lists: the dev dump's reorderedRideView counts it.</summary>
        public static ulong OrderMix(ulong h, int index, int version) => MixCarrier(h, index, version);

        /// <summary>The finished signature (never Unbuilt).</summary>
        public static ulong Finish(ulong h, int loops)
        {
            ulong f = Mix(h, loops);
            return f != Unbuilt ? f : 1UL;
        }

        /// <summary>After a rebuild: the revision moves by one when the signature differs from the last one (and remembers it); it stays
        /// when the rebuild handed out the same ride view (a watchdog pass that found nothing to repair).</summary>
        public static int Next(int revision, ref ulong lastSignature, ulong signature)
        {
            if (signature == lastSignature)
                return revision;
            lastSignature = signature;
            return unchecked(revision + 1);
        }
    }
}
