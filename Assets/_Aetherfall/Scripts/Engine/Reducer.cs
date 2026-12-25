// The pure state transition every peer runs. No randomness, no decisions: events carry every outcome.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Reducer
    {
        private static Resources Res(EngineState s, string id)
        {
            var r = s.turn.res.Get(id);
            if (r == null) s.turn.res[id] = r = Resources.Fresh();
            return r;
        }

        /// <summary>Changes and returns s (callers copy first when they need to keep the old state).</summary>
        public static EngineState Apply(EngineState s, EngineEvent ev)
        {
            if (ev.seq != s.seq + 1) throw new InvalidOperationException($"event seq {ev.seq} applied to state at seq {s.seq}");
            s.seq = ev.seq;
            if (ev.rng != null) s.rng = ev.rng.Copy();
            switch (ev)
            {
                case Ev.TalentsChanged x:
                {
                    var e = s.entities[x.entity];
                    foreach (var (talent, key, n) in TalentRules.PoolTalents)
                    {
                        var pool = e.classKit?.pools.Get(key);
                        if (pool == null) continue;
                        int delta = n * ((x.talents.Contains(talent) ? 1 : 0) - (TalentRules.Has(e, talent) ? 1 : 0));
                        pool.max += delta;
                        pool.cur = Math.Max(0, Math.Min(pool.max, pool.cur + delta));
                    }
                    e.talents = new List<string>(x.talents);
                    break;
                }
                case Ev.EquipmentChanged x:
                {
                    var e = s.entities[x.entity];
                    e.equipped = x.equipped.Copy();
                    e.gear = x.gear?.Copy() ?? new Gear();
                    s.stash = x.stash.Copy();
                    if (x.maxHpDelta != 0 && e.maxHp != null)
                    {
                        bool full = e.hp >= Trauma.Ceiling(e);
                        e.maxHp += x.maxHpDelta;
                        Trauma.Set(e, Trauma.Of(e));
                        e.hp = full ? Trauma.Ceiling(e) : Math.Min(Trauma.Ceiling(e), e.hp ?? 0);
                    }
                    break;
                }
                case Ev.PartyLeveled x: Campaign.Advance(s, x.level); break;
                case Ev.StashChanged x:
                    s.stash = x.stash.Copy();
                    if (x.lootedProp != null) s.looted[x.lootedProp] = true;
                    break;
                case Ev.NpcChallenged x:
                {
                    var who = s.E(x.entity)?.persona;
                    if (who != null) who.challenged = true;
                    break;
                }
                case Ev.ParleyStarted x: SetParley(s, x.parley); break;
                case Ev.ParleyUpdated x: SetParley(s, x.parley); break;
                case Ev.ParleyEnded x:
                {
                    var npc = s.E(x.npcId);
                    if (npc?.persona != null && (x.outcome == "stood_down" || x.outcome == "yielded")) npc.persona.resolved = x.outcome;
                    s.parley = null;
                    break;
                }
                case Ev.FactionChanged x:
                {
                    var npc = s.entities[x.entity];
                    npc.faction = x.faction;
                    npc.calmedBy = x.calmedBy;
                    if (x.faction == "hostile" && npc.persona != null) npc.persona.resolved = null;
                    npc.awareness = null;
                    npc.investigateTile = null;
                    break;
                }
                case Ev.InventoryChanged x: s.inventory[x.item] = x.count; break;
                case Ev.Moved x:
                {
                    if (x.path.Count == 0) break;
                    var e = s.entities[x.entity];
                    var from = e.pos;
                    e.pos = x.path[x.path.Count - 1];
                    var last = x.path.Count > 1 ? x.path[x.path.Count - 2] : from;
                    if (e.pos != last) Entities.TurnTo(e, Entities.HeadingOf(e.pos.x - last.x, e.pos.y - last.y));
                    if (s.turn.active == e.id) s.turn.moveLeft[e.id] = Math.Max(0, Quantize.Round2(s.turn.moveLeft.Get(e.id) - x.cost));
                    break;
                }
                case Ev.Door x: s.grid.edges[Str.EdgeKey(x.x, x.y, x.dir)].door.state = x.state; break;
                case Ev.EdgeBroken x: s.grid.edges[Str.EdgeKey(x.x, x.y, x.dir)] = new Edge { kind = "pillar_gap" }; s.grid.InvalidateEdges(); break;
                case Ev.EdgeRevealed x: s.grid.edges[Str.EdgeKey(x.x, x.y, x.dir)].secret.found = true; break;
                case Ev.Spawned x: s.entities[x.entity.id] = x.entity.Copy(); break;
                case Ev.Despawned x:
                    s.entities.Remove(x.entity);
                    s.initiative.RemoveAll(i => i.id == x.entity);
                    break;
                case Ev.TurnStarted x:
                {
                    s.turn.active = x.entity;
                    s.turn.moveLeft[x.entity] = x.skipped ? 0 : x.move;
                    var r = Resources.Fresh();
                    if (x.skipped) { r.action = 0; r.bonus = 0; }
                    s.turn.res[x.entity] = r;
                    break;
                }
                case Ev.TurnEnded x:
                {
                    if (x.entity != null)
                    {
                        s.turn.moveLeft.Remove(x.entity);
                        var r = s.turn.res.Get(x.entity);
                        if (r != null) { r.disengaged = false; r.dashed = false; }
                        var e = s.E(x.entity);
                        if (e != null && e.surprised) e.surprised = false;
                    }
                    s.turn.active = null;
                    break;
                }
                case Ev.StuntResolved x:
                    if (x.searched != null) (s.searchedRooms ?? (s.searchedRooms = new SMap<bool>()))[x.searched] = true;
                    if (x.resolution != "narrative_only")
                    {
                        s.stuntUses = s.stuntUses ?? new SMap<int>();
                        s.stuntUses[x.stuntKey] = s.stuntUses.Get(x.stuntKey) + 1;
                    }
                    break;
                case Ev.ModeChanged x:
                    s.stuntUses = null;
                    s.mode = x.mode;
                    if (x.mode == "free_roam")
                    {
                        s.initiative = new List<InitEntry>();
                        s.round = 0;
                        s.turn = new TurnState();
                        foreach (var e in s.entities.Values)
                        {
                            e.surprised = false;
                            e.classKit?.cooldowns?.Clear();
                            if (e.classKit != null) e.classKit.tickedRound = null;
                        }
                    }
                    break;
                case Ev.InitiativeRolled x:
                    s.initiative = x.order.ConvertAll(o => o.Copy());
                    foreach (var o in x.order)
                        if (s.turn.res.Get(o.id) == null) s.turn.res[o.id] = Resources.Fresh();
                    foreach (var id in x.surprised)
                    {
                        var e = s.E(id);
                        if (e != null) e.surprised = true;
                    }
                    break;
                case Ev.InitiativeDelayed x: s.initiative = x.order.ConvertAll(o => o.Copy()); break;
                case Ev.RoundStarted x:
                    s.round = x.round;
                    foreach (var e in s.entities.Values) e.conditions?.RemoveAll(c => c.id == "inspired_help");
                    break;
                case Ev.BasicAction x:
                {
                    var r = s.turn.res.Get(x.entity);
                    if (r != null && s.mode == "tactical")
                    {
                        if (x.viaBonus) r.bonus = Math.Max(0, r.bonus - 1);
                        else r.action = Math.Max(0, r.action - 1);
                    }
                    if (r != null && x.action == "disengage") r.disengaged = true;
                    if (r != null && x.action == "dodge") r.dodging = true;
                    if (x.action == "dash")
                    {
                        if (r != null) r.dashed = true;
                        s.turn.moveLeft[x.entity] = s.turn.moveLeft.Get(x.entity) + x.extraMove;
                    }
                    break;
                }
                case Ev.HiddenChanged x:
                {
                    var e = s.entities[x.entity];
                    e.hidden = x.hidden;
                    e.stealthRoll = x.hidden ? x.stealth : null;
                    break;
                }
                case Ev.AwarenessChanged x:
                {
                    var e = s.entities[x.entity];
                    e.awareness = x.awareness;
                    e.searchBeats = 0;
                    if (x.investigateTile != null) e.investigateTile = x.investigateTile;
                    else if (x.awareness != "SUSPICIOUS") e.investigateTile = null;
                    break;
                }
                case Ev.SearchRolled x:
                    if (x.trap != null)
                    {
                        var t = s.E(x.trap)?.trap;
                        if (t != null && !t.rolledBy.Contains(x.by)) t.rolledBy.Add(x.by);
                    }
                    if (x.edge != null)
                    {
                        var sec = s.grid.edges.Get(x.edge)?.secret;
                        if (sec != null)
                        {
                            sec.rolledBy = sec.rolledBy ?? new List<string>();
                            if (!sec.rolledBy.Contains(x.by)) sec.rolledBy.Add(x.by);
                        }
                    }
                    break;
                case Ev.TrapRevealed x:
                {
                    var t = s.E(x.trap)?.trap;
                    if (t != null) t.revealed = true;
                    break;
                }
                case Ev.TrapTriggered x:
                {
                    var t = s.E(x.trap)?.trap;
                    if (t != null) t.revealed = true;
                    break;
                }
                case Ev.OpportunityAttack x:
                {
                    var r = Res(s, x.attacker);
                    r.reaction = Math.Max(0, r.reaction - 1);
                    break;
                }
                case Ev.Damaged x:
                {
                    var e = s.E(x.entity);
                    if (e == null) break;
                    if (x.temp != 0) e.tempHp = Math.Max(0, (e.tempHp ?? 0) - x.temp);
                    if (e.kind == "prop") { e.hp = Math.Max(0, (e.hp ?? 0) - x.amount); break; }
                    if (e.hp != null)
                    {
                        int lost = Math.Min(e.hp.Value, x.amount);
                        e.hp = Math.Max(0, e.hp.Value - x.amount);
                        if (lost > 0 && Trauma.Applies(e)) Trauma.Set(e, Trauma.Of(e) + Trauma.From(lost));
                    }
                    break;
                }
                case Ev.ConditionAdded x:
                {
                    var e = s.E(x.entity);
                    if (e == null) break;
                    e.conditions = e.conditions ?? new List<ConditionState>();
                    var c = new ConditionState { id = x.condition, turnsLeft = x.turnsLeft, sourceId = x.sourceId };
                    int i = e.conditions.FindIndex(y => y.id == x.condition);
                    if (i >= 0) e.conditions[i] = c; else e.conditions.Add(c);
                    if (x.condition == "stunned")
                    {
                        var r = s.turn.res.Get(e.id);
                        if (r != null && s.turn.active == e.id) { r.action = 0; r.bonus = 0; s.turn.moveLeft[e.id] = 0; }
                    }
                    break;
                }
                case Ev.ConditionRemoved x:
                {
                    var e = s.E(x.entity);
                    e?.conditions?.RemoveAll(c => c.id == x.condition);
                    if (e != null && e.concentratingOn == x.condition) e.concentratingOn = null;
                    break;
                }
                case Ev.ConditionTick x:
                {
                    var e = s.E(x.entity);
                    if (e?.conditions == null) break;
                    var kept = new List<ConditionState>();
                    foreach (var c in e.conditions)
                    {
                        var n = c.Copy();
                        if (n.turnsLeft != null) n.turnsLeft--;
                        if (n.turnsLeft != null ? n.turnsLeft > 0 : n.id != "stunned") kept.Add(n);
                    }
                    e.conditions = kept;
                    // concentration spells tracked as a timed condition on the caster run their course here
                    if (e.concentratingOn == "spirit_guardians" && !kept.Exists(c => c.id == e.concentratingOn)) e.concentratingOn = null;
                    break;
                }
                case Ev.ResourceSpent x:
                {
                    if (x.kind == "move") { s.turn.moveLeft[x.entity] = Math.Max(0, Quantize.Round2(s.turn.moveLeft.Get(x.entity) - x.amount)); break; }
                    var r = Res(s, x.entity);
                    int n = (int)x.amount;
                    switch (x.kind)
                    {
                        case "action": r.action = Math.Max(0, r.action - n); break;
                        case "bonus": r.bonus = Math.Max(0, r.bonus - n); break;
                        case "reaction": r.reaction = Math.Max(0, r.reaction - n); break;
                        case "freeInteract": r.freeInteract = Math.Max(0, r.freeInteract - n); break;
                        case "freeSpeech": r.freeSpeech = Math.Max(0, r.freeSpeech - n); break;
                        default: throw new InvalidOperationException("unknown resource " + x.kind);
                    }
                    break;
                }
                case Ev.Healed x:
                {
                    var e = s.E(x.entity);
                    if (e == null) break;
                    e.hp = Math.Max(e.hp ?? 0, Math.Min(Trauma.Ceiling(e), (e.hp ?? 0) + x.amount));
                    if (e.hp > 0 && e.conditions != null)
                    {
                        e.conditions.RemoveAll(c => c.id == "downed" || c.id == "stabilized");
                        e.deathSaves = null;
                    }
                    break;
                }
                case Ev.Downed x:
                {
                    var e = s.entities[x.entity];
                    e.hp = 0;
                    e.deathSaves = new DeathSaves();
                    e.conditions = e.conditions ?? new List<ConditionState>();
                    foreach (var id in new[] { "downed", "prone" })
                        if (!e.conditions.Exists(c => c.id == id)) e.conditions.Add(new ConditionState { id = id });
                    if (s.turn.active == e.id)
                    {
                        s.turn.moveLeft[e.id] = 0;
                        var r = s.turn.res.Get(e.id);
                        if (r != null) { r.action = 0; r.bonus = 0; }
                    }
                    break;
                }
                case Ev.DeathSave x: s.entities[x.entity].deathSaves = new DeathSaves { pass = x.pass, fail = x.fail }; break;
                case Ev.BecameShade x:
                {
                    var e = s.entities[x.entity];
                    e.conditions = new List<ConditionState> { new ConditionState { id = "shade" } };
                    e.blocks = false;
                    e.deathSaves = null;
                    e.hidden = false;
                    e.stealthRoll = null;
                    break;
                }
                case Ev.Died x:
                {
                    var e = s.entities[x.entity];
                    e.dead = true; e.hp = 0; e.blocks = false; e.hidden = false;
                    e.conditions = new List<ConditionState>();
                    if (!e.tags.Contains("corpse")) e.tags.Add("corpse");
                    break;
                }
                case Ev.SurfaceChanged x:
                    foreach (var c in x.changes)
                    {
                        if (c.surface != null) s.surfaces[c.key] = c.surface.Copy();
                        else s.surfaces.Remove(c.key);
                    }
                    if (x.clouds != null)
                        foreach (var c in x.clouds) s.clouds[c.key] = Math.Max(s.clouds.Get(c.key), c.turns);
                    break;
                case Ev.SurfacesTicked _: Surfaces.Tick(s); break;
                case Ev.PropState x:
                {
                    var p = s.entities[x.prop];
                    if (x.state != null) p.state = x.state;
                    if (x.tags != null) p.tags = new List<string>(x.tags);
                    if (x.pos != null) p.pos = x.pos.Value;
                    if (x.blocks != null) p.blocks = x.blocks.Value;
                    if (x.facing != null) p.facing = x.facing.Value;
                    if (x.state == "broken" || x.state == "exploded") p.opaque = false;
                    break;
                }
                case Ev.TrapDisarmed x:
                {
                    var t = s.E(x.trap)?.trap;
                    if (t != null) { t.armed = false; t.revealed = true; }
                    break;
                }
                case Ev.Shoved x: s.entities[x.target].pos = x.to; break;
                case Ev.ItemUsed x: s.inventory[x.item] = Math.Max(0, s.inventory.Get(x.item) - 1); break;
                case Ev.PoolSet x:
                {
                    var pl = s.E(x.entity)?.classKit?.pools.Get(x.pool);
                    if (pl != null) pl.cur = x.cur;
                    break;
                }
                case Ev.ReactionArmed x:
                {
                    var k = s.E(x.entity)?.classKit;
                    if (k != null) k.reactionsArmed[x.reaction] = x.armed;
                    break;
                }
                case Ev.Faced x:
                {
                    var e = s.E(x.entity);
                    if (e != null) Entities.TurnTo(e, x.facing);
                    break;
                }
                case Ev.TurnFlag x:
                {
                    var r = Res(s, x.entity);
                    switch (x.flag)
                    {
                        case "sneakUsed": r.sneakUsed = true; break;
                        case "guileGained": r.guileGained = true; break;
                        case "auraHit": r.auraHit = true; break;
                        default: throw new InvalidOperationException("unknown turn flag " + x.flag);
                    }
                    break;
                }
                case Ev.Teleported x: s.entities[x.entity].pos = x.to; break;
                case Ev.Jumped x:
                {
                    var e = s.entities[x.entity];
                    if (x.to != e.pos) Entities.TurnTo(e, Entities.HeadingOf(x.to.x - e.pos.x, x.to.y - e.pos.y));
                    e.pos = x.to;
                    break;
                }
                case Ev.CooldownSet x:
                {
                    var k = s.E(x.entity)?.classKit;
                    if (k == null) break;
                    k.cooldowns = k.cooldowns ?? new SMap<int>();
                    if (x.turns > 0) k.cooldowns[x.ability] = x.turns; else k.cooldowns.Remove(x.ability);
                    break;
                }
                case Ev.CooldownsTicked x:
                {
                    var k = s.E(x.entity)?.classKit;
                    if (k?.cooldowns == null) break;
                    k.tickedRound = s.round;
                    foreach (var key in k.cooldowns.KeyList())
                        if (--k.cooldowns[key] <= 0) k.cooldowns.Remove(key);
                    break;
                }
                case Ev.TraumaSet x:
                {
                    var e = s.E(x.entity);
                    if (e != null) Trauma.Set(e, x.trauma);
                    break;
                }
                case Ev.TempHp x:
                {
                    var e = s.entities[x.entity];
                    e.tempHp = Math.Max(e.tempHp ?? 0, x.amount);
                    break;
                }
                case Ev.StrikesLeft x: Res(s, x.entity).extraStrikes = x.left; break;
                case Ev.Concentration x:
                {
                    var e = s.E(x.entity);
                    if (e != null) e.concentratingOn = x.ability;
                    break;
                }
                case Ev.SummonTick x:
                {
                    var e = s.E(x.entity);
                    if (e?.summon != null) e.summon.turnsLeft -= 1;
                    break;
                }
                case Ev.Revealed x:
                {
                    var e = s.E(x.entity);
                    if (e != null) { e.disguised = false; e.name = x.name; }
                    break;
                }
                case Ev.Rested x:
                    if (x.kind == "long_rest") s.shortRestsUsed = 0;
                    else s.shortRestsUsed++;
                    foreach (var e in s.entities.Values)
                    {
                        var k = e.classKit;
                        if (k == null) continue;
                        k.cooldowns?.Clear();
                        if (Trauma.Applies(e)) e.trauma = null;
                        foreach (var p in k.pools.Values)
                            if (p.refresh == "short_rest" || (x.kind == "long_rest" && p.refresh == "long_rest")) p.cur = p.max;
                        if (x.kind == "long_rest") k.hdSpent = false;
                        else if (s.shortRestsUsed >= Abils.MaxShortRests && x.hdSpent != null && x.hdSpent.Contains(e.id)) k.hdSpent = true;
                    }
                    break;
                case Ev.PatrolAdvanced x:
                {
                    var p = s.E(x.entity)?.patrol;
                    if (p != null) p.index = x.index;
                    break;
                }
                case Ev.Glimpsed x:
                {
                    var e = s.E(x.entity);
                    if (e != null) e.glimpsedBy = x.by?.Copy();
                    break;
                }
                case Ev.SearchTick x:
                {
                    var e = s.E(x.entity);
                    if (e != null) e.searchBeats = x.beats;
                    break;
                }
                case Ev.LightToggled x:
                {
                    var e = s.E(x.entity);
                    if (e != null) e.lightOff = !x.on;
                    var r = s.turn.res.Get(x.entity);
                    if (r != null && s.mode == "tactical") r.freeInteract = Math.Max(0, r.freeInteract - 1);
                    break;
                }
                // Attacked, ReactionUsed, AbilityUsed, SpellCountered, Rolled, MoveRejected, Rejected, CheckRolled, Noise: a record only
            }
            return s;
        }

        private static void SetParley(EngineState s, ParleyState incoming)
        {
            var p = s.parley = incoming.Copy();
            var npc = s.entities[p.npcId];
            if (npc.persona == null) return;
            npc.persona.disposition = p.disposition;
            npc.persona.patience = p.patience;
            npc.persona.motiveKnown = p.motiveKnown;
            npc.persona.approachUses = p.approachUses.Copy();
            npc.persona.giftAdvantage = p.giftAdvantage;
        }
    }
}
