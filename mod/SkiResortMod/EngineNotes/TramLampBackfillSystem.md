# TramLampBackfillSystem: old tram stations get the floodlights once per load

- Tram station prefabs carry floodlight rows (SkiPisteFloodlightLow) since r21/looks.
- A station placed earlier keeps the 16 park lamps it was saved with.
- SubObjectSystem rebuilds the sub-objects of a building only on Updated or Deleted (Game.Objects/SubObjectSystem.cs, update query,
  1.7.0f1 decompile). A load stamps nothing.
- Measured on an old save: 16 park lamps before, 16 floodlights and 0 park lamps after an Updated stamp (R21-LOOKS-REPORT section 3).
- The system tags each placed station that owns no floodlight, at most 4 per frame, once per load.
- A station is one of our two tram station prefabs, found by prefab name (an alias load of our prefabs cannot hide one).
- The rebuild gives the station its floodlights. The next load finds them and tags nothing. No saved field.
- Slot: Modification1. Updated is cleared at the frame end, so the tag must land before SubObjectSystem (Modification2B) in the same
  frame. A later slot, as LvServiceBackfillSystem uses (Modification4), is never seen by it.
- Side effects are those of a move by the player. The cabins are sub-objects of the station and are rebuilt. The Created / Updated probe
  of TramShuttleSystem re-arms them. LiftReconnectSystem sees one station Updated.
- The system writes no Transform and deletes nothing itself.
- Cost: one query over buildings with sub-objects. A name lookup per prefab, cached. A buffer walk of about 30 entries per tram station.
  One sub-object rebuild per OLD station, the same work as moving it.
- Not measured in game in r23. The bridge step in R23-CARRYTRAM-REPORT measures it.
