// The hub Stats rebuild's warm-up steps (StatsWarmRules.Next): a cold rebuild takes the loose ends and the run-link worker on frames of
// their own, each once, and waits a bounded time for the worker; a warm rebuild runs at once. SW-5..SW-9: a trail edit rebuilds at once. SW-10:
// paused, the heartbeat skips its rebuild unless the world, an Options value or an area price moved (SW-11).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Act = SkiResortMod.Systems.StatsWarmRules.Act;

namespace ResortBatch
{
    public static class StatsWarmTests
    {
        private const int Max = 30;

        public static void Run(Func<bool, string, string, bool> check)
        {
            const string w = "SW-1";
            int step = 0, waited = 0;
            check(StatsWarmRules.Next(ref step, false, false, false, false, ref waited, Max) == Act.Rebuild && step == 0, w,
                  "warm (loose ends cached, the links built this load): the rebuild runs at once");

            // the first rebuild of a load: loose ends, start the worker, two frames of waiting, then its answers and the rebuild
            step = 0;
            Act[] seen =
            {
                StatsWarmRules.Next(ref step, true, true, false, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, true, false, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, false, true, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, false, true, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, false, true, true, ref waited, Max),
            };
            check(seen[0] == Act.LooseEnds && seen[1] == Act.StartLinks && seen[2] == Act.WaitLinks && seen[3] == Act.WaitLinks &&
                  seen[4] == Act.FinishLinks && step == 0, "SW-2",
                  $"first rebuild of a load: {string.Join(", ", seen)}; the loose ends stay stale meanwhile and are not run twice");

            // a worker that never finishes: the rebuild waits at most Max frames, then builds the graph itself
            step = 0;
            int held = 0;
            Act a;
            while ((a = StatsWarmRules.Next(ref step, false, held == 0, held > 0, false, ref waited, Max)) != Act.FinishLinks && held < 1000)
                held++;
            check(held == Max && step == 0, "SW-3", $"a stuck worker holds the rebuild {held} frame(s) (at most {Max}), then it rebuilds ({a})");

            // a trail edit later in the load: only the loose ends (the links were warmed this load); the next rebuild is warm again
            step = 0;
            Act e1 = StatsWarmRules.Next(ref step, true, false, false, false, ref waited, Max);
            Act e2 = StatsWarmRules.Next(ref step, true, false, false, false, ref waited, Max);
            Act e3 = StatsWarmRules.Next(ref step, false, false, false, false, ref waited, Max);
            check(e1 == Act.LooseEnds && e2 == Act.Rebuild && e3 == Act.Rebuild, "SW-4",
                  $"after a trail change: {e1}, then {e2} (even if the cache moved again meanwhile); the next one {e3}");

            // a trail edit rebuilds the hub rows at once (park on shows its Edit within a frame or two, not at the heartbeat)
            const float gap = StatsWarmRules.TrailEditMinIntervalS;
            check(StatsWarmRules.TrailEditNow(8, 7, 100.2f, 100f), "SW-5",
                  "a trail edit 0.2 s after a heartbeat rebuild: rebuilt now (no quiet wait, no heartbeat)");
            check(!StatsWarmRules.TrailEditNow(7, 7, 105f, 100f), "SW-6", "no trail edit since the last rebuild: no trail-edit rebuild");
            check(!StatsWarmRules.TrailEditNow(9, 8, 100f + gap * 0.5f, 100f) && StatsWarmRules.TrailEditNow(9, 8, 100f + gap * 1.01f, 100f), "SW-7",
                  $"an edit inside the {gap} s gap waits for its end, then rebuilds (a burst costs at most {1f / gap:F0} rebuilds a second)");
            check(gap <= 0.2f, "SW-8", $"the gap {gap} s stays under the 200 ms a click may take to show");

            // the system must call the rule with the trails' Version and remember the Version it rebuilt from
            string src = Regex.Replace(File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiResortStatsSystem.cs")), @"\s+", " ");
            check(src.Contains("StatsWarmRules.TrailEditNow(m_FrozenTrails.Version, m_SigTrails, now, m_LastRebuildTime)") &&
                  src.Contains("m_SigTrails = m_FrozenTrails.Version;"), "SW-9",
                  "SkiResortStatsSystem.OnUpdate asks TrailEditNow with TrailSystem.Version, and Rebuild stores m_SigTrails");

            // SW-10: paused with nothing moved, the heartbeat does not rebuild; a move or the running game does
            check(StatsWarmRules.HeartbeatRebuilds(false, 5, 5), "SW-10", "running: every due heartbeat rebuilds");
            check(!StatsWarmRules.HeartbeatRebuilds(true, 5, 5), "SW-10", "paused, the world signature unchanged: no rebuild");
            check(StatsWarmRules.HeartbeatRebuilds(true, 6, 5), "SW-10", "paused, a placement / road / rename moved the signature: rebuild");
            check(src.Contains("StatsWarmRules.HeartbeatRebuilds(") && src.Contains("m_WorldSigAtRebuild = "), "SW-10",
                  "SkiResortStatsSystem asks HeartbeatRebuilds and stores the signature at each rebuild");
            // SW-11: paused, an Options edit, a default price or a hub area price / pass plan / "Use default" edit moves the signature
            ulong sig0 = StatsWarmRules.PausedWorldSig(7, 8, 9, 3, 4);
            check(sig0 == StatsWarmRules.PausedWorldSig(7, 8, 9, 3, 4), "SW-11", "the same counters: the same signature (no rebuild)");
            check(StatsWarmRules.HeartbeatRebuilds(true, StatsWarmRules.PausedWorldSig(7, 8, 9, 4, 4), sig0), "SW-11",
                  "paused, an Options edit or a Money view default price (settings applied): rebuild");
            check(StatsWarmRules.HeartbeatRebuilds(true, StatsWarmRules.PausedWorldSig(7, 8, 9, 3, 5), sig0), "SW-11",
                  "paused, a hub area price / pass plan / Use default edit: rebuild");
            check(StatsWarmRules.HeartbeatRebuilds(true, StatsWarmRules.PausedWorldSig(8, 8, 9, 3, 4), sig0), "SW-11",
                  "paused, a placement still moves it");
            check(src.Contains("SkiResortSettings.AppliedCount") && src.Contains("m_LiftTicket.AreaEditCount"), "SW-11",
                  "the stats' WorldSig reads the settings apply count and the area edit count");
            string set = Regex.Replace(File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Settings", "SkiResortSettings.cs")), @"\s+", " ");
            check(set.Contains("public override void Apply() { base.Apply(); AppliedCount++; }"), "SW-11", "SkiResortSettings.Apply bumps AppliedCount");
            string prices = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiLiftTicketSystem.Prices.cs"));
            int edit = prices.IndexOf("internal string EditArea(", StringComparison.Ordinal);
            check(edit > 0 && prices.IndexOf("AreaEditCount++;", edit, StringComparison.Ordinal) > edit, "SW-11", "EditArea bumps AreaEditCount");

            ProviderStepTests(check, src);
            ScopedIndexTests(check, src);
            ProviderSumTests(check, src);
            ProviderLifetimeTests(check, src);
        }

        // SW-15: the provider job's lifetime. The main thread reads the job's containers only after Complete(): at the Take step (the
        // wait cap takes a job that still runs), before a load (the job reads the chunks of the old city) and before OnDestroy frees
        // the containers. A Walk step clears the fresh flag, so a rebuild never reads the result of an older job.
        private static string Body(string src, string head)
        {
            int at = src.IndexOf(head, StringComparison.Ordinal);
            if (at < 0)
                return string.Empty;
            int next = src.IndexOf(" protected override ", at + head.Length, StringComparison.Ordinal);
            int priv = src.IndexOf(" private ", at + head.Length, StringComparison.Ordinal);
            int end = next < 0 ? priv : priv < 0 ? next : Math.Min(next, priv);
            return end < 0 ? src.Substring(at) : src.Substring(at, end - at);
        }

        private static void ProviderLifetimeTests(Func<bool, string, string, bool> check, string src)
        {
            string step = Body(src, "private bool ProviderStep(");
            int take = step.IndexOf("case StatsWarmRules.ProviderAct.Take:", StringComparison.Ordinal);
            int done = take < 0 ? -1 : step.IndexOf("m_ProviderJob.Complete();", take, StringComparison.Ordinal);
            int fresh = take < 0 ? -1 : step.IndexOf("m_ProviderFresh = true;", take, StringComparison.Ordinal);
            check(take > 0 && done > take && fresh > done, "SW-15", "the Take step completes the job before the rebuild reads its sum and values");
            int walk = step.IndexOf("case StatsWarmRules.ProviderAct.Walk:", StringComparison.Ordinal);
            check(walk > 0 && step.IndexOf("m_ProviderFresh = false;", walk, StringComparison.Ordinal) > walk, "SW-15",
                  "the Walk step clears the fresh flag (no older job result is read)");
            string preload = Body(src, "protected override void OnGamePreload(");
            check(preload.Contains("m_ProviderJob.Complete();") && preload.Contains("m_ProviderJobLive = m_ProviderFresh = false;"), "SW-15",
                  "a load completes the job of the old city and forgets it");
            string destroy = Body(src, "protected override void OnDestroy(");
            int destroyDone = destroy.IndexOf("m_ProviderJob.Complete();", StringComparison.Ordinal);
            int free = destroy.IndexOf("m_JobIndex.Dispose();", StringComparison.Ordinal);
            check(destroyDone > 0 && free > destroyDone && destroy.IndexOf("m_JobValues.Dispose();", StringComparison.Ordinal) > destroyDone &&
                  destroy.IndexOf("m_JobSum.Dispose();", StringComparison.Ordinal) > destroyDone, "SW-15",
                  "OnDestroy completes the job before it frees the job's containers");
        }

        // SW-12: the provider step. A due rebuild schedules the Burst sum and holds a frame; a finished job is taken; a job that runs on is
        // waited for at most ProviderMaxWaitFrames frames; nothing wanted walks; a live job is never left unread.
        private static void ProviderStepTests(Func<bool, string, string, bool> check, string src)
        {
            const int max = StatsWarmRules.ProviderMaxWaitFrames;
            int waited = 7;
            var a1 = StatsWarmRules.ProviderNext(true, false, false, ref waited, max);
            var a2 = StatsWarmRules.ProviderNext(true, true, true, ref waited, max);
            check(a1 == StatsWarmRules.ProviderAct.Schedule && waited == 0 && a2 == StatsWarmRules.ProviderAct.Take, "SW-12",
                  $"due rebuild: {a1} (wait count reset), then {a2} the next frame (the job finished): one frame of delay");
            waited = 0;
            int held = 0;
            StatsWarmRules.ProviderAct a;
            while ((a = StatsWarmRules.ProviderNext(true, true, false, ref waited, max)) == StatsWarmRules.ProviderAct.Wait && held < 100)
                held++;
            check(a == StatsWarmRules.ProviderAct.Take && held == max - 1, "SW-12",
                  $"a job that runs on: {held} frame(s) of Wait, then Take (completed: a wait bounded at {max} frames)");
            check(StatsWarmRules.ProviderNext(false, false, false, ref waited, max) == StatsWarmRules.ProviderAct.Walk, "SW-12",
                  "no job wanted (Burst off after a patch, no scope yet): the rebuild walks the providers itself");
            waited = 0;
            check(StatsWarmRules.ProviderNext(false, true, true, ref waited, max) == StatsWarmRules.ProviderAct.Take, "SW-12",
                  "a live job that is no longer wanted is still taken (never left running unread)");
            check(src.Contains("if (WarmStep(why, requested)) return; if (ProviderStep(why, requested)) return;") &&
                  src.Contains("double sAll = TakeProviders();"), "SW-12", "OnUpdate runs the provider step after the warm-up; Rebuild takes the job's sum");
            check(src.Contains("GameLayoutGuardSystem.BurstOk(nameof(StatsProviderSumBurst))"), "SW-12",
                  "the job is wanted only while the layout guard lets StatsProviderSumBurst run (else WalkProviders)");
        }

        // SW-13: the scoped index lists the same signs and lodges as the city walk. Model buildings carry the walk query's facts; the sign
        // cache (Building + PrefabRef, None Temp / Deleted, NaN position without a Transform) and the attractiveness lodge list (the park walk:
        // Building + Park + PrefabRef, None Temp / Deleted; removed ones dropped at the copy) are modeled from their code.
        private struct ModelBuilding
        {
            public int Kind;   // 0 vanilla, 1 sign, 2 lodge
            public bool Park, Transform, Temp, Deleted, Destroyed, Exists;
        }

        private static void ScopedIndexTests(Func<bool, string, string, bool> check, string src)
        {
            var r = new Random(2049);
            int cities = 0, mismatches = 0, noTransformSigns = 0;
            for (int c = 0; c < 400; c++)
            {
                var city = new ModelBuilding[30];
                for (int i = 0; i < city.Length; i++)
                    city[i] = new ModelBuilding
                    {
                        Kind = r.Next(3), Park = r.Next(10) > 0, Transform = r.Next(12) > 0, Temp = r.Next(8) == 0,
                        Deleted = r.Next(8) == 0, Destroyed = r.Next(6) == 0, Exists = true,
                    };
                // our buildings carry Park (the prefab archetype); a lodge always has a Transform (a sign may lack one in the model: the cache's NaN)
                for (int i = 0; i < city.Length; i++)
                {
                    if (city[i].Kind != 0)
                        city[i].Park = true;
                    if (city[i].Kind == 2)
                        city[i].Transform = true;
                }
                // the lodge list is taken at the last recompute; since then some buildings were removed (Deleted, then gone)
                var lodgeList = new List<int>();
                for (int i = 0; i < city.Length; i++)
                    if (city[i].Kind == 2 && city[i].Park && !city[i].Temp && !city[i].Deleted)
                        lodgeList.Add(i);
                for (int i = 0; i < city.Length; i++)
                {
                    if (r.Next(10) == 0)
                        city[i].Deleted = true;
                    else if (r.Next(20) == 0)
                        city[i].Exists = false;
                }
                cities++;
                var walkSigns = new SortedSet<int>();
                var walkLodges = new SortedSet<int>();
                for (int i = 0; i < city.Length; i++)
                {
                    ModelBuilding b = city[i];
                    if (!b.Exists || !b.Park || !b.Transform || b.Temp || b.Deleted)
                        continue;   // the walk's query: Building, Park, PrefabRef, Transform; None Temp, Deleted (Destroyed kept)
                    if (b.Kind == 1)
                        walkSigns.Add(i);
                    else if (b.Kind == 2)
                        walkLodges.Add(i);
                }
                var scopeSigns = new SortedSet<int>();
                for (int i = 0; i < city.Length; i++)
                {
                    ModelBuilding b = city[i];
                    if (!b.Exists || b.Kind != 1 || b.Temp || b.Deleted)
                        continue;   // the sign cache: Building + PrefabRef, None Temp / Deleted, Destroyed kept; dead ones dropped
                    float x = b.Transform ? 100f * i : float.NaN;
                    if (StatsWarmRules.SignInIndex(x, 5f))
                        scopeSigns.Add(i);
                }
                var scopeLodges = new SortedSet<int>();
                foreach (int i in lodgeList)
                    if (city[i].Exists && !city[i].Deleted)
                        scopeLodges.Add(i);   // CopyParkLodges: Exists and not Deleted
                for (int i = 0; i < city.Length; i++)
                    if (city[i].Kind == 1 && city[i].Exists && !city[i].Transform && !city[i].Temp && !city[i].Deleted)
                        noTransformSigns++;
                if (!walkSigns.SetEquals(scopeSigns) || !walkLodges.SetEquals(scopeLodges))
                    mismatches++;
            }
            check(mismatches == 0, "SW-13", $"{cities} model cities: the scoped signs and lodges equal the walk's in {cities - mismatches} (want all); " +
                  $"{noTransformSigns} live sign(s) without a Transform kept out by SignInIndex as the walk's query does");
            check(!StatsWarmRules.SignInIndex(float.NaN, 0f) && !StatsWarmRules.SignInIndex(0f, float.PositiveInfinity) && StatsWarmRules.SignInIndex(-3f, 4f),
                  "SW-13", "a cached sign with a NaN or infinite position stays out of the index; a finite one goes in");
            check(src.Contains("m_Ownership.CopyGates(m_ScopeSigns, m_ScopeSignXz);") && src.Contains("m_IndexScoped = m_Attractiveness.CopyParkLodges(m_ScopeLodges);") &&
                  src.Contains("BuildIndexWalk(lodgeDefs);"), "SW-13",
                  "BuildIndex reads the sign cache and the park scope's lodges, and walks the city only when the scope is not ready");
        }

        // SW-14: the S_all job sums in the walk's order, one chunk after another, so the double equals the walk's to the last bit. A parallel
        // per-chunk sum would not: the control shows it differs on the same data.
        private static void ProviderSumTests(Func<bool, string, string, bool> check, string src)
        {
            var r = new Random(249);
            int exact = 0, parallelDiffers = 0;
            const int trials = 200;
            for (int t = 0; t < trials; t++)
            {
                int chunkCount = 1 + r.Next(40);
                var chunks = new List<int[]>();
                for (int c = 0; c < chunkCount; c++)
                {
                    var values = new int[1 + r.Next(128)];
                    for (int i = 0; i < values.Length; i++)
                        values[i] = r.Next(4) == 0 ? r.Next(0, 400) : r.Next(0, 40);
                    chunks.Add(values);
                }
                double walk = 0.0;   // WalkProviders: one running double over every chunk
                foreach (int[] ch in chunks)
                    foreach (int a in ch)
                        walk += SkiResortTourism.Term(a);
                var sumCell = new double[1];   // SumJob.Execute: load Sum[0], add the chunk's terms, store it back, chunk after chunk
                foreach (int[] ch in chunks)
                {
                    double sum = sumCell[0];
                    foreach (int a in ch)
                        sum += SkiResortTourism.Term(a);
                    sumCell[0] = sum;
                }
                if (BitConverter.DoubleToInt64Bits(walk) == BitConverter.DoubleToInt64Bits(sumCell[0]))
                    exact++;
                double parallel = 0.0;   // the control: per-chunk partials, then their sum
                foreach (int[] ch in chunks)
                {
                    double part = 0.0;
                    foreach (int a in ch)
                        part += SkiResortTourism.Term(a);
                    parallel += part;
                }
                if (BitConverter.DoubleToInt64Bits(walk) != BitConverter.DoubleToInt64Bits(parallel))
                    parallelDiffers++;
            }
            check(exact == trials, "SW-14", $"the job's chunk-by-chunk sum equals the walk bit for bit in {exact} of {trials} model cities");
            check(parallelDiffers > 0, "SW-14", $"control: per-chunk partial sums differ from the walk in {parallelDiffers} of {trials} (why the job is never parallel)");
            check(src.Contains("[BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)] internal struct SumJob : IJobChunk") &&
                  src.Contains("}.Schedule(m_ProviderQuery, m_ProviderQuery.GetDependency());") && !src.Contains("SumJob.ScheduleParallel") &&
                  !Regex.IsMatch(src, @"OursValue = m_JobValues, Sum = m_JobSum, \}\.ScheduleParallel"), "SW-14",
                  "SumJob is strict-float Burst and scheduled single-threaded on the provider query's own dependency");
            check(src.Contains("m_ProviderQuery.AddDependency(m_ProviderJob);"), "SW-14",
                  "the job is registered on the query: a structural change or a provider writer waits for it");
            check(src.Contains("double sum = Sum[0]; for (int i = 0; i < providers.Length; i++) { int a = providers[i].m_Attractiveness; sum += SkiResortTourism.Term(a);"),
                  "SW-14", "SumJob.Execute is the loop this test models (a running sum per chunk, the walk's Term)");
        }
    }
}
