// Code mod entry point. The DLL owns the dynamic behavior only (slope classification, snow gating, size-scaled attractiveness). No Harmony
// and no reflection into other mods. The mod uses its own ECS systems only. It registers them through the game's UpdateSystem extension
// point.
// Engine notes: EngineNotes/Mod.md

using System;
using System.IO;
using System.Text.RegularExpressions;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using SkiResortMod.Settings;
using SkiResortMod.Systems;

namespace SkiResortMod
{
    public sealed class Mod : IMod
    {
        /// <summary>
        /// Mod-wide logger (%CSII_USERDATAPATH%/Logs/SkiResortMod.Mod.log). SetShowsErrorsInUI(false) keeps our errors out of the
        /// player-facing error dialog. Flip it to true while debugging.
        /// </summary>
        public static readonly ILog Log =
            LogManager.GetLogger($"{nameof(SkiResortMod)}.{nameof(Mod)}").SetShowsErrorsInUI(false);

        /// <summary>Live settings instance. It is null until OnLoad has run.</summary>
        public static SkiResortSettings Settings { get; private set; }

        /// <summary>The instance that holds every option's default (LoadSettings compares the file with it). Read only: the diagnostics
        /// report names each option that differs from it, hidden ones too. Null until OnLoad has run.</summary>
        internal static SkiResortSettings DefaultSettings { get; private set; }

        /// <summary>True when Meapy's CS2 Tourism Overhaul is loaded alongside us. We detect it by assembly name and only log it. We use no
        /// reflection into its types and change no behavior.</summary>
        public static bool TourismOverhaulDetected { get; private set; }

        /// <summary>Directory containing the deployed mod DLL (and its Textures payload). It is null when TryGetExecutableAsset failed.
        /// SkiRunDecalSystem and LiftLineIconAsset consume it.</summary>
        public static string ModRootPath { get; private set; }

        // The profile folder up to and including the account name. The name may hold spaces, so the match runs to the next separator.
        private static readonly Regex UserProfileFolder = new Regex(@"(?<![A-Za-z0-9_])(?:[A-Za-z]:)?[\\/](?:Users|home)[\\/][^\\/'""]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The text with the user-profile folder replaced by %USERPROFILE%. Players paste logs into bug reports, and the account
        /// name must not travel with them. Every log line that prints a path or an IO exception message goes through this.</summary>
        internal static string ScrubUserPath(string text) =>
            string.IsNullOrEmpty(text) ? text : UserProfileFolder.Replace(text, "%USERPROFILE%");

        /// <summary>True once OnDispose has started. The quit disposes mods before the world (GameManager.cs:792-793; 1.6.2 :802-803), so a
        /// system's OnDestroy can run after OnDispose. SkiResortStatsSystem reads this to skip its quiet summary.</summary>
        internal static bool Disposed { get; private set; }

        /// <summary>One-shot moves of renamed options. A 1.0.0 cat track max grade in percent that the player
        /// changed becomes the new degrees option, and the hidden legacy value goes back to its default so this runs once.
        /// The season pass price becomes money. SeasonPassPrice takes the pass price the player had, the legacy
        /// SeasonPassMultiplier x the lift ticket price (SkiMoneyRules.PassPriceFromMultiplier; automatic when he never changed it), once
        /// (SeasonPassPriceMigrated).
        /// the cold tourism on / off option becomes the threshold slider (on = -30, off = -10), once (ColdThresholdMigrated).
        /// A lodge spend the player had set gets the default's raise, once (SkiMoneyRules.LodgeSpendFromOldScale, LodgeSpendMigrated).
        /// A default ticket the player had set stays: the automatic ticket starts only at the untouched default, once (LiftTicketMigrated).</summary>
        private static void MigrateSettings()
        {
            try
            {
                if (Settings.CatTrackGradeMaxPct != DisplayUnits.LegacyCatTrackPctDefault)
                {
                    int pct = Settings.CatTrackGradeMaxPct;
                    Settings.CatTrackGradeMaxDeg = DisplayUnits.LegacyPctToDeg(pct);
                    Settings.CatTrackGradeMaxPct = DisplayUnits.LegacyCatTrackPctDefault;
                    Settings.ApplyAndSave();
                    Log.Info($"Options: cat track max grade {pct} % moved to {Settings.CatTrackGradeMaxDeg:0.0} degrees");
                }
                if (!Settings.SeasonPassPriceMigrated)
                {
                    int multiplier = Settings.SeasonPassMultiplier, ticket = Settings.LiftTicketPrice;
                    Settings.SeasonPassPrice = SkiMoneyRules.PassPriceFromMultiplier(multiplier, ticket);
                    Settings.SeasonPassPriceMigrated = true;
                    Settings.ApplyAndSave();
                    Log.Info($"Options: season pass price {multiplier} x the lift ticket {ticket} moved to {Settings.SeasonPassPrice} (0 = automatic)");
                }
                if (!Settings.ColdThresholdMigrated)
                {
                    bool legacy = Settings.ColdWeatherTourism;
                    Settings.ColdTourismThresholdC = ColdTourismRules.FromLegacy(legacy);
                    Settings.ColdThresholdMigrated = true;
                    Settings.ApplyAndSave();
                    Log.Info($"Options: cold tourism option {(legacy ? "on" : "off")} moved to a threshold of {Settings.ColdTourismThresholdC} C");
                }
                if (!Settings.LodgeSpendMigrated)
                {
                    int was = Settings.LodgeSpendPerGuest;
                    Settings.LodgeSpendPerGuest = SkiMoneyRules.LodgeSpendFromOldScale(was);
                    Settings.LodgeSpendMigrated = true;
                    Settings.ApplyAndSave();
                    Log.Info($"Options: lodge spend per guest {was} moved to {Settings.LodgeSpendPerGuest} (default {SkiMoneyRules.LodgeSpendDefault}, 0 = off)");
                }
                if (!Settings.LiftTicketMigrated)
                {
                    Settings.LiftTicketAutomatic = SkiMoneyRules.AutoTicketFromOld(Settings.LiftTicketPrice);
                    Settings.LiftTicketMigrated = true;
                    Settings.ApplyAndSave();
                    Log.Info($"Options: default lift ticket {(Settings.LiftTicketAutomatic ? "is automatic now" : $"stays at {Settings.LiftTicketPrice}, set by the player")}");
                }
            }
            catch (Exception e)
            {
                Log.Warn($"Options: settings migration failed, defaults kept for the moved options: {e.Message}");
            }
        }

        public void OnLoad(UpdateSystem updateSystem)
        {
            Disposed = false;
            Log.Info(nameof(OnLoad));

            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
            {
                Log.Info($"Current mod asset at {ScrubUserPath(asset.path)}");
                ModRootPath = Path.GetDirectoryName(asset.path);
            }

            // The game registers every *.mjs in the mod folder as a UI module with no validity check (DefaultAssetFactory.cs:257;
            // ModManager.cs:461-483, 1.6.2 :464-486). The only C#-side evidence of the hub's UI is therefore the file beside this DLL.
            // ModRootPath is null when TryGetExecutableAsset failed. The code guards it and never passes it to Path.Combine.
            LogUiModulePresence();

            Settings = new SkiResortSettings(this);
            // RegisterKeyBindings builds our input map (named Settings.id) and calls InputManager.AddActions (ModSetting.cs:141-231, :210).
            // Until it runs, GetAction returns null (:289-292) and SkiGladeHotkeySystem stays inert. It uses the live instance only: the
            // defaults instance passed to LoadSettings below must not register. It runs before LoadSettings on purpose: the [AfterDecode]
            // ApplyKeyBindings hook (:269-277) then pushes the player's saved rebinds into the registered actions (the reverse order also
            // works). A guard makes a keybinding failure cost only the hotkeys, never the rest of OnLoad.
            try
            {
                Settings.RegisterKeyBindings();
            }
            catch (Exception e)
            {
                Log.Error($"!!! RegisterKeyBindings failed — glade hotkeys inert this session " +
                          $"(the 'Ski Glades' developer tab still works):\n{e}");
            }
            Settings.RegisterInOptionsUI();
            // Two en-US sources. The first holds the options-UI strings (Settings/LocaleEN.cs). The code qualifies its name because the
            // asset-name LocaleEN below shadows it inside this namespace. The second holds the asset display names/descriptions
            // (LocaleEN.cs). The manager merges same-locale sources.
            GameManager.instance.localizationManager.AddSource(
                "en-US", new SkiResortMod.Settings.LocaleEN(Settings));
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN());
            // The chirp text and the two Chirper account names (LocaleEN.Chirps.cs). It also writes indexCounts (the variant count
            // each chirp prefab reads when it initializes), so it is added here, before SkiChirpCatalog adds the prefabs (OnGamePreload).
            GameManager.instance.localizationManager.AddSource("en-US", new ChirpLocaleEN());
            // Loads persisted values over the defaults (the third argument supplies first-run defaults). The file is under
            // ModsSettings/SkiResortMod (see [FileLocation]). The defaults instance's constructor overwrites ModSetting.instances[id]
            // (ModSetting.cs:42). Only the input-conflict notification reads that map, for the mod's display name/thumbnail
            // (InputManager.cs:1523-1530), so it is benign.
            DefaultSettings = new SkiResortSettings(this);
            AssetDatabase.global.LoadSettings(nameof(SkiResortMod), Settings, DefaultSettings);
            MigrateSettings();

            TourismOverhaulDetected = DetectTourismOverhaul();
            // "False" here is only the early check. Mods that load after ours are not visible yet.
            Log.Info($"Tourism Overhaul detected: {TourismOverhaulDetected} (early check at mod load: mods that load after " +
                     "ours are not visible yet; checked again at each city load)");

            // Layout guard first: its OnCreate compares the Burst-baked sizes of the vanilla structs our jobs hold with the running game's
            // (the Burst library is loaded before OnLoad, ModManager AfterLoadAssembly). On a mismatch it switches the owning systems off
            // at each load. No per-frame work; the phase only hosts the load hook.
            updateSystem.UpdateAt<GameLayoutGuardSystem>(SystemUpdatePhase.GameSimulation);
            // Lodge leisure points at each game load (game 1.7 leave roll). No per-frame work; the phase only hosts the load hook.
            updateSystem.UpdateAt<SkiDayVenuePointsSystem>(SystemUpdatePhase.GameSimulation);

            // After vanilla AttractionSystem (same 16-frame cycle, inherited offset). It rewrites m_Attractiveness on that cycle, so our
            // write must land after it within the tick to win.
            updateSystem.UpdateAfter<SkiResortAttractivenessSystem, Game.Simulation.AttractionSystem>(
                SystemUpdatePhase.GameSimulation);

            // Resort tourism bonus: right after CityModifierUpdateSystem (interval 256), which clears and rebuilds the city modifier
            // buffer. Runs every simulation frame and re-applies only after a rebuild or a change of the bonus, so TourismSystem never reads
            // the buffer without it. Reads the attractiveness system's last recompute by a Generation compare (no order needed).
            // ResortTourismBonusSystem.Cold.cs: the same system lowers AttractivenessParameterData.m_ExtremeTemperature.x while a
            // ski area is open. No order needed: TourismSystem reads the singleton when it schedules (every 32,768 frames), and a write a
            // frame late changes nothing. Restored from the prefab in OnGamePreload, before GameModeSystem (Deserialize) applies a mode.
            updateSystem.UpdateAfter<ResortTourismBonusSystem, Game.Simulation.CityModifierUpdateSystem>(
                SystemUpdatePhase.GameSimulation);

            // Snow-line / climate oracle: pull-based (Enabled = false, no per-tick work). Consumers pull snow and season gating, the
            // snowmaking margin, the ambient and the cached 24-hour day mean. It logs the climate constants once per load.
            updateSystem.UpdateAt<SnowLineSystem>(SystemUpdatePhase.GameSimulation);

            // The ski areas' season dates: the readers pull them. Its own update puts the player's new months in force.
            updateSystem.UpdateAt<SkiSeasonSystem>(SystemUpdatePhase.GameSimulation);

            // Snow report: pull-based like SnowLineSystem (Enabled = false, no per-tick work). The stats rebuild and the Welcome
            // Sign card pull a sign's report. Phase not load-bearing: it only needs the load hook to drop its caches.
            updateSystem.UpdateAt<SkiSnowReportSystem>(SystemUpdatePhase.GameSimulation);

            // Prefab catalog: resolves the SkiCatalog.cs prefab names lazily on the first query after each Game / Editor load. It is
            // disabled and does no per-frame work. Phase and registration order are not load-bearing (load hooks fire for a disabled
            // system, GameSystemBase.cs:27-29).
            updateSystem.UpdateAt<SkiPrefabCatalogSystem>(SystemUpdatePhase.GameSimulation);

            // Chair pinning. Phase is load-bearing. At Modification4B chairs (SubObjectSystem, 2B) and cable lanes (LaneSystem, 4) are
            // final. Our Transform write lands before Game.Objects.SearchSystem (Modification5) and PreCulling.
            updateSystem.UpdateAt<ChairPinSystem>(SystemUpdatePhase.Modification4B);

            // Snow groomers (a prop per bound cat track). Phase is load-bearing: a Deleted tag at 4B still reaches vanilla's Modification5
            // systems before CleanUpSystem. The Transform and CullingInfo write lands before PreCulling, which culls and interpolates from
            // them.
            updateSystem.UpdateAt<SkiGroomerSystem>(SystemUpdatePhase.Modification4B);

            // The shared dark signal. Before the groomers in the same phase, so their work window and lights read this frame's
            // value. Modification4B runs every frame, paused too. Its prefab write (EffectData) lands before PreCulling, where
            // EffectControlSystem reads it. Not load-bearing beyond that order.
            updateSystem.UpdateBefore<SkiDarkSignalSystem, SkiGroomerSystem>(SystemUpdatePhase.Modification4B);

            // Today's sunrise and sunset (the resort's hours). Modification4B runs every frame, paused too; the order is not load-bearing,
            // because every reader solves the day on demand (SkiDaylightSystem.Today). The update only writes the log line.
            updateSystem.UpdateAt<SkiDaylightSystem>(SystemUpdatePhase.Modification4B);

            // Trail signs: never-saved props (LivePath) derived from the trails. Phase is load-bearing like the groomers': a Deleted
            // tag at 4B still reaches vanilla's Modification5 systems before CleanUpSystem, and a new sign's Created / Updated reach
            // PreCulling's first culling pass this frame. Modification4B is MainLoop, so a trail edited while paused re-signs while paused.
            // It reads TrailSystem (PostTool, earlier in the frame): a trail made this frame is planned at the next check.
            updateSystem.UpdateAt<TrailSignSystem>(SystemUpdatePhase.Modification4B);

            // Hand-placed trail signs (P14): our sign prefabs made placeable by the vanilla object tool at each load, and the count of
            // their changes that TrailSignSystem hashes (re-plan around them). Before TrailSignSystem so a change counts this frame;
            // not load-bearing beyond that (the re-plan waits for its settle checks anyway).
            updateSystem.UpdateBefore<PlacedSignSystem, TrailSignSystem>(SystemUpdatePhase.Modification4B);

            // Terrain park features: never-saved props (LivePath) derived from the parks' saved SkiTrailFeature lists. Same phase
            // and reasons as the trail signs above (a Deleted tag at 4B reaches Modification5 before CleanUpSystem; paused edits re-stand).
            updateSystem.UpdateAt<ParkFeatureSystem>(SystemUpdatePhase.Modification4B);
            // The way past the things on the runs for the skiers. Modification4B like the systems it reads (trail signs, park features);
            // the order between them is not load-bearing: it waits for a quiet moment after a change.
            updateSystem.UpdateAt<SkierClearSystem>(SystemUpdatePhase.Modification4B);
            // Load-time tree corridor: once per load the lift corridor rule fells the trees standing in lines built before it (Deleted,
            // vanilla's apply of a bulldoze). Same phase and reasons as the park features above.
            updateSystem.UpdateAt<LiftCorridorRefellSystem>(SystemUpdatePhase.Modification4B);

            // Snow sheds: the forge of our shed nets' layers runs in its OnGameLoadingComplete (every load, every mode; not
            // phase-bound). Its portals are never-saved props (LivePath) and its roof snow strips GameObjects: same phase and reasons as the
            // trail signs above (a Deleted tag at 4B reaches Modification5 before CleanUpSystem; a paused edit re-stands).
            updateSystem.UpdateAt<SnowShedSystem>(SystemUpdatePhase.Modification4B);
            // A shed being drawn takes the height of the road, track or path under it. Load-bearing slot: after ToolReadyBarrier (UpdateAfter
            // at PostTool, SystemOrder.cs:739) the definitions of CourseSplitSystem stand, GenerateNodesSystem reads them at Modification1.
            updateSystem.UpdateAfter<SnowShedCourseSystem, Game.Tools.ToolReadyBarrier>(SystemUpdatePhase.PostTool);
            // Bends of a shed: the end corners meet. Load-bearing slot: GeometrySystem writes EdgeGeometry, everything after it reads it.
            updateSystem.UpdateAfter<SnowShedMiterSystem, Game.Net.GeometrySystem>(SystemUpdatePhase.Modification4);
            // Its height line while a shed is drawn: a road, track or path out of the shed's height band. Anchor is load-bearing like
            // the other placement lines: after TempCostTooltipSystem (TooltipUISystem clears the mouse group each frame, TooltipUISystem.cs:48-55).
            updateSystem.UpdateAfter<SnowShedTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);

