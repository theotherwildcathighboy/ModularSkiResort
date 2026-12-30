/*
 * src/hub/TrailMapAreas.tsx - the painted trail map's controls: the view buttons (Plan, the whole mountain, its areas), the card that changes
 * the map (its art style) or an area (name, view, poster, lifts), and the click boxes over the names printed in the picture (TrailMapPanoName).
 * C# owns the areas: every control sends its trigger and shows what comes back (SkiResortHubUISystem.TrailMapAreas.cs).
 */
import { useState } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { TRAIL_MAP_PANO_NAME, TRAIL_MAP_VIEW, entityId, hubTriggers, isNullEntity, sameEntity } from "../bindings";
import type { TrailMapArea, TrailMapLift, TrailMapPanoName, TrailMapState } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { HUB_LOC } from "./hubText";
import { Glyph, Tip, ToggleAct, cx, keepFocus } from "./parts";
import { RenameField } from "./RenameField";
import { PANO_REM_PER_U, VIEW_NAME_CHARS } from "./trailMapRules";
import styles from "./hub.module.scss";

/** One view button; `area` is null for Plan, else what trailMapArea takes. */
export interface ViewChip { area: number | null; label: string }

/** The areas with a picture and a button; none when only one has a lift. */
export function paintedAreas(map: TrailMapState): TrailMapArea[] {
  const areas = (map.panoAreas ?? []).filter((a) => a.picture);
  return areas.length > 1 ? areas : [];
}

/** One of a row of choices; `next`: not the first, `cut`: a player's name that may be too long. */
function Chip({ label, tip, cut, next, on, disabled, onSelect }: { label: string; tip?: string; cut?: boolean; next: boolean; on: boolean; disabled?: boolean;
  onSelect: () => void }): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} disabled={!!disabled} theme={{ button: cx(styles.pickerChip, styles.mapViewChip, next && styles.mapViewChipNext, on && styles.pickerChipOn) }} onSelect={onSelect}>
        <div className={cx(cut && styles.mapViewName, styles.pickerLabel)}>{label}</div>
      </Button>
    </Tip>
  );
}

/** The view buttons of the map. A ski area painted as one mountain has Plan and Panorama; one in areas has the whole mountain and each area with
 *  a picture. */
export function viewChips(map: TrailMapState, t: Translate): ViewChip[] {
  const areas = paintedAreas(map);
  return [{ area: null, label: t(HUB_LOC.mapViewPlan) }, { area: 0, label: t(areas.length > 0 ? HUB_LOC.mapViewWhole : HUB_LOC.mapViewPanorama) },
    ...areas.map((a) => ({ area: a.id, label: a.name }))];
}

/** The rows of view buttons (`rows`: how many in each, trailMapRules viewRows), the pen at the end of the first one. */
export function ViewBar({ t, map, chips, rows, off, pen, editing, onPen }: { t: Translate; map: TrailMapState; chips: readonly ViewChip[]; rows: readonly number[];
  off: boolean; pen: boolean; editing: boolean; onPen: () => void }): JSX.Element {
  const painted = map.view === TRAIL_MAP_VIEW.Painted;
  let at = 0;
  return (
    <>
      {rows.map((n, r) => {
        const row = chips.slice(at, at + n);
        at += n;
        return (
          <div key={r} className={cx(styles.mapBar, r < rows.length - 1 && styles.mapBarMore)}>
            {row.map((c, i) => {
              const on = c.area === null ? !painted : painted && map.panoWanted === c.area;
              return (
                <Chip key={c.area ?? "plan"} label={c.label} tip={c.area !== null && off ? t(HUB_LOC.mapViewOff) : c.label.length > VIEW_NAME_CHARS - 4 ? c.label : undefined}
                  cut={!!c.area} next={i > 0} on={on} disabled={c.area !== null && off}
                  onSelect={() => (c.area === null ? hubTriggers.trailMapView(TRAIL_MAP_VIEW.Plan) : hubTriggers.trailMapArea(c.area))} />
              );
            })}
            {r === 0 && pen && (
              <>
                <div className={styles.mapBarSpace} />
                <IconAct src="Media/Glyphs/Pen.svg" tip={t(HUB_LOC.mapAreaEdit)} on={editing} onSelect={onPen} />
              </>
            )}
          </div>
        );
      })}
    </>
  );
}

function IconAct({ src, tip, on, disabled, onSelect }: { src: string; tip: string; on?: boolean; disabled?: boolean; onSelect: () => void }): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.mapIconAct, on && styles.mapIconActOn) }} disabled={!!disabled} onMouseDown={keepFocus} onSelect={onSelect}>
        <Glyph src={src} className={styles.mapIconActGlyph} />
      </Button>
    </Tip>
  );
}

