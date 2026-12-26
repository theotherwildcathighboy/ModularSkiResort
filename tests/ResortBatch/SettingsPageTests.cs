// The options page (mod/SkiResortMod/Settings), read by reflection from the real class and the real English text.
// OP-1: every property is a row of the table below (tab, group, shown or advanced) or on the hidden list with a reason. A hidden option
//       that still acts has its control in the hub or a tool.
// OP-2: every row, tab and group has its text, and a hidden option has none.
// OP-3: an options file of 1.1.3 loads with every value unchanged, inside the slider's range, and starts no migration.
// OP-4: the reset button also resets the hidden options, and its two texts say so.
// OP-5: a disable or hide condition names a method that the game can call, and it follows its parent option.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Game.Input;
using Game.Settings;
using SkiResortMod.Settings;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SettingsPageTests
    {
        private const string Fixture = "tests/ResortBatch/fixtures/settings/1.1.3.coc";
        private const string S = "shown", A = "advanced";

        // tab / group / level: the rows in page order
        private static readonly (string Tab, string Group, string Level, string Rows)[] Page =
        {
            ("General", "Hub", S, "ShowHubButton SkiAreaChirps RunGradeScheme"),
            ("General", "Hub", A, "HubAnimations OpenHubOnSignSelect"),
            ("General", "Units", S, "UnitLengths UnitWeather SlopeUnit"),
            ("Guests", "Guests", S, "SkiDayLocalsPct SkiDayTouristsPct SkiDayReachKm ResortTourismBonusPct"),
            ("Guests", "Guests", A, "LunchBreak SkiDayPowderPct PowderRush MorningTilt SightseeingSki ColdTourismThresholdC"),
            ("Guests", "Money", S, "LiftTicketAutomatic LiftTicketPrice OffSeasonCloseLodges"),
            ("Guests", "Money", A, "LodgeSpendPerGuest SeasonPassShare SeasonPassPrice LessonShare OffSeasonHalfStaff"),
            ("Mountain", "Area", S, "SkiAreaRadiusKm"),
            ("Mountain", "Area", A, "AttractivenessScaleK BackcountryValuePercent"),
            ("Mountain", "Snow", S, "EnableSnowGating SnowmakingBonusCelsius"),
            ("Mountain", "Hazards", S, "MountainHazards HazardFrequencyPct Avalanches AvalancheInjuries AvalanchesWholeMap"),
            ("Mountain", "Hazards", A, "StormHolds"),
            ("Appearance", "Look", S, "ShowTrailRibbons ShowTrailSigns ShowRunNamesOnTheHill TrailPropDensityPct Groomers"),
            ("Appearance", "Look", A, "ShowTrailNumbers SnowGunPlumes AnimatedLiftCarriers RunOutlineSize"),
            ("Building", "Tools", S, "QuickRunsEnabled ShowSnowLineWhilePlacing ShowSkiAreaRadius LiftBuildAids"),
            ("Building", "Tools", A, "LiftTowerPlanner CatTrackGradeMaxDeg CatTrackGradeCutRun CatTrackGradeFillRun"),
            ("Support", "Keybindings", S, "ToggleHubBinding ToggleTrailToolBinding ToggleLiftLineToolBinding BuildLiftLineBinding ToggleQuickRunsToolBinding " +
                "ToggleGladeToolBinding GladeNextVariantBinding GladeNextModeBinding ToggleSlopeOverlayBinding DumpDiagnosticsBinding"),
            ("Support", "Diagnostics", S, "DiagnosticMeasurements CopyDiagnostics ShowTestAvalanche"),
            ("Support", "Reset", S, "ResetToDefaults DeleteAllResortContent"),
        };

        // hidden option: the control elsewhere, or what is left of it. A value that a player can still use never goes here without one.
        private static readonly Dictionary<string, string> Hidden = new Dictionary<string, string>
        {
            ["ShowSlopeOverlay"] = "the hub button and the key write the same value",
            ["CatTrackGradeConstant"] = "the Even slope check in the trail dock writes the same value",
            ["CatTrackSmoothRolls"] = "the Smooth rolls check in the trail dock writes the same value",
            ["CatTrackWidthM"] = "Ctrl + mouse wheel sets the width in the tool",
            ["LessonMultiplier"] = "the Finances view sets the lesson price of a ski area, this is its default",
            ["HiddenHubHints"] = "the hub's Overview hides a hint and brings it back",
            ["ColdWeatherTourism"] = "legacy, read once by the migration",
            ["ColdThresholdMigrated"] = "migration flag",
            ["LodgeSpendMigrated"] = "migration flag",
            ["LiftTicketMigrated"] = "migration flag",
            ["SeasonPassMultiplier"] = "legacy, read once by the migration",
            ["SeasonPassPriceMigrated"] = "migration flag",
            ["CatTrackGradeMaxPct"] = "legacy, read once by the migration",
        };

        // options of a released version that nothing read and that are gone: the game skips their keys in an old file. Never use a name again.
        private static readonly string[] Dropped =
            { "EnableTopToBottomRule", "EnableBindOnDraw", "ShowRunGradeWhileDrawing", "ContourLinesWhileDrawingRuns", "LiftStationRetrofit" };

        // hidden option that still acts: the code that is its control (file, text)
        private static readonly (string Option, string File, string Code)[] Controls =
        {
            ("ShowSlopeOverlay", "mod/SkiResortMod/Systems/SkiSlopeOverlaySystem.cs", "s.ShowSlopeOverlay = want;"),
            ("CatTrackGradeConstant", "mod/SkiResortUI/src/hub/BuildDock.tsx", "evenSlope"),
            ("CatTrackSmoothRolls", "mod/SkiResortUI/src/hub/BuildDock.tsx", "smoothRolls"),
            ("CatTrackWidthM", "mod/SkiResortMod/Systems/TrailStrokeToolSystem.Grade.cs", "Mod.Settings?.CatTrackWidthM"),
            ("LessonMultiplier", "mod/SkiResortUI/src/hub/LessonPrice.tsx", "hubTriggers.setAreaLesson(sign, v)"),
            ("HiddenHubHints", "mod/SkiResortUI/src/hub/WorthALook.tsx", "hubTriggers.hideHint(c.sign, r.id, hintCount(r))"),
        };

        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            PropertyInfo[] props = typeof(SkiResortSettings).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            Rows(props);
            Texts(props);
            StoredFile(props);
            Reset(props);
            Conditions(props);
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static bool Has<T>(PropertyInfo p) where T : Attribute => p.GetCustomAttribute<T>() != null;

        private static void Rows(PropertyInfo[] props)
        {
            var want = new Dictionary<string, (string Tab, string Group, string Level)>();
            foreach (var g in Page)
                foreach (string row in g.Rows.Split(' '))
                    want.Add(row, (g.Tab, g.Group, g.Level));
            foreach (PropertyInfo p in props)
            {
                if (Has<SettingsUIHiddenAttribute>(p))
                {
                    Check(Hidden.TryGetValue(p.Name, out string why) && why.Length > 0, "OP-1", p.Name + " is hidden without a reason in the hidden list");
                    Check(!want.ContainsKey(p.Name) && !Has<SettingsUISectionAttribute>(p) && !Has<SettingsUIAdvancedAttribute>(p), "OP-1", p.Name + " is hidden and also a row");
                    continue;
                }
                var at = p.GetCustomAttributes<SettingsUISectionAttribute>().ToArray();
                if (!Check(want.TryGetValue(p.Name, out var w) && at.Length == 1, "OP-1", p.Name + " is not in the page table, or has no single section"))
                    continue;
                Check(at[0].tab == w.Tab && at[0].group == w.Group, "OP-1", $"{p.Name} is at {at[0].tab} / {at[0].group}, want {w.Tab} / {w.Group}");
                Check((Has<SettingsUIAdvancedAttribute>(p) ? A : S) == w.Level, "OP-1", $"{p.Name} is not {w.Level}");
            }
            foreach (string name in want.Keys.Concat(Hidden.Keys))
                Check(props.Any(p => p.Name == name), "OP-1", name + " is listed but is no property (never rename or remove an option)");

            // the order inside a group is the declaration order
            foreach (var g in Page.GroupBy(x => x.Group))
                foreach (var level in g)
                {
                    string[] declared = props.Select(p => p.Name).Where(n => want.TryGetValue(n, out var w) && w.Group == g.Key && w.Level == level.Level).ToArray();
                    Check(string.Join(" ", declared) == level.Rows, "OP-1", $"{g.Key} {level.Level} order: {string.Join(" ", declared)}");
                }

            Check(Hidden.Where(h => !h.Value.StartsWith("legacy") && h.Value != "migration flag").Select(h => h.Key).OrderBy(x => x).SequenceEqual(Controls.Select(c => c.Option).OrderBy(x => x)),
                "OP-1", "a hidden option that still acts has no control elsewhere");
            foreach (var c in Controls)
                Check(File.Exists(c.File) && File.ReadAllText(c.File).Contains(c.Code), "OP-1", $"{c.Option}: its control is gone from {c.File}");

            string[] tabs = typeof(SkiResortSettings).GetCustomAttribute<SettingsUITabOrderAttribute>().tabs;
            string[] groups = typeof(SkiResortSettings).GetCustomAttribute<SettingsUIGroupOrderAttribute>().groups;
            string[] named = typeof(SkiResortSettings).GetCustomAttribute<SettingsUIShowGroupNameAttribute>().groups;
            Check(tabs.SequenceEqual(Page.Select(x => x.Tab).Distinct()) && tabs.Length == 6, "OP-1", "the tab order: " + string.Join(" ", tabs));
            Check(groups.SequenceEqual(Page.Select(x => x.Group).Distinct()) && named.SequenceEqual(groups), "OP-1", "the group order: " + string.Join(" ", groups));
            Check(Page.GroupBy(x => x.Group).All(g => g.Select(x => x.Tab).Distinct().Count() == 1), "OP-1", "one group name is on two tabs");

            // the page as it opens at the defaults: the default ticket price is hidden there, its switch LiftTicketAutomatic stands in its place (OP-5)
            int Values(string level) => props.Count(p => p.Name != "LiftTicketPrice" && want.TryGetValue(p.Name, out var w) && w.Level == level && p.PropertyType != typeof(ProxyBinding) && !Has<SettingsUIButtonAttribute>(p));
            Check(Values(S) == 30 && Values(A) == 24, "OP-1", $"{Values(S)} values shown and {Values(A)} advanced, want 30 and 24 (the owner asked for few: think twice before one more)");
        }

        private static void Texts(PropertyInfo[] props)
        {
            var settings = new SkiResortSettings(null);
            var text = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> e in new LocaleEN(settings).ReadEntries(null, null))
                text[e.Key] = e.Value;
            bool Text(string id) => text.TryGetValue(id, out string t) && t.Trim().Length > 0;
            foreach (PropertyInfo p in props)
            {
                string label = settings.GetOptionLabelLocaleID(p.Name), desc = settings.GetOptionDescLocaleID(p.Name);
                if (Has<SettingsUIHiddenAttribute>(p))
                {
                    Check(!text.ContainsKey(label) && !text.ContainsKey(desc), "OP-2", p.Name + " is hidden and still has a text to translate");
                    continue;
                }
                Check(Text(label) && Text(desc), "OP-2", p.Name + " has no label or no description");
                if (Has<SettingsUIConfirmationAttribute>(p))
                    Check(Text(settings.GetOptionWarningLocaleID(p.Name)), "OP-2", p.Name + " has no confirmation text");
                if (p.PropertyType.IsEnum)
                    foreach (object v in Enum.GetValues(p.PropertyType))
                        Check(Text($"Options.{p.PropertyType.Name}[{v}]"), "OP-2", $"{p.Name}: no text for {v}");
            }
            foreach (var g in Page)
                Check(Text(settings.GetOptionTabLocaleID(g.Tab)) && Text(settings.GetOptionGroupLocaleID(g.Group)), "OP-2", $"no name for {g.Tab} / {g.Group}");
            Check(text.Keys.Count(k => k.StartsWith("Options.TAB[")) == 6 && text.Keys.Count(k => k.StartsWith("Options.GROUP[")) == Page.Select(x => x.Group).Distinct().Count(),
                "OP-2", "a tab or group name without rows is left");
            // the game wraps a two-word tab name and shrinks its neighbors to tiny print
            Check(text.Where(t => t.Key.StartsWith("Options.TAB[")).All(t => !t.Value.Contains(" ")), "OP-2", "a tab name is more than one word");
            foreach (string id in new[] { "ResetToDefaults" })
                Check(text[settings.GetOptionDescLocaleID(id)].Contains("no longer on this page") && text[settings.GetOptionWarningLocaleID(id)].Contains("not on this page"), "OP-4",
                    "the reset texts do not say that the hidden options are reset too");
        }

        /// <summary>The fixture holds every option of 1.1.3 with a value that is not its default, in the game's file format. The game writes each
        /// key into the property of that name (Colossal.Json WriteInto) and skips a key without one, so a renamed option would lose its value.</summary>
        private static void StoredFile(PropertyInfo[] props)
        {
            if (!Check(File.Exists(Fixture), "OP-3", Fixture + " missing"))
                return;
            string raw = File.ReadAllText(Fixture);
            using JsonDocument doc = JsonDocument.Parse(raw.Substring(raw.IndexOf('{')));
            var fresh = new SkiResortSettings(null);
            var s = new SkiResortSettings(null);
            var values = new Dictionary<string, object>();
            int dropped = 0;
            foreach (JsonProperty e in doc.RootElement.EnumerateObject())
            {
                PropertyInfo p = props.FirstOrDefault(x => x.Name == e.Name);
                if (Dropped.Contains(e.Name))
                {
                    dropped++;
                    Check(p == null, "OP-3", e.Name + " is an option again: an old file would set it");
                    continue;
                }
                if (!Check(p != null && p.CanRead && p.CanWrite, "OP-3", e.Name + " of 1.1.3 has no property now: the stored value is lost"))
                    continue;
                object v = p.PropertyType == typeof(bool) ? e.Value.GetBoolean()
                    : p.PropertyType == typeof(int) ? e.Value.GetInt32()
                    : p.PropertyType == typeof(float) ? (object)e.Value.GetSingle()
                    : p.PropertyType.IsEnum ? Enum.Parse(p.PropertyType, e.Value.GetString()) : null;
                if (!Check(v != null, "OP-3", $"{e.Name} has the new type {p.PropertyType.Name}"))
                    continue;
                p.SetValue(s, v);
                values.Add(e.Name, v);
                // CatTrackGradeMaxPct sits at its default: any other value starts its migration
                Check(!Equals(v, p.GetValue(fresh)) || p.Name == "CatTrackGradeMaxPct", "OP-3", e.Name + " is at its default in the fixture and shows nothing");
                var slider = p.GetCustomAttribute<SettingsUISliderAttribute>();
                if (slider != null)
                {
                    float f = Convert.ToSingle(v);
                    Check(f >= slider.min && f <= slider.max, "OP-3", $"{e.Name} {f} is outside {slider.min} to {slider.max}");
                }
            }
            Check(fresh.SeasonPassPrice == SkiMoneyRules.PassPriceAuto && (int)values["SeasonPassPrice"] == s.SeasonPassPrice && s.SeasonPassPrice > 0, "OP-3",
                "a fresh install starts on the automatic pass price, a stored price stays");
            Check(values.Count == 62 && dropped == Dropped.Length, "OP-3", $"{values.Count} values read and {dropped} dropped, 1.1.3 has 62 and {Dropped.Length}");
            foreach (KeyValuePair<string, object> e in values)
                Check(Equals(props.First(p => p.Name == e.Key).GetValue(s), e.Value), "OP-3", e.Key + " changed while another value was loaded");

            // Mod.MigrateSettings changes a value only behind these five conditions. The fifth one runs once for this file: it keeps the player's ticket
            Check(!s.LiftTicketMigrated && s.LiftTicketPrice != SkiMoneyRules.TicketPriceDefault && !SkiMoneyRules.AutoTicketFromOld(s.LiftTicketPrice), "OP-3",
                "the ticket the player had set in 1.1.3 does not stay");
            Check(fresh.LiftTicketAutomatic && SkiMoneyRules.AutoTicketFromOld(fresh.LiftTicketPrice) && !SkiMoneyRules.AutoTicketFromOld(0), "OP-3",
                "the automatic ticket: a fresh install and an untouched 100 start on it, tickets off stay off");
            Check(s.ColdThresholdMigrated && s.LodgeSpendMigrated && s.SeasonPassPriceMigrated && s.CatTrackGradeMaxPct == fresh.CatTrackGradeMaxPct, "OP-3",
                "the stored file starts a migration");
            string mod = File.ReadAllText("mod/SkiResortMod/Mod.cs");
            int at = mod.IndexOf("private static void MigrateSettings()", StringComparison.Ordinal);
            string migrate = mod.Substring(at, mod.IndexOf("catch (Exception", at, StringComparison.Ordinal) - at);
            Check(migrate.Split(new[] { "if (" }, StringSplitOptions.None).Length == 6, "OP-3", "MigrateSettings has a new move: check it against the fixture");

            // a hidden option still reaches its reader
            Check(SkiResortSettings.SkiDayPowderPctOf(s) == 160 && SkiResortSettings.ColdThresholdCOf(s) == -20, "OP-3", "a hidden option does not reach its reader");
            SkiResortMod.Mod.Settings = s;
            Check(!SkiResortSettings.PowderRushOn && !SkiResortSettings.MorningTiltOn && !SkiResortSettings.SightseeingSkiOn && !SkiResortSettings.AnimatedLiftCarriersOn,
                "OP-3", "a hidden switch does not reach its reader");
            SkiResortMod.Mod.Settings = null;
        }

        private static void Reset(PropertyInfo[] props)
        {
            var fresh = new SkiResortSettings(null);
            var s = new SkiResortSettings(null);
            PropertyInfo[] values = props.Where(p => p.CanRead && p.CanWrite && p.PropertyType != typeof(ProxyBinding)).ToArray();
            foreach (PropertyInfo p in values)
                p.SetValue(s, p.PropertyType == typeof(bool) ? !(bool)p.GetValue(fresh)
                    : p.PropertyType == typeof(int) ? (int)p.GetValue(fresh) + 1
                    : p.PropertyType == typeof(float) ? (object)((float)p.GetValue(fresh) + 1f)
                    : p.PropertyType == typeof(string) ? (string)p.GetValue(fresh) + "x"
                    : Enum.ToObject(p.PropertyType, 1 - Convert.ToInt32(p.GetValue(fresh))));
            Check(values.All(p => !Equals(p.GetValue(s), p.GetValue(fresh))), "OP-4", "a value did not change before the reset");
            s.ResetToDefaults = true;
            foreach (PropertyInfo p in values)
                Check(p.Name.EndsWith("Migrated", StringComparison.Ordinal) ? Equals(p.GetValue(s), true) : Equals(p.GetValue(s), p.GetValue(fresh)), "OP-4",
                    p.Name + " is not back at its default after the reset");
            Check(s.Saves == 1, "OP-4", "the reset does not save");
        }

        private static void Conditions(PropertyInfo[] props)
        {
            var s = new SkiResortSettings(null);
            bool Gray(string row)
            {
                var a = props.First(p => p.Name == row).GetCustomAttribute<SettingsUIDisableByConditionAttribute>();
                return a != null && (bool)typeof(SkiResortSettings).GetMethod(a.checkMethod).Invoke(s, null);
            }
            foreach (PropertyInfo p in props)
            {
                var disable = p.GetCustomAttribute<SettingsUIDisableByConditionAttribute>();
                var hide = p.GetCustomAttribute<SettingsUIHideByConditionAttribute>();
                foreach (string name in new[] { disable?.checkMethod, hide?.checkMethod }.Where(n => n != null))
                {
                    MethodInfo m = typeof(SkiResortSettings).GetMethod(name);
                    Check(m != null && m.IsPublic && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0, "OP-5", $"{p.Name}: the game cannot call {name}");
                }
            }
            string[] hazards = { "HazardFrequencyPct", "Avalanches", "AvalancheInjuries", "AvalanchesWholeMap", "StormHolds" };
            Check(!hazards.Any(Gray) && !Gray("SeasonPassPrice"), "OP-5", "a row is gray at the defaults");
            s.Avalanches = false;
            Check(Gray("AvalancheInjuries") && Gray("AvalanchesWholeMap") && !Gray("StormHolds") && !Gray("HazardFrequencyPct"), "OP-5", "the rows under Avalanches");
            s.Avalanches = true;
            s.MountainHazards = false;
            Check(hazards.All(Gray), "OP-5", "the rows under Mountain hazards");
            string hideTicket = props.First(p => p.Name == "LiftTicketPrice").GetCustomAttribute<SettingsUIHideByConditionAttribute>()?.checkMethod;
            bool HidesTicket() => (bool)typeof(SkiResortSettings).GetMethod(hideTicket).Invoke(s, null);
            if (Check(hideTicket != null, "OP-5", "the default ticket has no hide condition"))
            {
                Check(HidesTicket(), "OP-5", "the default ticket shows while the ticket is automatic");
                s.LiftTicketAutomatic = false;
                Check(!HidesTicket(), "OP-5", "the default ticket is hidden while the ticket is not automatic");
            }
            s.SeasonPassShare = 0;
            Check(Gray("SeasonPassPrice"), "OP-5", "the pass price while the pass share is 0");

            // the outline of 1.0 runs: a row only in a city that has one, and also when the count is not reliable
            string hideRuns = props.First(p => p.Name == "RunOutlineSize").GetCustomAttribute<SettingsUIHideByConditionAttribute>()?.checkMethod;
            bool Hides() => (bool)typeof(SkiResortSettings).GetMethod(hideRuns).Invoke(s, null);
            if (!Check(hideRuns != null, "OP-5", "the outline of 1.0 runs has no hide condition"))
                return;
            ResortPresence.Reset();
            ResortPresence.SetSignsRuns(2, 0);
            Check(Hides(), "OP-5", "the outline of 1.0 runs shows in a city without one");
            ResortPresence.SetSignsRuns(2, 1);
            Check(!Hides(), "OP-5", "the outline of 1.0 runs is hidden in a city with one");
            ResortPresence.SetSignsRuns(2, 0);
            ResortPresence.MarkUnknown();
            Check(!Hides(), "OP-5", "the outline of 1.0 runs is hidden while the count is not known");
            ResortPresence.Reset();
        }
    }
}
