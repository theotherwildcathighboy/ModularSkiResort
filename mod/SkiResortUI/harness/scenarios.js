/*
 * harness/scenarios.js - sample binding values for the browser harness. Shapes follow src/bindings.ts (enum tables:
 * *_KIND / BAND / LIFT_STATE / PROBLEM / RESORT_STATUS / HISTORY_FLAG). Numbers are plausible, not measured. They serve wording
 * and layout checks, not sim checks.
 */
(function () {
  "use strict";
  const E = (i) => ({ index: i, version: 1 });
  const NULL = { index: 0, version: 0 };

  const IDS = ["sign", "lodge", "lodgeHut", "lodgeMid", "lodgeSummit", "lodgeGrand", "busDepot", "busStation", "school", "patrolHut", "patrolHQ",
    "baseStation", "topStation", "lift", "baseStationDetachable", "topStationDetachable", "liftDetachable",
    "baseStationGondola", "topStationGondola", "liftGondola", "baseStationTram", "topStationTram", "liftTram",
    "runGroomed", "safetyFence", "ropeLine",   // run types R3: the Run tile draws every piste. runNatural / runSnowmaking / runNight are not sent
    "snowShed08", "snowShed16", "snowShed24",   // nets with a price per km (SnowShedRules.CostPerKm), no upkeep
    "groomingShed", "pumpHouse", "avalancheCannon"];
  function buildItems(opts) {
    const o = opts || {};
    return IDS.map((id) => {
      const it = { id, locked: !!(o.locked && o.locked.includes(id)), active: o.active === id, reason: "" };
      if (it.locked) it.reason = o.lockReason || "Unlock the Ski Resort milestone first.";
      // C# locks a ForbidMultiple upgrade already on the shown sign with REASON[AlreadyBuilt] (the school: hubRules.schoolBuiltOf)
      if (o.built && o.built.includes(id)) { it.locked = true; it.reason = "SkiResort.Hub.REASON[AlreadyBuilt]"; }
      if (id.startsWith("run")) {
        it.price = { runGroomed: 2000 }[id];
        it.pricePerHa = { runGroomed: 1000 }[id];
        it.monthlyPerHa = { runGroomed: 150 }[id];
        // contract 33: the Run tile's options (SkiRunFees / SkiRunUpkeepRates steps)
        Object.assign(it, { naturalPrice: -1, naturalPerHa: -1, gunsPrice: -1, gunsPerHa: -1, gunsMonthlyPerHa: -1, lightsPrice: -1, lightsPerHa: -1, lightsMonthlyPerHa: -1 });
        if (id === "runGroomed") Object.assign(it, { naturalPrice: 500, naturalPerHa: 250, gunsPrice: 2000, gunsPerHa: 3000, gunsMonthlyPerHa: 350,
          lightsPrice: 2000, lightsPerHa: 3000, lightsMonthlyPerHa: 300 });
      } else if (id.startsWith("lift")) {
        it.costPerKm = { lift: 180000, liftDetachable: 420000, liftGondola: 650000, liftTram: 900000 }[id];
        it.monthly = { lift: 1200, liftDetachable: 2600, liftGondola: 3800, liftTram: 5200 }[id];
        it.monthlyPerKm = { lift: 400, liftDetachable: 800, liftGondola: 1100, liftTram: 1500 }[id];
      } else if (id.startsWith("snowShed")) {
        Object.assign(it, { cost: -1, monthly: -1, costPerKm: { snowShed08: 125000, snowShed16: 187500, snowShed24: 250000 }[id], monthlyPerKm: -1 });
      } else if (id === "safetyFence" || id === "ropeLine") {
        // r26: C# sends a net's price per km in costPerKm / monthlyPerKm (SkiResortHubUISystem ReadItemValues, case Fence). Both shipped
        // fences are free (piece cost 0), so 0 / 0 draws no rows. o.fencePriced is a sample price (a road-like one) to see the rows.
        it.cost = -1; it.monthly = -1;
        it.costPerKm = o.fencePriced ? 24000 : 0;
        it.monthlyPerKm = o.fencePriced ? 500 : 0;
      } else {
        it.cost = { sign: 25000, lodge: 180000, lodgeHut: 60000, lodgeMid: 320000, lodgeSummit: 540000, lodgeGrand: 1400000, busDepot: 60000, busStation: 100000,
          school: 260000, patrolHut: 45000, patrolHQ: 210000, groomingShed: 60000, pumpHouse: 45000, avalancheCannon: 25000, baseStation: 150000, topStation: 120000,
          baseStationDetachable: 380000, topStationDetachable: 300000, baseStationGondola: 520000, topStationGondola: 440000,
          baseStationTram: 900000, topStationTram: 760000 }[id] ?? -1;
        it.monthly = it.cost > 0 ? Math.round(it.cost / 80) : -1;
      }
      return it;
    });
  }

  const city = { known: true, daysPerYear: 365, scaleK: 4, backcountryPct: 40, ticketPrice: 65, ticketAuto: false, snowGating: true,
    snowmakingMarginC: 2, snowVisualsOff: false, tourismOverhaul: false, realisticWorkplaces: false,
    tripPlanner: "", tripPlannerBlocksSkiDays: false, passShare: 50, passPrice: 260, month: 1,
    // Contract 50 (T226 / T225): Ash Flat's 2.9 % of a 10 % cap, a day mean of 2,430 tourists.
    tourismBonusPct: 4.73, tourismBonusSumPct: 2.93, tourismBonusCapPct: 10, touristsDayMean: 2430,
    // Contract 57 (1.0.3 R3-B): a December winter, its season starts in July (the pass sale window: August to November).
    seasonFirstMonth: 7, parkDistrictBuildings: 0 };

  const SIGN = E(101), SIGN2 = E(102);
  const runs = [
    { entity: E(201), name: "Ash Flat Meadow", kind: 0, bound: true, lengthM: 1420, dropM: 210, areaM2: 84000, sign: SIGN, ordinal: 1, customName: true, number: 1, band: 1, gradePct: 15, steepestPct: 22, approx: false, member: true, served: true, servedBy: E(301), valueFull: 1.0, bandValue: 1.0, sizeFactor: 1.1, typeFactor: 1.0, servedFactor: 1.0, gunSpacingM: 0, lightSpacingM: 0, paidSteps: 4, trailKind: 1, signsOff: false, closed: false },
    { entity: E(202), name: "Trail 2", kind: 1, bound: true, lengthM: 2180, dropM: 480, areaM2: 126000, sign: SIGN, ordinal: 2, customName: false, number: 0, band: 2, gradePct: 24, steepestPct: 38, approx: false, member: true, served: true, servedBy: E(301), valueFull: 1.6, bandValue: 1.4, sizeFactor: 1.3, typeFactor: 1.2, servedFactor: 1.0, gunSpacingM: 50, lightSpacingM: 0, paidSteps: 12, trailKind: 1, signsOff: false, closed: false },
    { entity: E(203), name: "North Face", kind: 3, bound: true, lengthM: 1760, dropM: 610, areaM2: 61000, sign: SIGN, ordinal: 3, customName: true, number: 3, band: 3, gradePct: 38, steepestPct: 55, approx: true, member: true, served: false, servedBy: NULL, valueFull: 1.9, bandValue: 1.8, sizeFactor: 1.0, typeFactor: 0.9, servedFactor: 0.5, gunSpacingM: -1, lightSpacingM: -1, paidSteps: 0, trailKind: 2, signsOff: true, closed: false },
    { entity: E(204), name: "Trail 4", kind: 2, bound: true, lengthM: 960, dropM: 140, areaM2: 38000, sign: SIGN, ordinal: 4, customName: false, number: 0, band: 1, gradePct: 11, steepestPct: 19, approx: false, member: true, served: true, servedBy: E(302), valueFull: 0.8, bandValue: 1.0, sizeFactor: 0.8, typeFactor: 1.1, servedFactor: 1.0, gunSpacingM: 90, lightSpacingM: 90, paidSteps: 28, trailKind: 0, signsOff: false, closed: false },
    { entity: E(205), name: "Cat Track", kind: 4, bound: true, lengthM: 2400, dropM: 90, areaM2: 24000, sign: SIGN, ordinal: 5, customName: false, number: 0, band: 0, gradePct: 4, steepestPct: 8, approx: false, member: true, served: true, servedBy: E(302), valueFull: 0.2, bandValue: 0.2, sizeFactor: 1.0, typeFactor: 0.5, servedFactor: 1.0, gunSpacingM: 60, lightSpacingM: 0, paidSteps: 0, trailKind: 3, signsOff: false, closed: false },
    { entity: E(206), name: "Trail 6", kind: 0, bound: false, lengthM: 640, dropM: 95, areaM2: 19000, sign: NULL, ordinal: 6, customName: false, number: 0, band: -1, gradePct: 0, steepestPct: 0, approx: true, member: false, served: false, servedBy: NULL, valueFull: 0, bandValue: 0, sizeFactor: 0, typeFactor: 0, servedFactor: 0, gunSpacingM: 0, lightSpacingM: 0, paidSteps: 0, trailKind: 0, signsOff: false, closed: false },
  ];
  // no loose trail end in the base fixture (Null hosts)
  for (const r of runs) { r.joinTop = NULL; r.joinBottom = NULL; r.roadCost = r.trailKind === 1 || r.trailKind === 2 ? 1840 : -1; r.digCost = r.roadCost < 0 ? -1 : 0; r.refund = 18400; r.undo = false; r.climbM = 0; r.easier = false; }
  const runLive = [
    { entity: E(201), openState: 2, openFactor: 1.0, snowPct: 92, snowEstimated: false, valueNow: 1.0, costMonth: 4600, snowDepthCm: 180, gunWhy: 1, snowGap: 0, runEnd: 1, thinM: 0, thinCount: 0, icyM: 120, hazard: 0, hazardUntilMin: -1, hazardLevel: -1 },
    { entity: E(202), openState: 2, openFactor: 1.0, snowPct: 100, snowEstimated: false, valueNow: 1.6, costMonth: 17600, snowDepthCm: 240, gunWhy: 2, snowGap: 0, runEnd: 1, thinM: 0, thinCount: 0, icyM: 0, hazard: 0, hazardUntilMin: -1, hazardLevel: -1 },
    { entity: E(203), openState: 1, openFactor: 0.5, snowPct: 61, snowEstimated: true, valueNow: 0.95, costMonth: 0, snowDepthCm: -1, gunWhy: 0, snowGap: 0, runEnd: 1, thinM: 340, thinCount: 3, icyM: 0, hazard: 0, hazardUntilMin: -1, hazardLevel: -1 },
    { entity: E(204), openState: 0, openFactor: 0, snowPct: 63, snowEstimated: false, valueNow: 0, costMonth: 3600, snowDepthCm: 130, gunWhy: 3, snowGap: 1, runEnd: 2, thinM: 0, thinCount: 0, icyM: 0, hazard: 0, hazardUntilMin: -1, hazardLevel: -1 },
    { entity: E(205), openState: 2, openFactor: 1.0, snowPct: 90, snowEstimated: false, valueNow: 0.2, costMonth: 480, snowDepthCm: 95, gunWhy: 4, snowGap: 0, runEnd: 1, thinM: 80, thinCount: 1, icyM: 0, hazard: 0, hazardUntilMin: -1, hazardLevel: -1 },
    { entity: E(206), openState: -1, openFactor: 0, snowPct: 0, snowEstimated: true, valueNow: 0, costMonth: 0, snowDepthCm: -1, gunWhy: 0, snowGap: 0, runEnd: 0, thinM: 0, thinCount: 0, icyM: 0, hazard: 0, hazardUntilMin: -1, hazardLevel: -1 },
  ];
  // contract 113: what the pumps and the groomers do for a trail (nothing limits it here)
  for (const l of runLive) Object.assign(l, { gunPct: l.gunWhy === 1 ? 100 : 0, gunPlace: 0, groomWhy: 0, groomPct: 100 });
  const lifts = [
    { entity: E(301), top: E(311), sign: SIGN, name: "Meadow Quad", customName: true, state: 0, sections: 3, towers: 14, chairs: 62, chairsRiding: 62, gaps: 0, towersRemoved: 0, lengthM: 1680, riseM: 470, horizontalM: 1612, alignKnown: true, alignOffsetM: 0.4, alignYawDeg: 1.2, capacityPerHour: 2400, hasBase: true, hasTop: true, powered: true, counted: true, status: 0, rideTimeS: 420, runsServed: 2, costMonth: 3900, billedReduced: false, type: "detachable", seats: 4, speedMps: 5.0, lastRideMin: 963, costRunning: 3900, costClosed: 390, billedClosed: false, reaches: true },
    { entity: E(302), top: E(312), sign: SIGN, name: "Lift 2", customName: false, state: 2, sections: 2, towers: 7, chairs: 28, chairsRiding: 0, gaps: 0, towersRemoved: 0, lengthM: 940, riseM: 160, horizontalM: 926, alignKnown: true, alignOffsetM: 0.1, alignYawDeg: 0.3, capacityPerHour: -1, hasBase: true, hasTop: true, powered: false, counted: true, status: 1, rideTimeS: 400, runsServed: 2, costMonth: 1600, billedReduced: true, type: "fixedGrip", seats: 2, speedMps: 2.3, lastRideMin: 1150, costRunning: 6400, costClosed: 640, billedClosed: false, reaches: true },
    { entity: E(303), top: E(313), sign: SIGN, name: "Lift 3", customName: false, state: 3, sections: 1, towers: 3, chairs: 0, chairsRiding: 0, gaps: 1, towersRemoved: 0, lengthM: 520, riseM: 300, horizontalM: 424, alignKnown: false, alignOffsetM: 0, alignYawDeg: 0, capacityPerHour: 0, hasBase: true, hasTop: false, powered: false, counted: false, status: 3, rideTimeS: 0, runsServed: 0, costMonth: 0, billedReduced: false, type: "gondola", seats: 8, speedMps: 6.0, lastRideMin: -1, costRunning: -1, costClosed: -1, billedClosed: false, reaches: false },
  ];
  const resorts = [
    { sign: SIGN, kind: 0, name: "Ash Flat", customName: true, runs: 5, catTracks: 1, rated: 4, flat: 0, green: 2, euGreen: 1, blue: 1, black: 1, doubleBlack: 0, areaM2: 333000, verticalM: 610, verticalApprox: false, lodges: 3, freeLodges: 1, liftRows: 3, liftLengthM: 3140, capacityPerHour: 2400, ratedPerHour: 4200 },
    { sign: SIGN2, kind: 0, name: "Resort 2", customName: false, runs: 0, rated: 0, flat: 0, green: 0, euGreen: 0, blue: 0, black: 0, doubleBlack: 0, areaM2: 0, verticalM: 0, verticalApprox: true, lodges: 0, freeLodges: 0, liftRows: 0, liftLengthM: 0, capacityPerHour: 0, ratedPerHour: 0 },
    // C# always sends the Not linked row last (bindings.ts ResortRow.kind). Run 6 is bound to no sign, so that row counts 1 run
    // and the header selector lists it.
    { sign: NULL, kind: 1, name: "", customName: false, runs: 1, rated: 0, flat: 0, green: 0, euGreen: 0, blue: 0, black: 0, doubleBlack: 0, areaM2: 19000, verticalM: 95, verticalApprox: true, lodges: 0, freeLodges: 0, liftRows: 0, liftLengthM: 0, capacityPerHour: 0, ratedPerHour: 0 },
  ];
  // The receipt numbers are self-consistent (SkiResortScore.cs:468, 495): S = (4.55 + 21 + 12) x 1.15 x 1.2 = 51.82,
  // terrain = 4 x sqrt(S) = 28.8, full = 18 + 28.8 = 47, attraction = 46.8 x 0.94 = 44. city.month 1 = February.
  const snowReport = { known: true, baseM: 1220, summitM: 1980, tempKnown: true, baseTempC: -1.4, summitTempC: -9.0, baseDepthCm: 85, summitDepthCm: 162,
    baseNew24Cm: 4, summitNew24Cm: 21, baseSeasonCm: 212, summitSeasonCm: 544, seasonFirstMonth: 10, baseSnowNow: 1, summitSnowNow: 2 };
  const live = {
    sign: SIGN, status: 3, runsOpen: 4, runsPartly: 1, snowEstimated: false, snowPct: 88, snowDepthCm: 64, seasonHint: 1, topTempKnown: true, topTempC: -6,
    attraction: 44, attractionFull: 47, attractionHeld: false, lodgesActive: 2, summer: false, lodgePart: 18, terrain: 28.8, runsValue: 4.55, runsValueFull: 5.5, openSharePct: 83,
    liftsValue: 21, liftsComplete: 2, liftsCounted: 2, varietyMultiplier: 1.15, verticalMultiplier: 1.2, scoreVerticalM: 610, efficiencyPct: 94, sharePct: 61,
    estKnown: true, estTourists: 1240, nextStep: 0, thisMonthSinceLoad: true, lastMonthFull: true,
    guestsThisMonth: 3860, touristsThisMonth: 2410, touristGroupsThisMonth: 640, residentsThisMonth: 1450, paidThisMonth: 3300, unpaidThisMonth: 360, freeThisMonth: 200, ticketsThisMonth: 3300,
    guestsLastMonth: 5120, touristsLastMonth: 3300, touristGroupsLastMonth: 880, residentsLastMonth: 1820, paidLastMonth: 4500, ticketsLastMonth: 4500,
    ticketGate: 0, ticketIncomeMonth: 214500, ticketPaidMonth: 3300, ticketIncomeEstimated: false,
    costGroomingMonth: 4000, costSnowmakingMonth: 5700, costLightsMonth: 1100, costCatTracksMonth: 1000, haNatural: 6.1, haGroomed: 26.7, haSnowmaking: 16.4, haLit: 3.8, haCatTracks: 2.0,
    liftCostMonth: 5500, liftsBilled: 2, liftsBilledReduced: 1, buildingsMonth: 9800, wagesMonth: 31200, jobs: 64, jobsFilled: 58,
    netMonth: 138600, netEstimated: false,
    skiDaysState: 6, skiDaysThisMonth: 2410, skiDaysLastMonth: 3300, skiDaysSent: 2600, skiDaysSentCar: 1900, skiDaysSentNoCar: 700, skiDaysNow: 310, skiDaysCap: 480, skiDaysLimit: 2, skiDaysPowderPct: 35,
    lodgeBest: "lodgeMid", lodgeExtra: 1, luxuryIgnored: 0, schoolValue: 12, patrolledRuns: 3, priceTolerance: 20, lodgeSpendMonth: 46000,
    passesSoldSeason: 420, passIncomeSeason: 126000, passHoldersThisMonth: 390, passHoldersLastMonth: 410, priceTurnedThisMonth: 14, priceTurnedLastMonth: 22, lessonsThisMonth: 120, lessonsLastMonth: 160, lessonIncomeMonth: 9600,
    passesPreSeason: 85, passIncomePreSeason: 25500, cityIncomeEst: 390000,
    // Contract 40 (icon scheme, DECISIONS 620): every VARIETY_BAND bit set, the vertical at the full bonus.
    varietyBands: 7, verticalShortM: 0,
    // Contract 48 (T212): every band and a cat track count while open.
    bandsWhenOpen: 15,
    // (2 % + 2 lift lines x 0.25 + 3 lodge points x 0.25 + 2 stars) x 90 % open = 4.73 %; one merged hotel.
    bonusPct: 4.73, bonusSizePct: 3.25, bonusLiftLines: 2, bonusTierPoints: 3, bonusStars: 2, bonusOpenSharePct: 90,
    hotelGuests: 1240, hotelRented: 482, hotelRooms: 1029,
    // Contract 53 (T237 / T238): nothing closed for the off-season.
    lodgesOffSeason: 0, schoolOffSeason: false,
    // Contract 59 (T267)
    passesSoldMonth: 0,
    // Contract 62 (T284): the area follows the Options defaults (ticket 65, pass 260 on the 1.0.3 calendar). February = season month 7:
    // this season's sale ran (locked), the winter is December to March (positions 5..9), 40 % of it left.
    areaTicket: 65, ticketOwn: false, ticketWaits: false, areaLesson: 98, lessonDefault: 98, lessonOwn: false, passEarly: 260, passRisePct: 15, passSaleMask: 0x1e, passRiseMask: 0x8,
    passNextEarly: 260, passNextRisePct: 15, passNextSaleMask: 0x1e, passNextRiseMask: 0x8, planOwn: false, planOwnEarly: false, planLocked: true, planOnDefault: true,
    passNow: 0, passDemandPct: -1, valueLeftPct: 40, seasonMonth: 7, seasonFirstMonth: 7, winterStart: 5, winterEnd: 9,
    // Contract 48 (T200): the snow report, a 760 m vertical, the summit below freezing, a storm in the last day.
    snowReport,
    // Contract 77 (1.1 Welcome Sign fold): the sign alone, as its info panel shows it (a staffing and a power factor, 14 of 20 jobs), and
    // the receipt's sum before the root: 4 x sqrt(51.82) = 28.8 (the terrain above).
    signPanel: { efficiencyPct: 81, jobs: 20, filled: 14, eduJobs: [4, 8, 6, 2, 0], eduFilled: [4, 6, 3, 1, 0], upkeepMonth: 2400, wagesMonth: 11200,
      factors: [{ factor: "Staffing", pct: -12, result: 88 }, { factor: "ElectricitySupply", pct: -7, result: 81 }] },
    terrainSum: 51.82, partLodge: 5, partTrails: 22, partLifts: 18, partSchool: 6, partParks: 4, hazardsOn: false, dangerLevel: -1, dangerCause: 0, patrolCoveragePct: -1,
    // Contract 89 (r15): closures in the Trails and Lifts tiles. Lift 2 has no power, so it takes no riders (the tile reads 1 / 3)
    // and adds no capacity (C# HubRules.LiftCapacityShown / LiftCapacityNow): the area's 2,400/h is Meadow Quad's alone
    runsClosed: 0, liftsClosed: 1, catTracksOpen: 1, catTracksPartly: 0, catTracksClosed: 0,
    // Contract 92 (r23/hub): the street of a cut-off area (none in the base scenarios)
    cutOffRoad: "",
    // Contract 102 (r152): lifts held for the season in summer (none in the base scenarios)
    liftsHeld: 0,
    // Contract 103: the lodge base's season (0 full: the area is open for skiing)
    lodgeSeason: 0,
    outOfHours: false,
    // Contract 114: the sunset rule (a December day at 47 degrees north)
    dark: false, unlitOpenMin: 540, unlitCloseMin: 972,
    openSeason: true, seasonOpen: 10, seasonClose: 4, seasonOwn: false, seasonMapOpen: 10, seasonMapClose: 4, seasonOver: false,
    // a small hill (attraction 44): a day is worth 1, its passes in force and their limit
    dayWorthPct: 100, passLimit: 430, passesInForce: 420, passLimitBy: 1, passTicket: 65, seasonPassTicket: 65, passSeasonPct: 100, skiDaysRoom: 480,
    budgets: [144, 72, 63, 117, 108, 99, 90, 207, 26, 7, 8, 8, 7, 7, 8, 29],
  };
  const live2 = Object.assign({}, live, { terrainSum: 0, partLodge: 0, partTrails: 0, partLifts: 0, partSchool: 0, partParks: 0, signPanel: { efficiencyPct: -1, jobs: 0, filled: 0, eduJobs: [0, 0, 0, 0, 0], eduFilled: [0, 0, 0, 0, 0], upkeepMonth: -1, wagesMonth: -1, factors: [] }, bonusPct: 0, bonusSizePct: 0, bonusLiftLines: 0, bonusTierPoints: 0, bonusStars: 0, bonusOpenSharePct: 0, hotelGuests: -1, hotelRented: -1, hotelRooms: -1, sign: SIGN2, status: 0, runsOpen: 0, runsPartly: 0, snowPct: 0, attraction: 0, attractionFull: 0, lodgesActive: 0, estKnown: false, estTourists: 0, nextStep: 1, netMonth: 0, skiDaysState: 3, guestsThisMonth: 0, ticketIncomeMonth: 0 });
  const problems = [
    { sign: SIGN, code: 5, severity: 2, subject: E(302), subjectTop: E(312), name: "Lift 2", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 51, buildItem: "" },   // B5b: attraction 44 -> 51 powered
    { sign: SIGN, code: 6, severity: 2, subject: E(303), subjectTop: E(313), name: "Lift 3", count: 1, pct: 0, factor: "", more: 0, detail: 1, ifFixed: 4, buildItem: "liftGondola" },
    { sign: SIGN, code: 12, severity: 1, subject: E(203), subjectTop: NULL, name: "North Face", count: 1, pct: 50, factor: "served", more: 0, detail: 0, ifFixed: 3, buildItem: "lift" },
    { sign: SIGN, code: 15, severity: 1, subject: NULL, subjectTop: NULL, name: "", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 2, buildItem: "" },
    { sign: SIGN, code: 21, severity: 1, subject: E(401), subjectTop: NULL, name: "Day Lodge", count: 1, pct: 0, factor: "", more: 0, detail: 300, ifFixed: 0, buildItem: "" },
    { sign: SIGN2, code: 9, severity: 2, subject: NULL, subjectTop: NULL, name: "", count: 0, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 0, buildItem: "runGroomed" },
  ];
  // `history`: 30 months for Ash Flat (Sep 2024 .. Feb 2027, month in progress last). Those months have a winter peak, +15 % a year,
  // a two-month gap (Mar-Apr 2026), one partial month (Oct 2025) and the July season boundaries. It also has 10 months for
  // "Resort 2", which started in May 2026 (First). Flags: HISTORY_FLAG in bindings.ts.
  const WINTER = [1.0, 1.0, 0.8, 0.45, 0.15, 0.1, 0.12, 0.12, 0.15, 0.25, 0.55, 0.9];   // Jan .. Dec
  function historyOf(sign, firstKey, n, scale, opts) {
    const o = opts || {};
    const h = { sign, firstMonthKey: firstKey, seasonFirstMonth0: 6, flags: [], tourists: [], residents: [], skiDays: [], ticketsPaid: [], ticketIncome: [], lodgeIncome: [],
      passIncome: [], lessonIncome: [], liftCost: [], runCost: [], buildingsCost: [], wagesCost: [], attraction: [], snowPct: [], snowDepthCm: [] };
    const push = (m) => { for (const k of Object.keys(m)) h[k].push(m[k]); };
    for (let i = 0; i < n; i++) {
      const key = firstKey + i, month = key % 12;
      if (o.gap && o.gap.includes(key)) {
        push({ flags: 16, tourists: 0, residents: 0, skiDays: -1, ticketsPaid: 0, ticketIncome: 0, lodgeIncome: 0, passIncome: 0, lessonIncome: 0,
          liftCost: 0, runCost: 0, buildingsCost: -1, wagesCost: -1, attraction: -1, snowPct: -1, snowDepthCm: -1 });
        continue;
      }
      const current = i === n - 1, share = current ? 0.45 : 1;
      const f = WINTER[month], g = 1 + 0.15 * (i / 12);
      const t = Math.round(3300 * f * g * scale * share), r = Math.round(1800 * (0.3 + 0.7 * f) * g * scale * share);
      const paid = Math.round(0.85 * (t + r));
      push({
        flags: (i === 0 ? 64 : 0) | (current ? 129 : 0) | (o.partial && o.partial.includes(key) ? 1 : 0),
        tourists: t, residents: r, skiDays: f > 0.3 ? Math.round(t * 0.9) : Math.round(t * 0.5), ticketsPaid: paid, ticketIncome: paid * 65,
        lodgeIncome: Math.round((t + r) * 9), passIncome: Math.round(({ 8: 40000, 9: 60000, 10: 30000, 11: 10000 }[month] || 0) * g * scale * share),
        lessonIncome: Math.round(t * 0.04) * 80, liftCost: Math.round((i < 6 ? 3900 : 5500) * share), runCost: Math.round((f > 0.3 ? 29400 : 4400) * scale * share),
        buildingsCost: Math.round(9800 * share), wagesCost: Math.round(31200 * share), attraction: Math.round((30 + 14 * f + i * 0.3) * (scale < 1 ? 0.4 : 1)),
        snowPct: Math.round(f > 0.3 ? 70 + 25 * f : 5 + 40 * f),
        // contract 15: the depth with the coverage (deep in midwinter, a few cm in summer). One early month is unknown (an element stored before contract 15)
        snowDepthCm: key === firstKey + 3 ? -1 : Math.round(f > 0.3 ? 30 + 90 * f : 4 * f),
      });
    }
    return h;
  }
  const NOW_KEY = 2027 * 12 + 1;   // February 2027 = city.month 1
  const history = [
    historyOf(SIGN, NOW_KEY - 29, 30, 1, { gap: [2026 * 12 + 2, 2026 * 12 + 3], partial: [2025 * 12 + 9] }),
    historyOf(SIGN2, 2026 * 12 + 4, 10, 0.2),
  ];
  // Each live row's Net rows ARE its area's month in progress in `history` (C# HistoryAddProgress takes them from the
  // ResortLive row). So the Finances tile = the Finances view's Net = History's last bar. Rates stay (buildingsMonth 9800,
  // wagesMonth 31200 x monthShare 0.45 = 4410 / 14040, historyOf's rounding). netMonth = sum of income rows - sum of cost rows.
  function moneyFrom(l, h) {
    const i = h.flags.length - 1;
    // The first area has a Ski Bus Stop 5.1 km from its lodge. The bus runs from November to May, and History has its bill in the lift cost (C# m_LiftCost).
    const stop = h.sign === SIGN, m = (h.firstMonthKey + i) % 12, bus = stop && (m >= 10 || m <= 4) ? Math.min(h.liftCost[i], 1364) : 0;
    const rows = { ticketsThisMonth: h.ticketIncome[i], lodgeIncomeMonth: h.lodgeIncome[i], lessonIncomeMonth: h.lessonIncome[i],
      passIncomeMonth: h.passIncome[i], passesSoldMonth: Math.round(h.passIncome[i] / 1100), passIncomePreMonth: 0, liftChargedMonth: h.liftCost[i] - bus, runCostMonth: h.runCost[i],
      busChargedMonth: bus, depots: stop ? 1 : 0, busGuestsMonth: bus > 0 ? 684 : 0, busBillMonth: bus > 0 ? 3030 : 0,
      buildingsSoFar: h.buildingsCost[i], wagesSoFar: h.wagesCost[i], monthShare: 0.45 };
    // contract 38: the two sides C# sends with it (HubRules.IncomeMonth / CostsMonth)
    rows.incomeMonth = rows.ticketsThisMonth + rows.lodgeIncomeMonth + rows.lessonIncomeMonth + rows.passIncomeMonth;
    rows.costsMonth = rows.liftChargedMonth + rows.runCostMonth + rows.buildingsSoFar + rows.wagesSoFar + rows.busChargedMonth;
    rows.netMonth = rows.incomeMonth - rows.costsMonth;
    return Object.assign(l, rows, { netEstimated: false });
  }
  moneyFrom(live, history[0]);
  moneyFrom(live2, history[1]);
  const h8 = historyOf(SIGN, NOW_KEY - 95, 96, 1, { gap: [2026 * 12 + 2, 2026 * 12 + 3], partial: [2025 * 12 + 9] });   // 8 years

  // R3-A (1.0.3, look): one whole ski season (Jul .. Jun, the last month in progress) built from season totals, so the revenue chart can be
  // shown on real numbers. Totals spread over the months by the winter curve (passes by their sale months, buildings and wages flat); each
  // total is exact. "Corwen year" = PASS-3 Part A (income 1.09M, costs 1.97M, a loss); "profit season" = an invented good year.
  function spreadTotal(total, weights) {
    const sum = weights.reduce((a, b) => a + b, 0), out = weights.map((w) => Math.floor((total * w) / sum));
    out[out.length - 1] += total - out.reduce((a, b) => a + b, 0);
    return out;
  }
  function seasonOf(sign, firstKey, inc, cost, guests) {
    const h = { sign, firstMonthKey: firstKey, seasonFirstMonth0: 6, flags: [], tourists: [], residents: [], skiDays: [], ticketsPaid: [], ticketIncome: [], lodgeIncome: [],
      passIncome: [], lessonIncome: [], liftCost: [], runCost: [], buildingsCost: [], wagesCost: [], attraction: [], snowPct: [], snowDepthCm: [] };
    const months = Array.from({ length: 12 }, (_, i) => (firstKey + i) % 12);
    const win = months.map((m) => WINTER[m]), pass = months.map((m) => ({ 8: 40, 9: 60, 10: 30, 11: 10 }[m] || 0)), flat = months.map(() => 1);
    const col = {
      tourists: spreadTotal(guests.tourists, win), residents: spreadTotal(guests.residents, win), ticketIncome: spreadTotal(inc.tickets, win),
      lodgeIncome: spreadTotal(inc.lodge, win), lessonIncome: spreadTotal(inc.lessons, win), passIncome: spreadTotal(inc.passes, pass),
      liftCost: spreadTotal(cost.lifts, win), runCost: spreadTotal(cost.runs, win), buildingsCost: spreadTotal(cost.buildings, flat), wagesCost: spreadTotal(cost.wages, flat),
    };
    for (let i = 0; i < 12; i++) {
      const f = win[i];
      h.flags.push((i === 0 ? 64 : 0) | (i === 11 ? 129 : 0));
      for (const k of Object.keys(col)) h[k].push(col[k][i]);
      h.skiDays.push(Math.round(col.tourists[i] * (f > 0.3 ? 0.9 : 0.5)));
      h.ticketsPaid.push(Math.round(col.ticketIncome[i] / 65));
      h.attraction.push(Math.round(40 + 14 * f)); h.snowPct.push(Math.round(f > 0.3 ? 70 + 25 * f : 5 + 40 * f)); h.snowDepthCm.push(Math.round(f > 0.3 ? 30 + 90 * f : 4 * f));
    }
    return h;
  }
  const JUL26 = 2026 * 12 + 6;
  const hCorwen = seasonOf(SIGN, JUL26, { tickets: 460000, passes: 215000, lodge: 205000, lessons: 211000 },
    { lifts: 427000, runs: 53000, buildings: 713000, wages: 776000 }, { tourists: 5237, residents: 1144 });
  const hProfit = seasonOf(SIGN, JUL26, { tickets: 1050000, passes: 700000, lodge: 520000, lessons: 330000 },
    { lifts: 360000, runs: 62000, buildings: 560000, wages: 610000 }, { tourists: 9200, residents: 2300 });

  const glade = { available: true, active: false, level: 4, treeLine: false, reason: "" };

  // The Quick runs tool (contract 17, treesCost since 18) is closed by default. The "Quick runs open" case below has a preview with trees on (every row drawn).
  const quickRuns = { available: true, active: false, reason: "", phase: "Region", corners: 0, areaM2: 0, maxAreaM2: 1000000, verticalM: 0,
    regionState: "Open", progress: 0, kinds: 3, choices: [], choiceEdited: false, runs: 0, enabled: 0, tracks: 0, count: [0, 0, 0, 0, 0], euGreen: 0, target: [0, 0, 0, 0, 0], fee: 0,
    skiers: 0, variety: false, status: "", warnings: [], unbound: 0, clusters: [], batchRuns: 0, notice: "", trees: false, treeLevel: 4, treeLine: -1, groundMin: 0,
    groundMax: 0, group: 0, species: -1, speciesNames: [], speciesGroups: [], plant: 0, remove: 0, treesUndo: 0,
    buildDone: 0, buildTotal: 0, planting: false, treesDone: 0, treesTotal: 0, treesCost: 0, rejects: [0, 0, 0, 0, 0, 0, 0, 0], sitePercent: -1, siteTier: 0,
    // The plan (empty while no plan shows). Contract 42: no Lifts / Mix / Way home knob fields, the cat tracks counted apart
    pods: [], planLifts: [],
    plan: { liftsProposed: 0, liftsPinned: 0, runKm: 0, trackKm: 0, runKmPerKm2: 0, deadEnds: 0, mountainMix: [0, 0, 0, 0, 0], sitePods: 0, siteGreenHome: 0, siteBenchHa: 0 },
    // R1-d (contract 41): the plan sheet and the lift queue (empty: no plan yet)
    sheet: { rows: [], running: false, index: 0, total: 0, stopping: false, toBuild: 0, unbuilt: 0, built: 0, cost: 0, notice: "" } };
  const quickPreview = Object.assign({}, quickRuns, { active: true, phase: "Preview", corners: 6, areaM2: 812000, verticalM: 640, regionState: "Ok",
    runs: 12, enabled: 11, tracks: 5, count: [0, 3, 5, 3, 0], euGreen: 1, target: [0, 0, 0, 0, 0], fee: 1840000, skiers: 2350, variety: true,
    warnings: ["SkiResort.Tooltip.QUICK_WARN[OverWater]", "SkiResort.Tooltip.QUICK_WARN[Renumber]",
      "SkiResort.Tooltip.QUICK_WARN[NoSignSome]"], unbound: 3,
    clusters: [{ label: "SkiResort.Tooltip.QUICK_CLUSTER", runs: 7 }, { label: "SkiResort.Tooltip.QUICK_POD[Beginner]", runs: 2 },
      { label: "SkiResort.Tooltip.QUICK_POD[MidStation]", runs: 2 }], trees: true, treeLine: 1820, groundMin: 1210, groundMax: 1850,
    speciesNames: ["AlderTree01", "BirchTree01", "PineTree01", "SpruceTree01"], speciesGroups: [1, 1, 0, 0], plant: 3120, remove: 140, treesCost: 131040, rejects: [18, 15, 9, 3, 0, 0, 1, 0], sitePercent: 62, siteTier: 4 });   // the longest verdict (Beyond): the layout test's worst case

  // A Resort Planner plan (v2): four pods (one without a lift), two proposals and one pinned lift. It uses the longest class / verdict texts, every
  // pod's runs and bands, one lift switched off, the Lifts knob at Auto and Way home on Green.
  // Contract 42 (round R2-b): a sheet row also says how its line builds (flagged / waits) and holds the flagged tower of a built line
  const sheetRow = (key, name, typeKey, lengthM, riseM, cost, on, state, step, reasonKey, extra) => Object.assign({ key, name, typeKey, lengthM, riseM, cost, on, state, step, reasonKey,
    flagged: false, waits: false, overLimitTowers: 0, overLimitTower: -1, overLimitAlongM: 0, overLimitBendDeg: 0, overLimitCapDeg: 0, need: 0, station: NULL }, extra);
  const podRow = (id, letter, cls, runs, kept, count, liftId, homeKey, on, tracks) => ({ id, key: -1000 - id, letter, classKey: "SkiResort.Tooltip.QUICK_CLASS[" + cls + "]",
    runs, enabledRuns: kept, tracks: tracks === undefined ? 3 : tracks, count, euGreen: Math.floor((count[1] | 0) / 2), skiers: kept * 210, fee: kept * 160000, on, liftId, homeKey });
  const liftRow = (id, origin, ordinal, typeKey, pod, lengthM, riseM, serves, homeKey, on, fit) => ({ id, key: 500 + id, origin, ordinal, typeKey, pod, lengthM, riseM,
    cost: origin ? 0 : 2400000 + id * 300000, serves, startsNearTop: 3, homeKey, flagged: fit === "flagged", waits: fit === "waits", overLimitTowers: fit === "flagged" ? 1 : fit === "waits" ? 2 : 0, on });
  // The plans to pick from: a real scan's maps (Jackson Hole, tests/AutoGenBatch rf-choices), the city cannot pay for the largest
  const planMaps = [
    ["M68 192L252 192L252 8L68 8Z","M164 48L159 50L156 54L152 57L148 60L144 63L139 65L136 67M165 48L170 48L175 48L180 48L184 47","","M136 67L136 72L140 75L143 79L147 82L150 86L154 89L157 93L161 96L164 100L164 104M162 44L162 49L165 53L168 58L171 62L174 66L178 69L180 74L184 77L185 82L186 87L186 92L185 97L183 102L180 106L177 110L174 114L170 117L167 116M149 54L145 57L149 60L152 64L154 69L157 73L161 76L164 79","M184 47L187 51L191 54L194 58L199 60L202 60","","","M183 149L164 48"],
    ["M68 192L252 192L252 8L68 8Z","M93 23L98 25L94 28L90 31L95 33L95 38L91 41L91 46L92 51L93 56L95 61L90 63L90 68L95 70L92 74L97 76L102 76L107 76L112 76M97 23L101 20L105 17L110 17L115 15L120 13L125 11L130 9L131 9M92 107L96 104L100 100L105 99L105 99M164 48L159 50L156 54L152 57L148 60L144 63L139 65L136 67M165 48L170 48L175 48L180 48L184 47M80 13L76 16L73 20L70 24L70 29L70 34L69 37M86 80L85 85L84 90L81 95L80 96M85 17L89 20L92 23","","M105 98L107 103L111 106L114 110L117 114L121 117L124 121L128 124L131 128L135 131L138 135L141 138M136 67L136 72L140 75L143 79L147 82L150 86L154 89L157 93L161 96L164 100L164 104M162 44L162 49L165 53L168 58L171 62L174 66L178 69L180 74L184 77L185 82L186 87L186 92L185 97L183 102L180 106L177 110L174 114L170 117L167 116M149 54L145 57L149 60L152 64L154 69L157 73L161 76L164 79","M184 47L187 51L191 54L194 58L199 60L202 60M97 64L97 69L97 74L100 78L103 82L107 85L110 89L114 92L117 96L121 99L125 102L128 106L132 109L135 113L139 116L142 120L146 123L151 125L154 128M102 76L107 78L110 82L114 85L117 89L121 92L125 96L129 100L133 104L137 108L141 112L145 116L149 120L152 123","M131 9L136 9L141 9L145 12L149 16L152 20L155 24L159 27L162 31L165 35L168 39L171 43L171 48L171 53L175 56L178 60L182 63L187 65L192 65L197 66L202 67L207 67L212 68L215 72L215 77L215 82L216 87L217 92L220 96L223 100L225 105L223 110L220 114L216 117L211 118L209 123L206 127L203 131L199 134L199 139L197 144L193 147L188 149L183 149L180 149M80 96L82 101L86 104L90 107L95 108L100 108L102 108M86 74L86 79L90 82L94 85L98 88L99 89M82 89L83 94L87 97L92 98L96 101L101 103M82 10L85 14L89 17L92 21L94 26L95 31L95 36L95 41L96 46L99 50L102 54L106 57L110 60L114 63L119 64L123 67L127 70L130 74L134 77L137 81L141 84L144 88L148 91L151 95L155 99L159 102L162 106L162 111L162 116L161 121L158 125L155 127M72 21L74 26L78 29L82 32L86 35L90 38L93 41M70 35L74 39L77 43L81 46L85 50L89 54L91 59L91 64L94 68L95 70M78 14L82 17L85 21L87 26L88 31L88 35M107 9L110 13L115 13L119 16L123 19L128 22L132 25L136 28L137 33L139 38L142 42L145 46L148 50L152 53L155 57L159 60L162 64L164 69L164 74L166 79L167 84L167 89L168 94L168 99L168 104L168 109L167 114L165 116M121 43L124 39L129 38L132 42L133 47L133 52L134 57L137 62L139 67L143 71L146 75L150 78L153 82L157 85L160 89L164 92L166 93M111 76L115 79L118 83L122 86L125 90L129 93L132 97L136 100L139 104L143 107L146 111L150 114L153 118L156 122L156 124","M69 37L69 42L70 47L73 51L76 55L79 59L80 64L83 68L87 71L91 75L95 78L98 82L101 86L101 91L101 96L102 101L104 106L107 110L111 113L114 117L118 120L121 124L125 127L128 131L132 134L135 138L140 140L145 139L146 139","M154 125L93 23M183 149L164 48M106 16L80 13"],
    ["M68 192L252 192L252 8L68 8Z","M93 23L98 25L94 28L90 31L95 33L95 38L91 41L91 46L92 51L93 56L95 61L90 63L90 68L95 70L92 74L97 76L102 76L107 76L112 76M93 24L90 28L86 31L84 36L85 41L85 46L87 51L91 55L92 57M93 59L93 60M96 62L93 66L91 69M89 70L86 74L86 74M97 23L101 20L105 17L110 17L115 15L120 13L125 11L130 9L131 9M96 38L99 43L103 47L107 50L112 51L116 48L119 44L121 43M89 51L90 53M91 53L92 54M96 58L97 60M98 63L97 64M97 35L100 39L104 42L107 46L109 47M97 23L100 19L102 14L105 10L107 9M90 108L94 111L98 115L103 117L108 117L113 118L118 118L123 118L128 118L133 118L138 119L143 120L148 122L144 125L139 125L134 125L129 125L124 125L119 125L114 125L109 125L104 125L99 125L94 126L89 128L85 131L80 132L79 137L79 142L79 147L79 152L76 156L74 157M74 158L75 153L70 152L70 150M92 107L96 104L100 100L105 99L105 99M72 159L72 164L72 166M140 11L140 16L143 20L147 17L152 16L157 18L162 20L167 20L172 20L176 17L178 14M141 11L146 12L150 9L155 10L158 14L163 12L167 9M168 19L172 16L174 14M148 18L151 22L150 23M137 20L132 21L135 25L137 26M164 48L159 50L156 54L152 57L148 60L144 63L139 65L136 67M165 48L170 48L175 48L180 48L184 47M162 48L157 49L152 52L149 54M80 13L76 16L73 20L70 24L70 29L70 34L69 37M86 80L85 85L84 90L81 95L80 96M82 86L82 89M132 23L133 28L133 33L130 37L128 42L128 47L128 52L128 57L128 62L127 67L123 71L123 71M85 17L89 20L92 23M169 54L172 58L175 62L179 65L182 69L185 74L187 79L189 84L189 89L188 94L187 99L185 104L182 109L179 113L176 117L171 120L166 122L162 125L157 125L152 125L152 125M142 17L141 19M139 21L134 22L139 24L144 24L143 29L142 34L144 39L147 44L151 47L153 50M158 53L163 54L168 54L168 54","","M105 98L107 103L111 106L114 110L117 114L121 117L124 121L128 124L131 128L135 131L138 135L141 138M136 67L136 72L140 75L143 79L147 82L150 86L154 89L157 93L161 96L164 100L164 104M162 44L162 49L165 53L168 58L171 62L174 66L178 69L180 74L184 77L185 82L186 87L186 92L185 97L183 102L180 106L177 110L174 114L170 117L167 116M149 54L145 57L149 60L152 64L154 69L157 73L161 76L164 79","M165 20L168 24L172 27L175 31L175 36L175 36M173 14L177 17L180 21L185 22L190 22L195 22L200 23L205 23L209 25M178 14L183 16L188 17L193 17L198 17L203 17L208 17L209 17M184 47L187 51L191 54L194 58L199 60L202 60M97 64L97 69L97 74L100 78L103 82L107 85L110 89L114 92L117 96L121 99L125 102L128 106L132 109L135 113L139 116L142 120L146 123L151 125L154 128M102 76L107 78L110 82L114 85L117 89L121 92L125 96L129 100L133 104L137 108L141 112L145 116L149 120L152 123M150 23L152 28L154 33L155 38L156 43L156 48L158 53L161 57L164 61L167 65L168 70L168 75L168 77M137 26L142 27L145 31L148 35L151 39L154 42M71 150L74 154L78 157L81 161L85 164L88 168L92 171L95 175L99 178L102 182L106 185L108 190L109 191M69 152L69 157L69 162L74 163L79 165L82 169L86 172L89 176L93 179L98 181L101 185L104 188M72 166L71 171L76 173L81 175L84 179L88 182L91 186L95 189L100 191L105 191L107 191M123 71L126 75L129 79L133 82L136 86L140 89L143 93L147 96L150 100L154 103L157 107L160 111L159 116L157 118","M131 9L136 9L141 9L145 12L149 16L152 20L155 24L159 27L162 31L165 35L168 39L171 43L171 48L171 53L175 56L178 60L182 63L187 65L192 65L197 66L202 67L207 67L212 68L215 72L215 77L215 82L216 87L217 92L220 96L223 100L225 105L223 110L220 114L216 117L211 118L209 123L206 127L203 131L199 134L199 139L197 144L193 147L188 149L183 149L180 149M152 9L153 14L154 19L156 21M167 9L172 9L177 9L182 10L187 12L192 13L197 13L202 13L207 13L211 16L212 21L210 26L207 30L206 35L205 40L205 45L205 50L205 51M80 96L82 101L86 104L90 107L95 108L100 108L102 108M86 74L86 79L90 82L94 85L98 88L99 89M85 83L86 88L91 91L95 94L98 98L99 98M82 89L83 94L87 97L92 98L96 101L101 103M82 10L85 14L89 17L92 21L94 26L95 31L95 36L95 41L96 46L99 50L102 54L106 57L110 60L114 63L119 64L123 67L127 70L130 74L134 77L137 81L141 84L144 88L148 91L151 95L155 99L159 102L162 106L162 111L162 116L161 121L158 125L155 127M72 21L74 26L78 29L82 32L86 35L90 38L93 41M70 35L74 39L77 43L81 46L85 50L89 54L91 59L91 64L94 68L95 70M78 14L82 17L85 21L87 26L88 31L88 35M107 9L110 13L115 13L119 16L123 19L128 22L132 25L136 28L137 33L139 38L142 42L145 46L148 50L152 53L155 57L159 60L162 64L164 69L164 74L166 79L167 84L167 89L168 94L168 99L168 104L168 109L167 114L165 116M121 43L124 39L129 38L132 42L133 47L133 52L134 57L137 62L139 67L143 71L146 75L150 78L153 82L157 85L160 89L164 92L166 93M84 9L89 9L94 9L99 9L104 9L105 10M123 13L127 10L130 14L131 19L132 21M111 76L115 79L118 83L122 86L125 90L129 93L132 97L136 100L139 104L143 107L146 111L150 114L153 118L156 122L156 124M99 63L103 66L106 70L110 73L112 75","M160 14L161 19L162 24L164 29L168 32L171 36L175 39L178 43L180 48L180 53L181 58L185 61L187 63M162 13L167 13L170 17L174 20L177 24L180 28L183 32L187 35L190 39L194 42L198 46L202 49L203 54L204 59L207 63L209 65M69 37L69 42L70 47L73 51L76 55L79 59L80 64L83 68L87 71L91 75L95 78L98 82L101 86L101 91L101 96L102 101L104 106L107 110L111 113L114 117L118 120L121 124L125 127L128 131L132 134L135 138L140 140L145 139L146 139M74 18L78 22L81 27L82 29M97 28L101 31L104 35L105 40L110 41L115 43L119 46L124 47L127 51L131 54L132 56","M154 125L93 23M143 139L90 108M219 116L140 11M183 149L164 48M107 189L79 132M106 16L80 13"],
  ];
  const planChoice = (size, picked, lifts, count, euGreen, price, skiers, tooDear, waits = 0) => ({ size, picked, lifts, trails: count.reduce((a, b) => a + b, 0), count, euGreen, price, skiers, tooDear, waits, map: planMaps[size] });
  const planChoices = [planChoice(0, false, 1, [0, 3, 1, 0, 0], 2, 240665, 780, false), planChoice(1, true, 3, [0, 4, 3, 11, 1], 3, 776258, 3420, false),
    planChoice(2, false, 6, [0, 4, 12, 17, 5], 3, 1547456, 6150, true, 1)];
  const quickPlan = Object.assign({}, quickPreview, { clusters: [], trees: false, choices: planChoices,
    pods: [podRow(0, "A", "Beginner", 4, 4, [0, 2, 2, 0, 0], 0, "SkiResort.Tooltip.QUICK_VERDICT[Green]", true, 4),
      podRow(1, "B", "Intermediate", 5, 5, [0, 0, 3, 2, 0], 1, "SkiResort.Tooltip.QUICK_VERDICT[Download]", false, 7),
      podRow(2, "C", "Advanced", 3, 3, [0, 0, 1, 1, 1], 2, "SkiResort.Tooltip.QUICK_VERDICT[DoubleBlack]", true, 2),
      podRow(3, "D", "Expert", 2, 2, [0, 0, 0, 1, 1], -1, "", true, 6)],
    planLifts: [liftRow(0, 0, 1, "detachable", 0, 1320, 540, 7, "SkiResort.Tooltip.QUICK_VERDICT[Green]", true),
      liftRow(1, 0, 2, "gondola", 1, 2480, 780, 9, "SkiResort.Tooltip.QUICK_VERDICT[Download]", false, "flagged"),
      liftRow(2, 1, 1, "fixedGrip", 2, 640, 210, 4, "SkiResort.Tooltip.QUICK_VERDICT[DoubleBlack]", true)],
    plan: { liftsProposed: 2, liftsPinned: 1, runKm: 14.6, trackKm: 6.2, runKmPerKm2: 18.2, deadEnds: 0, mountainMix: [0, 22, 38, 40, 0], sitePods: 0, siteGreenHome: 0, siteBenchHa: 0 },
    // the sheet of the fresh plan: both proposals, the second one switched off (the lifts total counts the first only)
    sheet: { rows: [sheetRow(500, "P1", "detachable", 1320, 540, 2400000, true, "Proposed", "", ""), sheetRow(501, "P2", "gondola", 2480, 780, 2700000, false, "Proposed", "", "")],
      running: false, index: 0, total: 0, stopping: false, toBuild: 1, unbuilt: 2, built: 0, cost: 2400000, notice: "" } });

  // R1-d (contract 41): the plan sheet, with the planner closed or open in the Region step. A row is a lift the planner proposed. The WHY keys
  // are the longest reasons (a station spot outside the city's land, a lift tool closed before the line).
  const WHY = (g) => "SkiResort.Tooltip.QUICK_LIFT_WHY[" + g + "]";
  const sheetOf = (rows, extra) => Object.assign({ rows, running: false, index: 0, total: 0, stopping: false,
    toBuild: rows.filter((r) => r.on && r.state !== "Built").length, unbuilt: rows.filter((r) => r.state !== "Built").length,
    built: rows.filter((r) => r.state === "Built").length,
    cost: rows.filter((r) => r.on && r.state !== "Built").reduce((a, r) => a + r.cost, 0), notice: "" }, extra);
  // Every state: built, building now, waiting for its turn, refused (the longest top reason), waiting in the lift tool, stations placed after a
  // closed lift tool, a lift switched off. The queue is at lift 2 of 3.
  const sheetRows = [
    sheetRow(600, "P1", "detachable", 1320, 540, 2400000, true, "Built", "", "", { overLimitTowers: 1, overLimitTower: 7, overLimitAlongM: 640, overLimitBendDeg: 41.2, overLimitCapDeg: 32 }),
    sheetRow(601, "P2", "gondola", 2480, 780, 5200000, true, "StationsPlaced", "building", ""),
    sheetRow(602, "P3", "fixedGrip", 640, 210, 900000, true, "Proposed", "queued", ""),
    sheetRow(603, "P4", "tram", 3100, 910, 8800000, true, "Refused", "", WHY("TOP_LAND")),
    sheetRow(604, "P5", "detachable", 1800, 620, 3100000, true, "NeedsFitting", "", WHY("PLAN_CLEARANCE")),
    sheetRow(605, "P6", "fixedGrip", 520, 140, 700000, true, "StationsPlaced", "", WHY("LINE_ABANDONED")),
    sheetRow(606, "P7", "fixedGrip", 700, 180, 800000, false, "Proposed", "", ""),
    sheetRow(607, "P8", "detachable", 1500, 480, 2700000, true, "Proposed", "", "", { flagged: true }),
    sheetRow(608, "P9", "gondola", 2100, 700, 4300000, true, "Proposed", "", "", { waits: true }),
    // Task 2c-l / 2d-l: the plan's reason and tower before the build, and a waiting row with its tower after it
    sheetRow(609, "P10", "detachable", 1300, 500, 2900000, true, "Proposed", "", "", { flagged: true, overLimitTowers: 1, overLimitTower: 1, overLimitAlongM: 30, overLimitBendDeg: 34.5, overLimitCapDeg: 32 }),
    sheetRow(610, "P11", "gondola", 1450, 710, 4200000, true, "Proposed", "", WHY("PLAN_TRAIN"), { waits: true, overLimitTowers: 1, overLimitTower: 8, overLimitAlongM: 1425, overLimitBendDeg: 48.9, overLimitCapDeg: 40 }),
    sheetRow(611, "P12", "detachable", 990, 260, 2100000, true, "Proposed", "", WHY("PLAN_LOW"), { waits: true }),
    sheetRow(612, "P13", "detachable", 1320, 500, 2900000, true, "NeedsFitting", "", WHY("PLAN_TRAIN"), { overLimitTowers: 1, overLimitTower: 7, overLimitAlongM: 1270, overLimitBendDeg: 50.9, overLimitCapDeg: 32 }),
  ];
  const quickSheetRunning = Object.assign({}, quickRuns, { sheet: sheetOf(sheetRows, { running: true, index: 2, total: 3 }) });
  const quickSheetStopping = Object.assign({}, quickRuns, { active: true, phase: "Region", corners: 0, canPlanAround: true, sheet: sheetOf(sheetRows, { running: true, index: 2, total: 3, stopping: true }) });
  const quickSheetIdle = Object.assign({}, quickRuns, { sheet: sheetOf([
    sheetRow(610, "P1", "detachable", 1320, 540, 2400000, true, "NeedsFitting", "", WHY("PLAN_TRAINS")),
    sheetRow(611, "P2", "gondola", 2480, 780, 5200000, true, "Refused", "", WHY("MONEY")),
    sheetRow(612, "P3", "fixedGrip", 640, 210, 900000, true, "Proposed", "", ""),
  ], { notice: "SkiResort.Tooltip.QUICK_LIFTS_NOTICE[RunsBusy]" }) });
  // Built, and the bases without power: E(301) is the Meadow Quad's base station, the others are in no lift row (their plan names)
  const quickSheetBuilt = Object.assign({}, quickRuns, { sheet: sheetOf([
    sheetRow(620, "P1", "detachable", 1320, 540, 2400000, true, "Built", "", "", { need: 1, station: E(301) }),
    sheetRow(621, "P2", "gondola", 2480, 780, 5200000, true, "Built", "", "", { need: 2, station: E(302) }),
    sheetRow(622, "P3", "fixedGrip", 640, 210, 900000, true, "Built", "", "", { need: 0, station: E(303) }),
  ], {}) });
  const quickSheetNext8 = Object.assign({}, quickRuns, { sheet: sheetOf(Array.from({ length: 8 }, (_, i) =>
    sheetRow(630 + i, "P" + (i + 1), "detachable", 1320, 540, 2400000, true, "Built", "", "", { need: 1, station: E(i < 3 ? 301 + i : 630 + i) })), {}) });
  const quickSheetFed = Object.assign({}, quickRuns, { sheet: sheetOf([sheetRow(620, "P1", "detachable", 1320, 540, 2400000, true, "Built", "", "", { station: E(301) })], {}) });

  // R2-b (contract 42): a runs-first plan at its largest. 15 lifts (each with its own group of runs, the longest class text), "Other runs", cat tracks
  // counted apart, two lifts that build with a flagged tower and two that wait for a hand fit. The sheet of the same plan: every state again, two built
  // lines with a flagged tower, a proposed row that builds flagged, one that waits, and a wait for two or more towers over their limit (PLAN_TRAINS).
  const TYPES15 = ["detachable", "gondola", "fixedGrip", "tram", "detachable"];
  const CLASS15 = ["Intermediate", "Beginner", "Advanced", "Expert", "Intermediate"];
  const VERDICT15 = ["Green", "Blue", "Black", "DoubleBlack", "Download"];
  const FIT15 = { 3: "flagged", 8: "flagged", 5: "waits", 12: "waits" };
  const pods15 = Array.from({ length: 15 }, (_, i) => podRow(i, String.fromCharCode(65 + i), CLASS15[i % 5], 4 + (i % 4), 4 + (i % 4) - (i === 6 ? 1 : 0), [0, 1 + (i % 3), 1 + (i % 2), i % 3, 0], i,
    "SkiResort.Tooltip.QUICK_VERDICT[" + VERDICT15[i % 5] + "]", i !== 9, 2 + (i % 6)));
  pods15.push(podRow(15, "P", "Intermediate", 11, 11, [0, 3, 5, 3, 0], -1, "", true, 14));
  const lifts15 = Array.from({ length: 15 }, (_, i) => liftRow(i, 0, i + 1, TYPES15[i % 5], i, 520 + ((i * 397) % 2600), 140 + ((i * 131) % 800), 3 + (i % 9),
    "SkiResort.Tooltip.QUICK_VERDICT[" + VERDICT15[i % 5] + "]", i !== 9, FIT15[i]));
  const quickPlan15 = Object.assign({}, quickPreview, { clusters: [], trees: false, choices: planChoices, choiceEdited: true, runs: 73, enabled: 69, tracks: 98, count: [0, 19, 31, 19, 0], euGreen: 8, fee: 31840000, skiers: 9150,
    pods: pods15, planLifts: lifts15, plan: { liftsProposed: 15, liftsPinned: 0, runKm: 41.8, trackKm: 22.6, runKmPerKm2: 4.6, deadEnds: 0, mountainMix: [0, 24, 41, 35, 0], sitePods: 0, siteGreenHome: 0, siteBenchHa: 0 },
    sheet: sheetOf(lifts15.map((l) => sheetRow(700 + l.id, "P" + (l.id + 1), l.typeKey, l.lengthM, l.riseM, l.cost, l.on, "Proposed", "", "", { flagged: l.flagged, waits: l.waits })), {}) });
  const flag = (tower, along, bend) => ({ overLimitTowers: 1, overLimitTower: tower, overLimitAlongM: along, overLimitBendDeg: bend, overLimitCapDeg: 32 });
  const sheet15 = Array.from({ length: 15 }, (_, i) => sheetRow(700 + i, "P" + (i + 1), TYPES15[i % 5], 520 + ((i * 397) % 2600), 140 + ((i * 131) % 800), 2400000 + i * 300000, i !== 9, "Proposed", "", ""));
  sheet15[0] = sheetRow(700, "P1", "detachable", 1320, 540, 2400000, true, "Built", "", "", flag(7, 640, 41.2));
  sheet15[1] = sheetRow(701, "P2", "gondola", 2480, 780, 5200000, true, "Built", "", "");
  sheet15[2] = sheetRow(702, "P3", "fixedGrip", 640, 210, 900000, true, "Built", "", "", flag(12, 1380, 38));
  sheet15[3] = sheetRow(703, "P4", "tram", 3100, 910, 8800000, true, "Proposed", "building", "");
  sheet15[4] = sheetRow(704, "P5", "detachable", 1800, 620, 3100000, true, "Proposed", "queued", "");
  sheet15[5] = sheetRow(705, "P6", "gondola", 2100, 700, 4300000, true, "NeedsFitting", "", WHY("PLAN_TRAINS"));
  sheet15[6] = sheetRow(706, "P7", "fixedGrip", 520, 140, 700000, true, "Refused", "", WHY("TOP_LAND"));
  sheet15[7] = sheetRow(707, "P8", "detachable", 1500, 480, 2700000, true, "Proposed", "", "", { flagged: true });
  sheet15[8] = sheetRow(708, "P9", "gondola", 2300, 650, 4100000, true, "Proposed", "", "", { waits: true });
  const quickSheet15 = Object.assign({}, quickRuns, { sheet: sheetOf(sheet15, {}) });

  // contract 29: the car spaces per road lodge (Guests view, under the folds): Ash Flat two lodges, the big resort four (one not counted
  // yet reads "–"). The Hut, the Summit and off-road lodges have no row. Contract 30: the big resort's two Chalets are numbered.
  // Contract 31: a custom name shows instead of the tier word. Ash Flat's A-frame has a short one, the big resort's Chalet 2 has one of 64 characters
  // (the game's rename field takes 64, and this name was typed there in the 2026-11-02 round), so the layout test sees the longest name a
  // player can type.
  // Contract 86 (r12): areaSpaces, the area's spaces each counted once (the big resort's lodges share lots: 1,412, not the rows' 2,472).
  const lodgeParking = [
    { sign: SIGN, lodge: E(401), item: "lodgeMid", carSpaces: 124, areaSpaces: 124, number: 0, name: "" },
    { sign: SIGN, lodge: E(402), item: "lodge", carSpaces: 0, areaSpaces: 124, number: 0, name: "Eagle's Nest" },
    { sign: E(105), lodge: E(411), item: "lodgeGrand", carSpaces: 1260, areaSpaces: 1412, number: 0, name: "" },
    { sign: E(105), lodge: E(412), item: "lodgeMid", carSpaces: 86, areaSpaces: 1412, number: 1, name: "" },
    { sign: E(105), lodge: E(414), item: "lodgeMid", carSpaces: 1126, areaSpaces: 1412, number: 2,
      name: "Grand Mountain Hospitality Warming Hut and Apres Ski Lounge Inns" },
    { sign: E(105), lodge: E(413), item: "lodge", carSpaces: -1, areaSpaces: 1412, number: 0, name: "" },
  ];
  // contract 82 (1.1 T351b): lunchLink (a lift station within reach), lunches (started today) and lunchOn (the Options switch). Ash Flat: the Chalet and
  // Eagle's Nest linked with lunches, the roadless Hut linked (lunches come here), the big resort's Summit roadless and not linked, its Hut linked.
  // contract 79 (1.1 T345b): the Lodge seats fold above the car spaces, one row per active own lodge, road or not. Ash Flat: the Chalet at 125 of
  // 200 (18 skiers at lunch, fullest 171 at 12:40), Eagle's Nest over full (112 of 100), the roadless Hut empty. The big resort: a Grand at 604 of
  // 300 (the widest value: skiers over the town cap), the two Chalets (one with the 64 character name), a lodge not read yet (seats, inside "–"),
  // the roadless Summit and Hut. The road rows keep the order of lodgeParking.
  const seat = (sign, lodge, item, o) => Object.assign({ sign, lodge, item, number: 0, name: "", road: true, seats: -1, inside: -1, skiers: -1,
    fullest: -1, fullestMin: -1, sinceLoad: false, perMonth: -1, lunchLink: false, lunches: 0, lunchOn: true }, o);
  const lodgeSeats = [
    seat(SIGN, E(401), "lodgeMid", { seats: 200, inside: 125, skiers: 18, fullest: 171, fullestMin: 760, perMonth: 2310, lunchLink: true, lunches: 248 }),
    seat(SIGN, E(402), "lodge", { name: "Eagle's Nest", seats: 100, inside: 112, skiers: 9, fullest: 112, fullestMin: 785, perMonth: 640, lunchLink: true, lunches: 90 }),
    seat(SIGN, E(403), "lodgeHut", { road: false, seats: 55, inside: 0, skiers: 0, perMonth: 0, lunchLink: true, lunches: 0 }),
    seat(E(105), E(411), "lodgeGrand", { seats: 300, inside: 604, skiers: 410, fullest: 604, fullestMin: 790, sinceLoad: true, perMonth: 11420, lunchLink: true, lunches: 410 }),
    seat(E(105), E(412), "lodgeMid", { number: 1, seats: 200, inside: 86, skiers: 30, fullest: 140, fullestMin: 735, sinceLoad: true, perMonth: 1980, lunchLink: true, lunches: 30 }),
    seat(E(105), E(414), "lodgeMid", { number: 2, name: "Grand Mountain Hospitality Warming Hut and Apres Ski Lounge Inns", seats: 200,
      inside: 200, skiers: 64, fullest: 200, fullestMin: 722, sinceLoad: true, perMonth: 3890, lunchLink: true, lunches: 64 }),
    seat(E(105), E(413), "lodge", { seats: 100 }),
    seat(E(105), E(415), "lodgeSummit", { road: false, seats: 135, inside: 0, skiers: 0, sinceLoad: true, perMonth: 15, lunchLink: false, lunches: 0 }),
    seat(E(105), E(416), "lodgeHut", { road: false, seats: 55, inside: 4, skiers: 0, fullest: 9, fullestMin: 701, sinceLoad: true, perMonth: 112, lunchLink: true, lunches: 12 }),
  ];
  // City buildings used as lodges: Ash Flat one counted and one too far from the runs, the big resort a counted one with a long name, and one
  // in no area (the Not linked view).
  const usedLodges = [
    { sign: SIGN, building: E(431), name: "Landhaus Dresden", tier: 2, state: 0, monthly: 4200 },
    { sign: SIGN, building: E(432), name: "City Park", tier: 0, state: 2, monthly: 0 },
    { sign: E(105), building: E(433), name: "Grand Mountain Hospitality Warming Hut and Apres Ski Lounge Inns", tier: 4, state: 0, monthly: 11500 },
    { sign: NULL, building: E(434), name: "Botanical Garden", tier: 1, state: 1, monthly: 0 },
  ];
  // Contract 95 (r30 buildings): the Buildings view, every building of an area in C#'s order (BuildingRowRules.Compare): own lodges by entity,
  // merged ones by name, the school, patrol huts then the HQ (one kind, by entity), the depot. The lodge entities are lodgeSeats' and
  // lodgeParking's, so the folds join. Ash Flat: the Chalet (open), Eagle's Nest (over its seats: Full), the roadless Hut, City Park (too far:
  // Not counted), Landhaus Dresden (merged, open), the school, two patrol huts (numbered; the second closed for the off-season), the HQ
  // switched off, the depot. The big resort: six lodges (the 64 character name, the not-read-yet lodge switched off), its merged lodge, a
  // school, a hut and a destroyed depot. Not linked: the Botanical Garden (merged, no area) and a patrol hut. Resort 2 has none.
  const bRow = (sign, building, kind, item, o) => Object.assign({ sign, building, kind, item, number: 0, name: "", street: "", state: 0, tier: -1, merge: -1, monthly: 0, jobs: -1, staff: -1, carried: 0, units: 0, idle: 0 }, o);
  const bMerged = (m, state) => bRow(m.sign, m.building, 4, "", { name: m.name, state, tier: m.tier, merge: m.state, monthly: m.monthly });
  const buildings = [
    bRow(SIGN, E(401), 0, "lodgeMid", { jobs: 17, staff: 15, carried: 9 }),
    bRow(SIGN, E(402), 0, "lodge", { name: "Eagle's Nest", jobs: 4, staff: 4 }),
    bRow(SIGN, E(403), 0, "lodgeHut"),
    bMerged(usedLodges[1], 4),
    bMerged(usedLodges[0], 0),
    bRow(SIGN, E(441), 1, "school", { jobs: 6, staff: 5 }),
    bRow(SIGN, E(442), 2, "patrolHut", { number: 1 }),
    bRow(SIGN, E(443), 2, "patrolHut", { number: 2, state: 1 }),
    bRow(SIGN, E(444), 2, "patrolHQ", { state: 2 }),
    bRow(SIGN, E(445), 3, "busDepot"),
    bRow(E(105), E(411), 0, "lodgeGrand", { jobs: 34, staff: 31, carried: 18 }),
    bRow(E(105), E(412), 0, "lodgeMid", { number: 1, jobs: 8, staff: 8 }),
    bRow(E(105), E(413), 0, "lodge", { state: 2 }),
    bRow(E(105), E(414), 0, "lodgeMid", { number: 2, name: "Grand Mountain Hospitality Warming Hut and Apres Ski Lounge Inns" }),
    bRow(E(105), E(415), 0, "lodgeSummit"),
    bRow(E(105), E(416), 0, "lodgeHut"),
    bMerged(usedLodges[2], 0),
    bRow(E(105), E(451), 1, "school", { jobs: 6, staff: 6 }),
    bRow(E(105), E(452), 2, "patrolHut"),
    bRow(E(105), E(453), 3, "busDepot", { state: 3 }),
    bMerged(usedLodges[3], 4),
    bRow(NULL, E(461), 2, "patrolHut"),
  ];
  // The building card (ResortCardRules): a line is [slot, fact, a, b]. The offer: a landmark near the trails, before the click.
  const cardLines = (rows) => rows.map(([slot, fact, a, b, c]) => ({ slot, fact, a: a || 0, b: b || 0, c: c || 0 }));
  const cardOf = (kind, lines, o) => Object.assign({ kind, building: E(435), area: "Ash Flat", item: "", action: 0, payable: true, lines: cardLines(lines), bus: [] }, o);
  const cardHidden = cardOf(0, [], { building: NULL, area: "" });
  const cardOffer = cardOf(2, [[0, 7, 2, 720], [0, 8], [0, 9, 61, 68], [2, 12, 410000], [2, 13, 4200]], { action: 1 });
  // The hotels within the walk of a lodge: three of Ash Flat (one is full, one is used as a lodge), one of the big resort with a long name.
  const hotels = [
    { sign: E(105), building: E(471), name: "Grand Mountain Hospitality Warming Hut and Apres Ski Lounge Inns", rented: 212, rooms: 640, people: 498, skiing: 131 },
    { sign: SIGN, building: E(472), name: "Hotel Edelweiss", rented: 96, rooms: 96, people: 230, skiing: 88 },
    { sign: SIGN, building: E(473), name: "Landhaus Dresden", rented: 310, rooms: 560, people: 801, skiing: 204 },
    { sign: SIGN, building: E(474), name: "Valley Inn", rented: 76, rooms: 373, people: 209, skiing: 0 },
  ];
  // Contract 118: the legend of the avalanche areas. The colors are a copy of C#'s AvalancheZoneColors (the game sends them); test-hub-rules T-legend.2 compares them.
  const avalancheLegend = (shown, computing) => ({ shown, computing: !!computing, small: "#ffdb40", large: "#e64521", veryLarge: "#540a5c" });
  // The skier card: doing = C# SkierDoing, placeKind = SKIER_PLACE, ticket = C# SkierTicket.
  const skierCardHidden = { shown: false, level: 0, flags: 0, doing: 0, placeKind: 0, place: NULL, placeTop: NULL, placeName: "", rides: 0, verticalM: 0, whole: false, ticket: 0, lesson: false, favorite: NULL, favoriteName: "" };
  const skierCard = (o) => Object.assign({}, skierCardHidden, { shown: true, level: 2, doing: 6, placeKind: 1, place: E(301), placeName: "Black Birch", rides: 7, verticalM: 2310, whole: true, ticket: 1,
    favorite: E(302), favoriteName: "Long Meadow" }, o);
  const snowCardHidden = { shown: false, report: Object.assign({}, snowReport, { known: false }) };
  // contract 64 (1.1 L3): the custody riders of Ash Flat's lifts. C# lists names only for the open lift (the mock's ridersOpen sets it).
  // Meadow Quad: 300 in line at 2,400/h = 450 s, longer than its 420 s ride (the Long flag on the In line row); its base loads 2 lifts (LQ6).
  // Lift 2: Close lift on, 6 skiers still riding to the top (Closing, the caution word), 9 skiing down after it (contract 65).
  const cn = (name) => ({ __Type: "names.CustomName", name });
  const liftRiders = { ready: true, sign: SIGN, open: NULL, more: 334,
    lifts: [
      { entity: E(301), chair: 38, line: 300, held: 3, way: 12, skiing: 152, wait: 3, closed: false, service: 0, shared: 2, topEnd: 1, closedWhy: 0, opensMin: -1, feed: 0 },
      { entity: E(302), chair: 6, line: 0, held: 0, way: 0, skiing: 9, wait: 0, closed: true, service: 1, shared: 1, topEnd: 2, closedWhy: 0, opensMin: -1, feed: 0 },
      { entity: E(303), chair: 0, line: 0, held: 0, way: 0, skiing: 0, wait: 0, closed: false, service: 0, shared: 1, topEnd: 3, closedWhy: 0, opensMin: -1, feed: 0 },
    ],
    riders: [
      { entity: E(901), name: cn("Maximiliana Oberhollenzer-Featherstonehaugh"), state: 1, level: 1, flags: 0 },
      { entity: E(902), name: cn("Ana Silva"), state: 1, level: -1, flags: 0 },
      { entity: E(903), name: cn("Jonas Berg"), state: 2, level: 3, flags: 3 },
      { entity: E(904), name: cn("Lea Novak"), state: 0, level: 0, flags: 1 },
    ] };
  // Contract 70 (1.1 T6): the trail map, closed in every scenario but the trail map ones at the end of this file.
  const trailMapClosed = { open: false, ready: false, minX: 0, minZ: 0, sizeM: 0, grid: 96, shade: "", relief: "", reliefMinX: 0, reliefMinZ: 0, reliefSizeM: 0,
    reliefLayers: 0, view: 0, pano: "", panoState: 0, panoAzDeg: 0, panoBusy: false, panoArea: 0, panoWanted: 0, panoMask: 0, panoCanEdit: false, panoEdited: false, panoStyle: 0, panoAreas: [], panoNames: [], summitM: -1, baseM: -1, numbersOn: true, exportState: 0, exportFile: "", exportList: "",
    exportFail: 0, trails: [], lifts: [], spots: [], more: 0, bases: [], places: [], lotSpaces: 0, streetSpaces: 0 };
  // Contract 66 (1.1 T5): the old-run conversion card. Hidden (phase 0) in every scenario but the three at the end of this file.
  const convertNone = { phase: 0, open: false, runs: 0, done: 0, total: 0, corridors: 0, networks: 0, bowls: 0, lost: 0, trails: 0, refund: 0,
    bandsKept: 0, featuresDropped: 0, backupFailed: false, backupName: "", undone: false, trailsLost: 0, refused: false, rows: [], more: 0 };
  // Contract 76 (1.1 T342) day ledger: Ash Flat on a busy day (a missing blue line, three events and two more), Resort 2 an empty day.
  // Event subjects: lift events name the base station (LiftRow.entity), trail events the trail.
  const dayYesterday = { known: true, sinceLoad: false, skiers: 1180, rides: 6120, verticalM: 2210000, lessons: 96, levelsGained: 14, lunches: 540 };
  const dayAsh = { sign: SIGN, sinceLoad: false, skiers: 1342, skiersCapped: false, levels: [412, 538, 301, 91], noLevel: [0, 96, 12, 0], missingLevel: 1,
    boarders: 287, residents: 498, tourists: 844, rides: 6874, verticalM: 2483000, lessons: 108, levelsGained: 17, lunches: 612, busiestLodge: E(401), busiestLodgeLunches: 248, busiestLodgePeak: 96, busiestLodgeMin: 745,
    busiestLift: E(301), busiestRides: 4210,
    lineLift: E(301), lineN: 412, lineMinute: 642, lastBoardMinute: 963, groomed: 3, groomable: 4, openTrails: 4, newSnowCm: 21, yesterday: dayYesterday,
    events: [
      { kind: 2, minute: 905, count: 0, subject: E(302), name: cn("Lift 2") },
      { kind: 9, minute: 781, count: 0, subject: E(950), name: cn("Lea Novak") },
      { kind: 1, minute: 664, count: 0, subject: E(302), name: cn("Lift 2") },
    ], moreEvents: 2 };
  const dayEmpty = (sign) => ({ sign, sinceLoad: true, skiers: 0, skiersCapped: false, levels: [0, 0, 0, 0], noLevel: [0, 0, 0, 0], missingLevel: -1,
    boarders: 0, residents: 0, tourists: 0, rides: 0, verticalM: 0, lessons: 0, levelsGained: 0, lunches: 0, busiestLodge: NULL, busiestLodgeLunches: 0, busiestLodgePeak: 0, busiestLodgeMin: -1,
    busiestLift: NULL, busiestRides: 0, lineLift: NULL, lineN: -1,
    lineMinute: -1, lastBoardMinute: -1, groomed: -1, groomable: 0, openTrails: 0, newSnowCm: -1,
    yesterday: { known: false, sinceLoad: false, skiers: 0, rides: 0, verticalM: 0, lessons: 0, levelsGained: 0, lunches: 0 }, events: [], moreEvents: 0 });
  const skiDay = { ready: true, areas: [dayAsh, dayEmpty(SIGN2)] };
  const residentSkiers = { known: true, seasonKnown: true, rows: 5120, onSkis: 3870, skiedThisSeason: 2140, lessonThisSeason: 310, movedUp: 655, grewUp: 412,
    advancedPlus: 905, localAdvanced: 88 };
  // Contract 100 (r114): the Signs dock. C# offers the grading scheme's markers and the hazard signs; a sign costs 50.
  const SIGNS_NA = ["naGreen", "naBlue", "naBlack", "naDouble", "caution", "slow", "merge"];
  const SIGNS_EU = ["euGreen", "euBlue", "euRed", "euBlack", "euRoute", "caution", "slow", "merge"];
  const signTool = (kinds, active) => ({ active: active || "", kinds, costs: kinds.map(() => 50) });
  // contract 113: grooming sheds and pump houses. No area has one in the base; the "shed and pump house" scenarios below do.
  const operations = { needed: true, notice: false, startMonth: 9, open: true, gunSeason: true, groomerBuy: 45000, groomerSell: 22500, groomerUpkeep: 750,
    pumpBuy: 40000, pumpSell: 20000, pumpUpkeep: 1000, canBuyGroomer: true, canBuyPump: true, areas: [] };
  const NO_FACTS = { lengthM: -1, heightM: -1, towers: -1, cost: -1, perHour: -1, why: "", band: -1, gradePct: -1, about: false, built: 0, ground: [], grades: [], bands: [], pieces: 0 };
  /** The side view C# sends (TrailSideRules): `pcts` = the grade of each 60 m, drawn in parts of 12 m. */
  const sideOf = (pcts) => {
    const grades = pcts.flatMap((p) => [p - 1, p, p + 1, p, p - 1]), bandOf = (g) => (g < 6 ? 0 : g < 25 ? 1 : g < 40 ? 2 : g < 60 ? 3 : 4);
    const ground = [0];
    for (const g of [...grades].reverse()) ground.unshift(Math.round(ground[0] + g * 1.2));
    return { ground, grades, bands: grades.map(bandOf), band: bandOf(Math.max(...pcts)), gradePct: Math.max(...pcts) };
  };
  const base = { hubOpen: false, contract: 184, guide: { steps: false, lift: NULL }, lightingState: 2, simulationPaused: false, hubMotion: false, news: [], records: [], hiddenHints: [], avalancheMornings: [], snowLoads: [], toolFacts: NO_FACTS, operations, busStops: [], skiDay, residentSkiers, gradeScheme: 0, displayUnits: 0, buildStamp: "", showHubButton: true, build: buildItems(), glade,
    resorts: [], resortLive: [], selectedResort: NULL, runs: [], runLive: [], lifts: [], problems: [], city, pisteMap: true, follow: 0, history: [], seasonReport: [], resortStars: [], seasonGoals: [],
    liftLine: { available: true, active: false, state: "PickBase", type: "", midStation: "", typeFree: true }, quickRuns, lodgeParking, lodgeSeats, buildings,
    joinRefused: { trail: { index: 0, version: 0 }, partly: false, ground: false, why: "", shortM: 0 },
    runReplaced: { seq: 0, from: { index: 0, version: 0 }, to: { index: 0, version: 0 } },
    drawRun: { active: false, bowl: false, groomed: true, guns: false, lights: false, park: false, parkPick: 0, signs: true, parkTrail: NULL, parkTrailName: "", pending: false, pendingBlock: "", catTrack: false, skiWay: false, evenSlope: false, smoothRolls: false, trackGuns: true, snap: true, gunTrails: 0, drawn: 0, gunsHa: -1, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" }, hotels, buildingCard: cardOffer,
    mergeOverlay: { armed: false, allowed: 0, tooSmall: 0, hotels: 0, geometry: true, reachM: 800 }, snowCard: snowCardHidden, skierCard: skierCardHidden, avalancheLegend: avalancheLegend(false), infoviewPanel: null, selectedPanel: null,
    liftRiders, convert: convertNone, trailMap: trailMapClosed, signTool: signTool(SIGNS_NA),
    // Contract 93 (r25 hubbuild): the player's own keys (the defaults of a fresh install; the trail tool's is Ctrl+Shift+T)
    keyHints: { trail: "Ctrl+Shift+T", liftLine: "Ctrl+Shift+L", build: "Enter",
      glade: "Ctrl+Shift+G", gladeDensity: "Shift+G", gladeTarget: "Alt+G", planner: "Ctrl+Shift+Q", slope: "", hub: "Ctrl+Shift+J" } };

  window.SkiScenarios = {
    "not connected (no C#)": Object.assign({}, base, { contract: 0, city: Object.assign({}, city, { known: false }) }),
    "contract mismatch (DLL 20, UI 21)": Object.assign({}, base, { contract: 20, hubOpen: true }),
    "connected, empty city": Object.assign({}, base, { hubOpen: true, build: buildItems({ locked: ["lodgeGrand", "liftTram", "baseStationTram", "topStationTram"] }) }),
    "connected, empty city, planner with a plan": Object.assign({}, base, { hubOpen: true, quickRuns: quickPreview, build: buildItems({}) }),
    "Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history,
      glade: Object.assign({}, glade, { active: true }), build: buildItems({ active: "runGroomed", built: ["school"] }) }),
    // The four display Options mixed (post-release round 1): European grading, imperial lengths, inches and °F, percent slopes (displayUnits
    // 23 = UNITS LengthImperial | DepthImperial | °F | SlopePercent). The layout check and the tooltip pass include it (layout-check.js).
    "Ash Flat (runs, lifts, problems), European grading, imperial, °F, percent slopes": Object.assign({}, base, { hubOpen: true, resorts,
      resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, gradeScheme: 1, displayUnits: 23,
      glade: Object.assign({}, glade, { active: true }), build: buildItems({ active: "runGroomed", built: ["school"] }) }),
    // r3/sliders: Ash Flat with no tool on, so a picked run shows its feature rows (the glade tool is off).
    "Ash Flat, no tool on (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive,
      lifts, problems, history, build: buildItems({ built: ["school"] }) }),
    // hubui round 2: the states no other scenario shows: locked build tiles and tools that are not available (tree tool, lift generator).
    "Ash Flat, locked tiles, tools unavailable": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive,
      lifts, problems, history, glade: Object.assign({}, glade, { available: false }), liftLine: { available: false, active: false, state: "PickBase", type: "", midStation: "", typeFree: true },
      build: buildItems({ built: ["school"], locked: ["lodgeGrand", "patrolHQ", "baseStationGondola", "topStationGondola", "liftGondola", "baseStationTram", "topStationTram", "liftTram"] }) }),
    // r3/sliders (DECISIONS 676): a luxury lodge counted (tolerance 40), so the price tooltip says ticket tolerance is at its maximum.
    "Ash Flat, luxury lodge (price tolerance at its maximum)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [Object.assign({}, live, { lodgeBest: "lodgeSummit", priceTolerance: 40 }), live2],
      selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }) }),
    // Drawing a trail (contract 70): the Trail tile active, its option rows (Trail, Groomed on, guns On, lights Off) in place of the run panel.
    "Drawing a run, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive,
      lifts, problems, history, build: buildItems({ active: "runGroomed", built: ["school"] }),
      drawRun: { active: true, bowl: false, groomed: true, guns: true, lights: false, park: false, parkPick: 0, signs: true, parkTrail: NULL, parkTrailName: "", pending: false, pendingBlock: "", catTrack: false, skiWay: false, evenSlope: false, smoothRolls: false, trackGuns: true, snap: true, gunTrails: 0, drawn: 0, gunsHa: -1, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" } }),
    // The Quick runs tool open on a preview with the tree filler on: the Runs view draws every Quick runs row instead of the tree rows.
    "Quick runs open, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive,
      lifts, problems, history, quickRuns: quickPreview, build: buildItems({ built: ["school"] }) }),
    // The Resort Planner with a plan (v2): the Lifts / Way home knobs, the plan line, one toggle row per lift and the pod without a lift.
    "Resort Planner plan, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive,
      lifts, problems, history, quickRuns: quickPlan, build: buildItems({ built: ["school"] }) }),
    // European grading (T162 rev. 2): the plan's counts split the Green band into green and blue pistes (euGreen), the ski route marker.
    "Resort Planner plan, European grading, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
      selectedResort: SIGN, runs, runLive, lifts, problems, history, quickRuns: quickPlan, gradeScheme: 1, build: buildItems({ built: ["school"] }) }),
    // The plan sheet (R1-d): the Resort Planner closed, the lifts block at the top of the Runs view. Every row state, the queue at lift 2 / 3.
    "Resort Planner lifts, queue building (every row state), Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheetRunning, build: buildItems({ built: ["school"] }) }),
    // The planner open in the Region step with the same sheet, Stop asked ("Stopping after lift 2 / 3").
    "Resort Planner lifts, queue stopping (planner open), Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheetStopping, build: buildItems({ built: ["school"] }) }),
    // Idle: lifts to build, a money refusal on one row and the notice of a refused call.
    "Resort Planner lifts, idle with a refusal and a notice, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheetIdle, build: buildItems({ built: ["school"] }) }),
    // Every lift built: the total line turns into "All 2 lifts built."
    // R2-b (contract 42): the runs-first plan at its largest: 15 lift rows with their groups, flagged and waiting lines, "Other runs", cat tracks in the totals
    "Resort Planner plan, 15 lifts (flagged, waiting, other runs), Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickPlan15, build: buildItems({ built: ["school"] }) }),
    // ... and its sheet with the planner closed: 15 rows, two built lines with a flagged tower, a proposed row that builds flagged, one that waits, PLAN_TRAINS
    "Resort Planner lifts, 15 rows (flagged tower, waiting), Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheet15, build: buildItems({ built: ["school"] }) }),
    "Resort Planner lifts, all built, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheetBuilt, build: buildItems({ built: ["school"] }) }),
    "Resort Planner lifts, all built, 8 bases without power": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheetNext8, build: buildItems({ built: ["school"] }) }),
    "Resort Planner lifts, all built with power": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, quickRuns: quickSheetFed, build: buildItems({ built: ["school"] }) }),
    // A staged build in flight (progress line and Stop, every knob grayed), then a planting in flight (the tree counts line turns into
    // "Planting trees 2,400 / 9,000").
    "Quick runs building, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs,
      runLive, lifts, problems, history, quickRuns: Object.assign({}, quickPreview, { phase: "Emitted", buildDone: 4, buildTotal: 11 }),
      build: buildItems({ built: ["school"] }) }),
    "Quick runs planting, Ash Flat (runs, lifts, problems)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs,
      runLive, lifts, problems, history, quickRuns: Object.assign({}, quickPreview, { phase: "Region", warnings: [], clusters: [], batchRuns: 11, planting: true,
        treesDone: 2400, treesTotal: 9000, plant: 6600, treesUndo: 2400 }), build: buildItems({ built: ["school"] }) }),
    // 8 years of history, so "All" draws July-June seasons (over 60 months)
    "Ash Flat, 8 years of history": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [moneyFrom(Object.assign({}, live), h8), live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history: [h8, history[1]], build: buildItems({ built: ["school"] }) }),
    // R3-A: a whole season from totals. The PASS-3 Corwen year (a loss) and an invented profit year, for the revenue chart.
    "Corwen year (PASS-3, loss season)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [moneyFrom(Object.assign({}, live), hCorwen), live2], selectedResort: SIGN, buildingCard: cardHidden,
      runs, runLive, lifts, problems, history: [hCorwen, history[1]], build: buildItems({ built: ["school"] }) }),
    "Profit season (revenue chart)": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [moneyFrom(Object.assign({}, live), hProfit), live2], selectedResort: SIGN, buildingCard: cardHidden,
      runs, runLive, lifts, problems, history: [hProfit, history[1]], build: buildItems({ built: ["school"] }) }),
    // The status line's two other snow states: estimated snow ("≈ 41 cm · 72 %", season word in the tooltip) and a warning hint
    // that keeps the slot ("Thawing", the snow pair in the tooltip).
    "Ash Flat, snow estimated": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [Object.assign({}, live, { snowEstimated: true, snowDepthCm: 41, snowPct: 72 }), live2],
      selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }) }),
    // r8-testpass T288: Options > Gameplay > Snow visuals off. The Runs view says the runs work but draw no snow (the status tooltip too).
    "Ash Flat, snow visuals off": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts,
      problems, history, build: buildItems({ built: ["school"] }), city: Object.assign({}, city, { snowVisualsOff: true }) }),
    "Ash Flat, thawing": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [Object.assign({}, live, { seasonHint: 3, snowDepthCm: 22, snowPct: 54, topTempC: 3 }), live2],
      selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }) }),
    // T209: a city loaded paused. C# sends -1 for every live number and no problem rows until the first simulation frames (HubRules.LoadSettleFrames).
    "Ash Flat, stats settling after a load": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [Object.assign({}, live, { runsOpen: -1, runsPartly: -1, attraction: -1,
      attractionFull: -1, lodgesActive: -1, liftsComplete: -1, liftsCounted: -1, efficiencyPct: -1, openSharePct: -1, snowPct: -1, snowDepthCm: -1, liftsClosed: -1, runsClosed: -1, topTempKnown: false,
      snowReport: Object.assign({}, live.snowReport, { known: false, baseDepthCm: -1, summitDepthCm: -1, baseNew24Cm: -1, summitNew24Cm: -1, baseSeasonCm: -1, summitSeasonCm: -1, baseSnowNow: -1, summitSnowNow: -1 }) }), live2],
      selectedResort: SIGN, runs, runLive, lifts, problems: [], history, build: buildItems({ built: ["school"] }) }),
    // T207, T218: imperial lengths, one run that cannot be rated (pale orange swatch) and a run of exactly one acre (singular unit).
    "Ash Flat, imperial: one acre run, a run that cannot be rated": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN,
      runs: runs.map((r, i) => (i === 1 ? Object.assign({}, r, { areaM2: 4046.873 }) : i === 3 ? Object.assign({}, r, { band: -2, gradePct: -1 }) : r)),
      runLive, lifts, problems, history, build: buildItems({ built: ["school"] }), displayUnits: 3 }),
    // The outlines of the tile "Use as lodge": 14 green, 3 blue, 3 gray.
    "Ash Flat, merge overlay armed": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts,
      problems, history, build: buildItems({ built: ["school"] }), mergeOverlay: { armed: true, allowed: 14, tooSmall: 3, hotels: 3, geometry: true, reachM: 800 } }),
    // A fresh ski area with only a sign: no trail, no lift station, so the tile says why nothing is outlined, and the card why the building cannot.
    "Ash Flat, building card, no trails yet": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts,
      problems, history, build: buildItems({ built: ["school"] }), buildingCard: cardOf(4, [[1, 17, 3, 800]], { area: "" }) }),
    "Ash Flat, merge overlay armed no geometry": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts,
      problems, history, build: buildItems({ built: ["school"] }), mergeOverlay: { armed: true, allowed: 0, tooSmall: 0, hotels: 0, geometry: false, reachM: 800 } }),
    // The building card, one scenario per kind with its longest lines.
    "Ash Flat, building card, cannot pay": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts,
      problems, history, build: buildItems({ built: ["school"] }), buildingCard: cardOf(2, [[0, 7, 4, 1080], [0, 8], [0, 9, 61, 74], [2, 12, 1250000], [2, 13, 11500], [2, 15]], { action: 1, payable: false }) }),
    "Ash Flat, building card, used as a lodge": Object.assign({}, base, { buildingCard: cardOf(3, [[0, 7, 3, 480], [1, 10, 0], [1, 11], [2, 13, 8000], [2, 16, 1250000, 4],
      [0, 0, 412], [1, 2, 310, 560], [1, 3, 204, 801]], { action: 2 }) }),
    "Ash Flat, building card, used, too far": Object.assign({}, base, { buildingCard: cardOf(3, [[0, 7, 1, 200], [1, 10, 2], [2, 14], [2, 34], [0, 1, 900], [1, 2, 0, 90]], { action: 2 }) }),
    "Ash Flat, building card, hotel": Object.assign({}, base, { buildingCard: cardOf(1, [[0, 0, 412], [1, 2, 96, 96], [1, 3, 88, 230], [2, 4], [3, 5, 900]]) }),
    "Ash Flat, building card, hotel, outlines on": Object.assign({}, base, { displayUnits: 3, buildingCard: cardOf(1, [[0, 0, 870], [1, 2, 76, 373], [1, 3, 0, 209], [1, 17, 0, 800], [2, 4], [3, 6]]) }),
    "Ash Flat, building card, too far": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts,
      problems, history, build: buildItems({ built: ["school"] }), buildingCard: cardOf(4, [[1, 17, 2, 800]], { area: "" }) }),
    // Contract 48 (T200): the snow report card beside the Welcome Sign's panel: metric, imperial with °F, the depth not measured yet, no run yet.
    // Contract 118: the legend beside the game's Disaster Control panel: alone, the panel folded, the map not computed yet, the info view menu open,
    // an object selected (the game's panel and the legend are gone).
    "Avalanche legend": Object.assign({}, base, { buildingCard: cardHidden, avalancheLegend: avalancheLegend(true), infoviewPanel: {} }),
    "Avalanche legend, panel folded": Object.assign({}, base, { buildingCard: cardHidden, avalancheLegend: avalancheLegend(true), infoviewPanel: { folded: true } }),
    "Avalanche legend, computing": Object.assign({}, base, { buildingCard: cardHidden, avalancheLegend: avalancheLegend(true, true), infoviewPanel: {} }),
    "Avalanche legend, menu open": Object.assign({}, base, { buildingCard: cardHidden, avalancheLegend: avalancheLegend(true, true), infoviewPanel: { menu: true } }),
    "Avalanche legend, object selected": Object.assign({}, base, { buildingCard: cardHidden, avalancheLegend: avalancheLegend(true), infoviewPanel: { selected: true } }),
    // Our own buildings: item = the build item, areas in tenths of a hectare.
    "Ash Flat, building card, lodge": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 7, 4, 1080], [1, 21, 420, 420], [1, 62, 131], [1, 63, 420, 755, 9140], [1, 22, 1240], [1, 23, 38], [2, 20, 62500], [3, 25]], { item: "lodgeGrand" }) }),
    "Ash Flat, building card, lodge without parking": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 7, 0, 200], [1, 21, 14, 60], [1, 62, 0], [1, 63, 14, 610, 0], [1, 22, 0], [2, 20, 5000], [3, 24]], { item: "lodge" }) }),
    "Ash Flat, building card, lodge for the next star": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 7, 2, 720], [1, 21, 88, 240], [1, 62, 20], [1, 63, 170, 750, 2310], [1, 22, 310], [2, 20, 30000], [3, 25], [3, 61, 302, 1, 2]], { item: "lodgeMid" }) }),
    "Ash Flat, building card, use as lodge for the next star": Object.assign({}, base, { buildingCard: cardOf(2, [[0, 7, 1, 200], [0, 8], [0, 9, 61, 66], [2, 12, 50000], [2, 13, 1500], [3, 61, 402, 2, 3]], { action: 1 }) }),
    "Ash Flat, building card, school": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 18], [1, 26, 12840], [2, 20, 6000]], { item: "school" }) }),
    "Ash Flat, building card, patrol": Object.assign({}, base, { displayUnits: 23, buildingCard: cardOf(5, [[0, 18], [1, 27, 238, 240], [1, 33, 12], [2, 20, 9000], [3, 28]], { item: "patrolHQ" }) }),
    "Ash Flat, building card, grooming shed": Object.assign({}, base, { displayUnits: 23, buildingCard: cardOf(5, [[0, 18], [1, 27, 1184, 1200], [1, 33, 4], [2, 20, 48000], [3, 29]], { item: "groomingShed" }) }),
    "Ash Flat, building card, pump house": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 18], [1, 27, 300, 412], [2, 20, 22000], [3, 30]], { item: "pumpHouse" }) }),
    "Ash Flat, building card, avalanche cannon": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 18], [1, 35, 2], [1, 36, 6], [2, 37, 150]], { item: "avalancheCannon" }) }),
    "Ash Flat, building card, avalanche cannon, no start zone": Object.assign({}, base, { displayUnits: 23, buildingCard: cardOf(5, [[0, 18], [1, 35, 0], [1, 36, 0], [2, 37, 150], [3, 38, 150]], { item: "avalancheCannon" }) }),
    "Ash Flat, building card, avalanche cannon too low": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 18], [1, 35, 0], [1, 36, 0], [2, 37, 150], [3, 39]], { item: "avalancheCannon" }) }),
    "Ash Flat, building card, closed school": Object.assign({}, base, { buildingCard: cardOf(5, [[0, 18], [1, 19, 1], [2, 20, 600]], { item: "school" }) }),
    "Ash Flat, skier card on a trail": Object.assign({}, base, { buildingCard: cardHidden, skierCard: skierCard({}) }),
    "Ash Flat, skier card on a lift": Object.assign({}, base, { buildingCard: cardHidden,
      skierCard: skierCard({ level: 3, flags: 1, doing: 5, placeKind: 2, placeTop: E(303), placeName: "Meadow Quad", ticket: 2, lesson: true, rides: 12, verticalM: 12480 }) }),
    "Ash Flat, skier card after a load, long names": Object.assign({}, base, { buildingCard: cardHidden, displayUnits: 23,
      skierCard: skierCard({ level: 1, flags: 1, doing: 8, placeKind: 2, placeName: "Upper Glacier Express Gondola North", whole: false, rides: 3, verticalM: 1290, ticket: 3, lesson: true, favoriteName: "Grandfather's Long Way Round" }) }),
    "Ash Flat, skier card on the way home": Object.assign({}, base, { buildingCard: cardHidden,
      skierCard: skierCard({ level: 0, doing: 13, placeKind: 0, place: NULL, placeName: "", rides: 1, verticalM: 210, ticket: 0, favorite: NULL, favoriteName: "" }) }),
    "Ash Flat, skier card, little known": Object.assign({}, base, { buildingCard: cardHidden,
      skierCard: skierCard({ level: -1, doing: 1, placeKind: 3, placeName: "Ash Flat Lodge", rides: -1, verticalM: 0, ticket: 0, favorite: NULL, favoriteName: "" }) }),
    "Ash Flat, skier card, waiting for the family": Object.assign({}, base, { buildingCard: cardHidden,
      skierCard: skierCard({ doing: 14, placeKind: 2, placeTop: E(303), placeName: "Meadow Quad", rides: 1, verticalM: 0, ticket: 2, favorite: NULL, favoriteName: "" }) }),
    "Ash Flat, snow report card": Object.assign({}, base, { buildingCard: cardHidden, snowCard: { shown: true, report: snowReport } }),
    "Ash Flat, snow report card, imperial, °F": Object.assign({}, base, { buildingCard: cardHidden, displayUnits: 23, snowCard: { shown: true, report: snowReport } }),
    "Ash Flat, snow report card, depth not measured": Object.assign({}, base, { buildingCard: cardHidden, snowCard: { shown: true,
      report: Object.assign({}, snowReport, { baseDepthCm: -1, summitDepthCm: -1 }) } }),
    // the snow stake at 0, 30 in, 150 in (the tall scale) and 315 in (the map's top); imperial, with the 24-hour band
    "Ash Flat, snow report card, stake 0": Object.assign({}, base, { buildingCard: cardHidden, displayUnits: 23, snowCard: { shown: true,
      report: Object.assign({}, snowReport, { summitDepthCm: 0, baseDepthCm: 0, summitNew24Cm: 0, baseNew24Cm: 0 }) } }),
    "Ash Flat, snow report card, stake 30 in": Object.assign({}, base, { buildingCard: cardHidden, displayUnits: 23, snowCard: { shown: true,
      report: Object.assign({}, snowReport, { summitDepthCm: 76, baseDepthCm: 41, summitNew24Cm: 18, baseNew24Cm: 8 }) } }),
    "Ash Flat, snow report card, stake 150 in": Object.assign({}, base, { buildingCard: cardHidden, displayUnits: 23, snowCard: { shown: true,
      report: Object.assign({}, snowReport, { summitDepthCm: 381, baseDepthCm: 203, summitNew24Cm: 61, baseNew24Cm: 30 }) } }),
    "Ash Flat, snow report card, stake 315 in": Object.assign({}, base, { buildingCard: cardHidden, displayUnits: 23, snowCard: { shown: true,
      report: Object.assign({}, snowReport, { summitDepthCm: 800, baseDepthCm: 520, summitNew24Cm: 101, baseNew24Cm: 64, summitSeasonCm: 1540, baseSeasonCm: 990 }) } }),
    "Ash Flat, snow report card, stake metric": Object.assign({}, base, { buildingCard: cardHidden, snowCard: { shown: true,
      report: Object.assign({}, snowReport, { summitDepthCm: 162, summitNew24Cm: 21 }) } }),
    "Ash Flat, snow report card, no runs": Object.assign({}, base, { buildingCard: cardHidden, snowCard: { shown: true, report: Object.assign({}, snowReport, { known: false }) } }),
    // A ski school on a sign with no counted run (summer: schoolValue 0, no row 25): the School row must read "No run counts
    // yet" (dim), never "No ski school".
    "Ash Flat, school built, no run counts": Object.assign({}, base, { hubOpen: true, resorts, resortLive: [Object.assign({}, live, { summer: true, schoolValue: 0 }), live2],
      selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }) }),
    // Contract 40 (icon scheme, DECISIONS 620): no black run is open or patchy (varietyBands 3 = green + blue), so the Variety row
    // shows its flag and the tooltip its missing line. North Face (203) is closed, Run 4 (204) patchy: 3 open, 1 patchy, 1 closed of 5.
    // The Lodge base (8 of 24 extras) and Efficiency (held at 25 %) rows show their missing lines too.
    "Ash Flat, no black run open": Object.assign({}, base, { hubOpen: true, resorts,
      resortLive: [Object.assign({}, live, { varietyBands: 3, varietyMultiplier: 1, runsOpen: 3, runsPartly: 1, lodgeExtra: 8, efficiencyPct: 25 }), live2],
      selectedResort: SIGN, runs, runLive: runLive.map((r) => r.entity.index === 203 ? Object.assign({}, r, { openState: 0, openFactor: 0, valueNow: 0 })
        : r.entity.index === 204 ? Object.assign({}, r, { openState: 1, openFactor: 0.5, snowPct: 52, valueNow: 0.4 }) : r),
      lifts, problems, history, build: buildItems({ built: ["school"] }) }),
    // T211 / T212 (contract 48): a fall day, European grading (the longest texts). The green runs and the cat track exist but are closed
    // (bandsWhenOpen 15, varietyBands 6): row 25 with detail 1 ("no open green or blue run or cat track"), the School row's flag, and the
    // Variety line "open green or blue run".
    "Ash Flat fall, European grading, the school's runs closed": Object.assign({}, base, { hubOpen: true, resorts,
      resortLive: [Object.assign({}, live, { schoolValue: 0, varietyBands: 6, bandsWhenOpen: 15, varietyMultiplier: 1 }), live2], selectedResort: SIGN, runs, runLive,
      lifts, problems: problems.concat([{ sign: SIGN, code: 25, severity: 1, subject: E(401), subjectTop: NULL, name: "", count: -1, pct: -1, factor: "",
        more: 0, detail: 1, ifFixed: -1, buildItem: "" }]), history, gradeScheme: 1, build: buildItems({ built: ["school"] }) }),
    // Icons v2 (round 622): the same area with no ski school built (schoolValue 0, no school problem): the School row reads
    // "No ski school" and its tooltip the missing line "Missing: an active <icon:school>".
    "Ash Flat, no ski school": Object.assign({}, base, { hubOpen: true, resorts,
      resortLive: [Object.assign({}, live, { schoolValue: 0 }), live2], selectedResort: SIGN, runs, runLive, lifts, problems, history,
      build: buildItems({}) }),
  };

  // Stress case for "never a scrollbar": a long area name, 30 runs, 12 lift rows of which 5 are unfinished lines (liftsComplete
  // 7, 5 of them powered). It also has nine band rows that fold to seven (three LiftUnfinished -> one, two LiftNoPower -> one).
  const BIG = E(105);
  const bigRuns = [], bigRunLive = [];
  for (let i = 0; i < 30; i++) {
    const r = Object.assign({}, runs[i % 5], { entity: E(600 + i), name: i % 3 === 0 ? "Trail " + (i + 1) : ["Glacier Bowl", "Lower Meadow Traverse", "Summit Chute"][i % 3] + " " + (i + 1),
      sign: BIG, ordinal: i + 1, customName: i % 3 !== 0, servedBy: E(700 + (i % 7)) });
    bigRuns.push(r);
    bigRunLive.push(Object.assign({}, runLive[i % 5], { entity: E(600 + i) }));
  }
  const bigLifts = [];
  for (let i = 0; i < 12; i++) {
    const unfinished = [2, 3, 4, 9, 10].includes(i), noPower = [7, 8].includes(i);
    bigLifts.push(Object.assign({}, lifts[unfinished ? 2 : noPower ? 1 : 0], { entity: E(700 + i), top: E(720 + i), sign: BIG, name: "Lift " + (i + 1), customName: false }));
  }
  const bigResorts = [
    { sign: BIG, kind: 0, name: "Mount Saint Bernadette Backcountry Ski Area", customName: true, runs: 30, rated: 28, flat: 2, green: 8, blue: 10, black: 7, doubleBlack: 3,
      areaM2: 1900000, verticalM: 1240, verticalApprox: false, lodges: 5, freeLodges: 0, liftRows: 12, liftLengthM: 14800, capacityPerHour: 14200, ratedPerHour: 14200 },
    resorts[0], resorts[1], resorts[2],
  ];
  const bigLive = Object.assign({}, live, { sign: BIG, liftsComplete: 7, liftsCounted: 5, liftsClosed: 0, runsOpen: 24, runsPartly: 4 });
  const bigProblems = [
    { sign: BIG, code: 7, severity: 2, subject: E(702), subjectTop: E(722), name: "Lift 3", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "liftGondola" },
    { sign: BIG, code: 4, severity: 2, subject: BIG, subjectTop: NULL, name: "", count: 1, pct: 62, factor: "ElectricitySupply", more: 2, detail: 0, ifFixed: 61, buildItem: "" },
    { sign: BIG, code: 7, severity: 2, subject: E(703), subjectTop: E(723), name: "Lift 4", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" },
    { sign: BIG, code: 5, severity: 2, subject: E(707), subjectTop: E(727), name: "Lift 8", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 58, buildItem: "" },   // B5b: folded, all powered 44 -> 58
    { sign: BIG, code: 7, severity: 2, subject: E(704), subjectTop: E(724), name: "Lift 5", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" },
    { sign: BIG, code: 5, severity: 2, subject: E(708), subjectTop: E(728), name: "Lift 9", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 58, buildItem: "" },   // the same area number on every folded row
    { sign: BIG, code: 12, severity: 1, subject: E(610), subjectTop: NULL, name: "", count: 4, pct: 50, factor: "served", more: 0, detail: 0, ifFixed: 6, buildItem: "lift" },
    { sign: BIG, code: 21, severity: 1, subject: E(401), subjectTop: NULL, name: "Day Lodge", count: 2, pct: 0, factor: "", more: 0, detail: 300, ifFixed: 0, buildItem: "" },
    { sign: BIG, code: 22, severity: 1, subject: E(402), subjectTop: NULL, name: "", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 0, buildItem: "" },
  ];
  window.SkiScenarios["Big resort (long name, 30 runs, 12 lifts, 5 unfinished)"] = Object.assign({}, base, { hubOpen: true, resorts: bigResorts,
    resortLive: [bigLive, live, live2], selectedResort: BIG, runs: bigRuns.concat(runs), runLive: bigRunLive.concat(runLive), lifts: bigLifts.concat(lifts),
    problems: bigProblems.concat(problems), history: [Object.assign({}, history[0], { sign: BIG }), history[0], history[1]], build: buildItems({ built: ["school"] }) });
  // Thirty trails of every rating and long names from the first row to the last; and the same area with its season over.
  const LONG_TRAIL = ["Obere Mittelstation Verbindungsabfahrt Sonnenhang", "Grand Couloir of the Seven Forgotten Chimneys", "Lower Meadow Traverse to the Valley Lift"];
  const longRuns = bigRuns.map((r, i) => Object.assign({}, r, r.trailKind === 0 ? { trailKind: 1 } : {}, { name: LONG_TRAIL[i % 3] + " " + (i + 1), customName: true, number: r.trailKind === 3 ? 0 : i + 1 }));
  const longArea = (o) => Object.assign({}, window.SkiScenarios["Big resort (long name, 30 runs, 12 lifts, 5 unfinished)"], { runs: longRuns.concat(runs), problems }, o);
  window.SkiScenarios["Big resort, thirty trails with long names"] = longArea({});
  window.SkiScenarios["Big resort, thirty trails with long names, season over"] = longArea({ resortLive: [Object.assign({}, bigLive, { summer: true, openSeason: false, seasonHint: 1, runsOpen: 0, runsPartly: 0 }), live, live2],
    runLive: bigRunLive.map((l) => Object.assign({}, l, { openState: 0, snowPct: 0, snowDepthCm: 0, gunWhy: 4, hazard: 0 })).concat(runLive) });
  // Every note and sub-line the Guests and Finances views can show, on the tightest resort: the ticket note while no run is open, the
  // trip planner notes (unknown, and a detected mod with a long name that blocks ski days), Tourism Overhaul's note instead of the
  // Estimated tourists row, Realistic Workplaces' line. Notes wrap (2026-11-02 round 2: a cut note hid half its sentence), so these
  // scenarios hold the longest note texts against "never a scrollbar" and the cut-text check.
  window.SkiScenarios["Big resort, notes (no run open, trip planner unknown, Realistic Workplaces, park district)"] = Object.assign({}, base, { hubOpen: true,
    resorts: bigResorts, resortLive: [Object.assign({}, bigLive, { ticketGate: 3, runsOpen: 0, runsPartly: 0 }), live, live2], selectedResort: BIG,
    runs: bigRuns.concat(runs), runLive: bigRunLive.concat(runLive), lifts: bigLifts.concat(lifts), problems: bigProblems.concat(problems),
    history: [Object.assign({}, history[0], { sign: BIG }), history[0], history[1]], build: buildItems({ built: ["school"] }),
    city: Object.assign({}, city, { tripPlanner: "?", tripPlannerBlocksSkiDays: false, realisticWorkplaces: true, parkDistrictBuildings: 3 }) });
  window.SkiScenarios["Big resort, notes (runs being checked, Tourism Overhaul, trip planner mod blocks ski days)"] = Object.assign({}, base, { hubOpen: true,
    resorts: bigResorts, resortLive: [Object.assign({}, bigLive, { ticketGate: 4 }), live, live2], selectedResort: BIG,
    runs: bigRuns.concat(runs), runLive: bigRunLive.concat(runLive), lifts: bigLifts.concat(lifts), problems: bigProblems.concat(problems),
    history: [Object.assign({}, history[0], { sign: BIG }), history[0], history[1]], build: buildItems({ built: ["school"] }),
    city: Object.assign({}, city, { tripPlanner: "Realistic Trips and Leisure Overhaul", tripPlannerBlocksSkiDays: true, tourismOverhaul: true }) });
  // One complete lift and four unfinished lines -> "1 / 5", one folded row "4 lifts unfinished".
  const fieldLifts = [Object.assign({}, lifts[0], { name: "Lift 1", customName: false })]
    .concat([2, 3, 4, 5].map((n) => Object.assign({}, lifts[2], { entity: E(800 + n), top: E(820 + n), name: "Lift " + n, customName: false })));
  window.SkiScenarios["Field case: 1 complete lift, 4 unfinished"] = Object.assign({}, base, { hubOpen: true,
    resorts: [Object.assign({}, resorts[0], { name: "test mountain", liftRows: 5 }), resorts[1], resorts[2]],
    resortLive: [Object.assign({}, live, { liftsComplete: 1, liftsCounted: 1, liftsClosed: 0 }), live2], selectedResort: SIGN, runs, runLive, lifts: fieldLifts,
    problems: [2, 3, 4, 5].map((n) => ({ sign: SIGN, code: 7, severity: 2, subject: E(800 + n), subjectTop: E(820 + n), name: "Lift " + n, count: 1, pct: 0,
      factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" })).concat([problems[2], problems[3], problems[4]]), history, build: buildItems({ built: ["school"] }) });
// 2026-11-02 field screen (hub intuitiveness pass): November, one closed run, no lift yet, three road lodges, tickets not sold because
  // no run is open. The band shows the parking warning, No lift yet and the summit lodges.
  // Contract 53 (T236 / T237 / T238): summer. "Closed for the summer" on the status line, every lodge and the school closed by the resort: the
  // Overview says so as a fact, the problems band lists no lodge row.
  window.SkiScenarios["Ash Flat, closed for the summer"] = Object.assign({}, base, { hubOpen: true, resorts, selectedResort: SIGN, runs, runLive, lifts,
    history, build: buildItems({ built: ["school"] }), city: Object.assign({}, city, { month: 7 }),
    resortLive: [Object.assign({}, live, { status: 1, runsOpen: 0, runsPartly: 0, snowPct: 0, snowDepthCm: 0, seasonHint: 7, summer: true, openSeason: false,
      lodgesActive: 0, lodgesOffSeason: 5, schoolOffSeason: true, schoolValue: 0, attraction: 12, attractionFull: 34, topTempC: 14,
      liftsClosed: 2, lodgeSeason: 4 }), live2], problems: [] });   // no lift takes riders in summer (C# ClosedForLift): the tile reads 0 / 3
  // r133: summer with a tram open for sightseeing (its row reads riders/h · sightseeing), the other lifts closed (state only on line 2).
  // r141: the three lifts are complete (liftsComplete 3), the two chairlifts closed by the area (liftsClosed 2), so the Lifts tile reads 1 / 3 as the
  // list does (one Open); the total says riders/h (only the tram carries).
  window.SkiScenarios["Ash Flat, closed for the summer, a tram open"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"], {
    lifts: lifts.map((l, i) => i === 0 ? Object.assign({}, l, { name: "Summit Tram", type: "tram", seats: 100, speedMps: 10, capacityPerHour: 1734, runsServed: 0 })
      : Object.assign({}, l, { state: 0, status: 5, capacityPerHour: -1, runsServed: 0, hasTop: true, towers: 7 })),
    resorts: resorts.map((r, i) => i === 0 ? Object.assign({}, r, { capacityPerHour: 1734 }) : r),
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"].resortLive[0], { liftsComplete: 3, liftsCounted: 3, liftsClosed: 2, liftsHeld: 2, lodgeSeason: 1 }), live2] });
  // A gondola with a mid station: the upper lift stands first in the list and names its lower one (LiftRow.below). Winter, and a summer with both open.
  const midPair = (name, upper) => { const s = window.SkiScenarios[name], g = { type: "gondola", seats: 8, speedMps: 6.0, state: 0, status: 0, capacityPerHour: 2800, powered: true, counted: true, hasTop: true, towers: 9, gaps: 0, costRunning: 5200, costClosed: 520, costMonth: 5200 };
    return Object.assign({}, s, { lifts: [Object.assign({}, lifts[2], g, { name: "Summit Gondola", customName: true, below: E(302), sights: upper }), Object.assign({}, lifts[1], g, { name: "Valley Gondola", customName: true, sights: upper, summer: 1 }),
      Object.assign({}, lifts[0], upper ? { status: 5, capacityPerHour: -1, runsServed: 0 } : {})] }); };
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a gondola with a mid station"] = midPair("Ash Flat (runs, lifts, problems)", false);
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a gondola with a mid station, summer"] = midPair("Ash Flat, closed for the summer, a tram open", true);
  // r152: the two held chairlifts add nothing; the Lifts receipt row's tip names them ("Not counted: 2 off-season").
  // a month before the open season (season month 3, the open season from month 4: hubRules.todayAutumn), cold. The status line
  // reads "Closed for the season · opens in ...", never "Closed for the summer" in the fall (r140 D-season: October at -8 C).
  window.SkiScenarios["Ash Flat, closed for the season, a month before it opens"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"], {
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"].resortLive[0], { seasonMonth: 3, topTempC: -8, lodgeSeason: 3 }), live2] });
  // Contract 103: the fall with two lodges open: the lodge base draws a quarter of its winter value and its label names the season.
  // The layout check runs both (the "(runs" names): the quiet summer's label is the longest lodge base label.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), the fall, lodges open"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the season, a month before it opens"], {
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the season, a month before it opens"].resortLive[0],
      { lodgesActive: 2, lodgesOffSeason: 0, lodgeSeason: 3, lodgePart: 6, attraction: 18, attractionFull: 22 }), live2] });
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a quiet summer, lodges open"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"], {
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"].resortLive[0],
      { lodgesActive: 2, lodgesOffSeason: 0, lodgeSeason: 4, lodgePart: 6, attraction: 18, attractionFull: 22 }), live2] });
  // September, the pass sale stopped at its limit: the sold-out line of the Money view.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), passes sold out"] = Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems)"], {
    city: Object.assign({}, city, { month: 8 }),
    resortLive: [Object.assign({}, live, { seasonMonth: 2, planLocked: true, passNow: 260, passDemandPct: 60, valueLeftPct: 100, passLimit: 1240, passesInForce: 1240, passLimitBy: 1 }), live2] });
  // The automatic pass price: of the area's ticket, and at its top.
  for (const [name, passTicket, early] of [["", 65, 400], [" at its top", 211, 1200]])
    window.SkiScenarios["Ash Flat (runs, lifts, problems), automatic pass price" + name] = Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems)"], {
      city: Object.assign({}, city, { passPrice: 0 }),
      resortLive: [Object.assign({}, live, { passEarly: early, passNextEarly: early, passTicket, seasonPassTicket: passTicket }), live2] });
  // The same in a sale month: nothing sold before the area has a score.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), automatic pass price, no sale yet"] = Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems)"], {
    city: Object.assign({}, city, { passPrice: 0, month: 8 }),
    resortLive: [Object.assign({}, live, { passEarly: 400, passNextEarly: 400, seasonMonth: 2, planLocked: false, passNow: 0, passDemandPct: -1, valueLeftPct: 100 }), live2] });
  // The area's own season months: December to March, all year from June, and a January closed because they ended in December.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), own season months"] = Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems)"], {
    resortLive: [Object.assign({}, live, { seasonOwn: true, seasonOpen: 11, seasonClose: 2, seasonPassTicket: 46, passSeasonPct: 71 }), live2] });
  window.SkiScenarios["Ash Flat (runs, lifts, problems), season all year"] = Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems)"], {
    resortLive: [Object.assign({}, live, { seasonOwn: true, seasonOpen: 5, seasonClose: 4, seasonPassTicket: 70, passSeasonPct: 108 }), live2] });
  window.SkiScenarios["Ash Flat (runs, lifts, problems), own season over"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"], {
    city: Object.assign({}, city, { month: 0 }),
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"].resortLive[0],
      { seasonOwn: true, seasonOver: true, seasonOpen: 10, seasonClose: 11, seasonMonth: 6, topTempC: -8, lodgeSeason: 5 }), live2] });
  // A November thaw after the opening: every trail closed, the lodges and their staff stay. Status line, Today note, price line and
  // the school's reason say "waiting for snow", never summer or off-season (ResortLive.openSeason). The second with the tram running.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), waiting for snow"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"], {
    city: Object.assign({}, city, { month: 10 }),
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"].resortLive[0],
      { openSeason: true, seasonHint: 5, seasonMonth: 4, topTempC: 6, lodgesActive: 5, lodgesOffSeason: 0, lodgeSeason: 3, lodgePart: 6, liftsClosed: 3 }), live2] });
  window.SkiScenarios["Ash Flat (runs, lifts, problems), waiting for snow, a tram open"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer, a tram open"], {
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer, a tram open"].resortLive[0],
      { openSeason: true, seasonHint: 5, seasonMonth: 4, topTempC: 6, lodgesActive: 5, lodgesOffSeason: 0, lodgeSeason: 3 }), live2] });
  // r160 O1: an old 1.0 save in a closed February, the old runs waiting for the conversion (frozen: the score's summer mode, the lodge
  // season Winter). The school and the lodges say why they are closed (no off-season in winter); the notice button is an action.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a closed winter, old runs wait"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"], {
    city: Object.assign({}, city, { month: 1 }),
    resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer"].resortLive[0], { lodgeSeason: 5, seasonMonth: 7, topTempC: -15, openSeason: true }), live2],
    convert: Object.assign({}, convertNone, { phase: 2, open: false, runs: 11, done: 11, total: 11 }) });
  // r163 F2: the same closed winter with the Summit Tram scoring for sightseeing (30 points, the only lift term in the summer mode) at
  // night: the Lifts tile reads 0 / 3 (the tram out of its hours, the chairlifts held) while the receipt's Lifts row reads 30; its
  // tip names the sightseeing tram (hubRules.liftsSightseeing).
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a closed winter, old runs wait, the tram scores"] = Object.assign({},
    window.SkiScenarios["Ash Flat (runs, lifts, problems), a closed winter, old runs wait"], {
      lifts: window.SkiScenarios["Ash Flat, closed for the summer, a tram open"].lifts,
      resorts: window.SkiScenarios["Ash Flat, closed for the summer, a tram open"].resorts,
      resortLive: [Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems), a closed winter, old runs wait"].resortLive[0],
        { liftsValue: 30, liftsComplete: 3, liftsCounted: 3, liftsClosed: 3, liftsHeld: 2 }), live2] });
  // r160 O1: the same winter after the conversion with no trail open: "Closed: no open trail", "Lodges closed while no trail is open".
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a winter with no open trail"] = Object.assign({}, window.SkiScenarios["Ash Flat (runs, lifts, problems), a closed winter, old runs wait"], {
    convert: convertNone });
  // r160 O2: the summer tram closed by the player while 41 sightseers are already out of their lodges: "Still on the way".
  window.SkiScenarios["Ash Flat, closed for the summer, the tram closed with walkers"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer, a tram open"], {
    liftRiders: Object.assign({}, liftRiders, { lifts: [
      Object.assign({}, liftRiders.lifts[0], { chair: 0, line: 0, held: 0, way: 41, skiing: 0, wait: 0, closed: true, service: 2 }),
      liftRiders.lifts[1], liftRiders.lifts[2]] }) });
  // r163 W1 (the r162 check): the summer tram closed by the player with 35 sightseers still aboard and 2 counted in its line for a moment:
  // the row and the Close row both read Closing, no In line row.
  window.SkiScenarios["Ash Flat, closed for the summer, the tram closing with riders"] = Object.assign({}, window.SkiScenarios["Ash Flat, closed for the summer, a tram open"], {
    liftRiders: Object.assign({}, liftRiders, { lifts: [
      Object.assign({}, liftRiders.lifts[0], { chair: 35, line: 2, held: 0, way: 65, skiing: 0, wait: 0, closed: true, service: 1, closedWhy: 1 }),
      liftRiders.lifts[1], liftRiders.lifts[2]] }) });
  window.SkiScenarios["Field 2026-11-02: closed, no lift"] = Object.assign({}, base, { hubOpen: true,
    city: Object.assign({}, city, { month: 10 }),
    resorts: [Object.assign({}, resorts[0], { name: "Ski area 1", customName: false, runs: 1, rated: 1, flat: 0, green: 1, blue: 0, black: 0, lodges: 5, liftRows: 0, liftLengthM: 0, capacityPerHour: 0 }), resorts[1]],
    resortLive: [Object.assign({}, live, { status: 1, runsOpen: 0, runsPartly: 0, snowPct: 0, snowDepthCm: 0, seasonHint: 5, liftsComplete: 0, liftsCounted: 0, liftsValue: 0,
      attraction: 32, attractionFull: 34, nextStep: 2, ticketGate: 3, guestsThisMonth: 0, touristsThisMonth: 0, touristGroupsThisMonth: 0, residentsThisMonth: 0,
      paidThisMonth: 0, guestsLastMonth: -1, skiDaysState: 2, skiDaysThisMonth: 0, skiDaysSent: 0 }), live2],
    selectedResort: SIGN, runs: [runs[0]], runLive: [runLive[0]], lifts: [],
    lodgeParking: [
      { sign: SIGN, lodge: E(401), item: "lodge", carSpaces: 0, areaSpaces: 15, number: 1, name: "" },
      { sign: SIGN, lodge: E(402), item: "lodgeMid", carSpaces: 0, areaSpaces: 15, number: 2, name: "" },
      { sign: SIGN, lodge: E(403), item: "lodgeMid", carSpaces: 0, areaSpaces: 15, number: 3, name: "" },
      { sign: SIGN, lodge: E(404), item: "lodge", carSpaces: 15, areaSpaces: 15, number: 2, name: "Eagle Nest" },
    ],
    problems: [
      { sign: SIGN, code: 21, severity: 2, subject: E(401), subjectTop: NULL, name: "", count: 3, pct: 0, factor: "", more: 0, detail: 300, ifFixed: 0, buildItem: "" },
      { sign: SIGN, code: 8, severity: 1, subject: NULL, subjectTop: NULL, name: "", count: 1, pct: 50, factor: "", more: 0, detail: 0, ifFixed: 0, buildItem: "lift" },
      { sign: SIGN, code: 24, severity: 1, subject: E(405), subjectTop: NULL, name: "", count: 2, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 38, buildItem: "" },   // B5b: 32 -> 38 served
    ], history, build: buildItems({ built: ["school"] }) });
  // T226: the resort tourism bonus turned off in Options (cap 0): the fold row reads "Off".
  window.SkiScenarios["Ash Flat, resort tourism bonus off"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    city: Object.assign({}, city, { tourismBonusPct: 0, tourismBonusCapPct: 0 }) });
  // Code 30 LiftBend (geometry limits warn, never refuse: DECISIONS 600): Meadow Quad's tower 12 turns the rope 12.4 deg in plan. r122: the
  // band leaves this geometry fact out (hubRules.LIFT_FACT_CODES); the Lifts view lists it in Meadow Quad's row tooltip. subject = the tower's net node, no top (focusLift flies to the tower).
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a lift bend"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }),
    problems: [
      problems[0],
      { sign: SIGN, code: 30, severity: 1, subject: E(951), subjectTop: NULL, name: "Meadow Quad", count: 12, pct: -1, factor: "", more: 0, detail: 124, ifFixed: -1, buildItem: "" },
      problems[2],
    ] });
  // r141 / r143: a long line. Meadow Quad: 650 in line at 2,400/h (more than the 600 it loads in 15 minutes). Its row names the people in line beside
  // "Last ride", and the band holds the LiftLongLine row (code 36, detail = the people in line) with its lever tip. Lift 2 has 80 in line (no line named).
  // Lift 2 runs here (powered, open, its 1,200/h), so the tile's 2 / 3 and the 3,600/h total are true; the base fixture's Lift 2 has no power
  const longLineLifts = lifts.map((l, i) => i === 1 ? Object.assign({}, l, { state: 0, status: 0, powered: true, chairsRiding: 28, capacityPerHour: 1200 }) : l);
  const longLineResorts = resorts.map((r, i) => i === 0 ? Object.assign({}, r, { capacityPerHour: 3600 }) : r);
  const longLineLive = Object.assign({}, live, { liftsClosed: 0 });
  const longLineRiders = Object.assign({}, liftRiders, { lifts: [
    Object.assign({}, liftRiders.lifts[0], { line: 650, wait: 3 }),
    Object.assign({}, liftRiders.lifts[1], { closed: false, service: 0, line: 80, wait: 2 }),
    liftRiders.lifts[2]] });
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a long line"] = Object.assign({}, base, { hubOpen: true, resorts: longLineResorts,
    resortLive: [longLineLive, live2], selectedResort: SIGN, runs, runLive, lifts: longLineLifts, history, build: buildItems({ built: ["school"] }), liftRiders: longLineRiders,
    problems: [
      { sign: SIGN, code: 36, severity: 1, subject: E(301), subjectTop: E(311), name: "Meadow Quad", count: -1, pct: -1, factor: "", more: 0, detail: 650, ifFixed: -1, buildItem: "" },
      problems[0],
    ] });
  // Code 38 SkiDaysOutOfTime: half of the guests of the last day ran out of time on the way. It stands for the car row (code 20).
  window.SkiScenarios["Ash Flat (runs, lifts, problems), guests out of time"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }), liftRiders,
    problems: [
      { sign: SIGN, code: 38, severity: 2, subject: SIGN, subjectTop: NULL, name: "", count: -1, pct: -1, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" },
      problems[2],
    ] });
  // Code 29 DepotNoRoad: a Ski Bus Stop without a road. The click flies to the stop.
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a bus stop without a road"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }), liftRiders,
    problems: [
      { sign: SIGN, code: 29, severity: 2, subject: E(445), subjectTop: NULL, name: "", count: 1, pct: -1, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" },
    ] });
  // Codes 43 to 46: open Ski Bus Stops from which no bus drives, 46 with each of its texts
  window.SkiScenarios["Ash Flat (runs, lifts, problems), ski bus problems"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }), liftRiders,
    problems: [[43, 0], [44, 0], [45, 0], [46, 0], [46, 1], [46, 2]].map(([code, detail]) => ({ sign: SIGN, code, severity: 2, subject: E(445), subjectTop: NULL, name: "", count: 1, pct: -1, factor: "", more: 0, detail, ifFixed: -1, buildItem: "" })) });
  // Code 32 LiftLowSpan: Meadow Quad's chairs pass 1.2 m above the ground between towers 12 and 13 (the longest WHERE). r122: no band
  // row (a geometry fact); Meadow Quad's row tooltip in the Lifts view lists it. subject = the span's net edge, no top (focusLift flies to the low point).
  window.SkiScenarios["Ash Flat (runs, lifts, problems), a low span"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }),
    problems: [
      problems[0],
      { sign: SIGN, code: 32, severity: 1, subject: E(952), subjectTop: NULL, name: "Meadow Quad", count: 12, pct: 0, factor: "", more: 13, detail: 12, ifFixed: -1, buildItem: "" },
      problems[2],
    ] });

  // DECISIONS 588 f: four lifts without power (code 5, folded into one band line) and a low span. C# SortAndCut counts the folded
  // rows as one slot, so the dim low-span row reaches the band (it used to be cut in a crowded area).
  const noPower = (i) => ({ sign: SIGN, code: 5, severity: 2, subject: E(960 + i), subjectTop: NULL, name: "Lift " + i, count: -1, pct: -1, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" });
  window.SkiScenarios["Ash Flat (runs, lifts, problems), four lifts without power and a low span"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }),
    problems: [
      noPower(1), noPower(2), noPower(3), noPower(4),
      { sign: SIGN, code: 32, severity: 1, subject: E(952), subjectTop: NULL, name: "Lift 8", count: 0, pct: 1, factor: "", more: 1, detail: 14, ifFixed: -1, buildItem: "" },
    ] });

  // r3/ui (1.0.2): the sign is stopped (efficiency 0 %) and C# names no factor (a merged lodge's closed-for-goods flap, Corwen pass
  // 2026-11-17). The band reads "Welcome Sign stopped", never "Welcome Sign stopped:" with nothing after. More rows give the
  // "+N more problems" list something to open over the view tiles.
  window.SkiScenarios["Ash Flat, sign stopped with no named factor"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, history, build: buildItems({ built: ["school"] }),
    problems: [
      { sign: SIGN, code: 4, severity: 2, subject: NULL, subjectTop: NULL, name: "", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 100, buildItem: "" },
      problems[2],
      noPower(1),
      { sign: SIGN, code: 32, severity: 1, subject: E(952), subjectTop: NULL, name: "Lift 8", count: 0, pct: 1, factor: "", more: 1, detail: 14, ifFixed: -1, buildItem: "" },
    ] });

  // Contract 66 (1.1 T5): a 1.0.5 save in 1.1. The card in place of the body: the offer at its longest (every total, four rows with the
  // longest names, "+N more runs", the backup failed), the review after Convert, and the closed card's notice line over the body.
  const convertRows = [
    { name: "Grand Mountain Hospitality Warming Hut Run", what: 1, refund: 12450, band: 0, shapeBand: 0 },
    { name: "Maximiliana Oberhollenzer Glades", what: 3, refund: 0, band: 0, shapeBand: 0 },
    { name: "North Face", what: 4, refund: 0, band: 3, shapeBand: 4 },
    { name: "Trail 2", what: 2, refund: 0, band: 0, shapeBand: 0 },
  ];
  const convertOffer = { phase: 2, open: true, runs: 21, done: 21, total: 21, corridors: 14, networks: 3, bowls: 3, lost: 1, trails: 24, refund: 12450,
    bandsKept: 18, featuresDropped: 1, backupFailed: true, backupName: "", undone: false, trailsLost: 0, refused: false, rows: convertRows, more: 2 };
  window.SkiScenarios["Ash Flat, old runs: conversion offer"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }), convert: convertOffer });
  window.SkiScenarios["Ash Flat, old runs: conversion review"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    convert: Object.assign({}, convertOffer, { phase: 4, backupFailed: false, backupName: "Mount Saint Bernadette before trails 2026-12-04 09-41" }) });
  window.SkiScenarios["Ash Flat, old runs: conversion card closed"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    convert: Object.assign({}, convertOffer, { open: false }) });
  // After Undo conversion: the offer again, with the out-of-service line on top. And a 1.1 save back from 1.0.6: the trails-lost notice.
  window.SkiScenarios["Ash Flat, old runs: conversion undone"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    convert: Object.assign({}, convertOffer, { undone: true }) });
  window.SkiScenarios["Ash Flat, trails lost notice"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    convert: Object.assign({}, convertNone, { trailsLost: 1284 }) });
  // Review with the card closed, right after a refused bulldozer click on an old run: the notice line carries the refusal text.
  window.SkiScenarios["Ash Flat, old runs: bulldozer refused"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    convert: Object.assign({}, convertOffer, { phase: 4, open: false, backupFailed: false, refused: true }) });

  // Contract 70 (1.1 T6): the trail tool's bowl brush (no Groomed / feature rows, one note), a picked trail (Edit, the trash, On / Off rows,
  // the thin-stretch tip on North Face) and the trail map, North American and European. The map: a 1,600 m square, a ridge running
  // north-south (a shade band), three trails (groomed with a thin and an icy stretch, a dashed natural trail, a cat track), one bowl, two
  // lifts. Labels and the legend at their longest.
  window.SkiScenarios["Drawing a bowl, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ active: "runGroomed", built: ["school"] }),
    drawRun: { active: true, bowl: true, groomed: false, guns: false, lights: false, park: false, parkPick: 0, signs: true, parkTrail: NULL, parkTrailName: "", pending: false, pendingBlock: "", catTrack: false, skiWay: false, evenSlope: false, smoothRolls: false, trackGuns: true, snap: true, gunTrails: 0, drawn: 0, gunsHa: -1, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" } });
  // 96 x 96 cells (T6b). The codes come from the same math as C# TrailMapRules.Shade (contract 73, wave 4 R1: three lights at 315, 270 and
  // 0 degrees weighted 0.5 / 0.25 / 0.25, a slope term capped at 40 degrees, one 3 x 3 blur, 12 tone steps centered on flat ground, 3
  // elevation bands; one base-36 character per cell), run over a smooth synthetic mountain: a ridge running north-south with a rounded
  // shoulder, a gentle bowl on the east side and a flat plain along the bottom third. So the harness shows what the quantizer makes of
  // real-looking ground, not hand-drawn bands. TB-M4 holds the C# oracles; this copy only draws the picture.
  const G = 96, BOX_M = 1600, CELL_M = BOX_M / G;
  const heightAt = (xm, zm) => {   // xm east, zm from the north edge
    const u = xm / BOX_M, v = zm / BOX_M;
    const ridge = 420 * Math.exp(-Math.pow((u - 0.52 + 0.04 * Math.sin(v * 7)) / 0.17, 2));
    const shoulder = 160 * Math.exp(-Math.pow((u - 0.82) / 0.2, 2)) * Math.exp(-Math.pow((v - 0.3) / 0.25, 2));
    const s = Math.max(0, Math.min(1, (0.68 - v) / 0.45));
    const fall = s * s * (3 - 2 * s);   // smoothstep: the foot of the mountain has no crease (T328: TrailBatch TB-M9 renders the same ground)
    return fall * fall * (ridge + shoulder) + 3 * Math.sin(u * 40) * Math.sin(v * 33) * 0.1;
  };
  const hts = [];
  for (let r = 0; r <= G; r++) for (let c = 0; c <= G; c++) hts.push(heightAt(c * CELL_M, r * CELL_M));
  const light = (az) => { const a = az * Math.PI / 180, e = Math.PI / 4; return [Math.sin(a) * Math.cos(e), Math.cos(a) * Math.cos(e), Math.sin(e)]; };
  const LIGHTS = [[light(315), 0.5], [light(270), 0.25], [light(0), 0.25]];
  const lo = Math.min(...hts), hi = Math.max(...hts), span = Math.max(hi - lo, 100);
  const tone = [], band = [];
  for (let r = 0; r < G; r++) for (let c = 0; c < G; c++) {
    const nw = hts[r * (G + 1) + c], ne = hts[r * (G + 1) + c + 1], sw = hts[(r + 1) * (G + 1) + c], se = hts[(r + 1) * (G + 1) + c + 1];
    const dzdx = ((ne + se) - (nw + sw)) * 0.5 / CELL_M, dzdy = ((nw + ne) - (sw + se)) * 0.5 / CELL_M;
    const nl = Math.hypot(dzdx, dzdy, 1), n3 = [-dzdx / nl, -dzdy / nl, 1 / nl];
    let mdow = 0;
    for (const [L, w] of LIGHTS) mdow += w * Math.max(0, Math.min(1, n3[0] * L[0] + n3[1] * L[1] + n3[2] * L[2]));
    const slope = Math.min(40, Math.atan(Math.hypot(dzdx, dzdy)) * 180 / Math.PI);
    tone.push(0.86 + 1.25 * (mdow - Math.SQRT1_2) - 0.0065 * slope);
    band.push(Math.round(Math.max(0, Math.min(1, ((nw + ne + sw + se) / 4 - lo) / span)) * 2));
  }
  let shade = "";
  for (let r = 0; r < G; r++) for (let c = 0; c < G; c++) {
    let sum = 0, n = 0;
    for (let dr = -1; dr <= 1; dr++) for (let dc = -1; dc <= 1; dc++) {
      const rr = r + dr, cc = c + dc;
      if (rr >= 0 && rr < G && cc >= 0 && cc < G) { sum += tone[rr * G + cc]; n++; }
    }
    const t = Math.max(0, Math.min(1, sum / n));
    const step = Math.max(0, Math.min(11, 9 + Math.round((t - 0.86) * 11)));
    shade += (step * 3 + band[r * G + c]).toString(36);
  }
  // spot heights (R2) as C# picks them: the summit (the highest inner corner, a local top), the lowest lift base, the lift tops
  let peak = -1;
  for (let r = 1; r < G; r++) for (let c = 1; c < G; c++) if (peak < 0 || hts[r * (G + 1) + c] > hts[peak]) peak = r * (G + 1) + c;
  const peakXY = [Math.round((peak % (G + 1)) * 1000 / G), Math.round(Math.floor(peak / (G + 1)) * 1000 / G)];
  const ELEV = 1400;   // the box's ground sits 1,400 m up (a mountain city)
  const hAtMap = (x, y) => ELEV + heightAt(x / 1000 * BOX_M, y / 1000 * BOX_M);
  const mapLiftEnds = [[340, 860, 230, 110], [780, 880, 560, 90]];   // the two lifts below (x0, y0, x1, y1)
  const spotCands = [{ x: peakXY[0], y: peakXY[1], m: Math.round(ELEV + hts[peak]), kind: 0 }];
  const lowBase = mapLiftEnds.reduce((b, l) => (hAtMap(l[0], l[1]) < hAtMap(b[0], b[1]) ? l : b));
  spotCands.push({ x: lowBase[0], y: lowBase[1], m: Math.round(hAtMap(lowBase[0], lowBase[1])), kind: 1 });
  mapLiftEnds.map((l) => ({ x: l[2], y: l[3], m: Math.round(hAtMap(l[2], l[3])), kind: 2 })).sort((p, q) => q.m - p.m).forEach((p) => spotCands.push(p));
  // r9 slot3-map: ONE source for summit and base, as C# sends them: the area's (ResortStats.SummitM / BaseM, the hub's Mountain values), whose
  // difference is the area row's verticalM (610 m here). The summit and base spots carry them.
  const AREA_VERTICAL_M = resorts[0].verticalM, AREA_BASE_M = ELEV, AREA_SUMMIT_M = ELEV + AREA_VERTICAL_M;
  spotCands[0].m = AREA_SUMMIT_M;
  spotCands[1].m = AREA_BASE_M;
  const mapSpots = [];
  for (const p of spotCands) if (mapSpots.length < 3 && mapSpots.every((k) => Math.hypot(k.x - p.x, k.y - p.y) >= 80)) mapSpots.push(p);
  // Contract 74 (T328): the relief image. The harness cannot load live://, so it shows a static PNG of the same C# rule over this same
  // ground (TrailBatch TB-M9 renders it from TrailMapRules.ReliefPixelOf and fails when the committed file is stale).
  const mapBase = (name, id, at) => {
    const R = 125 * 1000 / BOX_M, lines = [];
    for (const [x, y] of at) {
      let run = [];
      for (let k = 0; k <= 48; k++) {
        const px = x + R * Math.cos(k * Math.PI / 24), py = y + R * Math.sin(k * Math.PI / 24);
        if (at.every(([u, v]) => Math.hypot(px - u, py - v) >= R - 0.01)) run.push(Math.round(px), Math.round(py));
        else { if (run.length > 2) lines.push(run); run = []; }
      }
      if (run.length > 2) lines.push(run);
    }
    return { entity: E(id), name, lines };
  };
  const trailMapOpen = { open: true, ready: true, minX: -800, minZ: -800, sizeM: BOX_M, grid: G, shade, relief: "/harness/relief-ashflat.png", more: 2,
    // Contract 75 (T337): the box the image was built for, and its layers (forest 1, water 2) for the legend.
    reliefMinX: -800, reliefMinZ: -800, reliefSizeM: BOX_M, reliefLayers: 3,
    // Contract 78 (1.1 panorama P1): Plan, the default view (C# sends the panorama fields empty then)
    view: 0, pano: "", panoState: 0, panoAzDeg: 0, panoBusy: false, panoArea: 0, panoWanted: 0, panoMask: 0, panoCanEdit: false, panoEdited: false, panoStyle: 0, panoAreas: [], panoNames: [], numbersOn: true,
    // Contract 81 (1.1 T346): no picture saved yet in this load
    exportState: 0, exportFile: "", exportList: "", exportFail: 0,
    // Contract 79 (P3a), r9: the area's summit and base (C#: the hub's Mountain values, summit - base = the area row's verticalM)
    summitM: AREA_SUMMIT_M, baseM: AREA_BASE_M,
    spots: mapSpots,
    // The base areas as C# derives them (125 m around each member: 78 units on this map)
    bases: [mapBase("Main base", 501, [[300, 845], [340, 860], [270, 800]]), mapBase("East base", 302, [[780, 880]]), mapBase("Mid-mountain", 502, [[455, 430]])],
    // T353c (contract 85, T353b): the Plan's merged place rows (map units; facts: tickets 1, food 2, school 4, first aid 8, restroom 16, bus 128,
    // parking 512, paid 1024), synthetic: the base lodge with its bus stop, a free and a paid lot, the school, the patrol hut, a mid hut
    places: [
      { x: 300, y: 845, facts: 1 | 2 | 128, spaces: 0, members: 3, kind: 0, rank: 0 },
      { x: 235, y: 885, facts: 512, spaces: 140, members: 1, kind: 3, rank: 1 },
      { x: 430, y: 895, facts: 512 | 1024, spaces: 60, members: 1, kind: 3, rank: 1 },
      { x: 455, y: 430, facts: 2 | 16, spaces: 0, members: 2, kind: 0, rank: 2 },
      { x: 250, y: 135, facts: 8, spaces: 0, members: 1, kind: 0, rank: 3 },
      { x: 735, y: 850, facts: 4, spaces: 0, members: 1, kind: 0, rank: 7 },
    ],
    lotSpaces: 200, streetSpaces: 35,
    trails: [
      { entity: E(201), name: "Ash Flat Meadow", band: 1, gradePct: 15, kind: 0, trailKind: 1, number: 1, defaultName: false, openState: 2, loop: false, widthM: 40,
        pts: [180, 120, 230, 260, 300, 420, 320, 600, 360, 820], thin: [400, 520], icy: [700, 820] },
      { entity: E(202), name: "Trail 2", band: 2, gradePct: 24, kind: 1, trailKind: 1, number: 2, defaultName: true, openState: 2, loop: false, widthM: 30,
        pts: [520, 100, 560, 300, 640, 480, 700, 700, 760, 880], thin: [], icy: [] },
      { entity: E(203), name: "North Face", band: 3, gradePct: 38, kind: 3, trailKind: 2, number: 3, defaultName: false, openState: 1, loop: false, widthM: 25,
        pts: [820, 90, 860, 250, 900, 420], thin: [0, 300], icy: [] },
      { entity: E(205), name: "Cat Track", band: 1, gradePct: 4, kind: 4, trailKind: 3, number: 0, defaultName: false, openState: 2, loop: false, widthM: 8,
        pts: [150, 900, 400, 930, 650, 920, 900, 900], thin: [], icy: [] },
      { entity: E(206), name: "Steep Gullies", band: 3, gradePct: 45, kind: 3, trailKind: 2, number: 4, defaultName: false, openState: 0, loop: false, widthM: 240,
        pts: [610, 120, 640, 300, 600, 460], thin: [], icy: [] },
      { entity: E(208), name: "Old Sawmill Run", band: 2, gradePct: 26, kind: 1, trailKind: 1, number: 5, defaultName: false, openState: 0, loop: false, widthM: 30,
        pts: [60, 160, 90, 340, 130, 520, 110, 700], thin: [], icy: [] },
      { entity: E(207), name: "Maximiliana Oberhollenzer Bowl", band: 4, gradePct: 52, kind: 3, trailKind: 4, number: 0, defaultName: false, openState: 2, loop: true, widthM: 0,
        pts: [420, 520, 520, 500, 560, 600, 500, 680, 410, 640], thin: [], icy: [] },
    ],
    lifts: [
      { entity: E(301), top: E(311), name: "Meadow Quad", x0: 340, y0: 860, x1: 230, y1: 110, status: 0 },
      { entity: E(302), top: E(312), name: "Lift 2", x0: 780, y0: 880, x1: 560, y1: 90, status: 1 },
    ] };
  window.SkiScenarios["Trail map open, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }), buildingCard: cardHidden, trailMap: trailMapOpen });
  // r29 objectactions (contract 94): Trail 2 closed by the player (RunRow.closed). Its row reads Closed (the ring, the row dimmed, the
  // tooltip's Closed line), its detail's Closed check is on, and the map draws it hollow (C# sends openState Closed for a player-closed trail).
  const closedRuns = runs.map((r) => (r.entity.index === 202 ? Object.assign({}, r, { closed: true }) : r));
  window.SkiScenarios["Ash Flat, no tool on, a closed trail"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs: closedRuns, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }) });
  window.SkiScenarios["Trail map open, Ash Flat, a closed trail"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs: closedRuns, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden,
    trailMap: Object.assign({}, trailMapOpen, { trails: trailMapOpen.trails.map((t) => (t.entity.index === 202 ? Object.assign({}, t, { openState: 0 }) : t)) }) });
  window.SkiScenarios["Trail map open, European grading, Ash Flat (runs, lifts, problems)"] =Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, gradeScheme: 1, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: trailMapOpen });
  // T328: the relief image fails (a 404 here, a live:// error in the game): the map draws its cells, never a blank map.
  window.SkiScenarios["Trail map open, relief failed, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, { relief: "/harness/relief-missing.png" }) });
  // T337: the box changed and the new image is not built yet (size 0): plain paper under the trails, never the old box's cells.
  window.SkiScenarios["Trail map open, relief pending, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, { reliefSizeM: 0, reliefLayers: 0 }) });
  // T337: a crowded summit (the 2026-12-04 game slot: five lifts and most trails meet at one top station): the names rank lifts first,
  // keep off the stations and take leader lines when the near spots are taken.
  const trailMapCrowd = Object.assign({}, trailMapOpen, { more: 0,
    spots: [{ x: 520, y: 205, m: AREA_SUMMIT_M, kind: 0 }, { x: 300, y: 880, m: AREA_BASE_M, kind: 1 }],
    trails: [
      { entity: E(401), name: "Lower Chickadee", band: 1, gradePct: 14, kind: 0, trailKind: 1, number: 1, defaultName: false, openState: 2, loop: false, widthM: 30,
        pts: [510, 245, 420, 330, 330, 450, 250, 600], thin: [], icy: [] },
      { entity: E(402), name: "First Time", band: 1, gradePct: 12, kind: 0, trailKind: 1, number: 2, defaultName: false, openState: 2, loop: false, widthM: 30,
        pts: [520, 250, 560, 380, 600, 520], thin: [], icy: [] },
      { entity: E(403), name: "Sawmill", band: 2, gradePct: 24, kind: 1, trailKind: 1, number: 3, defaultName: false, openState: 2, loop: false, widthM: 30,
        pts: [530, 240, 640, 330, 700, 470, 760, 600], thin: [], icy: [] },
      { entity: E(404), name: "Lower Highland Way", band: 1, gradePct: 10, kind: 0, trailKind: 1, number: 4, defaultName: false, openState: 2, loop: false, widthM: 25,
        pts: [500, 250, 380, 280, 220, 330, 120, 420], thin: [], icy: [] },
      { entity: E(405), name: "Gully Washer", band: 4, gradePct: 48, kind: 3, trailKind: 2, number: 5, defaultName: false, openState: 2, loop: false, widthM: 25,
        pts: [515, 250, 480, 380, 450, 520], thin: [], icy: [] },
      { entity: E(406), name: "Mountain Goat", band: 3, gradePct: 36, kind: 3, trailKind: 1, number: 6, defaultName: false, openState: 2, loop: false, widthM: 30,
        pts: [525, 250, 600, 300, 720, 360, 850, 420], thin: [], icy: [] },
      { entity: E(407), name: "Promenade", band: 1, gradePct: 9, kind: 0, trailKind: 1, number: 7, defaultName: false, openState: 2, loop: false, widthM: 40,
        pts: [520, 255, 540, 450, 500, 650, 420, 820], thin: [], icy: [] },
      { entity: E(408), name: "Steep Gullies", band: 4, gradePct: 50, kind: 3, trailKind: 2, number: 8, defaultName: false, openState: 2, loop: false, widthM: 25,
        pts: [540, 245, 600, 260, 680, 250, 760, 230], thin: [], icy: [] },
      { entity: E(409), name: "Upper Village Way", band: 1, gradePct: 8, kind: 0, trailKind: 1, number: 9, defaultName: false, openState: 2, loop: false, widthM: 30,
        pts: [120, 700, 300, 760, 500, 800], thin: [], icy: [] },
    ],
    lifts: [
      { entity: E(401), top: E(411), name: "Summit Express", x0: 300, y0: 880, x1: 515, y1: 225, status: 0 },
      { entity: E(402), top: E(412), name: "Village Gondola", x0: 120, y0: 700, x1: 505, y1: 235, status: 0 },
      { entity: E(403), top: E(413), name: "Eagle Chair", x0: 760, y0: 860, x1: 530, y1: 228, status: 0 },
      { entity: E(404), top: E(414), name: "Ridge Lift", x0: 900, y0: 560, x1: 540, y1: 240, status: 0 },
      { entity: E(405), top: E(415), name: "Lift 5", x0: 640, y0: 620, x1: 525, y1: 245, status: 0 },
    ] });
  window.SkiScenarios["Trail map open, crowded summit, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: trailMapCrowd });
  // r17 (test slot 11, Plan at text scale 1.5: discs 2 and 4 drawn over each other, disc 6 under the Snowdrift name): seven parallel trails
  // 20 units apart, 120 long (the bridgeArt11 Plan's west face, from the slot shot), one name of 41 characters (its key row at text scale
  // 1.5 ends in an ellipsis; the whole name is in the tooltip). Before the r17 fix, placeLabels stacked ringed discs here
  // at text scale 1.25 and 1.5.
  const parallelNames = ["Lone Pine", "Cliffhanger", "Ptarmigan", "Snow Squall", "Snowdrift", "Acorn", "Chimney Sweep Run Through the Old Larches"];
  const trailMapParallel = Object.assign({}, trailMapOpen, { more: 0, spots: [{ x: 480, y: 410, m: AREA_SUMMIT_M, kind: 0 }],
    trails: parallelNames.map((name, i) => ({ entity: E(720 + i), name, band: 2, gradePct: 20, kind: 1, trailKind: 1, number: i + 1, defaultName: false,
      openState: 2, loop: false, widthM: 30, pts: [500 + i * 20, 450 + (i % 2) * 15, 500 + i * 20, 570], thin: [], icy: [] })),
    lifts: [{ entity: E(740), top: E(741), name: "Lift 5", x0: 480, y0: 600, x1: 480, y1: 430, status: 0 }] });
  window.SkiScenarios["Trail map open, parallel trails, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: trailMapParallel });
  // r14 (test slot 8): Options "Trail numbers" off (the Plan labels the names alone), on the Ash Flat map and on the crowded summit
  window.SkiScenarios["Trail map open, numbers off, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, { numbersOn: false }) });
  window.SkiScenarios["Trail map open, crowded summit, numbers off, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapCrowd, { numbersOn: false }) });
  // The painted view: pictures, click boxes and areas as tests/PanoramaBatch --parts --print --harness writes them (panorama-<scene>.js and its PNGs)
  window.SkiPanoramaView = (scene, id) => {
    const p = (window.SkiPanorama || {})[scene] || { views: [{ pano: "", panoAzDeg: 0, panoMask: 0, panoNames: [] }], areas: [] };
    return Object.assign({ view: 1, panoState: 2, panoArea: id, panoWanted: id, panoBusy: false, panoCanEdit: true }, p.views[id] || p.views[0]);
  };
  const trailMapPano = Object.assign({}, trailMapOpen, window.SkiPanoramaView("ashflat", 0));
  window.SkiScenarios["Trail map open, panorama, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: trailMapPano });
  window.SkiScenarios["Trail map open, panorama, European grading, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true,
    resorts, resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, gradeScheme: 1, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: trailMapPano });
  // a resort with roads, a lake, a village and services
  window.SkiScenarios["Trail map open, panorama, Corwen roads (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, window.SkiPanoramaView("corwen-roads", 0)) });
  // a resort painted in areas: the whole mountain, one area, an area being painted, and the longest names the buttons and the card must hold
  const large = (window.SkiPanorama || {}).large || { views: [], areas: [], lifts: [] };
  const trailMapAreas = Object.assign({}, trailMapOpen, { panoAreas: large.areas,
    lifts: large.lifts.map((l, i) => Object.assign({ entity: E(301 + i), top: E(331 + i), x0: 100 + 40 * (i % 20), y0: 900, x1: 120 + 40 * (i % 20), y1: 150, status: 0 }, l)) });
  window.SkiScenarios["Trail map open, panorama, whole mountain, areas (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapAreas, window.SkiPanoramaView("large", 0)) });
  window.SkiScenarios["Trail map open, panorama, one area, areas (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapAreas, window.SkiPanoramaView("large", 2)) });
  window.SkiScenarios["Trail map open, panorama, one area painting, areas (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapAreas, window.SkiPanoramaView("large", 1), { panoWanted: 2, panoBusy: true, panoCanEdit: false }) });
  window.SkiScenarios["Trail map open, panorama, long names, areas (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapAreas, window.SkiPanoramaView("large", 1), { panoEdited: true,
      panoAreas: large.areas.map((a, i) => Object.assign({}, a, { name: ["Maximilianenhöhe Nordseite und Umgebung", "Old Sawmill and the Upper Meadows", "Skischaukel West"][i], poster: i !== 0 })) }) });
  // the first build is being painted: the note on plain paper, the toggle on Panorama
  window.SkiScenarios["Trail map open, panorama painting, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, { view: 1, panoState: 1 }) });
  // the painted view failed in this session: Plan, the Panorama button disabled with its reason
  window.SkiScenarios["Trail map open, panorama off, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, { panoState: 3 }) });
  // Contract 81 (1.1 T346): Save as picture: saving (the button busy), saved (the longest file name a 32-character area name gives), failed
  window.SkiScenarios["Trail map open, panorama, picture saving, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapPano, { exportState: 1 }) });
  window.SkiScenarios["Trail map open, picture saved, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden,
    trailMap: Object.assign({}, trailMapOpen, { exportState: 2, exportFile: "Ash Flat Mountain Resort and Spa trail map 2026-12-05 (12).png",
      exportList: "Ash Flat Mountain Resort and Spa trail list 2026-12-05 (12).png" }) });
  window.SkiScenarios["Trail map open, picture failed, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts,
    resortLive: [live, live2], selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapOpen, { exportState: 3, exportFail: 1 }) });
  window.SkiScenarios["Trail map loading, Ash Flat (runs, lifts, problems)"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapClosed, { open: true }) });
  window.SkiScenarios["Trail map empty, Resort 2"] = Object.assign({}, base, { hubOpen: true, resorts, resortLive: [live, live2],
    selectedResort: SIGN2, runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }),
    buildingCard: cardHidden, trailMap: Object.assign({}, trailMapClosed, { open: true, ready: true, sizeM: 600, shade: "" }) });
  // 1.1 hub life (H-B skier levels, H-C Today card, the Welcome Sign fold): the day ledger's edge cases. Each name starts with the main
  // scenario's, so the layout check runs every view, fold and the Today card on them.
  {
    const ashWith = (extra, liveExtra) => Object.assign({}, base, { hubOpen: true, resorts, resortLive: [Object.assign({}, live, liveExtra || {}), live2], selectedResort: SIGN,
      runs, runLive, lifts, problems, history, build: buildItems({ built: ["school"] }), buildingCard: cardHidden }, extra);
    const S = window.SkiScenarios;
    const seatsOf = (f) => lodgeSeats.map((r) => Object.assign({}, r, f(r)));
    // Nobody skied yet today (just after the 05:00 roll), the resident scan not run yet.
    S["Ash Flat (runs, lifts, problems), skiers empty"] = ashWith({ skiDay: { ready: true, areas: [dayEmpty(SIGN), dayEmpty(SIGN2)] },
      residentSkiers: { known: false, seasonKnown: false, rows: -1, onSkis: -1, skiedThisSeason: -1, lessonThisSeason: -1, movedUp: -1, grewUp: -1, advancedPlus: -1, localAdvanced: -1 } });
    // Experts found no double black from a lift top (the widest missing line), the set capped (the "≈" mark), counts since load.
    S["Ash Flat (runs, lifts, problems), skiers missing"] = ashWith({ skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { sinceLoad: true, skiersCapped: true, skiers: 4000,
      levels: [1210, 1688, 802, 300], noLevel: [0, 0, 40, 188], missingLevel: 3 }), dayEmpty(SIGN2)] } });
    // The ledger not ready (just loaded) and no resident scan: every value "–".
    S["Ash Flat (runs, lifts, problems), skiers missing data"] = ashWith({ skiDay: { ready: false, areas: [] }, residentSkiers: undefined });
    // Summer: the lifts closed for the season (the card's one note), the area's season months known.
    // 1.1 T345b: the lodge seats in summer, no skier at lunch (town visitors only).
    S["Ash Flat (runs, lifts, problems), summer"] = ashWith({ skiDay: { ready: true, areas: [Object.assign({}, dayEmpty(SIGN), { sinceLoad: false, events: [] }), dayEmpty(SIGN2)] },
      lodgeSeats: seatsOf((r) => ({ skiers: r.inside >= 0 ? 0 : -1, sinceLoad: false })) },
      { summer: true, openSeason: false, status: 1, runsOpen: 0, runsPartly: 0, seasonHint: 7, snowPct: 0, snowDepthCm: 0, skiDaysPowderPct: 0 });
    // 1.1 T345b (contract 79): the Lodge seats fold. Just loaded: seats known, nothing read yet (every inside, skiers, fullest and visitors per month
    // -1: "–" and empty tracks). Empty: the area has no lodge row (the fold is not drawn). Summer is below (no skier at lunch).
    S["Ash Flat (runs, lifts, problems), lodge seats unknown"] = ashWith({ lodgeSeats: seatsOf(() => ({ inside: -1, skiers: -1, fullest: -1, fullestMin: -1, perMonth: -1 })) });
    S["Ash Flat (runs, lifts, problems), lodge seats empty"] = ashWith({ lodgeSeats: [] });
    // 1.1 T351b (contract 82): the roadless Hut with a lift station in reach (the main scenario: "Skiers come here for lunch"), the same Hut with no
    // station within reach (the NoLink line and its lever line), and the lunch break off in Options (the header tip, the roadless line without lunches,
    // no lunch line on any row, no lunches today).
    S["Ash Flat (runs, lifts, problems), lodge seats roadless linked"] = ashWith({ lodgeSeats: seatsOf((r) => (r.road ? {} : { lunchLink: true, lunches: r.inside > 0 ? 7 : 0 })) });
    S["Ash Flat (runs, lifts, problems), lodge seats roadless unlinked"] = ashWith({ lodgeSeats: seatsOf((r) => (r.road ? {} : { lunchLink: false, lunches: 0 })) });
    // r36 (docs critic 2026-12-09): the Not linked entry picked in the header, with the arrows (three entries). The header's area name is then
    // text of ours (HUB_LOC.unlinkedShort), which must fit at text scale 1 (layout-check.js checkOne).
    S["Ash Flat (runs, lifts, problems), Not linked shown"] = ashWith({ selectedResort: NULL });
    // r36: the planner's region over the scan cap. QUICK_STATUS[TooLarge] names the cap in the player's length unit (imperial here: about 6.2 mi).
    S["Ash Flat (runs, lifts, problems), planner region too large, imperial"] = ashWith({ displayUnits: 1, quickRuns: Object.assign({}, quickRuns, { active: true,
      phase: "Region", corners: 5, areaM2: 12400000, maxAreaM2: 9000000, verticalM: 820, regionState: "Over", status: "SkiResort.Tooltip.QUICK_STATUS[TooLarge]" }) });
    S["Ash Flat (runs, lifts, problems), lodge seats lunch off"] = ashWith({ lodgeSeats: seatsOf(() => ({ lunchOn: false, lunches: 0 })),
      skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { lunches: 0, busiestLodge: NULL, busiestLodgeLunches: 0, busiestLodgePeak: 0, busiestLodgeMin: -1,
        yesterday: Object.assign({}, dayYesterday, { lunches: 0 }) }), dayEmpty(SIGN2)] } });
    // 1.1 T351b: the Today card's Lunches row at its widest (a long lodge name, three digit counts), and the day before any lunch (the row is absent).
    S["Ash Flat (runs, lifts, problems), today lunches long name"] = ashWith({ skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { lunches: 2480,
      busiestLodge: E(414), busiestLodgeLunches: 960, busiestLodgePeak: 200, busiestLodgeMin: 1439 }), dayEmpty(SIGN2)] } });
    S["Ash Flat (runs, lifts, problems), today no lunches yet"] = ashWith({ skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { lunches: 0, busiestLodge: NULL,
      busiestLodgeLunches: 0, busiestLodgePeak: 0, busiestLodgeMin: -1, yesterday: Object.assign({}, dayYesterday, { lunches: 0 }) }), dayEmpty(SIGN2)] } });
    // hubfix round (r8/hubfix): the Finances tile at the money sizes the short form is for. A six-digit loss (still the full form), seven digits
    // (the short form), and nine digits; one live row carries the Net, the tile is the Net.
    // The extra money rides on the ticket row, in the live row and in History's month in progress, so the nine rows and the History net still add
    // up (test-hub-rules T22.4).
    const moneyNet = (net) => {
      const d = net - live.netMonth, h0 = history[0], i = h0.flags.length - 1;
      const h = Object.assign({}, h0, { ticketIncome: h0.ticketIncome.slice(), wagesCost: h0.wagesCost.slice() });
      if (d >= 0) {
        h.ticketIncome[i] += d;
        return ashWith({ history: [h, history[1]] }, { netMonth: net, ticketsThisMonth: live.ticketsThisMonth + d, incomeMonth: live.incomeMonth + d });
      }
      h.wagesCost[i] -= d;   // a loss rides on the wages row (a cost is never negative)
      return ashWith({ history: [h, history[1]] }, { netMonth: net, wagesSoFar: live.wagesSoFar - d, costsMonth: live.costsMonth - d });
    };
    S["Ash Flat (runs, lifts, problems), money six digits"] = moneyNet(-173238);
    S["Ash Flat (runs, lifts, problems), money seven digits"] = moneyNet(1234567);
    S["Ash Flat (runs, lifts, problems), money nine digits"] = moneyNet(-123456789);
    // Night: the lifts closed, the card still shows the day that ended (the ledger rolls at 05:00): the last ride 19:10, a stopped lift and
    // one the player closed (the base lifts and riders), and one event, powder at 05:12.
    S["Ash Flat (runs, lifts, problems), today night"] = ashWith({ skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { events: [{ kind: 5, minute: 312, count: 0, subject: NULL, name: cn("Ash Flat") }], moreEvents: 0 }), dayEmpty(SIGN2)] } });
    // Many events: seven of the day's events (the card lists them all; the Events part is page 2), the longest names.
    S["Ash Flat (runs, lifts, problems), today many events"] = ashWith({ skiDay: { ready: true, areas: [Object.assign({}, dayAsh, {
      events: [
        { kind: 3, minute: 1002, count: 0, subject: E(203), name: cn("North Face") },
        { kind: 8, minute: 955, count: 0, subject: E(999), name: cn("Grand Mountain Hospitality Express Gondola") },
        { kind: 4, minute: 930, count: 0, subject: E(201), name: cn("Ash Flat Meadow") },
        { kind: 1, minute: 905, count: 0, subject: E(301), name: cn("Meadow Quad") },
        { kind: 2, minute: 880, count: 0, subject: E(301), name: cn("Meadow Quad") },
        { kind: 5, minute: 640, count: 0, subject: NULL, name: cn("Ash Flat") },
        { kind: 3, minute: 600, count: 0, subject: E(202), name: cn("Trail 2") },
      ], moreEvents: 0 }), dayEmpty(SIGN2)] } });
    // 1.1 T354c (contract 88): mountain hazards in the hub. The base scenarios keep the switch off (no rows). Hazards: coverage 58 %, danger
    // Considerable, a trail held for avalanche control until 09:45 (Ash Flat Meadow), one closed for danger (Trail 2), one buried (North Face),
    // the three newest events (powder rush, control, a closed trail), and the problem row for the closed trail.
    const hazardRuns = (rows) => runLive.map((r) => Object.assign({}, r, rows[r.entity.index] || {}));
    const hazardProblem = (code, count) => ({ sign: SIGN, code, severity: 1, subject: NULL, subjectTop: NULL, name: "", count, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 0, buildItem: "" });
    const hazardDay = (events, more) => ({ skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { events, moreEvents: more || 0 }), dayEmpty(SIGN2)] } });
    // r15 (contract 89): of the three hazard trails two are open by their snow (the buried one is patchy), so the Trails tile reads 2 / 5 with "Closed now: 2"
    const hazardLive = { hazardsOn: true, dangerLevel: 2, dangerCause: 1, patrolCoveragePct: 58, runsClosed: 2 };
    S["Ash Flat (runs, lifts, problems), hazards"] = ashWith(Object.assign({
      runLive: hazardRuns({ 201: { hazard: 1, hazardUntilMin: 585, hazardLevel: 2 }, 202: { hazard: 2, hazardLevel: 3 }, 203: { hazard: 3, hazardUntilMin: 1020, hazardLevel: 4 }, 204: { hazardLevel: 2 } }),
      problems: [hazardProblem(33, 1)].concat(problems),
    }, hazardDay([
      { kind: 21, minute: 610, count: 2, subject: SIGN, name: cn("Ash Flat") },   // r133: the danger word moved up to Considerable (no total: the one shape; reads up)
      { kind: 12, minute: 601, count: 0, subject: E(202), name: cn("Trail 2") },
      { kind: 11, minute: 545, count: 3, subject: SIGN, name: cn("Ash Flat") },
      { kind: 10, minute: 520, count: 214, subject: E(301), name: cn("Meadow Quad") },
    ], 2)), hazardLive);
    // Coverage maxed (every trail covered: the row says so, no lever), danger Low.
    S["Ash Flat (runs, lifts, problems), hazards maxed"] = ashWith({}, { hazardsOn: true, dangerLevel: 0, patrolCoveragePct: 100 });
    // The slide: debris on North Face, a lift closed by it, two buildings lost, danger Extreme, the problem row for the buried trail.
    S["Ash Flat (runs, lifts, problems), hazards debris"] = ashWith(Object.assign({
      runLive: hazardRuns({ 203: { hazard: 3, hazardLevel: 4 }, 202: { hazardLevel: 3 } }),
      problems: [hazardProblem(34, 2)].concat(problems),
    }, hazardDay([
      { kind: 15, minute: 330, count: 2, subject: E(203), name: cn("North Face") },
      { kind: 14, minute: 330, count: 0, subject: E(301), name: cn("Meadow Quad") },
      { kind: 13, minute: 329, count: 0, subject: E(203), name: cn("North Face") },
    ])), { hazardsOn: true, dangerLevel: 4, dangerCause: 1, patrolCoveragePct: 12, runsClosed: 0, liftsClosed: 1 });   // r15: North Face is patchy, not counted open
    // One building lost and one trail open late, singular lines.
    S["Ash Flat (runs, lifts, problems), hazards singular"] = ashWith(hazardDay([
      { kind: 15, minute: 330, count: 1, subject: E(203), name: cn("North Face") },
      { kind: 11, minute: 320, count: 1, subject: SIGN, name: cn("Ash Flat") },
    ]), { hazardsOn: true, dangerLevel: 1, dangerCause: 2, patrolCoveragePct: 0 });
    // The lift Close row's reasons: no open trail at the top (Closed), the debris close, a timed control (Closing), the player's own Close (no reason).
    const pick = S["Ash Flat, no tool on (runs, lifts, problems)"];
    const liftWhy = (a, b, c) => Object.assign({}, pick, { liftRiders: Object.assign({}, liftRiders, { lifts: [
      Object.assign({}, liftRiders.lifts[0], a), Object.assign({}, liftRiders.lifts[1], b), Object.assign({}, liftRiders.lifts[2], c)] }) });
    S["Ash Flat, no tool on (runs, lifts, problems), lift closed no trail"] = liftWhy({ service: 2, closedWhy: 2, chair: 0, skiing: 0 }, { service: 1, closedWhy: 4 }, { service: 2, closedWhy: 3 });
    // r65 (contract 96): the lift rows say why a lift gets no riders (feed 3 = no way in, 4 = only from lifts without riders)
    S["Ash Flat, no tool on (runs, lifts, problems), lift no riders"] = liftWhy({ feed: 4 }, { feed: 3 }, {});
    // Trail 2's bottom stops short of the Cat Track. The picked trail's title row has Connect (its tip names the
    // cat track). C# sends the row (code 37, detail 1 = the bottom, subject the trail, subjectTop the cat track).
    S["Ash Flat, no tool on (runs, lifts, problems), loose trail end"] = Object.assign({}, pick, {
      runs: pick.runs.map((r) => (r.entity.index === 202 ? Object.assign({}, r, { joinBottom: E(205) }) : r)),
      problems: [
        { sign: SIGN, code: 37, severity: 1, subject: E(202), subjectTop: E(205), name: "", count: 1, pct: -1, factor: "", more: 0, detail: 1, ifFixed: -1, buildItem: "" },
      ] });
    // Connect left the end as it was: the picked trail's title has the reason under it (Trail 2: the city limits; the Cat Track: a fixed one, one with a length)
    const looseEnd = S["Ash Flat, no tool on (runs, lifts, problems), loose trail end"];
    const looseTrack = Object.assign({}, looseEnd, { runs: pick.runs.map((r) => (r.entity.index === 205 ? Object.assign({}, r, { joinTop: E(202) }) : r)) });
    const refusedJoin = (on, trail, partly, why, shortM) => Object.assign({}, on, { joinRefused: { trail, partly, ground: false, why, shortM } });
    S["Ash Flat, no tool on (runs, lifts, problems), loose trail end refused"] = refusedJoin(looseEnd, E(202), false, "GUARD_CITY_LIMITS", 0);
    S["Ash Flat, no tool on (runs, lifts, problems), loose cat track end refused"] = refusedJoin(looseTrack, E(205), false, "GUARD_CROSSED_RUN_BAND", 0);
    S["Ash Flat, no tool on (runs, lifts, problems), loose cat track end too steep"] = refusedJoin(looseTrack, E(205), true, "TOO_STEEP", 48);
    S["Ash Flat, no tool on (runs, lifts, problems), trail not graded"] = Object.assign({}, pick, {
      runs: pick.runs.map((r) => (r.entity.index === 202 ? Object.assign({}, r, { undo: true }) : r)),
      joinRefused: { trail: E(202), partly: false, ground: true, why: "TOO_STEEP", shortM: 640 } });
    // Ten loose trail ends in one area (a converted Corwen save): one row with the count, and the Trails list marks the trails.
    S["Ash Flat, no tool on (runs, lifts, problems), ten loose trail ends"] = Object.assign({}, pick, {
      // the rows carry the joins C# sends (RunRow.joinTop / joinBottom): the Runs list marks them
      runs: pick.runs.map((r) => (r.entity.index === 206 ? r : Object.assign({}, r, { joinTop: r.entity.index % 2 ? E(205) : NULL, joinBottom: r.entity.index % 2 ? NULL : E(201) }))),
      problems: [{ sign: SIGN, code: 37, severity: 1, subject: E(201), subjectTop: E(205),
        name: "", count: 10, pct: -1, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" }] });
    // a long lift name on a trail's detail (the serving lift's value is one ellipsis line, the full name its tooltip)
    S["Ash Flat, no tool on (runs, lifts, problems), long lift name"] = Object.assign({}, pick, {
      lifts: pick.lifts.map((l) => (l.entity.index === 301 ? Object.assign({}, l, { name: "Village Gondola Express to the Summit Lodge" }) : l)) });
    // the Today page's snow stake with three-digit labels (imperial, 150 in: the tall scale, labels up to 300)
    S["Ash Flat (runs, lifts, problems), today stake 150 in"] = Object.assign({}, pick, { displayUnits: 23,
      resortLive: [Object.assign({}, live, { snowReport: Object.assign({}, live.snowReport, { summitDepthCm: 381, baseDepthCm: 203, summitNew24Cm: 61, baseNew24Cm: 30 }) }), live2] });
    // a running lift without riders is a band problem (code 35, detail = the feed) with its capacity on line 2 in the caution
    // tone; Meadow Quad's low span (a geometry fact, code 32) leaves the band for its row's tooltip
    S["Ash Flat, no tool on (runs, lifts, problems), r122 no riders problem"] = Object.assign(liftWhy({ feed: 3 }, {}, {}), {
      lifts: [lifts[0], Object.assign({}, lifts[1], { state: 0, powered: true, status: 0, billedReduced: false }), lifts[2]],
      problems: [
        { sign: SIGN, code: 35, severity: 2, subject: E(301), subjectTop: E(311), name: "Meadow Quad", count: -1, pct: -1, factor: "", more: 0, detail: 3, ifFixed: -1, buildItem: "" },
        { sign: SIGN, code: 32, severity: 1, subject: E(990), subjectTop: NULL, name: "Meadow Quad", count: 4, pct: 0, factor: "", more: 5, detail: 21, ifFixed: -1, buildItem: "" },
      ].concat(problems.filter((p) => p.code !== 5)) });
    // r122 item 1 (the 21:44 shot): Meadow Quad closed for the night, Lift 2 without power, Lift 3 unfinished, rides today. The status
    // line reads "Closed for the night · opens 09:00", never Open; Today's Lifts "Closed for the night · 1 stopped"; the tile 0 / 3.
    S["Ash Flat, no tool on (runs, lifts, problems), r122 night closed, a lift without power"] = Object.assign(
      liftWhy({ service: 2, closedWhy: 7, chair: 0, skiing: 0, line: 0, held: 0, way: 0 }, { closed: false, service: 0, chair: 0, skiing: 0 }, {}), {
        lifts: [Object.assign({}, lifts[0], { lastRideMin: 1260 }), lifts[1], lifts[2]],
        resorts: pick.resorts.map((r, i) => (i ? r : Object.assign({}, r, { capacityPerHour: -1 }))),   // no lift runs: the total reads the dash
        resortLive: [Object.assign({}, live, { liftsClosed: 2 }), live2],
        skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { verticalM: 2483000 / 3.4 }), dayEmpty(SIGN2)] } });
    // the same night at 06:30 before any ride: "Opens 09:00" on the row, Today's clock row "Lifts open 09:00"
    S["Ash Flat, no tool on (runs, lifts, problems), r122 night before the first chair"] = Object.assign({},
      S["Ash Flat, no tool on (runs, lifts, problems), r122 night closed, a lift without power"], { skiDay: { ready: true, areas: [dayEmpty(SIGN), dayEmpty(SIGN2)] } });
    // A winter night with every trail shut (a December night on Corwen, measured in game): no trail counts open, so the score sets its
    // summer flag; seasonHint 4 (waiting for snow), out of hours. A picked trail reads "Closed for the night", never its snow line
    // (hubRules.trailsNightClosed)
    S["Ash Flat, no tool on (runs, lifts, problems), winter night, every trail shut"] = Object.assign({},
      S["Ash Flat, no tool on (runs, lifts, problems), r122 night closed, a lift without power"], {
        resortLive: [Object.assign({}, live, { outOfHours: true, summer: true, seasonHint: 4, lodgeSeason: 5, runsOpen: 0, liftsClosed: 3 }), live2],
        runLive: runLive.map((r) => Object.assign({}, r, { openState: r.openState === -1 ? -1 : 0, openFactor: 0, snowPct: 100, snowGap: 0, snowEstimated: false })) });
    S["Ash Flat, no tool on (runs, lifts, problems), lift closing control"] = liftWhy({ service: 1, closedWhy: 5, opensMin: 780 }, { service: 2, closedWhy: 4 }, {});
    // R279 the evening of an area with lit and unlit trails: the unlit ones and the lift that serves only them are closed, the rest runs
    S["Ash Flat, no tool on (runs, lifts, problems), after sunset, some trails lit"] = Object.assign(liftWhy({ service: 2, closedWhy: 8, chair: 0, skiing: 0 }, {}, {}),
      { resortLive: [Object.assign({}, live, { dark: true, liftsClosed: 2 }), live2] });
    // T354e storm hold: the lift reads Closed: storm, and the ledger has the stop and the end of the storm.
    S["Ash Flat, no tool on (runs, lifts, problems), lift closed storm"] = Object.assign(liftWhy({ service: 2, closedWhy: 6, chair: 0, skiing: 0 }, {}, {}),
      { resortLive: [Object.assign({}, live, { liftsClosed: 1 }), live2] });   // r15: the Lifts tile reads 1 / 3, the row says Storm
    S["Ash Flat (runs, lifts, problems), hazards storm"] = ashWith(hazardDay([
      { kind: 17, minute: 840, count: 0, subject: E(301), name: cn("Meadow Quad") },
      { kind: 16, minute: 760, count: 0, subject: E(301), name: cn("Meadow Quad") },
    ]), { hazardsOn: true, dangerLevel: 1, dangerCause: 1, patrolCoveragePct: 58, liftsClosed: 1 });
    // r15 (slot 9 note): a storm hold and a debris close in the Lifts list and the Today card: the rows say Storm and Debris, Today says
    // "All closed" (Lift 3 is unfinished: it does not count), the Lifts tile 0 / 3 with "Closed now: 2".
    S["Ash Flat (runs, lifts, problems), hazards lifts closed"] = Object.assign(ashWith(Object.assign({ runLive: hazardRuns({ 201: { hazard: 2, hazardLevel: 3 } }) }, hazardDay([
      { kind: 16, minute: 760, count: 0, subject: E(301), name: cn("Meadow Quad") },
    ])), { hazardsOn: true, dangerLevel: 3, dangerCause: 1, patrolCoveragePct: 58, liftsClosed: 2, runsClosed: 1 }),
      { lifts: [lifts[0], Object.assign({}, lifts[1], { state: 0, powered: true, status: 0, billedReduced: false }), Object.assign({}, lifts[2], { status: 4 })],
        liftRiders: Object.assign({}, liftRiders, { lifts: [Object.assign({}, liftRiders.lifts[0], { service: 2, closedWhy: 6, chair: 0, skiing: 0 }),
          Object.assign({}, liftRiders.lifts[1], { service: 2, closedWhy: 4, closed: false, chair: 0, skiing: 0 }), liftRiders.lifts[2]] }) });
    // r23/hub (contract 92): a daytime slide over the area's road. The Guests state line reads "Cut off" with the street (or without one),
    // the Today card has the road debris (two streets), the injury line and its fact tip; the next scenario has the cleared road (one
    // street and one gone street) and the evening sweep (4 of 5 trails swept; r70: its tooltip names 2 patrollers called in from home).
    const ROAD = E(960);
    const cutOffDay = hazardDay([
      { kind: 18, minute: 662, count: 2, total: 0, subject: ROAD, name: cn("Maple Road") },
      { kind: 13, minute: 661, count: 2, total: 0, subject: E(203), name: cn("North Face") },
      { kind: 12, minute: 601, count: 0, total: 0, subject: E(202), name: cn("Trail 2") },
    ]);
    const cutOffLive = { hazardsOn: true, dangerLevel: 3, dangerCause: 1, patrolCoveragePct: 58, skiDaysState: 8, cutOffRoad: "Maple Road" };
    // An avalanche outside the ski areas: buildings of a district destroyed, one of a street damaged
    S["Ash Flat (runs, lifts, problems), map slide"] = ashWith(hazardDay([
      { kind: 24, minute: 702, count: 2, total: 1, subject: E(961), name: cn("River District") },
      { kind: 18, minute: 701, count: 1, total: 0, subject: ROAD, name: cn("Maple Road") },
      { kind: 24, minute: 412, count: 0, total: 1, subject: ROAD, name: cn("Maple Road") },
    ]), { hazardsOn: true, dangerLevel: 3, dangerCause: 1, patrolCoveragePct: 58 });
    S["Ash Flat (runs, lifts, problems), cut off"] = ashWith(cutOffDay, cutOffLive);
    S["Ash Flat (runs, lifts, problems), cut off no road"] = ashWith(cutOffDay, Object.assign({}, cutOffLive, { cutOffRoad: "" }));
    S["Ash Flat (runs, lifts, problems), road cleared"] = ashWith(hazardDay([
      { kind: 20, minute: 1150, count: 4, total: 5, extra: 2, subject: SIGN, name: cn("Ash Flat") },
      { kind: 19, minute: 1012, count: 1, total: 0, subject: ROAD, name: cn("Maple Road") },
      { kind: 18, minute: 662, count: 1, total: 0, subject: NULL, name: cn("Ash Flat") },
    ], 2), { hazardsOn: true, dangerLevel: 2, dangerCause: 1, patrolCoveragePct: 58 });

    // 1.1 T355c (contract 90): terrain parks. Ash Flat Meadow is an M park (9 features, 7 standing: the halfpipe and one more wait for
    // snow), Trail 2 an S park; the Attraction row reads 16 (best M 12 + 4 for the other). The picked trail shows the park rows; the trail
    // tool in park mode shows the palette (Medium kicker picked); the trail map shows the oval badges and the legend item.
    const parkRuns = runs.map((r) => Object.assign({}, r, r.entity.index === 201 ? { park: true, parkSize: 2, parkFeatures: 9, parkStanding: 7, parkUpkeep: 520 }
      : r.entity.index === 202 ? { park: true, parkSize: 1, parkFeatures: 4, parkStanding: 4, parkUpkeep: 180 } : {}));
    const parkLive = { parkValue: 16, parksCounted: 2, parkLiftValue: 0 };
    S["Ash Flat (runs, lifts, problems), terrain parks"] = ashWith({ runs: parkRuns }, parkLive);
    S["Ash Flat, no tool on (runs, lifts, problems), terrain parks"] = Object.assign({}, pick, { runs: parkRuns,
      resortLive: [Object.assign({}, pick.resortLive[0], parkLive), pick.resortLive[1]] });
    S["Ash Flat (runs, lifts, problems), park mode"] = ashWith({ runs: parkRuns, build: buildItems({ active: "runGroomed", built: ["school"] }),
      drawRun: { active: true, bowl: false, groomed: true, guns: false, lights: false, park: true, parkPick: 1, signs: true, parkTrail: NULL, parkTrailName: "", pending: false, pendingBlock: "", catTrack: false, skiWay: false, evenSlope: false, smoothRolls: false, trackGuns: true, snap: true, gunTrails: 0, drawn: 0, gunsHa: -1, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" } }, parkLive);
    const parkMap = Object.assign({}, trailMapOpen, { trails: trailMapOpen.trails.map((t) => Object.assign({}, t,
      { park: t.entity.index === 201 ? 2 : t.entity.index === 202 ? 1 : 0 })) });
    S["Trail map open, Ash Flat (runs, lifts, problems), terrain parks"] = ashWith({ runs: parkRuns, trailMap: parkMap }, parkLive);
    // r15 batch 7: the Plan with the park badges while the last Panorama build found a back side (contract 91 panoBack: the "Back side" chip)
    S["Trail map open, Ash Flat (runs, lifts, problems), terrain parks, back side"] = ashWith({ runs: parkRuns, trailMap: Object.assign({}, parkMap, { panoBack: true }) }, parkLive);
    // critique v1 M6: Trail 2's park with no lift serving the trail (the "Not counted" line); M4: Trail 2's park off, its 4 features kept
    const parkPick = (patch) => Object.assign({}, pick, { runs: parkRuns.map((r) => (r.entity.index === 202 ? Object.assign({}, r, patch) : r)),
      resortLive: [Object.assign({}, pick.resortLive[0], { parkValue: 12, parksCounted: 1, parkLiftValue: 4 }), pick.resortLive[1]] });
    S["Ash Flat, no tool on (runs, lifts, problems), terrain park unserved"] = parkPick({ served: false, servedBy: E(0) });
    S["Ash Flat, no tool on (runs, lifts, problems), terrain park off, kept"] = parkPick({ park: false, parkStanding: 0, parkUpkeep: 0 });

    // r25 hubbuild (contract 93): the build dock of each tool. The tool is on, so the build half opens on its family with the dock; the
    // status line carries the key hints (keyHints: the player's own keys). The park mode opens from the picked trail's bar.
    const dr = (o) => Object.assign({ active: true, bowl: false, groomed: true, guns: true, lights: false, park: false, parkPick: 0, signs: true,
      parkTrail: NULL, parkTrailName: "", pending: false, pendingBlock: "", catTrack: false, skiWay: false, evenSlope: false, smoothRolls: false, trackGuns: true, snap: true, gunTrails: 0, drawn: 0, gunsHa: -1, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" }, o);
    const onTile = (id) => buildItems({ active: id, built: ["school"] });
    S["r25 dock: trail"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({}) });
    S["r410 dock: trail kept to blue"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ target: 2 }) });
    S["r410 dock: trail kept to blue, European"] = ashWith({ gradeScheme: 1, build: onTile("runGroomed"), drawRun: dr({ target: 2 }) });
    S["r410 dock: natural trail"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ groomed: false, guns: false }) });
    S["r25 dock: bowl"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ bowl: true, groomed: false, guns: false }) });
    // a bowl opened with its card's Edit: its name and Delete stand over the Shape row
    S["r25 dock: bowl edited"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ bowl: true, groomed: false, guns: false, picked: E(201), pickedName: "Upper Ptarmigan Ridge Traverse", pickedKind: 4, pickedRefund: 18400 }) });
    // contract 99: a drawn trail waits for Create: Create and Cancel take the Mode cell's place; a blocked Create is off with its reason
    S["r25 dock: trail, pending"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ pending: true, direct: false }) });
    S["r25 dock: trails, pending, snow guns on some"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ pending: true, direct: false, gunTrails: 2, drawn: 3, gunsHa: 14.2, feedHa: 12, feedC: -4 }) });
    S["r25 dock: trail, pending, too short"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ pending: true, direct: false, pendingBlock: "REFUSE_SHORT" }) });
    S["r25 dock: trail, pending, no money"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ pending: true, direct: false, pendingBlock: "REFUSE_MONEY" }) });
    S["r25 dock: trail, pending, outside the city"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ pending: true, direct: false, pendingBlock: "REFUSE_LAND" }) });
    S["r25 dock: trail picked"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ picked: E(201), pickedName: "Ash Flat Meadow", pickedKind: 1, pickedRefund: 18400, op: 1 }) });
    // contract 175: the picked trail's regrade: the offer, the plan that waits for Build (and one the city cannot pay), and an offer that is off
    const regradePick = { picked: E(201), pickedName: "Upper Ptarmigan Ridge Traverse", pickedKind: 1, pickedRefund: 18400, regradeTo: 2, regrade: 2 };
    const regradePlan = Object.assign({}, regradePick, { regrade: 4, regradeEarth: 128400, regradeDepth: 11.8, regradeCost: 128400 });
    S["r410 dock: regrade offer"] = ashWith({ build: onTile("runGroomed"), drawRun: dr(regradePick) });
    S["r410 dock: regrade plan"] = ashWith({ build: onTile("runGroomed"), drawRun: dr(regradePlan) });
    S["r410 dock: regrade plan, no money"] = ashWith({ build: onTile("runGroomed"), drawRun: dr(Object.assign({}, regradePlan, { regradeWhy: "MONEY" })) });
    S["r410 dock: regrade too deep"] = ashWith({ build: onTile("runGroomed"), drawRun: dr(Object.assign({}, regradePick, { regrade: 3, regradeWhy: "DEEP", regradeDepth: 17.6 })) });
    S["r410 dock: regrade too steep"] = ashWith({ build: onTile("runGroomed"), drawRun: dr(Object.assign({}, regradePick, { regrade: 3, regradeWhy: "ENDS" })) });
    S["r25 dock: park on a trail"] = ashWith({ runs: parkRuns, build: onTile("runGroomed"),
      drawRun: dr({ park: true, parkPick: 2, parkTrail: E(201), parkTrailName: "Ash Flat Meadow" }) }, parkLive);
    // Cat track is a mode of the trail tool (one width, the Ski way check, pieces graded on Create)
    S["r25 dock: cat track"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ catTrack: true }) });
    S["r25 dock: cat track, ski way"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ catTrack: true, skiWay: true, evenSlope: true }) });
    S["r25 dock: cat track, pending"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({ catTrack: true, pending: true, direct: false }) });
    S["r25 dock: trees"] = ashWith({ build: buildItems({ built: ["school"] }), glade: Object.assign({}, glade, { active: true }) });
    S["r25 dock: planner"] = ashWith({ build: buildItems({ built: ["school"] }), quickRuns: quickPreview });
    S["r25 dock: lift tool, towers"] = ashWith({ build: onTile("liftGondola"), liftLine: { available: true, active: true, state: "Edit", type: "gondola", midStation: "", typeFree: true } });
    S["r25 dock: lift tool, base station"] = ashWith({ build: onTile("lift"), liftLine: { available: true, active: true, state: "PickBase", type: "fixedGrip", midStation: "", typeFree: true } });
    S["r25 dock: vanilla lodge"] = ashWith({ build: onTile("lodgeMid") });
    S["r25 dock: vanilla school"] = ashWith({ build: buildItems({ active: "school" }) });
    S["r25 dock: fence"] = ashWith({ build: onTile("safetyFence") });
    // the rope line: the fence tile's other kind (the dock's Type row)
    S["r25 dock: rope line"] = ashWith({ build: onTile("ropeLine") });
    // r111 (playtest P10): the tram base station (the shot's case: Type row, then power and terrain as one fact line, no fold)
    S["r25 dock: tram base station"] = ashWith({ build: onTile("baseStationTram") });
    // r111 (playtest P16): long trail names beside the row toggles (the name keeps its room at text scale 1 and 1.25)
    const longNames = { 201: { name: "Lower Whistle Stop", number: 6 }, 202: { name: "Upper Ptarmigan Ridge Traverse", customName: true, number: 12 },
      203: { name: "Widowmaker Couloir Chutes", number: 14 } };
    S["Ash Flat (runs, lifts, problems), long trail names"] = ashWith({ runs: runs.map((r) => Object.assign({}, r, longNames[r.entity.index] || {})) });
    // r30 buildings (contract 95): an area with no building (Resort 2), the Not linked view (a merged building and a patrol hut in no area),
    // and no building anywhere. r31: all three start with the main scenario's name, so the layout check runs them (r30 had renamed the first
    // two to keep the cut texts they found outside the Buildings view out of the check; r31 fixed those texts).
    S["Ash Flat (runs, lifts, problems), Resort 2 picked (no building)"] = ashWith({ selectedResort: SIGN2 });
    // r32: the trail map open over the hub: the header's map button is lit (trailMap.open).
    S["Ash Flat (runs, lifts, problems), trail map open"] = ashWith({ trailMap: trailMapOpen });
    S["Ash Flat (runs, lifts, problems), Not linked picked"] = ashWith({ selectedResort: NULL });
    S["Ash Flat (runs, lifts, problems), buildings none"] = ashWith({ buildings: [] });
    // r26 hubtext: the fence tile with a price per km (the sample price is invented; the shipped fence is free)
    S["r26 dock: fence, priced"] = ashWith({ build: buildItems({ active: "safetyFence", built: ["school"], fencePriced: true }) });
    // r25 + r24: the Safety family's ONE snow shed tile; the 24 m shed running shows the dock's Width row (8 / 16 / 24 m)
    S["r25 dock: snow shed 24 m"] = ashWith({ build: onTile("snowShed24") });
    // r114 (contract 100): the Signs dock: the object tool places a black diamond (North American), a red piste disc (European). No signs offered (the prefabs missing): no Signs tile in Safety.
    S["r114 dock: signs, North American"] = ashWith({ signTool: signTool(SIGNS_NA, "naBlack") });
    S["r114 dock: signs, European"] = ashWith({ gradeScheme: 1, signTool: signTool(SIGNS_EU, "euRed") });
    S["r114: signs not offered"] = ashWith({ signTool: signTool([]) });
    // r28 families (DECISIONS 820): the ONE Lifts family's Type row. A gondola top station (a vanilla tool: the row is free), the lift tool
    // opened by its key before the first station (no lit tile: no chip lit, the row free), the same tool with a line drawn from a detachable
    // base (C# sends liftLine.type, so the Detachable chip is lit; its base is a standing station, so the others are locked), and the trail tool in its bowl mode (the Trail
    // tile is the dock's tile: no Bowl tile). A sign locked by the progression (the area list's New ski area row shows the lock).
    S["r28 dock: gondola top station"] = ashWith({ build: onTile("topStationGondola") });
    S["Dock: gondola base station, mid station to the left"] = ashWith({ build: onTile("baseStationGondola"), liftLine: { available: true, active: false, state: "PickBase", type: "", midStation: "left" } });
    S["r28 dock: lift tool by its key, no type yet"] = ashWith({ build: buildItems({ built: ["school"] }), liftLine: { available: true, active: true, state: "PickBase", type: "", midStation: "", typeFree: true } });
    S["r28 dock: lift tool by its key, line drawn"] = ashWith({ build: buildItems({ built: ["school"] }), liftLine: { available: true, active: true, state: "Edit", type: "detachable", midStation: "", typeFree: false } });
    S["r28: sign locked"] = ashWith({ build: buildItems({ built: ["school"], locked: ["sign"] }) });
    // contract 113: two sheds and a pump house (short of a groomer and a pump), both kinds switched off, the season a city from an older
    // version gets without them (the notice), and an area without either
    const opsRows = (o) => { const off = o.state === 2, at = buildings.findIndex((r) => r.sign !== SIGN); return buildings.slice(0, at).concat([
      bRow(SIGN, E(446), 5, "groomingShed", Object.assign({ number: 1, units: 3, monthly: off ? 300 : 3000 }, o)),
      bRow(SIGN, E(447), 5, "groomingShed", Object.assign({ number: 2, units: 1, monthly: off ? 150 : 1500 }, o)),
      bRow(SIGN, E(448), 6, "pumpHouse", Object.assign({ units: 2, monthly: off ? 250 : 2500 }, o)),
    ], buildings.slice(at)); };
    const opsArea = { sign: SIGN, sheds: 2, shedsOff: 0, groomers: 4, groomCanHa: 24, groomHa: 21.4, trails: 3, missed: 2, pumpHouses: 1, pumpHousesOff: 0, pumps: 2,
      pumpCanHa: 15, pumpWantHa: 27.4, pumpHa: 15, pumpEachHa: 7.5, airC: -6, order: [E(205), E(201), E(202), E(204)], guestLossPct: 8, costing: [E(202), E(201)], gunsCost: -1, canBuyGuns: false, gunless: [], gunlessClosed: 0, gunsSome: true,
      gunsHa: 0, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" };
    const opsLive = (by) => runLive.map((l) => Object.assign({}, l, by[l.entity.index] || {}));
    const opsShort = opsLive({ 201: { gunWhy: 1, gunPct: 62, groomWhy: 4, groomPct: 45 }, 202: { gunWhy: 7, gunPlace: 1, groomWhy: 3, groomPct: 0 }, 204: { gunWhy: 7, gunPlace: 2 }, 205: { gunWhy: 1, gunPct: 100 } });
    S["Ash Flat (runs, lifts, problems), shed and pump house"] = ashWith({ buildings: opsRows({}), runLive: opsShort, operations: Object.assign({}, operations, { areas: [opsArea] }) });
    S["Ash Flat (runs, lifts, problems), shed and pump house, European grading, imperial, °F"] = ashWith({ buildings: opsRows({}), runLive: opsShort, displayUnits: 23, gradeScheme: 1,
      operations: Object.assign({}, operations, { canBuyGroomer: false, canBuyPump: false, areas: [opsArea] }) });
    S["Ash Flat (runs, lifts, problems), shed and pump house, off"] = ashWith({ buildings: opsRows({ state: 2 }),
      runLive: opsLive({ 201: { gunWhy: 9, gunPct: 0, groomWhy: 2, groomPct: 0 }, 202: { gunWhy: 9, groomWhy: 2, groomPct: 0 }, 204: { gunWhy: 9 }, 205: { gunWhy: 9 } }),
      operations: Object.assign({}, operations, { areas: [Object.assign({}, opsArea, { sheds: 0, shedsOff: 2, groomers: 0, groomCanHa: 0, groomHa: 0, trails: 0, missed: 5, pumpHouses: 0, pumpHousesOff: 1, pumps: 0, pumpCanHa: 0, pumpHa: 0, pumpEachHa: 0, airC: 0, guestLossPct: 21, costing: [E(202), E(201), E(204), E(203), E(205)] })] }) });
    S["Ash Flat (runs, lifts, problems), shed and pump house, season without them"] = ashWith({ buildings: opsRows({}),
      operations: Object.assign({}, operations, { needed: false, notice: true, areas: [Object.assign({}, opsArea, { groomHa: 0, missed: 0, pumpHa: 0, pumpWantHa: 0, pumpEachHa: 0, airC: 0, guestLossPct: 0, costing: [] })] }) });
    S["Ash Flat (runs, lifts, problems), shed and pump house, summer"] = ashWith({ buildings: opsRows({ state: 1, monthly: 150 }),
      runLive: opsLive({ 201: { gunWhy: 4, gunPct: 0 }, 202: { gunWhy: 4 }, 204: { gunWhy: 4 } }),
      operations: Object.assign({}, operations, { open: false, gunSeason: false, areas: [Object.assign({}, opsArea, { sheds: 0, groomers: 0, groomCanHa: 0, groomHa: 0, trails: 0, missed: 0, pumpHouses: 0, pumps: 0, pumpCanHa: 0, pumpHa: 0, pumpWantHa: 0, pumpEachHa: 3, airC: 14,
        guestLossPct: 0, costing: [] })] }) });
    // Avalanche cannons: one that covers two trails, one that reaches no start zone, one switched off, one too low, one whose trails another one covers; and the
    // same in an area whose patrol building is off
    const cannonRows = (noPatrol) => { const at = buildings.findIndex((r) => r.sign !== SIGN);
      return buildings.slice(0, at).map((r) => (noPatrol && r.kind === 2 ? Object.assign({}, r, { state: 2 }) : r)).concat(
        [[2, 0, 0], [0, 0, 1], [1, 2, 0], [0, 0, 2], [0, 0, 4]].map(([units, state, idle], i) => bRow(SIGN, E(8451 + i), 7, "avalancheCannon",
          noPatrol && units > 0 ? { number: i + 1, units: 0, state, idle: 3 } : { number: i + 1, units, state, idle })), buildings.slice(at)); };
    S["Ash Flat (runs, lifts, problems), avalanche cannons"] = ashWith({ buildings: cannonRows(false) });
    S["Ash Flat (runs, lifts, problems), avalanche cannons without a patrol"] = ashWith({ buildings: cannonRows(true) });
    // Ski Bus Stops (busStops): one bus, four buses with one at the stop, full buses with people left behind, one whose buses are not known; and one per
    // reason why no bus runs (4: the longest), the first of them closed for the summer without a known month
    // trip/spot: BUS_TRIP (0 leaves, 1 with guests, 2 in town, 3 up, 4 at the hill, 5 down). A row without its own trips gets the lead bus from its next* fields.
    const trip = (state, min, day, free, aboard, stuck) => ({ state, min, day, free, aboard, stuck: !!stuck });
    const spot = (at, buses, aboard, stuck) => ({ at, buses, aboard, stuck: !!stuck });
    const busRow = (stop, o) => {
      const r = Object.assign({ stop, buses: 1, maxBuses: 4, seats: 80, buyPrice: 45000, sellPrice: 22500, canBuy: true, canSell: false, nextMin: 555, nextDay: 0, lastMin: 1080,
        onBoard: 31, allSeats: 80, brought: 118, left: -1, stopMonthly: 2000, busesMonthly: 3300, oneBusMonthly: 3300, why: 0, stuck: -1, slowHome: -1, openMonth: -1, home: NULL, kept: -1, routeStops: -1, rideMin: 95, free: 49, cars: -1, spaces: -1,
        station: false, dropOff: false, fromStops: -1, dayTrips: 2, nowMin: 530, homeName: "", trips: null, spots: null, choices: [] }, o);
      r.choices = r.choices.map((c) => Object.assign({ name: "" }, c));
      const shown = !r.dropOff && r.seats >= 0 && (r.why === 0 || r.why === 9);
      if (!r.trips) r.trips = !shown ? [] : r.nextDay === 4 ? [trip(1, -1, 4, r.seats, 0)] : r.nextMin >= 0 ? [trip(0, r.nextMin, r.nextDay, Math.max(0, r.free), 0, r.stuck > 0)] : [];
      if (!r.spots) r.spots = shown && r.trips.length > 0 ? [spot(2, 1, r.onBoard, r.stuck > 0)] : [];
      return r;
    };
    const noBus = (stop, why, o) => busRow(stop, Object.assign({ nextMin: -1, free: -1, lastMin: -1, onBoard: -1, allSeats: -1, brought: -1, dayTrips: -1, why }, o));
    const withStops = (rows) => { const own = buildings.filter((r) => r.building.index !== 445), at = own.findIndex((r) => r.sign !== SIGN);
      return own.slice(0, at).concat(rows.map((o, i) => bRow(SIGN, E(8501 + i), 3, "busDepot", Object.assign({ number: i + 1 }, o))), own.slice(at)); };
    const fourBuses = { buses: 4, canBuy: false, canSell: true, nextDay: 2, lastMin: 15, onBoard: 212, allSeats: 320, brought: 1284, busesMonthly: 13200 };
    S["Ash Flat (runs, lifts, problems), ski bus stops"] = ashWith({ buildings: withStops([{}, {}, { name: "Schlossplatz" }, {}]),
      busStops: [busRow(E(8501)), busRow(E(8502), fourBuses), busRow(E(8503), { nextMin: 390, nextDay: 1, onBoard: 80, brought: 160, left: 57 })] });
    // A long list of stops: an open one stands at every height of the page, and its card is never cut
    S["Ash Flat (runs, lifts, problems), many ski bus stops"] = ashWith({ buildings: withStops(Array.from({ length: 12 }, () => ({}))),
      busStops: Array.from({ length: 12 }, (_, i) => busRow(E(8501 + i), i % 3 === 0 ? fourBuses : i % 3 === 1 ? { left: 57, onBoard: 80, brought: 160 } : {})) });
    // Routes: a home with two other stops, one that shares its bus and keeps two of its own, one with its own bus and a choice of each kind
    const shares = { home: E(8501), buses: -1, maxBuses: -1, canBuy: false, onBoard: -1, allSeats: -1, busesMonthly: 0, dayTrips: -1, kept: 2 };
    S["Ash Flat (runs, lifts, problems), ski bus routes"] = ashWith({ buildings: withStops([{}, { name: "Schlossplatz" }, {}, { name: "Old Town Station" }]),
      busStops: [busRow(E(8501), { routeStops: 2, rideMin: 125 }), busRow(E(8502), Object.assign({}, shares, { choices: [{ home: E(8501), addMin: 15, can: 0 }, { home: E(8504), addMin: 40, can: 0 }] })),
        busRow(E(8503), Object.assign({}, shares, { kept: -1, rideMin: 45 })), busRow(E(8504), { station: true, cars: 14, spaces: 0, choices: [{ home: E(8501), addMin: 40, can: 0 }, { home: E(8505), addMin: -1, can: 1 }, { home: E(8506), addMin: 10, can: 2 }, { home: E(8507), addMin: 180, can: 3 }] })] });
    S["Ash Flat (runs, lifts, problems), ski bus stops, imperial, no money"] = ashWith({ displayUnits: 23, buildings: withStops([{}, {}, {}]),
      busStops: [busRow(E(8501), { canBuy: false }), busRow(E(8502), Object.assign({}, fourBuses, { nextDay: 1 })), busRow(E(8503), { nextMin: 390, nextDay: 1, onBoard: 80, brought: 160, left: 57, canBuy: false })] });
    S["Ash Flat (runs, lifts, problems), ski bus stops without a bus"] = ashWith({ buildings: withStops([{ state: 1 }, {}, {}, {}, {}, { state: 1 }, {}, {}]),
      busStops: [noBus(E(8501), 5)].concat([1, 2, 3, 4, 5, 6, 7].map((why, i) => noBus(E(8502 + i), why, why === 5 ? { openMonth: 10 } : why === 6 ? { lastMin: 780, onBoard: 12, allSeats: 80, brought: 64 } : {}))) });
    // A traffic jam: the only bus is late, one of three, the day's first run is lost; and the building card of each
    S["Ash Flat (runs, lifts, problems), ski bus in a traffic jam"] = ashWith({ buildings: withStops([{}, {}, {}, {}]),
      busStops: [busRow(E(8504), { slowHome: 11, brought: 21 }), busRow(E(8501), { stuck: 1 }), busRow(E(8502), { buses: 3, canSell: true, stuck: 1, allSeats: 240 }), busRow(E(8503), { why: 9, stuck: 1, dayTrips: -1, nextMin: 470, nextDay: 1, lastMin: -1, onBoard: 0, brought: 0 })] });
    // Drop-offs at the hill: a bus home at 16:10, no run home planned, no stop that sends buses, a closed ski area; and their building cards
    const dropOff = (stop, o) => busRow(stop, Object.assign({ buses: -1, maxBuses: -1, buyPrice: -1, sellPrice: -1, canBuy: false, nextMin: 970, nowMin: 850, dayTrips: -1, onBoard: -1, allSeats: -1, brought: -1, stopMonthly: 6000, busesMonthly: -1, oneBusMonthly: -1,
      rideMin: -1, free: 42, dropOff: true, fromStops: 3 }, o));
    const dark = { nextMin: -1, free: -1, lastMin: -1 };
    S["Ash Flat (runs, lifts, problems), ski bus drop-offs"] = ashWith({ buildings: withStops([{}].concat([0, 1, 2, 3].map(() => ({ item: "busStation" })))),
      busStops: [busRow(E(8501)), dropOff(E(8502)), dropOff(E(8503), { nextMin: -1, nextDay: 4, free: -1, fromStops: 1 }), dropOff(E(8504), Object.assign({ why: 8, fromStops: -1 }, dark)), dropOff(E(8505), Object.assign({ why: 5, openMonth: 10 }, dark))] });
    // The same row on the building card and in the hub, one pair of scenarios for each thing the board or the picture can say. [name, kind, the row, the star need]
    const busStates = [
      ["one bus", "busDepot", busRow(E(8501), { brought: 31, trips: [trip(0, 555, 0, 49, 0)], spots: [spot(2, 1, 31)] }), [3, 61, 406, 412, 500]],
      ["on the road", "busDepot", busRow(E(8501), { buses: 2, canSell: true, onBoard: 78, allSeats: 160, nextMin: 710, free: 62, lastMin: 1380, rideMin: 210, dayTrips: 1, spaces: 0, trips: [trip(0, 710, 0, 62, 0), trip(0, 905, 0, 80, 0)], spots: [spot(2, 1, 18), spot(3, 1, 60)] }), [3, 61, 406, 412, 500]],
      ["at the hill", "busDepot", busRow(E(8501), { nextMin: 820, free: 80, onBoard: 0, trips: [trip(0, 820, 0, 80, 0)], spots: [spot(4, 1, 0)] })],
      ["away for today", "busDepot", busRow(E(8501), { buses: 3, canSell: true, nextMin: 480, nextDay: 1, free: 80, onBoard: 74, allSeats: 240, trips: [trip(0, 480, 1, 80, 0), trip(0, 510, 1, 80, 0), trip(5, -1, -1, 0, 74)], spots: [spot(4, 2, 0), spot(5, 1, 74)] })],
      ["four buses", "busDepot", busRow(E(8501), Object.assign({}, fourBuses, { free: 0, trips: [trip(0, 530, 2, 0, 0), trip(0, 640, 0, 68, 0), trip(0, 760, 0, 80, 0), trip(3, -1, -1, 0, 80)], spots: [spot(2, 1, 80), spot(3, 1, 80), spot(5, 2, 52)] }))],
      ["full, people left", "busDepot", busRow(E(8501), { nextMin: 820, free: 80, onBoard: 80, brought: 160, left: 57, dayTrips: 1, rideMin: 210, trips: [trip(0, 820, 0, 80, 0)], spots: [spot(3, 1, 80)] })],
      ["tomorrow", "busDepot", busRow(E(8501), { buses: 2, canSell: true, nextMin: 480, nextDay: 1, free: 80, lastMin: -1, onBoard: 0, allSeats: 160, trips: [trip(0, 480, 1, 80, 0), trip(0, 545, 1, 80, 0)], spots: [spot(2, 2, 0)] })],
      ["powder day", "busDepot", busRow(E(8501), { nextMin: 390, nextDay: 3, free: 12, onBoard: 68, trips: [trip(0, 390, 3, 12, 0)] })],
      ["leaves with guests", "busDepot", busRow(E(8501), { nextMin: -1, nextDay: 4, free: -1, lastMin: -1, onBoard: 0, brought: 0 })],
      ["traffic jam", "busDepot", busRow(E(8501), { buses: 2, canSell: true, stuck: 1, allSeats: 160, trips: [trip(0, 555, 0, 49, 0), trip(3, -1, -1, 0, 64, true)], spots: [spot(2, 1, 31), spot(3, 1, 64, true)] })],
      ["jam, no ride today", "busDepot", busRow(E(8501), { why: 9, stuck: 1, dayTrips: -1, nextMin: 470, nextDay: 1, lastMin: -1, onBoard: 0, brought: 0, trips: [trip(0, 470, 1, 80, 0, true)], spots: [spot(5, 1, 0, true)] })],
      ["slow way home", "busDepot", busRow(E(8501), { slowHome: 11, brought: 21 })],
      ["shares a bus", "busDepot", busRow(E(8501), Object.assign({}, shares, { home: E(8502), homeName: "Schlossplatz", choices: [{ home: E(8502), name: "Schlossplatz", addMin: 15, can: 0 }, { home: E(8504), name: "Kurfürstendamm 112", addMin: 40, can: 0 }] }))],
      ["parking, cars", "busDepot", busRow(E(8501), { station: true, cars: 14, spaces: 26, choices: [{ home: E(8504), name: "Kurfürstendamm 112", addMin: 40, can: 0 }, { home: E(8505), name: "Old Town", addMin: -1, can: 1 }] })],
      ["cannot pay", "busDepot", busRow(E(8501), { canBuy: false, maxBuses: 2 })],
      ["buses not known", "busDepot", busRow(E(8501), { buses: -1, maxBuses: -1, seats: -1, buyPrice: -1, sellPrice: -1, canBuy: false, nextMin: -1, lastMin: -1, onBoard: -1, allSeats: -1, brought: -1, rideMin: -1, free: -1, busesMonthly: -1, oneBusMonthly: -1, dayTrips: -1 })],
    ].concat([1, 2, 3, 4, 5, 6, 7, 8].map((why) => ["no bus " + why, "busDepot", noBus(E(8501), why, why === 5 ? { openMonth: 10, stopMonthly: 200, busesMonthly: 330, rideMin: -1 } : why === 6 ? { lastMin: 780, onBoard: 12, allSeats: 80, brought: 64 } : {})]), [
      ["hill, a bus home", "busStation", dropOff(E(8501)), [3, 61, 406, 412, 500]],
      ["hill, after midnight", "busStation", dropOff(E(8501), { nextMin: 90, nextDay: 1, lastMin: 90, nowMin: 1380, fromStops: 7, free: 0 })],
      ["hill, tomorrow", "busStation", dropOff(E(8501), { nextMin: 560, nextDay: 1, lastMin: -1, nowMin: 1330, free: 80, fromStops: 1 })],
      ["hill, two close together", "busStation", dropOff(E(8501), { nextMin: 1020, lastMin: 1080, nowMin: 1000 })],
      ["hill, no ride home", "busStation", dropOff(E(8501), { nextMin: -1, nextDay: 4, free: -1, fromStops: 1 })],
      ["hill, no stop", "busStation", dropOff(E(8501), Object.assign({ why: 8, fromStops: -1 }, dark))],
      ["hill, closed ski area", "busStation", dropOff(E(8501), Object.assign({ why: 5, openMonth: 10 }, dark))],
    ]);
    for (const [what, item, row, star] of busStates) {
      S["Ash Flat, building card, ski bus, " + what] = Object.assign({}, base, { buildingCard: cardOf(5, star ? [star] : [], { item, bus: [row] }) });
      S["Ash Flat (runs, lifts, problems), ski bus, " + what] = ashWith({ buildings: withStops([{ item, street: "Marktstrasse 12" }]), busStops: [row],
        resortStars: [{ sign: SIGN, stars: 3, waits: false, needs: [], months: [], specialties: [], uses: star ? [{ part: 9, need: star[2] % 100, now: star[3], goal: star[4], tooShort: 0 }] : [] }] });
    }
    // A lodge in short, on the building card and in the hub. [name, item, the facts (hub: the seat row), the parking spaces, the star need, the state]
    const lodgeStates = [
      ["normal", "lodgeMid", { seats: 200, inside: 125, skiers: 64, fullest: 171, fullestMin: 760, perMonth: 2310 }, 124, [3, 61, 302, 1, 2], 0],
      ["too full", "lodgeMid", { seats: 200, inside: 212, skiers: 76, fullest: 212, fullestMin: 752, perMonth: 2310 }, 124, [3, 61, 302, 1, 2], 0],
      ["was too full", "lodgeMid", { seats: 200, inside: 96, skiers: 12, fullest: 208, fullestMin: 752, perMonth: 2310 }, 124, null, 0],
      ["just built, no parking", "lodge", { seats: 60, inside: 0, skiers: 0, fullest: -1, fullestMin: -1, perMonth: 0 }, 0, [3, 61, 302, 1, 2], 0],
      ["no lift station near", "lodgeHut", { seats: 55, inside: 3, skiers: 0, fullest: 3, fullestMin: 650, perMonth: 20, road: false, lunchLink: false }, -1, null, 0],
      ["guests not known", "lodge", { seats: 60, inside: -1, skiers: -1, fullest: -1, fullestMin: -1, perMonth: -1 }, -1, null, 0],
      ["closed", "lodge", null, -1, null, 1],
    ];
    for (const [what, item, f, cars, star, state] of lodgeStates) {
      const near = f && f.road === false ? [[3, 64, 200]] : [], known = f && f.inside >= 0;
      S["Ash Flat, building card, lodge, " + what] = Object.assign({}, base, { buildingCard: cardOf(5, [].concat(state ? [[1, 19, state]] : [], [[0, 7, item === "lodgeMid" ? 2 : 0, 720]],
        known ? [[1, 21, f.inside, f.seats]] : [], cars >= 0 ? [[1, 22, cars]] : [], [[1, 23, 8]], known ? [[1, 62, f.skiers]] : [], known && f.fullest >= 0 ? [[1, 63, f.fullest, f.fullestMin, f.perMonth]] : [],
        [[2, 20, 4000]], cars === 0 ? [[3, 24]] : known && f.inside >= f.seats ? [[3, 25]] : [], near, star ? [star] : []), { item }) });
      S["Ash Flat (runs, lifts, problems), lodge, " + what] = ashWith({
        buildings: buildings.map((r) => r.building.index === 401 ? Object.assign({}, r, { item, state, monthly: 4000 }) : r),
        lodgeSeats: f ? [seat(SIGN, E(401), item, Object.assign({ lunchLink: true, lunches: known ? 2 * f.skiers : 0 }, f))] : [],
        lodgeParking: cars >= 0 ? lodgeParking.map((r) => r.lodge.index === 401 ? Object.assign({}, r, { carSpaces: cars }) : r) : [],
        resortStars: [{ sign: SIGN, stars: 2, waits: false, needs: [], months: [], specialties: [], uses: star ? [{ part: 3, need: star[2] % 100, now: star[3], goal: star[4], tooShort: 0 }] : [] }] });
    }
    // The Guests page. [name, the area's numbers, the months, the goal (0 = the star asks for none), the skiers of today by level, the missing level]
    const guestMonth = (month, guests) => ({ month, guests, open: 80, full: 0, fullBy: 0, good: false });
    const guestStates = [
      ["only a later star needs more guests", { guestsThisMonth: 869, guestsLastMonth: 909 }, [guestMonth(10, 640), guestMonth(11, 720), guestMonth(0, 909)], [2, 909, 250], [90, 140, 60, 22], -1],
      ["guests enough for every star", { guestsThisMonth: 869, guestsLastMonth: 909 }, [guestMonth(11, 1193), guestMonth(0, 909)], [2, 1193, 250], [90, 140, 60, 22], -1],
      ["normal day", { guestsThisMonth: 140, guestsLastMonth: 180, touristsThisMonth: 96, residentsThisMonth: 44, paidThisMonth: 104 }, [guestMonth(10, 60), guestMonth(11, 120), guestMonth(0, 180)], [2, 180, 250], [18, 30, 16, 0], 2],
      ["the star's month is there", { guestsThisMonth: 420, guestsLastMonth: 610 }, [guestMonth(11, 310), guestMonth(0, 610)], [3, 610, 500], [90, 140, 60, 22], -1],
      ["no need for the star", { guestsThisMonth: 3860, guestsLastMonth: 4120 }, [guestMonth(10, 1200), guestMonth(11, 2900), guestMonth(0, 4120)], [5, 0, 0], [900, 1400, 800, 310], -1],
      ["first month", { guestsThisMonth: 12, guestsLastMonth: -1, touristsThisMonth: 8, residentsThisMonth: 4, paidThisMonth: 9 }, [], [2, 12, 250], [3, 0, 0, 0], -1],
      ["no trail open", { guestsThisMonth: 40, guestsLastMonth: 180, skiDaysState: 3 }, [guestMonth(11, 120), guestMonth(0, 180)], [2, 180, 250], [0, 0, 0, 0], -1],
      ["full, the price is too high", { guestsThisMonth: 240, guestsLastMonth: 180, skiDaysState: 7, priceTurnedThisMonth: 6 }, [guestMonth(11, 120), guestMonth(0, 180)], [2, 240, 250], [60, 30, 12, 0], -1],
    ];
    // two thirds of them tourists, and the same months in the history
    const split = (n) => (n < 0 ? [-1, -1] : [Math.round(n * 0.66), n - Math.round(n * 0.66)]);
    for (const [what, counts, months, [stars, now, goal], levels, missingLevel] of guestStates) {
      const skiers = levels.reduce((n, x) => n + x, 0), first = counts.guestsLastMonth < 0;
      const past = historyOf(SIGN, first ? NOW_KEY : NOW_KEY - 3, first ? 1 : 4, 1);
      const guestsAt = (i) => i === past.flags.length - 1 ? counts.guestsThisMonth : (months.find((m) => m.month === (past.firstMonthKey + i) % 12) || { guests: 0 }).guests;
      for (const k of Object.keys(past)) if (Array.isArray(past[k]) && k !== "flags") past[k][past[k].length - 1] = history[0][k][history[0][k].length - 1];   // this month's money is the area's
      past.tourists = past.flags.map((_, i) => split(guestsAt(i))[0]);
      past.residents = past.flags.map((_, i) => split(guestsAt(i))[1]);
      const o = Object.assign({ touristsThisMonth: split(counts.guestsThisMonth)[0], residentsThisMonth: split(counts.guestsThisMonth)[1],
        touristsLastMonth: split(counts.guestsLastMonth)[0], residentsLastMonth: split(counts.guestsLastMonth)[1] }, counts);
      S["Ash Flat (runs, lifts, problems), guests, " + what] = ashWith({
        history: [past], city: Object.assign({}, base.city, { month: 1 }), resortLive: [Object.assign({}, live, { priceTurnedThisMonth: 0, skiDaysCap: 104, skiDaysNow: 64, skiDaysLimit: 2 }, o)],
        skiDay: { ready: true, areas: [Object.assign({}, dayAsh, { skiers, levels, missingLevel, noLevel: [0, 0, 9, 0], boarders: Math.round(skiers / 4), residents: Math.round(skiers / 3), tourists: skiers - Math.round(skiers / 3) })] },
        resortStars: [{ sign: SIGN, stars, waits: false, needs: goal ? [{ kind: 6, now, goal, done: now >= goal, tooShort: 0, months: 0, monthsNeeded: 0 }] : [], months, specialties: [], uses: [] }] });
    }
    // The picked trail's card. [name, the trail's row, its live row, the area's live row]
    const snowy = { openState: 2, openFactor: 1, snowPct: 96, snowEstimated: false, snowDepthCm: 88, gunWhy: 1, gunPct: 100, groomWhy: 0, groomPct: 100, snowGap: 0, runEnd: 1, thinM: 0, thinCount: 0, icyM: 0, hazard: 0, hazardUntilMin: -1, hazardLevel: -1, costMonth: 4600 };
    const trailStates = [
      ["open", {}, {}],
      ["patchy, three things wrong", {}, { openState: 1, snowPct: 70, snowDepthCm: 44, thinM: 120, thinCount: 2, icyM: 80, groomWhy: 4, groomPct: 70 }],
      ["closed, too little snow", {}, { openState: 0, snowPct: 34, snowDepthCm: 21, gunWhy: 8, groomWhy: 1 }],
      ["closed, a gap in the snow", {}, { openState: 0, snowPct: 72, snowDepthCm: 61, snowGap: 1, runEnd: 2 }],
      ["opens in the morning", {}, { openState: 0, snowPct: 81, snowDepthCm: 61 }],
      ["avalanche danger", { band: 3, gradePct: 42, steepestPct: 71 }, { hazard: 2, hazardLevel: 3 }],
      ["closed by the player", { closed: true }, {}],
      ["natural, no lift", { kind: 3, trailKind: 2, band: 3, gradePct: 42, steepestPct: 71, served: false, servedFactor: 0.5, servedBy: NULL, typeFactor: 0.5, gunSpacingM: -1, lightSpacingM: -1, climbM: 6 }, { gunWhy: 0, costMonth: 0 }],
      ["cat track", { kind: 4, trailKind: 3, band: 1, gradePct: 4, steepestPct: 8, dropM: 90, lengthM: 2400 }, { costMonth: 480 }],
      ["estimated", { band: -1, gradePct: -1, steepestPct: -1 }, { snowEstimated: true, snowPct: -1, snowDepthCm: -1, gunWhy: 5 }],
      ["off-season", {}, { openState: 0, snowPct: 0, snowDepthCm: 0, gunWhy: 4 }, { seasonHint: 1, summer: true, openSeason: false }],
      ["night", {}, { openState: 1, snowPct: 55, snowDepthCm: 40 }, { outOfHours: true, dark: true, unlitOpenMin: 480 }],
    ];
    for (const [what, row, l, area] of trailStates) S["Ash Flat (runs, lifts, problems), trail card, " + what] = ashWith({
      runs: runs.map((r, i) => (i === 1 ? Object.assign({}, r, { name: "Falcon Plunge", customName: true, number: 12, lengthM: 1680, dropM: 470, gradePct: 31, steepestPct: 38, signsOff: false }, row) : r)),
      runLive: runLive.map((r, i) => (i === 1 ? Object.assign({}, r, snowy, l) : r)), resortLive: [Object.assign({}, live, area || {})],
      resortStars: [{ sign: SIGN, stars: 2, waits: false, needs: [], months: [], specialties: [], uses: [{ part: 2, need: 3, now: 7, goal: 10, tooShort: 0 }] }] });
    // The picked lift's card, one scenario for each thing it can say. [name, the lift's row, its rider counts, the area's live row]
    const quad = (row, count, o) => ashWith(Object.assign({ lifts: lifts.map((l, i) => (i === 0 ? Object.assign({}, l, row) : l)),
      liftRiders: Object.assign({}, liftRiders, { open: E(301), more: Math.max(0, (count.chair || 0) + (count.line || 0) - 4), lifts: liftRiders.lifts.map((l, i) => (i === 0 ? Object.assign({}, l, { chair: 0, line: 0, held: 0, way: 0, skiing: 0, wait: 0 }, count) : l)) }),
      resortStars: [{ sign: SIGN, stars: 2, waits: false, needs: [], months: [], specialties: [], uses: [{ part: 1, need: 1, now: 2, goal: 3, tooShort: 0 }] }] }, o));
    const liftStates = [
      ["normal day", {}, { chair: 96, line: 80, skiing: 152, way: 12, wait: 2 }],
      ["long line", {}, { chair: 236, line: 320, held: 3, skiing: 152, way: 40, wait: 3 }],
      ["no trail at the top", { runsServed: 0 }, { topEnd: 3 }],
      ["closed, no trail", { runsServed: 0, capacityPerHour: -1 }, { closedWhy: 2, service: 2, topEnd: 3 }],
      ["nobody gets there", {}, { feed: 3 }],
      ["closed by the player", { capacityPerHour: -1 }, { chair: 9, skiing: 31, closed: true, service: 1, closedWhy: 1 }],
      ["storm", { capacityPerHour: -1 }, { line: 22, closedWhy: 6, wait: 4 }],
      ["night", { capacityPerHour: -1 }, { closedWhy: 7, service: 2 }],
      ["no power", { capacityPerHour: -1, powered: false, status: 1 }, {}],
      ["thousands", {}, { chair: 1236, line: 2320, skiing: 1152, way: 1040, wait: 3 }],
    ];
    for (const [what, row, count] of liftStates) S["Ash Flat (runs, lifts, problems), lift card, " + what] = quad(row, count);
    // The attraction's page, one scenario for each thing its bar and its help can say. [name, the live row, the problems of the area]
    const attract = (o, rows) => ashWith({ resortLive: [Object.assign({}, live, o), live2], problems: (rows || []).map((p) => Object.assign({ sign: SIGN, severity: 2, subject: NULL, subjectTop: NULL, name: "", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" }, p)) });
    const attractStates = [
      ["a black trail missing", { attraction: 55, attractionFull: 58, lodgePart: 30, terrain: 28.5, runsValue: 9.4, runsValueFull: 9.4, liftsValue: 21, schoolValue: 12, varietyMultiplier: 1, varietyBands: 3, bandsWhenOpen: 3, terrainSum: 50.9 }],
      ["every level open", { attraction: 81, attractionFull: 85, lodgePart: 46, terrain: 39.4, runsValue: 24, runsValueFull: 24, liftsValue: 40, terrainSum: 97 }],
      ["two levels missing", { attraction: 37, attractionFull: 40, varietyMultiplier: 1, varietyBands: 1, bandsWhenOpen: 1 }],
      ["no lodge", { attraction: 13, attractionFull: 29, lodgePart: 0, lodgesActive: 0, lodgeBest: "" }, [{ code: 1, ifFixed: 29, buildItem: "lodgeMid" }]],
      ["no green trail for the school", { attraction: 30, attractionFull: 32, schoolValue: 0, varietyMultiplier: 1, varietyBands: 6, bandsWhenOpen: 6 }, [{ code: 25 }]],
      ["terrain parks", { attraction: 132, attractionFull: 140, lodgePart: 64, terrain: 76.4, runsValue: 80, runsValueFull: 80, liftsValue: 120, parkValue: 20, parkLiftValue: 4, terrainSum: 364 }],
      ["every star", { attraction: 236, attractionFull: 236, efficiencyPct: 100, lodgePart: 84, terrain: 152, runsValue: 420, runsValueFull: 420, liftsValue: 560, parkValue: 24, terrainSum: 1444 }],
      ["lodges closed for the off-season", { attraction: 20, attractionFull: 22, lodgesOffSeason: 3, lodgePart: 2 }],
      ["after a load", { attractionHeld: true }],
      ["no tourist spending", { cityIncomeEst: 0 }],
    ];
    for (const [what, o, rows] of attractStates) S["Ash Flat (runs, lifts, problems), attraction, " + what] = attract(o, rows);
    // The skier card on the way with the ski bus: at the stop, up, home
    S["Ash Flat, skier card, waiting for the ski bus"] = Object.assign({}, base, { buildingCard: cardHidden, skierCard: skierCard({ doing: 18, placeKind: 4, place: E(8501), placeName: "Schlossplatz", rides: -1, verticalM: 0, ticket: 0, favorite: NULL, favoriteName: "" }) });
    S["Ash Flat, skier card, ski bus up"] = Object.assign({}, base, { buildingCard: cardHidden, skierCard: skierCard({ doing: 19, placeKind: 0, place: NULL, placeName: "", rides: -1, verticalM: 0, ticket: 0, favorite: NULL, favoriteName: "" }) });
    S["Ash Flat, skier card, ski bus home"] = Object.assign({}, base, { buildingCard: cardHidden, skierCard: skierCard({ doing: 20, placeKind: 0, place: NULL, placeName: "" }) });
    S["r25 dock: avalanche cannon"] = ashWith({ build: onTile("avalancheCannon") });
    S["Ash Flat (runs, lifts, problems), pump house, no snow guns"] = ashWith({ buildings: opsRows({}),
      operations: Object.assign({}, operations, { areas: [Object.assign({}, opsArea, { order: [E(204)], pumpWantHa: 0, pumpHa: 0, gunsCost: 61400, canBuyGuns: true,
        gunless: [E(201), E(202), E(205)], gunsSome: false, gunsHa: 17.6, feedHa: 15, feedC: -6 })] }) });
    S["Ash Flat (runs, lifts, problems), pump house off, two trails without snow guns"] = ashWith({ buildings: opsRows({}),
      operations: Object.assign({}, operations, { areas: [Object.assign({}, opsArea, { gunsCost: 0, canBuyGuns: true, gunless: [E(202), E(205)], gunlessClosed: 1, gunsHa: 17.6, feedC: -4, feedOff: true })] }) });
    S["Ash Flat (runs, lifts, problems), no shed, no pump house"] = ashWith({
      runLive: opsLive({ 201: { gunWhy: 8, gunPct: 0, groomWhy: 1, groomPct: 0 }, 202: { gunWhy: 8, groomWhy: 1, groomPct: 0 }, 205: { gunWhy: 8 } }),
      operations: Object.assign({}, operations, { areas: [Object.assign({}, opsArea, { sheds: 0, groomers: 0, groomCanHa: 0, groomHa: 0, trails: 0, missed: 5, pumpHouses: 0, pumps: 0, pumpCanHa: 0,
        pumpHa: 0, pumpEachHa: 0, airC: 0, guestLossPct: 25, costing: [E(202), E(201), E(204), E(203), E(205), E(206), E(207), E(208)] })] }) });
    // An unbound key has no hint (the trail tool with every key unbound: the mouse hints stay)
    S["r25 dock: trail, keys unbound"] = ashWith({ build: onTile("runGroomed"), drawRun: dr({}),
      keyHints: { trail: "", liftLine: "", build: "", glade: "", gladeDensity: "", gladeTarget: "", planner: "", slope: "", hub: "" } });
    // r33 (in-game a562bbd3): the Not linked view with one lodge on no live sign, as C# sends it: the Not linked row counts it in lodges AND
    // freeLodges (SkiResortAggregate), the Buildings view lists it once. The area list row must read 1 lodge, not 2. Starts with the main
    // scenario's name, so the layout check runs it too.
    S["Ash Flat (runs, lifts, problems), Not linked with a free lodge"] = ashWith({ selectedResort: NULL,
      resorts: resorts.map((r) => (r.kind === 1 ? Object.assign({}, r, { lodges: 1, freeLodges: 1 }) : r)),
      buildings: (() => { const at = buildings.findIndex((r) => r.sign === NULL); return buildings.slice(0, at).concat([bRow(NULL, E(462), 0, "lodge")], buildings.slice(at)); })() });
    // r33: imperial lengths (displayUnits 1): the status line's lodge reach and the Buildings too-far tooltip read yards / miles, not "800 m"
    S["Ash Flat (runs, lifts, problems), Resort 2 picked, imperial"] = ashWith({ selectedResort: SIGN2, displayUnits: 1 });
    S["Ash Flat (runs, lifts, problems), imperial"] = ashWith({ displayUnits: 1 });
    // r37 (in-game 2026-12-09): the planner's map label read 703 ft / 637 ft where the hub rows read 702 ft / 636 ft (rises 214.3 m and 194.2 m).
    // The plan rows and the sheet rows (planner closed, all built) in imperial with those rises: 703 ft and 637 ft, as the labels write them.
    const fieldRise = (rows) => rows.map((r, i) => (i === 0 ? Object.assign({}, r, { riseM: 214.3 }) : i === 1 ? Object.assign({}, r, { riseM: 194.2 }) : r));
    S["Resort Planner plan, imperial field rises, Ash Flat (runs, lifts, problems)"] = Object.assign({}, S["Resort Planner plan, Ash Flat (runs, lifts, problems)"],
      { displayUnits: 1, quickRuns: Object.assign({}, quickPlan, { planLifts: fieldRise(quickPlan.planLifts) }) });
    S["Resort Planner lifts, all built, imperial field rises, Ash Flat (runs, lifts, problems)"] = Object.assign({}, S["Resort Planner lifts, all built, Ash Flat (runs, lifts, problems)"],
      { displayUnits: 1, quickRuns: Object.assign({}, quickSheetBuilt, { sheet: Object.assign({}, quickSheetBuilt.sheet, { rows: fieldRise(quickSheetBuilt.sheet.rows) }) }) });
  }

  // seasonReport (contract 134): one row per `history` row. The newest month is February 2027, so season 2026/27 runs and the last one over is
  // 2025/26: its findings show on that season's page. "season over" is June 2027 with three findings.
  {
    const S = window.SkiScenarios;
    const first = (h) => h.seasonFirstMonth0;
    const seasonAt = (h, key) => Math.floor((key - first(h)) / 12);
    const netAt = (h, i) => h.flags[i] & 16 ? null : h.ticketIncome[i] + h.lodgeIncome[i] + h.passIncome[i] + h.lessonIncome[i]
      - h.liftCost[i] - h.runCost[i] - Math.max(0, h.buildingsCost[i]) - Math.max(0, h.wagesCost[i]);
    const guestsAt = (h, i) => h.tourists[i] + h.residents[i];
    const finding = (kind, months, month, guests, cost, worth, lift) =>
      ({ kind, monthMask: months.reduce((a, m) => a | (1 << m), 0), month, guests, cost, worth, lift: lift || NULL });
    const report = (h, over, findings, noPower = []) => {
      const last = h.firstMonthKey + h.flags.length - 1, season = seasonAt(h, last), watch = [];
      let months = 0, net = 0;
      h.flags.forEach((f, i) => {
        const key = h.firstMonthKey + i, m = ((key % 12) + 12) % 12, n = netAt(h, i);
        if (n !== null && seasonAt(h, key) === season) { months++; net += n; }
        if (seasonAt(h, key) >= season - 1 && (m >= 10 || m <= 4)) watch.push({ key, dayMin: 540, snowMin: m === 10 ? 320 : m === 4 ? 410 : 0, stormMin: m === 0 ? 60 : 0, offMin: m === 1 ? 30 : 0, rides: Math.round(guestsAt(h, i) * 9.4) });
      });
      return { sign: h.sign, season, over: over ? season : season - 1, card: over ? season : -1, months, net, findings, noPower, watch };
    };
    const two = [finding(1, [3, 4], 2, 0, 69200, 52200), finding(3, [2], -1, 0, 9000, 0, E(302))];
    for (const k of Object.keys(S)) if (S[k].history && S[k].history.length > 0) S[k].seasonReport = S[k].history.map((h, i) => report(h, false, i === 0 ? two : []));
    // Three winters: a full Christmas to February, a thin November and spring, and only upkeep and part of the wages in the closed months
    const h = historyOf(SIGN, 2027 * 12 + 5 - 35, 36, 1, {}), OPEN = { 10: 0.05, 11: 0.8, 0: 1, 1: 0.95, 2: 0.1, 3: 0.04, 4: 0.01 };
    const guestRows = ["tourists", "residents", "skiDays", "ticketsPaid", "ticketIncome", "lodgeIncome", "lessonIncome"];
    h.flags.forEach((_, i) => {
      const m = (h.firstMonthKey + i) % 12, open = OPEN[m] || 0;
      for (const k of guestRows) h[k][i] = Math.round(h[k][i] * open / Math.max(0.3, WINTER[m]) * (k === "skiDays" ? 0.9 : 1));
      h.runCost[i] = open > 0 ? 29400 : 0; h.liftCost[i] = open > 0 ? 5500 : 0;
      if (!open) h.wagesCost[i] = Math.round(h.wagesCost[i] / 4);
      h.snowPct[i] = open > 0.5 ? 95 : open > 0 ? 40 : 0; h.snowDepthCm[i] = open > 0.5 ? 110 : open > 0 ? 25 : 0;
    });
    const of = (rows, months) => rows.reduce((a, k) => a + months.reduce((b, m) => b + h[k][h.flags.length - 12 + ((m + 6) % 12)], 0), 0);
    const guestsIn = (months) => of(["tourists", "residents"], months), costIn = (months) => of(["liftCost", "runCost", "buildingsCost", "wagesCost"], months);
    const spring = [2, 3, 4], lossIn = (months) => Math.round((costIn(months) - of(["ticketIncome", "lodgeIncome", "lessonIncome"], months)) * 0.8 / 100) * 100;
    S["Ash Flat, closed for the summer, season report"] = Object.assign({}, S["Ash Flat, closed for the summer"], { hiddenHints: [{ sign: SIGN, ids: ["seasoncard"], until: [24400], counts: [-1] }], history: [h, S["Ash Flat, closed for the summer"].history[1]],
      city: Object.assign({}, city, { month: 5 }),
      resortLive: S["Ash Flat, closed for the summer"].resortLive.map((l, i) => (i === 0 ? moneyFrom(Object.assign({}, l), h) : l)),
      seasonReport: [report(h, true, [finding(2, [10], 11, guestsIn([10]), costIn([10]), lossIn([10])), finding(3, [10, 2, 3, 4], -1, 0, 36000, 0, E(302)), finding(1, spring, 1, guestsIn(spring), costIn(spring), lossIn(spring))]
        .sort((a, b) => b.worth - a.worth), [finding(5, [0, 1], -1, 0, 0, 0, E(302))]), report(S["Ash Flat, closed for the summer"].history[1], false, [])] });
    // One young ski area in April of its second season: the pass sale of August stands far over the winter, last season cost more than it earned
    const y = historyOf(SIGN, 2027 * 12 + 3 - 21, 22, 1, {});
    const PASS = { 6: 0, 7: 132000, 8: 6000, 9: 17000, 10: 6000, 11: 1000 }, WIN = { 0: 25000, 1: 54000, 2: 24000, 3: 1500 }, COST = { 11: 14000, 0: 46000, 1: 46000, 2: 47000, 3: 35000, 4: 35000 };
    y.flags.forEach((f, i) => {
      const m = (y.firstMonthKey + i) % 12, old = i < 12 ? 0.3 : 1;
      for (const k of guestRows) y[k][i] = 0;
      y.passIncome[i] = Math.round((PASS[m] || 0) * old); y.ticketIncome[i] = Math.round((WIN[m] || 0) * old); y.tourists[i] = Math.round((WIN[m] || 0) * old / 250);
      y.skiDays[i] = Math.round(y.tourists[i] * 0.8); y.ticketsPaid[i] = Math.round(y.ticketIncome[i] / 135);
      const c = (COST[m] || 9000) * (f & 1 ? 0.2 : 1);
      y.liftCost[i] = Math.round(c * 0.2); y.runCost[i] = Math.round(c * 0.4); y.buildingsCost[i] = Math.round(c * 0.2); y.wagesCost[i] = Math.round(c * 0.2);
    });
    const one = S["Ash Flat (runs, lifts, problems)"];
    S["Ash Flat, one ski area in April, season report"] = Object.assign({}, one, { history: [y], resorts: one.resorts.slice(0, 1), city: Object.assign({}, city, { month: 3 }), problems: [],
      resortLive: [moneyFrom(Object.assign({}, one.resortLive[0], { liftsNoPower: 0 }), y)], seasonReport: [report(y, false, [])] });
    // The Overview: the states a player meets it in
    {
      const ops = S["Ash Flat (runs, lifts, problems), shed and pump house"].operations, hints = one.problems.filter((p) => p.sign === SIGN && p.severity < 2);
      const calm = { liftsNoPower: 0, liftsClosed: 0, runsPartly: 0, seasonHint: 0, attractionFull: 47 }, row = (o) => Object.assign({}, one.resorts[0], { freeLodges: 0 }, o);
      const works = (l, o) => Object.assign({}, l, { state: 0, powered: true, billedReduced: false, status: 0, runsServed: 2, sections: Math.max(2, l.sections), gaps: 0, hasTop: true, counted: true, capacityPerHour: 1800, costMonth: 6400, lastRideMin: 963 }, o);
      const okLifts = one.lifts.map((l) => works(l)), withFound = (f) => one.seasonReport.map((r, i) => (i === 0 ? Object.assign({}, r, { findings: f }) : r)), found = one.seasonReport[0].findings;
      const day = (o, l) => Object.assign({}, one, { resorts: [row()], lifts: okLifts, problems: hints, operations: ops, seasonReport: withFound(found),
        resortLive: [Object.assign({}, one.resortLive[0], calm, l)] }, o);
      S["Overview, winter day"] = day({});
      // The panel as a small card while a tool runs
      const onTile = (id) => buildItems({ active: id, built: ["school"] });
      const dr = (o) => Object.assign({}, base.drawRun, { active: true, guns: true }, o);
      const tool = (o) => day(Object.assign({ build: onTile(""), glade: Object.assign({}, glade, { active: false }) }, o));
      const drawn = (o, pcts) => { const s = sideOf(pcts || [12, 18, 28, 46, 30, 14, 10]); return Object.assign({}, NO_FACTS, { lengthM: s.bands.length * 12, heightM: Math.round(s.ground[0] / 10), cost: 11740 }, s, o); };
      S["Card, trail not started"] = tool({ build: onTile("runGroomed"), drawRun: dr({}) });
      S["Card, trail drawn"] = tool({ build: onTile("runGroomed"), drawRun: dr({ pending: true, drawn: 1 }), toolFacts: drawn({}) });
      S["Card, trail refused"] = tool({ build: onTile("runGroomed"), drawRun: dr({ pending: true, drawn: 1, pendingBlock: "REFUSE_HIGHWAY" }), toolFacts: drawn({ why: "REFUSE_HIGHWAY" }) });
      S["Card, lift line too steep"] = tool({ build: onTile("lift"), liftLine: { available: true, active: true, state: "Edit", type: "fixedGrip", midStation: "", typeFree: true },
        toolFacts: Object.assign({}, NO_FACTS, { lengthM: 540, heightM: 168, towers: 7, cost: 214000, perHour: 1800, why: "PLAN_STEEP" }) });
      S["Card, trail green and long"] = tool({ build: onTile("runGroomed"), drawRun: dr({ pending: true, drawn: 1 }), toolFacts: drawn({ cost: 41200 }, [8, 12, 16, 10, 4, 3, 9, 14]) });
      S["Card, trail for experts"] = tool({ build: onTile("runGroomed"), drawRun: dr({}), toolFacts: drawn({ about: true, cost: 9300 }, [30, 64, 71, 44, 26]) });
      S["Card, trail in European grading"] = tool({ gradeScheme: 1, build: onTile("runGroomed"), drawRun: dr({ pending: true, drawn: 1 }), toolFacts: drawn({}, [8, 12, 16, 28, 46, 30, 22, 9]) });
      S["Card, cat track"] = tool({ build: onTile("runGroomed"), drawRun: dr({ catTrack: true, pending: true, drawn: 1 }), toolFacts: Object.assign({}, NO_FACTS, { lengthM: 610, heightM: 42, cost: 23800, band: 1, gradePct: 9 }) });
      // Several drawn trails: the price is for all of them. The bowl and the park have their facts in the dock, so the card is its header alone.
      S["Card, three trails drawn"] = tool({ build: onTile("runGroomed"), drawRun: dr({ pending: true, drawn: 3 }), toolFacts: drawn({ cost: 1148200, pieces: 3 }) });
      S["Card, two cat tracks drawn"] = tool({ build: onTile("runGroomed"), drawRun: dr({ catTrack: true, pending: true, drawn: 2 }), toolFacts: Object.assign({}, NO_FACTS, { lengthM: 610, heightM: 42, cost: 47600, band: 1, gradePct: 9, pieces: 2 }) });
      S["Card, bowl"] = tool({ build: onTile("runGroomed"), drawRun: dr({ bowl: true, guns: false }) });
      const longRow = row({ name: "Garmisch-Partenkirchener Zugspitzgebiet", customName: true }), LONG_TRAIL = "Kaiserschmarrn-Panoramaabfahrt Hinterwald";
      const parkOf = (r) => Object.assign({}, r, r.entity.index === 201 ? { name: LONG_TRAIL, park: true, parkSize: 2, parkFeatures: 9, parkStanding: 7, parkUpkeep: 520 } : {});
      S["Card, park"] = tool({ build: onTile("runGroomed"), runs: one.runs.map(parkOf), drawRun: dr({ park: true, parkPick: 2, parkTrail: one.runs.find((r) => r.entity.index === 201).entity, parkTrailName: LONG_TRAIL }) });
      S["Card, long name"] = tool({ resorts: [longRow], build: onTile("runGroomed"), drawRun: dr({ pending: true, drawn: 1 }), toolFacts: drawn({}) });
      // Edit of a built trail (layout-check.js editPass clicks it): the full panel stays
      S["Edit, trail and its park, long name"] = tool({ resorts: [longRow], build: onTile(""), runs: one.runs.map(parkOf), drawRun: dr({ active: false }) });
      S["Card, lodge"] = tool({ build: onTile("lodge") });
      S["Card, planner"] = tool({ quickRuns: quickPreview });
      // The avalanche morning: nobody chose, the three choices, no money, no patrol, another area
      const morn = (o) => ({ avalancheMornings: [Object.assign({ sign: SIGN, choice: 0, quiet: false, danger: 3, newCm: 92, trails: 4, openMin: 652, later: true, blastMin: 540, blastTrails: 4, cost: 6000, canPay: true, trail: one.runs[0].entity }, o)] });
      const high = { hazardsOn: true, dangerLevel: 3, dangerCause: 1, patrolCoveragePct: 90 };
      S["Overview, avalanche morning"] = day(morn({}), high);
      S["Overview, avalanche morning, blasted"] = day(morn({ choice: 1, openMin: 540, later: false, blastMin: -1 }), high);
      S["Overview, avalanche morning, stay closed"] = day(morn({ choice: 2, danger: 2, trails: 1, blastTrails: 1, cost: 1500, canPay: false }), high);
      S["Overview, avalanche morning, closed past the time"] = day(morn({ choice: 2, openMin: -1, later: false, blastMin: -1 }), high);
      S["Overview, avalanche morning, quiet"] = day(morn({ quiet: true, danger: 1, newCm: 74, trails: 3, openMin: 540, later: false, blastTrails: 3, cost: 1500 }), Object.assign({}, high, { dangerLevel: 1 }));
      S["Overview, avalanche morning, not today"] = day(morn({ openMin: -2, later: false, trails: 2, blastTrails: 1, cost: 1500 }), high);
      S["Overview, avalanche morning, no patrol"] = day(morn({ choice: 4, openMin: -1, blastMin: -1, cost: 0, canPay: false, later: false }), high);
      // The snow load: the question, no money, the ordered blast, a kept trail on its card
      const heavy = (o) => Object.assign({ trail: one.runs[0].entity, sign: SIGN, name: one.runs[0].name, state: 2, size: 4, buildings: 5, roads: 1, lifts: 1, trails: 2, names: ["Ski lodge", "Ski patrol hut", "Kaiserschmarrn-Panoramahütte Hinterwald"], cost: 1500, cannon: false, canPay: true }, o);
      S["Overview, snow load"] = day({ snowLoads: [heavy({})] }, high);
      S["Overview, snow load, ordered"] = day({ snowLoads: [heavy({ state: 4, cannon: true, cost: 150 }), heavy({ trail: one.runs[1].entity, name: "Kaiserschmarrn-Panoramaabfahrt Hinterwald", size: 3, buildings: 0, lifts: 0, trails: 0, names: [], canPay: false })] }, high);
      S["Overview, snow load on three trails"] = day({ snowLoads: one.runs.slice(0, 3).map((r, i) => heavy({ trail: r.entity, name: i === 1 ? "Kaiserschmarrn-Panoramaabfahrt Hinterwald" : r.name })) }, high);
      S["Overview, snow load on five trails"] = day({ snowLoads: [0, 1, 2, 3, 4].map((i) => heavy({ trail: { index: 990 + i, version: 1 }, name: "Trail " + (i + 1) })) }, high);
      S["Overview, snow load, no patrol"] = day({ snowLoads: [heavy({ state: 0, size: 5, cost: 0, canPay: false })] });
      S["Overview, snow load, no patrol, three trails"] = day({ snowLoads: one.runs.slice(0, 3).map((r) => heavy({ trail: r.entity, name: r.name, state: 0, size: 5, cost: 0, canPay: false })) }, high);
      S["Edit, trail with a snow load, no patrol"] = Object.assign({}, S["Edit, trail and its park, long name"], { snowLoads: one.runs.map((r) => heavy({ trail: r.entity, name: r.name, state: 0, size: 5 })) });
      for (const [n, o] of [["asks", { state: 2 }], ["ordered", { state: 4 }], ["asks, one lift", { state: 2, size: 3, buildings: 1, roads: 0, lifts: 2, trails: 0, names: ["Ski lodge"], cannon: true, cost: 150 }]]) {
        S["Edit, trail with a snow load, " + n] = Object.assign({}, S["Edit, trail and its park, long name"], { snowLoads: one.runs.map((r) => heavy(Object.assign({ trail: r.entity, name: r.name }, o))) });
      }
      S["Edit, trail with a snow load"] = Object.assign({}, S["Edit, trail and its park, long name"], { snowLoads: one.runs.map((r) => heavy({ trail: r.entity, name: r.name, state: 3 })) });
      S["Overview, hidden hints"] = day({ hiddenHints: [{ sign: SIGN, ids: ["groom", "p15"], until: [24406, 24406], counts: [-1, 2] }] });
      const counted = (code, count) => ({ sign: SIGN, code, severity: 1, subject: NULL, subjectTop: NULL, name: "", count, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 0, buildItem: "" });
      S["Overview, trails closed for danger"] = day({ operations: Object.assign({}, ops, { areas: [] }), seasonReport: withFound([]), problems: [counted(33, 2), counted(26, 2), counted(34, 1)] });
      S["Overview, no hints"] = day({ problems: [], operations: Object.assign({}, ops, { areas: [] }), seasonReport: withFound([]) });
      const noTrail = okLifts.map((l) => Object.assign({}, l, { status: 0, capacityPerHour: 0, costMonth: Math.round(l.costMonth / 10) }));
      const april = S["Ash Flat, one ski area in April, season report"];
      S["Overview, spring without an open trail"] = Object.assign({}, april, { mountainPaint: "line", resorts: [row()], lifts: noTrail, problems: [],
        resortLive: [Object.assign({}, april.resortLive[0], calm, { runsOpen: 0, status: 1, snowPct: 4, snowDepthCm: 3, topTempC: 9, openSharePct: 0, attraction: 21, guestsThisMonth: 0, touristsThisMonth: 0, residentsThisMonth: 0, seasonHint: 2 })],
        seasonReport: [Object.assign({}, april.seasonReport[0], { findings: found })] });
      const over = S["Ash Flat, closed for the summer, season report"];
      // Two months into the season of 2026/27 (August), so the sale of the pass runs and last winter's findings show
      const upTo = (h, drop, noIncome) => {
        const c = Object.assign({}, h);
        for (const k of Object.keys(c)) if (Array.isArray(c[k])) c[k] = c[k].slice(0, c[k].length - drop);
        if (noIncome) for (const k of ["ticketIncome", "lodgeIncome", "passIncome", "lessonIncome"]) c[k] = c[k].map((v, i) => (i === c[k].length - 1 ? 0 : v));
        return c;
      };
      const aug = upTo(over.history[0], 10), idle = { guestsThisMonth: 0, touristsThisMonth: 0, residentsThisMonth: 0 };
      aug.passIncome = aug.passIncome.map((v, i) => (i === aug.passIncome.length - 1 ? 105600 : v));
      S["Overview, summer"] = Object.assign({}, over, { resorts: [row()], history: [aug], seasonReport: [report(aug, false, over.seasonReport[0].findings)], city: Object.assign({}, over.city, { month: 7 }),
        resortLive: [moneyFrom(Object.assign({}, over.resortLive[0], idle, { planLocked: false, passNow: 260, seasonMonth: 1, passesSoldSeason: 96, passesInForce: 96, passLimit: 430 }), aug)] });
      const fresh = one.resorts[1], freshLive = one.resortLive[1], none = { history: [], seasonReport: [], runs: [], runLive: [], lifts: [], selectedResort: SIGN2 };
      S["Overview, new ski area"] = Object.assign({}, one, none, { resorts: [Object.assign({}, fresh, { name: "Ash Flat", customName: true })], resortLive: [Object.assign({}, freshLive, { incomeMonth: 0, costsMonth: 0, netMonth: 0, ticketsThisMonth: 0, lodgeIncomeMonth: 0, lessonIncomeMonth: 0, passIncomeMonth: 0, passIncomePreMonth: 0, liftChargedMonth: 0, runCostMonth: 0, buildingsSoFar: 0, wagesSoFar: 0, liftsClosed: 0, liftsComplete: 0, liftsCounted: 0 })], problems: one.problems.filter((p) => p.sign === SIGN2) });
      const halfRow = row({ runs: 2, rated: 2, flat: 0, lodges: 0, liftRows: 1, areaM2: 90000 }), noLodge = { sign: SIGN, code: 1, severity: 3, subject: NULL, subjectTop: NULL, name: "", count: 0, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 27, buildItem: "lodge" };
      S["Overview, half built"] = day({ resorts: [halfRow], lifts: [okLifts[0]], history: [], seasonReport: [], problems: [noLodge], buildings: [], operations: Object.assign({}, ops, { areas: [] }),
        resortLive: [moneyFrom(Object.assign({}, one.resortLive[0], calm, idle, { attraction: 0, attractionFull: 0, lodgesActive: 0, lodgePart: 0, runsOpen: 2, liftsComplete: 1, liftsCounted: 1 }), upTo(one.history[0], 0, true))] });
      // The lift step counts a complete lift with power alone
      const half = S["Overview, half built"], lifted = { lodges: 1 };
      S["Overview, a station alone"] = Object.assign({}, half, { resorts: [Object.assign({}, halfRow, lifted)], problems: [], lifts: [Object.assign({}, okLifts[0], { state: 4, hasTop: false, counted: false, capacityPerHour: 0, costMonth: 0 })],
        resortLive: [Object.assign({}, half.resortLive[0], { liftsComplete: 0, liftsCounted: 0 })] });
      S["Overview, a first lift without power"] = Object.assign({}, half, { resorts: [Object.assign({}, halfRow, lifted)], lifts: [Object.assign({}, okLifts[0], { powered: false, capacityPerHour: 0 })],
        problems: [Object.assign({}, noLodge, { code: 5, severity: 2, subject: okLifts[0].entity, name: okLifts[0].name, ifFixed: 0, buildItem: "" })] });
      const offRow = (o) => Object.assign({}, noLodge, { ifFixed: 0, buildItem: "" }, o);
      // The opening guide of a city without a skier so far
      const guided = (from, o) => Object.assign({}, from, { guide: { steps: true, lift: NULL } }, o);
      S["Guide, no Welcome Sign"] = guided(S["Overview, new ski area"], { resorts: [], resortLive: [], problems: [], selectedResort: NULL });
      S["Guide, no Welcome Sign, had skiers"] = Object.assign({}, S["Guide, no Welcome Sign"], { guide: { steps: false, lift: NULL } });
      S["Guide, the sign stands"] = guided(S["Overview, new ski area"]);
      S["Guide, a station alone"] = guided(S["Overview, a station alone"], { resorts: [Object.assign({}, halfRow, { runs: 0 })], problems: [offRow({ code: 10, severity: 1, detail: 1, subject: okLifts[0].entity, name: "Kaiserschmarrn-Panoramasesselbahn" })],
        lifts: [Object.assign({}, okLifts[0], { state: 4, hasTop: false, lengthM: 0, counted: false, capacityPerHour: 0, costMonth: 0 })] });
      S["Guide, a lift without power"] = guided(S["Overview, a first lift without power"], { problems: [offRow({ code: 5, severity: 2, detail: 1, subject: okLifts[0].entity, name: okLifts[0].name })] });
      const built = { resorts: [Object.assign({}, halfRow, lifted)], problems: [], operations: Object.assign({}, ops, { areas: [] }) };
      S["Guide, all built in August"] = guided(S["Overview, summer"], Object.assign({}, built, { history: [], seasonReport: [] }));
      S["Guide, all built, no snow and no pump house"] = guided(S["Overview, half built"], Object.assign({}, built, { city: Object.assign({}, one.city, { month: 11 }),
        resortLive: [Object.assign({}, half.resortLive[0], { summer: true, openSeason: true, lodgeSeason: 5, runsOpen: 0, status: 1, snowPct: 0, topTempC: 2, seasonHint: 0 })] }));
      S["Guide, all built and open"] = guided(S["Overview, half built"], built);
      S["Guide, the first skier rides"] = Object.assign({}, S["Overview, half built"], built, { guide: { steps: false, lift: okLifts[0].entity } });
      // No trail open in the open season: the month keeps the guests and the net
      S["Overview, warm week in January"] = day({ city: Object.assign({}, one.city, { month: 0 }), problems: [] }, { summer: true, openSeason: true, lodgeSeason: 5, runsOpen: 0, status: 1, snowPct: 6, topTempC: 8, seasonHint: 0 });
      // The mod's own errors
      S["Overview, skiing stopped by an error"] = day({ problems: [offRow({ code: 40, severity: 3, detail: 1, subject: SIGN }), offRow({ code: 41, severity: 2, subject: okLifts[0].entity, name: okLifts[0].name })] });
      const small = Object.assign({}, one.history[0], { sign: SIGN2 });
      for (const k of ["ticketIncome", "lodgeIncome", "passIncome", "lessonIncome", "liftCost", "runCost", "buildingsCost", "wagesCost"]) small[k] = small[k].map((v) => Math.round(v * 0.2));
      S["Overview, two areas"] = day({ resorts: [row(), Object.assign({}, row(), { sign: SIGN2, name: "Resort 2", customName: false })], resortLive: [Object.assign({}, one.resortLive[0], calm), moneyFrom(Object.assign({}, one.resortLive[0], calm, { sign: SIGN2, guestsThisMonth: 694 }), small)], history: [one.history[0], small],
        problems: [...hints, Object.assign({}, one.problems[0], { sign: SIGN2, subject: E(901), subjectTop: E(902), name: "Summit Express" })] });
      // The automatic ticket: an area that follows its attraction, and one with a price of the player's
      const autoCity = Object.assign({}, one.city, { ticketAuto: true, ticketPrice: 100, passPrice: 0 }), grand = { dayWorthPct: 208, priceTolerance: 40, areaTicket: 205, passTicket: 205, seasonPassTicket: 205, lessonDefault: 308, areaLesson: 308, lessonOwn: false };
      S["Finances, automatic ticket"] = Object.assign({}, one, { city: autoCity, resortLive: [Object.assign({}, one.resortLive[0], grand, { ticketOwn: false }), one.resortLive[1]] });
      // This season's passes were sold before the automatic ticket; and a second area whose pass costs more, so passes from here are not good there
      S["Finances, automatic ticket waits"] = Object.assign({}, one, { city: autoCity, resortLive: [Object.assign({}, one.resortLive[0], { ticketWaits: true, areaTicket: 100, passEarly: 600 }), one.resortLive[1]] });
      S["Finances, two pass prices"] = Object.assign({}, one, { city: autoCity, resorts: [row(), Object.assign({}, row(), { sign: SIGN2, name: "Garmisch-Partenkirchener Zugspitzgebiet", customName: true })],
        resortLive: [one.resortLive[0], moneyFrom(Object.assign({}, one.resortLive[0], grand, { sign: SIGN2, passEarly: 1200, passNextEarly: 1200 }), small)], history: [one.history[0], small] });
      S["Finances, own ticket"] = Object.assign({}, one, { city: autoCity, resortLive: [Object.assign({}, one.resortLive[0], grand, { ticketOwn: true, areaTicket: 130, passTicket: 130, seasonPassTicket: 130 }), one.resortLive[1]] });
      // The list of ski areas: a long name, a new area, and a loose trail that costs money
      S["Overview, avalanche morning in another area"] = Object.assign({}, S["Overview, two areas"], morn({ sign: SIGN2 }));
      const SIGN3 = { index: 77, version: 1 }, two = S["Overview, two areas"], loose = one.resorts.find((r) => r.kind === 1), idleLive = S["Overview, new ski area"].resortLive[0];
      S["Overview, three areas and a loose lift"] = Object.assign({}, two, { resorts: [two.resorts[0], Object.assign({}, two.resorts[1], { name: "Garmisch-Partenkirchener Zugspitzgebiet", customName: true }), Object.assign({}, one.resorts[1], { sign: SIGN3, name: "Ski area 3" }), Object.assign({}, loose, { liftRows: 1 })],
        resortLive: [two.resortLive[0], two.resortLive[1], Object.assign({}, idleLive, { sign: SIGN3, guestsThisMonth: 0, runCostMonth: 820, costsMonth: 820, netMonth: -820 }), Object.assign({}, idleLive, { sign: NULL, guestsThisMonth: -1, liftChargedMonth: 1250, costsMonth: 1250, netMonth: -1250 })] });
      const young = Object.assign({}, one.history[0]);
      for (const k of Object.keys(young)) if (Array.isArray(young[k])) young[k] = young[k].slice(-2);
      young.firstMonthKey = one.history[0].firstMonthKey + one.history[0].flags.length - 2;
      S["Overview, first winter"] = day({ history: [young], seasonReport: [Object.assign({}, one.seasonReport[0], { months: 2, findings: [] })], problems: hints.slice(0, 1) });
      const LONG = "Kaiserschmarrn-Panoramasesselbahn Hinterwald";
      S["Overview, long texts"] = Object.assign({}, one, { problems: one.problems.map((p) => (p.name ? Object.assign({}, p, { name: LONG }) : p)), lifts: one.lifts.map((l) => Object.assign({}, l, { name: LONG })), operations: ops,
        resorts: one.resorts.map((r, i) => (i < 2 ? Object.assign({}, r, { name: "Garmisch-Partenkirchener Zugspitzgebiet " + (i + 1), customName: true }) : r)) });
      // The resort stars and the season card: a season that is over, with and without a record
      const need = (kind, now, goal, o) => Object.assign({ kind, now, goal, months: 0, monthsNeeded: 0, done: false }, o);
      // C# ResortStarRules.UseOf without the parks and the lit trails that stand
      const USE_OF = [[1, [1]], [2, [3, 16, 17, 18]], [3, [2]], [4, [10]], [5, [11]], [6, [12]], [7, [18, 13]], [8, [13]], [9, [13]]];
      const usesOf = (needs) => USE_OF.map(([part, kinds]) => [part, kinds.map((k) => needs.find((n) => n.kind === k && !n.done)).find((n) => n)]).filter((u) => u[1])
        .map(([part, n]) => (part === 8 ? { part, need: 19, now: 0, goal: 3, tooShort: 0 } : { part, need: n.kind, now: n.now, goal: n.goal, tooShort: part === 2 && n.kind === 3 ? 1 : 0 }));
      const starred = (stars, needs, specialties, o) => ({ resortStars: [Object.assign({ sign: SIGN, stars, waits: false, needs, months: [], specialties: specialties || [], uses: usesOf(needs) }, o)] });
      const has = { done: true }, starMonth = (month, guests, open, full, good, fullBy) => ({ month, guests, open, full, fullBy: fullBy || 0, good: !!good });
      S["Overview, three stars"] = day(starred(3, [need(5, 122, 150), need(6, 410, 500), need(3, 18, 18, has), need(1, 5, 5, has), need(2, 3, 3, has), need(13, 1, 1, has), need(15, 4, 4, has), need(10, 1, 1, has), need(8, 212000, 0, { months: 9, monthsNeeded: 12 })]));
      S["Overview, four stars, a loss"] = day(starred(4, [need(5, 188, 200), need(6, 1133, 1000, has), need(3, 26, 30), need(1, 8, 8, has), need(2, 5, 5, has), need(13, 1, 2), need(15, 3, 8), need(14, 0, 1)], [2, 4],
        { months: [starMonth(0, 1133, 88, 41, false, 1), starMonth(1, 1016, 91, 12, true), starMonth(2, 1049, 71, 5, false), starMonth(3, 690, 84, 0, false)] }));
      S["Overview, stars, much is missing"] = day(starred(3, [need(5, 108, 150), need(6, 310, 500), need(3, 11, 18), need(1, 3, 5), need(2, 2, 3), need(13, 0, 1), need(15, 1, 4), need(10, 0, 1), need(8, -48000, 0, { months: 7, monthsNeeded: 12 })], [],
        { months: [starMonth(11, 120, -1, 0, false), starMonth(0, 310, 83, 0, true), starMonth(1, 280, 64, 0, false)] }));
      S["Overview, stars, no green trail"] = day(starred(2, [need(5, 208, 100, has), need(6, 1133, 250, has), need(3, 17, 10, has), need(1, 9, 3, has), need(2, 5, 2, has), need(16, 0, 1), need(17, 1, 1, has), need(18, 1, 1, has), need(11, 1, 1, has), need(12, 1, 1, has)], [2, 4]));
      S["Overview, no star, a short trail"] = day(starred(0, [need(1, 0, 1), need(2, 1, 1, has), need(3, 0, 1), need(4, 0, 1)]));
      S["Overview, stars, two good months left"] = day(starred(3, [need(5, 208, 150, has), need(15, 2, 4), need(13, 0, 1)], [], { months: [starMonth(11, 320, -1, 0, true), starMonth(0, 410, 83, 38, true), starMonth(1, 380, 64, 12, false)] }));
      S["Overview, stars wait for old runs"] = day(starred(0, [], [], { waits: true }));
      S["Overview, five stars"] = day(starred(5, []));
      const manyStars = { resortStars: [[SIGN, 3, [1, 3]], [SIGN2, 5, [2, 4]], [SIGN3, 1, []]].map(([sign, stars, specialties]) => ({ sign, stars, waits: false, needs: [], months: [], specialties, uses: [] })) };
      S["Overview, three areas with stars"] = Object.assign({}, S["Overview, three areas and a loose lift"], manyStars);
      S["Overview, long name with stars"] = Object.assign({}, S["Overview, three areas and a loose lift"], manyStars, { selectedResort: SIGN2 });
      // The season goals: a new season, a season nearly there with last season's reward, and the card with and without its last season
      const goal = (kind, now, goal, o) => Object.assign({ kind, goal, now, holds: false, reached: false, atEnd: (kind >= 12 && kind <= 15) || kind >= 21 }, o), got = { holds: true, reached: true };
      const goalsRow = (season, goals, last, crowdDue, from) => ({ seasonGoals: [{ sign: SIGN, season, from: from === undefined ? -1 : from, goals, last, crowdDue: !!crowdDue }] });
      const thisSeason = one.seasonReport[0].season;
      S["Overview, new season goals"] = day(Object.assign(starred(3, [need(5, 122, 150), need(6, 410, 500)]), goalsRow(thisSeason, [goal(1, 2, 5), goal(9, 310, 800), goal(12, -42000, 0)], [])));
      S["Overview, goals, a full month at a loss"] = day(Object.assign(starred(3, [need(5, 122, 150)]), goalsRow(thisSeason, [goal(1, 2, 5), goal(9, 310, 800), goal(13, 1, 0)], [])));
      S["Overview, goals for next season"] = day(Object.assign(starred(2, [need(3, 7, 10), need(17, 1, 1, has)]), goalsRow(thisSeason + 1, [goal(16, 7, 10), goal(9, 0, 1050), goal(12, 0, 0)], [], false, 6)));
      S["Overview, season goals nearly there"] = day(Object.assign(starred(5, [], [2, 4]), goalsRow(thisSeason, [goal(8, 7, 7, got), goal(10, 921, 970), goal(15, 1312000, 1501000)], [goal(1, 0, 9, got), goal(9, 0, 6750, got), goal(14, 0, 85, got)], true)));
      S["Overview, goals of the bus, grooming and avalanches"] = day(Object.assign(starred(4, [need(5, 188, 200), need(3, 26, 30), need(1, 7, 8), need(2, 4, 5), need(13, 1, 2), need(14, 0, 1)], [4, 9]),
        goalsRow(thisSeason, [goal(8, 7, 8), goal(20, 412, 770), goal(21, 64, 80)], [goal(1, 0, 9, got), goal(20, 0, 700, got), goal(22, 0, 1)])));
      S["Overview, goal of the avalanches"] = day(Object.assign(starred(2, [need(3, 9, 10), need(1, 2, 3), need(2, 1, 2), need(11, 0, 1), need(12, 0, 1)], [9]), goalsRow(thisSeason, [goal(16, 9, 10), goal(20, 0, 100), goal(22, 2, 1)], [])));
      // The news: three seasons with every kind, the first row of a new city, areas with a long name, a lift and a trail that are gone, a kind of a later build
      const newsNow = one.history[0].firstMonthKey + one.history[0].flags.length - 1;
      const entry = (kind, back, key, o) => Object.assign({ kind, fresh: false, month: newsNow - back, sign: SIGN, subject: NULL, count: 0, total: 0, key }, o);
      const liftAt = (i) => one.lifts.filter((x) => x.sign.index === SIGN.index)[i].entity;
      const newsRows = [
        entry(7, 1, thisSeason, { fresh: true, subject: liftAt(0), count: 5, total: 3 }), entry(6, 1, thisSeason, { fresh: true, count: 2, total: 5 }), entry(3, 1, thisSeason, { fresh: true, count: 1, total: 3 }),
        entry(5, 2, 9001, { subject: one.runs[0].entity, count: 2 }), entry(8, 4, newsNow + 10), entry(1, 9, thisSeason - 1), entry(2, 10, 3), entry(3, 11, thisSeason - 1, { count: 2, total: 3 }),
        entry(5, 12, 8001, { subject: NULL, count: 1 }), entry(6, 12, thisSeason - 1, { count: 1, total: 3 }), entry(9, 13, 0, { sign: NULL, count: 4 }), entry(1, 21, thisSeason - 2), entry(2, 23, 2),
        entry(7, 23, thisSeason - 2, { fresh: true, subject: NULL, count: 1, total: 1 }), entry(2, 23, 4, { fresh: true, sign: { index: 99999, version: 1 } }), entry(4, 25, 0, { sign: NULL, subject: liftAt(1) }), entry(77, 25, 0, { fresh: true })];
      const withStars = Object.assign(starred(3, [need(5, 122, 150), need(6, 410, 500), need(3, 17, 20)]), goalsRow(thisSeason, [goal(1, 5, 5, got), goal(9, 310, 800), goal(12, -42000, 0)], []));
      S["Overview, news"] = day(Object.assign({}, withStars, { news: newsRows, hiddenHints: [{ sign: SIGN, ids: ["groom", "p15"], until: [24406, 24406], counts: [-1, 2] }] }));
      S["Overview, news, all read"] = day(Object.assign({}, withStars, { news: newsRows.map((n) => Object.assign({}, n, { fresh: false })) }));
      S["Overview, first news"] = day({ news: [entry(4, 0, 0, { fresh: true, sign: NULL, subject: liftAt(0) })] });
      S["Overview, news without a list"] = Object.assign({}, S["Guide, the sign stands"], { news: [entry(2, 14, 1, { sign: S["Guide, the sign stands"].resorts[0].sign }), entry(4, 25, 0, { fresh: true, sign: NULL })] });
      // The records: a full book beside the avalanches outside the ski areas, a book of a new area, the best of three areas
      const nameOf = (name) => ({ __Type: "names.CustomName", name }), SKIER = E(90417);
      const rec = (kind, back, value, o) => {
        const r = Object.assign({ sign: SIGN, kind, month: newsNow - back, value, extra: 0, volume: 0, before: 0, name: "", subject: NULL, skier: nameOf("") }, o);
        return r.name === "" ? r : Object.assign(r, { subject: kind === 3 ? liftAt(0) : one.runs[0].entity });
      };
      const topSkier = { subject: SKIER, skier: nameOf("Maximiliana Featherstonehaugh") };
      const book = [rec(1, 2, 1240, { before: 1050 }), rec(2, 2, 9870), rec(3, 13, 184, { name: "Silver Fork Express" }), rec(4, 1, 7315, topSkier), rec(5, 21, 31204, { before: 22010 }), rec(6, 21, 412350), rec(7, 21, 6), rec(8, 1, 212),
        rec(9, 12, 64), rec(10, 11, 4, { extra: 420, volume: 11550, name: "Ash Flat Meadow" }), rec(11, 12, 3), rec(12, 11, 2, { name: "Ash Flat Meadow" }), rec(13, 20, 9, { extra: newsNow - 14 }),
        rec(14, 11, 147, { name: "Ash Flat Meadow" }), rec(15, 11, 265000, { name: "Ash Flat Meadow" }), rec(16, 3, 4, { extra: 390, volume: 10980, name: "Falcon Plunge" }), rec(17, 12, 3, { extra: 236, volume: 4005, name: "Silver Fork" })];
      const outside = [rec(10, 14, 5, { sign: NULL, extra: 742, volume: 26550, name: "Riverside" }), rec(11, 14, 2, { sign: NULL }), rec(12, 14, 4, { sign: NULL, name: "Riverside" }), rec(14, 14, 212, { sign: NULL }), rec(77, 14, 4, { sign: NULL })];
      const brokenNow = [entry(10, 2, thisSeason * 32 + 1, { fresh: true, count: 1240 }), entry(10, 3, thisSeason * 32 + 10, { subject: one.runs[0].entity, count: 4, total: 420 }), entry(10, 4, thisSeason * 32 + 4, { subject: SKIER, count: 7315 })];
      S["Overview, records"] = day(Object.assign({}, withStars, { records: book.concat(outside), news: brokenNow.concat(newsRows) }));
      S["Overview, records, imperial"] = Object.assign({}, S["Overview, records"], { displayUnits: 23 });
      S["Overview, first records"] = day({ records: [rec(1, 0, 34), rec(2, 0, 120), rec(4, 0, 890), rec(8, 0, 41)] });
      S["Overview, records of three areas"] = Object.assign({}, S["Overview, long name with stars"], { records: book.concat(book.filter((r) => r.kind % 2 === 1).map((r) => Object.assign({}, r, { sign: SIGN2, value: r.value + 5 })), [rec(4, 2, 8120, Object.assign({}, topSkier, { sign: SIGN2 }))], outside) });
      S["Overview, news of three areas"] = Object.assign({}, S["Overview, long name with stars"], { news: newsRows.map((n, i) => (n.sign === SIGN && i % 2 ? Object.assign({}, n, { sign: SIGN2 }) : n)) });
      const card = Object.assign({}, over, { hiddenHints: [], resorts: [row()], problems: [], history: [over.history[0]], seasonReport: [report(over.history[0], true, [])], lifts: okLifts });
      S["Overview, season card waits"] = Object.assign({}, card, starred(3, [need(5, 122, 150), need(8, -38000, 0, { months: 12, monthsNeeded: 12 })]));
      const lateReport = report(over.history[0], false, []);
      S["Overview, season card of a resort open all year"] = Object.assign({}, S["Overview, season card waits"], { seasonReport: [Object.assign({}, lateReport, { card: lateReport.season - 1 })] });
      const overSeason = card.seasonReport[0].card;
      S["Season card, goals so far"] = Object.assign({}, S["Overview, season card waits"], goalsRow(overSeason, [goal(1, 5, 5, got), goal(9, 700, 800), goal(12, 47000, 0, { holds: true })], []));
      S["Season card, goals final"] = Object.assign({}, S["Overview, season card waits"], goalsRow(overSeason + 1, [goal(8, 7, 8), goal(10, 0, 970), goal(14, -1, 85)], [goal(1, 0, 5, got), goal(9, 0, 800, got), goal(12, 0, 0, got)], true));
      const big = Object.assign({}, over.history[0]);
      for (const k of ["tourists", "residents", "ticketIncome", "lodgeIncome"]) big[k] = big[k].map((v, i) => (i >= big.flags.length - 12 ? Math.round(v * 1.4) : v));
      S["Season card, a record"] = Object.assign({}, card, starred(4, []), { history: [big], seasonReport: [report(big, true, [])] });
      S["Season card, long name, season report"] = Object.assign({}, S["Season card, a record"], starred(5, []), { resorts: [Object.assign({}, row(), { name: "Garmisch-Partenkirchener Zugspitzgebiet", customName: true })] });
      // The painted mountain: the hours, a storm with a lift on hold, the box before its picture, no picture
      const snowing = Object.assign({}, one.resortLive[0], calm, { snowReport: Object.assign({}, one.resortLive[0].snowReport, { summitSnowNow: 3 }) });
      S["Overview, mountain at sunset"] = day({ lightingState: 3 });
      S["Overview, mountain at dusk"] = day({ lightingState: 4 });
      S["Overview, mountain at night"] = day({ lightingState: 5, stillLifts: [0, 1, 2, 3, 4, 5, 6] });
      S["Overview, mountain in a storm"] = day({ resortLive: [snowing], stillLifts: [1] });
      S["Overview, mountain being painted"] = day({ mountain: { state: 0, sign: SIGN, url: "", lifts: [], lodges: [] } });
      S["Overview, no mountain picture"] = day({ mountain: { state: 2, sign: SIGN, url: "", lifts: [], lodges: [] } });
      for (const n of Object.keys(S)) if (/^Overview, /.test(n)) S[n] = Object.assign({}, S[n], {   // no tool runs there
        build: S[n].build.map((b) => Object.assign({}, b, { active: false })), glade: Object.assign({}, S[n].glade, { active: false }) });
    }
  }

  // `mountain` and `mountainMoves` of every scenario that has none of its own: the picture of a real resort (mountain-corwen.js), its ropes in turn
  // for the shown area's complete lifts. In summer its summer picture, with `mountainPaint: "line"` the one with a snow line (the same view). `stillLifts`: the numbers of the lifts that stand although their status says they run.
  const paint = window.SkiMountain && window.SkiMountain.corwen;
  const same = (a, b) => !!a && !!b && a.index === b.index && a.version === b.version;
  // The parts of the attraction, as HubRules.AttractionParts splits it: whole points that add up to it.
  const partsOf = (l) => {
    const raw = [0, l.runsValue, l.liftsValue, l.schoolValue, l.parkValue + (l.parkLiftValue || 0)].map((x) => Math.max(0, x || 0)), values = raw.reduce((a, x) => a + x, 0), rest = Math.max(0, l.terrain || 0);
    const share = raw.map((x, i) => (i === 0 ? Math.max(0, l.lodgePart || 0) : values > 0 ? rest * x / values : 0)), sum = share.reduce((a, x) => a + x, 0);
    const exact = share.map((x, i) => (sum > 0 ? x / sum * l.attraction : i === 0 ? l.attraction : 0)), out = exact.map(Math.floor);
    for (let left = l.attraction - out.reduce((a, x) => a + x, 0); left > 0; left--) out[exact.reduce((best, x, i) => (x - out[i] > exact[best] - out[best] ? i : best), 0)]++;
    return out;
  };
  for (const v of Object.values(window.SkiScenarios)) {
    if (!v.resortLive) continue;
    v.resortLive = v.resortLive.map((l) => { if (!l) return l; const p = l.attraction >= 0 ? partsOf(l) : [-1, -1, -1, -1, -1];
      return Object.assign({}, l, { partLodge: p[0], partTrails: p[1], partLifts: p[2], partSchool: p[3], partParks: p[4] }); });
  }
  for (const [name, v] of Object.entries(window.SkiScenarios)) {
    if (v.mountain) { window.SkiScenarios[name] = Object.assign({ mountainMoves: [] }, v); continue; }
    const sign = v.selectedResort && v.selectedResort.index ? v.selectedResort : (v.resorts.find((r) => r.kind === 0) || { sign: NULL }).sign;
    const own = v.lifts.filter((l) => same(l.sign, sign) && l.hasBase && l.hasTop).slice(0, paint ? paint.lifts.length : 0);
    const l0 = v.resortLive && v.resortLive.find((l) => same(l.sign, sign)), look = v.mountainPaint || (l0 && l0.summer && !l0.openSeason ? "summer" : "");
    const some = !!paint && (own.length > 0 || v.runs.some((r) => same(r.sign, sign)));
    window.SkiScenarios[name] = Object.assign({}, v, {
      mountain: { state: some ? 1 : 2, sign, url: some ? (look ? paint.url.replace(".png", `-${look}.png`) : paint.url) : "", lifts: own.map((l, i) => ({ entity: l.entity, top: l.top, pts: paint.lifts[i].pts })), lodges: some ? paint.lodges : [] },
      mountainMoves: own.map((l, i) => l.status === 0 && !(v.stillLifts || []).includes(i)),
    });
  }
})();
