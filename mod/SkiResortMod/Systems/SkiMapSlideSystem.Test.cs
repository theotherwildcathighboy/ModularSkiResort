// The developer's test slide (tools/testbridge, op hazard mapslide): one slide at a place, of a size, or a dry run that lists what it would
// hit. It goes the way of every slide; only the dice and the warning are left out.

using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiMapSlideSystem
    {
        private bool m_TestDry, m_TestWarn;
        private byte m_TestSize;
        private List<string> m_TestReply = new List<string>();

        private void ResetTest() => m_TestReply = new List<string>();

        /// <summary>The path nearest to a place that carries this size, outside the ski areas. The answer comes with a later update
        /// (TestReply); a dry run needs a running simulation too. Returns why not, or null.</summary>
        internal string Test(float2 at, int size, bool dry, bool warn)
        {
            SkiAvalancheMapSystem map = SkiAvalancheMapSystem.Current;
            if (m_Disabled || map == null || !map.Ready)
                return "no avalanche paths yet (the option is off, or the first scan runs)";
            if (m_Ask != Ask.None)
                return "another question to the map runs";
            int best = -1;
            float near = float.PositiveInfinity;
            for (int i = 0; i < map.ZoneCount; i++)
            {
                AvalancheZone z = map.ZoneAt(i);
                if (z.Own != 0 || z.Size < size)
                    continue;
                float d = map.DistanceTo(z, at);
                if (d >= near)
                    continue;
                near = d;
                best = i;
            }
            if (best < 0)
                return $"no path outside the ski areas carries size {size}";
            AvalancheZone path = map.ZoneAt(best);
            m_Slides.Clear();
            m_Points.Clear();
            m_Rows.Clear();
            AvalancheZone s = MapSlideRules.SlideOn(path, (byte)size);
            float2[] line = MapSlideRules.Lay(map.Ground(), ref s, m_Points);
            if (line == null)
                return "no slope there";
            if (!dry && Taken(m_City.City, line, s.HalfM, false))
                return "a slide is due or runs there";
            MapSlideRules.Cover(map.Ground(), ref s, line, m_Rows);
            m_Slides.Add(s);
            if (!map.AskReach(m_Slides, m_Points, m_Rows))
                return "the map is busy";
            m_Ask = Ask.Test;
            m_TestDry = dry;
            m_TestWarn = warn;
            m_TestSize = (byte)size;
            m_TestReply = new List<string>
            {
                string.Format(CultureInfo.InvariantCulture, "path|{0:F0}|{1:F0}|{2:F0}|{3:F0}|{4}|{5:F0}", path.Release.x, path.Release.y, s.LengthM, s.DropM, path.Size, near),
            };
            return null;
        }

        /// <summary>path|x|z|length|drop|largest size|distance, then per thing hit: building|name|index:version|x|z|damage %|total %|fate|along or
        /// edge|index:version|kind. The last line is "done".</summary>
        internal List<string> TestReply => m_TestReply;

        private void AnswerTest(Entity city, IMapSlideHost host, uint now)
        {
            foreach (MapSlideHit h in m_Hits)
            {
                if (h.Kind != AvalancheZone.Building)
                {
                    m_TestReply.Add($"edge|{h.Entity.Index}:{h.Entity.Version}|{(h.Kind == AvalancheZone.Road ? "road" : h.Kind == AvalancheZone.Track ? "track" : "other")}");
                    continue;
                }
                MapSlideFate fate = Hit(h, m_TestSize, null, city, host, false, out float damage, out float total);
                float3 p = EntityManager.HasComponent<Game.Objects.Transform>(h.Entity) ? EntityManager.GetComponentData<Game.Objects.Transform>(h.Entity).m_Position : default;   // perf-sync-ok: the developer's test slide
                m_TestReply.Add(string.Format(CultureInfo.InvariantCulture, "building|{0}|{1}:{2}|{3:F0}|{4:F0}|{5:F0}|{6:F0}|{7}|{8:F0}", host.NameOf(h.Entity, h.Prefab).Replace('|', '/'),
                    h.Entity.Index, h.Entity.Version, p.x, p.z, damage * 100f, total * 100f, fate, h.AlongM));
            }
            if (m_Slides[0].Own != 0)
                m_TestReply.Add("own|the path touches a ski area: no slide");
            else if (!m_TestDry)
                Schedule(city, host, m_TestSize, now, false, !m_TestWarn);
            m_TestReply.Add("done");
        }

        /// <summary>The numbers for the test bridge.</summary>
        internal Dictionary<string, double> Report()
        {
            var d = new Dictionary<string, double>
            {
                ["disabled"] = m_Disabled ? 1 : 0, ["rows"] = m_Live.Count, ["bands"] = m_Bands.Count, ["bandsDone"] = m_BandAt, ["yearDanger"] = m_YearSum, ["smallYearDanger"] = m_SmallSum, ["ran"] = m_Ran,
                ["damaged"] = m_Damages, ["destroyed"] = m_Destroys, ["sparedForPeople"] = m_Spares, ["maxMs"] = m_MaxMs, ["warningS"] = WarningFrames(m_City.City) / FramesPerSecond,
            };
            if (MapSlideHost.Current != null && MapSlideHost.Current.TryClimate(out MapSlideClimate c) && m_Year != null && c.Hour < m_Year.Length)
            {
                d["dangerNow"] = m_Year[c.Hour];
                d["chanceNow"] = MapSlideRules.HourChance(m_Year[c.Hour], m_YearSum, MapSlideRules.SlidesPerYear, Settings.SkiResortSettings.HazardFrequencyPctOf(Mod.Settings));
            }
            if (m_City.City != Entity.Null && EntityManager.HasBuffer<SkiMapSlide>(m_City.City))
            {
                DynamicBuffer<SkiMapSlide> rows = EntityManager.GetBuffer<SkiMapSlide>(m_City.City, true);
                for (int i = 0; i < rows.Length; i++)
                {
                    d[$"row{i}.state"] = rows[i].m_State;
                    d[$"row{i}.size"] = rows[i].m_Size;
                    d[$"row{i}.x"] = rows[i].Release.x;
                    d[$"row{i}.z"] = rows[i].Release.y;
                    d[$"row{i}.start"] = rows[i].m_StartFrame;
                    d[$"row{i}.until"] = rows[i].m_UntilFrame;
                    d[$"row{i}.frontM"] = rows[i].m_FrontCm / 100.0;
                }
            }
            return d;
        }
    }
}
