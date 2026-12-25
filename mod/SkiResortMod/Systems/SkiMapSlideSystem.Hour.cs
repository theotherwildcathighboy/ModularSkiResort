// When and where a slide outside the ski areas starts: once a game hour, for the whole city (MapSlideRules, "when"). The year's hourly
// weather gives the danger at each height of the paths; one height band per update, after a load, a new scan or a new climate year. The
// dice comes from the hour and the map, so a load does not change what an hour brings. The first hour after a load has none.
// Each hour rolls for itself, so a storm can bring several slides; two never share ground.

using System;
using System.Collections.Generic;
using Game.City;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiMapSlideSystem
    {
        private struct Band
        {
            public int Id;
            public float Terrain, Small;   // the highest terrain factor among its paths that reach something, and among all
            public double Scale;           // its storm scale
        }

        private readonly List<Band> m_Bands = new List<Band>();
        private int m_BandAt, m_BandsMap = -1, m_BandsClimate = int.MinValue, m_LastHour = int.MinValue;
        private double[] m_YearNew, m_SmallNew, m_Year, m_Small;   // the danger over the threshold per hour of the year
        private double m_YearSum, m_SmallSum;
        private uint m_MapSeed;

        // the slide that is chosen (Ask.Sizes)
        private double m_ChosenH;
        private int m_ChosenHour;
        private bool m_ChosenSmall;

        private void ResetHour()
        {
            m_BandsMap = -1;
            m_BandsClimate = m_LastHour = int.MinValue;
            m_Year = m_Small = null;
        }

        private void StepHour(Entity city, SkiAvalancheMapSystem map, IMapSlideHost host)
        {
            if (!host.TryClimate(out MapSlideClimate c))
                return;
            if (m_BandsMap != map.Revision || m_BandsClimate != c.Revision)
            {
                FindBands(map, c.Precip.Length);
                m_BandsMap = map.Revision;
                m_BandsClimate = c.Revision;
                return;
            }
            if (m_BandAt < m_Bands.Count)
            {
                Band b = m_Bands[m_BandAt];
                b.Scale = MapSlideRules.AddBand(m_YearNew, m_SmallNew, c.Precip, c.Ambient, MapSlideRules.BandY(b.Id), b.Terrain, b.Small, c.BaseH, c.Lapse, c.Freezing);
                m_Bands[m_BandAt++] = b;
                if (m_BandAt < m_Bands.Count)
                    return;
                m_Year = m_YearNew;
                m_Small = m_SmallNew;
                m_YearSum = m_SmallSum = 0.0;
                foreach (double d in m_Year)
                    m_YearSum += d;
                foreach (double d in m_Small)
                    m_SmallSum += d;
                return;
            }
            int hour = c.Year * c.Precip.Length + c.Hour;
            if (m_Year == null || hour == m_LastHour || m_Ask != Ask.None)
                return;
            bool first = m_LastHour == int.MinValue;
            m_LastHour = hour;
            if (first || !host.DisastersOn || m_Live.Count >= MapSlideRules.MaxLying)
                return;
            int frequency = SkiResortSettings.HazardFrequencyPctOf(Mod.Settings);
            bool large = MapSlideRules.Dice(hour, m_MapSeed, 1) < MapSlideRules.HourChance(m_Year[c.Hour], m_YearSum, MapSlideRules.SlidesPerYear, frequency);
            if (large || MapSlideRules.Dice(hour, m_MapSeed, 2) < MapSlideRules.HourChance(m_Small[c.Hour], m_SmallSum, MapSlideRules.SmallPerYear, frequency))
                Aim(city, map, c, hour, !large);
        }

        private void FindBands(SkiAvalancheMapSystem map, int hours)
        {
            var at = new SortedDictionary<int, Band>();
            for (int i = 0; i < map.ZoneCount; i++)
            {
                AvalancheZone z = map.ZoneAt(i);
                if (z.Own != 0)
                    continue;
                int id = MapSlideRules.BandOf(z.TopY);
                at.TryGetValue(id, out Band b);
                b.Id = id;
                b.Small = math.max(b.Small, z.Terrain);
                if (z.Arrives != 0)
                    b.Terrain = math.max(b.Terrain, z.Terrain);
                at[id] = b;
            }
            m_Bands.Clear();
            m_Bands.AddRange(at.Values);
            m_BandAt = 0;
            m_YearNew = new double[hours];
            m_SmallNew = new double[hours];
            m_MapSeed = map.ZoneCount > 0 ? math.hash(new int2(map.ZoneAt(0).Release)) : 0u;
        }

        private bool AllLying(Entity city)
        {
            if (m_Live.Count == 0)
                return true;
            DynamicBuffer<SkiMapSlide> rows = EntityManager.GetBuffer<SkiMapSlide>(city, true);
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].m_State != SkiMapSlide.Lying)
                    return false;
            return true;
        }

        /// <summary>Picks a path by its own danger now and asks what each size would reach there. Where another slide lies, the next path.</summary>
        private void Aim(Entity city, SkiAvalancheMapSystem map, in MapSlideClimate c, int hour, bool small)
        {
            var danger = new Dictionary<int, double>();
            foreach (Band b in m_Bands)
                danger[b.Id] = MapSlideRules.SnowDanger(c.Precip, c.Ambient, c.Hour, MapSlideRules.BandY(b.Id), c.BaseH, c.Lapse, c.Freezing, b.Scale);
            var weights = new double[map.ZoneCount];
            for (int i = 0; i < weights.Length; i++)
            {
                AvalancheZone z = map.ZoneAt(i);
                if (z.Own == 0 && (small || z.Arrives != 0) && danger.TryGetValue(MapSlideRules.BandOf(z.TopY), out double d))
                    weights[i] = MapSlideRules.Excess(z.Terrain * d);
            }
            for (int k = 0; k < MapSlideRules.PathTries; k++)
            {
                int at = MapSlideRules.Pick(weights, MapSlideRules.Dice(hour, m_MapSeed, k == 0 ? 3 : 4 + k));
                if (at < 0)
                    return;
                AvalancheZone path = map.ZoneAt(at);
                if (AskSizes(city, map, path, small ? MapSlideRules.SmallMax : path.Size))
                {
                    m_ChosenH = path.Terrain * danger[MapSlideRules.BandOf(path.TopY)];
                    m_ChosenHour = hour;
                    m_ChosenSmall = small;
                    m_Ask = Ask.Sizes;
                    return;
                }
                weights[at] = 0.0;
            }
        }

        /// <summary>Asks for the slides of size 2 to <paramref name="largest"/> on a path. False where another slide is due, runs or lies.</summary>
        private bool AskSizes(Entity city, SkiAvalancheMapSystem map, in AvalancheZone path, byte largest)
        {
            m_Slides.Clear();
            m_Points.Clear();
            m_Rows.Clear();
            Func<float2, float> h = map.Ground();
            for (byte size = 2; size <= math.min((int)largest, path.Size); size++)
            {
                AvalancheZone s = MapSlideRules.SlideOn(path, size);
                float2[] line = MapSlideRules.Lay(h, ref s, m_Points);
                if (line == null || Taken(city, line, s.HalfM, true))
                    return false;
                MapSlideRules.Cover(h, ref s, line, m_Rows);
                m_Slides.Add(s);
            }
            return map.AskReach(m_Slides, m_Points, m_Rows);
        }

        /// <summary>A slide that is due or runs, or with <paramref name="lying"/> its snow, shares this ground.</summary>
        private bool Taken(Entity city, float2[] line, float halfM, bool lying)
        {
            if (m_Live.Count == 0)
                return false;
            DynamicBuffer<SkiMapSlide> rows = EntityManager.GetBuffer<SkiMapSlide>(city, true);
            for (int i = 0; i < rows.Length && i < m_Live.Count; i++)
                if ((lying || rows[i].m_State != SkiMapSlide.Lying) && m_Live[i].Path != null && MapSlideRules.Overlap(line, halfM, m_Live[i].Path, m_Live[i].Slide.HalfM))
                    return true;
            return false;
        }

        /// <summary>The size, among those that reach something (a small slide: that reach nothing), and the slide is due.</summary>
        private void Choose(Entity city, IMapSlideHost host, uint now)
        {
            int allowed = m_ChosenSmall ? 1 << AvalancheSizeRules.Min : 0;
            foreach (AvalancheZone s in m_Slides)
                if (s.Own != 0)
                    return;
                else if (s.Arrives != 0 != m_ChosenSmall)
                    allowed |= 1 << s.Size;
            byte size = MapSlideRules.SizeAmong(m_ChosenH, MapSlideRules.Dice(m_ChosenHour, m_MapSeed, 4), allowed);
            if (size != 0)
                Schedule(city, host, size, now, m_ChosenSmall, false);
        }

        /// <summary>The row of the slide of <paramref name="size"/> on the asked path. <paramref name="atOnce"/>: without a warning.</summary>
        private void Schedule(Entity city, IMapSlideHost host, byte size, uint now, bool small, bool atOnce)
        {
            int k = math.max(0, m_Slides.FindIndex(s => s.Size == size));
            AvalancheZone slide = MapSlideRules.SlideOn(m_Slides[k], size);
            uint lead = small || atOnce ? 0u : WarningFrames(city);
            if (lead > 0u)
                Warn(city, host, k, size, now, now + lead);
            AddRow(city, SkiMapSlide.New(slide.Size, slide.Release, slide.LengthM, slide.HalfM, small, (int)(now + lead)));   // SPARE-OK: a new row
            Mod.Log.Info(FormattableString.Invariant(
                $"Map slide {Id(m_Live[m_Live.Count - 1])}: due{(lead > 0u ? $" in {lead / 60f:F0} s, with a warning" : "")}, size {size} of at most {m_Slides[m_Slides.Count - 1].Size}{(small ? ", it reaches nothing" : "")}"));
        }
    }
}
