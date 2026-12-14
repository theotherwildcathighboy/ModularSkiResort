// focus-game.mjs: brings Cities2 to the front before a long run at speed, through focus-game.ps1 (the one script that does it).
// An unfocused game runs the sim at about a quarter of the asked speed, so a soak at 8x would take about four times as long.
// A failure is a printed line, never a stop: the run still works, only slower. soak.mjs and the sheet.mjs soak step call it.
import { execFileSync } from 'node:child_process';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

/** Runs focus-game.ps1 and returns its line (a failure line names the slow sim). */
export function focusGame() {
    const ps1 = join(dirname(fileURLToPath(import.meta.url)), 'focus-game.ps1');
    try {
        return execFileSync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ps1], { encoding: 'utf8' }).trim();
    } catch (e) {
        const out = String(e.stdout || '').trim() || `focus-game: ${String(e.message).split('\n')[0]}`;
        return `${out} (the run goes on; an unfocused game runs the sim at about a quarter of the speed)`;
    }
}
