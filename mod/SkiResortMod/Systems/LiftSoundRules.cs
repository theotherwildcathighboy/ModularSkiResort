// The rules of the lift sounds: the one table of kinds (volume, pitch, distance, voices), which source gets a voice, when a carrier
// passes a tower, and the sample work of our own clips (the cut of the pass sound, the loop of a recording, the WAV reader).
// Pure file (System + Unity.Mathematics), linked into tests/LiftBatch (LiftSoundTests, LS387-*). The Burst job of LiftSoundSystem and the
// tests run the same code, so the functions of the job take pointers.
// Engine notes: EngineNotes/LiftSoundSystem.md

using System;
using System.Collections.Generic;
using System.Text;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One sound of the lifts. The loops come first, then the pass sounds (one shot), last the bang of an avalanche blast.</summary>
    public enum LiftSoundKind : byte
    {
        DriveChair = 0, DriveTBar = 1, DriveGondola = 2, DriveTram = 3, StationRoll = 4, CabinRoll = 5,
        PassChair = 6, PassCabin = 7, PassTBar = 8, Blast = 9, None = 255,
    }

    /// <summary>One row of the table.</summary>
    public sealed class LiftSoundDef
    {
        public LiftSoundKind Kind;
        public string Id;            // the file name of a recording: Sounds/<Id>.wav, <Id>-2.wav, ... in the mod folder
        public string Vanilla;       // the effect prefab whose clip plays while there is no recording (empty: silent without one)
        public float Volume;         // 0 to 1, before the distance and the game's sliders
        public float Pitch;          // the vanilla clip's speed. A recording plays at 1
        public float MinM, MaxM;     // full volume up to MinM, silent from MaxM on (a straight line between them)
        public float FadeInS, FadeOutS;
        public int Voices;           // the most sources of this kind that sound at once (0 for a one shot)
        public byte Priority;        // Unity's priority: a higher number loses first. The game's own effects use 49 to 128
        public bool Loop => Voices > 0;
    }

    public static unsafe class LiftSoundRules
    {
        /// <summary>THE table: every lift sound with its volume. The order is LiftSoundKind.</summary>
        public static readonly LiftSoundDef[] Table =
        {
            new LiftSoundDef { Kind = LiftSoundKind.DriveChair, Id = "drive-chair", Vanilla = "TransportationVehicleTramEngine",
                Volume = 0.30f, Pitch = 0.55f, MinM = 8f, MaxM = 90f, FadeInS = 1.5f, FadeOutS = 1.5f, Voices = 3, Priority = 170 },
            new LiftSoundDef { Kind = LiftSoundKind.DriveTBar, Id = "drive-tbar", Vanilla = "TransportationVehicleTramEngine",
                Volume = 0.16f, Pitch = 0.65f, MinM = 6f, MaxM = 60f, FadeInS = 1.5f, FadeOutS = 1.5f, Voices = 2, Priority = 180 },
            new LiftSoundDef { Kind = LiftSoundKind.DriveGondola, Id = "drive-gondola", Vanilla = "TransportationVehicleSubwayEngine",
                Volume = 0.30f, Pitch = 0.50f, MinM = 10f, MaxM = 100f, FadeInS = 1.5f, FadeOutS = 1.5f, Voices = 2, Priority = 170 },
            new LiftSoundDef { Kind = LiftSoundKind.DriveTram, Id = "drive-tram", Vanilla = "TransportationVehicleSubwayEngine",
                Volume = 0.34f, Pitch = 0.40f, MinM = 10f, MaxM = 110f, FadeInS = 2.5f, FadeOutS = 2.5f, Voices = 1, Priority = 165 },
            new LiftSoundDef { Kind = LiftSoundKind.StationRoll, Id = "station-roll", Vanilla = "TransportationVehicleTramCar",
                Volume = 0.20f, Pitch = 0.60f, MinM = 5f, MaxM = 60f, FadeInS = 1.0f, FadeOutS = 1.0f, Voices = 3, Priority = 185 },
            new LiftSoundDef { Kind = LiftSoundKind.CabinRoll, Id = "cabin-roll", Vanilla = "TransportationVehicleSubwayCar",
                Volume = 0.22f, Pitch = 0.50f, MinM = 6f, MaxM = 80f, FadeInS = 2.0f, FadeOutS = 2.0f, Voices = 2, Priority = 185 },
            new LiftSoundDef { Kind = LiftSoundKind.PassChair, Id = "pass-chair", Vanilla = PassSource,
                Volume = 0.24f, Pitch = 0.95f, MinM = 5f, MaxM = 70f, Priority = 190 },
            new LiftSoundDef { Kind = LiftSoundKind.PassCabin, Id = "pass-cabin", Vanilla = PassSource,
                Volume = 0.20f, Pitch = 0.75f, MinM = 5f, MaxM = 70f, Priority = 190 },
            new LiftSoundDef { Kind = LiftSoundKind.PassTBar, Id = "pass-tbar", Vanilla = PassSource,
                Volume = 0.11f, Pitch = 1.10f, MinM = 4f, MaxM = 45f, Priority = 200 },
            new LiftSoundDef { Kind = LiftSoundKind.Blast, Id = "blast", Vanilla = string.Empty,
                Volume = 0.50f, Pitch = 1f, MinM = 60f, MaxM = 800f, Priority = 140 },
        };

        /// <summary>The vanilla loop that the stand-in pass sound is cut from: train wheels over a rail joint (CutHit).</summary>
        public const string PassSource = "TransportationVehicleTrainCar";
        public const float PassClipS = 0.7f;
        public const float PassScanS = 4f;          // only the first seconds of the loop are searched

        public const int MaxVariants = 4;           // recordings per pass kind
        public const float PassPitchSpread = 0.05f; // each pass plays up to 5 % faster or slower, so a row of chairs is no machine gun

        /// <summary>A pass sound starts this long before the carrier reaches the tower, so that the wheels are loudest at the tower.</summary>
        public static float PassLeadS(LiftSoundKind kind) => kind == LiftSoundKind.PassChair ? 1.3f : kind == LiftSoundKind.PassCabin ? 1.6f : 0.15f;

        public const float TowerGapS = 0.9f;        // one side of one tower: at most one pass sound in this time (speed 8 of the game)
        public const float PassesPerS = 3f;         // all towers together, on average ...
        public const float PassBurst = 3f;          // ... and at once
        public const float KeepFactor = 1.1f;       // a voice stays until its source is 10 % beyond its reach (no flutter at the edge)
        public const float StealFactor = 0.6f;      // a source this much nearer than the farthest one that sounds takes its voice
        public const float CoolS = 0.3f;            // added to the fade: the game frees the source a few frames after the fade
        public const float MaxStepS = 2f;           // a longer step of the clock is a load or a jump: no pass sound
        public const double MergeM = 6.0;           // two owner changes closer than this are one tower (a net node has a short lane)

        public static int VoiceCount
        {
            get
            {
                int n = 0;
                foreach (LiftSoundDef d in Table)
                    n += d.Voices;
                return n;
            }
        }

        /// <summary>The farthest a lift is heard. The blast is no lift: it is heard from farther away.</summary>
        public static float MaxReachM
        {
            get
            {
                float m = 0f;
                foreach (LiftSoundDef d in Table)
                    m = d.Kind == LiftSoundKind.Blast ? m : math.max(m, d.MaxM);
                return m;
            }
        }

        /// <summary>The sounds of a lift type (SkiCatalog ids). An unknown type sounds like a chairlift. The aerial tram is not a loop:
        /// TramShuttleSystem gives its sources.</summary>
        public static void KindsOf(string liftTypeId, out LiftSoundKind drive, out LiftSoundKind roll, out LiftSoundKind pass)
        {
            drive = LiftSoundKind.DriveChair;
            roll = LiftSoundKind.StationRoll;
            pass = LiftSoundKind.PassChair;
            switch (liftTypeId)
            {
                case "tbar":
                    drive = LiftSoundKind.DriveTBar;
                    roll = LiftSoundKind.None;
                    pass = LiftSoundKind.PassTBar;
                    break;
                case "gondola":
                    drive = LiftSoundKind.DriveGondola;
                    pass = LiftSoundKind.PassCabin;
                    break;
                case "tram":
                    drive = LiftSoundKind.DriveTram;
                    roll = pass = LiftSoundKind.None;
                    break;
            }
        }

        // ------------------------------------------------------------ the job's data

        /// <summary>What a kind can do. Silent: it has no clip and nothing will bring one. Waiting: the game has not initialized its prefab yet.</summary>
        public enum ClipState : byte { Silent = 0, Waiting = 1, Ready = 2 }

        /// <summary><paramref name="rows"/> = the length of the prefab's AudioSourceData buffer: SFX.LateInitialize writes one row.</summary>
        public static ClipState StateOf(bool hasClip, int rows) => !hasClip ? ClipState.Silent : rows == 1 ? ClipState.Ready : ClipState.Waiting;

        /// <summary>The first frames of a city, until the ARMED line can say what plays. It holds no sound back: a kind plays from the frame
        /// it is ready.</summary>
        public sealed class Arming
        {
            public const int MostTries = 600;   // frames
            private int m_Tries;
            private string m_PassNote = string.Empty;   // kept: the cut ends some frames before the line is written

            /// <summary>Starts a try. True: it is the last one.</summary>
            public bool Next() => ++m_Tries >= MostTries;

            /// <summary>The sentence of LiftSoundAsset.TryCut, null while it waits.</summary>
            public void Cut(string sentence) => m_PassNote = sentence ?? m_PassNote;

            /// <summary>Nothing more will change: the cut is done or given up, and no kind with a clip waits for its prefab.</summary>
            public bool Done(ClipState[] states, bool cutPending) =>
                m_Tries >= MostTries || !cutPending && System.Array.IndexOf(states, ClipState.Waiting) < 0;

            public string Line(ClipState[] states, string report)
            {
                int ready = 0;
                string silent = string.Empty;
                for (int k = 0; k < states.Length; k++)
                    if (states[k] == ClipState.Ready)
                        ready++;
                    else
                        silent += (silent.Length > 0 ? ", " : "; silent: ") + Table[k].Id;
                return $"{ready} of {states.Length} sounds, {VoiceCount} voices, heard up to {MaxReachM:F0} m; {report}" +
                       $"{(m_PassNote.Length > 0 ? "; " + m_PassNote : string.Empty)}{silent}; never saved";
            }
        }

        /// <summary>A row of the table for the job.</summary>
        public struct Row
        {
            public float MaxM, FadeOutS;
            public int First, Count;   // the kind's voices
            public byte Ready;         // it has a clip and its prefab is initialized. Never ask the game for a sound without (a null clip throws)
        }

        /// <summary>A place that can sound.</summary>
        public struct Source
        {
            public float3 Position;
            public long Key;           // the same place keeps its key across the builds of the loop cache
            public int Loop;           // the loop whose rope makes the sound, -1 = On says it (the aerial tram)
            public LiftSoundKind Kind;
            public byte On;
        }

        /// <summary>One loop this frame.</summary>
        public struct LoopStep
        {
            public double Length;
            public double Phase;       // the travel before this frame (a carrier's place = its offset + the phase, modulo the length)
            public double Step;        // the travel of this frame. 0 = it stands
            public int First, Count;   // its offsets, sorted
            public byte On;            // the rope runs
            public byte Near;          // the camera is in reach of its box
            public LiftSoundKind Pass;
        }

        /// <summary>One side of one tower.</summary>
        public struct Tower
        {
            public float3 Position;
            public double S;           // its place along the loop
            public int Loop;
            public float LastS;        // when it last sounded
        }

        public enum VoiceAct : byte { None = 0, Play = 1, Stop = 2 }

        /// <summary>One looping voice: a never saved entity that the game's audio follows.</summary>
        public struct Voice
        {
            public float3 Position;
            public long Key;           // the source it plays, 0 = none
            public float FreeAt;       // a stopped voice fades first
            public VoiceAct Act;       // what the job tells the game this frame
        }

        public static bool IsOn(in Source s, LoopStep* loops) => s.Loop >= 0 ? loops[s.Loop].On != 0 : s.On != 0;

        /// <summary>Gives the voices of every kind to the nearest sources that sound. Act says Play for every voice in use (the game
        /// takes a repeated Play as "still on", and it starts a source again that Unity stopped) and Stop once when a voice is given up.
        /// Two loops at one station share a key, a place and a sound: they get one voice, and it plays while either of them runs. The voice
        /// does not remember the loop, because a loop's number changes when the loop cache is built again.
        /// <paramref name="now"/> runs like the game's fades (Time.deltaTime). Returns the number of voices that play or fade.</summary>
        public static int Assign(Voice* voices, int voiceCount, Source* sources, int sourceCount, LoopStep* loops, Row* rows, int rowCount,
                                 float3 camera, float now)
        {
            int busy = 0;
            for (int v = 0; v < voiceCount; v++)
                voices[v].Act = VoiceAct.None;
            for (int k = 0; k < rowCount; k++)
            {
                Row row = rows[k];
                int end = math.min(row.First + row.Count, voiceCount);
                int free = -1, farthest = -1;
                float farthestM = -1f;
                for (int v = row.First; v < end; v++)
                {
                    if (voices[v].Key == 0)
                    {
                        if (now >= voices[v].FreeAt)
                            free = v;
                        else
                            busy++;
                        continue;
                    }
                    int at = -1;
                    for (int s = 0; s < sourceCount && at < 0; s++)
                        if (sources[s].Key == voices[v].Key && (int)sources[s].Kind == k && IsOn(sources[s], loops))
                            at = s;
                    float d = at >= 0 ? math.distance(camera, sources[at].Position) : float.MaxValue;
                    if (at < 0 || row.Ready == 0 || !(d <= row.MaxM * KeepFactor))
                    {
                        Release(ref voices[v], now, row.FadeOutS);
                        busy++;
                        continue;
                    }
                    voices[v].Position = sources[at].Position;
                    voices[v].Act = VoiceAct.Play;
                    busy++;
                    if (d > farthestM)
                    {
                        farthestM = d;
                        farthest = v;
                    }
                }
                if (row.Ready == 0 || row.Count == 0)
                    continue;
                // the nearest source without a voice. One a frame is enough: the next frame takes the next one
                int best = -1;
                float bestM = row.MaxM;
                for (int s = 0; s < sourceCount; s++)
                {
                    if ((int)sources[s].Kind != k || !IsOn(sources[s], loops))
                        continue;
                    float d = math.distance(camera, sources[s].Position);
                    if (!(d < bestM) || HasVoice(voices, row.First, end, sources[s].Key))
                        continue;
                    bestM = d;
                    best = s;
                }
                if (best < 0)
                    continue;
                if (free >= 0)
                {
                    voices[free].Key = sources[best].Key;
                    voices[free].Position = sources[best].Position;
                    voices[free].Act = VoiceAct.Play;
                    busy++;
                }
                else if (farthest >= 0 && bestM < farthestM * StealFactor && AllPlay(voices, row.First, end))
                    Release(ref voices[farthest], now, row.FadeOutS);
            }
            return busy;
        }

        private static void Release(ref Voice v, float now, float fadeS)
        {
            v.Key = 0;
            v.FreeAt = now + fadeS + CoolS;
            v.Act = VoiceAct.Stop;
        }

        private static bool HasVoice(Voice* voices, int first, int end, long key)
        {
            for (int v = first; v < end; v++)
                if (voices[v].Key == key)
                    return true;
            return false;
        }

        /// <summary>No voice of the pool fades: a second one is not taken away while the first makes room.</summary>
        private static bool AllPlay(Voice* voices, int first, int end)
        {
            for (int v = first; v < end; v++)
                if (voices[v].Key == 0)
                    return false;
            return true;
        }

        /// <summary>A carrier reaches <paramref name="s"/> in this step: some offset o with phase &lt; s - o &lt;= phase + step, modulo the
        /// length. The offsets are sorted and lie in [0, length).</summary>
        public static bool Passes(double* offsets, int count, double length, double phase, double step, double s)
        {
            if (count <= 0 || !(length > 0.0) || !(step > 0.0))
                return false;
            if (step >= length)
                return true;
            // the offset that stands at s at the end of the step, then the next one up: it was there within the step when it is closer than step
            double x = Wrap(s - phase - step, length);
            int lo = 0, hi = count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (offsets[mid] < x)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            double ahead = lo < count ? offsets[lo] - x : offsets[0] + length - x;
            return ahead < step;
        }

        public static double Wrap(double x, double length)
        {
            double r = x % length;
            if (r < 0.0)
                r += length;
            return r < length ? r : 0.0;
        }

        /// <summary>The towers a carrier passed this frame, as indices into <paramref name="into"/>. <paramref name="budget"/> holds the
        /// passes that may still sound (PassesPerS). Kinds that are not ready and towers out of reach are skipped.</summary>
        public static int CollectPasses(Tower* towers, int towerCount, LoopStep* loops, double* offsets, Row* rows, float3 camera, float now,
                                        float dt, ref float budget, int* into, int intoSize)
        {
            budget = math.min(PassBurst, budget + math.max(0f, dt) * PassesPerS);
            int n = 0;
            for (int t = 0; t < towerCount && n < intoSize; t++)
            {
                ref Tower tower = ref towers[t];
                ref LoopStep loop = ref loops[tower.Loop];
                if (loop.Near == 0 || loop.On == 0 || loop.Pass == LiftSoundKind.None || !(loop.Step > 0.0))
                    continue;
                Row row = rows[(int)loop.Pass];
                double lead = dt > 0f ? loop.Step / dt * PassLeadS(loop.Pass) : 0.0;
                if (row.Ready == 0 || !(math.distancesq(camera, tower.Position) < row.MaxM * row.MaxM) || now - tower.LastS < TowerGapS ||
                    !Passes(offsets + loop.First, loop.Count, loop.Length, loop.Phase, loop.Step, Wrap(tower.S - lead, loop.Length)))
                    continue;
                if (budget < 1f)
                    return n;
                budget -= 1f;
                tower.LastS = now;
                into[n++] = t;
            }
            return n;
        }

        // ------------------------------------------------------------ the loop cache's segments

        /// <summary>The towers of a loop from its segments: a place where the owner of the rope changes from one net entity to another.
        /// Changes closer than MergeM are one tower (their middle). <paramref name="owner"/> 0 = a station run or arc of ours, no tower.</summary>
        public static void TowersOf(IReadOnlyList<long> owner, IReadOnlyList<double> start, double length, List<double> into)
        {
            into.Clear();
            var at = new List<double>();
            for (int i = 0; i < owner.Count; i++)
            {
                int next = (i + 1) % owner.Count;
                if (next == i || owner[i] == 0 || owner[next] == 0 || owner[i] == owner[next])
                    continue;
                at.Add(next == 0 ? length : start[next]);
            }
            for (int i = 0; i < at.Count;)
            {
                int j = i;
                while (j + 1 < at.Count && at[j + 1] - at[j] < MergeM)
                    j++;
                into.Add(Wrap(0.5 * (at[i] + at[j]), length));
                i = j + 1;
            }
        }

        // ------------------------------------------------------------ samples (interleaved, -1 to 1)

        /// <summary>The start frame of the hardest hit: the 5 ms block whose level rises most over the 100 ms before it, with room for
        /// <paramref name="lengthFrames"/> after it.</summary>
        public static int FindHit(float[] samples, int channels, int rate, int lengthFrames)
        {
            int frames = samples.Length / math.max(1, channels), block = math.max(1, rate / 200);
            int blocks = frames / block, last = (frames - lengthFrames) / block;
            var level = new float[blocks];
            for (int b = 0; b < blocks; b++)
            {
                double sum = 0.0;
                int from = b * block * channels, to = from + block * channels;
                for (int i = from; i < to; i++)
                    sum += samples[i] * samples[i];
                level[b] = (float)math.sqrt(sum / (block * channels));
            }
            const int Before = 20;
            int best = 0;
            float bestRise = -1f, tail = 0f;
            for (int b = 0; b < blocks; b++)
            {
                if (b >= Before && b <= last)
                {
                    float rise = level[b] - tail / Before;
                    if (rise > bestRise)
                    {
                        bestRise = rise;
                        best = b;
                    }
                }
                tail += level[b];
                if (b >= Before)
                    tail -= level[b - Before];
            }
            return best * block;
        }

        /// <summary>The pass sound cut from a running loop: from 10 ms before its hardest hit, faded in over 8 ms and out along the whole
        /// length, at one peak level (so the table's volume says how loud it is, not the source).</summary>
        public static float[] CutHit(float[] samples, int channels, int rate, float lengthS)
        {
            int frames = samples.Length / math.max(1, channels), n = math.min(frames, (int)(lengthS * rate));
            if (n <= 0)
                return null;
            int from = math.clamp(FindHit(samples, channels, rate, n) - rate / 100, 0, frames - n), attack = math.max(1, rate / 125);
            var cut = new float[n * channels];
            for (int f = 0; f < n; f++)
            {
                float t = (float)f / n, gain = math.min(1f, (float)f / attack) * (1f - t) * (1f - t);
                for (int c = 0; c < channels; c++)
                    cut[f * channels + c] = samples[(from + f) * channels + c] * gain;
            }
            return Peak(cut, 0.8f) ? cut : null;
        }

        /// <summary>A recording made endless: its last <paramref name="crossS"/> seconds are blended into its start (equal power), so any
        /// steady piece loops without a click.</summary>
        public static float[] MakeLoop(float[] samples, int channels, int rate, float crossS)
        {
            int frames = samples.Length / math.max(1, channels), cross = math.min((int)(crossS * rate), frames / 3), n = frames - cross;
            if (cross <= 0)
                return samples;
            var loop = new float[n * channels];
            Array.Copy(samples, loop, loop.Length);
            for (int f = 0; f < cross; f++)
            {
                math.sincos((f + 0.5f) / cross * (math.PI * 0.5f), out float rise, out float fall);
                for (int c = 0; c < channels; c++)
                    loop[f * channels + c] = samples[f * channels + c] * rise + samples[(n + f) * channels + c] * fall;
            }
            return loop;
        }

        /// <summary>Scales to one peak level. False for silence.</summary>
        public static bool Peak(float[] samples, float peak)
        {
            float max = 0f;
            foreach (float x in samples)
                max = math.max(max, math.abs(x));
            if (!(max > 1e-5f) || float.IsInfinity(max))
                return false;
            float gain = peak / max;
            for (int i = 0; i < samples.Length; i++)
                samples[i] *= gain;
            return true;
        }

        /// <summary>Scales to one loudness (the mean level), with a ceiling for the peaks. False for silence.</summary>
        public static bool Loudness(float[] samples, float rms, float peak)
        {
            double sum = 0.0;
            float max = 0f;
            foreach (float x in samples)
            {
                sum += (double)x * x;
                max = math.max(max, math.abs(x));
            }
            double level = samples.Length > 0 ? math.sqrt(sum / samples.Length) : 0.0;
            if (!(level > 1e-5))
                return false;
            float gain = math.min((float)(rms / level), peak / max);
            for (int i = 0; i < samples.Length; i++)
                samples[i] *= gain;
            return true;
        }

        /// <summary>Reads a WAV file: PCM with 8, 16, 24 or 32 bits or 32-bit float, 1 or 2 channels. Null with the reason in
        /// <paramref name="problem"/>.</summary>
        public static float[] ReadWav(byte[] file, out int channels, out int rate, out string problem)
        {
            channels = rate = 0;
            problem = null;
            if (file == null || file.Length < 44 || Tag(file, 0) != "RIFF" || Tag(file, 8) != "WAVE")
            {
                problem = "not a WAV file";
                return null;
            }
            int format = 0, bits = 0;
            for (long at = 12; at + 8 <= file.Length;)
            {
                string tag = Tag(file, (int)at);
                long size = BitConverter.ToUInt32(file, (int)at + 4), body = at + 8;
                if (tag == "fmt " && size >= 16 && body + size <= file.Length)
                {
                    format = BitConverter.ToUInt16(file, (int)body);
                    channels = BitConverter.ToUInt16(file, (int)body + 2);
                    rate = BitConverter.ToInt32(file, (int)body + 4);
                    bits = BitConverter.ToUInt16(file, (int)body + 14);
                    if (format == 0xFFFE && size >= 26)
                        format = BitConverter.ToUInt16(file, (int)body + 24);   // the extensible header keeps the real format there
                }
                else if (tag == "data")
                {
                    bool pcm = format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32), real = format == 3 && bits == 32;
                    if (!(pcm || real) || channels < 1 || channels > 2 || rate < 8000 || rate > 192000)
                    {
                        problem = $"format {format}, {bits} bit, {channels} channel(s), {rate} Hz is not supported (PCM or 32-bit float, 1 or 2 channels)";
                        return null;
                    }
                    int width = bits / 8;
                    long bytes = Math.Min(size, file.Length - body);
                    int n = (int)(bytes / (width * channels)) * channels;
                    if (n == 0)
                    {
                        problem = "no samples";
                        return null;
                    }
                    var samples = new float[n];
                    for (int i = 0, p = (int)body; i < n; i++, p += width)
                    {
                        switch (width)
                        {
                            case 1: samples[i] = (file[p] - 128) / 128f; break;
                            case 2: samples[i] = BitConverter.ToInt16(file, p) / 32768f; break;
                            case 3: samples[i] = ((file[p] << 8 | file[p + 1] << 16 | file[p + 2] << 24) >> 8) / 8388608f; break;
                            default: samples[i] = real ? BitConverter.ToSingle(file, p) : BitConverter.ToInt32(file, p) / 2147483648f; break;
                        }
                        if (!(math.abs(samples[i]) <= 8f))
                            samples[i] = 0f;   // a broken float would make the whole mix silent
                    }
                    return samples;
                }
                at = body + size + (size & 1);
            }
            problem = "no data block";
            return null;
        }

        private static string Tag(byte[] file, int at) => Encoding.ASCII.GetString(file, at, 4);
    }
}
