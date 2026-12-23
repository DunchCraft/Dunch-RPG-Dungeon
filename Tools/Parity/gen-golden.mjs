// Records what the TypeScript reference does (floor layouts, bot-played fights, scripted exploration) so the C# port can
// replay the same commands and compare the state after every one.
//   node Tools/Parity/gen-golden.mjs                      writes the golden file the EditMode test reads
//   node Tools/Parity/gen-golden.mjs --full <file> [name] also keeps the full state text, for chasing a mismatch
import { writeFileSync, mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname } from 'node:path';
import { load } from './ts-loader.mjs';

const { Store } = await load('src/engine/store.ts');
const { seedRng, next, randInt } = await load('src/engine/rng.ts');
const { heroBotIntent } = await load('src/engine/heroBot.ts');
const { nextAiIntent } = await load('src/engine/basicAi.ts');
const { isOut } = await load('src/engine/conditions.ts');
const { isCreature } = await load('src/engine/entities.ts');
const { buildEncounter, buildFloorEncounter, buildMiniDungeon } = await load('src/data/encounter.ts');
const { buildTunedEncounter } = await load('src/data/encounterBudget.ts');
const { buildTavernState } = await load('src/data/rooms/tavern.ts');
const { buildFloorLayout } = await load('src/engine/floorBuilder.ts');
const { ALL_ROOMS, ROOM_BY_ID } = await load('src/data/rooms/catalog.ts');
const { stuntKeys, parleyApproaches, equipSlots } = await load('src/engine/types.ts');

const fullAt = process.argv.indexOf('--full');
const full = fullAt >= 0;
const only = full ? process.argv[fullAt + 2] : undefined;
const target = full ? process.argv[fullAt + 1]
  : fileURLToPath(new URL('../../Assets/_Aetherfall/Tests/EditMode/Parity/golden.json', import.meta.url));

// The C# rules walk every table in key order, so the reference state is re-keyed the same way between commands.
function canon(v) {
  if (Array.isArray(v)) return v.map(canon);
  if (v === null || typeof v !== 'object' || Object.getPrototypeOf(v) !== Object.prototype) return v;
  const out = {};
  for (const k of Object.keys(v).sort()) out[k] = canon(v[k]);
  return out;
}

// ---------- state text (ParityRunner.cs builds the same string) ----------
const num = v => v === undefined || v === null ? '-' : String(Math.floor(v * 10000 + 0.5) / 10000 + 0);
const bit = v => v ? '1' : '0';
const pos = p => p ? num(p.x) + ',' + num(p.y) : '-';
const table = (o, f) => Object.keys(o ?? {}).sort().map(k => k + '=' + f(o[k])).join(';');

