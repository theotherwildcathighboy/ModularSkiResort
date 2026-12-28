// The pure rules of what a ski area is known for: at most two specialties, the strongest, each from what stands there (with everything open).
// Its own guests come MorePct more often, nobody comes less. Nothing is saved: ResortStarSystem works it out at every check, and a new answer has to
// hold for a day (Hold).
// The groups are ones the ski day knows already: the age, the rating a skier starts at, the hour, resident or tourist. Tests: ResortBatch SP-*.

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The numbers go to the hub (bindings.ts SPECIALTY): append only.</summary>
    internal enum Specialty : byte
    {
        None = 0,
        Families = 1,      // children and teenagers
        Experts = 2,       // skiers who start at black or harder
        Night = 3,         // residents who decide in the evening
        BigMountain = 4,   // tourists
        Parks = 5,         // snowboarders
        Lunches = 6,       // guests who decide around midday
        SmallHill = 7,     // skiers who start at green
        Apres = 8,         // adults from early afternoon on
    }

    internal static class SpecialtyRules
    {
        public const int MorePct = 15, AtMost = 2;
        public const Specialty Last = Specialty.Apres;
        public const int FamilyGreens = 2, FamilyLodges = 2, ExpertBlacks = 2, ExpertPart = 3, NightLit = 3, NightPart = 2, BigLifts = 8;
        public const int ParkParks = 2, LunchLodges = 5, LunchNoRoad = 2, ApresByRoad = 4, SmallTrails = 10, SmallLifts = 3;
        public const double ExpertVerticalM = 400.0, BigVerticalM = 600.0, SmallVerticalM = 200.0, LunchFromHour = 11.0, ApresFromHour = 13.0, NightFromHour = 15.0;

        /// <summary>How far an area is past what the specialty needs: 1 = just there, below 1 = not known for it.</summary>
        public static double Strength(Specialty s, in GoalFacts f)
        {
            int trails = f.Green + f.Blue + f.Black;
            switch (s)
            {
                case Specialty.Families: return f.School ? Math.Min(f.Green / (double)FamilyGreens, f.Lodges / (double)FamilyLodges) : 0.0;
                case Specialty.Experts:
                    return trails == 0 ? 0.0 : Math.Min(Math.Min(f.Black / (double)ExpertBlacks, f.VerticalM / ExpertVerticalM), f.Black * (double)ExpertPart / trails);
                case Specialty.Night: return trails == 0 ? 0.0 : Math.Max(f.Lit / (double)NightLit, f.Lit * (double)NightPart / trails);
                case Specialty.BigMountain: return Math.Min(f.Lifts / (double)BigLifts, f.VerticalM / BigVerticalM);
                case Specialty.Parks: return f.Parks / (double)ParkParks;
                case Specialty.Lunches: return Math.Min(f.Lodges / (double)LunchLodges, f.MountainLodges / (double)LunchNoRoad);
                case Specialty.SmallHill: return f.VerticalM > 0.0 && f.VerticalM <= SmallVerticalM ? Math.Min(trails / (double)SmallTrails, f.Lifts / (double)SmallLifts) : 0.0;
                case Specialty.Apres: return (f.Lodges - f.MountainLodges) / (double)ApresByRoad;
                default: return 0.0;
            }
        }

        /// <summary>The area's specialties as bits (1 &lt;&lt; Specialty): the two strongest of those it has. Equal ones: the lower number first.</summary>
        public static int Of(in GoalFacts f)
        {
            int mask = 0;
            for (int n = 0; n < AtMost; n++)
            {
                var best = Specialty.None;
                double most = 1.0;
                for (Specialty s = Specialty.Families; s <= Last; s++)
                {
                    double x = Has(mask, s) ? 0.0 : Strength(s, f);
                    if (x > most || (x == most && best == Specialty.None))
                    {
                        best = s;
                        most = x;
                    }
                }
                if (best == Specialty.None)
                    break;
                mask |= 1 << (int)best;
            }
            return mask;
        }

        /// <summary>What an area is known for now, and the other answer that waits, since its first check.</summary>
        public struct Known
        {
            public bool Set;
            public int Mask, Next;
            public uint Since;
        }

        /// <summary>A new answer has to stand this long without a break: a day, one month of the calendar with the game's own month length.</summary>
        public const uint HoldFrames = HubRules.TicksPerDay;

        /// <summary>One check. The first answer after a load counts at once. True when the area is known for something else now.</summary>
        public static bool Hold(ref Known k, int mask, uint frame)
        {
            if (!k.Set)
            {
                k = new Known { Set = true, Mask = mask, Next = mask, Since = frame };
                return true;
            }
            if (mask != k.Next)
            {
                k.Next = mask;
                k.Since = frame;
            }
            if (k.Next == k.Mask || frame - k.Since < HoldFrames)
                return false;
            k.Mask = k.Next;
            return true;
        }

        /// <summary>For the log and the bridge.</summary>
        public static string Text(int mask, string between)
        {
            string s = "";
            for (Specialty x = Specialty.Families; x <= Last; x++)
                s += !Has(mask, x) ? "" : (s.Length > 0 ? between : "") + x;
            return s;
        }

        public static bool Has(int mask, Specialty s) => (mask & 1 << (int)s) != 0;

        /// <summary>The factor on this guest's chance of a ski day here: MorePct more when one of the specialties is his. Two of them count once.</summary>
        public static double Factor(int mask, bool tourist, bool young, bool expert, bool beginner, bool boarder, double hour) =>
            (Has(mask, Specialty.Families) && young) || (Has(mask, Specialty.Experts) && expert) || (Has(mask, Specialty.Night) && !tourist && hour >= NightFromHour) ||
            (Has(mask, Specialty.BigMountain) && tourist) || (Has(mask, Specialty.Parks) && boarder) ||
            (Has(mask, Specialty.Lunches) && hour >= LunchFromHour && hour < NightFromHour) || (Has(mask, Specialty.SmallHill) && beginner) ||
            (Has(mask, Specialty.Apres) && !young && hour >= ApresFromHour)
                ? 1.0 + MorePct / 100.0
                : 1.0;
    }
}
