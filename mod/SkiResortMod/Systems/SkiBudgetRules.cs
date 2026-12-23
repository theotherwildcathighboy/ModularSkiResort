// A guest's own budget. It moves the price a guest accepts, never the price asked: the price curves read a day's worth x the budget
// (GuestWorth). Residents: income after rent over the square root of the household size, against a middle wage. Tourists: the party's money
// per person, against the average purse the game gives a new party. Both come from the game's economy parameters, so a mod or a difficulty that
// changes wages moves both sides. A value that is missing or odd gives a budget of 1 (the plain curve).
// Nobody gets a worth below 1. So on a hill with an attraction of 100 or less no guest counts as poorer than before, and a better hill comes
// to the full spread step by step, without a jump at 100.
// Each guest is judged once. A season pass is judged when it is bought, and its holder never looks at the ticket again. A destination pass is
// not judged by the budget at all: a party spends its purse during the stay and would lose the pass half way.
// Steps and Shares: the budgets of the guests who decided lately, in nine steps, so that the hub can show the average of real guests at any price.
// Pure file: Unity.Mathematics, SkiWorthRules, SkiDayRules and SkiPassPlanRules only. Mirror: hubRules.ts guestWorth / guestPriceFactor /
// guestPassDemand. Tests: tests/ResortBatch BudgetTests.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiBudgetRules
    {
        // ---- Every number of the rule ----
        /// <summary>The wage a resident's budget is measured against: the middle one of the game's five (EconomyParameterData.GetWage, 0 to 4).</summary>
        public const int WageLevel = 2;
        /// <summary>A budget of 1: residents at 0.8 of that wage, tourists at 0.55 of the average purse of a new party.</summary>
        public const double ResidentOfWage = 0.8, TouristOfPurse = 0.55;
        public const double ResidentMin = 0.7, ResidentMax = 1.4, TouristMin = 0.6, TouristMax = 1.4;
        /// <summary>The steps of the shares: 0.6, 0.7 .. 1.4. Residents first, then tourists.</summary>
        public const int Steps = 9, Rows = 2 * Steps;
        public const double StepFirst = 0.6, StepSize = 0.1;
        /// <summary>The start values count as this many decisions, and the past as at most CountMax of them.</summary>
        public const double StartCount = 200.0, CountMax = 2000.0;

        /// <summary>What a budget of 1 is, in money. 0 = not known (the budget is 1).</summary>
        public struct Refs
        {
            public double Resident, Tourist;
            public bool Known => Resident > 0.0 || Tourist > 0.0;
        }

        /// <summary>From the game's numbers: the wage of WageLevel and the average money of a new tourist party
        /// (EconomyParameterData.m_TouristInitialWealthOffset). A number that is not above 0 is not known.</summary>
        public static Refs RefsOf(int wage, int averagePurse) => new Refs
        {
            Resident = wage > 0 ? ResidentOfWage * wage : 0.0,
            Tourist = averagePurse > 0 ? TouristOfPurse * averagePurse : 0.0,
        };

        /// <summary>A resident household's budget, 0.7 to 1.4. No income yet (a household that just moved in) or no people reads 1.</summary>
        public static double Resident(int income, int rent, int size, in Refs refs)
        {
            if (income <= 0 || size <= 0 || !(refs.Resident > 0.0))
                return 1.0;
            double left = math.max(0.0, (double)income - math.max(0, rent)) / math.sqrt((double)size);
            return math.clamp(math.sqrt(left / refs.Resident), ResidentMin, ResidentMax);
        }

        /// <summary>A tourist party's budget, 0.6 to 1.4, by its money per person. No people (not known) reads 1.</summary>
        public static double Tourist(int money, int size, in Refs refs)
        {
            if (size <= 0 || !(refs.Tourist > 0.0))
                return 1.0;
            return math.clamp(math.sqrt(math.max(0, money) / (double)size / refs.Tourist), TouristMin, TouristMax);
        }

        /// <summary>What a day is worth to this guest: the area's worth x the budget, never below 1. A budget of 1 gives the area's worth, the
        /// same double.</summary>
        public static double GuestWorth(double worth, double budget)
        {
            double q = SkiWorthRules.Clean(worth);
            return budget > 0.0 && math.isfinite(budget) && budget != 1.0 ? math.max(1.0, q * budget) : q;
        }

        /// <summary>The ticket a household judges a season pass against: the area's (SkiWorthRules.PassTicket) x its worth over the area's.</summary>
        public static int PassTicket(int passTicket, double worth, double budget)
        {
            double q = SkiWorthRules.Clean(worth), g = GuestWorth(worth, budget);
            return g == q ? passTicket : (int)math.floor(passTicket * (g / q) + 0.5);
        }

        /// <summary>The pass demand of one household (SkiPassPlanRules.Demand at its own PassTicket).</summary>
        public static double PassDemand(int passPrice, int passTicket, double valueLeft, double worth, double budget)
            => SkiPassPlanRules.Demand(passPrice, PassTicket(passTicket, worth, budget), valueLeft);

        // ---- The shares of the steps ----

        /// <summary>The row a budget counts in: residents 0 to 8, tourists 9 to 17.</summary>
        public static int Row(bool tourist, double budget)
            => (tourist ? Steps : 0) + math.clamp((int)math.floor((budget - StepFirst) / StepSize + 0.5), 0, Steps - 1);

        /// <summary>The budget of a row.</summary>
        public static double RowBudget(int row) => StepFirst + StepSize * (row % Steps);

        // Measured in two cities (Corwen and Old Tappan), in percent: what the shares start from after a load, 9 residents to 1 tourist.
        private static readonly int[] StartResidents = { 0, 22, 13, 17, 14, 12, 9, 6, 7 };
        private static readonly int[] StartTourists = { 18, 10, 9, 10, 10, 9, 8, 8, 18 };

        /// <summary>The counts a load starts with. Without the game's numbers everybody has a budget of 1.</summary>
        public static double[] StartCounts(bool known)
        {
            var c = new double[Rows];
            for (int i = 0; i < Steps; i++)
            {
                c[i] = StartCount * 0.9 * (known ? StartResidents[i] / 100.0 : i == Row(false, 1.0) ? 1.0 : 0.0);
                c[Steps + i] = StartCount * 0.1 * (known ? StartTourists[i] / 100.0 : i == Row(false, 1.0) ? 1.0 : 0.0);
            }
            return c;
        }

        /// <summary>The counts as parts of 1,000. Above CountMax decisions the counts shrink first, so newer guests weigh more.</summary>
        public static int[] Shares(double[] counts)
        {
            double sum = 0.0;
            for (int i = 0; i < counts.Length; i++)
                sum += counts[i];
            var shares = new int[counts.Length];
            for (int i = 0; i < counts.Length && sum > 0.0; i++)
            {
                shares[i] = (int)math.floor(1000.0 * counts[i] / sum + 0.5);
                if (sum > CountMax)
                    counts[i] *= CountMax / sum;
            }
            return shares;
        }

        /// <summary>The average price factor of the guests in the shares (SkiDayRules.PriceFactor at each guest's worth). Without shares the
        /// plain one.</summary>
        public static double MeanPriceFactor(int[] shares, int price, int tolerance, double worth)
        {
            double sum = 0.0, all = 0.0;
            for (int i = 0; shares != null && i < shares.Length; i++)
            {
                all += shares[i];
                sum += shares[i] * SkiDayRules.PriceFactor(price, tolerance, GuestWorth(worth, RowBudget(i)));
            }
            return all > 0.0 ? sum / all : SkiDayRules.PriceFactor(price, tolerance, worth);
        }

        /// <summary>The average pass demand of the residents in the shares. Without shares the plain one.</summary>
        public static double MeanPassDemand(int[] shares, int passPrice, int passTicket, double valueLeft, double worth)
        {
            double sum = 0.0, all = 0.0;
            for (int i = 0; shares != null && i < Steps && i < shares.Length; i++)
            {
                all += shares[i];
                sum += shares[i] * PassDemand(passPrice, passTicket, valueLeft, worth, RowBudget(i));
            }
            return all > 0.0 ? sum / all : SkiPassPlanRules.Demand(passPrice, passTicket, valueLeft);
        }
    }
}
