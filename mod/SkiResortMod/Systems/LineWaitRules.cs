// How long a guest stands in line at a lift that waits for avalanche control (HazardRules.LineWaitsOut). The control opens its trails
// between 10:48 and 14:00, or not at all that day. After about a game hour a guest leaves: to another open lift, to lunch, or home.
// It stays when the lift opens within the next hour. Every other closed lift sends its line away at once and needs no rule here.
// SkiRiderSystem.WaitOut.cs applies these rules. Pure file: System only (LiftBatch LineWaitTests).
// Engine notes: EngineNotes/SkiRiderSystem.Day.md

namespace SkiResortMod.Systems
{
    public static class LineWaitRules
    {
        /// <summary>The wait every guest accepts: one game hour.</summary>
        public const uint PatienceFrames = SkiCustodyRules.HoldWindowFrames;

        /// <summary>The extra patience is drawn over this span (20 game minutes), so a line thins out and does not leave as one.</summary>
        public const uint SpreadFrames = 3641u;

        /// <summary>A lift that opens within this time (one game hour) keeps its line.</summary>
        public const uint SoonFrames = SkiCustodyRules.HoldWindowFrames;

        /// <summary>A guest that stayed for the opening decides again after this time (10 game minutes).</summary>
        public const uint RecheckFrames = 1820u;

        private const uint SaltPatience = 0x3D17u;

        /// <summary>The frame today's lifts opened (<paramref name="hour"/> = the hour of the day now). Ahead of now before the opening.</summary>
        public static uint OpenedAt(uint now, double hour, double openHour) =>
            unchecked(now - (uint)(int)((hour - openHour) * SkiCustodyRules.HoldWindowFrames));

        /// <summary>The start of the wait: the latest of the guest's arrival in line, the start of the block and today's opening. So a line
        /// before the first chair never counts, and neither does the time in line while the lift still ran.</summary>
        public static uint WaitFrom(uint readyAt, uint blockedSince, uint openedAt) => Later(Later(readyAt, blockedSince), openedAt);

        /// <summary>The patience of a guest, or of a family by its key (version -1): the same for all its members.</summary>
        public static uint PatienceOf(int key, int version, int day) =>
            PatienceFrames + SkiLunchRules.Hash(key, version, day, SaltPatience) % SpreadFrames;

        /// <summary>The wait since <paramref name="from"/> has used up <paramref name="patience"/>. A start ahead of now is no wait.</summary>
        public static bool WaitedOut(uint now, uint from, uint patience)
        {
            int waited = unchecked((int)(now - from));
            return waited >= 0 && (uint)waited >= patience;
        }

        /// <summary>The lift opens within SoonFrames (<paramref name="opensAt"/>; 0 = not known). An opening that passed less than SoonFrames
        /// ago still counts: the trails open a moment after it.</summary>
        public static bool OpensSoon(uint opensAt, uint now)
        {
            int left = unchecked((int)(opensAt - now));
            return opensAt != 0u && left <= (int)SoonFrames && left > -(int)SoonFrames;
        }

        private static uint Later(uint a, uint b) => unchecked((int)(a - b)) >= 0 ? a : b;
    }
}
