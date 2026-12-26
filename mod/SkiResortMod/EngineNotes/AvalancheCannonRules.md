# AvalancheCannonRules: the avalanche cannon

The pure rules are `AvalancheCannonRules.cs`. The city side is `SkiHazardSystem.Cannon.cs` (cover and shots) and `SkiAvalancheCannonSystem` (the
buildings and the money).

- **Reach.** 150 m in plan from the cannon to any point of the start zone. The cannon must not stand below the zone's lower end. A real gas
  exploder covers about one start zone.
- **Which cannon.** The nearest one that reaches the zone. Two cannons on one zone fire once.
- **Crew.** One working patrol building in the trail's ski area. The patrol's hectares and its distance do not count here.
- **Which mornings.** The ones on which the player's blast would gain time: a trail that waits for the control, or a quiet morning. On other
  days a cannon does not fire and costs nothing.
- **What a shot does.** It is the blast of `SkiHazardSystem.Morning.cs`: the same opening time, the same release one after the other, the same
  wait for people on the slope. An Experts-only trail opens too.
- **No second shot.** After the shot the trail opens at the blast's hour. A second blast would gain nothing, so the rule itself stops it.
  Nothing else is saved for this. A save in the middle never pays twice.
- **What the row says.** A trail with a cannon is not in the morning row and not in the player's blast. A trail that the player keeps closed
  stays closed, and no cannon fires for it.
- **Slides.** A trail that only a cannon protects can still slide, with a quarter of the chance. A trail of the patrol never slides.
- **The coverage percent** and the hut's hectares show the patrol alone. A cannon stands beside them.
- **Never destroyed by a slide.** It stands above the zone. The slide's path skips it.
- **The price.** 25,000 to build and 150 of gas for each trail and morning. The patrol takes 1,500 for the same trail. So a cannon pays after 19 storm
  mornings with one trail and after 10 with two.
