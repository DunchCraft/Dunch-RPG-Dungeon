// The developer board's inspector (F3): what the rules hold right now, and whatever the pointer is on.
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aetherfall.Engine;
using Aetherfall.View;
using UnityEngine;

namespace Aetherfall.UI
{
    public sealed class DevInspector : MonoBehaviour
    {
        public TabletopBoard board;
        public bool open = true;

        readonly List<string> recent = new List<string>();
        GUIStyle style;

        public void Setup(TabletopBoard target)
        {
            board = target;
            board.Fed += events =>
            {
                foreach (var e in events) recent.Add($"{e.seq} {e.type}");
                if (recent.Count > 8) recent.RemoveRange(0, recent.Count - 8);
            };
            board.Loaded += () =>
            {
                recent.Clear();
                board.Room.ShowGrid(open);
            };
        }

        // F3 shows and hides the grid (the board's own key); the inspector goes with it
        void Update()
        {
            if (board != null && board.Room != null) open = board.Room.GridVisible;
        }

        public string Describe()
        {
            var s = board.State;
            var text = new StringBuilder();
            text.AppendLine($"{board.Title}  seed {s.seed}  seq {s.seq}  hash {board.Store.Hash()}");
            text.AppendLine($"mode {s.mode}  round {s.round}  active {s.turn.active ?? "-"}  grid {s.grid.w}x{s.grid.h}");
            var cell = board.HoverCell;
            if (cell != null)
            {
                text.AppendLine($"cell {cell.Value.x},{cell.Value.y}  surface {s.surfaces.Get(Str.Key((int)cell.Value.x, (int)cell.Value.y))?.kind ?? "-"}");
                foreach (var e in s.entities.Values.Where(x => !x.dead && x.pos.Cell == cell.Value))
                    text.AppendLine($"{e.id}  {e.kind}/{e.faction}  hp {e.hp}/{e.maxHp}  ac {e.ac}  at {e.pos.x},{e.pos.y}  {e.awareness}");
            }
            foreach (var line in recent) text.AppendLine(line);
            return text.ToString();
        }

        void OnGUI()
        {
            if (!open || board == null || board.Store == null) return;
            if (style == null) style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13, richText = false };
            var text = Describe();
            var size = style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(Screen.width / 2f - size.x / 2, 96, size.x + 16, size.y + 12), text, style);
        }
    }
}
