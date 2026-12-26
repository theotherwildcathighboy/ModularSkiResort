// The opening guide's state: a city that never had a skier shows the steps to its first ski day until somebody rides a lift, then for one day
// the way to that skier, then nothing for good. Pure (ResortBatch OG-*). OpeningGuideSystem holds one and saves the end of it.

namespace SkiResortMod.Systems
{
    public struct OpeningGuide
    {
        public enum Phase : byte { Off = 0, Steps = 1, Rode = 2 }

        /// <summary>The first skier shows this long: one day (TimeSystem.kTicksPerDay).</summary>
        public const uint RodeFrames = 262144;

        public Phase Now { get; private set; }
        private uint m_RodeAt;

        /// <summary>A game was loaded. closed = the save says the guide is over; hadSkiers = the save holds skiers.</summary>
        public void Load(bool closed, bool hadSkiers)
        {
            Now = closed || hadSkiers ? Phase.Off : Phase.Steps;
            m_RodeAt = 0;
        }

        /// <summary>A skier boarded a lift. True once: it is the city's first.</summary>
        public bool Ride(uint frame)
        {
            if (Now != Phase.Steps)
                return false;
            Now = Phase.Rode;
            m_RodeAt = frame;
            return true;
        }

        /// <summary>Skiers show in the stored months although no ride was seen (skiing on the lifts is off).</summary>
        public void Tick(uint frame, bool hadSkiers)
        {
            if (Now == Phase.Steps && hadSkiers || Now == Phase.Rode && unchecked(frame - m_RodeAt) >= RodeFrames)
                Now = Phase.Off;
        }

        /// <summary>A stored month had skiers. Guests alone are no proof: a lodge has visitors in summer. skiDays -1 = not known.</summary>
        public static bool MonthHadSkiers(int skiDays, int ticketsPaid, int passHolders) => skiDays > 0 || ticketsPaid > 0 || passHolders > 0;
    }
}
