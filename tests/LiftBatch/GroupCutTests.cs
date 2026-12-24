// The group cut (SkiGroupCutSystem, SkiRiderSystem.CutFromGroups, gate GROUPCUT): a walking follower never boards a vehicle that vanilla's
// boarding job cannot read (EngineNotes/SkiGroupCutSystem.md). Pure rules in SkiPartyRules.
// - GC-1 Unboardable: our vehicles (no Passenger buffer), a controlled vehicle whose controller has none, vanilla vehicles
// - GC-2 CutsFollower / CutResetsPath: which groups are cut, which follower's path is reset
// - GC-3 VehicleGone / CutsOnVehicleGone: a removed vehicle, with the control run without the cut (a follower boards the gone vehicle)
// - GC-4 GoneLogs: a few lines per game day
// - GC-SRC the phase, the change filter and full pass, the removed vehicles before the gate, the writer's shape, the gate rule

using System;
using System.IO;
using SkiResortMod.Systems;
using P = SkiResortMod.Systems.SkiPartyRules;

namespace LiftBatch
{
    public static class GroupCutTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "groupcut/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Unboardable();
            Cuts();
            VehicleGone();
            GoneLines();
            Sources();
        }

        // GC-1
        private static void Unboardable()
        {
            Check(!P.Unboardable(false, false, false, false), "GC-1", "a walker sits in no vehicle: boardable question does not arise");
            Check(P.Unboardable(true, false, false, false), "GC-1", "our custody vehicle (anchor, chair, cabin, carriage, ski carrier): no Passenger buffer");
            Check(!P.Unboardable(true, true, false, false), "GC-1", "a vanilla car, bus or taxi: it has the buffer");
            Check(P.Unboardable(true, true, true, false), "GC-1", "vanilla boards the controller (ResidentAISystem.cs:1392-1399): a controller without the buffer");
            Check(!P.Unboardable(true, true, true, true), "GC-1", "a train car whose controller has the buffer");
            Check(P.Unboardable(true, false, true, true), "GC-1", "the vehicle itself has no buffer: unboardable whatever its controller");
        }

        // GC-2
        private static void Cuts()
        {
            Check(!P.CutsFollower(false, false), "GC-2", "a vanilla walking group (nobody in our vehicle): left alone");
            Check(P.CutsFollower(false, true), "GC-2", "a walking follower of a seated leader: cut (it would board our vehicle: the crash)");
            Check(P.CutsFollower(true, false), "GC-2", "a seated follower of a walking leader: cut (vanilla would walk it out under custody)");
            Check(P.CutsFollower(true, true), "GC-2", "both seated: cut");
            Check(P.CutResetsPath(false) && !P.CutResetsPath(true), "GC-2",
                  "a walking follower gets vanilla's RemoveGroupMember path reset; a seated one keeps its path (custody owns it)");
        }

        private struct Body
        {
            public bool Resident, InVehicle;

            public Body(bool resident, bool inVehicle)
            {
                Resident = resident;
                InVehicle = inVehicle;
            }
        }

        /// <summary>The followers that vanilla lets board (ResidentAISystem.cs:1386-1401, no Exists check) after the cut, or without it.</summary>
        private static int BoardsGone(Body[] followers, bool leaderVehicleGone, bool withCut)
        {
            int n = 0;
            foreach (Body f in followers)
                if (leaderVehicleGone && f.Resident && !f.InVehicle && !(withCut && P.CutsOnVehicleGone(leaderVehicleGone, f.Resident, f.InVehicle)))
                    n++;
            return n;
        }

        // GC-3
        private static void VehicleGone()
        {
            Check(!P.VehicleGone(false, false, false, false), "GC-3", "a walking leader: nobody boards");
            Check(!P.VehicleGone(true, true, false, false), "GC-3", "the leader's taxi stands: the family gets in as always");
            Check(P.VehicleGone(true, false, false, false), "GC-3", "the leader's taxi is removed");
            Check(!P.VehicleGone(true, true, true, true), "GC-3", "a train car and its engine stand");
            Check(P.VehicleGone(true, true, true, false), "GC-3", "only the controller is removed: vanilla boards the controller");
            Check(P.VehicleGone(true, false, true, true), "GC-3", "only the car itself is removed: vanilla reads the leader's own car as well");
            Check(P.CutsOnVehicleGone(true, true, false), "GC-3", "a walking resident of a leader whose vehicle is gone: cut");
            Check(!P.CutsOnVehicleGone(false, true, false), "GC-3", "the vehicle stands: no cut");
            Check(!P.CutsOnVehicleGone(true, true, true), "GC-3", "a follower that already sits in a vehicle boards nothing: vanilla removes it");
            Check(!P.CutsOnVehicleGone(true, false, false), "GC-3", "a pet: its boarding checks the buffer first");
            // the crash of the field dump: a leader in a removed vehicle, three members still to board; one more sits, and a dog
            var family = new[] { new Body(true, false), new Body(true, false), new Body(true, false), new Body(true, true), new Body(false, false) };
            Check(BoardsGone(family, true, false) == 3, "GC-3", "control without the cut: three followers board the removed vehicle");
            Check(BoardsGone(family, true, true) == 0, "GC-3", "with the cut: nobody boards it");
            int cut = 0;
            foreach (Body f in family)
                if (P.CutsOnVehicleGone(true, f.Resident, f.InVehicle))
                    cut++;
            Check(cut == 3, "GC-3", $"exactly the three walking residents are cut, not {cut}");
            Check(!P.CutsFollower(P.Unboardable(false, false, false, false), P.Unboardable(true, true, false, false)), "GC-3",
                  "the Passenger buffer rule alone does not see a removed taxi (it had the buffer)");
        }

        // GC-4
        private static void GoneLines()
        {
            uint day = 0;
            int lines = 0, written = 0;
            for (uint i = 0; i < 40; i++)
                if (P.GoneLogs(1000u + i, ref day, ref lines))
                    written++;
            Check(written == P.GoneLinesPerDay && written <= 5, "GC-4", $"40 removed vehicles in one game day: {written} lines");
            Check(P.GoneLogs(262144u + 5u, ref day, ref lines) && day == 1u && lines == 1, "GC-4", "the next game day starts a new count");
        }

        // GC-SRC
        private static void Sources()
        {
            const string sys = "mod/SkiResortMod/Systems/SkiGroupCutSystem.cs", grp = "mod/SkiResortMod/Systems/SkiRiderSystem.Group.cs";
            const string mod = "mod/SkiResortMod/Mod.cs", gate = "tools/check-custody.js";
            foreach (string f in new[] { sys, grp, mod, gate })
                if (!Check(File.Exists(f), "GC-SRC", f + " missing (run from the repo root)"))
                    return;
            string s = File.ReadAllText(sys), g = File.ReadAllText(grp), m = File.ReadAllText(mod), k = File.ReadAllText(gate);
            Check(m.Contains("updateSystem.UpdateAt<SkiGroupCutSystem>(SystemUpdatePhase.ModificationEnd);") &&
                  m.IndexOf("ModificationEnd is load-bearing: after Modification5", StringComparison.Ordinal) > 0, "GC-SRC",
                  "the cut runs in ModificationEnd (after GroupSystem's Modification5, before the frame's GameSimulation), with its load-bearing comment");
            Check(s.Contains("m_Members.SetChangedVersionFilter(ComponentType.ReadOnly<GroupMember>());") && s.Contains("m_FullPending = m_InGame;") &&
                  s.Contains("m_Members.ResetFilter();"), "GC-SRC", "only changed GroupMember chunks are read, plus one full pass per load");
            Check(s.Contains("SkiPartyRules.CutsFollower(followerSeated, leaderSeated)") && s.Contains("SkiPartyRules.Unboardable(true, em.HasBuffer<Passenger>(v), controlled,"),
                  "GC-SRC", "the system uses the pure rules");
            Check(s.Contains("Riders [groupcut]: ARMED") && s.Contains("Riders [groupcut]: {cut} of {m_Cuts.Count} follower(s) cut"), "GC-SRC",
                  "an ARMED line per load and a line with its numbers per cut frame");
            int body0 = s.IndexOf("private void OnUpdateBody()", StringComparison.Ordinal);
            int gone = s.IndexOf("CutOnVehicleGone();", StringComparison.Ordinal), gateAt = s.IndexOf("PerfScaleRules.GroupCutRuns(", StringComparison.Ordinal);
            Check(body0 > 0 && gone > body0 && gone < gateAt && s.Contains("if (m_InGame && !m_GoneVehicles.IsEmptyIgnoreFilter)"), "GC-SRC",
                  "removed vehicles are read before the custody gate (every city), and only in a frame that has some");
            Check(s.Contains("m_GoneVehicles = GetEntityQuery(ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Passenger>(), ComponentType.Exclude<Temp>());") &&
                  s.Contains("SkiPartyRules.CutsOnVehicleGone(true,") && s.Contains("SkiPartyRules.VehicleGone(true,") && s.Contains("CutStaleAtLoad();"), "GC-SRC",
                  "the removed vehicle part uses the pure rules, and a load checks every leader once");
            Check(s.Contains("PerfScaleRules.GoneHolds(m_AnyRemoved, m_RemovedAt, m_Simulation.frameIndex)") && s.Contains("if (aboard.Length > 0)") &&
                  !s.Contains("UnityEngine.Time"), "GC-SRC", "a removed vehicle with passengers holds the gate open, counted in simulation steps, not in frames");
            int load0 = s.IndexOf("private void CutStaleAtLoad()", StringComparison.Ordinal), load1 = s.IndexOf("private void CutStale()", StringComparison.Ordinal);
            string load = load0 > 0 && load1 > load0 ? s.Substring(load0, load1 - load0) : "";
            Check(load.Contains("catch (System.Exception e)") && load.Contains("Mod.Log.Error(") && !load.Contains("throw"), "GC-SRC",
                  "a failing load check writes one line and never stops the load");
            Check(s.Contains("was removed while a group was getting in") && s.Contains("SkiPartyRules.GoneLogs("), "GC-SRC",
                  "a line per removed vehicle, bounded per game day, without the diagnostics option");
            int c0 = g.IndexOf("internal int CutFromGroups(List<GroupCut> cuts)", StringComparison.Ordinal);
            int c1 = c0 < 0 ? -1 : g.IndexOf("\n        }\n", c0, StringComparison.Ordinal);
            string body = c0 >= 0 && c1 > c0 ? g.Substring(c0, c1 - c0) : "";
            Check(body.Contains("em.RemoveComponent<GroupMember>(f);") && body.Contains("group.RemoveAt(k);") && body.Contains("SkiPartyRules.CutResetsPath(c.Seated)") &&
                  !body.Contains("AddComponent") && !body.Contains("RemoveComponent<GroupCreature>") && !body.Contains("new GroupMember("), "GC-SRC",
                  "CutFromGroups only removes: GroupMember off, the leader's entry out, the buffer kept (risk 2)");
            Check(body.Contains("gm.m_Leader == c.Leader") && body.Contains("// fresh after the structural change"), "GC-SRC",
                  "a follower that follows another leader by now is skipped; the leader buffer is read after the structural change");
            Check(k.Contains("const cutDef = /\\bCutFromGroups\\s*\\(") && k.Contains("CutFromGroups adds group state (it only removes)"), "GC-SRC",
                  "the GROUPCUT gate knows the second writer and its remove-only rule");
        }
    }
}
