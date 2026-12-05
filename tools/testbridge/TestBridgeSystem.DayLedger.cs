// tools/testbridge/TestBridgeSystem.DayLedger.cs - the `dayLedger` op (1.1 hub life, H-B round): the resort day ledger's DevRead, by
// reflection, so a test checks the `skiDay` binding's numbers in one call (T342 report, check 2: the sum of levels equals skiers, rides
// against skiers, the vertical grows). Read-only. The ledger is memory only: nothing here changes a save.
using System;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>SkiResortDaySystem.DevRead() as JSON: `ready`, the ledger's counts, its [cost] numbers and one `rows` entry per area.</summary>
        private JObject DayLedgerCommand()
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiResortDaySystem")
                ?? throw new InvalidOperationException("SkiResortDaySystem not found (the mod is older than 1.1 T342)");
            object ledger = World.GetExistingSystemManaged(type)
                ?? throw new InvalidOperationException("SkiResortDaySystem is not registered");
            MethodInfo read = type.GetMethod("DevRead", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("SkiResortDaySystem has no DevRead (the mod is older than this bridge)");
            JObject result = JObject.Parse((string)read.Invoke(ledger, null));
            result["frame"] = m_Simulation.frameIndex;
            return result;
        }
    }
}
