using System;
using System.Reflection;
using Game.Simulation;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>Read-only: what the mod bills for its runs right now (monthly rate by feature, runs and cat tracks apart) and what it
        /// has debited since the load. Reads SkiRunUpkeepSystem by reflection, so it works on any installed mod build that has it.</summary>
        private JObject UpkeepCommand()
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiRunUpkeepSystem");
            object upkeep = type != null ? World.GetExistingSystemManaged(type) : null;
            if (upkeep == null)
                throw new InvalidOperationException("SkiRunUpkeepSystem not found (is Modular Ski Resort loaded?)");

            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            JObject Sum(string method)
            {
                object sum = type.GetMethod(method, any, null, Type.EmptyTypes, null).Invoke(upkeep, null);
                var o = new JObject();
                foreach (FieldInfo field in sum.GetType().GetFields())
                    o[field.Name] = Math.Round((float)field.GetValue(sum), 3);
                return o;
            }

            int daysPerYear = Math.Max(1, m_Time.daysPerYear);
            return new JObject
            {
                ["frame"] = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex,
                ["monthFrames"] = Game.Simulation.TimeSystem.kTicksPerDay * (double)daysPerYear / 12,
                ["debited"] = (long)type.GetProperty("DebitedThisLoad", any).GetValue(upkeep),
                ["monthlyRate"] = Math.Round((float)type.GetProperty("LastMonthlyRate", any).GetValue(upkeep), 2),
                ["idle"] = (string)type.GetProperty("IdleReason", any).GetValue(upkeep),
                ["runs"] = Sum("PisteUpkeepSum"),
                ["tracks"] = Sum("TrackUpkeepSum"),
            };
        }
    }
}
