# SkiRiderSystem.Outfits: winter outfits for our skiers

Our skiers and boarders wear winter clothes from the vanilla outfits. The pure rule is `SkiOutfitRules` (`LiftBatch` OF135-*). The
idiom: an outfit is a seed and the `Cold` flag. The mod never writes `MeshGroup`.

## How vanilla dresses a citizen (1.7.0f1)

- The `SubMeshGroup` buffer of a human prefab is a list of blocks. Each set of a `CharacterGroup` makes one block: the Cold set, the Warm
  set, the homeless set and the override sets (motorbike, fishing, bicycle). A block has one element per character of the prefab gender
  (`ObjectInitializeSystem.cs:1050-1213`).
- `MeshGroupSystem.SetMeshGroupsJob` (`MeshGroupSystem.cs:116-171`) walks the blocks with one random stream from
  `PseudoRandomSeed.GetRandom(kMeshGroup)`. A block whose flags all match the creature draws `NextInt(size)`. Other blocks draw nothing.
- `Human.Cold` gives `RequireCold`. Vanilla sets it once, when the creature is created and the air is under 15-20 C
  (`Creatures/InitializeSystem.cs:222-240`). The seed comes from the citizen at spawn (`ObjectEmergeSystem.cs:691-704`).
- `Human` and `PseudoRandomSeed` are saved. `MeshGroup` is not saved: vanilla makes it again from the two fields.
- The Cold set is for cold weather, not for snow. It has winter jackets, hats and boots, and also skirts over stockings.

## The rule

- Reject a character with a skirt, dress, shorts, sandals, heels, swimwear, underwear or jumpsuit mesh.
- Keep a character with a warm top (a winter piece, a jacket, a coat) and long legs (trousers, pants, jeans, leggings).
- Each vanilla character wears an underwear overlay under its clothes. An overlay only counts where no mesh covers the legs.
- Winter boots double the weight of a warm character. A hat or a scarf doubles it again.
- A creature whose seed gives a warm character keeps its seed. Else the rule writes the first seed from the citizen hash that gives
  a warm character, chosen by weight. A citizen gets the same outfit on each ski day.

## Where

- `Board` dresses first. Its seat set adds `Updated` and `BatchesUpdated`, so vanilla picks the outfit again in the same frame. The
  intake hides the rider at once, so nobody sees the change.
- The adoptions of a load (`Adopt`, `NoteAdoptedSkier`) wait 16 simulation frames for the first season snapshot of
  `SkiLiftChargeSystem`. Then they dress with `BatchesUpdated`. A skier that goes from a run into a line (`Adopted`) dresses at once.
- Only in season, at a lift whose area is open for the season. This is the signal that gives the boot walk its skis.
- The creature keeps the outfit until it despawns. Its next trip spawns from the seed of the citizen again.

## Log discipline

One `Riders [outfits]` line per load with the warm pool of each human prefab. One line for the first dressed skier of a load. An
EXCEPTION line switches only the outfits off for the load. A vanilla enum or constant that moved (`MirrorDrift`) does the same.

## Intake and adoption paths

Every intake path seats through `Board`: the arrival intercept, the family take, the outing take and the patroller. `Board` dresses
first, so the outfit changes out of sight. The adoption paths dress too, with `BatchesUpdated` added by this partial. They cover a skier from a
save made without outfits, and a skier on a run or a boot walk at the load. They also cover a skier who comes off a ski carrier into a
line (`Adopted`).

The creature keeps the outfit until it despawns. Without the mod it keeps it the same way. The outfit tables (one per human prefab) are
built on the loading screen (`OnGameLoadingComplete`).
