/*
 * src/hub/Records.tsx - the block "Records" at the end of the History page: the best days and seasons of the ski area and its avalanches, six rows
 * at first, the others under "More records". The same words name a record in the news (NewsView.tsx).
 * Panel file (gate R11): subscribes records$.
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { RECORD, records$, resorts$, sameEntity } from "../bindings";
import type { RecordRow } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { Fold } from "./fit";
import { monthOfKey, seasonIsOneYear, seasonOf, yearOfKey } from "./historyRules";
import { HUB_FMT, HUB_LOC, monthShortName } from "./hubText";
import { Divider, InfoLine, LocText, Num, PagePart, SignedNum, numArg } from "./parts";
import { OF_SEASON, recordBook } from "./recordRules";
import type { RecordLine } from "./recordRules";
import { snowArg } from "./SnowReport";
import styles from "./hub.module.scss";

const NAME: Readonly<Record<number, LocEntry>> = {
  [RECORD.BusiestDay]: HUB_LOC.recordBusiestDay, [RECORD.Rides]: HUB_LOC.recordRides, [RECORD.Line]: HUB_LOC.recordLine, [RECORD.Vertical]: HUB_LOC.recordVertical,
  [RECORD.SeasonGuests]: HUB_LOC.recordSeasonGuests, [RECORD.SeasonNet]: HUB_LOC.recordSeasonNet, [RECORD.SeasonMonths]: HUB_LOC.recordSeasonMonths,
  [RECORD.Depth]: HUB_LOC.recordDepth, [RECORD.NewSnow]: HUB_LOC.recordNewSnow, [RECORD.Avalanche]: HUB_LOC.recordAvalanche,
  [RECORD.AvalanchesDay]: HUB_LOC.recordAvalanchesDay, [RECORD.BuildingsLost]: HUB_LOC.recordBuildings, [RECORD.NoInjury]: HUB_LOC.recordNoInjury,
};

export const recordName = (kind: number, t: Translate): string => (NAME[kind] ? t(NAME[kind]) : "");

/** The value with its unit. A count is a plain number: the label says of what. */
export function recordValue(kind: number, value: number, extra: number, inches: boolean, t: Translate): JSX.Element {
  const n = numArg(value, Unit.Integer);
  switch (kind) {
    case RECORD.Vertical: return <Num value={value} unit={Unit.Height} />;
    case RECORD.SeasonNet: return <SignedNum value={value} unit={Unit.Money} />;
    case RECORD.SeasonMonths:
    case RECORD.NoInjury: return value === 1 ? <>{t(HUB_LOC.recordOneMonth)}</> : <LocText entry={HUB_FMT.seasonMonthsCount} args={{ N: n }} />;
    case RECORD.Depth:
    case RECORD.NewSnow: return <>{snowArg(value, inches)}</>;
    case RECORD.Avalanche: return <LocText entry={HUB_FMT.recordAvalanche} args={{ N: n, LENGTH: numArg(extra, Unit.Length) }} />;
    default: return <Num value={value} unit={Unit.Integer} />;
  }
}

const pad2 = (n: number): string => String(n % 100).padStart(2, "0");

function when(l: RecordLine, t: Translate): string | JSX.Element {
  if (l.now) return t(HUB_LOC.recordNow);
  const season = seasonOf(l.row.month);
  return OF_SEASON.indexOf(l.row.kind) >= 0 ? (seasonIsOneYear() ? String(season) : `${season}/${pad2(season + 1)}`)
    : <LocText entry={HUB_FMT.historyMonthYear} args={{ MONTH: monthShortName(monthOfKey(l.row.month), t), YEAR: String(yearOfKey(l.row.month)) }} />;
}

/** `sign`: null = the whole city, whose rows name the ski area. `nowKey`: the month in progress. */
export function Records({ sign, nowKey, inches, t }: { sign: Entity | null; nowKey: number; inches: boolean; t: Translate }): JSX.Element | null {
  const book = recordBook(useValue(records$), sign, nowKey), areas = useValue(resorts$).filter((a) => a.kind === 0);
  if (book.top.length === 0 && book.outside.length === 0) return null;
  const place = (r: RecordRow): string => {
    const area = !sign && areas.length > 1 ? areas.find((a) => sameEntity(a.sign, r.sign)) : undefined;
    return [r.name, area ? area.name : ""].filter((x) => x !== "").join(", ");
  };
  const line = (l: RecordLine): JSX.Element[] => {
    const at = place(l.row), key = `${l.row.kind}`;
    return [
      <InfoLine key={key} label={recordName(l.row.kind, t)} value={(
        <div className={styles.recordValue}>
          <div>{recordValue(l.row.kind, l.value, l.row.extra, inches, t)}</div>
          <div className={styles.recordWhen}>{when(l, t)}</div>
        </div>
      )} />,
      ...(at !== "" ? [<InfoLine key={key + "p"} sub label={at} />] : []),
    ];
  };
  const count = book.top.length + book.more.length + book.outside.length;
  return (
    <>
      <PagePart name={t(HUB_LOC.recordTitle)} />
      <Divider />
      <Fold view="history" id="records" header label={t(HUB_LOC.recordTitle)} value={<Num value={count} unit={Unit.Integer} />}>
        {book.top.map(line)}
        {book.more.length > 0 && (
          <Fold view="history" id="moreRecords" label={t(HUB_LOC.recordMore)} value={<Num value={book.more.length} unit={Unit.Integer} />}>
            {book.more.map(line)}
          </Fold>
        )}
        {book.outside.length > 0 && (
          <Fold view="history" id="cityRecords" label={t(HUB_LOC.recordOutside)} value={<Num value={book.outside.length} unit={Unit.Integer} />}>
            {book.outside.map(line)}
          </Fold>
        )}
      </Fold>
    </>
  );
}
