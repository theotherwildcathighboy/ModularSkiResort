// r21: the slide look's preview export (no test). With TB_AVALOOK_DIR set, writes per scene an OBJ of the ribbon draped on a host
// terrain, the terrain patch, the textures and a small JSON with the camera targets; tests/TrailBatch/avalook_render.py renders them
// (plan, lit 3/4, day and dusk). TB_AVALOOK_ONLY=1 ends the run after the export.
// The file builds against main too (without the AVALOOK symbol): that build writes the "before" set with TB_AVALOOK_TAG=before.
// Scenes: short (a 30 m slide on a 150 m groomed trail), long (a 230 m slide on a 420 m natural trail with a bend), control (the small
// controlled release, AVALOOK only) and corwen (a fall line on the real Corwen heights, only with TB_CORWEN_DIR).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private sealed class ObjPart
        {
            public string Name;
            public float3[] Pos, Nrm;
            public float2[] Uv;
            public int[] Tri;
        }

        /// <summary>True when the run ends here (TB_AVALOOK_ONLY).</summary>
        private static bool AvaLookPreview()
        {
            string dir = Environment.GetEnvironmentVariable("TB_AVALOOK_DIR");
            if (string.IsNullOrEmpty(dir))
                return false;
            string tag = Environment.GetEnvironmentVariable("TB_AVALOOK_TAG");
            if (string.IsNullOrEmpty(tag))
                tag = "after";
            Directory.CreateDirectory(dir);
            AvaTextures(dir, tag);
            // short: a 150 m x 30 m groomed trail down +z, the slide's saved span 60-90 m
            HostTerrain hill = AvaHill(160, s => s < 20f ? 0.25f : s < 34f ? math.lerp(0.25f, 0.62f, (s - 20f) / 14f) : s < 62f ? 0.62f :
                                                 s < 95f ? math.lerp(0.62f, 0.2f, (s - 62f) / 33f) : 0.12f, 20f, 7u);
            TrailShape shortTrail = TrailRules.Line(new float2(280f, 20f), new float2(280f, 170f), 30f);
            AvaScene(dir, tag, "short", hill, shortTrail, at => Seg(1f), 5u, new float2(60f, 90f), 0);
#if AVALOOK
            AvaScene(dir, tag, "control", hill, shortTrail, at => Seg(1f), 5u, new float2(60f, 78f), 1);
#endif
            // long: a 420 m x 44 m natural trail with a gentle bend, the span 70-300 m
            HostTerrain big = AvaHill(200, s => s < 30f ? 0.3f : s < 42f ? math.lerp(0.3f, 0.66f, (s - 30f) / 12f) : s < 72f ? 0.66f :
                                                s < 130f ? math.lerp(0.66f, 0.42f, (s - 72f) / 58f) : s < 290f ? math.lerp(0.42f, 0.17f, (s - 130f) / 160f) : 0.1f, 20f, 13u);
            var pts = new List<float2>();
            for (float z = 20f; z <= 440f; z += 10f)
                pts.Add(new float2(350f + 22f * math.sin((z - 20f) / 135f), z));
            var longTrail = new TrailShape(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                longTrail.Pos[i] = pts[i];
                longTrail.Width[i] = 44f + 6f * math.sin(i * 0.4f);
            }
            AvaScene(dir, tag, "long", big, longTrail, at => Seg(0.9f, groomed: false), 21u, new float2(70f, 300f), 0);
            // corwen: the steepest fall line of a window of the real map
            string cdir = Environment.GetEnvironmentVariable("TB_CORWEN_DIR");
            if (!string.IsNullOrEmpty(cdir) && File.Exists(Path.Combine(cdir, "heights-main-4m.u16")))
            {
                HostTerrain c = Corwen(Path.Combine(cdir, "heights-main-4m.u16"), new float2(-2000f, -3000f), 256);
                if (AvaFallLine(c, out TrailShape fall, out float2 span))
                    AvaScene(dir, tag, "corwen", c, fall, at => Seg(0.9f, groomed: false), 33u, span, 0);
                else
                    Console.WriteLine("INFO  avalook: no fall line with a steep window found in the Corwen window");
            }
            else
                Console.WriteLine("INFO  avalook: corwen scene skipped (set TB_CORWEN_DIR)");
            return Environment.GetEnvironmentVariable("TB_AVALOOK_ONLY") == "1";
        }

        /// <summary>A mountainside that falls toward +z by <paramref name="grade"/>(arc), arc = z - <paramref name="z0"/>, with a
        /// shallow gully along x = the middle and a little roughness.</summary>
        private static HostTerrain AvaHill(int n, Func<float, float> grade, float z0, uint seed)
        {
            var t = new HostTerrain(n);
            float texel = t.TexelM;
            var col = new float[n];
            float h = 1500f;
            for (int z = 0; z < n; z++)
            {
                col[z] = h;
                h -= grade(z * texel - z0) * texel;
            }
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    float wx = x * texel, wz = z * texel;
                    float dx = wx - 0.5f * n * texel;
                    float y = col[z] + 0.0012f * dx * dx +
                              0.5f * (2.2f * TrailRibbonRules.ValueNoise(wx / 23f, wz / 23f, seed ^ 0x11u) + 0.9f * TrailRibbonRules.ValueNoise(wx / 9f, wz / 9f, seed ^ 0x22u));
                    t.H[z * n + x] = (ushort)math.clamp(math.round(y * t.Scale.y), 0f, 65535f);
                }
            return t;
        }

        /// <summary>A fall line of the terrain window a trail could run on: through the spot whose 30 m grade is nearest 0.68 (a
        /// black run's pitch; the window's steepest spots are cliffs), from 70 m above it down 380 m, as a 36 m trail, and the
        /// debris span the hazard rules would save (the runout below the steep window down to the first 30 m under grade 0.18, 30-300 m).</summary>
        private static bool AvaFallLine(HostTerrain t, out TrailShape shape, out float2 span)
        {
            shape = null;
            span = default;
            float size = t.N * t.TexelM;
            float2 Down(float2 p)
            {
                const float e = 8f;
                float2 g = new float2(t.Sample(p + new float2(e, 0f)) - t.Sample(p - new float2(e, 0f)), t.Sample(p + new float2(0f, e)) - t.Sample(p - new float2(0f, e)));
                return math.normalizesafe(-g);
            }
            var cands = new List<float3>();   // (x, z, how far the grade is from 0.68)
            for (float z = 150f; z < size - 150f; z += 20f)
                for (float x = 150f; x < size - 150f; x += 20f)
                {
                    float2 p = new float2(x, z), d = Down(p);
                    float g = (t.Sample(p - d * 15f) - t.Sample(p + d * 15f)) / 30f;
                    if (g >= 0.5f && g <= 0.85f)
                        cands.Add(new float3(x, z, math.abs(g - 0.68f)));
                }
            cands.Sort((a, b) => a.z.CompareTo(b.z));
            List<float2> line = null;
            foreach (float3 cand in cands)
            {
                var l = new List<float2>();
                float2 q = cand.xy;
                for (int i = 0; i < 14; i++)   // 70 m up
                    q -= Down(q) * 5f;
                float top = t.Sample(q);
                for (int i = 0; i < 77 && q.x > 60f && q.y > 60f && q.x < size - 60f && q.y < size - 60f; i++)
                {
                    l.Add(q);
                    q += Down(q) * 5f;
                }
                // a whole line (385 m) that keeps falling, with a runout: 110 m of drop at least, and no cliff on it
                bool cliff = false;
                for (int i = 6; i < l.Count && !cliff; i++)
                    cliff = (t.Sample(l[i - 6]) - t.Sample(l[i])) / 30f > 0.95f;
                if (l.Count == 77 && !cliff && top - t.Sample(l[l.Count - 1]) > 110f)
                {
                    line = l;
                    break;
                }
            }
            if (line == null)
                return false;
            // every second point (10 m), smoothed once
            var pos = new List<float2>();
            for (int i = 0; i < line.Count; i += 2)
                pos.Add(i >= 2 && i + 2 < line.Count ? 0.25f * line[i - 2] + 0.5f * line[i] + 0.25f * line[i + 2] : line[i]);
            var sh = new TrailShape(pos.Count);
            for (int i = 0; i < pos.Count; i++)
            {
                sh.Pos[i] = pos[i];
                sh.Width[i] = 36f;
            }
            shape = sh;
            float[] arc = TrailRules.Arc(sh.Pos);
            float len = arc[arc.Length - 1];
            float H(float s) => t.Sample(TrailRules.PointAt(sh.Pos, arc, s));
            float steepFrom = 0f, steep = 0f;
            for (float s = 0f; s + 30f <= len; s += 5f)
            {
                float g = (H(s) - H(s + 30f)) / 30f;
                if (g > steep)
                {
                    steep = g;
                    steepFrom = s;
                }
            }
            float from = steepFrom + 30f, end = math.min(len, from + 300f);
            for (float s = from; s + 30f <= math.min(len, from + 300f); s += 5f)
                if ((H(s) - H(s + 30f)) / 30f < 0.18f)
                {
                    end = s + 30f;
                    break;
                }
            end = math.min(len - 6f, math.max(end, from + 30f));
            span = new float2(from, end);
            Console.WriteLine($"INFO  avalook corwen: fall line {len:F0} m from ({pos[0].x:F0}, {pos[0].y:F0}), steepest 30 m at {steepFrom:F0} m (grade {steep:F2}), span {from:F0}-{end:F0} m");
            return end > from + 10f;
        }

        private static void AvaTextures(string dir, string tag)
        {
            const int n = 256;
            Png(Path.Combine(dir, "tex-corduroy-albedo.png"), TrailRibbonRules.CorduroyAlbedo(n), n, n);
            Png(Path.Combine(dir, "tex-corduroy-normal.png"), TrailRibbonRules.CorduroyNormal(n), n, n);
            Png(Path.Combine(dir, "tex-packed-albedo.png"), TrailRibbonRules.PackedAlbedo(n), n, n);
            Png(Path.Combine(dir, "tex-packed-normal.png"), TrailRibbonRules.PackedNormal(n), n, n);
            Png(Path.Combine(dir, "tex-icy-albedo.png"), TrailRibbonRules.IcyAlbedo(n), n, n);
            Png(Path.Combine(dir, "tex-flat-normal.png"), TrailRibbonRules.FlatNormal(n), n, n);
            Png(Path.Combine(dir, "tex-icy-normal.png"), TrailRibbonRules.IcyNormal(n), n, n);
            const int nn = TrailRibbonRules.NaturalTextureSize;   // natural snow and the chop at their game size
            Png(Path.Combine(dir, "tex-natural-albedo.png"), TrailRibbonRules.NaturalAlbedo(nn), nn, nn);
            Png(Path.Combine(dir, "tex-natural-normal.png"), TrailRibbonRules.NaturalNormal(nn), nn, nn);
            Png(Path.Combine(dir, "tex-chop-normal.png"), TrailRibbonRules.PackedNormal(nn), nn, nn);
#if AVALOOK
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int b = AvalancheLookRules.BlockTextureSize;
            Png(Path.Combine(dir, "tex-scour-albedo.png"), AvalancheLookRules.ScourAlbedo(n), n, n);
            Png(Path.Combine(dir, "tex-scour-normal.png"), AvalancheLookRules.ScourNormal(n), n, n);
            byte[] ba = AvalancheLookRules.BlockAlbedo(b, false), bd = AvalancheLookRules.BlockAlbedo(b, true), bn = AvalancheLookRules.BlockNormal(b);
            double ms = sw.Elapsed.TotalMilliseconds;
            Png(Path.Combine(dir, "tex-blocks-albedo.png"), ba, b, b);
            Png(Path.Combine(dir, "tex-blocks-dirty-albedo.png"), bd, b, b);
            Png(Path.Combine(dir, "tex-blocks-normal.png"), bn, b, b);
            Console.WriteLine($"INFO  avalook textures: scour 2 x {n} px, blocks 3 x {b} px; pixels of the five in about {ms:F0} ms on this host (one thread)");
#else
            Png(Path.Combine(dir, "tex-debris-albedo.png"), TrailRibbonRules.DebrisAlbedo(n), n, n);
            Png(Path.Combine(dir, "tex-debris-normal.png"), TrailRibbonRules.DebrisNormal(n), n, n);
#endif
        }

        private static void AvaScene(string dir, string tag, string name, HostTerrain ter, TrailShape shape, Func<float, RibbonSegment> seg, uint seed,
                                     float2 span, int kind)
        {
            var parts = new List<ObjPart>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
#if AVALOOK
            SlideLook look = SlideLook.Of(span.x, span.y, (byte)kind);
            look.Dirty = name == "corwen";
            RibbonPlan p = TrailRibbonRules.Lay(shape, seg, null, seed, look);
#else
            RibbonPlan p = TrailRibbonRules.Lay(shape, seg, null, seed, span);
#endif
            double layMs = sw.Elapsed.TotalMilliseconds;
            // the ribbon: draped as the game drapes it (vertical lift, the sag raise, the terrain's world normal)
            int n = p.Xz.Length;
            var pos = new float3[n];
            var nrm = new float3[n];
            var y = new float[n];
            for (int i = 0; i < n; i++)
            {
                y[i] = ter.Sample(p.Xz[i], out float3 hn) + p.Lift[i];
                nrm[i] = TrailRibbonRules.WorldNormal(hn, ter.Scale);
            }
            var hh = new HostHeight { T = ter };
            float[] raise = TrailRibbonRules.SagRaise(p, TrailRibbonRules.TopTriangles(p), y, ref hh);
            for (int i = 0; i < n; i++)
                pos[i] = new float3(p.Xz[i].x, y[i] + raise[i], p.Xz[i].y);
            float2 fwd = p.Xz[p.Cols] - p.Xz[0], right = p.Xz[p.Cols - 1] - p.Xz[0];
            int[][] tris = TrailRibbonRules.Triangles(p, !TrailRibbonRules.UpWinding(fwd, right));
            string[] surf = { "groomed", "packed", "icy", "slide" };
            int ribbonTris = 0;
            for (int s = 0; s < tris.Length; s++)
            {
                ribbonTris += tris[s].Length / 3;
                if (tris[s].Length > 0)
                    parts.Add(new ObjPart { Name = "ribbon_" + surf[s], Pos = pos, Nrm = nrm, Uv = p.Uv, Tri = tris[s] });
            }
            string relief = "none";
#if AVALOOK
            sw.Restart();
            ReliefPlan curb = AvalancheLookRules.Curb(shape, look, seed);
            ReliefPlan pile = AvalancheLookRules.Pile(shape, look, seed, 0), pile1 = AvalancheLookRules.Pile(shape, look, seed, 1);
            double reliefMs = sw.Elapsed.TotalMilliseconds;
            AvaRelief(parts, "curb", curb, ter, new[] { seg(look.CrownM).Groomed ? "curb_slab_groomed" : "curb_slab_packed", "curb_face", null });
            AvaRelief(parts, "pile", pile, ter, new[] { null, null, look.Dirty ? "pile_blocks_dirty" : "pile_blocks" });
            var lod1 = new List<ObjPart>();
            AvaRelief(lod1, "pile", pile1, ter, new[] { null, null, look.Dirty ? "pile_blocks_dirty" : "pile_blocks" });
            AvaObj(Path.Combine(dir, $"{name}-{tag}-pile-lod1.obj"), lod1);
            relief = $"curb {curb.Vertices} vertices / {curb.Triangles} triangles; pile LOD 0 {pile.Vertices} / {pile.Triangles} (cell {pile.CellM:F2} m, top {pile.TopM:F2} m), " +
                     $"LOD 1 {pile1.Vertices} / {pile1.Triangles} (cell {pile1.CellM:F2} m); relief layout {reliefMs:F1} ms";
#endif
            AvaObj(Path.Combine(dir, $"{name}-{tag}.obj"), parts);
            AvaTerrain(dir, name, ter, p.Xz);
            // the camera targets along the spine
            float[] arc = TrailRules.Arc(shape.Pos);
#if AVALOOK
            float crown = look.CrownM;
#else
            float crown = math.max(4f, span.x - 30f);
#endif
            float deposit = math.min(math.clamp(0.45f * (span.y - span.x), 22f, 110f), 0.75f * (span.y - span.x));
            float head = span.y - deposit;
            string P(float s)
            {
                float2 q = TrailRules.PointAt(shape.Pos, arc, s);
                return string.Format(CultureInfo.InvariantCulture, "[{0:F2}, {1:F2}, {2:F2}]", q.x, ter.Sample(q), q.y);
            }
            float2 d0 = TrailRules.PointAt(shape.Pos, arc, crown), d1 = TrailRules.PointAt(shape.Pos, arc, span.y);
            float2 down = math.normalizesafe(d1 - d0, new float2(0f, 1f));
            float halfW = 0f;
            for (int i = 0; i < shape.Count; i++)
                halfW = math.max(halfW, 0.5f * shape.Width[i]);
            var js = new StringBuilder();
            js.Append("{\n");
            js.Append($"  \"name\": \"{name}\", \"tag\": \"{tag}\", \"kind\": {kind},\n");
            js.Append(string.Format(CultureInfo.InvariantCulture, "  \"spanFrom\": {0:F1}, \"spanTo\": {1:F1}, \"crownAt\": {2:F1}, \"headAt\": {3:F1}, \"halfWidth\": {4:F1},\n", span.x, span.y, crown, head, halfW));
            js.Append(string.Format(CultureInfo.InvariantCulture, "  \"down\": [{0:F4}, {1:F4}],\n", down.x, down.y));
            js.Append($"  \"crown\": {P(crown)}, \"start\": {P(0.5f * (crown + span.x))}, \"track\": {P(0.5f * (span.x + head))},\n");
            js.Append($"  \"deposit\": {P(0.5f * (head + span.y))}, \"toe\": {P(span.y)}, \"middle\": {P(0.5f * (crown + span.y))}\n");
            js.Append("}\n");
            File.WriteAllText(Path.Combine(dir, $"{name}-{tag}.json"), js.ToString());
            Console.WriteLine($"INFO  avalook {name} ({tag}): span {span.x:F0}-{span.y:F0} m, ribbon {p.Rows} x {p.Cols} grid, {n} vertices, {ribbonTris} triangles, lay {layMs:F1} ms; " +
                              $"relief: {relief}");
        }

        /// <summary>The terrain patch of a scene: everything within 80 m of <paramref name="over"/> (once per scene: both builds write the same one).</summary>
        private static void AvaTerrain(string dir, string name, HostTerrain ter, float2[] over)
        {
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float2 q in over)
            {
                lo = math.min(lo, q);
                hi = math.max(hi, q);
            }
            lo -= 80f;
            hi += 80f;
            const float step = 1.75f;
            int gx = (int)math.ceil((hi.x - lo.x) / step) + 1, gz = (int)math.ceil((hi.y - lo.y) / step) + 1;
            var tp = new float3[gx * gz];
            var tn = new float3[gx * gz];
            var tu = new float2[gx * gz];
            for (int z = 0; z < gz; z++)
                for (int x = 0; x < gx; x++)
                {
                    float2 q = lo + new float2(x, z) * step;
                    float h = ter.Sample(q, out float3 hn);
                    tp[z * gx + x] = new float3(q.x, h, q.y);
                    tn[z * gx + x] = TrailRibbonRules.WorldNormal(hn, ter.Scale);
                    tu[z * gx + x] = q / 8f;
                }
            var tt = new List<int>();
            for (int z = 0; z + 1 < gz; z++)
                for (int x = 0; x + 1 < gx; x++)
                {
                    int a = z * gx + x, b = a + 1, e = a + gx, f = e + 1;
                    tt.Add(a); tt.Add(e); tt.Add(b);
                    tt.Add(b); tt.Add(e); tt.Add(f);
                }
            AvaObj(Path.Combine(dir, $"{name}-terrain.obj"), new List<ObjPart> { new ObjPart { Name = "terrain", Pos = tp, Nrm = tn, Uv = tu, Tri = tt.ToArray() } });
        }

