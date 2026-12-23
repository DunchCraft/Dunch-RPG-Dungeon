// The Living Codex, stationary at the bottom left: its place and width never change with what the pointer is on.
// The forecast (what a click would do) sits apart at the bottom right and lets the pointer through, as do the banners.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    public sealed class CodexView
    {
        const float LetterSeconds = 0.018f / 4;

        readonly HudController hud;
        readonly VisualElement root, forecast;
        public readonly CodexLog Log = new CodexLog();

        VisualElement scroll, chips, rune, send;
        ScrollView paper;
        Label stream, forecastText, banner, flash;
        VisualElement historyButton, foldButton;
        TextField attempt;
        string full = "", recap, placeholder;
        float typed;
        bool folded, history, tactical, primed;
        int answered;

        public bool Typing { get; private set; }
        public bool Folded => folded;
        public VisualElement Panel => root;
        public VisualElement Forecast => forecast;

        public CodexView(HudController hud, VisualElement root, VisualElement forecast, VisualElement floaters)
        {
            this.hud = hud;
            this.root = root;
            this.forecast = forecast;
            var kit = hud.Kit;

            var head = Kit.Layer("dockhead");
            historyButton = Mini("codex-history", "history", "History", () => { folded = false; history = !history; recap = null; hud.Invalidate(); });
            kit.Tip(historyButton, "History", "Everything the Codex has written, and the rolls behind it.", "history");
            var name = Kit.Layer("dock-title", Kit.Text("The Living Codex", "dock-title-text"));
            kit.Skin(name, "plaque_title", 0.3f);
            var recapButton = Mini("codex-recap", "recap", "Recap", () => { folded = false; history = false; recap = Log.Recap(hud.Model.room); hud.Invalidate(); });
            kit.Tip(recapButton, "Recap", "A short “previously” of the session so far.", "recap");
            foldButton = Kit.El("mini icon");
            foldButton.name = "codex-fold";
            Kit.Press(foldButton, () => { folded = !folded; hud.Invalidate(); });
            head.Add(historyButton);
            head.Add(name);
            head.Add(recapButton);
            head.Add(foldButton);
            root.Add(head);

            scroll = Kit.El("scroll");
            kit.Skin(scroll, "scroll");
            paper = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            paper.AddToClassList("paper");
            stream = Kit.Text("", "page");
            paper.Add(stream);
            Kit.Press(paper, () => typed = full.Length);
            scroll.Add(paper);
            var eye = kit.Sprite("codex_eye_book", 66, "eye");
            scroll.Add(eye);
            root.Add(scroll);

            chips = Kit.Layer("chips");
            root.Add(chips);

            rune = Kit.El("rune");
            kit.Skin(rune, "field", 0.45f);
            attempt = new TextField { maxLength = 160 };
            attempt.name = "attempt";
            attempt.AddToClassList("attempt");
            attempt.RegisterCallback<FocusInEvent>(_ => Typing = true);
            attempt.RegisterCallback<FocusOutEvent>(_ => Typing = false);
            attempt.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) Send(attempt.value);
                else if (e.keyCode == KeyCode.Escape) attempt.Blur();
            }, TrickleDown.TrickleDown);
            rune.Add(attempt);
            send = kit.Button("Attempt", "btn_gold", () => Send(attempt.value), "send");
            rune.Add(send);
            root.Add(rune);

            forecastText = Kit.Text("", "forecast-text");
            kit.Skin(forecastText, "tip", 0.5f);
            forecast.Add(forecastText);

            banner = Kit.Text("", "banner");
            flash = Kit.Text("", "flash");
            floaters.Add(banner);
            floaters.Add(flash);
        }

        VisualElement Mini(string name, string icon, string label, System.Action action)
        {
            var b = Kit.El("mini", hud.Kit.Icon(icon, 13), Kit.Text(label, "mini-label"));
            b.name = name;
            Kit.Press(b, action);
            return b;
        }

        public void Reset()
        {
            Log.Clear();
            recap = null; history = false; primed = false; answered = 0;
            attempt.value = "";
        }

        public void Record(IReadOnlyList<EngineEvent> events)
        {
            if (events.Any(e => e is Ev.CheckRolled || e is Ev.StuntResolved || e is Ev.ParleyStarted || e is Ev.ParleyUpdated || e is Ev.ParleyEnded ||
                e is Ev.NpcChallenged || e is Ev.TrapRevealed || e is Ev.EdgeRevealed))
            {
                if (Log.Record(events, hud.board.State)) recap = null;
                hud.Invalidate();
            }
        }

        /// <summary>One of the Dungeon Master's entries.</summary>
        public void Write(Aetherfall.AI.DmEntry entry)
        {
            if (!Log.Write(entry)) return;
            recap = null;
            hud.Invalidate();
        }

        void Send(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || hud.dm.Unavailable != null || hud.board.Selected == null) return;
            hud.dm.Attempt(hud.board.Selected, text);
            attempt.value = "";
        }

        public void Draw(HudModel m)
        {
            var kit = hud.Kit;
            // fold when a fight starts, open when it ends, and open for a fresh answer to something a player tried
            if (!primed || tactical != m.tactical) { folded = m.tactical; tactical = m.tactical; primed = true; }
            var answer = Log.Pages.LastOrDefault(p => p.kind == "stunt")?.seq ?? 0;
            if (answer > answered) folded = false;
            answered = answer;

            root.EnableInClassList("folded", folded);
            historyButton.Q<Label>().text = history ? "Latest" : "History";
            historyButton.EnableInClassList("lit", history);
            foldButton.Clear();
            foldButton.Add(kit.Icon(folded ? "up" : "down", 12));
            var show = folded ? DisplayStyle.None : DisplayStyle.Flex;
            scroll.style.display = chips.style.display = rune.style.display = show;

            foreach (var old in paper.Query(className: "extra").ToList()) old.RemoveFromHierarchy();
            var page = Log.Latest;
            if (history)
            {
                Set("");
                if (Log.Pages.Count == 0 && Log.Ledger.Count == 0) Line("The first page awaits your party.");
                foreach (var p in Log.Pages) Line(p.text, p.rolls);
                if (Log.Ledger.Count > 0) Line("Rolls, newest first:");
                foreach (var c in Log.Ledger.Reverse().Take(12)) Line($"{CodexLog.Title(c, hud.board.State)}: {c.total}{(c.dc != null ? $" against {c.dc}" : "")}", new[] { c });
            }
            else
            {
                Set(recap ?? page?.text ?? $"Torchlight reaches into {m.room}. What will the party do?");
                var roll = recap != null ? null : page?.rolls.FirstOrDefault() ?? Log.LastRoll;
                if (roll != null) Line(page?.rolls.FirstOrDefault() == roll ? "" : "Last roll: " + CodexLog.Title(roll, hud.board.State), new[] { roll });
            }

            chips.Clear();
            var unavailable = hud.dm.Unavailable;
            foreach (var text in m.chips)
            {
                var chip = kit.Button(text, "choice", () => Send(text), "chip", unavailable != null || !m.canAct);
                chip.name = "chip-" + text;
                kit.Tip(chip, new TipVM { icon = "speech", name = text, desc = "Have " + m.heroName + " try this.", reason = unavailable });
                chips.Add(chip);
            }
            placeholder = unavailable ?? $"What does {m.heroName} attempt?";
            attempt.textEdition.placeholder = placeholder;
            attempt.SetEnabled(unavailable == null && m.canAct);
            send.EnableInClassList("off", unavailable != null || !m.canAct);
        }

        void Set(string text)
        {
            stream.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (text == full) return;
            full = text;
            typed = 0;
            stream.text = "";
            paper.scrollOffset = Vector2.zero;
        }

        void Line(string text, IReadOnlyList<CheckResult> rolls = null)
        {
            var row = Kit.Layer("extra");
            if (text.Length > 0) row.Add(Kit.Text(text, "page"));
            if (rolls != null)
                for (var i = 0; i < rolls.Count && i < 4; i++)
                {
                    var roll = rolls[i];
                    var why = Kit.El("explain", hud.Kit.Icon("why", 11), Kit.Text(rolls.Count > 1 ? "Why? " + (i + 1) : "Why?", "explain-label"));
                    why.name = "why";
                    Kit.Press(why, () => hud.Modals.Why(roll));
                    hud.Kit.Tip(why, "Why?", "Open the full d20 breakdown for this roll.", "why");
                    row.Add(why);
                }
            paper.Add(row);
        }

        /// <summary>Show the whole page at once (tests and captures).</summary>
        public void FinishTyping() { typed = full.Length; stream.text = full; }

        public void Tick(float dt)
        {
            if (stream.text.Length < full.Length)
            {
                typed = Mathf.Min(full.Length, typed + dt / LetterSeconds);
                stream.text = full.Substring(0, (int)typed);
            }
            var board = hud.board;
            Show(forecastText, board.Hint);
            forecastText.EnableInClassList("warn", board.Threats.Count > 0);
            Show(banner, board.Banner);
            Show(flash, board.Flash);
        }

        static void Show(Label label, string text)
        {
            var on = !string.IsNullOrEmpty(text);
            if (on && label.text != text) label.text = text;
            label.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
