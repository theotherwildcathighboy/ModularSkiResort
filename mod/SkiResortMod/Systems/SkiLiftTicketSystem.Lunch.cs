// r44 lunch spend: the lodge spend books where it happens. SkiMoneyRules.LunchSpendPercent (40 %) of a guest's lodge spend is the lunch.
//   arrival  while the lunch break is on and the lunch window is open (SkiLunchRules.LastStartMinute), an arriving paying guest pays only
//            the arrival part (SkiMoneyRules.ArrivalSpendOf: rentals, shops, breakfast) at the arrival lodge's tier, and owes the lunch:
//            m_LunchOwed[household] += the guests who spent (with the area, the arrival tier and the ticket of the arrival). Outside the
//            window, or with the lunch break off, the whole spend books at arrival as before r44 (nothing owed).
//   lunch    SkiRiderSystem.SeatLunch (a custody skier sits down at a lodge on the hill) calls NoteLunch. The next tick turns the note into a
//            lunch request: one owed guest of the citizen's household pays SkiMoneyRules.LunchSpendOf at the LUNCH lodge's tier.
//   base     when the window closes (the first tick after LastStartMinute, a new day, or the lunch break switched off) every guest still
//            owed eats at the arrival lodge: one request per household at the arrival tier. So a one-lodge resort earns exactly what it
//            did before r44; only the tier that sells the lunch moves.
// Every request runs in the ticket job (Lunch != 0): money from what the household has now (never below 0, SpendPaid), the area's gate
// open, booked like the ticket (FeeEvent, Leisure fee line) and into the area's ledger as lodge spend income (count 0: LodgeSpends stays
// "guests who spent", counted at arrival). Memory only, nothing saved: a load forgets the owed lunches of the guests who arrived before it
// (they paid the arrival part only), and a note whose household owes nothing (arrived before the load, or did not pay) books nothing.
// r52 (diagnostics only, no money change): the owed list also counts the guests of tourist outings (Outing: a CoordinatedMeeting party,
// never a claimed ski day, so never in lift custody and never at lunch on the hill). A hill lunch takes a non-outing guest first
// (SkiMoneyRules.OutingsOwedAfterHillLunch). The DUMP splits the guests swept at the window's close into outings and the others, so the
// hill share reads against the guests that could lunch on the hill (the r45 check read 28 of 737 spenders and took it for a lunch rate).

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using HouseholdMember = Game.Citizens.HouseholdMember;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftTicketSystem
    {
        /// <summary>Lunch notes kept at most between ticks (the rider system adds a few a minute; more means this system is not running).</summary>
        private const int LunchNoteCap = 4096;

        /// <summary>The ticket system of the running world, for SkiRiderSystem.SeatLunch (main thread; null outside a world).</summary>
        internal static SkiLiftTicketSystem Current { get; private set; }

        private struct LunchNote
        {
            public Entity Citizen, Lodge;
        }

        /// <summary>The lunch a household still owes: the area it paid at, the arrival lodge's tier, the ticket of the arrival, the guests.</summary>
        private struct LunchOwed
        {
            public Entity Sign;
            public float Multiplier;
            public int Ticket, Count;
            public int Outings;   // r52: of Count, the guests of tourist outings (never in lift custody; diagnostics only)
        }

        private readonly List<LunchNote> m_LunchNotes = new List<LunchNote>(16);
        private readonly Dictionary<Entity, LunchOwed> m_LunchOwed = new Dictionary<Entity, LunchOwed>();
        private readonly List<Entity> m_LunchOwedKeys = new List<Entity>(16);
        private int m_LunchOwedDay = int.MinValue;
        private SkiRiderSystem m_Riders;
        // this load (DUMP): lunches on the hill and lunches at the arrival lodge as booked (guests, income); notes with nothing owed
        private long m_LunchHill, m_LunchHillIncome, m_LunchBase, m_LunchBaseIncome, m_LunchNoteNoOwed, m_LunchNotesDropped;
        // r52: the guests still owed when the window closed (asked at the arrival lodge, before money), and of them the tourists on an outing
        private long m_LunchSwept, m_LunchSweptOutings;
        private bool m_LunchFirstLogged;

        /// <summary>SkiRiderSystem.SeatLunch: <paramref name="citizen"/> sits down for lunch at <paramref name="lodge"/>. Queued; the next
        /// tick books it. Never throws, touches no ECS data.</summary>
        internal void NoteLunch(Entity citizen, Entity lodge)
        {
            if (!m_Armed || m_Disabled || citizen == Entity.Null || lodge == Entity.Null)
                return;
            if (m_LunchNotes.Count >= LunchNoteCap)
            {
                m_LunchNotesDropped++;
                return;
            }
            m_LunchNotes.Add(new LunchNote { Citizen = citizen, Lodge = lodge });
        }

        private void LunchOnCreate()
        {
            Current = this;
        }

        private void LunchOnDestroy()
        {
            if (Current == this)
                Current = null;
        }

        private void LunchOnLoad()
        {
            m_LunchNotes.Clear();
            m_LunchOwed.Clear();
            m_LunchOwedDay = int.MinValue;
            m_LunchHill = m_LunchHillIncome = m_LunchBase = m_LunchBaseIncome = m_LunchNoteNoOwed = m_LunchNotesDropped = 0;
            m_LunchSwept = m_LunchSweptOutings = 0;
            m_LunchFirstLogged = false;
        }

        /// <summary>The lunch break is on (the rider system's LunchOn: the Option, custody running, no lunch exception this load).</summary>
        private bool LunchBreakOn()
        {
            if (m_Riders == null)
                m_Riders = World.GetExistingSystemManaged<SkiRiderSystem>();
            return m_Riders != null && m_Riders.LunchOn;
        }

        private int LunchDay() => SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);

        /// <summary>An arrival now pays only the arrival part and owes the lunch: the lunch break on and no later than the last lunch start.</summary>
        private bool LunchWindowOpen() =>
            LunchBreakOn() && SkiLunchRules.LunchWindowOpen(SkiResortDayRules.MinuteOf(m_TimeSystem.normalizedTime));

        /// <summary>The window closed on owed lunches: past the last lunch start, a new day, or the lunch break off.</summary>
        private bool LunchOwedDue() =>
            m_LunchOwed.Count > 0 && (LunchDay() != m_LunchOwedDay || !LunchWindowOpen());

        /// <summary>Work for this tick without arrivals: lunch notes, or owed lunches whose window closed.</summary>
        private bool LunchWork() => m_LunchNotes.Count > 0 || LunchOwedDue();

        /// <summary>ApplyResults, an arrival request: the guests who spent the arrival part owe the lunch.</summary>
        private void OweLunch(in TicketRequest q, int spends, Entity sign, int ticket)
        {
            if (q.LunchLater == 0 || spends <= 0 || q.Household == Entity.Null)
                return;
            int day = LunchDay();
            if (day != m_LunchOwedDay)
            {
                // owed lunches of an earlier day were swept before this tick's job was built (BuildLunchRequests); a leftover is dropped
                m_LunchOwed.Clear();
                m_LunchOwedDay = day;
            }
            if (m_LunchOwed.TryGetValue(q.Household, out LunchOwed o))
                o.Count += spends;   // a second arrival of the household today: the first arrival's area, tier and ticket
            else
                o = new LunchOwed { Sign = sign, Multiplier = q.SpendMultiplier, Ticket = ticket, Count = spends };
            if (q.Outing != 0)
                o.Outings += spends;   // r52: a tourist outing never skis in custody, so it never lunches on the hill
            m_LunchOwed[q.Household] = o;
        }

        /// <summary>BuildSlots, after the arrivals: each lunch note becomes a request at the lunch lodge's tier (one owed guest of the citizen's
        /// household), then, when the window closed, every guest still owed a request at the arrival tier. <paramref name="spendSetting"/> 0
        /// books nothing (the owed list is still cleared when due).</summary>
        private void BuildLunchRequests(int spendSetting, IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs)
        {
            if (m_LunchNotes.Count > 0)
            {
                EntityManager em = EntityManager;
                foreach (LunchNote n in m_LunchNotes)
                {
                    if (!em.Exists(n.Citizen) || !em.HasComponent<HouseholdMember>(n.Citizen))
                        continue;
                    Entity household = em.GetComponentData<HouseholdMember>(n.Citizen).m_Household;
                    if (household == Entity.Null || !m_LunchOwed.TryGetValue(household, out LunchOwed o) || o.Count <= 0)
                    {
                        m_LunchNoteNoOwed++;
                        continue;
                    }
                    // the lunch lodge's tier; a lodge gone or not ours leaves the guest owed (swept at the arrival lodge)
                    if (!em.Exists(n.Lodge) || !em.HasComponent<Game.Prefabs.PrefabRef>(n.Lodge))
                        continue;
                    LodgeDef lodge = null;
                    if (lodgeDefs != null && !lodgeDefs.TryGetValue(em.GetComponentData<Game.Prefabs.PrefabRef>(n.Lodge).m_Prefab, out lodge))
                        continue;
                    o.Outings = SkiMoneyRules.OutingsOwedAfterHillLunch(o.Count, o.Outings);   // r52: the luncher is not on an outing
                    o.Count--;
                    m_LunchOwed[household] = o;
                    int spend = lodge != null ? SkiMoneyRules.LunchSpendOf(spendSetting, lodge.SpendMultiplier, o.Ticket) : 0;
                    if (spend > 0)
                        m_Requests.Add(new TicketRequest { Slot = SlotFor(o.Sign), Household = household, People = 1, SpendPerPerson = spend, Lunch = LunchHill });
                }
                m_LunchNotes.Clear();
            }
            if (!LunchOwedDue())
                return;
            m_LunchOwedKeys.Clear();
            foreach (KeyValuePair<Entity, LunchOwed> kv in m_LunchOwed)
                m_LunchOwedKeys.Add(kv.Key);
            m_LunchOwedKeys.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Version.CompareTo(b.Version));   // a stable order
            foreach (Entity household in m_LunchOwedKeys)
            {
                LunchOwed o = m_LunchOwed[household];
                int spend = SkiMoneyRules.LunchSpendOf(spendSetting, o.Multiplier, o.Ticket);
                if (o.Count > 0)
                {
                    m_LunchSwept += o.Count;
                    m_LunchSweptOutings += math.clamp(o.Outings, 0, o.Count);
                }
                if (o.Count > 0 && spend > 0)
                    m_Requests.Add(new TicketRequest { Slot = SlotFor(o.Sign), Household = household, People = o.Count, SpendPerPerson = spend, Lunch = LunchBase });
            }
            m_LunchOwed.Clear();
        }

        /// <summary>ApplyResults, a lunch request: the area's lodge spend income (count 0), the totals, one first line per load.</summary>
        private void ApplyLunchResult(in TicketRequest q, in TicketResult r, Entity sign, bool quiet)
        {
            m_Counter.Ledger.AddLodgeSpend(Ref(sign), 0, r.SpendIncome);   // all-zero = no change
            m_SpendIncomeTotal += r.SpendIncome;
            if (q.Lunch == LunchHill)
            {
                m_LunchHill += r.Spends;
                m_LunchHillIncome += r.SpendIncome;
            }
            else
            {
                m_LunchBase += r.Spends;
                m_LunchBaseIncome += r.SpendIncome;
            }
            if (!quiet && !m_LunchFirstLogged && q.Lunch == LunchHill && r.Spends > 0)
            {
                m_LunchFirstLogged = true;
                Mod.Log.Info($"Tickets [lunch spend] first: ski area {SkiLog.Ent(sign)}: a guest paid {q.SpendPerPerson} for lunch at a lodge on the hill " +
                             $"({SkiMoneyRules.LunchSpendPercent} % of the lodge spend at that lodge's tier; the rest was paid at the arrival lodge)");
            }
        }

        private string LunchDumpText() =>
            $", lunch spend ({SkiMoneyRules.LunchSpendPercent} %): on the hill {m_LunchHill} +{m_LunchHillIncome}, at the arrival lodge " +
            $"{m_LunchBase} +{m_LunchBaseIncome} (owed when the window closed {m_LunchSwept}: {m_LunchSweptOutings} tourists on an outing, never in lift " +
            $"custody, and {m_LunchSwept - m_LunchSweptOutings} other guests), owed now {OwedNow()}, notes with nothing owed {m_LunchNoteNoOwed}, " +
            $"dropped {m_LunchNotesDropped}";

        private int OwedNow()
        {
            int n = 0;
            foreach (LunchOwed o in m_LunchOwed.Values)
                n += o.Count;
            return n;
        }
    }
}