#if AVALOOK
        private static void AvaRelief(List<ObjPart> parts, string name, ReliefPlan r, HostTerrain ter, string[] surfaces)
        {
            int n = r.Vertices;
            if (n == 0)
                return;
            var pos = new float3[n];
            var nrm = new float3[n];
            var hh = new HostHeight { T = ter };
            for (int i = 0; i < n; i++)
            {
                // as the game's drape job: the terrain once, at the vertex's anchor (a block stands on the ground's plane at its center)
                float h = ter.Sample(r.Anchor[i], out float3 hn);
                if (r.GroundChordM > 0f && r.Lift[i] >= r.ChordFromM)
                    h = AvalancheLookRules.PileGround(ref hh, r.Anchor[i], r.GroundChordM);
                float3 wn = TrailRibbonRules.WorldNormal(hn, ter.Scale);
                pos[i] = new float3(r.Xz[i].x, AvalancheLookRules.DrapedHeight(h, wn, r.Xz[i] - r.Anchor[i], r.Lift[i]), r.Xz[i].y);
                nrm[i] = AvalancheLookRules.DrapedNormal(wn, r.Rel[i]);
            }
            for (int s = 0; s < surfaces.Length; s++)
                if (surfaces[s] != null && r.Tri[s].Length > 0)
                    parts.Add(new ObjPart { Name = surfaces[s], Pos = pos, Nrm = nrm, Uv = r.Uv, Tri = r.Tri[s] });
        }
