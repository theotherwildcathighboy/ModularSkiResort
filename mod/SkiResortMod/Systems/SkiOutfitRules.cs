// SkiOutfitRules: the winter outfit of our skiers and boarders (DECISIONS 899). Pure (Unity.Mathematics only), host-tested
// (tests/LiftBatch OutfitTests, OF135-*). SkiRiderSystem.Outfits.cs applies it.
//
// How vanilla dresses a citizen (decompile 1.7.0f1). A human prefab's SubMeshGroup buffer is a list of blocks: one block per
// character set of a CharacterGroup (the <Age>Cold group, the <Age>Warm group, Homeless, and each group's override sets: motorbike,
// fishing, bicycle), one element per character of the prefab's gender (ObjectInitializeSystem.cs:1050-1213). Every element of a block
// carries the block's size (m_SubGroupCount) and its MeshGroupFlags. MeshGroupSystem.SetMeshGroupsJob (MeshGroupSystem.cs:116-171)
// walks the blocks with ONE random stream, PseudoRandomSeed.GetRandom(kMeshGroup): a block whose flags are all in the creature's flags
// draws NextInt(size), any other block draws nothing. The creature's flags: Human.Cold -> RequireCold else RequireWarm, Homeless ->
// RequireHomeless else RequireHome (GetHumanFlags :236-245); no motorbike / bicycle seat -> ForbidMotorcycle | ForbidBicycle (:247-270);
// no fishing frame -> ForbidFishing (:272-284). It re-picks on every Updated / BatchesUpdated and on the first frame after a load.
// HumanFlags.Cold is set once at the creature's Created frame below a per-creature 15-20 C (Creatures/InitializeSystem.cs:222-240), the
// seed comes from the citizen at spawn (ObjectEmergeSystem.cs:691-704); both are saved, MeshGroup is not.
//
// So an outfit is a seed and the Cold flag: the rule never writes MeshGroup. "Cold" means below ~17 C, not snow: the Cold set mixes winter
// jackets, hats and boots with skirts over stockings and suit shoes. The classifier reads the names of a character's meshes (and the body
// parts CharacterProperties gives them):
//   rejected   any skirt, dress, shorts, sandals, heels, swimwear, underwear, jumpsuit mesh (also a bare-legs overlay where no legs mesh
//              covers the legs; every vanilla character wears an underwear overlay UNDER its clothes, so an overlay alone never rejects)
//   warm       a torso mesh that is a winter piece (Winter*), a jacket (not a suit jacket), a coat, parka or anorak, AND a legs mesh that
//              is long (trousers, pants, jeans, leggings, overalls)
//   weight     among the warm ones: winter or rubber boots x2, a hat, beanie or scarf x2 (preferred, never required)
// Dress: a creature whose current pick is warm keeps its seed (only Cold is set); else a warm character is chosen by weight from the
// citizen's hash and the first seed from the hash on that lands on it is written. Deterministic: a citizen skis in the same outfit every day.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiOutfitRules
    {
        // ================================================================ vanilla mirrors (SkiRiderSystem.Outfits checks them at the table build)

        /// <summary>Game.Prefabs.MeshGroupFlags (decompile 1.7.0f1 MeshGroupFlags.cs).</summary>
        public const uint RequireCold = 1u, RequireWarm = 2u, RequireHome = 4u, RequireHomeless = 8u, RequireMotorcycle = 0x10u,
                          ForbidMotorcycle = 0x20u, RequireFishing = 0x40u, ForbidFishing = 0x80u, RequireBicycle = 0x100u, ForbidBicycle = 0x200u;

        /// <summary>PseudoRandomSeed.kMeshGroup (PseudoRandomSeed.cs).</summary>
        public const uint MeshGroupReason = 60951u;

        /// <summary>CharacterProperties.BodyPart (CharacterProperties.cs).</summary>
        public const int Torso = 1, Head = 2, Face = 4, Legs = 8, Feet = 0x10, Beard = 0x20, Neck = 0x40;

        /// <summary>The flags MeshGroupSystem gives a dressed rider of ours: Cold, home or homeless, on no motorbike or bicycle seat (our
        /// carriers and anchors have no Driving / Biking activity location), no fishing frame.</summary>
        public static uint RiderQuery(bool homeless) =>
            RequireCold | (homeless ? RequireHomeless : RequireHome) | ForbidMotorcycle | ForbidBicycle | ForbidFishing;

        // ================================================================ the classifier

        public enum Verdict : byte { Warm = 0, Rejected = 1, NoWarmTorso = 2, NoLongLegs = 3 }

        /// <summary>One mesh of a character: its prefab name and its CharacterProperties body parts (0 = none or unknown).</summary>
        public struct Part
        {
            public string Name;
            public int BodyParts;

            public Part(string name, int bodyParts)
            {
                Name = name;
                BodyParts = bodyParts;
            }
        }

        private static readonly string[] s_Rejected =
            { "skirt", "dress", "shorts", "sandal", "heels", "swim", "bikini", "undies", "underwear", "jumpsuit", "tanktop" };
        private static readonly string[] s_WarmTorso = { "winter", "jacket", "coat", "parka", "anorak" };
        private static readonly string[] s_LongLegs = { "trousers", "pants", "jeans", "leggings", "overall" };
        private static readonly string[] s_BareLegOverlays = { "shorts", "swim", "undies", "underwear", "stockings", "bikini" };
        private static readonly string[] s_LongLegOverlays = { "leggings", "jeans", "pants", "trousers" };
        private static readonly string[] s_Boots = { "winterboots", "rubberboots", "snowboots" };
        private static readonly string[] s_HeadWarm = { "hat", "beanie", "scarf", "earmuff" };

        /// <summary>The verdict of one character. <paramref name="why"/> names the deciding mesh or overlay ("" for a warm one).</summary>
        public static Verdict Classify(IReadOnlyList<Part> meshes, IReadOnlyList<string> overlays, out string why)
        {
            why = "";
            bool torsoWarm = false, legsMesh = false, legsLong = false;
            for (int i = 0; i < meshes.Count; i++)
            {
                string n = Lower(meshes[i].Name);
                int bp = meshes[i].BodyParts;
                if (AnyOf(n, s_Rejected) || IsBra(n))
                {
                    why = meshes[i].Name;
                    return Verdict.Rejected;
                }
                if ((bp & Torso) != 0 && AnyOf(n, s_WarmTorso) && !n.Contains("suit"))
                    torsoWarm = true;
                if ((bp & Legs) != 0)
                {
                    legsMesh = true;
                    legsLong |= AnyOf(n, s_LongLegs);
                }
            }
            if (!legsMesh && overlays != null)
            {
                // no mesh covers the legs: the overlays are what shows (stockings, underwear, leggings)
                for (int i = 0; i < overlays.Count; i++)
                {
                    string o = Lower(overlays[i]);
                    if (AnyOf(o, s_BareLegOverlays))
                    {
                        why = overlays[i];
                        return Verdict.Rejected;
                    }
                    legsLong |= AnyOf(o, s_LongLegOverlays);
                }
            }
            if (!torsoWarm)
            {
                why = "no winter top";
                return Verdict.NoWarmTorso;
            }
            if (!legsLong)
            {
                why = "no long legs";
                return Verdict.NoLongLegs;
            }
            return Verdict.Warm;
        }

        /// <summary>The pick weight of a warm character: 1, x2 with winter or rubber boots, x2 with a hat, beanie or scarf.</summary>
        public static int Weight(IReadOnlyList<Part> meshes)
        {
            bool boots = false, head = false;
            for (int i = 0; i < meshes.Count; i++)
            {
                string n = Lower(meshes[i].Name);
                boots |= AnyOf(n, s_Boots);
                head |= AnyOf(n, s_HeadWarm);
            }
            return (boots ? 2 : 1) * (head ? 2 : 1);
        }

        private static string Lower(string s) => s == null ? "" : s.ToLowerInvariant();

        private static bool AnyOf(string lowerName, string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
                if (lowerName.IndexOf(tokens[i], StringComparison.Ordinal) >= 0)
                    return true;
            return false;
        }

        /// <summary>"_bra" followed by a digit or the end (Female_Bra01), never a longer word.</summary>
        private static bool IsBra(string lowerName)
        {
            int at = lowerName.IndexOf("_bra", StringComparison.Ordinal);
            if (at < 0)
                return false;
            int next = at + 4;
            return next >= lowerName.Length || char.IsDigit(lowerName[next]) || lowerName[next] == ' ';
        }

        // ================================================================ vanilla's pick

        /// <summary>The element MeshGroupSystem picks in the block that starts at <paramref name="target"/>, for a creature with
        /// <paramref name="seed"/> and the flags <paramref name="query"/> (SetMeshGroupsJob's walk: one stream, one NextInt per matching
        /// block, in buffer order). -1 when the target block does not match, the buffer is malformed (a size of 0, the way vanilla
        /// throws), or the target is no block start.</summary>
        public static int Pick(ushort seed, int[] sizes, uint[] flags, uint query, int target)
        {
            var random = new Unity.Mathematics.Random(math.max(1u, seed ^ MeshGroupReason));
            random.NextUInt();
            random.NextUInt();
            int at = 0;
            while (at < sizes.Length)
            {
                int head = at;
                int size = sizes[head];
                if (size <= 0)
                    return -1;
                at += size;
                if ((flags[head] & query) != flags[head])
                {
                    if (head == target)
                        return -1;
                    continue;
                }
                int pick = head + random.NextInt(size);
                if (head == target)
                    return pick;
                if (head > target)
                    return -1;
            }
            return -1;
        }

        /// <summary>The block a dressed rider wears: the first block start whose flags match <paramref name="query"/> and require Cold.
        /// -1 when there is none (an animal, a prefab without a Cold group).</summary>
        public static int TargetBlock(int[] sizes, uint[] flags, uint query)
        {
            int at = 0;
            while (at < sizes.Length)
            {
                int head = at;
                if (sizes[head] <= 0)
                    return -1;
                at += sizes[head];
                if ((flags[head] & query) == flags[head] && (flags[head] & RequireCold) != 0)
                    return head;
            }
            return -1;
        }

        // ================================================================ the table of one human prefab

        /// <summary>One human prefab's outfits: its whole block list (vanilla's pick needs every block) and, for the target block, each
        /// character's verdict and weight.</summary>
        public sealed class Table
        {
            public int[] Sizes;
            public uint[] Flags;
            public int Target = -1;     // the block start (absolute element index)
            public int Size;            // the block's characters
            public Verdict[] Verdicts;  // per character of the block (index 0 = element Target)
            public string[] Why;
            public int[] Weights;       // 0 for a character that is not warm
            public int WarmCount;
            public long TotalWeight;

            public bool IsWarm(int character) => character >= 0 && character < Size && Verdicts[character] == Verdict.Warm;
        }

        /// <summary>A table from a prefab's block list and the target block's characters (parts and overlays per character). Null
        /// when the prefab has no target block for <paramref name="query"/> or the character count differs from the block's size.</summary>
        public static Table Build(int[] sizes, uint[] flags, uint query, IReadOnlyList<IReadOnlyList<Part>> characters,
                                  IReadOnlyList<IReadOnlyList<string>> overlays)
        {
            int target = TargetBlock(sizes, flags, query);
            if (target < 0 || characters == null || characters.Count != sizes[target])
                return null;
            int n = sizes[target];
            var t = new Table
            {
                Sizes = sizes, Flags = flags, Target = target, Size = n,
                Verdicts = new Verdict[n], Why = new string[n], Weights = new int[n],
            };
            for (int i = 0; i < n; i++)
            {
                t.Verdicts[i] = Classify(characters[i], overlays != null && i < overlays.Count ? overlays[i] : null, out t.Why[i]);
                if (t.Verdicts[i] != Verdict.Warm)
                    continue;
                t.Weights[i] = Weight(characters[i]);
                t.WarmCount++;
                t.TotalWeight += t.Weights[i];
            }
            return t;
        }

        /// <summary>The character (0..Size-1) a seed gives a creature of this table with <paramref name="query"/>; -1 = none.</summary>
        public static int CharacterOf(Table t, ushort seed, uint query)
        {
            int pick = Pick(seed, t.Sizes, t.Flags, query, t.Target);
            return pick < 0 ? -1 : pick - t.Target;
        }

        /// <summary>A warm character by weight from <paramref name="hash"/>; -1 when the table has none.</summary>
        public static int ChooseWarm(Table t, uint hash)
        {
            if (t.TotalWeight <= 0)
                return -1;
            long x = (long)(hash % (ulong)t.TotalWeight);
            for (int i = 0; i < t.Size; i++)
            {
                x -= t.Weights[i];
                if (x < 0)
                    return i;
            }
            return -1;
        }

        /// <summary>The first seed from <paramref name="start"/> on (wrapping, all 65,536 at most) that gives
        /// <paramref name="character"/>. False when no seed does (a block the query does not reach).</summary>
        public static bool SeedFor(Table t, int character, uint query, ushort start, out ushort seed)
        {
            for (int k = 0; k < 65536; k++)
            {
                ushort s = unchecked((ushort)(start + k));
                if (CharacterOf(t, s, query) == character)
                {
                    seed = s;
                    return true;
                }
            }
            seed = start;
            return false;
        }

        public enum Dress : byte
        {
            Kept = 0,        // Cold already and the seed gives a warm character: nothing written
            ColdOnly = 1,    // the seed gives a warm character once Cold is set: Human written
            Reseeded = 2,    // a new seed (and Cold): Human and PseudoRandomSeed written
            NoWarm = 3,      // the prefab has no warm character: nothing written
            NoSeed = 4,      // no seed reaches the chosen character (never in vanilla data): nothing written
        }

        /// <summary>The dress decision for one creature. Idempotent: a dressed creature decides Kept.</summary>
        public static Dress Decide(Table t, bool cold, ushort seed, bool homeless, uint hash, out ushort newSeed, out int character)
        {
            uint query = RiderQuery(homeless);
            newSeed = seed;
            character = CharacterOf(t, seed, query);
            if (t.IsWarm(character))
                return cold ? Dress.Kept : Dress.ColdOnly;
            if (t.WarmCount == 0)
                return Dress.NoWarm;
            int want = ChooseWarm(t, hash);
            if (want < 0 || !SeedFor(t, want, query, unchecked((ushort)(hash >> 16)), out ushort s))
                return Dress.NoSeed;
            newSeed = s;
            character = want;
            return Dress.Reseeded;
        }
    }
}
