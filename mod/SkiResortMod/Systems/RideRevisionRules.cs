// r14 (hazperf, the watchdog revision): the rider revision of the chair and tram movers moves only when the ride view changed. Pure: no
// Unity, no Game types, linked into tests/LiftBatch (RideRevisionTests, RR-1 to RR-4).
//
// The cause it fixes: ChairPinSystem and TramShuttleSystem rebuild their caches on a watchdog every 4096 render frames (about 2 game hours at
// 8x), and RiderRebuilds was the rebuild count. So every watchdog pass moved SkiRiderSystem.LiftsRevision, and each reader of it redid its
// work: SkiRiderSystem.RefreshLoops (the carrier copies and tags), SkiCarrierSystem (the lift list and the run graph) and the lunch links.
// Now each mover hashes what CopyRideLoops hands out (stations, lift type, shuttle flag, carriers in order with their versions, the length
// and the load point) after a rebuild, and RiderRebuilds moves only when that hash moved. A watchdog pass that repairs something (a
// respawned chair, a moved station, another carrier count) changes the hash and still moves the revision.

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

        /// <summary>One carrier of the lift last mixed, in list order (a respawn keeps the index and moves the version).</summary>
        public static ulong MixCarrier(ulong h, int index, int version) => Mix(Mix(h, index), version);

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
