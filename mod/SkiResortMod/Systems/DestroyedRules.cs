// A destroyed building of ours (1.1 T354a, owner call 1 = B in DECISIONS 807: avalanches may damage buildings through vanilla
// Destruction, T354b). Vanilla keeps a destroyed building's entity (PrefabRef, Transform, Building, sub-nets) and adds Destroyed + Updated;
// it strips ElectricityConsumer, WaterConsumer, GarbageProducer and MailProducer (DestroySystem.cs:112-215, 1.7.0f1). So "Exists and not
// Deleted" (every liveness test of the mod) reads a ruin as standing. These are the decisions each reader makes with the Destroyed tag;
// the reader table with file:line is docs/research/1.1/T354A-REPORT.md. Pure file (System + the pure LiftServedRule enum), linked into
// tests/ResortBatch (DB-1..DB-6, and DB-SRC: every reader still calls its rule).
//   Lift      ONE rule: a destroyed base or top station is a power cut (LiftPowerOf -> NoPower). The carriers stop at once (a ruin
//             does not run until empty); riders on a chair take the power-cut release after SkiCustodyRules.PowerDebounceFrames
//             (2,048 frames), under the line; line and holding riders take the Close lift reroute (IsClosedForRiders). The runs read
//             unserved, the lamp goes off, the hub shows no power. Gate: LiftBatch LD-H-6 (critique M5). T354b must fire lift damage only
//             at 05:00 on an empty lift, so that a slide never triggers the mid-line release on purpose.
//   Lodge     a destroyed lodge is no lunch target, no seat host, no day rider's "lodge stands", a venue that is off for claims.
//   Patrol, school, depot, lodge in the score: not active (the attraction model's Active, so patrol coverage, the hub counts and the
//             seat rows follow).
//   Jobs      a destroyed lodge or patrol building carries no mountain jobs and gets no off-season staff target.
//   Guests    a destroyed lodge or bus depot counts no arrivals (SkiGuestCounterSystem: VenueOff, as a switched-off one; critique O5).

namespace SkiResortMod.Systems
{
    public static class DestroyedRules
    {
        /// <summary>The lift's power with its stations' state: NoPower when either station is destroyed, else the read.</summary>
        public static LiftPower LiftPowerOf(LiftPower read, bool baseDestroyed, bool topDestroyed) =>
            baseDestroyed || topDestroyed ? LiftPower.NoPower : read;

        /// <summary>A building that "stands" for a reader: live (exists, not Deleted) and not destroyed.</summary>
        public static bool Stands(bool live, bool destroyed) => live && !destroyed;

        /// <summary>Active in the attraction model (patrol, school, depot, lodge): live, switched on, not destroyed.</summary>
        public static bool Active(bool live, bool switchedOn, bool destroyed) => live && switchedOn && !destroyed;

        /// <summary>A lodge the lunch break may send skiers to: eligible by the lunch rules and not destroyed.</summary>
        public static bool LunchEligible(bool eligible, bool destroyed) => eligible && !destroyed;

        /// <summary>A claim's venue is off (the claim drops): switched off or destroyed.</summary>
        public static bool VenueOff(bool inactive, bool destroyed) => inactive || destroyed;
    }
}
