// The day of a trail that only an avalanche cannon protects. It is never more dangerous than a bare trail (AV-K6): on a day with a shot it is as safe as
// after the patrol's blast, on a day without one it closes and slides as a bare trail does.
// Pure file (AvalancheRules), linked into tests/ResortBatch (AV-K6). Engine notes: EngineNotes/AvalancheCannonRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class CannonDayRules
    {
        /// <summary>The patrol's blast or a cannon's shot made the trail safe for <paramref name="dayKey"/>.</summary>
        public static bool ControlledOn(in HazardState s, int dayKey) => (s.Flags & AvalancheRules.FlagControlToday) != 0 && s.DayKey == dayKey;

        /// <summary>No daytime slide on the trail: the patrol covers it, or a cannon does and fired today.</summary>
        public static bool SafeToday(bool byPatrol, bool byCannon, in HazardState s, int dayKey) => byPatrol || (byCannon && ControlledOn(s, dayKey));

        /// <summary>One hourly pass over a trail that only a cannon protects (AvalancheRules.Step is the one of all the others).
        /// <paramref name="fires"/>: the cannon can fire now. Its first such pass of a day decides: it fires for a trail that is closed for danger, or from
        /// ControlAt on, or for the snow that lies there (<paramref name="due"/>, SlopeLoadRules.RoutineM). Then nothing closes the trail until the next
        /// day. FlagRiseToday remembers whether a bare trail would be closed now. Without a shot the trail is a bare one.</summary>
        public static HazardState Step(HazardState s, double h, bool fires, uint now, double hourOfDay, int dayKey, bool due = false)
        {
            bool had = (s.Flags & AvalancheRules.FlagControlToday) != 0, controlled = ControlledOn(s, dayKey);
            bool bareCloses = (s.Flags & (had ? AvalancheRules.FlagRiseToday : AvalancheRules.FlagRiskClosed)) != 0 ? h >= AvalancheRules.ReopenAt : h >= AvalancheRules.CloseAt;
            if (fires && s.DayKey != dayKey)
            {
                s.DayKey = dayKey;
                controlled = bareCloses || h >= AvalancheRules.ControlAt || due;
                if (controlled)
                    s.UntilFrame = AvalancheRules.Later(s.UntilFrame, AvalancheRules.FrameIn(now, math.max(0.0, AvalancheRules.ControlOpenHour(h) - hourOfDay)), now);
            }
            s.Flags &= ~AvalancheRules.OwnMask;
            if (controlled)
                s.Flags |= AvalancheRules.FlagControlToday | (bareCloses ? AvalancheRules.FlagRiseToday : 0);
            else if (bareCloses)
                s.Flags |= AvalancheRules.FlagRiskClosed;
            if (s.UntilFrame != 0 && !AvalancheRules.FrameAfter(s.UntilFrame, now))
                s.UntilFrame = 0;
            return s;
        }

        /// <summary>The shot of today did not go off: the trail is a bare one until the next day.</summary>
        public static HazardState NoShot(HazardState s)
        {
            bool bareCloses = (s.Flags & AvalancheRules.FlagRiseToday) != 0;
            s.Flags = (s.Flags & ~AvalancheRules.OwnMask) | (bareCloses ? AvalancheRules.FlagRiskClosed : 0);
            return s;
        }
    }
}
