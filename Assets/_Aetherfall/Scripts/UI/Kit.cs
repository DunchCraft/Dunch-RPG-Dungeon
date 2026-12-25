// Small builders for HUD elements, and the one tooltip card every one of them shares.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    public sealed class Kit
    {
        public readonly UiAssets Assets;
        VisualElement tipLayer, card, tipOwner;

        public Kit(UiAssets assets) { Assets = assets; }

        /// <summary>Draws the portrait of a hero's own look; null leaves the painted stand-ins.</summary>
        public Func<string, Sprite> Looks;

        public static VisualElement El(string classes = null, params VisualElement[] children)
        {
            var e = new VisualElement();
            Classes(e, classes);
            foreach (var c in children) if (c != null) e.Add(c);
            return e;
        }

        /// <summary>An element the pointer passes through (its children still take it).</summary>
        public static VisualElement Layer(string classes = null, params VisualElement[] children)
        {
            var e = El(classes, children);
            e.pickingMode = PickingMode.Ignore;
            return e;
        }

        public static void Classes(VisualElement e, string classes)
        {
            if (classes == null) return;
            foreach (var c in classes.Split(' ')) if (c.Length > 0) e.AddToClassList(c);
        }

        public static Label Text(string text, string classes = null)
        {
            var l = new Label(text) { enableRichText = false };
            l.pickingMode = PickingMode.Ignore;
            Classes(l, classes);
            return l;
        }

        /// <summary>A picture of a given height; the width follows the art unless given.</summary>
        public static VisualElement Picture(Sprite sprite, float height, float width = 0, string classes = null)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            Classes(e, classes);
            e.AddToClassList("pic");
            if (sprite != null)
            {
                e.style.backgroundImage = new StyleBackground(sprite);
                if (width <= 0) width = height * sprite.rect.width / sprite.rect.height;
            }
            e.style.width = width > 0 ? width : height;
            e.style.height = height;
            e.style.flexShrink = 0;
            return e;
        }

        public VisualElement Sprite(string name, float height, string classes = null) => Picture(Assets.Art(name), height, 0, classes);
        public VisualElement Icon(string name, float size, string classes = null) => Picture(Assets.Icon(name), size, size, classes);

        /// <summary>Gives an element one of the forged 9-slice skins. The art is drawn at twice its size.</summary>
        public VisualElement Skin(VisualElement e, string frame, float scale = 0.5f)
        {
            var sprite = Assets.Frame(frame);
            if (sprite == null) return e;
            e.style.backgroundImage = new StyleBackground(sprite);
            e.style.unitySliceScale = scale;
            return e;
        }

        /// <summary>The obsidian window: slate tiled behind a double-bronze frame.</summary>
        public VisualElement Window(string classes, float scale = 0.5f)
        {
            var window = El(classes);
            window.AddToClassList("window");
            var slate = Layer("window-slate");
            var tile = Assets.Frame("tile_slate");
            if (tile != null) slate.style.backgroundImage = new StyleBackground(tile);
            var inset = 14 * scale * 2;
            slate.style.left = slate.style.right = slate.style.top = slate.style.bottom = inset;
            var frame = Layer("window-frame");
            Skin(frame, "panel", scale);
            window.Add(slate);
            window.Add(frame);
            return window;
        }

        /// <summary>A portrait in a ring, the way initiative medallions and party busts are drawn.</summary>
        public VisualElement Medallion(string portrait, float size, string ring, bool unknown = false)
        {
            var root = El("medallion");
            root.style.width = root.style.height = size;
            var back = Layer("medallion-back");
            back.style.left = back.style.top = size * 0.09f;
            back.style.width = back.style.height = size * 0.82f;
            back.style.borderTopLeftRadius = back.style.borderTopRightRadius = back.style.borderBottomLeftRadius = back.style.borderBottomRightRadius = size;
            var face = unknown ? null
                : portrait != null && portrait.StartsWith(HeroPortraits.Prefix, StringComparison.Ordinal)
                    ? Looks?.Invoke(portrait) ?? Assets.Portrait(HeroPortraits.ClassOf(portrait))
                    : Assets.Portrait(portrait);
            if (face != null) back.Add(Picture(face, size * 0.82f, size * 0.82f));
            else back.Add(Icon(unknown ? "info" : "why", size * 0.45f, "medallion-mark"));
            root.Add(back);
            root.Add(Picture(Assets.Art(ring), size, size, "medallion-ring"));
            return root;
        }

        /// <summary>A clickable element. A disabled one keeps its tooltip, so it can say why.</summary>
        /// <summary>The roster trim on a portrait: a coloured gem at its shoulder. Nothing for a hero in class colours.</summary>
        public static VisualElement Trimmed(VisualElement medallion, int colour)
        {
            if (colour == 0) return medallion;
            var gem = Layer("trim-gem");
            gem.style.backgroundColor = (Color)Aetherfall.View.Coords.Hex(colour);
            medallion.Add(gem);
            return medallion;
        }

        public static VisualElement Press(VisualElement e, Action action, bool disabled = false)
        {
            e.AddToClassList("press");
            if (disabled) e.AddToClassList("off");
            e.pickingMode = PickingMode.Position;
            e.RegisterCallback<ClickEvent>(ev =>
            {
                ev.StopPropagation();
                if (!e.ClassListContains("off")) action?.Invoke();
            });
            return e;
        }

        public VisualElement Button(string label, string frame, Action action, string classes = null, bool disabled = false)
        {
            var b = El("button " + classes);
            Skin(b, frame);
            b.Add(Text(label, "button-label"));
            return Press(b, action, disabled);
        }

        // ---------------------------------------------------------------- tooltip

        public void TipLayer(VisualElement layer) { tipLayer = layer; }

        /// <summary>Show a card while the pointer rests on an element.</summary>
        public VisualElement Tip(VisualElement e, Func<TipVM> tip)
        {
            e.pickingMode = PickingMode.Position;
            e.RegisterCallback<PointerEnterEvent>(_ => Show(e, tip()));
            e.RegisterCallback<PointerLeaveEvent>(_ => Hide(e));
            e.RegisterCallback<DetachFromPanelEvent>(_ => Hide(e));
            return e;
        }

        public VisualElement Tip(VisualElement e, TipVM tip) => Tip(e, () => tip);

        public VisualElement Tip(VisualElement e, string name, string desc = null, string icon = null, params string[] badges) =>
            Tip(e, new TipVM { name = name, desc = desc, icon = icon, badges = new List<string>(badges) });

        public void Hide(VisualElement owner = null)
        {
            if (owner != null && owner != tipOwner) return;
            card?.RemoveFromHierarchy();
            card = tipOwner = null;
        }

        public void Show(VisualElement owner, TipVM t)
        {
            Hide();
            if (tipLayer == null || t == null) return;
            tipOwner = owner;
            card = Layer("tooltip");
            var head = Layer("tt-head");
            if (t.icon != null)
            {
                var box = Layer("tt-icon");
                Skin(box, "inv_cell");
                box.Add(Icon(t.icon, Assets.Painted(t.icon) ? 34 : 26));
                head.Add(box);
            }
            var title = Layer("tt-title", Text(t.name, "tt-name"));
            var tags = Layer("tt-tags");
            if (!string.IsNullOrEmpty(t.cost)) tags.Add(Text(t.cost, "pill cost"));
            foreach (var b in t.badges) tags.Add(Text(b, "pill"));
            if (tags.childCount > 0) title.Add(tags);
            head.Add(title);
            card.Add(head);
            var body = Layer("tt-body");
            var parch = Assets.Frame("tile_parch");
            if (parch != null) body.style.backgroundImage = new StyleBackground(parch);
            if (!string.IsNullOrEmpty(t.desc)) body.Add(Text(t.desc, "tt-line"));
            foreach (var line in t.lines) body.Add(Text(line, "tt-line rule"));
            if (!string.IsNullOrEmpty(t.reason)) body.Add(Text(char.ToUpperInvariant(t.reason[0]) + t.reason.Substring(1), "tt-line reason"));
            if (body.childCount > 0) card.Add(body);
            card.style.visibility = Visibility.Hidden;
            var shown = card;
            card.RegisterCallback<GeometryChangedEvent>(_ => Place(shown, owner));
            tipLayer.Add(card);
        }

        void Place(VisualElement tip, VisualElement owner)
        {
            if (tip.parent == null || owner.panel == null) return;
            var area = tipLayer.worldBound;
            var at = owner.worldBound;
            float w = tip.resolvedStyle.width, h = tip.resolvedStyle.height;
            var x = Mathf.Clamp(at.center.x - w / 2, 8, Mathf.Max(8, area.width - w - 8));
            var above = at.yMin - h - 10;
            var y = above >= 8 ? above : Mathf.Min(area.height - h - 8, at.yMax + 10);
            tip.style.left = x;
            tip.style.top = y;
            tip.style.visibility = Visibility.Visible;
        }
    }
}
