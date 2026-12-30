/*
 * src/hub/HubHeader.tsx - the panel's title bar: `‹ [name ▾] ›` and "Trail map", or the plain title.
 * The name button toggles hubState.areaListOpen$. HubPanel draws the list (AreaList.tsx) as an overlay in our body (no Portal). Rename and the
 * way to the sign are in that list, History is behind the season page and the status line.
 * selectResort goes to C#, which may refuse: the UI never assumes, it waits for the pushed value.
 * A hidden arrow keeps its space (visibility hidden), so the row never shifts.
 * Every button stops mousedown (the Panel title bar is a drag handle) and passes focusKey={FOCUS_DISABLED} (rule R15).
 */
import type { MouseEvent, ReactNode } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { hubTriggers, resorts$, selectedResort$ } from "../bindings";
import { LOC, useT } from "../l10n";
import type { Translate } from "../l10n";
import { areaListOpen$ } from "./hubState";
import { HUB_LOC } from "./hubText";
import { Glyph, Tip, TipLines, cx } from "./parts";
import { StarCount } from "./ResortStars";
import { useTrailMapOpen } from "./TrailMap";
import { currentResort, resortEntries, stepResort } from "./resortData";
import styles from "./hub.module.scss";

function noDrag(e: MouseEvent): void {
  e.preventDefault();
  e.stopPropagation();
}

/* The contract-mismatch / no-resort title. */
export function PlainTitle(): JSX.Element {
  const t = useT();
  return <span className={styles.plainTitle}>{t(LOC.title)}</span>;
}

export interface HeaderButtonProps {
  src: string;
  tip: ReactNode;
  onSelect: () => void;
  hidden?: boolean;
}

/* An icon button of the title bar: never starts a drag. `hidden` keeps its space. */
function HeaderButton({ src, tip, onSelect, hidden }: HeaderButtonProps): JSX.Element {
  return (
    <Tip tip={hidden ? undefined : tip}>
      <Button
        variant="icon"
        src={src}
        tinted
        focusKey={FOCUS_DISABLED}
        className={cx(styles.headerButton, hidden && styles.hiddenKeepSpace)}
        onMouseDown={noDrag}
        onSelect={() => {
          if (!hidden) onSelect();
        }}
      />
    </Tip>
  );
}

/* The area name as a plain text button with a chevron. A click opens or closes the AreaList overlay. The Tip is always there (`off`
 * while the list is open or the area is linked): a Tip that came and went remounted the button when the list opened. */
function AreaNameButton({ name, sign, unlinked, t }: { name: string; sign: Entity; unlinked: boolean; t: Translate }): JSX.Element {
  const open = useValue(areaListOpen$);
  return (
    <Tip tip={<TipLines lines={[t(HUB_LOC.unlinkedEntry), t(HUB_LOC.unlinkedHint)]} />} off={open || !unlinked}>
      <Button
        focusKey={FOCUS_DISABLED}
        theme={{ button: cx(styles.areaName, open && styles.areaNameOpen) }}
        onMouseDown={noDrag}
        onSelect={() => areaListOpen$.update(!areaListOpen$.value)}
      >
        <div className={cx(styles.areaNameText, unlinked && styles.warnText)}>{name}</div>
        {!unlinked && <StarCount sign={sign} />}
        <Glyph src={open ? "Media/Glyphs/ThickStrokeArrowUp.svg" : "Media/Glyphs/ThickStrokeArrowDown.svg"} className={styles.areaChevron} />
      </Button>
    </Tip>
  );
}

export function HubHeader(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const mapOpen = useTrailMapOpen();

  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const row = cur.row;
  if (!row || (cur.index < 0 && e.entries.length === 0)) return <PlainTitle />;

  const single = e.entries.length < 2;
  const name = cur.isUnlinked ? t(HUB_LOC.unlinkedShort) : row.name;   // The short form fits the header at text scale 1 (layout-check.js checkOne)

  const go = (step: number): void => {
    const to = stepResort(e, cur, step);
    if (to) hubTriggers.selectResort(to);
  };

  // The pager is one centered group: both arrows hug the name, flexible spaces on both sides
  return (
    <div className={styles.switcher}>
      <div className={styles.switcherSpace} />
      <HeaderButton src="Media/Glyphs/ThickStrokeArrowLeft.svg" tip={t(HUB_LOC.resortPrev)} hidden={single} onSelect={() => go(-1)} />
      <AreaNameButton name={name} sign={row.sign} unlinked={cur.isUnlinked} t={t} />
      <HeaderButton src="Media/Glyphs/ThickStrokeArrowRight.svg" tip={t(HUB_LOC.resortNext)} hidden={single} onSelect={() => go(1)} />
      <div className={styles.switcherSpace} />
      {/* Lit while the trail map is open (trailMap.open, which C# owns): the button, the hotkey and the map's own close all follow it. */}
      <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.headerWords, mapOpen && styles.buttonOn)} selected={mapOpen}
        onMouseDown={noDrag} onSelect={() => hubTriggers.trailMapOpen(!mapOpen)}>
        {t(HUB_LOC.mapOpen)}
      </Button>
    </div>
  );
}