function entityText(e) {
  const conds = (e.conditions ?? []).map(c => c.id + ':' + num(c.turnsLeft)).sort().join(',');
  return [e.id, e.kind, e.faction, pos(e.pos), num(e.hp) + '/' + num(e.maxHp), num(e.ac), e.facing, num(e.yaw), e.awareness ?? '-',
    bit(e.hidden) + bit(e.dead) + bit(e.blocks) + bit(e.lightOff) + bit(e.disguised) + bit(e.surprised), e.state ?? '-', conds,
    table(e.classKit?.pools, p => num(p.cur) + '/' + num(p.max)), table(e.classKit?.reactionsArmed, bit), e.concentratingOn ?? '-',
    num(e.patrol?.index), pos(e.investigateTile), num(e.stealthRoll), num(e.searchBeats), num(e.tempHp), [...e.tags].sort().join(','),
    table(e.equipped, String), [...e.talents ?? []].join(','),
    e.persona ? e.persona.disposition + ':' + num(e.persona.patience) + ':' + bit(e.persona.challenged) : '-'].join('|');
}
function stateText(s) {
  const lines = [[s.rng.s, s.mode, s.round, s.turn.active ?? '-', s.seq].join(' ')];
  for (const id of Object.keys(s.entities).sort()) lines.push(entityText(s.entities[id]));
  lines.push('surfaces ' + table(s.surfaces, v => v.kind + ':' + v.turnsLeft));
  lines.push('clouds ' + table(s.clouds, num));
  lines.push('inventory ' + table(s.inventory, num));
  lines.push('stash ' + table(s.stash, num));
  lines.push('searched ' + Object.keys(s.searchedRooms ?? {}).sort().join(';'));
  lines.push('looted ' + Object.keys(s.looted ?? {}).sort().join(';'));
  lines.push('stunts ' + table(s.stuntUses, num));
  lines.push('parley ' + (s.parley ? s.parley.npcId + ' ' + s.parley.initiator + ' ' + (s.parley.participants ?? []).join(',') : '-'));
  lines.push('edges ' + Object.keys(s.grid.edges).sort().map(k => {
    const e = s.grid.edges[k];
    return k + '=' + e.kind + ':' + (e.door?.state ?? '-') + ':' + bit(e.secret?.found) + ':' + num(e.breakable?.hp);
  }).join(';'));
  lines.push('order ' + (s.initiative ?? []).map(i => i.id).join(','));
  lines.push('move ' + table(s.turn.moveLeft, num));
  lines.push('res ' + table(s.turn.res, r => [r.action, r.bonus, r.reaction, r.freeInteract, r.freeSpeech].map(num).join(',') + ',' +
    bit(r.disengaged) + bit(r.dodging) + bit(r.dashed) + bit(r.sneakUsed) + bit(r.guileGained) + ',' + num(r.extraStrikes ?? 0) + ',' + bit(r.auraHit)));
  return lines.join('\n');
}
function fnv(text) {
  let h = 0x811c9dc5;
  for (let i = 0; i < text.length; i++) { h ^= text.charCodeAt(i); h = Math.imul(h, 0x01000193) >>> 0; }
  return h >>> 0;
}
const eventsText = evs => evs.map(e => e.type + (e.type === 'REJECTED' || e.type === 'MOVE_REJECTED' ? ':' + e.reason : '')).join(',');
const seal = text => full ? { h: fnv(text), t: text } : { h: fnv(text) };

// ---------- read-only previews ----------
const { previewStealthAlongPath, hideOdds } = await load('src/engine/stealthPreview.ts');
const { areaHits, throwTiles } = await load('src/engine/areaPreview.ts');
const { getReachableTiles, reachField, reachOutline } = await load('src/engine/pathfinding.ts');
const { sightFan, sightCtx } = await load('src/engine/awareness.ts');
const r3 = v => String(Math.floor(v * 1000 + 0.5) / 1000 + 0);

function previewText(s) {
  const all = Object.keys(s.entities).sort().map(k => s.entities[k]);
  const hero = all.find(e => e.faction === 'party' && isCreature(e) && !isOut(e));
  const foe = all.find(e => e.faction === 'hostile' && isCreature(e) && !e.dead);
  if (!hero || !foe) return '-';
  const mid = { x: Math.round((hero.pos.x + foe.pos.x) * 50) / 100, y: Math.round((hero.pos.y + foe.pos.y) * 50) / 100 };
  const lines = [];
  const f = previewStealthAlongPath(s, hero.id, [mid, foe.pos]);
  lines.push(['stealth', num(f.index), pos(f.at), num(f.dist), f.kind ?? '-', f.watcher ?? '-', num(f.pp), num(f.stealth), f.reason ?? '-',
    f.closest ? f.closest.watcherName + ':' + f.closest.pp + ':' + f.closest.stealth : '-', bit(f.watched), bit(f.hidden)].join('|'));
  const h = hideOdds(s, hero.id);
  lines.push('hide ' + h.pct + ' ' + h.reason);
  const caster = all.find(e => e.classKit?.classId === 'wizard' && !isOut(e)) ?? hero;
  for (const what of ['fireball', 'shatter', 'grease', 'caltrops', 'alchemist_fire', 'bottled_lightning', 'frost_vial', 'oil_flask'])
    lines.push(what + ' ' + areaHits(s, caster.id, what.includes('_') ? { item: what } : { ability: what }, foe.pos).map(a => a.id + ':' + bit(a.friend) + bit(a.prop)).join(','));
  lines.push('throw ' + throwTiles(s, 'oil_flask', foe.pos).map(pos).join(' '));
  const reach = [...getReachableTiles(s, hero.id, 6)].map(([k, c]) => { const [x, y] = k.split(',').map(Number); return { x, y, c }; }).sort((a, b) => a.y - b.y || a.x - b.x);
  lines.push('reach ' + reach.map(t => t.x + ',' + t.y + ':' + num(t.c)).join(' '));
  lines.push('outline ' + reachOutline(reachField(s, hero.id, 6), 6).map(r3).join(' '));
  const fan = sightFan(s, foe, sightCtx(s), { rays: 24 });
  lines.push('fan ' + r3(fan.reach) + ' ' + fan.rays.map((a, i) => r3(a) + '[' + fan.runs[i].map(([from, to, kind]) => r3(from) + '-' + r3(to) + kind[0]).join(',') + ']').join(' '));
  return lines.join('\n');
}

