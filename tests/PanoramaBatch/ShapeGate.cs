// ShapeGate.cs - PB-shape: a building that is no house does not paint as one. The kinds as a table (what the game's prefab data says, the
// bounds, what the map makes of it), then a row of wind turbines among houses on the scene's slope: small slim shapes, the houses next to
// them stay as they are, and the port paints the host's bytes. The same row taken for houses, as the size check's own proof, is far too big.

using System;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class ShapeGate
    {
        private static float[] Flat(float3[] a) => a.SelectMany(c => new[] { c.x, c.y, c.z }).ToArray();

        private const string W = "PB-shape";
        private const float RotorM = 130f, TallM = 170f;

        public static void Run(string sceneDir, Action<bool, string, string> check, Action<string> info, string picture = null)
        {
            var table = new (string Name, int Traits, float W, float D, float H, int Want)[]
            {
                ("wind turbine", PanoramaShapes.Wind | PanoramaShapes.Works, RotorM, RotorM, TallM, PanoramaShapes.Turbine),
                ("small wind turbine", PanoramaShapes.Wind | PanoramaShapes.Works, 8f, 8f, 18f, PanoramaShapes.Turbine),
                ("water tower", PanoramaShapes.Tower | PanoramaShapes.Works, 18f, 18f, 35f, PanoramaShapes.Tank),
                ("radio mast", PanoramaShapes.Antenna, 14f, 14f, 60f, PanoramaShapes.Mast),
                ("satellite dish", PanoramaShapes.Antenna, 40f, 40f, 30f, PanoramaShapes.None),
                ("server hall", PanoramaShapes.Antenna | PanoramaShapes.Room, 60f, 40f, 15f, PanoramaShapes.House),
                ("oil pump", PanoramaShapes.Works, 12f, 6f, 10f, PanoramaShapes.None),
                ("solar field", PanoramaShapes.Works, 200f, 160f, 5f, PanoramaShapes.None),
                ("power plant", PanoramaShapes.Works | PanoramaShapes.Room, 120f, 90f, 80f, PanoramaShapes.None),
                ("area placeholder", PanoramaShapes.Placeholder, 24f, 24f, 6f, PanoramaShapes.None),
                ("statue", PanoramaShapes.Grounds, 8f, 8f, 9f, PanoramaShapes.None),
                ("park with a cafe", PanoramaShapes.Grounds | PanoramaShapes.Room, 24f, 20f, 6f, PanoramaShapes.House),
                ("cemetery", 0, 96f, 80f, 7f, PanoramaShapes.None),
                ("airport", 0, 520f, 380f, 60f, PanoramaShapes.None),
                ("cabin", 0, 12f, 10f, 8f, PanoramaShapes.House),
                ("big hotel", 0, 90f, 60f, 45f, PanoramaShapes.House),
                ("factory hall", 0, 60f, 48f, 12f, PanoramaShapes.House),
            };
            var wrong = table.Where(t => PanoramaShapes.Of(t.Traits, t.W, t.D, t.H) != t.Want).Select(t => t.Name).ToList();
            check(wrong.Count == 0, W, $"{table.Length} kinds of building are painted as what they are ({string.Join(", ", wrong)})");

            // six turbines 100 m apart beside a lift, houses between them
            Scene Make(int turbines, int shape)
            {
                Scene s = Scene.Load(sceneDir);
                s.Trees.Clear();   // a tree felled for a building gives every tree after it another shape
                LiftIn l = s.Lifts.OrderByDescending(q => math.distance(q.Base, q.Top)).First();
                float2 u = math.normalizesafe(l.Top - l.Base), n = new float2(-u.y, u.x), at = math.lerp(l.Base, l.Top, 0.4f) + 90f * n;
                for (int i = 0; i < 6; i++)
                    s.Buildings.Add(new BuildingIn { Name = "House", Kind = "hut", X = (at + u * (100f * i + 50f)).x, Z = (at + u * (100f * i + 50f)).y, W = 12f, D = 10f, H = 8f });
                for (int i = 0; i < turbines; i++)
                {
                    float w = RotorM, d = RotorM, h = TallM;
                    PanoramaShapes.Size(shape, ref w, ref d, ref h);
                    float2 p = at + u * 100f * i;
                    s.Buildings.Add(new BuildingIn { Name = "Turbine", Kind = "hut", X = p.x, Z = p.y, W = w, D = d, H = h, Shape = shape });
                }
                return s;
            }
            Scene none = Make(0, 0), right = Make(6, PanoramaShapes.Turbine), wrongly = Make(6, PanoramaShapes.House);
            float az = Poster.GameAzimuth(none);
            float3[] Paint(Scene s, out PanoramaState st)
            {
                var wk = Parity.Work(s);
                ExportBench.Paint(ref wk, az, 900, 700, 1, out st);
                var a = new float3[wk.Img.Count];
                for (int i = 0; i < a.Length; i++)
                    a[i] = wk.Img.Get(i);
                if (picture != null && ReferenceEquals(s, right))
                    File.WriteAllBytes(picture, Png.EncodeRgb(Renderer.ToRgb(Flat(a)), 900, 700));
                return a;
            }
            float3[] plain = Paint(none, out PanoramaState v), small = Paint(right, out PanoramaState v1), big = Paint(wrongly, out _);
            int Changed(float3[] a) => Enumerable.Range(0, a.Length).Count(i => math.cmax(math.abs(a[i] - plain[i])) > 10f);
            int few = Changed(small), many = Changed(big);
            // a mast and three blades: half the square of the painted height is plenty. In a far view they are lines at their least width,
            // 2.5 heights long together and about 3 px wide with their soft edges.
            float tall = PanoramaShapes.TurbineM * PanoramaRules.HeightShareOfScale * v1.V.Scale, room = 6f * math.max(0.5f * tall * tall, 7.5f * tall);
            info($"{W} six turbines change {few} px (at most {room:0}); taken for houses they change {many} px");
            if (tall < 0.9f * PanoramaShapes.TurbineReadsPx)
                check(few == 0, W, $"a turbine too short to read ({tall:F0} px) is left out ({few} px changed)");
            else
                check(few > 30 && few <= room && few * 5 < many, W, $"turbines are small slim shapes beside the houses ({few} px, at most {room:0})");
            check(many > room, W, $"the size check catches a turbine painted as a house ({many} px)");
            Prepared prep = Prepared.Of(right);
            int diff = Parity.Compare(prep, right, v.AzDeg, 320, 320, out int maxDiff, out string where);
            check(diff == 0, W, $"the port paints the host's bytes with turbines ({diff} differ, worst {maxDiff}; {where})");
        }
    }
}
