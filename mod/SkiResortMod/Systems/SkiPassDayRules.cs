// SkiPassDayRules - season pass holders plan their own ski days: who skis today, when that person sets out, and how many an area takes.
// Pure (SkiDayRules and StormRules only) and Burst-safe. SkiDaySystem.Holders.cs is the caller.
// A plan is a function of the person, the day and the area. The person's key is saved by the game (Citizen.m_PseudoRandom, m_BirthDay), an
// entity index is not: it changes at a load. So a load in the morning picks the same people, and nothing of ours is saved.
// Tests: tests/ResortBatch PassDayTests.

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The sky over an area's top this hour, as far as it keeps holders at home.</summary>
    public enum SkiSky : byte { Fair = 0, Rain = 1, HeavySnow = 2 }

    /// <summary>What became of one holder's plan. Literal values: the day's counters index by them.</summary>
    public enum HolderAnswer : byte { Sent = 0, NotFree = 1, NoTrip = 2, NoRoom = 3 }

    public static class SkiPassDayRules
    {
        /// <summary>The part of the holders who plan a ski day on an ordinary day with the trails open: about three days in ten each. A winter has
        /// five or six game days. It is the share that plans: about one holder in ten skis on such a day. The others are not free, live too far
        /// away, find no room or do not arrive in time (PassDayTests PD-9).</summary>
        public const double DayShare = 0.30;

        /// <summary>A full powder day (SkiDayRules.PowderOf 1) brings this much more, x1.75, up to MaxShare.</summary>
        public const double PowderGain = 0.75;

        /// <summary>Rain at the top of the lifts, and snowfall as heavy as a storm hold needs.</summary>
        public const double RainFactor = 0.5, HeavySnowFactor = 0.7;

        /// <summary>From this open share (by value, the hub's "open %") the trails count as open. Below it the share falls with it. A trail
        /// without enough snow is closed, so little snow counts here too.</summary>
        public const double OpenEnough = 0.8;

        /// <summary>No day has more than half of the holders.</summary>
        public const double MaxShare = 0.5;

        /// <summary>The holders who set out on a plan are at most this part of the day's room. More than half stays for the guests who buy a ticket:
        /// they pay for the lifts, and they decide all day while the holders leave in the morning.</summary>
        public const double RoomShare = 0.45;

        /// <summary>The plans of one day are at most this part of the room. Of ten plans four to six set out (measured), so this is above
        /// RoomShare: with the same number a large town stays far below its part.</summary>
        public const double PlanRoomShare = 0.75;

        /// <summary>Plans set out from FirstHour to LastHour, and whoever sleeps longer goes on waking up. Early, because a trip can take five
        /// hours, a stay needs two, and on a good day the hill fills in the morning. A person who is not free then is asked again until EndHour.</summary>
        public const double FirstHour = SkiDayRules.ClaimStartHour, LastHour = 8.0, EndHour = 11.0;

        /// <summary>The holders are counted from here on, so the count is there when the first plan is due.</summary>
        public const double CountHour = 4.5;

        /// <summary>A pass looks at the households of one of the game's 16 update slices, and every 17th at none. Citizens have 16 slices too. With 17
        /// the two never lock step, so no person always meets the pass at which the game handles that person.</summary>
        public const int Slices = 16, Turns = 17;

        public const ulong DaySalt = 0x534B495041535331UL;    // "SKIPASS1"
        public const ulong HourSalt = 0x534B495041535332UL;   // "SKIPASS2"

        // ---- How many ----

        /// <summary>The sky from this hour's precipitation and whether it falls as snow at the area's top. NaN reads as fair.</summary>
        public static SkiSky SkyOf(float precipitation, bool snowsAtTop)
        {
            if (!(precipitation >= SkiDayRules.SnowPrecipMin))
                return SkiSky.Fair;
            if (!snowsAtTop)
                return SkiSky.Rain;
            return precipitation >= StormRules.MinPrecip ? SkiSky.HeavySnow : SkiSky.Fair;
        }

        public static double SkyFactor(SkiSky sky) => sky == SkiSky.Rain ? RainFactor : sky == SkiSky.HeavySnow ? HeavySnowFactor : 1.0;

        public static double OpenFactor(double openShare) => SkiDayRules.Unit01(openShare / OpenEnough);

        /// <summary>The part of an area's holders who want to ski there today, 0 to MaxShare. The two settings keep their meaning: "Locals who ski"
        /// at its default is x1 and 0 turns the plans off, and the powder setting scales what fresh snow brings.</summary>
        public static double Share(double openShare, double powder, SkiSky sky, int localsPct, int powderPct)
        {
            double locals = Clamp(localsPct, SkiDayRules.LocalsPctMin, SkiDayRules.LocalsPctMax) / (double)SkiDayRules.LocalsPctDefault;
            double pull = Clamp(powderPct, SkiDayRules.PowderPctMin, SkiDayRules.PowderPctMax) / 100.0;
            double share = DayShare * locals * OpenFactor(openShare) * (1.0 + PowderGain * SkiDayRules.Unit01(powder) * pull) * SkyFactor(sky);
            return share < MaxShare ? share : MaxShare;
        }

        /// <summary>The share with the room: <paramref name="people"/> holders plan at most PlanRoomShare of <paramref name="room"/> ski days. It thins
        /// the picks evenly, so it needs no counter of those sent and a load changes nothing. With a pass that is good at two areas its people count in
        /// full at both: one roll decides for both, so all of them may go to the better one. 0 while the holders are not counted yet.</summary>
        public static double Capped(double share, double people, int room)
        {
            if (!(people > 0.0) || room <= 0)
                return 0.0;
            double most = PlanRoomShare * room / people;
            return share < most ? share : most;
        }

        /// <summary>One more holder may set out on a plan: fewer than RoomShare of the room did today. The count is not saved. After a load it
        /// starts at 0, and PlanRoomShare still holds.</summary>
        public static bool HolderRoom(int sentToday, int room) => sentToday < RoomShare * room;

        // ---- Who, and when ----

        /// <summary>The person's key: the two numbers the game draws once and saves.</summary>
        public static ulong PersonKey(ushort pseudoRandom, short birthDay) => ((ulong)(ushort)birthDay << 16) | pseudoRandom;

        /// <summary>One roll per person and game day (SkiDayRules.DayKey). A person plans when it is under the area's share.</summary>
        public static double DayRoll(ulong person, int dayKey) => Roll(person, dayKey, DaySalt);

        /// <summary>Where in the morning the person sets out, 0 to 1.</summary>
        public static double HourRoll(ulong person, int dayKey) => Roll(person, dayKey, HourSalt);

        private static double Roll(ulong person, int dayKey, ulong salt)
            => SkiDayRules.UnitOf(SkiDayRules.Mix64(SkiDayRules.Mix64(person ^ salt) ^ (uint)dayKey));

        /// <summary>This person plans a day at this area: the pass is good there, the area takes guests today (open, or open and full), a lift runs,
        /// and the roll is under the area's share. Closed for the season or the day, cut off or without a running lift: nobody.</summary>
        public static bool Plans(bool passValid, SkiDayRules.AreaState state, int liftPeople, double roll, double share)
            => passValid && (state == SkiDayRules.AreaState.Open || state == SkiDayRules.AreaState.Full) && liftPeople > 0 && roll < share;

        /// <summary>The hour the person sets out: evenly between waking up (never before FirstHour) and LastHour, or on waking up when that is
        /// later. Someone who gets up at EndHour or later keeps the plain spread and is simply not free then.</summary>
        public static double DepartHour(double roll, double wakeHour)
        {
            double from = wakeHour > FirstHour && wakeHour < EndHour ? wakeHour : FirstHour;
            return from < LastHour ? from + (LastHour - from) * SkiDayRules.Unit01(roll) : from;
        }

        /// <summary>Between the first departure and the last try.</summary>
        public static bool PlanHours(double hour) => hour >= FirstHour && hour < EndHour;

        public static bool CountHours(double hour) => hour >= CountHour && hour < EndHour;

        public static bool Due(double hour, double depart) => hour >= depart && hour < EndHour;

        /// <summary>The next look at this person comes too late: this one says what became of the plan.</summary>
        public static bool LastLook(double hour, double stepHours) => hour + stepHours >= EndHour;

        // ---- The slices ----

        /// <summary>Which slice of the households this pass looks at, 0 to 16 (16 = none).</summary>
        public static int TurnOf(uint frame, int leisureInterval) => leisureInterval <= 0 ? Slices : (int)(frame / (uint)leisureInterval % Turns);

        /// <summary>The game hours between two looks at one household.</summary>
        public static double StepHours(int leisureInterval) => Turns * (double)leisureInterval / SkiDayRules.FramesPerHour;

        /// <summary>CitizenBehaviorSystem does not handle this citizen slice so close to the frame <paramref name="frame"/> that its command buffer
        /// and ours could play back together. Buffers play back once per render frame, at most MaxFramesPerRenderFrame frames
        /// (SkiDayRules.MaxFramesPerRenderFrame). It runs at frames of (frame mod interval) = offset, one slice each.</summary>
        public static bool ClearOfBehavior(uint citizenSlice, uint frame, int behaviorInterval, int behaviorOffset)
        {
            if (behaviorInterval <= 0 || behaviorOffset < 0 || frame < (uint)(behaviorOffset + behaviorInterval))
                return false;
            uint since = (frame - (uint)behaviorOffset) % (uint)behaviorInterval;
            uint last = frame - since, next = last + (uint)behaviorInterval;
            if (since <= (uint)SkiDayRules.MaxFramesPerRenderFrame && SkiDayRules.SliceOf(last, behaviorInterval) == citizenSlice)
                return false;
            return !(next - frame <= (uint)SkiDayRules.MaxFramesPerRenderFrame && SkiDayRules.SliceOf(next, behaviorInterval) == citizenSlice);
        }

        // ---- The game's own deadline ----

        /// <summary>The time left until a clock time, as CitizenBehaviorSystem.GetTimeLeftUntilInterval (1.7.0f1 :487): parts of a day.</summary>
        public static float LeftUntil(float now, float start) => now < start ? start - now : 1f - now + start;

        /// <summary>The leisure deadline the game would give (CitizenBehaviorSystem.DoLeisure, 1.7.0f1 :530-552): the earlier of bedtime and the
        /// next work or school time. <paramref name="dutyStart"/> NaN = neither.</summary>
        public static uint LeisureDeadline(uint frame, float now, float sleepStart, float dutyStart)
        {
            float left = LeftUntil(now, sleepStart);
            if (!float.IsNaN(dutyStart))
                left = Math.Min(left, LeftUntil(now, dutyStart));
            return frame + (uint)(left * SkiDayRules.TicksPerDay);
        }

        private static int Clamp(int x, int min, int max) => x < min ? min : x > max ? max : x;
    }
}
