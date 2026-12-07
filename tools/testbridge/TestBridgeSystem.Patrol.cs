// 1.1 T319 dev op on the ski patrol sweep at closing (SkiPatrolSweepSystem, reflection: the bridge does not reference the mod). Dev bridge
// code, never player code.
// Op {op:"patrol"} (action "read", the only one): SkiPatrolSweepSystem.DevRead. Per area: phase, close hour, board and sweep windows. Per
// patroller: citizen, creature, stage (Called, Taken, Done, Lost), lift, trails swept, workerKept / hadHome / home (the job and home
// check). Per trail: state (Unswept, Claimed, Swept, Closed). Totals workersKept, homesKept, the custody and carrier counters and the
// pass cost (costMaxMs, callMaxMs).

using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object m_PatrolSystem;
        private Type m_PatrolType;

        private JObject PatrolCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            if (action != "read")
                throw new ArgumentException($"patrol: unknown action {action} (read)");
            if (m_PatrolSystem == null)
            {
                m_PatrolType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiPatrolSweepSystem")).FirstOrDefault(t => t != null)
                    ?? throw new InvalidOperationException("SkiPatrolSweepSystem is not loaded (the mod is older than 1.1 T319)");
                m_PatrolSystem = World.GetExistingSystemManaged(m_PatrolType) ?? throw new InvalidOperationException("SkiPatrolSweepSystem is not registered");
            }
            MethodInfo m = m_PatrolType.GetMethod("DevRead", BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException("SkiPatrolSweepSystem has no public method DevRead (the mod is older than this bridge)");
            return JObject.Parse((string)m.Invoke(m_PatrolSystem, null));
        }
    }
}
