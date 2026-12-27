// The ops for Modular Ski Resort, and where they join the general bridge (TestBridgeSystem.Extension.cs). Everything that names the mod
// lives in this folder. It reaches the mod by reflection only, so the bridge builds and starts without it.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Game;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const string SkiNamespace = "SkiResortMod";
        private static readonly Regex s_Transferring = new Regex("\"transferring\":(\\d+)", RegexOptions.Compiled);

        partial void RunExtra(string op, JObject args, ref JObject result) => result = RunSki(op, args);

        private JObject RunSki(string op, JObject args)
        {
            switch (op)
            {
                case "hazard": return HazardCommand(args);   // mountain hazards read, forced storm / slide / destroy (TestBridgeSystem.Hazard.cs)
                case "modsetting": return ModSettingCommand(args);   // the ski mod's live settings (TestBridgeSystem.ModSetting.cs)
                case "chairdump": return ChairDumpCommand(args);   // ChairPinSystem ride-view counters + its dev dump in the mod log (TestBridgeSystem.ChairDump.cs)
                case "trailMap": return TrailMapCommand(args);   // the hub's trailMap payload to a file for the harness (TestBridgeSystem.TrailMap.cs)
                case "hubData": return HubDataCommand(args);   // any raw hub binding as JSON (TestBridgeSystem.HubData.cs)
                case "stars": return StarsCommand(args);   // the resort stars and what the next one needs; set them for a test
                case "goals": return GoalsCommand(args);   // the season goals; end the season for a test
                case "runSnow": return RunSnowCommand(args);
                case "runTexels": return RunTexelsCommand(args);
                case "trains": return TrainsCommand(args);
                case "package": return PackageCommand(args);
                case "loadcheck": return LoadCheckCommand(args);
                case "leftovers": return LeftoversCommand(args);   // saved records without an object: count, plant (TestBridgeSystem.Leftovers.cs)
                case "tourism": return TourismCommand(args);
                case "market": return MarketCommand(args);   // who the guests are and what they can pay (TestBridgeSystem.Market.cs)
                case "skidays": return SkiDaysCommand(args);   // the open ski days, by where they start (TestBridgeSystem.SkiDays.cs)
                case "signs": return SignsCommand(args);   // hand-placed trail signs: state (TestBridgeSystem.Signs.cs)
                case "worldpick": return WorldPickCommand(args);   // world pick: state, aimCim, aimTrail (TestBridgeSystem.WorldPick.cs)
                case "shed": return ShedCommand(args);   // snow sheds: status, edges, hosts under, traffic under (TestBridgeSystem.Shed.cs)
                case "midseam": return MidSeamCommand(args);   // the cabins at a mid station (TestBridgeSystem.MidSeam.cs)
                case "midstation": return MidStationCommand(args);   // two gondolas front to front (TestBridgeSystem.MidStation.cs)
                case "lvstub": return LvStubCommand(args);   // the FG LV service and the old-save stub move (TestBridgeSystem.LvStub.cs)
                case "windows": return WindowsCommand(args);   // _Win lit share (presence read / forced set, texture census; TestBridgeSystem.Windows.cs)
                case "looks": return LooksCommand(args);   // look A/Bs: lodge mesh, tram-station lights (TestBridgeSystem.Looks.cs)
                case "upkeep": return UpkeepCommand();
                case "dayLedger": return DayLedgerCommand();   // SkiResortDaySystem.DevRead (per-area day rows)
                case "dayKill": return DayKillCommand();   // one real exception inside a day ledger hook (kill switch)
                case "lodgeSeats": return LodgeSeatsCommand();   // the Lodge seats fold's numbers and their age
                case "summer": return SummerCommand(args);   // calendar to summer, climate overrides off, snow removed (TestBridgeSystem.Summer.cs)
                case "ledgerAdd": return LedgerAddCommand(args);   // lesson income into the ledger (short money form)
                case "seat": return SeatCommand(args);
                case "fixture": return FixtureCommand(args);
                case "hook": return HookCommand(args);
                case "rider": return RiderCommand(args);
                case "safesave": return SafeSaveCommand(args);   // guests written as getting off: read, switch, fault, census, pick, where (TestBridgeSystem.SafeSave.cs)
                case "chirp": return ChirpCommand(args);   // TestBridgeSystem.Chirp.cs
                case "sound": return SoundCommand(args);   // the lift sounds: what plays, tune, mute (TestBridgeSystem.Sound.cs)
                case "patrol": return PatrolCommand(args);   // TestBridgeSystem.Patrol.cs
                case "skier": return SkierCommand(args);
                case "liftpreview": return LiftPreviewCommand(args);   // a whole lift as one preview, one Apply (TestBridgeSystem.LiftPreview.cs)
                case "tbar": return TBarCommand(args);   // the T-bar look test: start, read, stop (TestBridgeSystem.TBar.cs)
                case "outfits": return OutfitsCommand(args);   // the winter outfits, the warm pools, the drawn pick check (TestBridgeSystem.Outfits.cs)
                case "livemap": return LiveMapCommand(args);   // the live:// trail map texture spike (dev only)
                case "labels": return LabelsCommand();   // trail and plan label counts (drawn, hidden as too narrow) and state (TestBridgeSystem.Labels.cs)
                default: return null;
            }
        }

        partial void TickExtra()
        {
            TickLoadCheck();
            TickTourism();
            TickMarket();
            TickSeat();
            TickDestroyWatch();
        }

        partial void ReleaseExtra() => ReleaseLiveMap();

        partial void TickModificationExtra() => TickDestroyEvents();

        partial void WhyPersonExtra(Entity citizen, Entity household, bool tourist, List<string> words, JObject reply)
            => reply["ski"] = WhySki(citizen, household, tourist, words);

        /// <summary>`skiDays`: how many of them are on a ski day of the mod. Null without the mod.</summary>
        partial void WhyCrowdExtra(List<Entity> citizens, ref string words, JObject reply)
        {
            Dictionary<Entity, byte> sent = WhySkiDays();
            int ski = 0;
            foreach (Entity citizen in citizens)
                ski += sent != null && sent.TryGetValue(citizen, out byte claim) && claim == 0 ? 1 : 0;
            words += sent == null ? "" : $"; {ski} on a ski day of the mod";
            reply["skiDays"] = sent == null ? null : (JToken)ski;
        }

        partial void PlaceKindExtra(Entity building, ref string kind)
        {
            if (NameAndId(building).StartsWith("Ski", StringComparison.Ordinal))
                kind = "a ski building";
        }

        partial void PerfNamespaceExtra(ref string prefix) => prefix = SkiNamespace;

        partial void PerfExtra(string action, JObject args, ref JObject result)
        {
            if (action == "mod")
                result = PerfMod();
        }

        /// <summary>The skiers between two carriers now (SkiCarrierSystem.DevRead). It throws when the mod has no such system.</summary>
        partial void SaveAtCountExtra(ref int? count)
        {
            Match m = s_Transferring.Match((string)CarrierCall("DevRead"));
            count = m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }
    }

    public sealed partial class Mod
    {
        static partial void RegisterExtra(UpdateSystem updateSystem)
        {
            // Hook proof (TestBridgeSystem.Hook.cs): idle until the hook op arms it. The hook sits in vanilla's ride release slot; the
            // test events where a bulldoze's Deleted stands (the SkiDeleteAllSystem slot).
            updateSystem.UpdateBefore<TestBridgeCustodyHookSystem, Game.Simulation.AmusementRideDeletedBuildingCleanupSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateBefore<TestBridgeCustodyEventSystem, Game.Objects.SubElementDeleteSystem>(SystemUpdatePhase.PostTool);
            updateSystem.UpdateAt<LiftPreviewProbeTool>(SystemUpdatePhase.ToolUpdate);   // runs only while op liftpreview made it the active tool
        }
    }
}
