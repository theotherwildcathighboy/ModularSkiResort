// Per-area prices: the one resolver of every ski area's day ticket and season pass plan. Step 2 of the ticket system's tick
// (main thread, before the gate watch and the sale) reads the SkiPassPlan of every live Welcome Sign (attractiveness CopySigns, Temp and
// Deleted skipped), resolves it against the Options defaults (SkiPassPlanRules.Resolve), LOCKS the plan in force when the season's sale is
// over (the first pass sold locks it before: LockSold. A later edit or Options change is the next season's), and caches the area's numbers: ticket,
// sale price now, pass demand now (worth and value left by the season dates), window position, destination fee, lesson price, the pool flag.
// SkiDaySystem's area snapshot and SkiResortStatsSystem's per-area rows read this cache (AreaPriceOf); Revision moves when a value they
// use changes. The lock is the feature's only structural write on an untouched save: once per sign, a SkiPassPlan with flags 0 (follows
// the default), then SetComponentData once a season. Prices, calendar and demand stay the 1.0.3 values until the player edits an area.
// Engine notes: EngineNotes/SkiLiftTicketSystem.md "Per-area prices"

using System.Collections.Generic;
using System.Globalization;
using Game.Common;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftTicketSystem
    {
        /// <summary>One area's prices this tick.</summary>
        internal struct AreaPrice
        {
            public SkiPassPlanRules.Resolved R;
            public int Season;            // SkiMoneyRules.SeasonKeyOfDate
            public double SeasonPos;      // SkiPassRules.SeasonPosition
            public int FirstMonth;        // the season's first calendar month (1..12)
            public double WinterStart, WinterEnd;   // SkiPassPlanRules.WinterSpan, season positions
            public SkiPassRules.SalePhase Phase;
            public int SalePrice;         // the pass price now, 0 = not on sale (or tickets off)
            public double ValueLeft;      // SkiPassPlanRules.ValueLeft now, with the player's months SkiPassSeasonRules.ValueLeft
            public double Demand;         // SkiPassPlanRules.Demand(SalePrice, SeasonTicket, ValueLeft)
            public double LimitDemand;    // SkiPassRules.LimitDemand: the pass limit's share of the room, the same all through a sale
            public double WindowPos;      // SkiPassPlanRules.WindowPosition now
            public int DestFee;           // SkiPassRules.DestFee(the early price in force, ticket)
            public int LessonPrice;       // SkiMoneyRules.AreaLessonPrice, 0 = no lessons (tickets off, or the Options share is 0)
            public int LessonDefault;     // SkiMoneyRules.LessonPrice(multiplier, ticket): the price without an own one, 0 = no lessons
            public double LessonDemand;   // SkiMoneyRules.LessonFactor(LessonPrice, the default price at the Judged ticket): 1 at the default price
            public bool TicketWaits;      // the automatic ticket starts here with the next season (SkiPassPlanRules.TicketWaits). False with an own ticket
            public bool LessonOwn;        // the area's own lesson price (SkiSetting.LessonPrice), else the Options default
            public double Worth;          // SkiWorthRules.DayWorth of the area when fully open: every price curve reads it. SkiWorthRules.UnknownWorth while not known
            public bool WorthKnown;       // the area has a score past the first-write hold
            public int Judged;            // SkiWorthRules.JudgedTicket(ticket, Worth): what the lesson and the lodge spend are judged against
            public int PassTicket;        // SkiWorthRules.PassTicket: what the destination pass is judged against, and the season pass at a SeasonWorth of 1
            public int SeasonTicket;      // PassTicket x SeasonWorth: what the season pass is judged against
            public double SeasonWorth;    // PassSeason.Worth: the player's season against the map's own, 1 in automatic
        }

        private SkiSeasonSystem m_Seasons;
        private readonly Dictionary<Entity, AreaPrice> m_AreaPrices = new Dictionary<Entity, AreaPrice>();
        private readonly List<Entity> m_PriceSigns = new List<Entity>(4);
        private ulong m_PriceHash;
        private bool m_PriceHashKnown;

        /// <summary>Moves when any area's worth of a day, ticket, plan in force, pool flag, destination fee or lesson price changes (a hub edit, an Options edit,
        /// a lock, a season rollover). SkiDaySystem's snapshot key.</summary>
        internal int PriceRevision { get; private set; }

        /// <summary>Moves on every hub area price edit (EditArea). The stats' paused heartbeat reads it: the ticket system does not run
        /// while paused, so PriceRevision moves only at unpause.</summary>
        internal int AreaEditCount { get; private set; }

        private void PricesOnLoad()
        {
            m_AreaPrices.Clear();
            m_JobPrices.Clear();
            m_PriceSigns.Clear();
            m_PriceHashKnown = false;
            PriceRevision++;
        }

        /// <summary>The season clock of this tick: season key, position, first month and the winter span.</summary>
        private void SeasonClock(out int season, out double pos, out int firstMonth, out double winterStart, out double winterEnd)
        {
            SkiClimateCalendar.WinterWindow(m_ClimateSystem, m_PrefabSystem, out float ws, out float we);
            firstMonth = SkiMoneyRules.SeasonFirstMonthOf(ws);
            pos = SkiPassRules.SeasonPosition(m_TimeSystem.normalizedDate, firstMonth);
            season = SkiMoneyRules.SeasonKeyOfDate(m_TimeSystem.year, m_TimeSystem.normalizedDate, firstMonth);
            SkiPassPlanRules.WinterSpan(ws, we, firstMonth, out winterStart, out winterEnd);
        }

        /// <summary>Step 2 (main thread): resolve, lock and cache every live sign's prices. Bumps PriceRevision on a change.</summary>
        private void RefreshAreaPrices()
        {
            SeasonClock(out int season, out double pos, out int firstMonth, out double ws, out double we);
            m_Attractiveness.CopySigns(m_PriceSigns);
            m_AreaPrices.Clear();
            ulong h = 1469598103934665603UL;
            for (int i = 0; i < m_PriceSigns.Count; i++)
            {
                Entity sign = m_PriceSigns[i];
                if (!EntityManager.LiveObject(sign) || EntityManager.HasComponent<Temp>(sign) || m_AreaPrices.ContainsKey(sign))
                    continue;
                AreaPrice ap = ResolveArea(sign, season, pos, firstMonth, ws, we, lockNow: true);
                m_AreaPrices[sign] = ap;
                h = HashMix(h, (ulong)(uint)sign.Index);
                h = HashMix(h, (ulong)(uint)sign.Version);
                h = HashMix(h, (ulong)(uint)ap.R.Ticket);
                h = HashMix(h, (ulong)(uint)ap.R.Plan.Early);
                h = HashMix(h, (ulong)(uint)ap.R.Plan.RisePct);
                h = HashMix(h, (ulong)(uint)ap.R.Plan.SaleMask);
                h = HashMix(h, (ulong)(uint)ap.R.Plan.RiseMask);
                h = HashMix(h, (ulong)ap.R.OnDefault);
                h = HashMix(h, (ulong)ap.R.Locked);
                h = HashMix(h, (ulong)(uint)ap.DestFee);
                h = HashMix(h, (ulong)(uint)ap.LessonPrice);
                h = HashMix(h, (ulong)(uint)ap.LessonDefault);
                h = HashMix(h, (ap.LessonOwn ? 1UL : 0UL) | (ap.TicketWaits ? 2UL : 0UL));
                h = HashMix(h, (ulong)(uint)ap.Season);
                h = HashMix(h, (ulong)System.BitConverter.DoubleToInt64Bits(ap.Worth));
                h = HashMix(h, (ulong)(uint)ap.PassTicket);
                h = HashMix(h, (ulong)(uint)ap.SeasonTicket);
                h = HashMix(h, ap.WorthKnown ? 1UL : 0UL);
            }
            h = HashMix(h, (ulong)(uint)PassShare);
            if (!m_PriceHashKnown || h != m_PriceHash)
            {
                m_PriceHashKnown = true;
                m_PriceHash = h;
                PriceRevision++;
            }
        }

        private static ulong HashMix(ulong h, ulong v)
        {
            unchecked
            {
                h ^= v;
                h *= 1099511628211UL;
            }
            return h;
        }

        /// <summary>The share of the area's pass income that stays when a pass is worth <paramref name="worth"/> (PassSeason.Worth) and not what it
        /// is now (SkiPassSeasonRules.Kept).</summary>
        internal double PassIncomeKept(Entity sign, double worth)
        {
            AreaPrice ap = AreaPriceOf(sign);
            return ap.WorthKnown ? SkiPassSeasonRules.Kept(SkiPassPlanRules.Automatic(ap.R, ReadPassPrice()), ap.R.Plan.Early, ap.PassTicket, ap.SeasonWorth, worth) : double.NaN;
        }

        /// <summary>The area's prices: this tick's cache entry, else resolved now without a lock (a sign the cache has not seen yet, the
        /// editor, a system that reads before the first tick). Main thread.</summary>
        internal AreaPrice AreaPriceOf(Entity sign)
        {
            // An entry from before the area's score is worked out again once the score is there, so no caller waits for the next refresh
            if (m_AreaPrices.TryGetValue(sign, out AreaPrice ap) &&
                (ap.WorthKnown || !m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView view) || view.WriteHeld))
                return ap;
            SeasonClock(out int season, out double pos, out int firstMonth, out double ws, out double we);
            return ResolveArea(sign, season, pos, firstMonth, ws, we, lockNow: false);
        }

        /// <summary>What a day and a pass are worth at an area with this day ticket.</summary>
        private struct AreaWorth
        {
            public bool Known;             // the area has a score past the first-write hold
            public int Attraction;         // when fully open
            public double Worth;           // SkiWorthRules.DayWorth
            public int Judged, PassTicket, SeasonTicket, BestSeasonTicket;   // the last one: SeasonTicket at the ticket that earns the most
        }

        /// <summary>The one place the worth of a day here is worked out (SkiWorthRules).</summary>
        private AreaWorth WorthOf(Entity sign, int ticket, in PassSeason ps)
        {
            SkiResortAttractivenessSystem.AreaScoreView view = default;
            bool known = sign != Entity.Null && m_Attractiveness.TryGetAreaScore(sign, out view) && !view.WriteHeld;
            var w = new AreaWorth { Known = known, Attraction = known ? view.PresaleResult.Attraction : 0 };
            w.Worth = known ? SkiWorthRules.DayWorth(w.Attraction) : SkiWorthRules.UnknownWorth(ticket);
            w.Judged = SkiWorthRules.JudgedTicket(ticket, w.Worth);
            w.PassTicket = known ? SkiWorthRules.PassTicket(ticket, view.PresaleTolerance, w.Worth) : w.Judged;
            w.SeasonTicket = SkiPassSeasonRules.Ticket(w.PassTicket, ps.Worth);
            w.BestSeasonTicket = known ? SkiPassSeasonRules.Ticket(SkiWorthRules.BestTicket(view.PresaleTolerance, w.Worth), ps.Worth) : 0;
            return w;
        }

        private AreaPrice ResolveArea(Entity sign, int season, double pos, int firstMonth, double ws, double we, bool lockNow)
        {
            bool has = sign != Entity.Null && EntityManager.Exists(sign) && EntityManager.HasComponent<SkiPassPlan>(sign);
            SkiPassPlan c = has ? EntityManager.GetComponentData<SkiPassPlan>(sign) : SkiPassPlan.FollowDefault();
            int optTicket = DefaultTicketOf(sign, has, c, season, out bool waits), optPass = ReadPassPrice();
            PassSeason ps = m_Seasons.PassSeasonOf(sign);
            AreaWorth worth = WorthOf(sign, SkiPassPlanRules.TicketOf(has, c.m_Flags, c.m_TicketPrice, optTicket), ps);
            int early = SkiPassPlanRules.DefaultEarly(optPass, worth.SeasonTicket);
            SkiPassPlanRules.Resolved r = SkiPassPlanRules.Resolve(has, c.m_Flags, c.m_TicketPrice, c.Own, c.m_LockSeason, c.LockedPlan, season,
                                                                   optTicket, early, ps.SaleMask, ps.RiseMask);
            if (lockNow && SkiPassPlanRules.LockDue(r, pos, SkiPassPlanRules.Settled(SkiPassPlanRules.Automatic(r, optPass), worth.Known, worth.Attraction, r.Ticket)))
            {
                // Nobody bought a pass this season: the plan stays as it is now, so the area is measured by a price of its own (PassValidAt).
                LockPlan(ref c, season, r);
                WritePlan(sign, c);
                r = SkiPassPlanRules.Resolve(true, c.m_Flags, c.m_TicketPrice, c.Own, c.m_LockSeason, c.LockedPlan, season, optTicket, early, ps.SaleMask, ps.RiseMask);
                Mod.Log.Info($"Passes [plan] ski area {SkiLog.Ent(sign)} season {season}: the sale is over with no pass sold, plan locked for the season: {PlanText(r.Plan)}" +
                             (r.OnDefault != 0 ? $" (the Options default, {PassSettingText(optPass)}: pool passes, good at every area on the default plan with an early price up to 25 % above theirs)" : " (the area's own plan: its passes are good here only)") +
                             "; a later edit applies from the next season");
            }
            return Compose(sign, r, waits, season, pos, firstMonth, ws, we);
        }

        private static void LockPlan(ref SkiPassPlan c, int season, in SkiPassPlanRules.Resolved r)
        {
            c.SetLocked(season, r.Plan);
            c.m_Flags = (byte)(SkiPassPlanRules.FlagLockedTicket | (r.OnDefault != 0 ? c.m_Flags | SkiPassPlanRules.FlagLockedDefault
                                                                                     : c.m_Flags & ~SkiPassPlanRules.FlagLockedDefault));
        }

        private void WritePlan(Entity sign, in SkiPassPlan c)
        {
            if (EntityManager.HasComponent<SkiPassPlan>(sign))
                EntityManager.SetComponentData(sign, c);
            else
                EntityManager.AddComponentData(sign, c);   // structural: once per sign
        }

        // The prices the job in flight sells at, by area. A price can move between its start and the booking of its passes.
        private readonly Dictionary<Entity, AreaPrice> m_JobPrices = new Dictionary<Entity, AreaPrice>();

        /// <summary>The area sold a pass: its plan is locked for the season at the prices the buyer saw. Until then the player can change
        /// it, and an automatic price follows the area. Main thread, before the area's prices are worked out again.</summary>
        private void LockSold(Entity sign)
        {
            if (!m_JobPrices.TryGetValue(sign, out AreaPrice ap) || ap.R.Locked != 0 || !EntityManager.LiveObject(sign))
                return;
            SkiPassPlan c = EntityManager.HasComponent<SkiPassPlan>(sign) ? EntityManager.GetComponentData<SkiPassPlan>(sign) : SkiPassPlan.FollowDefault();
            if (c.m_LockSeason == ap.Season)
                return;
            LockPlan(ref c, ap.Season, ap.R);
            WritePlan(sign, c);
            Mod.Log.Info($"Passes [plan] ski area {SkiLog.Ent(sign)} season {ap.Season}: the first pass is sold, plan locked for the season: {PlanText(ap.R.Plan)}");
        }

        private AreaPrice Compose(Entity sign, in SkiPassPlanRules.Resolved r, bool ticketWaits, int season, double pos, int firstMonth, double ws, double we)
        {
            bool ownLesson = EntityManager.TryGetSetting(sign, SkiSetting.LessonPrice, out int lesson);
            PassSeason ps = m_Seasons.PassSeasonOf(sign);
            AreaWorth w = WorthOf(sign, r.Ticket, ps);
            bool settled = r.Locked != 0 || SkiPassPlanRules.Settled(SkiPassPlanRules.Automatic(r, ReadPassPrice()), w.Known, w.Attraction, r.Ticket);
            var ap = new AreaPrice
            {
                Worth = w.Worth,
                WorthKnown = w.Known,
                Judged = w.Judged,
                PassTicket = w.PassTicket,
                SeasonTicket = w.SeasonTicket,
                SeasonWorth = ps.Worth,
                LimitDemand = w.Known ? SkiPassRules.LimitDemand(r.Plan.Early, r.Ticket, w.BestSeasonTicket) : 0.0,
                R = r,
                Season = season,
                SeasonPos = pos,
                FirstMonth = firstMonth,
                WinterStart = ws,
                WinterEnd = we,
                Phase = SkiPassPlanRules.PhaseAt(r.Plan, pos),
                SalePrice = settled ? SkiPassPlanRules.SalePrice(r.Plan, r.Ticket, pos) : 0,
                ValueLeft = ps.Own ? SkiPassSeasonRules.ValueLeft(ps, pos, ws, we) : SkiPassPlanRules.ValueLeft(pos, ws, we),
                WindowPos = SkiPassPlanRules.WindowPosition(r.Plan, pos),
                DestFee = SkiPassRules.DestFee(r.Plan.Early, r.Ticket),
                LessonPrice = LessonShare > 0 ? SkiMoneyRules.AreaLessonPrice(ownLesson, lesson, LessonMultiplier, r.Ticket) : 0,
                LessonDefault = LessonShare > 0 ? SkiMoneyRules.LessonPrice(LessonMultiplier, r.Ticket) : 0,
                LessonOwn = ownLesson,
                TicketWaits = ticketWaits && r.OwnTicket == 0,
            };
            ap.LessonDemand = SkiMoneyRules.LessonFactor(ap.LessonPrice, SkiMoneyRules.LessonPrice(LessonMultiplier, w.Judged));
            ap.Demand = SkiPassPlanRules.Demand(ap.SalePrice, ap.SeasonTicket, ap.ValueLeft);
            return ap;
        }

        internal enum AreaEdit : byte { Ticket = 0, TicketDefault = 1, PassEarly = 2, PassRise = 3, PassMonths = 4, PlanDefault = 5, Lesson = 6, LessonDefault = 7 }

        /// <summary>A hub edit of one area's prices (main thread, SkiResortHubUISystem). An edit of the plan is this season's
        /// until the plan is locked (ResolveArea, LockSold), then the next season's. Seeds the own plan (SkiPassPlanRules.EditSeed), applies the edit
        /// (sanitized), writes the SkiPassPlan and refreshes the area's cache entry. Returns the log text, or null when the sign is gone.
        /// Ticket: <paramref name="value"/> = the price (snapped, SkiMoneyRules.SnapTicketPrice). PassEarly: the early price (ClampPassPrice).
        /// PassRise: the rise % (ClampRisePct). PassMonths: sale mask | rise mask &lt;&lt; 12. TicketDefault / PlanDefault: follow the Options
        /// default again (the ticket at once, the plan from the next season that is not locked). Lesson / LessonDefault: EditLesson.</summary>
        internal string EditArea(Entity sign, AreaEdit edit, int value)
        {
            if (!EntityManager.LiveObject(sign))
                return null;
            if (edit == AreaEdit.Lesson || edit == AreaEdit.LessonDefault)
                return EditLesson(sign, edit == AreaEdit.Lesson, value);
            SeasonClock(out int season, out double pos, out int firstMonth, out double ws, out double we);
            bool has = EntityManager.HasComponent<SkiPassPlan>(sign);
            SkiPassPlan c = has ? EntityManager.GetComponentData<SkiPassPlan>(sign) : SkiPassPlan.FollowDefault();
            int optTicket = DefaultTicketOf(sign, has, c, season, out bool waits), optPass = ReadPassPrice();
            PassSeason ps = m_Seasons.PassSeasonOf(sign);
            AreaWorth worth = WorthOf(sign, SkiPassPlanRules.TicketOf(has, c.m_Flags, c.m_TicketPrice, optTicket), ps);
            SkiPassPlanRules.Resolved r = SkiPassPlanRules.Resolve(has, c.m_Flags, c.m_TicketPrice, c.Own, c.m_LockSeason, c.LockedPlan, season,
                                                                   optTicket, SkiPassPlanRules.DefaultEarly(optPass, worth.SeasonTicket), ps.SaleMask, ps.RiseMask);
            SkiPassPlanRules.Plan own = SkiPassPlanRules.EditSeed((c.m_Flags & SkiPassPlanRules.FlagOwnPlan) != 0, c.Own, r.Next);
            string what;
            switch (edit)
            {
                case AreaEdit.Ticket:
                    c.m_TicketPrice = SkiMoneyRules.SnapTicketPrice(value);
                    c.m_Flags |= SkiPassPlanRules.FlagOwnTicket;
                    what = $"lift ticket {r.Ticket} -> {c.m_TicketPrice} (the area's own)";
                    break;
                case AreaEdit.TicketDefault:
                    c.m_Flags = (byte)(c.m_Flags & ~SkiPassPlanRules.FlagOwnTicket);
                    what = $"lift ticket {r.Ticket} -> the default, {(ReadAutomatic() ? "automatic" : "Options")} {optTicket}{(waits ? " (automatic from the next season on)" : "")}";
                    break;
                case AreaEdit.PassEarly:
                case AreaEdit.PassRise:
                case AreaEdit.PassMonths:
                    c.m_Flags = SkiPassPlanRules.EditFlags(c.m_Flags, early: edit == AreaEdit.PassEarly);
                    bool follows = (c.m_Flags & SkiPassPlanRules.FlagDefaultEarly) != 0;
                    if (follows)
                        own.Early = r.Next.Early;
                    if (edit == AreaEdit.PassEarly)
                        own.Early = value;
                    else if (edit == AreaEdit.PassRise)
                        own.RisePct = value;
                    else
                    {
                        own.SaleMask = value & SkiPassPlanRules.MonthMask;
                        own.RiseMask = (value >> SkiPassPlanRules.Months) & SkiPassPlanRules.MonthMask;
                    }
                    own = SkiPassPlanRules.Sanitize(own);
                    c.SetOwn(own);
                    what = $"pass plan -> {PlanText(SkiPassPlanRules.OnSeason(own, ps.SaleMask, ps.RiseMask))} (the area's own" +
                           (follows ? ", early price by the Options default" : "") + (SkiPassPlanRules.MonthsSet(own) ? ")" : ", months by the season)");
                    break;
                case AreaEdit.PlanDefault:
                    c.m_Flags = (byte)(c.m_Flags & ~(SkiPassPlanRules.FlagOwnPlan | SkiPassPlanRules.FlagDefaultEarly));
                    what = $"pass plan -> the Options default ({PassSettingText(optPass)}: {PlanText(SkiPassPlanRules.DefaultPlan(SkiPassPlanRules.DefaultEarly(optPass, worth.SeasonTicket), ps.SaleMask, ps.RiseMask))})";
                    break;
                default:
                    return null;
            }
            WritePlan(sign, c);
            // An automatic price follows the ticket of this edit
            int early = SkiPassPlanRules.DefaultEarly(optPass, WorthOf(sign, SkiPassPlanRules.TicketOf(true, c.m_Flags, c.m_TicketPrice, optTicket), ps).SeasonTicket);
            SkiPassPlanRules.Resolved now = SkiPassPlanRules.Resolve(true, c.m_Flags, c.m_TicketPrice, c.Own, c.m_LockSeason, c.LockedPlan, season,
                                                                     optTicket, early, ps.SaleMask, ps.RiseMask);
            m_AreaPrices[sign] = Compose(sign, now, waits, season, pos, firstMonth, ws, we);
            AreaEditCount++;
            string when = now.Locked != 0 && edit != AreaEdit.Ticket && edit != AreaEdit.TicketDefault
                ? $"; this season keeps {PlanText(now.Plan)} (a pass is sold or its sale is over), the edit applies from the next season"
                : "";
            return $"ski area {SkiLog.Ent(sign)}: {what}{when}";
        }

        /// <summary>The area's own lesson price (snapped, SkiMoneyRules.SnapLessonPrice), or back to the Options default. It applies at once.</summary>
        private string EditLesson(Entity sign, bool own, int value)
        {
            AreaPrice was = AreaPriceOf(sign);
            if (own && was.R.Ticket <= 0)
                return $"ski area {SkiLog.Ent(sign)}: no lesson price while lift tickets are off";
            int price = SkiMoneyRules.SnapLessonPrice(value, SkiMoneyRules.LessonPrice(LessonMultiplier, was.R.Ticket));
            if (own)
                EntityManager.SetSetting(sign, SkiSetting.LessonPrice, price);
            else
                EntityManager.DropSetting(sign, SkiSetting.LessonPrice);
            AreaPrice now = Compose(sign, was.R, was.TicketWaits, was.Season, was.SeasonPos, was.FirstMonth, was.WinterStart, was.WinterEnd);
            m_AreaPrices[sign] = now;
            AreaEditCount++;
            return $"ski area {SkiLog.Ent(sign)}: lesson {was.LessonPrice} -> {now.LessonPrice} ({(own ? "the area's own" : "the Options default")}), demand x{now.LessonDemand.ToString("0.###", CultureInfo.InvariantCulture)}";
        }

        /// <summary>The Options pass price in a log line: "price 400" or the automatic rule.</summary>
        internal static string PassSettingText(int setting)
            => setting > SkiMoneyRules.PassPriceAuto ? "price " + setting
                : $"automatic price ({SkiMoneyRules.PassAutoTickets} day tickets, at most {SkiMoneyRules.PassAutoMax})";

        /// <summary>"early 400, +15 % in season month(s) 3, on sale in season months 1-4".</summary>
        internal static string PlanText(SkiPassPlanRules.Plan p)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("early ").Append(p.Early).Append(", ");
            if (p.RiseMask == 0 || p.RisePct == 0)
                sb.Append("no rise");
            else
            {
                sb.Append('+').Append(p.RisePct).Append(" % in season month(s)");
                for (int m = 0; m < SkiPassPlanRules.Months; m++)
                    if ((p.RiseMask & (1 << m)) != 0)
                        sb.Append(' ').Append(m);
            }
            sb.Append(", on sale in season months ").Append(SkiPassPlanRules.FirstBit(p.SaleMask)).Append('-').Append(SkiPassPlanRules.LastBit(p.SaleMask));
            return sb.ToString();
        }
    }
}
