// Lets Node 24 import the TypeScript reference directly (read-only): extensionless imports resolve to .ts and the
// types are stripped on load. Nothing is written into the reference folder and no packages are needed.
import { registerHooks, stripTypeScriptTypes } from 'node:module';
import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { resolve as join } from 'node:path';

export const REFERENCE = process.env.AETHERFALL_SOURCE ?? 'G:/My Drive/Dunch Website/Aetherfall Source';

// Two deliberate rule differences from the reference, both asked for by the rewrite plan and both patched in memory only,
// so that recorded runs and the port agree on them. First: the plan fixes coordinates to C#'s Math.Round (halves go to even),
// where the reference rounds halves up.
const HALF_UP = 'export const round2 = (v: number) => Math.round(v * 100) / 100 + 0;';
const HALF_EVEN = 'export const round2 = (v: number) => { const x = v * 100, f = Math.floor(x), d = x - f; return (d > 0.5 || (d === 0.5 && f % 2 !== 0) ? f + 1 : f) / 100 + 0; };';
function specRounding(text) {
  if (!text.includes(HALF_UP)) throw new Error('round2 in the reference has changed; update ts-loader.mjs');
  return text.replace(HALF_UP, HALF_EVEN);
}

// Second: while a parley is open, the other watchers in the speaker's chamber hold too (no patrol, no fight by sight).
// The reference holds only the speaker.
function swap(text, from, to, file) {
  if (!text.includes(from)) throw new Error(file + ' in the reference has changed; update ts-loader.mjs');
  return text.replace(from, to);
}
const HOLDS = `
import { roomKeyAt as chamberOf } from './grid';
export const holds = (s, id) => {
  if (s.mode !== 'free_roam' || !s.parley) return false;
  if (id === s.parley.npcId) return true;
  const e = s.entities[id], n = s.entities[s.parley.npcId];
  return !!e && !!n && isWatcher(e) && chamberOf(s.grid, e.pos) === chamberOf(s.grid, n.pos);
};
`;
const chamberTruce = {
  '/src/engine/awareness.ts': text => swap(text, "if (sim.s.mode === 'free_roam' && sim.s.parley?.npcId === obsId) return null;",
    'if (holds(sim.s, obsId)) return null;', 'awareness.ts') + HOLDS,
  '/src/engine/patrol.ts': text => swap(swap(text, "import { isWatcher } from './awareness';", "import { isWatcher, holds } from './awareness';", 'patrol.ts'),
    'if (!isWatcher(e)) continue;', 'if (!isWatcher(e) || holds(s, id)) continue;', 'patrol.ts'),
};

registerHooks({
  resolve(specifier, context, next) {
    if (specifier.startsWith('.') && context.parentURL && !/\.[cm]?[jt]s$/.test(specifier)) {
      const base = new URL(specifier, context.parentURL);
      for (const tail of ['.ts', '/index.ts']) {
        const url = new URL(base.href + tail);
        if (existsSync(fileURLToPath(url))) return { url: url.href, format: 'module-typescript', shortCircuit: true };
      }
    }
    return next(specifier, context);
  },
  // 'transform' rather than the default strip: the reference uses constructor parameter properties.
  load(url, context, next) {
    if (!url.endsWith('.ts')) return next(url, context);
    let text = readFileSync(fileURLToPath(url), 'utf8');
    if (url.endsWith('/src/engine/types.ts')) text = specRounding(text);
    for (const [file, patch] of Object.entries(chamberTruce)) if (url.endsWith(file)) text = patch(text);
    const source = stripTypeScriptTypes(text, { mode: 'transform' });
    return { format: 'module', source, shortCircuit: true };
  },
});

export const load = rel => import(pathToFileURL(join(REFERENCE, rel)).href);