// ---------- scenarios ----------
function build(spec) {
  if (spec.type === 'tuned') return buildTunedEncounter(ROOM_BY_ID[spec.room], { level: spec.level, partyClasses: spec.party, difficulty: spec.difficulty, seed: spec.seed, alert: spec.alert });
  if (spec.type === 'floor') return buildFloorEncounter(buildFloorLayout(spec.seed), { level: spec.level, tier: spec.tier, partyMode: spec.partyMode, leadClass: spec.leadClass, seed: spec.seed });
  const opts = { level: spec.level, partyMode: spec.partyMode, leadClass: spec.leadClass, torchLit: spec.torchLit };
  if (spec.type === 'tavern') return buildTavernState(spec.seed, opts);
  if (spec.type === 'mini') return buildMiniDungeon(ROOM_BY_ID[spec.a], ROOM_BY_ID[spec.b], spec.seed, opts).state;
  return buildEncounter(ROOM_BY_ID[spec.room], spec.seed, opts);
}

function recorder(spec) {
  const st = new Store(build(spec));
  st.state = canon(st.state);
  const scenario = { name: spec.name, spec, start: seal(stateText(st.state)), steps: [] };
  const dispatch = (intent, bot) => {
    const sent = JSON.parse(JSON.stringify(intent));
    const evs = st.dispatch(intent);
    st.state = canon(st.state);
    const step = { i: sent, ...(bot ? { bot } : {}), ...seal(eventsText(evs) + '\n' + stateText(st.state)) };
    if (scenario.steps.length % 6 === 0) step.p = seal(previewText(st.state));
    scenario.steps.push(step);
    return evs;
  };
  return { st, scenario, dispatch };
}

const rejected = evs => evs.some(x => x.type === 'REJECTED' || x.type === 'MOVE_REJECTED');
const hostilesLeft = s => Object.values(s.entities).some(e => e.faction === 'hostile' && isCreature(e) && !e.dead);
const partyOut = s => Object.values(s.entities).filter(e => e.faction === 'party' && isCreature(e)).every(e => isOut(e));

/** The same loop as tools/simCore.ts runFight. */
function fight(spec) {
  const { st, scenario, dispatch } = recorder(spec);
  dispatch({ type: 'ENTER_TACTICAL' });
  for (let step = 0; step < 1500; step++) {
    if (st.state.mode !== 'tactical' || partyOut(st.state) || !hostilesLeft(st.state) || st.state.round > 25) break;
    const a = st.state.turn.active;
    if (!a) { dispatch({ type: 'END_TURN' }); continue; }
    const e = st.state.entities[a];
    let ended = false;
    for (let k = 0; k < 16; k++) {
      const party = e.faction === 'party';
      const it = party ? heroBotIntent(st.state, a) : nextAiIntent(st.state, a);
      const evs = dispatch(it, party ? 'hero' : 'foe');
      if (rejected(evs)) { if (it.type !== 'END_TURN') dispatch({ type: 'END_TURN' }); ended = true; break; }
      if (it.type === 'END_TURN' || st.state.turn.active !== a || st.state.mode !== 'tactical') { ended = true; break; }
    }
    if (!ended && st.state.turn.active === a) dispatch({ type: 'END_TURN' });
  }
  return scenario;
}