            // Power bridging must run BEFORE ElectricityBuildingGraphSystem in the same phase (and so after RoadConnectionSystem). The valves it
            // adds to a wired station stub or takes from one without a wire then count on the same frame.
            updateSystem.UpdateBefore<PowerBridgeSystem, Game.Simulation.ElectricityBuildingGraphSystem>(
                SystemUpdatePhase.Modification4B);
            // Mid stations: which gondola stations stand front to front, and the power of an upper base from the lower lift. BEFORE
            // PowerBridgeSystem, which reads the supply of a station that gained or lost that power this frame.
            updateSystem.UpdateBefore<MidStationSystem, PowerBridgeSystem>(SystemUpdatePhase.Modification4B);

            // Line-first reconnection: marks the stub's net entities Updated on station events. It runs directly before LaneSystem inside
            // Modification4 (the SubNet buffer is filled there). LaneSystem consumes the tags later in that phase.
            updateSystem.UpdateBefore<LiftReconnectSystem, Game.Net.LaneSystem>(
                SystemUpdatePhase.Modification4);

            // LV service backfill: once per load, tags old LV wires and riser-less base stations Updated. Load-bearing slot: directly
            // AFTER LiftReconnectSystem (so still before LaneSystem, UpdateSystem.AddSystemUpdate nests it there). LaneSystem rebuilds the
            // tagged lanes the same frame, and LiftReconnectSystem never sees the station tag as a station event.
            updateSystem.UpdateAfter<LvServiceBackfillSystem, LiftReconnectSystem>(
                SystemUpdatePhase.Modification4);

            // Tram lamp backfill: once per load, tags the old tram stations Updated so SubObjectSystem (Modification2B) rebuilds their
            // lamps as the floodlights. Load-bearing slot: Modification1, BEFORE SubObjectSystem in the same frame (Updated is cleared at the
            // frame end). No anchor to a vanilla system.
            updateSystem.UpdateAt<TramLampBackfillSystem>(SystemUpdatePhase.Modification1);

            // Grand Lodge walk: once per load, joins the front guest area of 1.1.0 lodges (and of the prefab) to the street. Load-bearing
            // slot: Modification1, BEFORE Areas.GeometrySystem (2B) and the lane and link systems in the same frame (Updated is cleared at the
            // frame end). No anchor to a vanilla system.
            updateSystem.UpdateAt<LodgeWalkSystem>(SystemUpdatePhase.Modification1);

            // FG LV stub move: once per load, moves an old FG base's LV stub, riser and wire ends to the prefab's new corner and
            // tags them Updated. Load-bearing slot: Modification1, BEFORE SubObjectSystem (2B), GeometrySystem and LaneSystem (4) in the
            // same frame (Updated is cleared at the frame end). No anchor to a vanilla system.
            updateSystem.UpdateAt<LvStubMoveSystem>(SystemUpdatePhase.Modification1);
            // The prefab rows an old building lacks (the gondola base's back roof light) and the season dress (the held roof snow, the
            // racks' snow rows). Both load-bearing at Modification1: their SubObjectsUpdated events and the held snow must stand before
            // SubObjectSystem (2B) of the same frame. No anchor to a vanilla system.
            updateSystem.UpdateAt<SubObjectRetrofitSystem>(SystemUpdatePhase.Modification1);
            updateSystem.UpdateAt<SkiSeasonDressSystem>(SystemUpdatePhase.Modification1);

            // Mast lean. It runs AFTER Game.Objects.AlignSystem in Modification4. AlignSystem re-derives a node tower's
            // Transform yaw-only on every Updated (AlignSystem.cs:153-160). This also puts it before LaneSystem (SystemOrder.cs:153, :155),
            // which hangs the ropes from the leaned anchors in the same frame. Any other slot shows a plumb frame or ropes on the old
            // anchors.
            updateSystem.UpdateAfter<TowerLeanSystem, Game.Objects.AlignSystem>(SystemUpdatePhase.Modification4);

            // Cursor aim plane: rewrites the prefab's NetGeometryData.m_DefaultSurfaceHeight.max (the NetToolSystem ray offset) once per
            // load. It writes data only, is disabled, and runs in OnGameLoadingComplete only (like SnowLineSystem).
            updateSystem.UpdateAt<CursorAimSystem>(SystemUpdatePhase.GameSimulation);

            // Trail light pools: writes the soft look onto our SkiPisteFloodSource effect prefab once per load (TrailLightRules). Disabled,
            // load hook only; the phase only hosts it.
            updateSystem.UpdateAt<TrailLightLookSystem>(SystemUpdatePhase.GameSimulation);

            // Snow injection: GameSimulation is SnowSystem's phase (pause-gated, Game mode only). Anchor is load-bearing: the write must
            // land after the ping-pong flip so injected texels are _Previous for the NEXT AddSnow. It inherits SnowSystem's 4-frame offset.
            updateSystem.UpdateAfter<SkiSnowInjectionSystem, Game.Simulation.SnowSystem>(
                SystemUpdatePhase.GameSimulation);

