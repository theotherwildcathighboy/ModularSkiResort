/*
 * src/hub/FirstSteps.tsx - the way to the first ski day: the Welcome Sign, a lift with power, a trail, a lodge, and in a city without a skier so far
 * the first skier. A step that is done has a check mark. The first open one is the next: it alone has a button. The later ones show their price.
 * StartCard.tsx draws it before the first Welcome Sign, OverviewPage.tsx after it. The rules are overviewRules.ts. Subscribes nothing.
 */
import { Unit } from "cs2/l10n";
import { PROBLEM, POWER_CAUSE, hubTriggers } from "../bindings";
import type { BuildItem, LiftRow, ProblemRow, ResortRow } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { BUILD_ITEMS, BUILD_ITEM_ICON, findBuildItem } from "./buildItems";
import { SLOPESIDE_M, familyOfItem } from "./hubRules";
import type { BuildFamily } from "./hubRules";
import { buildOpen$, buildShown$, view$ } from "./hubState";
import { BUILD_FAMILY_NAME, HUB_FMT, HUB_LOC, LIFT_TYPE, LODGE_BUILDING } from "./hubText";
import { FIRST_LIFT_KM, FIRST_TRAIL_HA, firstLift, firstLodge, firstSteps, nextStep, skierWait, trailElsewhere } from "./overviewRules";
import type { StepKey } from "./overviewRules";
import { Act, AssetIcon, Glyph, LocText, Num, areaArg, cx, numArg, useUnits } from "./parts";
import { ProblemText } from "./StatusBlock";
import styles from "./hub.module.scss";

const ICON: Readonly<Record<StepKey, string>> = {
  sign: BUILD_ITEM_ICON.sign, lift: BUILD_ITEM_ICON.lift, trail: BUILD_ITEM_ICON.runGroomed, lodge: BUILD_ITEM_ICON.lodge, skier: "Media/Game/Icons/Tourist.svg",
};

function openFamily(f: BuildFamily): void {
  buildShown$.update(f);
  buildOpen$.update(true);
}

/** Why the lift of the open step does not carry anybody: what its power lacks, else the problem row's own words. */
function LiftWhy({ p, t }: { p: ProblemRow; t: Translate }): JSX.Element {
  if (p.code === PROBLEM.LiftNoPower) {
    if (p.detail === POWER_CAUSE.RoadDead) return <>{t(HUB_LOC.problemTipLiftNoPowerRoad)}</>;
    if (p.detail === POWER_CAUSE.WireDead) return <>{t(HUB_LOC.problemTipLiftNoPowerWire)}</>;
    if (p.detail === POWER_CAUSE.NoSupply) return <>{t(HUB_LOC.problemTipLiftNoPowerNone)}</>;
    if (p.detail === POWER_CAUSE.LowerLift) return <>{t(HUB_LOC.problemTipLiftNoPowerLower)}</>;
  }
  return <ProblemText p={p} t={t} />;
}

interface StepLook { name: JSX.Element | string; what: JSX.Element | string | null; price: number; act: { label: LocEntry; go: () => void } | null }

