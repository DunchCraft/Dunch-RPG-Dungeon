// The Party Roster: one to four heroes, each with a name, a class, a trim colour and a live miniature, and at a co-op
// table a seat. Used on the tavern's Roster Ledger, for a new campaign, on a contract and in the co-op lobby.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using Aetherfall.View;
using UnityEngine;
using UnityEngine.UIElements;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.UI
{
    public sealed partial class ModalViews
    {
        List<HeroSlot> draft;
        List<string> draftSeats;
        string rosterTitle, rosterConfirm;
        Action<List<HeroSlot>, List<string>> rosterDone;
        bool rosterSeats;
        readonly List<PaperdollStage> stages = new List<PaperdollStage>();
        List<HeroSlot> lobbyParty;
        List<string> lobbySeats;

        /// <summary>The draft on the open roster, or null.</summary>
        public IReadOnlyList<HeroSlot> Draft => stack.Any(m => m.name == "roster") ? draft : null;

        static string PartyLabel(IReadOnlyList<HeroSlot> party) => party.Count == 1 ? $"1 hero · {party[0].name}" : $"{party.Count} heroes · Change";

        /// <summary>The tavern's ledger. At a co-op table the roster is the host's, through the lobby.</summary>
        public void Ledger()
        {
            if ((hud.coop as CoopTable)?.Seated == true) { Lobby(); return; }
            if (hud.solo != null && hud.solo.RunLocked) { hud.board.Say("The company is set until this run ends"); return; }
            Roster("Roster Ledger", "Muster", Party.On(hud.board.State), (next, _) =>
            {
                if (hud.solo != null) { hud.solo.Recruit(next); return; }
                var state = hud.board.State;
                var (party, carry) = Party.Muster(next, Campaign.Extract(state));
                var tavern = Scenarios.Build(Scenarios.Tavern, state.seed, party);
                Campaign.Apply(tavern.state, carry);
                hud.Put(tavern);
            });
        }

        /// <summary>Edit a copy of a party; done gets the edited slots (old ids kept) and, at a table, a seat for each.</summary>
        public void Roster(string title, string confirm, IReadOnlyList<HeroSlot> from, Action<List<HeroSlot>, List<string>> done, bool seats = false)
        {
            draft = from.Select(s => s.Copy()).ToList();
            if (draft.Count == 0) draft.Add(Party.Newcomer(draft, "fighter"));
            rosterTitle = title; rosterConfirm = confirm; rosterDone = done; rosterSeats = seats;
            var table = hud.coop as CoopTable;
            draftSeats = draft.Select((s, i) => lobbySeats != null && i < lobbySeats.Count ? lobbySeats[i] : table?.Meta?.seats.Get(s.id ?? "") ?? Protocol.Host).ToList();
            DrawRoster();
        }

        void DrawRoster()
        {
            var window = hud.Kit.Window("modal roster");
            window.Add(Heading("flag", rosterTitle));
            var row = Kit.Layer("roster-row");
            var level = hud.board.State == null ? 1 : Campaign.PartyLevel(hud.board.State);
            for (var i = 0; i < draft.Count; i++)
            {
                var index = i;
                var slot = draft[i];
                var card = Kit.El("roster-slot");
                card.name = "roster-slot-" + index;
                hud.Kit.Skin(card, "header", 0.34f);

                while (stages.Count <= index) stages.Add(new PaperdollStage(hud.board, hud.transform, stages.Count + 1, 300, 450));
                stages[index].Show(Party.Hero(slot, new Tile(0, 0), level));
                var picture = Kit.Layer("roster-preview");
                picture.name = "roster-preview-" + index;
                picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(stages[index].Texture));
                card.Add(picture);

                var name = Field("roster-name-" + index, slot.name, Party.NameLength, "name");
                name.RegisterValueChangedCallback(e => slot.name = e.newValue);
                card.Add(name);

                card.Add(Choice("roster-class-" + index, Classes.Ids, Classes.Name, slot.classId, cls =>
                {
                    var others = draft.Where(o => o != slot).ToList();
                    // a name the ledger gave follows the class; a name the player typed stays
                    var given = Party.CleanName(slot.name, "").Split(' ')[0] == Classes.Name(slot.classId);
                    slot.classId = cls;
                    if (given) slot.name = Party.FreeName(others, cls);
                    slot.tint = Party.FreeTint(others, cls);
                    DrawRoster();
                }));

                var tint = Button("roster-tint-" + index, Party.Tints[slot.tint].name, "btn", () =>
                {
                    slot.tint = (slot.tint + 1) % Party.Tints.Count;
                    DrawRoster();
                });
                var swatch = Kit.Layer("roster-swatch");
                swatch.style.backgroundColor = slot.tint == 0 ? new Color(0.45f, 0.45f, 0.45f) : (Color)Coords.Hex(Party.Tints[slot.tint].colour);
                tint.Add(swatch);
                card.Add(tint);

                var shape = Appearance.Read(slot.look, slot.classId);
                void Reshape(Action<Appearance[]> change)
                {
                    var next = new[] { shape };
                    change(next);
                    slot.look = next[0].Store(slot.classId);
                    DrawRoster();
                }
                card.Add(Kit.El("roster-pair",
                    Button("roster-sex-" + index, shape.female ? "Female" : "Male", "btn", () => Reshape(a => a[0].female = !a[0].female)),
                    Button("roster-build-" + index, shape.slender ? "Slender" : "Muscular", "btn", () => Reshape(a => a[0].slender = !a[0].slender))));
                card.Add(Kit.El("roster-pair",
                    Button("roster-hair-" + index, "Hair " + Engine.Str.Num(shape.hair + 1), "btn", () => Reshape(a => a[0].hair = (a[0].hair + 1) % Appearance.HairStyles)),
                    Button("roster-beard-" + index, shape.beard ? "Beard" : "No beard", "btn", () => Reshape(a => a[0].beard = !a[0].beard), shape.female)));

                if (rosterSeats && hud.coop is CoopTable table && table.Seated)
                {
                    var seats = new List<string> { Protocol.Host, Protocol.Shared };
                    seats.AddRange(table.Players.Where(p => p.uid != table.Meta.hostUid).Select(p => p.uid));
                    string SeatName(string s) => s == Protocol.Host ? "Seat: Host" : s == Protocol.Shared ? "Seat: Shared" : table.Players.FirstOrDefault(p => p.uid == s)?.name ?? "Seat: Away";
                    card.Add(Choice("roster-seat-" + index, seats, SeatName, draftSeats[index], v => draftSeats[index] = v));
                }

                card.Add(Button("roster-remove-" + index, "Dismiss", "btn", () =>
                {
                    draft.RemoveAt(index);
                    draftSeats.RemoveAt(index);
                    DrawRoster();
                }, draft.Count <= 1));
                row.Add(card);
            }
            if (draft.Count < Party.Max)
                row.Add(Kit.El("roster-empty", Button("roster-add", "Add a hero", "btn_gold", () =>
                {
                    var missing = Classes.Ids.FirstOrDefault(c => draft.All(s => s.classId != c)) ?? "fighter";
                    draft.Add(Party.Newcomer(draft, missing));
                    draftSeats.Add(Protocol.Host);
                    DrawRoster();
                })));
            for (var i = draft.Count; i < stages.Count; i++) stages[i].Hide();
            window.Add(row);
            window.Add(Footer(
                Button("roster-confirm", rosterConfirm, "btn_gold", () =>
                {
                    var party = draft.Select(s => s.Copy()).ToList();
                    for (var i = 0; i < party.Count; i++) party[i].name = Party.CleanName(party[i].name, Classes.Name(party[i].classId));
                    var seats = draftSeats.ToList();
                    Close("roster");
                    rosterDone(party, seats);
                }),
                Button("roster-cancel", "Cancel", "btn", () => Close("roster"))));
            // redrawn in place: taking the old one down must not put the miniatures away
            var open = stack.FindIndex(m => m.name == "roster");
            if (open >= 0) { stack[open].veil.RemoveFromHierarchy(); stack.RemoveAt(open); }
            Show("roster", window);
        }

        void RosterClosed()
        {
            foreach (var stage in stages) stage.Hide();
        }

        void TickRoster()
        {
            foreach (var stage in stages) stage.Tick();
        }

        public void Dispose()
        {
            foreach (var stage in stages) stage.Dispose();
            stages.Clear();
        }
    }
}
