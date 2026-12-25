// The bottom tactical bar: telemetry strip, the three jewel decks (Actions, Bonus Actions, Reactions) and the turn pillar.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed class ActionBarView
    {
        static readonly Dictionary<string, (string off, string on)> Plates = new Dictionary<string, (string, string)>
        {
            { "act", ("slot_act", "slot_act_on") }, { "bon", ("slot_bon", "slot_bon_on") }, { "rx", ("slot_rx", "slot_rx_on") }, { "free", ("slot_free", "slot_free_on") },
        };

        readonly HudController hud;
        readonly VisualElement root;
        bool picker;
        string pickerHero;

        public ActionBarView(HudController hud, VisualElement root)
        {
            this.hud = hud;
            this.root = root;
        }

        public bool PickerOpen => picker;

        /// <summary>Do what a slot does, or say why it can't be done.</summary>
        public void Use(SlotVM s)
        {
            if (s.reason != null) { hud.board.Say(s.reason); return; }
            hud.Kit.Hide();
            if (s.id == "throw") { picker = !picker; hud.Invalidate(); return; }
            picker = false;
            if (hud.Model.bar.actions.Contains(s) || hud.Model.bar.bonusActions.Contains(s) || hud.Model.bar.free.Contains(s)) hud.board.StartAbility(s.id);
            else hud.board.CommonAction(s.id);
            hud.Invalidate();
        }

        VisualElement Slot(SlotVM s, float size, bool label = true)
        {
            var kit = hud.Kit;
            var off = s.reason != null;
            var slot = Kit.El("slot" + (label ? "" : " mini") + (off ? " dim" : "") + (s.on ? " lit" : ""));
            slot.name = "slot-" + s.id;
            slot.style.width = label ? size + (size < 50 ? 12 : 14) : size + 2;
            var face = Kit.Layer("face");
            face.style.width = face.style.height = size;
            var plate = off ? s.on ? "slot_off_on" : "slot_off" : s.on ? Plates[s.econ].on : Plates[s.econ].off;
            var big = size * 60 / 52;
            var back = kit.Sprite(plate, big, "plate");
            back.style.left = back.style.top = (size - big) / 2;
            face.Add(back);
            var glyph = Mathf.Round(size * (kit.Assets.Painted(s.icon) ? 0.86f : 0.6f));
            var icon = kit.Icon(s.icon, glyph, "glyph");
            icon.style.left = icon.style.top = (size - glyph) / 2;
            face.Add(icon);
            if (label && s.econ == "act") face.Add(kit.Sprite("badge_act_dot", 17, "econ-badge"));
            if (label && s.econ == "bon") face.Add(kit.Sprite("badge_bon_tri", 17, "econ-badge"));
            if (label && s.key != null) face.Add(Kit.Text(s.key, "slot-key"));
            if (s.count != null) face.Add(Kit.Text(s.count, "count"));
            if (s.cooling > 0)
            {
                var veil = Kit.Layer("cooling", Kit.Text(s.cooling + "T", "cooling-turns"));
                veil.style.width = veil.style.height = size;
                face.Add(veil);
            }
            slot.Add(face);
            if (label) slot.Add(Kit.Text(s.name, "slot-name"));
            Kit.Press(slot, () => Use(s));
            var tip = s.Tip();
            if (s.key != null) tip.badges = tip.badges.Concat(new[] { "Key " + s.key }).ToList();
            kit.Tip(slot, tip);
            return slot;
        }

        VisualElement Deck(string econ, string heading, bool spent, string crest)
        {
            var kit = hud.Kit;
            var deck = Kit.El("deck " + econ + (spent ? " spent" : ""));
            deck.name = "deck-" + econ;
            kit.Skin(deck, "tray_" + econ);
            var head = Kit.Layer("deck-head");
            var pill = Kit.Layer("deck-pill", kit.Sprite(crest, 18), Kit.Text(heading, "deck-title"));
            kit.Skin(pill, "pill_" + econ);
            head.Add(pill);
            deck.Add(Kit.Layer("slots"));
            deck.Add(head);
            return deck;
        }

        public void Draw(HudModel m)
        {
            root.Clear();
            var b = m.bar;
            if (b == null) return;
            var kit = hud.Kit;
            if (pickerHero != b.heroId) { picker = false; pickerHero = b.heroId; }

            var strip = Kit.El("telemetry");
            kit.Skin(strip, "header");
            strip.Add(Kit.Text(b.hero, "tel-hero"));
            strip.Add(Kit.Text(b.sub, "tel-sub"));
            if (b.tactical)
            {
                var move = Kit.El("econ");
                for (var i = 0; i < System.Math.Ceiling(b.moveMax); i++) move.Add(kit.Sprite(i + 0.5 <= b.moveLeft ? "gem_move" : "gem_off", 13));
                var feet = $"{(b.mine ? System.Math.Round(b.moveLeft * 5).ToString() : "–")}/{b.speed * 5} ft";
                move.Add(Kit.Text("Move " + feet, "econ-label"));
                kit.Tip(move, "Movement", b.mine ? $"{System.Math.Round(b.moveLeft * 5)} of {b.speed * 5} ft left this turn" : $"Speed {b.speed * 5} ft");
                strip.Add(move);
                void Gems(int n, int max, string on, string label, string tip)
                {
                    var g = Kit.El("econ");
                    for (var i = 0; i < max; i++) g.Add(kit.Sprite(i < n ? on : "gem_off", 17));
                    g.Add(Kit.Text(label, "econ-label"));
                    kit.Tip(g, label, tip);
                    strip.Add(g);
                }
                Gems(b.action, b.actionMax, "gem_act", "Action", "Attack, cast most spells, Dash, Shove and so on.");
                Gems(b.bonus, 1, "gem_bon", "Bonus", "Quick extras. Spending your Action does not use this up.");
                Gems(b.reaction, 1, "gem_rx", "Reaction", "One armed reaction per round, on anyone's turn.");
            }
            else strip.Add(Kit.Text("No turn limits while exploring", "tel-free"));
            strip.Add(Kit.Layer("grow"));
            var tags = Kit.Layer("tags");
            foreach (var t in b.tags)
            {
                var tag = Kit.El("tag " + t.tone, Kit.Text(t.label, "tag-label"));
                kit.Tip(tag, t.label, t.tip);
                tags.Add(tag);
            }
            strip.Add(tags);
            foreach (var p in b.pools) strip.Add(hud.Pool(p, 16));
            root.Add(strip);

            var decks = Kit.Layer("decks");
            var act = Deck("act", "Actions", b.spentAct, "gem_act");
            var slots = act.Q(className: "slots");
            var size = b.actions.Count > 5 ? 44 : 50;
            slots.Add(Slot(b.attack, size));
            foreach (var s in b.actions) slots.Add(Slot(s, size));
            var common = Kit.Layer("common");
            foreach (var s in b.common)
            {
                if (s.id == "throw" && picker) s.on = true;
                common.Add(Slot(s, 32, false));
            }
            slots.Add(common);
            decks.Add(act);

            var bonus = Deck("bon", "Bonus Actions", b.spentBon, "badge_bon_tri");
            slots = bonus.Q(className: "slots");
            var extras = b.bonusActions.Concat(b.free).ToList();
            foreach (var s in extras) slots.Add(Slot(s, extras.Count > 3 ? 44 : 50));
            if (extras.Count == 0) slots.Add(Kit.Text("None yet for this hero", "note"));
            decks.Add(bonus);

            var rx = Deck("rx", "Reactions", b.spentRx, "badge_rx_dia");
            slots = rx.Q(className: "slots");
            foreach (var r in b.reactions)
            {
                var toggle = Kit.El("reaction" + (r.armed ? " armed" : "") + (r.reason != null ? " dim" : ""));
                toggle.name = "rx-" + r.id;
                kit.Skin(toggle, r.armed ? "rx_toggle_on" : "rx_toggle_off", 0.45f);
                toggle.Add(kit.Sprite(r.armed ? "badge_rx_dia" : "pip_slot_off", 15));
                toggle.Add(Kit.Text($"{r.name}: {(r.armed ? "ON" : "OFF")}{(r.cooling > 0 ? $" · {r.cooling}T" : "")}", "reaction-label"));
                var reaction = r;
                Kit.Press(toggle, () => hud.board.Dispatch(new In.ToggleReaction { entity = b.heroId, reaction = reaction.id, armed = !reaction.armed }), r.reason != null);
                var tip = r.Tip();
                tip.badges = tip.badges.Concat(new[] { r.armed ? "Armed: fires automatically" : "Disarmed" }).ToList();
                kit.Tip(toggle, tip);
                slots.Add(toggle);
            }
            if (b.reactions.Count == 0) slots.Add(Kit.Text("None yet for this hero", "note"));
            decks.Add(rx);

            var pillar = Kit.Layer("pillar");
            var minis = Kit.Layer("minis");
            var rest = b.turn.FirstOrDefault(s => s.id == "short_rest");
            foreach (var s in b.turn.Where(s => s != rest)) minis.Add(Slot(s, b.turn.Count > 6 ? 28 : 31, false));
            pillar.Add(minis);
            var primary = kit.Button(b.primaryLabel.ToUpperInvariant(), "btn_oct_gold", () => hud.board.EndTurn(), "crest");
            primary.name = "primary";
            primary.Add(Kit.Text(b.primarySub, "crest-sub"));
            kit.Tip(primary, b.primaryLabel, b.tactical ? "Finish this hero's turn." : "Let a moment pass. Guards walk their rounds.", b.tactical ? "end_turn" : "wait", "Space");
            pillar.Add(primary);
            if (rest != null)
            {
                var slate = kit.Button("SHORT REST", "btn_oct_slate", () => Use(rest), "crest slate", rest.reason != null);
                slate.name = "slot-short_rest";
                kit.Tip(slate, rest.Tip());
                pillar.Add(slate);
            }
            decks.Add(pillar);
            root.Add(decks);

            if (picker)
            {
                var flasks = kit.Window("flasks", 0.3f);
                flasks.Add(Kit.Text("Throw which?", "flask-head"));
                foreach (var f in b.flasks)
                {
                    var item = f.id;
                    var none = f.count == "0";
                    var row = Kit.El("flask" + (hud.board.Pending?.item == item ? " lit" : ""), kit.Icon(f.icon, 26), Kit.Text(f.name, "flask-name"), Kit.Text(f.count, "flask-count"));
                    row.name = "flask-" + item;
                    Kit.Press(row, () =>
                    {
                        picker = false;
                        hud.board.SetPending(new Aetherfall.View.PendingAction { kind = "throw", item = item });
                        hud.Invalidate();
                    }, none);
                    flasks.Add(row);
                }
                root.Add(flasks);
            }
        }
    }
}
