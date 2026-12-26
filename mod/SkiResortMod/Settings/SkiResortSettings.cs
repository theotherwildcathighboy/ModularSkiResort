// Mod options (Options > Modular Ski Resort), six tabs. A row is shown, advanced (behind the page's Show Advanced button) or hidden
// (off the page, but stored and read as before). Property names are persisted: never rename them (labels may change). The Default*
// constants are the one copy of each default: SetDefaults and every null-settings fallback use them. Systems read
// Mod.Settings?.X ?? DefaultX because Mod.Settings is null before OnLoad and after OnDispose.
// Key bindings are plain ProxyBinding members: SetDefaults must not assign them (it would replace the generated default binding
// with an empty one).
// Engine notes: EngineNotes/SkiResortSettings.md

using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;
using SkiResortMod.Systems;

namespace SkiResortMod.Settings
{
    [FileLocation("ModsSettings/SkiResortMod/SkiResortMod")]
    // Rows of one group follow the declaration order below
    [SettingsUITabOrder(TabGeneral, TabGuests, TabMountain, TabAppearance, TabBuilding, TabSupport)]
    [SettingsUIGroupOrder(GroupHub, GroupUnits, GroupGuests, GroupMoney, GroupArea, GroupSnow, GroupHazards, GroupLook, GroupTools, GroupKeybindings, GroupDiagnostics, GroupReset)]
    [SettingsUIShowGroupName(GroupHub, GroupUnits, GroupGuests, GroupMoney, GroupArea, GroupSnow, GroupHazards, GroupLook, GroupTools, GroupKeybindings, GroupDiagnostics, GroupReset)]
    // One keyboard action declaration per binding (conflict warnings, see engine notes)
    [SettingsUIKeyboardAction(ActToggleGlade)]
    [SettingsUIKeyboardAction(ActGladeNextVariant)]
    [SettingsUIKeyboardAction(ActGladeNextMode)]
    [SettingsUIKeyboardAction(ActDumpDiagnostics)]
    [SettingsUIKeyboardAction(ActToggleLiftLine)]
    // BuildLiftLine (Enter) has its own usage, BuildUsage. No other binding has that usage, so the Options page shows no conflict
    // triangle for Enter (ProxyBinding.cs:694, Usages.TestAny). The runtime conflict pass ignores usages (InputManager.cs:760,
    // checkUsage false), so Enter works in our tools as before. See EngineNotes/SkiResortSettings.md.
    [SettingsUIKeyboardAction(ActBuildLiftLine, ActionType.Button, BuildUsage)]
    [SettingsUIKeyboardAction(ActToggleQuickRuns)]
    [SettingsUIKeyboardAction(ActToggleSlopeOverlay)]
    [SettingsUIKeyboardAction(ActToggleTrailTool)]
    [SettingsUIKeyboardAction(ActToggleHub)]
    public sealed class SkiResortSettings : ModSetting
    {
        public const string TabGeneral = "General";
        public const string TabGuests = "Guests";
        public const string TabMountain = "Mountain";
        public const string TabAppearance = "Appearance";
        public const string TabBuilding = "Building";
        public const string TabSupport = "Support";

        public const string GroupHub = "Hub";
        public const string GroupUnits = "Units";
        public const string GroupGuests = "Guests";
        public const string GroupMoney = "Money";
        public const string GroupArea = "Area";
        public const string GroupSnow = "Snow";
        public const string GroupHazards = "Hazards";
        public const string GroupLook = "Look";
        public const string GroupTools = "Tools";
        public const string GroupKeybindings = "Keybindings";
        public const string GroupDiagnostics = "Diagnostics";
        public const string GroupReset = "Reset";

        // Action names inside our input map (map name = ModSetting.id, "SkiResortMod.SkiResortMod.Mod", ModSetting.cs:39, 245).
        // Persisted in the settings file and the player's rebinds: never rename. GladeNextVariant steps the tree density (1-8).
        // GladeNextMode toggles run interior / tree line. The names stay although the meaning changed.
        public const string ActToggleGlade = "ToggleGladeTool";
        public const string ActGladeNextVariant = "GladeNextVariant";
        public const string ActGladeNextMode = "GladeNextMode";
        public const string ActDumpDiagnostics = "DumpDiagnostics";
        public const string ActToggleLiftLine = "ToggleLiftLineTool";
        public const string ActBuildLiftLine = "BuildLiftLine";
        // The usage that only BuildLiftLine carries. Keep the name stable: the composite string carries it (InputManager.cs:2092).
        // Whether a saved rebind stores it is unverified.
        public const string BuildUsage = "SkiResortLineTools";
        public const string ActToggleQuickRuns = "ToggleQuickRunsTool";
        public const string ActToggleSlopeOverlay = "ToggleSlopeOverlay";
        public const string ActToggleTrailTool = "ToggleTrailTool";
        public const string ActToggleHub = "ToggleHub";

        public const int DefaultAttractivenessScaleK = 4;
        public const int DefaultBackcountryValuePercent = 40;
        public const bool DefaultEnableSnowGating = true;
        public const bool DefaultSnowGunPlumes = true;
        public const bool DefaultGroomers = true;
        public const bool DefaultShowTrailRibbons = true;
        public const bool DefaultShowTrailSigns = true;
        public const bool DefaultShowTrailNumbers = true;
        public const int DefaultTrailPropDensityPct = 100;           // 100 = the kind spacings of RunPropPlacerRules
        public const int TrailPropDensityMinPct = 25;
        public const int TrailPropDensityMaxPct = 200;
        public const bool DefaultDiagnosticMeasurements = false;
        public const bool DefaultAnimatedLiftCarriers = true;
        public const bool DefaultQuickRunsEnabled = true;   // the Resort Planner is on by default
        public const bool DefaultSkiAreaChirps = true;      // the ski areas' chirps are on by default
        public const bool DefaultMountainHazards = true;    // mountain hazards on by default
        public const int DefaultHazardFrequencyPct = AvalancheRules.FrequencyDefaultPct;
        public const bool DefaultStormHolds = true;         // storm holds on by default
        public const bool DefaultAvalanches = true;         // slides on by default (damage needs the city's Natural disasters)
        public const bool DefaultAvalancheInjuries = true;  // daytime slides that hurt skiers, on by default
        public const bool DefaultAvalanchesWholeMap = false;   // the paths outside the resort, off by default in every city
        public const bool DefaultLunchBreak = true;         // the skier lunch break is on by default
        public const bool DefaultPowderRush = true;         // the powder-day rush is on by default
        public const bool DefaultMorningTilt = true;        // the morning tilt is on by default
        public const bool DefaultSightseeingSki = true;     // sightseeing tourists ski, on by default
        public const int DefaultSeasonPassShare = SkiMoneyRules.PassShareDefault;
        public const int DefaultSeasonPassMultiplier = SkiMoneyRules.PassMultiplierDefault;
        public const int DefaultSeasonPassPrice = SkiMoneyRules.PassPriceAuto;
        public const int DefaultLessonShare = SkiMoneyRules.LessonShareDefault;
        public const float DefaultLessonMultiplier = SkiMoneyRules.LessonMultiplierDefault;
        public const float DefaultSnowmakingBonusCelsius = RunSnowRules.DefaultSnowmakingMarginC;
        // 8 = the look of the game's lot outline (snap distance 8 x 0.3, AreaBorderRenderSystem.cs:517, :531): outline and corner dots 2.4 m
        public const int DefaultRunOutlineSize = 8;
        // Aliases of the SkiDayRules constants: the one source of the numbers
        public const int DefaultSkiDayLocalsPct = SkiDayRules.LocalsPctDefault;
        public const int SkiDayLocalsPctMax = SkiDayRules.LocalsPctMax;
        public const int DefaultSkiDayTouristsPct = SkiDayRules.TouristsPctDefault;
        public const int SkiDayTouristsPctMax = SkiDayRules.TouristsPctMax;
        public const int DefaultSkiDayReachKm = SkiDayRules.ReachKmDefault;
        public const int SkiDayReachKmMin = SkiDayRules.ReachKmMin;
        public const int SkiDayReachKmMax = SkiDayRules.ReachKmMax;
        public const int DefaultSkiDayPowderPct = SkiDayRules.PowderPctDefault;
        public const int SkiDayPowderPctMax = SkiDayRules.PowderPctMax;
        // Aliases of SkiCatalog.LodgeSpend: the one source of the numbers
        public const int DefaultLodgeSpendPerGuest = SkiCatalog.LodgeSpend.Default;
        public const int LodgeSpendPerGuestMax = SkiCatalog.LodgeSpend.Max;
        public const int LodgeSpendPerGuestStep = SkiCatalog.LodgeSpend.Step;

