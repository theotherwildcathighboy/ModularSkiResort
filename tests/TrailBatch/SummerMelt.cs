// r10 (slot 4 NOT RUN 1): does a trail melt out in summer, and does the area go off-season? Cases TB-S11a..TB-S11h:
//   TB-S11a-c  a normal game: a groomed snowmaking trail built in winter (made pack plus 2.2 m of natural snow), then July air out of the
//              gun season. The snow map keeps coming (the game's melt stood in by PackMeltM, as TB-S9 does). The trail closes, its depth
//              reaches 0, and OffSeasonRules turns the area off-season 12 game hours after the close.
//   TB-S11d    "Remove snow" (the bridge summer op): the snow map reads 0 at once; the made pack still melts out first.
//   TB-S11e-h  the slot 4 case: the snow map stops (readbacks fail) after a winter read. Within MaxSnapshotAgeFrames the trail keeps its
//              last read as Measured, as a 1.0.x run carries over. After it the row is Estimated (NaturalFresh false) and the last natural
//              snow melts at the air, so the trail closes. Before r10 it kept 2.2 m as Measured for good (slot 4: 138-336 cm for 4 hours).
// Hours print as INFO lines: the answer for the player (a normal summer, no snowmaking).

using System;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const float SummerAirAtBaseC = 20f;      // slot 4 July air at Corwen: 17-24 C
        private const float WinterNaturalM = 2.2f;       // slot 4 Corwen history: 217 cm natural snow in April
        private const float SummerBoundHours = 7f * 24f; // a game week: any summer is longer

        private static void TrailSummerTests()
        {
            float closeNormal = SummerNormal();
            SummerRemoveSnow();
            SummerStaleReads(closeNormal);
        }

        /// <summary>A Corwen-like groomed snowmaking trail after a winter: 72 h at -5 C with <paramref name="naturalM"/> of natural snow read every
        /// pass (2.2 m: the guns stop on the natural pack; 0: the guns build the made pack).</summary>
        private static TrailSnowModel WinterTrail(ref uint frame, float naturalM = WinterNaturalM)
        {
            TrailSnowModel m = SnowLine(800f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f);
            SnowRun(m, 72f, -5f, 500f, Fill(m.Count, naturalM), ref frame);
            return m;
        }

        private static TrailSnowEnv SummerEnv(uint frame, bool snapshot)
        {
            TrailSnowEnv e = SnowEnv(SummerAirAtBaseC, 500f, true, false, frame);
            e.GunSeason = false;   // July: out of the gun season
            e.SnapshotKnown = snapshot;
            e.SnapshotFrame = frame;
            return e;
        }

        private static float MaxDepth(TrailSnowModel m)
        {
            float d = 0f;
            for (int i = 0; i < m.Count; i++) d = math.max(d, m.Depth(i));
            return d;
        }

        // TB-S11a-c. Returns the hours to close.
        private static float SummerNormal()
        {
            uint frame = 1;
            TrailSnowModel m = WinterTrail(ref frame);
            bool openAtStart = m.State == RunSnowState.Open;
            float[] nat = Fill(m.Count, WinterNaturalM);
            RunSnowRules.PackParams melt = RunSnowRules.PackParams.Default;
            var season = new OffSeasonState();
            float closeH = float.NaN, bareH = float.NaN, offH = float.NaN, h = 0f;
            while (h < SummerBoundHours && (float.IsNaN(offH) || float.IsNaN(bareH)))
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                h += SnowDt;
                TrailSnowEnv e = SummerEnv(frame, true);
                for (int i = 0; i < nat.Length; i++)   // the game melts its own snow map (stand-in: the pack melt, TB-S9)
                    nat[i] = math.max(0f, nat[i] - RunSnowRules.PackMeltM(melt, nat[i], TrailSnowRules.AirAt(m, i, e), SnowDt));
                TrailSnowRules.Step(m, e, nat, null);
                if (float.IsNaN(closeH) && m.State != RunSnowState.Open) closeH = h;
                if (float.IsNaN(bareH) && MaxDepth(m) <= 0f) bareH = h;
                if (OffSeasonRules.Step(ref season, m.State != RunSnowState.Open, frame) && float.IsNaN(offH)) offH = h;
            }
            Console.WriteLine($"INFO  TB-S11 normal summer ({SummerAirAtBaseC:F0} C at the base, guns out of season): closed after {closeH:F1} game h, " +
                              $"depth 0 after {bareH:F1} h, area off-season after {offH:F1} h");
            Check(openAtStart, "TB-S11a", "the winter trail is open before the summer");
            Check(!float.IsNaN(closeH) && !float.IsNaN(bareH) && closeH <= bareH, "TB-S11b",
                $"in summer the trail closes ({closeH:F1} h) and melts to 0 ({bareH:F1} h) within a game week");
            Check(!float.IsNaN(offH) && Math.Abs(offH - closeH - OffSeasonRules.HoldToOffFrames / RunSnowRules.FramesPerGameHour) <= SnowDt + 1e-3f,
                "TB-S11c", $"the area turns off-season 12 game hours after the close ({offH:F1} h)");
            Check(TrailSnowRules.NaturalFresh(m, frame), "TB-S11c2", "with the snow map coming, the row stays Measured");
            return closeH;
        }

        // TB-S11d
        private static void SummerRemoveSnow()
        {
            uint frame = 1;
            TrailSnowModel m = WinterTrail(ref frame, 0f);   // a made pack, no natural snow under it
            float made = m.Made.Max();
            bool open = m.State == RunSnowState.Open;
            float[] zero = Fill(m.Count, 0f);
            float closeH = float.NaN, h = 0f;
            while (h < SummerBoundHours && float.IsNaN(closeH))
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                h += SnowDt;
                TrailSnowRules.Step(m, SummerEnv(frame, true), zero, null);
                if (m.State != RunSnowState.Open) closeH = h;
            }
            Console.WriteLine($"INFO  TB-S11 after Remove snow (map 0 m, made pack {made:F2} m): closed after {closeH:F1} game h");
            Check(open && made > RunSnowRules.SkiableDepthM && !float.IsNaN(closeH) && closeH > SnowDt, "TB-S11d",
                $"after Remove snow the made pack ({made:F2} m) melts out first, then the trail closes ({closeH:F1} h)");
        }

        // TB-S11e-h
        private static void SummerStaleReads(float closeNormal)
        {
            uint frame = 1;
            TrailSnowModel m = WinterTrail(ref frame);
            uint lastRead = frame;
            // One summer pass still reads the map (2.2 m), then the readbacks fail: no read from here on.
            frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
            TrailSnowRules.Step(m, SummerEnv(frame, true), Fill(m.Count, WinterNaturalM), null);
            lastRead = frame;
            bool freshInCap = true, natKeptInCap = true, sawStale = false;
            float closeH = float.NaN, h = 0f;
            while (h < SummerBoundHours && float.IsNaN(closeH))
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                h += SnowDt;
                TrailSnowRules.Step(m, SummerEnv(frame, false), null, null);
                bool fresh = TrailSnowRules.NaturalFresh(m, frame);
                if (frame - lastRead <= RunSnowRules.MaxSnapshotAgeFrames)
                {
                    freshInCap &= fresh;
                    natKeptInCap &= m.RawNatural.All(x => Math.Abs(x - WinterNaturalM) < 1e-4f);
                }
                else
                    sawStale |= !fresh && TrailSnowRules.ToRunSnow(m, fresh).Source == RunSnowSource.Estimated;
                if (m.State != RunSnowState.Open) closeH = h;
            }
            float capH = RunSnowRules.MaxSnapshotAgeFrames / RunSnowRules.FramesPerGameHour;
            Console.WriteLine($"INFO  TB-S11 slot 4 case (no snow-map read after the first summer pass): Measured for {capH:F2} game h, " +
                              $"then Estimated; closed after {closeH:F1} h (normal summer {closeNormal:F1} h)");
            Check(freshInCap && natKeptInCap, "TB-S11e", "within the age cap the last read (as fallen; r121: it settles on) is kept as Measured (the 1.0.x carry-over)");
            Check(sawStale, "TB-S11f", "after the age cap the row reads Estimated (it read Measured for good before r10)");
            Check(!float.IsNaN(closeH), "TB-S11g", $"without reads the last natural snow melts at the air and the trail closes ({closeH:F1} h)");
            Check(!float.IsNaN(closeH) && closeH <= closeNormal + capH + SnowDt + 1e-3f, "TB-S11h",
                $"no later than a normal summer plus the age cap ({closeH:F1} <= {closeNormal:F1} + {capH:F2} h)");
        }
    }
}