            // Vertex-prop bridge: adds the SubObject buffer vanilla's lot-class-gated area-prop spawner needs on OUR run surfaces. Phase is
            // load-bearing twice. It runs directly before SecondaryObjectSystem (it consumes the Updated tag at Modification4B, and Cleanup
            // wipes it). It also writes the prop density and tags ChangedDistrict after a settled slider change. Both must land before SecondaryObjectSystem.
            // Game mode only.
            updateSystem.UpdateBefore<SkiRunPropSystem, Game.Objects.SecondaryObjectSystem>(
                SystemUpdatePhase.Modification4B);

            // Night-light refresh: stamps EffectsUpdated on run-owned props at every flip of SkiDarkSignalSystem.LightsOn (the dark signal,
            // or the game's Night flag where it falls back). Anchor AND interval (2048) are load-bearing for the fallback: we read the flag
            // EffectFlagSystem just wrote. Offset inheritance requires equal intervals.
            updateSystem.UpdateAfter<SkiNightLightSystem, Game.Effects.EffectFlagSystem>(
                SystemUpdatePhase.GameSimulation);

            // Trail snow: the per-segment model of the spine trails, its open state, bill and saved row 19. GameSimulation (pause
            // stops it, the Editor never runs it). The anchor after the injection is load-bearing for freshness only: it reads the snapshot
            // the injection just chose (TrySampleDepthM) and bumps its RunSnowGeneration; the plumes and the upkeep read the pass after.
            updateSystem.UpdateAfter<TrailSnowSystem, SkiSnowInjectionSystem>(SystemUpdatePhase.GameSimulation);

            // Grooming sheds and pump houses: finds them and plans the nights. GameSimulation (pause stops it, the Editor never runs it).
            // The anchor is not load-bearing: TrailSnowSystem calls Feed itself before each pass, which brings the plans up to date.
            updateSystem.UpdateAfter<SkiOperationsSystem, SkiSnowInjectionSystem>(SystemUpdatePhase.GameSimulation);

            // Snow-gun plumes. Phase is load-bearing: GameSimulation lets the tag live into the next frame's PreCulling, where
            // EffectControlSystem consumes it. The anchor after the injection is NOT load-bearing. Game mode only.
            updateSystem.UpdateAfter<SkiSnowGunPlumeSystem, SkiSnowInjectionSystem>(
                SystemUpdatePhase.GameSimulation);

            // Prop snow sync: gives run areas the Game.Objects.Surface weather struct. Anchor AND interval (256) are load-bearing:
            // BatchDataSystem re-reads wetness only when WetnessSystem's LastSystemVersion moves, so we write in its tick.
            updateSystem.UpdateAfter<SkiRunSurfaceSystem, Game.Simulation.WetnessSystem>(
                SystemUpdatePhase.GameSimulation);
            // The snow on our buildings' roofs. The same anchor and interval, for the same reason.
            updateSystem.UpdateAfter<SkiRoofSnowSystem, Game.Simulation.WetnessSystem>(SystemUpdatePhase.GameSimulation);

            // Run operating costs (snowmaking > groomed > natural = free). In GameSimulation, pause stops the meter and the Editor never
            // bills. It runs after the injection, so a same-frame top-up publishes its thermal mask before the charge pass reads it.
            updateSystem.UpdateAfter<SkiRunUpkeepSystem, SkiSnowInjectionSystem>(
                SystemUpdatePhase.GameSimulation);

            // Guest counter. Anchor is load-bearing for freshness: the interval is the same as MeetingSystem's (16), so the counter
            // inherits its offset (UpdateSystem.cs:400-431) and reads the state MeetingSystem's update just wrote.
            updateSystem.UpdateAfter<SkiGuestCounterSystem, Game.Simulation.MeetingSystem>(SystemUpdatePhase.GameSimulation);
            // Lift tickets: drains the counter's arrivals. The anchor is a mod-to-mod anchor in the same phase (the SkiRunUpkeepSystem →
            // SkiSnowInjectionSystem precedent). Not load-bearing (drain semantics).
            updateSystem.UpdateAfter<SkiLiftTicketSystem, SkiGuestCounterSystem>(SystemUpdatePhase.GameSimulation);
            // Hub history. Anchor AND interval (16) are load-bearing: it runs in the counter's frame right after AdvanceMonth. The first
            // tick after a load therefore seeds the ledger before anything mirrors over the save. Pause stops it. The Editor never arms it.
            updateSystem.UpdateAfter<SkiResortHistorySystem, SkiGuestCounterSystem>(SystemUpdatePhase.GameSimulation);
            // Lift running charge: the run-upkeep pattern, next to it in the frame and the log. In GameSimulation, pause stops the meter
            // and the Editor never bills.
            updateSystem.UpdateAfter<SkiLiftChargeSystem, SkiRunUpkeepSystem>(SystemUpdatePhase.GameSimulation);
            // The Ski Bus Stops' coach bill: the lift charge's pattern, next to it in the frame. Pause stops it. The Editor never bills.
            updateSystem.UpdateAfter<SkiBusChargeSystem, SkiLiftChargeSystem>(SystemUpdatePhase.GameSimulation);
            // Merged buildings (SkiMergedLodge): the monthly fee, the duplicate guard, tier lowering. The actions come from the hub. Pause
            // stops the meter. The Editor never arms it. Not anchored.
            updateSystem.UpdateAt<SkiMergeSystem>(SystemUpdatePhase.GameSimulation);
            // The Ski Bus. Anchor AND interval (16) are load-bearing: it inherits the AI's offset and runs right before it, after
            // navigation. A coach that stands therefore has its EndOfPath cleared before the AI's delete check of the same frame
            // (EngineNotes/SkiCoachSystem.md). The Editor never arms it.
            updateSystem.UpdateBefore<SkiCoachSystem, Game.Simulation.TransportCarAISystem>(SystemUpdatePhase.GameSimulation);
            // The Ski Bus's guests in the lodge. Anchor AND interval (16) are load-bearing: it sees every trip home between the game's pass that
            // asks for the route and the one that acts on it.
            updateSystem.UpdateBefore<SkiBusHomeTripSystem, Game.Simulation.TripNeededSystem>(SystemUpdatePhase.GameSimulation);
            // Ski days. Anchor AND interval (64) are load-bearing: it follows LeisureSystem and inherits its offset
            // (UpdateSystem.cs:431-436). Every pass therefore runs on its frames, before TripNeededSystem. NEVER override GetUpdateOffset.
            // ONE registration only. It is registered before SkiResortStatsSystem, so this line creates it (UpdateSystem.cs:178-181). Pause
            // stops it. The Editor never arms it.
            updateSystem.UpdateAfter<SkiDaySystem, Game.Simulation.LeisureSystem>(SystemUpdatePhase.GameSimulation);
            // Lunch share: right after SkiDaySystem with the same interval (64), so it inherits that offset and schedules its job in the
            // frame SkiDaySystem handed over the claimed citizens. Its own job handle: vanilla LocationVisitor readers never wait on the claim chain.
            updateSystem.UpdateAfter<SkiDayLunchShareSystem, SkiDaySystem>(SystemUpdatePhase.GameSimulation);
            // Homes and hotels near each ski area (hub row 27): a read of the household list. Not anchored.
            updateSystem.UpdateAt<SkiReachCensusSystem>(SystemUpdatePhase.GameSimulation);
            // The resort day ledger (memory only, nothing saved). Not anchored: its counters tick from hooks in the rider / carrier
            // (Modification4B) and ticket (GameSimulation) systems at the event; its own pass (interval 512) only rolls the day at 05:00, re-reads
            // the attraction model's lift views and runs the event detectors. Pause stops it. The Editor never arms it.
            updateSystem.UpdateAt<SkiResortDaySystem>(SystemUpdatePhase.GameSimulation);
            // The season report's own counters (SkiSeasonMonth, saved). Not anchored: it counts the frames since its last pass.
            updateSystem.UpdateAt<SkiSeasonReportSystem>(SystemUpdatePhase.GameSimulation);
            // The resort stars (SkiSetting.Stars, saved). Not anchored: it reads closed months, the ledger's month and the last score.
            updateSystem.UpdateAt<ResortStarSystem>(SystemUpdatePhase.GameSimulation);
            // The season goals (SkiSetting.GoalSeason and the six rows after it, saved). Not anchored: it reads what the stars read.
            updateSystem.UpdateAt<SeasonGoalSystem>(SystemUpdatePhase.GameSimulation);
            // The hub's news (SkiNews, saved on the city). Not anchored: the events come by calls, its pass looks at closed months and at the trails
            // closed for avalanche danger.
            updateSystem.UpdateAt<SkiNewsSystem>(SystemUpdatePhase.GameSimulation);
            // The records of each ski area (SkiRecord, saved). Not anchored: it reads the day ledger's counters and the closed months.
            updateSystem.UpdateAt<SkiRecordSystem>(SystemUpdatePhase.GameSimulation);
            // The opening guide of a city without a skier so far. Its pass only saves the end of the guide; the first ride comes from the rider system.
            updateSystem.UpdateAt<OpeningGuideSystem>(SystemUpdatePhase.GameSimulation);
            // Mountain hazards (avalanche danger, patrol coverage, morning control, risk closures). After SkiDaySystem: it reads that
            // system's year climate table (TryHazardClimate) of the same frame. Main thread, interval 256, one full pass per game hour; its
            // closures reach skiers through TrailRunSource / the catalog (UIUpdate) and the carrier graph (Modification4B) on later frames.
            updateSystem.UpdateAfter<SkiHazardSystem, SkiDaySystem>(SystemUpdatePhase.GameSimulation);
            // What the avalanches of deep snow would reach, for the hub, in small slices between the updates of SkiHazardSystem. Interval 16. Its job
            // reads the city's buildings and road edges on this system's Dependency.
            updateSystem.UpdateAfter<SkiLoadCountSystem, SkiHazardSystem>(SystemUpdatePhase.GameSimulation);
            // The avalanche powder cloud. After SkiHazardSystem: a slide queues its cloud set (Request) and this system creates the
            // never-saved effect owners from the next frame on; EffectControlSystem (PreCulling) turns them on in the same MainLoop.
            // Interval 4 (UpdateFrames). It registers its prefabs in OnGamePreload, before VFXSystem indexes the effects.
            updateSystem.UpdateAfter<SkiAvalancheCloudSystem, SkiHazardSystem>(SystemUpdatePhase.GameSimulation);
            // Avalanches outside the ski areas. After SkiHazardSystem, whose road debris and slide look they use (IMapSlideHost). GameSimulation
            // is load-bearing: their Damage, Destroy and Endanger events must exist before vanilla's Modification phases of the same frame.
            // Interval 16.
            updateSystem.UpdateAfter<SkiMapSlideSystem, SkiHazardSystem>(SystemUpdatePhase.GameSimulation);
            // The trees in the snow of a large slide. After SkiHazardSystem, which asks for them. No interval: the front moves every frame.
            updateSystem.UpdateAfter<SlideTreeSystem, SkiHazardSystem>(SystemUpdatePhase.GameSimulation);
            // The cloud's own wind. After VFXSystem in Rendering is load-bearing: VFXSystem hands every graph the city's wind texture
            // in each update (VFXSystem.cs:274); this system then swaps in the cloud's field on our graph alone, before the frame renders.
            updateSystem.UpdateAfter<SkiAvalancheCloudWindSystem, Game.Effects.VFXSystem>(SystemUpdatePhase.Rendering);
            // Avalanche injuries. GameSimulation is load-bearing: its AddHealthProblem Event entity must exist before
            // vanilla's AddHealthProblemSystem (Modification4) of the same frame; an Event made at Modification4B is collected by
            // PrepareCleanUpSystem after the MainLoop before any Modification4 sees it. The release comes from SkiRiderSystem.ReleaseHurt
            // (Modification4B) on an earlier frame. Interval 16.
            updateSystem.UpdateAfter<SkiHurtSystem, SkiHazardSystem>(SystemUpdatePhase.GameSimulation);
            // The ski areas' vanilla chirps. The ledger offers its events (SkiResortDaySystem.AddEvent). This system applies the rate
            // rules and enqueues into CreateChirpSystem's queue on the main thread (GetQueue, then Complete; CreateChirpSystem.cs:456-466).
            // Not anchored: a chirp one pass late is fine. It adds the chirp prefabs and accounts in OnGamePreload, so saved chirps find them.
            updateSystem.UpdateAt<SkiChirpSystem>(SystemUpdatePhase.GameSimulation);
            // Lodge parking census. It reads the attraction snapshot's lodge list and the lane search tree (reader handle). Not anchored.
            updateSystem.UpdateAt<SkiLodgeParkingSystem>(SystemUpdatePhase.GameSimulation);

