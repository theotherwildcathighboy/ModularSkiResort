/*
 * src/hub/Mountain.tsx - the painted mountain at the top of the Overview: the C# picture of the whole ski area, the light of the hour and the storm
 * over it, a chair or cabin row on every rope in the color of its lift's state, and on its lowest edge the words of the status block (`children`).
 * Without the picture (`on` false, nothing to paint, a failure) the words stand as on every other page. The words keep their place in the tree.
 * Panel file (gate R11): subscribes mountain$, mountainMoves$, hubMotion$ and the game's light and pause, all only while `on`.
 */
import { memo, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { time } from "cs2/bindings";
import type { Entity } from "cs2/utils";
import { MOUNTAIN_STATE, hubMotion$, mountain$, mountainMoves$, sameEntity } from "../bindings";
import type { LiftRow, MountainState } from "../bindings";
import { textScale } from "./iconKey";
import edge from "./images/mountainEdge.png";
import sun from "./images/mountainSun.png";
import { moveChairs } from "./mountainMotion";
import type { MovingLift } from "./mountainMotion";
import { chairAt, chairCounts, chairStyle, lampsOf, liftFaulty, mountainBox, mountainLight, ropeLength, ropeOf, sideOf, wayS } from "./mountainRules";
import type { Rope } from "./mountainRules";
import { cx } from "./parts";
import { reportUiError } from "./report";
import { useImageWatch } from "./TrailMap";
import styles from "./hub.module.scss";

type LiftWhys = ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number }> | null;
const NONE: readonly boolean[] = [];
/** From this many screen lines on a chair has an edge. */
const FINE_PX = 1400;

/** The clocks of the ropes, kept over a page change, by lift and area. */
const clocks = new Map<string, { turned: number; runs: boolean }>();

export function Mountain({ on, sign, lifts, whys, storm, children }: {
  on: boolean; sign: Entity | null; lifts: readonly LiftRow[]; whys: LiftWhys; storm: boolean; children: ReactNode;
}): JSX.Element {
  const [plain, setPlain] = useState(false);   // C# has no picture for this area
  const shown = on && !plain;
  const box = mountainBox(textScale());
  return (
    <div className={shown ? styles.mountain : styles.mtPlain} style={{ height: shown ? `${box.h.toFixed(1)}rem` : "auto" }}>
      {on && sign && <Picture sign={sign} lifts={lifts} whys={whys} storm={storm} zoom={box.zoom} up={box.up} plain={plain} setPlain={setPlain} />}
      <div className={shown ? styles.mtWords : styles.mtPlain}>
        {shown && <img src={edge} className={styles.mtEdge} />}
        <div className={styles.mtOver}>{children}</div>
      </div>
    </div>
  );
}

function Picture({ sign, lifts, whys, storm, zoom, up, plain, setPlain }: {
  sign: Entity; lifts: readonly LiftRow[]; whys: LiftWhys; storm: boolean; zoom: number; up: number; plain: boolean; setPlain: (v: boolean) => void;
}): JSX.Element | null {
  const m = useValue(mountain$);
  const light = mountainLight(useValue(time.lightingState$));
  const mine = sameEntity(m.sign, sign);
  const ready = mine && m.state === MOUNTAIN_STATE.shown && m.url !== "";
  const img = useImageWatch(m.url, true, ready, ready, () => reportUiError("mountain", "the picture did not load"));
  const none = mine && m.state === MOUNTAIN_STATE.none || ready && !img.shown;
  useLayoutEffect(() => { if (none !== plain) setPlain(none); }, [none, plain, setPlain]);
  const lamps = useMemo(() => lampsOf(m), [m]);
  if (none) return null;
  return (
    <div className={styles.mtStage} style={{ transform: `scale(${zoom.toFixed(4)})`, top: `${(-up).toFixed(1)}rem` }}>
      {ready && img.shown && <img key={m.url} ref={img.ref} src={m.url} onLoad={img.onLoad} onError={img.onError} className={cx(styles.mtPicture, styles.mtFade, img.loaded && styles.mtOn)} />}
      <img src={sun} className={cx(styles.mtLayer, styles.mtFade)} style={{ opacity: light.warm }} />
      <div className={cx(styles.mtLayer, styles.mtNight, styles.mtFade)} style={{ opacity: light.night }} />
      <div className={cx(styles.mtLayer, styles.mtStorm, styles.mtFade, storm && styles.mtOn)} />
      {ready && img.loaded && (
        <div className={cx(styles.mtLayer, styles.mtFade, light.lamps && styles.mtOn)}>
          {lamps.map((p, i) => <div key={i} className={styles.mtLamp} style={{ left: `${p.x.toFixed(2)}rem`, top: `${p.y.toFixed(2)}rem` }}><div className={styles.mtLampCore} /></div>)}
        </div>
      )}
      {ready && img.loaded && <Ropes m={m} lifts={lifts} whys={whys} />}
    </div>
  );
}