const LOOK: readonly LocEntry[] = [HUB_LOC.mapAreaLook0, HUB_LOC.mapAreaLook1, HUB_LOC.mapAreaLook2, HUB_LOC.mapAreaLook3, HUB_LOC.mapAreaLook4,
  HUB_LOC.mapAreaLook5, HUB_LOC.mapAreaLook6, HUB_LOC.mapAreaLook7];
/** The word for a view in steps of 15 degrees (TrailMapArea.view): the nearest of the eight directions. */
function lookEntry(view: number): LocEntry { return LOOK[Math.floor((view * 15 + 22.5) / 45) % 8]; }

/** The names of C# PanoramaStyle, by its number. */
const STYLE_NAMES: readonly LocEntry[] = [HUB_LOC.mapStyle0, HUB_LOC.mapStyle1, HUB_LOC.mapStyle2];

/** The card in the place of the facts: the area's own rows, and its lifts with the area of their trails; without an area (the whole mountain on
 *  screen) the map's art style and every lift, or the style alone for a mountain painted as one. A click on a lift lists the areas in the same
 *  place. Lists longer than `rows` turn pages. `sbs`: one column. */
export function AreaCard({ t, map, area, heightRem, rows, sbs, onDone }: { t: Translate; map: TrailMapState; area: TrailMapArea | undefined; heightRem: number; rows: number;
  sbs: boolean; onDone: () => void }): JSX.Element {
  const [renaming, setRenaming] = useState(false);
  const [pick, setPick] = useState("");
  const [page, setPage] = useState(0);
  const can = map.panoCanEdit === true;
  const nameOf = (id: number): string => map.panoAreas.find((a) => a.id === id)?.name ?? "";
  const lifts = map.lifts.filter((l) => !area || l.area === area.id || l.areaTop === area.id);
  const lift = lifts.find((l) => entityId(l.entity) === pick);
  const items: readonly (TrailMapLift | TrailMapArea)[] = lift ? map.panoAreas : lifts;
  const pages = Math.max(1, Math.ceil(items.length / rows)), at = Math.min(page, pages - 1);
  const show = (key: string): void => { setPick(key); setPage(0); };
  const line = (x: TrailMapLift | TrailMapArea): JSX.Element => {
    if ("id" in x) {
      const on = !!lift && lift.area === x.id && lift.areaTop === x.id;
      return (
        <Button key={x.id} focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.mapAreaLine, styles.mapAreaPick, on && styles.mapAreaPickOn) }} disabled={!can}
          onSelect={() => { if (lift && !on) hubTriggers.trailMapAreaLift(lift.entity, x.id); show(""); }}>
          <div className={styles.mapAreaText}>{x.name}</div>
        </Button>
      );
    }
    const key = entityId(x.entity), where = x.area === x.areaTop ? nameOf(x.area) : `${nameOf(x.area)}, ${nameOf(x.areaTop)}`;
    return (
      <Button key={key} focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.mapAreaLine, styles.mapAreaPick) }} disabled={!can} onSelect={() => show(key)}>
        <div className={cx(styles.mapAreaText, styles.mapAreaLift)}>{x.name}</div>
        <div className={cx(styles.mapAreaText, styles.mapAreaWhere)}>{where}</div>
        <Glyph src="Media/Glyphs/ThickStrokeArrowDown.svg" className={styles.mapAreaDown} />
      </Button>
    );
  };
  const own = area && (
      <>
        <div className={styles.mapAreaRow}>
          <div className={styles.mapAreaLabel}>{t(HUB_LOC.mapAreaName)}</div>
          {renaming && can
            ? <RenameField initial={area.name} onCommit={(text) => { setRenaming(false); hubTriggers.trailMapAreaName(area.id, text); }} onClose={() => setRenaming(false)} />
            : <div className={cx(styles.mapAreaText, styles.mapAreaWide)}>{area.name}</div>}
          <IconAct src="Media/Glyphs/Pen.svg" tip={t(HUB_LOC.mapAreaRename)} disabled={!can} onSelect={() => setRenaming(!renaming)} />
        </div>
        <div className={styles.mapAreaRow}>
          <div className={styles.mapAreaLabel}>{t(HUB_LOC.mapAreaView)}</div>
          <div className={cx(styles.mapAreaText, styles.mapAreaWide)}>{area.view >= 0 ? t(lookEntry(area.view)) : ""}</div>
          <IconAct src="Media/Glyphs/ThickStrokeArrowLeft.svg" tip={t(HUB_LOC.mapAreaLeft)} disabled={!can || area.view < 0} onSelect={() => hubTriggers.trailMapAreaTurn(area.id, false)} />
          <IconAct src="Media/Glyphs/ThickStrokeArrowRight.svg" tip={t(HUB_LOC.mapAreaRight)} disabled={!can || area.view < 0} onSelect={() => hubTriggers.trailMapAreaTurn(area.id, true)} />
        </div>
        <div className={styles.mapAreaRow}>
          <div className={styles.mapAreaLabel}>{t(HUB_LOC.mapAreaPoster)}</div>
          <ToggleAct label={t(HUB_LOC.mapAreaPicture)} on={area.poster} disabled={!can} onSelect={() => hubTriggers.trailMapAreaPoster(area.id, !area.poster)} />
        </div>
      </>
  );
  const style = STYLE_NAMES[map.panoStyle] ? map.panoStyle : 0;
  const styleLabel = <div className={cx(styles.mapAreaLabel, styles.mapStyleLabel)}>{t(HUB_LOC.mapStyle)}</div>;
  // one column is too narrow for the label beside its three chips (trailMapRules.areaListRows counts both rows)
  const look = !area && (
    <>
      {sbs && <div className={styles.mapAreaRow}>{styleLabel}</div>}
      <div className={styles.mapAreaRow}>
        {!sbs && styleLabel}
        {STYLE_NAMES.map((name, i) => (
          <Chip key={i} label={t(name)} next={i > 0} on={i === style} onSelect={() => { if (i !== style) hubTriggers.trailMapStyle(i); }} />
        ))}
      </div>
    </>
  );
  const split = map.panoAreas.length > 0;
  const buttons = (
    <div className={styles.mapAreaButtons}>
      {split ? (
        <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.actionButton, styles.mapExportButton) }} disabled={!can || !map.panoEdited} onSelect={() => hubTriggers.trailMapAreaReset()}>
          {t(HUB_LOC.mapAreaReset)}
        </Button>
      ) : <div />}
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.actionButton, styles.mapExportButton) }} onSelect={onDone}>{t(HUB_LOC.mapAreaDone)}</Button>
    </div>
  );
  const list = (
      <div className={styles.mapAreaList}>
        <div className={cx(styles.mapAreaLine, styles.mapAreaHead)}>
          <div className={cx(styles.mapAreaText, styles.mapAreaLift)}>{lift ? lift.name : t(HUB_LOC.mapAreaLift)}</div>
          {pages > 1 && (
            <>
              <IconAct src="Media/Glyphs/ThickStrokeArrowLeft.svg" tip="" disabled={at === 0} onSelect={() => setPage(at - 1)} />
              <div>{`${at + 1} / ${pages}`}</div>
              <IconAct src="Media/Glyphs/ThickStrokeArrowRight.svg" tip="" disabled={at === pages - 1} onSelect={() => setPage(at + 1)} />
            </>
          )}
          <div className={cx(styles.mapAreaText, styles.mapAreaWhere)}>{t(HUB_LOC.mapAreaArea)}</div>
        </div>
        {items.slice(at * rows, (at + 1) * rows).map(line)}
      </div>
  );
  return sbs || !area ? (
    <div className={cx(styles.mapAreaCard, styles.mapAreaCardColumn)} style={{ height: `${heightRem}rem` }}>{own}{look}{split ? list : <div className={styles.mapAreaSpace} />}{buttons}</div>
  ) : (
    <div className={styles.mapAreaCard} style={{ height: `${heightRem}rem` }}>
      <div className={styles.mapAreaOwn}>{own}<div className={styles.mapAreaSpace} />{buttons}</div>
      {list}
    </div>
  );
}

