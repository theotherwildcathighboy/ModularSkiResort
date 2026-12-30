// OperationsPrices: every price of the grooming shed, the pump house and the ski buses that is not on their prefabs. START VALUES: the economy balance
// pass sets the final ones, here and nowhere else. Pure, tests/TrailBatch runs it headless (TB-OP).
//   The buildings' own price and upkeep stand on the prefabs (SkiCatalog names them, LiftBatch CT-12 compares) and hold the first groomer or
//   pump. The game bills that upkeep. SkiOperationsSystem.Money.cs bills the bought units and shows both in the hub's Buildings cost.
//   Once the buildings are needed they carry the cost of grooming and snowmaking, so the trails keep only PerHaShare of the charge per
//   hectare (fuel, water). During the free season the trails pay as in 1.1.

namespace SkiResortMod.Systems
{
    internal static class OperationsPrices
    {
        /// <summary>One more groomer, one more pump.</summary>
        public const int GroomerBuy = 45000, PumpBuy = 40000;

        /// <summary>One more ski bus for a Ski Bus Stop. The first one comes with the stop. Its month's bill: SkiBusRules.MonthlyBill.</summary>
        public const int BusBuy = 45000;

        /// <summary>What a sold unit brings back, in percent of its price.</summary>
        public const int SellPercent = 50;

        /// <summary>A bought groomer or pump, per month.</summary>
        public const int GroomerUpkeep = 750, PumpUpkeep = 1000;

        /// <summary>The part of a unit's upkeep a switched-off building pays: the game's own rule for a switched-off building.</summary>
        public const float OffShare = 0.1f;

        /// <summary>The part of the charge per hectare (SkiRunUpkeepRates) a trail pays while its groomer or its guns come from a building.</summary>
        public const float PerHaShare = 0.25f;

        /// <summary>The month's charge per hectare that the Trail tile names for snowmaking: the part left on the trail once the buildings are
        /// needed (<paramref name="inForce"/>), else the whole rate.</summary>
        public static int SnowmakingPerHaMonth(bool inForce) =>
            inForce ? (int)System.Math.Round(SkiRunUpkeepRates.SnowmakingStepPerHaMonth * PerHaShare, System.MidpointRounding.AwayFromZero) : SkiRunUpkeepRates.SnowmakingStepPerHaMonth;

        public static int Buy(bool shed) => shed ? GroomerBuy : PumpBuy;

        public static int Sell(bool shed) => Buy(shed) / 100 * SellPercent;

        public const int BusSell = BusBuy / 100 * SellPercent;

        /// <summary>The month's upkeep of the bought units of one building (<paramref name="units"/> with the first, which the building's own
        /// upkeep holds).</summary>
        public static float UnitUpkeep(bool shed, int units, bool on) =>
            units > 1 ? (units - 1) * (shed ? GroomerUpkeep : PumpUpkeep) * (on ? 1f : OffShare) : 0f;
    }
}
