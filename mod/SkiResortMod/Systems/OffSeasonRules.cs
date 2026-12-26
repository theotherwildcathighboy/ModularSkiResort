// OffSeasonRules - the pure rules of the off-season: half staff, and which buildings close. Linked into tests/BuildingBatch and TrailBatch.
// Off-season (Step): no open run counted for HoldToOffFrames, back one HoldToOnFrames after a run counts. An area that has opened stays in
// season until the calendar's open season ends (StaysInSeason): a thaw closes the trails, never the resort. No score yet: in season.
// Half staff (HalfJobs) for lodges and the school while off-season, and while an area in season waits for snow for HoldToOffFrames.
// Staff is halved, upkeep is not. An open ski patrol keeps all its staff.
// Closing: vanilla's Inactive (upkeep x0.1, no wages). CloseActionOf for lodges and the school, ServiceActionOf for the bus depot, the
// grooming sheds and the pump houses.
// Engine notes: EngineNotes/OffSeasonRules.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>One ski area's off-season state with its hysteresis. It is a plain value the caller keeps per area</summary>
    public struct OffSeasonState
    {
        public bool Known;          // observed (released score) at least once since the load
        public bool Off;            // the published state: off-season
        public bool Pending;        // the observation differs from Off and has kept differing since PendingSince
        public uint PendingSince;   // the sim frame of the first differing observation
    }

    public static class OffSeasonRules
    {
        /// <summary>12 game hours in sim frames (262,144 per day / 2): a mid-winter thaw shorter than this keeps the staff</summary>
        public const uint HoldToOffFrames = 131072u;
        /// <summary>One game hour (= LiftClosedRule.HoldFrames): the season opens as soon as the chairs would run again</summary>
        public const uint HoldToOnFrames = 10923u;
        public const bool DefaultEnabled = true;

        /// <summary>Feed one observation: <paramref name="noOpenRun"/> = the area's released score counts no run. The first
        /// observation after a load is taken at once (the saved staff already match it). <paramref name="staysInSeason"/>
        /// (StaysInSeason) keeps the area in season with no open run, on the first observation too; the 12-hour clock runs meanwhile, so
        /// an area that has been closed that long turns off-season when the calendar season ends. Returns Off.</summary>
        public static bool Step(ref OffSeasonState s, bool noOpenRun, uint nowFrame, bool staysInSeason = false)
        {
            if (!s.Known)
            {
                s.Known = true;
                s.Off = noOpenRun && !staysInSeason;
                s.Pending = false;
                return s.Off;
            }
            if (noOpenRun == s.Off)
            {
                s.Pending = false;
                return s.Off;
            }
            if (!s.Pending)
            {
                s.Pending = true;
                s.PendingSince = nowFrame;
            }
            if (noOpenRun && staysInSeason)
                return s.Off;
            uint hold = noOpenRun ? HoldToOffFrames : HoldToOnFrames;
            if (unchecked(nowFrame - s.PendingSince) >= hold)
            {
                s.Off = noOpenRun;
                s.Pending = false;
            }
            return s.Off;
        }

        /// <summary>The first look of a load at an area's waiting state (no open run for HoldToOffFrames, whatever the season: Step without
        /// staysInSeason keeps it from then on). The hours it had waited are not saved, but its staff is: with
        /// <paramref name="savedHalf"/> (ReadsHalf on one of its buildings) it was waiting already, else the 12 hours start now. So a
        /// load in a short thaw lays nobody off.</summary>
        public static OffSeasonState WaitingAtLoad(bool noOpenRun, bool savedHalf, uint nowFrame) => new OffSeasonState
        {
            Known = true, Off = noOpenRun && savedHalf, Pending = noOpenRun && !savedHalf, PendingSince = nowFrame,
        };

        /// <summary>A saved building runs on part of its workplaces (0 = its jobs ride on the carrier: that tells nothing).</summary>
        public static bool ReadsHalf(int workplaces, int full) => workplaces > 0 && workplaces < full;

        /// <summary>SkiSeasonOpened.m_OpenKey of an area that has not opened in any season this mod saw.</summary>
        public const int NeverOpened = int.MinValue;

        /// <summary>The area stays in season without an open run: the calendar's open season runs (<paramref name="inOpenSeason"/>,
        /// SkiSeasonSystem.IsOpen) and the area has opened in it (<paramref name="openedKey"/> = <paramref name="seasonKey"/>,
        /// SeasonWindowRules.Key).</summary>
        public static bool StaysInSeason(bool inOpenSeason, int openedKey, int seasonKey) => inOpenSeason && openedKey == seasonKey;

        /// <summary>The area has opened this season: after a Step it is in season with an open run while the calendar's open season runs. A
        /// run that opens for less than HoldToOnFrames does not count (the area is still off-season then).</summary>
        public static bool MarksOpened(in OffSeasonState s, bool noOpenRun, bool inOpenSeason) => inOpenSeason && s.Known && !s.Off && !noOpenRun;

        /// <summary>The first look at an area whose save holds no SkiSeasonOpened (made before that type existed): did it open this
        /// season? The saved buildings answer: the older builds closed an area's lodges when it turned off-season, so with that setting on
        /// (<paramref name="closeSetting"/>), no building closed by the resort and at least one switched on, the area was in season when it
        /// was saved. False for an area that was not in the save (<paramref name="inSave"/>: a new one has not opened) and with the setting
        /// off (nothing in the save tells: the 12-hour rule stands).</summary>
        public static bool OpenedBySavedBuildings(bool inSave, bool closeSetting, int closedByResort, int switchedOn) =>
            inSave && closeSetting && closedByResort == 0 && switchedOn > 0;

        /// <summary>Half the workplaces, rounded up (a staffed building never drops to 0). 0 stays 0, a negative reads 0</summary>
        public static int HalfJobs(int full)
        {
            return full <= 0 ? 0 : (full + 1) / 2;
        }

        public static int Target(int full, bool areaOff, bool enabled)
        {
            return enabled && areaOff ? HalfJobs(full) : Math.Max(0, full);
        }

        /// <summary>Do not change the workplaces of a building linked to this area for now: the area is in the attractiveness snapshot but
        /// this load has not observed it yet (its first score waits for ratings and snow). An unobserved area reads in season, so a write
        /// would raise the saved half staff and lay them off again seconds later. Step takes the first observation at once because the
        /// saved staff already match it.</summary>
        public static bool AwaitsFirstObservation(bool linked, bool areaInSnapshot, bool observed)
        {
            return linked && areaInSnapshot && !observed;
        }

        /// <summary>Do not change a lodge of this area on this poll: it still awaits the first observation, or this poll took it. A
        /// carrier's carried sum is MountainJobsSystem's last poll, taken while the area still read in season (hut, summit and chained
        /// off-road lodges at full jobs). So a write on the observing poll would raise the saved staff and lay them off again one poll
        /// later.</summary>
        public static bool HoldsLodgeWrite(bool awaitsFirstObservation, bool observedThisPoll)
        {
            return awaitsFirstObservation || observedThisPoll;
        }

        /// <summary>Lodges and the ski school go to half staff. A ski patrol has all its staff while it is open.</summary>
        public static bool IsSeasonal(bool lodge, bool school)
        {
            return lodge || school;
        }

        // Closing lodges off-season (setting OffSeasonCloseLodges). The lever is vanilla's own Inactive building option, set and cleared with the
        // policy event the info panel's toggle sends (PoliciesUISystem.ModifyPolicy, Game.UI.InGame/PoliciesUISystem.cs:237-242 in 1.6.2f1). It
        // bills upkeep x0.1 and no wages (CityServiceBudgetSystem.cs:392-421, CityServiceUpkeepSystem.cs:628-643). The policy entry is saved with
        // its m_Adjustment (Game.Policies/Policy.cs Serialize). A toggle policy has no slider, and the panel always writes 0 there, so CloseMarker
        // marks an entry this mod wrote: only those are opened again. A building the player deactivated carries 0 and stays closed.
        public const bool DefaultCloseLodges = true;
        public const float CloseMarker = 7f;

        public enum CloseAction : byte { None = 0, Close = 1, Open = 2 }

        /// <summary>The marker test, exact: the mod writes CloseMarker itself.</summary>
        public static bool ClosedByResort(bool inactivePolicyActive, float adjustment) => inactivePolicyActive && adjustment == CloseMarker;

        /// <summary>A close or an open decided on rows one poll old goes ahead only when the state read right before the write asks for the
        /// same action. A player's own switch-off in that window then never gets the resort's marker (and so is never opened in season), and
        /// a lodge the player opened again is not closed or opened by the resort a second time.</summary>
        public static bool SameActionNow(CloseAction fromRows, CloseAction now) => fromRows != CloseAction.None && fromRows == now;

        /// <summary>The bit of a building's own state in StatesFor.</summary>
        public static byte StateBit(bool inactive, bool closedByResort) => (byte)(1 << ((inactive ? 1 : 0) + (closedByResort ? 2 : 0)));

        /// <summary>SameActionNow for each of a building's four states (inactive, closed by the resort), as bits: the job that reads the state
        /// right before the write (StaffBurst.CloseJob) tests one bit.</summary>
        public static byte StatesFor(CloseAction fromRows, System.Func<bool, bool, CloseAction> actionOf)
        {
            byte states = 0;
            for (int s = 0; s < 4; s++)
                if (SameActionNow(fromRows, actionOf((s & 1) != 0, (s & 2) != 0)))
                    states |= StateBit((s & 1) != 0, (s & 2) != 0);
            return states;
        }

        /// <summary>What to do with one seasonal building on a poll.
        /// - Open: a building this mod closed (<paramref name="closedByResort"/>) while the setting is off, its area is in season, or it is
        ///   not linked to an area. Its area's first observation after a load must have been taken (<paramref name="areaKnown"/>), unless it is
        ///   not linked or the setting is off.
        /// - Close: the setting is on, the area is off-season, a close is due for the area (<paramref name="closeDue"/>: it just turned
        ///   off-season, the first observation after a load read off-season, or the setting just turned on), and the building is active.
        ///   Closing only on that edge leaves a building the player opens off-season open, and a lodge built off-season too.
        /// - Else None. A building the player closed is never opened.</summary>
        public static CloseAction CloseActionOf(bool enabled, bool linked, bool areaKnown, bool areaOff, bool closeDue, bool inactive,
            bool closedByResort)
        {
            if (closedByResort)
                return !enabled || !linked || (areaKnown && !areaOff) ? CloseAction.Open : CloseAction.None;
            if (enabled && linked && areaKnown && areaOff && closeDue && !inactive)
                return CloseAction.Close;
            return CloseAction.None;
        }

        /// <summary>CloseActionOf with the summer lodge: a lodge near a tram's base station or in its base area (SkiLiftSpreadRules.SummerLodge,
        /// <paramref name="servesTram"/>) is the tram's sightseers' lodge. It is never closed off-season (half staff still applies), and one
        /// the resort closed before (a save from an older build, or a tram built in summer) opens again. The summer tram's riders are vanilla
        /// sightseeing tourists heading to our lodges (SkiOutingRules): a closed lodge draws none, and the tram would run empty all
        /// summer.</summary>
        public static CloseAction CloseActionOf(bool enabled, bool linked, bool areaKnown, bool areaOff, bool closeDue, bool inactive,
            bool closedByResort, bool servesTram)
        {
            if (servesTram)
                return closedByResort ? CloseAction.Open : CloseAction.None;
            return CloseActionOf(enabled, linked, areaKnown, areaOff, closeDue, inactive, closedByResort);
        }

        /// <summary>The resort's buildings that close off-season.</summary>
        public enum CloseKind : byte { None = 0, Lodge = 1, School = 2, Depot = 3, GroomingShed = 4, PumpHouse = 5, Patrol = 6 }

        /// <summary>The calendar months in which a building may have work with no trail open: the snow guns' season for a pump house, that
        /// one or the open season for a grooming shed (it grooms the snow before the first trail opens) and for a ski patrol. Never for
        /// the others.</summary>
        public static bool WorkSeason(CloseKind kind, bool gunSeason, bool openSeason) =>
            kind == CloseKind.PumpHouse ? gunSeason : (kind == CloseKind.GroomingShed || kind == CloseKind.Patrol) && (gunSeason || openSeason);

        /// <summary>Snowcats work in an area tonight, all three by the coming morning (SeasonWindowRules.NightDate): in the work season of a
        /// grooming shed, or while a groomed trail is open after it. The player's own months (<paramref name="over"/>, SeasonWindowRules.Over)
        /// close that trail before the morning, so it does not count then.</summary>
        public static bool GroomsTonight(bool gunSeason, bool openSeason, bool over, bool trailOpen) =>
            WorkSeason(CloseKind.GroomingShed, gunSeason, openSeason) || (trailOpen && !over);

        /// <summary>GroomsTonight's trailOpen from the last snow pass. <paramref name="openPiste"/> counts the open 1.0.x
        /// runs too. An area without a new piste (<paramref name="hasPiste"/>) counts as open. So does every area before the first pass of a load.</summary>
        public static bool TrailOpen(bool passRead, bool hasPiste, bool openPiste) => !passRead || !hasPiste || openPiste;

        /// <summary>The avalanche danger that opens a ski patrol: Moderate, one word under the danger of the morning control
        /// (AvalancheRules.ControlAt). The danger needs hours from one to the other, so the patrol covers the trails in time.</summary>
        public const int PatrolDangerWord = 1;

        /// <summary>The avalanche danger alone asks for the patrol, in any month. <paramref name="dangerWord"/>: DangerLevel, -1 = not known
        /// or hazards off.</summary>
        public static bool PatrolDanger(int dangerWord) => dangerWord >= PatrolDangerWord;

        /// <summary>A ski patrol that the resort closed has work before its area is back in season: the danger, a trail that is open now, or
        /// in the work season a trail with snow enough for a groomer. No part of it waits for the patrol, so a closed patrol never keeps
        /// itself closed.</summary>
        public static bool PatrolWork(bool workSeason, int dangerWord, bool openTrail, bool snowOnTrail) =>
            PatrolDanger(dangerWord) || openTrail || (workSeason && snowOnTrail);

        /// <summary>The close of one ski patrol waits while the danger or an open trail asks for it (<paramref name="urgent"/>), then comes
        /// once. <paramref name="held"/>: this patrol has such a close. The caller also sets it for a patrol that opens outside the work
        /// season: a storm in summer opens it for the time of the danger only.</summary>
        /// <returns>The close is due now.</returns>
        public static bool PatrolCloseDue(bool due, bool urgent, ref bool held)
        {
            due |= held;
            held = due && urgent;
            return due && !urgent;
        }

        /// <summary>The close of an open ski patrol waits as in PatrolCloseDue while the hazards are on and the first pass of this load has not
        /// given a danger yet (<paramref name="dangerKnown"/>: SkiHazardSystem.DangerKnown): it may stand open for that danger. The wait opens
        /// no closed patrol. It ends after <see cref="DangerWaitMaxPolls"/> polls (<paramref name="waitedPolls"/>) without a first pass.</summary>
        public static bool AwaitsDanger(bool areaOff, bool closeWaits, bool dangerKnown, int waitedPolls) =>
            areaOff && closeWaits && !dangerKnown && waitedPolls < DangerWaitMaxPolls;

        /// <summary>The most polls a load holds a patrol's close for the danger: 32 polls of 256 sim frames, about 137 s at speed 1. The first
        /// hazard pass comes at most 11 updates of 256 frames after its inputs are ready (HazardRules.SliceCap, TreeDeferCap).</summary>
        public const int DangerWaitMaxPolls = 32;

        /// <summary>The policy event of the player that must win over event <paramref name="close"/>, a close by the resort: the last event of the
        /// frame for the same building and option that the resort did not write. -1 = none. PlayerSwitchSystem says why.</summary>
        public static int PlayerSwitchOver(int close, int count, Func<int, bool> sameSwitch, Func<int, bool> byResort)
        {
            for (int i = count - 1; i >= 0; i--)
                if (i != close && sameSwitch(i) && !byResort(i))
                    return i;
            return -1;
        }

        /// <summary>Whether one kind of building of an area rests (RestDue).</summary>
        public struct RestState
        {
            public bool Known, Rests;
        }

        /// <summary>A close is due for the depot, the sheds, the pump houses or the patrols of an area: they just began to rest (the area is off-season
        /// outside WorkSeason). At the first look of a load it is due only if the save holds no building of the area that the resort closed
        /// (<paramref name="closedInSave"/>). If it holds one, this rest began before the save, and a building that is on was switched on by
        /// the player (or built since).</summary>
        public static bool RestDue(ref RestState s, bool rests, bool closedInSave)
        {
            bool due = rests && (s.Known ? !s.Rests : !closedInSave);
            s.Known = true;
            s.Rests = rests;
            return due;
        }

        /// <summary>CloseActionOf for the depot, a grooming shed, a pump house and a ski patrol. <paramref name="workSeason"/>: WorkSeason,
        /// in which nothing closes (for a patrol also while the danger asks for it: PatrolDanger). <paramref name="work"/>: there is
        /// something to do now (snow guns want water, a trail has snow to groom, PatrolWork): in the work season it opens a building the
        /// resort closed, before the first trail opens. It stays open until the next rest begins. <paramref name="servesTram"/>: the coach
        /// of an area whose tram takes summer sightseers.</summary>
        public static CloseAction ServiceActionOf(bool enabled, bool linked, bool areaKnown, bool areaOff, bool workSeason, bool work, bool closeDue,
            bool inactive, bool closedByResort, bool servesTram)
        {
            bool off = areaOff && !(closedByResort ? workSeason && work : workSeason);
            return CloseActionOf(enabled, linked, areaKnown, off, closeDue, inactive, closedByResort, servesTram);
        }

        /// <summary>A Close of a building that may serve a tram (<paramref name="mayServeTram"/>: a lodge or the bus depot) waits while the
        /// tram lodges are not known yet (<paramref name="tramKnown"/>: the lift charge's first snapshot of the load with the lift census
        /// built and the resort links ready, SkiLiftChargeSystem.TramLodgesKnown). Before that servesTram reads false for every lodge, so
        /// the first poll after a load would close the tram's own lodges and the next snapshot would open them again (the attraction
        /// provider would leave them and come back seconds later). The held close stays due for the next poll.
        /// The hold always ends: after <see cref="TramHoldMaxPolls"/> polls with a hold (<paramref name="heldPolls"/>) the close goes
        /// ahead with what the lift charge knows. That covers a load where the census never builds (no lift line prefab resolved, the
        /// census disabled by an error) or the resort links never come.</summary>
        public static bool HoldsCloseForTram(CloseAction action, bool mayServeTram, bool tramKnown, int heldPolls) =>
            action == CloseAction.Close && mayServeTram && !tramKnown && heldPolls < TramHoldMaxPolls;

        /// <summary>The most polls a load holds a lodge close for the tram lodges: 16 polls of 256 sim frames, about 68 s at speed 1.
        /// The tram lodges are known within a few seconds of a load on the test cities (the first recompute of the resort links).</summary>
        public const int TramHoldMaxPolls = 16;
    }
}
