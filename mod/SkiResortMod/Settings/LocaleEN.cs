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

                { m_Setting.GetOptionTabLocaleID(SkiResortSettings.SectionMain), "Main" },

                // --- Hub ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupHub), "Ski Resort hub" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowHubButton)),
                    "Show the Ski Resort button (top left)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowHubButton)),
                    "Shows a Ski Resort button at the top left of the screen. The button opens " +
                    "the hub: your trails, the resort totals and every building tool in one place. " +
                    "The hub is also always in the Universal Mod Panel."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.OpenHubOnSignSelect)),
                    "Open the hub when a Welcome Sign is selected"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.OpenHubOnSignSelect)),
                    "Selecting a Ski Area Welcome Sign opens the Ski Resort hub beside its panel. " +
                    "It never closes the hub. The hub closes with its X or Escape."
                },
                // 1.1 T321: the ski areas' chirps (SkiChirpSystem). Its own block (the hub round touches the lines around it).
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiAreaChirps)),
                    "Chirps from ski areas"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiAreaChirps)),
                    "Mountain Report and Ski Patrol post in Chirper about opening days, powder days, record days, new lifts and " +
                    "lifts without power. Locals post when they ski their first black trail. At most three posts come each day."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.RunGradeScheme)),
                    "Trail grading"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.RunGradeScheme)),
                    "How trail difficulty is named and marked. North American: green circle, blue square, black diamond, " +
                    "double black diamond. European: green, blue, red and black pistes, and ski routes. Auto follows the city's " +
                    "map theme. Only names, markers and colors change: ratings, the score and saves stay the same."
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
                    "The units of lengths, heights, elevations, vertical drops, areas, earthwork and lift speed in the ski " +
                    "resort's text. Metric: m, km, ha, m³ and m/s. Imperial: ft, yd, mi, acres, yd³ and ft/min. Auto follows " +
                    "the game's unit system. The rest of the game keeps the game's setting."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.UnitWeather)),
                    "Weather"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.UnitWeather)),
                    "The units of temperature and snow depth in the ski resort's text. Metric: °C and cm. Imperial: °F and " +
                    "inches. Auto follows the game's temperature unit and unit system. The rest of the game keeps the " +
                    "game's setting."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SlopeUnit)),
                    "Slope"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SlopeUnit)),
                    "How the ski resort's text shows a slope. Degrees: the angle from level. Percent: the grade, rise over run. " +
                    "A 25 % grade is 14°. Ratings stay the same."
                },
                { m_Setting.GetEnumValueLocaleID(UnitOption.Auto), "Auto (game setting)" },
                { m_Setting.GetEnumValueLocaleID(UnitOption.Metric), "Metric" },
                { m_Setting.GetEnumValueLocaleID(UnitOption.Imperial), "Imperial" },
                { m_Setting.GetEnumValueLocaleID(SlopeOption.Degrees), "Degrees" },
                { m_Setting.GetEnumValueLocaleID(SlopeOption.Percent), "Percent grade" },

                // --- Balance and Snow ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupBalance), "Ski area balance" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupSnow), "Snow" },
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupHazards), "Mountain hazards" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.MountainHazards)),
                    "Mountain hazards"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.MountainHazards)),
                    "Steep trails close after heavy snowfall unless ski patrol controls them."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.HazardFrequencyPct)),
                    "Hazard frequency"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.HazardFrequencyPct)),
                    "How often snow gets dangerous. At 200 %, about twice as often. Default 100 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.Avalanches)),
                    "Avalanches"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.Avalanches)),
                    "Out of patrol coverage, a dangerous trail can slide. The slide closes the trail and the lifts that cross it for a while. Slides happen only when the city's Natural disasters setting is on. A slide can destroy up to 3 buildings in its path, including houses and other city buildings. Debris on a road slows traffic until a road crew clears it. A road in a tunnel stays free. Dense forest around the top of a trail lowers its danger."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AvalancheInjuries)),
                    "Avalanches can injure people"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AvalancheInjuries)),
                    "A rare slide can come down an open trail out of patrol coverage during lift hours. Skiers high on the trail make it more likely. It can hurt up to 2 skiers in its path. An ambulance takes them to a hospital. Injured people can die, as with any injury in the city. Off: no slides during lift hours. Needs Avalanches on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.StormHolds)),
                    "Storm holds"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.StormHolds)),
                    "Lifts high on the mountain stop during storms and start again after. Needs Mountain hazards on."
                },

                // --- Ski days ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupSkiDays), "Ski days" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayLocalsPct)),
                    "Locals who ski"
                },
                // Description: a lower price does not bring more (false at or below 40 plus the best lodge's tolerance: the price factor is 1 there, SkiDayRules)
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayLocalsPct)),
                    "How often residents spend a day out skiing. More attraction, fresh snow and a shorter trip " +
                    "bring more. A lift ticket price above ¢40 brings fewer. To raise that ticket tolerance, build a bigger lodge: ¢60 " +
                    "with a Chalet Lodge, ¢80 with a Swanky Summit or Grand Lodge. 0 turns ski days off for residents. " +
                    "Default 25 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayTouristsPct)),
                    "Tourists who ski"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayTouristsPct)),
                    "How often hotel guests spend a day out skiing, moved by the same things. 0 turns ski days " +
                    "off for tourists. Default 50 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayReachKm)),
                    "Longest ski-day trip (km)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayReachKm)),
                    "Nobody farther than this from a lodge, in a straight line, is sent skiing there. Fewer " +
                    "come the farther they live. Default 7 km (4.3 mi)."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiDayPowderPct)),
                    "Powder pull"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiDayPowderPct)),
                    "How much a fresh-snow day adds. At 100 % a full powder day doubles the residents who go. " +
                    "At 0, powder brings no extra skiers. Default 100 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LunchBreak)),
                    "Lunch break"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LunchBreak)),
                    "Around midday, some skiers stop for lunch in a lodge near a lift station, then ski on. Seats limit how many eat at once."
                },

                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.PowderRush)),
                    "Powder-day rush"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.PowderRush)),
                    "On a powder day, more skiers come in the early morning for the fresh snow. Lift lines grow."
                },

                // --- Balance and Snow, continued ---

                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SkiAreaRadiusKm)),
                    "Ski area radius (km)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SkiAreaRadiusKm)),
                    "How far a ski area reaches from its Welcome Sign, measured in a straight line, not along roads. Lifts, lodges, ski schools and patrol huts belong to the " +
                    "nearest sign within this distance. They update when this value changes, also while the game runs. A trail " +
                    "links to the nearest sign within it when you draw it and keeps that sign. Default 5 km (3.1 mi)."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AttractivenessScaleK)),
                    "Attraction scale (K)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AttractivenessScaleK)),
                    "How much a ski area's trails and lifts add to its attraction score. Score = (lodge base " +
                    "+ K × the square root of (trails and running lifts × variety × vertical)) × the Welcome " +
                    "Sign's efficiency. The score is at most 200. Default 4. In winter, with every trail open " +
                    "at full efficiency, a small ski area scores about 50. A medium one scores about 95, a " +
                    "large one about 160."
                },
                // T226 (DECISIONS 666): numbers are TourismBonusRules' (ResortBatch TB-1 holds them).
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ResortTourismBonusPct)),
                    "Resort tourism bonus"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ResortTourismBonusPct)),
                    "The most that your ski areas together add to the city's Tourist Appeal, as an airport does. A ski area with a running " +
                    "lift and a lodge adds 2 %. Each running lift adds 0.25 %. Each lodge point adds 0.25 %: Mountain Hut and A-Frame 1, " +
                    "Chalet 2, Summit and Grand 3, a merged building 2. The share of the resort that is open multiplies the total, so the " +
                    "bonus is highest in the ski season. 0 turns the bonus off. Default 10 %."
                },
                // T313: -10 °C = vanilla's AttractivenessParametersPrefab, default -30 °C = ColdTourismRules.DefaultThresholdC (ResortBatch TB-8).
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ColdTourismThresholdC)),
                    "Cold tourism threshold (°C)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ColdTourismThresholdC)),
                    "The game normally sends fewer new tourists when it is colder than -10 °C (14 °F), up to 30 % fewer at 10 °C colder. " +
                    "While at least one ski area has an open trail, this cut starts only below the temperature set here. -10 °C is the " +
                    "game's own rule. Hot weather still keeps tourists away as before. Default -30 °C (-22 °F)."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.BackcountryValuePercent)),
                    "Backcountry trail value"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.BackcountryValuePercent)),
                    "What a trail that no running lift serves is worth, as a percentage of a lift-served " +
                    "trail. A trail is lift-served when a complete, powered lift reaches its top. Default 40 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftTicketPrice)),
                    "Default lift ticket price"
                },
                // Description (1.0.2): "about 30 % fewer at 100, 80 % fewer at 200" = 1 - PriceFactor. 40 and 200 are SkiDayRules' price edge and SkiMoneyRules.TicketPriceMax
                // (HubRulesTests H17 holds them). The gate (Welcome Sign working, an open run) and the household with no money are in the hub's
                // ticket notes, not here. 1.0.3 T258: the outing line is SkiDayRules.PartyPriceFactor (1 up to 100 + tolerance, 0.5 at 200).
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftTicketPrice)),
                    "What each guest pays on arrival, at every ski area without a ticket price of its own. An area's Finances view can set one. " +
                    "Above ¢40, the ticket tolerance, fewer guests choose a ski " +
                    "day: about 30 % fewer at ¢100, 80 % fewer at ¢200. To raise ticket tolerance, build better lodges: ¢60 with a Chalet Lodge, " +
                    "¢80 with a Swanky Summit or Grand Lodge. Season pass holders come at any price. Tourist groups the game sends on outings turn " +
                    "away only above ¢100 plus that tolerance, about half at ¢200. Other visitors the game sends on its own come at any price. Income " +
                    "shows in the Economy panel under Park Fees. 0 turns lift tickets off at every area that uses this price. Default 100."
                },
                // Lodge spend per guest: "price 0 = nothing charged" is documented in the slider tip. Multipliers: SkiCatalog.LodgeDef.SpendMultiplier.
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LodgeSpendPerGuest)),
                    "Lodge spend per guest"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LodgeSpendPerGuest)),
                    "What each paying ski guest also spends at the lodge they arrive at, at a ¢100 ticket. The spend follows " +
                    "the ticket price, but slower: about 30 % less at ¢50, about 40 % more at ¢200. Bigger lodges get more: at the default, 15 at a hut or " +
                    "A-frame, 23 at a chalet and 45 at a summit or grand lodge. It comes out of " +
                    "what the household has left after the lift ticket and any lesson, so nothing is spent while lift tickets " +
                    "are off. 0 turns it off. Default 15."
                },
                // Lessons and season passes.
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LessonShare)),
                    "Lesson share"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LessonShare)),
                    "At a ski area with a working ski school, this share of the people who go skiing that day also take " +
                    "a lesson. The household pays from what it has left after the lift ticket or pass. Residents who take lessons ski harder trails over the seasons. 0 turns lessons " +
                    "off. Default 30 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LessonMultiplier)),
                    "Lesson price (× lift ticket)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LessonMultiplier)),
                    "A lesson costs this many lift tickets at the day's ticket price. Needs a lift ticket price above 0. " +
                    "Default 1.5."
                },
                // Off-season half staffing
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.OffSeasonHalfStaff)),
                    "Half staff off-season"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.OffSeasonHalfStaff)),
                    "On: after half a day with no open trail in a ski area, its lodges and ski school keep half their " +
                    "staff. They also pay half the wages. This lasts until a trail opens again. Upkeep stays. A " +
                    "deactivated lodge costs a tenth of its upkeep and no wages. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.OffSeasonCloseLodges)),
                    "Close lodges off-season"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.OffSeasonCloseLodges)),
                    "On: when a ski area turns off-season, its lodges and ski school are deactivated. A deactivated building costs a " +
                    "tenth of its upkeep and pays no wages. They open again an hour after a trail opens. A building you deactivate or " +
                    "activate yourself stays as you set it. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SeasonPassShare)),
                    "Season pass share"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SeasonPassShare)),
                    "The share of resident households that buy a season pass (the season starts 5 months before the map's winter). Each household within the " +
                    "longest ski-day trip rolls once when a ski area opens for a new season. Its chance is this share times its chance of skiing there. " +
                    "Households that moved in later, or live farther away, roll on their first visit. Holders ski free at the gate and go skiing more often. " +
                    "Tourists never buy one. 0 turns passes off. Default 50 %."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SeasonPassPrice)),
                    "Default season pass price"
                },
                // T284 (1.0.4): the default early price of every area on the default plan (+15 % from October, on sale August to November on a
                // December winter). A change applies from the next season once a season's sale started (SkiPassPlanRules season lock).
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SeasonPassPrice)),
                    "The early price of a season pass at every ski area without a pass plan of its own. An area's Finances view can set one. " +
                    "A pass costs the price of its sale. Above 4 times the lift ticket price, fewer households buy one: " +
                    "about 50 % fewer at 8 times. To sell more passes, lower the pass price. After a season's sale starts, a change applies " +
                    "from the next season. Needs a lift ticket price above 0. Default 400."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.EnableSnowGating)),
                    "Snow & season gating"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.EnableSnowGating)),
                    "On: a trail adds to its ski area's score only while snow lies on it. A trail opens when " +
                    "60 % of it has 91 cm (3 ft) of snow, and stays open while 40 % has 30 cm (1 ft). Each " +
                    "trail's snow is read from the game's snow. Until the first reading, it is estimated from " +
                    "the day's temperature. A ski area with no open trail counts as summer sightseeing. Off: every trail counts as " +
                    "open all year, for maps without winter. Trails pay upkeep only while their grooming " +
                    "or snow guns run, so on a warm map with gating off they cost no upkeep. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SnowmakingBonusCelsius)),
                    "Snowmaking margin (°C)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SnowmakingBonusCelsius)),
                    "Snow guns on trails and cat tracks work where the air on the trail is at most " +
                    "this many degrees above freezing. They work from 2 months before winter to 1 month after, until " +
                    "the trail has 91 cm (3 ft) of snow. Higher means a longer season and a bigger snowmaking bill. " +
                    "Default 3.3 °C (6 °F): guns run in air up to 3.3 °C (38 °F)."
                },
                // --- Runs (bind on draw + drawing feedback) ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupRuns), "Trails" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.EnableBindOnDraw)),
                    "Link trails the moment they are drawn"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.EnableBindOnDraw)),
                    "When enabled, a trail drawn within the ski area radius of a Welcome Sign links to that " +
                    "ski area at once. It pays its fee at that moment, also while the game is paused. " +
                    "Waiting trails link the moment a sign is placed. Disabled: trails link at the next " +
                    "periodic check, which happens only while the game is running. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowRunGradeWhileDrawing)),
                    "Show trail difficulty while drawing"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowRunGradeWhileDrawing)),
                    "When enabled, drawing or editing a ski trail shows a slope heat-map over " +
                    "the trail: gray flat, green, blue, black, red double black. A tooltip " +
                    "shows its rating, hardest unavoidable pitch, length and vertical drop. " +
                    "Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ContourLinesWhileDrawingRuns)),
                    "Contour lines while drawing trails"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ContourLinesWhileDrawingRuns)),
                    "When enabled, terrain contour lines turn on while a ski trail is selected " +
                    "in the area tool and turn off again afterward. If you already had them " +
                    "on, they stay on. Default on."
                },
                // The winter snow line while placing
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowSnowLineWhilePlacing)),
                    "Show the winter snow line while placing"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowSnowLineWhilePlacing)),
                    "When enabled, drawing a ski trail or placing a Ski Area Welcome Sign draws two lines on the terrain. One " +
                    "is the average winter snow line, where the December-February average climate reaches freezing, even in " +
                    "summer. A fainter one below it shows where snow guns start to work. The tooltip gives both heights and " +
                    "the height under the cursor. While you place a sign, it also gives the lowest and highest dry ground " +
                    "within the ski area radius. It adds the vertical above the snow line and how much ground lies above it. " +
                    "Default on."
                },
                // The slope overlay (T253)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowSlopeOverlay)),
                    "Show slope colors around the cursor"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowSlopeOverlay)),
                    "When enabled, the ground within 300 m of the cursor shows its slope in the ski trail colors. Green is under 25 %, " +
                    "blue to 40 %, black to 60 % and double black above. The European grading uses its own colors. A trail is rated by " +
                    "its steepest stretch that skiers cannot go around. A steep patch beside an easier line does not set the trail's " +
                    "color. The hub's Trails tab has a Slope colors button too. Default off."
                },
                // The ski area ring
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowSkiAreaRadius)),
                    "Show the ski area radius"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowSkiAreaRadius)),
                    "When enabled, a ring on the ground shows how far a ski area reaches (the ski area radius). It appears around " +
                    "the cursor while placing a Welcome Sign, around a selected sign, and around every sign while placing a trail or " +
                    "lift. It also appears around every sign while placing a resort building. A blue ring shows the lodge parking " +
                    "radius. Car spaces inside it count for the lodge. It appears around the cursor while placing an A-frame, " +
                    "Chalet or Grand lodge, and around a selected one. Default on."
                },
                // The run names on the hill
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowRunNamesOnTheHill)),
                    "Show trail names on the hill"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowRunNamesOnTheHill)),
                    "When enabled, each ski trail's name appears on the ground at the trail's center, in its difficulty color. " +
                    "This happens while the camera is at piste-map distance. Handy in summer, when the trails carry no snow. The " +
                    "names step aside while you draw or edit a trail. Default on."
                },
                // The setting is thickness only (no corner rule, no snapping)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.RunOutlineSize)),
                    "Trail outline width"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.RunOutlineSize)),
                    "How thick the outline and corner dots are while you draw, edit or bulldoze a ski trail. " +
                    "Each step adds 0.3 m (1 ft). 0 keeps the game's thin outline. Default 8: 2.4 m (8 ft)."
                },
                // Look only. The guns' start / stop rule is not a setting
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.SnowGunPlumes)),
                    "Snow-gun plumes"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.SnowGunPlumes)),
                    "Snow guns on trails and cat tracks show a vapor plume while they run. They run when " +
                    "it is cold enough at the gun and the trail's snow is below the depth where the guns stop. Look only: snow " +
                    "and upkeep do not change. Default on."
                },
                // Look only. The machine never changes snow, rating or upkeep
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.Groomers)),
                    "Snow groomers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.Groomers)),
                    "From dusk to dawn, one snow groomer drives each linked cat track and groomed trail that is open. Look only: snow, rating " +
                    "and upkeep do not change. Default on."
                },
                // Look only (1.1 T3). Snow and the bill never read the ribbon
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTrailRibbons)),
                    "Snow on trails"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTrailRibbons)),
                    "Each trail shows its snow: corduroy where it is groomed, packed snow elsewhere, a glaze where it is icy, and " +
                    "gaps where it is bare. Look only: snow, rating and upkeep do not change. Default on."
                },
                // Look only (1.1 T330). The signs are never saved: off removes them, on stands them again
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTrailSigns)),
                    "Trail signs"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTrailSigns)),
                    "Signposts, boards, difficulty markers and edge poles along the trails, the sign gantries at trail junctions and the " +
                    "status board at each lift. Off removes them all, on puts them back. Look only: snow, rating and upkeep do not change. " +
                    "Default on."
                },
                // Look only (1.1 T355a). The numbers are saved per trail either way
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ShowTrailNumbers)),
                    "Trail numbers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ShowTrailNumbers)),
                    "Puts each trail's number before its name in the hub's trail rows and on the trail map, as in 12 Falcon Plunge. " +
                    "A trail with a plain Trail N name uses its number as N. Trail signs follow the grading: " +
                    "European signs always show the number, North American signs never do. " +
                    "Look only: snow, rating and upkeep do not change. Default on."
                },
                // V2 A29: one global density over the per-kind spacings. The flags, not the count, decide snow and the bill
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.TrailPropDensityPct)),
                    "Guns and lights along trails"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.TrailPropDensityPct)),
                    "How many snow guns and light masts stand along the edges of trails with snowmaking or lights. 200 % stands " +
                    "twice as many, 25 % a quarter. Look only: snowmaking, lights and upkeep stay the same. Default 100 %."
                },
                // The cat track tool's knobs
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
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackWidthM)),
                    "Cat track: width (m)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackWidthM)),
                    "Width of the cat track: the flat top the tool cuts and fills, and the trail built on it. Default 20 m (66 ft)."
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
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackGradeConstant)),
                    "Cat track: constant grade"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackGradeConstant)),
                    "Off: the track follows the ground and moves as little earth as the max grade allows. On: one even " +
                    "slope from end to end. Default off."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.QuickRunsEnabled)),
                    "Resort Planner"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.QuickRunsEnabled)),
                    "Outline a mountainside and the planner proposes lifts, cat tracks and a set of linked trails. You review and change the " +
                    "plan. Build makes the cat tracks and trails. Build lifts then adds the lifts one at a time. An optional tree filler plants trees. Off: " +
                    "the tool cannot open and its hub button is grayed. Default on."
                },

                // --- Lifts ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupLifts), "Lifts" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftBuildAids)),
                    "Lift building aids"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftBuildAids)),
                    "Shows a guide line and an offset readout while you place a station. The bulldozer " +
                    "warns what a click on a lift removes. A ring marks the low-voltage stub where a base station takes power, " +
                    "orange until a wire reaches it. It shows during placement, with the power line tool or the electricity view, and " +
                    "on a selected station. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.LiftTowerPlanner)),
                    "Plan lift towers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.LiftTowerPlanner)),
                    "After you draw or change a lift line, the mod raises its towers and moves them along the line. " +
                    "Chairs and cabins then stay at least 3 m (10 ft) above the ground (trams 5 m, 16 ft). Off: the " +
                    "towers stay where the game puts them. Default on."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.AnimatedLiftCarriers)),
                    "Animated lift carriers"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.AnimatedLiftCarriers)),
                    "Grips follow the slope of the rope, and chairs and cabins swing in the wind. Off: they hang level and still. Default on."
                },

                // --- Diagnostics ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupDiagnostics), "Diagnostics" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.DiagnosticMeasurements)),
                    "Measurement diagnostics"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.DiagnosticMeasurements)),
                    "For field tests, off by default. Turns on extra measurements that cost a little frame time " +
                    "(a daily ski-day measurement pass and the Ctrl+Alt+G slope capture file). Leave it off for normal play. Default off."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CopyDiagnostics)),
                    "Copy diagnostics"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CopyDiagnostics)),
                    "Copies a short report for a bug report to the clipboard. It has the mod and game versions, your computer, the " +
                    "options you changed and the code mods loaded. It also has where the mod log is and its latest error lines. Paste it " +
                    "into your report. Your Windows user name is left out."
                },

                // --- Reset ---
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupReset), "Reset" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ResetToDefaults)),
                    "Reset all options to defaults"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ResetToDefaults)),
                    "Puts every Modular Ski Resort option and key binding back to its default. It asks you first."
                },
                // The confirmation dialog text (AutomaticSettings.GetConfirmationMessage)
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(SkiResortSettings.ResetToDefaults)),
                    "Reset all Modular Ski Resort options and key bindings to their defaults?"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.DeleteAllResortContent)),
                    "Delete all ski resort content"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.DeleteAllResortContent)),
                    "Deletes everything Modular Ski Resort placed in this city. That is lifts and their towers, stations, lodges, the ski " +
                    "school, patrol huts, Welcome Signs, ski trails, cat tracks and safety fences. It also deletes the trees the tree tool " +
                    "or the Resort Planner planted. Use it before you unsubscribe. Your own power lines, roads and buildings are not " +
                    "touched. Terrain graded for cat tracks stays as it is. Snow already on the trails melts with the weather. Felled trees " +
                    "do not come back. If one of your power lines ends at a base station, bulldoze that last span first. This cannot be " +
                    "undone: save your city first. Available only in a loaded city."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(SkiResortSettings.DeleteAllResortContent)),
                    "Delete every lift, station, lodge, trail, cat track and fence of Modular Ski Resort in this city? This cannot be undone."
                },

                // --- Key bindings (glade tool) ---
                // Every key comes from the ModSetting helpers (ModSetting.cs:303-371): option row label / description, the binding key and
                // hint key, and the map title. Which key feeds which screen: EngineNotes/Settings.LocaleEN.md
                { m_Setting.GetOptionGroupLocaleID(SkiResortSettings.GroupKeybindings), "Key bindings" },
                { m_Setting.GetBindingMapLocaleID(), "Modular Ski Resort" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleGladeToolBinding)),
                    "Tree tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleGladeToolBinding)),
                    "Opens or closes the tree tool. Point at a trail of a ski area to " +
                    "preview it at the chosen tree density (felled, removed and planted " +
                    "trees). Left click applies. Works in a loaded city only. Default " +
                    "Ctrl+Shift+G."
                },
                // The lift tool
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleLiftLineToolBinding)),
                    "Lift tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleLiftLineToolBinding)),
                    "Opens or closes the lift tool. Click a lift station, then the other station of the same lift. " +
                    "The planned towers appear (fewest towers, tall ones where they save a tower). Click on the line to " +
                    "add a tower. Drag a tower to move it, or release it off the line to remove it. Right click a tower to remove it. " +
                    "Right click elsewhere or Esc steps back. Then press the Build key. Default Ctrl+Shift+L."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleLiftLine), "Toggle lift tool" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleLiftLine), "Lift tool" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.BuildLiftLineBinding)),
                    "Lift tool: build"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.BuildLiftLineBinding)),
                    "Builds the line the lift tool shows, with exactly the towers on screen. Only while the tool " +
                    "is open. In the cat track tool it grades and builds the track shown. Default Enter."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActBuildLiftLine), "Build lift line" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActBuildLiftLine), "Build line" },
                // The cat track tool
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleCatTrackGradeToolBinding)),
                    "Cat track tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleCatTrackGradeToolBinding)),
                    "Opens or closes the cat track tool (the hub's Cat track tile). In the tool, click points up the mountain " +
                    "and drag a point to move it. Right click steps back. Enter grades the ground and builds the track. Default " +
                    "Ctrl+Shift+K."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleCatTrackGrade), "Toggle cat track tool" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleCatTrackGrade), "Cat track tool" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackDeleteModeBinding)),
                    "Cat track tool: delete mode"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackDeleteModeBinding)),
                    "Turns the cat track tool's delete mode on or off. In delete mode, click a cat track to select it and click it " +
                    "again to delete it (the ground stays graded, no refund). Right click or Esc leaves delete mode. Only while the " +
                    "tool is open. The Delete mode in the hub's Cat track options does the same. Default Ctrl+Shift+D."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActCatTrackDeleteMode), "Cat track delete mode" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActCatTrackDeleteMode), "Delete mode" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.CatTrackSkiWayBinding)),
                    "Cat track tool: ski way"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.CatTrackSkiWayBinding)),
                    "Switches the cat track tool between a standard cat track and a ski way. A ski way is a narrow 10 m track cut " +
                    "into a steep hillside, with nothing filled below it. Only while the tool is open. The Ski way mode in the hub's " +
                    "Cat track options does the same. Default Ctrl+Shift+J."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActCatTrackSkiWay), "Cat track ski way" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActCatTrackSkiWay), "Ski way" },
                // The Resort Planner tool (code name Quick runs)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleQuickRunsToolBinding)),
                    "Resort Planner: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleQuickRunsToolBinding)),
                    "Opens or closes the Resort Planner (also a tile in the hub's Trails group). In the planner, click the " +
                    "corners of a region, then press Enter to scan it. Click a trail to exclude it, then press Enter to build. " +
                    "Inert while the Resort Planner is off. Default Ctrl+Shift+Q."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleQuickRuns), "Toggle Resort Planner" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleQuickRuns), "Resort Planner" },
                // The slope overlay (T253)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleSlopeOverlayBinding)),
                    "Slope colors: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleSlopeOverlayBinding)),
                    "Turns the slope colors around the cursor on or off. The Trails option \"Show slope colors around the cursor\" " +
                    "and the hub's Slope colors toggle do the same. No key by default."
                },
                { m_Setting.GetBindingKeyLocaleID(SkiResortSettings.ActToggleSlopeOverlay), "Toggle slope colors" },
                { m_Setting.GetBindingKeyHintLocaleID(SkiResortSettings.ActToggleSlopeOverlay), "Slope colors" },
                // The trail tool (1.1 T2a)
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(SkiResortSettings.ToggleTrailToolBinding)),
                    "Trail tool: toggle"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(SkiResortSettings.ToggleTrailToolBinding)),
                    "Opens the trail tool, then the bowl brush, then closes. Drag along the slope to draw a trail, or drag to paint a " +
                    "bowl. Ctrl + mouse wheel sets the width or the brush size. A right click on a trail or a bowl deletes it and refunds " +
                    "what it cost. Ctrl+Z undoes the last change. Default Ctrl+Shift+T."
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
