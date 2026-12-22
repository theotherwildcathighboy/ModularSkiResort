# LiftNumberSystem and SkiLiftNumber: why a lift carries a persisted number, where it is stored and how it is given

Pure rule: `LiftNumberRule.cs` (tests/ResortBatch LN-1..LN-12). Persisted type: `SkiLiftNumber.cs` (SaveLayouts row `LiftNumber`,
tests/SaveBatch SL-LN).

## Why
A lift without a name shows as "Lift N". Until 1.1.0, N was the rank of its top station's height, computed again at every rebuild. A new
tram to the summit became Lift 1 and moved every other lift. Now a lift keeps its number while it exists.

## Where the number is
- A lift has no entity of its own. The census builds its row from two station buildings and the line between them.
- Both stations hold a `SkiLiftNumber`, so the number survives when either station is bulldozed and built again.
- `m_Partner` is the lift's other station. It tells the two lifts of a shared station apart. It also tells a copied station from its
  original. References to entities that are gone load as null (Owner.cs:22).
- `m_Flags` bit 0 says that a complete lift had the number. A new station that waits alone gets a number too, and gives way to it.

## The rule (`LiftNumberRule.Assign`)
Each held number is a claim. The claims are served best first: held for this area, then the partner matches, then the complete bit.
Every lift that is left takes the lowest free number of its area, highest top station first. That is the order the hub ranked lifts
by before, so the first pass over an old save changes nothing on screen.
- Another area, or a new Welcome Sign: the lift keeps its number when it is free there. The area's own lifts come first.
- No sign: held numbers show and are not overwritten. A lift that was never on a sign is saved with a null sign.
- No live station: the number is shown after all others and not saved.
- An unfinished lift never replaces a number that a complete lift left on a station.

## The system
It runs at Modification4B after the census, paused too. So an old save is numbered on its first frame, with the hub closed, before the
player can build. A pass runs when the census revision moves, when the sign list moves (polled every 16 frames) and every 256 frames.
`NumbersNow` runs the same computation inside a stats rebuild and writes nothing. The write follows at the next Modification4B.

## Who reads it
Only `SkiResortStatsSystem.CollectLifts`. It puts the name into `LiftStats.Name` and sorts the rows by the number. The hub, the alerts,
the station signs, the trail map, the poster and the logs read those rows. While the system is off after an error, the stats system ranks by
height as before. A station's own name in the game (its info panel, a chirp's link) is the building's name and never had a number.
Tower numbers count the towers of one line and are not related.

## Older versions
A build that does not know the type skips it at load (ComponentSerializer.cs:51-73) and ranks by height. A save made there has no numbers.
The next load in a newer build numbers the lifts again in height order.
