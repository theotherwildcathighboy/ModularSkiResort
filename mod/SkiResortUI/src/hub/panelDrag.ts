/*
 * src/hub/panelDrag.ts - the drag of the hub while a tool's small card shows.
 * The game's DraggablePanel puts the panel's top where the title bar's top is dragged to (DragHandle, index.js@752891): right for a panel
 * whose title bar is its top edge. The card stands at the foot of the panel's box, so every click on its title bar moved the panel down by
 * the free room above it. Here the title bar reports the box's place instead of its own.
 * Engine notes: EngineNotes/HubPanel.tsx.md
 */
import { useEffect } from "react";
import type { RefObject } from "react";

function up(e: HTMLElement | null, cls: string): HTMLElement | null {
  let at = e;
  while (at && String(at.className).indexOf(cls) < 0) at = at.parentElement;
  return at;
}

export function usePanelDrag(header: RefObject<HTMLDivElement>, card: boolean): void {
  useEffect(() => {
    const bar = up(header.current, "title-bar");
    const box = up(bar, "draggable-panel");
    if (!bar || !box) return;   // the harness has plain panels, and a game patch may rename the classes: then the game's own rule stays
    bar.getBoundingClientRect = () => {
      const r = box.getBoundingClientRect();
      box.style.marginTop = "0px";   // the drag that starts now counts from what the player sees
      return r;
    };
  }, []);
  // A card dragged to the top of the screen leaves the box's own top above it: the full panel then stands at the edge, its title bar in reach
  useEffect(() => {
    const box = up(header.current, "draggable-panel");
    if (!box) return;
    const top = parseFloat(box.style.top);   // not its rect: the game lays out a frame later, so that may hold the old margin
    box.style.marginTop = !card && top < 0 ? `${-top}px` : "0px";
  }, [card]);
}
