# AvalancheCannonRules: the avalanche cannon

The pure rules are `AvalancheCannonRules.cs` and `CannonDayRules.cs`. The city side is `SkiHazardSystem.Cannon.cs` (cover and shots) and `SkiAvalancheCannonSystem` (the
buildings and the money).

- **Reach.** 150 m in plan from the cannon to any point of the start zone. The mouth of the pipe must not be below the zone's upper
  end. A real gas exploder covers about one start zone.
- **Which cannon.** The nearest one that reaches the zone. Two cannons on one zone fire once.
- **Crew.** One working patrol building in the trail's ski area. The patrol's hectares and its distance do not count here.
- **Which mornings, on a trail that the patrol covers too.** The ones on which the player's blast would gain time. The trail waits for the
  control, or the morning is quiet. On other days a cannon does not fire and costs nothing.
- **Which mornings, on a trail that only a cannon protects** (`CannonDayRules.Step`). The first pass from 05:00 to 08:00 at which the cannon can
  fire decides. It can fire while the season is open, a lift is open, and the player did not close the trail. It fires when the trail is closed for danger, or from
  Considerable on. It also fires on a quiet morning. The hold of the Experts-only trails is the patrol's and does not count here.
- **Never more dangerous than a bare trail** (AV-K6). After a shot (`FlagControlToday` with today's key) no daytime slide rolls and nothing closes
  the trail until the next day. This is the rule of the patrol's trails. Without a shot the trail closes like a bare one: at 0.50,
  and it opens under 0.35. It never slides on its own (`HazardSlideRules.Gate`, Covered). It never gets the patrol's 2-hour closures.
  - While the control holds, `FlagRiseToday` remembers whether a bare trail would be closed. Both flags are saved. So the closure is right when
    the control ends at midnight.
  - A shot that did not go off (`NoShot`) takes the control back.
- **What a shot does.** It is the blast of `SkiHazardSystem.Morning.cs`: the same opening time, the same release one after the other, the same
  wait for people on the slope.
- **When the gas is booked.** When the shot goes off (`BlastTick`), with the cannon's count. The ledger gets one line for each ski area after its last
  shot. The list of the shots to come is not saved. A load between the decision and the shot loses the shot and its gas, never more.
- **The puff.** The release of a shot gets one more cloud point at the mouth of the pipe (`MuzzleLocal`, from the model). The slide, its cloud and
  its bed come 1 s later. The effect's limit of 36 points has room for one puff in each live cloud. The slide starts at the top of the
  trail's start zone, wherever the cannon is.
- **No second shot.** After the shot the trail opens at the blast's hour. A second blast would gain nothing, so the rule itself stops it.
- **What the row says.** A trail with a cannon is not in the morning row and not in the player's blast. A trail that the player keeps closed
  stays closed, and no cannon fires for it.
- **Why a cannon clears nothing** (`CannonIdle`). C# decides it from the trails, as the shot does. There is no zone in the reach, or the cannon is
  too low. There is no patrol building in the ski area of the trail, or another cannon is nearer. A patrol building that rests for the season counts as there. The hub's row, the
  building card and the line at the cursor read the same answer.
- **No slide by itself.** On a trail that only a cannon protects no natural slide comes down, in the morning and during the day. It is the same on a trail of
  the patrol. On a day without a shot such a trail still closes for danger.
- **The coverage percent** and the hut's hectares show the patrol alone. A cannon stands beside them.
- **Never destroyed by a slide.** It stands above the zone. The slide's path skips it.
- **The price.** 25,000 to build and 150 of gas for each trail and morning. The patrol takes 1,500 for the same trail. So a cannon pays after 19 storm
  mornings with one trail and after 10 with two.
