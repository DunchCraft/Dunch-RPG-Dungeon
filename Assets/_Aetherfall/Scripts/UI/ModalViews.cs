// Every window that stands over the board, plus the parley panel. Windows stack; Esc closes the top one.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using Aetherfall.View;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed partial class ModalViews
    {
        static readonly (string heading, string body)[] Primer =
        {
            ("Camera & Cutaway", "Drag to pan and scroll to zoom. Hold Q or E, or right-drag, to turn the view and tilt it; the near walls drop away. F focuses your hero. V shows what enemies see."),
            ("Exploration & Combat", "Move freely until you are spotted or ambushed. In initiative, spend movement, an action, a bonus action and a reaction. J leaps; strong arts take turns to recover. Space waits or ends your turn."),
            ("The Living Codex", "Try a stunt in the scroll at bottom left or pick a suggestion. Click Why? on a check to see the d20 and every modifier."),
            ("Stealth & Parley", "Guards walk their rounds once you start moving. Red spots you at once, orange is a Stealth contest, and pillars or trees cast shadows you can use. Hide with H, or Shift+H for the party. Click an unalerted speaker within 8 tiles (12 outdoors) to bargain."),
            ("Hero Tome · C / I / T", "C shows attributes and skills. I opens ten gear slots and the shared stash; your weapons change on the board. T spends talent points across three branches."),
            ("1–4 Players & AI DM", "Open Co-op to host or join a table. Alt+right-click pings. The host can add a model key in AI DM. It stays in memory and is never saved or shared."),
        };
        static readonly string[] Providers = { "gemini", "openai", "anthropic", "offline" };
        static readonly (string id, string name, string icon, string desc)[] Approaches =
        {
            ("persuade", "Persuade", "speech", "Appeal to their better nature."),
            ("deceive", "Deceive", "hide", "Pass a story off as the truth."),
            ("intimidate", "Intimidate", "alert", "Force a surrender. A natural 1 costs two patience."),
            ("read_intent", "Read Intent", "why", "Insight reveals their motive. The first miss costs no patience."),
            ("offer_item", "Offer Flask", "gift", "Restore one patience and gain advantage on the next Persuade or Deceive."),
            ("provoke_fight", "Draw Steel", "attack", "Break off talks and fight."),
            ("leave", "Step Away", "down", "Withdraw without changing their allegiance."),
        };

        readonly HudController hud;
        readonly VisualElement layer, parley;
        readonly List<(string name, VisualElement veil)> stack = new List<(string, VisualElement)>();
        string dismissedRun, parleyKey;
        bool parleyFolded;
        float consentLeft, consentTotal;
        VisualElement consentFill;
        Label consentSeconds;
        Action consentDecline;
        TextField typingField;

        public bool Open => stack.Count > 0;
        public bool Typing => typingField != null && typingField.panel != null && typingField.focusController?.focusedElement is VisualElement f && (f == typingField || typingField.Contains(f));
        public string Top => stack.Count > 0 ? stack[stack.Count - 1].name : null;

        public ModalViews(HudController hud, VisualElement layer, VisualElement parley)
        {
            this.hud = hud;
            this.layer = layer;
            this.parley = parley;
        }

        // ---------------------------------------------------------------- the stack

        VisualElement Show(string name, VisualElement window, bool bracketed = false)
        {
            Close(name);
            hud.Kit.Hide();
            var veil = Kit.El("veil");
            veil.name = "modal-" + name;
            if (bracketed)
            {
                foreach (var corner in new[] { "tl", "tr", "bl", "br" }) window.Add(hud.Kit.Sprite("corner_" + corner, 56, "bracket " + corner));
                window.Add(Kit.Layer("wing", hud.Kit.Sprite("crest_wing", 46)));
            }
            veil.Add(window);
            veil.RegisterCallback<ClickEvent>(e => { if (e.target == veil) Close(name); });
            layer.Add(veil);
            stack.Add((name, veil));
            return veil;
        }

        public void Close(string name)
        {
            var i = stack.FindIndex(m => m.name == name);
            if (i < 0) return;
            stack[i].veil.RemoveFromHierarchy();
            stack.RemoveAt(i);
            hud.Kit.Hide();
            if (name == "guide") hud.solo?.MarkGuideSeen();
            if (name == "roster") RosterClosed();
        }

        public void CloseTop()
        {
            if (stack.Count == 0) return;
            var top = stack[stack.Count - 1].name;
            if (top == "consent") consentDecline?.Invoke();
            if (top == "summary") dismissedRun = RunKey(hud.Model.summary);
            Close(top);
        }

        public void CloseAll()
        {
            while (stack.Count > 0) Close(stack[0].name);
            typingField = null;
        }

        VisualElement Button(string name, string label, string frame, Action action, bool disabled = false)
        {
            var b = hud.Kit.Button(label, frame, action, "wide", disabled);
            b.name = name;
            return b;
        }

        VisualElement Footer(params VisualElement[] children) => Kit.Layer("footer", children);

        VisualElement Heading(string icon, string text) => Kit.Layer("modal-head", hud.Kit.Icon(icon, 22), Kit.Text(text, "modal-title"));

        TextField Field(string name, string value, int max, string hint = null, bool secret = false)
        {
            var f = new TextField { maxLength = max, value = value, isPasswordField = secret };
            f.name = name;
            f.AddToClassList("field");
            if (hint != null) f.textEdition.placeholder = hint;
            f.RegisterCallback<FocusInEvent>(_ => typingField = f);
            return f;
        }

        /// <summary>A button that steps through a short list of choices.</summary>
        VisualElement Choice(string name, IReadOnlyList<string> values, Func<string, string> show, string current, Action<string> changed)
        {
            var index = Math.Max(0, values.ToList().IndexOf(current));
            VisualElement button = null;
            button = hud.Kit.Button(show(values[index]), "btn", () =>
            {
                index = (index + 1) % values.Count;
                button.Q<Label>().text = show(values[index]);
                changed(values[index]);
            }, "choice");
            button.name = name;
            return button;
        }

        VisualElement Line(string label, VisualElement control) => Kit.Layer("form-row", Kit.Text(label, "form-label"), control);

        // ---------------------------------------------------------------- the "Why?" card

        public void Why(CheckResult c)
        {
            var kit = hud.Kit;
            var card = Kit.El("card ledger");
            kit.Skin(card, "ledger", 0.34f);
            card.Add(kit.Sprite("seal", 52, "seal"));
            card.Add(Kit.Text(CodexLog.Title(c, hud.board.State), "why-title"));
            void Row(string label, string value, bool total = false) =>
                card.Add(Kit.Layer("why-row" + (total ? " total" : ""), Kit.Text(label, "why-label"), Kit.Text(value, "why-value")));
            if (c.kind == "passive") Row("Passive base", "10");
            else Row(c.dice != null ? $"d20 ({(c.advantage == "adv" ? "advantage" : "disadvantage")} {c.dice[0]} and {c.dice[1]})" : "d20", c.die.ToString());
            foreach (var m in c.modifiers) Row(m.label, HudModel.Signed(m.value));
            Row("Total", c.total.ToString(), true);
            if (c.dc != null) Row(c.kind == "attack" ? "Target AC" : c.kind == "passive" ? "Their Stealth" : "DC", c.dc.Value.ToString());
            var tone = c.Passed ? "ok" : c.outcome == "info" ? "" : "bad";
            card.Add(Kit.Text(HudModel.Words(c.outcome ?? "info").ToUpperInvariant(), "why-outcome " + tone));
            if (!string.IsNullOrEmpty(c.ruleTag)) card.Add(Kit.Text(c.ruleTag, "why-rule"));
            card.Add(Kit.Text(Stats.Describe(c), "why-mono"));
            card.Add(Button("why-close", "Close", "btn_gold", () => Close("why")));
            Show("why", card);
        }

        // ---------------------------------------------------------------- guide, AI DM, co-op, boards

        public void Guide()
        {
            var window = hud.Kit.Window("modal guide");
            window.Add(Kit.Text(Act1StoryConfig.Title, "eyebrow"));
            window.Add(Kit.Text("Adventurer’s Primer", "modal-title big"));
            var cards = Kit.Layer("guide-cards");
            var numerals = new[] { "I", "II", "III", "IV", "V", "VI" };
            for (var i = 0; i < Primer.Length; i++)
            {
                var card = Kit.El("guide-card", Kit.Text($"{numerals[i]} · {Primer[i].heading}", "guide-head"), Kit.Text(Primer[i].body, "guide-body"));
                hud.Kit.Skin(card, "frame", 0.4f);
                cards.Add(card);
            }
            window.Add(cards);
            window.Add(Footer(Kit.Text("Press ? to reopen", "dim"), Button("guide-begin", "Close the Primer", "btn_gold", () => Close("guide"))));
            Show("guide", window, true);
        }

        public void Key()
        {
            var window = hud.Kit.Window("modal narrowwin");
            window.Add(Heading("ai", "Dungeon Master"));
            window.Add(Kit.Text("Only the host holds the key, in memory, for this session. It is never saved or sent to the table. Online providers receive player prompts and a short list of what the hero can see. Leave the key blank to play with the offline DM.", "body"));
            var provider = "gemini";
            var key = Field("key", "", 200, "this session only", true);
            var model = Field("model", "", 60, "default for the provider");
            var status = Kit.Text("", "key-status");
            window.Add(Line("Provider", Choice("provider", Providers, HudModel.Words, provider, v => { provider = v; status.text = ""; })));
            window.Add(Line("API key", key));
            window.Add(Line("Model", model));
            window.Add(status);
            void Report(bool ok, string detail)
            {
                status.text = detail;
                status.EnableInClassList("ok", ok);
                status.EnableInClassList("bad", !ok);
            }
            window.Add(Footer(
                Button("key-apply", "Apply", "btn_gold", () =>
                {
                    var problem = hud.dm.Connect(provider, key.value, model.value.Trim());
                    key.value = "";
                    if (problem != null) { Report(false, problem); return; }
                    Close("key");
                    hud.Invalidate();
                }),
                Button("key-test", "Test Key", "btn", () => { Report(true, "Testing…"); hud.dm.Test(provider, key.value, model.value.Trim(), r => Report(r.ok, r.detail)); }),
                Button("key-forget", "Clear Key", "btn", () => { hud.dm.Forget(); key.value = ""; Report(true, "Key forgotten"); }),
                Button("key-close", "Close", "btn", () => Close("key"))));
            var veil = Show("key", window);
            // the key leaves memory with the window that held it
            veil.RegisterCallback<DetachFromPanelEvent>(_ => key.value = "");
        }

        string lobbyName = "", lobbyCode = "", lobbyWhere = "local";
        TableScenario lobbyNext;

        public void Lobby()
        {
            var window = hud.Kit.Window("modal narrowwin");
            window.Add(Heading("coop", "Co-op Table"));
            if (hud.coop is CoopTable table && table.Seated && table.Meta != null) SeatedLobby(window, table);
            else
            {
                // a table left behind takes its half-made plans with it
                lobbyNext = null; lobbyParty = null; lobbySeats = null;
                Doorway(window);
            }
            Show("lobby", window);
        }

        void Doorway(VisualElement window)
        {
            var unavailable = hud.coop.Unavailable;
            var name = Field("lobby-name", lobbyName, 20, "your name");
            var code = Field("lobby-code", lobbyCode, 12, "CODE");
            name.RegisterValueChangedCallback(e => lobbyName = e.newValue);
            code.RegisterValueChangedCallback(e => lobbyCode = e.newValue);
            window.Add(Line("Your name", name));
            window.Add(Line("Table code", code));
            window.Add(Line("Where", Choice("lobby-where", new[] { "local", "online" }, v => v == "local" ? "This computer" : "Online", lobbyWhere, v => lobbyWhere = v)));
            var status = unavailable ?? (hud.coop as CoopTable)?.Status;
            if (!string.IsNullOrEmpty(status)) window.Add(Kit.Text(status, "key-status bad"));
            window.Add(Footer(
                Button("lobby-create", "Create table", "btn_gold", () => hud.coop.Create(name.value.Trim(), lobbyWhere == "online"), unavailable != null),
                Button("lobby-join", "Join", "btn", () => hud.coop.Join(name.value.Trim(), code.value.Trim().ToUpperInvariant(), lobbyWhere == "online"), unavailable != null),
                Button("lobby-close", "Close", "btn", () => Close("lobby"))));
        }

        void SeatedLobby(VisualElement window, CoopTable table)
        {
            var meta = table.Meta;
            var host = table.IsHost;
            window.Add(Line("Table code " + meta.code, Button("lobby-copy", "Copy", "btn", () => GUIUtility.systemCopyBuffer = meta.code)));
            var list = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            list.AddToClassList("board-list");

            var players = table.Players;
            foreach (var p in players)
            {
                var uid = p.uid;
                var label = p.name + (uid == meta.hostUid ? " · host" : "") + (uid == table.Uid ? " · you" : "");
                list.Add(Line(label, host && uid != table.Uid ? Button("pass-" + uid, "Make host", "btn", () => table.PassHost(uid)) : Kit.Text("", "dim")));
            }

            var seats = new List<string> { Protocol.Host, Protocol.Shared };
            seats.AddRange(players.Where(p => p.uid != meta.hostUid).Select(p => p.uid));
            string SeatName(string s) => s == Protocol.Host ? "Host" : s == Protocol.Shared ? "Shared" : players.FirstOrDefault(p => p.uid == s)?.name ?? "Away";
            foreach (var id in table.Heroes())
            {
                var hero = id;
                var seat = meta.seats.Get(hero) ?? Protocol.Host;
                var who = hud.board.State.E(hero)?.name ?? hero;
                VisualElement control;
                if (host) control = Choice("seat-" + hero, seats.Contains(seat) ? seats : seats.Append(seat).ToList(), SeatName, seat, v => table.Assign(hero, v));
                else if (seat == table.Uid) control = Button("release-" + hero, "Release", "btn", () => table.Release(hero));
                else control = Button("claim-" + hero, "Claim", "btn_gold", () => table.Claim(hero), seat != Protocol.Host && seat != Protocol.Shared && seat != meta.hostUid);
                list.Add(Line($"{who} · {table.OwnerName(hero)}", control));
            }

            if (host)
            {
                var current = meta.scenario;
                lobbyNext = lobbyNext ?? new TableScenario { roomKey = current.roomKey, level = current.level, encounterTier = current.encounterTier, seed = current.seed };
                var next = lobbyNext;
                list.Add(Line("Ally stunts", Choice("lobby-consent", new[] { "ask", "allow", "deny" }, HudModel.Words, meta.prefs.allyConsentDefault, table.SetConsent)));
                list.Add(Line("Encounter", Choice("lobby-room", Scenarios.Keys, Scenarios.NameOf, next.roomKey, v => next.roomKey = v)));
                list.Add(Line("Level", Choice("lobby-level", new[] { "1", "3", "5" }, v => "Level " + v, next.level.ToString(), v => next.level = int.Parse(v))));
                list.Add(Line("Difficulty", Choice("lobby-tier", new[] { "showcase", "standard", "hard" }, v => v == "showcase" ? "Room" : HudModel.Words(v), next.encounterTier, v => next.encounterTier = v)));
                var roster = lobbyParty ?? Party.On(hud.board.State);
                list.Add(Line("Party", Button("lobby-party", PartyLabel(roster), "btn", () => Roster("Co-op Roster", "Set the party", roster, (draft, seats) =>
                {
                    lobbyParty = draft;
                    lobbySeats = seats;
                    Lobby();
                }, true))));
                list.Add(Button("lobby-start", "Start encounter", "btn_gold", () =>
                {
                    var seed = next.seed > 0 ? next.seed : 42;
                    var existing = hud.board.State == null ? null : Campaign.Extract(hud.board.State);
                    var mustered = Party.Muster(roster, existing);
                    var party = mustered.party;
                    next.party = party;
                    var scenario = next.roomKey == Scenarios.Floor
                        ? Scenarios.Contract(new FloorOptions { seed = seed, level = next.level, tier = next.encounterTier, party = party })
                        : Scenarios.Build(next.roomKey, seed, party, next.level);
                    if (existing != null && next.roomKey != Scenarios.Tavern) Campaign.Apply(scenario.state, mustered.carry);
                    var seating = new SMap<string>();
                    for (var i = 0; i < party.Count && lobbySeats != null && i < lobbySeats.Count; i++) seating[party[i].id] = lobbySeats[i];
                    Close("lobby");
                    table.Travel(scenario, next, seating);
                    lobbyNext = null;
                    lobbyParty = null;
                    lobbySeats = null;
                }));
            }
            window.Add(list);
            if (!string.IsNullOrEmpty(table.Status)) window.Add(Kit.Text(table.Status, "key-status ok"));
            window.Add(Footer(
                Button("lobby-leave", "Leave table", "btn", () => { Close("lobby"); table.Leave(); }),
                Button("lobby-close", "Close", "btn", () => Close("lobby"))));
        }

        public void Boards()
        {
            var window = hud.Kit.Window("modal narrowwin");
            window.Add(Heading("pin", hud.solo != null ? "Campaign & Boards" : "Boards"));
            var coop = hud.coop as CoopTable;
            bool inCampaign = hud.solo != null || coop?.Seated == true;
            bool lockedInPlace = hud.Model.tactical || hud.Model.floor || (inCampaign && !hud.Model.tavern);
            if (lockedInPlace)
            {
                var msg = hud.Model.tactical ? "You cannot leave in the middle of a fight."
                    : hud.Model.floor ? "There is no teleporting out of the Whispering Cellars. Walk back to the entry stairs to climb out and long rest, or fight through to the Waygate."
                    : "Out in the country, travel on foot via road signposts and town gates.";
                var paper = Kit.El("paperbox", Kit.Text(msg, "ink"));
                hud.Kit.Skin(paper, "paper", 0.45f);
                window.Add(paper);
            }
            else
            {
                var list = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
                list.AddToClassList("board-list");
                foreach (var key in Scenarios.Keys)
                {
                    var board = key;
                    var title = Scenarios.NameOf(key);
                    list.Add(Button("board-" + key, title, "choice", () => hud.Travel(board)));
                }
                window.Add(list);
            }
            var footer = new List<VisualElement>();
            if (hud.solo != null && (hud.coop as CoopTable)?.Seated != true)
            {
                if (hud.Model.tavern && hud.solo.ResumeLabel != null) window.Add(Button("resume-run", hud.solo.ResumeLabel, "btn_gold", () => { Close("boards"); hud.solo.Resume(); }));
                var sure = false;
                VisualElement clear = null;
                clear = Button("clear-save", "New campaign", "btn", () =>
                {
                    if (!sure) { sure = true; clear.Q<Label>().text = "Really erase the old one?"; return; }
                    Close("boards");
                    Roster("New Campaign", "Begin", Party.Default().Select(s => { s.id = null; return s; }).ToList(), (draft, _) => hud.solo.NewCampaign(draft));
                });
                footer.Add(clear);
            }
            if (hud.Model.tavern) footer.Add(Button("boards-quest", "Quest Board", "btn_gold", () => { Close("boards"); Quest(); }));
            footer.Add(Button("boards-close", "Close", "btn", () => Close("boards")));
            window.Add(Footer(footer.ToArray()));
            Show("boards", window);
        }

        // ---------------------------------------------------------------- the contract and the end of a run

        public void Quest()
        {
            var solo = hud.solo;
            bool soloCampaign = solo != null && (hud.coop as CoopTable)?.Seated != true && hud.Model.tavern;
            if (soloCampaign && solo.Pending != null) UnfinishedRun();
            else if (soloCampaign) CampaignBriefing();
            else Contract(null);
        }

        void CampaignBriefing()
        {
            var state = hud.board.State;
            var lvl = state == null ? 1 : Campaign.PartyLevel(state);
            var seals = Act1.Seals(hud.solo.World?.Left(Zones.Overworld));
            var window = hud.Kit.Window("modal campaign");
            window.Add(Kit.Text("Boar & Bone · Act I", "eyebrow"));
            window.Add(Kit.Text("The Whispering Cellars", "modal-title big"));
            var boonLine = seals.Count > 0
                ? "Road seals claimed: " + string.Join(", ", seals.Select(c => c.seal)) + "."
                : "Click the Cellar Stair to descend directly. You have 2 Short Rests per excursion; climb back to the entry stairs to return here for a Long Rest.";
            var paper = Kit.El("paperbox",
                Kit.Text($"Company Level {lvl} → Level 5 · Seed {state?.seed ?? 42}", "ink strong"),
                Kit.Text(boonLine, "ink"));
            hud.Kit.Skin(paper, "paper", 0.45f);
            window.Add(paper);
            window.Add(Footer(
                Button("descend", "Descend Into the Cellar", "btn_gold", () => { CloseAll(); hud.solo.DescendCellar(); }),
                Button("custom-skirmish", "Custom Skirmish…", "btn", () => Contract(null, custom: true)),
                Button("contract-close", "Close", "btn", () => Close("quest"))));
            Show("quest", window, true);
        }

        /// <summary>A floor is locked for the run: carry it on, or give it up for a new one.</summary>
        void UnfinishedRun()
        {
            var run = hud.solo.Pending;
            var window = hud.Kit.Window("modal campaign");
            window.Add(Kit.Text("Boar & Bone · Act I", "eyebrow"));
            window.Add(Kit.Text("The Cellar Waits", "modal-title big"));
            var paper = Kit.El("paperbox", Kit.Text($"Seed {run.seed} · Party Level {Campaign.PartyLevel(run.state)}", "ink strong"),
                Kit.Text("What you killed, opened and looted stays that way. The company goes back down the entry stair rested.", "ink"));
            hud.Kit.Skin(paper, "paper", 0.45f);
            window.Add(paper);
            window.Add(Line("Practice", Button("custom-skirmish", "Custom Skirmish…", "btn", () => Contract(null, custom: true))));
            var sure = false;
            VisualElement abandon = null;
            abandon = Button("abandon-run", "Abandon Run & Roll New Seed", "btn", () =>
            {
                if (!sure) { sure = true; abandon.Q<Label>().text = $"Really give up seed {run.seed}?"; return; }
                Close("quest");
                hud.solo.Abandon();
                CampaignBriefing();
            });
            window.Add(Footer(
                Button("resume-contract", "Return to the Cellar", "btn_gold", () => { CloseAll(); hud.solo.Resume(); }),
                abandon,
                Button("contract-close", "Close", "btn", () => Close("quest"))));
            Show("quest", window, true);
        }

        /// <summary>The custom skirmish / standalone contract picker, keeping choices when returning from the roster.</summary>
        void Contract(List<HeroSlot> roster, string seedText = null, string level = null, string tier = "standard", bool custom = false)
        {
            var draft = roster ?? Party.On(hud.board.State);
            level = level ?? Str.Num(hud.board.State == null ? 1 : Math.Max(1, Math.Min(5, Campaign.PartyLevel(hud.board.State))));
            var levels = new[] { "1", "2", "3", "4", "5" };
            var window = hud.Kit.Window("modal campaign");
            window.Add(Kit.Text("Boar & Bone · Act I", "eyebrow"));
            window.Add(Kit.Text(custom ? "Custom Skirmish" : "Quest Contract", "modal-title big"));
            var paper = Kit.El("paperbox", Kit.Text("Choose a custom seed, starting level, difficulty and roster for a cellar floor.", "ink"));
            hud.Kit.Skin(paper, "paper", 0.45f);
            window.Add(paper);
            var seed = Field("contract-seed", seedText ?? UnityEngine.Random.Range(1, 1000000000).ToString(), 10);
            window.Add(Line("Contract Seed", seed));
            window.Add(Line("Starting Level", Choice("contract-level", levels, v => "Level " + v, level, v => level = v)));
            window.Add(Line("Difficulty", Choice("contract-tier", new[] { "showcase", "standard", "hard" }, v => v == "showcase" ? "Room" : HudModel.Words(v), tier, v => tier = v)));
            window.Add(Line("Party", Button("contract-party", PartyLabel(draft), "btn", () =>
            {
                var chosen = (seed: seed.value, level, tier, custom);
                Roster("Contract Roster", "Set the party", draft, (next, _) => Contract(next, chosen.seed, chosen.level, chosen.tier, chosen.custom));
            })));
            window.Add(Footer(
                Button("descend", "Descend Into the Cellar", "btn_gold", () =>
                {
                    if (!long.TryParse(seed.value, out var number) || number < 1) { hud.board.Say("The seed must be a number above zero"); return; }
                    var contract = Scenarios.Contract(new FloorOptions { seed = number, level = int.Parse(level), tier = tier, party = Party.Muster(draft, null).party });
                    CloseAll();
                    var coop = hud.coop as CoopTable;
                    if (coop?.Seated == true) coop.DescendContract(contract, draft);
                    else if (hud.solo != null) hud.solo.Embark(contract, draft);
                    else hud.Put(contract);
                }),
                Button("contract-close", "Close", "btn", () => Close("quest"))));
            Show("quest", window, true);
        }

        static string RunKey(SummaryVM run) => run == null ? null : $"{run.outcome}:{run.seed}:{run.level}";

        void Summary(SummaryVM run)
        {
            var won = run.outcome == "victory";
            var window = hud.Kit.Window("modal campaign");
            window.Add(Kit.Text($"{(won ? "Victory" : "Defeat")} · {run.room}", "eyebrow"));
            window.Add(Kit.Text(run.actComplete ? "Act I Complete" : won ? "The Oath-Chains Shatter" : "Ash Claims the Fallen", "modal-title big"));
            var paper = Kit.El("paperbox", Kit.Text($"Seed {run.seed} · Party Level {run.level}", "ink strong"),
                Kit.Text($"{run.rounds} rounds · {run.events} events · {run.foes} {(run.foes == 1 ? "foe" : "foes")} slain · {run.relics} relics", "ink"));
            if (run.actComplete) paper.Add(Kit.Text("The company passes the waygate. Its gear, talents and supplies are kept for Act II.", "ink"));
            hud.Kit.Skin(paper, "paper", 0.45f);
            window.Add(paper);
            foreach (var (name, status) in run.roster) window.Add(Kit.Layer("ledger-line", Kit.Text(name, "body"), Kit.Text(status, "gold")));
            var outdoorDefeat = !won && hud.Model != null && hud.Model.outdoor && hud.solo != null && (hud.coop as CoopTable)?.Seated != true;
            window.Add(Footer(
                outdoorDefeat
                    ? Button("return-tavern", "Fall Back to Safety", "btn_gold", () => { Close("summary"); dismissedRun = RunKey(run); hud.solo.RegroupOutdoor(); })
                    : Button("return-tavern", "Return to the Boar & Bone", "btn_gold", () => hud.Travel(Scenarios.Tavern)),
                outdoorDefeat
                    ? Button("summary-close", "Dismiss", "btn", () => { dismissedRun = RunKey(run); Close("summary"); })
                    : Button("retry-run", "New Contract", "btn", () => { Close("summary"); dismissedRun = RunKey(run); Quest(); }),
                outdoorDefeat ? Kit.El("spacer") : Button("summary-close", "Dismiss", "btn", () => { dismissedRun = RunKey(run); Close("summary"); })));
            Show("summary", window, true);
        }

        // ---------------------------------------------------------------- an ally asks

        /// <summary>A few seconds to answer when an ally's stunt would move your hero. Silence declines.</summary>
        public void Consent(string from, string ally, string summary, float seconds, Action accept, Action decline)
        {
            var window = hud.Kit.Window("modal consent", 0.4f);
            window.Add(hud.Kit.Sprite("seal", 40, "seal"));
            window.Add(Kit.Text($"{from} asks {ally}", "modal-title"));
            window.Add(Kit.Text(summary, "body"));
            var timer = Kit.Layer("bar timer");
            hud.Kit.Skin(timer, "track", 0.4f);
            consentFill = Kit.Layer("fill");
            hud.Kit.Skin(consentFill, "fill_arc", 0.35f);
            consentSeconds = Kit.Text("", "bar-text");
            timer.Add(consentFill);
            timer.Add(consentSeconds);
            window.Add(timer);
            consentLeft = consentTotal = seconds;
            consentDecline = decline;
            window.Add(Footer(
                Button("consent-accept", "Accept", "btn_gold", () => { Close("consent"); accept?.Invoke(); }),
                Button("consent-decline", "Decline", "btn", () => { Close("consent"); decline?.Invoke(); })));
            Show("consent", window);
            Tick(0);
        }

        public void Tick(float dt)
        {
            TickRoster();
            if (stack.All(m => m.name != "consent")) return;
            consentLeft -= dt;
            if (consentLeft <= 0) { Close("consent"); consentDecline?.Invoke(); return; }
            consentFill.style.width = Length.Percent(100 * consentLeft / consentTotal);
            consentSeconds.text = Mathf.CeilToInt(consentLeft) + "s";
        }

        // ---------------------------------------------------------------- state-driven panels

        public void Draw(HudModel m)
        {
            Parley(m);
            if (m.summary == null) { Close("summary"); dismissedRun = null; }
            else if (RunKey(m.summary) != dismissedRun && stack.All(x => x.name != "summary")) Summary(m.summary);
        }

        void Parley(HudModel m)
        {
            var s = hud.board.State;
            var p = s.parley;
            parley.Clear();
            if (p == null || hud.board.Selected == null) return;
            var npc = s.E(p.npcId);
            if (npc == null) return;
            var kit = hud.Kit;
            var actor = hud.board.Selected;
            var persona = npc.persona;
            var key = p.npcId + ":" + p.startedAt;
            if (key != parleyKey) { parleyKey = key; parleyFolded = false; }

            var window = kit.Window("parley-window", 0.35f);
            var fold = Kit.El("mini icon", kit.Icon(parleyFolded ? "down" : "up", 12));
            fold.name = "parley-fold";
            Kit.Press(fold, () => { parleyFolded = !parleyFolded; hud.Invalidate(); });
            window.Add(Kit.Layer("parley-head", kit.Medallion(HudModel.PortraitOf(npc), 44, "ring_bronze"),
                Kit.Layer("parley-who", Kit.Text(npc.name, "parley-name"), Kit.Text(persona?.role ?? "Traveler", "parley-role")), fold));
            parley.Add(window);
            if (parleyFolded) return;

            var temper = Kit.Layer("temper", Kit.Text(HudModel.Words(p.disposition), "disposition " + p.disposition));
            var patience = Kit.El("patience", Kit.Text("Patience", "dim"));
            for (var i = 0; i < p.maxPatience; i++) patience.Add(kit.Sprite(i < p.patience ? "gem_bon" : "gem_off", 14));
            kit.Tip(patience, "Patience", "When these gems run out, the guard calls for help.");
            temper.Add(patience);
            var circle = Kit.Layer("circle");
            foreach (var h in m.heroes)
            {
                var id = h.id;
                var inside = p.participants.Contains(id);
                var face = Kit.El("circle-face" + (inside ? "" : " far") + (p.lastSpeaker == id ? " speaker" : "") + (h.selected ? " chosen" : ""), kit.Medallion(h.portrait, 30, "ring_bronze"));
                Kit.Press(face, () => hud.Pick(id));
                kit.Tip(face, h.name, inside ? "In earshot" : $"Move within {Aetherfall.Engine.Parley.RangeOf(npc)} tiles with line of sight to join this parley");
                circle.Add(face);
            }
            temper.Add(circle);
            window.Add(temper);
            var best = persona == null ? null : Approaches.FirstOrDefault(a => a.id == persona.bestApproach).name;
            window.Add(Kit.Text(p.motiveKnown && persona != null ? $"{persona.motive} · +2 {best}" : "Motive unknown. Use Read Intent to learn what matters.",
                "motive" + (p.motiveKnown ? " known" : "")));

            var grid = Kit.Layer("approaches");
            var gift = Aetherfall.Engine.Parley.FirstGift(s);
            foreach (var (id, name, icon, desc) in Approaches)
            {
                var preview = Aetherfall.Engine.Parley.Preview(s, actor, id);
                var option = Kit.El("approach" + (preview.reason != null ? " dim" : ""), kit.Icon(icon, 16), Kit.Text(name, "approach-name"));
                option.name = "approach-" + id;
                kit.Skin(option, "choice", 0.34f);
                var roll = preview.roll;
                var tip = new TipVM { icon = icon, name = name, desc = desc, reason = preview.reason, cost = preview.cost == "freeSpeech" ? "Free speech" : HudModel.Words(preview.cost ?? "free") };
                if (roll != null)
                {
                    var total = roll.mods.Sum(mod => mod.value);
                    option.Add(Kit.Text($"{HudModel.Signed(total)} · DC {roll.dc}", "approach-odds"));
                    tip.lines.Add(HudModel.Words(roll.skill) + " · " + string.Join(" · ", roll.mods.Select(mod => mod.label + " " + HudModel.Signed(mod.value))));
                    tip.lines.Add($"Base DC {roll.dc - roll.rank - roll.repeat} · Rank +{roll.rank} · Repeat +{roll.repeat}");
                    tip.lines.AddRange(roll.adv.adv.Select(t => "Advantage · " + t));
                    tip.lines.AddRange(roll.adv.dis.Select(t => "Disadvantage · " + t));
                }
                else if (id == "offer_item") option.Add(Kit.Text((gift == null ? 0 : s.inventory.Get(gift)).ToString(), "approach-odds"));
                if (id == "offer_item" && gift != null) tip.lines.Add("Spend 1 " + Props.ItemLabel(gift));
                kit.Tip(option, tip);
                var approach = id;
                Kit.Press(option, () => hud.board.Dispatch(new In.ParleyAction { entity = actor, approach = approach }), preview.reason != null);
                grid.Add(option);
            }
            window.Add(grid);

            var speak = Field("parley-input", "", 160, hud.dm.Unavailable != null ? "No Dungeon Master connected" : $"Speak to {npc.name} as {m.heroName}…");
            speak.SetEnabled(hud.dm.Unavailable == null);
            var send = hud.Kit.Button("Speak", "btn_gold", () =>
            {
                var text = speak.value.Trim();
                if (text.Length == 0) return;
                hud.dm.Say(actor, text);
                speak.value = "";
            }, "send", hud.dm.Unavailable != null);
            window.Add(Kit.Layer("speak-row", speak, send));
        }
    }
}