            // Run-to-sign binding: runs carry no vanilla Owner (it lets the bulldozer walk from a run to the sign and delete the resort).
            // The link is our SkiRunBinding. It runs before the injection system, so a bind and the first snow can land in one 64-frame
            // window.
            updateSystem.UpdateBefore<SkiRunOwnershipSystem, SkiSnowInjectionSystem>(
                SystemUpdatePhase.GameSimulation);

            // Ski-run decal upgrade. It runs after AreaBatchSystem in PreCulling (every frame in Game AND Editor, paused included). A batch
            // clone created this frame is therefore already visible to our find-retry.
            updateSystem.UpdateAfter<SkiRunDecalSystem, Game.Rendering.AreaBatchSystem>(
                SystemUpdatePhase.PreCulling);

            // Trail snow ribbons: one runtime mesh per trail from TrailSnowSystem's segments, never saved. PreCulling runs every
            // frame, paused too, so a hidden toggle or an edit shows at once; no anchor (it reads main-thread state and completes its own
            // height job). Game mode only (OnGameLoadingComplete).
            updateSystem.UpdateAt<TrailRibbonSystem>(SystemUpdatePhase.PreCulling);

            // The white tracks of the T-bars, with the ribbons' materials and shown shares, never saved. After the ribbons, so a share
            // that moved this frame is read this frame. PreCulling for the same reason as the ribbons.
            updateSystem.UpdateAfter<TBarTrackSystem, TrailRibbonSystem>(SystemUpdatePhase.PreCulling);

            // The numbers on chairs and cabins: runtime plates near the camera, never saved. PreCulling, where the camera of this frame is
            // known (vanilla's CameraUpdateSystem runs before every system of the phase) and the mover has written the poses. The second half
            // runs at CompleteRendering: the engine has waited there for its own readers of those poses, so ours costs no wait.
            updateSystem.UpdateAt<ChairNumberSystem>(SystemUpdatePhase.PreCulling);
            updateSystem.UpdateAt<ChairNumberPlaceSystem>(SystemUpdatePhase.CompleteRendering);

            // Glade tool: registration order between these four is not load-bearing (UpdateAt creates each system immediately,
            // UpdateSystem.cs:158-161). The tool goes first only so its "created" log line precedes its dependents'.

            // ToolUpdate: ToolSystem enables ONLY the active tool (ToolSystem.cs:312-327), so the tool cannot poll its own toggle key.
            updateSystem.UpdateAt<SkiGladeToolSystem>(SystemUpdatePhase.ToolUpdate);

            // Hotkey poller (Ctrl+Shift+G toggle, Shift+G tree density, Alt+G run interior / tree line, Ctrl+Alt+G dump). UIUpdate is
            // load-bearing: every frame, paused or not (SystemOrder.cs:67, UIUpdateSystem.cs:19). The tool's own phase ticks only while
            // active.
            updateSystem.UpdateAt<SkiGladeHotkeySystem>(SystemUpdatePhase.UIUpdate);

            // The always-on perf self-report (SkiPerfReport.cs): closes every rendered frame and writes one line per 5 real minutes. UIUpdate
            // is load-bearing for the same reason: every frame, paused or not, so the frame count and the worst frame cover every frame.
            updateSystem.UpdateAt<SkiPerfReportSystem>(SystemUpdatePhase.UIUpdate);

            // Member tagging of planted trees. Anchor is load-bearing: the tag must land on the Temp trees BEFORE ApplyObjectsSystem makes
            // them permanent in ApplyTool (it keeps the entity, ApplyObjectsSystem.cs:670-689).
            updateSystem.UpdateBefore<SkiGladeTagSystem, Game.Tools.ApplyObjectsSystem>(
                SystemUpdatePhase.ApplyTool);

            // Member cleanup when a run is deleted (directly or via SkiRunGateCascadeSystem). Modification2 is load-bearing: it runs paused or
            // not and sees the same frame's Deleted tags, after PostTool (ToolSystem.cs:257). No vanilla SubArea cascade reaches a run.
            updateSystem.UpdateAt<SkiGladeCleanupSystem>(SystemUpdatePhase.Modification2);

            // The Groomed toggle's re-emit. Modification1 is load-bearing. The new run and the old one's Deleted tag must
            // stand before these systems of the same frame: SkiGladeCleanupSystem (Modification2, it would delete the retargeted trees
            // otherwise), the placer's cascade, the area geometry and the bind trigger (ModificationEnd). It runs paused too.
            updateSystem.UpdateAt<SkiRunReemitSystem>(SystemUpdatePhase.Modification1);

            // Sign-to-runs cascade: a Deleted Welcome Sign deletes every run bound to it (SkiRunBinding.m_Gate) in the same frame. Phase
            // and anchor are load-bearing: Modification2, UpdateBefore SkiGladeCleanupSystem, so the cascade from sign to runs to member
            // trees completes in one frame. If the anchor moves, the cascade silently never runs.
            updateSystem.UpdateBefore<SkiRunGateCascadeSystem, SkiGladeCleanupSystem>(
                SystemUpdatePhase.Modification2);

            // Options button "Delete all ski resort content". Anchor is load-bearing: PostTool BEFORE SubElementDeleteSystem. There a
            // bulldoze's Deleted stands after ApplyTool (SystemOrder.cs:712-724). Station sub-nets, the electricity graph (Modification1)
            // and the sub-objects therefore cascade the same frame. PostTool runs paused or not (ToolSystem.cs:251-257).
            updateSystem.UpdateBefore<SkiDeleteAllSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);