        public SkiResortSettings(IMod mod) : base(mod)
        {
            SetDefaults();
        }


        // ==== General ====

        /// <summary>Show the Ski Resort hub's top-left FloatingButton (mouse/keyboard layout only: the GameTopLeft hook does not
        /// render in the gamepad layout). The Universal Mod Panel button is always shown. Pushed to the UI as skiResort.showHubButton.</summary>
        [SettingsUISection(TabGeneral, GroupHub)]
        public bool ShowHubButton { get; set; }

        /// <summary>The hub's motion: numbers count up, a sign turns over, a page slides in. The game has no such option of its own.
        /// Pushed to the UI as skiResort.hubMotion. Off: every change shows at once, the hub's sounds stay.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGeneral, GroupHub)]
        public bool HubAnimations { get; set; }

        /// <summary>Selecting a Ski Area Welcome Sign opens the Ski Resort hub (once per selection change). It never forces the hub closed.
        /// SkiResortHubUISystem.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGeneral, GroupHub)]
        public bool OpenHubOnSignSelect { get; set; }

        /// <summary>The ski areas post in the game's Chirper ("Mountain Report", "Ski Patrol", riders and locals; at most three a
        /// day, SkiChirpRules). Off: nothing new is queued; chirps already posted stay, and the day ledger's events still count. Saved by
        /// name: never rename. SkiChirpSystem.On.</summary>
        [SettingsUISection(TabGeneral, GroupHub)]
        public bool SkiAreaChirps { get; set; }

        /// <summary>The run grading the player sees: Auto follows the city's theme (European theme = European, else North
        /// American). Display only: bands, run kinds and saved data never change. Resolved by DisplayState.Refresh (DisplayUnits.ResolveScheme)
        /// and pushed to the hub as skiResort.gradeScheme.</summary>
        [SettingsUISection(TabGeneral, GroupHub)]
        public GradeSchemeOption RunGradeScheme { get; set; }

        /// <summary>Lengths, heights, elevations, vertical drops, areas, earthwork and lift speed in the mod's text: Auto (the game's unit
        /// setting), Metric or Imperial. Vanilla's own UI keeps the game's setting. DisplayState.LengthImperial; the hub reads the
        /// resolved choice as skiResort.displayUnits. Saved by name and value (UnitOption): never rename.</summary>
        [SettingsUISection(TabGeneral, GroupUnits)]
        public UnitOption UnitLengths { get; set; }

        /// <summary>Temperature (°C / °F) and snow depth (cm / in) in the mod's text: Auto (the game's temperature unit and unit system),
        /// Metric or Imperial. DisplayState.Temperature / DepthImperial. Never rename.</summary>
        [SettingsUISection(TabGeneral, GroupUnits)]
        public UnitOption UnitWeather { get; set; }

        /// <summary>Slopes in the mod's text: Degrees (the default) or whole Percent grade. Display only.
        /// DisplayState.SlopePercent. Never rename.</summary>
        [SettingsUISection(TabGeneral, GroupUnits)]
        public SlopeOption SlopeUnit { get; set; }

        // ==== Guests ====

        /// <summary>Residents' share in percent (0 = no ski days for residents). Read by SkiDaySystem (and the hub's "off" test) through
        /// SkiDayLocalsPctOf.</summary>
        [SettingsUISlider(min = 0f, max = SkiDayLocalsPctMax, step = 5f, unit = "percentage")]
        [SettingsUISection(TabGuests, GroupGuests)]
        public int SkiDayLocalsPct { get; set; }

        /// <summary>Hotel tourists' share in percent (0 = no ski days for tourists). Read by SkiDaySystem (and the hub's "off" test)
        /// through SkiDayTouristsPctOf.</summary>
        [SettingsUISlider(min = 0f, max = SkiDayTouristsPctMax, step = 5f, unit = "percentage")]
        [SettingsUISection(TabGuests, GroupGuests)]
        public int SkiDayTouristsPct { get; set; }

        /// <summary>The longest ski-day trip in km, straight line to the lodge. Unit "integer" with "(km)" in the label
        /// (Game.UI/Unit.cs:5). Unit "length" would read meters. Read by SkiDaySystem through SkiDayReachKmOf.</summary>
        [SettingsUISlider(min = SkiDayReachKmMin, max = SkiDayReachKmMax, step = 1f, unit = "integer")]
        [SettingsUISection(TabGuests, GroupGuests)]
        public int SkiDayReachKm { get; set; }

        /// <summary>The city-wide cap of the resort tourism bonus in percent, 0-20, default 10, 0 = off. The bonus
        /// itself grows with the ski areas (TourismBonusRules). Read live by ResortTourismBonusSystem through CapPctOf. New in 1.0.2: an
        /// options file without it loads the default.</summary>
        [SettingsUISlider(min = TourismBonusRules.CapMinPct, max = TourismBonusRules.CapMaxPct, step = 1f, unit = "percentage")]
        [SettingsUISection(TabGuests, GroupGuests)]
        public int ResortTourismBonusPct { get; set; }

        /// <summary>The skier lunch break (SkiRiderSystem.Lunch.cs, SkiDayLunchShareSystem). Off ends every lunch, holds no party
        /// memo, starts none, and the lunch job goes back to the plain share. Read every line pass through LunchBreakOn.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupGuests)]
        public bool LunchBreak { get; set; }

        /// <summary>Null-tolerant read (Mod.Settings is null before OnLoad and after OnDispose). Main thread only.</summary>
        public static bool LunchBreakOn => Mod.Settings?.LunchBreak ?? DefaultLunchBreak;

        /// <summary>What a full powder day adds, in percent (100 doubles the residents who go). Read by SkiDaySystem through
        /// SkiDayPowderPctOf.</summary>
        [SettingsUISlider(min = 0f, max = SkiDayPowderPctMax, step = 10f, unit = "percentage")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupGuests)]
        public int SkiDayPowderPct { get; set; }

