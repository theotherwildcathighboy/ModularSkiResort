// MB-SP (T339 item 3): an old run area's snow gun and light mast spacing is carried into its trails. Test slot 1 found an old save's guns
// at 80 m / 40 m and lights at 40 m back at the trail defaults (guns 50 m, lights MastSpacingM) after the conversion. Checks:
//   * a run's slider values ride on every trail of its plan (a corridor, a network's every arm, a wide groomed corridor);
//   * a value equal to the trail's own default base is carried as 0 (the default), so a later default change reaches it;
//   * the old kind defaults that differ from the trail's (a night run's guns at 90 m) are carried, so the run looks as it did;
//   * a trail without guns or masts (a bowl, a feature switched off) carries 0;
//   * the trail plan spaces its props by the carried value (TrailPropRules.SpacingFor(GunBaseM(f, carried), density));
//   * a spacing change between the preview and the apply re-plans (SameInput).

using System;
using SkiResortMod.Systems;
using TrailSpikes;

namespace MigrationBatch
{
    internal static partial class Program
    {
        private static void SpacingCarried()
        {
            const string W = "MB-SP";

            // a night run with the hub sliders at guns 80 m, lights 60 m: one corridor carrying both
            RunShape s = Syn("straight-56");
            OldRun night = Old(s, 900, 0, (int)RunKind.Night);
            night.GunSpacingM = 80;
            night.LightSpacingM = 60;
            ConvertPlan p = TrailConvertRules.Plan(night, HeightOf(s));
            Check(p.Trails.Count == 1, W, $"the night run planned {p.Trails.Count} trail(s), expected 1");
            foreach (ConvertTrail t in p.Trails)
            {
                Check(t.GunSpacingM == 80 && t.LightSpacingM == 60, W, $"night run: the trail carries guns {t.GunSpacingM} m, lights {t.LightSpacingM} m, expected 80 / 60");
                RunFeatures f = TrailRules.FeaturesOf(t.Kind, t.Flags);
                int gun = TrailPropRules.SpacingFor(TrailPropRules.GunBaseM(f, t.GunSpacingM), 100);
                int mast = TrailPropRules.SpacingFor(TrailPropRules.MastBaseM(f, t.LightSpacingM), 100);
                Check(gun == 80 && mast == 60, W, $"night run: the trail's props stand at guns {gun} m, masts {mast} m (density 100 %), expected 80 / 60");
                int gun200 = TrailPropRules.SpacingFor(TrailPropRules.GunBaseM(f, t.GunSpacingM), 200);
                Check(gun200 == 40, W, $"night run: the density still scales a carried spacing (200 %: {gun200} m, expected 40)");
            }

            // the night run's own defaults (guns 90, lights 90): the guns differ from a trail's 50 m and are carried; the lights' old 90 m
            // default carries 0, so the trail takes its own MastSpacingM (40 m)
            OldRun nightDefault = Old(s, 900, 0, (int)RunKind.Night);
            nightDefault.GunSpacingM = RunPropPlacerRules.DefaultGunSpacing((int)RunKind.Night);
            nightDefault.LightSpacingM = RunPropPlacerRules.DefaultLightSpacing((int)RunKind.Night);
            p = TrailConvertRules.Plan(nightDefault, HeightOf(s));
            Check(p.Trails.Count == 1 && p.Trails[0].GunSpacingM == 90 && p.Trails[0].LightSpacingM == 0, W,
                  $"night run at its defaults: carries guns {Gun(p)} m, lights {Light(p)} m, expected 90 / 0 (the old 90 m default: the trail's own {TrailPropRules.MastSpacingM} m)");

            // a snowmaking run at 50 m (= the trail default): 0; at 40 m: 40; switched off: 0 (no guns, nothing to space)
            foreach ((int old, int want) in new[] { (50, 0), (40, 40), (RunPropPlacerRules.SpacingOff, 0) })
            {
                OldRun snow = Old(s, 900, 0, (int)RunKind.Snowmaking);
                snow.GunSpacingM = old;
                p = TrailConvertRules.Plan(snow, HeightOf(s));
                Check(p.Trails.Count == 1 && p.Trails[0].GunSpacingM == want && p.Trails[0].LightSpacingM == 0, W,
                      $"snowmaking run, guns {old} m: carries {Gun(p)} / {Light(p)}, expected {want} / 0");
            }

            // a cat track: its own base is 60 m
            foreach ((int old, int want) in new[] { (60, 0), (40, 40), (120, 120) })
            {
                OldRun track = Old(s, 900, 0, (int)RunKind.CatTrack);
                track.GunSpacingM = old;
                p = TrailConvertRules.Plan(track, HeightOf(s));
                Check(p.Trails.Count >= 1 && p.Trails.TrueForAll(t => t.GunSpacingM == want), W,
                      $"cat track, guns {old} m: carries {Gun(p)}, expected {want}");
            }

            // a network: every arm carries the run's values
            RunShape y = Syn("y-run-50-40");
            OldRun yRun = Old(y, 1200, 0, (int)RunKind.Night);
            yRun.GunSpacingM = 80;
            yRun.LightSpacingM = 60;
            p = TrailConvertRules.Plan(yRun, HeightOf(y));
            Check(p.Class == ConvertClass.Network && p.Trails.Count > 1 && p.Trails.TrueForAll(t => t.GunSpacingM == 80 && t.LightSpacingM == 60), W,
                  $"Y run: {p.Trails.Count} trail(s) ({p.Class}), every arm should carry 80 / 60");

            // a wide gun run (one wide groomed corridor, T333) carries it too; a natural blob (a bowl) carries nothing
            RunShape blob = Syn("blob-500x400");
            OldRun wide = Old(blob, 900, 0, (int)RunKind.Snowmaking);
            wide.GunSpacingM = 80;
            p = TrailConvertRules.Plan(wide, HeightOf(blob));
            Check(p.Trails.Count == 1 && p.Trails[0].GunSpacingM == 80, W, $"wide gun run: carries {Gun(p)}, expected 80");
            OldRun natural = Old(blob, 900, 0, (int)RunKind.Natural);
            natural.GunSpacingM = 80;
            natural.LightSpacingM = 40;
            p = TrailConvertRules.Plan(natural, HeightOf(blob));
            Check(p.Class == ConvertClass.Bowl && p.Trails.Count == 1 && p.Trails[0].GunSpacingM == 0 && p.Trails[0].LightSpacingM == 0, W,
                  $"natural blob: a bowl carries {Gun(p)} / {Light(p)}, expected 0 / 0");

            // the apply re-plans when a slider moved after the preview
            OldRun before = Old(s, 900, 0, (int)RunKind.Night), after = Old(s, 900, 0, (int)RunKind.Night);
            before.GunSpacingM = after.GunSpacingM = 80;
            before.LightSpacingM = 40;
            after.LightSpacingM = 60;
            Check(TrailConvertRules.SameInput(before, before) && !TrailConvertRules.SameInput(before, after), W,
                  "a light spacing change after the preview is not seen as a change (SameInput)");
        }

        private static string Gun(ConvertPlan p) => p.Trails.Count > 0 ? p.Trails[0].GunSpacingM.ToString() : "-";

        private static string Light(ConvertPlan p) => p.Trails.Count > 0 ? p.Trails[0].LightSpacingM.ToString() : "-";
    }
}
