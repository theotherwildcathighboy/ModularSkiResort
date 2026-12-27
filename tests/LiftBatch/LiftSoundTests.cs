// The lift sounds (LiftSoundRules, LS387-1 to LS387-13): the table and the catalog (1, 2), passes at the towers (3, 4, 8, 9),
// who gets a voice and when it stops (5 to 7, 12), the samples (10), the source text (11) and the first frames after a load (13).
// The bang of an avalanche blast (LS394-1 to LS394-3): the times of a series, its clips and where it is played.
// The rumble of a slide (LS403-1, LS403-2): its clip has no seam, no glass and no click, and never comes from the game's collapse sound.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;
using R = SkiResortMod.Systems.LiftSoundRules;

namespace LiftBatch
{
    public static unsafe class LiftSoundTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "sound/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Table();
            Types();
            PassesAgainstWalk();
            OneRound();
            Voices();
            StopAndFade();
            Steal();
            TwoLoopsOneStation();
            Arming();
            PassLimits();
            Towers();
            Samples();
            Wav();
            Source();
            BlastTimes();
            BlastClips();
            BlastSource();
            RumbleClip();
            RumbleSource();
        }

        private static void Table()
        {
            const string W = "LS387-1";
            var kinds = Enum.GetValues(typeof(LiftSoundKind)).Cast<LiftSoundKind>().Where(k => k != LiftSoundKind.None).ToArray();
            Check(R.Table.Length == kinds.Length, W, $"{R.Table.Length} rows for {kinds.Length} kinds");
            for (int i = 0; i < R.Table.Length; i++)
            {
                LiftSoundDef d = R.Table[i];
                Check((int)d.Kind == i, W, $"row {i} is {d.Kind}: the job reads a row by its kind");
                bool blast = d.Kind == LiftSoundKind.Blast;
                Check(d.Volume > 0f && d.Volume <= (blast ? 0.6f : 0.4f), W, $"{d.Kind} volume {d.Volume}: a lift is a quiet sound");
                Check(d.Pitch >= 0.3f && d.Pitch <= 1.5f && d.MinM >= 1f && d.MaxM > d.MinM && d.MaxM <= (blast ? 1000f : 120f), W, $"{d.Kind} pitch or reach");
                Check(d.Priority > 128, W, $"{d.Kind} priority {d.Priority}: the game's own effects use up to 128, ours must lose first");
                Check(d.Loop == (d.Kind < LiftSoundKind.PassChair), W, $"{d.Kind} loops: {d.Loop}");
                Check(!d.Loop || d.FadeInS >= 0.5f && d.FadeOutS >= 0.5f, W, $"{d.Kind} starts or stops hard");
                Check(string.IsNullOrEmpty(d.Vanilla) == blast && d.Id.All(c => c == '-' || c >= 'a' && c <= 'z'), W, $"{d.Kind} names");
            }
            Check(R.Table.Select(d => d.Id).Distinct().Count() == R.Table.Length, W, "two kinds share one file name");
            Check(R.Table[(int)LiftSoundKind.DriveTBar].Volume < R.Table[(int)LiftSoundKind.DriveChair].Volume &&
                  R.Table[(int)LiftSoundKind.PassTBar].Volume < R.Table[(int)LiftSoundKind.PassChair].Volume, W, "the T-bar is not the softer one");
            // Unity mixes 32 sources at once in this game: the city must keep most of them
            Check(R.VoiceCount <= 14, W, $"{R.VoiceCount} voices");
            Check(R.MaxReachM <= 120f, W, $"a lift is heard from {R.MaxReachM} m: the blast must not widen the search for lifts");
            Check(R.PassSource == R.Table[(int)LiftSoundKind.PassChair].Vanilla, W, "the pass kinds name another source than the one that is cut");
            Report.Add($"{R.Table.Length} kinds, {R.VoiceCount} looping voices, reach {R.MaxReachM} m");
        }

        /// <summary>LS394-1: a bang comes with the time the sound takes, many blasts at once become a short series, and nothing stays over.</summary>
        private static void BlastTimes()
        {
            const string W = "LS394-1";
            float reach = R.Table[(int)LiftSoundKind.Blast].MaxM;
            var b = new BlastSoundRules();
            Check(!b.Next(0.0, out _), W, "a bang without a blast");
            Check(b.Add(new float3(0f, 340f, 0f), float3.zero, reach, 10.0) && !b.Next(10.9, out _) && b.Next(11.01, out float3 at) && at.y == 340f && b.Waiting == 0, W,
                "a blast 340 m away is not heard one second later");
            Check(!b.Add(new float3(reach + 1f, 0f, 0f), float3.zero, reach, 20.0) && b.Waiting == 0, W, "a blast beyond the reach waits for nothing");
            var rnd = new System.Random(394);
            for (int run = 0; run < 300; run++)
            {
                b.Clear();
                double last = double.NegativeInfinity, minGap = double.MaxValue;
                int heard = 0, blasts = 0, most = 0;
                for (int frame = 0; frame < 60 * 60; frame++)
                {
                    double now = frame / 60.0;
                    if (frame < 40 * 60 && rnd.Next(run % 2 == 0 ? 20 : 400) == 0)
                    {
                        blasts++;
                        b.Add(new float3((float)rnd.NextDouble() * reach, 0f, 0f), float3.zero, reach, now);
                    }
                    most = math.max(most, b.Waiting);
                    if (!b.Next(now, out _))
                        continue;
                    heard++;
                    minGap = math.min(minGap, now - last);
                    last = now;
                }
                bool ok = most <= BlastSoundRules.MostWaiting && minGap >= BlastSoundRules.GapS - 0.02 && b.Waiting == 0 && heard > 0 && heard <= blasts && last < 50.0;
                if (!ok || run < 2)
                    Check(ok, W, $"run {run}: {heard} bangs of {blasts} blasts, gap {minGap:F2} s, {most} waited, the last at {last:F1} s");
            }
        }

        /// <summary>LS394-2: the clips are ready to play, not too long, and a dull thump rather than a crack.</summary>
        private static void BlastClips()
        {
            const string W = "LS394-2";
            int n = 0;
            for (int v = 1; v <= R.MaxVariants; v++)
            {
                string file = "mod/SkiResortMod/Sounds/blast" + (v == 1 ? "" : "-" + v) + ".wav";
                if (!File.Exists(file))
                    continue;
                n++;
                float[] x = R.ReadWav(File.ReadAllBytes(file), out int channels, out int rate, out string problem);
                if (!Check(x != null && channels == 1 && rate == 44100, W, $"{file}: {problem}, {channels} channel(s), {rate} Hz"))
                    continue;
                double seconds = x.Length / (double)rate, all = 0, early = 0, dull = 0, low = 0;
                double k = 1.0 - Math.Exp(-2.0 * Math.PI * 250.0 / rate);
                for (int i = 0; i < x.Length; i++)
                {
                    low += k * (x[i] - low);
                    all += x[i] * x[i];
                    dull += low * low;
                    early += i < 0.3 * rate ? x[i] * x[i] : 0;
                }
                Check(seconds >= 2.0 && seconds <= 3.5, W, $"{file}: {seconds:F1} s");
                Check(early > 0.7 * all && early < 0.95 * all, W, $"{file}: {100 * early / all:F0} % of the energy in the first 0.3 s, the rest is the echoes");
                Check(dull > 0.6 * all, W, $"{file}: {100 * dull / all:F0} % of the energy is low");
                Check(math.abs(x[0]) < 0.02f && math.abs(x[x.Length - 1]) < 0.002f, W, $"{file}: starts or ends with a click");
            }
            Check(n >= 2, W, $"{n} clip(s): a series would sound like one record");
        }

        /// <summary>LS394-3: both ways of a controlled release bang once, and a natural slide does not.</summary>
        private static void BlastSource()
        {
            const string W = "LS394-3";
            string dir = "mod/SkiResortMod/Systems/", look = File.ReadAllText(dir + "SkiHazardSystem.Look.cs"), sys = File.ReadAllText(dir + "LiftSoundSystem.cs");
            Check(look.Split(new[] { " Bang(path);" }, StringSplitOptions.None).Length == 3, W, "the release and the bridge's test release bang, each once");
            Check(!File.ReadAllText(dir + "SkiHazardSystem.Slide.cs").Contains("Bang("), W, "a natural slide has no blast");
            int silent = look.IndexOf("            if (silent)\n                return;", StringComparison.Ordinal);
            Check(silent > 0 && silent < look.IndexOf(" Bang(path);", StringComparison.Ordinal), W, "a release that comes back with a load must stay silent");
            Check(sys.IndexOf("DropLostClips();   //", StringComparison.Ordinal) < sys.IndexOf("PlayBlast();", StringComparison.Ordinal), W, "a destroyed clip must be found before the bang");
        }

        /// <summary>The common audio filter of the second order (Q 0.707), run twice: what is over or under <paramref name="hz"/>.</summary>
        private static double[] Band(double[] x, int rate, double hz, bool over)
        {
            double w = 2.0 * Math.PI * hz / rate, c = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2.0), a0 = 1.0 + alpha;
            double side = (over ? 1.0 + c : 1.0 - c) / 2.0 / a0, mid = (over ? -(1.0 + c) : 1.0 - c) / a0, a1 = -2.0 * c / a0, a2 = (1.0 - alpha) / a0;
            for (int run = 0; run < 2; run++)
            {
                var y = new double[x.Length];
                double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
                for (int i = 0; i < x.Length; i++)
                {
                    y[i] = side * x[i] + mid * x1 + side * x2 - a1 * y1 - a2 * y2;
                    x2 = x1; x1 = x[i]; y2 = y1; y1 = y[i];
                }
                x = y;
            }
            return x;
        }

        private static double Energy(double[] x, int from, int count)
        {
            double sum = 0.0;
            for (int i = from; i < from + count; i++)
                sum += x[i] * x[i];
            return sum;
        }

        /// <summary>The pieces of 5 ms over 3 kHz that stand 6 dB out of the 0.3 s around them: glass, metal and clicks do, powder does not.</summary>
        private static int Bursts(double[] x, int rate)
        {
            double[] high = Band(x, rate, 3000.0, true);
            int step = rate / 200, n = 0;
            double[] parts = Enumerable.Range(0, x.Length / step).Select(i => Energy(high, i * step, step)).ToArray();
            for (int i = 0; i < parts.Length; i++)
            {
                double[] near = parts.Skip(i - 30).Take(math.min(i, 30) + 31).OrderBy(v => v).ToArray();
                n += parts[i] > 4.0 * near[near.Length / 2] ? 1 : 0;
            }
            return n;
        }

        /// <summary>LS403-1: the rumble is low, even, without a burst over 3 kHz, and its end runs into its start.</summary>
        private static void RumbleClip()
        {
            const string W = "LS403-1", F = "mod/SkiResortMod/Sounds/rumble.wav";
            float[] raw = R.ReadWav(File.ReadAllBytes(F), out int channels, out int rate, out string problem);
            if (!Check(raw != null && channels == 1 && rate == 44100, W, $"{problem}, {channels} channel(s), {rate} Hz"))
                return;
            int n = raw.Length, half = n / 2;
            double[] x = Enumerable.Range(0, n).Select(i => (double)raw[(i + half) % n]).ToArray();   // the seam is in the middle now
            double all = Energy(x, 0, n), low = Energy(Band(x, rate, 200.0, false), 0, n) / all, high = Energy(Band(x, rate, 3000.0, true), 0, n) / all;
            Check(n > 12 * rate && n < 20 * rate, W, $"{n / (double)rate:F1} s: a slide would hear the same piece twice, or the file is too large");
            // over half is deep, and enough is over 200 Hz for a laptop speaker, which plays nothing deeper
            Check(low > 0.6 && low < 0.85 && high > 1e-5 && high < 0.01, W, $"{100 * low:F0} % of the energy under 200 Hz, {100 * high:F3} % over 3 kHz");
            Check(raw.Max(v => math.abs(v)) <= 0.92f && math.sqrt(all / n) > 0.15, W, "too quiet, or it clips");
            Check(Bursts(x, rate) == 0, W, $"{Bursts(x, rate)} bursts over 3 kHz");
            int piece = rate / 2;
            double[] levels = Enumerable.Range(0, n / piece).Select(i => 10.0 * Math.Log10(Energy(x, i * piece, piece) / piece)).ToArray();
            Check(levels.Max() - levels.Min() < 8.0, W, $"{levels.Max() - levels.Min():F1} dB between the loudest and the softest half second");
            double jump = 0.0;
            for (int i = 1; i < n; i++)
                jump = math.max(jump, i == half ? 0.0 : math.abs(x[i] - x[i - 1]));
            Check(math.abs(x[n - half] - x[n - half - 1]) <= jump, W, "a click at the seam");
            // the measure itself: a soft ring of glass and one click are found
            for (int i = 0; i < rate / 50; i++)
                x[rate + i] += 0.04 * Math.Sin(2.0 * Math.PI * 5200.0 * i / rate) * Math.Exp(-i / (0.005 * rate));
            Check(Bursts(x, rate) > 0, W, "the measure does not find a ring of glass");
            Report.Add($"rumble {n / (double)rate:F0} s, {100 * low:F0} % under 200 Hz, no burst over 3 kHz");
        }

        /// <summary>LS403-2: the rumble has our clip or none. The game's collapse sound has breaking glass in it and gives only its settings.</summary>
        private static void RumbleSource()
        {
            const string W = "LS403-2";
            string asset = File.ReadAllText("mod/SkiResortMod/Systems/AvalancheCloudAsset.cs");
            Check(asset.Contains("RumbleFile = \"rumble.wav\"") && asset.Split(new[] { "m_AudioClip = " }, StringSplitOptions.None).Length == 2 &&
                  asset.Contains("sfx.m_AudioClip = LiftSoundAsset.MakeClip("), W, "the rumble takes another clip than ours");
            int read = asset.IndexOf("LiftSoundAsset.ReadFile(RumbleFile", StringComparison.Ordinal), none = asset.IndexOf("no rumble: {RumbleFile}", StringComparison.Ordinal);
            Check(read > 0 && read < none && none < asset.IndexOf("rumble.name = RumbleEffectName", StringComparison.Ordinal), W, "without the file there must be no prefab, and one line that says so");
        }

        private static void Types()
        {
            const string W = "LS387-2";
            foreach (LiftTypeDef t in SkiCatalog.Lifts)
            {
                R.KindsOf(t.Id, out LiftSoundKind drive, out LiftSoundKind roll, out LiftSoundKind pass);
                Check(drive <= LiftSoundKind.DriveTram, W, $"{t.Id} has no motor sound");
                if (t.Mover == MoverKind.Shuttle)
                    Check(drive == LiftSoundKind.DriveTram, W, $"{t.Id} is a shuttle and hums like {drive}");
                else
                    Check(pass != LiftSoundKind.None && pass >= LiftSoundKind.PassChair && drive != LiftSoundKind.DriveTram, W, $"{t.Id}: {drive}, {roll}, {pass}");
            }
            R.KindsOf("tbar", out LiftSoundKind td, out LiftSoundKind tr, out LiftSoundKind tp);
            Check(td == LiftSoundKind.DriveTBar && tr == LiftSoundKind.None && tp == LiftSoundKind.PassTBar, W, "the T-bar's own kinds");
            R.KindsOf("gondola", out LiftSoundKind gd, out _, out LiftSoundKind gp);
            Check(gd == LiftSoundKind.DriveGondola && gp == LiftSoundKind.PassCabin, W, "the gondola's own kinds");
        }

        private static bool Pass(double[] offsets, double length, double phase, double step, double s)
        {
            fixed (double* o = offsets)
                return R.Passes(o, offsets.Length, length, phase, step, s);
        }

        private static void PassesAgainstWalk()
        {
            const string W = "LS387-3";
            var rnd = new System.Random(387);
            int hits = 0, wrong = 0;
            for (int run = 0; run < 4000; run++)
            {
                double length = 50 + rnd.NextDouble() * 3000;
                var offsets = new double[rnd.Next(1, 40)];
                for (int i = 0; i < offsets.Length; i++)
                    offsets[i] = rnd.NextDouble() * length;
                Array.Sort(offsets);
                double phase = rnd.NextDouble() * length, step = 0.01 + rnd.NextDouble() * 3.0, s = rnd.NextDouble() * length;
                if (run % 3 == 0)
                    s = R.Wrap(offsets[rnd.Next(offsets.Length)] + phase + step * (rnd.NextDouble() * 2 - 0.5), length);   // near a carrier
                bool want = false;
                foreach (double o in offsets)
                {
                    double ahead = R.Wrap(s - (o + phase), length);   // how far the tower is in front of the carrier before the step
                    want |= ahead > 1e-9 && ahead <= step - 1e-9;
                }
                bool edge = offsets.Any(o => { double a = R.Wrap(s - (o + phase), length); return a < 1e-6 || a > length - 1e-6 || math.abs(a - step) < 1e-6; });
                if (edge)
                    continue;
                bool got = Pass(offsets, length, phase, step, s);
                hits += got ? 1 : 0;
                wrong += got != want ? 1 : 0;
            }
            Check(wrong == 0 && hits > 200, W, $"{wrong} of 4000 passes differ from the walk ({hits} hits)");
            Check(!Pass(new double[0], 100, 0, 1, 5) && !Pass(new[] { 5.0 }, 100, 0, 0, 5) && !Pass(new[] { 5.0 }, 0, 0, 1, 5), W, "no carrier, no travel or no loop passes a tower");
            Check(Pass(new[] { 5.0 }, 100, 0, 100, 77), W, "a step of a whole round passes every tower");
        }

        private static void OneRound()
        {
            const string W = "LS387-4";
            foreach (double step in new[] { 0.021, 0.0417, 0.3333, 0.77 })
            {
                const double Length = 641.3;
                var offsets = Enumerable.Range(0, 36).Select(i => i * Length / 36).ToArray();
                double phase = 11.7;
                int n = 0;
                for (double moved = 0; moved < Length - 1e-9; moved += step)
                {
                    double d = math.min(step, Length - moved);
                    n += Pass(offsets, Length, phase, d, 317.77) ? 1 : 0;
                    phase = R.Wrap(phase + d, Length);
                }
                Check(n == 36, W, $"step {step}: {n} passes of 36 carriers in one round");
            }
        }

        /// <summary>A small world: lifts with one drive each on a line, all of the chair kind.</summary>
        private sealed class World
        {
            public R.Row[] Rows = new R.Row[R.Table.Length];
            public R.Voice[] Voices = new R.Voice[R.VoiceCount];
            public R.Source[] Sources;
            public R.LoopStep[] Loops;
            public float Now;
            public int Busy;

            public World(int lifts, float gapM)
            {
                int first = 0;
                for (int k = 0; k < Rows.Length; k++)
                {
                    LiftSoundDef d = R.Table[k];
                    Rows[k] = new R.Row { MaxM = d.MaxM, FadeOutS = d.FadeOutS, First = first, Count = d.Voices, Ready = 1 };
                    first += d.Voices;
                }
                Sources = new R.Source[lifts];
                Loops = new R.LoopStep[lifts];
                for (int i = 0; i < lifts; i++)
                {
                    Sources[i] = new R.Source { Position = new float3(i * gapM, 0f, 0f), Key = 8 * (i + 1) + 1, Loop = i, Kind = LiftSoundKind.DriveChair };
                    Loops[i] = new R.LoopStep { On = 1, Near = 1, Length = 100, Pass = LiftSoundKind.PassChair };
                }
            }

            public void Step(float3 camera, float dt = 0.1f)
            {
                Now += dt;
                fixed (R.Voice* v = Voices) fixed (R.Source* s = Sources) fixed (R.LoopStep* l = Loops) fixed (R.Row* r = Rows)
                    Busy = R.Assign(v, Voices.Length, s, Sources.Length, l, r, Rows.Length, camera, Now);
            }

            public long[] Playing => Voices.Where(v => v.Key != 0).Select(v => v.Key).OrderBy(k => k).ToArray();
        }

        private static void Voices()
        {
            const string W = "LS387-5";
            int pool = R.Table[(int)LiftSoundKind.DriveChair].Voices;
            var w = new World(20, 4f);
            for (int i = 0; i < 40; i++)
                w.Step(float3.zero);
            Check(w.Playing.Length == pool, W, $"{w.Playing.Length} lifts sound at once, the pool has {pool}");
            Check(w.Playing.SequenceEqual(Enumerable.Range(1, pool).Select(i => 8L * i + 1)), W, "the nearest lifts do not have the voices: " + string.Join(",", w.Playing));
            Check(w.Voices.Where(v => v.Key != 0).All(v => v.Act == R.VoiceAct.Play), W, "a voice in use does not repeat Play");
            for (int i = 0; i < w.Loops.Length; i++)
                w.Loops[i].On = 0;
            w.Step(float3.zero);
            Check(w.Playing.Length == 0, W, "standing lifts sound");
            for (int i = 0; i < 60; i++)
                w.Step(float3.zero);
            Check(w.Busy == 0, W, "the voices never come to rest");

            // the camera trembles at the edge of the reach: no on and off
            var e = new World(1, 1f);
            float max = R.Table[(int)LiftSoundKind.DriveChair].MaxM;
            int changes = 0;
            bool was = false;
            for (int i = 0; i < 200; i++)
            {
                e.Step(new float3(0f, max + (i % 2 == 0 ? -1f : 1f), 0f));
                bool on = e.Playing.Length > 0;
                changes += on != was ? 1 : 0;
                was = on;
            }
            Check(changes == 1 && was, W, $"{changes} changes at the edge of the reach");
            e.Step(new float3(0f, max * 1.2f, 0f));
            Check(e.Playing.Length == 0, W, "a lift out of reach sounds");
            var n = new World(1, 1f);
            n.Rows[(int)LiftSoundKind.DriveChair].Ready = 0;
            n.Step(float3.zero);
            Check(n.Playing.Length == 0, W, "a kind without a clip gets a voice: AudioManager would throw");
            n.Rows[(int)LiftSoundKind.DriveChair].Ready = 1;
            n.Step(new float3(float.NaN));
            Check(n.Playing.Length == 0, W, "a camera without a place gets a voice");
        }

        private static void StopAndFade()
        {
            const string W = "LS387-6";
            var w = new World(1, 1f);
            w.Step(float3.zero);
            int v = Array.FindIndex(w.Voices, x => x.Key != 0);
            Check(v >= 0, W, "no voice for the only lift");
            w.Loops[0].On = 0;
            w.Step(float3.zero);
            Check(w.Voices[v].Act == R.VoiceAct.Stop && w.Voices[v].Key == 0, W, "a lift that stands keeps its voice");
            w.Step(float3.zero);
            Check(w.Voices[v].Act == R.VoiceAct.None, W, "Stop is said twice");
            w.Loops[0].On = 1;
            w.Step(float3.zero);
            Check(w.Voices[v].Key == 0, W, "a voice is used again while it still fades: the sound would jump to another place");
            w.Now += 10f;
            w.Step(float3.zero);
            Check(w.Playing.Length == 1, W, "the voice does not come back");
            w.Sources = new R.Source[0];
            w.Voices[0].Act = R.VoiceAct.None;
            w.Step(float3.zero);
            Check(w.Playing.Length == 0, W, "a removed lift keeps its voice");
        }

        private static void TwoLoopsOneStation()
        {
            const string W = "LS387-12";
            var w = new World(2, 0f);
            w.Sources[1].Key = w.Sources[0].Key;
            int plays = 0, stops = 0;
            void Count(int frames)
            {
                plays = stops = 0;
                for (int i = 0; i < frames; i++)
                {
                    int had = w.Playing.Length;
                    w.Step(float3.zero, 1f / 60f);
                    plays += w.Playing.Length > had ? 1 : 0;
                    stops += w.Voices.Count(v => v.Act == R.VoiceAct.Stop);
                }
            }
            w.Loops[0].On = 0;   // the first one is held
            Count(600);
            Check(plays == 1 && stops == 0 && w.Playing.Length == 1, W, $"the first loop is held: {plays} starts and {stops} stops in 600 frames");
            (w.Loops[0], w.Loops[1]) = (w.Loops[1], w.Loops[0]);   // a new loop cache numbers them the other way round
            Count(600);
            Check(plays == 0 && stops == 0 && w.Playing.Length == 1, W, $"new numbers: {plays} starts and {stops} stops");
            w.Loops[1].On = 1;
            Count(60);
            Check(plays == 0 && w.Playing.Length == 1, W, "two loops at one wheel sound twice");
            w.Loops[0].On = 0;
            Count(60);
            Check(stops == 0 && w.Playing.Length == 1, W, "the second loop does not carry the sound on");
            w.Loops[1].On = 0;
            Count(60);
            Check(stops == 1 && w.Playing.Length == 0, W, "both stand and it sounds");
        }

        private static void Arming()
        {
            const string W = "LS387-13";
            const string Why = "no pass sound at the towers: its source clip gives no samples";
            Check(R.StateOf(false, 0) == R.ClipState.Silent && R.StateOf(false, 1) == R.ClipState.Silent, W, "a kind without a clip is not silent");
            Check(R.StateOf(true, 0) == R.ClipState.Waiting && R.StateOf(true, 1) == R.ClipState.Ready, W, "a kind with a clip waits for its one row");
            int kinds = R.Table.Length, firstPass = (int)LiftSoundKind.PassChair;

            // the cut fails in frame 1, the game initializes the prefabs of the loops in frame 3
            var a = new R.Arming();
            var states = new R.ClipState[kinds];
            int frame = 0;
            bool done = false;
            while (!done && frame < R.Arming.MostTries)
            {
                frame++;
                a.Next();
                if (frame == 1)
                    a.Cut(Why);
                for (int k = 0; k < kinds; k++)
                    states[k] = R.StateOf(k < firstPass, frame >= 3 ? 1 : 0);
                done = a.Done(states, false);
            }
            Check(frame == 3, W, $"done in frame {frame}: kinds that can never sound hold the line up");
            string line = a.Line(states, "report");
            Check(line.Contains(Why), W, "the line does not say why the pass sound is missing: " + line);
            Check(line.StartsWith($"{firstPass} of {kinds} sounds") && line.Contains("silent: pass-chair, pass-cabin, pass-tbar"), W, "the line: " + line);

            // the source clip still loads: the line waits, and not for ever
            var b = new R.Arming();
            b.Next();
            b.Cut(null);
            Check(!b.Done(states, true), W, "the line does not wait for the cut");
            int tries = 1;
            while (!b.Next())
                tries++;
            Check(tries + 1 == R.Arming.MostTries && b.Done(states, true), W, "the wait has no end");

            // the sounds must not wait for the line
            string sys = File.ReadAllText("mod/SkiResortMod/Systems/LiftSoundSystem.cs");
            Check(sys.Contains("private void Arm()") && sys.Contains("Arm();\n                Step();"), W, "a frame that arms does not play what is ready");
            Check(sys.IndexOf("m_Asset.Shuffle(", StringComparison.Ordinal) < sys.IndexOf("DropLostClips();", StringComparison.Ordinal) &&
                  sys.IndexOf("DropLostClips();", StringComparison.Ordinal) < sys.IndexOf("new SoundJob", StringComparison.Ordinal), W,
                  "a destroyed clip must be found after the last change of a clip and before the job");
        }

        private static void Steal()
        {
            const string W = "LS387-7";
            int pool = R.Table[(int)LiftSoundKind.DriveChair].Voices;
            var w = new World(pool + 1, 0f);
            for (int i = 0; i <= pool; i++)
                w.Sources[i].Position = new float3(i == pool ? 500f : 60f + i, 0f, 0f);
            for (int i = 0; i < 20; i++)
                w.Step(float3.zero);
            Check(w.Playing.Length == pool, W, "the pool is not full");
            w.Sources[pool].Position = new float3(5f, 0f, 0f);
            int most = 0;
            for (int i = 0; i < 40; i++)
            {
                w.Step(float3.zero);
                most = math.max(most, pool - w.Playing.Length);
            }
            Check(w.Playing.Contains(w.Sources[pool].Key) && w.Playing.Length == pool, W, "the near lift gets no voice");
            Check(!w.Playing.Contains(w.Sources[pool - 1].Key), W, "it did not take the farthest one's");
            Check(most == 1, W, $"{most} voices were given up for one lift");
        }

        private static void PassLimits()
        {
            const string W = "LS387-8";
            var w = new World(1, 1f);
            var offsets = Enumerable.Range(0, 20).Select(i => i * 5.0).ToArray();
            w.Loops[0].Count = offsets.Length;
            var towers = Enumerable.Range(0, 30).Select(i => new R.Tower { Position = new float3(i, 0f, 0f), S = i * 3.1, LastS = -99f }).ToArray();
            int Frame(float3 camera, float now, float dt, ref float budget)
            {
                int* into = stackalloc int[3];
                fixed (R.Tower* t = towers) fixed (R.LoopStep* l = w.Loops) fixed (double* o = offsets) fixed (R.Row* r = w.Rows)
                    return R.CollectPasses(t, towers.Length, l, o, r, camera, now, dt, ref budget, into, 3);
            }
            float b = 0f, time = 0f;
            int n = 0;
            const float Dt = 1f / 60f, Seconds = 20f;
            for (; time < Seconds; time += Dt)
            {
                w.Loops[0].Step = 5.0 * 8 * Dt;   // speed 8
                n += Frame(float3.zero, time, Dt, ref b);
                w.Loops[0].Phase = R.Wrap(w.Loops[0].Phase + w.Loops[0].Step, 100);
            }
            Check(n > Seconds * R.PassesPerS * 0.5f && n <= Seconds * R.PassesPerS + R.PassBurst, W, $"{n} passes in {Seconds} s at speed 8");
            Report.Add($"30 towers beside the camera, a chair each 5 m, speed 8: {n / Seconds:F1} passes a second");

            var one = new[] { towers[0] };
            towers = one;
            towers[0].LastS = -99f;
            towers[0].S = 50.0;
            float last = -99f, least = 99f;
            for (int i = 0; i < 1200; i++)
            {
                if (Frame(float3.zero, time, Dt, ref b) > 0)
                {
                    least = math.min(least, time - last);
                    last = time;
                }
                w.Loops[0].Phase = R.Wrap(w.Loops[0].Phase + w.Loops[0].Step, 100);
                time += Dt;
            }
            Check(least >= R.TowerGapS - 1e-3f && least < 1f, W, $"one tower sounds again after {least:F2} s");

            // the sound begins PassLeadS before the carrier is at the tower
            towers[0].LastS = -99f;
            w.Loops[0].Count = 1;
            w.Loops[0].Phase = 0.0;
            w.Loops[0].Step = 2.5 * Dt;
            b = 1f;
            for (int i = 0; i < 1800 && Frame(float3.zero, time, Dt, ref b) == 0; i++, time += Dt)
                w.Loops[0].Phase = R.Wrap(w.Loops[0].Phase + w.Loops[0].Step, 100);
            double early = (50.0 - w.Loops[0].Phase) / 2.5, lead = R.PassLeadS(w.Loops[0].Pass);
            Check(math.abs(early - lead) < 0.05, W, $"the sound starts {early:F2} s before the tower, not {lead:F2} s");
            w.Loops[0].Count = offsets.Length;
            w.Loops[0].Step = 5.0 * 8 * Dt;

            int Quiet(Action change, float3 camera)
            {
                change();
                int c = 0;
                for (int i = 0; i < 300; i++)
                {
                    c += Frame(camera, time, Dt, ref b);
                    w.Loops[0].Phase = R.Wrap(w.Loops[0].Phase + w.Loops[0].Step, 100);
                    time += Dt;
                }
                return c;
            }
            Check(Quiet(() => { }, float3.zero) > 0, W, "the control case is silent");
            Check(Quiet(() => { }, new float3(0f, 200f, 0f)) == 0, W, "a tower out of reach sounds");
            Check(Quiet(() => w.Loops[0].Near = 0, float3.zero) == 0, W, "a loop out of reach sounds");
            Check(Quiet(() => { w.Loops[0].Near = 1; w.Loops[0].On = 0; }, float3.zero) == 0, W, "a standing lift clacks");
            Check(Quiet(() => { w.Loops[0].On = 1; w.Rows[(int)LiftSoundKind.PassChair].Ready = 0; }, float3.zero) == 0, W, "a pass without a clip is asked for");
            Check(Quiet(() => { w.Rows[(int)LiftSoundKind.PassChair].Ready = 1; w.Loops[0].Pass = LiftSoundKind.None; }, float3.zero) == 0, W, "a loop without a pass kind clacks");
        }

        private static void Towers()
        {
            const string W = "LS387-9";
            var into = new List<double>();
            // station arc, edge 1, node 2 (3 m), edge 3, node 4 (no lane of its own), edge 5, station arc, and the same down
            long[] owner = { 0, 1, 2, 3, 5, 0, 5, 3, 2, 1 };
            double[] length = { 6, 80, 3, 90, 70, 6, 70, 90, 3, 80 };
            var start = new double[owner.Length];
            for (int i = 1; i < start.Length; i++)
                start[i] = start[i - 1] + length[i - 1];
            double total = length.Sum();
            R.TowersOf(owner, start, total, into);
            Check(into.Count == 4, W, $"{into.Count} tower places, want 4 (two towers, two sides): {string.Join(" ", into)}");
            Check(into.Count == 4 && math.abs(into[0] - 87.5) < 1e-9 && math.abs(into[1] - 179.0) < 1e-9, W, "the places: " + string.Join(" ", into));
            R.TowersOf(new long[] { 0, 1, 0, 1 }, new double[] { 0, 6, 100, 106 }, 200, into);
            Check(into.Count == 0, W, "a lift without a middle tower has one");
        }

        private static void Samples()
        {
            const string W = "LS387-10";
            const int Rate = 44100;
            var rnd = new System.Random(5);
            var loop = new float[Rate * 3 * 2];
            for (int i = 0; i < loop.Length; i++)
                loop[i] = (float)(rnd.NextDouble() - 0.5) * 0.1f;
            int hit = (int)(1.7 * Rate);
            for (int f = 0; f < Rate / 10; f++)
                for (int c = 0; c < 2; c++)
                    loop[(hit + f) * 2 + c] += (float)math.exp(-f / 900.0) * 0.6f * (f % 2 == 0 ? 1 : -1);
            int found = R.FindHit(loop, 2, Rate, (int)(R.PassClipS * Rate));
            Check(math.abs(found - hit) <= Rate / 100, W, $"the hit is at {hit}, found {found}");
            float[] cut = R.CutHit(loop, 2, Rate, R.PassClipS);
            Check(cut != null && cut.Length == (int)(R.PassClipS * Rate) * 2, W, "the length of the cut");
            Check(math.abs(cut.Max(x => math.abs(x)) - 0.8f) < 1e-4f && math.abs(cut[0]) < 0.01f && math.abs(cut[cut.Length - 1]) < 0.001f, W, "the cut's level or its ends");
            Check(R.CutHit(new float[Rate], 1, Rate, R.PassClipS) == null, W, "a silent source gives a sound");
            Check(R.CutHit(new float[] { 0.5f, -0.5f, 0.2f }, 1, Rate, R.PassClipS) != null, W, "a tiny source throws or is refused");

            // a steady tone whose ends do not meet: after MakeLoop the step over the seam is no larger than inside the tone
            var tone = new float[Rate * 2];
            for (int i = 0; i < tone.Length; i++)
                tone[i] = math.sin(i * 0.0613f);
            float[] endless = R.MakeLoop(tone, 1, Rate, 0.5f);
            float inside = 0f;
            for (int i = 1; i < endless.Length; i++)
                inside = math.max(inside, math.abs(endless[i] - endless[i - 1]));
            Check(endless.Length == tone.Length - Rate / 2, W, "the loop's length");
            Check(math.abs(endless[0] - endless[endless.Length - 1]) <= inside * 1.05f, W, "a click at the seam of the loop");
            Check(R.Loudness(endless, 0.12f, 0.9f) && math.abs(math.sqrt(endless.Average(x => x * x)) - 0.12f) < 1e-3f, W, "the loudness");
            Check(!R.Loudness(new float[100], 0.12f, 0.9f) && !R.Peak(new float[100], 0.8f), W, "silence is scaled");
        }

        private static byte[] WavOf(int format, int bits, int channels, byte[] data, bool extra)
        {
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(0); w.Write(Encoding.ASCII.GetBytes("WAVE"));
            if (extra)
            {
                w.Write(Encoding.ASCII.GetBytes("LIST")); w.Write(3); w.Write(new byte[4]);   // an odd block and its pad byte
            }
            w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((ushort)format); w.Write((ushort)channels); w.Write(48000);
            w.Write(48000 * channels * bits / 8); w.Write((ushort)(channels * bits / 8)); w.Write((ushort)bits);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(data.Length); w.Write(data);
            return m.ToArray();
        }

        private static void Wav()
        {
            const string W = "LS387-10";
            float[] want = { 0f, 0.5f, -0.5f, 0.25f };
            foreach ((int format, int bits) in new[] { (1, 8), (1, 16), (1, 24), (1, 32), (3, 32) })
            {
                var data = new List<byte>();
                foreach (float x in want)
                    data.AddRange(format == 3 ? BitConverter.GetBytes(x)
                        : bits == 8 ? new[] { (byte)(x * 128 + 128) }
                        : BitConverter.GetBytes((int)(x * int.MaxValue)).Skip(4 - bits / 8));
                float[] got = R.ReadWav(WavOf(format, bits, 2, data.ToArray(), bits == 16), out int channels, out int rate, out string problem);
                Check(got != null && channels == 2 && rate == 48000 && got.Length == 4 && got.Zip(want, (a, x) => math.abs(a - x)).Max() < 0.01f, W,
                    $"WAV format {format}, {bits} bit: {problem ?? string.Join(" ", got ?? new float[0])}");
            }
            float[] nan = R.ReadWav(WavOf(3, 32, 1, BitConverter.GetBytes(float.NaN), false), out _, out _, out _);
            Check(nan != null && nan[0] == 0f, W, "a broken number reaches the mixer");
            byte[] good = WavOf(1, 16, 1, new byte[64], false);
            foreach (byte[] bad in new[] { null, new byte[10], new byte[100], good.Take(50).ToArray(), WavOf(85, 16, 1, new byte[64], false), WavOf(1, 16, 6, new byte[64], false), WavOf(1, 16, 1, new byte[0], false) })
            {
                float[] got = null;
                string problem = null;
                try
                {
                    got = R.ReadWav(bad, out _, out _, out problem);
                }
                catch (Exception e)
                {
                    problem = null;
                    Check(false, W, "a broken file throws " + e.GetType().Name);
                }
                Check(got != null || !string.IsNullOrEmpty(problem), W, "a refused file has no reason");
            }
        }

        private static void Source()
        {
            const string W = "LS387-11";
            string dir = "mod/SkiResortMod/", sys = File.ReadAllText(dir + "Systems/LiftSoundSystem.cs"), asset = File.ReadAllText(dir + "Systems/LiftSoundAsset.cs");
            string mod = File.ReadAllText(dir + "Mod.cs");
            Check(mod.Split(new[] { "<LiftSoundSystem" }, StringSplitOptions.None).Length == 2, W, "LiftSoundSystem must be registered exactly once (each anchor line runs it again)");
            Check(asset.Contains("m_MixerGroup = MixerGroup.World"), W, "the lifts must follow the game's World slider and its fade on pause");
            Check(!sys.Contains("ISerializable") && !asset.Contains("ISerializable"), W, "nothing about sound may be saved");
            string code = string.Join("\n", sys.Split('\n').Where(l => !l.TrimStart().StartsWith("//")));
            Check(code.Split(new[] { "EntityManager.CreateEntity(" }, StringSplitOptions.None).Length == 2 && !code.Contains("DestroyEntity"), W, "one structural change: the voices, once per load");
            Check(File.ReadAllText(dir + "SkiResortMod.csproj").Contains("Sounds\\*.wav;Sounds\\ATTRIBUTION*.txt"), W, "the recordings and their credits must ship together");
            if (Directory.Exists(dir + "Sounds") && Directory.GetFiles(dir + "Sounds", "*.wav").Length > 0)
            {
                string credits = File.Exists(dir + "Sounds/ATTRIBUTION.txt") ? File.ReadAllText(dir + "Sounds/ATTRIBUTION.txt") : string.Empty;
                foreach (string f in Directory.GetFiles(dir + "Sounds", "*.wav"))
                {
                    string name = Path.GetFileName(f), id = Path.GetFileNameWithoutExtension(f);
                    if (id.Length > 2 && id[id.Length - 2] == '-' && char.IsDigit(id[id.Length - 1]))
                        id = id.Substring(0, id.Length - 2);
                    Check(R.Table.Any(d => d.Id == id) || name == "rumble.wav", W, name + " is no kind of the table: it would never play");   // the rumble: LS403-2
                    Check(credits.Contains(name), W, name + " has no line in Sounds/ATTRIBUTION.txt");
                }
            }
        }
    }
}
