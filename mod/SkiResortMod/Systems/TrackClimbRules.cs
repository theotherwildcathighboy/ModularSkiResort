// How far skiers must climb on foot on a cat track or a drawn trail that goes down into a valley and up again.
// PURE rules (tests/GradeBatch, TrackClimb.cs): the finished profile comes in: the heights after
// the grading, or the ground of a trail that is not graded.
// Skiers go from the higher end to the lower one, whatever way the track was drawn (TrailRules.DrawnUphill) and with two-way on too.
// The walk keeps a skier's speed: the drop gives it, friction and air take it, and a skater keeps going on flat ground and up a gentle
// slope for a while. The height that is left is climbed on foot.
// Engine notes: EngineNotes/TrackClimbRules.md (the constants and their sources)

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What a cat track or a trail asks of the skiers' legs. The stretches are in path order, whatever way they are skied.</summary>
    public sealed class TrackClimb
    {
        public static readonly TrackClimb None = new TrackClimb();

        /// <summary>One climb on foot: its first and last sample, the arc lengths there and the height (m).</summary>
        public struct Stretch
        {
            public int From, To;
            public float FromM, ToM, ClimbM;
        }

        public IReadOnlyList<Stretch> Stretches = new Stretch[0];
        /// <summary>The height climbed on foot in all (m).</summary>
        public float ClimbM;
        /// <summary>The longest climb is Stretches[Worst] (-1: none).</summary>
        public int Worst = -1;

        public bool Warn => ClimbM >= TrackClimbRules.WarnClimbM;

        /// <summary>The middle of the longest climb on the path; the path's start when there is none.</summary>
        public float2 SpotOn(GradePath path) => path.Xz[Worst < 0 ? 0 : math.min(path.Count - 1, (Stretches[Worst].From + Stretches[Worst].To) / 2)];

        /// <summary>Does the path step from sample i to i + 1 lie on a climb?</summary>
        public bool Covers(int i)
        {
            foreach (Stretch s in Stretches)
                if (i >= s.From && i < s.To)
                    return true;
            return false;
        }
    }

    /// <summary>What the warning reads of the game: the ground at a plan point, the lifts that stand (base xz, top xz), and whether the player
    /// can build a T-bar now.</summary>
    public sealed class ClimbHelp
    {
        public System.Func<float2, float> Height;
        public IReadOnlyList<float4> Lifts;
        public bool TBar;
    }

    public static class TrackClimbRules
    {
        /// <summary>Friction of skis on groomed snow, and the air drag per meter (0.5 x density x drag area / mass).</summary>
        public const float Friction = 0.05f, DragPerM = 0.0035f;
        /// <summary>The speed skiers keep to on a cat track (m/s), and the speed of a skater, which is also the speed at the start.</summary>
        public const float MaxSpeed = 8f, SkateSpeed = 1.5f;
        /// <summary>The speed skiers keep to on a trail (m/s): it carries them about 6 m up, so a roll or a bench of a trail stays quiet.</summary>
        public const float TrailMaxSpeed = 11f;
        /// <summary>A skater goes up this grade at most, and gains this height (m) before the legs are done. Each meter down gives one back.</summary>
        public const float SkateGrade = 0.04f, SkateClimbM = 3f;
        /// <summary>From this height on foot (m) the climb is a hike-out, and the tool warns. A climb under StretchMinM is a roll of the ground
        /// and does not count.</summary>
        public const float WarnClimbM = 10f, StretchMinM = 2f;
        /// <summary>Two climbs with less than this between them (m) are one.</summary>
        public const float StretchGapM = 15f;
        /// <summary>Ends this close in height (m) have no downhill way: the better direction counts.</summary>
        public const float LevelEndsM = 2f;
        /// <summary>The heights are averaged over this far to each side (m), so the terrain cells do not count as rolls.</summary>
        public const float SmoothM = 6f;
        /// <summary>Even slope is named only with this mean grade from end to end, and with no more than this cut or fill (m).</summary>
        public const float EvenMinGrade = 0.01f, EvenMaxEarthM = GradeParams.MaxRollEarthM;
        /// <summary>A lift carries the skiers up a climb when its base is this near to the way into it (from the lowest ground before the climb to
        /// its foot) and its top this near to its upper end (m).</summary>
        public const float LiftNearM = 60f;

        private const float G = 9.81f;

        public static TrackClimb Of(GradePath path, GradeProfile prof) => path == null || prof == null ? TrackClimb.None : Of(path.S, prof.Y);

        /// <summary>The speed cap of a cat track or of another trail.</summary>
        public static float SpeedCap(bool catTrack) => catTrack ? MaxSpeed : TrailMaxSpeed;

        /// <summary><paramref name="s"/>: arc lengths in even steps, <paramref name="y"/>: the heights there. A height that is not a number
        /// takes the one before it.</summary>
        public static TrackClimb Of(float[] s, float[] y, float maxSpeed = MaxSpeed)
        {
            if (s == null || y == null || s.Length != y.Length || s.Length < 3)
                return TrackClimb.None;
            float[] h = Smoothed(s, y);
            if (h == null)
                return TrackClimb.None;
            int n = h.Length;
            if (math.abs(h[n - 1] - h[0]) > LevelEndsM)
                return Walk(s, h, h[0] < h[n - 1], maxSpeed);
            TrackClimb there = Walk(s, h, false, maxSpeed);
            if (!(there.ClimbM > 0f))
                return there;
            TrackClimb back = Walk(s, h, true, maxSpeed);
            return back.ClimbM < there.ClimbM ? back : there;
        }

        /// <summary>A track or trail on the ground as it is: <paramref name="path"/> sampled with <paramref name="heightAt"/>.</summary>
        public static TrackClimb OnGround(GradePath path, System.Func<float2, float> heightAt, float maxSpeed = MaxSpeed) => OnGround(path, heightAt, maxSpeed, null, out float[] _);

        /// <summary>The same without the climbs that a lift takes. <paramref name="y"/>: the heights read.</summary>
        public static TrackClimb OnGround(GradePath path, System.Func<float2, float> heightAt, float maxSpeed, IReadOnlyList<float4> lifts, out float[] y)
        {
            y = null;
            if (path == null || heightAt == null)
                return TrackClimb.None;
            y = new float[path.Count];
            for (int i = 0; i < y.Length; i++)
                y[i] = heightAt(path.Xz[i]);
            return WithoutLifts(Of(path.S, y, maxSpeed), path, y, lifts);
        }

        /// <summary>The climbs that no lift carries the skiers up (<paramref name="lifts"/>: base xz, top xz). <paramref name="y"/>: the
        /// heights along the path.</summary>
        public static TrackClimb WithoutLifts(TrackClimb climb, GradePath path, float[] y, IReadOnlyList<float4> lifts)
        {
            if (climb == null || climb.Stretches.Count == 0 || lifts == null || lifts.Count == 0)
                return climb;
            var left = new List<TrackClimb.Stretch>();
            float total = 0f;
            int worst = -1;
            foreach (TrackClimb.Stretch s in climb.Stretches)
            {
                if (LiftGoesUp(s, path, y, lifts))
                    continue;
                if (worst < 0 || s.ClimbM > left[worst].ClimbM)
                    worst = left.Count;
                left.Add(s);
                total += s.ClimbM;
            }
            return left.Count == climb.Stretches.Count ? climb : left.Count == 0 ? TrackClimb.None : new TrackClimb { Stretches = left, ClimbM = total, Worst = worst };
        }

        private static bool LiftGoesUp(TrackClimb.Stretch s, GradePath path, float[] y, IReadOnlyList<float4> lifts)
        {
            int foot = Foot(s, y), head = foot == s.From ? s.To : s.From, step = foot == s.From ? -1 : 1;
            int low = foot;   // the lowest ground of the valley
            for (int i = foot + step; i >= 0 && i < y.Length && y[i] <= y[low] + 1f; i += step)
                if (y[i] < y[low])
                    low = i;
            foreach (float4 lift in lifts)
            {
                if (math.distance(lift.zw, path.Xz[head]) > LiftNearM)
                    continue;
                for (int i = foot; ; i += step)
                {
                    if (math.distance(lift.xy, path.Xz[i]) <= LiftNearM)
                        return true;
                    if (i == low)
                        break;
                }
            }
            return false;
        }

        private static int Foot(TrackClimb.Stretch s, float[] y) => y[s.From] <= y[s.To] ? s.From : s.To;

        /// <summary>The warning's text for a trail on the ground as it is, empty without one.</summary>
        public static GradeMsg Msg(TrackClimb climb, GradePath path = null, float[] y = null, ClimbHelp help = null) =>
            climb == null || !climb.Warn ? GradeMsg.Empty : Text(climb, TBarFits(climb, path, y, help) ? "REMEDY_TBAR" : "REMEDY_AROUND");

        /// <summary>The warning's text for a cat track, empty without one. It names one remedy, the first that helps: Smooth rolls, Even slope,
        /// a T-bar, another way. <paramref name="solve"/>: the profile with other settings (null = without crossed trails and lots).</summary>
        public static GradeMsg Msg(GradePath path, GradeProfile prof, GradeParams p, TrackClimb climb, ClimbHelp help = null, System.Func<GradeParams, GradeProfile> solve = null)
        {
            if (climb == null || !climb.Warn)
                return GradeMsg.Empty;
            solve = solve ?? (q => GradeProfile.Solve(path, prof.Ground, q));
            bool smooth = p.Mode == GradeProfileMode.SmoothRolls;
            string remedy =
                p.Mode == GradeProfileMode.FollowGround && Helps(path, p, GradeProfileMode.SmoothRolls, p.NoFill, help, solve) ? "REMEDY_SMOOTH"
                : EvenSlopeHelps(path, prof, p, help, solve) ? "REMEDY_EVEN"
                : p.NoFill && p.Mode != GradeProfileMode.ConstantGrade && Helps(path, p, GradeProfileMode.SmoothRolls, false, help, solve) ? "REMEDY_FILL"
                : TBarFits(climb, path, prof.Y, help) ? "REMEDY_TBAR"
                : smooth && !p.NoFill && math.max(prof.MaxCutM, prof.MaxFillM) > GradeParams.MaxRollEarthM - 1f ? "REMEDY_DEEP" : "REMEDY_AROUND";
            return Text(climb, remedy);
        }

        private static GradeMsg Text(TrackClimb climb, string remedy) => GradeMsg.Of("UPHILL_HELP", ("CLIMB", climb.ClimbM)).With(remedy);

        /// <summary>The same warning after the build: there is no other way to draw any more.</summary>
        public static GradeMsg Built(GradeMsg msg) => msg.Remedy == "REMEDY_AROUND" || msg.Remedy == "REMEDY_DEEP" ? GradeMsg.Of("UPHILL", msg.Args) : msg;

        /// <summary>Is this message the climb warning (Msg)?</summary>
        public static bool IsClimb(GradeMsg msg) => msg.Key == "UPHILL" || msg.Key == "UPHILL_HELP";

        /// <summary>Would this mode give a track without a climb?</summary>
        private static bool Helps(GradePath path, GradeParams p, GradeProfileMode mode, bool noFill, ClimbHelp help, System.Func<GradeParams, GradeProfile> solve)
        {
            GradeParams q = p.Clone();
            q.Mode = mode;
            q.NoFill = noFill;
            GradeProfile prof = solve(q);
            return prof.Feasible && (mode != GradeProfileMode.ConstantGrade || math.max(prof.MaxCutM, prof.MaxFillM) <= EvenMaxEarthM) &&
                   !WithoutLifts(Of(path, prof), path, prof.Y, help?.Lifts).Warn;
        }

        /// <summary>Would the Even slope check give a track without a climb? Not when it is on, not for Dig only (it fills no valley), not
        /// between ends of about the same height, and not when the ramp is too steep or needs a dam.</summary>
        private static bool EvenSlopeHelps(GradePath path, GradeProfile prof, GradeParams p, ClimbHelp help, System.Func<GradeParams, GradeProfile> solve)
        {
            float drop = math.abs(prof.Ground[path.Count - 1] - prof.Ground[0]);
            return p.Mode != GradeProfileMode.ConstantGrade && !p.NoFill && drop >= LevelEndsM && drop >= EvenMinGrade * path.LengthM &&
                   Helps(path, p, GradeProfileMode.ConstantGrade, false, help, solve);
        }

        /// <summary>Can a straight T-bar carry the skiers up the longest climb, by the limits of its own tool (TBarRules: length, grade up and
        /// down, tilt), and is no hike-out left then?</summary>
        public static bool TBarFits(TrackClimb climb, GradePath path, float[] y, ClimbHelp help)
        {
            if (help == null || !help.TBar || help.Height == null || path == null || y == null || climb.Worst < 0)
                return false;
            TrackClimb.Stretch s = climb.Stretches[climb.Worst];
            if (climb.ClimbM - s.ClimbM >= WarnClimbM)
                return false;
            int foot = Foot(s, y);
            float2 a = path.Xz[foot], b = path.Xz[foot == s.From ? s.To : s.From];
            float length = math.distance(a, b);
            if (!(length >= TBarRules.MinLengthM && math.length(new float2(length, y[s.To] - y[s.From])) <= TBarRules.MaxLengthM))
                return false;
            float2 along = (b - a) / length, right = new float2(along.y, -along.x);   // the riders' track lies right of the line, seen uphill
            int n = (int)math.ceil(4f * length / TBarRules.ShortWindowM);
            float step = length / n;
            float[] Row(float side)
            {
                var h = new float[n + 1];
                for (int i = 0; i <= n; i++)
                    h[i] = help.Height(a + along * (i * step) + right * side);
                return h;
            }
            return TBarRules.LineRefusal(length, Row(TBarRules.HalfGaugeM), Row(TBarRules.TrackInnerM), Row(TBarRules.TrackOuterM), step, false, 0f) == TBarRefusal.None;
        }

        private static float[] Smoothed(float[] s, float[] y)
        {
            int n = y.Length, first = 0;
            while (first < n && !math.isfinite(y[first]))
                first++;
            float length = s[n - 1] - s[0];
            if (first == n || !(length > 1f))
                return null;
            var sum = new double[n + 1];   // running sums: O(n) for any step
            float last = y[first];
            for (int i = 0; i < n; i++)
            {
                last = math.isfinite(y[i]) ? y[i] : last;
                sum[i + 1] = sum[i] + (last - y[first]);
            }
            int k = (int)math.floor(SmoothM * (n - 1) / length);
            var h = new float[n];
            for (int i = 0; i < n; i++)
            {
                int r = math.min(k, math.min(i, n - 1 - i));   // the same reach on both sides: a straight ramp stays one
                h[i] = (float)((sum[i + r + 1] - sum[i - r]) / (2 * r + 1)) + y[first];
            }
            return h;
        }

        /// <summary>One skier from the first sample to the last, or back (<paramref name="reversed"/>).</summary>
        private static TrackClimb Walk(float[] s, float[] h, bool reversed, float maxSpeed)
        {
            int n = h.Length;
            int At(int i) => reversed ? n - 1 - i : i;
            const float skateE = 0.5f * SkateSpeed * SkateSpeed;
            float maxE = 0.5f * maxSpeed * maxSpeed;
            float e = skateE, legs = SkateClimbM;   // the energy of motion per kg; the height the skater still has in the legs
            List<TrackClimb.Stretch> found = null;
            float total = 0f;
            int worst = -1;
            int from = -1, to = -1;   // the open climb: its first and its last step on foot
            float climbed = 0f, since = 0f;   // its height, and the way skied since its last step

            void Close()
            {
                if (from >= 0 && climbed >= StretchMinM)
                {
                    int a = At(from), b = At(to);
                    var one = new TrackClimb.Stretch { From = math.min(a, b), To = math.max(a, b), ClimbM = climbed };
                    one.FromM = s[one.From];
                    one.ToM = s[one.To];
                    found = found ?? new List<TrackClimb.Stretch>();
                    found.Add(one);
                    total += one.ClimbM;
                    if (worst < 0 || one.ClimbM > found[worst].ClimbM)
                        worst = found.Count - 1;
                }
                from = -1;
            }

            for (int i = 0; i < n - 1; i++)
            {
                float y0 = h[At(i)], y1 = h[At(i + 1)], rise = y1 - y0;
                float ds = math.abs(s[At(i + 1)] - s[At(i)]);
                if (!(ds > 1e-4f))
                    continue;
                float next = e - G * (rise + Friction * ds) - 2f * DragPerM * e * ds;
                float foot = 0f;
                if (next < skateE)
                {
                    // the part of the step after the momentum ran out
                    float part = rise > 0f ? rise * math.saturate((skateE - next) / math.max(1e-6f, e - next)) : 0f;
                    float skated = rise <= SkateGrade * ds ? math.min(part, legs) : 0f;
                    legs -= skated;
                    foot = part - skated;
                    next = skateE;
                }
                e = math.min(next, maxE);
                if (rise < 0f)
                    legs = math.min(SkateClimbM, legs - rise);
                if (foot > 0f)
                {
                    if (from < 0)
                    {
                        from = i;
                        climbed = 0f;
                    }
                    to = i + 1;
                    climbed += foot;
                    since = 0f;
                }
                else if (from >= 0 && (since += ds) > StretchGapM)
                    Close();   // the skier glides or skates again
            }
            Close();
            if (found == null)
                return TrackClimb.None;
            if (reversed)
            {
                found.Reverse();
                worst = found.Count - 1 - worst;
            }
            return new TrackClimb { Stretches = found, ClimbM = total, Worst = worst };
        }
    }
}