const THROWS = ['oil_flask', 'alchemist_fire', 'bottled_lightning', 'frost_vial', 'smoke_bomb'];
const ACTIONS = ['dash', 'disengage', 'dodge', 'hide', 'ready', 'torch'];

/** A sharper script for the rules a random walk rarely reaches: doing things right next to them, parley, strides. */
function errand(spec, scriptSeed, steps) {
  const { st, scenario, dispatch } = recorder(spec);
  const r = seedRng(scriptSeed);
  const pick = list => list[randInt(r, 0, list.length - 1)];
  const hundredth = v => Math.round(v * 100) / 100;
  const near = (p, spread) => ({ x: hundredth(p.x + (next(r) * 2 - 1) * spread), y: hundredth(p.y + (next(r) * 2 - 1) * spread) });
  const far = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
  for (let step = 0; step < steps; step++) {
    const s = st.state;
    const all = Object.keys(s.entities).sort().map(k => s.entities[k]);
    const heroes = all.filter(e => e.faction === 'party' && isCreature(e) && !isOut(e));
    if (!heroes.length) break;
    if (s.mode === 'tactical') {
      const active = s.entities[s.turn.active];
      if (!active || next(r) < 0.04) { dispatch({ type: 'END_COMBAT', force: true }); continue; }
      const party = active.faction === 'party';
      const it = party ? heroBotIntent(s, active.id) : nextAiIntent(s, active.id);
      const evs = dispatch(it, party ? 'hero' : 'foe');
      if (rejected(evs) && it.type !== 'END_TURN') dispatch({ type: 'END_TURN' });
      continue;
    }
    const hero = pick(heroes);
    const things = all.filter(e => (e.trap || e.tags.some(t => ['lever', 'container', 'flippable', 'movable', 'droppable', 'pullable', 'tippable'].includes(t))) && !e.dead);
    const talkers = all.filter(e => e.tags.includes('canParley') && !e.dead);
    const k = next(r);
    if (s.parley) {
      const approach = pick(parleyApproaches.filter(a => a !== 'leave' || next(r) < 0.3));
      dispatch({ type: 'PARLEY_ACTION', entity: pick(heroes).id, approach, ...(approach === 'offer_item' ? { item: pick(THROWS) } : {}) });
    } else if (k < 0.38 && things.length) {
      const thing = pick(things);
      dispatch({ type: 'MOVE', entity: hero.id, to: near(thing.pos, 1.1) });
      if (st.state.mode === 'free_roam' && far(st.state.entities[hero.id].pos, thing.pos) < 2) {
        const what = next(r);
        if (thing.tags.includes('container') && what < 0.6) dispatch({ type: 'LOOT_CONTAINER', entity: hero.id, prop: thing.id });
        else dispatch({ type: 'INTERACT_PROP', entity: hero.id, prop: thing.id, ...(what < 0.8 ? {} : { action: pick(['flip', 'toggle_lever', 'push_prop']) }) });
      }
    } else if (k < 0.50 && talkers.length) {
      const npc = pick(talkers);
      dispatch({ type: 'MOVE', entity: hero.id, to: near(npc.pos, 3) });
      if (st.state.mode === 'free_roam') dispatch({ type: 'START_PARLEY', entity: hero.id, target: npc.id });
    } else if (k < 0.68) {
      // a long walk sent in short pieces, the way the board sends a held or dragged move
      const goal = near(pick(all.filter(e => e.faction !== 'party')).pos, 2);
      let stride = 0;
      for (; stride < 8 && st.state.mode === 'free_roam'; stride++) {
        const from = st.state.entities[hero.id].pos, d = far(from, goal);
        if (d < 0.3) break;
        const t = Math.min(1, 1.25 / d);
        const evs = dispatch({ type: 'MOVE', entity: hero.id, to: { x: hundredth(from.x + (goal.x - from.x) * t), y: hundredth(from.y + (goal.y - from.y) * t) }, stride });
        if (rejected(evs)) break;
      }
    } else if (k < 0.78) dispatch({ type: 'ADVANCE_WORLD_BEAT' });
    else if (k < 0.84) dispatch({ type: 'USE_BASIC_ACTION', entity: hero.id, action: pick(['hide', 'torch']) });
    else if (k < 0.89) {
      const doors = Object.keys(s.grid.edges).sort().filter(key => s.grid.edges[key].kind === 'door');
      if (doors.length) {
        const [x, y, dir] = pick(doors).split(',');
        dispatch({ type: 'SET_DOOR', x: +x, y: +y, dir, state: pick(['open', 'closed', 'locked', 'broken']) });
      }
    } else if (k < 0.92) dispatch({ type: 'ROLL', sides: pick([4, 6, 20]), tag: 'errand' });
    else if (k < 0.94) dispatch({ type: 'START_TURN', entity: hero.id });
    else if (k < 0.96) dispatch({ type: 'SPEND_TALENT', entity: hero.id, talent: pick(talentIds.filter(id => TALENTS[id].classId === hero.classKit?.classId).concat(talentIds[0])) });
    else if (k < 0.97) dispatch({ type: 'RESET_TALENTS', entity: hero.id });
    else if (k < 0.98) { const loot = Object.keys(s.stash ?? {}).sort(); if (loot.length) dispatch({ type: 'EQUIP_ITEM', entity: hero.id, item: pick(loot) }); else dispatch({ type: 'GRANT_SAMPLE_LOOT' }); }
    else dispatch({ type: 'MOVE', entity: hero.id, to: near(pick(all).pos, 2.5) });
  }
  return scenario;
}

