# MergeCard.tsx: the merge card's tier rows, fees and reach line

The merge rules themselves (fees, tiers, what counts) are C#'s rules. See [SkiMergeSystem.md](SkiMergeSystem.md).

## Tier rows and fees

The tier rows pick a tier that the lot allows. A tier that the lot cannot take has no row. Each row shows the one-time fee of its tier
(`charge[t]`). The current tier shows no fee.

A fee that the city cannot pay now (`MergeCardState.affordMask`) shows in the warning color. While the chosen tier has such a fee, the
Merge button is off. The button fires `mergeBuilding`. C# charges at once and reports the outcome on the next push.

The tooltip of the title says what merging does and gives the fee rule. Merge and unmerge use the action buttons of the hub.

## Reach

The status line of an unmerged building says whether the building is near enough to the runs and lifts to count
(`MergeCardState.near`). The player sees this before paying.

With no run outline and no lift station anywhere (`MergeCardState.geometry` false), nothing can be near. The card then says so in one
warning line, and the Merge button is off. A building out of reach gets the same disabled button, because a merge there is billed and
never counts.
