# LiftsView.tsx: the Lifts view's rows, totals and the picked lift's block

## Rows and totals

The rows are the census rows whose `sign` is the shown area (Entity.Null is Not linked), in C#'s order. Each row is a `LiftLine2`
(LiftTable.tsx). One total follows. "Capacity, running lifts" is the sum of the lifts that take riders now
(C# `HubRules.RunningCapacity`). It reads "–" while no lift runs. The rated sum of every complete lift is in its tooltip. Each lift's geometry facts (`hubRules.liftFactsOf` over problems$) go into its tooltip.

The lifts of a gondola with a mid station stand together (`hubRules.liftGroups` over `LiftRow.below`). The lower one comes first, then a line that
says "Mid station", then the upper one. Each keeps its own row, status, name and block. The totals count both, as before.

A row click sets focused$ and sends `focusLift`. While a section is missing, C# flies the camera to the gap. The pen sends
`rename(row.entity, text)`, and C# renames the base station, else the top station.

The Resort Planner's plan sheet (`LiftSheetAside`) sits on top of the list while the planner is closed and lifts are planned.

## The picked lift's block

The picked lift's rider rows (LiftRiders.tsx `LiftRiderRows`) open under its row as one expanded block. The row and its `.liftDetail`
share the focus tint (`.liftOpen`), so the rows plainly belong to that lift. Nothing is drawn while no lift is picked or while C# lists
no count for it. The view tells C# which lift's riders to list (`ridersOpen`: the picked row's base station, Null when none is picked
and on unmount). "Follow a skier" sits in the block and follows a rider of that lift.

The block's first row ends in Edit on every picked lift. A lift with no rider count shows that row alone. `editLift` opens the lift
tool on this lift (the lift-line tile's entry, whose first step is the section redo) and flies the camera there. `editLift$` remembers
which lift's Edit opened the tool, so only that Edit is lit while `liftLine$` is active. A click on a lit Edit closes the tool
(`liftLineToggle`). The tool closing by any path clears `editLift$`.

A click on the open row's header folds it (`hubRules.pickFolds`) and does not fly the camera. A view switch unmounts this view and so
folds a picked lift, as the Overview closes its Sync card.
