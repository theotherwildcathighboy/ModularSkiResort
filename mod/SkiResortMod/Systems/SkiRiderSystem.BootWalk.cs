// SkiRiderSystem.BootWalk: the custody side of the visible boot walk (pure rules BootWalkRules.cs,
// the walk itself SkiCarrierSystem.BootWalk.cs).
//   to the line  A day rider taken in at its lodge (Intercept, TakeParty) or back from lunch at a lodge (LunchToLine) goes on the line
//                anchor hidden as before, with ReadyAt = the end of the old hidden walk. PlanBootWalk decides once: a route exists and
//                ends within BootWalkRules.MaxLateShare of the hidden walk -> WalkAt = ReadyAt - the route's frames (the time "inside the
//                lodge"). At WalkAt the line pass hands it to a walk carrier (BootWalkStart: the rider system's HandOff, one Set) and shows it; it
//                walks out of the door to the corral and joins the line there (WalkIntoLine: TakeIntoLine, one Set). Any refusal (the
//                caps, the camera, no route, the hook off) leaves the old hidden walk untouched: same ReadyAt, same line.
//   home         A day rider that starts home from the corral where it stands visible (StartLeaving) walks the route back to its lodge
//                door when the walk ends within MaxLateShare of the hidden way home (HomeReadyAt). At the door it waits hidden until
//                that frame, then the release at its lodge (WalkHomeDone: LeaveNow's release).
// every way
//                home is counted by its exit (HomeExit, the hourly line and the walk JSON), and the base exits walk: a solo skier's run
//                ending at a lift base goes into the corral leaving (TakeIntoLineWalkHome), a lift-top exit is planned for its arrival at
//                the base (PlanHomeWalk), and the line pass walks them home (TryPlannedHomeWalk); a party released together walks side by
//                side (HomeFromBase). Refused: the run's-end and party exits are released at the base as before, the top exit keeps the
//                hidden way home. A run ending away from any lift base keeps today's release there.
// On a walk carrier the rider is in no table, like a skier on a run: m_OnCarrier keeps its day (CarrierDay.Walk), the hub counts it on
// the way to its lift (DayCounts, LineCountAt), never as skiing. Memory only: a walk carrier is a kind-6 ski carrier (m_Host = the base
// station to the line, the lodge home) and its rider's RidePassengerAnimation (Standing) tells a walker from a skier at a load; no new
// saved field (SkiCarrierSystem.AdoptWalker).
// Main thread.

