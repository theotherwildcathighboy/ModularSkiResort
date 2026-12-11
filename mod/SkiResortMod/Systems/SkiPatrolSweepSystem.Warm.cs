// SkiPatrolSweepSystem.Warm (r22, test slot 14 item 5): the call slices' first-use cost and the patrollers' live place.
// Why (slot 14 logs): the first call slice after a load took 5.68 ms; the later slices of the same call stayed near 0.1 ms. Corwen has 5
// lift tops, so the call runs 6 or more slices over 6 or more passes, and only the first slices after the load were slow. A cost that
// comes once per process and per code path is first-use cost (the T349 pattern, SkiWarmUp header; the lunch path's r12 precedent).
// The first frames after a load also sync jobs and fill cold caches (SkiCarrierSystem.CopyOpenRunsAt: m_Job.Complete, the top caches).
// What: (1) at the first Game-mode preload, SkiWarmUp walks the call tree of this system and the pure patrol rules on a worker thread,
// once per process (WarmWalk; no log line, `patrol read` "warm"). Nothing runs, nothing is written. (2) No call slice in the first
// PatrolSweepRules.LoadSettlePasses passes after a load (longer while the warm-up runs, at most LoadSettleMaxPasses).
// (3) The slowest slice per call step (plan, runs, staff, send) in the [call] line and `patrol read` ("callStepMaxMs"), so a slow
// step is named, not guessed.
// Live place (slot 14: patrollers "invisible" 22:00-23:07 with CurrentVehicle set): SkiRiderComposeSystem skips a rider that is not
// drawn (CullingInfo index 0), so an undrawn rider's own Transform is stale; the old pp14 read sampled that Transform and saw a static
// point while the patrollers skied 1.2 km down far from the camera. `patrol read` now reports each patroller's place from its vehicle
// chain ("pos": the vehicle's Transform), what it is on ("on": line / vehicle / foot) and whether body and vehicle are drawn.
// Main thread, except the warm-up's worker.

using System.Globalization;
using System.Text;
using Colossal.Entities;
using Game;
using Game.Creatures;
using Game.Rendering;
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiPatrolSweepSystem
    {
        private static readonly WarmWalk s_Warm =
            new WarmWalk("Patrol [warm]: the patrol sweep's call tree", typeof(SkiPatrolSweepSystem), typeof(PatrolSweepRules));

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            SkipUnloadedSweep();   // r86: an unfinished sweep of the save being left writes one "skipped" line (never throws)
            if (mode != GameMode.Game)
                return;
            s_Warm.Start();
        }

        /// <summary>For `patrol read`: pending (the walk runs), or the warm-up's result line.</summary>
        private static string PatrolWarmState() =>
            !s_Warm.Done ? "pending" : (s_Warm.Text ?? "done").Replace("\\", "/").Replace("\"", "'");

        private string StepMaxText() =>
            string.Format(CultureInfo.InvariantCulture, "plan {0:0.###}, runs {1:0.###}, staff {2:0.###}, send {3:0.###}",
                m_StepMaxMs[(int)CallStep.None], m_StepMaxMs[(int)CallStep.Runs], m_StepMaxMs[(int)CallStep.Staff], m_StepMaxMs[(int)CallStep.Send]);

        private string StepMaxJson() =>
            string.Format(CultureInfo.InvariantCulture, "\"plan\":{0:0.####},\"runs\":{1:0.####},\"staff\":{2:0.####},\"send\":{3:0.####}",
                m_StepMaxMs[(int)CallStep.None], m_StepMaxMs[(int)CallStep.Runs], m_StepMaxMs[(int)CallStep.Staff], m_StepMaxMs[(int)CallStep.Send]);

        /// <summary>r22: a patroller's live place as JSON members (leading comma): "on" (line / the vehicle's prefab / foot / gone), "pos"
        /// (its vehicle's Transform, else its own), "drawn" (the body's CullingInfo index is set), "vehicleDrawn".</summary>
        private string LiveJson(Entity body)
        {
            EntityManager em = EntityManager;
            if (body == Entity.Null || !em.Exists(body))
                return ",\"on\":\"gone\"";
            string on = "foot";
            Entity at = body;
            if (em.TryGetComponent(body, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle))
            {
                at = cv.m_Vehicle;
                on = m_Riders.PatrolInLine(body) ? "line" : Name(cv.m_Vehicle);
            }
            var sb = new StringBuilder(",\"on\":\"").Append(on).Append('"');
            if (em.TryGetComponent(at, out Transform t))
                sb.Append(string.Format(CultureInfo.InvariantCulture, ",\"pos\":[{0:0.#},{1:0.#},{2:0.#}]", t.m_Position.x, t.m_Position.y, t.m_Position.z));
            sb.Append(",\"drawn\":").Append(Drawn(body) ? "true" : "false");
            if (at != body)
                sb.Append(",\"vehicleDrawn\":").Append(Drawn(at) ? "true" : "false");
            return sb.ToString();
        }

        private bool Drawn(Entity e) => EntityManager.TryGetComponent(e, out CullingInfo c) && c.m_CullingIndex != 0;
    }
}
