using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace EconomyModel
{
    internal sealed class Trail
    {
        public string Name;
        public float Ha, LengthM, TopM, BottomM;   // heights over the climate's base height
        public byte Kind;
        public bool Guns;
        public byte Band;                          // SlopeBand
        public bool Groomed => Kind == TrailRules.TrailGroomed;
        public TrailShape Shape;
    }

    /// <summary>A resort's shape. The lift, lodge and staff numbers come from SkiCatalog by id.</summary>
    internal sealed class Resort
    {
        public string Id, Name;
        public readonly List<Trail> Trails = new List<Trail>();
        public readonly List<(string type, double km)> Lifts = new List<(string, double)>();
        public string[] Lodges = Array.Empty<string>();
        public string[] TramLodges = Array.Empty<string>();   // a tram's own lodges stay open all year
        public int Schools = 1, Patrols, Depots;
        public double BusKm;
        /// <summary>Guests of a day with every trail open, lifts open to 16:30, at the default prices. AN ASSUMPTION: the city decides it. The
        /// three values are the ones ResortBatch FinanceReferenceTests holds the prices against (150 / 500 / 1,000).</summary>
        public double FullGuests;

        public float GroomHa => Trails.Where(t => t.Groomed).Sum(t => t.Ha);
        public float GunHa => Trails.Where(t => t.Guns).Sum(t => t.Ha);

        public static readonly Resort[] All = { Small(), Medium(), Large() };

        /// <summary>One fixed grip, three trails, one lodge: the "small" of FinanceReferenceTests, with guns on its two main trails.</summary>
        private static Resort Small()
        {
            var r = new Resort { Id = "small", Name = "Small (1 lift, 3 trails, 1 lodge)", Patrols = 1, FullGuests = 150, Lodges = new[] { "aFrame" } };
            r.Lifts.Add(("fixedGrip", 1.0));
            r.Add("G", 3, 6f, 1000f, 100f, 350f, 100f, TrailRules.TrailGroomed, 2);
            return r.Laid();
        }

        /// <summary>The mid-size reference without its tram: 18.6 ha groomed (Mt Corwen's), 12 ha natural.</summary>
        private static Resort Medium()
        {
            var r = new Resort
            {
                Id = "medium", Name = "Medium (4 lifts, 10 trails, 3 lodges)", Patrols = 3, Depots = 1, BusKm = 3.16, FullGuests = 500,
                Lodges = new[] { "grand", "aFrame", "hut" },
            };
            r.Lifts.Add(("fixedGrip", 0.8455));
            r.Lifts.Add(("fixedGrip", 0.8455));
            r.Lifts.Add(("detachable", 1.1525));
            r.Lifts.Add(("gondola", 1.664));
            r.Add("G", 7, 18.6f, 900f, 100f, 450f, 200f, TrailRules.TrailGroomed, 4);
            r.Add("N", 3, 12f, 600f, 250f, 500f, 220f, TrailRules.TrailNatural, 0);
            return r.Laid();
        }

        /// <summary>The Old Tappan test city as its logs show it: 9 lifts, 21 trails (8 groomed 27.1 ha, 7 of
        /// them with guns 25.2 ha; 13 natural 117 ha; 123 to 1,337 m over the climate's base), 5 lodges, school, 3 patrols, 1 bus depot. The lift
        /// lengths are solved from the logged charge per type.</summary>
        private static Resort Large()
        {
            var r = new Resort
            {
                Id = "large", Name = "Large (9 lifts, 21 trails, 5 lodges; the test city's shape)", Patrols = 3, Depots = 1, BusKm = 2.81, FullGuests = 1000,
                Lodges = new[] { "grand", "aFrame", "mid", "summit", "hut" }, TramLodges = new[] { "grand", "aFrame" },
            };
            for (int i = 0; i < 2; i++) r.Lifts.Add(("fixedGrip", 0.638));
            for (int i = 0; i < 5; i++) r.Lifts.Add(("detachable", 0.7226));
            r.Lifts.Add(("gondola", 1.806));
            r.Lifts.Add(("tram", 3.214));
            r.Add("G", 8, 27.1f, 750f, 123f, 750f, 180f, TrailRules.TrailGroomed, 7);
            r.Add("N", 13, 117f, 560f, 350f, 1337f, 230f, TrailRules.TrailNatural, 0);
            return r.Laid();
        }

        /// <summary><paramref name="n"/> alike trails that share <paramref name="ha"/>, spread evenly over the hill; the lowest
        /// <paramref name="guns"/> have snow guns.</summary>
        private void Add(string prefix, int n, float ha, float lengthM, float lowM, float highM, float dropM, byte kind, int guns)
        {
            for (int i = 0; i < n; i++)
            {
                float bottom = n > 1 ? math.lerp(lowM, math.max(lowM, highM - dropM), i / (float)(n - 1)) : lowM;
                Trails.Add(new Trail
                {
                    Name = prefix + (i + 1), Ha = ha / n, LengthM = lengthM, BottomM = bottom, TopM = bottom + dropM, Kind = kind, Guns = i < guns,
#if RULES_113
                    Band = (byte)SkiSlopeClassifier.BandOf(dropM / lengthM),
#else
                    Band = (byte)RatingBandRules.BandOf(dropM / lengthM, dropM / lengthM),   // an even slope
#endif
                });
            }
        }

        /// <summary>The plan: a road runs up the hill, each trail ends on it at its own height, left and right in turn. Only the ways of the
        /// groomers read it.</summary>
        private Resort Laid()
        {
            float low = Trails.Min(t => t.BottomM);
            for (int i = 0; i < Trails.Count; i++)
            {
                Trail t = Trails[i];
                float y = RoadAt(t.BottomM - low), side = i % 2 == 0 ? 1f : -1f;
                float2 end = new float2(side * 5f, y), start = end + math.normalize(new float2(side * 0.6f, 1f)) * t.LengthM;
                t.Shape = TrailRules.Line(start, end, t.Ha * 10000f / t.LengthM);
            }
            return this;
        }

        private static float RoadAt(float riseM) => riseM / 0.3f;   // the road's grade: a 30 % face
        public float RoadM => RoadAt(Trails.Max(t => t.BottomM) - Trails.Min(t => t.BottomM)) + 50f;
    }
}
