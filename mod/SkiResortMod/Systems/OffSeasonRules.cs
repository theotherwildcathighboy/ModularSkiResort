// OffSeasonRules - the pure rules of the off-season half staffing. Linked into tests/BuildingBatch.
//
// A ski area is off-season once its released score has counted no open run for HoldToOffFrames (12 game hours). It is in season again once
// a run has counted for HoldToOnFrames (one game hour, LiftClosedRule.HoldFrames). While off-season and the setting is on, each lodge and
// the ski school of that area keeps HalfJobs(full) workplaces (A-frame 4 to 2, chalet 12 to 6, grand lodge 18 to 9, school 4 to 2, plus the
// hut's 4 to 2 and the summit lodge's 8 to 4 on the Welcome Sign). Patrol stays full (rescue is a year-round job). Not linked / no score
// yet / score held: in season. Staff is halved, upkeep is not. With OffSeasonCloseLodges on, the same buildings are deactivated when the area
// turns off-season (vanilla's Inactive: upkeep x0.1, no wages) and the ones this mod deactivated are activated in season (CloseActionOf).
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
        /// observation after a load is taken at once (the saved staff already match it). Returns Off.</summary>
        public static bool Step(ref OffSeasonState s, bool noOpenRun, uint nowFrame)
        {
            if (!s.Known)
            {
                s.Known = true;
                s.Off = noOpenRun;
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
            uint hold = noOpenRun ? HoldToOffFrames : HoldToOnFrames;
            if (unchecked(nowFrame - s.PendingSince) >= hold)
            {
                s.Off = noOpenRun;
                s.Pending = false;
            }
            return s.Off;
        }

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

        /// <summary>Lodges and the ski school are seasonal. Patrol and everything else keep their staff all year</summary>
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

        /// <summary>CloseActionOf with the summer lodge: a lodge within SkiLiftSpreadRules.TramReachM of a tram's base
        /// (<paramref name="servesTram"/>) is the tram's sightseers' lodge. It is never closed off-season (half staff still applies), and one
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

        /// <summary>A Close of a building that may serve a tram (<paramref name="mayServeTram"/>: a lodge, not the school) waits while the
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