/** A scripted session: mostly walking the party into trouble, with every other command mixed in. */
function walk(spec, scriptSeed, steps) {
  const { st, scenario, dispatch } = recorder(spec);
  const r = seedRng(scriptSeed);
  const pick = list => list[randInt(r, 0, list.length - 1)];
  const hundredth = v => Math.round(v * 100) / 100;
  const near = (p, spread) => ({ x: hundredth(p.x + (next(r) * 2 - 1) * spread), y: hundredth(p.y + (next(r) * 2 - 1) * spread) });
  const edges = () => Object.keys(st.state.grid.edges).sort().map(k => { const [x, y, dir] = k.split(','); return { x: +x, y: +y, dir, e: st.state.grid.edges[k] }; });
  for (let step = 0; step < steps; step++) {
    const s = st.state;
    const all = Object.keys(s.entities).sort().map(k => s.entities[k]);
    const heroes = all.filter(e => e.faction === 'party' && isCreature(e) && !e.dead);
    const foes = all.filter(e => e.faction === 'hostile' && isCreature(e) && !e.dead);
    const others = all.filter(e => e.faction !== 'party' && e.kind !== 'prop' && !e.dead);
    const props = all.filter(e => e.kind === 'prop' && e.asset);
    if (!heroes.length) break;
    const tactical = s.mode === 'tactical';
    const active = tactical ? s.entities[s.turn.active] : undefined;
    const hero = active && active.faction === 'party' ? active : pick(heroes);
    const roll = next(r);
    if (tactical && (roll < 0.62 || !active || active.faction !== 'party')) {
      if (!active) { dispatch({ type: 'END_TURN' }); continue; }
      const party = active.faction === 'party';
      const it = party ? heroBotIntent(s, active.id) : nextAiIntent(s, active.id);
      const evs = dispatch(it, party ? 'hero' : 'foe');
      if (rejected(evs) && it.type !== 'END_TURN') dispatch({ type: 'END_TURN' });
      continue;
    }
    const spot = near(pick([...others, ...props, ...heroes]).pos, 2.2);
    const k = tactical ? next(r) * 0.62 + 0.38 : next(r);
    if (k < 0.30) dispatch({ type: 'MOVE', entity: hero.id, to: k < 0.04 ? near(hero.pos, 0.9) : spot });
    else if (k < 0.34) dispatch({ type: 'COMMIT_PLAN', entity: hero.id, waypoints: [near(hero.pos, 3), spot], mode: pick(['strict', 'auto_trim', 'commit_partial']) });
    else if (k < 0.38) dispatch({ type: 'ADVANCE_WORLD_BEAT' });
    else if (k < 0.45) {
      const door = edges().filter(d => d.e.kind === 'door');
      if (door.length) {
        const d = pick(door);
        if (next(r) < 0.5) dispatch({ type: 'MOVE', entity: hero.id, to: near({ x: d.x + (d.dir === 'E' ? 0.3 : 0), y: d.y + (d.dir === 'S' ? 0.3 : 0) }, 0.2) });
        else if (d.e.door.state === 'locked') dispatch({ type: 'UNLOCK_DOOR', entity: hero.id, x: d.x, y: d.y, dir: d.dir, method: pick(['pick', 'force']), via: pick(['hand', 'magic']) });
        else dispatch({ type: 'TOGGLE_DOOR', entity: hero.id, x: d.x, y: d.y, dir: d.dir, via: pick(['hand', 'magic', 'ranged']) });
      }
    } else if (k < 0.52) dispatch({ type: 'USE_BASIC_ACTION', entity: hero.id, action: pick(ACTIONS) });
    else if (k < 0.57) dispatch({ type: 'THROW_ITEM', entity: hero.id, item: pick(THROWS), at: near(pick([...others, ...heroes, ...props]).pos, 1) });
    else if (k < 0.62) { if (props.length) dispatch({ type: 'INTERACT_PROP', entity: hero.id, prop: pick(props).id, action: pick(['flip', 'toggle_lever', 'push_prop']) }); }
    else if (k < 0.68) {
      if (s.parley) {
        const approach = pick(parleyApproaches);
        dispatch({ type: 'PARLEY_ACTION', entity: hero.id, approach, ...(approach === 'offer_item' ? { item: pick(THROWS) } : {}) });
      } else if (others.length) dispatch({ type: 'START_PARLEY', entity: hero.id, target: pick(others).id });
    } else if (k < 0.75) {
      const stuntKey = pick(stuntKeys);
      const q = { type: 'RESOLVE_STUNT', actor: hero.id, prompt: 'scripted', stuntKey };
      if (next(r) < 0.6 && (others.length || props.length)) q.target = pick([...others, ...props]).id;
      if (stuntKey === 'ally_toss' && heroes.length > 1) q.allyId = pick(heroes).id;
      if (stuntKey === 'ally_toss' || stuntKey === 'vault_leap') q.destTile = near(hero.pos, 3);
      if (stuntKey === 'sensory_check' && next(r) < 0.4) q.focus = 'chest';
      dispatch(q);
    } else if (k < 0.84) {
      const kit = hero.classKit?.abilities ?? [];
      if (kit.length) {
        const ability = pick(kit);
        const foe = others.length ? pick(others) : hero;
        dispatch({ type: 'USE_ABILITY', entity: hero.id, ability, target: next(r) < 0.7 ? foe.id : pick(heroes).id, tile: near(foe.pos, 1.5), targets: [foe.id, foe.id, pick([...foes, hero]).id] });
      }
    } else if (k < 0.87) { if (foes.length) dispatch({ type: 'ATTACK', entity: hero.id, target: pick([...foes, ...props]).id }); }
    else if (k < 0.89) { if (others.length) dispatch({ type: 'SHOVE', entity: hero.id, target: pick(others).id, mode: pick(['prone', 'push']) }); }
    else if (k < 0.90) dispatch({ type: 'MAKE_NOISE', at: spot, level: randInt(r, 3, 12), label: 'a clatter' });
    else if (k < 0.91) dispatch({ type: 'SHORT_REST' });
    else if (k < 0.92) dispatch({ type: 'GRANT_SAMPLE_LOOT' });
    else if (k < 0.93) { const ids = Object.keys(s.stash ?? {}); if (ids.length) dispatch({ type: 'EQUIP_ITEM', entity: hero.id, item: pick(ids.sort()) }); }
    else if (k < 0.935) dispatch({ type: 'UNEQUIP_ITEM', entity: hero.id, slot: pick(equipSlots) });
    else if (k < 0.945) { const ids = Object.keys(s.stash ?? {}); if (ids.length) dispatch({ type: 'USE_ITEM', entity: hero.id, item: pick(ids.sort()), target: pick(heroes).id }); }
    else if (k < 0.955) { if (props.length) dispatch({ type: 'LOOT_CONTAINER', entity: hero.id, prop: pick(props).id }); }
    else if (k < 0.96) dispatch({ type: 'LEVEL_UP_PARTY' });
    else if (k < 0.97) dispatch({ type: 'SPEND_TALENT', entity: hero.id, talent: pick(talentIds) });
    else if (k < 0.975) dispatch({ type: 'STABILIZE', entity: hero.id, target: pick(heroes).id });
    else if (k < 0.98) dispatch({ type: 'HEAL', entity: hero.id, target: pick(heroes).id });
    else if (k < 0.983) dispatch({ type: 'SPECTRAL_HELP', entity: hero.id, target: pick(heroes).id });
    else if (k < 0.986) dispatch({ type: 'DELAY_TURN' });
    else if (k < 0.989) dispatch({ type: 'FACE', entity: hero.id, facing: randInt(r, 0, 7) });
    else if (k < 0.992) dispatch({ type: 'TOGGLE_REACTION', entity: hero.id, reaction: pick([...hero.classKit?.abilities ?? ['shield']]), armed: next(r) < 0.5 });
    else if (k < 0.995) dispatch({ type: 'END_COMBAT', force: true });
    else if (k < 0.997) { const d = edges().filter(x => x.e.breakable || x.e.secret); if (d.length) { const e = pick(d); dispatch(next(r) < 0.5 ? { type: 'DAMAGE_EDGE', x: e.x, y: e.y, dir: e.dir, amount: 12 } : { type: 'REVEAL_EDGE', x: e.x, y: e.y, dir: e.dir }); } }
    else dispatch(tactical ? { type: 'END_TURN' } : { type: 'ENTER_TACTICAL' });
  }
  return scenario;
}

