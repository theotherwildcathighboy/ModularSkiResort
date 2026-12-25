// SkiRiderSystem.WaitOut: guests leave a line that waits for avalanche control for too long (pure rules LineWaitRules.cs). The line pass
// asks LeavesTheWait for each guest ready in such a line, inside the pass's budgets. In order: another open lift in reach (the Close lift
// reroute), lunch, home. A family decides once. A guest that went home is not taken into a waiting line again that day.
// Memory only: after a load the wait starts again.
// Engine notes: EngineNotes/SkiRiderSystem.Day.md. Main thread.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public partial class SkiRiderSystem
    {
        private readonly Dictionary<Entity, uint> m_TopOpensAt = new Dictionary<Entity, uint>();   // waiting base -> the control's end frame
        private readonly Dictionary<Entity, uint> m_TopLitOpensAt = new Dictionary<Entity, uint>();   // the same, of its lit trails (0 = none)
        private readonly HashSet<Entity> m_WaitGaveUp = new HashSet<Entity>();   // citizens that went home from a wait on m_WaitDay
        private uint m_WaitDay = uint.MaxValue;
        private int m_WaitToLift, m_WaitToLunch, m_WaitHome;   // this load

        private void ForgetWaits()
        {
            m_TopOpensAt.Clear();
            m_TopLitOpensAt.Clear();
            m_WaitGaveUp.Clear();
            m_WaitDay = uint.MaxValue;
            m_WaitToLift = m_WaitToLunch = m_WaitHome = 0;
        }

        /// <summary>The frames the waiting lifts open (SkiCarrierSystem.PublishTopBlocked, each graph pass). Null: none.</summary>
        internal void SetTopOpensAt(Dictionary<Entity, uint> opens, Dictionary<Entity, uint> litOpens)
        {
            Copy(opens, m_TopOpensAt);
            Copy(litOpens, m_TopLitOpensAt);
        }

        private static void Copy(Dictionary<Entity, uint> from, Dictionary<Entity, uint> to)
        {
            to.Clear();
            if (from != null)
                foreach (KeyValuePair<Entity, uint> kv in from)
                    to[kv.Key] = kv.Value;
        }

        /// <summary>The clock minute (0..1439) the lift at this base opens after avalanche control, -1 when it does not wait, the time is not
        /// known, or its trails are closed for the day by then (DaylightRules.ControlAtLift).</summary>
        internal int OpensMinuteOf(Entity baseStation)
        {
            ControlAt(baseStation, out _, out int opensMin);
            return opensMin;
        }

        /// <summary>The hub's reason of a lift that waits for avalanche control: Night or Dark once its trails are closed for the night and the
        /// control ends before they open again. Display only, as ClosedWhyOf.</summary>
        private LiftClosedWhy OpeningWhyOf(Entity baseStation) =>
            ControlAt(baseStation, out bool night, out _) != ControlWords.Night ? LiftClosedWhy.Opening : night ? LiftClosedWhy.Night : LiftClosedWhy.Dark;

        private ControlWords ControlAt(Entity baseStation, out bool night, out int opensMin)
        {
            TopOf(baseStation, out Entity top);
            night = m_Charge != null && m_Charge.IsOutOfHours(baseStation, top);
            if (m_Time == null)
            {
                opensMin = -1;
                return ControlWords.Until;
            }
            m_Seasons ??= World.GetExistingSystemManaged<SkiSeasonSystem>();
            bool over = m_Seasons != null && m_Charge != null && m_Seasons.IsOverByMorning(m_Charge.AreaOfStation(baseStation));
            return DaylightRules.ControlAtLift(ControlMinute(m_TopOpensAt, baseStation), ControlMinute(m_TopLitOpensAt, baseStation),
                                               SkiDayRules.HourOf(m_Time.normalizedTime), DaylightSystem.Today, night, over, out opensMin);
        }

        /// <summary>The same clock as the trail's own "until" (SkiHazardSystem.TrailHub).</summary>
        private int ControlMinute(Dictionary<Entity, uint> opensAt, Entity baseStation) =>
            !opensAt.TryGetValue(baseStation, out uint opens) ? -1
                : AvalancheRules.MinuteOfFrame((int)opens, m_Simulation.frameIndex, SkiDayRules.HourOf(m_Time.normalizedTime) * 60.0);

        /// <summary>Day rider <paramref name="r"/>, ready in the line of a lift that waits for avalanche control, leaves it now. True: the line
        /// pass is done with it (it left, or the pass has no budget left and the next one asks again).</summary>
        private bool LeavesTheWait(Rider r, uint now)
        {
            if (!r.Day || r.Patrol || r.State != CustodyState.Line || !SkiLiftDayRules.AtOrAfter(now, r.WaitCheckAt))
                return false;
            Party p = PartyOfRider(r.Body);
            if (!FollowsParty(p, r.Host, now) && !WaitedOut(r, p, now))
                return false;
            if (m_VisBudget <= 0 || m_ReleaseBudget <= 0)
            {
                m_LineBacklog = true;
                return true;
            }
            Entity to = RerouteTarget(r, r.Host, true);
            if (to != Entity.Null)
            {
                m_ReleaseBudget--;
                RerouteTo(r, to, now);
                m_WaitToLift++;
                return true;
            }
            if (LunchAskOpen(out _, out _) && TryLunch(r, r.Host, false, r.Host, true))
            {
                m_WaitToLunch++;
                return true;
            }
            if (LineWaitRules.OpensSoon(m_TopOpensAt.TryGetValue(r.Host, out uint opens) ? opens : 0u, now) || PartyAtLunch(p))
            {
                r.WaitCheckAt = now + LineWaitRules.RecheckFrames;
                return false;
            }
            m_ReleaseBudget--;
            NoteGaveUp(r, p);
            StartLeaving(r, now, r.Host);
            PartyFollowsHome(r, now);
            m_WaitHome++;
            return true;
        }

        private bool WaitedOut(Rider r, Party p, uint now)
        {
            if (m_Time == null)
                return false;
            uint opened = LineWaitRules.OpenedAt(now, SkiDayRules.HourOf(m_Time.normalizedTime), SkiDayRules.LiftsOpenHour);
            uint since = m_TopBlockedSince.TryGetValue(r.Host, out uint s) ? s : r.ReadyAt;
            uint patience = p != null ? LineWaitRules.PatienceOf(p.Key, -1, (int)EntryDayNow())
                                      : LineWaitRules.PatienceOf(r.Citizen.Index, r.Citizen.Version, (int)EntryDayNow());
            return LineWaitRules.WaitedOut(now, LineWaitRules.WaitFrom(r.ReadyAt, since, opened), patience);
        }

        /// <summary>Its family left this line for a lift that still takes riders: a member goes after it without a wait of its own.</summary>
        private bool FollowsParty(Party p, Entity host, uint now) =>
            p != null && p.Rerouted && p.RerouteFrom == host && SkiPartyRules.RerouteHolds(true, p.ReroutedAt, now) &&
            Live(p.RerouteTo) && AcceptsRiders(p.RerouteTo) && !ClosedForRiders(p.RerouteTo);

        /// <summary>A family member sits at lunch or walks there: the others wait for it.</summary>
        private bool PartyAtLunch(Party p)
        {
            if (p == null)
                return false;
            foreach (Entity m in p.Members)
                if (m_Riders.TryGetValue(m, out Rider mr) ? mr.State == CustodyState.DeckSeat : m_OnCarrier.TryGetValue(m, out CarrierDay d) && d.Lunch)
                    return true;
            return false;
        }

        /// <summary>The guest, and its family with it, takes no waiting lift again today (EntryLiftOf). Called before they leave the table.</summary>
        private void NoteGaveUp(Rider r, Party p)
        {
            uint day = EntryDayNow();
            if (day != m_WaitDay)
            {
                m_WaitDay = day;
                m_WaitGaveUp.Clear();
            }
            m_WaitGaveUp.Add(r.Citizen);
            if (p == null)
                return;
            foreach (Entity m in p.Members)
                if (m_Riders.TryGetValue(m, out Rider mr))
                    m_WaitGaveUp.Add(mr.Citizen);
                else if (m_OnCarrier.TryGetValue(m, out CarrierDay d))
                    m_WaitGaveUp.Add(d.Citizen);
        }

        /// <summary>The lodge's lift for an arriving <paramref name="citizen"/>: NearestLiftOf. For one that gave up a wait today only a lift that
        /// takes riders now: it stands at its lodge again and would walk straight back into the same line.</summary>
        private Entity EntryLiftOf(Entity lodge, Entity citizen)
        {
            Entity nearest = NearestLiftOf(lodge);
            return nearest != Entity.Null && m_WaitGaveUp.Contains(citizen) && EntryDayNow() == m_WaitDay && ClosedForRiders(nearest) ? Entity.Null : nearest;
        }

        /// <summary>The day log's words for the guests that left a long wait, empty with none.</summary>
        private string WaitText() =>
            m_WaitToLift + m_WaitToLunch + m_WaitHome == 0 ? "" :
            $", left a long wait for avalanche control: {m_WaitToLift} to another lift, {m_WaitToLunch} to lunch, {m_WaitHome} home";
    }
}