            // The stations of a lift act that did not get its line. Same anchor, same reason.
            updateSystem.UpdateBefore<LiftActUndoSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);

            // The hub's Delete lift: one lift with its stations. Same anchor, same reason.
            updateSystem.UpdateBefore<SkiLiftDeleteSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);

            // The hub row's cat track delete. Same anchor, same reason. A Deleted tag added later in the frame never reaches
            // Game.Areas.SearchSystem (Modification5). A stale search tree entry crashes a Burst job (the system's header).
            updateSystem.UpdateBefore<SkiCatTrackDeleteSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);

            // Spine trails: create, delete (the Deleted tag, never DestroyEntity), undo, money, the sign link. Same anchor, same
            // reason: a trail's Deleted must stand before ModificationSystem (gate LATEDELETE), so SkiGladeCleanupSystem (Modification2)
            // sees it the same frame. PostTool runs paused or not, so a paused city still builds and deletes trails.
            updateSystem.UpdateBefore<TrailSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);
            // The old-run conversion: hides converted areas, deletes husks, stale trails and (at Keep trails) the old areas. Same
            // anchor, same reason: its Deleted tags and the trails it makes reach SkiGladeCleanupSystem and the prop placer this frame.
            updateSystem.UpdateBefore<TrailConvertSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);
            // The trails' load clear: the vanilla ClearSystem misses prefab-less entities, so a load from inside a city kept the session's
            // trails beside the file's (T2a re-check). Load-bearing: Deserialize, before ClearSystem (before the new city's entities exist).
            updateSystem.UpdateBefore<TrailClearSystem, Game.Serialization.ClearSystem>(SystemUpdatePhase.Deserialize);
            // Leftover records (ours, on no object): the same gap. Cleared before the new city is read, and removed from the city that was read.
            // Load-bearing: the repair runs after the entities exist and before any OnGameLoadingComplete counts or seeds from them.
            updateSystem.UpdateBefore<LeftoverClearSystem, Game.Serialization.ClearSystem>(SystemUpdatePhase.Deserialize);
            updateSystem.UpdateAfter<LeftoverRepairSystem, Game.Serialization.RequiredComponentSystem>(SystemUpdatePhase.Deserialize);

            // The safe save. Load-bearing: the change stands only around the game's own write (before the prefab check that opens it, back
            // right after the serializer), PreSimulation is the backstop before any tick. At the load the guests are seated again after
            // ResidentSystem linked them to their citizens and before the custody systems adopt them (EngineNotes/SafeSaveSystem.md).
            updateSystem.UpdateBefore<SafeSaveSystem, Game.Serialization.BeginPrefabSerializationSystem>(SystemUpdatePhase.Serialize);
            updateSystem.UpdateAfter<SafeSaveUndoSystem, Game.Serialization.SerializerSystem>(SystemUpdatePhase.Serialize);
            updateSystem.UpdateAt<SafeSaveUndoSystem>(SystemUpdatePhase.PreSimulation);
            updateSystem.UpdateAfter<SafeSaveLoadSystem, Game.Serialization.ResidentSystem>(SystemUpdatePhase.Deserialize);

            // A removed station's stub node that only carries a player's power line becomes a plain node of it. The city therefore does not
            // need this mod for that node. Same anchor: its Updated tag has to reach the Modification phases.
            updateSystem.UpdateBefore<SkiStubCleanupSystem, Game.Objects.SubElementDeleteSystem>(
                SystemUpdatePhase.PostTool);

            // World pick: a click on a cim or a trail (SkiWorldPickSystem). PostTool is load-bearing: after DefaultToolSystem handled the
            // click in ToolUpdate (ToolSystem.cs:255-257), so ToolSystem.selected holds vanilla's answer, and before UIUpdateSystem
            // (SystemOrder.cs:58, :67), so a cim selection reaches SelectedInfoUISystem and a trail pick reaches the hub this frame.
            updateSystem.UpdateAt<SkiWorldPickSystem>(SystemUpdatePhase.PostTool);

            // Every prefab of this mod open at each Game-mode load. Modification1 is load-bearing: vanilla's Unlock All phase, its Unlock
            // events flush through ModificationBarrier1 (SystemOrder.cs:86, :106). It runs paused or not.
            updateSystem.UpdateAt<SkiUnlockSystem>(SystemUpdatePhase.Modification1);

            // Run binding on draw + drawing feedback: each is gated per frame on its own setting and on the ownership system (trigger and
            // contours: IsArmed, drawing feedback: PrefabSetsReady). Registration order between the four is not load-bearing.

            // Bind trigger. ModificationEnd is load-bearing: MainLoop, paused or not (ModificationSystem.cs:19-26), unlike GameSimulation.
            // A plain UpdateAt sorts after every vanilla Modification system, so the run's geometry is final. The bind raises no tag.
            updateSystem.UpdateAt<SkiRunBindTriggerSystem>(SystemUpdatePhase.ModificationEnd);

            // Trail names: a new piste gets a stored random unused name (SkiRunName). ModificationEnd: MainLoop, paused
            // or not, with the frame's Created tag still on (after SkiRunReemitSystem's Modification1 copy, so a toggled run keeps its
            // pick). It is NOT load-bearing for other systems (the catalog rebuilds on request).
            updateSystem.UpdateAt<SkiRunNameSystem>(SystemUpdatePhase.ModificationEnd);

            // Rules stamp: what our tools create gets SkiRulesStamp. ModificationEnd is load-bearing: MainLoop, paused
            // or not, the frame's Created tag still on (CleanUpSystem strips it at Cleanup), after SkiRunReemitSystem's Modification1 carry-over
            // (a re-emitted run already has its stamp, so this pass leaves it alone). Not load-bearing for anyone else.
            updateSystem.UpdateAt<SkiRulesStampSystem>(SystemUpdatePhase.ModificationEnd);

            // Sync Resort: the engine that brings objects built under older rules up to date. Modification1 is
            // load-bearing: step 1 creates vanilla's {Event, SubObjectsUpdated} entity, which Game.Objects.SubObjectSystem reads at
            // Modification2B and PrepareCleanUpSystem destroys at the end of the frame. MainLoop, so it runs paused too. Its intake waits
            // for SkiRulesStampSystem's load census (LoadSettled), not for an update order.
            updateSystem.UpdateAt<SkiSyncSystem>(SystemUpdatePhase.Modification1);

            // Lodge-score watcher. ModificationEnd is load-bearing: CleanUpSystem strips Created/Updated at Cleanup, BEFORE GameSimulation
            // (SystemOrder.cs:54, 74), so the attractiveness system never sees a placement. This system only sets its pending flag.
            updateSystem.UpdateAt<SkiResortAttractivenessWatchSystem>(SystemUpdatePhase.ModificationEnd);

            // Vanilla HV line joining a lift: refused. Anchor is load-bearing: UpdateBefore ValidationSystem.Components, which runs right
            // after ValidationSystem (SystemOrder.cs:264-265). Therefore we write ValidationSystem's error map after it is filled and
            // before Components turns it into Error components. Anything missing from the map loses its Error
            // (ValidationSystem.cs:450-531). An UpdateAt would sort after Components, and every Error we wrote would be stripped on the
            // next validation.
            updateSystem.UpdateBefore<PowerJoinRefusalSystem, Game.Tools.ValidationSystem.Components>(SystemUpdatePhase.ModificationEnd);
            // A lift station snapped onto a line end facing away from it: refused. Anchor is load-bearing for the same
            // reason as PowerJoinRefusalSystem's. The error map must be written after ValidationSystem fills it and before Components reads
            // it.
            updateSystem.UpdateBefore<StationFacingRefusalSystem, Game.Tools.ValidationSystem.Components>(SystemUpdatePhase.ModificationEnd);
            // A gondola station snaps front to front with another one. Anchor is load-bearing: it moves the tool's definitions of this frame, and
            // StationJoinSystem and CourseSplitSystem must read the new place.
            updateSystem.UpdateBefore<MidStationSnapSystem, StationJoinSystem>(SystemUpdatePhase.PostTool);
            // An avalanche cannon in the hand turns down the slope. Anchor is load-bearing for the same reason.
            updateSystem.UpdateBefore<CannonAimSystem, StationJoinSystem>(SystemUpdatePhase.PostTool);
            // A station joins the end of a lift line in its reach, and nothing else. Anchor is load-bearing: the tool's definitions exist since
            // ToolOutputBarrier (SystemOrder.cs:737), and CourseSplitSystem decides the game's own joins.
            updateSystem.UpdateBefore<StationJoinSystem, Game.Tools.CourseSplitSystem>(SystemUpdatePhase.PostTool);
            // A station moved a little keeps the line's end node. Anchor is load-bearing: FindOwnersSystem2 has just given the new stub its
            // station, and NodeReductionSystem and SubObjectSystem read the node's owner later in Modification2B.
            updateSystem.UpdateAfter<StationMoveNodeSystem, Game.Tools.FindOwnersSystem2>(SystemUpdatePhase.Modification2B);
            // The towers of a standing lift line stay when a station joins its end. Anchor is load-bearing: GenerateNodesSystem has made the
            // preview nodes (Modification1), and NodeReductionSystem merges the spans.
            updateSystem.UpdateBefore<LiftTowerKeepSystem, Game.Tools.NodeReductionSystem>(SystemUpdatePhase.Modification2B);

            // Slope heat-map overlay. Anchor is load-bearing: OverlayRenderSystem consumes and clears the overlay lists each frame
            // (OverlayRenderSystem.cs:781, 790), so our strips must be added BEFORE it in Rendering.
            updateSystem.UpdateBefore<SkiRunDrawFeedbackSystem, Game.Rendering.OverlayRenderSystem>(
                SystemUpdatePhase.Rendering);

            // Slope overlay around the cursor. Anchored AFTER the heat-map, which itself runs before OverlayRenderSystem: an UpdateAfter
            // child is added right after its parent inside the parent's slot (UpdateSystem.cs:382-412, 1.6.4f1), so this also runs before
            // OverlayRenderSystem (load-bearing: the renderer completes its writers and clears the lists, :740-790) and reads the heat-map's
            // PaintedGrid of the same frame. ONE anchor only (each call adds an entry). Gated by ShowSlopeOverlay inside. Game mode only.
            updateSystem.UpdateAfter<SkiSlopeOverlaySystem, SkiRunDrawFeedbackSystem>(SystemUpdatePhase.Rendering);
            // Its toggle key is polled at UIUpdate like every hotkey poller of the mod (the input phase the others are proven in). The
            // press is applied in the overlay's next OnUpdate.
            updateSystem.UpdateAt<SkiSlopeOverlayKeySystem>(SystemUpdatePhase.UIUpdate);

            // Grade tooltip. Anchor is load-bearing: TooltipUISystem clears the mouse group each frame (TooltipUISystem.cs:48-55). Running
            // after the vanilla area-tool tooltip keeps our lines with it (a plain UpdateAt sorts after all vanilla UITooltip systems).
            updateSystem.UpdateAfter<SkiRunTooltipSystem, Game.UI.Tooltip.AreaToolTooltipSystem>(
                SystemUpdatePhase.UITooltip);

            // Glade-tool tooltip. Anchor is load-bearing: it runs after TempCostTooltipSystem (SystemOrder.cs:911), so our lines sit
            // directly below its cost line. The reason is the same as for the grade tooltip above.
            updateSystem.UpdateAfter<SkiGladeTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(
                SystemUpdatePhase.UITooltip);

            // Run outline. Before OverlayRenderSystem (same reason as the piste map below) so the Burst job is scheduled before it clears
            // the lists. ONE registration only: an UpdateAt as well would run it twice a frame (UpdateSystem.cs:158-176).
            updateSystem.UpdateBefore<SkiRunOutlineSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Ski Resort hub. All seven run at UIUpdate (every frame, paused included, UIUpdateSystem.cs:17-20). The ORDER of these lines is
            // load-bearing (plain UpdateAt runs in add order, UpdateSystem.cs:158-161). Sign names come first, then trail names.
            // SkiRunBindTriggerSystem and TrailSystem queue them, and NameSystem.SetCustomName needs EndFrameBarrier (re-allowed at
            // SystemOrder.cs:62). Then come the catalog, the stats, the base areas, the hotels and the hub, in that order. The hub's OnCreate runs here.
            // userInterface.bindings exists by then (GameManager.cs:593, :618).
            updateSystem.UpdateAt<SkiSignNameSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<TrailNameSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<SkiRunCatalogSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<SkiResortStatsSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<SkiBaseAreaSystem>(SystemUpdatePhase.UIUpdate);   // the base areas; before the hub, whose trail map reads them
            updateSystem.UpdateAt<SkiHotelSystem>(SystemUpdatePhase.UIUpdate);      // the hotels within the walk of a road lodge; a job while somebody looks
            updateSystem.UpdateAt<SkiResortHubUISystem>(SystemUpdatePhase.UIUpdate);
            // the trail map's relief texture (two Burst jobs, an upload when they are done). After the hub, so a box the hub asks for
            // this frame is scheduled this frame; NOT load-bearing (the hub reads the URL one frame late at most). Its own system so the
            // layout guard can switch it off alone (its jobs hold TerrainHeightData, WaterSurfaceData, QuadTreeBoundsXZ): the map keeps its cells.
            updateSystem.UpdateAt<TrailMapReliefSystem>(SystemUpdatePhase.UIUpdate);
            // Panorama: the trail map's painted panorama (a Burst job chain, an upload when it is done). After the hub, so a request
            // the hub commits this frame is scheduled this frame; NOT load-bearing (the hub reads the URL one frame late at most). Its own
            // system so the layout guard can switch it off alone (its jobs hold TerrainHeightData, Tree, Transform, PrefabRef, Building,
            // ObjectGeometryData, QuadTreeBoundsXZ): the map shows Plan.
            updateSystem.UpdateAt<PanoramaSystem>(SystemUpdatePhase.UIUpdate);

            // Lift census: BEFORE ChairPinSystem in Modification4B so its RequestImmediateRebuild("lift topology") is served in the same
            // frame. The anchor must stay at Modification4B or the census silently never runs.
            updateSystem.UpdateBefore<LiftCensusSystem, ChairPinSystem>(SystemUpdatePhase.Modification4B);

            // Lift numbers: each lift gets a persisted number per ski area (SkiLiftNumber on both stations, LiftNumberRule). AFTER
            // LiftCensusSystem at Modification4B so it reads this frame's rows, paused too: an old save's lifts are numbered before the
            // player can build. The phase must stay Modification4B or the anchor is skipped. Gate: ResortBatch LN-12.
            updateSystem.UpdateAfter<LiftNumberSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);

            // Tram shuttle mover (moves the two cabins of a tram base station along the track ropes, no save data). AFTER LiftCensusSystem
            // at Modification4B so the census rows are this frame's. The phase must stay Modification4B or the anchor is skipped.
            updateSystem.UpdateAfter<TramShuttleSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);

            // Read-only tower diagnostic. AFTER LiftCensusSystem at Modification4B so a line's towers are in the node SubObject buffers.
            // The phase must stay Modification4B or the anchor is skipped and it silently never prints.
            updateSystem.UpdateAfter<LiftTowerDiagSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);

            // Per-tower number tiles. AFTER the census at 4B and BEFORE Modification5, where SecondaryObjectReferencesSystem files a
            // Created tile into its tower's SubObject buffer (SystemOrder.cs:206). Writes nothing while the SkiNumTile prefabs are not loaded.
            updateSystem.UpdateAfter<TowerNumberTileSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);

            // The digits on the board of every Ski Bus Station. Before Modification5 for the same reason. ONE anchor only.
            updateSystem.UpdateAfter<SkiBusBoardSystem, TowerNumberTileSystem>(SystemUpdatePhase.Modification4B);

            // Sheave train pitch (lift alignment Phase 2). AFTER the census at 4B so the rope lanes LaneSystem built at Modification4 are
            // this frame's. The phase must stay Modification4B or the anchor is skipped. The bone writer runs at Rendering right AFTER
            // InitializeBonesSystem, which (re)allocates skeletons at rest, and before ProceduralUploadSystem uploads them
            // (SystemOrder.cs:653, :689).
            updateSystem.UpdateAfter<TrainPitchSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateAfter<TrainBoneSystem, Game.Rendering.InitializeBonesSystem>(SystemUpdatePhase.Rendering);

            // Turning bullwheels. AFTER ChairPinSystem at 4B: it reads the loop cache of this frame (the wheels of each loop, the
            // rope speed, the hold state) and advances the wheel angles on the mover's clock. The phase must stay Modification4B or the
            // anchor is skipped. The bone writer runs at Rendering right AFTER InitializeBonesSystem, like the train bones.
            updateSystem.UpdateAfter<BullwheelSpinSystem, ChairPinSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateAfter<BullwheelBoneSystem, Game.Rendering.InitializeBonesSystem>(SystemUpdatePhase.Rendering);

            // The lift sounds. AFTER ChairPinSystem at 4B: it reads the loop cache and the hold state of this frame, and its passes follow
            // the carriers' places on the mover's clock. AudioManager empties its queue at Cleanup, later in the same frame. One line only:
            // a second UpdateAfter would run it twice a frame. The phase must stay Modification4B or the anchor is skipped and lifts are silent.
            updateSystem.UpdateAfter<LiftSoundSystem, ChairPinSystem>(SystemUpdatePhase.Modification4B);

            // Custody heal: releases riders a newer build left in custody and deletes its marked placeholder vehicles, at load
            // and 64 frames later. Load-bearing: Modification4B, BEFORE vanilla's own ride release (AmusementRideDeletedBuildingCleanupSystem,
            // SystemOrder.cs:668), writing to the same ModificationBarrier4B, so the release lands in the frame's barrier before
            // Modification5 (search trees, references). The phase must stay Modification4B or the anchor is skipped and the heal never runs.
            updateSystem.UpdateBefore<SkiCustodyHeal, Game.Simulation.AmusementRideDeletedBuildingCleanupSystem>(SystemUpdatePhase.Modification4B);
            // Custody core: seat, hand, release, the removal hook. Load-bearing: Modification4B, BEFORE SkiCustodyHeal (so a rider
            // this system releases is gone from the heal's query: one release per rider) and so before vanilla's ride release. A chair
            // bulldozed or respawned carries Deleted here (SubObjectSystem, 2B) until CleanUpSystem at the end of the frame, and the hook
            // must hand its riders over in this frame: ResidentAISystem's next tick deletes a passenger whose vehicle has no PrefabRef
            // (:1136-1140). The phase must stay Modification4B or the anchor is skipped and riders of a deleted chair are deleted with it.
            updateSystem.UpdateBefore<SkiRiderSystem, SkiCustodyHeal>(SystemUpdatePhase.Modification4B);
            // Ski patrol sweep at closing: calls the on-duty patrol staff (a vanilla clock-out + one trip) and seats each one that
            // reaches its lift's base in the line (SkiRiderSystem.TakePatroller: the custody core's structural seat). Load-bearing:
            // Modification4B, registered AFTER the SkiRiderSystem line and BEFORE it, so the seat lands in the phase of the arrival intercept and
            // the rider table it writes is read by SkiRiderSystem in the same frame. Main thread, one pass per 64 simulation frames.
            updateSystem.UpdateBefore<SkiPatrolSweepSystem, SkiRiderSystem>(SystemUpdatePhase.Modification4B);
            // The outing meetings read in a Burst job on the system's Dependency (never on the main
            // thread), harvested once complete and handed to SkiRiderSystem's outing scan. Modification4B, BEFORE SkiRiderSystem so a frame's
            // harvest is there for that frame's intercept. Not load-bearing for correctness: a later snapshot only means an older view.
            updateSystem.UpdateBefore<SkiOutingSnapSystem, SkiRiderSystem>(SystemUpdatePhase.Modification4B);
            // Crash fix: a walking group that vanilla GroupSystem formed around a creature in a vehicle without a Passenger buffer
            // (our custody) loses that follower before any boarding. ModificationEnd is load-bearing: after Modification5, where GroupSystem
            // runs and ModificationBarrier5 plays (SystemOrder.cs:84/:92/:207, 1.7.0f1), and before the frame's GameSimulation steps
            // (LateUpdate, after MainLoop: GameManager.cs:2493/:2509), where
            // ResidentAISystem's BoardingJob adds the follower to the leader's vehicle without a HasBuffer check (:3984). In Modification4B
            // (GroupGuard) it came one frame late. A plain UpdateAt sorts after every vanilla Modification system.
            updateSystem.UpdateAt<SkiGroupCutSystem>(SystemUpdatePhase.ModificationEnd);
            // The T-bar stations' level ground: the preview's height and the redraw of a built pad. ModificationEnd is load-bearing: the
            // frame's preview and new stations exist, and the frame's Deleted ones are not destroyed yet.
            updateSystem.UpdateAt<TBarStationPadSystem>(SystemUpdatePhase.ModificationEnd);
            // Ski carriers: skiers ski down the runs. Load-bearing: Modification4B, registered AFTER the SkiRiderSystem line (so
            // it sorts after SkiRiderSystem, whose top unload calls this system's TopHandoff) and BEFORE SkiCustodyHeal: a ski carrier
            // deleted this frame still carries Deleted here, and its skier must be moved onto a new carrier or released in this frame
            // (ResidentAISystem's next tick deletes a passenger whose vehicle has no PrefabRef, :1136-1140). The job writes the carriers'
            // Transform before Rendering, where SkiRiderComposeSystem composes the drawn skiers.
            updateSystem.UpdateBefore<SkiCarrierSystem, SkiCustodyHeal>(SystemUpdatePhase.Modification4B);
