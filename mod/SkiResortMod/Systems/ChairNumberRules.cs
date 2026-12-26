// The numbers on chairs and gondola cabins, the pure rules: which number a carrier has, where its plates sit, how a plate is cut into
// quads, from how far it shows, which carriers get one, and the picture the digits come from. ChairNumberSystem.cs draws them.
// - A number is the carrier's place in the order in which the carriers pass a tower: 1 to N, no gaps, 2 right behind 1.
// - A plate is border, field and digits side by side in ONE plane, never one on top of another, so nothing can flicker.
// - The plate table is in the game's frame: y up, z travel, x = the model file's x NEGATED (the import mirrors it). Not in it = no number.
// Gates: LiftBatch CN-*, MoverBench B-9. LiftBatch hands the previews (assets/blender/chair_numbers.py) their plates.
// Engine notes: EngineNotes/ChairNumberSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class ChairNumberRules
    {
        // ---------------------------------------------------------------- the number

        /// <summary>The highest number. The next carrier starts at 1 again.</summary>
        public const int MaxNumber = 999;
        public const int MaxDigits = 3;

        /// <summary>The numbers of one loop's carriers. <paramref name="offsets"/> = their places along the loop (travel is toward larger ones),
        /// <paramref name="keys"/> = their entity indices, <paramref name="previous"/> = the numbers they had (0 = none). Number 1 stays with the
        /// carrier that had the lowest number, and goes to the lowest key when none had one. The others count on in the order in which they
        /// pass a tower after it.</summary>
        public static void Assign(IReadOnlyList<double> offsets, IReadOnlyList<int> keys, IReadOnlyList<int> previous, List<int> numbers)
        {
            numbers.Clear();
            int n = Math.Min(offsets.Count, keys.Count);
            if (n == 0)
                return;
            var order = new int[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                numbers.Add(0);
            }
            Array.Sort(order, (a, b) =>
            {
                int c = offsets[b].CompareTo(offsets[a]);   // the one ahead passes first
                return c != 0 ? c : keys[a].CompareTo(keys[b]);
            });
            int first = 0;
            for (int k = 1; k < n; k++)
                if (Before(order[k], order[first], keys, previous))
                    first = k;
            for (int k = 0; k < n; k++)
                numbers[order[(first + k) % n]] = k % MaxNumber + 1;
        }

        /// <summary>Every carrier has a number of its own, 1 to N.</summary>
        public static bool Complete(IReadOnlyList<int> numbers)
        {
            var seen = new bool[numbers.Count];
            foreach (int n in numbers)
            {
                if (n < 1 || n > seen.Length || seen[n - 1])
                    return false;
                seen[n - 1] = true;
            }
            return true;
        }

        private static bool Before(int a, int b, IReadOnlyList<int> keys, IReadOnlyList<int> previous)
        {
            int pa = a < previous.Count ? previous[a] : 0, pb = b < previous.Count ? previous[b] : 0;
            if (pa > 0 != pb > 0)
                return pa > 0;
            return pa != pb ? pa < pb : keys[a] < keys[b];
        }

        /// <summary>The numbers the carriers had. It holds them while a rope is open (a span bulldozed, not yet drawn again), so the carriers
        /// that stay start from their old numbers when it closes. Only a carrier that no longer exists leaves it.</summary>
        public sealed class Memory<T>
        {
            private readonly Dictionary<T, int> m_Number = new Dictionary<T, int>();
            private readonly List<T> m_Gone = new List<T>();

            public int Count => m_Number.Count;

            public void Clear() => m_Number.Clear();

            /// <summary>The carriers' last numbers, 0 = none (parallel lists).</summary>
            public void Read(IReadOnlyList<T> carriers, List<int> previous)
            {
                previous.Clear();
                for (int i = 0; i < carriers.Count; i++)
                    previous.Add(m_Number.TryGetValue(carriers[i], out int was) ? was : 0);
            }

            public void Keep(IReadOnlyList<T> carriers, IReadOnlyList<int> numbers)
            {
                for (int i = 0; i < carriers.Count; i++)
                    m_Number[carriers[i]] = numbers[i];
            }

            public void Swap(T a, T b)
            {
                bool hasA = m_Number.TryGetValue(a, out int na), hasB = m_Number.TryGetValue(b, out int nb);
                if (hasA && hasB)
                    (m_Number[a], m_Number[b]) = (nb, na);
            }

            public void Prune(Func<T, bool> exists)
            {
                m_Gone.Clear();
                foreach (T carrier in m_Number.Keys)
                    if (!exists(carrier))
                        m_Gone.Add(carrier);
                foreach (T carrier in m_Gone)
                    m_Number.Remove(carrier);
            }
        }

        // ---------------------------------------------------------------- the plates

        /// <summary>One plate of a carrier. Center lies on the metal, Normal points away from it.</summary>
        public readonly struct Plate
        {
            public readonly float3 Center, Normal;
            public readonly float W, H;

            public Plate(float x, float y, float z, float nx, float ny, float nz, float w, float h)
            {
                Center = new float3(x, y, z);
                Normal = math.normalize(new float3(nx, ny, nz));
                W = w;
                H = h;
            }

            /// <summary>The side that is on the right for a reader in front of the plate (the game's frame is left-handed).</summary>
            public float3 Right => math.normalize(math.cross(Normal, new float3(0f, 1f, 0f)));

            public float3 Up => math.cross(Right, Normal);
        }

        private static readonly Plate[] s_None = new Plate[0];

        // The backrest's own plate, the front of the mast (the seat cushion hides the clamp block's front)
        private static readonly Plate[] s_FixedGrip =
        {
            new Plate(-0.550f, 0.326f, -0.482f, 0f, 0f, -1f, 0.20f, 0.13f),
            new Plate(0f, 0.880f, -0.475f, 0f, 0f, 1f, 0.15f, 0.11f),
        };

        // The clamp block's own plate, the back of the block
        private static readonly Plate[] s_Detachable =
        {
            new Plate(0.059f, 1.600f, 0.062f, 0f, 0f, 1f, 0.20f, 0.13f),
            new Plate(0.059f, 1.600f, -0.060f, 0f, 0f, -1f, 0.20f, 0.13f),
        };

        // The hanger's own plate, both ends beside the logo
        private static readonly Plate[] s_Gondola =
        {
            new Plate(0.749f, 3.450f, 0f, 1f, 0f, 0f, 0.20f, 0.13f),
            new Plate(0.455f, 0.620f, 1.070f, 0f, -0.2425f, 0.9701f, 0.20f, 0.13f),
            new Plate(-0.455f, 0.620f, -1.070f, 0f, -0.2425f, -0.9701f, 0.20f, 0.13f),
        };

        /// <summary>The plates of a lift type's carrier (SkiCatalog LiftTypeDef.Id). Empty = its carriers have no numbers.</summary>
        public static IReadOnlyList<Plate> PlatesOf(string liftTypeId)
        {
            switch (liftTypeId)
            {
                case "fixedGrip": return s_FixedGrip;
                case "detachable": return s_Detachable;
                case "gondola": return s_Gondola;
                default: return s_None;
            }
        }

        /// <summary>The plate's dark border, and how far its plane stands in front of the metal (its thickness).</summary>
        public const float BorderM = 0.008f, LiftM = 0.004f;

        /// <summary>The quads of a carrier's plates with one number, in the carrier's frame. Triangles turn clockwise for the reader
        /// (Unity's front).</summary>
        public static void Build(IReadOnlyList<Plate> plates, int number, List<float3> pos, List<float3> normal, List<float2> uv, List<int> tris)
        {
            pos.Clear();
            normal.Clear();
            uv.Clear();
            tris.Clear();
            string text = math.clamp(number, 1, MaxNumber).ToString(CultureInfo.InvariantCulture);
            for (int p = 0; p < plates.Count; p++)
            {
                Plate plate = plates[p];
                float w = 0.5f * plate.W, h = 0.5f * plate.H, iw = w - BorderM, ih = h - BorderM;
                float4 dark = Point(DarkColumn), field = Point(BlankColumn);
                float3 n = plate.Normal, r = plate.Right, u = plate.Up, front = plate.Center + n * LiftM;
                // the rim: closes the gap to the metal, so a plate painted on the model never shows from the side
                Quad(plate.Center + r * w, r, u, -LiftM, 0f, -h, h, dark, pos, normal, uv, tris);
                Quad(plate.Center - r * w, -r, u, 0f, LiftM, -h, h, dark, pos, normal, uv, tris);
                Quad(plate.Center + u * h, u, -n, -w, w, -LiftM, 0f, dark, pos, normal, uv, tris);
                Quad(plate.Center - u * h, -u, n, -w, w, 0f, LiftM, dark, pos, normal, uv, tris);
                Quad(front, n, u, -w, w, ih, h, dark, pos, normal, uv, tris);
                Quad(front, n, u, -w, w, -h, -ih, dark, pos, normal, uv, tris);
                Quad(front, n, u, -w, -iw, -ih, ih, dark, pos, normal, uv, tris);
                Quad(front, n, u, iw, w, -ih, ih, dark, pos, normal, uv, tris);
                float cell = 2f * iw / MaxDigits, x = -0.5f * cell * text.Length;
                if (text.Length < MaxDigits)
                {
                    Quad(front, n, u, -iw, x, -ih, ih, field, pos, normal, uv, tris);
                    Quad(front, n, u, -x, iw, -ih, ih, field, pos, normal, uv, tris);
                }
                for (int i = 0; i < text.Length; i++)
                {
                    int d = text[i] - '0';
                    Quad(front, n, u, x + i * cell, x + (i + 1) * cell, -ih, ih, new float4(d / (float)Columns, 0f, (d + 1) / (float)Columns, 1f), pos, normal, uv, tris);
                }
            }
        }

        private static float4 Point(int column)
        {
            float u = (column + 0.5f) / Columns;
            return new float4(u, 0.5f, u, 0.5f);
        }

        /// <summary>One quad in the plane through c. x runs to the right and y up for a reader in front of it.</summary>
        private static void Quad(float3 c, float3 n, float3 u, float x0, float x1, float y0, float y1, float4 uvRect, List<float3> pos, List<float3> normal,
                                 List<float2> uv, List<int> tris)
        {
            int first = pos.Count;
            float3 r = math.cross(n, u);
            pos.Add(c + r * x0 + u * y0);
            pos.Add(c + r * x0 + u * y1);
            pos.Add(c + r * x1 + u * y1);
            pos.Add(c + r * x1 + u * y0);
            uv.Add(uvRect.xy);
            uv.Add(uvRect.xw);
            uv.Add(uvRect.zw);
            uv.Add(uvRect.zy);
            for (int i = 0; i < 4; i++)
                normal.Add(n);
            tris.Add(first);
            tris.Add(first + 1);
            tris.Add(first + 2);
            tris.Add(first);
            tris.Add(first + 2);
            tris.Add(first + 3);
        }

        // ---------------------------------------------------------------- when and which

        /// <summary>The most carriers with a plate at one time: the nearest.</summary>
        public const int PoolSize = 64;
        /// <summary>The most plates built in one frame, the nearest first. The rest follow in the next frames.</summary>
        public const int BuildsPerFrame = 8;
        /// <summary>A plate shows while its digits are at least this tall on the screen.</summary>
        public const float MinDigitPx = 2f;
        public const float MinShowM = 20f, MaxShowM = 400f;
        /// <summary>The digits' height on the 0.13 m plate.</summary>
        public const float DigitM = InkShareY * (0.13f - 2f * BorderM);

        /// <summary>How far from the camera a plate shows. By pixels: a long lens in Photo Mode or the cinematic camera shows it from farther.</summary>
        public static float ShowDistanceM(float verticalFovDeg, float screenHeightPx)
        {
            if (!(verticalFovDeg > 0f) || !(screenHeightPx > 0f))
                return MinShowM;
            float tan = math.tan(math.radians(math.clamp(verticalFovDeg, 0.1f, 170f)) * 0.5f);
            return math.clamp(DigitM * screenHeightPx / (2f * tan * MinDigitPx), MinShowM, MaxShowM);
        }

        /// <summary>The cosine of a cone around the view direction that holds the whole picture, with a margin.</summary>
        public static float ViewCone(float verticalFovDeg, float aspect)
        {
            float tan = math.tan(math.radians(math.clamp(verticalFovDeg, 0.1f, 170f)) * 0.5f) * math.sqrt(1f + aspect * aspect);
            return math.cos(math.min(math.atan(tan) + ConeMarginRad, 0.5f * math.PI));
        }

        private const float ConeMarginRad = 0.05f, AlwaysM = 6f;

        /// <summary>A carrier in the picture and near enough. Only these compete for the pool, so a long lens on a far chair does not
        /// lose it to the chairs beside the camera.</summary>
        public static bool Shows(float3 fromCamera, float3 forward, float cone, float showM, out float d2)
        {
            d2 = math.lengthsq(fromCamera);
            return d2 <= showM * showM && (d2 <= AlwaysM * AlwaysM || math.dot(fromCamera, forward) >= cone * math.sqrt(d2));
        }

        /// <summary>The picks of one frame: carrier index and squared distance.</summary>
        public interface IPicks
        {
            float D2(int slot);
            void Set(int slot, int index, float d2);
        }

        /// <summary>Offers one carrier in range. The picks hold the nearest <paramref name="capacity"/>.</summary>
        public static void Offer<T>(ref T picks, ref int count, int capacity, int index, float d2) where T : struct, IPicks
        {
            if (count < capacity)
            {
                picks.Set(count++, index, d2);
                return;
            }
            int worst = 0;
            float far = picks.D2(0);
            for (int i = 1; i < count; i++)
            {
                float at = picks.D2(i);
                if (at > far)
                {
                    far = at;
                    worst = i;
                }
            }
            if (d2 < far)
                picks.Set(worst, index, d2);
        }

        // ---------------------------------------------------------------- the picture

        // One row of cells: the digits 0 to 9, then plain field, then border color, each wide enough for the small mips.
        public const int Columns = 16, CellW = 64, CellH = 128;
        public const int BlankColumn = 11, DarkColumn = 14, FirstDarkColumn = 13;
        /// <summary>The share of a cell the digits fill.</summary>
        public const float InkShareX = 0.84f, InkShareY = 0.76f;
        private const int Samples = 4;

        /// <summary>The field and the border and digits, sRGB: the colors of the plate on the models (lift_chair.py PLATE_LIGHT, PLATE_DARK).</summary>
        public static readonly float3 FieldColor = new float3(0.90f, 0.90f, 0.86f), InkColor = new float3(0.08f, 0.08f, 0.09f);

        /// <summary>The picture, RGBA, rows bottom-up.</summary>
        public static byte[] Pixels()
        {
            var px = new byte[Columns * CellW * CellH * 4];
            for (int c = 0; c < Columns; c++)
            {
                float[] ink = c < 10 ? Ink(c) : null;
                for (int y = 0; y < CellH; y++)
                    for (int x = 0; x < CellW; x++)
                    {
                        float t = ink != null ? ink[y * CellW + x] : c >= FirstDarkColumn ? 1f : 0f;
                        float3 rgb = math.lerp(FieldColor, InkColor, t);
                        int at = (y * Columns * CellW + c * CellW + x) * 4;
                        px[at] = (byte)math.round(rgb.x * 255f);
                        px[at + 1] = (byte)math.round(rgb.y * 255f);
                        px[at + 2] = (byte)math.round(rgb.z * 255f);
                        px[at + 3] = 255;
                    }
            }
            return px;
        }

        /// <summary>The ink of one digit's cell, 0 to 1 per texel, rows bottom-up. All digits share one scale.</summary>
        public static float[] Ink(int digit)
        {
            Scale(out float2 center, out float2 perTexel);
            List<float2[]> loops = Loops(digit);
            var ink = new float[CellW * CellH];
            var cuts = new List<float>();
            for (int sy = 0; sy < CellH * Samples; sy++)
            {
                float y = center.y + ((sy + 0.5f) / Samples - 0.5f * CellH) * perTexel.y;
                cuts.Clear();
                foreach (float2[] loop in loops)
                    for (int i = 0; i < loop.Length; i++)
                    {
                        float2 a = loop[i], b = loop[(i + 1) % loop.Length];
                        if (a.y <= y != b.y <= y)
                            cuts.Add(((a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y)) - center.x) / perTexel.x + 0.5f * CellW);
                    }
                cuts.Sort();
                for (int k = 0; k + 1 < cuts.Count; k += 2)
                    for (int x = math.max(0, (int)math.floor(cuts[k])); x < CellW && x < cuts[k + 1]; x++)
                        ink[sy / Samples * CellW + x] += (math.min(cuts[k + 1], x + 1f) - math.max(cuts[k], x)) / Samples;
            }
            return ink;
        }

        /// <summary>The digits' common box: the cell's middle (font units) and the font units per texel.</summary>
        private static void Scale(out float2 center, out float2 perTexel)
        {
            float2 min = new float2(float.MaxValue), max = new float2(float.MinValue);
            float widest = 0f;
            for (int d = 0; d < 10; d++)
            {
                float x0 = float.MaxValue, x1 = float.MinValue;
                foreach (float2[] loop in Loops(d))
                    foreach (float2 p in loop)
                    {
                        min = math.min(min, p);
                        max = math.max(max, p);
                        x0 = math.min(x0, p.x);
                        x1 = math.max(x1, p.x);
                    }
                widest = math.max(widest, x1 - x0);
            }
            center = new float2(0.5f * ChairNumberGlyphs.Advance, 0.5f * (min.y + max.y));
            perTexel = new float2(widest / (InkShareX * CellW), (max.y - min.y) / (InkShareY * CellH));
        }

        private static List<float2[]> Loops(int digit)
        {
            var loops = new List<float2[]>();
            foreach (string loop in ChairNumberGlyphs.Outlines[digit].Split('|'))
            {
                string[] words = loop.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var points = new float2[words.Length];
                for (int i = 0; i < words.Length; i++)
                {
                    int comma = words[i].IndexOf(',');
                    points[i] = new float2(int.Parse(words[i].Substring(0, comma), CultureInfo.InvariantCulture),
                                           int.Parse(words[i].Substring(comma + 1), CultureInfo.InvariantCulture));
                }
                loops.Add(points);
            }
            return loops;
        }
    }
}
