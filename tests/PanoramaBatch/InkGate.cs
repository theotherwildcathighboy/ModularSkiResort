// PB-ink (T352c, docs research 1.1 FALCON-PLUNGE-DIAG side bug): the painted trail line takes the SAME grading scheme and class as the
// trail's label mark. Before T352c, BakeLines inked every trail in its North American band color while the marks (PosterRules.MarkShape /
// MarkColor) followed the European scheme: under European grading a band-2 trail drew a blue line under a red mark.
// Part 1, the table: for every band, every crux grade that changes the European class and both schemes, the line's ink
// (PanoramaPasses.TrailInk of TrailInkOf) and the mark's color (PosterRules.MarkColor) name the same class of the poster palette.
// Part 2, the painting: the scene painted under each scheme (the inks the hub hands PanoramaSystem.AddTrail: TrailInkOf on
// DisplayUnits.EuClassOf of the trail's band and grade); each trail's ink samples (its BakeLines line, PanoramaWork.InkTrail; the visible ones) are
// classified by the nearest palette color, and the majority class must be the trail's mark class.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class InkGate
    {
        /// <summary>The poster palette's classes (PosterRules colors) and "none": the casing, the snow, the paper.</summary>
        private static readonly (string name, float3 c)[] Palette =
        {
            ("green", PosterRules.Green), ("blue", PosterRules.Blue), ("red", PosterRules.Red), ("route", PosterRules.Route),
            ("black", PosterRules.Black), ("none", new float3(244f, 246f, 250f)),
        };

        private static string ClassOf(float3 c)
        {
            string best = "none";
            float bd = float.MaxValue;
            foreach (var p in Palette)
            {
                float d = math.lengthsq(c - p.c);
                if (d < bd)
                {
                    bd = d;
                    best = p.name;
                }
            }
            return best;
        }

        /// <summary>The ink each trail of <paramref name="scene"/> takes under a scheme: the hub's TrailMarkAndInk on the scene's rows.</summary>
        public static void ApplyScheme(Scene scene, bool eu)
        {
            foreach (TrailIn t in scene.Trails)
                t.Ink = PanoramaPasses.TrailInkOf(t.Band, (int)DisplayUnits.EuClassOf(t.Band, t.GradePct), eu);
        }

        public static void Run(Scene scene, Action<bool, string, string> check, Action<string> info)
        {
            // part 1: the table
            int rows = 0, bad = 0;
            string firstBad = "";
            foreach (bool eu in new[] { false, true })
                for (int band = 0; band <= 4; band++)
                    foreach (float grade in new[] { 0f, 10f, DisplayUnits.EuGreenMaxPct - 0.01f, DisplayUnits.EuGreenMaxPct, 30f, 60f })
                    {
                        int cls = (int)DisplayUnits.EuClassOf(band, grade);
                        if (PosterRules.MarkShape(band, cls, eu) == PosterRules.MarkNone)
                            continue;
                        rows++;
                        string line = ClassOf(PanoramaPasses.TrailInk(PanoramaPasses.TrailInkOf(band, cls, eu)));
                        string mark = ClassOf(PosterRules.MarkColor(band, cls, eu));
                        if (line != mark)
                        {
                            bad++;
                            if (firstBad.Length == 0)
                                firstBad = $"; first: {(eu ? "European" : "North American")} band {band} grade {grade:F1} % line {line}, mark {mark}";
                        }
                    }
            info($"PB-ink table: {rows} band x grade x scheme rows with a mark, {bad} with a line class other than the mark's{firstBad}");
            check(rows > 0 && bad == 0, "PB-ink", $"every trail line's ink names its mark's class in both schemes ({bad} of {rows} rows differ)");

            // part 2: the painting under each scheme
            float az = Poster.GameAzimuth(scene);
            var inks = new int[scene.Trails.Count];
            for (int i = 0; i < inks.Length; i++)
                inks[i] = scene.Trails[i].Ink;
            try
            {
                foreach (bool eu in new[] { false, true })
                {
                    ApplyScheme(scene, eu);
                    var wk = Parity.Work(scene);
                    PanoramaState st = Parity.Run(ref wk, az, LineGate.PanelPx, LineGate.PanelPx);
                    int w = st.Width, h = st.Height, judged = 0, wrong = 0, euDiffer = 0;
                    var worst = new List<string>();
                    for (int t = 0; t < scene.Trails.Count; t++)
                    {
                        if (scene.Trails[t].Loop)
                            continue;   // BakeLines inks open trails only
                        int n = wk.InkTrail(st, t), at = 0;   // the line as BakeLines drew it (Line record at 0)
                        TrailIn tr = scene.Trails[t];
                        int cls = (int)DisplayUnits.EuClassOf(tr.Band, tr.GradePct);
                        string want = ClassOf(PosterRules.MarkColor(tr.Band, cls, eu));
                        if (PosterRules.MarkShape(tr.Band, cls, eu) == PosterRules.MarkNone)
                            continue;
                        var votes = new Dictionary<string, int>();
                        for (int k = 0; k < n; k++)
                        {
                            int o = at + 2 + k * PanoramaRules.InkStride;
                            if (wk.Line.Get(o + 2) < 0f)
                                continue;   // hidden by the terrain
                            int x = (int)math.floor(wk.Line.Get(o)), y = (int)math.floor(wk.Line.Get(o + 1));
                            if (x < 0 || y < 0 || x >= w || y >= h)
                                continue;
                            string c = ClassOf(wk.Img.Get(y * w + x));
                            if (c == "none")
                                continue;
                            votes[c] = votes.TryGetValue(c, out int v) ? v + 1 : 1;
                        }
                        string got = "none";
                        int most = 0, all = 0;
                        foreach (var kv in votes)
                        {
                            all += kv.Value;
                            if (kv.Value > most)
                            {
                                most = kv.Value;
                                got = kv.Key;
                            }
                        }
                        if (all < 5)
                            continue;   // too little of the line in view to judge
                        judged++;
                        if (eu && want != ClassOf(PosterRules.MarkColor(tr.Band, tr.Band, false)))
                            euDiffer++;
                        if (got != want)
                        {
                            wrong++;
                            if (worst.Count < 4)
                                worst.Add($"{tr.Name} (band {tr.Band}, {tr.GradePct:F0} %): line {got}, mark {want}");
                        }
                    }
                    string scheme = eu ? "European" : "North American";
                    info($"PB-ink {scene.Name} {scheme} {w}x{h}: {judged} trails judged, {wrong} with a line class other than the mark's" +
                         (eu ? $", {euDiffer} whose European class differs from the North American color" : "") + (worst.Count > 0 ? "; " + string.Join("; ", worst) : ""));
                    check(judged > 0 && wrong == 0, "PB-ink", $"{scene.Name} {scheme}: every painted trail line has its mark's class color ({wrong} of {judged} differ)");
                }
            }
            finally
            {
                for (int i = 0; i < inks.Length; i++)
                    scene.Trails[i].Ink = inks[i];
            }
        }
    }
}
