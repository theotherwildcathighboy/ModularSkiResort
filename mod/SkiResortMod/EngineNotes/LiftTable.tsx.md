# LiftTable.tsx: the two lines of a lift row

## Line 1

Line 1 is [fly part | pen]. It holds the status mark, the name and the status word. The status word sits in a `StableWidth` of the
five LIFT_STATUS words, so the name never moves when the status changes.

## Line 2

Line 2 is one inert nowrap text node from `hubRules.liftLine2`. It shows what the lift does for the resort: skiers per hour and runs
served. The row's tooltip, one layer down, shows the length, the rise and the ride time. The rise is shown with its sign: a negative
rise is printed, not treated as unknown.

Line 2 ends with the lift's clock (`hubRules.liftClock`), right-aligned beside the text node, which keeps its ellipsis:

- "Closes HH:MM" while the lift takes riders (`LiftRow.lastRideMin`, C#'s posted quarter hour).
- "Last ride HH:MM" once it closed for the night after rides today.
- "Opens 08:00" before the first chair.
- Nothing while it is stopped or closed for another reason.

A closed lift without a clock says why on line 2 (`hubRules.liftClosedLine`). The picked lift's card says the same in full (LiftCard.tsx):

- Avalanche control: "Avalanche control until 13:00". Without a known time: "Avalanche control".
- Every trail in reach of the top is closed: "No open trail at the top".
- A storm, debris or a ruin: "Closed: storm", "Closed: avalanche debris", "Closed: destroyed".
- The player's Close: "Closed by you".
- No power: "No power at the base station".
- The area's hold after a trail opened (at most one game hour): "Opens within the hour".
- The night with no clock to show: "Closed for the night".

"Chairs stopped" with no reason from C# keeps an empty line 2, because its status word says all that is known.

A lift that runs without riders keeps its capacity on line 2 in the warning tone. Its tooltip and the band's LiftNoRiders row say why.

`hubRules.liftCostReason` gives the reason of a reduced bill, and `liftCostReducedEntry` maps it to its text. `liftCostFullClosed` is the other case: a lift
closed by the player that still bills in full at night, before it was closed for a full day.
