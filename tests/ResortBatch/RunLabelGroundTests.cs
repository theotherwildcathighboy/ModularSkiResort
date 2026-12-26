// The ground under a run name (RunLabelGround.cs). Where-tags `labelground/...`.
// LG-1 a kept name lies as one that reads its ground every frame, on a smooth and on a rough hill, at every size, turned over or not.
// LG-2 a zoom shows no jump. LG-3 a frame reads no terrain once its sizes are known, and Clear or a new direction reads again.
// LG-4 a name follows ground that was raised or lowered under it.

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class RunLabelGroundTests
    {
        private const float MinSpan = 20f, Lift = 1.5f, Width = 900f, Height = 190f;
        public static readonly List<string> Report = new List<string>();

        /// <summary>A hill on the game's 3.5 m height cells, with bumps of <see cref="Rough"/> m on it.</summary>
        private struct Hill : ILabelGround
        {
            public const float Cell = 3.5f;
            public float Grade, Rough, Raised;
            public int[] Reads;

            public float HeightAt(float3 p)
            {
                Reads[0]++;
                float2 at = p.xz / Cell, cell = math.floor(at), f = at - cell;
                return math.lerp(math.lerp(Node(cell), Node(cell + new float2(1f, 0f)), f.x), math.lerp(Node(cell + new float2(0f, 1f)), Node(cell + 1f), f.x), f.y);
            }

            private float Node(float2 c)
            {
                float2 p = c * Cell;
                return 700f + Raised + Grade * p.x + 0.1f * p.y + 25f * math.sin(p.x / 180f) * math.cos(p.y / 140f) + Rough * (math.sin(p.x / 9f) + math.cos(p.y / 7f + p.x / 23f));
            }
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            foreach ((float grade, float rough) in new[] { (0f, 0f), (0.3f, 0f), (0.6f, 0.3f), (0.9f, 1f) })
            {
                var hill = new Hill { Grade = grade, Rough = rough, Reads = new int[1] };
                float worstY = 0f, worstTilt = 0f, worstJump = 0f, exactJump = 0f;
                for (int place = 0; place < 12; place++)
                {
                    float a = place * 0.7f;
                    float2 axis = new float2(math.cos(a), math.sin(a));
                    var center = new float3(place * 137f, 0f, place * -91f);
                    center.y = hill.HeightAt(center) + Lift;
                    var kept = new RunLabelGround();
                    kept.LieAt(ref hill, center, axis, Width, Height, 0.1f, MinSpan, Lift);   // the first look only takes the direction
                    LabelLie last = default, lastExact = default;
                    for (int i = 0; i <= 600; i++)
                    {
                        float scale = 0.03f * math.pow(20f, i / 600f);   // 27 to 540 m of text
                        float2 direction = i % 2 == 0 ? axis : -axis;
                        LabelLie got = kept.LieAt(ref hill, center, direction, Width, Height, scale, MinSpan, Lift);
                        LabelLie want = LabelLie.Read(ref hill, center, direction, 0.5f * Width * scale, 0.5f * Height * scale, MinSpan, Lift);
                        worstY = math.max(worstY, math.abs(got.Y - want.Y) / (Width * scale));
                        RunLabelRules.TextBasis(direction, got.Along, got.Across, out _, out _, out float3 n);
                        RunLabelRules.TextBasis(direction, want.Along, want.Across, out _, out _, out float3 m);
                        worstTilt = math.max(worstTilt, math.degrees(math.acos(math.min(1f, math.dot(n, m)))));
                        if (i > 0)
                        {
                            worstJump = math.max(worstJump, math.abs(got.Y - last.Y));
                            exactJump = math.max(exactJump, math.abs(want.Y - lastExact.Y));
                        }
                        last = got;
                        lastExact = want;
                    }
                }
                string hillText = $"grade {F(grade)}, bumps {F(rough)} m";
                Report.Add($"{hillText}: height off by at most {F(worstY * 100f)} % of the text's length, tilt by {F(worstTilt)} degrees; largest step of a zoom {F(worstJump)} m, read every frame {F(exactJump)} m");
                check(worstY <= 0.002f && worstTilt <= 0.1f, "labelground/LG-1", $"{hillText}: {F(worstY * 100f)} % of the length, {F(worstTilt)} degrees");
                check(worstJump <= exactJump + 0.02f, "labelground/LG-2", $"{hillText}: a zoom steps {F(worstJump)} m, read every frame {F(exactJump)} m");
            }

            var ground = new Hill { Grade = 0.4f, Rough = 0.3f, Reads = new int[1] };
            var name = new RunLabelGround();
            var at = new float3(10f, 700f, 20f);
            var east = new float2(1f, 0f);
            LabelLie Look(float2 direction, float scale) => name.LieAt(ref ground, at, direction, Width, Height, scale, MinSpan, Lift);
            Look(east, 0.2f);
            LabelLie before = Look(east, 0.2f);
            int reads = ground.Reads[0];
            for (int i = 0; i < 100; i++)
                Look(i % 3 == 0 ? -east : east, 0.2f + 0.00001f * i);
            check(ground.Reads[0] == reads, "labelground/LG-3", $"100 frames of a known size read the terrain {ground.Reads[0] - reads} times");
            ground.Raised = 5f;
            check(Look(east, 0.2f).Y == before.Y, "labelground/LG-3", "a kept name read the ground without a Clear");
            name.Clear();
            check(math.abs(Look(east, 0.2f).Y - before.Y - 5f) < 0.01f, "labelground/LG-3", "Clear does not read the new ground");
            LabelLie north = Look(new float2(0f, 1f), 0.2f), exact = LabelLie.Read(ref ground, at, new float2(0f, 1f), 0.1f * Width, 0.1f * Height, MinSpan, Lift);
            check(north.Along == exact.Along && north.Y == exact.Y, "labelground/LG-3", "a new direction does not read its own ground");

            foreach (float change in new[] { 6f, -6f, -40f })
            {
                ground.Raised = 0f;
                name.Renew(ref ground, ref at, Lift);
                Look(east, 0.2f);
                float y = Look(east, 0.2f).Y;
                ground.Raised = change;
                name.Renew(ref ground, ref at, Lift);
                float moved = Look(east, 0.2f).Y - y;
                check(math.abs(moved - change) < 0.01f, "labelground/LG-4", $"the ground moved {F(change)} m, the name {F(moved)} m");
            }
            string src = System.IO.File.ReadAllText("mod/SkiResortMod/Systems/SkiRunLabelSystem.cs");
            check(src.Contains("label.Ground.Renew(ref ground, ref label.Pos, Tuning.LiftM);"), "labelground/LG-4", "SkiRunLabelSystem does not renew the center at the new read");
        }
    }
}
