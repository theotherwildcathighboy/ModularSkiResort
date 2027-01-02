// Pure rules of the custody core (the custody state x event matrix):
// what happens to a citizen in our custody (in a lift line, on a chair / cabin / tram carriage, on a holding anchor, later on a ski carrier
// or a deck seat) when an event hits it. SkiRiderSystem asks Decide; the matrix table below is the gate's source, and
// tests/LiftBatch CustodyRulesTests (CR-1..CR-6) pins both. Also the power debounce, the hold window and the seat / slot geometry.
// Pure file: System and Unity.Mathematics only (Burst-safe except the string members, which are for logs and the host).
// Outcomes:
//   Untouched  the event does not touch this rider.
//   Hold       the rider goes to (or stays on) the holding anchor at its base station: one Set of CurrentVehicle + Relative, no structural
//              change on the rider (the handoffs of the lift spike); it re-boards a chair of that station when one is there.
//   Release    the vanilla release (AmusementRideDeletedBuildingCleanupSystem.DetachOccupant recipe) at the composed pose, EngagedInActivity
//              removed.
//   Drop       the game removed the creature or the citizen: forget it, free its seat, never touch the entity again.
//   EngineLimit an outcome we cannot change and accept (a mod-less load keeps riders seated in placeholders, gate G-U).
//   Later      a cell owned by a later feature; none is left (LiftBatch CR-1). The ski carrier row, the closing-time and lodge-removed cells and the
//              deck seat row (the lunch seat) are decided. On a deck seat, Reroute means the lunch's end path (DecideLunch).
//   Reroute    the rider leaves this lift's line for the line of another lift in reach of its lodge that takes riders; with none it
//              leaves for the day (a hidden walk to its lodge, released there, the leisure visit ends). Close lift on a line or a holding
//              anchor. SkiLiftDayRules has the day's rules.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The matrix rows: where the rider is.</summary>
    public enum CustodyState : byte { Line = 0, Chair = 1, Holding = 2, SkiCarrier = 3, DeckSeat = 4, Bus = 5 }

    /// <summary>The matrix columns: what happens.</summary>
    public enum CustodyEvent : byte
    {
        CarrierDeleted = 0,   // the rider's own chair / anchor / carrier gets Deleted (section edit, reconnect respawn, a foreign delete)
        HostRemoved = 1,      // the base station (or lodge) bulldozed; Move It is a reconnect (CarrierDeleted) plus a host move
        LiftRemoved = 2,      // the whole line gone (every section) or Delete all
        TrailEdit = 3,        // trail edit, delete, terraform refit, conversion
        PowerCut = 4,         // the loop gate reads Hold (no power or closed) for the debounce window
        CloseLift = 5,        // the player's Close lift: boarding stops, the carriers run until empty, then hold
        CitizenGone = 6,      // citizen vanished, dead, sick, arrested
        SaveLoad = 7,
        ModlessLoad = 8,
        ForeignCart = 9,      // a DLC ride or another mod's cart nearby
        ClosingTime = 10,     // the rider's day deadline passed (the area's closing): run until empty (SkiLiftDayRules.InLine / AtTop)
        LodgeRemoved = 11,    // the rider's lodge bulldozed or moved: it skis on; when it leaves it is released at the station walk lane
    }

    public enum CustodyOutcome : byte { Untouched = 0, Hold = 1, Release = 2, Drop = 3, EngineLimit = 4, Later = 5, Reroute = 6 }

    /// <summary>One matrix cell: the outcome, the test that proves it and who owns it.</summary>
    public readonly struct CustodyCell
    {
        public readonly CustodyState State;
        public readonly CustodyEvent Event;
        public readonly CustodyOutcome Outcome;
        public readonly string Proof;   // bridge test / host test / "engine limit: ..." / the owning round

        public CustodyCell(CustodyState state, CustodyEvent ev, CustodyOutcome outcome, string proof)
        {
            State = state;
            Event = ev;
            Outcome = outcome;
            Proof = proof;
        }
    }

    /// <summary>The load adoption's wait for the lift loops (SkiRiderSystem.Adopt): adopt once a loop is known, or after MaxFrames frames
    /// of THIS load (ten seconds). The wait counts the frames of this load, not of the session, because a session-long counter would make every load
    /// after the first adopt on its first frame with no loop known. OnLoad restarts it. tests/LiftBatch T350-ADOPT.</summary>
    public struct AdoptWait
    {
        public const int MaxFrames = 600;
        public int Frames;

        public void OnLoad() => Frames = 0;

        public bool Tick(int loopsKnown)
        {
            Frames++;
            return loopsKnown > 0 || Frames >= MaxFrames;
        }
    }

    public static class SkiCustodyRules
    {
        /// <summary>With the adoption pending, a frame that built the loops does nothing else; the adoption runs on the next frame. Without
        /// loops (AdoptWait's cap) nothing waits, and after MaxAdoptHolds such frames in one load (the movers rebuilding frame after frame)
        /// the adoption waits no more.</summary>
        public static bool AdoptWaitsAFrame(bool loopsBuiltThisFrame, int loopsKnown, int holdsSoFar) =>
            loopsBuiltThisFrame && loopsKnown > 0 && holdsSoFar < MaxAdoptHolds;

        public const int MaxAdoptHolds = 4;

        /// <summary>The release warm (SkiRiderSystem.Warm.cs) runs on a frame of its own after the adoption: pending, the adoption done on
        /// an earlier frame, no loop build this frame, a base station known.</summary>
        public static bool WarmNow(bool warmPending, bool adoptPending, bool adoptedThisFrame, bool loopsBuiltThisFrame, int basesKnown) =>
            warmPending && !adoptPending && !adoptedThisFrame && !loopsBuiltThisFrame && basesKnown > 0;

        public const int StateCount = 6;
        public const int EventCount = 12;

        /// <summary>Simulation frames a lift must stand without power before it counts as held for want of power (about 11 game minutes; 4 s
        /// of wall time at speed 8): its line leaves, it bills the held share (LiftClosedRule.NoPowerHoldFrames), a top block downloads its
        /// riders (HazardRules.TopBlockDownloadFrames). A flicker shorter than this does nothing.</summary>
        public const uint PowerDebounceFrames = 2048;

        /// <summary>Simulation frames the loop gate must read Hold, with the census armed and the row known, before the riders on its chairs
        /// are evacuated (PowerDebounce): one game hour, the hold window. A stopped chair keeps its riders seated through a short cut, as a
        /// real lift does while the crew restarts it. LiftLoopHold.GateOf reads Run while the row is unknown (a load reads Run, then Hold),
        /// so the window starts only once the row is known.</summary>
        public const uint PowerReleaseFrames = HoldWindowFrames;

        /// <summary>Simulation frames a rider waits on a holding anchor for a chair of its station (one game hour, 10,923 frames). Then it
        /// is released at the anchor: the lift was bulldozed, or its redo takes long. A paused game never times out.</summary>
        public const uint HoldWindowFrames = 10923;

        /// <summary>Line slot spacing on an anchor (m), single file along the anchor's -z (spike Q9: 0.8 m reads as a queue).</summary>
        public const float SlotSpacingM = 0.8f;

        /// <summary>Slots per file on a holding anchor before the next file starts 0.8 m to the side.</summary>
        public const int SlotsPerFile = 40;

        /// <summary>The removal policy (the removal policy). hostStands: the rider's base station
        /// exists and is not Deleted (for a ski carrier: its run). deleteAll: SkiDeleteAllSystem ran this frame. The lift rows, the
        /// ski-carrier row (DecideSki) and the deck-seat row (DecideLunch) decide.</summary>
        public static CustodyOutcome Decide(CustodyState state, CustodyEvent ev, bool hostStands, bool deleteAll)
        {
            if (state == CustodyState.DeckSeat)
                return DecideLunch(ev, deleteAll);
            if (state == CustodyState.SkiCarrier)
                return DecideSki(ev, hostStands, deleteAll);
            if (state == CustodyState.Bus)
                return DecideBus(ev, hostStands, deleteAll);
            switch (ev)
            {
                case CustodyEvent.CarrierDeleted:
                    return hostStands && !deleteAll ? CustodyOutcome.Hold : CustodyOutcome.Release;
                case CustodyEvent.HostRemoved:
                    return CustodyOutcome.Release;
                case CustodyEvent.LiftRemoved:
                    // Delete all takes the stations in the same frame: release there. A line bulldozed section by section with the station
                    // standing is a run of CarrierDeleted: held, then released at the station when the hold window ends.
                    return deleteAll || !hostStands ? CustodyOutcome.Release : CustodyOutcome.Hold;
                case CustodyEvent.TrailEdit:
                    return CustodyOutcome.Untouched;
                case CustodyEvent.PowerCut:
                    return state == CustodyState.Chair ? CustodyOutcome.Release : CustodyOutcome.Untouched;
                case CustodyEvent.CloseLift:
                    // Boarding stops; the carriers run until empty (a chair rider rides to the top and gets off there).
                    return state == CustodyState.Chair ? CustodyOutcome.Untouched : CustodyOutcome.Reroute;
                case CustodyEvent.ClosingTime:
                case CustodyEvent.LodgeRemoved:
                    return CustodyOutcome.Untouched;
                case CustodyEvent.CitizenGone:
                    return CustodyOutcome.Drop;
                case CustodyEvent.SaveLoad:
                    return CustodyOutcome.Untouched;
                case CustodyEvent.ModlessLoad:
                    return CustodyOutcome.EngineLimit;
                case CustodyEvent.ForeignCart:
                    return CustodyOutcome.Untouched;
                default:
                    return CustodyOutcome.Untouched;
            }
        }

        /// <summary>The ski carrier row (SkiCarrierSystem). Hold here means: the skier keeps custody without a release. A carrier
        /// Deleted under a standing run: a fresh carrier at the same arc takes the rider (one Set). The run gone (deleted, unbound, no
        /// spine after an edit): the rider goes into the line of its run's bottom lift (SkiRiderSystem.TakeIntoLine), else it is released at
        /// the nearest walk lane. Delete all releases in the deletion frame. A lift bulldozed, closed or out of power does not touch a
        /// skier on the run: at the run's end a lift that takes no riders sends it home (SkiCarrierRules.AtBottom).
        /// The run graph adds no new cell. A chain to the next run and a rehost (the run left: a trail deleted, converted, split, cut or joined;
        /// the skier moves onto the run it stands on) keep the SAME carrier and seat: only the carrier's m_Host moves (WithHost), no
        /// CurrentVehicle is written. HostRemoved waits up to SuccessorWaitFrames for that run, then this row's Hold / Release as before.</summary>
        private static CustodyOutcome DecideSki(CustodyEvent ev, bool hostStands, bool deleteAll)
        {
            switch (ev)
            {
                case CustodyEvent.CarrierDeleted:
                    return hostStands && !deleteAll ? CustodyOutcome.Hold : CustodyOutcome.Release;
                case CustodyEvent.HostRemoved:
                    return deleteAll ? CustodyOutcome.Release : CustodyOutcome.Hold;
                case CustodyEvent.LiftRemoved:
                    return deleteAll ? CustodyOutcome.Release : CustodyOutcome.Untouched;
                case CustodyEvent.CitizenGone:
                    return CustodyOutcome.Drop;
                case CustodyEvent.ModlessLoad:
                    return CustodyOutcome.EngineLimit;
                default:
                    return CustodyOutcome.Untouched;   // TrailEdit (re-projected), PowerCut, CloseLift, SaveLoad, ForeignCart, ClosingTime, LodgeRemoved
            }
        }

        /// <summary>The Ski Bus row (SkiRiderSystem.Bus.cs, BusHome.cs): a guest waits at the stop, rides in the coach, or waits at the lodge for the ride
        /// home. The host is the stop. Hold: on the way up he waits at the stop (again), on the way home he gets off there. Release: he goes home
        /// from where he is. Lifts, power and trails do not reach him.</summary>
        private static CustodyOutcome DecideBus(CustodyEvent ev, bool hostStands, bool deleteAll)
        {
            switch (ev)
            {
                case CustodyEvent.CarrierDeleted:
                    return hostStands && !deleteAll ? CustodyOutcome.Hold : CustodyOutcome.Release;
                case CustodyEvent.HostRemoved:
                    return CustodyOutcome.Release;
                case CustodyEvent.LiftRemoved:
                    return deleteAll ? CustodyOutcome.Release : CustodyOutcome.Untouched;
                case CustodyEvent.CitizenGone:
                    return CustodyOutcome.Drop;
                case CustodyEvent.ModlessLoad:
                    return CustodyOutcome.EngineLimit;
                default:
                    return CustodyOutcome.Untouched;
            }
        }

        /// <summary>The deck seat row (the lunch seat: SkiSkierCarrierA kind 7, m_Host = the lodge).
        /// Reroute here means: the lunch ends now and the rider takes the lunch's end path (SkiLunchRules.EndRoute: its lift's line, another
        /// lift's line or the way home; never a release at the roadless lodge). The seat deleted or the lodge removed: the end path, Delete
        /// all releases at the linked lift's base walk lanes. A lift bulldozed, a trail edit, a power cut or Close lift: the lunch goes on and
        /// its end follows the line rules. A load: adopted, lunch over (the end path at once).</summary>
        private static CustodyOutcome DecideLunch(CustodyEvent ev, bool deleteAll)
        {
            switch (ev)
            {
                case CustodyEvent.CarrierDeleted:
                case CustodyEvent.HostRemoved:
                    return deleteAll ? CustodyOutcome.Release : CustodyOutcome.Reroute;
                case CustodyEvent.LiftRemoved:
                    return deleteAll ? CustodyOutcome.Release : CustodyOutcome.Untouched;
                case CustodyEvent.CitizenGone:
                    return CustodyOutcome.Drop;
                case CustodyEvent.SaveLoad:
                    return CustodyOutcome.Reroute;
                case CustodyEvent.ModlessLoad:
                    return CustodyOutcome.EngineLimit;
                default:
                    return CustodyOutcome.Untouched;   // TrailEdit, PowerCut, CloseLift, ForeignCart, ClosingTime, LodgeRemoved
            }
        }

        /// <summary>The vehicle kinds whose riders SkiRiderSystem adopts at a load: chairs, cabins, carriages, line and holding anchors,
        /// and the lunch seat. A ski carrier (6) is SkiCarrierSystem's; 0 and the reserved kinds are left alone (the heal's).</summary>
        public static bool AdoptsKind(byte kind) => (kind >= KindChair && kind <= KindHoldingAnchor) || kind == KindDeckSeat;

        /// <summary>Why the load's adoption (SkiRiderSystem.Adopt) leaves a seated rider alone. None: it adopts it (AdoptsKind).
        /// SkiCarrier: a skier on a run or a boot walker on a ski carrier, adopted by SkiCarrierSystem. Unknown: a kind this build does not
        /// know.</summary>
        public enum LoadSkip : byte { None = 0, SkiCarrier = 1, Unknown = 2 }

        public static LoadSkip LoadSkipOf(byte kind) =>
            AdoptsKind(kind) ? LoadSkip.None : kind == KindSkiCarrier ? LoadSkip.SkiCarrier : LoadSkip.Unknown;

        /// <summary>The matrix as the tests state it: every cell with its outcome and its proof. Rows SkiCarrier and DeckSeat belong to
        /// the ski carrier and the lunch seat. CR-2 checks that every cell agrees with Decide (host stands, no Delete all; LiftRemoved row = Delete all).</summary>
        public static CustodyCell[] Matrix()
        {
            const string Hook = "bridge: hook proof (L1 step 1)";
            var cells = new System.Collections.Generic.List<CustodyCell>
            {
                // in line (anchor)
                new CustodyCell(CustodyState.Line, CustodyEvent.CarrierDeleted, CustodyOutcome.Hold, Hook + ": riders of a Deleted anchor move to the station's holding anchor"),
                new CustodyCell(CustodyState.Line, CustodyEvent.HostRemoved, CustodyOutcome.Release, Hook + " event station"),
                new CustodyCell(CustodyState.Line, CustodyEvent.LiftRemoved, CustodyOutcome.Release, "bridge: Delete all (L1 step 1 d)"),
                new CustodyCell(CustodyState.Line, CustodyEvent.TrailEdit, CustodyOutcome.Untouched, "host: Decide; L1 has no trail (T2a re-checks)"),
                new CustodyCell(CustodyState.Line, CustodyEvent.PowerCut, CustodyOutcome.Untouched, "host: Decide; the line waits (L2 empties it at closing)"),
                new CustodyCell(CustodyState.Line, CustodyEvent.CloseLift, CustodyOutcome.Reroute, "bridge: rider close on a lift with a line (L2-REPORT T-L3); host: Decide"),
                new CustodyCell(CustodyState.Line, CustodyEvent.ClosingTime, CustodyOutcome.Untouched, "host: SkiLiftDayRules.InLine (LD-3, last ride then leave); bridge: T-L2 every skier off by closing + grace"),
                new CustodyCell(CustodyState.Line, CustodyEvent.LodgeRemoved, CustodyOutcome.Untouched, "bridge: T-L6 bulldoze the lodge with a line, riders leave at the station walk lane"),
                new CustodyCell(CustodyState.Line, CustodyEvent.CitizenGone, CustodyOutcome.Drop, "bridge: vanish probe + soak; Exists before each touch"),
                new CustodyCell(CustodyState.Line, CustodyEvent.SaveLoad, CustodyOutcome.Untouched, "bridge: save / load with riders in every state"),
                new CustodyCell(CustodyState.Line, CustodyEvent.ModlessLoad, CustodyOutcome.EngineLimit, "engine limit: riders stay in placeholders (SPIKE Q6, G-U); 1.0.6 heals"),
                new CustodyCell(CustodyState.Line, CustodyEvent.ForeignCart, CustodyOutcome.Untouched, "bridge: DLC ride next to the lift, foreign count unchanged"),
                // boarding / on chair / unloading
                new CustodyCell(CustodyState.Chair, CustodyEvent.CarrierDeleted, CustodyOutcome.Hold, Hook + " (a) section redo, (b) reconnect respawn: hold, re-board"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.HostRemoved, CustodyOutcome.Release, Hook + " event station"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.LiftRemoved, CustodyOutcome.Release, Hook + " (c) bulldoze the lift, (d) Delete all"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.TrailEdit, CustodyOutcome.Untouched, "host: Decide; chairs never ride a trail"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.PowerCut, CustodyOutcome.Release, "host: PowerDebounce (CR-3); bridge: power cut on the lift"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.CloseLift, CustodyOutcome.Untouched, "host: LiftLoopHold.ClosedForGate (LH-C); bridge: T-L3 the carriers run until empty, then hold; a tram cabin still docked at its base unloads there (SkiLiftDayRules.OffAtBaseOnClose)"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.ClosingTime, CustodyOutcome.Untouched, "host: ClosedForGate + SkiLiftDayRules.AtTop (LD-4); bridge: T-L2 run until empty at closing"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.LodgeRemoved, CustodyOutcome.Untouched, "bridge: T-L6 riders reach the top and leave at the station walk lane"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.CitizenGone, CustodyOutcome.Drop, "bridge: vanish probe + soak; Exists before each touch"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.SaveLoad, CustodyOutcome.Untouched, "bridge: save / load with riders in every state (SPIKE Q5)"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.ModlessLoad, CustodyOutcome.EngineLimit, "engine limit: riders stay in placeholders (SPIKE Q6, G-U); 1.0.6 heals"),
                new CustodyCell(CustodyState.Chair, CustodyEvent.ForeignCart, CustodyOutcome.Untouched, "bridge: DLC ride next to the lift, foreign count unchanged"),
                // on holding anchor
                new CustodyCell(CustodyState.Holding, CustodyEvent.CarrierDeleted, CustodyOutcome.Hold, Hook + ": a fresh holding anchor takes them"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.HostRemoved, CustodyOutcome.Release, Hook + " event station"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.LiftRemoved, CustodyOutcome.Release, "bridge: Delete all; a bulldozed line with the station standing: hold window, then release at the station"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.TrailEdit, CustodyOutcome.Untouched, "host: Decide"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.PowerCut, CustodyOutcome.Untouched, "host: Decide; re-board waits for a running loop"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.CloseLift, CustodyOutcome.Reroute, "host: Decide; bridge: T-L3 (a held rider is rerouted like the line)"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.ClosingTime, CustodyOutcome.Untouched, "host: Decide; the hold window still ends the hold"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.LodgeRemoved, CustodyOutcome.Untouched, "host: Decide; released at the station like L1"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.CitizenGone, CustodyOutcome.Drop, "bridge: vanish probe; Exists before each touch"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.SaveLoad, CustodyOutcome.Untouched, "bridge: save / load, the anchor's m_Host rebuilds the station"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.ModlessLoad, CustodyOutcome.EngineLimit, "engine limit: placeholders (G-U); 1.0.6 heals and deletes the anchor"),
                new CustodyCell(CustodyState.Holding, CustodyEvent.ForeignCart, CustodyOutcome.Untouched, "bridge: DLC ride, foreign count unchanged"),
            };
            // on ski carrier (SkiCarrierSystem)
            const string Ski = "S1a merge pass";
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.CarrierDeleted, CustodyOutcome.Hold, Ski + ": carrier deleted under a standing run, a fresh carrier at the same arc takes the rider"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.HostRemoved, CustodyOutcome.Hold, Ski + ": run deleted mid-run, riders onto the run they stand on (S1b rehost, same carrier), else into the line of its bottom lift (else released at a walk lane)"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.LiftRemoved, CustodyOutcome.Release, Ski + ": Delete all releases in the deletion frame; a lift bulldozed alone leaves skiers on the run"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.TrailEdit, CustodyOutcome.Untouched, Ski + ": run edit / trail edit / conversion / terraform refit, carriers re-projected onto the new spine (S1b: a skier left off it moves to the run it stands on); host SC-3"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.PowerCut, CustodyOutcome.Untouched, "host: Decide; skiing needs no power, the bottom lift's gate decides the next lap"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.CloseLift, CustodyOutcome.Untouched, "host: SC-6 AtBottom, a lift that takes no riders sends the skier home at the run's end"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.ClosingTime, CustodyOutcome.Untouched, "host: LD-9 (DECISIONS 722) a rider past its deadline gets no carrier at the top; SC-6 AtBottom sends a skier home at the run's end"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.LodgeRemoved, CustodyOutcome.Untouched, "host: LD-9 the skier skis on; at the run's end it takes no line and is released at the bottom station (the release ladder, CR-7)"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.CitizenGone, CustodyOutcome.Drop, Ski + ": vanish op, carrier retired empty; Exists before each touch"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.SaveLoad, CustodyOutcome.Untouched, Ski + ": save mid-run, carriers adopted from m_Host + Transform"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.ModlessLoad, CustodyOutcome.EngineLimit, "engine limit: placeholders (G-U); 1.0.6 heals and deletes the marked carrier"));
            cells.Add(new CustodyCell(CustodyState.SkiCarrier, CustodyEvent.ForeignCart, CustodyOutcome.Untouched, Ski + ": ownerless carriers, no vanilla ride system reads them"));
            // on a deck seat: the lunch seat (SkiRiderSystem.Lunch.cs)
            const string Lunch = "T351a slot";
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.CarrierDeleted, CustodyOutcome.Reroute, Lunch + ": the lunch seat deleted, the lunch ends now (its lift's line, another lift's line or home); host LU-6 EndRoute"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.HostRemoved, CustodyOutcome.Reroute, Lunch + " step 5: bulldoze a linked lodge at lunch, its lunchers ski on; the seat retires empty"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.LiftRemoved, CustodyOutcome.Release, Lunch + " step 5: Delete all at lunch (0 riders, 0 orphan seats); a lift bulldozed alone: the lunch goes on, the end takes another lift or home (LU-6)"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.TrailEdit, CustodyOutcome.Untouched, "host: Decide; a lunch is at a lodge, no trail"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.PowerCut, CustodyOutcome.Untouched, Lunch + " step 5: power cut at lunch; the end path finds the line rules (the line waits)"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.CloseLift, CustodyOutcome.Untouched, "host: LU-6 EndRoute, a closed linked lift sends the end to another lift's line or home"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.ClosingTime, CustodyOutcome.Untouched, "host: LU-2 MayLunch (no lunch ends past the deadline), LU-6 past the deadline -> home"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.LodgeRemoved, CustodyOutcome.Untouched, "host: Decide; the home lodge gone, the lunch goes on, the end path's lap rules send it home (LD-9)"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.CitizenGone, CustodyOutcome.Drop, Lunch + ": RiderLive drops it, the lunch job removes the entry (citizen gone, LB-1)"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.SaveLoad, CustodyOutcome.Reroute, Lunch + " step 6: save at lunch, reload: adopted and ended, buffers back within 64 frames, seat count constant"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.ModlessLoad, CustodyOutcome.EngineLimit, "engine limit: placeholders (G-U); 1.0.6 heals and deletes the marked seat"));
            cells.Add(new CustodyCell(CustodyState.DeckSeat, CustodyEvent.ForeignCart, CustodyOutcome.Untouched, "host: Decide; an ownerless hidden seat, no vanilla ride system reads it"));
            // waiting for the Ski Bus or in it
            const string Bus = "host: Decide; game: the ski bus sheet";
            foreach (CustodyEvent ev in new[] { CustodyEvent.CarrierDeleted, CustodyEvent.HostRemoved, CustodyEvent.LiftRemoved, CustodyEvent.TrailEdit, CustodyEvent.PowerCut,
                         CustodyEvent.CloseLift, CustodyEvent.CitizenGone, CustodyEvent.SaveLoad, CustodyEvent.ModlessLoad, CustodyEvent.ForeignCart, CustodyEvent.ClosingTime, CustodyEvent.LodgeRemoved })
                cells.Add(new CustodyCell(CustodyState.Bus, ev, ev == CustodyEvent.CarrierDeleted ? CustodyOutcome.Hold
                    : ev == CustodyEvent.HostRemoved || ev == CustodyEvent.LiftRemoved ? CustodyOutcome.Release : ev == CustodyEvent.CitizenGone ? CustodyOutcome.Drop
                    : ev == CustodyEvent.ModlessLoad ? CustodyOutcome.EngineLimit : CustodyOutcome.Untouched, Bus));
            return cells.ToArray();
        }

        // SkiCustodyVehicle.m_Kind values, mirrored here so this file stays pure (LiftBatch links it without Unity.Entities).
        // SaveBatch (which links SkiCustodyVehicle.cs) checks that both lists agree.
        public const byte KindChair = 1, KindCabin = 2, KindCarriage = 3, KindLineAnchor = 4, KindHoldingAnchor = 5,
            KindSkiCarrier = 6, KindDeckSeat = 7;

        /// <summary>Which matrix row a custody vehicle kind (SkiCustodyVehicle.m_Kind) is. Chairs, cabins and tram carriages are the
        /// Chair row; an unknown or reserved kind is the Holding row (released with its host, never re-boarded by kind).</summary>
        public static CustodyState StateOfKind(byte kind)
        {
            switch (kind)
            {
                case KindChair:
                case KindCabin:
                case KindCarriage:
                    return CustodyState.Chair;
                case KindLineAnchor:
                    return CustodyState.Line;
                case KindSkiCarrier:
                    return CustodyState.SkiCarrier;
                case KindDeckSeat:
                    return CustodyState.DeckSeat;
                default:
                    return CustodyState.Holding;
            }
        }

        /// <summary>The Relative position of slot i on an anchor: single file along -z, a new file every SlotsPerFile, 0.8 m apart.</summary>
        public static float3 SlotOffset(int slot)
        {
            int s = math.max(slot, 0);
            return new float3(SlotSpacingM * (s / SlotsPerFile), 0f, -SlotSpacingM * (s % SlotsPerFile));
        }

        /// <summary>How high the sitting clip (JoyRideSitting) sits over the rider's origin, and how far ahead of the cushion center the
        /// origin goes: calibrated on the DQ4 (ride spike Q1, "four citizens sit believably"), whose Relative (y 0, z 0.1) put the origin
        /// 0.400 under the cushion top (lift_chair.py:340 DQ_SEAT_TOP) and 0.027 ahead of the cushion center (pan x 0.073, :1113).</summary>
        public const float SitDatumM = 0.4f, SitAheadM = 0.027f;
        /// <summary>The DQ4's rider datum (carriers.json dq seat_top_m / seat_z_m): the seat when the lift type is unknown, which reproduces
        /// the legacy bench offset (y 0, z 0.1). A cabin of an unknown type stands on its origin (y 0).</summary>
        public const float LegacySeatTopM = 0.4f, LegacySeatZM = 0.073f;

        /// <summary>How a carrier holds its riders. Floor = a cabin (standing rows). Bench = a chair (they sit). Bar = a T-bar (they
        /// stand on the snow, one on each side of the stick).</summary>
        public enum SeatLook : byte { Floor = 0, Bench = 1, Bar = 2 }

        /// <summary>The look of a carrier of <paramref name="kind"/> (Kind*) on a lift of <paramref name="liftId"/> (null = unknown: a
        /// chair's bench).</summary>
        public static SeatLook LookOf(byte kind, string liftId) =>
            kind != KindChair ? SeatLook.Floor : liftId == "tbar" ? SeatLook.Bar : SeatLook.Bench;

        /// <summary>The Relative position of a place on any carrier. A Bar's datum is the feet: seatTopM under and seatZM ahead of the
        /// stick's origin on an upright stick, SeatPitchM apart. A pulling stick leans, and the riders stand upright: TBarRules.RiderSeat.</summary>
        public static float3 SeatOffset(int seat, int seats, SeatLook look, float seatTopM, float seatZM)
        {
            if (look != SeatLook.Bar)
                return SeatOffset(seat, seats, look == SeatLook.Bench, seatTopM, seatZM);
            int n = math.max(seats, 1);
            var at = new float3((math.clamp(seat, 0, n - 1) - (n - 1) * 0.5f) * SeatPitchM, seatTopM, seatZM);
            return TBarRules.BarPivot + math.mul(SeatRotation(look), at - TBarRules.BarPivot);
        }

        /// <summary>A rider's rotation in the carrier's frame: the lean of a pulling stick turned back, so the rider stands upright.</summary>
        public static quaternion SeatRotation(SeatLook look) => look == SeatLook.Bar ? quaternion.RotateX(-TBarRules.RakeRad) : quaternion.identity;

        /// <summary>The riders' pitch across a bench or a bar, m.</summary>
        public const float SeatPitchM = 0.6f;

        /// <summary>How near the top station's origin a carrier of this lift lets its riders off, m. A T-bar's ride to the last meters
        /// before the wheel; a fixed-grip chair's step off on the crest at the unload line (StationDeckRules); a detachable chair's or a
        /// cabin's anywhere under the terminal.</summary>
        public static float UnloadRadiusM(string liftId) => liftId == "tbar" ? TBarRules.UnloadFromM : liftId == "fixedGrip" ? CrestUnloadM : StationRadiusM;

        /// <summary>The fixed grip: from 1.43 m before the unload line (the lane is 1.8 m beside the origin) and all the way around the
        /// bullwheel (at most 2.0 m from the origin), so a chair is inside for at least 7 m of rope. A pass at 8x is 2.7 m.</summary>
        public const float CrestUnloadM = 2.3f;

        /// <summary>Whether a carrier at <paramref name="distSq"/> (plan, squared) from the top station's origin lets its riders off. A
        /// fixed-grip chair already on its way down (<paramref name="comingDown"/>: a pass came late) does so anywhere in the station: nobody
        /// rides down.</summary>
        public static bool UnloadsAtTop(string liftId, float distSq, bool comingDown)
        {
            float m = comingDown && liftId == "fixedGrip" ? StationRadiusM : UnloadRadiusM(liftId);
            return distSq < m * m;
        }

        /// <summary>A carrier this near a station's origin is at the station, m.</summary>
        public const float StationRadiusM = 14f;

        /// <summary>The Relative position of seat i on a chair of 'seats' seats (bench across x, 0.6 m apart, centered), or a cabin floor
        /// (rows of 4 across x, CabinPitchXM apart, rows CabinRowPitchM apart; a standing car of more than 8: CrowdAcross files, spread
        /// fill), centered.
        /// Seats past the capacity return the last seat. The pre-r109 datum (LegacySeat*, a cabin on its origin): the overload with the
        /// carrier's datum is the one to use when the lift type is known.</summary>
        public static float3 SeatOffset(int seat, int seats, bool bench) =>
            SeatOffset(seat, seats, bench, bench ? LegacySeatTopM : 0f, bench ? LegacySeatZM : 0f);

        /// <summary>SeatOffset on a carrier whose rider datum is <paramref name="seatTopM"/> / <paramref name="seatZM"/> (SkiCatalog
        /// LiftTypeDef SeatTopM / SeatZM, the body frame, origin = the lowest point). A bench seats the sitting clip SitDatumM under the
        /// cushion top and SitAheadM ahead of its center; a cabin stands its riders on the floor, the rows centered on seatZM.</summary>
        public static float3 SeatOffset(int seat, int seats, bool bench, float seatTopM, float seatZM)
        {
            int n = math.max(seats, 1);
            int i = math.clamp(seat, 0, n - 1);
            if (bench)
                return new float3((i - (n - 1) * 0.5f) * 0.6f, seatTopM - SitDatumM, seatZM + SitAheadM);
            if (n > 8)
            {
                // A standing car (the tram): CrowdAcross files across, rows along travel, centered, over the whole floor. Seat i takes
                // cell (i * stride) % n, so the first few riders spread over the floor instead of filling one corner row first.
                int crowdRows = (n + CrowdAcross - 1) / CrowdAcross;
                int cell = (int)((long)i * CrowdStride(n) % n);
                return new float3((cell % CrowdAcross - (CrowdAcross - 1) * 0.5f) * CrowdPitchXM, seatTopM,
                                  seatZM + (cell / CrowdAcross - (crowdRows - 1) * 0.5f) * CrowdPitchZM);
            }
            int perRow = math.min(4, n);
            int rows = (n + perRow - 1) / perRow;
            return new float3((i % perRow - (perRow - 1) * 0.5f) * CabinPitchXM, seatTopM,
                              seatZM + (i / perRow - (rows - 1) * 0.5f) * CabinRowPitchM);
        }

        /// <summary>A cabin floor (8 riders or fewer, the gondola): the pitch across a row and the pitch between the two rows along
        /// travel. 0.75 m (it was 0.60) leaves the aisle between the rows to the boarders' boards (RiderGearRules.AisleBoard): a 0.26 m
        /// deep rider stands 7 cm off a board's widest point (tests/test_cabin_holders.py H4, LiftBatch GR137-AISLE).</summary>
        public const float CabinPitchXM = 0.45f, CabinRowPitchM = 0.75f;

        /// <summary>A standing car's floor (more than 8 riders, the tram's 100): files across the car, their pitch across and the row
        /// pitch along travel. 5 x 0.6 m keeps shoulders 0.30 m inside the tram's 1.75 m half width; 20 rows of 0.34 m span 6.46 m of
        /// its 7.5 m floor (a full car is a packed car). Rows of 10 at 0.4 m would put the outer files at x +-1.8, through the
        /// long walls (riders outside the cabin in mid-air).</summary>
        public const int CrowdAcross = 5;
        public const float CrowdPitchXM = 0.6f, CrowdPitchZM = 0.34f;

        /// <summary>The fill stride of a standing car of <paramref name="n"/> places: the first value from n * 0.37 up that shares no
        /// factor with n, so (i * stride) % n visits every place once and consecutive riders land far apart (37 for 100).</summary>
        public static int CrowdStride(int n)
        {
            if (n <= 2)
                return 1;
            for (int s = math.max(1, (int)(n * 0.37f)); s < n; s++)
                if (Gcd(s, n) == 1)
                    return s;
            return 1;
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0)
            {
                int t = a % b;
                a = b;
                b = t;
            }
            return a;
        }

        /// <summary>The seat (0 .. seats - 1) whose SeatOffset is nearest <paramref name="at"/> (a rider's Relative position): how the
        /// boarding reads which seats a carrier's riders already hold.</summary>
        public static int SeatIndexOf(float3 at, int seats, bool bench, float seatTopM, float seatZM) =>
            SeatIndexOf(at, seats, bench ? SeatLook.Bench : SeatLook.Floor, seatTopM, seatZM);

        /// <summary>SeatIndexOf on a carrier of any look.</summary>
        public static int SeatIndexOf(float3 at, int seats, SeatLook look, float seatTopM, float seatZM)
        {
            int n = math.max(seats, 1), best = 0;
            float bestD = float.MaxValue;
            for (int k = 0; k < n; k++)
            {
                float d = math.distancesq(at, SeatOffset(k, n, look, seatTopM, seatZM));
                if (d < bestD)
                {
                    bestD = d;
                    best = k;
                }
            }
            return best;
        }

        /// <summary>The lowest seat not in <paramref name="taken"/> (bit k = seat k held), -1 when all <paramref name="seats"/> are held.
        /// A seat by load count would seat a rider on a held seat when a chair comes in with riders on seats 1 and 2 (two riders in one
        /// seat). Seats past 64 count as held.</summary>
        public static int FreeSeat(ulong taken, int seats)
        {
            int n = math.min(math.max(seats, 0), 64);
            for (int k = 0; k < n; k++)
                if ((taken & (1UL << k)) == 0UL)
                    return k;
            return -1;
        }

        /// <summary><paramref name="taken"/> with seat <paramref name="seat"/> held (a seat outside 0..63 changes nothing).</summary>
        public static ulong Take(ulong taken, int seat) => seat >= 0 && seat < 64 ? taken | (1UL << seat) : taken;

        /// <summary>Wrap-safe frames from 'since' to 'now' (uint simulation frames).</summary>
        public static uint FramesSince(uint since, uint now) => unchecked(now - since);

        /// <summary>A held rider's hold has run out (released at the anchor).</summary>
        public static bool HoldExpired(uint heldSince, uint now) => FramesSince(heldSince, now) >= HoldWindowFrames;

        // ---------------------------------------------------------------- the release spot
        // Every release puts the rider on a walk lane, so vanilla's own lane pick (HumanNavigationSystem.TryFindCurrentLane, a +-100 m box
        // around the creature, :662-671, decompile 1.7.0f1) finds a lane that leads somewhere. A rider released at
        // the composed pose off the paths despawns. The order: the nearest walk lane of the lift's station; else the nearest walk lane
        // within NearLaneRangeM (xz) of the composed pose; else (no walk lane within reach: a top station far up the mountain) the base
        // station's walk lane, a teleport the player never sees (the rider is hidden); else the composed pose (no base lane either).

        public enum ReleaseSpot : byte { StationLane = 0, NearLane = 1, Composed = 2, BaseLane = 3 }

        /// <summary>Vanilla's lane search half-box (HumanNavigationSystem.cs:670): a lane farther than this is never found from the spot.</summary>
        public const float NearLaneRangeM = 100f;

        /// <summary>The base-lane fallback's search rings (xz, m), first to last; the first ring with a walk lane wins. 100 m is the
        /// station's own ring; a base whose nearest real walk lane is farther (a highway shoulder walkway is not one) widens up to 1.6 km
        /// before the release falls back to the drawn pose.</summary>
        public static readonly float[] BaseLaneRangesM = { 200f, 400f, 800f, 1600f };

        /// <summary>How long a host's found station lanes are kept (sim frames, about one game hour, 262,144 frames a day / 24). A walk
        /// lane built nearer meanwhile is found at the next search: the kept pick stays valid (PickSpot checks it), only perhaps not the
        /// nearest.</summary>
        public const uint StationLanesKeepFrames = 262144u / 24u;

        /// <summary>Whether a host's station lane list made at <paramref name="madeAt"/> is still used at
        /// <paramref name="now"/>. Always in its own frame; never once the host's live / gone state changed (Delete all, a bulldozer: its
        /// remembered position is searched instead); an empty list only in its own frame (a station whose path is built a moment later
        /// must find it); a found list up to StationLanesKeepFrames (uint arithmetic, wrap-safe).</summary>
        public static bool KeepStationLanes(int count, uint madeAt, uint now, bool madeLive, bool liveNow)
        {
            if (madeAt == now)
                return true;
            if (madeLive != liveNow || count <= 0)
                return false;
            return now - madeAt <= StationLanesKeepFrames;
        }

        /// <summary>A pedestrian lane a released rider may be put on: not Unsafe (a jaywalk lane), not a Crosswalk, not OnWater, and not
        /// on a highway (an edge whose RoadData has UseHighwayRules). A highway carries "Highway Pedestrian Lane" shoulder walkways that are
        /// not part of the walk network: a rider released onto one gets a Failed path and is deleted (NoPathToHome) within ~80 frames.
        /// SkiRiderSystem.AddWalkLane asks this for every candidate.</summary>
        public static bool IsReleaseLane(bool unsafeLane, bool crosswalk, bool onWater, bool onHighway) =>
            !(unsafeLane || crosswalk || onWater || onHighway);

        /// <summary>The base-lane ladder as the game runs it: <paramref name="addWithin"/>(range, list) adds the release lanes within range
        /// (xz) of the base (SkiRiderSystem.AddLanesAround), called once per ring of BaseLaneRangesM, nearest first, until a ring holds
        /// any. <paramref name="into"/> ends with that ring's lanes. Returns its index, or -1 (empty) with none within the last ring. The
        /// same lanes and ring as one search out to the last ring cut by WidenToWalkLanes (LiftBatch CR-13).
        /// <paramref name="searches"/>: the tree searches it ran.</summary>
        public static int SearchRings(System.Action<float, List<WalkLane>> addWithin, List<WalkLane> into, out int searches)
        {
            searches = 0;
            for (int r = 0; r < BaseLaneRangesM.Length; r++)
            {
                into.Clear();
                addWithin(BaseLaneRangesM[r], into);
                searches++;
                if (into.Count > 0)
                    return r;
            }
            into.Clear();
            return -1;
        }

        /// <summary>SearchRings spread over steps (frames): the same rings in the same order, the same stop at the first ring that holds a
        /// lane, the same lanes in the same order when the world holds still between the steps. One ring's search is its collectors (each
        /// the whole tree query of the ring's box, run alone as the first unit of a step), then the expansion of every collected item into
        /// its walk lanes (lanesOf), then the range filter (within), the last two a slice per step that ends when stop(units done in
        /// this step) says so. Lanes and Ring hold the result once Done. Not thread-safe; LiftBatch CR-15 pins it against SearchRings.</summary>
        public sealed class RingSteps<TItem>
        {
            private readonly System.Action<float, List<TItem>>[] m_Collectors;
            private readonly System.Action<TItem, List<WalkLane>> m_LanesOf;
            private readonly System.Func<WalkLane, float, bool> m_Within;
            private readonly List<TItem> m_Items = new List<TItem>();
            private readonly List<WalkLane> m_Found = new List<WalkLane>();
            private int m_Phase, m_Cursor;

            /// <summary>The first ring's lanes that holds any (empty with none within the last ring), once Done.</summary>
            public readonly List<WalkLane> Lanes = new List<WalkLane>();
            /// <summary>The ring searched now, or once Done the ring of Lanes (-1: none within the last ring).</summary>
            public int Ring { get; private set; }
            public bool Done { get; private set; } = true;
            /// <summary>Steps and collector runs since Start.</summary>
            public int Steps { get; private set; }
            public int Collects { get; private set; }

            /// <param name="collectors">Each adds the items of one search tree whose bounds meet the ring's box (range, list).</param>
            /// <param name="lanesOf">Adds an item's release lanes (no range test).</param>
            /// <param name="within">A lane lies within range (xz) of the base.</param>
            public RingSteps(System.Action<float, List<TItem>>[] collectors, System.Action<TItem, List<WalkLane>> lanesOf,
                System.Func<WalkLane, float, bool> within)
            {
                m_Collectors = collectors;
                m_LanesOf = lanesOf;
                m_Within = within;
            }

            /// <summary>Starts over at the first ring.</summary>
            public void Start()
            {
                Ring = 0;
                Done = false;
                Steps = Collects = 0;
                BeginRing();
            }

            /// <summary>One step. True once Done. <paramref name="stop"/>(units) is asked after every unit of a slice (an item expanded, a
            /// lane tested); a step always does at least one unit.</summary>
            public bool Step(System.Func<int, bool> stop)
            {
                if (Done)
                    return true;
                Steps++;
                int units = 0;
                while (!Done)
                {
                    if (m_Phase < m_Collectors.Length)
                    {
                        if (units > 0)
                            return false;   // a tree query only as the first unit of a step
                        m_Collectors[m_Phase](BaseLaneRangesM[Ring], m_Items);
                        Collects++;
                        m_Phase++;
                        units++;
                    }
                    else if (m_Phase == m_Collectors.Length)
                    {
                        if (m_Cursor < m_Items.Count)
                        {
                            m_LanesOf(m_Items[m_Cursor++], m_Found);
                            units++;
                        }
                        else
                        {
                            m_Phase++;
                            m_Cursor = 0;
                            continue;
                        }
                    }
                    else
                    {
                        if (m_Cursor < m_Found.Count)
                        {
                            WalkLane l = m_Found[m_Cursor++];
                            if (m_Within(l, BaseLaneRangesM[Ring]))
                                Lanes.Add(l);
                            units++;
                        }
                        else
                        {
                            EndRing();
                            continue;
                        }
                    }
                    if (stop(units))
                        return Done;
                }
                return true;
            }

            private void BeginRing()
            {
                m_Items.Clear();
                m_Found.Clear();
                Lanes.Clear();
                m_Phase = m_Cursor = 0;
            }

            private void EndRing()
            {
                if (Lanes.Count > 0)
                {
                    Done = true;
                    m_Items.Clear();
                    m_Found.Clear();
                    return;
                }
                if (Ring + 1 >= BaseLaneRangesM.Length)
                {
                    Ring = -1;
                    Done = true;
                    BeginRing();
                    return;
                }
                Ring++;
                BeginRing();
            }
        }

        /// <summary>The base-lane ladder: the lanes of <paramref name="releasable"/> within the first ring of BaseLaneRangesM (xz, nearest
        /// point of each lane to <paramref name="at"/>) that holds any, added to <paramref name="into"/>. Returns that ring's index, or -1
        /// with no releasable lane within the last ring (the release then falls back to the drawn pose). The caller passes only lanes that
        /// pass IsReleaseLane, so the ladder ends at the walk network, never at a highway shoulder. the game runs SearchRings; this form
        /// over lanes already found is its reference in the tests.</summary>
        public static int WidenToWalkLanes(float3 at, IReadOnlyList<WalkLane> releasable, List<WalkLane> into)
        {
            if (releasable == null || releasable.Count == 0)
                return -1;
            var dist = new float[releasable.Count];
            float last = BaseLaneRangesM[BaseLaneRangesM.Length - 1];
            for (int i = 0; i < releasable.Count; i++)
            {
                WalkLane l = releasable[i];
                float lb = LowerBoundXZ(l, at);   // past the last ring: in no ring, no curve walk
                dist[i] = lb > last + BoundSlackM ? lb : math.distance(NearestOnCubic(l.A, l.B, l.C, l.D, at, out _).xz, at.xz);
            }
            for (int r = 0; r < BaseLaneRangesM.Length; r++)
            {
                for (int i = 0; i < releasable.Count; i++)
                    if (dist[i] <= BaseLaneRangesM[r])
                        into.Add(releasable[i]);
                if (into.Count > 0)
                    return r;
            }
            return -1;
        }

        /// <summary>One walk lane: its cubic Bezier control points and whether it belongs to the lift's station.</summary>
        public struct WalkLane
        {
            public float3 A, B, C, D;
            public bool Station;

            public WalkLane(float3 a, float3 b, float3 c, float3 d, bool station)
            {
                A = a; B = b; C = c; D = d; Station = station;
            }
        }

        /// <summary>The release point. Station lanes win at any distance (the rider steps off at its station); other lanes count within
        /// NearLaneRangeM in xz; with neither, the composed pose. Ties keep the earlier lane.</summary>
        public static ReleaseSpot PickReleaseSpot(float3 composed, IReadOnlyList<WalkLane> lanes, out float3 point) =>
            PickReleaseSpot(composed, lanes, null, out point);

        /// <summary>PickReleaseSpot with the no-lane rule: when <paramref name="lanes"/> give neither a station lane nor a lane within
        /// NearLaneRangeM, the nearest of <paramref name="baseLanes"/> (the base station's walk lanes, at any distance) is the spot
        /// (BaseLane). Never a release where no walk lane is within reach while the base has one.</summary>
        public static ReleaseSpot PickReleaseSpot(float3 composed, IReadOnlyList<WalkLane> lanes, IReadOnlyList<WalkLane> baseLanes, out float3 point)
        {
            point = composed;
            float bestStation = float.MaxValue, bestNear = float.MaxValue;
            float3 stationPoint = composed, nearPoint = composed;
            if (lanes != null)
            {
                for (int i = 0; i < lanes.Count; i++)
                {
                    WalkLane l = lanes[i];
                    // a lane whose bound is past the best so far cannot win (strict <, so ties still keep the earlier lane)
                    float lb = LowerBoundXZ(l, composed);
                    if (l.Station ? lb > bestStation + BoundSlackM : lb > math.min(bestNear, NearLaneRangeM) + BoundSlackM)
                        continue;
                    float3 p = NearestOnCubic(l.A, l.B, l.C, l.D, composed, out _);
                    float d = math.distance(p.xz, composed.xz);
                    if (l.Station)
                    {
                        if (d < bestStation) { bestStation = d; stationPoint = p; }
                    }
                    else if (d <= NearLaneRangeM && d < bestNear)
                    {
                        bestNear = d;
                        nearPoint = p;
                    }
                }
            }
            if (bestStation < float.MaxValue)
            {
                point = stationPoint;
                return ReleaseSpot.StationLane;
            }
            if (bestNear < float.MaxValue)
            {
                point = nearPoint;
                return ReleaseSpot.NearLane;
            }
            if (baseLanes != null && baseLanes.Count > 0)
            {
                float best = float.MaxValue;
                for (int i = 0; i < baseLanes.Count; i++)
                {
                    WalkLane l = baseLanes[i];
                    if (LowerBoundXZ(l, composed) > best + BoundSlackM)
                        continue;   // a base ring holds ~1,000 lanes: one curve walk each would be too slow for a release
                    float3 p = NearestOnCubic(l.A, l.B, l.C, l.D, composed, out _);
                    float d = math.distance(p.xz, composed.xz);
                    if (d < best) { best = d; point = p; }
                }
                return ReleaseSpot.BaseLane;
            }
            point = composed;
            return ReleaseSpot.Composed;
        }

        /// <summary>Slack (m) on LowerBoundXZ before a lane is skipped: covers float rounding, so a skipped lane could never have won.</summary>
        public const float BoundSlackM = 0.01f;

        /// <summary>A lower bound of the xz distance from <paramref name="p"/> to the lane: the distance to the xz box of its four control
        /// points (a Bezier lies in their convex hull). Cheap; NearestOnCubic is ~80 curve points. The release pick, the base ring
        /// and the lane search skip a lane whose bound already loses.</summary>
        public static float LowerBoundXZ(in WalkLane l, float3 p)
        {
            float2 lo = math.min(math.min(l.A.xz, l.B.xz), math.min(l.C.xz, l.D.xz));
            float2 hi = math.max(math.max(l.A.xz, l.B.xz), math.max(l.C.xz, l.D.xz));
            return math.length(math.max(math.max(lo - p.xz, p.xz - hi), 0f));
        }

        /// <summary>A point of the cubic Bezier a-b-c-d at t. Power form around a: a coordinate that is constant along the curve
        /// stays exact (the Bernstein sum rounds it by ~1e-5 at 300 m, enough to steer the nearest-point refine).</summary>
        public static float3 Cubic(float3 a, float3 b, float3 c, float3 d, float t)
        {
            float3 e1 = 3f * (b - a), e2 = 3f * (c - 2f * b + a), e3 = d - 3f * c + 3f * b - a;
            return a + t * (e1 + t * (e2 + t * e3));
        }

        /// <summary>The point of the curve nearest to p in xz: 16 samples, then a bracketed refine (well under a centimeter on lanes
        /// up to a few hundred meters).</summary>
        public static float3 NearestOnCubic(float3 a, float3 b, float3 c, float3 d, float3 p, out float t)
        {
            const int Samples = 16;
            float bestT = 0f, best = float.MaxValue;
            for (int i = 0; i <= Samples; i++)
            {
                float s = i / (float)Samples;
                float dd = math.distancesq(Cubic(a, b, c, d, s).xz, p.xz);
                if (dd < best) { best = dd; bestT = s; }
            }
            float lo = math.max(0f, bestT - 1f / Samples), hi = math.min(1f, bestT + 1f / Samples);
            for (int k = 0; k < 30; k++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                // |q1-p|^2 - |q2-p|^2 = (q1-q2)·(q1+q2-2p): no cancellation of two large squares far from the lane
                float2 q1 = Cubic(a, b, c, d, m1).xz, q2 = Cubic(a, b, c, d, m2).xz;
                if (math.dot(q1 - q2, q1 + q2 - 2f * p.xz) <= 0f)
                    hi = m2;
                else
                    lo = m1;
            }
            t = (lo + hi) * 0.5f;
            return Cubic(a, b, c, d, t);
        }
    }

    /// <summary>The power-cut debounce of one loop (a value type a dictionary keeps per station pair). Feed every hold poll.</summary>
    public struct PowerDebounce
    {
        private uint m_HoldSince;
        private byte m_Holding;   // 1 = a Hold episode is running since m_HoldSince
        private byte m_Fired;     // 1 = this episode already unloaded

        /// <summary>True exactly once per Hold episode: when the gate has read Hold for PowerReleaseFrames with the census armed and the
        /// row known. Run, an unarmed census or an unknown row end the episode (a load reads Run first, then Hold: the window starts there).</summary>
        public bool Step(LoopGate gate, bool censusArmed, bool rowKnown, uint frame)
        {
            if (gate != LoopGate.Hold || !censusArmed || !rowKnown)
            {
                m_Holding = 0;
                m_Fired = 0;
                return false;
            }
            if (m_Holding == 0)
            {
                m_Holding = 1;
                m_HoldSince = frame;
                return false;
            }
            if (m_Fired != 0 || SkiCustodyRules.FramesSince(m_HoldSince, frame) < SkiCustodyRules.PowerReleaseFrames)
                return false;
            m_Fired = 1;
            return true;
        }

        /// <summary>A Hold episode is running and has already unloaded (riders boarding now would be unloaded again only next episode).</summary>
        public bool Fired => m_Fired != 0;

        /// <summary>The gate has read Hold (armed, known) for at least one poll.</summary>
        public bool Holding => m_Holding != 0;
    }
}