#endif

        /// <summary>A Wavefront OBJ: one object per part (its material = its name), only the vertices a part uses, y up.</summary>
        private static void AvaObj(string path, List<ObjPart> parts)
        {
            var sb = new StringBuilder(1 << 20);
            int baseIndex = 1;
            foreach (ObjPart part in parts)
            {
                var map = new Dictionary<int, int>();
                var order = new List<int>();
                foreach (int i in part.Tri)
                    if (!map.ContainsKey(i))
                    {
                        map[i] = order.Count;
                        order.Add(i);
                    }
                sb.Append("o ").Append(part.Name).Append('\n');
                foreach (int i in order)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "v {0:F4} {1:F4} {2:F4}\n", part.Pos[i].x, part.Pos[i].y, part.Pos[i].z);
                foreach (int i in order)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "vt {0:F5} {1:F5}\n", part.Uv[i].x, part.Uv[i].y);
                foreach (int i in order)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "vn {0:F4} {1:F4} {2:F4}\n", part.Nrm[i].x, part.Nrm[i].y, part.Nrm[i].z);
                sb.Append("usemtl ").Append(part.Name).Append('\n');
                for (int t = 0; t + 2 < part.Tri.Length; t += 3)
                {
                    int a = baseIndex + map[part.Tri[t]], b = baseIndex + map[part.Tri[t + 1]], c = baseIndex + map[part.Tri[t + 2]];
                    sb.Append("f ").Append(a).Append('/').Append(a).Append('/').Append(a).Append(' ')
                      .Append(b).Append('/').Append(b).Append('/').Append(b).Append(' ')
                      .Append(c).Append('/').Append(c).Append('/').Append(c).Append('\n');
                }
                baseIndex += order.Count;
            }
            File.WriteAllText(path, sb.ToString());
        }
    }
}
