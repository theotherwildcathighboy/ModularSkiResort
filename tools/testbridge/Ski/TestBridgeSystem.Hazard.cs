// tools/testbridge/TestBridgeSystem.Hazard.cs - mountain hazards: avalanches, slides, the powder rush, storm holds. Dev bridge code,
// never player code. Op {op:"hazard", action}. Every write action below is a FORCED state: never save the city after one of them
// (load the save fresh instead). Read-only: `read`.
//
//   read {names: [substrings]}: SkiHazardSystem by reflection: the switch, Live, the arm, the city's Natural disasters, the options
//        (frequency, Avalanches), the hour key, the next expiry; per trail its memo (gate, kind, terrain T, start zone height, grade, danger
//        H, covered, storm scale), the reason (SkiHazardSystem.ReasonOf) and the saved SkiTrailHazard + SkiTrailSlide fields;
//        per ski area the danger, the coverage share and the active patrol count; the debris-closed lifts; the slide counters.
//   storm {precip 1.0, tempC -12, from -23, hours 24}: writes SkiDaySystem's year climate table (m_YearPrecip / m_YearAmbient, the arrays
//        TryHazardClimate hands the hazard pass) for the hour keys hourNow+from .. hourNow+from+hours-1 (wrapped). The written hours
//        of the last 24 also go into SkiDaySystem's powder ring (m_Precip / m_Ambient, newest at 0), and the ski-day snapshot is rebuilt at
//        the next pass, so the powder (the SkiDays input, the rush) sees the storm too. The ring shifts one sample per game hour, so the
//        storm ages out of it after 24 h; a full resample (a time jump, a climate change) drops it at once. The originals are kept for `calm`.
//        The game's own snow (vanilla weather) is not touched: use the `climate` op's overrides for that.
//        Storm holds: `cloud` (0..1, optional) also writes the cloudiness of the same hours (m_YearCloud, the second input of
//        StormRules.BuildPlan); `replan` (default true when `cloud` is given) makes SkiHazardSystem build its storm plan again at the next
//        check (m_StormPlanGen = int.MinValue, m_StormKeyValid = false), so the written hours can become held hours. The plan is built only
//        per year-table generation, and a bridge write does not move the generation. For a lift hold write the hours from 0 (the ring's
//        newest sample is the live precipitation the hold also needs): {from: 0, hours: 3, precip: 1, cloud: 1}.
//   calm: puts the written hours back (the ring entries at their shifted places, while still in the ring); the cloudiness too, and a
//        replan when the storm asked for one.
//   forget: drops the saved originals without writing them (use it after a fresh load instead of `calm`).
//   read also returns `storm`: the hold level, the held base stations, the storm counters and the plan levels from 2 h back to 6 h ahead.
//   close {trail, on true}: the player's Close on a trail (SkiTrail FlagClosed) through TrailSystem.RequestFeatures (the hub's feature
//        toggle path: KeepKind, no charge, undoable). on false opens it again. The catalog row's Open follows at its next rebuild.
//   climate: the year table as a fixture CSV (hourIndex,normalizedDate,tempC,precipitation,precipHourMean,cloudiness; precipHourMean
//        repeats the hour's precipitation: the game keeps no 5-minute mean) plus the snow line's base height, lapse and freezing point.
//        tests/ResortBatch reads columns 2 and 3 only (AV-12, AV-14).
//   rearm {hours 24}: every SkiTrailHazard's m_ArmFrame = now - hours game hours (only that field), so the written past hours count.
//   pass: the next update (at most 256 frames) runs a full hazard pass (m_LastHour = int.MinValue), as a switch flip does.   cannons: each one's switch, shots, trails.
//   slide {trail (a name substring or "index:version"), size 3 (1..5), dry false}: a slide of that size there now, past the dice and window:
//        the real occupancy check (SkiHazardSystem.Occupancy: skiers on the trail, the first game hour after the load, riders at a building
//        in the path, riders on a crossing lift's carriers) runs first and an occupied trail does NOT slide (the reply says why); then the
//        real Slide (debris, the lift debris close, vanilla Damage + Destroy and the destroyed icon, the size's count of buildings). `dry` replies the
//        path (buildings, lifts) without the slide. The gates the dice skips are NOT checked here: Natural disasters, the window, coverage.
//   destroyCheck {id}: the watch record of a destroy (TestBridgeSystem.HazardDestroy.cs): state watching / destroyed / healed / never.
//   destroy {id}: vanilla's Damage + Destroy events on one building (DebugSystem "Destroy Selected Building", 1.7.0f1 DebugSystem.cs:511-521).
//   disasters {on}: CityConfigurationSystem.naturalDisasters (a saved value of the city).   map {view, scan, list}: TestBridgeSystem.HazardMap.cs
//   cloud {rumble (bool), scale (a multiplier of the base scale)}: one graph, WaterVaporHugeVFX.
//        Look test: sets the knobs of SkiAvalancheCloudSystem (memory only, the next slide uses them) and replies its Census, the
//        graphs and the last cloud summary. A `slide` reply carries that slide's cloud summary as "cloud".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.City;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const BindingFlags kAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly MethodInfo s_SetComponent = typeof(EntityManager).GetMethods()
            .First(m => m.Name == nameof(EntityManager.SetComponentData) && m.IsGenericMethod
                && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(Entity));

        private Type m_HazardType, m_HazardCompType, m_SkiDayType;
        private object m_HazardSystem, m_SkiDaySystem;
        private readonly Dictionary<int, (float p, float t)> m_StormSaved = new Dictionary<int, (float, float)>();
        private readonly Dictionary<int, (float p, float t)> m_RingSaved = new Dictionary<int, (float, float)>();   // ring index at m_RingHour
        private int m_RingHour = -1;
        private readonly Dictionary<int, float> m_CloudSaved = new Dictionary<int, float>();   // slot 9: the cloudiness the storm wrote over
        private bool m_StormReplanned;

        /// <summary>Slot 9: SkiHazardSystem builds its storm plan again at the next check (the plan is cached per year-table generation).</summary>
        private void StormReplan()
        {
            HazardSystem();
            m_HazardType.GetField("m_StormPlanGen", kAny).SetValue(m_HazardSystem, int.MinValue);
            m_HazardType.GetField("m_StormKeyValid", kAny).SetValue(m_HazardSystem, false);
        }

        /// <summary>Slot 9: the storm state for `read` (level, held base stations, counters, the plan around the hour now).</summary>
        private JObject StormState(int hourNow)
        {
            var held = new JArray();
            foreach (Entity b in (IEnumerable<Entity>)HzField("m_StormHeld"))
                held.Add(new JObject { ["id"] = EntityId(b), ["prefab"] = PrefabNameOf(b) });
            var plan = (byte[])HzField("m_StormPlan");
            var around = new JArray();
            if (plan != null && plan.Length > 0 && hourNow >= 0)
                for (int k = -2; k <= 6; k++)
                    around.Add(plan[((hourNow + k) % plan.Length + plan.Length) % plan.Length]);
            int planned = plan == null ? 0 : plan.Count(x => x > 0);
            return new JObject
            {
                ["level"] = (int)HzField("m_StormLevel"), ["held"] = held, ["checks"] = (int)HzField("m_StormChecks"), ["stops"] = (int)HzField("m_StormStops"),
                ["starts"] = (int)HzField("m_StormStarts"), ["planHours"] = planned, ["planFromMinus2"] = around,
                ["live"] = (float)m_SkiDayType.GetProperty("LivePrecipitation", kAny).GetValue(m_SkiDaySystem), ["replanned"] = m_StormReplanned,
                ["cloudHoursWritten"] = m_CloudSaved.Count,
            };
        }

        private object HazardSystem()
        {
            if (m_HazardSystem != null)
                return m_HazardSystem;
            m_HazardType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiHazardSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("SkiHazardSystem is not loaded (the mod is older than T354a)");
            m_HazardCompType = m_HazardType.Assembly.GetType("SkiResortMod.Systems.SkiTrailHazard");
            m_SkiDayType = m_HazardType.Assembly.GetType("SkiResortMod.Systems.SkiDaySystem");
            m_HazardSystem = World.GetExistingSystemManaged(m_HazardType) ?? throw new InvalidOperationException("SkiHazardSystem is not registered");
            m_SkiDaySystem = World.GetExistingSystemManaged(m_SkiDayType) ?? throw new InvalidOperationException("SkiDaySystem is not registered");
            return m_HazardSystem;
        }

        private object HzField(string name) => (m_HazardType.GetField(name, kAny) ?? throw new InvalidOperationException($"SkiHazardSystem has no {name}"))
            .GetValue(HazardSystem());

        private object HzCall(string name, params object[] args) => (m_HazardType.GetMethod(name, kAny)
            ?? throw new InvalidOperationException($"SkiHazardSystem has no method {name}")).Invoke(HazardSystem(), args);

        private object DayField(string name)
        {
            HazardSystem();
            return (m_SkiDayType.GetField(name, kAny) ?? throw new InvalidOperationException($"SkiDaySystem has no {name}")).GetValue(m_SkiDaySystem);
        }

        private JObject HazardCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "read": return HazardRead(args);
                case "storm": return HazardStorm(args);
                case "calm": return HazardCalm();
                case "forget": return HazardForget();
                case "rearm": return HazardRearm(args);
                case "pass":
                    HazardSystem();
                    m_HazardType.GetField("m_LastHour", kAny).SetValue(m_HazardSystem, int.MinValue);
                    return new JObject { ["pass"] = "at the next update (256 frames at most)", ["frame"] = m_Simulation.frameIndex };
                case "slide": return HazardSlide(args);
                case "cannons": return HazardCannons();
                case "load": return HazardLoad(args);            // TestBridgeSystem.HazardLook.cs
                case "close": return HazardClose(args);
                case "climate": return HazardClimate();
                case "destroy": return HazardDestroy(args);
                case "destroyCheck": return HazardDestroyCheck(args);
                case "cloud": return HazardCloud(args);
                case "dayslide": return HazardDaySlide(args);   // TestBridgeSystem.HazardWorld.cs
                case "world": return HazardWorld();             // TestBridgeSystem.HazardWorld.cs
                case "look": return HazardLook(args);            // TestBridgeSystem.HazardLook.cs
                case "map": return HazardMap(args);              // TestBridgeSystem.HazardMap.cs
                case "mapslide": return HazardMapSlide(args);    // TestBridgeSystem.HazardMapSlide.cs
                case "disasters":
                {
                    var city = World.GetExistingSystemManaged<CityConfigurationSystem>();
                    bool before = city.naturalDisasters;
                    if (args["on"] != null)
                        city.naturalDisasters = (bool)args["on"];
                    return new JObject { ["before"] = before, ["after"] = city.naturalDisasters };
                }
                default: throw new ArgumentException($"hazard: unknown action '{action}' (read, storm, calm, forget, rearm, pass, slide, close, climate, destroy, destroyCheck, disasters, cloud, dayslide, world, look, map, mapslide, cannons, load)");
            }
        }

        /// <summary>Every avalanche cannon: its place, its switch, its shots this season and the trails it fires for.</summary>
        private JObject HazardCannons()
        {
            HazardSystem();
            object cannons = HzField("m_Cannons");
            Type type = cannons.GetType();
            var rows = new JArray();
            foreach (object c in (IEnumerable)type.GetProperty("Cannons", kAny).GetValue(cannons))
            {
                var b = (Entity)F(c, "Building");
                var at = (float3)F(c, "At");
                var trails = new JArray();
                foreach (DictionaryEntry kv in (IDictionary)HzField("m_Memo"))
                {
                    if (((Entity)F(kv.Value, "Cannon")).Equals(b))
                        trails.Add(HazardTrailName((Entity)kv.Key));
                }
                rows.Add(new JObject
                {
                    ["cannon"] = EntityId(b), ["sign"] = EntityId((Entity)F(c, "Gate")), ["on"] = (bool)F(c, "On"), ["destroyed"] = (bool)F(c, "Destroyed"),
                    ["at"] = new JArray(Math.Round(at.x, 1), Math.Round(at.y, 1), Math.Round(at.z, 1)), ["shots"] = Convert.ToInt32(type.GetMethod("ShotsOf", kAny).Invoke(cannons, new[] { c })),
                    ["trails"] = trails,
                });
            }
            return new JObject { ["cannons"] = rows, ["hour"] = Math.Round((double)m_HazardType.GetProperty("MorningHour", kAny).GetValue(m_HazardSystem), 2) };
        }

        private string HazardTrailName(Entity trail) => (string)HzCall("NameOf", trail);

        private object HazardComp(Entity trail) =>
            EntityManager.Exists(trail) && EntityManager.HasComponent(trail, ComponentType.ReadOnly(m_HazardCompType))
                ? s_GetComponent.MakeGenericMethod(m_HazardCompType).Invoke(EntityManager, new object[] { trail }) : null;

        private static object F(object o, string name) => o?.GetType().GetField(name, kAny)?.GetValue(o);

        private JObject HazardRead(JObject args)
        {
            object sys = HazardSystem();
            string[] names = args["names"] is JArray a ? a.Select(x => (string)x).ToArray() : null;
            var memo = (IDictionary)HzField("m_Memo");
            Type settings = m_HazardType.Assembly.GetType("SkiResortMod.Settings.SkiResortSettings");
            var reasonOf = m_HazardType.GetMethod("ReasonOf", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            var trails = new JArray();
            foreach (DictionaryEntry kv in memo)
            {
                var t = (Entity)kv.Key;
                string name = HazardTrailName(t);
                if (names != null && !names.Any(n => name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0))
                    continue;
                object m = kv.Value;
                object hz = HazardComp(t);
                var row = new JObject
                {
                    ["trail"] = EntityId(t), ["name"] = name, ["gate"] = EntityId((Entity)F(m, "Gate")), ["kind"] = Convert.ToInt32(F(m, "Kind")),
                    ["terrain"] = Math.Round((float)F(m, "Terrain"), 3), ["startY"] = Math.Round((float)F(m, "StartY"), 1),
                    ["grade"] = Math.Round((float)F(m, "Grade"), 3), ["h"] = Math.Round((double)F(m, "H"), 3),
                    ["covered"] = (bool)F(m, "Covered"), ["cannon"] = F(m, "Cannon") is Entity cannon ? EntityId(cannon) : null, ["cannonOnly"] = F(m, "CannonOnly") as bool?, ["stormScale"] = Math.Round((double)F(m, "StormScale"), 3),
                    ["top"] = new JArray(Math.Round(((float2)F(m, "Top")).x, 1), Math.Round(((float2)F(m, "Top")).y, 1)),
                    ["reason"] = reasonOf.Invoke(null, new object[] { t }).ToString(),
                };
                if (hz != null)
                    row["saved"] = new JObject
                    {
                        ["flags"] = (int)F(hz, "m_Flags"), ["arm"] = (int)F(hz, "m_ArmFrame"), ["until"] = (int)F(hz, "m_UntilFrame"),
                        ["dayKey"] = (int)F(hz, "m_DayKey"), ["debrisFromCm"] = (int)F(hz, "m_DebrisFromCm"), ["debrisToCm"] = (int)F(hz, "m_DebrisToCm"),
                        ["debrisUntil"] = (int)F(hz, "m_DebrisUntilFrame"), ["spare"] = (int)F(hz, "m_Spare"),
                    };
                var sl = new object[] { t, hz != null ? (int)F(hz, "m_DebrisUntilFrame") : 0, null };
                if (hz != null && (bool)HzCall("TryGetSlide", sl))
                    row["slide"] = new JObject
                    {
                        ["size"] = (byte)F(sl[2], "m_Size"), ["crossed"] = ((byte)F(sl[2], "m_Flags") & 1) != 0,
                        ["release"] = new JArray((int)F(sl[2], "m_ReleaseXCm") / 100.0, (int)F(sl[2], "m_ReleaseZCm") / 100.0),
                        ["lengthM"] = (int)F(sl[2], "m_LengthCm") / 100.0, ["halfWidthM"] = (int)F(sl[2], "m_HalfWidthCm") / 100.0,
                    };
                trails.Add(row);
            }
            var areas = new JArray();
            var danger = (IDictionary)HzField("m_AreaDanger");
            var cover = (IDictionary)HzField("m_AreaCoverage");
            var patrols = (IDictionary)HzField("m_GatePatrols");
            var gates = new HashSet<Entity>(cover.Keys.Cast<Entity>().Concat(danger.Keys.Cast<Entity>()));
            foreach (Entity g in gates)
                areas.Add(new JObject
                {
                    ["area"] = EntityId(g), ["danger"] = danger.Contains(g) ? Math.Round((double)danger[g], 3) : (double?)null,
                    ["coverage"] = cover.Contains(g) ? Math.Round((double)cover[g], 3) : (double?)null,
                    ["patrols"] = patrols.Contains(g) ? ((ICollection)patrols[g]).Count : 0,
                });
            var lifts = new JArray();
            foreach (Entity b in (IEnumerable<Entity>)HzField("m_DebrisLifts"))
                lifts.Add(EntityId(b));
            var counters = new JObject();
            foreach (string c in new[] { "m_Passes", "m_Controls", "m_RiskCloses", "m_Reopens", "m_Published", "m_Added", "m_SlideRolls", "m_SlideWaits",
                         "m_SlideSkips", "m_Slides", "m_BuildingsDestroyed", "m_LiftsClosed", "m_BuildingsCapped", "m_SlideLiftWaits" })
                counters[c.Substring(2)] = (int)HzField(c);
            int hourKey = (int)DayField("m_HourKey");
            return new JObject
            {
                ["on"] = (bool)settings.GetProperty("MountainHazardsOn").GetValue(null), ["avalanches"] = (bool)settings.GetProperty("AvalanchesOn").GetValue(null),
                ["armed"] = (bool)HzField("m_Armed"), ["disabled"] = (bool)HzField("m_Disabled"), ["seenOn"] = (bool)HzField("m_SeenOn"),
                ["seeded"] = (bool)HzField("m_Seeded"), ["naturalDisasters"] = World.GetExistingSystemManaged<CityConfigurationSystem>().naturalDisasters,
                ["lastHour"] = (int)HzField("m_LastHour"), ["hourKey"] = hourKey, ["nextExpiry"] = (int)HzField("m_NextExpiry"),
                ["frame"] = m_Simulation.frameIndex, ["version"] = (int)HzField("m_Version"), ["counters"] = counters, ["debrisLifts"] = lifts,
                ["areas"] = areas, ["trails"] = trails, ["count"] = trails.Count, ["stormHours"] = m_StormSaved.Count,
                ["storm"] = StormState(hourKey),
            };
        }

        private JObject HazardStorm(JObject args)
        {
            HazardSystem();
            var precip = (float[])DayField("m_YearPrecip");
            var ambient = (float[])DayField("m_YearAmbient");
            int hourNow = (int)DayField("m_HourKey");
            if (precip == null || ambient == null || hourNow < 0)
                throw new InvalidOperationException("the year climate table is not sampled yet (run the sim a moment)");
            float p = (float?)args["precip"] ?? 1f, tc = (float?)args["tempC"] ?? -12f;
            int from = (int?)args["from"] ?? -23, hours = (int?)args["hours"] ?? 24;   // 24 snow hours = the full load
            int n = precip.Length;
            var written = new JArray();
            var ringP = (float[])DayField("m_Precip");
            var ringT = (float[])DayField("m_Ambient");
            bool ringValid = (bool)DayField("m_RingValid");
            if (m_RingHour >= 0 && m_RingHour != hourNow)
                ShiftRingSaved(hourNow);
            m_RingHour = hourNow;
            var ring = new JArray();
            for (int k = 0; k < hours; k++)
            {
                int h = ((hourNow + from + k) % n + n) % n;
                if (!m_StormSaved.ContainsKey(h))
                    m_StormSaved[h] = (precip[h], ambient[h]);
                precip[h] = p;
                ambient[h] = tc;
                written.Add(h);
                // the powder ring (newest at 0 = hourNow): only the past 24 h, and only while the ring is sampled
                int age = from + k <= 0 ? -(from + k) : -1;
                if (ringValid && age >= 0 && age < ringP.Length)
                {
                    if (!m_RingSaved.ContainsKey(age))
                        m_RingSaved[age] = (ringP[age], ringT[age]);
                    ringP[age] = p;
                    ringT[age] = tc;
                    ring.Add(age);
                }
            }
            if (ring.Count > 0)
                m_SkiDayType.GetField("m_SnapshotValid", kAny).SetValue(m_SkiDaySystem, false);   // the powder follows at the next pass
            // slot 9: the cloudiness of the same hours (the storm plan's second input) and a replan
            float? cl = (float?)args["cloud"];
            var cloud = (float[])DayField("m_YearCloud");
            if (cl.HasValue && cloud != null)
                foreach (JToken w in written)
                {
                    int h = (int)w;
                    if (h < cloud.Length)
                    {
                        if (!m_CloudSaved.ContainsKey(h))
                            m_CloudSaved[h] = cloud[h];
                        cloud[h] = cl.Value;
                    }
                }
            bool replan = (bool?)args["replan"] ?? cl.HasValue;
            if (replan)
            {
                StormReplan();
                m_StormReplanned = true;
            }
            return new JObject
            {
                ["hourNow"] = hourNow, ["tableHours"] = n, ["written"] = written, ["precip"] = p, ["tempC"] = tc, ["ring"] = ring,
                ["ringValid"] = ringValid, ["cloud"] = cl.HasValue ? (JToken)cl.Value : null, ["replan"] = replan,
            };
        }

        /// <summary>The saved ring entries follow the ring's hourly shift (index + hours passed); those past the ring are dropped (the
        /// storm sample aged out by itself).</summary>
        private void ShiftRingSaved(int hourNow)
        {
            int n = ((float[])DayField("m_YearPrecip"))?.Length ?? 288;
            int passed = ((hourNow - m_RingHour) % n + n) % n;
            var moved = new Dictionary<int, (float p, float t)>();
            foreach (KeyValuePair<int, (float p, float t)> kv in m_RingSaved)
                if (kv.Key + passed < 24)
                    moved[kv.Key + passed] = kv.Value;
            m_RingSaved.Clear();
            foreach (KeyValuePair<int, (float p, float t)> kv in moved)
                m_RingSaved[kv.Key] = kv.Value;
            m_RingHour = hourNow;
        }

        /// <summary>The player's Close on a trail (FlagClosed) through TrailSystem.RequestFeatures, as the hub's feature toggles call it.</summary>
        private JObject HazardClose(JObject args)
        {
            HazardSystem();
            Entity trail = HazardFindTrail((string)args["trail"] ?? throw new ArgumentException("hazard close: trail"));
            bool on = (bool?)args["on"] ?? true;
            Assembly mod = m_HazardType.Assembly;
            Type trails = mod.GetType("SkiResortMod.Systems.TrailSystem") ?? throw new InvalidOperationException("TrailSystem is not loaded");
            int flagClosed = (int)mod.GetType("SkiResortMod.Systems.TrailRules").GetField("FlagClosed", BindingFlags.Static | BindingFlags.Public).GetValue(null);
            byte keepKind = (byte)trails.GetField("KeepKind", BindingFlags.Static | BindingFlags.Public).GetValue(null);
            object sys = World.GetExistingSystemManaged(trails) ?? throw new InvalidOperationException("TrailSystem is not registered");
            trails.GetMethod("RequestFeatures", kAny).Invoke(sys, new object[] { trail, keepKind, flagClosed, on ? flagClosed : 0, "bridge hazard close" });
            return new JObject
            {
                ["trail"] = EntityId(trail), ["name"] = HazardTrailName(trail), ["closed"] = on, ["queued"] = "TrailSystem applies it at its next update",
                ["frame"] = m_Simulation.frameIndex,
            };
        }

        /// <summary>The year table as a fixture CSV (see the file header) and the snow line's numbers.</summary>
        private JObject HazardClimate()
        {
            HazardSystem();
            var precip = (float[])DayField("m_YearPrecip");
            var ambient = (float[])DayField("m_YearAmbient");
            var cloud = (float[])DayField("m_YearCloud");
            if (precip == null || ambient == null)
                throw new InvalidOperationException("the year climate table is not sampled yet (run the sim a moment)");
            int n = precip.Length;
            var sb = new System.Text.StringBuilder("hourIndex,normalizedDate,tempC,precipitation,precipHourMean,cloudiness\n");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int h = 0; h < n; h++)
                sb.Append(h).Append(',').Append(((double)h / n).ToString("F6", inv)).Append(',').Append(ambient[h].ToString("F3", inv)).Append(',')
                  .Append(precip[h].ToString("F4", inv)).Append(',').Append(precip[h].ToString("F4", inv)).Append(',')
                  .Append((cloud != null && h < cloud.Length ? cloud[h] : 0f).ToString("F4", inv)).Append('\n');
            return new JObject
            {
                ["hours"] = n, ["baseHeight"] = (float)DayField("m_BaseHeight"), ["lapsePerM"] = (float)DayField("m_Lapse"),
                ["freezingC"] = (float)DayField("m_Freezing"), ["stormHoursWritten"] = m_StormSaved.Count, ["csv"] = sb.ToString(),
            };
        }

        private JObject HazardCalm()
        {
            HazardSystem();
            var precip = (float[])DayField("m_YearPrecip");
            var ambient = (float[])DayField("m_YearAmbient");
            int restored = 0;
            foreach (KeyValuePair<int, (float p, float t)> kv in m_StormSaved)
            {
                if (precip != null && kv.Key < precip.Length)
                {
                    precip[kv.Key] = kv.Value.p;
                    ambient[kv.Key] = kv.Value.t;
                    restored++;
                }
            }
            m_StormSaved.Clear();
            int ringRestored = 0;
            if (m_RingHour >= 0)
            {
                ShiftRingSaved((int)DayField("m_HourKey"));
                var ringP = (float[])DayField("m_Precip");
                var ringT = (float[])DayField("m_Ambient");
                foreach (KeyValuePair<int, (float p, float t)> kv in m_RingSaved)
                    if (kv.Key < ringP.Length)
                    {
                        ringP[kv.Key] = kv.Value.p;
                        ringT[kv.Key] = kv.Value.t;
                        ringRestored++;
                    }
                if (ringRestored > 0)
                    m_SkiDayType.GetField("m_SnapshotValid", kAny).SetValue(m_SkiDaySystem, false);
            }
            m_RingSaved.Clear();
            m_RingHour = -1;
            var cloud = (float[])DayField("m_YearCloud");
            int cloudRestored = 0;
            foreach (KeyValuePair<int, float> kv in m_CloudSaved)
                if (cloud != null && kv.Key < cloud.Length)
                {
                    cloud[kv.Key] = kv.Value;
                    cloudRestored++;
                }
            m_CloudSaved.Clear();
            bool replan = m_StormReplanned;
            if (replan)
                StormReplan();
            m_StormReplanned = false;
            return new JObject { ["restored"] = restored, ["ringRestored"] = ringRestored, ["cloudRestored"] = cloudRestored, ["replan"] = replan };
        }

        /// <summary>Slot 9: drop the bridge's saved storm originals without writing them (after a fresh load the table is new, so a `calm`
        /// would write the old load's values into it).</summary>
        private JObject HazardForget()
        {
            int n = m_StormSaved.Count + m_RingSaved.Count + m_CloudSaved.Count;
            m_StormSaved.Clear();
            m_RingSaved.Clear();
            m_CloudSaved.Clear();
            m_RingHour = -1;
            m_StormReplanned = false;
            return new JObject { ["forgot"] = n };
        }

        private JObject HazardRearm(JObject args)
        {
            HazardSystem();
            int hours = (int?)args["hours"] ?? 24;
            double framesPerHour = Convert.ToDouble(m_HazardType.Assembly.GetType("SkiResortMod.Systems.AvalancheRules")
                .GetField("FramesPerHour", BindingFlags.Static | BindingFlags.Public).GetValue(null));
            int arm = (int)(m_Simulation.frameIndex - (uint)(hours * framesPerHour));
            var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly(m_HazardCompType));
            int n = 0;
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            {
                MethodInfo set = s_SetComponent.MakeGenericMethod(m_HazardCompType);
                foreach (Entity e in es)
                {
                    object hz = HazardComp(e);
                    m_HazardCompType.GetField("m_ArmFrame").SetValue(hz, arm);
                    set.Invoke(EntityManager, new[] { (object)e, hz });
                    n++;
                }
            }
            return new JObject { ["rearmed"] = n, ["armFrame"] = arm, ["hours"] = hours, ["frame"] = m_Simulation.frameIndex };
        }

        private Entity HazardFindTrail(string key)
        {
            var memo = (IDictionary)HzField("m_Memo");
            if (key.Contains(":"))
                return ParseEntity(key);
            Entity hit = Entity.Null;
            foreach (Entity t in memo.Keys)
            {
                string name = HazardTrailName(t);
                if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase))
                    return t;
                if (hit == Entity.Null && name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                    hit = t;
            }
            return hit != Entity.Null ? hit : throw new ArgumentException($"hazard slide: no trail named like '{key}'");
        }

        /// <summary>The trail's memo aimed for a slide of args.size (default 3), as the game's own slides do.</summary>
        private object HazardAimed(Entity trail, JObject args)
        {
            object facts = ((IDictionary)HzField("m_Memo"))[trail] ?? throw new InvalidOperationException("the trail has no hazard facts yet (wait for the first pass)");
            byte size = (byte)math.clamp((int?)args["size"] ?? 3, 1, 5);
            return HzCall("Aimed", trail, facts, size);
        }

        private JObject HazardSlide(JObject args)
        {
            HazardSystem();
            Entity trail = HazardFindTrail((string)args["trail"] ?? throw new ArgumentException("hazard slide: trail"));
            object m = HazardAimed(trail, args);
            var runout = (float2[])F(m, "Runout");
            if (runout == null || runout.Length == 0)
                throw new InvalidOperationException($"trail {HazardTrailName(trail)} has no slide path (no start zone, no slope or no height data yet)");
            object hz = HazardComp(trail) ?? throw new InvalidOperationException("the trail has no SkiTrailHazard yet (wait for the first pass)");
            Type pb = m_HazardType.GetNestedType("PathBuilding", BindingFlags.NonPublic);
            var destroy = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(pb));
            var lifts = new List<Entity>();
            var occ = new object[] { trail, m, destroy, lifts, null, 0 };
            bool occupied = (bool)HzCall("Occupancy", occ);
            var path = new JArray();
            foreach (object b in destroy)
            {
                var e = (Entity)F(b, "Entity");
                path.Add(new JObject { ["id"] = EntityId(e), ["prefab"] = PrefabNameOf(e), ["ours"] = (bool)F(b, "Ours"), ["station"] = (bool)F(b, "Station"),
                    ["dist"] = Math.Round(Math.Sqrt((float)F(b, "Dist2")), 1) });
            }
            var reply = new JObject
            {
                ["trail"] = EntityId(trail), ["name"] = HazardTrailName(trail), ["occupied"] = occupied, ["why"] = (string)occ[4], ["capped"] = (int)occ[5],
                ["size"] = (byte)F(F(m, "Slide"), "m_Size"), ["maxSizeHere"] = (byte)HzCall("MaxSizeOn", trail, m), ["lengthM"] = (int)F(F(m, "Slide"), "m_LengthCm") / 100.0,
                ["destroy"] = path, ["lifts"] = new JArray(lifts.Select(l => (object)EntityId(l)).ToArray()),
                ["runout"] = new JArray(runout.Select(r => (object)new JArray(Math.Round(r.x, 1), Math.Round(r.y, 1))).ToArray()),
                ["debrisFromM"] = (int)F(m, "DebrisFromCm") / 100.0, ["debrisToM"] = (int)F(m, "DebrisToCm") / 100.0, ["halfWidthM"] = Math.Round((float)F(m, "HalfWidthM"), 1),
            };
            if (occupied || (bool?)args["dry"] == true)
            {
                reply["slid"] = false;
                return reply;
            }
            Type cloudSys = m_HazardType.Assembly.GetType("SkiResortMod.Systems.SkiAvalancheCloudSystem");
            FieldInfo lastCloud = cloudSys?.GetField("LastSummary", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            lastCloud?.SetValue(null, "no cloud request (SkiAvalancheCloudSystem missing?)");
            bool changed = (bool)HzCall("Slide", trail, m, hz, m_Simulation.frameIndex, destroy, lifts, 1.0, 0.0, (int)occ[5]);   // the cap count
            reply["cloud"] = (string)lastCloud?.GetValue(null) ?? "SkiAvalancheCloudSystem not in this build";
            if (changed)
                HzCall("Published");
            reply["slid"] = true;
            reply["changed"] = changed;
            return reply;
        }

        /// <summary>The avalanche cloud's look-test knobs and census (SkiAvalancheCloudSystem / AvalancheCloudAsset by reflection).</summary>
        private JObject HazardCloud(JObject args)
        {
            HazardSystem();
            Assembly mod = m_HazardType.Assembly;
            const BindingFlags st = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            Type sys = mod.GetType("SkiResortMod.Systems.SkiAvalancheCloudSystem") ?? throw new InvalidOperationException("no SkiAvalancheCloudSystem in this build");
            Type rules = mod.GetType("SkiResortMod.Systems.AvalancheCloudRules");
            Type asset = mod.GetType("SkiResortMod.Systems.AvalancheCloudAsset");
            var reply = new JObject();
            if (args["graph"] != null)
                throw new ArgumentException("hazard cloud: no graph A/B since r16 (the cloud is WaterVaporHugeVFX only, the slot 10 pick)");
            if (args["rumble"] != null)
            {
                sys.GetField("RumbleOn", st).SetValue(null, (bool)args["rumble"]);
                reply["rumble"] = (bool)args["rumble"];
            }
            if (args["scale"] != null)
            {
                float mul = (float)args["scale"];
                if (!(mul > 0f && mul <= 20f))
                    throw new ArgumentException("hazard cloud: scale must be in (0, 20]");
                var prefabs = World.GetExistingSystemManaged<Game.Prefabs.PrefabSystem>();
                reply["scaleRows"] = (int)asset.GetMethod("SetScaleMul", st).Invoke(null, new object[] { prefabs, EntityManager, mul });
                reply["scale"] = mul;
            }
            object current = sys.GetProperty("Current", st)?.GetValue(null);
            reply["census"] = current != null ? (string)sys.GetMethod("Census", kAny).Invoke(current, null) : "SkiAvalancheCloudSystem not created";
            reply["graph"] = (string)rules.GetField("Graph", st)?.GetValue(null) ?? "unknown (older build)";
            reply["last"] = (string)sys.GetField("LastSummary", st).GetValue(null);
            return reply;
        }

        private JObject HazardDestroy(JObject args)
        {
            Entity b = ParseEntity((string)args["id"] ?? throw new ArgumentException("hazard destroy: id"));
            if (!EntityManager.HasComponent<Game.Buildings.Building>(b))
                throw new ArgumentException($"{EntityId(b)} is not a building");
            // refuse what vanilla would skip, reply the facts, and watch the result (TestBridgeSystem.HazardDestroy.cs)
            if (EntityManager.HasComponent<Game.Common.Destroyed>(b) || EntityManager.HasComponent<Game.Tools.Temp>(b) || EntityManager.HasComponent<Game.Common.Deleted>(b))
                throw new ArgumentException($"hazard destroy: {EntityId(b)} {PrefabNameOf(b)} is already Destroyed, or Temp, or Deleted: vanilla would skip it");
            JObject facts = DestroyFacts(b);
            EntityArchetype dmg = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Damage>());
            EntityArchetype des = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Destroy>());
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(dmg, created);
                EntityManager.SetComponentData(created[0], new Game.Objects.Damage(b, new float3(1f, 0f, 0f)));
                EntityManager.CreateEntity(des, created);
                EntityManager.SetComponentData(created[0], new Game.Objects.Destroy(b, Entity.Null));
            }
            WatchDestroy(b, facts);
            return new JObject { ["id"] = EntityId(b), ["prefab"] = PrefabNameOf(b), ["events"] = "Damage + Destroy queued (vanilla applies them in Modification2)",
                ["facts"] = facts, ["check"] = $"watched for {DestroyWatchFrames} UI frames: one bridge log line, or {{op:\"hazard\",action:\"destroyCheck\",id:\"{EntityId(b)}\"}}" };
        }
    }
}
