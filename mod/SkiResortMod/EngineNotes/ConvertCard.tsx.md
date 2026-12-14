# ConvertCard.tsx: the conversion card's phases and the notice line

A save from an older version holds painted runs. C# (TrailConvertSystem) plans each one as trails or a bowl. The hub only shows C#'s
state (convert$).

## ConvertCard

The card replaces the panel body while `convert$.open`. Its phases are:

1. Preparing: the progress.
2. Offer: the totals, the runs that need the player's eye, and Convert. While the card shows in this phase, C# draws every planned
   trail on the map.
3. Saving: the backup save.
4. Review: Keep trails and Undo conversion.

Decide later hides the card.

## ConvertLine

While the card is hidden and a choice is due, one notice line sits at the top of the body. With no choice due, the line shows the
trails-lost notice instead (trails that a load by an older version took away), with its Dismiss button.

After a refused bulldozer click on an old run (`convert$.refused`, for a few seconds), the line and the card show the refusal notice.