using Game.Common;
using Game.Creatures;
using Game.Objects;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>SkiCarrierSystem's walk start: hands the rider (in the table, on its line anchor) to a new walk carrier. Home = from the
        /// corral to the lodge door, waiting there until <paramref name="arriveAt"/>; Lunch = the same way to the lunch lodge, no wait. The walk aims to end at <paramref name="arriveAt"/>
        /// (slower when the path came out short) and is refused when it would end after <paramref name="latest"/>. None when the rider left
        /// the table onto the carrier, else why it did not. Lost: it left the table and was released, the caller is done with it.</summary>
        internal delegate WalkRefuse BootWalkStartFn(Entity creature, Entity lodge, Entity baseStation, BootWalkGoal goal, float lane, uint arriveAt,
                                                     uint latest);

        /// <summary>The planned route length (m) from a lodge's door to a base station's corral, the last-leg allowance included; below 0
        /// when there is none. Null while skiers are off for the load (the hidden walk only).</summary>
        internal System.Func<Entity, Entity, float> BootRouteLength { get; set; }

        /// <summary>See BootWalkStartFn. Null while skiers are off for the load.</summary>
        internal BootWalkStartFn BootWalkStart { get; set; }

        private int m_WalkRetries;   // walk plans that asked again for a route under way (BootWalkRules.RetryWalkPlan)
        private int m_WalkTurnedBack;   // walks planned to a lift that closed before the rider left its lodge (TurnsBackInLodge)
        private int m_WalkPlanned, m_WalkNoRoute, m_WalkLate, m_WalkStarted, m_WalkRefused, m_WalkStale, m_WalkArrived, m_WalkHomeStarted,
            m_WalkHomeLate, m_WalkHomeDone, m_HomeStartRefused;
        private readonly int[] m_HomeRefused = new int[8];   // by HomeRefuse (index 0 unused)
        private readonly int[] m_ExitCount = new int[7], m_ExitWalked = new int[7];   // by HomeExit
        private int m_HomeWalkPlanned, m_HomeWalkFallback;

        private void ForgetBootWalk()
        {
            m_WalkRetries = 0;
            m_WalkPlanned = m_WalkNoRoute = m_WalkLate = m_WalkStarted = m_WalkRefused = m_WalkStale = m_WalkArrived = m_WalkTurnedBack = 0;
            m_WalkHomeStarted = m_WalkHomeLate = m_WalkHomeDone = m_HomeStartRefused = 0;
            System.Array.Clear(m_HomeRefused, 0, m_HomeRefused.Length);
            System.Array.Clear(m_ExitCount, 0, m_ExitCount.Length);
            System.Array.Clear(m_ExitWalked, 0, m_ExitWalked.Length);
            m_HomeWalkPlanned = m_HomeWalkFallback = 0;
        }

        /// <summary>One day rider's way home by its exit path (HomeExit), walked visibly or not.</summary>
        private void NoteExit(HomeExit exit, bool walked)
        {
            m_ExitCount[(int)exit]++;
            if (walked)
                m_ExitWalked[(int)exit]++;
        }

        /// <summary>A leaving rider on its base's line anchor walks home from the corral at <paramref name="at"/> (the line pass,
        /// TryPlannedHomeWalk).</summary>
        private void PlanHomeWalk(Rider r, uint at, HomeExit exit)
        {
            if (!r.Day)
                return;
            r.WalkHome = true;
            r.WalkAt = at;
            r.WalkHomeExit = exit;
            m_HomeWalkPlanned++;
        }

        /// <summary>The line pass: a planned walk home whose WalkAt came. Top (hidden for the run down): shown and walked when TryHomeWalk
        /// starts it, else the hidden way home goes on (false). Base (standing in the corral after its run): walked, else released at the
        /// base as before (ReleaseHome, true). True when the rider left the table.</summary>
        private bool TryPlannedHomeWalk(Rider r, uint now)
        {
            if (!SkiLiftDayRules.AtOrAfter(now, r.WalkAt))
                return false;
            HomeExit exit = r.WalkHomeExit;
            bool atBase = exit != HomeExit.Top && exit != HomeExit.Down;
            bool hidden = EntityManager.HasComponent<Unspawned>(r.Body);
            if ((hidden && m_VisBudget <= 0) || (atBase && m_ReleaseBudget <= 0))
            {
                m_LineBacklog = true;   // the show or the fallback release takes one unit: the next pass
                return false;
            }
            r.WalkHome = false;
            Entity body = r.Body;
            if (!SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) && TryHomeWalk(r, now, hidden))
            {
                if (hidden)
                    ShowWalker(body);
                NoteExit(exit, true);
                if (atBase)
                {
                    if (m_ReleaseBudget != int.MaxValue)
                        m_ReleaseBudget--;
                    m_Leaving++;
                    m_SkiHome++;
                }
                return true;
            }
            NoteExit(exit, false);
            if (!atBase)
                return false;   // the hidden way home: LeaveNow at ReadyAt
            m_HomeWalkFallback++;
            ReleaseHome(r, now, practice: false);   // today's release at the base (its practice day was noted at the run's end)
            return true;
        }

        /// <summary>A day rider standing in its base's corral at the day's end (HomeWait: its party released together) walks the base ->
        /// lodge route visibly, side by side on the party's lanes, when TryHomeWalk starts it; else ReleaseHome as before. One unit of the
        /// release budget either way (the caller checked it).</summary>
        private void HomeFromBase(Rider r, uint now, HomeExit exit)
        {
            if (!RiderLive(r))
                return;
            Entity body = r.Body;
            bool wasLeaving = r.Leaving;
            uint readyAt = r.ReadyAt;
            if (r.Day && r.State == CustodyState.Line && !EntityManager.HasComponent<Unspawned>(body))
            {
                r.Leaving = true;
                r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, SkiLiftDayRules.WalkFrames(DistanceTo(r.Host, r.Lodge)), LiftDeadlineOf(r));
                if (TryHomeWalk(r, now))
                {
                    r.HomeWait = false;
                    if (m_ReleaseBudget != int.MaxValue)
                        m_ReleaseBudget--;
                    HomePractice?.Invoke(body);
                    LeaveParty(body);   // out of custody: a solo walker, as ReleaseRider does
                    m_Leaving++;
                    m_SkiHome++;
                    NoteExit(exit, true);
                    return;
                }
                r.Leaving = wasLeaving;
                r.ReadyAt = readyAt;
            }
            NoteExit(exit, false);
            ReleaseHome(r, now);
        }

        /// <summary>SkiCarrierSystem.Finish's way home. A day skier whose lodge stands and has a route to this base that ends in time goes
        /// into the base's corral, leaving, and the next line pass walks it home (TryPlannedHomeWalk; refused there, released at the base
        /// as before). False (the caller releases it as today): no day, no route, too long, custody off.</summary>
        internal bool TakeIntoLineWalkHome(Entity creature, Entity fromCarrier, Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation) || !OnCarrier(creature, fromCarrier) ||
                !m_OnCarrier.TryGetValue(creature, out CarrierDay d) || !d.Day || !Live(d.Lodge))
                return false;
            uint now = m_Simulation.frameIndex;
            if (GoesOnDown(creature, d.Lodge, baseStation, true, out _))
                return RideHomeFromMid(creature, fromCarrier, baseStation, d, now);
            if (BootWalkStart == null || BootRouteLength == null)
                return false;
            float m = BootRouteLength(d.Lodge, baseStation);
            uint hidden = SkiLiftDayRules.HomeReadyAt(now, SkiLiftDayRules.WalkFrames(DistanceTo(baseStation, d.Lodge)), LiftDeadlineAt(baseStation, d.Deadline)) - now;
            if (m < 0f || !BootWalkRules.TimingOk(BootWalkRules.WalkFrames(m), hidden))
                return false;
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            Rider r = Adopted(creature, fromCarrier, baseStation, CustodyState.Line);
            TakeDayNote(r, d);
            m_CardBook.EndLap(r.Citizen);
            m_OnCarrier.Remove(creature);
            r.Leaving = true;
            r.ReadyAt = now + hidden;
            PlanHomeWalk(r, now, HomeExit.Base);
            Hand(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), Game.Prefabs.ActivityType.Standing);
            m_DirtyLines.Add(baseStation);
            m_Handoffs++;
            return true;
        }

        /// <summary>The run ended at the upper base of a mid station: the way home is the lift below. A day skier goes from its carrier into
        /// the upper base's line and from there into that lift's top line, in this frame. Should the lift refuse after all, the hidden way
        /// home from the line.</summary>
        private bool RideHomeFromMid(Entity creature, Entity fromCarrier, Entity upperBase, in CarrierDay d, uint now)
        {
            Anchor a = AnchorAt(upperBase, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            Rider r = Adopted(creature, fromCarrier, upperBase, CustodyState.Line);
            TakeDayNote(r, d);
            m_CardBook.EndLap(r.Citizen);
            m_OnCarrier.Remove(creature);
            r.ReadyAt = now;
            Hand(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), Game.Prefabs.ActivityType.Standing);
            m_Handoffs++;
            StartLeaving(r, now, upperBase);
            return true;
        }

        /// <summary>Counts a refused way home by its reason (Late also in the counter walkHomeLate). Always true.</summary>
        private bool HomeRefused(HomeRefuse why)
        {
            m_HomeRefused[(int)why]++;
            if (why == HomeRefuse.Late)
                m_WalkHomeLate++;
            return true;
        }

        /// <summary>StartLeaving's rider is not standing in its corral (still walking or skiing down hidden, another line): the hidden way
        /// home by design, counted so the home walk's refusals add up.</summary>
        private void NoteHomeNotStanding(Rider r)
        {
            if (r.Day)
                m_HomeRefused[(int)HomeRefuse.NotInLine]++;
        }

        /// <summary>The walk to the line, decided once when the rider goes on the line anchor hidden for <paramref name="hidden"/> frames
        /// (r.ReadyAt = now + hidden): from the door of <paramref name="lodge"/> to the corral of r.Host. <paramref name="member"/>: its
        /// index in a party (its lane), -1 alone. <paramref name="noLunchAsk"/>: the arrival is no lunch decision point (back from lunch).</summary>
        private void PlanBootWalk(Rider r, Entity lodge, uint now, uint hidden, int member, bool noLunchAsk, bool retry = false)
        {
            r.WalkPlanned = false;
            r.WalkRetry = false;
            if (!retry)
                r.WalkTries = 0;
            System.Func<Entity, Entity, float> length = BootRouteLength;
            if (length == null || BootWalkStart == null || !r.Day || !Live(lodge) || !Live(r.Host))
                return;
            float m = length(lodge, r.Host);
            if (m < 0f)
            {
                if (BootWalkRules.RetryWalkPlan(r.WalkTries, hidden))
                {
                    // the route may be under way (one build per frame): a later line pass asks again (TryWalkRetry)
                    r.WalkTries++;
                    r.WalkRetry = true;
                    r.WalkLodge = lodge;
                    r.WalkBase = r.Host;
                    r.WalkRetryMember = member;
                    r.WalkNoLunchAsk = noLunchAsk;
                    if (!retry)
                        m_WalkRetries++;
                    return;
                }
                m_WalkNoRoute++;
                return;
            }
            uint route = BootWalkRules.WalkFrames(m);
            if (!BootWalkRules.TimingOk(route, hidden))
            {
                m_WalkLate++;   // the route is longer than the hidden walk allows: the hidden walk
                return;
            }
            r.WalkPlanned = true;
            r.WalkAt = now + BootWalkRules.InsideFrames(hidden, route);
            r.WalkLatest = BootWalkRules.LatestFrame(now, hidden);
            r.WalkLodge = lodge;
            r.WalkBase = r.Host;
            r.WalkLane = BootWalkRules.LaneOf(member, math.hash(new int2(r.Body.Index, r.Body.Version)));
            r.WalkNoLunchAsk = noLunchAsk;
            m_WalkPlanned++;
        }

        /// <summary>The line pass: a walk plan that found no route asks again (PlanBootWalk, BootWalkRules.RetryWalkPlan) while the rider
        /// still walks hidden to the same line.</summary>
        private void TryWalkRetry(Rider r, uint now)
        {
            r.WalkRetry = false;
            if (r.Leaving || r.State != CustodyState.Line || r.Host != r.WalkBase || SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                return;
            PlanBootWalk(r, r.WalkLodge, now, r.ReadyAt - now, r.WalkRetryMember, r.WalkNoLunchAsk, true);
        }

        /// <summary>The line pass: a planned walk whose WalkAt came starts now (the rider leaves the table onto a walk carrier: true). A
        /// rider that moved since the plan (another line, leaving, already in line) keeps the hidden walk.</summary>
        private bool TryBootWalk(Rider r, uint now)
        {
            if (!r.WalkPlanned || !SkiLiftDayRules.AtOrAfter(now, r.WalkAt))
                return false;
            if (r.Leaving || r.State != CustodyState.Line || r.Host != r.WalkBase || SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) ||
                !m_LineAnchors.TryGetValue(r.Host, out Anchor a) || r.Vehicle != a.Entity)
            {
                r.WalkPlanned = false;
                m_WalkStale++;
                return false;
            }
            if (m_VisBudget <= 0)
            {
                m_LineBacklog = true;   // the show takes one unit: the next pass starts it
                return false;
            }
            r.WalkPlanned = false;
            BootWalkStartFn start = BootWalkStart;
            if (start == null)
                return false;
            var day = new CarrierDay
            {
                Base = r.Host, Lodge = r.Lodge, Citizen = r.Citizen, Deadline = r.Deadline, Day = r.Day, Outing = r.Outing, Walk = true, NoLunchAsk = r.WalkNoLunchAsk,
            };
            Entity body = r.Body;
            WalkRefuse refuse = start(body, r.WalkLodge, r.Host, BootWalkGoal.ToLine, r.WalkLane, r.ReadyAt, r.WalkLatest);
            if (refuse == WalkRefuse.Lost)
                return true;
            if (refuse != WalkRefuse.None)
            {
                m_WalkRefused++;   // a cap, the camera, the route: the hidden walk goes on
                return false;
            }
            m_OnCarrier[body] = day;
            ShowWalker(body);
            m_WalkStarted++;
            return true;
        }

        /// <summary>StartLeaving's visible way home: a rider standing visible in the corral of r.Host walks to its lodge door when the route
        /// ends within MaxLateShare of the hidden way home (r.ReadyAt, set by StartLeaving). True when it left the table onto the carrier.</summary>
        private bool TryHomeWalk(Rider r, uint now, bool fromHidden = false)
        {
            BootWalkStartFn start = BootWalkStart;
            System.Func<Entity, Entity, float> length = BootRouteLength;
            // every gate is counted by its reason (BootWalkRules.HomeGate). A patroller (Day false) never walks visibly: this guard comes
            // first (LiftBatch PS-WALK pins it).
            if (!r.Day && HomeRefused(HomeRefuse.NotDay))
                return false;
            bool hooks = start != null && length != null, lodgeLive = Live(r.Lodge), inLine = r.State == CustodyState.Line;
            // a planned walk home (TryPlannedHomeWalk) starts hidden on the line anchor and is shown by the caller
            bool hiddenBody = !fromHidden && EntityManager.HasComponent<Unspawned>(r.Body);
            float m = hooks && r.Day && lodgeLive && inLine && !hiddenBody ? length(r.Lodge, r.Host) : -1f;
            uint hidden = r.ReadyAt - now;
            HomeRefuse why = BootWalkRules.HomeGate(hooks, r.Day, lodgeLive, inLine, hiddenBody, m, hidden);
            if (why != HomeRefuse.None && HomeRefused(why))
                return false;
            var day = new CarrierDay
            {
                Base = r.Host, Lodge = r.Lodge, Citizen = r.Citizen, Deadline = r.Deadline, Day = r.Day, Outing = r.Outing, Walk = true, Home = true,
            };
            Entity body = r.Body, host = r.Host;
            float lane = BootWalkRules.LaneOf(PartyIndexOf(body), math.hash(new int2(body.Index, body.Version)));
            WalkRefuse refuse = start(body, r.Lodge, host, BootWalkGoal.Home, lane, r.ReadyAt, BootWalkRules.LatestFrame(now, hidden));
            if (refuse == WalkRefuse.Lost)
                return true;
            if (refuse != WalkRefuse.None)
            {
                m_HomeStartRefused++;   // the carrier side's caps, camera or late path (its own counters say which)
                return false;
            }
            m_OnCarrier[body] = day;
            m_DirtyLines.Add(host);
            m_WalkHomeStarted++;
            return true;
        }

        /// <summary>The member index of a creature in its party (its walk lane), -1 alone.</summary>
        private int PartyIndexOf(Entity creature)
        {
            Party p = PartyOfRider(creature);
            return p != null ? p.Members.IndexOf(creature) : -1;
        }

        /// <summary>A walker comes out of the lodge: shown at once (one unit of the visibility budget, checked by the caller).</summary>
        private void ShowWalker(Entity body)
        {
            EntityManager em = EntityManager;
            if ((m_DevDayOff & DayOffHideShow) != 0 || !em.HasComponent<Unspawned>(body))
                return;
            SkiLiftDayRules.Take(ref m_VisBudget);
            em.RemoveComponent<Unspawned>(body);
            em.AddComponent<BatchesUpdated>(body);
        }

        /// <summary>The walk carrier reached the corral: the rider joins the line (TakeIntoLine). Back from lunch, its arrival is no lunch
        /// decision point (LunchToLine's rule). False: the caller releases it.</summary>
        internal bool WalkIntoLine(Entity creature, Entity carrier, Entity baseStation)
        {
            bool noAsk = m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.NoLunchAsk;
            if (!TakeIntoLine(creature, carrier, baseStation))
                return false;
            if (noAsk && m_Riders.TryGetValue(creature, out Rider r))
            {
                r.LunchAsked = true;
                r.LunchAskedAt = r.ReadyAt;
            }
            m_WalkArrived++;
            return true;
        }

        /// <summary>The way home ends at the lodge door (its hidden rest done): LeaveNow's release at the lodge, the visit ended past the
        /// deadline. Without a note (adopted from a save) the day is read back as at a load. False when the rider is not on that carrier.</summary>
        internal bool WalkHomeDone(Entity creature, Entity carrier, Entity baseStation, Entity lodge)
        {
            if (!m_InGame || !OnCarrier(creature, carrier))
                return false;
            bool noted = m_OnCarrier.TryGetValue(creature, out CarrierDay d);
            m_OnCarrier.Remove(creature);
            Rider r = Adopted(creature, carrier, Live(baseStation) ? baseStation : lodge, CustodyState.SkiCarrier);
            if (noted && d.Day)
                TakeDayNote(r, d);
            else
            {
                r.Lodge = lodge;
                AdoptDay(r);
            }
            r.Leaving = true;
            uint now = m_Simulation.frameIndex;
            bool endVisit = r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline);
            ReleaseRider(r, null, spotHost: r.Day && Live(r.Lodge) ? r.Lodge : (Live(lodge) ? lodge : Entity.Null), endVisit: endVisit);
            m_LeftDay++;
            m_WalkHomeDone++;
            return !EntityManager.HasComponent<CurrentVehicle>(creature);
        }

        /// <summary>A walker the carrier system adopted from a save on its way to <paramref name="baseStation"/>'s line: its day read back
        /// (NoteAdoptedSkier) and noted as a walker (the hub's "on the way", never "skiing").</summary>
        internal void NoteAdoptedWalker(Entity creature, Entity baseStation)
        {
            NoteAdoptedSkier(creature);
            if (m_OnCarrier.TryGetValue(creature, out CarrierDay d))
            {
                d.Walk = true;
                d.Base = baseStation;
                m_OnCarrier[creature] = d;
            }
        }

        /// <summary>Riders walking visibly to this base station's line (the hub's "on the way" and the rush line count them as the hidden
        /// walk's riders on the anchor were).</summary>
        private int WalkingTo(Entity baseStation)
        {
            int n = 0;
            foreach (System.Collections.Generic.KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (kv.Value.Walk && !kv.Value.Home && !kv.Value.Lunch && kv.Value.Base == baseStation && Live(kv.Key))
                    n++;
            return n;
        }

        /// <summary>The line anchor's frame of a base station (the corral's frame, SkiLiftDayRules.CorralSlot) and the corral's
        /// side offset (SkiLiftDayRules.LineSideM). False for a station that is no known lift base or has no line pose.</summary>
        internal bool CorralOf(Entity baseStation, out Transform pose, out float sideM)
        {
            sideM = SkiLiftDayRules.LineSideM(null);
            pose = default;
            if (!m_BaseLoop.TryGetValue(baseStation, out int l))
                return false;
            int ti = m_Loops[l].TypeIndex;
            if (ti >= 0 && ti < SkiCatalog.Lifts.Count)
                sideM = SkiLiftDayRules.LineSideM(SkiCatalog.Lifts[ti].Id);
            if (m_LineAnchors.TryGetValue(baseStation, out Anchor a) && Live(a.Entity) && EntityManager.HasComponent<Transform>(a.Entity))
            {
                pose = EntityManager.GetComponentData<Transform>(a.Entity);
                return true;
            }
            return LinePose(baseStation, out pose);
        }

        /// <summary>The corral slot a walker starting now joins at this base station: the riders standing in line plus the walkers ahead
        /// of it, at most the last drawn slot.</summary>
        internal int TailSlotAt(Entity baseStation)
        {
            uint now = m_Simulation.frameIndex;
            int n = WalkingTo(baseStation);
            foreach (Rider r in m_Riders.Values)
                if (r.Host == baseStation && r.State == CustodyState.Line && !r.Leaving && !r.Down && SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                    n++;
            return math.min(n, SkiLiftDayRules.VisibleSlots - 1);
        }

        /// <summary>Dev (bridge op skier "walk"): the custody side's walk counters as one JSON object.</summary>
        internal string DevBootWalkJson() => "{" + BootWalkJson().TrimEnd(',') + "}";

        private string BootWalkJson() =>
            $"\"walkPlanned\":{m_WalkPlanned},\"walkRetries\":{m_WalkRetries},\"walkNoRoute\":{m_WalkNoRoute},\"walkLate\":{m_WalkLate},\"walkStarted\":{m_WalkStarted}," +
            $"\"walkRefused\":{m_WalkRefused},\"walkStale\":{m_WalkStale},\"walkTurnedBack\":{m_WalkTurnedBack},\"walkArrived\":{m_WalkArrived},\"walkHomeStarted\":{m_WalkHomeStarted}," +
            $"\"walkHomeLate\":{m_WalkHomeLate},\"walkHomeDone\":{m_WalkHomeDone},\"walkersNow\":{WalkersNow()}," +
            $"\"walkHomeRefused\":{{\"off\":{m_HomeRefused[(int)HomeRefuse.Off]},\"notDay\":{m_HomeRefused[(int)HomeRefuse.NotDay]}," +
            $"\"noLodge\":{m_HomeRefused[(int)HomeRefuse.NoLodge]},\"notInLine\":{m_HomeRefused[(int)HomeRefuse.NotInLine]}," +
            $"\"hidden\":{m_HomeRefused[(int)HomeRefuse.Hidden]},\"noRoute\":{m_HomeRefused[(int)HomeRefuse.NoRoute]}," +
            $"\"late\":{m_HomeRefused[(int)HomeRefuse.Late]},\"atStart\":{m_HomeStartRefused}}}," +
            $"\"homeWalkPlanned\":{m_HomeWalkPlanned},\"homeWalkFallback\":{m_HomeWalkFallback},\"homeExits\":{{{ExitJson()}}},";

        /// <summary>The exit paths as JSON members: "line":[count,walked],...</summary>
        private string ExitJson()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < m_ExitCount.Length; i++)
                sb.Append(i > 0 ? "," : "").Append('"').Append(((HomeExit)i).ToString().ToLowerInvariant()).Append("\":[")
                  .Append(m_ExitCount[i]).Append(',').Append(m_ExitWalked[i]).Append(']');
            return sb.ToString();
        }

        private string BootWalkText() =>
            $"boot walks: {m_WalkStarted} to a line of {m_WalkPlanned} planned ({m_WalkRefused} refused at the start, {m_WalkStale} stale, {m_WalkTurnedBack} turned back in the lodge (the lift closed), " +
            $"{m_WalkNoRoute} without a route, {m_WalkLate} too long), {m_WalkArrived} arrived; {m_WalkHomeStarted} home (hidden instead: " +
            $"{m_HomeRefused[(int)HomeRefuse.NoRoute]} without a route, {m_HomeRefused[(int)HomeRefuse.Late]} too long, " +
            $"{m_HomeRefused[(int)HomeRefuse.NotInLine]} not standing in the corral, {m_HomeRefused[(int)HomeRefuse.Hidden]} hidden in a long line, " +
            $"{m_HomeRefused[(int)HomeRefuse.NoLodge]} lodge gone, {m_HomeRefused[(int)HomeRefuse.Off]} walks off, {m_HomeStartRefused} refused at the start), " +
            $"{m_WalkHomeDone} home done; {HomeWaysText()} " +
            $"({m_HomeWalkPlanned} planned, {m_HomeWalkFallback} released at the base instead); ";

        /// <summary>The ways home by where they began, walked in sight of all. The rest was hidden or released on the spot.</summary>
        private string HomeWaysText() =>
            $"ways home (walked of all): line {m_ExitWalked[0]}/{m_ExitCount[0]}, top {m_ExitWalked[1]}/{m_ExitCount[1]}, " +
            $"base {m_ExitWalked[2]}/{m_ExitCount[2]}, party {m_ExitWalked[3]}/{m_ExitCount[3]}, run's end 0/{m_ExitCount[4]}, lunch 0/{m_ExitCount[5]}, " +
            $"after the ride down {m_ExitWalked[6]}/{m_ExitCount[6]}";

        private int WalkersNow()
        {
            int n = 0;
            foreach (System.Collections.Generic.KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (kv.Value.Walk)
                    n++;
            return n;
        }
    }
}