const { TALENTS } = await load('src/data/talents.ts');
const talentIds = Object.values(TALENTS).map(t => t.id).sort();

function layoutText(seed) {
  const l = buildFloorLayout(seed);
  const t = l.template;
  return [
    l.rooms.map(r => r.id + '@' + r.x + ',' + r.y).join(' '),
    l.connections.map(c => [c.from, c.to, c.x, c.y, c.dir, c.side, c.kind].join(',')).join(' '),
    ...t.plan,
    t.edges.map(e => [e.x, e.y, e.dir, e.kind, e.door?.state ?? '-', e.secret ? 's' : '-'].join(',')).join(' '),
    t.props.map(p => p.id + '@' + p.pos.x + ',' + p.pos.y).join(' '),
    t.spawns.enemies.map(e => (e.kind ?? '-') + '@' + e.x + ',' + e.y).join(' '),
    l.dressing.items.map(p => p.asset + '@' + num(p.x) + ',' + num(p.y)).join(' '),
    l.dressing.lights.map(p => num(p.x) + ',' + num(p.y)).join(' '),
  ].join('\n');
}

const ROOMS = ALL_ROOMS.map(t => t.id);
const CLASSES = ['fighter', 'rogue', 'wizard', 'cleric'];
const FULL = ['fighter', 'rogue', 'cleric', 'wizard'];
const fightRooms = ['t04_guardhouse_barracks', 't06_pillared_crypt', 't05_flooded_cistern'];
const brackets = [[1, FULL, 'standard'], [3, FULL, 'standard'], [5, FULL, 'standard'], [1, ['fighter'], 'standard'], [3, ['wizard', 'rogue'], 'standard'], [5, ['cleric'], 'standard'], [5, FULL, 'boss']];

