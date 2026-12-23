# DeckSnowRules: the snow of a large avalanche on a bridge deck

Files: `Systems/DeckSnowRules.cs` (pure, TrailBatch AV-K1 to AV-K6), `Systems/SkiHazardSystem.Deck.cs` (when it lies and goes),
`Systems/TrailRibbonSystem.Deck.cs` (the object). It is a look only. The lane wear and the track speed slow the traffic.

## The mesh

- One patch per hit edge. The grid runs along the edge's two border lines (`EdgeGeometry`), so it follows the deck's curve and slope.
  It goes on to the edge's node, where the next edge's patch begins. The noise reads world meters, so the two meet without a step.
- The height across comes from vanilla's own test (`NetUtils.TryGetSurfaceHeight`, NetUtils.cs:949), so the snow lies on the walkways too.
- It covers the drawn slide (`SlideField`) plus 3 m, not the wider corridor that slows the traffic. The rest stays 0.55 m clear of the border.
- About 0.2 m of snow lies between the wheel tracks and more on the walkways, at most 0.55 m. The wheel tracks are pressed down and
  show the road in places. The tracks follow the lanes of the composition (`NetCompositionLane`).
- The material is the pile's (`m_ReliefMaterials`). All patches of one slide have at most 8,000 vertices together. That is on top of the
  pile's own cap, and only for a slide that hits a deck.

## Time

- The patch appears when the front of the slide comes to the deck (`SkiHazardSystem.FrontAt`, the cloud's own times).
- A road's patch thins as the wear falls and goes at wear 2.5 (a road crew) or at the 24 h fallback. A track's patch goes when the lanes
  get their speed back. A path's patch goes with the slide's debris.
- The check runs every 256 frames, and only while a deck has snow. The frame update compares one counter.
- Nothing is saved. After a load the saved slide (`SkiTrailSlide`) finds its decks again. A road deck with wear 2.5 or more gets its
  snow back until the wear is cleared or the slide's debris ends. Tracks run at full speed after a load, so they get none.

## Open (in game, unverified)

- The width of the vanilla parapets (0.55 m is kept clear) and the surface heights of the elevated pieces.
- After a load, a deck that was already worn before the slide and was cleared since can show snow until the slide's debris ends.
