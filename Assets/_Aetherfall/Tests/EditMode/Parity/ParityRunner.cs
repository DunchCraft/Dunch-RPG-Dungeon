// only readonly lookup tables are static here
#pragma warning disable UAL0010, UAL0013
// Replays the golden file recorded from the TypeScript reference (Tools/Parity/gen-golden.mjs) on the C# rules and
// compares the whole state after every command. No NUnit here, so it can also be driven from a plain console.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Aetherfall.Data;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Tests.EditMode.Parity
{
    public sealed class ParityReport
    {
        public int layouts, scenarios, commands;
        public List<string> failures = new List<string>();
    }

    public static class ParityRunner
    {
        // ---------- state text (gen-golden.mjs builds the same string) ----------
        private static string Num(double v) => Str.Num(Math.Floor(v * 10000 + 0.5) / 10000);
        private static string Num(double? v) => v.HasValue ? Num(v.Value) : "-";
        private static string Num(int? v) => v.HasValue ? Str.Num(v.Value) : "-";
        private static string Bit(bool v) => v ? "1" : "0";
        private static string Pos(Tile? p) => p.HasValue ? Num(p.Value.x) + "," + Num(p.Value.y) : "-";
        private static string Table<T>(SMap<T> map, Func<T, string> text) =>
            map == null ? "" : string.Join(";", map.Select(kv => kv.Key + "=" + text(kv.Value)));
        private static string Sorted(IEnumerable<string> items, string join)
        {
            var list = items.ToList();
            list.Sort(string.CompareOrdinal);
            return string.Join(join, list);
        }

        private static string EntityText(Entity e)
        {
            var conds = e.conditions == null ? "" : Sorted(e.conditions.Select(c => c.id + ":" + Num(c.turnsLeft)), ",");
            return string.Join("|", new[]
            {
                e.id, e.kind, e.faction, Pos(e.pos), Num(e.hp) + "/" + Num(e.maxHp), Num(e.ac), Str.Num(e.facing), Num(e.yaw), e.awareness ?? "-",
                Bit(e.hidden) + Bit(e.dead) + Bit(e.blocks) + Bit(e.lightOff) + Bit(e.disguised) + Bit(e.surprised), e.state ?? "-", conds,
                Table(e.classKit?.pools, p => Num((double)p.cur) + "/" + Num((double)p.max)), Table(e.classKit?.reactionsArmed, Bit), e.concentratingOn ?? "-",
                e.patrol == null ? "-" : Str.Num(e.patrol.index), Pos(e.investigateTile), Num(e.stealthRoll), Num(e.searchBeats), Num(e.tempHp), Sorted(e.tags, ","),
                Table(e.equipped, v => v), e.talents == null ? "" : string.Join(",", e.talents),
                e.persona == null ? "-" : e.persona.disposition + ":" + Num((double)e.persona.patience) + ":" + Bit(e.persona.challenged),
            });
        }

        public static string StateText(EngineState s)
        {
            var sb = new StringBuilder();
            sb.Append(s.rng.s).Append(' ').Append(s.mode).Append(' ').Append(s.round).Append(' ').Append(s.turn.active ?? "-").Append(' ').Append(s.seq);
            foreach (var e in s.entities.Values) sb.Append('\n').Append(EntityText(e));
            sb.Append("\nsurfaces ").Append(Table(s.surfaces, v => v.kind + ":" + Str.Num(v.turnsLeft)));
            sb.Append("\nclouds ").Append(Table(s.clouds, v => Num((double)v)));
            sb.Append("\ninventory ").Append(Table(s.inventory, v => Num((double)v)));
            sb.Append("\nstash ").Append(Table(s.stash, v => Num((double)v)));
            sb.Append("\nsearched ").Append(s.searchedRooms == null ? "" : string.Join(";", s.searchedRooms.Keys));
            sb.Append("\nlooted ").Append(s.looted == null ? "" : string.Join(";", s.looted.Keys));
            sb.Append("\nstunts ").Append(Table(s.stuntUses, v => Num((double)v)));
            var p = s.parley;
            sb.Append("\nparley ").Append(p == null ? "-" : p.npcId + " " + p.initiator + " " + string.Join(",", p.participants));
            sb.Append("\nedges ").Append(Table(s.grid.edges, e => e.kind + ":" + (e.door?.state ?? "-") + ":" + Bit(e.secret != null && e.secret.found) + ":" +
                (e.breakable == null ? "-" : Str.Num(e.breakable.hp))));
            sb.Append("\norder ").Append(string.Join(",", s.initiative.Select(i => i.id)));
            sb.Append("\nmove ").Append(Table(s.turn.moveLeft, v => Num(v)));
            sb.Append("\nres ").Append(Table(s.turn.res, r => string.Join(",", new[] { r.action, r.bonus, r.reaction, r.freeInteract, r.freeSpeech }.Select(v => Num((double)v))) + "," +
                Bit(r.disengaged) + Bit(r.dodging) + Bit(r.dashed) + Bit(r.sneakUsed) + Bit(r.guileGained) + "," + Num((double)r.extraStrikes) + "," + Bit(r.auraHit)));
            return sb.ToString();
        }

        public static uint Fnv(string text)
        {
            uint h = 0x811c9dc5;
            unchecked
            {
                foreach (var c in text) { h ^= c; h *= 0x01000193; }
            }
            return h;
        }

        private static string EventsText(List<EngineEvent> events) => string.Join(",", events.Select(e =>
            e is Ev.Rejected r ? e.type + ":" + r.reason : e is Ev.MoveRejected m ? e.type + ":" + m.reason : e.type));

        public static string LayoutText(long seed)
        {
            var l = FloorBuilder.Build(seed);
            var t = l.template;
            var lines = new List<string>
            {
                string.Join(" ", l.rooms.Select(r => r.id + "@" + Str.Num(r.x) + "," + Str.Num(r.y))),
                string.Join(" ", l.connections.Select(c => string.Join(",", Str.Num(c.from), Str.Num(c.to), Str.Num(c.x), Str.Num(c.y), c.dir, c.side, c.kind))),
            };
            lines.AddRange(t.plan);
            lines.Add(string.Join(" ", t.edges.Select(e => string.Join(",", Str.Num(e.x), Str.Num(e.y), e.dir, e.kind, e.door?.state ?? "-", e.secret != null ? "s" : "-"))));
            lines.Add(string.Join(" ", t.props.Select(p => p.id + "@" + Str.Num(p.pos.x) + "," + Str.Num(p.pos.y))));
            lines.Add(string.Join(" ", t.spawns.enemies.Select(e => (e.kind ?? "-") + "@" + Str.Num(e.x) + "," + Str.Num(e.y))));
            lines.Add(string.Join(" ", l.dressing.items.Select(p => p.asset + "@" + Num(p.x) + "," + Num(p.y))));
            lines.Add(string.Join(" ", l.dressing.lights.Select(p => Num(p.x) + "," + Num(p.y))));
            return string.Join("\n", lines);
        }

        // ---------- read-only previews ----------
        private static string R3(double v) => Str.Num(Math.Floor(v * 1000 + 0.5) / 1000);

        public static string PreviewText(EngineState s)
        {
            var all = s.entities.Values.ToList();
            var hero = all.Find(e => e.faction == "party" && Entities.IsCreature(e) && !Conditions.IsOut(e));
            var foe = all.Find(e => e.faction == "hostile" && Entities.IsCreature(e) && !e.dead);
            if (hero == null || foe == null) return "-";
            var mid = new Tile(Math.Floor((hero.pos.x + foe.pos.x) * 50 + 0.5) / 100, Math.Floor((hero.pos.y + foe.pos.y) * 50 + 0.5) / 100);
            var lines = new List<string>();
            var f = StealthPreview.AlongPath(s, hero.id, new List<Tile> { mid, foe.pos });
            lines.Add(string.Join("|", "stealth", Num(f.index), Pos(f.at), Num(f.dist), f.kind ?? "-", f.watcher ?? "-", Num(f.pp), Num(f.stealth), f.reason ?? "-",
                f.closest == null ? "-" : f.closest.watcherName + ":" + Str.Num(f.closest.pp) + ":" + Str.Num(f.closest.stealth), Bit(f.watched), Bit(f.hidden)));
            var (pct, reason) = StealthPreview.HideOdds(s, hero.id);
            lines.Add("hide " + Str.Num(pct) + " " + reason);
            var caster = all.Find(e => e.classKit?.classId == "wizard" && !Conditions.IsOut(e)) ?? hero;
            foreach (var what in new[] { "fireball", "shatter", "grease", "caltrops", "alchemist_fire", "bottled_lightning", "frost_vial", "oil_flask" })
            {
                bool item = what.Contains("_");
                var hits = AreaPreview.Hits(s, caster.id, foe.pos, item ? null : what, item ? what : null);
                lines.Add(what + " " + string.Join(",", hits.Select(a => a.id + ":" + Bit(a.friend) + Bit(a.prop))));
            }
            lines.Add("throw " + string.Join(" ", AreaPreview.ThrowTiles(s, "oil_flask", foe.pos).Select(t => Pos(t))));
            var reach = Pathfinding.ReachableTiles(s, hero.id, 6).Select(kv => (at: Str.ParseKey(kv.Key), cost: kv.Value)).OrderBy(t => t.at.y).ThenBy(t => t.at.x);
            lines.Add("reach " + string.Join(" ", reach.Select(t => Str.Num(t.at.x) + "," + Str.Num(t.at.y) + ":" + Num(t.cost))));
            lines.Add("outline " + string.Join(" ", Pathfinding.ReachOutline(Pathfinding.Field(s, hero.id, 6), 6).Select(R3)));
            var fan = Awareness.Fan(s, foe, Awareness.Context(s), new FanView { rays = 24 });
            lines.Add("fan " + R3(fan.reach) + " " + string.Join(" ", fan.rays.Select((a, i) =>
                R3(a) + "[" + string.Join(",", fan.runs[i].Select(r => R3(r.from) + "-" + R3(r.to) + r.kind[0])) + "]")));
            return string.Join("\n", lines);
        }

        // ---------- commands ----------
        private static readonly Dictionary<string, Type> Intents = typeof(In).GetNestedTypes()
            .ToDictionary(t => ((Intent)Activator.CreateInstance(t)).type, t => t, StringComparer.Ordinal);

        private static Tile ToTile(JToken j) => new Tile((double)j["x"], (double)j["y"]);

        public static Intent ReadIntent(JObject j)
        {
            var type = Intents[(string)j["type"]];
            var intent = (Intent)Activator.CreateInstance(type);
            foreach (var prop in j.Properties())
            {
                if (prop.Name == "type" || prop.Value.Type == JTokenType.Null) continue;
                var field = type.GetField(prop.Name) ?? throw new InvalidOperationException(type.Name + " has no field " + prop.Name);
                var kind = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
                object value =
                    kind == typeof(Tile) ? ToTile(prop.Value) :
                    kind == typeof(List<Tile>) ? prop.Value.Select(ToTile).ToList() :
                    kind == typeof(List<string>) ? (object)prop.Value.Select(x => (string)x).ToList() :
                    prop.Value.ToObject(kind);
                field.SetValue(intent, value);
            }
            return intent;
        }

        private static string FieldText(object v)
        {
            switch (v)
            {
                case null: return null;
                case Tile t: return Pos(t);
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case IEnumerable list: return string.Join(",", list.Cast<object>().Select(FieldText));
                default: return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public static string IntentText(Intent intent)
        {
            var parts = new List<string>();
            foreach (var f in intent.GetType().GetFields())
            {
                var text = FieldText(f.GetValue(intent));
                if (text != null) parts.Add(f.Name + "=" + text);
            }
            parts.Sort(string.CompareOrdinal);
            return intent.type + " " + string.Join(" ", parts);
        }

        // ---------- scenarios ----------
        public static EngineState Build(JObject spec)
        {
            var type = (string)spec["type"];
            long seed = (long)spec["seed"];
            if (type == "tuned")
                return Encounters.BuildTunedEncounter(RoomCatalog.Get((string)spec["room"]), new TunedOpts
                {
                    level = (int)spec["level"], partyClasses = spec["party"].Select(x => (string)x).ToList(), difficulty = (string)spec["difficulty"], seed = seed,
                    alert = (bool)spec["alert"],
                });
            if (type == "floor")
                return Encounters.BuildFloorEncounter(FloorBuilder.Build(seed), new FloorOptions
                {
                    level = (int)spec["level"], tier = (string)spec["tier"], partyMode = (string)spec["partyMode"], leadClass = (string)spec["leadClass"], seed = seed,
                });
            var opts = new EncounterOpts
            {
                level = (int?)spec["level"], partyMode = (string)spec["partyMode"], leadClass = (string)spec["leadClass"], torchLit = (bool?)spec["torchLit"],
            };
            if (type == "tavern") return Encounters.BuildTavernState(seed, opts);
            if (type == "mini") return Encounters.BuildMiniDungeon(RoomCatalog.Get((string)spec["a"]), RoomCatalog.Get((string)spec["b"]), seed, opts).state;
            return Encounters.BuildEncounter(RoomCatalog.Get((string)spec["room"]), seed, opts);
        }

        private static string Differences(JToken golden, string actual)
        {
            var expected = (string)golden["t"];
            if (expected == null) return " (regenerate with --full for the line that differs)";
            var a = expected.Split('\n');
            var b = actual.Split('\n');
            var sb = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < Math.Max(a.Length, b.Length) && shown < 6; i++)
            {
                var x = i < a.Length ? a[i] : "(none)";
                var y = i < b.Length ? b[i] : "(none)";
                if (x == y) continue;
                sb.Append("\n  reference: ").Append(x).Append("\n  port:      ").Append(y);
                shown++;
            }
            return sb.ToString();
        }

        public static ParityReport Run(string golden, string only = null)
        {
            var root = JObject.Parse(golden);
            var report = new ParityReport();
            if (only == null)
                foreach (var l in root["layouts"])
                {
                    report.layouts++;
                    var text = LayoutText((long)l["seed"]);
                    if (Fnv(text) != (uint)l["h"]) report.failures.Add("layout seed " + (long)l["seed"] + " differs" + Differences(l, text));
                }
            foreach (var sc in root["scenarios"])
            {
                var name = (string)sc["name"];
                if (only != null && name != only) continue;
                report.scenarios++;
                int index = -1;
                Intent current = null;
                try
                {
                    var store = new Store(Build((JObject)sc["spec"]));
                    var start = StateText(store.state);
                    if (Fnv("" + start) != (uint)sc["start"]["h"]) { report.failures.Add(name + ": starting state differs" + Differences(sc["start"], start)); continue; }
                    foreach (var step in sc["steps"])
                    {
                        index++;
                        current = ReadIntent((JObject)step["i"]);
                        var bot = (string)step["bot"];
                        if (bot != null)
                        {
                            var id = store.state.turn.active;
                            var mine = bot == "hero" ? HeroBot.Next(store.state, id) : MonsterAi.Next(store.state, id);
                            if (IntentText(mine) != IntentText(current))
                            {
                                report.failures.Add(name + " step " + index + ": " + bot + " bot for " + id + " chose [" + IntentText(mine) + "], reference chose [" + IntentText(current) + "]");
                                break;
                            }
                        }
                        var events = store.Dispatch(current);
                        report.commands++;
                        var text = EventsText(events) + "\n" + StateText(store.state);
                        if (Fnv(text) != (uint)step["h"])
                        {
                            report.failures.Add(name + " step " + index + ": differs after " + IntentText(current) + Differences(step, text));
                            break;
                        }
                        var preview = step["p"];
                        if (preview == null) continue;
                        var seen = PreviewText(store.state);
                        if (Fnv(seen) != (uint)preview["h"])
                        {
                            report.failures.Add(name + " step " + index + ": previews differ" + Differences(preview, seen));
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    report.failures.Add(name + " step " + index + " " + (current == null ? "" : IntentText(current)) + ": " + ex.GetType().Name + " " + ex.Message + "\n" +
                        string.Join("\n", (ex.StackTrace ?? "").Split('\n').Take(6)));
                }
            }
            return report;
        }
    }
}