interface RopeLift { key: string; base: Entity; rope: Rope; index: number; count: number }

/** The chairs of every lift, and the red lamp at the foot of a lift with a fault. */
const Ropes = memo(function Ropes({ m, lifts, whys }: { m: MountainState; lifts: readonly LiftRow[]; whys: LiftWhys }): JSX.Element {
  const moves = useValue(mountainMoves$) ?? NONE;
  const motion = useValue(hubMotion$);
  const paused = useValue(time.simulationPaused$);
  const rowOf = (e: Entity): LiftRow | null => lifts.find((l) => sameEntity(l.entity, e)) ?? null;
  const types = m.lifts.map((l) => rowOf(l.entity)?.type ?? "").join("|");
  const ways = m.lifts.map((l) => wayS(rowOf(l.entity)).toFixed(1)).join("|");
  const ropes = useMemo((): RopeLift[] => {
    const type = types.split("|");
    const all = m.lifts.map((l) => ropeOf(l.pts));
    const counts = chairCounts(all.map((r) => (r ? ropeLength(r) : 0)), type.map((x) => x === "tram"));
    return all.flatMap((rope, index) => (rope && counts[index] > 0
      ? [{ key: `${m.lifts[index].entity.index}:${m.lifts[index].entity.version}`, base: m.lifts[index].entity, rope, index, count: counts[index] }] : []));
  }, [m, types]);
  const els = useRef<Record<string, HTMLElement | null>>({});
  const mover = useRef<ReturnType<typeof moveChairs> | null>(null);
  const tramAt = (i: number): boolean => types.split("|")[i] === "tram";
  useLayoutEffect(() => {
    if (!motion) return undefined;
    const way = ways.split("|");
    const moving: MovingLift[] = ropes.map((r) => ({
      rope: r.rope, wayS: Number(way[r.index]), tram: tramAt(r.index),
      chairs: Array.from({ length: r.count }, (_, k) => ({ el: els.current[`${r.key}/${k}`] ?? null, turn: 2 * k / r.count })),
    }));
    const now = moveChairs(moving, clocks, ropes.map((r) => r.key));
    mover.current = now;
    return () => { mover.current = null; now.stop(); };
  }, [motion, ropes, ways]);
  const going = ropes.map((r) => !!moves[r.index] && !paused);
  const goingKey = going.join("|");
  useEffect(() => { if (mover.current) mover.current.run(going); }, [goingKey, motion, ropes, ways]);
  return (
    <div className={cx(styles.mtLayer, window.innerHeight >= FINE_PX && styles.mtFine)}>
      {ropes.map((r) => {
        const faulty = liftFaulty(rowOf(r.base), (whys ?? []).find((w) => sameEntity(w.entity, r.base)));
        const foot = r.rope.seen[0] ? 0 : r.rope.x.length - 1;
        return (
          <div key={r.key} className={styles.mtRope}>
            {Array.from({ length: r.count }, (_, k) => {
              const p = chairAt(r.rope, 2 * k / r.count + 0.25 / r.count, sideOf(tramAt(r.index), k));
              return (
                <div key={`${k}${motion ? "m" : "s"}`} ref={(e) => { els.current[`${r.key}/${k}`] = e; }} className={cx(styles.mtChair, tramAt(r.index) && styles.mtCabin, !moves[r.index] && styles.mtStill)}
                  style={motion ? undefined : { transform: chairStyle(p.x, p.y), opacity: p.seen ? 1 : 0 }} />
              );
            })}
            {faulty && r.rope.seen[foot] && <div className={styles.mtFault} style={{ left: `${r.rope.x[foot].toFixed(2)}rem`, top: `${r.rope.y[foot].toFixed(2)}rem` }} />}
          </div>
        );
      })}
    </div>
  );
});
