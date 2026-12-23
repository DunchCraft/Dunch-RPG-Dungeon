// The top of the screen: the chamber plaque, the title plaque and the corner buttons.
using Aetherfall.View;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    public sealed class CrownView
    {
        public const string Title = "AETHERFALL: THE LIVING CODEX";

        readonly HudController hud;
        readonly VisualElement crown;

        public CrownView(HudController hud, VisualElement crown)
        {
            this.hud = hud;
            this.crown = crown;
        }

        public void Draw(HudModel m)
        {
            var kit = hud.Kit;
            var board = hud.board;
            crown.Clear();
            var rail = Kit.Layer("crown-rail");
            kit.Skin(rail, "rail");
            crown.Add(rail);

            var plaque = Kit.El("plaque", Kit.Text(m.room, "plaque-room"), Kit.Text(m.statusLine, "plaque-status"));
            plaque.name = "plaque";
            Kit.Press(plaque, () => hud.Modals.Boards());
            kit.Tip(plaque, m.room, (m.tactical ? "Combat. Everyone acts in initiative order." : "Exploring. Moving is free; Space lets the world move and guards patrol.") + " Click for the list of boards.");
            crown.Add(plaque);

            var title = Kit.Layer("title");
            title.name = "title";
            kit.Skin(title, "plaque_title");
            title.Add(Kit.Text(Title, "title-text"));
            title.Add(kit.Sprite("gem_cyan_diamond", 26, "title-gem"));
            crown.Add(title);

            var nav = Kit.Layer("nav");
            void Nav(string name, string icon, string label, System.Action action, string tip, string detail, bool disabled = false, bool lit = false, string badge = null)
            {
                var b = Kit.El("navbtn" + (lit ? " lit" : ""));
                b.name = name;
                kit.Skin(b, "btn_nav");
                b.Add(kit.Icon(icon, 17));
                b.Add(Kit.Text(label, "nav-label"));
                if (badge != null) b.Add(Kit.Text(badge, "nav-badge"));
                Kit.Press(b, action, disabled);
                kit.Tip(b, tip, detail, icon);
                nav.Add(b);
            }
            if (m.tavern && hud.solo != null && hud.solo.ResumeLabel != null)
                Nav("nav-resume", "pin", "Resume", () => hud.solo.Resume(), hud.solo.ResumeLabel, "Carry on the saved floor where the party stood.");
            Nav("nav-coop", "coop", "Co-op", () => hud.Modals.Lobby(), "Co-op Table", "Play with friends: create or join a table and claim hero seats.");
            Nav("nav-ai", "ai", "AI DM", () => hud.Modals.Key(), "AI Dungeon Master", "Optional. The host can connect a model for stunt rulings and narration. The key stays in memory only.");
            Nav("nav-tome", "codex", "Tome", () => hud.Tome.Toggle(TomeTab.Character), "Hero Tome",
                "C: Character · I: Inventory · T: Talents" + (m.points > 0 ? $" · {m.points} unspent talent points" : ""), badge: m.points > 0 ? m.points.ToString() : null);
            Nav("nav-tavern", "potion", "Tavern", () => hud.Travel(Scenarios.Tavern), "Boar & Bone Tavern", "Leave this encounter and return to the tavern.", m.tavern);
            Nav("nav-fx", "gem", "FX", () => { board.Effects = !board.Effects; }, board.Effects ? "Effects are on" : "Effects are off", "Bloom, colour grading and other post-processing.", lit: board.Effects);
            Nav("nav-sound", "audio", "Sound", () => { board.Sound.Muted = !board.Sound.Muted; }, board.Sound.Muted ? "Sound is off" : "Sound is on", "Toggle ambience and all sound effects.", lit: !board.Sound.Muted);
            Nav("nav-guide", "why", "Guide", () => hud.Modals.Guide(), "Adventurer’s Primer", "Controls and rules. Press ?");
            crown.Add(nav);
        }
    }
}
