// Plain commands ("end turn", "open door", "attack goblin") go straight to the rules, with no model involved.
using System.Linq;
using System.Text.RegularExpressions;
using Aetherfall.Engine;
using Grid = Aetherfall.Engine.Grid;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.AI
{
    public static class FastCommandParser
    {
        /// <summary>The intent this text plainly asks for, or null.</summary>
        public static Intent Parse(string text, EngineState s, string entity)
        {
            var a = s.E(entity);
            if (a == null) return null;
            var cmd = Regex.Replace((text ?? "").Trim().ToLowerInvariant(), @"\s+", " ");
            if (cmd.StartsWith("cast ")) cmd = cmd.Substring(5);
            if (cmd == "short rest") return new In.ShortRest();
            if (cmd == "end turn" || cmd == "wait")
                return cmd == "wait" && s.mode == "free_roam" ? new In.AdvanceWorldBeat() : (Intent)new In.EndTurn();
            if (Regex.IsMatch(cmd, "^(hide|dash|disengage|dodge|ready|torch)$")) return new In.UseBasicAction { entity = entity, action = cmd };
            if (Regex.IsMatch(cmd, "^(light|douse) torch$") && a.lightOff == cmd.StartsWith("light")) return new In.UseBasicAction { entity = entity, action = "torch" };

            if (Regex.IsMatch(cmd, @"^(pick (the )?lock|(unlock|force|bash|smash|break|kick)( down| in)? (the )?door)$"))
            {
                var method = Regex.IsMatch(cmd, "^(force|bash|smash|break|kick)") ? "force" : "pick";
                var locks = Sorting.Stable(s.grid.edges.Where(kv => kv.Value.kind == "door" && kv.Value.door?.state == "locked").Select(kv => Edge(kv.Key))
                        .Where(e => Grid.AtDoorway(s.grid, a.pos, e.x, e.y, e.dir)),
                    (l, r) => Grid.DoorDistance(a.pos, l.x, l.y, l.dir).CompareTo(Grid.DoorDistance(a.pos, r.x, r.y, r.dir)));
                if (locks.Count == 0) return null;
                var (x, y, dir) = locks[0];
                return new In.UnlockDoor { entity = entity, x = x, y = y, dir = dir, method = method };
            }

            var move = Regex.Match(cmd, "^(open|close) (the )?door$");
            if (move.Success)
                foreach (var kv in s.grid.edges)
                {
                    var (x, y, dir) = Edge(kv.Key);
                    if (kv.Value.door?.state == (move.Groups[1].Value == "open" ? "closed" : "open") && Grid.AtDoorway(s.grid, a.pos, x, y, dir))
                        return new In.ToggleDoor { entity = entity, x = x, y = y, dir = dir };
                }

            if (Regex.IsMatch(cmd, "^(open|loot) (the )?chest$"))
            {
                var box = Sorting.Stable(s.entities.Values.Where(e => Equipment.ContainerProp(e) && !e.dead && !(s.looted?.Get(e.id) ?? false)),
                    (l, r) => Grid.Span(l.pos, a.pos) - Grid.Span(r.pos, a.pos)).FirstOrDefault();
                if (box != null && Combat.DistTo(a, box) <= 1) return new In.LootContainer { entity = entity, prop = box.id };
            }

            var nearby = Sorting.Stable(s.entities.Values.Where(e => !e.dead && e.id != entity), (l, r) => Grid.Span(l.pos, a.pos) - Grid.Span(r.pos, a.pos));
            if (Regex.IsMatch(cmd, @"^(pull|use) (the )?lever$|^flip (the )?table$"))
            {
                var flip = cmd.StartsWith("flip");
                var p = nearby.Find(e => e.kind == "prop" && Combat.DistTo(a, e) <= 1 && e.tags.Contains(flip ? "flippable" : "lever"));
                if (p != null) return new In.InteractProp { entity = entity, prop = p.id, action = flip ? "flip" : "toggle_lever" };
            }

            Entity Target(string name) => string.IsNullOrEmpty(name) ? null
                : nearby.Find(e => e.kind != "prop" && ((e.name ?? "").ToLowerInvariant() == name || e.id.ToLowerInvariant() == name))
                  ?? nearby.Find(e => e.kind != "prop" && (e.name ?? "").ToLowerInvariant().Contains(name));
            if (cmd.StartsWith("attack "))
            {
                var t = Target(cmd.Substring(7));
                if (t?.faction == "hostile") return new In.Attack { entity = entity, target = t.id };
            }

            if (a.classKit == null) return null;
            foreach (var id in a.classKit.abilities)
            {
                var def = AbilityDefs.Get(id);
                if (def == null || def.target == "passive" || def.target == "reaction") continue;
                var name = def.name.ToLowerInvariant();
                if (cmd != name && !cmd.StartsWith(name + " ")) continue;
                var arg = Regex.Replace(cmd.Substring(name.Length).Trim(), "^at ", "");
                var coords = Regex.Match(arg, @"^(\d{1,4})\s*,\s*(\d{1,4})$");
                if (coords.Success) return new In.UseAbility { entity = entity, ability = id, tile = new Tile(int.Parse(coords.Groups[1].Value), int.Parse(coords.Groups[2].Value)) };
                var t = Target(arg);
                if (t != null) return new In.UseAbility { entity = entity, ability = id, target = t.id };
                if (arg.Length == 0 && def.target == "self") return new In.UseAbility { entity = entity, ability = id };
            }
            return null;
        }

        internal static (int x, int y, string dir) Edge(string key)
        {
            var parts = key.Split(',');
            return (int.Parse(parts[0]), int.Parse(parts[1]), parts[2]);
        }
    }
}