/** A click box over every name printed in the picture; a trail's number alone has the name in its tooltip. */
export function PrintedNames({ names, lifts }: { names: readonly TrailMapPanoName[]; lifts: readonly TrailMapLift[] }): JSX.Element {
  const R = PANO_REM_PER_U;
  const go = (n: TrailMapPanoName): void => {
    if (isNullEntity(n.entity)) return;
    if (n.kind === TRAIL_MAP_PANO_NAME.Trail) hubTriggers.focusRun(n.entity);
    else if (n.kind === TRAIL_MAP_PANO_NAME.Lift) hubTriggers.focusLift(n.entity, lifts.find((l) => sameEntity(l.entity, n.entity))?.top ?? n.entity);
    else hubTriggers.focusBuilding(n.entity);
  };
  return (
    <>
      {names.map((n, i) => (
        <div key={i} className={styles.panoSlot} style={{ left: `${(n.x - n.w / 2) * R}rem`, top: `${(n.y - n.h / 2) * R}rem`, width: `${n.w * R}rem`, height: `${n.h * R}rem`,
          transform: n.angle !== 0 ? `rotate(${Math.round(n.angle * 10) / 10}deg)` : undefined }}>
          <Tip tip={n.number ? n.name : undefined}>
            <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.panoHit }} onSelect={() => go(n)} />
          </Tip>
        </div>
      ))}
    </>
  );
}
