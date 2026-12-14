# MergeCard.tsx: the merge card's tier rows, fees and reach line

The merge rules themselves (fees, tiers, what counts) are C#'s; see [SkiMergeSystem.md](SkiMergeSystem.md).

## Tier rows and fees

The tier rows pick a tier that the lot allows. A tier the lot cannot take has no row. Each row shows that tier's one-time fee
(`charge[t]`); the current tier shows none. A fee the city cannot pay now (`MergeCardState.affordMask`) shows in the warning color, and
the Merge button is off while the chosen tier is such a tier. The button fires `mergeBuilding`. C# charges at once and reports the
outcome on the next push. The title's tooltip says what merging does and gives the fee rule. Merge and unmerge use the hub's action
buttons.

## Reach

An unmerged building's status line says whether the building is near enough to the runs and lifts to count (`MergeCardState.near`),
before the player pays. With no run outline and no lift station anywhere (`MergeCardState.geometry` false), nothing can be near: the
card says so in one warning line, and the Merge button is off. A building out of reach gets the same disabled button, because a merge
there is billed and never counts.
