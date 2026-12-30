// The frozen table of every persisted type of this mod, APPEND ONLY: one row per ISerializable type, one entry per layout version. An entry
// lists the fields that version appended, in write order after the leading version byte, as "field:kind" (u8 = 1 byte, i32 = 4, i64 = 8,
// f64 = 8, entity = int32 saved index, Colossal BinaryWriter.cs:128-141 / :305-354, 1.6.2f1). An entry also lists the total bytes a value
// of that version takes in the save.
// tests/SaveBatch checks the serializers, the struct fields and the built DLL's [FormerlySerializedAs] self-aliases against this table. The
// newest release/CHANGELOG.md entry's "Layout versions:" line must equal ChangelogLine.
// Never edit a shipped entry, reorder a row's fields, or delete a row of a shipped type: the bytes are in players' saves.
// Pure file (System only). tests/SaveBatch links it. How to bump a layout: EngineNotes/SaveLayouts.md

namespace SkiResortMod.Systems
{
    public static class SaveLayouts
    {
        /// <summary>Namespace and assembly name that every row's saved AssemblyQualifiedName starts with. Never change either
        /// (ComponentSerializer.cs:33-41).</summary>
        public const string Namespace = "SkiResortMod.Systems";
        public const string AssemblyName = "SkiResortMod";

        /// <summary>The AssemblyVersion that releases 1.0.0-1.0.2 pinned, so their saves name our types with "Version=1.0.0.0". The pin is
        /// retired: the csproj derives AssemblyVersion from ModVersion and the self-aliases resolve any version (SaveBatch SL-A).</summary>
        public const string LegacyAssemblyVersion = "1.0.0.0";

        public const string KindComponent = "IComponentData";
        public const string KindBuffer = "IBufferElementData";

        public sealed class LayoutVersion
        {
            public readonly byte Number;
            public readonly int Bytes;
            public readonly string Appended;
            public LayoutVersion(byte number, int bytes, string appended) { Number = number; Bytes = bytes; Appended = appended; }
        }

        public sealed class Layout
        {
            public readonly string TypeName;
            public readonly string Short;
            public readonly string Kind;
            public readonly LayoutVersion[] Versions;
            public Layout(string typeName, string shortName, string kind, params LayoutVersion[] versions)
            {
                TypeName = typeName; Short = shortName; Kind = kind; Versions = versions;
            }
            public LayoutVersion Current => Versions[Versions.Length - 1];
        }

