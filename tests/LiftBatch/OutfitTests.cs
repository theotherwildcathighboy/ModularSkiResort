// The winter outfits of our skiers: SkiOutfitRules. Where-tags `outfits/OF135-*`.
// - OF135-CLASS   the classifier on hand-made characters: skirts, dresses, shorts, sandals, heels, swimwear and a bra mesh are rejected;
//                 a warm top needs a winter piece, a jacket (no suit jacket), a coat; long legs need trousers, pants, jeans, leggings;
//                 an underwear overlay under trousers never rejects, a bare-legs overlay with no legs mesh does; the weights 1 / 2 / 4.
// - OF135-PICK    the mirror of MeshGroupSystem.SetMeshGroupsJob: one stream from max(1, seed ^ kMeshGroup) after two NextUInt, one
//                 NextInt(size) per matching block in buffer order, nothing for a block that does not match; a size of 0 is malformed.
// - OF135-TARGET  the target block is the first matching block that requires Cold (a Warm block ahead of it draws nothing).
// - OF135-DRESS   Decide: a warm pick with Cold is Kept, without Cold ColdOnly, a cold-weather skirt is Reseeded onto a warm character;
//                 the new seed gives that character (CharacterOf), deciding again is Kept (idempotent), the same hash gives the same seed.
// - OF135-WEIGHT  ChooseWarm follows the weights over many hashes and never names a character that is not warm.
// - OF135-POOL    the vanilla Cold sets of game 1.6.0 (tests/LiftBatch/data/outfits-cold-1.6.0.json): the warm pool of every age x
//                 gender (reported), at least MinPool each; every warm character has a seed; 2,000 dressed citizens per pool all wear warm.
// - OF135-SRC     the wiring: Board dresses before its seat set, the adoptions queue or dress, the season gate, the tables at load, the
//                 bridge op; no mod file writes MeshGroup (outfit = seed + Cold).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class OutfitTests
    {
        public static readonly List<string> Report = new List<string>();
        private const int MinPool = 10;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Classify(check);
            Pick(check);
            Target(check);
            Dress(check);
            Weights(check);
            Pools(check);
            Sources(check);
        }

        private static SkiOutfitRules.Part P(string name, int bp) => new SkiOutfitRules.Part(name, bp);

        private static SkiOutfitRules.Verdict V(SkiOutfitRules.Part[] m, params string[] overlays) => SkiOutfitRules.Classify(m, overlays, out _);

        private const int T = SkiOutfitRules.Torso, L = SkiOutfitRules.Legs, F = SkiOutfitRules.Feet, H = SkiOutfitRules.Head;

        private static void Classify(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-CLASS";
            var body = P("Female_body Mesh", 0);
            var warm = new[] { body, P("Female_WinterJacket01 Mesh", T), P("Female_WinterTrousers01 Mesh", L), P("Female_WinterBoots01 Mesh", F) };
            check(V(warm, "Female_Undies01 Overlay", "Female_Stockings01 Overlay") == SkiOutfitRules.Verdict.Warm, W,
                  "a winter jacket over winter trousers is not warm (an underwear overlay under trousers must not reject)");
            var skirt = new[] { body, P("Female_WinterJacket02 Mesh", T), P("Female_Skirt03 Mesh", L), P("Female_WinterBoots01 Mesh", F) };
            check(V(skirt, "Female_Stockings01 Overlay") == SkiOutfitRules.Verdict.Rejected, W, "a skirt over stockings is not rejected");
            foreach (string bad in new[] { "Female_Dress02 Mesh", "Female_SummerDress01 Mesh", "Male_CargoShorts01 Mesh", "Female_Sandals01 Mesh",
                                           "Female_HighHeels01 Mesh", "Female_Miniskirt01 Mesh", "Female_Jumpsuit01 Mesh", "Female_Bra01 Mesh" })
            {
                var m = new[] { body, P("Female_WinterJacket01 Mesh", T), P("Female_StretchJeans01 Mesh", L), P(bad, F) };
                check(V(m) == SkiOutfitRules.Verdict.Rejected, W, bad + " is not rejected");
            }
            check(V(new[] { body, P("Female_Bracelet01 Mesh", 0), P("Female_WinterJacket01 Mesh", T), P("Female_StretchJeans01 Mesh", L) }) ==
                  SkiOutfitRules.Verdict.Warm, W, "a bracelet reads as a bra");
            check(V(new[] { body, P("Male_Tshirt01 Mesh", T), P("Male_StretchJeans01 Mesh", L) }) == SkiOutfitRules.Verdict.NoWarmTorso, W,
                  "a t-shirt counts as a warm top");
            check(V(new[] { body, P("Male_Hoodie01 Mesh", T), P("Male_StretchPants01 Mesh", L) }) == SkiOutfitRules.Verdict.NoWarmTorso, W,
                  "a plain hoodie counts as a warm top (only the winter hoodie does)");
            check(V(new[] { body, P("Male_SuitJacket01 Mesh", T), P("Male_SuitPants01 Mesh", L) }) == SkiOutfitRules.Verdict.NoWarmTorso, W,
                  "a suit jacket counts as a warm top");
            check(V(new[] { body, P("Male_WinterVest01 Mesh", T), P("Male_SuitShirt01 Mesh", T), P("Male_SuitPants01 Mesh", L) }) ==
                  SkiOutfitRules.Verdict.Warm, W, "a winter vest over a shirt with long pants is not warm");
            check(V(new[] { body, P("Male_LeatherJacket01 Mesh", T), P("Male_StretchJeans01 Mesh", L) }) == SkiOutfitRules.Verdict.Warm, W,
                  "a leather jacket with jeans is not warm");
            check(V(new[] { body, P("Female_WinterJacket01 Mesh", T), P("Female_Something01 Mesh", L) }) == SkiOutfitRules.Verdict.NoLongLegs, W,
                  "an unknown legs mesh counts as long legs");
            // the name alone is not enough: the winter piece must be a torso mesh, the long piece a legs mesh
            check(V(new[] { body, P("Female_WinterBoots01 Mesh", F), P("Female_Tshirt01 Mesh", T), P("Female_LoosePants01 Mesh", L) }) ==
                  SkiOutfitRules.Verdict.NoWarmTorso, W, "winter boots make a warm top");
            // no legs mesh: the overlays are what shows
            check(V(new[] { body, P("Female_WinterJacket01 Mesh", T) }, "Female_Leggings01 Overlay") == SkiOutfitRules.Verdict.Warm, W,
                  "leggings with no legs mesh are not long legs");
            check(V(new[] { body, P("Female_WinterJacket01 Mesh", T) }, "Female_Stockings01 Overlay") == SkiOutfitRules.Verdict.Rejected, W,
                  "bare stockings with no legs mesh are not rejected");
            check(V(new[] { body, P("Male_WinterJacket01 Mesh", T) }, "Male_SwimWear01 Overlay") == SkiOutfitRules.Verdict.Rejected, W,
                  "swimwear with no legs mesh is not rejected");
            check(V(new[] { body, P("Female_WinterJacket01 Mesh", T) }) == SkiOutfitRules.Verdict.NoLongLegs, W, "no legs at all counts as long legs");
            // weights
            check(SkiOutfitRules.Weight(new[] { body, P("Female_WinterJacket01 Mesh", T), P("Female_StretchJeans01 Mesh", L), P("Female_Shoes01 Mesh", F) }) == 1, W,
                  "a warm look without boots or hat does not weigh 1");
            check(SkiOutfitRules.Weight(warm) == 2, W, "winter boots do not weigh 2");
            check(SkiOutfitRules.Weight(new[] { body, P("Female_WinterHat01 Mesh", H), P("Female_WinterBoots02 Mesh", F) }) == 4, W,
                  "winter boots and a hat do not weigh 4");
            check(SkiOutfitRules.Weight(new[] { body, P("Female_Scarf01 Mesh", SkiOutfitRules.Neck), P("Female_Shoes01 Mesh", F) }) == 2, W,
                  "a scarf does not weigh 2");
            check(SkiOutfitRules.Weight(new[] { body, P("Female_Aviator_Hat01 Mesh", 0) }) == 2, W, "the aviator hat does not count as a hat");
        }

        /// <summary>The decompile's walk written out once more, literally (MeshGroupSystem.cs:131-171), for the mirror check.</summary>
        private static int Vanilla(ushort seed, int[] sizes, uint[] flags, uint query, int target)
        {
            var random = new Unity.Mathematics.Random(math.max(1u, (uint)seed ^ 60951u));
            random.NextUInt();
            random.NextUInt();
            int num = 0;
            while (num < sizes.Length)
            {
                int num4 = num;
                num += sizes[num4];
                if ((flags[num4] & query) != flags[num4])
                    continue;
                num4 += random.NextInt(sizes[num4]);
                if (num4 >= target && num4 < target + sizes[target])
                    return num4;
            }
            return -1;
        }

        private static void Blocks(out int[] sizes, out uint[] flags, params (int size, uint flags)[] blocks)
        {
            var s = new List<int>();
            var f = new List<uint>();
            foreach ((int size, uint fl) in blocks)
                for (int i = 0; i < size; i++)
                {
                    s.Add(size);
                    f.Add(fl);
                }
            sizes = s.ToArray();
            flags = f.ToArray();
        }

        private const uint ColdBase = SkiOutfitRules.RequireCold | SkiOutfitRules.ForbidMotorcycle | SkiOutfitRules.ForbidFishing | SkiOutfitRules.ForbidBicycle;
        private const uint ColdMoto = SkiOutfitRules.RequireCold | SkiOutfitRules.RequireMotorcycle | SkiOutfitRules.ForbidFishing | SkiOutfitRules.ForbidBicycle;
        private const uint ColdFish = SkiOutfitRules.RequireCold | SkiOutfitRules.ForbidMotorcycle | SkiOutfitRules.RequireFishing | SkiOutfitRules.ForbidBicycle;
        private const uint WarmBase = SkiOutfitRules.RequireWarm | SkiOutfitRules.ForbidMotorcycle | SkiOutfitRules.ForbidFishing | SkiOutfitRules.ForbidBicycle;
        private const uint Homeless = SkiOutfitRules.RequireHomeless;

        private static void Pick(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-PICK";
            uint q = SkiOutfitRules.RiderQuery(false);
            Blocks(out int[] sizes, out uint[] flags, (53, ColdBase), (53, ColdMoto), (53, ColdFish), (53, WarmBase), (20, Homeless));
            int bad = 0;
            for (int s = 0; s < 65536; s++)
            {
                int ours = SkiOutfitRules.Pick((ushort)s, sizes, flags, q, 0);
                int theirs = Vanilla((ushort)s, sizes, flags, q, 0);
                var r = new Unity.Mathematics.Random(math.max(1u, (uint)s ^ 60951u));
                r.NextUInt();
                r.NextUInt();
                int direct = r.NextInt(53);
                if (ours != theirs || ours != direct)
                    bad++;
            }
            check(bad == 0, W, bad + " of 65,536 seeds pick another character than the vanilla walk");
            // a matching block ahead of the target moves the stream: the target's pick is the SECOND draw
            Blocks(out int[] s2, out uint[] f2, (7, SkiOutfitRules.ForbidMotorcycle), (53, ColdBase));
            int moved = 0;
            for (int s = 0; s < 4096; s++)
            {
                var r = new Unity.Mathematics.Random(math.max(1u, (uint)s ^ 60951u));
                r.NextUInt();
                r.NextUInt();
                r.NextInt(7);
                int second = 7 + r.NextInt(53);
                if (SkiOutfitRules.Pick((ushort)s, s2, f2, q, 7) != second || Vanilla((ushort)s, s2, f2, q, 7) != second)
                    moved++;
            }
            check(moved == 0, W, moved + " seeds ignore a matching block ahead of the target");
            check(SkiOutfitRules.Pick(60951 & 0xFFFF, sizes, flags, q, 0) >= 0, W, "seed == kMeshGroup (stream seed 0 -> 1) throws or misses");
            check(SkiOutfitRules.Pick(5, new[] { 0, 3 }, new uint[] { 0, 0 }, q, 0) == -1, W, "a block size of 0 is not malformed");
            check(SkiOutfitRules.Pick(5, sizes, flags, SkiOutfitRules.RequireWarm | SkiOutfitRules.RequireHome | SkiOutfitRules.ForbidMotorcycle |
                                      SkiOutfitRules.ForbidBicycle | SkiOutfitRules.ForbidFishing, 0) == -1, W, "a Warm creature reaches the Cold block");
        }

        private static void Target(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-TARGET";
            uint q = SkiOutfitRules.RiderQuery(false);
            Blocks(out int[] sizes, out uint[] flags, (47, WarmBase), (47, ColdMoto), (47, ColdBase), (47, ColdFish));
            check(SkiOutfitRules.TargetBlock(sizes, flags, q) == 94, W, "the Cold base block behind a Warm and a motorbike block is not the target");
            int bad = 0;
            for (int s = 0; s < 8192; s++)
                if (SkiOutfitRules.Pick((ushort)s, sizes, flags, q, 94) != Vanilla((ushort)s, sizes, flags, q, 94))
                    bad++;
            check(bad == 0, W, bad + " seeds differ from the vanilla walk with the target third");
            Blocks(out int[] s3, out uint[] f3, (9, WarmBase), (5, Homeless));
            check(SkiOutfitRules.TargetBlock(s3, f3, q) == -1, W, "a prefab without a Cold block has a target");
            check(SkiOutfitRules.RiderQuery(true) == (SkiOutfitRules.RequireCold | SkiOutfitRules.RequireHomeless | SkiOutfitRules.ForbidMotorcycle |
                                                      SkiOutfitRules.ForbidBicycle | SkiOutfitRules.ForbidFishing), W, "the homeless query is not GetHumanFlags'");
        }

        /// <summary>A table of <paramref name="n"/> characters where every third one wears a skirt (rejected) and every fifth one has a hat.</summary>
        private static SkiOutfitRules.Table Synthetic(int n, out int[] sizes, out uint[] flags)
        {
            Blocks(out sizes, out flags, (n, ColdBase), (n, ColdMoto), (n, WarmBase));
            var chars = new List<IReadOnlyList<SkiOutfitRules.Part>>();
            for (int i = 0; i < n; i++)
            {
                var m = new List<SkiOutfitRules.Part> { P("Female_body Mesh", 0), P("Female_WinterJacket01 Mesh", T),
                                                         P(i % 3 == 0 ? "Female_Skirt02 Mesh" : "Female_WinterTrousers01 Mesh", L) };
                if (i % 5 == 0)
                    m.Add(P("Female_WinterHat01 Mesh", H));
                chars.Add(m);
            }
            return SkiOutfitRules.Build(sizes, flags, SkiOutfitRules.RiderQuery(false), chars, null);
        }

        private static void Dress(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-DRESS";
            SkiOutfitRules.Table t = Synthetic(30, out _, out _);
            if (!check(t != null && t.Target == 0 && t.Size == 30 && t.WarmCount == 20, W, "the synthetic table is wrong"))
                return;
            uint q = SkiOutfitRules.RiderQuery(false);
            int kept = 0, coldOnly = 0, reseeded = 0, wrong = 0, notIdem = 0, notDet = 0;
            for (int s = 0; s < 3000; s++)
            {
                ushort seed = (ushort)(s * 7919);
                uint hash = math.hash(new int2(s, 17));
                bool cold = (s & 1) == 0;
                SkiOutfitRules.Dress d = SkiOutfitRules.Decide(t, cold, seed, false, hash, out ushort ns, out int ch);
                bool ownWarm = t.IsWarm(SkiOutfitRules.CharacterOf(t, seed, q));
                if (ownWarm)
                {
                    if (d == (cold ? SkiOutfitRules.Dress.Kept : SkiOutfitRules.Dress.ColdOnly) && ns == seed)
                    {
                        if (cold) kept++; else coldOnly++;
                    }
                    else
                        wrong++;
                    continue;
                }
                if (d != SkiOutfitRules.Dress.Reseeded || !t.IsWarm(ch) || SkiOutfitRules.CharacterOf(t, ns, q) != ch)
                {
                    wrong++;
                    continue;
                }
                reseeded++;
                if (SkiOutfitRules.Decide(t, true, ns, false, hash, out ushort again, out _) != SkiOutfitRules.Dress.Kept || again != ns)
                    notIdem++;
                SkiOutfitRules.Decide(t, cold, seed, false, hash, out ushort twice, out _);
                if (twice != ns)
                    notDet++;
            }
            check(wrong == 0, W, wrong + " decisions keep a summer look, change a warm one, or land elsewhere");
            check(notIdem == 0, W, notIdem + " dressed creatures change again on a second dress");
            check(notDet == 0, W, notDet + " citizens get another seed from the same hash");
            check(kept > 0 && coldOnly > 0 && reseeded > 0, W, $"a case never ran: kept {kept}, coldOnly {coldOnly}, reseeded {reseeded}");
            // a prefab whose winter set has no warm character: nothing written
            Blocks(out int[] s1, out uint[] f1, (2, ColdBase));
            var skirts = new List<IReadOnlyList<SkiOutfitRules.Part>>
            {
                new[] { P("Female_WinterJacket01 Mesh", T), P("Female_Skirt01 Mesh", L) },
                new[] { P("Female_Tshirt01 Mesh", T), P("Female_StretchJeans01 Mesh", L) },
            };
            SkiOutfitRules.Table none = SkiOutfitRules.Build(s1, f1, q, skirts, null);
            check(none != null && SkiOutfitRules.Decide(none, false, 99, false, 5u, out ushort keep, out _) == SkiOutfitRules.Dress.NoWarm && keep == 99, W,
                  "a winter set without a warm character writes a seed");
            check(SkiOutfitRules.Build(s1, f1, q, skirts.GetRange(0, 1), null) == null, W, "a character list shorter than the block builds a table");
        }

        private static void Weights(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-WEIGHT";
            SkiOutfitRules.Table t = Synthetic(30, out _, out _);
            var count = new int[t.Size];
            const int N = 200000;
            for (int i = 0; i < N; i++)
            {
                int c = SkiOutfitRules.ChooseWarm(t, math.hash(new int2(i, 3)));
                if (c < 0 || !t.IsWarm(c))
                {
                    check(false, W, "ChooseWarm named character " + c + ", not warm");
                    return;
                }
                count[c]++;
            }
            double worst = 0;
            for (int c = 0; c < t.Size; c++)
            {
                if (!t.IsWarm(c))
                    continue;
                double expect = (double)N * t.Weights[c] / t.TotalWeight;
                worst = Math.Max(worst, Math.Abs(count[c] - expect) / expect);
            }
            check(worst < 0.05, W, $"a character's share is {worst:P1} off its weight");
            check(t.Weights[5] == 2 && t.Weights[1] == 1, W, "the hat weight is not 2 in the synthetic table");
        }

        private static void Pools(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-POOL";
            string path = CatalogTests.RepoFile("tests/LiftBatch/data/outfits-cold-1.6.0.json");
            if (!check(path != null, W, "tests/LiftBatch/data/outfits-cold-1.6.0.json not found"))
                return;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            uint q = SkiOutfitRules.RiderQuery(false);
            int groups = 0;
            foreach (JsonProperty g in doc.RootElement.GetProperty("groups").EnumerateObject())
            {
                groups++;
                foreach (string gender in new[] { "F", "M" })
                {
                    var chars = new List<IReadOnlyList<SkiOutfitRules.Part>>();
                    var overlays = new List<IReadOnlyList<string>>();
                    foreach (JsonElement c in g.Value.EnumerateArray())
                    {
                        if (c.GetProperty("g").GetString() != gender)
                            continue;
                        var parts = new List<SkiOutfitRules.Part>();
                        foreach (JsonElement m in c.GetProperty("m").EnumerateArray())
                            parts.Add(P(m[0].GetString(), m[1].GetInt32()));
                        var ov = new List<string>();
                        foreach (JsonElement o in c.GetProperty("o").EnumerateArray())
                            ov.Add(o.GetString());
                        chars.Add(parts);
                        overlays.Add(ov);
                    }
                    int n = chars.Count;
                    // the human prefab's buffer: the Cold set, its two overrides, the Warm set (ObjectInitializeSystem's order of the groups)
                    Blocks(out int[] sizes, out uint[] flags, (n, ColdBase), (n, ColdMoto), (n, ColdFish), (n, WarmBase));
                    SkiOutfitRules.Table t = SkiOutfitRules.Build(sizes, flags, q, chars, overlays);
                    string who = g.Name.Replace(" Group", "") + " " + (gender == "F" ? "female" : "male");
                    if (!check(t != null, W, who + ": no table"))
                        continue;
                    int rej = 0, top = 0, legs = 0, boots = 0, hats = 0;
                    for (int i = 0; i < t.Size; i++)
                    {
                        if (t.Verdicts[i] == SkiOutfitRules.Verdict.Rejected) rej++;
                        if (t.Verdicts[i] == SkiOutfitRules.Verdict.NoWarmTorso) top++;
                        if (t.Verdicts[i] == SkiOutfitRules.Verdict.NoLongLegs) legs++;
                        if (t.IsWarm(i) && Has(chars[i], "WinterBoots")) boots++;
                        if (t.IsWarm(i) && (Has(chars[i], "Hat") || Has(chars[i], "Scarf"))) hats++;
                    }
                    Report.Add($"POOL {who,-22} warm {t.WarmCount,2} / {t.Size} (rejected {rej}, no winter top {top}, no long legs {legs}; " +
                               $"with winter boots {boots}, with a hat or scarf {hats}; ski-ready {t.ReadyCount}: a hat, no suit trousers or shoes)");
                    check(t.WarmCount >= MinPool, W, $"{who}: only {t.WarmCount} warm characters (at least {MinPool})");
                    int noSeed = 0;
                    for (int i = 0; i < t.Size; i++)
                        if (t.IsWarm(i) && !SkiOutfitRules.SeedFor(t, i, q, 0, out _))
                            noSeed++;
                    check(noSeed == 0, W, $"{who}: {noSeed} warm characters no seed reaches");
                    int summer = 0;
                    for (int k = 0; k < 2000; k++)
                    {
                        uint hash = math.hash(new int2(k, n));
                        SkiOutfitRules.Dress d = SkiOutfitRules.Decide(t, false, (ushort)(hash & 0xFFFF), false, hash, out ushort ns, out _);
                        if (d == SkiOutfitRules.Dress.NoWarm || d == SkiOutfitRules.Dress.NoSeed || !t.IsWarm(SkiOutfitRules.CharacterOf(t, ns, q)))
                            summer++;
                    }
                    check(summer == 0, W, $"{who}: {summer} of 2,000 dressed citizens still wear a summer look");
                    // The ski-ready rule: the riders wear the ski-ready pool (a hat, no suit trousers or shoes); every vanilla pool has at least
                    // MinReadyPool of them, a dressed rider is ski-ready, a warm-only seed is re-dressed, a ready one is kept
                    const string R = "outfits/R145-OUTFIT";
                    check(t.UsesReady, R, $"{who}: {t.ReadyCount} ski-ready characters, under MinReadyPool {SkiOutfitRules.MinReadyPool}");
                    int bare = 0, warmOnly = -1;
                    for (int i = 0; i < t.Size; i++)
                    {
                        if (t.IsReady(i) != (t.IsWarm(i) && Has(chars[i], "Hat") && !Has(chars[i], "SuitPants") && !Has(chars[i], "SuitShoes")))
                            check(false, R, $"{who}: character {i} ski-ready {t.IsReady(i)} disagrees with its meshes");
                        if (warmOnly < 0 && t.IsWarm(i) && !t.IsReady(i))
                            warmOnly = i;
                    }
                    for (int k = 0; k < 2000; k++)
                    {
                        uint hash = math.hash(new int2(k, n + 7));
                        SkiOutfitRules.Decide(t, false, (ushort)(hash & 0xFFFF), false, hash, out ushort ns, out _);
                        if (!t.IsReady(SkiOutfitRules.CharacterOf(t, ns, q)))
                            bare++;
                        else if (SkiOutfitRules.Decide(t, true, ns, false, hash, out _, out _) != SkiOutfitRules.Dress.Kept)
                            check(false, R, $"{who}: a dressed rider is dressed again (not idempotent)");
                    }
                    check(bare == 0, R, $"{who}: {bare} of 2,000 dressed riders without a hat or in suit trousers / shoes");
                    if (warmOnly >= 0 && SkiOutfitRules.SeedFor(t, warmOnly, q, 0, out ushort wseed))
                        check(SkiOutfitRules.Decide(t, true, wseed, false, 12345u, out _, out int now) == SkiOutfitRules.Dress.Reseeded && t.IsReady(now), R,
                              $"{who}: a warm rider without a hat is not re-dressed into a ski-ready one");
                }
            }
            check(groups == 4, W, groups + " Cold groups in the fixture, not 4 (adult, child, teen, senior)");
        }

        private static bool Has(IReadOnlyList<SkiOutfitRules.Part> parts, string token)
        {
            foreach (SkiOutfitRules.Part p in parts)
                if (p.Name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static string Src(string name) => File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/" + name), Encoding.UTF8);

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "outfits/OF135-SRC";
            string riders = Src("SkiRiderSystem.cs");
            string outfits = Src("SkiRiderSystem.Outfits.cs");
            string carriers = Src("SkiRiderSystem.Carriers.cs");
            int board = riders.IndexOf("private void Board(Rider r", StringComparison.Ordinal);
            int dress = board < 0 ? -1 : riders.IndexOf("DressRider(r);", board, StringComparison.Ordinal);
            int seat = board < 0 ? -1 : riders.IndexOf("em.AddComponent(c, m_SeatSet);", board, StringComparison.Ordinal);
            check(board >= 0 && dress > board && seat > dress, W, "Board does not dress before its seat set (the seat set's tags make vanilla re-pick)");
            check(riders.Contains("BuildOutfitTables();") && riders.Contains("QueueDress(c);") && riders.Contains("DressAdoptedSoon();") &&
                  riders.Contains("ForgetOutfits();"), W, "the tables at load, the save's riders, the queue or the per-load reset are not wired");
            check(carriers.Contains("QueueDress(creature);") && carriers.Contains("DressAdopted(creature, host);"), W,
                  "a skier adopted on a run / boot walk, or one taken into a line, is not dressed");
            check(outfits.Contains("!SeasonClosedStation(r.Host)") && outfits.Contains("!SeasonClosedStation(station)"), W,
                  "the dress is not gated on the season of the rider's lift");
            check(outfits.Contains("DressWaitFrames") && outfits.Contains("m_Simulation.frameIndex - m_DressQueuedAt < DressWaitFrames"), W,
                  "the save's riders are dressed before the first season snapshot");
            check(outfits.Contains("MirrorDrift()") && outfits.Contains("s_GameMeshGroupReason = PseudoRandomSeed.kMeshGroup"), W,
                  "the vanilla mirrors are not checked at the table build");
            string bridge = File.ReadAllText(CatalogTests.RepoFile("tools/testbridge/Ski/TestBridgeSystem.Ski.cs"), Encoding.UTF8);
            check(bridge.Contains("case \"outfits\": return OutfitsCommand(args);"), W, "the bridge op outfits is not registered");
            // outfit = seed + Cold: no mod file writes MeshGroup (vanilla rebuilds it from the seed and the flags)
            var writes = new List<string>();
            var rx = new Regex(@"\b(GetBuffer|GetBufferLookup|AddBuffer|SetBuffer|GetBufferTypeHandle)<MeshGroup>\s*\(([^)]*)\)");
            foreach (string f in Directory.GetFiles(Path.GetDirectoryName(CatalogTests.RepoFile("mod/SkiResortMod/Mod.cs")), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(f, Encoding.UTF8);
                foreach (Match m in rx.Matches(text))
                {
                    string args = m.Groups[2].Value;
                    bool readOnly = (m.Groups[1].Value == "GetBuffer" || m.Groups[1].Value == "GetBufferLookup" || m.Groups[1].Value == "GetBufferTypeHandle") &&
                                    Regex.IsMatch(args, @"(^|,)\s*(true|isReadOnly:\s*true)\s*$");
                    if (!readOnly)
                        writes.Add(Path.GetFileName(f) + ": " + m.Value);
                }
            }
            check(writes.Count == 0, W, "MeshGroup is written (outfit = seed + Cold; never MeshGroup): " + string.Join("; ", writes));
        }
    }
}
