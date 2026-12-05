// tools/testbridge/TestBridgeSystem.DayLedger.cs - the `dayLedger` op (1.1 hub life, H-B round): the resort day ledger's DevRead, by
// reflection, so a test checks the `skiDay` binding's numbers in one call (T342 report, check 2: the sum of levels equals skiers, rides
// against skiers, the vertical grows). Read-only. The ledger is memory only: nothing here changes a save.
//
// The `dayKill` op (test slot 3, D3): forces ONE real exception inside a day ledger hook, so the kill switch path runs as it would in
// play: the hook's own catch calls Fail, which logs one "!!!" line and turns the ledger off until the next load. How: the station map
// field (m_StationSign) is set to null for the length of one NoteSkier call on the main thread, then put back in a finally. The hook
// reads that map after EnsureDay, so the NullReferenceException is thrown inside the hook's try. Nothing else is touched, nothing is
// saved (the ledger is memory only), and the next load re-arms the ledger. Refused while the ledger is not ready.
//
// The `lodgeSeats` op (r9, test slot 3 H): SkiDayLunchShareSystem.DevRead, by reflection. The Lodge seats fold's numbers per lodge and
// their age: seatAgeFrames (since the lunch system read them: a job pass, or the paused read when `fresh`) and shownAgeFrames (since the
// numbers the hub fold shows were read). Read-only, memory only.
using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const BindingFlags DayFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>SkiResortDaySystem.DevRead() as JSON: `ready`, the ledger's counts, its [cost] numbers and one `rows` entry per area.</summary>
        private JObject DayLedgerCommand()
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiResortDaySystem")
                ?? throw new InvalidOperationException("SkiResortDaySystem not found (the mod is older than 1.1 T342)");
            object ledger = World.GetExistingSystemManaged(type)
                ?? throw new InvalidOperationException("SkiResortDaySystem is not registered");
            MethodInfo read = type.GetMethod("DevRead", DayFlags, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("SkiResortDaySystem has no DevRead (the mod is older than this bridge)");
            JObject result = JObject.Parse((string)read.Invoke(ledger, null));
            result["frame"] = m_Simulation.frameIndex;
            return result;
        }

        /// <summary>SkiDayLunchShareSystem.DevRead() as JSON (r9 slot 3 H): the fold's numbers per lodge and their age in sim frames.</summary>
        private JObject LodgeSeatsCommand()
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiDayLunchShareSystem")
                ?? throw new InvalidOperationException("SkiDayLunchShareSystem not found (the mod is older than 1.0.5)");
            object lunch = World.GetExistingSystemManaged(type)
                ?? throw new InvalidOperationException("SkiDayLunchShareSystem is not registered");
            MethodInfo read = type.GetMethod("DevRead", DayFlags, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("SkiDayLunchShareSystem has no DevRead (the mod is older than r9)");
            return JObject.Parse((string)read.Invoke(lunch, null));
        }

        /// <summary>D3: one real exception inside the NoteSkier hook (see the header). Replies the ledger's Ready and m_Disabled before
        /// and after, and whether the map field was put back.</summary>
        private JObject DayKillCommand()
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiResortDaySystem")
                ?? throw new InvalidOperationException("SkiResortDaySystem not found");
            object ledger = World.GetExistingSystemManaged(type)
                ?? throw new InvalidOperationException("SkiResortDaySystem is not registered");
            PropertyInfo ready = type.GetProperty("Ready", DayFlags)
                ?? throw new InvalidOperationException("SkiResortDaySystem has no Ready property");
            FieldInfo disabled = type.GetField("m_Disabled", DayFlags)
                ?? throw new InvalidOperationException("SkiResortDaySystem has no m_Disabled field");
            FieldInfo map = type.GetField("m_StationSign", DayFlags)
                ?? throw new InvalidOperationException("SkiResortDaySystem has no m_StationSign field");
            MethodInfo hook = type.GetMethod("NoteSkier", DayFlags)
                ?? throw new InvalidOperationException("SkiResortDaySystem has no NoteSkier hook");
            bool readyBefore = (bool)ready.GetValue(ledger);
            bool disabledBefore = (bool)disabled.GetValue(ledger);
            if (!readyBefore)
                throw new InvalidOperationException($"the day ledger is not ready (disabled {disabledBefore}); load a save and run the sim first");
            object saved = map.GetValue(ledger);
            string invokeError = null;
            map.SetValue(ledger, null);
            try
            {
                hook.Invoke(ledger, new object[] { Entity.Null, Entity.Null, 0, false, false });
            }
            catch (TargetInvocationException e)
            {
                invokeError = e.InnerException?.GetType().Name + ": " + e.InnerException?.Message;   // the hook's catch missed it
            }
            finally
            {
                map.SetValue(ledger, saved);
            }
            return new JObject
            {
                ["hook"] = "NoteSkier",
                ["readyBefore"] = readyBefore,
                ["disabledBefore"] = disabledBefore,
                ["readyAfter"] = (bool)ready.GetValue(ledger),
                ["disabledAfter"] = (bool)disabled.GetValue(ledger),
                ["mapRestored"] = ReferenceEquals(map.GetValue(ledger), saved),
                ["escaped"] = invokeError,
                ["frame"] = m_Simulation.frameIndex,
            };
        }
    }
}