const layouts = [];
for (let seed = 1; seed <= 50; seed++) layouts.push({ seed, ...seal(layoutText(seed)) });

const scenarios = [];
const want = name => !only || name === only;
const add = (name, make) => { if (want(name)) scenarios.push(make(name)); };
for (let seed = 1; seed <= 50; seed++) {
  add('floor_' + seed, name => {
    const spec = { name, type: 'floor', seed, level: [1, 3, 5][seed % 3], tier: ['standard', 'hard', 'showcase'][seed % 3 === 0 ? 2 : seed % 2], partyMode: seed % 4 === 0 ? 'solo_duo' : 'full_party', leadClass: CLASSES[seed % 4] };
    return walk(spec, 5000 + seed, 60);
  });
}
brackets.forEach(([level, party, difficulty], b) => {
  for (let i = 0; i < 6; i++) add('fight_' + b + '_' + i, name => fight({ name, type: 'tuned', room: fightRooms[i % 3], level, party, difficulty, seed: 7 + i * 101 + b, alert: true }));
});
ROOMS.forEach((room, i) => {
  add('room_' + i, name => walk({ name, type: 'room', room, seed: 100 + i, level: [1, 3, 5][i % 3], partyMode: i % 5 === 4 ? 'solo_duo' : 'full_party', leadClass: CLASSES[i % 4], torchLit: i % 2 === 0 }, 9000 + i, 160));
  add('room_dark_' + i, name => walk({ name, type: 'room', room, seed: 300 + i, level: [5, 1, 3][i % 3], partyMode: 'full_party', leadClass: CLASSES[(i + 1) % 4], torchLit: false }, 12000 + i, 160));
});
for (let i = 0; i < 4; i++) add('tavern_' + i, name => walk({ name, type: 'tavern', seed: 42 + i, level: 1 + i % 2 * 2, partyMode: i === 3 ? 'solo_duo' : 'full_party', leadClass: CLASSES[i] }, 700 + i, 120));
const errands = ['t03_collapsed_corridor', 't11_trapped_gauntlet', 't08_reliquary_vault', 't06_pillared_crypt', 't04_guardhouse_barracks', 't14_ashcrown_sanctum', 't09_scriptorium_ruin', 't12_alchemical_storeroom', 't07_ashen_shrine', 't13_wardens_antechamber'];
for (let i = 0; i < 40; i++) {
  add('errand_' + i, name => errand({ name, type: 'room', room: errands[i % errands.length], seed: 2000 + i, level: [1, 3, 5][i % 3], partyMode: 'full_party', leadClass: CLASSES[i % 4], torchLit: i % 3 !== 0 }, 15000 + i, 90));
}
for (let i = 0; i < 6; i++) add('errand_tavern_' + i, name => errand({ name, type: 'tavern', seed: 90 + i, level: 3, partyMode: 'full_party', leadClass: CLASSES[i % 4] }, 16000 + i, 60));
for (let i = 0; i < 12; i++) add('errand_floor_' + i, name => errand({ name, type: 'floor', seed: 60 + i, level: [1, 3, 5][i % 3], tier: 'standard', partyMode: 'full_party', leadClass: CLASSES[i % 4] }, 17000 + i, 80));
add('mini_0', name => walk({ name, type: 'mini', a: 't06_pillared_crypt', b: 't04_guardhouse_barracks', seed: 5, level: 3, partyMode: 'full_party', leadClass: 'rogue' }, 800, 200));

mkdirSync(dirname(target), { recursive: true });
writeFileSync(target, JSON.stringify({ layouts, scenarios }));
const steps = scenarios.reduce((n, s) => n + s.steps.length, 0);
console.log(`layouts ${layouts.length}, scenarios ${scenarios.length}, commands ${steps} -> ${target}`);
