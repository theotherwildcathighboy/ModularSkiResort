# SkiOutfitRules: how vanilla picks a citizen's outfit and how the rule classifies and chooses a winter one

`SkiOutfitRules` is the pure rule behind `SkiRiderSystem.Outfits.cs` (tests/LiftBatch OutfitTests, OF135-*). The note
`SkiRiderSystem.Outfits.md` covers where and when the system dresses a rider. This note covers the vanilla pick in detail and the
classifier. Engine citations are `File.cs:line` against the Game.dll decompile baseline 1.7.0f1.

## How vanilla dresses a citizen

A human prefab's `SubMeshGroup` buffer is a list of blocks. There is one block per character set of a `CharacterGroup`. The sets are the
<Age>Cold group, the <Age>Warm group, Homeless, and each group's override sets (motorbike, fishing, bicycle). A block has one element
per character of the prefab's gender (ObjectInitializeSystem.cs:1050-1213). Every element of a block carries the block's size
(`m_SubGroupCount`) and its `MeshGroupFlags`.

`MeshGroupSystem.SetMeshGroupsJob` (MeshGroupSystem.cs:116-171) walks the blocks with ONE random stream,
`PseudoRandomSeed.GetRandom(kMeshGroup)`. A block whose flags are all in the creature's flags draws `NextInt(size)`. Any other block draws
nothing. The creature's flags come from these rules:

- `GetHumanFlags` (:236-245): `Human.Cold` gives RequireCold, else RequireWarm. Homeless gives RequireHomeless, else RequireHome.
- No motorbike or bicycle seat gives ForbidMotorcycle | ForbidBicycle (:247-270).
- No fishing frame gives ForbidFishing (:272-284).

The job picks again on every Updated or BatchesUpdated, and on the first frame after a load.

`HumanFlags.Cold` is set once, at the creature's Created frame, below a per-creature 15-20 C (Creatures/InitializeSystem.cs:222-240). The
seed comes from the citizen at spawn (ObjectEmergeSystem.cs:691-704). Both are saved. `MeshGroup` is not saved. So an outfit is a seed
and the Cold flag, and the rule never writes `MeshGroup`.

## The classifier

"Cold" means below about 17 C, not snow. The Cold set mixes winter jackets, hats and boots with skirts over stockings and suit shoes. The
classifier reads the names of a character's meshes and the body parts `CharacterProperties` gives them.

- Rejected: any skirt, dress, shorts, sandals, heels, swimwear, underwear or jumpsuit mesh.
- A bare-legs overlay also rejects where no legs mesh covers the legs. Every vanilla character wears an underwear overlay UNDER its
  clothes. So an overlay alone never rejects.
- Warm: a torso mesh that is a winter piece (Winter*), a jacket (not a suit jacket), a coat, parka or anorak. It also needs a long legs
  mesh (trousers, pants, jeans, leggings, overalls).
- Weight, among the warm ones: winter or rubber boots x2, a hat, beanie or scarf x2.
- Ski-ready: a warm character with a head cover and no suit trousers or suit shoes. A head cover is a winter hat, an aviator hat, a
  beanie or earmuffs. A hair cap overlay is no hat.

Warm alone leaves most riders bare-headed. It also leaves a third of the men in suit trousers and suit shoes under a winter vest. The
vanilla Cold sets of 1.6.0 hold 5 to 12 ski-ready characters per age and gender (OutfitTests). A table with at least MinReadyPool of them
dresses only those. A smaller pool (a modded set) keeps the warm rule.

## Dressing

A creature whose current pick is dressed keeps its seed, and only Cold is set. Dressed means ski-ready, or warm when the table uses the
warm rule. For any other creature, the rule chooses a character of that set by weight from the citizen's hash. It then writes the first
seed from the hash on that lands on that character. The choice is deterministic: a citizen skis in the same outfit every day.
