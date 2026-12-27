/*
 * src/hub/OverviewReason.tsx - the Overview's line under the status: why the ski area is as it is. It stands in the place of the problems
 * band, because the page lists every problem itself (WorthALook.tsx). The first that fits: what the first ski day still costs, the worst
 * fault (`fault`, from StatusBlock.tsx), what the off-season saves, that no trail is open (not while the status waits for snow), the temperature at the top and the last ride of the day.
 * Panel file (gate R11): subscribes build$, history$, guide$.
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { build$, guide$, history$ } from "../bindings";
import type { LiftRow, ResortLive, ResortRow } from "../bindings";
import type { Translate } from "../l10n";
import { closedSeasonLine, todayLastRide, todaySummer } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { firstCost, offSeasonNow, stepsMissing, stepsShown } from "./overviewRules";
import { LocText, numArg, useTwelveHour } from "./parts";
import { clockText } from "./trailMapRules";

export function OverviewReason({ row, l, fault, lifts, t }: {
  row: ResortRow; l: ResortLive | null; fault: JSX.Element | null; lifts: readonly LiftRow[]; t: Translate;
}): JSX.Element | null {
  const twelve = useTwelveHour();
  const build = useValue(build$);
  const history = useValue(history$);
  const guide = useValue(guide$);
  if (stepsMissing(row, lifts) && stepsShown(guide, row, lifts, history)) {
    const cost = firstCost(row, lifts, build);
    return cost > 0 ? <LocText entry={HUB_FMT.ovFirstCost} args={{ MONEY: numArg(Math.round(cost), Unit.Money) }} /> : fault;
  }
  if (fault) return fault;
  if (!l || l.runsOpen < 0) return null;
  if (offSeasonNow(l)) return <>{t(HUB_LOC.ovSummer)}</>;
  if (todaySummer(l) && closedSeasonLine(l, false) === "snow") return null;   // the status says it all: waiting for snow, and the temperature
  const noTrail = l.runsOpen === 0 && row.runs > 0;
  if (noTrail) return l.topTempKnown ? <LocText entry={HUB_FMT.ovNoTrail} args={{ TEMP: numArg(l.topTempC, Unit.Temperature, false, false) }} /> : <>{t(HUB_LOC.seasonHoursNoTrail)}</>;
  const TIME = clockText(todayLastRide(lifts), twelve);
  if (!l.topTempKnown) return TIME !== null ? <LocText entry={HUB_FMT.ovRide} args={{ TIME }} /> : null;
  const TEMP = numArg(l.topTempC, Unit.Temperature, false, false);
  return TIME !== null ? <LocText entry={HUB_FMT.ovTempRide} args={{ TEMP, TIME }} /> : <LocText entry={HUB_FMT.ovTemp} args={{ TEMP }} />;
}
