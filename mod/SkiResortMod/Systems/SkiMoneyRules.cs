// The pure money rules: lift running charge, lift tickets, season passes, lessons, lodge spend, month bookkeeping, guest-day counting.
// Consumers: SkiLiftChargeSystem, SkiLiftTicketSystem (from its Burst job), SkiGuestCounterSystem, SkiDaySystem, SkiResortStatsSystem /
// HubRules, SkiResortAttractivenessSystem (MonthKey / YearOfKey / MonthOfKey for its [cost] clock), the settings. Tests: tests/ResortBatch MoneyBatch.
// Pure file: `using System;` and `using Unity.Mathematics;` only, plus SkiCatalog consts (compile-time literals: Burst sees numbers,
// never a SkiCatalog.Lifts[…] row read here). Every method is static, allocation-free and Burst-callable (the ticket job calls
// TicketGateOf / TicketsPaid). The caller supplies the rate numbers.
// Engine notes: EngineNotes/SkiMoneyRules.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiMoneyRules
    {
        public const float LiftFixedPerMonth = SkiCatalog.FixedGrip.FixedPerMonth;
        public const float LiftPerKmPerMonth = SkiCatalog.FixedGrip.PerKmPerMonth;
        public const float LiftReducedShare = 0.25f;
        /// <summary>A held lift whose ski area has no open trail, and a lift the player closed, pay this part of their rate: a tenth, as a
        /// closed building does.</summary>
        public const float LiftClosedShare = 0.1f;
        public const int TicketPriceDefault = 100; // the ski-day price factor at 100 is 0.7 (residents and tourists alike; only a season pass holder skips it)
        public const int TicketPriceMax = 500;
        public const int TicketPriceStep = 5;
        // time (TimeSystem.kTicksPerDay, Game.Simulation/TimeSystem.cs:18). The ECS systems assert it at arm time
        public const int TicksPerDay = 262144;
        public const int MonthsPerYear = 12;

        // Not bound to the UI (LiftRow.billedReduced and billedClosed are): no gate-rule R17 entry.
        public enum LiftBilling : byte { Full = 0, NoPower = 1, Unfinished = 2, NoOpenRun = 3, ClosedByPlayer = 4 }
        public enum TicketGate : byte { Open = 0, Off = 1, NoEfficiency = 2, NothingOpen = 3, NotKnownYet = 4 }

        public static bool LiftOperating(bool complete, bool powered) => complete && powered;

        /// <summary>Precedence: unfinished, then no power, then no counted run in the lift's ski area (areaRunOpen from LiftAreaRunOpen).
        /// Any billing but Full bills LiftReducedShare, one that PaysClosedShare LiftClosedShare.</summary>
        public static LiftBilling LiftBillingOf(bool complete, bool powered, bool areaRunOpen)
            => !complete ? LiftBilling.Unfinished : !powered ? LiftBilling.NoPower
               : areaRunOpen ? LiftBilling.Full : LiftBilling.NoOpenRun;

        /// <summary>The billing of the lift charge. Power never reduces the upkeep, so this is LiftBillingOf(complete, powered: true,
        /// areaRunOpen). The result is Unfinished, else NoOpenRun when the area has no counted run, else Full. It takes no power argument on purpose.</summary>
        public static LiftBilling LiftUpkeepBillingOf(bool complete, bool areaRunOpen)
            => LiftBillingOf(complete, true, areaRunOpen);

        /// <summary>The lift charge's billing: a lift bills in full only while it can run. Unfinished; else ClosedByPlayer while the player's
        /// close holds it (<paramref name="playerHeld"/>, LiftClosedRule.PlayerHeld); else NoOpenRun while held for its closed ski area
        /// (<paramref name="areaOpenForBilling"/> false, LiftClosedRule.AreaOpenForBilling); else NoPower once it has had no power past the
        /// debounce (<paramref name="noPowerHeld"/>, LiftClosedRule.NoPowerHeld); else Full. The two closed ones come first because they are
        /// the lowest rate: a missing power line never makes a closed lift dearer. A power blip shorter than the debounce keeps the full
        /// rate.</summary>
        public static LiftBilling LiftChargeBillingOf(bool complete, bool noPowerHeld, bool areaOpenForBilling, bool playerHeld = false)
            => complete && playerHeld ? LiftBilling.ClosedByPlayer
               : complete && !areaOpenForBilling ? LiftBilling.NoOpenRun : LiftBillingOf(complete, !noPowerHeld, true);

        /// <summary>The lift is closed, by the season or by the player: it pays the closed share (a tenth), not the reduced one.</summary>
        public static bool PaysClosedShare(LiftBilling billing) => billing == LiftBilling.NoOpenRun || billing == LiftBilling.ClosedByPlayer;

        /// <summary>The lift's ski area has a counted run, for billing. Unknown reads true (full rate): not linked, no score yet, or the
        /// area's first score after a load still held.</summary>
        public static bool LiftAreaRunOpen(bool linked, bool scoreKnown, bool writeHeld, int runsCounted)
            => !linked || !scoreKnown || writeHeld || runsCounted > 0;

        /// <summary>LiftFixedPerMonth + LiftPerKmPerMonth × km. A negative or non-finite length counts as 0 m. The fixed-grip row's
        /// LiftFullRate(lengthM, LiftFixedPerMonth, LiftPerKmPerMonth).</summary>
        public static float LiftFullRate(float lengthM)
            => LiftFullRate(lengthM, LiftFixedPerMonth, LiftPerKmPerMonth);

        public static float LiftRate(LiftBilling billing, float lengthM)
            => LiftRate(billing, lengthM, LiftFixedPerMonth, LiftPerKmPerMonth);

        /// <summary>The lift type's full rate, fixedPerMonth + perKmPerMonth × km (LiftTypeDef.FixedPerMonth / PerKmPerMonth, supplied by
        /// the caller). A negative or non-finite length counts as 0 m. A negative or non-finite rate part counts as 0.</summary>
        public static float LiftFullRate(float lengthM, float fixedPerMonth, float perKmPerMonth)
        {
            float m = math.isfinite(lengthM) && lengthM > 0f ? lengthM : 0f;
            float fixedPart = math.isfinite(fixedPerMonth) && fixedPerMonth > 0f ? fixedPerMonth : 0f;
            float perKm = math.isfinite(perKmPerMonth) && perKmPerMonth > 0f ? perKmPerMonth : 0f;
            return fixedPart + perKm * m / 1000f;
        }

        /// <summary>LiftRate with the lift type's two rate numbers. A closed lift (PaysClosedShare) bills LiftClosedShare of the full rate,
        /// every other billing but Full LiftReducedShare.</summary>
        public static float LiftRate(LiftBilling billing, float lengthM, float fixedPerMonth, float perKmPerMonth)
            => LiftRate(billing, lengthM, fixedPerMonth, perKmPerMonth, LiftClosedShare);

        /// <summary>LiftRate with the type's share for a closed lift (<paramref name="noOpenRunShare"/>, LiftClosedRule.NoOpenRunShare).
        /// Unfinished and NoPower keep LiftReducedShare. A share that is not finite or not in 0..1 reads LiftReducedShare.</summary>
        public static float LiftRate(LiftBilling billing, float lengthM, float fixedPerMonth, float perKmPerMonth, float noOpenRunShare)
        {
            float full = LiftFullRate(lengthM, fixedPerMonth, perKmPerMonth);
            if (billing == LiftBilling.Full)
                return full;
            float share = PaysClosedShare(billing) && math.isfinite(noOpenRunShare) && noOpenRunShare >= 0f && noOpenRunShare <= 1f
                ? noOpenRunShare
                : LiftReducedShare;
            return share * full;
        }

        public const int LodgeSpendDefault = SkiCatalog.LodgeSpend.Default;
        public const int LodgeSpendMax = SkiCatalog.LodgeSpend.Max;
        public const int LodgeSpendStep = SkiCatalog.LodgeSpend.Step;

        /// <summary>The slider value clamped to 0..LodgeSpendMax (the settings file can hold anything).</summary>
        public static int ClampLodgeSpend(int v) => math.clamp(v, 0, LodgeSpendMax);

        /// <summary>What Mod.MigrateSettings adds, once, to a lodge spend the player had set (the default rose by as much).</summary>
        public const int LodgeSpendRaise = 50;

        /// <summary>The one-time move of a stored lodge spend to the scale with the smaller tier multipliers: 0 stays 0 (off), the new default
        /// stays (the options file stores no default, so this is a player who never moved the slider), any other value gets LodgeSpendRaise,
        /// at most LodgeSpendMax. Only Mod.MigrateSettings calls it.</summary>
        public static int LodgeSpendFromOldScale(int stored)
            => stored <= 0 ? 0 : stored == LodgeSpendDefault ? stored : (int)math.min((long)stored + LodgeSpendRaise, LodgeSpendMax);

        /// <summary>Spend per person at one lodge: floor(setting × multiplier + 0.5) (LodgeDef.SpendMultiplier: A-frame
        /// and hut 1, chalet 1.25, summit and grand 1.75). The result is 0 when the setting is not &gt; 0 or the multiplier is not &gt; 0.</summary>
        public static int LodgeSpendOf(int setting, float multiplier)
            => setting <= 0 || !(multiplier > 0f) ? 0 : (int)math.floor(setting * multiplier + 0.5f);

        /// <summary>The lodge spend at the day ticket price in force: the setting is the spend per guest at the DEFAULT
        /// ticket (<see cref="TicketPriceDefault"/>), and the spend follows the ticket on a damped curve: floor(setting x multiplier x sqrt(ticket / default) + 0.5).
        /// At the default ticket it equals <see cref="LodgeSpendOf(int, float)"/>. 0 when the setting, the multiplier or the ticket price is not &gt; 0
        /// (tickets off: no gate, no spend). Computed in double. At the default ticket the root is exactly 1, so the result is the 2-argument one.</summary>
        public static int LodgeSpendOf(int setting, float multiplier, int ticketPrice)
        {
            if (setting <= 0 || !(multiplier > 0f) || ticketPrice <= 0)
                return 0;
            double v = (double)setting * multiplier * math.sqrt((double)ClampTicketPrice(ticketPrice) / TicketPriceDefault);
            return (int)math.floor(v + 0.5);
        }

        /// <summary>The lunch share of the lodge spend, in percent (SkiCatalog.LodgeSpend.LunchPercent).</summary>
        public const int LunchSpendPercent = SkiCatalog.LodgeSpend.LunchPercent;

        /// <summary>The lunch part of one guest's lodge spend at a lodge of this tier: LodgeSpendOf rounded to LunchSpendPercent
        /// (half away from zero). Booked at the lodge where the guest lunches (or, with no lunch on the hill, at the arrival lodge when the
        /// lunch window closes).</summary>
        public static int LunchSpendOf(int setting, float multiplier, int ticketPrice)
        {
            int full = LodgeSpendOf(setting, multiplier, ticketPrice);
            return full <= 0 ? 0 : (full * LunchSpendPercent + 50) / 100;
        }

        /// <summary>What a paying guest spends at the arrival lodge on arrival. With <paramref name="lunchLater"/> (the lunch break
        /// on and the lunch window still open) the arrival part only: LodgeSpendOf less LunchSpendOf of the same lodge, so arrival plus
        /// lunch at one lodge is exactly LodgeSpendOf. Without it the whole spend.</summary>
        public static int ArrivalSpendOf(int setting, float multiplier, int ticketPrice, bool lunchLater)
        {
            int full = LodgeSpendOf(setting, multiplier, ticketPrice);
            return lunchLater ? full - LunchSpendOf(setting, multiplier, ticketPrice) : full;
        }

        /// <summary>Diagnostics only: a household owes <paramref name="owed"/> lunches, <paramref name="outings"/> of them by tourists
        /// on an outing (a CoordinatedMeeting party: never a claimed ski day, so never in lift custody and never at lunch on the hill). One
        /// of its skiers sits down for lunch on the hill: the lunch is taken from a guest that is not on an outing first. Returns the outing
        /// guests still owed (0 to owed - 1).</summary>
        public static int OutingsOwedAfterHillLunch(int owed, int outings) => math.clamp(outings, 0, math.max(0, owed - 1));

        /// <summary>Paying guests of a household that also spend at the lodge: min(paid, money left after the tickets /
        /// spend per person), never into debt. The result is 0 when any input is not &gt; 0.</summary>
        public static int SpendPaid(int paidPeople, int spendPerPerson, int moneyAfterTickets)
            => paidPeople <= 0 || spendPerPerson <= 0 || moneyAfterTickets <= 0
                ? 0
                : math.min(paidPeople, moneyAfterTickets / spendPerPerson);

        public static float MonthFrames(int daysPerYear) => (float)TicksPerDay * math.max(1, daysPerYear) / MonthsPerYear;

        // A developer time jump moves the clock, not the frame counter. So a jump that lands exactly one month later rolls a month that
        // was barely simulated. Such a month is partial.
        /// <summary>A month counts as full from this share of its frames simulated on. One "+1 h" press keeps a month full at 95.8 %. Two
        /// make it partial.</summary>
        public const float FullMonthShare = 0.95f;

        /// <summary>Fewer than FullMonthShare × MonthFrames(daysPerYear) frames simulated (double compare, so a
        /// large frame count loses no precision).</summary>
        public static bool IsShortMonth(uint framesSimulated, int daysPerYear)
            => (double)framesSimulated < (double)FullMonthShare * MonthFrames(daysPerYear);

        public static int SimulatedPct(uint framesSimulated, int daysPerYear)
            => (int)math.min(100.0, math.floor(100.0 * framesSimulated / MonthFrames(daysPerYear)));

        /// <summary>The upkeep's accrual: carry += rate × elapsed / month. It returns the whole credits to debit
        /// and keeps the fraction. A rate that is not > 0 accrues nothing.</summary>
        public static int Accrue(ref float carry, float monthlyRate, uint elapsedFrames, int daysPerYear)
        {
            if (!(monthlyRate > 0f)) return 0;
            carry += monthlyRate * (elapsedFrames / MonthFrames(daysPerYear));
            int debit = (int)carry;
            carry -= debit;
            return debit;
        }

        public static double AccruedShare(float monthlyRate, uint elapsedFrames, int daysPerYear)
            => monthlyRate > 0f ? (double)monthlyRate * elapsedFrames / MonthFrames(daysPerYear) : 0.0;

        public static int ClampTicketPrice(int price) => math.clamp(price, 0, TicketPriceMax);

        /// <summary>A sent ticket price (triggers setAreaTicket and setTicketPrice), as the Options slider stores it: clamped to
        /// 0-TicketPriceMax and snapped to the nearest TicketPriceStep (half up). Mirrors hubRules.ts snapTicketPrice.</summary>
        public static int SnapTicketPrice(int price)
            => math.min(TicketPriceMax, (ClampTicketPrice(price) + TicketPriceStep / 2) / TicketPriceStep * TicketPriceStep);

        /// <summary>The automatic ticket of an area: its attraction with everything open, at least TicketPriceDefault. Rounded down to the
        /// slider's step, so a group of tourists still accepts it in full (SkiDayRules.PartyPriceFactor). 0 = the attraction is not known yet.</summary>
        public static int AutoTicket(int attraction)
            => math.clamp(attraction / TicketPriceStep * TicketPriceStep, TicketPriceDefault, TicketPriceMax);

        /// <summary>An options file from before the automatic ticket: it starts automatic only at the untouched default. Every other price, 0
        /// included, is the player's and stays.</summary>
        public static bool AutoTicketFromOld(int storedPrice) => storedPrice == TicketPriceDefault;

        /// <summary>Tickets need a counted open run. runStateKnown = a score is present AND not in the first-write hold. Callers: the ticket
        /// job, the gate watch, the hub. Free entry during a load hold is accepted (at most RatingHoldMaxTicks = 1,024 ticks = 16,384 frames).</summary>
        public static TicketGate TicketGateOf(int price, float efficiency, bool runStateKnown, int openRuns)
        {
            if (price <= 0) return TicketGate.Off;
            if (!(efficiency > 0f)) return TicketGate.NoEfficiency;
            if (!runStateKnown) return TicketGate.NotKnownYet;
            return openRuns > 0 ? TicketGate.Open : TicketGate.NothingOpen;
        }

        /// <summary>The sightseeing fare in percent of the area's day ticket: a tram ride is one round trip for the view, not a day of
        /// laps (without it a summer tram carries sightseers for free and bills its running cost in full).</summary>
        public const int SightseeingFarePercent = 50;

        /// <summary>A tram sells sightseeing rides (its lodges join SkiLiftChargeSystem.TakesSightseers) only while it can carry them:
        /// complete, a Shuttle with a lodge in reach (tramIntake), not held for power, inside its lift hours and not closed by the
        /// player (Close lift at either station). A closed or sleeping tram sells no fare.</summary>
        public static bool TramSellsRides(bool complete, bool shuttle, bool tramIntake, bool noPowerHeld, bool outOfHours, bool playerClosed) =>
            complete && shuttle && tramIntake && !noPowerHeld && !outOfHours && !playerClosed;

        /// <summary>What a guest arriving at a lodge a running tram serves (SkiLiftChargeSystem.TakesSightseers) pays while no trail is
        /// open (gate NothingOpen: the summer, a closed hill): SightseeingFarePercent of the area's ticket, snapped to TicketPriceStep
        /// (half up), at least one step. 0 at any other gate (Open sells the ski ticket; Off, NoEfficiency and NotKnownYet sell
        /// nothing), away from a tram's lodge, or with tickets off (price 0). Burst-safe.</summary>
        public static int SightseeingFare(TicketGate gate, bool tramLodge, int ticketPrice)
        {
            if (gate != TicketGate.NothingOpen || !tramLodge || ticketPrice <= 0)
                return 0;
            int half = (ticketPrice * SightseeingFarePercent + 50) / 100;
            return math.max(TicketPriceStep, (half + TicketPriceStep / 2) / TicketPriceStep * TicketPriceStep);
        }

        public static int TicketsPaid(int people, int price, int householdMoney)
        {
            if (people <= 0 || price <= 0 || householdMoney <= 0) return 0;
            return math.min(people, householdMoney / price);
        }

        // Legacy (1.0.0-1.0.1): the pass was priced in lift tickets (Options SeasonPassMultiplier). Kept for the one-shot Options migration
        // to SeasonPassPrice (PassPriceFromMultiplier, Mod.MigrateSettings) only.
        public const int PassMultiplierMin = 2;
        public const int PassMultiplierMax = 10;
        public const int PassMultiplierDefault = 4;
        // Season pass price: automatic (AutoPassPrice), or the player's money (Options SeasonPassPrice, the hub's pass slider): 20-3,000, step
        // 20. The top covers 6 x the dearest ticket (500), where a full hill earns the most. Passes off stays SeasonPassShare 0.
        public const int PassPriceMin = 20;
        public const int PassPriceMax = 3000;
        public const int PassPriceStep = 20;
        public const int PassRiseTop = 2000;   // a rise of the plan ends here (RaisePassPrice), so a plan sells at the prices it was made with
        /// <summary>The Options value for the automatic price, and its default.</summary>
        public const int PassPriceAuto = 0;
        /// <summary>The automatic price in day tickets: while the pass limit binds, a price of 6 tickets earns the most. It ends at PassAutoMax:
        /// many households do not hold more cash than that.</summary>
        public const int PassAutoTickets = 6, PassAutoMax = 1200;
        /// <summary>The automatic price at the default ticket of 100: what an area without a ticket of its own to judge by shows.</summary>
        public const int PassPriceDefault = 600;
        // Pass demand: judged against day tickets. Every household that would buy at the share buys up to
        // PassFullAt x the ticket price. Above it, each further ticket's worth takes 1/PassSpan of the share off: (12 t - p) / 8 t.
        public const int PassFullAt = 4;   // = the default multiplier: a default city sells passes at 4 x the ticket
        public const int PassSpan = 8;     // 8 x the ticket = 50 %, 10 x = 25 %
        public const int PassShareMax = 100;
        public const int PassShareStep = 5;
        public const int PassShareDefault = 50;   // 0 = passes off
        /// <summary>The ski season of a map with a December winter starts with this calendar month (1..12): July. Months 7..12 belong to
        /// the year, 1..6 to the year before, so December and the following March share a season key.</summary>
        public const int SeasonFirstMonth = 7;
        /// <summary>A season starts this many months before the climate's winter, so one winter never spans two season keys. Examples: July for a
        /// December winter, January for a June winter.</summary>
        public const int SeasonMonthsBeforeWinter = 5;
        /// <summary>SkiSeasonPass.Flags bit: the household was asked this season and did not buy (rolled out or could not pay).</summary>
        public const byte PassFlagDeclined = 1;
        /// <summary>With PassFlagDeclined: a second area asked it too (SkiPassPlanRules.AsksOnceMore), so nobody asks again this season.</summary>
        public const byte PassFlagAskedTwice = 2;
        /// <summary>The pre-season pass sale runs from this month of the season on (0 = its first month): August for a December winter.</summary>
        public const int PresaleMonthOfSeason = 1;

        /// <summary>The pre-season pass sale is due in calendar <paramref name="month"/> (1..12) of a season that starts with
        /// <paramref name="firstMonth"/>: from PresaleMonthOfSeason on, to the end of the season. It needs nothing open: the households buy
        /// for the coming season.</summary>
        public static bool PresaleDue(int month, int firstMonth)
        {
            int m = math.clamp(month, 1, MonthsPerYear), f = math.clamp(firstMonth, 1, MonthsPerYear);
            return (m - f + MonthsPerYear) % MonthsPerYear >= PresaleMonthOfSeason;
        }

        public enum PassSaleResult : byte { NotEligible = 0, Declined = 1, Bought = 2, CannotPay = 3 }
        public enum PassStanding : byte { None = 0, Holder = 1, Declined = 2 }

        /// <summary>The ski-season year of <paramref name="year"/> + calendar <paramref name="month"/> (1..12, clamped): the
        /// year from July on, else the year before.</summary>
        public static int SeasonKeyOf(int year, int month)
            => math.clamp(month, 1, MonthsPerYear) >= SeasonFirstMonth ? year : year - 1;

        public static int SeasonKeyOfDate(int year, float normalizedDate)
            => SeasonKeyOf(year, MonthOfKey(MonthKey(year, normalizedDate)));

        /// <summary>The season's first calendar month (1..12) for a winter starting at <paramref name="winterStart"/> (normalized year, wraps).
        /// A value that is not finite reads the December winter.</summary>
        public static int SeasonFirstMonthOf(float winterStart)
        {
            if (!math.isfinite(winterStart))
                return SeasonFirstMonth;
            float w = winterStart - math.floor(winterStart);
            int winterMonth0 = (int)math.round(w * MonthsPerYear) % MonthsPerYear;
            return (winterMonth0 - SeasonMonthsBeforeWinter + MonthsPerYear) % MonthsPerYear + 1;
        }

        /// <summary>SeasonKeyOf for a season starting with calendar month <paramref name="firstMonth"/> (1..12, clamped): the year from
        /// that month on, else the year before. firstMonth 1: always the year itself.</summary>
        public static int SeasonKeyOf(int year, int month, int firstMonth)
            => math.clamp(month, 1, MonthsPerYear) >= math.clamp(firstMonth, 1, MonthsPerYear) ? year : year - 1;

        public static int SeasonKeyOfDate(int year, float normalizedDate, int firstMonth)
            => SeasonKeyOf(year, MonthOfKey(MonthKey(year, normalizedDate)), firstMonth);

        public static int ClampPassMultiplier(int v) => math.clamp(v, PassMultiplierMin, PassMultiplierMax);

        /// <summary>A pass price as the setting stores it: snapped to the nearest PassPriceStep (half up) and clamped to PassPriceMin..Max.</summary>
        public static int ClampPassPrice(int v)
        {
            long snapped = v < 0 ? 0 : ((long)v + PassPriceStep / 2) / PassPriceStep * PassPriceStep;
            return (int)math.clamp(snapped, (long)PassPriceMin, (long)PassPriceMax);
        }

        /// <summary>The Options price as stored: PassPriceAuto, or a price (ClampPassPrice).</summary>
        public static int ClampPassSetting(int v) => v <= PassPriceAuto ? PassPriceAuto : ClampPassPrice(v);

        /// <summary>The automatic early price of an area: PassAutoTickets x the ticket its pass is judged against (AreaPrice.SeasonTicket), snapped
        /// to the step, at most PassAutoMax. Without a ticket (tickets off) PassPriceDefault.</summary>
        public static int AutoPassPrice(int seasonTicket)
            => seasonTicket <= 0 ? PassPriceDefault : ClampPassPrice(math.min(seasonTicket, PassAutoMax / PassAutoTickets) * PassAutoTickets);

        /// <summary>A pass price after one rise of <paramref name="pct"/> percent: half up, snapped to the step. A rise never goes above PassRiseTop, and an
        /// early price above that stays as it is.</summary>
        public static int RaisePassPrice(int price, int pct)
        {
            int from = ClampPassPrice(price);
            long v = ((long)from * (100 + pct) + 50) / 100;
            return math.min(ClampPassPrice((int)math.min(v, (long)int.MaxValue)), math.max(from, PassRiseTop));
        }

        /// <summary>The Options migration (1.0.2): the old SeasonPassMultiplier x the lift ticket price, as a SeasonPassPrice. A ticket price of 0
        /// (tickets off) uses the default ticket. A multiplier the player never changed is no choice of a price: automatic.</summary>
        public static int PassPriceFromMultiplier(int multiplier, int ticketPrice)
        {
            if (multiplier == PassMultiplierDefault)
                return PassPriceAuto;
            int ticket = ticketPrice > 0 ? ClampTicketPrice(ticketPrice) : TicketPriceDefault;
            return ClampPassPrice(ClampPassMultiplier(multiplier) * ticket);
        }

        /// <summary>What a pass sells at now: the clamped price, locked at the sale. 0 when the ticket price is not &gt; 0: a pass is judged
        /// against day tickets, so with tickets off no pass is sold (as in 1.0.1).</summary>
        public static int SalePassPrice(int passPriceSetting, int ticketPrice)
            => ticketPrice <= 0 ? 0 : ClampPassPrice(passPriceSetting);

        /// <summary>Pass demand: clamp01(((PassFullAt + PassSpan) x ticket - price) / (PassSpan x ticket)). 1 up to 4 x the ticket price, 0.5 at
        /// 8 x, 0.25 at 10 x. 0 with no ticket price or no pass price (nothing is sold). Exact in long before the one division.</summary>
        public static double PassFactor(int passPrice, int ticketPrice)
        {
            if (ticketPrice <= 0 || passPrice <= 0)
                return 0.0;
            long num = (long)(PassFullAt + PassSpan) * ticketPrice - passPrice;
            long den = (long)PassSpan * ticketPrice;
            return num >= den ? 1.0 : num <= 0 ? 0.0 : num / (double)den;
        }
        public static int ClampPassShare(int v) => math.clamp(v, 0, PassShareMax);

        /// <summary>The pass price: multiplier × the day-ticket price at the moment of sale (multiplier clamped to
        /// PassMultiplierMin..Max). It is 0 when the ticket price is not &gt; 0 (no pass without a ticket to price it by).</summary>
        public static int PassPrice(int multiplier, int ticketPrice)
            => ticketPrice <= 0 ? 0 : (int)math.min((long)ClampPassMultiplier(multiplier) * ticketPrice, (long)int.MaxValue);

        /// <summary>The Murmur3 32-bit finalizer shared by PassRoll, LessonRoll and PresaleUniform (each builds its own pre-image).</summary>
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

        /// <summary>The household's one roll of the season: true with probability sharePct/100. A fixed integer hash of the
        /// household entity index and the season key (no state) decides it. The same inputs give the same answer on every call and
        /// after a load. share &lt;= 0 never, &gt;= 100 always. Rolling at a lower share implies the same household rolls
        /// true at every higher one.</summary>
        public static bool PassRoll(int householdIndex, int seasonKey, int sharePct)
        {
            if (sharePct <= 0)
                return false;
            if (sharePct >= PassShareMax)
                return true;
            return PassHash(householdIndex, seasonKey) % 100u < (uint)sharePct;
        }

        private static uint PassHash(int householdIndex, int seasonKey)
        {
            uint h;
            unchecked
            {
                h = (uint)householdIndex * 0x9E3779B1u + (uint)seasonKey * 0x85EBCA6Bu + 0x27D4EB2Fu;
            }
            return Mix(h);
        }

        /// <summary>The roll with pass demand (1.0.2): true with probability share/100 x factor. At factor 1 it is the 3-argument PassRoll bit
        /// for bit (an old save's undecided households roll as before at a price up to 4 tickets). Below 1 the hash also gives a fraction
        /// inside its percent, u = (H % 100 + (H / 100 % 1000) / 1000) / 100, and the household buys if u &lt; share/100 x factor. So the
        /// buyers are nested: a household that buys at a price also buys at every lower price.</summary>
        public static bool PassRoll(int householdIndex, int seasonKey, int sharePct, double factor)
        {
            if (sharePct <= 0 || !(factor > 0.0))
                return false;
            if (factor >= 1.0)
                return PassRoll(householdIndex, seasonKey, sharePct);
            uint m = PassHash(householdIndex, seasonKey);
            double u = (m % 100u + (m / 100u % 1000u) / 1000.0) / 100.0;
            return u < math.min(sharePct, PassShareMax) / 100.0 * factor;
        }

        /// <summary>What the household's SkiSeasonPass says for <paramref name="seasonKey"/>. None: it has no component, or the
        /// component is of another season (an older pass counts as absent). Declined: it has PassFlagDeclined. Else Holder.</summary>
        public static PassStanding PassStandingOf(bool hasComponent, int storedSeasonKey, byte flags, int seasonKey)
            => !hasComponent || storedSeasonKey != seasonKey ? PassStanding.None
               : (flags & PassFlagDeclined) != 0 ? PassStanding.Declined : PassStanding.Holder;

        /// <summary>The first-arrival decision for a household with no pass standing this season (job-callable):
        /// - NotEligible when it is not a resident, the share is not &gt; 0 or the price is not &gt; 0.
        /// - Declined when the roll fails.
        /// - Bought when the roll succeeds and the household has at least the price (never into debt).
        /// - Else CannotPay.
        /// Callers store Declined for both Declined and CannotPay (not asked again this season).</summary>
        public static PassSaleResult PassSale(bool resident, int sharePct, int householdIndex, int seasonKey, int passPrice, int householdMoney)
            => PassSale(resident, sharePct, householdIndex, seasonKey, passPrice, householdMoney, 1.0);

        /// <summary>As PassSale, with pass demand (1.0.2): the roll is PassRoll(..., factor), factor = PassFactor(pass price, ticket price).</summary>
        public static PassSaleResult PassSale(bool resident, int sharePct, int householdIndex, int seasonKey, int passPrice, int householdMoney,
                                              double factor)
        {
            if (!resident || sharePct <= 0 || passPrice <= 0)
                return PassSaleResult.NotEligible;
            if (!PassRoll(householdIndex, seasonKey, sharePct, factor))
                return PassSaleResult.Declined;
            return householdMoney >= passPrice ? PassSaleResult.Bought : PassSaleResult.CannotPay;
        }

        // Ski-school lessons: a counted arrival at an OPEN gate of a ski area whose sign has an ACTIVE ski school.
        // Each person counted takes a lesson with probability LessonShare % x LessonFactor (1 at the default price), decided by a stateless hash of (household index, day key, person index).
        // The lesson costs the area's own price, else LessonMultiplier × the day ticket now. It is taken from what the household has left after the ticket / pass (never
        // into debt). The lesson is booked exactly like tickets. Called from the ticket job (Burst).
        public const int LessonShareMax = 50;
        public const int LessonShareStep = 5;
        public const int LessonShareDefault = 30; // 0 = lessons off
        public const float LessonMultiplierMin = 1.0f;
        public const float LessonMultiplierMax = 3.0f;
        public const float LessonMultiplierStep = 0.5f;
        public const float LessonMultiplierDefault = 1.5f;
        /// <summary>A household never has more people than this in a counted arrival. LessonsTaken stops here (a guard, not a rule).</summary>
        public const int LessonPeopleGuard = 64;

        public static int ClampLessonShare(int v) => math.clamp(v, 0, LessonShareMax);

        /// <summary>The multiplier clamped to 1.0..3.0. A non-finite value reads the default (the settings file can hold anything).</summary>
        public static float ClampLessonMultiplier(float v)
            => !math.isfinite(v) ? LessonMultiplierDefault : math.clamp(v, LessonMultiplierMin, LessonMultiplierMax);

        /// <summary>The lesson price: floor(multiplier × the day ticket now + 0.5), the multiplier clamped. It is 0 when the ticket price is not &gt; 0.</summary>
        public static int LessonPrice(float multiplier, int ticketPrice)
            => ticketPrice <= 0 ? 0 : (int)math.min(math.floor((double)ClampLessonMultiplier(multiplier) * ticketPrice + 0.5), (double)int.MaxValue);

        /// <summary>The step and the lowest value of an area's own lesson price. Mirrors hubRules.ts LESSON_PRICE_STEP.</summary>
        public const int LessonPriceStep = 5;

        /// <summary>The most a lesson can cost: this many default prices (the area's LessonPrice). Demand there is the ticket curve's lowest, 0.2.
        /// Mirrors hubRules.ts LESSON_PRICE_SPAN.</summary>
        public const int LessonPriceSpan = 2;

        /// <summary>The highest own lesson price at a default price, 0 with tickets off. Mirrors hubRules.ts lessonPriceMax.</summary>
        public static int LessonPriceMax(int defaultPrice) => defaultPrice <= 0 ? 0 : (int)math.min((long)LessonPriceSpan * defaultPrice, (long)int.MaxValue);

        /// <summary>An own lesson price as the hub stores it: in steps of LessonPriceStep (half up), at least one step, at most LessonPriceMax.</summary>
        public static int SnapLessonPrice(int price, int defaultPrice)
        {
            int most = math.max(LessonPriceStep, LessonPriceMax(defaultPrice) / LessonPriceStep * LessonPriceStep);
            return math.clamp((math.clamp(price, 0, most) + LessonPriceStep / 2) / LessonPriceStep * LessonPriceStep, LessonPriceStep, most);
        }

        /// <summary>What a lesson costs at an area: its own price, held to LessonPriceMax when the ticket got cheaper, else multiplier × ticket.
        /// 0 with tickets off.</summary>
        public static int AreaLessonPrice(bool own, int ownPrice, float multiplier, int ticketPrice)
        {
            int normal = LessonPrice(multiplier, ticketPrice);
            return normal <= 0 || !own ? normal : math.clamp(ownPrice, LessonPriceStep, math.max(LessonPriceStep, LessonPriceMax(normal)));
        }

        // Lesson demand, a straight line like PassFactor, in default prices: 1 at the default price, 0.2 at twice it, at most 1.2 (from 0.75 of
        // it down). Income (price x demand) peaks at 1.125 default prices. Mirrors hubRules.ts lessonFactor.
        public const int LessonCurveAt0 = 9;
        public const int LessonCurveSlope = 4;
        public const int LessonCurveUnit = 5;
        public const double LessonFactorMax = 1.2;

        /// <summary>Lesson demand at a price: ((LessonCurveAt0 x default - LessonCurveSlope x price) / (LessonCurveUnit x default)), held between 0
        /// and LessonFactorMax. Exactly 1 at the default price. 0 without a price. Exact in long before the one division.</summary>
        public static double LessonFactor(int lessonPrice, int defaultPrice)
        {
            if (lessonPrice <= 0 || defaultPrice <= 0)
                return 0.0;
            long num = (long)LessonCurveAt0 * defaultPrice - (long)LessonCurveSlope * lessonPrice;
            long den = (long)LessonCurveUnit * defaultPrice;
            return num <= 0 ? 0.0 : math.min(LessonFactorMax, num / (double)den);
        }

        /// <summary>One person's roll: true with probability sharePct/100. The roll is a fixed integer hash (pre-image constants different
        /// from PassRoll's). Its inputs are the household entity index, the day key (SkiDayRules.DayKey) and the person's index within the arrival.
        /// The same inputs give the same answer on every call. share &lt;= 0 never, &gt;= 100 always. It is monotone in the share.</summary>
        public static bool LessonRoll(int householdIndex, int dayKey, int personIndex, int sharePct)
            => LessonRoll(householdIndex, dayKey, personIndex, sharePct, 1.0);

        /// <summary>As LessonRoll, with the share x demand (LessonFactor), in hundredths of a percent. The whole percent of the hash leads, so a
        /// demand of 1 gives the plain roll for every person. Monotone in the demand too.</summary>
        public static bool LessonRoll(int householdIndex, int dayKey, int personIndex, int sharePct, double demand)
        {
            if (sharePct <= 0 || !(demand > 0.0))
                return false;
            uint limit = (uint)math.floor(math.min(100, sharePct) * math.min(demand, LessonFactorMax) * 100.0 + 0.5);
            if (limit >= 10000u)
                return true;
            uint h;
            unchecked
            {
                h = (uint)householdIndex * 0x9E3779B1u + (uint)dayKey * 0x7FEB352Du + (uint)personIndex * 0x846CA68Bu + 0x165667B1u;
            }
            uint m = Mix(h);
            return m % 100u * 100u + m / 100u % 100u < limit;
        }

        /// <summary>People of one arrival (0..LessonPeopleGuard) whose roll succeeds: one lesson per person at most.</summary>
        public static int LessonsTaken(int people, int householdIndex, int dayKey, int sharePct)
            => LessonsTaken(people, householdIndex, dayKey, sharePct, 1.0);

        /// <summary>As LessonsTaken, at a lesson demand (LessonFactor).</summary>
        public static int LessonsTaken(int people, int householdIndex, int dayKey, int sharePct, double demand)
        {
            int n = math.min(math.max(0, people), LessonPeopleGuard);
            int taken = 0;
            for (int p = 0; p < n; p++)
            {
                if (LessonRoll(householdIndex, dayKey, p, sharePct, demand))
                    taken++;
            }
            return taken;
        }

        /// <summary>An arrival takes no lesson when it is a resident who already took one today (SkiLiftTicketSystem's takers of the day).
        /// A resident arrives at every new on-site spell, and the lesson roll is per household and day, so the same yes paid twice. A tourist
        /// party is counted once a day per area already.</summary>
        public static bool LessonAlreadyTaken(bool tourist, bool residentTookOneToday) => !tourist && residentTookOneToday;

        public static int LessonsPaid(int taken, int lessonPrice, int moneyAfter)
            => taken <= 0 || lessonPrice <= 0 || moneyAfter <= 0 ? 0 : math.min(taken, moneyAfter / lessonPrice);

        // Pre-season pass sale: once per (ski area, season), at the first ticket tick in which the area's gate is Open.
        // Every resident household in the pool rolls ONE deterministic roll. The pool: within reach of the area, no SkiSeasonPass standing this season.
        // The roll runs against p = PassShare % × SkiDayRules.Chance(resident, openShare 1, powder 0, pass holder, its own distance / class / confidence).
        // Called from the sale job (Burst).

        /// <summary>The household's one pre-season roll, uniform in [0, 1). It is a fixed integer hash of the household entity index and the
        /// season key. Its pre-image is the PassRoll pre-image plus 1, so it is unrelated to the first-arrival roll of the same household and season.
        /// It uses 24 bits of the hash. Same inputs, same answer on every call and after a load.</summary>
        public static double PresaleUniform(int householdIndex, int seasonKey)
        {
            uint h;
            unchecked
            {
                h = (uint)householdIndex * 0x9E3779B1u + (uint)seasonKey * 0x85EBCA6Bu + 0x27D4EB2Fu + 1u;
            }
            return (Mix(h) >> 8) * (1.0 / 16777216.0);
        }

        /// <summary>As PresaleProbability, times the pass demand factor (1.0.2). Factor 1 = the 2-argument value bit for bit.</summary>
        public static double PresaleProbability(int sharePct, double chance, double passFactor)
        {
            if (!(passFactor > 0.0))
                return 0.0;
            double p = PresaleProbability(sharePct, chance);
            return passFactor >= 1.0 ? p : p * passFactor;
        }

        /// <summary>p = (PassShare clamped 0..100) / 100 × chance, in [0, 1]. It is 0 when the share is not &gt; 0 or the chance not &gt; 0 (NaN included).</summary>
        public static double PresaleProbability(int sharePct, double chance)
        {
            int share = ClampPassShare(sharePct);
            if (share <= 0 || !(chance > 0.0))
                return 0.0;
            double p = share / 100.0 * chance;
            return p >= 1.0 ? 1.0 : p;
        }

        /// <summary>One pool household's outcome:
        /// - NotEligible when the price is not &gt; 0.
        /// - Declined when p is not &gt; 0 or the roll (PresaleUniform &lt; p) fails.
        /// - Bought when it succeeds and the household has at least the price (never into debt).
        /// - Else CannotPay.
        /// Callers store Declined for both Declined and CannotPay, like the first-arrival sale.</summary>
        public static PassSaleResult PresaleDecision(int householdIndex, int seasonKey, double probability, int passPrice, int householdMoney)
        {
            if (passPrice <= 0)
                return PassSaleResult.NotEligible;
            if (!(probability > 0.0) || !(PresaleUniform(householdIndex, seasonKey) < probability))
                return PassSaleResult.Declined;
            return householdMoney >= passPrice ? PassSaleResult.Bought : PassSaleResult.CannotPay;
        }

        public static int MonthKey(int year, float normalizedDate)
        {
            int m = math.isfinite(normalizedDate) ? (int)math.floor(normalizedDate * MonthsPerYear) : 0;
            return year * MonthsPerYear + math.clamp(m, 0, MonthsPerYear - 1);
        }

        public static int YearOfKey(int key) => (int)math.floor(key / (double)MonthsPerYear);
        public static int MonthOfKey(int key) => key - YearOfKey(key) * MonthsPerYear + 1;   // 1..12

        public const byte GuestDayOuting = 1;    // household counted there today through an attraction outing
        public const byte GuestDayLeisure = 2;   // household counted there today through a member's leisure visit

        /// <summary>A tourist's leisure arrival at a lodge counts unless the citizen was counted at this ski area
        /// today or its household came by outing today. newGroup: the household's first count there today.</summary>
        public static bool TouristLeisureCounts(bool citizenCountedToday, byte householdDay, out bool newGroup)
        {
            newGroup = false;
            if (citizenCountedToday || (householdDay & GuestDayOuting) != 0)
                return false;
            newGroup = householdDay == 0;
            return true;
        }

        /// <summary>An outing that reached Attending: the attendees not yet counted at this ski area today
        /// (alreadyCountedToday clamped to 0..party). newGroup when someone is counted and the household had no
        /// count there today.</summary>
        public static int OutingPeople(int partySize, int alreadyCountedToday, byte householdDay, out bool newGroup)
        {
            int party = math.max(0, partySize);
            int people = party - math.clamp(alreadyCountedToday, 0, party);
            newGroup = people > 0 && householdDay == 0;
            return people;
        }
    }
}