        // FROZEN-BEGIN (append only; see header)
        public static readonly Layout[] All =
        {
            new Layout("SkiRunBinding", "Binding", KindComponent,
                new LayoutVersion(1, 10, "m_Gate:entity m_Flags:u8 m_PaidAmount:i32")),
            new Layout("SkiRunTreeMember", "TreeMember", KindComponent,
                new LayoutVersion(1, 6, "m_Run:entity m_Layer:u8"),
                new LayoutVersion(2, 8, "m_Variant:u8 m_PlanGen:u8")),
            new Layout("SkiSeasonPass", "SeasonPass", KindComponent,
                new LayoutVersion(1, 10, "m_SeasonKey:i32 m_PricePaid:i32 m_Flags:u8")),
            new Layout("SkiResortHistoryMonth", "HistoryMonth", KindBuffer,
                new LayoutVersion(1, 59, "m_Flags:u8 m_MonthKey:i32 m_Tourists:i32 m_Residents:i32 m_SkiDays:i32 m_TicketsPaid:i32 " +
                                   "m_TicketIncome:i32 m_LodgeIncome:i32 m_PassIncome:i32 m_LessonIncome:i32 m_LiftCost:i32 " +
                                   "m_RunCost:i32 m_BuildingsCost:i32 m_WagesCost:i32 m_Attraction:i32 m_SnowPct:u8"),
                new LayoutVersion(2, 63, "m_SnowDepthCm:i32")),
            new Layout("SkiResortMonthInProgress", "MonthInProgress", KindComponent,
                new LayoutVersion(1, 142, "m_Flags:u8 m_MonthKey:i32 m_FramesSimulated:i32 " +
                                    "m_Month.TouristGuests:i32 m_Month.TouristParties:i32 m_Month.LocalGuests:i32 " +
                                    "m_Month.TouristOnLeisure:i32 m_Month.TicketsPaid:i32 m_Month.TicketsUnpaid:i32 " +
                                    "m_Month.TicketsFree:i32 m_Month.TicketIncome:i64 m_Month.LiftCharged:f64 " +
                                    "m_Month.LodgeSpends:i32 m_Month.LodgeSpendIncome:i64 m_Month.PassesSold:i32 " +
                                    "m_Month.PassIncome:i64 m_Month.PassHolderGuests:i32 m_Month.PassesPre:i32 " +
                                    "m_Month.PassIncomePre:i64 m_Month.Lessons:i32 m_Month.LessonIncome:i64 m_Month.RunUpkeep:i64 " +
                                    "m_PassSeasonKey:i32 m_PassSeasonSold:i32 m_PassSeasonIncome:i64 m_PassSeasonPre:i32 " +
                                    "m_PassSeasonPreIncome:i64"),
                new LayoutVersion(2, 150, "m_Month.BusCharged:f64")),
            new Layout("SkiRunPropMember", "RunPropMember", KindComponent,
                new LayoutVersion(1, 6, "m_Run:entity m_Class:u8")),
            new Layout("SkiRunPropSettings", "RunPropSettings", KindComponent,
                new LayoutVersion(1, 13, "m_GunSpacingM:i32 m_LightSpacingM:i32 m_AppliedKey:i32")),
            new Layout("SkiLodgeNumber", "LodgeNumber", KindComponent,
                new LayoutVersion(1, 9, "m_Sign:entity m_Number:i32")),
            new Layout("SkiTrackSnow", "TrackSnow", KindComponent,
                new LayoutVersion(1, 5, "m_MadePermille:i32")),
            new Layout("SkiRunName", "RunName", KindComponent,
                new LayoutVersion(1, 6, "m_Index:i32 m_Form:u8")),
            new Layout("SkiMergedLodge", "MergedLodge", KindComponent,
                new LayoutVersion(1, 11, "m_Tier:u8 m_Flags:u8 m_FeePaid:i32 m_Serial:i32")),
            // 1.0.1: a cat track's made-snow pack depth, beside SkiTrackSnow (a new type: that layout never changes). v2 appends the
            // open state before any release carried the type: v1 lives only in unreleased 1.0.1 test saves.
            new Layout("SkiTrackPack", "TrackPack", KindComponent,
                new LayoutVersion(1, 5, "m_DepthMm:i32"),
                new LayoutVersion(2, 6, "m_Flags:u8")),
            // 1.0.2: the per-object rules stamp, a NEW type (no shipped row grows). Absent = level 0.
            new Layout("SkiRulesStamp", "RulesStamp", KindComponent,
                new LayoutVersion(1, 6, "m_Rules:i32 m_Flags:u8")),
            // 1.0.4: the per-area day ticket and season pass plan on the Welcome Sign, NEW types (no shipped row grows). Absent = the
            // Options default (1.0.3). SkiSeasonPassArea sits beside the frozen SkiSeasonPass on the household. Absent = good at every area.
            new Layout("SkiPassPlan", "PassPlan", KindComponent,
                new LayoutVersion(1, 36, "m_Flags:u8 m_TicketPrice:i32 m_EarlyPrice:i32 m_RisePct:u8 m_SaleMask:i32 m_RiseMask:i32 " +
                                   "m_LockSeason:i32 m_LockEarly:i32 m_LockRisePct:u8 m_LockSaleMask:i32 m_LockRiseMask:i32")),
            new Layout("SkiSeasonPassArea", "PassArea", KindComponent,
                new LayoutVersion(1, 6, "m_Flags:u8 m_Sign:entity")),
            // 1.0.6 (downgrade insurance): the custody vehicle marker, a NEW type. 1.0.6 only reads it (SkiCustodyHeal); 1.1 writes it
            // on every vehicle that holds custody riders. Absent = not a custody vehicle.
            new Layout("SkiCustodyVehicle", "CustodyVehicle", KindComponent,
                new LayoutVersion(1, 14, "m_Kind:u8 m_Flags:i32 m_Host:entity m_Aux:i32")),
            // 1.1: a lift's service choice on its base station (bit 0 = Close lift requested), a NEW type. Absent = open.
            new Layout("SkiLiftService", "LiftService", KindComponent,
                new LayoutVersion(1, 13, "m_Flags:i32 m_Spare0:i32 m_Spare1:i32")),
            // 1.1 (spine trails): the trail entity's own rows, NEW types. Row order: CustodyVehicle, LiftService, then these two.
            // The spine is the polyline through the SkiTrailPoint buffer (cm, one width per point).
            new Layout("SkiTrail", "Trail", KindComponent,
                new LayoutVersion(1, 31, "m_Kind:u8 m_Rating:u8 m_Flags:i32 m_StepCm:i32 m_Source:entity m_Link:entity m_Paid:i32 m_Created:i32 " +
                                   "m_Spare:i32")),
            new Layout("SkiTrailPoint", "TrailPoint", KindBuffer,
                new LayoutVersion(1, 21, "m_X:i32 m_Z:i32 m_Width:i32 m_Flags:i32 m_Aux:i32")),
            // 1.1 (per-segment trail snow): one element per 10 m spine segment, a NEW type. The wear field is a level (permille), the groom / ice
            // frames are stamps, never ages.
            new Layout("SkiTrailSnow", "TrailSnow", KindBuffer,
                new LayoutVersion(1, 25, "m_DepthMm:i32 m_Wear:i32 m_GroomFrame:i32 m_IceFrame:i32 m_Flags:i32 m_Aux:i32")),
            // 1.1 (bowls): a Bowl-kind trail's coverage mask, a NEW buffer type on the trail entity.
            // 64 cells of one u8 coverage per element; m_Key = grid row (high 16) and 64-cell column chunk (low 16) of a world grid of
            // SkiTrail.m_StepCm cells (SkiCoverageRow.cs "THE SAVE CONTRACT"). Row order: after TrailSnow.
            new Layout("SkiCoverageRow", "CoverageRow", KindBuffer,
                new LayoutVersion(1, 69, "m_Key:i32 m_C0:i64 m_C1:i64 m_C2:i64 m_C3:i64 m_C4:i64 m_C5:i64 m_C6:i64 m_C7:i64")),
            // 1.1 (old-run conversion): the conversion mark on an OLD run area, a NEW type. Low byte of
            // m_Flags = ConvertClass; m_Trail = the first trail made from it (information only). Hidden is not saved, so the mark
            // re-hides the area at load until "Keep trails" deletes it or "Undo conversion" removes the mark.
            new Layout("SkiConverted", "Converted", KindComponent,
                new LayoutVersion(1, 13, "m_Flags:i32 m_Trail:entity m_Spare:i32")),
            // 1.1 (ability, Ski School): a resident's lesson progress on the CITIZEN, a NEW type. Added to residents who took a lesson,
            // to babies born while a resort exists and to residents after a ski day. m_Skill = progress points (1000 = one tier),
            // m_SeasonKey = the season of the last lesson; m_Flags bit 0 = Local (grew up here), the other bits reserved;
            // m_Spare = the packed practice of the last season skied. Spare uses, no version bump. Absent = never skied as a resident, moved here: the hash-built start only.
            new Layout("SkiAbility", "Ability", KindComponent,
                new LayoutVersion(1, 14, "m_Skill:i32 m_Flags:u8 m_SeasonKey:i32 m_Spare:i32")),
            // 1.1 (mountain hazards): a trail's hazard state on the trail entity, a NEW type. Absent = not
            // armed yet (SkiHazardSystem adds it with the arm frame = that pass). m_Flags = AvalancheRules.Flag*; the debris fields are
            // the road-debris pass's; m_Spare and m_Spare2 reserved. Spare rule: SkiTrailHazard.WithState.
            new Layout("SkiTrailHazard", "TrailHazard", KindComponent,
                new LayoutVersion(1, 37, "m_Flags:i32 m_ArmFrame:i32 m_UntilFrame:i32 m_DayKey:i32 m_DebrisFromCm:i32 m_DebrisToCm:i32 " +
                                   "m_DebrisUntilFrame:i32 m_Spare:i32 m_Spare2:i32")),
            // 1.1 (trail numbers): a piste's number on the trail entity, a NEW type. Absent = not numbered yet
            // (TrailNumberSystem gives the lowest free number of its area). m_Sign = the Welcome Sign it was given for; m_Spare reserved.
            // Spare rule: SkiTrailNumber.WithNumber. Row order: after SkiTrailHazard.
            new Layout("SkiTrailNumber", "TrailNumber", KindComponent,
                new LayoutVersion(1, 13, "m_Sign:entity m_Number:i32 m_Spare:i32")),
            // 1.1 (terrain parks): a park trail's features on the trail entity, a NEW buffer type. Absent or
            // empty = no feature. One element per bought feature: the takeoff's plan position (cm), kind, size, flags, what it paid, aux.
            // Unknown kinds, flag bits and m_Aux are kept as read (SkiTrailFeature.WithPlace). After SkiTrailNumber.
            new Layout("SkiTrailFeature", "TrailFeature", KindBuffer,
                new LayoutVersion(1, 23, "m_X:i32 m_Z:i32 m_Kind:u8 m_Size:u8 m_Flags:i32 m_Paid:i32 m_Aux:i32")),
            // 1.1.1: the open season in which a ski area last had an open run, on the Welcome Sign, a NEW type. Absent = an older save
            // (OffSeasonRules.OpenedBySavedBuildings reads the saved buildings once).
            new Layout("SkiSeasonOpened", "SeasonOpened", KindComponent,
                new LayoutVersion(1, 5, "m_OpenKey:i32")),
            // 1.1.1 (lift numbers): a lift's number on both of its station buildings, a NEW type. Absent = not numbered yet
            // (LiftNumberSystem seeds an old save in the height order the hub showed). m_Sign = the Welcome Sign it was given for; m_Partner =
            // the lift's other station; m_Flags bit 0 = a complete lift had it, the other bits and m_Spare reserved.
            // Spare rule: SkiLiftNumber.WithNumber. Row order: after SkiTrailFeature.
            new Layout("SkiLiftNumber", "LiftNumber", KindComponent,
                new LayoutVersion(1, 21, "m_Sign:entity m_Number:i32 m_Partner:entity m_Flags:i32 m_Spare:i32")),
            // 1.2 (trail map areas): the player's changes to the areas of the trail map, on the Welcome Sign, two NEW buffer types. Absent = the
            // automatic areas. m_N0 .. m_N7 = the name, 64 bytes of UTF-8; m_Flags bit 0 = not on the poster, bit 1 = m_View is the player's.
            new Layout("SkiMapArea", "MapArea", KindBuffer,
                new LayoutVersion(1, 81, "m_Id:i32 m_Flags:i32 m_View:i32 m_N0:i64 m_N1:i64 m_N2:i64 m_N3:i64 m_N4:i64 m_N5:i64 m_N6:i64 m_N7:i64 m_Spare:i32")),
            // The areas of a lift's two ends, one row per lift (m_Lift = its bottom station); m_Flags bit 0 = the lift is gone and the row
            // waits for one built in the same place. Spare rule of both: MapAreaRows.Write.
            new Layout("SkiMapLift", "MapLift", KindBuffer,
                new LayoutVersion(1, 37, "m_Lift:entity m_BaseArea:i32 m_TopArea:i32 m_BaseX:i32 m_BaseZ:i32 m_TopX:i32 m_TopZ:i32 m_Flags:i32 m_Spare:i32")),
            // 1.2 (operations): the snowcats of a grooming shed, on the building, a NEW type. Absent = 1, the one that comes with it.
            // Spare rule: SkiGroomingShed.WithGroomers. Row order: after SkiLiftNumber.
            new Layout("SkiGroomingShed", "GroomingShed", KindComponent,
                new LayoutVersion(1, 6, "m_Groomers:u8 m_Spare:i32")),
            // 1.2 (operations): the pumps of a pump house, on the building, a NEW type. Absent = 1. Spare rule: SkiPumpHouse.WithPumps.
            new Layout("SkiPumpHouse", "PumpHouse", KindComponent,
                new LayoutVersion(1, 6, "m_Pumps:u8 m_Spare:i32")),
            // 1.2 (avalanche sizes): the slide whose debris lies on a trail (its size, release point, length, width), on the trail beside
            // SkiTrailHazard, a NEW type. Absent or with another until frame = a slide of 1.0.0 to 1.1.3, read as size 3.
            // Spare rule: SkiTrailSlide.Until and As. Row order: after SkiPumpHouse.
            new Layout("SkiTrailSlide", "TrailSlide", KindComponent,
                new LayoutVersion(1, 27, "m_Size:u8 m_Flags:u8 m_ReleaseXCm:i32 m_ReleaseZCm:i32 m_LengthCm:i32 m_HalfWidthCm:i32 m_UntilFrame:i32 m_Spare:i32")),
            // 1.2 (operations): a gun trail's place in the player's snowmaking order, on the trail entity, a NEW type. Absent = not ordered:
            // after every ordered trail. Spare rule: SkiSnowOrder.WithRank.
            new Layout("SkiSnowOrder", "SnowOrder", KindComponent,
                new LayoutVersion(1, 9, "m_Rank:i32 m_Spare:i32")),
            // 1.2 (avalanches across the whole map): the slides outside the ski areas that are due, run or lie, on the CITY entity, a NEW
            // buffer type. Absent = nothing going on. m_Flags bit 0 = a small slide that reaches nothing. Spare rule: the row is changed in place.
            new Layout("SkiMapSlide", "MapSlide", KindBuffer,
                new LayoutVersion(1, 39, "m_State:u8 m_Size:u8 m_Flags:i32 m_ReleaseXCm:i32 m_ReleaseZCm:i32 m_LengthCm:i32 m_HalfWidthCm:i32 m_StartFrame:i32 m_UntilFrame:i32 m_FrontCm:i32 m_Spare:i32")),
            // 1.2 (season report): what kept a ski area or a lift from running, one row per month, on the Welcome Sign and on a lift's base
            // station, a NEW buffer type. Absent = nothing watched yet. Spare rule: SkiSeasonMonth.Plus adds to the row there is.
            new Layout("SkiSeasonMonth", "SeasonMonth", KindBuffer,
                new LayoutVersion(1, 49, "m_MonthKey:i32 m_Flags:i32 m_DayFrames:i32 m_SnowFrames:i32 m_StormFrames:i32 m_OffFrames:i32 m_FullFrames:i32 " +
                                   "m_DepotFrames:i32 m_DepotCents:i32 m_Rides:i32 m_Area:entity m_ClosedFrames:i32")),
            // 1.2 (small settings): one row per value, on the Welcome Sign (map style, lesson price, season months, the avalanche morning's
            // choice), a trail (the opening time under that choice), a Ski Bus Stop (how many buses it owns) or the CITY entity (closed notices, the last free season), a NEW buffer type. No row = the default. A new setting is a new key in SkiSetting.cs, not a new type.
            new Layout("SkiSetting", "Setting", KindBuffer,
                new LayoutVersion(1, 9, "m_Key:i32 m_Value:i32")),
            // 1.2 (the hub's news): what happened and is over, at most 30 rows on the CITY entity, the oldest first, a NEW buffer type. Absent = a city
            // from before the news. Spare rule: SkiNewsRules changes the row there is.
            new Layout("SkiNews", "News", KindBuffer,
                new LayoutVersion(1, 35, "m_Kind:u8 m_Flags:u8 m_Month:i32 m_Area:entity m_Subject:entity m_Count:i32 m_Total:i32 m_Key:i32 m_Day:i32 m_Spare:i32")),
            // 1.2 (avalanche cannon): its shots in one season, on the building, a NEW type. Absent = none. Spare rule: SkiAvalancheCannon.WithShots.
            new Layout("SkiAvalancheCannon", "AvalancheCannon", KindComponent,
                new LayoutVersion(1, 13, "m_SeasonKey:i32 m_Shots:i32 m_Spare:i32")),
            // 1.2 (records): the best of each kind, one row per kind, on the Welcome Sign, on the CITY entity (avalanches outside the ski areas) and, after
            // the sign is bulldozed, on a lift's base station, a NEW buffer type. Absent = no book yet: it starts from the stored months. Spare rule:
            // SkiRecordRules changes the row there is.
            new Layout("SkiRecord", "Record", KindBuffer,
                new LayoutVersion(1, 35, "m_Kind:u8 m_Flags:u8 m_Month:i32 m_Value:i32 m_Extra:i32 m_Before:i32 m_Since:i32 m_Told:i32 m_Subject:entity m_Spare:i32")),
            // 1.2 (snow load): the snow in the start zone of a trail since its last slide or blast, on the trail, a NEW type. Absent = none.
            // Spare rule: SkiTrailLoad.With.
            new Layout("SkiTrailLoad", "TrailLoad", KindComponent,
                new LayoutVersion(1, 17, "m_LoadMm:i32 m_Hour:i32 m_Flags:i32 m_Spare:i32")),
            // 1.2 (bus route): whose buses serve a Ski Bus Stop, on the stop, a NEW type. Absent = its own. Spare rule: SkiBusRoute.With.
            new Layout("SkiBusRoute", "BusRoute", KindComponent,
                new LayoutVersion(1, 13, "m_Home:entity m_Flags:i32 m_Spare:i32")),
        };
        // FROZEN-END

        /// <summary>The [FormerlySerializedAs] self-alias of a row: the saved AQN without Version / Culture / PublicKeyToken, the key
        /// Colossal's lookup reaches by stripping from the right (ComponentSerializer.cs:51-65, UpdateTypeTable :113-121).</summary>
        public static string Alias(Layout row) => Namespace + "." + row.TypeName + ", " + AssemblyName;

        /// <summary>The fixed "Layout versions:" changelog line, built from the rows in order.</summary>
        public static string ChangelogLine
        {
            get
            {
                var parts = new string[All.Length];
                for (int i = 0; i < All.Length; i++)
                    parts[i] = All[i].Short + " " + All[i].Current.Number;
                return "Layout versions: " + string.Join(", ", parts);
            }
        }
    }
}