#if SKI_DEV
            // The T-bar look test (dev builds only, idle until the test bridge starts it). In the ski carriers' place for the same reasons:
            // its carriers' Transform is written before Rendering composes the riders, its deleted ones pass the frame's later phases. The
            // PreSerialize hook takes the test down before BeginPrefabSerializationSystem and SerializerSystem read the world for a save.
            updateSystem.UpdateBefore<TBarLookSystem, SkiCustodyHeal>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateBefore<Game.Serialization.PreSerialize<TBarLookSystem>>(SystemUpdatePhase.Serialize);
#endif
            // The riders' gear off the runs (chairs, lift lines). Load-bearing: Modification4B right AFTER ChairPinSystem, whose
            // mover job writes the chairs' Transform this frame (the pose job reads it on Dependency), and so after SkiRiderSystem and
            // SkiCarrierSystem (anchored before vanilla's 4B ride cleanup, ahead of every mod UpdateAt): a rider that boarded, unloaded
            // or went hidden this frame has its gear moved or deleted in the same frame. The gear's drawn pose is written here; vanilla
            // copies the chair's Transform to its drawn pose at Rendering, so the gear never lags its chair.
            updateSystem.UpdateAfter<SkiRiderGearSystem, ChairPinSystem>(SystemUpdatePhase.Modification4B);
            // Babies who grow up here: marks a citizen born while a resort exists (SkiAbility Local bit). Anchor AND phase are
            // load-bearing: it must read a new citizen's m_BirthDay as its creator wrote it (BirthSystem 0, immigrants an age-group code),
            // in the frame the citizen carries Created, BEFORE CitizenInitializeSystem (Modification5, SystemOrder.cs:235) overwrites it with
            // today minus the rolled age. Any later point sees only the rolled birthday, which cannot tell a newborn from a young immigrant.
            updateSystem.UpdateBefore<SkiNewbornSystem, Game.Citizens.CitizenInitializeSystem>(SystemUpdatePhase.Modification5);
            // The drawn pose of our riders: Rendering, AFTER RelativeObjectSystem (SystemOrder.cs:701), which composes a seated
            // rider from its vehicle's InterpolatedTransform; this pass writes the same composition from the chair's final drawn pose of
            // the frame, so riders never draw a frame behind their chairs at high sim speed. Before it, vanilla's pose would win.
            updateSystem.UpdateAfter<SkiRiderComposeSystem, Game.Rendering.RelativeObjectSystem>(SystemUpdatePhase.Rendering);

            // Old saves: a station placed before its mesh had bones loads without a skeleton (the archetype comes from the
            // save). The retrofit adds Skeleton + Bone + BoneHistory once per load, in Deserialize right AFTER vanilla's
            // RequiredComponentSystem (which adds only BoneHistory) and before the culling / batch post-deserialize steps
            // (SystemOrder.cs:803, :865, :891). It must stay in the load: a structural add in a running city exited the game.
            // Its check (no anchor, Modification1 of the main loop, asleep unless a load armed it) logs one OK or WARN line.
            updateSystem.UpdateAfter<BoneRetrofitSystem, Game.Serialization.RequiredComponentSystem>(SystemUpdatePhase.Deserialize);
            updateSystem.UpdateAt<BoneRetrofitVerifySystem>(SystemUpdatePhase.Modification1);

            // Run draw order on game 1.7. Both anchors are load-bearing. The layer + priority system runs in PreCulling
            // BEFORE AreaBatchSystem: its priority write must land before UpdatePrefabs builds a run prefab's batches, and a new or
            // changed run's layer before PassedCulling picks the batch tier this frame. The old-save migration sets the layer in
            // Deserialize right AFTER RequiredComponentSystem (which adds SurfaceLayerData to old surfaces), before any culling.
            updateSystem.UpdateBefore<SkiRunLayerSystem, Game.Rendering.AreaBatchSystem>(SystemUpdatePhase.PreCulling);
            updateSystem.UpdateAfter<SkiRunLayerMigrationSystem, Game.Serialization.RequiredComponentSystem>(SystemUpdatePhase.Deserialize);

            // Coach livery on game 1.7: the coach's meshes become decal receivers again. Deserialize is load-bearing: the
            // write must land before culling builds the first coach batch (the material key is made once per mesh group).
            updateSystem.UpdateAfter<SkiCoachLiverySystem, Game.Serialization.RequiredComponentSystem>(SystemUpdatePhase.Deserialize);

            // Low spans (hub row LiftLowSpan). AFTER the census at 4B for the same reason as the trains: the rope lanes LaneSystem built at
            // Modification4 are this frame's. The phase must stay Modification4B or the anchor is skipped.
            updateSystem.UpdateAfter<LiftClearanceSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);

            // Read-only overlay of the planned towers and rope. Before OverlayRenderSystem (same reason as the piste map below).
            // Gated by the LiftBuildAids setting inside the system.
            updateSystem.UpdateBefore<LiftTowerPlanOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);
            // The conversion preview: same anchor. It draws only while the conversion card is open.
            updateSystem.UpdateBefore<TrailConvertOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Tower fit. Phase is load-bearing. Modification1 is the chain's first phase. Therefore every consumer of the Updated tag it
            // writes (GroundHeightSystem, SubObjectSystem, LaneSystem, census, ChairPinSystem...) runs after it in the SAME frame, before
            // Cleanup wipes the tag. A write at 4B would lose it. Gated by the LiftTowerPlanner setting inside.
            updateSystem.UpdateAt<LiftTowerFitSystem>(SystemUpdatePhase.Modification1);

            // Lift-line tool. ToolUpdate is load-bearing: its CreationDefinition + NetCourse entities must exist before PostTool's
            // CourseSplitSystem (CourseSplitSystem.cs:4034) and Modification1/2 of the same frame. The hotkey poller runs at UIUpdate (an
            // inactive tool never ticks). The tooltip runs after the vanilla cost tooltip. Order between these three is not load-bearing. The ghost price
            // comes before that tooltip: the game adds the prices up there.
            updateSystem.UpdateAt<LiftLineToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<LiftLineHotkeySystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateBefore<LiftGhostPriceSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);
            updateSystem.UpdateAfter<LiftLineTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);

            // Quick runs tool (experimental): the lift tool's three phases for the same reasons. ToolUpdate is load-bearing twice. Its
            // run and tree CreationDefinitions must exist before Modification1 of the same frame. Its tree Apply frame must be set before
            // SkiGladeTagSystem reads ApplyingNow in ApplyTool. The hotkey poller also runs the bind line after a build.
            updateSystem.UpdateAt<QuickRunsToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<QuickRunsHotkeySystem>(SystemUpdatePhase.UIUpdate);
            // Its dev trigger (scan a ring, dump the last scan for the host replay; Measurement diagnostics only) runs at UIUpdate and only
            // queues for the tool's own update (the hub's idiom).
