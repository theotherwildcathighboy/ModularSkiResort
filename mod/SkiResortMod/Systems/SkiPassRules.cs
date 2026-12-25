// The pass rules: the destination pass of tourist parties and
// the sale window of the residents' season pass (an opening price, a price step, a sales end, and each household's own buy hour).
// Consumers: SkiLiftTicketSystem (the ticket job and the hourly sale, Burst), SkiDaySystem (the send: a party on a destination pass gets P = 1),
// the hub (SkiResortHubUISystem; hubRules.ts mirrors these numbers, gate HubRulesTests). Tests: tests/ResortBatch PassRulesTests.
// Pure file: `using Unity.Mathematics;`, SkiMoneyRules and SkiDayRules only. Every method is static, allocation-free and Burst-callable. No state is saved
// for any of it: the destination roll and the buy hour are hashes of (household, season), so a load gives the same answers.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiPassRules
    {
        // ---- Destination pass (tourist parties) ----
        // Share = SeasonPassShare % × PassFactor(pass, ticket) × PriceFactor(fee, the area's tolerance, its worth of a day): the same share knob and the same pass
        // demand as the residents' pass, and fewer pass holders when a day on the pass is dear. The fee per person and counted day is a quarter of
        // the pass price (PassFullAt, the residents' break-even), at most DestFeeMaxPct of the ticket. A party on a pass pays the fee instead of the ticket and
        // is not deterred by the ticket price in the send (P = 1, as a resident holder). The money books as pass income.

        /// <summary>The pass price divided by this is the destination fee: the residents' break-even (4 days).</summary>
        public const int DestVisits = SkiMoneyRules.PassFullAt;

        /// <summary>The destination fee is at most this percent of the day ticket. The automatic pass price is 6 tickets, so a quarter of it alone would be
        /// more than the ticket.</summary>
        public const int DestFeeMaxPct = 80;

        /// <summary>The highest destination fee at a ticket: DestFeeMaxPct of it, half up, at least 1. 0 with tickets off.</summary>
        public static int DestFeeMax(int ticketPrice) => ticketPrice <= 0 ? 0 : math.max(1, (ticketPrice * DestFeeMaxPct + 50) / 100);

        /// <summary>The destination fee per person and counted day: round(pass / 4), half up, at least 1, at most DestFeeMax. 0 with tickets off.</summary>
        public static int DestFee(int passPriceSetting, int ticketPrice)
        {
            if (ticketPrice <= 0)
                return 0;
            int pass = SkiMoneyRules.ClampPassPrice(passPriceSetting);
            int quarter = (pass + DestVisits / 2) / DestVisits;
            return math.min(DestFeeMax(ticketPrice), math.max(1, quarter));
        }

        /// <summary>The share of tourist parties on a destination pass, in [0, 1]: share/100 × PassFactor(pass, ticket) × feePriceFactor.
        /// feePriceFactor is SkiDayRules.PriceFactor(DestFee, the area's tolerance), supplied by the caller (this file does not link SkiDayRules).
        /// <paramref name="ticketPrice"/> = the ticket the pass is judged against (SkiWorthRules.PassTicket).
        /// 0 with the share at 0 (passes off), tickets off, or a factor that is not &gt; 0 (NaN included).</summary>
        public static double DestShare(int sharePct, int passPriceSetting, int ticketPrice, double feePriceFactor)
        {
            int share = SkiMoneyRules.ClampPassShare(sharePct);
            if (share <= 0 || ticketPrice <= 0 || !(feePriceFactor > 0.0))
                return 0.0;
            double demand = SkiMoneyRules.PassFactor(SkiMoneyRules.SalePassPrice(passPriceSetting, ticketPrice), ticketPrice);
            if (!(demand > 0.0))
                return 0.0;
            double s = share / 100.0 * demand * math.min(1.0, feePriceFactor);
            return s >= 1.0 ? 1.0 : s;
        }

        /// <summary>The party's one destination roll of the season, uniform in [0, 1): a fixed hash of the tourist household (index, version)
        /// and the season key with its own salt, so it is unrelated to TouristRoll (per day), PassRoll and PresaleUniform. The same party gets the
        /// same answer on every day of its stay and after a load.</summary>
        public static double DestRoll(int householdIndex, int householdVersion, int seasonKey)
        {
            uint h;
            unchecked
            {
                h = (uint)householdIndex * 0x9E3779B1u ^ Mix((uint)householdVersion * 0xC2B2AE35u + 0x44455354u);   // "DEST"
                h = Mix(h + (uint)seasonKey * 0x85EBCA6Bu + 0x165667B1u);
            }
            return (h >> 8) * (1.0 / 16777216.0);
        }

        /// <summary>The party is on a destination pass this season: DestRoll &lt; share. A share of 0 (or NaN) never.</summary>
        public static bool OnDestPass(int householdIndex, int householdVersion, int seasonKey, double share)
            => share > 0.0 && DestRoll(householdIndex, householdVersion, seasonKey) < share;

        // ---- The pass limit ----
        // An area has at most as many residents' passes in force as it has room for guests on one full day with everything open
        // (SkiDayRules.FullDayRoom), times LimitDemand: a dear pass sells fewer of them, however large the city is. Within one sale the limit
        // moves only when the area itself changes: not with the price steps, the ticket or the winter left. Passes in
        // force = the households that hold one of this season from this area. They are counted from their saved standing by every hourly run, so
        // the limit needs no saved number of its own and survives a load in mid-sale. Sold passes stay good when the limit falls below them.

        /// <summary>The share of the room the season's sale can fill: the pass demand at the plan's early price, judged against the area's own
        /// BestTicket (x the season's worth, SkiPassSeasonRules.Ticket), for a full season. Not the ticket set now: a ticket cut in mid-sale puts off buyers (SkiPassPlanRules.Demand), but it
        /// takes no room away. 0 with tickets off.</summary>
        public static double LimitDemand(int earlyPrice, int ticketPrice, int bestTicket)
            => ticketPrice <= 0 ? 0.0 : SkiMoneyRules.PassFactor(SkiMoneyRules.ClampPassPrice(earlyPrice), bestTicket);

        /// <summary>The most passes the area can have in force: floor(room x LimitDemand). -1 (no limit) while the room is not known.</summary>
        public static int PassLimit(int room, double demand)
            => room < 0 ? -1 : demand > 0.0 ? (int)math.floor(room * math.min(1.0, demand)) : 0;

        /// <summary>How many more can be sold: limit − held, never below 0. No limit (-1): int.MaxValue.</summary>
        public static int PassesLeft(int limit, int held) => limit < 0 ? int.MaxValue : math.max(0, limit - math.max(0, held));

        // ---- Which area asks a household before the season (SaleJob) ----

        /// <summary>The nearest area that sells asks: this one, <paramref name="ownM"/> away, unless another selling area is nearer
        /// (<paramref name="sellingM"/>, a tie stays in both). An area that is sold out leaves its households to the next selling area in
        /// reach and keeps those that have none; it takes none from a nearer area (<paramref name="otherM"/>, selling or not). With one area the
        /// other distances are infinite: every household in reach is its own.</summary>
        public static bool AskedHere(float ownM, bool soldOutHere, float sellingM, bool sellingInReach, float otherM)
            => soldOutHere ? !sellingInReach && !(otherM < ownM) : !(sellingM < ownM);

        /// <summary>A "no" stands for the season only at the household's nearest area (<paramref name="otherM"/> = the nearest other one, selling or
        /// not). One asked elsewhere, because its own area does not sell now, is still asked there later.</summary>
        public static bool NoStands(float ownM, float otherM) => !(otherM < ownM);

        /// <summary>The other ski areas as one household sees them, by the distance of their nearest lodge. SaleJob and TicketJob add every lodge of another
        /// area once; None = no other area.</summary>
        public struct OtherAreas
        {
            public float NearestM, SellingM, SoldOutM;   // the nearest of all / that sells now and has some left / that is sold out

            public static OtherAreas None =>
                new OtherAreas { NearestM = float.PositiveInfinity, SellingM = float.PositiveInfinity, SoldOutM = float.PositiveInfinity };

            public void Add(float toM, bool selling, bool soldOut)
            {
                NearestM = math.min(NearestM, toM);
                if (selling)
                    SellingM = math.min(SellingM, toM);
                if (soldOut)
                    SoldOutM = math.min(SoldOutM, toM);
            }

            /// <summary>AskedHere for this area, <paramref name="ownM"/> away.</summary>
            public bool AskedHere(float ownM, bool soldOutHere, int reachKm) =>
                SkiPassRules.AskedHere(ownM, soldOutHere, SellingM, SkiDayRules.WithinReach(SellingM, reachKm), NearestM);

            public bool NoStands(float ownM) => SkiPassRules.NoStands(ownM, NearestM);

            /// <summary>The pass this area sells the household (SkiSeasonPassArea.m_Flags): <paramref name="pool"/>, the area's own kind. A sold-out
            /// area as near or nearer: 0, good only here. A pool pass would be good there too, past that area's limit. No other area sold
            /// out (infinite): the pool, also when this area's own distance is not known (infinite).</summary>
            public byte PassFlags(byte pool, float ownM) => SoldOutM < float.PositiveInfinity && SoldOutM <= ownM ? (byte)0 : pool;
        }

        /// <summary>One household at its first arrival: its own area and the others, by the lodges nearest to its home. Without a home every area
        /// is equally near, so a sold-out one keeps the pass good here only. Add every target lodge of every area once.</summary>
        public struct ArrivalView
        {
            public OtherAreas Others;
            public float OwnM;   // to the nearest lodge of the area the household is at
            private float2 m_Home;
            private bool m_HasHome;

            public static ArrivalView From(bool hasHome, float2 home) =>
                new ArrivalView { Others = OtherAreas.None, OwnM = hasHome ? float.PositiveInfinity : 0f, m_Home = home, m_HasHome = hasHome };

            /// <summary>A lodge of the area <paramref name="sign"/>; <paramref name="here"/> = the area the household is at.</summary>
            public void Add<T>(float2 lodge, T sign, T here, bool soldOut) where T : struct, System.IEquatable<T>
            {
                float to = m_HasHome ? SkiDayRules.DistanceXZ(m_Home, lodge) : 0f;
                if (sign.Equals(here))
                    OwnM = math.min(OwnM, to);
                else
                    Others.Add(to, false, soldOut);
            }

            public byte PassFlags(byte pool) => Others.PassFlags(pool, OwnM);

            public bool NoStands() => Others.NoStands(OwnM);
        }

        // ---- Sale window (residents' season pass) ----
        // The dates for the map's own season. The player's season months move them (SkiPassSeasonRules.SaleOf).
        // Season months (0 = the season's first month, SkiMoneyRules.SeasonFirstMonthOf: July for a December winter):
        //   0      Before   no pass sales (the season has just rolled over)
        //   1-2    Opening  the slider price
        //   3-4    Stepped  the slider price + StepPct %, snapped to the 20 step
        //   5-11   Closed   sales end (the winter): first arrivals pay day tickets
        // Each household's buy hour sits in the window (months 1-4) at 1 - sqrt(1 - u): a decreasing triangular density, so 43.75 % of the
        // households have their hour in the first month and 75 % before the step (the early-bird rush).

        public const int WindowFirstMonth = SkiMoneyRules.PresaleMonthOfSeason;   // 1
        public const int WindowMonths = 4;
        public const int StepMonth = 3;     // the first season month at the stepped price
        public const int StepPct = 15;      // Epic 2025-26: +12.8 % opening to final, Epic Local +17.5 %

        public enum SalePhase : byte { Before = 0, Opening = 1, Stepped = 2, Closed = 3 }

        /// <summary>Months since the start of the season's first month, in [0, 12): calendar months from normalizedDate × 12 (as
        /// SkiMoneyRules.MonthKey) shifted by the season's first month (1..12, clamped). A non-finite date reads 0.</summary>
        public static double SeasonPosition(float normalizedDate, int firstMonth)
        {
            double d = math.isfinite(normalizedDate) ? normalizedDate - math.floor(normalizedDate) : 0.0;
            int f = math.clamp(firstMonth, 1, SkiMoneyRules.MonthsPerYear);
            double pos = d * SkiMoneyRules.MonthsPerYear - (f - 1);
            if (pos < 0.0)
                pos += SkiMoneyRules.MonthsPerYear;
            return pos >= SkiMoneyRules.MonthsPerYear ? pos - SkiMoneyRules.MonthsPerYear : pos;
        }

        /// <summary>The sale phase at <paramref name="seasonPosition"/> (SeasonPosition).</summary>
        public static SalePhase PhaseOf(double seasonPosition)
        {
            int m = (int)math.floor(seasonPosition);
            if (m < WindowFirstMonth)
                return SalePhase.Before;
            if (m < StepMonth)
                return SalePhase.Opening;
            if (m < WindowFirstMonth + WindowMonths)
                return SalePhase.Stepped;
            return SalePhase.Closed;
        }

        /// <summary>Sales are open (Opening or Stepped).</summary>
        public static bool SaleOpen(SalePhase phase) => phase == SalePhase.Opening || phase == SalePhase.Stepped;

        /// <summary>How far the window has run, [0, 1) inside it: (position − 1) / 4. Below 0 before it, 1 or more after it.</summary>
        public static double WindowPosition(double seasonPosition) => (seasonPosition - WindowFirstMonth) / WindowMonths;

        /// <summary>The stepped pass price: the setting × (100 + StepPct) / 100, as every rise (SkiMoneyRules.RaisePassPrice).</summary>
        public static int SteppedPrice(int passPriceSetting) => SkiMoneyRules.RaisePassPrice(passPriceSetting, StepPct);

        /// <summary>The pass price a resident pays now: the setting while Opening, SteppedPrice while Stepped, 0 when sales are not open or
        /// tickets are off (a pass is judged against day tickets, SkiMoneyRules.SalePassPrice).</summary>
        public static int SalePrice(int passPriceSetting, int ticketPrice, SalePhase phase)
        {
            int open = SkiMoneyRules.SalePassPrice(passPriceSetting, ticketPrice);
            if (open <= 0)
                return 0;
            switch (phase)
            {
                case SalePhase.Opening: return open;
                case SalePhase.Stepped: return SteppedPrice(passPriceSetting);
                default: return 0;
            }
        }

        /// <summary>The household's buy hour as a window position in [0, 1): 1 − sqrt(1 − u), u a fixed hash of (household index, season) with its
        /// own salt. Front-loaded: P(b &lt; x) = 2x − x².</summary>
        public static double BuyPosition(int householdIndex, int seasonKey)
        {
            uint h;
            unchecked
            {
                h = Mix((uint)householdIndex * 0x9E3779B1u + (uint)seasonKey * 0x85EBCA6Bu + 0x42555931u);   // "BUY1"
            }
            double u = (h >> 8) * (1.0 / 16777216.0);
            return 1.0 - math.sqrt(1.0 - u);
        }

        /// <summary>The household's hour has come: its BuyPosition is at or before <paramref name="windowPosition"/>.</summary>
        public static bool HourCome(int householdIndex, int seasonKey, double windowPosition)
            => BuyPosition(householdIndex, seasonKey) <= windowPosition;

        /// <summary>The Murmur3 32-bit finalizer (the constants of SkiMoneyRules.Mix, re-stated: that one is private).</summary>
        private static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
            }
            return h;
        }
    }
}
