// r75 (the r73 field crash: four dumps, ResidentAISystem.BoardingJob TryEnterVehicle `m_Passengers[vehicle].Add` on a vehicle with no
// Passenger buffer): a walking group that vanilla formed around a creature in our custody is cut in ModificationEnd, before the frame's
// simulation boards a follower into our vehicle. Pure rules in SkiPartyRules (Unboardable, CutsFollower, CutResetsPath); the system is
// SkiGroupCutSystem, the writer SkiRiderSystem.CutFromGroups (gate GROUPCUT, tools/check-custody.js).
// - GC-1 Unboardable: our vehicles (no Passenger buffer), a controlled vehicle whose controller has none, vanilla vehicles
// - GC-2 CutsFollower / CutResetsPath: which groups are cut, which follower's path is reset
// - GC-SRC the phase (ModificationEnd, the load-bearing comment), the change filter and full pass, the writer's shape, the gate rule

using System;
using System.IO;
using SkiResortMod.Systems;
using P = SkiResortMod.Systems.SkiPartyRules;

namespace LiftBatch
{
    public static class GroupCutR75Tests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "groupcut/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Unboardable();
            Cuts();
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
