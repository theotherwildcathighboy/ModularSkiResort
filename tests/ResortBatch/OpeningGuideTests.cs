// OG-*: the opening guide of a city without a skier so far (OpeningGuideRules).

using System;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class OpeningGuideTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            var g = new OpeningGuide();
            check(g.Now == OpeningGuide.Phase.Off, "OG-1", "the guide shows before a game is loaded");
            g.Load(closed: false, hadSkiers: false);
            check(g.Now == OpeningGuide.Phase.Steps, "OG-1", "a city without a skier has no guide");
            g.Tick(5000, hadSkiers: false);
            check(g.Now == OpeningGuide.Phase.Steps, "OG-1", "the guide ends before the first ride");
            check(g.Ride(6000) && g.Now == OpeningGuide.Phase.Rode && !g.Ride(6001), "OG-2", "the first ride counts once");
            g.Tick(6000 + OpeningGuide.RodeFrames - 1, hadSkiers: true);
            check(g.Now == OpeningGuide.Phase.Rode, "OG-2", "the first skier is news for less than a day");
            g.Tick(6000 + OpeningGuide.RodeFrames, hadSkiers: true);
            check(g.Now == OpeningGuide.Phase.Off && !g.Ride(900000), "OG-2", "the guide comes back after its end");

            g.Load(closed: false, hadSkiers: false);
            check(g.Ride(uint.MaxValue - 10), "OG-3", "no first ride near the end of the frame counter");
            g.Tick(100, hadSkiers: false);
            check(g.Now == OpeningGuide.Phase.Rode, "OG-3", "the frame counter's wrap ends the news");

            g.Load(closed: true, hadSkiers: false);
            check(g.Now == OpeningGuide.Phase.Off && !g.Ride(1), "OG-4", "a city whose guide is over sees it again");
            g.Load(closed: false, hadSkiers: true);
            check(g.Now == OpeningGuide.Phase.Off, "OG-4", "an existing city that had skiers sees the guide");
            g.Load(closed: false, hadSkiers: false);
            g.Tick(1, hadSkiers: true);
            check(g.Now == OpeningGuide.Phase.Off, "OG-4", "months with skiers but without a seen ride keep the guide");

            check(OpeningGuide.MonthHadSkiers(3, 0, 0) && OpeningGuide.MonthHadSkiers(-1, 1, 0) && OpeningGuide.MonthHadSkiers(-1, 0, 2) && !OpeningGuide.MonthHadSkiers(-1, 0, 0) &&
                  !OpeningGuide.MonthHadSkiers(0, 0, 0), "OG-5", "what a stored month says about skiers");
        }
    }
}
