// Every pure switch on a lift type id, called for EVERY catalog type (LI-1 to LI-3). A switch that forgets a new type answers its default
// for an unknown id, and nothing in the game says so. So each type must either differ from the unknown id's answer, or stand here as a known
// equal with its reason. LI-1: the switches. LI-2: the T-bar's own values. LI-3: a storm class or a named exception. LI-4: a park lift
// counts for a park trail it reaches itself, with power and not closed. LI-5: a save with a T-bar in a build that does not offer it.

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LiftIdsTests
    {
        private const string Unknown = "no such type";
        private static Func<bool, string, string, bool> s_Check;

        /// <summary>One switch: its name, its answer for an id, and the types whose right answer is the default one.</summary>
        private struct Switch
        {
            public string Name;
            public Func<string, string> Of;
            public string[] SameAsUnknown;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Li1Switches();
            Li2TBar();
            Li3Storms();
            Li4ParkLift();
            Li5SwitchOff();
        }

        private static string S(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static string Box(string id)
        {
            LiftTowerPlanConstants.NetHeightRange(id, out float lo, out float hi);
            return S(lo) + ".." + S(hi);
        }

        private static byte KindOf(string id) =>
            id == "gondola" ? SkiCustodyRules.KindCabin : id == "tram" ? SkiCustodyRules.KindCarriage : SkiCustodyRules.KindChair;

        private static readonly Switch[] s_Switches =
        {
            new Switch { Name = "LiftAlignMath.PitchCapDeg", Of = id => S(LiftAlignMath.PitchCapDeg(id)) },
            new Switch { Name = "LiftAlignMath.PitchSoftDeg", Of = id => S(LiftAlignMath.PitchSoftDeg(id)) },
            new Switch { Name = "LiftAlignMath.WorldHalfFamily", Of = id => LiftAlignMath.WorldHalfFamily(id) ?? "", SameAsUnknown = new[] { "tram" } },   // a saddle, no train
            // the towers with a head lean by the default rule
            new Switch { Name = "LiftAlignMath.LeanFreeDeg", Of = id => S(LiftAlignMath.LeanFreeDeg(id)), SameAsUnknown = new[] { "detachable", "gondola" } },
            new Switch { Name = "LiftPitchRules.TerminalRunsM", Of = id => S(LiftPitchRules.TerminalRunsM(id)), SameAsUnknown = new[] { "tram" } },   // no loop
            new Switch { Name = "SkiLiftDayRules.LineSideM", Of = id => S(SkiLiftDayRules.LineSideM(id)) },
            new Switch { Name = "LiftLineInput.KnownType", Of = id => LiftLineInput.KnownType(id).ToString() },
            new Switch { Name = "LiftTowerPlanConstants.For", Of = id => (LiftTowerPlanConstants.For(id) != null).ToString() },
            new Switch { Name = "LiftTowerPlanConstants.NetHeightRange", Of = Box, SameAsUnknown = new[] { "gondola" } },   // the default row is the gondola's
            new Switch { Name = "RiderGearRules.ModeFor", Of = id => RiderGearRules.ModeFor(KindOf(id), id, false, false, false).ToString(),
                         SameAsUnknown = new[] { "tram" } },   // its riders stand behind painted glass
            new Switch { Name = "StormRules", Of = id => StormRules.ClassOf(id) + " " + StormRules.RunsInStorms(id) },
        };

        private static void Li1Switches()
        {
            const string W = "LI-1";
            foreach (Switch sw in s_Switches)
            {
                string unknown = sw.Of(Unknown);
                foreach (LiftTypeDef d in SkiCatalog.Lifts)
                {
                    bool same = sw.Of(d.Id) == unknown, known = sw.SameAsUnknown != null && Array.IndexOf(sw.SameAsUnknown, d.Id) >= 0;
                    s_Check(same == known, W, same
                        ? sw.Name + " answers \"" + d.Id + "\" as an unknown type (" + unknown + "): add its case"
                        : sw.Name + " has a case for \"" + d.Id + "\" now: take it off the list of known equals");
                }
            }
        }

        private static void Li2TBar()
        {
            const string W = "LI-2", id = "tbar";
            LiftTypeDef d = SkiCatalog.LiftById(id);
            if (!s_Check(d != null, W, "no tbar row"))
                return;
            float gradeDeg = math.degrees(math.atan(TBarRules.MaxGrade));
            s_Check(LiftAlignMath.PitchSoftDeg(id) < LiftAlignMath.PitchCapDeg(id) && LiftAlignMath.PitchCapDeg(id) > gradeDeg, W,
                "the pitch cap " + S(LiftAlignMath.PitchCapDeg(id)) + " is not over the steepest ground, " + S(gradeDeg));
            s_Check(LiftAlignMath.LeanDeg(id, LiftAlignMath.PitchCapDeg(id)) == 0f, W, "a T-bar tower leans");
            s_Check(SkiCustodyRules.UnloadRadiusM(id) == TBarRules.UnloadFromM && SkiCustodyRules.UnloadRadiusM("fixedGrip") == SkiCustodyRules.CrestUnloadM &&
                    SkiCustodyRules.UnloadRadiusM("detachable") == SkiCustodyRules.StationRadiusM &&
                    SkiCustodyRules.UnloadRadiusM(Unknown) == SkiCustodyRules.StationRadiusM, W, "the unload radius");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindChair, id, false, false, false) == RiderGearRules.ModeBar, W, "a T-bar rider's skis are not on the ground");
            // The planner's row: the ladder and the twins are the five models, at the ropes of TBarRules.
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(id);
            if (!s_Check(c != null, W, "no planner constants"))
                return;
            s_Check(c.Ladder.Length == TBarRules.TowerCount, W, c.Ladder.Length + " towers in the ladder");
            for (int m = 0; m < c.Ladder.Length && m < TBarRules.TowerCount; m++)
            {
                s_Check(c.Ladder[m].Name == TBarRules.TowerMesh(m, false), W, "ladder member " + m + " is " + c.Ladder[m].Name);
                s_Check(math.abs(c.RopeAboveBase(m) - TBarRules.TowerRopeM(m)) < 1e-3f, W, c.Ladder[m].Name + ": the rope at " + S(c.RopeAboveBase(m)));
            }
            var twins = new HashSet<string>(StringComparer.Ordinal);
            foreach (LiftTowerTwin t in c.Twins)
                twins.Add(t.Name);
            for (int m = 0; m < TBarRules.TowerCount; m++)
                if (TBarRules.HasHold(m))
                    s_Check(twins.Remove(TBarRules.TowerMesh(m, true)), W, "no twin " + TBarRules.TowerMesh(m, true));
            s_Check(twins.Count == 0, W, "a twin that TBarRules does not know");
            // 1,200 riders an hour at the design pitch, two on every bar.
            double perHour = 3600.0 * d.SeatsPerCarrier * d.SpeedMps / LiftPitchRules.FallbackPitchM(d);
            s_Check(Math.Abs(perHour - 1200.0) < 1e-6, W, "capacity " + S(perHour) + "/h");
            double lo = double.MaxValue, hi = 0.0;
            for (double len = 200.0; len <= TBarRules.MaxLengthM; len += 5.0)
            {
                double pitch = LiftPitchRules.CoursePitchM(d, len);
                lo = Math.Min(lo, pitch);
                hi = Math.Max(hi, pitch);
            }
            s_Check(lo > 12.0 && hi < 19.0, W, "the course model's pitch runs from " + S(lo) + " to " + S(hi) + " m");
        }

        private static void Li3Storms()
        {
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
                s_Check(StormRules.ClassOf(d.Id) > 0 != StormRules.RunsInStorms(d.Id), "LI-3", "\"" + d.Id + "\" has no storm class and is no named exception, or both");
        }

        /// <summary>LiftTypeDef.DevOnly only says what the menu offers, so a saved lift never depends on it. Checked on a T-bar: the names
        /// resolve, the built line is a complete lift with its numbers, and no other code asks for the switch.</summary>
        private static void Li5SwitchOff()
        {
            const string W = "LI-5";
            LiftTypeDef def = SkiCatalog.LiftById("tbar");
            s_Check(def != null, W, "the catalog has the T-bar");
            if (def == null)
                return;
            StationDef bas = SkiCatalog.StationByPrefab("SkiTBarBaseStationBuilding"), top = SkiCatalog.StationByPrefab("SkiTBarTopStationBuilding");
            s_Check(bas != null && bas.LiftTypeIndex == def.Index && bas.Role == StationRole.Base && top != null && top.LiftTypeIndex == def.Index && top.Role == StationRole.Top,
                    W, "the saved stations resolve to their catalog rows");
            Program.World w = Program.StraightLift();
            w.BeforeBuild = (edges, nodes, stations) =>
            {
                for (int i = 0; i < edges.Count; i++) { LiftCensus.Edge e = edges[i]; e.Type = (byte)def.Index; edges[i] = e; }
                for (int i = 0; i < stations.Count; i++) { LiftCensus.Station s = stations[i]; s.Type = (byte)def.Index; stations[i] = s; }
            };
            w.Build();
            s_Check(w.Census.Rows.Count == 1 && w.Census.Rows[0].State == LiftCensus.State.Complete && w.Census.Rows[0].Type == def.Index && !w.Census.Rows[0].Mixed,
                    W, "the saved line is one complete T-bar");
            s_Check(def.FixedPerMonth > 0f && def.SpeedMps > 0f && LiftTowerPlanConstants.For(def) != null && (StormRules.ClassOf(def.Id) > 0 || StormRules.RunsInStorms(def.Id)), W, "it runs, costs and meets a storm by its own numbers");
            // Every read of the switch, by file: the hub's build items. A read in a system that moves, scores or bills would stop the saved lift.
            string dir = System.IO.Path.Combine("mod", "SkiResortMod", "Systems"), catalog = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiCatalog.cs"));
            foreach (string file in System.IO.Directory.GetFiles(dir, "*.cs"))
            {
                string name = System.IO.Path.GetFileName(file);
                if (System.IO.File.ReadAllText(file).Contains(".DevOnly"))
                    s_Check(name == "SkiCatalog.cs" || name == "SkiResortHubUISystem.cs", W, name + " reads LiftTypeDef.DevOnly: a saved lift would depend on the build");
            }
            s_Check(!catalog.Contains("#if SKI_DEV"), W, "the catalog's rows do not depend on the build");
            string hub = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiResortHubUISystem.cs"));
            s_Check(hub.Contains("(DevBuild || type == null || !type.DevOnly)") && hub.Contains("if (!m_ItemSent[item])"), W, "the hub neither shows nor starts its build items");
        }

        private static void Li4ParkLift()
        {
            const string W = "LI-4";
            var chords = new List<LiftServedRule.Chord> { new LiftServedRule.Chord { A = new float2(0f, 0f), B = new float2(0f, 400f) } };
            LiftServedRule.Lift lift = new LiftServedRule.Lift
            {
                Complete = true, Power = LiftPower.Powered, TopY = 150f, FirstChord = 0, ChordCount = 1, RadiusM = 150f, TopMarginM = 15f,
                TopXZ = new float2(0f, 400f), ParkLift = true,
            };
            float3 near = new float3(60f, 145f, 380f), far = new float3(400f, 145f, 380f), over = new float3(60f, 190f, 380f);
            bool Now(LiftServedRule.Lift l, float3 at, bool closed, out bool built) =>
                LiftServedRule.ParkLiftReaches(at, new List<LiftServedRule.Lift> { l }, chords, new List<bool> { closed }, out built);
            s_Check(Now(lift, near, false, out bool b) && b, W, "a running park lift beside the park's top");
            s_Check(!Now(lift, near, true, out b) && b, W, "closed by the player: built, not now");
            s_Check(!Now(lift, far, false, out b) && !b && !Now(lift, over, false, out b) && !b, W, "too far away or too high");
            LiftServedRule.Lift chair = lift, dark = lift, open = lift;
            chair.ParkLift = false;
            dark.Power = LiftPower.NoPower;
            open.Complete = false;
            s_Check(!Now(chair, near, false, out b) && !b, W, "a chairlift is no park lift");
            s_Check(!Now(dark, near, false, out b) && b, W, "without power: built, not now");
            s_Check(!Now(open, near, false, out b) && !b, W, "an unfinished line");
            s_Check(!LiftServedRule.ParkLiftReaches(near, null, chords, null, out b) && !b, W, "no lifts");
            for (int i = 0; i < SkiCatalog.Lifts.Count; i++)
                s_Check(SkiCatalog.Lifts[i].ParkLift == (SkiCatalog.Lifts[i].Id == "tbar"), W, "\"" + SkiCatalog.Lifts[i].Id + "\": park lift");
        }
    }
}
