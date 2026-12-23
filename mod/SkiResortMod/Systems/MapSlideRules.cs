// The rules of the avalanches outside the ski areas (option "Avalanches across the whole map"). Pure: System + Unity.Mathematics and the
// other avalanche rule files; the game (SkiMapSlideSystem) and tests/TrailBatch (AV-W*) run the same code.
//   Budget   one for the whole city: SlidesPerYear that reach something, at least SpacingHours apart, and SmallPerYear that reach nothing,
//            shared out over the hours of the year in which the snow is dangerous. A dry year has fewer.
//   Slide    a path of the danger map with its own size: a smaller slide is the same path, ended where that size ends (SlideOn).
//   Damage   as the game's storms do it: a load against the building's structural integrity, less toward the side, added to the damage it
//            has. At 100 % it collapses. The load falls with the slide's speed, which is highest in the middle of the path (Force).
// The numbers: EngineNotes/SkiMapSlideSystem.md.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A straight piece of ground that belongs to a ski area: a stretch of a trail or a lift line.</summary>
    internal struct OwnStretch
    {
        public float2 A, B;
        public float HalfM;
    }

    /// <summary>What a slide does to one building.</summary>
    internal enum MapSlideFate : byte
    {
        Nothing = 0,         // too little to count
        Damage = 1,
        Destroy = 2,
        People = 3,          // spared: people inside, and "Avalanches can injure people" is off
        Indestructible = 4,  // the game never destroys it in a disaster
        Busy = 5,            // spared: a skier of ours is held there
        Gone = 6,            // already destroyed, deleted or no building of the city
    }

    internal static class MapSlideRules
    {
        /// <summary>Slides a year in the whole city at 100 % hazard frequency: those that reach something, and small ones that reach nothing.</summary>
        public const double SlidesPerYear = 1.5, SmallPerYear = 3.0;
        /// <summary>The danger a year needs for its full number of slides, in hours at the highest danger. A year with less has fewer.</summary>
        public const double FullYearDanger = 4.0;
        public const double HourChanceMax = 0.5;
        /// <summary>After a slide that reaches something, none for this many game hours.</summary>
        public const int SpacingHours = 24;
        public const float BandM = 100f;          // the snow is counted once per this much height
        public const int MaxLying = 8;            // slides whose debris lies at once
        public const byte SmallMax = 2;           // the largest size of a slide that reaches nothing
        public const float SpeedShare = 0.35f;    // the slide gains speed over this share of its path, and loses it over the same share at its end
        public const float DamageFrom = 0.03f;    // less than this is no damage
        public const float NewsReachM = 3000f;    // a ski area this near posts about the debris on a road

        // ------------------------------------------------------------------------------------------------ when

        /// <summary>How far a danger lies over the one that starts slides (HazardSlideRules.SlideFrom), 0 to 1. NaN gives 0.</summary>
        public static double Excess(double h) => h >= HazardSlideRules.SlideFrom ? math.saturate((h - HazardSlideRules.SlideFrom) / HazardSlideRules.SlideSpan) : 0.0;

        /// <summary>The chance of a slide in one hour: the year's number, shared out by the danger of its hours. <paramref name="yearDanger"/> =
        /// the sum of <paramref name="danger"/> over the year.</summary>
        public static double HourChance(double danger, double yearDanger, double perYear, int frequencyPct)
        {
            if (!(danger > 0.0) || !(yearDanger > 0.0))
                return 0.0;
            double c = perYear * AvalancheRules.ClampFrequency(frequencyPct) / 100.0 * danger / math.max(yearDanger, FullYearDanger);
            return math.isfinite(c) ? math.min(HourChanceMax, c) : 0.0;
        }

        /// <summary>The chance of a slide per hour of the year, for a city where none started in the SpacingHours before. The year's number
        /// is that of HourChance: the chance rises by what the pause takes away. The hours before an hour hold at most one slide, so
        /// their shares add up to the chance of the pause. A year whose danger lies in less than a day or two can fall short.</summary>
        public static double[] SpacedChances(double[] danger, double yearDanger, double perYear, int frequencyPct)
        {
            int n = danger.Length, gap = math.min(SpacingHours, n - 1);
            var p = new double[n];
            double want = 0.0;
            for (int h = 0; h < n; h++)
                want += p[h] = HourChance(danger[h], yearDanger, perYear, frequencyPct);
            double[] share = new double[n], chance = new double[n];
            double lo = 1.0, hi = 64.0;
            if (!(want > 0.0) || Shares(p, 1.0, gap, share, chance) >= want - 1e-9)
                return chance;
            for (int i = 0; i < 40; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Shares(p, mid, gap, share, chance) < want)
                    lo = mid;
                else
                    hi = mid;
            }
            return chance;
        }

        /// <summary>Each hour's share of the year's slides at <paramref name="scale"/> times its wish, and the chance that gives it. The year
        /// goes round: three laps settle its first day. Returns the slides a year.</summary>
        private static double Shares(double[] p, double scale, int gap, double[] share, double[] chance)
        {
            int n = p.Length;
            Array.Clear(share, 0, n);
            double sum = 0.0;
            for (int lap = 0; lap < 3; lap++)
            {
                double window = 0.0;
                for (int k = 1; k <= gap; k++)
                    window += share[n - k];
                sum = 0.0;
                for (int h = 0; h < n; h++)
                {
                    double free = math.max(0.0, 1.0 - window);
                    share[h] = math.min(p[h] * scale, HourChanceMax * free);
                    chance[h] = free > 0.0 ? share[h] / free : 0.0;
                    sum += share[h];
                    if (gap > 0)
                        window += share[h] - share[(h - gap + n) % n];
                }
            }
            return sum;
        }

        /// <summary>A slide that started at this frame still keeps the next one away. A start ahead of now does too.</summary>
        public static bool KeepsAway(int startFrame, uint now) => (int)(now - (uint)startFrame) < SpacingHours * AvalancheRules.FramesPerHour;

        public static int BandOf(float y) => (int)math.floor(y / BandM);
        public static float BandY(int band) => (band + 0.5f) * BandM;

        /// <summary>The danger (0 to 1) of the steepest terrain at a height in one hour of the year. Danger is this times the terrain factor.</summary>
        public static double SnowDanger(float[] precip, float[] ambient, int hour, float y, float baseH, float lapse, float freezing, double stormScale)
        {
            AvalancheRules.Weather(precip, ambient, hour, AvalancheRules.RingHours, y, baseH, lapse, freezing, out double newCm, out int warm);
            return AvalancheRules.DangerOf(1f, newCm, warm, stormScale, AvalancheRules.FrequencyDefaultPct);
        }

        /// <summary>Raises <paramref name="year"/> (one value an hour) to the danger over the threshold of a height band: with the steepest start
        /// zone's terrain factor <paramref name="terrain"/> among the paths that reach something, and <paramref name="small"/> among all of them. Returns the band's storm scale (SnowDanger).</summary>
        public static double AddBand(double[] year, double[] small, float[] precip, float[] ambient, float y, float terrain, float smallTerrain, float baseH, float lapse, float freezing)
        {
            double scale = AvalancheRules.StormScaleAt(precip, ambient, y, baseH, lapse, freezing, out _, out _);
            for (int h = 0; h < year.Length; h++)
            {
                double d = SnowDanger(precip, ambient, h, y, baseH, lapse, freezing, scale);
                year[h] = math.max(year[h], Excess(terrain * d));
                small[h] = math.max(small[h], Excess(smallTerrain * d));
            }
            return scale;
        }

        /// <summary>A dice in [0, 1) from the hour's number and the map, one per <paramref name="salt"/>.</summary>
        public static double Dice(int hour, uint map, int salt) => HazardSlideRules.Fmix32(math.hash(new int4(hour, (int)map, salt, 0x6A17))) / 4294967296.0;

        /// <summary>The entry that a dice picks, by weight. -1 without any weight.</summary>
        public static int Pick(IReadOnlyList<double> weights, double dice)
        {
            double sum = 0.0;
            foreach (double w in weights)
                sum += math.max(0.0, w);
            double at = dice * sum;
            int last = -1;
            for (int i = 0; i < weights.Count; i++)
            {
                if (!(weights[i] > 0.0))
                    continue;
                last = i;
                at -= weights[i];
                if (at < 0.0)
                    return i;
            }
            return last;
        }

        /// <summary>The size for a dice among the sizes of <paramref name="allowed"/> (bit s = size s), by the odds of a trail's slide.</summary>
        public static byte SizeAmong(double h, double dice, int allowed)
        {
            double odds = AvalancheSizeRules.Odds(h, h);
            var w = new double[AvalancheSizeRules.Max + 1];
            for (byte s = AvalancheSizeRules.Min; s <= AvalancheSizeRules.Max; s++)
                w[s] = (allowed & 1 << s) != 0 ? AvalancheSizeRules.ShareOf(s, odds) : 0.0;
            return (byte)math.max(0, Pick(w, dice));
        }

        // ------------------------------------------------------------------------------------------------ where

        /// <summary>The slide of <paramref name="size"/> on a path of the danger map: the same line, ended where this size ends.</summary>
        public static AvalancheZone SlideOn(in AvalancheZone z, byte size)
        {
            AvalancheZone s = z;
            s.Size = (byte)math.clamp((int)size, AvalancheSizeRules.Min, z.Size);
            if (s.Size < z.Size)
            {
                s.LengthM = math.min(z.LengthM, AvalancheSizeRules.PathM(s.Size));
                s.HalfM = AvalancheSizeRules.HalfWidthM(s.Size, s.LengthM);
            }
            s.From = s.Count = 0;
            s.Exposed = s.Arrives = 0;
            return s;
        }

        /// <summary>Walks a slide's line again from its release over <paramref name="h"/> (the scan's own heights), as SlideOn or a saved row
        /// gives it, and puts its points after those in <paramref name="into"/>. The path in plan, null without a slope there.</summary>
        public static float2[] Lay(Func<float2, float> h, ref AvalancheZone s, List<float3> into)
        {
            float2[] path = SlidePathRules.Saved(h, s.Release, s.LengthM);
            if (path == null || path.Length < 2)
                return null;
            s.From = into.Count;
            s.Count = path.Length;
            foreach (float2 p in path)
                into.Add(new float3(p.x, h(p), p.y));
            s.TopY = into[s.From].y;
            s.DropM = s.TopY - into[into.Count - 1].y;
            return path;
        }

        /// <summary>The slide's corridor touches this stretch of a ski area.</summary>
        public static bool OnStretch(float2 a, float2 b, float reachM, in OwnStretch s)
        {
            float r = reachM + s.HalfM;
            return math.all(math.max(a, b) + r >= math.min(s.A, s.B)) && math.all(math.min(a, b) - r <= math.max(s.A, s.B)) &&
                   HazardSlideRules.SegSegDist2(a, b, s.A, s.B) <= r * r;
        }

        /// <summary>Two slides (their center lines and half widths) share ground.</summary>
        public static bool Overlap(float2[] a, float halfA, float2[] b, float halfB)
        {
            for (int i = 0; i + 1 < a.Length; i++)
                for (int j = 0; j + 1 < b.Length; j++)
                    if (OnStretch(a[i], a[i + 1], halfA, new OwnStretch { A = b[j], B = b[j + 1], HalfM = halfB }))
                        return true;
            return false;
        }

        // ------------------------------------------------------------------------------------------------ what

        /// <summary>The load of a slide where it is fastest, in the game's units of structural integrity (a house has 12,000 to 16,000).</summary>
        public static float LoadOf(byte size) => size <= 1 ? 0f : size == 2 ? 4000f : size == 3 ? 12500f : size == 4 ? 20000f : 30000f;

        /// <summary>The share of the load at <paramref name="alongM"/> of a path <paramref name="lengthM"/> long: up with the speed after the
        /// start zone, down to nothing where the slide stops, and less toward its side (<paramref name="side2"/> = the squared distance from
        /// the center line, 1 at the corridor's edge).</summary>
        public static float Force(float alongM, float lengthM, float side2)
        {
            float over = SpeedShare * math.max(1f, lengthM);
            return math.saturate((alongM - AvalancheSizeRules.SlideStartZoneM) / over) * math.saturate((lengthM - alongM) / over) * math.saturate(1f - side2);
        }

        /// <summary>The damage (0 to 1) of one slide to a building with this structural integrity.</summary>
        public static float DamageOf(byte size, float force, float integrity)
        {
            if (HazardSlideRules.Indestructible(integrity))
                return 0f;
            float d = LoadOf(size) * force / math.max(1f, integrity);
            return math.isfinite(d) ? math.saturate(d) : 0f;
        }

        /// <summary>What happens to a building. <paramref name="total"/> = the damage it would have after the slide.</summary>
        public static MapSlideFate FateOf(bool gone, float integrity, bool sparePeople, bool peopleInside, bool busy, float damage, float total) =>
            gone ? MapSlideFate.Gone : HazardSlideRules.Indestructible(integrity) ? MapSlideFate.Indestructible : !(damage >= DamageFrom) ? MapSlideFate.Nothing :
            busy ? MapSlideFate.Busy : sparePeople && peopleInside ? MapSlideFate.People : total >= 1f ? MapSlideFate.Destroy : MapSlideFate.Damage;

        /// <summary>The seconds of the slide's own clock after which its front has come <paramref name="alongM"/> down (the cloud's times).</summary>
        public static float FrontS(float alongM, float lengthM) => AvalancheCloudRules.StaggerS(lengthM) * math.saturate(alongM / math.max(1f, lengthM));
    }
}