#if SKI_DEV
            updateSystem.UpdateAt<QuickRunsDevUISystem>(SystemUpdatePhase.UIUpdate);   // dev builds only (SKI_DEV)
#endif
            // Spine trails. The trail tool: our own ToolBaseSystem (terrain raycast only, never writes the terrain;
            // preflight TRAILTERRAIN) with stroke sampling, the width wheel, hover, right-click delete, Ctrl+Z and the overlay, at ToolUpdate
            // like the other tools (ToolSystem ticks only the active tool). Its toggle key in TrailHotkeySystem at UIUpdate (an inactive tool
            // never ticks). Its tooltip after TempCostTooltipSystem (load-bearing: TooltipUISystem clears the mouse group each frame,
            // TooltipUISystem.cs:48-55). TrailSystem (the life cycle) is registered with the PostTool deletes below.
            updateSystem.UpdateAt<TrailStrokeToolSystem>(SystemUpdatePhase.ToolUpdate);
            // The game's bulldozer on trails. ToolUpdate is load-bearing: the tool raycast of this frame is in, the overlay buffer is still open.
            updateSystem.UpdateAt<TrailBulldozeSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<TrailHotkeySystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<HubHotkeySystem>(SystemUpdatePhase.UIUpdate);   // the hub's own key
            updateSystem.UpdateAfter<TrailTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);
#if SKI_DEV
            // The trails' dev trigger (dev builds only): it queues at UIUpdate (the dev triggers' idiom) and hands requests to TrailSystem.
            updateSystem.UpdateAt<TrailDevUISystem>(SystemUpdatePhase.UIUpdate);
