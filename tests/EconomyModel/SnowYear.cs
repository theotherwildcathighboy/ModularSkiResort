using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace EconomyModel
{
    internal sealed class Climate
    {
        public string Id, Name;
        public readonly List<float> Temp = new List<float>(), Precip = new List<float>();

        public static Climate Load(string dir, string id, string name, string file)
        {
            var c = new Climate { Id = id, Name = name };
            foreach (string line in File.ReadAllLines(Path.Combine(dir, file)))
            {
                string[] f = line.Split(',');
                if (f.Length < 4 || !float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                c.Temp.Add(t);
                c.Precip.Add(float.Parse(f[3], CultureInfo.InvariantCulture));
            }
            if (c.Temp.Count != SnowYear.Hours)
                throw new InvalidDataException($"{file}: {c.Temp.Count} hours, not {SnowYear.Hours}");
            return c;
        }
    }

    /// <summary>What the trails did in one year: the open factor of each trail and the run upkeep rate at every pass.</summary>
    internal sealed class SnowYear
    {
        public const int Hours = 288, Sub = 4;             // 12 months of one day each
        public const float Dt = 1f / Sub;
        public const float WinterStart = 11f / 12f, WinterEnd = 14f / 12f;
        public const string Season = "SeasonAutumn";       // a name that decides nothing: the window around the winter does

        public float[][] Open;                             // [pass][trail] the open factor, 0 = closed
        public float[] RunRate;                            // [pass] run upkeep, money a month
        public bool[] GunsWant = new bool[Hours * Sub], SnowToGroom = new bool[Hours * Sub],   // [pass] work for a pump house and for a shed
            SnowOnTrail = new bool[Hours * Sub];           // [pass] a trail has snow enough for a groomer: a patrol opens
        public Daylight[] Sun = new Daylight[12];
        public float PlanDoneHa, PlanNeedHa;               // the groomers' night
        public float[] TrailShare;                         // per trail: the part groomed on each of its nights, 1 without limits
        public float GroomedShare;                         // of the groomed trails' area, 1 without limits
        public int Nights = 1;                             // every trail is groomed on every n-th night
        public bool Lit;                                   // the groomed trails have lights
        public double FedShare = double.NaN;               // of the area the guns asked for, over the year

        /// <summary>The hours of a month with at least one open trail.</summary>
        public double OpenHours(int month)
        {
            int n = 0;
            for (int i = 0; i < 24 * Sub; i++)
                n += Open[month * 24 * Sub + i].Any(v => v > 0f) ? 1 : 0;
            return n / (double)Sub;
        }

        public static SnowYear Run(Resort r, Climate c, double latitude, int groomers, int pumps, bool noLimits = false, int nights = 1, bool lit = false)
        {
            var y = new SnowYear { Nights = nights, Lit = lit, TrailShare = r.Trails.Select(t => 1f).ToArray(), Open = new float[Hours * Sub][], RunRate = new float[Hours * Sub] };
            for (int month = 0; month < 12; month++)
                y.Sun[month] = DaylightRules.OfGameDay(2028, month / 12.0, 12, latitude, 0.0);
            int n = r.Trails.Count;
            var models = new TrailSnowModel[n];
            var raw = new float[n][];
            for (int i = 0; i < n; i++)
            {
                Trail t = r.Trails[i];
                float2 a = t.Shape.Pos[0];
                models[i] = TrailSnowRules.Layout(t.Shape, TrailRules.DefaultStepCm, t.Kind,
                    (t.Guns ? TrailRules.FlagSnowmaking : 0) | (lit && t.Groomed ? TrailRules.FlagLights : 0) | (t.Groomed ? PlanBits(nights) : 0),
                    p => t.TopM - (t.TopM - t.BottomM) * math.distance(p, a) / t.LengthM);
                raw[i] = new float[models[i].Count];
            }
#if !RULES_113
            GroomPlan plan = PlanOf(r, groomers, nights, out GroomNetwork net);
            if (!noLimits)
                y.TrailShare = r.Trails.Select((t, i) => t.Groomed ? plan.Share[i] : 1f).ToArray();
            y.PlanDoneHa = plan.DoneHa;
            y.PlanNeedHa = plan.NeedHa;
            var queue = new List<PumpTrail>();
            var gunTrail = new List<int>();
            var share = new float[n];
#endif
            y.GroomedShare = 1f;
            RunSnowRules.PackParams melt = RunSnowRules.PackParams.Default;
            uint frame = 1;
            double lastHour = double.NaN, wanted = 0.0, fed = 0.0;
            for (int year = 0; year < 2; year++)   // the first one warms up
                for (int pass = 0; pass < Hours * Sub; pass++)
                {
                    int h = pass / Sub, month = h / 24;
                    double hour = pass % (24 * Sub) * (double)Dt;
                    float into = pass % Sub * Dt, date = pass * Dt / Hours;
                    float air = math.lerp(c.Temp[h], c.Temp[(h + 1) % Hours], into);
                    frame += (uint)(Dt * RunSnowRules.FramesPerGameHour);
                    Daylight sun = y.Sun[month];
                    bool dark = hour < sun.Sunrise || hour >= sun.Sunset;
                    var e = new TrailSnowEnv
                    {
                        AirAtBaseC = air, BaseHeight = 0f, LapsePerM = 0.01f, FreezingC = 0f, MarginC = RunSnowRules.DefaultSnowmakingMarginC,
                        DtHours = Dt, Frame = frame, Day = !dark, Night = dark, TrafficLoad = TrailSnowRules.EstimatedTrafficLoad, Continuity = true,
                        SnapshotKnown = true, SnapshotFrame = frame, Seasons = true, MorningCheck = TrailSnowRules.CrossedMorningCheck(lastHour, hour, Dt),
                        GunSeason = SnowGunPlumeRules.InGunSeason(Season, date, WinterStart, WinterEnd),
                        OpenSeason = SnowGunPlumeRules.InOpenSeason(Season, date, WinterStart, WinterEnd),
                        Raining = c.Precip[h] >= SkiDayRules.SnowPrecipMin,
                    };
                    lastHour = hour;
#if !RULES_113
                    e.NoonKnown = true;
                    e.NoonFrame = SnowcatWindow.NoonFrame(frame, hour);
                    int night = OperationsRules.NightOf(SkiDayRules.DayKey(2027 + year, date, 12), (float)hour);
                    if (!noLimits)
                    {
                        // as SkiOperationsSystem.Feed sets them before each pass
                        queue.Clear();
                        gunTrail.Clear();
                        float low = float.PositiveInfinity, high = float.NegativeInfinity;
                        for (int i = 0; i < n; i++)
                        {
                            TrailSnowModel m = models[i];
                            m.FreeTopUp = false;
                            m.BilledAtBuildings = m.GroomLimited = true;
                            m.GroomShare = plan.Share[i];
                            bool due = plan.Share[i] > 0f && net.DueOn(net.OfInput[i], night);
                            m.GroomFromM = due ? plan.FromM[i] : 0f;
                            m.GroomToM = due ? plan.ToM[i] : 0f;
                            if (!m.Features.Snowmaking)
                                continue;
                            low = math.min(low, m.BottomY);
                            high = math.max(high, m.TopY);
                            gunTrail.Add(i);
                            queue.Add(new PumpTrail
                            {
                                Id = i, AreaM2 = m.PlanAreaM2, WantM2 = m.WantAreaM2, Lift = true, Band = r.Trails[i].Band,
                                UnderBar = OperationsRules.UnderBar(m.State == RunSnowState.Open, m.OpenShare, RunSnowRules.OpenAtShare),
                            });
                        }
                        float cap = queue.Count > 0 ? SnowCapacityRules.CapacityM2(pumps, air - (low + high) * 0.5f * e.LapsePerM) : 0f;
                        float got = SnowCapacityRules.Assign(queue, cap, share);
                        for (int k = 0; k < queue.Count; k++)
                            models[gunTrail[k]].GunShare = share[k];
                        if (year == 1 && e.GunSeason)
                        {
                            wanted += queue.Sum(q => q.WantM2);
                            fed += got;
                        }
                    }
#endif
                    float[] open = year == 1 ? y.Open[pass] = new float[n] : null;
                    for (int i = 0; i < n; i++)
                    {
                        TrailSnowModel m = models[i];
                        for (int k = 0; k < m.Count; k++)
                        {
                            float at = air - e.LapsePerM * m.Elev[k];
                            raw[i][k] = at <= 0f
                                ? math.min(RunSnowRules.SnowHeightScaleM, raw[i][k] + (c.Precip[h] >= RunSnowRules.MapAddPrecipMin ? RunSnowRules.MapAddPerPrecipHourM * Dt : 0f))
                                : math.max(0f, raw[i][k] - RunSnowRules.PackMeltM(melt, raw[i][k], at, Dt));
                        }
#if !RULES_113
                        e.Night = SnowcatWindow.TrailNow(m.Features.Lights, hour, sun);
#endif
                        TrailSnowRules.Step(m, e, raw[i], null);
                        if (year == 0)
                            continue;
                        open[i] = TrailSnowRules.ToRunSnow(m, true).Multiplier;
#if !RULES_113
                        y.GunsWant[pass] |= m.Features.Snowmaking && m.WantAreaM2 > 0f;
                        y.SnowToGroom[pass] |= r.Trails[i].Groomed && m.MeanDepthM >= TrailSnowRules.GroomMinDepthM;
                        y.SnowOnTrail[pass] |= m.MeanDepthM >= TrailSnowRules.GroomMinDepthM;
#endif
                        y.RunRate[pass] += TrailSnowRules.Upkeep(m, e.GunSeason).Total;
                    }
                }
#if !RULES_113
            if (!noLimits)
            {
                float done = 0f, all = 0f;
                for (int i = 0; i < n; i++)
                    if (r.Trails[i].Groomed)
                    {
                        done += plan.Share[i] * r.Trails[i].Ha;
                        all += r.Trails[i].Ha;
                    }
                y.GroomedShare = all > 0f ? done / all : 1f;
                y.FedShare = wanted > 0.0 ? fed / wanted : double.NaN;
            }
#endif
            return y;
        }

        /// <summary>The trail flags of a grooming plan: the first one with that interval.</summary>
        private static int PlanBits(int nights)
        {
            for (int plan = 0; plan < 4; plan++)
                if (TrailSnowRules.GroomIntervalDays(plan) == nights)
                    return plan << 4;
            throw new ArgumentException("no grooming plan of " + nights + " nights");
        }

#if !RULES_113
        /// <summary>The plan of <paramref name="groomers"/> groomers in sheds of four at the foot of the hill.</summary>
        public static GroomPlan PlanOf(Resort r, int groomers, int nights, out GroomNetwork net)
        {
            var list = new List<GroomTrail>();
            for (int i = 0; i < r.Trails.Count; i++)
            {
                Trail t = r.Trails[i];
                list.Add(new GroomTrail
                {
                    Id = i + 1, Shape = t.Shape, AreaM2 = t.Ha * 10000f, Band = t.Band, Grade = (t.TopM - t.BottomM) / t.LengthM, IntervalDays = nights, NeedsGroomer = t.Groomed,
                });
            }
            TrailShape road = TrailRules.Line(new float2(0f, r.RoadM), new float2(0f, -40f), 8f);
            list.Add(new GroomTrail { Id = 1000, Shape = road, AreaM2 = TrailRules.AreaM2(road), NeedsGroomer = false, IntervalDays = 1 });
            var sheds = new List<GroomShed>();
            for (int left = groomers; left > 0; left -= GroomCapacityRules.MaxGroomers)
                sheds.Add(new GroomShed { Door = new float2(-60f - 60f * sheds.Count, -20f), Groomers = math.min(left, GroomCapacityRules.MaxGroomers) });
            net = GroomNetwork.Build(list);
            return GroomCapacityRules.Assign(net, sheds);
        }

        /// <summary>The fewest groomers that do every trail on each of its nights.</summary>
        public static int GroomersFor(Resort r, int nights = 1)
        {
            for (int g = 1; g < 24; g++)
                if (PlanOf(r, g, nights, out _).Whole)
                    return g;
            return 24;
        }

        /// <summary>The fewest pumps that feed every gun at once at -4 C (cold factor 1).</summary>
        public static int PumpsFor(Resort r)
        {
            int p = 1;
            while (SnowCapacityRules.CapacityM2(p, -4f) < r.GunHa * 10000f * 0.999f)
                p++;
            return p;
        }
#endif
    }
}
