// English strings for the options UI. Registered in Mod.OnLoad via
// GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(settings)). Plain characters only (°, &, %).
// Additional languages: add further IDictionarySource implementations and AddSource them with the matching locale id.
// Engine notes: EngineNotes/Settings.LocaleEN.md

using System.Collections.Generic;
using Colossal;
using SkiResortMod.Systems;

namespace SkiResortMod.Settings
{
    public sealed class LocaleEN : IDictionarySource
    {
        private readonly SkiResortSettings m_Setting;

        public LocaleEN(SkiResortSettings setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Modular Ski Resort" },

                // Tabs and groups, in page order. A hidden option has no text (tests/ResortBatch SettingsPageTests).
                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.TabGeneral), "General" },
                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.TabGuests), "Guests" },
                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.TabMountain), "Mountain" },
                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.TabAppearance), "Appearance" },
                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.TabBuilding), "Building" },
                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.TabSupport), "Controls" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupHub), "Ski Resort hub" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupUnits), "Units" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupGuests), "Guests" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupMoney), "Money" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupArea), "Ski area" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupSnow), "Snow" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupHazards), "Mountain hazards" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupLook), "Look only" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupTools), "Tools and guides" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupKeybindings), "Key bindings" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupDiagnostics), "Diagnostics" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupReset), "Reset" },

                // --- General ---
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowHubButton)),
                    "Show the Ski Resort button (top left)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowHubButton)),
                    "Shows a Ski Resort button at the top left. The hub is also always in the Universal Mod Panel. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.HubAnimations)),
                    "Animations in the hub"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.HubAnimations)),
                    "Numbers count up, signs turn over and pages slide in. Off: every change shows at once. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.OpenHubOnSignSelect)),
                    "Open the hub when a Welcome Sign is selected"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.OpenHubOnSignSelect)),
                    "Selecting a Ski Area Welcome Sign opens the hub beside its panel. It never closes the hub. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiAreaChirps)),
                    "Chirps from ski areas"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiAreaChirps)),
                    "Mountain Report, Ski Patrol and locals post in Chirper about opening days, powder days, records, new lifts, " +
                    "lifts without power and avalanches. At most three posts a day. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.RunGradeScheme)),
                    "Trail grading"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.RunGradeScheme)),
                    "How trail difficulty is named and marked. North American: green circle, blue square, black diamond, double " +
                    "black diamond. European: green, blue, red and black pistes, and ski routes. Auto follows the city's map theme. " +
                    "Ratings stay the same."
                },
                { m_Setting.GetEnumValueLocaleID(GradeSchemeOption.Auto), "Auto (city theme)" },
                { m_Setting.GetEnumValueLocaleID(GradeSchemeOption.NorthAmerican), "North American" },
                { m_Setting.GetEnumValueLocaleID(GradeSchemeOption.European), "European" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.UnitLengths)),
                    "Lengths and elevation"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.UnitLengths)),
                    "Metric: m, km, ha, m³ and m/s. Imperial: ft, yd, mi, acres, yd³ and ft/min. Auto follows the game's unit " +
                    "system. Only the ski resort's own text changes."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.UnitWeather)),
                    "Temperature and snow depth"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.UnitWeather)),
                    "Metric: °C and cm. Imperial: °F and inches. Auto follows the game's temperature unit and unit system. Only the " +
                    "ski resort's own text changes."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SlopeUnit)),
                    "Slopes"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SlopeUnit)),
                    "Degrees: the angle from level. Percent: the grade, rise over run. A 25% grade is 14°. Ratings stay the same."
                },
                { m_Setting.GetEnumValueLocaleID(UnitOption.Auto), "Auto (game setting)" },
                { m_Setting.GetEnumValueLocaleID(UnitOption.Metric), "Metric" },
                { m_Setting.GetEnumValueLocaleID(UnitOption.Imperial), "Imperial" },
                { m_Setting.GetEnumValueLocaleID(SlopeOption.Degrees), "Degrees" },
                { m_Setting.GetEnumValueLocaleID(SlopeOption.Percent), "Percent grade" },

                // --- Guests ---
                // No claim that a lower price brings more guests: at or below 40 plus the best lodge's tolerance the price factor is 1 (SkiDayRules)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayLocalsPct)),
                    "Locals who ski"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayLocalsPct)),
                    "How strongly ski areas draw residents out for a ski day. This is not a share of the population. Attraction, " +
                    "fresh snow, ticket price and distance change the result. A high value changes little at a strong resort. 0 " +
                    "turns ski days off for residents. Default 25%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayTouristsPct)),
                    "Tourists who ski"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayTouristsPct)),
                    "The same for hotel guests. 0 turns ski days off for tourists. Default 50%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayReachKm)),
                    "Longest ski-day trip (km)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayReachKm)),
                    "Nobody farther than this from a lodge, in a straight line, goes skiing there. Fewer come the farther they live. " +
                    "Default 7 km (4.3 mi)."
                },
                // Numbers are TourismBonusRules' (ResortBatch TB-1 holds them)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ResortTourismBonusPct)),
                    "Resort tourism bonus"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ResortTourismBonusPct)),
                    "The most that the lifts and lodges of all your ski areas together add to the city's Tourist Appeal. Resort stars add up to 5% " +
                    "on top. Both are smaller while trails are closed. It brings tourists to the city, not skiers to the slopes. 0 turns it off. Default 10%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LunchBreak)),
                    "Lunch break"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LunchBreak)),
                    "Around midday, some skiers stop for lunch in a lodge near a lift station, then ski on. Seats limit how many eat " +
                    "at once. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayPowderPct)),
                    "Powder pull"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayPowderPct)),
                    "How much a fresh-snow day adds. At 100%, a full powder day doubles the residents who go. At 0%, only the " +
                    "Powder-day rush adds skiers. Default 100%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.PowderRush)),
                    "Powder-day rush"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.PowderRush)),
                    "On a powder day, more skiers come in the early morning for the fresh snow. Lift lines grow."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.MorningTilt)),
                    "Early skiers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.MorningTilt)),
                    "Residents decide on a ski day mostly in the early morning, as at a real ski area. Fewer decide after late morning. " +
                    "The number of skiers a day stays about the same."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SightseeingSki)),
                    "Sightseeing tourists ski"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SightseeingSki)),
                    "Tourists on a sightseeing trip to a lodge go skiing when they arrive during lift hours. They ride the lifts for a few hours, " +
                    "then return to the lodge and continue their trip. Off: they only visit the lodge."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ColdTourismThresholdC)),
                    "Cold tourism threshold (°C)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ColdTourismThresholdC)),
                    "The game normally sends fewer new tourists when it is colder than -10 °C (14 °F), up to 30% fewer at 10 °C colder. " +
                    "While at least one ski area has an open trail, this cut starts only below the temperature set here. -10 °C is the " +
                    "game's own rule. Hot weather still keeps tourists away as before. Default -30 °C (-22 °F)."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftTicketAutomatic)),
                    "Automatic lift ticket price"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftTicketAutomatic)),
                    "A ski area with no price of its own asks ¢1 per point of attraction with everything open, at least ¢100. " +
                    "Its season pass price follows the ticket. The hub's Finances view sets a price for one ski area. Turn this " +
                    "off to set one default price for all others. Default on."
                },
                // "About 30% fewer at 100, 80% fewer at 200" = 1 - PriceFactor. 40 is SkiDayRules' price edge at a worth of 1
                // (HubRulesTests H17 holds them). The gate (Welcome Sign working, an open run) and the household with no money are in the hub's ticket notes.
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftTicketPrice)),
                    "Default lift ticket price"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftTicketPrice)),
                    "What each guest pays on arrival where a ski area has no price of its own. Above ¢40 fewer guests choose a ski " +
                    "day: about 30% fewer at ¢100, 80% fewer at ¢200. With a Chalet Lodge this starts at ¢60, with a Swanky Summit " +
                    "or Grand Lodge at ¢80. From an attraction of 100 up, guests accept higher prices, the highest at 300. 0 turns " +
                    "tickets off in these areas. Default 100."
                },
                // Multipliers: SkiCatalog.LodgeDef.SpendMultiplier
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LodgeSpendPerGuest)),
                    "Lodge spend per guest"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LodgeSpendPerGuest)),
                    "What each paying guest also spends at the lodges when the ticket is ¢100. Guests spend a little more at a " +
                    "higher ticket price and less at a lower one. Bigger lodges earn more. 0 turns it off. Default 80."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SeasonPassShare)),
                    "Season pass share"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SeasonPassShare)),
                    "The share of resident households that buy a season pass before the winter. Holders ski without a day ticket and " +
                    "come more often. The same share sets how many tourist groups come on a multi-day pass. 0 turns passes off. " +
                    "Default 50%."
                },
                // The early price of every area on the default plan (+15 % from October, on sale August to November on a December winter). A change applies
                // from the next season once a season's first pass is sold (SkiPassPlanRules season lock).
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SeasonPassPrice)),
                    "Default season pass price (0 = automatic)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SeasonPassPrice)),
                    "The early price of a season pass where a ski area has no pass plan of its own. At 0 it is automatic: 6 day tickets " +
                    "of the ski area, ¢1,200 at most. Above 4 times the ticket price fewer households buy one, about 50% fewer at 8 " +
                    "times. Once a season's first pass is sold, a change applies from the next season. Default 0."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LessonShare)),
                    "Lesson share"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LessonShare)),
                    "The share of skiers who take a lesson at a ski area with a working ski school. Residents who take lessons ski " +
                    "harder trails over the seasons. 0 turns lessons off. Default 30%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.OffSeasonCloseLodges)),
                    "Close buildings off-season"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.OffSeasonCloseLodges)),
                    "When the season of a ski area is over, its lodges, ski school, grooming sheds, pump houses and patrol " +
                    "buildings close. They cost a tenth of their upkeep and pay no wages. They open again by themselves. A " +
                    "lodge that serves a tram stays open. A building you switch on or off yourself stays that way. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.OffSeasonHalfStaff)),
                    "Half staff with no open trail"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.OffSeasonHalfStaff)),
                    "After half a day with no open trail in a ski area, its lodges and ski school keep half their staff. They pay " +
                    "half the wages, also in winter. All staff return an hour after a trail opens. Upkeep stays. A deactivated lodge " +
                    "costs a tenth of its upkeep and no wages. Default on."
                },

                // --- Mountain ---
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiAreaRadiusKm)),
                    "Ski area radius (km)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiAreaRadiusKm)),
                    "How far a ski area reaches from its Welcome Sign, in a straight line. Lifts and buildings belong to the nearest " +
                    "sign within this distance and follow a change at once. A trail keeps the sign it got when you drew it. Default " +
                    "5 km (3.1 mi)."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AttractivenessScaleK)),
                    "Attraction strength"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AttractivenessScaleK)),
                    "How much trails and lifts add to a ski area's attraction score. The score is at most 300. Default 4: a small " +
                    "ski area scores about 50 in winter, a medium one 95, a large one 160."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.BackcountryValuePercent)),
                    "Backcountry trail value"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.BackcountryValuePercent)),
                    "What a trail that no running lift serves is worth, as a percentage of a lift-served " +
                    "trail. A trail is lift-served when a complete, powered lift reaches its top. Default 40%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.EnableSnowGating)),
                    "Trails need snow to open"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.EnableSnowGating)),
                    "A trail opens when 60% of it has 50 cm (20 in) of snow. It stays open while 40% has 16 cm (6 in). Off: every " +
                    "trail counts as open all year, for maps without winter. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SnowmakingBonusCelsius)),
                    "Snowmaking margin (°C)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SnowmakingBonusCelsius)),
                    "At night, snow guns run where the air on the trail is at most this many degrees above freezing. By day they run " +
                    "only at or below freezing. They need a pump house. A higher value means a longer season. Default 3.3 °C (6 °F)."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.MountainHazards)),
                    "Mountain hazards"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.MountainHazards)),
                    "The main switch for avalanche danger, avalanches and storm holds. After heavy snowfall, steep trails close " +
                    "unless ski patrol covers them. Covered trails can open late. Off: nothing closes for danger or storms. Default " +
                    "on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.HazardFrequencyPct)),
                    "Hazard frequency"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.HazardFrequencyPct)),
                    "Higher values raise the avalanche danger and add storm hours. Lower values reduce both. Default 100%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.Avalanches)),
                    "Avalanches"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.Avalanches)),
                    "An avalanche can start on a dangerous trail out of patrol coverage. It runs down the slope and closes the " +
                    "trails it reaches. Most are small and cleared within hours. A larger one also closes the lifts it crosses and " +
                    "slows traffic on a road until a road crew clears it. A large one is rare. It can destroy up to 5 of the " +
                    "resort's buildings, and people inside can die. It leaves houses and other city buildings standing. " +
                    "Needs the city's Natural disasters setting on. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AvalancheInjuries)),
                    "Avalanches can injure people"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AvalancheInjuries)),
                    "A rare avalanche can come down an open trail out of patrol coverage during lift hours. It can hurt up to 2 " +
                    "skiers in its path, and injured people can die. Off: no avalanches during lift hours, and buildings with people " +
                    "inside stay standing. Avalanches at dawn still come down. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AvalanchesWholeMap)),
                    "Avalanches across the whole map"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AvalanchesWholeMap)),
                    "Avalanches also come down steep slopes outside your ski areas. A snowy winter brings one or two, plus a few " +
                    "small ones that reach nothing. They can destroy or damage buildings of every kind, and people can die. Their " +
                    "debris slows roads and tracks until it is cleared. An Early Disaster Warning System warns people before a " +
                    "slide. The game's Disaster Control view shows the slopes outside your ski areas where an avalanche can reach a building, a road or a track. " +
                    "The color is the largest avalanche that can arrive there: yellow is small, red is large, purple is very large. " +
                    "Needs the city's Natural disasters setting on. Default off."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.StormHolds)),
                    "Storm holds"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.StormHolds)),
                    "Lifts high on the mountain stop during storms and start again after. Default on."
                },

                // --- Appearance ---
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTrailRibbons)),
                    "Snow on trails"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTrailRibbons)),
                    "Each trail shows its snow: corduroy where it is groomed, packed snow elsewhere, a glaze where it is icy, and " +
                    "gaps where it is bare. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTrailSigns)),
                    "Trail signs"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTrailSigns)),
                    "Signposts, boards, difficulty markers and edge poles along the trails, the sign gantries at trail junctions and " +
                    "the status board at each lift. Off removes them all, on puts them back. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowRunNamesOnTheHill)),
                    "Show trail names on the hill"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowRunNamesOnTheHill)),
                    "Each trail's name lies on the ground in its difficulty color, seen from piste-map distance. With the hub open " +
                    "every name shows. With the hub closed, only trails with snow show theirs. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTrailNumbers)),
                    "Trail numbers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTrailNumbers)),
                    "Shows each trail's number before its name in the hub and on the trail map, as in 12 Falcon Plunge. Signs do not " +
                    "change: European signs show the number, North American signs do not. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.TrailPropDensityPct)),
                    "Guns and lights along trails"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.TrailPropDensityPct)),
                    "How many snow guns and light masts stand along the edges of trails with snowmaking or lights. 200% stands twice " +
                    "as many, 25% a quarter. Snowmaking, lights and upkeep stay the same. Default 100%."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.Groomers)),
                    "Show snow groomers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.Groomers)),
                    "Snow groomers stand at the grooming shed by day and drive the trails at night. Off hides them all. Trails are " +
                    "groomed either way. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SnowGunPlumes)),
                    "Snow-gun plumes"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SnowGunPlumes)),
                    "Snow guns show a plume while they run. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AnimatedLiftCarriers)),
                    "Animated lift carriers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AnimatedLiftCarriers)),
                    "Grips follow the slope of the rope, and chairs and cabins swing in the wind. Off: they hang level and still. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.RunOutlineSize)),
                    "Outline width of 1.0 runs"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.RunOutlineSize)),
                    "Outline width of runs from version 1.0 that are not yet converted to trails. They show under the bulldozer. " +
                    "Each step adds 0.3 m (1 ft). 0 keeps the game's thin outline. Default 8: 2.4 m (8 ft)."
                },

                // --- Building ---
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.QuickRunsEnabled)),
                    "Resort Planner"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.QuickRunsEnabled)),
                    "Outline a mountainside and the planner proposes lifts, cat tracks and linked trails. You change the plan, then " +
                    "it builds them. Off: the tool cannot open. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowSnowLineWhilePlacing)),
                    "Show the winter snow line while placing"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowSnowLineWhilePlacing)),
                    "Two lines show on the terrain while you draw a trail or place a Welcome Sign. One is the average winter snow " +
                    "line. The fainter one below it is where snow guns start to work. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowSkiAreaRadius)),
                    "Show the ski area radius"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowSkiAreaRadius)),
                    "A ring shows how far a ski area reaches. You see it around a sign you place or select, and around every sign " +
                    "while you place a trail, lift or resort building. A blue ring shows the parking radius of an A-frame, Chalet or " +
                    "Grand lodge you place or select. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftBuildAids)),
                    "Lift building aids"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftBuildAids)),
                    "A guide line and the distance show while you place a station. A selected lift shows its planned towers. A ring " +
                    "marks where a base station takes a wire, orange while neither a wire nor a road feeds it. The bulldozer warns what a click removes. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftTowerPlanner)),
                    "Plan lift towers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftTowerPlanner)),
                    "After you draw or change a lift line, the mod raises its towers and moves them along the line. Chairs and " +
                    "cabins then stay at least 3 m (10 ft) above the ground (trams 5 m, 16 ft). Off: the towers stay where the game " +
                    "puts them. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackGradeMaxDeg)),
                    "Cat track: max slope"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackGradeMaxDeg)),
                    "The steepest a cat track may climb, in degrees. A track that cannot stay under it turns red and asks for " +
                    "more length (a switchback). Default 14°."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackGradeCutRun)),
                    "Cat track: cut slope (out : down)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackGradeCutRun)),
                    "How far the cut bank extends for each meter (foot) it drops, where the track cuts into the hill. " +
                    "Lower is steeper. Default 1.5: 1.5 m out per 1 m down."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackGradeFillRun)),
                    "Cat track: fill slope (out : up)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackGradeFillRun)),
                    "How far the fill bank extends for each meter (foot) it rises, where the track is built up. " +
                    "Lower is steeper. Default 2: 2 m out per 1 m up."
                },

                // --- Controls ---
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.DiagnosticMeasurements)),
                    "Measurement diagnostics"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.DiagnosticMeasurements)),
                    "For bug reports and tests. Turns on extra measurements that cost a little frame time. Leave it off for normal " +
                    "play. Default off."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CopyDiagnostics)),
                    "Copy diagnostics"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CopyDiagnostics)),
                    "Copies a short report for a bug report to the clipboard. It has the mod and game versions, your computer, the " +
                    "options you changed and the code mods loaded. It also has the latest error lines of the mod log. Your Windows " +
                    "user name is left out."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTestAvalanche)),
                    "Show a test avalanche"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTestAvalanche)),
                    "Shows one avalanche with its snow cloud on the steepest open trail. A look only: no damage and nothing is " +
                    "saved. It does not run on a trail with skiers or debris. The result is one line in the mod log."
                },
                // The confirmation dialog text (AutomaticSettings.GetConfirmationMessage) follows the description
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ResetToDefaults)),
                    "Reset all options to defaults"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ResetToDefaults)),
                    "Puts every Modular Ski Resort option and key binding back to its default. This includes the advanced options " +
                    "and those that are no longer on this page. It asks you first."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(SkiResortSettings.ResetToDefaults)),
                    "Reset all Modular Ski Resort options and key bindings to their defaults? This includes options that are not on " +
                    "this page."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.DeleteAllResortContent)),
                    "Delete all ski resort content"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.DeleteAllResortContent)),
                    "Deletes everything Modular Ski Resort placed in this city. That is lifts, stations, lodges, ski schools, " +
                    "patrol huts, grooming sheds, pump houses, ski bus depots and Welcome Signs. Trails, cat tracks, snow guns, " +
                    "lights, safety fences and season passes go too. It also deletes trees planted by the tree tool or the " +
                    "Resort Planner. Use it before you unsubscribe, then save the city. Otherwise every guest on a lift, on a trail, " +
                    "in a lift line, at lunch or on the walk to a lift is lost. Your own roads, power lines and buildings stay. Changed " +
                    "terrain and felled trees stay as they are. If one of your power lines ends at a base station, bulldoze that " +
                    "last span first. This cannot be undone: save your city first."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(SkiResortSettings.DeleteAllResortContent)),
                    "Delete every lift, station, building, trail, cat track and fence of Modular Ski Resort in this city? This " +
                    "cannot be undone."
                },

                // --- Key bindings ---
                // Every key comes from the ModSetting helpers (ModSetting.cs:303-371): option row label / description, the binding key and
                // hint key, and the map title. Which key feeds which screen: EngineNotes/Settings.LocaleEN.md
                { m_Setting.GetBindingMapLocaleID(), "Modular Ski Resort" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleGladeToolBinding)),
                    "Tree tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleGladeToolBinding)),
                    "Opens or closes the tree tool. Works in a loaded city only. Default Ctrl+Shift+G."
                },
                // The lift tool
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleLiftLineToolBinding)),
                    "Lift tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleLiftLineToolBinding)),
                    "Opens or closes the lift tool. Default Ctrl+Shift+L."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleLiftLine), "Toggle lift tool" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleLiftLine), "Lift tool" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.BuildLiftLineBinding)),
                    "Build (lift, trail and planner tools)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.BuildLiftLineBinding)),
                    "Builds what the open tool shows: the lift line, the pending trail or the plan. Default Enter."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActBuildLiftLine), "Build lift line" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActBuildLiftLine), "Build line" },
                // The Resort Planner tool (code name Quick runs)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleQuickRunsToolBinding)),
                    "Resort Planner: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleQuickRunsToolBinding)),
                    "Opens or closes the Resort Planner. Does nothing while the Resort Planner option is off. Default Ctrl+Shift+Q."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleQuickRuns), "Toggle Resort Planner" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleQuickRuns), "Resort Planner" },
                // The slope overlay
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleSlopeOverlayBinding)),
                    "Slope colors: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleSlopeOverlayBinding)),
                    "Turns the slope colors around the cursor on or off, like the hub's Slope colors button. No key by default."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleSlopeOverlay), "Toggle slope colors" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleSlopeOverlay), "Slope colors" },
                // The hub
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleHubBinding)),
                    "Hub: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleHubBinding)),
                    "Opens or closes the hub. Works with the Ski Resort button hidden too. Default Ctrl+Shift+J."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleHub), "Toggle the hub" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleHub), "Ski Resort hub" },
                // The trail tool
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleTrailToolBinding)),
                    "Trail tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleTrailToolBinding)),
                    "Opens the trail tool, then the bowl brush, then closes. Ctrl + mouse wheel sets the width or brush size. Default " +
                    "Ctrl+Shift+T."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleTrailTool), "Toggle trail tool" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleTrailTool), "Trail tool" },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleGlade), "Toggle tree tool" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleGlade), "Tree tool" },
                // The two persisted actions keep their names. Only the labels and descriptions change.
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.GladeNextVariantBinding)),
                    "Tree tool: next tree density (1-8)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.GladeNextVariantBinding)),
                    "Steps the tree density the tree tool brings a trail to. 1 clears the trail, each higher " +
                    "level holds more trees per hectare (felling or planting to reach it), and 8 is a " +
                    "thick forest. After 8 it starts again at 1. Only while the tree tool is open. Default " +
                    "Shift+G."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActGladeNextVariant), "Next tree density" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActGladeNextVariant), "Tree density" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.GladeNextModeBinding)),
                    "Tree tool: interior / tree line"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.GladeNextModeBinding)),
                    "Switches what the tree tool works on: the trees inside the trail, or the tree " +
                    "line along its outside edge. Only while the tree tool is open. Default Alt+G."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActGladeNextMode), "Interior / tree line" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActGladeNextMode), "Interior / tree line" },
                // The dump key
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.DumpDiagnosticsBinding)),
                    "Dump diagnostics"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.DumpDiagnosticsBinding)),
                    "Writes the drawing-feedback and tree-tool state to the mod log, also while a trail is on the cursor. Needs Measurement diagnostics on. Default Ctrl+Alt+G."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActDumpDiagnostics), "Dump diagnostics" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActDumpDiagnostics), "Dump" },
            };
        }

        public void Unload()
        {
        }
    }
}