export function FirstSteps({ row, lifts, build, skier, problem, wait, guns, t }: {
  /** null = the city has no Welcome Sign */
  row: ResortRow | null; lifts: readonly LiftRow[]; build: readonly BuildItem[];
  /** The city waits for its first skier: the last step */
  skier: boolean;
  /** overviewRules.stepProblem, overviewRules.skierWait */
  problem: ProblemRow | null; wait: ReturnType<typeof skierWait>;
  /** What snow guns on the area's trails cost (OperationsArea.gunsCost, -1 = no offer) */
  guns: number; t: Translate;
}): JSX.Element {
  const imperial = useUnits().lengthImperial;
  const steps = firstSteps(row, lifts, build, skier), next = nextStep(steps);
  const family = (f: BuildFamily): StepLook["act"] => ({ label: BUILD_FAMILY_NAME[f], go: () => openFamily(f) });
  const look = (key: StepKey, price: number): StepLook => {
    switch (key) {
      case "sign": return { name: t(HUB_LOC.ovStepSign), what: row ? row.name : null, price, act: { label: HUB_LOC.placeSign, go: () => hubTriggers.launch("sign") } };
      case "lift": {
        const lift = firstLift(build);
        const what = problem ? <LiftWhy p={problem} t={t} />
          : lift && lifts.length === 0 ? <LocText entry={HUB_FMT.ovStepLiftWhat} args={{ TYPE: t(LIFT_TYPE[lift.type]), LEN: numArg(FIRST_LIFT_KM * 1000, Unit.Length) }} /> : null;
        // It stands and only needs power: the way to it instead of the tiles
        const act = problem && problem.code === PROBLEM.LiftNoPower ? { label: HUB_LOC.areaShow, go: () => hubTriggers.focusLift(problem.subject, problem.subjectTop) } : family("lifts");
        return { name: t(HUB_LOC.ovStepLift), what, price, act };
      }
      case "trail": return { name: t(HUB_LOC.ovStepTrail), what: trailElsewhere(row, lifts) ? t(HUB_LOC.ovStepTrailElsewhere)
        : <LocText entry={HUB_FMT.ovStepTrailWhat} args={{ AREA: areaArg(FIRST_TRAIL_HA, imperial) }} />, price, act: family("trails") };
      case "lodge": {
        const lodge = firstLodge(build), name = lodge ? LODGE_BUILDING[lodge.id] : undefined;
        return { name: <LocText entry={HUB_FMT.ovStepLodge} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />, what: name ? t(name) : null, price, act: family("lodges") };
      }
      default: {
        const pump = wait?.kind === "pump" ? findBuildItem(build, "pumpHouse") : null, home = familyOfItem("pumpHouse", BUILD_ITEMS);
        return {
          name: t(HUB_LOC.ovStepSkier), price: wait?.kind === "guns" ? guns : pump && !pump.locked && (pump.cost ?? 0) > 0 ? pump.cost ?? 0 : 0,
          // The pump house stands: its row on the Buildings page has the button that adds the snow guns
          act: pump && home ? family(home) : wait?.kind === "guns" ? { label: HUB_LOC.tileBuildings, go: () => view$.update("buildings") } : null,
          what: next !== "skier" || !wait ? null
            : wait.kind === "pump" ? t(HUB_LOC.todayWinterPump) : wait.kind === "guns" ? t(HUB_LOC.opsNoGuns)
              : wait.n === 1 ? t(HUB_LOC.ovStepNextMonth) : <LocText entry={HUB_FMT.ovStepMonths} args={{ N: numArg(wait.n, Unit.Integer) }} />,
        };
      }
    }
  };
  return (
    <>
      {/* the open ones first: the next step is on the first page at every text size */}
      {[...steps.filter((s) => !s.done), ...steps.filter((s) => s.done)].map((s) => {
        const { name, what, price, act } = look(s.key, s.price), now = s.key === next;
        return (
          <div key={s.key} data-step={s.key} className={cx(styles.lookRow, styles.stepRow, now ? styles.stepNext : !s.done && styles.stepLater)}>
            <div className={styles.stepMark}>{s.done ? <Glyph src="Media/Glyphs/Checkmark.svg" className={styles.stepCheck} /> : <div className={styles.stepOpen} />}</div>
            <AssetIcon src={ICON[s.key]} className={styles.lookIcon} />
            <div className={styles.lookText}>
              <div className={styles.lookTitle}>{name}</div>
              {(now || (s.key === "sign" && s.done)) && what && <div className={styles.lookDetail}>{what}</div>}
            </div>
            {!s.done && price > 0 && <div className={styles.stepPrice}><Num value={Math.round(price)} unit={Unit.Money} /></div>}
            {now && act && <Act label={t(act.label)} onSelect={act.go} />}
          </div>
        );
      })}
    </>
  );
}
