// T7 (PLAN-1.1, trail signs): the pure placement rules of TrailSignRules.cs. Cases TB-SG1..TB-SG12:
// - TB-SG1 the difficulty look by grading: North American circle / square / diamond / double, European disc by class (the green band
//          splits at 15 %), Flat reads as the easiest class, an unrated trail none; the pole: NA orange, EU the class color
// - TB-SG2 the prefab of each look and its color row; every name is in AllPrefabs
// - TB-SG3 one straight groomed trail: one difficulty marker 15 m in on the skier's right wall, one board 10 m above the bottom on the
//          right wall facing uphill, no signpost, edge poles on both walls 1 m outside, none near another sign or the ends
// - TB-SG4 a branch leaving a trail: a signpost 8 m uphill of the fork on the approach's branch side, facing uphill, owned by the
//          approach; a marker into the branch and into the trail that goes on; two boards; no pole inside the other trail
// - TB-SG5 signs off: the trail's own spots go (its poles, markers, board, the signpost it owns); the other trail keeps its own
// - TB-SG6 European grading: discs and poles in the class color
// - TB-SG7 a bowl gets nothing; a natural trail no poles; an unrated trail no marker but its board and poles
// - TB-SG8 trails starting together (a lift top): one signpost below the start, owned by the first; no top marker twice
// - TB-SG9 a chain (one line in two trails): no signpost, no board at the joint, no new top marker; a merge: no board on the branch
// - TB-SG10 two trails ending together share one board; nothing stands within StationClearM of a lift station
// - TB-SG11 a long trail repeats its marker every 400 m; the guards hold on a big resort (60 trails)
// - TB-SG12 Key: the same plan the same key, a moved trail a new key for that trail only; deterministic
// - TB-SG13..15 (wave 4: the 2026-12-04 slot stood 0 signposts on converted Corwen; MigrationBatch MB-SG plans the real layout): a
//          converted-shape fixture whose trails meet loosely (no end within HoldM of another trail, as the conversion leaves them): two
//          trails start below one lift top, a third leaves the first one 8 m off its spine, a fourth ends about 6 m off the second one.
//          Lift top: one signpost SignpostAheadM from the station toward the exits, facing it. Loose branch: a signpost 8 m uphill on the
//          approach, on the branch side. Loose merge: no board at the merging end (the skier goes on), no signpost (one way on). Signs
//          off, no tops, determinism.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SignTests()
        {
            SignStyles();
            SignPrefabs();
            SignStraight();
            SignBranch();
            SignOff();
            SignEuropean();
            SignKinds();
            SignSharedStart();
            SignChainMerge();
            SignBottomsStations();
            SignLongAndBig();
            SignKey();
            SignLoose();
        }

        private static SignTrail ST(TrailShape s, byte kind = TrailRules.TrailGroomed, int band = 2, float grade = 30f, int flags = 0) =>
            new SignTrail { Shape = s, Kind = kind, Band = band, GradePct = grade, Flags = flags };

        private static TrailShape SL(float2 a, float2 b, float w) => TrailRules.Line(a, b, w);

        private static List<SignSpot> SPlan(List<SignTrail> t, GradeScheme scheme = GradeScheme.NorthAmerican, List<float2> stations = null)
        {
            var spots = new List<SignSpot>();
            TrailSignRules.Plan(t, stations, scheme, spots);
            return spots;
        }

        private static IEnumerable<SignSpot> Of(List<SignSpot> s, SignKind k, int trail = -1) => s.Where(x => x.Kind == k && (trail < 0 || x.Trail == trail));

        private static void SignStyles()
        {
            var na = GradeScheme.NorthAmerican;
            var eu = GradeScheme.European;
            Check(TrailSignRules.DifficultyStyle(na, 0, 2f) == SignStyle.NaGreen && TrailSignRules.DifficultyStyle(na, 1, 14f) == SignStyle.NaGreen &&
                  TrailSignRules.DifficultyStyle(na, 2, 30f) == SignStyle.NaBlue && TrailSignRules.DifficultyStyle(na, 3, 45f) == SignStyle.NaBlack &&
                  TrailSignRules.DifficultyStyle(na, 4, 70f) == SignStyle.NaDouble, "TB-SG1a", "North American: circle, square, diamond, double (Flat reads green)");
            Check(TrailSignRules.DifficultyStyle(eu, 1, 10f) == SignStyle.EuGreen && TrailSignRules.DifficultyStyle(eu, 1, 20f) == SignStyle.EuBlue &&
                  TrailSignRules.DifficultyStyle(eu, 2, 30f) == SignStyle.EuRed && TrailSignRules.DifficultyStyle(eu, 3, 45f) == SignStyle.EuBlack &&
                  TrailSignRules.DifficultyStyle(eu, 4, 70f) == SignStyle.EuRoute && TrailSignRules.DifficultyStyle(eu, 0, 3f) == SignStyle.EuGreen,
                "TB-SG1b", "European: green / blue split at 15 %, red, black, ski route; Flat reads green");
            Check(TrailSignRules.DifficultyStyle(na, -1, 0f) == SignStyle.None && TrailSignRules.DifficultyStyle(eu, -2, 0f) == SignStyle.None &&
                  TrailSignRules.DifficultyStyle(na, 5, 0f) == SignStyle.None, "TB-SG1c", "unrated or out of range: no marker");
            Check(TrailSignRules.PoleStyle(na, 3, 45f) == SignStyle.NaPole && TrailSignRules.PoleStyle(eu, 2, 30f) == SignStyle.EuRed &&
                  TrailSignRules.PoleStyle(eu, -1, 0f) == SignStyle.EuGreen, "TB-SG1d", "poles: NA orange, EU the class color (green unrated)");
        }

        private static void SignPrefabs()
        {
            bool ok = true;
            var styles = (SignStyle[])Enum.GetValues(typeof(SignStyle));
            foreach (SignKind k in Enum.GetValues(typeof(SignKind)))
                foreach (SignStyle s in styles)
                {
                    string n = TrailSignRules.PrefabOf(k, s, out int v, out int vs);
                    if (n != null)
                        ok &= (TrailSignRules.AllPrefabs.Contains(n) || TrailSignRules.DerivedPrefabs.Contains(n)) && (v < 0 || (v < vs && vs > 1));
                }
            Check(ok, "TB-SG2a", "every prefab a spot can use is in AllPrefabs (T355b: or DerivedPrefabs), every color row in range");
            Check(TrailSignRules.PrefabOf(SignKind.Signpost, SignStyle.None, out _, out _) == "ParkSignpost01" &&
                  TrailSignRules.PrefabOf(SignKind.Board, SignStyle.None, out _, out _) == "ParkInfosign01", "TB-SG2b", "vanilla signpost and board");
            Check(TrailSignRules.PrefabOf(SignKind.Difficulty, SignStyle.NaBlack, out int v1, out _) == TrailSignRules.MarkerDiamond && v1 == -1 &&
                  TrailSignRules.PrefabOf(SignKind.Difficulty, SignStyle.EuRed, out int v2, out int n2) == TrailSignRules.MarkerDisc && v2 == 2 && n2 == 5 &&
                  TrailSignRules.PrefabOf(SignKind.Pole, SignStyle.NaPole, out int v3, out int n3) == TrailSignRules.PolePrefab && v3 == 0 && n3 == 6,
                "TB-SG2c", "NA diamond one look; EU red disc row 2 of 5; NA pole row 0 of 6");
            Check(TrailSignRules.PrefabOf(SignKind.Difficulty, SignStyle.None, out _, out _) == null && TrailSignRules.PrefabOf(SignKind.Pole, SignStyle.NaBlue, out _, out _) == null,
                "TB-SG2d", "no prefab for a look the kind cannot have");
        }

        private static void SignStraight()
        {
            var t = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 400f), 30f)) };
            List<SignSpot> s = SPlan(t);
            SignSpot[] diff = Of(s, SignKind.Difficulty).ToArray(), board = Of(s, SignKind.Board).ToArray(), poles = Of(s, SignKind.Pole).ToArray();
            Check(Of(s, SignKind.Signpost).Count() == 0, "TB-SG3a", "no signpost on a lone trail");
            // skiing +y: the right wall is +x
            Check(diff.Length == 1 && Near(diff[0].Pos.x, 15f + TrailSignRules.WallOffsetM, 0.01f) && Near(diff[0].Pos.y, TrailSignRules.DifficultyInM, 0.01f) &&
                  diff[0].Style == SignStyle.NaBlue, "TB-SG3b", $"one blue square 15 m in on the right wall: {diff.Length} at {(diff.Length > 0 ? diff[0].Pos : float2.zero)}");
            Check(board.Length == 1 && Near(board[0].Pos.x, 16.5f, 0.01f) && Near(board[0].Pos.y, 390f, 0.01f) && Near(math.abs(board[0].Yaw), math.PI, 1e-3f),
                "TB-SG3c", "one board 10 m above the bottom on the right wall, facing uphill");
            bool walls = poles.All(p => Near(math.abs(p.Pos.x), 15f + TrailSignRules.PoleOffsetM, 0.01f) && p.Style == SignStyle.NaPole);
            bool clear = poles.All(p => s.Where(x => x.Kind != SignKind.Pole).All(x => math.distance(x.Pos, p.Pos) >= TrailSignRules.PoleClearM));
            bool ends = poles.All(p => p.Pos.y >= TrailSignRules.EndClearM && p.Pos.y <= 400f - TrailSignRules.EndClearM);
            Check(poles.Length >= 12 && poles.Length <= 16 && walls, "TB-SG3d", $"orange poles on both walls 1 m outside: {poles.Length}");
            Check(clear && ends, "TB-SG3e", "no pole near another sign or an end");
            Check(poles.Count(p => p.Pos.x > 0f) >= 6 && poles.Count(p => p.Pos.x < 0f) >= 6, "TB-SG3f", "both walls");
        }

        private static List<SignTrail> Branch(int flagsA = 0, int flagsB = 0) => new List<SignTrail>
        {
            ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f), flags: flagsA),
            ST(TrailRules.Line(new float2(0f, 300f), new float2(200f, 600f), 20f), band: 1, grade: 10f, flags: flagsB),   // starts on A's spine
        };

        private static void SignBranch()
        {
            List<SignTrail> t = Branch();
            List<SignSpot> s = SPlan(t);
            SignSpot[] posts = Of(s, SignKind.Signpost).ToArray();
            Check(posts.Length == 1 && posts[0].Trail == 0, "TB-SG4a", $"one signpost owned by the approach: {posts.Length}");
            if (posts.Length == 1)
                Check(Near(posts[0].Pos.y, 300f - TrailSignRules.SignpostSetbackM, 0.01f) && Near(posts[0].Pos.x, 15f + TrailSignRules.WallOffsetM, 0.01f) &&
                      Near(math.abs(posts[0].Yaw), math.PI, 1e-3f), "TB-SG4b", $"8 m uphill, on the branch side (+x), facing uphill: {posts[0].Pos}");
            float[] aMarks = Of(s, SignKind.Difficulty, 0).Select(x => x.Pos.y).OrderBy(y => y).ToArray();
            SignSpot[] bMarks = Of(s, SignKind.Difficulty, 1).ToArray();
            Check(aMarks.Length == 2 && Near(aMarks[0], 15f, 0.01f) && Near(aMarks[1], 315f, 0.01f), "TB-SG4c",
                $"A: at its top and 15 m past the fork: {string.Join(", ", aMarks)}");
            Check(bMarks.Length == 1 && bMarks[0].Style == SignStyle.NaGreen && math.distance(bMarks[0].Pos, new float2(0f, 300f)) < 30f, "TB-SG4d",
                "B: one green circle just into the branch");
            Check(Of(s, SignKind.Board).Count() == 2, "TB-SG4e", "two bottoms, two boards");
            bool inside = Of(s, SignKind.Pole).Any(p => TrailRules.Hits(t[1 - p.Trail].Shape, p.Pos, 0f, out _));
            Check(!inside, "TB-SG4f", "no pole inside the other trail");
        }

        private static void SignOff()
        {
            List<SignSpot> s = SPlan(Branch(flagsB: TrailRules.FlagSignsOff));
            Check(s.All(x => x.Trail == 0) && Of(s, SignKind.Signpost).Count() == 1 && Of(s, SignKind.Board).Count() == 1, "TB-SG5a",
                "B off: none of B's spots; A keeps its signpost and board");
            List<SignSpot> a = SPlan(Branch(flagsA: TrailRules.FlagSignsOff));
            Check(a.All(x => x.Trail == 1) && Of(a, SignKind.Signpost).Count() == 0 && Of(a, SignKind.Difficulty).Count() == 1 && Of(a, SignKind.Board).Count() == 1,
                "TB-SG5b", "A off: its signpost goes with it; B keeps its marker and board");
            List<SignSpot> both = SPlan(Branch(TrailRules.FlagSignsOff, TrailRules.FlagSignsOff));
            Check(both.Count == 0, "TB-SG5c", "both off: nothing");
            // the other flag bits change nothing
            List<SignSpot> lit = SPlan(Branch(TrailRules.FlagLights | TrailRules.FlagSnowmaking, TrailRules.FlagTwoWay));
            Check(lit.Count == SPlan(Branch()).Count, "TB-SG5d", "only FlagSignsOff matters");
        }

        private static void SignEuropean()
        {
            List<SignSpot> s = SPlan(Branch(), GradeScheme.European);
            Check(Of(s, SignKind.Difficulty, 0).All(x => x.Style == SignStyle.EuRed) && Of(s, SignKind.Difficulty, 1).All(x => x.Style == SignStyle.EuGreen),
                "TB-SG6a", "A (Blue band) red, B (Green band, 10 %) green");
            Check(Of(s, SignKind.Pole, 0).All(x => x.Style == SignStyle.EuRed) && Of(s, SignKind.Pole, 1).All(x => x.Style == SignStyle.EuGreen), "TB-SG6b",
                "poles in the class color");
            List<SignSpot> na = SPlan(Branch());
            Check(na.Count == s.Count && na.Select(x => x.Pos).SequenceEqual(s.Select(x => x.Pos)), "TB-SG6c", "the scheme changes looks, never places");
        }

        private static void SignKinds()
        {
            TrailShape line = SL(new float2(0f, 0f), new float2(0f, 400f), 30f);
            Check(SPlan(new List<SignTrail> { ST(line, TrailRules.TrailBowl) }).Count == 0, "TB-SG7a", "a bowl: nothing");
            List<SignSpot> nat = SPlan(new List<SignTrail> { ST(line, TrailRules.TrailNatural) });
            Check(Of(nat, SignKind.Pole).Count() == 0 && Of(nat, SignKind.Difficulty).Count() == 1 && Of(nat, SignKind.Board).Count() == 1, "TB-SG7b",
                "natural: marker and board, no poles");
            List<SignSpot> cat = SPlan(new List<SignTrail> { ST(line, TrailRules.TrailCatTrack) });
            Check(Of(cat, SignKind.Pole).Count() >= 12, "TB-SG7c", "a cat track is poled");
            List<SignSpot> unrated = SPlan(new List<SignTrail> { ST(line, band: -1) });
            Check(Of(unrated, SignKind.Difficulty).Count() == 0 && Of(unrated, SignKind.Board).Count() == 1 && Of(unrated, SignKind.Pole).Count() >= 12,
                "TB-SG7d", "unrated: no marker yet, board and poles");
            Check(SPlan(new List<SignTrail> { ST(null), ST(new TrailShape(1)) }).Count == 0 && SPlan(null).Count == 0, "TB-SG7e", "no shape: nothing");
        }

        private static void SignSharedStart()
        {
            var t = new List<SignTrail>
            {
                ST(SL(new float2(0f, 0f), new float2(-150f, 500f), 25f)),
                ST(SL(new float2(0f, 0f), new float2(150f, 500f), 25f), band: 3, grade: 45f),
            };
            List<SignSpot> s = SPlan(t);
            SignSpot[] posts = Of(s, SignKind.Signpost).ToArray();
            Check(posts.Length == 1 && posts[0].Trail == 0 && posts[0].Pos.y > 10f && posts[0].Pos.y < 30f, "TB-SG8a",
                $"one signpost below the shared start, owned by the first: {posts.Length} {(posts.Length > 0 ? posts[0].Pos : float2.zero)}");
            Check(Of(s, SignKind.Difficulty, 0).Count() == 1 && Of(s, SignKind.Difficulty, 1).Count() == 1, "TB-SG8b", "one marker each (no top marker twice)");
        }

        private static void SignChainMerge()
        {
            // a chain: A ends where C starts, nothing else there
            var chain = new List<SignTrail>
            {
                ST(SL(new float2(0f, 0f), new float2(0f, 300f), 25f)),
                ST(SL(new float2(0f, 300f), new float2(0f, 600f), 25f), band: 1, grade: 10f),
            };
            List<SignSpot> s = SPlan(chain);
            Check(Of(s, SignKind.Signpost).Count() == 0, "TB-SG9a", "a chain is no decision: no signpost");
            Check(Of(s, SignKind.Board, 0).Count() == 0 && Of(s, SignKind.Board, 1).Count() == 1, "TB-SG9b", "no board at the joint, one at the bottom");
            Check(Of(s, SignKind.Difficulty, 1).Count() == 0, "TB-SG9c", "the chain's next trail gets no top marker");
            // a merge: B ends on A's spine
            var merge = new List<SignTrail>
            {
                ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f)),
                ST(SL(new float2(200f, 0f), new float2(0f, 300f), 20f)),
            };
            List<SignSpot> m = SPlan(merge);
            Check(Of(m, SignKind.Board, 1).Count() == 0 && Of(m, SignKind.Board, 0).Count() == 1 && Of(m, SignKind.Signpost).Count() == 0, "TB-SG9d",
                "a merge: no board on the branch, no signpost");
        }

        private static void SignBottomsStations()
        {
            var t = new List<SignTrail>
            {
                ST(SL(new float2(-100f, 0f), new float2(0f, 400f), 20f)),
                ST(SL(new float2(100f, 0f), new float2(0f, 400f), 20f)),
            };
            Check(Of(SPlan(t), SignKind.Board).Count() == 1, "TB-SG10a", "two trails ending together share one board");
            var one = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 400f), 30f)) };
            var stations = new List<float2> { new float2(5f, 395f), new float2(0f, -3f) };
            List<SignSpot> s = SPlan(one, GradeScheme.NorthAmerican, stations);
            Check(s.All(x => stations.All(st => math.distance(x.Pos, st) >= TrailSignRules.StationClearM)), "TB-SG10b", "nothing within StationClearM of a station");
            Check(Of(s, SignKind.Board).Count() == 0, "TB-SG10c", "the board beside a lift station is left out (the station is the landmark)");
        }

        private static void SignLongAndBig()
        {
            List<SignSpot> s = SPlan(new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 1300f), 30f)) });
            float[] marks = Of(s, SignKind.Difficulty).Select(x => x.Pos.y).OrderBy(y => y).ToArray();
            Check(marks.Length == 3 && Near(marks[1], 415f, 0.01f) && Near(marks[2], 815f, 0.01f), "TB-SG11a", $"repeats every 400 m: {string.Join(", ", marks)}");
            // a big resort: 60 trails in a fan, every one 2 km, crossing nothing
            var big = new List<SignTrail>();
            for (int i = 0; i < 60; i++)
                big.Add(ST(SL(new float2(100f * i, 0f), new float2(100f * i + 30f, 2000f), 40f)));
            List<SignSpot> b = SPlan(big);
            double best = double.MaxValue;
            for (int r = 0; r < 3; r++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                SPlan(big);
                best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
            }
            Check(b.Count > 60 * 60 && b.Count < TrailSignRules.MaxSpots && big.Select((_, i) => b.Count(x => x.Trail == i)).All(n => n <= TrailSignRules.MaxSpotsPerTrail),
                "TB-SG11b", $"60 trails: {b.Count} spots within the guards");
            Console.WriteLine($"REPORT TB-SG11c: 60 x 2 km trails planned in {best:F1} ms (best of 3, warm) ({b.Count} spots)");
        }

        /// <summary>The converted-shape fixture (TB-SG13..15). The top station at (0, 0); skiing toward +y.</summary>
        private static List<SignTrail> Loose(int flagsA = 0) => new List<SignTrail>
        {
            ST(SL(new float2(-30f, 40f), new float2(-60f, 700f), 30f), flags: flagsA),           // A: starts 50 m below the top
            ST(SL(new float2(45f, 50f), new float2(90f, 650f), 30f)),                            // B: starts 67 m below the top, 75 m from A
            ST(SL(new float2(-49.8f, 300f), new float2(-300f, 640f), 20f), band: 3, grade: 45f), // C: leaves A at y 300, 8 m west of its spine
            ST(SL(new float2(300f, 100f), new float2(80f, 430f), 20f), band: 1, grade: 10f),    // D: ends about 6 m off the spine of B
        };

        private static void SignLoose()
        {
            var top = new List<float2> { new float2(0f, 0f) };
            List<SignTrail> t = Loose();
            var js = new List<TrailJunction>();
            TrailEditRules.FindJunctions(t.Select(x => x.Shape).ToList(), js);
            Check(js.Count == 0, "TB-SG13a", $"the fixture has no exact (HoldM) junction, as the converted layouts: {js.Count}");
            var s = new List<SignSpot>();
            TrailSignRules.Plan(t, top, top, GradeScheme.NorthAmerican, s);
            SignSpot[] posts = Of(s, SignKind.Signpost).OrderBy(p => p.Pos.y).ToArray();
            Check(posts.Length == 2, "TB-SG13b", $"two signposts (the lift top and the loose branch): {posts.Length}");
            if (posts.Length == 2)
            {
                SignSpot tp = posts[0];
                Check(Near(math.length(tp.Pos), TrailSignRules.SignpostAheadM, 0.01f) && tp.Pos.y > 0f, "TB-SG13c",
                    $"the top signpost stands {TrailSignRules.SignpostAheadM} m from the station toward the exits: {tp.Pos}");
                float2 face = new float2(math.sin(tp.Yaw), math.cos(tp.Yaw));
                Check(math.dot(face, math.normalize(-tp.Pos)) > 0.99f, "TB-SG13d", "it faces the station");
                Check(math.length(tp.Pos) >= TrailSignRules.StationClearM, "TB-SG13e", "it stands clear of the station");
                SignSpot bp = posts[1];
                Check(bp.Trail == 0 && Near(bp.Pos.y, 300f - TrailSignRules.SignpostSetbackM, 1.5f) && bp.Pos.x < -50f, "TB-SG14a",
                    $"the loose branch signpost: on A, about 8 m uphill of the fork, on the side of C (west of the spine of A at x -41.4): {bp.Pos}");
            }
            Check(Of(s, SignKind.Board, 3).Count() == 0, "TB-SG14b", "no board where D runs into B (the skier goes on)");
            Check(Of(s, SignKind.Board).Count() == 3, "TB-SG14c", $"boards at the bottoms of A, B, C: {Of(s, SignKind.Board).Count()}");
            Check(Of(s, SignKind.Difficulty, 2).Any(m => m.Pos.y < 340f), "TB-SG14d", "a marker just into the branch C");

            var noTop = new List<SignSpot>();
            TrailSignRules.Plan(t, top, null, GradeScheme.NorthAmerican, noTop);
            Check(Of(noTop, SignKind.Signpost).Count() == 1, "TB-SG15a", "without the lift top: only the branch signpost");
            var off = new List<SignSpot>();
            TrailSignRules.Plan(Loose(TrailRules.FlagSignsOff), top, top, GradeScheme.NorthAmerican, off);
            Check(Of(off, SignKind.Signpost).Count() == 1, "TB-SG15b",
                $"A with signs off: its branch signpost goes, the top one stays: {string.Join(", ", Of(off, SignKind.Signpost).Select(p => p.Trail))}");
            var again = new List<SignSpot>();
            TrailSignRules.Plan(Loose(), top, top, GradeScheme.NorthAmerican, again);
            Check(TrailSignRules.Key(again, 0) == TrailSignRules.Key(s, 0) && again.Count == s.Count, "TB-SG15c", "deterministic");
        }

        private static void SignKey()
        {
            List<SignTrail> t = Branch();
            List<SignSpot> a = SPlan(t), b = SPlan(Branch());
            Check(TrailSignRules.Key(a, 0) == TrailSignRules.Key(b, 0) && TrailSignRules.Key(a, 1) == TrailSignRules.Key(b, 1), "TB-SG12a", "deterministic keys");
            Check(TrailSignRules.Key(a, 0) != TrailSignRules.Key(a, 1), "TB-SG12b", "two trails, two keys");
            // B moved a little sideways at its bottom: B's key changes, A's does not (the signpost depends on B's first 20 m only)
            var moved = Branch();
            moved[1] = ST(TrailRules.Line(new float2(0f, 300f), new float2(230f, 600f), 20f), band: 1, grade: 10f);
            List<SignSpot> c = SPlan(moved);
            Check(TrailSignRules.Key(c, 1) != TrailSignRules.Key(a, 1), "TB-SG12c", "the moved trail re-keys");
            Check(TrailSignRules.Key(c, 0) == TrailSignRules.Key(a, 0) || Of(c, SignKind.Pole, 0).Count() != Of(a, SignKind.Pole, 0).Count(), "TB-SG12d",
                "the other trail keeps its key unless its own spots moved");
            Check(TrailSignRules.Key(new List<SignSpot>(), 0) == TrailSignRules.Key(a, 7), "TB-SG12e", "no spots: the empty key");
        }
    }
}
