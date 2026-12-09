// Tests for the plan sheet's area (r37, in game 2026-12-09: after a plan was built in a new area, East Ridge, the planner's "Build lifts /
// Clear list / All 3 lifts built" block showed on Mt Corwen's Lifts view).
//   PS-1 SkiResortIndex.TryResolveMost: the sign most spots resolve to, a tie to the first met, none in reach = false (Null)
//   PS-2 HubRules.PlanSheetShown: the open planner and a running queue show it on every area; else only on the sheet's area (Null =
//        Not linked, as the shown area). The field case: East Ridge's sheet on Mt Corwen is hidden.
//   PS-3 the hub wiring (source): the hidden sheet is written as the empty sheet, the area comes from the base spots with the stats
//        tether (the reach a built lift's area resolves by), and a change of it pushes the binding.
// Oracles are literal hand values.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class PlanSheetAreaTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            var corwen = new EntityRef(10, 1);
            var east = new EntityRef(20, 1);
            var index = new SkiResortIndex();
            index.Add(corwen, new float2(0f, 0f));
            index.Add(east, new float2(5000f, 0f));
            const float reach = 1500f;

            // PS-1
            var eastLifts = new List<float2> { new float2(4800f, 100f), new float2(5200f, -300f), new float2(5100f, 900f) };
            C(index.TryResolveMost(eastLifts, reach, out EntityRef a1) && a1 == east, "PS-1", "three East Ridge base spots do not resolve to East Ridge");
            var mixed = new List<float2> { new float2(100f, 0f), new float2(4900f, 0f), new float2(5100f, 0f) };
            C(index.TryResolveMost(mixed, reach, out EntityRef a2) && a2 == east, "PS-1", "the majority (2 of 3 at East Ridge) does not win");
            var tie = new List<float2> { new float2(4900f, 0f), new float2(100f, 0f) };
            C(index.TryResolveMost(tie, reach, out EntityRef a3) && a3 == east, "PS-1", "a tie does not go to the sign met first");
            var far = new List<float2> { new float2(2500f, 4000f), new float2(float.NaN, 0f) };
            C(!index.TryResolveMost(far, reach, out EntityRef a4) && a4 == EntityRef.Null, "PS-1", "spots out of reach resolve to a sign");
            C(!index.TryResolveMost(null, reach, out EntityRef a5) && a5 == EntityRef.Null &&
              !new SkiResortIndex().TryResolveMost(eastLifts, reach, out _), "PS-1", "no spots or no signs resolve to a sign");

            // PS-2
            C(!HubRules.PlanSheetShown(false, false, east, corwen), "PS-2", "East Ridge's sheet shows on Mt Corwen (the field case)");
            C(HubRules.PlanSheetShown(false, false, east, east), "PS-2", "East Ridge's sheet does not show on East Ridge");
            C(HubRules.PlanSheetShown(true, false, east, corwen), "PS-2", "the open planner does not show its sheet");
            C(HubRules.PlanSheetShown(false, true, east, corwen), "PS-2", "a running build queue hides Stop on another area");
            C(HubRules.PlanSheetShown(false, false, EntityRef.Null, EntityRef.Null) && !HubRules.PlanSheetShown(false, false, EntityRef.Null, corwen) &&
              !HubRules.PlanSheetShown(false, false, east, EntityRef.Null), "PS-2", "a sheet with no area is not the Not linked view's alone");

            // PS-3
            string root = Directory.GetCurrentDirectory();
            string hub = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "SkiResortHubUISystem.QuickRuns.cs"));
            string stats = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "SkiResortStatsSystem.cs"));
            C(hub.Contains("ResortPlanSheet sheet = sheetShown ? lb?.Sheet : null;") && hub.Contains("bool sheetShown = PlanSheetShownNow(active, lb);") &&
              hub.Contains("writer.Write(sheetShown ? lb?.Notice ?? \"\" : \"\");"), "PS-3", "the hub does not write a hidden sheet as the empty sheet");
            C(hub.Contains("m_SheetSpots.Add(sheet.Rows[i].Bottom.xz);") &&
              hub.Contains("m_Stats.SignIndex.TryResolveMost(m_SheetSpots, SkiRunOwnershipSystem.TetherMeters, out EntityRef a)") &&
              hub.Contains("HubRules.PlanSheetShown(plannerActive, lb.QueueRunning, area, shownArea)") &&
              stats.Contains("m_Index.TryResolve(at, SkiRunOwnershipSystem.TetherMeters, out EntityRef sign, out float _)"), "PS-3",
              "the sheet's area does not come from its base spots with the tether a lift's area uses");
            C(hub.Contains("shown == m_LiftsSheetShown)") && hub.Contains("m_LiftsSheetShown = shown;"), "PS-3",
              "a change of the shown area or of the sheet's area does not push the binding");
        }
    }
}
