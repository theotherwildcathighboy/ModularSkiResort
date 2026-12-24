// tools/testbridge/TestBridgeSystem.Summer.cs - the season and money ops (summer, ledgerAdd, rider partylist). Dev bridge code, never
// player code. None of them is safe to save after: a test that uses one of them never saves the city again (load the save fresh instead).
//
// `summer` {date (0.55 = mid July), removeSnow (true)}: puts the game in summer on the game's own paths (decompile 1.7.0f1):
//   1. the calendar: TimeSystem.DebugAdvanceTime in whole game days (one game day is one month, 1440 minutes, TimeSystem.cs:155-161)
//      until the month of `date`, so the hour of the day stays. TimeSystem.normalizedDate (the mod's month keys) and
//      ClimateSystem.currentDate (its OverridableProperty defaults to TimeSystem.normalizedDate, ClimateSystem.cs:453) then agree.
//   2. the climate overrides of the `climate` op (date, temperature, precipitation, cloudiness) are handed back to the simulation, so
//      the season (ClimatePrefab.FindSeasonByTime, ClimateSystem.cs:656-661) and the temperature are the climate's own for that date.
//   3. removeSnow: SnowSystem.DebugReset, the debug menu's "Remove snow" button (DebugSystem.cs:2291-2294, SnowSystem.cs:280-286): the
//      reset kernel on both snow height textures. A month of summer melt in one frame. Then the mod's own snow goes too (args
//      runSnow:false skips it): the legacy run entries and cat track packs (`runSnow` {cm:0}) and the 1.1 trails' per-segment model
//      (TrailSnowSystem.DevClearSnow, with its self-check: trailsCleared, trailSelfCheck in the reply).
//   It replies the date, month, season name and temperature before and after. Citizens age across the jump (see the `time` op).
//   The jump, the season and the snow are saved values of the city: never save after this op.
// `ledgerAdd` {lessonIncome (credits, > 0), sign (an entity index of a Welcome Sign, default the first live sign)}: the short money form
//   check. SkiGuestCounterSystem.Ledger.AddLessons(sign, 0, lessonIncome) by reflection: the month's lesson income rises, so the hub's
//   NetMonth (the Finances tile) rises by the same amount. The ledger is a saved value: never save after this op.
// `rider partylist` (TestBridgeSystem.Rider.cs dispatches it): every family in custody, read from SkiRiderSystem.m_Parties by
//   reflection. Per party: id, size, waiting and its age, boarding base, rerouted and its age, home wait; per member: creature, custody
//   state, host (station or carrier), vehicle prefab, boarded age, day / leaving, position. Read-only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Creatures;
using Game.Simulation;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const BindingFlags SummerFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private JObject CalendarState()
        {
            return new JObject
            {
                ["normalizedDate"] = Math.Round(m_Time.normalizedDate, 4),
                ["month"] = (int)Math.Floor(m_Time.normalizedDate * 12f) % 12 + 1,
                ["dateTime"] = m_Time.GetCurrentDateTime().ToString("yyyy-MM-dd HH:mm"),
                ["season"] = m_Climate.currentSeasonName,
                ["climateDate"] = Math.Round((float)m_Climate.currentDate, 4),
                ["temperature"] = Math.Round((float)m_Climate.temperature, 2),
                ["climateOverrides"] = new JObject
                {
                    ["date"] = m_Climate.currentDate.overrideState,
                    ["temperature"] = m_Climate.temperature.overrideState,
                    ["precipitation"] = m_Climate.precipitation.overrideState,
                    ["cloudiness"] = m_Climate.cloudiness.overrideState,
                },
            };
        }

        private JObject SummerCommand(JObject args)
        {
            float target = args["date"] != null ? (float)args["date"] : 0.55f;
            target -= (float)Math.Floor(target);
            bool removeSnow = args["removeSnow"] == null || (bool)args["removeSnow"];
            JObject before = CalendarState();
            int fromMonth = (int)Math.Floor(m_Time.normalizedDate * 12f) % 12;
            int toMonth = (int)Math.Floor(target * 12f) % 12;
            int days = ((toMonth - fromMonth) % 12 + 12) % 12;
            for (int d = 0; d < days; d++)
                m_Time.DebugAdvanceTime(1440);   // one game day = one month (TimeSystem.cs:159: minutes * 262144 / 1440 frames)
            m_Time.Update();
            m_Climate.currentDate.overrideState = false;
            m_Climate.temperature.overrideState = false;
            m_Climate.precipitation.overrideState = false;
            m_Climate.cloudiness.overrideState = false;
            bool reset = false;
            if (removeSnow)
            {
                SnowSystem snow = World.GetExistingSystemManaged<SnowSystem>();
                if (snow != null && snow.Loaded)
                {
                    snow.DebugReset();
                    reset = true;
                }
            }
            // The mod keeps its own run snow (m_RunSnow, up to 4,096 frames per snapshot, and a cat track's made snow) beside the game's
            // texture; DebugReset leaves it at the winter value, so July rows stayed open at 150+ cm. With the snow removed, set it to the summer
            // state too (runSnow {cm: 0}; "runSnow": false in the args skips it). Bridge only: no player path reads this op.
            int runEntries = -1, trackPacks = -1;
            bool setRunSnow = reset && (args["runSnow"] == null || (bool)args["runSnow"]);
            if (setRunSnow)
            {
                try
                {
                    JObject rs = RunSnowSetCommand(new JObject { ["cm"] = 0f });
                    runEntries = (int)rs["runEntries"];
                    trackPacks = (int)rs["trackPacks"];
                }
                catch (Exception e)
                {
                    Mod.Log.Warn($"summer: the run snow could not be set to the summer state: {e.Message}");
                }
            }
            // The 1.1 trails keep their snow in their own per-segment model (TrailSnowSystem), not in m_RunSnow: clear it too, so they read
            // closed in July (TrailSnowSystem.DevClearSnow: made pack and natural snow to 0, Closed, written through, then its self-check
            // reads every trail back through GetRunSnow, the saved buffer and the open bit). -1 = not run.
            int trailsCleared = -1, trailDeepestCm = -1, trailFaults = -1;
            string trailDetail = "";
            if (setRunSnow)
            {
                try
                {
                    Type tsType = FindTypeByName("SkiResortMod.Systems.TrailSnowSystem")
                        ?? throw new InvalidOperationException("TrailSnowSystem not found (the mod is older than 1.1)");
                    object ts = World.GetExistingSystemManaged(tsType)
                        ?? throw new InvalidOperationException("TrailSnowSystem is not registered");
                    MethodInfo clear = tsType.GetMethod("DevClearSnow", SummerFlags)
                        ?? throw new InvalidOperationException("TrailSnowSystem has no DevClearSnow (the mod's seam changed: update this op)");
                    object[] a = { 0, 0, null };
                    trailsCleared = (int)clear.Invoke(ts, a);
                    trailDeepestCm = (int)a[0];
                    trailFaults = (int)a[1];
                    trailDetail = (string)a[2] ?? "";
                }
                catch (Exception e)
                {
                    trailDetail = e.InnerException?.Message ?? e.Message;
                    Mod.Log.Warn($"summer: the trails' snow could not be cleared: {trailDetail}");
                }
            }
            Mod.Log.Info($"summer: advanced {days} game day(s) (months) from month {fromMonth + 1} to {toMonth + 1}, climate overrides off, " +
                         $"snow removed {reset}, mod run snow set to 0 cm ({runEntries} run entr(ies), {trackPacks} cat track pack(s); -1 = not set), " +
                         $"{trailsCleared} trail(s) cleared (deepest {trailDeepestCm} cm before), trail self-check " +
                         (trailFaults == 0 ? "pass" : trailFaults < 0 ? "not run" : $"FAIL on {trailFaults}") +
                         (trailDetail.Length > 0 ? $" ({trailDetail})" : "") + ". Never save after this op.");
            return new JObject
            {
                ["before"] = before,
                ["daysAdvanced"] = days,
                ["snowRemoved"] = reset,
                ["runSnowSet"] = runEntries >= 0,
                ["runEntries"] = runEntries,
                ["trackPacks"] = trackPacks,
                ["trailsCleared"] = trailsCleared,
                ["trailDeepestCmBefore"] = trailDeepestCm,
                ["trailSelfCheck"] = new JObject
                {
                    ["pass"] = trailFaults == 0,
                    ["failures"] = trailFaults,
                    ["detail"] = trailDetail,
                },
                ["after"] = CalendarState(),
                ["note"] = "the season shows in the climate after the next sim frames; never save after this op",
            };
        }

        private JObject LedgerAddCommand(JObject args)
        {
            long income = args["lessonIncome"] != null ? (long)args["lessonIncome"] : 0L;
            if (income <= 0)
                throw new ArgumentException("lessonIncome must be > 0");
            Type counterType = FindTypeByName("SkiResortMod.Systems.SkiGuestCounterSystem")
                ?? throw new InvalidOperationException("SkiGuestCounterSystem not found");
            object counter = World.GetExistingSystemManaged(counterType)
                ?? throw new InvalidOperationException("SkiGuestCounterSystem is not registered");
            object ledger = counterType.GetProperty("Ledger", SummerFlags)?.GetValue(counter)
                ?? throw new InvalidOperationException("SkiGuestCounterSystem has no Ledger");
            var signs = counterType.GetProperty("LiveSigns", SummerFlags)?.GetValue(counter) as IReadOnlyList<Entity>
                ?? throw new InvalidOperationException("SkiGuestCounterSystem has no LiveSigns");
            if (signs.Count == 0)
                throw new InvalidOperationException("no live Welcome Sign (the counter has not rebuilt yet: run the sim)");
            Entity sign = signs[0];
            if (args["sign"] != null)
            {
                int index = (int)args["sign"];
                sign = signs.FirstOrDefault(s => s.Index == index);
                if (sign == Entity.Null)
                    throw new ArgumentException($"sign {index} is not a live sign of the counter");
            }
            Type refType = FindTypeByName("SkiResortMod.Systems.EntityRef")
                ?? throw new InvalidOperationException("EntityRef not found");
            object sref = Activator.CreateInstance(refType, sign.Index, sign.Version);
            Type ledgerType = ledger.GetType();
            MethodInfo add = ledgerType.GetMethod("AddLessons", SummerFlags)
                ?? throw new InvalidOperationException("SkiResortLedger has no AddLessons");
            MethodInfo tryGet = ledgerType.GetMethod("TryGet", SummerFlags);
            long LessonIncome()
            {
                object[] a = { sref, null };
                if (tryGet == null || !(bool)tryGet.Invoke(ledger, a))
                    return -1L;
                object entry = a[1];
                object month = entry.GetType().GetField("This").GetValue(entry);
                return (long)month.GetType().GetField("LessonIncome").GetValue(month);
            }
            long before = LessonIncome();
            add.Invoke(ledger, new object[] { sref, 0, income });
            long after = LessonIncome();
            Mod.Log.Info($"ledgerAdd: sign {sign.Index}:{sign.Version} lesson income {before} -> {after} (+{income}). Never save after this op.");
            return new JObject
            {
                ["sign"] = EntityId(sign),
                ["lessonIncomeBefore"] = before,
                ["lessonIncomeAfter"] = after,
                ["note"] = "the hub's NetMonth follows at the next stats rebuild; never save after this op",
            };
        }

        private JObject RiderPartyList()
        {
            object system = RiderSystem();
            FieldInfo partiesField = m_RiderType.GetField("m_Parties", SummerFlags)
                ?? throw new InvalidOperationException("SkiRiderSystem has no m_Parties (the mod is older than T335)");
            FieldInfo ridersField = m_RiderType.GetField("m_Riders", SummerFlags)
                ?? throw new InvalidOperationException("SkiRiderSystem has no m_Riders");
            var parties = (IDictionary)partiesField.GetValue(system);
            var riders = (IDictionary)ridersField.GetValue(system);
            uint now = m_Simulation.frameIndex;
            var list = new JArray();
            foreach (DictionaryEntry de in parties)
            {
                object p = de.Value;
                Type pt = p.GetType();
                T F<T>(string name) => (T)pt.GetField(name).GetValue(p);
                var members = (IList)pt.GetField("Members").GetValue(p);
                var mj = new JArray();
                foreach (object o in members)
                {
                    var m = (Entity)o;
                    var row = new JObject { ["creature"] = EntityId(m) };
                    if (EntityManager.Exists(m) && EntityManager.HasComponent<OTransform>(m))
                    {
                        var pos = EntityManager.GetComponentData<OTransform>(m).m_Position;
                        row["pos"] = new JArray(Math.Round(pos.x, 1), Math.Round(pos.y, 1), Math.Round(pos.z, 1));
                    }
                    if (EntityManager.Exists(m) && EntityManager.HasComponent<CurrentVehicle>(m))
                    {
                        Entity v = EntityManager.GetComponentData<CurrentVehicle>(m).m_Vehicle;
                        row["vehicle"] = EntityId(v);
                        row["vehiclePrefab"] = PrefabNameOf(v);
                    }
                    if (riders.Contains(m))
                    {
                        object r = riders[m];
                        Type rt = r.GetType();
                        object V(string name) => rt.GetField(name).GetValue(r);
                        var host = (Entity)V("Host");
                        row["state"] = V("State").ToString();
                        row["host"] = EntityId(host);
                        row["hostPrefab"] = PrefabNameOf(host);
                        uint boarded = (uint)V("BoardedAt");
                        row["boardedAge"] = boarded == 0 ? -1 : (long)(now - boarded);
                        row["day"] = (bool)V("Day");
                        row["leaving"] = (bool)V("Leaving");
                        row["homeWait"] = (bool)V("HomeWait");
                    }
                    else
                        row["state"] = "out of custody";
                    mj.Add(row);
                }
                bool waiting = F<bool>("Waiting");
                bool rerouted = F<bool>("Rerouted");
                var boardingAt = F<Entity>("BoardingAt");
                list.Add(new JObject
                {
                    ["id"] = F<int>("Id"),
                    ["size"] = members.Count,
                    ["lodge"] = EntityId(F<Entity>("Lodge")),
                    ["waiting"] = waiting,
                    ["waitAge"] = waiting ? (long)(now - F<uint>("WaitSince")) : -1,
                    ["boardingAt"] = boardingAt == Entity.Null ? null : EntityId(boardingAt),
                    ["rerouted"] = rerouted,
                    ["reroutedAge"] = rerouted ? (long)(now - F<uint>("ReroutedAt")) : -1,
                    ["homeWait"] = F<bool>("HomeWait"),
                    ["leaving"] = F<bool>("Leaving"),
                    ["members"] = mj,
                });
            }
            return new JObject { ["frame"] = now, ["parties"] = list.Count, ["list"] = list };
        }
    }
}
