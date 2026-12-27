// The pump houses' queue (SnowCapacityRules), alone and on the snow model.
//   TB-PU1  the capacity by cold: 3 ha a pump at freezing, 6 at -4 C, 9 from -8 C on; NaN reads the least
//   TB-PU2  the queue: under the bar first, green, cat track, blue, black, double black, lift-served, smaller first; any input order alike
//   TB-PU3  the shares: fed from the front, one trail in part, the rest waits; no pumps feed nothing; more pumps or more cold never less
//   TB-PU4  the coverage colors, placing and selecting
//   TB-PU5  a cold spell on 12 ha of gun trails: one pump opens them one after another, the queue moves on, every trail opens in the end;
//           without a pump none does

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static PumpTrail Pt(int id, float ha, byte band, bool under = true, bool cat = false, bool lift = true) => new PumpTrail
        {
            Id = id, AreaM2 = ha * 10000f, WantM2 = ha * 10000f, UnderBar = under, Band = band, CatTrack = cat, Lift = lift, Grade = 0.2f, Start = new float2(id * 10f, 0f),
        };

        private static void PumpCapacityTests()
        {
            float C(float t) => SnowCapacityRules.CapacityM2(1, t) / 10000f;
            Check(Near(C(0f), 3f, 1e-3f) && Near(C(-4f), 6f, 1e-3f) && Near(C(-8f), 9f, 1e-3f) && Near(C(-25f), 9f, 1e-3f) && Near(C(5f), 3f, 1e-3f) &&
                  Near(C(float.NaN), 3f, 1e-3f) && SnowCapacityRules.CapacityM2(-1, -4f) == 0f && Near(SnowCapacityRules.CapacityM2(4, -4f), 240000f, 1f), "TB-PU1",
                $"a pump feeds {C(0f):F0} ha at freezing, {C(-4f):F0} at -4 C, {C(-8f):F0} from -8 C on");

            var q = new List<PumpTrail>
            {
                Pt(1, 2f, 1, under: false), Pt(2, 2f, 4), Pt(3, 2f, 2), Pt(4, 3f, 1), Pt(5, 1f, 1, lift: false), Pt(6, 2f, 3), Pt(7, 1f, 0, cat: true), Pt(8, 2f, 1),
            };
            int[] want = { 8, 4, 5, 7, 3, 6, 2, 1 };
            var rnd = new System.Random(5);
            bool same = true;
            for (int round = 0; round < 10; round++)
            {
                List<PumpTrail> mixed = q.OrderBy(_ => rnd.Next()).ToList();
                same &= SnowCapacityRules.QueueOf(mixed).Select(i => mixed[i].Id).SequenceEqual(want);
            }
            Check(same, "TB-PU2", $"the queue reads {string.Join(" ", want)} from any input order");

            var share = new float[q.Count];
            float Of(int id) => share[q.FindIndex(t => t.Id == id)];
            float fed = SnowCapacityRules.Assign(q, SnowCapacityRules.CapacityM2(1, -4f), share);
            bool front = Of(8) == 1f && Of(4) == 1f && Of(5) == 1f && Of(7) == 0f && Of(1) == 0f;
            float fedCold = SnowCapacityRules.Assign(q, SnowCapacityRules.CapacityM2(1, -5f), share);
            bool part = Of(7) > 0f && Of(7) <= 1f && fedCold > fed;
            bool none = SnowCapacityRules.Assign(q, 0f, share) == 0f && share.All(s => s == 0f), rising = true;
            float last = 0f;
            for (int p = 0; p <= 5; p++)
            {
                float f = SnowCapacityRules.Assign(q, SnowCapacityRules.CapacityM2(p, -4f), share);
                rising &= f >= last;
                last = f;
            }
            Check(front && part && none && rising && Near(fed, 60000f, 1f) && Near(last, 150000f, 1f), "TB-PU3",
                $"one pump feeds {fed / 1e4f:F0} ha from the front of the queue, {fedCold / 1e4f:F1} when colder; none feeds nothing");

            // TB-PU6, the player's order: a moved trail keeps its place, trails under the bar still go first, a new trail goes to the end;
            // one place at a time, not past the ends; the places in the line of the trails that wait
            var line = new List<PumpTrail> { Pt(1, 2f, 1, under: false), Pt(2, 2f, 4, under: false), Pt(3, 2f, 2), Pt(4, 2f, 3, under: false) };
            int[] Ids(int[] at) => at.Select(i => line[i].Id).ToArray();
            void Rank(int[] order)
            {
                for (int k = 0; k < order.Length; k++)
                {
                    PumpTrail t = line[order[k]];
                    t.Rank = k + 1;
                    line[order[k]] = t;
                }
            }
            int[] seen = SnowCapacityRules.OrderOf(line);
            bool byDefault = Ids(seen).SequenceEqual(new[] { 1, 3, 4, 2 });
            bool moved = SnowCapacityRules.Move(seen, 1, -1) && Ids(seen).SequenceEqual(new[] { 1, 3, 2, 4 });
            bool ends = !SnowCapacityRules.Move(seen, 0, -1) && !SnowCapacityRules.Move(seen, 0, SnowCapacityRules.ToFront) && !SnowCapacityRules.Move(seen, 3, 1) && !SnowCapacityRules.Move(seen, 9, -1) && Ids(seen).SequenceEqual(new[] { 1, 3, 2, 4 });
            int[] front = { 0, 1, 2, 3 };
            bool first = SnowCapacityRules.Move(front, 2, SnowCapacityRules.ToFront) && front.SequenceEqual(new[] { 2, 0, 1, 3 });
            Rank(seen);
            bool kept = Ids(SnowCapacityRules.OrderOf(line)).SequenceEqual(new[] { 1, 3, 2, 4 });
            bool barFirst = Ids(SnowCapacityRules.QueueOf(line)).SequenceEqual(new[] { 3, 1, 2, 4 });
            line.Add(Pt(5, 1f, 1, under: false));
            bool newLast = Ids(SnowCapacityRules.OrderOf(line)).SequenceEqual(new[] { 1, 3, 2, 4, 5 });
            var got = new float[5];
            var place = new int[5];
            SnowCapacityRules.Assign(line, 30000f, got);   // trail 3 whole, half of trail 1
            SnowCapacityRules.Waiting(line, got, place);
            bool waits = place.SequenceEqual(new[] { 0, 1, 0, 2, 3 });
            Check(byDefault && moved && first && ends && kept && barFirst && newLast && waits, "TB-PU6",
                $"default {byDefault}, moved {moved}, to the front {first}, ends {ends}, kept {kept}, under the bar first {barFirst}, new last {newLast}, waiting {string.Join(" ", place)}");

            CoverageLook[] look = SnowCapacityRules.Look(q, 1, 0);
            CoverageLook L(int id) => look[q.FindIndex(t => t.Id == id)];
            bool placing = L(8) == CoverageLook.Covered && L(1) == CoverageLook.Covered && L(4) == CoverageLook.Covered && L(5) == CoverageLook.ByFirst && L(3) == CoverageLook.ByFirst && L(2) == CoverageLook.ByAll;
            look = SnowCapacityRules.Look(q, 4, 4);
            bool full = look.All(l => l == CoverageLook.Covered || l == CoverageLook.Not);
            look = SnowCapacityRules.Look(q, 0, 0);
            Check(placing && full && look.All(l => l != CoverageLook.Covered) && look.Any(l => l == CoverageLook.ByFirst) && SnowCapacityRules.Look(null, 0, 0).Length == 0, "TB-PU4",
                "the colors follow the queue at -4 C; a full house adds nothing");

            foreach (int pumps in new[] { 0, 1, 4 })
            {
                TrailSnowModel[] m = Enumerable.Range(0, 4).Select(_ => SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f)).ToArray();
                var opened = new float[4];
                var pt = new PumpTrail[4];
                var s = new float[4];
                float fedMost = 0f;
                uint frame = 1;
                for (int k = 0; k * SnowDt < 48f; k++)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        pt[i] = Pt(i + 1, 3f, (byte)(i + 1), !(m[i].OpenShare >= RunSnowRules.OpenAtShare));
                        pt[i].WantM2 = m[i].WantAreaM2;
                    }
                    fedMost = math.max(fedMost, SnowCapacityRules.Assign(pt, SnowCapacityRules.CapacityM2(pumps, -4f), s));
                    frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                    for (int i = 0; i < 4; i++)
                    {
                        m[i].GunShare = s[i];
                        TrailSnowEnv e = SnowEnv(-4f, 950f, false, true, frame);
                        e.Seasons = e.OpenSeason = true;
                        TrailSnowRules.Step(m[i], e, Fill(m[i].Count, 0f), null);
                        if (opened[i] == 0f && m[i].OpenShare >= RunSnowRules.OpenAtShare)
                            opened[i] = (k + 1) * SnowDt;
                    }
                }
                Console.WriteLine($"INFO  TB-PU5 {pumps} pump(s), four trails of 3 ha at -4 C: at the bar after {string.Join(", ", opened.Select(x => x.ToString("F1")))} h (0 = never)");
                string t = string.Join(" ", opened.Select(x => x > 0f ? $"{x:F1} h" : "never"));
                if (pumps == 0)
                    Check(m.All(x => x.Made.Max() == 0f), "TB-PU5a", "no pump: no made snow anywhere");
                else if (pumps == 1)
                    Check(opened.All(x => x > 0f) && opened[0] < opened[2] && opened[1] < opened[3] && fedMost <= 60001f, "TB-PU5b",
                        $"one pump on 12 ha at -4 C reaches the bar after {t}; at most {fedMost / 1e4f:F1} ha at once");
                else
                    Check(opened.All(x => x > 0f) && opened.Max() - opened.Min() < 0.5f, "TB-PU5c", $"four pumps feed all at once: {t}");
            }
        }
    }
}
