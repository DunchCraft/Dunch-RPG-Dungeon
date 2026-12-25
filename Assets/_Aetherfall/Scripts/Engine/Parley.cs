// Group parley: who can talk, the "Halt!" challenge, the approaches and their rolls, what a resolved speaker gives up,
// and the truce that covers the garrison around them.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    /// <summary>A guard who calls out, and the hero he calls to.</summary>
    public sealed class Caller { public string npc, hero; }

    public sealed class ParleyRoll
    {
        public string skill;
        public int dc, rank, repeat;
        public List<Mod> mods;
        public AdvState adv;
        public bool gift;
    }

    public sealed class ParleyPreview
    {
        /// <summary>free, freeSpeech or action</summary>
        public string cost;
        /// <summary>why this can't be said now, or null</summary>
        public string reason;
        public ParleyRoll roll;
    }

    public static class Parley
    {
        public const int Range = 8;
        /// <summary>out of doors a shout carries as far as a sentry can see</summary>
        public const int OpenRange = 12;
        public static int RangeOf(Entity n) => Bands.Of(n) != null ? OpenRange : Range;

        public static bool CanTalk(Entity n) =>
            n != null && !n.dead && !Conditions.IsOut(n) && !n.mindless && n.persona?.resolved == null &&
            (n.kind == "npc" || (n.tags?.Contains("canParley") ?? false)) && n.faction != "party";

        private static bool Bloodied(Entity n) => n.faction == "hostile" && (n.hp ?? 0) < (n.maxHp ?? 0);
        private static bool Fighting(Entity n) => n.faction == "hostile" && n.awareness == "ALERT";

        public static List<string> Participants(EngineState s, string npcId)
        {
            var list = new List<string>();
            var n = s.E(npcId);
            if (n == null || n.dead) return list;
            foreach (var e in s.entities.Values) // id order
                if (e.faction == "party" && (e.kind == "pc" || e.kind == "npc") && !e.dead && !Conditions.IsOut(e) && Grid.Span(e.pos, n.pos) <= RangeOf(n) && Los.HasLineOfSight(s, e.pos, n.pos)) list.Add(e.id);
            return list;
        }

        public static List<Entity> Nearby(EngineState s, string actor)
        {
            var a = s.E(actor);
            var list = new List<Entity>();
            if (a == null) return list;
            foreach (var n in s.entities.Values)
                if (CanTalk(n) && !Bloodied(n) && !Fighting(n) && (n.persona?.patience ?? 1) > 0 && Grid.Span(a.pos, n.pos) <= RangeOf(n) && Los.HasLineOfSight(s, a.pos, n.pos)) list.Add(n);
            return Sorting.Stable(list, (x, y) =>
            {
                int c = Grid.Span(x.pos, a.pos) - Grid.Span(y.pos, a.pos);
                return c != 0 ? c : string.CompareOrdinal(x.id, y.id);
            });
        }

        /// <summary>An unhurt guard who is still undecided calls out before drawing: once each, and only within talking range.</summary>
        public static bool WillChallenge(EngineState s, string npcId, Tile npcAt, string heroId, Tile heroAt)
        {
            Entity n = s.E(npcId), h = s.E(heroId);
            var v = n?.persona;
            return s.mode == "free_roam" && s.parley == null && n != null && h != null && !h.hidden && n.faction == "hostile" && CanTalk(n) && Conditions.CanAct(h) && !Bloodied(n) && !Fighting(n)
                   && v != null && !v.challenged && v.patience > 0 && (v.disposition == "wary" || v.disposition == "neutral") && Grid.Span(npcAt, heroAt) <= RangeOf(n)
                   && !Hailed(s, n);
        }

        /// <summary>One "Halt!" to a band: after someone of theirs has called it, the next trespass is a fight.</summary>
        private static bool Hailed(EngineState s, Entity n)
        {
            var band = Bands.Of(n);
            if (band == null) return false;
            foreach (var e in s.entities.Values)
                if (e.persona?.challenged == true && Bands.Of(e) == band) return true;
            return false;
        }

        /// <summary>The dead wait on the living: when a mindless guard spots a hero, a willing talker who also sees the hero speaks for the garrison first.</summary>
        public static string Spokesman(EngineState s, string spotter, string heroId, Tile heroAt)
        {
            string best = null;
            int near = int.MaxValue;
            foreach (var e in s.entities.Values)
            {
                if (e.id == spotter || !WillChallenge(s, e.id, e.pos, heroId, heroAt) || !Los.HasLineOfSight(s, e.pos, heroAt)) continue;
                int d = Grid.Span(e.pos, heroAt);
                if (d < near) { near = d; best = e.id; }
            }
            return best;
        }

        /// <summary>
        /// The truce of the chamber: while a parley is open in free roam, the speaker and every watcher in his chamber stop
        /// walking their rounds and do not start a fight by sight. The reference only holds the speaker and relies on its board
        /// to stop the world clock; the specification puts the rule here.
        /// </summary>
        public static bool Holds(EngineState s, string id)
        {
            if (s.mode != "free_roam" || s.parley == null) return false;
            if (id == s.parley.npcId) return true;
            Entity e = s.E(id), speaker = s.E(s.parley.npcId);
            return e != null && speaker != null && Awareness.IsWatcher(e) && Grid.RoomKeyAt(s.grid, e.pos) == Grid.RoomKeyAt(s.grid, speaker.pos);
        }

        private static int RankOf(Entity e) => e.rank == "boss" ? 3 : e.rank == "elite" ? 2 : 1;

        /// <summary>
        /// Who lays down arms when this one does: the undead of his chamber, and the living he outranks. An underling speaks only
        /// for himself while a superior (or a boss) is still standing in the same chamber.
        /// </summary>
        public static List<string> Followers(EngineState s, string leaderId)
        {
            var l = s.entities[leaderId];
            // out of doors, whoever answers for a band answers for all of it
            if (Bands.Of(l) is string band)
            {
                var all = new List<string>();
                foreach (var e in s.entities.Values)
                    if (e.id != leaderId && Entities.IsCreature(e) && e.faction == l.faction && !e.dead && Bands.Of(e) == band) all.Add(e.id);
                return all;
            }
            var room = Grid.RoomKeyAt(s.grid, l.pos);
            var mates = new List<Entity>();
            foreach (var e in s.entities.Values)
                if (e.id != leaderId && Entities.IsCreature(e) && e.faction == l.faction && !e.dead && !e.disguised && Grid.RoomKeyAt(s.grid, e.pos) == room) mates.Add(e);
            var res = new List<string>();
            if (mates.Exists(e => (CanTalk(e) || e.rank == "boss") && RankOf(e) > RankOf(l))) return res;
            foreach (var e in mates)
                if (CanTalk(e) ? RankOf(e) < RankOf(l) : e.undead) res.Add(e.id);
            return res;
        }

        /// <summary>Steel drawn on anyone who stood down: the whole band takes up arms again.</summary>
        public static void BreakTruce(Sim sim)
        {
            var s = sim.s;
            string leader = null;
            foreach (var ev in sim.events)
            {
                string hit = ev is Ev.Attacked at ? at.target : ev is Ev.Damaged dm ? dm.entity : null;
                string by = ev is Ev.Attacked at2 ? at2.attacker : ev is Ev.Damaged dm2 ? dm2.source : null;
                Entity v = hit != null ? s.E(hit) : null, a = by != null ? s.E(by) : null;
                if (v?.calmedBy != null && a != null && a.faction == "party") { leader = v.calmedBy; break; }
            }
            if (leader == null) return;
            var band = new List<string>();
            foreach (var e in s.entities.Values)
                if (e.calmedBy == leader && !e.dead) band.Add(e.id);
            foreach (var id in band)
            {
                sim.Emit(new Ev.FactionChanged { entity = id, faction = "hostile" });
                sim.Emit(new Ev.AwarenessChanged { entity = id, awareness = "ALERT", cause = "the truce was broken" });
            }
            if (band.Count > 0 && s.mode == "free_roam") Turns.StartCombat(sim, "the truce was broken", false);
            else if (band.Count > 0) Turns.JoinLateComers(sim);
        }

        /// <summary>The nearest willing guard halts the hero and the parley opens. False when no pair can actually hear each other.</summary>
        public static bool Challenge(Sim sim, List<Caller> pairs)
        {
            var s = sim.s;
            int Far(Caller p) => Grid.Span(s.entities[p.npc].pos, s.entities[p.hero].pos);
            var heard = pairs.FindAll(p => Participants(s, p.npc).Contains(p.hero));
            if (heard.Count == 0) return false;
            var pick = Sorting.Stable(heard, (a, b) =>
            {
                int c = Far(a) - Far(b);
                return c != 0 ? c : string.CompareOrdinal(a.npc, b.npc);
            })[0];
            Entity n = s.entities[pick.npc], h = s.entities[pick.hero];
            int facing = Entities.FacingFromDelta(h.pos.x - n.pos.x, h.pos.y - n.pos.y, n.facing);
            if (facing != Entities.Heading(n)) sim.Emit(new Ev.Faced { entity = pick.npc, facing = facing });
            sim.Emit(new Ev.NpcChallenged { entity = pick.npc, hero = pick.hero });
            Start(sim, pick.hero, pick.npc);
            return true;
        }

        public static void Sync(Sim sim)
        {
            var p = sim.s.parley;
            var participants = Participants(sim.s, p.npcId);
            if (participants.Count == 0) { sim.Emit(new Ev.ParleyEnded { npcId = p.npcId, outcome = "out_of_range" }); return; }
            bool same = participants.Count == p.participants.Count;
            for (int i = 0; same && i < participants.Count; i++) same = participants[i] == p.participants[i];
            if (same) return;
            var next = p.Copy();
            next.participants = participants;
            sim.Emit(new Ev.ParleyUpdated { parley = next });
        }

        public static void Start(Sim sim, string entity, string target)
        {
            var s = sim.s;
            Entity a = s.E(entity), n = s.E(target);
            void No(string msg) => sim.Reject("START_PARLEY", msg);
            if (s.parley != null) { No("Already in conversation"); return; }
            if (n == null || !CanTalk(n) || a == null || !Conditions.CanAct(a) || (n.persona?.patience ?? 1) <= 0) { No("They will not speak"); return; }
            if (Bloodied(n)) { No("They have already taken blood—too late for words"); return; }
            if (Fighting(n)) { No("Already in combat—too late for words"); return; }
            if (s.mode == "tactical" && s.turn.active != entity) { No("Wait for your turn"); return; }
            var participants = Participants(s, target);
            if (!participants.Contains(entity)) { No($"Move within {Str.Num(RangeOf(n))} tiles with line of sight"); return; }
            var v = n.persona;
            sim.Emit(new Ev.ParleyStarted
            {
                parley = new ParleyState
                {
                    npcId = target, initiator = entity, participants = participants, startedAt = s.seq + 1, voices = new SMap<int>(),
                    disposition = v?.disposition ?? "wary", patience = v?.patience ?? 2, maxPatience = v?.maxPatience ?? 2,
                    approachUses = v?.approachUses?.Copy() ?? new SMap<int>(), motiveKnown = v?.motiveKnown ?? false, giftAdvantage = v?.giftAdvantage ?? false,
                },
            });
        }

        private static readonly string[] Ladder = { "hostile", "wary", "neutral", "friendly" };

        private static int BaseDC(string disposition)
        {
            switch (disposition)
            {
                case "hostile": return 17;
                case "wary": return 14;
                case "neutral": return 12;
                default: return 10; // friendly, yielding
            }
        }

        private static string SkillOf(string approach)
        {
            switch (approach)
            {
                case "persuade": return "persuasion";
                case "deceive": return "deception";
                case "intimidate": return "intimidation";
                case "read_intent": return "insight";
                default: return null;
            }
        }

        public static readonly IReadOnlyList<string> Flasks = new[] { "oil_flask", "alchemist_fire", "bottled_lightning", "frost_vial", "smoke_bomb" };

        public static string FirstGift(EngineState s)
        {
            foreach (var k in Flasks)
                if (s.inventory.Get(k) > 0) return k;
            return null;
        }

        /// <summary>One source for both the ledger preview and the authoritative roll.</summary>
        public static ParleyPreview Preview(EngineState s, string actor, string approach, string item = null)
        {
            item = item ?? FirstGift(s);
            var p = s.parley;
            Entity a = s.entities[actor], n = s.entities[p.npcId];
            var r = s.turn.res.Get(actor);
            bool read = approach == "read_intent";
            var cost = s.mode == "free_roam" ? "free" : (read || approach == "leave") && (r?.freeSpeech ?? 0) > 0 ? "freeSpeech" : "action";
            var reason = !p.participants.Contains(actor) ? $"Move within {Str.Num(RangeOf(n))} tiles with line of sight to join this parley"
                : !Conditions.CanAct(a) ? "Unable to speak"
                : s.mode == "tactical" && s.turn.active != actor ? "Wait for your turn"
                : cost != "free" && (r == null || (cost == "freeSpeech" ? r.freeSpeech : r.action) == 0) ? "No action left this turn"
                : approach == "offer_item" && (item == null || !((IList<string>)Flasks).Contains(item) || !(s.inventory.Get(item) > 0)) ? "No flask available"
                : null;
            var skill = SkillOf(approach);
            if (skill == null) return new ParleyPreview { cost = cost, reason = reason };
            int repeat = 2 * p.approachUses.Get(approach);
            var stats = Stats.Of(n);
            int rank = n.rank == "elite" ? 2 : !read && n.rank == "boss" ? 4 : 0;
            int dc = (read ? 10 + Stats.AbilityMod(Math.Max(stats.CHA, stats.WIS)) : BaseDC(p.disposition)) + rank + repeat;
            var mods = Stats.SkillMods(a, skill);
            if (p.motiveKnown && n.persona?.bestApproach == approach) mods.Add(new Mod("Known motive", 2));
            var adv = Conditions.SelfAdv(a, "skill");
            bool gift = p.giftAdvantage && (approach == "persuade" || approach == "deceive");
            if (gift) adv.adv.Add("Offered gift");
            return new ParleyPreview { cost = cost, reason = reason, roll = new ParleyRoll { skill = skill, dc = dc, mods = mods, adv = adv, gift = gift, rank = rank, repeat = repeat } };
        }

        /// <summary>What a speaker who stands down tells: their own trap or passage, else the nearest within 10 tiles.</summary>
        private static void Reveal(Sim sim, Entity n, string by)
        {
            var s = sim.s;
            var options = new List<(string key, int d, EngineEvent ev)>();
            foreach (var t in s.entities.Values)
                if (t.trap != null && t.trap.armed && !t.trap.revealed) options.Add((t.id, Grid.Span(t.pos, n.pos), new Ev.TrapRevealed { trap = t.id, by = by }));
            foreach (var kv in s.grid.edges)
            {
                if (kv.Value?.secret == null || kv.Value.secret.found) continue;
                var parts = kv.Key.Split(',');
                int x = int.Parse(parts[0]), y = int.Parse(parts[1]);
                options.Add((kv.Key, Grid.Span(new Tile(x, y), n.pos), new Ev.EdgeRevealed { x = x, y = y, dir = parts[2] }));
            }
            var own = options.Find(o => o.key == n.persona?.revealsTrap || o.key == n.persona?.revealsEdge);
            if (own.ev != null) { sim.Emit(own.ev); return; }
            var near = Sorting.Stable(options.FindAll(o => o.d <= 10), (a, b) => a.d != b.d ? a.d - b.d : string.CompareOrdinal(a.key, b.key));
            if (near.Count > 0) sim.Emit(near[0].ev);
        }

        public static void Action(Sim sim, In.ParleyAction q)
        {
            var s = sim.s;
            string actor = q.entity, approach = q.approach;
            var a = s.E(actor);
            void No(string msg) => sim.Reject("PARLEY_ACTION", msg);
            if (s.parley == null || a == null || Array.IndexOf(Stunts.ParleyApproaches, approach) < 0) { No("Invalid conversation or approach"); return; }
            var item = q.item ?? FirstGift(s);
            var preview = Preview(s, actor, approach, item);
            if (preview.reason != null) { No(preview.reason); return; }
            var roll = preview.roll;
            var p = s.parley.Copy();
            var npcId = p.npcId;
            var n = s.entities[npcId];
            if (preview.cost != "free") sim.Emit(new Ev.ResourceSpent { entity = actor, kind = preview.cost, amount = 1 });
            p.lastSpeaker = actor;
            p.lastApproach = approach;
            p.voices[actor] = p.voices.Get(actor) + 1;
            p.approachUses[approach] = p.approachUses.Get(approach) + 1;
            p.lastOutcome = "progress";
            if (approach == "offer_item" && item != null)
            {
                sim.Emit(new Ev.InventoryChanged { item = item, count = s.inventory.Get(item) - 1 });
                p.patience = Math.Min(p.maxPatience, p.patience + 1);
                p.giftAdvantage = true;
            }
            else if (approach == "provoke_fight") p.lastOutcome = "broken";
            else if (roll != null)
            {
                var tag = new List<string> { "Parley", p.disposition, "rank +" + Str.Num(roll.rank), "repeat +" + Str.Num(roll.repeat) };
                tag.AddRange(roll.adv.adv);
                tag.AddRange(roll.adv.dis);
                var c = Stats.D20Check(sim.rng, new CheckSpec { actor = actor, kind = "skill", what = roll.skill, mods = roll.mods, dc = roll.dc, targetId = npcId, adv = roll.adv.Resolve(), ruleTag = string.Join(" · ", tag) });
                if (roll.gift) p.giftAdvantage = false;
                if (Conditions.Has(a, "inspired_help")) Conditions.Remove(sim, actor, "inspired_help");
                if (c.die == 20) c.outcome = "crit_success";
                else if (c.die == 1) c.outcome = "crit_failure";
                else c = Conditions.OfferGuidance(sim, actor, c);
                sim.Emit(new Ev.CheckRolled { check = c });
                if (c.Passed)
                {
                    if (approach == "read_intent") p.motiveKnown = true;
                    else
                    {
                        int step = Array.IndexOf(Ladder, p.disposition) + (c.die == 20 ? 2 : 1);
                        p.disposition = Ladder[Math.Min(3, step)];
                        if (p.disposition == "friendly")
                        {
                            if (approach == "intimidate") p.disposition = "yielding";
                            p.lastOutcome = "resolved";
                        }
                    }
                }
                else
                {
                    if (approach != "read_intent" || roll.repeat > 0)
                        p.patience = Math.Max(0, p.patience - (c.die == 1 && (approach == "deceive" || approach == "intimidate") ? 2 : 1));
                    p.lastOutcome = p.patience > 0 ? "rebuffed" : "broken";
                }
            }
            var prompt = q.prompt?.Trim();
            if (prompt != null && prompt.Length > 160) prompt = prompt.Substring(0, 160);
            sim.Emit(new Ev.ParleyUpdated { actor = actor, approach = approach, parley = p, prompt = prompt });
            if (approach == "leave") sim.Emit(new Ev.ParleyEnded { npcId = npcId, actor = actor, outcome = "left" });
            else if (p.lastOutcome == "broken")
            {
                var cause = approach == "provoke_fight" ? "parley turned to steel" : "parley broke down";
                sim.Emit(new Ev.ParleyEnded { npcId = npcId, actor = actor, outcome = "combat" });
                if (s.entities[npcId].faction == "neutral" && s.grid.roomId != "t00_boar_and_bone")
                    sim.Emit(new Ev.FactionChanged { entity = npcId, faction = "hostile" });
                sim.Emit(new Ev.AwarenessChanged { entity = npcId, awareness = "ALERT", cause = cause });
                Awareness.ProcessNoise(sim, s.entities[npcId].pos, 5, cause);
                if (s.mode == "free_roam") Turns.StartCombat(sim, cause, false);
                else Turns.JoinLateComers(sim);
            }
            else if (p.lastOutcome == "resolved")
            {
                n = s.entities[npcId];
                if (n.id == "bramwell" && n.persona?.resolved == null)
                {
                    var stash = s.stash.Copy();
                    stash["healing_draught_item"] = stash.Get("healing_draught_item") + 1;
                    sim.Emit(new Ev.StashChanged { stash = stash, note = "Bramwell gives you a Healing Draught" });
                }
                bool enemy = n.faction == "hostile";
                var band = enemy ? Followers(s, npcId) : new List<string>();
                sim.Emit(new Ev.FactionChanged { entity = npcId, faction = "neutral", calmedBy = enemy ? npcId : null });
                foreach (var id in band) sim.Emit(new Ev.FactionChanged { entity = id, faction = "neutral", calmedBy = npcId });
                Reveal(sim, s.entities[npcId], actor);
                sim.Emit(new Ev.ParleyEnded { npcId = npcId, actor = actor, outcome = approach == "intimidate" ? "yielded" : "stood_down", secret = s.entities[npcId].persona?.secret });
                Combat.CheckCombatOver(sim);
                Trails.Offer(sim, sim.s.entities[npcId], actor); // a band from the open road may know a quiet way in
            }
        }
    }
}