        /// <summary>The powder-day rush (SkiDayRules.RushFactor). Off = the ski-day chance has no rush factor (RU-OFF). Read every
        /// pass through PowderRushOn.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupGuests)]
        public bool PowderRush { get; set; }

        /// <summary>The morning tilt (SkiDayRules.MorningTilt). Off = the ski-day chance has no morning tilt (TL-OFF).
        /// Read every pass through MorningTiltOn.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupGuests)]
        public bool MorningTilt { get; set; }

        /// <summary>Sightseeing tourists ski (SkiOutingRules, SkiRiderSystem.Outings.cs). Off = no outing tourist is taken into
        /// custody (the ski day as without outings); outing skiers already in custody ride on to their deadline. Read every intercept
        /// pass through SightseeingSkiOn.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupGuests)]
        public bool SightseeingSki { get; set; }

        /// <summary>While at least one ski area is open, vanilla's cold cut on tourist
        /// arrivals starts at this temperature, Celsius, instead of the prefab's -10 C. -40 ... -10 in steps of 5, default -30. -10 is the
        /// game's own rule. Read live by ResortTourismBonusSystem through ColdThresholdCOf. A 1.0.4 / 1.0.5 options file holds the old bool
        /// (ColdWeatherTourism) and no key for this: Mod.MigrateSettings maps it once (on = -30, off = -10).</summary>
        [SettingsUISlider(min = ColdTourismRules.MinThresholdC, max = ColdTourismRules.OffThresholdC, step = ColdTourismRules.StepC, unit = "integer")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupGuests)]
        public int ColdTourismThresholdC { get; set; }

        /// <summary>The cap, clamped. Null settings give the default. Main thread only.</summary>
        public static int CapPctOf(SkiResortSettings s)
            => s == null ? TourismBonusRules.CapDefaultPct : TourismBonusRules.ClampCapPct(s.ResortTourismBonusPct);

        /// <summary>Clamped read. Null settings give the default. Main thread only.</summary>
        public static int SkiDayLocalsPctOf(SkiResortSettings s)
            => s == null ? DefaultSkiDayLocalsPct : Clamp(s.SkiDayLocalsPct, SkiDayRules.LocalsPctMin, SkiDayRules.LocalsPctMax);

        /// <summary>Clamped read. Null settings give the default. Main thread only.</summary>
        public static int SkiDayTouristsPctOf(SkiResortSettings s)
            => s == null ? DefaultSkiDayTouristsPct : Clamp(s.SkiDayTouristsPct, SkiDayRules.TouristsPctMin, SkiDayRules.TouristsPctMax);

        /// <summary>Clamped read. Null settings give the default. Main thread only.</summary>
        public static int SkiDayReachKmOf(SkiResortSettings s)
            => s == null ? DefaultSkiDayReachKm : Clamp(s.SkiDayReachKm, SkiDayRules.ReachKmMin, SkiDayRules.ReachKmMax);

        /// <summary>On: an area without its own ticket asks its attraction with everything open (SkiMoneyRules.AutoTicket). Read live by
        /// SkiLiftTicketSystem and, for the hub, by SkiResortStatsSystem. Off: LiftTicketPrice.</summary>
        [SettingsUISection(TabGuests, GroupMoney)]
        public bool LiftTicketAutomatic { get; set; }

        /// <summary>Read live by SkiLiftTicketSystem (and by SkiResortStatsSystem for the hub). Its row shows only while LiftTicketAutomatic
        /// is off. 0 = tickets off. The range is 0-500, step 5
        /// (SkiMoneyRules.TicketPriceMax / TicketPriceStep). The default is SkiMoneyRules.TicketPriceDefault. unit "money" =
        /// Game.UI.Unit.kMoney (Game.UI/Unit.cs:49, 1.6.0f1 and 1.6.2f1). Use "integer" instead if the Options row renders it badly
        /// (unverified).</summary>
        [SettingsUISlider(min = 0f, max = SkiMoneyRules.TicketPriceMax, step = SkiMoneyRules.TicketPriceStep, unit = "money")]
        [SettingsUIHideByCondition(typeof(SkiResortSettings), nameof(LiftTicketIsAutomatic))]
        [SettingsUISection(TabGuests, GroupMoney)]
        public int LiftTicketPrice { get; set; }

        /// <summary>The default ticket's hide condition.</summary>
        public bool LiftTicketIsAutomatic() => LiftTicketAutomatic;

        /// <summary>What each paying ski guest also spends at the lodges (x the tier's SpendMultiplier): the arrival part with the ticket, the
        /// lunch part (SkiMoneyRules.LunchSpendPercent) at the lodge where the guest lunches. Read live by SkiLiftTicketSystem
        /// through SkiMoneyRules.ClampLodgeSpend. 0 = off. Range and default: SkiCatalog.LodgeSpend. unit "money" as LiftTicketPrice.</summary>
        [SettingsUISlider(min = 0f, max = LodgeSpendPerGuestMax, step = LodgeSpendPerGuestStep, unit = "money")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupMoney)]
        public int LodgeSpendPerGuest { get; set; }

        /// <summary>The share, in percent, of resident households that buy a season pass (rolled in the pre-season sale, or at the first
        /// ski of the season for households outside it). 0 = passes off. Read live by SkiLiftTicketSystem through
        /// SkiMoneyRules.ClampPassShare(Mod.Settings?.SeasonPassShare ?? DefaultSeasonPassShare).</summary>
        [SettingsUISlider(min = 0f, max = SkiMoneyRules.PassShareMax, step = SkiMoneyRules.PassShareStep, unit = "percentage")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupMoney)]
        public int SeasonPassShare { get; set; }

        /// <summary>What a season pass costs, in money (20-3,000, step 20), locked at the sale. 0, the default = automatic, 6 day tickets of the
        /// area (SkiMoneyRules.AutoPassPrice). Read live by SkiLiftTicketSystem through SkiMoneyRules.ClampPassSetting. Sales soften above 4 x the lift ticket (SkiMoneyRules.PassFactor).
        /// Its first value comes from the legacy SeasonPassMultiplier x the lift ticket (Mod.MigrateSettings, once).</summary>
        [SettingsUISlider(min = SkiMoneyRules.PassPriceAuto, max = SkiMoneyRules.PassPriceMax, step = SkiMoneyRules.PassPriceStep, unit = "money")]
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(NoSeasonPasses))]
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupMoney)]
        public int SeasonPassPrice { get; set; }

        /// <summary>The pass price's disable condition: a share of 0 turns the passes off.</summary>
        public bool NoSeasonPasses() => SeasonPassShare <= 0;

        /// <summary>The percentage of the people counted at a ski area with an active ski school who take a lesson that day. 0 = lessons
        /// off. Read live by SkiLiftTicketSystem through SkiMoneyRules.ClampLessonShare.</summary>
        [SettingsUISlider(min = 0f, max = SkiMoneyRules.LessonShareMax, step = SkiMoneyRules.LessonShareStep, unit = "percentage")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupMoney)]
        public int LessonShare { get; set; }

        /// <summary>On = when a ski area turns off-season, its lodges, ski school, grooming sheds, pump houses and patrol buildings are deactivated through vanilla's own Inactive option
        /// (a tenth of the upkeep, no wages), and the ones it deactivated are activated again when the area is in season (OffSeasonStaffSystem,
        /// OffSeasonRules.CloseActionOf, ServiceActionOf). A building the player deactivated or activated by hand is left alone. Read live (on when settings
        /// are not loaded). Default on.</summary>
        [SettingsUISection(TabGuests, GroupMoney)]
        public bool OffSeasonCloseLodges { get; set; }

        /// <summary>On = lodges and the ski school keep half their workplaces while their ski area has had no open run for 12 game hours,
        /// off-season or in season (OffSeasonStaffSystem, OffSeasonRules). Read live (on when settings are not loaded). Turning it off restores full staff on the
        /// next poll. Default on.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabGuests, GroupMoney)]
        public bool OffSeasonHalfStaff { get; set; }

        // ==== Mountain ====

        /// <summary>The ski area radius in km (the tether). A run binds to the nearest Welcome Sign within it when drawn (and keeps it).
        /// Lifts, lodges, schools and patrol huts link to the nearest sign within it, live, at every recompute. Float slider 2-10, step
        /// 0.5, default 5 (SkiAreaRadiusRules). Read through SkiRunOwnershipSystem.TetherMeters (SkiAreaRadiusMOf).</summary>
        [SettingsUISlider(min = SkiAreaRadiusRules.MinKm, max = SkiAreaRadiusRules.MaxKm, step = SkiAreaRadiusRules.StepKm, unit = "floatSingleFraction")]
        [SettingsUISection(TabMountain, GroupArea)]
        public float SkiAreaRadiusKm { get; set; }

        /// <summary>The radius in meters, clamped. Null settings give the default. Main thread only.</summary>
        public static float SkiAreaRadiusMOf(SkiResortSettings s)
            => SkiAreaRadiusRules.MetersOf(s == null ? SkiAreaRadiusRules.DefaultKm : s.SkiAreaRadiusKm);

        /// <summary>K: A = lodge base + K x sqrt(runs and running lifts) x variety x vertical, x the Welcome Sign's efficiency, at most
        /// 300. Read by SkiResortAttractivenessSystem as Mod.Settings?.AttractivenessScaleK ?? DefaultAttractivenessScaleK, clamped
        /// SkiResortScore.MinK..MaxK.</summary>
        [SettingsUISlider(min = 1f, max = 10f, step = 1f, unit = "integer")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabMountain, GroupArea)]
        public int AttractivenessScaleK { get; set; }

        /// <summary>Backcountry run value: what a run no complete, powered lift serves is worth, in percent of a lift-served run
        /// (default 40). Read by SkiResortAttractivenessSystem with the DefaultBackcountryValuePercent fallback.</summary>
        [SettingsUISlider(min = 0f, max = 100f, step = 5f, unit = "percentage")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabMountain, GroupArea)]
        public int BackcountryValuePercent { get; set; }

        /// <summary>On = a run counts toward attraction by its measured snow (open at 60 %, closed below 40 %). Off = every run counts as
        /// open all year. Read by SkiSnowInjectionSystem.GetRunSnow, through SnowLineSystem.IsSnowGatingEnabled() (the one read). It
        /// returns true when settings are not loaded.</summary>
        [SettingsUISection(TabMountain, GroupSnow)]
        public bool EnableSnowGating { get; set; }

        /// <summary>The snowmaking margin: snow guns (snowmaking and night runs) work where the air on the run is at most this many degrees
        /// C above freezing. Read by SnowLineSystem.GetSnowmakingMarginC (injection, estimate, and through the mask the bill). Default 3.3
        /// (38 F). It is a float slider, step 0.1. An options file saved with the old int slider keeps its stored value, with no migration.
        /// The property keeps its old name (persisted).</summary>
        [SettingsUISlider(min = 0f, max = 6f, step = 0.1f, unit = "floatSingleFraction")]
        [SettingsUISection(TabMountain, GroupSnow)]
        public float SnowmakingBonusCelsius { get; set; }

        /// <summary>Mountain hazards (SkiHazardSystem). Off = no avalanche danger, control or closure: every trail reads the
        /// player's Close only (HZ-OFF). Read every pass through MountainHazardsOn.</summary>
        [SettingsUISection(TabMountain, GroupHazards)]
        public bool MountainHazards { get; set; }

        /// <summary>How often snow gets dangerous, in percent (the danger's multiplier, AvalancheRules.Danger). Read through
        /// HazardFrequencyPctOf.</summary>
        [SettingsUISlider(min = AvalancheRules.FrequencyMinPct, max = AvalancheRules.FrequencyMaxPct, step = 25f, unit = "percentage")]
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(NoMountainHazards))]
        [SettingsUISection(TabMountain, GroupHazards)]
        public int HazardFrequencyPct { get; set; }

        /// <summary>Avalanche slides (SkiHazardSystem.Slide): out of patrol coverage a dangerous trail can slide, size 1 to 5
        /// (AvalancheSizeRules). The debris closes the trails it reaches for a while; from size 2 on also the lifts that cross it, from size 3
        /// on it destroys buildings of the resort in its path (vanilla Destruction; nothing else, HazardSlideRules.FateOf). Only with the
        /// city's Natural disasters on (CityConfigurationSystem.naturalDisasters) and "Mountain hazards" on. Default on. Read through
        /// AvalanchesOn.</summary>
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(NoMountainHazards))]
        [SettingsUISection(TabMountain, GroupHazards)]
        public bool Avalanches { get; set; }

        /// <summary>"Avalanches can injure people". On: a rare slide in lift hours on an open trail out of patrol coverage
        /// can hurt up to 2 skiers on its runout; the custody core brings them to the patrol building or the base station and vanilla's
        /// ambulance takes them to a hospital (HazardWorldRules). Off: no daytime slide at all, and a slide spares a building with people
        /// inside (SkiHazardSystem.Slide WithPeople). Needs "Avalanches". Default on. Read through
        /// AvalancheInjuriesOn.</summary>
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(NoAvalanches))]
        [SettingsUISection(TabMountain, GroupHazards)]
        public bool AvalancheInjuries { get; set; }

        /// <summary>"Avalanches across the whole map": slides outside the ski areas (SkiMapSlideSystem) on the avalanche paths of the whole terrain,
        /// which the game's Disaster Control view shows (SkiAvalancheMapSystem). Off: no slides, no scan, no memory, no cost. Needs "Mountain hazards" and "Avalanches". Default off, in old
        /// cities too. Read through AvalanchesWholeMapOn.</summary>
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(NoAvalanches))]
        [SettingsUISection(TabMountain, GroupHazards)]
        public bool AvalanchesWholeMap { get; set; }

        /// <summary>Storm holds (SkiHazardSystem.Storm): in a storm the lifts high on the mountain stop, chairs first, the tram
        /// last, and start again after (a Close lift: run until empty, then hold). Needs "Mountain hazards" on. Default on. Read through
        /// StormHoldsOn.</summary>
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(NoMountainHazards))]
        [SettingsUIAdvanced]
        [SettingsUISection(TabMountain, GroupHazards)]
        public bool StormHolds { get; set; }

        /// <summary>The disable conditions of the rows that need "Mountain hazards", or that and "Avalanches" (methods with no parameters
        /// returning bool). A gray row keeps its value.</summary>
        public bool NoMountainHazards() => !MountainHazards;
        public bool NoAvalanches() => !MountainHazards || !Avalanches;

        /// <summary>Null-tolerant read (Mod.Settings is null before OnLoad and after OnDispose). Main thread only.</summary>
        public static bool MountainHazardsOn => Mod.Settings?.MountainHazards ?? DefaultMountainHazards;

        /// <summary>Null-tolerant read of "Storm holds". Main thread only.</summary>
        public static bool StormHoldsOn => Mod.Settings?.StormHolds ?? DefaultStormHolds;

        /// <summary>Null-tolerant read of "Avalanches". Main thread only.</summary>
        public static bool AvalanchesOn => Mod.Settings?.Avalanches ?? DefaultAvalanches;

        /// <summary>Null-tolerant read of "Avalanches can injure people". Main thread only.</summary>
        public static bool AvalancheInjuriesOn => Mod.Settings?.AvalancheInjuries ?? DefaultAvalancheInjuries;

        /// <summary>"Avalanches across the whole map" with the two options it needs. Null-tolerant. Main thread only.</summary>
        public static bool AvalanchesWholeMapOn => (Mod.Settings?.AvalanchesWholeMap ?? DefaultAvalanchesWholeMap) && MountainHazardsOn && AvalanchesOn;

        /// <summary>Clamped read. Null settings give the default. Main thread only.</summary>
        public static int HazardFrequencyPctOf(SkiResortSettings s)
            => s == null ? DefaultHazardFrequencyPct : AvalancheRules.ClampFrequency(s.HazardFrequencyPct);

        // ==== Appearance: look only. Snow, ratings and money never read these rows. Read live, so a change shows at once ====

        /// <summary>Look only: the snow ribbon on each trail (TrailRibbonSystem, read every frame). Off hides every ribbon within a
        /// frame. Snow, rating and upkeep never read it.</summary>
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool ShowTrailRibbons { get; set; }

        /// <summary>Look only: every sign the mod stands (TrailSignSystem: the signposts, bottom boards, difficulty markers
        /// and edge poles, the junction gantries and the lift-base status boards). Read every frame by TrailSignSystem. Off removes
        /// every standing sign (spread over frames, MaxDeletesPerFrame); on stands them again from the trails. The signs are never saved,
        /// so the option only decides what stands this session. Snow, rating, upkeep and the hub never read it.</summary>
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool ShowTrailSigns { get; set; }

        /// <summary>Write each ski run's name flat on the ground at the run's center, in the piste-map color of its difficulty, while the
        /// camera is at piste-map distance (SkiRunLabelSystem). Read live every frame. Default on.</summary>
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool ShowRunNamesOnTheHill { get; set; }

        /// <summary>Look only: the trail number before the trail's name in the hub's trail rows and the Plan labels ("12 Falcon
        /// Plunge"). The numbers themselves are saved per trail either way. European signs (the blade text "12 Name", later the discs and
        /// trailhead plates) and the numbered discs of the trail map pictures keep it, whatever this says; North American blades never carry it. Read when the hub writes its rows.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool ShowTrailNumbers { get; set; }

        /// <summary>How many snow guns and light masts stand along trail edges, percent of the kind spacings
        /// (TrailPropRules.SpacingFor: 200 = twice as many, 25 = a quarter). Read by SkiRunPropSystem's trail walk; a change re-places every
        /// trail's props after the settle. Look only: snow and the bill read the trail's Snowmaking / Lights flags, never the count.</summary>
        [SettingsUISlider(min = TrailPropDensityMinPct, max = TrailPropDensityMaxPct, step = 25f, unit = "percentage")]
        [SettingsUISection(TabAppearance, GroupLook)]
        public int TrailPropDensityPct { get; set; }

        /// <summary>Look only: one snow groomer drives each bound cat track while it is open (SkiGroomerSystem, read every frame). Off stops and removes
        /// them within a frame. Snow, rating and upkeep never read it.</summary>
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool Groomers { get; set; }

        /// <summary>Look only: snow guns show a vapor plume while their run's guns are running (SnowGunPlumeRules). Read every pass (64 sim
        /// frames) by SkiSnowGunPlumeSystem only. Off cuts every plume within one pass. Snow, upkeep and the guns' own start / stop never
        /// read it.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool SnowGunPlumes { get; set; }

        /// <summary>The carrier grip round. On: each split carrier's grip pitches with the rope and its body (chair or cabin) swings in the
        /// wind (CarrierPose). Off: the grip keeps the level yaw-only pose and the body hangs rigid (nothing else changes). Lift types
        /// whose grip prefab is not in the game are rigid either way. Read live by ChairPinSystem and TramShuttleSystem (one read per
        /// pass).</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabAppearance, GroupLook)]
        public bool AnimatedLiftCarriers { get; set; }

        /// <summary>The thickness of SkiRunOutlineSystem's overlay (line width and corner-dot diameter 0.3 x this many meters). The overlay
        /// is on the run areas the game outlines while the area tool or the bulldozer works on them. 0 = none (the game's thin outline
        /// only). Read every frame. Snapping and the corner rule stay the game's (0.75 m / 0.375 m for a Surface area, AreaUtils.cs:55-58,
        /// :410-421).</summary>
        [SettingsUISlider(min = 0f, max = 16f, step = 1f, unit = "integer")]
        [SettingsUIAdvanced]
        [SettingsUIHideByCondition(typeof(SkiResortSettings), nameof(RunOutlineHidden))]
        [SettingsUISection(TabAppearance, GroupLook)]
        public int RunOutlineSize { get; set; }

        /// <summary>The run outline's hide condition: no run of version 1.0 in the city. The stored value stays.</summary>
        public bool RunOutlineHidden() => !ResortPresence.Unknown && ResortPresence.Runs == 0;

        // ==== Building ====

        /// <summary>The Resort Planner tool (code name Quick runs). Outline a region. The planner proposes runs, cat tracks
        /// and lifts. Enter builds them. On by default (older settings files were saved with the default off). Off = the
        /// tool cannot open, its key is inert and the hub button is grayed with the reason. Read live by QuickRunsToolSystem.OptionOn.
        /// The settings file stores a diff against the defaults it was saved with (Colossal SettingAsset.cs:184, DiffWithForceSave). A player
        /// who never turned it on has no stored value and gets the new default (on). A stored true stays on. A false written while off was
        /// the default is not in the file, so it also turns on (UNVERIFIED: DiffUtility is not decompiled; the force-save of keys read from
        /// the file may keep it).</summary>
        [SettingsUISection(TabBuilding, GroupTools)]
        public bool QuickRunsEnabled { get; set; }

        /// <summary>While the trail tool is active or the object tool places the Ski Area Welcome Sign, draw the winter
        /// snow line and a fainter snowmaking line on the terrain, with one tooltip line (SkiSnowLineOverlaySystem +
        /// SkiSnowLineTooltipSystem). The winter snow line is where the mean December-February climate temperature, lapsed with elevation,
        /// crosses 0 C. Read live every frame. Default on.</summary>
        [SettingsUISection(TabBuilding, GroupTools)]
        public bool ShowSnowLineWhilePlacing { get; set; }

        /// <summary>Draw the ski area radius (SkiAreaRadiusKm) as a ring on the ground: around the cursor while a Welcome Sign is placed,
        /// around a selected sign, and around every sign while a sign, run, lift or resort building is placed (SkiAreaRingOverlaySystem).
        /// Read live every frame. Default on.</summary>
        [SettingsUISection(TabBuilding, GroupTools)]
        public bool ShowSkiAreaRadius { get; set; }

        /// <summary>Station alignment aid (guide line and offset readout while a station is placed or nudged) and the bulldozer warning
        /// on a lift (SkiStationAlignSystem + SkiLiftTooltipSystem), and the base stations' LV stub marker (StationLvMarkerSystem). Read live
        /// every frame by those systems.</summary>
        [SettingsUISection(TabBuilding, GroupTools)]
        public bool LiftBuildAids { get; set; }

        /// <summary>LiftTowerFitSystem fits every new or changed lift line once its edits settle (tower heights through the node
        /// elevation, tower positions along a straight line) so the carriers keep their floor over the ground. Off = the lines stay as
        /// the engine split them (the diagnostic still logs the plan). Read live by LiftTowerFitSystem.</summary>
        [SettingsUIAdvanced]
        [SettingsUISection(TabBuilding, GroupTools)]
        public bool LiftTowerPlanner { get; set; }

        /// <summary>The steepest slope a graded cat track may climb, degrees (3-14, step 0.5, default 14). The top of the range is
        /// the blue-run crux: 14 reads as exactly 25 % grade (TrailStrokeToolSystem.GradeParamsNow, DisplayUnits.CatTrackMaxGrade).</summary>
        [SettingsUISlider(min = DisplayUnits.CatTrackDegMin, max = DisplayUnits.CatTrackDegMax, step = 0.5f, unit = "angle")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabBuilding, GroupTools)]
        public float CatTrackGradeMaxDeg { get; set; }

        /// <summary>Cut side slope, meters out per meter down (1.0-3.0, default 1.5 = 1:1.5)</summary>
        [SettingsUISlider(min = 1f, max = 3f, step = 0.5f, unit = "floatSingleFraction")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabBuilding, GroupTools)]
        public float CatTrackGradeCutRun { get; set; }

        /// <summary>Fill side slope, meters out per meter up (1.0-4.0, default 2 = 1:2)</summary>
        [SettingsUISlider(min = 1f, max = 4f, step = 0.5f, unit = "floatSingleFraction")]
        [SettingsUIAdvanced]
        [SettingsUISection(TabBuilding, GroupTools)]
        public float CatTrackGradeFillRun { get; set; }

        // ==== Controls ====

        // Key bindings must stay public get+set ProxyBinding (ModSetting.cs:32-34). Defaults come from the attribute via the base
        // constructor: never assign these in SetDefaults.

        /// <summary>Opens or closes the hub (HubHotkeySystem polls the key in a loaded city). Default Ctrl+Shift+J: J is the one letter that neither
        /// the game nor an audited mod binds in any modifier family (EngineNotes/SkiResortSettings.md, Default chords).</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.J, ActToggleHub, ctrl: true, shift: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding ToggleHubBinding { get; set; }

        /// <summary>Opens or closes the trail tool (TrailStrokeToolSystem; TrailHotkeySystem polls the key in a loaded city).
        /// Default Ctrl+Shift+T. Checked against every vanilla binding (1.7.0f1
        /// resources.assets: T is only the plain camera tilt, Rotate Up, in a with-modifiers composite) and our own defaults (G, L, K,
        /// D, J, Q, Enter). Matching is by exact chord (ProxyBinding.cs:822-825), so neither clashes. Known mod risk under the strict
        /// letter rule (EngineNotes/SkiResortSettings.md, Default chords): Traffic and Toggleable Overlays use Ctrl+T, Network Tools
        /// Shift+T. The settings file keeps only changed keys, so a player who never rebound gets the new default.</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.T, ActToggleTrailTool, ctrl: true, shift: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding ToggleTrailToolBinding { get; set; }

        /// <summary>Toggles the lift-line tool (default Ctrl+Shift+L): click a station, the other station, edit the planned towers,
        /// Build. Polled by LiftLineHotkeySystem in a loaded city.</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.L, ActToggleLiftLine, ctrl: true, shift: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding ToggleLiftLineToolBinding { get; set; }

        /// <summary>Builds the line the lift-line tool is editing (default Enter). Live only while that tool is active
        /// (LiftLineHotkeySystem).</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.Enter, ActBuildLiftLine)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding BuildLiftLineBinding { get; set; }

        /// <summary>Toggles the Resort Planner tool (default Ctrl+Shift+Q). Polled by QuickRunsHotkeySystem in a loaded city. It is inert
        /// while the QuickRunsEnabled option is off. The tool scans and builds with the BuildLiftLine key (Enter).</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.Q, ActToggleQuickRuns, ctrl: true, shift: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding ToggleQuickRunsToolBinding { get; set; }

        /// <summary>Toggles the glade tool (default Ctrl+Shift+G). Polled every frame, paused or not, by SkiGladeHotkeySystem.</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.G, ActToggleGlade, ctrl: true, shift: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding ToggleGladeToolBinding { get; set; }

        /// <summary>Steps the glade tool's tree density from 1 to 8, then back to 1 (default Shift+G). The property and action name keep
        /// their older names (persisted). Forwarded only while the glade tool is active.</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.G, ActGladeNextVariant, shift: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding GladeNextVariantBinding { get; set; }

        /// <summary>Toggles the glade tool's target, run interior / tree line (default Alt+G). The property and action name keep their
        /// older names (persisted). Forwarded only while the glade tool is active.</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.G, ActGladeNextMode, alt: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding GladeNextModeBinding { get; set; }

        /// <summary>Toggles the slope overlay (ShowSlopeOverlay). No default key: the player binds one in Options. The hub chip and the
        /// ShowSlopeOverlay option are the default ways in. The attribute without a key gives an empty control path, an unbound action
        /// (SettingsUIKeyboardBindingAttribute.cs:18-20, :138; ModSetting.cs:82). Polled by SkiSlopeOverlayKeySystem in a loaded city.
        /// Why no default: the first default, Ctrl+Shift+O, never reached the game on the test machine (another program held it
        /// system-wide), and O is out under the default-chord rule (EngineNotes/SkiSlopeOverlaySystem.md, Toggle and settings).</summary>
        [SettingsUIKeyboardBinding(ActToggleSlopeOverlay)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding ToggleSlopeOverlayBinding { get; set; }

        /// <summary>Dumps diagnostics to the mod log (default Ctrl+Alt+G): the run drawing feedback while the area tool is active, the
        /// glade tool while it is active, otherwise both. It works with a run on the cursor. Polled by SkiGladeHotkeySystem independently
        /// of the glade keys, in a loaded city only.</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.G, ActDumpDiagnostics, ctrl: true, alt: true)]
        [SettingsUISection(TabSupport, GroupKeybindings)]
        public ProxyBinding DumpDiagnosticsBinding { get; set; }

        /// <summary>Measurement scaffolding for field tests, off by default and for every player. It covers the midday measurement re-arm
        /// and the measure-only ResidentAI pass in SkiDaySystem / SkiGuestCounterSystem / SkiLodgeParkingSystem (they force main-thread
        /// syncs on vanilla jobs). It also covers the .skislope capture file of the Ctrl+Alt+G dump (the only file the mod writes outside
        /// the log and its settings). The log dump needs it too. Read live by those systems.</summary>
        [SettingsUISection(TabSupport, GroupDiagnostics)]
        public bool DiagnosticMeasurements { get; set; }

        /// <summary>Copies a bug-report block to the clipboard (SkiDiagnostics: versions, machine, options changed from defaults, code mods,
        /// the log path and its error lines). A button: nothing is stored.</summary>
        [SettingsUIButton]
        [SettingsUISection(TabSupport, GroupDiagnostics)]
        public bool CopyDiagnostics
        {
            set { SkiDiagnostics.CopyToClipboard("options button"); }
        }

        /// <summary>Developer button (shown only with Measurement diagnostics on): shows one avalanche on the steepest open trail, a look only
        /// (no damage, nothing saved). The result and the reason it refused are one line in the mod log.</summary>
        [SettingsUIButton]
        [SettingsUIHideByCondition(typeof(SkiResortSettings), nameof(TestAvalancheHidden))]
        [SettingsUISection(TabSupport, GroupDiagnostics)]
        public bool ShowTestAvalanche
        {
            set { SkiHazardSystem.RequestTestAvalanche(); }
        }

        /// <summary>Null-tolerant read for the systems (Mod.Settings is null before OnLoad and after OnDispose)</summary>
        public static bool DiagnosticsOn => Mod.Settings?.DiagnosticMeasurements ?? DefaultDiagnosticMeasurements;

        /// <summary>The test avalanche button's hide condition (a method with no parameters returning bool): hidden with Measurement diagnostics off.</summary>
        public bool TestAvalancheHidden() => !DiagnosticMeasurements;

        /// <summary>Write-only button with the game's confirmation dialog (message: GetOptionWarningLocaleID,
        /// AutomaticSettings.cs:1146-1166). Same pattern as GeneralSettings.resetSettings (GeneralSettings.cs:138-146). Restores every
        /// option, the hidden ones included, and the key bindings to their defaults, then saves.</summary>
        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUISection(TabSupport, GroupReset)]
        public bool ResetToDefaults
        {
            set
            {
                SetDefaults();
                // A reset holds the money pass price already: nothing for Mod.MigrateSettings to move. Left false, the next start would
                // overwrite a pass price set after the reset with 4 x the ticket price.
                SeasonPassPriceMigrated = true;
                ColdThresholdMigrated = true;
                LodgeSpendMigrated = true;
                LiftTicketMigrated = true;
                // ResetKeyBindings regenerates the attribute defaults (SetDefaults must not) and saves. Without registered bindings, save
                // here
                if (keyBindingRegistered) ResetKeyBindings();
                else ApplyAndSave();
            }
        }

        /// <summary>Write-only button with the game's confirmation dialog: deletes every lift, station, building, run, cat track, fence and
        /// planted tree of this mod in the loaded city (SkiDeleteAllSystem). Disabled outside a loaded Game-mode city (main menu, Editor,
        /// loading). The request refuses there too. Not an option: nothing is saved.</summary>
        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUIDisableByCondition(typeof(SkiResortSettings), nameof(DeleteAllUnavailable))]
        [SettingsUISection(TabSupport, GroupReset)]
        public bool DeleteAllResortContent
        {
            set { SkiDeleteAllSystem.Request("options button"); }
        }

        /// <summary>The Delete all button's disable condition (AutomaticSettings.TryGetAction: a method with no parameters returning bool).</summary>
        public bool DeleteAllUnavailable() => SkiDeleteAllSystem.Unavailable();

        // ==== Hidden, still read: a value the player set keeps its effect. Only Reset all options puts it back ====

        /// <summary>The slope overlay. The ground within SkiSlopeOverlaySystem.RadiusM of the cursor shows each cell's slope band in the
        /// run colors (SkiSlopeOverlaySystem). Also the hub's Slope colors chip and the ToggleSlopeOverlay key; both save the settings.
        /// Default off. A settings file from 1.0.2 or older has no key and loads the default.</summary>
        [SettingsUIHidden]
        public bool ShowSlopeOverlay { get; set; }

        // The trail tool's Cat track mode (grades the corridor on Create). Read live by TrailStrokeToolSystem.GradeParamsNow (Grade.cs).
        // Values are clamped there. A change re-solves the pending pieces.

        /// <summary>Off (default) = Follow ground, the least earthwork under the grade limit. On = Constant grade, one straight ramp
        /// between the two ends. The trail dock's Even slope check writes it (setDrawRun "evenSlope").</summary>
        [SettingsUIHidden]
        public bool CatTrackGradeConstant { get; set; }

        /// <summary>On = the track follows the ground but never goes uphill between its higher and its lower end. Constant grade wins over it.
        /// The trail dock's Smooth rolls check writes it (setDrawRun "smoothRolls").</summary>
        [SettingsUIHidden]
        public bool CatTrackSmoothRolls { get; set; }

        /// <summary>The width Cat track mode starts with = the graded flat top = the trail's width, meters (8-32, default 20 =
        /// GradeParams.DefaultTopWidthM; Ctrl + wheel changes it in the mode).
        /// Renamed from CatTrackGradeWidthM (4-16, default 8) so a saved 8 does not survive the new default.</summary>
        [SettingsUISlider(min = 8f, max = 32f, step = 1f, unit = "integer")]
        [SettingsUIHidden]
        public int CatTrackWidthM { get; set; }

        /// <summary>A lesson costs this many lift tickets at the ticket price now (1.0-3.0 step 0.5). Read live through
        /// SkiMoneyRules.ClampLessonMultiplier.</summary>
        [SettingsUISlider(min = SkiMoneyRules.LessonMultiplierMin, max = SkiMoneyRules.LessonMultiplierMax, step = SkiMoneyRules.LessonMultiplierStep, unit = "floatSingleFraction")]
        [SettingsUIHidden]
        public float LessonMultiplier { get; set; }

        /// <summary>Clamped read. Null settings give the default. Main thread only.</summary>
        public static int SkiDayPowderPctOf(SkiResortSettings s)
            => s == null ? DefaultSkiDayPowderPct : Clamp(s.SkiDayPowderPct, SkiDayRules.PowderPctMin, SkiDayRules.PowderPctMax);

        /// <summary>Null-tolerant read. Main thread only.</summary>
        public static bool PowderRushOn => Mod.Settings?.PowderRush ?? DefaultPowderRush;

        /// <summary>Null-tolerant read. Main thread only.</summary>
        public static bool MorningTiltOn => Mod.Settings?.MorningTilt ?? DefaultMorningTilt;

        /// <summary>Null-tolerant read. Main thread only.</summary>
        public static bool SightseeingSkiOn => Mod.Settings?.SightseeingSki ?? DefaultSightseeingSki;

        /// <summary>The threshold, clamped. Null settings give the default. Main thread only.</summary>
        public static int ColdThresholdCOf(SkiResortSettings s)
            => s == null ? ColdTourismRules.DefaultThresholdC : ColdTourismRules.Clamp(s.ColdTourismThresholdC);

        /// <summary>Null-tolerant read for the movers</summary>
        public static bool AnimatedLiftCarriersOn => Mod.Settings?.AnimatedLiftCarriers ?? DefaultAnimatedLiftCarriers;

        // ==== Hidden, legacy: read once by Mod.MigrateSettings, or by nothing ====

        /// <summary>Legacy (1.0.4): the on / off option "Cold weather keeps no tourists away while a ski area is open". Hidden. Only
        /// Mod.MigrateSettings reads it, once, into ColdTourismThresholdC. Kept so an old options file loads. Never rename.</summary>
        [SettingsUIHidden]
        public bool ColdWeatherTourism { get; set; }

        /// <summary>1.1: true once ColdTourismThresholdC took its first value from the legacy bool (Mod.MigrateSettings). False in the
        /// defaults, so an options file written before the slider (no such key) migrates once. The Reset button sets it true. Never rename.</summary>
        [SettingsUIHidden]
        public bool ColdThresholdMigrated { get; set; }

        /// <summary>True once a lodge spend from before the smaller tier multipliers got its raise (Mod.MigrateSettings). False in the
        /// defaults, so an options file without this key migrates once. The Reset button sets it true. Never rename.</summary>
        [SettingsUIHidden]
        public bool LodgeSpendMigrated { get; set; }

        /// <summary>True once LiftTicketAutomatic took its first value from the player's default ticket (Mod.MigrateSettings). False in the
        /// defaults, so an options file without this key migrates once. The Reset button sets it true. Never rename.</summary>
        [SettingsUIHidden]
        public bool LiftTicketMigrated { get; set; }

        /// <summary>The hints the player hid on the hub's Overview, with the month each shows again (HiddenHintRules). "" = none. Saved by name:
        /// never rename.</summary>
        [SettingsUIHidden]
        public string HiddenHubHints { get; set; }

        /// <summary>Legacy (1.0.0-1.0.1): the pass price in lift tickets (2-10). Hidden since 1.0.2. Mod.MigrateSettings turns it into
        /// SeasonPassPrice once and nothing reads it after that. Kept so an old options file loads. Never rename.</summary>
        [SettingsUIHidden]
        public int SeasonPassMultiplier { get; set; }

        /// <summary>1.0.2: true once SeasonPassPrice took its first value from the legacy multiplier (Mod.MigrateSettings). False in the
        /// defaults, so an options file written before 1.0.2 (no such key) migrates once. The Reset button sets it true (nothing to move). Never rename.</summary>
        [SettingsUIHidden]
        public bool SeasonPassPriceMigrated { get; set; }

        /// <summary>Legacy (1.0.0): the cat track's steepest grade in percent. Hidden (slopes show in degrees). Mod.OnLoad moves
        /// a changed value into CatTrackGradeMaxDeg once (DisplayUnits.LegacyPctToDeg) and puts this back to 25. Never rename.</summary>
        [SettingsUIHidden]
        public int CatTrackGradeMaxPct { get; set; }

        /// <summary>net48 has no Math.Clamp</summary>
        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>Moves on every Apply: an Options page edit and a hub edit that writes an Options value (both go through ApplyAndSave).
        /// The stats' paused heartbeat reads it.</summary>
        internal static int AppliedCount { get; private set; }

        public override void Apply()
        {
            base.Apply();
            AppliedCount++;
        }

        public override void SetDefaults()
        {
            SkiAreaRadiusKm = SkiAreaRadiusRules.DefaultKm;
            AttractivenessScaleK = DefaultAttractivenessScaleK;
            ResortTourismBonusPct = TourismBonusRules.CapDefaultPct;
            ColdWeatherTourism = true;
            ColdTourismThresholdC = ColdTourismRules.DefaultThresholdC;
            ColdThresholdMigrated = false;
            BackcountryValuePercent = DefaultBackcountryValuePercent;
            LiftTicketAutomatic = true;
            LiftTicketPrice = SkiMoneyRules.TicketPriceDefault;
            LiftTicketMigrated = false;
            LodgeSpendPerGuest = DefaultLodgeSpendPerGuest;
            LodgeSpendMigrated = false;
            HiddenHubHints = "";
            SeasonPassShare = DefaultSeasonPassShare;
            SeasonPassMultiplier = DefaultSeasonPassMultiplier;
            SeasonPassPrice = DefaultSeasonPassPrice;
            SeasonPassPriceMigrated = false;
            LessonShare = DefaultLessonShare;
            LessonMultiplier = DefaultLessonMultiplier;
            OffSeasonHalfStaff = OffSeasonRules.DefaultEnabled;
            OffSeasonCloseLodges = OffSeasonRules.DefaultCloseLodges;
            SkiDayLocalsPct = DefaultSkiDayLocalsPct;
            SkiDayTouristsPct = DefaultSkiDayTouristsPct;
            SkiDayReachKm = DefaultSkiDayReachKm;
            SkiDayPowderPct = DefaultSkiDayPowderPct;
            LunchBreak = DefaultLunchBreak;
            PowderRush = DefaultPowderRush;
            MorningTilt = DefaultMorningTilt;
            SightseeingSki = DefaultSightseeingSki;
            MountainHazards = DefaultMountainHazards;
            HazardFrequencyPct = DefaultHazardFrequencyPct;
            Avalanches = DefaultAvalanches;
            AvalancheInjuries = DefaultAvalancheInjuries;
            AvalanchesWholeMap = DefaultAvalanchesWholeMap;
            StormHolds = DefaultStormHolds;
            EnableSnowGating = DefaultEnableSnowGating;
            SnowmakingBonusCelsius = DefaultSnowmakingBonusCelsius;
            ShowSnowLineWhilePlacing = true;
            ShowSkiAreaRadius = true;
            ShowSlopeOverlay = false;
            ShowRunNamesOnTheHill = true;
            RunOutlineSize = DefaultRunOutlineSize;
            SnowGunPlumes = DefaultSnowGunPlumes;
            Groomers = DefaultGroomers;
            ShowTrailRibbons = DefaultShowTrailRibbons;
            ShowTrailSigns = DefaultShowTrailSigns;
            ShowTrailNumbers = DefaultShowTrailNumbers;
            TrailPropDensityPct = DefaultTrailPropDensityPct;
            CatTrackGradeMaxPct = DisplayUnits.LegacyCatTrackPctDefault;
            CatTrackGradeMaxDeg = DisplayUnits.CatTrackDegMax;
            RunGradeScheme = GradeSchemeOption.Auto;
            UnitLengths = UnitOption.Auto;
            UnitWeather = UnitOption.Auto;
            SlopeUnit = SlopeOption.Degrees;
            CatTrackWidthM = 20;
            CatTrackGradeCutRun = 1.5f;
            CatTrackGradeFillRun = 2f;
            CatTrackGradeConstant = false;
            CatTrackSmoothRolls = false;
            QuickRunsEnabled = DefaultQuickRunsEnabled;
            ShowHubButton = true;
            HubAnimations = true;
            OpenHubOnSignSelect = true;
            SkiAreaChirps = DefaultSkiAreaChirps;
            LiftBuildAids = true;
            LiftTowerPlanner = true;
            AnimatedLiftCarriers = DefaultAnimatedLiftCarriers;
            DiagnosticMeasurements = DefaultDiagnosticMeasurements;
            // Key bindings are deliberately absent: the base constructor generated them (ModSetting.cs:43, 56-64) before this runs
        }
    }
}