#endif
            updateSystem.UpdateAfter<QuickRunsTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);

            // Station placer: a scripted ObjectToolBaseSystem subclass. ToolUpdate is load-bearing:
            // its CreationDefinitions must exist before Modification1 of the same frame (GenerateObjectsSystem), and ToolSystem enables only
            // the active tool (ToolSystem.cs:312-327). Its dev trigger runs at UIUpdate (every frame, paused included), queues the call for
            // its own OnUpdate and ticks the placer's follow-up line while the tool is closed.
            updateSystem.UpdateAt<StationPlaceToolSystem>(SystemUpdatePhase.ToolUpdate);
            // Which net node a lift station on the object tool may snap to. Anchor is load-bearing: the tool starts its snap job in this
            // update and reads the station prefab's snap flags there, for the same cursor.
            updateSystem.UpdateBefore<StationSnapSystem, Game.Tools.ObjectToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<StationPlaceProbeUISystem>(SystemUpdatePhase.UIUpdate);

            // Resort Planner lift side: the plan sheet's owner and the lift build queue. UIUpdate is load-bearing: it runs every frame,
            // paused included, whatever tool is active, so the queue steps while the station placer or the lift-line tool is the active
            // tool (an inactive tool never ticks, ToolSystem.cs:312-327). It only queues work for those tools: their own ToolUpdate emits.
            updateSystem.UpdateAt<ResortLiftBuildSystem>(SystemUpdatePhase.UIUpdate);

            // Lift park emitter. EndFrameBarrier.CreateCommandBuffer throws at Modification4B (Game/SafeCommandBufferSystem.cs:16-23), so
            // the {Event, SubObjectsUpdated} entities are created at UIUpdate (after SystemOrder.cs:62). Without this line nothing is parked.
            updateSystem.UpdateAt<LiftParkSystem>(SystemUpdatePhase.UIUpdate);

            // Load-time respace: a saved lift section keeps the carriers of its day (a load re-places no net sub-object). Once per
            // load it re-places the sections whose carrier count differs from their line prefab's, with the LiftPark {Event,
            // SubObjectsUpdated} path; UIUpdate for the same reason (EndFrameBarrier buffers are allowed only after SystemOrder.cs:62).
            updateSystem.UpdateAt<LiftRespaceSystem>(SystemUpdatePhase.UIUpdate);


            // Station alignment guide lines. Before OverlayRenderSystem (same reason as SkiRunDrawFeedbackSystem above).
            // Gated by the LiftBuildAids setting inside the system.
            updateSystem.UpdateBefore<SkiStationAlignSystem, Game.Rendering.OverlayRenderSystem>(
                SystemUpdatePhase.Rendering);

            // The plan sheet's lifts not built yet, while a lift tool is in hand. Before OverlayRenderSystem (same
            // reason as SkiStationAlignSystem above). Reads the sheet ResortLiftBuildSystem writes at UIUpdate earlier in the frame.
            updateSystem.UpdateBefore<ResortPlanMarksSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Piste-map overlay. Before OverlayRenderSystem (it completes every registered writer, then clears the lists, so the job must
            // be scheduled first). Reads the hub's state written at UIUpdate earlier in the frame (SystemOrder.cs:67-68).
            updateSystem.UpdateBefore<SkiPisteMapSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Winter snow line while placing. Before OverlayRenderSystem (same reason as the piste map). ONE anchor only (each UpdateBefore
            // call adds an entry, UpdateSystem.cs:173-176). Gated by ShowSnowLineWhilePlacing inside the system.
            updateSystem.UpdateBefore<SkiSnowLineOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Merge overlay (hub-armed). Before OverlayRenderSystem (same reason as the snow line). ONE anchor only. Draws nothing
            // until the hub's armMergeOverlay trigger arms it. Game mode only inside.
            updateSystem.UpdateBefore<SkiMergeOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);
            // Sync card markers: rings around the listed objects while the hub's Sync card is open. UpdateBefore OverlayRenderSystem
            // is load-bearing, as for the merge overlay: the renderer uploads and clears its lists in the same frame.
            updateSystem.UpdateBefore<SkiSyncOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Ski area ring (the radius option on the ground). Before OverlayRenderSystem (same reason as the snow line). ONE anchor only.
            // Gated by ShowSkiAreaRadius inside. Game mode only.
            updateSystem.UpdateBefore<SkiAreaRingOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);
            // Who lives near a Ski Bus Stop on the cursor. Before OverlayRenderSystem (same reason). ONE anchor only. It reads the area ring's
            // Depot: a frame of lag at most. Game mode only. Writes nothing.
            updateSystem.UpdateBefore<SkiBusWalkOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);
            // The ride of a Ski Bus Stop on the cursor. ModificationEnd: paused or not, after the frame's barriers (it makes and removes entities for
            // its road searches). It reads the area ring's Depot of the last frame. Game mode only. Saves nothing.
            updateSystem.UpdateAt<SkiBusRidePreviewSystem>(SystemUpdatePhase.ModificationEnd);
            // Base area outlines and names while the hub is open. Before OverlayRenderSystem (same reason). ONE anchor only.
            updateSystem.UpdateBefore<SkiBaseAreaOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Coverage colors of a grooming shed or pump house. Before OverlayRenderSystem (same reason), after the piste map (its lines lie
            // under them). ONE anchor only. Game mode only. Writes nothing.
            updateSystem.UpdateBefore<SkiCoverageOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // The road of a selected Ski Bus Stop's buses. Before OverlayRenderSystem (same reason). ONE anchor only. Game mode only. Writes nothing.
            updateSystem.UpdateBefore<SkiBusRoadOverlaySystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // The avalanche paths of the whole map (option, off by default): scans in jobs, draws while the game's Disaster Control view is open.
            // Before OverlayRenderSystem (same reason). Its own system, so the layout guard can switch it off alone. ONE anchor only.
            updateSystem.UpdateBefore<SkiAvalancheMapSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // LV stub marker: where a base station takes power (its own LV stub, never its road). Before OverlayRenderSystem (same reason
            // as the snow line: the renderer uploads and clears its lists in the same frame). ONE anchor only. Gated by LiftBuildAids inside.
            // Game mode only. Writes nothing.
            updateSystem.UpdateBefore<StationLvMarkerSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);

            // Run names on the hill: NO anchor to OverlayRenderSystem (labels are Graphics.DrawMesh calls, and nothing is written to the
            // overlay buffers). It must run after the catalog's UIUpdate rebuilds (Rendering does). Gated by ShowRunNamesOnTheHill inside.
            updateSystem.UpdateAt<SkiRunLabelSystem>(SystemUpdatePhase.Rendering);

            // Resort Planner plan labels (lifts and pods). Same as the run names: NO anchor to OverlayRenderSystem
            // (Graphics.DrawMesh labels, nothing written to the overlay buffers), plain UpdateAt at Rendering.
            updateSystem.UpdateAt<ResortPlanLabelSystem>(SystemUpdatePhase.Rendering);

            // Snow-line tooltip line. Anchor is load-bearing like SkiRunTooltipSystem's. It runs after the run tooltip, so it follows the
            // run's rows. It reads SkiSnowLineOverlaySystem.Showing from the previous frame's Rendering (one frame of lag).
            updateSystem.UpdateAfter<SkiSnowLineTooltipSystem, SkiRunTooltipSystem>(SystemUpdatePhase.UITooltip);

            // Alignment readout + bulldozer warning. Anchor is load-bearing: after TempCostTooltipSystem (SystemOrder.cs:911), as the
            // glade tooltip. Gated by the LiftBuildAids setting inside the system.
            updateSystem.UpdateAfter<SkiLiftTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(
                SystemUpdatePhase.UITooltip);

            // Power-line join and reversed-station refusal lines. Anchor is load-bearing like the lift tooltip's: after
            // TempCostTooltipSystem (SystemOrder.cs:911).
            updateSystem.UpdateAfter<RefusalTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);

            // Lodge parking ring line: says what the blue ring around a lodge being placed is. Anchor is load-bearing like the other
            // placement lines: after TempCostTooltipSystem. It reads SkiAreaRingOverlaySystem.ParkingMode (Rendering, one frame of lag).
            updateSystem.UpdateAfter<SkiParkingRingTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);

            // Closes the Electricity infoview the lift LINE tool opens. It uses UpdateBefore ONLY (an UpdateAt as well runs it twice per
            // frame, UpdateSystem.cs:158-176). It runs BEFORE InfoviewsUISystem (UIUpdate), so the vanilla binding reflects our close in
            // the same frame.
            updateSystem.UpdateBefore<SkiPlacementInfoviewSystem, Game.UI.InGame.InfoviewsUISystem>(
                SystemUpdatePhase.UIUpdate);

            // Lodge road connection: clears NoRoadConnection and OwnerSide on the lodge PREFAB at every Game-mode load (the state of an
            // upgrade allowed a road, BuildingInitializeSystem.cs:177-188). Disabled, OnGameLoadingComplete only. Phase not load-bearing.
            updateSystem.UpdateAt<LodgeRoadSystem>(SystemUpdatePhase.GameSimulation);

            // Mountain jobs: the roadless hut / summit / patrol buildings' jobs on their linked Welcome Sign's WorkProvider (the
            // ServiceUpgrade runtime path, ServiceUpgradeSystem.cs:137-154). Polls every 64 frames. Phase NOT load-bearing.
            updateSystem.UpdateAt<MountainJobsSystem>(SystemUpdatePhase.GameSimulation);

            // Off-season staff: lodges and the ski school keep half their workplaces while their ski area has had no open run for 12 game
            // hours (OffSeasonRules). Polls every 256 frames. Phase NOT load-bearing (WorkProviderSystem reads m_MaxWorkers whenever it
            // runs).
            updateSystem.UpdateAt<OffSeasonStaffSystem>(SystemUpdatePhase.GameSimulation);
            // The player's own Off switch wins over a close by the resort in the same frame. Load-bearing: right before vanilla ModifiedSystem,
            // which applies the policy events of the frame (SystemOrder.cs:147).
            updateSystem.UpdateBefore<PlayerSwitchSystem, Game.Policies.ModifiedSystem>(SystemUpdatePhase.Modification4);

            // Lit night windows: our lodges, school and patrol buildings get a presence from opening hours and the guests inside
            // (BuildingLightRules). Load-bearing: right after vanilla CitizenPresenceSystem with the same interval (64), so the offset is
            // inherited and the write lands in the same frame, after its tick and before BatchDataSystem reads its version (BatchDataSystem.cs:2612-2619).
            updateSystem.UpdateAfter<SkiBuildingLightsSystem, Game.Simulation.CitizenPresenceSystem>(SystemUpdatePhase.GameSimulation);

            // Lodge supply: the road-optional lodges' city utilities off on a cat track chain, back at a road (LodgeSupplyRule).
            // Modification1 is load-bearing. Its Updated tag must reach Game.Buildings.InitializeSystem in Modification2 of the same frame
            // (SystemOrder.cs:118, ModificationSystem.cs:19-26) before the cleanup collects it (SystemOrder.cs:50-54,
            // PrepareCleanUpSystem.cs:48-52). ModificationSystem runs in MainLoop (SystemOrder.cs:60), so this runs paused or not.
            updateSystem.UpdateAt<LodgeSupplySystem>(SystemUpdatePhase.Modification1);

            // Park district check: counts the city's vanilla LeisureDistrict entities every 256 frames and answers which counted guest already
            // paid a district entry (DistrictCoverRule). Read-only, keyed on presence never DLC ownership. Phase not load-bearing.
            updateSystem.UpdateAt<LeisureDistrictCheckSystem>(SystemUpdatePhase.GameSimulation);

            // Park rules (game 1.7): park maintenance kept full (factor 1, no Low maintenance icon, no van), no visitor icons, no visitor
            // capacity on our resort buildings, as on 1.6.4. Anchor AND interval (1024, the ParkAISystem interval) are load-bearing: it
            // inherits that offset and runs right after ParkAISystem in the same frame, so no reader sees the low factor
            // (UpdateSystem.cs:431-436).
            updateSystem.UpdateAfter<ResortParkRulesSystem, Game.Simulation.ParkAISystem>(SystemUpdatePhase.GameSimulation);

            // Lodge numbers: same-tier lodges per ski area get a persisted number (SkiLodgeNumber, LodgeNumberRule) for the hub's car space
            // rows. Passes on a new attraction snapshot and every 256 frames. Phase NOT load-bearing (the hub keys its rows on Revision).
            updateSystem.UpdateAt<LodgeNumberSystem>(SystemUpdatePhase.GameSimulation);

            // Trail numbers: each piste gets a persisted number per ski area (SkiTrailNumber, TrailNumberRule). Passes on a trail change and
            // every 256 frames; it reads TrailSystem's cache. PostTool after TrailSystem, so it runs paused too
            // (PostTool runs paused or not): a paused fresh load shows its numbers on the Plan and the poster at once (in GameSimulation the
            // first pass waited for the first sim tick). After TrailSystem, so a trail drawn this frame is in the cache it reads. The hub keys
            // its rows on Revision (no other order matters). Gate: TrailBatch TN-10.
            updateSystem.UpdateAfter<TrailNumberSystem, TrailSystem>(SystemUpdatePhase.PostTool);

            // Station LV icon: removes the vanilla LowVoltageNotConnected icon from a station that has a wire or a road (StationLvRule
            // engine notes). Phase NOT load-bearing: IconCommandSystem consumes the queued removes at ModificationEnd (SystemOrder.cs:271).
            updateSystem.UpdateAt<StationLvIconSystem>(SystemUpdatePhase.GameSimulation);

            // Lift line icon: our "needs a lift line" icon in place of the vanilla high-voltage icon. Anchor is load-bearing: AFTER
            // ConnectionWarningSystem in ModificationEnd (SystemOrder.cs:261) and so before IconCommandSystem (:271). Our IconCommandBuffer
            // is therefore created after ConnectionWarningSystem's buffer in the same frame, so our Remove of the vanilla icon wins at playback
            // (IconCommandSystem.cs:106-160). An UpdateAt would sort after IconCommandSystem: the vanilla icon would show for a frame each
            // time.
            updateSystem.UpdateAfter<LiftLineIconSystem, Game.Net.ConnectionWarningSystem>(SystemUpdatePhase.ModificationEnd);

            // Lift power cues: strips the vanilla transformer / bottleneck / top-station consumer icons. Anchor is load-bearing: AFTER
            // ElectricityStatusSystem in GameSimulation (SystemOrder.cs:448, after DispatchElectricitySystem :444). Our buffer therefore
            // follows both vanilla buffers on their frames (same playback rule as above).
            updateSystem.UpdateAfter<LiftPowerCueSystem, Game.Simulation.ElectricityStatusSystem>(SystemUpdatePhase.GameSimulation);

            // Cat track overlap: forges AreaGeometryData.m_Type from Surface to Space on the SkiRunCatTrackA prefab at every Game-mode
            // load. A cat track can therefore cross other runs (ValidationHelpers.cs:551 compares only the type). Disabled,
            // OnGameLoadingComplete only.
            updateSystem.UpdateAt<SkiRunAreaTypeSystem>(SystemUpdatePhase.GameSimulation);

            // Read-only lodge spawn-spot diagnostic ("Lodge [spots]"). Phase and order are NOT load-bearing: it only reads, and the
            // producers all run before GameSimulation in a frame or before OnGameLoadingComplete.
            updateSystem.UpdateAt<SkiLodgeSpotDiag>(SystemUpdatePhase.GameSimulation);
        }

        /// <summary>One line per load of the mod: "UI module present: True/False", with "!!!" when False. The line is cross-checked against
        /// the build: BuildStamp.UiBundled (generated into obj/ by the csproj target SkiBuildStamp) says whether this DLL's build deployed
        /// a bundle. It never throws.</summary>
        private static void LogUiModulePresence()
        {
            const string moduleFile = "SkiResortMod.mjs";
            try
            {
                bool bundled = BuildStamp.UiBundled;
                string stamp = BuildStamp.Value + ", commit " + BuildStamp.Commit;
                if (ModRootPath == null)
                {
                    Log.Error($"!!! UI module present: unknown — ModRootPath is null (TryGetExecutableAsset failed), " +
                              $"so {moduleFile} cannot be checked; DLL stamp {stamp}, UI bundled at build: {bundled}");
                    return;
                }
                bool present = File.Exists(Path.Combine(ModRootPath, moduleFile));
                if (present && bundled)
                {
                    Log.Info($"UI module present: True ({moduleFile} beside the DLL; DLL stamp {stamp} — the hub's " +
                             "uiHello must report the same stamp)");
                }
                else if (present)
                {
                    Log.Warn($"UI module present: True — but this DLL was built WITHOUT the UI (stamp {stamp}): the " +
                             $"{moduleFile} beside it comes from another build; the hub handshake names both stamps");
                }
                else if (bundled)
                {
                    Log.Error($"!!! UI module present: False — this DLL was built with the UI (stamp {stamp}) but " +
                              $"{moduleFile} is missing from {ScrubUserPath(ModRootPath)}: no Ski Resort hub this session " +
                              "(redeploy with dotnet build, game closed)");
                }
                else
                {
                    Log.Error($"!!! UI module present: False — this DLL was built without the UI (stamp {stamp}: " +
                              "node_modules missing or -p:SkipUi=true): no Ski Resort hub this session. Run npm ci in " +
                              "mod/SkiResortUI and rebuild");
                }
            }
            catch (Exception e)
            {
                Log.Error($"!!! UI module presence check failed (non-fatal, the mod continues): {e.GetType().Name}: {e.Message}");
            }
        }

        public void OnDispose()
        {
            Disposed = true;   //the quit disposes mods before the world (GameManager.cs:792-793; 1.6.2 :802-803)
            Log.Info(nameof(OnDispose));
            if (Settings != null)
            {
                Settings.UnregisterInOptionsUI();
                Settings = null;
                DefaultSettings = null;
            }
        }

        /// <summary>
        /// Re-runs the Tourism Overhaul scan after all mods have loaded. The OnLoad-time scan races mod load order (assemblies of mods
        /// loaded after ours are not yet in the AppDomain). It can therefore log "detected: False" while the mod is present. Called from
        /// SkiResortAttractivenessSystem.OnGameLoadingComplete. The first city-load check of the session is always logged, so the log never
        /// ends on the early check's answer. Later checks log only a change.
        /// </summary>
        public static void RefreshTourismOverhaulDetection()
        {
            bool detected = DetectTourismOverhaul();
            bool changed = detected != TourismOverhaulDetected;
            TourismOverhaulDetected = detected;
            if (s_RescanLogged && !changed)
                return;
            s_RescanLogged = true;
            Log.Info($"Tourism Overhaul detected (city-load check): {detected}{(changed ? " (changed)" : "")}");
        }

        /// <summary>The first city-load check of the session was logged.</summary>
        private static bool s_RescanLogged;

        /// <summary>
        /// Scans loaded assemblies for Tourism Overhaul by name only. Deliberately does not touch its types: no hard dependency,
        /// no assumption it is present.
        /// </summary>
        private static bool DetectTourismOverhaul()
        {
            try
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name == "TourismOverhaul")
                        return true;
                }
            }
            catch (Exception e)
            {
                Log.Warn($"Tourism Overhaul detection failed (non-fatal): {e.Message}");
            }
            return false;
        }
    }
}
